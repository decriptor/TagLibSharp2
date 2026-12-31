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

		Assert.AreEqual (10.0, read.Duration.TotalSeconds, 0.0005);
	}

	// A version 1 tkhd holds 64-bit times, so its duration follows two 8-byte times, the track ID and a reserved word:
	// 28 bytes into the box body, where a version 0 tkhd has it at 20 (ISO/IEC 14496-12 §8.3.2.2). The movie's clock is
	// 1,000,000,000 Hz and the track lasts 5,000,000,000 units, 5 s, which 32 bits do not hold: its low 32 bits are
	// 705,032,704, 0.705 s. The one edit lasts as long. The movie lasts 6,000,000,000 units, 6 s, the media is
	// 442368/44100 = 10.03 s, and the track ID is 1, so only the whole 64-bit track duration gives 5 s.
	[TestMethod]
	public void EditList_WithAVersion1TrackHeader_DurationIsItsSixtyFourBitDuration ()
	{
		const uint samples = 432;
		var stbl = TestBuilders.Mp4.CreateContainerBox ("stbl", [
			TestBuilders.Mp4.CreateEntryListBox ("stsd", TestBuilders.Mp4.CreateAudioSampleEntry ("mp4a", 44100, 2, [])),
			TestBuilders.Mp4.CreateTimeToSampleBox ((samples, 1024)),
			TestBuilders.Mp4.CreateSampleSizeBox (0, [.. Enumerable.Repeat (1u, (int)samples)]),
			.. Mp4LayoutBuilder.NoChunks ()]);
		var mdia = TestBuilders.Mp4.CreateContainerBox (
			"mdia",
			TestBuilders.Mp4.CreateMdhd (44100, 442368),
			TestBuilders.Mp4.CreateHdlr ("soun"),
			TestBuilders.Mp4.CreateContainerBox ("minf", TestBuilders.Mp4.CreateSmhd (), TestBuilders.Mp4.CreateDinf (), stbl));
		var trak = TestBuilders.Mp4.CreateContainerBox (
			"trak",
			TestBuilders.Mp4.CreateTkhd (1, 5_000_000_000, version: 1, volume: 0x0100),
			TestBuilders.Mp4.CreateContainerBox ("edts", TestBuilders.Mp4.CreateEditListBox64 ((5_000_000_000, 1024))),
			mdia);
		byte[] file = [
			.. TestBuilders.Mp4.CreateFtyp ("isom", 512, "isom", "mp41"),
			.. TestBuilders.Mp4.CreateContainerBox ("moov", TestBuilders.Mp4.CreateMvhd (6_000_000_000, 1_000_000_000, version: 1), trak),
			.. TestBuilders.Mp4.CreateBox ("mdat", new byte[samples])];

		var read = Mp4File.Read (file);

		Assert.IsTrue (read.IsSuccess, read.Error);
		Assert.AreEqual (TimeSpan.FromSeconds (5), read.File!.Properties.Duration);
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
