// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Image;
using TagLibSharp2.Tests.Core;
using static TagLibSharp2.Tests.Image.ImageTestBuilder;

namespace TagLibSharp2.Tests.Image;

/// <summary>
/// A field edit is refused when the file has any Exif block. The block is not opened. Removing the copy is a later
/// change; this pins the refusal so a save cannot leave the old block beside the new text.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public class ExifCopyRefusalTests
{
	const string JpegComment = "The JPEG Exif block holds Exif, so the edit of Comment is refused until that copy can be removed.";
	const string PngExif = "The eXIf block holds Exif, so the edit of Comment is refused until that copy can be removed.";
	const string PngYear = "The eXIf block holds Exif, so the edit of Year is refused until that copy can be removed.";
	const string RawExif = "The Raw profile type exif block holds Exif, so the edit of Comment is refused until that copy can be removed.";

	[TestMethod]
	public void CommentEdit_WhenExifHoldsUserComment_IsRefusedAndWritesNothing ()
	{
		var exif = JpegExif (ExifTiff ([], [(0x9286, "ASCII\0\0\0old")]));
		var data = Jpeg (exif, JpegSegment (0xFE, "old"u8.ToArray ()));
		var fs = new MockFileSystem ();
		fs.AddFile ("/in.jpg", data);
		var opened = StillImageFile.ReadFromFile ("/in.jpg", fs);
		Assert.IsTrue (opened.IsSuccess, opened.Error);
		Assert.AreEqual ("old", opened.File!.Tag!.Comment);

		opened.File.Tag.Comment = "new";
		var save = opened.File.SaveToFile ("/out.jpg", fs);

		Assert.IsFalse (save.IsSuccess);
		Assert.AreEqual (JpegComment, save.Error);
		Assert.IsFalse (fs.FileExists ("/out.jpg"));
		CollectionAssert.AreEqual (data, opened.File.Render ().ToArray ());
	}

	// IFD0's 0x8769 is SHORT, count 1, value field 00 00 00 28. The Exif IFD at 40 holds UserComment.
	[TestMethod]
	public void CommentEdit_WhenTheExifPointerIsShort_IsRefusedAndWritesNothing ()
	{
		var tiff = new TiffBuilder (72, bigEndian: true).Header (8);
		tiff.Table (8, [(0x8769, 3, 1, 40)]);
		tiff.Table (40, [(0x9286, 7, 11, 60)]);
		tiff.Bytes (60, "ASCII\0\0\0old"u8);
		var data = Jpeg (JpegExif (tiff.ToArray ()), JpegSegment (0xFE, "old"u8.ToArray ()));
		AssertRefused (data, "a.jpg", tag => tag.Comment = "new", JpegComment);
	}

	[TestMethod]
	public void CommentEdit_WhenTheBlockIsBigTiff_IsRefusedAndWritesNothing ()
	{
		var tiff = new TiffBuilder (64, big: true).Header (16);
		tiff.Table (16, [(0x9286, 16, 1, 0x646C6F)]);
		var data = Jpeg (JpegExif (tiff.ToArray ()), JpegSegment (0xFE, "old"u8.ToArray ()));
		AssertRefused (data, "a.jpg", tag => tag.Comment = "new", JpegComment);
	}

	[TestMethod]
	public void YearEdit_WhenPngHasAnExifChunk_IsRefusedAndWritesNothing ()
	{
		var data = Png (PngChunk ("eXIf", ExifTiff ([(0x010F, "Canon")], [])), Text ("Creation Time", "1999"));
		AssertRefused (data, "a.png", tag => tag.Year = "2024", PngYear);
	}

	[TestMethod]
	public void CommentEdit_WhenPngHasARawExifProfile_IsRefusedAndWritesNothing ()
	{
		var data = Png (Text ("Raw profile type exif", "00"), Text ("Comment", "old"));
		AssertRefused (data, "a.png", tag => tag.Comment = "new", RawExif);
	}

	[TestMethod]
	public void CommentEdit_WhenPngHasARawApp1Profile_IsRefusedAndWritesNothing ()
	{
		const string reason = "The Raw profile type APP1 block holds Exif, so the edit of Comment is refused until that copy can be removed.";
		var data = Png (Text ("Raw profile type APP1", "00"), Text ("Comment", "old"));
		AssertRefused (data, "a.png", tag => tag.Comment = "new", reason);
	}

	// The same shape as a walk that pushes every value of every SubIFD array before it has seen the offset:
	// IFD0 has L/24 SubIFD entries, each naming one array of L/8 LONGs, with L = 96 KB. The edit refuses
	// without building that walk.
	[TestMethod]
	public void CommentEdit_OfALargeSubIfdExif_IsRefusedInBoundedMemory ()
	{
		const int length = 96 * 1024;
		var entries = length / 24;
		var values = length / 8;
		var arrayAt = 8 + 2 + (entries * 12) + 4;
		var tiff = new TiffBuilder (arrayAt + (values * 4) + 8).Header (8);
		var rows = new (int Tag, int Type, long Count, long Value)[entries];
		for (var i = 0; i < entries; i++)
			rows[i] = (0x014A, 4, values, arrayAt);
		tiff.Table (8, rows);
		for (var i = 0; i < values; i++)
			tiff.U32 (arrayAt + (i * 4), 8);
		var data = Png (PngChunk ("eXIf", tiff.ToArray ()));
		var file = StillImageFile.Read (data).File!;
		file.Tag!.Comment = "new";
		var before = GC.GetAllocatedBytesForCurrentThread ();
		var save = file.SaveToFile ("/a.png", new MockFileSystem ());
		var allocated = GC.GetAllocatedBytesForCurrentThread () - before;

		Assert.IsFalse (save.IsSuccess);
		Assert.AreEqual (PngExif, save.Error);
		CollectionAssert.AreEqual (data, file.Render ().ToArray ());
		Assert.IsLessThan (1024 * 1024, allocated);
	}

	static void AssertRefused (byte[] data, string name, Action<Tag> edit, string error)
	{
		var file = StillImageFile.Read (data).File!;
		edit (file.Tag!);
		var save = file.SaveToFile ("/" + name, new MockFileSystem ());
		Assert.IsFalse (save.IsSuccess);
		Assert.AreEqual (error, save.Error);
		CollectionAssert.AreEqual (data, file.Render ().ToArray ());
	}
}
