// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using TagLibSharp2.Ape;
using TagLibSharp2.Core;
using TagLibSharp2.Tests.Ape;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.WavPack;

namespace TagLibSharp2.Tests.WavPack;

[TestClass]
[TestCategory ("Unit")]
[TestCategory ("WavPack")]
public class WavPackFileTests
{
	// WavPack sample rate table
	private static readonly int[] SampleRateTable = [
		6000, 8000, 9600, 11025, 12000, 16000, 22050, 24000,
		32000, 44100, 48000, 64000, 88200, 96000, 192000
	];

	#region Magic and File Recognition

	[TestMethod]
	public void Parse_ValidMagic_ReturnsSuccess ()
	{
		var data = CreateMinimalWavPackFile ();
		var result = WavPackFile.Read (data);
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

		var result = WavPackFile.Read (data);
		Assert.IsFalse (result.IsSuccess);
		Assert.IsTrue (result.Error!.Contains ("magic") || result.Error.Contains ("wvpk"));
	}

	[TestMethod]
	public void Parse_TooShort_ReturnsError ()
	{
		var data = new byte[3]; // Too short for magic
		var result = WavPackFile.Read (data);
		Assert.IsFalse (result.IsSuccess);
	}

	#endregion

	#region Header Parsing

	[TestMethod]
	public void Parse_ExtractsVersion ()
	{
		var data = CreateMinimalWavPackFile (version: 0x410);
		var result = WavPackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (0x410, result.File!.Version);
	}

	[TestMethod]
	public void Parse_ExtractsBlockSize ()
	{
		var data = CreateMinimalWavPackFile (blockSize: 1000);
		var result = WavPackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (1000u, result.File!.BlockSize);
	}

	#endregion

	#region Audio Properties from Flags

	[TestMethod]
	public void Parse_ExtractsSampleRate_44100 ()
	{
		// 44100 = index 9 in sample rate table
		var data = CreateMinimalWavPackFile (sampleRateIndex: 9);
		var result = WavPackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (44100, result.File!.SampleRate);
	}

	[TestMethod]
	public void Parse_ExtractsSampleRate_48000 ()
	{
		// 48000 = index 10 in sample rate table
		var data = CreateMinimalWavPackFile (sampleRateIndex: 10);
		var result = WavPackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (48000, result.File!.SampleRate);
	}

	[TestMethod]
	public void Parse_ExtractsSampleRate_96000 ()
	{
		// 96000 = index 13 in sample rate table
		var data = CreateMinimalWavPackFile (sampleRateIndex: 13);
		var result = WavPackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (96000, result.File!.SampleRate);
	}

	[TestMethod]
	public void Parse_ExtractsBitsPerSample_16bit ()
	{
		// bytesPerSample - 1 in flags bits 0-1
		// 16-bit = 2 bytes = flags bits 0-1 = 1
		var data = CreateMinimalWavPackFile (bytesPerSample: 2);
		var result = WavPackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (16, result.File!.BitsPerSample);
	}

	[TestMethod]
	public void Parse_ExtractsBitsPerSample_24bit ()
	{
		// 24-bit = 3 bytes = flags bits 0-1 = 2
		var data = CreateMinimalWavPackFile (bytesPerSample: 3);
		var result = WavPackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (24, result.File!.BitsPerSample);
	}

	[TestMethod]
	public void Parse_ExtractsChannels_Stereo ()
	{
		// Mono flag = bit 2. If not set, stereo
		var data = CreateMinimalWavPackFile (isMono: false);
		var result = WavPackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (2, result.File!.Channels);
	}

	[TestMethod]
	public void Parse_ExtractsChannels_Mono ()
	{
		// Mono flag = bit 2
		var data = CreateMinimalWavPackFile (isMono: true);
		var result = WavPackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (1, result.File!.Channels);
	}

	[TestMethod]
	public void Parse_ExtractsTotalSamples ()
	{
		var data = CreateMinimalWavPackFile (totalSamples: 441000);
		var result = WavPackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (441000u, result.File!.TotalSamples);
	}

	#endregion

	#region AudioProperties

	[TestMethod]
	public void Parse_CalculatesDuration ()
	{
		// 441000 samples at 44100 Hz = 10 seconds
		var data = CreateMinimalWavPackFile (sampleRateIndex: 9, totalSamples: 441000);
		var result = WavPackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.IsNotNull (result.File!.Properties);
		Assert.IsTrue (result.File.Properties!.Duration.TotalSeconds > 9.9 && result.File.Properties.Duration.TotalSeconds < 10.1);
	}

	[TestMethod]
	public void Read_DsdFlag_ReportsByteRateTimesEightPerChannel ()
	{
		// dsd.wv: 3528 samples, rate index 12 (88200), stereo, DSD flag set.
		// libwavpack reports 352800 Hz and 0.010 s.
		var data = CreateMinimalWavPackFile (
			sampleRateIndex: 12,
			bytesPerSample: 1,
			isMono: false,
			totalSamples: 3528,
			dsd: true);

		var result = WavPackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (352800, result.File!.SampleRate);
		Assert.AreEqual (TimeSpan.FromSeconds (3528 / 352800.0), result.File.Properties.Duration);
	}

	[TestMethod]
	public void Properties_MatchesFileProperties ()
	{
		var data = CreateMinimalWavPackFile (sampleRateIndex: 10, bytesPerSample: 3, isMono: false);
		var result = WavPackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		var file = result.File!;
		var props = file.Properties!;

		Assert.AreEqual (file.SampleRate, props.SampleRate);
		Assert.AreEqual (file.Channels, props.Channels);
		Assert.AreEqual (file.BitsPerSample, props.BitsPerSample);
	}

	#endregion

	#region APE Tag Support

	[TestMethod]
	public void Parse_NoTag_ApeTagIsNull ()
	{
		var data = CreateMinimalWavPackFile ();
		var result = WavPackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.IsNull (result.File!.ApeTag);
	}

	[TestMethod]
	public void Parse_WithApeTag_ReadsTitle ()
	{
		var data = CreateMinimalWavPackFileWithTag (title: "Test Song");
		var result = WavPackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.IsNotNull (result.File!.ApeTag);
		Assert.AreEqual ("Test Song", result.File.ApeTag!.Title);
	}

	[TestMethod]
	public void Parse_WithApeTag_ReadsArtist ()
	{
		var data = CreateMinimalWavPackFileWithTag (artist: "Test Artist");
		var result = WavPackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.IsNotNull (result.File!.ApeTag);
		Assert.AreEqual ("Test Artist", result.File.ApeTag!.Artist);
	}

	[TestMethod]
	public void EnsureApeTag_CreatesTag ()
	{
		var data = CreateMinimalWavPackFile ();
		var result = WavPackFile.Read (data);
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
		var data = CreateMinimalWavPackFileWithTag (title: "Test");
		var result = WavPackFile.Read (data);
		Assert.IsTrue (result.IsSuccess, result.Error);

		var file = result.File!;
		Assert.IsNotNull (file.ApeTag);

		file.RemoveApeTag ();
		Assert.IsNull (file.ApeTag);
	}

	#endregion

	#region File I/O

	[TestMethod]
	public void ReadFromFile_ValidFile_ReturnsSuccess ()
	{
		var data = CreateMinimalWavPackFile ();
		var mockFs = new MockFileSystem ();
		mockFs.AddFile ("/test.wv", data);

		var result = WavPackFile.ReadFromFile ("/test.wv", mockFs);
		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.IsNotNull (result.File);
	}

	[TestMethod]
	public async Task ReadFromFileAsync_ValidFile_ReturnsSuccess ()
	{
		var data = CreateMinimalWavPackFile ();
		var mockFs = new MockFileSystem ();
		mockFs.AddFile ("/test.wv", data);

		var result = await WavPackFile.ReadFromFileAsync ("/test.wv", mockFs);
		Assert.IsTrue (result.IsSuccess, result.Error);
	}

	[TestMethod]
	public void SaveToFile_PreservesAudioData ()
	{
		var data = CreateMinimalWavPackFile ();
		var mockFs = new MockFileSystem ();
		mockFs.AddFile ("/test.wv", data);

		var readResult = WavPackFile.ReadFromFile ("/test.wv", mockFs);
		Assert.IsTrue (readResult.IsSuccess);

		var file = readResult.File!;
		file.EnsureApeTag ().Title = "New Title";

		var saveResult = file.SaveToFile ("/output.wv", mockFs);
		Assert.IsTrue (saveResult.IsSuccess, saveResult.Error);

		// Re-read and verify
		var verifyResult = WavPackFile.ReadFromFile ("/output.wv", mockFs);
		Assert.IsTrue (verifyResult.IsSuccess);
		Assert.AreEqual ("New Title", verifyResult.File!.ApeTag!.Title);
	}

	[TestMethod]
	public void SaveToFile_WithoutPath_UsesSourcePath ()
	{
		var data = CreateMinimalWavPackFile ();
		var mockFs = new MockFileSystem ();
		mockFs.AddFile ("/music/song.wv", data);

		var readResult = WavPackFile.ReadFromFile ("/music/song.wv", mockFs);
		Assert.IsTrue (readResult.IsSuccess);

		var file = readResult.File!;
		file.EnsureApeTag ().Title = "Updated";

		var saveResult = file.SaveToFile (mockFs);
		Assert.IsTrue (saveResult.IsSuccess, saveResult.Error);

		// Verify saved to original path
		var verifyResult = WavPackFile.ReadFromFile ("/music/song.wv", mockFs);
		Assert.AreEqual ("Updated", verifyResult.File!.ApeTag!.Title);
	}

	#endregion

	#region Render

	[TestMethod]
	public void Render_WithNewTag_AppendsTagToAudioData ()
	{
		var data = CreateMinimalWavPackFile ();
		var result = WavPackFile.Read (data);
		Assert.IsTrue (result.IsSuccess);

		var file = result.File!;
		file.EnsureApeTag ().Title = "Test";

		var rendered = file.Render (data);

		// Rendered data should be larger than original (tag added)
		Assert.IsTrue (rendered.Length > data.Length);

		// Should still be valid WavPack file
		var reparsed = WavPackFile.Read (rendered);
		Assert.IsTrue (reparsed.IsSuccess);
		Assert.AreEqual ("Test", reparsed.File!.ApeTag!.Title);
	}

	[TestMethod]
	public void Render_RemoveTag_StripsTagFromFile ()
	{
		var data = CreateMinimalWavPackFileWithTag (title: "Original");
		var result = WavPackFile.Read (data);
		Assert.IsTrue (result.IsSuccess);

		var file = result.File!;
		file.RemoveApeTag ();

		var rendered = file.Render (data);

		// Re-parse should have no tag
		var reparsed = WavPackFile.Read (rendered);
		Assert.IsTrue (reparsed.IsSuccess);
		Assert.IsNull (reparsed.File!.ApeTag);
	}

	[TestMethod]
	public void Render_Id3v1AfterApe_RewritesOneTagAndRemoveLeavesAudio ()
	{
		ApeTagTestData.AssertId3v1SaveRoundTrip (
			CreateMinimalWavPackFile (),
			ApeTagTestData.OpenWavPack);
	}

	[TestMethod]
	public void Render_OnlyId3v1_WritesApeBeforeId3v1 ()
	{
		var audio = CreateMinimalWavPackFile ();
		var id3 = new byte[128];
		"TAG"u8.CopyTo (id3);
		"KeepMe"u8.CopyTo (id3.AsSpan (3));
		var data = new byte[audio.Length + id3.Length];
		audio.CopyTo (data, 0);
		id3.CopyTo (data, audio.Length);

		var result = WavPackFile.Read (data);
		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.IsNull (result.File!.ApeTag);

		result.File.EnsureApeTag ().Title = "New Title";
		var rendered = result.File.Render (data);

		Assert.IsTrue (rendered.AsSpan (rendered.Length - 128, 3).SequenceEqual ("TAG"u8));
		Assert.IsTrue (rendered.AsSpan (rendered.Length - 125, 6).SequenceEqual ("KeepMe"u8));
		Assert.AreEqual (1, ApeTagTestData.CountSequence (rendered, "APETAGEX"u8));
		Assert.IsTrue (rendered.AsSpan (0, rendered.Length - 128).IndexOf ("APETAGEX"u8) >= 0);
		CollectionAssert.AreEqual (audio, rendered[..audio.Length]);

		var reparsed = WavPackFile.Read (rendered);
		Assert.IsTrue (reparsed.IsSuccess, reparsed.Error);
		Assert.AreEqual ("New Title", reparsed.File!.ApeTag!.Title);
	}

	[TestMethod]
	public void Read_ItemValueSizeAboveRemaining_DoesNotThrow ()
	{
		var audio = CreateMinimalWavPackFile ();
		using var ms = new MemoryStream ();
		ms.Write (audio);
		WriteUInt32LE (ms, 0x80000000);
		WriteUInt32LE (ms, 0);
		ms.Write ("Title"u8);
		ms.WriteByte (0);
		var itemLength = (int)ms.Length - audio.Length;
		ms.Write ("APETAGEX"u8);
		WriteUInt32LE (ms, 2000);
		WriteUInt32LE (ms, (uint)(itemLength + ApeTagFooter.Size));
		WriteUInt32LE (ms, 1);
		WriteUInt32LE (ms, 0);
		ms.Write (new byte[8]);

		var result = WavPackFile.Read (ms.ToArray ());

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.IsNull (result.File!.ApeTag);
	}

	#endregion

	#region Async File I/O

	[TestMethod]
	public async Task SaveToFileAsync_PreservesAudioData ()
	{
		var data = CreateMinimalWavPackFile ();
		var mockFs = new MockFileSystem ();
		mockFs.AddFile ("/test.wv", data);

		var readResult = await WavPackFile.ReadFromFileAsync ("/test.wv", mockFs);
		Assert.IsTrue (readResult.IsSuccess);

		var file = readResult.File!;
		file.EnsureApeTag ().Title = "Async Title";

		var saveResult = await file.SaveToFileAsync ("/output.wv", mockFs);
		Assert.IsTrue (saveResult.IsSuccess, saveResult.Error);

		// Re-read and verify
		var verifyResult = await WavPackFile.ReadFromFileAsync ("/output.wv", mockFs);
		Assert.IsTrue (verifyResult.IsSuccess);
		Assert.AreEqual ("Async Title", verifyResult.File!.ApeTag!.Title);
	}

	[TestMethod]
	public async Task SaveToFileAsync_WithoutPath_UsesSourcePath ()
	{
		var data = CreateMinimalWavPackFile ();
		var mockFs = new MockFileSystem ();
		mockFs.AddFile ("/music/song.wv", data);

		var readResult = await WavPackFile.ReadFromFileAsync ("/music/song.wv", mockFs);
		Assert.IsTrue (readResult.IsSuccess);

		var file = readResult.File!;
		file.EnsureApeTag ().Title = "Updated Async";

		var saveResult = await file.SaveToFileAsync (mockFs);
		Assert.IsTrue (saveResult.IsSuccess, saveResult.Error);

		// Verify saved to original path
		var verifyResult = await WavPackFile.ReadFromFileAsync ("/music/song.wv", mockFs);
		Assert.AreEqual ("Updated Async", verifyResult.File!.ApeTag!.Title);
	}

	#endregion

	#region Dispose Tests

	[TestMethod]
	public void Dispose_WithTag_ClearsTag ()
	{
		var data = CreateMinimalWavPackFileWithTag (title: "Test");
		var result = WavPackFile.Read (data);
		Assert.IsTrue (result.IsSuccess);
		Assert.IsNotNull (result.File!.ApeTag);

		result.File.Dispose ();

		Assert.IsNull (result.File.ApeTag);
	}

	[TestMethod]
	public void Dispose_WithoutTag_DoesNotThrow ()
	{
		var data = CreateMinimalWavPackFile ();
		var result = WavPackFile.Read (data);
		Assert.IsTrue (result.IsSuccess);
		Assert.IsNull (result.File!.ApeTag);

		result.File.Dispose (); // Should not throw
	}

	[TestMethod]
	public void Dispose_CalledTwice_DoesNotThrow ()
	{
		var data = CreateMinimalWavPackFile ();
		var result = WavPackFile.Read (data);
		Assert.IsTrue (result.IsSuccess);

		result.File!.Dispose ();
		result.File.Dispose (); // Should not throw
	}

	#endregion

	#region Result Type Tests

	[TestMethod]
	public void WavPackFileReadResult_Equals_SameFile_ReturnsTrue ()
	{
		var data = CreateMinimalWavPackFile ();
		var result1 = WavPackFile.Read (data);
		var result2 = WavPackFile.Read (data);

		// Two different parse results with same structure
		Assert.IsFalse (result1.Equals (result2)); // Different file instances
	}

	[TestMethod]
	public void WavPackFileReadResult_Equals_SameError_ReturnsTrue ()
	{
		var result1 = WavPackFile.Read (new byte[3]);
		var result2 = WavPackFile.Read (new byte[3]);

		Assert.IsTrue (result1.Equals (result2));
		Assert.IsTrue (result1 == result2);
	}

	[TestMethod]
	public void WavPackFileReadResult_Equals_Object_ReturnsCorrectly ()
	{
		var result1 = WavPackFile.Read (new byte[3]);
		var result2 = WavPackFile.Read (new byte[3]);
		object boxed = result2;

		Assert.IsTrue (result1.Equals (boxed));
		Assert.IsFalse (result1.Equals ("not a result"));
		Assert.IsFalse (result1.Equals (null));
	}

	[TestMethod]
	public void WavPackFileReadResult_GetHashCode_SameError_SameHash ()
	{
		var result1 = WavPackFile.Read (new byte[3]);
		var result2 = WavPackFile.Read (new byte[3]);

		Assert.AreEqual (result1.GetHashCode (), result2.GetHashCode ());
	}

	[TestMethod]
	public void WavPackFileReadResult_NotEquals_DifferentError_ReturnsTrue ()
	{
		var result1 = WavPackFile.Read (new byte[3]);
		var result2 = WavPackFile.Read (new byte[10]);

		Assert.IsFalse (result1.Equals (result2));
		Assert.IsTrue (result1 != result2);
	}

	#endregion

	#region Edge Cases

	[TestMethod]
	public void Parse_AllSampleRates ()
	{
		// Test all 15 standard sample rates
		for (int i = 0; i < SampleRateTable.Length; i++) {
			var data = CreateMinimalWavPackFile (sampleRateIndex: i);
			var result = WavPackFile.Read (data);

			Assert.IsTrue (result.IsSuccess, $"Failed for sample rate index {i}");
			Assert.AreEqual (SampleRateTable[i], result.File!.SampleRate, $"Wrong sample rate for index {i}");
		}
	}

	[TestMethod]
	public void Parse_8bit ()
	{
		// 8-bit = 1 byte = flags bits 0-1 = 0
		var data = CreateMinimalWavPackFile (bytesPerSample: 1);
		var result = WavPackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (8, result.File!.BitsPerSample);
	}

	[TestMethod]
	public void Parse_32bit ()
	{
		// 32-bit = 4 bytes = flags bits 0-1 = 3
		var data = CreateMinimalWavPackFile (bytesPerSample: 4);
		var result = WavPackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (32, result.File!.BitsPerSample);
	}

	[TestMethod]
	public void Parse_CustomSampleRate_ParsesFromMetadata ()
	{
		// Sample rate index 15 = custom, needs metadata sub-block 0x07
		var data = CreateMinimalWavPackFileWithCustomSampleRate (88200);
		var result = WavPackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (88200, result.File!.SampleRate);
	}

	[TestMethod]
	public void Parse_CustomSampleRate_FallbackToDefault ()
	{
		// Sample rate index 15 without metadata sub-block should fallback to 44100
		var data = CreateMinimalWavPackFile (sampleRateIndex: 15);
		var result = WavPackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (44100, result.File!.SampleRate); // Default fallback
	}

	[TestMethod]
	public void Parse_MultiChannel_ParsesChannelCount ()
	{
		var data = CreateMinimalWavPackFileWithChannelInfo (6);
		var result = WavPackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (6, result.File!.Channels);
	}

	[TestMethod]
	public void EnsureApeTag_CreatesNewTag ()
	{
		var data = CreateMinimalWavPackFile ();
		var result = WavPackFile.Read (data);
		Assert.IsTrue (result.IsSuccess);
		Assert.IsNull (result.File!.ApeTag);

		var tag = result.File.EnsureApeTag ();

		Assert.IsNotNull (tag);
		Assert.AreSame (tag, result.File.ApeTag);
	}

	[TestMethod]
	public void EnsureApeTag_ReturnsExistingTag ()
	{
		var data = CreateMinimalWavPackFileWithTag (title: "Test");
		var result = WavPackFile.Read (data);
		Assert.IsTrue (result.IsSuccess);
		Assert.IsNotNull (result.File!.ApeTag);

		var existingTag = result.File.ApeTag;
		var tag = result.File.EnsureApeTag ();

		Assert.AreSame (existingTag, tag);
	}

	[TestMethod]
	public void RemoveApeTag_ClearsTag ()
	{
		var data = CreateMinimalWavPackFileWithTag (title: "Test");
		var result = WavPackFile.Read (data);
		Assert.IsTrue (result.IsSuccess);
		Assert.IsNotNull (result.File!.ApeTag);

		result.File.RemoveApeTag ();

		Assert.IsNull (result.File.ApeTag);
	}

	[TestMethod]
	public void Render_PreservesAudioData ()
	{
		var data = CreateMinimalWavPackFile ();
		var result = WavPackFile.Read (data);
		Assert.IsTrue (result.IsSuccess);

		var rendered = result.File!.Render (data);

		Assert.IsNotNull (rendered);
		Assert.IsTrue (rendered.Length >= 32); // At least header
	}

	[TestMethod]
	public void Render_AddsApeTag ()
	{
		var data = CreateMinimalWavPackFile ();
		var result = WavPackFile.Read (data);
		Assert.IsTrue (result.IsSuccess);

		result.File!.EnsureApeTag ().Title = "Test Title";
		var rendered = result.File.Render (data);

		Assert.IsNotNull (rendered);
		Assert.IsTrue (rendered.Length > data.Length);
	}

	[TestMethod]
	public void SaveToFile_WithoutSourcePath_ReturnsError ()
	{
		var data = CreateMinimalWavPackFile ();
		var result = WavPackFile.Read (data);
		Assert.IsTrue (result.IsSuccess);

		var saveResult = result.File!.SaveToFile ();

		Assert.IsFalse (saveResult.IsSuccess);
		Assert.IsTrue (saveResult.Error!.Contains ("source path"));
	}

	[TestMethod]
	public async Task SaveToFileAsync_WithoutSourcePath_ReturnsError ()
	{
		var data = CreateMinimalWavPackFile ();
		var result = WavPackFile.Read (data);
		Assert.IsTrue (result.IsSuccess);

		var saveResult = await result.File!.SaveToFileAsync ();

		Assert.IsFalse (saveResult.IsSuccess);
		Assert.IsTrue (saveResult.Error!.Contains ("source path"));
	}

	[TestMethod]
	public void SaveToFile_WithPath_WritesFile ()
	{
		var data = CreateMinimalWavPackFile ();
		var mockFs = new MockFileSystem ();
		var result = WavPackFile.Read (data);
		Assert.IsTrue (result.IsSuccess);

		result.File!.EnsureApeTag ().Title = "Modified";
		var saveResult = result.File.SaveToFile ("/output.wv", mockFs);

		Assert.IsTrue (saveResult.IsSuccess, saveResult.Error);
		Assert.IsTrue (mockFs.FileExists ("/output.wv"));
	}

	[TestMethod]
	public async Task SaveToFileAsync_WithPath_WritesFile ()
	{
		var data = CreateMinimalWavPackFile ();
		var mockFs = new MockFileSystem ();
		var result = WavPackFile.Read (data);
		Assert.IsTrue (result.IsSuccess);

		result.File!.EnsureApeTag ().Title = "Modified";
		var saveResult = await result.File.SaveToFileAsync ("/output.wv", mockFs);

		Assert.IsTrue (saveResult.IsSuccess, saveResult.Error);
		Assert.IsTrue (mockFs.FileExists ("/output.wv"));
	}

	[TestMethod]
	public void CalculateProperties_ZeroSampleRate_NoProperties ()
	{
		// Create file with sample rate index 15 (custom) but no metadata - defaults to 44100
		var data = CreateMinimalWavPackFile (sampleRateIndex: 15, totalSamples: 0);
		var result = WavPackFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.IsFalse (result.File!.Properties.IsValid); // No valid properties when totalSamples is 0
	}

	#endregion

	#region Legacy RIFF wrapper

	[TestMethod]
	public async Task Read_LegacyRiffVersion3_DurationUsesSamplesAtOffset16 ()
	{
		// The data-chunk size would be 25 samples. Version 3 ignores it.
		var data = CreateLegacyRiffWavPack (version: 3, samplesAtOffset16: 1255050, payloadBytes: 4, declaredDataSize: 100);

		AssertLegacyDuration (MediaFile.ReadFromData (data, "song.wav"));
		AssertLegacyDuration (MediaFile.Read (new MemoryStream (data), "song.wav"));
		AssertLegacyDuration (await MediaFile.ReadAsync (new MemoryStream (data), "song.wav"));
		Assert.AreEqual (MediaFormat.WavPack, MediaFile.DetectFormat (data, "song.wav"));
		Assert.IsTrue (WavPackFile.IsValidFormat (data));
	}

	[TestMethod]
	[DataRow ((ushort)1, "vers-10.wv")]
	[DataRow ((ushort)2, "vers-20.wv")]
	public async Task Read_LegacyRiffVersion1And2_DurationUsesDataChunkSize (ushort version, string name)
	{
		// 1,255,050 stereo 16-bit frames. Offset 16 is 0xA5 audio, not a sample count.
		const uint declared = 1_255_050u * 2u * 2u;
		var data = CreateLegacyRiffWavPack (version, samplesAtOffset16: 0, payloadBytes: 16, declaredDataSize: declared);

		await AssertDataChunkDuration (data, name, version);
	}

	[TestMethod]
	[DataRow ((ushort)1, (uint)0)]
	[DataRow ((ushort)1, (uint)10)]
	[DataRow ((ushort)2, (uint)12)]
	[DataRow ((ushort)3, (uint)0)]
	[DataRow ((ushort)3, (uint)20)]
	[DataRow ((ushort)3, (uint)31)]
	public async Task Read_ShortDeclaredDataChunk_OpensWhenWvpkIsPresent (ushort version, uint declared)
	{
		var exactMinimum = declared is 10u or 12u or 20u;
		var samples = version == 3 ? 44100u : 0u;
		var data = CreateLegacyRiffWavPack (
			version,
			samples,
			payloadBytes: exactMinimum ? 0 : 32,
			declaredDataSize: exactMinimum ? null : declared);

		Assert.IsTrue (WavPackFile.IsValidFormat (data));
		AssertOpened (WavPackFile.Read (data), version, samples, declared);
		AssertOpened (MediaFile.Read (new MemoryStream (data), "pipe.wv"), version, samples, declared);
		AssertOpened (await MediaFile.ReadAsync (new MemoryStream (data), "pipe.wv"), version, samples, declared);

		var fs = new MockFileSystem ();
		fs.AddFile ("/pipe.wv", data);
		AssertOpened (MediaFile.Read ("/pipe.wv", fs), version, samples, declared);
		AssertOpened (await MediaFile.ReadAsync ("/pipe.wv", fs), version, samples, declared);
	}

	[TestMethod]
	[DataRow ((ushort)1)]
	[DataRow ((ushort)2)]
	public void Read_LegacyMono_SamplesAreDataSizeOverOneChannelOverTwo (ushort version)
	{
		// One channel, 16-bit: samples = data ckSize / 1 / 2, not the stereo divisor.
		const uint declared = 2000;
		var data = CreateLegacyRiffWavPack (
			version,
			samplesAtOffset16: 0,
			payloadBytes: 16,
			declaredDataSize: declared,
			channels: 1);

		var result = WavPackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (1, result.File!.Channels);
		Assert.AreEqual (declared / 1u / 2u, result.File.TotalSamples);
		Assert.AreNotEqual (declared / 2u / 2u, result.File.TotalSamples);
	}

	[TestMethod]
	[DataRow ((ushort)1, 0x80000000u)]
	[DataRow ((ushort)1, 0xFFFFFFFFu)]
	[DataRow ((ushort)2, 0x80000000u)]
	[DataRow ((ushort)2, 0xFFFFFFFFu)]
	public void Read_LegacyDataSizeWithHighBit_DurationIsUnavailable (ushort version, uint declared)
	{
		var data = CreateLegacyRiffWavPack (
			version,
			samplesAtOffset16: 0,
			payloadBytes: 16,
			declaredDataSize: declared);
		var name = "sentinel.wv";

		AssertDurationUnavailable (MediaFile.ReadFromData (data, name));
		AssertDurationUnavailable (MediaFile.Read (new MemoryStream (data), name));
	}

	[TestMethod]
	[DataRow (1_048_576, 0)]
	[DataRow (1_048_531, 0)]
	[DataRow (600 * 1024, 600 * 1024)]
	public async Task Read_ChunksWithinOneMegabyte_OpenAsWavPackWhenDataStartsLater (int firstChunk, int secondChunk)
	{
		// Each chunk is at most 1 MB. fmt plus that chunk puts "data" past 1 MB.
		// A cap on the running offset opens this as Wav. A cap on each chunk does not.
		var data = CreateLegacyRiffWavPack (
			version: 3,
			samplesAtOffset16: 1255050,
			payloadBytes: 32,
			chunkBeforeData: firstChunk,
			secondChunkBeforeData: secondChunk);
		var name = "wide.wv";

		AssertLegacyDuration (MediaFile.ReadFromData (data, name));
		AssertLegacyDuration (MediaFile.Read (new MemoryStream (data), name));
		AssertLegacyDuration (await MediaFile.ReadAsync (new MemoryStream (data), name));
		AssertLegacyDuration (FromWavPackStream (data, name));
		AssertLegacyDuration (FromWavPackFile (data, name));

		var path = Path.Combine (Path.GetTempPath (), "tls-wv-" + Guid.NewGuid ().ToString ("N") + ".wv");
		try {
			File.WriteAllBytes (path, data);
			AssertLegacyDuration (MediaFile.Read (path));
			using var stream = File.OpenRead (path);
			AssertLegacyDuration (MediaFile.Read (stream, name));
		} finally {
			if (File.Exists (path))
				File.Delete (path);
		}
	}

	[TestMethod]
	public void Read_ChunkLargerThanOneMegabyte_IsNotLegacyWavPack ()
	{
		// The reference stops at a chunk bigger than 1 MB. Bytes, the stream
		// walker, and a direct WavPack read have to agree.
		var data = CreateLegacyRiffWavPack (
			version: 3,
			samplesAtOffset16: 1255050,
			payloadBytes: 32,
			chunkBeforeData: WavPackFile.MaxRiffChunkSkip + 1);
		var name = "huge.wv";

		Assert.IsFalse (WavPackFile.IsValidFormat (data));
		Assert.IsFalse (WavPackFile.Read (data).IsSuccess);
		Assert.IsFalse (WavPackFile.Read (new MemoryStream (data), name, null).IsSuccess);
		AssertStaysWav (MediaFile.ReadFromData (data, name));
		AssertStaysWav (MediaFile.Read (new MemoryStream (data), name));

		var fs = new MockFileSystem ();
		fs.AddFile ("/" + name, data);
		Assert.IsFalse (WavPackFile.ReadFromFile ("/" + name, fs).IsSuccess);
		AssertStaysWav (MediaFile.Read ("/" + name, fs));
	}

	[TestMethod]
	public async Task Read_ChunkBetweenFmtAndData_PathAndStreamsOpenAsWavPack ()
	{
		// bext before fmt, then a fact chunk before data. A fixed peek that assumes
		// data follows fmt never sees wvpk. 1255050 frames at 44100 Hz is 28.459 s.
		var data = CreateLegacyRiffWavPack (
			version: 3,
			samplesAtOffset16: 1255050,
			payloadBytes: 32,
			chunkBeforeFmt: 700,
			chunkBeforeData: 100 * 1024,
			chunkBeforeDataId: "fact");
		var path = Path.Combine (Path.GetTempPath (), "tls-wv-" + Guid.NewGuid ().ToString ("N") + ".wv");
		try {
			File.WriteAllBytes (path, data);

			AssertLegacyDuration (MediaFile.ReadFromData (data, "legacy.wv"));
			AssertLegacyDuration (MediaFile.Read (new MemoryStream (data), "legacy.wv"));
			AssertLegacyDuration (await MediaFile.ReadAsync (new MemoryStream (data), "legacy.wv"));
			AssertLegacyDuration (MediaFile.Read (path));
			AssertLegacyDuration (await MediaFile.ReadAsync (path));

			using (var stream = File.OpenRead (path))
				AssertLegacyDuration (MediaFile.Read (stream, "legacy.wv"));
			using (var stream = File.OpenRead (path))
				AssertLegacyDuration (await MediaFile.ReadAsync (stream, "legacy.wv"));
		} finally {
			if (File.Exists (path))
				File.Delete (path);
		}
	}

	[TestMethod]
	public void Read_WavWithFactChunk_StaysWav ()
	{
		var data = WavWithFactChunk ();
		var path = Path.Combine (Path.GetTempPath (), "tls-wav-" + Guid.NewGuid ().ToString ("N") + ".wav");
		try {
			File.WriteAllBytes (path, data);

			AssertStaysWav (MediaFile.ReadFromData (data, "clip.wav"));
			AssertStaysWav (MediaFile.Read (new MemoryStream (data), "clip.wav"));
			AssertStaysWav (MediaFile.Read (path));
			using var stream = File.OpenRead (path);
			AssertStaysWav (MediaFile.Read (stream, "clip.wav"));
		} finally {
			if (File.Exists (path))
				File.Delete (path);
		}
	}

	static void AssertDurationUnavailable (MediaFileResult result)
	{
		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (MediaFormat.WavPack, result.Format);
		var file = result.GetFileAs<WavPackFile> ()!;
		Assert.AreEqual (0u, file.TotalSamples);
		Assert.IsFalse (file.Properties.IsValid);
		Assert.AreEqual (TimeSpan.Zero, file.Properties.Duration);
	}

	static void AssertStaysWav (MediaFileResult result)
	{
		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (MediaFormat.Wav, result.Format);
	}

	static MediaFileResult FromWavPackStream (byte[] data, string name)
	{
		var opened = WavPackFile.Read (new MemoryStream (data), name, null);
		if (!opened.IsSuccess || opened.File is null)
			return MediaFileResult.Failure (opened.Error ?? "WavPack stream read failed");

		return MediaFileResult.Success (opened.File, opened.File.Tag, MediaFormat.WavPack);
	}

	static MediaFileResult FromWavPackFile (byte[] data, string name)
	{
		var fs = new MockFileSystem ();
		fs.AddFile ("/" + name, data);
		var opened = WavPackFile.ReadFromFile ("/" + name, fs);
		if (!opened.IsSuccess || opened.File is null)
			return MediaFileResult.Failure (opened.Error ?? "WavPack file read failed");

		return MediaFileResult.Success (opened.File, opened.File.Tag, MediaFormat.WavPack);
	}

	static byte[] WavWithFactChunk ()
	{
		using var ms = new MemoryStream ();
		ms.Write ("RIFF"u8);
		WriteUInt32LE (ms, 0);
		ms.Write ("WAVE"u8);
		ms.Write ("fmt "u8);
		WriteUInt32LE (ms, 16);
		WriteUInt16LE (ms, 1);
		WriteUInt16LE (ms, 1);
		WriteUInt32LE (ms, 44100);
		WriteUInt32LE (ms, 88200);
		WriteUInt16LE (ms, 2);
		WriteUInt16LE (ms, 16);
		ms.Write ("fact"u8);
		WriteUInt32LE (ms, 4);
		WriteUInt32LE (ms, 4);
		ms.Write ("data"u8);
		WriteUInt32LE (ms, 8);
		ms.Write (new byte[8]);
		var bytes = ms.ToArray ();
		WriteUInt32LE (bytes, 4, (uint)(bytes.Length - 8));
		return bytes;
	}

	[TestMethod]
	public void Read_ChunkBeforeData_Skips100KbAndKeepsDuration ()
	{
		var data = CreateLegacyRiffWavPack (
			version: 3,
			samplesAtOffset16: 1255050,
			payloadBytes: 1024 * 1024,
			chunkBeforeData: 100 * 1024);
		var counted = new CountingStream (new MemoryStream (data));

		var opened = WavPackFile.Read (counted, "wide.wv", null);

		Assert.IsTrue (opened.IsSuccess, opened.Error);
		Assert.AreEqual (3, opened.File!.Version);
		Assert.AreEqual (1255050u, opened.File.TotalSamples);
		Assert.AreEqual (1255050 / 44100.0, opened.File.Properties.Duration.TotalSeconds, 0.005);
		Assert.IsTrue (counted.BytesRead < data.Length - 500_000, $"read {counted.BytesRead} of {data.Length}");
		AssertLegacyDuration (MediaFile.ReadFromData (data, "wide.wv"));
	}

	[TestMethod]
	public void Read_PlainWav_StaysWavWhenExtensionIsWv ()
	{
		var data = TestBuilders.Wav.CreateMinimal ();

		Assert.IsFalse (WavPackFile.IsValidFormat (data));
		Assert.AreEqual (MediaFormat.Wav, MediaFile.DetectFormat (data, "song.wv"));
		var result = MediaFile.ReadFromData (data, "song.wv");
		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (MediaFormat.Wav, result.Format);
	}

	[TestMethod]
	public void Read_LegacyRiffStream_SkipsCompressedPayload ()
	{
		var data = CreateLegacyRiffWavPack (version: 3, samplesAtOffset16: 1255050, payloadBytes: 1024 * 1024);
		var counted = new CountingStream (new MemoryStream (data));

		var result = MediaFile.Read (counted, "vers-30.wv");

		AssertLegacyDuration (result);
		Assert.IsTrue (counted.BytesRead < data.Length - 500_000, $"read {counted.BytesRead} of {data.Length}");
	}

	[TestMethod]
	public void Parse_Version4_UsesSampleCountAtOffset12 ()
	{
		var data = CreateMinimalWavPackFile (sampleRateIndex: 9, totalSamples: 441000);
		WriteUInt32LE (data, 16, 1255050);

		var result = WavPackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (441000u, result.File!.TotalSamples);
		Assert.AreEqual (10.0, result.File.Properties.Duration.TotalSeconds, 0.005);
	}

	static async Task AssertDataChunkDuration (byte[] data, string name, int version)
	{
		AssertLegacySamples (MediaFile.ReadFromData (data, name), version);
		AssertLegacySamples (MediaFile.Read (new MemoryStream (data), name), version);
		AssertLegacySamples (await MediaFile.ReadAsync (new MemoryStream (data), name), version);

		var fs = new MockFileSystem ();
		fs.AddFile ("/" + name, data);
		AssertLegacySamples (MediaFile.Read ("/" + name, fs), version);
		AssertLegacySamples (await MediaFile.ReadAsync ("/" + name, fs), version);
	}

	static void AssertLegacySamples (MediaFileResult result, int version)
	{
		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (MediaFormat.WavPack, result.Format);
		var file = result.GetFileAs<WavPackFile> ()!;
		Assert.AreEqual (version, file.Version);
		Assert.AreEqual (1255050u, file.TotalSamples);
		Assert.AreNotEqual (0xA5A5A5A5u, file.TotalSamples);
		Assert.AreEqual (44100, file.SampleRate);
		Assert.AreEqual (2, file.Channels);
		Assert.AreEqual (16, file.BitsPerSample);
		Assert.AreEqual (1255050 / 44100.0, file.Properties.Duration.TotalSeconds, 0.005);
	}

	static void AssertOpened (WavPackFileReadResult result, int version, uint samplesAtOffset16, uint declared)
	{
		Assert.IsTrue (result.IsSuccess, result.Error);
		AssertOpenedFile (result.File, version, samplesAtOffset16, declared);
	}

	static void AssertOpened (MediaFileResult result, int version, uint samplesAtOffset16, uint declared)
	{
		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (MediaFormat.WavPack, result.Format);
		AssertOpenedFile (result.GetFileAs<WavPackFile> (), version, samplesAtOffset16, declared);
	}

	static void AssertOpenedFile (WavPackFile? file, int version, uint samplesAtOffset16, uint declared)
	{
		Assert.IsNotNull (file);
		Assert.AreEqual (version, file!.Version);
		if (version == 3) {
			Assert.AreEqual (samplesAtOffset16, file.TotalSamples);
			return;
		}

		// Declared size 0 is not a sample count, even when audio bytes follow the header.
		var expected = declared == 0 ? 0u : declared / 2u / 2u;
		Assert.AreEqual (expected, file.TotalSamples);
		Assert.AreNotEqual (0xA5A5A5A5u, file.TotalSamples);
	}

	static void AssertLegacyDuration (MediaFileResult result)
	{
		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (MediaFormat.WavPack, result.Format);
		var file = result.GetFileAs<WavPackFile> ()!;
		Assert.AreEqual (3, file.Version);
		Assert.AreEqual (1255050u, file.TotalSamples);
		Assert.AreEqual (44100, file.SampleRate);
		Assert.AreEqual (2, file.Channels);
		Assert.AreEqual (16, file.BitsPerSample);
		Assert.AreEqual (1255050 / 44100.0, file.Properties.Duration.TotalSeconds, 0.005);
	}

	#endregion

	#region Helper Methods

	/// <summary>
	/// Creates a minimal WavPack file with block header
	/// </summary>
	private static byte[] CreateMinimalWavPackFile (
		int version = 0x410,
		uint blockSize = 100,
		int sampleRateIndex = 9, // 44100
		int bytesPerSample = 2, // 16-bit
		bool isMono = false,
		uint totalSamples = 44100,
		bool dsd = false)
	{
		using var ms = new MemoryStream ();

		// WavPack block header (32 bytes)
		// [0-3] Magic "wvpk"
		ms.Write ("wvpk"u8);

		// [4-7] Block size (excluding first 8 bytes)
		WriteUInt32LE (ms, blockSize);

		// [8-9] Version
		WriteUInt16LE (ms, (ushort)version);

		// [10] Track number
		ms.WriteByte (0);

		// [11] Index number
		ms.WriteByte (0);

		// [12-15] Total samples (for first block in file, -1 for unknown)
		WriteUInt32LE (ms, totalSamples);

		// [16-19] Block index
		WriteUInt32LE (ms, 0);

		// [20-23] Block samples
		WriteUInt32LE (ms, totalSamples);

		// [24-27] Flags
		// Bits 0-1: bytes per sample - 1
		// Bit 2: mono
		// Bits 23-26: sample rate index (0-14), 15 = custom
		uint flags = 0;
		flags |= (uint)(bytesPerSample - 1) & 0x3; // bits 0-1
		if (isMono) flags |= 0x4; // bit 2
		flags |= (uint)(sampleRateIndex & 0xF) << 23; // bits 23-26
		if (dsd)
			flags |= 0x80000000;
		WriteUInt32LE (ms, flags);

		// [28-31] CRC
		WriteUInt32LE (ms, 0);

		// Minimal audio data placeholder (block size - 24 = compressed data)
		var audioDataSize = Math.Max (0, (int)blockSize - 24);
		ms.Write (new byte[audioDataSize]);

		return ms.ToArray ();
	}

	/// <summary>
	/// Creates WavPack file with APEv2 tag
	/// </summary>
	private static byte[] CreateMinimalWavPackFileWithTag (
		string? title = null,
		string? artist = null)
	{
		var audioData = CreateMinimalWavPackFile ();

		// Build APEv2 tag items
		var items = new List<byte[]> ();
		if (title is not null)
			items.Add (CreateApeTagItem ("Title", title));
		if (artist is not null)
			items.Add (CreateApeTagItem ("Artist", artist));

		var itemsData = items.SelectMany (x => x).ToArray ();

		var ms = new MemoryStream ();
		ms.Write (audioData);

		// APEv2 header (32 bytes)
		ms.Write ("APETAGEX"u8);
		WriteUInt32LE (ms, 2000); // Version
		WriteUInt32LE (ms, (uint)(itemsData.Length + 32)); // Size (items + footer)
		WriteUInt32LE (ms, (uint)items.Count);
		WriteUInt32LE (ms, 0x80000000); // Flags: header present
		ms.Write (new byte[8]); // Reserved

		// Items
		ms.Write (itemsData);

		// APEv2 footer (32 bytes)
		ms.Write ("APETAGEX"u8);
		WriteUInt32LE (ms, 2000);
		WriteUInt32LE (ms, (uint)(itemsData.Length + 32));
		WriteUInt32LE (ms, (uint)items.Count);
		WriteUInt32LE (ms, 0); // Flags: footer, no header flag
		ms.Write (new byte[8]);

		return ms.ToArray ();
	}

	private static byte[] CreateApeTagItem (string key, string value)
	{
		using var ms = new MemoryStream ();
		var valueBytes = System.Text.Encoding.UTF8.GetBytes (value);
		var keyBytes = System.Text.Encoding.UTF8.GetBytes (key);

		WriteUInt32LE (ms, (uint)valueBytes.Length);
		WriteUInt32LE (ms, 0); // Flags (UTF-8 text)
		ms.Write (keyBytes);
		ms.WriteByte (0); // Null terminator for key
		ms.Write (valueBytes);

		return ms.ToArray ();
	}

	private static void WriteUInt32LE (Stream s, uint v)
	{
		s.WriteByte ((byte)v);
		s.WriteByte ((byte)(v >> 8));
		s.WriteByte ((byte)(v >> 16));
		s.WriteByte ((byte)(v >> 24));
	}

	private static void WriteUInt32LE (byte[] data, int offset, uint v)
	{
		data[offset] = (byte)v;
		data[offset + 1] = (byte)(v >> 8);
		data[offset + 2] = (byte)(v >> 16);
		data[offset + 3] = (byte)(v >> 24);
	}

	/// <summary>
	/// RIFF/WAVE whose fmt is 44100 Hz stereo 16-bit. Version 1 is a 10-byte header,
	/// version 2 is 12 bytes, and version 3 stores the sample count at offset 16.
	/// Bytes past a short header are 0xA5 so offset 16 is not a sample count.
	/// </summary>
	internal static byte[] CreateLegacyRiffWavPack (
		ushort version,
		uint samplesAtOffset16,
		int payloadBytes,
		uint? declaredDataSize = null,
		int chunkBeforeData = 0,
		int chunkBeforeFmt = 0,
		int channels = 2,
		string chunkBeforeDataId = "JUNK",
		int secondChunkBeforeData = 0)
	{
		var headerLength = version switch {
			1 => 10,
			2 => 12,
			_ => 20
		};
		var audio = payloadBytes;
		if (version < 3 && payloadBytes > 0)
			audio = Math.Max (payloadBytes, 20 - headerLength);

		var block = new byte[headerLength + Math.Max (0, audio)];
		"wvpk"u8.CopyTo (block);
		WriteUInt16LE (block, 8, version);
		if (version >= 3)
			WriteUInt32LE (block, 16, samplesAtOffset16);
		else {
			for (var i = headerLength; i < block.Length; i++)
				block[i] = 0xA5;
		}

		var dataSize = declaredDataSize ?? (uint)block.Length;
		using var ms = new MemoryStream ();
		const int fmtBody = 16;
		var channelCount = (ushort)channels;
		ms.Write ("RIFF"u8);
		WriteUInt32LE (ms, 0);
		ms.Write ("WAVE"u8);
		if (chunkBeforeFmt > 0) {
			ms.Write ("bext"u8);
			WriteUInt32LE (ms, (uint)chunkBeforeFmt);
			ms.Write (new byte[chunkBeforeFmt]);
			if ((chunkBeforeFmt & 1) == 1)
				ms.WriteByte (0);
		}

		ms.Write ("fmt "u8);
		WriteUInt32LE (ms, fmtBody);
		WriteUInt16LE (ms, 1);
		WriteUInt16LE (ms, channelCount);
		WriteUInt32LE (ms, 44100);
		WriteUInt32LE (ms, (uint)(44100 * channelCount * 2));
		WriteUInt16LE (ms, (ushort)(channelCount * 2));
		WriteUInt16LE (ms, 16);
		if (chunkBeforeData > 0) {
			if (chunkBeforeDataId == "fact")
				ms.Write ("fact"u8);
			else
				ms.Write ("JUNK"u8);
			WriteUInt32LE (ms, (uint)chunkBeforeData);
			ms.Write (new byte[chunkBeforeData]);
			if ((chunkBeforeData & 1) == 1)
				ms.WriteByte (0);
		}

		if (secondChunkBeforeData > 0) {
			ms.Write ("JUNK"u8);
			WriteUInt32LE (ms, (uint)secondChunkBeforeData);
			ms.Write (new byte[secondChunkBeforeData]);
			if ((secondChunkBeforeData & 1) == 1)
				ms.WriteByte (0);
		}

		ms.Write ("data"u8);
		WriteUInt32LE (ms, dataSize);
		ms.Write (block);
		var bytes = ms.ToArray ();
		WriteUInt32LE (bytes, 4, (uint)(bytes.Length - 8));
		return bytes;
	}

	private static void WriteUInt16LE (byte[] data, int offset, ushort v)
	{
		data[offset] = (byte)v;
		data[offset + 1] = (byte)(v >> 8);
	}

	sealed class CountingStream : Stream
	{
		readonly Stream _inner;

		public CountingStream (Stream inner) => _inner = inner;

		public long BytesRead { get; private set; }

		public override bool CanRead => _inner.CanRead;

		public override bool CanSeek => _inner.CanSeek;

		public override bool CanWrite => false;

		public override long Length => _inner.Length;

		public override long Position {
			get => _inner.Position;
			set => _inner.Position = value;
		}

		public override void Flush () => _inner.Flush ();

		public override int Read (byte[] buffer, int offset, int count)
		{
			var read = _inner.Read (buffer, offset, count);
			BytesRead += read;
			return read;
		}

		public override int Read (Span<byte> buffer)
		{
			var read = _inner.Read (buffer);
			BytesRead += read;
			return read;
		}

		public override long Seek (long offset, SeekOrigin origin) => _inner.Seek (offset, origin);

		public override void SetLength (long value) => throw new NotSupportedException ();

		public override void Write (byte[] buffer, int offset, int count) => throw new NotSupportedException ();
	}

	private static void WriteUInt16LE (Stream s, ushort v)
	{
		s.WriteByte ((byte)v);
		s.WriteByte ((byte)(v >> 8));
	}

	/// <summary>
	/// Creates a WavPack file with custom sample rate in metadata sub-block 0x07.
	/// </summary>
	private static byte[] CreateMinimalWavPackFileWithCustomSampleRate (int sampleRate)
	{
		using var ms = new MemoryStream ();

		// Block header (32 bytes)
		ms.Write ("wvpk"u8);

		// Calculate block size: header content (24 bytes) + metadata sub-block (6 bytes)
		var blockSize = 24 + 6;
		WriteUInt32LE (ms, (uint)blockSize);
		WriteUInt16LE (ms, 0x410); // Version
		ms.WriteByte (0); // Track
		ms.WriteByte (0); // Index
		WriteUInt32LE (ms, 44100); // Total samples
		WriteUInt32LE (ms, 0); // Block index
		WriteUInt32LE (ms, 44100); // Block samples

		// Flags: sample rate index = 15 (custom), stereo, 16-bit
		uint flags = 1; // 16-bit (bytesPerSample - 1 = 1)
		flags |= 15u << 23; // Sample rate index 15 = custom
		WriteUInt32LE (ms, flags);
		WriteUInt32LE (ms, 0); // CRC

		// Metadata sub-block 0x07 (custom sample rate)
		// ID byte: 0x07 base ID | 0x20 optional flag | 0x40 odd size flag (if 3 bytes)
		// Since we're writing 4 bytes (2 words), no odd flag needed
		ms.WriteByte (0x27); // ID: 0x07 | 0x20 (optional flag)
		ms.WriteByte (2); // Size in words (4 bytes)

		// Sample rate as 3-byte little-endian (padded to 4 bytes)
		ms.WriteByte ((byte)(sampleRate & 0xFF));
		ms.WriteByte ((byte)((sampleRate >> 8) & 0xFF));
		ms.WriteByte ((byte)((sampleRate >> 16) & 0xFF));
		ms.WriteByte (0); // Padding to make even word count

		return ms.ToArray ();
	}

	/// <summary>
	/// Creates a WavPack file with multi-channel info in metadata sub-block 0x0D.
	/// </summary>
	private static byte[] CreateMinimalWavPackFileWithChannelInfo (int channelCount)
	{
		using var ms = new MemoryStream ();

		// Block header (32 bytes)
		ms.Write ("wvpk"u8);

		// Calculate block size: header content (24 bytes) + metadata sub-block (4 bytes)
		var blockSize = 24 + 4;
		WriteUInt32LE (ms, (uint)blockSize);
		WriteUInt16LE (ms, 0x410); // Version
		ms.WriteByte (0); // Track
		ms.WriteByte (0); // Index
		WriteUInt32LE (ms, 44100); // Total samples
		WriteUInt32LE (ms, 0); // Block index
		WriteUInt32LE (ms, 44100); // Block samples

		// Flags: 44100 Hz (index 9), stereo, 16-bit
		uint flags = 1; // 16-bit
		flags |= 9u << 23; // Sample rate index 9 = 44100
		WriteUInt32LE (ms, flags);
		WriteUInt32LE (ms, 0); // CRC

		// Metadata sub-block 0x0D (channel info)
		// ID byte: 0x0D base ID | 0x20 optional flag
		ms.WriteByte (0x2D); // ID: 0x0D | 0x20 (optional flag)
		ms.WriteByte (1); // Size in words (2 bytes)

		// Channel count
		ms.WriteByte ((byte)channelCount);
		ms.WriteByte (0); // Padding

		return ms.ToArray ();
	}

	#endregion
}
