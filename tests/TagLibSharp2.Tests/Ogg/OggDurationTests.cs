// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Core;
using TagLibSharp2.Ogg;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.Tests.Kit;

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

	// RFC 3533 §6: "A special value of -1 (in two's complement) indicates that no packets finish on this page." The
	// -1 belongs to that page, not to the stream: the duration is the last granule that is not -1 (#185). ffprobe
	// and mutagen step back the same way. Each row ends with -1 pages after an audio page whose granule is 2 s
	// (Codecs): one small page, three pages, and a page of a full 255 segments of 255 bytes, longer than one read
	// window.
	static readonly Dictionary<string, Func<uint, byte[]>> Tails = new () {
		["one"] = sequence => Page (ulong.MaxValue, sequence, OggPageFlags.EndOfStream),
		["three"] = sequence => [.. Page (ulong.MaxValue, sequence), .. Page (ulong.MaxValue, sequence + 1), .. Page (ulong.MaxValue, sequence + 2, OggPageFlags.EndOfStream)],
		["long"] = sequence => [
			.. OggPageHelper.BuildOggPage ([new byte[255 * 255 - 1]], OggPageFlags.None, ulong.MaxValue, 1, sequence),
			.. Page (ulong.MaxValue, sequence + 1, OggPageFlags.EndOfStream)],
	};

	public static IEnumerable<object[]> StepBackRows () =>
		from codec in Codecs.Keys
		from tail in Tails.Keys
		from entry in DurationUnknownTests.Entries
		select new object[] { codec, tail, entry };

	[TestMethod]
	[DynamicData (nameof (StepBackRows))]
	public void LastPagesWithoutAGranule_TakeTheGranuleBeforeThem (string codec, string tail, string entry)
	{
		var (extension, build, _, _) = Codecs[codec];
		byte[] bytes = [.. build (), .. Tails[tail] (10)];

		var file = DurationUnknownTests.Open (bytes, extension, entry);

		Assert.AreEqual (TimeSpan.FromSeconds (2), ((IMediaFile)file).AudioProperties!.Duration, $"{codec} {tail} {entry}");
	}

	// The review's eoshead-minus1.opus: -1 pages at the end and the end-of-stream flag on header page 0. With the
	// flag picking the granule, full reads gave 0 and SkipPictures reads 1.9935 s; main gave 0 on all (#190).
	[TestMethod]
	[DynamicData (nameof (CodecRows))]
	public void LastPagesWithoutAGranule_AfterAHeaderPageThatEndsTheStream (string codec, string entry)
	{
		var (extension, build, _, _) = Codecs[codec];
		byte[] bytes = [.. build (), .. Tails["one"] (10)];
		bytes[5] |= (byte)OggPageFlags.EndOfStream;

		var file = DurationUnknownTests.Open (bytes, extension, entry);

		Assert.AreEqual (TimeSpan.FromSeconds (2), ((IMediaFile)file).AudioProperties!.Duration, $"{codec} {entry}");
	}

	// The step back is bounded (OggWindow.StepBackBytes): a tail of junk with no "OggS", or a long run of -1 pages,
	// costs the same read at 1 MB as at 64 MB, and no page is found in it.
	[TestMethod]
	[DataRow ("junk", 1)]
	[DataRow ("junk", 64)]
	[DataRow ("minus1", 1)]
	[DataRow ("minus1", 64)]
	public void StepBack_ReadsABoundedTail (string tail, int megabytes)
	{
		var size = megabytes * 1024 * 1024;
		byte[] bytes = [.. TestBuilders.Ogg.CreateMinimalFile (), .. Page (88_200, 2), .. Tail (tail, size)];
		using var stream = new CountingStream (new MemoryStream (bytes, writable: false));

		var page = OggWindow.ReadGranulePage (stream);

		Assert.HasCount (0, page);
		Assert.AreEqual (0, OggWindow.GranulePage (bytes).Length);
		Assert.IsLessThanOrEqualTo (3L * OggWindow.MaxPageBytes, stream.BytesRead, $"read {stream.BytesRead} of {bytes.Length}");
	}

	// Both arms of the bound, on the span and the stream: a page that starts StepBackBytes from the end is found, one
	// byte further back it is not, and the duration is then the header pages' (here none).
	[TestMethod]
	[DataRow (0, true)]
	[DataRow (1, false)]
	public void StepBack_FindsAPageUpToItsBound (int pastTheBound, bool found)
	{
		var page = Page (88_200, 2);
		byte[] bytes = [.. page, .. new byte[OggWindow.StepBackBytes - page.Length + pastTheBound]];
		using var stream = new MemoryStream (bytes, writable: false);

		var fromStream = OggWindow.ReadGranulePage (stream);
		var fromSpan = OggWindow.GranulePage (bytes).ToArray ();

		CollectionAssert.AreEqual (found ? page : [], fromStream, "stream");
		CollectionAssert.AreEqual (fromStream, fromSpan, "the span read agrees");
	}

	// The scan reads one maximum page at a time from the end back, and loads the next window when it passes the start
	// of the one it holds. That window ends 27 + 255 bytes past the position that loads it, so a page starting there,
	// or up to 255 bytes below it, has its header and segment table in the window. Here the granule page starts
	// `below` bytes under that position with below + 1 segments; a window ending 27 bytes past the position (the
	// review's surviving mutant) cuts its segment table and misses it. Junk without "OggS" fills the rest.
	[TestMethod]
	[DataRow (0)]
	[DataRow (1)]
	[DataRow (254)]
	public void StepBack_LoadsEachWindowWithTheSegmentTableOfAPageAtItsEdge (int below)
	{
		var page = OggPageHelper.BuildOggPage ([.. Enumerable.Range (0, below + 1).Select (_ => new byte[] { 1 })], OggPageFlags.None, 88_200, 1, 2);
		const int Start = 100;
		var bytes = Enumerable.Repeat ((byte)0x5A, Start + OggWindow.MaxPageBytes + 1 + below).ToArray ();
		page.CopyTo (bytes, Start);
		using var stream = new MemoryStream (bytes, writable: false);

		CollectionAssert.AreEqual (page, OggWindow.ReadGranulePage (stream), "stream");
		CollectionAssert.AreEqual (page, OggWindow.GranulePage (bytes).ToArray (), "span");
	}

	// Junk without "OggS", or -1 pages of 4,000 bytes, to size bytes.
	static byte[] Tail (string kind, int size)
	{
		if (kind == "junk")
			return Enumerable.Repeat ((byte)0x5A, size).ToArray ();
		var pages = new List<byte> (size + 4_100);
		for (uint sequence = 3; pages.Count < size; sequence++)
			pages.AddRange (OggPageHelper.BuildOggPage ([new byte[4_000]], OggPageFlags.None, ulong.MaxValue, 1, sequence));
		return [.. pages];
	}

	// The step back finds the page the duration comes from, and only its granule is read: the pages the parse walks
	// are the header pages alone. Passing the stepped-back page in as a page to walk put a copy of a header page after
	// the header pages of fuzzed files main read (a comment packet over -1 pages, cut inside it), and the stream read
	// failed with "Invalid field 7 length". The stream and span reads find the same page.
	[TestMethod]
	public void GranulePage_IsThePageBeforeTheMinus1Pages ()
	{
		var first = Page (4_800, 0, OggPageFlags.BeginOfStream);
		byte[] bytes = [.. first, .. Page (ulong.MaxValue, 1), .. Page (ulong.MaxValue, 2)];
		using var stream = new MemoryStream (bytes, writable: false);

		CollectionAssert.AreEqual (first, OggWindow.ReadGranulePage (stream), "the page with the granule");
		CollectionAssert.AreEqual (first, OggWindow.GranulePage (bytes).ToArray (), "the same page in memory");
		Assert.AreEqual (4_800UL, OggWindow.DurationGranule (bytes, 0));
	}

	// A stream that holds less than its Length says reads short at the end; the scan skips what it did not get.
	[TestMethod]
	public void GranulePage_OfAStreamShorterThanItsLength_IsTheLastPageItHolds ()
	{
		var page = Page (4_800, 0, OggPageFlags.BeginOfStream);
		using var stream = new LongerThanItIs (page, 1_000);

		CollectionAssert.AreEqual (page, OggWindow.ReadGranulePage (stream));
	}

	sealed class LongerThanItIs (byte[] data, int missing) : MemoryStream (data, writable: false)
	{
		public override long Length => base.Length + missing;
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
