// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Musepack;
using TagLibSharp2.Tests.Asf;
using TagLibSharp2.Tests.Kit.Builders;
using TagLibSharp2.Tests.Mp4;

namespace TagLibSharp2.Tests;

/// <summary>The builders write a structure's fields as its specification lays them out.</summary>
[TestClass]
[TestCategory ("Kit")]
public sealed class BuilderTests
{
	// iTunes ilst item: each item wraps a single FullBox "data" atom (version 0, type indicator 1 for UTF-8, 4-byte locale, then payload).
	[TestMethod]
	public void Mp4TestBuilder_CreateIlstBox_WritesTheDataHeaderOnce ()
	{
		var box = Mp4TestBuilder.CreateIlstBox (("©nam", "Hi"));
		var data = box.AsSpan ().IndexOf ("data"u8);

		Assert.IsGreaterThanOrEqualTo (0, data);
		Assert.AreEqual ((byte)0, box[data + 4]);
		Assert.AreEqual ((byte)1, box[data + 7]);
		Assert.AreEqual ((byte)'H', box[data + 12]);
		Assert.AreEqual ((byte)'i', box[data + 13]);
	}

	// ISO/IEC 13818-3: the frame length uses the rate the header encodes. A rate the version does not define is index 0.
	[TestMethod]
	public void MpegAudioFrame_UsesTheRateTheHeaderEncodes ()
	{
		Assert.HasCount (417, TestBuilders.Mpeg.CreateAudioFrame (mpeg2: true));
		Assert.HasCount (417, TestBuilders.Mpeg.CreateAudioFrame (sampleRate: 22050));
		Assert.HasCount (4, TestBuilders.Mpeg.CreateAudioFrame (bitrateKbps: 0));
		// 100 * 72 * 64000 / 22050 and 100 * 144 * 128000 / 44100, cut to whole bytes.
		Assert.HasCount (20897, TestBuilders.Mpeg.CreateCbrFrames (100, mpeg2: true, bitrateKbps: 64));
		Assert.HasCount (41795, TestBuilders.Mpeg.CreateCbrFrames (100, sampleRate: 22050));
	}

	[TestMethod]
	public void MusepackCreateMinimal_IsOneSecondAtTheRateItNames ()
	{
		var read = MusepackFile.Read (TestBuilders.Musepack.CreateMinimal ());

		Assert.IsTrue (read.IsSuccess, read.Error);
		Assert.AreEqual (44100, read.File!.Properties.SampleRate);
		Assert.AreEqual (2, read.File.Properties.Channels);
		Assert.AreEqual (TimeSpan.FromSeconds (1), read.File.Properties.Duration);
	}

	// The first page of an Ogg Opus file ffmpeg 9.1 wrote (ffmpeg -f lavfi -i anullsrc=r=48000:cl=mono -t 0.1 -c:a
	// libopus -bitexact): 27 header bytes, one lacing value and the 19-byte OpusHead packet. Its checksum field, bytes
	// 22 to 25, holds E3 AF 38 00, so the checksum of the page with that field zeroed is 0x0038AFE3 (RFC 3533 §6).
	[TestMethod]
	public void PageCrc_IsTheChecksumFfmpegWroteOnARealPage ()
	{
		var page = Convert.FromHexString ("4F676753000200000000000000002E67901C00000000E3AF380001134F707573486561640101380180BB0000000000");
		page.AsSpan (22, 4).Clear ();

		Assert.AreEqual (0x0038AFE3u, TestBuilders.Ogg.PageCrc (page));
	}

	// RFC 3533 §4: each later page's granule position is greater than the page it follows. Opus already ends on an
	// audio page at granule 480000, so the page appended for a built fixture must not go back to 4096.
	[TestMethod]
	public void AppendAudioPage_KeepsTheGranuleMovingForward ()
	{
		var file = TestBuilders.Ogg.AppendAudioPage (TestBuilders.Opus.CreateMinimalFile (), [0, 1, 2, 3], 4096);
		ulong previous = 0;
		var pages = 0;
		for (var at = 0; at + 14 <= file.Length;) {
			var granule = BinaryPrimitives.ReadUInt64LittleEndian (file.AsSpan (at + 6));
			if (pages > 0 && granule != ulong.MaxValue && previous != ulong.MaxValue)
				Assert.IsTrue (granule >= previous, $"page at {at} has granule {granule} after {previous}");
			previous = granule;
			pages++;
			var next = file.AsSpan (at + 4).IndexOf ("OggS"u8);
			if (next < 0)
				break;
			at += 4 + next;
		}

		Assert.IsGreaterThanOrEqualTo (4, pages);
		Assert.IsTrue (previous > 480000, $"the appended page stayed at granule {previous}");
	}

	// RFC 3533 §6: a granule of all ones means no packet finishes on the page. The next page keeps the granule it was given.
	[TestMethod]
	public void AppendAudioPage_LeavesASentinelGranuleAlone ()
	{
		var page = TestBuilders.Ogg.CreatePage ([1, 2, 3], 0, TagLibSharp2.Ogg.OggPageFlags.None, granulePosition: ulong.MaxValue);
		var file = TestBuilders.Ogg.AppendAudioPage (page, [4, 5, 6], 100);
		var granule = BinaryPrimitives.ReadUInt64LittleEndian (file.AsSpan (file.AsSpan (4).IndexOf ("OggS"u8) + 4 + 6));

		Assert.AreEqual (100UL, granule);
	}

	// A 256-byte packet laces as 255 then 1. Both pages of that stream take the new serial.
	[TestMethod]
	public void WithSerial_RenamesAPageAfterATwoSegmentPacket ()
	{
		var first = TestBuilders.Ogg.CreatePage (new byte[256], 0, TagLibSharp2.Ogg.OggPageFlags.BeginOfStream, serialNumber: 1);
		var second = TestBuilders.Ogg.CreatePage (new byte[4], 1, TagLibSharp2.Ogg.OggPageFlags.EndOfStream, serialNumber: 1);
		var file = TestBuilders.Ogg.WithSerial ([.. first, .. second], 0x5EC0);

		Assert.AreEqual (0x5EC0u, BinaryPrimitives.ReadUInt32LittleEndian (file.AsSpan (14)));
		Assert.AreEqual (0x5EC0u, BinaryPrimitives.ReadUInt32LittleEndian (file.AsSpan (first.Length + 14)));
	}

	// RFC 3533 §6, a page header: "OggS", version 0, the flags (0x02 first page of the stream, 0x04 last), the granule
	// position (8 bytes), the serial number, the page sequence number and the checksum (4 bytes each), all least
	// significant byte first, then the count of lacing values and the lacing values: a packet of n bytes under 255 is
	// the one value n. The first header packet has the first page to itself and the other two share the second, laced
	// 01 02. Each audio page has the granule position it was given. The checksums are §6's CRC (generator 0x04C11DB7,
	// initial value 0, no reflection) of each page as written here with its checksum field zero, worked out apart
	// from the builder and the library.
	[TestMethod]
	public void OggCreateLink_WritesTheHeaderPagesThenEachAudioPage_AsRfc3533LaysAPageOut ()
	{
		var link = TestBuilders.Ogg.CreateLink (
			0x0A0B0C0D,
			[[0x01, 0x02], [0x03], [0x04, 0x05]],
			[([[0x10, 0x11, 0x12]], 0x0102030405060708), ([[0x20], [0x21, 0x22]], 0x1112131415161718)]);

		Assert.AreEqual (
			"4F676753" + "00" + "02" + "0000000000000000" + "0D0C0B0A" + "00000000" + "3896D0F4" + "01" + "02" + "0102"
			+ "4F676753" + "00" + "00" + "0000000000000000" + "0D0C0B0A" + "01000000" + "1193BC1B" + "02" + "0102" + "030405"
			+ "4F676753" + "00" + "00" + "0807060504030201" + "0D0C0B0A" + "02000000" + "3159A898" + "01" + "03" + "101112"
			+ "4F676753" + "00" + "04" + "1817161514131211" + "0D0C0B0A" + "03000000" + "8852E6F2" + "02" + "0102" + "202122",
			Convert.ToHexString (link));
	}

	// A link with no audio page ends on its second header page: flags 0x04, or 0x00 when the link is not to end.
	// Serial number 1, the packets AA and BB; the bytes and checksums as in the test above.
	[TestMethod]
	[DataRow (true, "04", "61D2D492")]
	[DataRow (false, "00", "1EB9ABCC")]
	public void OggCreateLink_WithNoAudioPage_EndsTheStreamOnTheSecondHeaderPageOnlyWhenAsked (bool endOfStream, string flags, string checksum)
	{
		var link = TestBuilders.Ogg.CreateLink (1, [[0xAA], [0xBB]], [], endOfStream);

		Assert.AreEqual (
			"4F676753" + "00" + "02" + "0000000000000000" + "01000000" + "00000000" + "53C388D0" + "01" + "01" + "AA"
			+ "4F676753" + "00" + flags + "0000000000000000" + "01000000" + "01000000" + checksum + "01" + "01" + "BB",
			Convert.ToHexString (link));
	}

	// RFC 3533 §6: the count of lacing values is one byte, so a page holds 255 of them. A packet of 254 * 255 + 254
	// bytes laces as 254 values of 255 and one of 254, which fits; one of 255 * 255 bytes needs 255 values of 255 and
	// a closing 0, which does not, on the second header page or on an audio page. A link also needs two header
	// packets, and a page needs a packet.
	[TestMethod]
	public void OggCreateLink_ThrowsForAPageItCannotWrite ()
	{
		byte[][] headers = [[0xAA], [0xBB]];
		var fits = new byte[(254 * 255) + 254];
		var tooLong = new byte[255 * 255];

		var link = TestBuilders.Ogg.CreateLink (1, headers, [([fits], 0)]);
		var audio = link.AsSpan (29 + 29);
		Assert.AreEqual (27 + 255 + fits.Length, audio.Length);
		Assert.AreEqual ((byte)255, audio[26], "the count of lacing values");
		Assert.AreEqual ((byte)255, audio[27 + 253]);
		Assert.AreEqual ((byte)254, audio[27 + 254]);

		Assert.ThrowsExactly<ArgumentException> (() => TestBuilders.Ogg.CreateLink (1, headers, [([tooLong], 0)]));
		Assert.ThrowsExactly<ArgumentException> (() => TestBuilders.Ogg.CreateLink (1, [[0xAA], tooLong], []));
		Assert.ThrowsExactly<ArgumentException> (() => TestBuilders.Ogg.CreateLink (1, [[0xAA], new byte[127 * 255], new byte[128 * 255]], []));
		Assert.ThrowsExactly<ArgumentException> (() => TestBuilders.Ogg.CreateLink (1, [[0xAA]], [([[0x10]], 0)]));
		Assert.ThrowsExactly<ArgumentException> (() => TestBuilders.Ogg.CreateLink (1, [], [([[0x10]], 0)]));
		Assert.ThrowsExactly<ArgumentException> (() => TestBuilders.Ogg.CreateLink (1, headers, [([], 0)]));
	}

	// RFC 3533 §6: page_segments, the number of lacing values, is one byte. A packet of 255 * 255 - 1 bytes laces as
	// 254 values of 255 and a last of 254, which is 255 values; one byte more laces as 255 values of 255 and a last
	// of 0, which a page cannot count. An Opus link's audio page has one lacing value for each three-byte packet.
	[TestMethod]
	public void OggCreatePage_RefusesMoreLacingValuesThanAPageCounts ()
	{
		Assert.AreEqual (255, TestBuilders.Ogg.CreatePage (new byte[255 * 255 - 1], 0, TagLibSharp2.Ogg.OggPageFlags.None)[26]);
		// The exception names the data when the table was made from it, and the table when one was given.
		Assert.AreEqual ("data", Assert.ThrowsExactly<ArgumentException> (() => TestBuilders.Ogg.CreatePage (new byte[255 * 255], 0, TagLibSharp2.Ogg.OggPageFlags.None)).ParamName);
		Assert.AreEqual ("segmentTable", Assert.ThrowsExactly<ArgumentException> (() => TestBuilders.Ogg.CreatePage ([], 0, TagLibSharp2.Ogg.OggPageFlags.None, segmentTable: new byte[256])).ParamName);
		Assert.ThrowsExactly<ArgumentException> (() => TestBuilders.Opus.TwoLinkChain (0, 256, 245_760, 1, 960));
	}

	// RFC 7845 §3: an Ogg packet of an Opus stream of N streams is N Opus packets, the first N - 1 in the
	// self-delimiting framing of RFC 6716 Appendix B and the last in the regular framing. A code 0 packet (§3.2.2) is
	// its TOC byte and one frame; self-delimited, the frame's length follows the TOC byte, in one byte when it is under
	// 252 (§3.2.1). TOC 0xF8 is configuration 31, mono, code 0. The frame's bytes count up by 31: 1F 3E 5D.
	[TestMethod]
	[DataRow (1, 3, "F81F3E5D")]
	[DataRow (2, 3, "F8031F3E5D" + "F81F3E5D")]
	[DataRow (4, 1, "F8011F" + "F8011F" + "F8011F" + "F81F")]
	[DataRow (4, 2, "F8021F3E" + "F8021F3E" + "F8021F3E" + "F81F3E")]
	public void OpusMultistreamPacket_SelfDelimitsEveryStreamButTheLast (int streams, int frameBytes, string expected) =>
		Assert.AreEqual (expected, Convert.ToHexString (TestBuilders.Opus.MultistreamPacket (streams, frameBytes)));

	// The longest frame whose length takes one byte is 251 bytes (RFC 6716 §3.2.1), and 255 streams are the most the
	// identification header's one byte counts (RFC 7845 §5.1.1): 254 packets of 1 + 1 + 251 bytes and one of 1 + 251.
	[TestMethod]
	public void OpusMultistreamPacket_AtItsLimits_WritesOneLengthByteAStream ()
	{
		var packet = TestBuilders.Opus.MultistreamPacket (255, 251);

		Assert.HasCount ((254 * 253) + 252, packet);
		Assert.AreEqual ("F8FB1F", Convert.ToHexString (packet.AsSpan (0, 3)), "the first stream: TOC, the length 251, the frame");
		Assert.AreEqual ("F8FB1F", Convert.ToHexString (packet.AsSpan (253 * 253, 3)), "the 254th stream, the last self-delimited one");
		Assert.AreEqual ("F81F3E", Convert.ToHexString (packet.AsSpan (254 * 253, 3)), "the last stream: TOC, then the frame with no length");
	}

	// A stream count is one byte and not 0 (RFC 7845 §5.1.1). A frame of 252 bytes or more takes a two-byte length
	// (RFC 6716 §3.2.1), which the builder does not write, and a code 0 packet with no frame is not what it builds:
	// it throws for each and writes nothing else in their place.
	[TestMethod]
	[DataRow (0, 1, "streams")]
	[DataRow (-1, 1, "streams")]
	[DataRow (256, 1, "streams")]
	[DataRow (4, 0, "frameBytes")]
	[DataRow (4, 252, "frameBytes")]
	public void OpusMultistreamPacket_RefusesWhatItCannotWrite (int streams, int frameBytes, string parameter)
	{
		var thrown = Assert.ThrowsExactly<ArgumentOutOfRangeException> (() => TestBuilders.Opus.MultistreamPacket (streams, frameBytes));

		Assert.AreEqual (parameter, thrown.ParamName);
	}

	[TestMethod]
	public void MusepackSv8Packet_DeclaresItsOwnLength ()
	{
		var packet = TestBuilders.Musepack.CreateSv8Packet ("SH", new byte[125]);

		Assert.HasCount (129, packet);
		Assert.AreEqual (0x81, packet[2]);
		Assert.AreEqual (0x01, packet[3]);
	}

	[TestMethod]
	public void MatroskaVoidWithFourOctetSize_KeepsTheHighSizeBits ()
	{
		const int total = 0x100_0005;
		var element = TestBuilders.Matroska.VoidWithFourOctetSize (total);

		Assert.HasCount (total, element);
		Assert.AreEqual (0xEC, element[0]);
		Assert.AreEqual (0x11, element[1]);
	}

	[TestMethod]
	public void MatroskaVoid_IsExactlyTheRequestedLength ()
	{
		Assert.HasCount (2, TestBuilders.Matroska.Void (2));
		Assert.HasCount (128, TestBuilders.Matroska.Void (128));
		Assert.HasCount (129, TestBuilders.Matroska.Void (129));
		Assert.HasCount (200, TestBuilders.Matroska.Void (200));
	}

	// ISO/IEC 14496-12 §4.2: the type is four bytes; the copyright sign of an iTunes "©nam" atom is the byte 0xA9.
	[TestMethod]
	public void Mp4TestBuilder_CreateBox_WritesTheTypeAsItsFourBytes ()
	{
		var box = Mp4TestBuilder.CreateBox ("©nam", []);

		CollectionAssert.AreEqual (new byte[] { 0xA9, (byte)'n', (byte)'a', (byte)'m' }, box[4..8]);
	}

	// The ALAC magic cookie in an 'alac' box: version and flags, then frameLength (4), compatibleVersion (1),
	// bitDepth (1), pb, mb, kb (1 each), numChannels (1), maxRun (2), maxFrameBytes (4), avgBitRate (4) and
	// sampleRate (4), all big-endian.
	[TestMethod]
	public void AlacCookieBox_PutsEachFieldWhereTheMagicCookieHasIt ()
	{
		var box = TestBuilders.Mp4.CreateAlacCookieBox (48000, 6, 24);

		Assert.HasCount (36, box);
		Assert.AreEqual (4096u, BinaryPrimitives.ReadUInt32BigEndian (box.AsSpan (12)));
		Assert.AreEqual (24, box[17]);
		Assert.AreEqual (6, box[21]);
		Assert.AreEqual (48000u, BinaryPrimitives.ReadUInt32BigEndian (box.AsSpan (32)));
	}

	// WavPack block format, metadata sub-blocks: the ID byte, the size in 16-bit words, the data. An odd number of data
	// bytes sets ID_ODD_SIZE (0x40) and takes one padding byte. One size byte counts 255 words, 510 bytes.
	[TestMethod]
	public void WavPackSubBlock_IsTheIdTheWordCountAndTheData ()
	{
		CollectionAssert.AreEqual (new byte[] { 0x27, 0x02, 1, 2, 3, 4 }, TestBuilders.WavPack.CreateSubBlock (0x27, [1, 2, 3, 4]));
		CollectionAssert.AreEqual (new byte[] { 0x67, 0x02, 1, 2, 3, 0 }, TestBuilders.WavPack.CreateSubBlock (0x27, [1, 2, 3]));
		CollectionAssert.AreEqual (new byte[] { 0x21, 0x00 }, TestBuilders.WavPack.CreateSubBlock (0x21, []));

		var most = TestBuilders.WavPack.CreateSubBlock (0, new byte[510]);
		Assert.AreEqual (255, most[1]);
		Assert.HasCount (512, most);
		var odd = TestBuilders.WavPack.CreateSubBlock (0, new byte[509]);
		Assert.AreEqual (0x40, odd[0]);
		Assert.AreEqual (255, odd[1]);
		Assert.HasCount (512, odd);
		Assert.ThrowsExactly<ArgumentOutOfRangeException> (() => TestBuilders.WavPack.CreateSubBlock (0, new byte[511]));
		Assert.ThrowsExactly<ArgumentOutOfRangeException> (() => TestBuilders.WavPack.CreateSubBlock (0, new byte[512]));
		// The size flags are the builder's to set: ID_LARGE (0x80) would make the two bytes after the size part of it.
		Assert.ThrowsExactly<ArgumentOutOfRangeException> (() => TestBuilders.WavPack.CreateSubBlock (0xA7, [1, 2, 3]));
		Assert.ThrowsExactly<ArgumentOutOfRangeException> (() => TestBuilders.WavPack.CreateSubBlock (0x67, [1, 2]));
	}

	// ID_SAMPLE_RATE holds the rate little-endian in 3 bytes, with the odd-size flag and a padding byte, or with a zero
	// byte counted as data; a rate 3 bytes cannot hold is refused, so no fixture holds another rate than the one named.
	// The block is the 32-byte header, whose size field counts the 24 bytes after it and the sub-block, then the
	// sub-block.
	[TestMethod]
	public void WavPackCustomRate_HoldsTheRateNamed ()
	{
		var odd = TestBuilders.WavPack.CreateWithCustomSampleRate (100000, oddSize: true);
		CollectionAssert.AreEqual (new byte[] { 0x67, 0x02, 0xA0, 0x86, 0x01, 0x00 }, odd[32..]);
		Assert.AreEqual (30u, BinaryPrimitives.ReadUInt32LittleEndian (odd.AsSpan (4)));
		CollectionAssert.AreEqual (new byte[] { 0x27, 0x02, 0xA0, 0x86, 0x01, 0x00 }, TestBuilders.WavPack.CreateWithCustomSampleRate (100000)[32..]);
		CollectionAssert.AreEqual (new byte[] { 0x67, 0x02, 0xFF, 0xFF, 0xFF, 0x00 }, TestBuilders.WavPack.CreateWithCustomSampleRate (0xFFFFFF, oddSize: true)[32..]);
		CollectionAssert.AreEqual (new byte[] { 0x27, 0x02, 0xFF, 0xFF, 0xFF, 0x00 }, TestBuilders.WavPack.CreateWithCustomSampleRate (0xFFFFFF)[32..]);
		CollectionAssert.AreEqual (new byte[] { 0x67, 0x02, 0x00, 0x00, 0x00, 0x00 }, TestBuilders.WavPack.CreateWithCustomSampleRate (0, oddSize: true)[32..]);
		Assert.ThrowsExactly<ArgumentOutOfRangeException> (() => TestBuilders.WavPack.CreateWithCustomSampleRate (0x1000000));
		Assert.ThrowsExactly<ArgumentOutOfRangeException> (() => TestBuilders.WavPack.CreateWithCustomSampleRate (0x1000000, oddSize: true));
		Assert.ThrowsExactly<ArgumentOutOfRangeException> (() => TestBuilders.WavPack.CreateWithCustomSampleRate (-1));
		Assert.ThrowsExactly<ArgumentOutOfRangeException> (() => TestBuilders.WavPack.CreateWithCustomSampleRate (int.MinValue, oddSize: true));
	}

	// ID_CHANNEL_INFO holds the channel count in one byte and then the speaker mask. A count one byte cannot hold is
	// refused, and so is a mask that names more speakers than the count has channels.
	[TestMethod]
	public void WavPackChannelInfo_HoldsTheCountAndTheMaskNamed ()
	{
		var six = TestBuilders.WavPack.CreateWithChannelInfo (6, 0x3F);
		CollectionAssert.AreEqual (new byte[] { 0x0D, 0x01, 6, 0x3F }, six[32..]);
		Assert.AreEqual (28u, BinaryPrimitives.ReadUInt32LittleEndian (six.AsSpan (4)));
		CollectionAssert.AreEqual (new byte[] { 0x0D, 0x01, 6, 0x00 }, TestBuilders.WavPack.CreateWithChannelInfo (6)[32..]);
		CollectionAssert.AreEqual (new byte[] { 0x0D, 0x01, 255, 0xFF }, TestBuilders.WavPack.CreateWithChannelInfo (255, 0xFF)[32..]);
		CollectionAssert.AreEqual (new byte[] { 0x0D, 0x01, 0, 0x00 }, TestBuilders.WavPack.CreateWithChannelInfo (0)[32..]);
		Assert.ThrowsExactly<ArgumentOutOfRangeException> (() => TestBuilders.WavPack.CreateWithChannelInfo (256));
		Assert.ThrowsExactly<ArgumentOutOfRangeException> (() => TestBuilders.WavPack.CreateWithChannelInfo (-1));
		Assert.ThrowsExactly<ArgumentOutOfRangeException> (() => TestBuilders.WavPack.CreateWithChannelInfo (262, 0x3F));
		Assert.ThrowsExactly<ArgumentOutOfRangeException> (() => TestBuilders.WavPack.CreateWithChannelInfo (2, 0x07));
		Assert.ThrowsExactly<ArgumentOutOfRangeException> (() => TestBuilders.WavPack.CreateWithChannelInfo (0, 0x01));
	}

	// AIFF 1.3, the Common chunk: numChannels (2 bytes), numSampleFrames (4), sampleSize (2) and sampleRate, an 80-bit
	// extended number (a sign bit and a 15-bit exponent, then a 64-bit mantissa with an explicit integer bit), all
	// big-endian. The overload that takes the extended number writes it as given and refuses what is not a positive,
	// finite, normal number, and a channel count or sample size the signed 16 bits cannot hold.
	[TestMethod]
	public void AiffCommPayload_WithTheRateAsAnExtendedNumber_WritesEachFieldAsGiven ()
	{
		CollectionAssert.AreEqual (
			new byte[] { 0x00, 0x01, 0x00, 0x00, 0x03, 0xE8, 0x00, 0x08, 0x40, 0x0D, 0xAD, 0xDD, 0x17, 0x45, 0xD1, 0x74, 0x5D, 0x17 },
			TestBuilders.Aiff.CommPayload (channels: 1, sampleFrames: 1000, bitsPerSample: 8, 0x400D, 0xADDD1745D1745D17));
		CollectionAssert.AreEqual (
			new byte[] { 0x7F, 0xFF, 0xFF, 0xFF, 0xFF, 0xFE, 0x7F, 0xFF, 0x7F, 0xFE, 0x80, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01 },
			TestBuilders.Aiff.CommPayload (channels: 32767, sampleFrames: 0xFFFFFFFE, bitsPerSample: 32767, 0x7FFE, 0x8000000000000001));
		// The same bytes as the overload that takes a double, for a rate a double holds: 44100 is 1.0101100010001 (binary)
		// times 2^15, exponent 0x400E and mantissa 0xAC44000000000000.
		CollectionAssert.AreEqual (
			TestBuilders.Aiff.CommPayload (2, 44100, 16, 44100.0),
			TestBuilders.Aiff.CommPayload (2, 44100, 16, 0x400E, 0xAC44000000000000));

		Assert.ThrowsExactly<ArgumentOutOfRangeException> (() => TestBuilders.Aiff.CommPayload (-1, 1000, 8, 0x400D, 0xADDD1745D1745D17));
		Assert.ThrowsExactly<ArgumentOutOfRangeException> (() => TestBuilders.Aiff.CommPayload (32768, 1000, 8, 0x400D, 0xADDD1745D1745D17));
		Assert.ThrowsExactly<ArgumentOutOfRangeException> (() => TestBuilders.Aiff.CommPayload (65537, 1000, 8, 0x400D, 0xADDD1745D1745D17));
		Assert.ThrowsExactly<ArgumentOutOfRangeException> (() => TestBuilders.Aiff.CommPayload (1, 1000, -1, 0x400D, 0xADDD1745D1745D17));
		Assert.ThrowsExactly<ArgumentOutOfRangeException> (() => TestBuilders.Aiff.CommPayload (1, 1000, 32768, 0x400D, 0xADDD1745D1745D17));
		Assert.ThrowsExactly<ArgumentOutOfRangeException> (() => TestBuilders.Aiff.CommPayload (1, 1000, 65544, 0x400D, 0xADDD1745D1745D17));
		// A zero exponent (zero or a denormal), 0x7FFF (infinity or not a number), a sign bit, and a mantissa with no
		// integer bit.
		Assert.ThrowsExactly<ArgumentOutOfRangeException> (() => TestBuilders.Aiff.CommPayload (1, 1000, 8, 0x0000, 0xADDD1745D1745D17));
		Assert.ThrowsExactly<ArgumentOutOfRangeException> (() => TestBuilders.Aiff.CommPayload (1, 1000, 8, 0x7FFF, 0x8000000000000000));
		Assert.ThrowsExactly<ArgumentOutOfRangeException> (() => TestBuilders.Aiff.CommPayload (1, 1000, 8, 0xC00D, 0xADDD1745D1745D17));
		Assert.ThrowsExactly<ArgumentOutOfRangeException> (() => TestBuilders.Aiff.CommPayload (1, 1000, 8, 0x400D, 0x2DDD1745D1745D17));
	}

	// The APE_DESCRIPTOR of a new-format Monkey's Audio file: after "MAC ", the version and two bytes of padding come
	// the descriptor bytes (offset 8), header bytes (12), seek table bytes (16), WAV header bytes (20), frame data bytes
	// low and high (24, 28) and terminating data bytes (32). Each section size given is that field and that many bytes
	// of the file, after the 52-byte descriptor and the 24-byte header.
	[TestMethod]
	public void MonkeysAudioCreateNewFormat_DeclaresAndWritesEachSectionSize ()
	{
		var file = TestBuilders.MonkeysAudio.CreateNewFormat (seekTableBytes: 400, waveHeaderBytes: 44, frameDataBytes: 16124, terminatingBytes: 2000);

		Assert.AreEqual (400u, BinaryPrimitives.ReadUInt32LittleEndian (file.AsSpan (16)));
		Assert.AreEqual (44u, BinaryPrimitives.ReadUInt32LittleEndian (file.AsSpan (20)));
		Assert.AreEqual (16124u, BinaryPrimitives.ReadUInt32LittleEndian (file.AsSpan (24)));
		Assert.AreEqual (0u, BinaryPrimitives.ReadUInt32LittleEndian (file.AsSpan (28)));
		Assert.AreEqual (2000u, BinaryPrimitives.ReadUInt32LittleEndian (file.AsSpan (32)));
		Assert.HasCount (52 + 24 + 400 + 44 + 16124 + 2000, file);
		Assert.HasCount (52 + 24 + 400, TestBuilders.MonkeysAudio.CreateNewFormat (seekTableBytes: 400, frameDataBytes: 0));
		Assert.HasCount (52 + 24 + 44, TestBuilders.MonkeysAudio.CreateNewFormat (waveHeaderBytes: 44, frameDataBytes: 0));
		Assert.HasCount (52 + 24 + 2000, TestBuilders.MonkeysAudio.CreateNewFormat (terminatingBytes: 2000, frameDataBytes: 0));

		// With no frame data size given, the field is 1000 and the audio is trailingBytes long, 100 unless given.
		var legacy = TestBuilders.MonkeysAudio.CreateNewFormat (trailingBytes: 104);
		Assert.AreEqual (1000u, BinaryPrimitives.ReadUInt32LittleEndian (legacy.AsSpan (24)));
		Assert.HasCount (52 + 24 + 104, legacy);
		Assert.HasCount (52 + 24 + 100, TestBuilders.MonkeysAudio.CreateNewFormat ());
		Assert.HasCount (52 + 24, TestBuilders.MonkeysAudio.CreateNewFormat (trailingBytes: 0));
	}

	// A section size is 32 bits unsigned and the builder writes that many bytes, so a size it cannot write is refused
	// rather than declared over a shorter file: one size alone, the sizes together, and a descriptor that long.
	[TestMethod]
	public void MonkeysAudioCreateNewFormat_RefusesSizesItCannotWrite ()
	{
		const uint Half = TestBuilders.MonkeysAudio.MaxFileBytes / 2;

		Assert.ThrowsExactly<ArgumentOutOfRangeException> (() => TestBuilders.MonkeysAudio.CreateNewFormat (frameDataBytes: uint.MaxValue));
		Assert.ThrowsExactly<ArgumentOutOfRangeException> (() => TestBuilders.MonkeysAudio.CreateNewFormat (frameDataBytes: 0x80000000));
		Assert.ThrowsExactly<ArgumentOutOfRangeException> (() => TestBuilders.MonkeysAudio.CreateNewFormat (seekTableBytes: uint.MaxValue));
		Assert.ThrowsExactly<ArgumentOutOfRangeException> (() => TestBuilders.MonkeysAudio.CreateNewFormat (waveHeaderBytes: uint.MaxValue));
		Assert.ThrowsExactly<ArgumentOutOfRangeException> (() => TestBuilders.MonkeysAudio.CreateNewFormat (terminatingBytes: uint.MaxValue));
		Assert.ThrowsExactly<ArgumentOutOfRangeException> (() => TestBuilders.MonkeysAudio.CreateNewFormat (descriptorBytes: uint.MaxValue));
		Assert.ThrowsExactly<ArgumentOutOfRangeException> (() => TestBuilders.MonkeysAudio.CreateNewFormat (trailingBytes: int.MaxValue));
		Assert.ThrowsExactly<ArgumentOutOfRangeException> (() => TestBuilders.MonkeysAudio.CreateNewFormat (trailingBytes: -1));

		// Sizes that each fit and together do not, and four of 4 GiB less one byte, whose sum does not fit 32 bits.
		Assert.ThrowsExactly<ArgumentOutOfRangeException> (() => TestBuilders.MonkeysAudio.CreateNewFormat (seekTableBytes: Half, frameDataBytes: Half));
		Assert.ThrowsExactly<ArgumentOutOfRangeException> (() => TestBuilders.MonkeysAudio.CreateNewFormat (waveHeaderBytes: Half, terminatingBytes: Half));
		Assert.ThrowsExactly<ArgumentOutOfRangeException> (() => TestBuilders.MonkeysAudio.CreateNewFormat (
			seekTableBytes: uint.MaxValue, waveHeaderBytes: uint.MaxValue, frameDataBytes: uint.MaxValue, terminatingBytes: uint.MaxValue));

		// The longest file is written whole, and one byte more is refused.
		Assert.HasCount (TestBuilders.MonkeysAudio.MaxFileBytes, TestBuilders.MonkeysAudio.CreateNewFormat (frameDataBytes: TestBuilders.MonkeysAudio.MaxFileBytes - 76));
		Assert.ThrowsExactly<ArgumentOutOfRangeException> (() => TestBuilders.MonkeysAudio.CreateNewFormat (frameDataBytes: TestBuilders.MonkeysAudio.MaxFileBytes - 75));

		// The audio is given one way or the other.
		Assert.ThrowsExactly<ArgumentException> (() => TestBuilders.MonkeysAudio.CreateNewFormat (trailingBytes: 100, frameDataBytes: 100));

		// The refusal names the largest section and its own size, not another parameter or the sum.
		foreach (var (name, build) in new (string, Action)[] {
			("frameDataBytes", () => TestBuilders.MonkeysAudio.CreateNewFormat (frameDataBytes: uint.MaxValue)),
			("seekTableBytes", () => TestBuilders.MonkeysAudio.CreateNewFormat (seekTableBytes: uint.MaxValue)),
			("waveHeaderBytes", () => TestBuilders.MonkeysAudio.CreateNewFormat (waveHeaderBytes: uint.MaxValue)),
			("terminatingBytes", () => TestBuilders.MonkeysAudio.CreateNewFormat (terminatingBytes: uint.MaxValue)),
			("descriptorBytes", () => TestBuilders.MonkeysAudio.CreateNewFormat (descriptorBytes: uint.MaxValue)),
		}) {
			var refused = Assert.ThrowsExactly<ArgumentOutOfRangeException> (build);
			Assert.AreEqual (name, refused.ParamName);
			Assert.AreEqual ((long)uint.MaxValue, refused.ActualValue, name);
		}

		var audio = Assert.ThrowsExactly<ArgumentOutOfRangeException> (() => TestBuilders.MonkeysAudio.CreateNewFormat (trailingBytes: int.MaxValue));
		Assert.AreEqual ("trailingBytes", audio.ParamName);
		Assert.AreEqual ((long)int.MaxValue, audio.ActualValue);
		var both = Assert.ThrowsExactly<ArgumentOutOfRangeException> (() => TestBuilders.MonkeysAudio.CreateNewFormat (waveHeaderBytes: Half, terminatingBytes: Half + 1));
		Assert.AreEqual ("terminatingBytes", both.ParamName);
		Assert.AreEqual ((long)Half + 1, both.ActualValue);
	}

	// A version 1 edit list (ISO/IEC 14496-12 section 8.6.6): version 1 and no flags, the entry count, then per entry a
	// 64-bit segment duration, a 64-bit media time (-1, all ones, for an empty edit) and the rate 1.0 as 00 01 00 00.
	[TestMethod]
	public void Mp4EditListBox64_WritesSixtyFourBitDurationsAndTimes ()
	{
		var box = TestBuilders.Mp4.CreateEditListBox64 ((5_000_000_000, 1024), (7, -1));

		CollectionAssert.AreEqual (new byte[] {
			0, 0, 0, 56, (byte)'e', (byte)'l', (byte)'s', (byte)'t', 1, 0, 0, 0, 0, 0, 0, 2,
			0, 0, 0, 1, 0x2A, 0x05, 0xF2, 0x00, 0, 0, 0, 0, 0, 0, 0x04, 0x00, 0, 1, 0, 0,
			0, 0, 0, 0, 0, 0, 0, 7, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0, 1, 0, 0,
		}, box);
	}

	// An iTunes freeform item: a "----" box holding a "mean" and a "name" box, each version and flags then the text, and
	// a "data" box: one zero byte, the three-byte type (21 here, a signed integer in Apple's QuickTime File Format
	// "Well-known types"), the four-byte locale, then the value. A type past three bytes cannot be written.
	[TestMethod]
	public void Mp4FreeformAtom_WritesTheMeanTheNameAndTheTypedData ()
	{
		var box = TestBuilders.Mp4.CreateFreeformAtom ("m.n", "K", 21, [0x06], locale: 0x01020304);

		CollectionAssert.AreEqual (new byte[] {
			0, 0, 0, 53, (byte)'-', (byte)'-', (byte)'-', (byte)'-',
			0, 0, 0, 15, (byte)'m', (byte)'e', (byte)'a', (byte)'n', 0, 0, 0, 0, (byte)'m', (byte)'.', (byte)'n',
			0, 0, 0, 13, (byte)'n', (byte)'a', (byte)'m', (byte)'e', 0, 0, 0, 0, (byte)'K',
			0, 0, 0, 17, (byte)'d', (byte)'a', (byte)'t', (byte)'a', 0, 0, 0, 21, 1, 2, 3, 4, 0x06,
		}, box);
		CollectionAssert.AreEqual (
			TestBuilders.Mp4.CreateFreeformAtom ("m.n", "K", 1, [(byte)'v']), TestBuilders.Mp4.CreateFreeformAtom ("m.n", "K", "v"));
		var tooWide = Assert.ThrowsExactly<ArgumentOutOfRangeException> (() => TestBuilders.Mp4.CreateFreeformAtom ("m.n", "K", 0x1000000, []));
		Assert.AreEqual ("typeIndicator", tooWide.ParamName);
		Assert.ThrowsExactly<ArgumentOutOfRangeException> (() => TestBuilders.Mp4.CreateFreeformAtom ("m.n", "K", -1, []));
	}

	// ASF specification rev. 01.20.03 section 3.11, the Extended Content Description Object: a Content Descriptors Count
	// WORD, then per descriptor a Descriptor Name Length WORD, the name in UTF-16LE with its terminator, a Descriptor
	// Value Data Type WORD, a Descriptor Value Length WORD and the value. Every WORD is little-endian.
	[TestMethod]
	public void AsfRawDescriptor_WritesEachFieldAsGiven_ForEveryValueType ()
	{
		// One descriptor of each value type: 0 Unicode string, 1 BYTE array, 2 BOOL, 3 DWORD, 4 QWORD, 5 WORD.
		CollectionAssert.AreEqual (
			new byte[] {
				0x06, 0x00,                                     // Content Descriptors Count
				0x04, 0x00, 0x53, 0x00, 0x00, 0x00,             // name length 4, "S"
				0x00, 0x00, 0x04, 0x00, 0x61, 0x00, 0x00, 0x00, // type 0, value length 4, "a" and its terminator
				0x04, 0x00, 0x42, 0x00, 0x00, 0x00,             // "B"
				0x01, 0x00, 0x02, 0x00, 0xDE, 0xAD,             // type 1, value length 2
				0x04, 0x00, 0x46, 0x00, 0x00, 0x00,             // "F"
				0x02, 0x00, 0x04, 0x00, 0x01, 0x00, 0x00, 0x00, // type 2, value length 4
				0x04, 0x00, 0x44, 0x00, 0x00, 0x00,             // "D"
				0x03, 0x00, 0x04, 0x00, 0x2C, 0x01, 0x00, 0x00, // type 3, value length 4
				0x04, 0x00, 0x51, 0x00, 0x00, 0x00,             // "Q"
				0x04, 0x00, 0x08, 0x00, 0x08, 0x07, 0x06, 0x05, 0x04, 0x03, 0x02, 0x01, // type 4, value length 8
				0x04, 0x00, 0x57, 0x00, 0x00, 0x00,             // "W"
				0x05, 0x00, 0x02, 0x00, 0x34, 0x12,             // type 5, value length 2
			},
			AsfTestBuilder.CreateRawExtendedContentDescriptionData (
				AsfTestBuilder.CreateRawDescriptor ("S", 0, [0x61, 0x00, 0x00, 0x00]),
				AsfTestBuilder.CreateRawDescriptor ("B", 1, [0xDE, 0xAD]),
				AsfTestBuilder.CreateRawDescriptor ("F", 2, [0x01, 0x00, 0x00, 0x00]),
				AsfTestBuilder.CreateRawDescriptor ("D", 3, [0x2C, 0x01, 0x00, 0x00]),
				AsfTestBuilder.CreateRawDescriptor ("Q", 4, [0x08, 0x07, 0x06, 0x05, 0x04, 0x03, 0x02, 0x01]),
				AsfTestBuilder.CreateRawDescriptor ("W", 5, [0x34, 0x12])));

		// A name of two UTF-16 code units outside the Basic Multilingual Plane and a value longer than 255 bytes: each
		// length is the byte count, in both bytes of its WORD. U+1F3B5 is D83C DFB5.
		var value = new byte[0x0102];
		value[0] = 0xAA;
		value[^1] = 0xBB;
		var descriptor = AsfTestBuilder.CreateRawDescriptor ("\uD83C\uDFB5", 1, value);
		CollectionAssert.AreEqual (new byte[] { 0x06, 0x00, 0x3C, 0xD8, 0xB5, 0xDF, 0x00, 0x00, 0x01, 0x00, 0x02, 0x01, 0xAA }, descriptor[..13]);
		Assert.AreEqual (12 + 0x0102, descriptor.Length);
		Assert.AreEqual ((byte)0xBB, descriptor[^1]);
	}

	// ISO/IEC 14496-12 §4.2 writes a box's fields most significant byte first, so a 32-bit value is its four bytes
	// from the highest down.
	[TestMethod]
	public void Mp4LayoutBuilder_Words_WritesEachValueAsFourBytesBigEndian ()
	{
		CollectionAssert.AreEqual (
			new byte[] { 0x01, 0x02, 0x03, 0x04, 0xFF, 0xFF, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x80 },
			Mp4LayoutBuilder.Words (0x01020304, uint.MaxValue, 0, 0x80));
		Assert.IsEmpty (Mp4LayoutBuilder.Words ());
	}

	[TestMethod]
	public void Mp4LayoutBuilder_TrexAndAFragmentWithoutDefaults_WriteTheirFields ()
	{
		// trex (ISO/IEC 14496-12 §8.8.3): version and flags, track_ID, default_sample_description_index,
		// default_sample_duration, default_sample_size, default_sample_flags.
		CollectionAssert.AreEqual (
			new byte[] {
				0x00, 0x00, 0x00, 0x20, 0x74, 0x72, 0x65, 0x78, 0x00, 0x00, 0x00, 0x00,
				0x00, 0x00, 0x00, 0x07, // track_ID 7
				0x00, 0x00, 0x00, 0x01, // sample description 1
				0x00, 0x00, 0x09, 0x60, // duration 2,400
				0x00, 0x00, 0x01, 0x2C, // size 300
				0x00, 0x00, 0x00, 0x00,
			},
			Mp4LayoutBuilder.Trex (7, 2400, 300));

		// moof (§8.8.4) of mfhd (§8.8.5) and a traf (§8.8.6) of tfhd (§8.8.7) and trun (§8.8.8).
		CollectionAssert.AreEqual (
			new byte[] {
				0x00, 0x00, 0x00, 0x44, 0x6D, 0x6F, 0x6F, 0x66,
				0x00, 0x00, 0x00, 0x10, 0x6D, 0x66, 0x68, 0x64, 0x00, 0x00, 0x00, 0x00,
				0x00, 0x00, 0x00, 0x05, // sequence_number 5
				0x00, 0x00, 0x00, 0x2C, 0x74, 0x72, 0x61, 0x66,
				0x00, 0x00, 0x00, 0x10, 0x74, 0x66, 0x68, 0x64,
				0x00, 0x02, 0x00, 0x00, // default-base-is-moof and no other flag: no defaults
				0x00, 0x00, 0x00, 0x07, // track_ID 7
				0x00, 0x00, 0x00, 0x14, 0x74, 0x72, 0x75, 0x6E,
				0x00, 0x00, 0x00, 0x01, // data-offset-present and no per-sample fields
				0x00, 0x00, 0x00, 0x32, // sample_count 50
				0x00, 0x00, 0x00, 0x4C, // data_offset 76: the 68 bytes of this moof and the 8 of an mdat header
			},
			Mp4LayoutBuilder.Fragment (5, 7, 50));
	}

	[TestMethod]
	public void Mp4ChapterTestBuilder_TrexDefaults_WritesTheGivenTrexAndATextTrafWithoutDefaults ()
	{
		var options = new Mp4ChapterTestBuilder.Options {
			Track = [("Ch A", 900), ("Ch B", 900)],
			Fragment = Mp4ChapterTestBuilder.FragmentBase.TrexDefaults,
			Trex = [(2, 900, 18), (1, 0, 0), (2, 1500, 6)],
		};
		var file = Mp4ChapterTestBuilder.Build (options);

		// The mvex (ISO/IEC 14496-12 §8.8.1) holds the trex boxes (§8.8.3) as given, in order.
		CollectionAssert.AreEqual (
			new byte[] {
				0x00, 0x00, 0x00, 0x20, 0x74, 0x72, 0x65, 0x78, 0x00, 0x00, 0x00, 0x00,
				0x00, 0x00, 0x00, 0x02, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x03, 0x84, 0x00, 0x00, 0x00, 0x12, 0x00, 0x00, 0x00, 0x00,
				0x00, 0x00, 0x00, 0x20, 0x74, 0x72, 0x65, 0x78, 0x00, 0x00, 0x00, 0x00,
				0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
				0x00, 0x00, 0x00, 0x20, 0x74, 0x72, 0x65, 0x78, 0x00, 0x00, 0x00, 0x00,
				0x00, 0x00, 0x00, 0x02, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x05, 0xDC, 0x00, 0x00, 0x00, 0x06, 0x00, 0x00, 0x00, 0x00,
			},
			Mp4ChapterTestBuilder.Moov (file).FindChild ("mvex")!.Data.ToArray ());

		// The file ends with the moof and an mdat of the two 18-byte text samples: 8 + 16 (mfhd) + 64 (traf) + 8 + 36.
		// The traf is a tfhd (§8.8.7) with default-base-is-moof alone, a tfdt (§8.8.12) and a trun (§8.8.8) with only
		// a data_offset, from the moof to the first text sample.
		CollectionAssert.AreEqual (
			new byte[] {
				0x00, 0x00, 0x00, 0x40, 0x74, 0x72, 0x61, 0x66,
				0x00, 0x00, 0x00, 0x10, 0x74, 0x66, 0x68, 0x64, 0x00, 0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0x02,
				0x00, 0x00, 0x00, 0x14, 0x74, 0x66, 0x64, 0x74, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
				0x00, 0x00, 0x00, 0x14, 0x74, 0x72, 0x75, 0x6E, 0x00, 0x00, 0x00, 0x01,
				0x00, 0x00, 0x00, 0x02, // sample_count 2
				0x00, 0x00, 0x00, 0x60, // data_offset 96: the 88 bytes of the moof and the 8 of the mdat header
			},
			file[^(64 + 8 + 36)..^(8 + 36)]);
		CollectionAssert.AreEqual (new byte[] { 0x00, 0x00, 0x00, 0x2C, 0x6D, 0x64, 0x61, 0x74, 0x00, 0x04, 0x43, 0x68, 0x20, 0x41 }, file[^(8 + 36)..^30]);

		// It cannot say sizes that differ, or any size without a trex.
		options.Track = [("Ch A", 900), ("Chapter B", 900)];
		Assert.ThrowsExactly<ArgumentException> (() => Mp4ChapterTestBuilder.Build (options));
		options.Track = [("Ch A", 900), ("Ch B", 900)];
		options.Trex = null;
		Assert.ThrowsExactly<ArgumentException> (() => Mp4ChapterTestBuilder.Build (options));
	}

	[TestMethod]
	public void AsfRawDescriptor_WritesTheCountAsAWord_AndRefusesWhatAWordCannotCount ()
	{
		// 256 descriptors: the count is 00 01, not the 00 00 its low byte alone would give.
		var one = AsfTestBuilder.CreateRawDescriptor ("", 5, []);
		CollectionAssert.AreEqual (new byte[] { 0x02, 0x00, 0x00, 0x00, 0x05, 0x00, 0x00, 0x00 }, one);
		var many = AsfTestBuilder.CreateRawExtendedContentDescriptionData ([.. Enumerable.Repeat (one, 256)]);
		Assert.AreEqual (2 + 256 * 8, many.Length);
		CollectionAssert.AreEqual (new byte[] { 0x00, 0x01, 0x02, 0x00, 0x00, 0x00 }, many[..6]);
		CollectionAssert.AreEqual (one, many[^8..]);

		// The most a WORD counts, and one more.
		var most = AsfTestBuilder.CreateRawExtendedContentDescriptionData ([.. Enumerable.Repeat (Array.Empty<byte> (), 65535)]);
		CollectionAssert.AreEqual (new byte[] { 0xFF, 0xFF }, most);
		Assert.ThrowsExactly<ArgumentOutOfRangeException> (() => AsfTestBuilder.CreateRawExtendedContentDescriptionData ([.. Enumerable.Repeat (Array.Empty<byte> (), 65536)]));

		// A value of 65,535 bytes fits its length WORD and one of 65,536 does not; a name of 32,766 characters and its
		// terminator is 65,534 bytes, and one more character is 65,536.
		CollectionAssert.AreEqual (new byte[] { 0x02, 0x00, 0x00, 0x00, 0x01, 0x00, 0xFF, 0xFF }, AsfTestBuilder.CreateRawDescriptor ("", 1, new byte[65535])[..8]);
		Assert.ThrowsExactly<ArgumentOutOfRangeException> (() => AsfTestBuilder.CreateRawDescriptor ("", 1, new byte[65536]));
		CollectionAssert.AreEqual (new byte[] { 0xFE, 0xFF, 0x6E, 0x00 }, AsfTestBuilder.CreateRawDescriptor (new string ('n', 32766), 1, [])[..4]);
		Assert.ThrowsExactly<ArgumentOutOfRangeException> (() => AsfTestBuilder.CreateRawDescriptor (new string ('n', 32767), 1, []));
	}
}
