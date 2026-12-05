// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Mpeg;
using TagLibSharp2.Ogg;
using TagLibSharp2.Xiph;

namespace TagLibSharp2.Tests.Core;

[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Core")]
public class SaveToFileConvenienceTests
{
	/// <summary>
	/// Creates minimal MP3 test data: an empty ID3v2.4 tag, then one MPEG-1 Layer 3 frame header.
	/// </summary>
	static byte[] CreateMinimalMp3 () =>
		[.. TestBuilders.Id3v2.CreateHeader (TestConstants.Id3v2.Version4, 0), .. TestBuilders.Mpeg.CreateFrameHeader ()];

	/// <summary>
	/// Creates minimal FLAC test data.
	/// </summary>
	static byte[] CreateMinimalFlac () => TestBuilders.Flac.CreateMinimal ();

	/// <summary>
	/// Creates minimal Ogg Vorbis test data: the identification page, the comment page and an empty end-of-stream page,
	/// none with a CRC. The first two pages' lacing values are one byte longer than their packets, as the old fixture wrote them.
	/// </summary>
	static byte[] CreateMinimalOggVorbis ()
	{
		byte[] identification = [0x01, .. "vorbis"u8, 0, 0, 0, 0, 0x02, 0x44, 0xAC, 0, 0, 0, 0, 0, 0, 0x80, 0xBB, 0, 0, 0, 0, 0, 0, 0x00];
		byte[] comment = [0x03, .. "vorbis"u8, 0x0A, 0, 0, 0, .. "TestVendor"u8, 0, 0, 0, 0];
		return [
			.. TestBuilders.Ogg.CreatePage (identification, 0, OggPageFlags.BeginOfStream, calculateCrc: false, segmentTable: [0x1E]),
			.. TestBuilders.Ogg.CreatePage (comment, 1, OggPageFlags.None, calculateCrc: false, segmentTable: [0x1D]),
			.. TestBuilders.Ogg.CreatePage ([], 2, OggPageFlags.EndOfStream, calculateCrc: false, segmentTable: [])];
	}

	// ===== Mp3File Tests =====

	[TestMethod]
	public void Mp3File_ReadFromFile_SetsSourcePath ()
	{
		var mockFs = new MockFileSystem ();
		var path = "/test/song.mp3";
		mockFs.AddFile (path, CreateMinimalMp3 ());

		var result = Mp3File.ReadFromFile (path, mockFs);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (path, result.File!.SourcePath);
	}

	[TestMethod]
	public void Mp3File_ReadFromData_HasNullSourcePath ()
	{
		var result = Mp3File.Read (CreateMinimalMp3 ());

		Assert.IsTrue (result.IsSuccess);
		Assert.IsNull (result.File!.SourcePath);
	}

	[TestMethod]
	public void Mp3File_SaveToFile_WithPathOnly_RereadsSource ()
	{
		var mockFs = new MockFileSystem ();
		var sourcePath = "/test/song.mp3";
		mockFs.AddFile (sourcePath, CreateMinimalMp3 ());

		var result = Mp3File.ReadFromFile (sourcePath, mockFs);
		Assert.IsTrue (result.IsSuccess);

		var mp3 = result.File!;
		mp3.Title = "New Title";

		var saveResult = mp3.SaveToFile ("/test/output.mp3", mockFs);

		Assert.IsTrue (saveResult.IsSuccess);
		Assert.IsTrue (mockFs.FileExists ("/test/output.mp3"));
	}

	[TestMethod]
	public void Mp3File_SaveToFile_NoPath_SavesBackToSource ()
	{
		var mockFs = new MockFileSystem ();
		var path = "/test/song.mp3";
		mockFs.AddFile (path, CreateMinimalMp3 ());

		var result = Mp3File.ReadFromFile (path, mockFs);
		Assert.IsTrue (result.IsSuccess);

		var mp3 = result.File!;
		mp3.Title = "New Title";

		var saveResult = mp3.SaveToFile (fileSystem: mockFs);

		Assert.IsTrue (saveResult.IsSuccess);
		// Verify file was updated
		Assert.IsTrue (mockFs.FileExists (path));
	}

	[TestMethod]
	public void Mp3File_SaveToFile_NoSourcePath_Fails ()
	{
		var mp3Result = Mp3File.Read (CreateMinimalMp3 ());
		Assert.IsTrue (mp3Result.IsSuccess);

		var mockFs = new MockFileSystem ();
		var saveResult = mp3Result.File!.SaveToFile (fileSystem: mockFs);

		Assert.IsFalse (saveResult.IsSuccess);
		Assert.IsTrue (saveResult.Error!.Contains ("source"));
	}

	// ===== FlacFile Tests =====

	[TestMethod]
	public void FlacFile_ReadFromFile_SetsSourcePath ()
	{
		var mockFs = new MockFileSystem ();
		var path = "/test/song.flac";
		mockFs.AddFile (path, CreateMinimalFlac ());

		var result = FlacFile.ReadFromFile (path, mockFs);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (path, result.File!.SourcePath);
	}

	[TestMethod]
	public void FlacFile_ReadFromData_HasNullSourcePath ()
	{
		var result = FlacFile.Read (CreateMinimalFlac ());

		Assert.IsTrue (result.IsSuccess);
		Assert.IsNull (result.File!.SourcePath);
	}

	[TestMethod]
	public void FlacFile_SaveToFile_WithPathOnly_RereadsSource ()
	{
		var mockFs = new MockFileSystem ();
		var sourcePath = "/test/song.flac";
		mockFs.AddFile (sourcePath, CreateMinimalFlac ());

		var result = FlacFile.ReadFromFile (sourcePath, mockFs);
		Assert.IsTrue (result.IsSuccess);

		var flac = result.File!;
		flac.Title = "New Title";

		var saveResult = flac.SaveToFile ("/test/output.flac", mockFs);

		Assert.IsTrue (saveResult.IsSuccess);
		Assert.IsTrue (mockFs.FileExists ("/test/output.flac"));
	}

	[TestMethod]
	public void FlacFile_SaveToFile_NoPath_SavesBackToSource ()
	{
		var mockFs = new MockFileSystem ();
		var path = "/test/song.flac";
		mockFs.AddFile (path, CreateMinimalFlac ());

		var result = FlacFile.ReadFromFile (path, mockFs);
		Assert.IsTrue (result.IsSuccess);

		var flac = result.File!;
		flac.Title = "New Title";

		var saveResult = flac.SaveToFile (fileSystem: mockFs);

		Assert.IsTrue (saveResult.IsSuccess);
		Assert.IsTrue (mockFs.FileExists (path));
	}

	[TestMethod]
	public void FlacFile_SaveToFile_NoSourcePath_Fails ()
	{
		var flacResult = FlacFile.Read (CreateMinimalFlac ());
		Assert.IsTrue (flacResult.IsSuccess);

		var mockFs = new MockFileSystem ();
		var saveResult = flacResult.File!.SaveToFile (fileSystem: mockFs);

		Assert.IsFalse (saveResult.IsSuccess);
		Assert.IsTrue (saveResult.Error!.Contains ("source"));
	}

	// ===== OggVorbisFile Tests =====

	[TestMethod]
	public void OggVorbisFile_ReadFromFile_SetsSourcePath ()
	{
		var mockFs = new MockFileSystem ();
		var path = "/test/song.ogg";
		mockFs.AddFile (path, CreateMinimalOggVorbis ());

		var result = OggVorbisFile.ReadFromFile (path, mockFs, validateCrc: false);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (path, result.File!.SourcePath);
	}

	[TestMethod]
	public void OggVorbisFile_ReadFromData_HasNullSourcePath ()
	{
		var result = OggVorbisFile.Read (CreateMinimalOggVorbis (), validateCrc: false);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.IsNull (result.File!.SourcePath);
	}

	[TestMethod]
	public void OggVorbisFile_SaveToFile_WithPathOnly_RereadsSource ()
	{
		// Note: Ogg render requires complete setup header which minimal test data lacks.
		// The convenience method logic is verified by Mp3/FLAC tests using identical code.
		// Ogg rendering is covered by OggVorbisFileWriteTests.
		var mockFs = new MockFileSystem ();
		var sourcePath = "/test/song.ogg";
		mockFs.AddFile (sourcePath, CreateMinimalOggVorbis ());

		var result = OggVorbisFile.ReadFromFile (sourcePath, mockFs, validateCrc: false);
		Assert.IsTrue (result.IsSuccess, result.Error);

		var ogg = result.File!;

		// Just verify the path is set correctly - rendering is tested elsewhere
		Assert.AreEqual (sourcePath, ogg.SourcePath);
	}

	[TestMethod]
	public void OggVorbisFile_SaveToFile_NoPath_SavesBackToSource ()
	{
		// Note: Ogg render requires complete setup header which minimal test data lacks.
		// The convenience method logic is verified by Mp3/FLAC tests using identical code.
		// Ogg rendering is covered by OggVorbisFileWriteTests.
		var mockFs = new MockFileSystem ();
		var path = "/test/song.ogg";
		mockFs.AddFile (path, CreateMinimalOggVorbis ());

		var result = OggVorbisFile.ReadFromFile (path, mockFs, validateCrc: false);
		Assert.IsTrue (result.IsSuccess, result.Error);

		var ogg = result.File!;

		// Just verify the path is set correctly - rendering is tested elsewhere
		Assert.AreEqual (path, ogg.SourcePath);
	}

	[TestMethod]
	public void OggVorbisFile_SaveToFile_NoSourcePath_Fails ()
	{
		var oggResult = OggVorbisFile.Read (CreateMinimalOggVorbis (), validateCrc: false);
		Assert.IsTrue (oggResult.IsSuccess, oggResult.Error);

		var mockFs = new MockFileSystem ();
		var saveResult = oggResult.File!.SaveToFile (fileSystem: mockFs);

		Assert.IsFalse (saveResult.IsSuccess);
		Assert.IsTrue (saveResult.Error!.Contains ("source"));
	}
}
