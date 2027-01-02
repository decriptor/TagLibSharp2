// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Core;
using TagLibSharp2.Ogg;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.Tests.Kit;
using TagLibSharp2.Xiph;

namespace TagLibSharp2.Tests.Ogg;

/// <summary>
/// #309: Chained Ogg files compute duration as the sum of every link's duration (each from its own last granule
/// position, minus pre-skip for Opus) and bitrate from total audio bytes over total duration, without reading audio
/// payloads on stream reads. Single-link files stay on the fast tail-window path.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Ogg")]
public sealed class OggChainedPropertiesTests
{
	static byte[] BuildOpusLink (uint serial, ushort preSkip, ulong lastGranule, int audioPayloadBytes, string title)
	{
		var head = TestBuilders.Opus.CreateOpusHeadPacket (channels: 2, preSkip: preSkip);
		var comment = new VorbisComment { Title = title };
		var tags = TestBuilders.Opus.CreateOpusTagsPacket (comment);

		var p0 = OggPageHelper.BuildOggPage ([head], OggPageFlags.BeginOfStream, 0, serial, 0);
		var p1 = OggPageHelper.BuildOggPage ([tags], OggPageFlags.None, 0, serial, 1);
		var p2 = OggPageHelper.BuildOggPage (TestBuilders.Opus.AudioPackets (audioPayloadBytes, lastGranule), OggPageFlags.EndOfStream, lastGranule, serial, 2);
		return [.. p0, .. p1, .. p2];
	}

	static byte[] BuildVorbisLink (uint serial, uint sampleRate, int bitrateNominal, ulong lastGranule, int audioPayloadBytes, string title)
	{
		var ident = CreateVorbisIdent (channels: 2, sampleRate: sampleRate, bitrateNominal: bitrateNominal);
		var commentData = new VorbisComment { Title = title }.Render ().ToArray ();
		byte[] comment = [0x03, .. "vorbis"u8, .. commentData, 0x01];
		var setup = TestBuilders.Ogg.CreateSetupPacket ();

		var p0 = OggPageHelper.BuildOggPage ([ident], OggPageFlags.BeginOfStream, 0, serial, 0);
		var p1 = OggPageHelper.BuildOggPage ([comment, setup], OggPageFlags.None, 0, serial, 1);
		var p2 = OggPageHelper.BuildOggPage ([new byte[audioPayloadBytes]], OggPageFlags.EndOfStream, lastGranule, serial, 2);
		return [.. p0, .. p1, .. p2];
	}

	static byte[] CreateVorbisIdent (byte channels, uint sampleRate, int bitrateNominal)
	{
		var packet = new byte[30];
		packet[0] = 0x01;
		"vorbis"u8.CopyTo (packet.AsSpan (1));
		packet[11] = channels;
		BinaryPrimitives.WriteUInt32LittleEndian (packet.AsSpan (12), sampleRate);
		BinaryPrimitives.WriteInt32LittleEndian (packet.AsSpan (20), bitrateNominal);
		packet[28] = 0xB8;
		packet[29] = 0x01;
		return packet;
	}

	static byte[] BuildOggFlacLink (uint serial, int sampleRate, ulong streamInfoSamples, ulong lastGranule, int audioPayloadBytes, string title)
	{
		var mapping = CreateOggFlacMapping (sampleRate, channels: 2, bitsPerSample: 16, totalSamples: streamInfoSamples, headerPackets: 1);
		var comment = new VorbisComment { Title = title }.Render ().ToArray ();
		var commentBlock = new byte[4 + comment.Length];
		commentBlock[0] = 0x84; // last-metadata-block + VORBIS_COMMENT (4)
		commentBlock[1] = (byte)((comment.Length >> 16) & 0xFF);
		commentBlock[2] = (byte)((comment.Length >> 8) & 0xFF);
		commentBlock[3] = (byte)(comment.Length & 0xFF);
		comment.CopyTo (commentBlock, 4);

		var audioPacket = new byte[Math.Max (2, audioPayloadBytes)];
		audioPacket[0] = 0xFF;
		audioPacket[1] = 0xF8;

		var p0 = OggPageHelper.BuildOggPage ([mapping], OggPageFlags.BeginOfStream, 0, serial, 0);
		var p1 = OggPageHelper.BuildOggPage ([commentBlock], OggPageFlags.None, 0, serial, 1);
		var p2 = OggPageHelper.BuildOggPage ([audioPacket], OggPageFlags.EndOfStream, lastGranule, serial, 2);
		return [.. p0, .. p1, .. p2];
	}

	static byte[] CreateOggFlacMapping (int sampleRate, int channels, int bitsPerSample, ulong totalSamples, ushort headerPackets)
	{
		var packet = new byte[51];
		packet[0] = 0x7F;
		"FLAC"u8.CopyTo (packet.AsSpan (1));
		packet[5] = 1; // major
		packet[6] = 0; // minor
		BinaryPrimitives.WriteUInt16BigEndian (packet.AsSpan (7), headerPackets);
		"fLaC"u8.CopyTo (packet.AsSpan (9));
		packet[13] = 0x00; // STREAMINFO
		packet[16] = 34;   // length 34
		ulong packed = ((ulong)(sampleRate & 0xFFFFF) << 44)
			| ((ulong)((channels - 1) & 0x7) << 41)
			| ((ulong)((bitsPerSample - 1) & 0x1F) << 36)
			| (totalSamples & 0xFFFFFFFFF);
		BinaryPrimitives.WriteUInt64BigEndian (packet.AsSpan (27), packed);
		return packet;
	}

	[TestMethod]
	public void ChainedOpus_SumsLinkDurationsAndAudioBytes_AcrossAllReadEntries ()
	{
		// 3 links: 2 s (preSkip 312), 3 s (preSkip 400), 5 s (preSkip 312) => 10 s total.
		var link1 = BuildOpusLink (0x1001, 312, (48000 * 2) + 312, 16000, "Link 1");
		var link2 = BuildOpusLink (0x1002, 400, (48000 * 3) + 400, 24000, "Link 2");
		var link3 = BuildOpusLink (0x1003, 312, (48000 * 5) + 312, 40000, "Link 3");
		byte[] chain = [.. link1, .. link2, .. link3];

		var fromSpan = OggOpusFile.Read (chain).File!;
		Assert.AreEqual (10.0, fromSpan.Properties.Duration.TotalSeconds, 0.001);

		// The audio bytes by hand, with no page the library built. A page is 27 bytes, a lacing value for each 255
		// bytes of a packet and one for its rest, and the packets (RFC 3533 §6). TestBuilders.Opus.AudioPackets gives a
		// link one packet for each 960 samples of its granule, rounded up, of equal size but for the last:
		//   link 1: 96312 samples, 101 packets: 100 of 158 bytes and one of 200; 101 lacing values; 27 + 101 + 16000 = 16128
		//   link 2: 144400 samples, 151 packets: 150 of 158 bytes and one of 300 (255 + 45); 152 values; 27 + 152 + 24000 = 24179
		//   link 3: 240312 samples, 251 packets: 250 of 159 bytes and one of 250; 251 values; 27 + 251 + 40000 = 40278
		// 80585 bytes * 8 / 10 s = 64468 bps, / 1000 = 64.468, truncated: 64 kbps. The six header pages are not audio (RFC 7845 §3).
		Assert.AreEqual (80585L, OggWindow.TryReadChainTotals (chain, OggHeaderKind.Opus)!.Value.AudioBytes);
		Assert.AreEqual (TimeSpan.FromSeconds (10), fromSpan.Properties.Duration, "(96312 - 312) + (144400 - 400) + (240312 - 312) samples at 48 kHz (RFC 7845 §4.3)");
		Assert.AreEqual (64, fromSpan.Properties.Bitrate);

		// Seekable stream, non-seekable stream, path, and SkipPictures all agree.
		var fs = new MockFileSystem ();
		fs.AddFile ("/chain.opus", chain);
		using var streamRead = (OggOpusFile)MediaFile.Read (new MemoryStream (chain, writable: false), "/chain.opus").File!;
		using var noSeekRead = (OggOpusFile)MediaFile.Read (new NonSeekableStream (chain), "/chain.opus").File!;
		using var pathRead = (OggOpusFile)MediaFile.Read ("/chain.opus", fs).File!;
		using var skipRead = (OggOpusFile)MediaFile.Read ("/chain.opus", new MediaReadOptions { SkipPictures = true }, fs).File!;

		foreach (var opus in new[] { streamRead, noSeekRead, pathRead, skipRead }) {
			Assert.AreEqual (fromSpan.Properties.Duration, opus.Properties.Duration);
			Assert.AreEqual (fromSpan.Properties.Bitrate, opus.Properties.Bitrate);
		}
	}

	[TestMethod]
	public void ChainedOpus_HeaderOnlyWalk_SkipsAudioPayloadsOnStream ()
	{
		// Build a ~400 KB 2-link chained Opus file (8 audio pages of 50 KB each).
		byte[] BuildLargeLink (uint serial, ulong totalSamples)
		{
			var head = TestBuilders.Opus.CreateOpusHeadPacket (channels: 2, preSkip: 312);
			var tags = TestBuilders.Opus.CreateOpusTagsPacket (new VorbisComment { Title = "Large" });
			var pages = new List<byte> ();
			pages.AddRange (OggPageHelper.BuildOggPage ([head], OggPageFlags.BeginOfStream, 0, serial, 0));
			pages.AddRange (OggPageHelper.BuildOggPage ([tags], OggPageFlags.None, 0, serial, 1));
			// Each page's granule is the samples its packets complete (RFC 7845 §4); the 312 pre-skip samples are
			// decoded too, so the last, end-of-stream page carries them and trims the end (§4.4).
			ulong done = 0;
			for (uint i = 0; i < 4; i++) {
				var flags = i == 3 ? OggPageFlags.EndOfStream : OggPageFlags.None;
				var granule = i == 3 ? totalSamples + 312 : (i + 1) * totalSamples / 4;
				pages.AddRange (OggPageHelper.BuildOggPage (TestBuilders.Opus.AudioPackets (50_000, granule - done), flags, granule, serial, i + 2));
				done = granule;
			}
			return [.. pages];
		}

		byte[] chain = [.. BuildLargeLink (0x4001, 48000 * 4), .. BuildLargeLink (0x4002, 48000 * 6)];

		using var walkCounting = new CountingStream (new MemoryStream (chain, writable: false));
		var totals = OggWindow.TryReadChainTotals (walkCounting, OggHeaderKind.Opus);
		Assert.IsNotNull (totals);
		Assert.AreEqual (10.0, totals.Value.Duration.TotalSeconds, 0.001);
		Assert.IsLessThan (4096L, walkCounting.BytesRead, $"header-only walk read {walkCounting.BytesRead} of {chain.Length}");

		using var fullCounting = new CountingStream (new MemoryStream (chain, writable: false));
		using var read = (OggOpusFile)MediaFile.Read (fullCounting, "/large-chain.opus").File!;
		Assert.AreEqual (10.0, read.Properties.Duration.TotalSeconds, 0.001);
		Assert.IsLessThan (chain.Length / 2, fullCounting.BytesRead, $"stream read {fullCounting.BytesRead} of {chain.Length}");
	}

	[TestMethod]
	public void ChainedVorbis_SumsLinkDurationsAcrossSampleRates_AndEntriesAgree ()
	{
		// Link 1: 44100 Hz, 2 s; Link 2: 48000 Hz, 3 s; Link 3: 44100 Hz, 5 s => 10 s total.
		var link1 = BuildVorbisLink (0x2001, 44100, 128000, 44100 * 2, 4000, "V1");
		var link2 = BuildVorbisLink (0x2002, 48000, 160000, 48000 * 3, 6000, "V2");
		var link3 = BuildVorbisLink (0x2003, 44100, 128000, 44100 * 5, 10000, "V3");
		byte[] chain = [.. link1, .. link2, .. link3];

		// The bitrate covers every link: its audio pages over its duration, as for Opus. Each link's one audio page
		// holds one packet, laced in 255-byte segments (RFC 3533 §6): 4000 bytes take 16 lacing values, 6000 take 24
		// and 10000 take 40, so the pages are 27 + 16 + 4000 = 4043, 27 + 24 + 6000 = 6051 and 27 + 40 + 10000 =
		// 10067 bytes. 20161 * 8 / 10 s = 16128.8 bps, 16 kbps; link 1's nominal 128 kbps is one link's.
		var fromSpan = OggVorbisFile.Read (chain).File!;
		Assert.AreEqual (10.0, fromSpan.Properties.Duration.TotalSeconds, 0.001);
		Assert.AreEqual (16, fromSpan.Properties.Bitrate);
		Assert.AreEqual (20161L, OggWindow.TryReadChainTotals (chain, OggHeaderKind.Vorbis)!.Value.AudioBytes, "the three audio pages, as the comment above adds them up");

		var fs = new MockFileSystem ();
		fs.AddFile ("/chain.ogg", chain);
		using var streamRead = (OggVorbisFile)MediaFile.Read (new MemoryStream (chain), "/chain.ogg").File!;
		using var noSeekRead = (OggVorbisFile)MediaFile.Read (new NonSeekableStream (chain), "/chain.ogg").File!;
		using var pathRead = (OggVorbisFile)MediaFile.Read ("/chain.ogg", fs).File!;
		using var skipRead = (OggVorbisFile)MediaFile.Read ("/chain.ogg", new MediaReadOptions { SkipPictures = true }, fs).File!;
		foreach (var vorbis in new[] { streamRead, noSeekRead, pathRead, skipRead }) {
			Assert.AreEqual (fromSpan.Properties.Duration, vorbis.Properties.Duration);
			Assert.AreEqual (fromSpan.Properties.Bitrate, vorbis.Properties.Bitrate);
		}
	}

	[TestMethod]
	public void ChainedOggFlac_SumsStreamInfoAndGranuleDurationsAndAudioBytes ()
	{
		// Link 1 has STREAMINFO totalSamples (2 s at 44100 Hz); Link 2 has totalSamples=0 and uses granule (3 s at 48000 Hz).
		var link1 = BuildOggFlacLink (0x3001, 44100, 44100 * 2, 44100 * 2, 20000, "F1");
		var link2 = BuildOggFlacLink (0x3002, 48000, 0, 48000 * 3, 30000, "F2");
		byte[] chain = [.. link1, .. link2];

		var fromSpan = OggFlacFile.Read (chain).File!;
		Assert.AreEqual (5.0, fromSpan.Properties.Duration.TotalSeconds, 0.001);

		// The audio bytes by hand, with no page the library built (RFC 3533 §6: a page is 27 bytes, its lacing values
		// and its body; a packet takes a lacing value for each 255 bytes and one for its rest):
		//   link 1: one packet of 20000 bytes, 78 × 255 + 110, 79 lacing values: 27 + 79 + 20000 = 20106
		//   link 2: one packet of 30000 bytes, 117 × 255 + 165, 118 lacing values: 27 + 118 + 30000 = 30145
		// 50251 bytes * 8 / 5 s = 80401.6 bps, / 1000 = 80.4016, truncated: 80 kbps. The four header pages are not audio.
		Assert.AreEqual (50251L, OggWindow.TryReadChainTotals (chain, OggHeaderKind.Flac)!.Value.AudioBytes);
		Assert.AreEqual (TimeSpan.FromSeconds (5), fromSpan.Properties.Duration, "88200 samples at 44100 Hz and 144000 at 48000 Hz");
		Assert.AreEqual (80, fromSpan.Properties.Bitrate);

		var fs = new MockFileSystem ();
		fs.AddFile ("/chain.oga", chain);
		using var streamRead = (OggFlacFile)MediaFile.Read (new MemoryStream (chain), "/chain.oga").File!;
		using var noSeekRead = (OggFlacFile)MediaFile.Read (new NonSeekableStream (chain), "/chain.oga").File!;
		using var pathRead = (OggFlacFile)MediaFile.Read ("/chain.oga", fs).File!;
		using var skipRead = (OggFlacFile)MediaFile.Read ("/chain.oga", new MediaReadOptions { SkipPictures = true }, fs).File!;
		foreach (var flac in new[] { streamRead, noSeekRead, pathRead, skipRead }) {
			Assert.AreEqual (fromSpan.Properties.Duration, flac.Properties.Duration);
			Assert.AreEqual (fromSpan.Properties.Bitrate, flac.Properties.Bitrate);
		}
	}

	// A Vorbis stream of 3000 samples at 44100 Hz, written from the Vorbis I specification with no page from the
	// library's writer: the identification header alone on the first page, the comment and setup headers on the
	// second, then two audio pages whose granule positions count the samples (§A.2). An audio packet's first bit is 0
	// (§4.3.1); with block sizes of 256 and 2048 (the byte 0xB8, §4.2.2) a packet returns at most 1024 samples and
	// the first returns none (§1.3.2), so the first page's two packets end at 1024 and the last page, which may cut
	// its last packet short, at 3000.
	static byte[] SpecVorbisLink (uint serial)
	{
		byte[][] audio = [[0x00, 1, 1], [0x02, 2, 2, 2], [0x04, 3], [0x06, 4, 4, 4, 4]];
		return [
			.. TestBuilders.Ogg.CreatePage (TestBuilders.Ogg.CreateIdentificationPacket (44100, 2, 128000), 0, OggPageFlags.BeginOfStream, serial),
			.. TestBuilders.Ogg.CreatePageOfPackets (
				[[0x03, .. "vorbis"u8, .. Xiph.XiphSpec.CommentHeader ("Encoder", "TITLE=Link"), 0x01], TestBuilders.Ogg.CreateSetupPacket (20)],
				1, OggPageFlags.None, serial),
			.. TestBuilders.Ogg.CreatePageOfPackets (audio[..2], 2, OggPageFlags.None, serial, 1024),
			.. TestBuilders.Ogg.CreatePageOfPackets (audio[2..], 3, OggPageFlags.EndOfStream, serial, 3000)];
	}

	// An Ogg FLAC stream of 9000 samples at 44100 Hz, written from the Ogg FLAC mapping
	// (https://xiph.org/flac/ogg_mapping.html) with no page from the library's writer: the first packet (0x7F, "FLAC",
	// version 1.0, one header packet to follow, "fLaC", STREAMINFO with that total and a block size of 4096), a
	// VORBIS_COMMENT block flagged last, then two audio pages of frames (sync code 0xFF 0xF8, RFC 9639 §9.1) whose
	// granule positions count the samples: two frames end at 8192, the third at 9000. A caller may give STREAMINFO
	// another total (0 is unknown, RFC 9639 §8.2) and the last page another granule position.
	static byte[] SpecOggFlacLink (uint serial, ulong total = 9000, ulong lastGranule = 9000)
	{
		var streamInfo = TestBuilders.Flac.CreateMetadataBlock (0, TestBuilders.Flac.CreateStreamInfoBody (44100, 2, 16, total));
		byte[][] audio = [[0xFF, 0xF8, 1, 1], [0xFF, 0xF8, 2, 2, 2], [0xFF, 0xF8, 3]];
		return [
			.. TestBuilders.Ogg.CreatePage ([0x7F, .. "FLAC"u8, 0x01, 0x00, 0x00, 0x01, .. "fLaC"u8, .. streamInfo], 0, OggPageFlags.BeginOfStream, serial),
			.. TestBuilders.Ogg.CreatePage (TestBuilders.Flac.CreateMetadataBlock (4, Xiph.XiphSpec.CommentHeader ("Encoder", "TITLE=Link"), last: true), 1, OggPageFlags.None, serial),
			.. TestBuilders.Ogg.CreatePageOfPackets (audio[..2], 2, OggPageFlags.None, serial, 8192),
			.. TestBuilders.Ogg.CreatePageOfPackets (audio[2..], 3, OggPageFlags.EndOfStream, serial, lastGranule)];
	}

	// `cat a.ogg a.ogg` gives a chain whose two links share a serial number. RFC 3533 §4 wants the serial numbers of a
	// chain's links to differ, but readers play such a file whole: ffmpeg 9.1 decodes 538952 samples of two copies of
	// the corpus's vorbis/Example.ogg (269188 samples each) and 1920000 of two copies of
	// oggflac/tearsofsteel-24bit-20s.oga (960000 each), as #351 measured. Two Vorbis links of 3000 samples are 6000,
	// and two Ogg FLAC links of 9000 are 18000, at 44100 Hz; a reader that takes the file for one stream reports half.
	[TestMethod]
	[DataRow ("vorbis", "data", false, 6000)]
	[DataRow ("vorbis", "data", true, 6000)]
	[DataRow ("vorbis", "stream", true, 6000)]
	[DataRow ("flac", "data", false, 18000)]
	[DataRow ("flac", "data", true, 18000)]
	[DataRow ("flac", "stream", true, 18000)]
	public void TwoLinks_SharingASerialOrNot_Duration_SumsBoth (string codec, string entry, bool sameSerial, int samples)
	{
		var second = sameSerial ? 0x6001u : 0x6002u;
		byte[] chain = codec == "vorbis"
			? [.. SpecVorbisLink (0x6001), .. SpecVorbisLink (second)]
			: [.. SpecOggFlacLink (0x6001), .. SpecOggFlacLink (second)];
		var name = codec == "vorbis" ? "/x.ogg" : "/x.oga";

		var file = entry == "data" ? MediaFile.ReadFromData (chain, name).File! : MediaFile.Read (new MemoryStream (chain), name).File!;

		Assert.IsInstanceOfType (file, codec == "vorbis" ? typeof (OggVorbisFile) : typeof (OggFlacFile));
		// To the 100 ns a TimeSpan holds; one sample is 22.7 µs.
		Assert.AreEqual (samples / 44100.0, ((IMediaFile)file).AudioProperties!.Duration.TotalSeconds, 1e-7);
	}

	// RFC 9639 §8.2: STREAMINFO holds the "Total number of interchannel samples in the stream. A value of 0 here means
	// the number of total samples is unknown." So a link's length is its STREAMINFO total when it has one, and its
	// last granule position when it has none, as a file of one stream is read (OggDurationTests:
	// OggFlacWithATotal_TakesTheDurationFromStreamInfo, OggFlacWithoutATotal_TakesTheDurationFromTheGranule). Here the
	// two disagree in the first link, so the one that is read shows: its STREAMINFO says 9000 samples and its last
	// page 8500. The second link has no total and its last page says 12000. 9000 + 12000 = 21000 samples at 44100 Hz;
	// the granule positions alone give 20500, and the totals alone 9000.
	[TestMethod]
	[DataRow ("data")]
	[DataRow ("stream")]
	public void ChainedOggFlac_ALinkWithAStreamInfoTotal_LastsThatLong_AndOneWithout_ToItsLastGranule (string entry)
	{
		byte[] chain = [.. SpecOggFlacLink (0x7001, total: 9000, lastGranule: 8500), .. SpecOggFlacLink (0x7002, total: 0, lastGranule: 12000)];

		var file = entry == "data" ? MediaFile.ReadFromData (chain, "/x.oga").File! : MediaFile.Read (new MemoryStream (chain), "/x.oga").File!;

		Assert.IsInstanceOfType<OggFlacFile> (file);
		// To the 100 ns a TimeSpan holds; one sample is 22.7 µs.
		Assert.AreEqual (21000 / 44100.0, ((IMediaFile)file).AudioProperties!.Duration.TotalSeconds, 1e-7);
	}

	[TestMethod]
	public void MultiplexedOpusWithTrailingNonAudioStream_KeepsAudioDuration ()
	{
		// Multiplexed: Opus BOS (serial 1), Skeleton BOS (serial 2), Opus tags + audio (2 s), trailing Skeleton EOS (granule 0).
		var head = TestBuilders.Opus.CreateOpusHeadPacket (channels: 2, preSkip: 312);
		var tags = TestBuilders.Opus.CreateOpusTagsPacket (new VorbisComment { Title = "Mux" });
		var skelBos = OggPageHelper.BuildOggPage (["fishead\0"u8.ToArray ()], OggPageFlags.BeginOfStream, 0, 0x9999, 0);
		var skelEos = OggPageHelper.BuildOggPage ([[]], OggPageFlags.EndOfStream, 0, 0x9999, 1);

		var p0 = OggPageHelper.BuildOggPage ([head], OggPageFlags.BeginOfStream, 0, 0x1111, 0);
		var p1 = OggPageHelper.BuildOggPage ([tags], OggPageFlags.None, 0, 0x1111, 1);
		var p2 = OggPageHelper.BuildOggPage (TestBuilders.Opus.AudioPackets (16000, (48000 * 2) + 312), OggPageFlags.EndOfStream, (48000 * 2) + 312, 0x1111, 2);
		byte[] mux = [.. p0, .. skelBos, .. p1, .. p2, .. skelEos];

		var fromSpan = OggOpusFile.Read (mux).File!;
		Assert.AreEqual (2.0, fromSpan.Properties.Duration.TotalSeconds, 0.001);
		// The bitrate counts the Opus stream's audio page (header, lacing and 16,000 bytes of packets) over its 2 s,
		// truncated to whole kbps; the Skeleton stream's pages are not audio.
		Assert.AreEqual ((int)(p2.Length * 8 / 2.0 / 1000), fromSpan.Properties.Bitrate, $"audio page {p2.Length} bytes");
		// By hand: the audio page holds 101 packets (96312 samples, 960 a packet, rounded up), 100 of 158 bytes and one
		// of 200, so 101 lacing values: 27 + 101 + 16000 = 16128 bytes (RFC 3533 §6). Over (96312 - 312) / 48000 = 2 s
		// that is 64512 bits a second, 64 kbps.
		Assert.AreEqual (TimeSpan.FromSeconds (2), fromSpan.Properties.Duration);
		Assert.AreEqual (64, fromSpan.Properties.Bitrate);

		using var streamRead = (OggOpusFile)MediaFile.Read (new MemoryStream (mux), "/mux.opus").File!;
		Assert.AreEqual (fromSpan.Properties.Duration, streamRead.Properties.Duration);
		Assert.AreEqual (fromSpan.Properties.Bitrate, streamRead.Properties.Bitrate);
	}

	[TestMethod]
	public void MultiplexedTwoConcurrentOpusStreams_TakesMaxDurationNotSum ()
	{
		// Two parallel Opus tracks in one multiplexed segment (2 s and 3 s): duration is max(2, 3) = 3 s, not 5 s.
		var head = TestBuilders.Opus.CreateOpusHeadPacket (channels: 2, preSkip: 312);
		var tags = TestBuilders.Opus.CreateOpusTagsPacket (new VorbisComment { Title = "Dual" });

		var bos1 = OggPageHelper.BuildOggPage ([head], OggPageFlags.BeginOfStream, 0, 0xA001, 0);
		var bos2 = OggPageHelper.BuildOggPage ([head], OggPageFlags.BeginOfStream, 0, 0xA002, 0);
		var tags1 = OggPageHelper.BuildOggPage ([tags], OggPageFlags.None, 0, 0xA001, 1);
		var tags2 = OggPageHelper.BuildOggPage ([tags], OggPageFlags.None, 0, 0xA002, 1);
		var audio1 = OggPageHelper.BuildOggPage (TestBuilders.Opus.AudioPackets (16000, (48000 * 2) + 312), OggPageFlags.EndOfStream, (48000 * 2) + 312, 0xA001, 2);
		var audio2 = OggPageHelper.BuildOggPage (TestBuilders.Opus.AudioPackets (24000, (48000 * 3) + 312), OggPageFlags.EndOfStream, (48000 * 3) + 312, 0xA002, 2);
		byte[] mux = [.. bos1, .. bos2, .. tags1, .. tags2, .. audio1, .. audio2];

		var fromSpan = OggOpusFile.Read (mux).File!;
		Assert.AreEqual (3.0, fromSpan.Properties.Duration.TotalSeconds, 0.001);

		using var streamRead = (OggOpusFile)MediaFile.Read (new MemoryStream (mux), "/dual.opus").File!;
		Assert.AreEqual (fromSpan.Properties.Duration, streamRead.Properties.Duration);
		Assert.AreEqual (fromSpan.Properties.Bitrate, streamRead.Properties.Bitrate);
	}

	[TestMethod]
	public void EndedOpusLinkFollowedByNonMatchingBosWithSameSerial_DoesNotCorruptDuration ()
	{
		// Link 1 (Opus, serial 0x5555, 2 s, EOS) followed by a non-Opus BOS reusing serial 0x5555 with a huge granule.
		var link1 = BuildOpusLink (0x5555, 312, (48000 * 2) + 312, 16000, "Opus");
		var foreignBos = OggPageHelper.BuildOggPage (["fishead\0"u8.ToArray ()], OggPageFlags.BeginOfStream, 0, 0x5555, 0);
		var foreignData = OggPageHelper.BuildOggPage ([new byte[8000]], OggPageFlags.EndOfStream, 48000 * 99, 0x5555, 1);
		byte[] bytes = [.. link1, .. foreignBos, .. foreignData];

		var totals = OggWindow.TryReadChainTotals (bytes, OggHeaderKind.Opus);
		Assert.IsNotNull (totals);
		Assert.AreEqual (2.0, totals.Value.Duration.TotalSeconds, 0.001);
	}

	[TestMethod]
	public void ChainedOggFlac_ExtraMetadataPastDeclaredCount_ExcludesMetadataFromAudioBytes ()
	{
		// Link 1 declares headerPackets=1 but carries an extra 20 KB PADDING metadata block before the 0xFF audio frame.
		var mapping1 = CreateOggFlacMapping (44100, channels: 2, bitsPerSample: 16, totalSamples: 44100 * 2, headerPackets: 1);
		var comment = new VorbisComment { Title = "F1" }.Render ().ToArray ();
		var commentBlock = new byte[4 + comment.Length];
		commentBlock[0] = 0x04; // VORBIS_COMMENT (not last)
		commentBlock[1] = (byte)((comment.Length >> 16) & 0xFF);
		commentBlock[2] = (byte)((comment.Length >> 8) & 0xFF);
		commentBlock[3] = (byte)(comment.Length & 0xFF);
		comment.CopyTo (commentBlock, 4);

		var paddingLen = 20_000;
		var paddingBlock = new byte[4 + paddingLen];
		paddingBlock[0] = 0x81; // last-metadata-block + PADDING (1)
		paddingBlock[1] = (byte)((paddingLen >> 16) & 0xFF);
		paddingBlock[2] = (byte)((paddingLen >> 8) & 0xFF);
		paddingBlock[3] = (byte)(paddingLen & 0xFF);

		var audioPacket1 = new byte[10_000];
		audioPacket1[0] = 0xFF;
		audioPacket1[1] = 0xF8;
		var audioPage1 = OggPageHelper.BuildOggPage ([audioPacket1], OggPageFlags.EndOfStream, 44100 * 2, 0x3101, 3);
		byte[] link1 = [
			.. OggPageHelper.BuildOggPage ([mapping1], OggPageFlags.BeginOfStream, 0, 0x3101, 0),
			.. OggPageHelper.BuildOggPage ([commentBlock], OggPageFlags.None, 0, 0x3101, 1),
			.. OggPageHelper.BuildOggPage ([paddingBlock], OggPageFlags.None, 0, 0x3101, 2),
			.. audioPage1,
		];

		var link2 = BuildOggFlacLink (0x3102, 44100, 44100 * 3, 44100 * 3, 15_000, "F2");
		var audioPacket2 = new byte[15_000];
		audioPacket2[0] = 0xFF;
		audioPacket2[1] = 0xF8;
		var audioPage2 = OggPageHelper.BuildOggPage ([audioPacket2], OggPageFlags.EndOfStream, 44100 * 3, 0x3102, 2);

		byte[] chain = [.. link1, .. link2];
		var expectedAudioBytes = (long)audioPage1.Length + audioPage2.Length;
		var totals = OggWindow.TryReadChainTotals (chain, OggHeaderKind.Flac);
		Assert.IsNotNull (totals);
		Assert.AreEqual (5.0, totals.Value.Duration.TotalSeconds, 0.001);
		Assert.AreEqual (expectedAudioBytes, totals.Value.AudioBytes);
	}
}
