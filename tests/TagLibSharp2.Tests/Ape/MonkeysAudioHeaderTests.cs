// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using TagLibSharp2.Ape;

namespace TagLibSharp2.Tests.Ape;

/// <summary>
/// What a Monkey's Audio header says about its audio. The fixtures are built from the header layout the format
/// documents (new format, 3.98 and later: the 52-byte descriptor, then compression level, format flags, blocks per
/// frame, final frame blocks, total frames, bits per sample, channels and sample rate; old format: compression level,
/// format flags, channels, sample rate, header bytes, terminating bytes, total frames and final frame blocks), by
/// <see cref="TestBuilders.MonkeysAudio"/>.
/// Every expected value is what outside readers report for the same bytes: ffprobe 9.1 (<c>sample_rate</c>,
/// <c>channels</c>, <c>bits_per_raw_sample</c>, <c>duration_ts</c>, which is the sample count), ExifTool 13.71 (the
/// <c>MAC</c> group: CompressionLevel, BlocksPerFrame, FinalFrameBlocks, TotalFrames) and MediaInfo 26.12 where
/// ffprobe refuses the file. The readers ran on these bytes when the tests were written; the tests do not run them.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("MonkeysAudio")]
public class MonkeysAudioHeaderTests
{
	/// <summary>
	/// New-format headers whose fields all differ from one another, so a field read from another's place fails. The
	/// sample count is (total frames - 1) x blocks per frame + final frame blocks: ffprobe's <c>duration_ts</c> for rows
	/// 1, 2, 4 and 5; ffprobe reads no more than two channels, and MediaInfo reports row 3 as 6 channels, 24 bits, 96000 Hz
	/// and 1536 ms, which is 147457 samples. Row 2 is version 3.98, the first with a descriptor. Row 5 has more frames
	/// than one byte counts (299 x 9216 + 2500 = 2758084).
	/// </summary>
	[TestMethod]
	[DataRow (3990, 44100, 2, 16, 2000, 73728u, 4410u, 100u, 7303482L)]
	[DataRow (3980, 48000, 1, 24, 4000, 294912u, 1234u, 7u, 1770706L)]
	[DataRow (3990, 96000, 6, 24, 1000, 73728u, 1u, 3u, 147457L)]
	[DataRow (3990, 32000, 1, 8, 5000, 1179648u, 500u, 2u, 1180148L)]
	[DataRow (3990, 22050, 2, 16, 3000, 9216u, 2500u, 300u, 2758084L)]
	public void NewFormat_ReadsTheHeaderFieldsAndTheSampleCount (
		int version, int sampleRate, int channels, int bitsPerSample, int compressionLevel,
		uint blocksPerFrame, uint finalFrameBlocks, uint totalFrames, long samples)
	{
		var data = NewFormatWithSeekTable (version, sampleRate, channels, bitsPerSample, compressionLevel, blocksPerFrame, finalFrameBlocks, totalFrames);

		var result = MonkeysAudioFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		var file = result.File!;
		Assert.AreEqual (version, file.Version);
		Assert.AreEqual (sampleRate, file.SampleRate);
		Assert.AreEqual (channels, file.Channels);
		Assert.AreEqual (bitsPerSample, file.BitsPerSample);
		Assert.AreEqual (compressionLevel, file.CompressionLevel);
		Assert.AreEqual (blocksPerFrame, file.BlocksPerFrame);
		Assert.AreEqual (finalFrameBlocks, file.FinalFrameBlocks);
		Assert.AreEqual (totalFrames, file.TotalFrames);
		Assert.AreEqual (sampleRate, file.Properties.SampleRate);
		Assert.AreEqual (channels, file.Properties.Channels);
		Assert.AreEqual (bitsPerSample, file.Properties.BitsPerSample);
		Assert.AreEqual (samples / (double)sampleRate, file.Properties.Duration.TotalSeconds, SecondsTolerance);
	}

	/// <summary>
	/// An old-format header (3.97) with no default in it: ffprobe reads 48000 Hz, 1 channel, 16 bits and
	/// <c>duration_ts</c> 590824 (2 x 294912 + 1000), and ExifTool reads CompressionLevel 3000, TotalFrames 3 and
	/// FinalFrameBlocks 1000.
	/// </summary>
	[TestMethod]
	public void OldFormat_ReadsTheHeaderFieldsAndTheSampleCount ()
	{
		var data = TestBuilders.MonkeysAudio.CreateOldFormat (
			version: 3970, sampleRate: 48000, channels: 1, compressionLevel: 3000, totalFrames: 3, finalFrameBlocks: 1000,
			formatFlags: 0, writeBitsPerSample: false, trailingBytes: 4000);

		var result = MonkeysAudioFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		var file = result.File!;
		Assert.AreEqual (3970, file.Version);
		Assert.AreEqual (48000, file.SampleRate);
		Assert.AreEqual (1, file.Channels);
		Assert.AreEqual (16, file.BitsPerSample);
		Assert.AreEqual (3000, file.CompressionLevel);
		Assert.AreEqual (3u, file.TotalFrames);
		Assert.AreEqual (1000u, file.FinalFrameBlocks);
		Assert.AreEqual (590824 / 48000.0, file.Properties.Duration.TotalSeconds, SecondsTolerance);
	}

	/// <summary>
	/// An old-format header holds no bits per sample: the format flags say 8 bits (0x0001) or 24 bits (0x0008), and
	/// anything else is 16. Each row is ffprobe's <c>bits_per_raw_sample</c> for a 3.94 header with these flags; with
	/// both bits set it reads 8.
	/// </summary>
	[TestMethod]
	[DataRow (0x0000, 16)]
	[DataRow (0x0001, 8)]
	[DataRow (0x0008, 24)]
	[DataRow (0x0009, 8)]
	[DataRow (0x0002, 16)]
	public void OldFormat_BitsPerSampleComesFromTheFormatFlags (int formatFlags, int bitsPerSample)
	{
		var data = TestBuilders.MonkeysAudio.CreateOldFormat (
			version: 3940, totalFrames: 2, finalFrameBlocks: 44100,
			formatFlags: (ushort)formatFlags, writeBitsPerSample: false, trailingBytes: 4000);

		var result = MonkeysAudioFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (bitsPerSample, result.File!.BitsPerSample);
		Assert.AreEqual (bitsPerSample, result.File.Properties.BitsPerSample);
	}

	/// <summary>
	/// An old-format header holds no blocks per frame: it follows from the version and the compression level. Each row
	/// is a 44100 Hz header of 2 frames whose final frame holds 44100 blocks, so the sample count is the blocks per
	/// frame plus 44100: ffprobe's <c>duration_ts</c> (53316, 117828 or 339012). ffprobe reads no version before 3.80;
	/// MediaInfo reports the 3.79 row as 1208 ms, which is 53316 samples.
	/// </summary>
	[TestMethod]
	[DataRow (3790, 2000, 9216u, 53316L)]
	[DataRow (3800, 2000, 9216u, 53316L)]
	[DataRow (3800, 4000, 73728u, 117828L)]
	[DataRow (3880, 2000, 9216u, 53316L)]
	[DataRow (3880, 4000, 73728u, 117828L)]
	[DataRow (3890, 3000, 9216u, 53316L)]
	[DataRow (3900, 1000, 73728u, 117828L)]
	[DataRow (3910, 2000, 73728u, 117828L)]
	[DataRow (3940, 5000, 73728u, 117828L)]
	[DataRow (3950, 2000, 294912u, 339012L)]
	[DataRow (3970, 2000, 294912u, 339012L)]
	public void OldFormat_BlocksPerFrameFollowsTheVersionAndTheCompressionLevel (int version, int compressionLevel, uint blocksPerFrame, long samples)
	{
		var data = TestBuilders.MonkeysAudio.CreateOldFormat (
			version: version, compressionLevel: compressionLevel, totalFrames: 2, finalFrameBlocks: 44100,
			formatFlags: 0, writeBitsPerSample: false, trailingBytes: 4000);

		var result = MonkeysAudioFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (blocksPerFrame, result.File!.BlocksPerFrame);
		Assert.AreEqual (samples / 44100.0, result.File.Properties.Duration.TotalSeconds, SecondsTolerance);
	}

	/// <summary>
	/// The bitrate is that of the frame data alone, over the time it plays. The descriptor of this file says where the
	/// frames are: after the 52-byte descriptor and the 24-byte header come a 400-byte seek table and 44 bytes of WAV
	/// header, then 16124 bytes of frames, then 2000 bytes of terminating data; an 83-byte APEv2 tag follows. The file
	/// is one frame at 44100 Hz, so its final frame blocks are its samples.
	/// <para>
	/// 44100 blocks play for 1 s: 16124 x 8 / 1 = 128992 bits per second, 128 kbps in whole kilobits. Counting any
	/// other part of the file as audio gives another number: the WAV header (16168 bytes) 129, the seek table (16524)
	/// 132, the terminating data (18124) 144, the tag (16207) 129, the descriptor and header (16200) 129.
	/// </para>
	/// <para>
	/// 22050 blocks play for 0.5 s: 16124 x 8 / 0.5 = 257984 bits per second, 257 kbps. Not dividing by the duration
	/// gives 128; the WAV header (16168 x 16 = 258688) 258, the seek table (16524 x 16 = 264384) 264, the terminating
	/// data (18124 x 16 = 289984) 289, the tag (16207 x 16 = 259312) 259, the descriptor and header (16200 x 16 =
	/// 259200) 259.
	/// </para>
	/// </summary>
	[TestMethod]
	[DataRow (44100u, 1.0, 128)]
	[DataRow (22050u, 0.5, 257)]
	public void NewFormat_BitrateIsTheFrameDataOverTheDuration (uint finalFrameBlocks, double seconds, int kbps)
	{
		var tag = TestBuilders.Ape.CreateTag ("Title");
		Assert.HasCount (83, tag, "fixture");
		var audio = TestBuilders.MonkeysAudio.CreateNewFormat (
			version: 3990, sampleRate: 44100, totalFrames: 1, blocksPerFrame: 73728, finalFrameBlocks: finalFrameBlocks,
			seekTableBytes: 400, waveHeaderBytes: 44, frameDataBytes: 16124, terminatingBytes: 2000);
		Assert.HasCount (52 + 24 + 400 + 44 + 16124 + 2000, audio, "fixture");

		var result = MonkeysAudioFile.Read ([.. audio, .. tag]);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (seconds, result.File!.Properties.Duration.TotalSeconds, SecondsTolerance);
		Assert.AreEqual (kbps, result.File.Properties.Bitrate);
	}

	// A duration is a TimeSpan, which counts 100 ns ticks.
	const double SecondsTolerance = 0.0000002;

	/// <summary>
	/// A new-format file whose row of the table above has a seek table of one 32-bit entry per frame (ffprobe refuses
	/// fewer entries than frames) and frame data that fills the rest of 4000 bytes. The descriptor declares both sizes.
	/// </summary>
	static byte[] NewFormatWithSeekTable (
		int version, int sampleRate, int channels, int bitsPerSample, int compressionLevel,
		uint blocksPerFrame, uint finalFrameBlocks, uint totalFrames)
	{
		var data = TestBuilders.MonkeysAudio.CreateNewFormat (
			version, sampleRate, channels, bitsPerSample, totalFrames, compressionLevel, blocksPerFrame, finalFrameBlocks,
			seekTableBytes: totalFrames * 4, frameDataBytes: 4000 - totalFrames * 4);
		Assert.HasCount (52 + 24 + 4000, data, "fixture");
		return data;
	}
}
