// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Text;
using TagLibSharp2.Asf;
using TagLibSharp2.Ogg;
using TagLibSharp2.Tests.Aac;
using TagLibSharp2.Tests.Asf;
using TagLibSharp2.Tests.Core;

namespace TagLibSharp2.Tests.Kit.Contracts;

/// <summary>
/// Every check <see cref="ContainerSizes"/> makes is held to an input it must find wrong: a well-formed file, then that
/// file with the one field the check reads broken. A check that stops firing fails its row, and a check with no row
/// fails <see cref="EveryCheck_HasARow"/>, so the checker cannot lose a check without a test noticing.
/// </summary>
[TestClass]
[TestCategory ("Kit")]
public sealed class ContainerSizesGuardTests
{
	/// <summary>One check, the well-formed file it starts from, and how that file is broken for it.</summary>
	sealed record Row (string Check, Func<byte[]> WellFormed, Func<byte[], byte[]> Break);

	static readonly Row[] Rows = [
		new (ContainerSizes.Checks.NoStructure, () => Fixture ("wav"), _ => new byte[16]),

		// RIFF, RF64, FORM and FRM8: a container size, the chunks inside it, and an ID3v2 tag in a chunk.
		new (ContainerSizes.Checks.FormTooLong, () => Fixture ("wav"), wav => Le32 (wav, 4, 100_000)),
		new (ContainerSizes.Checks.FormTrailing, () => Fixture ("wav"), wav => [.. wav, 1, 2, 3, 4]),
		new (ContainerSizes.Checks.ChunkTooLong, () => Fixture ("wav"), wav => Le32 (wav, 16, 100_000)),
		new (ContainerSizes.Checks.ChunksShort, () => Fixture ("wav"), wav => [.. Le32 (wav, 4, (uint)wav.Length - 8 + 2), 0, 0]),
		new (ContainerSizes.Checks.ChunkTagTooLong, () => Fixture ("aif.id3"), FooterFlagOnTheChunkTag),
		new (ContainerSizes.Checks.ChunkNotATag, () => Fixture ("wav"), _ => RiffWithChunk ("id3 ", [])),
		new (ContainerSizes.Checks.Rf64Size, Rf64, rf64 => Le32 (rf64, 4, 0)),
		new (ContainerSizes.Checks.Rf64NoDs64, Rf64, rf64 => Ascii (rf64, 12, "xs64")),
		new (ContainerSizes.Checks.Rf64TooLong, Rf64, rf64 => Le64 (rf64, 20, 100_000)),

		// DSF: the DSD chunk's fields, the fmt and data chunks, and the tag at the metadata pointer.
		new (ContainerSizes.Checks.DsfShort, () => Fixture ("dsf.bare"), dsf => dsf[..80]),
		new (ContainerSizes.Checks.DsfDsdSize, () => Fixture ("dsf.bare"), dsf => Le64 (dsf, 4, 29)),
		new (ContainerSizes.Checks.DsfTotal, () => Fixture ("dsf.bare"), dsf => Le64 (dsf, 12, (ulong)dsf.Length + 1)),
		new (ContainerSizes.Checks.DsfFmt, () => Fixture ("dsf.bare"), dsf => Ascii (dsf, 28, "fmx ")),
		new (ContainerSizes.Checks.DsfData, () => Fixture ("dsf.bare"), dsf => Ascii (dsf, 80, "datx")),
		new (ContainerSizes.Checks.DsfDataEnd, () => Fixture ("dsf.bare"), dsf => Le64 (dsf, 84, BinaryPrimitives.ReadUInt64LittleEndian (dsf.AsSpan (84)) + 2)),
		new (ContainerSizes.Checks.DsfPointer, () => Fixture ("dsf"), dsf => Le64 (dsf, 20, BinaryPrimitives.ReadUInt64LittleEndian (dsf.AsSpan (20)) - 1)),
		new (ContainerSizes.Checks.DsfTagEnd, () => Fixture ("dsf"), dsf => Le64 ([.. dsf, 0], 12, (ulong)dsf.Length + 1)),

		// Ogg: a page's length and CRC, and a stream's flags, sequence and packets across pages.
		new (ContainerSizes.Checks.OggNoPage, () => Fixture ("ogg"), ogg => [.. ogg, 1, 2, 3, 4]),
		new (ContainerSizes.Checks.OggPageTooLong, () => Fixture ("ogg"), ogg => ogg[..^1]),
		new (ContainerSizes.Checks.OggCrc, () => Fixture ("ogg"), ogg => Plus (ogg, 40, 1)),
		new (ContainerSizes.Checks.OggNoBos, Pages (OggPageFlags.BeginOfStream, OggPageFlags.EndOfStream), _ => Pages (OggPageFlags.None, OggPageFlags.EndOfStream) ()),
		new (ContainerSizes.Checks.OggLateBos, Pages (OggPageFlags.BeginOfStream, OggPageFlags.EndOfStream), _ => Pages (OggPageFlags.BeginOfStream, OggPageFlags.BeginOfStream | OggPageFlags.EndOfStream) ()),
		new (ContainerSizes.Checks.OggSequence, Pages (OggPageFlags.BeginOfStream, OggPageFlags.EndOfStream), _ => Pages (OggPageFlags.BeginOfStream, OggPageFlags.EndOfStream, secondSequence: 2) ()),
		new (ContainerSizes.Checks.OggAfterEos, Pages (OggPageFlags.BeginOfStream, OggPageFlags.EndOfStream), _ => Pages (OggPageFlags.BeginOfStream | OggPageFlags.EndOfStream, OggPageFlags.EndOfStream) ()),
		new (ContainerSizes.Checks.OggNoEos, Pages (OggPageFlags.BeginOfStream, OggPageFlags.EndOfStream), _ => Pages (OggPageFlags.BeginOfStream, OggPageFlags.None) ()),
		new (ContainerSizes.Checks.OggFalseContinuation, Pages (OggPageFlags.BeginOfStream, OggPageFlags.EndOfStream), _ => Pages (OggPageFlags.BeginOfStream, OggPageFlags.Continuation | OggPageFlags.EndOfStream) ()),
		new (ContainerSizes.Checks.OggMissedContinuation, Pages (OggPageFlags.BeginOfStream, OggPageFlags.EndOfStream), _ => Pages (OggPageFlags.BeginOfStream, OggPageFlags.EndOfStream, firstOpen: true) ()),
		new (ContainerSizes.Checks.OggEosOpen, Pages (OggPageFlags.BeginOfStream, OggPageFlags.EndOfStream), _ => Pages (OggPageFlags.BeginOfStream, OggPageFlags.EndOfStream, secondOpen: true) ()),

		// EBML: an element's ID, size and data, an unknown size, and a SeekHead's positions.
		new (ContainerSizes.Checks.EbmlNoId, () => Fixture ("mkv.bare"), mkv => [.. mkv, 0, 0]),
		new (ContainerSizes.Checks.EbmlNoSize, () => Fixture ("mkv.bare"), mkv => [.. mkv, 0xEC, 0]),
		new (ContainerSizes.Checks.EbmlUnknownSize, () => Fixture ("mkv.bare"), mkv => [.. mkv, 0xEC, 0xFF]),
		new (ContainerSizes.Checks.EbmlTooLong, () => Fixture ("mkv.bare"), mkv => Plus (mkv, 11, 1)),
		new (ContainerSizes.Checks.EbmlSeek, () => Matroska (20), _ => Matroska (19)),

		// ISO BMFF: a box size, the boxes inside a container, a chunk offset table and its offsets.
		new (ContainerSizes.Checks.Mp4BoxTooLong, () => Fixture ("m4a"), m4a => Be32 (m4a, 0, 100_000)),
		new (ContainerSizes.Checks.Mp4BoxesShort, () => Fixture ("m4a"), m4a => [.. m4a, 0, 0, 0, 0]),
		new (ContainerSizes.Checks.Mp4OffsetsShort, () => Movie (Stco (0, 1)), _ => Movie (TestBuilders.Mp4.CreateBox ("stco", new byte[4]))),
		new (ContainerSizes.Checks.Mp4OffsetCount, () => Movie (Stco (0, 1)), _ => Movie (Stco (0, 2))),
		new (ContainerSizes.Checks.Mp4Offset, () => Movie (Stco (0, 1)), _ => Movie (Stco (-1, 1))),

		// FLAC: the metadata block chain and the blocks the check reads inside.
		new (ContainerSizes.Checks.FlacPastFile, () => Flac (Comment ("TITLE=x")), _ => [.. "fLaC"u8, .. TestBuilders.Flac.CreateMetadataBlock (0, StreamInfo (), false)]),
		new (ContainerSizes.Checks.FlacBlockTooLong, () => Flac (Comment ("TITLE=x")), flac => Plus (flac, 43, 0x40)),
		new (ContainerSizes.Checks.FlacFirstBlock, () => Flac (Comment ("TITLE=x")), flac => Plus (flac, 4, 2)),
		new (ContainerSizes.Checks.FlacSecondStreamInfo, () => Flac (Comment ("TITLE=x")), _ => Flac (Block (0, new byte[34]), Comment ("TITLE=x"))),
		new (ContainerSizes.Checks.FlacInvalidType, () => Flac (Comment ("TITLE=x")), _ => Flac (Block (127, [1]), Comment ("TITLE=x"))),
		new (ContainerSizes.Checks.FlacPadding, () => Flac (Block (1, new byte[4])), _ => Flac (Block (1, [0, 1, 0, 0]))),
		new (ContainerSizes.Checks.FlacSeekTable, () => Flac (Block (3, new byte[18])), _ => Flac (Block (3, new byte[17]))),
		new (ContainerSizes.Checks.FlacTwoComments, () => Flac (Comment ("TITLE=x")), _ => Flac (Comment ("TITLE=x"), Comment ("TITLE=y"))),
		new (ContainerSizes.Checks.FlacPictureLengths, () => Flac (Picture (3)), flac => Be32 (flac, FlacSecondBlockBody + 4, 10)),
		new (ContainerSizes.Checks.FlacPictureType, () => Flac (Picture (3)), _ => Flac (Picture (21))),

		// A Vorbis comment, read inside a FLAC VORBIS_COMMENT block.
		new (ContainerSizes.Checks.VorbisShort, () => Flac (Comment ("TITLE=x")), _ => Flac (Block (4, [0, 0, 0, 0]))),
		new (ContainerSizes.Checks.VorbisVendor, () => Flac (Comment ("TITLE=x")), _ => Flac (Block (4, [100, 0, 0, 0, 0, 0, 0, 0]))),
		new (ContainerSizes.Checks.VorbisCommentCount, () => Flac (Comment ("TITLE=x")), _ => Flac (Block (4, [0, 0, 0, 0, 1, 0, 0, 0]))),
		new (ContainerSizes.Checks.VorbisCommentLength, () => Flac (Comment ("TITLE=x")), _ => Flac (Block (4, [0, 0, 0, 0, 1, 0, 0, 0, 50, 0, 0, 0, 1, 2]))),
		new (ContainerSizes.Checks.VorbisFieldName, () => Flac (Comment ("TITLE=x")), _ => Flac (Comment ("TITLEx"))),
		new (ContainerSizes.Checks.VorbisEnd, () => Flac (Comment ("TITLE=x")), _ => Flac (Block (4, [0, 0, 0, 0, 0, 0, 0, 0, 1, 2]))),

		// ASF: the Header Object, its objects, the Data Object and the objects after it.
		new (ContainerSizes.Checks.AsfReserved, () => Fixture ("wma"), wma => Plus (wma, 28, 1)),
		new (ContainerSizes.Checks.AsfHeaderSize, () => Fixture ("wma"), wma => Le64 (wma, 16, 100_000)),
		new (ContainerSizes.Checks.AsfObjectSize, () => Fixture ("wma"), wma => Le64 (wma, 46, 100_000)),
		new (ContainerSizes.Checks.AsfFileSize, () => Fixture ("wma"), wma => Le64 (wma, Guid (wma, AsfGuids.FilePropertiesObject) + 40, (ulong)wma.Length + 1)),
		new (ContainerSizes.Checks.AsfExtensionSize, Extended, wma => Plus (wma, Guid (wma, AsfGuids.HeaderExtensionObject) + 42, 1)),
		new (ContainerSizes.Checks.AsfContentLengths, () => Fixture ("wma"), wma => Plus (wma, Guid (wma, AsfGuids.ContentDescriptionObject) + 24, 2)),
		new (ContainerSizes.Checks.AsfObjectsShort, () => Fixture ("wma"), HeaderWithFourMoreBytes),
		new (ContainerSizes.Checks.AsfObjectCount, () => Fixture ("wma"), wma => Plus (wma, 24, 1)),
		new (ContainerSizes.Checks.AsfNoData, () => Fixture ("wma"), wma => Plus (wma, Guid (wma, AsfGuids.DataObject), 1)),
		new (ContainerSizes.Checks.AsfDataSize, () => Fixture ("wma"), wma => Le64 (wma, Guid (wma, AsfGuids.DataObject) + 16, 100_000)),
		new (ContainerSizes.Checks.AsfTrailingObjectSize, () => Fixture ("wma"), wma => [.. wma, .. new byte[16], .. BitConverter.GetBytes (100_000UL)]),
		new (ContainerSizes.Checks.AsfTrailingShort, () => Fixture ("wma"), wma => [.. wma, 1, 2, 3, 4]),
		new (ContainerSizes.Checks.AsfDescriptorName, ExtendedContent, wma => Le16 (wma, Guid (wma, AsfGuids.ExtendedContentDescriptionObject) + 26, 3)),
		new (ContainerSizes.Checks.AsfDescriptorsEnd, ExtendedContent, wma => Le16 (wma, Guid (wma, AsfGuids.ExtendedContentDescriptionObject) + 24, 0)),

		// ID3v2: the header, the extended header, each frame's id, size, flags and text, and the padding and footer.
		new (ContainerSizes.Checks.Id3v2NoStream, () => Fixture ("mp3.v24"), mp3 => Set (mp3, TagEnd (mp3), 0x12)),
		new (ContainerSizes.Checks.Id3v2SizeNotSyncsafe, () => Fixture ("mp3.v24"), mp3 => Set (mp3, 6, 0x80)),
		new (ContainerSizes.Checks.Id3v2TooLong, () => Fixture ("mp3.v24"), mp3 => Set (Set (mp3, 6, 0x7F), 7, 0x7F)),
		new (ContainerSizes.Checks.Id3v2Version, () => Fixture ("mp3.v24"), mp3 => Set (mp3, 3, 5)),
		new (ContainerSizes.Checks.Id3v2Revision, () => Fixture ("mp3.v24"), mp3 => Set (mp3, 4, 0xFF)),
		new (ContainerSizes.Checks.Id3v2HeaderFlags, () => Fixture ("mp3.v24"), mp3 => Set (mp3, 5, 0x01)),
		new (ContainerSizes.Checks.Id3v2ExtendedHeader, () => Fixture ("mp3.v24"), mp3 => Set (mp3, 5, 0x40)),
		new (ContainerSizes.Checks.Id3v2Padding, () => Fixture ("mp3.v24"), mp3 => Set (mp3, TagEnd (mp3) - 1, 1)),
		new (ContainerSizes.Checks.Id3v2FrameId, () => Fixture ("mp3.v24"), mp3 => Set (mp3, 10, (byte)'t')),
		new (ContainerSizes.Checks.Id3v2FrameSizeNotSyncsafe, () => Fixture ("mp3.v24"), mp3 => Set (mp3, 14, 0x80)),
		new (ContainerSizes.Checks.Id3v2FrameTooLong, () => Fixture ("mp3.v24"), mp3 => Set (Set (mp3, 14, 0x7F), 15, 0x7F)),
		new (ContainerSizes.Checks.Id3v2EmptyFrame, () => Mp3 (4, Text ("TIT2", 4)), _ => Mp3 (4, Frame ("TIT2", 4, []), Text ("TPE1", 4))),
		new (ContainerSizes.Checks.Id3v2V23FrameFlags, () => Fixture ("mp3.v23"), mp3 => Set (mp3, 18, 0x01)),
		new (ContainerSizes.Checks.Id3v2V24FrameFlags, () => Fixture ("mp3.v24"), mp3 => Set (mp3, 18, 0x01)),
		new (ContainerSizes.Checks.Id3v2V24OnlyFrame, () => Fixture ("mp3.v23"), mp3 => Ascii (mp3, 10, "TSOT")),
		new (ContainerSizes.Checks.Id3v2V23OnlyFrame, () => Fixture ("mp3.v24"), mp3 => Ascii (mp3, 10, "TYER")),
		new (ContainerSizes.Checks.Id3v2RepeatedFrame, () => Mp3 (4, Text ("TIT2", 4)), _ => Mp3 (4, Text ("TIT2", 4), Text ("TIT2", 4))),
		new (ContainerSizes.Checks.Id3v2NoFrame, () => Mp3 (4, Text ("TIT2", 4)), _ => Mp3 (4)),
		new (ContainerSizes.Checks.Id3v2NoFooter, () => Fixture ("mp3.v24"), mp3 => Set (mp3, 5, 0x10)),
		new (ContainerSizes.Checks.Id3v2V23Encoding, () => Fixture ("mp3.v23"), mp3 => Set (mp3, 20, 3)),
		new (ContainerSizes.Checks.Id3v2V24Encoding, () => Fixture ("mp3.v24"), mp3 => Set (mp3, 20, 4)),
		new (ContainerSizes.Checks.Id3v2NoBom, () => Mp3 (3, Frame ("TIT2", 3, [1, 0xFF, 0xFE, (byte)'A', 0])), _ => Mp3 (3, Frame ("TIT2", 3, [1, (byte)'A', 0, (byte)'B', 0]))),

		// APEv2: the footer and header fields, and each item's size, flags, key and value.
		new (ContainerSizes.Checks.ApeVersion, () => Fixture ("ape"), ape => Le32 (ape, ape.Length - 24, 1999)),
		new (ContainerSizes.Checks.ApeReserved, () => Fixture ("ape"), ape => Set (ape, ape.Length - 8, 1)),
		new (ContainerSizes.Checks.ApeFooterIsHeader, () => Fixture ("ape"), ape => Set (ape, ape.Length - 9, (byte)(ape[^9] | 0x20))),
		new (ContainerSizes.Checks.ApeTooLong, () => Fixture ("ape"), ape => Le32 (ape, ape.Length - 20, 100_000)),
		new (ContainerSizes.Checks.ApeNoHeader, () => Fixture ("ape"), ape => Set (ape, ApeHeader (ape), (byte)'X')),
		new (ContainerSizes.Checks.ApeHeaderDiffers, () => Fixture ("ape"), ape => Plus (ape, ApeHeader (ape) + 16, 1)),
		new (ContainerSizes.Checks.ApeHeaderNotHeader, () => Fixture ("ape"), ape => Set (ape, ApeHeader (ape) + 23, 0x80)),
		new (ContainerSizes.Checks.ApeHeaderNoContains, () => Fixture ("ape"), ape => Set (ape, ApeHeader (ape) + 23, 0x20)),
		new (ContainerSizes.Checks.ApeHeaderReserved, () => Fixture ("ape"), ape => Set (ape, ApeHeader (ape) + 24, 1)),
		new (ContainerSizes.Checks.ApeUnflaggedHeader, () => Fixture ("ape"), ape => Set (ape, ape.Length - 9, 0)),
		new (ContainerSizes.Checks.ApeItemIntoFooter, () => Ape (("Title", "x")), _ => ApeWithFourBytesBeforeTheFooter ()),
		new (ContainerSizes.Checks.ApeItemNoNul, () => Ape (("Title", "x")), _ => Ape ([TestBuilders.Ape.CreateItem ("Title"u8.ToArray (), 0, "xyz"u8.ToArray ())[..12]])),
		new (ContainerSizes.Checks.ApeItemKey, () => Ape (("Title", "x")), _ => Ape (("T", "x"))),
		new (ContainerSizes.Checks.ApeReservedKey, () => Ape (("Title", "x")), _ => Ape (("Tag", "x"))),
		new (ContainerSizes.Checks.ApeRepeatedKey, () => Ape (("Title", "x")), _ => Ape (("Title", "x"), ("TITLE", "y"))),
		new (ContainerSizes.Checks.ApeItemFlags, () => Ape (("Title", "x")), _ => Ape ([TestBuilders.Ape.CreateItem ("Title"u8.ToArray (), 8, "x"u8.ToArray ())])),
		new (ContainerSizes.Checks.ApeItemTooLong, () => Ape (("Title", "x")), _ => Ape ([TestBuilders.Ape.CreateItem ("Title"u8.ToArray (), 0, "x"u8.ToArray (), declaredValueSize: 100)])),
		new (ContainerSizes.Checks.ApeNotUtf8, () => Ape (("Title", "x")), _ => Ape ([TestBuilders.Ape.CreateItem ("Title"u8.ToArray (), 0, [0xFF])])),
		new (ContainerSizes.Checks.ApeItemsEnd, () => Fixture ("ape"), ape => Plus (Plus (ape, ape.Length - 16, 1), ApeHeader (ape) + 16, 1)),
	];

	public static IEnumerable<object[]> Checks () => Rows.Select (row => new object[] { row.Check });

	[TestMethod]
	[DynamicData (nameof (Checks))]
	public void Check_FindsItsFieldBroken_AndNothingInTheWellFormedFile (string check)
	{
		var row = Rows.Single (row => row.Check == check);
		var wellFormed = row.WellFormed ();
		Assert.IsEmpty (ContainerSizes.Problems (wellFormed), $"{check}: the file it starts from is not well-formed");

		var findings = ContainerSizes.Findings (row.Break ([.. wellFormed]));

		Assert.IsTrue (findings.Any (finding => finding.Check == check),
			$"{check} did not fire; the checker found: {string.Join ("; ", findings.Select (finding => $"{finding.Check}: {finding.Message}"))}");
	}

	[TestMethod]
	public void EveryCheck_HasARow ()
	{
		var rows = Rows.Select (row => row.Check).ToList ();

		CollectionAssert.AreEquivalent (ContainerSizes.Checks.All.ToList (), rows, "every check has exactly one row");
	}

	static byte[] Fixture (string name) => [.. FormatRegistry.Named (name).Bytes];

	static byte[] Set (byte[] bytes, int at, byte value)
	{
		bytes[at] = value;
		return bytes;
	}

	static byte[] Plus (byte[] bytes, int at, int by) => Set (bytes, at, (byte)(bytes[at] + by));

	static byte[] Ascii (byte[] bytes, int at, string text)
	{
		Encoding.ASCII.GetBytes (text).CopyTo (bytes, at);
		return bytes;
	}

	static byte[] Le16 (byte[] bytes, int at, ushort value)
	{
		BinaryPrimitives.WriteUInt16LittleEndian (bytes.AsSpan (at), value);
		return bytes;
	}

	static byte[] Le32 (byte[] bytes, int at, uint value)
	{
		BinaryPrimitives.WriteUInt32LittleEndian (bytes.AsSpan (at), value);
		return bytes;
	}

	static byte[] Be32 (byte[] bytes, int at, uint value)
	{
		BinaryPrimitives.WriteUInt32BigEndian (bytes.AsSpan (at), value);
		return bytes;
	}

	static byte[] Le64 (byte[] bytes, int at, ulong value)
	{
		BinaryPrimitives.WriteUInt64LittleEndian (bytes.AsSpan (at), value);
		return bytes;
	}

	// An ID3v2.4 tag that fills its chunk exactly, given a footer flag: it now claims 10 bytes past its chunk.
	static byte[] FooterFlagOnTheChunkTag (byte[] aiff)
	{
		var tag = aiff.AsSpan ().IndexOf ("ID3\u0004"u8);
		return Set (aiff, tag + 5, (byte)(aiff[tag + 5] | 0x10));
	}

	static byte[] RiffWithChunk (string id, byte[] payload)
	{
		var chunk = new byte[8 + payload.Length];
		Encoding.ASCII.GetBytes (id).CopyTo (chunk);
		BinaryPrimitives.WriteUInt32LittleEndian (chunk.AsSpan (4), (uint)payload.Length);
		payload.CopyTo (chunk, 8);
		var file = new byte[12 + chunk.Length];
		"RIFF"u8.CopyTo (file);
		BinaryPrimitives.WriteUInt32LittleEndian (file.AsSpan (4), (uint)(4 + chunk.Length));
		"WAVE"u8.CopyTo (file.AsSpan (8));
		chunk.CopyTo (file, 12);
		return file;
	}

	static byte[] Rf64 () =>
		TestBuilders.Riff.Rf64Form ("WAVE", TestBuilders.Riff.Chunk ("fmt ", TestBuilders.Wav.FmtPayload ()), TestBuilders.Riff.Chunk ("data", new byte[64]));

	// Two pages of one stream: the first with 10 bytes, or one open packet of 255 bytes; the second with 10 bytes, or a
	// packet left open by a lacing value of 255.
	static Func<byte[]> Pages (OggPageFlags first, OggPageFlags second, uint secondSequence = 1, bool firstOpen = false, bool secondOpen = false) => () => [
		.. TestBuilders.Ogg.CreatePage (firstOpen ? new byte[255] : new byte[10], 0, first, segmentTable: firstOpen ? [255] : null),
		.. TestBuilders.Ogg.CreatePage (secondOpen ? new byte[255] : new byte[10], secondSequence, second, segmentTable: secondOpen ? [255] : null)];

	// RFC 9559 §5.1.1: a SeekPosition counts from the Segment's data; the Info starts 20 bytes in, after the SeekHead.
	static byte[] Matroska (ulong infoPosition) => TestBuilders.Matroska.DocumentWithSegment (
		TestBuilders.Matroska.Master (0x114D9B74, TestBuilders.Matroska.SeekEntry (0x1549A966, infoPosition, 2)),
		TestBuilders.Matroska.Info ());

	// An ftyp, a moov whose stbl holds stco, and an mdat of 16 bytes; an offset relative to the mdat's data.
	static byte[] Movie (byte[] stco)
	{
		var ftyp = TestBuilders.Mp4.CreateFtyp ("M4A ");
		var moov = TestBuilders.Mp4.CreateBox ("moov", TestBuilders.Mp4.CreateBox ("trak", TestBuilders.Mp4.CreateBox ("mdia",
			TestBuilders.Mp4.CreateBox ("minf", TestBuilders.Mp4.CreateBox ("stbl", stco)))));
		return [.. ftyp, .. moov, .. TestBuilders.Mp4.CreateBox ("mdat", new byte[16])];
	}

	// An stco counting count entries and holding one, at the mdat's data plus fromData, in the layout Movie builds: the
	// ftyp, five box headers, this 20-byte stco and the mdat's header come before the data.
	static byte[] Stco (int fromData, uint count)
	{
		var offset = (uint)(TestBuilders.Mp4.CreateFtyp ("M4A ").Length + 8 * 5 + 20 + 8 + fromData);
		return TestBuilders.Mp4.CreateBox ("stco", [0, 0, 0, 0, .. BigEndian (count), .. BigEndian (offset)]);
	}

	static byte[] BigEndian (uint value)
	{
		var bytes = new byte[4];
		BinaryPrimitives.WriteUInt32BigEndian (bytes, value);
		return bytes;
	}

	// "fLaC", the STREAMINFO of the built FLAC fixture, then blocks, the last flagged last.
	static byte[] Flac (params (byte Type, byte[] Body)[] blocks)
	{
		byte[] file = [.. "fLaC"u8, .. TestBuilders.Flac.CreateMetadataBlock (0, StreamInfo (), blocks.Length == 0)];
		for (var i = 0; i < blocks.Length; i++)
			file = [.. file, .. TestBuilders.Flac.CreateMetadataBlock (blocks[i].Type, blocks[i].Body, i == blocks.Length - 1)];
		return [.. file, .. SpanSaveKit.Sound (64)];
	}

	static byte[] StreamInfo () => FormatRegistry.Named ("flac").Bytes.AsSpan (8, 34).ToArray ();

	static (byte, byte[]) Block (byte type, byte[] body) => (type, body);

	// Vorbis I §5.2.1: a vendor string, a count and each comment, as FLAC carries them.
	static (byte, byte[]) Comment (string comment)
	{
		var text = Encoding.UTF8.GetBytes (comment);
		byte[] body = [0, 0, 0, 0, 1, 0, 0, 0, .. BitConverter.GetBytes ((uint)text.Length), .. text];
		return (4, body);
	}

	// FLAC METADATA_BLOCK_PICTURE: type, "image/png", no description, 1x1x24, no colours, 4 bytes of data.
	static (byte, byte[]) Picture (uint type)
	{
		byte[] body = [.. BigEndian (type), .. BigEndian (9), .. "image/png"u8, .. BigEndian (0), .. BigEndian (1), .. BigEndian (1),
			.. BigEndian (24), .. BigEndian (0), .. BigEndian (4), 1, 2, 3, 4];
		return (6, body);
	}

	// Where the first block after STREAMINFO starts its body in a file Flac built: after "fLaC", STREAMINFO and its header.
	const int FlacSecondBlockBody = 4 + 4 + 34 + 4;

	static byte[] Extended () => AsfTestBuilder.CreateWmaFile (AsfTestBuilder.CreateHeaderExtensionObject ());

	static byte[] ExtendedContent () => AsfTestBuilder.CreateMinimalWmaWithExtended (album: "Album");

	static int Guid (byte[] wma, AsfGuid guid) => wma.AsSpan ().IndexOf (guid.Render ().Span);

	// The Header Object made 4 bytes longer, with 4 bytes that hold no object.
	static byte[] HeaderWithFourMoreBytes (byte[] wma)
	{
		var headerEnd = (int)BinaryPrimitives.ReadUInt64LittleEndian (wma.AsSpan (16));
		byte[] longer = [.. wma[..headerEnd], 0, 0, 0, 0, .. wma[headerEnd..]];
		return Le64 (longer, 16, (ulong)headerEnd + 4);
	}

	// Where the leading ID3v2 tag ends.
	static int TagEnd (byte[] mp3) => 10 + ((mp3[6] << 21) | (mp3[7] << 14) | (mp3[8] << 7) | mp3[9]);

	static byte[] Mp3 (byte version, params byte[][] frames) => [.. TestBuilders.Id3v2.CreateTag (version, frames), .. AacTestBuilder.Mp3Frames (4)];

	static byte[] Text (string id, byte version) => TestBuilders.Id3v2.CreateTextFrame (id, "x", version);

	static byte[] Frame (string id, byte version, byte[] body) => TestBuilders.Id3v2.CreateFrame (id, body, version);

	// A Monkey's Audio file with an APEv2 tag (header and footer) of items.
	static byte[] Ape (params (string Key, string Value)[] items) => Ape ([.. items.Select (item => TestBuilders.Ape.CreateItem (item.Key, item.Value))]);

	static byte[] Ape (byte[][] items) => [.. TestBuilders.MonkeysAudio.CreateMinimal (), .. TestBuilders.Ape.CreateTagFromItems (items)];

	// An item, then 4 bytes before the footer that hold none, counted as a second item by the header and the footer.
	static byte[] ApeWithFourBytesBeforeTheFooter ()
	{
		var file = Ape (("Title", "x"));
		var footer = file.Length - 32;
		byte[] longer = [.. file[..footer], 1, 2, 3, 4, .. file[footer..]];
		footer += 4;
		var header = ApeHeader (longer);
		foreach (var at in new[] { header, footer }) {
			Le32 (longer, at + 12, BinaryPrimitives.ReadUInt32LittleEndian (longer.AsSpan (at + 12)) + 4);
			Le32 (longer, at + 16, 2);
		}
		return longer;
	}

	// The first "APETAGEX": the header of a tag that has one.
	static int ApeHeader (byte[] file) => file.AsSpan ().IndexOf ("APETAGEX"u8);
}
