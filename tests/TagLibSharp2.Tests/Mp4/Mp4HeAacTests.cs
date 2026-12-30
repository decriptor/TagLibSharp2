// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Mp4;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.Tests.Kit;
using TagLibSharp2.Tests.Kit.Builders;
using TagLibSharp2.Tests.Kit.Contracts;

namespace TagLibSharp2.Tests.Mp4;

/// <summary>
/// HE-AAC in MP4: the sample rate and channels a file reports are the output's, which the AudioSampleEntry holds,
/// not the AAC core coder's, which is what the AudioSpecificConfig starts with (#334).
/// </summary>
/// <remarks>
/// <para>
/// SBR doubles the core coder's sampling rate and parametric stereo makes two channels of its one (ISO/IEC 14496-3
/// §1.6.5, "Signaling of SBR" and "Signaling of PS"). The AudioSpecificConfig (§1.6.2.1) says so in one of three
/// ways, all built here bit by bit: implicitly (a plain AAC LC config; a decoder finds the SBR data in the stream),
/// explicitly and hierarchically (audioObjectType 5, SBR, or 29, PS, then the extension sampling frequency and the
/// core object type), or explicitly and backward compatibly (an AAC LC config followed by syncExtensionType 0x2B7).
/// </para>
/// <para>
/// No encoder on the machine these were written on makes HE-AAC (ffmpeg 9.1's native aac and aac_mf both refuse
/// the profile; it needs libfdk_aac), so no ffmpeg-made file stands behind them, and the fixtures hold no AAC frames.
/// ffprobe 9.1 on the built fixtures reads 44,100 Hz and 2 channels for the three explicit configs, and for the
/// two implicit ones the config's 22,050 Hz (and 1 channel under PS): it finds implicit SBR by decoding a frame,
/// and there is none. On the corpus file <c>ybrid/aac/fraunhofer/SBRtestStereoAot29Sig0.mp4</c> (implicit
/// signalling, real frames) the issue records ffprobe and <see cref="Mp4File"/> at 44,100 Hz and 2 channels, where
/// the AudioSpecificConfig says 22,050 Hz and 1.
/// </para>
/// </remarks>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Mp4")]
public class Mp4HeAacTests
{
	// 100 frames of 2048 output samples (an SBR frame is twice the 1024 of its AAC LC core) at 44,100 Hz: 204,800
	// ticks, 4.643990 s. 100 samples of 300 bytes are 240,000 bits: 51,679 b/s, 51 kbps. The esds declares 48.
	const uint Frames = 100;
	const uint Ticks = Frames * 2048;
	const int Kbps = 51;

	// AudioSpecificConfig, MSB first (ISO/IEC 14496-3 §1.6.2.1; samplingFrequencyIndex 7 is 22,050 Hz and 4 is 44,100 Hz):
	//   implicit SBR:        00010 0111 0010 000              AAC LC, 22,050 Hz, 2 channels, GASpecificConfig 000
	//   implicit SBR and PS: 00010 0111 0001 000              AAC LC, 22,050 Hz, 1 channel
	//   hierarchical SBR:    00101 0111 0010 0100 00010 000   SBR, 22,050 Hz, 2 channels, extension 44,100 Hz, AAC LC
	//   hierarchical PS:     11101 0111 0001 0100 00010 000   PS, 22,050 Hz, 1 channel, extension 44,100 Hz, AAC LC
	//   backward compatible: 00010 0111 0010 000 01010110111 00101 1 0100
	//                        AAC LC config, then syncExtensionType 0x2B7, SBR, sbrPresentFlag, extension 44,100 Hz
	internal static readonly (string Name, byte[] Config)[] Signalling = [
		("implicit SBR", [0x13, 0x90]),
		("implicit SBR and PS", [0x13, 0x88]),
		("hierarchical SBR", [0x2B, 0x92, 0x08, 0x00]),
		("hierarchical PS", [0xEB, 0x8A, 0x08, 0x00]),
		("backward compatible SBR", [0x13, 0x90, 0x56, 0xE5, 0xA0]),
	];

	/// <summary>An M4A whose mp4a entry says 44,100 Hz and 2 channels, with <paramref name="config"/> in its esds.</summary>
	/// <remarks>
	/// <paramref name="payload"/> is the size of the mdat: the 30,000 bytes the sample sizes add up to, which the
	/// measured bitrate needs, or a few bytes for a test that reads every prefix of the file and has no use for
	/// thousands of prefixes that differ only in how much zero-filled media they hold.
	/// </remarks>
	internal static byte[] HeAac (byte[] config, int payload = (int)Frames * 300) =>
		Mp4LayoutBuilder.Movie (44100, Ticks, [
			Mp4LayoutBuilder.Track (1, "soun", 44100, Ticks, Ticks,
				TestBuilders.Mp4.CreateAudioSampleEntry ("mp4a", 44100, 2, TestBuilders.Mp4.CreateAacEsds (config, 48000, 48000)),
				[TestBuilders.Mp4.CreateTimeToSampleBox ((Frames, 2048)), TestBuilders.Mp4.CreateSampleSizeBox (300, new uint[Frames]), .. Mp4LayoutBuilder.NoChunks ()]),
		], payload);

	public static IEnumerable<object[]> SignallingByEntry =>
		from row in Enumerable.Range (0, Signalling.Length)
		from entry in ReadEntry.All
		select new object[] { row, entry.Name };

	[TestMethod]
	[DynamicData (nameof (SignallingByEntry))]
	public void Read_HeAac_ReportsTheOutputRateAndChannels (int row, string entry)
	{
		var bytes = HeAac (Signalling[row].Config);
		var files = new MockFileSystem ();
		files.AddFile ("a.m4a", bytes);

		var (file, error) = ReadEntry.Named (entry).Read (bytes, "a.m4a", files, typeof (Mp4File));

		Assert.IsNotNull (file, error);
		var properties = ((Mp4File)file).Properties;
		(file as IDisposable)?.Dispose ();
		var what = $"{Signalling[row].Name}, {entry}";
		Assert.AreEqual (44100, properties.SampleRate, what);
		Assert.AreEqual (2, properties.Channels, what);
		Assert.AreEqual ("AAC", properties.Codec, what);
		Assert.AreEqual (Kbps, properties.Bitrate, what);
		Assert.AreEqual (Ticks / 44100.0, properties.Duration.TotalSeconds, 0.0005, what);
		Assert.AreEqual (0, properties.BitsPerSample, what);
	}

	[TestMethod]
	public void Read_HeAac_EveryTruncationAndByteFlipOfTheEsds_NeverThrows ()
	{
		foreach (var (_, config) in Signalling) {
			var valid = HeAac (config, payload: 16);
			var esds = valid.AsSpan ().IndexOf ("esds"u8);

			void Read (byte[] data)
			{
				_ = Mp4File.Read (data);
				using var stream = new MemoryStream (data);
				_ = MediaFile.Read (stream, "a.m4a");
			}

			Hostile.EveryTruncation (valid, Read);
			Hostile.ByteFlips (valid, Read, start: esds - 4, length: 48);
		}
	}
}
