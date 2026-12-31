// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Reflection;
using System.Text;
using TagLibSharp2.Core;
using TagLibSharp2.Ogg;
using TagLibSharp2.Tests.Riff;

namespace TagLibSharp2.Tests.Kit.Contracts;

/// <summary>
/// Every file the contracts build, and every file a Kit builder builds with its defaults, is well-formed by its own
/// container's fields (<see cref="ContainerSizes"/>), so a builder that writes a size the bytes do not bear out fails
/// here, not as a library failure on a broken input.
/// </summary>
[TestClass]
[TestCategory ("Kit")]
public sealed class ContainerSizesTests
{
	/// <summary>
	/// The builders that build a malformed file by design, each with why, named with or without their parameter list. A
	/// builder with a required parameter is not called with defaults at all, so it is listed only when its name says it
	/// is malformed and a reader might expect it here.
	/// </summary>
	static readonly Dictionary<string, string> MalformedByDesign = new () {
		["TestBuilders.Dff.CreateWithUnpaddedSound(Int32)"] = "an odd sound chunk without its pad byte, for a render of an odd-length file",
		["TestBuilders.Id3v2.CreateEmptyTag"] = "an ID3v2 header with no frame, for a read of an empty tag",
		["TestBuilders.Opus.CreateFileWithoutBosFlag"] = "a first page without its BOS flag, for a read that refuses it",
		["AsfTestBuilder.CreateHeaderObject(Byte[][])"] = "an ASF Header Object alone, a structure and not a file",
		["TestBuilders.Id3v2.CreateTagV22(Byte[][])"] = "a tag of the frames it is given; called with none, as only this sweep does, it has none",
	};

	public static IEnumerable<object[]> Checked () =>
		FormatRegistry.Built.Where (fixture => ContainerSizes.KindOf (fixture.Bytes) is not null).Select (fixture => new object[] { fixture.Name });

	public static IEnumerable<object[]> CheckedBuilders () =>
		BuilderDefaults ().Where (builder => ContainerSizes.KindOf (builder.Bytes) is not null).Select (builder => new object[] { builder.Name });

	[TestMethod]
	[DynamicData (nameof (Checked))]
	public void BuiltFixture_IsWellFormedByItsContainerFields (string fixtureName)
	{
		var bytes = FormatRegistry.Named (fixtureName).Bytes;

		var problems = ContainerSizes.Problems (bytes);

		ContractRows.AssertNone (problems, $"{fixtureName} ({ContainerSizes.KindOf (bytes)})");
	}

	[TestMethod]
	[DynamicData (nameof (CheckedBuilders))]
	public void BuilderDefault_IsWellFormedByItsContainerFields (string builderName)
	{
		var bytes = BuilderDefaults ().Single (builder => builder.Name == builderName).Bytes;

		var problems = ContainerSizes.Problems (bytes);

		ContractRows.AssertNone (problems, $"{builderName} () ({ContainerSizes.KindOf (bytes)})");
	}

	[TestMethod]
	public void EveryBuilder_CalledWithDefaults_Builds ()
	{
		var failed = BuilderDefaults ().Where (builder => builder.Error is not null).Select (builder => $"{builder.Name}: {builder.Error}").ToList ();

		Assert.IsEmpty (failed, "builders that throw with their defaults:\n  " + string.Join ("\n  ", failed));
	}

	// RF64 is not a format the library reads, so no fixture or builder default holds it; the checks below hold the check.
	[TestMethod]
	public void EveryContainerKind_IsCheckedOnABuiltFileOrABuilderDefault ()
	{
		var seen = FormatRegistry.Built.Select (fixture => fixture.Bytes).Concat (BuilderDefaults ().Select (builder => builder.Bytes))
			.SelectMany (ContainerSizes.KindsOf).ToHashSet ();

		CollectionAssert.IsSubsetOf (ContainerSizes.Kinds.Where (kind => kind != "RF64").ToList (), seen.ToList ());
	}

	[TestMethod]
	public void MalformedByDesign_NamesBuildersThatExist ()
	{
		var names = BuilderMethods ().SelectMany (method => new[] { Name (method), Pending (Name (method)) }).ToHashSet ();

		CollectionAssert.IsSubsetOf (MalformedByDesign.Keys.ToList (), names.ToList ());
	}

	// One field of a well-formed file made wrong by one: the check must see it. A frame size one larger can still end in
	// the tag's padding, so a frame size is made one smaller.
	[TestMethod]
	[DataRow ("wav", 4, DisplayName = "RIFF size")]
	[DataRow ("wav", 16, DisplayName = "RIFF fmt chunk size")]
	[DataRow ("rf64", 20, DisplayName = "RF64 ds64 RIFF size")]
	[DataRow ("rf64", 28, DisplayName = "RF64 ds64 data size")]
	[DataRow ("aif", 7, DisplayName = "FORM size")]
	[DataRow ("dff.bare", 11, DisplayName = "FRM8 size")]
	[DataRow ("dsf.bare", 12, DisplayName = "DSF total file size")]
	[DataRow ("ogg", 40, DisplayName = "an Ogg page byte under its CRC")]
	[DataRow ("m4a", 3, DisplayName = "ftyp box size")]
	[DataRow ("mkv.bare", 11, DisplayName = "EBML header size")]
	[DataRow ("flac", 7, DisplayName = "FLAC STREAMINFO length")]
	[DataRow ("flac.picture", 45, DisplayName = "FLAC PICTURE block length")]
	[DataRow ("mp3.v24", 9, DisplayName = "ID3v2 tag size")]
	[DataRow ("mp3.v24", 17, -1, DisplayName = "ID3v2.4 frame size")]
	[DataRow ("mp3.v23", 17, -1, DisplayName = "ID3v2.3 frame size")]
	[DataRow ("wma.bare", 16, DisplayName = "ASF Header Object size")]
	[DataRow ("wma.bare", 24, DisplayName = "ASF header object count")]
	[DataRow ("wma.bare", -1, DisplayName = "ASF File Properties File Size")]
	[DataRow ("ape", -20, DisplayName = "APEv2 footer tag size")]
	[DataRow ("ape", -16, DisplayName = "APEv2 footer item count")]
	[DataRow ("aac.ape", -20, DisplayName = "APEv2 footer tag size after ADTS")]
	public void Check_SeesAFieldOffByOne (string fileName, int at, int by = 1)
	{
		var bytes = File (fileName);
		at = at switch {
			-1 => FilePropertiesFileSize (bytes),
			< 0 => bytes.Length + at,
			_ => at,
		};
		Assert.IsEmpty (ContainerSizes.Problems (bytes), $"{fileName} is not well-formed to start with");
		bytes[at] = (byte)(bytes[at] + by);

		var problems = ContainerSizes.Problems (bytes);

		Assert.IsNotEmpty (problems, $"{fileName} with byte {at} changed passed the check");
	}

	[TestMethod]
	[DataRow (true, false, ContainerSizes.Checks.OggMissedContinuation, DisplayName = "an open packet whose next page does not say it continues it")]
	[DataRow (false, true, ContainerSizes.Checks.OggFalseContinuation, DisplayName = "a page that says it continues a packet no page left open")]
	public void Check_SeesOggLacingThatDoesNotJoinItsPackets (bool firstEndsIn255, bool secondContinues, string check)
	{
		var second = (secondContinues ? OggPageFlags.Continuation : OggPageFlags.None) | OggPageFlags.EndOfStream;
		byte[] file = [
			.. TestBuilders.Ogg.CreatePage (new byte[255], 0, OggPageFlags.BeginOfStream, segmentTable: firstEndsIn255 ? [255] : [254, 1]),
			.. TestBuilders.Ogg.CreatePage (new byte[10], 1, second)];

		var findings = ContainerSizes.Findings (file);

		Assert.IsTrue (findings.Any (finding => finding.Check == check),
			string.Join ("; ", findings.Select (finding => finding.Check)));
	}

	[TestMethod]
	public void Check_TakesAPacketContinuedOnTheNextPage () =>
		Assert.IsEmpty (ContainerSizes.Problems ([
			.. TestBuilders.Ogg.CreatePage (new byte[255], 0, OggPageFlags.BeginOfStream, segmentTable: [255]),
			.. TestBuilders.Ogg.CreatePage (new byte[10], 1, OggPageFlags.Continuation | OggPageFlags.EndOfStream)]));

	// An ID3v1 tag has no size or count to get wrong: the check finds it by its "TAG" at the end, as a presence check.
	[TestMethod]
	public void Check_FindsTheTagsAroundTheBody () =>
		CollectionAssert.AreEqual (TagsAroundAnMp3, ContainerSizes.KindsOf (FormatRegistry.Named ("mp3.v24+v1").Bytes).ToArray ());

	static readonly string[] TagsAroundAnMp3 = ["ID3v2", "ID3v1"];

	[TestMethod]
	[DataRow (0u, 2u, false, true, DisplayName = "a gap in the page sequence numbers")]
	[DataRow (0u, 1u, true, true, DisplayName = "a BOS flag on a stream's second page")]
	[DataRow (0u, 1u, false, false, DisplayName = "no EOS page")]
	public void Check_SeesOggStreamFlagsThatDoNotFrameTheStream (uint firstSequence, uint secondSequence, bool secondBos, bool secondEos)
	{
		byte[] file = [
			.. TestBuilders.Ogg.CreatePage (new byte[10], firstSequence, OggPageFlags.BeginOfStream),
			.. TestBuilders.Ogg.CreatePage (new byte[10], secondSequence,
				(secondBos ? OggPageFlags.BeginOfStream : OggPageFlags.None) | (secondEos ? OggPageFlags.EndOfStream : OggPageFlags.None))];

		var problems = ContainerSizes.Problems (file);

		Assert.IsNotEmpty (problems);
	}

	[TestMethod]
	public void Check_TakesAWellFramedOggStream () =>
		Assert.IsEmpty (ContainerSizes.Problems ([
			.. TestBuilders.Ogg.CreatePage (new byte[10], 0, OggPageFlags.BeginOfStream),
			.. TestBuilders.Ogg.CreatePage (new byte[10], 1, OggPageFlags.EndOfStream)]));

	// RFC 9559 §5.1.1: a SeekPosition counts from the Segment's data; the Info here starts 20 bytes in, after the SeekHead.
	[TestMethod]
	[DataRow (20UL, true, DisplayName = "the SeekHead points at the Info")]
	[DataRow (19UL, false, DisplayName = "the SeekHead points one byte short of the Info")]
	public void Check_HoldsTheSeekHeadToTheElementsItNames (ulong position, bool wellFormed)
	{
		var file = TestBuilders.Matroska.DocumentWithSegment (
			TestBuilders.Matroska.Master (0x114D9B74, TestBuilders.Matroska.SeekEntry (0x1549A966, position, 2)),
			TestBuilders.Matroska.Info ());

		var problems = ContainerSizes.Problems (file);

		Assert.AreEqual (wellFormed, problems.Count == 0, string.Join ("; ", problems));
	}

	// ISO/IEC 14496-12 §8.7.5: a chunk offset is a file offset into media data.
	[TestMethod]
	[DataRow (0, true, DisplayName = "a chunk offset at the start of the mdat's data")]
	[DataRow (-1, false, DisplayName = "a chunk offset one byte before the mdat's data")]
	[DataRow (16, false, DisplayName = "a chunk offset past the mdat")]
	public void Check_HoldsEveryChunkOffsetInsideAnMdat (int fromData, bool wellFormed)
	{
		var ftyp = TestBuilders.Mp4.CreateFtyp ("M4A ");
		byte[] Moov (uint offset) => TestBuilders.Mp4.CreateBox ("moov", TestBuilders.Mp4.CreateBox ("trak", TestBuilders.Mp4.CreateBox ("mdia",
			TestBuilders.Mp4.CreateBox ("minf", TestBuilders.Mp4.CreateBox ("stbl", TestBuilders.Mp4.CreateChunkOffsetBox (offset))))));
		var dataAt = ftyp.Length + Moov (0).Length + 8;
		byte[] file = [.. ftyp, .. Moov ((uint)(dataAt + fromData)), .. TestBuilders.Mp4.CreateBox ("mdat", new byte[16])];

		var problems = ContainerSizes.Problems (file);

		Assert.AreEqual (wellFormed, problems.Count == 0, string.Join ("; ", problems));
	}

	// The timeout is a watchdog, not a bound on the work: a cursor that wraps walks the same boxes for ever, and a
	// minute is far from the milliseconds the check takes, so a loaded machine does not fail it (#382).
	[TestMethod]
	[Timeout (60_000)]
	public void Check_A64BitBoxSizeThatWrapsTheCursor_IsTooLong ()
	{
		// A 12-byte ftyp, then a largesize that makes at + size wrap to 0 in ulong arithmetic.
		byte[] file = [
			0, 0, 0, 12, 0x66, 0x74, 0x79, 0x70, 0, 0, 0, 0,
			0, 0, 0, 1, 0x66, 0x72, 0x65, 0x65, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xF4];

		var findings = ContainerSizes.Findings (file);

		Assert.IsTrue (findings.Any (finding => finding.Check == ContainerSizes.Checks.Mp4BoxTooLong),
			string.Join ("; ", findings.Select (finding => finding.Check)));
	}

	[TestMethod]
	public void Check_BytesAfterTheLastFrameThatAreNotAHeader_AreNotPadding ()
	{
		var tag = TestBuilders.Id3v2.CreateTag (4, TestBuilders.Id3v2.CreateTextFrame ("TIT2", "A", 4));
		tag[9] = (byte)(tag[9] + 1);
		byte[] file = [.. tag, 0xFF, 0xFF, 0xFB, 0x90, 0x00];

		var findings = ContainerSizes.Findings (file);

		Assert.IsTrue (findings.Any (finding => finding.Check == ContainerSizes.Checks.Id3v2Padding),
			string.Join ("; ", findings.Select (finding => $"{finding.Check}: {finding.Message}")));
	}

	[TestMethod]
	public void Check_AnRf64ThatEndsBeforeTheFile_ReportsTheTrailingBytes ()
	{
		var file = File ("rf64");
		Array.Resize (ref file, file.Length + 4);

		var findings = ContainerSizes.Findings (file);

		Assert.IsTrue (findings.Any (finding => finding.Check == ContainerSizes.Checks.FormTrailing),
			string.Join ("; ", findings.Select (finding => $"{finding.Check}: {finding.Message}")));
	}

	// OpenDML 1.02: a RIFF AVI form, then one or more RIFF AVIX forms. The extension is the file, not trailing junk.
	[TestMethod]
	public void OpenDml_AFollowingRiff_IsPartOfTheFile ()
	{
		var file = new AviTestBuilder { OpenDml = true, AvixFrames = 2 }.Build ();
		var first = 8 + BinaryPrimitives.ReadInt32LittleEndian (file.AsSpan (4));

		var findings = ContainerSizes.Findings (file);

		Assert.IsLessThan (file.Length, first, "the first form does not reach the extension");
		Assert.IsTrue (file.AsSpan (first).StartsWith ("RIFF"u8));
		Assert.IsFalse (findings.Any (finding => finding.Check == ContainerSizes.Checks.FormTrailing),
			string.Join ("\n", findings.Select (finding => finding.Message)));
	}

	// Bytes that spell TAG inside the AVIX form are media. The first form's size does not make them a tail.
	[TestMethod]
	public void OpenDml_TagBytesInsideTheExtension_AreNotAnId3v1Tail ()
	{
		var file = new AviTestBuilder { OpenDml = true, AvixFrames = 2 }.Build ();
		var first = 8 + BinaryPrimitives.ReadInt32LittleEndian (file.AsSpan (4));
		Assert.IsLessThan (file.Length - 128, first);
		file[^128] = (byte)'T';
		file[^127] = (byte)'A';
		file[^126] = (byte)'G';

		var kinds = ContainerSizes.KindOf (file);

		Assert.IsFalse (kinds!.Contains ("ID3v1", StringComparison.Ordinal), kinds);
	}

	// A pad byte is the one byte an odd RIFF size does not count. A byte after an even size is trailing, and a tag after it is a tail.
	[TestMethod]
	public void EvenRiff_AByteBeforeTheNextForm_DoesNotSwallowTheTagAfterIt ()
	{
		const int length = 256;
		var file = new byte[length];
		Encoding.ASCII.GetBytes ("RIFF").CopyTo (file);
		BinaryPrimitives.WriteUInt32LittleEndian (file.AsSpan (4), 4);
		Encoding.ASCII.GetBytes ("WAVE").CopyTo (file.AsSpan (8));
		file[12] = 0xAB;
		Encoding.ASCII.GetBytes ("RIFF").CopyTo (file.AsSpan (13));
		BinaryPrimitives.WriteUInt32LittleEndian (file.AsSpan (17), (uint)(length - 21));
		Encoding.ASCII.GetBytes ("WAVE").CopyTo (file.AsSpan (21));
		Encoding.ASCII.GetBytes ("TAG").CopyTo (file.AsSpan (length - 128));

		var findings = ContainerSizes.Findings (file);
		var kinds = ContainerSizes.KindOf (file);

		Assert.IsTrue (findings.Any (finding => finding.Check == ContainerSizes.Checks.FormTrailing), string.Join ("\n", findings.Select (finding => finding.Message)));
		Assert.Contains ("ID3v1", kinds!);
	}

	[TestMethod]
	public void OddRiff_APadBeforeTheNextForm_KeepsTheTagInsideTheExtension ()
	{
		const int length = 256;
		var file = new byte[length];
		Encoding.ASCII.GetBytes ("RIFF").CopyTo (file);
		BinaryPrimitives.WriteUInt32LittleEndian (file.AsSpan (4), 5);
		Encoding.ASCII.GetBytes ("WAVE").CopyTo (file.AsSpan (8));
		file[12] = 1;
		Encoding.ASCII.GetBytes ("RIFF").CopyTo (file.AsSpan (14));
		BinaryPrimitives.WriteUInt32LittleEndian (file.AsSpan (18), (uint)(length - 22));
		Encoding.ASCII.GetBytes ("WAVE").CopyTo (file.AsSpan (22));
		Encoding.ASCII.GetBytes ("TAG").CopyTo (file.AsSpan (length - 128));

		var findings = ContainerSizes.Findings (file);
		var kinds = ContainerSizes.KindOf (file);

		Assert.IsFalse (findings.Any (finding => finding.Check == ContainerSizes.Checks.FormTrailing), string.Join ("\n", findings.Select (finding => finding.Message)));
		Assert.IsFalse (kinds!.Contains ("ID3v1", StringComparison.Ordinal), kinds);
	}

	[TestMethod]
	[DataRow ("RIFF", "WAVE", false, "id3 ", 0)]
	[DataRow ("RIFF", "WAVE", false, "ID32", 10)]
	[DataRow ("FORM", "AIFF", true, "ID3 ", 0)]
	public void Id3Chunk_ThatHoldsNoTag_IsReported (string form, string type, bool bigEndian, string chunk, int payload)
	{
		var file = FormWithChunk (form, type, bigEndian, chunk, new byte[payload]);

		var findings = ContainerSizes.Findings (file);

		Assert.IsTrue (findings.Any (finding => finding.Check == ContainerSizes.Checks.ChunkNotATag),
			string.Join ("\n", findings.Select (finding => $"{finding.Check}: {finding.Message}")));
	}

	[TestMethod]
	public void Extent_AFooterThatRunsPastTheFile_StaysInsideIt ()
	{
		byte[] file = "ID3\u0004\0\u0010\0\0\0\0"u8.ToArray ();

		var (start, end, _) = ContainerSizes.Extent (file);

		Assert.IsLessThanOrEqualTo (end, start, $"{start}..{end}");
		Assert.IsLessThanOrEqualTo (file.Length, end);
		_ = file.AsSpan (start, end - start).ToArray ();
		Assert.IsTrue (ContainerSizes.Findings (file).Any (finding => finding.Check == ContainerSizes.Checks.Id3v2NoFooter));
	}

	static byte[] FormWithChunk (string form, string type, bool bigEndian, string chunk, byte[] payload)
	{
		var pad = (payload.Length & 1) == 1 ? 1 : 0;
		var body = new byte[4 + 8 + payload.Length + pad];
		Encoding.Latin1.GetBytes (type).CopyTo (body);
		Encoding.Latin1.GetBytes (chunk).CopyTo (body, 4);
		Write32 (body, 8, (uint)payload.Length, bigEndian);
		payload.CopyTo (body, 12);
		var file = new byte[8 + body.Length];
		Encoding.Latin1.GetBytes (form).CopyTo (file);
		Write32 (file, 4, (uint)body.Length, bigEndian);
		body.CopyTo (file, 8);
		return file;
	}

	static void Write32 (byte[] file, int at, uint value, bool bigEndian)
	{
		if (bigEndian)
			BinaryPrimitives.WriteUInt32BigEndian (file.AsSpan (at), value);
		else
			BinaryPrimitives.WriteUInt32LittleEndian (file.AsSpan (at), value);
	}

	[TestMethod]
	public void SavedOutput_ListsEveryProblem ()
	{
		var pages = Enumerable.Range (0, 13).Select (i => {
			var flags = i == 0 ? OggPageFlags.BeginOfStream : i == 12 ? OggPageFlags.EndOfStream : OggPageFlags.None;
			return TestBuilders.Ogg.CreatePage (new byte[4], (uint)i, flags);
		}).ToArray ();
		var source = pages.SelectMany (page => page).ToArray ();
		var written = pages.Select (page => {
			var copy = (byte[])page.Clone ();
			copy[22] ^= 1;
			return copy;
		}).SelectMany (page => page).ToArray ();

		var error = Assert.ThrowsExactly<SavedOutputException> (() => SavedOutput.Check (source, written));

		Assert.IsGreaterThanOrEqualTo (13, error.Message.Split ('\n').Count (line => line.StartsWith ("  ", StringComparison.Ordinal)));
	}

	// A source damaged by another writer (a page whose CRC is wrong) saved with a longer first page: the damaged page
	// moves 4 bytes, so its message names another offset, but it is the same problem, inherited, not the save's.
	[TestMethod]
	public void SavedOutput_InheritedProblemThatMoves_IsNotNew ()
	{
		var source = OggPages (firstPayload: 4, damaged: [5]);
		var written = OggPages (firstPayload: 8, damaged: [5]);

		SavedOutput.Check (source, written);
	}

	// The save damaged a second page: one CRC problem more than the source had is the save's.
	[TestMethod]
	public void SavedOutput_OneMoreProblemOfAnInheritedCheck_IsNew ()
	{
		var source = OggPages (firstPayload: 4, damaged: [5]);
		var written = OggPages (firstPayload: 8, damaged: [5, 9]);

		var error = Assert.ThrowsExactly<SavedOutputException> (() => SavedOutput.Check (source, written));

		Assert.Contains ("the page at 292", error.Message);
	}

	static byte[] OggPages (int firstPayload, int[] damaged) =>
		Enumerable.Range (0, 13).SelectMany (i => {
			var flags = i == 0 ? OggPageFlags.BeginOfStream : i == 12 ? OggPageFlags.EndOfStream : OggPageFlags.None;
			var page = TestBuilders.Ogg.CreatePage (new byte[i == 0 ? firstPayload : 4], (uint)i, flags);
			if (damaged.Contains (i))
				page[22] ^= 1;
			return page;
		}).ToArray ();

	[TestMethod]
	public void Check_ADataObjectShorterThanItsHeader_IsTooShort ()
	{
		var wma = (byte[])FormatRegistry.Named ("wma").Bytes.Clone ();
		var guid = new Guid ("75B22636-668E-11CF-A6D9-00AA0062CE6C").ToByteArray ();
		var at = wma.AsSpan ().IndexOf (guid);
		System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian (wma.AsSpan (at + 16), 24);

		var findings = ContainerSizes.Findings (wma);

		Assert.IsTrue (findings.Any (finding => finding.Check == ContainerSizes.Checks.AsfDataSize),
			string.Join ("; ", findings.Select (finding => finding.Check)));
	}

	[TestMethod]
	public void Check_ATruncated64BitBox_ReportsTheBoxIsTooLong ()
	{
		// size == 1 means a 64-bit size follows the type, and these 12 bytes stop in the middle of it.
		byte[] file = [0, 0, 0, 1, 0x66, 0x74, 0x79, 0x70, 0, 0, 0, 0];

		var findings = ContainerSizes.Findings (file);

		Assert.IsTrue (findings.Any (finding => finding.Check == ContainerSizes.Checks.Mp4BoxTooLong),
			string.Join ("; ", findings.Select (finding => finding.Check)));
	}

	[TestMethod]
	[DataRow (3, (byte)0x20, "05", DisplayName = "a v2.3 grouping byte is not the text encoding")]
	[DataRow (4, (byte)0x40, "05", DisplayName = "a v2.4 grouping byte is not the text encoding")]
	[DataRow (4, (byte)0x01, "04000001", DisplayName = "a v2.4 data-length indicator is not the text encoding")]
	public void Check_ATextFrameWithAFlagPrefix_DoesNotReadThePrefixAsTheEncoding (int version, byte formatFlags, string prefixHex)
	{
		var text = new byte[] { 0x00, (byte)'A' };
		var frame = TestBuilders.Id3v2.CreateFrame ("TIT2", [.. Convert.FromHexString (prefixHex), .. text], (byte)version, formatFlags: formatFlags);
		byte[] file = [.. TestBuilders.Id3v2.CreateTag ((byte)version, frame), 0xFF, 0xFB, 0x90, 0x00];

		var findings = ContainerSizes.Findings (file);

		Assert.IsFalse (findings.Any (finding => finding.Check is ContainerSizes.Checks.Id3v2V23Encoding or ContainerSizes.Checks.Id3v2V24Encoding),
			string.Join ("; ", findings.Select (finding => $"{finding.Check}: {finding.Message}")));
	}

	[TestMethod]
	[DataRow (false, DisplayName = "a frame whose unsynchronisation flag is set")]
	[DataRow (true, DisplayName = "a tag whose header says every frame is unsynchronised")]
	public void Check_AnUnsynchronisedV24Utf16Bom_IsNotMissing (bool tagFlag)
	{
		// A UTF-16 LE BOM is FF FE. Unsynchronisation stores it as FF 00 FE (ID3v2.4.0 structure §6.1).
		var frame = TestBuilders.Id3v2.CreateFrame ("TIT2", [1, 0xFF, 0x00, 0xFE, (byte)'A', 0], 4, formatFlags: tagFlag ? (byte)0 : (byte)0x02);
		var tag = TestBuilders.Id3v2.CreateTag (4, frame);
		if (tagFlag)
			tag[5] = (byte)(tag[5] | 0x80);
		byte[] file = [.. tag, 0xFF, 0xFB, 0x90, 0x00];

		var findings = ContainerSizes.Findings (file);

		Assert.IsFalse (findings.Any (finding => finding.Check == ContainerSizes.Checks.Id3v2NoBom),
			string.Join ("; ", findings.Select (finding => $"{finding.Check}: {finding.Message}")));
	}

	[TestMethod]
	public void Check_AFooterPastTheChunk_IsMissingEvenWhenTheNextBytesSay3DI ()
	{
		var tag = TestBuilders.Id3v2.CreateTag (4, TestBuilders.Id3v2.CreateTextFrame ("TIT2", "A", 4));
		tag[5] = (byte)(tag[5] | 0x10);
		var size = new byte[4];
		System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian (size, (uint)tag.Length);
		// The ten bytes after the chunk spell a footer the chunk does not hold.
		byte[] form = [.. "FORM"u8, 0, 0, 0, 0, .. "AIFF"u8, .. "ID3 "u8, .. size, .. tag, .. "3DI"u8, 0, 0, 0, 0, 0, 0, 0];
		System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian (form.AsSpan (4), (uint)(form.Length - 8));

		var findings = ContainerSizes.Findings (form);

		Assert.IsTrue (findings.Any (finding => finding.Check == ContainerSizes.Checks.Id3v2NoFooter),
			string.Join ("; ", findings.Select (finding => $"{finding.Check}: {finding.Message}")));
	}

	[TestMethod]
	public void Payload_AnElementaryVideoStreamAndAdif_AreStreams ()
	{
		Assert.IsNotNull (SavedOutput.Payload ([0, 0, 1, 0xB3, .. new byte[16]]));
		Assert.IsNotNull (SavedOutput.Payload ([.. "ADIF"u8.ToArray (), .. new byte[16]]));
	}

	[TestMethod]
	public void Check_AnId3TagThenAdif_IsAStream ()
	{
		byte[] file = [.. "ID3\u0004\0\0\0\0\0\0"u8.ToArray (), .. "ADIF"u8.ToArray (), .. new byte[8]];

		var findings = ContainerSizes.Findings (file);

		Assert.IsFalse (findings.Any (finding => finding.Check == ContainerSizes.Checks.Id3v2NoStream),
			string.Join ("; ", findings.Select (finding => finding.Message)));
	}

	[TestMethod]
	[DataRow (3)]
	[DataRow (4)]
	public void Check_AnExtendedHeaderShorterThanSixBytes_IsReported (int version)
	{
		byte[] tag = [(byte)'I', (byte)'D', (byte)'3', (byte)version, 0, 0x40, 0, 0, 0, 4, 0, 0, 0, 0];

		var findings = ContainerSizes.Findings (tag);

		Assert.IsTrue (findings.Any (finding => finding.Check == ContainerSizes.Checks.Id3v2ExtendedHeader),
			string.Join ("; ", findings.Select (finding => finding.Message)));
	}

	[TestMethod]
	public void Check_AFreeBoxInsideIlst_IsPadding ()
	{
		var file = TestBuilders.Mp4.CreateWithIlstAtoms (TestBuilders.Mp4.CreateBox ("free", new byte[4]));

		var findings = ContainerSizes.Findings (file);

		Assert.IsFalse (findings.Any (finding => finding.Check == ContainerSizes.Checks.Mp4BoxesShort),
			string.Join ("; ", findings.Select (finding => $"{finding.Check}: {finding.Message}")));
	}

	[TestMethod]
	public void Check_AFormSizeOneShortOfAnEvenFile_IsTrailing ()
	{
		var file = (byte[])FormatRegistry.Named ("wav").Bytes.Clone ();
		var size = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian (file.AsSpan (4));
		System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian (file.AsSpan (4), size - 1);

		var findings = ContainerSizes.Findings (file);

		Assert.IsTrue (findings.Any (finding => finding.Check == ContainerSizes.Checks.FormTrailing),
			string.Join ("; ", findings.Select (finding => finding.Check)));
	}

	[TestMethod]
	public void Check_AFormShorterThanItsType_IsTrailing ()
	{
		byte[] file = [.. "RIFF"u8.ToArray (), 3, 0, 0, 0, .. "WAVE"u8.ToArray ()];

		var findings = ContainerSizes.Findings (file);

		Assert.IsTrue (findings.Any (finding => finding.Check == ContainerSizes.Checks.FormTrailing),
			string.Join ("; ", findings.Select (finding => finding.Message)));
	}

	[TestMethod]
	public void Check_AFewBytesAfterAnId3Tag_AreNotAStream ()
	{
		byte[] file = [.. "ID3\u0004\0\0\0\0\0\0"u8.ToArray (), 0x12, 0x34, 0x56, 0x78];

		var findings = ContainerSizes.Findings (file);

		Assert.IsTrue (findings.Any (finding => finding.Check == ContainerSizes.Checks.Id3v2NoStream),
			string.Join ("; ", findings.Select (finding => finding.Message)));
	}

	[TestMethod]
	public void Check_ANonSyncsafeExtendedHeaderSize_IsReported ()
	{
		byte[] tag = [(byte)'I', (byte)'D', (byte)'3', 4, 0, 0x40, 0, 0, 0, 6, 0, 0, 0, 0x86, 1, 0];

		var findings = ContainerSizes.Findings (tag);

		Assert.IsTrue (findings.Any (finding => finding.Check == ContainerSizes.Checks.Id3v2ExtendedHeader),
			string.Join ("; ", findings.Select (finding => finding.Message)));
	}

	[TestMethod]
	public void Check_AnOddFormSize_CountsThePadByteWithItsLastChunk ()
	{
		// RIFF size 15 is the form type, one chunk header and 3 data bytes. The pad byte follows and is not in the size.
		var file = new byte[24];
		"RIFF"u8.CopyTo (file);
		file[4] = 15;
		"WAVE"u8.CopyTo (file.AsSpan (8));
		"data"u8.CopyTo (file.AsSpan (12));
		file[16] = 3;

		var findings = ContainerSizes.Findings (file);

		Assert.IsFalse (findings.Any (finding => finding.Check is ContainerSizes.Checks.ChunksShort or ContainerSizes.Checks.ChunkTooLong or ContainerSizes.Checks.FormTrailing),
			string.Join ("; ", findings.Select (finding => $"{finding.Check}: {finding.Message}")));
	}

	[TestMethod]
	public void Check_ASeekPositionBeforeItsId_NamesThatElement ()
	{
		var seek = TestBuilders.Matroska.Master (0x4DBB,
			TestBuilders.Matroska.Element (0x53AC, TestBuilders.Matroska.FixedWidth (20, 2)),
			TestBuilders.Matroska.Element (0x53AB, Nesting.EbmlId (0x1549A966)));
		var file = TestBuilders.Matroska.DocumentWithSegment (TestBuilders.Matroska.Master (0x114D9B74, seek), TestBuilders.Matroska.Info ());

		var findings = ContainerSizes.Findings (file);

		Assert.IsFalse (findings.Any (finding => finding.Check == ContainerSizes.Checks.EbmlSeek),
			string.Join ("; ", findings.Select (finding => finding.Message)));
	}

	[TestMethod]
	public void Check_ASeekWithoutAnId_DoesNotReuseThePreviousOne ()
	{
		var head = TestBuilders.Matroska.Master (0x114D9B74,
			TestBuilders.Matroska.SeekEntry (0x1549A966, 20, 2),
			TestBuilders.Matroska.Master (0x4DBB, TestBuilders.Matroska.Element (0x53AC, TestBuilders.Matroska.FixedWidth (0, 2))));
		var file = TestBuilders.Matroska.DocumentWithSegment (head, TestBuilders.Matroska.Info ());

		var findings = ContainerSizes.Findings (file);

		Assert.IsTrue (findings.Any (finding => finding.Message.Contains ("has no SeekID", StringComparison.Ordinal)),
			string.Join ("; ", findings.Select (finding => finding.Message)));
	}

	[TestMethod]
	public void Check_ASeekPositionThatWraps_IsPastTheFile ()
	{
		var probe = TestBuilders.Matroska.DocumentWithSegment (
			TestBuilders.Matroska.Master (0x114D9B74, TestBuilders.Matroska.SeekEntry (0x1A45DFA3, 0, 8)),
			TestBuilders.Matroska.Info ());
		var segmentAt = probe.AsSpan ().IndexOf (new byte[] { 0x18, 0x53, 0x80, 0x67 });
		var sizeLength = probe[segmentAt + 4] switch { >= 0x80 => 1, >= 0x40 => 2, >= 0x20 => 3, >= 0x10 => 4, _ => 8 };
		var position = unchecked((ulong)-(segmentAt + 4 + sizeLength));
		var file = TestBuilders.Matroska.DocumentWithSegment (
			TestBuilders.Matroska.Master (0x114D9B74, TestBuilders.Matroska.SeekEntry (0x1A45DFA3, position, 8)),
			TestBuilders.Matroska.Info ());

		var findings = ContainerSizes.Findings (file);

		Assert.IsTrue (findings.Any (finding => finding.Check == ContainerSizes.Checks.EbmlSeek && finding.Message.Contains ("past the file", StringComparison.Ordinal)),
			string.Join ("; ", findings.Select (finding => finding.Message)));
	}

	[TestMethod]
	public void Check_AContentDescriptionShorterThanItsLayout_IsReported ()
	{
		var wma = (byte[])FormatRegistry.Named ("wma").Bytes.Clone ();
		var guid = new Guid ("75B22633-668E-11CF-A6D9-00AA0062CE6C").ToByteArray ();
		var at = wma.AsSpan ().IndexOf (guid);
		Assert.IsGreaterThanOrEqualTo (0, at);
		System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian (wma.AsSpan (at + 16), 24);

		var findings = ContainerSizes.Findings (wma);

		Assert.IsTrue (findings.Any (finding => finding.Message.Contains ("Content Description", StringComparison.Ordinal) && finding.Message.Contains ("layout is 34", StringComparison.Ordinal)),
			string.Join ("; ", findings.Select (finding => finding.Message)));
	}

	static byte[] File (string name) => name switch {
		"rf64" => TestBuilders.Riff.Rf64Form ("WAVE", TestBuilders.Riff.Chunk ("fmt ", TestBuilders.Wav.FmtPayload ()), TestBuilders.Riff.Chunk ("data", new byte[64])),
		_ => [.. FormatRegistry.Named (name).Bytes],
	};

	// ASF §3.2: the File Properties Object's File Size, 40 bytes into the object.
	static int FilePropertiesFileSize (byte[] wma) =>
		wma.AsSpan ().IndexOf (new Guid ("8CABDCA1-A947-11CF-8EE4-00C00C205365").ToByteArray ()) + 40;

	// A builder's name without its parameter list.
	static string Pending (string name) => name.IndexOf ('(') is var at and > 0 ? name[..at] : name;

	sealed record Built (string Name, byte[] Bytes, string? Error);

	static readonly Lazy<List<Built>> Defaults = new (() => [.. BuilderMethods ()
		.Where (method => !MalformedByDesign.ContainsKey (Name (method)) && !MalformedByDesign.ContainsKey (Pending (Name (method)))
			&& method.GetParameters ().All (CanDefault))
		.Select (Call)]);

	static List<Built> BuilderDefaults () => Defaults.Value;

	// The public static builders: TestBuilders' nested classes and the static *Builder classes beside them.
	static IEnumerable<MethodInfo> BuilderMethods () =>
		typeof (TestBuilders).GetNestedTypes (BindingFlags.Public)
			.Concat (typeof (TestBuilders).Assembly.GetTypes ().Where (type => type is { IsAbstract: true, IsSealed: true, IsNested: false }
				&& type.Name.EndsWith ("Builder", StringComparison.Ordinal)))
			.SelectMany (type => type.GetMethods (BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
			.Where (method => !method.IsGenericMethodDefinition && (method.ReturnType == typeof (byte[]) || method.ReturnType == typeof (BinaryData)))
			.OrderBy (Name, StringComparer.Ordinal);

	// Sixteen unknown-size Clusters, then a Tags element that does not fit. Each cluster ends at the next Segment-level
	// element, so the Tags element is still checked.
	[TestMethod]
	public void Ebml_ATruncatedChildId_DoesNotThrow ()
	{
		byte[] file = [0x1A, 0x45, 0xDF, 0xA3, 0x80, 0x18, 0x53, 0x80, 0x67, 0x86, 0x1F, 0x43, 0xB6, 0x75, 0xFF, 0xE7];

		var problems = ContainerSizes.Problems (file);

		Assert.IsTrue (problems.Exists (problem => problem.Contains ("no element ID", StringComparison.Ordinal)), string.Join ("\n", problems));
	}

	[TestMethod]
	public void Ebml_UnknownSizeClusters_DoNotHideWhatFollowsThem ()
	{
		var clusters = new byte[16 * 5];
		for (var i = 0; i < 16; i++) {
			clusters[i * 5] = 0x1F;
			clusters[(i * 5) + 1] = 0x43;
			clusters[(i * 5) + 2] = 0xB6;
			clusters[(i * 5) + 3] = 0x75;
			clusters[(i * 5) + 4] = 0xFF;
		}
		byte[] tags = [0x12, 0x54, 0xC3, 0x67, 0x90];
		byte[] file = [0x1A, 0x45, 0xDF, 0xA3, 0x80, 0x18, 0x53, 0x80, 0x67, 0xD5, .. clusters, .. tags];

		var problems = ContainerSizes.Problems (file);

		Assert.IsTrue (problems.Exists (problem => problem.Contains ("1254C367", StringComparison.Ordinal)), string.Join ("\n", problems));
	}

	// ISO/IEC 14496-12 §4.2: eight zero bytes are not a box that extends to the end of the file, and a moov of size 0
	// does not swallow the mdat after it.
	[TestMethod]
	public void IsoBmff_SizeZero_DoesNotSwallowTheNextBox ()
	{
		byte[] ftyp = [0, 0, 0, 16, 0x66, 0x74, 0x79, 0x70, 0x4D, 0x34, 0x41, 0x20, 0, 0, 0, 0];
		var trailing = ContainerSizes.Problems ([.. ftyp, .. new byte[8]]);
		Assert.IsTrue (trailing.Exists (problem => problem.Contains ("size 0", StringComparison.Ordinal)), string.Join ("\n", trailing));

		byte[] moov = [0, 0, 0, 0, 0x6D, 0x6F, 0x6F, 0x76];
		byte[] mdat = [0, 0, 0, 8, 0x6D, 0x64, 0x61, 0x74];
		var swallowed = ContainerSizes.Problems ([.. ftyp, .. moov, .. mdat]);
		Assert.IsTrue (swallowed.Exists (problem => problem.Contains ("moov", StringComparison.Ordinal) && problem.Contains ("size 0", StringComparison.Ordinal)), string.Join ("\n", swallowed));

		byte[] udta = [0, 0, 0, 8, 0x75, 0x64, 0x74, 0x61];
		var trailingMoov = ContainerSizes.Problems ([.. ftyp, .. moov, .. udta]);
		Assert.IsFalse (trailingMoov.Exists (problem => problem.Contains ("size 0", StringComparison.Ordinal)), string.Join ("\n", trailingMoov));

		var titled = ContainerSizes.Problems ([.. ftyp, .. moov, .. "See mdat"u8.ToArray ()]);
		Assert.IsFalse (titled.Exists (problem => problem.Contains ("size 0", StringComparison.Ordinal)), string.Join ("\n", titled));

		// The four zero bytes before iTunes text are a locale, not a box, even when the text starts with a box type.
		byte[] freeWithLocale = [0, 0, 0, 16, 0x66, 0x72, 0x65, 0x65, 0, 0, 0, 0, (byte)'m', (byte)'d', (byte)'a', (byte)'t'];
		var itunes = ContainerSizes.Problems ([.. ftyp, .. moov, .. freeWithLocale]);
		Assert.IsFalse (itunes.Exists (problem => problem.Contains ("size 0", StringComparison.Ordinal)), string.Join ("\n", itunes));

		byte[] free = [0, 0, 0, 0, 0x66, 0x72, 0x65, 0x65];
		var freeFirst = ContainerSizes.Problems ([.. ftyp, .. free, .. moov]);
		Assert.IsTrue (freeFirst.Exists (problem => problem.Contains ("free", StringComparison.Ordinal) && problem.Contains ("size 0", StringComparison.Ordinal)), string.Join ("\n", freeFirst));

		byte[] mdatToEnd = [0, 0, 0, 0, 0x6D, 0x64, 0x61, 0x74];
		var freeThenMdat = ContainerSizes.Problems ([.. ftyp, .. free, .. mdatToEnd]);
		Assert.IsTrue (freeThenMdat.Exists (problem => problem.Contains ("free", StringComparison.Ordinal) && problem.Contains ("size 0", StringComparison.Ordinal)), string.Join ("\n", freeThenMdat));
	}

	[TestMethod]
	public void TagInsideARiffChunk_IsNotAnId3v1Tail ()
	{
		var bytes = FormatRegistry.Named ("wav").Bytes.ToArray ();
		var at = bytes.Length - 128;
		bytes[at] = (byte)'T';
		bytes[at + 1] = (byte)'A';
		bytes[at + 2] = (byte)'G';

		var problems = ContainerSizes.Problems (bytes);

		Assert.IsFalse (problems.Exists (problem => problem.Contains ("declares", StringComparison.Ordinal)), string.Join ("\n", problems));
	}

	[TestMethod]
	public void OpenDmlRiff_AnOddFirstFormEndingInAnOddChunk_IsWellFormed ()
	{
		// First RIFF declares odd size (4 form type + 8 chunk header + 3 bytes = 15), followed by its pad byte and a RIFF AVIX form.
		byte[] first = [.. "RIFF"u8, 15, 0, 0, 0, .. "AVI "u8, .. "JUNK"u8, 3, 0, 0, 0, 1, 2, 3, 0];
		byte[] second = [.. "RIFF"u8, 12, 0, 0, 0, .. "AVIX"u8, .. "JUNK"u8, 0, 0, 0, 0];

		var problems = ContainerSizes.Problems ([.. first, .. second]);

		Assert.IsEmpty (problems, string.Join ("\n", problems));
	}

	[TestMethod]
	public void Rf64_AnOddRiffSizeEndingInAnOddChunk_IsWellFormed ()
	{
		var rf64 = TestBuilders.Riff.Rf64Form ("WAVE", TestBuilders.Riff.Chunk ("fmt ", TestBuilders.Wav.FmtPayload ()), TestBuilders.Riff.Chunk ("data", new byte[63]));
		// Leave the trailing pad byte uncounted in ds64's riffSize, as an odd RIFF size does.
		System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian (rf64.AsSpan (20), (ulong)(rf64.Length - 8 - 1));

		var problems = ContainerSizes.Problems (rf64);

		Assert.IsEmpty (problems, string.Join ("\n", problems));
	}

	[TestMethod]
	public void Dsf_AMetadataPointerNearUlongMax_ReportsBadPointerWithoutWrapping ()
	{
		var dsf = FormatRegistry.Named ("dsf.bare").Bytes.ToArray ();
		System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian (dsf.AsSpan (20), ulong.MaxValue - 5);

		var findings = ContainerSizes.Findings (dsf);

		Assert.IsTrue (findings.Any (finding => finding.Check == ContainerSizes.Checks.DsfPointer),
			string.Join ("; ", findings.Select (finding => $"{finding.Check}: {finding.Message}")));
	}

	[TestMethod]
	public void Riff_AnOddListChunkEndingInAnOddChild_IsWellFormed ()
	{
		// LIST declares odd size (4 "INFO" + 8 "INAM" + 3 payload = 15), followed by its word-alignment pad byte.
		byte[] list = [.. "LIST"u8, 15, 0, 0, 0, .. "INFO"u8, .. "INAM"u8, 3, 0, 0, 0, (byte)'A', (byte)'B', (byte)'C', 0];
		byte[] riff = [.. "RIFF"u8, (byte)(4 + list.Length), 0, 0, 0, .. "WAVE"u8, .. list];

		var problems = ContainerSizes.Problems (riff);

		Assert.IsEmpty (problems, string.Join ("\n", problems));
	}

	[TestMethod]
	public void DeepNestingAndChainedForms_DoNotOverflowTheStack ()
	{
		const int depth = 5_000;
		var mp4 = new byte[12 + depth * 8];
		System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian (mp4, 12);
		"ftypM4A "u8.CopyTo (mp4.AsSpan (4));
		for (var i = 0; i < depth; i++) {
			var remaining = (uint)((depth - i) * 8);
			System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian (mp4.AsSpan (12 + i * 8), remaining);
			"moov"u8.CopyTo (mp4.AsSpan (12 + i * 8 + 4));
		}

		var riffLists = new byte[12 + depth * 12];
		"RIFF"u8.CopyTo (riffLists);
		System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian (riffLists.AsSpan (4), (uint)(riffLists.Length - 8));
		"WAVE"u8.CopyTo (riffLists.AsSpan (8));
		for (var i = 0; i < depth; i++) {
			var at = 12 + i * 12;
			var remaining = (uint)((depth - i) * 12 - 8);
			"LIST"u8.CopyTo (riffLists.AsSpan (at));
			System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian (riffLists.AsSpan (at + 4), remaining);
			"INFO"u8.CopyTo (riffLists.AsSpan (at + 8));
		}

		var chainedRiff = new byte[depth * 12];
		for (var i = 0; i < depth; i++) {
			var at = i * 12;
			"RIFF"u8.CopyTo (chainedRiff.AsSpan (at));
			System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian (chainedRiff.AsSpan (at + 4), 4);
			(i == 0 ? "AVI "u8 : "AVIX"u8).CopyTo (chainedRiff.AsSpan (at + 8));
		}

		Assert.IsEmpty (ContainerSizes.Problems (mp4));
		Assert.IsEmpty (ContainerSizes.Problems (riffLists));
		Assert.IsEmpty (ContainerSizes.Problems (chainedRiff));
	}

	[TestMethod]
	public void Check_AShortFlacPictureBlock_ReportsOnlyLengthsNotPictureType ()
	{
		var streamInfo = FormatRegistry.Named ("flac").Bytes.AsSpan (8, 34).ToArray ();
		byte[] file = [
			.. "fLaC"u8,
			.. TestBuilders.Flac.CreateMetadataBlock (0, streamInfo, last: false),
			.. TestBuilders.Flac.CreateMetadataBlock (6, [0x00, 0x03], last: true),
			.. new byte[64]];

		var findings = ContainerSizes.Findings (file);

		Assert.IsTrue (findings.Any (finding => finding.Check == ContainerSizes.Checks.FlacPictureLengths),
			string.Join ("; ", findings.Select (finding => $"{finding.Check}: {finding.Message}")));
		Assert.IsFalse (findings.Any (finding => finding.Check == ContainerSizes.Checks.FlacPictureType),
			string.Join ("; ", findings.Select (finding => $"{finding.Check}: {finding.Message}")));
	}

	[TestMethod]
	public void Check_ARiffListShorterThanItsType_ReportsChunksShort ()
	{
		byte[] file = [.. "RIFF"u8, 14, 0, 0, 0, .. "WAVE"u8, .. "LIST"u8, 2, 0, 0, 0, 0, 0];

		var findings = ContainerSizes.Findings (file);

		Assert.IsTrue (findings.Any (finding => finding.Check == ContainerSizes.Checks.ChunksShort && finding.Message.Contains ("shorter than its 4-byte list type", StringComparison.Ordinal)),
			string.Join ("; ", findings.Select (finding => $"{finding.Check}: {finding.Message}")));
	}

	[TestMethod]
	public void Check_AnIsoMetaBoxShorterThanItsFullBoxHeader_ReportsBoxesShort ()
	{
		byte[] file = [0, 0, 0, 12, .. "ftyp"u8, .. "M4A "u8, 0, 0, 0, 10, .. "meta"u8, 0, 0];

		var findings = ContainerSizes.Findings (file);

		Assert.IsTrue (findings.Any (finding => finding.Check == ContainerSizes.Checks.Mp4BoxesShort && finding.Message.Contains ("shorter than its 4-byte full-box header", StringComparison.Ordinal)),
			string.Join ("; ", findings.Select (finding => $"{finding.Check}: {finding.Message}")));
	}

	static bool CanDefault (ParameterInfo parameter) =>
		!parameter.ParameterType.IsByRefLike && (parameter.IsOptional || parameter.IsDefined (typeof (ParamArrayAttribute)));

	static string Name (MethodInfo method) =>
		(method.DeclaringType!.IsNested ? method.DeclaringType.DeclaringType!.Name + "." : "") + method.DeclaringType.Name + "." + method.Name
		+ (method.GetParameters ().Length == 0 ? "" : "(" + string.Join (",", method.GetParameters ().Select (p => p.ParameterType.Name)) + ")");

	static Built Call (MethodInfo method)
	{
		var arguments = method.GetParameters ()
			.Select (p => p.IsOptional ? (p.HasDefaultValue ? p.DefaultValue : Type.Missing) : Array.CreateInstance (p.ParameterType.GetElementType ()!, 0))
			.ToArray ();
		try {
			var result = method.Invoke (null, arguments);
			return new (Name (method), result is BinaryData data ? data.ToArray () : (byte[])result!, null);
		} catch (TargetInvocationException ex) {
			return new (Name (method), [], $"{ex.InnerException?.GetType ().Name}: {ex.InnerException?.Message}");
		}
	}
}
