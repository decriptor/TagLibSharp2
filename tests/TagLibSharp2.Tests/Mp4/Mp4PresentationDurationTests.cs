// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Mp4;
using TagLibSharp2.Tests.Kit;
using TagLibSharp2.Tests.Kit.Builders;

namespace TagLibSharp2.Tests.Mp4;

/// <summary>
/// Duration is the tkhd / edit-list presentation, not the mdhd media duration that includes encoder priming
/// (ISO/IEC 14496-12 §8.3.2, §8.6.6).
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Mp4")]
public sealed class Mp4PresentationDurationTests
{
	[TestMethod]
	public void EditList_Duration_IsThePresentationNotTheMedia ()
	{
		// ffmpeg 9.1 `-f lavfi -i sine=duration=10 -c:a aac plain.m4a`:
		// mvhd timescale 44100 duration 441000, tkhd duration 441000, mdhd timescale 44100 duration 442368,
		// elst one entry segment_duration 441000 media_time 1024.
		// 441000/44100 = 10 s presentation; 442368/44100 = 10.030340 s of media, which includes the 1024-sample priming.
		// ffprobe 9.1 reported duration 10.000000.
		// The synthetic file uses the same ratios with a 1000 Hz movie clock: presentation 10000/1000 = 10 s,
		// media 442368/44100, elst segment 10000 and media_time 1024.
		var file = Mp4LayoutBuilder.PresentationEdit (1000, 10000, 44100, 442368, 1024);

		var read = Mp4File.Read (file).File!.Properties;
		var parsed = Mp4AudioPropertiesParser.Parse (file);

		Assert.AreEqual (10.0, read.Duration.TotalSeconds, 0.0005);
		Assert.AreEqual (10.0, parsed.Duration.TotalSeconds, 0.0005);
	}

	// The audio stream's duration: ffprobe 9.1 `-select_streams a:0 -show_entries stream=duration`, tolerance 1 ms.
	// apple_tags.m4a and SBRtestStereoAot29Sig0.mp4 have an edit list: ffprobe's stream duration and MediaInfo 26.10's
	// audio duration are both the tkhd duration (36.178 s and 33.684 s); the format durations (36.192 s, mvhd) and
	// mdhd (33.855 s) are longer. sample.m4a and Horrible Theme have none: ffprobe gives mdhd (5.255351 s); MediaInfo
	// gives tkhd for sample.m4a (5.253 s), 2 ms shorter, so a file without an edit list follows ffprobe.
	[TestMethod]
	[DataRow ("taglib-samples/sample.m4a", 5.255351)]
	[DataRow ("taglib-samples/apple_tags.m4a", 36.178344)]
	[DataRow ("library/m4a/01 Horrible Theme.m4a", 9.914921)]
	[DataRow ("ybrid/aac/fraunhofer/SBRtestStereoAot29Sig0.mp4", 33.683515)]
	[DataRow ("generated-covers/qt-artwork.mov", 5.230680)]
	public void Corpus_Duration_MatchesFfprobeWithinAMillisecond (string sample, double seconds)
	{
		var path = Corpus.Sample (sample);

		var read = Mp4File.Read (File.ReadAllBytes (path)).File!.Properties;

		Assert.AreEqual (seconds, read.Duration.TotalSeconds, 0.001, sample);
	}
}
