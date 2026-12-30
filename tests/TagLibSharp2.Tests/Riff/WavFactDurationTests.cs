// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Riff;
using TagLibSharp2.Tests.Kit;
using TagLibSharp2.Tests.Kit.Contracts;

namespace TagLibSharp2.Tests.Riff;

/// <summary>
/// A compressed WAV is timed by its fact chunk's sample count (#331). A block format's bit rate is its layout's, and a
/// count that does not stand leaves it timed by the samples its blocks hold; any other format's is the byte rate, or the
/// bytes over the count's time where the header states none. The header values of the first rows are those
/// of files ffmpeg wrote.
/// For ffmpeg's IMA file of 1.37 s, ffprobe 9.1 reads 1.37 s, and ExifTool 13.71 and MediaInfo 26.12 the byte rate's
/// 1.39 s; MediaInfo reads the MS ADPCM one at 1.37 s too.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class WavFactDurationTests
{
	const int Pcm = 1;
	const int MsAdpcm = 2;
	const int Float = 3;
	const int ALaw = 6;
	const int MuLaw = 7;
	const int ImaAdpcm = 0x11;
	const int Gsm = 0x31;
	const int Mp3 = 0x55;
	const int G722 = 0x28F;
	const int Extensible = 0xFFFE;

	public sealed record FactRow (string Name, int Tag, int Channels, int Rate, int ByteRate, int BlockAlign, int Bits,
		int DataBytes, uint? Fact, double Seconds, int Kbps, int SamplesPerBlock = 0, uint? DeclaredData = null,
		int? SubFormat = null, int? CbSize = null,
		int? FmtLength = null, byte GuidTail = 0x71)
	{
		public override string ToString () => Name;
	}

	// Mono IMA ADPCM as ffmpeg writes it: 30 blocks of 1024 bytes, 2041 samples each, so the blocks hold 61230 samples
	// and 29 of them 59189. A block is 1024 x 8 x 44100 / 2041 = 177004 bits a second. Without a usable fact the blocks
	// give 61230 / 44100 = 1.388435 s; where no layout is known the byte rate gives 30720 / 22125 = 1.388475 s.
	static readonly FactRow Ima = new ("ima", ImaAdpcm, 1, 44100, 22125, 1024, 4, 30720, 60417, 1.37, 177, SamplesPerBlock: 2041);

	static readonly FactRow ImaByBlocks = Ima with { Seconds = 61230d / 44100 };

	static readonly FactRow ImaByBytes = Ima with { Seconds = 30720d / 22125 };

	// Stereo: 60 blocks of 1017 samples, 61020; 59 of them 60003.
	static readonly FactRow ImaStereo = new ("ima stereo", ImaAdpcm, 2, 44100, 44403, 1024, 4, 61440, 60417, 1.37, 355, SamplesPerBlock: 1017);

	// MS ADPCM: 30 blocks of 2036.
	static readonly FactRow Ms = new ("ms adpcm", MsAdpcm, 1, 44100, 22179, 1024, 4, 30720, 60417, 1.37, 177, SamplesPerBlock: 2036);

	static readonly FactRow MsByBlocks = Ms with { Seconds = 61080d / 44100 };

	static readonly FactRow GsmRow = new ("gsm", Gsm, 1, 8000, 1625, 65, 0, 2145, 10400, 1.3, 13, SamplesPerBlock: 320);

	// MP3 with a byte rate of 16000 and 32000 bytes in 20 blocks of 1600. A fact of 16000 samples is 2 s, the byte rate's
	// time.
	static readonly FactRow Rate = new ("rate, fact of the byte rate's time", Mp3, 1, 8000, 16000, 1600, 0, 32000, 16000, 2.0, 128);

	// One block of 1600 bytes, 800 samples: 0.1 s at 16000 bytes a second.
	static readonly FactRow RateOneBlock = Rate with { DataBytes = 1600, Fact = 800, Seconds = 0.1 };

	// One GSM packet, 320 samples.
	static readonly FactRow GsmPacket = GsmRow with { DataBytes = 65, Fact = 320, Seconds = 0.04 };

	// ffmpeg's IMA file of 0.01 s at 8 kHz: one block of 1024 bytes, 2041 samples, for a count of 80.
	static readonly FactRow Short = new ("ima, 0.01 s", ImaAdpcm, 1, 8000, 4013, 1024, 4, 1024, 80, 0.01, 32, SamplesPerBlock: 2041);

	static readonly FactRow ShortByBlocks = Short with { Seconds = 2041d / 8000 };

	// The values ffprobe gave are named where it was run on the same header, fact and data size.
	static readonly FactRow[] Cases = [
		Ima,
		ImaStereo,
		Ms,
		// 33 blocks of 320: 10560, and 32 of them 10240. ffprobe 1.3.
		GsmRow,

		// ffmpeg's 0.01 s files at 8 kHz: one block padded to 2041 (or 320) samples. The bit rate is the header's,
		// which is ffprobe's stream bit_rate: 32104, 32184 and 13000.
		Short,
		new ("ms adpcm, 0.01 s", MsAdpcm, 1, 8000, 4023, 1024, 4, 1024, 80, 0.01, 32, SamplesPerBlock: 2036),
		new ("gsm, 0.01 s", Gsm, 1, 8000, 1625, 65, 0, 65, 80, 0.01, 13, SamplesPerBlock: 320),
		new ("ima, 1.3 s", ImaAdpcm, 1, 8000, 4013, 1024, 4, 6144, 10400, 1.3, 32, SamplesPerBlock: 2041),

		// A byte rate the header states is kept, near the count's time or far from it, too low or too high, one block or
		// many, and whatever the block align.
		Rate,
		Rate with { Name = "rate, fact a little short", Fact = 15238, Seconds = 15238d / 8000 },
		Rate with { Name = "rate, fact a little long", Fact = 16801, Seconds = 16801d / 8000 },
		Rate with { Name = "byte rate low, 20 blocks", ByteRate = 15238, Kbps = 121 },
		Rate with { Name = "byte rate high, 20 blocks", ByteRate = 16801, Kbps = 134 },
		Rate with { Name = "byte rate of 1, 20 blocks", ByteRate = 1, Kbps = 0 },
		RateOneBlock with { Name = "byte rate of 125, one block", ByteRate = 125, Kbps = 1 },
		RateOneBlock with { Name = "byte rate of 100 times, one block", ByteRate = 1600000, Kbps = 12800 },
		RateOneBlock with { Name = "block align past the bytes", BlockAlign = 65535, ByteRate = 32000, Kbps = 256 },
		RateOneBlock with { Name = "no block align, the byte rate out", BlockAlign = 0, ByteRate = 16125, Kbps = 129 },
		RateOneBlock with { Name = "block align of 1, the byte rate out", BlockAlign = 1, ByteRate = 16125, Kbps = 129 },
		// 1600 bytes over 0.1 s, where no byte rate is stated.
		RateOneBlock with { Name = "no byte rate, one block", ByteRate = 0 },

		// A block format's byte rate is not read: the layout's is the bit rate, too low or high, one block or many, with a
		// count that stands or one that does not. The first is the reviewer's file.
		GsmPacket with { Name = "gsm, byte rate of 125, one block", ByteRate = 125 },
		GsmPacket with { Name = "gsm, byte rate of 100 times, one block", ByteRate = 162500 },
		GsmPacket with { Name = "gsm, no byte rate, one block", ByteRate = 0 },
		GsmPacket with { Name = "gsm, no byte rate, one block, a fact past it", ByteRate = 0, Fact = 321 },
		GsmPacket with { Name = "gsm, no byte rate, one block, no fact", ByteRate = 0, Fact = null },
		GsmRow with { Name = "gsm, byte rate of 125, 33 blocks", ByteRate = 125 },
		GsmRow with { Name = "gsm, byte rate of 100 times, 33 blocks", ByteRate = 162500 },
		GsmRow with { Name = "gsm, byte rate of 125, no fact", ByteRate = 125, Fact = null, Seconds = 1.32 },
		ImaByBlocks with { Name = "ima, no byte rate, no fact", ByteRate = 0, Fact = null },
		ImaByBlocks with { Name = "ima, byte rate of 125, fact of both channels", ByteRate = 125, Fact = 120834 },
		MsByBlocks with { Name = "ms adpcm, no byte rate, no fact", ByteRate = 0, Fact = null },
		// ffmpeg states 1625 for GSM 6.10 at every sample rate. 140 packets at 44.1 kHz are 44800 samples, which ffmpeg
		// decodes: 1.015873 s, 9100 bytes, 71663 bits a second. By 1625 they would be 5.6 s at 13 kbps.
		new ("gsm at 44100, ffmpeg's byte rate", Gsm, 1, 44100, 1625, 65, 0, 9100, 44500, 44500d / 44100, 71),
		new ("gsm at 44100, ffmpeg's byte rate, no fact", Gsm, 1, 44100, 1625, 65, 0, 9100, null, 44800d / 44100, 71),
		new ("gsm at 16000, ffmpeg's byte rate, no fact", Gsm, 1, 16000, 1625, 65, 0, 3250, null, 1.0, 26),
		// The fact is believed against the byte rate: nothing in the header bounds it. The bit rate stays the header's.
		Rate with { Name = "fact of twice the byte rate's time", Fact = 32000, Seconds = 4.0 },
		// No byte rate to keep: 990 bytes over 1 s.
		new ("mp3, no byte rate, less than a block", Mp3, 2, 44100, 0, 1152, 0, 990, 44100, 1.0, 7),

		// Either side of the blocks held. ffprobe 1.388435 at 61230 and 1.388458 at 61231, which it believes.
		Ima with { Name = "fact at the capacity", Fact = 61230, Seconds = 61230d / 44100 },
		ImaByBlocks with { Name = "fact one past the capacity", Fact = 61231 },
		// ffprobe 1.342177 at 59190 and 1.342154 at 59189. The blocks are the same 30 whatever the count says of the last
		// one, so the bit rate is the header's for each.
		Ima with { Name = "fact one into the last block", Fact = 59190, Seconds = 59190d / 44100 },
		ImaByBlocks with { Name = "fact the blocks before the last would hold", Fact = 59189 },
		// ffprobe 1.393197 (the bytes).
		ImaByBlocks with { Name = "fact of half the samples", Fact = 15200 },
		// The count of both channels. ffprobe 1.37.
		ImaStereo with { Name = "stereo fact of samples times channels", Fact = 120834, Seconds = 61020d / 44100 },
		MsByBlocks with { Name = "ms adpcm, fact past the capacity", Fact = 70000 },
		GsmRow with { Name = "gsm, fact past the capacity", Fact = 10561, Seconds = 1.32 },

		// A part block shorter than its header (4 bytes a channel, 7 for MS) holds nothing: 29 blocks and 3 bytes are 29
		// blocks, and one stray byte changes nothing. ffprobe 1.342154 and 1.37.
		Ima with { Name = "29 blocks and 3 bytes", DataBytes = 29699, Fact = 59189, Seconds = 59189d / 44100 },
		Ima with { Name = "a stray byte", DataBytes = 30721 },
		ImaByBlocks with { Name = "three stray bytes hold nothing", DataBytes = 30723, Fact = 61231 },
		// From its header on, a part block holds that header's samples: 4 bytes hold 1 (IMA), 7 bytes hold 2 (MS).
		Ima with { Name = "a part block of a header", DataBytes = 30724, Fact = 61231, Seconds = 61231d / 44100 },
		ImaByBlocks with { Name = "past a part block of a header", DataBytes = 30724, Fact = 61232, Seconds = 61231d / 44100 },
		Ms with { Name = "ms adpcm, a part block of a header", DataBytes = 30727, Fact = 61082, Seconds = 61082d / 44100 },
		MsByBlocks with { Name = "ms adpcm, past a part block of a header", DataBytes = 30727, Fact = 61083, Seconds = 61082d / 44100 },
		MsByBlocks with { Name = "ms adpcm, six stray bytes hold nothing", DataBytes = 30726, Fact = 61081 },
		// What the bytes hold past the count is the padding of the last block, less than one block. 1024 bytes hold 2041
		// samples, 1064 hold (40 - 4) x 2 + 1 = 73 more, 1067 hold 79 more and 1068 hold 81 more. Past a count of 80 that
		// is 2034, 2040 and 2042 samples, and a block is 2041: the first two may be padding, the third may not.
		Short with { Name = "a count of 80, 40 bytes past its block", DataBytes = 1064 },
		Short with { Name = "a count of 80, 43 bytes past its block", DataBytes = 1067 },
		ShortByBlocks with { Name = "a count of 80, 44 bytes past its block", DataBytes = 1068, Seconds = 2122d / 8000 },
		// 2047 bytes hold 2041 + (1023 - 4) x 2 + 1 = 4080 samples, 4000 past the count, as 2048 hold 4002 past it.
		ShortByBlocks with { Name = "a count of 80, two blocks less a byte", DataBytes = 2047, Seconds = 4080d / 8000 },
		ShortByBlocks with { Name = "a count of 80, two blocks", DataBytes = 2048, Seconds = 4082d / 8000 },
		// MS ADPCM: 1024 bytes hold 2036, and from 7 bytes on a part block holds (bytes - 7) x 2 + 2 more: 80 at 46, which
		// is 2036 past the count, a whole block; 78 at 45, which is 2034.
		new ("ms adpcm, a count of 80, 45 bytes past its block", MsAdpcm, 1, 8000, 4023, 1024, 4, 1069, 80, 0.01, 32),
		new ("ms adpcm, a count of 80, 46 bytes past its block", MsAdpcm, 1, 8000, 4023, 1024, 4, 1070, 80, 2116d / 8000, 32),
		// GSM: 129 bytes are one packet and 64 bytes that hold nothing. The packets' rate is the header's.
		new ("gsm, 64 stray bytes", Gsm, 1, 8000, 1625, 65, 0, 129, 100, 0.0125, 13),
		// Two packets, 640 samples: 540 past the count.
		new ("gsm, a count of 100 in two packets", Gsm, 1, 8000, 1625, 65, 0, 130, 100, 0.08, 13),
		// Less than one block follows the same rule: 500 bytes hold (500 - 4) x 2 + 1 = 993 samples, and ffmpeg decodes 993
		// from them. The count's 80 are among them; 994 are not.
		Short with { Name = "less than a block, the count in it", DataBytes = 500 },
		Short with { Name = "less than a block, all of the count's samples", DataBytes = 500, Fact = 993, Seconds = 993d / 8000 },
		ShortByBlocks with { Name = "less than a block, one sample missing", DataBytes = 500, Fact = 994, Seconds = 993d / 8000 },
		// 60000 bytes of a 65535-byte block hold 119993 samples of its 131063, and ffmpeg decodes them. A count of 1 fits,
		// as it fits the whole block a writer fills up for one sample: ffmpeg writes 2041 samples for 80 just so. Such a
		// block is 65535 x 8 x 44100 / 131063 = 176409 bits a second.
		new ("less than a block of 65535", ImaAdpcm, 1, 44100, 22125, 65535, 4, 60000, 1, 1d / 44100, 176),

		// The stated samples per block is not read for ADPCM: wrong, missing, or in an fmt that says it has none.
		Ima with { Name = "stated 1", SamplesPerBlock = 1 },
		ImaByBlocks with { Name = "stated 1, fact of 30", SamplesPerBlock = 1, Fact = 30 },
		Ms with { Name = "ms adpcm, stated 100", SamplesPerBlock = 100 },
		ImaByBlocks with { Name = "nothing stated, fact of both channels", SamplesPerBlock = 0, Fact = 120834 },
		ImaByBlocks with { Name = "cbSize 0", CbSize = 0, SamplesPerBlock = 65535, Fact = 120834 },
		// 3 bits a sample: (1024 - 4) x 8 / 3 + 1 = 2721 a block, 81630 in 30.
		Ima with { Name = "3-bit ima", Bits = 3, Fact = 81630, Seconds = 81630d / 44100, Kbps = 132 },
		// DVI ADPCM allows 3 and 4 bits. 30 blocks of 2721 samples are 81630, and 29 of them 78909.
		Ima with { Name = "3-bit ima, one into the last block", Bits = 3, Fact = 78910, Seconds = 78910d / 44100, Kbps = 132 },
		ImaByBytes with { Name = "3-bit ima, one past the capacity", Bits = 3, Fact = 81631, Seconds = 81630d / 44100, Kbps = 132 },
		ImaByBytes with { Name = "3-bit ima, the blocks before the last", Bits = 3, Fact = 78909, Seconds = 81630d / 44100, Kbps = 132 },
		// No layout for any other width: the bytes time it, whether the fact fits its own width (2 bits: 4081 a block,
		// 29 x 4081 + 10; 5 bits: 1633) or the 4-bit one.
		ImaByBytes with { Name = "2-bit ima", Bits = 2, Fact = 118359 },
		ImaByBytes with { Name = "5-bit ima", Bits = 5, Fact = 47367 },
		ImaByBytes with { Name = "2-bit ima, a 4-bit fact", Bits = 2 },
		// Three channels in a block shorter than their headers (12 bytes, and 21 for MS ADPCM): integer division would
		// still give 1 sample a block, or 2, and 100 and 55 blocks of those would fit.
		new ("ima, block under 3 headers", ImaAdpcm, 3, 44100, 22125, 11, 4, 1100, 100, 1100d / 22125, 177),
		new ("ms adpcm, block under 3 headers", MsAdpcm, 3, 44100, 22125, 20, 4, 1100, 110, 1100d / 22125, 177),
		// A block too small for its own header holds nothing.
		ImaByBytes with { Name = "no block align", BlockAlign = 0, Fact = 120834 },
		ImaByBytes with { Name = "block align under the header", BlockAlign = 3, Fact = 30 },
		// With no layout and no byte rate nothing times those either.
		Ima with { Name = "no block align, no byte rate", BlockAlign = 0, ByteRate = 0, Seconds = 0, Kbps = 0 },
		Ima with { Name = "2-bit ima, no byte rate", Bits = 2, ByteRate = 0, Seconds = 0, Kbps = 0 },
		new ("ms adpcm, no block align", MsAdpcm, 1, 44100, 22179, 0, 4, 30720, 60417, 30720d / 22179, 177),
		new ("gsm, block align under a packet", Gsm, 1, 8000, 1625, 64, 0, 2145, 10400, 1.32, 13),
		// Bytes that hold no sample have a layout's bit rate and the byte rate's time, as they had.
		Ima with { Name = "three bytes of a block", DataBytes = 3, Seconds = 3d / 22125 },
		// WAVEFORMATEXTENSIBLE's union holds the valid bits there: the sub-format's layout bounds the count all the same.
		// ffmpeg writes this above 48 kHz; with the fact doubled ffprobe gives 2.0.
		new ("ima, extensible", Extensible, 1, 96000, 48164, 1024, 4, 97280, 192000, 2.0, 385, SamplesPerBlock: 4, SubFormat: ImaAdpcm),
		new ("ima, extensible, fact doubled", Extensible, 1, 96000, 48164, 1024, 4, 97280, 384000, 193895d / 96000, 385, SamplesPerBlock: 4, SubFormat: ImaAdpcm),
		new ("ms adpcm, extensible, fact doubled", Extensible, 1, 96000, 48282, 1024, 4, 97280, 384000, 193420d / 96000, 386, SamplesPerBlock: 4, SubFormat: MsAdpcm),

		// Only a whole extensible fmt (40 bytes, cbSize 22) with a wave format tag's GUID names a sub-format; else the
		// bytes time the stream, however plausible the fact.
		ImaByBytes with { Name = "extensible, 26 bytes", Tag = Extensible, SubFormat = 0, Fact = 120834, FmtLength = 26 },
		ImaByBytes with { Name = "extensible, 39 bytes", Tag = Extensible, SubFormat = Mp3, Fact = 120834, FmtLength = 39 },
		ImaByBytes with { Name = "extensible, cbSize 0", Tag = Extensible, SubFormat = Mp3, Fact = 120834, CbSize = 0 },
		// The extension cbSize declares must be in the chunk: 23 bytes are not, in 40; they are in 41.
		ImaByBytes with { Name = "extensible, cbSize past the chunk", Tag = Extensible, SubFormat = Mp3, Fact = 120834, CbSize = 23 },
		new ("extensible, cbSize 23 in 41 bytes", Extensible, 2, 44100, 0, 1, 0, 1000, 44100, 1.0, 8, SubFormat: Mp3, CbSize: 23, FmtLength: 41),
		ImaByBytes with { Name = "extensible, another GUID", Tag = Extensible, SubFormat = Mp3, Fact = 120834, GuidTail = 0x72 },
		// DVI ADPCM takes the channels in turn a 4-byte word each. One stereo block of 1017, then 12 bytes (both headers
		// and one word, the left's) add the header's frame only; 16 bytes add 9.
		ImaStereo with { Name = "stereo, part block of the left's word", DataBytes = 1036, Fact = 1018, Seconds = 1018d / 44100, Kbps = 355 },
		new ("stereo, past a part block of the left's word", ImaAdpcm, 2, 44100, 44403, 1024, 4, 1036, 1019, 1018d / 44100, 355),
		ImaStereo with { Name = "stereo, part block of both words", DataBytes = 1040, Fact = 1026, Seconds = 1026d / 44100 },
		new ("stereo, past a part block of both words", ImaAdpcm, 2, 44100, 44403, 1024, 4, 1040, 1027, 1026d / 44100, 355),
		// Three channels in 1024 bytes: 12 bytes of headers, then 1012 bytes are 253 data words, 84 for each channel and
		// one more for the first. The third has 84 x 8 = 672 codes and its header's sample: 673 a block, 20190 in 30. The
		// document's formula, (1012 x 8) / (4 x 3) + 1 = 675, counts the first channel's odd word for all three. A block is
		// 1024 x 8 x 44100 / 673 = 536803 bits a second, whatever byte rate the header states.
		new ("three channels", ImaAdpcm, 3, 44100, 66000, 1024, 4, 30720, 20190, 20190d / 44100, 536),
		new ("three channels, one past", ImaAdpcm, 3, 44100, 66000, 1024, 4, 30720, 20191, 20190d / 44100, 536),
		// Nor is GSM's stated count read: a packet is 320 samples.
		GsmRow with { Name = "gsm, nothing stated", SamplesPerBlock = 0 },
		GsmRow with { Name = "gsm, nothing stated, fact past the capacity", SamplesPerBlock = 0, Fact = 80000, Seconds = 1.32 },
		GsmRow with { Name = "gsm, stated 1", SamplesPerBlock = 1 },
		// The extensible form is bounded by the same block: one block holds 320, whatever its union says.
		new ("gsm, extensible", Extensible, 1, 8000, 1625, 65, 0, 2145, 10400, 1.3, 13, SamplesPerBlock: 320, SubFormat: Gsm),
		new ("gsm, extensible, a second of fact in one block", Extensible, 1, 8000, 1625, 65, 0, 65, 8000, 0.04, 13, SamplesPerBlock: 320, SubFormat: Gsm),
		// Two channels take 130 bytes for 320 samples each: 16 blocks and 65 bytes over.
		new ("gsm, two channels", Gsm, 2, 8000, 3250, 130, 0, 2145, 5120, 0.64, 26),
		new ("gsm, two channels, the count of both", Gsm, 2, 8000, 3250, 130, 0, 2145, 10240, 0.64, 26),
		GsmRow with { Name = "gsm, cbSize 0", CbSize = 0, SamplesPerBlock = 1, Fact = 10400 },
		GsmRow with { Name = "gsm, no block align", BlockAlign = 0, Seconds = 2145d / 1625 },
		GsmRow with { Name = "gsm, less than a block", DataBytes = 64, Fact = 80, Seconds = 64d / 1625 },

		GsmRow with { Name = "gsm, a part block counts nothing", DataBytes = 2175, Fact = 10561, Seconds = 1.32 },
		// Another format's word at that offset is not samples per block: MPEGLAYER3WAVEFORMAT's wID is 1 there.
		new ("mp3, wID of 1", Mp3, 2, 44100, 0, 1152, 0, 52713, 221605, 221605d / 44100, 83, SamplesPerBlock: 1),
		// ffmpeg writes a byte rate of 0 for MP3, and for this G.722 four times the true one.
		new ("mp3, no byte rate", Mp3, 2, 44100, 0, 1152, 0, 52713, 221605, 221605d / 44100, 83),
		new ("g722", G722, 1, 16000, 32000, 1, 4, 10400, 20800, 1.3, 256),
		new ("mp3, fact of 2^32-1", Mp3, 2, 44100, 0, 1152, 0, 990, uint.MaxValue, uint.MaxValue / 44100d, 0),

		// Nothing to go by.
		ImaByBlocks with { Name = "no fact", Fact = null },
		ImaByBlocks with { Name = "fact of 0", Fact = 0 },
		new ("no byte rate and no fact", Mp3, 2, 44100, 0, 1152, 0, 990, null, 0, 0),
		new ("no data bytes", Mp3, 2, 44100, 0, 1152, 0, 0, 44100, 0, 0),
		ImaByBytes with { Name = "no data bytes, fact", DataBytes = 0, Fact = 2041, Seconds = 0 },
		new ("g722, no fact", G722, 1, 16000, 32000, 1, 4, 10400, null, 0.325, 256),
		// A size field past the bytes there changes nothing for a format whose blocks say what they hold: the count is
		// in the 30 blocks there, or it is not.
		Ima with { Name = "data size past the bytes there", DeclaredData = 40000 },
		ImaByBlocks with { Name = "data size past the bytes there, fact past them too", DeclaredData = 40000, Fact = 61231 },
		// With no block layout the count is of the whole stream, and stands only with every declared byte there:
		// 12000 samples would be 1.5 s, and the 32000 bytes at 16000 a second are 2.
		Rate with { Name = "mp3, one declared byte missing", DeclaredData = 32001, Fact = 12000 },
		Rate with { Name = "mp3, every declared byte there", Fact = 12000, Seconds = 1.5 },
		// A count of 0 states none, with or without a block layout.
		Rate with { Name = "mp3, fact of 0", Fact = 0 },
		// A streaming writer's unknown size is not a chunk cut short. ffprobe 1.37.
		Ima with { Name = "data size 0xFFFFFFFF", DeclaredData = uint.MaxValue },

		// The bytes time these whatever the byte rate and a fact say.
		new ("pcm", Pcm, 2, 44100, 176400, 4, 16, 176400, 5, 1.0, 1411),
		new ("pcm, extensible", Extensible, 2, 44100, 176400, 4, 16, 176400, 88200, 1.0, 1411, SubFormat: Pcm),
		// ffprobe 1.0.
		new ("float, byte rate one out", Float, 2, 8000, 64001, 8, 32, 64000, 30000, 64000d / 64001, 512),
		new ("float, extensible", Extensible, 2, 8000, 64001, 8, 32, 64000, 30000, 64000d / 64001, 512, SubFormat: Float),
		// ffprobe 1.0.
		new ("a-law, byte rate one out", ALaw, 1, 8000, 8001, 1, 8, 8000, 31000, 8000d / 8001, 64),
		new ("mu-law, byte rate one out", MuLaw, 1, 8000, 8001, 1, 8, 8000, 31000, 8000d / 8001, 64),
	];

	static byte[] Fmt (FactRow row) => TestBuilders.Wav.CompressedFmtPayload (row.Tag, row.Channels, (uint)row.Rate,
		(uint)row.ByteRate, row.BlockAlign, row.Bits, row.SamplesPerBlock, row.SubFormat, row.CbSize,
		row.GuidTail).Concat (new byte[4]).Take (row.FmtLength ?? (row.SubFormat is null ? 20 : 40)).ToArray ();

	static byte[] Build (FactRow row, params byte[][] facts)
	{
		List<byte[]> chunks = [TestBuilders.Riff.Chunk ("fmt ", Fmt (row))];
		if (facts.Length > 0)
			chunks.AddRange (facts.Select (fact => TestBuilders.Riff.Chunk ("fact", fact)));
		else if (row.Fact is uint count)
			chunks.Add (TestBuilders.Riff.Chunk ("fact", TestBuilders.Wav.FactPayload (count)));
		chunks.Add (TestBuilders.Riff.Chunk ("data", new byte[row.DataBytes], declaredSize: row.DeclaredData));
		return TestBuilders.Riff.Form ("WAVE", [.. chunks]);
	}

	public static IEnumerable<object[]> Rows () =>
		from entry in ReadEntry.All
		from row in Cases
		select new object[] { entry.Name, row };

	[TestMethod]
	[DynamicData (nameof (Rows))]
	public void Read_Wav_TimesTheStream (string entryName, FactRow row)
	{
		var fixture = new ContractFixture ("wav.fact", ".wav", () => Build (row));

		var (file, _) = fixture.Open (ReadEntry.Named (entryName));

		using (file) {
			Assert.AreEqual (row.Seconds, file.AudioProperties!.Duration.TotalSeconds, 0.000001);
			Assert.AreEqual (row.Kbps, file.AudioProperties.Bitrate);
		}
	}

	public sealed record StatedRateRow (string Name, byte[] Fmt, uint Fact, int Kbps)
	{
		public override string ToString () => Name;
	}

	static byte[] Stated (int tag, int byteRate, int blockAlign, int? sub = null) =>
		TestBuilders.Wav.CompressedFmtPayload (sub is null ? tag : Extensible, 2, 44100, (uint)byteRate, blockAlign, 0, subFormat: sub);

	// Two MP3 frames of 417 bytes at 128 kbps and 44.1 kHz hold 2304 samples. Less an encoder delay of 576 they are
	// 1728, and 834 bytes over that time would measure 170 kbps.
	static readonly StatedRateRow[] StatedRates = [
		new ("mp3, block align 1, delay of 576", TestBuilders.Wav.Mp3FmtPayload (2, 44100, 16000, 1, 417), 1728, 128),
		new ("mp3, block align 1152, delay of 576", TestBuilders.Wav.Mp3FmtPayload (2, 44100, 16000, 1152, 417), 1728, 128),
		new ("mp3, more than a frame short", TestBuilders.Wav.Mp3FmtPayload (2, 44100, 16000, 1, 417), 911, 128),
		new ("mp3, no extension", Stated (Mp3, 16000, 1)[..16], 1728, 128),
		new ("mp3, extensible", Stated (Mp3, 16000, 1, Mp3), 1728, 128),
		// WAVE_FORMAT_MPEG sets nBlockAlign to 1 at 44.1 kHz, where frames vary by a byte.
		new ("mpeg, block align 1", Stated (0x50, 16000, 1), 1728, 128),
		new ("mpeg, extensible", Stated (0x50, 16000, 1, 0x50), 1728, 128),
		new ("another tag, block align 4", Stated (0x2001, 16000, 4), 1728, 128),
		new ("another tag, no block align", Stated (0x2001, 16000, 0), 1728, 128),
		// With no byte rate stated, the bytes over the count's time: 834 x 8 x 44100 / 2304 = 127706 bits a second.
		new ("mp3, no byte rate", TestBuilders.Wav.Mp3FmtPayload (2, 44100, 0, 1, 417), 2304, 127),
		new ("mpeg, no byte rate, extensible", Stated (0x50, 0, 1, 0x50), 2304, 127),
	];

	public static IEnumerable<object[]> StatedRateRows () => StatedRates.Select (row => new object[] { row });

	// A format with no block layout keeps the byte rate its header states, however far the count is from it and whatever
	// nBlockAlign says: for MPEG audio that is 1 where a frame is hundreds of bytes.
	[TestMethod]
	[DynamicData (nameof (StatedRateRows))]
	public void Read_Wav_NoLayout_KeepsTheByteRateStated (StatedRateRow row)
	{
		var fixture = new ContractFixture ("stated", ".wav", () => TestBuilders.Riff.Form ("WAVE",
			TestBuilders.Riff.Chunk ("fmt ", row.Fmt),
			TestBuilders.Riff.Chunk ("fact", TestBuilders.Wav.FactPayload (row.Fact)),
			TestBuilders.Riff.Chunk ("data", Aac.AacTestBuilder.Mp3Frames (2))));

		foreach (var entry in ReadEntry.All) {
			var (file, _) = fixture.Open (entry);
			using (file) {
				Assert.AreEqual (row.Fact * TimeSpan.TicksPerSecond / 44100, file.AudioProperties!.Duration.Ticks, entry.Name);
				Assert.AreEqual (row.Kbps, file.AudioProperties.Bitrate, entry.Name);
			}
		}
	}

	// The contracts' MP3 fixture is one an outside decoder plays, so tools/crosscheck compares its decoded audio: a whole
	// MPEGLAYER3WAVEFORMAT (Microsoft mmreg.h: cbSize 12, wID 1, one frame a block of the frame's 417 bytes) and nothing
	// but MPEG-1 Layer III frames of 1152 samples, which the count is the length of.
	[TestMethod]
	public void Fixture_Mp3WithNoByteRate_HoldsMpegFramesUnderAWholeFormat ()
	{
		var bytes = FormatRegistry.Copy ("wav.fact.nobyterate") ();
		Assert.IsTrue (RiffFile.TryParse (new BinaryData (bytes), out var riff));
		var fmt = riff.GetChunk ("fmt ")!.Value.Data;
		var data = riff.GetChunk ("data")!.Value.Data;

		Assert.AreEqual (30, fmt.Length, "MPEGLAYER3WAVEFORMAT's size");
		Assert.AreEqual (0x55, fmt.ToUInt16LE (0));
		Assert.AreEqual (0u, fmt.ToUInt32LE (8));
		Assert.AreEqual (12, fmt.ToUInt16LE (16), "cbSize");
		Assert.AreEqual (1, fmt.ToUInt16LE (18), "wID");
		Assert.AreEqual (417, fmt.ToUInt16LE (24), "nBlockSize");
		Assert.AreEqual (1, fmt.ToUInt16LE (26), "nFramesPerBlock");

		var header = TestBuilders.Mpeg.CreateFrameHeader ();
		Assert.AreEqual (0, data.Length % 417);
		for (var at = 0; at < data.Length; at += 417)
			CollectionAssert.AreEqual (header, data.Slice (at, 4).ToArray (), $"the frame at {at}");
		var frames = data.Length / 417;
		Assert.AreEqual ((uint)(frames * 1152), riff.GetChunk ("fact")!.Value.Data.ToUInt32LE (0));

		var mpeg = TagLibSharp2.Mpeg.Mp3File.Read (data.Span).File!.Properties!;
		var wav = WavFile.Read (bytes).File!.Properties;
		Assert.AreEqual (mpeg.SampleRate, wav.SampleRate);
		Assert.AreEqual (mpeg.Channels, wav.Channels);
		Assert.AreEqual (frames * 1152L * TimeSpan.TicksPerSecond / 44100, wav.Duration.Ticks);
	}

	// The first fact chunk that states a count, as ffprobe reads two: 60000 samples is 1.360544 s.
	[TestMethod]
	[DataRow (60000u, 61000u)]
	[DataRow (0u, 60000u)]
	[DataRow (60000u, 0u)]
	public void Read_Wav_TwoFactChunks_TakesTheFirstCount (uint first, uint second)
	{
		var fixture = new ContractFixture ("wav.two-fact", ".wav", () => Build (Ima, TestBuilders.Wav.FactPayload (first), TestBuilders.Wav.FactPayload (second)));

		foreach (var entry in ReadEntry.All) {
			var (file, _) = fixture.Open (entry);
			using (file)
				Assert.AreEqual (60000d / 44100, file.AudioProperties!.Duration.TotalSeconds, 0.001, entry.Name);
		}
	}

	[TestMethod]
	public void Read_Wav_FactChunkOfTwoBytes_IsPassedOver ()
	{
		var file = WavFile.Read (Build (Ima, [1, 2], TestBuilders.Wav.FactPayload (60000))).File!;

		Assert.AreEqual (60000d / 44100, file.Properties.Duration.TotalSeconds, 0.001);
	}

	// A 16-byte fmt states no samples per block: the block layout still bounds the count (GSM: 15 packets of 65 in a
	// 1024-byte block, 4800 samples, 144000 in 30), and nothing bounds MP3's.
	[TestMethod]
	[DataRow (ImaAdpcm, 120834u, 61230d / 44100)]
	[DataRow (Gsm, 144000u, 144000d / 44100)]
	[DataRow (Gsm, 144001u, 144000d / 44100)]
	[DataRow (Mp3, 120834u, 120834d / 44100)]
	public void Read_Wav_WithNoFmtExtension (int tag, uint fact, double seconds)
	{
		var file = WavFile.Read (TestBuilders.Riff.Form ("WAVE",
			TestBuilders.Riff.Chunk ("fmt ", Fmt (Ima with { Tag = tag }).AsSpan (0, 16)),
			TestBuilders.Riff.Chunk ("fact", TestBuilders.Wav.FactPayload (fact)),
			TestBuilders.Riff.Chunk ("data", new byte[30720]))).File!;

		Assert.AreEqual (seconds, file.Properties.Duration.TotalSeconds, 0.000001);
	}

	// An extensible fmt too short to name its sub-format could be PCM: the bytes time it.
	[TestMethod]
	public void Read_Wav_ExtensibleWithNoSubFormat_IsTimedByItsBytes ()
	{
		var row = Ima with { Tag = Extensible };

		var file = WavFile.Read (Build (row)).File!;

		Assert.AreEqual (30720d / 22125, file.Properties.Duration.TotalSeconds, 0.001);
	}

	public sealed record BlockRow (string Codec, int Tag, int Bits, int Channels, string Shape, int BlockAlign)
	{
		public override string ToString () => $"{Codec}, {Channels} channels, {Shape} ({BlockAlign})";
	}

	// Every channel count the three block layouts take, with a block that is a whole number of rounds of the channels,
	// one byte longer, one unit (a data word, a byte, a packet) short of that, and shorter than its headers.
	public static IEnumerable<object[]> BlockRows ()
	{
		for (var channels = 1; channels <= 8; channels++) {
			foreach (var bits in new[] { 3, 4 }) {
				// 4 header bytes a channel and six rounds of 4-byte data words: 3-bit codes need words in threes.
				var aligned = 4 * channels + 6 * 4 * channels;
				yield return [new BlockRow ($"{bits}-bit ima", ImaAdpcm, bits, channels, "aligned", aligned)];
				yield return [new BlockRow ($"{bits}-bit ima", ImaAdpcm, bits, channels, "one byte over", aligned + 1)];
				yield return [new BlockRow ($"{bits}-bit ima", ImaAdpcm, bits, channels, "one data word short", aligned - 4)];
				yield return [new BlockRow ($"{bits}-bit ima", ImaAdpcm, bits, channels, "headers only", 4 * channels)];
				yield return [new BlockRow ($"{bits}-bit ima", ImaAdpcm, bits, channels, "under the headers", 4 * channels - 1)];
			}

			// 7 header bytes a channel and 10 bytes of codes a channel.
			yield return [new BlockRow ("ms adpcm", MsAdpcm, 4, channels, "aligned", 17 * channels)];
			yield return [new BlockRow ("ms adpcm", MsAdpcm, 4, channels, "one byte over", 17 * channels + 1)];
			yield return [new BlockRow ("ms adpcm", MsAdpcm, 4, channels, "one byte short", 17 * channels - 1)];
			yield return [new BlockRow ("ms adpcm", MsAdpcm, 4, channels, "headers only", 7 * channels)];
			yield return [new BlockRow ("ms adpcm", MsAdpcm, 4, channels, "under the headers", 7 * channels - 1)];

			// Two 65-byte packets a channel.
			yield return [new BlockRow ("gsm", Gsm, 0, channels, "aligned", 130 * channels)];
			yield return [new BlockRow ("gsm", Gsm, 0, channels, "one byte over", 130 * channels + 1)];
			yield return [new BlockRow ("gsm", Gsm, 0, channels, "one packet short", 130 * channels - 65)];
			yield return [new BlockRow ("gsm", Gsm, 0, channels, "one byte short", 130 * channels - 1)];
			yield return [new BlockRow ("gsm", Gsm, 0, channels, "under one packet a channel", 65 * channels - 1)];
		}
	}

	// The samples every channel has in the first bytes of a block, counted by dealing the bytes out in the order the
	// layouts give (Microsoft Multimedia Standards Update, 1994): not by the formula the library divides with.
	static long Dealt (int tag, int bits, int channels, int bytes)
	{
		var held = new long[channels];
		if (tag == ImaAdpcm) {
			// "DVI ADPCM", Block: a header word a channel (iSamp0: one sample), then data words, one for each channel in
			// turn. A channel's codes are the bits of its own words: 8 codes a word at 4 bits, 32 in three at 3.
			if (bytes < 4 * channels)
				return 0;
			for (var index = 0; index < bytes - 4 * channels; index++)
				held[index / 4 % channels] += 8;
			return held.Min () / bits + 1;
		}

		if (tag == MsAdpcm) {
			// "Microsoft ADPCM", Block Header and Data: 7 bytes a channel (iSamp1 and iSamp2: two samples), then "a bit
			// string parsed in groups of (wBitsPerSample * nChannels)": a 4-bit code for each channel in turn.
			if (bytes < 7 * channels)
				return 0;
			for (var code = 0; code < (bytes - 7 * channels) * 2; code++)
				held[code % channels]++;
			return held.Min () + 2;
		}

		// GSM 06.10: 160 samples in 260 bits, two frames to a 65-byte packet. No document orders the packets of more than
		// one channel; in any order a channel has 320 samples for each whole packet of its own.
		for (var packet = 0; packet < bytes / 65; packet++)
			held[packet % channels]++;
		return held.Min () * 320;
	}

	static long Dealt (BlockRow row) => Dealt (row.Tag, row.Bits, row.Channels, row.BlockAlign);

	static double SecondsOf (BlockRow row, int blocks, long fact)
	{
		// A byte rate of 1 times the bytes at a second each, which no count over 8000 Hz comes near.
		var file = WavFile.Read (TestBuilders.Riff.Form ("WAVE",
			TestBuilders.Riff.Chunk ("fmt ", TestBuilders.Wav.CompressedFmtPayload (row.Tag, row.Channels, 8000, 1, row.BlockAlign, row.Bits)),
			TestBuilders.Riff.Chunk ("fact", TestBuilders.Wav.FactPayload ((uint)fact)),
			TestBuilders.Riff.Chunk ("data", new byte[row.BlockAlign * blocks]))).File!;
		return file.Properties.Duration.TotalSeconds;
	}

	// The count is used up to what every channel holds in the blocks and no further, and past the blocks before the
	// last; any other count leaves the samples the blocks hold: so a block's capacity is the least channel's, whatever
	// nBlockAlign is.
	[TestMethod]
	[DynamicData (nameof (BlockRows))]
	public void Read_Wav_BlockHoldsWhatItsLeastChannelHolds (BlockRow row)
	{
		var capacity = Dealt (row);

		if (capacity == 0) {
			// No layout, so the byte rate's time.
			Assert.AreEqual (row.BlockAlign, SecondsOf (row, 1, 1), 0.000001, "a block that holds nothing");
			Assert.AreEqual (row.BlockAlign * 3, SecondsOf (row, 3, 1), 0.000001, "three blocks that hold nothing");
			return;
		}

		Assert.AreEqual (capacity / 8000d, SecondsOf (row, 1, capacity), 0.000001, "one block, full");
		Assert.AreEqual (capacity / 8000d, SecondsOf (row, 1, capacity + 1), 0.000001, "one block, one sample past");
		Assert.AreEqual (3 * capacity / 8000d, SecondsOf (row, 3, 3 * capacity), 0.000001, "three blocks, full");
		Assert.AreEqual (3 * capacity / 8000d, SecondsOf (row, 3, 3 * capacity + 1), 0.000001, "three blocks, one sample past");
		Assert.AreEqual ((2 * capacity + 1) / 8000d, SecondsOf (row, 3, 2 * capacity + 1), 0.000001, "one sample into the third block");
		Assert.AreEqual (3 * capacity / 8000d, SecondsOf (row, 3, 2 * capacity), 0.000001, "two blocks' samples in three");
		Assert.AreEqual (3 * capacity / 8000d, SecondsOf (row, 3, 0), 0.000001, "three blocks and no count");
	}

	// Capacities worked by hand from the layouts, for one block.
	// Stereo, 12 bytes: 8 of headers and one data word, the left's. The right has its header's sample only: 1.
	// Stereo, 20 bytes, 3 bits: 8 of headers, a word each, then the left's second. The right's 32 bits hold 10 codes: 11.
	// Three channels, 1024 bytes: 12 of headers, 253 words, 84 for the third: 84 x 8 + 1 = 673.
	// Mono, 1023 bytes: 4 of header, then 1019 bytes of 2 codes each: 2038 + 1 = 2039.
	// Five channels, 4 bits, 20 of headers and 11 words: the fifth has 2 of them: 16 + 1 = 17.
	// MS ADPCM, three channels, 31 bytes: 21 of headers, 10 bytes are 20 codes, 6 for each channel and 2 over: 6 + 2 = 8.
	// GSM, two channels, 259 bytes: 3 packets and 64 bytes, one packet for the second channel: 320.
	[TestMethod]
	[DataRow (ImaAdpcm, 4, 2, 12, 1)]
	[DataRow (ImaAdpcm, 3, 2, 20, 11)]
	[DataRow (ImaAdpcm, 4, 3, 1024, 673)]
	[DataRow (ImaAdpcm, 4, 1, 1023, 2039)]
	[DataRow (ImaAdpcm, 4, 5, 64, 17)]
	[DataRow (ImaAdpcm, 4, 1, 1024, 2041)]
	[DataRow (ImaAdpcm, 4, 2, 1024, 1017)]
	[DataRow (ImaAdpcm, 3, 1, 1024, 2721)]
	[DataRow (MsAdpcm, 4, 1, 1024, 2036)]
	[DataRow (MsAdpcm, 4, 2, 1024, 1012)]
	[DataRow (MsAdpcm, 4, 3, 31, 8)]
	[DataRow (Gsm, 0, 1, 65, 320)]
	[DataRow (Gsm, 0, 2, 259, 320)]
	public void Read_Wav_BlockCapacity_ByHand (int tag, int bits, int channels, int blockAlign, int capacity)
	{
		var row = new BlockRow ("by hand", tag, bits, channels, "one block", blockAlign);

		Assert.AreEqual (capacity, Dealt (row), "the dealt count is the hand count");
		Assert.AreEqual (capacity / 8000d, SecondsOf (row, 1, capacity), 0.000001);
		Assert.AreEqual (capacity / 8000d, SecondsOf (row, 1, capacity + 1), 0.000001);
	}

	public sealed record Layout (string Codec, int Tag, int Bits, int Channels, int BlockAlign)
	{
		public override string ToString () => $"{Codec}, {Channels} channels, block of {BlockAlign}";
	}

	// The headers and three rounds of data words, 3 bytes of codes a channel, a packet a channel; and a byte more.
	public static IEnumerable<object[]> Layouts () =>
		from channels in Enumerable.Range (1, 8)
		from layout in new[] {
			new Layout ("4-bit ima", ImaAdpcm, 4, channels, 16 * channels),
			new Layout ("3-bit ima", ImaAdpcm, 3, channels, 16 * channels),
			new Layout ("ms adpcm", MsAdpcm, 4, channels, 10 * channels),
			new Layout ("gsm", Gsm, 0, channels, 65 * channels),
		}
		from over in Enumerable.Range (0, 2)
		select new object[] { layout with { BlockAlign = layout.BlockAlign + over } };

	static BinaryData Fmt (Layout layout, int byteRate) => new (TestBuilders.Wav.CompressedFmtPayload (
		layout.Tag, layout.Channels, 48000, (uint)byteRate, layout.BlockAlign, layout.Bits));

	// The rule over every length from no byte to three blocks, a byte at a time, and every count from 0 to a block past
	// what the bytes hold. The counts that stand are those the bytes hold with less than a block's samples to spare;
	// that is asserted as its consequences too, so that a wrong statement of the rule here would still fail:
	// one run of counts, no longer than a block's samples, neither end of which moves down when a byte is added.
	[TestMethod]
	[DynamicData (nameof (Layouts))]
	public void FactCountStands_CountsAreOneRunThatOnlyMovesUp (Layout layout)
	{
		long perBlock = Dealt (layout.Tag, layout.Bits, layout.Channels, layout.BlockAlign);
		var fmt = Fmt (layout, 1);
		long previousLow = 0, previousHigh = 0;
		var stood = 0;
		for (var bytes = 0; bytes <= 3 * layout.BlockAlign; bytes++) {
			var held = Held (layout, perBlock, bytes);
			long low = 0, high = 0, stands = 0;
			for (long count = 0; count <= held + perBlock; count++) {
				if (!WavAudioPropertiesParser.FactCountStands (fmt, bytes, bytes, (uint)count))
					continue;
				low = low == 0 ? count : low;
				high = count;
				stands++;
			}

			Assert.AreEqual (high == 0 ? 0 : high - low + 1, stands, $"{bytes} bytes: one run, {low} to {high}");
			Assert.IsTrue (stands <= perBlock, $"{bytes} bytes: {stands} counts, a block holds {perBlock}");
			Assert.IsTrue (low >= previousLow && high >= previousHigh, $"{bytes} bytes: {low} to {high} after {previousLow} to {previousHigh}");
			Assert.AreEqual (held, high, $"{bytes} bytes: the most is what they hold");
			Assert.AreEqual (held == 0 ? 0 : Math.Max (1, held - perBlock + 1), low, $"{bytes} bytes: the least leaves less than a block");
			(previousLow, previousHigh) = (low, high);
			stood += stands > 0 ? 1 : 0;
		}

		Assert.IsTrue (stood > layout.BlockAlign, "the counts stand at most lengths");
	}

	// The same lengths and counts through the timing, one count at a time as bytes are added. The count times the stream
	// from the byte that completes its last sample for every channel to the one before the byte that completes a whole
	// block's samples past it, and the samples the bytes hold do everywhere else, to the tick; before the first of them
	// the byte rate does. From the first sample on no byte shortens the time. A byte adds at most the samples it
	// completes, and where the count stops standing the padding it left out, which is less than a block. The bit rate is
	// the layout's at every length and for every count.
	[TestMethod]
	[DynamicData (nameof (Layouts))]
	public void Parse_AsBytesAreAdded_SwitchesTimingOnlyWhereTheCountIsReachedAndABlockPastIt (Layout layout)
	{
		long perBlock = Dealt (layout.Tag, layout.Bits, layout.Channels, layout.BlockAlign);
		var byteRate = (int)(48000L * layout.BlockAlign / perBlock);
		var fmt = Fmt (layout, byteRate);
		var held = Enumerable.Range (0, 3 * layout.BlockAlign + 1).Select (bytes => Held (layout, perBlock, bytes)).ToArray ();
		var kbps = byteRate * 8 / 1000;
		for (long count = 0; count <= held[^1] + perBlock; count++) {
			var reached = count == 0 ? -1 : Array.FindIndex (held, samples => samples >= count);
			var past = Array.FindIndex (held, samples => samples >= count + perBlock);
			long previous = 0;
			for (var bytes = 0; bytes < held.Length; bytes++) {
				var properties = WavAudioPropertiesParser.Parse (fmt, bytes, bytes, (uint)count)!.Value;
				var ticks = properties.Duration.Ticks;
				var counted = reached >= 0 && bytes >= reached && (past < 0 || bytes < past);
				var samples = counted ? count : held[bytes];

				if (ticks != (samples > 0 ? samples * TimeSpan.TicksPerSecond / 48000 : bytes * TimeSpan.TicksPerSecond / byteRate))
					Assert.Fail ($"count {count}, {bytes} bytes: {ticks} ticks, timed by {samples} samples");
				if (properties.Bitrate != kbps)
					Assert.Fail ($"count {count}, {bytes} bytes: {properties.Bitrate} kbps, the layout's {kbps}");
				if (bytes > 0 && held[bytes - 1] > 0) {
					var most = held[bytes] - held[bytes - 1] + (bytes == past ? perBlock - 1 : 0);
					// A tick more: each time is cut to one.
					if (ticks < previous || ticks - previous > most * TimeSpan.TicksPerSecond / 48000 + 1)
						Assert.Fail ($"count {count}: {previous} ticks at {bytes - 1} bytes, {ticks} at {bytes}");
				}

				previous = ticks;
			}
		}
	}

	// A header that misstates the byte rate, or states none, at three sample rates: 1, one either side of the true rate,
	// from a quarter to 100 times it, the most the field holds and the 1625 ffmpeg states for GSM at every sample rate.
	// The bit rate is the layout's for each, at every length and for a count that stands or does not; it is what the
	// bytes over the samples they hold measure in whole blocks, and in any length the time it gives the bytes is within
	// one block of the time of those samples; and it is the header's where the header is true, cut to whole bytes a second.
	[TestMethod]
	[DynamicData (nameof (Layouts))]
	public void Parse_AnyByteRate_BitrateIsTheLayouts (Layout layout)
	{
		long perBlock = Dealt (layout.Tag, layout.Bits, layout.Channels, layout.BlockAlign);
		foreach (long sampleRate in new[] { 8000, 44100, 48000 }) {
			var trueRate = sampleRate * layout.BlockAlign / perBlock;
			var kbps = (int)(layout.BlockAlign * 8 * sampleRate / perBlock / 1000);
			Assert.AreEqual (kbps, trueRate * 8 / 1000, "a true header gives the same");
			foreach (var byteRate in new[] { 0, 1, 1625, trueRate / 4, trueRate - 1, trueRate, trueRate + 1, trueRate * 4, trueRate * 100, uint.MaxValue }) {
				var fmt = new BinaryData (TestBuilders.Wav.CompressedFmtPayload (
					layout.Tag, layout.Channels, (uint)sampleRate, (uint)byteRate, layout.BlockAlign, layout.Bits));
				for (var bytes = 0; bytes <= 3 * layout.BlockAlign; bytes++) {
					var held = Held (layout, perBlock, bytes);
					if (bytes > 0 && bytes % layout.BlockAlign == 0 && kbps != bytes * 8L * sampleRate / held / 1000)
						Assert.Fail ($"{bytes} bytes of {held} samples do not measure {kbps} kbps");
					// bytes / (blockAlign x sampleRate / perBlock) - held / sampleRate, times sampleRate x blockAlign.
					if (held > 0 && Math.Abs (bytes * perBlock - held * layout.BlockAlign) >= perBlock * layout.BlockAlign)
						Assert.Fail ($"{bytes} bytes: the layout's rate is a block or more from {held} samples");
					foreach (var count in new[] { 0, 1, held - perBlock, held - perBlock + 1, held - perBlock / 2, held, held + 1, uint.MaxValue }) {
						if (count < 0)
							continue;
						var properties = WavAudioPropertiesParser.Parse (fmt, bytes, bytes, (uint)count)!.Value;
						if (properties.Bitrate != kbps)
							Assert.Fail ($"{sampleRate} Hz, {byteRate} B/s, {bytes} bytes, count {count}: {properties.Bitrate} kbps, not {kbps}");
						var stands = count > 0 && count <= held && held - count < perBlock;
						if (held > 0 && properties.Duration.Ticks != (stands ? count : held) * TimeSpan.TicksPerSecond / sampleRate)
							Assert.Fail ($"{sampleRate} Hz, {byteRate} B/s, {bytes} bytes, count {count}: {properties.Duration}");
					}
				}
			}
		}
	}

	// A format with no block layout, over every extreme of its fields: a byte rate the header states is the bit rate,
	// whatever the block align, the bytes and the count; where it states none, the bytes over the count's time are,
	// worked out here in whole numbers of any size.
	[TestMethod]
	public void Parse_NoLayout_ByteRateIsTheStatedOneOrElseMeasured ()
	{
		int kept = 0, measured = 0;
		foreach (long sampleRate in new long[] { 1, 8000, 44100, int.MaxValue })
			foreach (long align in new long[] { 0, 1, 2, 417, 1152, 65535 })
				foreach (long bytes in new long[] { 1, 2, 100, 416, 417, 1152, 1153, 50_000, uint.MaxValue })
					foreach (long count in new long[] { 1, 2, 100, 1152, 44100, uint.MaxValue }) {
						var there = (System.Numerics.BigInteger)bytes * sampleRate;
						var own = there / count;
						var rates = new[] { 0, 1, 125, own / 100, own / 2, own - 1, own, own + 1, own * 2, own * 100, uint.MaxValue };
						foreach (var rate in rates.Where (rate => rate >= 0 && rate <= uint.MaxValue).Distinct ()) {
							var fmt = new BinaryData (TestBuilders.Wav.CompressedFmtPayload (Mp3, 1, (uint)sampleRate, (uint)rate, (int)align, 0));

							var actual = WavAudioPropertiesParser.Parse (fmt, bytes, bytes, (uint)count)!.Value.Bitrate;

							var keeps = rate > 0;
							var bits = keeps ? rate * 8 : there * 8 / count;
							var expected = bits / 1000 <= int.MaxValue ? (int)(bits / 1000) : 0;
							Assert.AreEqual (expected, actual, $"{sampleRate} Hz, align {align}, {bytes} bytes, count {count}, {rate} B/s");
							_ = keeps ? kept++ : measured++;
						}
					}

		Assert.IsTrue (kept > 1000 && measured > 1000, $"{kept} kept, {measured} measured");
	}

	// The one place a bit rate moves: a format with no block layout and no byte rate, where its count does not stand for
	// one missing byte, has none. A stated byte rate and a block format's do not move.
	[TestMethod]
	public void Read_Wav_BytesMissing_BitrateMovesOnlyWithNoLayoutAndNoByteRate ()
	{
		var g722 = new FactRow ("g722", G722, 1, 16000, 32000, 1, 4, 10400, 20800, 1.3, 256);
		var unstated = g722 with { ByteRate = 0 };
		var gsm = new FactRow ("gsm", Gsm, 1, 44100, 1625, 65, 0, 9100, 44500, 1.0, 71);

		Assert.AreEqual (256, WavFile.Read (Build (g722)).File!.Properties.Bitrate);
		Assert.AreEqual (256, WavFile.Read (Build (g722 with { DeclaredData = 10401 })).File!.Properties.Bitrate);
		// 10400 bytes over 1.3 s.
		Assert.AreEqual (64, WavFile.Read (Build (unstated)).File!.Properties.Bitrate);
		Assert.AreEqual (0, WavFile.Read (Build (unstated with { DeclaredData = 10401 })).File!.Properties.Bitrate);
		Assert.AreEqual (71, WavFile.Read (Build (gsm)).File!.Properties.Bitrate);
		var cut = WavFile.Read (Build (gsm with { DataBytes = 9098, DeclaredData = 9100 })).File!.Properties;
		Assert.AreEqual (71, cut.Bitrate);
		// 139 packets are 44480 samples, 20 fewer than the count.
		Assert.AreEqual (44480d / 44100, cut.Duration.TotalSeconds, 0.000001);
	}

	// Sizes only a caller of Parse can give: no overflow, and no time where TimeSpan holds none.
	[TestMethod]
	[DataRow (long.MaxValue)]
	[DataRow (long.MaxValue / 8)]
	[DataRow (long.MaxValue / 8 + 1)]
	[DataRow (0L)]
	[DataRow (-1L)]
	[DataRow (long.MinValue)]
	public void Parse_AnySize_IsNeverNegative (long bytes)
	{
		foreach (var tag in new[] { Pcm, MsAdpcm, ImaAdpcm, Gsm, Mp3 }) {
			foreach (var byteRate in new[] { 0u, 1u, 1625u, uint.MaxValue }) {
				var fmt = new BinaryData (TestBuilders.Wav.CompressedFmtPayload (tag, 1, 44100, byteRate, 65, 4));

				var duration = WavAudioPropertiesParser.Parse (fmt, bytes)!.Value.Duration;

				Assert.IsTrue (duration >= TimeSpan.Zero, $"tag {tag}, {byteRate} B/s: {duration}");
				if (bytes <= 0)
					Assert.AreEqual (TimeSpan.Zero, duration, $"tag {tag}, {byteRate} B/s");
			}
		}
	}

	static long Held (Layout layout, long perBlock, int bytes) =>
		bytes / layout.BlockAlign * perBlock + Dealt (layout.Tag, layout.Bits, layout.Channels, bytes % layout.BlockAlign);

	// No channels: nothing to divide a block among, and no properties.
	[TestMethod]
	[DataRow (MsAdpcm)]
	[DataRow (ImaAdpcm)]
	[DataRow (Gsm)]
	[DataRow (Mp3)]
	public void Read_Wav_NoChannels_HasNoProperties (int tag)
	{
		var result = WavFile.Read (Build (Ima with { Tag = tag, Channels = 0 }));

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (TimeSpan.Zero, result.File!.Properties.Duration);
	}

	// An fmt chunk under its 16 bytes gives no properties, whatever fact and data lie beside it.
	[TestMethod]
	[DataRow (0)]
	[DataRow (1)]
	[DataRow (3)]
	[DataRow (13)]
	[DataRow (15)]
	public void Read_Wav_FmtUnder16Bytes_HasNoProperties (int length)
	{
		foreach (var tag in new[] { MsAdpcm, ImaAdpcm, Gsm, Mp3 }) {
			var result = WavFile.Read (TestBuilders.Riff.Form ("WAVE",
				TestBuilders.Riff.Chunk ("fmt ", Fmt (Ima with { Tag = tag }).AsSpan (0, length)),
				TestBuilders.Riff.Chunk ("fact", TestBuilders.Wav.FactPayload (2041)),
				TestBuilders.Riff.Chunk ("data", new byte[1024])));

			Assert.IsTrue (result.IsSuccess, result.Error);
			Assert.AreEqual (TimeSpan.Zero, result.File!.Properties.Duration, $"tag {tag}");
			Assert.AreEqual (0, result.File.Properties.SampleRate, $"tag {tag}");
		}
	}

	public static IEnumerable<object[]> HostileRows () => [
		[Ima with { DataBytes = 2100, BlockAlign = 1024, Fact = 2100 }],
		[ImaStereo with { DataBytes = 2100, Fact = 1020 }],
		[Ms with { DataBytes = 2100, Fact = 2040 }],
		[GsmRow with { DataBytes = 200, Fact = 700 }],
		[GsmRow with { Name = "gsm, extensible", Tag = Extensible, SubFormat = Gsm, DataBytes = 200, Fact = 700 }],
	];

	// Every prefix and every byte changed, through the bytes and through a stream that leaves the sound on it: the fmt
	// and fact fields are any value, and the data chunk any length.
	[TestMethod]
	[DynamicData (nameof (HostileRows))]
	public void Read_Wav_HostileBlocks_NeverThrows (FactRow row)
	{
		var valid = Build (row);
		var headers = valid.Length - row.DataBytes;

		// Each of these fails, naming the inputs, when a read throws.
		Hostile.EveryTruncation (valid, data => WavFile.Read (data));
		Hostile.ByteFlips (valid, data => WavFile.Read (data), length: headers);
		Hostile.EveryTruncation (valid, data => MediaFile.Read (new MemoryStream (data), "a.wav"));
		Hostile.ByteFlips (valid, data => MediaFile.Read (new MemoryStream (data), "a.wav"), length: headers);
	}

	[TestMethod]
	public void Read_Wav_HostileFact_NeverThrows ()
	{
		var valid = Build (Ima with { DataBytes = 64, Fact = 100 });

		Hostile.EveryTruncation (valid, data => WavFile.Read (data));
		Hostile.ByteFlips (valid.AsSpan (0, valid.Length - 64).ToArray (), data => WavFile.Read (data));
		Hostile.EveryTruncation (valid, data => MediaFile.Read (new MemoryStream (data), "a.wav"));
		Hostile.ByteFlips (valid, data => MediaFile.Read (new MemoryStream (data), "a.wav"));
	}
}
