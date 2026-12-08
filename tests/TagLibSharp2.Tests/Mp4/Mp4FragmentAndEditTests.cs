// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Mp4;
using TagLibSharp2.Tests.Kit.Builders;

namespace TagLibSharp2.Tests.Mp4;

/// <summary>
/// A fragmented file with no mehd takes its duration from the fragments (ISO/IEC 14496-12 §8.8.2).
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Mp4")]
public sealed class Mp4FragmentAndEditTests
{
	[TestMethod]
	public void HybridFragments_Bitrate_CoversTheWholeFile ()
	{
		// 50 samples of 960 ticks at 48000 Hz = 1 s in moov; 4 fragments of 50 samples = 4 s.
		// No mehd, so the duration is 1 + 4 = 5 s (ISO/IEC 14496-12 §8.8.2).
		// Bytes = (50 + 200) * 100 = 25000. 25000 * 8 / 5 = 40000 bps = 40 kbps.
		// ffmpeg 9.1 `-f lavfi -i sine=duration=10 -c:a aac -b:a 128k -movflags frag_keyframe -frag_duration 2000000`
		// wrote moov mvhd/mdhd duration 89088 at timescale 44100 (2.020 s), stsz sample_count 87, four moof boxes
		// and no mehd. ffprobe 9.1 `-show_entries format=duration,bit_rate:stream=bit_rate` reported duration
		// 10.023220 and format bit_rate 129826 (stream bit_rate 127056).
		var file = Mp4LayoutBuilder.HybridFragmented (48000, 960, 50, 100, 4, 50);

		var read = Mp4File.Read (file).File!.Properties;
		var parsed = Mp4AudioPropertiesParser.Parse (file);

		Assert.AreEqual (40, read.Bitrate);
		Assert.AreEqual (40, parsed.Bitrate);
	}

	// The last chapter ends where the presentation does. Here mvhd names the 1 s in moov and the fragments add 4 s
	// (ISO/IEC 14496-12 §8.8.2, no mehd), so the presentation, and the last chapter, end at 5 s, not at mvhd's 1 s.
	[TestMethod]
	public void HybridFragments_LastChapter_EndsWithTheWholePresentation ()
	{
		var file = Mp4File.Read (Mp4LayoutBuilder.HybridFragmented (48000, 960, 50, 100, 4, 50)).File!;

		file.Chapters = [new Mp4Chapter (TimeSpan.Zero, "Intro"), new Mp4Chapter (TimeSpan.FromSeconds (3), "Part 2")];

		Assert.AreEqual (TimeSpan.FromSeconds (5), file.Chapters[^1].EndTime);
	}

	// A muxed file whose video runs past its audio: 1 s of each in moov, then 4 fragments of 1 s of audio and 2 s of
	// video, so the audio lasts 5 s and the video 9 s. The presentation, and the last chapter, end with the video, as
	// ffprobe's format duration does on such an ffmpeg file (10 s video, 5 s audio: format 10.023 s).
	[TestMethod]
	public void MuxedFragments_LastChapter_EndsWithTheLongerVideo ()
	{
		var file = Mp4File.Read (Mp4LayoutBuilder.MuxedFragmented (48000, 960, 50, 100, 4, 50, 100)).File!;

		file.Chapters = [new Mp4Chapter (TimeSpan.Zero, "Intro"), new Mp4Chapter (TimeSpan.FromSeconds (3), "Part 2")];

		Assert.AreEqual (TimeSpan.FromSeconds (5), file.Properties.Duration, "audio");
		Assert.AreEqual (TimeSpan.FromSeconds (9), file.VideoProperties?.Duration, "video");
		Assert.AreEqual (TimeSpan.FromSeconds (9), file.Chapters[^1].EndTime, "last chapter");
	}

	[TestMethod]
	public void HybridFragments_Duration_CoversTheWholeFile ()
	{
		// Same file: 1 s of samples in moov plus 4 s in fragments, no mehd, so 5 s (ISO/IEC 14496-12 §8.8.2);
		// ffprobe 9.1 reads the real ffmpeg file as 10.023220 s where its moov alone says 2.020 s.
		var file = Mp4LayoutBuilder.HybridFragmented (48000, 960, 50, 100, 4, 50);

		var read = Mp4File.Read (file).File!.Properties;
		var parsed = Mp4AudioPropertiesParser.Parse (file);

		Assert.AreEqual (5.0, read.Duration.TotalSeconds, 0.001);
		Assert.AreEqual (5.0, parsed.Duration.TotalSeconds, 0.001);
	}

	// Movie fragments need mvex: it is what tells a reader to scan them (ISO/IEC 14496-12 §8.8.1). ffprobe 9.1 refuses
	// an ffmpeg fragmented file whose mvex is renamed ("trun track id unknown, no tfhd was found"), so both reads take
	// the moov's own samples: 1 s and (50 * 100) * 8 / 1 = 40000 bps, as for a file with no fragments.
	[TestMethod]
	public void FragmentsWithoutMvex_BothReads_TakeOnlyTheMoovSamples ()
	{
		var file = Mp4LayoutBuilder.HybridFragmented (48000, 960, 50, 100, 4, 50);
		var mvex = file.AsSpan ().IndexOf ("mvex"u8);
		"free"u8.CopyTo (file.AsSpan (mvex));

		var read = Mp4File.Read (file).File!.Properties;
		var parsed = Mp4AudioPropertiesParser.Parse (file);

		Assert.AreEqual (1.0, read.Duration.TotalSeconds, 0.001);
		Assert.AreEqual (1.0, parsed.Duration.TotalSeconds, 0.001);
	}

	// Each part fits a TimeSpan (6e11 s; TimeSpan holds about 9.2e11 s), but their sum does not. A duration a TimeSpan
	// cannot hold reads as unknown (Durations.FromSeconds), and a read never throws on what a file states.
	[TestMethod]
	public void HybridFragments_WhoseSumPassesTimeSpan_ReadAsUnknownDuration ()
	{
		var file = Mp4LayoutBuilder.HybridFragmented (1, 3_000_000_000, 200, 1, 1, 200);

		var result = Mp4File.Read (file);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (TimeSpan.Zero, result.File!.Properties.Duration);
	}

	// A fragmented file with only video: its duration is the video track's, moov samples plus fragments, as ffprobe's
	// format duration is (ffmpeg 9.1 libx264 -movflags frag_keyframe: 10 s where mvhd says 2 s; with empty_moov, mvhd
	// says 0). 25 frames a second in a 1000 timescale: 40 ticks a frame.
	[TestMethod]
	[DataRow (50u, 4u, 10.0)]
	[DataRow (0u, 5u, 10.0)]
	public void VideoOnlyFragments_Duration_IsTheVideoTracks (uint moovSamples, uint fragments, double seconds)
	{
		var file = Mp4LayoutBuilder.HybridFragmented (1000, 40, moovSamples, 100, fragments, 50, video: true);

		var read = Mp4File.Read (file).File!;

		Assert.AreEqual (seconds, read.VideoProperties!.Value.Duration.TotalSeconds, 0.001, "video");
		Assert.AreEqual (seconds, read.Properties.Duration.TotalSeconds, 0.001, "file");
	}

	// ffmpeg writes disk with 8 value bytes. With a total of 0, TotalDiscs reads null; writing that null back changes
	// neither the disc nor the total, so the atom keeps its 8 bytes (writing back the value read changes nothing, #136).
	[TestMethod]
	public void FfmpegDiskWithNoTotal_TotalWrittenBack_LeavesTheFileAlone ()
	{
		var original = Mp4LayoutBuilder.FfmpegDiscAndTempo (1, 0, 120);
		var file = Mp4File.Read (original).File!;

		file.Tag!.TotalDiscs = file.Tag.TotalDiscs;

		CollectionAssert.AreEqual (original, file.Render (original).ToArray ());
	}

	// Sample sizes that claim more bytes than the file holds are no measure of the audio. Here the moov's 9 samples of
	// 100 bytes fit the file, but with the fragment's 5 more they do not; the bitrate is then what the codec declares
	// (this sample entry declares none, so 0), not the moov's 900 bytes over the whole 14-sample duration.
	[TestMethod]
	public void SampleSizesPastTheFile_FallBackToTheDeclaredBitrate ()
	{
		var file = Mp4LayoutBuilder.HybridFragmented (48000, 960, 9, 100, 1, 5, mdatBytes: 400);
		Assert.IsGreaterThan (900, file.Length, "the moov samples fit");
		Assert.IsLessThan (1400, file.Length, "the moov and fragment samples do not");

		Assert.AreEqual (0, Mp4File.Read (file).File!.Properties.Bitrate);
	}

	// An edit list with no entries maps the media one to one (ISO/IEC 14496-12 §8.6.6: an empty list is the implicit
	// mapping of the whole media), so the track lasts its media duration, 12 s in mdhd, not the 10 s presentation that
	// tkhd and mvhd give. The ffmpeg layout's edit list has its entry count (byte 4 of the elst body) set to 0 here.
	[TestMethod]
	public void EmptyEditList_Duration_IsTheMedia ()
	{
		var file = Mp4LayoutBuilder.PresentationEdit (1000, 10_000, 1000, 12_000, 0);
		var elst = file.AsSpan ().IndexOf ("elst"u8);
		System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian (file.AsSpan (elst + 4 + 4), 0);

		Assert.AreEqual (12.0, Mp4File.Read (file).File!.Properties.Duration.TotalSeconds, 0.001);
	}
}
