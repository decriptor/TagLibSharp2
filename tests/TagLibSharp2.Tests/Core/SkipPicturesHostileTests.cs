// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Asf;
using TagLibSharp2.Core;
using TagLibSharp2.Mp4;
using TagLibSharp2.Tests.Asf;
using TagLibSharp2.Tests.Kit;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// Skip reads of crafted files stay inside the file and match a full read.
/// ISO/IEC 14496-12 §4.2: size 1 is a 64-bit largesize; a box that runs past its parent is malformed.
/// </summary>
[TestClass]
public sealed class SkipPicturesHostileTests
{
	const ulong OverflowingSize = 0x7FFF_FFFF_FFFF_FFFF;

	[TestMethod]
	[DataRow ("free", false)]
	[DataRow ("covr", false)]
	[DataRow ("mdat", false)]
	[DataRow ("free", true)]
	public void SkipRead_BoxWhoseEndOverflows_KeepsTheTitleAndStaysSmall (string type, bool insideMoov)
	{
		var bytes = Mp4WithTitle ("Hostile", Overflowing (type, OverflowingSize), insideMoov);
		var files = new MockFileSystem ();
		files.AddFile ("/hostile.m4a", bytes);

		var full = MediaFile.Read ("/hostile.m4a", files);
		Assert.IsTrue (full.IsSuccess, full.Error);
		Assert.AreEqual ("Hostile", full.Tag!.Title);

		// The bound is far below the declared size (2^63 - 1): the walk allocates for the bytes present, with a floor
		// for the fixed cost of a read (the hdlr of each meta goes through the Mp4QuickTimeKeys rule).
		MediaFileResult skip = null!;
		Bounds.AssertAllocatesAtMost (Math.Max (bytes.Length * 64, 16 * 1024), () => {
			skip = MediaFile.Read ("/hostile.m4a", new MediaReadOptions { SkipPictures = true }, files);
		}, type + (insideMoov ? " inside moov" : " top-level"));

		Assert.IsTrue (skip.IsSuccess, skip.Error);
		Assert.AreEqual ("Hostile", skip.Tag!.Title);
		Assert.AreEqual (0, skip.Tag.Pictures.Length);
		Assert.IsFalse (((IMediaFile)skip.File!).PicturesLoaded);
	}

	[TestMethod]
	public void SkipRead_ChildThatPassesItsParent_KeepsTheRestOfTheParentAsAFullReadDoes ()
	{
		// ISO/IEC 14496-12 §4.2: a box whose end is past its parent is malformed. A full read keeps the rest of the
		// parent as unparsed bytes and writes them back, so the skip copy keeps them too; neither reads past the
		// file or allocates the declared 1,000,000 bytes.
		var free = Overflowing ("free", 1_000_000);
		var tail = new byte[64 * 1024];
		var bytes = Mp4WithTitle ("Hostile", Concat (free, tail), extraInsideMoov: true);
		using var counted = new CountingStream (new MemoryStream (bytes, writable: false));

		MediaFileResult skip = null!;
		Bounds.AssertAllocatesAtMost (bytes.Length * 8, () => {
			skip = MediaFile.Read (counted, new MediaReadOptions { SkipPictures = true }, "past.m4a");
		}, "child past its parent");
		var full = MediaFile.Read (new MemoryStream (bytes, writable: false), "past.m4a");

		Assert.IsTrue (skip.IsSuccess, skip.Error);
		Assert.AreEqual ("Hostile", skip.Tag!.Title);
		Assert.AreEqual (0, skip.Tag.Pictures.Length);
		Assert.IsTrue (counted.BytesRead <= bytes.Length * 2, $"the walk read {counted.BytesRead} bytes of a {bytes.Length}-byte file");
		CollectionAssert.AreEqual (((Mp4File)full.File!).Render (bytes).ToArray (), ((Mp4File)skip.File!).Render (bytes).ToArray ());
	}

	// Past Mp4BoxParser.MaxContainerDepth the parser keeps a container as its bytes (#174), and the walk copies it as
	// it is. A chain 100,000 deep of a box the walk descends into (udta), of boxes the parser alone descends into
	// (free, stbl, edts, covr), and of free under an ISO meta, read on the kit child's small stack.
	[TestMethod]
	[DataRow ("udta", 60)]
	[DataRow ("free", 60)]
	[DataRow ("udta", Nesting.HostileDepth)]
	[DataRow ("free", Nesting.HostileDepth)]
	[DataRow ("stbl", Nesting.HostileDepth)]
	[DataRow ("edts", Nesting.HostileDepth)]
	[DataRow ("covr", Nesting.HostileDepth)]
	[DataRow ("meta", Nesting.HostileDepth)]
	public void SkipRead_ContainerNestedPastTheParserBound_IsTheFullReadWithoutPictures (string type, int depth)
	{
		var result = KitChild.Run (TimeSpan.FromMinutes (2), "kit-mp4-skip", depth.ToString (System.Globalization.CultureInfo.InvariantCulture), type);

		Assert.AreEqual (0, result.ExitCode, result.Describe ());
		Assert.Contains ($"mp4-skip depth={depth} same", result.Output, result.Describe ());
	}

	[TestMethod]
	[DataRow ("asf")]
	[DataRow ("asf-library")]
	public void AsfHeaderCopy_HoldsNoCover (string fixture)
	{
		// The ASF copy goes through AsfFile.Read, which drops the header bytes when a data object follows, so a
		// cover left in the copy shows only here: the copy itself must not hold it.
		var (_, bytes) = SkipPicturesFixtures.Large[fixture];
		var needle = SkipPicturesFixtures.LargeJpeg.AsSpan (30_000, 64).ToArray ();
		Assert.IsTrue (bytes.AsSpan ().IndexOf (needle) >= 0, fixture);

		using var copy = TagLibSharp2.Asf.AsfPictureSkip.ReadHeader (new MemoryStream (bytes, writable: false));

		Assert.IsNotNull (copy);
		Assert.IsTrue (copy.GetBuffer ().AsSpan (0, (int)copy.Length).IndexOf (needle) < 0, fixture + ": the header copy holds the cover");
	}

	// DSDIFF 1.5 §2.2: a chunk size is a 64-bit unsigned count. Near 2^64 a signed end wraps back onto the chunk,
	// which once stalled the walk on the same chunk forever. Run in a child so a hang ends in a timeout.
	[TestMethod]
	[DataRow ("COMT", "FFFFFFFFFFFFFFF4")]
	[DataRow ("COMT", "FFFFFFFFFFFFFFF3")]
	[DataRow ("DSD ", "FFFFFFFFFFFFFFF4")]
	[DataRow ("DSD ", "FFFFFFFFFFFFFFF3")]
	[DataRow ("DST ", "FFFFFFFFFFFFFFF4")]
	[DataRow ("ID3 ", "FFFFFFFFFFFFFFF4")]
	[DataRow ("ID3 ", "FFFFFFFFFFFFFFF3")]
	[DataRow ("ID3 ", "8000000000000000")]
	public void Dff_ChunkSizeNear2To64_EndsTheWalk (string id, string size)
	{
		var result = KitChild.Run (TimeSpan.FromSeconds (60), "kit-dff-size", id, size);

		Assert.AreEqual (0, result.ExitCode, result.Describe ());
		foreach (var entry in new[] { "stream", "data", "noseek" })
			Assert.Contains ($"{entry} same", result.Output, result.Describe ());
	}

	/// <summary>The child side of <see cref="Dff_ChunkSizeNear2To64_EndsTheWalk"/>: a full and a skip read per entry.</summary>
	public static int ReadDffWithHugeChunk (string id, ulong size)
	{
		var chunk = new byte[12];
		System.Text.Encoding.ASCII.GetBytes (id).CopyTo (chunk, 0);
		BinaryPrimitives.WriteUInt64BigEndian (chunk.AsSpan (4), size);
		var bytes = Concat (TestBuilders.Dff.CreateMinimal (), chunk);
		foreach (var entry in new[] { "stream", "data", "noseek" }) {
			// A skip read of bytes in memory walks them as a stream read does (see SkipPicturesPropertyTests).
			var full = SkipPicturesFixtures.Read (bytes, "huge.dff", "stream", skip: false);
			var skip = SkipPicturesFixtures.Read (bytes, "huge.dff", entry, skip: true);
			var same = full.IsSuccess == skip.IsSuccess && full.Error == skip.Error
				&& (!full.IsSuccess || Kit.Facts.Of (full.File, true) == Kit.Facts.Of (skip.File, true));
			Console.WriteLine ($"{entry} {(same ? "same" : "differs")} full={full.Error ?? "ok"} skip={skip.Error ?? "ok"}");
		}

		return 0;
	}

	// The rebuilt pages are read by the same packet scan, page limit and all: when they would be past it, the pages
	// are read as they are.
	[TestMethod]
	public void SkipRead_OggFlacAtThePageLimit_IsTheFullReadWithoutPictures ()
	{
		var bytes = SkipPicturesFixtures.OggFlacAtThePageLimit ();

		var full = SkipPicturesFixtures.Read (bytes, "limit.oga", "stream", skip: false);
		var skip = SkipPicturesFixtures.Read (bytes, "limit.oga", "stream", skip: true);

		Assert.IsTrue (full.IsSuccess, full.Error);
		Assert.AreEqual ("Hostile", full.Tag!.Title);
		Assert.IsTrue (skip.IsSuccess, skip.Error);
		Assert.AreEqual (Kit.Facts.Of (full.File, true), Kit.Facts.Of (skip.File, true));
	}

	// Walks that never hold the cover allocate less than it. MP4: a QuickTime meta starts with a child box, not with
	// version and flags (Mp4BoxParser.IsIsoMeta); read as an ISO meta, its children would not line up, and the walk
	// would copy the meta, artwork and all, for the parser. ASF: the header copy must not start at a size meant for
	// the header it came from, most of which is the picture.
	[TestMethod]
	[DataRow ("qt-keys")]
	[DataRow ("qt-keys-movie")]
	[DataRow ("mp4")]
	[DataRow ("asf")]
	[DataRow ("asf-library")]
	public void SkipRead_AllocatesLessThanTheCover (string fixture)
	{
		var (ext, bytes) = SkipPicturesFixtures.Large[fixture];
		SkipPicturesFixtures.Read (bytes, fixture + ext, "stream", skip: true);

		var allocated = Bounds.AllocatedBytes (() => SkipPicturesFixtures.Read (bytes, fixture + ext, "stream", skip: true));

		Assert.IsTrue (allocated < SkipPicturesFixtures.LargeJpeg.Length, $"{fixture}: the skip read allocated {allocated} bytes");
	}

	// The header size is a file-controlled QWORD (ASF spec §3.1). One that claims the whole of a 4 MB file must not
	// make the copy reserve that much up front: the copy holds only what the walk keeps.
	[TestMethod]
	public void AsfHeaderSizeOfTheWholeFile_DoesNotReserveIt ()
	{
		var (_, fixture) = SkipPicturesFixtures.All["asf"];
		var bytes = Concat (fixture, new byte[4 * 1024 * 1024]);
		BinaryPrimitives.WriteUInt64LittleEndian (bytes.AsSpan (16), (ulong)bytes.Length);
		var files = new MockFileSystem ();
		files.AddFile ("/claims.wma", bytes);
		MediaFile.Read ("/claims.wma", new MediaReadOptions { SkipPictures = true }, files);

		MediaFileResult skip = null!;
		var allocated = Bounds.AllocatedBytes (() => skip = MediaFile.Read ("/claims.wma", new MediaReadOptions { SkipPictures = true }, files));
		var full = MediaFile.Read ("/claims.wma", files);

		Assert.AreEqual (full.IsSuccess, skip.IsSuccess, full.Error + " / " + skip.Error);
		Assert.IsTrue (allocated < bytes.Length / 2, $"the skip read allocated {allocated} bytes for a {bytes.Length}-byte file");
	}

	// An ID3 chunk too long for one copy (over int.MaxValue bytes) that holds no tag. A full read stops at it; a skip
	// read must stop there too, not copy the chunk as a tag that failed to parse.
	[TestMethod]
	public void DffId3ChunkPastIntMaxValue_StopsAsAFullReadDoes ()
	{
		var chunk = new byte[12];
		"ID3 "u8.CopyTo (chunk);
		const ulong size = 0x9000_0000;
		BinaryPrimitives.WriteUInt64BigEndian (chunk.AsSpan (4), size);
		var head = Concat (TestBuilders.Dff.CreateMinimal (), chunk);
		var length = head.Length + (long)size;

		var full = MediaFile.Read (new Sparse (head, length), default, "huge.dff");
		MediaFileResult skip = null!;
		var allocated = Bounds.AllocatedBytes (() => skip = MediaFile.Read (new Sparse (head, length), new MediaReadOptions { SkipPictures = true }, "huge.dff"));

		Assert.AreEqual (full.IsSuccess, skip.IsSuccess, full.Error + " / " + skip.Error);
		Assert.AreEqual (Kit.Facts.Of (full.File, true), Kit.Facts.Of (skip.File, true));
		Assert.IsTrue (allocated < 16 * 1024 * 1024, $"the skip read allocated {allocated} bytes");
	}

	// A top-level box too long for one copy (over int.MaxValue bytes) ends the walk, as it ends the full read's loop.
	// The positions are those of the boxes copied, one for each, so the walk records none for the box it stops at.
	[TestMethod]
	public void Mp4TopLevelBoxPastIntMaxValue_RecordsOnlyTheBoxesCopied ()
	{
		var ftyp = TestBuilders.Mp4.CreateBox ("ftyp", "M4A \0\0\0\0M4A isom"u8.ToArray ());
		var moov = TestBuilders.Mp4.CreateBox ("moov", TestBuilders.Mp4.CreateBox ("udta", []));
		var free = new byte[8];
		const uint size = 0x9000_0000;
		BinaryPrimitives.WriteUInt32BigEndian (free, size);
		"free"u8.CopyTo (free.AsSpan (4));
		var head = Concat (ftyp, moov, free);
		var positions = new List<long> ();

		var kept = Mp4PictureSkip.Read (new Sparse (head, ftyp.Length + moov.Length + (long)size), positions);

		CollectionAssert.AreEqual (Concat (ftyp, moov), kept);
		CollectionAssert.AreEqual (new List<long> { 0, ftyp.Length }, positions);
	}

	// Reads as `head` followed by zeros, to `length` bytes, without holding them.
	sealed class Sparse (byte[] head, long length) : Stream
	{
		public override bool CanRead => true;

		public override bool CanSeek => true;

		public override bool CanWrite => false;

		public override long Length => length;

		public override long Position { get; set; }

		public override int Read (byte[] buffer, int offset, int count)
		{
			var n = (int)Math.Max (0, Math.Min (count, length - Position));
			for (var i = 0; i < n; i++)
				buffer[offset + i] = Position + i < head.Length ? head[Position + i] : (byte)0;
			Position += n;
			return n;
		}

		public override long Seek (long offset, SeekOrigin origin) =>
			Position = origin switch { SeekOrigin.Begin => offset, SeekOrigin.Current => Position + offset, _ => length + offset };

		public override void Flush ()
		{
		}

		public override void SetLength (long value) => throw new NotSupportedException ();

		public override void Write (byte[] buffer, int offset, int count) => throw new NotSupportedException ();
	}

	static byte[] Overflowing (string type, ulong largesize)
	{
		var box = new byte[16];
		BinaryPrimitives.WriteUInt32BigEndian (box, 1);
		box[4] = (byte)type[0];
		box[5] = (byte)type[1];
		box[6] = (byte)type[2];
		box[7] = (byte)type[3];
		BinaryPrimitives.WriteUInt64BigEndian (box.AsSpan (8), largesize);
		return box;
	}

	static byte[] Mp4WithTitle (string title, byte[] extra, bool extraInsideMoov)
	{
		var ftyp = TestBuilders.Mp4.CreateBox ("ftyp", "M4A \0\0\0\0M4A isom"u8.ToArray ());
		var data = TestBuilders.Mp4.CreateBox ("data", [0, 0, 0, 1, 0, 0, 0, 0, .. System.Text.Encoding.UTF8.GetBytes (title)]);
		var ilst = TestBuilders.Mp4.CreateBox ("ilst", TestBuilders.Mp4.CreateBox ("\u00A9nam", data));
		var hdlr = TestBuilders.Mp4.CreateBox ("hdlr", [.. new byte[8], .. "mdir"u8.ToArray (), .. new byte[13]]);
		var meta = TestBuilders.Mp4.CreateBox ("meta", [.. new byte[4], .. hdlr, .. ilst]);
		var udta = TestBuilders.Mp4.CreateBox ("udta", meta);
		var moovBody = extraInsideMoov ? Concat (udta, extra) : udta;
		var moov = TestBuilders.Mp4.CreateBox ("moov", moovBody);
		return extraInsideMoov ? Concat (ftyp, moov) : Concat (ftyp, moov, extra);
	}

	[TestMethod]
	public void SkipRead_ApeTagWithTrailingZeros_DropsTheCover ()
	{
		var picture = new byte[64 * 1024];
		picture[0] = 0xFF;
		picture[1] = 0xD8;
		var bytes = ApeWithTrailingZeros (picture);
		var files = new MockFileSystem ();
		files.AddFile ("/hostile.ape", bytes);

		var full = MediaFile.Read ("/hostile.ape", files);
		Assert.IsTrue (full.IsSuccess, full.Error);
		Assert.AreEqual ("Hostile", full.Tag!.Title);
		Assert.AreEqual (1, full.Tag.Pictures.Length);

		MediaFileResult skip = null!;
		Bounds.AssertAllocatesAtMost (picture.Length / 2, () => {
			skip = MediaFile.Read ("/hostile.ape", new MediaReadOptions { SkipPictures = true }, files);
		});

		Assert.IsTrue (skip.IsSuccess, skip.Error);
		Assert.AreEqual ("Hostile", skip.Tag!.Title);
		Assert.AreEqual (0, skip.Tag.Pictures.Length);
		Assert.IsFalse (((IMediaFile)skip.File!).PicturesLoaded);
	}

	static byte[] ApeWithTrailingZeros (byte[] picture)
	{
		var tag = new TagLibSharp2.Ape.ApeTag { Title = "Hostile" };
		tag.Pictures = [new TagLibSharp2.Ape.ApePicture ("cover.jpg", PictureType.FrontCover, new BinaryData (picture))];
		var rendered = tag.RenderWithOptions (includeHeader: true).ToArray ();
		var withGap = new byte[rendered.Length + 16];
		rendered.AsSpan (0, rendered.Length - 32).CopyTo (withGap);
		rendered.AsSpan (rendered.Length - 32).CopyTo (withGap.AsSpan (rendered.Length - 32 + 16));
		AddSize (withGap, 12, 16);
		AddSize (withGap, withGap.Length - 32 + 12, 16);

		var audio = new byte[180];
		"MAC "u8.CopyTo (audio);
		BinaryPrimitives.WriteUInt16LittleEndian (audio.AsSpan (4), 3990);
		BinaryPrimitives.WriteUInt32LittleEndian (audio.AsSpan (8), 52);
		BinaryPrimitives.WriteUInt32LittleEndian (audio.AsSpan (12), 24);
		BinaryPrimitives.WriteUInt32LittleEndian (audio.AsSpan (24), 1000);
		BinaryPrimitives.WriteUInt16LittleEndian (audio.AsSpan (52), 2000);
		BinaryPrimitives.WriteUInt32LittleEndian (audio.AsSpan (56), 4410);
		BinaryPrimitives.WriteUInt32LittleEndian (audio.AsSpan (60), 4410);
		BinaryPrimitives.WriteUInt32LittleEndian (audio.AsSpan (64), 100);
		BinaryPrimitives.WriteUInt16LittleEndian (audio.AsSpan (68), 16);
		BinaryPrimitives.WriteUInt16LittleEndian (audio.AsSpan (70), 2);
		BinaryPrimitives.WriteUInt32LittleEndian (audio.AsSpan (72), 44100);
		return Concat (audio, withGap);
	}

	static void AddSize (byte[] data, int offset, int extra)
	{
		var size = BinaryPrimitives.ReadUInt32LittleEndian (data.AsSpan (offset));
		BinaryPrimitives.WriteUInt32LittleEndian (data.AsSpan (offset), size + (uint)extra);
	}

	[TestMethod]
	[DataRow ("vorbis")]
	[DataRow ("opus")]
	public void SkipRead_CommentVendorLengthPastThePacket_FailsLikeAFullRead (string kind)
	{
		var bytes = kind == "opus"
			? TestBuilders.Opus.CreateMinimalFile ("Hostile", "Artist")
			: TestBuilders.Ogg.CreateMinimalFile ("Hostile", "Artist");
		var marker = kind == "opus" ? "OpusTags"u8 : new byte[] { 3, (byte)'v', (byte)'o', (byte)'r', (byte)'b', (byte)'i', (byte)'s' };
		var at = IndexOf (bytes, marker);
		Assert.IsTrue (at >= 0, "comment packet");
		var lengthAt = at + marker.Length;
		bytes[lengthAt] = 0xFF;
		bytes[lengthAt + 1] = 0xFF;
		bytes[lengthAt + 2] = 0xFF;
		bytes[lengthAt + 3] = 0xFF;
		var files = new MockFileSystem ();
		files.AddFile ("/hostile." + (kind == "opus" ? "opus" : "ogg"), bytes);
		var path = "/hostile." + (kind == "opus" ? "opus" : "ogg");

		var full = MediaFile.Read (path, files);
		MediaFileResult skip = null!;
		var allocated = Bounds.AssertAllocatesAtMost (bytes.Length * 64, () => {
			skip = MediaFile.Read (path, new MediaReadOptions { SkipPictures = true }, files);
		});

		Assert.IsFalse (full.IsSuccess, full.Error);
		Assert.IsFalse (skip.IsSuccess, skip.Error);
		Assert.AreEqual (full.Error, skip.Error);
		Assert.AreEqual ("Vendor string length overflow (exceeds maximum)", skip.Error);
		Assert.IsTrue (allocated < bytes.Length * 64);
	}

	// Vorbis I §5: a field length is a 32-bit unsigned value. 0x80000000 does not fit the
	// signed length the parser accepts, so a skip read has to fail with the parser's error.
	[TestMethod]
	[DataRow ("vorbis")]
	[DataRow ("opus")]
	public void SkipRead_CommentFieldLengthPastThePacket_FailsLikeAFullRead (string kind)
	{
		var bytes = kind == "opus"
			? TestBuilders.Opus.CreateMinimalFile ("Hostile", "Artist")
			: TestBuilders.Ogg.CreateMinimalFile ("Hostile", "Artist");
		var marker = kind == "opus" ? "OpusTags"u8 : new byte[] { 3, (byte)'v', (byte)'o', (byte)'r', (byte)'b', (byte)'i', (byte)'s' };
		var at = IndexOf (bytes, marker);
		Assert.IsTrue (at >= 0, "comment packet");
		var lengthAt = at + marker.Length;
		var vendorLen = BinaryPrimitives.ReadUInt32LittleEndian (bytes.AsSpan (lengthAt, 4));
		Assert.IsTrue (vendorLen < 10_000, "vendor length");
		var fieldLenAt = lengthAt + 4 + (int)vendorLen + 4;
		Assert.IsTrue (fieldLenAt + 4 <= bytes.Length, "field length");
		bytes[fieldLenAt] = 0x00;
		bytes[fieldLenAt + 1] = 0x00;
		bytes[fieldLenAt + 2] = 0x00;
		bytes[fieldLenAt + 3] = 0x80;
		var files = new MockFileSystem ();
		var path = "/hostile." + (kind == "opus" ? "opus" : "ogg");
		files.AddFile (path, bytes);

		var full = MediaFile.Read (path, files);
		MediaFileResult skip = null!;
		var allocated = Bounds.AssertAllocatesAtMost (bytes.Length * 64, () => {
			skip = MediaFile.Read (path, new MediaReadOptions { SkipPictures = true }, files);
		});

		Assert.IsFalse (full.IsSuccess, full.Error);
		Assert.IsFalse (skip.IsSuccess, skip.Error);
		Assert.AreEqual (full.Error, skip.Error);
		Assert.AreEqual ("Field 0 length overflow (exceeds maximum)", skip.Error);
		Assert.IsTrue (allocated < bytes.Length * 64);
	}

	// A field length that fits in 31 bits but runs past the packet is still malformed.
	// The walker must hand the parser the original count, not a rewritten one.
	[TestMethod]
	[DataRow ("vorbis")]
	[DataRow ("opus")]
	public void SkipRead_CommentFieldLongerThanThePacket_FailsLikeAFullRead (string kind)
	{
		var bytes = kind == "opus"
			? TestBuilders.Opus.CreateMinimalFile ("Hostile", "Artist")
			: TestBuilders.Ogg.CreateMinimalFile ("Hostile", "Artist");
		var marker = kind == "opus" ? "OpusTags"u8 : new byte[] { 3, (byte)'v', (byte)'o', (byte)'r', (byte)'b', (byte)'i', (byte)'s' };
		var at = IndexOf (bytes, marker);
		Assert.IsTrue (at >= 0, "comment packet");
		var lengthAt = at + marker.Length;
		var vendorLen = BinaryPrimitives.ReadUInt32LittleEndian (bytes.AsSpan (lengthAt, 4));
		var fieldLenAt = lengthAt + 4 + (int)vendorLen + 4;
		Assert.IsTrue (fieldLenAt + 4 <= bytes.Length, "field length");
		BinaryPrimitives.WriteUInt32LittleEndian (bytes.AsSpan (fieldLenAt, 4), 0x0010_0000);
		var files = new MockFileSystem ();
		var path = "/hostile." + (kind == "opus" ? "opus" : "ogg");
		files.AddFile (path, bytes);

		var full = MediaFile.Read (path, files);
		MediaFileResult skip = null!;
		var allocated = Bounds.AssertAllocatesAtMost (256 * 1024, () => {
			skip = MediaFile.Read (path, new MediaReadOptions { SkipPictures = true }, files);
		});

		Assert.IsFalse (full.IsSuccess, full.Error);
		Assert.IsFalse (skip.IsSuccess, skip.Error);
		Assert.AreEqual (full.Error, skip.Error);
		Assert.IsTrue (full.Error!.Contains ("Invalid field 0 length", StringComparison.Ordinal), full.Error);
		Assert.IsTrue (allocated <= 256 * 1024);
	}

	static int IndexOf (byte[] data, ReadOnlySpan<byte> marker)
	{
		for (var i = 0; i + marker.Length <= data.Length; i++) {
			if (data.AsSpan (i, marker.Length).SequenceEqual (marker))
				return i;
		}

		return -1;
	}

	[TestMethod]
	[DataRow (0x8000000000100018UL, false)]
	[DataRow (0UL, true)]
	public void SkipRead_AsfSizePastItsParent_KeepsTheTitleAndStaysSmall (ulong objectSize, bool record)
	{
		var bytes = record
			? AsfWithRecord ("Hostile", 0x0010_0000)
			: AsfWithObject (objectSize);
		var files = new MockFileSystem ();
		files.AddFile ("/hostile.wma", bytes);
		var full = MediaFile.Read ("/hostile.wma", files);
		Assert.IsTrue (full.IsSuccess, full.Error);
		Assert.AreEqual ("Hostile", full.Tag!.Title);

		MediaFileResult skip = null!;
		Bounds.AssertAllocatesAtMost (256 * 1024, () => {
			skip = MediaFile.Read ("/hostile.wma", new MediaReadOptions { SkipPictures = true }, files);
		});

		Assert.IsTrue (skip.IsSuccess, skip.Error);
		Assert.AreEqual ("Hostile", skip.Tag!.Title);
		Assert.AreEqual (0, skip.Tag.Pictures.Length);
		Assert.IsFalse (((IMediaFile)skip.File!).PicturesLoaded);
	}

	[TestMethod]
	public void SkipRead_AsfRecordLengthAtIntMax_DoesNotThrow ()
	{
		var bytes = AsfWithRecord ("Hostile", int.MaxValue);
		var files = new MockFileSystem ();
		files.AddFile ("/hostile.wma", bytes);

		var skip = MediaFile.Read ("/hostile.wma", new MediaReadOptions { SkipPictures = true }, files);

		Assert.IsTrue (skip.IsSuccess, skip.Error);
		Assert.AreEqual ("Hostile", skip.Tag!.Title);
		Assert.AreEqual (0, skip.Tag.Pictures.Length);
	}

	static byte[] AsfWithObject (ulong size)
	{
		var content = AsfTestBuilder.CreateContentDescriptionObject ("Hostile");
		var bad = new byte[24];
		AsfGuids.FilePropertiesObject.Render ().Span.CopyTo (bad);
		BinaryPrimitives.WriteUInt64LittleEndian (bad.AsSpan (16), size);
		return AsfTestBuilder.CreateHeaderObject (content, bad);
	}

	static byte[] AsfWithRecord (string nameText, uint dataLength)
	{
		var name = System.Text.Encoding.Unicode.GetBytes (nameText + "\0");
		var record = new byte[12 + name.Length];
		BinaryPrimitives.WriteUInt16LittleEndian (record.AsSpan (4), (ushort)name.Length);
		BinaryPrimitives.WriteUInt32LittleEndian (record.AsSpan (8), dataLength);
		name.CopyTo (record, 12);
		var libraryBody = new byte[2 + record.Length];
		BinaryPrimitives.WriteUInt16LittleEndian (libraryBody, 1);
		record.CopyTo (libraryBody, 2);
		var library = Object (AsfGuids.MetadataLibraryObject, libraryBody);
		var extensionBody = new byte[22 + library.Length];
		AsfGuids.HeaderObject.Render ().Span.CopyTo (extensionBody);
		BinaryPrimitives.WriteUInt32LittleEndian (extensionBody.AsSpan (18), (uint)library.Length);
		library.CopyTo (extensionBody, 22);
		var extension = Object (AsfGuids.HeaderExtensionObject, extensionBody);
		var content = AsfTestBuilder.CreateContentDescriptionObject ("Hostile");
		return AsfTestBuilder.CreateHeaderObject (content, extension);
	}

	static byte[] Object (AsfGuid guid, byte[] payload)
	{
		var result = new byte[24 + payload.Length];
		guid.Render ().Span.CopyTo (result);
		BinaryPrimitives.WriteUInt64LittleEndian (result.AsSpan (16), (ulong)result.Length);
		payload.CopyTo (result, 24);
		return result;
	}

	/// <summary>Skip-reads an MP4 whose udta boxes nest <paramref name="depth"/> deep. A throw is a failed run.</summary>
	public static int ReadNestedUdta (int depth, string type = "udta")
	{
		try {
			// "meta": the chain is under an ISO meta FullBox (ISO 14496-12 §8.11.1) below 40 udta, past the walked
			// depth.
			var chain = type == "meta"
				? Nesting.IsoBoxChain ("udta", 40, Nesting.IsoBox ("meta", Concat ([0, 0, 0, 0], Nesting.IsoBoxChain ("free", depth, Nesting.IsoBox ("free", [])))))
				: Nesting.IsoBoxChain (type, depth, Nesting.IsoBox ("free", []));
			var bytes = Mp4WithTitle ("Outer", chain, extraInsideMoov: true);
			var full = SkipPicturesFixtures.Read (bytes, "deep.m4a", "path", skip: false);
			var skip = SkipPicturesFixtures.Read (bytes, "deep.m4a", "path", skip: true);
			var same = full.IsSuccess == skip.IsSuccess && full.Error == skip.Error
				&& (!full.IsSuccess || Kit.Facts.Of (full.File, true) == Kit.Facts.Of (skip.File, true));
			var pictures = skip.Tag?.Pictures.Length ?? -1;
			Console.WriteLine ($"mp4-skip depth={depth} {(same ? "same" : "differs")} full={full.Error ?? "ok"} skip={skip.Error ?? "ok"} pictures={pictures}");
			return pictures > 0 ? 2 : 0;
		} catch (Exception ex) {
			Console.WriteLine ($"mp4-skip depth={depth} THREW {ex.GetType ().Name}: {ex.Message}");
			return 3;
		}
	}

	static byte[] Concat (params byte[][] parts)
	{
		var length = 0;
		foreach (var part in parts)
			length += part.Length;
		var result = new byte[length];
		var offset = 0;
		foreach (var part in parts) {
			part.CopyTo (result, offset);
			offset += part.Length;
		}

		return result;
	}
}
