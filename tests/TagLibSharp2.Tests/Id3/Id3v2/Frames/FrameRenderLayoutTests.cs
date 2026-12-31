// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Id3.Id3v2.Frames;

namespace TagLibSharp2.Tests.Id3.Id3v2.Frames;

/// <summary>
/// The bytes each frame kind renders, against a body written out by hand from the layout its specification clause
/// gives (id3v2.4.0-frames, and the ID3v2 Chapter Frame Addendum for CHAP and CTOC). A render read back by this
/// library's own reader proves nothing about a layout the reader is lenient about (a UTF-16 string with no BOM, a
/// short POPM counter), so nothing here reads the bytes back.
/// </summary>
/// <remarks>
/// Where the specification allows a choice, the comment says which one this library makes: UTF-16 is written
/// little-endian (id3v2.4.0-structure §4 allows either order under a BOM), and the last string of a frame has no
/// terminator. The involved-people lists are in <c>Id3v2V23MultiValueTests</c>.
/// </remarks>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Id3")]
[TestCategory ("Id3v2")]
public sealed class FrameRenderLayoutTests
{
	static void AssertBody (byte[] expected, BinaryData rendered) =>
		CollectionAssert.AreEqual (expected, rendered.ToArray (), $"rendered {Convert.ToHexString (rendered.Span)}, expected {Convert.ToHexString (expected)}");

	// §4.2: text encoding, then the text. Encoding 0 is ISO-8859-1 (structure §4).
	[TestMethod]
	public void Text_Latin1_IsTheEncodingByteAndTheText () =>
		AssertBody ([0x00, .. "Test"u8], new TextFrame ("TIT2", "Test", TextEncodingType.Latin1).RenderContent ());

	// Structure §4: encoding 3 is UTF-8. U+65E5 is E6 97 A5.
	[TestMethod]
	public void Text_Utf8_IsTheEncodingByteAndTheText () =>
		AssertBody ([0x03, (byte)'A', 0xE6, 0x97, 0xA5], new TextFrame ("TIT2", "A\u65E5", TextEncodingType.Utf8).RenderContent ());

	// Structure §4: encoding 1 is UTF-16 with a BOM. FF FE says little-endian: 'A' is 41 00, U+65E5 is E5 65.
	[TestMethod]
	public void Text_Utf16_StartsWithABom () =>
		AssertBody ([0x01, 0xFF, 0xFE, 0x41, 0x00, 0xE5, 0x65], new TextFrame ("TIT2", "A\u65E5", TextEncodingType.Utf16WithBom).RenderContent ());

	// §4.2.6 TXXX: text encoding, description, 00, value.
	[TestMethod]
	public void UserText_Latin1_IsDescriptionTerminatorValue () =>
		AssertBody ([0x00, .. "TEST"u8, 0x00, .. "hello"u8], new UserTextFrame ("TEST", "hello", TextEncodingType.Latin1).RenderContent ());

	// §4.2.6 with encoding 1: each string has its own BOM, and the description ends with a 16-bit terminator
	// (structure §4: "Strings ... terminated with $00 00" for UTF-16).
	[TestMethod]
	public void UserText_Utf16_HasABomBeforeEachStringAndATwoByteTerminator () =>
		AssertBody ([0x01, 0xFF, 0xFE, 0x44, 0x00, 0x65, 0x00, 0x00, 0x00, 0xFF, 0xFE, 0xE5, 0x65],
			new UserTextFrame ("De", "\u65E5", TextEncodingType.Utf16WithBom).RenderContent ());

	// §4.2.6 with encoding 3: one terminator byte after the description.
	[TestMethod]
	public void UserText_Utf8_IsDescriptionTerminatorValue () =>
		AssertBody ([0x03, .. "DESC"u8, 0x00, .. "v\u00E4lue"u8], new UserTextFrame ("DESC", "v\u00E4lue").RenderContent ());

	// §4.2.6: an empty description is its terminator alone, and an empty value is no bytes.
	[TestMethod]
	public void UserText_EmptyDescriptionOrValue_KeepsTheTerminator ()
	{
		AssertBody ([0x03, 0x00, (byte)'v'], new UserTextFrame ("", "v").RenderContent ());
		AssertBody ([0x03, (byte)'d', 0x00], new UserTextFrame ("d", "").RenderContent ());
	}

	// §4.10 COMM: text encoding, language (3 bytes), short content description, 00, the text.
	[TestMethod]
	public void Comment_Utf8_IsLanguageDescriptionTerminatorText () =>
		AssertBody ([0x03, .. "fra"u8, .. "Desc"u8, 0x00, .. "Comment \u2615"u8], new CommentFrame ("Comment \u2615", "fra", "Desc").RenderContent ());

	// §4.10 with encoding 1: the language stays three ISO-8859-1 bytes; each string has its own BOM.
	[TestMethod]
	public void Comment_Utf16_HasABomBeforeEachString () =>
		AssertBody ([0x01, .. "eng"u8, 0xFF, 0xFE, 0x44, 0x00, 0x00, 0x00, 0xFF, 0xFE, 0x54, 0x00, 0xE5, 0x65],
			new CommentFrame ("T\u65E5", "eng", "D", TextEncodingType.Utf16WithBom).RenderContent ());

	// §4.8 USLT: text encoding, language, content descriptor, 00, the lyrics. A line break is 0A (structure §4).
	[TestMethod]
	public void Lyrics_Latin1_IsLanguageDescriptionTerminatorText () =>
		AssertBody ([0x00, .. "eng"u8, .. "d"u8, 0x00, .. "Line1"u8, 0x0A, .. "Line2"u8],
			new LyricsFrame ("Line1\nLine2", "eng", "d", TextEncodingType.Latin1).RenderContent ());

	// §4.8 with encoding 1: a BOM before the descriptor and before the lyrics, and a 16-bit terminator between them.
	[TestMethod]
	public void Lyrics_Utf16_HasABomBeforeEachString () =>
		AssertBody ([0x01, .. "eng"u8, 0xFF, 0xFE, 0x64, 0x00, 0x00, 0x00, 0xFF, 0xFE, 0xE5, 0x65, 0x4C, 0x00],
			new LyricsFrame ("\u65E5L", "eng", "d", TextEncodingType.Utf16WithBom).RenderContent ());

	// §4.8: an empty content descriptor is its terminator alone.
	[TestMethod]
	public void Lyrics_EmptyDescription_IsTheTerminatorAlone () =>
		AssertBody ([0x03, .. "eng"u8, 0x00, .. "la"u8], new LyricsFrame ("la").RenderContent ());

	// §4.14 APIC: text encoding, MIME type, 00, picture type (03 is the front cover), description, 00, picture data.
	[TestMethod]
	public void Picture_Utf8_IsMimeTypeDescriptionData () =>
		AssertBody ([0x03, .. "image/png"u8, 0x00, 0x03, .. "Cover"u8, 0x00, 0x89, 0x50],
			new PictureFrame ("image/png", PictureType.FrontCover, "Cover", [0x89, 0x50]).RenderContent ());

	// §4.14 with encoding 1: the MIME type is always ISO-8859-1; the description has a BOM and a 16-bit terminator.
	// ExifTool reads a UTF-16 description with no BOM as big-endian, so a missing BOM shows as other characters.
	[TestMethod]
	public void Picture_Utf16_DescriptionStartsWithABom () =>
		AssertBody ([0x01, .. "image/png"u8, 0x00, 0x03, 0xFF, 0xFE, 0xE5, 0x65, 0x00, 0x00, 0x89, 0x50],
			new PictureFrame ("image/png", PictureType.FrontCover, "\u65E5", [0x89, 0x50], TextEncodingType.Utf16WithBom).RenderContent ());

	// §4.14: an empty description is its terminator alone. Picture type 04 is the back cover.
	[TestMethod]
	public void Picture_EmptyDescription_IsTheTerminatorAlone () =>
		AssertBody ([0x03, .. "image/jpeg"u8, 0x00, 0x04, 0x00, 0xFF, 0xD8],
			new PictureFrame ("image/jpeg", PictureType.BackCover, "", [0xFF, 0xD8]).RenderContent ());

	// §4.15 GEOB: text encoding, MIME type, 00, filename, 00, content description, 00, the object.
	[TestMethod]
	public void GeneralObject_Latin1_IsMimeTypeFileNameDescriptionData () =>
		AssertBody ([0x00, .. "text/plain"u8, 0x00, .. "a.txt"u8, 0x00, .. "Desc"u8, 0x00, 0x01, 0x02],
			new GeneralObjectFrame ("text/plain", "a.txt", "Desc", new BinaryData ([0x01, 0x02]), TextEncodingType.Latin1).RenderContent ());

	// §4.15 with encoding 1: the MIME type is ISO-8859-1; the filename and the description each have a BOM and a 16-bit
	// terminator.
	[TestMethod]
	public void GeneralObject_Utf16_HasABomBeforeTheFileNameAndTheDescription () =>
		AssertBody ([0x01, .. "a/b"u8, 0x00, 0xFF, 0xFE, 0x66, 0x00, 0x00, 0x00, 0xFF, 0xFE, 0xE5, 0x65, 0x44, 0x00, 0x00, 0x00, 0x07],
			new GeneralObjectFrame ("a/b", "f", "\u65E5D", new BinaryData ([0x07]), TextEncodingType.Utf16WithBom).RenderContent ());

	// Structure §4: encoding 2 is UTF-16BE without a BOM: 'f' is 00 66, U+65E5 is 65 E5, 'D' is 00 44.
	[TestMethod]
	public void GeneralObject_Utf16BigEndian_HasNoBom () =>
		AssertBody ([0x02, .. "a/b"u8, 0x00, 0x00, 0x66, 0x00, 0x00, 0x65, 0xE5, 0x00, 0x44, 0x00, 0x00, 0x07],
			new GeneralObjectFrame ("a/b", "f", "\u65E5D", new BinaryData ([0x07]), TextEncodingType.Utf16BE).RenderContent ());

	// §4.17 POPM: email, 00, rating (1 byte), counter.
	// §4.17: "If no personal counter is wanted it may be omitted."
	[TestMethod]
	public void Popularimeter_NoCounter_EndsAtTheRating () =>
		AssertBody ([.. "a@b.com"u8, 0x00, 0x80], new PopularimeterFrame ("a@b.com", 128, 0).RenderContent ());

	// §4.17: the counter is a big-endian integer of at least 32 bits (structure §2: "multibyte numbers ... are
	// big-endian"; §4.17's layout shows four counter bytes): 0x01020304 is 01 02 03 04. The rating is 0xC4.
	[TestMethod]
	public void Popularimeter_ThirtyTwoBitCounter_IsFourBigEndianBytes () =>
		AssertBody ([.. "a@b.com"u8, 0x00, 0xC4, 0x01, 0x02, 0x03, 0x04], new PopularimeterFrame ("a@b.com", 196, 0x01020304).RenderContent ());

	// §4.17: "When the counter reaches all one's, one byte is inserted in front of the counter thus making the counter
	// eight bits bigger": a count past 32 bits has as many bytes as it needs, so 0x0102030405 is 01 02 03 04 05.
	[TestMethod]
	public void Popularimeter_CounterPastThirtyTwoBits_IsFiveBigEndianBytes () =>
		AssertBody ([.. "a@b.com"u8, 0x00, 0xC4, 0x01, 0x02, 0x03, 0x04, 0x05], new PopularimeterFrame ("a@b.com", 196, 0x01_0203_0405).RenderContent ());

	// §4.27 PRIV: owner identifier, 00, the private data.
	[TestMethod]
	public void Private_IsOwnerTerminatorData () =>
		AssertBody ([.. "com.example"u8, 0x00, 0x01, 0x02, 0x03], new PrivateFrame ("com.example", new BinaryData ([0x01, 0x02, 0x03])).RenderContent ());

	// §4.1 UFID: owner identifier, 00, identifier (up to 64 bytes of binary data). MusicBrainz's owner is
	// "http://musicbrainz.org" and its identifier the recording ID as text (Picard's ID3 mapping).
	[TestMethod]
	public void UniqueFileId_IsOwnerTerminatorIdentifier () =>
		AssertBody ([.. "http://musicbrainz.org"u8, 0x00, .. "f4e7c9d8"u8], new UniqueFileIdFrame ("http://musicbrainz.org", "f4e7c9d8").RenderContent ());

	// §4.3 W***: the URL alone, with no encoding byte.
	[TestMethod]
	public void Url_IsTheUrlAlone () =>
		AssertBody ([.. "http://example.com/a"u8], new UrlFrame ("WOAR", "http://example.com/a").RenderContent ());

	// §4.3.2 WXXX: text encoding, description, 00, the URL (always ISO-8859-1).
	[TestMethod]
	public void UserUrl_Latin1_IsDescriptionTerminatorUrl () =>
		AssertBody ([0x00, .. "Desc"u8, 0x00, .. "http://example.com/"u8], new UserUrlFrame ("http://example.com/", "Desc", TextEncodingType.Latin1).RenderContent ());

	// §4.3.2 with encoding 1: the description has a BOM and a 16-bit terminator; the URL stays ISO-8859-1.
	[TestMethod]
	public void UserUrl_Utf16_DescriptionStartsWithABom () =>
		AssertBody ([0x01, 0xFF, 0xFE, 0xE5, 0x65, 0x00, 0x00, .. "http://a/"u8], new UserUrlFrame ("http://a/", "\u65E5", TextEncodingType.Utf16WithBom).RenderContent ());

	// §4.9 SYLT: text encoding, language, time stamp format (02 is milliseconds), content type (01 is lyrics), content
	// descriptor, 00, then for each item its text, 00, and a 32-bit big-endian time stamp: 1000 is 00 00 03 E8.
	[TestMethod]
	public void SyncLyrics_Latin1_IsHeaderThenTextTerminatorTimestampItems ()
	{
		var frame = new SyncLyricsFrame {
			Language = "eng",
			Description = "d",
			TimestampFormat = TimestampFormat.Milliseconds,
			ContentType = SyncLyricsType.Lyrics,
			Encoding = TextEncodingType.Latin1,
		};
		frame.AddSyncItem ("Hi", 1000);
		frame.AddSyncItem ("Yo", 65536);

		AssertBody ([0x00, .. "eng"u8, 0x02, 0x01, .. "d"u8, 0x00, .. "Hi"u8, 0x00, 0x00, 0x00, 0x03, 0xE8, .. "Yo"u8, 0x00, 0x00, 0x01, 0x00, 0x00],
			frame.RenderContent ());
	}

	// §4.9 with encoding 1: the descriptor and each item's text have a BOM and a 16-bit terminator.
	[TestMethod]
	public void SyncLyrics_Utf16_HasABomBeforeTheDescriptorAndEachText ()
	{
		var frame = new SyncLyricsFrame {
			Language = "eng",
			Description = "d",
			TimestampFormat = TimestampFormat.Milliseconds,
			ContentType = SyncLyricsType.Lyrics,
			Encoding = TextEncodingType.Utf16WithBom,
		};
		frame.AddSyncItem ("\u65E5A", 258);

		AssertBody ([0x01, .. "eng"u8, 0x02, 0x01, 0xFF, 0xFE, 0x64, 0x00, 0x00, 0x00, 0xFF, 0xFE, 0xE5, 0x65, 0x41, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01, 0x02],
			frame.RenderContent ());
	}

	// Chapter Frame Addendum §3.1 CHAP: element ID, 00, start time, end time, start offset, end offset (four 32-bit
	// big-endian fields; FF FF FF FF in an offset means "use the time instead"), then embedded frames. The title is a
	// TIT2 with a tag's frame header: ID, syncsafe size (6), two flag bytes, then encoding 3 and the text.
	[TestMethod]
	public void Chapter_IsElementIdTimesOffsetsAndAnEmbeddedTitle ()
	{
		var chapter = new ChapterFrame ("ch1", 400, 90000) { Title = "Intro" };

		AssertBody ([.. "ch1"u8, 0x00,
			0x00, 0x00, 0x01, 0x90,
			0x00, 0x01, 0x5F, 0x90,
			0xFF, 0xFF, 0xFF, 0xFF,
			0xFF, 0xFF, 0xFF, 0xFF,
			.. "TIT2"u8, 0x00, 0x00, 0x00, 0x06, 0x00, 0x00, 0x03, .. "Intro"u8], chapter.RenderContent ());
	}

	// An embedded frame of 128 bytes or more, where a syncsafe size and a big-endian one differ: the title's body is
	// the encoding byte and 199 letters, 200 bytes, which is 00 00 01 48 syncsafe (id3v2.4.0-structure §4.1) and
	// would be 00 00 00 C8 as a plain integer.
	[TestMethod]
	public void Chapter_EmbeddedTitleOfTwoHundredBytes_HasASyncsafeSize ()
	{
		var chapter = new ChapterFrame ("c", 2, 3) { Title = new string ('t', 199) };

		AssertBody ([(byte)'c', 0x00,
			0x00, 0x00, 0x00, 0x02,
			0x00, 0x00, 0x00, 0x03,
			0xFF, 0xFF, 0xFF, 0xFF,
			0xFF, 0xFF, 0xFF, 0xFF,
			.. "TIT2"u8, 0x00, 0x00, 0x01, 0x48, 0x00, 0x00, 0x03, .. Enumerable.Repeat ((byte)'t', 199)], chapter.RenderContent ());
	}

	// §3.1: byte offsets are 32-bit big-endian, from the start of the file: 5000 is 00 00 13 88, 15000 is 00 00 3A 98.
	[TestMethod]
	public void Chapter_ByteOffsets_AreBigEndian ()
	{
		var chapter = new ChapterFrame ("c", 0, 1) { StartByteOffset = 5000, EndByteOffset = 15000 };

		AssertBody ([(byte)'c', 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x13, 0x88, 0x00, 0x00, 0x3A, 0x98],
			chapter.RenderContent ());
	}

	// Chapter Frame Addendum §3.2 CTOC: element ID, 00, flags (bit 1 top-level, bit 0 ordered: 03), entry count, each
	// child element ID with its 00, then embedded frames.
	[TestMethod]
	public void TableOfContents_IsElementIdFlagsCountChildrenAndAnEmbeddedTitle ()
	{
		var toc = new TableOfContentsFrame ("toc") { IsTopLevel = true, IsOrdered = true, Title = "TOC" };
		toc.AddChildElement ("ch1");
		toc.AddChildElement ("ch2");

		AssertBody ([.. "toc"u8, 0x00, 0x03, 0x02, .. "ch1"u8, 0x00, .. "ch2"u8, 0x00,
			.. "TIT2"u8, 0x00, 0x00, 0x00, 0x04, 0x00, 0x00, 0x03, .. "TOC"u8], toc.RenderContent ());
	}

	// §3.2: flag a (bit 1, 02) is "Top-level" and flag b (bit 0, 01) is "Ordered"; a table that is neither has 00.
	[TestMethod]
	[DataRow (false, false, (byte)0x00)]
	[DataRow (true, false, (byte)0x02)]
	[DataRow (false, true, (byte)0x01)]
	public void TableOfContents_Flags_AreTopLevelInBitOneAndOrderedInBitZero (bool topLevel, bool ordered, byte flags)
	{
		var toc = new TableOfContentsFrame ("t") { IsTopLevel = topLevel, IsOrdered = ordered };
		toc.AddChildElement ("c");

		AssertBody ([(byte)'t', 0x00, flags, 0x01, (byte)'c', 0x00], toc.RenderContent ());
	}

	// The other direction, for the shapes whose only read was a render read back: the same hand-written bodies, read.

	[TestMethod]
	public void Read_Utf16Comment_TakesTheLanguageAndBothStrings ()
	{
		var frame = CommentFrame.Read ([0x01, .. "fra"u8, 0xFF, 0xFE, 0x44, 0x00, 0x00, 0x00, 0xFF, 0xFE, 0x54, 0x00, 0xE5, 0x65], Id3v2Version.V24).Frame!;

		Assert.AreEqual ("fra", frame.Language);
		Assert.AreEqual ("D", frame.Description);
		Assert.AreEqual ("T\u65E5", frame.Text);
	}

	[TestMethod]
	public void Read_Utf16Lyrics_TakesTheLanguageAndBothStrings ()
	{
		var frame = LyricsFrame.Read ([0x01, .. "deu"u8, 0xFF, 0xFE, 0x64, 0x00, 0x00, 0x00, 0xFF, 0xFE, 0xE5, 0x65, 0x4C, 0x00], Id3v2Version.V24).Frame!;

		Assert.AreEqual ("deu", frame.Language);
		Assert.AreEqual ("d", frame.Description);
		Assert.AreEqual ("\u65E5L", frame.Text);
	}

	[TestMethod]
	public void Read_UserTextWithAnEmptyDescriptionOrValue_KeepsTheOther ()
	{
		var noDescription = UserTextFrame.Read ([0x03, 0x00, (byte)'v'], Id3v2Version.V24).Frame!;
		var noValue = UserTextFrame.Read ([0x03, (byte)'d', 0x00], Id3v2Version.V24).Frame!;

		Assert.AreEqual ("", noDescription.Description);
		Assert.AreEqual ("v", noDescription.Value);
		Assert.AreEqual ("d", noValue.Description);
		Assert.AreEqual ("", noValue.Value);
	}

	[TestMethod]
	public void Read_Utf16UserUrl_TakesTheDescriptionAndTheLatin1Url ()
	{
		var frame = UserUrlFrame.Read ([0x01, 0xFF, 0xFE, 0xE5, 0x65, 0x00, 0x00, .. "http://a/"u8], Id3v2Version.V24).Frame!;

		Assert.AreEqual ("\u65E5", frame.Description);
		Assert.AreEqual ("http://a/", frame.Url);
	}

	[TestMethod]
	public void Read_Utf16SyncLyrics_TakesTheHeaderAndEachItem ()
	{
		var frame = SyncLyricsFrame.Read ([0x01, .. "fra"u8, 0x02, 0x01, 0xFF, 0xFE, 0x64, 0x00, 0x00, 0x00,
			0xFF, 0xFE, 0xE5, 0x65, 0x41, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01, 0x02,
			0xFF, 0xFE, 0x42, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00], Id3v2Version.V24).Frame!;

		Assert.AreEqual ("fra", frame.Language);
		Assert.AreEqual (TimestampFormat.Milliseconds, frame.TimestampFormat);
		Assert.AreEqual (SyncLyricsType.Lyrics, frame.ContentType);
		Assert.AreEqual ("d", frame.Description);
		Assert.HasCount (2, frame.SyncItems);
		Assert.AreEqual ("\u65E5A", frame.SyncItems[0].Text);
		Assert.AreEqual (258u, frame.SyncItems[0].Timestamp);
		Assert.AreEqual ("B", frame.SyncItems[1].Text);
		Assert.AreEqual (65536u, frame.SyncItems[1].Timestamp);
	}

	[TestMethod]
	public void Read_UniqueFileIdWithNoIdentifier_HasTheOwnerAndAnEmptyIdentifier ()
	{
		var frame = UniqueFileIdFrame.Read ([.. "http://example.com"u8, 0x00], Id3v2Version.V24).Frame!;

		Assert.AreEqual ("http://example.com", frame.Owner);
		Assert.AreEqual (0, frame.Identifier.Length);
	}

	[TestMethod]
	public void Read_PrivateWithALongOwner_SplitsAtTheFirstTerminator ()
	{
		var owner = "com.example." + new string ('x', 300);

		var frame = PrivateFrame.Read ([.. System.Text.Encoding.ASCII.GetBytes (owner), 0x00, 0x00, 0x07], Id3v2Version.V24).Frame!;

		Assert.AreEqual (owner, frame.OwnerId);
		CollectionAssert.AreEqual ((byte[])[0x00, 0x07], frame.Data.ToArray ());
	}

	[TestMethod]
	public void Read_PopularimeterCounterOfFiveBytes_IsRead ()
	{
		var frame = PopularimeterFrame.Read ([.. "a@b.com"u8, 0x00, 0xFF, 0x01, 0x00, 0x00, 0x00, 0x02], Id3v2Version.V24).Frame!;

		Assert.AreEqual ("a@b.com", frame.Email);
		Assert.AreEqual (255, frame.Rating);
		Assert.AreEqual (0x1_0000_0002ul, frame.PlayCount);
	}

	[TestMethod]
	public void Read_ChapterWithTimesOffsetsAndATitle_TakesEachField ()
	{
		var frame = ChapterFrame.Read ([.. "ch1"u8, 0x00,
			0x00, 0x00, 0x01, 0x90,
			0x00, 0x01, 0x5F, 0x90,
			0x00, 0x00, 0x13, 0x88,
			0x00, 0x00, 0x3A, 0x98,
			.. TestBuilders.Id3v2.CreateTextFrame ("TIT2", "Intro", 4, TextEncodingType.Utf8)], Id3v2Version.V24).Frame!;

		Assert.AreEqual ("ch1", frame.ElementId);
		Assert.AreEqual (400u, frame.StartTimeMs);
		Assert.AreEqual (90000u, frame.EndTimeMs);
		Assert.AreEqual (5000u, frame.StartByteOffset);
		Assert.AreEqual (15000u, frame.EndByteOffset);
		Assert.AreEqual ("Intro", frame.Title);
	}

	[TestMethod]
	[DataRow ((byte)0x00, false, false)]
	[DataRow ((byte)0x02, true, false)]
	[DataRow ((byte)0x01, false, true)]
	[DataRow ((byte)0x03, true, true)]
	public void Read_TableOfContents_TakesEachFlagTheChildrenAndTheTitle (byte flags, bool topLevel, bool ordered)
	{
		var frame = TableOfContentsFrame.Read ([.. "toc"u8, 0x00, flags, 0x02, .. "ch1"u8, 0x00, .. "ch2"u8, 0x00,
			.. TestBuilders.Id3v2.CreateTextFrame ("TIT2", "TOC", 4, TextEncodingType.Utf8)], Id3v2Version.V24).Frame!;

		Assert.AreEqual ("toc", frame.ElementId);
		Assert.AreEqual (topLevel, frame.IsTopLevel);
		Assert.AreEqual (ordered, frame.IsOrdered);
		CollectionAssert.AreEqual ((string[])["ch1", "ch2"], frame.ChildElementIds.ToArray ());
		Assert.AreEqual ("TOC", frame.Title);
	}
}
