// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;

namespace TagLibSharp2.Riff;

/// <summary>
/// SubFormat types for WAVEFORMATEXTENSIBLE.
/// </summary>
public enum WavSubFormat
{
	/// <summary>Unknown or unrecognized sub-format.</summary>
	Unknown = 0,
	/// <summary>PCM (uncompressed) audio.</summary>
	Pcm = 1,
	/// <summary>IEEE floating-point audio.</summary>
	IeeeFloat = 3,
	/// <summary>A-law compressed audio.</summary>
	ALaw = 6,
	/// <summary>mu-law compressed audio.</summary>
	MuLaw = 7
}

/// <summary>
/// Speaker position flags for WAVEFORMATEXTENSIBLE dwChannelMask.
/// </summary>
public static class WavChannelMask
{
	/// <summary>Front left speaker.</summary>
	public const uint FrontLeft = 0x1;
	/// <summary>Front right speaker.</summary>
	public const uint FrontRight = 0x2;
	/// <summary>Front center speaker.</summary>
	public const uint FrontCenter = 0x4;
	/// <summary>Low frequency effects (subwoofer).</summary>
	public const uint LowFrequency = 0x8;
	/// <summary>Back left speaker.</summary>
	public const uint BackLeft = 0x10;
	/// <summary>Back right speaker.</summary>
	public const uint BackRight = 0x20;
	/// <summary>Front left of center speaker.</summary>
	public const uint FrontLeftOfCenter = 0x40;
	/// <summary>Front right of center speaker.</summary>
	public const uint FrontRightOfCenter = 0x80;
	/// <summary>Back center speaker.</summary>
	public const uint BackCenter = 0x100;
	/// <summary>Side left speaker.</summary>
	public const uint SideLeft = 0x200;
	/// <summary>Side right speaker.</summary>
	public const uint SideRight = 0x400;
	/// <summary>Top center speaker.</summary>
	public const uint TopCenter = 0x800;
	/// <summary>Top front left speaker.</summary>
	public const uint TopFrontLeft = 0x1000;
	/// <summary>Top front center speaker.</summary>
	public const uint TopFrontCenter = 0x2000;
	/// <summary>Top front right speaker.</summary>
	public const uint TopFrontRight = 0x4000;
	/// <summary>Top back left speaker.</summary>
	public const uint TopBackLeft = 0x8000;
	/// <summary>Top back center speaker.</summary>
	public const uint TopBackCenter = 0x10000;
	/// <summary>Top back right speaker.</summary>
	public const uint TopBackRight = 0x20000;
}

/// <summary>
/// Extended audio properties from WAVEFORMATEXTENSIBLE fmt chunk.
/// </summary>
public readonly struct WavExtendedProperties : IEquatable<WavExtendedProperties>
{
	/// <summary>Number of channels.</summary>
	public int Channels { get; }
	/// <summary>Sample rate in Hz.</summary>
	public int SampleRate { get; }
	/// <summary>Bits per sample (container size).</summary>
	public int BitsPerSample { get; }
	/// <summary>Valid bits of precision in the signal.</summary>
	public int ValidBitsPerSample { get; }
	/// <summary>Speaker position bitmask.</summary>
	public uint ChannelMask { get; }
	/// <summary>The actual audio sub-format.</summary>
	public WavSubFormat SubFormat { get; }

	/// <summary>
	/// Creates a new WavExtendedProperties instance.
	/// </summary>
	public WavExtendedProperties (
		int channels,
		int sampleRate,
		int bitsPerSample,
		int validBitsPerSample,
		uint channelMask,
		WavSubFormat subFormat)
	{
		Channels = channels;
		SampleRate = sampleRate;
		BitsPerSample = bitsPerSample;
		ValidBitsPerSample = validBitsPerSample;
		ChannelMask = channelMask;
		SubFormat = subFormat;
	}

	/// <inheritdoc />
	public bool Equals (WavExtendedProperties other) =>
		Channels == other.Channels &&
		SampleRate == other.SampleRate &&
		BitsPerSample == other.BitsPerSample &&
		ValidBitsPerSample == other.ValidBitsPerSample &&
		ChannelMask == other.ChannelMask &&
		SubFormat == other.SubFormat;

	/// <inheritdoc />
	public override bool Equals (object? obj) =>
		obj is WavExtendedProperties other && Equals (other);

	/// <inheritdoc />
	public override int GetHashCode () =>
		HashCode.Combine (Channels, SampleRate, BitsPerSample, ValidBitsPerSample, ChannelMask, SubFormat);

	/// <summary>Determines whether two instances are equal.</summary>
	public static bool operator == (WavExtendedProperties left, WavExtendedProperties right) =>
		left.Equals (right);

	/// <summary>Determines whether two instances are not equal.</summary>
	public static bool operator != (WavExtendedProperties left, WavExtendedProperties right) =>
		!left.Equals (right);
}

/// <summary>
/// Parses audio properties from a WAV file's fmt chunk.
/// </summary>
/// <remarks>
/// WAV fmt chunk structure (PCM format, 16 bytes minimum):
/// - Bytes 0-1:   Audio format (1=PCM, 3=IEEE float, etc.)
/// - Bytes 2-3:   Number of channels
/// - Bytes 4-7:   Sample rate (Hz)
/// - Bytes 8-11:  Byte rate (sample rate * channels * bits/8)
/// - Bytes 12-13: Block align (channels * bits/8)
/// - Bytes 14-15: Bits per sample
///
/// Extended format (18+ bytes):
/// - Bytes 16-17: Extension size
/// - Bytes 18+:   Format-specific extension data
/// </remarks>
public static class WavAudioPropertiesParser
{
	/// <summary>
	/// Audio format code for PCM (uncompressed).
	/// </summary>
	public const ushort FormatPcm = 1;

	/// <summary>
	/// Audio format code for IEEE float.
	/// </summary>
	public const ushort FormatIeeeFloat = 3;

	/// <summary>
	/// Audio format code for extensible format.
	/// </summary>
	public const ushort FormatExtensible = 0xFFFE;

	const ushort FormatMsAdpcm = 2;
	const ushort FormatALaw = 6;
	const ushort FormatMuLaw = 7;
	const ushort FormatImaAdpcm = 0x11;
	const ushort FormatGsm610 = 0x31;
	const int GsmPacketBytes = 65;
	const int GsmPacketSamples = 320;

	/// <summary>
	/// Gets a human-readable description of the audio format code.
	/// </summary>
	public static string GetFormatDescription (ushort formatCode) => formatCode switch {
		FormatPcm => "PCM",
		FormatIeeeFloat => "IEEE Float",
		FormatExtensible => "Extensible",
		6 => "A-Law",
		7 => "mu-Law",
		_ => $"WAV ({formatCode})"
	};

	/// <summary>
	/// Parses audio properties from a fmt chunk and optional data chunk size. The duration and bit rate of MS ADPCM, IMA
	/// ADPCM and GSM 6.10 are those of the blocks nBlockAlign lays out; every other format's are those the header's byte
	/// rate gives. A <see cref="WavFile"/> read also takes a compressed stream's fact chunk.
	/// </summary>
	/// <param name="fmtData">The fmt chunk data (excluding chunk header).</param>
	/// <param name="dataChunkSize">The size of the data chunk, or -1 if unknown.</param>
	/// <returns>The parsed audio properties, or null if invalid.</returns>
	public static AudioProperties? Parse (BinaryData fmtData, long dataChunkSize = -1) =>
		Parse (fmtData, dataChunkSize, dataChunkSize, factSamples: 0);

	/// <summary>
	/// <see cref="Parse(BinaryData, long)"/> of the <paramref name="dataBytes"/> of the data chunk that are there, with
	/// the size its header declares and the sample count of the file's <c>fact</c> chunk (0 when there is none), which
	/// the RIFF specification gives as the length of a compressed stream, where the byte rate is only an average. The
	/// count times the stream when <see cref="FactCountStands"/> says it stands. Of several fact chunks the first that
	/// states a non-zero count is taken; a later one is not tried when that one does not stand.
	/// </summary>
	/// <remarks>
	/// <para>
	/// A format with a block layout (<see cref="LayoutSamples"/>) is timed by its blocks. The bit rate is a whole
	/// block's bytes over a whole block's samples, nBlockAlign x 8 x sample rate / samples per block: the fmt chunk alone
	/// gives it, so no count of samples or bytes changes it. The duration is that of the count when it stands, and else
	/// of the samples the bytes there hold, which are less than a block more than a count that stands. The header's byte rate, which some writers
	/// get wrong (ffmpeg 9.1 states 1625 for GSM 6.10 at every sample rate), times only bytes that hold no sample.
	/// </para>
	/// <para>
	/// For any other format the byte rate gives the bit rate, and the duration where no count stands. A count that
	/// stands can show the byte rate to be wrong (<see cref="ByteRateAgrees"/>); the bit rate is then the bytes over the
	/// count's time. Nothing else in the file states a rate, so between such a file and one whose count does not stand,
	/// one byte shorter, the bit rate differs by as much as the header is wrong.
	/// </para>
	/// </remarks>
	internal static AudioProperties? Parse (BinaryData fmtData, long dataBytes, long declaredBytes, uint factSamples)
	{
		if (fmtData.Length < 16)
			return null;

		var formatCode = fmtData.ToUInt16LE (0);
		var channels = fmtData.ToUInt16LE (2);
		var sampleRate = Rates.SampleRate (fmtData.ToUInt32LE (4));
		var byteRate = fmtData.ToUInt32LE (8);
		var blockAlign = fmtData.ToUInt16LE (12);
		var bitsPerSample = fmtData.ToUInt16LE (14);

		// Validate basic sanity
		if (channels == 0 || sampleRate == 0)
			return null;

		var held = LayoutSamples (fmtData, FormatTag (fmtData), dataBytes, out var samplesPerBlock);
		var counted = FactCountStands (fmtData, dataBytes, declaredBytes, factSamples);

		// Calculate duration if we know the data size
		var duration = counted ? Durations.FromCount (factSamples, sampleRate)
			: held > 0 ? Durations.FromCount (held, sampleRate)
			: Durations.FromCount (dataBytes, byteRate);

		// Calculate bitrate in kbps
		var bitrate = samplesPerBlock > 0 ? Kbps (blockAlign, samplesPerBlock, sampleRate)
			: counted && !ByteRateAgrees (byteRate, blockAlign, dataBytes, factSamples, sampleRate) ? Kbps (dataBytes, factSamples, sampleRate)
			: Rates.Kbps (byteRate * 8L);

		var codec = GetFormatDescription (formatCode);

		return new AudioProperties (
			duration,
			bitrate,
			sampleRate,
			bitsPerSample,
			channels,
			codec);
	}

	/// <summary>
	/// The bit rate of <paramref name="bytes"/> that hold <paramref name="samples"/>, cut to whole kbps as
	/// <see cref="Rates.Kbps(long)"/> cuts the header's byte rate: bytes x 8 x rate / samples / 1000. The byte rate a
	/// writer cut to whole bytes a second gives the same number, as a kbps is a whole 125 bytes a second.
	/// </summary>
	/// <remarks>
	/// Nothing overflows: a block is at most 65,535 bytes and a data chunk 4,294,967,295, and a sample rate at most
	/// 2,147,483,647, whose product is under <see cref="long.MaxValue"/>.
	/// </remarks>
	static int Kbps (long bytes, long samples, int sampleRate) =>
		Rates.Count ((ulong)(bytes * sampleRate / (125 * samples)));

	/// <summary>
	/// Whether the header's byte rate can be that of <paramref name="bytes"/> that play for the count's time, in a
	/// format whose block layout is not known.
	/// </summary>
	/// <remarks>
	/// Let H = count x byte rate / sample rate, the bytes the header gives the count's time, and B the bytes there. The
	/// byte rate is kept when |H - B| / min (H, B) is at most min (nBlockAlign, B) / B. So the header is one block too
	/// high at the most, when H is the larger: H - B is at most a block's bytes. And it is one block too low at the
	/// most, when B is: the time B takes at the header's rate is at most a block's time over the count's, a block's time
	/// being its share of the count's. The bound never depends on the byte rate it judges. "A block" is nBlockAlign as
	/// the header declares it, and at most the bytes there: so neither rate is kept past twice the other, however short
	/// the stream or large the block align. A block align of 0 or 1 (which MPEG audio may state) allows no
	/// deviation or one byte's, and a byte rate of 0 is never kept.
	/// Both sides are multiplied by B, the sample rate and min (H, B); the largest product, of three 32-bit fields, is
	/// under 2^96, which a decimal holds exactly.
	/// </remarks>
	static bool ByteRateAgrees (uint byteRate, ushort blockAlign, long bytes, uint samples, int sampleRate)
	{
		var stated = (decimal)samples * byteRate;
		var actual = (decimal)bytes * sampleRate;
		return Math.Abs (stated - actual) * bytes <= Math.Min (blockAlign, bytes) * Math.Min (stated, actual);
	}

	/// <summary>
	/// The size a data chunk's header states when it states none: 0xFFFFFFFF, which a streaming writer leaves.
	/// </summary>
	internal const uint NoDeclaredSize = uint.MaxValue;

	/// <summary>
	/// Whether a fact chunk's sample count is the length of the stream in <paramref name="dataBytes"/> bytes of a data
	/// chunk whose header declares <paramref name="declaredBytes"/>. The fmt chunk has its 16 bytes and a channel:
	/// <see cref="Parse(BinaryData, long, long, uint)"/> asks this only once it has checked them.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The count stands when the bytes there can be the whole of the stream it measures. A count of 0, or one beside
	/// no bytes, states nothing. PCM, IEEE float, A-law and mu-law hold one fixed-size frame per sample, so their
	/// bytes time them and no count stands. Any other format tag is compressed (an extensible fmt that names no
	/// sub-format tag could be either, and is left to its bytes).
	/// </para>
	/// <para>
	/// For MS ADPCM, IMA ADPCM and GSM 6.10, plain or as an extensible sub-format, the block layout says what the bytes
	/// hold (<see cref="LayoutSamples"/>). The count stands when they hold every sample it counts and fewer than one
	/// whole block's samples more: a writer fills up the last block (ffmpeg 9.1 does for all three), so what the bytes
	/// hold past the count is padding, and padding is less than a block. So the counts that stand beside the same bytes
	/// are one run of at most a block's samples, and with more bytes neither end of the run moves down. A given count
	/// starts to stand at the byte that completes its last sample for every channel, and stops at the byte that completes
	/// a whole block's samples past it.
	/// The declared size plays no part: a size field that is larger than the bytes there neither adds samples to them
	/// nor takes any away, and the same bytes give the same answer under any size field.
	/// </para>
	/// <para>
	/// For every other compressed format nothing in the header says what a byte holds, so the count is the file's own
	/// claim for the whole stream, believed even against the byte rate, which the specification gives for buffer
	/// estimation and which some writers get wrong. It stands only when no declared byte is missing: any byte of a
	/// compressed stream may code samples, so with one missing the count is of more than is there, and by how much
	/// nothing says. A declared size of <see cref="NoDeclaredSize"/> states no length to fall short of.
	/// </para>
	/// </remarks>
	internal static bool FactCountStands (BinaryData fmtData, long dataBytes, long declaredBytes, uint factSamples)
	{
		if (dataBytes <= 0 || factSamples == 0)
			return false;

		var tag = FormatTag (fmtData);
		return tag switch {
			FormatPcm or FormatIeeeFloat or FormatALaw or FormatMuLaw or FormatExtensible => false,
			FormatMsAdpcm or FormatImaAdpcm or FormatGsm610 =>
				LayoutSamples (fmtData, tag, dataBytes, out var perBlock) is var held && factSamples <= held && held - factSamples < perBlock,
			_ => declaredBytes == NoDeclaredSize || dataBytes >= declaredBytes,
		};
	}

	// The format tag, or an extensible fmt's sub-format tag where it names one. The fmt has its 16 bytes.
	static ushort FormatTag (BinaryData fmtData)
	{
		var formatCode = fmtData.ToUInt16LE (0);
		return formatCode == FormatExtensible && NamesSubFormat (fmtData) ? fmtData.ToUInt16LE (24) : formatCode;
	}

	// A wave format tag's SubFormat GUID is {tag}-0000-0010-8000-00AA00389B71 (Microsoft KSMedia.h,
	// DEFINE_WAVEFORMATEX_GUID): these are the bytes after the tag.
	static ReadOnlySpan<byte> SubFormatTail => [0, 0, 0, 0, 0x10, 0, 0x80, 0, 0, 0xAA, 0, 0x38, 0x9B, 0x71];

	// Whether an extensible fmt is whole (cbSize of 22 or more, all of it in the chunk) and its SubFormat GUID is a wave
	// format tag's. The lengths the fmt chunk's readers use: 16 bytes for the WAVEFORMAT fields, and these.
	static bool NamesSubFormat (BinaryData fmtData) =>
		fmtData.Length >= 40 && fmtData.ToUInt16LE (16) is var extension and >= 22 && 18 + extension <= fmtData.Length
			&& fmtData.Span.Slice (26, 14).SequenceEqual (SubFormatTail);

	/// <summary>
	/// The samples every channel has in <paramref name="dataBytes"/> bytes of MS ADPCM, IMA ADPCM or GSM 6.10, and in
	/// one whole block of it. Both are 0 where no layout says: for any other format, an IMA width that is not 3 or 4
	/// bits, and a block that holds no sample.
	/// </summary>
	/// <remarks>
	/// No stated wSamplesPerBlock is read: <see cref="BlockSamples"/> counts what the layout holds, in every whole block
	/// and in what is there of one cut short after them, or of the only one. The documents know whole blocks only;
	/// ffmpeg 9.1, run as a black box on mono files, decodes that many samples from a block cut short after any byte of
	/// MS ADPCM, after a whole data word of IMA ADPCM and after a whole GSM packet.
	/// </remarks>
	static long LayoutSamples (BinaryData fmtData, int tag, long dataBytes, out long samplesPerBlock)
	{
		long channels = fmtData.ToUInt16LE (2);
		long blockAlign = fmtData.ToUInt16LE (12);
		long bits = tag == FormatImaAdpcm ? fmtData.ToUInt16LE (14) : 4;
		// DVI ADPCM defines no other width, so no layout says what such a block holds.
		samplesPerBlock = tag is FormatMsAdpcm or FormatImaAdpcm or FormatGsm610 && bits is (3 or 4)
			? BlockSamples (tag, blockAlign, channels, bits)
			: 0;
		// A block too small for its own header, or for one GSM packet a channel, holds nothing. A size only a caller of
		// the public Parse can give, whose samples would overflow (a byte holds fewer than 8), is left to the byte rate.
		if (samplesPerBlock == 0 || dataBytes is <= 0 or > long.MaxValue / 8)
			return 0;

		return dataBytes / blockAlign * samplesPerBlock + BlockSamples (tag, dataBytes % blockAlign, channels, bits);
	}

	/// <summary>
	/// The samples every channel has in the first <paramref name="bytes"/> bytes of a block: a whole block's
	/// nBlockAlign, or what is there of one cut short. It is the count of the channel that has the fewest, for any
	/// channel count and any size, not only the sizes the layouts allow.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Microsoft Multimedia Standards Update, New Multimedia Data Types and Data Techniques (revision 3.0, 1994).
	/// </para>
	/// <para>
	/// "Microsoft ADPCM", Block Header and Data: a block opens with 7 bytes per channel that hold 2 samples
	/// (bPredictor, iDelta, iSamp1, iSamp2), and its data "is a bit string parsed in groups of (wBitsPerSample *
	/// nChannels)", 4 bits a sample being the one width defined. A group is one sample of every channel, so the whole
	/// groups are what every channel has: the document's ((nBlockAlign - 7 * nChannels) * 8) / (wBitsPerSample *
	/// nChannels) + 2.
	/// </para>
	/// <para>
	/// "DVI ADPCM Wave Type", Block, Header and Data: a block opens with a 4-byte header word per channel that holds 1
	/// sample (iSamp0, bStepTableIndex, bReserved), and its data are 4-byte data words, one for each channel in turn
	/// ("Data Word0 Channel1 ... Word0 ChannelM, Word1 Channel1 ..."). A channel's sample codes are the bits of its own
	/// words in order: eight codes a word at 4 bits, and at 3 bits 32 codes in three words, a code running on from one
	/// word of the channel into its next. So the last channel has the fewest bytes, 4 for each whole round of the
	/// channels and what is left of a part round after the other channels' words, and holds the codes whose bits are
	/// all there. The document's wSamplesPerBlock, ((nBlockAlign - 4 * nChannels) * 8) / (wBitsPerSample * nChannels)
	/// + 1, is the same number where the data is whole rounds, as the document draws a block and writers write one;
	/// where it is not, that formula shares the first channels' extra words among all of them, and counts samples the
	/// last channel has no bytes for.
	/// </para>
	/// <para>
	/// WAVE_FORMAT_GSM610 packs two GSM 06.10 full-rate frames, each 160 samples in 260 bits, into 65 bytes: 320
	/// samples per 65 bytes. Microsoft's document declares the format without its block layout; the size is GSM
	/// 06.10's, as ffmpeg writes it (nBlockAlign 65, wSamplesPerBlock 320). Each channel needs packets of its own, so
	/// every channel has 320 samples for each 65 bytes per channel, in whatever order they lie.
	/// </para>
	/// </remarks>
	static long BlockSamples (int tag, long bytes, long channels, long bits)
	{
		if (tag == FormatGsm610)
			return bytes / (GsmPacketBytes * channels) * GsmPacketSamples;

		var header = (tag == FormatImaAdpcm ? 4 : 7) * channels;
		if (bytes < header)
			return 0;

		var coded = bytes - header;
		if (tag == FormatMsAdpcm)
			return coded * 8 / (bits * channels) + 2;

		var round = 4 * channels;
		var last = coded / round * 4 + Math.Max (0, coded % round - 4 * (channels - 1));
		return last * 8 / bits + 1;
	}

	/// <summary>
	/// Parses extended properties from a WAVEFORMATEXTENSIBLE fmt chunk.
	/// </summary>
	/// <param name="fmtData">The fmt chunk data (excluding chunk header).</param>
	/// <returns>The extended properties, or null if not extensible format or invalid.</returns>
	/// <remarks>
	/// WAVEFORMATEXTENSIBLE structure (40 bytes minimum):
	/// - Bytes 0-17:  WAVEFORMATEX base structure
	/// - Bytes 18-19: wValidBitsPerSample
	/// - Bytes 20-23: dwChannelMask
	/// - Bytes 24-39: SubFormat GUID (16 bytes)
	///
	/// Well-known SubFormat GUIDs use format: {formatTag, 0x0000, 0x0010, 0x80, 0x00, 0x00, 0xAA, 0x00, 0x38, 0x9B, 0x71}
	/// </remarks>
	public static WavExtendedProperties? ParseExtended (BinaryData fmtData)
	{
		// Need at least 40 bytes for WAVEFORMATEXTENSIBLE
		if (fmtData.Length < 40)
			return null;

		var formatCode = fmtData.ToUInt16LE (0);

		// Must be extensible format
		if (formatCode != FormatExtensible)
			return null;

		var channels = fmtData.ToUInt16LE (2);
		var sampleRate = Rates.SampleRate (fmtData.ToUInt32LE (4));
		var bitsPerSample = fmtData.ToUInt16LE (14);
		var validBitsPerSample = fmtData.ToUInt16LE (18);
		var channelMask = fmtData.ToUInt32LE (20);

		// Parse SubFormat GUID - first two bytes are the format tag
		var subFormatTag = fmtData.ToUInt16LE (24);
		// The first two bytes are a format tag only under a wave format tag's GUID and a whole extension.
		var subFormat = !NamesSubFormat (fmtData) ? WavSubFormat.Unknown : subFormatTag switch {
			1 => WavSubFormat.Pcm,
			3 => WavSubFormat.IeeeFloat,
			6 => WavSubFormat.ALaw,
			7 => WavSubFormat.MuLaw,
			_ => WavSubFormat.Unknown
		};

		return new WavExtendedProperties (
			channels,
			sampleRate,
			bitsPerSample,
			validBitsPerSample,
			channelMask,
			subFormat);
	}
}
