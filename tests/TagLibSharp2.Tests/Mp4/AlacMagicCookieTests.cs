// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Mp4;
using TagLibSharp2.Tests.Kit;
using TagLibSharp2.Tests.Kit.Contracts;

namespace TagLibSharp2.Tests.Mp4;

/// <summary>
/// The ALAC magic cookie: an "alac" full box (version and flags) holding ALACSpecificConfig, whose frame length,
/// compatible version, bit depth, rice parameters, channel count, max run, max frame bytes, average bitrate and sample
/// rate sit at body offsets 4, 8, 9, 10-12, 13, 14, 16, 20 and 24.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Mp4")]
public sealed class AlacMagicCookieTests
{
	[ContractTestMethod]
	[DataRow ("24-bit stereo at 48 kHz")]
	public void Parse_ReadsEachFieldWhereTheMagicCookieHasIt (string cookie)
	{
		var box = TestBuilders.Mp4.CreateAlacCookieBox (48000, 2, 24, averageBitrate: 1_536_000);

		var config = AlacMagicCookie.Parse (box.AsSpan (8));

		var parsed = config is { } c ? $"{c.SampleSize} bits, {c.Channels} channels, {c.AvgBitrate} bps, {c.SampleRate} Hz" : "null";
		Assert.AreEqual ("24 bits, 2 channels, 1536000 bps, 48000 Hz", parsed, $"{cookie}: parses the cookie as {parsed}");
	}

	// The body of the 'alac' box of alac/sintel-trailer.m4a: version/flags, then ALACSpecificConfig.
	static readonly byte[] SintelCookie = [
		0, 0, 0, 0,
		0, 0, 0x10, 0x00, // frameLength
		0, 0x10, 0x28, 0x0a, 0x0e, 0x02, // compatibleVersion, bitDepth, pb, mb, kb, numChannels
		0, 0, // maxRun
		0, 0, 0x40, 0x04, // maxFrameBytes
		0, 0x17, 0x70, 0x00, // avgBitRate
		0, 0, 0xbb, 0x80 // sampleRate
	];

	[TestMethod]
	public void Parse_SintelCookie_ReadsEveryField ()
	{
		var config = AlacMagicCookie.Parse (SintelCookie);

		Assert.IsNotNull (config);
		Assert.AreEqual (16, config.Value.SampleSize);
		Assert.AreEqual (2, config.Value.Channels);
		Assert.AreEqual (0x177000u, config.Value.AvgBitrate);
		Assert.AreEqual (48000, config.Value.SampleRate);
	}

	[TestMethod]
	public void Parse_TrailingBytes_AreIgnored ()
	{
		var data = SintelCookie.Concat (new byte[] { 0, 0, 0, 0x18, (byte)'c', (byte)'h', (byte)'a', (byte)'n' }).ToArray ();

		var config = AlacMagicCookie.Parse (data);

		Assert.AreEqual (48000, config!.Value.SampleRate);
	}

	[TestMethod]
	public void ParseSpecificConfig_WithoutVersionFlags_ReadsEveryField ()
	{
		var config = AlacMagicCookie.ParseSpecificConfig (SintelCookie.AsSpan (4));

		Assert.AreEqual (0x177000u, config!.Value.AvgBitrate);
		Assert.AreEqual (48000, config.Value.SampleRate);
	}

	[TestMethod]
	public void Parse_EveryPrefixShorterThanACookie_ReturnsNull ()
	{
		for (var length = 0; length < SintelCookie.Length; length++)
			Assert.IsNull (AlacMagicCookie.Parse (SintelCookie.AsSpan (0, length)), $"length {length}");
	}

	// Hostile rows: offset in the box body, hostile value.
	[TestMethod]
	[DataRow (9, (byte)0, DisplayName = "BitDepth0")]
	[DataRow (9, (byte)8, DisplayName = "BitDepth8")]
	[DataRow (9, (byte)255, DisplayName = "BitDepth255")]
	[DataRow (13, (byte)0, DisplayName = "Channels0")]
	[DataRow (13, (byte)9, DisplayName = "Channels9")]
	[DataRow (13, (byte)255, DisplayName = "Channels255")]
	public void Parse_HostileField_ReturnsNull (int offset, byte value)
	{
		var data = (byte[])SintelCookie.Clone ();
		data[offset] = value;

		Assert.IsNull (AlacMagicCookie.Parse (data));
	}

	[TestMethod]
	public void Hostile_EveryByteFlip_NeverThrows ()
	{
		for (var i = 0; i < SintelCookie.Length; i++) {
			for (var value = 0; value < 256; value++) {
				var data = (byte[])SintelCookie.Clone ();
				data[i] = (byte)value;
				_ = AlacMagicCookie.Parse (data);
				_ = AlacMagicCookie.ParseEntryBoxes (data);
			}
		}
	}

	[TestMethod]
	public void Parse_MaxValues_DoNotThrow ()
	{
		var data = (byte[])SintelCookie.Clone ();
		for (var i = 14; i < data.Length; i++)
			data[i] = 0xff;
		data[13] = 2;

		var config = AlacMagicCookie.Parse (data);

		Assert.IsNotNull (config);
		Assert.AreEqual (uint.MaxValue, config.Value.AvgBitrate);
	}

	[TestMethod]
	[DataRow ("alac/sintel-trailer.m4a", 748, 48000, 16)] // ffprobe: 747634 bps
	[DataRow ("alac/tearsofsteel-24bit-20s.m4a", 1592, 48000, 24)] // ffprobe: 1591809 bps
	public void Read_RealAlacFile_TakesPropertiesFromTheCookieAndTheMeasuredBitrate (string sample, int bitrate, int sampleRate, int bits)
	{
		var result = Mp4File.Read (File.ReadAllBytes (Corpus.Sample (sample)));

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (bitrate, result.File!.Properties.Bitrate, bitrate * 0.03);
		Assert.AreEqual (sampleRate, result.File.Properties.SampleRate);
		Assert.AreEqual (bits, result.File.Properties.BitsPerSample);
		Assert.AreEqual (2, result.File.Properties.Channels);
	}

	[TestMethod]
	[DataRow (1, 16)]
	[DataRow (2, 36)]
	public void Mp4AudioPropertiesParser_QuickTimeSoundSampleDescriptionV1AndV2_SkipsExtensionBeforeWave (int version, int extraBytes)
	{
		// Build an ALAC sample entry with QuickTime Sound Sample Description v1 (+16) or v2 (+36) extension
		// followed by a QuickTime 'wave' box holding a 24-bit 96 kHz ALAC cookie.
		var cookie = (byte[])SintelCookie.Clone ();
		cookie[9] = 24; // bitDepth = 24
		cookie[24] = 0; cookie[25] = 1; cookie[26] = 0x77; cookie[27] = 0x00; // sampleRate = 96000
		var wave = TestBuilders.Mp4.CreateBox ("wave", TestBuilders.Mp4.CreateBox ("alac", cookie));

		var entryHeader = new byte[28 + extraBytes];
		entryHeader[7] = 1; // data_reference_index = 1
		entryHeader[9] = (byte)version; // QuickTime Sound Sample Description version
		entryHeader[17] = 2; // channels = 2
		entryHeader[19] = 16; // sampleSize = 16 (cookie overrides to 24)
		entryHeader[24] = 0xAC; entryHeader[25] = 0x44; // sampleRate = 44100 (cookie overrides to 96000)
		var alacEntry = TestBuilders.Mp4.CreateBox ("alac", [.. entryHeader, .. wave]);

		var stsd = TestBuilders.Mp4.CreateBox ("stsd", [0, 0, 0, 0, 0, 0, 0, 1, .. alacEntry]);
		var stbl = TestBuilders.Mp4.CreateBox ("stbl", stsd);
		var minf = TestBuilders.Mp4.CreateBox ("minf", stbl);
		var mdhdBody = new byte[24];
		mdhdBody[13] = 0x01; mdhdBody[14] = 0x77; mdhdBody[15] = 0x00; // timescale = 96000
		mdhdBody[17] = 0x02; mdhdBody[18] = 0xEE; mdhdBody[19] = 0x00; // duration = 192000 (2 s)
		var mdhd = TestBuilders.Mp4.CreateBox ("mdhd", mdhdBody);
		var hdlrBody = new byte[24];
		"soun"u8.CopyTo (hdlrBody.AsSpan (8));
		var hdlr = TestBuilders.Mp4.CreateBox ("hdlr", hdlrBody);
		var mdia = TestBuilders.Mp4.CreateBox ("mdia", [.. mdhd, .. hdlr, .. minf]);
		var trak = TestBuilders.Mp4.CreateBox ("trak", mdia);
		var mvhdBody = new byte[100];
		mvhdBody[14] = 0x03; mvhdBody[15] = 0xE8; // timescale = 1000
		mvhdBody[18] = 0x07; mvhdBody[19] = 0xD0; // duration = 2000 (2 s)
		var mvhd = TestBuilders.Mp4.CreateBox ("mvhd", mvhdBody);
		var moov = TestBuilders.Mp4.CreateBox ("moov", [.. mvhd, .. trak]);
		var ftyp = TestBuilders.Mp4.CreateBox ("ftyp", [.. "qt  "u8, 0, 0, 0, 0, .. "qt  "u8]);
		byte[] file = [.. ftyp, .. moov];

		var fromFile = Mp4File.Read (file).File!.Properties;
		var fromParser = Mp4AudioPropertiesParser.Parse (file);

		Assert.AreEqual (24, fromFile.BitsPerSample);
		Assert.AreEqual (96000, fromFile.SampleRate);
		Assert.AreEqual (fromFile.BitsPerSample, fromParser.BitsPerSample);
		Assert.AreEqual (fromFile.SampleRate, fromParser.SampleRate);
		Assert.AreEqual (fromFile.Channels, fromParser.Channels);
		Assert.AreEqual (fromFile.Bitrate, fromParser.Bitrate);
	}
}
