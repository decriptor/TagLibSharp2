// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Matroska;
using TagLibSharp2.Tests.Core;
using static TagLibSharp2.Tests.TestBuilders.Matroska;

namespace TagLibSharp2.Tests.Matroska;

public partial class MatroskaFileTests
{
	static readonly byte[] Cluster = Master (0x1F43B675, new byte[] { 0x55, 0x66 });

	static MatroskaFile Reopen (MatroskaFile file, byte[] original) => Reopen (file, original, out _);

	// Saves the file and reads what the save wrote: the result, and in <paramref name="bytes"/> the bytes it was read from.
	static MatroskaFile Reopen (MatroskaFile file, byte[] original, out byte[] bytes)
	{
		var fs = new MockFileSystem ();
		fs.AddFile ("/f.mkv", original);
		var saved = file.SaveToFile ("/f.mkv", original, fs);
		Assert.IsTrue (saved.IsSuccess, saved.Error);
		bytes = fs.ReadAllBytes ("/f.mkv");
		Assert.AreEqual (1, CountOf (bytes, Cluster), "the cluster is copied once");
		var again = MatroskaFile.Read (bytes);
		Assert.IsTrue (again.IsSuccess, again.Error);
		return again.File!;
	}

	static void AssertCustom (IReadOnlyList<string> actual, params string[] expected) =>
		CollectionAssert.AreEqual (expected, actual.ToArray ());

	[TestMethod]
	public void CustomField_WritesAtTheItemLevel ()
	{
		var original = DocumentWithSegment (
			TagsElement (TagElement (50, SimpleTag ("TITLE", "Album")), TagElement (30, SimpleTag ("TITLE", "Track"))),
			Cluster);
		var file = MatroskaFile.Read (original).File!;

		Assert.IsTrue (file.Tag.SetCustomField ("MY_FIELD", "a", "b"));
		var again = Reopen (file, original, out var saved);

		// In the file the save wrote, the two values are SimpleTags of the target-30 Tag, after its TITLE, and the
		// target-50 Tag is as it was.
		CollectionAssert.AreEqual (
			Kit.Nesting.Concat (TagElement (50, SimpleTag ("TITLE", "Album")), TagElement (30, SimpleTag ("TITLE", "Track"), SimpleTag ("MY_FIELD", "a"), SimpleTag ("MY_FIELD", "b"))),
			TagsBody (saved));
		AssertCustom (again.Tag.GetCustomField ("MY_FIELD"), "a", "b");
		Assert.AreEqual ("Album", again.Tag.Album);
		Assert.AreEqual ("Track", again.Tag.Title);
		Assert.AreEqual (0, again.Tag.GetCustomField ("my_field").Count);
	}

	[TestMethod]
	public void CustomField_BroaderLevelShowsThroughUntilSetAndRemoveClearsBoth ()
	{
		var original = DocumentWithSegment (
			TagsElement (TagElement (50, SimpleTag ("LABEL", "Album label")), TagElement (30, SimpleTag ("TITLE", "Track"))),
			Cluster);
		var file = MatroskaFile.Read (original).File!;

		AssertCustom (file.Tag.GetCustomField ("LABEL"), "Album label");

		file.Tag.SetCustomField ("LABEL", "Track label");
		var again = Reopen (file, original);
		AssertCustom (again.Tag.GetCustomField ("LABEL"), "Track label");

		Assert.IsTrue (again.Tag.RemoveCustomField ("LABEL"));
		Assert.AreEqual (0, again.Tag.GetCustomField ("LABEL").Count);
		var removed = Reopen (again, original);
		Assert.AreEqual (0, removed.Tag.GetCustomField ("LABEL").Count);
	}

	[TestMethod]
	public void CustomField_ChapterTag_IsNotTheFile ()
	{
		var original = DocumentWithSegment (
			TagsElement (
				TagElement (50, SimpleTag ("TITLE", "Movie")),
				ChapterTagElement (30, TagChapterUid (7), SimpleTag ("LABEL", "Chapter label"))),
			Cluster);
		var file = MatroskaFile.Read (original).File!;

		Assert.AreEqual (0, file.Tag.GetCustomField ("LABEL").Count);
		Assert.IsFalse (file.Tag.RemoveCustomField ("LABEL"));

		file.Tag.SetCustomField ("LABEL", "File label");
		var again = Reopen (file, original);
		AssertCustom (again.Tag.GetCustomField ("LABEL"), "File label");
		var bytes = again.Tag.Render ().ToArray ();
		Assert.IsTrue (IndexOf (bytes, "Chapter label"u8) >= 0);
	}

	[TestMethod]
	public void CustomField_FileWithoutTags_GetsATagsElement ()
	{
		var original = DocumentWithSegment (Cluster);
		var file = MatroskaFile.Read (original).File!;

		Assert.IsTrue (file.Tag.SetCustomField ("MY_FIELD", "x"));
		var again = Reopen (file, original, out var saved);

		AssertCustom (again.Tag.GetCustomField ("MY_FIELD"), "x");
		// In the file the save wrote, the Tags element holds one Tag, and the Tag its Targets, which a Tag must have
		// (RFC 9559 section 5.1.8.1.1: minOccurs 1), and then the one SimpleTag.
		var tags = Elements (TagsBody (saved)).Where (element => element.Id == 0x7373).ToList ();
		Assert.AreEqual (1, tags.Count, "Tag elements");
		var children = Elements (tags[0].Data);
		Assert.AreEqual (2, children.Count, "elements of the Tag");
		Assert.AreEqual (0x63C0ul, children[0].Id, "the Targets element's ID");
		CollectionAssert.AreEqual (SimpleTag ("MY_FIELD", "x"), children[1].Whole);
	}

	[TestMethod]
	public void CustomField_TitleOnAlbumOnlyFile_IsTheAlbumTitleAndTheSegmentTitleStays ()
	{
		// A segment title and only album-level (50) tags: the item level is 50, so TITLE is the album title,
		// and Title still reads the segment title (RFC 9559 §5.1.2.12, Info\Title). The readers do not agree on the
		// title of this layout (Info\Title "SegTitle", TITLE "Custom" at target 50, in a file ffmpeg 9.1 wrote):
		// exiftool 13.71 prints "Title: SegTitle" and then, under "Target Type Value: Movie/Album", "Title: Custom";
		// MediaInfo 26.12 prints "Title: SegTitle / Custom"; ffprobe 9.1 prints only TAG:TITLE=Custom. This test
		// pins the reading exiftool gives.
		var info = SegmentInfo ("SegTitle");
		var original = DocumentWithSegment (info, TagsElement (TagElement (50, SimpleTag ("ARTIST", "A"))), Cluster);
		var file = MatroskaFile.Read (original).File!;
		Assert.AreEqual ("SegTitle", file.Tag.Title);

		Assert.IsTrue (file.Tag.SetCustomField ("TITLE", "Custom"));
		var again = Reopen (file, original);

		AssertCustom (again.Tag.GetCustomField ("TITLE"), "Custom");
		Assert.AreEqual ("Custom", again.Tag.Album);
		Assert.AreEqual ("SegTitle", again.Tag.Title);
	}
}
