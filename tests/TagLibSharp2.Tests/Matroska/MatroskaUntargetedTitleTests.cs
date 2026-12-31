// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Matroska;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.Tests.Kit;
using static TagLibSharp2.Tests.TestBuilders.Matroska;

namespace TagLibSharp2.Tests.Matroska;

/// <summary>
/// A Tag with an empty Targets has a TargetTypeValue of 50 by default (RFC 9559 §5.1.8.1.1.1), but the values in it are
/// the file's own: ffprobe, exiftool and MediaInfo show its TITLE as the title, and no album (#221). The shape is that
/// of the Matroska test suite's test1.mkv; ffmpeg 9.1 writes its other values in such a Tag (ARTIST, ALBUM, DATE) but
/// keeps <c>-metadata title=</c> in the segment's Info\Title and writes no TITLE SimpleTag. So an untargeted TITLE is
/// the title alone: the album is an explicit target-50 TITLE or ffmpeg's ALBUM, a new title replaces the untargeted
/// one in place, and the sort nested in it is the title's.
/// </summary>
public partial class MatroskaFileTests
{
	const string Test1Title = "Big Buck Bunny - test 1";

	// The Matroska test suite's test1.mkv: its only title is a TITLE in a Tag with an empty Targets.
	[TestMethod]
	[DataRow ("MatroskaFile.Read")]
	[DataRow ("ReadFromData")]
	[DataRow ("stream")]
	[DataRow ("path")]
	[DataRow ("async path")]
	public async Task Test1Mkv_UntargetedTitle_IsTheTitleOnly_AndANewTitleReplacesIt (string entry)
	{
		var original = File.ReadAllBytes (Corpus.Sample ("matroska/test1.mkv"));
		var read = MatroskaFile.Read (original).File!.Tag;
		Assert.AreEqual (Test1Title, read.Title);
		Assert.IsNull (read.Album);

		var saved = await EditAndSave (original, entry, tag => tag.Title = NewTitle);

		var tag = MatroskaFile.Read (saved).File!.Tag;
		Assert.AreEqual (NewTitle, tag.Title);
		Assert.IsNull (tag.Album);
		CollectionAssert.AreEqual (new[] { NewTitle }, FileLevelTexts (saved, "TITLE"), "the old TITLE replaced, in its Tag");
	}

	static readonly string[] UntargetedTitleOnly = [OldTitle];

	// A built file with the same shape: a clear of the album leaves the title, and a write-back of the album is a no-op.
	[TestMethod]
	[DataRow ("MatroskaFile.Read")]
	[DataRow ("path")]
	public async Task UntargetedTitle_AlbumClear_LeavesTheTitle (string entry)
	{
		var original = AlbumLayout (null, Untargeted (SimpleTag ("TITLE", OldTitle)));

		var saved = await EditAndSave (original, entry, tag => tag.Album = null);

		CollectionAssert.AreEqual (original, saved, "nothing to clear");
		CollectionAssert.AreEqual (UntargetedTitleOnly, FileLevelTexts (saved, "TITLE"));
	}

	// The sort nested in an untargeted TITLE is the title's sort, not the album's: AlbumSort reads none, and a set
	// goes beside the album as ALBUM_SORT without touching the title's.
	[TestMethod]
	public async Task UntargetedTitle_ItsSortIsTheTitleSort_NotTheAlbumSort ()
	{
		var original = AlbumLayout (null, Untargeted (SimpleTagWithSort ("TITLE", OldTitle, "Title key")));
		var tag = MatroskaFile.Read (original).File!.Tag;
		Assert.AreEqual ("Title key", tag.TitleSort);
		Assert.IsNull (tag.AlbumSort);

		var saved = await EditAndSave (original, "path", t => { t.Album = NewAlbum; t.AlbumSort = "Album key"; });

		var back = MatroskaFile.Read (saved).File!.Tag;
		Assert.AreEqual (OldTitle, back.Title);
		Assert.AreEqual ("Title key", back.TitleSort);
		Assert.AreEqual (NewAlbum, back.Album);
		Assert.AreEqual ("Album key", back.AlbumSort);
	}

	// A new title sort replaces the one nested in the untargeted TITLE, in place.
	[TestMethod]
	public async Task UntargetedTitle_ANewTitleSortReplacesItsNestedSort ()
	{
		var original = AlbumLayout (null, Untargeted (SimpleTagWithSort ("TITLE", OldTitle, "Title key")));

		var saved = await EditAndSave (original, "path", t => t.TitleSort = "New key");

		var back = MatroskaFile.Read (saved).File!.Tag;
		Assert.AreEqual (OldTitle, back.Title);
		Assert.AreEqual ("New key", back.TitleSort);
		Assert.IsEmpty (FileLevelTexts (saved, "TITLE_SORT"), "no flat sort beside it");
	}

	public static IEnumerable<object[]> SegmentTitleCases ()
	{
		foreach (var entry in MatroskaEntryPoints) {
			yield return ["New", entry];
			yield return ["A title longer than the Info element has room for", entry];
		}
	}

	// With a segment title too, the untargeted TITLE takes the new title in place: whether Info/Title is rewritten in
	// place (a short title) or left out because it does not fit (a long one), every reader shows only the new title
	// (review 8, N1).
	[TestMethod]
	[DynamicData (nameof (SegmentTitleCases))]
	public async Task SegmentTitleAndUntargetedTitle_ANewTitleLeavesNoOldTitle (string newTitle, string entry)
	{
		var original = AlbumLayout ("Song", Untargeted (SimpleTag ("TITLE", "Song")));

		var saved = await EditAndSave (original, entry, tag => tag.Title = newTitle);

		var tag = MatroskaFile.Read (saved).File!.Tag;
		Assert.AreEqual (newTitle, tag.Title);
		Assert.IsNull (tag.Album);
		CollectionAssert.AreEqual (new[] { newTitle }, FileLevelTexts (saved, "TITLE"), "one TITLE, the new one");
		Assert.AreEqual (-1, IndexOf (saved, "Song"u8), "no byte of the old title");
	}

	static readonly string[] NewTitleAndFrench = [NewTitle, "Chanson"];

	// A title in two languages: the one Title reads (the first default-language TITLE) takes the new title, and the
	// other language stays (review 8, nit 2).
	[TestMethod]
	[DataRow ("MatroskaFile.Read")]
	[DataRow ("ReadFromData")]
	[DataRow ("stream")]
	[DataRow ("path")]
	[DataRow ("async path")]
	public async Task UntargetedTitleInTwoLanguages_ANewTitleReplacesTheOneRead (string entry)
	{
		var original = AlbumLayout (null, Untargeted (SimpleInLanguage ("TITLE", OldTitle, "eng"), SimpleInLanguage ("TITLE", "Chanson", "fre")));
		Assert.AreEqual (OldTitle, MatroskaFile.Read (original).File!.Tag.Title);

		var saved = await EditAndSave (original, entry, tag => tag.Title = NewTitle);

		Assert.AreEqual (NewTitle, MatroskaFile.Read (saved).File!.Tag.Title);
		CollectionAssert.AreEqual (NewTitleAndFrench, FileLevelTexts (saved, "TITLE"));
	}

	static readonly string[] NewTitleOnly = [NewTitle];

	// Two untargeted Tags that each hold the title in the same language (review 8's h-two-untargeted): the second is a
	// copy of the title read, so it goes, and the file holds one TITLE.
	[TestMethod]
	public async Task TwoUntargetedTitles_ANewTitleLeavesOne ()
	{
		var original = AlbumLayout (null, Untargeted (SimpleTag ("TITLE", OldTitle)), Untargeted (SimpleTag ("TITLE", OldTitle)));

		var saved = await EditAndSave (original, "path", tag => tag.Title = NewTitle);

		CollectionAssert.AreEqual (NewTitleOnly, FileLevelTexts (saved, "TITLE"));
	}

	// Languages named by BCP 47 alone (TagLanguageBCP47, with TagLanguage left at "und"): the same rule.
	[TestMethod]
	public async Task UntargetedTitleInTwoBcp47Languages_ANewTitleReplacesTheOneRead ()
	{
		var original = AlbumLayout (null, Untargeted (SimpleInBcp47 ("TITLE", OldTitle, "en"), SimpleInBcp47 ("TITLE", "Chanson", "fr")));

		var saved = await EditAndSave (original, "path", tag => tag.Title = NewTitle);

		CollectionAssert.AreEqual (NewTitleAndFrench, FileLevelTexts (saved, "TITLE"));
	}

	static byte[] SimpleInBcp47 (string name, string text, string language) =>
		Master (0x67C8, Nesting.Concat (Element (0x45A3, System.Text.Encoding.UTF8.GetBytes (name)), Element (MatroskaIds.TagLanguageBcp47, System.Text.Encoding.ASCII.GetBytes (language)),
			Element (0x4487, System.Text.Encoding.UTF8.GetBytes (text))));

	static readonly string[] UntargetedAlbumAndTrackTitles = [NewTitle, OldAlbum, NewTitle];

	// An untargeted TITLE before an explicit album TITLE (review 8's b2): ffprobe and MediaInfo show the last TITLE, the
	// album's, so a new title also goes at 30, in a new Tag after the album's, as on main; the untargeted one takes it
	// too, for exiftool, which shows the first.
	[TestMethod]
	public async Task UntargetedTitleBeforeAnAlbumTitle_ANewTitleIsAlsoTheLastTitle ()
	{
		var original = AlbumLayout (null, Untargeted (SimpleTag ("TITLE", OldTitle)), TagElement (50, SimpleTag ("TITLE", OldAlbum)));

		var saved = await EditAndSave (original, "path", tag => tag.Title = NewTitle);

		CollectionAssert.AreEqual (UntargetedAlbumAndTrackTitles, FileLevelTexts (saved, "TITLE"));
		var back = MatroskaFile.Read (saved).File!.Tag;
		Assert.AreEqual (NewTitle, back.Title);
		Assert.AreEqual (OldAlbum, back.Album);
	}

	// The same, with the untargeted TITLE in two languages (review 9's u): a second title edit, from the same object or
	// from a read of the first save, keeps the other language in the copy at 30 as the first edit does, so two edits
	// write the file one edit to the last title writes.
	[TestMethod]
	[DataRow ("MatroskaFile.Read")]
	[DataRow ("ReadFromData")]
	[DataRow ("stream")]
	[DataRow ("path")]
	[DataRow ("async path")]
	public async Task UntargetedTitleInTwoLanguagesBeforeAnAlbumTitle_ASecondEditKeepsTheOtherLanguage (string entry)
	{
		var original = AlbumLayout (null,
			Untargeted (SimpleInLanguage ("TITLE", OldTitle, "eng"), SimpleInLanguage ("TITLE", "Chanson", "fre")),
			TagElement (50, SimpleTag ("TITLE", OldAlbum)));
		var once = await EditAndSave (original, entry, tag => tag.Title = "Newer");

		var twice = await EditAndSave (original, entry, tag => {
			tag.Title = NewTitle;
			tag.Title = "Newer";
		});
		var again = await EditAndSave (await EditAndSave (original, entry, tag => tag.Title = NewTitle), entry, tag => tag.Title = "Newer");

		CollectionAssert.AreEqual (new[] { "Newer", "Chanson", OldAlbum, "Newer", "Chanson" }, FileLevelTexts (once, "TITLE"));
		CollectionAssert.AreEqual (once, twice, "two edits on one object");
		// The first save moves what follows the Tags it grows, so the Tags element is compared.
		CollectionAssert.AreEqual (TagsOf (once), TagsOf (again), "an edit of the first save");
		Assert.AreEqual ("Newer", MatroskaFile.Read (twice).File!.Tag.Title);
	}

	static byte[] TagsOf (byte[] file) => MatroskaFile.Read (file).File!.Tag.Render ().ToArray ();

	public static IEnumerable<object[]> AlbumEditKeepsTitleSortCases ()
	{
		foreach (var entry in MatroskaEntryPoints) {
			yield return ["set", entry];
			yield return ["clear", entry];
		}
	}

	// An explicit album TITLE beside an untargeted TITLE with a nested sort: an album edit keeps the title at 30 with
	// that sort, so the title and its sort read as before (review 8, nit 3).
	[TestMethod]
	[DynamicData (nameof (AlbumEditKeepsTitleSortCases))]
	public async Task AlbumEdit_KeepsTheTitleAndItsSort (string edit, string entry)
	{
		var original = AlbumLayout (null, TagElement (50, SimpleTag ("TITLE", OldAlbum)), Untargeted (SimpleTagWithSort ("TITLE", "The Song", "Song, The")));
		var read = MatroskaFile.Read (original).File!.Tag;
		Assert.AreEqual ("The Song", read.Title);
		Assert.AreEqual ("Song, The", read.TitleSort);

		var saved = await EditAndSave (original, entry, tag => tag.Album = edit == "set" ? NewAlbum : null);

		var back = MatroskaFile.Read (saved).File!.Tag;
		Assert.AreEqual ("The Song", back.Title);
		Assert.AreEqual ("Song, The", back.TitleSort);
		Assert.AreEqual (edit == "set" ? NewAlbum : null, back.Album);
	}

	static readonly string[] MatroskaSaves = ["sync-path", "async-path", "span-sync", "span-async", "sync-in-place", "async-in-place"];

	// Each #221 shape and edit, saved by each of the six saves from a path read: the six files are the same, and read
	// back with the title and album the edit gives.
	static readonly Dictionary<string, (Func<byte[]> Build, Action<MatroskaTag> Edit, string Title, string? Album, string? TitleSort)> SixSaveShapes = new () {
		["untargeted TITLE, new title"] = (() => AlbumLayout (null, Untargeted (SimpleTag ("TITLE", OldTitle))), t => t.Title = NewTitle, NewTitle, null, null),
		["segment title and untargeted TITLE, new title"] = (() => AlbumLayout (OldTitle, Untargeted (SimpleTag ("TITLE", OldTitle))), t => t.Title = NewTitle, NewTitle, null, null),
		["two languages, new title"] = (() => AlbumLayout (null, Untargeted (SimpleInLanguage ("TITLE", OldTitle, "eng"), SimpleInLanguage ("TITLE", "Chanson", "fre"))), t => t.Title = NewTitle, NewTitle, null, null),
		["album TITLE and sorted untargeted TITLE, new album"] = (() => AlbumLayout (null, TagElement (50, SimpleTag ("TITLE", OldAlbum)), Untargeted (SimpleTagWithSort ("TITLE", OldTitle, "Sort key"))), t => t.Album = NewAlbum, OldTitle, NewAlbum, "Sort key"),
		["album TITLE and sorted untargeted TITLE, new title"] = (() => AlbumLayout (null, TagElement (50, SimpleTag ("TITLE", OldAlbum)), Untargeted (SimpleTagWithSort ("TITLE", OldTitle, "Sort key"))), t => t.Title = NewTitle, NewTitle, OldAlbum, "Sort key"),
		["two languages before an album TITLE, two title edits"] = (() => AlbumLayout (null, Untargeted (SimpleInLanguage ("TITLE", OldTitle, "eng"), SimpleInLanguage ("TITLE", "Chanson", "fre")), TagElement (50, SimpleTag ("TITLE", OldAlbum))), t => {
			t.Title = NewTitle;
			t.Title = "Newer";
		}, "Newer", OldAlbum, null),
		["sorted untargeted TITLE, new title sort"] = (() => AlbumLayout (null, Untargeted (SimpleTagWithSort ("TITLE", OldTitle, "Sort key"))), t => t.TitleSort = "New key", OldTitle, null, "New key"),
	};

	public static IEnumerable<object[]> SixSaveCases () => SixSaveShapes.Keys.Select (shape => new object[] { shape });

	[TestMethod]
	[DynamicData (nameof (SixSaveCases))]
	public async Task UntargetedTitleEdits_EverySaveWritesTheSameFile (string shape)
	{
		var (build, edit, title, album, titleSort) = SixSaveShapes[shape];
		var original = build ();
		var written = new List<byte[]> ();
		foreach (var save in MatroskaSaves) {
			var fs = new MockFileSystem ();
			fs.AddFile ("/in.mka", original);
			var file = (MatroskaFile)MediaFile.Read ("/in.mka", fs).File!;
			edit (file.Tag);
			var result = save switch {
				"sync-path" => file.SaveToFile ("/out.mka", fs),
				"async-path" => await file.SaveToFileAsync ("/out.mka", fs),
				"span-sync" => file.SaveToFile ("/out.mka", original, fs),
				"span-async" => await file.SaveToFileAsync ("/out.mka", original, fs),
				"sync-in-place" => file.SaveToFile (fs),
				_ => await file.SaveToFileAsync (fs),
			};
			Assert.IsTrue (result.IsSuccess, $"{shape} {save}: {result.Error}");
			written.Add (fs.ReadAllBytes (save.EndsWith ("in-place", StringComparison.Ordinal) ? "/in.mka" : "/out.mka"));
		}

		for (var i = 1; i < written.Count; i++)
			CollectionAssert.AreEqual (written[0], written[i], $"{shape}: {MatroskaSaves[i]} against {MatroskaSaves[0]}");
		var back = MatroskaFile.Read (written[0]).File!.Tag;
		Assert.AreEqual (title, back.Title, shape);
		Assert.AreEqual (album, back.Album, shape);
		Assert.AreEqual (titleSort, back.TitleSort, shape);
	}

	// The copy at 30 of an untargeted TITLE in many languages (a file sets how many): a second title edit takes the
	// untargeted TITLEs again in time linear in them.
	[TestMethod]
	[Timeout (60_000)]
	public void TitleEdit_ACopyInManyLanguages_IsLinearInThem ()
	{
		static long Steps (int count)
		{
			var titles = new byte[count][];
			for (var i = 0; i < count; i++)
				titles[i] = SimpleInLanguage ("TITLE", i == 0 ? OldTitle : $"t{i}", $"l{i}");
			var bytes = Document (Nesting.EbmlElement (0x18538067, Nesting.Concat (
				Nesting.EbmlElement (0x1254C367, Nesting.Concat (Nesting.EbmlElement (0x7373, Nesting.Concat (Master (0x63C0, Array.Empty<byte> ()), Nesting.Concat (titles))), TagElement (50, SimpleTag ("TITLE", OldAlbum)))),
				Master (0x1F43B675, new byte[] { 1 }))));
			var tag = MatroskaFile.Read (bytes).File!.Tag;
			tag.Title = "First";
			MatroskaTag.LevelSteps = 0;
			tag.Title = NewTitle;
			Assert.AreEqual (NewTitle, tag.Title);
			return MatroskaTag.LevelSteps;
		}

		// The copy was replaced one TITLE at a time, each a search and a removal through the Tag: 40,000 TITLEs took
		// longer than the timeout.
		var one = Steps (10_000);
		var four = Steps (40_000);
		Assert.IsTrue (one >= 10_000, $"{one} steps for 10,000 TITLEs: the counter is not counting");
		Assert.IsTrue (four <= 5 * one, $"{one} steps for 10,000 TITLEs, {four} for 40,000: not linear");
	}

	static byte[] SimpleInLanguage (string name, string text, string language) =>
		Master (0x67C8, Nesting.Concat (Element (0x45A3, System.Text.Encoding.UTF8.GetBytes (name)), Element (0x447A, System.Text.Encoding.ASCII.GetBytes (language)),
			Element (0x4487, System.Text.Encoding.UTF8.GetBytes (text))));
}
