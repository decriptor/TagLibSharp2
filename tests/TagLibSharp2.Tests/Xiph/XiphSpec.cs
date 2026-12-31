// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Text;

namespace TagLibSharp2.Tests.Xiph;

/// <summary>
/// Readers and writers of the Ogg, Vorbis comment and FLAC layouts, written from the specifications and calling no
/// library code, so a test can check what the library wrote, or build what it reads, without the library's own
/// arithmetic on both sides (#351). Each reader fails the test on bytes the specification does not allow.
/// </summary>
static class XiphSpec
{
	static readonly UTF8Encoding StrictUtf8 = new (encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

	/// <summary>One Ogg page (RFC 3533 §6).</summary>
	internal sealed record OggPage (int Offset, int Length, byte Flags, ulong Granule, uint Serial, uint Sequence, byte[] Lacing, byte[] Body)
	{
		/// <summary>Bit 0x01 of the header type: the page continues a packet.</summary>
		public bool Continued => (Flags & 0x01) != 0;

		/// <summary>Bit 0x02 of the header type: the first page of a logical stream.</summary>
		public bool Bos => (Flags & 0x02) != 0;

		/// <summary>Bit 0x04 of the header type: the last page of a logical stream.</summary>
		public bool Eos => (Flags & 0x04) != 0;
	}

	/// <summary>
	/// The pages of <paramref name="file"/>, which must be pages from its first byte to its last (RFC 3533 §6): the
	/// capture pattern "OggS", stream structure version 0, the header type, the granule position (64 bits), the serial
	/// number, the page sequence number and the checksum (32 bits each), all little-endian, the number of segments,
	/// the lacing values, then the body, whose length is the sum of the lacing values. The checksum is checked with
	/// <see cref="TestBuilders.Ogg.PageCrc"/>, which is not the library's.
	/// </summary>
	internal static List<OggPage> OggPages (ReadOnlySpan<byte> file)
	{
		var pages = new List<OggPage> ();
		for (var at = 0; at < file.Length;) {
			if (at + 27 > file.Length || !file.Slice (at, 4).SequenceEqual ("OggS"u8))
				Assert.Fail ($"offset {at} of {file.Length}: not the start of an Ogg page");
			if (file[at + 4] != 0)
				Assert.Fail ($"page at {at}: stream structure version {file[at + 4]}, not 0");
			if ((file[at + 5] & 0xF8) != 0)
				Assert.Fail ($"page at {at}: header type 0x{file[at + 5]:X2} sets bits RFC 3533 does not define");
			int segments = file[at + 26];
			if (at + 27 + segments > file.Length)
				Assert.Fail ($"page at {at}: its {segments} lacing values run past the file");
			var lacing = file.Slice (at + 27, segments).ToArray ();
			var bodyLength = lacing.Sum (value => value);
			var length = 27 + segments + bodyLength;
			if (at + length > file.Length)
				Assert.Fail ($"page at {at}: its {length} bytes run past the file's {file.Length}");

			var page = file.Slice (at, length).ToArray ();
			var stored = BinaryPrimitives.ReadUInt32LittleEndian (page.AsSpan (22));
			page.AsSpan (22, 4).Clear ();
			var computed = TestBuilders.Ogg.PageCrc (page);
			if (stored != computed)
				Assert.Fail ($"page at {at}: checksum 0x{stored:X8}, the page's bytes give 0x{computed:X8}");

			pages.Add (new OggPage (
				at,
				length,
				file[at + 5],
				BinaryPrimitives.ReadUInt64LittleEndian (file.Slice (at + 6)),
				BinaryPrimitives.ReadUInt32LittleEndian (file.Slice (at + 14)),
				BinaryPrimitives.ReadUInt32LittleEndian (file.Slice (at + 18)),
				lacing,
				file.Slice (at + 27 + segments, bodyLength).ToArray ()));
			at += length;
		}

		return pages;
	}

	/// <summary>
	/// The packets of the logical stream <paramref name="serial"/> in <paramref name="pages"/> (RFC 3533 §4, §6): its
	/// first page, and no other, is flagged beginning of stream; its last page, and no other, end of stream; its page
	/// sequence numbers count up from 0; a lacing value below 255 ends a packet; and a page is flagged continued when,
	/// and only when, the page before it left a packet open. A packet left open at the end fails.
	/// </summary>
	internal static List<byte[]> OggPackets (IReadOnlyList<OggPage> pages, uint serial)
	{
		var own = pages.Where (page => page.Serial == serial).ToList ();
		if (own.Count == 0)
			Assert.Fail ($"no page has serial number 0x{serial:X8}");
		var packets = new List<byte[]> ();
		var open = new List<byte> ();
		var isOpen = false;
		for (var i = 0; i < own.Count; i++) {
			var page = own[i];
			if (page.Sequence != (uint)i)
				Assert.Fail ($"page at {page.Offset}: sequence number {page.Sequence}, the stream's page {i}");
			if (page.Bos != (i == 0))
				Assert.Fail ($"page at {page.Offset} (the stream's page {i}): beginning-of-stream flag {page.Bos}");
			if (page.Eos != (i == own.Count - 1))
				Assert.Fail ($"page at {page.Offset} (the stream's page {i} of {own.Count}): end-of-stream flag {page.Eos}");
			if (page.Continued != isOpen)
				Assert.Fail ($"page at {page.Offset}: continued flag {page.Continued}, but the packet before it is {(isOpen ? "open" : "complete")}");
			var at = 0;
			foreach (var value in page.Lacing) {
				open.AddRange (page.Body.AsSpan (at, value).ToArray ());
				at += value;
				isOpen = value == 255;
				if (!isOpen) {
					packets.Add ([.. open]);
					open.Clear ();
				}
			}
		}

		if (isOpen)
			Assert.Fail ($"stream 0x{serial:X8} ends inside a packet");
		return packets;
	}

	/// <summary>
	/// A comment header's vendor string and user comments, and the bytes they take (Vorbis I specification §5.2.1): the
	/// vendor's length (32 bits, little-endian) and its UTF-8 bytes, the number of user comments (32 bits), then each
	/// comment's length (32 bits) and its UTF-8 bytes. Whatever follows (a Vorbis framing bit, Opus padding) is the
	/// caller's to check.
	/// </summary>
	internal static (string Vendor, List<string> Comments, int Length) CommentHeader (ReadOnlySpan<byte> data)
	{
		var at = 0;
		var vendor = Text (data, ref at, "the vendor string");
		if (at + 4 > data.Length)
			Assert.Fail ("the comment header ends before its comment count");
		var count = BinaryPrimitives.ReadUInt32LittleEndian (data.Slice (at));
		at += 4;
		var comments = new List<string> ();
		for (var i = 0u; i < count; i++)
			comments.Add (Text (data, ref at, $"comment {i} of {count}"));
		return (vendor, comments, at);
	}

	/// <summary>
	/// A comment header (Vorbis I specification §5.2.1) of <paramref name="vendor"/> and <paramref name="comments"/>,
	/// each a whole <c>NAME=value</c> string.
	/// </summary>
	internal static byte[] CommentHeader (string vendor, params string[] comments)
	{
		var bytes = new List<byte> ();
		void Add (string text)
		{
			var utf8 = Encoding.UTF8.GetBytes (text);
			bytes.AddRange (U32LittleEndian ((uint)utf8.Length));
			bytes.AddRange (utf8);
		}

		Add (vendor);
		bytes.AddRange (U32LittleEndian ((uint)comments.Length));
		foreach (var comment in comments)
			Add (comment);
		return [.. bytes];
	}

	/// <summary>
	/// The body of a FLAC PICTURE block (RFC 9639 §8.8), every number 32 bits big-endian: the picture type, the media
	/// type's length and its ASCII bytes, the description's length and its UTF-8 bytes, the width, the height, the
	/// colour depth in bits per pixel, the number of colours of an indexed picture (0 otherwise), and the picture's
	/// length and its bytes.
	/// </summary>
	internal static byte[] Picture (uint type, string mediaType, string description, uint width, uint height, uint depth, uint colours, byte[] data)
	{
		var media = Encoding.ASCII.GetBytes (mediaType);
		var text = Encoding.UTF8.GetBytes (description);
		return [
			.. U32BigEndian (type),
			.. U32BigEndian ((uint)media.Length), .. media,
			.. U32BigEndian ((uint)text.Length), .. text,
			.. U32BigEndian (width), .. U32BigEndian (height), .. U32BigEndian (depth), .. U32BigEndian (colours),
			.. U32BigEndian ((uint)data.Length), .. data];
	}

	/// <summary>
	/// The metadata blocks of a FLAC file and the offset of its first frame (RFC 9639 §6, §8.1): "fLaC", then blocks,
	/// each a byte holding the last-block flag (0x80) and the block type, a 24-bit big-endian length and that many
	/// bytes. The walk ends with the block flagged last, so a file with no such block, or with a block running past
	/// the end, fails.
	/// </summary>
	internal static (List<(byte Type, byte[] Body)> Blocks, int AudioOffset) FlacBlocks (ReadOnlySpan<byte> file)
	{
		if (file.Length < 4 || !file.Slice (0, 4).SequenceEqual ("fLaC"u8))
			Assert.Fail ("the file does not start with fLaC");
		var blocks = new List<(byte Type, byte[] Body)> ();
		for (var at = 4; ;) {
			if (at + 4 > file.Length)
				Assert.Fail ($"offset {at}: the file's {file.Length} bytes end before a block flagged last ({blocks.Count} blocks read)");
			var length = (file[at + 1] << 16) | (file[at + 2] << 8) | file[at + 3];
			if (at + 4 + length > file.Length)
				Assert.Fail ($"block at {at}: its {length} bytes run past the file's {file.Length}");
			blocks.Add (((byte)(file[at] & 0x7F), file.Slice (at + 4, length).ToArray ()));
			var last = (file[at] & 0x80) != 0;
			at += 4 + length;
			if (last)
				return (blocks, at);
		}
	}

	/// <summary>
	/// The comment header of an Ogg file of one stream: its second packet, after the <paramref name="skip"/> bytes its
	/// codec puts first ("OpusTags" is 8, RFC 7845 §5.2; a Vorbis header's type and "vorbis" are 7, Vorbis I
	/// specification §4.2.1; a FLAC metadata block header is 4, RFC 9639 §8.1).
	/// </summary>
	internal static (string Vendor, List<string> Comments, int Length) OggCommentHeader (ReadOnlySpan<byte> file, int skip)
	{
		var pages = OggPages (file);
		return CommentHeader (OggPackets (pages, pages[0].Serial)[1].AsSpan (skip));
	}

	/// <summary>
	/// The values of <paramref name="comments"/>, sorted and joined: what follows each one's first '=', or the whole
	/// string when it has none, so a list of expected values compares with a list of comments read.
	/// </summary>
	internal static string Values (IEnumerable<string> comments) =>
		string.Join (" | ", comments.Select (comment => comment[(comment.IndexOf ('=', StringComparison.Ordinal) + 1)..]).Order (StringComparer.Ordinal));

	/// <summary>Latin letters with diacritics (2 bytes each in UTF-8) and kanji (3 bytes each).</summary>
	internal const string LatinAndKanji = "\u00DCn\u00EFc\u00F6d\u00E9 \u65E5\u672C\u8A9E";

	/// <summary>Greek and Cyrillic letters (2 bytes each in UTF-8).</summary>
	internal const string GreekAndCyrillic = "\u0391\u03C1\u03C4\u03AF\u03C3\u03C4\u03B1\u03C2 \u0418\u043C\u044F";

	/// <summary>Hebrew and Arabic letters, which read right to left.</summary>
	internal const string HebrewAndArabic = "\u05D0\u05DC\u05D1\u05D5\u05DD \u0623\u0644\u0628\u0648\u0645";

	/// <summary>U+1F3B5, outside the Basic Multilingual Plane (4 bytes in UTF-8, a surrogate pair in UTF-16), and Hangul.</summary>
	internal const string NoteAndHangul = "\uD83C\uDFB5 \uD55C\uAD6D\uC5B4";

	static string Text (ReadOnlySpan<byte> data, ref int at, string what)
	{
		if (at + 4 > data.Length)
			Assert.Fail ($"{what}: the comment header ends before its length");
		var length = BinaryPrimitives.ReadUInt32LittleEndian (data.Slice (at));
		at += 4;
		if (length > (uint)(data.Length - at))
			Assert.Fail ($"{what}: its {length} bytes run past the comment header");
		var text = StrictUtf8.GetString (data.Slice (at, (int)length).ToArray ());
		at += (int)length;
		return text;
	}

	static byte[] U32LittleEndian (uint value) => [(byte)value, (byte)(value >> 8), (byte)(value >> 16), (byte)(value >> 24)];

	static byte[] U32BigEndian (uint value) => [(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value];
}
