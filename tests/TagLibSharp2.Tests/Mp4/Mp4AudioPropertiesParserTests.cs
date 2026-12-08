// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Mp4;
using TagLibSharp2.Tests.Kit.Contracts;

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

	// The cookie and the AudioSampleEntry disagree, so a fallback to the sample entry cannot pass. #294 reads the cookie
	// one byte early and rejects it, and the parser then reports the sample entry.
	[ContractTestMethod]
	[DataRow ("sample rate", 48000, 44100)]
	[DataRow ("channels", 1, 2)]
	[DataRow ("bits", 24, 16)]
	[KnownFailure (294, "sample rate|channels|bits", "*", Expect = "reads the sample entry",
		Why = "the cookie is read one byte early, so a real file's cookie is rejected and the sample entry is used")]
	public void Parse_ValidAlacFile_ReadsTheCookie (string field, int cookie, int entry)
	{
		var mp4Data = field switch {
			"channels" => CreateMinimalAlacMp4 (sampleRate: 44100, channels: entry, bitsPerSample: 16, cookieChannels: (byte)cookie),
			"bits" => CreateMinimalAlacMp4 (sampleRate: 44100, channels: 2, bitsPerSample: entry, cookieBits: (byte)cookie),
			_ => CreateMinimalAlacMp4 (sampleRate: entry, channels: 2, bitsPerSample: 16, cookieRate: (uint)cookie),
		};

		var properties = Mp4AudioPropertiesParser.Parse (mp4Data);
		var got = field switch {
			"channels" => properties.Channels,
			"bits" => properties.BitsPerSample,
			_ => properties.SampleRate,
		};

		// Only the sample-entry fallback is #294. Any other value is a different failure.
		var detail = got == entry
			? $"{field} reads the sample entry ({got}), not the cookie ({cookie})"
			: $"{field} reads {got}, not the cookie ({cookie})";
		Assert.AreEqual (cookie, got, detail);
	}

	// No cookie: the sample entry is what the parser has. A rejected cookie must not be the only path that reads these.
	[TestMethod]
	public void Parse_AlacWithoutACookie_UsesTheSampleEntry ()
	{
		var mp4Data = CreateMovie (1000, 60000, TestBuilders.Mp4.CreateAudioSampleEntry ("alac", 48000, 2, [], 24));

		var properties = Mp4AudioPropertiesParser.Parse (mp4Data);

		Assert.AreEqual (48000, properties.SampleRate);
		Assert.AreEqual (2, properties.Channels);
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
		int bitsPerSample = 16,
		uint? cookieRate = null,
		byte? cookieChannels = null,
		byte? cookieBits = null)
	{
		return CreateMovie (1000, 60000, TestBuilders.Mp4.CreateAudioSampleEntry (
			"alac", (uint)sampleRate, (ushort)channels,
			TestBuilders.Mp4.CreateAlacCookieBox (cookieRate ?? (uint)sampleRate, cookieChannels ?? (byte)channels, cookieBits ?? (byte)bitsPerSample),
			(ushort)bitsPerSample));
	}

	// ftyp, then a moov of a truncated mvhd (its timescale and duration, then 68 zero bytes) and one audio trak whose
	// dref is empty and whose stsd holds sampleEntry.
	private static byte[] CreateMovie (uint timescale, uint duration, byte[] sampleEntry)
	{
		using var mvhdBuilder = new BinaryDataBuilder ();
		var mvhd = mvhdBuilder.AddUInt32BE (0).AddUInt32BE (0).AddUInt32BE (timescale).AddUInt32BE (duration).AddZeros (68).ToArray ();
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
