// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Mp4;
using TagLibSharp2.Tests.Kit;

namespace TagLibSharp2.Tests.Mp4;

[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Mp4")]
public class AlacMagicCookieTests
{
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
}
