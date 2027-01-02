// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using TagLibSharp2.Core;
using TagLibSharp2.Dff;
using TagLibSharp2.Dsf;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// Tests that verify DSF and DFF have consistent API surfaces.
/// Written first (TDD) to define expected behavior.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Consistency")]
public class DsdApiConsistencyTests
{
	// ===== Property Type Consistency Tests =====

	[TestMethod]
	public void DsfFile_SampleRate_IsInt ()
	{
		// DSF should use int (not uint) to match AudioProperties and DFF
		var data = CreateMinimalDsfFile ();
		var result = DsfFile.Read (data);
		Assert.IsTrue (result.IsSuccess);

		// SampleRate should be int type
		int sampleRate = result.File!.SampleRate;
		Assert.AreEqual (2822400, sampleRate);
	}

	[TestMethod]
	public void DffFile_SampleRate_IsInt ()
	{
		var data = CreateMinimalDffFile ();
		var result = DffFile.Read (data);
		Assert.IsTrue (result.IsSuccess);

		int sampleRate = result.File!.SampleRate;
		Assert.AreEqual (2822400, sampleRate);
	}

	[TestMethod]
	public void DsfFile_Channels_PropertyExists ()
	{
		// DSF should have Channels property (not just ChannelCount)
		var data = CreateMinimalDsfFile ();
		var result = DsfFile.Read (data);
		Assert.IsTrue (result.IsSuccess);

		// Channels should exist and be int type
		int channels = result.File!.Channels;
		Assert.AreEqual (2, channels);
	}

	[TestMethod]
	public void DffFile_Channels_PropertyExists ()
	{
		var data = CreateMinimalDffFile ();
		var result = DffFile.Read (data);
		Assert.IsTrue (result.IsSuccess);

		int channels = result.File!.Channels;
		Assert.AreEqual (2, channels);
	}

	[TestMethod]
	public void DsfFile_BitsPerSample_IsInt ()
	{
		var data = CreateMinimalDsfFile ();
		var result = DsfFile.Read (data);
		Assert.IsTrue (result.IsSuccess);

		int bitsPerSample = result.File!.BitsPerSample;
		Assert.AreEqual (1, bitsPerSample);
	}

	[TestMethod]
	public void DffFile_BitsPerSample_PropertyExists ()
	{
		// DFF should have BitsPerSample on main class (not just Properties)
		var data = CreateMinimalDffFile ();
		var result = DffFile.Read (data);
		Assert.IsTrue (result.IsSuccess);

		int bitsPerSample = result.File!.BitsPerSample;
		Assert.AreEqual (1, bitsPerSample);
	}

	// ===== SampleCount Consistency Tests =====

	[TestMethod]
	public void DsfFile_SampleCount_IsPublic ()
	{
		var data = CreateMinimalDsfFile ();
		var result = DsfFile.Read (data);
		Assert.IsTrue (result.IsSuccess);

		ulong sampleCount = result.File!.SampleCount;
		Assert.IsTrue (sampleCount > 0);
		// The fmt chunk's "Sample count" field, which the fixture sets to 2,822,400: one second a channel at
		// DSD64 (DSF File Format Specification 1.01, FMT chunk).
		Assert.AreEqual (2_822_400UL, sampleCount);

		// That fixture's count is also its sampling frequency. This one's is not: one block of 4,096 bytes a channel
		// is 32,768 one-bit samples a channel, at the same 2,822,400 Hz.
		var oneBlock = DsfFile.Read (TestBuilders.Dsf.File (
			TestBuilders.Dsf.FmtChunk (1, 0, 2, 2, 2822400, 1, 32_768, 4096),
			TestBuilders.Dsf.DataChunk (new byte[2 * 4096])));
		Assert.IsTrue (oneBlock.IsSuccess, oneBlock.Error);
		Assert.AreEqual (32_768UL, oneBlock.File!.SampleCount);
		Assert.AreEqual (2_822_400, oneBlock.File.SampleRate);
	}

	[TestMethod]
	public void DffFile_SampleCount_IsPublic ()
	{
		// DFF should expose SampleCount publicly (like DSF)
		var data = CreateMinimalDffFile ();
		var result = DffFile.Read (data);
		Assert.IsTrue (result.IsSuccess);

		ulong sampleCount = result.File!.SampleCount;
		Assert.IsTrue (sampleCount > 0);
		// DSDIFF stores no count. The fixture's DSD sound data chunk is 4,096 bytes for two channels, each byte
		// eight one-bit samples of one channel (DSDIFF 1.5, DSD Sound Data Chunk): 4,096 x 8 / 2 = 16,384 samples
		// a channel.
		Assert.AreEqual (16_384UL, sampleCount);
	}

	// ===== SaveToFile API Consistency Tests =====

	[TestMethod]
	public void DffFile_SaveToFile_WithPathAndFileSystem_Exists ()
	{
		// DFF should have SaveToFile(string path, IFileSystem?) like DSF
		var data = CreateMinimalDffFile ();
		var result = DffFile.Read (data);
		Assert.IsTrue (result.IsSuccess);

		var mockFs = new MockFileSystem ();
		mockFs.AddFile ("/source.dff", data);

		// This overload should exist and work
		var file = result.File!;
		var saveResult = file.SaveToFile ("/output.dff", mockFs);
		Assert.IsTrue (saveResult.IsSuccess, saveResult.Error);
	}

	[TestMethod]
	public void DffFile_SaveToFile_NoArgs_UsesSourcePath ()
	{
		// DFF should have SaveToFile(IFileSystem?) like DSF
		var data = CreateMinimalDffFile ();
		var mockFs = new MockFileSystem ();
		mockFs.AddFile ("/music/song.dff", data);

		var readResult = DffFile.ReadFromFile ("/music/song.dff", mockFs);
		Assert.IsTrue (readResult.IsSuccess);

		var file = readResult.File!;
		file.EnsureId3v2Tag ().Title = "Test";

		// Should save back to source path
		var saveResult = file.SaveToFile (mockFs);
		Assert.IsTrue (saveResult.IsSuccess, saveResult.Error);

		// Verify it was saved
		var savedData = mockFs.ReadAllBytes ("/music/song.dff");
		AssertSavedTitle (savedData, "Test");
		var reparsed = DffFile.Read (savedData);
		Assert.AreEqual ("Test", reparsed.File!.Id3v2Tag!.Title);
	}

	[TestMethod]
	public void DffFile_SaveToFile_RespectsSourceFileSystem ()
	{
		// When reading with a custom IFileSystem, saving should use it too
		var data = CreateMinimalDffFile ();
		var mockFs = new MockFileSystem ();
		mockFs.AddFile ("/music/song.dff", data);

		var readResult = DffFile.ReadFromFile ("/music/song.dff", mockFs);
		Assert.IsTrue (readResult.IsSuccess);

		var file = readResult.File!;
		file.EnsureId3v2Tag ().Title = "Updated";

		// Save without specifying fileSystem - should use the one from ReadFromFile
		var saveResult = file.SaveToFile ();
		Assert.IsTrue (saveResult.IsSuccess, saveResult.Error);

		// Verify it was saved to the mock filesystem
		Assert.IsTrue (mockFs.FileExists ("/music/song.dff"));
		var savedData = mockFs.ReadAllBytes ("/music/song.dff");
		AssertSavedTitle (savedData, "Updated");
		var reparsed = DffFile.Read (savedData);
		Assert.AreEqual ("Updated", reparsed.File!.Id3v2Tag!.Title);
	}

	[TestMethod]
	public async Task DffFile_SaveToFileAsync_WithPath_Exists ()
	{
		// DFF should have SaveToFileAsync(string path, IFileSystem?, CancellationToken) like DSF
		var data = CreateMinimalDffFile ();
		var mockFs = new MockFileSystem ();
		// A copy: the file system keeps the array it is given and hands that array out, and the source is compared
		// with these bytes below.
		mockFs.AddFile ("/source.dff", [.. data]);

		var readResult = await DffFile.ReadFromFileAsync ("/source.dff", mockFs);
		Assert.IsTrue (readResult.IsSuccess);

		var file = readResult.File!;
		file.EnsureId3v2Tag ().Title = "Async Test";

		// This overload should exist
		var saveResult = await file.SaveToFileAsync ("/output.dff", mockFs);
		Assert.IsTrue (saveResult.IsSuccess, saveResult.Error);

		var savedData = mockFs.ReadAllBytes ("/output.dff");
		AssertSavedTitle (savedData, "Async Test");
		CollectionAssert.AreEqual (data, mockFs.ReadAllBytes ("/source.dff"), "the source is not written");
		var reparsed = DffFile.Read (savedData);
		Assert.AreEqual ("Async Test", reparsed.File!.Id3v2Tag!.Title);
	}

	// ===== AudioProperties Consistency Tests =====

	[TestMethod]
	public void DsfAudioProperties_Channels_MatchesFileChannels ()
	{
		var data = CreateMinimalDsfFile ();
		var result = DsfFile.Read (data);
		Assert.IsTrue (result.IsSuccess);

		// The fmt chunk of the fixture says two channels (its "channel num" field), and both views report it.
		Assert.AreEqual (2, result.File!.Channels);
		Assert.AreEqual (2, result.File.Properties!.Channels);
	}

	[TestMethod]
	public void DffAudioProperties_Channels_MatchesFileChannels ()
	{
		var data = CreateMinimalDffFile ();
		var result = DffFile.Read (data);
		Assert.IsTrue (result.IsSuccess);

		// The CHNL chunk of the fixture says two channels, and both views report it.
		Assert.AreEqual (2, result.File!.Channels);
		Assert.AreEqual (2, result.File.Properties!.Channels);
	}

	// ===== Helper Methods =====

	// The title as the saved bytes hold it, read by the specifications and not by this library: the file's chunk
	// sizes add up (ContainerSizes), and it holds one TIT2 frame, which is its ID, a four-byte size, two flag bytes,
	// an encoding byte and the text (ID3v2.4 frames §4.2). The size is under 128, where the v2.3 and the syncsafe
	// v2.4 form are the same byte, and the titles are ASCII, the same bytes in ISO-8859-1 (0) and UTF-8 (3).
	static void AssertSavedTitle (byte[] saved, string title)
	{
		CollectionAssert.AreEqual (Array.Empty<string> (), Kit.Contracts.ContainerSizes.Problems (saved));
		Assert.AreEqual (1, Kit.Bytes.Count (saved, "TIT2"u8), "one title frame");
		var frame = saved.AsSpan (saved.AsSpan ().IndexOf ("TIT2"u8));
		CollectionAssert.AreEqual (new byte[] { 0, 0, 0, (byte)(1 + title.Length) }, frame.Slice (4, 4).ToArray (), "frame size");
		Assert.IsTrue (frame[10] is 0 or 3, $"text encoding {frame[10]}");
		Assert.AreEqual (title, System.Text.Encoding.ASCII.GetString (frame.Slice (11, title.Length)));
	}

	private static byte[] CreateMinimalDsfFile () => TestBuilders.Dsf.File (
		TestBuilders.Dsf.FmtChunk (1, 0, 2, 2, 2822400, 1, 2822400, 4096),
		TestBuilders.Dsf.DataChunk (new byte[88]));

	private static byte[] CreateMinimalDffFile () => TestBuilders.Dff.Frm8 (
		TestBuilders.Dff.VersionChunk (),
		TestBuilders.Dff.StandardProp (2822400, 2),
		TestBuilders.Dff.Chunk ("DSD ", new byte[16384 * 2 / 8], padByte: null));
}
