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

	// Ten frames of one kind, each with the padding bit set or clear.
	static byte[] TenOf (bool padding = false, int layer = 3, int kbps = 128, int sampleRate = 48000) =>
		[.. Enumerable.Range (0, 10).SelectMany (_ => TestBuilders.Mpeg.CreateAudioFrame (layer: layer, bitrateKbps: kbps, sampleRate: sampleRate, padding: padding))];

	static byte[] Padded48 () => TestBuilders.Mpeg.CreateAudioFrame (sampleRate: 48000, padding: true);

	// Ten stated frames. The byte count is the size of the frames built, unless offBy moves it.
	static Answer Ten48 (byte[] audio, int kbps, int offBy = 0, bool info = true)
	{
		var bytes = 384 + audio.Length + offBy;
		return new ([.. Own48 (10, (uint)bytes, info), .. audio, .. new byte[Math.Max (offBy, 0)]], kbps, 10, 0.24, !info);
	}

	// A stream of another layer whose counts fit its frames exactly. The rule is for Layer III alone.
	static Answer OtherLayer (int layer, int samples, int kbps)
	{
		var own = TestBuilders.Mpeg.CreateAudioFrame (layer: layer, sampleRate: 48000);
		var audio = TenOf (layer: layer);
		var bytes = own.Length + audio.Length;
		TestBuilders.Mpeg.CreateXingHeader (10, (uint)bytes, info: true).CopyTo (own, 36);
		var seconds = 10.0 * samples / 48000;
		return new ([.. own, .. audio], kbps, 10, seconds);
	}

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
		["all unpadded"] = () => Ten48 (TenOf (), 128),
		["all padded"] = () => Ten48 (TenOf (padding: true), 128),
		// Whether the first of them is padded moves neither bound.
		["only the first padded"] = () => Ten48 ([.. Padded48 (), .. Frames48 (9)], 128),
		["only the first unpadded"] = () => Ten48 ([.. Frames48 (1), .. TenOf (padding: true)[385..]], 128),
		["a byte too few"] = () => Ten48 (TenOf (), 140, offBy: -1),
		["a byte too many"] = () => Ten48 (TenOf (padding: true), 141, offBy: 1),
		// The first frame's padding is known, so these counts leave the other nine a byte outside what they can take.
		["first padded, counts of none padded"] = () => Ten48 ([.. Padded48 (), .. Frames48 (9)], 140, offBy: -1),
		["first unpadded, counts of all padded"] = () => Ten48 ([.. Frames48 (1), .. TenOf (padding: true)[385..]], 141, offBy: 1),

		// Without a byte count there is nothing to hold the frames to.
		["no byte count"] = () => new ([.. Own48 (10, null), .. Frames48 (10)], 140, 10, 0.24),
		["frames of two bitrates"] = () => Ten48 ([.. Frames48 (5), .. Frames48 (5, 192)], 172),
		["Xing over the same frames"] = () => Ten48 (Frames48 (10), 140, info: false),
		// 96 kbps at 44100 Hz is 313 bytes a frame, and 128 kbps of layer II at 48000 Hz is 384.
		["frames of another rate"] = () => Ten48 (TenOf (kbps: 96, sampleRate: 44100), 117),
		["frames of another layer"] = () => Ten48 (TenOf (layer: 2), 140),
		["whole stream of layer I"] = () => OtherLayer (1, 384, 140),
		["whole stream of layer II"] = () => OtherLayer (2, 1152, 140),
		// A free-format frame has no length the header gives. A byte count of the header's frame alone would fit frames of none.
		["free format after the header"] = () => new ([.. Own48 (10, 384), .. TestBuilders.Mpeg.CreateFrameHeader (bitrateKbps: 0, sampleRate: 48000), .. new byte[100]], 12, 10, 0.24),
		["no frames stated"] = () => new ([.. Own48 (0, 384), .. Frames48 (2, 64)], 128, 0, 0),
		// The counts agree with 100 frames of 64 kbps and 9 are left: the 10 frames present are counted and the first
		// frame's bitrate stands.
		["cut short"] = () => new ([.. Own48 (100, 384 + (100 * 192)), .. Frames48 (9, 64)], 128, 10, 0.24),
	};

	static readonly bool[] Tagging = [false, true];

	public static IEnumerable<object[]> Rows () =>
		from name in Cases.Keys
		from tagged in Tagging
		select new object[] { name, tagged };

	[TestMethod]
	[DynamicData (nameof (Rows))]
	public void Bitrate_BehindAnInfoOrXingHeader_IsTheFramesOnlyWhenInfoCountsAgree (string name, bool tagged)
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

	/// <summary>The fixtures at the bounds hold the frames their names say.</summary>
	[TestMethod]
	[DataRow ("all unpadded", 3840, false)]
	[DataRow ("all padded", 3850, true)]
	[DataRow ("a byte too few", 3840, false)]
	[DataRow ("a byte too many", 3851, true)]
	public void Fixture_AtABound_HoldsTenFramesOfThatPadding (string name, int length, bool padded)
	{
		var audio = Cases[name] ().Audio;
		Assert.HasCount (384 + length, audio);
		var at = 384;
		for (var n = 0; n < 10; n++) {
			Assert.IsTrue (MpegFrame.TryParse (new BinaryData (audio), at, out var frame));
			Assert.AreEqual (padded, frame!.HasPadding);
			at += frame.FrameSize;
		}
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
	public void Bitrate_NextFrameHeader_IsUsedOnlyWhenWhole (int held, int kbps)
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
