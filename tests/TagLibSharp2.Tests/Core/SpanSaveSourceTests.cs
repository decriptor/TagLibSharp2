// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Audible;
using TagLibSharp2.Core;
using static TagLibSharp2.Tests.Core.SpanSaveKit;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// <c>SaveToFile (path, span)</c> and <c>SaveToFileAsync (path, memory)</c> take the payload from the bytes passed
/// in, whatever read made the file. Bytes that are not the file the read saw (another length) fail with a result and
/// write nothing; they do not write a file with part of its sound. The DSD formats are <see cref="DsdSpanSaveTests"/>.
/// MP4 and Matroska are not here: their save parses the bytes it is given as a file of its own, so the bytes of an
/// earlier save are a file it can write (MatroskaAttachmentTests.Save_NewPictures_AreIdempotent).
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class SpanSaveSourceTests
{
	static readonly string[] Reads = ["stream", "path", "data", "async-stream", "async-path", "format-path", "format-async-path"];

	public static IEnumerable<object[]> WrongSpans ()
	{
		foreach (var extension in NotDsd)
			foreach (var read in Reads)
				foreach (var span in new[] { "empty", "one-short", "one-long", "half" })
					foreach (var overload in new[] { "sync", "async" })
						yield return [extension, read, span, overload];
	}

	public static IEnumerable<object[]> WholeSpans ()
	{
		foreach (var extension in NotDsd)
			foreach (var read in Reads)
				foreach (var overload in new[] { "sync", "async" })
					yield return [extension, read, overload];
	}

	[TestMethod]
	[DynamicData (nameof (WrongSpans))]
	public async Task SpanThatIsNotTheReadFile_FailsAndWritesNothing (string extension, string read, string span, string overload)
	{
		var (name, build) = Fixtures[extension];
		var bytes = build ();
		var files = new MockFileSystem ();
		var file = Open (extension, read, bytes, files);
		var wrong = span switch {
			"empty" => [],
			"one-short" => bytes[..^1],
			"one-long" => [.. bytes, 0],
			_ => bytes[..(bytes.Length / 2)],
		};

		var saved = await SaveSpan (file, "/out" + extension, wrong, overload == "sync", files);

		Assert.IsFalse (saved.IsSuccess, "the save reported success");
		Assert.AreEqual (
			$"Cannot save this {name} file: the original data is {wrong.Length} bytes, but the file it was read from was {bytes.Length} bytes.",
			saved.Error);
		Assert.IsFalse (files.FileExists ("/out" + extension), "the save wrote a file");
	}

	// The whole file saves, from every read, the bytes a save of an in-memory read writes.
	[TestMethod]
	[DynamicData (nameof (WholeSpans))]
	public async Task SpanThatIsTheReadFile_Saves (string extension, string read, string overload)
	{
		var bytes = Fixtures[extension].Build ();
		var files = new MockFileSystem ();
		var file = Open (extension, read, bytes, files);
		var reference = Open (extension, "data", bytes, files);
		var expected = await SaveSpan (reference, "/expected" + extension, bytes, true, files);
		Assert.IsTrue (expected.IsSuccess, expected.Error);

		var saved = await SaveSpan (file, "/out" + extension, bytes, overload == "sync", files);

		Assert.IsTrue (saved.IsSuccess, saved.Error);
		CollectionAssert.AreEqual (files.ReadAllBytes ("/expected" + extension), files.ReadAllBytes ("/out" + extension));
	}

	// An Audible file saved over its source takes the layout of the file it wrote, so the new file's bytes are the
	// file it now describes: a save from them works, and one from the bytes it was first read from does not.
	[TestMethod]
	public void AudibleSavedOverItsSource_SavesFromTheNewBytes ()
	{
		var files = new MockFileSystem ();
		var file = Open (".aa", "path", Fixtures[".aa"].Build (), files);
		var first = files.ReadAllBytes ("/in.aa");
		file.Tag!.Title = "A longer title than the one it was read with";
		var over = ((AudibleFile)file).SaveToFile (files);
		Assert.IsTrue (over.IsSuccess, over.Error);
		var written = files.ReadAllBytes ("/in.aa");
		Assert.AreNotEqual (first.Length, written.Length);
		file.Tag.Title = "Again";

		var fromNew = ((AudibleFile)file).SaveToFile ("/new.aa", written, files);
		var fromFirst = ((AudibleFile)file).SaveToFile ("/first.aa", first, files);

		Assert.IsTrue (fromNew.IsSuccess, fromNew.Error);
		Assert.AreEqual ("Again", MediaFile.ReadFromData (files.ReadAllBytes ("/new.aa"), "new.aa").Tag!.Title);
		Assert.AreEqual (
			$"Cannot save this Audible file: the original data is {first.Length} bytes, but the file it last saved over its source was {written.Length} bytes.",
			fromFirst.Error);
		Assert.IsFalse (files.FileExists ("/first.aa"));
	}
}
