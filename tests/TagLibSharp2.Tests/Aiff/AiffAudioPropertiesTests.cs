// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Aiff;
using TagLibSharp2.Core;
using TagLibSharp2.Tests.Kit;
using TagLibSharp2.Tests.Kit.Contracts;

namespace TagLibSharp2.Tests.Aiff;

[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Aiff")]
public class AiffAudioPropertiesTests
{
	[TestMethod]
	public void TryParse_ValidCommChunk_ReturnsTrue ()
	{
		var commData = TestBuilders.Aiff.CommPayload (2, 44100, 16, 44100.0);

		var result = AiffAudioProperties.TryParse (commData, out var props);

		Assert.IsTrue (result);
		Assert.IsNotNull (props);
	}

	[TestMethod]
	public void TryParse_TooShort_ReturnsFalse ()
	{
		var data = new BinaryData ([0x00, 0x02, 0x00, 0x00]); // Only 4 bytes

		var result = AiffAudioProperties.TryParse (data, out _);

		Assert.IsFalse (result);
	}

	[TestMethod]
	public void Channels_ParsedCorrectly ()
	{
		var commData = TestBuilders.Aiff.CommPayload (channels: 2, sampleFrames: 1000, bitsPerSample: 16, sampleRate: 44100.0);

		AiffAudioProperties.TryParse (commData, out var props);

		Assert.AreEqual (2, props!.Channels);
	}

	[TestMethod]
	public void Channels_Mono_ParsedCorrectly ()
	{
		var commData = TestBuilders.Aiff.CommPayload (channels: 1, sampleFrames: 1000, bitsPerSample: 16, sampleRate: 44100.0);

		AiffAudioProperties.TryParse (commData, out var props);

		Assert.AreEqual (1, props!.Channels);
	}

	[TestMethod]
	public void SampleFrames_ParsedCorrectly ()
	{
		var commData = TestBuilders.Aiff.CommPayload (channels: 2, sampleFrames: 123456, bitsPerSample: 16, sampleRate: 44100.0);

		AiffAudioProperties.TryParse (commData, out var props);

		Assert.AreEqual (123456u, props!.SampleFrames);
	}

	[TestMethod]
	public void BitsPerSample_ParsedCorrectly ()
	{
		var commData = TestBuilders.Aiff.CommPayload (channels: 2, sampleFrames: 1000, bitsPerSample: 24, sampleRate: 48000.0);

		AiffAudioProperties.TryParse (commData, out var props);

		Assert.AreEqual (24, props!.BitsPerSample);
	}

	[TestMethod]
	public void SampleRate_44100_ParsedCorrectly ()
	{
		var commData = TestBuilders.Aiff.CommPayload (channels: 2, sampleFrames: 1000, bitsPerSample: 16, sampleRate: 44100.0);

		AiffAudioProperties.TryParse (commData, out var props);

		Assert.AreEqual (44100, props!.SampleRate);
	}

	[TestMethod]
	public void SampleRate_48000_ParsedCorrectly ()
	{
		var commData = TestBuilders.Aiff.CommPayload (channels: 2, sampleFrames: 1000, bitsPerSample: 16, sampleRate: 48000.0);

		AiffAudioProperties.TryParse (commData, out var props);

		Assert.AreEqual (48000, props!.SampleRate);
	}

	[TestMethod]
	public void SampleRate_96000_ParsedCorrectly ()
	{
		var commData = TestBuilders.Aiff.CommPayload (channels: 2, sampleFrames: 1000, bitsPerSample: 24, sampleRate: 96000.0);

		AiffAudioProperties.TryParse (commData, out var props);

		Assert.AreEqual (96000, props!.SampleRate);
	}

	// The classic Macintosh rates are not whole numbers: 22254.5454... Hz (244800 / 11) and half of it. A double does
	// not hold them exactly, so the rate is given as the 80-bit extended number: exponent 0x400D (2^14) or 0x400C
	// (2^13) and mantissa 0xADDD1745D1745D17, which is 1.35830965909... with the integer bit set. 1 channel, 1000
	// frames, 8 bits. The rate reads as the nearest whole number, as ffprobe 9.1 reports it (22255 and 11127). MediaInfo
	// 26.12 drops the fraction of the first (22254), and ExifTool 13.71 shows 22254.5454545455 and 11127.2727272727.
	[TestMethod]
	[DataRow ((ushort)0x400D, 22255)]
	[DataRow ((ushort)0x400C, 11127)]
	public void SampleRate_NotAWholeNumber_ReadsAsTheNearestOne (ushort exponent, int expected)
	{
		var comm = TestBuilders.Aiff.CommPayload (channels: 1, sampleFrames: 1000, bitsPerSample: 8, exponent, 0xADDD1745D1745D17);

		Assert.IsTrue (AiffAudioProperties.TryParse (new BinaryData (comm), out var props));

		Assert.AreEqual (expected, props!.SampleRate);
	}

	[TestMethod]
	public void Duration_OneSecond_CalculatedCorrectly ()
	{
		// 44100 frames at 44100 Hz = 1 second
		var commData = TestBuilders.Aiff.CommPayload (channels: 2, sampleFrames: 44100, bitsPerSample: 16, sampleRate: 44100.0);

		AiffAudioProperties.TryParse (commData, out var props);

		Assert.AreEqual (TimeSpan.FromSeconds (1), props!.Duration);
	}

	[TestMethod]
	public void Duration_TwoMinutes_CalculatedCorrectly ()
	{
		// 2 minutes = 120 seconds = 120 * 48000 = 5,760,000 frames
		var commData = TestBuilders.Aiff.CommPayload (channels: 2, sampleFrames: 5760000, bitsPerSample: 24, sampleRate: 48000.0);

		AiffAudioProperties.TryParse (commData, out var props);

		Assert.AreEqual (TimeSpan.FromMinutes (2), props!.Duration);
	}

	[TestMethod]
	public void Duration_ZeroFrames_ReturnsZero ()
	{
		var commData = TestBuilders.Aiff.CommPayload (channels: 2, sampleFrames: 0, bitsPerSample: 16, sampleRate: 44100.0);

		AiffAudioProperties.TryParse (commData, out var props);

		Assert.AreEqual (TimeSpan.Zero, props!.Duration);
	}

	[TestMethod]
	public void Bitrate_CdQuality_CalculatedCorrectly ()
	{
		// CD quality: 44100 Hz * 16 bit * 2 channels = 1,411,200 bps = 1411 kbps
		var commData = TestBuilders.Aiff.CommPayload (channels: 2, sampleFrames: 44100, bitsPerSample: 16, sampleRate: 44100.0);

		AiffAudioProperties.TryParse (commData, out var props);

		Assert.AreEqual (1411, props!.Bitrate);
	}

	[TestMethod]
	public void Bitrate_HighRes_CalculatedCorrectly ()
	{
		// High-res: 96000 Hz * 24 bit * 2 channels = 4,608,000 bps = 4608 kbps
		var commData = TestBuilders.Aiff.CommPayload (channels: 2, sampleFrames: 96000, bitsPerSample: 24, sampleRate: 96000.0);

		AiffAudioProperties.TryParse (commData, out var props);

		Assert.AreEqual (4608, props!.Bitrate);
	}

	[TestMethod]
	public void Bitrate_Mono_CalculatedCorrectly ()
	{
		// Mono 44100 Hz * 16 bit * 1 channel = 705,600 bps = 705 kbps
		var commData = TestBuilders.Aiff.CommPayload (channels: 1, sampleFrames: 44100, bitsPerSample: 16, sampleRate: 44100.0);

		AiffAudioProperties.TryParse (commData, out var props);

		Assert.AreEqual (705, props!.Bitrate);
	}

	// COMM counts, rate and ffprobe 9.1's stream duration and bit rate for `ffmpeg -c:a adpcm_ima_qt` files (#332): 3 s of
	// stereo at 44100 Hz and 1.3 s of mono at 8000 Hz. MediaInfo 26.12 reads the same 3.001 s and 1.304 s, and ExifTool
	// 13.71 0.047 s and 0.020 s (packets as frames).
	static readonly (int Channels, uint Packets, int Rate, double Seconds, int Kbps)[] Ima4Files = [
		(Channels: 2, Packets: 2068u, Rate: 44100, Seconds: 3.001179, Kbps: 374),
		(Channels: 1, Packets: 163u, Rate: 8000, Seconds: 1.304, Kbps: 34),
	];

	public static IEnumerable<object[]> Ima4Rows () =>
		from entry in ReadEntry.All
		from row in Ima4Files
		select new object[] { entry.Name, row.Channels, row.Packets, row.Rate, row.Seconds, row.Kbps };

	// Where the FVER chunk is: first, as ffmpeg writes it; after COMM; after SSND; or missing, which is not AIFF-C.
	static readonly string[] FverPlaces = ["first", "after-comm", "last", "missing"];

	public static IEnumerable<object[]> Ima4FverRows () =>
		from place in FverPlaces
		from row in Ima4Rows ()
		select (object[])[place, .. row];

	// An AIFF-C ima4 file with the chunks ffmpeg's adpcm_ima_qt writes: FVER, COMM with an empty compression name, SSND
	// of 34 bytes a channel a packet. Only "first" is ffmpeg's order, and "missing" is malformed by design.
	static byte[] AifcIma4 (int channels, uint packets, int rate, string fver = "first")
	{
		var version = TestBuilders.Aiff.FormatVersionChunk ();
		var comm = TestBuilders.Aiff.AifcCommChunk (channels, packets, 4, rate, "ima4", "");
		var sound = TestBuilders.Aiff.SsndChunk ((int)packets * 34 * channels);
		return fver switch {
			"first" => TestBuilders.Aiff.Form ("AIFC", version, comm, sound),
			"after-comm" => TestBuilders.Aiff.Form ("AIFC", comm, version, sound),
			"last" => TestBuilders.Aiff.Form ("AIFC", comm, sound, version),
			"missing" => TestBuilders.Aiff.Form ("AIFC", comm, sound),
			_ => throw new ArgumentOutOfRangeException (nameof (fver), fver, "no such place"),
		};
	}

	static void AssertIma4 (IMediaFile file, int channels, uint packets, int rate, double seconds, int kbps)
	{
		var properties = ((AiffFile)file).Properties!;
		Assert.AreEqual ("AIFC", ((AiffFile)file).FormType);
		Assert.AreEqual (seconds, file.AudioProperties!.Duration.TotalSeconds, 0.001);
		Assert.AreEqual (kbps, file.AudioProperties.Bitrate);
		Assert.AreEqual ("ima4", file.AudioProperties.Codec);
		Assert.AreEqual (rate, file.AudioProperties.SampleRate);
		Assert.AreEqual (channels, file.AudioProperties.Channels);
		Assert.AreEqual ("ima4", properties.CompressionType);
		Assert.AreEqual ("", properties.CompressionName);
		Assert.AreEqual (packets, properties.SampleFrames);
	}

	[TestMethod]
	[DynamicData (nameof (Ima4Rows))]
	public void Read_AifcIma4_CountsPacketsOf64Frames (string entryName, int channels, uint packets, int rate, double seconds, int kbps)
	{
		var fixture = new ContractFixture ("aifc.ima4", ".aif", () => AifcIma4 (channels, packets, rate));

		var (file, _) = fixture.Open (ReadEntry.Named (entryName));

		using (file)
			AssertIma4 (file, channels, packets, rate, seconds, kbps);
	}

	// The properties come from COMM alone, wherever FVER is. The file without FVER is not AIFF-C (AIFF-C draft 08/26/91,
	// Format Version Chunk: "The Format Version Chunk is required. One and only one Format Version Chunk must appear in
	// a FORM AIFC."): reading it as the conforming file reads is tolerance of a malformed file, not a second layout.
	[TestMethod]
	[DynamicData (nameof (Ima4FverRows))]
	public void Read_AifcIma4_ReadsTheSameWhereverFverIs_AndWithoutIt (string fver, string entryName, int channels, uint packets, int rate, double seconds, int kbps)
	{
		var fixture = new ContractFixture ("aifc.ima4." + fver, ".aif", () => AifcIma4 (channels, packets, rate, fver));
		Assert.AreEqual (fver == "missing" ? 0 : 1, Bytes.Count (fixture.Bytes, TestBuilders.Aiff.FormatVersionChunk ()));

		var (file, _) = fixture.Open (ReadEntry.Named (entryName));

		using (file)
			AssertIma4 (file, channels, packets, rate, seconds, kbps);
	}

	// 34 bytes hold 64 sample frames of one channel, so a second is rate * channels * 34 * 8 / 64 bits: at 44100 Hz,
	// 187425 bits a channel, cut to whole kbps. The count is in packets up to the field's limit: 4294967295 * 64 / 44100
	// = 6233059.113 s (72 days), which a 32-bit product would wrap.
	[TestMethod]
	[DataRow (1, 187)]
	[DataRow (2, 374)]
	[DataRow (3, 562)]
	[DataRow (4, 749)]
	[DataRow (5, 937)]
	[DataRow (6, 1124)]
	[DataRow (7, 1311)]
	[DataRow (8, 1499)]
	public void TryParse_Ima4_BitrateForEachChannelCount_AndTheLargestPacketCount (int channels, int kbps)
	{
		var comm = TestBuilders.Aiff.AifcCommChunk (channels, uint.MaxValue, 4, 44100, "ima4", "");

		Assert.IsTrue (AiffAudioProperties.TryParse (new BinaryData (comm.AsSpan (8).ToArray ()), out var props));

		Assert.AreEqual (kbps, props!.Bitrate);
		Assert.AreEqual (channels, props.Channels);
		Assert.AreEqual (uint.MaxValue, props.SampleFrames);
		Assert.AreEqual (6233059.113, props.Duration.TotalSeconds, 0.001);
	}

	// An AIFF form's COMM ends at the sample rate: bytes after it are not an AIFF-C compression type. The fixture is
	// malformed by design (an AIFF-C COMM in a FORM AIFF, with no FVER, as an AIFF form has none): the count is frames,
	// and the bit rate is rate * channels * the 4-bit sample size (352800 and 32000 bits a second).
	[TestMethod]
	[DynamicData (nameof (Ima4Rows))]
	public void Read_AiffWithACompressionFieldInComm_CountsFrames (string entryName, int channels, uint frames, int rate, double seconds, int kbps)
	{
		var fixture = new ContractFixture ("aiff.ima4", ".aif", () => TestBuilders.Aiff.Form ("AIFF",
			TestBuilders.Aiff.AifcCommChunk (channels, frames, 4, rate, "ima4", ""),
			TestBuilders.Aiff.SsndChunk (64)));

		var (file, _) = fixture.Open (ReadEntry.Named (entryName));

		using (file) {
			Assert.AreEqual ("AIFF", ((AiffFile)file).FormType);
			Assert.AreEqual ((double)frames / rate, file.AudioProperties!.Duration.TotalSeconds, 0.001);
			Assert.AreNotEqual (seconds, file.AudioProperties.Duration.TotalSeconds, 0.5);
			Assert.AreEqual (rate * channels * 4 / 1000, file.AudioProperties.Bitrate);
			Assert.AreNotEqual (kbps, file.AudioProperties.Bitrate);
			Assert.AreEqual ("AIFF", file.AudioProperties.Codec);
			Assert.IsNull (((AiffFile)file).Properties!.CompressionType);
			Assert.IsNull (((AiffFile)file).Properties!.CompressionName);
			Assert.AreEqual (frames, ((AiffFile)file).Properties!.SampleFrames);
		}
	}
}
