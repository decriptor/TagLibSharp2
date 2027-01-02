// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using TagLibSharp2.Ape;
using TagLibSharp2.Core;
using TagLibSharp2.Tests.Core;

namespace TagLibSharp2.Tests.Ape;

[TestClass]
[TestCategory ("Unit")]
[TestCategory ("MonkeysAudio")]
public class MonkeysAudioFileTests
{
	[TestMethod]
	public void Parse_ValidMagic_ReturnsSuccess ()
	{
		var data = TestBuilders.MonkeysAudio.CreateNewFormat (version: 3990);
		var result = MonkeysAudioFile.Read (data);
		Assert.IsTrue (result.IsSuccess, result.Error);
	}

	[TestMethod]
	public void Parse_InvalidMagic_ReturnsError ()
	{
		var data = new byte[100];
		data[0] = (byte)'X';
		data[1] = (byte)'X';
		data[2] = (byte)'X';
		data[3] = (byte)'X';

		var result = MonkeysAudioFile.Read (data);
		Assert.IsFalse (result.IsSuccess);
		Assert.IsTrue (result.Error!.Contains ("magic") || result.Error.Contains ("MAC"));
	}

	[TestMethod]
	public void Parse_TooShort_ReturnsError ()
	{
		var data = new byte[3]; // Too short for magic
		var result = MonkeysAudioFile.Read (data);
		Assert.IsFalse (result.IsSuccess);
	}

	[TestMethod]
	public void Parse_Version3990_ParsesCorrectly ()
	{
		// Version 3.99 = 3990 (new format with descriptor)
		var data = TestBuilders.MonkeysAudio.CreateNewFormat (version: 3990);
		var result = MonkeysAudioFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (3990, result.File!.Version);
	}

	[TestMethod]
	public void Parse_Version3970_ParsesCorrectly ()
	{
		// Version 3.97 = 3970 (old format, last version without descriptor)
		var data = TestBuilders.MonkeysAudio.CreateOldFormat (version: 3970, sampleRate: 48000, channels: 1, compressionLevel: 3000);
		var result = MonkeysAudioFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (3970, result.File!.Version);
		// The old header's own fields, which are not where a descriptor file has them: the compression level
		// straight after the version, then the format flags, the channels and the sample rate. ExifTool 13.71
		// reads these bytes as APEVersion 3.97, CompressionLevel 3000, Channels 1 and SampleRate 48000.
		Assert.AreEqual (48000, result.File.SampleRate);
		Assert.AreEqual (1, result.File.Channels);
		Assert.AreEqual (3000, result.File.CompressionLevel);
	}

	[TestMethod]
	public void Parse_Version3980_UsesDescriptorFormat ()
	{
		// Version 3.98+ uses APE_DESCRIPTOR
		var data = TestBuilders.MonkeysAudio.CreateNewFormat (version: 3980, sampleRate: 48000, channels: 1, bitsPerSample: 24, compressionLevel: 4000);
		var result = MonkeysAudioFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (3980, result.File!.Version);
		// 3.98 is the first version with a descriptor: its header, after the 52-byte descriptor, holds the
		// compression level, the bits per sample, the channels and the sample rate. ExifTool 13.71 reads these
		// bytes as CompressionLevel 4000, BitsPerSample 24, Channels 1 and SampleRate 48000.
		Assert.AreEqual (48000, result.File.SampleRate);
		Assert.AreEqual (1, result.File.Channels);
		Assert.AreEqual (24, result.File.BitsPerSample);
		Assert.AreEqual (4000, result.File.CompressionLevel);
	}

	[TestMethod]
	public void Parse_ExtractsSampleRate ()
	{
		var data = TestBuilders.MonkeysAudio.CreateNewFormat (version: 3990, sampleRate: 44100);
		var result = MonkeysAudioFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (44100, result.File!.SampleRate);
	}

	[TestMethod]
	public void Parse_ExtractsChannels ()
	{
		var data = TestBuilders.MonkeysAudio.CreateNewFormat (version: 3990, channels: 2);
		var result = MonkeysAudioFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (2, result.File!.Channels);
	}

	[TestMethod]
	public void Parse_ExtractsBitsPerSample ()
	{
		var data = TestBuilders.MonkeysAudio.CreateNewFormat (version: 3990, bitsPerSample: 16);
		var result = MonkeysAudioFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (16, result.File!.BitsPerSample);
	}

	[TestMethod]
	public void Parse_ExtractsTotalFrames ()
	{
		var data = TestBuilders.MonkeysAudio.CreateNewFormat (version: 3990, totalFrames: 1000);
		var result = MonkeysAudioFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (1000u, result.File!.TotalFrames);
	}

	[TestMethod]
	public void Parse_CalculatesDuration ()
	{
		// Every frame but the last holds blocks per frame, and the last holds the final frame blocks: 99 frames
		// of 73728 blocks and one of 4410 are 99 x 73728 + 4410 = 7303482 samples. MediaInfo 26.12 reports these
		// bytes as 165611 ms, and ffprobe 9.1 gives duration_ts 7303482 for the same header with a seek table
		// (MonkeysAudioHeaderTests, the first new-format row). The three fields differ, so one read from another's
		// place, or a frame too many, gives another count.
		var data = TestBuilders.MonkeysAudio.CreateNewFormat (version: 3990, sampleRate: 44100, totalFrames: 100, blocksPerFrame: 73728, finalFrameBlocks: 4410);
		var result = MonkeysAudioFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.IsNotNull (result.File!.Properties);
		// 7303482 / 44100 = 165.61183673... seconds, to the 100 ns a TimeSpan counts.
		Assert.AreEqual (7303482 / 44100.0, result.File.Properties!.Duration.TotalSeconds, 0.0000002);
	}

	[TestMethod]
	public void Parse_ExtractsCompressionLevel ()
	{
		// ExifTool 13.71 reads these bytes as CompressionLevel 4000. It is not the 2000 of the other fixtures, so a
		// constant does not pass.
		var data = TestBuilders.MonkeysAudio.CreateNewFormat (version: 3990, compressionLevel: 4000);
		var result = MonkeysAudioFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (4000, result.File!.CompressionLevel);
	}

	[TestMethod]
	public void Properties_MatchesFileProperties ()
	{
		var data = TestBuilders.MonkeysAudio.CreateNewFormat (version: 3990, sampleRate: 48000, channels: 2, bitsPerSample: 24);
		var result = MonkeysAudioFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		var file = result.File!;
		var props = file.Properties!;

		Assert.AreEqual (file.SampleRate, props.SampleRate);
		Assert.AreEqual (file.Channels, props.Channels);
		Assert.AreEqual (file.BitsPerSample, props.BitsPerSample);
		// And both are the header's fields: ExifTool 13.71 reads these bytes as SampleRate 48000, Channels 2 and
		// BitsPerSample 24.
		Assert.AreEqual (48000, props.SampleRate);
		Assert.AreEqual (2, props.Channels);
		Assert.AreEqual (24, props.BitsPerSample);
	}

	[TestMethod]
	public void Parse_NoTag_ApeTagIsNull ()
	{
		var data = TestBuilders.MonkeysAudio.CreateNewFormat (version: 3990);
		var result = MonkeysAudioFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.IsNull (result.File!.ApeTag);
	}

	[TestMethod]
	public void Parse_WithApeTag_ReadsTitle ()
	{
		var data = CreateMinimalApeFileWithTag (version: 3990, title: "Test Song");
		var result = MonkeysAudioFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.IsNotNull (result.File!.ApeTag);
		Assert.AreEqual ("Test Song", result.File.ApeTag!.Title);
	}

	[TestMethod]
	public void Parse_WithApeTag_ReadsArtist ()
	{
		var data = CreateMinimalApeFileWithTag (version: 3990, artist: "Test Artist");
		var result = MonkeysAudioFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.IsNotNull (result.File!.ApeTag);
		Assert.AreEqual ("Test Artist", result.File.ApeTag!.Artist);
	}

	[TestMethod]
	public void EnsureApeTag_CreatesTag ()
	{
		var data = TestBuilders.MonkeysAudio.CreateNewFormat (version: 3990);
		var result = MonkeysAudioFile.Read (data);
		Assert.IsTrue (result.IsSuccess, result.Error);

		var file = result.File!;
		Assert.IsNull (file.ApeTag);

		var tag = file.EnsureApeTag ();
		Assert.IsNotNull (tag);
		Assert.AreSame (tag, file.ApeTag);
	}

	[TestMethod]
	public void RemoveApeTag_RemovesExistingTag ()
	{
		var data = CreateMinimalApeFileWithTag (version: 3990, title: "Test");
		var result = MonkeysAudioFile.Read (data);
		Assert.IsTrue (result.IsSuccess, result.Error);

		var file = result.File!;
		Assert.IsNotNull (file.ApeTag);

		file.RemoveApeTag ();
		Assert.IsNull (file.ApeTag);
	}

	[TestMethod]
	public void ReadFromFile_ValidFile_ReturnsSuccess ()
	{
		var data = TestBuilders.MonkeysAudio.CreateNewFormat (version: 3990);
		var mockFs = new MockFileSystem ();
		mockFs.AddFile ("/test.ape", data);

		var result = MonkeysAudioFile.ReadFromFile ("/test.ape", mockFs);
		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.IsNotNull (result.File);
	}

	[TestMethod]
	public async Task ReadFromFileAsync_ValidFile_ReturnsSuccess ()
	{
		var data = TestBuilders.MonkeysAudio.CreateNewFormat (version: 3990);
		var mockFs = new MockFileSystem ();
		mockFs.AddFile ("/test.ape", data);

		var result = await MonkeysAudioFile.ReadFromFileAsync ("/test.ape", mockFs);
		Assert.IsTrue (result.IsSuccess, result.Error);
	}

	[TestMethod]
	public void SaveToFile_PreservesAudioData ()
	{
		var data = TestBuilders.MonkeysAudio.CreateNewFormat (version: 3990);
		var mockFs = new MockFileSystem ();
		mockFs.AddFile ("/test.ape", data);

		var readResult = MonkeysAudioFile.ReadFromFile ("/test.ape", mockFs);
		Assert.IsTrue (readResult.IsSuccess);

		var file = readResult.File!;
		file.EnsureApeTag ().Title = "New Title";

		var saveResult = file.SaveToFile ("/output.ape", mockFs);
		Assert.IsTrue (saveResult.IsSuccess, saveResult.Error);

		// Re-read and verify
		var verifyResult = MonkeysAudioFile.ReadFromFile ("/output.ape", mockFs);
		Assert.IsTrue (verifyResult.IsSuccess);
		Assert.AreEqual ("New Title", verifyResult.File!.ApeTag!.Title);
	}

	[TestMethod]
	public void SaveToFile_WithoutPath_UsesSourcePath ()
	{
		var data = TestBuilders.MonkeysAudio.CreateNewFormat (version: 3990);
		var mockFs = new MockFileSystem ();
		mockFs.AddFile ("/music/song.ape", data);

		var readResult = MonkeysAudioFile.ReadFromFile ("/music/song.ape", mockFs);
		Assert.IsTrue (readResult.IsSuccess);

		var file = readResult.File!;
		file.EnsureApeTag ().Title = "Updated";

		var saveResult = file.SaveToFile (mockFs);
		Assert.IsTrue (saveResult.IsSuccess, saveResult.Error);

		// Verify saved to original path
		var verifyResult = MonkeysAudioFile.ReadFromFile ("/music/song.ape", mockFs);
		Assert.AreEqual ("Updated", verifyResult.File!.ApeTag!.Title);
	}

	[TestMethod]
	public void Render_WithNewTag_AppendsTagToAudioData ()
	{
		var data = TestBuilders.MonkeysAudio.CreateNewFormat (version: 3990);
		var result = MonkeysAudioFile.Read (data);
		Assert.IsTrue (result.IsSuccess);

		var file = result.File!;
		file.EnsureApeTag ().Title = "Test";

		var rendered = file.Render (data);

		// Rendered data should be larger than original (tag added)
		Assert.IsTrue (rendered.Length > data.Length);

		// Should still be valid APE file
		var reparsed = MonkeysAudioFile.Read (rendered);
		Assert.IsTrue (reparsed.IsSuccess);
		Assert.AreEqual ("Test", reparsed.File!.ApeTag!.Title);
	}

	[TestMethod]
	public void Render_RemoveTag_StripsTagFromFile ()
	{
		var data = CreateMinimalApeFileWithTag (version: 3990, title: "Original");
		var result = MonkeysAudioFile.Read (data);
		Assert.IsTrue (result.IsSuccess);

		var file = result.File!;
		file.RemoveApeTag ();

		var rendered = file.Render (data);

		// Re-parse should have no tag
		var reparsed = MonkeysAudioFile.Read (rendered);
		Assert.IsTrue (reparsed.IsSuccess);
		Assert.IsNull (reparsed.File!.ApeTag);
	}

	[TestMethod]
	public void Render_Id3v1AfterApe_RewritesOneTagAndRemoveLeavesAudio ()
	{
		ApeTagTestData.AssertId3v1SaveRoundTrip (
			TestBuilders.MonkeysAudio.CreateNewFormat (version: 3990),
			ApeTagTestData.OpenMonkeysAudio);
	}

	[TestMethod]
	public void Parse_OldFormat_ExtractsSampleRate ()
	{
		// ExifTool 13.71 reads these bytes as SampleRate 48000. It is not the 44100 of the other fixtures, so a
		// constant does not pass.
		var data = TestBuilders.MonkeysAudio.CreateOldFormat (version: 3970, sampleRate: 48000);
		var result = MonkeysAudioFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (48000, result.File!.SampleRate);
	}

	[TestMethod]
	public void Parse_OldFormat_ExtractsChannels ()
	{
		// ExifTool 13.71 reads these bytes as Channels 1. It is not the 2 of the other fixtures, so a constant does
		// not pass.
		var data = TestBuilders.MonkeysAudio.CreateOldFormat (version: 3970, channels: 1);
		var result = MonkeysAudioFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (1, result.File!.Channels);
	}

	[TestMethod]
	public void Parse_OldFormat_ExtractsBitsPerSample ()
	{
		// An old header has no bits per sample field: format flag 0x0008 says 24 bits. MediaInfo 26.12 reports
		// these bytes as 24 bits, and ffprobe 9.1 gives bits_per_raw_sample 24 for an old header with the flag
		// (MonkeysAudioHeaderTests.OldFormat_BitsPerSampleComesFromTheFormatFlags). 16 is what a reader that
		// ignored the flags would give.
		var data = TestBuilders.MonkeysAudio.CreateOldFormat (version: 3970, formatFlags: 0x0008, writeBitsPerSample: false);
		var result = MonkeysAudioFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (24, result.File!.BitsPerSample);
	}

	[TestMethod]
	[DataRow (3800, 2000, 9216)]
	[DataRow (3800, 4000, 73728)]
	[DataRow (3880, 2000, 9216)]
	[DataRow (3880, 4000, 73728)]
	[DataRow (3910, 2000, 73728)]
	[DataRow (3950, 2000, 73728 * 4)]
	[DataRow (3790, 2000, 9216)]
	public void Parse_OldFormat_DurationUsesBlocksPerFrameTable (int version, int compression, int blocksPerFrame)
	{
		const int sampleRate = 44100;
		const uint totalFrames = 2;
		const uint finalFrameBlocks = 44100;
		var data = TestBuilders.MonkeysAudio.CreateOldFormat (
			version: version,
			sampleRate: sampleRate,
			compressionLevel: compression,
			totalFrames: totalFrames,
			finalFrameBlocks: finalFrameBlocks);

		var result = MonkeysAudioFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		var samples = (ulong)(totalFrames - 1) * (uint)blocksPerFrame + finalFrameBlocks;
		var expectedSeconds = (double)samples / sampleRate;
		Assert.AreEqual (expectedSeconds, result.File!.Properties.Duration.TotalSeconds, 0.005);
		Assert.AreEqual ((uint)blocksPerFrame, result.File.BlocksPerFrame);
	}

	[TestMethod]
	public void Parse_HighResAudio_96kHz24bit ()
	{
		var data = TestBuilders.MonkeysAudio.CreateNewFormat (version: 3990, sampleRate: 96000, bitsPerSample: 24);
		var result = MonkeysAudioFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (96000, result.File!.SampleRate);
		Assert.AreEqual (24, result.File.BitsPerSample);
	}

	[TestMethod]
	public void Parse_MonoFile ()
	{
		var data = TestBuilders.MonkeysAudio.CreateNewFormat (version: 3990, channels: 1);
		var result = MonkeysAudioFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (1, result.File!.Channels);
	}

	[TestMethod]
	public void Parse_MultiChannel_5Point1 ()
	{
		var data = TestBuilders.MonkeysAudio.CreateNewFormat (version: 3990, channels: 6);
		var result = MonkeysAudioFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (6, result.File!.Channels);
	}

	/// <summary>An APEv2 tag the Kit builds from the item layout, at the end of a file, is the file's tag.</summary>
	[TestMethod]
	public void Parse_WithApeTag_ReadsTitleAndArtist ()
	{
		byte[] data = [.. TestBuilders.MonkeysAudio.CreateNewFormat (version: 3990), .. TestBuilders.Ape.CreateTitleArtistTag ("Test Song", "Test Artist")];

		var result = MonkeysAudioFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual ("Test Song", result.File!.ApeTag!.Title);
		Assert.AreEqual ("Test Artist", result.File.ApeTag.Artist);
	}

	/// <summary>
	/// A save with no path writes the file the object was read from: its bytes there are the audio as it was, then a
	/// tag that holds the new title (read from the bytes by <see cref="ApeTagItemOrderTests.Keys"/>).
	/// </summary>
	[TestMethod]
	[DataRow (false)]
	[DataRow (true)]
	public async Task Save_WithoutAPath_WritesTheSourceFile (bool async)
	{
		var audio = TestBuilders.MonkeysAudio.CreateNewFormat (version: 3990);
		var files = new MockFileSystem ();
		files.AddFile ("/music/song.ape", audio);
		var read = async ? await MonkeysAudioFile.ReadFromFileAsync ("/music/song.ape", files) : MonkeysAudioFile.ReadFromFile ("/music/song.ape", files);
		Assert.IsTrue (read.IsSuccess, read.Error);
		Assert.AreEqual ("/music/song.ape", read.File!.SourcePath);
		Assert.IsNull (read.File.ApeTag);
		var tag = read.File.EnsureApeTag ();
		Assert.AreSame (tag, read.File.ApeTag);
		tag.Title = "Updated";

		var saved = async ? await read.File.SaveToFileAsync (files) : read.File.SaveToFile (files);

		Assert.IsTrue (saved.IsSuccess, saved.Error);
		var bytes = files.ReadAllBytes ("/music/song.ape");
		CollectionAssert.AreEqual (audio, bytes[..audio.Length], "the audio");
		CollectionAssert.AreEqual ((string[])["Title=Updated"], ApeTagItemOrderTests.Keys (bytes[audio.Length..]));
	}

	/// <summary>
	/// Creates APE file with APEv2 tag
	/// </summary>
	private static byte[] CreateMinimalApeFileWithTag (
		int version = 3990,
		string? title = null,
		string? artist = null) =>
		[.. TestBuilders.MonkeysAudio.CreateNewFormat (version), .. TestBuilders.Ape.CreateTitleArtistTag (title, artist)];
}
