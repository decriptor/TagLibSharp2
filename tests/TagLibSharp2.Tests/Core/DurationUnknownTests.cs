// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Reflection;
using TagLibSharp2.Ape;
using TagLibSharp2.Asf;
using TagLibSharp2.Core;
using TagLibSharp2.Dsf;
using TagLibSharp2.Matroska;
using TagLibSharp2.Mp4;
using TagLibSharp2.Musepack;
using TagLibSharp2.Ogg;
using TagLibSharp2.Riff;
using TagLibSharp2.Tests.Asf;
using TagLibSharp2.Tests.Mp4;
using TagLibSharp2.Tests.Riff;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// A duration the file states but <see cref="TimeSpan"/> cannot hold is unknown (#181): <see cref="TimeSpan.Zero"/> on
/// every non-nullable duration and null on every nullable one, on every entry point. No format spec sets a maximum or
/// a clamp rule, and ffprobe reports N/A exactly where a duration stops fitting its 64-bit time field
/// (durations/report.md). #175 saturated at <see cref="TimeSpan.MaxValue"/>, and adding anything to that throws.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class DurationUnknownTests
{
	// A granule position of 2^62 is about 9.6e13 s at 48 kHz and 1.0e14 s at 44.1 kHz.
	const ulong HugeGranule = 1UL << 62;

	/// <summary>One built file per format whose duration field can say more than TimeSpan holds.</summary>
	internal static readonly Dictionary<string, Func<byte[]>> PastTimeSpan = new () {
		// New-format header after the 52-byte descriptor: blocks per frame at 60, total frames at 68.
		// (2^32 - 1)^2 blocks at 44,100 Hz is about 4.2e14 s.
		[".ape"] = () => {
			var bytes = TestBuilders.MonkeysAudio.CreateMinimal ();
			BinaryPrimitives.WriteUInt32LittleEndian (bytes.AsSpan (60), uint.MaxValue);
			BinaryPrimitives.WriteUInt32LittleEndian (bytes.AsSpan (68), uint.MaxValue);
			return bytes;
		},
		// SV8: a stream header packet whose sample count is the largest 9-byte count, 2^63 - 1 samples at 44,100 Hz
		// (about 2.1e14 s), then the stream end packet. A packet size counts its key and size bytes.
		[".mpc"] = () => [
			(byte)'M', (byte)'P', (byte)'C', (byte)'K',
			(byte)'S', (byte)'H', 20, 0, 0, 0, 0, 8,
			0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x7F,
			0, 0x00, 0x10,
			(byte)'S', (byte)'E', 3,
		],
		// fmt chunk sample count at 64: 2^64 - 1 samples at 2,822,400 Hz is about 6.5e12 s.
		[".dsf"] = () => {
			var bytes = TestBuilders.Dsf.CreateMinimal ();
			BinaryPrimitives.WriteUInt64LittleEndian (bytes.AsSpan (64), ulong.MaxValue);
			return bytes;
		},
		[".opus"] = () => [.. TestBuilders.Opus.CreateMinimalFile (), .. LastPage (HugeGranule)],
		[".ogg"] = () => [.. TestBuilders.Ogg.CreateMinimalFile (), .. LastPage (HugeGranule)],
		// An Ogg FLAC stream without a STREAMINFO total takes the granule (#184).
		[".oga"] = () => TagLibSharp2.Tests.Ogg.OggDurationTests.OggFlacWithoutATotal (HugeGranule),
		// mvhd and mdhd v1 with timescale 1 and a duration of 2^64 - 1 (ISO 14496-12 §8.2.2, §8.4.2).
		[".m4a"] = () => WithV1Durations (Mp4ChapterTestBuilder.Build (new ()), 1, ulong.MaxValue),
		// File Properties Play and Send Duration of 1e19 (100 ns units), 1e12 s: past 2^63 ticks.
		[".wma"] = () => WithPlayDuration (AsfTestBuilder.CreateMinimalWma (), 10_000_000_000_000_000_000UL),
		// Info/Duration of 1e20 ticks at the default TimestampScale of 1 ms: 1e17 s.
		[".mkv"] = () => TestBuilders.Matroska.Document (TestBuilders.Matroska.Master (0x18538067,
			TestBuilders.Matroska.Master (0x1549A966, TestBuilders.Matroska.Element (0x4489, TestBuilders.Matroska.FloatData4 (1e20f))))),
		// A 'DSD ' chunk of 2^61 + 17 bytes: 2^63 + 68 samples per channel at 2,822,400 Hz, stereo (3.3e12 s). Its
		// size in bits, the size times 8, does not fit 64 bits (#182); its odd last byte holds 4 samples a channel.
		[".dff"] = () => WithDsdChunkSize (TestBuilders.Dff.CreateMinimal (), (1UL << 61) + 17),
		// 2^63 + 2 bytes: not even the sample count fits 64 bits (it would wrap to 8).
		[".huge.dff"] = () => WithDsdChunkSize (TestBuilders.Dff.CreateMinimal (), (1UL << 63) + 2),
		// Every strh: scale 2^32 - 1, rate 1, length 2^32 - 1 (1.8e19 s); avih: 2^32 - 1 us per frame and frames.
		[".avi"] = () => WithHugeAviHeaders (new AviTestBuilder ().Build ()),
	};

	/// <summary>
	/// One built file per spec value that means "duration unknown" (#183): ISO 14496-12 §8.2.2.3, §8.3.2.3 and §8.4.2.3,
	/// "If the duration cannot be determined then duration is set to all 1s", and the ASF File Properties Object,
	/// whose Play Duration "is invalid if the Broadcast Flag bit in the Flags field is set to 1" (ASF 01.20.03 §3.2).
	/// ffprobe reports both as N/A or measures the data.
	/// </summary>
	internal static readonly Dictionary<string, Func<byte[]>> UnknownMarker = new () {
		// mvhd and mdhd version 0, duration 2^32 - 1: at the builder's timescale a fake 27 hours.
		[".v0.m4a"] = () => WithAllOnesDurations (Mp4ChapterTestBuilder.Build (new ())),
		// mvhd and mdhd version 1, duration 2^64 - 1 at timescale 2^32 - 1: 4.3e9 s, a value TimeSpan holds,
		// marked unknown by all 1s (ISO 14496-12 §8.2.2.3, §8.4.2.3).
		[".v1.m4a"] = () => WithV1Durations (Mp4ChapterTestBuilder.Build (new ()), uint.MaxValue, ulong.MaxValue),
		// A one-second file with the Broadcast Flag (bit 0 of Flags, 88 bytes into the object) set.
		[".broadcast.wma"] = () => {
			var wma = AsfTestBuilder.CreateMinimalWma ();
			wma[FilePropertiesOffset (wma) + 88] |= 1;
			return wma;
		},
		// WavPack: total_samples "is only valid if block_index == 0 and a value of -1 indicates unknown length" (the
		// WavPack file format). The block header keeps it 12 bytes in; a fake 27 hours at 44.1 kHz (#191).
		[".unknown.wv"] = () => {
			var wv = TestBuilders.WavPack.CreateMinimal ();
			BinaryPrimitives.WriteUInt32LittleEndian (wv.AsSpan (12), uint.MaxValue);
			return wv;
		},
		// The version 3 header inside RIFF/WAVE keeps its sample count 16 bytes in (#191).
		[".v3unknown.wv"] = () => TestBuilders.WavPack.CreateLegacyRiff (3, uint.MaxValue, 4096),
	};

	// The WavPack marker is no sample count: TotalSamples is 0, as for a header with none (#191).
	[TestMethod]
	[DynamicData (nameof (WavPackMarkerRows))]
	public void WavPackUnknownLength_HasNoSampleCount (string extension, string entry)
	{
		var file = (TagLibSharp2.WavPack.WavPackFile)Open (UnknownMarker[extension] (), extension, entry);

		Assert.AreEqual (0u, file.TotalSamples, $"{extension} {entry}");
		Assert.AreEqual (44_100, file.SampleRate, $"{extension} {entry}");
	}

	public static IEnumerable<object[]> WavPackMarkerRows () =>
		from extension in UnknownMarker.Keys.Where (key => key.EndsWith (".wv", StringComparison.Ordinal))
		from entry in Entries
		select new object[] { extension, entry };

	public static IEnumerable<object[]> MarkerRows () =>
		from extension in UnknownMarker.Keys
		from entry in Entries
		select new object[] { extension, entry };

	[TestMethod]
	[DynamicData (nameof (MarkerRows))]
	public void UnknownDurationMarker_IsUnknown (string extension, string entry)
	{
		var file = Open (UnknownMarker[extension] (), extension, entry);

		foreach (var (name, value, nullable) in Durations (file))
			AssertUnknown (value, nullable, $"{extension} {entry} {name}");
	}

	// The last MP4 chapter ends at the movie duration; with the marker that is unknown, so it ends where it starts
	// (Mp4Chapter.WithEndTime), not 49.7 days later.
	[TestMethod]
	public void Mp4LastChapter_AfterAnAllOnesMovieDuration_EndsWhereItStarts ()
	{
		var bytes = WithAllOnesDurations (Mp4ChapterTestBuilder.Build (new () {
			Chpl = [(TimeSpan.Zero, "One"), (TimeSpan.FromSeconds (1), "Two")],
		}));

		var last = Mp4File.Read (bytes).File!.Chapters[^1];

		Assert.AreEqual (TimeSpan.FromSeconds (1), last.EndTime);
	}

	// A chapter list saved into such a file gives its last chapter the length the movie duration leaves it, which is
	// unknown: one media unit, not 49.7 days (Mp4ChapterCodec.MovieDuration and SampleDeltas).
	[TestMethod]
	public void Mp4ChaptersSaved_AfterAnAllOnesMovieDuration_KeepTheLastChapterShort ()
	{
		var bytes = WithAllOnesDurations (Mp4ChapterTestBuilder.Build (new ()));
		var file = Mp4File.Read (bytes).File!;
		file.Chapters = [new Mp4Chapter (TimeSpan.Zero, "One"), new Mp4Chapter (TimeSpan.FromSeconds (1), "Two")];
		var files = new MockFileSystem ();
		Assert.IsTrue (file.SaveToFile ("/out.m4a", bytes, files).IsSuccess);

		var saved = files.ReadAllBytes ("/out.m4a");

		// The chapter track as the file holds it, decoded here by hand. Its time-to-sample box is a version and
		// flags word, an entry count, then a sample count and a sample delta for each entry (ISO/IEC 14496-12
		// §8.6.1.2), the deltas in the timescale of the track's media header, which in version 0 is the fourth
		// 32-bit field of mdhd (§8.4.2). Two chapters are two samples: the first lasts the second up to the next
		// chapter, one timescale; the last lasts one unit, where the all-ones duration would have given it 49.7 days.
		var stts = ChapterTrackBox (saved, "stts"u8);
		var mdhd = saved.AsSpan (saved.AsSpan (0, saved.Length - stts.Length).LastIndexOf ("mdhd"u8) + 4);
		Assert.AreEqual (0, mdhd[0], "a version 0 mdhd");
		var timescale = BinaryPrimitives.ReadUInt32BigEndian (mdhd.Slice (12));
		Assert.IsGreaterThan (1u, timescale);
		var deltas = new uint[] {
			BinaryPrimitives.ReadUInt32BigEndian (stts.Slice (4)),
			BinaryPrimitives.ReadUInt32BigEndian (stts.Slice (8)), BinaryPrimitives.ReadUInt32BigEndian (stts.Slice (12)),
			BinaryPrimitives.ReadUInt32BigEndian (stts.Slice (16)), BinaryPrimitives.ReadUInt32BigEndian (stts.Slice (20)),
		};
		CollectionAssert.AreEqual (new uint[] { 2, 1, timescale, 1, 1 }, deltas, "entry count, then (samples, delta) twice");

		var last = Mp4File.Read (saved).File!.Chapters[^1];

		Assert.AreEqual (TimeSpan.FromSeconds (1), last.StartTime);
		Assert.IsLessThan (TimeSpan.FromSeconds (2), last.EndTime!.Value);
	}

	// The payload of the last box of this type in the file, from after its type to the end of the file: the chapter
	// track is the last track a save writes, which the handler check confirms ("text", QuickTime's text media).
	static ReadOnlySpan<byte> ChapterTrackBox (byte[] mp4, ReadOnlySpan<byte> type)
	{
		var at = mp4.AsSpan ().LastIndexOf (type);
		Assert.IsGreaterThan (0, at, "no such box");
		var hdlr = mp4.AsSpan (0, at).LastIndexOf ("hdlr"u8);
		CollectionAssert.AreEqual ("text"u8.ToArray (), mp4.AsSpan (hdlr + 4 + 8, 4).ToArray (), "the last track's handler type");
		return mp4.AsSpan (at + 4);
	}

	// mvhd and mdhd keep the duration 16 bytes into their payload in version 0; patched in place, so no size moves.
	static byte[] WithAllOnesDurations (byte[] mp4)
	{
		foreach (var box in new[] { "mvhd"u8.ToArray (), "mdhd"u8.ToArray () }) {
			for (var at = 0; (at = mp4.AsSpan (at).IndexOf (box) is var i and >= 0 ? at + i : -1) >= 0; at += 4) {
				Assert.AreEqual (0, mp4[at + 4], "a version 0 box");
				BinaryPrimitives.WriteUInt32BigEndian (mp4.AsSpan (at + 4 + 16), uint.MaxValue);
			}
		}

		return mp4;
	}

	// Replaces both mvhd and mdhd with version 1 boxes holding the given timescale and 64-bit duration.
	static byte[] WithV1Durations (byte[] mp4, uint timescale, ulong duration)
	{
		var mvhd = TestBuilders.Mp4.CreateMvhd (duration, timescale, version: 1);
		var mdhd = TestBuilders.Mp4.CreateMdhd (timescale, duration, version: 1);
		var moov = Mp4ChapterTestBuilder.Moov (mp4);
		var children = moov.Children.Select (c => {
			if (c.Type == "mvhd")
				return mvhd;
			if (c.Type != "trak")
				return c.Render ().ToArray ();
			var trakChildren = c.Children.Select (tc => {
				if (tc.Type != "mdia")
					return tc.Render ().ToArray ();
				var mdiaChildren = tc.Children.Select (mc =>
					mc.Type == "mdhd" ? mdhd : mc.Render ().ToArray ()).ToArray ();
				return Mp4TestBuilder.CreateBox ("mdia", [.. mdiaChildren.SelectMany (b => b)]);
			}).ToArray ();
			return Mp4TestBuilder.CreateBox ("trak", [.. trakChildren.SelectMany (b => b)]);
		}).ToArray ();
		return [.. Mp4TestBuilder.CreateFtypBox (), .. Mp4TestBuilder.CreateMoovBox (children)];
	}

	public static IEnumerable<object[]> Rows () =>
		from extension in PastTimeSpan.Keys
		from entry in Entries
		select new object[] { extension, entry };

	/// <summary>
	/// Every entry point a read takes: <see cref="MediaFile"/>'s four reads, each with and without
	/// <see cref="MediaReadOptions.SkipPictures"/>, and the format's own span and path reads.
	/// </summary>
	internal static readonly string[] Entries = [
		"stream", "path", "async-path", "data",
		"skip-stream", "skip-path", "skip-async-path", "skip-data",
		"format-span", "format-path"];

	[TestMethod]
	[DynamicData (nameof (Rows))]
	public void DurationPastTimeSpan_IsUnknown (string extension, string entry)
	{
		var file = Open (PastTimeSpan[extension] (), extension, entry);

		foreach (var (name, value, nullable) in Durations (file))
			AssertUnknown (value, nullable, $"{extension} {entry} {name}");
	}

	// The read the #175 report found: a malformed 315-byte Opus file whose third page has the end-of-stream flag and
	// a granule position of about 2^63, ending with a second OpusHead page whose granule is 0.
	const string MalformedOpus =
		"T2dnUwACAAAAAAAAAAChC/sVAAAAAIDB4tgBE09wdXNIZWFkAAIAAAAAAAAAAABPZ2dTAAAAAAAA" +
		"AAAAAKEL+xUBAAAAJAu0mwEuT3B1c1RhZ3MeAAAARW5jb2RlZCB3aXRoIEdTdHJlYW1lciBPcHVz" +
		"ZW5jAAAAAE9nZ1MABNBcpMZiYiKloQv7FQIAAAAkH1KcAaaHhHLcTK2gTZklUstRBnnE+Lim/YMj" +
		"EOeuRyfRYr/M+KU16bIVragluoAyGzGfowI7CMxF9AiskYMCuWzppRw8xafL///CaTFPbkw72vVf" +
		"gArmiHwqDhE5EZAbuuZ65wO9xJkWprK55i9gRg/Ey1cBgMjbqpXcoPuGT2dnUwACAAAAAAAAAACl" +
		"320HAAAAACIdAiwBE09wdXNIZWFkAQF4AIC7AAAA";

	[TestMethod]
	public void MalformedOpus_ReadsTheSameOnEveryEntryPoint ()
	{
		var bytes = Convert.FromBase64String (MalformedOpus);

		var reads = Entries.Select (entry => Describe (bytes, ".opus", entry)).Distinct ().ToArray ();

		Assert.HasCount (1, reads, string.Join (" | ", reads));
		// And what every entry point reads is no duration: the file's last page is a header page with a granule
		// position of 0, so nothing says how long it plays. ffprobe 9.1 reports duration=N/A for these bytes.
		Assert.AreEqual ("Properties.Duration=00:00:00, AudioProperties.Duration=00:00:00", reads[0]);
	}

	// An end-of-stream page with a huge granule position in the middle, and a last page.
	[TestMethod]
	[DataRow (".ogg")]
	[DataRow (".opus")]
	public void EndOfStreamPageBeforeTheLastPage_ReadsTheSameOnEveryEntryPoint (string extension)
	{
		var file = extension == ".ogg" ? TestBuilders.Ogg.CreateMinimalFile () : TestBuilders.Opus.CreateMinimalFile ();
		var audio = OggPageHelper.BuildOggPage ([[1, 2, 3, 4]], OggPageFlags.EndOfStream, 0xA5A4_2262_62C6_A45C, 1, 2);
		var last = OggPageHelper.BuildOggPage ([[5, 6, 7, 8]], OggPageFlags.None, 48_000, 1, 3);
		byte[] bytes = [.. file, .. audio, .. last];

		var reads = Entries.Select (entry => Describe (bytes, extension, entry)).Distinct ().ToArray ();

		Assert.HasCount (1, reads, string.Join (" | ", reads));

		// And what they read is the time the last page gives, a granule position of 48,000. Vorbis counts samples at
		// the stream's rate, the builder's 44,100 Hz: 48,000 / 44,100 s (MediaInfo 26.12 reports 1088 ms). Opus counts
		// at 48 kHz and takes off the pre-skip, the builder's 312: (48,000 - 312) / 48,000 = 0.9935 s (RFC 7845
		// section 4.3; ffprobe 9.1 and MediaInfo 26.12 report 1.000 s, the granule position with the pre-skip left in).
		var seconds = extension == ".ogg" ? 48_000 / 44_100.0 : (48_000 - 312) / 48_000.0;
		foreach (var (name, value, _) in Durations (Open (bytes, extension, "data")))
			Assert.AreEqual (seconds, value!.Value.TotalSeconds, 1e-7, $"{extension} {name}");
	}

	static string Describe (byte[] bytes, string extension, string entry) =>
		string.Join (", ", Durations (Open (bytes, extension, entry)).Select (d => $"{d.Name}={d.Value}"));

	internal static byte[] LastPage (ulong granule) =>
		OggPageHelper.BuildOggPage ([[1, 2, 3, 4]], OggPageFlags.EndOfStream, granule, 1, 2);

	// FRM8 holds its local chunks after the 4-byte form type: ID (4), size (8, big-endian), data, a pad byte to even.
	internal static byte[] WithDsdChunkSize (byte[] dff, ulong size)
	{
		var at = 16;
		while (!dff.AsSpan (at, 4).SequenceEqual ("DSD "u8)) {
			at += 12 + (int)BinaryPrimitives.ReadUInt64BigEndian (dff.AsSpan (at + 4));
			at += at & 1;
		}

		BinaryPrimitives.WriteUInt64BigEndian (dff.AsSpan (at + 4), size);
		return dff;
	}

	// The DSD sample count is the chunk's bits over the channels, worked out without wrapping (#182).
	[TestMethod]
	public void DsdChunkPastSixtyFourBitsOfBits_CountsItsSamples ()
	{
		var file = TagLibSharp2.Dff.DffFile.Read (PastTimeSpan[".dff"] ()).File!;

		Assert.AreEqual ((1UL << 63) + 68, file.SampleCount);
	}

	// The largest count that fits: (2^61 - 1) bytes a channel, 2^64 - 8 samples.
	[TestMethod]
	public void DsdChunkAtTheLargestCount_CountsItsSamples ()
	{
		var file = TagLibSharp2.Dff.DffFile.Read (WithDsdChunkSize (TestBuilders.Dff.CreateMinimal (), (1UL << 62) - 2)).File!;

		Assert.AreEqual (ulong.MaxValue - 7, file.SampleCount);
	}

	[TestMethod]
	public void DsdChunkWhoseSampleCountIsPastSixtyFourBits_HasNoSampleCount ()
	{
		var file = TagLibSharp2.Dff.DffFile.Read (PastTimeSpan[".huge.dff"] ()).File!;

		Assert.AreEqual (0UL, file.SampleCount);
	}

	// The File Properties Object starts with its GUID; Play and Send Duration are 64 and 72 bytes into it.
	internal static byte[] WithPlayDuration (byte[] wma, ulong ticks)
	{
		var at = FilePropertiesOffset (wma);
		BinaryPrimitives.WriteUInt64LittleEndian (wma.AsSpan (at + 64), ticks);
		BinaryPrimitives.WriteUInt64LittleEndian (wma.AsSpan (at + 72), ticks);
		return wma;
	}

	// A preroll that wraps 64 bits in 100 ns units (#193): the file plays for nothing, on every entry point.
	[TestMethod]
	[DynamicData (nameof (EntryRows))]
	public void AsfPrerollPastThePlayDuration_IsZero (string entry)
	{
		var wma = WithPlayDuration (AsfTestBuilder.CreateMinimalWma (), 51_420_000);
		BinaryPrimitives.WriteUInt64LittleEndian (wma.AsSpan (FilePropertiesOffset (wma) + 80), 1_844_674_407_370_956);

		var file = Open (wma, ".wma", entry);

		foreach (var (name, value, nullable) in Durations (file))
			AssertUnknown (value, nullable, $"{entry} {name}");
	}

	public static IEnumerable<object[]> EntryRows () => Entries.Select (entry => new object[] { entry });

	internal static int FilePropertiesOffset (byte[] wma)
	{
		byte[] guid = [0xA1, 0xDC, 0xAB, 0x8C, 0x47, 0xA9, 0xCF, 0x11, 0x8E, 0xE4, 0x00, 0xC0, 0x0C, 0x20, 0x53, 0x65];
		return wma.AsSpan ().IndexOf (guid);
	}

	// avih: dwMicroSecPerFrame at 8, dwTotalFrames at 24 from the chunk ID. strh: dwScale, dwRate at 28, 32 and
	// dwLength at 40 from the chunk ID.
	static byte[] WithHugeAviHeaders (byte[] avi)
	{
		var avih = avi.AsSpan ().IndexOf ("avih"u8);
		BinaryPrimitives.WriteUInt32LittleEndian (avi.AsSpan (avih + 8), uint.MaxValue);
		BinaryPrimitives.WriteUInt32LittleEndian (avi.AsSpan (avih + 24), uint.MaxValue);
		for (var at = 0; (at = avi.AsSpan (at).IndexOf ("strh"u8) is var i and >= 0 ? at + i : -1) >= 0; at += 4) {
			BinaryPrimitives.WriteUInt32LittleEndian (avi.AsSpan (at + 28), uint.MaxValue);
			BinaryPrimitives.WriteUInt32LittleEndian (avi.AsSpan (at + 32), 1);
			BinaryPrimitives.WriteUInt32LittleEndian (avi.AsSpan (at + 40), uint.MaxValue);
		}

		return avi;
	}

	internal static object Open (byte[] bytes, string extension, string entry)
	{
		var name = "/file" + Path.GetExtension (extension);
		var files = new MockFileSystem ();
		files.AddFile (name, bytes);
		if (entry.StartsWith ("format", StringComparison.Ordinal))
			return FormatRead (bytes, extension, entry == "format-path" ? name : null, files);
		var skip = new MediaReadOptions { SkipPictures = true };
		var read = entry switch {
			"stream" => MediaFile.Read (new MemoryStream (bytes, writable: false), name),
			"path" => MediaFile.Read (name, files),
			"async-path" => MediaFile.ReadAsync (name, files).GetAwaiter ().GetResult (),
			"data" => MediaFile.ReadFromData (bytes, name),
			"skip-stream" => MediaFile.Read (new MemoryStream (bytes, writable: false), skip, name),
			"skip-path" => MediaFile.Read (name, skip, files),
			"skip-async-path" => MediaFile.ReadAsync (name, skip, files).GetAwaiter ().GetResult (),
			"skip-data" => MediaFile.ReadFromData (bytes, skip, name),
			_ => throw new ArgumentException (entry, nameof (entry)),
		};
		Assert.IsTrue (read.IsSuccess, $"{extension} {entry}: {read.Error}");
		return read.File!;
	}

	// The format's own Read (span), or its ReadFromFile when a path is given.
	static object FormatRead (byte[] bytes, string extension, string? path, MockFileSystem files)
	{
		var type = Path.GetExtension (extension) switch {
			".ape" => typeof (MonkeysAudioFile),
			".mpc" => typeof (MusepackFile),
			".dsf" => typeof (DsfFile),
			".dff" => typeof (TagLibSharp2.Dff.DffFile),
			".opus" => typeof (OggOpusFile),
			".ogg" => typeof (OggVorbisFile),
			".oga" => typeof (OggFlacFile),
			".m4a" => typeof (Mp4File),
			".wma" => typeof (AsfFile),
			".mkv" => typeof (MatroskaFile),
			".avi" => typeof (AviFile),
			".aif" => typeof (TagLibSharp2.Aiff.AiffFile),
			".wv" => typeof (TagLibSharp2.WavPack.WavPackFile),
			".wav" => typeof (WavFile),
			_ => throw new ArgumentException (extension, nameof (extension)),
		};
		object result = path is not null
			? ReadFromFile (type, path, files)
			: type.GetMethod ("Read", [typeof (byte[])])?.Invoke (null, [bytes])
				?? type.GetMethod ("Read", [typeof (BinaryData)])?.Invoke (null, [new BinaryData (bytes)])
				?? ReadSpan (type, bytes);
		var file = result.GetType ().GetProperty ("File")!.GetValue (result);
		Assert.IsNotNull (file, $"{extension} {(path is null ? "span" : "path")}: {result.GetType ().GetProperty ("Error")!.GetValue (result)}");
		return file;
	}

	// The format's ReadFromFile (path, fileSystem, ...), with the defaults of any later parameters.
	static object ReadFromFile (Type type, string path, MockFileSystem files)
	{
		var method = type.GetMethods (BindingFlags.Public | BindingFlags.Static).First (m => m.Name == "ReadFromFile"
			&& m.GetParameters () is [{ ParameterType: var first }, { ParameterType: var second }, ..]
			&& first == typeof (string) && second == typeof (IFileSystem));
		var arguments = method.GetParameters ().Select ((p, i) => i == 0 ? path : i == 1 ? files : p.DefaultValue).ToArray ();
		return method.Invoke (null, arguments)!;
	}

	// Read (ReadOnlySpan<byte>) cannot be called through reflection; each format's is called here.
	static object ReadSpan (Type type, byte[] bytes) => type.Name switch {
		nameof (MonkeysAudioFile) => MonkeysAudioFile.Read (bytes),
		nameof (MusepackFile) => MusepackFile.Read (bytes),
		nameof (DsfFile) => DsfFile.Read (bytes),
		"DffFile" => TagLibSharp2.Dff.DffFile.Read (bytes),
		nameof (OggOpusFile) => OggOpusFile.Read (bytes),
		nameof (OggVorbisFile) => OggVorbisFile.Read (bytes),
		nameof (OggFlacFile) => OggFlacFile.Read (bytes),
		nameof (Mp4File) => Mp4File.Read (bytes),
		nameof (AsfFile) => AsfFile.Read (bytes),
		nameof (MatroskaFile) => MatroskaFile.Read (bytes),
		nameof (AviFile) => AviFile.Read (bytes),
		"AiffFile" => TagLibSharp2.Aiff.AiffFile.Read (bytes),
		"WavPackFile" => TagLibSharp2.WavPack.WavPackFile.Read (bytes),
		nameof (WavFile) => WavFile.Read (bytes),
		_ => throw new ArgumentException (type.Name, nameof (type)),
	};

	/// <summary>An unknown duration: null on a nullable property, zero on the others.</summary>
	static void AssertUnknown (TimeSpan? value, bool nullable, string label)
	{
		if (nullable)
			Assert.IsNull (value, label);
		else
			Assert.AreEqual (TimeSpan.Zero, value, label);
	}

	/// <summary>
	/// Every duration a caller can read from <paramref name="file"/>: its own <c>Duration</c>, its <c>Properties</c>'
	/// <c>Duration</c>, and the audio and video properties of <see cref="IMediaFile"/>.
	/// </summary>
	internal static List<(string Name, TimeSpan? Value, bool Nullable)> Durations (object file)
	{
		var found = new List<(string, TimeSpan?, bool)> ();
		void Add (string name, object? owner)
		{
			if (owner?.GetType ().GetProperty ("Duration", BindingFlags.Public | BindingFlags.Instance) is { } p)
				found.Add ((name, (TimeSpan?)p.GetValue (owner), p.PropertyType == typeof (TimeSpan?)));
		}

		Add ("Duration", file);
		Add ("Properties.Duration", file.GetType ().GetProperty ("Properties")?.GetValue (file));
		if (file is IMediaFile media) {
			Add ("AudioProperties.Duration", media.AudioProperties);
			Add ("VideoProperties.Duration", media.VideoProperties);
		}

		return found;
	}
}
