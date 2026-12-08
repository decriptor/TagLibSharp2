// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// The documented edit, <c>file.Tag.Title = x; file.SaveToFile ();</c>, works on every format read from a path: each
/// format has a public <c>Tag</c> and a <c>SaveToFile ()</c> that writes back to <c>SourcePath</c> through the file
/// system the file was read with (#235).
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public class SaveToSourceTests
{
	const string Path = "/music/file";

	// MP4's public Tag is its ilst, null until a tag exists (CHANGELOG, Breaking changes, "Tag is not null on an
	// untagged file"); IMediaFile.Tag is the view there.
	static readonly string[] TagIsNotTheView = ["m4a"];

	public static IEnumerable<object[]> Formats => TaglessFixtures.All.Keys.Select (key => new object[] { key });

	/// <summary>The public <c>Tag</c> is the view <see cref="IMediaFile.Tag"/> returns, so a write through it is saved.</summary>
	[TestMethod]
	[DynamicData (nameof (Formats))]
	public void PublicTag_IsTheView (string format)
	{
		if (Array.IndexOf (TagIsNotTheView, format) >= 0)
			return;
		var (file, _) = ReadFromPath (format);

		dynamic typed = file;
		Tag tag = typed.Tag;
		tag.Title = "Through the public Tag";

		Assert.AreEqual ("Through the public Tag", file.Tag!.Title, format);
	}

	/// <summary>
	/// <c>SaveToFile ()</c> with no path saves to the source through the file system the read used, as
	/// <c>SaveToFileAsync ()</c> does, and the saved file holds the edit.
	/// </summary>
	[TestMethod]
	[DynamicData (nameof (Formats))]
	public void SaveToFile_NoPath_SavesBackToTheSourceAsTheAsyncSaveDoes (string format)
	{
		var (file, files) = ReadFromPath (format);
		file.Tag!.Title = "Saved";

		dynamic typed = file;
		FileWriteResult saved = typed.SaveToFile ();

		Assert.IsTrue (saved.IsSuccess, $"{format}: {saved.Error}");
		var written = files.ReadAllBytes (PathOf (format));
		var again = MediaFile.ReadFromData (written, PathOf (format));
		Assert.AreEqual ("Saved", ((IMediaFile)again.File!).Tag!.Title, format);

		var (asyncFile, asyncFiles) = ReadFromPath (format);
		asyncFile.Tag!.Title = "Saved";
		dynamic asyncTyped = asyncFile;
		FileWriteResult asyncSaved = ((Task<FileWriteResult>)asyncTyped.SaveToFileAsync ()).GetAwaiter ().GetResult ();
		Assert.IsTrue (asyncSaved.IsSuccess, $"{format}: {asyncSaved.Error}");
		CollectionAssert.AreEqual (asyncFiles.ReadAllBytes (PathOf (format)), written, $"{format}: the sync and async saves differ");
	}

	/// <summary>A file system passed to <c>SaveToFile (fileSystem)</c> is the one it writes to.</summary>
	[TestMethod]
	[DynamicData (nameof (Formats))]
	public void SaveToFile_NoPath_WritesToTheFileSystemGiven (string format)
	{
		var (file, files) = ReadFromPath (format);
		file.Tag!.Title = "Elsewhere";
		var other = new MockFileSystem ();
		other.AddFile (PathOf (format), files.ReadAllBytes (PathOf (format)));

		dynamic typed = file;
		FileWriteResult saved = typed.SaveToFile ((IFileSystem)other);

		Assert.IsTrue (saved.IsSuccess, saved.Error);
		var written = MediaFile.ReadFromData (other.ReadAllBytes (PathOf (format)), PathOf (format));
		Assert.AreEqual ("Elsewhere", ((IMediaFile)written.File!).Tag!.Title);
		Assert.IsNull (((IMediaFile)MediaFile.ReadFromData (files.ReadAllBytes (PathOf (format)), PathOf (format)).File!).Tag!.Title);
	}

	/// <summary>A file not read from a path has no source to save to, and a SkipPictures read refuses, as the async save does.</summary>
	[TestMethod]
	[DataRow ("wav", false)]
	[DataRow ("aiff", false)]
	[DataRow ("wav", true)]
	[DataRow ("aiff", true)]
	public void SaveToFile_NoPath_RefusesAsTheAsyncSaveDoes (string format, bool skipPictures)
	{
		var bytes = TaglessFixtures.All[format].Build ();
		IMediaFile file;
		if (skipPictures) {
			var files = new MockFileSystem ();
			files.AddFile (PathOf (format), bytes);
			file = (IMediaFile)MediaFile.Read (PathOf (format), new MediaReadOptions { SkipPictures = true }, files).File!;
		} else {
			file = (IMediaFile)MediaFile.ReadFromData (bytes, PathOf (format)).File!;
		}

		dynamic typed = file;
		FileWriteResult saved = typed.SaveToFile ();
		FileWriteResult asyncSaved = ((Task<FileWriteResult>)typed.SaveToFileAsync ()).GetAwaiter ().GetResult ();

		Assert.IsFalse (saved.IsSuccess, format);
		Assert.AreEqual (asyncSaved.Error, saved.Error, format);
	}

	static string PathOf (string format) => Path + TaglessFixtures.All[format].Extension;

	static (IMediaFile File, MockFileSystem Files) ReadFromPath (string format)
	{
		var files = new MockFileSystem ();
		files.AddFile (PathOf (format), TaglessFixtures.All[format].Build ());
		var read = MediaFile.Read (PathOf (format), files);
		Assert.IsTrue (read.IsSuccess, $"{format}: {read.Error}");
		return ((IMediaFile)read.File!, files);
	}
}
