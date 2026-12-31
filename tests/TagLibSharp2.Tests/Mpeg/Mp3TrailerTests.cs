// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Id3;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Mpeg;
using TagLibSharp2.Tests.Aac;
using TagLibSharp2.Tests.Core;
using static TagLibSharp2.Tests.Core.SpanSaveKit;

namespace TagLibSharp2.Tests.Mpeg;

/// <summary>
/// The audio of an MP3 ends where the file's ID3v1 tag starts, or at the end of the file when it has none, whatever tag
/// the object holds when it saves. On 01b8d6cc the audio ended 128 bytes before the end whenever the object held an
/// ID3v1 tag: removing the tag (<c>Id3v1Tag = null</c>) kept its bytes as audio, and adding one cut the last 128 bytes
/// of audio.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Mpeg")]
public sealed class Mp3TrailerTests
{
	static readonly byte[] Audio = AacTestBuilder.Mp3Frames (100);

	public static IEnumerable<object[]> Rows ()
	{
		foreach (var change in new[] { "remove", "add" })
			foreach (var save in new[] { "span", "span-async", "path", "path-async", "in-place", "in-place-async" })
				yield return [change, save];
	}

	// A constant-bitrate stream with no Xing or VBRI header is timed from its size, and the tags are not audio:
	// 100 frames of 417 bytes (144 x 128,000 / 44,100, cut off; ISO/IEC 11172-3 §2.4.3.1) are 41,700 bytes, and
	// 41,700 x 8 / 128,000 = 2.60625 s, which is what ffprobe 9.1 reports for the same frames (duration=2.606250).
	// Counting the 128-byte ID3v1 tag as audio gives 2.61425 s, and counting a 64-byte ID3v2 tag too, 2.61825 s.
	[TestMethod]
	[DataRow (false, false)]
	[DataRow (true, false)]
	[DataRow (false, true)]
	[DataRow (true, true)]
	public void Duration_ConstantBitrate_LeavesTheTagsOutOfTheAudio (bool withId3v2, bool withId3v1)
	{
		byte[] file = [
			.. withId3v2 ? TestBuilders.Id3v2.CreateTagWithFrames (4, ("TIT2", "Title")) : [],
			.. Audio,
			.. withId3v1 ? TestBuilders.Id3v1.CreateTag (title: "Title") : [],
		];
		Assert.AreEqual (41_700, Audio.Length);

		var read = Mp3File.Read (file).File!;

		Assert.AreEqual (withId3v2, read.Id3v2Tag is not null);
		Assert.AreEqual (withId3v1, read.Id3v1Tag is not null);
		Assert.AreEqual (2.60625, read.Duration!.Value.TotalSeconds, 0.001);
	}

	[TestMethod]
	[DynamicData (nameof (Rows))]
	public async Task Save_TakesTheAudioUpToTheTagTheFileHolds (string change, string save)
	{
		var original = Build (withTrailer: change == "remove");
		var files = new MockFileSystem ();
		var file = (Mp3File)Open (".mp3", save.StartsWith ("span", StringComparison.Ordinal) ? "data" : "path", original, files);
		file.Id3v1Tag = change == "remove" ? null : Trailer ();

		var written = await Save (file, save, original, files);

		AssertLayout (written, trailer: change == "add");
	}

	// After an in-place save the file on disk has the other layout; a second save keeps the same audio.
	[TestMethod]
	[DynamicData (nameof (Rows))]
	public async Task SaveAfterAnInPlaceSave_TakesTheAudioUpToTheTagTheFileNowHolds (string change, string save)
	{
		var original = Build (withTrailer: change == "remove");
		var files = new MockFileSystem ();
		var file = (Mp3File)Open (".mp3", "path", original, files);
		file.Id3v1Tag = change == "remove" ? null : Trailer ();
		Assert.IsTrue ((await SavePath (file, null, sync: true, files)).IsSuccess);
		var onDisk = files.ReadAllBytes ("/in.mp3");
		file.Title = "Saved again";

		var written = await Save (file, save, onDisk, files);

		AssertLayout (written, trailer: change == "add");
	}

	static async Task<byte[]> Save (Mp3File file, string save, byte[] bytes, MockFileSystem files)
	{
		var sync = !save.EndsWith ("-async", StringComparison.Ordinal);
		var result = save switch {
			_ when save.StartsWith ("span", StringComparison.Ordinal) => await SaveSpan (file, "/out.mp3", bytes, sync, files),
			_ when save.StartsWith ("path", StringComparison.Ordinal) => await SavePath (file, "/out.mp3", sync, files),
			_ => await SavePath (file, null, sync, files),
		};
		Assert.IsTrue (result.IsSuccess, result.Error);
		return files.ReadAllBytes (save.StartsWith ("in-place", StringComparison.Ordinal) ? "/in.mp3" : "/out.mp3");
	}

	// The written file is its ID3v2 tag, the audio, and a 128-byte ID3v1 tag when one is expected.
	static void AssertLayout (byte[] written, bool trailer)
	{
		var tagEnd = Id3v2Header.Read (written).Header.TotalSize;
		var end = trailer ? written.Length - 128 : written.Length;
		CollectionAssert.AreEqual (Audio, written[(int)tagEnd..end], "the audio");
		if (trailer)
			CollectionAssert.AreEqual ("TAG"u8.ToArray (), written[end..(end + 3)], "the ID3v1 tag");
	}

	static byte[] Build (bool withTrailer) =>
		[.. new Id3v2Tag { Title = "Title" }.Render ().Span, .. Audio, .. withTrailer ? TestBuilders.Id3v1.CreateTag (title: "Title") : []];

	static Id3v1Tag Trailer () => Id3v1Tag.Read (TestBuilders.Id3v1.CreateTag (title: "Added")).Tag!;
}
