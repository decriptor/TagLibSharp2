// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Ogg;
using TagLibSharp2.Tests.Xiph;
using TagLibSharp2.Xiph;

namespace TagLibSharp2.Tests.Ogg;

/// <summary>
/// A save of each Ogg codec, checked byte by byte without the library's reader (#351): the saved file is walked as
/// pages (RFC 3533 §6, each checksum recomputed), its packets are put together from the lacing values, the comment
/// packet is decoded as the codec's specification lays it out, and the audio pages are compared with the source's.
/// The source files are built from the specifications too: no byte of them comes from the library's writer. Each test
/// then reads the saved file back.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Ogg")]
public sealed class OggSavedBytesTests
{
	const uint Serial = 0x4F1A2B3C;
	const string Vendor = "Encoder 1.0";

	static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x11, 0x22, 0x33];

	// The picture the tests add, as a FLAC PICTURE block's body (RFC 9639 §8.8): front cover (3), 640 × 480, 24 bits
	// per pixel, not indexed. Every field differs from every other.
	static byte[] SpecPicture () => XiphSpec.Picture (3, "image/png", "front", 640, 480, 24, 0, Png);

	static FlacPicture NewPicture () => new ("image/png", PictureType.FrontCover, "front", new BinaryData (Png), 640, 480, 24, 0);

	// The comments each test expects after it sets the title and the artist and adds the picture: the ALBUM the source
	// held, kept. https://xiph.org/vorbis/doc/v-comment.html names TITLE, ARTIST and ALBUM.
	static readonly string[] EditedComments = ["ALBUM=Kept", "ARTIST=Ann", "TITLE=Dawn"];

	// The source's comment header: the vendor string and two comments (Vorbis I specification §5.2.1).
	static byte[] SourceComments () => XiphSpec.CommentHeader (Vendor, "TITLE=Old", "ALBUM=Kept");

	static string Sorted (IEnumerable<string> comments) => string.Join (" | ", comments.Order (StringComparer.Ordinal));

	// What a page says and holds, without its sequence number and checksum, which a save may renumber.
	static string Describe (XiphSpec.OggPage page) =>
		$"flags {page.Flags:X2} granule {page.Granule} lacing {Convert.ToHexString (page.Lacing)} body {Convert.ToHexString (page.Body)}";

	// The saved file's pages, all of the one stream, and its packets. The last audioPages pages are the source's audio
	// pages, and every page before them holds only headers. The headerPackets header packets end on the pages before
	// the audio, the last of them at the end of its page, the first is alone on the first page, and each header page's
	// granule position is 0, or all ones when no packet ends on it (XiphSpec.HeaderPacketsEndBeforeTheAudioPages): the
	// rule each test quotes from its mapping.
	static List<byte[]> PacketsOfASave (byte[] original, byte[] saved, int audioPages, int headerPackets)
	{
		var before = XiphSpec.OggPages (original);
		var after = XiphSpec.OggPages (saved);
		Assert.IsTrue (after.All (page => page.Serial == Serial), "every page is the stream's");
		var packets = XiphSpec.OggPackets (after, Serial);

		Assert.IsGreaterThanOrEqualTo (audioPages + 2, after.Count);
		for (var i = 1; i <= audioPages; i++)
			Assert.AreEqual (Describe (before[^i]), Describe (after[^i]), $"audio page {i} from the end");
		XiphSpec.HeaderPacketsEndBeforeTheAudioPages (after, headerPackets, audioPages);
		return packets;
	}

	// Two saves the page rule holds for and a narrower reading of it would refuse. A comment header longer than a page
	// leaves pages on which no packet ends, whose granule position is all ones (RFC 3533 §6). An identification header of
	// exactly 255 bytes takes two lacing values, 255 and 0, and is still one packet alone on its page.
	[TestMethod]
	public void Opus_ASaveWithACommentHeaderOfSeveralPages_KeepsThePageRule ()
	{
		var head = TestBuilders.Opus.CreateOpusHeadPacket (channels: 2, preSkip: 312);
		byte[][] audio = [[0xF8, 1, 1], [0xF8, 2, 2, 2]];
		byte[] original = [
			.. TestBuilders.Ogg.CreatePage (head, 0, OggPageFlags.BeginOfStream, Serial),
			.. TestBuilders.Ogg.CreatePage ([.. "OpusTags"u8, .. SourceComments ()], 1, OggPageFlags.None, Serial),
			.. TestBuilders.Ogg.CreatePageOfPackets (audio, 2, OggPageFlags.EndOfStream, Serial, 1920)];
		var file = OggOpusFile.Read (original).File!;
		var padding = new string ('p', 70_000);
		file.VorbisComment!.SetValue ("PADDING", padding);

		var saved = file.Render (original).ToArray ();

		var packets = PacketsOfASave (original, saved, audioPages: 1, headerPackets: 2);
		Assert.HasCount (2 + audio.Length, packets);
		var pages = XiphSpec.OggPages (saved);
		Assert.IsGreaterThan (3, pages.Count, "the comment header takes more than one page");
		Assert.AreEqual (ulong.MaxValue, pages[1].Granule, "no packet ends on the comment header's first page");
		var (_, comments, _) = XiphSpec.CommentHeader (packets[1].AsSpan (8));
		CollectionAssert.Contains (comments, "PADDING=" + padding);
		Assert.AreEqual (padding, OggOpusFile.Read (saved, validateCrc: true).File!.VorbisComment!.GetValue ("PADDING"));
	}

	[TestMethod]
	public void Opus_ASaveOfAnIdentificationHeaderOf255Bytes_KeepsThePageRule ()
	{
		// 21 bytes of header and a mapping table of 234 channels: 19 + 2 + 234 = 255 bytes (RFC 7845 §5.1.1).
		var original = TestBuilders.Opus.CreateFileWithStreamCounts (234, 255, 1, 0);
		var before = XiphSpec.OggPages (original);
		CollectionAssert.AreEqual (new byte[] { 255, 0 }, before[0].Lacing, "the fixture's first page: one packet of 255 bytes");
		var file = OggOpusFile.Read (original).File!;
		file.Title = "Dawn";

		var saved = file.Render (original).ToArray ();

		var after = XiphSpec.OggPages (saved);
		CollectionAssert.AreEqual (new byte[] { 255, 0 }, after[0].Lacing);
		XiphSpec.HeaderPacketsEndBeforeTheAudioPages (after, headerPackets: 2, audioPages: after.Count - 2);
		var packets = XiphSpec.OggPackets (after, after[0].Serial);
		CollectionAssert.AreEqual (XiphSpec.OggPackets (before, before[0].Serial)[0], packets[0], "OpusHead");
		Assert.HasCount (255, packets[0]);
		CollectionAssert.AreEqual ("OpusTags"u8.ToArray (), packets[1][..8], "the comment header's magic signature");
		Assert.AreEqual ("Dawn", OggOpusFile.Read (saved, validateCrc: true).File!.Title);
	}

	// The page rule refuses a page marked as continuing a packet that the page before it ended: here the comment
	// header's page, after an identification header of 255 bytes laced as 255 and 0. The same pages without the flag
	// are accepted, so it is the flag that is refused.
	[TestMethod]
	[DataRow (false)]
	[DataRow (true)]
	public void HeaderPacketsEndBeforeTheAudioPages_APageContinuingAPacketThatEnded_IsRefused (bool continued)
	{
		var source = XiphSpec.OggPages (TestBuilders.Opus.CreateFileWithStreamCounts (234, 255, 1, 0));
		var head = XiphSpec.OggPackets (source, source[0].Serial)[0];
		Assert.HasCount (255, head);
		byte[] file = [
			.. TestBuilders.Ogg.CreatePage (head, 0, OggPageFlags.BeginOfStream, Serial),
			.. TestBuilders.Ogg.CreatePage (
				[.. "OpusTags"u8, .. SourceComments ()], 1, continued ? OggPageFlags.Continuation : OggPageFlags.None, Serial),
			.. TestBuilders.Ogg.CreatePage ([0xF8, 1, 1], 2, OggPageFlags.EndOfStream, Serial, granulePosition: 960)];
		var pages = XiphSpec.OggPages (file);
		CollectionAssert.AreEqual (new byte[] { 255, 0 }, pages[0].Lacing);
		Assert.AreEqual (continued, pages[1].Continued);

		if (!continued) {
			XiphSpec.HeaderPacketsEndBeforeTheAudioPages (pages, headerPackets: 2, audioPages: 1);
			return;
		}

		var refused = Assert.ThrowsExactly<AssertFailedException> (
			() => XiphSpec.HeaderPacketsEndBeforeTheAudioPages (pages, headerPackets: 2, audioPages: 1));
		StringAssert.Contains (refused.Message, "page 1: its continued flag");
	}

	// RFC 7845 §3: the ID header "is placed alone (without any other packet data) on the first page", and "The comment
	// header packet MUST finish the page on which it completes." §4: "The granule position MUST be zero for the ID
	// header page and the page where the comment header completes." §5.2: the comment header is the magic signature
	// "OpusTags", then the vendor string and the user comments, lengths in 32 bits little-endian.
	[TestMethod]
	public void Opus_ASaveWritesTheCommentHeaderOfRfc7845AndKeepsTheAudioPages ()
	{
		// OpusHead (RFC 7845 §5.1): version 1, 2 channels, pre-skip 312, input rate 48000, gain 0, mapping family 0.
		var head = TestBuilders.Opus.CreateOpusHeadPacket (channels: 2, preSkip: 312);
		// Five packets of one 20 ms CELT frame (TOC 0xF8, RFC 6716 §3.1): 960 samples each, so the first audio page's
		// three packets end at granule 2880 and the second's two at 4800.
		byte[][] audio = [[0xF8, 1, 1], [0xF8, 2, 2, 2], [0xF8, 3], [0xF8, 4, 4, 4, 4], [0xF8, 5, 5]];
		byte[] original = [
			.. TestBuilders.Ogg.CreatePage (head, 0, OggPageFlags.BeginOfStream, Serial),
			.. TestBuilders.Ogg.CreatePage ([.. "OpusTags"u8, .. SourceComments ()], 1, OggPageFlags.None, Serial),
			.. TestBuilders.Ogg.CreatePageOfPackets (audio[..3], 2, OggPageFlags.None, Serial, 2880),
			.. TestBuilders.Ogg.CreatePageOfPackets (audio[3..], 3, OggPageFlags.EndOfStream, Serial, 4800)];
		var file = OggOpusFile.Read (original).File!;
		file.Title = "Dawn";
		file.Artist = "Ann";
		file.VorbisComment!.AddPicture (NewPicture ());

		var saved = file.Render (original).ToArray ();

		var packets = PacketsOfASave (original, saved, audioPages: 2, headerPackets: 2);
		Assert.HasCount (2 + audio.Length, packets);
		CollectionAssert.AreEqual (head, packets[0], "OpusHead");
		CollectionAssert.AreEqual ("OpusTags"u8.ToArray (), packets[1][..8], "the comment header's magic signature");
		var (vendor, comments, length) = XiphSpec.CommentHeader (packets[1].AsSpan (8));
		Assert.AreEqual (Vendor, vendor);
		Assert.AreEqual (
			Sorted ([.. EditedComments, "METADATA_BLOCK_PICTURE=" + Convert.ToBase64String (SpecPicture ())]),
			Sorted (comments));
		Assert.AreEqual (packets[1].Length, 8 + length, "nothing follows the last comment");
		for (var i = 0; i < audio.Length; i++)
			CollectionAssert.AreEqual (audio[i], packets[2 + i], $"audio packet {i}");

		var reread = OggOpusFile.Read (saved, validateCrc: true);
		Assert.IsTrue (reread.IsSuccess, reread.Error);
		Assert.AreEqual ("Dawn|Ann|Kept", $"{reread.File!.Title}|{reread.File.Artist}|{reread.File.Album}");
		Assert.HasCount (1, reread.File.VorbisComment!.Pictures);
		CollectionAssert.AreEqual (Png, reread.File.VorbisComment.Pictures[0].PictureData.ToArray ());
		// RFC 7845 §4.3: 'PCM sample position' = 'granule position' - 'pre-skip': (4800 - 312) / 48000 s = 93.5 ms.
		Assert.AreEqual (TimeSpan.FromTicks (935_000), reread.File.Properties.Duration);
	}

	// Vorbis I specification §4.2.1: a header packet starts with its type (3 for the comment header) and "vorbis";
	// §5.2.1: the comment header ends with "[framing_bit] = read a single bit as boolean" and "if ( [framing_bit]
	// unset or end-of-packet ) then ERROR". §A.2: the identification header is "placed alone in the first page of the
	// logical Ogg stream"; the comment and setup headers follow, and the setup header "finishes the page on which it
	// ends", so that the "next (first audio) packet must begin on a fresh page"; and "The granule position of these
	// first pages containing only headers is zero."
	[TestMethod]
	public void Vorbis_ASaveWritesTheCommentHeaderOfTheVorbisSpecificationAndKeepsTheAudioPages ()
	{
		var identification = TestBuilders.Ogg.CreateIdentificationPacket (44100, 2, 128000);
		var setup = TestBuilders.Ogg.CreateSetupPacket (20);
		// An audio packet's first bit is 0 (Vorbis I specification §4.3.1), so each first byte is even. The
		// identification header's block sizes are 256 and 2048 (the byte 0xB8, §4.2.2), and a packet returns a quarter
		// of the block before it and a quarter of its own, at most 1024 samples, the first returning none (§1.3.2):
		// 1024 after the first page's two packets, and 3000, which the last page may cut short (§A.2), after the other
		// two. The packets' other bytes are not decoded by any reader here.
		byte[][] audio = [[0x00, 1, 1], [0x02, 2, 2, 2], [0x04, 3], [0x06, 4, 4, 4, 4]];
		byte[] original = [
			.. TestBuilders.Ogg.CreatePage (identification, 0, OggPageFlags.BeginOfStream, Serial),
			.. TestBuilders.Ogg.CreatePageOfPackets ([[0x03, .. "vorbis"u8, .. SourceComments (), 0x01], setup], 1, OggPageFlags.None, Serial),
			.. TestBuilders.Ogg.CreatePageOfPackets (audio[..2], 2, OggPageFlags.None, Serial, 1024),
			.. TestBuilders.Ogg.CreatePageOfPackets (audio[2..], 3, OggPageFlags.EndOfStream, Serial, 3000)];
		var file = OggVorbisFile.Read (original).File!;
		file.Title = "Dawn";
		file.Artist = "Ann";
		file.VorbisComment!.AddPicture (NewPicture ());

		var saved = file.Render (original).ToArray ();

		var packets = PacketsOfASave (original, saved, audioPages: 2, headerPackets: 3);
		Assert.HasCount (3 + audio.Length, packets);
		CollectionAssert.AreEqual (identification, packets[0], "the identification header");
		Assert.AreEqual (58, XiphSpec.OggPages (saved)[0].Length, "the first page is \"exactly 58 bytes\" (Vorbis I specification §A.2)");
		CollectionAssert.AreEqual ((byte[])[0x03, .. "vorbis"u8], packets[1][..7], "the comment header's type and \"vorbis\"");
		var (vendor, comments, length) = XiphSpec.CommentHeader (packets[1].AsSpan (7));
		Assert.AreEqual (Vendor, vendor);
		Assert.AreEqual (
			Sorted ([.. EditedComments, "METADATA_BLOCK_PICTURE=" + Convert.ToBase64String (SpecPicture ())]),
			Sorted (comments));
		Assert.AreEqual ("01", Convert.ToHexString (packets[1].AsSpan (7 + length)), "the framing bit, set, in a byte of its own, ends the packet");
		CollectionAssert.AreEqual (setup, packets[2], "the setup header");
		for (var i = 0; i < audio.Length; i++)
			CollectionAssert.AreEqual (audio[i], packets[3 + i], $"audio packet {i}");

		var reread = OggVorbisFile.Read (saved, validateCrc: true);
		Assert.IsTrue (reread.IsSuccess, reread.Error);
		Assert.AreEqual ("Dawn|Ann|Kept", $"{reread.File!.Title}|{reread.File.Artist}|{reread.File.Album}");
		Assert.HasCount (1, reread.File.VorbisComment!.Pictures);
		CollectionAssert.AreEqual (Png, reread.File.VorbisComment.Pictures[0].PictureData.ToArray ());
		// The last page's granule position is the stream's length in samples (Vorbis I specification §A.2):
		// 3000 / 44100 s, to the 100 ns a TimeSpan holds; one sample is 22.7 µs.
		Assert.AreEqual (3000.0 / 44100, reread.File.Properties.Duration.TotalSeconds, 1e-7);
	}

	// The Ogg FLAC mapping (https://xiph.org/flac/ogg_mapping.html): the first packet is 0x7F, "FLAC", the mapping
	// version 1.0, the number of header packets that follow (16 bits big-endian), "fLaC" and the STREAMINFO block,
	// alone on a first page of 79 bytes; each header packet after it is one FLAC metadata block, the first of them the
	// VORBIS_COMMENT; the last ends its page; the pages that hold only headers have a granule position of 0. A block's
	// header is its last-block flag and type in one byte and its length in 24 bits big-endian (RFC 9639 §8.1), and a
	// VORBIS_COMMENT block is a comment header without the framing bit (§8.6).
	[TestMethod]
	public void OggFlac_ASaveWritesAHeaderPacketForEachBlockAndKeepsTheAudioPages ()
	{
		var streamInfo = TestBuilders.Flac.CreateMetadataBlock (0, TestBuilders.Flac.CreateStreamInfoBody (44100, 2, 16, 9000));
		byte[] first = [0x7F, .. "FLAC"u8, 0x01, 0x00, 0x00, 0x01, .. "fLaC"u8, .. streamInfo];
		var sourceComments = SourceComments ();
		// A FLAC frame starts with the sync code 0xFF 0xF8 (RFC 9639 §9.1); each packet is one frame. STREAMINFO's
		// block size is 4096, so the first page's two frames end at sample 8192 and the last frame at the total, 9000.
		// The frames' other bytes are not decoded by any reader here.
		byte[][] audio = [[0xFF, 0xF8, 1, 1], [0xFF, 0xF8, 2, 2, 2], [0xFF, 0xF8, 3]];
		byte[] original = [
			.. TestBuilders.Ogg.CreatePage (first, 0, OggPageFlags.BeginOfStream, Serial),
			.. TestBuilders.Ogg.CreatePage (TestBuilders.Flac.CreateMetadataBlock (4, sourceComments, last: true), 1, OggPageFlags.None, Serial),
			.. TestBuilders.Ogg.CreatePageOfPackets (audio[..2], 2, OggPageFlags.None, Serial, 8192),
			.. TestBuilders.Ogg.CreatePageOfPackets (audio[2..], 3, OggPageFlags.EndOfStream, Serial, 9000)];
		Assert.AreEqual (79, XiphSpec.OggPages (original)[0].Length, "the source's first page");
		var file = OggFlacFile.Read (original).File!;
		file.Tag!.Title = "Dawn";
		file.Tag.Artist = "Ann";
		file.Tag.Pictures = [NewPicture ()];

		var saved = file.Render (original);

		var packets = PacketsOfASave (original, saved, audioPages: 2, headerPackets: 3);
		Assert.HasCount (3 + audio.Length, packets);
		// The first packet as the source had it, but for its count of header packets: two now.
		byte[] expectedFirst = [0x7F, .. "FLAC"u8, 0x01, 0x00, 0x00, 0x02, .. "fLaC"u8, .. streamInfo];
		CollectionAssert.AreEqual (expectedFirst, packets[0], $"the first packet: {Convert.ToHexString (packets[0])}");
		Assert.AreEqual (79, XiphSpec.OggPages (saved)[0].Length, "the first page");

		Assert.AreEqual (0x04, packets[1][0], "the first header packet is a VORBIS_COMMENT block, not flagged last");
		var declared = (packets[1][1] << 16) | (packets[1][2] << 8) | packets[1][3];
		Assert.AreEqual (packets[1].Length - 4, declared, "the VORBIS_COMMENT block's length");
		var (vendor, comments, length) = XiphSpec.CommentHeader (packets[1].AsSpan (4));
		Assert.AreEqual (Vendor, vendor);
		Assert.AreEqual (Sorted (EditedComments), Sorted (comments));
		Assert.AreEqual (declared, length, "nothing follows the last comment: no framing bit");

		var picture = SpecPicture ();
		byte[] expectedPicture = [0x86, (byte)(picture.Length >> 16), (byte)(picture.Length >> 8), (byte)picture.Length, .. picture];
		CollectionAssert.AreEqual (expectedPicture, packets[2], $"the PICTURE block (type 6), flagged last: {Convert.ToHexString (packets[2])}");
		for (var i = 0; i < audio.Length; i++)
			CollectionAssert.AreEqual (audio[i], packets[3 + i], $"audio packet {i}");

		var reread = OggFlacFile.Read (saved);
		Assert.IsTrue (reread.IsSuccess, reread.Error);
		var tag = reread.File!.Tag!;
		Assert.AreEqual ("Dawn|Ann|Kept", $"{tag.Title}|{tag.Artist}|{tag.Album}");
		Assert.HasCount (1, tag.Pictures);
		CollectionAssert.AreEqual (Png, tag.Pictures[0].PictureData.ToArray ());
		// STREAMINFO's total of 9000 samples at 44100 Hz (RFC 9639 §8.2), to the 100 ns a TimeSpan holds; one sample
		// is 22.7 µs.
		Assert.AreEqual (9000.0 / 44100, reread.File.Properties!.Duration.TotalSeconds, 1e-7);
	}
}
