// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Dsf;
using static TagLibSharp2.Tests.Core.SpanSaveKit;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// A file object takes its span saves from the bytes of any file it describes: the file it was read from, and a file
/// it saved when its state then describes that file (#178). Read, edit and save; edit again and save from the bytes
/// the first save wrote.
/// <list type="bullet">
/// <item>Where the object describes what it wrote, that second save writes what a fresh read of those bytes with the
/// same edit writes.</item>
/// <item>MP3, FLAC, AAC and MPEG-PS keep the offsets of the file they read (the ID3 tag size, the metadata size, the
/// stream's extent), and an
/// untagged DSF file that gains a tag keeps its untagged layout; a save from another file's bytes would apply them
/// to the wrong bytes, so it fails and writes nothing.</item>
/// <item>Audible takes the layout of the file it wrote only when it saved over its source.</item>
/// </list>
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class EarlierSaveTests
{
	// Long enough to outgrow the padding a format keeps for its tags, so the first save changes the file's length.
	static readonly string FirstTitle = "A first title that is longer than the one it was read with " + new string ('x', 4000);

	static readonly string[] FirstSaves = ["span", "span-async", "path", "path-async", "in-place", "in-place-async"];

	public static IEnumerable<object[]> Rows ()
	{
		foreach (var fixture in Fixtures.Keys)
			foreach (var read in new[] { "data", "stream", "path" })
				foreach (var first in FirstSaves) {
					// A path save, here or over the source, needs a source path.
					if (!first.StartsWith ("span", StringComparison.Ordinal) && read != "path")
						continue;
					foreach (var second in new[] { "sync", "async" })
						yield return [fixture, read, first, second];
				}
	}

	// Whether the object describes the file its first save wrote. Measured on main 88dfbe3f: the nine formats whose
	// render parses the bytes it is given wrote that second save byte for byte as a fresh read does; MP3, FLAC and AAC
	// wrote a different file (MP3 lost audio).
	static bool Describes (string fixture, string first) => fixture switch {
		".mp3" or ".flac" or ".aac" or ".mpg" or ".untagged.dsf" => false,
		".aa" => first.StartsWith ("in-place", StringComparison.Ordinal),
		_ => true,
	};

	// A DSF or DFF file read from memory holds its bytes and saves them, whatever bytes are passed (main's rule,
	// DffSaveStreamsAudioTests.SaveToFileAsync_WithOriginalData_MatchesTheSpanOverload).
	static bool HoldsItsBytes (string fixture, string read) => read == "data" && Extension (fixture) is ".dsf" or ".dff";

	[TestMethod]
	[DynamicData (nameof (Rows))]
	public async Task SpanSaveFromTheBytesOfAnEarlierSave (string fixture, string read, string first, string second)
	{
		var original = Fixtures[fixture].Build ();
		var files = new MockFileSystem ();
		var file = Open (fixture, read, original, files);
		Retitle (file, FirstTitle);
		var written = await FirstSave (file, fixture, first, original, files);
		Retitle (file, "Second");

		var saved = await SaveSpan (file, "/second" + Extension (fixture), written, second == "sync", files);

		if (HoldsItsBytes (fixture, read)) {
			Assert.IsTrue (saved.IsSuccess, saved.Error);
			CollectionAssert.AreEqual (await Fresh (fixture, original, "Second", files), files.ReadAllBytes ("/second" + Extension (fixture)));
			return;
		}

		if (!Describes (fixture, first)) {
			Assert.IsFalse (saved.IsSuccess, "the save reported success");
			Assert.AreEqual (
				$"Cannot save this {Fixtures[fixture].Name} file: the original data is {written.Length} bytes, but the file it was read from was {original.Length} bytes.",
				saved.Error);
			Assert.IsFalse (files.FileExists ("/second" + Extension (fixture)), "the save wrote a file");
			return;
		}

		Assert.IsTrue (saved.IsSuccess, saved.Error);
		CollectionAssert.AreEqual (await Fresh (fixture, written, "Second", files), files.ReadAllBytes ("/second" + Extension (fixture)));
	}

	// The file it was read from stays a file it describes after a save, except for Audible, which takes the layout
	// of the file it saved over its source.
	[TestMethod]
	[DynamicData (nameof (Rows))]
	public async Task SpanSaveFromTheOriginalBytesAfterASave (string fixture, string read, string first, string second)
	{
		var original = Fixtures[fixture].Build ();
		var files = new MockFileSystem ();
		var file = Open (fixture, read, original, files);
		Retitle (file, FirstTitle);
		await FirstSave (file, fixture, first, original, files);
		Retitle (file, "Second");

		var saved = await SaveSpan (file, "/again" + Extension (fixture), original, second == "sync", files);

		if (fixture == ".aa" && first.StartsWith ("in-place", StringComparison.Ordinal)) {
			Assert.IsFalse (saved.IsSuccess, "the save reported success");
			Assert.IsFalse (files.FileExists ("/again.aa"), "the save wrote a file");
			return;
		}

		Assert.IsTrue (saved.IsSuccess, saved.Error);
		CollectionAssert.AreEqual (await Fresh (fixture, original, "Second", files), files.ReadAllBytes ("/again" + Extension (fixture)));
	}

	// A refusal names the file the object was read from and each file it has saved since.
	[TestMethod]
	public async Task RefusalAfterSaves_NamesTheFilesTheObjectDescribes ()
	{
		var original = Fixtures[".ogg"].Build ();
		var files = new MockFileSystem ();
		var file = Open (".ogg", "data", original, files);
		Retitle (file, FirstTitle);
		var one = await FirstSave (file, ".ogg", "span", original, files);
		var afterOne = await SaveSpan (file, "/no.ogg", [], true, files);
		Retitle (file, "A second title, longer again than the first one was");
		Assert.IsTrue ((await SaveSpan (file, "/two.ogg", original, true, files)).IsSuccess);
		var two = files.ReadAllBytes ("/two.ogg");

		var afterTwo = await SaveSpan (file, "/no.ogg", [], false, files);

		Assert.AreEqual (
			$"Cannot save this Ogg Vorbis file: the original data is 0 bytes, but the file it was read from was {original.Length} bytes, and the file it saved was {one.Length} bytes.",
			afterOne.Error);
		Assert.AreEqual (
			$"Cannot save this Ogg Vorbis file: the original data is 0 bytes, but the file it was read from was {original.Length} bytes, and the files it saved were {one.Length}, {two.Length} bytes.",
			afterTwo.Error);
		Assert.IsFalse (files.FileExists ("/no.ogg"));
	}

	// A save that fails adds no file the object describes.
	[TestMethod]
	public async Task FailedSave_AddsNoFile ()
	{
		var original = Fixtures[".ogg"].Build ();
		var files = new MockFileSystem ();
		var file = Open (".ogg", "data", original, files);
		files.AddFile ("/locked.ogg", [1]);
		files.MarkInaccessible ("/locked.ogg");
		Assert.IsFalse ((await SaveSpan (file, "/locked.ogg", original, true, files)).IsSuccess);

		var saved = await SaveSpan (file, "/out.ogg", [], true, files);

		Assert.AreEqual (
			$"Cannot save this Ogg Vorbis file: the original data is 0 bytes, but the file it was read from was {original.Length} bytes.",
			saved.Error);
	}

	// The bytes of the first save, which must succeed. A save over the source writes /in, where Open put the file.
	static async Task<byte[]> FirstSave (IMediaFile file, string fixture, string first, byte[] original, MockFileSystem files)
	{
		var target = "/first" + Extension (fixture);
		var result = first switch {
			"span" => await SaveSpan (file, target, original, true, files),
			"span-async" => await SaveSpan (file, target, original, false, files),
			"path" => await SavePath (file, target, true, files),
			"path-async" => await SavePath (file, target, false, files),
			"in-place" => await SavePath (file, null, true, files),
			_ => await SavePath (file, null, false, files),
		};
		Assert.IsTrue (result.IsSuccess, first + ": " + result.Error);
		return files.ReadAllBytes (first.StartsWith ("in-place", StringComparison.Ordinal) ? "/in" + Extension (fixture) : target);
	}

	// A fresh read of bytes, the same edit, and a save from those bytes.
	static async Task<byte[]> Fresh (string fixture, byte[] bytes, string title, MockFileSystem files)
	{
		var fresh = (IMediaFile)MediaFile.ReadFromData (bytes, "fresh" + Extension (fixture)).File!;
		Retitle (fresh, title);
		var expected = await SaveSpan (fresh, "/expected" + Extension (fixture), bytes, true, files);
		Assert.IsTrue (expected.IsSuccess, expected.Error);
		return files.ReadAllBytes ("/expected" + Extension (fixture));
	}

	static void Retitle (IMediaFile file, string title)
	{
		if (file is DsfFile dsf)
			dsf.EnsureId3v2Tag ();
		Assert.IsNotNull (file.Tag, file.GetType ().Name + " has no tag to edit");
		file.Tag.Title = title;
	}
}
