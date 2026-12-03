// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Ape;
using TagLibSharp2.Asf;
using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Mp4;
using TagLibSharp2.Tests.Kit;
using TagLibSharp2.Xiph;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// An empty string clears a text field, as null does, on every format, tagged or tagless (#211). A tag that holds a
/// picture is not empty (#211).
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public class EmptyTextAndPicturesTests
{
	static readonly string[] Fields = ["Title", "Album", "Comment", "Genre"];

	static readonly string[] FileKinds = ["tagless.flac", "tagless.m4a", "tagged.flac", "tagged.ogg", "tagged.opus", "tagged.oga", "tagged.m4a"];

	public static IEnumerable<object[]> Files =>
		FileKinds.SelectMany (file => Fields.Select (name => new object[] { file, name }));

	[TestMethod]
	[DynamicData (nameof (Files))]
	public void EmptyText_ClearsTheField (string file, string field)
	{
		var (bytes, extension) = Build (file);
		var read = (IMediaFile)MediaFile.ReadFromData (bytes, "file" + extension).File!;
		var property = typeof (Tag).GetProperty (field)!;
		property.SetValue (read.Tag, "Before");

		property.SetValue (read.Tag, "");
		var saved = SkipPicturesFixtures.Render (read, bytes)!;

		var reread = MediaFile.ReadFromData (saved, "saved" + extension);
		Assert.IsNull (property.GetValue (reread.Tag), $"{file} {field}");
	}

	static (byte[] Bytes, string Extension) Build (string file) => file switch {
		"tagged.m4a" => (TestBuilders.Mp4.CreateWithMetadata (title: "Title", artist: "Artist", album: "Album"), ".m4a"),
		_ when file.StartsWith ("tagless.", StringComparison.Ordinal) => (TaglessFixtures.All[file["tagless.".Length..]].Build (), TaglessFixtures.All[file["tagless.".Length..]].Extension),
		_ => (SpanSaveKit.Fixtures["." + file["tagged.".Length..]].Build (), "." + file["tagged.".Length..])
	};

	static readonly BinaryData Jpeg = new ([0xFF, 0xD8, 0xFF, 0xD9]);

	public static IEnumerable<object[]> TagsWithAPicture => [
		["Vorbis", (Func<Tag>)(() => new VorbisComment ("v") { Pictures = [new FlacPicture ("image/jpeg", PictureType.FrontCover, "", Jpeg, 0, 0, 0, 0)] })],
		["MP4", (Func<Tag>)(() => new Mp4Tag { Pictures = [new Mp4Picture ("image/jpeg", PictureType.FrontCover, "", Jpeg)] })],
		["APE", (Func<Tag>)(() => new ApeTag { Pictures = [new ApePicture ("image/jpeg", PictureType.FrontCover, "cover.jpg", Jpeg)] })],
		["ASF", (Func<Tag>)(() => new AsfTag { Pictures = [new Mp4Picture ("image/jpeg", PictureType.FrontCover, "", Jpeg)] })],
		["ID3v2", (Func<Tag>)(() => new Id3v2Tag { Pictures = [new Mp4Picture ("image/jpeg", PictureType.FrontCover, "", Jpeg)] })],
		["FLAC file", (Func<Tag>)(() => FlacFile.Read (TestBuilders.Flac.CreateWithPicture ()).File!.Tag!)],
	];

	[TestMethod]
	[DynamicData (nameof (TagsWithAPicture))]
	public void TagHoldingOnlyAPicture_IsNotEmpty (string name, Func<Tag> make)
	{
		var tag = make ();

		Assert.HasCount (1, tag.Pictures, name);
		Assert.IsFalse (tag.IsEmpty, name);
	}

	// Every writable text property of Tag, on every format's tag: set, then "", reads back null (#211).
	static readonly string[] TextProperties = typeof (Tag).GetProperties ()
		.Where (p => p.PropertyType == typeof (string) && p.CanWrite && p.GetIndexParameters ().Length == 0)
		.Select (p => p.Name).ToArray ();

	public static IEnumerable<object[]> FormatsAndTextProperties =>
		from fixture in TaglessFixtures.All.Keys
		from property in TextProperties
		select new object[] { fixture, property };

	// On a file with no tag, a value set and then set to "" leaves nothing: the save is the save with no edit, and the
	// field reads null (#211).
	[TestMethod]
	[DynamicData (nameof (FormatsAndTextProperties))]
	public void EmptyText_ClearsEveryTextField_OnEveryFormat (string fixture, string property)
	{
		var tagless = TaglessFixtures.All[fixture];
		var original = tagless.Build ();
		var untouched = SkipPicturesFixtures.Render ((IMediaFile)tagless.ReadOwn (original)!, original)!;
		var file = (IMediaFile)tagless.ReadOwn (original)!;
		var info = typeof (Tag).GetProperty (property)!;

		info.SetValue (file.Tag, "Before");
		info.SetValue (file.Tag, "");

		Assert.IsNull (info.GetValue (file.Tag), $"{fixture} {property}");
		CollectionAssert.AreEqual (untouched, SkipPicturesFixtures.Render (file, original), $"{fixture} {property}");
	}

	// Matroska: "" and null clear a field held in ffmpeg's untargeted tag, not only one at the track level (#211).
	[TestMethod]
	[DataRow ("Title", "TITLE")]
	[DataRow ("Artist", "ARTIST")]
	[DataRow ("Comment", "COMMENT")]
	[DataRow ("Genre", "GENRE")]
	[DataRow ("Composer", "COMPOSER")]
	[DataRow ("Copyright", "COPYRIGHT")]
	[DataRow ("Conductor", "CONDUCTOR")]
	[DataRow ("Publisher", "PUBLISHER")]
	[DataRow ("Album", "ALBUM")]
	[DataRow ("AlbumArtist", "ALBUM_ARTIST")]
	public void EmptyText_ClearsAFieldInTheUntargetedTag (string property, string name)
	{
		foreach (var empty in new[] { "", null }) {
			var file = TagLibSharp2.Matroska.MatroskaFile.Read (Nesting.Concat (
				Nesting.EbmlElement (0x1A45DFA3, Nesting.EbmlElement (TagLibSharp2.Matroska.MatroskaIds.DocType, "matroska"u8)),
				Nesting.EbmlElement (TagLibSharp2.Matroska.MatroskaIds.Segment, Nesting.EbmlElement (TagLibSharp2.Matroska.MatroskaIds.Tags,
					Nesting.EbmlElement (0x7373, Nesting.Concat (Nesting.EbmlElement (0x63C0, []),
						Nesting.EbmlElement (0x67C8, Nesting.Concat (Nesting.EbmlElement (0x45A3, System.Text.Encoding.ASCII.GetBytes (name)), Nesting.EbmlElement (0x4487, "A"u8))))))))).File!;
			var info = typeof (Tag).GetProperty (property)!;
			Assert.AreEqual ("A", info.GetValue (file.Tag), "read");

			info.SetValue (file.Tag, empty);

			Assert.IsNull (info.GetValue (file.Tag), $"{property} = {(empty is null ? "null" : "\"\"")}");
		}
	}
}
