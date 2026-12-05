// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Ape;
using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Tests.Aac;
using TagLibSharp2.Tests.Image;
using TagLibSharp2.Tests.Mpeg;
using static TagLibSharp2.Tests.Core.SpanSaveKit;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// A save drops an ID3 tag an edit leaves empty (#269): an ID3v2 tag must hold at least one frame (ID3v2.3.0 §3.3,
/// ID3v2.4.0 §4), and a blank ID3v1 tag says nothing. That holds whether the file was read with the tag or a view
/// created it, on the same object after a save and on a fresh read of the saved file, which write the same bytes. A tag
/// the file was read with empty is written back as it was: only an edit drops a tag. FLAC keeps its Vorbis comment, which
/// carries the vendor string the format requires, on both paths.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class EmptiedTagSaveTests
{
	static readonly Dictionary<string, Func<byte[]>> Fixtures = new () {
		[".mp3"] = () => AacTestBuilder.Mp3Frames (100),
		[".aac"] = () => AacTestBuilder.Adts (8),
		[".mpg"] = Program,
		[".dsf"] = () => TestBuilders.Dsf.CreateMinimal (),
		[".dff"] = () => TestBuilders.Dff.CreateMinimal (),
		[".flac"] = () => [.. TestBuilders.Flac.CreateMinimal (), .. Sound (4096)],
		// Read with a tag that holds a title: ID3v2.3 in front and ID3v1 at the end, where the format has them.
		[".v23.mp3"] = () => [.. Id3v23 ("Read"), .. AacTestBuilder.Mp3Frames (100), .. TestBuilders.Id3v1.CreateTag (title: "Read")],
		[".v23.aac"] = () => [.. Id3v23 ("Read"), .. AacTestBuilder.Adts (8), .. TestBuilders.Id3v1.CreateTag (title: "Read")],
		[".v23.mpg"] = () => [.. Id3v23 ("Read"), .. Program (), .. TestBuilders.Id3v1.CreateTag (title: "Read")],
		[".titled.dsf"] = () => DsfWith (Id3v23 ("Read")),
		[".titled.dff"] = () => Dff ([.. Id3v23 ("Read")]),
		// An APE tag beside the ID3 tags. Raw AAC reads it, so a Clear empties it with them and the save drops it too;
		// MP3 does not read APE, so there it is bytes after the audio that the save keeps as they are.
		[".ape.aac"] = () => [.. Id3v23 ("Read"), .. AacTestBuilder.Adts (8), .. new TagLibSharp2.Ape.ApeTag { Title = "Read" }.Render ().ToArray ()],
		[".ape.mp3"] = () => [.. Id3v23 ("Read"), .. AacTestBuilder.Mp3Frames (100), .. new TagLibSharp2.Ape.ApeTag { Title = "Read" }.Render ().ToArray ()],
	};

	// The first edit fills the tag, through a view that creates it on a tagless file; the second empties it.
	static readonly Dictionary<string, (Action<IMediaFile> First, Action<IMediaFile> Second)> Edits = new () {
		["title, then clear"] = (file => file.Tag!.Title = "T2", file => file.Tag!.Clear ()),
		["long title, then null"] = (file => file.Tag!.Title = new string ('L', 3000), file => file.Tag!.Title = null),
		["custom, then removed"] = (file => file.Tag!.SetCustomField ("EMPTIED", "One"), file => file.Tag!.RemoveCustomField ("EMPTIED")),
		["picture, then none"] = (file => file.Tag!.Pictures = [new ApePicture ("image/jpeg", PictureType.FrontCover, "c.jpg", new BinaryData (ImageTestBuilder.Jpeg ()))],
			file => file.Tag!.Pictures = []),
	};

	static readonly string[] Reads = ["path", "stream", "data"];
	static readonly string[] Saves = ["path", "path-async", "span", "span-async"];
	static readonly bool[] Places = [false, true];

	// A path save needs the source a path read keeps.
	public static IEnumerable<object[]> Rows () =>
		from fixture in Fixtures.Keys
		from read in Reads
		from save in Saves
		where read == "path" || save.StartsWith ("span", StringComparison.Ordinal)
		from edit in Edits.Keys
		from elsewhere in Places
		select new object[] { fixture, read, save, edit, elsewhere };

	[TestMethod]
	[DynamicData (nameof (Rows))]
	public async Task EmptiedAfterASave_WritesWhatAFreshReadWrites (string fixture, string read, string save, string edit, bool elsewhere) =>
		await SourcelessSaveTests.SecondSave (fixture, Fixtures[fixture] (), read, save, Edits[edit], elsewhere, edit);

	public static IEnumerable<object[]> Emptyings () =>
		from fixture in Fixtures.Keys
		where Extension (fixture) != ".flac"
		from edit in Edits.Keys
		select new object[] { fixture, edit };

	/// <summary>Each save of a tag an edit emptied writes no frameless ID3v2 tag and no blank ID3v1 tag.</summary>
	[TestMethod]
	[DynamicData (nameof (Emptyings))]
	public void EmptyingSave_WritesNoEmptyId3Tag (string fixture, string edit)
	{
		var (first, second) = Edits[edit];
		var files = new MockFileSystem ();
		var path = "/in" + Extension (fixture);
		files.AddFile (path, Fixtures[fixture] ());
		using (var file = (IMediaFile)MediaFile.Read (path, files).File!) {
			first (file);
			Assert.IsTrue (SavePath (file, null, sync: true, files).Result.IsSuccess);
			second (file);
			Assert.IsTrue (SavePath (file, null, sync: true, files).Result.IsSuccess);
		}

		using var saved = (IMediaFile)MediaFile.Read (path, files).File!;
		foreach (var name in new[] { "Id3v2Tag", "Id3v1Tag", "ApeTag" }) {
			if (saved.GetType ().GetProperty (name)?.GetValue (saved) is Tag tag)
				Assert.IsFalse (tag.IsEmpty, $"{fixture}, {edit}: the saved file holds an empty {name}");
		}
	}

	// Files read with a frameless ID3v2 tag, and where the format has one, a blank ID3v1 tag.
	static readonly Dictionary<string, Func<byte[]>> ReadEmpty = new () {
		[".mp3"] = () => [.. TestBuilders.Id3v2.CreateTagWithPadding (3, 1024), .. AacTestBuilder.Mp3Frames (100), .. TestBuilders.Id3v1.CreateTag ()],
		[".aac"] = () => [.. TestBuilders.Id3v2.CreateTagWithPadding (3, 1024), .. AacTestBuilder.Adts (8), .. TestBuilders.Id3v1.CreateTag ()],
		[".mpg"] = () => [.. TestBuilders.Id3v2.CreateTagWithPadding (3, 1024), .. Program (), .. TestBuilders.Id3v1.CreateTag ()],
		[".dsf"] = () => DsfWith (TestBuilders.Id3v2.CreateTagWithPadding (3, 1024)),
		[".dff"] = () => Dff (TestBuilders.Id3v2.CreateTagWithPadding (3, 1024)),
	};

	public static IEnumerable<object[]> ReadEmptyRows () => ReadEmpty.Keys.Select (key => new object[] { key });

	/// <summary>A save with no edit of a file read with an empty tag writes it back byte for byte (rule 5).</summary>
	[TestMethod]
	[DynamicData (nameof (ReadEmptyRows))]
	public void NoEditSave_OfAFileReadWithAnEmptyTag_IsByteForByte (string fixture)
	{
		var original = ReadEmpty[fixture] ();
		var files = new MockFileSystem ();
		var path = "/in" + fixture;
		files.AddFile (path, original);
		using (var file = (IMediaFile)MediaFile.Read (path, files).File!)
			Assert.IsTrue (SavePath (file, null, sync: true, files).Result.IsSuccess);

		CollectionAssert.AreEqual (original, files.ReadAllBytes (path), fixture);
	}

	/// <summary>A value set and cleared again on a tag read empty writes the empty tag back: it is no edit (rule 5).</summary>
	[TestMethod]
	[DynamicData (nameof (ReadEmptyRows))]
	public void ValueWrittenBack_OnATagReadEmpty_KeepsTheTag (string fixture)
	{
		var files = new MockFileSystem ();
		var path = "/in" + fixture;
		files.AddFile (path, ReadEmpty[fixture] ());
		using (var file = (IMediaFile)MediaFile.Read (path, files).File!) {
			file.Tag!.Title = "T";
			file.Tag.Title = null;
			Assert.IsTrue (SavePath (file, null, sync: true, files).Result.IsSuccess);
		}

		using var saved = (IMediaFile)MediaFile.Read (path, files).File!;
		Assert.IsNotNull (saved.GetType ().GetProperty ("Id3v2Tag")!.GetValue (saved), fixture);
	}

	// Files whose ID3v2 tag holds a picture and nothing else.
	static readonly Dictionary<string, Func<byte[]>> PictureOnly = new () {
		[".mp3"] = () => [.. PictureTag (), .. AacTestBuilder.Mp3Frames (100)],
		[".aac"] = () => [.. PictureTag (), .. AacTestBuilder.Adts (8)],
		[".mpg"] = () => [.. PictureTag (), .. Program ()],
		[".dsf"] = () => DsfWith (PictureTag ()),
		[".dff"] = () => Dff (PictureTag ()),
	};

	public static IEnumerable<object[]> PictureOnlyRows () => PictureOnly.Keys.Select (key => new object[] { key });

	/// <summary>
	/// A SkipPictures read of a tag that holds only a picture reads it empty, but the file does not hold it empty: its
	/// render drops the tag, as the full read's render does once its pictures are cleared.
	/// </summary>
	[TestMethod]
	[DynamicData (nameof (PictureOnlyRows))]
	public void SkipRead_OfAPictureOnlyTag_RendersAsTheClearedFullRead (string fixture)
	{
		var bytes = PictureOnly[fixture] ();
		var files = new MockFileSystem ();
		var path = "/in" + fixture;
		files.AddFile (path, bytes);
		using var full = (IMediaFile)MediaFile.Read (path, files).File!;
		full.Tag!.Pictures = [];
		using var skip = (IMediaFile)MediaFile.Read (path, new MediaReadOptions { SkipPictures = true }, files).File!;

		CollectionAssert.AreEqual (Render (full, bytes), Render (skip, bytes), fixture);
	}

	static byte[] Render (IMediaFile file, byte[] bytes) => file switch {
		TagLibSharp2.Mpeg.Mp3File mp3 => mp3.Render (bytes).ToArray (),
		TagLibSharp2.Aac.AacFile aac => aac.Render (bytes).ToArray (),
		TagLibSharp2.Mpeg.MpegPsFile mpg => mpg.Render (bytes).ToArray (),
		TagLibSharp2.Dsf.DsfFile dsf => dsf.Render ().ToArray (),
		TagLibSharp2.Dff.DffFile dff => dff.Render ().ToArray (),
		_ => throw new ArgumentException (file.GetType ().Name, nameof (file)),
	};

	static byte[] PictureTag ()
	{
		var tag = new Id3v2Tag (Id3v2Version.V23);
		tag.Pictures = [new ApePicture ("image/jpeg", PictureType.FrontCover, "c.jpg", new BinaryData (ImageTestBuilder.Jpeg ()))];
		return tag.Render ().ToArray ();
	}

	// Each way a save can end, and whether the object then moves on as a fresh read of the saved file would.
	static readonly string[] Ends = ["over the source", "elsewhere", "refused", "failed", "no edit"];
	static readonly string[] Tagged = [".v23.mp3", ".v23.aac", ".v23.mpg", ".titled.dsf", ".titled.dff", ".ape.aac", ".ape.mp3"];

	public static IEnumerable<object[]> BoundaryRows () =>
		from fixture in Tagged
		from end in Ends
		select new object[] { fixture, end };

	/// <summary>
	/// Only a successful save over the file that dropped an emptied tag moves the object on as a fresh read of the saved
	/// file would: the ID3v2 tag stays, empty and v2.4, as a view creates one, and the blank ID3v1 tag leaves. A save
	/// elsewhere, a refused save, a failed save and a save with no edit leave the tags as they were.
	/// </summary>
	[TestMethod]
	[DynamicData (nameof (BoundaryRows))]
	public void DroppedTag_MovesTheObjectOn_OnlyAfterASaveOverTheFile (string fixture, string end)
	{
		var files = new MockFileSystem ();
		var path = "/in" + Extension (fixture);
		files.AddFile (path, Fixtures[fixture] ());
		using var file = (IMediaFile)(end == "refused" ? MediaFile.Read (path, new MediaReadOptions { SkipPictures = true }, files) : MediaFile.Read (path, files)).File!;
		var id3v2 = (Id3v2Tag)file.GetType ().GetProperty ("Id3v2Tag")!.GetValue (file)!;
		var id3v1 = file.GetType ().GetProperty ("Id3v1Tag")?.GetValue (file);
		if (end != "no edit")
			file.Tag!.Clear ();

		var result = end switch {
			"elsewhere" => SavePath (file, "/other" + Extension (fixture), sync: true, files).Result,
			"failed" => SavePath (file, path, sync: true, new MoveFails (files)).Result,
			_ => SavePath (file, path, sync: true, files).Result,
		};

		Assert.AreEqual (end is "over the source" or "elsewhere" or "no edit", result.IsSuccess, $"{fixture}, {end}: {result.Error}");
		Assert.AreSame (id3v2, file.GetType ().GetProperty ("Id3v2Tag")!.GetValue (file), $"{fixture}, {end}: the ID3v2 tag stays the object's");
		var movedOn = end == "over the source";
		Assert.AreEqual (movedOn ? 4 : 3, id3v2.Version, $"{fixture}, {end}: the ID3v2 tag is a new v2.4 tag only after a save over the file");
		if (id3v1 is not null)
			Assert.AreEqual (movedOn ? null : id3v1, file.GetType ().GetProperty ("Id3v1Tag")!.GetValue (file), $"{fixture}, {end}: the ID3v1 tag");
	}

	[TestMethod]
	public void MpegPs_UnparsedPrependedTagWithEmptiedId3v2_SecondNoEditSaveKeepsUnparsedTag ()
	{
		// Unsupported ID3v2 version 9 header: MpegPsFile keeps it as an unparsed prepended tag (Id3v2Size > 0, _readId3v2 == null).
		byte[] unparsed = [(byte)'I', (byte)'D', (byte)'3', 9, 0, 0, 0, 0, 0, 4, 0xDE, 0xAD, 0xBE, 0xEF];
		byte[] bytes = [.. unparsed, .. Program ()];
		var files = new MockFileSystem ();
		files.AddFile ("/unparsed.mpg", bytes);

		using var mpg = TagLibSharp2.Mpeg.MpegPsFile.ReadFromFile ("/unparsed.mpg", files).File!;
		Assert.AreEqual (unparsed.Length, mpg.Id3v2Size);
		Assert.IsNull (mpg.Id3v2Tag);

		mpg.Id3v2Tag = new Id3v2Tag (Id3v2Version.V24) { Title = "Temp" };
		mpg.Id3v2Tag.Clear ();
		Assert.IsTrue (mpg.SaveToFile (files).IsSuccess);
		CollectionAssert.AreEqual (bytes, files.ReadAllBytes ("/unparsed.mpg"));

		// A second save with no edits must still keep the unparsed prepended bytes rather than replacing them with a frameless tag.
		Assert.IsTrue (mpg.SaveToFile (files).IsSuccess);
		CollectionAssert.AreEqual (bytes, files.ReadAllBytes ("/unparsed.mpg"));
	}

	[TestMethod]
	[DataRow (".mp3", "Id3v2Tag")]
	[DataRow (".aac", "Id3v2Tag")]
	[DataRow (".mpg", "Id3v2Tag")]
	[DataRow (".dsf", "Id3v2Tag")]
	[DataRow (".dff", "Id3v2Tag")]
	[DataRow (".ape", "ApeTag")]
	[DataRow (".mpc", "ApeTag")]
	[DataRow (".wv", "ApeTag")]
	[DataRow (".m4a", "Tag")]
	[DataRow (".wav", "Id3v2Tag")]
	[DataRow (".aiff", "Id3v2Tag")]
	[DataRow (".flac", "VorbisComment")]
	public void ViewCreatedTagWrittenOverSource_StaysAttachedAfterClearingThroughView (string extension, string storedProperty)
	{
		var fixtureKey = extension switch {
			".ape" => "ape",
			".mpc" => "mpc",
			".wv" => "wv",
			".m4a" => "m4a",
			".wav" => "wav",
			".aiff" => "aiff",
			".flac" => "flac",
			_ => null,
		};
		var bytes = fixtureKey is not null
			? TaglessFixtures.All[fixtureKey].Build ()
			: Fixtures[extension] ();

		var files = new MockFileSystem ();
		var path = "/created" + extension;
		files.AddFile (path, bytes);

		using var file = (IMediaFile)MediaFile.Read (path, files).File!;
		// Hold the view across the save so a TagCreation cleared by _creation = null instead of _creation?.Written ()
		// would still think it owns the tag and drop it on the clear below. Use Album so AIFF creates Id3v2Tag (Title goes to NAME).
		var view = file.Tag!;
		view.Album = "Written";
		Assert.IsTrue (SavePath (file, null, sync: true, files).Result.IsSuccess);

		var prop = file.GetType ().GetProperty (storedProperty)!;
		var held = prop.GetValue (file);
		Assert.IsNotNull (held);

		// Clearing through the view must keep the written tag instance attached, matching a fresh read of the saved file.
		view.Album = null;
		Assert.AreSame (held, prop.GetValue (file));
	}

	[TestMethod]
	public void Dsf_ReadFromMemory_SpanSaveOverDescribedFileWithEmptyOriginalData_DetectsOverwrite ()
	{
		var bytes = DsfWith (Id3v23 ("Read"));
		var files = new MockFileSystem ();
		files.AddFile ("/mem.dsf", bytes);

		using var dsf = TagLibSharp2.Dsf.DsfFile.Read (bytes).File!;
		Assert.AreEqual (3, dsf.Id3v2Tag!.Version);
		dsf.Id3v2Tag.Clear ();

		// SaveToFile(path, originalData) ignores originalData when read from memory; overwrite detection must compare held bytes.
		var save = dsf.SaveToFile ("/mem.dsf", ReadOnlySpan<byte>.Empty, files);
		Assert.IsTrue (save.IsSuccess, save.Error);
		Assert.AreEqual (4, dsf.Id3v2Tag.Version);
	}

	// A file system whose rename fails, so an atomic save fails after it wrote its temporary file.
	sealed class MoveFails (MockFileSystem inner) : IFileSystem
	{
		public bool FileExists (string path) => inner.FileExists (path);
		public Stream OpenRead (string path) => inner.OpenRead (path);
		public Stream OpenReadWrite (string path) => inner.OpenReadWrite (path);
		public Stream Create (string path) => inner.Create (path);
		public byte[] ReadAllBytes (string path) => inner.ReadAllBytes (path);
		public Task<byte[]> ReadAllBytesAsync (string path, CancellationToken cancellationToken = default) => inner.ReadAllBytesAsync (path, cancellationToken);
		public void WriteAllBytes (string path, ReadOnlySpan<byte> data) => throw new IOException ("injected write failure");
		public Task WriteAllBytesAsync (string path, ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default) => throw new IOException ("injected write failure");
		public void Delete (string path) => inner.Delete (path);
		public void Move (string sourcePath, string destinationPath) => throw new IOException ("injected rename failure");
		public string? GetDirectoryName (string path) => inner.GetDirectoryName (path);
		public string GetFileName (string path) => inner.GetFileName (path);
		public string CombinePath (string path1, string path2) => inner.CombinePath (path1, path2);
	}

	static byte[] Program () =>
		MpegPsTestBuilder.ProgramStream (new MpegPsTestBuilder.Options { VideoFrames = 1, AudioFrames = 0, AudioKind = MpegPsTestBuilder.Audio.None });

	static byte[] Id3v23 (string title) => new Id3v2Tag (Id3v2Version.V23) { Title = title }.Render ().ToArray ();

	// A DSF file with the tag bytes at its end: the DSD chunk's total size (offset 12) and metadata pointer (offset 20).
	static byte[] DsfWith (byte[] tag)
	{
		var minimal = TestBuilders.Dsf.CreateMinimal ();
		byte[] file = [.. minimal, .. tag];
		BinaryPrimitives.WriteUInt64LittleEndian (file.AsSpan (12), (ulong)file.Length);
		BinaryPrimitives.WriteUInt64LittleEndian (file.AsSpan (20), (ulong)minimal.Length);
		return file;
	}

	// A DFF file with an "ID3 " chunk holding the tag bytes after its chunks, and the FRM8 size (offset 4) that counts it.
	static byte[] Dff (byte[] tag)
	{
		var minimal = TestBuilders.Dff.CreateMinimal ();
		var chunk = new byte[12 + tag.Length + (tag.Length & 1)];
		"ID3 "u8.CopyTo (chunk);
		BinaryPrimitives.WriteUInt64BigEndian (chunk.AsSpan (4), (ulong)tag.Length);
		tag.CopyTo (chunk, 12);
		byte[] file = [.. minimal, .. chunk];
		BinaryPrimitives.WriteUInt64BigEndian (file.AsSpan (4), (ulong)(file.Length - 12));
		return file;
	}
}
