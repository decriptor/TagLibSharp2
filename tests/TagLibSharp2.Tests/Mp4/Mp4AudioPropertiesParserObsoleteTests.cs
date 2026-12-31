// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Mp4;
using TagLibSharp2.Tests.Kit;
using TagLibSharp2.Tests.Kit.Builders;

namespace TagLibSharp2.Tests.Mp4;

/// <summary>
/// <c>Mp4AudioPropertiesParser.Parse</c> is obsolete (#334) and keeps its own reader, so what it returned in 0.7.0 it
/// still returns. Each value here is a literal that the 0.7.0 parser gives for the same bytes: the tests pass on
/// main (6cde0957) but for the one that looks for the attribute and the <c>Mp4File</c> half of the stz2 one.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Mp4")]
public class Mp4AudioPropertiesParserObsoleteTests
{
#pragma warning disable CS0618 // the subject of these tests is the obsolete method
	[TestMethod]
	public void Parse_AacLc_ReadsTheEsds ()
	{
		// mp4a at 44,100 Hz and 2 channels, an AudioSpecificConfig of AAC LC, 44,100 Hz, 2 channels (0x1210), avgBitrate
		// 128,000, no sample table, mdhd 5 s.
		var bytes = Mp4LayoutBuilder.Movie (1000, 5000, [
			Mp4LayoutBuilder.Track (1, "soun", 44100, 220500, 5000,
				TestBuilders.Mp4.CreateAudioSampleEntry ("mp4a", 44100, 2, TestBuilders.Mp4.CreateAacEsds (256000, 128000, 0x1210)), []),
		], 16);

		var properties = Mp4AudioPropertiesParser.Parse (bytes);

		Assert.AreEqual (new AudioProperties (TimeSpan.FromSeconds (5), 128, 44100, 0, 2, "AAC-LC"), properties);
	}

	[TestMethod]
	public void Parse_HeAacWithImplicitSbrAndPs_ReportsTheCoreCodersRateAndChannel ()
	{
		// The file plays 44,100 Hz stereo, which the sample entry and Mp4File say; the AudioSpecificConfig holds the
		// AAC LC core, 22,050 Hz and 1 channel, and that is what this parser reports. 51 kbps: 30,000 bytes in 4.644 s.
		var properties = Mp4AudioPropertiesParser.Parse (Mp4HeAacTests.HeAac (Mp4HeAacTests.Signalling[1].Config));

		Assert.AreEqual (22050, properties.SampleRate);
		Assert.AreEqual (1, properties.Channels);
		Assert.AreEqual ("AAC-LC", properties.Codec);
		Assert.AreEqual (51, properties.Bitrate);
		Assert.AreEqual (0, properties.BitsPerSample);
		Assert.AreEqual (204800 / 44100.0, properties.Duration.TotalSeconds, 0.0005);
	}

	[TestMethod]
	public void Parse_PcmInQuickTime_NamesTheSampleEntryAndItsBits ()
	{
		// QuickTime's little-endian 16-bit PCM, "sowt": 44,100 frames of 4 bytes in 1 s, 1,411 kbps.
		var bytes = Mp4LayoutBuilder.Movie (44100, 44100, [
			Mp4LayoutBuilder.Track (1, "soun", 44100, 44100, 44100,
				TestBuilders.Mp4.CreateAudioSampleEntry ("sowt", 44100, 2, []),
				[TestBuilders.Mp4.CreateTimeToSampleBox ((44100, 1)), TestBuilders.Mp4.CreateFullBox ("stsz", 0, 0, [0, 0, 0, 4, 0, 0, 0xAC, 0x44]), .. Mp4LayoutBuilder.NoChunks ()]),
		], 176400);

		var properties = Mp4AudioPropertiesParser.Parse (bytes);

		Assert.AreEqual (new AudioProperties (TimeSpan.FromSeconds (1), 1411, 44100, 16, 2, "sowt"), properties);
	}

	[TestMethod]
	public void Parse_Alac_ReadsTheMagicCookie ()
	{
		// The entry says 11,025 Hz, 1 channel, 8 bits; the cookie 48,000 Hz, 6 channels, 24 bits, avgBitRate 1,536,000.
		var bytes = Mp4LayoutBuilder.Movie (1000, 60000, [
			Mp4LayoutBuilder.Track (1, "soun", 1000, 60000, 60000,
				TestBuilders.Mp4.CreateAudioSampleEntry ("alac", 11025, 1, TestBuilders.Mp4.CreateAlacCookieBox (48000, 6, 24, 0x177000), 8), []),
		], 16);

		var properties = Mp4AudioPropertiesParser.Parse (bytes);

		Assert.AreEqual (new AudioProperties (TimeSpan.FromSeconds (60), 1536, 48000, 24, 6, "ALAC"), properties);
	}

	[TestMethod]
	public void Parse_CompactSampleSizes_AreNotRead ()
	{
		// stz2 is read by Mp4File (#342), not here: the esds bitrate, 128, stands, where the sizes measure 60.
		var bytes = Mp4LayoutBuilder.Movie (1000, 100, [
			Mp4LayoutBuilder.Track (1, "soun", 1000, 100, 100,
				TestBuilders.Mp4.CreateAudioSampleEntry ("mp4a", 44100, 2, TestBuilders.Mp4.CreateAacEsds ()),
				[TestBuilders.Mp4.CreateTimeToSampleBox ((5, 20)), TestBuilders.Mp4.CreateCompactSampleSizeBox (8, 200, 100, 255, 45, 150), .. Mp4LayoutBuilder.NoChunks ()]),
		], 750);

		Assert.AreEqual (128, Mp4AudioPropertiesParser.Parse (bytes).Bitrate);
		Assert.AreEqual (60, Mp4File.Read (bytes).File!.Properties.Bitrate);
	}

	[TestMethod]
	public void Parse_HybridFragmented_CountsMoovAndFragments ()
	{
		// 50 samples of 960 ticks at 48,000 Hz and 100 bytes in moov (1 s) and 50 in each of 4 fragments: 5 s and
		// 25,000 bytes, 40 kbps.
		var properties = Mp4AudioPropertiesParser.Parse (Mp4LayoutBuilder.HybridFragmented (48000, 960, 50, 100, 4, 50));

		Assert.AreEqual (TimeSpan.FromSeconds (5), properties.Duration);
		Assert.AreEqual (40, properties.Bitrate);
	}

	[TestMethod]
	public void Parse_FragmentedWithAnStszShorterThanItsCount_StillAddsTheHeaderAndTheFragments ()
	{
		// The stsz declares a sample and holds none. Mp4File no longer takes that for a hybrid (#342); this parser goes by
		// the count, as in 0.7.0: 1 s of mvhd and 1 s of fragment.
		var bytes = Mp4LayoutBuilder.Movie (1000, 1000, [
			Mp4LayoutBuilder.Track (1, "soun", 1000, 0, 0,
				TestBuilders.Mp4.CreateAudioSampleEntry ("mp4a", 44100, 2, []),
				[TestBuilders.Mp4.CreateTimeToSampleBox (), TestBuilders.Mp4.CreateFullBox ("stsz", 0, 0, [0, 0, 0, 0, 0, 0, 0, 1]), .. Mp4LayoutBuilder.NoChunks ()]),
		], 64, Mp4LayoutBuilder.Mvex (1), [Mp4LayoutBuilder.Fragment (1, 1, 50, 20, 1)]);

		Assert.AreEqual (TimeSpan.FromSeconds (2), Mp4AudioPropertiesParser.Parse (bytes).Duration);
	}

	[TestMethod]
	public void Parse_TwoTrexForTheAudioTrack_TheLastStillGivesTheDefaults ()
	{
		// Mp4File reads the first trex of a track now (#402); this parser reads the last, as in 0.7.0, which gives these
		// values for these bytes: 50 samples of 2,400 ticks and 300 bytes, then of 960 ticks and 100 bytes, at 48,000 Hz.
		var lastIsLonger = Mp4AudioPropertiesParser.Parse (Mp4TrackExtendsTests.Audio ((1, 960, 100), (1, 2400, 300)));
		var lastIsShorter = Mp4AudioPropertiesParser.Parse (Mp4TrackExtendsTests.Audio ((1, 2400, 300), (2, 4800, 150), (1, 960, 100)));

		Assert.AreEqual (TimeSpan.FromSeconds (2.5), lastIsLonger.Duration);
		Assert.AreEqual (48, lastIsLonger.Bitrate);
		Assert.AreEqual (TimeSpan.FromSeconds (1), lastIsShorter.Duration);
		Assert.AreEqual (40, lastIsShorter.Bitrate);
	}

	[TestMethod]
	public void Parse_DataThatIsNoMp4_IsEmpty ()
	{
		Assert.AreEqual (AudioProperties.Empty, Mp4AudioPropertiesParser.Parse ([]));
		Assert.AreEqual (AudioProperties.Empty, Mp4AudioPropertiesParser.Parse (TestBuilders.Mp4.CreateFtyp ("M4A ", 0, "M4A ")));
	}

	[TestMethod]
	public void Parse_EveryTruncationAndByteFlip_NeverThrows ()
	{
		var valid = Mp4HeAacTests.HeAac (Mp4HeAacTests.Signalling[2].Config, payload: 16);
		var esds = valid.AsSpan ().IndexOf ("esds"u8);

		Hostile.EveryTruncation (valid, data => _ = Mp4AudioPropertiesParser.Parse (data));
		Hostile.ByteFlips (valid, data => _ = Mp4AudioPropertiesParser.Parse (data), start: esds - 4, length: 48);
	}
#pragma warning restore CS0618

	[TestMethod]
	public void Parse_IsObsolete_AndPointsAtMp4File ()
	{
		var parse = typeof (Mp4AudioPropertiesParser).GetMethod ("Parse")!;

		var obsolete = (ObsoleteAttribute?)Attribute.GetCustomAttribute (parse, typeof (ObsoleteAttribute));

		Assert.IsNotNull (obsolete);
		Assert.IsFalse (obsolete.IsError);
		StringAssert.Contains (obsolete.Message, "Mp4File.Read (data).File?.Properties ?? AudioProperties.Empty");
		StringAssert.Contains (obsolete.Message, "HE-AAC");
	}

	// The expression the [Obsolete] message and the CHANGELOG give, as a caller would write it: this file compiles
	// with nullable analysis on and warnings as errors, so a replacement that dereferenced a null File would not build.
	static AudioProperties Replacement (ReadOnlySpan<byte> data) =>
		Mp4File.Read (data).File?.Properties ?? AudioProperties.Empty;

	[TestMethod]
	public void RecommendedReplacement_ReturnsEmptyWhereParseDid_AndTheFilesPropertiesOtherwise ()
	{
		var valid = Mp4HeAacTests.HeAac (Mp4HeAacTests.Signalling[1].Config);

		Assert.AreEqual (AudioProperties.Empty, Replacement ([]));
		Assert.AreEqual (AudioProperties.Empty, Replacement (TestBuilders.Mp4.CreateFtyp ("M4A ", 0, "M4A ")));
		Assert.AreEqual (AudioProperties.Empty, Replacement ([0xFF, 0xFB, 0x90, 0x00, 1, 2, 3, 4, 5, 6, 7, 8]));
		Assert.AreEqual (44100, Replacement (valid).SampleRate);
		Assert.AreEqual (2, Replacement (valid).Channels);
	}
}
