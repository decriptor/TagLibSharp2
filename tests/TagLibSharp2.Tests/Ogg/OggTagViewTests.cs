// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Ogg;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.Xiph;

namespace TagLibSharp2.Tests.Ogg;

/// <summary>
/// An Ogg Vorbis, Opus or FLAC file whose Vorbis comment was removed still has a <c>Tag</c>, as a FLAC file does: an
/// empty view that creates nothing when read, whose first write creates the comment, and which is null only after
/// Dispose (#236).
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Ogg")]
public class OggTagViewTests
{
	public static IEnumerable<object[]> Formats => [["ogg"], ["opus"], ["oga"]];

	[TestMethod]
	[DynamicData (nameof (Formats))]
	public void RemovedComment_LeavesAnEmptyViewThatCreatesNothing (string format)
	{
		var (file, _) = ReadAndRemove (format);

		var tag = file.Tag;

		Assert.IsNotNull (tag, format);
		Assert.IsTrue (tag.IsEmpty, format);
		Assert.AreEqual (TagTypes.None, tag.TagType, format);
		Assert.IsNull (tag.Title, format);
		Assert.IsTrue (tag.SupportsCustomFields, $"{format}: the view answers for the Vorbis comment its first write creates");
		Assert.IsNull (Comment (file), $"{format}: reading the view created a comment");
	}

	[TestMethod]
	[DynamicData (nameof (Formats))]
	public void RemovedComment_FirstWriteCreatesTheCommentAndSaves (string format)
	{
		var (file, original) = ReadAndRemove (format);

		file.Tag!.Title = "Back";

		Assert.AreEqual ("Back", Comment (file)?.Title, format);
		var saved = SkipPicturesFixtures.Render (file, original)!;
		Assert.AreEqual ("Back", ((IMediaFile)MediaFile.ReadFromData (saved, "saved." + format).File!).Tag!.Title, format);
	}

	/// <summary>A write that leaves the created comment empty drops it, so the save writes what a save with no write does.</summary>
	[TestMethod]
	[DynamicData (nameof (Formats))]
	public void RemovedComment_WriteThenClear_SavesAsNoWrite (string format)
	{
		var (untouched, original) = ReadAndRemove (format);
		var expected = SkipPicturesFixtures.Render (untouched, original)!;
		var (file, _) = ReadAndRemove (format);

		file.Tag!.Title = "Gone again";
		file.Tag!.Title = null;

		Assert.IsNull (Comment (file), format);
		CollectionAssert.AreEqual (expected, SkipPicturesFixtures.Render (file, original), format);
	}

	/// <summary>A comment the view created and the caller emptied through the stored-tag property is not written either.</summary>
	[TestMethod]
	[DynamicData (nameof (Formats))]
	public void RemovedComment_CreatedCommentEmptiedThroughTheProperty_SavesAsNoWrite (string format)
	{
		var (untouched, original) = ReadAndRemove (format);
		var expected = SkipPicturesFixtures.Render (untouched, original)!;
		var (file, _) = ReadAndRemove (format);

		file.Tag!.Title = "Created";
		Comment (file)!.Title = null;

		CollectionAssert.AreEqual (expected, SkipPicturesFixtures.Render (file, original), format);
	}

	/// <summary>
	/// The path save, which copies the audio pages from the source: the first write through the view is saved, and a
	/// created comment emptied again saves as no write.
	/// </summary>
	[TestMethod]
	[DynamicData (nameof (Formats))]
	public void RemovedComment_PathSave_WritesTheViewsEdit (string format)
	{
		var untouched = PathSave (format, _ => { });
		var written = PathSave (format, file => file.Tag!.Title = "On disk");
		var undone = PathSave (format, file => {
			file.Tag!.Title = "Created";
			Comment (file)!.Title = null;
		});

		Assert.AreEqual ("On disk", ((IMediaFile)MediaFile.ReadFromData (written, "saved." + format).File!).Tag!.Title, format);
		CollectionAssert.AreEqual (untouched, undone, format);
	}

	static byte[] PathSave (string format, Action<IMediaFile> edit)
	{
		var files = new MockFileSystem ();
		var path = "/file." + format;
		files.AddFile (path, Build (format));
		var file = (IMediaFile)MediaFile.Read (path, files).File!;
		Remove (file);
		edit (file);
		dynamic typed = file;
		FileWriteResult saved = typed.SaveToFile ();
		Assert.IsTrue (saved.IsSuccess, $"{format}: {saved.Error}");
		return files.ReadAllBytes (path);
	}

	[TestMethod]
	[DynamicData (nameof (Formats))]
	public void Tag_IsNullAfterDispose (string format)
	{
		var (file, _) = ReadAndRemove (format);

		((IDisposable)file).Dispose ();

		Assert.IsNull (file.Tag, format);
	}

	/// <summary>An Ogg Vorbis or Opus file that keeps its comment returns that comment as its tag, as before.</summary>
	[TestMethod]
	[DataRow ("ogg")]
	[DataRow ("opus")]
	public void KeptComment_IsTheTag (string format)
	{
		var file = (IMediaFile)MediaFile.ReadFromData (Build (format), "file." + format).File!;

		Assert.AreSame (Comment (file), file.Tag, format);
	}

	/// <summary>
	/// An Ogg FLAC file's tag is a view over its comment and its PICTURE packets, as a FLAC file's is over its blocks
	/// (#284): it reads and writes the comment it keeps.
	/// </summary>
	[TestMethod]
	public void KeptOggFlacComment_IsWhatTheTagViews ()
	{
		var file = (OggFlacFile)MediaFile.ReadFromData (Build ("oga"), "file.oga").File!;
		var comment = file.VorbisComment!;

		Assert.IsInstanceOfType<FlacTag> (file.Tag);
		file.Tag!.Title = "Through the view";

		Assert.AreSame (comment, file.VorbisComment);
		Assert.AreEqual ("Through the view", comment.Title);
	}

	static byte[] Build (string format) => format switch {
		"ogg" => TestBuilders.Ogg.CreateMinimalFile (),
		"opus" => TestBuilders.Opus.CreateMinimalFile (),
		_ => TaglessFixtures.All["oga"].Build ()
	};

	static VorbisComment? Comment (IMediaFile file) => file switch {
		OggVorbisFile vorbis => vorbis.VorbisComment,
		OggOpusFile opus => opus.VorbisComment,
		OggFlacFile flac => flac.VorbisComment,
		_ => throw new ArgumentOutOfRangeException (nameof (file))
	};

	static (IMediaFile File, byte[] Original) ReadAndRemove (string format)
	{
		var original = Build (format);
		var file = (IMediaFile)MediaFile.ReadFromData (original, "file." + format).File!;
		Remove (file);
		return (file, original);
	}

	static void Remove (IMediaFile file)
	{
		switch (file) {
			case OggVorbisFile vorbis:
				vorbis.VorbisComment = null;
				break;
			case OggOpusFile opus:
				opus.VorbisComment = null;
				break;
			case OggFlacFile flac:
				Assert.IsNotNull (flac.VorbisComment, "the fixture has a comment to remove");
				flac.RemoveVorbisComment ();
				break;
		}
	}
}
