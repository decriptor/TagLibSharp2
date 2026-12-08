// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers;
using System.Buffers.Binary;
using TagLibSharp2.Core;

namespace TagLibSharp2.Ogg;

/// <summary>
/// Whole-file duration and audio byte count summed across every logical stream (link) of a chained Ogg file (#309).
/// </summary>
internal readonly struct OggChainTotals
{
	public OggChainTotals (TimeSpan duration, long audioBytes)
	{
		Duration = duration;
		AudioBytes = audioBytes;
	}

	public TimeSpan Duration { get; }

	public long AudioBytes { get; }

	/// <summary>Every link's audio over the whole duration, in kbps: the chain's bitrate, whatever one link declares.</summary>
	public int Kbps => AudioBytes > 0 && Duration > TimeSpan.Zero ? Rates.Kbps (AudioBytes * 8 / Duration.TotalSeconds) : 0;
}

internal static partial class OggWindow
{
	const int MaxConcurrentChainLinks = 64;
	const int MaxBosHeaderPeek = 64;

	// Audio pages read for a link's start (RFC 7845 §4.5) before a granule is found; past it the start is taken as 0.
	const int MaxStartPages = 64;

	// Pages the fast path walks from a link's first page to its first audio page; more header pages go to the page walk.
	const int MaxLeadPages = 128;

	// The bisection stops once the link's last page is known to lie within this many bytes; those pages are walked.
	const int BisectWindow = 16 * 1024;

	// Pages walked after the bisection before the link must have ended.
	const int MaxTailPages = 256;

	// A link with fewer pages left than this, at its first audio page's size, is walked page by page: a page's
	// header costs at most a read buffer (4 KiB from FileStream), and a bisection probe costs a scan of about half
	// a page, so the walk is cheaper for a few large pages and the bisection for many small ones.
	const int BisectFromPages = 64;

	/// <summary>
	/// Whether the first header page and the last granule page carry different serial numbers, indicating a chained
	/// (or multiplexed) Ogg physical bitstream (#309). Single-link files share one serial number and skip the chain walk.
	/// A chain whose last link reuses the first link's serial is read as one link: RFC 3533 §4 gives every logical
	/// bitstream of a physical bitstream a unique serial, and encoders pick random ones (libopusenc, libvorbis), so
	/// finding such a chain would cost a walk of every file for input the format does not allow.
	/// </summary>
	public static bool IsChained (ReadOnlySpan<byte> headers, ReadOnlySpan<byte> granulePage) =>
		headers.Length >= 27 && granulePage.Length >= 27
			&& BinaryPrimitives.ReadUInt32LittleEndian (headers.Slice (14)) != BinaryPrimitives.ReadUInt32LittleEndian (granulePage.Slice (14));

	/// <summary>
	/// The totals of a chained file in memory (#309), or null for a single logical stream: a file whose first page and
	/// last granule page carry different serials (<see cref="IsChained"/>), or whose serial starts over: a
	/// beginning-of-stream page among its first audio pages (<see cref="RestartsNearStart"/>, from
	/// <c>audioStart</c>, the end of the header pages), or a page sequence that goes back (<see cref="RestartsSequence"/>),
	/// as <c>cat a.opus a.opus</c> writes one.
	/// </summary>
	public static OggChainTotals? ReadChain (ReadOnlySpan<byte> data, ReadOnlySpan<byte> granulePage, OggHeaderKind kind, long audioStart) =>
		Chain (new PageSource (data), data, granulePage, kind, audioStart);

	/// <inheritdoc cref="ReadChain(ReadOnlySpan{byte}, ReadOnlySpan{byte}, OggHeaderKind, long)"/>
	public static OggChainTotals? ReadChain (Stream stream, ReadOnlySpan<byte> headers, ReadOnlySpan<byte> granulePage, OggHeaderKind kind, long audioStart) =>
		Chain (new PageSource (stream), headers, granulePage, kind, audioStart);

	/// <summary>
	/// The duration and audio bytes of a chained Ogg file in memory, summed over its links without decoding audio
	/// (see <see cref="ReadChainTotals"/>), whether or not its pages show it chained. Returns null when no logical
	/// stream of <paramref name="kind"/> is found.
	/// </summary>
	public static OggChainTotals? TryReadChainTotals (ReadOnlySpan<byte> data, OggHeaderKind kind) =>
		ReadChainTotals (new PageSource (data), kind);

	/// <summary>
	/// <see cref="TryReadChainTotals(ReadOnlySpan{byte}, OggHeaderKind)"/> on a seekable stream. A single-stream link
	/// costs its header pages, its first audio page and the pages a bisection probes near its end, not every page.
	/// </summary>
	public static OggChainTotals? TryReadChainTotals (Stream stream, OggHeaderKind kind) =>
		ReadChainTotals (new PageSource (stream), kind);

	static OggChainTotals? Chain (PageSource source, ReadOnlySpan<byte> headers, ReadOnlySpan<byte> granulePage, OggHeaderKind kind, long audioStart)
	{
		if (IsChained (headers, granulePage))
			return ReadChainTotals (source, kind, walkOnly: false);
		if (headers.Length < 27 || granulePage.Length < 27)
			return null;
		var serial = BinaryPrimitives.ReadUInt32LittleEndian (headers.Slice (14));
		var lastSequence = BinaryPrimitives.ReadUInt32LittleEndian (granulePage.Slice (18));
		// The links share their serial, so a link's pages are not the run of its serial: the page walk reads them.
		// The probes look at the audio pages only: the header pages are read already, and a large one would cost a probe
		// that lands in it a read per window.
		return RestartsNearStart (source, serial, audioStart) || RestartsSequence (source, serial, lastSequence, audioStart, source.Length)
			? ReadChainTotals (source, kind, walkOnly: true)
			: null;
	}

	/// <summary>
	/// Whether the pages of <paramref name="serial"/> found at <see cref="RestartProbes"/> points evenly spread over
	/// [<paramref name="from"/>, <paramref name="to"/>), then the last page (<paramref name="lastSequence"/>), show its
	/// page sequence going back, or a beginning-of-stream page past the start: within one logical stream the sequence
	/// only grows (RFC 3533 §6), so the stream starts over. Each probe looks for a page of the serial within one page's
	/// worth of bytes (<see cref="MaxPageBytes"/>), so a large page is found. A false alarm costs only the page walk,
	/// which then finds one link. Probes can still miss a restart: links that share a serial (RFC 3533 §4 wants serials
	/// unique) and restart only between two probes, at sequence numbers that keep rising across them, read as one.
	/// </summary>
	static bool RestartsSequence (PageSource source, uint serial, uint lastSequence, long from, long to)
	{
		// Every single-stream read runs these probes, so their buffers come from the pool.
		var header = ArrayPool<byte>.Shared.Rent (27 + 255);
		var scan = ArrayPool<byte>.Shared.Rent (4096);
		try {
			long previous = -1;
			var step = (to - from) / (RestartProbes + 1);
			for (var probe = 1; probe <= RestartProbes && step > 0; probe++) {
				if (!source.TryFindPageOf (serial, from + step * probe, to, header, scan, out var flags))
					continue;
				if ((flags & (byte)OggPageFlags.BeginOfStream) != 0)
					return true;
				var sequence = BinaryPrimitives.ReadUInt32LittleEndian (header.AsSpan (18));
				if (sequence < previous)
					return true;
				previous = sequence;
			}

			return lastSequence < previous;
		} finally {
			ArrayPool<byte>.Shared.Return (header);
			ArrayPool<byte>.Shared.Return (scan);
		}
	}

	/// <summary>
	/// Whether a beginning-of-stream page of <paramref name="serial"/> comes again within the first
	/// <see cref="LeadRestartPages"/> audio pages, from <paramref name="audioStart"/> (the end of the header pages): a
	/// first link too short for any of the probes (grok's join of a 0.5 s and a 3 s ffmpeg file starts over 13% into
	/// the file) shows here, for a header read per page.
	/// </summary>
	static bool RestartsNearStart (PageSource source, uint serial, long audioStart)
	{
		var header = ArrayPool<byte>.Shared.Rent (27 + 255);
		try {
			var cursor = audioStart;
			for (var page = 0; page < LeadRestartPages && cursor <= source.Length - 27; page++) {
				if (!source.TryReadPageHeader (cursor, header, out var headerSize, out var bodySize, out var flags, out _, out var pageSerial, out _))
					return false;
				if (cursor > 0 && pageSerial == serial && (flags & (byte)OggPageFlags.BeginOfStream) != 0)
					return true;
				cursor += headerSize + bodySize;
			}

			return false;
		} finally {
			ArrayPool<byte>.Shared.Return (header);
		}
	}

	// The pages RestartsNearStart reads.
	const int LeadRestartPages = 64;

	// The points RestartsSequence probes: enough that equal copies, whose probes land at the same phase of each copy
	// when they are few, and a short first link are seen.
	const int RestartProbes = 7;

	sealed class ActiveLink
	{
		public uint Serial;
		public int SampleRate;
		public ushort PreSkip;
		public ulong FlacTotalSamples;
		public int FlacHeaders;
		public ulong LastGranule;
		public int CompletePackets;
		public bool OpenPacket;
		public bool HeadersDone;
		public bool SeenEos;

		// Opus: the granule before the link's first sample (RFC 7845 §4.5), and the samples counted toward finding it.
		public bool StartKnown;
		public ulong StartGranule;
		public ulong DoneSamples;
		public ulong OpenSamples;
		public int AudioPages;
	}

	sealed class ChainTotals
	{
		public double Seconds;
		public long AudioBytes;
		public int AudioLinks;
		public int BosCount;
	}


	/// <summary>
	/// Sums every link of a chained file (#309). Links play one after another, so their durations add; streams
	/// multiplexed into one segment play together, so a segment lasts as long as its longest stream. Each link
	/// lasts from its start to its last granule, less pre-skip for Opus (RFC 7845 §4.3, §4.5). Only links of the
	/// file's codec count: a chain of 2 s of Opus then 3 s of Vorbis reads as 2 s, as ffprobe 9.1 (2.0065 s) and
	/// MediaInfo 26.10 (2.007 s) read it and ffmpeg decodes it (it stops at the Vorbis link).
	/// </summary>
	/// <remarks>
	/// A link that is one logical stream on its own is read by <see cref="TryFastLink"/>: its header pages, its
	/// first audio page and the pages a bisection probes near its end. That is sound because each logical stream
	/// of a physical bitstream has a serial number of its own (RFC 3533 §4), so the link's pages are the run of pages
	/// with its serial. A multiplexed segment, or a link the fast path cannot verify, is read page by page from there
	/// on (<see cref="WalkPages"/>).
	/// </remarks>
	static OggChainTotals? ReadChainTotals (PageSource source, OggHeaderKind kind, bool walkOnly = false)
	{
		var header = new byte[27 + 255];
		var peek = new byte[MaxBosHeaderPeek];
		var totals = new ChainTotals ();
		byte[]? scan = null;

		long position = 0;
		while (!walkOnly && position <= source.Length - 27 && TryFastLink (source, kind, position, totals, header, peek, ref scan, out var next))
			position = next;
		if (position <= source.Length - 27)
			WalkPages (source, kind, position, totals, header, peek);

		if (totals.BosCount < 2 || totals.AudioLinks == 0)
			return null;

		return new OggChainTotals (Durations.FromSeconds (totals.Seconds), totals.AudioBytes);
	}

	// The link's length in seconds: Opus from its start to its last granule less pre-skip (RFC 7845 §4.3), Ogg FLAC
	// from STREAMINFO's total when it has one, and Vorbis from its last granule.
	static double LinkSeconds (OggHeaderKind kind, ActiveLink link)
	{
		if (link.SampleRate <= 0)
			return 0;

		ulong samples = kind switch {
			OggHeaderKind.Opus => link.LastGranule > link.StartGranule && link.LastGranule - link.StartGranule > link.PreSkip
				? link.LastGranule - link.StartGranule - link.PreSkip
				: 0,
			OggHeaderKind.Flac => link.FlacTotalSamples > 0 ? link.FlacTotalSamples : link.LastGranule,
			_ => link.LastGranule,
		};
		return (double)samples / link.SampleRate;
	}

	static ActiveLink? StartLink (PageSource source, OggHeaderKind kind, long position, int headerSize, int bodySize, byte flags, ulong granule, uint serial, ReadOnlySpan<byte> lacing, byte[] peek)
	{
		var bosBody = source.PeekBody (position + headerSize, Math.Min (bodySize, MaxBosHeaderPeek), peek);
		if (!TryParseLinkHeader (bosBody, kind, out var sampleRate, out var preSkip, out var flacTotalSamples, out var flacHeaders))
			return null;

		var link = new ActiveLink {
			Serial = serial,
			SampleRate = sampleRate,
			PreSkip = preSkip,
			FlacTotalSamples = flacTotalSamples,
			FlacHeaders = flacHeaders,
			SeenEos = (flags & (byte)OggPageFlags.EndOfStream) != 0,
		};
		CountLacing (lacing, (flags & (byte)OggPageFlags.Continuation) != 0, ref link.CompletePackets, ref link.OpenPacket);
		link.HeadersDone = HeaderPacketsComplete (kind, link.CompletePackets);
		if (granule != ulong.MaxValue)
			link.LastGranule = granule;
		return link;
	}

	/// <summary>
	/// Folds a page of <paramref name="link"/> after its first into it, and returns whether it holds audio, so its
	/// bytes count toward the link's audio bytes.
	/// </summary>
	static bool AddLinkPage (PageSource source, OggHeaderKind kind, ActiveLink link, long bodyOffset, int bodySize, ReadOnlySpan<byte> lacing, byte flags, ulong granule, byte[] peek)
	{
		var isContinued = (flags & (byte)OggPageFlags.Continuation) != 0;
		var audio = link.HeadersDone;
		if (!audio) {
			var startsAudio = false;
			if (!isContinued && !link.OpenPacket) {
				if (kind == OggHeaderKind.Flac && OggPageHelper.EndsOggFlacHeaders (link.FlacHeaders, link.CompletePackets, lacing.Length)) {
					startsAudio = true;
				} else if (kind == OggHeaderKind.Vorbis && link.CompletePackets >= 2) {
					if (bodySize <= 0) {
						startsAudio = true;
					} else {
						var first = source.PeekBody (bodyOffset, 1, peek);
						startsAudio = first.Length > 0 && first[0] is not (1 or 3 or 5);
					}
				} else if (kind == OggHeaderKind.Flac && bodySize > 0) {
					var first = source.PeekBody (bodyOffset, 1, peek);
					startsAudio = first.Length > 0
						? first[0] == 0xFF
						: HeadersDone (kind, link.CompletePackets, link.OpenPacket, link.FlacHeaders);
				}
			}

			if (startsAudio) {
				link.HeadersDone = true;
				audio = true;
			} else {
				CountLacing (lacing, isContinued, ref link.CompletePackets, ref link.OpenPacket);
				link.HeadersDone = HeaderPacketsComplete (kind, link.CompletePackets);
			}
		}

		if (audio && kind == OggHeaderKind.Opus)
			TrackOpusStart (source, link, bodyOffset, lacing, isContinued, granule, peek);
		if (granule != ulong.MaxValue)
			link.LastGranule = granule;
		if ((flags & (byte)OggPageFlags.EndOfStream) != 0)
			link.SeenEos = true;
		return audio;
	}

	/// <summary>
	/// Finds where an Opus link starts (RFC 7845 §4.5): the granule of its first audio page with a completed packet,
	/// less the samples the packets completed so far decode to, or 0 when the granule is below them (an
	/// end-of-stream page that trims the end). A link cut from a longer stream, or one whose granules run on from the
	/// link before it, starts above 0. ffmpeg's decoded sample count of chain_nooffset.opus agrees exactly.
	/// </summary>
	static void TrackOpusStart (PageSource source, ActiveLink link, long bodyOffset, ReadOnlySpan<byte> lacing, bool continued, ulong granule, byte[] peek)
	{
		if (link.StartKnown)
			return;

		// Each packet's TOC is taken from its own bytes (RFC 6716 §3.1), so an empty packet decodes to no sample and a
		// 1-byte packet does not borrow the next packet's byte. A body up to WholeBodyPeek is read in one go, as a page
		// of many small packets would otherwise cost a read each; a larger one, of a few large packets, is peeked at
		// each packet's start, so its audio is not read.
		var bodySize = 0;
		foreach (var segment in lacing)
			bodySize += segment;
		var whole = bodySize <= WholeBodyPeek;
		var rented = whole ? ArrayPool<byte>.Shared.Rent (Math.Max (bodySize, 1)) : null;
		try {
			var body = whole ? source.PeekBody (bodyOffset, bodySize, rented!) : default;
			var offset = 0;
			var start = 0;
			var startedHere = false;
			for (var i = 0; i < lacing.Length; i++) {
				if (i > 0 ? lacing[i - 1] < 255 : !continued) {
					start = offset;
					startedHere = true;
				}

				offset += lacing[i];
				if (lacing[i] < 255) {
					if (startedHere)
						link.OpenSamples = PacketSamples (source, bodyOffset, body, whole, start, offset - start, peek);
					link.DoneSamples += link.OpenSamples;
					link.OpenSamples = 0;
					startedHere = false;
				}
			}

			// A packet that starts here and goes on to the next page: its TOC is in the bytes it has here.
			if (startedHere)
				link.OpenSamples = PacketSamples (source, bodyOffset, body, whole, start, offset - start, peek);
		} finally {
			if (rented is not null)
				ArrayPool<byte>.Shared.Return (rented);
		}

		link.AudioPages++;
		// A granule on a page that completes no packet (an empty page some muxers end a stream with) counts no sample
		// toward the start, so it does not place it.
		if (granule != ulong.MaxValue && link.DoneSamples > 0) {
			link.StartGranule = granule >= link.DoneSamples ? granule - link.DoneSamples : 0;
			link.StartKnown = true;
		} else if (link.AudioPages >= MaxStartPages) {
			link.StartKnown = true;
		}
	}

	// The page bodies TrackOpusStart reads whole: an Opus page of 20 ms packets is a few KB.
	const int WholeBodyPeek = 16 * 1024;

	// The samples the packet of length bytes at start in the page body decodes to, from its first two bytes at most:
	// from the body read whole, else peeked.
	static ulong PacketSamples (PageSource source, long bodyOffset, ReadOnlySpan<byte> body, bool whole, int start, int length, byte[] peek)
	{
		if (length <= 0)
			return 0;
		var toc = whole
			? (start < body.Length ? body.Slice (start, Math.Min (Math.Min (2, length), body.Length - start)) : default)
			: source.PeekBody (bodyOffset + start, Math.Min (2, length), peek);
		return toc.IsEmpty ? 0 : OpusPacketSamples (toc);
	}

	/// <summary>
	/// The granule before the first sample of the Opus stream of <paramref name="serial"/> whose audio pages start at
	/// <paramref name="audioStart"/>: its first audio granule less the samples the packets completed by then decode to
	/// (RFC 7845 §4.5), 0 when that page is end-trimmed or no granule comes within <see cref="MaxStartPages"/>. A
	/// stream cut from a live stream or a chain starts past 0; an encoder's own stream starts at 0.
	/// </summary>
	public static ulong OpusStartGranule (ReadOnlySpan<byte> data, long audioStart, uint serial) =>
		OpusStart (new PageSource (data), audioStart, serial);

	/// <inheritdoc cref="OpusStartGranule(ReadOnlySpan{byte}, long, uint)"/>
	public static ulong OpusStartGranule (Stream stream, long audioStart, uint serial) =>
		OpusStart (new PageSource (stream), audioStart, serial);

	static ulong OpusStart (PageSource source, long position, uint serial)
	{
		var header = new byte[27 + 255];
		var peek = new byte[MaxBosHeaderPeek];
		var link = new ActiveLink { Serial = serial };
		while (!link.StartKnown && position <= source.Length - 27
			&& source.TryReadPageHeader (position, header, out var headerSize, out var bodySize, out var flags, out var granule, out var pageSerial, out var segmentCount)) {
			// A multiplexed stream's pages are not this stream's.
			if (pageSerial == serial)
				TrackOpusStart (source, link, position + headerSize, header.AsSpan (27, segmentCount), (flags & (byte)OggPageFlags.Continuation) != 0, granule, peek);
			position += headerSize + bodySize;
		}

		return link.StartKnown ? link.StartGranule : 0;
	}

	/// <summary>
	/// The samples an Opus packet decodes to at 48 kHz (RFC 6716 §3.1): the frame size from the TOC byte's
	/// configuration, times the frame count from its last two bits (code 3 gives the count in the next byte).
	/// </summary>
	static ulong OpusPacketSamples (ReadOnlySpan<byte> packet)
	{
		if (packet.IsEmpty)
			return 0;

		var config = packet[0] >> 3;
		var frame = config switch {
			< 12 => (config & 3) switch { 0 => 480, 1 => 960, 2 => 1920, _ => 2880 },
			< 16 => (config & 1) == 0 ? 480 : 960,
			_ => (config & 3) switch { 0 => 120, 1 => 240, 2 => 480, _ => 960 },
		};
		var frames = (packet[0] & 3) switch {
			0 => 1,
			1 or 2 => 2,
			_ => packet.Length > 1 ? packet[1] & 0x3F : 0,
		};
		return (ulong)(frame * frames);
	}

	/// <summary>
	/// Reads the link that starts with the beginning-of-stream page at <paramref name="position"/> when it is one
	/// logical stream on its own, and adds it to <paramref name="totals"/>. Returns false, adding nothing, for a link
	/// of another codec, a multiplexed segment (a second beginning-of-stream page right after the first), or pages
	/// that do not form a run of this serial ending where a next link or the file starts; the page walk reads it.
	/// </summary>
	static bool TryFastLink (PageSource source, OggHeaderKind kind, long position, ChainTotals totals, byte[] header, byte[] peek, ref byte[]? scan, out long next)
	{
		next = position;
		if (!source.TryReadPageHeader (position, header, out var headerSize, out var bodySize, out var flags, out var granule, out var serial, out var segmentCount)
			|| (flags & (byte)OggPageFlags.BeginOfStream) == 0)
			return false;

		var link = StartLink (source, kind, position, headerSize, bodySize, flags, granule, serial, header.AsSpan (27, segmentCount), peek);
		if (link is null)
			return false;

		long audioStart = -1;
		long audioPageSize = 0;
		var lastPage = position;
		var cursor = position + headerSize + bodySize;
		long end = -1;

		// The header pages, and the audio pages until the link's start is known.
		var pages = 0;
		while (end < 0) {
			if (link.SeenEos || cursor > source.Length - 27) {
				end = Math.Min (cursor, source.Length);
				break;
			}

			if (!source.TryReadPageHeader (cursor, header, out headerSize, out bodySize, out flags, out granule, out var pageSerial, out segmentCount))
				return false;
			if (pageSerial != serial) {
				// A beginning-of-stream page straight after ours is a multiplexed group; after our other pages it starts the next link.
				if ((flags & (byte)OggPageFlags.BeginOfStream) == 0 || pages == 0)
					return false;
				end = cursor;
				break;
			}

			// Our serial starting over is a link that repeats it (cat a.opus a.opus): the page walk reads those.
			if ((flags & (byte)OggPageFlags.BeginOfStream) != 0)
				return false;

			if (AddLinkPage (source, kind, link, cursor + headerSize, bodySize, header.AsSpan (27, segmentCount), flags, granule, peek) && audioStart < 0) {
				audioStart = cursor;
				audioPageSize = headerSize + bodySize;
			}
			lastPage = cursor;
			cursor += headerSize + bodySize;
			if (audioStart >= 0 && (kind != OggHeaderKind.Opus || link.StartKnown) && !link.SeenEos)
				break;
			if (++pages > MaxLeadPages)
				return false;
		}

		if (end < 0) {
			// Bisect for the link's last page: a page with this serial lies before the end, any other page after it.
			var low = lastPage;
			var high = source.Length;
			var bisect = audioPageSize > 0 && (high - low) / audioPageSize >= BisectFromPages;
			while (bisect && high - low > BisectWindow) {
				var middle = low + (high - low) / 2;
				scan ??= new byte[4096];
				if (!source.TryFindPage (middle, high, header, scan, out var found, out var foundSerial))
					high = middle;
				else if (foundSerial == serial)
					low = found;
				else
					high = found;
			}

			// Walk the last pages for the final granule and the end-of-stream page.
			cursor = low;
			var tail = 0;
			var tailGranule = false;
			uint lastSequence = 0;
			while (true) {
				if (cursor > source.Length - 27) {
					end = Math.Min (cursor, source.Length);
					break;
				}

				if (!source.TryReadPageHeader (cursor, header, out headerSize, out bodySize, out flags, out granule, out var pageSerial, out segmentCount))
					return false;
				if (pageSerial != serial) {
					if ((flags & (byte)OggPageFlags.BeginOfStream) == 0)
						return false;
					end = cursor;
					break;
				}

				if ((flags & (byte)OggPageFlags.BeginOfStream) != 0)
					return false;
				lastSequence = BinaryPrimitives.ReadUInt32LittleEndian (header.AsSpan (18));

				if (cursor > lastPage) {
					AddLinkPage (source, kind, link, cursor + headerSize, bodySize, header.AsSpan (27, segmentCount), flags, granule, peek);
					tailGranule |= granule != ulong.MaxValue;
				}
				cursor += headerSize + bodySize;
				if (link.SeenEos) {
					end = Math.Min (cursor, source.Length);
					break;
				}

				if (bisect && ++tail > MaxTailPages)
					return false;
			}

			// The bisection landed on pages where no packet finishes (granule -1, RFC 3533 §6), such as an empty
			// end-of-stream page: the link's last granule is on a page before them, which the page walk reads.
			if (bisect && !tailGranule)
				return false;

			// The bisection took the run of our serial on trust; a copy of this link with the same serial inside it
			// (cat a.opus a.opus b.opus) shows as its sequence starting over, and the page walk then reads the copies.
			if (bisect && RestartsSequence (source, serial, lastSequence, position, end))
				return false;
		}

		// Whatever follows the link is the next link's first page or the end of the file.
		if (end <= source.Length - 27
			&& (!source.TryReadPageHeader (end, header, out _, out _, out flags, out _, out _, out _) || (flags & (byte)OggPageFlags.BeginOfStream) == 0))
			return false;

		totals.BosCount++;
		totals.AudioLinks++;
		totals.Seconds += LinkSeconds (kind, link);
		if (audioStart >= 0)
			totals.AudioBytes += end - audioStart;
		next = end;
		return true;
	}

	/// <summary>
	/// Reads the rest of the file page by page from <paramref name="position"/>: every page's header, and the body
	/// prefix that tells a link's headers from its audio.
	/// </summary>
	static void WalkPages (PageSource source, OggHeaderKind kind, long position, ChainTotals totals, byte[] headerBuffer, byte[] peekBuffer)
	{
		var activeLinks = new List<ActiveLink> (2);
		var segmentHasNonBos = false;

		void FlushSegment ()
		{
			if (activeLinks.Count == 0) {
				segmentHasNonBos = false;
				return;
			}

			// Concurrent (multiplexed) streams in one segment play in parallel (max duration); sequential chained
			// segments play one after another (sum of segment durations).
			double segmentMaxSeconds = 0;
			for (var i = 0; i < activeLinks.Count; i++) {
				totals.AudioLinks++;
				var linkSeconds = LinkSeconds (kind, activeLinks[i]);
				if (linkSeconds > segmentMaxSeconds)
					segmentMaxSeconds = linkSeconds;
			}

			totals.Seconds += segmentMaxSeconds;
			activeLinks.Clear ();
			segmentHasNonBos = false;
		}

		byte[]? scan = null;
		while (position <= source.Length - 27) {
			if (!source.TryReadPageHeader (position, headerBuffer, out var headerSize, out var bodySize, out var flags, out var granule, out var serial, out var segmentCount)) {
				// Bytes that start no page: resync at the next page within a page's length (RFC 3533 §6), as the
				// granule search does. A fast link that meets them is walked here.
				scan ??= new byte[4096];
				if (!source.TryFindPage (position + 1, source.Length, headerBuffer, scan, out var found, out _))
					break;
				position = found;
				continue;
			}

			var bodyOffset = position + headerSize;
			var fullPageSize = (long)headerSize + bodySize;
			var pageBytesInFile = Math.Min (fullPageSize, source.Length - position);
			var lacing = headerBuffer.AsSpan (27, segmentCount);

			if ((flags & (byte)OggPageFlags.BeginOfStream) != 0) {
				totals.BosCount++;
				if (segmentHasNonBos) {
					FlushSegment ();
				} else {
					for (var i = 0; i < activeLinks.Count; i++) {
						if (activeLinks[i].SeenEos || activeLinks[i].Serial == serial) {
							FlushSegment ();
							break;
						}
					}
				}

				var link = activeLinks.Count < MaxConcurrentChainLinks
					? StartLink (source, kind, position, headerSize, bodySize, flags, granule, serial, lacing, peekBuffer)
					: null;
				if (link is not null)
					activeLinks.Add (link);
			} else {
				segmentHasNonBos = true;
				ActiveLink? link = null;
				for (var i = 0; i < activeLinks.Count; i++) {
					if (activeLinks[i].Serial == serial && !activeLinks[i].SeenEos) {
						link = activeLinks[i];
						break;
					}
				}

				if (link is not null && AddLinkPage (source, kind, link, bodyOffset, bodySize, lacing, flags, granule, peekBuffer))
					totals.AudioBytes += pageBytesInFile;
			}

			if (fullPageSize <= 0 || position + fullPageSize > source.Length)
				break;
			position += fullPageSize;
		}

		FlushSegment ();
	}

	static bool TryParseLinkHeader (
		ReadOnlySpan<byte> bosBody,
		OggHeaderKind kind,
		out int sampleRate,
		out ushort preSkip,
		out ulong flacTotalSamples,
		out int flacHeaders)
	{
		sampleRate = 0;
		preSkip = 0;
		flacTotalSamples = 0;
		flacHeaders = 0;

		switch (kind) {
			case OggHeaderKind.Opus:
				if (bosBody.Length < 12 || !bosBody.Slice (0, 8).SequenceEqual ("OpusHead"u8))
					return false;
				sampleRate = 48000;
				preSkip = BinaryPrimitives.ReadUInt16LittleEndian (bosBody.Slice (10, 2));
				return true;

			case OggHeaderKind.Vorbis:
				if (bosBody.Length < 30 || bosBody[0] != 1 || !bosBody.Slice (1, 6).SequenceEqual ("vorbis"u8)
					|| BinaryPrimitives.ReadUInt32LittleEndian (bosBody.Slice (7, 4)) != 0 || bosBody[11] == 0)
					return false;
				sampleRate = (int)BinaryPrimitives.ReadUInt32LittleEndian (bosBody.Slice (12, 4));
				return true;

			case OggHeaderKind.Flac:
				// 0x7F "FLAC" major(1) minor(1) headerCount(2) "fLaC" blockHeader(4) STREAMINFO(34) = 51 bytes.
				if (bosBody.Length < 51 || bosBody[0] != 0x7F || !bosBody.Slice (1, 4).SequenceEqual ("FLAC"u8)
					|| !bosBody.Slice (9, 4).SequenceEqual ("fLaC"u8) || (bosBody[13] & 0x7F) != 0)
					return false;
				var blockSize = (bosBody[14] << 16) | (bosBody[15] << 8) | bosBody[16];
				if (blockSize != 34)
					return false;
				flacHeaders = OggPageHelper.OggFlacHeaderPackets (bosBody);
				var packed = BinaryPrimitives.ReadUInt64BigEndian (bosBody.Slice (27, 8));
				sampleRate = (int)((packed >> 44) & 0xFFFFF);
				flacTotalSamples = packed & 0xFFFFFFFFF;
				return true;

			default:
				return false;
		}
	}

	readonly ref struct PageSource
	{
		readonly ReadOnlySpan<byte> _span;
		readonly Stream? _stream;

		public PageSource (ReadOnlySpan<byte> span)
		{
			_span = span;
			_stream = null;
			Length = span.Length;
		}

		public PageSource (Stream stream)
		{
			_span = default;
			_stream = stream;
			Length = stream.Length;
		}

		public long Length { get; }

		public bool TryReadPageHeader (
			long position,
			byte[] buffer,
			out int headerSize,
			out int bodySize,
			out byte flags,
			out ulong granule,
			out uint serial,
			out int segmentCount)
		{
			headerSize = 0;
			bodySize = 0;
			flags = 0;
			granule = 0;
			serial = 0;
			segmentCount = 0;

			if (position < 0 || position > Length - 27)
				return false;

			ReadOnlySpan<byte> fixedHeader;
			if (_stream is null) {
				fixedHeader = _span.Slice ((int)position, 27);
			} else {
				_stream.Position = position;
				if (StreamBytes.Read (_stream, buffer, 0, 27) != 27)
					return false;
				fixedHeader = buffer.AsSpan (0, 27);
			}

			if (fixedHeader[0] != (byte)'O' || fixedHeader[1] != (byte)'g' || fixedHeader[2] != (byte)'g' || fixedHeader[3] != (byte)'S' || fixedHeader[4] != 0)
				return false;

			segmentCount = fixedHeader[26];
			headerSize = 27 + segmentCount;
			if (position + headerSize > Length)
				return false;

			flags = fixedHeader[5];
			granule = BinaryPrimitives.ReadUInt64LittleEndian (fixedHeader.Slice (6, 8));
			serial = BinaryPrimitives.ReadUInt32LittleEndian (fixedHeader.Slice (14, 4));

			// The span path fills the buffer as the stream path does, so a caller reads the header from it either way.
			if (_stream is null) {
				_span.Slice ((int)position, 27 + segmentCount).CopyTo (buffer);
			} else if (segmentCount > 0 && StreamBytes.Read (_stream, buffer, 27, segmentCount) != segmentCount) {
				return false;
			}

			for (var i = 0; i < segmentCount; i++)
				bodySize += buffer[27 + i];
			return true;
		}

		/// <summary>
		/// The first page that starts at or after <paramref name="from"/> and before <paramref name="limit"/>: a capture
		/// pattern whose header reads as a page (RFC 3533 §6) and is followed by the next page's capture pattern or the
		/// end of the file, so the pattern inside packet data is not taken for a page. Within a run of pages one starts
		/// within <see cref="MaxPageBytes"/> of any offset.
		/// </summary>
		public bool TryFindPage (long from, long limit, byte[] header, byte[] scan, out long found, out uint serial)
		{
			found = -1;
			serial = 0;
			// A page may start as late as Length - 27: an empty page is the 27-byte header alone.
			var stop = Math.Min (limit, Math.Min (from + MaxPageBytes, Length - 26));
			var at = from;
			while (at < stop) {
				var take = (int)Math.Min (scan.Length, Length - at);
				ReadOnlySpan<byte> window;
				if (_stream is null) {
					window = _span.Slice ((int)at, take);
				} else {
					_stream.Position = at;
					take = StreamBytes.Read (_stream, scan, 0, take);
					window = scan.AsSpan (0, take);
				}

				// Every pattern in the window is tried before the next window is read, so packet data full of
				// capture patterns costs a header read each, not a window each.
				for (var offset = 0; offset < take;) {
					var hit = window.Slice (offset).IndexOf ("OggS"u8);
					if (hit < 0)
						break;
					var candidate = at + offset + hit;
					if (candidate >= stop)
						return false;
					if (IsPage (candidate, header, out serial)) {
						found = candidate;
						return true;
					}

					offset += hit + 1;
				}

				if (take < 4)
					break;
				// The next window overlaps this one by 3 bytes, so a pattern across the seam is found.
				at += take - 3;
			}

			return false;
		}

		/// <summary>
		/// The first page of <paramref name="serial"/> that starts at or after <paramref name="from"/>, within one page's
		/// worth of bytes and before <paramref name="limit"/>, its header left in <paramref name="header"/>: a header that
		/// parses and names the stream's 32-bit serial is taken as its page. A header is read per candidate.
		/// </summary>
		public bool TryFindPageOf (uint serial, long from, long limit, byte[] header, byte[] scan, out byte flags)
		{
			flags = 0;
			// A page starts within MaxPageBytes of any offset in a run of pages; a window at a time is read until one of
			// the serial is found, so a large page costs a few more windows and a small one only the first.
			var stop = Math.Min (limit, Math.Min (from + MaxPageBytes, Length - 26));
			for (var at = from; at < stop;) {
				var take = (int)Math.Min (scan.Length, Length - at);
				ReadOnlySpan<byte> window;
				if (_stream is null) {
					window = _span.Slice ((int)at, take);
				} else {
					_stream.Position = at;
					take = StreamBytes.Read (_stream, scan, 0, take);
					window = scan.AsSpan (0, take);
				}

				for (var offset = 0; offset < take;) {
					var hit = window.Slice (offset).IndexOf ("OggS"u8);
					if (hit < 0)
						break;
					var candidate = at + offset + hit;
					if (candidate >= stop)
						return false;
					if (TryReadPageHeader (candidate, header, out _, out _, out flags, out _, out var pageSerial, out _) && pageSerial == serial)
						return true;
					offset += hit + 1;
				}

				if (take < 4)
					break;
				// The next window overlaps this one by 3 bytes, so a pattern across the seam is found.
				at += take - 3;
			}

			return false;
		}

		bool IsPage (long position, byte[] header, out uint serial)
		{
			serial = 0;
			if (!TryReadPageHeader (position, header, out var headerSize, out var bodySize, out var flags, out _, out var pageSerial, out _)
				|| (flags & ~0x07) != 0)
				return false;

			var next = position + headerSize + bodySize;
			if (next > Length)
				return false;
			if (next <= Length - 4) {
				Span<byte> capture = stackalloc byte[4];
				if (_stream is null) {
					_span.Slice ((int)next, 4).CopyTo (capture);
				} else {
					_stream.Position = next;
					var read = StreamBytes.Read (_stream, header, 0, 4);
					if (read != 4)
						return false;
					header.AsSpan (0, 4).CopyTo (capture);
				}

				if (!capture.SequenceEqual ("OggS"u8))
					return false;
			}

			serial = pageSerial;
			return true;
		}

		public ReadOnlySpan<byte> PeekBody (long bodyOffset, int count, byte[] buffer)
		{
			if (count <= 0 || bodyOffset < 0 || bodyOffset >= Length)
				return [];

			var take = Math.Min (count, (int)Math.Min (buffer.Length, Length - bodyOffset));
			if (_stream is null)
				return _span.Slice ((int)bodyOffset, take);

			if (_stream.Position != bodyOffset)
				_stream.Position = bodyOffset;
			var read = StreamBytes.Read (_stream, buffer, 0, take);
			return buffer.AsSpan (0, read);
		}
	}
}
