// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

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
}

internal static partial class OggWindow
{
	const int MaxConcurrentChainLinks = 64;
	const int MaxBosHeaderPeek = 64;

	/// <summary>
	/// Whether the first header page and the last granule page carry different serial numbers, indicating a chained
	/// (or multiplexed) Ogg physical bitstream (#309). Single-link files share one serial number and skip the chain walk.
	/// </summary>
	public static bool IsChained (ReadOnlySpan<byte> headers, ReadOnlySpan<byte> granulePage) =>
		headers.Length >= 27 && granulePage.Length >= 27
			&& BinaryPrimitives.ReadUInt32LittleEndian (headers.Slice (14)) != BinaryPrimitives.ReadUInt32LittleEndian (granulePage.Slice (14));

	/// <summary>
	/// Walks the page headers of a chained Ogg file in memory without decoding audio payloads, summing each logical
	/// stream's duration (from its own last granule position, minus pre-skip for Opus) and total audio bytes (#309).
	/// Returns null when no logical stream of <paramref name="kind"/> is found.
	/// </summary>
	public static OggChainTotals? TryReadChainTotals (ReadOnlySpan<byte> data, OggHeaderKind kind) =>
		ReadChainTotals (new PageSource (data), kind);

	/// <summary>
	/// <see cref="TryReadChainTotals(ReadOnlySpan{byte}, OggHeaderKind)"/> on a seekable stream: only page headers and
	/// the identification prefix of each link's beginning-of-stream page are read; audio bodies are skipped by seeking.
	/// </summary>
	public static OggChainTotals? TryReadChainTotals (Stream stream, OggHeaderKind kind) =>
		ReadChainTotals (new PageSource (stream), kind);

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
	}

	// Matches OggWindow.ShouldStop: Opus stops at 2 complete packets and Vorbis at 3 (even if a trailing packet is open).
	// Ogg FLAC stops only at an empty post-header page (EndsOggFlacHeaders) or a fresh page starting with FLAC sync 0xFF.
	static bool IsLinkHeadersDone (OggHeaderKind kind, int complete) =>
		kind switch {
			OggHeaderKind.Opus => complete >= 2,
			OggHeaderKind.Vorbis => complete >= 3,
			_ => false,
		};

	static OggChainTotals? ReadChainTotals (PageSource source, OggHeaderKind kind)
	{
		var headerBuffer = new byte[27 + 255];
		var peekBuffer = new byte[MaxBosHeaderPeek];
		var activeLinks = new List<ActiveLink> (2);
		double totalSeconds = 0;
		long totalAudioBytes = 0;
		var audioLinks = 0;
		var bosCount = 0;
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
				var link = activeLinks[i];
				audioLinks++;
				if (link.SampleRate <= 0)
					continue;

				ulong samples = kind switch {
					OggHeaderKind.Opus => link.LastGranule > link.PreSkip ? link.LastGranule - link.PreSkip : 0,
					OggHeaderKind.Flac => link.FlacTotalSamples > 0 ? link.FlacTotalSamples : link.LastGranule,
					_ => link.LastGranule,
				};
				var linkSeconds = (double)samples / link.SampleRate;
				if (linkSeconds > segmentMaxSeconds)
					segmentMaxSeconds = linkSeconds;
			}

			totalSeconds += segmentMaxSeconds;
			activeLinks.Clear ();
			segmentHasNonBos = false;
		}

		long position = 0;
		while (position <= source.Length - 27) {
			if (!source.TryReadPageHeader (position, headerBuffer, out var headerSize, out var bodySize, out var flags, out var granule, out var serial, out var segmentCount))
				break;

			var bodyOffset = position + headerSize;
			var fullPageSize = (long)headerSize + bodySize;
			var pageBytesInFile = Math.Min (fullPageSize, source.Length - position);
			var lacing = headerBuffer.AsSpan (27, segmentCount);
			var isBos = (flags & (byte)OggPageFlags.BeginOfStream) != 0;
			var isEos = (flags & (byte)OggPageFlags.EndOfStream) != 0;
			var isContinued = (flags & (byte)OggPageFlags.Continuation) != 0;

			if (isBos) {
				bosCount++;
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

				var bosBody = source.PeekBody (bodyOffset, Math.Min (bodySize, MaxBosHeaderPeek), peekBuffer);
				if (TryParseLinkHeader (bosBody, kind, out var sampleRate, out var preSkip, out var flacTotalSamples, out var flacHeaders)
					&& activeLinks.Count < MaxConcurrentChainLinks) {
					var link = new ActiveLink {
						Serial = serial,
						SampleRate = sampleRate,
						PreSkip = preSkip,
						FlacTotalSamples = flacTotalSamples,
						FlacHeaders = flacHeaders,
						SeenEos = isEos,
					};
					CountLacing (lacing, isContinued, ref link.CompletePackets, ref link.OpenPacket);
					link.HeadersDone = IsLinkHeadersDone (kind, link.CompletePackets);
					if (granule != ulong.MaxValue)
						link.LastGranule = granule;
					activeLinks.Add (link);
				}
			} else {
				segmentHasNonBos = true;
				ActiveLink? link = null;
				for (var i = 0; i < activeLinks.Count; i++) {
					if (activeLinks[i].Serial == serial && !activeLinks[i].SeenEos) {
						link = activeLinks[i];
						break;
					}
				}

				if (link is not null) {
					if (link.HeadersDone) {
						totalAudioBytes += pageBytesInFile;
					} else {
						var startsAudio = false;
						if (!isContinued && !link.OpenPacket) {
							if (kind == OggHeaderKind.Flac && OggPageHelper.EndsOggFlacHeaders (link.FlacHeaders, link.CompletePackets, segmentCount)) {
								startsAudio = true;
							} else if (kind == OggHeaderKind.Vorbis && link.CompletePackets >= 2) {
								if (bodySize <= 0) {
									startsAudio = true;
								} else {
									var first = source.PeekBody (bodyOffset, 1, peekBuffer);
									startsAudio = first.Length > 0 && first[0] is not (1 or 3 or 5);
								}
							} else if (kind == OggHeaderKind.Flac && bodySize > 0) {
								var first = source.PeekBody (bodyOffset, 1, peekBuffer);
								startsAudio = first.Length > 0
									? first[0] == 0xFF
									: HeadersDone (kind, link.CompletePackets, link.OpenPacket, link.FlacHeaders);
							}
						}

						if (startsAudio) {
							link.HeadersDone = true;
							totalAudioBytes += pageBytesInFile;
						} else {
							CountLacing (lacing, isContinued, ref link.CompletePackets, ref link.OpenPacket);
							link.HeadersDone = IsLinkHeadersDone (kind, link.CompletePackets);
						}
					}

					if (granule != ulong.MaxValue)
						link.LastGranule = granule;
					if (isEos)
						link.SeenEos = true;
				}
			}

			if (fullPageSize <= 0 || position + fullPageSize > source.Length)
				break;
			position += fullPageSize;
		}

		FlushSegment ();

		if (bosCount < 2 || audioLinks == 0)
			return null;

		return new OggChainTotals (Durations.FromSeconds (totalSeconds), totalAudioBytes);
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

			if (_stream is null) {
				_span.Slice ((int)position + 27, segmentCount).CopyTo (buffer.AsSpan (27));
			} else if (segmentCount > 0 && StreamBytes.Read (_stream, buffer, 27, segmentCount) != segmentCount) {
				return false;
			}

			for (var i = 0; i < segmentCount; i++)
				bodySize += buffer[27 + i];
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
