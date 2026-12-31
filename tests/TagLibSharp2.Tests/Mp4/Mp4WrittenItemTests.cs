// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Text;
using TagLibSharp2.Core;
using TagLibSharp2.Mp4;

namespace TagLibSharp2.Tests.Mp4;

/// <summary>
/// The bytes a set member is saved as, compared with the item other software reads, never with what this library
/// reads back. A saved file is searched for the whole expected <c>ilst</c> box: one item, made of its four-character
/// code and one <c>data</c> box (size, "data", a version byte and a 24-bit type, a 32-bit locale, the value).
/// <list type="bullet">
/// <item>The codes are the ones ExifTool 13.71 names in its QuickTime ItemList table; each row names the tag ExifTool
/// prints for a file this library saved with that member set (<c>exiftool -G1 -a -s</c>).</item>
/// <item>The types are the QuickTime File Format well-known types: 1 UTF-8, 21 a big-endian signed integer, 13 JPEG,
/// 14 PNG.</item>
/// </list>
/// The track, disc, tempo, movement and rating items are in <c>Kit/Golden/Mp4ItunesLayoutTests</c>.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Mp4")]
public sealed class Mp4WrittenItemTests
{
	// The value has two- and three-byte UTF-8 characters, so a Latin-1 or UTF-16 write differs.
	const string Value = "Ünï ✓ value";

	[TestMethod]
	[DataRow ("Title", "©nam", "Title")]
	[DataRow ("Artist", "©ART", "Artist")]
	[DataRow ("Album", "©alb", "Album")]
	[DataRow ("AlbumArtist", "aART", "AlbumArtist")]
	[DataRow ("Comment", "©cmt", "Comment")]
	[DataRow ("Year", "©day", "ContentCreateDate")]
	[DataRow ("Genre", "©gen", "Genre")]
	[DataRow ("Composer", "©wrt", "Composer")]
	[DataRow ("Grouping", "©grp", "Grouping")]
	[DataRow ("Lyrics", "©lyr", "Lyrics")]
	[DataRow ("EncoderSettings", "©too", "Encoder")]
	[DataRow ("EncodedBy", "©enc", "EncodedBy")]
	[DataRow ("Copyright", "cprt", "Copyright")]
	[DataRow ("Description", "desc", "Description")]
	[DataRow ("Publisher", "©pub", "Publisher")]
	[DataRow ("AlbumSort", "soal", "SortAlbum")]
	[DataRow ("ArtistSort", "soar", "SortArtist")]
	[DataRow ("TitleSort", "sonm", "SortName")]
	[DataRow ("AlbumArtistSort", "soaa", "SortAlbumArtist")]
	[DataRow ("ComposerSort", "soco", "SortComposer")]
	[DataRow ("Work", "©wrk", "Work")]
	[DataRow ("Movement", "©mvn", "MovementName")]
	[DataRow ("PodcastCategory", "catg", "Category")]
	[DataRow ("PodcastKeywords", "keyw", "Keyword")]
	public void TextMember_IsSavedAsOneUtf8ItemUnderItsCode (string member, string code, string exifToolName)
	{
		var saved = SaveWith (tag => Set (tag, member, Value));

		var expected = TestBuilders.Mp4.CreateBox ("ilst", TestBuilders.Mp4.CreateIlstChild (code, 1, Encoding.UTF8.GetBytes (Value)));
		Assert.AreEqual (1, Kit.Bytes.Count (saved, expected),
			$"{member} is not saved as the one item {code} (ExifTool's {exifToolName}) with a type 1 data atom: {Ilst (saved)}");
	}

	// A flag is one byte, 1, of type 21. MediaInfo 26.12 shows "Compilation : Yes" and "Podcast : Yes" for these items
	// and neither line for the same byte under type 0; an iTunes file's pgap is one byte of type 21 (measured for the
	// audit in #350). ExifTool 13.71 prints Compilation, PlayGap and Podcast for the three codes.
	[TestMethod]
	[DataRow ("IsCompilation", "cpil", "Compilation")]
	[DataRow ("IsGapless", "pgap", "PlayGap")]
	[DataRow ("IsPodcast", "pcst", "Podcast")]
	public void Flag_IsSavedAsOneByteOfType21 (string member, string code, string exifToolName)
	{
		var saved = SaveWith (tag => Set (tag, member, true));

		var expected = TestBuilders.Mp4.CreateBox ("ilst", TestBuilders.Mp4.CreateIlstChild (code, 21, [1]));
		Assert.AreEqual (1, Kit.Bytes.Count (saved, expected),
			$"{member} is not saved as the one item {code} (ExifTool's {exifToolName}), one byte 01 of type 21: {Ilst (saved)}");
	}

	// The file read has no udta, so the save writes a new meta. Its handler is "mdir" with the manufacturer "appl"
	// (ISO/IEC 14496-12 section 8.4.3 for the hdlr layout: version and flags, pre_defined, handler_type, then three
	// reserved words, the first of which iTunes sets to "appl"). MediaInfo 26.12 shows no Title for the same ilst under
	// an "mdta" handler.
	[TestMethod]
	public void ASaveIntoAFileWithNoMeta_WritesTheItunesHandler ()
	{
		var input = TestBuilders.Mp4.CreateMinimalM4a (Mp4CodecType.Aac);
		Assert.AreEqual (0, Kit.Bytes.Count (input, "meta"u8), "the input already has a meta box");

		var saved = SaveWith (tag => tag.Title = Value);

		// meta is a FullBox: its type, its version and flags, then its first box, which is the whole hdlr box: size 33,
		// "hdlr", version and flags, pre_defined, "mdir", "appl", two zero reserved words and an empty name.
		Assert.AreEqual (1, Kit.Bytes.Count (saved, "meta"u8), "one meta box");
		var meta = saved.AsSpan ().IndexOf ("meta"u8);
		CollectionAssert.AreEqual (new byte[] { 0, 0, 0, 0 }, saved[(meta + 4)..(meta + 8)], "the meta box's version and flags");
		byte[] handler = [
			0, 0, 0, 33, .. "hdlr"u8, 0, 0, 0, 0, 0, 0, 0, 0, .. "mdir"u8, .. "appl"u8, 0, 0, 0, 0, 0, 0, 0, 0, 0];
		CollectionAssert.AreEqual (handler, TestBuilders.Mp4.CreateMetaHdlr (), "the Kit's handler box is the one written out here");
		CollectionAssert.AreEqual (handler, saved[(meta + 8)..(meta + 8 + handler.Length)], $"the first box of meta is not that handler: {Convert.ToHexString (saved)}");
		Assert.AreEqual (1, Kit.Bytes.Count (saved, "hdlr"u8) - Kit.Bytes.Count (input, "hdlr"u8), "one handler box is added");
	}

	// A cover is one data atom of type 13 (JPEG) or 14 (PNG) holding the image bytes. ExifTool 13.71 prints
	// "CoverArt: (Binary data ...)" for either; MediaInfo 26.12 shows "Cover : Yes".
	[TestMethod]
	[DataRow ("image/jpeg", 13, new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0, 16, 0x4A, 0x46, 0x49, 0x46 })]
	[DataRow ("image/png", 14, new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2 })]
	public void Cover_IsSavedAsOneItemOfItsImageType (string mimeType, int type, byte[] image)
	{
		var saved = SaveWith (tag => tag.Pictures = [new Mp4Picture (mimeType, PictureType.FrontCover, "", new BinaryData (image))]);

		var expected = TestBuilders.Mp4.CreateBox ("ilst", TestBuilders.Mp4.CreateIlstChild ("covr", type, image));
		Assert.AreEqual (1, Kit.Bytes.Count (saved, expected), $"the {mimeType} cover is not saved as one covr item of type {type}: {Ilst (saved)}");
	}

	static byte[] SaveWith (Action<Mp4Tag> edit)
	{
		var input = TestBuilders.Mp4.CreateMinimalM4a (Mp4CodecType.Aac);
		var read = Mp4File.Read (input);
		Assert.IsTrue (read.IsSuccess, read.Error);
		var file = read.File!;
		file.Tag ??= new Mp4Tag ();
		edit (file.Tag);
		return file.Render (input).ToArray ();
	}

	static void Set (Mp4Tag tag, string member, object value) => typeof (Mp4Tag).GetProperty (member)!.SetValue (tag, value);

	// The saved ilst box in hex, for a failure message.
	static string Ilst (byte[] saved)
	{
		var at = saved.AsSpan ().IndexOf ("ilst"u8);
		return at < 4 ? "no ilst in " + Convert.ToHexString (saved) : Convert.ToHexString (saved.AsSpan (at - 4));
	}
}
