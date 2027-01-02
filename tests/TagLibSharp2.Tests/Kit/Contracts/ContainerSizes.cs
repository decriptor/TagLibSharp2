// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Text;

namespace TagLibSharp2.Tests.Kit.Contracts;

/// <summary>
/// Checks a file against its own structure's fields, read here from the specifications and sharing no code with the
/// library's parsers: every chunk, box, page, block, object, frame and item a structure declares ends where the next
/// begins, and the structure ends where its size says. A file the contracts build must pass, or every row on it tests
/// the library against a broken input by accident; a file the library writes must pass, or the library wrote a broken
/// file, however consistent with itself.
/// </summary>
/// <remarks>
/// <para>A file may hold several structures, each checked when present: ID3v2 tags at the start, then one body
/// container, then an APEv2 tag and an ID3v1 tag at the end.</para>
/// <list type="bullet">
/// <item>RIFF (WAVE, AVI): little-endian 32-bit sizes, a pad byte after odd data (Microsoft RIFF), LIST walked too, an
/// <c>id3 </c> chunk checked as ID3v2. A legacy WavPack file's RIFF header describes the WAV it compressed, so its sizes
/// are not checked.</item>
/// <item>RF64: the RIFF and data sizes of 0xFFFFFFFF taken from the ds64 chunk (EBU Tech 3306 §3).</item>
/// <item>IFF FORM (AIFF): big-endian 32-bit sizes, a pad byte after odd data (AIFF 1.3), an <c>ID3 </c> chunk checked.</item>
/// <item>DSDIFF FRM8: big-endian 64-bit sizes, a pad byte after odd data, PROP walked too, an <c>ID3 </c> chunk checked
/// (DSDIFF 1.5 §2, §3.1).</item>
/// <item>DSF: the DSD chunk's 28-byte size, total file size and metadata pointer; fmt and data sizes; the ID3v2 tag at
/// the pointer (DSF 1.01).</item>
/// <item>Ogg: each page's length from its lacing and its CRC-32; per stream, the BOS flag on the first page only,
/// consecutive page sequence numbers, no page after the EOS page, an EOS flag on the last page, and a packet a lacing
/// value of 255 leaves open continued on the stream's next page, which says so (RFC 3533 §6).</item>
/// <item>ISO BMFF (MP4): every box size, 32- or 64-bit, in the containers the files use (a meta box as an ISO full box,
/// or as a QuickTime box when its first child starts at once); every stco and co64 entry count
/// against its box size, and every chunk offset inside an mdat (ISO/IEC 14496-12 §4.2, §8.7.5).</item>
/// <item>EBML (Matroska): every element's VINT ID and size, in the master elements the files use; an unknown size only
/// for a Segment or a Cluster; every SeekHead position at the element it names (RFC 8794 §4, §6.2; RFC 9559 §5.1.1).</item>
/// <item>FLAC: the metadata block chain from "fLaC": STREAMINFO first and 34 bytes, each block ending where the next
/// begins, one last-block flag, padding all zero, at most one VORBIS_COMMENT, and each VORBIS_COMMENT and PICTURE
/// body inside its block (FLAC format, METADATA_BLOCK).</item>
/// <item>ASF: the Header Object's size and object count, each object's size, the Content Description lengths, the
/// Header Extension's data size, the File Properties File Size against the file, and the Data Object after the header
/// (ASF specification §3.1–§3.4, §3.11, §4.1).</item>
/// <item>ID3v2.2, 2.3 and 2.4: the syncsafe tag size inside the file, the defined header flags, the extended header, at
/// least one frame, every frame header's id and size inside the tag (v2.2 three-character ids and 24-bit sizes; v2.3
/// 32-bit sizes on the de-unsynchronised tag; v2.4 syncsafe sizes), no empty frame, the defined frame flags, the
/// version's text encodings and frame ids, a BOM on UTF-16 text, single-instance frames once, zero padding, and the
/// footer when flagged (ID3v2.4.0 structure §3, §4; ID3v2.3.0 §3; ID3v2.2.0 §3).</item>
/// <item>APEv2: the footer before an ID3v1 tag or at the end: the version, the footer's flags (not the header), a
/// header when the flags say so and none otherwise, with the is-header bit and the same version, size and count, zero
/// reserved bytes, the item count against the items walked, each item's flags and key (2 to 255 ASCII 0x20–0x7E, not
/// a reserved key, not repeated), and UTF-8 text values (APEv2 specification).</item>
/// <item>ID3v1: a 128-byte "TAG" block at the end, as a presence check only.</item>
/// </list>
/// <para>MPEG audio, ADTS and an MPEG program stream have no container; after a leading ID3v2 tag, the stream must
/// start where the tag's size says. The audio of a FLAC file is not checked for a frame sync: the built FLAC fixtures
/// carry a payload stand-in after their metadata, not FLAC frames.</para>
/// </remarks>
public static class ContainerSizes
{
	/// <summary>The structures this checks.</summary>
	public static readonly string[] Kinds = ["RIFF", "RF64", "FORM", "FRM8", "DSF", "Ogg", "ISO BMFF", "EBML", "FLAC", "ASF", "ID3v2", "APEv2", "ID3v1"];

	static readonly HashSet<string> BoxContainers = ["moov", "trak", "mdia", "minf", "stbl", "udta", "edts", "dinf", "mvex", "moof", "traf", "ilst", "tref"];

	static readonly byte[] EbmlHeader = [0x1A, 0x45, 0xDF, 0xA3];

	// ASF specification §10.1: the GUIDs of the objects checked, as their 16 bytes on disk.
	static readonly byte[] AsfHeader = Guid ("75B22630-668E-11CF-A6D9-00AA0062CE6C");
	static readonly byte[] AsfData = Guid ("75B22636-668E-11CF-A6D9-00AA0062CE6C");
	static readonly byte[] AsfFileProperties = Guid ("8CABDCA1-A947-11CF-8EE4-00C00C205365");
	static readonly byte[] AsfHeaderExtension = Guid ("5FBF03B5-A92E-11CF-8EE3-00C00C205365");
	static readonly byte[] AsfContentDescription = Guid ("75B22633-668E-11CF-A6D9-00AA0062CE6C");
	static readonly byte[] AsfExtendedContentDescription = Guid ("D2D0A440-E307-11D2-97F0-00A0C95EA850");

	// ID3v2.4.0 frames §4 and ID3v2.3.0 §4: the frames only one version defines. TSOA, TSOP and TSOT are v2.4 frames,
	// but iTunes, Mp3tag and Picard write them in v2.3 tags, and ffprobe 9.1, MediaInfo 26.10 and exiftool 13.55 show
	// them there (and show nothing for XSOA/XSOP/XSOT), so this library writes them in v2.3 too (#271).
	// The two lists are the new frames and the deprecated frames the ID3v2.4.0 changes document names
	// (id3v2.4.0-changes.txt), less the three sort frames. Readers agree with them for a date: on a hand-built v2.3
	// tag, ffprobe 9.1, exiftool 13.71 and MediaInfo 26.12 all show TYER 2019 with TDAT 0605 as the date 2019-05-06,
	// and exiftool reports a TDRC there as "Frame 'TDRC' is not valid for this ID3 version" (a TSST likewise).
	static readonly HashSet<string> V24Only = ["TDRC", "TDOR", "TDRL", "TDEN", "TDTG", "TSST", "TMOO", "TIPL", "TMCL", "TPRO", "ASPI", "EQU2", "RVA2", "SEEK", "SIGN"];
	static readonly HashSet<string> V23Only = ["TYER", "TDAT", "TIME", "TORY", "TRDA", "TSIZ", "IPLS", "EQUA", "RVAD"];

	// The frames a tag holds at most once (ID3v2.4.0 frames §4: every text frame but TXXX, every URL frame but WXXX,
	// WCOM and WOAR, and the frames that say "only one").
	static readonly HashSet<string> SingleNonText = ["MCDI", "ETCO", "MLLT", "SYTC", "RVRB", "PCNT", "RBUF", "POSS", "OWNE", "RVAD", "EQUA", "IPLS", "SEEK", "ASPI"];

	/// <summary>The structures <paramref name="file"/> holds, in file order, joined by "+", or null when it holds none.</summary>
	public static string? KindOf (byte[] file) => KindsOf (file) is { Count: > 0 } kinds ? string.Join ("+", kinds) : null;

	/// <summary>The structures <paramref name="file"/> holds, in file order.</summary>
	public static IReadOnlyList<string> KindsOf (byte[] file) => Check (file).Kinds;

	/// <summary>Every field of <paramref name="file"/>'s structures that does not match the bytes, or none.</summary>
	public static List<string> Problems (byte[] file) => [.. Findings (file).Select (finding => finding.Message)];

	/// <summary>
	/// Every field of <paramref name="file"/>'s structures that does not match the bytes, each with the check that found it
	/// (one of <see cref="Checks"/>), or none.
	/// </summary>
	public static IReadOnlyList<(string Check, string Message)> Findings (byte[] file)
	{
		var walk = Check (file);
		if (walk.Kinds.Count == 0)
			walk.Problems.Add (Checks.NoStructure, "no structure this checks");
		return walk.Problems.All;
	}

	/// <summary>
	/// Where <paramref name="file"/>'s body lies between its leading ID3v2 tags and its trailing APEv2 and ID3v1 tags, and
	/// the container the body is, or null when it is none this checks.
	/// </summary>
	public static (int Start, int End, string? Body) Extent (byte[] file)
	{
		var walk = Check (file);
		return (walk.BodyStart, walk.BodyEnd, walk.Body);
	}

	/// <summary>
	/// Every chunk offset <paramref name="file"/>'s stco and co64 boxes hold, in the order the boxes and their entries
	/// lie in the file, or none when it is not an ISO BMFF file (ISO/IEC 14496-12 §8.7.5: each is the offset of the
	/// start of a chunk into its containing media file). Each comes with the end of the mdat box it lies in, or 0 when
	/// it lies in none.
	/// </summary>
	public static IReadOnlyList<(ulong Offset, long MediaEnd)> ChunkOffsets (byte[] file) => Check (file).ChunkOffsets;

	/// <summary>
	/// The checks, one id for each field the checker can find wrong. Every problem is reported with its check's id, so
	/// a test can tell which check fired (ContainerSizesGuardTests holds each to an input it must find wrong).
	/// </summary>
	public static class Checks
	{
		public const string NoStructure = "no-structure";
		public const string Id3v2NoStream = "id3v2-no-stream";
		public const string FormTooLong = "form-too-long";
		public const string FormTrailing = "form-trailing";
		public const string Rf64Size = "rf64-size";
		public const string Rf64NoDs64 = "rf64-no-ds64";
		public const string Rf64TooLong = "rf64-too-long";
		public const string ChunkTooLong = "chunk-too-long";
		public const string ChunkTagTooLong = "chunk-tag-too-long";
		public const string ChunkNotATag = "chunk-not-a-tag";
		public const string ChunksShort = "chunks-short";
		public const string DsfShort = "dsf-short";
		public const string DsfDsdSize = "dsf-dsd-size";
		public const string DsfTotal = "dsf-total";
		public const string DsfFmt = "dsf-fmt";
		public const string DsfData = "dsf-data";
		public const string DsfDataEnd = "dsf-data-end";
		public const string DsfPointer = "dsf-pointer";
		public const string DsfTagEnd = "dsf-tag-end";
		public const string OggNoPage = "ogg-no-page";
		public const string OggPageTooLong = "ogg-page-too-long";
		public const string OggCrc = "ogg-crc";
		public const string OggNoBos = "ogg-no-bos";
		public const string OggLateBos = "ogg-late-bos";
		public const string OggSequence = "ogg-sequence";
		public const string OggAfterEos = "ogg-after-eos";
		public const string OggFalseContinuation = "ogg-false-continuation";
		public const string OggMissedContinuation = "ogg-missed-continuation";
		public const string OggEosOpen = "ogg-eos-open";
		public const string OggNoEos = "ogg-no-eos";
		public const string EbmlSeek = "ebml-seek";
		public const string EbmlNoId = "ebml-no-id";
		public const string EbmlNoSize = "ebml-no-size";
		public const string EbmlUnknownSize = "ebml-unknown-size";
		public const string EbmlTooLong = "ebml-too-long";
		public const string Mp4Offset = "mp4-offset";
		public const string Mp4BoxTooLong = "mp4-box-too-long";
		public const string Mp4BoxesShort = "mp4-boxes-short";
		public const string Mp4OffsetsShort = "mp4-offsets-short";
		public const string Mp4OffsetCount = "mp4-offset-count";
		public const string FlacPastFile = "flac-past-file";
		public const string FlacBlockTooLong = "flac-block-too-long";
		public const string FlacFirstBlock = "flac-first-block";
		public const string FlacSecondStreamInfo = "flac-second-stream-info";
		public const string FlacInvalidType = "flac-invalid-type";
		public const string FlacPadding = "flac-padding";
		public const string FlacSeekTable = "flac-seek-table";
		public const string FlacTwoComments = "flac-two-comments";
		public const string FlacPictureLengths = "flac-picture-lengths";
		public const string FlacPictureType = "flac-picture-type";
		public const string VorbisShort = "vorbis-short";
		public const string VorbisVendor = "vorbis-vendor";
		public const string VorbisCommentCount = "vorbis-comment-count";
		public const string VorbisCommentLength = "vorbis-comment-length";
		public const string VorbisFieldName = "vorbis-field-name";
		public const string VorbisEnd = "vorbis-end";
		public const string AsfReserved = "asf-reserved";
		public const string AsfHeaderSize = "asf-header-size";
		public const string AsfObjectSize = "asf-object-size";
		public const string AsfFileSize = "asf-file-size";
		public const string AsfExtensionSize = "asf-extension-size";
		public const string AsfContentLengths = "asf-content-lengths";
		public const string AsfObjectsShort = "asf-objects-short";
		public const string AsfObjectCount = "asf-object-count";
		public const string AsfNoData = "asf-no-data";
		public const string AsfDataSize = "asf-data-size";
		public const string AsfTrailingObjectSize = "asf-trailing-object-size";
		public const string AsfTrailingShort = "asf-trailing-short";
		public const string AsfDescriptorName = "asf-descriptor-name";
		public const string AsfDescriptorsEnd = "asf-descriptors-end";
		public const string Id3v2SizeNotSyncsafe = "id3v2-size-not-syncsafe";
		public const string Id3v2TooLong = "id3v2-too-long";
		public const string Id3v2Version = "id3v2-version";
		public const string Id3v2Revision = "id3v2-revision";
		public const string Id3v2HeaderFlags = "id3v2-header-flags";
		public const string Id3v2ExtendedHeader = "id3v2-extended-header";
		public const string Id3v2Padding = "id3v2-padding";
		public const string Id3v2FrameId = "id3v2-frame-id";
		public const string Id3v2FrameSizeNotSyncsafe = "id3v2-frame-size-not-syncsafe";
		public const string Id3v2FrameTooLong = "id3v2-frame-too-long";
		public const string Id3v2EmptyFrame = "id3v2-empty-frame";
		public const string Id3v2V23FrameFlags = "id3v2-v23-frame-flags";
		public const string Id3v2V24FrameFlags = "id3v2-v24-frame-flags";
		public const string Id3v2V24OnlyFrame = "id3v2-v24-only-frame";
		public const string Id3v2V23OnlyFrame = "id3v2-v23-only-frame";
		public const string Id3v2RepeatedFrame = "id3v2-repeated-frame";
		public const string Id3v2NoFrame = "id3v2-no-frame";
		public const string Id3v2NoFooter = "id3v2-no-footer";
		public const string Id3v2V23Encoding = "id3v2-v23-encoding";
		public const string Id3v2V24Encoding = "id3v2-v24-encoding";
		public const string Id3v2NoBom = "id3v2-no-bom";
		public const string ApeVersion = "ape-version";
		public const string ApeReserved = "ape-reserved";
		public const string ApeFooterIsHeader = "ape-footer-is-header";
		public const string ApeTooLong = "ape-too-long";
		public const string ApeNoHeader = "ape-no-header";
		public const string ApeHeaderDiffers = "ape-header-differs";
		public const string ApeHeaderNotHeader = "ape-header-not-header";
		public const string ApeHeaderNoContains = "ape-header-no-contains";
		public const string ApeHeaderReserved = "ape-header-reserved";
		public const string ApeUnflaggedHeader = "ape-unflagged-header";
		public const string ApeItemIntoFooter = "ape-item-into-footer";
		public const string ApeItemNoNul = "ape-item-no-nul";
		public const string ApeItemKey = "ape-item-key";
		public const string ApeReservedKey = "ape-reserved-key";
		public const string ApeRepeatedKey = "ape-repeated-key";
		public const string ApeItemFlags = "ape-item-flags";
		public const string ApeItemTooLong = "ape-item-too-long";
		public const string ApeNotUtf8 = "ape-not-utf8";
		public const string ApeItemsEnd = "ape-items-end";

		/// <summary>Every check's id.</summary>
		public static IReadOnlyList<string> All { get; } = [.. typeof (Checks).GetFields (System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
			.Where (field => field.IsLiteral).Select (field => (string)field.GetRawConstantValue ()!)];
	}

	// The problems a walk finds, each with the id of the check that found it.
	sealed class Found
	{
		public List<(string Check, string Message)> All { get; } = [];

		public void Add (string check, string message) => All.Add ((check, message));
	}

	sealed class Walk
	{
		public List<string> Kinds { get; } = [];
		public Found Problems { get; } = new ();
		public int BodyStart { get; set; }
		public int BodyEnd { get; set; }
		public string? Body { get; set; }
		public List<(ulong Offset, long MediaEnd)> ChunkOffsets { get; } = [];
	}

	static Walk Check (byte[] file)
	{
		var walk = new Walk ();
		var problems = walk.Problems;

		// Leading ID3v2 tags, one after another.
		var at = 0;
		while (at + 10 <= file.Length && file[at] == 'I' && file[at + 1] == 'D' && file[at + 2] == '3') {
			walk.Kinds.Add ("ID3v2");
			at = Id3v2 (file, at, file.Length, problems, $"ID3v2 at {at}");
		}
		var leadingTag = at > 0;

		// Trailing tags: an ID3v1 block at the very end, then an APEv2 tag before it.
		var end = file.Length;
		var tail = new List<string> ();
		// A self-sized container that includes this offset is not an ID3v1 or APEv2 tail. "TAG" in the audio is audio.
		var declared = DeclaredEnd (file, at, end);
		if (end - 128 >= at && Starts (file, end - 128, "TAG"u8) && (declared == 0 || declared <= end - 128)) {
			tail.Add ("ID3v1");
			end -= 128;
		}
		if (end - 32 >= at && Starts (file, end - 32, "APETAGEX"u8) && (declared == 0 || declared <= end - 32)) {
			tail.Insert (0, "APEv2");
			end = Ape (file, at, end, problems);
		}

		// A footer the file does not hold leaves the tag's end past the file. The body is what remains, never a range that starts after it ends.
		walk.BodyStart = Math.Min (at, end);
		walk.BodyEnd = end;
		if (end > at && at + 12 > end) {
			if (Starts (file, at, "fLaC"u8))
				problems.Add (Checks.FlacBlockTooLong, $"FLAC at {at} is {end - at} bytes, shorter than a metadata block");
			else if (leadingTag || tail.Count > 0)
				problems.Add (Checks.Id3v2NoStream, $"the bytes at {at} are {end - at} long, too short to start a stream ({Hex (file, at, Math.Min (4, end - at))})");
		} else if (at + 12 <= end) {
			var body = Body (file, at, end, problems, walk.ChunkOffsets);
			walk.Body = body;
			if (body is not null)
				walk.Kinds.Add (body);
			else if (leadingTag && !StartsAStream (file.AsSpan (at, end - at)))
				problems.Add (Checks.Id3v2NoStream, $"the ID3v2 tag ends at {at}, where no stream starts ({Hex (file, at, 4)})");
		}
		walk.Kinds.AddRange (tail);
		return walk;
	}

	// MPEG audio or ADTS sync, an MPEG program-stream pack or video sequence header, an AAC ADIF header, or a
	// Monkey's Audio, Musepack or WavPack header.
	internal static bool StartsAStream (ReadOnlySpan<byte> tail) =>
		tail.Length >= 4 && (
			tail[0] == 0xFF && (tail[1] & 0xE0) == 0xE0
			|| tail[0] == 0 && tail[1] == 0 && tail[2] == 1
			|| tail.StartsWith ("ADIF"u8)
			|| tail.StartsWith ("MAC "u8) || tail.StartsWith ("MPCK"u8)
			|| tail.StartsWith ("MP+"u8) || tail.StartsWith ("wvpk"u8));

	static string? Body (byte[] file, int at, int end, Found problems, List<(ulong Offset, long MediaEnd)> chunkOffsets)
	{
		var head = file.AsSpan (at, 4);
		if (head.SequenceEqual ("RIFF"u8)) {
			if (WavPackInRiff (file, at, end))
				// A legacy WavPack file keeps the RIFF header of the WAV it compressed, whose sizes are those of the WAV.
				return "RIFF";
			Form (file, at, end, problems, "RIFF", bigEndian: false, wide: false, "LIST");
			return "RIFF";
		}
		if (head.SequenceEqual ("RF64"u8)) {
			Rf64 (file, at, end, problems);
			return "RF64";
		}
		if (head.SequenceEqual ("FORM"u8)) {
			Form (file, at, end, problems, "FORM", bigEndian: true, wide: false, null);
			return "FORM";
		}
		if (head.SequenceEqual ("FRM8"u8)) {
			Form (file, at, end, problems, "FRM8", bigEndian: true, wide: true, "PROP");
			return "FRM8";
		}
		if (head.SequenceEqual ("DSD "u8)) {
			Dsf (file, at, end, problems);
			return "DSF";
		}
		if (head.SequenceEqual ("OggS"u8)) {
			Ogg (file, at, end, problems);
			return "Ogg";
		}
		if (head.SequenceEqual ("fLaC"u8)) {
			Flac (file, at, end, problems);
			return "FLAC";
		}
		if (head.SequenceEqual (EbmlHeader)) {
			var context = new EbmlContext ();
			Elements (file, at, end, problems, "", 0, context);
			context.CheckSeeks (file, problems);
			return "EBML";
		}
		if (at + 30 <= end && file.AsSpan (at, 16).SequenceEqual (AsfHeader)) {
			Asf (file, at, end, problems);
			return "ASF";
		}
		if (file.AsSpan (at + 4, 4).SequenceEqual ("ftyp"u8)) {
			var context = new BoxContext ();
			Boxes (file, at, end, problems, "", context);
			context.CheckOffsets (problems);
			foreach (var offset in context.ChunkOffsets)
				chunkOffsets.Add ((offset, context.MediaData.FirstOrDefault (range => (ulong)range.From <= offset && offset < (ulong)range.To).To));
			return "ISO BMFF";
		}
		return null;
	}

	// WavPack 3 and earlier: a RIFF header, then "wvpk" where the data chunk's samples would start.
	static bool WavPackInRiff (byte[] file, int at, int end)
	{
		var data = file.AsSpan (at, Math.Min (end - at, 4096)).IndexOf ("data"u8);
		return data >= 0 && Starts (file, at + data + 8, "wvpk"u8);
	}

	// Where a self-sized container says it ends, or 0 when the file is a stream that can carry an ID3v1 tail.
	static int DeclaredEnd (byte[] file, int at, int end)
	{
		if (at + 12 > end)
			return 0;
		var head = file.AsSpan (at, 4);
		var isRiff = head.SequenceEqual ("RIFF"u8);
		if (isRiff && WavPackInRiff (file, at, end))
			return 0;
		var isRf64 = head.SequenceEqual ("RF64"u8);
		if (isRiff || isRf64) {
			var size = BinaryPrimitives.ReadUInt32LittleEndian (file.AsSpan (at + 4));
			if (size == uint.MaxValue && isRf64 && at + 28 <= end)
				return EndAt (at, 8, BinaryPrimitives.ReadUInt64LittleEndian (file.AsSpan (at + 20)), end);
			if (size == uint.MaxValue)
				return end;
			var declared = EndAt (at, 8, size, end);
			return isRiff ? FollowingRiffs (file, declared, end, (size & 1) != 0) : declared;
		}
		if (head.SequenceEqual ("FORM"u8))
			return EndAt (at, 8, BinaryPrimitives.ReadUInt32BigEndian (file.AsSpan (at + 4)), end);
		if (head.SequenceEqual ("FRM8"u8) && at + 12 <= end)
			return EndAt (at, 12, BinaryPrimitives.ReadUInt64BigEndian (file.AsSpan (at + 4)), end);
		if (head.SequenceEqual ("fLaC"u8) || head.SequenceEqual ("OggS"u8) || head.SequenceEqual ("DSD "u8) || head.SequenceEqual (EbmlHeader)
			|| (at + 8 <= end && file.AsSpan (at + 4, 4).SequenceEqual ("ftyp"u8))
			|| (at + 16 <= end && file.AsSpan (at, 16).SequenceEqual (AsfHeader)))
			return end;
		return 0;
	}

	// A declared end that does not fit in a 32-bit length is not a tail position. Returning the file end keeps the bytes.
	static int EndAt (int at, int header, ulong size, int end) =>
		size > (ulong)(int.MaxValue - at - header) ? end : at + header + (int)size;

	// OpenDML 1.02: a RIFF AVI form is followed by RIFF AVIX forms. Each is the file, so a tail starts after the last one.
	static int FollowingRiffs (byte[] file, int at, int end, bool oddSize)
	{
		while (at >= 0 && at < end) {
			var start = NextRiff (file, at, end, oddSize);
			if (start < 0)
				return at;
			var size = BinaryPrimitives.ReadUInt32LittleEndian (file.AsSpan (start + 4));
			var next = EndAt (start, 8, size, end);
			if (next <= start)
				return at;
			oddSize = (size & 1) != 0;
			at = next;
		}
		return at;
	}

	// The next RIFF form after a form whose data ends at at. An odd size leaves one uncounted pad byte in front of it.
	static int NextRiff (byte[] file, int at, int end, bool oddSize)
	{
		if (oddSize && at < end)
			at++;
		return at >= 0 && at + 12 <= end && Starts (file, at, "RIFF"u8) ? at : -1;
	}

	static bool Starts (byte[] file, int at, ReadOnlySpan<byte> prefix) =>
		at >= 0 && at + prefix.Length <= file.Length && file.AsSpan (at, prefix.Length).SequenceEqual (prefix);

	static string Hex (byte[] file, int at, int count) => Convert.ToHexString (file, at, Math.Min (count, file.Length - at));

	// A container: id, size, form type, then chunks to the end the size gives. A chunk whose id is listType is walked too.
	// The container must end at the end of the file, before any trailing tag.
	const int MaxContainerDepth = 64;

	static void Form (byte[] file, int at, int fileEnd, Found problems, string id, bool bigEndian, bool wide, string? listType)
	{
		var header = wide ? 12 : 8;
		while (true) {
			var size = Size (file, at + 4, bigEndian, wide);
			if (at > fileEnd - header || !EbmlWalker.Fits (at + header, size, fileEnd)) {
				problems.Add (Checks.FormTooLong, $"{id} at {at} declares {size} bytes; {fileEnd - at - header} follow");
				return;
			}
			var end = (ulong)(at + header) + size;
			if (size < 4) {
				problems.Add (Checks.FormTrailing, $"{id} at {at} declares {size} bytes, shorter than its 4-byte form type");
				return;
			}
			// A chunk pad is not counted in an odd size (RIFF / FORM word alignment). Only the pad of an odd chunk that
			// ends on the declared size is that byte; a size one short of an even file is not. An OpenDML RIFF form before
			// a following RIFF form can carry that same uncounted pad byte.
			var from = at + header + 4;
			var anotherRiff = id == "RIFF" ? NextRiff (file, (int)end, fileEnd, (size & 1) != 0) : -1;
			var oddPad = (size & 1) != 0 && end + 1 <= (ulong)fileEnd
				&& (anotherRiff >= 0 || end + 1 == (ulong)fileEnd)
				&& OddChunkEndsAt (file, from, (int)end, bigEndian, wide);
			if (end != (ulong)fileEnd && !oddPad && anotherRiff < 0)
				problems.Add (Checks.FormTrailing, $"{id} ends at {end}, but {(ulong)fileEnd - end} bytes that are no tag follow it");
			Chunks (file, from, oddPad ? (int)end + 1 : (int)end, problems, id, bigEndian, wide, listType);
			if (anotherRiff < 0)
				return;
			at = anotherRiff;
		}
	}

	// EBU Tech 3306 §3: "RF64", a size of 0xFFFFFFFF, the form type, then a ds64 chunk whose first fields are the RIFF
	// size and the data chunk's size, which stand for every 0xFFFFFFFF size.
	static void Rf64 (byte[] file, int at, int fileEnd, Found problems)
	{
		if (BinaryPrimitives.ReadUInt32LittleEndian (file.AsSpan (at + 4)) != uint.MaxValue)
			problems.Add (Checks.Rf64Size, "RF64 size field is not 0xFFFFFFFF");
		if (fileEnd < at + 20 || Encoding.Latin1.GetString (file, at + 12, 4) != "ds64") {
			problems.Add (Checks.Rf64NoDs64, "no ds64 chunk after the RF64 form type");
			return;
		}
		// EBU Tech 3306 §3.3: ds64 holds riffSize, dataSize, sampleCount and tableLength, 28 bytes, before any table.
		var ds64 = BinaryPrimitives.ReadUInt32LittleEndian (file.AsSpan (at + 16));
		if (ds64 < 28 || at + 20 + ds64 > fileEnd) {
			problems.Add (Checks.Rf64Size, $"ds64 declares {ds64} bytes; it holds the RIFF size, the data size, the sample count and the table length (28)");
			return;
		}
		var riffSize = BinaryPrimitives.ReadUInt64LittleEndian (file.AsSpan (at + 20));
		var dataSize = BinaryPrimitives.ReadUInt64LittleEndian (file.AsSpan (at + 28));
		if (at > fileEnd - 8 || !EbmlWalker.Fits (at + 8, riffSize, fileEnd)) {
			problems.Add (Checks.Rf64TooLong, $"RF64 at {at} declares {riffSize} bytes in ds64; {fileEnd - at - 8} follow");
			return;
		}
		var end = (ulong)at + 8 + riffSize;
		var oddPad = (riffSize & 1) != 0 && end + 1 == (ulong)fileEnd
			&& OddChunkEndsAt (file, at + 12, (int)end, bigEndian: false, wide: false, dataSize);
		if (end != (ulong)fileEnd && !oddPad)
			problems.Add (Checks.FormTrailing, $"RF64 ends at {end}, but {(ulong)fileEnd - end} bytes follow it");
		Chunks (file, at + 12, oddPad ? (int)end + 1 : (int)end, problems, "RF64", bigEndian: false, wide: false, "LIST", dataSize);
	}

	// True when an odd-sized chunk's data ends at end, so the next file byte is its pad and not a short container.
	static bool OddChunkEndsAt (byte[] file, int from, int end, bool bigEndian, bool wide, ulong? dataSize64 = null)
	{
		var header = wide ? 12 : 8;
		var at = from;
		while (at + header <= end && at + header <= file.Length) {
			var size = Size (file, at + 4, bigEndian, wide);
			if (dataSize64 is { } large && size == uint.MaxValue && Encoding.Latin1.GetString (file, at, 4) == "data")
				size = large;
			if (!EbmlWalker.Fits (at + header, size, end))
				return false;
			var dataEnd = at + header + (int)size;
			if ((size & 1) == 1 && dataEnd == end)
				return true;
			at = dataEnd + (int)(size & 1);
		}
		return false;
	}

	static void Chunks (byte[] file, int from, int end, Found problems, string parent, bool bigEndian, bool wide, string? listType, ulong? dataSize64 = null, int depth = 0)
	{
		var header = wide ? 12 : 8;
		var at = from;
		while (at + header <= end) {
			var id = Encoding.Latin1.GetString (file, at, 4);
			var size = Size (file, at + 4, bigEndian, wide);
			if (dataSize64 is { } large && id == "data" && size == uint.MaxValue)
				size = large;
			if (!EbmlWalker.Fits (at, (ulong)header, end) || !EbmlWalker.Fits (at + header, size, end) || ((size & 1) == 1 && !EbmlWalker.Fits (at + header + (int)size, 1, end))) {
				problems.Add (Checks.ChunkTooLong, $"{parent}/{id} at {at} declares {size} bytes (+{size & 1} pad); {end - at - header} are left in {parent}");
				return;
			}
			var next = at + header + (int)size + (int)(size & 1);
			if (id == listType) {
				if (size < 4) {
					problems.Add (Checks.ChunksShort, $"{parent}/{id} at {at} declares {size} bytes, shorter than its 4-byte list type");
				} else {
					var listEnd = at + header + (int)size;
					var listOddPad = (size & 1) != 0 && listEnd + 1 <= end
						&& OddChunkEndsAt (file, at + header + 4, listEnd, bigEndian, wide);
					if (depth < MaxContainerDepth)
						Chunks (file, at + header + 4, listOddPad ? listEnd + 1 : listEnd, problems, $"{parent}/{id}", bigEndian, wide, listType, depth: depth + 1);
				}
			} else if (id is "id3 " or "ID3 " or "ID32") {
				if (size >= 10 && Starts (file, at + header, "ID3"u8)) {
					var tagEnd = Id3v2 (file, at + header, at + header + (int)size, problems, $"{parent}/{id} at {at}");
					if (tagEnd > at + header + (int)size)
						problems.Add (Checks.ChunkTagTooLong, $"{parent}/{id} at {at}: the ID3v2 tag is longer than its chunk");
				} else {
					problems.Add (Checks.ChunkNotATag, $"{parent}/{id} at {at} does not hold an ID3v2 tag");
				}
			}
			at = next;
		}
		if (at != end)
			problems.Add (Checks.ChunksShort, $"{parent} ends at {end}, but its chunks end at {at}");
	}

	static ulong Size (byte[] file, int at, bool bigEndian, bool wide) =>
		wide ? (bigEndian ? BinaryPrimitives.ReadUInt64BigEndian (file.AsSpan (at)) : BinaryPrimitives.ReadUInt64LittleEndian (file.AsSpan (at)))
		: bigEndian ? BinaryPrimitives.ReadUInt32BigEndian (file.AsSpan (at)) : BinaryPrimitives.ReadUInt32LittleEndian (file.AsSpan (at));

	// DSF 1.01: "DSD " (size 28, total file size, metadata pointer), "fmt " (size 52), "data" (12 + the sound), then the
	// ID3v2 metadata at the pointer, or the end of the file.
	static void Dsf (byte[] file, int at, int end, Found problems)
	{
		if (at + 92 > end) {
			problems.Add (Checks.DsfShort, $"the DSF file is {end - at} bytes, too short for its DSD, fmt and data chunk headers");
			return;
		}
		var dsdSize = BinaryPrimitives.ReadUInt64LittleEndian (file.AsSpan (at + 4));
		var total = BinaryPrimitives.ReadUInt64LittleEndian (file.AsSpan (at + 12));
		var metadata = BinaryPrimitives.ReadUInt64LittleEndian (file.AsSpan (at + 20));
		if (dsdSize != 28)
			problems.Add (Checks.DsfDsdSize, $"DSD chunk size {dsdSize}, not 28");
		if (total != (ulong)end)
			problems.Add (Checks.DsfTotal, $"DSD total file size {total}; the file is {end} bytes");
		var fmt = at + 28;
		if (!file.AsSpan (fmt, 4).SequenceEqual ("fmt "u8) || BinaryPrimitives.ReadUInt64LittleEndian (file.AsSpan (fmt + 4)) != 52) {
			problems.Add (Checks.DsfFmt, "no 52-byte fmt chunk after the DSD chunk");
			return;
		}
		var data = fmt + 52;
		if (!file.AsSpan (data, 4).SequenceEqual ("data"u8)) {
			problems.Add (Checks.DsfData, "no data chunk after the fmt chunk");
			return;
		}
		var dataSize = BinaryPrimitives.ReadUInt64LittleEndian (file.AsSpan (data + 4));
		if (dataSize < 12 || !EbmlWalker.Fits (data, dataSize, end)) {
			problems.Add (Checks.DsfDataEnd, $"the data chunk at {data} declares {dataSize} bytes; {end - data} follow");
			return;
		}
		var dataEnd = (ulong)data + dataSize;
		var expected = metadata != 0 ? metadata : (ulong)end;
		if (metadata != 0 && metadata < (ulong)data + 12)
			problems.Add (Checks.DsfPointer, $"the metadata pointer {metadata} falls inside the data chunk at {data}");
		if (dataEnd != expected)
			problems.Add (Checks.DsfDataEnd, $"the data chunk ends at {dataEnd}; the {(metadata != 0 ? "metadata pointer" : "file")} is at {expected}");
		if (metadata == 0)
			return;
		if (metadata > (ulong)end || !EbmlWalker.Fits ((int)metadata, 10, end) || !Starts (file, (int)metadata, "ID3"u8)) {
			problems.Add (Checks.DsfPointer, $"the metadata pointer {metadata} is not at an ID3v2 tag");
			return;
		}
		var tagEnd = Id3v2 (file, (int)metadata, end, problems, $"DSF metadata at {metadata}");
		if (tagEnd != end)
			problems.Add (Checks.DsfTagEnd, $"the DSF metadata's ID3v2 tag ends at {tagEnd}; the file at {end}");
	}

	// RFC 3533 §6: 27 header bytes, the lacing values, then the segments; the CRC covers the page with its field zeroed.
	static void Ogg (byte[] file, int at, int end, Found problems)
	{
		var streams = new Dictionary<uint, OggStream> ();
		while (at < end) {
			if (at + 27 > end || Encoding.Latin1.GetString (file, at, 4) != "OggS") {
				problems.Add (Checks.OggNoPage, $"no page at {at}");
				return;
			}
			var segments = file[at + 26];
			var length = 27 + segments;
			for (var i = 0; at + 27 + i < end && i < segments; i++)
				length += file[at + 27 + i];
			if (at + length > end) {
				problems.Add (Checks.OggPageTooLong, $"the page at {at} declares {length} bytes; {end - at} follow");
				return;
			}
			var page = file.AsSpan (at, length);
			var stored = BinaryPrimitives.ReadUInt32LittleEndian (page.Slice (22, 4));
			var computed = OggPageCrc (page);
			if (computed != stored)
				problems.Add (Checks.OggCrc, $"the page at {at} has CRC {stored:X8}; its bytes give {computed:X8}");
			var flags = file[at + 5];
			var serial = BinaryPrimitives.ReadUInt32LittleEndian (file.AsSpan (at + 14));
			var sequence = BinaryPrimitives.ReadUInt32LittleEndian (file.AsSpan (at + 18));
			var isNew = !streams.TryGetValue (serial, out var stream);
			stream ??= streams[serial] = new OggStream ();
			var bos = (flags & 0x02) != 0;
			if (isNew && !bos)
				problems.Add (Checks.OggNoBos, $"the first page of stream {serial:X8}, at {at}, has no BOS flag");
			if (!isNew && bos)
				problems.Add (Checks.OggLateBos, $"the page at {at} has a BOS flag, but it is not stream {serial:X8}'s first page");
			if (!isNew && sequence != stream.Sequence + 1)
				problems.Add (Checks.OggSequence, $"the page at {at} has sequence number {sequence}; stream {serial:X8}'s last page had {stream.Sequence}");
			if (stream.Ended)
				problems.Add (Checks.OggAfterEos, $"the page at {at} follows stream {serial:X8}'s EOS page");
			var continued = (flags & 0x01) != 0;
			if (continued != stream.Open)
				problems.Add (continued ? Checks.OggFalseContinuation : Checks.OggMissedContinuation, continued
					? $"the page at {at} says it continues a packet, but its stream's last page closed every packet"
					: $"the page at {at} does not say it continues the packet its stream's last page left open");
			var isOpen = segments > 0 ? file[at + 27 + segments - 1] == 255 : stream.Open;
			if (isOpen && (flags & 0x04) != 0)
				problems.Add (Checks.OggEosOpen, $"the last page of stream {serial:X8} at {at} leaves a packet open");
			stream.Open = isOpen;
			stream.Sequence = sequence;
			stream.Ended |= (flags & 0x04) != 0;
			at += length;
		}
		foreach (var (serial, stream) in streams) {
			if (!stream.Ended)
				problems.Add (Checks.OggNoEos, $"stream {serial:X8} has no page with the EOS flag");
		}
	}

	sealed class OggStream
	{
		public uint Sequence { get; set; }
		public bool Open { get; set; }
		public bool Ended { get; set; }
	}

	// RFC 3533 section 6: CRC-32 with the polynomial 0x04C11DB7, no reflection, initial value and final XOR 0.
	static readonly uint[] OggCrcTable = [.. Enumerable.Range (0, 256).Select (index => {
		var crc = (uint)index << 24;
		for (var bit = 0; bit < 8; bit++)
			crc = (crc & 0x8000_0000) != 0 ? (crc << 1) ^ 0x04C1_1DB7 : crc << 1;
		return crc;
	})];

	static uint OggPageCrc (ReadOnlySpan<byte> page)
	{
		ReadOnlySpan<byte> zero = [0, 0, 0, 0];
		var crc = UpdateOggCrc (0u, page[..22]);
		crc = UpdateOggCrc (crc, zero);
		return UpdateOggCrc (crc, page[26..]);
	}

	static uint UpdateOggCrc (uint crc, ReadOnlySpan<byte> data)
	{
		foreach (var b in data)
			crc = (crc << 8) ^ OggCrcTable[(byte)(crc >> 24) ^ b];
		return crc;
	}

	sealed class EbmlContext
	{
		public int SegmentDataAt { get; set; } = -1;
		public uint? PendingSeekId { get; set; }
		public ulong? PendingSeekPosition { get; set; }
		public bool SeekPaired { get; set; }
		public List<(uint Id, ulong Position)> Seeks { get; } = [];

		public void CheckSeeks (byte[] file, Found problems)
		{
			foreach (var (id, position) in Seeks) {
				if (SegmentDataAt < 0 || (ulong)SegmentDataAt > (ulong)file.Length || position > (ulong)file.Length - (ulong)SegmentDataAt) {
					problems.Add (Checks.EbmlSeek, $"the SeekHead points {id:X} at segment position {position}, which is past the file");
					continue;
				}
				var at = (int)((ulong)SegmentDataAt + position);
				var whole = EbmlWalker.TryReadId (file, at, file.Length, out var found, out _);
				if (id == 0 || !whole || found != id)
					problems.Add (Checks.EbmlSeek, $"the SeekHead points {id:X} at segment position {position}, where {(whole ? $"element {found:X}" : "no element")} starts");
			}
		}
	}

	// RFC 8794 §4: an element ID is a VINT of one to four octets kept with its marker bit, then a size VINT of one to
	// eight octets whose value bits all set mean an unknown size (§6.2), which RFC 9559 allows a Segment and a Cluster.
	static void Elements (byte[] file, int from, int end, Found problems, string parent, int depth, EbmlContext context)
	{
		var at = from;
		while (at < end) {
			if (!EbmlWalker.TryReadId (file, at, end, out var id, out var idLength)) {
				problems.Add (Checks.EbmlNoId, $"{(parent.Length == 0 ? "the file" : parent)}: no element ID at {at}");
				return;
			}
			if (!EbmlWalker.TryReadSize (file, at + idLength, end, out var size, out var allOnes, out var sizeLength)) {
				problems.Add (Checks.EbmlNoSize, $"{parent}/{id:X}: no size at {at + idLength}");
				return;
			}
			var dataAt = at + idLength + sizeLength;
			int elementEnd;
			if (allOnes) {
				if (id != EbmlWalker.SegmentId && id != EbmlWalker.ClusterId)
					problems.Add (Checks.EbmlUnknownSize, $"{parent}/{id:X} at {at} has an unknown size, which only a Segment or a Cluster may have");
				elementEnd = id == EbmlWalker.ClusterId ? EbmlWalker.UnknownClusterEnd (file, dataAt, end) : end;
			} else if (!EbmlWalker.Fits (dataAt, size, end)) {
				problems.Add (Checks.EbmlTooLong, $"{parent}/{id:X} at {at} declares {size} bytes; {end - dataAt} are left in {(parent.Length == 0 ? "the file" : parent)}");
				return;
			} else
				elementEnd = dataAt + (int)size;
			if (id == EbmlWalker.SegmentId && context.SegmentDataAt < 0)
				context.SegmentDataAt = dataAt;
			// RFC 9559 does not order a Seek's children. A position that arrives before its id, or a Seek that never
			// gets an id, must not reuse the previous Seek's id.
			if (id == EbmlWalker.SeekId) {
				context.PendingSeekId = null;
				context.PendingSeekPosition = null;
				context.SeekPaired = false;
			}
			if (id == EbmlWalker.SeekIdId) {
				if (elementEnd - dataAt is < 1 or > 4)
					problems.Add (Checks.EbmlSeek, $"a SeekID at {at} is {elementEnd - dataAt} octets; it is 1 to 4");
				else
					context.PendingSeekId = (uint)BigEndianValue (file, dataAt, elementEnd);
			}
			if (id == EbmlWalker.SeekPositionId) {
				// RFC 8794 §7.2: zero octets is the integer 0, so a SeekPosition of no bytes points at the start of the segment.
				if (elementEnd - dataAt > 8)
					problems.Add (Checks.EbmlSeek, $"a SeekPosition at {at} is {elementEnd - dataAt} octets; it is 0 to 8");
				else
					context.PendingSeekPosition = BigEndianValue (file, dataAt, elementEnd);
			}
			if (context.PendingSeekId is uint seekId && context.PendingSeekPosition is ulong seekPosition) {
				context.Seeks.Add ((seekId, seekPosition));
				context.SeekPaired = true;
				context.PendingSeekId = null;
				context.PendingSeekPosition = null;
			}
			if (EbmlWalker.Masters.Contains (id) && depth < 16)
				Elements (file, dataAt, elementEnd, problems, $"{parent}/{id:X}", depth + 1, context);
			if (id == EbmlWalker.SeekId && !context.SeekPaired) {
				problems.Add (Checks.EbmlSeek, $"a Seek at {at} has no SeekID and SeekPosition");
				context.PendingSeekId = null;
				context.PendingSeekPosition = null;
			}
			at = elementEnd;
		}
	}

	static ulong BigEndianValue (byte[] file, int from, int end)
	{
		var value = 0UL;
		for (var i = from; i < end && i - from < 8; i++)
			value = (value << 8) | file[i];
		return value;
	}

	sealed class BoxContext
	{
		public List<(long From, long To)> MediaData { get; } = [];
		public List<ulong> ChunkOffsets { get; } = [];

		public void CheckOffsets (Found problems)
		{
			foreach (var offset in ChunkOffsets) {
				if (!MediaData.Any (range => (ulong)range.From <= offset && offset < (ulong)range.To)) {
					problems.Add (Checks.Mp4Offset, $"chunk offset {offset} is outside every mdat ({string.Join (", ", MediaData.Select (range => $"{range.From}-{range.To}"))})");
					return;
				}
			}
		}
	}

	// ISO/IEC 14496-12 §4.2: a 32-bit size (1: a 64-bit size follows the type; 0: to the end), then the type. meta is a
	// full box (4 bytes of version and flags before its children); an ilst item holds boxes. §8.7.5: stco and co64 hold
	// version and flags, an entry count, then 32- or 64-bit chunk offsets.
	static void Boxes (byte[] file, int from, int end, Found problems, string parent, BoxContext context, int depth = 0)
	{
		var at = from;
		while (at + 8 <= end) {
			var size = (ulong)BinaryPrimitives.ReadUInt32BigEndian (file.AsSpan (at));
			var type = Encoding.Latin1.GetString (file, at + 4, 4);
			var header = 8;
			if (size == 1) {
				if ((long)at + 16 > end) {
					problems.Add (Checks.Mp4BoxTooLong, $"{parent}/{type} at {at} declares a 64-bit size; {end - at} bytes are left");
					return;
				}
				size = BinaryPrimitives.ReadUInt64BigEndian (file.AsSpan (at + 8));
				header = 16;
			} else if (size == 0) {
				// ISO/IEC 14496-12 §4.2: size 0 extends to the end of the file, and only the file's last box may say so.
				// A nested box, a box whose type is not four printable bytes, or a box with another top-level box after
				// it does not: expanding it would hide whatever follows.
				// mdat is the file's media, so a size of 0 on it is the last box. Anything else is last only when no box
				// that cannot be its child follows. A moov's udta is its child; a free box before moov is not last.
				var later = parent.Length == 0 && type != "mdat" ? NextTopLevelBox (file, at + header, end, type) : -1;
				if (parent.Length != 0 || !IsBoxType (type) || later > at) {
					problems.Add (Checks.Mp4BoxTooLong, $"{(parent.Length == 0 ? "the file" : parent)}/{type} at {at} has size 0, which only the last box of the file may have");
					if (later <= at)
						return;
					size = (ulong)(later - at);
				} else
					size = (ulong)(end - at);
			}
			if (size < (ulong)header || !EbmlWalker.Fits (at, size, end)) {
				problems.Add (Checks.Mp4BoxTooLong, $"{parent}/{type} at {at} declares {size} bytes; {end - at} are left in {(parent.Length == 0 ? "the file" : parent)}");
				return;
			}
			var boxEnd = at + (int)size;
			if (BoxContainers.Contains (type)) {
				if (depth < MaxContainerDepth)
					Boxes (file, at + header, boxEnd, problems, parent + "/" + type, context, depth + 1);
			} else if (type == "meta") {
				var metaStart = at + header + (QuickTimeMeta (file, at + header, boxEnd) ? 0 : 4);
				if (metaStart > boxEnd)
					problems.Add (Checks.Mp4BoxesShort, $"{parent}/meta at {at} declares {size} bytes, shorter than its 4-byte full-box header");
				else if (depth < MaxContainerDepth)
					Boxes (file, metaStart, boxEnd, problems, parent + "/meta", context, depth + 1);
			} else if (parent.EndsWith ("/ilst", StringComparison.Ordinal) && type is not ("free" or "skip" or "wide")) {
				if (depth < MaxContainerDepth)
					Boxes (file, at + header, boxEnd, problems, parent + "/" + type, context, depth + 1);
			} else if (type == "mdat")
				context.MediaData.Add ((at + header, boxEnd));
			else if (type is "stco" or "co64")
				ChunkOffsets (file, at, header, boxEnd, type, problems, parent, context);
			at = boxEnd;
		}
		if (at != end)
			problems.Add (Checks.Mp4BoxesShort, $"{(parent.Length == 0 ? "the file" : parent)} ends at {end}, but its boxes end at {at}");
	}

	static bool IsBoxType (string type) => type.Length == 4 && type.All (c => c is >= ' ' and <= '~');

	// A later box that cannot be a child of <paramref name="box"/>, at any offset, whose declared size fits the file.
	static int NextTopLevelBox (byte[] file, int from, int end, string box)
	{
		for (var at = from; at + 8 <= end; at++) {
			if (!Follows (box, file.AsSpan (at + 4, 4)))
				continue;
			var declared = BinaryPrimitives.ReadUInt32BigEndian (file.AsSpan (at));
			// A size that runs past the file is not a box. Text such as "See mdat" has a size in the billions.
			// A size of 0 inside moov is the four zero locale bytes before iTunes text, not a later box. A size of 0
			// after free or skip is the next top-level box.
			if ((declared == 0 && box != "moov") || (declared >= 8 && (long)at + declared <= end))
				return at;
			if (declared == 1 && at + 16 <= end && BinaryPrimitives.ReadUInt64BigEndian (file.AsSpan (at + 8)) is var wide && wide >= 16 && wide <= (ulong)(end - at))
				return at;
		}
		return -1;
	}

	// ISO/IEC 14496-12 §4.2 and §8.1: udta, meta, free, skip and wide live inside moov. mdat, moof and the file-level
	// boxes do not, so one of them after a size-0 moov means the moov was not the last box.
	static bool Follows (string box, ReadOnlySpan<byte> later) =>
		later.SequenceEqual ("mdat"u8) || later.SequenceEqual ("moof"u8) || later.SequenceEqual ("mfra"u8)
		|| later.SequenceEqual ("styp"u8) || later.SequenceEqual ("sidx"u8) || later.SequenceEqual ("ftyp"u8)
		|| (box != "moov" && later.SequenceEqual ("moov"u8));

	// An ISO meta box is a full box: version and flags come before its first child. A QuickTime meta box has none, and
	// its first child (hdlr, keys or ilst) starts at once.
	static bool QuickTimeMeta (byte[] file, int data, int end) =>
		data + 8 <= end && Encoding.Latin1.GetString (file, data + 4, 4) is "hdlr" or "keys" or "ilst" or "free";

	static void ChunkOffsets (byte[] file, int at, int header, int boxEnd, string type, Found problems, string parent, BoxContext context)
	{
		var width = type == "stco" ? 4 : 8;
		if (at + header + 8 > boxEnd) {
			problems.Add (Checks.Mp4OffsetsShort, $"{parent}/{type} at {at} is too short for its entry count");
			return;
		}
		var count = BinaryPrimitives.ReadUInt32BigEndian (file.AsSpan (at + header + 4));
		if ((ulong)header + 8 + (ulong)count * (ulong)width != (ulong)(boxEnd - at)) {
			problems.Add (Checks.Mp4OffsetCount, $"{parent}/{type} at {at} counts {count} entries; its size holds {(boxEnd - at - header - 8) / width}");
			return;
		}
		for (var i = 0; i < count; i++) {
			var entry = at + header + 8 + i * width;
			context.ChunkOffsets.Add (width == 4 ? BinaryPrimitives.ReadUInt32BigEndian (file.AsSpan (entry)) : BinaryPrimitives.ReadUInt64BigEndian (file.AsSpan (entry)));
		}
	}

	// FLAC format, METADATA_BLOCK_HEADER: a last-block flag and a 7-bit type in one byte, then a 24-bit length.
	static void Flac (byte[] file, int at, int end, Found problems)
	{
		var p = at + 4;
		var index = 0;
		var comments = 0;
		while (true) {
			if (p + 4 > end) {
				problems.Add (Checks.FlacPastFile, $"FLAC metadata runs past the file at {p}");
				return;
			}
			var last = (file[p] & 0x80) != 0;
			var type = file[p] & 0x7F;
			var length = (file[p + 1] << 16) | (file[p + 2] << 8) | file[p + 3];
			if (p + 4 + length > end) {
				problems.Add (Checks.FlacBlockTooLong, $"FLAC block {index} (type {type}) at {p} declares {length} bytes; {end - p - 4} follow");
				return;
			}
			if (index == 0 && (type != 0 || length != 34))
				problems.Add (Checks.FlacFirstBlock, $"the first FLAC block is type {type} of {length} bytes, not a 34-byte STREAMINFO");
			if (index > 0 && type == 0)
				problems.Add (Checks.FlacSecondStreamInfo, $"a second STREAMINFO at {p}");
			if (type == 127)
				problems.Add (Checks.FlacInvalidType, $"FLAC block type 127 (invalid) at {p}");
			var body = file.AsSpan (p + 4, length);
			if (type == 1 && body.ContainsAnyExcept ((byte)0))
				problems.Add (Checks.FlacPadding, $"the FLAC padding at {p} is not all zero");
			if (type == 3 && length % 18 != 0)
				problems.Add (Checks.FlacSeekTable, $"the FLAC SEEKTABLE at {p} is {length} bytes, not a multiple of 18");
			if (type == 4) {
				comments++;
				VorbisComment (body, problems, $"FLAC VORBIS_COMMENT at {p}");
			}
			if (type == 6)
				FlacPicture (body, problems, $"FLAC PICTURE at {p}");
			p += 4 + length;
			index++;
			if (last)
				break;
		}
		if (comments > 1)
			problems.Add (Checks.FlacTwoComments, $"{comments} VORBIS_COMMENT blocks; the format allows one");
	}

	// FLAC format, METADATA_BLOCK_PICTURE: type, MIME length and string, description length and string, width, height,
	// depth, colours, data length and data, all big-endian, filling the block.
	static void FlacPicture (ReadOnlySpan<byte> body, Found problems, string where)
	{
		var p = 0L;
		var type = Field (body, ref p);
		var mime = Field (body, ref p);
		p += mime;
		var description = Field (body, ref p);
		p += description;
		p += 16;
		var data = Field (body, ref p);
		if (p > body.Length || p + data != body.Length)
			problems.Add (Checks.FlacPictureLengths, $"{where}: the picture's lengths do not fill its block");
		if (body.Length >= 4 && type > 20)
			problems.Add (Checks.FlacPictureType, $"{where}: picture type {type} is not one the format defines");
	}

	// The 32-bit big-endian field at p, then p past it; uint.MaxValue past the end.
	static long Field (ReadOnlySpan<byte> body, ref long p)
	{
		var value = p >= 0 && p + 4 <= body.Length ? BinaryPrimitives.ReadUInt32BigEndian (body[(int)p..]) : uint.MaxValue;
		p += 4;
		return value;
	}

	// Vorbis I §5.2.1 (as FLAC carries it, without the framing bit): a vendor length and string, a comment count, then
	// each comment's length and "NAME=value" bytes, the name ASCII 0x20–0x7D without '='.
	static void VorbisComment (ReadOnlySpan<byte> body, Found problems, string where)
	{
		if (body.Length < 8) {
			problems.Add (Checks.VorbisShort, $"{where}: too short for a vendor string and a count");
			return;
		}
		var p = 4 + (long)BinaryPrimitives.ReadUInt32LittleEndian (body);
		if (p + 4 > body.Length) {
			problems.Add (Checks.VorbisVendor, $"{where}: the vendor string runs past the block");
			return;
		}
		var count = BinaryPrimitives.ReadUInt32LittleEndian (body[(int)p..]);
		p += 4;
		for (var i = 0u; i < count; i++) {
			if (p + 4 > body.Length) {
				problems.Add (Checks.VorbisCommentCount, $"{where}: comment {i} of {count} runs past the block");
				return;
			}
			var length = BinaryPrimitives.ReadUInt32LittleEndian (body[(int)p..]);
			if (p + 4 + length > body.Length) {
				problems.Add (Checks.VorbisCommentLength, $"{where}: comment {i} of {length} bytes runs past the block");
				return;
			}
			var comment = body.Slice ((int)p + 4, (int)length);
			var equals = comment.IndexOf ((byte)'=');
			if (equals <= 0 || comment[..equals].ContainsAnyExceptInRange ((byte)0x20, (byte)0x7D))
				problems.Add (Checks.VorbisFieldName, $"{where}: comment {i} has no valid field name");
			p += 4 + length;
		}
		if (p != body.Length)
			problems.Add (Checks.VorbisEnd, $"{where}: the comments end at {p}; the block holds {body.Length}");
	}

	// ASF specification §3.1: the Header Object (GUID, 64-bit size, 32-bit object count, reserved bytes 1 and 2), then
	// its objects (GUID, 64-bit size); §4.1 the Data Object after it; §3.2 the File Properties File Size.
	static void Asf (byte[] file, int at, int end, Found problems)
	{
		var headerSize = BinaryPrimitives.ReadUInt64LittleEndian (file.AsSpan (at + 16));
		var count = BinaryPrimitives.ReadUInt32LittleEndian (file.AsSpan (at + 24));
		if (file[at + 28] != 1 || file[at + 29] != 2)
			problems.Add (Checks.AsfReserved, $"the ASF header's reserved bytes are {file[at + 28]} and {file[at + 29]}, not 1 and 2");
		if (headerSize < 30 || !EbmlWalker.Fits (at, headerSize, end)) {
			problems.Add (Checks.AsfHeaderSize, $"the ASF header declares {headerSize} bytes; {end - at} follow");
			return;
		}
		var headerEnd = at + (int)headerSize;
		var p = at + 30;
		var objects = 0;
		var broadcast = false;
		while (p + 24 <= headerEnd) {
			var size = BinaryPrimitives.ReadUInt64LittleEndian (file.AsSpan (p + 16));
			if (size < 24 || !EbmlWalker.Fits (p, size, headerEnd)) {
				problems.Add (Checks.AsfObjectSize, $"the ASF header object at {p} declares {size} bytes; {headerEnd - p} are left in the header");
				return;
			}
			var guid = file.AsSpan (p, 16);
			if (guid.SequenceEqual (AsfFileProperties)) {
				if (size < 104)
					problems.Add (Checks.AsfObjectSize, $"the ASF File Properties at {p} is {size} bytes; its layout is 104");
				else {
					var fileSize = BinaryPrimitives.ReadUInt64LittleEndian (file.AsSpan (p + 40));
					broadcast = (BinaryPrimitives.ReadUInt32LittleEndian (file.AsSpan (p + 88)) & 1) != 0;
					if (!broadcast && fileSize != (ulong)file.Length)
						problems.Add (Checks.AsfFileSize, $"the ASF File Properties File Size is {fileSize}; the file is {file.Length} bytes");
				}
			}
			if (guid.SequenceEqual (AsfHeaderExtension)) {
				if (size < 46)
					problems.Add (Checks.AsfObjectSize, $"the ASF Header Extension at {p} is {size} bytes; its layout is 46");
				else {
					var dataSize = BinaryPrimitives.ReadUInt32LittleEndian (file.AsSpan (p + 42));
					if (dataSize != size - 46)
						problems.Add (Checks.AsfExtensionSize, $"the ASF Header Extension at {p} declares {dataSize} data bytes; it holds {size - 46}");
				}
			}
			if (guid.SequenceEqual (AsfContentDescription)) {
				if (size < 34)
					problems.Add (Checks.AsfObjectSize, $"the ASF Content Description at {p} is {size} bytes; its layout is 34");
				else {
					var lengths = 0UL;
					for (var i = 0; i < 5; i++)
						lengths += BinaryPrimitives.ReadUInt16LittleEndian (file.AsSpan (p + 24 + 2 * i));
					if (34 + lengths != size)
						problems.Add (Checks.AsfContentLengths, $"the ASF Content Description at {p} has lengths of {lengths} bytes in an object of {size}");
				}
			}
			if (guid.SequenceEqual (AsfExtendedContentDescription)) {
				if (size < 26)
					problems.Add (Checks.AsfObjectSize, $"the ASF Extended Content Description at {p} is {size} bytes; its layout is 26");
				else
					ExtendedContentDescription (file, p, (int)size, problems);
			}
			p += (int)size;
			objects++;
		}
		if (p != headerEnd)
			problems.Add (Checks.AsfObjectsShort, $"the ASF header objects end at {p}; the header at {headerEnd}");
		if (objects != count)
			problems.Add (Checks.AsfObjectCount, $"the ASF header counts {count} objects; it holds {objects}");
		if (headerEnd + 24 > end || !file.AsSpan (headerEnd, 16).SequenceEqual (AsfData)) {
			problems.Add (Checks.AsfNoData, $"no ASF Data Object after the header at {headerEnd}");
			return;
		}
		var dataSize64 = BinaryPrimitives.ReadUInt64LittleEndian (file.AsSpan (headerEnd + 16));
		// ASF §4.1: a broadcast Data Object may say size 0, meaning the 50-byte header and then bytes to the end of the file.
		if (broadcast && dataSize64 == 0 && headerEnd + 50 <= end)
			return;
		if (dataSize64 < 50 || !EbmlWalker.Fits (headerEnd, dataSize64, end)) {
			problems.Add (Checks.AsfDataSize, $"the ASF Data Object declares {dataSize64} bytes; {end - headerEnd} follow");
			return;
		}
		p = headerEnd + (int)dataSize64;
		while (p + 24 <= end) {
			var size = BinaryPrimitives.ReadUInt64LittleEndian (file.AsSpan (p + 16));
			if (size < 24 || !EbmlWalker.Fits (p, size, end)) {
				problems.Add (Checks.AsfTrailingObjectSize, $"the ASF object at {p} after the data declares {size} bytes; {end - p} follow");
				return;
			}
			p += (int)size;
		}
		if (p != end)
			problems.Add (Checks.AsfTrailingShort, $"the ASF objects end at {p}; the file at {end}");
	}

	// ASF specification §3.11: a descriptor count, then per descriptor a name length, a NUL-terminated UTF-16 name, a
	// value type, a value length and the value, filling the object.
	static void ExtendedContentDescription (byte[] file, int at, int size, Found problems)
	{
		var end = at + size;
		var count = BinaryPrimitives.ReadUInt16LittleEndian (file.AsSpan (at + 24));
		var p = at + 26;
		var read = 0;
		for (var i = 0; i < count; i++) {
			if (p + 2 > end)
				break;
			var nameLength = BinaryPrimitives.ReadUInt16LittleEndian (file.AsSpan (p));
			if (nameLength % 2 != 0 || nameLength < 2 || p + 2 + nameLength + 4 > end || file[p + 2 + nameLength - 1] != 0 || file[p + 2 + nameLength - 2] != 0)
				problems.Add (Checks.AsfDescriptorName, $"the ASF Extended Content Description descriptor {i} at {p} has no NUL-terminated UTF-16 name");
			p += 2 + nameLength;
			if (p + 4 > end)
				break;
			var valueLength = BinaryPrimitives.ReadUInt16LittleEndian (file.AsSpan (p + 2));
			p += 4 + valueLength;
			read++;
		}
		if (p != end || read != count)
			problems.Add (Checks.AsfDescriptorsEnd, p != end
				? $"the ASF Extended Content Description descriptors end at {p}; the object at {end}"
				: $"the ASF Extended Content Description counts {count} descriptors; {read} fill it");
	}

	// ID3v2.4.0 structure §3.1 and ID3v2.3.0 §3.1: "ID3", the version and revision, the flags, and a syncsafe size of
	// what follows the header (not the footer). Returns where the tag, footer included, ends.
	static int Id3v2 (byte[] file, int at, int limit, Found problems, string where)
	{
		var version = file[at + 3];
		var revision = file[at + 4];
		var flags = file[at + 5];
		if (file.AsSpan (at + 6, 4).ContainsAnyInRange ((byte)0x80, (byte)0xFF))
			problems.Add (Checks.Id3v2SizeNotSyncsafe, $"{where}: the tag size is not syncsafe");
		var size = Syncsafe (file, at + 6);
		var end = at + 10 + size;
		if (end > limit) {
			problems.Add (Checks.Id3v2TooLong, $"{where}: the tag declares {size} bytes; {limit - at - 10} follow");
			return limit;
		}
		var footer = version == 4 && (flags & 0x10) != 0;
		if (version is not (2 or 3 or 4)) {
			problems.Add (Checks.Id3v2Version, $"{where}: version 2.{version} is not one this checks");
			return end;
		}
		if (revision == 0xFF)
			problems.Add (Checks.Id3v2Revision, $"{where}: revision 255, which the format never uses");
		var undefined = version switch { 2 => 0x3F, 3 => 0x1F, _ => 0x0F };
		if ((flags & undefined) != 0)
			problems.Add (Checks.Id3v2HeaderFlags, $"{where}: header flags {flags:X2} set bits the version does not define");

		// v2.2 and v2.3 unsynchronise the whole tag after its header (ID3v2.3.0 §5); v2.4 unsynchronises frame data only,
		// and its frame sizes count the stored bytes.
		byte[] body = file[(at + 10)..end];
		if (version < 4 && (flags & 0x80) != 0)
			body = Deunsynchronise (body);
		if (version == 2 && (flags & 0x40) != 0)
			return end;

		var p = 0;
		if (version == 3 && (flags & 0x40) != 0) {
			if (body.Length < 4 || BinaryPrimitives.ReadUInt32BigEndian (body) < 6)
				problems.Add (Checks.Id3v2ExtendedHeader, $"{where}: the extended header is shorter than 6 bytes");
			p = body.Length >= 4 ? 4 + (int)Math.Min (BinaryPrimitives.ReadUInt32BigEndian (body), (uint)body.Length) : body.Length;
		}
		if (version == 4 && (flags & 0x40) != 0) {
			if (body.Length < 4 || body.AsSpan (0, 4).ContainsAnyInRange ((byte)0x80, (byte)0xFF) || Syncsafe (body, 0) < 6)
				problems.Add (Checks.Id3v2ExtendedHeader, $"{where}: the extended header is shorter than 6 bytes or its size is not syncsafe");
			p = body.Length >= 4 ? Syncsafe (body, 0) : body.Length;
		}
		if (p > body.Length) {
			problems.Add (Checks.Id3v2ExtendedHeader, $"{where}: the extended header runs past the tag");
			return footer ? end + 10 : end;
		}

		var idLength = version == 2 ? 3 : 4;
		var headerLength = version == 2 ? 6 : 10;
		var frames = 0;
		var seen = new HashSet<string> ();
		while (p + headerLength <= body.Length) {
			if (body[p] == 0) {
				if (body.AsSpan (p).ContainsAnyExcept ((byte)0))
					problems.Add (Checks.Id3v2Padding, $"{where}: the padding at {p} is not all zero");
				break;
			}
			var id = Encoding.Latin1.GetString (body, p, idLength);
			if (!id.All (c => c is >= 'A' and <= 'Z' or >= '0' and <= '9')) {
				problems.Add (Checks.Id3v2FrameId, $"{where}: no frame id at {p} ({Hex (body, p, idLength)})");
				break;
			}
			int frameSize;
			if (version == 2)
				frameSize = (body[p + 3] << 16) | (body[p + 4] << 8) | body[p + 5];
			else if (version == 3)
				frameSize = (int)Math.Min (BinaryPrimitives.ReadUInt32BigEndian (body.AsSpan (p + 4)), int.MaxValue);
			else {
				if (body.AsSpan (p + 4, 4).ContainsAnyInRange ((byte)0x80, (byte)0xFF))
					problems.Add (Checks.Id3v2FrameSizeNotSyncsafe, $"{where}: frame {id}'s size is not syncsafe");
				frameSize = Syncsafe (body, p + 4);
			}
			if ((long)p + headerLength + frameSize > body.Length) {
				problems.Add (Checks.Id3v2FrameTooLong, $"{where}: frame {id} at {p} declares {frameSize} bytes; {body.Length - p - headerLength} are left in the tag");
				break;
			}
			if (frameSize == 0)
				problems.Add (Checks.Id3v2EmptyFrame, $"{where}: frame {id} is empty; a frame holds at least one byte");
			var statusFlags = version == 2 ? 0 : body[p + 8];
			var formatFlags = version == 2 ? 0 : body[p + 9];
			if (version == 3 && ((statusFlags & 0x1F) != 0 || (formatFlags & 0x1F) != 0))
				problems.Add (Checks.Id3v2V23FrameFlags, $"{where}: frame {id} sets flags {statusFlags:X2}{formatFlags:X2} v2.3 does not define");
			if (version == 4 && ((statusFlags & 0x8F) != 0 || (formatFlags & 0xB0) != 0))
				problems.Add (Checks.Id3v2V24FrameFlags, $"{where}: frame {id} sets flags {statusFlags:X2}{formatFlags:X2} v2.4 does not define");
			if (version == 3 && V24Only.Contains (id))
				problems.Add (Checks.Id3v2V24OnlyFrame, $"{where}: frame {id}, which only v2.4 defines, in a v2.3 tag");
			if (version == 4 && V23Only.Contains (id))
				problems.Add (Checks.Id3v2V23OnlyFrame, $"{where}: frame {id}, which only v2.3 defines, in a v2.4 tag");
			var compressedOrEncrypted = version == 3 ? (formatFlags & 0xC0) != 0 : version == 4 && (formatFlags & 0x0C) != 0;
			if (version > 2 && !compressedOrEncrypted && frameSize > 0)
				TextEncoding (body.AsSpan (p + headerLength, frameSize), id, version, formatFlags, flags, problems, where);
			if (version > 2 && (id[0] == 'T' && id != "TXXX" || id[0] == 'W' && id is not ("WXXX" or "WCOM" or "WOAR") || SingleNonText.Contains (id)) && !seen.Add (id))
				problems.Add (Checks.Id3v2RepeatedFrame, $"{where}: frame {id}, which a tag holds once, appears again at {p}");
			frames++;
			p += headerLength + frameSize;
		}
		if (p < body.Length && body.Length - p < headerLength && body.AsSpan (p).ContainsAnyExcept ((byte)0))
			problems.Add (Checks.Id3v2Padding, $"{where}: {body.Length - p} bytes after the last frame are not zero padding");
		if (frames == 0)
			problems.Add (Checks.Id3v2NoFrame, $"{where}: the tag holds no frame; a tag holds at least one (ID3v2.4.0 structure §4, ID3v2.3.0 §3.3)");
		if (footer) {
			// The footer is ten bytes inside the range being checked. Bytes past that range are the next chunk, even
			// when they spell "3DI", and the declared end still includes the footer so a chunk that omitted it is short.
			if (end + 10 > limit || !Starts (file, end, "3DI"u8))
				problems.Add (Checks.Id3v2NoFooter, $"{where}: the footer flag is set, but no \"3DI\" footer follows at {end}");
			end += 10;
		}
		return end;
	}

	// ID3v2.4.0 frames §4.2 and ID3v2.3.0 §4.2: the frames that start with a text encoding byte, the encodings each
	// version defines (v2.3: 0 and 1; v2.4: 0 to 3), and a BOM before encoding 1's UTF-16 text.
	static void TextEncoding (ReadOnlySpan<byte> frame, string id, int version, int formatFlags, int tagFlags, Found problems, string where)
	{
		if (!(id[0] == 'T' || id is "COMM" or "USLT" or "APIC" or "WXXX" or "GEOB" or "USER" or "OWNE" or "COMR"))
			return;
		// ID3v2.3.0 §3.3.1: a grouping identity is one byte before the text. ID3v2.4.0 structure §4.1.2: the group
		// byte, then a 4-byte data length indicator. Neither byte is the text encoding.
		var at = 0;
		if (version == 4) {
			if ((formatFlags & 0x40) != 0)
				at++;
			if ((formatFlags & 0x01) != 0)
				at += 4;
		} else if ((formatFlags & 0x20) != 0) {
			at++;
		}
		if (at >= frame.Length)
			return;
		frame = frame[at..];
		// ID3v2.4.0 structure §6.1: unsynchronisation is per frame, and the tag flag means every frame. A UTF-16 BOM
		// FF FE is stored as FF 00 FE, which is a BOM once those inserted zeros are removed.
		if (version == 4 && ((formatFlags & 0x02) != 0 || (tagFlags & 0x80) != 0))
			frame = Deunsynchronise (frame.ToArray ());
		var encoding = frame[0];
		if (version == 3 && encoding > 1)
			problems.Add (Checks.Id3v2V23Encoding, $"{where}: frame {id} uses text encoding {encoding}; v2.3 defines 0 and 1");
		if (version == 4 && encoding > 3)
			problems.Add (Checks.Id3v2V24Encoding, $"{where}: frame {id} uses text encoding {encoding}; v2.4 defines 0 to 3");
		if (encoding == 1 && id[0] == 'T' && id != "TXXX" && frame.Length > 1 && !(frame.Length >= 3 && (frame[1] == 0xFF && frame[2] == 0xFE || frame[1] == 0xFE && frame[2] == 0xFF)))
			problems.Add (Checks.Id3v2NoBom, $"{where}: frame {id} holds UTF-16 text without a BOM");
	}

	static int Syncsafe (byte[] bytes, int at) => Kit.Syncsafe.ReadMasked (bytes.AsSpan (at, 4));

	// ID3v2.3.0 §5: a 0x00 after each 0xFF was inserted by unsynchronisation; dropping it restores the tag.
	static byte[] Deunsynchronise (byte[] body)
	{
		var restored = new List<byte> (body.Length);
		for (var i = 0; i < body.Length; i++) {
			restored.Add (body[i]);
			if (body[i] == 0xFF && i + 1 < body.Length && body[i + 1] == 0)
				i++;
		}
		return [.. restored];
	}

	// APEv2 specification: a 32-byte footer ("APETAGEX", version, tag size counting the items and the footer, item
	// count, flags, 8 reserved zero bytes) at the end, and a header of the same layout before the items when flag bit 31
	// says so; bit 29 marks the header. Returns where the tag, header included, starts.
	static int Ape (byte[] file, int from, int end, Found problems)
	{
		var footer = end - 32;
		var version = BinaryPrimitives.ReadUInt32LittleEndian (file.AsSpan (footer + 8));
		var size = BinaryPrimitives.ReadUInt32LittleEndian (file.AsSpan (footer + 12));
		var count = BinaryPrimitives.ReadUInt32LittleEndian (file.AsSpan (footer + 16));
		var flags = BinaryPrimitives.ReadUInt32LittleEndian (file.AsSpan (footer + 20));
		var where = $"APEv2 footer at {footer}";
		if (version is not (1000 or 2000))
			problems.Add (Checks.ApeVersion, $"{where}: version {version}, not 1000 or 2000");
		if (file.AsSpan (footer + 24, 8).ContainsAnyExcept ((byte)0))
			problems.Add (Checks.ApeReserved, $"{where}: the reserved bytes are not zero");
		if ((flags & 0x20000000) != 0)
			problems.Add (Checks.ApeFooterIsHeader, $"{where}: the footer's flags have the is-header bit");
		if (size < 32 || (long)end - size < from) {
			problems.Add (Checks.ApeTooLong, $"{where}: the tag declares {size} bytes; {end - from} are in the file");
			return end;
		}
		var itemsAt = end - (int)size;
		var hasHeader = (flags & 0x80000000) != 0;
		var start = itemsAt;
		if (hasHeader) {
			var header = itemsAt - 32;
			if (header < from || !Starts (file, header, "APETAGEX"u8))
				problems.Add (Checks.ApeNoHeader, $"{where}: the flags say a header precedes the items at {itemsAt}, but none does");
			else {
				start = header;
				var headerVersion = BinaryPrimitives.ReadUInt32LittleEndian (file.AsSpan (header + 8));
				var headerSize = BinaryPrimitives.ReadUInt32LittleEndian (file.AsSpan (header + 12));
				var headerCount = BinaryPrimitives.ReadUInt32LittleEndian (file.AsSpan (header + 16));
				var headerFlags = BinaryPrimitives.ReadUInt32LittleEndian (file.AsSpan (header + 20));
				if (headerVersion != version || headerSize != size || headerCount != count)
					problems.Add (Checks.ApeHeaderDiffers, $"{where}: the header at {header} says version {headerVersion}, size {headerSize}, {headerCount} items; the footer {version}, {size}, {count}");
				if ((headerFlags & 0x20000000) == 0)
					problems.Add (Checks.ApeHeaderNotHeader, $"{where}: the header at {header} has no is-header bit");
				if ((headerFlags & 0x80000000) == 0)
					problems.Add (Checks.ApeHeaderNoContains, $"{where}: the header at {header} has no contains-header bit");
				if (file.AsSpan (header + 24, 8).ContainsAnyExcept ((byte)0))
					problems.Add (Checks.ApeHeaderReserved, $"{where}: the header's reserved bytes are not zero");
			}
		} else if (itemsAt - 32 >= from && Starts (file, itemsAt - 32, "APETAGEX"u8))
			problems.Add (Checks.ApeUnflaggedHeader, $"{where}: a header precedes the items at {itemsAt}, but the flags say none does");

		var p = itemsAt;
		var items = 0u;
		var keys = new HashSet<string> (StringComparer.OrdinalIgnoreCase);
		while (p < footer && items < count) {
			if (p + 9 > footer) {
				problems.Add (Checks.ApeItemIntoFooter, $"{where}: item {items} at {p} runs into the footer");
				break;
			}
			var valueSize = BinaryPrimitives.ReadUInt32LittleEndian (file.AsSpan (p));
			var itemFlags = BinaryPrimitives.ReadUInt32LittleEndian (file.AsSpan (p + 4));
			var nul = file.AsSpan (p + 8, footer - p - 8).IndexOf ((byte)0);
			if (nul < 0) {
				problems.Add (Checks.ApeItemNoNul, $"{where}: item {items} at {p} has no NUL after its key");
				break;
			}
			var key = file.AsSpan (p + 8, nul);
			var keyText = Encoding.Latin1.GetString (key);
			if (key.Length is < 2 or > 255 || key.ContainsAnyExceptInRange ((byte)0x20, (byte)0x7E))
				problems.Add (Checks.ApeItemKey, $"{where}: item {items} at {p} has the key \"{keyText}\", not 2 to 255 ASCII characters");
			if (keyText.ToUpperInvariant () is "ID3" or "TAG" or "OGGS" or "MP+")
				problems.Add (Checks.ApeReservedKey, $"{where}: item key \"{keyText}\" is reserved");
			if (!keys.Add (keyText))
				problems.Add (Checks.ApeRepeatedKey, $"{where}: item key \"{keyText}\" appears again at {p}");
			if ((itemFlags & ~7u) != 0)
				problems.Add (Checks.ApeItemFlags, $"{where}: item \"{keyText}\" sets flags {itemFlags:X8} the format does not define");
			var valueAt = p + 8 + nul + 1;
			if ((long)valueAt + valueSize > footer) {
				problems.Add (Checks.ApeItemTooLong, $"{where}: item \"{keyText}\" declares {valueSize} bytes; {footer - valueAt} are left before the footer");
				break;
			}
			if (((itemFlags >> 1) & 3) == 0 && !System.Text.Unicode.Utf8.IsValid (file.AsSpan (valueAt, (int)valueSize)))
				problems.Add (Checks.ApeNotUtf8, $"{where}: text item \"{keyText}\" is not UTF-8");
			p = valueAt + (int)valueSize;
			items++;
		}
		if (p != footer || items != count)
			problems.Add (Checks.ApeItemsEnd, $"{where}: the items end at {p} after {items} of {count}; the footer is at {footer}");
		return start;
	}

	static byte[] Guid (string text) => new System.Guid (text).ToByteArray ();
}
