// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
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

	// The cookie and the AudioSampleEntry disagree, so a fallback to the sample entry cannot pass (#294).
	[ContractTestMethod]
	[DataRow ("sample rate", 48000, 44100)]
	[DataRow ("channels", 1, 2)]
	[DataRow ("bits", 24, 16)]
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
	[DataRow (false)]
	[DataRow (true)]
	public void Parse_AlacCookie_ReadsEveryFieldAtItsOffset (bool wrapInWave)
	{
		var mp4Data = CreateMinimalAlacMp4 (sampleRate: 48000, channels: 6, bitsPerSample: 24, avgBitrate: 0x177000, wrapInWave: wrapInWave);

		var properties = Mp4AudioPropertiesParser.Parse (mp4Data);

		Assert.AreEqual (1536, properties.Bitrate); // no sample table: the cookie is the fallback
		Assert.AreEqual (48000, properties.SampleRate);
		Assert.AreEqual (6, properties.Channels);
		Assert.AreEqual (24, properties.BitsPerSample);
		Assert.AreEqual ("ALAC", properties.Codec);
	}

	[TestMethod]
	[DataRow (false)]
	[DataRow (true)]
	public void Read_AlacCookie_FileTakesBitrateAndFormatFromTheCookie (bool wrapInWave)
	{
		var mp4Data = CreateMinimalAlacMp4 (sampleRate: 48000, channels: 6, bitsPerSample: 24, avgBitrate: 0x177000, wrapInWave: wrapInWave);

		var result = Mp4File.Read (mp4Data);

		Assert.IsTrue (result.IsSuccess);
		var properties = result.File!.Properties;
		Assert.AreEqual (1536, properties.Bitrate); // no sample table: the cookie is the fallback
		Assert.AreEqual (48000, properties.SampleRate);
		Assert.AreEqual (6, properties.Channels);
		Assert.AreEqual (24, properties.BitsPerSample);
	}

	[TestMethod]
	[DataRow (false)]
	[DataRow (true)]
	public void Hostile_EveryTruncationOfAnAlacFile_NeverThrows (bool wrapInWave)
	{
		var mp4Data = CreateMinimalAlacMp4 (sampleRate: 48000, avgBitrate: 0x177000, wrapInWave: wrapInWave);

		for (var length = 0; length <= mp4Data.Length; length++) {
			var truncated = mp4Data.AsSpan (0, length).ToArray ();
			_ = Mp4AudioPropertiesParser.Parse (truncated);
			_ = Mp4File.Read (truncated);
		}
	}

	// Where the inner 'alac' box of a built ALAC file starts: the second "alac" is the box inside the entry.
	static int InnerAlacBox (byte[] file)
	{
		var first = file.AsSpan ().IndexOf ("alac"u8);
		return first + 4 + file.AsSpan (first + 4).IndexOf ("alac"u8) - 4;
	}

	[TestMethod]
	[DataRow (4u, 0UL, DisplayName = "Size4")]
	[DataRow (7u, 0UL, DisplayName = "Size7")]
	[DataRow (0x7FFFFFFFu, 0UL, DisplayName = "Size0x7FFFFFFF")]
	[DataRow (0xFFFFFFFFu, 0UL, DisplayName = "Size0xFFFFFFFF")]
	[DataRow (1u, 1UL << 40, DisplayName = "LargeSize2Pow40")]
	[DataRow (1u, 0UL, DisplayName = "LargeSize0")]
	[DataRow (1u, 15UL, DisplayName = "LargeSize15")]
	public void Hostile_InnerAlacBoxSize_FallsBackToTheSampleEntry (uint size, ulong largeSize)
	{
		var mp4Data = CreateMinimalAlacMp4 (sampleRate: 48000, avgBitrate: 0x177000);
		var at = InnerAlacBox (mp4Data);
		BinaryPrimitives.WriteUInt32BigEndian (mp4Data.AsSpan (at), size);
		if (size == 1)
			BinaryPrimitives.WriteUInt64BigEndian (mp4Data.AsSpan (at + 8), largeSize);

		var parsed = Mp4AudioPropertiesParser.Parse (mp4Data);
		var read = Mp4File.Read (mp4Data);

		Assert.AreEqual (0, parsed.Bitrate);
		Assert.AreEqual (1, parsed.Channels);
		Assert.IsTrue (read.IsSuccess);
		Assert.AreEqual (0, read.File!.Properties.Bitrate);
		Assert.AreEqual (1, read.File.Properties.Channels);
	}

	[TestMethod]
	public void Hostile_InnerAlacBoxSizeZero_RunsToTheEndOfTheEntry ()
	{
		var mp4Data = CreateMinimalAlacMp4 (sampleRate: 48000, avgBitrate: 0x177000);
		BinaryPrimitives.WriteUInt32BigEndian (mp4Data.AsSpan (InnerAlacBox (mp4Data)), 0);

		Assert.AreEqual (1536, Mp4AudioPropertiesParser.Parse (mp4Data).Bitrate);
		Assert.AreEqual (1536, Mp4File.Read (mp4Data).File!.Properties.Bitrate);
	}

	[TestMethod]
	[DataRow (false)]
	[DataRow (true)]
	public void Hostile_ByteFlipsInAnAlacSampleEntry_NeverThrow (bool wrapInWave)
	{
		var mp4Data = CreateMinimalAlacMp4 (sampleRate: 48000, avgBitrate: 0x177000, wrapInWave: wrapInWave);
		var entry = mp4Data.AsSpan ().IndexOf ("alac"u8) - 4;
		byte[] values = [0, 1, 7, 8, 0x7f, 0x80, 0xff];

		for (var i = entry; i < mp4Data.Length; i++) {
			var original = mp4Data[i];
			foreach (var value in values) {
				mp4Data[i] = value;
				_ = Mp4AudioPropertiesParser.Parse (mp4Data);
				_ = Mp4File.Read (mp4Data);
			}

			mp4Data[i] = original;
		}
	}

	// stsz body: sample_size, sample_count, then one 32-bit size per sample when sample_size is 0.
	static byte[] Stsz (uint constant, uint count, params uint[] table)
	{
		var body = new byte[8 + table.Length * 4];
		BinaryPrimitives.WriteUInt32BigEndian (body.AsSpan (0), constant);
		BinaryPrimitives.WriteUInt32BigEndian (body.AsSpan (4), count);
		for (var i = 0; i < table.Length; i++)
			BinaryPrimitives.WriteUInt32BigEndian (body.AsSpan (8 + i * 4), table[i]);
		return body;
	}

	// 750 samples of 1000 bytes over the 60 s the built file lasts: 750000 bytes, 100 kbps. The cookie says 1536.
	public static IEnumerable<object[]> MeasuredStszBodies => [
		[Stsz (1000, 750)],
		[Stsz (0, 750, Enumerable.Repeat (1000u, 750).ToArray ())]
	];

	[TestMethod]
	[DynamicData (nameof (MeasuredStszBodies))]
	public void Alac_Bitrate_IsTheSampleBytesOverTheDuration (byte[] stszBody)
	{
		var mp4Data = CreateMinimalAlacMp4 (sampleRate: 48000, avgBitrate: 0x177000, stszBody: stszBody, mdatBytes: 750000);

		Assert.AreEqual (100, Mp4AudioPropertiesParser.Parse (mp4Data).Bitrate);
		Assert.AreEqual (100, Mp4File.Read (mp4Data).File!.Properties.Bitrate);
	}

	public static IEnumerable<object[]> HostileStszBodies => [
		[Stsz (0, uint.MaxValue)], // a count with no table
		[Stsz (0, 750, 10, 10)], // a truncated table
		[Stsz (uint.MaxValue, uint.MaxValue)], // a product past 2^63
		[Stsz (uint.MaxValue, 2)], // more bytes than the file holds
		[Stsz (0, 3, uint.MaxValue, uint.MaxValue, uint.MaxValue)], // a table that sums past the file
		[Stsz (1000, 0)], // no samples
		[new byte[] { 0, 0, 0 }], // shorter than its header
		[Array.Empty<byte> ()]
	];

	[TestMethod]
	[DynamicData (nameof (HostileStszBodies))]
	public void Hostile_Stsz_FallsBackToTheCookieBitrate (byte[] stszBody)
	{
		var mp4Data = CreateMinimalAlacMp4 (sampleRate: 48000, avgBitrate: 0x177000, stszBody: stszBody, mdatBytes: 1000);

		Assert.AreEqual (1536, Mp4AudioPropertiesParser.Parse (mp4Data).Bitrate);
		Assert.AreEqual (1536, Mp4File.Read (mp4Data).File!.Properties.Bitrate);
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
		byte? cookieBits = null,
		uint avgBitrate = 0,
		bool wrapInWave = false,
		byte[]? stszBody = null,
		int mdatBytes = 0)
	{
		var cookie = TestBuilders.Mp4.CreateAlacCookieBox (
			cookieRate ?? (uint)sampleRate,
			cookieChannels ?? (byte)channels,
			cookieBits ?? (byte)bitsPerSample,
			averageBitrate: avgBitrate);
		var child = wrapInWave
			? TestBuilders.Mp4.CreateContainerBox ("wave", TestBuilders.Mp4.CreateBox ("frma", "alac"u8.ToArray ()), cookie)
			: cookie;
		// When cookie overrides aren't given, set the sample entry to distinct fallback values so tests prove the cookie was read.
		var entryRate = cookieRate.HasValue ? (uint)sampleRate : 11025u;
		var entryChannels = cookieChannels.HasValue ? (ushort)channels : (ushort)1;
		var entryBits = cookieBits.HasValue ? (ushort)bitsPerSample : (ushort)8;
		var sampleEntry = TestBuilders.Mp4.CreateAudioSampleEntry ("alac", entryRate, entryChannels, child, entryBits);
		var movie = CreateMovie (1000, 60000, sampleEntry, stszBody);
		return mdatBytes > 0
			? [.. movie, .. TestBuilders.Mp4.CreateBox ("mdat", new byte[mdatBytes])]
			: movie;
	}

	// ftyp, then a moov of a truncated mvhd (its timescale and duration, then 68 zero bytes) and one audio trak whose
	// dref is empty and whose stsd holds sampleEntry.
	private static byte[] CreateMovie (uint timescale, uint duration, byte[] sampleEntry, byte[]? stszBody = null)
	{
		using var mvhdBuilder = new BinaryDataBuilder ();
		var mvhd = mvhdBuilder.AddUInt32BE (0).AddUInt32BE (0).AddUInt32BE (timescale).AddUInt32BE (duration).AddZeros (68).ToArray ();
		var stblChildren = stszBody is not null
			? new[] { TestBuilders.Mp4.CreateEntryListBox ("stsd", sampleEntry), TestBuilders.Mp4.CreateFullBox ("stsz", 0, 0, stszBody) }
			: new[] { TestBuilders.Mp4.CreateEntryListBox ("stsd", sampleEntry) };
		var stbl = TestBuilders.Mp4.CreateContainerBox ("stbl", stblChildren);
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
