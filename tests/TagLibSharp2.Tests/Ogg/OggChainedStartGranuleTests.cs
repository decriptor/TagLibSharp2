// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Ogg;
using TagLibSharp2.Tests.Kit;

namespace TagLibSharp2.Tests.Ogg;

/// <summary>
/// RFC 7845 §4: a link's first audio page may carry a granule larger than the samples it completes. The difference
/// is where the link starts, and the link's length is end − start − pre-skip. Opus is 48000 Hz.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Ogg")]
public sealed class OggChainedStartGranuleTests
{
	[TestMethod]
	public void ContinuedGranules_Duration_IsEndMinusStartMinusPreSkip ()
	{
		// RFC 7845 §4.5: a link starts at its first audio page's granule less the samples that page completes.
		// Link 1: 100 packets of 960 samples complete 96000 on a page with granule 96000, so it starts at 0;
		// pre-skip 0, so it lasts 96000 samples (2 s). Link 2's granules run on from link 1: 50 packets complete
		// 48000 samples on a page with granule 144000, so it starts at 96000 and lasts 144000 − 96000 = 48000 (1 s).
		var chain = TestBuilders.Opus.TwoLinkChain (0, 100, 96_000, 50, 144_000);

		var duration = OggOpusFile.Read (chain).File!.Properties.Duration.TotalSeconds;

		Assert.AreEqual (3.0, duration, 0.001);
	}

	// Bytes that start no page before a link's last page: a reader resyncs at the next capture pattern (RFC 3533 §6,
	// "OggS" lets a decoder find page boundaries again), as ffmpeg 9.1 decodes 4.98 s of an ffmpeg Opus chain of
	// 2 s + 3 s with 100 such bytes before its last page, the same as without them. The same chain as above lasts 3 s.
	[TestMethod]
	public void JunkBeforeALinksLastPage_IsSkipped ()
	{
		var chain = TestBuilders.Opus.TwoLinkChain (0, 100, 96_000, 50, 144_000);
		var last = chain.AsSpan ().LastIndexOf ("OggS"u8);
		byte[] junked = [.. chain.AsSpan (0, last), .. Enumerable.Repeat ((byte)0x55, 100), .. chain.AsSpan (last)];

		var duration = OggOpusFile.Read (junked).File!.Properties.Duration.TotalSeconds;

		Assert.AreEqual (3.0, duration, 0.001);
	}

	// RFC 7845 §4.5 holds for any Ogg Opus stream, not only a link of a chain: a single stream cut from a live stream
	// or from a chain starts at its first audio page's granule less the samples that page completes. Link 2 of the
	// chain above, on its own: 50 packets complete 48000 samples on a page with granule 144000, so it starts at
	// 96000 and lasts 1 s. (ffmpeg 9.1 decodes link 2 cut from the corpus's chain_nooffset.opus to 65673 samples,
	// 1.368 s, where the granule alone says 2.725 s.)
	[TestMethod]
	[DataRow ("data")]
	[DataRow ("stream")]
	public void SingleStreamStartingPastZero_Duration_IsEndMinusStart (string entry)
	{
		var chain = TestBuilders.Opus.TwoLinkChain (0, 100, 96_000, 50, 144_000);
		var link2 = chain.AsSpan (SecondLinkStart (chain)).ToArray ();

		var duration = entry == "data"
			? OggOpusFile.Read (link2).File!.Properties.Duration.TotalSeconds
			: ((OggOpusFile)MediaFile.Read (new MemoryStream (link2), "/x.opus").File!).Properties.Duration.TotalSeconds;

		Assert.AreEqual (1.0, duration, 0.001);
	}

	// RFC 7845 §4.5 counts "the number of samples contained in packets that complete on that page", and RFC 6716
	// §3.1 gives a packet's samples: the frame size of the TOC byte's configuration (31, the top five bits of 0xF8
	// to 0xFB, is a 20 ms CELT frame: 960 samples at 48 kHz) times the frame count its low two bits code: 0 is one
	// frame, 1 is two frames of equal size, 2 is two frames of different sizes, 3 is the count in the next byte's low
	// six bits. Link 2's first audio page holds a packet of each code, each laid out as §3.2 requires:
	//   code 0, F8 and a frame of 2 bytes: 960 samples
	//   code 1, F9 and two frames of 2 bytes: 1920
	//   code 2, FA, the first frame's length (1), that frame, then a frame of 2 bytes: 1920
	//   code 3, FB, 03 (constant bit rate, no padding, 3 frames) and three frames of 2 bytes: 2880
	// They complete 7680 samples on a page whose granule position is 17280, so the link starts at 9600, where link 1
	// (ten code 0 packets, granule 9600) ends. Its second page's five code 0 packets end at 22080. With a pre-skip of
	// 312 in each link (RFC 7845 §4.3), link 1 plays 9600 - 312 = 9288 samples and link 2 22080 - 9600 - 312 = 12168.
	// No page comes from the library's page writer.
	static byte[] LinkOfTenFrames (uint serial) =>
		[
			.. TestBuilders.Ogg.CreatePage (TestBuilders.Opus.CreateOpusHeadPacket (channels: 2, preSkip: 312), 0, OggPageFlags.BeginOfStream, serial),
			.. TestBuilders.Ogg.CreatePage ([.. "OpusTags"u8, .. Xiph.XiphSpec.CommentHeader ("Encoder", "TITLE=One")], 1, OggPageFlags.None, serial),
			.. TestBuilders.Ogg.CreatePageOfPackets ([.. Enumerable.Range (0, 10).Select (i => new byte[] { 0xF8, (byte)i, 0x00 })], 2, OggPageFlags.EndOfStream, serial, 9600)];

	static byte[] LinkOfEveryFrameCountCode (uint serial) =>
		[
			.. TestBuilders.Ogg.CreatePage (TestBuilders.Opus.CreateOpusHeadPacket (channels: 2, preSkip: 312), 0, OggPageFlags.BeginOfStream, serial),
			.. TestBuilders.Ogg.CreatePage ([.. "OpusTags"u8, .. Xiph.XiphSpec.CommentHeader ("Encoder", "TITLE=Two")], 1, OggPageFlags.None, serial),
			.. TestBuilders.Ogg.CreatePageOfPackets (
				[[0xF8, 1, 1], [0xF9, 2, 2, 3, 3], [0xFA, 0x01, 4, 5, 5], [0xFB, 0x03, 6, 6, 7, 7, 8, 8]],
				2, OggPageFlags.None, serial, 17280),
			.. TestBuilders.Ogg.CreatePageOfPackets ([.. Enumerable.Range (0, 5).Select (i => new byte[] { 0xF8, (byte)i, 0x00 })], 3, OggPageFlags.EndOfStream, serial, 22080)];

	[TestMethod]
	[DataRow ("data")]
	[DataRow ("stream")]
	public void ContinuedGranules_PacketsOfEveryFrameCountCode_CountTheirFrames (string entry)
	{
		byte[] chain = [.. LinkOfTenFrames (0x5001), .. LinkOfEveryFrameCountCode (0x5002)];

		var duration = entry == "data"
			? OggOpusFile.Read (chain).File!.Properties.Duration
			: ((OggOpusFile)MediaFile.Read (new MemoryStream (chain), "/x.opus").File!).Properties.Duration;

		// 9288 + 12168 = 21456 samples at 48 kHz: 447 ms.
		Assert.AreEqual (TimeSpan.FromMilliseconds (447), duration);
	}

	[TestMethod]
	[DataRow ("data")]
	[DataRow ("stream")]
	public void SingleStreamStartingPastZero_PacketsOfEveryFrameCountCode_CountTheirFrames (string entry)
	{
		var link = LinkOfEveryFrameCountCode (0x5002);

		var duration = entry == "data"
			? OggOpusFile.Read (link).File!.Properties.Duration
			: ((OggOpusFile)MediaFile.Read (new MemoryStream (link), "/x.opus").File!).Properties.Duration;

		// 12168 samples at 48 kHz: 253.5 ms, 2535000 ticks of 100 ns.
		Assert.AreEqual (TimeSpan.FromTicks (2_535_000), duration);
	}

	// The second page whose header type has the beginning-of-stream flag (RFC 3533 §6, bit 0x02).
	static int SecondLinkStart (byte[] chain)
	{
		var seen = 0;
		for (var at = chain.AsSpan ().IndexOf ("OggS"u8); at >= 0; at = chain.AsSpan (at + 1).IndexOf ("OggS"u8) is var next && next >= 0 ? at + 1 + next : -1) {
			if ((chain[at + 5] & 0x02) != 0 && ++seen == 2)
				return at;
		}

		throw new InvalidOperationException ("no second link");
	}

	// `cat a.opus a.opus` gives a chain whose links share a serial. RFC 3533 §4 wants serials unique, but readers
	// play it whole: ffmpeg 9.1 decodes 280870 samples (5.851 s) of two copies of the corpus's test-2-stereo.opus,
	// each 2.926 s. Each link here is 40 pages of 960 samples, 0.8 s, so the chain is 1.6 s.
	[TestMethod]
	[DataRow ("data")]
	[DataRow ("stream")]
	public void LinksSharingASerial_Duration_SumsBoth (string entry)
	{
		var chain = TestBuilders.Opus.TwoLinkPaged (40, 200, sameSerial: true);

		var duration = entry == "data"
			? OggOpusFile.Read (chain).File!.Properties.Duration.TotalSeconds
			: ((OggOpusFile)MediaFile.Read (new MemoryStream (chain), "/x.opus").File!).Properties.Duration.TotalSeconds;

		Assert.AreEqual (1.6, duration, 0.001);
	}

	// Three copies: the probes at a quarter, a half and three quarters land inside links 1, 2 and 3, not on a
	// beginning-of-stream page, so only the page sequence going back shows the restarts. A span read once took the
	// sequence from a pooled buffer it never filled, so the answer depended on what the pool held: zeroed, it read one
	// link. Each link is 40 pages of 960 samples, 0.8 s, so the chain is 2.4 s.
	[TestMethod]
	[DataRow ("data", (byte)0x00)]
	[DataRow ("data", (byte)0xFF)]
	[DataRow ("stream", (byte)0x00)]
	public void ThreeLinksSharingASerial_Duration_SumsAllWhateverThePoolHolds (string entry, byte poolFill)
	{
		var chain = TestBuilders.Opus.LinksPaged (3, 40, 200, sameSerial: true);
		var pooled = System.Buffers.ArrayPool<byte>.Shared.Rent (27 + 255);
		pooled.AsSpan ().Fill (poolFill);
		System.Buffers.ArrayPool<byte>.Shared.Return (pooled);

		var duration = entry == "data"
			? OggOpusFile.Read (chain).File!.Properties.Duration.TotalSeconds
			: ((OggOpusFile)MediaFile.Read (new MemoryStream (chain), "/x.opus").File!).Properties.Duration.TotalSeconds;

		Assert.AreEqual (2.4, duration, 0.001);
	}

	// A link may end with an empty end-of-stream page whose granule is -1: no packet finishes on it (RFC 3533 §6).
	// The bisection for the link's last pages can land on that page; the link's last granule is still on the page
	// before it. Link 1: 100 pages of one 960-sample packet (2.0 s), then the empty page. Link 2: 99 pages (1.98 s).
	[TestMethod]
	[DataRow (100, 99)]
	[DataRow (100, 100)]
	[DataRow (200, 99)]
	[DataRow (300, 150)]
	public void LinkEndingInAnEmptyPage_KeepsTheGranuleBeforeIt (int link1Pages, int link2Pages)
	{
		var packet = new byte[1000];
		packet[0] = 0xF8;
		var bytes = new List<byte> ();
		bytes.AddRange (OggPageHelper.BuildOggPage ([TestBuilders.Opus.CreateOpusHeadPacket (channels: 2, preSkip: 0)], OggPageFlags.BeginOfStream, 0, 0x4001, 0));
		bytes.AddRange (OggPageHelper.BuildOggPage ([TestBuilders.Opus.CreateOpusTagsPacket (new TagLibSharp2.Xiph.VorbisComment ())], OggPageFlags.None, 0, 0x4001, 1));
		for (var i = 0; i < link1Pages; i++)
			bytes.AddRange (OggPageHelper.BuildOggPage ([packet], OggPageFlags.None, (ulong)(i + 1) * 960, 0x4001, (uint)(i + 2)));
		bytes.AddRange (OggPageHelper.BuildOggPage ([], OggPageFlags.EndOfStream, ulong.MaxValue, 0x4001, (uint)(link1Pages + 2)));
		bytes.AddRange (TestBuilders.Opus.LinksPaged (1, link2Pages, 1000));
		var chain = bytes.ToArray ();

		var data = OggOpusFile.Read (chain).File!.Properties.Duration.TotalSeconds;
		var stream = ((OggOpusFile)MediaFile.Read (new MemoryStream (chain), "/x.opus").File!).Properties.Duration.TotalSeconds;

		var expected = (link1Pages + link2Pages) * 960 / 48000.0;
		Assert.AreEqual (expected, data, 0.001, "data");
		Assert.AreEqual (expected, stream, 0.001, "stream");
	}

	// A single stream starting past zero (RFC 7845 §4.5) whose comment header holds a picture: 50 packets of 960
	// samples complete 48000 samples on a page with granule 144000, so it starts at 96000 and lasts 1 s. A skip read
	// rebuilds the header pages without the picture, so the audio's offset in the file is not its offset in them.
	[TestMethod]
	[DataRow (false)]
	[DataRow (true)]
	public void SingleStreamStartingPastZero_WithAPicture_SkipReadAgrees (bool skipPictures)
	{
		var comment = new TagLibSharp2.Xiph.VorbisComment ();
		comment.AddPicture (new TagLibSharp2.Xiph.FlacPicture ("image/png", PictureType.FrontCover, "", new BinaryData (new byte[400]), 1, 1, 24, 0));
		var audio = new byte[50][];
		for (var i = 0; i < audio.Length; i++)
			audio[i] = [0xF8, 0x00, 0x00];
		byte[] file = [
			.. OggPageHelper.BuildOggPage ([TestBuilders.Opus.CreateOpusHeadPacket (channels: 2, preSkip: 0)], OggPageFlags.BeginOfStream, 0, 0x5001, 0),
			.. OggPageHelper.BuildOggPage ([TestBuilders.Opus.CreateOpusTagsPacket (comment)], OggPageFlags.None, 0, 0x5001, 1),
			.. OggPageHelper.BuildOggPage (audio, OggPageFlags.EndOfStream, 144_000, 0x5001, 2),
		];

		var result = MediaFile.ReadFromData (file, new MediaReadOptions { SkipPictures = skipPictures }, "x.opus");

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (1.0, ((IMediaFile)result.File!).AudioProperties!.Duration.TotalSeconds, 0.001);
	}

	// A packet's TOC byte (RFC 6716 §3.1) says how many samples it decodes to; a 0-byte packet decodes to none. Lacing
	// [0, 3]: an empty packet, then one 20 ms packet (TOC 0xF8, 960 samples) on a page with granule 48000, so the stream
	// starts at 47040 (RFC 7845 §4.5) and lasts 960 samples, 0.02 s. Peeking two bytes at the empty packet read the next
	// packet's TOC and counted it twice.
	[TestMethod]
	[DataRow ("data")]
	[DataRow ("stream")]
	public void EmptyPacketBeforeTheFirstAudioPacket_DecodesToNothing (string entry)
	{
		var file = SingleAudioPage ([[], [0xF8, 0x00, 0x00]], 48_000);

		Assert.AreEqual (0.02, Duration (file, entry), 0.0001);
	}

	// 255 packets on the first audio page: the start is found from one read of the page body, not one per packet.
	// 255 * 960 samples complete on a page with granule 244800, so the stream starts at 0 and lasts 5.1 s.
	[TestMethod]
	public void ManyPacketsOnTheFirstAudioPage_ReadTheBodyOnce ()
	{
		var packets = new byte[255][];
		for (var i = 0; i < packets.Length; i++)
			packets[i] = [0xF8, 0x00];
		var file = SingleAudioPage (packets, 255 * 960);
		var stream = new CountingStream (new MemoryStream (file));

		var result = MediaFile.Read (stream, "/x.opus");

		Assert.AreEqual (5.1, ((IMediaFile)result.File!).AudioProperties!.Duration.TotalSeconds, 0.0001);
		Assert.IsLessThan (64, stream.ReadCalls, $"{stream.ReadCalls} reads");
	}

	static byte[] SingleAudioPage (byte[][] packets, ulong granule) => [
		.. OggPageHelper.BuildOggPage ([TestBuilders.Opus.CreateOpusHeadPacket (channels: 2, preSkip: 0)], OggPageFlags.BeginOfStream, 0, 0x7001, 0),
		.. OggPageHelper.BuildOggPage ([TestBuilders.Opus.CreateOpusTagsPacket (new TagLibSharp2.Xiph.VorbisComment ())], OggPageFlags.None, 0, 0x7001, 1),
		.. OggPageHelper.BuildOggPage (packets, OggPageFlags.EndOfStream, granule, 0x7001, 2),
	];

	static double Duration (byte[] file, string entry) => entry == "data"
		? OggOpusFile.Read (file).File!.Properties.Duration.TotalSeconds
		: ((OggOpusFile)MediaFile.Read (new MemoryStream (file), "/x.opus").File!).Properties.Duration.TotalSeconds;

	// Links that share a serial (cat of files with one serial; RFC 3533 §4 wants serials unique, but ffmpeg plays such
	// a chain whole) in the shapes a few probes can miss: a short first link (grok's ffmpeg 0.5 s + 3.0 s join is 13% /
	// 87%), five equal copies (whose probes can all land at rising sequence numbers), pages larger than one probe's
	// first read (in links longer than the 64 audio pages the lead walk reads, so only the probes find the restarts),
	// and a repeated link before a link of another serial (cat a a b). Each page is one 960-sample packet
	// at 48 kHz, 0.02 s, so the chain lasts 0.02 s per audio page.
	[TestMethod]
	[DataRow ("short first", "data")]
	[DataRow ("short first", "stream")]
	[DataRow ("10/90", "data")]
	[DataRow ("10/90", "stream")]
	[DataRow ("five copies", "data")]
	[DataRow ("five copies", "stream")]
	[DataRow ("big pages", "data")]
	[DataRow ("big pages", "stream")]
	[DataRow ("cat a a b", "data")]
	[DataRow ("cat a a b", "stream")]
	public void LinksSharingASerial_InShapesAFewProbesMiss_SumAll (string shape, string entry)
	{
		var (chain, pages) = shape switch {
			"short first" => ((byte[])[.. TestBuilders.Opus.LinksPaged (1, 5, 200), .. TestBuilders.Opus.LinksPaged (1, 40, 200)], 45),
			"10/90" => ([.. TestBuilders.Opus.LinksPaged (1, 10, 500), .. TestBuilders.Opus.LinksPaged (1, 90, 500)], 100),
			"five copies" => (TestBuilders.Opus.LinksPaged (5, 100, 500, sameSerial: true), 500),
			"big pages" => (TestBuilders.Opus.LinksPaged (3, 70, 16_384, sameSerial: true), 210),
			_ => ([.. TestBuilders.Opus.LinksPaged (1, 70, 500), .. TestBuilders.Opus.LinksPaged (2, 70, 500)], 210),
		};

		Assert.AreEqual (pages * 0.02, Duration (chain, entry), 0.001);
	}

	[TestMethod]
	public void EndTrimmedFirstPage_StartsTheLinkAtZero ()
	{
		// RFC 7845 §4.5: a granule below the samples its page completes is allowed only on an end-of-stream page,
		// and the demuxer then uses an initial granule of 0. Link 1: 100 packets complete 96000 samples on its one
		// page, whose granule is 95000, so it lasts 95000 samples. Link 2 starts at 0 and lasts 48000.
		// (95000 + 48000) / 48000 = 2.979166 s.
		var chain = TestBuilders.Opus.TwoLinkChain (0, 100, 95_000, 50, 48_000);

		var duration = OggOpusFile.Read (chain).File!.Properties.Duration.TotalSeconds;

		Assert.AreEqual (143_000 / 48_000.0, duration, 0.001);
	}

	// The decoded length: ffmpeg 9.1 `-i <file> -f s16le -ac 1 -ar 48000 -` gives 4389618, 4358219 and 1440000
	// samples, which RFC 7845 §4.5's rule reproduces exactly link by link. ffprobe's format duration is not the
	// oracle: 90.802729 s for chain_nooffset.opus (its last granule over 48000) and N/A for the other two.
	// chain_nooffset.opus: 67 links of one page each, granules running on from link to link.
	[TestMethod]
	[DataRow ("opus/chain_nooffset.opus", 91.450375)]
	[DataRow ("opus/chain_offset.opus", 90.796229)]
	[DataRow ("ybrid/opus/440Hz-v1.opus", 30.0)]
	public void Corpus_ChainedOpus_DurationMatchesTheMeasuredLength (string sample, double seconds)
	{
		var path = Corpus.Sample (sample);

		var duration = OggOpusFile.Read (File.ReadAllBytes (path)).File!.Properties.Duration.TotalSeconds;

		Assert.AreEqual (seconds, duration, 0.001, sample);
	}
}
