// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Mp4;

namespace TagLibSharp2.Tests.Mp4;

/// <summary>
/// An mp4a sample entry's codec is its esds objectTypeIndication (https://mp4ra.org/registered-types/object-types):
/// 0x6B (ISO/IEC 11172-3) and 0x69 (ISO/IEC 13818-3) are MPEG audio, which ffprobe reports as mp3, and the AAC types
/// are AAC (#206). The esds follows the AudioSampleEntry fields, and 16 or 36 more bytes in a QuickTime sound
/// description of version 1 or 2 (QTFF, Sound sample descriptions). Video fourccs are named, not echoed.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Mp4")]
public class Mp4CodecNameTests
{
	[TestMethod]
	[DataRow (0x40, (ushort)0, Mp4AudioCodec.Aac, "AAC")]
	[DataRow (0x67, (ushort)0, Mp4AudioCodec.Aac, "AAC")]
	[DataRow (0x6B, (ushort)0, Mp4AudioCodec.Mp3, "MP3")]
	[DataRow (0x69, (ushort)0, Mp4AudioCodec.Mp3, "MP3")]
	[DataRow (0x6B, (ushort)1, Mp4AudioCodec.Mp3, "MP3")]
	[DataRow (0x6B, (ushort)2, Mp4AudioCodec.Mp3, "MP3")]
	[DataRow (0x40, (ushort)2, Mp4AudioCodec.Aac, "AAC")]
	public void Mp4aEntry_NamesTheCodecFromItsEsds (int objectType, ushort soundVersion, Mp4AudioCodec codec, string name)
	{
		var data = Mp4TrackTestBuilder.Movie (Mp4TrackTestBuilder.AudioTrak (1, esds: Mp4TrackTestBuilder.Esds ((byte)objectType), soundVersion: soundVersion));

		var file = Mp4File.Read (data).File!;

		Assert.AreEqual (codec, file.AudioCodec);
		Assert.AreEqual (name, file.Properties.Codec);
	}

	// A movie whose audio track's one chunk is the frame header in the mdat after the moov.
	static byte[] WithFirstFrame (string sampleType, byte? objectType, byte[] header, bool co64 = false)
	{
		byte[] Build (uint offset) => Mp4TrackTestBuilder.Movie (Mp4TrackTestBuilder.AudioTrak (1,
			esds: objectType is byte type ? Mp4TrackTestBuilder.Esds (type) : null, sampleType: sampleType, chunkOffset: offset, co64: co64));
		var moovEnd = Build (0).Length;
		return [.. Build ((uint)moovEnd + 8), .. TestBuilders.Mp4.CreateBox ("mdat", [.. header, .. new byte[64]])];
	}

	// Object types 0x6B and 0x69 are MPEG audio of any layer (ISO/IEC 11172-3, 13818-3); the layer is in the first
	// frame's header (ISO/IEC 11172-3 §2.4.2.3), and MediaInfo names it from there: mp2.mp4 is Layer II, not MP3.
	// QuickTime's .mp3 sound entry (mp3.mov) is MPEG audio too. A first frame that is not a frame header leaves "MP3".
	[TestMethod]
	[DataRow ("mp4a", 0x6B, new byte[] { 0xFF, 0xFD, 0x90, 0x00 }, "MPEG-1 Layer II")]
	[DataRow ("mp4a", 0x6B, new byte[] { 0xFF, 0xFF, 0x90, 0x00 }, "MPEG-1 Layer I")]
	[DataRow ("mp4a", 0x69, new byte[] { 0xFF, 0xF5, 0x80, 0x00 }, "MPEG-2 Layer II")]
	[DataRow ("mp4a", 0x6B, new byte[] { 0xFF, 0xFB, 0x90, 0x00 }, "MP3")]
	[DataRow ("mp4a", 0x6B, new byte[] { 0, 0, 0, 0 }, "MP3")]
	[DataRow (".mp3", null, new byte[] { 0xFF, 0xFB, 0x90, 0x00 }, "MP3")]
	[DataRow (".mp3", null, new byte[] { 0, 0, 0, 0 }, "MP3")]
	public void MpegAudio_IsNamedByTheLayerOfItsFirstFrame (string sampleType, int? objectType, byte[] header, string name)
	{
		foreach (var co64 in new[] { false, true })
			AssertNamed (WithFirstFrame (sampleType, (byte?)objectType, header, co64), name, co64 ? "co64 " : "stco ");
	}

	static void AssertNamed (byte[] data, string name, string context)
	{

		foreach (var (entry, file) in new[] {
			("span", Mp4File.Read (data).File!),
			("stream", (Mp4File)TagLibSharp2.Core.MediaFile.Read (new MemoryStream (data), "a.mp4").File!),
			("skip", (Mp4File)TagLibSharp2.Core.MediaFile.Read (new MemoryStream (data), new TagLibSharp2.Core.MediaReadOptions { SkipPictures = true }, "a.mp4").File!),
		}) {
			Assert.AreEqual (Mp4AudioCodec.Mp3, file.AudioCodec, context + entry);
			Assert.AreEqual (name, file.Properties.Codec, context + entry);
		}
	}

	// Beside a video track, a sound track whose handler is not "soun" is found by its sample entry, .mp3 among them.
	[TestMethod]
	[DataRow ("mp4a", "AAC")]
	[DataRow (".mp3", "MP3")]
	public void AudioEntry_WithNoSoundHandler_IsTheAudioTrack (string sampleType, string name)
	{
		var data = Mp4TrackTestBuilder.Movie (Mp4TrackTestBuilder.VideoTrak (1, "avc1", 320, 240),
			Mp4TrackTestBuilder.AudioTrak (2, sampleType: sampleType, handler: "none"));

		Assert.AreEqual (name, Mp4File.Read (data).File!.Properties.Codec);
	}

	[TestMethod]
	[DataRow ("ap4h", "ProRes")]
	[DataRow ("apch", "ProRes")]
	[DataRow ("apcn", "ProRes")]
	[DataRow ("apcs", "ProRes")]
	[DataRow ("apco", "ProRes")]
	[DataRow ("ap4x", "ProRes")]
	[DataRow ("s263", "H.263")]
	[DataRow ("h263", "H.263")]
	public void VideoFourcc_IsNamed (string fourcc, string name)
	{
		var data = Mp4TrackTestBuilder.Movie (Mp4TrackTestBuilder.VideoTrak (1, fourcc, 320, 240));

		Assert.AreEqual (name, Mp4File.Read (data).File!.VideoProperties!.Value.Codec);
	}
}
