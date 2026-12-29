// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Mpeg;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.Tests.Kit.Contracts;

namespace TagLibSharp2.Tests.Mpeg;

/// <summary>
/// The bitrate of an MP3 whose first frame holds an Info header (#325), on every read entry and on the public parse.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Mpeg")]
public sealed class Mp3InfoBitrateTests
{
	/// <summary>A stream and what is read of it.</summary>
	/// <param name="Audio">The bytes behind any ID3v2 tag.</param>
	/// <param name="Kbps">The bitrate.</param>
	/// <param name="Frames">The frame count.</param>
	/// <param name="Seconds">The duration.</param>
	/// <param name="IsVbr">Whether the stream is VBR.</param>
	public sealed record Answer (byte[] Audio, int Kbps, uint Frames, double Seconds, bool IsVbr = false);

	/// <summary>
	/// A CBR stream as LAME and ffmpeg write it: the byte count takes in the header's own frame and the frame count
	/// does not. At a low bitrate the header is stored in a frame of 56 kbps, so that it fits.
	/// </summary>
	static Answer Cbr (int frames, int kbps, int infoKbps, bool mpeg2 = false, int sampleRate = 44100, int channelMode = 0)
	{
		var audio = TestBuilders.Mpeg.CreateCbrFrames (frames, mpeg2, kbps, sampleRate, channelMode);
		var own = TestBuilders.Mpeg.CreateAudioFrame (mpeg2, 3, infoKbps, sampleRate, channelMode: channelMode).Length;
		var header = TestBuilders.Mpeg.CreateXingHeader ((uint)frames, (uint)(own + audio.Length), info: true);
		return new ([.. TestBuilders.Mpeg.CreateXingFrame (header, mpeg2, infoKbps, sampleRate, channelMode), .. audio],
			kbps, (uint)frames, frames * (mpeg2 ? 576.0 : 1152.0) / sampleRate);
	}

	// At 48000 Hz a frame is 24 ms and 3 bytes for each kbps: 384 bytes at 128 kbps. Ten frames are 0.24 s, so
	// 30 bytes come to 1 kbps of the average.
	static byte[] Frames48 (int count, int kbps = 128) => TestBuilders.Mpeg.CreateCbrFrames (count, bitrateKbps: kbps, sampleRate: 48000);

	static byte[] Own48 (uint frames, uint? bytes, bool info = true) =>
		TestBuilders.Mpeg.CreateXingFrame (TestBuilders.Mpeg.CreateXingHeader (frames, bytes, info), sampleRate: 48000);

	static Answer Ten48 (uint bytes, byte[] audio, int kbps, bool info = true) =>
		new ([.. Own48 (10, bytes, info), .. audio, .. new byte[100]], kbps, 10, 0.24, !info);

	static readonly Dictionary<string, Func<Answer>> Cases = new (StringComparer.Ordinal) {
		// 100 frames of 128 kbps or more are past the 32 KB a stream read takes of the audio.
		["128"] = () => Cbr (100, 128, 128),
		["128 at 48000"] = () => Cbr (100, 128, 128, sampleRate: 48000),
		["192"] = () => Cbr (100, 192, 192),
		["320"] = () => Cbr (100, 320, 320),
		["64 mono"] = () => Cbr (40, 64, 64, channelMode: 3),
		["32 mono behind 56"] = () => Cbr (20, 32, 56, channelMode: 3),
		["64 MPEG-2"] = () => Cbr (40, 64, 64, mpeg2: true, sampleRate: 22050),
		["8 MPEG-2 mono behind 56"] = () => Cbr (20, 8, 56, mpeg2: true, sampleRate: 22050, channelMode: 3),
		["one frame"] = () => Cbr (1, 128, 128),

		// Ten frames of 128 kbps take from 3,840 to 3,850 bytes. Outside that the average stands.
		["all unpadded"] = () => Ten48 (384 + 3840, Frames48 (10), 128),
		["all padded"] = () => Ten48 (384 + 3850, Frames48 (10), 128),
		["a byte too few"] = () => Ten48 (384 + 3839, Frames48 (10), 140),
		["a byte too many"] = () => Ten48 (384 + 3851, Frames48 (10), 141),

		// Without a byte count there is nothing to hold the frames to.
		["no byte count"] = () => new ([.. Own48 (10, null), .. Frames48 (10)], 140, 10, 0.24),
		["frames of two bitrates"] = () => Ten48 (384 + (5 * 384) + (5 * 576), [.. Frames48 (5), .. Frames48 (5, 192)], 172),
		["Xing over the same frames"] = () => Ten48 (384 + 3840, Frames48 (10), 140, info: false),
		// 96 kbps at 44100 Hz is 313 bytes a frame, and 128 kbps of layer II at 48000 Hz is 384.
		["next frame of another rate"] = () => Ten48 (384 + 3130, TestBuilders.Mpeg.CreateCbrFrames (10, bitrateKbps: 96), 117),
		["next frame of another layer"] = () => Ten48 (384 + 3840, [.. TestBuilders.Mpeg.CreateAudioFrame (layer: 2, sampleRate: 48000), .. new byte[9 * 384]], 140),
		["next frame of free format"] = () => Ten48 (384, TestBuilders.Mpeg.CreateFrameHeader (bitrateKbps: 0, sampleRate: 48000), 12),
		["no frames stated"] = () => new ([.. Own48 (0, 384), .. Frames48 (2, 64)], 128, 0, 0),
		// A byte count past the file: the frames present are counted and the first frame's bitrate stands.
		["cut short"] = () => new ([.. Own48 (100, 1_000_000), .. Frames48 (9, 64)], 128, 10, 0.24),
	};

	static readonly bool[] Tagging = [false, true];

	public static IEnumerable<object[]> Rows () =>
		from name in Cases.Keys
		from tagged in Tagging
		select new object[] { name, tagged };

	[TestMethod]
	[DynamicData (nameof (Rows))]
	public void Bitrate_BehindAnInfoHeader_IsTheFramesWhenTheCountsAgree (string name, bool tagged)
	{
		var expected = Cases[name] ();
		byte[] front = tagged ? new Id3v2Tag { Title = "Title" }.Render ().ToArray () : [];
		byte[] file = [.. front, .. expected.Audio, .. tagged ? TestBuilders.Id3v1.CreateTag (title: "Title") : []];

		const string path = "/music/track.mp3";
		foreach (var entry in ReadEntry.All) {
			var files = new MockFileSystem ();
			files.AddFile (path, file);
			var (read, error) = entry.Read (file, path, files, typeof (Mp3File));
			Assert.IsNotNull (read, $"{entry.Name}: {error}");
			using (read)
				AssertIs (expected, ((Mp3File)read).Properties, entry.Name);
		}

		Assert.IsTrue (MpegAudioProperties.TryParse (new BinaryData (file), front.Length, out var parsed));
		// The public parse counts an ID3v1 tag as audio, which moves an average that has no byte count to go by.
		if (tagged && name == "no byte count")
			expected = expected with { Kbps = 145 };
		AssertIs (expected, parsed, "TryParse");
	}

	[TestMethod]
	public void Bitrate_InfoHeaderWithNoFrameAfterIt_IsTheAverage ()
	{
		Assert.IsTrue (MpegAudioProperties.TryParse (new BinaryData (Own48 (10, 384)), 0, out var parsed));
		Assert.AreEqual (12, parsed!.Bitrate);
	}

	/// <summary>
	/// The header of the next frame is read only when all four of its bytes are there. The counts are those of ten
	/// frames, which a file longer than the bytes held can state.
	/// </summary>
	[TestMethod]
	[DataRow (100, 140)]
	[DataRow (384, 140)]
	[DataRow (387, 140)]
	[DataRow (388, 128)]
	public void Bitrate_NextFrameHeaderCutOff_IsTheAverage (int held, int kbps)
	{
		byte[] file = [.. Own48 (10, 384 + 3840), .. Frames48 (10)];

		Assert.IsTrue (MpegAudioProperties.TryParse (new BinaryData (file[..held]), 0, file.Length, out var parsed, out _));
		Assert.AreEqual (kbps, parsed!.Bitrate);
	}

	static void AssertIs (Answer expected, MpegAudioProperties? actual, string entry)
	{
		Assert.IsNotNull (actual, entry);
		Assert.AreEqual ((expected.Kbps, (uint?)expected.Frames, expected.IsVbr), (actual.Bitrate, actual.FrameCount, actual.IsVbr), entry);
		Assert.AreEqual (expected.Seconds, actual.Duration.TotalSeconds, 0.000001, entry);
	}
}
