// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Text;
using TagLibSharp2.Core;
using TagLibSharp2.Mp4;
using TagLibSharp2.Tests.Kit;
using static TagLibSharp2.Tests.TestBuilders.Mp4;

namespace TagLibSharp2.Tests.Mp4;

[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Mp4")]
public class Mp4SaveLayoutTests
{
	static readonly byte[] Marker = [0x11, 0x22, 0x33, 0x44];

	[TestMethod]
	public void Render_FastStart_MovesChunkOffsetWithMoov ()
	{
		var file = BuildFastStart (out var payloadOffset);
		var read = Mp4File.Read (file);
		Assert.IsTrue (read.IsSuccess, read.Error);

		read.File!.Title = "Hello";
		var rendered = read.File.Render (file);
		var renderedPayload = IndexOf (rendered.Span, "mdat"u8) + 4;
		var stco = IndexOf (rendered.Span, "stco"u8);
		var offset = BinaryPrimitives.ReadUInt32BigEndian (rendered.Span.Slice (stco + 12));

		Assert.AreEqual ((uint)renderedPayload, offset);
		Assert.AreNotEqual ((uint)payloadOffset, offset);
	}

	[TestMethod]
	public void Render_IsoMetaInTrak_KeepsVersionAndFlags ()
	{
		// ISO 14496-12 meta is a FullBox. The four bytes are not a child box.
		var trak = TrakWithMeta (new byte[] { 0x00, 0x00, 0x01, 0x23 }, CreateMetaHdlr ());
		var file = FileWithMoov (trak);

		var rendered = RenderWithTitle (file);

		Assert.IsTrue (TrakBytes (rendered.Span).SequenceEqual (trak));
	}

	[TestMethod]
	public void Render_QuickTimeMetaInTrak_StaysByteIdentical ()
	{
		// A meta whose first bytes are already a child box has no version/flags prefix.
		var trak = TrakWithMeta (CreateMetaHdlr ());
		var file = FileWithMoov (trak);

		var rendered = RenderWithTitle (file);

		Assert.IsTrue (TrakBytes (rendered.Span).SequenceEqual (trak));
	}

	[TestMethod]
	public void Render_UdtaChapter_SurvivesTitleChange ()
	{
		var chpl = CreateBox ("chpl", "CHAP"u8.ToArray ());
		var meta = CreateBox ("meta", Nesting.Concat (new byte[] { 0x00, 0x00, 0x00, 0x05 }, CreateMetaHdlr (), CreateBox ("ilst", Array.Empty<byte> ())));
		var udta = CreateBox ("udta", Nesting.Concat (meta, chpl));
		var file = FileWithMoov (udta);

		var rendered = RenderWithTitle (file);

		Assert.IsTrue (IndexOf (rendered.Span, "CHAP"u8) >= 0);
		Assert.IsTrue (IndexOf (rendered.Span, new byte[] { 0x00, 0x00, 0x00, 0x05 }) >= 0);
	}

	[TestMethod]
	public void Render_ClearTag_KeepsChapterBox ()
	{
		var chpl = CreateBox ("chpl", "CHAP"u8.ToArray ());
		var file = FileWithMoov (CreateBox ("udta", Nesting.Concat (UdtaMeta ("Old"), chpl)));
		var read = Mp4File.Read (file);
		Assert.IsTrue (read.IsSuccess, read.Error);
		Assert.AreEqual ("Old", read.File!.Title);

		read.File.Tag!.Clear ();
		var rendered = read.File.Render (file);
		var again = Mp4File.Read (rendered.Span);

		Assert.IsTrue (again.IsSuccess, again.Error);
		Assert.IsNull (again.File!.Title);
		Assert.IsTrue (IndexOf (rendered.Span, "CHAP"u8) >= 0);
	}

	[TestMethod]
	public void Render_FragmentOffsets_MoveWithMoov ()
	{
		// tfhd base_data_offset, tfra moof_offset, and saio follow the same rule as stco:
		// add the moov delta when the stored offset is at or after the old end of moov.
		var ftyp = CreateBox ("ftyp", "M4A "u8.ToArray ());
		var stco = CreateChunkOffsetBox (0);
		var saio = CreateSaioBox (0, auxInfo: true);
		var saio64 = CreateSaio64Box (0);
		var moov = CreateBox ("moov", Nesting.Concat (stco, saio, saio64));
		var mdat = CreateBox ("mdat", Marker);
		var payload = (uint)(ftyp.Length + moov.Length + 8);
		stco = CreateChunkOffsetBox (payload);
		saio = CreateSaioBox (payload, auxInfo: true);
		saio64 = CreateSaio64Box (payload);
		moov = CreateBox ("moov", Nesting.Concat (stco, saio, saio64));
		var early = CreateTfhdBox (8);
		var late = CreateTfhdBox (payload);
		var moof = CreateBox ("moof", Nesting.Concat (CreateBox ("mfhd", new byte[8]), CreateBox ("traf", early), CreateBox ("traf", late)));
		var tfra = CreateTfraBox (payload);
		var mfra = CreateBox ("mfra", tfra);
		var file = Nesting.Concat (ftyp, moov, mdat, moof, mfra);

		var rendered = RenderWithTitle (file);
		var markerAt = (uint)MarkerAt (rendered.Span);

		Assert.AreEqual (markerAt, ReadStco (rendered.Span));
		Assert.AreEqual (8ul, ReadTfhdOffset (rendered.Span, 0));
		Assert.AreEqual ((ulong)markerAt, ReadTfhdOffset (rendered.Span, 1));
		Assert.AreEqual (markerAt, ReadSaio32 (rendered.Span));
		Assert.AreEqual ((ulong)markerAt, ReadSaio64 (rendered.Span));
		Assert.AreEqual (markerAt, ReadTfraOffset (rendered.Span));
		Assert.AreNotEqual (payload, markerAt);
	}

	[TestMethod]
	public void Render_IlocInThisFile_MovesExtentAndBaseOffset ()
	{
		var ftyp = CreateBox ("ftyp", "M4A "u8.ToArray ());
		var stco = CreateChunkOffsetBox (0);
		var iloc = Iloc (0, 0, 0);
		var meta = CreateMetaBox (CreateMetaHdlr (), iloc);
		var moov = CreateBox ("moov", Nesting.Concat (stco, CreateBox ("udta", meta)));
		var mdat = CreateBox ("mdat", Marker);
		var payload = (uint)(ftyp.Length + moov.Length + 8);
		stco = CreateChunkOffsetBox (payload);
		iloc = Iloc (payload, payload, payload);
		meta = CreateMetaBox (CreateMetaHdlr (), iloc);
		moov = CreateBox ("moov", Nesting.Concat (stco, CreateBox ("udta", meta)));
		var file = Nesting.Concat (ftyp, moov, mdat);

		var rendered = RenderWithTitle (file);
		var markerAt = (uint)MarkerAt (rendered.Span);
		var body = IlocBody (rendered.Span);

		Assert.AreEqual (markerAt, ReadIlocOffset (body, 0, baseOffset: true));
		Assert.AreEqual (payload, ReadIlocOffset (body, 0, baseOffset: false), "relative extent stays");
		Assert.AreEqual (payload, ReadIlocOffset (body, 1, baseOffset: true), "external data_reference_index stays");
		Assert.AreEqual (payload, ReadIlocOffset (body, 2, baseOffset: false), "construction_method 1 is not a file offset");
	}

	[TestMethod]
	public void Render_IlocSum_MovesOnce ()
	{
		// The file position is base_offset + extent_offset. A non-zero base makes the
		// extent relative, so the delta is added once.
		var ftyp = CreateBox ("ftyp", "M4A "u8.ToArray ());
		var stco = CreateChunkOffsetBox (0);
		var iloc = IlocSums (0, 0, 0, 0);
		var meta = CreateMetaBox (CreateMetaHdlr (), iloc);
		var moov = CreateBox ("moov", Nesting.Concat (stco, CreateBox ("udta", meta)));
		var mdat = CreateBox ("mdat", Marker);
		var payload = (uint)(ftyp.Length + moov.Length + 8);
		var half = payload / 2;
		stco = CreateChunkOffsetBox (payload);
		iloc = IlocSums (payload, payload, half, payload - half);
		meta = CreateMetaBox (CreateMetaHdlr (), iloc);
		moov = CreateBox ("moov", Nesting.Concat (stco, CreateBox ("udta", meta)));
		var file = Nesting.Concat (ftyp, moov, mdat);

		var rendered = RenderWithTitle (file);
		var markerAt = (uint)MarkerAt (rendered.Span);
		var delta = markerAt - payload;
		var body = IlocBody (rendered.Span);

		Assert.AreEqual (markerAt, ReadIlocOffset (body, 0, baseOffset: true), "base past the moov moves");
		Assert.AreEqual (payload, ReadIlocOffset (body, 0, baseOffset: false), "relative extent stays");
		Assert.AreEqual (0u, ReadIlocOffset (body, 1, baseOffset: true));
		Assert.AreEqual (markerAt, ReadIlocOffset (body, 1, baseOffset: false), "extent is the file offset when base is 0");
		Assert.AreEqual (payload - half + delta, ReadIlocOffset (body, 2, baseOffset: false), "sum past the moov moves once");
		Assert.AreEqual (half, ReadIlocOffset (body, 2, baseOffset: true));
		Assert.AreEqual (markerAt, ReadIlocOffset (body, 2, baseOffset: true) + ReadIlocOffset (body, 2, baseOffset: false));
	}

	[TestMethod]
	public void Render_MetaAfterShortBoxInUdta_KeepsTheNewTitle ()
	{
		var ftyp = CreateBox ("ftyp", "M4A "u8.ToArray ());
		var udta = CreateBox ("udta", Nesting.Concat (BadBox (), UdtaMeta ("Old")));
		var file = Nesting.Concat (ftyp, CreateBox ("moov", udta), CreateBox ("mdat", Marker));

		var read = Mp4File.Read (file);
		Assert.IsTrue (read.IsSuccess, read.Error);
		read.File!.Title = "New";
		var again = Mp4File.Read (read.File.Render (file).Span);

		Assert.IsTrue (again.IsSuccess, again.Error);
		Assert.AreEqual ("New", again.File!.Title);
	}

	[TestMethod]
	public void Render_UnparsedBoxBeforeMdat_KeepsTheMedia ()
	{
		// The only mdat follows the size-7 box. A copy of the 8-byte "junk" header is not enough.
		var ftyp = CreateBox ("ftyp", "M4A "u8.ToArray ());
		var moov = CreateBox ("moov", CreateChunkOffsetBox (0));
		var bad = CreateBoxWithDeclaredSize (7, "junk", []);
		var mdat = CreateBox ("mdat", Marker);
		var payloadOffset = ftyp.Length + moov.Length + bad.Length + 8;
		moov = CreateBox ("moov", CreateChunkOffsetBox ((uint)payloadOffset));
		var file = Nesting.Concat (ftyp, moov, bad, mdat);

		var rendered = RenderWithTitle (file);
		var mdatType = IndexOf (rendered.Span, "mdat"u8);
		var junk = IndexOf (rendered.Span, "junk"u8);
		Assert.IsTrue (junk >= 0);
		Assert.IsTrue (mdatType > junk, "mdat must follow the size-7 box");
		Assert.IsTrue (mdatType + 4 + Marker.Length <= rendered.Length);
		Assert.IsTrue (rendered.Span.Slice (mdatType + 4, Marker.Length).SequenceEqual (Marker));
		Assert.AreEqual ((uint)(mdatType + 4), ReadStco (rendered.Span));
		Assert.AreNotEqual ((uint)payloadOffset, ReadStco (rendered.Span));
	}

	[TestMethod]
	public void Render_LargeSizeMvhd_MovesNestedStcoByMoovDelta ()
	{
		var stco = CreateChunkOffsetBox (0);
		var trak = Wrap (stco, "stbl", "minf", "mdia", "trak");
		var mvhd = CreateExtendedSizeBox ("mvhd", []);
		var ftyp = CreateBox ("ftyp", "M4A "u8.ToArray ());
		var moov = CreateBox ("moov", Nesting.Concat (mvhd, trak));
		var mdat = CreateBox ("mdat", Marker);
		var payloadOffset = ftyp.Length + moov.Length + 8;
		stco = CreateChunkOffsetBox ((uint)payloadOffset);
		trak = Wrap (stco, "stbl", "minf", "mdia", "trak");
		moov = CreateBox ("moov", Nesting.Concat (mvhd, trak));
		var file = Nesting.Concat (ftyp, moov, mdat);

		var rendered = RenderWithTitle (file);
		var oldMoov = BoxLength (file, "moov"u8);
		var newMoov = BoxLength (rendered.Span, "moov"u8);
		var delta = newMoov - oldMoov;
		var markerAt = MarkerAt (rendered.Span);
		var entry = ReadStco (rendered.Span);

		Assert.IsTrue (delta > 0);
		Assert.AreEqual ((uint)payloadOffset + (uint)delta, entry);
		Assert.AreEqual ((uint)markerAt, entry);
	}

	[TestMethod]
	public void Render_UnparsedChildInMoov_KeepsTrakAndChunkOffset ()
	{
		// Size 7 is shorter than a header, so parsing stops. trak starts on the next byte.
		var trak = Wrap (CreateChunkOffsetBox (0), "stbl", "minf", "mdia", "trak");
		var mvhd = CreateBox ("mvhd", new byte[4]);
		var bad = new byte[7];
		BinaryPrimitives.WriteUInt32BigEndian (bad, 7);
		var ftyp = CreateBox ("ftyp", "M4A "u8.ToArray ());
		var moov = CreateBox ("moov", Nesting.Concat (mvhd, bad, trak));
		var mdat = CreateBox ("mdat", Marker);
		var payloadOffset = ftyp.Length + moov.Length + 8;
		trak = Wrap (CreateChunkOffsetBox ((uint)payloadOffset), "stbl", "minf", "mdia", "trak");
		moov = CreateBox ("moov", Nesting.Concat (mvhd, bad, trak));
		var file = Nesting.Concat (ftyp, moov, mdat);

		var rendered = RenderWithTitle (file);
		Assert.IsTrue (Count (rendered.Span, "trak"u8) > 0);
		Assert.IsTrue (Count (rendered.Span, "stco"u8) > 0);
		var markerAt = MarkerAt (rendered.Span);
		Assert.AreEqual ((uint)markerAt, ReadStco (rendered.Span));
	}

	[TestMethod]
	public void Render_NestedStcoAndCo64_MovesOnlyOffsetsAtOrAfterMoovEnd ()
	{
		const uint early = 8;
		var ftyp = CreateBox ("ftyp", "M4A "u8.ToArray ());
		var trak1 = Wrap (CreateChunkOffsetBox (early, 0), "stbl", "minf", "mdia", "trak");
		var trak2 = Wrap (CreateChunkOffset64Box (0), "stbl", "minf", "mdia", "trak");
		var moov = CreateBox ("moov", Nesting.Concat (trak1, trak2));
		var mdat = CreateBox ("mdat", Marker);
		var payloadOffset = (uint)(ftyp.Length + moov.Length + 8);
		var oldMoovEnd = ftyp.Length + moov.Length;
		Assert.IsTrue (early < oldMoovEnd);
		Assert.IsTrue (payloadOffset >= oldMoovEnd);

		trak1 = Wrap (CreateChunkOffsetBox (early, payloadOffset), "stbl", "minf", "mdia", "trak");
		trak2 = Wrap (CreateChunkOffset64Box (payloadOffset), "stbl", "minf", "mdia", "trak");
		moov = CreateBox ("moov", Nesting.Concat (trak1, trak2));
		var file = Nesting.Concat (ftyp, moov, mdat);

		var rendered = RenderWithTitle (file);
		var markerAt = MarkerAt (rendered.Span);
		Assert.AreEqual (early, ReadStco (rendered.Span));
		Assert.AreEqual ((uint)markerAt, ReadStco (rendered.Span, 1));
		Assert.AreNotEqual (payloadOffset, ReadStco (rendered.Span, 1));
		Assert.AreEqual ((ulong)markerAt, ReadCo64 (rendered.Span));
		Assert.AreNotEqual ((ulong)payloadOffset, ReadCo64 (rendered.Span));
	}

	[TestMethod]
	public void Render_MoovAfterMdat_DoesNotMoveChunkOffsets ()
	{
		var ftyp = CreateBox ("ftyp", "M4A "u8.ToArray ());
		var mdat = CreateBox ("mdat", Marker);
		var payloadOffset = (uint)(ftyp.Length + 8);
		var trak1 = Wrap (CreateChunkOffsetBox (payloadOffset), "stbl", "minf", "mdia", "trak");
		var trak2 = Wrap (CreateChunkOffset64Box (payloadOffset), "stbl", "minf", "mdia", "trak");
		var moov = CreateBox ("moov", Nesting.Concat (trak1, trak2));
		var file = Nesting.Concat (ftyp, mdat, moov);
		var oldMoovEnd = ftyp.Length + mdat.Length + moov.Length;
		Assert.IsTrue (payloadOffset < oldMoovEnd);

		var rendered = RenderWithTitle (file);
		Assert.IsTrue (rendered.Length > file.Length);
		var markerAt = MarkerAt (rendered.Span);
		Assert.AreEqual ((int)payloadOffset, markerAt);
		Assert.AreEqual (payloadOffset, ReadStco (rendered.Span));
		Assert.AreEqual ((ulong)payloadOffset, ReadCo64 (rendered.Span));
	}

	[TestMethod]
	public void Render_UdtaAfterBadBoxInMoov_KeepsOneNewTitleAndChunkOffset ()
	{
		// ISO 14496-12: moov holds at most one udta. The size-7 box stops parsing, so the old udta is unread tail.
		var ftyp = CreateBox ("ftyp", "M4A "u8.ToArray ());
		var mvhd = CreateBox ("mvhd", new byte[4]);
		var bad = BadBox ();
		var udta = Udta ("Old");
		var trak = Wrap (CreateChunkOffsetBox (0), "stbl", "minf", "mdia", "trak");
		var moov = CreateBox ("moov", Nesting.Concat (mvhd, bad, udta, trak));
		var mdat = CreateBox ("mdat", Marker);
		var payloadOffset = (uint)(ftyp.Length + moov.Length + 8);
		trak = Wrap (CreateChunkOffsetBox (payloadOffset), "stbl", "minf", "mdia", "trak");
		moov = CreateBox ("moov", Nesting.Concat (mvhd, bad, udta, trak));
		var file = Nesting.Concat (ftyp, moov, mdat);

		var read = Mp4File.Read (file);
		Assert.IsTrue (read.IsSuccess, read.Error);
		Assert.IsNull (read.File!.Title);
		read.File.Title = "New";
		var rendered = read.File.Render (file);
		var again = Mp4File.Read (rendered.Span);
		Assert.IsTrue (again.IsSuccess, again.Error);
		Assert.AreEqual ("New", again.File!.Title);
		Assert.AreEqual (1, Count (rendered.Span, "udta"u8), "moov must contain one udta");
		Assert.IsTrue (IndexOf (rendered.Span, "Old"u8) < 0, "old title survived");
		var mvhdAt = IndexOf (rendered.Span, "mvhd"u8);
		var udtaAt = IndexOf (rendered.Span, "udta"u8);
		Assert.IsTrue (mvhdAt >= 0 && udtaAt > mvhdAt, "udta must follow mvhd");
		Assert.AreEqual ((uint)MarkerAt (rendered.Span), ReadStco (rendered.Span));
		Assert.AreNotEqual (payloadOffset, ReadStco (rendered.Span));
	}

	[TestMethod]
	public void Render_BadChildInsideTrak_KeepsFollowingQqqqBox ()
	{
		// trak = [tkhd, size-7 box, QQQQ]. The size-7 box stops child parsing; QQQQ is that trak's unread tail.
		var qqqq = CreateBox ("QQQQ", [0xAB, 0xCD, 0xEF, 0x01]);
		var trak = CreateBox ("trak", Nesting.Concat (CreateBox ("tkhd", new byte[4]), BadBox (), qqqq));
		var ftyp = CreateBox ("ftyp", "M4A "u8.ToArray ());
		var moov = CreateBox ("moov", Nesting.Concat (CreateBox ("mvhd", new byte[4]), trak));
		var file = Nesting.Concat (ftyp, moov, CreateBox ("mdat", Marker));

		var rendered = RenderWithTitle (file);
		var at = IndexOf (rendered.Span, "QQQQ"u8);
		Assert.IsTrue (at >= 0, "QQQQ lost");
		Assert.IsTrue (rendered.Span.Slice (at + 4, 4).SequenceEqual (new byte[] { 0xAB, 0xCD, 0xEF, 0x01 }));
	}

	[TestMethod]
	public void Render_MediaBoxNotNamedMdat_MovesChunkOffset ()
	{
		// The bytes after moov are in 'free', not 'mdat'. They still move when moov grows.
		var ftyp = CreateBox ("ftyp", "M4A "u8.ToArray ());
		var trak = Wrap (CreateChunkOffsetBox (0), "stbl", "minf", "mdia", "trak");
		var moov = CreateBox ("moov", trak);
		var media = CreateBox ("free", Marker);
		var payloadOffset = (uint)(ftyp.Length + moov.Length + 8);
		trak = Wrap (CreateChunkOffsetBox (payloadOffset), "stbl", "minf", "mdia", "trak");
		moov = CreateBox ("moov", trak);
		var file = Nesting.Concat (ftyp, moov, media);

		var rendered = RenderWithTitle (file);
		var markerAt = (uint)MarkerAt (rendered.Span);
		Assert.AreEqual (markerAt, ReadStco (rendered.Span));
		Assert.AreNotEqual (payloadOffset, ReadStco (rendered.Span));
	}

	[TestMethod]
	public void Render_ExternalDataReference_DoesNotMoveChunkOffsets ()
	{
		// A dref entry with the self-contained flag clear addresses another file. ISO 14496-12 §8.7.2 / §8.7.5.
		var ftyp = CreateBox ("ftyp", "M4A "u8.ToArray ());
		var external = TrakWithDref (0, selfContained: false, useCo64: true);
		var contained = TrakWithDref (0, selfContained: true, useCo64: false);
		var absent = Wrap (CreateChunkOffsetBox (0), "stbl", "minf", "mdia", "trak");
		var moov = CreateBox ("moov", Nesting.Concat (external, contained, absent));
		var mdat = CreateBox ("mdat", Marker);
		var payloadOffset = (uint)(ftyp.Length + moov.Length + 8);
		Assert.IsTrue (payloadOffset >= ftyp.Length + moov.Length);
		external = TrakWithDref (payloadOffset, selfContained: false, useCo64: true);
		contained = TrakWithDref (payloadOffset, selfContained: true, useCo64: false);
		absent = Wrap (CreateChunkOffsetBox (payloadOffset), "stbl", "minf", "mdia", "trak");
		moov = CreateBox ("moov", Nesting.Concat (external, contained, absent));
		var file = Nesting.Concat (ftyp, moov, mdat);

		var rendered = RenderWithTitle (file);
		var markerAt = (uint)MarkerAt (rendered.Span);
		Assert.AreNotEqual (payloadOffset, markerAt);
		Assert.AreEqual ((ulong)payloadOffset, ReadCo64 (rendered.Span), "external co64 must stay");
		Assert.AreEqual (markerAt, ReadStcoOccurrence (rendered.Span, 0), "self-contained stco must move");
		Assert.AreEqual (markerAt, ReadStcoOccurrence (rendered.Span, 1), "trak with no dref must move");
	}

	[TestMethod]
	public void Render_ShortDrefEntries_DoNotReadFlagsFromTheNextEntry ()
	{
		// Each entry is the 8-byte header only. A flags read past that header consumes the next entry's size,
		// which is 0x00000008, so the self-contained bit looks clear. ISO 14496-12 §8.7.2: no flags means unknown.
		var entry1 = CreateBox ("url ", []);
		var entry2 = CreateBox ("urn ", []);
		Assert.AreEqual (8, entry1.Length);
		Assert.AreEqual (8, entry2.Length);
		var dref = CreateEntryListBox ("dref", entry1, entry2);
		var file = FileWithChunkTrak (offset => TrakWithDinfAndStbl (offset, dref, null), out var payloadOffset);

		var rendered = RenderWithTitle (file);
		var markerAt = (uint)MarkerAt (rendered.Span);
		Assert.AreEqual (markerAt, ReadStco (rendered.Span), "an entry without flags must not mark the trak external");
		Assert.AreNotEqual (payloadOffset, ReadStco (rendered.Span));
	}

	[TestMethod]
	public void Render_LargeSizeDrefEntryWithoutFlags_DoesNotReadTheNextEntry ()
	{
		// largesize 16 is the 16-byte header and does not contain flags. The next entry starts at that boundary.
		var entry1 = new byte[16];
		BinaryPrimitives.WriteUInt32BigEndian (entry1, 1);
		Encoding.ASCII.GetBytes ("url ").CopyTo (entry1, 4);
		BinaryPrimitives.WriteUInt64BigEndian (entry1.AsSpan (8), 16);
		var entry2 = CreateBox ("urn ", []);
		var dref = CreateEntryListBox ("dref", entry1, entry2);
		var file = FileWithChunkTrak (offset => TrakWithDinfAndStbl (offset, dref, null), out var payloadOffset);

		var rendered = RenderWithTitle (file);
		var markerAt = (uint)MarkerAt (rendered.Span);
		Assert.AreEqual (markerAt, ReadStco (rendered.Span));
		Assert.AreNotEqual (payloadOffset, ReadStco (rendered.Span));
	}

	[TestMethod]
	public void Render_MixedDataReference_MovesChunkOffset ()
	{
		// One chunk and no stsc. stsd references dref entry 1 (self-contained) and entry 2 (external).
		// Without stsc the trak is still one decision, so this offset moves.
		var dref = CreateEntryListBox ("dref", CreateDataEntryUrlBox (null), CreateDataEntryUrlBox ("ext.bin"));
		var stsd = CreateEntryListBox ("stsd", CreateBareSampleEntry ("mp4a", 1), CreateBareSampleEntry ("mp4a", 2));
		var file = FileWithChunkTrak (offset => TrakWithDinfAndStbl (offset, dref, stsd), out var payloadOffset);

		var rendered = RenderWithTitle (file);
		var markerAt = (uint)MarkerAt (rendered.Span);
		Assert.AreEqual (markerAt, ReadStco (rendered.Span), "self-contained sample offsets must move");
		Assert.AreNotEqual (payloadOffset, ReadStco (rendered.Span));
	}

	[TestMethod]
	public void Render_MixedDataReference_TwoChunks_MovesOnlySelfContainedOffset ()
	{
		// stsc assigns chunk 1 to the self-contained sample entry and chunk 2 to the external one.
		// ISO 14496-12 §8.7.4 / §8.7.5: only the in-file chunk moves by the moov delta.
		var dref = CreateEntryListBox ("dref", CreateDataEntryUrlBox (null), CreateDataEntryUrlBox ("ext.bin"));
		var stsd = CreateEntryListBox ("stsd", CreateBareSampleEntry ("mp4a", 1), CreateBareSampleEntry ("mp4a", 2));
		var file = FileWithChunkTrak (
			offset => TrakWithTwoChunks (offset, offset + 4, dref, stsd, StscBox ()),
			out var payloadOffset);

		var rendered = RenderWithTitle (file);
		var markerAt = (uint)MarkerAt (rendered.Span);
		Assert.AreEqual (markerAt, ReadStco (rendered.Span, 0), "self-contained chunk moves");
		Assert.AreNotEqual (payloadOffset, ReadStco (rendered.Span, 0));
		Assert.AreEqual (payloadOffset + 4, ReadStco (rendered.Span, 1), "external chunk stays");
	}

	[TestMethod]
	public void Render_MixedDataReference_TwoCo64Chunks_MovesOnlySelfContainedOffset ()
	{
		// Same stsc split as the stco case. co64 entries follow the same per-chunk rule.
		var dref = CreateEntryListBox ("dref", CreateDataEntryUrlBox (null), CreateDataEntryUrlBox ("ext.bin"));
		var stsd = CreateEntryListBox ("stsd", CreateBareSampleEntry ("mp4a", 1), CreateBareSampleEntry ("mp4a", 2));
		var file = FileWithChunkTrak (
			offset => TrakWithTwoChunks (offset, offset + 4, dref, stsd, StscBox (), useCo64: true),
			out var payloadOffset);

		var rendered = RenderWithTitle (file);
		var markerAt = (uint)MarkerAt (rendered.Span);
		Assert.AreEqual ((ulong)markerAt, ReadCo64 (rendered.Span, 0), "self-contained co64 chunk moves");
		Assert.AreNotEqual ((ulong)payloadOffset, ReadCo64 (rendered.Span, 0));
		Assert.AreEqual ((ulong)payloadOffset + 4, ReadCo64 (rendered.Span, 1), "external co64 chunk stays");
	}

	[TestMethod]
	public void Render_MixedDataReference_StscRun_UsesGreatestFirstChunk ()
	{
		// Row at chunk 1 is external. Row at chunk 3 is self-contained.
		// Chunk 2 has no row; §8.7.4 uses the greatest first_chunk that is <= 2.
		// Chunk 4 is self-contained but points before moov, so it still does not move.
		var dref = CreateEntryListBox ("dref", CreateDataEntryUrlBox (null), CreateDataEntryUrlBox ("ext.bin"));
		var stsd = CreateEntryListBox ("stsd", CreateBareSampleEntry ("mp4a", 1), CreateBareSampleEntry ("mp4a", 2));
		var stsc = CreateSampleToChunkBox ((1, 2), (3, 1));
		var file = FileWithChunkTrak (
			offset => TrakWithChunkOffsets (dref, stsd, stsc, false, 8, offset, offset + 4, 8),
			out var payloadOffset);

		var rendered = RenderWithTitle (file);
		var markerAt = (uint)MarkerAt (rendered.Span);
		Assert.AreEqual (8u, ReadStco (rendered.Span, 0), "external run stays");
		Assert.AreEqual (payloadOffset, ReadStco (rendered.Span, 1), "chunk 2 stays on the external run");
		Assert.AreEqual (markerAt + 4, ReadStco (rendered.Span, 2), "self-contained run moves");
		Assert.AreNotEqual (payloadOffset + 4, ReadStco (rendered.Span, 2));
		Assert.AreEqual (8u, ReadStco (rendered.Span, 3), "offset before moov stays");
	}

	[TestMethod]
	public void Render_ExternalDrefBeforeSelfContained_MovesChunkOffset ()
	{
		// dref order is [external, self-contained]. stsd selects entry 2.
		// The external entry being first must not freeze this trak. ISO 14496-12 §8.5.2.
		var dref = CreateEntryListBox ("dref", CreateDataEntryUrlBox ("ext.bin"), CreateDataEntryUrlBox (null));
		var stsd = CreateEntryListBox ("stsd", CreateBareSampleEntry ("mp4a", 2));
		var file = FileWithChunkTrak (offset => TrakWithDinfAndStbl (offset, dref, stsd), out var payloadOffset);

		var rendered = RenderWithTitle (file);
		var markerAt = (uint)MarkerAt (rendered.Span);
		Assert.AreEqual (markerAt, ReadStco (rendered.Span), "the self-contained index must move");
		Assert.AreNotEqual (payloadOffset, ReadStco (rendered.Span));
	}

	[TestMethod]
	public void Render_OnlyExternalDataReferenceIndex_DoesNotMoveChunkOffset ()
	{
		// The same dref has a self-contained entry, but stsd uses only the external index.
		var dref = CreateEntryListBox ("dref", CreateDataEntryUrlBox (null), CreateDataEntryUrlBox ("ext.bin"));
		var stsd = CreateEntryListBox ("stsd", CreateBareSampleEntry ("mp4a", 2));
		var file = FileWithChunkTrak (offset => TrakWithDinfAndStbl (offset, dref, stsd), out var payloadOffset);

		var rendered = RenderWithTitle (file);
		Assert.AreEqual (payloadOffset, ReadStco (rendered.Span), "external sample offsets must stay");
		Assert.AreNotEqual ((uint)MarkerAt (rendered.Span), ReadStco (rendered.Span));
	}

	[TestMethod]
	public void Render_OutOfRangeDataReferenceIndex_MovesChunkOffset ()
	{
		// Index 2 does not exist. Treat it as self-contained so the offset fix still runs.
		var dref = CreateEntryListBox ("dref", CreateDataEntryUrlBox ("ext.bin"));
		var stsd = CreateEntryListBox ("stsd", CreateBareSampleEntry ("mp4a", 2));
		var file = FileWithChunkTrak (offset => TrakWithDinfAndStbl (offset, dref, stsd), out var payloadOffset);

		var rendered = RenderWithTitle (file);
		var markerAt = (uint)MarkerAt (rendered.Span);
		Assert.AreEqual (markerAt, ReadStco (rendered.Span));
		Assert.AreNotEqual (payloadOffset, ReadStco (rendered.Span));
	}

	[TestMethod]
	public void Render_SampleEntryMissingDataReferenceIndex_MovesChunkOffset ()
	{
		// The sample entry is only its 8-byte header. Bytes at entry offset 14 are 0x0001 and must not be read.
		var dref = CreateEntryListBox ("dref", CreateDataEntryUrlBox ("ext.bin"));
		var file = FileWithChunkTrak (offset => TrakWithDinfAndStbl (offset, dref, StsdWithShortSampleEntry ()), out var payloadOffset);

		var rendered = RenderWithTitle (file);
		var markerAt = (uint)MarkerAt (rendered.Span);
		Assert.AreEqual (markerAt, ReadStco (rendered.Span), "a missing index is self-contained");
		Assert.AreNotEqual (payloadOffset, ReadStco (rendered.Span));
	}

	[TestMethod]
	public void Render_EmptyStsdWithExternalDref_DoesNotMoveChunkOffset ()
	{
		// stsd is present with entry_count 0, so it yields no data_reference_index.
		// An external dref entry still means this trak is not self-contained. ISO 14496-12 §8.7.2.
		var dref = CreateEntryListBox ("dref", CreateDataEntryUrlBox ("ext.bin"));
		var file = FileWithChunkTrak (offset => TrakWithDinfAndStbl (offset, dref, CreateEntryListBox ("stsd")), out var payloadOffset);

		var rendered = RenderWithTitle (file);
		Assert.AreEqual (payloadOffset, ReadStco (rendered.Span), "empty stsd plus an external dref must not move offsets");
		Assert.AreNotEqual ((uint)MarkerAt (rendered.Span), ReadStco (rendered.Span));
	}

	[TestMethod]
	public void Render_TruncatedStsdWithExternalDref_DoesNotMoveChunkOffset ()
	{
		// The sample entry declares 64 bytes, but stsd ends after 16. Bytes at the
		// data_reference_index position are 1. Entry 1 is self-contained, so reading them would
		// move this chunk. Entry 2 is external. An entry that cannot be read, when any dref entry
		// is external, stays. ISO 14496-12 §8.5.2 / §8.7.2.
		var dref = CreateEntryListBox ("dref", CreateDataEntryUrlBox (null), CreateDataEntryUrlBox ("ext.bin"));
		var file = FileWithChunkTrak (offset => TrakWithDinfAndStbl (offset, dref, TruncatedStsd ()), out var payloadOffset);

		var rendered = RenderWithTitle (file);
		Assert.AreEqual (payloadOffset, ReadStco (rendered.Span), "a truncated stsd with an external dref must not move");
		Assert.AreNotEqual ((uint)MarkerAt (rendered.Span), ReadStco (rendered.Span));
	}

	[TestMethod]
	public void Render_CompleteEntryBeforeTruncatedStsd_MovesThatChunkByMoovDelta ()
	{
		// dref entry 1 is self-contained and entry 2 is external. stsd entry 1 is complete and
		// names data_reference_index 1. Entry 2 declares a size that runs past the box.
		// stsc maps chunk 1 to description 1. ISO 14496-12 §8.5.2: that index was read, so
		// the chunk moves by the moov delta. Description 2 is past the last complete entry.
		// Any external dref means that chunk stays. Do not read the truncated entry as index 1.
		var dref = CreateEntryListBox ("dref", CreateDataEntryUrlBox (null), CreateDataEntryUrlBox ("ext.bin"));
		var stsd = CreateEntryListBox ("stsd", CreateBareSampleEntry ("mp4a", 1), TruncatedSampleEntry ());
		var stsc = CreateSampleToChunkBox ((1, 1), (2, 2));
		var file = FileWithChunkTrak (
			offset => TrakWithChunkOffsets (dref, stsd, stsc, false, offset, offset + 4),
			out var payloadOffset);

		var rendered = RenderWithTitle (file);
		var delta = BoxLength (rendered.Span, "moov"u8) - BoxLength (file, "moov"u8);
		var moved = ReadStco (rendered.Span, 0);
		Assert.IsTrue (delta > 0);
		Assert.AreEqual (payloadOffset + (uint)delta, moved, "the complete entry's chunk moves by the moov delta");
		Assert.AreEqual ((uint)MarkerAt (rendered.Span), moved);
		Assert.AreNotEqual (payloadOffset, moved);
		Assert.AreEqual (payloadOffset + 4, ReadStco (rendered.Span, 1), "a description past the last complete entry stays");
	}

	[TestMethod]
	public void Render_UnresolvableStsc_ExternalOnly_DoesNotMoveChunkOffset ()
	{
		// stsd has one entry. The stsc row asks for sample description 3, which is not there.
		// The only dref entry is external, so the chunk stays. ISO 14496-12 §8.7.4.
		var dref = CreateEntryListBox ("dref", CreateDataEntryUrlBox ("ext.bin"));
		var stsd = CreateEntryListBox ("stsd", CreateBareSampleEntry ("mp4a", 1));
		var stsc = CreateSampleToChunkBox ((1, 3));
		var file = FileWithChunkTrak (
			offset => TrakWithChunkOffsets (dref, stsd, stsc, false, offset),
			out var payloadOffset);

		var rendered = RenderWithTitle (file);
		Assert.AreEqual (payloadOffset, ReadStco (rendered.Span), "unresolved sample description on an external-only trak stays");
		Assert.AreNotEqual ((uint)MarkerAt (rendered.Span), ReadStco (rendered.Span));
	}

	[TestMethod]
	public void Render_ChunkBeforeFirstStscRow_ExternalOnly_DoesNotMoveChunkOffset ()
	{
		// first_chunk is 2, so chunk 1 has no row. §8.7.4 uses no description for it.
		// External-only: that chunk stays. Chunk 2 resolves to the external entry and stays.
		var dref = CreateEntryListBox ("dref", CreateDataEntryUrlBox ("ext.bin"));
		var stsd = CreateEntryListBox ("stsd", CreateBareSampleEntry ("mp4a", 1));
		var stsc = CreateSampleToChunkBox ((2, 1));
		var file = FileWithChunkTrak (
			offset => TrakWithChunkOffsets (dref, stsd, stsc, false, offset, offset + 4),
			out var payloadOffset);

		var rendered = RenderWithTitle (file);
		Assert.AreEqual (payloadOffset, ReadStco (rendered.Span, 0), "chunk before the first stsc row stays");
		Assert.AreEqual (payloadOffset + 4, ReadStco (rendered.Span, 1), "resolved external chunk stays");
		Assert.AreNotEqual ((uint)MarkerAt (rendered.Span), ReadStco (rendered.Span, 0));
	}

	[TestMethod]
	public void Render_ChunkBeforeFirstStscRow_MixedTrack_MovesThatChunk ()
	{
		// Not external-only. Chunk 1 has no row and moves. Chunk 2 uses the external description and stays.
		var dref = CreateEntryListBox ("dref", CreateDataEntryUrlBox (null), CreateDataEntryUrlBox ("ext.bin"));
		var stsd = CreateEntryListBox ("stsd", CreateBareSampleEntry ("mp4a", 1), CreateBareSampleEntry ("mp4a", 2));
		var stsc = CreateSampleToChunkBox ((2, 2));
		var file = FileWithChunkTrak (
			offset => TrakWithChunkOffsets (dref, stsd, stsc, false, offset, offset + 4),
			out var payloadOffset);

		var rendered = RenderWithTitle (file);
		var markerAt = (uint)MarkerAt (rendered.Span);
		Assert.AreEqual (markerAt, ReadStco (rendered.Span, 0), "chunk before the first stsc row moves");
		Assert.AreNotEqual (payloadOffset, ReadStco (rendered.Span, 0));
		Assert.AreEqual (payloadOffset + 4, ReadStco (rendered.Span, 1), "external chunk stays");
	}

	[TestMethod]
	public void Render_StscDescriptionIndexZero_ExternalOnly_DoesNotMoveChunkOffset ()
	{
		// sample_description_index is 1-based. Zero selects no entry. External-only: the offset stays.
		var dref = CreateEntryListBox ("dref", CreateDataEntryUrlBox ("ext.bin"));
		var stsd = CreateEntryListBox ("stsd", CreateBareSampleEntry ("mp4a", 1));
		var stsc = CreateSampleToChunkBox ((1, 0));
		var file = FileWithChunkTrak (
			offset => TrakWithChunkOffsets (dref, stsd, stsc, false, offset),
			out var payloadOffset);

		var rendered = RenderWithTitle (file);
		Assert.AreEqual (payloadOffset, ReadStco (rendered.Span), "description index 0 on an external-only trak stays");
		Assert.AreNotEqual ((uint)MarkerAt (rendered.Span), ReadStco (rendered.Span));
	}

	[TestMethod]
	public void Render_StscDescriptionIndexZero_MixedTrack_MovesChunkOffset ()
	{
		// Zero selects no entry. This trak is not external-only, so the chunk still moves.
		var dref = CreateEntryListBox ("dref", CreateDataEntryUrlBox (null), CreateDataEntryUrlBox ("ext.bin"));
		var stsd = CreateEntryListBox ("stsd", CreateBareSampleEntry ("mp4a", 1), CreateBareSampleEntry ("mp4a", 2));
		var stsc = CreateSampleToChunkBox ((1, 0));
		var file = FileWithChunkTrak (
			offset => TrakWithChunkOffsets (dref, stsd, stsc, false, offset),
			out var payloadOffset);

		var rendered = RenderWithTitle (file);
		var markerAt = (uint)MarkerAt (rendered.Span);
		Assert.AreEqual (markerAt, ReadStco (rendered.Span), "description index 0 on a mixed trak moves");
		Assert.AreNotEqual (payloadOffset, ReadStco (rendered.Span));
	}

	[TestMethod]
	public void Render_ManySelfContainedChunks_FindsEachChunksRowInLogSteps ()
	{
		// n chunks and n stsc rows, every dref entry self-contained; mdat stays a few bytes. Each chunk's row is found by
		// a binary search, so the save takes O(n log n) row lookups: a scan of the rows per chunk is quadratic.
		const int n = 8_192;

		var one = ChunkOffsetStepsOfASave (n);
		var four = ChunkOffsetStepsOfASave (4 * n);

		Assert.IsGreaterThanOrEqualTo (n, one, $"{one} steps for {n} chunks: the counter is not counting");
		Assert.IsLessThanOrEqualTo (6 * one, four, $"{one} steps for {n} chunks, {four} for {4 * n}: not n log n");
	}

	// A title save of a file with count chunks, one stsc row each, whose offsets sit past moov: the row lookups it
	// counts, after checking that the first and last offsets moved by the growth of moov.
	static long ChunkOffsetStepsOfASave (int count)
	{
		const uint synthetic = 0x1000_0000;
		var offsets = new uint[count];
		var rows = new (uint FirstChunk, uint SampleDescription)[count];
		for (var i = 0; i < count; i++) {
			offsets[i] = synthetic + (uint)i;
			rows[i] = ((uint)i + 1, 1u);
		}

		var trak = TrakWithChunkOffsets (
			CreateEntryListBox ("dref", CreateDataEntryUrlBox (null)),
			CreateEntryListBox ("stsd", CreateBareSampleEntry ("mp4a", 1)),
			CreateSampleToChunkBox (rows),
			false,
			offsets);
		var ftyp = CreateBox ("ftyp", "M4A "u8.ToArray ());
		var moov = CreateBox ("moov", trak);
		var file = Nesting.Concat (ftyp, moov, CreateBox ("mdat", Marker));
		var read = Mp4File.Read (file);
		Assert.IsTrue (read.IsSuccess, read.Error);
		read.File!.Title = "Hello";

		Mp4File.ChunkOffsetSteps = 0;
		var rendered = read.File.Render (file);
		var steps = Mp4File.ChunkOffsetSteps;

		Assert.IsFalse (rendered.IsEmpty);
		var delta = BoxLength (rendered.Span, "moov"u8) - BoxLength (file, "moov"u8);
		Assert.IsGreaterThan (0, delta);
		Assert.AreEqual (synthetic + (uint)delta, ReadStco (rendered.Span, 0));
		Assert.AreEqual (synthetic + (uint)(count - 1) + (uint)delta, ReadStco (rendered.Span, count - 1));
		return steps;
	}

	[TestMethod]
	public void Render_TruncatedDrefEntry_DoesNotReadNextBoxAsFlags ()
	{
		// The url entry declares 64 bytes, but dref ends after 16. The bytes at the flags
		// position are the next box (size 0), whose low bit is clear. That is not the self-contained flag.
		var entry = new byte[16];
		BinaryPrimitives.WriteUInt32BigEndian (entry, 64);
		Encoding.ASCII.GetBytes ("url ").CopyTo (entry, 4);
		BinaryPrimitives.WriteUInt32BigEndian (entry.AsSpan (8), 0);
		Encoding.ASCII.GetBytes ("nxtb").CopyTo (entry, 12);
		var dref = CreateEntryListBox ("dref", entry);
		var file = FileWithChunkTrak (offset => TrakWithDinfAndStbl (offset, dref, null), out var payloadOffset);

		var rendered = RenderWithTitle (file);
		var markerAt = (uint)MarkerAt (rendered.Span);
		Assert.AreEqual (markerAt, ReadStco (rendered.Span), "a truncated dref entry must not mark the trak external");
		Assert.AreNotEqual (payloadOffset, ReadStco (rendered.Span));
	}

	[TestMethod]
	public void Render_IllegalLargesize_DoesNotHideLaterStco ()
	{
		// size==1 with largesize 12 is below the 16-byte extended header, but 12 fits in the parent.
		var ftyp = CreateBox ("ftyp", "M4A "u8.ToArray ());
		var blob = IllegalLargesizeThenStco (0);
		var moov = CreateBox ("moov", Nesting.Concat (CreateBox ("mvhd", new byte[4]), blob));
		var mdat = CreateBox ("mdat", Marker);
		var payloadOffset = (uint)(ftyp.Length + moov.Length + 8);
		blob = IllegalLargesizeThenStco (payloadOffset);
		moov = CreateBox ("moov", Nesting.Concat (CreateBox ("mvhd", new byte[4]), blob));
		var file = Nesting.Concat (ftyp, moov, mdat);

		var rendered = RenderWithTitle (file);
		var markerAt = (uint)MarkerAt (rendered.Span);
		Assert.AreEqual (markerAt, ReadStco (rendered.Span));
		Assert.AreNotEqual (payloadOffset, ReadStco (rendered.Span));
	}

	[TestMethod]
	public void Render_BadFirstMoovChild_PutsUdtaAfterMvhd ()
	{
		// The first child is not a box, so mvhd and the old udta are both unread. udta must not be emitted first.
		var ftyp = CreateBox ("ftyp", "M4A "u8.ToArray ());
		var trak = Wrap (CreateChunkOffsetBox (0), "stbl", "minf", "mdia", "trak");
		var moov = CreateBox ("moov", Nesting.Concat (BadBox (), CreateBox ("mvhd", new byte[4]), trak, Udta ("Old")));
		var mdat = CreateBox ("mdat", Marker);
		var payloadOffset = (uint)(ftyp.Length + moov.Length + 8);
		trak = Wrap (CreateChunkOffsetBox (payloadOffset), "stbl", "minf", "mdia", "trak");
		moov = CreateBox ("moov", Nesting.Concat (BadBox (), CreateBox ("mvhd", new byte[4]), trak, Udta ("Old")));
		var file = Nesting.Concat (ftyp, moov, mdat);

		var read = Mp4File.Read (file);
		Assert.IsTrue (read.IsSuccess, read.Error);
		read.File!.Title = "New";
		var rendered = read.File.Render (file);
		Assert.IsFalse (rendered.IsEmpty);
		Assert.AreEqual (1, Count (rendered.Span, "udta"u8));
		Assert.IsTrue (IndexOf (rendered.Span, "Old"u8) < 0, "old title survived");
		var mvhdAt = IndexOf (rendered.Span, "mvhd"u8);
		var udtaAt = IndexOf (rendered.Span, "udta"u8);
		Assert.IsTrue (mvhdAt >= 0 && udtaAt > mvhdAt, "udta must follow mvhd");
		Assert.AreEqual ((uint)MarkerAt (rendered.Span), ReadStco (rendered.Span));
		Assert.AreNotEqual (payloadOffset, ReadStco (rendered.Span));
	}

	static BinaryData RenderWithTitle (byte[] file)
	{
		var read = Mp4File.Read (file);
		Assert.IsTrue (read.IsSuccess, read.Error);
		read.File!.Title = "Hello";
		var rendered = read.File.Render (file);
		Assert.IsFalse (rendered.IsEmpty);
		var again = Mp4File.Read (rendered.Span);
		Assert.IsTrue (again.IsSuccess, again.Error);
		Assert.AreEqual ("Hello", again.File!.Title);
		return rendered;
	}

	static byte[] BuildFastStart (out int payloadOffset)
	{
		var ftyp = CreateBox ("ftyp", "M4A "u8.ToArray ());
		var moov = CreateBox ("moov", CreateChunkOffsetBox (0));
		var mdat = CreateBox ("mdat", Marker);
		payloadOffset = ftyp.Length + moov.Length + 8;
		moov = CreateBox ("moov", CreateChunkOffsetBox ((uint)payloadOffset));
		return Nesting.Concat (ftyp, moov, mdat);
	}

	static byte[] Wrap (byte[] inner, params string[] parentsInnerFirst)
	{
		var current = inner;
		foreach (var type in parentsInnerFirst)
			current = CreateBox (type, current);
		return current;
	}

	static int MarkerAt (ReadOnlySpan<byte> data)
	{
		var at = IndexOf (data, Marker);
		Assert.IsTrue (at >= 0, "media marker missing");
		return at;
	}

	static int BoxLength (ReadOnlySpan<byte> data, ReadOnlySpan<byte> type)
	{
		var typeAt = IndexOf (data, type);
		Assert.IsTrue (typeAt >= 4);
		return (int)BinaryPrimitives.ReadUInt32BigEndian (data.Slice (typeAt - 4, 4));
	}

	static uint ReadStco (ReadOnlySpan<byte> data, int entry = 0)
	{
		var stco = IndexOf (data, "stco"u8);
		Assert.IsTrue (stco >= 0, "stco missing");
		var at = stco + 12 + (entry * 4);
		Assert.IsTrue (at + 4 <= data.Length);
		return BinaryPrimitives.ReadUInt32BigEndian (data.Slice (at, 4));
	}

	static ulong ReadCo64 (ReadOnlySpan<byte> data, int entry = 0)
	{
		var co64 = IndexOf (data, "co64"u8);
		Assert.IsTrue (co64 >= 0, "co64 missing");
		var at = co64 + 12 + (entry * 8);
		Assert.IsTrue (at + 8 <= data.Length);
		return BinaryPrimitives.ReadUInt64BigEndian (data.Slice (at, 8));
	}

	static int Count (ReadOnlySpan<byte> data, ReadOnlySpan<byte> pattern)
	{
		var count = 0;
		var start = 0;
		while (start <= data.Length - pattern.Length) {
			var rel = IndexOf (data.Slice (start), pattern);
			if (rel < 0)
				break;
			count++;
			start += rel + pattern.Length;
		}
		return count;
	}

	static int IndexOf (ReadOnlySpan<byte> data, ReadOnlySpan<byte> pattern)
	{
		for (var i = 0; i <= data.Length - pattern.Length; i++) {
			if (data.Slice (i, pattern.Length).SequenceEqual (pattern))
				return i;
		}
		return -1;
	}

	static byte[] BadBox () => CreateBoxWithDeclaredSize (7, "\0\0\0\0", [])[..7];

	// Padding makes this udta a different size from the rebuilt one, so moov (and stco) must move.
	static byte[] Udta (string title) =>
		CreateBox ("udta", Nesting.Concat (UdtaMeta (title), CreateBox ("free", new byte[32])));

	static byte[] FileWithChunkTrak (Func<uint, byte[]> buildTrak, out uint payloadOffset)
	{
		var ftyp = CreateBox ("ftyp", "M4A "u8.ToArray ());
		var trak = buildTrak (0);
		var moov = CreateBox ("moov", trak);
		var mdat = CreateBox ("mdat", Marker);
		payloadOffset = (uint)(ftyp.Length + moov.Length + 8);
		trak = buildTrak (payloadOffset);
		moov = CreateBox ("moov", trak);
		return Nesting.Concat (ftyp, moov, mdat);
	}

	static byte[] StsdWithShortSampleEntry ()
	{
		var entry = CreateBox ("mp4a", []);
		var bait = CreateBareSampleEntry ("mp4a", 1)[8..];
		return CreateFullBox ("stsd", 0, 0, Nesting.Concat ([0, 0, 0, 1], entry, bait));
	}

	// Declared sample-entry size is 64. Only these 16 bytes are present.
	// Bytes 8..15 look like the next box, and 0x0001 sits where data_reference_index would be.
	static byte[] TruncatedSampleEntry () =>
		CreateBoxWithDeclaredSize (64, "mp4a", [0, 0, 0, 8, (byte)'n', (byte)'x', 0x00, 0x01]);

	static byte[] TruncatedStsd () => CreateEntryListBox ("stsd", TruncatedSampleEntry ());

	static byte[] TrakWithDinfAndStbl (uint chunkOffset, byte[] dref, byte[]? stsd, bool useCo64 = false)
	{
		var chunks = useCo64 ? CreateChunkOffset64Box (chunkOffset) : CreateChunkOffsetBox (chunkOffset);
		var stbl = CreateBox ("stbl", stsd is null ? chunks : Nesting.Concat (stsd, chunks));
		var minf = CreateBox ("minf", Nesting.Concat (CreateBox ("dinf", dref), stbl));
		return CreateBox ("trak", Nesting.Concat (CreateBox ("tkhd", new byte[4]), CreateBox ("mdia", minf)));
	}

	static byte[] TrakWithTwoChunks (uint firstOffset, uint secondOffset, byte[] dref, byte[] stsd, byte[] stsc, bool useCo64 = false) =>
		TrakWithChunkOffsets (dref, stsd, stsc, useCo64, firstOffset, secondOffset);

	static byte[] TrakWithChunkOffsets (byte[] dref, byte[] stsd, byte[] stsc, bool useCo64, params uint[] offsets)
	{
		byte[] chunks;
		if (useCo64) {
			var wide = new ulong[offsets.Length];
			for (var i = 0; i < offsets.Length; i++)
				wide[i] = offsets[i];
			chunks = CreateChunkOffset64Box (wide);
		} else {
			chunks = CreateChunkOffsetBox (offsets);
		}

		var stbl = CreateBox ("stbl", Nesting.Concat (stsd, stsc, chunks));
		var minf = CreateBox ("minf", Nesting.Concat (CreateBox ("dinf", dref), stbl));
		return CreateBox ("trak", Nesting.Concat (CreateBox ("tkhd", new byte[4]), CreateBox ("mdia", minf)));
	}

	static byte[] StscBox () => CreateSampleToChunkBox ((1, 1), (2, 2));

	static byte[] TrakWithDref (uint offset, bool selfContained, bool useCo64)
	{
		var dinf = CreateBox ("dinf", CreateEntryListBox ("dref", CreateDataEntryUrlBox (selfContained ? null : "ext.bin")));
		var chunks = useCo64 ? CreateChunkOffset64Box (offset) : CreateChunkOffsetBox (offset);
		var minf = CreateBox ("minf", Nesting.Concat (dinf, CreateBox ("stbl", chunks)));
		return CreateBox ("trak", Nesting.Concat (CreateBox ("tkhd", new byte[4]), CreateBox ("mdia", minf)));
	}

	static byte[] IllegalLargesizeThenStco (uint chunkOffset)
	{
		var stco = CreateChunkOffsetBox (chunkOffset);
		// 16-byte size==1 header whose largesize is 12, overlapping a 12-byte free box, then stco.
		var head = CreateExtendedSizeBox ("XXXX", 12, [.. "free"u8, 0, 0, 0, 0]);
		return Nesting.Concat (head, stco);
	}

	static uint ReadStcoOccurrence (ReadOnlySpan<byte> data, int occurrence, int entry = 0)
	{
		var start = 0;
		var seen = 0;
		while (start <= data.Length - 4) {
			var rel = IndexOf (data.Slice (start), "stco"u8);
			if (rel < 0)
				break;
			if (seen == occurrence) {
				var at = start + rel + 12 + (entry * 4);
				Assert.IsTrue (at + 4 <= data.Length);
				return BinaryPrimitives.ReadUInt32BigEndian (data.Slice (at, 4));
			}
			seen++;
			start += rel + 4;
		}

		Assert.Fail ($"stco occurrence {occurrence} missing");
		return 0;
	}

	static byte[] UdtaMeta (string title) =>
		CreateIlstMetaBox (CreateIlstChild ("©nam", 1, Encoding.UTF8.GetBytes (title)));

	static byte[] TrakWithMeta (params byte[][] metaBody)
	{
		var meta = CreateBox ("meta", Nesting.Concat (metaBody));
		return CreateBox ("trak", Nesting.Concat (CreateBox ("tkhd", new byte[4]), CreateBox ("udta", meta)));
	}

	static byte[] FileWithMoov (params byte[][] children)
	{
		var ftyp = CreateBox ("ftyp", "M4A "u8.ToArray ());
		return Nesting.Concat (ftyp, CreateBox ("moov", Nesting.Concat (children)), CreateBox ("mdat", Marker));
	}

	static ReadOnlySpan<byte> TrakBytes (ReadOnlySpan<byte> file)
	{
		var typeAt = IndexOf (file, "trak"u8);
		Assert.IsTrue (typeAt >= 4);
		var length = BinaryPrimitives.ReadUInt32BigEndian (file.Slice (typeAt - 4, 4));
		return file.Slice (typeAt - 4, (int)length);
	}

	/// <summary>Three items whose offsets are both the base and the extent: in this file, external, and in idat.</summary>
	static byte[] Iloc (uint fileOffset, uint externalOffset, uint idatOffset) =>
		CreateIlocBox ((1, 0, 0, fileOffset, fileOffset), (1, 0, 1, externalOffset, externalOffset), (1, 1, 0, idatOffset, idatOffset));

	/// <summary>Three items: a base and extent that are the same, an extent alone, and a base and extent that differ.</summary>
	static byte[] IlocSums (uint both, uint extentOnly, uint splitBase, uint splitExtent) =>
		CreateIlocBox ((1, 0, 0, both, both), (2, 0, 0, 0, extentOnly), (3, 0, 0, splitBase, splitExtent));

	static ReadOnlySpan<byte> IlocBody (ReadOnlySpan<byte> file)
	{
		var typeAt = IndexOf (file, "iloc"u8);
		Assert.IsTrue (typeAt >= 4);
		var length = BinaryPrimitives.ReadUInt32BigEndian (file.Slice (typeAt - 4, 4));
		return file.Slice (typeAt + 4, (int)length - 8);
	}

	static uint ReadIlocOffset (ReadOnlySpan<byte> body, int item, bool baseOffset)
	{
		var at = 8 + (item * 16) + (baseOffset ? 6 : 12);
		return BinaryPrimitives.ReadUInt32BigEndian (body.Slice (at, 4));
	}

	static ulong ReadTfhdOffset (ReadOnlySpan<byte> data, int occurrence) =>
		ReadBoxField (data, "tfhd"u8, occurrence, 12, 8);

	static uint ReadSaio32 (ReadOnlySpan<byte> data)
	{
		var typeAt = IndexOf (data, "saio"u8);
		Assert.IsTrue (typeAt >= 0);
		return BinaryPrimitives.ReadUInt32BigEndian (data.Slice (typeAt + 20, 4));
	}

	static ulong ReadSaio64 (ReadOnlySpan<byte> data)
	{
		var start = 0;
		while (start <= data.Length - 4) {
			var rel = IndexOf (data.Slice (start), "saio"u8);
			if (rel < 0)
				break;
			var typeAt = start + rel;
			if (data[typeAt + 4] == 1)
				return BinaryPrimitives.ReadUInt64BigEndian (data.Slice (typeAt + 12, 8));
			start = typeAt + 4;
		}

		Assert.Fail ("version 1 saio missing");
		return 0;
	}

	static uint ReadTfraOffset (ReadOnlySpan<byte> data)
	{
		var typeAt = IndexOf (data, "tfra"u8);
		Assert.IsTrue (typeAt >= 0);
		return BinaryPrimitives.ReadUInt32BigEndian (data.Slice (typeAt + 24, 4));
	}

	static ulong ReadBoxField (ReadOnlySpan<byte> data, ReadOnlySpan<byte> type, int occurrence, int fieldAt, int width)
	{
		var start = 0;
		var seen = 0;
		while (start <= data.Length - type.Length) {
			var rel = IndexOf (data.Slice (start), type);
			if (rel < 0)
				break;
			if (seen == occurrence)
				return BinaryPrimitives.ReadUInt64BigEndian (data.Slice (start + rel + fieldAt, width));
			seen++;
			start += rel + type.Length;
		}

		Assert.Fail ($"{Encoding.ASCII.GetString (type)} occurrence {occurrence} missing");
		return 0;
	}
}
