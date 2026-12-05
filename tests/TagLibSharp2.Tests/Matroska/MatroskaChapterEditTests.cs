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
	[TestMethod]
	public void SaveChapters_UntouchedInvalidChapter_DoesNotBlockAnEdit ()
	{
		// Another tool wrote chapter 2 with its end before its start. Editing chapter 1, or adding one,
		// still saves, and chapter 2 goes back byte for byte.
		var bad = ChapterAtom (2, 5 * Second, 2 * Second, ChapterDisplay ("Backwards"));
		var original = DocumentWithSegment (
			ChaptersElement (EditionEntry (ChapterAtom (1, 0, Second, ChapterDisplay ("One")), bad)),
			Master (0x1F43B675, new byte[] { 1 }));

		var renamed = MatroskaFile.Read (original).File!;
		renamed.Chapters.Editions[0].Chapters[0].Title = "Renamed";
		var bytes = Save (renamed, original);
		Assert.IsTrue (bytes.AsSpan ().IndexOf (bad) >= 0);
		var again = MatroskaFile.Read (bytes).File!.Chapters.Editions[0];
		Assert.AreEqual ("Renamed", again.Chapters[0].Title);
		Assert.AreEqual (2 * Second, again.Chapters[1].EndNanoseconds);

		var added = MatroskaFile.Read (original).File!;
		added.Chapters.AddChapter (TimeSpan.FromSeconds (9), TimeSpan.FromSeconds (10), "Added");
		Assert.IsTrue (Save (added, original).AsSpan ().IndexOf (bad) >= 0);
	}

	[TestMethod]
	public void SaveChapters_EditedInvalidChapter_FailsAndNamesIt ()
	{
		var original = DocumentWithSegment (
			ChaptersElement (EditionEntry (ChapterAtom (1, 0, Second, ChapterDisplay ("One")), ChapterAtom (77, 5 * Second, 2 * Second, ChapterDisplay ("Backwards")))),
			Master (0x1F43B675, new byte[] { 1 }));
		var file = MatroskaFile.Read (original).File!;
		file.Chapters.Editions[0].Chapters[1].Title = "Still backwards";

		AssertFailure (file, new MockFileSystem (), "/named.mkv", original, "edition 1, chapter 2, UID 77");
	}

	[TestMethod]
	public void SaveChapters_EditionMadeOrdered_ChecksItsUntouchedChapters ()
	{
		// Making an edition ordered is an edit to it, so every lowest-level chapter in it needs an end.
		var original = DocumentWithSegment (
			ChaptersElement (EditionEntry (ChapterAtom (1, 0, Second), ChapterAtom (2, Second, null, ChapterDisplay ("No end")))),
			Master (0x1F43B675, new byte[] { 1 }));
		var file = MatroskaFile.Read (original).File!;
		file.Chapters.Editions[0].IsOrdered = true;

		AssertFailure (file, new MockFileSystem (), "/ordered.mkv", original, "edition 1, chapter 2, UID 2");
	}

	[TestMethod]
	public void SaveChapters_UntouchedChapters_KeepTheirBytes ()
	{
		// A CRC-32, a Void and padded integers in an untouched chapter would not survive a rewrite.
		var body = Nesting.Concat (Element (0x73C4, new byte[] { 0, 0, 0, 0, 0, 0, 0, 9 }), Element (0x91, new byte[] { 0, 0 }), ChapterDisplay ("Keep"), Element (0xEC, new byte[] { 0 }));
		var crc = new byte[4];
		System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian (crc, new BinaryData (body).ComputeCrc32 ());
		var untouched = Master (0xB6, Nesting.Concat (Element (0xBF, crc), body));
		var original = DocumentWithSegment (
			ChaptersElement (EditionEntry (ChapterAtom (1, 0, null, ChapterDisplay ("Edit me")), untouched)),
			Master (0x1F43B675, new byte[] { 1 }));
		var file = MatroskaFile.Read (original).File!;
		file.Chapters.Editions[0].Chapters[0].Title = "Edited";

		var bytes = Save (file, original);

		Assert.IsTrue (bytes.AsSpan ().IndexOf (untouched) >= 0);
		Assert.AreEqual ("Edited", MatroskaFile.Read (bytes).File!.Chapters.Editions[0].Chapters[0].Title);
	}

	[TestMethod]
	public void SaveChapters_OrderedEditionWithAKeptLeaf_SavesAfterAnEdit ()
	{
		// Only the leaf, 33 levels down, has an end. It is past the depth limit, so the chapter at
		// level 32 holds it as bytes and is still a parent (RFC 9559 section 20.2.4).
		var atom = ChapterAtom (33, 0, 10 * Second);
		for (var level = 32; level >= 1; level--)
			atom = ChapterAtom ((ulong)level, 0, null, atom);
		var original = DocumentWithSegment (ChaptersElement (EditionEntry (UnsignedElement (0x45DD, 1), atom)), Master (0x1F43B675, new byte[] { 1 }));
		var file = MatroskaFile.Read (original).File!;
		var deepest = file.Chapters.Editions[0].Chapters[0];
		while (deepest.Chapters.Count > 0)
			deepest = deepest.Chapters[0];
		Assert.AreEqual ((ulong)MatroskaChapters.MaxDepth, deepest.Uid);
		deepest.Title = "Level 32";

		var bytes = Save (file, original);

		Assert.IsTrue (bytes.AsSpan ().IndexOf (ChapterAtom (33, 0, 10 * Second)) >= 0);
		Assert.AreEqual (MatroskaChapters.MaxDepth + 1, MaxAtomDepth (bytes));
	}

	[TestMethod]
	public void SaveChapters_AnEditionAddedPastTheBudget_IsRefused ()
	{
		var count = 30_000;
		var editions = new byte[count][];
		for (var i = 0; i < count; i++)
			editions[i] = EditionEntry (Master (0xB6, UnsignedElement (0x73C4, (ulong)i + 1)));
		var last = editions[count - 1];
		var data = Document (ElementWithFourOctetSize (0x18538067, Nesting.Concat (
			ElementWithFourOctetSize (0x1043A770, Nesting.Concat (editions)),
			Master (0x1F43B675, new byte[] { 1 }))));
		var file = MatroskaFile.Read (data).File!;
		Assert.IsTrue (file.Chapters.Editions.Count < count);
		file.Chapters.AddEdition ().AddChapter (TimeSpan.Zero, null, "ADDED EDITION");

		// An added edition goes after the editions kept past the budget, where a read never reaches it, so the save is
		// refused rather than reporting a success no read shows (#247).
		var result = file.SaveToFile ("/out.mka", data, new TagLibSharp2.Tests.Core.MockFileSystem ());

		Assert.IsFalse (result.IsSuccess);
		StringAssert.Contains (result.Error, "65,536");
		_ = last;
	}

	[TestMethod]
	public void SaveChapters_RemoveEditionWithoutAtoms_RemovesTheElement ()
	{
		// RemoveEdition and a removal through the list behave like Clear for an edition without chapters.
		var original = DocumentWithSegment (ChaptersElement (EditionEntry (UnsignedElement (0x45BC, 3))), Master (0x1F43B675, new byte[] { 1 }));

		var removed = MatroskaFile.Read (original).File!;
		Assert.IsTrue (removed.Chapters.RemoveEdition (removed.Chapters.Editions[0]));
		Assert.AreEqual (0, TopLevelCount (Save (removed, original), MatroskaIds.Chapters));

		var listed = MatroskaFile.Read (original).File!;
		listed.Chapters.Editions.RemoveAt (0);
		Assert.AreEqual (0, TopLevelCount (Save (listed, original), MatroskaIds.Chapters));

		var untouched = MatroskaFile.Read (original).File!;
		CollectionAssert.AreEqual (original, Save (untouched, original));
	}

	[TestMethod]
	public void SaveChapters_WebM_ValuesWebMDoesNotStore_AreNotAnEdit ()
	{
		// WebM has no chapter flags, edition flags, EditionUID or ChapLanguageBCP47, so setting them
		// changes nothing in the file, and an ordered flag does not bring in the ordered-edition rule.
		var original = Document (Master (0x18538067, Nesting.Concat (
			ChaptersElement (EditionEntry (ChapterAtom (1, 0, null, ChapterDisplay ("Web")))),
			Master (0x1F43B675, new byte[] { 1 }))), "webm");
		var file = MatroskaFile.Read (original).File!;
		var chapter = file.Chapters.Editions[0].Chapters[0];
		chapter.IsHidden = true;
		chapter.IsEnabled = false;
		chapter.Displays[0].LanguagesBcp47.Add ("en-US");
		file.Chapters.Editions[0].IsOrdered = true;
		file.Chapters.Editions[0].Uid = 42;

		CollectionAssert.AreEqual (original, Save (file, original));
	}

	[TestMethod]
	public void SaveChapters_WithATrackFlag_WritesBothAndMovesEveryPosition ()
	{
		// One save inserts FlagEnabled into Tracks, which moves what follows, and grows Chapters, which
		// moves again. The SeekHead, the Cues, and Cluster Position follow both moves (RFC 9559 section 16).
		var original = Layout (new[] { MatroskaIds.Info, MatroskaIds.Tracks, MatroskaIds.Chapters, MatroskaIds.Cues, MatroskaIds.Cluster },
			(seekHead, positions) => Nesting.Concat (
				seekHead,
				SegmentInfo ("Both"),
				TracksElement (AudioTrackEntry (1, 22050)),
				ChaptersElement (EditionEntry (ChapterAtom (1, 0, Second, ChapterDisplay ("Old")))),
				CuesWithCrc (CuePoint (0, UIntPayload (positions[4]))),
				Master (0x1F43B675, Nesting.Concat (Element (0xE7, new byte[] { 0 }), Element (0xA7, new byte[] { 0, (byte)positions[4] }), Element (0xA3, ClusterMarker)))));
		var parsed = MatroskaFile.Read (original).File!;
		parsed.Tracks[0].IsEnabled = false;
		parsed.Chapters.Editions[0].Chapters[0].Title = "A chapter title long enough not to fit where the old one was";

		var saved = Save (parsed, original);

		AssertMovedCorrectly (original, saved);
		Assert.IsTrue (TryReadCueClusterPosition (saved, out var cluster, out _));
		Assert.IsTrue (IsElementAt (saved, cluster, MatroskaIds.Cluster));
		Assert.IsTrue (saved.AsSpan ().IndexOf (Element (0xA7, new byte[] { (byte)(cluster >> 8), (byte)cluster })) >= 0, $"Cluster Position should be {cluster}");
		Assert.AreEqual (1, CountOf (saved, ClusterMarker));
		var again = MatroskaFile.Read (saved).File!;
		Assert.IsFalse (again.Tracks[0].IsEnabled);
		Assert.AreEqual ("A chapter title long enough not to fit where the old one was", again.Chapters.Editions[0].Chapters[0].Title);
		Assert.IsTrue (ReadSeeks (saved).Find (entry => entry.Id == MatroskaIds.Chapters).Position < cluster);
	}

	[TestMethod]
	public void SaveChapters_OrderedEdition_GoesAfterInfoAndBeforeTracks ()
	{
		// RFC 9559 section 6.6: ordered chapters SHOULD come after the first Info and before the first
		// Tracks. Plain chapters keep the other placement, right after the SeekHead.
		var original = Layout (new[] { MatroskaIds.Info, MatroskaIds.Tracks, MatroskaIds.Cues, MatroskaIds.Cluster },
			(seekHead, positions) => Nesting.Concat (
				seekHead,
				SegmentInfo ("Ordered"),
				TracksElement (AudioTrackEntry (1, 22050)),
				CuesWithCrc (CuePoint (0, UIntPayload (positions[3]))),
				Master (0x1F43B675, Nesting.Concat (Element (0xE7, new byte[] { 0 }), Element (0xA7, new byte[] { 0, (byte)positions[3] }), Element (0xA3, ClusterMarker)))));

		var ordered = MatroskaFile.Read (original).File!;
		var edition = ordered.Chapters.AddEdition ();
		edition.IsOrdered = true;
		edition.AddChapter (TimeSpan.Zero, TimeSpan.FromSeconds (1), "Ordered part");
		var saved = Save (ordered, original);

		AssertSeeksPreserved (original, saved);
		AssertEverySeekAndCue (saved);
		Assert.AreEqual (1, CountOf (saved, ClusterMarker));
		var info = ReadSeeks (saved).Find (entry => entry.Id == MatroskaIds.Info).Position;
		var chapters = ReadSeeks (saved).Find (entry => entry.Id == MatroskaIds.Chapters).Position;
		var tracks = ReadSeeks (saved).Find (entry => entry.Id == MatroskaIds.Tracks).Position;
		Assert.IsTrue (info < chapters && chapters < tracks, $"Info {info}, Chapters {chapters}, Tracks {tracks}");
		Assert.IsTrue (MatroskaFile.Read (saved).File!.Chapters.Editions[0].IsOrdered);

		var plain = MatroskaFile.Read (original).File!;
		plain.Chapters.AddChapter (TimeSpan.Zero, TimeSpan.FromSeconds (1), "Plain");
		var plainSaved = Save (plain, original);
		Assert.IsTrue (ReadSeeks (plainSaved).Find (entry => entry.Id == MatroskaIds.Chapters).Position
			< ReadSeeks (plainSaved).Find (entry => entry.Id == MatroskaIds.Info).Position);
	}

	[TestMethod]
	public void SaveChapters_OrderedEditionWithoutASeekHead_GoesAfterInfo ()
	{
		var original = DocumentWithSegment (
			SegmentInfo ("NoSeek"),
			TracksElement (AudioTrackEntry (1, 22050)),
			Master (0x1F43B675, Element (0xA3, ClusterMarker)));
		var file = MatroskaFile.Read (original).File!;
		var edition = file.Chapters.AddEdition ();
		edition.IsOrdered = true;
		edition.AddChapter (TimeSpan.Zero, TimeSpan.FromSeconds (1), "Ordered");

		var saved = Save (file, original);

		var info = MarkerOffsetOf (saved, Nesting.EbmlId (MatroskaIds.Info));
		var chapters = MarkerOffsetOf (saved, Nesting.EbmlId (MatroskaIds.Chapters));
		var tracks = MarkerOffsetOf (saved, Nesting.EbmlId (MatroskaIds.Tracks));
		Assert.IsTrue (info < chapters && chapters < tracks, $"Info {info}, Chapters {chapters}, Tracks {tracks}");
		Assert.AreEqual (1, CountOf (saved, ClusterMarker));
	}

	[TestMethod]
	public void SaveChapters_WithATrackFlagAtItsStoredValue_SavesTheChapters ()
	{
		// Setting IsEnabled to the value already stored writes no flag, but the chapter edit still goes in.
		var original = DocumentWithSegment (
			SegmentInfo ("Same"),
			TracksElement (AudioTrackEntry (1, 22050)),
			ChaptersElement (EditionEntry (ChapterAtom (1, 0, Second, ChapterDisplay ("Old")))),
			Master (0x1F43B675, Element (0xA3, ClusterMarker)));
		var file = MatroskaFile.Read (original).File!;
		file.Tracks[0].IsEnabled = file.Tracks[0].IsEnabled;
		file.Chapters.Editions[0].Chapters[0].Title = "New";

		var saved = Save (file, original);

		var again = MatroskaFile.Read (saved).File!;
		Assert.AreEqual ("New", again.Chapters.Editions[0].Chapters[0].Title);
		Assert.IsTrue (again.Tracks[0].IsEnabled);
	}

	[TestMethod]
	public void SaveChapters_OrderedEditionWithTracksBeforeInfo_StaysBeforeTracks ()
	{
		// After Info would also be after Tracks here, so "before the first Tracks" wins and the
		// chapters go right after the SeekHead.
		var original = Layout (new[] { MatroskaIds.Tracks, MatroskaIds.Info, MatroskaIds.Cluster },
			(seekHead, positions) => Nesting.Concat (
				seekHead,
				TracksElement (AudioTrackEntry (1, 22050)),
				SegmentInfo ("Late info"),
				Master (0x1F43B675, Element (0xA3, ClusterMarker))));
		var file = MatroskaFile.Read (original).File!;
		var edition = file.Chapters.AddEdition ();
		edition.IsOrdered = true;
		edition.AddChapter (TimeSpan.Zero, TimeSpan.FromSeconds (1), "Ordered");

		var saved = Save (file, original);

		AssertSeeksPreserved (original, saved);
		var chapters = ReadSeeks (saved).Find (entry => entry.Id == MatroskaIds.Chapters).Position;
		var tracks = ReadSeeks (saved).Find (entry => entry.Id == MatroskaIds.Tracks).Position;
		Assert.IsTrue (IsElementAt (saved, chapters, MatroskaIds.Chapters));
		Assert.IsTrue (chapters < tracks, $"Chapters {chapters}, Tracks {tracks}");
	}
}
