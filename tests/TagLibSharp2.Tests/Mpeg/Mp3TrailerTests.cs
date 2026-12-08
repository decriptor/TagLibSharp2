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
