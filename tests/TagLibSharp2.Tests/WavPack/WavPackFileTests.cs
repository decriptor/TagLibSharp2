// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using TagLibSharp2.Ape;
using TagLibSharp2.Core;
using TagLibSharp2.Tests.Ape;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.Tests.Kit;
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

	[TestMethod]
	public void Parse_ValidMagic_ReturnsSuccess ()
	{
		var data = TestBuilders.WavPack.CreateBlock ();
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

	[TestMethod]
	public void Parse_ExtractsVersion ()
	{
		var data = TestBuilders.WavPack.CreateBlock (version: 0x410);
		var result = WavPackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (0x410, result.File!.Version);
	}

	[TestMethod]
	public void Parse_ExtractsBlockSize ()
	{
		var data = TestBuilders.WavPack.CreateBlock (blockSize: 1000);
		var result = WavPackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (1000u, result.File!.BlockSize);
	}

	// WavPack 4 block header flags, bits 0-1: bytes per sample minus one.
	[TestMethod]
	[DataRow (1, 8)]
	[DataRow (2, 16)]
	[DataRow (3, 24)]
	[DataRow (4, 32)]
	public void Parse_BytesPerSample_ReadsEightBitsForEach (int bytesPerSample, int bits)
	{
		var file = WavPackFile.Read (TestBuilders.WavPack.CreateBlock (bytesPerSample: bytesPerSample)).File!;

		Assert.AreEqual (bits, file.BitsPerSample);
		Assert.AreEqual (bits, file.Properties.BitsPerSample);
	}

	// WavPack 4 block header flags, bit 2: set for a mono block, clear for a stereo one.
	[TestMethod]
	[DataRow (true, 1)]
	[DataRow (false, 2)]
	public void Parse_MonoFlag_ReadsOneChannelOrTwo (bool mono, int channels)
	{
		var file = WavPackFile.Read (TestBuilders.WavPack.CreateBlock (isMono: mono)).File!;

		Assert.AreEqual (channels, file.Channels);
		Assert.AreEqual (channels, file.Properties.Channels);
	}

	[TestMethod]
	public void Parse_ExtractsSampleRate_44100 ()
	{
		// 44100 = index 9 in sample rate table
		var data = TestBuilders.WavPack.CreateBlock (sampleRateIndex: 9);
		var result = WavPackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (44100, result.File!.SampleRate);
	}

	[TestMethod]
	public void Parse_ExtractsSampleRate_48000 ()
	{
		// 48000 = index 10 in sample rate table
		var data = TestBuilders.WavPack.CreateBlock (sampleRateIndex: 10);
		var result = WavPackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (48000, result.File!.SampleRate);
	}

	[TestMethod]
	public void Parse_ExtractsSampleRate_96000 ()
	{
		// 96000 = index 13 in sample rate table
		var data = TestBuilders.WavPack.CreateBlock (sampleRateIndex: 13);
		var result = WavPackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (96000, result.File!.SampleRate);
	}

	[TestMethod]
	public void Parse_ExtractsBitsPerSample_16bit ()
	{
		// bytesPerSample - 1 in flags bits 0-1
		// 16-bit = 2 bytes = flags bits 0-1 = 1
		var data = TestBuilders.WavPack.CreateBlock (bytesPerSample: 2);
		var result = WavPackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (16, result.File!.BitsPerSample);
	}

	[TestMethod]
	public void Parse_ExtractsBitsPerSample_24bit ()
	{
		// 24-bit = 3 bytes = flags bits 0-1 = 2
		var data = TestBuilders.WavPack.CreateBlock (bytesPerSample: 3);
		var result = WavPackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (24, result.File!.BitsPerSample);
	}

	[TestMethod]
	public void Parse_ExtractsChannels_Stereo ()
	{
		// Mono flag = bit 2. If not set, stereo
		var data = TestBuilders.WavPack.CreateBlock (isMono: false);
		var result = WavPackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (2, result.File!.Channels);
	}

	[TestMethod]
	public void Parse_ExtractsChannels_Mono ()
	{
		// Mono flag = bit 2
		var data = TestBuilders.WavPack.CreateBlock (isMono: true);
		var result = WavPackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (1, result.File!.Channels);
	}

	[TestMethod]
	public void Parse_ExtractsTotalSamples ()
	{
		var data = TestBuilders.WavPack.CreateBlock (totalSamples: 441000);
		var result = WavPackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (441000u, result.File!.TotalSamples);
	}

	[TestMethod]
	public void Parse_CalculatesDuration ()
	{
		// 441000 samples at 44100 Hz = 10 seconds
		var data = TestBuilders.WavPack.CreateBlock (sampleRateIndex: 9, totalSamples: 441000);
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
		var data = TestBuilders.WavPack.CreateBlock (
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
		var data = TestBuilders.WavPack.CreateBlock (sampleRateIndex: 10, bytesPerSample: 3, isMono: false);
		var result = WavPackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		var file = result.File!;
		var props = file.Properties!;

		Assert.AreEqual (file.SampleRate, props.SampleRate);
		Assert.AreEqual (file.Channels, props.Channels);
		Assert.AreEqual (file.BitsPerSample, props.BitsPerSample);
	}

	[TestMethod]
	public void Parse_NoTag_ApeTagIsNull ()
	{
		var data = TestBuilders.WavPack.CreateBlock ();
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
		var data = TestBuilders.WavPack.CreateBlock ();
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

	[TestMethod]
	public void SaveToFile_NewTag_IsTheAudioBytesThenTheWholeApeTag ()
	{
		var audio = TestBuilders.WavPack.CreateBlock ();
		var mockFs = new MockFileSystem ();
		mockFs.AddFile ("/test.wv", audio);
		var file = WavPackFile.ReadFromFile ("/test.wv", mockFs).File!;
		file.EnsureApeTag ().Title = "New Title";

		var saveResult = file.SaveToFile ("/output.wv", mockFs);

		Assert.IsTrue (saveResult.IsSuccess, saveResult.Error);
		// The saved file is the audio bytes and then the tag, whole: an APEv2 header, the one text item (its value
		// length, its flags, the key "Title", a NUL and the value) and the footer, as the Kit builds them from the APEv2
		// specification.
		byte[] expected = [.. audio, .. TestBuilders.Ape.CreateTitleArtistTag ("New Title", null)];
		CollectionAssert.AreEqual (expected, mockFs.ReadAllBytes ("/output.wv"));

		var verifyResult = WavPackFile.ReadFromFile ("/output.wv", mockFs);
		Assert.IsTrue (verifyResult.IsSuccess, verifyResult.Error);
		Assert.AreEqual ("New Title", verifyResult.File!.ApeTag!.Title);
	}

	[TestMethod]
	public void ReadFromFile_ValidFile_ReturnsSuccess ()
	{
		var data = TestBuilders.WavPack.CreateBlock ();
		var mockFs = new MockFileSystem ();
		mockFs.AddFile ("/test.wv", data);

		var result = WavPackFile.ReadFromFile ("/test.wv", mockFs);
		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.IsNotNull (result.File);
	}

	[TestMethod]
	public async Task ReadFromFileAsync_ValidFile_ReturnsSuccess ()
	{
		var data = TestBuilders.WavPack.CreateBlock ();
		var mockFs = new MockFileSystem ();
		mockFs.AddFile ("/test.wv", data);

		var result = await WavPackFile.ReadFromFileAsync ("/test.wv", mockFs);
		Assert.IsTrue (result.IsSuccess, result.Error);
	}

	[TestMethod]
	public void SaveToFile_PreservesAudioData ()
	{
		var data = TestBuilders.WavPack.CreateBlock ();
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
		var data = TestBuilders.WavPack.CreateBlock ();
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

	[TestMethod]
	public void Render_RemoveTag_LeavesOnlyTheAudioBytes ()
	{
		var audio = TestBuilders.WavPack.CreateBlock ();
		byte[] data = [.. audio, .. TestBuilders.Ape.CreateTitleArtistTag ("Original", null)];
		var file = WavPackFile.Read (data).File!;
		file.RemoveApeTag ();

		var rendered = file.Render (data);

		CollectionAssert.AreEqual (audio, rendered);
	}

	[TestMethod]
	public void Render_WithNewTag_AppendsTagToAudioData ()
	{
		var data = TestBuilders.WavPack.CreateBlock ();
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
			TestBuilders.WavPack.CreateBlock (),
			ApeTagTestData.OpenWavPack);
	}

	[TestMethod]
	public void Render_OnlyId3v1_WritesApeBeforeId3v1 ()
	{
		var audio = TestBuilders.WavPack.CreateBlock ();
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
		// One tag: a new one has a header and a footer (#239).
		Assert.AreEqual (2, ApeTagTestData.CountSequence (rendered, "APETAGEX"u8));
		Assert.IsTrue (rendered.AsSpan (0, rendered.Length - 128).IndexOf ("APETAGEX"u8) >= 0);
		CollectionAssert.AreEqual (audio, rendered[..audio.Length]);

		var reparsed = WavPackFile.Read (rendered);
		Assert.IsTrue (reparsed.IsSuccess, reparsed.Error);
		Assert.AreEqual ("New Title", reparsed.File!.ApeTag!.Title);
	}

	[TestMethod]
	public void Read_ItemValueSizeAboveRemaining_DoesNotThrow ()
	{
		var audio = TestBuilders.WavPack.CreateBlock ();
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

	[TestMethod]
	public async Task SaveToFileAsync_PreservesAudioData ()
	{
		var data = TestBuilders.WavPack.CreateBlock ();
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
		var data = TestBuilders.WavPack.CreateBlock ();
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
		var data = TestBuilders.WavPack.CreateBlock ();
		var result = WavPackFile.Read (data);
		Assert.IsTrue (result.IsSuccess);
		Assert.IsNull (result.File!.ApeTag);

		result.File.Dispose (); // Should not throw
	}

	[TestMethod]
	public void Dispose_CalledTwice_DoesNotThrow ()
	{
		var data = TestBuilders.WavPack.CreateBlock ();
		var result = WavPackFile.Read (data);
		Assert.IsTrue (result.IsSuccess);

		result.File!.Dispose ();
		result.File.Dispose (); // Should not throw
	}

	[TestMethod]
	public void WavPackFileReadResult_Equals_SameFile_ReturnsTrue ()
	{
		var data = TestBuilders.WavPack.CreateBlock ();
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

	// WavPack 4 block header flags, bits 23-26: the index into the format's table of fifteen sample rates.
	[TestMethod]
	[DataRow (0, 6000)]
	[DataRow (1, 8000)]
	[DataRow (2, 9600)]
	[DataRow (3, 11025)]
	[DataRow (4, 12000)]
	[DataRow (5, 16000)]
	[DataRow (6, 22050)]
	[DataRow (7, 24000)]
	[DataRow (8, 32000)]
	[DataRow (9, 44100)]
	[DataRow (10, 48000)]
	[DataRow (11, 64000)]
	[DataRow (12, 88200)]
	[DataRow (13, 96000)]
	[DataRow (14, 192000)]
	public void Parse_SampleRateIndex_ReadsTheRateItNames (int index, int rate)
	{
		var file = WavPackFile.Read (TestBuilders.WavPack.CreateBlock (sampleRateIndex: index)).File!;

		Assert.AreEqual (rate, file.SampleRate);
		Assert.AreEqual (rate, file.Properties.SampleRate);
	}

	// WavPack 4 metadata sub-blocks: an ID byte, the size in 16-bit words, then the data. ID_SAMPLE_RATE is 0x27
	// (function 7 with ID_OPTIONAL_DATA 0x20) and holds the rate in 3 bytes, so a writer sets ID_ODD_SIZE (0x40),
	// gives a size of 2 words and pads with one byte: 100000 Hz (0x0186A0) is 67 02 A0 86 01 00. The second row is the
	// same 3 bytes and a zero byte counted as data, with no odd-size flag. Neither row says what a fourth byte that is
	// not zero means: the builder refuses a rate past 3 bytes. The block holds 44100 samples.
	[TestMethod]
	[DataRow (true, new byte[] { 0x67, 0x02, 0xA0, 0x86, 0x01, 0x00 })]
	[DataRow (false, new byte[] { 0x27, 0x02, 0xA0, 0x86, 0x01, 0x00 })]
	public void Parse_RateIndex15_ReadsTheRateFromTheSampleRateSubBlock (bool oddSize, byte[] subBlock)
	{
		var data = TestBuilders.WavPack.CreateWithCustomSampleRate (100000, oddSize);
		CollectionAssert.AreEqual (subBlock, data[32..], "the sub-block the builder writes after the 32-byte header");

		var file = WavPackFile.Read (data).File!;

		Assert.AreEqual (100000, file.SampleRate);
		Assert.AreEqual (100000, file.Properties.SampleRate);
		Assert.AreEqual (TimeSpan.FromMilliseconds (441), file.Properties.Duration, "44100 samples at 100000 Hz");
	}

	// WavPack 4 metadata sub-blocks: ID_CHANNEL_INFO is 0x0D, and its first byte is the channel count; the bytes
	// after it are the channel mask (0x3F: the six speakers of 5.1).
	[TestMethod]
	public void Parse_ChannelInfoSubBlock_ReadsTheChannelCount ()
	{
		var data = TestBuilders.WavPack.CreateWithChannelInfo (6, channelMask: 0x3F);
		CollectionAssert.AreEqual (new byte[] { 0x0D, 0x01, 6, 0x3F }, data[32..], "the sub-block the builder writes after the 32-byte header");

		var file = WavPackFile.Read (data).File!;

		Assert.AreEqual (6, file.Channels);
		Assert.AreEqual (6, file.Properties.Channels);
	}

	[TestMethod]
	public void Parse_AllSampleRates ()
	{
		// Test all 15 standard sample rates
		for (int i = 0; i < SampleRateTable.Length; i++) {
			var data = TestBuilders.WavPack.CreateBlock (sampleRateIndex: i);
			var result = WavPackFile.Read (data);

			Assert.IsTrue (result.IsSuccess, $"Failed for sample rate index {i}");
			Assert.AreEqual (SampleRateTable[i], result.File!.SampleRate, $"Wrong sample rate for index {i}");
		}
	}

	[TestMethod]
	public void Parse_8bit ()
	{
		// 8-bit = 1 byte = flags bits 0-1 = 0
		var data = TestBuilders.WavPack.CreateBlock (bytesPerSample: 1);
		var result = WavPackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (8, result.File!.BitsPerSample);
	}

	[TestMethod]
	public void Parse_32bit ()
	{
		// 32-bit = 4 bytes = flags bits 0-1 = 3
		var data = TestBuilders.WavPack.CreateBlock (bytesPerSample: 4);
		var result = WavPackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (32, result.File!.BitsPerSample);
	}

	[TestMethod]
	public void Parse_CustomSampleRate_ParsesFromMetadata ()
	{
		// Sample rate index 15 = custom, needs metadata sub-block 0x07
		var data = TestBuilders.WavPack.CreateWithCustomSampleRate (88200);
		var result = WavPackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (88200, result.File!.SampleRate);
	}

	[TestMethod]
	public void Parse_MultiChannel_ParsesChannelCount ()
	{
		var data = TestBuilders.WavPack.CreateWithChannelInfo (6);
		var result = WavPackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (6, result.File!.Channels);
	}

	[TestMethod]
	public void EnsureApeTag_CreatesNewTag ()
	{
		var data = TestBuilders.WavPack.CreateBlock ();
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
	public void Render_WithNoEdit_ReturnsTheBytesRead ()
	{
		var data = TestBuilders.WavPack.CreateWithMetadata (title: "Title", artist: "Artist");

		var rendered = WavPackFile.Read (data).File!.Render (data);

		CollectionAssert.AreEqual (data, rendered);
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
		var data = TestBuilders.WavPack.CreateBlock ();
		var result = WavPackFile.Read (data);
		Assert.IsTrue (result.IsSuccess);

		var rendered = result.File!.Render (data);

		Assert.IsNotNull (rendered);
		Assert.IsTrue (rendered.Length >= 32); // At least header
	}

	[TestMethod]
	public void Render_AddsApeTag ()
	{
		var data = TestBuilders.WavPack.CreateBlock ();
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
		var data = TestBuilders.WavPack.CreateBlock ();
		var result = WavPackFile.Read (data);
		Assert.IsTrue (result.IsSuccess);

		var saveResult = result.File!.SaveToFile ();

		Assert.IsFalse (saveResult.IsSuccess);
		Assert.IsTrue (saveResult.Error!.Contains ("source path"));
	}

	[TestMethod]
	public async Task SaveToFileAsync_WithoutSourcePath_ReturnsError ()
	{
		var data = TestBuilders.WavPack.CreateBlock ();
		var result = WavPackFile.Read (data);
		Assert.IsTrue (result.IsSuccess);

		var saveResult = await result.File!.SaveToFileAsync ();

		Assert.IsFalse (saveResult.IsSuccess);
		Assert.IsTrue (saveResult.Error!.Contains ("source path"));
	}

	[TestMethod]
	public void SaveToFile_WithPath_WritesFile ()
	{
		var data = TestBuilders.WavPack.CreateBlock ();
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
		var data = TestBuilders.WavPack.CreateBlock ();
		var mockFs = new MockFileSystem ();
		var result = WavPackFile.Read (data);
		Assert.IsTrue (result.IsSuccess);

		result.File!.EnsureApeTag ().Title = "Modified";
		var saveResult = await result.File.SaveToFileAsync ("/output.wv", mockFs);

		Assert.IsTrue (saveResult.IsSuccess, saveResult.Error);
		Assert.IsTrue (mockFs.FileExists ("/output.wv"));
	}

	[TestMethod]
	public void Read_ZeroTotalSamples_HasNoProperties ()
	{
		var data = TestBuilders.WavPack.CreateBlock (totalSamples: 0);

		var result = WavPackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.IsFalse (result.File!.Properties.IsValid);
	}

	[TestMethod]
	public void CalculateProperties_ZeroSampleRate_NoProperties ()
	{
		// Create file with sample rate index 15 (custom) but no metadata - defaults to 44100
		var data = TestBuilders.WavPack.CreateBlock (sampleRateIndex: 15, totalSamples: 0);
		var result = WavPackFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.IsFalse (result.File!.Properties.IsValid); // No valid properties when totalSamples is 0
	}

	[TestMethod]
	public async Task Read_LegacyRiffVersion3_DurationUsesSamplesAtOffset16 ()
	{
		// The data-chunk size would be 25 samples. Version 3 ignores it.
		var data = TestBuilders.WavPack.CreateLegacyRiff (version: 3, samplesAtOffset16: 1255050, payloadBytes: 4, declaredDataSize: 100);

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
		var data = TestBuilders.WavPack.CreateLegacyRiff (version, samplesAtOffset16: 0, payloadBytes: 16, declaredDataSize: declared);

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
		var data = TestBuilders.WavPack.CreateLegacyRiff (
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
		var data = TestBuilders.WavPack.CreateLegacyRiff (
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
		var data = TestBuilders.WavPack.CreateLegacyRiff (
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
		var data = TestBuilders.WavPack.CreateLegacyRiff (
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
		var data = TestBuilders.WavPack.CreateLegacyRiff (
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
		var data = TestBuilders.WavPack.CreateLegacyRiff (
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

		return MediaFileResult.Success (opened.File, MediaFormat.WavPack);
	}

	static MediaFileResult FromWavPackFile (byte[] data, string name)
	{
		var fs = new MockFileSystem ();
		fs.AddFile ("/" + name, data);
		var opened = WavPackFile.ReadFromFile ("/" + name, fs);
		if (!opened.IsSuccess || opened.File is null)
			return MediaFileResult.Failure (opened.Error ?? "WavPack file read failed");

		return MediaFileResult.Success (opened.File, MediaFormat.WavPack);
	}

	static byte[] WavWithFactChunk ()
	{
		return TestBuilders.Riff.Form ("WAVE",
			TestBuilders.Riff.Chunk ("fmt ", TestBuilders.Wav.FmtPayload (channels: 1)),
			TestBuilders.Riff.Chunk ("fact", TestBuilders.Wav.FactPayload (4)),
			TestBuilders.Riff.Chunk ("data", new byte[8]));
	}

	[TestMethod]
	public void Read_ChunkBeforeData_Skips100KbAndKeepsDuration ()
	{
		var data = TestBuilders.WavPack.CreateLegacyRiff (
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
		var data = TestBuilders.WavPack.CreateLegacyRiff (version: 3, samplesAtOffset16: 1255050, payloadBytes: 1024 * 1024);
		var counted = new CountingStream (new MemoryStream (data));

		var result = MediaFile.Read (counted, "vers-30.wv");

		AssertLegacyDuration (result);
		Assert.IsTrue (counted.BytesRead < data.Length - 500_000, $"read {counted.BytesRead} of {data.Length}");
	}

	[TestMethod]
	public void Parse_Version4_UsesSampleCountAtOffset12 ()
	{
		var data = TestBuilders.WavPack.CreateBlock (sampleRateIndex: 9, totalSamples: 441000);
		WriteUInt32LE (data, 16, 1255050);

		var result = WavPackFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (441000u, result.File!.TotalSamples);
		Assert.AreEqual (TimeSpan.FromSeconds (10), result.File.Properties.Duration, "441000 samples at 44100 Hz");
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

	/// <summary>
	/// Creates WavPack file with APEv2 tag
	/// </summary>
	private static byte[] CreateMinimalWavPackFileWithTag (
		string? title = null,
		string? artist = null) =>
		[.. TestBuilders.WavPack.CreateBlock (), .. TestBuilders.Ape.CreateTitleArtistTag (title, artist)];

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
}
