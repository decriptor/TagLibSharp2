// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Reflection;
using TagLibSharp2.Core;
using TagLibSharp2.Matroska;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.Tests.Kit;
using static TagLibSharp2.Tests.TestBuilders.Matroska;

namespace TagLibSharp2.Tests.Matroska;

/// <summary>
/// A second save from the same object writes what a fresh read of the first save would write (#244). Every field
/// is set, saved over the source, then cleared and saved again, by each of the six saves; the file must be the one
/// a fresh object, read from the first save, writes with the same clear.
/// </summary>
public partial class MatroskaFileTests
{
	static readonly Dictionary<string, Func<byte[]>> SecondSaveShapes = new () {
		// ffmpeg: the title is the segment title, and the only Tag is the untargeted one with ENCODER.
		["segment title, untargeted Tag"] = () => SecondSaveFile (SegmentInfo (OldTitle), TagsElement (Untargeted ())),
		["explicit target 50 TITLE only"] = () => SecondSaveFile ([], TagsElement (TagElement (50, SimpleTag ("TITLE", OldAlbum)))),
		["untargeted Tag with a track UID"] = () => SecondSaveFile ([], TagsElement (Master (0x7373, Nesting.Concat (Master (0x63C0, UnsignedElement (0x63C5, 101)), SimpleTag ("TITLE", OldTitle))))),
		["no Tags"] = () => SecondSaveFile ([]),
		// Tags is identically recurring (RFC 8794 section 11.1.17): a read takes every copy.
		["two Tags elements"] = () => SecondSaveFile ([], TagsElement (Untargeted (SimpleTag ("TITLE", OldTitle))), TagsElement (TagElement (30, SimpleTag ("ARTIST", "Art")))),
		// A Tags element holding only an empty Tag: a read keeps it, and so does a save that leaves it empty.
		["Tags holding only an empty Tag"] = () => SecondSaveFile ([], TagsElement (Master (0x7373, Master (0x63C0, Array.Empty<byte> ())))),
		// Two of them: a set fills the first, and a clear after a save keeps the one the file still holds empty.
		["Tags holding two empty Tags"] = () => SecondSaveFile ([], TagsElement (Master (0x7373, Master (0x63C0, Array.Empty<byte> ())), Master (0x7373, Master (0x63C0, Array.Empty<byte> ())))),
		// RFC 9559 makes ChapterUID mandatory and not 0, but files without one exist. A WebM file's chapters are
		// always written from the model, not copied, so whatever a read sets up is written.
		["chapter with no ChapterUID"] = () => SecondSaveFileWith ("matroska", ChaptersElement (EditionEntry (AtomWithoutUid ("Old")))),
		["WebM, chapter with a ChapterUID"] = () => SecondSaveFileWith ("webm", ChaptersElement (EditionEntry (ChapterAtom (1, 0, Second, ChapterDisplay ("Old")))), TagsElement (Untargeted (SimpleTag ("TITLE", OldTitle)))),
		["WebM, chapter with no ChapterUID"] = () => SecondSaveFileWith ("webm", ChaptersElement (EditionEntry (AtomWithoutUid ("Old"))), TagsElement (Untargeted (SimpleTag ("TITLE", OldTitle)))),
		["WebM, chapter with ChapterUID 0"] = () => SecondSaveFileWith ("webm", ChaptersElement (EditionEntry (Master (0xB6, Nesting.Concat (UnsignedElement (0x73C4, 0), UnsignedElement (0x91, 0), UnsignedElement (0x92, Second), ChapterDisplay ("Old")))))),
		["WebM, a nested chapter with no ChapterUID"] = () => SecondSaveFileWith ("webm", ChaptersElement (EditionEntry (ChapterAtom (1, 0, Second, ChapterDisplay ("Old"), AtomWithoutUid ("Inner"))))),
		// ffmpeg writes EditionEntry and ChapterAtom with 8-byte sizes, which a rewrite of either does not keep.
		["ffmpeg's chapters, 8-byte sizes"] = () => SecondSaveFileWith ("matroska", ChaptersElement (Nesting.EbmlElement (0x45B9, Nesting.Concat (
			UnsignedElement (0x45BC, 0x1234), Nesting.EbmlElement (0xB6, Nesting.Concat (UnsignedElement (0x73C4, 1), UnsignedElement (0x91, 0), UnsignedElement (0x92, Second), ChapterDisplay ("Old"))))))),
		["WebM, ffmpeg's chapters, 8-byte sizes"] = () => SecondSaveFileWith ("webm", ChaptersElement (Nesting.EbmlElement (0x45B9, Nesting.EbmlElement (0xB6, Nesting.Concat (
			UnsignedElement (0x73C4, 1), UnsignedElement (0x91, 0), UnsignedElement (0x92, Second), ChapterDisplay ("Old")))))),
		["an EditionUID of 0"] = () => SecondSaveFileWith ("matroska", ChaptersElement (EditionEntry (UnsignedElement (0x45BC, 0), ChapterAtom (1, 0, Second, ChapterDisplay ("Old"))))),
		// An album TITLE, then ffmpeg's untargeted Tag: a new album goes in the explicit Tag.
		["explicit target 50 TITLE, then an untargeted Tag"] = () => SecondSaveFile ([], TagsElement (TagElement (50, SimpleTag ("TITLE", OldAlbum)), Untargeted ())),
		["an empty Tag, then an untargeted TITLE"] = () => SecondSaveFile ([], TagsElement (Master (0x7373, Master (0x63C0, Array.Empty<byte> ())), Untargeted (SimpleTag ("TITLE", OldTitle)))),
	};

	static byte[] SecondSaveFile (byte[] info, params byte[][] tags) =>
		SecondSaveFileWith ("matroska", ChaptersElement (EditionEntry (ChapterAtom (1, 0, Second, ChapterDisplay ("Old")))), [info, .. tags]);

	static byte[] SecondSaveFileWith (string docType, byte[] chapters, params byte[][] infoAndTags) => Document (Master (0x18538067, Nesting.Concat (
		infoAndTags.Length > 0 ? infoAndTags[0] : [],
		TracksElement (AudioTrackEntry (1, 44100)),
		chapters,
		Nesting.Concat ([.. infoAndTags.Skip (1)]),
		Master (0x1F43B675, new byte[] { 1 }))), docType);

	static byte[] AtomWithoutUid (string title) => Master (0xB6, Nesting.Concat (UnsignedElement (0x91, 0), UnsignedElement (0x92, Second), ChapterDisplay (title)));

	// The tag properties a caller can set, each given a value of its type; an edit sets it, then clears it.
	static readonly PropertyInfo[] SettableTagProperties = [.. typeof (MatroskaTag)
		.GetProperties (BindingFlags.Public | BindingFlags.Instance)
		.Where (p => p.CanWrite && p.SetMethod!.IsPublic && p.GetIndexParameters ().Length == 0 && SetValueFor (p.PropertyType) is not null)
		.OrderBy (p => p.Name, StringComparer.Ordinal)];

	static object? SetValueFor (Type type) =>
		type == typeof (string) ? "Set value"
		: type == typeof (string[]) ? new[] { "Set value" }
		: type == typeof (uint?) ? 7u
		: type == typeof (int?) ? 7
		: type == typeof (double?) ? 0.5
		: type == typeof (bool) ? true
		: null;

	static object? SetAgainValueFor (Type type) =>
		type == typeof (string) ? "Again"
		: type == typeof (string[]) ? new[] { "Again" }
		: type == typeof (uint?) ? 9u
		: type == typeof (int?) ? 9
		: type == typeof (double?) ? 0.25
		: true;

	// Each edit: the set, the clear, what the file reads after the clear (null: what the original reads after the clear
	// alone), and a set after that.
	static readonly Dictionary<string, (Action<MatroskaFile> Set, Action<MatroskaFile> Clear, Action<MatroskaFile>? Check, Action<MatroskaFile> SetAgain)> SecondSaveEdits = BuildSecondSaveEdits ();

	static Dictionary<string, (Action<MatroskaFile>, Action<MatroskaFile>, Action<MatroskaFile>?, Action<MatroskaFile>)> BuildSecondSaveEdits ()
	{
		var edits = new Dictionary<string, (Action<MatroskaFile>, Action<MatroskaFile>, Action<MatroskaFile>?, Action<MatroskaFile>)> {
			["chapter title, then back"] = (
				f => f.Chapters.Editions[0].Chapters[0].Title = "New",
				f => f.Chapters.Editions[0].Chapters[0].Title = "Old",
				f => Assert.AreEqual ("Old", f.Chapters.Editions[0].Chapters[0].Title),
				f => f.Chapters.Editions[0].Chapters[0].Title = "Again"),
			["chapter added, then removed"] = (
				// A new chapter or edition draws a random UID; the oracle's must be the same one, so the edits give it.
				f => f.Chapters.Editions[0].AddChapter (TimeSpan.FromSeconds (2), TimeSpan.FromSeconds (3), "Added").Uid = 0x7701,
				f => f.Chapters.Editions[0].Chapters.RemoveAt (1),
				f => Assert.AreEqual (1, f.Chapters.Editions[0].Chapters.Count),
				f => f.Chapters.Editions[0].AddChapter (TimeSpan.FromSeconds (2), TimeSpan.FromSeconds (3), "Again").Uid = 0x7702),
			["edition added, then removed"] = (
				f => AddEdition (f, 0x8801, "Other"),
				f => f.Chapters.RemoveEdition (f.Chapters.Editions[1]),
				f => Assert.AreEqual (1, f.Chapters.Editions.Count),
				f => AddEdition (f, 0x8802, "Again")),
			["picture, then none"] = (
				f => f.Tag.Pictures = [new TestPicture ("image/jpeg", PictureType.FrontCover, "", Jpeg)],
				f => f.Tag.Pictures = [],
				f => Assert.AreEqual (0, f.Tag.Pictures.Length),
				f => f.Tag.Pictures = [new TestPicture ("image/jpeg", PictureType.FrontCover, "", Jpeg)]),
			["track disabled, then enabled"] = (
				f => f.Tracks[0].IsEnabled = false,
				f => f.Tracks[0].IsEnabled = true,
				f => Assert.IsTrue (f.Tracks[0].IsEnabled),
				f => f.Tracks[0].IsEnabled = false),
		};
		foreach (var property in SettableTagProperties) {
			var value = SetValueFor (property.PropertyType);
			var again = SetAgainValueFor (property.PropertyType);
			edits[property.Name] = (
				f => property.SetValue (f.Tag, value),
				// A clear sets a flag to false and the rest to null.
				f => property.SetValue (f.Tag, property.PropertyType == typeof (bool) ? false : null),
				null,
				f => property.SetValue (f.Tag, again));
		}

		return edits;
	}

	static void AddEdition (MatroskaFile file, ulong uid, string title)
	{
		var edition = file.Chapters.AddEdition ();
		edition.Uid = uid;
		edition.AddChapter (TimeSpan.Zero, TimeSpan.FromSeconds (1), title).Uid = uid + 1;
	}

	// Each chapter of the fresh object that has no UID takes the one the object's chapter in its place has.
	static void ShareDrawnUids (MatroskaChapters from, MatroskaChapters to)
	{
		for (var e = 0; e < Math.Min (from.Editions.Count, to.Editions.Count); e++)
			ShareDrawnUids (from.Editions[e].Chapters, to.Editions[e].Chapters);
	}

	static void ShareDrawnUids (IList<MatroskaChapter> from, IList<MatroskaChapter> to)
	{
		for (var c = 0; c < Math.Min (from.Count, to.Count); c++) {
			if (to[c].Uid == 0 && from[c].Uid != 0)
				to[c].Uid = from[c].Uid;
			ShareDrawnUids (from[c].Chapters, to[c].Chapters);
		}
	}

	static string Describe (object? value) => value is string[] values ? $"[{string.Join (", ", values)}]" : value?.ToString () ?? "null";

	public static IEnumerable<object[]> SecondSaveCases () =>
		from shape in SecondSaveShapes.Keys
		from edit in SecondSaveEdits.Keys
		select new object[] { shape, edit };

	// Pictures have an edit of their own below.
	static readonly string[] Unswept = ["Pictures: IPicture[]"];

	[TestMethod]
	public void SecondSave_SweepsEveryTagFieldOfEveryType ()
	{
		// A property of a type the sweep has no value for would drop out of it silently.
		var unswept = typeof (MatroskaTag)
			.GetProperties (BindingFlags.Public | BindingFlags.Instance)
			.Where (p => p.CanWrite && p.SetMethod!.IsPublic && SetValueFor (p.PropertyType) is null)
			.Select (p => $"{p.Name}: {p.PropertyType.Name}")
			.OrderBy (n => n, StringComparer.Ordinal)
			.ToArray ();
		CollectionAssert.AreEqual (Unswept, unswept, string.Join (", ", unswept));
		Assert.IsTrue (SettableTagProperties.Length > 40, $"{SettableTagProperties.Length} properties");
	}

	// Set, save, clear, save, set again, save, on one object, each save over the source. Every save writes what a fresh
	// object writes: one read from the file the save before left, given the same edits since that save, saved the same
	// way, byte for byte (#244). After the clear, the value read is the one the original reads after the clear alone.
	[TestMethod]
	[DynamicData (nameof (SecondSaveCases))]
	public async Task SecondSave_EverySaveWritesWhatAFreshReadWrites (string shape, string edit)
	{
		var (set, clear, check, setAgain) = SecondSaveEdits[edit];
		var original = SecondSaveShapes[shape] ();
		var property = SettableTagProperties.FirstOrDefault (p => p.Name == edit);
		Action<MatroskaFile>[] steps = [set, clear, setAgain];
		foreach (var save in MatroskaSaves) {
			var fs = new MockFileSystem ();
			fs.AddFile ("/in.mka", original);
			var file = (MatroskaFile)MediaFile.Read ("/in.mka", fs).File!;
			for (var step = 0; step < steps.Length; step++) {
				var before = fs.ReadAllBytes ("/in.mka");
				steps[step] (file);
				var result = await SaveOverSource (file, save, fs);
				var written = fs.ReadAllBytes ("/in.mka");

				var oracleFs = new MockFileSystem ();
				oracleFs.AddFile ("/in.mka", before);
				var fresh = (MatroskaFile)MediaFile.Read ("/in.mka", oracleFs).File!;
				steps[step] (fresh);
				// A chapter written without a UID draws one; the fresh object takes the one this save drew.
				ShareDrawnUids (file.Chapters, fresh.Chapters);
				var expected = await SaveOverSource (fresh, save, oracleFs);
				var label = $"{shape} / {edit} / {save} / save {step + 1}";
				Assert.AreEqual (expected.IsSuccess, result.IsSuccess, $"{label}: {result.Error} | {expected.Error}");
				var oracleBytes = oracleFs.ReadAllBytes ("/in.mka");
				// An added picture's attachment draws a random FileUID (RFC 9559 section 5.1.6.1.5) of any width, which a
				// fresh object cannot share: those files are compared by every value read, pictures included.
				if (edit == "picture, then none" && step != 1)
					Assert.AreEqual (Facts.Of (MatroskaFile.Read (oracleBytes).File!, withoutPictures: false), Facts.Of (MatroskaFile.Read (written).File!, withoutPictures: false), label);
				else
					CollectionAssert.AreEqual (oracleBytes, written, label);
				// WebM has no attachments: a picture is refused, by every save alike, and the file is left as it was.
				if (!result.IsSuccess) {
					Assert.IsTrue (file.Chapters.IsWebM && edit == "picture, then none", $"{label}: {result.Error}");
					CollectionAssert.AreEqual (before, written, label);
					break;
				}

				if (step != 1)
					continue;
				var back = MatroskaFile.Read (written).File!;
				if (check is not null) {
					check (back);
					continue;
				}

				// The value the original file reads after the clear alone, saved the same way.
				var aloneFs = new MockFileSystem ();
				aloneFs.AddFile ("/in.mka", original);
				var alone = (MatroskaFile)MediaFile.Read ("/in.mka", aloneFs).File!;
				clear (alone);
				Assert.IsTrue ((await SaveOverSource (alone, save, aloneFs)).IsSuccess, label);
				var clearedAlone = MatroskaFile.Read (aloneFs.ReadAllBytes ("/in.mka")).File!;
				Assert.AreEqual (Describe (property!.GetValue (clearedAlone.Tag)), Describe (property.GetValue (back.Tag)), label);
			}
		}
	}

	public static IEnumerable<object[]> SaveEntryCases () => MatroskaSaves.Select (save => new object[] { save });

	// A save that fails leaves the object as it was (#244). A chapter read without a ChapterUID that ends before it
	// starts is renamed: the save is refused (RFC 9559 section 20.2.2). Set back, it is the file's chapter again, so a
	// save leaves the file as it was. A UID drawn for the refused save is no part of the object.
	[TestMethod]
	[DynamicData (nameof (SaveEntryCases))]
	public async Task SecondSave_AfterAFailedSave_AnEditSetBackLeavesTheFile (string save)
	{
		foreach (var docType in new[] { "webm", "matroska" }) {
			var original = SecondSaveFileWith (docType, ChaptersElement (EditionEntry (Master (0xB6, Nesting.Concat (UnsignedElement (0x91, Second), UnsignedElement (0x92, 0), ChapterDisplay ("Old"))))));
			var fs = new MockFileSystem ();
			fs.AddFile ("/in.mka", original);
			var file = (MatroskaFile)MediaFile.Read ("/in.mka", fs).File!;
			var chapter = file.Chapters.Editions[0].Chapters[0];
			chapter.Title = "Renamed";

			var refused = await SaveOverSource (file, save, fs);

			Assert.IsFalse (refused.IsSuccess, $"{docType} {save}");
			StringAssert.Contains (refused.Error, "ends before it starts", $"{docType} {save}");
			Assert.AreEqual (0UL, chapter.Uid, $"{docType} {save}: no UID was given");
			chapter.Title = "Old";
			var saved = await SaveOverSource (file, save, fs);
			Assert.IsTrue (saved.IsSuccess, $"{docType} {save}: {saved.Error}");
			CollectionAssert.AreEqual (original, fs.ReadAllBytes ("/in.mka"), $"{docType} {save}");
		}
	}

	// A save elsewhere leaves the source, and so what the object holds for it: an edit saved elsewhere and set back
	// leaves the source as it was, as a fresh read of it would.
	[TestMethod]
	[DynamicData (nameof (SaveEntryCases))]
	public async Task SecondSave_AfterASaveElsewhere_AnEditSetBackLeavesTheSource (string save)
	{
		foreach (var shape in new[] { "chapter with no ChapterUID", "WebM, chapter with no ChapterUID", "WebM, chapter with ChapterUID 0", "segment title, untargeted Tag" }) {
			var original = SecondSaveShapes[shape] ();
			var fs = new MockFileSystem ();
			fs.AddFile ("/in.mka", original);
			var file = (MatroskaFile)MediaFile.Read ("/in.mka", fs).File!;
			var chapter = file.Chapters.Editions[0].Chapters[0];
			chapter.Title = "Renamed";
			file.Tag.Album = "Elsewhere";
			Assert.IsTrue ((await SaveElsewhere (file, save, fs)).IsSuccess, $"{shape} {save}");

			chapter.Title = "Old";
			file.Tag.Album = null;
			Assert.IsTrue ((await SaveOverSource (file, save, fs)).IsSuccess, $"{shape} {save}");

			CollectionAssert.AreEqual (original, fs.ReadAllBytes ("/in.mka"), $"{shape} {save}");
			Assert.AreEqual (MatroskaFile.Read (original).File!.Chapters.Editions[0].Chapters[0].Uid, chapter.Uid, $"{shape} {save}");
		}
	}

	// After a save over the source nothing is pending, as on a fresh read of the saved file: no chapter, segment title
	// or picture edit is left to write.
	[TestMethod]
	[DynamicData (nameof (SaveEntryCases))]
	public async Task SecondSave_AfterASaveOverTheSource_NothingIsPending (string save)
	{
		var original = SecondSaveShapes["segment title, untargeted Tag"] ();
		var fs = new MockFileSystem ();
		fs.AddFile ("/in.mka", original);
		var file = (MatroskaFile)MediaFile.Read ("/in.mka", fs).File!;
		file.Tag.Title = "New";
		file.Tag.Pictures = [new TestPicture ("image/jpeg", PictureType.FrontCover, "", Jpeg)];
		file.Chapters.Editions[0].AddChapter (TimeSpan.FromSeconds (2), TimeSpan.FromSeconds (3), "Added");
		AddEdition (file, 0x8801, "Other");

		Assert.IsTrue ((await SaveOverSource (file, save, fs)).IsSuccess, save);

		Assert.IsFalse (file.Chapters.IsModified, $"{save}: chapters");
		Assert.IsFalse (file.Tag.SegmentTitleChanged, $"{save}: segment title");
		Assert.IsFalse (file.Tag.PicturesChanged, $"{save}: pictures");
	}

	// The same after Clear: the save wrote the chapters left (none, or one edition added after the clear), and a clear
	// of a file now without chapters is no edit, as on a fresh read of it.
	[TestMethod]
	[DynamicData (nameof (SaveEntryCases))]
	public async Task SecondSave_AfterAChaptersClearIsSaved_NothingIsPending (string save)
	{
		foreach (var refill in new[] { false, true }) {
			var fs = new MockFileSystem ();
			fs.AddFile ("/in.mka", SecondSaveShapes["no Tags"] ());
			var file = (MatroskaFile)MediaFile.Read ("/in.mka", fs).File!;
			file.Chapters.Clear ();
			if (refill)
				AddEdition (file, 0x8801, "Other");
			Assert.IsTrue ((await SaveOverSource (file, save, fs)).IsSuccess, save);
			Assert.IsFalse (file.Chapters.IsModified, $"{save}, refilled {refill}: after the save");
			if (refill)
				continue;
			file.Chapters.Clear ();
			Assert.IsFalse (file.Chapters.IsModified, $"{save}: a clear of no chapters");
		}
	}

	// An edition emptied and saved is in no file: a chapter put back in it, the same object, is written as a fresh object
	// writes a new edition and chapter with those values, not as the bytes it was first read with (ffmpeg's sizes).
	[TestMethod]
	[DynamicData (nameof (SaveEntryCases))]
	public async Task SecondSave_AnEditionEmptiedAndSaved_IsWrittenAsNewWhenFilledAgain (string save)
	{
		var original = SecondSaveShapes["ffmpeg's chapters, 8-byte sizes"] ();
		var fs = new MockFileSystem ();
		fs.AddFile ("/in.mka", original);
		var file = (MatroskaFile)MediaFile.Read ("/in.mka", fs).File!;
		var edition = file.Chapters.Editions[0];
		var chapter = edition.Chapters[0];
		edition.Chapters.Clear ();
		Assert.IsTrue ((await SaveOverSource (file, save, fs)).IsSuccess, save);
		var before = fs.ReadAllBytes ("/in.mka");
		edition.Chapters.Add (chapter);
		Assert.IsTrue ((await SaveOverSource (file, save, fs)).IsSuccess, save);

		var oracleFs = new MockFileSystem ();
		oracleFs.AddFile ("/in.mka", before);
		var fresh = (MatroskaFile)MediaFile.Read ("/in.mka", oracleFs).File!;
		var again = fresh.Chapters.AddEdition ();
		again.Uid = edition.Uid;
		again.AddChapter (chapter.Start, chapter.End, chapter.Title).Uid = chapter.Uid;
		Assert.IsTrue ((await SaveOverSource (fresh, save, oracleFs)).IsSuccess, save);
		CollectionAssert.AreEqual (oracleFs.ReadAllBytes ("/in.mka"), fs.ReadAllBytes ("/in.mka"), save);
	}

	// A file with its picture after the last Cluster, as a save writes one, for the edits a save elsewhere must not settle
	// (review 12, B1). A new picture's attachment then has the same size as the old one.
	static byte[] PendingEditFile ()
	{
		var bare = Document (Master (0x18538067, Nesting.Concat (
			TracksElement (AudioTrackEntry (1, 44100)),
			ChaptersElement (EditionEntry (ChapterAtom (1, 0, Second, ChapterDisplay ("Old")))),
			TagsElement (Untargeted (SimpleTag ("TITLE", OldTitle))),
			Master (0x1F43B675, new byte[] { 1 }))));
		var file = MatroskaFile.Read (bare).File!;
		file.Tag.Pictures = [new TestPicture ("image/png", PictureType.FrontCover, "Desc", Png)];
		return file.Render (bare).ToArray ();
	}

	static byte[] FlippedPng ()
	{
		var data = (byte[])Png.Clone ();
		data[^1] ^= 0xFF;
		data[^2] ^= 0xFF;
		return data;
	}

	// Each pending edit, alone and all together. The picture edits keep every size, so neither the file's length nor
	// the other elements can tell a save elsewhere from a save over the source.
	static readonly Dictionary<string, Action<MatroskaFile>> PendingEdits = new () {
		["picture data, same size"] = f => f.Tag.Pictures = [new TestPicture ("image/png", PictureType.FrontCover, "Desc", FlippedPng ())],
		["picture media type, same size"] = f => f.Tag.Pictures = [new TestPicture ("image/bmp", PictureType.FrontCover, "Desc", Png)],
		["picture description, same size"] = f => f.Tag.Pictures = [new TestPicture ("image/png", PictureType.FrontCover, "Dscr", Png)],
		["title, same size"] = f => f.Tag.Title = NewTitle,
		["chapter title, same size"] = f => f.Chapters.Editions[0].Chapters[0].Title = "New",
		["track flag"] = f => f.Tracks[0].IsEnabled = false,
		["all of them"] = f => {
			f.Tag.Pictures = [new TestPicture ("image/png", PictureType.FrontCover, "Dscr", FlippedPng ())];
			f.Tag.Title = NewTitle;
			f.Chapters.Editions[0].Chapters[0].Title = "New";
			f.Tracks[0].IsEnabled = false;
		},
	};

	// A picture's new attachment draws a FileUID 8 bytes wide, so a new picture of the same size as the old one gives an
	// attachment of the same size (#244).
	[TestMethod]
	public void NewPictureAttachments_HaveFileUidsEightBytesWide ()
	{
		for (var i = 0; i < 64; i++) {
			var bytes = PendingEditFile ();
			var at = bytes.AsSpan ().IndexOf (FileUidId);
			Assert.IsTrue (at >= 0, "a FileUID");
			Assert.IsTrue (EbmlReader.TryRead (bytes, at, bytes.Length, out var uid), "a FileUID");
			Assert.AreEqual (8L, uid.DataLength);
			Assert.IsTrue (EbmlReader.ReadUInt (bytes.AsSpan (uid.DataOffset, 8)) >= 1UL << 63);
		}
	}

	static readonly byte[] FileUidId = [0x46, 0xAE];

	// Each edit's way back to the file's values.
	static readonly Action<MatroskaFile> SetBackPicture = f => f.Tag.Pictures = [new TestPicture ("image/png", PictureType.FrontCover, "Desc", Png)];

	static readonly Dictionary<string, Action<MatroskaFile>> PendingEditsSetBack = new () {
		["picture data, same size"] = SetBackPicture,
		["picture media type, same size"] = SetBackPicture,
		["picture description, same size"] = SetBackPicture,
		["title, same size"] = f => f.Tag.Title = OldTitle,
		["chapter title, same size"] = f => f.Chapters.Editions[0].Chapters[0].Title = "Old",
		["track flag"] = f => f.Tracks[0].IsEnabled = true,
		["all of them"] = f => {
			SetBackPicture (f);
			f.Tag.Title = OldTitle;
			f.Chapters.Editions[0].Chapters[0].Title = "Old";
			f.Tracks[0].IsEnabled = true;
		},
	};

	// The other way round: an edit saved elsewhere and set back leaves the source as it was, as a fresh read of it would.
	[TestMethod]
	[DynamicData (nameof (PendingEditCases))]
	public async Task SecondSave_AnEditSavedElsewhereAndSetBack_LeavesTheSource (string edit, string save)
	{
		var original = PendingEditFile ();
		var fs = new MockFileSystem ();
		fs.AddFile ("/in.mka", original);
		var file = (MatroskaFile)MediaFile.Read ("/in.mka", fs).File!;
		PendingEdits[edit] (file);
		Assert.IsTrue ((await SaveElsewhere (file, save, fs)).IsSuccess, save);
		PendingEditsSetBack[edit] (file);

		Assert.IsTrue ((await SaveOverSource (file, save, fs)).IsSuccess, save);

		CollectionAssert.AreEqual (original, fs.ReadAllBytes ("/in.mka"), $"{edit} / {save}");
	}

	public static IEnumerable<object[]> PendingEditCases () =>
		from edit in PendingEdits.Keys
		from save in MatroskaSaves
		select new object[] { edit, save };

	// An edit saved elsewhere is still pending for the source: a save over it writes it, as a fresh object given the same
	// edit writes it. A save elsewhere settles nothing in the object, whatever it wrote matching the source.
	[TestMethod]
	[DynamicData (nameof (PendingEditCases))]
	public async Task SecondSave_AnEditSavedElsewhere_IsWrittenOverTheSource (string edit, string save)
	{
		var original = PendingEditFile ();
		var fs = new MockFileSystem ();
		fs.AddFile ("/in.mka", original);
		var file = (MatroskaFile)MediaFile.Read ("/in.mka", fs).File!;
		PendingEdits[edit] (file);
		Assert.IsTrue ((await SaveElsewhere (file, save, fs)).IsSuccess, save);
		CollectionAssert.AreEqual (original, fs.ReadAllBytes ("/in.mka"), $"{save}: a save elsewhere leaves the source");

		Assert.IsTrue ((await SaveOverSource (file, save, fs)).IsSuccess, save);

		var oracleFs = new MockFileSystem ();
		oracleFs.AddFile ("/in.mka", original);
		var fresh = (MatroskaFile)MediaFile.Read ("/in.mka", oracleFs).File!;
		PendingEdits[edit] (fresh);
		Assert.IsTrue ((await SaveOverSource (fresh, save, oracleFs)).IsSuccess, save);
		var written = MatroskaFile.Read (fs.ReadAllBytes ("/in.mka")).File!;
		Assert.AreEqual (Facts.Of (MatroskaFile.Read (oracleFs.ReadAllBytes ("/in.mka")).File!, withoutPictures: false), Facts.Of (written, withoutPictures: false), $"{edit} / {save}");
		Assert.AreNotEqual (Facts.Of (MatroskaFile.Read (original).File!, withoutPictures: false), Facts.Of (written, withoutPictures: false), $"{edit} / {save}: the edit is in the source");
	}

	// Each of the six saves, to another path: the span saves are given the source's bytes.
	static async Task<FileWriteResult> SaveElsewhere (MatroskaFile file, string save, MockFileSystem fs) => save switch {
		"span-sync" => file.SaveToFile ("/out.mka", fs.ReadAllBytes ("/in.mka"), fs),
		"span-async" => await file.SaveToFileAsync ("/out.mka", fs.ReadAllBytes ("/in.mka"), fs),
		"async-path" or "async-in-place" => await file.SaveToFileAsync ("/out.mka", fs),
		_ => file.SaveToFile ("/out.mka", fs),
	};

	// A save with no edit leaves every shape as it was, on each of the six saves, a second save included: the tags and
	// chapters are compared with the ones in the bytes rewritten, every Tags element of them.
	[TestMethod]
	[DynamicData (nameof (SecondSaveShapeCases))]
	public async Task SecondSave_NoEdit_LeavesTheFileAsItWas (string shape)
	{
		var original = SecondSaveShapes[shape] ();
		foreach (var save in MatroskaSaves) {
			var fs = new MockFileSystem ();
			fs.AddFile ("/in.mka", original);
			var file = (MatroskaFile)MediaFile.Read ("/in.mka", fs).File!;
			Assert.IsTrue ((await SaveOverSource (file, save, fs)).IsSuccess, save);
			Assert.IsTrue ((await SaveOverSource (file, save, fs)).IsSuccess, save);
			CollectionAssert.AreEqual (original, fs.ReadAllBytes ("/in.mka"), $"{shape} / {save}");
		}
	}

	// An empty Tag stays only as the file holds it: a Tag a set filled and a clear after a save emptied goes, as a fresh
	// read of the saved file drops it, and the Tag the file still holds empty stays (one each, not one for both).
	[TestMethod]
	public async Task SecondSave_TwoEmptyTags_TheOneFilledThenClearedGoes ()
	{
		var original = SecondSaveShapes["Tags holding two empty Tags"] ();
		var empty = Master (0x7373, Master (0x63C0, Array.Empty<byte> ()));
		foreach (var save in MatroskaSaves) {
			var fs = new MockFileSystem ();
			fs.AddFile ("/in.mka", original);
			var file = (MatroskaFile)MediaFile.Read ("/in.mka", fs).File!;
			file.Tag.Album = "Set";
			Assert.IsTrue ((await SaveOverSource (file, save, fs)).IsSuccess, save);
			Assert.AreEqual (1, CountOf (fs.ReadAllBytes ("/in.mka"), empty), $"{save}: the first save fills one");
			file.Tag.Album = null;
			Assert.IsTrue ((await SaveOverSource (file, save, fs)).IsSuccess, save);
			Assert.AreEqual (1, CountOf (fs.ReadAllBytes ("/in.mka"), empty), $"{save}: the one the file held empty stays, the other goes");
		}
	}

	// A title edit, by each of the six saves: the six files are one, and the Chapters element is the file's, byte for
	// byte. A read sets up nothing that differs from one read to the next.
	[TestMethod]
	[DynamicData (nameof (SecondSaveShapeCases))]
	public async Task SecondSave_TitleEdit_EverySaveWritesOneFile_AndKeepsTheChapters (string shape)
	{
		var original = SecondSaveShapes[shape] ();
		var written = new List<byte[]> ();
		foreach (var save in MatroskaSaves) {
			var fs = new MockFileSystem ();
			fs.AddFile ("/in.mka", original);
			var file = (MatroskaFile)MediaFile.Read ("/in.mka", fs).File!;
			file.Tag.Title = "New";
			Assert.IsTrue ((await SaveOverSource (file, save, fs)).IsSuccess, save);
			written.Add (fs.ReadAllBytes ("/in.mka"));
		}

		for (var i = 1; i < written.Count; i++)
			CollectionAssert.AreEqual (written[0], written[i], $"{shape}: {MatroskaSaves[i]} against {MatroskaSaves[0]}");
		CollectionAssert.AreEqual (ChaptersIn (original), ChaptersIn (written[0]), $"{shape}: Chapters");
	}

	// The first Chapters element of a built file, whole.
	static byte[] ChaptersIn (byte[] file)
	{
		var at = file.AsSpan ().IndexOf (ChaptersId);
		Assert.IsTrue (at >= 0, "a Chapters element");
		Assert.IsTrue (EbmlReader.TryRead (file, at, file.Length, out var element), "a Chapters element");
		return file.AsSpan (element.Position, element.End - element.Position).ToArray ();
	}

	static readonly byte[] ChaptersId = [0x10, 0x43, 0xA7, 0x70];

	public static IEnumerable<object[]> SecondSaveShapeCases () => SecondSaveShapes.Keys.Select (shape => new object[] { shape });

	// Each of the six saves, writing over the file the object was read from: the span saves are given the bytes
	// that file holds now.
	static async Task<FileWriteResult> SaveOverSource (MatroskaFile file, string save, MockFileSystem fs) => save switch {
		"sync-path" => file.SaveToFile ("/in.mka", fs),
		"async-path" => await file.SaveToFileAsync ("/in.mka", fs),
		"span-sync" => file.SaveToFile ("/in.mka", fs.ReadAllBytes ("/in.mka"), fs),
		"span-async" => await file.SaveToFileAsync ("/in.mka", fs.ReadAllBytes ("/in.mka"), fs),
		"sync-in-place" => file.SaveToFile (fs),
		_ => await file.SaveToFileAsync (fs),
	};
}
