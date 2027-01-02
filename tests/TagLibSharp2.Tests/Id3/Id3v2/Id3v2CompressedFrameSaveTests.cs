// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Text;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Id3.Id3v2.Frames;
using TagLibSharp2.Mpeg;
using TagLibSharp2.Tests.Aac;
using TagLibSharp2.Tests.Kit;

namespace TagLibSharp2.Tests.Id3.Id3v2;

/// <summary>
/// A compressed frame (ID3v2.3.0 §3.3.1: format flag 0x80 and a 4-byte decompressed size; ID3v2.4.0 §4.1.2: flags 0x08
/// and 0x01 and a syncsafe data length indicator) that a save does not change is written as it was stored: the same
/// flags and the same compressed bytes (#277). The expected bytes are the frame the test builds, never a render.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Id3")]
[TestCategory ("Id3v2")]
public sealed class Id3v2CompressedFrameSaveTests
{
	const string Text = "A title long enough to be worth compressing, compressing, compressing";

	static readonly byte[] Latin1Text = Encoding.Latin1.GetBytes (Text);
	static readonly byte[] Png = [0x89, .. "PNG"u8, 0x0D, 0x0A, 0x1A, 0x0A, .. new byte[64]];

	// Frame bodies as ID3v2.4.0 frames lays them out (§4.2.1 text, §4.10 COMM, §4.2.6 TXXX, §4.3.1 URL, §4.3.2 WXXX, §4.14
	// APIC, §4.17 POPM, §4.2.2 TIPL and TMCL) and ID3v2.3.0 §4.4 IPLS, several in shapes this library renders otherwise
	// (a terminated string, a big-endian BOM, an upper-case language, an empty MIME type, a 4-byte play counter, a list
	// with no final terminator): read and left alone, each is still written as stored.
	static (string Id, byte[] Body) Shape (string shape) => shape switch {
		"TIT2" => ("TIT2", [0x00, .. Latin1Text]),
		"TIT2 terminated" => ("TIT2", [0x00, .. Latin1Text, 0x00]),
		"TIT2 UTF-16 LE BOM" => ("TIT2", [0x01, 0xFF, 0xFE, .. Encoding.Unicode.GetBytes (Text)]),
		"TIT2 UTF-16 BE BOM" => ("TIT2", [0x01, 0xFE, 0xFF, .. Encoding.BigEndianUnicode.GetBytes (Text)]),
		"TIT2 UTF-8 terminated" => ("TIT2", [0x03, .. Encoding.UTF8.GetBytes (Text), 0x00]),
		"COMM" => ("COMM", [0x00, .. "eng"u8, .. "note"u8, 0x00, .. Latin1Text]),
		"COMM terminated" => ("COMM", [0x00, .. "eng"u8, .. "note"u8, 0x00, .. Latin1Text, 0x00]),
		"COMM ENG, no description" => ("COMM", [0x00, .. "ENG"u8, 0x00, .. Latin1Text]),
		"TXXX" => ("TXXX", [0x00, .. "DESC"u8, 0x00, .. Latin1Text]),
		"WOAR terminated" => ("WOAR", [.. "https://example.com/artist"u8, 0x00]),
		"WXXX" => ("WXXX", [0x00, .. "DESC"u8, 0x00, .. "https://example.com/"u8]),
		"APIC" => ("APIC", [0x00, .. "image/png"u8, 0x00, 0x03, .. "cover"u8, 0x00, .. Png]),
		"APIC no MIME type" => ("APIC", [0x00, 0x00, 0x03, 0x00, .. Png]),
		"POPM 4-byte counter" => ("POPM", [.. "a@example.com"u8, 0x00, 0xC4, 0x00, 0x00, 0x01, 0x2C]),
		"TIPL" => ("TIPL", [0x00, .. "producer"u8, 0x00, .. "Bob"u8, 0x00, .. "engineer"u8, 0x00, .. "Al"u8]),
		"TMCL" => ("TMCL", [0x00, .. "guitar"u8, 0x00, .. "Bob"u8, 0x00, .. "drums"u8, 0x00, .. "Al"u8]),
		"IPLS" => ("IPLS", [0x00, .. "producer"u8, 0x00, .. "Bob"u8, 0x00, .. "engineer"u8, 0x00, .. "Al"u8, 0x00]),
		"UFID" => ("UFID", [.. "http://musicbrainz.org"u8, 0x00, .. "8c4a2a1e-77cf-4b6b-9b4c-5d0e8d5f9a01"u8]),
		"PRIV" => ("PRIV", [.. "com.example"u8, 0x00, 1, 2, 3, 4, 5, 6, 7, 8]),
		"CHAP" => ("CHAP", TestBuilders.Id3v2.CreateChapterBody ("ch1", 0, 1000, 0xFFFFFFFF, 0xFFFFFFFF, TestBuilders.Id3v2.CreateFrame ("TIT2", [0x00, .. "Chapter one"u8], 4))),
		"CTOC" => ("CTOC", TestBuilders.Id3v2.CreateTableOfContentsBody ("toc", true, true, ["ch1"], TestBuilders.Id3v2.CreateFrame ("TIT2", [0x00, .. "Contents"u8], 4))),
		"CHAP v2.3" => ("CHAP", TestBuilders.Id3v2.CreateChapterBody ("ch1", 0, 1000, 0xFFFFFFFF, 0xFFFFFFFF, TestBuilders.Id3v2.CreateFrame ("TIT2", [0x00, .. "Chapter one"u8], 3))),
		"CTOC v2.3" => ("CTOC", TestBuilders.Id3v2.CreateTableOfContentsBody ("toc", true, true, ["ch1"], TestBuilders.Id3v2.CreateFrame ("TIT2", [0x00, .. "Contents"u8], 3))),
		// ID3v2.4.0 frames §4.8 USLT, §4.9 SYLT (ms timestamps, lyrics, one entry) and §4.15 GEOB.
		"USLT" => ("USLT", [0x00, .. "eng"u8, .. "words"u8, 0x00, .. Latin1Text]),
		"SYLT" => ("SYLT", [0x00, .. "eng"u8, 0x02, 0x01, .. "words"u8, 0x00, .. "la"u8, 0x00, 0x00, 0x00, 0x03, 0xE8]),
		"GEOB" => ("GEOB", [0x00, .. "application/octet-stream"u8, 0x00, .. "a.bin"u8, 0x00, .. "blob"u8, 0x00, 1, 2, 3, 4, 5, 6, 7, 8]),
		_ => throw new ArgumentOutOfRangeException (nameof (shape)),
	};

	static byte[] Body (string id) => Shape (id).Body;

	static byte[] Compressed (string shape, byte version)
	{
		var (id, body) = Shape (shape);
		return TestBuilders.Id3v2.CreateCompressedFrame (id, TestBuilders.Id3v2.CompressZlib (body), body.Length, version);
	}

	static int IndexOf (byte[] haystack, byte[] needle) => haystack.AsSpan ().IndexOf (needle);

	[TestMethod]
	[DataRow ((byte)3, "TIT2")]
	[DataRow ((byte)4, "TIT2")]
	[DataRow ((byte)3, "TIT2 terminated")]
	[DataRow ((byte)4, "TIT2 terminated")]
	[DataRow ((byte)3, "TIT2 UTF-16 LE BOM")]
	[DataRow ((byte)4, "TIT2 UTF-16 LE BOM")]
	[DataRow ((byte)3, "TIT2 UTF-16 BE BOM")]
	[DataRow ((byte)4, "TIT2 UTF-16 BE BOM")]
	[DataRow ((byte)4, "TIT2 UTF-8 terminated")]
	[DataRow ((byte)3, "COMM")]
	[DataRow ((byte)4, "COMM")]
	[DataRow ((byte)3, "COMM terminated")]
	[DataRow ((byte)4, "COMM terminated")]
	[DataRow ((byte)3, "COMM ENG, no description")]
	[DataRow ((byte)4, "COMM ENG, no description")]
	[DataRow ((byte)3, "TXXX")]
	[DataRow ((byte)4, "TXXX")]
	[DataRow ((byte)3, "WOAR terminated")]
	[DataRow ((byte)4, "WOAR terminated")]
	[DataRow ((byte)3, "WXXX")]
	[DataRow ((byte)4, "WXXX")]
	[DataRow ((byte)3, "APIC")]
	[DataRow ((byte)4, "APIC")]
	[DataRow ((byte)3, "APIC no MIME type")]
	[DataRow ((byte)4, "APIC no MIME type")]
	[DataRow ((byte)3, "POPM 4-byte counter")]
	[DataRow ((byte)4, "POPM 4-byte counter")]
	[DataRow ((byte)4, "TIPL")]
	[DataRow ((byte)4, "TMCL")]
	[DataRow ((byte)3, "IPLS")]
	[DataRow ((byte)3, "UFID")]
	[DataRow ((byte)4, "UFID")]
	[DataRow ((byte)3, "PRIV")]
	[DataRow ((byte)4, "PRIV")]
	[DataRow ((byte)4, "CHAP")]
	[DataRow ((byte)4, "CTOC")]
	[DataRow ((byte)3, "CHAP v2.3")]
	[DataRow ((byte)3, "CTOC v2.3")]
	[DataRow ((byte)3, "USLT")]
	[DataRow ((byte)4, "USLT")]
	[DataRow ((byte)3, "SYLT")]
	[DataRow ((byte)4, "SYLT")]
	[DataRow ((byte)3, "GEOB")]
	[DataRow ((byte)4, "GEOB")]
	public void Save_CompressedFrameAnEditLeavesAlone_IsWrittenAsStored (byte version, string shape)
	{
		var frame = Compressed (shape, version);
		var tag = Id3v2Tag.Read (TestBuilders.Id3v2.CreateTag (version, frame, TestBuilders.Id3v2.CreateTextFrame ("TPE1", "Artist", version))).Tag!;

		tag.Album = "Edited";
		var saved = tag.Render ().ToArray ();

		Assert.IsGreaterThanOrEqualTo (0, IndexOf (saved, frame), "the compressed frame, header, flags and zlib stream, as stored");
		var back = Id3v2Tag.Read (saved).Tag!;
		Assert.AreEqual ("Edited", back.Album);
		Assert.AreEqual ("Artist", back.Artist);
	}

	// ID3v2.3 defines text encodings 0 and 1 only (§3.3): a v2.3 frame in UTF-8 (3) or UTF-16BE (2) is written again in
	// an encoding v2.3 defines (#255), so it is not written as stored, and its text reads back the same.
	[TestMethod]
	[DataRow ("TIT2", (byte)2)]
	[DataRow ("TIT2", (byte)3)]
	[DataRow ("MVNM", (byte)3)]
	[DataRow ("MVIN", (byte)3)]
	[DataRow ("XSOA", (byte)3)]
	[DataRow ("XSOP", (byte)3)]
	[DataRow ("XSOT", (byte)3)]
	public void Save_CompressedV23FrameInAnEncodingV23DoesNotDefine_IsWrittenAgain (string id, byte encoding)
	{
		byte[] body = [encoding, .. encoding == 3 ? Encoding.UTF8.GetBytes (Text) : Encoding.BigEndianUnicode.GetBytes (Text)];
		var frame = TestBuilders.Id3v2.CreateCompressedFrame (id, TestBuilders.Id3v2.CompressZlib (body), body.Length, 3);
		var tag = Id3v2Tag.Read (TestBuilders.Id3v2.CreateTag (3, frame)).Tag!;

		tag.Album = "Edited";
		var saved = tag.Render ().ToArray ();

		Assert.AreEqual (-1, IndexOf (saved, frame));
		Assert.AreEqual (0, FormatFlags (saved, id));
		Assert.AreEqual (Text, Id3v2Tag.Read (saved).Tag!.GetTextFrame (id));
	}

	// Keeping a frame as stored costs the read nothing beyond what it inflates: forty stacked tags, each a compressed CHAP
	// holding a 16 MiB UTF-8 TIT3, cost about what twenty do, as without stored copies (#275). The read rents a 16 MiB
	// and a 32 MiB buffer, which the pool allocates when it does not hold them; those are not the read's own cost, and
	// counted they made this fail on whatever the pool held (#382: Bounds.LeastAllocatedOutsidePools). What the read
	// rents is bounded the same way beside it, so memory taken from the pool for each tag shows too.
	[TestMethod]
	[DoNotParallelize]
	public void Read_StackOfCompressedChapters_CostsNoMoreThanTwentyOfThem ()
	{
		static byte[] Stack (int tags)
		{
			byte[] text = [3, .. Enumerable.Repeat ((byte)'a', 16 * 1024 * 1024 - 1)];
			var tit3 = TestBuilders.Id3v2.CreateCompressedFrame ("TIT3", TestBuilders.Id3v2.CompressZlib (text), text.Length, 3);
			var bytes = new List<byte> ();
			for (var i = 0; i < tags; i++) {
				var chap = TestBuilders.Id3v2.CreateChapterBody ("c" + i, 0, 1000, 0xFFFFFFFF, 0xFFFFFFFF, tit3);
				bytes.AddRange (TestBuilders.Id3v2.CreateTag (3, TestBuilders.Id3v2.CreateCompressedFrame ("CHAP", TestBuilders.Id3v2.CompressZlib (chap), chap.Length, 3)));
			}
			bytes.AddRange (AacTestBuilder.Mp3Frames (4));
			return [.. bytes];
		}

		var twenty = Stack (20);
		var forty = Stack (40);
		Assert.AreEqual (40, Mp3File.Read (forty).File!.Id3v2Tag!.ChapterFrames.Count);
		var cost20 = Bounds.LeastAllocatedOutsidePools (() => Mp3File.Read (twenty));
		var cost40 = Bounds.LeastAllocatedOutsidePools (() => Mp3File.Read (forty));

		var rent20 = Bounds.RentedBytes (() => Mp3File.Read (twenty));
		var rent40 = Bounds.RentedBytes (() => Mp3File.Read (forty));

		Assert.IsLessThan (InflateBudget.PerSave, cost40 - cost20, $"20 tags: {cost20} bytes, 40 tags: {cost40} bytes");
		Assert.IsLessThan (InflateBudget.PerSave, rent40 - rent20, $"rented, 20 tags: {rent20} bytes, 40 tags: {rent40} bytes");
	}

	const int StackedTags = 40;
	const int MiB = 1024 * 1024;

	// Forty stacked v2.3 tags, each one compressed CHAP ("c0" to "c39") that embeds a compressed TIT3 of 16 MiB: the
	// encoding byte 3 (UTF-8, which v2.3 does not define, §3.3) and 16 MiB - 1 letters. The TIT3 is returned as each
	// chapter holds it.
	static (byte[] File, byte[] StoredTit3) StackOfCompressedChapters ()
	{
		byte[] text = [3, .. Enumerable.Repeat ((byte)'a', 16 * MiB - 1)];
		var tit3 = TestBuilders.Id3v2.CreateCompressedFrame ("TIT3", TestBuilders.Id3v2.CompressZlib (text), text.Length, 3);
		var bytes = new List<byte> ();
		for (var i = 0; i < StackedTags; i++) {
			var chap = TestBuilders.Id3v2.CreateChapterBody ("c" + i, 0, 1000, 0xFFFFFFFF, 0xFFFFFFFF, tit3);
			bytes.AddRange (TestBuilders.Id3v2.CreateTag (3, TestBuilders.Id3v2.CreateCompressedFrame ("CHAP", TestBuilders.Id3v2.CompressZlib (chap), chap.Length, 3)));
		}
		bytes.AddRange (AacTestBuilder.Mp3Frames (4));
		return ([.. bytes], tit3);
	}

	// A render re-encodes the frames a CHAP embeds within one save budget, 16 MiB, however many frames ask (#275). Each
	// TIT3 here is UTF-8 in a v2.3 tag, so a render writes it again in an encoding v2.3 defines (#255), which means
	// inflating its 16 MiB: the whole budget. So exactly one of the forty is written again, uncompressed, in
	// ISO-8859-1; the other thirty-nine cannot be inflated and are written as stored, byte for byte. A second
	// budget granted anywhere in the render writes a second TIT3 again. Each CHAP is itself written again, uncompressed,
	// as Save_CompressedV23ChapterEmbeddingAUtf8Frame_IsWrittenAgain shows, so its TIT3 lies open in the tag.
	[TestMethod]
	public void Render_StackOfCompressedChapters_WritesOneTitleAgainAndKeepsTheOthersAsStored ()
	{
		var (stack, storedTit3) = StackOfCompressedChapters ();
		var tag = Mp3File.Read (stack).File!.Id3v2Tag!;

		var rendered = tag.Render ().ToArray ();

		// The merged tag is v2.3, as the first tag is: 10 header bytes (§3.1: the identifier, version 3 revision 0, no
		// flag, so no unsynchronisation and no extended header, and a syncsafe size), then frames with big-endian sizes
		// (§3.3), then padding of zero bytes to the end of the tag, which is the end of the render.
		CollectionAssert.AreEqual ((byte[])[.. "ID3"u8, 0x03, 0x00, 0x00], rendered[..6]);
		Assert.IsTrue (rendered[6..10].All (b => b < 0x80), "a syncsafe size has no high bit set");
		var end = 10 + ((rendered[6] << 21) | (rendered[7] << 14) | (rendered[8] << 7) | rendered[9]);
		Assert.HasCount (end, rendered);
		var titles = new List<byte[]> ();
		var at = 10;
		while (at + 10 <= end && rendered[at] != 0) {
			var size = (rendered[at + 4] << 24) | (rendered[at + 5] << 16) | (rendered[at + 6] << 8) | rendered[at + 7];
			// CHAP with no flags; its body is the element ID, a terminator and four 32-bit fields (Chapter Frame
			// Addendum §3.1: 1000 ms is 00 00 03 E8), then the embedded frame, which is the rest of the body.
			byte[] head = [.. "CHAP"u8, .. rendered[(at + 4)..(at + 8)], 0, 0, .. Encoding.ASCII.GetBytes ("c" + titles.Count), 0,
				0, 0, 0, 0, 0, 0, 0x03, 0xE8, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF];
			CollectionAssert.AreEqual (head, rendered[at..(at + head.Length)], $"chapter {titles.Count}");
			titles.Add (rendered[(at + head.Length)..(at + 10 + size)]);
			at += 10 + size;
		}

		Assert.AreEqual (-1, rendered.AsSpan (at).IndexOfAnyExcept ((byte)0), "padding after the last frame");
		Assert.HasCount (StackedTags, titles);
		var writtenAgain = titles.Where (title => !title.AsSpan ().SequenceEqual (storedTit3)).ToList ();
		Assert.HasCount (1, writtenAgain, $"{StackedTags - writtenAgain.Count} of {StackedTags} embedded frames are as stored");
		// The one written again: TIT3, a big-endian size, no flags, an encoding v2.3 defines and all its text.
		var again = writtenAgain[0];
		CollectionAssert.AreEqual ((byte[])[.. "TIT3"u8], again[..4]);
		Assert.AreEqual (again.Length - 10, (again[4] << 24) | (again[5] << 16) | (again[6] << 8) | again[7]);
		Assert.AreEqual (0, again[8] | again[9], "TIT3 flags");
		// ID3v2.3.0 §3.3 defines encodings 0, ISO-8859-1, and 1, UTF-16. Text that fits ISO-8859-1 is written in it
		// (#255), so the body is the byte 00 and the 16 MiB - 1 letters, one byte each.
		Assert.AreEqual (0, again[10], "TIT3 encoding");
		Assert.HasCount (10 + 16 * MiB, again);
		Assert.AreEqual (-1, again.AsSpan (11).IndexOfAnyExcept ((byte)'a'));
	}

	// Only compression keeps a frame as stored. A frame with other format flags and no compression is written again with
	// none, as before: grouped (v2.4 0x40, v2.3 0x20, the group byte first), unsynchronised (v2.4 0x02), or with only a
	// data length indicator (v2.4 0x01, a syncsafe size first).
	[TestMethod]
	[DataRow ((byte)4, (byte)0x40)]
	[DataRow ((byte)3, (byte)0x20)]
	[DataRow ((byte)4, (byte)0x02)]
	[DataRow ((byte)4, (byte)0x01)]
	public void Save_UncompressedFrameWithOtherFormatFlags_IsWrittenAgainWithNone (byte version, byte format)
	{
		var body = Body ("TIT2");
		byte[] stored = format switch {
			0x40 or 0x20 => [0x2A, .. body],
			0x01 => [(byte)((body.Length >> 21) & 0x7F), (byte)((body.Length >> 14) & 0x7F), (byte)((body.Length >> 7) & 0x7F), (byte)(body.Length & 0x7F), .. body],
			_ => body,
		};
		var tag = Id3v2Tag.Read (TestBuilders.Id3v2.CreateTag (version, TestBuilders.Id3v2.CreateFrame ("TIT2", stored, version, 0, format))).Tag!;
		Assert.AreEqual (Text, tag.Title);

		tag.Album = "Edited";
		var saved = tag.Render ().ToArray ();

		Assert.AreEqual (0, FormatFlags (saved, "TIT2"));
		Assert.AreEqual (Text, Id3v2Tag.Read (saved).Tag!.Title);
	}

	// A stacked tag of the same version brings its compressed frame into the merged tag with its stored copy.
	[TestMethod]
	[DataRow ((byte)3)]
	[DataRow ((byte)4)]
	public void Mp3Save_CompressedFrameFromAStackedTagOfTheSameVersion_IsWrittenAsStored (byte version)
	{
		var frame = Compressed ("TIT2", version);
		byte[] mp3 = [
			.. TestBuilders.Id3v2.CreateTag (version, TestBuilders.Id3v2.CreateTextFrame ("TPE1", "Artist", version)),
			.. TestBuilders.Id3v2.CreateTag (version, frame),
			.. AacTestBuilder.Mp3Frames (4),
		];
		var file = Mp3File.Read (mp3).File!;
		Assert.AreEqual (Text, file.Title);

		file.Album = "Edited";
		var saved = file.Render (mp3).ToArray ();

		Assert.IsGreaterThanOrEqualTo (0, IndexOf (saved, frame));
		Assert.AreEqual ("Artist", Mp3File.Read (saved).File!.Artist);
	}

	// A frame the tag no longer holds keeps no stored copy: its stored bytes stop counting in the save's size bound,
	// whichever way it went. The frame's zlib stream is padded to over 1 MB so the bound shows it.
	[TestMethod]
	[DataRow ("TIT2", "set")]
	[DataRow ("TIT2", "null")]
	[DataRow ("APIC", "pictures")]
	[DataRow ("WOAR terminated", "url")]
	[DataRow ("WXXX", "user url")]
	[DataRow ("COMM", "comments")]
	[DataRow ("TXXX", "user text")]
	[DataRow ("TIT2", "clear")]
	public void SizeBound_CompressedFrameTheTagNoLongerHolds_IsNotCounted (string shape, string removal)
	{
		var (id, body) = Shape (shape);
		var tag = Id3v2Tag.Read (TestBuilders.Id3v2.CreateTag (4, TestBuilders.Id3v2.CreateCompressedFrame (id, PaddedZlib (body), body.Length, 4))).Tag!;
		Assert.IsGreaterThan (1_000_000, tag.SizeBound (), "the stored frame counts while the tag holds it");

		switch (removal) {
			case "set": tag.Title = "x"; break;
			case "null": tag.Title = null; break;
			case "pictures": tag.Pictures = []; break;
			case "url": tag.SetUrl ("WOAR", null); break;
			case "user url": tag.SetUserUrl ("DESC", null); break;
			case "comments": tag.RemoveComments (); break;
			case "user text": tag.SetUserText ("DESC", null); break;
			default: tag.Clear (); break;
		}

		Assert.IsLessThan (1_000_000, tag.SizeBound ());
	}

	// The MP3 save path, as the issue reports it: an edit of another field keeps the compressed TIT2 as stored.
	[TestMethod]
	[DataRow ((byte)3)]
	[DataRow ((byte)4)]
	public void Mp3Save_CompressedTitleAnAlbumEditLeavesAlone_IsWrittenAsStored (byte version)
	{
		var frame = Compressed ("TIT2", version);
		byte[] mp3 = [.. TestBuilders.Id3v2.CreateTag (version, frame), .. AacTestBuilder.Mp3Frames (4)];
		var file = Mp3File.Read (mp3).File!;
		Assert.AreEqual (Text, file.Title);

		file.Album = "Edited";
		var saved = file.Render (mp3).ToArray ();

		Assert.IsGreaterThanOrEqualTo (0, IndexOf (saved, frame));
		Assert.AreEqual (Text, Mp3File.Read (saved).File!.Title);
	}

	// A compressed frame with its group byte (§4.1.2 0x40 in v2.4, §3.3.1 0x20 in v2.3) and a status flag (tag alter
	// preservation, 0x40 in v2.4, 0x80 in v2.3) keeps both.
	[TestMethod]
	[DataRow ((byte)3)]
	[DataRow ((byte)4)]
	public void Save_CompressedGroupedFrameAnEditLeavesAlone_KeepsItsFlagsAndGroupByte (byte version)
	{
		var body = Body ("TIT2");
		var zlib = TestBuilders.Id3v2.CompressZlib (body);
		var v24 = version == 4;
		// v2.3 puts the decompressed size, then the group byte; v2.4 the group byte, then the data length indicator.
		byte[] stored = v24
			? [0x2A, .. TestBuilders.Id3v2.CreateCompressedBody (zlib, body.Length, version)]
			: [.. TestBuilders.Id3v2.CreateCompressedBody (zlib, body.Length, version)[..4], 0x2A, .. zlib];
		var frame = TestBuilders.Id3v2.CreateFrame ("TIT2", stored, version, v24 ? (byte)0x40 : (byte)0x80, v24 ? (byte)0x49 : (byte)0xA0);
		var tag = Id3v2Tag.Read (TestBuilders.Id3v2.CreateTag (version, frame)).Tag!;
		Assert.AreEqual (Text, tag.Title);

		tag.Album = "Edited";

		Assert.IsGreaterThanOrEqualTo (0, IndexOf (tag.Render ().ToArray (), frame));
	}

	// An edited frame is new content, written uncompressed with no format flags (§4.1.2), and reads back as edited.
	[TestMethod]
	[DataRow ((byte)3)]
	[DataRow ((byte)4)]
	public void Save_EditedCompressedFrame_IsWrittenAgainUncompressed (byte version)
	{
		var frame = Compressed ("TIT2", version);
		var tag = Id3v2Tag.Read (TestBuilders.Id3v2.CreateTag (version, frame)).Tag!;

		tag.Title = "New title";
		var saved = tag.Render ().ToArray ();

		Assert.AreEqual (-1, IndexOf (saved, frame));
		Assert.AreEqual ("New title", Id3v2Tag.Read (saved).Tag!.Title);
		Assert.AreEqual (0, FormatFlags (saved, "TIT2"));
	}

	// A frame object changed in place (CommentFrame.Text is settable) renders new content, so it is written again.
	[TestMethod]
	[DataRow ((byte)3)]
	[DataRow ((byte)4)]
	public void Save_CompressedCommentChangedInPlace_IsWrittenAgainUncompressed (byte version)
	{
		var frame = Compressed ("COMM", version);
		var tag = Id3v2Tag.Read (TestBuilders.Id3v2.CreateTag (version, frame)).Tag!;

		tag.Comments[0].Text = "Changed in place";
		var saved = tag.Render ().ToArray ();

		Assert.AreEqual (-1, IndexOf (saved, frame));
		Assert.AreEqual (0, FormatFlags (saved, "COMM"));
		Assert.AreEqual ("Changed in place", Id3v2Tag.Read (saved).Tag!.Comments[0].Text);
	}

	// A change to the last character only, far from the frame's first bytes, is a change too.
	[TestMethod]
	[DataRow ((byte)3)]
	[DataRow ((byte)4)]
	public void Save_CompressedCommentWhoseLastCharacterChangedInPlace_IsWrittenAgain (byte version)
	{
		var frame = Compressed ("COMM", version);
		var tag = Id3v2Tag.Read (TestBuilders.Id3v2.CreateTag (version, frame)).Tag!;
		var changed = Text[..^1] + "S";

		tag.Comments[0].Text = changed;
		var saved = tag.Render ().ToArray ();

		Assert.AreEqual (-1, IndexOf (saved, frame));
		Assert.AreEqual (changed, Id3v2Tag.Read (saved).Tag!.Comments[0].Text);
	}

	// A compressed picture that a Pictures assignment puts back, alone or with a new one, is the frame read: it stays as
	// stored.
	[TestMethod]
	[DataRow ((byte)3, false)]
	[DataRow ((byte)4, false)]
	[DataRow ((byte)3, true)]
	[DataRow ((byte)4, true)]
	public void Save_CompressedPictureAPicturesAssignmentPutsBack_IsWrittenAsStored (byte version, bool withANewOne)
	{
		var frame = Compressed ("APIC", version);
		var tag = Id3v2Tag.Read (TestBuilders.Id3v2.CreateTag (version, frame)).Tag!;
		var added = new PictureFrame ("image/png", TagLibSharp2.Core.PictureType.BackCover, "back", new TagLibSharp2.Core.BinaryData (Png));

		tag.Pictures = withANewOne ? [.. tag.Pictures, added] : tag.Pictures;
		var saved = tag.Render ().ToArray ();

		Assert.IsGreaterThanOrEqualTo (0, IndexOf (saved, frame));
		Assert.HasCount (withANewOne ? 2 : 1, Id3v2Tag.Read (saved).Tag!.Pictures);
	}

	// A v2.3 CHAP that embeds a UTF-8 frame, which v2.3 does not define, is written again so its embedded frame is in an
	// encoding v2.3 defines (#255), not kept as stored.
	// The same for a CTOC, and for an embedded frame that is itself compressed, whose encoding byte the check inflates.
	[TestMethod]
	[DataRow ("CHAP", false)]
	[DataRow ("CHAP", true)]
	[DataRow ("CTOC", false)]
	[DataRow ("CTOC", true)]
	public void Save_CompressedV23ChapterEmbeddingAUtf8Frame_IsWrittenAgain (string id, bool embeddedCompressed)
	{
		byte[] tit3 = [3, .. Encoding.UTF8.GetBytes ("Sub \u00E9")];
		var sub = embeddedCompressed
			? TestBuilders.Id3v2.CreateCompressedFrame ("TIT3", TestBuilders.Id3v2.CompressZlib (tit3), tit3.Length, 3)
			: TestBuilders.Id3v2.CreateFrame ("TIT3", tit3, 3);
		var body = id == "CHAP"
			? TestBuilders.Id3v2.CreateChapterBody ("ch1", 0, 1000, 0xFFFFFFFF, 0xFFFFFFFF, sub)
			: TestBuilders.Id3v2.CreateTableOfContentsBody ("toc", true, true, ["ch1"], sub);
		var frame = TestBuilders.Id3v2.CreateCompressedFrame (id, TestBuilders.Id3v2.CompressZlib (body), body.Length, 3);
		var tag = Id3v2Tag.Read (TestBuilders.Id3v2.CreateTag (3, frame)).Tag!;

		tag.Album = "Edited";
		var saved = tag.Render ().ToArray ();

		Assert.AreEqual (-1, IndexOf (saved, frame));
		Assert.AreEqual (0, FormatFlags (saved, id));
		// Written again, uncompressed, in ISO-8859-1 (0) or UTF-16 with a BOM (1), the encodings v2.3 defines (§3.3).
		var embedded = Id3v2WrittenEncodingTests.WrittenFrames (saved).Single (f => f.Id == "TIT3").Body;
		var text = embedded[0] switch {
			0 => Encoding.Latin1.GetString (embedded, 1, embedded.Length - 1),
			1 => Encoding.Unicode.GetString (embedded, 3, embedded.Length - 3),
			_ => null,
		};
		Assert.AreEqual ("Sub \u00E9", text?.TrimEnd ('\0'));
	}

	// Stacked tags merge into the first tag's version (#195). A compressed frame read from a tag of the other version is
	// written again in the merged tag's version: its stored flags and sizes are its own version's.
	[TestMethod]
	[DataRow ((byte)4, (byte)3)]
	[DataRow ((byte)3, (byte)4)]
	public void Mp3Save_CompressedFrameFromAStackedTagOfAnotherVersion_IsWrittenAgainUncompressed (byte outer, byte inner)
	{
		var frame = Compressed ("TIT2", inner);
		byte[] mp3 = [
			.. TestBuilders.Id3v2.CreateTag (outer, TestBuilders.Id3v2.CreateTextFrame ("TPE1", "Artist", outer)),
			.. TestBuilders.Id3v2.CreateTag (inner, frame),
			.. AacTestBuilder.Mp3Frames (4),
		];
		var file = Mp3File.Read (mp3).File!;
		Assert.AreEqual (Text, file.Title);

		file.Album = "Edited";
		var saved = file.Render (mp3).ToArray ();

		Assert.AreEqual (outer, saved[3]);
		Assert.AreEqual (0, FormatFlags (saved, "TIT2"));
		Assert.AreEqual (Text, Mp3File.Read (saved).File!.Title);
	}

	// After Clear the tag holds none of the frames read: a title set to the same text is a new frame.
	[TestMethod]
	[DataRow ((byte)3)]
	[DataRow ((byte)4)]
	public void Save_SameTitleSetAfterClear_IsWrittenAsANewFrame (byte version)
	{
		var tag = Id3v2Tag.Read (TestBuilders.Id3v2.CreateTag (version, Compressed ("TIT2", version))).Tag!;

		tag.Clear ();
		tag.Title = Text;
		var saved = tag.Render ().ToArray ();

		Assert.AreEqual (0, FormatFlags (saved, "TIT2"));
		Assert.AreEqual (Text, Id3v2Tag.Read (saved).Tag!.Title);
	}

	// A zlib stream (RFC 1950) padded with empty stored blocks (RFC 1951 §3.2.4) is far larger than what it inflates to.
	// Written as stored, it counts in the save's size bound at its stored size, so the size check refuses a tag it would
	// make too large, and the save does not throw (#275).
	[TestMethod]
	public void SizeRefusal_CompressedFrameLargerThanItsContent_CountsAtItsStoredSize ()
	{
		var body = Body ("TIT2");
		var frame = TestBuilders.Id3v2.CreateCompressedFrame ("TIT2", PaddedZlib (body), body.Length, 4);
		var tag = Id3v2Tag.Read (TestBuilders.Id3v2.CreateTag (4, frame)).Tag!;
		Assert.AreEqual (Text, tag.Title);
		tag.Album = "Edited";

		var rendered = tag.Render ().Length;

		Assert.IsGreaterThan (1_000_000, rendered, "the frame is written as stored");
		Assert.IsGreaterThanOrEqualTo ((long)rendered, tag.SizeBound (), "the bound");
		using (Id3v2TagTooLargeException.LowerLimit (rendered - Id3v2Header.HeaderSize - 1))
			Assert.IsNotNull (Id3v2Tag.SizeRefusal (tag));
	}

	// A zlib stream (RFC 1950) of 200,000 empty stored blocks (RFC 1951 §3.2.4), then one final stored block of data.
	static byte[] PaddedZlib (byte[] data)
	{
		var zlib = new List<byte> { 0x78, 0x01 };
		for (var i = 0; i < 200_000; i++)
			zlib.AddRange ([0x00, 0x00, 0x00, 0xFF, 0xFF]);
		zlib.AddRange ([0x01, (byte)data.Length, (byte)(data.Length >> 8), (byte)~data.Length, (byte)(~data.Length >> 8)]);
		zlib.AddRange (data);
		zlib.AddRange (Adler32 (data));
		return [.. zlib];
	}

	static byte[] Adler32 (byte[] data)
	{
		uint a = 1, b = 0;
		foreach (var x in data) {
			a = (a + x) % 65521;
			b = (b + a) % 65521;
		}
		var sum = (b << 16) | a;
		return [(byte)(sum >> 24), (byte)(sum >> 16), (byte)(sum >> 8), (byte)sum];
	}

	// The format flags byte (byte 9 of a v2.3 or v2.4 frame header) of the first frame with this ID, found by walking the
	// frame headers of ID3v2.4.0 structure §4 (sizes big-endian in v2.3, syncsafe in v2.4).
	static int FormatFlags (byte[] tag, string id)
	{
		var v24 = tag[3] == 4;
		var end = 10 + ((tag[6] << 21) | (tag[7] << 14) | (tag[8] << 7) | tag[9]);
		for (var at = 10; at + 10 <= end && tag[at] != 0;) {
			var size = v24
				? (tag[at + 4] << 21) | (tag[at + 5] << 14) | (tag[at + 6] << 7) | tag[at + 7]
				: (tag[at + 4] << 24) | (tag[at + 5] << 16) | (tag[at + 6] << 8) | tag[at + 7];
			if (Encoding.ASCII.GetString (tag, at, 4) == id)
				return tag[at + 9];
			at += 10 + size;
		}
		throw new AssertFailedException ($"no {id} frame");
	}
}
