// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Musepack;
using TagLibSharp2.Tests.Kit;

namespace TagLibSharp2.Tests.Musepack;

/// <summary>
/// Real Musepack files read against what other readers report for them. The files are the TagLib# test samples
/// (<see cref="Corpus"/>), used as inputs only; without them the tests are inconclusive.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Musepack")]
public sealed class MusepackRealFileTests
{
	// The duration is the sample count over 44,100 Hz, in whole ticks of 100 ns. The bit rate is a whole number of
	// kb/s: the whole number on either side of the readers' value.
	//
	// sample.mpc (SV7): 201 frames of 1,152 samples, 231,552 samples, 5.2506122 s. ExifTool 13.71: TotalFrames 201,
	// SampleRate 44100. ffprobe 9.1: musepack7, channels 2, duration 5.250612. MediaInfo 26.12: SamplingCount 231552,
	// StreamSize 60244 bytes, which over that time is 91.8 kb/s.
	//
	// sample_v8.mpc (SV8): 230,737 samples, 5.2321315 s. MediaInfo 26.12: SamplingCount 230737, 5 s 232 ms, BitRate 131530.
	// ffprobe 9.1: musepack8, sample_rate 44100, channels 2; it reports 5.015510 s, the 192 whole frames it counts.
	[TestMethod]
	[DataRow ("taglib-samples/sample.mpc", false, 7, 231_552, 91, "MPC title")]
	[DataRow ("taglib-samples/sample.mpc", true, 7, 231_552, 91, "MPC title")]
	[DataRow ("taglib-samples/sample_v8.mpc", false, 8, 230_737, 131, "Mpc Title")]
	[DataRow ("taglib-samples/sample_v8.mpc", true, 8, 230_737, 131, "Mpc Title")]
	public void Read_SampleFile_ReportsWhatTheReadersReport (string sample, bool fromPath, int version, long samples, int bitrate, string title)
	{
		var path = Corpus.Sample (sample);
		var file = fromPath ? MediaFile.Read (path).GetFileAs<MusepackFile> ()! : MusepackFile.Read (File.ReadAllBytes (path)).File!;

		Assert.AreEqual (version, file.StreamVersion);
		var audio = file.Properties;
		Assert.AreEqual (TimeSpan.FromTicks (samples * TimeSpan.TicksPerSecond / 44100), audio.Duration);
		Assert.AreEqual (44100, audio.SampleRate);
		Assert.AreEqual (2, audio.Channels);
		Assert.IsTrue (audio.Bitrate == bitrate || audio.Bitrate == bitrate + 1, $"{audio.Bitrate} kb/s");
		Assert.AreEqual (title, file.ApeTag!.Title);
	}
}
