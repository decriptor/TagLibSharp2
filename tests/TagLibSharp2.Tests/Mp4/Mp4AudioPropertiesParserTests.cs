// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Mp4;

namespace TagLibSharp2.Tests.Mp4;

/// <summary>
/// Unit tests for Mp4AudioPropertiesParser (standalone parser tests).
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Mp4")]
public class Mp4AudioPropertiesParserTests
{
	[TestMethod]
	public void Parse_ValidAacFile_ExtractsDuration ()
	{
		var mp4Data = CreateMinimalAacMp4 (duration: TimeSpan.FromSeconds (180), timescale: 1000);

		var properties = Mp4AudioPropertiesParser.Parse (mp4Data);

		Assert.IsTrue (properties.IsValid);
		Assert.IsTrue (Math.Abs ((properties.Duration - TimeSpan.FromSeconds (180)).TotalSeconds) < 1);
	}

	[TestMethod]
	public void Parse_ValidAacFile_ExtractsSampleRate ()
	{
		var mp4Data = CreateMinimalAacMp4 (sampleRate: 44100);

		var properties = Mp4AudioPropertiesParser.Parse (mp4Data);

		Assert.AreEqual (44100, properties.SampleRate);
	}

	[TestMethod]
	public void Parse_ValidAacFile_ExtractsChannels ()
	{
		var mp4Data = CreateMinimalAacMp4 (channels: 2);

		var properties = Mp4AudioPropertiesParser.Parse (mp4Data);

		Assert.AreEqual (2, properties.Channels);
	}

	[TestMethod]
	public void Parse_ValidAlacFile_ExtractsSampleRate ()
	{
		var mp4Data = CreateMinimalAlacMp4 (sampleRate: 48000);

		var properties = Mp4AudioPropertiesParser.Parse (mp4Data);

		Assert.AreEqual (48000, properties.SampleRate);
	}

	[TestMethod]
	public void Parse_ValidAlacFile_ExtractsChannels ()
	{
		var mp4Data = CreateMinimalAlacMp4 (channels: 2);

		var properties = Mp4AudioPropertiesParser.Parse (mp4Data);

		Assert.AreEqual (2, properties.Channels);
	}

	[TestMethod]
	public void Parse_ValidAlacFile_ExtractsBitsPerSample ()
	{
		var mp4Data = CreateMinimalAlacMp4 (bitsPerSample: 24);

		var properties = Mp4AudioPropertiesParser.Parse (mp4Data);

		Assert.AreEqual (24, properties.BitsPerSample);
	}

	[TestMethod]
	public void Parse_EmptyData_ReturnsEmpty ()
	{
		var properties = Mp4AudioPropertiesParser.Parse (ReadOnlySpan<byte>.Empty);

		Assert.IsFalse (properties.IsValid);
	}

	[TestMethod]
	public void Parse_NoMoovBox_ReturnsEmpty ()
	{
		var data = CreateFtypBox ();

		var properties = Mp4AudioPropertiesParser.Parse (data);

		Assert.IsFalse (properties.IsValid);
	}

	/// <summary>
	/// Creates a minimal AAC MP4 file for testing.
	/// </summary>
	private static byte[] CreateMinimalAacMp4 (
		TimeSpan? duration = null,
		uint timescale = 1000,
		int sampleRate = 44100,
		int channels = 2)
	{
		var durationValue = duration ?? TimeSpan.FromSeconds (60);
		var durationUnits = (uint)(durationValue.TotalSeconds * timescale);

		// Audio Specific Config (2 bytes)
		// Bits: audioObjectType(5) + samplingFrequencyIndex(4) + channelConfiguration(4) + ...
		var samplingFrequencyIndex = GetSamplingFrequencyIndex (sampleRate);
		var audioObjectType = 2; // AAC-LC
		var channelConfiguration = channels;
		var asc = (ushort)((audioObjectType << 11) | (samplingFrequencyIndex << 7) | (channelConfiguration << 3));

		var esds = TestBuilders.Mp4.CreateAacEsds (256000, 128000, asc);
		return CreateMovie (timescale, durationUnits, TestBuilders.Mp4.CreateAudioSampleEntry ("mp4a", (uint)sampleRate, (ushort)channels, esds));
	}

	/// <summary>
	/// Creates a minimal ALAC MP4 file for testing.
	/// </summary>
	private static byte[] CreateMinimalAlacMp4 (
		int sampleRate = 44100,
		int channels = 2,
		int bitsPerSample = 16)
	{
		// The cookie as this test has always written it: frame_length, a 32-bit compatible_version, then the fields
		// of an ALAC specific config with no version and flags ahead of them.
		var cookie = new BinaryDataBuilder ()
			.AddUInt32BE (4096).AddUInt32BE (0)
			.Add ((byte)bitsPerSample).Add ((byte)40).Add ((byte)10).Add ((byte)14).Add ((byte)channels)
			.AddUInt16BE (255).AddUInt32BE (0).AddUInt32BE (0).AddUInt32BE ((uint)sampleRate)
			.ToArray ();
		return CreateMovie (1000, 60000, TestBuilders.Mp4.CreateAudioSampleEntry (
			"alac", (uint)sampleRate, (ushort)channels, TestBuilders.Mp4.CreateBox ("alac", cookie), (ushort)bitsPerSample));
	}

	// ftyp, then a moov of a truncated mvhd (its timescale and duration, then 68 zero bytes) and one audio trak whose
	// dref is empty and whose stsd holds sampleEntry.
	private static byte[] CreateMovie (uint timescale, uint duration, byte[] sampleEntry)
	{
		var mvhd = new BinaryDataBuilder ().AddUInt32BE (0).AddUInt32BE (0).AddUInt32BE (timescale).AddUInt32BE (duration).AddZeros (68).ToArray ();
		var stbl = TestBuilders.Mp4.CreateContainerBox ("stbl", TestBuilders.Mp4.CreateEntryListBox ("stsd", sampleEntry));
		var minf = TestBuilders.Mp4.CreateContainerBox (
			"minf",
			TestBuilders.Mp4.CreateSmhd (),
			TestBuilders.Mp4.CreateContainerBox ("dinf", TestBuilders.Mp4.CreateEntryListBox ("dref")),
			stbl);
		var mdia = TestBuilders.Mp4.CreateContainerBox (
			"mdia",
			TestBuilders.Mp4.CreateMdhd (timescale, duration),
			TestBuilders.Mp4.CreateHdlr ("soun", "SoundHandler"),
			minf);
		return [
			.. CreateFtypBox (),
			.. TestBuilders.Mp4.CreateContainerBox ("moov", TestBuilders.Mp4.CreateFullBox ("mvhd", 0, 0, mvhd), TestBuilders.Mp4.CreateContainerBox ("trak", mdia)),
		];
	}

	private static byte[] CreateFtypBox () =>
		TestBuilders.Mp4.CreateFtyp ("M4A ", 0, "M4A ", "mp42", "isom");

	private static int GetSamplingFrequencyIndex (int sampleRate)
	{
		return sampleRate switch {
			96000 => 0,
			88200 => 1,
			64000 => 2,
			48000 => 3,
			44100 => 4,
			32000 => 5,
			24000 => 6,
			22050 => 7,
			16000 => 8,
			12000 => 9,
			11025 => 10,
			8000 => 11,
			7350 => 12,
			_ => 4 // default to 44100
		};
	}
}
