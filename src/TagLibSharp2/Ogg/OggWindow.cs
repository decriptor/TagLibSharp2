// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Core;

namespace TagLibSharp2.Ogg;

/// <summary>Which header packets a windowed Ogg read keeps.</summary>
enum OggHeaderKind
{
	Vorbis,
	Opus,
	Flac
}

/// <summary>
/// Reads Ogg header pages and, when duration needs it, the page the duration comes from (<see cref="ReadGranulePage"/>).
/// Audio pages in between are not copied.
/// </summary>
internal static partial class OggWindow
{
	public const int MaxPageBytes = 27 + 255 + (255 * 255);

	/// <summary>
	/// How far from the end the page a duration comes from may start: two maximum pages, enough to step back past a
	/// -1 page of the largest size to the page before it. A tail of junk or of a long run of -1 pages costs a bounded
	/// read, not the whole file. ffprobe gives up sooner, black-box: a granule page more than about 64 KB from the
	/// end reads as N/A (F/cap in the fix report).
	/// </summary>
	public const int StepBackBytes = 2 * MaxPageBytes;

	readonly struct PageHeader
	{
		public PageHeader (byte[] prefix, int bodySize, bool continued, byte[] lacing)
		{
			Prefix = prefix;
			BodySize = bodySize;
			Continued = continued;
			Lacing = lacing;
		}

		public byte[] Prefix { get; }

		public int BodySize { get; }

		public bool Continued { get; }

		public byte[] Lacing { get; }

		// The first page of a logical stream; after the first page, the first page of a chained file's next link.
		public bool BeginsStream => (Prefix[5] & (byte)OggPageFlags.BeginOfStream) != 0;
	}

	public static byte[] ReadHeaders (Stream stream, OggHeaderKind kind) =>
		ReadHeaders (stream, kind, skipPictures: false);

	public static byte[] ReadHeaders (Stream stream, OggHeaderKind kind, bool skipPictures) =>
		ReadHeaders (stream, kind, skipPictures, out _);

	/// <summary>
	/// <see cref="ReadHeaders(Stream, OggHeaderKind, bool)"/>, and <paramref name="headerEnd"/>: the offset in the stream
	/// where the audio pages start. A skip read rebuilds the header pages shorter than the file holds them, so the
	/// returned bytes cannot say it.
	/// </summary>
	public static byte[] ReadHeaders (Stream stream, OggHeaderKind kind, bool skipPictures, out long headerEnd)
	{
		if (skipPictures) {
			var stripped = ReadHeadersSkipping (stream, kind, out var fullRead, out headerEnd);
			if (!fullRead)
				return stripped;
			// The packet scan would stop or fail on these pages before their pictures matter, or a dropped value was
			// not a picture: the pages are read as they are, and the caller forgets the pictures they hold.
		}

		var pages = ReadHeaders (stream, kind, out _);
		headerEnd = pages.Length;
		return pages;
	}

	/// <summary>
	/// The header pages, as <see cref="ReadHeaders(Stream, OggHeaderKind)"/> reads them, and whether the file ended inside
	/// a header packet at a page the end of the file cuts short, which the header pages leave out
	/// (<see cref="OggPageHelper.IsPageCutShort(ReadOnlySpan{byte}, long)"/>). A save refuses such a file (#199). A
	/// packet left open by the last whole page is in the header pages, and the packet walk over them tells it.
	/// </summary>
	public static byte[] ReadHeaders (Stream stream, OggHeaderKind kind, out bool headerCut)
	{
		headerCut = false;
		if (stream.Position != 0)
			stream.Position = 0;

		using var kept = new MemoryStream ();
		var complete = 0;
		var open = false;
		var flacHeaders = 0;
		while (stream.Position < stream.Length) {
			var pageAt = stream.Position;
			if (!TryReadHeader (stream, out var header)) {
				var left = stream.Length - pageAt;
				var head = StreamBytes.ReadAtMost (stream, (int)Math.Min (left, 27 + 255));
				headerCut = !HeadersDone (kind, complete, open, flacHeaders)
					&& !OggPageHelper.BeginsLink (head)
					&& OggPageHelper.IsPageCutShort (head, left);
				stream.Position = pageAt;
				break;
			}

			// The next link of a chained file ends the first link's header pages, as the packet scan ends them (#298).
			var bodyAt = stream.Position;
			if ((kept.Length > 0 && header.BeginsStream) || ShouldStop (stream, header, kind, complete, open, flacHeaders)) {
				stream.Position = pageAt;
				break;
			}

			stream.Position = bodyAt;
			var body = StreamBytes.ReadAtMost (stream, header.BodySize);
			if (body.Length != header.BodySize) {
				// A page cut short is no header page: the header pages end where it starts, as the packet walk ends
				// them, so a save copies from there and finds any page after it (#199). The walk had not stopped, so
				// the page held header bytes: a header packet is cut off.
				headerCut = true;
				stream.Position = pageAt;
				break;
			}

			if (kind == OggHeaderKind.Flac && kept.Length == 0)
				flacHeaders = OggPageHelper.OggFlacHeaderPackets (body);
			StreamBytes.Append (kept, header.Prefix);
			StreamBytes.Append (kept, body);
			CountPackets (header, ref complete, ref open);
		}

		return kept.ToArray ();
	}

	// Whether the header packets are all read: Opus has two, Vorbis three, and Ogg FLAC the first packet and the count
	// it declares (an unknown count, 0, cannot say). A packet left open is never done.
	static bool HeadersDone (OggHeaderKind kind, int complete, bool open, int flacHeaders) =>
		!open && kind switch {
			OggHeaderKind.Opus => complete >= 2,
			OggHeaderKind.Vorbis => complete >= 3,
			_ => flacHeaders > 0 && complete >= 1 + flacHeaders,
		};

	/// <summary>
	/// The page a stream's duration comes from (see <see cref="FindGranulePage"/>), read from <paramref name="stream"/>,
	/// or empty when there is none. The stream reads pass it to their parse beside the header pages they hold: only
	/// its granule is read, and the pages the parse walks are the header pages alone.
	/// </summary>
	public static byte[] ReadGranulePage (Stream stream)
	{
		if (FindGranulePage (new OggTail (stream), new byte[(int)Math.Min (MaxPageBytes, stream.Length)]) is not var (start, length))
			return [];
		stream.Position = start;
		return StreamBytes.ReadAtMost (stream, length);
	}

	/// <summary>
	/// Whether the page <paramref name="data"/>'s duration comes from (<see cref="FindGranulePage"/>) starts before
	/// <paramref name="headerEnd"/>, among the header pages, with a granule position other than 0. Header pages carry 0
	/// (RFC 7845 §3, the Vorbis I and Ogg FLAC mappings), so such a page is an audio page a header page's declared body
	/// runs over, and a save that rebuilds the header pages would drop it (#199). The path save asks it of the header
	/// pages it read, which hold any page such a header page runs over.
	/// </summary>
	public static bool DurationPageBefore (ReadOnlySpan<byte> data, long headerEnd) =>
		FindGranulePage (new OggTail (data), []) is var (start, _) && start < headerEnd
			&& BinaryPrimitives.ReadUInt64LittleEndian (data.Slice ((int)start + 6)) != 0;

	/// <summary>The page of <paramref name="data"/> its duration comes from (see <see cref="FindGranulePage"/>), or empty.</summary>
	public static ReadOnlySpan<byte> GranulePage (ReadOnlySpan<byte> data) =>
		FindGranulePage (new OggTail (data), []) is var (start, length) ? data.Slice ((int)start, length) : [];

	/// <summary>
	/// The granule position a stream's duration comes from: <see cref="OggPageHelper.FindLastGranulePosition(ReadOnlySpan{byte}, ReadOnlySpan{byte})"/>
	/// over the header pages (the first <paramref name="headerBytes"/> of <paramref name="data"/>) and
	/// <paramref name="granulePage"/>, the page <see cref="GranulePage(ReadOnlySpan{byte})"/> finds in the whole file.
	/// A stream read finds it in the stream and passes it in, so a read of the whole file in memory takes the same
	/// pages and reports the same duration (#175).
	/// </summary>
	public static ulong DurationGranule (ReadOnlySpan<byte> data, int headerBytes, ReadOnlySpan<byte> granulePage)
	{
		var headers = data.Slice (0, Math.Min (Math.Max (headerBytes, 0), data.Length));
		return OggPageHelper.FindLastGranulePosition (headers, granulePage);
	}

	/// <summary><see cref="DurationGranule(ReadOnlySpan{byte}, int, ReadOnlySpan{byte})"/> when <paramref name="data"/> is the whole file.</summary>
	public static ulong DurationGranule (ReadOnlySpan<byte> data, int headerBytes) =>
		DurationGranule (data, headerBytes, GranulePage (data));

	/// <summary>
	/// The last page whose granule position is not -1, as its start and its length cut at the end of the data (a
	/// cut-off body still has its granule), or null. RFC 3533 §6: "A special value of -1 (in two's complement)
	/// indicates that no packets finish on this page", so a -1 is that page's, not the stream's, and the scan steps
	/// back past it to the page before (#185). The rightmost "OggS" whose header fits is a page. The page must start
	/// within the last <see cref="StepBackBytes"/> of the data; past that the granule is unknown, and the header pages'
	/// granule stands. Windows of one maximum page are read from the end back, each once: at most three.
	/// </summary>
	static (long Start, int Length)? FindGranulePage (OggTail source, byte[] buffer)
	{
		const int Header = 27 + 255;
		var windowStart = long.MaxValue;
		ReadOnlySpan<byte> window = [];
		var floor = Math.Max (0, source.Length - StepBackBytes);
		for (var at = source.Length - 27; at >= floor; at--) {
			if (at < windowStart) {
				var windowEnd = Math.Min (source.Length, at + Header);
				windowStart = Math.Max (0, windowEnd - MaxPageBytes);
				window = source.Read (windowStart, (int)(windowEnd - windowStart), buffer);
			}

			var i = (int)(at - windowStart);
			if (i + 27 > window.Length)
				continue;
			if (window[i] != (byte)'O' || window[i + 1] != (byte)'g' || window[i + 2] != (byte)'g' || window[i + 3] != (byte)'S')
				continue;
			if (!TryDeclaredPageLength (window, i, out var length, out _))
				continue;
			if (BinaryPrimitives.ReadUInt64LittleEndian (window.Slice (i + 6)) == ulong.MaxValue)
				continue;

			return (at, (int)Math.Min (length, source.Length - at));
		}

		return null;
	}

	/// <summary>The bytes the tail scan reads: a span in memory, or a seekable stream.</summary>
	readonly ref struct OggTail
	{
		readonly ReadOnlySpan<byte> _span;
		readonly Stream? _stream;

		public OggTail (ReadOnlySpan<byte> span)
		{
			_span = span;
			_stream = null;
			Length = span.Length;
		}

		public OggTail (Stream stream)
		{
			_span = default;
			_stream = stream;
			Length = stream.Length;
		}

		public long Length { get; }

		// A stream's bytes land in buffer, as long as the longest window: one maximum page, or the stream.
		public ReadOnlySpan<byte> Read (long start, int count, byte[] buffer)
		{
			if (_stream is null)
				return _span.Slice ((int)start, count);

			_stream.Position = start;
			var read = 0;
			while (read < count) {
				var n = _stream.Read (buffer, read, count - read);
				if (n <= 0)
					break;
				read += n;
			}

			return buffer.AsSpan (0, read);
		}
	}

	static bool TryDeclaredPageLength (ReadOnlySpan<byte> data, int offset, out int length, out bool complete)
	{
		length = 0;
		complete = false;
		if (offset + 27 > data.Length || data[offset + 4] != 0)
			return false;

		var segments = data[offset + 26];
		if (offset + 27 + segments > data.Length)
			return false;

		var body = 0;
		for (var i = 0; i < segments; i++)
			body += data[offset + 27 + i];
		length = 27 + segments + body;
		complete = offset + length <= data.Length;
		return true;
	}

	// flacHeaders: the header packets an Ogg FLAC first packet declares after itself (OggPageHelper.OggFlacHeaderPackets).
	// Opus has 2 header packets and Vorbis 3 (RFC 7845 §5, Vorbis I §4.2): once they are complete the rest is audio,
	// even when a further packet is open. Ogg FLAC's count is in its mapping, so it stops on the page after them.
	static bool HeaderPacketsComplete (OggHeaderKind kind, int complete) =>
		kind switch {
			OggHeaderKind.Opus => complete >= 2,
			OggHeaderKind.Vorbis => complete >= 3,
			_ => false,
		};

	static bool ShouldStop (Stream stream, PageHeader header, OggHeaderKind kind, int complete, bool open, int flacHeaders)
	{
		// complete counts packets already kept. The page that finishes the last header
		// packet is still ahead of that count, so it stays. A later continuation, or a
		// fresh page that starts with a header type, is audio.
		if (HeaderPacketsComplete (kind, complete))
			return true;
		if (header.Continued || open)
			return false;
		if (kind == OggHeaderKind.Flac && OggPageHelper.EndsOggFlacHeaders (flacHeaders, complete, header.Lacing.Length))
			return true;
		if (kind == OggHeaderKind.Opus)
			return complete >= 2;
		if (kind == OggHeaderKind.Vorbis && complete < 2)
			return false;
		if (header.BodySize <= 0)
			return kind == OggHeaderKind.Vorbis;

		var one = StreamBytes.ReadAtMost (stream, 1);
		if (one.Length == 0)
			return HeadersDone (kind, complete, open, flacHeaders);
		if (kind == OggHeaderKind.Flac)
			return one[0] == 0xFF;
		return one[0] is not (1 or 3 or 5);
	}

	static void CountPackets (PageHeader header, ref int complete, ref bool open) =>
		CountLacing (header.Lacing, header.Continued, ref complete, ref open);

	static void CountLacing (ReadOnlySpan<byte> lacing, bool continued, ref int complete, ref bool open)
	{
		var index = 0;
		if (continued) {
			if (!open || lacing.Length == 0)
				return;
			if (lacing[0] < 255) {
				complete++;
				open = false;
			}

			index = 1;
		} else if (open) {
			// Only an empty segment table keeps this clear. Lacing below sets it again.
			open = false;
		}

		for (; index < lacing.Length; index++) {
			if (lacing[index] < 255) {
				complete++;
				open = false;
			} else {
				open = true;
			}
		}
	}

	static bool TryReadHeader (Stream stream, out PageHeader header)
	{
		header = default;
		var start = stream.Position;
		var head = StreamBytes.ReadAtMost (stream, 27);
		if (head.Length < 27 || head[0] != (byte)'O' || head[1] != (byte)'g' || head[2] != (byte)'g' || head[3] != (byte)'S' || head[4] != 0) {
			stream.Position = start;
			return false;
		}

		var segments = head[26];
		var table = StreamBytes.ReadAtMost (stream, segments);
		if (table.Length != segments) {
			stream.Position = start;
			return false;
		}

		var body = 0;
		for (var i = 0; i < table.Length; i++)
			body += table[i];

		var prefix = new byte[27 + segments];
		head.CopyTo (prefix, 0);
		table.CopyTo (prefix, 27);
		header = new PageHeader (prefix, body, (head[5] & 0x01) != 0, table);
		return true;
	}
}
