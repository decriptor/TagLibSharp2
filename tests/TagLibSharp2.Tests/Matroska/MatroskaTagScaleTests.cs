// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Matroska;
using TagLibSharp2.Tests.Kit;
using static TagLibSharp2.Tests.TestBuilders.Matroska;

namespace TagLibSharp2.Tests.Matroska;

/// <summary>
/// A file sets how many Tags it holds, so a save is not quadratic in them but O(n log n) comparisons (#244): a save keeps
/// an emptied Tag only where the bytes it rewrites hold the same empty Tag, which it finds in a multiset by content, each
/// Tag rendered once. Past <see cref="MatroskaTag.MaxEntries"/> Tags and SimpleTags, the rest are kept as their bytes, as
/// Chapters keeps its entries past <see cref="MatroskaChapters.MaxEntries"/>.
/// </summary>
public partial class MatroskaFileTests
{
	static readonly byte[] EmptyTag = Master (0x7373, Master (0x63C0, Array.Empty<byte> ()));

	// An untargeted TITLE, then many empty Tags.
	static byte[] ManyEmptyTags (int count)
	{
		var tags = new byte[count][];
		Array.Fill (tags, EmptyTag);
		return Document (Nesting.EbmlElement (0x18538067, Nesting.Concat (
			Nesting.EbmlElement (0x1254C367, Nesting.Concat (Untargeted (SimpleTag ("TITLE", OldTitle)), Nesting.Concat (tags))),
			Master (0x1F43B675, new byte[] { 1 }))));
	}

	// 2^doublings different suffixes of 4 * doublings printable bytes that leave FNV-1a (32-bit) in the same state from
	// state, found by chaining colliding 4-byte blocks (Joux's multicollision): what a file can do to an unkeyed hash. A
	// lookup must not depend on a hash an input can choose.
	static List<byte[]> FnvMulticollision (uint state, int doublings)
	{
		static uint Step (uint hash, ReadOnlySpan<byte> bytes)
		{
			foreach (var value in bytes)
				hash = (hash ^ value) * 16777619u;
			return hash;
		}

		var random = new Random (244);
		var pairs = new List<(byte[] A, byte[] B)> ();
		for (var d = 0; d < doublings; d++) {
			var seen = new Dictionary<uint, byte[]> ();
			while (true) {
				var block = new byte[4];
				for (var i = 0; i < 4; i++)
					block[i] = (byte)random.Next (0x21, 0x7F);
				var next = Step (state, block);
				if (seen.TryGetValue (next, out var other) && !other.AsSpan ().SequenceEqual (block)) {
					pairs.Add ((other, block));
					state = next;
					break;
				}

				seen[next] = block;
			}
		}

		var suffixes = new List<byte[]> { Array.Empty<byte> () };
		foreach (var (a, b) in pairs)
			suffixes = [.. suffixes.SelectMany (s => new[] { (byte[])[.. s, .. a], [.. s, .. b] })];
		return suffixes;
	}

	static uint Fnv (ReadOnlySpan<byte> bytes)
	{
		var hash = 2166136261u;
		foreach (var value in bytes)
			hash = (hash ^ value) * 16777619u;
		return hash;
	}

	// Empty Tags whose bytes differ only in a TargetType that collides under FNV-1a: every one renders differently, and
	// all hash alike under the old comparer.
	static (byte[] File, byte[] TagPrefix) CollidingEmptyTags (int doublings)
	{
		var prefix = Master (0x7373, Master (0x63C0, Element (0x63CA, new byte[4 * doublings])));
		prefix = prefix[..^(4 * doublings)];
		var tags = FnvMulticollision (Fnv (prefix), doublings).Select (suffix => (byte[])[.. prefix, .. suffix]).ToArray ();
		Assert.AreEqual (1, tags.Select (tag => Fnv (tag)).Distinct ().Count (), "the empty Tags collide under FNV-1a");
		Assert.AreEqual (tags.Length, tags.Select (Convert.ToHexString).Distinct ().Count (), "and differ");
		return (Document (Nesting.EbmlElement (0x18538067, Nesting.Concat (Nesting.EbmlElement (0x1254C367, Nesting.Concat (tags)), Master (0x1F43B675, new byte[] { 1 })))), prefix);
	}

	[TestMethod]
	[Timeout (60_000)]
	public void Save_EmptyTagsThatCollideUnderFnv_IsNLogN ()
	{
		static long Steps (int doublings)
		{
			var (bytes, prefix) = CollidingEmptyTags (doublings);
			var file = MatroskaFile.Read (bytes).File!;
			MatroskaTag.LevelSteps = 0;
			// Every save matches each empty Tag the object holds against the ones in the bytes.
			var saved = file.Render (bytes).ToArray ();
			var steps = MatroskaTag.LevelSteps;
			Assert.AreEqual (1 << doublings, CountOf (saved, prefix), "every empty Tag is kept");
			CollectionAssert.AreEqual (bytes, saved, "a save with no edit");
			return steps;
		}

		var one = Steps (12);
		var four = Steps (14);
		Assert.IsTrue (one >= 4_096, $"{one} steps for 4,096 empty Tags: the counter is not counting");
		Assert.IsTrue (four <= 6 * one, $"{one} steps for 4,096 empty Tags that collide under FNV-1a, {four} for 16,384: not n log n");
	}

	// Track Tags whose COMMENT a clear takes, then as many empty Tags: each emptied track Tag matches none of the empty
	// Tags the bytes hold, the worst case for a search through them.
	static byte[] EmptyAndTrackTags (int count)
	{
		var tags = new byte[2 * count][];
		Array.Fill (tags, TagElement (30, SimpleTag ("COMMENT", "c")), 0, count);
		Array.Fill (tags, EmptyTag, count, count);
		return Document (Nesting.EbmlElement (0x18538067, Nesting.Concat (Nesting.EbmlElement (0x1254C367, Nesting.Concat (tags)), Master (0x1F43B675, new byte[] { 1 }))));
	}

	[TestMethod]
	[Timeout (60_000)]
	public void Save_ManyEmptyTags_IsNotQuadraticInThem ()
	{
		static long Steps (int count)
		{
			var bytes = EmptyAndTrackTags (count);
			var file = MatroskaFile.Read (bytes).File!;
			file.Tag.Comment = null;
			MatroskaTag.LevelSteps = 0;
			var saved = file.Render (bytes).ToArray ();
			var steps = MatroskaTag.LevelSteps;
			Assert.AreEqual (count, CountOf (saved, EmptyTag), "every empty Tag the file holds is kept");
			Assert.AreEqual (0, CountOf (saved, TagElement (30, Array.Empty<byte> ())), "every emptied track Tag goes");
			Assert.IsNull (MatroskaFile.Read (saved).File!.Tag.Comment);
			return steps;
		}

		// The quadratic search took 29 s for 8,000 of each on this machine, and would take hours at 30,000.
		var one = Steps (7_500);
		var four = Steps (30_000);
		Assert.IsTrue (one >= 15_000, $"{one} steps for 15,000 Tags: the counter is not counting");
		Assert.IsTrue (four <= 5 * one, $"{one} steps for 15,000 Tags, {four} for 60,000: quadratic");
	}

	// Many small image attachments (a file sets how many), each a picture.
	static byte[] ManyPictures (int count, bool identical = false)
	{
		var files = new byte[count][];
		for (var i = 0; i < count; i++)
			files[i] = identical
				? AttachedFile ("img.png", "image/png", null, [0x89, 0x50, 0x4E, 0x47], 1)
				: AttachedFile ($"img{i}.png", "image/png", null, [0x89, 0x50, 0x4E, 0x47, (byte)i, (byte)(i >> 8), (byte)(i >> 16)], 1);
		return Document (Nesting.EbmlElement (0x18538067, Nesting.Concat (Master (0x1F43B675, new byte[] { 1 }), Nesting.EbmlElement (MatroskaIds.Attachments, Nesting.Concat (files)))));
	}

	// Pictures of one name, type and size whose data collide under FNV-1a.
	static byte[] CollidingPictures (int doublings)
	{
		byte[] prefix = [0x89, 0x50, 0x4E, 0x47];
		var data = FnvMulticollision (Fnv (prefix), doublings).Select (suffix => (byte[])[.. prefix, .. suffix]).ToArray ();
		Assert.AreEqual (1, data.Select (bytes => Fnv (bytes)).Distinct ().Count (), "the pictures collide under FNV-1a");
		var files = data.Select (bytes => AttachedFile ("img.png", "image/png", null, bytes, 1)).ToArray ();
		return Document (Nesting.EbmlElement (0x18538067, Nesting.Concat (Master (0x1F43B675, new byte[] { 1 }), Nesting.EbmlElement (MatroskaIds.Attachments, Nesting.Concat (files)))));
	}

	[TestMethod]
	[Timeout (60_000)]
	public void Save_PicturesThatCollideUnderFnvSetBack_IsNLogN ()
	{
		static long Steps (int doublings)
		{
			var bytes = CollidingPictures (doublings);
			var file = MatroskaFile.Read (bytes).File!;
			file.Tag.Pictures = [.. Enumerable.Reverse (file.Tag.Pictures)];
			MatroskaAttachments.Steps = 0;
			CollectionAssert.AreEqual (bytes, file.Render (bytes).ToArray (), "the same pictures: the file as it was");
			return MatroskaAttachments.Steps;
		}

		var one = Steps (11);
		var four = Steps (13);
		Assert.IsTrue (one >= 2_048, $"{one} steps for 2,048 pictures: the counter is not counting");
		Assert.IsTrue (four <= 6 * one, $"{one} steps for 2,048 pictures that collide under FNV-1a, {four} for 8,192: not n log n");
	}

	// Font attachments whose FileUIDs share a hash code ((k << 32) | k: the two halves cancel), and a picture added: the
	// save keeps every UID it holds and draws a new one in O(n log n) comparisons. (Fonts, so no picture index is built
	// and the count is the UIDs'.)
	[TestMethod]
	[Timeout (60_000)]
	public void Save_AttachmentsWhoseUidsShareAHashCode_IsNLogN ()
	{
		static long Steps (int count)
		{
			var files = new byte[count][];
			for (var i = 0; i < count; i++) {
				var half = (ulong)(uint)(i + 1);
				var uid = (half << 32) | half;
				files[i] = Master (MatroskaIds.AttachedFile, Nesting.Concat (
					Element (MatroskaIds.FileName, System.Text.Encoding.UTF8.GetBytes ($"font{i}.ttf")),
					Element (MatroskaIds.FileMimeType, "application/x-truetype-font"u8),
					Element (MatroskaIds.FileData, FontBytes),
					UnsignedElement (MatroskaIds.FileUid, uid)));
			}

			var bytes = Document (Nesting.EbmlElement (0x18538067, Nesting.Concat (Master (0x1F43B675, new byte[] { 1 }), Nesting.EbmlElement (MatroskaIds.Attachments, Nesting.Concat (files)))));
			var file = MatroskaFile.Read (bytes).File!;
			file.Tag.Pictures = [new TestPicture ("image/png", PictureType.FrontCover, "", Png)];
			MatroskaAttachments.Steps = 0;
			var saved = file.Render (bytes).ToArray ();
			Assert.AreEqual (1, MatroskaFile.Read (saved).File!.Tag.Pictures.Length);
			Assert.AreEqual (count + 1, CountOf (saved, AttachedFileId), "every font kept, and the picture");
			return MatroskaAttachments.Steps;
		}

		var one = Steps (4_096);
		var four = Steps (16_384);
		Assert.IsTrue (one >= 4_096, $"{one} steps for 4,096 attachments: the counter is not counting");
		Assert.IsTrue (four <= 6 * one, $"{one} steps for 4,096 attachments whose UIDs share a hash code, {four} for 16,384: not n log n");
	}

	static readonly byte[] AttachedFileId = [0x61, 0xA7];

	// Of attachments alike in all a picture is matched by (two copies of one picture, under different names and UIDs),
	// the first in file order is the picture's: the other one goes.
	[TestMethod]
	public void Save_OfTwoAlikeAttachments_TheFirstIsKept ()
	{
		static byte[] Copy (string name, byte uid) => Master (MatroskaIds.AttachedFile, Nesting.Concat (
			Element (MatroskaIds.FileDescription, "Same"u8),
			Element (MatroskaIds.FileName, System.Text.Encoding.UTF8.GetBytes (name)),
			Element (MatroskaIds.FileMimeType, "image/png"u8),
			Element (MatroskaIds.FileData, Png),
			Element (MatroskaIds.FileUid, new[] { uid })));
		var bytes = Document (Nesting.EbmlElement (0x18538067, Nesting.Concat (Master (0x1F43B675, new byte[] { 1 }), Nesting.EbmlElement (MatroskaIds.Attachments, Nesting.Concat (Copy ("first.png", 1), Copy ("second.png", 2))))));
		var file = MatroskaFile.Read (bytes).File!;
		file.Tag.Pictures = [file.Tag.Pictures[0]];

		var saved = file.Render (bytes).ToArray ();

		Assert.AreEqual (1, CountOf (saved, "first.png"u8.ToArray ()));
		Assert.AreEqual (0, CountOf (saved, "second.png"u8.ToArray ()));
	}

	// Each picture set back finds its own attachment in constant time: the pictures read, in the other order.
	[TestMethod]
	[Timeout (60_000)]
	[DataRow (false)]
	[DataRow (true)]
	public void Save_ManyPicturesSetBack_IsNotQuadraticInThem (bool identical)
	{
		long Steps (int count)
		{
			var bytes = ManyPictures (count, identical);
			var file = MatroskaFile.Read (bytes).File!;
			file.Tag.Pictures = [.. Enumerable.Reverse (file.Tag.Pictures)];
			MatroskaAttachments.Steps = 0;
			CollectionAssert.AreEqual (bytes, file.Render (bytes).ToArray (), "the same pictures: the file as it was");
			return MatroskaAttachments.Steps;
		}

		// The search went through every attachment for each picture: 16,000 took 17 s on this machine.
		var one = Steps (10_000);
		var four = Steps (40_000);
		Assert.IsTrue (one >= 10_000, $"{one} steps for 10,000 pictures: the counter is not counting");
		Assert.IsTrue (four <= 5 * one, $"{one} steps for 10,000 pictures, {four} for 40,000: quadratic");
	}

	// New pictures of one type are named cover.png, cover_2.png, and on, each name tried once: not quadratic in them.
	[TestMethod]
	[Timeout (60_000)]
	public void Save_ManyNewPicturesOfOneType_AreNotNamedInQuadraticTime ()
	{
		static long Steps (int count)
		{
			var bytes = Document (Nesting.EbmlElement (0x18538067, Master (0x1F43B675, new byte[] { 1 })));
			var file = MatroskaFile.Read (bytes).File!;
			var pictures = new IPicture[count];
			for (var i = 0; i < count; i++)
				pictures[i] = new TestPicture ("image/png", PictureType.BackCover, "", [0x89, 0x50, (byte)i, (byte)(i >> 8), (byte)(i >> 16)]);
			file.Tag.Pictures = pictures;
			MatroskaAttachments.Steps = 0;
			var saved = MatroskaFile.Read (file.Render (bytes).ToArray ()).File!;
			Assert.AreEqual (count, saved.Tag.Pictures.Length);
			return MatroskaAttachments.Steps;
		}

		var one = Steps (2_000);
		var four = Steps (8_000);
		Assert.IsTrue (one >= 1_000, $"{one} name steps for 2,000 pictures: the counter is not counting");
		Assert.IsTrue (four <= 5 * one, $"{one} name steps for 2,000 pictures, {four} for 8,000: quadratic");
	}

	// A Tag past the budget is not read: its TITLE is not the title, and a save leaves it as it was.
	[TestMethod]
	[Timeout (60_000)]
	public void Read_ATagPastTheBudget_IsNotRead ()
	{
		var tags = new byte[MatroskaTag.MaxEntries + 1][];
		Array.Fill (tags, EmptyTag, 0, MatroskaTag.MaxEntries);
		tags[^1] = TagElement (30, SimpleTag ("TITLE", "Past"));
		var bytes = Document (Nesting.EbmlElement (0x18538067, Nesting.Concat (Nesting.EbmlElement (0x1254C367, Nesting.Concat (tags)), Master (0x1F43B675, new byte[] { 1 }))));
		var file = MatroskaFile.Read (bytes).File!;
		Assert.IsNull (file.Tag.Title);
		CollectionAssert.AreEqual (bytes, file.Render (bytes).ToArray (), "a save with no edit keeps it as it was");
	}

	// The budget counts SimpleTags too: one Tag holding nearly all of it leaves no room for the next.
	[TestMethod]
	[Timeout (60_000)]
	public void Read_ATagPastTheBudgetOfSimpleTags_IsNotRead ()
	{
		var simples = new byte[MatroskaTag.MaxEntries - 1][];
		Array.Fill (simples, SimpleTag ("COMMENT", "c"));
		var bytes = Document (Nesting.EbmlElement (0x18538067, Nesting.Concat (
			Nesting.EbmlElement (0x1254C367, Nesting.Concat (Nesting.EbmlElement (0x7373, Nesting.Concat (Master (0x63C0, Array.Empty<byte> ()), Nesting.Concat (simples))), TagElement (30, SimpleTag ("TITLE", "Past")))),
			Master (0x1F43B675, new byte[] { 1 }))));

		Assert.IsNull (MatroskaFile.Read (bytes).File!.Tag.Title);
	}

	// The Tags past the budget stay in the file through saves over the source: the object takes them from what it wrote.
	[TestMethod]
	[Timeout (60_000)]
	public async Task Save_TagsPastTheBudget_StayThroughSavesOverTheSource ()
	{
		var count = MatroskaTag.MaxEntries + 100;
		var fs = new TagLibSharp2.Tests.Core.MockFileSystem ();
		fs.AddFile ("/in.mka", ManyEmptyTags (count));
		var file = (MatroskaFile)TagLibSharp2.Core.MediaFile.Read ("/in.mka", fs).File!;
		file.Tag.Title = NewTitle;
		Assert.IsTrue (file.SaveToFile (fs).IsSuccess);
		file.Tag.Title = "Again";
		Assert.IsTrue ((await file.SaveToFileAsync (fs)).IsSuccess);

		Assert.AreEqual (count, CountOf (fs.ReadAllBytes ("/in.mka"), EmptyTag));
	}

	// A Tag of one SimpleTag that no getter reads: it targets an attachment.
	static readonly byte[] FillerTag = Master (0x7373, Nesting.Concat (Master (0x63C0, Element (0x63C6, new byte[] { 9 })), SimpleTag ("COMMENT", "f")));

	// A first Tag, then fillers up to exactly the budget, then one Tag past it.
	static byte[] AtTheBudget (byte[] first, byte[] past)
	{
		var tags = new byte[(MatroskaTag.MaxEntries - 2) / 2 + 2][];
		Array.Fill (tags, FillerTag);
		tags[0] = first;
		tags[^1] = past;
		return Document (Nesting.EbmlElement (0x18538067, Nesting.Concat (Nesting.EbmlElement (0x1254C367, Nesting.Concat (tags)), Master (0x1F43B675, new byte[] { 1 }))));
	}

	// A save writes the Tags a read of the saved file models in full, or fails: an edit that would put a value past the
	// budget (a new Tag, or a SimpleTag that pushes the last modelled Tag past it) is refused with a result, and the
	// file and the object stay as they were. An edit that replaces a value in place is saved (#247).
	[TestMethod]
	[Timeout (60_000)]
	[DataRow ("a TITLE in a new Tag")]
	[DataRow ("an ARTIST in the first Tag")]
	public async Task Save_AnEditPastTheTagsBudget_IsRefused (string edit)
	{
		// The first Tag is an album's ARTIST, so a title needs a Tag at 30 of its own; or a track's TITLE, which an
		// artist joins.
		var newTag = edit == "a TITLE in a new Tag";
		var bytes = AtTheBudget (newTag ? TagElement (50, SimpleTag ("ARTIST", "Band")) : TagElement (30, SimpleTag ("TITLE", OldTitle)), Untargeted (SimpleTag ("TITLE", "Past")));
		var fs = new TagLibSharp2.Tests.Core.MockFileSystem ();
		fs.AddFile ("/in.mka", bytes);
		var file = (MatroskaFile)TagLibSharp2.Core.MediaFile.Read ("/in.mka", fs).File!;
		if (newTag)
			file.Tag.Title = NewTitle;
		else
			file.Tag.Artist = "Artist";

		foreach (var save in MatroskaSaves) {
			var result = await SaveOverSource (file, save, fs);
			Assert.IsFalse (result.IsSuccess, $"{edit} / {save}");
			StringAssert.Contains (result.Error, "65,536", $"{edit} / {save}");
			CollectionAssert.AreEqual (bytes, fs.ReadAllBytes ("/in.mka"), $"{edit} / {save}");
			Assert.AreEqual (newTag ? NewTitle : OldTitle, file.Tag.Title, $"{edit} / {save}: the object keeps the edit, unsaved");
		}
	}

	[TestMethod]
	[Timeout (60_000)]
	public async Task Save_AValueReplacedInPlaceAtTheTagsBudget_IsSaved ()
	{
		var bytes = AtTheBudget (TagElement (30, SimpleTag ("TITLE", OldTitle)), Untargeted (SimpleTag ("ARTIST", "Past")));
		foreach (var save in MatroskaSaves) {
			var fs = new TagLibSharp2.Tests.Core.MockFileSystem ();
			fs.AddFile ("/in.mka", bytes);
			var file = (MatroskaFile)TagLibSharp2.Core.MediaFile.Read ("/in.mka", fs).File!;
			file.Tag.Title = NewTitle;
			Assert.IsTrue ((await SaveOverSource (file, save, fs)).IsSuccess, save);
			Assert.AreEqual (NewTitle, file.Tag.Title, save);
			var back = MatroskaFile.Read (fs.ReadAllBytes ("/in.mka")).File!;
			Assert.AreEqual (NewTitle, back.Tag.Title, save);
			Assert.IsNull (back.Tag.Artist, $"{save}: the Tag past the budget is still past it");
			Assert.AreEqual (1, CountOf (fs.ReadAllBytes ("/in.mka"), System.Text.Encoding.UTF8.GetBytes ("Past")), save);
		}
	}

	// The same at the Chapters budget: a chapter added there would be written past it, so the save is refused. So is a
	// title edit there when the display was read without a language: the edit writes the default "eng" the read took, one
	// element more, which pushes the last title read past the budget.
	static byte[] AtTheChaptersBudget ()
	{
		// An EditionEntry, then atoms of five entries each (the atom, its UID, start, display and string) past the budget.
		var atoms = new byte[MatroskaChapters.MaxEntries / 5 + 10][];
		for (var i = 0; i < atoms.Length; i++)
			atoms[i] = ChapterAtom ((ulong)i + 1, (ulong)i, null, ChapterDisplay ($"c{i}"));
		return Document (Nesting.EbmlElement (0x18538067, Nesting.Concat (Nesting.EbmlElement (0x1043A770, Nesting.EbmlElement (0x45B9, Nesting.Concat (atoms))), Master (0x1F43B675, new byte[] { 1 }))));
	}

	[TestMethod]
	[Timeout (60_000)]
	[DataRow ("a chapter added")]
	[DataRow ("a title on a display without a language")]
	public async Task Save_AnEditPastTheChaptersBudget_IsRefused (string edit) =>
		await AssertChapterSaveRefused (AtTheChaptersBudget (), chapters => {
			if (edit == "a chapter added")
				chapters.Editions[0].AddChapter (TimeSpan.FromSeconds (1), null, "Added");
			else
				chapters.Editions[0].Chapters[0].Title = "c0!";
		}, edit);

	// Chapters as a muxer writes them: an edition with a UID and two flags set (four entries, which a save writes alike),
	// then atoms of six entries (the atom, start, end, and a display holding a string and a French language), or seven
	// with a UID. A second edition can follow. The read's budget counts every element, so it can run out inside a chapter.
	static byte[] MuxedChapters (bool uids, bool titleLast, int chapters, int secondEdition = 0)
	{
		static byte[] Edition (int first, int count, bool uids, bool titleLast)
		{
			var children = new byte[count + 1][];
			children[0] = Nesting.Concat (UnsignedElement (MatroskaIds.EditionUid, (ulong)first + 1), UnsignedElement (MatroskaIds.EditionFlagHidden, 1), UnsignedElement (MatroskaIds.EditionFlagDefault, 1));
			for (var i = 0; i < count; i++) {
				var at = first + i;
				var title = Element (MatroskaIds.ChapString, System.Text.Encoding.UTF8.GetBytes ($"C{at}"));
				var language = Element (MatroskaIds.ChapLanguage, "fre"u8);
				children[i + 1] = Master (0xB6, Nesting.Concat (
					uids ? UnsignedElement (0x73C4, 1_000_000 + (ulong)at) : Array.Empty<byte> (),
					UnsignedElement (0x91, (ulong)at * 1_000_000_000),
					UnsignedElement (0x92, ((ulong)at + 1) * 1_000_000_000),
					Master (0x80, titleLast ? Nesting.Concat (language, title) : Nesting.Concat (title, language))));
			}

			return Nesting.EbmlElement (0x45B9, Nesting.Concat (children));
		}

		var editions = Edition (0, chapters, uids, titleLast);
		if (secondEdition > 0)
			editions = Nesting.Concat (editions, Edition (chapters, secondEdition, uids, titleLast));
		return Document (Nesting.EbmlElement (0x18538067, Nesting.Concat (Nesting.EbmlElement (0x1043A770, editions), Master (0x1F43B675, new byte[] { 1 }))));
	}

	// 4 + 7 × 9,361 + 5: the read stops inside chapter 9,361, after its display began, so its display reads empty.
	static byte[] ChaptersStoppingInADisplay () => MuxedChapters (uids: true, titleLast: false, chapters: 9_361 + 60);

	// 4 + 6 × 10,922: the read stops at the end of chapter 10,921, its last element its title or its language.
	static byte[] ChaptersStoppingAtAChapterEnd (bool titleLast) => MuxedChapters (uids: false, titleLast, chapters: 10_922 + 60);

	static async Task AssertChapterSaveRefused (byte[] bytes, Action<MatroskaChapters> edit, string name)
	{
		var fs = new TagLibSharp2.Tests.Core.MockFileSystem ();
		fs.AddFile ("/in.mka", bytes);
		var file = (MatroskaFile)TagLibSharp2.Core.MediaFile.Read ("/in.mka", fs).File!;
		edit (file.Chapters);
		foreach (var save in MatroskaSaves) {
			var result = await SaveOverSource (file, save, fs);
			Assert.IsFalse (result.IsSuccess, $"{name} / {save}");
			StringAssert.Contains (result.Error, "65,536", $"{name} / {save}");
			CollectionAssert.AreEqual (bytes, fs.ReadAllBytes ("/in.mka"), $"{name} / {save}");
		}
	}

	// A save writes the chapters a read of the saved file models with every value the object holds, or fails. The
	// budget counts elements, so an edit can push part of a chapter past it (its title, its language) while the chapter
	// is still read: such a save is refused (#247).
	[TestMethod]
	[Timeout (120_000)]
	public async Task Save_ATitleOnTheChapterTheReadStopsIn_IsRefused ()
	{
		var bytes = ChaptersStoppingInADisplay ();
		await AssertChapterSaveRefused (bytes, chapters => {
			var last = chapters.Editions[0].Chapters[^1];
			Assert.AreEqual (9_362, chapters.Editions[0].Chapters.Count);
			Assert.AreEqual ("", last.Title, "the read stops inside the last chapter's display");
			last.Title = "Renamed";
		}, "the title of the last chapter read");
	}

	[TestMethod]
	[Timeout (120_000)]
	[DataRow (true, DisplayName = "the title goes past the budget")]
	[DataRow (false, DisplayName = "the language goes past the budget")]
	public async Task Save_AnEditThatPushesPartOfTheLastChapterPastTheBudget_IsRefused (bool titleLast)
	{
		// Chapter 0 has no UID, so a rename draws one: one element more, and the last chapter's last element goes past.
		var bytes = ChaptersStoppingAtAChapterEnd (titleLast);
		await AssertChapterSaveRefused (bytes, chapters => {
			Assert.AreEqual (10_922, chapters.Editions[0].Chapters.Count);
			Assert.AreEqual ("C10921", chapters.Editions[0].Chapters[^1].Title);
			Assert.AreEqual ("fre", chapters.Editions[0].Chapters[^1].Displays[0].Languages[0]);
			chapters.Editions[0].Chapters[0].Title = "Renamed";
		}, titleLast ? "title" : "language");
	}

	[TestMethod]
	[Timeout (120_000)]
	[DataRow (true, DisplayName = "chapters with UIDs, the read stopping in a display")]
	[DataRow (false, DisplayName = "chapters without UIDs, the read stopping at a chapter's end")]
	public async Task Save_AChapterRemovedAndOneAddedAtTheChaptersBudget_IsRefused (bool uids)
	{
		// The removed chapter lets the read take a kept one back, so as many chapters are read; the added one, written
		// after the kept ones, is not.
		var bytes = uids ? ChaptersStoppingInADisplay () : ChaptersStoppingAtAChapterEnd (titleLast: true);
		await AssertChapterSaveRefused (bytes, chapters => {
			var edition = chapters.Editions[0];
			edition.RemoveChapter (edition.Chapters[0]);
			edition.AddChapter (TimeSpan.FromSeconds (1), null, "Swap");
		}, uids ? "UIDs" : "no UIDs");
	}

	// Each chapter sets every value a chapter holds: twelve elements (the atom, UID, string UID, start, end, both flags,
	// and a display holding a string, a language, a BCP 47 language and a country). The first edition holds EditionDisplay
	// elements, which it keeps as read, so that the read stops after element `read` of the last chapter it reaches; or,
	// with `inEdition`, of a second edition that sets every value an edition holds (its entry, UID and three flags).
	static byte[] ChaptersStoppingAfter (int read, bool inEdition)
	{
		const int PerChapter = 12;
		var padding = (MatroskaChapters.MaxEntries - 1 - read) % PerChapter;
		var full = (MatroskaChapters.MaxEntries - 1 - read - padding) / PerChapter;
		var count = inEdition ? full : full + 1 + 20;
		var children = new byte[padding + count][];
		for (var i = 0; i < padding; i++)
			children[i] = Master (0x4520, Element (0x4521, "Cut"u8));
		for (var i = 0; i < count; i++)
			children[padding + i] = FullChapter (i);
		var editions = Nesting.EbmlElement (0x45B9, Nesting.Concat (children));
		if (inEdition) {
			editions = Nesting.Concat (editions, Master (0x45B9, Nesting.Concat (
				UnsignedElement (MatroskaIds.EditionUid, 77), UnsignedElement (MatroskaIds.EditionFlagHidden, 1), UnsignedElement (MatroskaIds.EditionFlagDefault, 1),
				UnsignedElement (0x45DD, 1), FullChapter (count))));
		}

		return Document (Nesting.EbmlElement (0x18538067, Nesting.Concat (Nesting.EbmlElement (0x1043A770, editions), Master (0x1F43B675, new byte[] { 1 }))));

		static byte[] FullChapter (int i) => Master (0xB6, Nesting.Concat (
			UnsignedElement (0x73C4, 1_000_000 + (ulong)i),
			Element (MatroskaIds.ChapterStringUid, System.Text.Encoding.UTF8.GetBytes ($"cue{i}")),
			UnsignedElement (0x91, ((ulong)i + 1) * 1_000_000_000),
			UnsignedElement (0x92, ((ulong)i + 2) * 1_000_000_000),
			UnsignedElement (0x98, 1),
			UnsignedElement (MatroskaIds.ChapterFlagEnabled, 0),
			Master (0x80, Nesting.Concat (
				Element (MatroskaIds.ChapString, System.Text.Encoding.UTF8.GetBytes ($"C{i}")),
				Element (MatroskaIds.ChapLanguage, "fre"u8),
				Element (MatroskaIds.ChapLanguageBcp47, "fr-FR"u8),
				Element (MatroskaIds.ChapCountry, "fr"u8)))));
	}

	static IEnumerable<string> ValuesOf (MatroskaChapters chapters) => chapters.Editions.Select (edition =>
		string.Join ("|", edition.Uid, edition.IsHidden, edition.IsDefault, edition.IsOrdered, "",
			string.Join ("/", edition.Chapters.Select (chapter => string.Join ("|", chapter.Uid, chapter.StringUid, chapter.StartNanoseconds,
				chapter.EndNanoseconds, chapter.IsHidden, chapter.IsEnabled, string.Join (";", chapter.Displays.Select (display =>
					display.Text + "," + string.Join ("+", display.Languages) + "," + string.Join ("+", display.LanguagesBcp47) + ","
					+ string.Join ("+", display.Countries))))))));

	// The matrix over where the read stops in the last chapter or edition it reaches, so each value it holds is the one an
	// edit pushes past the budget: an edit that writes one element more is refused, and one that writes as many is saved
	// and read back with every value (#247).
	[TestMethod]
	[Timeout (600_000)]
	[DataRow (false, 12, DisplayName = "in the last chapter read")]
	[DataRow (true, 5, DisplayName = "in the last edition read")]
	public async Task Save_AtEachElementOfTheLastChapterRead_IsRefusedOrReadBack (bool inEdition, int elements)
	{
		for (var read = 1; read <= elements; read++) {
			var bytes = ChaptersStoppingAfter (read, inEdition);
			await AssertChapterSaveRefused (bytes, chapters => {
				var last = chapters.Editions[^1];
				Assert.AreEqual (read == elements, inEdition ? last.IsOrdered : last.Chapters[^1].Displays is [{ Countries.Count: 1 }],
					$"the read stops in the last {(inEdition ? "edition" : "chapter")}, read {read}");
				chapters.Editions[0].Chapters[0].Displays[0].Countries.Add ("ca");
			}, $"one more element, read {read}");

			foreach (var save in MatroskaSaves) {
				var fs = new TagLibSharp2.Tests.Core.MockFileSystem ();
				fs.AddFile ("/in.mka", bytes);
				var file = (MatroskaFile)TagLibSharp2.Core.MediaFile.Read ("/in.mka", fs).File!;
				file.Chapters.Editions[0].Chapters[0].Title = "C0 renamed";
				var values = ValuesOf (file.Chapters).ToList ();
				Assert.IsTrue ((await SaveOverSource (file, save, fs)).IsSuccess, $"as many elements, read {read} / {save}");

				var back = MatroskaFile.Read (fs.ReadAllBytes ("/in.mka")).File!.Chapters;
				CollectionAssert.AreEqual (values, ValuesOf (back).ToList (), $"as many elements, read {read} / {save}");
			}
		}
	}

	// The edits that fit are saved on every entry point, and a fresh read holds every value the object does: the
	// chapters read before, in order, each with its title and language.
	[TestMethod]
	[Timeout (120_000)]
	[DataRow ("rename a chapter with a UID")]
	[DataRow ("remove a chapter")]
	[DataRow ("swap in a chapter the read now reaches")]
	public async Task Save_AChapterEditThatFitsTheChaptersBudget_IsSaved (string edit)
	{
		var swap = edit == "swap in a chapter the read now reaches";
		// The swap: two chapters out and one in, written after the first edition's one kept chapter, which the read now
		// reaches; the second edition is still past the budget.
		var bytes = edit switch {
			"rename a chapter with a UID" => ChaptersStoppingInADisplay (),
			"remove a chapter" => ChaptersStoppingAtAChapterEnd (titleLast: true),
			_ => MuxedChapters (uids: false, titleLast: true, chapters: 10_923, secondEdition: 1),
		};
		foreach (var save in MatroskaSaves) {
			var fs = new TagLibSharp2.Tests.Core.MockFileSystem ();
			fs.AddFile ("/in.mka", bytes);
			var file = (MatroskaFile)TagLibSharp2.Core.MediaFile.Read ("/in.mka", fs).File!;
			var edition = file.Chapters.Editions[0];
			if (edit == "rename a chapter with a UID")
				edition.Chapters[0].Title = "Renamed";
			else
				edition.RemoveChapter (edition.Chapters[0]);
			if (swap) {
				edition.RemoveChapter (edition.Chapters[0]);
				edition.AddChapter (TimeSpan.FromSeconds (1), null, "Swap");
			}

			// The last chapter of the rename's file was read with an empty display, which holds no value; a read of the
			// saved file can take more of it, as the save leaves out the edition's FlagHidden of 0.
			var kept = edition.Chapters.Take (edition.Chapters.Count - (swap ? 1 : 0)).Where (chapter => chapter.Title is { Length: > 0 })
				.Select (chapter => (chapter.Title, chapter.Displays[0].Languages[0])).ToList ();
			Assert.IsTrue ((await SaveOverSource (file, save, fs)).IsSuccess, $"{edit} / {save}");

			var back = MatroskaFile.Read (fs.ReadAllBytes ("/in.mka")).File!.Chapters.Editions[0].Chapters;
			CollectionAssert.AreEqual (kept, back.Take (kept.Count).Select (chapter => (chapter.Title, chapter.Displays[0].Languages[0])).ToList (), $"{edit} / {save}");
			if (swap)
				Assert.AreEqual ("Swap", back[^1].Title, $"{save}: the added chapter follows the one the read now reaches");
		}
	}

	// Past the budget, Tags are kept as their bytes: a save with no edit leaves the file, and an edit of what was read
	// writes every Tag past it back.
	[TestMethod]
	[Timeout (60_000)]
	public void Read_TagsPastTheBudget_AreKeptAsTheirBytes ()
	{
		var count = MatroskaTag.MaxEntries + 4_464;
		var bytes = ManyEmptyTags (count);
		var file = MatroskaFile.Read (bytes).File!;
		Assert.AreEqual (OldTitle, file.Tag.Title);
		CollectionAssert.AreEqual (bytes, file.Render (bytes).ToArray (), "a save with no edit");

		file.Tag.Title = NewTitle;
		var saved = file.Render (bytes).ToArray ();

		Assert.AreEqual (count, CountOf (saved, EmptyTag), "every empty Tag is written");
		var back = MatroskaFile.Read (saved).File!;
		Assert.AreEqual (NewTitle, back.Tag.Title);
		CollectionAssert.AreEqual (saved, back.Render (saved).ToArray (), "a save of the saved file with no edit");
	}
}
