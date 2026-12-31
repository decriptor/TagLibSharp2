// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Ape;
using TagLibSharp2.Core;

namespace TagLibSharp2.Tests.Ape;

/// <summary>
/// The bytes of rendered items and tags, written out here from the APEv2 layout
/// (https://wiki.hydrogenaud.io/index.php?title=APE_Tag_Item, APE_Tags_Header and Ape_Tags_Flags). An item is its
/// value size (32 bits, little-endian), its flags, the key, a zero byte and the value. In the flags, bit 0 is "Tag or
/// Item is Read Only" and bits 2..1 are the type: 0 "text information coded in UTF-8", 1 "binary information", 2 "a
/// locator of external stored information". A header or footer is "APETAGEX", the version (2000), the tag size (the
/// items and the footer, not the header), the item count, the flags (bit 31 "Tag contains a header", bit 29 "This is
/// the header, not the footer") and 8 zero bytes.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Ape")]
public class ApeTagBytesTests
{
	/// <summary>
	/// A text value is UTF-8. ExifTool 13.71 and ffprobe 9.1 read an item of these bytes at the end of a Monkey's
	/// Audio file as the title 日本語タイトル.
	/// </summary>
	[TestMethod]
	public void TextValue_IsWrittenAndReadAsUtf8 ()
	{
		byte[] item = [
			21, 0, 0, 0,
			0, 0, 0, 0,
			(byte)'T', (byte)'i', (byte)'t', (byte)'l', (byte)'e', 0,
			0xE6, 0x97, 0xA5, 0xE6, 0x9C, 0xAC, 0xE8, 0xAA, 0x9E, 0xE3, 0x82, 0xBF, 0xE3, 0x82, 0xA4, 0xE3, 0x83, 0x88, 0xE3, 0x83, 0xAB];

		var rendered = new ApeTag { Title = "日本語タイトル" }.Render ().ToArray ();

		CollectionAssert.AreEqual (item, rendered[..^32], "the item written");
		var parsed = ApeTagItem.Parse (item);
		Assert.IsTrue (parsed.IsSuccess, parsed.Error);
		Assert.AreEqual ("日本語タイトル", parsed.Item!.ValueAsString);
	}

	/// <summary>
	/// Three scripts in one tag, each value in its UTF-8 bytes (The Unicode Standard, section 3.9, table 3-6): the
	/// Japanese title above in three bytes a character; the Cyrillic Артист (U+0410 D0 90, U+0440 D1 80, U+0442 D1 82,
	/// U+0438 D0 B8, U+0441 D1 81, U+0442 D1 82) and the Arabic مقطوعة موسيقية (U+0645 D9 85, U+0642 D9 82, U+0637 D8
	/// B7, U+0648 D9 88, U+0639 D8 B9, U+0629 D8 A9, a space, U+0645 D9 85, U+0648 D9 88, U+0633 D8 B3, U+064A D9 8A,
	/// U+0642 D9 82, U+064A D9 8A, U+0629 D8 A9) in two.
	/// </summary>
	[TestMethod]
	public void TextValues_OfThreeScripts_AreWrittenAndReadAsUtf8 ()
	{
		byte[] title = [0xE6, 0x97, 0xA5, 0xE6, 0x9C, 0xAC, 0xE8, 0xAA, 0x9E, 0xE3, 0x82, 0xBF, 0xE3, 0x82, 0xA4, 0xE3, 0x83, 0x88, 0xE3, 0x83, 0xAB];
		byte[] artist = [0xD0, 0x90, 0xD1, 0x80, 0xD1, 0x82, 0xD0, 0xB8, 0xD1, 0x81, 0xD1, 0x82];
		byte[] album = [
			0xD9, 0x85, 0xD9, 0x82, 0xD8, 0xB7, 0xD9, 0x88, 0xD8, 0xB9, 0xD8, 0xA9, 0x20,
			0xD9, 0x85, 0xD9, 0x88, 0xD8, 0xB3, 0xD9, 0x8A, 0xD9, 0x82, 0xD9, 0x8A, 0xD8, 0xA9];
		var stored = TestBuilders.Ape.CreateItemTag (false, [("Title", 0, title), ("Artist", 0, artist), ("Album", 0, album)]);

		var rendered = new ApeTag { Title = "日本語タイトル", Artist = "Артист", Album = "مقطوعة موسيقية" }.Render ().ToArray ();

		CollectionAssert.AreEqual (stored, rendered, "the tag written");
		CollectionAssert.AreEqual (
			TestBuilders.Ape.CreateItemTag (true, [("Title", 0, title), ("Artist", 0, artist), ("Album", 0, album)]),
			new ApeTag { Title = "日本語タイトル", Artist = "Артист", Album = "مقطوعة موسيقية" }.RenderWithOptions (includeHeader: true).ToArray (),
			"the tag written with a header");
		var read = ApeTag.Parse (stored);
		Assert.IsTrue (read.IsSuccess, read.Error);
		Assert.AreEqual ("日本語タイトル", read.Tag!.Title);
		Assert.AreEqual ("Артист", read.Tag.Artist);
		Assert.AreEqual ("مقطوعة موسيقية", read.Tag.Album);
	}

	/// <summary>The flags of an item of each type, read-only and not.</summary>
	[TestMethod]
	[DataRow ("text", false, (byte)0)]
	[DataRow ("text", true, (byte)1)]
	[DataRow ("binary", false, (byte)2)]
	[DataRow ("binary", true, (byte)3)]
	[DataRow ("locator", false, (byte)4)]
	[DataRow ("locator", true, (byte)5)]
	public void Item_FlagsHoldItsTypeAndTheReadOnlyBit (string type, bool readOnly, byte flags)
	{
		var item = type switch {
			"text" => ApeTagItem.CreateText ("Title", "Test", readOnly),
			"binary" => ApeTagItem.CreateBinary ("Cover", "cover.jpg", [0xFF, 0xD8], readOnly),
			_ => ApeTagItem.CreateExternalLocator ("Link", "http://example.com", readOnly),
		};

		var itemType = type switch { "text" => ApeItemType.Text, "binary" => ApeItemType.Binary, _ => ApeItemType.ExternalLocator };

		CollectionAssert.AreEqual ((byte[])[flags, 0, 0, 0], item.Render ()[4..8]);
		Assert.AreEqual (readOnly, item.IsReadOnly, "the item created");
		Assert.AreEqual (itemType, item.ItemType, "the item created");

		var read = ApeTagItem.Parse (TestBuilders.Ape.CreateItem ("Title", flags, "Test"u8.ToArray ())).Item!;
		Assert.AreEqual (readOnly, read.IsReadOnly);
		Assert.AreEqual (itemType, read.ItemType);
	}

	/// <summary>
	/// A header of a 200-byte tag of 10 items: the size and the count in their fields, and flags 0xA0000000 (bits 31
	/// and 29), with bit 0 when it is read-only.
	/// </summary>
	[TestMethod]
	[DataRow (false, (byte)0)]
	[DataRow (true, (byte)1)]
	public void Header_RendersItsSizeCountAndFlags (bool readOnly, byte lowFlags)
	{
		byte[] expected = [
			(byte)'A', (byte)'P', (byte)'E', (byte)'T', (byte)'A', (byte)'G', (byte)'E', (byte)'X',
			0xD0, 0x07, 0, 0,
			200, 0, 0, 0,
			10, 0, 0, 0,
			lowFlags, 0x00, 0x00, 0xA0,
			0, 0, 0, 0, 0, 0, 0, 0];

		var header = ApeTagHeader.Create (200, 10, isReadOnly: readOnly);

		CollectionAssert.AreEqual (expected, header.Render ());
		Assert.AreEqual (readOnly, header.IsReadOnly);
		Assert.IsTrue (header.IsHeader);
		Assert.IsTrue (header.HasHeader);

		var read = ApeTagHeader.Parse (expected);
		Assert.IsTrue (read.IsSuccess, read.Error);
		Assert.AreEqual (readOnly, read.Header!.IsReadOnly);
		Assert.IsTrue (read.Header.IsHeader);
		Assert.AreEqual (200u, read.Header.TagSize);
		Assert.AreEqual (10u, read.Header.ItemCount);
	}

	/// <summary>
	/// A tag with no item is a footer alone: the tag size is the 32 bytes of the footer, there is no header (bit 31
	/// clear) and the block is the footer (bit 29 clear). Those 32 bytes read as a tag with no item.
	/// </summary>
	[TestMethod]
	public void EmptyTag_RendersAsAFooterAlone ()
	{
		byte[] footer = [
			(byte)'A', (byte)'P', (byte)'E', (byte)'T', (byte)'A', (byte)'G', (byte)'E', (byte)'X',
			0xD0, 0x07, 0, 0,
			32, 0, 0, 0,
			0, 0, 0, 0,
			0, 0, 0, 0,
			0, 0, 0, 0, 0, 0, 0, 0];

		CollectionAssert.AreEqual (footer, new ApeTag ().Render ().ToArray ());

		var read = ApeTag.Parse (footer);
		Assert.IsTrue (read.IsSuccess, read.Error);
		Assert.AreEqual (0, read.Tag!.ItemCount);
	}

	/// <summary>
	/// A picture is a binary item under "Cover Art (...)" whose value is a file name, a zero byte and the image.
	/// ExifTool 13.71 reads the first item below as CoverArtFrontDesc "front.jpg" with 4 bytes of binary data, and
	/// ffprobe 9.1 as an attached picture stream tagged "Cover Art (Front)=front.jpg"; both read the back cover the
	/// same way, under "Cover Art (Back)". The image starts FF D8, a JPEG's start of image, so it is an image/jpeg.
	/// </summary>
	[TestMethod]
	public void Pictures_AreWrittenAsBinaryItemsOfFileNameAndImage ()
	{
		var image = new BinaryData ([0xFF, 0xD8, 0xFF, 0xD9]);
		var tag = new ApeTag {
			Pictures = [
				new ApePicture ("front.jpg", PictureType.FrontCover, image),
				new ApePicture ("back.jpg", PictureType.BackCover, image)]
		};
		byte[] front = [
			14, 0, 0, 0,
			2, 0, 0, 0,
			.. "Cover Art (Front)"u8, 0,
			.. "front.jpg"u8, 0,
			0xFF, 0xD8, 0xFF, 0xD9];

		var rendered = tag.Render ().ToArray ();

		CollectionAssert.AreEqual (front, rendered[..front.Length], "the first item");
		CollectionAssert.AreEqual (
			(string[])["Cover Art (Front)=<binary>", "Cover Art (Back)=<binary>"],
			ApeTagItemOrderTests.Keys (rendered));

		// A binary item set by its key is the same bytes.
		var byKey = new ApeTag ();
		byKey.SetBinaryItem ("Cover Art (Front)", "front.jpg", image.ToArray ());
		CollectionAssert.AreEqual (front, byKey.Render ().ToArray ()[..^32], "the item SetBinaryItem writes");

		var stored = ApeTag.Parse (TestBuilders.Ape.CreateItemTag (true, [("Cover Art (Front)", 2, [.. "front.jpg"u8, 0, 0xFF, 0xD8, 0xFF, 0xD9])])).Tag!;
		var read = stored.Pictures;
		Assert.HasCount (1, read);
		Assert.AreEqual (PictureType.FrontCover, read[0].PictureType);
		Assert.AreEqual ("front.jpg", ((ApePicture)read[0]).Filename);
		Assert.AreEqual ("image/jpeg", read[0].MimeType);
		CollectionAssert.AreEqual (image.ToArray (), read[0].PictureData.ToArray ());
		var item = stored.GetBinaryItem ("Cover Art (Front)");
		Assert.IsNotNull (item);
		Assert.AreEqual ("front.jpg", item.Filename);
		CollectionAssert.AreEqual (image.ToArray (), item.Data);
	}

	// Four covers, each with its own image. The media image is every byte value from 0 to 255, so it starts with the
	// zero byte that also ends a file name and holds more of them.
	static readonly byte[] FrontImage = [0xFF, 0xD8, 1, 0xFF, 0xD9];
	static readonly byte[] BackImage = [0x89, 0x50, 0x4E, 0x47, 2];
	static readonly byte[] MediaImage = [.. Enumerable.Range (0, 256).Select (value => (byte)value)];
	static readonly byte[] ArtistImage = [0xFF, 0xD8, 4, 0, 0, 0xFF, 0xD9];

	static readonly (string Key, uint Flags, byte[] Value)[] FourCovers = [
		("Cover Art (Front)", 2, [.. "front.jpg"u8, 0, .. FrontImage]),
		("Cover Art (Back)", 2, [.. "back.png"u8, 0, .. BackImage]),
		("Cover Art (Media)", 2, [.. "media.jpg"u8, 0, .. MediaImage]),
		("Cover Art (Artist)", 2, [.. "artist.jpg"u8, 0, .. ArtistImage])];

	/// <summary>
	/// A tag that holds several covers reads all of them, each with its role, file name and image. The items are in
	/// the order front, back, media, artist, with a text item after the first: the pictures come back in that order,
	/// the two roles past front and back in the order they are stored (which is not their alphabetical order).
	/// </summary>
	[TestMethod]
	public void SeveralPictures_AreAllRead ()
	{
		var stored = TestBuilders.Ape.CreateItemTag (true, [FourCovers[0], ("Title", 0, "T"u8.ToArray ()), FourCovers[1], FourCovers[2], FourCovers[3]]);

		var pictures = ApeTag.Parse (stored).Tag!.Pictures;

		Assert.HasCount (4, pictures);
		CollectionAssert.AreEqual (
			(PictureType[])[PictureType.FrontCover, PictureType.BackCover, PictureType.Media, PictureType.Artist],
			pictures.Select (picture => picture.PictureType).ToArray ());
		CollectionAssert.AreEqual (
			(string[])["front.jpg", "back.png", "media.jpg", "artist.jpg"],
			pictures.Select (picture => ((ApePicture)picture).Filename).ToArray ());
		CollectionAssert.AreEqual (FrontImage, pictures[0].PictureData.ToArray (), "front");
		CollectionAssert.AreEqual (BackImage, pictures[1].PictureData.ToArray (), "back");
		CollectionAssert.AreEqual (MediaImage, pictures[2].PictureData.ToArray (), "media");
		CollectionAssert.AreEqual (ArtistImage, pictures[3].PictureData.ToArray (), "artist");
	}

	/// <summary>
	/// Four covers set on an empty tag are written as the four binary items, in the order given, and read back from
	/// the object in that order.
	/// </summary>
	[TestMethod]
	public void SeveralPictures_AreAllWritten ()
	{
		var tag = new ApeTag {
			Pictures = [
				new ApePicture ("front.jpg", PictureType.FrontCover, new BinaryData (FrontImage)),
				new ApePicture ("back.png", PictureType.BackCover, new BinaryData (BackImage)),
				new ApePicture ("media.jpg", PictureType.Media, new BinaryData (MediaImage)),
				new ApePicture ("artist.jpg", PictureType.Artist, new BinaryData (ArtistImage))]
		};

		CollectionAssert.AreEqual (TestBuilders.Ape.CreateItemTag (false, FourCovers), tag.Render ().ToArray ());
		CollectionAssert.AreEqual (
			(PictureType[])[PictureType.FrontCover, PictureType.BackCover, PictureType.Media, PictureType.Artist],
			tag.Pictures.Select (picture => picture.PictureType).ToArray ());
		CollectionAssert.AreEqual (MediaImage, tag.Pictures[2].PictureData.ToArray (), "media");
	}
}
