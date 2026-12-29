// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Aiff;
using TagLibSharp2.Core;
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

	public static IEnumerable<object[]> Ima4Rows () =>
		from entry in ReadEntry.All
		from row in new[] {
			// COMM counts, rate and ffprobe's duration and bit rate for `ffmpeg -c:a adpcm_ima_qt` files (#332). For the
			// stereo file MediaInfo 26.12 reads the same 3.001 s, and ExifTool 13.71 0.047 s (packets as frames).
			(Channels: 2, Packets: 2068u, Rate: 44100, Seconds: 3.001179, Kbps: 374),
			(Channels: 1, Packets: 163u, Rate: 8000, Seconds: 1.304, Kbps: 34),
		}
		select new object[] { entry.Name, row.Channels, row.Packets, row.Rate, row.Seconds, row.Kbps };

	[TestMethod]
	[DynamicData (nameof (Ima4Rows))]
	public void Read_AifcIma4_CountsPacketsOf64Frames (string entryName, int channels, uint packets, int rate, double seconds, int kbps)
	{
		var fixture = new ContractFixture ("aifc.ima4", ".aif", () => TestBuilders.Aiff.Form ("AIFC",
			TestBuilders.Aiff.AifcCommChunk (channels, packets, 4, rate, "ima4", ""),
			TestBuilders.Aiff.SsndChunk ((int)packets * 34 * channels)));

		var (file, _) = fixture.Open (ReadEntry.Named (entryName));

		using (file) {
			Assert.AreEqual (seconds, file.AudioProperties!.Duration.TotalSeconds, 0.001);
			Assert.AreEqual (kbps, file.AudioProperties.Bitrate);
			Assert.AreEqual (packets, ((AiffFile)file).Properties!.SampleFrames);
		}
	}

	// An AIFF form's COMM ends at the sample rate: bytes after it are not an AIFF-C compression type.
	[TestMethod]
	[DynamicData (nameof (Ima4Rows))]
	public void Read_AiffWithACompressionFieldInComm_CountsFrames (string entryName, int channels, uint frames, int rate, double seconds, int kbps)
	{
		var fixture = new ContractFixture ("aiff.ima4", ".aif", () => TestBuilders.Aiff.Form ("AIFF",
			TestBuilders.Aiff.AifcCommChunk (channels, frames, 4, rate, "ima4", ""),
			TestBuilders.Aiff.SsndChunk (64)));

		var (file, _) = fixture.Open (ReadEntry.Named (entryName));

		using (file) {
			Assert.AreEqual ((double)frames / rate, file.AudioProperties!.Duration.TotalSeconds, 0.001);
			Assert.IsNull (((AiffFile)file).Properties!.CompressionType);
		}
	}
}
