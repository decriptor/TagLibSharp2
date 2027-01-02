// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Riff;
using TagLibSharp2.Tests.Kit;

namespace TagLibSharp2.Tests.Riff;

/// <summary>
/// Real WAV and AVI files read against what other readers report for them. The files are the TagLib# test samples
/// (<see cref="Corpus"/>), used as inputs only; without them the tests are inconclusive.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Riff")]
public sealed class RiffRealFileTests
{
	// sample.wav: PCM, 88,200 sample frames at 44,100 Hz, so exactly 2 s. ffprobe 9.1: pcm_s16le, sample_rate 44100,
	// channels 1, bits_per_sample 16, duration 2.000000, bit_rate 705600. MediaInfo 26.12: SamplingCount 88200,
	// 705.6 kb/s, which the whole-number property holds as 705 or 706. ExifTool 13.71 lists the INFO list as Product
	// "Album", Comment "yepa", TrackNumber 1, DateCreated 2009, and the ID3v2.3 chunk as Year 2009, Track 1.
	[TestMethod]
	[DataRow (false)]
	[DataRow (true)]
	public void Read_SampleWav_ReportsWhatTheReadersReport (bool fromPath)
	{
		var path = Corpus.Sample ("taglib-samples/sample.wav");
		var file = fromPath ? MediaFile.Read (path).GetFileAs<WavFile> ()! : WavFile.Read (File.ReadAllBytes (path)).File!;

		var audio = file.Properties;
		Assert.AreEqual (TimeSpan.FromSeconds (2), audio.Duration);
		Assert.AreEqual (44100, audio.SampleRate);
		Assert.AreEqual (1, audio.Channels);
		Assert.AreEqual (16, audio.BitsPerSample);
		Assert.IsTrue (audio.Bitrate is 705 or 706, $"{audio.Bitrate} kb/s");
		Assert.AreEqual ("Album", file.InfoTag!.Album);
		Assert.AreEqual ("yepa", file.InfoTag.Comment);
		Assert.AreEqual (1u, file.InfoTag.Track);
		Assert.AreEqual ("2009", file.InfoTag.Year);
		Assert.AreEqual ("2009", file.Id3v2Tag!.Year);
		Assert.AreEqual (1u, file.Id3v2Tag.Track);
	}

	// sample.avi: Xvid video with MP3 audio, written by VirtualDubMod. The video stream is 87 frames at 200000/13333
	// frames a second, 5.799855 s (ffprobe 9.1: 160x120, nb_frames 87, avg_frame_rate 200000/13333, duration 5.799855;
	// ExifTool 13.71 and MediaInfo 26.12 round these to 15 frames a second and 5.80 s). The audio stream is 23,562
	// bytes at 4,000 bytes a second, 5.8905 s (ExifTool: AudioSampleCount 23562, AvgBytesPerSec 4000; MediaInfo: Audio
	// 5 s 891 ms, 32.0 kb/s, 44.1 kHz, 2 channels; ffprobe: mp3, sample_rate 44100, channels 2, bit_rate 32000). The
	// INFO list as ffprobe shows it: title "AVI title", artist "Dan Drake", genre "Brit Pop", comment "AVI comment",
	// date 2005.
	[TestMethod]
	[DataRow (false)]
	[DataRow (true)]
	public void Read_SampleAvi_ReportsWhatTheReadersReport (bool fromPath)
	{
		var path = Corpus.Sample ("taglib-samples/sample.avi");
		var file = fromPath ? MediaFile.Read (path).GetFileAs<AviFile> ()! : AviFile.Read (File.ReadAllBytes (path)).File!;

		var video = file.VideoProperties!.Value;
		Assert.AreEqual (160, video.Width);
		Assert.AreEqual (120, video.Height);
		Assert.AreEqual (200000d / 13333, video.FrameRate, 1e-9);
		Assert.AreEqual (TimeSpan.FromTicks (57_998_550), video.Duration);
		var audio = file.AudioProperties!.Value;
		Assert.AreEqual (TimeSpan.FromTicks (58_905_000), audio.Duration);
		Assert.AreEqual (44100, audio.SampleRate);
		Assert.AreEqual (2, audio.Channels);
		Assert.AreEqual (32, audio.Bitrate);
		Assert.AreEqual ("AVI title", file.InfoTag.Title);
		Assert.AreEqual ("Dan Drake", file.InfoTag.Artist);
		Assert.AreEqual ("Brit Pop", file.InfoTag.Genre);
		Assert.AreEqual ("AVI comment", file.InfoTag.Comment);
		Assert.AreEqual ("2005", file.InfoTag.Year);
	}

	// sample.avi holds, between its headers and its frames, an ID32 chunk (an ID3v2.4 tag) and a LIST of type "MID ",
	// neither of which is the INFO list. A title edit keeps both byte for byte, and every index entry still points at
	// the frame it pointed at.
	[TestMethod]
	public void Render_SampleAviAfterATitleEdit_KeepsTheChunksThatAreNotTheInfoList ()
	{
		var original = File.ReadAllBytes (Corpus.Sample ("taglib-samples/sample.avi"));
		var file = AviFile.Read (original).File!;
		file.InfoTag.Title = "A new title";

		var saved = file.Render (original).ToArray ();

		Assert.AreEqual ("A new title", AviFile.Read (saved).File!.InfoTag.Title);
		foreach (var name in new[] { "ID32", "LIST MID " })
			CollectionAssert.AreEqual (Chunk (original, name), Chunk (saved, name), name);
		var indexed = AviTestBuilder.ResolveIndexes (original);
		Assert.IsNotEmpty (indexed);
		Assert.IsFalse (indexed.Any (entry => entry.EndsWith ("unresolved", StringComparison.Ordinal)), "the original's index entries all resolve");
		CollectionAssert.AreEqual (indexed, AviTestBuilder.ResolveIndexes (saved));
	}

	// The one top-level chunk of that name, header and data.
	static byte[] Chunk (byte[] file, string name)
	{
		var (_, offset, size) = AviTestBuilder.TopLevel (file).Single (chunk => chunk.Name == name);
		return file[(int)offset..(int)(offset + 8 + size)];
	}
}
