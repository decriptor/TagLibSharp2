// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Image;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.Tests.Kit;
using static TagLibSharp2.Tests.Image.ImageTestBuilder;

namespace TagLibSharp2.Tests.Image;

/// <summary>
/// A PNG, JPEG or GIF read from a path is saved, edited and saved again (#179). Each later save must write what a fresh
/// read of the file on disk, given the same edit, writes. On 01b8d6cc the save planned its edit against the bytes it
/// read and copied the ranges from the file on disk, which after a save over the source is another file: the second
/// save wrote an unreadable JPEG, a GIF without its comment and a PNG that no longer reaches IEND, and later saves
/// failed.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class ImagePathSaveChainTests
{
	static readonly string[] Comments = [
		"A first comment that is longer than the one it was read with " + new string ('x', 600),
		"Second",
		"A third comment, longer than the second " + new string ('y', 300),
	];

	static readonly Dictionary<string, Func<byte[]>> Images = new () {
		[".png"] = () => Nesting.Concat (
			PngSignature,
			PngChunk ("IHDR", [0, 0, 0, 2, 0, 0, 0, 3, 8, 0, 0, 0, 0]),
			Text ("Comment", "Old"),
			PngChunk ("IDAT", new byte[700]),
			PngChunk ("IEND", [])),
		[".jpg"] = () => Nesting.Concat (
			[0xFF, 0xD8],
			JpegSegment (0xFE, "Old"u8.ToArray ()),
			JpegSegment (0xC0, [0x08, 0x00, 0x01, 0x00, 0x01, 0x01, 0x01, 0x11, 0x00]),
			JpegSegment (0xDA, [0x01, 0x01, 0x00, 0x00, 0x3F, 0x00]),
			Enumerable.Repeat ((byte)0x11, 700).ToArray (),
			[0xFF, 0xD9]),
		[".gif"] = () => Nesting.Concat (GifScreen (1, 1, flags: 0), GifComment ("Old"), GifImage (700), [0x3B]),
	};

	public static IEnumerable<object[]> Rows ()
	{
		foreach (var image in Images.Keys)
			foreach (var read in new[] { "path", "async-path", "format-path" })
				foreach (var first in new[] { "in-place", "alias", "elsewhere" })
					foreach (var overload in new[] { "sync", "async" })
						yield return [image, read, first, overload];
	}

	[TestMethod]
	[DynamicData (nameof (Rows))]
	public async Task LaterSaves_WriteWhatAFreshReadOfTheFileOnDiskWrites (string image, string read, string first, string overload)
	{
		var files = new MockFileSystem ();
		var source = "/in" + image;
		files.AddFile (source, Images[image] ());
		var file = Open (source, read, files);
		var sync = overload == "sync";

		file.Tag!.Comment = Comments[0];
		var saved = first switch {
			"alias" => await Save (file, source.ToUpperInvariant (), sync, files),
			"elsewhere" => await Save (file, "/else" + image, sync, files),
			_ => await Save (file, null, sync, files),
		};
		Assert.IsTrue (saved.IsSuccess, "first save: " + saved.Error);

		for (var i = 1; i < Comments.Length; i++) {
			var before = files.ReadAllBytes (source);
			file.Tag.Comment = Comments[i];

			var again = await Save (file, null, sync, files);

			Assert.IsTrue (again.IsSuccess, $"save {i + 1}: {again.Error}");
			CollectionAssert.AreEqual (FreshSave (image, before, Comments[i], files), files.ReadAllBytes (source), $"save {i + 1}");
		}
	}

	// Whole-tag steps: the text the read found is cleared, given back, cleared again and given back as a comment
	// alone, one save per step, so each save adds or removes the chunk, segment or extension that holds it.
	static readonly Action<StillImageFile>[] TagSteps = [
		file => file.Tag!.Clear (),
		file => {
			file.Tag!.Title = "New title";
			file.Tag.Comment = "New comment";
		},
		file => file.Tag!.Clear (),
		file => file.Tag!.Comment = "Comment alone",
	];

	public static IEnumerable<object[]> TagRows ()
	{
		foreach (var image in Images.Keys)
			foreach (var first in new[] { "in-place", "alias", "elsewhere" })
				foreach (var overload in new[] { "sync", "async" })
					yield return [image, first, overload];
	}

	[TestMethod]
	[DynamicData (nameof (TagRows))]
	public async Task WholeTagSteps_WriteWhatAFreshReadOfTheFileOnDiskWrites (string image, string first, string overload)
	{
		var files = new MockFileSystem ();
		var source = "/in" + image;
		files.AddFile (source, Images[image] ());
		var file = Open (source, "path", files);
		var sync = overload == "sync";

		TagSteps[0] (file);
		var saved = first switch {
			"alias" => await Save (file, source.ToUpperInvariant (), sync, files),
			"elsewhere" => await Save (file, "/else" + image, sync, files),
			_ => await Save (file, null, sync, files),
		};
		Assert.IsTrue (saved.IsSuccess, "first save: " + saved.Error);

		for (var i = 1; i < TagSteps.Length; i++) {
			var before = files.ReadAllBytes (source);
			TagSteps[i] (file);

			var again = await Save (file, null, sync, files);

			Assert.IsTrue (again.IsSuccess, $"step {i + 1}: {again.Error}");
			CollectionAssert.AreEqual (FreshSave (image, before, TagSteps[i], files), files.ReadAllBytes (source), $"step {i + 1}");
		}
	}

	static StillImageFile Open (string path, string read, MockFileSystem files)
	{
		if (read == "format-path") {
			var own = StillImageFile.ReadFromFile (path, files);
			Assert.IsTrue (own.IsSuccess, own.Error);
			return own.File!;
		}

		var opened = read == "async-path" ? MediaFile.ReadAsync (path, files).GetAwaiter ().GetResult () : MediaFile.Read (path, files);
		Assert.IsTrue (opened.IsSuccess, opened.Error);
		return (StillImageFile)opened.File!;
	}

	static Task<FileWriteResult> Save (StillImageFile file, string? path, bool sync, MockFileSystem files) =>
		path is null
			? sync ? Task.FromResult (file.SaveToFile (files)) : file.SaveToFileAsync (files)
			: sync ? Task.FromResult (file.SaveToFile (path, files)) : file.SaveToFileAsync (path, files);

	// The bytes a fresh path read of `bytes`, given `comment` and saved over its source, writes.
	static byte[] FreshSave (string image, byte[] bytes, string comment, MockFileSystem files) =>
		FreshSave (image, bytes, file => file.Tag!.Comment = comment, files);

	// The bytes a fresh path read of `bytes`, given `edit` and saved over its source, writes.
	static byte[] FreshSave (string image, byte[] bytes, Action<StillImageFile> edit, MockFileSystem files)
	{
		var path = "/oracle" + image;
		files.AddFile (path, bytes);
		var fresh = Open (path, "path", files);
		edit (fresh);
		var saved = fresh.SaveToFile (files);
		Assert.IsTrue (saved.IsSuccess, "oracle save: " + saved.Error);
		return files.ReadAllBytes (path);
	}
}
