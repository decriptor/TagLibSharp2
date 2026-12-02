// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Core;
using TagLibSharp2.Ogg;
using TagLibSharp2.Tests.Core;

namespace TagLibSharp2.Tests.Ogg;

/// <summary>
/// The duration of an Ogg stream is its last granule position (RFC 3533 §6) in the codec's units, read the same way
/// on every entry point.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Ogg")]
public sealed class OggDurationTests
{
	// Every entry point, with and without SkipPictures (DurationUnknownTests.Entries).
	public static IEnumerable<object[]> EntryRows () => DurationUnknownTests.EntryRows ();

	// ffmpeg writes STREAMINFO total samples = 0 into Ogg FLAC, which RFC 9639 §8.2 calls unknown; the granule
	// position carries the length. A 2-second ffmpeg file reads 2.0 s in ffprobe, MediaInfo and mutagen (#184).
	[TestMethod]
	[DynamicData (nameof (EntryRows))]
	public void OggFlacWithoutATotal_TakesTheDurationFromTheGranule (string entry)
	{
		var file = DurationUnknownTests.Open (OggFlacWithoutATotal (granule: 88_200), ".oga", entry);

		var flac = (OggFlacFile)file;
		Assert.AreEqual (TimeSpan.FromSeconds (2), flac.Properties.Duration, entry);
		Assert.AreEqual (44_100, flac.Properties.SampleRate, entry);
		Assert.AreEqual (2, flac.Properties.Channels, entry);
		Assert.AreEqual (16, flac.Properties.BitsPerSample, entry);
		Assert.AreEqual (0UL, flac.TotalSamples, entry);
	}

	// No total and no granule: the duration is unknown, the other properties are still STREAMINFO's (#184).
	[TestMethod]
	[DynamicData (nameof (EntryRows))]
	public void OggFlacWithoutATotalOrAGranule_KeepsItsOtherProperties (string entry)
	{
		var bytes = OggFlacWithoutATotal (granule: 0);

		var flac = (OggFlacFile)DurationUnknownTests.Open (bytes, ".oga", entry);

		Assert.AreEqual (TimeSpan.Zero, flac.Properties.Duration, entry);
		Assert.AreEqual (44_100, flac.Properties.SampleRate, entry);
		Assert.AreEqual (2, flac.Properties.Channels, entry);
		Assert.AreEqual (16, flac.Properties.BitsPerSample, entry);
	}

	// A STREAMINFO total wins over the granule.
	[TestMethod]
	[DynamicData (nameof (EntryRows))]
	public void OggFlacWithATotal_TakesTheDurationFromStreamInfo (string entry)
	{
		byte[] bytes = [.. TestBuilders.OggFlac.CreateMinimal (), .. DurationUnknownTests.LastPage (88_200)];

		var flac = (OggFlacFile)DurationUnknownTests.Open (bytes, ".oga", entry);

		Assert.AreEqual (TimeSpan.FromSeconds (1), flac.Properties.Duration, entry);
	}

	// Each codec's minimal file and an audio page whose granule is 2 s, without end of stream: what a tail follows.
	// Each codec's minimal file: its header pages alone.
	static readonly Dictionary<string, Func<byte[]>> HeaderPages = new () {
		["opus"] = () => TestBuilders.Opus.CreateMinimalFile (),
		["vorbis"] = () => TestBuilders.Ogg.CreateMinimalFile (),
		["oggflac"] = OggFlacNoTotal,
	};

	static readonly Dictionary<string, (string Extension, Func<byte[]> Build, ulong Granule, ulong Rate)> Codecs = new () {
		// Opus granules count 48 kHz samples from the start of the pre-skip (RFC 7845 §4): 96,000 + 312.
		["opus"] = (".opus", () => [.. HeaderPages["opus"] (), .. Page (96_000 + 312, 2)], 96_000 + 312, 48_000),
		["vorbis"] = (".ogg", () => [.. HeaderPages["vorbis"] (), .. Page (88_200, 2)], 88_200, 44_100),
		["oggflac"] = (".oga", () => [.. HeaderPages["oggflac"] (), .. Page (88_200, 2)], 88_200, 44_100),
	};

	public static IEnumerable<object[]> CodecRows () =>
		from codec in Codecs.Keys
		from entry in DurationUnknownTests.Entries
		select new object[] { codec, entry };

	// RFC 3533 §6 lets a page hold no segments: "a page may contain no packets at all" (an end-of-stream page that
	// only carries the final granule, as some muxers write it). Such a page is 27 bytes; the scan that reads the
	// granule stopped one byte before a page of exactly that length at the end, and the duration was 0 (#189).
	// ffprobe and MediaInfo read the 2 s.
	[TestMethod]
	[DynamicData (nameof (CodecRows))]
	public void EmptyLastPage_CarriesTheDuration (string codec, string entry)
	{
		var (extension, build, granule, _) = Codecs[codec];
		byte[] bytes = [.. build (), .. EmptyPage (granule, 3)];

		var file = DurationUnknownTests.Open (bytes, extension, entry);

		Assert.AreEqual (TimeSpan.FromSeconds (2), ((IMediaFile)file).AudioProperties!.Duration, $"{codec} {entry}");
	}

	// The same page as the only page after the headers: no audio page precedes it. For Ogg FLAC every header walk
	// (span, stream, SkipPictures) tells it from a header page by the header count the first packet declares (#189).
	[TestMethod]
	[DynamicData (nameof (CodecRows))]
	public void EmptyLastPageAlone_CarriesTheDuration (string codec, string entry)
	{
		var (extension, _, granule, _) = Codecs[codec];
		byte[] bytes = [.. HeaderPages[codec] (), .. EmptyPage (granule, 2)];

		var file = DurationUnknownTests.Open (bytes, extension, entry);

		Assert.AreEqual (TimeSpan.FromSeconds (2), ((IMediaFile)file).AudioProperties!.Duration, $"{codec} {entry}");
	}

	// RFC 3533 §6: the end-of-stream flag marks "the last page of a logical bitstream". On a header page it is wrong,
	// and the granule scan preferred that page's granule (0) over the audio page after it: a full read reported 0
	// while a SkipPictures read, whose header pages are rebuilt without the flag, reported the audio page's 2 s
	// (#190). The flag no longer picks the granule; ffprobe reads 2.0065 s for the review's eoshead-base.opus.
	[TestMethod]
	[DynamicData (nameof (CodecRows))]
	public void EndOfStreamOnAHeaderPage_DoesNotPickTheGranule (string codec, string entry)
	{
		var (extension, build, _, _) = Codecs[codec];
		var bytes = build ();
		bytes[5] |= (byte)OggPageFlags.EndOfStream;

		var file = DurationUnknownTests.Open (bytes, extension, entry);

		Assert.AreEqual (TimeSpan.FromSeconds (2), ((IMediaFile)file).AudioProperties!.Duration, $"{codec} {entry}");
	}

	// An Ogg FLAC header page with no packets between the identification page and the comment page. The first packet's
	// header count tells such a page from the stream's only when it is known: with 1 the comment is still ahead, and
	// with 0 (unknown) nothing says the headers are done, so the walks keep reading headers and every entry point
	// still reads the comment (#189).
	[TestMethod]
	[DynamicData (nameof (DeclaredRows))]
	public void OggFlacEmptyPageBeforeTheComment_KeepsTheComment (int declared, string entry)
	{
		var file = TestBuilders.OggFlac.CreateWithMetadata (title: "Title");
		var second = file.AsSpan (4).IndexOf ("OggS"u8) + 4;
		BinaryPrimitives.WriteUInt16BigEndian (file.AsSpan (file.AsSpan ().IndexOf ("FLAC"u8) + 6), (ushort)declared);
		byte[] bytes = [.. file.AsSpan (0, second), .. EmptyPage (0, 1, OggPageFlags.None), .. file.AsSpan (second)];

		var read = (IMediaFile)DurationUnknownTests.Open (bytes, ".oga", entry);

		Assert.AreEqual ("Title", read.Tag?.Title, $"{declared} {entry}");
	}

	// A file whose first packet declares one header packet after it, then holds a padding block, a page with no packets
	// and the comment: by the declared count the headers end at the empty page, and the comment after it is not a header.
	// Every walk (the packet walk, the stream header read, the SkipPictures read) must end the headers at the same page,
	// so every entry point reads the same file, with or without pictures (#189).
	[TestMethod]
	[DynamicData (nameof (EntryRowsOfCodecs))]
	public void OggFlacEmptyPageAfterTheDeclaredHeaders_EndsThemOnEveryEntryPoint (string entry)
	{
		var file = TestBuilders.OggFlac.CreateWithMetadata (title: "Title");
		var second = file.AsSpan (4).IndexOf ("OggS"u8) + 4;
		BinaryPrimitives.WriteUInt16BigEndian (file.AsSpan (file.AsSpan ().IndexOf ("FLAC"u8) + 6), 1);
		byte[] padding = [0x01, 0, 0, 4, 0, 0, 0, 0];
		byte[] bytes = [
			.. file.AsSpan (0, second),
			.. OggPageHelper.BuildOggPage ([padding], OggPageFlags.None, 0, 1, 1),
			.. EmptyPage (0, 2, OggPageFlags.None),
			.. file.AsSpan (second),
			.. Page (44_100, 4)];

		var read = (IMediaFile)DurationUnknownTests.Open (bytes, ".oga", entry);

		Assert.IsNull (read.Tag?.Title, entry);
		Assert.AreEqual (TimeSpan.FromSeconds (1), read.AudioProperties!.Duration, entry);
	}

	public static IEnumerable<object[]> EntryRowsOfCodecs () => DurationUnknownTests.Entries.Select (entry => new object[] { entry });

	static readonly int[] Declared = [0, 1];

	public static IEnumerable<object[]> DeclaredRows () =>
		from declared in Declared
		from entry in DurationUnknownTests.Entries
		select new object[] { declared, entry };

	static readonly string[] Saves = ["path", "async-path", "span", "async-span"];

	static readonly bool[] Alone = [false, true];

	public static IEnumerable<object[]> SaveRows () =>
		from codec in Codecs.Keys
		from save in Saves
		from alone in Alone
		select new object[] { codec, save, alone };

	// The save twins of #189: the render's page walk (RenumberAudioPages) and the path save's page copy
	// (CopyRenumberedPages, both its first page and the pages after) also stopped before a 27-byte page at the end,
	// and dropped it. Here it ends the file half a second after the audio page, so a save that drops it shortens the
	// file to 2 s; alone, it is the only page after the headers.
	[TestMethod]
	[DynamicData (nameof (SaveRows))]
	public async Task EmptyLastPage_IsKeptBySaves (string codec, string save, bool alone)
	{
		var (extension, build, granule, rate) = Codecs[codec];
		var original = (byte[])[.. alone ? HeaderPages[codec] () : build (), .. EmptyPage (granule + (rate / 2), 3)];
		var files = new MockFileSystem ();
		var file = SpanSaveKit.Open (extension, "path", original, files);
		SpanSaveKit.Retitle (file, "Saved");
		var sync = !save.StartsWith ("async", StringComparison.Ordinal);

		var saved = save.EndsWith ("span", StringComparison.Ordinal)
			? await SpanSaveKit.SaveSpan (file, "/in" + extension, original, sync, files)
			: await SpanSaveKit.SavePath (file, null, sync, files);

		Assert.IsTrue (saved.IsSuccess, saved.Error);
		var written = files.ReadAllBytes ("/in" + extension);
		Assert.AreEqual (0, written[written.Length - 1], "the last page has no segments");
		Assert.AreEqual (granule + (rate / 2), BinaryPrimitives.ReadUInt64LittleEndian (written.AsSpan (written.Length - 27 + 6)));
		Assert.AreEqual (TimeSpan.FromSeconds (2.5), ((IMediaFile)DurationUnknownTests.Open (written, extension, "data")).AudioProperties!.Duration);
	}

	// An audio packet that starts with a FLAC frame sync (RFC 9639 §9.1), so an Ogg FLAC header read stops before it.
	static byte[] Page (ulong granule, uint sequence, OggPageFlags flags = OggPageFlags.None) =>
		OggPageHelper.BuildOggPage ([[0xFF, 0xF8, 0x69, 0x08]], flags, granule, 1, sequence);

	// A page with no segments (27 bytes), end of stream unless told otherwise, its CRC worked out over the page with the
	// field zeroed.
	static byte[] EmptyPage (ulong granule, uint sequence, OggPageFlags flags = OggPageFlags.EndOfStream)
	{
		var page = OggPageHelper.BuildOggPage ([], flags, granule, 1, sequence).AsSpan (0, 27).ToArray ();
		page[26] = 0;
		BinaryPrimitives.WriteUInt32LittleEndian (page.AsSpan (22), 0);
		BinaryPrimitives.WriteUInt32LittleEndian (page.AsSpan (22), OggCrc.Calculate (page));
		return page;
	}

	// The Ogg FLAC identification packet holds STREAMINFO after 0x7F "FLAC", the mapping version, the header count
	// and "fLaC" (13 bytes) and the block header (4): total samples' low 32 bits are 14 bytes into it. The page CRC
	// is not checked by these reads.
	internal static byte[] OggFlacWithoutATotal (ulong granule) => [.. OggFlacNoTotal (), .. DurationUnknownTests.LastPage (granule)];

	// The builder's minimal file ends its comment page with end of stream; here audio pages follow, so that flag
	// (bit 2 of the page's flags, RFC 3533 §6) is cleared.
	static byte[] OggFlacNoTotal ()
	{
		var bytes = TestBuilders.OggFlac.CreateMinimal ();
		var streamInfo = bytes.AsSpan ().IndexOf ("fLaC"u8) + 8;
		BinaryPrimitives.WriteUInt32BigEndian (bytes.AsSpan (streamInfo + 14), 0);
		var commentPage = bytes.AsSpan (4).IndexOf ("OggS"u8) + 4;
		bytes[commentPage + 5] &= unchecked((byte)~0x04);
		return bytes;
	}
}
