// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Riff;
using TagLibSharp2.Tests.Core;

namespace TagLibSharp2.Tests.Riff;

/// <summary>
/// After a save over its source, a WAV or AVI object holds its RIFF INFO tag as a fresh read of the saved file does
/// (#300): the same character set and the same stored bytes for each field. So a later save from the object writes
/// exactly what a save from a fresh read of the file writes, given the same edit. A fresh read is the oracle: it knows
/// nothing of what the object did before. The grids run every format, CSET, kind of stored title, first edit, second
/// edit and save entry, and a seeded walk runs five saves of random edits over random lists, so no single case pins a
/// rule the others break.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class InfoSaveAfterSaveTests
{
	static readonly string[] Formats = ["wav", "avi"];
	static readonly ushort[] CodePages = [0, 1252, 932, 65001];
	static readonly string[] Titles = ["ascii", "legacy", "utf8-latin", "cjk", "padded"];
	static readonly string[] Edits = [
		"none", "title-plain", "title-cjk", "title-restore", "artist-cjk", "artist-cafe", "artist-old", "comment-cjk",
		"title-remove", "invalid-only"];

	// Every way to read an object and save it over its source: a path read (sync and async saves), a read through
	// MediaFile (WAV skips the data chunk), a read of the bytes (a span save for AVI), and a WAV read from a stream
	// with no samples.
	static readonly string[] Entries = ["path", "path-async", "media", "data", "data-async", "stream"];
	static readonly string[] TwoListEntries = ["path", "data", "media"];

	public static IEnumerable<object[]> Grid () =>
		from format in Formats
		from codePage in CodePages
		from title in Titles
		from entry in Entries
		where format == "wav" || entry != "stream"
		select new object[] { format, codePage, title, entry };

	// The title as stored, without its terminator, and the text a read gives back for it: ASCII; a legacy byte,
	// Windows-1252 é (0xE9), which is no UTF-8 and is read by guess under no CSET or a CSET this library does not decode
	// (932); UTF-8 é; UTF-8 text Windows-1252 cannot hold; and a value padded with extra NULs, whose bytes a save keeps.
	static (byte[] Bytes, string Text) Title (string kind) => kind switch {
		"ascii" => ([.. "Old"u8], "Old"),
		"legacy" => ([0x4F, 0x6C, 0xE9], "Olé"),
		"utf8-latin" => ([.. "Olé"u8], "Olé"),
		"cjk" => ([.. "日本語"u8], "日本語"),
		_ => ([.. "Old"u8, 0, 0], "Old"),
	};

	[TestMethod]
	[DynamicData (nameof (Grid))]
	public void SecondSave_FromTheObject_WritesWhatAFreshReadWrites (string format, ushort codePage, string title, string entry)
	{
		var (titleBytes, titleText) = Title (title);
		var original = Build (format, codePage, entry, ("INAM", titleBytes), ("IART", [.. "Old"u8]));

		var differ = EveryEditPair (first => second => HeldVsFresh (format, original, entry, titleText, first, second));

		Assert.IsEmpty (differ, string.Join ("\n", differ));
	}

	// A file with a second INFO list: a read takes a field the first list lacks from it (#300), so the object's tag is
	// not what one list holds.
	public static IEnumerable<object[]> TwoListGrid () =>
		from format in Formats
		from codePage in CodePages
		from entry in TwoListEntries
		select new object[] { format, codePage, entry };

	[TestMethod]
	[DynamicData (nameof (TwoListGrid))]
	public void SecondSave_OfAFileWithTwoLists_WritesWhatAFreshReadWrites (string format, ushort codePage, string entry)
	{
		byte[] original;
		if (format == "avi") {
			var builder = new AviTestBuilder { CharacterSet = codePage == 0 ? null : codePage };
			builder.InfoBytes.Add (("INAM", [0x4F, 0x6C, 0xE9, 0]));
			builder.InfoAfterMovi.Add (("IART", "Second"));
			builder.InfoAfterMovi.Add (("INAM", "Other"));
			original = builder.Build ();
		} else {
			original = TestBuilders.Riff.AppendChunk (
				Build ("wav", codePage, entry, ("INAM", [0x4F, 0x6C, 0xE9])),
				TestBuilders.Riff.Chunk ("LIST", TestBuilders.Riff.InfoData (("IART", "Second"), ("INAM", "Other"))));
		}

		var differ = EveryEditPair (first => second => HeldVsFresh (format, original, entry, "Olé", first, second));

		Assert.IsEmpty (differ, string.Join ("\n", differ));
	}

	// A save elsewhere leaves the object describing its source: it settles nothing, so its next save over the source
	// writes what an object that never saved elsewhere writes.
	public static IEnumerable<object[]> ElsewhereGrid () =>
		from format in Formats
		from codePage in CodePages
		from title in Titles
		select new object[] { format, codePage, title };

	[TestMethod]
	[DynamicData (nameof (ElsewhereGrid))]
	public void SaveElsewhere_ThenOverTheSource_WritesWhatOneSaveWrites (string format, ushort codePage, string title)
	{
		var (titleBytes, titleText) = Title (title);
		var original = Build (format, codePage, "path", ("INAM", titleBytes), ("IART", [.. "Old"u8]));

		var differ = EveryEditPair (first => second => ElsewhereVsOnce (format, original, titleText, first, second));

		Assert.IsEmpty (differ, string.Join ("\n", differ));
	}

	static string? ElsewhereVsOnce (string format, byte[] original, string titleText, string first, string second)
	{
		var name = "/a." + format;
		var files = new MockFileSystem ();
		files.AddFile (name, original);
		var saved = Read (format, files, name, "path");
		Edit (Info (saved), first, titleText);
		var elsewhere = Save (saved, files, "/other." + format, "path");
		Edit (Info (saved), second, titleText);
		var over = Save (saved, files, name, "path");

		var onceFiles = new MockFileSystem ();
		onceFiles.AddFile (name, original);
		var once = Read (format, onceFiles, name, "path");
		Edit (Info (once), first, titleText);
		Edit (Info (once), second, titleText);
		var onceResult = Save (once, onceFiles, name, "path");

		return elsewhere is null && over == onceResult
			&& (over is not null || files.ReadAllBytes (name).AsSpan ().SequenceEqual (onceFiles.ReadAllBytes (name)))
			? null
			: $"elsewhere '{elsewhere}', over '{over}', once '{onceResult}'";
	}

	// Five saves in a row over random lists, each of random edits: the object's save after each one writes what a fresh
	// read of the file before it writes. The edits go through the INFO tag, the file's Tag and its ID3v2 tag, and
	// replace the INFO tag (WAV) or set a field no list holds. The seed is in every failure, so a failing walk is
	// replayed as it ran.
	static readonly string[] WalkKinds = ["absent", "ascii", "legacy", "utf8-latin", "cjk", "padded", "c1"];
	static readonly string[] WalkValues = ["Plain", "東京", "Café", "Olé", "Ã©", "Old", "日本語", "\u0081x"];
	static readonly string[] WalkIds = ["INAM", "IART", "ICMT", "IENG"];
	static readonly ushort[] WalkCodePages = [0, 1252, 932, 65001, 28591];
	const int WalkSeeds = 100;
	const int WalkSteps = 5;

	public static IEnumerable<object[]> WalkGrid () =>
		from format in Formats
		from entry in Entries
		where entry != "stream"
		from codePage in WalkCodePages
		select new object[] { format, entry, codePage };

	[TestMethod]
	[DynamicData (nameof (WalkGrid))]
	public void FiveSaves_OfRandomEdits_EachWritesWhatAFreshReadWrites (string format, string entry, ushort codePage)
	{
		var differ = new List<string> ();
		for (var seed = 1; seed <= WalkSeeds; seed++) {
			if (Walk (format, entry, codePage, seed) is { } difference)
				differ.Add ($"seed {seed}: {difference}");
		}

		Assert.IsEmpty (differ, string.Join ("\n", differ));
	}

	static string? Walk (string format, string entry, ushort codePage, int seed)
	{
		var random = new Random (seed * 7919 + codePage);
		var fields = new List<(string Id, byte[] Value)> ();
		foreach (var id in WalkIds) {
			if (WalkBytes (WalkKinds[random.Next (WalkKinds.Length)]) is { } bytes)
				fields.Add ((id, bytes));
		}
		if (fields.Count == 0)
			fields.Add (("INAM", [.. "Old"u8]));

		var name = "/a." + format;
		var files = new MockFileSystem ();
		files.AddFile (name, Build (format, codePage, entry, [.. fields]));
		var held = Read (format, files, name, entry);
		for (var step = 1; step <= WalkSteps; step++) {
			int operation = random.Next (WalkOperations), field = random.Next (WalkIds.Length), value = random.Next (WalkValues.Length);
			var before = files.ReadAllBytes (name);
			WalkEdit (held, operation, field, value);
			var heldResult = Save (held, files, name, entry);

			var freshFiles = new MockFileSystem ();
			freshFiles.AddFile (name, before);
			var fresh = Read (format, freshFiles, name, entry);
			WalkEdit (fresh, operation, field, value);
			var freshResult = Save (fresh, freshFiles, name, entry);

			if (heldResult != freshResult
				|| (heldResult is null && !files.ReadAllBytes (name).AsSpan ().SequenceEqual (freshFiles.ReadAllBytes (name))))
				return $"step {step}: held cset {Cset (files.ReadAllBytes (name))} '{heldResult}', fresh cset {Cset (freshFiles.ReadAllBytes (name))} '{freshResult}'";
		}

		return null;
	}

	static byte[]? WalkBytes (string kind) => kind switch {
		"absent" => null,
		"c1" => [0x81, 0x78],
		_ => Title (kind).Bytes,
	};

	const int WalkOperations = 12;

	static void WalkEdit (object file, int operation, int field, int value)
	{
		switch (operation) {
			case 8:
				((IMediaFile)file).Tag!.Title = WalkValues[value];
				return;
			case 9:
				Info (file).SetField ("AB\u0100C", WalkValues[value]);
				return;
			case 10:
				if (file is WavFile wav)
					wav.InfoTag = null;
				else
					Info (file).Clear ();
				return;
			case 11:
				var id3 = file.GetType ().GetProperty ("Id3v2Tag")!;
				id3.SetValue (file, id3.GetValue (file) is null ? new TagLibSharp2.Id3.Id3v2.Id3v2Tag { Title = WalkValues[value] } : null);
				return;
		}

		var tag = Info (file);
		switch (operation) {
			case 0:
				break;
			case 1:
				tag.SetField (WalkIds[field], null);
				break;
			case 2:
				tag.Clear ();
				tag.SetField ("BAD", "日本語");
				break;
			case 3:
				tag.Clear ();
				break;
			default:
				tag.SetField ("BAD", null);
				tag.SetField (WalkIds[field], WalkValues[value]);
				break;
		}
	}

	public static IEnumerable<object[]> AssignedGrid () =>
		from codePage in CodePages
		from title in Titles
		from second in Edits
		select new object[] { codePage, title, second };

	// A WAV whose INFO tag the caller assigned, rather than the one the read parsed, settles the same way: after the save
	// over the source the next save from the object writes what a fresh read of the saved file writes.
	[TestMethod]
	[DynamicData (nameof (AssignedGrid))]
	public void AssignedNewTag_SecondSave_WritesWhatAFreshReadWrites (ushort codePage, string title, string second)
	{
		var (titleBytes, titleText) = Title (title);
		AssertAssignedSettles (
			Build ("wav", codePage, "path", ("INAM", titleBytes), ("ICMT", [.. "ascii"u8, 0, 0])),
			new RiffInfoTag { Title = titleText, Artist = "日本語" },
			second,
			titleText);
	}

	// The same with a tag read from another file, which already holds the bytes of its list: what each save wrote to the
	// file (a CSET 65001, the CSET kept, or none) is the file's to remember, whatever the tag needs. Three saves: the one
	// that writes the other file's tag, then two edits, each against a fresh read of the file before it.
	static readonly string[] OtherTitles = ["ascii", "cjk"];

	public static IEnumerable<object[]> OtherFileGrid () =>
		from codePage in CodePages
		from otherCodePage in CodePages
		from otherTitle in OtherTitles
		select new object[] { codePage, otherCodePage, otherTitle };

	[TestMethod]
	[DynamicData (nameof (OtherFileGrid))]
	public void TagFromAnotherFile_EverySaveAfter_WritesWhatAFreshReadWrites (ushort codePage, ushort otherCodePage, string otherTitle)
	{
		var original = Build ("wav", codePage, "path", ("INAM", [.. "Old"u8]));
		var other = Build ("wav", otherCodePage, "path", ("INAM", Title (otherTitle).Bytes));

		var differ = EveryEditPair (first => second => SavesAfterTheOtherTag (original, other, first, second));

		Assert.IsEmpty (differ, string.Join ("\n", differ));
	}

	static string? SavesAfterTheOtherTag (byte[] original, byte[] other, string first, string second)
	{
		var name = "/a.wav";
		var files = new MockFileSystem ();
		files.AddFile (name, original);
		files.AddFile ("/b.wav", other);
		var held = WavFile.ReadFromFile (name, files).File!;
		held.InfoTag = WavFile.ReadFromFile ("/b.wav", files).File!.InfoTag;
		if (Save (held, files, name, "path") is { } refused)
			return "the other tag's save: " + refused;

		foreach (var edit in new[] { first, second }) {
			var before = files.ReadAllBytes (name);
			Edit (Info (held), edit, "Old");
			var heldResult = Save (held, files, name, "path");

			var freshFiles = new MockFileSystem ();
			freshFiles.AddFile (name, before);
			var fresh = WavFile.ReadFromFile (name, freshFiles).File!;
			Edit (Info (fresh), edit, "Old");
			var freshResult = Save (fresh, freshFiles, name, "path");

			if (heldResult != freshResult
				|| (heldResult is null && !files.ReadAllBytes (name).AsSpan ().SequenceEqual (freshFiles.ReadAllBytes (name))))
				return $"{edit}: held cset {Cset (files.ReadAllBytes (name))} '{heldResult}', fresh cset {Cset (freshFiles.ReadAllBytes (name))} '{freshResult}'";
		}

		return null;
	}

	static void AssertAssignedSettles (byte[] original, RiffInfoTag tag, string second, string titleText)
	{
		var name = "/a.wav";
		var files = new MockFileSystem ();
		files.AddFile (name, original);
		var held = WavFile.ReadFromFile (name, files).File!;

		held.InfoTag = tag;
		Assert.IsNull (Save (held, files, name, "path"), "first save");
		var afterFirst = files.ReadAllBytes (name);
		Edit (Info (held), second, titleText);
		Assert.IsNull (Save (held, files, name, "path"), "second save");

		var freshFiles = new MockFileSystem ();
		freshFiles.AddFile (name, afterFirst);
		var fresh = WavFile.ReadFromFile (name, freshFiles).File!;
		Edit (Info (fresh), second, titleText);
		Assert.IsNull (Save (fresh, freshFiles, name, "path"), "fresh save");

		CollectionAssert.AreEqual (freshFiles.ReadAllBytes (name), files.ReadAllBytes (name), $"held cset {Cset (files.ReadAllBytes (name))}, fresh cset {Cset (freshFiles.ReadAllBytes (name))}");
	}

	// The tag the read parsed, replaced by another and saved, then assigned back: the file holds the other tag's list
	// now, so the parsed tag is a tag like any other, and its save writes what the same tag given to a fresh read of
	// the file writes.
	[TestMethod]
	[DataRow ((ushort)0)]
	[DataRow ((ushort)1252)]
	[DataRow ((ushort)932)]
	[DataRow ((ushort)65001)]
	public void ParsedTag_AssignedBackAfterAnotherWasSaved_WritesWhatAFreshReadGivenItWrites (ushort codePage)
	{
		var original = Build ("wav", codePage, "path", ("INAM", [0x4F, 0x6C, 0xE9]));
		var files = new MockFileSystem ();
		files.AddFile ("/a.wav", original);
		var held = WavFile.ReadFromFile ("/a.wav", files).File!;
		var parsed = held.InfoTag!;
		held.InfoTag = new RiffInfoTag { Title = "Plain" };
		Assert.IsNull (Save (held, files, "/a.wav", "path"), "first save");
		var afterFirst = files.ReadAllBytes ("/a.wav");
		held.InfoTag = parsed;
		parsed.Artist = "日本語";
		Assert.IsNull (Save (held, files, "/a.wav", "path"), "second save");

		// The same tag, read from the same original file, given to a fresh read of the file the first save wrote.
		var freshFiles = new MockFileSystem ();
		freshFiles.AddFile ("/a.wav", original);
		var same = WavFile.ReadFromFile ("/a.wav", freshFiles).File!.InfoTag!;
		same.Artist = "日本語";
		freshFiles.AddFile ("/a.wav", afterFirst);
		var fresh = WavFile.ReadFromFile ("/a.wav", freshFiles).File!;
		fresh.InfoTag = same;
		Assert.IsNull (Save (fresh, freshFiles, "/a.wav", "path"), "fresh save");

		CollectionAssert.AreEqual (freshFiles.ReadAllBytes ("/a.wav"), files.ReadAllBytes ("/a.wav"), $"held cset {Cset (files.ReadAllBytes ("/a.wav"))}, fresh cset {Cset (freshFiles.ReadAllBytes ("/a.wav"))}");
	}

	// The parsed tag, edited and saved, then replaced by no tag or by a tag no list holds and saved, then assigned back:
	// the file the second save wrote holds no list of it, so it is a tag like any other, and its save writes what the
	// same tag given to a fresh read of that file writes.
	static readonly string[] Betweens = ["none", "invalid-only", "other-tag"];

	public static IEnumerable<object[]> ParsedBackGrid () =>
		from codePage in CodePages from between in Betweens select new object[] { codePage, between };

	[TestMethod]
	[DynamicData (nameof (ParsedBackGrid))]
	public void ParsedTag_EditedSavedReplacedAndAssignedBack_WritesWhatAFreshReadGivenItWrites (ushort codePage, string between)
	{
		var files = new MockFileSystem ();
		files.AddFile ("/a.wav", Build ("wav", codePage, "path", ("INAM", [0x4F, 0x6C, 0xE9])));
		var held = WavFile.ReadFromFile ("/a.wav", files).File!;
		var parsed = held.InfoTag!;
		parsed.Artist = "日本語";
		Assert.IsNull (Save (held, files, "/a.wav", "path"), "first save");
		var afterFirst = files.ReadAllBytes ("/a.wav");
		held.InfoTag = Between (between);
		Assert.IsNull (Save (held, files, "/a.wav", "path"), "second save");
		var afterSecond = files.ReadAllBytes ("/a.wav");
		held.InfoTag = parsed;
		Assert.IsNull (Save (held, files, "/a.wav", "path"), "third save");

		// The same tag: what a read of the first save holds, as the parsed tag settled to it.
		var freshFiles = new MockFileSystem ();
		freshFiles.AddFile ("/a.wav", afterFirst);
		var same = WavFile.ReadFromFile ("/a.wav", freshFiles).File!.InfoTag!;
		freshFiles.AddFile ("/a.wav", afterSecond);
		var fresh = WavFile.ReadFromFile ("/a.wav", freshFiles).File!;
		fresh.InfoTag = same;
		Assert.IsNull (Save (fresh, freshFiles, "/a.wav", "path"), "fresh save");

		CollectionAssert.AreEqual (freshFiles.ReadAllBytes ("/a.wav"), files.ReadAllBytes ("/a.wav"), $"held cset {Cset (files.ReadAllBytes ("/a.wav"))}, fresh cset {Cset (freshFiles.ReadAllBytes ("/a.wav"))}");
	}

	static RiffInfoTag? Between (string between)
	{
		switch (between) {
			case "none":
				return null;
			case "invalid-only":
				var tag = new RiffInfoTag ();
				tag.SetField ("AB\u0100C", "日本語");
				return tag;
			default:
				return new RiffInfoTag { Title = "Plain" };
		}
	}

	// A field whose ID no list can hold is not written, so it is no field of the file: a WAV tag holding only such fields
	// is no list, as an empty one is, and the next value set through the file's Tag goes where a fresh read of the file
	// puts it (an ID3v2 tag, as the file holds no list).
	static readonly string[] UnwritableIds = ["BAD", "AB\u0100C"];

	public static IEnumerable<object[]> UnwritableOnlyGrid () =>
		from id in UnwritableIds from entry in TwoListEntries select new object[] { id, entry };

	[TestMethod]
	[DynamicData (nameof (UnwritableOnlyGrid))]
	public void WavTagOfOnlyUnwritableFields_ThenAValueThroughTheView_WritesWhatAFreshReadWrites (string id, string entry)
	{
		var original = Build ("wav", 0, entry, ("INAM", [.. "Old"u8]));
		var files = new MockFileSystem ();
		files.AddFile ("/a.wav", original);
		var held = (WavFile)Read ("wav", files, "/a.wav", entry);
		held.InfoTag!.Clear ();
		held.InfoTag.SetField (id, "日本語");
		Assert.IsNull (Save (held, files, "/a.wav", entry), "first save");
		var afterFirst = files.ReadAllBytes ("/a.wav");
		held.Tag!.Title = "New";
		Assert.IsNull (Save (held, files, "/a.wav", entry), "second save");

		var freshFiles = new MockFileSystem ();
		freshFiles.AddFile ("/a.wav", afterFirst);
		var fresh = (WavFile)Read ("wav", freshFiles, "/a.wav", entry);
		fresh.Tag!.Title = "New";
		Assert.IsNull (Save (fresh, freshFiles, "/a.wav", entry), "fresh save");

		CollectionAssert.AreEqual (freshFiles.ReadAllBytes ("/a.wav"), files.ReadAllBytes ("/a.wav"));
	}

	// A field no list holds is not written, so setting one is no edit of the list: the save writes the file as it was.
	public static IEnumerable<object[]> UnwritableSetGrid () =>
		from format in Formats from id in UnwritableIds select new object[] { format, id };

	[TestMethod]
	[DynamicData (nameof (UnwritableSetGrid))]
	public void SettingAFieldNoListHolds_SavesTheFileAsItWas (string format, string id)
	{
		var original = Build (format, 0, "path", ("INAM", [.. "Old"u8]), ("IART", [.. "Band"u8]));
		var files = new MockFileSystem ();
		files.AddFile ("/a." + format, original);
		var file = Read (format, files, "/a." + format, "path");
		Info (file).SetField (id, "日本語");

		Assert.IsNull (Save (file, files, "/a." + format, "path"));

		CollectionAssert.AreEqual (original, files.ReadAllBytes ("/a." + format));
	}

	// An AVI keeps its list where it is when a save does not change it. A field no list holds is no change, so after a
	// sequence that adds one between ID3v2 edits, each save writes what a fresh read of the file before it writes.
	public static IEnumerable<object[]> AviSequenceGrid () =>
		from codePage in CodePages from entry in TwoListEntries select new object[] { codePage, entry };

	[TestMethod]
	[DynamicData (nameof (AviSequenceGrid))]
	public void AviSequence_WithAFieldNoListHolds_EachSaveWritesWhatAFreshReadWrites (ushort codePage, string entry)
	{
		Action<AviFile>[] steps = [
			avi => avi.Id3v2Tag = new TagLibSharp2.Id3.Id3v2.Id3v2Tag { Title = "Olé" },
			avi => avi.InfoTag.SetField ("A\u0001BC", "日本語"),
			avi => avi.InfoTag.SetField ("AB\u0100C", "日本語"),
			avi => avi.Id3v2Tag = null,
		];
		var files = new MockFileSystem ();
		files.AddFile ("/a.avi", Build ("avi", codePage, entry, ("INAM", [.. "Old"u8])));
		var held = (AviFile)Read ("avi", files, "/a.avi", entry);
		for (var step = 0; step < steps.Length; step++) {
			var before = files.ReadAllBytes ("/a.avi");
			steps[step] (held);
			Assert.IsNull (Save (held, files, "/a.avi", entry), $"held save {step}");

			var freshFiles = new MockFileSystem ();
			freshFiles.AddFile ("/a.avi", before);
			var fresh = (AviFile)Read ("avi", freshFiles, "/a.avi", entry);
			steps[step] (fresh);
			Assert.IsNull (Save (fresh, freshFiles, "/a.avi", entry), $"fresh save {step}");
			CollectionAssert.AreEqual (freshFiles.ReadAllBytes ("/a.avi"), files.ReadAllBytes ("/a.avi"), $"step {step}");
		}
	}

	// A CSET chunk that declares code page 0 (the default, RIFF "CSET Chunk"), which the grids' "no CSET" rows do not
	// build: held and fresh agree over every edit pair, on WAV and AVI.
	public static IEnumerable<object[]> ZeroCodePageGrid () =>
		from format in Formats from title in Titles select new object[] { format, title };

	[TestMethod]
	[DynamicData (nameof (ZeroCodePageGrid))]
	public void CsetOfCodePageZero_SecondSave_WritesWhatAFreshReadWrites (string format, string title)
	{
		var (titleBytes, titleText) = Title (title);
		byte[] original;
		if (format == "avi") {
			var builder = new AviTestBuilder { CharacterSet = 0 };
			builder.InfoBytes.Add (("INAM", [.. titleBytes, 0]));
			builder.InfoBytes.Add (("IART", [.. "Old"u8, 0]));
			original = builder.Build ();
		} else {
			original = TestBuilders.Riff.AppendChunk (
				TestBuilders.Riff.AppendChunk (TestBuilders.Wav.CreateMinimal (soundBytes: 64), TestBuilders.Riff.Chunk ("CSET", new byte[8])),
				TestBuilders.Riff.Chunk ("LIST", TestBuilders.Riff.InfoData (("INAM", titleBytes), ("IART", [.. "Old"u8]))));
		}
		Assert.AreNotEqual (-1, original.AsSpan ().IndexOf ("CSET"u8), "the file declares a CSET");

		var differ = EveryEditPair (first => second => HeldVsFresh (format, original, "path", titleText, first, second));

		Assert.IsEmpty (differ, string.Join ("\n", differ));
	}

	// A save to another path settles nothing, and finding that out costs the ends of the two files, not both files whole:
	// a WAV writes its list at the end, so a copy of the same length differs from the source in its last chunk. The save
	// itself reads the samples once to copy them.
	[TestMethod]
	public void AssignedTag_SaveElsewhereOfTheSameLength_ReadsTheSamplesOnceAndTheEnds ()
	{
		var wav = TestBuilders.Wav.CreateMinimal (soundBytes: 4 * 1024 * 1024);
		var original = TestBuilders.Riff.AppendChunk (wav, TestBuilders.Riff.Chunk ("LIST", TestBuilders.Riff.InfoData (("INAM", "Old"u8.ToArray ()))));
		var files = new Kit.CountingFileSystem ();
		files.AddFile ("/a.wav", original);
		var file = WavFile.ReadFromFile ("/a.wav", files).File!;
		file.InfoTag = new RiffInfoTag { Title = "New" };
		var before = files.BytesRead;

		Assert.IsTrue (file.SaveToFile ("/b.wav", files).IsSuccess);

		Assert.HasCount (original.Length, files.Peek ("/b.wav")!);
		Assert.IsLessThanOrEqualTo (original.Length + 4L * TagLibSharp2.Core.StreamCopy.ChunkSize, files.BytesRead - before);
	}

	// A read takes any four bytes as a field's ID, so a save writes the field again, whatever the bytes: a stored field
	// is not lost, though its ID is no four-character code the custom-field API would take. It is a field like any other:
	// the list is written while it is the only field, and a value set on it the CSET cannot encode makes the list UTF-8.
	[TestMethod]
	[DataRow ("wav", "A\nBC", "none")]
	[DataRow ("wav", "AB\u00E9C", "none")]
	[DataRow ("wav", "A\nBC", "title")]
	[DataRow ("wav", "A\nBC", "remove-title")]
	[DataRow ("wav", "A\nBC", "value-cjk")]
	[DataRow ("wav", "A\0BC", "title")]
	[DataRow ("avi", "A\nBC", "none")]
	[DataRow ("avi", "AB\u00E9C", "title")]
	[DataRow ("avi", "A\nBC", "title")]
	[DataRow ("avi", "A\nBC", "remove-title")]
	[DataRow ("avi", "A\nBC", "value-cjk")]
	public void StoredFieldWithAnyFourByteId_IsKeptByASave (string format, string id, string edit)
	{
		var name = "/a." + format;
		var files = new MockFileSystem ();
		files.AddFile (name, Build (format, 1252, "path", (id, [.. "Hello"u8]), ("INAM", [.. "Title"u8])));
		var file = Read (format, files, name, "path");
		Assert.AreEqual ("Hello", Info (file).GetField (id), "the read");
		switch (edit) {
			case "title":
				Info (file).Title = "New";
				break;
			case "remove-title":
				Info (file).Title = null;
				break;
			case "value-cjk":
				Info (file).SetField (id, "日本語");
				break;
		}

		Assert.IsNull (Save (file, files, name, "path"));

		var again = Read (format, files, name, "path");
		Assert.AreEqual (edit == "value-cjk" ? "日本語" : "Hello", Info (again).GetField (id));
		Assert.AreEqual (edit switch { "title" => "New", "remove-title" => null, _ => "Title" }, Info (again).Title);
	}

	// What differs for each pair of a first and a second edit, none when every pair agrees.
	static List<string> EveryEditPair (Func<string, Func<string, string?>> compare)
	{
		var differ = new List<string> ();
		foreach (var first in Edits) {
			foreach (var second in Edits) {
				if (compare (first) (second) is { } difference)
					differ.Add ($"{first} then {second}: {difference}");
			}
		}
		return differ;
	}

	// The held object and a fresh read of the file its first save wrote, given the same second edit: null when the two
	// second saves agree (both refused alike, or the same bytes), else what differs.
	static string? HeldVsFresh (string format, byte[] original, string entry, string titleText, string first, string second)
	{
		var name = "/a." + format;
		var files = new MockFileSystem ();
		files.AddFile (name, original);
		var held = Read (format, files, name, entry);
		Edit (Info (held), first, titleText);
		if (Save (held, files, name, entry) is { } refused)
			return "first save: " + refused;
		var afterFirst = files.ReadAllBytes (name);
		Edit (Info (held), second, titleText);
		var heldResult = Save (held, files, name, entry);

		var freshFiles = new MockFileSystem ();
		freshFiles.AddFile (name, afterFirst);
		var fresh = Read (format, freshFiles, name, entry);
		Edit (Info (fresh), second, titleText);
		var freshResult = Save (fresh, freshFiles, name, entry);

		if (heldResult != freshResult)
			return $"held '{heldResult}', fresh '{freshResult}'";
		var heldBytes = files.ReadAllBytes (name);
		var freshBytes = freshFiles.ReadAllBytes (name);
		return heldResult is not null || heldBytes.AsSpan ().SequenceEqual (freshBytes)
			? null
			: $"held cset {Cset (heldBytes)} {heldBytes.Length} B, fresh cset {Cset (freshBytes)} {freshBytes.Length} B";
	}

	static void Edit (RiffInfoTag tag, string edit, string titleText)
	{
		switch (edit) {
			case "title-plain":
				tag.Title = "Plain";
				break;
			case "title-cjk":
				tag.Title = "東京";
				break;
			case "title-restore":
				tag.SetField ("BAD", null);
				tag.Title = titleText;
				break;
			case "artist-cjk":
				tag.Artist = "日本語";
				break;
			case "artist-cafe":
				tag.Artist = "Café";
				break;
			case "artist-old":
				tag.Artist = "Old";
				break;
			case "comment-cjk":
				tag.SetField ("ICMT", "漢字");
				break;
			case "title-remove":
				tag.Title = null;
				break;
			case "invalid-only":
				// A field whose ID is not four one-byte characters is not written, so the list holds none.
				tag.Clear ();
				tag.SetField ("BAD", "日本語");
				break;
		}
	}

	// The file with each field's bytes as given and one terminating NUL. A WAV for a stream read has no samples, which a
	// stream read with no path can save.
	static byte[] Build (string format, ushort codePage, string entry, params (string Id, byte[] Value)[] fields)
	{
		if (format == "avi") {
			var builder = new AviTestBuilder { CharacterSet = codePage == 0 ? null : codePage };
			foreach (var (id, value) in fields)
				builder.InfoBytes.Add ((id, [.. value, 0]));
			return builder.Build ();
		}

		var wav = TestBuilders.Wav.CreateMinimal (soundBytes: entry == "stream" ? 0 : 64);
		if (codePage != 0)
			wav = TestBuilders.Riff.AppendChunk (wav, TestBuilders.Riff.Chunk ("CSET", [(byte)codePage, (byte)(codePage >> 8), 0, 0, 0, 0, 0, 0]));
		return TestBuilders.Riff.AppendChunk (wav, TestBuilders.Riff.Chunk ("LIST", TestBuilders.Riff.InfoData (fields)));
	}

	static object Read (string format, MockFileSystem files, string name, string entry)
	{
		var file = entry switch {
			"media" => MediaFile.Read (name, files).File,
			"stream" => MediaFile.Read (new MemoryStream (files.ReadAllBytes (name), writable: false), name).File,
			"data" or "data-async" => format == "wav" ? WavFile.Read (files.ReadAllBytes (name)).File : AviFile.Read (files.ReadAllBytes (name)).File,
			_ => format == "wav" ? WavFile.ReadFromFile (name, files).File : (object?)AviFile.ReadFromFile (name, files).File,
		};
		Assert.IsNotNull (file, $"read of {name} ({entry})");
		return file;
	}

	static RiffInfoTag Info (object file) => file is WavFile wav ? (wav.InfoTag ??= new RiffInfoTag ()) : ((AviFile)file).InfoTag;

	// Null when the save succeeded, else its error. An AVI read of the bytes saves through the span save, given the file
	// it describes.
	static string? Save (object file, MockFileSystem files, string name, string entry)
	{
		var isAsync = entry.EndsWith ("async", StringComparison.Ordinal);
		var result = file switch {
			WavFile wav => isAsync ? wav.SaveToFileAsync (name, files).GetAwaiter ().GetResult () : wav.SaveToFile (name, files),
			AviFile avi when entry.StartsWith ("data", StringComparison.Ordinal) => isAsync
				? avi.SaveToFileAsync (name, (ReadOnlyMemory<byte>)files.ReadAllBytes (name), files).GetAwaiter ().GetResult ()
				: avi.SaveToFile (name, files.ReadAllBytes (name), files),
			AviFile avi => isAsync ? avi.SaveToFileAsync (name, files).GetAwaiter ().GetResult () : avi.SaveToFile (name, files),
			_ => throw new ArgumentException (file.GetType ().Name, nameof (file)),
		};
		return result.IsSuccess ? null : result.Error ?? "failed";
	}

	// The code page a CSET chunk declares, or "none".
	static string Cset (byte[] file)
	{
		var at = file.AsSpan ().IndexOf ("CSET"u8);
		return at < 0 || at + 10 > file.Length ? "none" : (file[at + 8] | file[at + 9] << 8).ToString (System.Globalization.CultureInfo.InvariantCulture);
	}
}
