// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Musepack;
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
	// ID_CHANNEL_INFO holds the count in one byte.
	[TestMethod]
	public void WavPackCustomRateAndChannelInfo_HoldTheValuesNamed ()
	{
		CollectionAssert.AreEqual (new byte[] { 0x67, 0x02, 0xA0, 0x86, 0x01, 0x00 }, TestBuilders.WavPack.CreateWithCustomSampleRate (100000, oddSize: true)[32..]);
		CollectionAssert.AreEqual (new byte[] { 0x27, 0x02, 0xA0, 0x86, 0x01, 0x00 }, TestBuilders.WavPack.CreateWithCustomSampleRate (100000)[32..]);
		CollectionAssert.AreEqual (new byte[] { 0x67, 0x02, 0xFF, 0xFF, 0xFF, 0x00 }, TestBuilders.WavPack.CreateWithCustomSampleRate (0xFFFFFF, oddSize: true)[32..]);
		Assert.ThrowsExactly<ArgumentOutOfRangeException> (() => TestBuilders.WavPack.CreateWithCustomSampleRate (0x1000000));
		Assert.ThrowsExactly<ArgumentOutOfRangeException> (() => TestBuilders.WavPack.CreateWithCustomSampleRate (0x1000000, oddSize: true));
		Assert.ThrowsExactly<ArgumentOutOfRangeException> (() => TestBuilders.WavPack.CreateWithCustomSampleRate (-1));

		CollectionAssert.AreEqual (new byte[] { 0x0D, 0x01, 6, 0x3F }, TestBuilders.WavPack.CreateWithChannelInfo (6, 0x3F)[32..]);
		Assert.ThrowsExactly<ArgumentOutOfRangeException> (() => TestBuilders.WavPack.CreateWithChannelInfo (256));
		Assert.ThrowsExactly<ArgumentOutOfRangeException> (() => TestBuilders.WavPack.CreateWithChannelInfo (-1));
	}
}
