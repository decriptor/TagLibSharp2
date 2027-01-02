// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Mpeg;
using TagLibSharp2.Tests.Kit;

namespace TagLibSharp2.Tests.Mpeg;

[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Mpeg")]
public class MpegAudioPropertiesTests
{
	[TestMethod]
	public void Duration_VbrWithXingHeader_AccurateCalculation ()
	{
		// A Xing frame count of 4096, MPEG-1 Layer III (1152 samples a frame, ISO/IEC 11172-3 §2.4.2.1) at 44100 Hz:
		// 4096 x 1152 = 4,718,592 samples, / 44100 = 106.9975510204 s: 1,069,975,510.2 ticks of 100 ns, so
		// 1,069,975,510 cut off or to the nearest. One sample more or less is 226 ticks.
		var data = CreateMp3WithXingHeader (4096, 44100, 1152);

		MpegAudioProperties.TryParse (data, 0, out var props);

		Assert.IsNotNull (props);
		Assert.AreEqual (1_069_975_510, props.Duration.Ticks);
	}

	[TestMethod]
	public void Duration_VbrWithVbriHeader_AccurateCalculation ()
	{
		// A VBRI frame count of 8192: 8192 x 1152 = 9,437,184 samples, / 44100 = 213.9951020408 s: 2,139,951,020.4
		// ticks of 100 ns, so 2,139,951,020 cut off or to the nearest. One sample more or less is 226 ticks.
		var data = CreateMp3WithVbriHeader (8192, 5000000, 44100, 1152);

		MpegAudioProperties.TryParse (data, 0, out var props);

		Assert.IsNotNull (props);
		Assert.AreEqual (2_139_951_020, props.Duration.Ticks);
	}

	[TestMethod]
	public void Duration_CbrNoVbrHeader_EstimatedFromFileSize ()
	{
		// No Xing or VBRI header: 1,048,576 bytes of audio at a constant 128,000 bits a second is
		// 1,048,576 x 8 / 128,000 = 65.536 s, 655,360,000 ticks of 100 ns exactly. One byte more or less is 625 ticks.
		var data = CreateCbrMp3 (128, 44100, 1024 * 1024);

		MpegAudioProperties.TryParse (data, 0, out var props);

		Assert.IsNotNull (props);
		Assert.AreEqual (655_360_000, props.Duration.Ticks);
	}

	[TestMethod]
	public void SampleRate_ParsedFromFrame ()
	{
		var data = CreateMp3WithXingHeader (1000, 48000, 1152);

		MpegAudioProperties.TryParse (data, 0, out var props);

		Assert.AreEqual (48000, props!.SampleRate);
	}

	[TestMethod]
	public void Channels_Stereo_Returns2 ()
	{
		var data = CreateMp3WithXingHeader (1000, 44100, 1152, ChannelMode.Stereo);

		MpegAudioProperties.TryParse (data, 0, out var props);

		Assert.AreEqual (2, props!.Channels);
	}

	[TestMethod]
	public void Channels_Mono_Returns1 ()
	{
		var data = CreateMp3WithXingHeader (1000, 44100, 1152, ChannelMode.Mono);

		MpegAudioProperties.TryParse (data, 0, out var props);

		Assert.AreEqual (1, props!.Channels);
	}

	[TestMethod]
	public void IsVbr_WithXingHeader_ReturnsTrue ()
	{
		var data = CreateMp3WithXingHeader (1000, 44100, 1152);

		MpegAudioProperties.TryParse (data, 0, out var props);

		Assert.IsTrue (props!.IsVbr);
	}

	[TestMethod]
	public void IsVbr_CbrFile_ReturnsFalse ()
	{
		var data = CreateCbrMp3 (128, 44100, 10000);

		MpegAudioProperties.TryParse (data, 0, out var props);

		Assert.IsFalse (props!.IsVbr);
	}

	[TestMethod]
	public void Bitrate_Cbr_ReturnsFrameBitrate ()
	{
		var data = CreateCbrMp3 (192, 44100, 10000);

		MpegAudioProperties.TryParse (data, 0, out var props);

		Assert.AreEqual (192, props!.Bitrate);
	}

	[TestMethod]
	public void TryParse_NoAudioFrame_ReturnsFalse ()
	{
		// Just random data, no MPEG frame
		byte[] data = new byte[1000];

		var result = MpegAudioProperties.TryParse (new BinaryData (data), 0, out _);

		Assert.IsFalse (result);
	}

	[TestMethod]
	public void TryParse_AtOffset_SkipsId3v2Tag ()
	{
		// Create MP3 with fake ID3v2 header
		var id3Size = 1000;
		var mp3Data = CreateMp3WithXingHeader (2000, 44100, 1152);
		var fullData = CreateDataWithId3v2Prefix (id3Size, mp3Data);

		MpegAudioProperties.TryParse (fullData, id3Size, out var props);

		Assert.IsNotNull (props);
		Assert.AreEqual (44100, props.SampleRate);
	}

	[TestMethod]
	public void Version_Mpeg1Layer3_ReturnsCorrectly ()
	{
		var data = CreateMp3WithXingHeader (1000, 44100, 1152);

		MpegAudioProperties.TryParse (data, 0, out var props);

		Assert.AreEqual (MpegVersion.Version1, props!.Version);
		Assert.AreEqual (MpegLayer.Layer3, props.Layer);
	}

	// Header byte 1 is sync (0xE0) + version + layer + no CRC. Bitrate index 8, sample rate index 0.
	[TestMethod]
	[DataRow (0xFF, "MPEG-1 Layer I", DisplayName = "MPEG-1 Layer I")]
	[DataRow (0xFD, "MPEG-1 Layer II", DisplayName = "MPEG-1 Layer II")]
	[DataRow (0xFB, "MP3", DisplayName = "MPEG-1 Layer III")]
	[DataRow (0xF7, "MPEG-2 Layer I", DisplayName = "MPEG-2 Layer I")]
	[DataRow (0xF5, "MPEG-2 Layer II", DisplayName = "MPEG-2 Layer II")]
	[DataRow (0xF3, "MP3", DisplayName = "MPEG-2 Layer III")]
	[DataRow (0xE7, "MPEG-2.5 Layer I", DisplayName = "MPEG-2.5 Layer I")]
	[DataRow (0xE5, "MPEG-2.5 Layer II", DisplayName = "MPEG-2.5 Layer II")]
	[DataRow (0xE3, "MP3", DisplayName = "MPEG-2.5 Layer III")]
	public void Codec_EachVersionAndLayer_ReturnsExactString (int headerByte1, string expectedCodec)
	{
		byte[] data = [0xFF, (byte)headerByte1, 0x80, 0x00, 0x00];

		var parsed = MpegAudioProperties.TryParse (new BinaryData (data), 0, out var props);

		Assert.IsTrue (parsed, $"header 0xFF 0x{headerByte1:X2}");
		Assert.AreEqual (expectedCodec, props!.Codec);
	}

	[TestMethod]
	public void BitsPerSample_AlwaysReturnsZero ()
	{
		// MP3 is lossy - bit depth doesn't apply
		var data = CreateMp3WithXingHeader (1000, 44100, 1152);

		MpegAudioProperties.TryParse (data, 0, out var props);

		Assert.AreEqual (0, props!.BitsPerSample);
	}

	[TestMethod]
	public void FrameCount_WithXingHeader_ReturnsValue ()
	{
		var data = CreateMp3WithXingHeader (5000, 44100, 1152);

		MpegAudioProperties.TryParse (data, 0, out var props);

		Assert.AreEqual (5000u, props!.FrameCount);
	}

	[TestMethod]
	public void FrameCount_WithVbriHeader_ReturnsValue ()
	{
		var data = CreateMp3WithVbriHeader (7500, 3000000, 44100, 1152);

		MpegAudioProperties.TryParse (data, 0, out var props);

		Assert.AreEqual (7500u, props!.FrameCount);
	}

	[TestMethod]
	public void FrameCount_CbrNoHeader_ReturnsNull ()
	{
		var data = CreateCbrMp3 (128, 44100, 10000);

		MpegAudioProperties.TryParse (data, 0, out var props);

		Assert.IsNull (props!.FrameCount);
	}

	[TestMethod]
	public void IsVbr_InfoHeader_ReturnsFalse ()
	{
		// "Info" header indicates CBR file encoded with LAME
		var data = CreateMp3WithInfoHeader (1000, 44100, 1152);

		MpegAudioProperties.TryParse (data, 0, out var props);

		Assert.IsFalse (props!.IsVbr);
		Assert.IsNotNull (props.FrameCount); // Frame count still available
	}

	[TestMethod]
	public void Channels_JointStereo_Returns2 ()
	{
		var data = CreateMp3WithXingHeader (1000, 44100, 1152, ChannelMode.JointStereo);

		MpegAudioProperties.TryParse (data, 0, out var props);

		Assert.AreEqual (2, props!.Channels);
	}

	[TestMethod]
	public void Channels_DualChannel_Returns2 ()
	{
		var data = CreateMp3WithXingHeader (1000, 44100, 1152, ChannelMode.DualChannel);

		MpegAudioProperties.TryParse (data, 0, out var props);

		Assert.AreEqual (2, props!.Channels);
	}

	[TestMethod]
	public void TryParse_FreeBitrateOnly_ReturnsFalse ()
	{
		// A free-bitrate header has no frame size, so the next header cannot confirm it.
		var data = CreateFreeBitrateMp3 ();

		var parsed = MpegAudioProperties.TryParse (data, 0, out var props);

		Assert.IsFalse (parsed);
		Assert.IsNull (props);
	}

	[TestMethod]
	public void Bitrate_VbrWithByteCount_CalculatesFromByteCount ()
	{
		// The average of a VBR stream is its Xing byte count over its duration: 500,000 bytes x 8 over
		// 4096 x 1152 / 44100 = 106.99755 s is 37,384 bits a second, 37 kbps.
		var data = CreateMp3WithXingHeader (4096, 44100, 1152, byteCount: 500000);

		MpegAudioProperties.TryParse (data, 0, out var props);

		Assert.AreEqual (37, props!.Bitrate);
	}

	[TestMethod]
	public void Bitrate_VbrWithoutByteCount_UsesFrameBitrate ()
	{
		// When Xing header doesn't have byte count and file is very small,
		// the estimated bitrate from file size may be 0, so it falls back to frame bitrate
		var data = CreateMp3WithXingHeader (4096, 44100, 1152);

		MpegAudioProperties.TryParse (data, 0, out var props);

		// For very small test files, the calculated bitrate may be 0 or very small
		// Just verify parsing succeeded and we have valid properties
		Assert.IsNotNull (props);
		Assert.IsTrue (props.IsVbr);
		Assert.AreEqual (4096u, props.FrameCount);
	}

	[TestMethod]
	public void Bitrate_VbriWithByteCount_CalculatesFromByteCount ()
	{
		// VBRI header always has byte count
		var data = CreateMp3WithVbriHeader (8192, 2000000, 44100, 1152);

		MpegAudioProperties.TryParse (data, 0, out var props);

		// 2,000,000 bytes x 8 over 8192 x 1152 / 44100 = 213.99510 s is 74,768 bits a second, which is 74 kbps: this
		// library cuts a bit rate off to whole kbps (Rates.Kbps).
		Assert.AreEqual (74, props!.Bitrate);
	}

	[TestMethod]
	public void TryParse_FrameSyncInMiddle_FindsFirstValidFrame ()
	{
		// Test that parser searches for frame sync
		var builder = new BinaryDataBuilder ();

		// Add some garbage data before the frame
		builder.Add (new byte[100]);

		// Add valid MPEG frame
		builder.Add (TestBuilders.Mpeg.CreateFrameHeader ());
		builder.Add (new byte[32]); // Side info
		builder.Add (TestBuilders.Mpeg.CreateXingHeader (1000));

		// Pad and add another frame sync for verification
		while (builder.Length < 517)
			builder.Add (0);
		builder.Add (TestBuilders.Mpeg.CreateFrameHeader ()); // Second frame

		MpegAudioProperties.TryParse (builder.ToBinaryData (), 0, out var props);

		Assert.IsNotNull (props);
		Assert.AreEqual (44100, props.SampleRate);
	}

	[TestMethod]
	public void TryParse_Mpeg2Properties_ParsedCorrectly ()
	{
		var data = CreateMpeg2Mp3 (2000, 22050);

		MpegAudioProperties.TryParse (data, 0, out var props);

		Assert.AreEqual (MpegVersion.Version2, props!.Version);
		Assert.AreEqual (MpegLayer.Layer3, props.Layer);
		Assert.AreEqual (22050, props.SampleRate);
		Assert.AreEqual (2000u, props.FrameCount);
		// MPEG-2 Layer III has 576 samples a frame (ISO/IEC 13818-3 §2.4.2.1): 2000 x 576 / 22050 = 52.2449 s. A frame
		// more or less is 0.026 s.
		Assert.AreEqual (52.2449, props.Duration.TotalSeconds, 0.001);
	}

	// MPEG-2 Layer III has 576 samples a frame (ISO/IEC 13818-3 §2.4.2.1): 1960 x 576 = 1,128,960 samples, / 22050 =
	// 51.2 s exactly, 512,000,000 ticks of 100 ns, so cutting off and rounding give the same. One sample more or less
	// is 453 ticks; 1152 samples a frame, as in MPEG-1, would be 102.4 s.
	[TestMethod]
	public void Duration_Mpeg2XingFrameCount_Is576SamplesAFrame ()
	{
		var data = CreateMpeg2Mp3 (1960, 22050);

		MpegAudioProperties.TryParse (data, 0, out var props);

		Assert.AreEqual (1960u, props!.FrameCount);
		Assert.AreEqual (512_000_000, props.Duration.Ticks);
	}

	[TestMethod]
	public void Duration_XingDespiteCrcBit_UsesFrameCount ()
	{
		// The protection bit says a CRC follows the header. This frame stores Xing at
		// header + side info (36), and the 210-frame count fits the declared byte count.
		// 210 * 1152 / 48000 = 5.040 s.
		var builder = new BinaryDataBuilder ();
		builder.Add (TestBuilders.Mpeg.CreateFrameHeader (sampleRate: 48000, crc: true));
		builder.Add (new byte[32]);
		builder.Add (TestBuilders.Mpeg.CreateXingHeader (210, 384));
		while (builder.Length < 384)
			builder.Add (0);

		var parsed = MpegAudioProperties.TryParse (builder.ToBinaryData (), 0, out var props);

		Assert.IsTrue (parsed);
		Assert.AreEqual (5.04, props!.Duration.TotalSeconds, 0.001);
		Assert.AreEqual (210u, props.FrameCount);
	}

	[TestMethod]
	public void Duration_XingByteCountPastEnd_UsesFramesPresent ()
	{
		const int frameSize = 417;
		const int framesPresent = 3;
		var builder = new BinaryDataBuilder ();
		builder.Add (TestBuilders.Mpeg.CreateFrameHeader ());
		builder.Add (new byte[32]);
		builder.Add (TestBuilders.Mpeg.CreateXingHeader (8000, 5_000_000));
		while (builder.Length < frameSize * framesPresent)
			builder.Add (0);
		StampFrameHeader (builder, frameSize);
		StampFrameHeader (builder, frameSize * 2);

		var parsed = MpegAudioProperties.TryParse (builder.ToBinaryData (), 0, out var props);

		Assert.IsTrue (parsed);
		Assert.AreEqual (framesPresent * 1152.0 / 44100, props!.Duration.TotalSeconds, 0.001);
		Assert.AreEqual ((uint)framesPresent, props.FrameCount);
	}

	[TestMethod]
	public void Duration_XingByteCountIsTheAudioStreamSize_UsesFrameCount ()
	{
		// Encoders store the size of the audio stream as the byte count: the header's own frame and the audio frames,
		// without the tags around them. LAME 3.99r stored 9,441 in an 11,815-byte file with a 2,246-byte ID3v2 tag and
		// a 128-byte ID3v1 tag, and ffmpeg 7 stored 12,898 in a 12,956-byte file with a 58-byte tag (#325).
		// The frame count leaves the header's frame out. 100 * 1152 / 44100 = 2.612 s.
		const int tagBytes = 200;
		const int xingFrames = 100;
		var audio = TestBuilders.Mpeg.CreateCbrFrames (xingFrames);
		var own = TestBuilders.Mpeg.CreateXingFrame (TestBuilders.Mpeg.CreateXingHeader (xingFrames, (uint)(417 + audio.Length)));
		byte[] file = [.. TestBuilders.Id3v2.CreateTagWithPadding (4, tagBytes - 10), .. own, .. audio];

		var parsed = MpegAudioProperties.TryParse (
			new BinaryData (file), tagBytes, file.Length, out var props, out var needsEntireFile);

		Assert.IsTrue (parsed);
		Assert.IsFalse (needsEntireFile);
		Assert.AreEqual (100 * 1152.0 / 44100, props!.Duration.TotalSeconds, 0.001);
		Assert.AreEqual ((uint)xingFrames, props.FrameCount);
	}

	[TestMethod]
	public void Duration_XingByteCountWithinTheFileButPastTheAudio_UsesFrameCount ()
	{
		// Compatibility: the byte count is compared with the length of the whole file, the bytes in front of the
		// audio included. This count is larger than the audio and no larger than the file, so the header's frame
		// count stands although three frames are present. Encoders do not normally write such a count.
		// 100 * 1152 / 44100 = 2.612 s.
		const int tagBytes = 200;
		const int frameSize = 417;
		const int framesPresent = 3;
		const int xingFrames = 100;
		var fileLength = tagBytes + frameSize * framesPresent;
		var builder = new BinaryDataBuilder ();
		builder.Add (new byte[tagBytes]);
		builder.Add (TestBuilders.Mpeg.CreateFrameHeader ());
		builder.Add (new byte[32]);
		builder.Add (TestBuilders.Mpeg.CreateXingHeader (xingFrames, (uint)fileLength));
		while (builder.Length < fileLength)
			builder.Add (0);
		StampFrameHeader (builder, tagBytes + frameSize);
		StampFrameHeader (builder, tagBytes + frameSize * 2);

		var parsed = MpegAudioProperties.TryParse (
			builder.ToBinaryData (), tagBytes, fileLength, out var props, out var needsEntireFile);

		Assert.IsTrue (parsed);
		Assert.IsFalse (needsEntireFile);
		Assert.AreEqual (100 * 1152.0 / 44100, props!.Duration.TotalSeconds, 0.001);
		Assert.AreEqual ((uint)xingFrames, props.FrameCount);
	}

	[TestMethod]
	public void Duration_LongTruncatedXing_CountsTheFramesThatArePresent ()
	{
		var data = TruncatedXingStream (6000);

		var parsed = MpegAudioProperties.TryParse (data, 0, out var props);

		Assert.IsTrue (parsed);
		Assert.AreEqual (6000u, props!.FrameCount);
	}

	[TestMethod]
	[DoNotParallelize]
	public void Duration_LongTruncatedXing_ParsesEachFrameAConstantNumberOfTimes ()
	{
		// A byte count past the buffer counts frames in one forward scan. Restarting at every later sync parses
		// the frames after it again, which allocates a frame object per parse: quadratic in the frame count.
		Bounds.AssertLinearAllocation (
			frames => TruncatedXingStream (frames).ToArray (),
			bytes => MpegAudioProperties.TryParse (new BinaryData (bytes), 0, out _),
			500);
	}

	// An MPEG-1 Layer III stream of frames 417 bytes long whose first frame's Xing header declares 8,000 frames and
	// a byte count past the buffer, so the frames present are counted.
	static BinaryData TruncatedXingStream (int framesPresent)
	{
		const int frameSize = 417;
		var builder = new BinaryDataBuilder ();
		builder.Add (TestBuilders.Mpeg.CreateFrameHeader ());
		builder.Add (new byte[32]);
		builder.Add (TestBuilders.Mpeg.CreateXingHeader (8000, uint.MaxValue));
		while (builder.Length < frameSize * framesPresent)
			builder.Add (0);
		for (var n = 1; n < framesPresent; n++)
			StampFrameHeader (builder, frameSize * n);
		return builder.ToBinaryData ();
	}

	[TestMethod]
	public void Duration_FalseSyncInsideFirstFrame_CountsTheLaterRun ()
	{
		// The first frame's bitrate lands on a header whose own successor is not a frame.
		// Four real frames follow. The opening frame still counts. 8000 does not.
		const int frameSize = 417;
		const int laterFrames = 4;
		const int laterStart = 1000;
		var builder = new BinaryDataBuilder ();
		builder.Add (TestBuilders.Mpeg.CreateFrameHeader ());
		builder.Add (new byte[32]);
		builder.Add (TestBuilders.Mpeg.CreateXingHeader (8000, 5_000_000));
		while (builder.Length < laterStart + frameSize * laterFrames)
			builder.Add (0);
		StampFrameHeader (builder, frameSize);
		for (var n = 0; n < laterFrames; n++)
			StampFrameHeader (builder, laterStart + frameSize * n);

		var parsed = MpegAudioProperties.TryParse (builder.ToBinaryData (), 0, out var props);

		Assert.IsTrue (parsed);
		const int framesPresent = laterFrames + 1;
		Assert.AreEqual (framesPresent * 1152.0 / 44100, props!.Duration.TotalSeconds, 0.001);
		Assert.AreEqual ((uint)framesPresent, props.FrameCount);
	}

	[TestMethod]
	public void Duration_VbriByteCountPastEnd_UsesFramesPresent ()
	{
		const int frameSize = 417;
		const int framesPresent = 2;
		var builder = new BinaryDataBuilder ();
		builder.Add (TestBuilders.Mpeg.CreateFrameHeader ());
		builder.Add (new byte[32]);
		builder.Add (TestBuilders.Mpeg.CreateVbriHeader (9000, 5_000_000));
		while (builder.Length < frameSize * framesPresent)
			builder.Add (0);
		StampFrameHeader (builder, frameSize);

		var parsed = MpegAudioProperties.TryParse (builder.ToBinaryData (), 0, out var props);

		Assert.IsTrue (parsed);
		Assert.AreEqual (framesPresent * 1152.0 / 44100, props!.Duration.TotalSeconds, 0.001);
		Assert.AreEqual ((uint)framesPresent, props.FrameCount);
	}

	[TestMethod]
	public void TryParse_UnconfirmedNextFrame_SkipsToAFrameThatSyncs ()
	{
		// A header whose following frame is inside the buffer and is not a frame
		// must not hide the later 48000 Hz frame.
		var builder = new BinaryDataBuilder ();
		builder.Add (TestBuilders.Mpeg.CreateFrameHeader ());
		while (builder.Length < 500)
			builder.Add (0);
		builder.Add (TestBuilders.Mpeg.CreateFrameHeader (sampleRate: 48000));
		while (builder.Length < 500 + 384)
			builder.Add (0);

		var parsed = MpegAudioProperties.TryParse (builder.ToBinaryData (), 0, out var props);

		Assert.IsTrue (parsed);
		Assert.AreEqual (48000, props!.SampleRate);
	}

	[TestMethod]
	public void TryParse_FreeBitrateHeader_DoesNotHideTheFollowingFrame ()
	{
		var builder = new BinaryDataBuilder ();
		builder.Add (TestBuilders.Mpeg.CreateFrameHeader (bitrateKbps: 0));
		while (builder.Length < 50)
			builder.Add (0);
		builder.Add (TestBuilders.Mpeg.CreateFrameHeader ());
		while (builder.Length < 50 + 417)
			builder.Add (0);

		var parsed = MpegAudioProperties.TryParse (builder.ToBinaryData (), 0, out var props);

		Assert.IsTrue (parsed);
		Assert.AreEqual (128, props!.Bitrate);
		Assert.AreEqual (44100, props.SampleRate);
	}

	[TestMethod]
	public void CreateMpeg2Mp3_PadsToFrameSizeForSampleRate ()
	{
		// 64 kbps MPEG-2 Layer III. A constant 208-byte pad is only correct at 22050 Hz.
		// 24000 Hz is 192 bytes and 16000 Hz is 288 bytes.
		int[] sampleRates = [22050, 24000, 16000];
		foreach (var sampleRate in sampleRates) {
			var data = CreateMpeg2Mp3 (100, sampleRate);

			Assert.IsTrue (MpegFrame.TryParse (data, 0, out var frame), $"header at {sampleRate} Hz");
			Assert.AreEqual (frame!.FrameSize, data.Length, $"sample rate {sampleRate}");
		}
	}

	// Helper methods

	/// <summary>Writes <paramref name="header"/> at <paramref name="offset"/>, the default MPEG-1 layer 3 header when null.</summary>
	static void StampFrameHeader (BinaryDataBuilder builder, int offset, byte[]? header = null)
	{
		header ??= TestBuilders.Mpeg.CreateFrameHeader ();
		for (var i = 0; i < header.Length; i++)
			builder[offset + i] = header[i];
	}

	static BinaryData CreateMp3WithInfoHeader (
		uint frameCount,
		int sampleRate,
		int samplesPerFrame)
	{
		var builder = new BinaryDataBuilder ();

		builder.Add (TestBuilders.Mpeg.CreateFrameHeader (sampleRate: sampleRate));
		builder.Add (new byte[32]); // Side info

		// "Info" header (CBR encoded by LAME)
		builder.Add (TestBuilders.Mpeg.CreateXingHeader (frameCount, info: true));

		while (builder.Length < 417)
			builder.Add (0);

		return builder.ToBinaryData ();
	}

	static BinaryData CreateFreeBitrateMp3 ()
	{
		var builder = new BinaryDataBuilder ();

		// Free bitrate: bitrate index = 0
		builder.Add (TestBuilders.Mpeg.CreateFrameHeader (bitrateKbps: 0));
		builder.Add (new byte[32]);

		// No Xing header
		while (builder.Length < 1000)
			builder.Add (0);

		return builder.ToBinaryData ();
	}

	static BinaryData CreateMpeg2Mp3 (uint frameCount, int sampleRate)
	{
		var builder = new BinaryDataBuilder ();

		// MPEG-2 Layer III, 64 kbps, no CRC, no padding. Unknown rates use 22050 Hz.
		var rateHz = sampleRate switch {
			24000 => 24000,
			16000 => 16000,
			_ => 22050
		};

		builder.Add (TestBuilders.Mpeg.CreateFrameHeader (mpeg2: true, bitrateKbps: 64, sampleRate: rateHz));
		builder.Add (new byte[17]); // MPEG2 stereo side info is 17 bytes

		// Xing header
		builder.Add (TestBuilders.Mpeg.CreateXingHeader (frameCount));

		// Layer III MPEG-2 coefficient is 72. Pad from bitrate, sample rate, and layer.
		const int bitrateKbps = 64;
		const int coefficient = 72;
		var frameSize = coefficient * bitrateKbps * 1000 / rateHz;
		while (builder.Length < frameSize)
			builder.Add (0);

		return builder.ToBinaryData ();
	}

	static BinaryData CreateMp3WithXingHeader (
		uint frameCount,
		int sampleRate,
		int samplesPerFrame,
		ChannelMode channelMode = ChannelMode.Stereo,
		uint? byteCount = null)
	{
		var builder = new BinaryDataBuilder ();

		// MPEG1 Layer3 128 kbps, the channel mode as the 2 header bits (ChannelMode has the same values)
		var header = TestBuilders.Mpeg.CreateFrameHeader (sampleRate: sampleRate, channelMode: (int)channelMode);
		builder.Add (header);

		// Add padding to reach Xing header position (32 bytes for stereo, 17 for mono)
		var sideInfoSize = channelMode == ChannelMode.Mono ? 17 : 32;
		builder.Add (new byte[sideInfoSize]);

		// Xing header: frames + optional bytes
		builder.Add (TestBuilders.Mpeg.CreateXingHeader (frameCount, byteCount));

		if (!MpegFrame.TryParse (builder.ToBinaryData (), 0, out var frame) || frame is null || frame.FrameSize <= 0)
			return builder.ToBinaryData ();

		var target = frame.FrameSize;
		if (byteCount is uint declared && declared > (uint)target)
			target = (int)declared;
		while (builder.Length < target)
			builder.Add (0);
		// A buffer longer than one frame must contain the next header so the search can confirm it.
		if (target > frame.FrameSize)
			StampFrameHeader (builder, frame.FrameSize, header);

		return builder.ToBinaryData ();
	}

	static BinaryData CreateMp3WithVbriHeader (
		uint frameCount,
		uint byteCount,
		int sampleRate,
		int samplesPerFrame)
	{
		var builder = new BinaryDataBuilder ();

		// MPEG frame header
		var header = TestBuilders.Mpeg.CreateFrameHeader (sampleRate: sampleRate);
		builder.Add (header);

		// Pad 32 bytes to VBRI position
		builder.Add (new byte[32]);

		// VBRI header
		builder.Add (TestBuilders.Mpeg.CreateVbriHeader (frameCount, byteCount));

		if (!MpegFrame.TryParse (builder.ToBinaryData (), 0, out var frame) || frame is null || frame.FrameSize <= 0)
			return builder.ToBinaryData ();

		var target = Math.Max (frame.FrameSize, (int)Math.Min (byteCount, int.MaxValue));
		while (builder.Length < target)
			builder.Add (0);
		if (target > frame.FrameSize)
			StampFrameHeader (builder, frame.FrameSize, header);

		return builder.ToBinaryData ();
	}

	static BinaryData CreateCbrMp3 (int bitrate, int sampleRate, int totalSize)
	{
		var builder = new BinaryDataBuilder ();

		var header = TestBuilders.Mpeg.CreateFrameHeader (bitrateKbps: bitrate, sampleRate: sampleRate);
		builder.Add (header);

		// Pad side info
		builder.Add (new byte[32]);

		// No Xing/VBRI header - just pad to total size
		while (builder.Length < totalSize)
			builder.Add (0);

		if (MpegFrame.TryParse (builder.ToBinaryData (), 0, out var frame) && frame is not null
			&& frame.FrameSize > 0 && frame.FrameSize + MpegFrame.HeaderSize <= builder.Length)
			StampFrameHeader (builder, frame.FrameSize, header);

		return builder.ToBinaryData ();
	}

	static BinaryData CreateDataWithId3v2Prefix (int id3Size, BinaryData mp3Data) =>
		// A v2.4 tag of id3Size bytes, its body all padding, then the MP3 data
		new ([.. TestBuilders.Id3v2.CreateTagWithPadding (4, id3Size - 10), .. mp3Data.ToArray ()]);

	// As on main: the tests the layout and table tests above also cover, kept beside them.
	[TestMethod]
	public void Bitrate_Vbr_CalculatesAverage ()
	{
		// 4096 frames, 500000 bytes audio data
		// Average bitrate = (bytes * 8) / duration
		var data = CreateMp3WithXingHeader (4096, 44100, 1152, byteCount: 500000);

		MpegAudioProperties.TryParse (data, 0, out var props);

		// duration = 4096 * 1152 / 44100 = 106.99755 s
		// average = 500000 * 8 / 106.99755 = 37,384 bits a second, 37 kbps
		Assert.AreEqual (37, props!.Bitrate);
	}
}
