// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Asf;
using TagLibSharp2.Core;
using TagLibSharp2.Riff;
using TagLibSharp2.Tests.Asf;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// A sample rate or byte rate field holds an unsigned 32-bit value; one past <see cref="int.MaxValue"/> was cast to a
/// negative <c>int</c> and read as a negative sample rate or bit rate (#194). Such a sample rate is no sample rate (0),
/// as WavPack's reader already rules; a byte rate is scaled in 64 bits, so its bit rate is the real one. Every format
/// that stores the rate as a 32-bit field is given 2^31, read on every entry point.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class RatePastIntTests
{
	const uint PastInt = 0x8000_0000;

	static readonly Dictionary<string, Func<byte[]>> RatePastInt = new () {
		// fmt: sample rate 4 bytes into the chunk's data, then the byte rate (24 and 28 from the file's start).
		[".wav"] = () => {
			var wav = TestBuilders.Wav.CreateMinimal (soundBytes: 4000);
			BinaryPrimitives.WriteUInt32LittleEndian (wav.AsSpan (24), PastInt);
			BinaryPrimitives.WriteUInt32LittleEndian (wav.AsSpan (28), PastInt);
			return wav;
		},
		// COMM holds the rate as an 80-bit extended float 8 bytes into its data: 2^40 Hz, exponent 16383 + 40.
		[".aif"] = () => {
			var aiff = TestBuilders.Aiff.CreateMinimal ();
			var rate = aiff.AsSpan ().IndexOf ("COMM"u8) + 8 + 8;
			BinaryPrimitives.WriteUInt16BigEndian (aiff.AsSpan (rate), 16383 + 40);
			BinaryPrimitives.WriteUInt64BigEndian (aiff.AsSpan (rate + 2), 1UL << 63);
			return aiff;
		},
		[".dsf"] = () => TestBuilders.Dsf.CreateMinimal (sampleRate: unchecked((int)PastInt)),
		[".dff"] = () => TestBuilders.Dff.CreateMinimal (sampleRate: unchecked((int)PastInt)),
		[".ape"] = () => TestBuilders.MonkeysAudio.CreateMinimal (sampleRate: unchecked((int)PastInt)),
		[".wma"] = () => AsfTestBuilder.CreateMinimalWma (sampleRate: PastInt),
		// mdhd version 0: timescale 4 + 8 bytes into its payload. A timescale past 65535 is the sample rate.
		[".m4a"] = () => {
			var m4a = TestBuilders.Mp4.CreateMinimalM4a (Mp4CodecType.Aac);
			var mdhd = m4a.AsSpan ().IndexOf ("mdhd"u8);
			BinaryPrimitives.WriteUInt32BigEndian (m4a.AsSpan (mdhd + 4 + 4 + 8), PastInt);
			return m4a;
		},
	};

	public static IEnumerable<object[]> Rows () =>
		from extension in RatePastInt.Keys
		from entry in DurationUnknownTests.Entries
		select new object[] { extension, entry };

	[TestMethod]
	[DynamicData (nameof (Rows))]
	public void SampleRatePastInt_IsNoSampleRate (string extension, string entry)
	{
		var file = (IMediaFile)DurationUnknownTests.Open (RatePastInt[extension] (), extension, entry);

		var audio = file.AudioProperties;
		Assert.IsNotNull (audio, $"{extension} {entry}");
		Assert.AreEqual (0, audio.SampleRate, $"{extension} {entry}");
		Assert.IsGreaterThanOrEqualTo (0, audio.Bitrate, $"{extension} {entry}");
		// A file type with its own SampleRate (Monkey's Audio, DSDIFF) reads the same rule.
		if (file.GetType ().GetProperty ("SampleRate") is { PropertyType: var type } own && type == typeof (int))
			Assert.AreEqual (0, (int)own.GetValue (file)!, $"{extension} {entry} {file.GetType ().Name}.SampleRate");
	}

	// A byte rate past int.MaxValue with a sample rate that fits: the bit rate is the byte rate times 8 over 1000.
	[TestMethod]
	[DynamicData (nameof (EntryRows))]
	public void WavByteRatePastInt_GivesItsBitRate (string entry)
	{
		var wav = TestBuilders.Wav.CreateMinimal (soundBytes: 4000);
		BinaryPrimitives.WriteUInt32LittleEndian (wav.AsSpan (28), uint.MaxValue);

		var file = (IMediaFile)DurationUnknownTests.Open (wav, ".wav", entry);

		Assert.AreEqual (44_100, file.AudioProperties!.SampleRate, entry);
		Assert.AreEqual ((int)(uint.MaxValue * 8L / 1000), file.AudioProperties.Bitrate, entry);
	}

	public static IEnumerable<object[]> EntryRows () => DurationUnknownTests.Entries.Select (entry => new object[] { entry });

	// DSF stores its channel count as a 32-bit field too: 2^31 channels is no channel count, and the bit rate (sample
	// rate times channels) is not negative.
	[TestMethod]
	[DynamicData (nameof (EntryRows))]
	public void DsfChannelCountPastInt_IsNoChannelCount (string entry)
	{
		var file = (IMediaFile)DurationUnknownTests.Open (TestBuilders.Dsf.CreateMinimal (channels: unchecked((int)PastInt)), ".dsf", entry);

		Assert.AreEqual (0, file.AudioProperties!.Channels, entry);
		Assert.AreEqual (0, ((TagLibSharp2.Dsf.DsfFile)file).Channels, entry);
		Assert.IsGreaterThanOrEqualTo (0, file.AudioProperties.Bitrate, entry);
	}

	// DSDIFF's bit rate is the sample rate times the channels: 2^30 Hz over 4,096 channels is 4.4e9 kbps, past an
	// int, so 0, where the cast wrapped it.
	[TestMethod]
	[DynamicData (nameof (EntryRows))]
	public void DffBitRatePastInt_IsZero (string entry)
	{
		var dff = TestBuilders.Dff.CreateMinimal (sampleRate: 1 << 30);
		BinaryPrimitives.WriteUInt16BigEndian (dff.AsSpan (dff.AsSpan ().IndexOf ("CHNL"u8) + 12), 4096);

		var file = (IMediaFile)DurationUnknownTests.Open (dff, ".dff", entry);

		Assert.AreEqual (1 << 30, file.AudioProperties!.SampleRate, entry);
		Assert.AreEqual (0, file.AudioProperties.Bitrate, entry);
	}

	// The rule's edges: the largest int is a sample rate, one more is none; a real number rounds first.
	[TestMethod]
	[DataRow (0u, 0)]
	[DataRow (44_100u, 44_100)]
	[DataRow (2_147_483_647u, int.MaxValue)]
	[DataRow (2_147_483_648u, 0)]
	[DataRow (uint.MaxValue, 0)]
	public void SampleRateField (uint field, int expected) => Assert.AreEqual (expected, Rates.SampleRate (field));

	[TestMethod]
	[DataRow (44_100.4, 44_100)]
	[DataRow (2_147_483_647.4, int.MaxValue)]
	[DataRow (2_147_483_647.6, 0)]
	[DataRow (-1.0, 0)]
	[DataRow (double.NaN, 0)]
	[DataRow (double.PositiveInfinity, 0)]
	public void SampleRateReal (double value, int expected) => Assert.AreEqual (expected, Rates.SampleRate (value));

	[TestMethod]
	[DataRow (128_000L, 128)]
	[DataRow (2_147_483_647_999L, int.MaxValue)]
	[DataRow (2_147_483_648_000L, 0)]
	[DataRow (-1_000L, 0)]
	public void KbpsOfBitsPerSecond (long bits, int expected) => Assert.AreEqual (expected, Rates.Kbps (bits));

	public static IEnumerable<object[]> SaveRows () =>
		from file in SaveFiles
		from read in SaveReads
		from overload in Overloads
		select new object[] { file, read, overload };

	static readonly string[] SaveFiles = ["rate", "fmt-size"];

	static readonly string[] SaveReads = ["format-path", "path", "async-path"];

	static readonly string[] Overloads = ["sync", "async", "source"];

	// A WAV file without a sample rate (its fmt rate past int.MaxValue, or a fmt chunk whose size runs past the data,
	// the review's wav-fmt-ffff.wav) is not a WAV file a save can render: the save returns a failure and writes nothing,
	// where it threw InvalidOperationException ("Cannot render invalid WAV file") out of Render.
	[TestMethod]
	[DynamicData (nameof (SaveRows))]
	public async Task WavWithoutASampleRate_SaveFailsAndWritesNothing (string file, string read, string overload)
	{
		var original = TestBuilders.Wav.CreateMinimal (soundBytes: 4000);
		BinaryPrimitives.WriteUInt32LittleEndian (original.AsSpan (file == "rate" ? 24 : 16), file == "rate" ? PastInt : uint.MaxValue);
		var files = new MockFileSystem ();
		files.AddFile ("/in.wav", original);
		var wav = read switch {
			"format-path" => WavFile.ReadFromFile ("/in.wav", files).File!,
			"path" => (WavFile)MediaFile.Read ("/in.wav", files).File!,
			_ => (WavFile)MediaFile.ReadAsync ("/in.wav", files).GetAwaiter ().GetResult ().File!,
		};
		wav.InfoTag = new RiffInfoTag { Title = "Retitled" };

		var saved = overload switch {
			"sync" => wav.SaveToFile ("/in.wav", files),
			"async" => await wav.SaveToFileAsync ("/in.wav", files),
			_ => await wav.SaveToFileAsync (files),
		};

		Assert.IsFalse (saved.IsSuccess, "the save reported success");
		Assert.AreEqual (file == "rate" ? "Cannot save a WAV file that has no sample rate." : "Cannot save a WAV file that has no data chunk.", saved.Error);
		CollectionAssert.AreEqual (original, files.ReadAllBytes ("/in.wav"));
	}

	// A WAV file whose RIFF structure is no longer valid (here, disposed) is told apart from one without a sample rate.
	[TestMethod]
	public void WavWithAnInvalidRiffStructure_SaySo ()
	{
		var files = new MockFileSystem ();
		files.AddFile ("/in.wav", TestBuilders.Wav.CreateMinimal (soundBytes: 4000));
		var wav = WavFile.ReadFromFile ("/in.wav", files).File!;
		wav.Dispose ();

		var saved = wav.SaveToFile ("/out.wav", files);

		Assert.AreEqual ("Cannot save a WAV file whose RIFF structure is invalid.", saved.Error);
		Assert.IsFalse (files.FileExists ("/out.wav"));
	}
}
