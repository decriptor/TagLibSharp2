// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Aac;
using TagLibSharp2.Core;
using TagLibSharp2.Id3;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Id3.Id3v2.Frames;
using TagLibSharp2.Mpeg;
using TagLibSharp2.Tests.Aac;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.Tests.Kit;

namespace TagLibSharp2.Tests.Id3;

/// <summary>
/// Stacked ID3 tags (#195): ID3v2 tags back to back at the start of an MP3, raw AAC or MPEG-PS file, and ID3v1 tags back
/// to back at the end of one. A read merges them, the first ID3v2 tag (the last ID3v1 tag) winning a
/// field they both hold; a save that changes a tag writes one tag in place of the whole stack, and a save with no edit
/// writes the file as it is.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Id3")]
public sealed class Id3StackTests
{
	static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];
	static readonly string[] InnerComposers = ["InnerComposer"];
	static readonly string[] MergedComments = ["outer comment", "inner described"];
	static readonly string[] Saves = ["inplace", "other", "span", "span-async", "async"];
	static readonly string[] Seconds = ["new-v2", "title", "none", "clear"];
	static readonly byte[] BackPng = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 5, 6, 7, 8];

	/// <summary>The carriers whose read takes a leading ID3v2 stack.</summary>
	public static readonly string[] Carriers = ["mp3", "aac", "mpg"];

	/// <summary>The carriers whose read takes a trailing run of ID3v1 tags.</summary>
	public static readonly string[] Id3v1Carriers = ["mp3", "aac", "mpg"];

	/// <summary>Every read entry point.</summary>
	public static readonly string[] Entries = ["path", "async-path", "stream", "noseek", "async-stream", "data", "format-span", "skip-path", "skip-stream", "skip-data"];

	public static IEnumerable<object[]> CarrierEntries () =>
		Carriers.SelectMany (carrier => Entries.Select (entry => new object[] { carrier, entry }));

	public static IEnumerable<object[]> Id3v1CarrierEntries () =>
		Id3v1Carriers.SelectMany (carrier => Entries.Select (entry => new object[] { carrier, entry }));

	public static IEnumerable<object[]> CarrierNames () => Carriers.Select (carrier => new object[] { carrier });

	/// <summary>The edits a save after a stacked read can make.</summary>
	public static readonly string[] Edits = ["none", "title", "album-of-inner", "null-v2", "new-v2", "clear", "v1-title", "pictures-none"];

	public static IEnumerable<object[]> CarrierEdits () =>
		Carriers.SelectMany (carrier => Edits.Select (edit => new object[] { carrier, edit }));

	// The outer ID3v2.3 tag: what every reader of the outer tag alone shows.
	static Id3v2Tag OuterTag ()
	{
		var tag = new Id3v2Tag (Id3v2Version.V23) { Title = "OuterTitle", Artist = "OuterArtist", Year = "1999" };
		tag.SetUserText ("SHARED", "outer");
		tag.SetUserText ("OUTERONLY", "o");
		tag.AddComment (new CommentFrame ("outer comment", "eng", ""));
		tag.AddPicture (new PictureFrame ("image/png", PictureType.FrontCover, "", Png));
		return tag;
	}

	// The inner ID3v2.4 tag: some fields the outer holds, with other values, and some it does not hold.
	static Id3v2Tag InnerTag ()
	{
		var tag = new Id3v2Tag (Id3v2Version.V24) { Title = "InnerTitle", Album = "InnerAlbum", Year = "2005", Composers = ["InnerComposer"] };
		tag.SetUserText ("SHARED", "inner");
		tag.SetUserText ("INNERONLY", "i");
		tag.AddComment (new CommentFrame ("inner comment", "eng", ""));
		tag.AddComment (new CommentFrame ("inner described", "eng", "desc"));
		tag.AddPicture (new PictureFrame ("image/png", PictureType.FrontCover, "", BackPng));
		tag.AddPicture (new PictureFrame ("image/png", PictureType.BackCover, "back", BackPng));
		return tag;
	}

	static byte[] Head () => Nesting.Concat (OuterTag ().Render (64).ToArray (), InnerTag ().Render (32).ToArray ());

	// ID3v1 tags back to back: the earlier one first, then the last, which every reader reads.
	static byte[] Run () => Nesting.Concat (
		new Id3v1Tag { Title = "V1Inner", Album = "V1Album", Genre = "Rock" }.Render ().ToArray (),
		new Id3v1Tag { Title = "V1Outer", Artist = "V1Artist" }.Render ().ToArray ());

	static byte[] Payload (string carrier) => carrier switch {
		"mp3" => AacTestBuilder.Mp3Frames (40),
		"aac" => AacTestBuilder.Adts (80),
		_ => Mpeg.MpegPsTestBuilder.ProgramStream (),
	};

	/// <summary>
	/// A file of <paramref name="carrier"/> with an ID3v2 stack and, where the carrier reads one, an ID3v1 run, around
	/// <paramref name="payload"/>, or the carrier's usual payload.
	/// </summary>
	internal static byte[] Stacked (string carrier, bool head = true, bool run = true, byte[]? payload = null) => Nesting.Concat (
		head ? Head () : [],
		payload ?? Payload (carrier),
		run && Id3v1Carriers.Contains (carrier) ? Run () : []);

	static string Path (string carrier) => "/in." + carrier;

	[TestMethod]
	[DynamicData (nameof (CarrierEntries))]
	public void Read_MergesTheId3v2Stack_FirstTagWins (string carrier, string entry)
	{
		var file = Open (carrier, entry, Stacked (carrier), out _);
		using var owner = file as IDisposable;
		var tag = Id3v2 (file)!;

		Assert.AreEqual ("OuterTitle", tag.Title, entry);
		Assert.AreEqual ("OuterArtist", tag.Artist, entry);
		Assert.AreEqual ("InnerAlbum", tag.Album, entry);
		Assert.AreEqual ("1999", tag.Year, entry);
		Assert.IsFalse (tag.Frames.Any (frame => frame.Id == "TDRC"), $"{entry}: the inner v2.4 date was added beside the outer v2.3 one");
		CollectionAssert.AreEqual (InnerComposers, tag.Composers, entry);
		Assert.AreEqual ("outer", tag.GetUserText ("SHARED"), entry);
		Assert.AreEqual ("o", tag.GetUserText ("OUTERONLY"), entry);
		Assert.AreEqual ("i", tag.GetUserText ("INNERONLY"), entry);
		CollectionAssert.AreEqual (MergedComments, tag.Comments.Select (c => c.Text).ToArray (), entry);
		Assert.AreEqual ("OuterTitle", file.Tag!.Title, entry);
		Assert.AreEqual ("InnerAlbum", file.Tag!.Album, entry);
		if (entry.StartsWith ("skip-", StringComparison.Ordinal)) {
			Assert.IsEmpty (tag.PictureFrames, entry);
			return;
		}

		// The outer front cover wins over the inner one with the same description; the described back cover is added.
		Assert.HasCount (2, tag.PictureFrames, entry);
		CollectionAssert.AreEqual (Png, tag.PictureFrames[0].PictureData.ToArray (), entry);
		Assert.AreEqual ("back", tag.PictureFrames[1].Description, entry);
	}

	[TestMethod]
	[DynamicData (nameof (CarrierEntries))]
	public void Read_FindsTheAudioAfterTheWholeStack (string carrier, string entry)
	{
		var stacked = Open (carrier, entry, Stacked (carrier, run: false), out _);
		var single = Open (carrier, entry, Nesting.Concat (OuterTag ().Render (64).ToArray (), Payload (carrier)), out _);
		using var a = stacked as IDisposable;
		using var b = single as IDisposable;

		Assert.AreEqual (Head ().Length, Id3v2Size (stacked), entry);
		Assert.AreEqual (single.AudioProperties?.Duration, stacked.AudioProperties?.Duration, entry);
		Assert.AreEqual (single.AudioProperties?.SampleRate, stacked.AudioProperties?.SampleRate, entry);
	}

	[TestMethod]
	[DynamicData (nameof (Id3v1CarrierEntries))]
	public void Read_MergesTheId3v1Run_LastTagWins (string carrier, string entry)
	{
		// One ID3v2 tag, so the run alone decides how a windowed read reads the file.
		var file = Open (carrier, entry, Nesting.Concat (OuterTag ().Render (64).ToArray (), Payload (carrier), Run ()), out _);
		using var owner = file as IDisposable;
		var tag = Id3v1 (file)!;

		Assert.AreEqual ("V1Outer", tag.Title, entry);
		Assert.AreEqual ("V1Artist", tag.Artist, entry);
		Assert.AreEqual ("V1Album", tag.Album, entry);
		Assert.AreEqual ("Rock", tag.Genre, entry);
	}

	// A v2.2 tag is written as v2.3, which cannot hold its LNK frame (LINK names a 3-character frame in v2.2 and a
	// 4-character one in v2.3, ID3v2.3.0 §4.21), so the write leaves LNK out. With the title cleared that frame is all
	// the tag held: it is empty, as what it writes, rather than a v2.3 tag of no frames.
	[TestMethod]
	public void V22Tag_WhoseOnlyFrameLeftV23CannotHold_IsEmpty ()
	{
		var tag = Id3v2Tag.Read (V22Tag (("TT2", [0, .. "Song"u8]), ("LNK", [.. "TIT"u8, .. "http://x"u8]))).Tag!;

		tag.Title = null;

		Assert.IsTrue (tag.IsEmpty);
	}

	// A v2.2 tag (id3v2-00): 3-character IDs and 3-byte sizes.
	static byte[] V22Tag (params (string Id, byte[] Body)[] frames)
	{
		var body = new List<byte> ();
		foreach (var (id, data) in frames) {
			body.AddRange (System.Text.Encoding.ASCII.GetBytes (id));
			body.AddRange ([(byte)(data.Length >> 16), (byte)(data.Length >> 8), (byte)data.Length]);
			body.AddRange (data);
		}
		var size = body.Count;
		return [(byte)'I', (byte)'D', (byte)'3', 2, 0, 0, (byte)((size >> 21) & 0x7F), (byte)((size >> 14) & 0x7F), (byte)((size >> 7) & 0x7F), (byte)(size & 0x7F), .. body];
	}

	// An ID3v1 field is padded with spaces or NULs, which a read trims, so a value of spaces alone is no value: the tag
	// it leaves holding nothing is empty, as its reread would be.
	[TestMethod]
	public void Id3v1_ASpacesOnlyValue_IsNoValue ()
	{
		var tag = new Id3v1Tag { Title = "Hi" };

		tag.Title = "   ";

		Assert.IsNull (tag.Title);
		Assert.IsTrue (tag.IsEmpty);
	}

	// A genre byte past the named list (192-254) is still a stored byte: the tag holding it is not empty, so clearing
	// the title keeps the tag and its genre byte rather than dropping both.
	[TestMethod]
	public void Id3v1_AnUnnamedGenreByte_KeepsTheTag ()
	{
		var tag = Id3v1Tag.Read (TestBuilders.Id3v1.CreateTag (title: "Hi", genre: 200)).Tag!;

		tag.Title = null;

		Assert.IsFalse (tag.IsEmpty);
		Assert.AreEqual (200, tag.Render ().ToArray ()[127]);
	}

	// ID3v1.1 keeps a track in comment bytes 28-29, so a tag holds a 30-character comment or a track, not both. The
	// run's last tag, which readers show, keeps its own field; one from a tag before it that cannot sit beside it is
	// left out, so an edit writes the last tag's value whole (a v1.0 30-character comment is not cut to 28).
	[TestMethod]
	[DataRow (false)]
	[DataRow (true)]
	public void Id3v1Run_AFieldThatCannotSitBesideTheLastTagsOwn_IsLeftOut (bool lastHasTrack)
	{
		const string Long = "123456789012345678901234567890";
		var earlier = lastHasTrack ? new Id3v1Tag { Comment = Long } : new Id3v1Tag { Track = 5, Comment = "x" };
		var last = lastHasTrack ? new Id3v1Tag { Track = 7 } : new Id3v1Tag { Comment = Long };
		byte[] run = [.. earlier.Render ().ToArray (), .. last.Render ().ToArray ()];

		var tag = Id3v1Tag.ReadRun (run).Tag!;
		tag.Title = "Z";
		var written = Id3v1Tag.Read (tag.Render ().ToArray ()).Tag!;

		Assert.AreEqual (lastHasTrack ? null : Long, written.Comment);
		Assert.AreEqual (lastHasTrack ? 7u : null, written.Track);
	}

	// When the last tag holds neither, the nearer of the two tags before it wins, as for every other field of the run:
	// a track in the middle tag beats a 30-character comment in the first, and a comment there beats a track in the first.
	[TestMethod]
	[DataRow (true)]
	[DataRow (false)]
	public void Id3v1Run_OfThree_TheNearerOfTwoFieldsThatCannotSitTogetherWins (bool middleHasTrack)
	{
		const string Long = "123456789012345678901234567890";
		var first = middleHasTrack ? new Id3v1Tag { Comment = Long } : new Id3v1Tag { Track = 5 };
		var middle = middleHasTrack ? new Id3v1Tag { Track = 7 } : new Id3v1Tag { Comment = Long };
		byte[] run = [.. first.Render ().ToArray (), .. middle.Render ().ToArray (), .. new Id3v1Tag { Title = "X" }.Render ().ToArray ()];

		var tag = Id3v1Tag.ReadRun (run).Tag!;

		Assert.AreEqual (middleHasTrack ? 7u : null, tag.Track);
		Assert.AreEqual (middleHasTrack ? null : Long, tag.Comment);
	}

	[TestMethod]
	[DynamicData (nameof (CarrierEdits))]
	public void Save_WithNoEdit_KeepsTheStack_AndAnEditWritesOneMergedTag (string carrier, string edit)
	{
		var original = Stacked (carrier);
		foreach (var save in Saves) {
			var files = new MockFileSystem ();
			files.AddFile (Path (carrier), original);
			var file = (IMediaFile)MediaFile.Read (Path (carrier), files).File!;
			using var owner = file as IDisposable;
			Apply (file, edit);
			var result = Save (file, save, carrier, files, original);
			Assert.IsTrue (result.IsSuccess, $"{save}: {result.Error}");
			var written = files.ReadAllBytes (save == "other" ? "/other." + carrier : Path (carrier));

			if (edit == "none") {
				CollectionAssert.AreEqual (original, written, $"{save}: a save with no edit wrote other bytes");
				continue;
			}

			var reread = (IMediaFile)MediaFile.ReadFromData (written, Path (carrier)).File!;
			using var rereadOwner = reread as IDisposable;
			var expected = Fresh (carrier, original, edit);
			Assert.AreEqual (Describe (expected), Describe (reread), $"{save}: {edit}");
			AssertOneTagAtMost (written, carrier, edit, $"{save}: {edit}");
		}
	}

	[TestMethod]
	[DynamicData (nameof (CarrierEdits))]
	public void SecondSave_WritesWhatAFreshReadOfTheFirstSaveWrites (string carrier, string edit)
	{
		// #195's repro is edit "null-v2" then "new-v2": the first save removes the stack, the second adds a tag.
		foreach (var second in Seconds) {
			var files = new MockFileSystem ();
			files.AddFile (Path (carrier), Stacked (carrier));
			var file = (IMediaFile)MediaFile.Read (Path (carrier), files).File!;
			using var owner = file as IDisposable;
			Apply (file, edit);
			Assert.IsTrue (Save (file, "inplace", carrier, files, null).IsSuccess, edit);
			var first = files.ReadAllBytes (Path (carrier));

			Apply (file, second);
			Assert.IsTrue (Save (file, "inplace", carrier, files, null).IsSuccess, edit + " then " + second);
			var same = files.ReadAllBytes (Path (carrier));

			var freshFiles = new MockFileSystem ();
			freshFiles.AddFile (Path (carrier), first);
			var fresh = (IMediaFile)MediaFile.Read (Path (carrier), freshFiles).File!;
			using var freshOwner = fresh as IDisposable;
			Apply (fresh, second);
			Assert.IsTrue (Save (fresh, "other", carrier, freshFiles, null).IsSuccess);
			var expected = freshFiles.ReadAllBytes ("/other." + carrier);

			Assert.AreEqual (Convert.ToHexString (System.Security.Cryptography.SHA256.HashData (expected)),
				Convert.ToHexString (System.Security.Cryptography.SHA256.HashData (same)),
				$"{edit} then {second}: the same object wrote {same.Length} bytes, a fresh read of the first save {expected.Length}");
		}
	}

	[TestMethod]
	[DynamicData (nameof (CarrierNames))]
	public void SaveAfterAnEditSave_ThatRestoresTheReadValues_WritesThem (string carrier)
	{
		// After an edit save the file holds one tag: a later save whose tag renders as the stack did when read is a change
		// from that one tag, not a save with no edit, so it writes the values and not the bytes of the stack that was read.
		var files = new MockFileSystem ();
		files.AddFile (Path (carrier), Stacked (carrier));
		var file = (IMediaFile)MediaFile.Read (Path (carrier), files).File!;
		using var owner = file as IDisposable;
		Id3v2 (file)!.SetUserText ("ADDED", "x");
		if (Id3v1 (file) is { } v1)
			v1.Title = "V1Edited";
		Assert.IsTrue (Save (file, "inplace", carrier, files, null).IsSuccess);
		Id3v2 (file)!.SetUserText ("ADDED", null);
		if (Id3v1 (file) is { } again)
			again.Title = "V1Outer";
		Assert.IsTrue (Save (file, "inplace", carrier, files, null).IsSuccess);

		var reread = (IMediaFile)MediaFile.ReadFromData (files.ReadAllBytes (Path (carrier)), Path (carrier)).File!;
		using var rereadOwner = reread as IDisposable;
		Assert.IsNull (Id3v2 (reread)!.GetUserText ("ADDED"));
		Assert.AreEqual ("InnerAlbum", Id3v2 (reread)!.Album);
		if (Id3v1 (reread) is { } readV1)
			Assert.AreEqual ("V1Outer", readV1.Title);
	}

	[TestMethod]
	public void Repro_Issue195_RemoveTheOuterTag_ThenTagAgain ()
	{
		var files = new MockFileSystem ();
		files.AddFile ("/in.mp3", Stacked ("mp3", run: false));
		var file = (Mp3File)MediaFile.Read ("/in.mp3", files).File!;
		file.Id3v2Tag = null;
		Assert.IsTrue (file.SaveToFile (files).IsSuccess);
		var first = files.ReadAllBytes ("/in.mp3");
		file.Id3v2Tag = new Id3v2Tag { Title = "New" };
		Assert.IsTrue (file.SaveToFile (files).IsSuccess);

		var fresh = (Mp3File)MediaFile.ReadFromData (first, "/in.mp3").File!;
		Assert.IsNull (fresh.Id3v2Tag, "the first save left an inner tag behind");
		fresh.Id3v2Tag = new Id3v2Tag { Title = "New" };
		CollectionAssert.AreEqual (fresh.Render (first).ToArray (), files.ReadAllBytes ("/in.mp3"));
	}

	[TestMethod]
	[DynamicData (nameof (CarrierNames))]
	public void Detection_LooksPastTheWholeStack (string carrier)
	{
		// The inner tag is larger than detection's search past a tag, so only a walk of the stack finds the stream.
		var big = new Id3v2Tag (Id3v2Version.V24) { Title = "Inner" };
		big.AddPicture (new PictureFrame ("image/png", PictureType.Other, "big", new byte[96 * 1024]));
		var bytes = Nesting.Concat (OuterTag ().Render (64).ToArray (), big.Render (0).ToArray (), Payload (carrier));
		var expected = carrier switch { "mp3" => MediaFormat.Mp3, "aac" => MediaFormat.Aac, _ => MediaFormat.MpegPs };

		var fromData = MediaFile.ReadFromData (bytes);
		var fromStream = MediaFile.Read (new MemoryStream (bytes, writable: false));

		Assert.AreEqual (expected, (fromData.File as IMediaFile)?.Format, fromData.Error);
		Assert.AreEqual (expected, (fromStream.File as IMediaFile)?.Format, fromStream.Error);
		Assert.AreEqual ("OuterTitle", ((IMediaFile)fromStream.File!).Tag!.Title);
	}

	[TestMethod]
	[DynamicData (nameof (CarrierNames))]
	public void Hostile_TruncatedOrFlippedStacks_NeverThrow (string carrier)
	{
		var valid = Nesting.Concat (
			new Id3v2Tag (Id3v2Version.V23) { Title = "A" }.Render (0).ToArray (),
			new Id3v2Tag (Id3v2Version.V24) { Album = "B" }.Render (0).ToArray (),
			new Id3v2Tag (Id3v2Version.V24) { Artist = "C" }.Render (4).ToArray (),
			Payload (carrier).AsSpan (0, carrier == "mpg" ? Payload (carrier).Length : 2048).ToArray (),
			Id3v1Carriers.Contains (carrier) ? Run () : []);
		var head = 3 * Id3v2Header.HeaderSize + 64;

		void ReadAll (byte[] data)
		{
			using var a = MediaFile.ReadFromData (data, Path (carrier)).File as IDisposable;
			using var b = MediaFile.Read (new MemoryStream (data, writable: false), Path (carrier)).File as IDisposable;
			using var c = MediaFile.Read (new MemoryStream (data, writable: false), new MediaReadOptions { SkipPictures = true }, Path (carrier)).File as IDisposable;
		}

		Hostile.EveryTruncation (valid, ReadAll, step: 7);
		Hostile.ByteFlips (valid, ReadAll, start: 0, length: head);
		Hostile.ByteFlips (valid, ReadAll, start: valid.Length - 260, length: 260);
	}

	[TestMethod]
	[DoNotParallelize]
	[DynamicData (nameof (CarrierNames))]
	public void ManyTinyStackedTags_ReadInLinearAllocation (string carrier)
	{
		// Thousands of one-frame tags, each with a TXXX of its own: the merge keeps every one, and must not rescan.
		static byte[] Tiny (int index) =>
			TestBuilders.Id3v2.CreateTagWithFrames (4, ("TXXX", "\0d" + index.ToString (System.Globalization.CultureInfo.InvariantCulture) + "\0v"));

		byte[] Build (int count)
		{
			using var all = new MemoryStream ();
			for (var i = 0; i < count; i++)
				all.Write (Tiny (i));
			all.Write (Payload (carrier));
			return all.ToArray ();
		}

		Bounds.AssertLinearAllocation (Build, data => {
			using var _ = MediaFile.ReadFromData (data, Path (carrier)).File as IDisposable;
		}, 1500, runs: 2);
	}

	[TestMethod]
	public void SkipPictures_TruncatedLeadingId3v2Tag_StopsAfterFirstTagWithoutCopyingAudio ()
	{
		// Truncated leading ID3v2.4 header claiming 10000 bytes (larger than the whole buffer), followed by one TIT2
		// frame and an embedded "ID3" tag inside the truncated payload: both ReadStack and CopyStackWithoutPictures
		// must stop after the truncated outer tag and not copy trailing bytes.
		var frame = TestBuilders.Id3v2.CreateTextFrame ("TIT2", "Cut", 4);
		var header = TestBuilders.Id3v2.CreateHeader (4, 10000);
		var trailingTag = new Id3v2Tag (Id3v2Version.V24) { Album = "InsideTruncated" }.Render (0).ToArray ();
		var audio = new byte[4096];
		Array.Fill (audio, (byte)0xAA);
		byte[] bytes = [.. header, .. frame, .. trailingTag, .. audio];

		var full = Id3v2Tag.ReadStack (bytes, new InflateBudget (), out var fullTags);
		using var stream = new MemoryStream (bytes, writable: false);
		var stripped = Id3v2Tag.CopyStackWithoutPictures (stream, bytes.Length);
		stream.Position = 0;
		var skip = Id3v2Tag.ReadStackWithoutPictures (stream, bytes.Length, out var skipTags, out _);

		Assert.IsTrue (full.IsSuccess, full.Error);
		Assert.IsTrue (skip.IsSuccess, skip.Error);
		Assert.AreEqual (1, fullTags);
		Assert.AreEqual (1, skipTags);
		Assert.AreEqual (full.BytesConsumed, stripped.Consumed);
		Assert.IsNull (skip.Tag!.Album);
		Assert.IsLessThan (512, stripped.Bytes.Length, "must not copy trailing bytes");
	}

	[TestMethod]
	public void SkipPictures_V24OuterTagWithFooterFlagAndNoFooterFollowedByInnerTag_KeepsInnerTag ()
	{
		// ID3v2.4 outer tag sets the Footer flag (0x10) but has no "3DI" footer bytes; an inner tag follows immediately.
		var outer = new Id3v2Tag (Id3v2Version.V24) { Title = "Outer" }.Render (0).ToArray ();
		outer[5] |= (byte)Id3v2HeaderFlags.Footer;
		var inner = new Id3v2Tag (Id3v2Version.V24) { Album = "Inner" }.Render (0).ToArray ();
		byte[] bytes = [.. outer, .. inner];

		var full = Id3v2Tag.ReadStack (bytes, new InflateBudget (), out var fullTags);
		using var stream = new MemoryStream (bytes, writable: false);
		var skip = Id3v2Tag.ReadStackWithoutPictures (stream, bytes.Length, out var skipTags, out _);

		Assert.IsTrue (full.IsSuccess, full.Error);
		Assert.IsTrue (skip.IsSuccess, skip.Error);
		Assert.AreEqual (2, fullTags);
		Assert.AreEqual (2, skipTags);
		Assert.AreEqual (full.BytesConsumed, skip.BytesConsumed);
		Assert.AreEqual ("Outer", skip.Tag!.Title);
		Assert.AreEqual ("Inner", skip.Tag.Album);
	}

	[TestMethod]
	public void SkipPictures_ValidOuterTagFollowedByTruncatedInnerTag_StopsBeforeTruncatedInnerTag ()
	{
		// Complete outer tag followed by a truncated inner tag (declares 500 bytes, only one frame present).
		// ReadStack ignores the incomplete inner tag; ReadStackWithoutPictures must agree.
		var outer = new Id3v2Tag (Id3v2Version.V24) { Title = "Outer" }.Render (0).ToArray ();
		var truncatedInner = (byte[])[.. TestBuilders.Id3v2.CreateHeader (4, 500), .. TestBuilders.Id3v2.CreateTextFrame ("TALB", "CutInner", 4)];
		byte[] bytes = [.. outer, .. truncatedInner];

		var full = Id3v2Tag.ReadStack (bytes, new InflateBudget (), out var fullTags);
		using var stream = new MemoryStream (bytes, writable: false);
		var skip = Id3v2Tag.ReadStackWithoutPictures (stream, bytes.Length, out var skipTags, out _);

		Assert.IsTrue (full.IsSuccess, full.Error);
		Assert.IsTrue (skip.IsSuccess, skip.Error);
		Assert.AreEqual (1, fullTags);
		Assert.AreEqual (1, skipTags);
		Assert.AreEqual (full.BytesConsumed, skip.BytesConsumed);
		Assert.AreEqual ("Outer", skip.Tag!.Title);
		Assert.IsNull (skip.Tag.Album, "must not materialize a truncated inner tag");
	}

	[TestMethod]
	public void SkipPictures_V24TagEndingAtLimitWith3diPastLimit_MatchesSpanRead ()
	{
		// Complete v2.4 tag (Footer flag set, 10 bytes padding, FooterOffset = 20) inside a 20-byte limit,
		// with "3DI" sitting past the limit in the underlying stream: must not peek past limit.
		var tag = TestBuilders.Id3v2.CreateHeader (4, 10);
		tag[5] |= (byte)Id3v2HeaderFlags.Footer;
		byte[] body = new byte[10];
		byte[] pastLimit = [(byte)'3', (byte)'D', (byte)'I', 4, 0, 0, 0, 0, 0, 10, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
		byte[] streamBytes = [.. tag, .. body, .. pastLimit];
		const int limit = 20;

		var full = Id3v2Tag.ReadStack (streamBytes.AsSpan (0, limit), new InflateBudget (), out var fullTags);
		using var stream = new MemoryStream (streamBytes, writable: false);
		var skip = Id3v2Tag.ReadStackWithoutPictures (stream, limit, out var skipTags, out _);

		Assert.IsTrue (full.IsSuccess, full.Error);
		Assert.IsTrue (skip.IsSuccess, skip.Error);
		Assert.AreEqual (fullTags, skipTags);
		Assert.AreEqual (full.BytesConsumed, skip.BytesConsumed);
		Assert.AreEqual (limit, skip.BytesConsumed);
	}

	// A stack the edit changed is one tag now; a stack it did not change is kept as it was, so a save writes it back.
	static void AssertOneTagAtMost (byte[] written, string carrier, string edit, string label)
	{
		var head = TagSizeAt (written, 0);
		// A carrier with no ID3v1 run takes the v1-title edit as an artist edit (Apply).
		var hasRun = Id3v1Carriers.Contains (carrier);
		var changesId3v2 = edit != "none" && (edit != "v1-title" || !hasRun);
		var changesId3v1 = edit is "title" or "clear" or "v1-title";
		if (head is int size)
			Assert.AreEqual (changesId3v2, TagSizeAt (written, size) is null, $"{label}: a changed stack is one ID3v2 tag, an unchanged one stays");
		// A run the edit left blank is dropped (#269).
		if (hasRun)
			Assert.AreEqual (edit == "clear" ? 0 : changesId3v1 ? 1 : 2, Id3v1Run (written, head ?? 0), $"{label}: a changed ID3v1 run is one tag, an unchanged one stays");
	}

	// The size of the ID3v2 tag at offset at (ID3v2.4 structure §3.1, §3.4), or null when none starts there.
	static int? TagSizeAt (byte[] data, int at)
	{
		if (at + 10 > data.Length || data[at] != 'I' || data[at + 1] != 'D' || data[at + 2] != '3')
			return null;
		var size = 10 + (data[at + 6] << 21 | data[at + 7] << 14 | data[at + 8] << 7 | data[at + 9]);
		if (data[at + 3] == 4 && (data[at + 5] & 0x10) != 0)
			size += 10;
		return at + size <= data.Length ? size : null;
	}

	// How many 128-byte blocks that start with "TAG" end the data, down to floor.
	static int Id3v1Run (byte[] data, int floor)
	{
		var count = 0;
		for (var at = data.Length - 128; at >= floor && data.AsSpan (at, 3).SequenceEqual ("TAG"u8); at -= 128)
			count++;
		return count;
	}

	// What a fresh read of a file whose stack is one merged tag gives after the same edit: the edit applied to the merged
	// tag rendered alone.
	static IMediaFile Fresh (string carrier, byte[] original, string edit)
	{
		var file = (IMediaFile)MediaFile.ReadFromData (original, Path (carrier)).File!;
		Apply (file, edit);
		var tag = Id3v2 (file);
		var v1 = Id3v1 (file);
		// An ID3 tag the edit left empty is not written (#269).
		var bytes = Nesting.Concat (
			tag is { IsEmpty: false } ? tag.Render ().ToArray () : [],
			Payload (carrier),
			v1 is { IsEmpty: false } ? v1.Render ().ToArray () : []);
		(file as IDisposable)?.Dispose ();
		return (IMediaFile)MediaFile.ReadFromData (bytes, Path (carrier)).File!;
	}

	static string Describe (IMediaFile file)
	{
		var v2 = Id3v2 (file);
		var v1 = Id3v1 (file);
		return string.Join ("|",
			v2 is null ? "no v2" : $"{v2.Title}/{v2.Artist}/{v2.Album}/{v2.Year}/{v2.GetUserText ("SHARED")}/{v2.GetUserText ("INNERONLY")}/{v2.Comments.Count}/{v2.PictureFrames.Count}",
			v1 is null ? "no v1" : $"{v1.Title}/{v1.Artist}/{v1.Album}/{v1.Genre}");
	}

	static void Apply (IMediaFile file, string edit)
	{
		switch (edit) {
			case "none":
				break;
			case "title":
				file.Tag!.Title = "Edited";
				break;
			case "album-of-inner":
				Id3v2 (file)!.Album = "EditedAlbum";
				break;
			case "null-v2":
				SetId3v2 (file, null);
				break;
			case "new-v2":
				SetId3v2 (file, new Id3v2Tag { Title = "New" });
				break;
			case "clear":
				file.Tag!.Clear ();
				break;
			case "v1-title":
				if (Id3v1 (file) is { } v1)
					v1.Title = "V1Edited";
				else
					file.Tag!.Artist = "Edited";
				break;
			case "pictures-none":
				file.Tag!.Pictures = [];
				break;
			default:
				throw new ArgumentOutOfRangeException (nameof (edit), edit, null);
		}
	}

	static IMediaFile Open (string carrier, string entry, byte[] bytes, out MockFileSystem files)
	{
		files = new MockFileSystem ();
		files.AddFile (Path (carrier), bytes);
		var skip = new MediaReadOptions { SkipPictures = true };
		if (entry == "format-span") {
			return carrier switch {
				"mp3" => Mp3File.Read (bytes).File!,
				"aac" => AacFile.Read (bytes).File!,
				_ => MpegPsFile.Read (bytes).File!,
			};
		}

		var read = entry switch {
			"path" => MediaFile.Read (Path (carrier), files),
			"async-path" => MediaFile.ReadAsync (Path (carrier), files).GetAwaiter ().GetResult (),
			"stream" => MediaFile.Read (new MemoryStream (bytes, writable: false), Path (carrier)),
			"noseek" => MediaFile.Read (new NoSeek (bytes), Path (carrier)),
			"async-stream" => MediaFile.ReadAsync (new MemoryStream (bytes, writable: false), Path (carrier)).GetAwaiter ().GetResult (),
			"data" => MediaFile.ReadFromData (bytes, Path (carrier)),
			"skip-path" => MediaFile.Read (Path (carrier), skip, files),
			"skip-stream" => MediaFile.Read (new MemoryStream (bytes, writable: false), skip, Path (carrier)),
			"skip-data" => MediaFile.ReadFromData (bytes, skip, Path (carrier)),
			_ => throw new ArgumentOutOfRangeException (nameof (entry), entry, null),
		};
		Assert.IsTrue (read.IsSuccess, $"{entry}: {read.Error}");
		return (IMediaFile)read.File!;
	}

	static Id3v2Tag? Id3v2 (IMediaFile file) => file switch {
		Mp3File m => m.Id3v2Tag,
		AacFile a => a.Id3v2Tag,
		MpegPsFile p => p.Id3v2Tag,
		_ => throw new InvalidOperationException (file.GetType ().Name),
	};

	static Id3v1Tag? Id3v1 (IMediaFile file) => file switch {
		Mp3File m => m.Id3v1Tag,
		AacFile a => a.Id3v1Tag,
		MpegPsFile p => p.Id3v1Tag,
		_ => throw new InvalidOperationException (file.GetType ().Name),
	};

	static int Id3v2Size (IMediaFile file) => file switch {
		Mp3File m => m.Id3v2Size,
		AacFile a => a.Id3v2Size,
		MpegPsFile p => p.Id3v2Size,
		_ => throw new InvalidOperationException (file.GetType ().Name),
	};

	static void SetId3v2 (IMediaFile file, Id3v2Tag? tag)
	{
		switch (file) {
			case Mp3File m:
				m.Id3v2Tag = tag;
				break;
			case AacFile a:
				a.Id3v2Tag = tag;
				break;
			case MpegPsFile p:
				p.Id3v2Tag = tag;
				break;
		}
	}

	static FileWriteResult Save (IMediaFile file, string save, string carrier, MockFileSystem files, byte[]? original)
	{
		var path = Path (carrier);
		var other = "/other." + carrier;
		var source = original ?? files.ReadAllBytes (path);
		return (file, save) switch {
			(Mp3File m, "inplace") => m.SaveToFile (files),
			(Mp3File m, "async") => m.SaveToFileAsync (files).GetAwaiter ().GetResult (),
			(Mp3File m, "other") => m.SaveToFile (other, files),
			(Mp3File m, "span") => m.SaveToFile (path, source, files),
			(Mp3File m, "span-async") => m.SaveToFileAsync (path, source, files).GetAwaiter ().GetResult (),
			(AacFile a, "inplace") => a.SaveToFile (files),
			(AacFile a, "async") => a.SaveToFileAsync (files).GetAwaiter ().GetResult (),
			(AacFile a, "other") => a.SaveToFile (other, files),
			(AacFile a, "span") => a.SaveToFile (path, source, files),
			(AacFile a, "span-async") => a.SaveToFileAsync (path, source, files).GetAwaiter ().GetResult (),
			(MpegPsFile p, "inplace") => p.SaveToFile (files),
			(MpegPsFile p, "async") => p.SaveToFileAsync (files).GetAwaiter ().GetResult (),
			(MpegPsFile p, "other") => p.SaveToFile (other, files),
			(MpegPsFile p, "span") => p.SaveToFile (path, source, files),
			(MpegPsFile p, "span-async") => p.SaveToFileAsync (path, source, files).GetAwaiter ().GetResult (),
			_ => throw new InvalidOperationException (save),
		};
	}

	sealed class NoSeek (byte[] bytes) : Stream
	{
		readonly MemoryStream _inner = new (bytes, writable: false);

		public override bool CanRead => true;
		public override bool CanSeek => false;
		public override bool CanWrite => false;
		public override long Length => throw new NotSupportedException ();
		public override long Position { get => throw new NotSupportedException (); set => throw new NotSupportedException (); }
		public override void Flush () { }
		public override int Read (byte[] buffer, int offset, int count) => _inner.Read (buffer, offset, count);
		public override long Seek (long offset, SeekOrigin origin) => throw new NotSupportedException ();
		public override void SetLength (long value) => throw new NotSupportedException ();
		public override void Write (byte[] buffer, int offset, int count) => throw new NotSupportedException ();

		protected override void Dispose (bool disposing)
		{
			if (disposing)
				_inner.Dispose ();
			base.Dispose (disposing);
		}
	}
}
