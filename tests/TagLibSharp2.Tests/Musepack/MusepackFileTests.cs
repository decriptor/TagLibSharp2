// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Ape;
using TagLibSharp2.Core;
using TagLibSharp2.Musepack;
using TagLibSharp2.Tests.Ape;
using TagLibSharp2.Tests.Core;

namespace TagLibSharp2.Tests.Musepack;

[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Musepack")]
public class MusepackFileTests
{
	// Musepack sample rate table (SV7)
	private static readonly int[] SampleRateTable = [44100, 48000, 37800, 32000];

	[TestMethod]
	public void Parse_SV7Magic_ReturnsSuccess ()
	{
		var data = TestBuilders.Musepack.CreateSv7 ();
		var result = MusepackFile.Read (data);
		Assert.IsTrue (result.IsSuccess, result.Error);
	}

	[TestMethod]
	public void Parse_SV8Magic_ReturnsSuccess ()
	{
		var data = TestBuilders.Musepack.CreateSv8 ();
		var result = MusepackFile.Read (data);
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

		var result = MusepackFile.Read (data);
		Assert.IsFalse (result.IsSuccess);
		Assert.IsTrue (result.Error!.Contains ("magic") || result.Error.Contains ("MP+") || result.Error.Contains ("MPCK"));
	}

	[TestMethod]
	public void Parse_TooShort_ReturnsError ()
	{
		var data = new byte[3]; // Too short for magic
		var result = MusepackFile.Read (data);
		Assert.IsFalse (result.IsSuccess);
	}

	[TestMethod]
	public void Parse_SV7_ExtractsVersion ()
	{
		var data = TestBuilders.Musepack.CreateSv7 (streamVersion: 7);
		var result = MusepackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (7, result.File!.StreamVersion);
	}

	[TestMethod]
	public void Parse_SV7_ExtractsSampleRate_44100 ()
	{
		// 44100 = index 0 in sample rate table
		var data = TestBuilders.Musepack.CreateSv7 (sampleRateIndex: 0);
		var result = MusepackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (44100, result.File!.SampleRate);
	}

	[TestMethod]
	public void Parse_SV7_ExtractsSampleRate_48000 ()
	{
		// 48000 = index 1 in sample rate table
		var data = TestBuilders.Musepack.CreateSv7 (sampleRateIndex: 1);
		var result = MusepackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (48000, result.File!.SampleRate);
	}

	[TestMethod]
	public void Parse_SV7_RateIndexInLowBitsOfByte10_Reports48000 ()
	{
		// 48kHz-8.7.mpc stores the rate index in the low 2 bits of byte 10.
		// 0xA1 is index 1 (48000). Bits 30-31 of the dword at offset 10 stay 0.
		var data = new byte[32];
		"MP+"u8.CopyTo (data);
		data[3] = 0x07;
		data[4] = 209;
		data[10] = 0xA1;

		var result = MusepackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (48000, result.File!.SampleRate);
		Assert.AreEqual (TimeSpan.FromSeconds (209 * 1152 / 48000.0), result.File.Properties.Duration);
	}

	[TestMethod]
	public void Parse_SV7_ExtractsChannels ()
	{
		var data = TestBuilders.Musepack.CreateSv7 ();
		var result = MusepackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (2, result.File!.Channels);
	}

	[TestMethod]
	public void Parse_SV7_ExtractsFrameCount ()
	{
		var data = TestBuilders.Musepack.CreateSv7 (frameCount: 1000);
		var result = MusepackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (1000u, result.File!.FrameCount);
	}

	[TestMethod]
	public void Parse_SV8_ExtractsVersion ()
	{
		var data = TestBuilders.Musepack.CreateSv8 ();
		var result = MusepackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (8, result.File!.StreamVersion);
	}

	// Musepack SV8 Stream Header packet: after the two sample counts come the sample frequency (3 bits: 0 = 44100 Hz,
	// 1 = 48000, 2 = 37800, 3 = 32000), the maximum used bands (5 bits) and the channel count minus one (4 bits).
	// The two bytes are written here bit by bit, with 31 bands, so the fields beside each one are not zero.
	// No row is 44100 Hz with 2 channels, the pair a reader that skipped the packet might report.
	[TestMethod]
	[DataRow (0, 44100, 1)]
	[DataRow (1, 48000, 2)]
	[DataRow (2, 37800, 1)]
	[DataRow (3, 32000, 2)]
	[DataRow (1, 48000, 6)]
	public void Parse_SV8_StreamHeader_ReadsTheSampleRateAndChannels (int frequencyIndex, int rate, int channels)
	{
		var frequencyAndBands = (byte)((frequencyIndex << 5) | 0x1F);
		var channelsAndFlags = (byte)(((channels - 1) << 4) | 0x0F);
		var data = TestBuilders.Musepack.CreateSv8WithPackedBytes (frequencyAndBands, channelsAndFlags, sampleCount: 1000);

		var file = MusepackFile.Read (data).File!;

		Assert.AreEqual (rate, file.SampleRate);
		Assert.AreEqual (channels, file.Channels);
		Assert.AreEqual (rate, file.Properties.SampleRate);
		Assert.AreEqual (channels, file.Properties.Channels);
	}

	[TestMethod]
	public void Parse_SV8_ExtractsSampleRate ()
	{
		var data = TestBuilders.Musepack.CreateSv8 (sampleRate: 44100);
		var result = MusepackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (44100, result.File!.SampleRate);
	}

	[TestMethod]
	public void Parse_SV8_ExtractsChannels ()
	{
		var data = TestBuilders.Musepack.CreateSv8 (channels: 2);
		var result = MusepackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (2, result.File!.Channels);
	}

	[TestMethod]
	public void Parse_SV8_ExtractsTotalSamples ()
	{
		var data = TestBuilders.Musepack.CreateSv8 (totalSamples: 441000);
		var result = MusepackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (441000UL, result.File!.TotalSamples);
	}

	[TestMethod]
	public void Parse_SV7_Duration_IsTheFramesTimes1152OverTheRate ()
	{
		// An SV7 frame is 1152 samples: 441 frames at 44100 Hz are 441 * 1152 / 44100 = 11.52 s.
		var data = TestBuilders.Musepack.CreateSv7 (frameCount: 441, sampleRateIndex: 0);

		var file = MusepackFile.Read (data).File!;

		Assert.AreEqual (TimeSpan.FromMilliseconds (11520), file.Properties.Duration);
	}

	[TestMethod]
	public void Parse_SV8_Duration_IsTheSampleCountOverTheRate ()
	{
		// The stream header's sample count over its rate: 480000 samples at 48000 Hz are 10 s.
		var data = TestBuilders.Musepack.CreateSv8 (totalSamples: 480000, sampleRate: 48000);

		var file = MusepackFile.Read (data).File!;

		Assert.AreEqual (TimeSpan.FromSeconds (10), file.Properties.Duration);
	}

	[TestMethod]
	public void Parse_SV7_CalculatesDuration ()
	{
		// 1152 samples per frame * 100 frames at 44100 Hz
		var data = TestBuilders.Musepack.CreateSv7 (frameCount: 100, sampleRateIndex: 0);
		var result = MusepackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.IsNotNull (result.File!.Properties);
		// Duration should be approximately (100 * 1152) / 44100 ≈ 2.6 seconds
		var expectedDuration = 100.0 * 1152 / 44100;
		Assert.IsTrue (Math.Abs (result.File.Properties!.Duration.TotalSeconds - expectedDuration) < 0.1);
	}

	[TestMethod]
	public void Parse_SV8_CalculatesDuration ()
	{
		// 441000 samples at 44100 Hz = 10 seconds
		var data = TestBuilders.Musepack.CreateSv8 (totalSamples: 441000, sampleRate: 44100);
		var result = MusepackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.IsNotNull (result.File!.Properties);
		Assert.IsTrue (result.File.Properties!.Duration.TotalSeconds > 9.9 && result.File.Properties.Duration.TotalSeconds < 10.1);
	}

	[TestMethod]
	public void Properties_MatchesFileProperties ()
	{
		var data = TestBuilders.Musepack.CreateSv7 (sampleRateIndex: 1);
		var result = MusepackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		var file = result.File!;
		var props = file.Properties!;

		Assert.AreEqual (file.SampleRate, props.SampleRate);
		Assert.AreEqual (file.Channels, props.Channels);
	}

	[TestMethod]
	public void Parse_NoTag_ApeTagIsNull ()
	{
		var data = TestBuilders.Musepack.CreateSv7 ();
		var result = MusepackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.IsNull (result.File!.ApeTag);
	}

	[TestMethod]
	public void Parse_WithApeTag_ReadsTitle ()
	{
		var data = CreateMusepackFileWithTag (title: "Test Song");
		var result = MusepackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.IsNotNull (result.File!.ApeTag);
		Assert.AreEqual ("Test Song", result.File.ApeTag!.Title);
	}

	[TestMethod]
	public void Parse_WithApeTag_ReadsArtist ()
	{
		var data = CreateMusepackFileWithTag (artist: "Test Artist");
		var result = MusepackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.IsNotNull (result.File!.ApeTag);
		Assert.AreEqual ("Test Artist", result.File.ApeTag!.Artist);
	}

	[TestMethod]
	public void EnsureApeTag_CreatesTag ()
	{
		var data = TestBuilders.Musepack.CreateSv7 ();
		var result = MusepackFile.Read (data);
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
		var data = CreateMusepackFileWithTag (title: "Test");
		var result = MusepackFile.Read (data);
		Assert.IsTrue (result.IsSuccess, result.Error);

		var file = result.File!;
		Assert.IsNotNull (file.ApeTag);

		file.RemoveApeTag ();
		Assert.IsNull (file.ApeTag);
	}

	[TestMethod]
	public void SaveToFile_NewTag_IsTheAudioBytesThenTheWholeApeTag ()
	{
		var audio = TestBuilders.Musepack.CreateSv7 ();
		var mockFs = new MockFileSystem ();
		mockFs.AddFile ("/test.mpc", audio);
		var file = MusepackFile.ReadFromFile ("/test.mpc", mockFs).File!;
		file.EnsureApeTag ().Title = "New Title";

		var saveResult = file.SaveToFile ("/output.mpc", mockFs);

		Assert.IsTrue (saveResult.IsSuccess, saveResult.Error);
		// The saved file is the audio bytes and then the tag, whole: an APEv2 header, the one text item (its value
		// length, its flags, the key "Title", a NUL and the value) and the footer, as the Kit builds them from the APEv2
		// specification.
		byte[] expected = [.. audio, .. TestBuilders.Ape.CreateTitleArtistTag ("New Title", null)];
		CollectionAssert.AreEqual (expected, mockFs.ReadAllBytes ("/output.mpc"));

		var verifyResult = MusepackFile.ReadFromFile ("/output.mpc", mockFs);
		Assert.IsTrue (verifyResult.IsSuccess, verifyResult.Error);
		Assert.AreEqual ("New Title", verifyResult.File!.ApeTag!.Title);
	}

	[TestMethod]
	public void Render_RemoveTag_LeavesOnlyTheAudioBytes ()
	{
		var audio = TestBuilders.Musepack.CreateSv7 ();
		byte[] data = [.. audio, .. TestBuilders.Ape.CreateTitleArtistTag ("Original", null)];
		var file = MusepackFile.Read (data).File!;
		file.RemoveApeTag ();

		var rendered = file.Render (data);

		CollectionAssert.AreEqual (audio, rendered);
	}

	[TestMethod]
	public void Render_WithNoEdit_ReturnsTheBytesRead ()
	{
		var data = TestBuilders.Musepack.CreateWithMetadata (title: "Title", artist: "Artist");

		var rendered = MusepackFile.Read (data).File!.Render (data);

		CollectionAssert.AreEqual (data, rendered);
	}

	[TestMethod]
	public void ReadFromFile_ValidFile_ReturnsSuccess ()
	{
		var data = TestBuilders.Musepack.CreateSv7 ();
		var mockFs = new MockFileSystem ();
		mockFs.AddFile ("/test.mpc", data);

		var result = MusepackFile.ReadFromFile ("/test.mpc", mockFs);
		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.IsNotNull (result.File);
	}

	[TestMethod]
	public async Task ReadFromFileAsync_ValidFile_ReturnsSuccess ()
	{
		var data = TestBuilders.Musepack.CreateSv7 ();
		var mockFs = new MockFileSystem ();
		mockFs.AddFile ("/test.mpc", data);

		var result = await MusepackFile.ReadFromFileAsync ("/test.mpc", mockFs);
		Assert.IsTrue (result.IsSuccess, result.Error);
	}

	[TestMethod]
	public void SaveToFile_PreservesAudioData ()
	{
		var data = TestBuilders.Musepack.CreateSv7 ();
		var mockFs = new MockFileSystem ();
		mockFs.AddFile ("/test.mpc", data);

		var readResult = MusepackFile.ReadFromFile ("/test.mpc", mockFs);
		Assert.IsTrue (readResult.IsSuccess);

		var file = readResult.File!;
		file.EnsureApeTag ().Title = "New Title";

		var saveResult = file.SaveToFile ("/output.mpc", mockFs);
		Assert.IsTrue (saveResult.IsSuccess, saveResult.Error);

		// Re-read and verify
		var verifyResult = MusepackFile.ReadFromFile ("/output.mpc", mockFs);
		Assert.IsTrue (verifyResult.IsSuccess);
		Assert.AreEqual ("New Title", verifyResult.File!.ApeTag!.Title);
	}

	[TestMethod]
	public void Render_WithNewTag_AppendsTagToAudioData ()
	{
		var data = TestBuilders.Musepack.CreateSv7 ();
		var result = MusepackFile.Read (data);
		Assert.IsTrue (result.IsSuccess);

		var file = result.File!;
		file.EnsureApeTag ().Title = "Test";

		var rendered = file.Render (data);

		// Rendered data should be larger than original (tag added)
		Assert.IsTrue (rendered.Length > data.Length);

		// Should still be valid Musepack file
		var reparsed = MusepackFile.Read (rendered);
		Assert.IsTrue (reparsed.IsSuccess);
		Assert.AreEqual ("Test", reparsed.File!.ApeTag!.Title);
	}

	[TestMethod]
	public void Render_RemoveTag_StripsTagFromFile ()
	{
		var data = CreateMusepackFileWithTag (title: "Original");
		var result = MusepackFile.Read (data);
		Assert.IsTrue (result.IsSuccess);

		var file = result.File!;
		file.RemoveApeTag ();

		var rendered = file.Render (data);

		// Re-parse should have no tag
		var reparsed = MusepackFile.Read (rendered);
		Assert.IsTrue (reparsed.IsSuccess);
		Assert.IsNull (reparsed.File!.ApeTag);
	}

	[TestMethod]
	public void Render_Id3v1AfterApe_RewritesOneTagAndRemoveLeavesAudio ()
	{
		ApeTagTestData.AssertId3v1SaveRoundTrip (
			TestBuilders.Musepack.CreateSv7 (),
			ApeTagTestData.OpenMusepack);
	}

	// Musepack SV7 stream header: the sample frequency is a 2-bit index, 0 = 44100 Hz, 1 = 48000, 2 = 37800, 3 = 32000.
	[TestMethod]
	[DataRow (0, 44100)]
	[DataRow (1, 48000)]
	[DataRow (2, 37800)]
	[DataRow (3, 32000)]
	public void Parse_SV7_SampleRateIndex_ReadsTheRateItNames (int index, int rate)
	{
		var file = MusepackFile.Read (TestBuilders.Musepack.CreateSv7 (sampleRateIndex: index)).File!;

		Assert.AreEqual (rate, file.SampleRate);
		Assert.AreEqual (rate, file.Properties.SampleRate);
		Assert.AreEqual (2, file.Properties.Channels);
	}

	[TestMethod]
	public void Parse_AllSV7SampleRates ()
	{
		// Test all 4 SV7 sample rates
		for (int i = 0; i < SampleRateTable.Length; i++) {
			var data = TestBuilders.Musepack.CreateSv7 (sampleRateIndex: i);
			var result = MusepackFile.Read (data);

			Assert.IsTrue (result.IsSuccess, $"Failed for sample rate index {i}");
			Assert.AreEqual (SampleRateTable[i], result.File!.SampleRate, $"Wrong sample rate for index {i}");
		}
	}

	[TestMethod]
	public void Parse_SV7_DefaultsStereo ()
	{
		// SV7 format doesn't explicitly store channel count in header
		// It's always assumed stereo for most implementations
		var data = TestBuilders.Musepack.CreateSv7 ();
		var result = MusepackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (2, result.File!.Channels);
	}

	[TestMethod]
	public async Task SaveToFileAsync_PreservesAudioData ()
	{
		var data = TestBuilders.Musepack.CreateSv7 ();
		var mockFs = new MockFileSystem ();
		mockFs.AddFile ("/test.mpc", data);

		var readResult = await MusepackFile.ReadFromFileAsync ("/test.mpc", mockFs);
		Assert.IsTrue (readResult.IsSuccess);

		var file = readResult.File!;
		file.EnsureApeTag ().Title = "Async Title";

		var saveResult = await file.SaveToFileAsync ("/output.mpc", mockFs);
		Assert.IsTrue (saveResult.IsSuccess, saveResult.Error);

		// Re-read and verify
		var verifyResult = await MusepackFile.ReadFromFileAsync ("/output.mpc", mockFs);
		Assert.IsTrue (verifyResult.IsSuccess);
		Assert.AreEqual ("Async Title", verifyResult.File!.ApeTag!.Title);
	}

	[TestMethod]
	public void SaveToFile_WithoutPath_UsesSourcePath ()
	{
		var data = TestBuilders.Musepack.CreateSv7 ();
		var mockFs = new MockFileSystem ();
		mockFs.AddFile ("/music/song.mpc", data);

		var readResult = MusepackFile.ReadFromFile ("/music/song.mpc", mockFs);
		Assert.IsTrue (readResult.IsSuccess);

		var file = readResult.File!;
		file.EnsureApeTag ().Title = "Updated";

		var saveResult = file.SaveToFile (mockFs);
		Assert.IsTrue (saveResult.IsSuccess, saveResult.Error);

		// Verify saved to original path
		var verifyResult = MusepackFile.ReadFromFile ("/music/song.mpc", mockFs);
		Assert.AreEqual ("Updated", verifyResult.File!.ApeTag!.Title);
	}

	[TestMethod]
	public void Dispose_WithoutTag_DoesNotThrow ()
	{
		var data = TestBuilders.Musepack.CreateSv7 ();
		var result = MusepackFile.Read (data);
		Assert.IsTrue (result.IsSuccess);
		Assert.IsNull (result.File!.ApeTag);

		result.File.Dispose (); // Should not throw
	}

	[TestMethod]
	public void Dispose_CalledTwice_DoesNotThrow ()
	{
		var data = TestBuilders.Musepack.CreateSv7 ();
		var result = MusepackFile.Read (data);
		Assert.IsTrue (result.IsSuccess);

		result.File!.Dispose ();
		result.File.Dispose (); // Should not throw
	}

	[TestMethod]
	public void MusepackFile_Dispose_ClearsProperties ()
	{
		var data = TestBuilders.Musepack.CreateSv7 ();
		var result = MusepackFile.Read (data);
		Assert.IsTrue (result.IsSuccess);

		result.File!.Dispose ();

		Assert.IsFalse (result.File.Properties.IsValid);
		Assert.IsNull (result.File.ApeTag);
	}

	[TestMethod]
	public void MusepackFile_Parse_SV7_Version4_Succeeds ()
	{
		var data = TestBuilders.Musepack.CreateSv7 (streamVersion: 4);
		var result = MusepackFile.Read (data);
		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (4, result.File!.StreamVersion);
	}

	[TestMethod]
	public void MusepackFile_Parse_SV7_Version5_Succeeds ()
	{
		var data = TestBuilders.Musepack.CreateSv7 (streamVersion: 5);
		var result = MusepackFile.Read (data);
		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (5, result.File!.StreamVersion);
	}

	[TestMethod]
	public void MusepackFile_Parse_SV7_Version6_Succeeds ()
	{
		var data = TestBuilders.Musepack.CreateSv7 (streamVersion: 6);
		var result = MusepackFile.Read (data);
		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (6, result.File!.StreamVersion);
	}

	[TestMethod]
	public void Read_Sv7PnsVersionByte_ReadsApeTitle ()
	{
		var data = CreateMusepackFileWithTag ("MPC title");
		data[3] = 0x17;

		var result = MusepackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (7, result.File!.StreamVersion);
		Assert.AreEqual ("MPC title", result.File.ApeTag!.Title);
	}

	[TestMethod]
	public void Parse_SV8_PackedSampleRateByte_UsesTheHighThreeBits ()
	{
		var data = TestBuilders.Musepack.CreateSv8WithPackedBytes (0x1b, 0x10, sampleCount: 44100);

		var result = MusepackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (44100, result.File!.SampleRate);
		Assert.AreEqual (TimeSpan.FromSeconds (1), result.File.Properties.Duration);
	}

	[TestMethod]
	public void Read_Sv8_ApeItemCountHigherThanItems_KeepsTheTitle ()
	{
		var audio = TestBuilders.Musepack.CreateSv8 (totalSamples: 44100);
		var item = TestBuilders.Ape.CreateItem ("Title", "Mpc Title");
		var tag = new byte[32 + item.Length + 32];
		var footer = TestBuilders.Ape.CreateFooter (version: 2000, tagSize: (uint)(item.Length + 32), itemCount: 2, flags: 0x80000000);
		footer.CopyTo (tag.AsSpan (0, 32));
		item.CopyTo (tag.AsSpan (32));
		footer.CopyTo (tag.AsSpan (32 + item.Length));
		var data = audio.Concat (tag).ToArray ();

		var result = MusepackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual ("Mpc Title", result.File!.ApeTag!.Title);
	}

	[TestMethod]
	public void MusepackFile_Parse_SV7_Version3_Fails ()
	{
		var data = TestBuilders.Musepack.CreateSv7 (streamVersion: 3);
		var result = MusepackFile.Read (data);
		Assert.IsFalse (result.IsSuccess);
	}

	[TestMethod]
	public void MusepackFile_Parse_SV7_Version8_Fails ()
	{
		var data = TestBuilders.Musepack.CreateSv7 (streamVersion: 8);
		var result = MusepackFile.Read (data);
		Assert.IsFalse (result.IsSuccess);
	}

	[TestMethod]
	public void MusepackFile_SaveToFile_NoSourcePath_Fails ()
	{
		var data = TestBuilders.Musepack.CreateSv7 ();
		var result = MusepackFile.Read (data);
		Assert.IsTrue (result.IsSuccess);

		var mockFs = new MockFileSystem ();

		var saveResult = result.File!.SaveToFile (mockFs);
		Assert.IsFalse (saveResult.IsSuccess);
		Assert.IsTrue (saveResult.Error!.Contains ("source") || saveResult.Error.Contains ("path"));
	}

	[TestMethod]
	public async Task MusepackFile_SaveToFileAsync_NoSourcePath_Fails ()
	{
		var data = TestBuilders.Musepack.CreateSv7 ();
		var result = MusepackFile.Read (data);
		Assert.IsTrue (result.IsSuccess);

		var mockFs = new MockFileSystem ();

		var saveResult = await result.File!.SaveToFileAsync (mockFs);
		Assert.IsFalse (saveResult.IsSuccess);
	}

	[TestMethod]
	public async Task MusepackFile_SaveToFileAsync_WithPath_Works ()
	{
		var data = TestBuilders.Musepack.CreateSv7 ();
		var mockFs = new MockFileSystem ();
		mockFs.AddFile ("/test.mpc", data);

		var readResult = await MusepackFile.ReadFromFileAsync ("/test.mpc", mockFs);
		Assert.IsTrue (readResult.IsSuccess);

		readResult.File!.EnsureApeTag ().Title = "Test";

		var saveResult = await readResult.File.SaveToFileAsync ("/output.mpc", mockFs);
		Assert.IsTrue (saveResult.IsSuccess);
	}

	[TestMethod]
	public void MusepackFile_SV7_SampleRateIndex_37800 ()
	{
		var data = TestBuilders.Musepack.CreateSv7 (sampleRateIndex: 2);
		var result = MusepackFile.Read (data);
		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (37800, result.File!.SampleRate);
	}

	[TestMethod]
	public void MusepackFile_SV7_SampleRateIndex_32000 ()
	{
		var data = TestBuilders.Musepack.CreateSv7 (sampleRateIndex: 3);
		var result = MusepackFile.Read (data);
		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (32000, result.File!.SampleRate);
	}

	[TestMethod]
	public void MusepackFile_ReadFromFile_FileNotFound_Fails ()
	{
		var mockFs = new MockFileSystem ();
		var result = MusepackFile.ReadFromFile ("/nonexistent.mpc", mockFs);
		Assert.IsFalse (result.IsSuccess);
	}

	[TestMethod]
	public void MusepackFileReadResult_Equals_SameError_ReturnsTrue ()
	{
		var result1 = MusepackFile.Read (new byte[3]);
		var result2 = MusepackFile.Read (new byte[3]);

		Assert.IsTrue (result1.Equals (result2));
		Assert.IsTrue (result1 == result2);
	}

	[TestMethod]
	public void MusepackFileReadResult_Equals_Object_ReturnsCorrectly ()
	{
		var result1 = MusepackFile.Read (new byte[3]);
		var result2 = MusepackFile.Read (new byte[3]);
		object boxed = result2;

		Assert.IsTrue (result1.Equals (boxed));
		Assert.IsFalse (result1.Equals ("not a result"));
		Assert.IsFalse (result1.Equals (null));
	}

	[TestMethod]
	public void MusepackFileReadResult_GetHashCode_SameError_SameHash ()
	{
		var result1 = MusepackFile.Read (new byte[3]);
		var result2 = MusepackFile.Read (new byte[3]);

		Assert.AreEqual (result1.GetHashCode (), result2.GetHashCode ());
	}

	[TestMethod]
	public void MusepackFileReadResult_NotEquals_DifferentError_ReturnsTrue ()
	{
		var result1 = MusepackFile.Read (new byte[3]);
		var result2 = MusepackFile.Read (new byte[10]);

		Assert.IsFalse (result1.Equals (result2));
		Assert.IsTrue (result1 != result2);
	}

	[TestMethod]
	public void ReadStream_Sv8CorruptHugePacketSizeAfterStreamHeader_AgreesWithSpanRead ()
	{
		// Valid SV8 header (MPCK + SH directly, without CreateSv8's 64 trailing zero bytes) followed immediately by
		// an RG header packet whose 9-byte varint size is long.MaxValue (triggers signed long overflow in
		// stream.Position + payloadLen if not checked as payloadLen > tagAt - stream.Position).
		var sh = TestBuilders.Musepack.CreateSv8StreamHeaderPacket (sampleRate: 44100, channels: 2, totalSamples: 441);
		byte[] hugeRg = [(byte)'R', (byte)'G', 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x7F];
		byte[] audio = new byte[20];
		byte[] data = [.. "MPCK"u8, .. sh, .. hugeRg, .. audio];

		var fromSpan = MusepackFile.Read (data);
		Assert.IsTrue (fromSpan.IsSuccess, fromSpan.Error);

		using var stream = new MemoryStream (data, writable: false);
		var fromStream = MusepackFile.Read (stream, sourcePath: null, fileSystem: null);
		Assert.IsTrue (fromStream.IsSuccess, fromStream.Error);
		Assert.AreEqual (fromSpan.File!.Properties.Duration, fromStream.File!.Properties.Duration);
		Assert.AreEqual (fromSpan.File.Properties.Bitrate, fromStream.File.Properties.Bitrate);
	}

	[TestMethod]
	public void ReadStream_Sv8CorruptUnterminatedVarintAfterStreamHeader_AgreesWithSpanRead ()
	{
		var sh = TestBuilders.Musepack.CreateSv8StreamHeaderPacket (sampleRate: 44100, channels: 2, totalSamples: 441);
		byte[] badVarint = [(byte)'R', (byte)'G', 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80];
		byte[] audio = new byte[20];
		byte[] data = [.. "MPCK"u8, .. sh, .. badVarint, .. audio];

		var fromSpan = MusepackFile.Read (data);
		Assert.IsTrue (fromSpan.IsSuccess, fromSpan.Error);

		using var stream = new MemoryStream (data, writable: false);
		var fromStream = MusepackFile.Read (stream, sourcePath: null, fileSystem: null);
		Assert.IsTrue (fromStream.IsSuccess, fromStream.Error);
		Assert.AreEqual (fromSpan.File!.Properties.Duration, fromStream.File!.Properties.Duration);
		Assert.AreEqual (fromSpan.File.Properties.Bitrate, fromStream.File.Properties.Bitrate);
	}

	/// <summary>
	/// Creates Musepack file with APEv2 tag.
	/// </summary>
	private static byte[] CreateMusepackFileWithTag (
		string? title = null,
		string? artist = null) =>
		[.. TestBuilders.Musepack.CreateSv7 (), .. TestBuilders.Ape.CreateTitleArtistTag (title, artist)];
}
