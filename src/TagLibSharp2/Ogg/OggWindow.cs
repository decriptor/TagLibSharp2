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
/// Reads Ogg header pages and, when duration needs it, the last page.
/// Audio pages in between are not copied.
/// </summary>
internal static partial class OggWindow
{
	public const int MaxPageBytes = 27 + 255 + (255 * 255);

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
	}

	public static byte[] ReadHeaders (Stream stream, OggHeaderKind kind) =>
		ReadHeaders (stream, kind, skipPictures: false);

	public static byte[] ReadHeaders (Stream stream, OggHeaderKind kind, bool skipPictures)
	{
		if (skipPictures) {
			var stripped = ReadHeadersSkipping (stream, kind, out var fullRead);
			if (!fullRead)
				return stripped;
			// The packet scan would stop or fail on these pages before their pictures matter, or a dropped value was
			// not a picture: the pages are read as they are, and the caller forgets the pictures they hold.
		}

		return ReadHeaders (stream, kind, out _);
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
				headerCut = !HeadersDone (kind, complete, open, flacHeaders)
					&& OggPageHelper.IsPageCutShort (StreamBytes.ReadAtMost (stream, (int)Math.Min (left, 27 + 255)), left);
				stream.Position = pageAt;
				break;
			}

			var bodyAt = stream.Position;
			if (ShouldStop (stream, header, kind, complete, open, flacHeaders)) {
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
	/// The Ogg page that ends at EOF, or empty when the tail is not a page.
	/// At most one maximum page is read.
	/// </summary>
	public static byte[] ReadLastPage (Stream stream)
	{
		if (stream.Length < 27)
			return [];

		var window = (int)Math.Min (stream.Length, MaxPageBytes);
		stream.Position = stream.Length - window;
		var tail = StreamBytes.ReadAtMost (stream, window);
		return LastPage (tail).ToArray ();
	}

	/// <summary>
	/// Whether the page <paramref name="data"/>'s duration comes from (<see cref="LastPage"/>) starts before
	/// <paramref name="headerEnd"/>, among the header pages, with a granule position other than 0. Header pages carry 0
	/// (RFC 7845 §3, the Vorbis I and Ogg FLAC mappings), so such a page is an audio page a header page's declared body
	/// runs over, and a save that rebuilds the header pages would drop it (#199). The path save asks it of the header
	/// pages it read, which hold any page such a header page runs over.
	/// </summary>
	public static bool DurationPageBefore (ReadOnlySpan<byte> data, long headerEnd)
	{
		var page = LastPage (data);
		return page.Length >= 27 && data.Length - page.Length < headerEnd && BinaryPrimitives.ReadUInt64LittleEndian (page.Slice (6)) != 0;
	}

	/// <summary>
	/// The Ogg page that ends at the end of <paramref name="data"/>, or empty when the tail is not a page. Only the
	/// last maximum page of bytes is searched, as <see cref="ReadLastPage"/> reads them.
	/// </summary>
	public static ReadOnlySpan<byte> LastPage (ReadOnlySpan<byte> data)
	{
		if (data.Length < 27)
			return [];

		var tail = data.Slice (data.Length - Math.Min (data.Length, MaxPageBytes));
		for (var i = tail.Length - 27; i >= 0; i--) {
			if (tail[i] != (byte)'O' || tail[i + 1] != (byte)'g' || tail[i + 2] != (byte)'g' || tail[i + 3] != (byte)'S')
				continue;
			if (!TryDeclaredPageLength (tail, i, out var length, out var complete))
				continue;

			// The rightmost header is the last page. A cut-off body still has its granule.
			if (!complete)
				return tail.Slice (i);
			return tail.Slice (i, length);
		}

		return [];
	}

	/// <summary>
	/// The granule position a stream's duration comes from: <see cref="OggPageHelper.FindLastGranulePosition(ReadOnlySpan{byte}, ReadOnlySpan{byte})"/>
	/// over the header pages (the first <paramref name="headerBytes"/> of <paramref name="data"/>) and the last
	/// page. A stream read holds only those pages, so a read of the whole file in memory takes the same ones and
	/// reports the same duration (#175).
	/// </summary>
	public static ulong DurationGranule (ReadOnlySpan<byte> data, int headerBytes)
	{
		var headers = data.Slice (0, Math.Min (Math.Max (headerBytes, 0), data.Length));
		return OggPageHelper.FindLastGranulePosition (headers, LastPage (data));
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
	static bool ShouldStop (Stream stream, PageHeader header, OggHeaderKind kind, int complete, bool open, int flacHeaders)
	{
		// complete counts packets already kept. The page that finishes the last header
		// packet is still ahead of that count, so it stays. A later continuation, or a
		// fresh page that starts with a header type, is audio.
		if (kind == OggHeaderKind.Opus && complete >= 2)
			return true;
		if (kind == OggHeaderKind.Vorbis && complete >= 3)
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
			return true;
		if (kind == OggHeaderKind.Flac)
			return one[0] == 0xFF;
		return one[0] is not (1 or 3 or 5);
	}

	static void CountPackets (PageHeader header, ref int complete, ref bool open)
	{
		var index = 0;
		if (header.Continued) {
			if (!open || header.Lacing.Length == 0)
				return;
			if (header.Lacing[0] < 255) {
				complete++;
				open = false;
			}

			index = 1;
		} else if (open) {
			// Only an empty segment table keeps this clear. Lacing below sets it again.
			open = false;
		}

		for (; index < header.Lacing.Length; index++) {
			if (header.Lacing[index] < 255) {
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
