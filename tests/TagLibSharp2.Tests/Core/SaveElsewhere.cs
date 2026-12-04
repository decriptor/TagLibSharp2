// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// A save to another path leaves the object describing its source: read a file, edit, save to another path, edit
/// again, save to another path again; the second save writes what a fresh read of the source, given both edits, writes
/// (the contract suite's save-after-save shape, path-other entry). Both saves go through the sync and the async path save.
/// </summary>
internal static class SaveElsewhere
{
	static readonly bool[] Modes = [false, true];

	public static void AssertSecondSaveIsFresh (byte[] source, string extension, Action<IMediaFile> first, Action<IMediaFile> second, string cell)
	{
		foreach (var async in Modes) {
			var files = new MockFileSystem ();
			var path = "/s" + extension;
			var other = "/o" + extension;
			files.AddFile (path, source);
			using var file = (IMediaFile)MediaFile.Read (path, files).File!;

			first (file);
			Save (file, other, files, async);
			CollectionAssert.AreEqual (Fresh (source, extension, first), files.ReadAllBytes (other), $"{cell} (async {async}): the first save");

			second (file);
			Save (file, other, files, async);
			CollectionAssert.AreEqual (Fresh (source, extension, first, second), files.ReadAllBytes (other), $"{cell} (async {async}): the second save");
		}
	}

	static byte[] Fresh (byte[] source, string extension, params Action<IMediaFile>[] edits)
	{
		var files = new MockFileSystem ();
		var path = "/s" + extension;
		files.AddFile (path, source);
		using var file = (IMediaFile)MediaFile.Read (path, files).File!;
		foreach (var edit in edits)
			edit (file);
		Save (file, "/o" + extension, files, async: false);
		return files.ReadAllBytes ("/o" + extension);
	}

	static void Save (IMediaFile file, string path, MockFileSystem files, bool async)
	{
		dynamic typed = file;
		FileWriteResult result = async
			? typed.SaveToFileAsync (path, (IFileSystem)files, CancellationToken.None).GetAwaiter ().GetResult ()
			: typed.SaveToFile (path, (IFileSystem)files);
		Assert.IsTrue (result.IsSuccess, result.Error);
	}
}
