// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Matroska;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.Tests.Kit;
using static TagLibSharp2.Tests.TestBuilders.Matroska;

namespace TagLibSharp2.Tests.Matroska;

public partial class MatroskaFileTests
{
	const ulong Second = 1_000_000_000;

	// EditionUID, EditionFlagHidden, EditionFlagDefault, EditionFlagOrdered, ChapterFlagEnabled, ChapLanguageBCP47.
	static readonly ulong[] WebMUnsupported = [0x45BC, 0x45BD, 0x45DB, 0x45DD, 0x4598, 0x437D];

	[TestMethod]
	public void ReadChapters_EditionAndAtoms_MapEveryField ()
	{
		var chapters = ChaptersElement (EditionEntry (
			UnsignedElement (0x45BC, 77),
			UnsignedElement (0x45DB, 1),
			UnsignedElement (0x45DD, 1),
			UnsignedElement (0x45BD, 1),
			ChapterAtom (11, 0, 5 * Second,
				Element (0x5654, "cue-1"u8),
				UnsignedElement (0x98, 1),
				UnsignedElement (0x4598, 0),
				ChapterDisplay ("Intro", "fre", "fr"),
				Master (0x80, Nesting.Concat (Element (0x85, "Einleitung"u8), Element (0x437D, "de-DE"u8)))),
			ChapterAtom (12, 5 * Second, null, ChapterDisplay ("Main"))));
		var file = MatroskaFile.Read (DocumentWithSegment (chapters)).File!;

		Assert.AreEqual (1, file.Chapters.Editions.Count);
		var edition = file.Chapters.Editions[0];
		Assert.AreEqual (77UL, edition.Uid);
		Assert.IsTrue (edition.IsDefault);
		Assert.IsTrue (edition.IsOrdered);
		Assert.IsTrue (edition.IsHidden);
		Assert.AreSame (edition, file.Chapters.DefaultEdition);
		Assert.AreEqual (2, edition.Chapters.Count);

		var intro = edition.Chapters[0];
		Assert.AreEqual (11UL, intro.Uid);
		Assert.AreEqual ("cue-1", intro.StringUid);
		Assert.AreEqual (0UL, intro.StartNanoseconds);
		Assert.AreEqual (5 * Second, intro.EndNanoseconds);
		Assert.AreEqual (TimeSpan.FromSeconds (5), intro.End);
		Assert.IsTrue (intro.IsHidden);
		Assert.IsFalse (intro.IsEnabled);
		Assert.AreEqual ("Intro", intro.Title);
		Assert.AreEqual (2, intro.Displays.Count);
		AssertValues (intro.Displays[0].Languages, "fre");
		AssertValues (intro.Displays[0].Countries, "fr");
		Assert.AreEqual ("Einleitung", intro.Displays[1].Text);
		AssertValues (intro.Displays[1].LanguagesBcp47, "de-DE");

		var main = edition.Chapters[1];
		Assert.AreEqual (TimeSpan.FromSeconds (5), main.Start);
		Assert.IsNull (main.EndNanoseconds);
		Assert.IsNull (main.End);
	}

	[TestMethod]
	public void ReadChapters_MissingFlags_UseTheSpecDefaults ()
	{
		// RFC 9559: EditionFlag* default 0, ChapterFlagHidden 0, ChapterFlagEnabled 1, ChapLanguage "eng".
		var chapters = ChaptersElement (EditionEntry (ChapterAtom (1, 0, null, Master (0x80, Element (0x85, "Only"u8)))));
		var file = MatroskaFile.Read (DocumentWithSegment (chapters)).File!;

		var edition = file.Chapters.Editions[0];
		Assert.AreEqual (0UL, edition.Uid);
		Assert.IsFalse (edition.IsDefault);
		Assert.IsFalse (edition.IsOrdered);
		Assert.IsFalse (edition.IsHidden);
		var chapter = edition.Chapters[0];
		Assert.IsFalse (chapter.IsHidden);
		Assert.IsTrue (chapter.IsEnabled);
		AssertValues (chapter.Displays[0].Languages, "eng");
	}

	[TestMethod]
	public void ReadChapters_EmptyFlagPayloads_UseTheDefaults ()
	{
		// RFC 8794 section 6.1: an empty element with a default value reads as that default.
		var chapters = ChaptersElement (EditionEntry (
			Element (0x45DB, Array.Empty<byte> ()),
			ChapterAtom (1, 0, null, Element (0x4598, Array.Empty<byte> ()), Element (0x98, Array.Empty<byte> ()))));
		var chapter = MatroskaFile.Read (DocumentWithSegment (chapters)).File!.Chapters.Editions[0].Chapters[0];

		Assert.IsTrue (chapter.IsEnabled);
		Assert.IsFalse (chapter.IsHidden);
	}

	[TestMethod]
	public void ReadChapters_NestedAtoms_KeepTheirParent ()
	{
		var chapters = ChaptersElement (EditionEntry (
			ChapterAtom (1, 0, 10 * Second, ChapterDisplay ("Part"),
				ChapterAtom (2, 0, 4 * Second, ChapterDisplay ("Scene A")),
				ChapterAtom (3, 4 * Second, 10 * Second, ChapterDisplay ("Scene B"),
					ChapterAtom (4, 5 * Second, 6 * Second, ChapterDisplay ("Shot"))))));
		var part = MatroskaFile.Read (DocumentWithSegment (chapters)).File!.Chapters.Editions[0].Chapters[0];

		Assert.AreEqual ("Part", part.Title);
		Assert.AreEqual (2, part.Chapters.Count);
		Assert.AreEqual ("Scene B", part.Chapters[1].Title);
		Assert.AreEqual ("Shot", part.Chapters[1].Chapters[0].Title);
		Assert.AreEqual (4UL, part.Chapters[1].Chapters[0].Uid);
	}

	[TestMethod]
	public void ReadChapters_ChapterTitles_NeverBecomeTheFileTitle ()
	{
		var chapters = ChaptersElement (EditionEntry (ChapterAtom (1, 0, null, ChapterDisplay ("Chapter One"))));
		var file = MatroskaFile.Read (DocumentWithSegment (chapters)).File!;

		Assert.IsNull (file.Tag.Title);
		Assert.IsNull (((IMediaFile)file).Tag!.Title);
		Assert.AreEqual ("Chapter One", file.Chapters.Editions[0].Chapters[0].Title);
	}

	[TestMethod]
	public void ReadChapters_NoChaptersElement_IsEmpty ()
	{
		var file = MatroskaFile.Read (DocumentWithSegment (TagsElement (TagElement (50, SimpleTag ("TITLE", "Movie"))))).File!;

		Assert.IsTrue (file.Chapters.IsEmpty);
		Assert.AreEqual (0, file.Chapters.Editions.Count);
		Assert.IsNull (file.Chapters.DefaultEdition);
		Assert.IsFalse (file.Chapters.IsWebM);
	}

	[TestMethod]
	public void ReadChapters_DefaultEdition_IsTheFirstFlaggedOrTheFirst ()
	{
		var none = MatroskaFile.Read (DocumentWithSegment (ChaptersElement (
			EditionEntry (UnsignedElement (0x45BC, 1), ChapterAtom (1, 0, null)),
			EditionEntry (UnsignedElement (0x45BC, 2), ChapterAtom (2, 0, null))))).File!.Chapters;
		var second = MatroskaFile.Read (DocumentWithSegment (ChaptersElement (
			EditionEntry (UnsignedElement (0x45BC, 1), ChapterAtom (1, 0, null)),
			EditionEntry (UnsignedElement (0x45BC, 2), UnsignedElement (0x45DB, 1), ChapterAtom (2, 0, null)),
			EditionEntry (UnsignedElement (0x45BC, 3), UnsignedElement (0x45DB, 1), ChapterAtom (3, 0, null))))).File!.Chapters;

		Assert.AreEqual (1UL, none.DefaultEdition!.Uid);
		Assert.AreEqual (2UL, second.DefaultEdition!.Uid);
	}

	// ChapterUID is mandatory and not 0 (RFC 9559 section 5.1.7.1.4.1), but a read keeps a missing or 0 UID as it is, so
	// two reads of the file are the same and a save that leaves the chapter alone writes it as it was (#244). A save
	// that writes the chapter changed gives it a new random UID, which the chapter keeps.
	[TestMethod]
	[DataRow ("matroska")]
	[DataRow ("webm")]
	public void ReadChapters_MissingOrZeroUid_ReadsAs0_AndAnEditWritesANewUid (string docType)
	{
		var chapters = ChaptersElement (EditionEntry (
			Master (0xB6, Nesting.Concat (UnsignedElement (0x91, 0), ChapterDisplay ("A"))),
			Master (0xB6, Nesting.Concat (UnsignedElement (0x73C4, 0), UnsignedElement (0x91, 0), ChapterDisplay ("B")))));
		var original = Document (Master (0x18538067, chapters), docType);
		var file = MatroskaFile.Read (original).File!;
		var edition = file.Chapters.Editions[0];
		Assert.AreEqual (0UL, edition.Chapters[0].Uid);
		Assert.AreEqual (0UL, edition.Chapters[1].Uid);
		CollectionAssert.AreEqual (original, file.Render (original).ToArray (), "a save with no edit");

		edition.Chapters[0].Title = "Changed";
		var saved = file.Render (original).ToArray ();

		var back = MatroskaFile.Read (saved).File!.Chapters.Editions[0];
		Assert.AreNotEqual (0UL, back.Chapters[0].Uid, "the chapter written changed");
		Assert.AreEqual (0UL, edition.Chapters[0].Uid, "a render is no save over the source: the object has no UID yet");
		Assert.AreEqual (0UL, back.Chapters[1].Uid, "the chapter left alone");
		// WebM writes the chapter left alone from the model, a Matroska file from its bytes: either way its UID of 0.
		Assert.AreEqual (1, CountOf (saved, UnsignedElement (0x73C4, 0)), "the ChapterUID of 0, as read");
		CollectionAssert.AreEqual (saved, file.Render (original).ToArray (), "the UID drawn for the chapter is the same on every write");
	}

	[TestMethod]
	public void ReadChapters_WebM_IsFlagged ()
	{
		var original = Document (Master (0x18538067, ChaptersElement (EditionEntry (ChapterAtom (1, 0, null, ChapterDisplay ("A"))))), "webm");
		var file = MatroskaFile.Read (original).File!;

		Assert.IsTrue (file.Chapters.IsWebM);
		Assert.AreEqual ("A", file.Chapters.Editions[0].Chapters[0].Title);
	}

	[TestMethod]
	public void ReadChapters_SecondChaptersElement_IsNotMerged ()
	{
		var first = ChaptersElement (EditionEntry (ChapterAtom (1, 0, null, ChapterDisplay ("First"))));
		var second = ChaptersElement (EditionEntry (ChapterAtom (2, 0, null, ChapterDisplay ("Second"))));
		var file = MatroskaFile.Read (DocumentWithSegment (first, second)).File!;

		Assert.AreEqual (1, file.Chapters.Editions.Count);
		Assert.AreEqual ("First", file.Chapters.Editions[0].Chapters[0].Title);
	}

	[TestMethod]
	public void ReadChapters_StreamAndBytes_Agree ()
	{
		var original = DocumentWithSegment (
			SegmentInfo ("Info"),
			Master (0x1F43B675, new byte[] { 0x01, 0x02 }),
			ChaptersElement (EditionEntry (ChapterAtom (9, Second, 2 * Second, ChapterDisplay ("Late")))));
		using var stream = new MemoryStream (original);
		var fromStream = MediaFile.Read (stream, "stream.mkv");

		Assert.IsTrue (fromStream.IsSuccess, fromStream.Error);
		var streamed = (MatroskaFile)fromStream.File!;
		Assert.AreEqual ("Late", streamed.Chapters.Editions[0].Chapters[0].Title);
		Assert.AreEqual (9UL, streamed.Chapters.Editions[0].Chapters[0].Uid);
	}

	[TestMethod]
	public void ReadChapters_DeepNesting_IsBoundedAndKept ()
	{
		// 5000 levels would overflow a recursive parser. Atoms past the limit stay as bytes.
		var atom = Nesting.Concat (UnsignedElement (0x73C4, 1), UnsignedElement (0x91, 0));
		for (var level = 0; level < 5000; level++)
			atom = Nesting.Concat (UnsignedElement (0x73C4, (ulong)(level + 2)), UnsignedElement (0x91, 0), ElementWithFourOctetSize (0xB6, atom));
		var chapters = ElementWithFourOctetSize (0x1043A770, ElementWithFourOctetSize (0x45B9, ElementWithFourOctetSize (0xB6, atom)));
		var data = Document (ElementWithFourOctetSize (0x18538067, Nesting.Concat (chapters, Master (0x1F43B675, new byte[] { 0x42 }))));

		var result = MatroskaFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		var depth = 0;
		var chapter = result.File!.Chapters.Editions[0].Chapters[0];
		while (chapter.Chapters.Count > 0) {
			chapter = chapter.Chapters[0];
			depth++;
		}

		Assert.IsTrue (depth < 64, depth.ToString (System.Globalization.CultureInfo.InvariantCulture));

		// An edit writes the unparsed levels back as they were.
		result.File.Chapters.Editions[0].Chapters[0].Title = "Top";
		var fs = new MockFileSystem ();
		fs.AddFile ("/deep.mkv", data);
		var saved = result.File.SaveToFile ("/deep.mkv", data, fs);
		Assert.IsTrue (saved.IsSuccess, saved.Error);
		var bytes = fs.ReadAllBytes ("/deep.mkv");
		Assert.IsTrue (IndexOf (bytes, ElementWithFourOctetSize (0xB6, Nesting.Concat (UnsignedElement (0x73C4, 1), UnsignedElement (0x91, 0)))) >= 0);
		Assert.AreEqual ("Top", MatroskaFile.Read (bytes).File!.Chapters.Editions[0].Chapters[0].Title);
	}

	[TestMethod]
	public void ReadChapters_PastTheEntryLimit_AreKeptAsBytes ()
	{
		// Each edition and atom is one entry. Editions past the limit are not parsed but are written back.
		var count = 40_000;
		var editions = new byte[count][];
		for (var i = 0; i < count; i++)
			editions[i] = EditionEntry (ChapterAtom ((ulong)i + 1, 0, null));
		var last = editions[count - 1];
		var data = Document (ElementWithFourOctetSize (0x18538067, Nesting.Concat (
			ElementWithFourOctetSize (0x1043A770, Nesting.Concat (editions)),
			Master (0x1F43B675, new byte[] { 0x42 }))));

		var file = MatroskaFile.Read (data).File!;

		Assert.IsTrue (file.Chapters.Editions.Count < count);
		// A title adds a display to a chapter that had none: two more entries, which would push the last edition read
		// past the budget, so the save is refused (#247). A start time keeps the count, and is saved.
		file.Chapters.Editions[0].Chapters[0].Title = "First";
		Assert.IsFalse (file.SaveToFile ("/out.mka", data, new TagLibSharp2.Tests.Core.MockFileSystem ()).IsSuccess);
		file.Chapters.Editions[0].Chapters[0].Title = null;
		file.Chapters.Editions[0].Chapters[0].StartNanoseconds = 5;
		var bytes = Save (file, data);
		var again = MatroskaFile.Read (bytes).File!;
		Assert.AreEqual (5UL, again.Chapters.Editions[0].Chapters[0].StartNanoseconds);
		Assert.IsTrue (IndexOf (bytes, last) >= 0);
	}

	[TestMethod]
	public void ReadChapters_TruncatedAtEveryByte_DoesNotThrow ()
	{
		var chapters = ChaptersElement (EditionEntry (
			UnsignedElement (0x45BC, 5),
			ChapterAtom (1, 0, Second, ChapterDisplay ("One", "eng", "us"), ChapterAtom (2, 0, null, ChapterDisplay ("Two")))));
		var full = DocumentWithSegment (chapters);
		for (var length = 0; length < full.Length; length++) {
			var cut = full.AsSpan (0, length).ToArray ();
			var result = MatroskaFile.Read (cut);
			if (result.IsSuccess)
				_ = result.File!.Chapters.IsEmpty;
		}

		// A Chapters element whose children are cut mid-way still yields what parsed.
		var body = ChaptersElement (EditionEntry (ChapterAtom (1, 0, null, ChapterDisplay ("Kept")), new byte[] { 0xB6, 0x8F, 0x73 }));
		var file = MatroskaFile.Read (DocumentWithSegment (body)).File!;
		Assert.AreEqual ("Kept", file.Chapters.Editions[0].Chapters[0].Title);
	}

	[TestMethod]
	public void SaveChapters_TagEditOnly_KeepsTheOriginalChaptersBytes ()
	{
		// A CRC-32, a Void, an 8-byte size, and padded integers would not survive a re-render.
		var atom = Nesting.Concat (
			Element (0x73C4, new byte[] { 0, 0, 0, 0, 0, 0, 0, 3 }),
			Element (0x91, new byte[] { 0, 0 }),
			ChapterDisplay ("Keep me"));
		var editionBody = Nesting.Concat (Element (0xEC, new byte[] { 0, 0 }), Master (0xB6, atom));
		var edition = Nesting.Concat (Nesting.EbmlId (0x45B9), new byte[] { 0x01, 0, 0, 0, 0, 0, 0, (byte)editionBody.Length }, editionBody);
		var chapters = Master (0x1043A770, Nesting.Concat (Element (0xBF, new byte[] { 1, 2, 3, 4 }), edition));
		var marker = new byte[] { 0x51, 0x52, 0x53 };
		var original = DocumentWithSegment (chapters, Master (0x1F43B675, marker), TagsElement (TagElement (50, SimpleTag ("TITLE", "Movie"))));
		var parsed = MatroskaFile.Read (original).File!;
		Assert.AreEqual ("Keep me", parsed.Chapters.Editions[0].Chapters[0].Title);
		parsed.Tag.Artist = "Someone";

		var bytes = Save (parsed, original);

		Assert.IsTrue (IndexOf (bytes, chapters) >= 0);
		Assert.AreEqual (MarkerOffsetOf (original, chapters), MarkerOffsetOf (bytes, chapters));
		Assert.AreEqual (1, CountOf (bytes, marker));
		Assert.AreEqual ("Someone", MatroskaFile.Read (bytes).File!.Tag.Artist);
	}

	[TestMethod]
	public void SaveChapters_EditThenRevert_KeepsTheOriginalBytes ()
	{
		var chapters = ChaptersElement (EditionEntry (Element (0xBF, new byte[] { 9, 9, 9, 9 }), ChapterAtom (1, 0, null, ChapterDisplay ("Same"))));
		var original = DocumentWithSegment (chapters, Master (0x1F43B675, new byte[] { 0x01 }));
		var parsed = MatroskaFile.Read (original).File!;
		var chapter = parsed.Chapters.Editions[0].Chapters[0];
		chapter.Title = "Changed";
		chapter.Title = "Same";

		var bytes = Save (parsed, original);

		Assert.IsTrue (IndexOf (bytes, chapters) >= 0);
	}

	[TestMethod]
	public void SaveChapters_EditedChapter_RoundTripsAndLeavesTheClusterBytes ()
	{
		var marker = new byte[] { 0xC1, 0xC2, 0xC3, 0xC4 };
		var cluster = Master (0x1F43B675, marker);
		var chapters = ChaptersElement (EditionEntry (
			UnsignedElement (0x45BC, 7),
			ChapterAtom (1, 0, 3 * Second, ChapterDisplay ("Old"), Master (0x6944, UnsignedElement (0x6955, 0))),
			ChapterAtom (2, 3 * Second, null, ChapterDisplay ("Two"))));
		var original = DocumentWithSegment (SegmentInfo ("Movie"), chapters, cluster);
		var parsed = MatroskaFile.Read (original).File!;
		var first = parsed.Chapters.Editions[0].Chapters[0];
		first.Title = "A much longer chapter title than the old one";
		first.End = TimeSpan.FromSeconds (4);
		first.IsHidden = true;
		parsed.Chapters.Editions[0].Chapters[1].IsEnabled = false;

		var bytes = Save (parsed, original);

		Assert.AreEqual (1, CountOf (bytes, marker));
		var again = MatroskaFile.Read (bytes).File!;
		Assert.AreEqual ("Movie", again.Tag.Title);
		var edition = again.Chapters.Editions[0];
		Assert.AreEqual (7UL, edition.Uid);
		Assert.AreEqual ("A much longer chapter title than the old one", edition.Chapters[0].Title);
		Assert.AreEqual (1UL, edition.Chapters[0].Uid);
		Assert.AreEqual (4 * Second, edition.Chapters[0].EndNanoseconds);
		Assert.IsTrue (edition.Chapters[0].IsHidden);
		Assert.IsFalse (edition.Chapters[1].IsEnabled);
		// The ChapProcess child this API does not model is written back.
		Assert.IsTrue (IndexOf (bytes, Master (0x6944, UnsignedElement (0x6955, 0))) >= 0);
		Assert.AreEqual (1, TopLevelCount (bytes, MatroskaIds.Chapters));
	}

	[TestMethod]
	public void SaveChapters_AddToAFileWithout_KeepsTheTitleOnTheTag ()
	{
		var marker = new byte[] { 0xA1, 0xA2, 0xA3 };
		var original = DocumentWithSegment (
			TagsElement (TagElement (50, SimpleTag ("TITLE", "Movie"))),
			Master (0x1F43B675, marker));
		var parsed = MatroskaFile.Read (original).File!;
		Assert.IsTrue (parsed.Chapters.IsEmpty);

		var intro = parsed.Chapters.AddChapter (TimeSpan.Zero, TimeSpan.FromSeconds (30), "Intro");
		var credits = parsed.Chapters.AddChapter (TimeSpan.FromMinutes (5), null, "Credits", "fre");
		intro.AddChapter (TimeSpan.FromSeconds (10), TimeSpan.FromSeconds (20), "Inside");

		var bytes = Save (parsed, original);

		Assert.AreEqual (1, CountOf (bytes, marker));
		var again = MatroskaFile.Read (bytes).File!;
		Assert.AreEqual ("Movie", again.Tag.Title);
		Assert.AreEqual ("Movie", again.Tag.Album);
		var edition = again.Chapters.Editions[0];
		Assert.AreNotEqual (0UL, edition.Uid);
		Assert.AreEqual (2, edition.Chapters.Count);
		Assert.AreEqual (intro.Uid, edition.Chapters[0].Uid);
		Assert.AreEqual ("Intro", edition.Chapters[0].Title);
		Assert.AreEqual ("Inside", edition.Chapters[0].Chapters[0].Title);
		Assert.AreEqual (credits.Uid, edition.Chapters[1].Uid);
		Assert.AreEqual (TimeSpan.FromMinutes (5), edition.Chapters[1].Start);
		AssertValues (edition.Chapters[1].Displays[0].Languages, "fre");
	}

	[TestMethod]
	public void SaveChapters_AddChapter_DoesNotTouchTheTagTitle ()
	{
		var original = DocumentWithSegment (SegmentInfo ("Segment Title"), Master (0x1F43B675, new byte[] { 1 }));
		var parsed = MatroskaFile.Read (original).File!;
		parsed.Chapters.AddChapter (TimeSpan.Zero, null, "Chapter Title");
		Assert.AreEqual ("Segment Title", parsed.Tag.Title);

		var again = MatroskaFile.Read (Save (parsed, original)).File!;

		Assert.AreEqual ("Segment Title", again.Tag.Title);
		Assert.AreEqual ("Chapter Title", again.Chapters.Editions[0].Chapters[0].Title);
	}

	[TestMethod]
	public void SaveChapters_NewUids_AreRandomAndNonzero ()
	{
		var chapters = MatroskaFile.Read (DocumentWithSegment (Master (0x1F43B675, new byte[] { 1 }))).File!.Chapters;
		var seen = new HashSet<ulong> ();
		for (var i = 0; i < 64; i++) {
			var chapter = chapters.AddChapter (TimeSpan.FromSeconds (i));
			Assert.AreNotEqual (0UL, chapter.Uid);
			// Always 8 bytes wide, so a save's size does not depend on the draw (#244).
			Assert.IsTrue (chapter.Uid >= 1UL << 63, $"{chapter.Uid:X}");
			Assert.IsTrue (seen.Add (chapter.Uid));
		}

		Assert.AreNotEqual (0UL, chapters.Editions[0].Uid);
		Assert.AreNotEqual (0UL, new MatroskaChapter ().Uid);
		Assert.ThrowsExactly<ArgumentOutOfRangeException> (() => new MatroskaChapter ().Start = TimeSpan.FromSeconds (-1));
	}

	// A Uid of 0 means what a read 0 means: no UID yet. A chapter is not given one until a save writes it with values
	// that changed; then it keeps the UID written (#244). So a read chapter's Uid can be copied to another.
	[TestMethod]
	public async Task ChapterUid_0_IsNoUidYet_AndASaveGivesOne ()
	{
		var original = Document (Master (0x18538067, Nesting.Concat (
			ChaptersElement (EditionEntry (Master (0xB6, Nesting.Concat (UnsignedElement (0x91, 0), ChapterDisplay ("A"))), ChapterAtom (5, 0, null, ChapterDisplay ("B")))),
			Master (0x1F43B675, new byte[] { 1 }))));
		var fs = new MockFileSystem ();
		fs.AddFile ("/in.mka", original);
		var file = (MatroskaFile)MediaFile.Read ("/in.mka", fs).File!;
		var edition = file.Chapters.Editions[0];
		var copy = new MatroskaChapter { Uid = edition.Chapters[0].Uid, Title = "Copy" };
		edition.Chapters[1].Uid = 0;
		edition.Chapters.Add (copy);
		Assert.AreEqual (0UL, copy.Uid);
		Assert.AreEqual (0UL, edition.Chapters[1].Uid);

		Assert.IsTrue (file.SaveToFile (fs).IsSuccess);

		var back = MatroskaFile.Read (fs.ReadAllBytes ("/in.mka")).File!.Chapters.Editions[0];
		Assert.AreEqual (0UL, back.Chapters[0].Uid, "the chapter left alone has none, as read");
		Assert.AreNotEqual (0UL, back.Chapters[1].Uid, "set to 0: a new one");
		Assert.AreNotEqual (5UL, back.Chapters[1].Uid, "set to 0: a new one");
		Assert.AreNotEqual (0UL, back.Chapters[2].Uid, "a new chapter set to 0: one is drawn");
		Assert.AreEqual (back.Chapters[1].Uid, edition.Chapters[1].Uid, "the object keeps the UID the save wrote");
		Assert.AreEqual (back.Chapters[2].Uid, copy.Uid, "the object keeps the UID the save wrote");
		Assert.IsTrue ((await file.SaveToFileAsync (fs)).IsSuccess);
		CollectionAssert.AreEqual (back.Chapters.Select (c => c.Uid).ToArray (), MatroskaFile.Read (fs.ReadAllBytes ("/in.mka")).File!.Chapters.Editions[0].Chapters.Select (c => c.Uid).ToArray (), "a second save keeps them");

		// Set to 0 again: a new one, not the one written before.
		var written = copy.Uid;
		copy.Uid = 0;
		Assert.IsTrue (file.SaveToFile (fs).IsSuccess);
		Assert.AreNotEqual (0UL, copy.Uid);
		Assert.AreNotEqual (written, copy.Uid);
	}

	[TestMethod]
	public void SaveChapters_Clear_RemovesTheElementAndItsSeek ()
	{
		var chapters = ChaptersElement (EditionEntry (ChapterAtom (1, 0, null, ChapterDisplay ("Gone"))));
		var info = SegmentInfo ("I");
		var probe = Master (0x114D9B74, Nesting.Concat (SeekEntry (MatroskaIds.Info, 1), SeekEntry (MatroskaIds.Chapters, 1)));
		var seek = Master (0x114D9B74, Nesting.Concat (
			SeekEntry (MatroskaIds.Info, (ulong)probe.Length),
			SeekEntry (MatroskaIds.Chapters, (ulong)(probe.Length + info.Length))));
		var marker = new byte[] { 0x77, 0x78 };
		var original = DocumentWithSegment (seek, info, chapters, Master (0x1F43B675, marker));
		var parsed = MatroskaFile.Read (original).File!;
		Assert.IsTrue (IsElementAt (original, ReadSeeks (original).Find (s => s.Id == MatroskaIds.Chapters).Position, MatroskaIds.Chapters));
		parsed.Chapters.Clear ();

		var bytes = Save (parsed, original);

		Assert.AreEqual (original.Length, bytes.Length);
		Assert.AreEqual (1, CountOf (bytes, marker));
		Assert.AreEqual (0, TopLevelCount (bytes, MatroskaIds.Chapters));
		Assert.IsTrue (MatroskaFile.Read (bytes).File!.Chapters.IsEmpty);
		Assert.IsFalse (ReadSeeks (bytes).Exists (s => s.Id == MatroskaIds.Chapters));
		Assert.IsTrue (ReadSeeks (bytes).Exists (s => s.Id == MatroskaIds.Info));
	}

	[TestMethod]
	public void SaveChapters_RemoveEveryChapter_RemovesTheEmptyEdition ()
	{
		var chapters = ChaptersElement (
			EditionEntry (UnsignedElement (0x45BC, 1), ChapterAtom (1, 0, null)),
			EditionEntry (UnsignedElement (0x45BC, 2), ChapterAtom (2, 0, null)));
		var original = DocumentWithSegment (chapters, Master (0x1F43B675, new byte[] { 1 }));
		var parsed = MatroskaFile.Read (original).File!;
		var first = parsed.Chapters.Editions[0];
		Assert.IsTrue (first.RemoveChapter (first.Chapters[0]));

		var again = MatroskaFile.Read (Save (parsed, original)).File!;

		// EditionEntry needs at least one ChapterAtom (RFC 9559 section 20.1).
		Assert.AreEqual (1, again.Chapters.Editions.Count);
		Assert.AreEqual (2UL, again.Chapters.Editions[0].Uid);
	}

	[TestMethod]
	public void SaveChapters_Grown_GoBeforeTheClustersAndStayListed ()
	{
		// RFC 9559 section 6.6: Chapters SHOULD come before the Clusters. A reader that goes front to
		// back, such as a piped ffprobe, stops at the first Cluster.
		var chapters = ChaptersElement (EditionEntry (ChapterAtom (1, 0, null, ChapterDisplay ("A"))));
		var info = SegmentInfo ("I");
		var cluster = Master (0x1F43B675, new byte[] { 0x99, 0x98, 0x97 });
		var probe = Master (0x114D9B74, Nesting.Concat (SeekEntry (MatroskaIds.Info, 1), SeekEntry (MatroskaIds.Chapters, 1), SeekEntry (MatroskaIds.Cluster, 1)));
		var seek = Master (0x114D9B74, Nesting.Concat (
			SeekEntry (MatroskaIds.Info, (ulong)probe.Length),
			SeekEntry (MatroskaIds.Chapters, (ulong)(probe.Length + info.Length)),
			SeekEntry (MatroskaIds.Cluster, (ulong)(probe.Length + info.Length + chapters.Length))));
		var original = DocumentWithSegment (seek, info, chapters, cluster);
		var parsed = MatroskaFile.Read (original).File!;
		for (var i = 0; i < 4; i++)
			parsed.Chapters.AddChapter (TimeSpan.FromSeconds (i + 1), null, "Added chapter " + i);

		var bytes = Save (parsed, original);

		var seeks = ReadSeeks (bytes);
		var chaptersSeek = seeks.Find (s => s.Id == MatroskaIds.Chapters);
		Assert.AreEqual (MatroskaIds.Chapters, chaptersSeek.Id);
		Assert.IsTrue (IsElementAt (bytes, chaptersSeek.Position, MatroskaIds.Chapters));
		Assert.IsTrue (IsElementAt (bytes, seeks.Find (s => s.Id == MatroskaIds.Cluster).Position, MatroskaIds.Cluster));
		Assert.IsTrue (chaptersSeek.Position < (ulong)MarkerOffsetOf (bytes, cluster));
		Assert.AreEqual (1, CountOf (bytes, cluster));
		AssertSeeksPreserved (original, bytes);
		Assert.AreEqual (5, MatroskaFile.Read (bytes).File!.Chapters.Editions[0].Chapters.Count);
	}

	[TestMethod]
	public void SaveChapters_EditedAfterTheClusters_MoveBeforeThem ()
	{
		// Chapters that a muxer put after the Clusters move in front of them on the next chapter edit,
		// even when they would fit where they are. A tag edit leaves them alone.
		var chapters = ChaptersElement (EditionEntry (ChapterAtom (1, 0, null, ChapterDisplay (new string ('x', 40)))));
		var info = SegmentInfo ("I");
		var cluster = Master (0x1F43B675, new byte[] { 0x41, 0x42, 0x43 });
		var probe = Master (0x114D9B74, Nesting.Concat (SeekEntry (MatroskaIds.Info, 1), SeekEntry (MatroskaIds.Cluster, 1), SeekEntry (MatroskaIds.Chapters, 1)));
		var seek = Master (0x114D9B74, Nesting.Concat (
			SeekEntry (MatroskaIds.Info, (ulong)probe.Length),
			SeekEntry (MatroskaIds.Cluster, (ulong)(probe.Length + info.Length)),
			SeekEntry (MatroskaIds.Chapters, (ulong)(probe.Length + info.Length + cluster.Length))));
		var original = DocumentWithSegment (seek, info, cluster, chapters);

		var tagged = MatroskaFile.Read (original).File!;
		tagged.Tag.Artist = "Someone";
		var tagOnly = Save (tagged, original);
		Assert.IsTrue (MarkerOffsetOf (tagOnly, chapters) > MarkerOffsetOf (tagOnly, cluster));

		var parsed = MatroskaFile.Read (original).File!;
		parsed.Chapters.Editions[0].Chapters[0].Title = "y";
		var bytes = Save (parsed, original);

		var listed = ReadSeeks (bytes).Find (entry => entry.Id == MatroskaIds.Chapters);
		Assert.IsTrue (IsElementAt (bytes, listed.Position, MatroskaIds.Chapters));
		Assert.IsTrue (listed.Position < (ulong)MarkerOffsetOf (bytes, cluster));
		Assert.AreEqual (1, CountOf (bytes, cluster));
		AssertSeeksPreserved (original, bytes);
		Assert.AreEqual ("y", MatroskaFile.Read (bytes).File!.Chapters.Editions[0].Chapters[0].Title);
	}

	[TestMethod]
	public void SaveChapters_Shrunk_StaysInPlaceWithAVoid ()
	{
		var chapters = ChaptersElement (EditionEntry (
			ChapterAtom (1, 0, null, ChapterDisplay (new string ('x', 60))),
			ChapterAtom (2, Second, null, ChapterDisplay ("Two"))));
		var cluster = Master (0x1F43B675, new byte[] { 0x10, 0x20 });
		var original = DocumentWithSegment (chapters, cluster);
		var parsed = MatroskaFile.Read (original).File!;
		parsed.Chapters.Editions[0].Chapters[0].Title = "x";

		var bytes = Save (parsed, original);

		Assert.AreEqual (original.Length, bytes.Length);
		Assert.AreEqual (MarkerOffsetOf (original, cluster), MarkerOffsetOf (bytes, cluster));
		Assert.AreEqual ("x", MatroskaFile.Read (bytes).File!.Chapters.Editions[0].Chapters[0].Title);
	}

	[TestMethod]
	public void SaveChapters_BeforeAnUnknownSizeCluster_ShiftsTheCues ()
	{
		var marker = new byte[] { 0xFA, 0xCE };
		var cluster = ElementOfUnknownSize (0x1F43B675, Element (0xE7, marker));
		var info = SegmentInfo ("Live");
		// The cues sit before the cluster, so the cluster's segment offset is info plus cues.
		var clusterAt = info.Length + CueTo (0).Length;
		var original = DocumentWithSegment (info, CueTo ((byte)clusterAt), cluster);
		var parsed = MatroskaFile.Read (original).File!;
		parsed.Chapters.AddChapter (TimeSpan.Zero, null, "Live");

		var bytes = Save (parsed, original);

		Assert.AreEqual (1, CountOf (bytes, marker));
		Assert.IsTrue (TryReadCueClusterPosition (bytes, out var position, out _));
		Assert.IsTrue (IsElementAt (bytes, position, MatroskaIds.Cluster));
		Assert.AreEqual ("Live", MatroskaFile.Read (bytes).File!.Chapters.Editions[0].Chapters[0].Title);
	}

	/// <summary>
	/// The same save with chapter and edition UIDs that hold the cluster's marker bytes (#274). A save draws 63 random
	/// bits for each new UID, so about one save in 4,500 drew one like these, and the marker was counted twice.
	/// </summary>
	[TestMethod]
	public void SaveChapters_BeforeAnUnknownSizeCluster_UidsHoldingTheMarker_ShiftsTheCues ()
	{
		var marker = new byte[] { 0xFA, 0xCE };
		var cluster = ElementOfUnknownSize (0x1F43B675, Element (0xE7, marker));
		var info = Master (0x1549A966, Element (0x7BA9, "Live"u8));
		var clusterAt = info.Length + CueTo (0).Length;
		var original = DocumentWithSegment (info, CueTo ((byte)clusterAt), cluster);
		var parsed = MatroskaFile.Read (original).File!;
		var chapter = parsed.Chapters.AddChapter (TimeSpan.Zero, null, "Live");
		chapter.Uid = 0x80FA_CE00_0000_0001;
		parsed.Chapters.Editions[0].Uid = 0x8000_0000_00FA_CEFA;

		var bytes = Save (parsed, original);

		Assert.AreEqual (3, Kit.Bytes.Count (bytes, marker), "the UIDs hold the marker twice, the cluster once");
		Assert.AreEqual (1, CountOf (bytes, marker));
		Assert.IsTrue (TryReadCueClusterPosition (bytes, out var position, out _));
		Assert.IsTrue (IsElementAt (bytes, position, MatroskaIds.Cluster));
		Assert.AreEqual (chapter.Uid, MatroskaFile.Read (bytes).File!.Chapters.Editions[0].Chapters[0].Uid);
	}

	[TestMethod]
	public void SaveChapters_WebM_LeavesOutWhatWebMDoesNotSupport ()
	{
		var original = Document (Master (0x18538067, Master (0x1F43B675, new byte[] { 1 })), "webm");
		var parsed = MatroskaFile.Read (original).File!;
		var chapter = parsed.Chapters.AddChapter (TimeSpan.Zero, TimeSpan.FromSeconds (1), "Web");
		chapter.StringUid = "vtt-1";
		chapter.IsHidden = true;
		chapter.IsEnabled = false;
		chapter.Displays[0].LanguagesBcp47.Add ("en-US");
		chapter.Displays[0].Countries.Add ("us");
		var edition = parsed.Chapters.Editions[0];
		edition.IsDefault = true;
		edition.IsOrdered = true;
		edition.IsHidden = true;

		var bytes = Save (parsed, original);

		foreach (var unsupported in WebMUnsupported)
			Assert.AreEqual (-1, IndexOf (bytes, Nesting.EbmlId (unsupported)), unsupported.ToString ("X", System.Globalization.CultureInfo.InvariantCulture));
		var again = MatroskaFile.Read (bytes).File!;
		var read = again.Chapters.Editions[0].Chapters[0];
		Assert.AreEqual ("Web", read.Title);
		Assert.AreEqual ("vtt-1", read.StringUid);
		Assert.AreEqual (chapter.Uid, read.Uid);
		Assert.AreEqual (TimeSpan.FromSeconds (1), read.End);
		Assert.IsFalse (read.IsHidden);
		AssertValues (read.Displays[0].Countries, "us");
	}

	[TestMethod]
	public void SaveChapters_Matroska_WritesTheFlagsAndBcp47 ()
	{
		var original = DocumentWithSegment (Master (0x1F43B675, new byte[] { 1 }));
		var parsed = MatroskaFile.Read (original).File!;
		// An ordered edition needs an end on every lowest-level chapter (RFC 9559 section 20.2.4).
		var chapter = parsed.Chapters.AddChapter (TimeSpan.Zero, TimeSpan.FromSeconds (1), "Flagged");
		chapter.IsHidden = true;
		chapter.IsEnabled = false;
		chapter.Displays[0].LanguagesBcp47.Add ("en-GB");
		var edition = parsed.Chapters.Editions[0];
		edition.IsDefault = true;
		edition.IsOrdered = true;
		edition.IsHidden = true;

		var again = MatroskaFile.Read (Save (parsed, original)).File!.Chapters.Editions[0];

		Assert.IsTrue (again.IsDefault);
		Assert.IsTrue (again.IsOrdered);
		Assert.IsTrue (again.IsHidden);
		Assert.AreEqual (edition.Uid, again.Uid);
		Assert.IsTrue (again.Chapters[0].IsHidden);
		Assert.IsFalse (again.Chapters[0].IsEnabled);
		AssertValues (again.Chapters[0].Displays[0].LanguagesBcp47, "en-GB");
	}

	[TestMethod]
	public void SaveChapters_RemoveEdition_AndTitleNull_AreWritten ()
	{
		var chapters = ChaptersElement (
			EditionEntry (UnsignedElement (0x45BC, 1), ChapterAtom (1, 0, null, ChapterDisplay ("One"))),
			EditionEntry (UnsignedElement (0x45BC, 2), ChapterAtom (2, 0, null, ChapterDisplay ("Two"), ChapterDisplay ("Deux", "fre"))));
		var original = DocumentWithSegment (chapters, Master (0x1F43B675, new byte[] { 1 }));
		var parsed = MatroskaFile.Read (original).File!;
		Assert.IsTrue (parsed.Chapters.RemoveEdition (parsed.Chapters.Editions[0]));
		parsed.Chapters.Editions[0].Chapters[0].Title = null;

		var again = MatroskaFile.Read (Save (parsed, original)).File!.Chapters;

		Assert.AreEqual (1, again.Editions.Count);
		Assert.AreEqual (2UL, again.Editions[0].Uid);
		Assert.IsNull (again.Editions[0].Chapters[0].Title);
		Assert.AreEqual (0, again.Editions[0].Chapters[0].Displays.Count);
	}

	[TestMethod]
	public async Task SaveChaptersAsync_WritesTheSameBytesAsTheSyncSave ()
	{
		var original = DocumentWithSegment (
			TagsElement (TagElement (50, SimpleTag ("TITLE", "Movie"))),
			Master (0x1F43B675, new byte[] { 5, 6, 7 }));
		var parsed = MatroskaFile.Read (original).File!;
		var chapter = parsed.Chapters.AddChapter (TimeSpan.FromSeconds (2), null, "Async");
		var sync = Save (parsed, original);

		var fs = new MockFileSystem ();
		fs.AddFile ("/async.mkv", original);
		var saved = await parsed.SaveToFileAsync ("/async.mkv", original, fs);

		Assert.IsTrue (saved.IsSuccess, saved.Error);
		var bytes = fs.ReadAllBytes ("/async.mkv");
		CollectionAssert.AreEqual (sync, bytes);
		CollectionAssert.AreEqual (sync, parsed.Render (original).ToArray ());
		Assert.AreEqual (chapter.Uid, MatroskaFile.Read (bytes).File!.Chapters.Editions[0].Chapters[0].Uid);
	}

	[TestMethod]
	public async Task SaveChapters_FromSourcePath_SyncAndAsync ()
	{
		var original = DocumentWithSegment (Master (0x1F43B675, new byte[] { 3, 3 }));
		var fs = new MockFileSystem ();
		fs.AddFile ("/path.mkv", original);
		fs.AddFile ("/path2.mkv", original);
		var sync = MatroskaFile.ReadFromFile ("/path.mkv", fs).File!;
		var async = (await MatroskaFile.ReadFromFileAsync ("/path2.mkv", fs)).File!;
		sync.Chapters.AddChapter (TimeSpan.Zero, null, "S");
		async.Chapters.AddChapter (TimeSpan.Zero, null, "A");

		Assert.IsTrue (sync.SaveToFile ().IsSuccess);
		Assert.IsTrue ((await async.SaveToFileAsync ()).IsSuccess);

		Assert.AreEqual ("S", MatroskaFile.Read (fs.ReadAllBytes ("/path.mkv")).File!.Chapters.Editions[0].Chapters[0].Title);
		Assert.AreEqual ("A", MatroskaFile.Read (fs.ReadAllBytes ("/path2.mkv")).File!.Chapters.Editions[0].Chapters[0].Title);
	}

	[TestMethod]
	public void SaveChapters_SecondCopy_IsVoidedWithTheFirst ()
	{
		var first = ChaptersElement (EditionEntry (ChapterAtom (1, 0, null, ChapterDisplay ("Copy"))));
		var original = DocumentWithSegment (first, Master (0x1F43B675, new byte[] { 1 }), first);
		var parsed = MatroskaFile.Read (original).File!;
		parsed.Chapters.Editions[0].Chapters[0].Title = "Edited";

		var bytes = Save (parsed, original);

		Assert.AreEqual (1, TopLevelCount (bytes, MatroskaIds.Chapters));
		Assert.AreEqual ("Edited", MatroskaFile.Read (bytes).File!.Chapters.Editions[0].Chapters[0].Title);
	}

	[TestMethod]
	public void SaveChapters_FullSeekHead_PutsThemAfterItAndListsThem ()
	{
		// RFC 9559 section 6.1: the SeekHead MUST list an added element. This SeekHead has no Void
		// to grow into, so appending the chapters after the cluster would leave them unlisted.
		var marker = new byte[] { 0xB1, 0xB2, 0xB3, 0xB4, 0xB5 };
		var info = SegmentInfo ("Info");
		var tags = TagsElement (TagElement (50, SimpleTag ("TITLE", "Movie")));
		var seekLength = WithCrc (MatroskaIds.SeekHead, Nesting.Concat (SeekEntry (MatroskaIds.Info, 0, 2), SeekEntry (MatroskaIds.Tags, 0, 2), SeekEntry (MatroskaIds.Cluster, 0, 2), SeekEntry (MatroskaIds.Cues, 0, 2))).Length;
		var infoAt = seekLength;
		var tagsAt = infoAt + info.Length;
		var clusterAt = tagsAt + tags.Length;
		var cluster = ClusterWithPosition (clusterAt, marker);
		var cuesAt = clusterAt + cluster.Length;
		var seek = WithCrc (MatroskaIds.SeekHead, Nesting.Concat (
			SeekEntry (MatroskaIds.Info, (ulong)infoAt, 2),
			SeekEntry (MatroskaIds.Tags, (ulong)tagsAt, 2),
			SeekEntry (MatroskaIds.Cluster, (ulong)clusterAt, 2),
			SeekEntry (MatroskaIds.Cues, (ulong)cuesAt, 2)));
		var cues = CuesWithCrc (CuePoint (0, new[] { (byte)(clusterAt >> 8), (byte)clusterAt }));
		var original = DocumentWithSegment (seek, info, tags, cluster, cues);
		Assert.AreEqual (seekLength, seek.Length);
		Assert.IsTrue (EveryCrcMatches (original));
		var parsed = MatroskaFile.Read (original).File!;
		parsed.Chapters.AddChapter (TimeSpan.Zero, TimeSpan.FromSeconds (1), "Listed");

		var bytes = Save (parsed, original);

		var seeks = ReadSeeks (bytes);
		var chapters = seeks.Find (entry => entry.Id == MatroskaIds.Chapters);
		Assert.AreEqual (MatroskaIds.Chapters, chapters.Id);
		Assert.IsTrue (IsElementAt (bytes, chapters.Position, MatroskaIds.Chapters));
		Assert.IsTrue (chapters.Position < (ulong)MarkerOffsetOf (bytes, marker));
		foreach (var entry in seeks)
			Assert.IsTrue (IsElementAt (bytes, entry.Position, entry.Id), entry.Id.ToString ("X", System.Globalization.CultureInfo.InvariantCulture));
		Assert.IsTrue (TryReadCueClusterPosition (bytes, out var cuePosition, out var cueCrcOk));
		Assert.IsTrue (cueCrcOk);
		Assert.IsTrue (IsElementAt (bytes, cuePosition, MatroskaIds.Cluster));
		Assert.AreEqual (cuePosition, ClusterPositionOf (bytes));
		Assert.IsTrue (EveryCrcMatches (bytes));
		Assert.AreEqual (1, CountOf (bytes, marker));
		Assert.IsTrue (IndexOf (bytes, tags) >= 0);
		var again = MatroskaFile.Read (bytes).File!;
		Assert.AreEqual ("Movie", again.Tag.Album);
		Assert.AreEqual ("Listed", again.Chapters.Editions[0].Chapters[0].Title);
	}

	[TestMethod]
	public void SaveChapters_SeekTooNarrowForTheEnd_StaysListed ()
	{
		// The old Seek has a one-byte position. The grown chapters do not fit in place, and the
		// end of the segment is past 255. Whichever placement the save picks, the Seek follows it.
		var chapters = ChaptersElement (EditionEntry (ChapterAtom (1, 0, null, ChapterDisplay ("A"))));
		var info = SegmentInfo ("I");
		var probe = Master (0x114D9B74, Nesting.Concat (SeekEntry (MatroskaIds.Info, 1), SeekEntry (MatroskaIds.Chapters, 1)));
		var seek = Master (0x114D9B74, Nesting.Concat (
			SeekEntry (MatroskaIds.Info, (ulong)(probe.Length + chapters.Length)),
			SeekEntry (MatroskaIds.Chapters, (ulong)probe.Length)));
		var marker = new byte[] { 0x3C, 0x3D, 0x3E };
		var cluster = Master (0x1F43B675, Nesting.Concat (Element (0xA3, marker), new byte[300]));
		// The old chapters sit right after the SeekHead, where the new ones are inserted.
		var original = DocumentWithSegment (seek, chapters, info, cluster);
		var parsed = MatroskaFile.Read (original).File!;
		for (var i = 0; i < 3; i++)
			parsed.Chapters.AddChapter (TimeSpan.FromSeconds (i + 1), null, "Grown chapter " + i);

		var bytes = Save (parsed, original);

		var listed = ReadSeeks (bytes).FindAll (entry => entry.Id == MatroskaIds.Chapters);
		Assert.AreEqual (1, listed.Count);
		Assert.IsTrue (IsElementAt (bytes, listed[0].Position, MatroskaIds.Chapters));
		Assert.IsTrue (IsElementAt (bytes, ReadSeeks (bytes).Find (entry => entry.Id == MatroskaIds.Info).Position, MatroskaIds.Info));
		Assert.AreEqual (4, MatroskaFile.Read (bytes).File!.Chapters.Editions[0].Chapters.Count);
		Assert.AreEqual (1, TopLevelCount (bytes, MatroskaIds.Chapters));
	}

	[TestMethod]
	public void SaveChapters_FullSeekHead_WidensTheOtherSeeks ()
	{
		// The move pushes the Cues past offset 255. The SeekHead is written again, so the Cues Seek widens.
		var info = SegmentInfo ("I");
		var probe = Master (0x114D9B74, Nesting.Concat (SeekEntry (MatroskaIds.Info, 1), SeekEntry (MatroskaIds.Cues, 1)));
		var marker = new byte[] { 0x5A, 0x5B };
		var cluster = Master (0x1F43B675, Nesting.Concat (Element (0xA3, marker), new byte[200]));
		var clusterAt = probe.Length + info.Length;
		var cuesAt = clusterAt + cluster.Length;
		Assert.IsTrue (cuesAt is > 200 and < 256);
		var seek = Master (0x114D9B74, Nesting.Concat (SeekEntry (MatroskaIds.Info, (ulong)probe.Length), SeekEntry (MatroskaIds.Cues, (ulong)cuesAt)));
		var original = DocumentWithSegment (seek, info, cluster, CueTo ((byte)clusterAt));
		var parsed = MatroskaFile.Read (original).File!;
		parsed.Chapters.AddChapter (TimeSpan.Zero, null, "Kept out of the way");

		var bytes = Save (parsed, original);

		var cues = ReadSeeks (bytes).Find (entry => entry.Id == MatroskaIds.Cues);
		Assert.AreEqual (MatroskaIds.Cues, cues.Id);
		Assert.IsTrue (IsElementAt (bytes, cues.Position, MatroskaIds.Cues));
		Assert.IsTrue (cues.Position > 255);
		var listed = ReadSeeks (bytes).Find (entry => entry.Id == MatroskaIds.Chapters);
		Assert.IsTrue (IsElementAt (bytes, listed.Position, MatroskaIds.Chapters));
		Assert.IsTrue (listed.Position < (ulong)MarkerOffsetOf (bytes, cluster));
		Assert.AreEqual (1, CountOf (bytes, cluster));
		Assert.AreEqual ("Kept out of the way", MatroskaFile.Read (bytes).File!.Chapters.Editions[0].Chapters[0].Title);
	}

	[TestMethod]
	public void Cookbook_MatroskaChaptersExample_SavesWhatItShows ()
	{
		// docs/Cookbook.md, "Work with Matroska/WebM Chapters".
		var fs = new MockFileSystem ();
		fs.AddFile ("/movie.mkv", DocumentWithSegment (TagsElement (TagElement (50, SimpleTag ("TITLE", "Movie"))), Master (0x1F43B675, new byte[] { 1 })));
		var mkv = MatroskaFile.ReadFromFile ("/movie.mkv", fs).File!;

		var intro = mkv.Chapters.AddChapter (TimeSpan.Zero, TimeSpan.FromMinutes (2), "Introduction");
		intro.AddChapter (TimeSpan.FromSeconds (30), TimeSpan.FromSeconds (60), "Opening titles");
		mkv.Chapters.DefaultEdition!.Chapters[0].Title = "Cold open";
		Assert.IsTrue (mkv.SaveToFile ().IsSuccess);

		var again = MatroskaFile.ReadFromFile ("/movie.mkv", fs).File!;
		Assert.AreEqual ("Movie", again.Tag.Title);
		var chapter = again.Chapters.Editions[0].Chapters[0];
		Assert.AreEqual ("Cold open", chapter.Title);
		Assert.AreEqual (TimeSpan.FromMinutes (2), chapter.End);
		Assert.AreEqual ("Opening titles", chapter.Chapters[0].Title);
	}

	[TestMethod]
	public void SaveChapters_NoSeekHead_GoBeforeTheCluster ()
	{
		var marker = new byte[] { 0x61, 0x62 };
		var cluster = Master (0x1F43B675, Element (0xA3, marker));
		var original = DocumentWithSegment (SegmentInfo ("I"), cluster);
		var parsed = MatroskaFile.Read (original).File!;
		parsed.Chapters.AddChapter (TimeSpan.Zero, null, "End");

		var bytes = Save (parsed, original);

		// RFC 9559 section 25.3.4: without a SeekHead a reader looks before the first Cluster.
		Assert.AreEqual (1, CountOf (bytes, cluster));
		Assert.IsTrue (MarkerOffsetOf (bytes, Nesting.EbmlId (0x1043A770)) < MarkerOffsetOf (bytes, cluster));
		Assert.AreEqual ("End", MatroskaFile.Read (bytes).File!.Chapters.Editions[0].Chapters[0].Title);
	}

	[TestMethod]
	public void Save_NoEdits_ReturnsTheSameBytes ()
	{
		// The Void inside the Tag would not survive a re-render.
		var tags = Master (0x1254C367, Master (0x7373, Nesting.Concat (
			Master (0x63C0, Element (0x68CA, new byte[] { 50 })),
			Element (0xEC, new byte[] { 0, 0, 0 }),
			SimpleTag ("TITLE", "Movie"))));
		var original = DocumentWithSegment (SegmentInfo ("I"), tags, Master (0x1F43B675, new byte[] { 1, 2 }));
		var parsed = MatroskaFile.Read (original).File!;

		CollectionAssert.AreEqual (original, Save (parsed, original));
		CollectionAssert.AreEqual (original, parsed.Render (original).ToArray ());
	}

	[TestMethod]
	public void SaveChapters_ChapterEditOnly_KeepsTheOriginalTagsBytes ()
	{
		var tags = Master (0x1254C367, Master (0x7373, Nesting.Concat (
			Master (0x63C0, Element (0x68CA, new byte[] { 50 })),
			Element (0xEC, new byte[] { 0, 0, 0 }),
			SimpleTag ("TITLE", "Movie"))));
		var original = DocumentWithSegment (
			ChaptersElement (EditionEntry (ChapterAtom (1, 0, null, ChapterDisplay ("Old")))),
			tags,
			Master (0x1F43B675, new byte[] { 1, 2 }));
		var parsed = MatroskaFile.Read (original).File!;
		parsed.Chapters.Editions[0].Chapters[0].Title = "A new and much longer chapter title";

		var bytes = Save (parsed, original);

		Assert.IsTrue (IndexOf (bytes, tags) >= 0);
		var again = MatroskaFile.Read (bytes).File!;
		Assert.AreEqual ("Movie", again.Tag.Title);
		Assert.AreEqual ("A new and much longer chapter title", again.Chapters.Editions[0].Chapters[0].Title);
	}

	[TestMethod]
	public void Save_NoEdits_StillRejectsAContainerThatDoesNotParse ()
	{
		var parsed = MatroskaFile.Read (DocumentWithSegment (Master (0x1F43B675, new byte[] { 1 }))).File!;
		var fs = new MockFileSystem ();

		AssertFailure (parsed, fs, "/bad.mkv", new byte[] { 1, 2, 3, 4 }, "Not a Matroska file");
	}

	static void AssertValues (IList<string> actual, params string[] expected) =>
		CollectionAssert.AreEqual (expected, actual.ToArray ());

	/// <summary>The offset from the segment payload. The segment size field can widen when the body grows.</summary>
	static int MarkerOffsetOf (byte[] file, byte[] pattern)
	{
		Assert.IsTrue (TrySegmentBody (file, out _, out var bodyAt));
		var at = IndexOf (file, pattern);
		Assert.IsTrue (at >= 0);
		return at - bodyAt;
	}

	static int TopLevelCount (byte[] file, ulong id)
	{
		Assert.IsTrue (TrySegmentBody (file, out var body, out _));
		var count = 0;
		var offset = 0;
		while (offset < body.Length && EbmlReader.TryRead (body, offset, body.Length, out var element) && !element.UnknownSize) {
			if (element.Id == id)
				count++;
			offset = element.End;
		}

		return count;
	}

	static byte[] CueTo (byte clusterAt) =>
		Cues (CuePoint (0, new[] { clusterAt }));

}
