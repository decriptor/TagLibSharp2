// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Aiff;
using TagLibSharp2.Core;
using TagLibSharp2.Id3;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Matroska;
using TagLibSharp2.Mp4;
using TagLibSharp2.Riff;
using TagLibSharp2.Tests.Aac;
using TagLibSharp2.Tests.Image;
using TagLibSharp2.Tests.Kit;
using TagLibSharp2.Tests.Matroska;
using TagLibSharp2.Tests.Riff;
using static TagLibSharp2.Tests.Core.SpanSaveKit;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// An object read from a stream or from data, which has no source path, saves again as one read from a path does
/// (#280). A save over the file it describes (the span save is handed that file's bytes, a path save of an object
/// that holds its bytes finds them at the path) leaves it describing what it wrote, so the next save is accepted and
/// writes what a fresh read of the saved file, given the next edit, writes. A save to another file leaves it describing
/// the file it read, so the next save there writes what a fresh read of that file, given both edits, writes.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class SourcelessSaveTests
{
	static readonly string[] Reads = ["stream", "async-stream", "noseek", "data"];
	static readonly string[] SpanSaves = ["span", "span-async"];
	static readonly string[] PathSaves = ["path", "path-async"];
	static readonly bool[] Places = [false, true];

	// Files whose path save writes from the bytes the object holds, after a read with no source.
	static readonly Dictionary<string, Func<byte[]>> Held = new () {
		[".jpg"] = () => ImageTestBuilder.Jpeg (),
		[".png"] = () => ImageTestBuilder.Png (
			ImageTestBuilder.PngChunk ("IHDR", [0, 0, 0, 2, 0, 0, 0, 3, 8, 0, 0, 0, 0]),
			ImageTestBuilder.PngChunk ("IDAT", new byte[64]),
			ImageTestBuilder.PngChunk ("IEND", [])),
		[".info.wav"] = WavWithInfoTitle,
		[".wma"] = () => TagLibSharp2.Tests.Asf.AsfTestBuilder.CreateMinimalWma (),
		[".aif"] = AiffWithId3v23Title,
		[".ape"] = Fixtures[".ape"].Build,
		[".mpc"] = Fixtures[".mpc"].Build,
		[".wv"] = Fixtures[".wv"].Build,
		[".aa"] = Fixtures[".aa"].Build,
		[".untagged.dff"] = () => TestBuilders.Dff.CreateMinimal (),
	};

	// Each pair of edits: the first changes the file's length, so a save that kept the read's layout is refused or
	// copies the payload from the wrong offsets; the second is checked against a fresh read.
	static readonly Dictionary<string, (Action<IMediaFile> First, Action<IMediaFile> Second)> Edits = new () {
		["grow"] = (file => Retitle (file, new string ('G', 3000)), file => Retitle (file, "Second")),
		["clear"] = (file => file.Tag!.Clear (), file => Retitle (file, "Second")),
		["empty"] = (file => file.Tag!.Title = null, file => Retitle (file, new string ('L', 300))),
		["set, then cleared"] = (file => Retitle (file, "First"), file => file.Tag!.Title = null),
		["performers, then a long title"] = (file => file.Tag!.Performers = ["P1", "P2"], file => Retitle (file, new string ('T', 3000))),
		["title, then the tag removed"] = (file => Retitle (file, "First"), RemoveTags),
		["custom, then title"] = (file => file.Tag!.SetCustomField ("SOURCELESS", "One"), file => Retitle (file, "Second")),
		// A Clear that leaves the file a tag of another kind, then a field only the dropped tag held: a fresh read's view
		// stores it only where that file can (an MP3 left with an ID3v1 tag has no custom fields), and so does this one.
		["clear, then custom"] = (file => file.Tag!.Clear (), file => file.Tag!.SetCustomField ("SOURCELESS", "One")),
	};

	// "TAG", then 30 + 30 + 30 + 4 + 30 bytes of NUL and genre 255 (no genre), as sample_replaygain.mp3 holds it.
	static byte[] BlankId3v1 ()
	{
		var tag = new byte[128];
		"TAG"u8.CopyTo (tag);
		tag[127] = 0xFF;
		return tag;
	}

	// Formats whose span save SpanSaveKit does not cover, and an AVI with an ID3 chunk a save can empty.
	static readonly Dictionary<string, Func<byte[]>> MoreSpans = new () {
		[".id3.avi"] = AviWithId3v23Title,
		// TagLib#'s taglib-samples/sample_replaygain.mp3 ends with an ID3v1 tag that is all NUL with genre 255, which a
		// Clear keeps, as the read found it blank (#269).
		[".blankv1.mp3"] = () => [.. new Id3v2Tag { Title = "Title" }.Render ().Span, .. AacTestBuilder.Mp3Frames (100), .. BlankId3v1 ()],
		[".untagged.dff"] = () => TestBuilders.Dff.CreateMinimal (),
		[".titled.m4a"] = () => Titled (TestBuilders.Mp4.CreateMinimalM4a (Mp4CodecType.Aac), ".m4a"),
		[".titled.mkv"] = () => Titled (MoreSpans![".mkv"] (), ".mkv"),
		[".m4a"] = () => TestBuilders.Mp4.CreateMinimalM4a (Mp4CodecType.Aac),
		[".mkv"] = () => MatroskaFileTests.Matroska (MatroskaFileTests.Master (MatroskaIds.Segment,
			MatroskaFileTests.Master (MatroskaIds.Info, MatroskaFileTests.Element (0x4D80, "app"u8), MatroskaFileTests.Element (0x5741, "app"u8)),
			MatroskaFileTests.Master (MatroskaIds.Cluster, [1]))),
	};

	public static IEnumerable<object[]> SpanRows () =>
		from fixture in Fixtures.Keys.Concat (MoreSpans.Keys)
		from read in Reads
		from save in SpanSaves
		from edit in Edits.Keys
		from elsewhere in Places
		select new object[] { fixture, read, save, edit, elsewhere };

	// An audio file read from a stream that can seek leaves its payload there, so its path save fails: it has no source
	// to copy it from. An image keeps its bytes.
	public static IEnumerable<object[]> PathRows () =>
		from fixture in Held.Keys
		from read in Reads
		where Extension (fixture) is ".jpg" or ".png" || read is "noseek" or "data"
		from save in PathSaves
		from edit in Edits.Keys
		from elsewhere in Places
		select new object[] { fixture, read, save, edit, elsewhere };

	[TestMethod]
	[DynamicData (nameof (SpanRows))]
	public async Task SpanSave_AfterASave_WritesWhatAFreshReadWrites (string fixture, string read, string save, string edit, bool elsewhere) =>
		await SecondSave (fixture, Fixtures.TryGetValue (fixture, out var kit) ? kit.Build () : MoreSpans[fixture] (), read, save, Edits[edit], elsewhere, edit);

	[TestMethod]
	[DynamicData (nameof (PathRows))]
	public async Task PathSave_AfterASave_WritesWhatAFreshReadWrites (string fixture, string read, string save, string edit, bool elsewhere) =>
		await SecondSave (fixture, Held[fixture] (), read, save, Edits[edit], elsewhere, edit);

	// The same bytes sit at both paths. An object with no source path takes the first file it saves over that holds the
	// bytes it describes as its source (#280), as it cannot tell it from a copy, so the bytes it read are refused for
	// the second copy, cleanly, and the bytes of the file it wrote are accepted (the SaveToFile remarks).
	[TestMethod]
	[DataRow (".mp3", "stream")]
	[DataRow (".mp3", "data")]
	[DataRow (".flac", "stream")]
	[DataRow (".flac", "data")]
	[DataRow (".aac", "stream")]
	[DataRow (".aac", "data")]
	public void SecondCopy_SourcelessRead_RefusesTheBytesItReadAfterTheFirstCopyBecameItsSource (string extension, string read)
	{
		var original = extension switch {
			".mp3" => Nesting.Concat (new Id3v2Tag (Id3v2Version.V23) { Title = "T" }.Render ().ToArray (), AacTestBuilder.Mp3Frames (8)),
			".flac" => TestBuilders.Flac.CreateMinimal (),
			_ => AacTestBuilder.Adts (16),
		};
		var files = new MockFileSystem ();
		files.AddFile ("/x1" + extension, original);
		files.AddFile ("/x2" + extension, original);
		using var file = Read (original, "song" + extension, read, files);
		file.Tag!.Title = new string ('T', 80);

		var first = SaveSpan (file, "/x1" + extension, original, sync: true, files).Result;
		var second = SaveSpan (file, "/x2" + extension, original, sync: true, files).Result;
		var fromWritten = SaveSpan (file, "/x2" + extension, files.ReadAllBytes ("/x1" + extension), sync: true, files).Result;

		Assert.IsTrue (first.IsSuccess, first.Error);
		Assert.IsFalse (second.IsSuccess, "x1 held the bytes the object described, so it became its source");
		StringAssert.Contains (second.Error, "the file it last saved over its source");
		Assert.IsTrue (fromWritten.IsSuccess, fromWritten.Error);
		CollectionAssert.AreEqual (files.ReadAllBytes ("/x1" + extension), files.ReadAllBytes ("/x2" + extension));
	}

	// The first save goes over /in, or to /other when elsewhere, and each later save goes to the same place. Over /in,
	// each save is checked against a fresh read of the file the save before it wrote, given its edit, and a third save
	// checks that the second left the object describing what it wrote too; elsewhere, the second save is checked
	// against a fresh read of /in given both edits.
	internal static async Task SecondSave (
		string fixture, byte[] bytes, string read, string save, (Action<IMediaFile> First, Action<IMediaFile> Second) edits, bool elsewhere, string edit)
	{
		var extension = Extension (fixture);
		var source = "/in" + extension;
		var target = elsewhere ? "/other" + extension : source;
		var (first, second) = edits;
		Action<IMediaFile>[] steps = elsewhere ? [first, second] : [first, second, file => Retitle (file, "Third")];
		var files = new MockFileSystem ();
		files.AddFile (source, bytes);
		using var file = Read (bytes, source, read, files);

		var described = bytes;
		var pending = new List<Action<IMediaFile>> ();
		for (var step = 0; step < steps.Length; step++) {
			steps[step] (file);
			pending.Add (steps[step]);
			var saved = await Save (file, save, target, files.ReadAllBytes (elsewhere ? source : target), files);
			Assert.IsTrue (saved.IsSuccess, $"save {step + 1}: {saved.Error}");

			if (step > 0) {
				files.AddFile ("/fresh" + extension, described);
				using var fresh = (IMediaFile)MediaFile.Read ("/fresh" + extension, files).File!;
				foreach (var pendingEdit in pending)
					pendingEdit (fresh);
				var expected = await SavePath (fresh, "/expected" + extension, sync: true, files);
				Assert.IsTrue (expected.IsSuccess, expected.Error);
				CollectionAssert.AreEqual (files.ReadAllBytes ("/expected" + extension), files.ReadAllBytes (target),
					$"save {step + 1}: {fixture} read on {read}, {edit}, saved on {save}{(elsewhere ? " elsewhere" : "")}");
			}
			if (!elsewhere) {
				described = files.ReadAllBytes (target);
				pending.Clear ();
			}
		}
	}

	static IMediaFile Read (byte[] bytes, string name, string read, MockFileSystem files)
	{
		var result = read switch {
			"path" => MediaFile.Read (name, files),
			"stream" => MediaFile.Read (new MemoryStream (bytes, writable: false), name),
			"async-stream" => MediaFile.ReadAsync (new MemoryStream (bytes, writable: false), name).GetAwaiter ().GetResult (),
			"noseek" => MediaFile.Read (new NonSeekable (bytes), name),
			_ => MediaFile.ReadFromData (bytes, name),
		};
		Assert.IsTrue (result.IsSuccess, name + " " + read + ": " + result.Error);
		return (IMediaFile)result.File!;
	}

	static Task<FileWriteResult> Save (IMediaFile file, string save, string path, byte[] described, MockFileSystem files) => (file, save) switch {
		(Mp4File mp4, "span") => Task.FromResult (mp4.SaveToFile (path, described, files)),
		(Mp4File mp4, "span-async") => mp4.SaveToFileAsync (path, described, files),
		(MatroskaFile mkv, "span") => Task.FromResult (mkv.SaveToFile (path, described, files)),
		(MatroskaFile mkv, "span-async") => mkv.SaveToFileAsync (path, described, files),
		(_, "span") => SaveSpan (file, path, described, sync: true, files),
		(_, "span-async") => SaveSpan (file, path, described, sync: false, files),
		(_, "path") => SavePath (file, path, sync: true, files),
		_ => SavePath (file, path, sync: false, files),
	};

	// An ID3v2.3 tag: once a save over the file empties and drops it, the tag kept is a new one, as a fresh read's view
	// creates.
	static byte[] AiffWithId3v23Title ()
	{
		using var aiff = AiffFile.Read (TestBuilders.Aiff.CreateMinimal (soundBytes: 64)).File!;
		aiff.Id3v2Tag = new Id3v2Tag (Id3v2Version.V23) { Title = "Title" };
		return aiff.Render ().ToArray ();
	}

	// The file with a title and an artist, as a path save writes it.
	static byte[] Titled (byte[] bytes, string extension)
	{
		var files = new MockFileSystem ();
		files.AddFile ("/t" + extension, bytes);
		using var file = (IMediaFile)MediaFile.Read ("/t" + extension, files).File!;
		file.Tag!.Title = "Title";
		file.Tag.Performers = ["Artist"];
		Assert.IsTrue (SavePath (file, "/u" + extension, sync: true, files).Result.IsSuccess);
		return files.ReadAllBytes ("/u" + extension);
	}

	static byte[] AviWithId3v23Title ()
	{
		var bytes = new AviTestBuilder ().Build ();
		using var avi = (AviFile)MediaFile.ReadFromData (bytes, "a.avi").File!;
		avi.Id3v2Tag = new Id3v2Tag (Id3v2Version.V23) { Title = "Title" };
		return avi.Render (bytes).ToArray ();
	}

	// Removes the file's ID3v2 tag where it has one, which takes its chunk or its block out of the file; else clears.
	static void RemoveTags (IMediaFile file)
	{
		if (file.GetType ().GetProperty ("Id3v2Tag") is { CanWrite: true } id3v2)
			id3v2.SetValue (file, null);
		else
			file.Tag!.Clear ();
	}

	static byte[] WavWithInfoTitle ()
	{
		using var wav = WavFile.Read (TestBuilders.Wav.CreateMinimal (soundBytes: 64)).File!;
		wav.InfoTag = new RiffInfoTag { Title = "Title" };
		return wav.Render ().ToArray ();
	}

	sealed class NonSeekable (byte[] data) : MemoryStream (data, writable: false)
	{
		public override bool CanSeek => false;
		public override long Seek (long offset, SeekOrigin origin) => throw new NotSupportedException ();
		public override long Position { get => base.Position; set => throw new NotSupportedException (); }
		public override long Length => throw new NotSupportedException ();
	}
}
