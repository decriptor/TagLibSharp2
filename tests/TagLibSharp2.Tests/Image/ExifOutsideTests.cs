// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Image.Exif;
using TagLibSharp2.Tests.Core;
using static TagLibSharp2.Tests.Image.ImageTestBuilder;

namespace TagLibSharp2.Tests.Image;

/// <summary>
/// A length-changing edit saves and moves the bytes after the edited segment. A maker note's own bytes and a
/// trailer keep their contents. A pointer from the note at data after the image is not rewritten.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public class ExifOutsideTests
{
	static readonly byte[] Trailer = "TRAILER!"u8.ToArray ();

	static byte[] AssertCommentSaved (byte[] fileBytes, string name, string comment)
	{
		var file = Open (fileBytes, name);
		file.Tag!.Comment = comment;
		var save = file.SaveToFile ("/" + name, new MockFileSystem ());
		Assert.IsTrue (save.IsSuccess, save.Error);
		var output = file.Render ().ToArray ();
		Assert.AreEqual (comment, Open (output, name).Tag!.Comment);
		if (fileBytes.AsSpan ().EndsWith (Trailer))
			CollectionAssert.AreEqual (Trailer, output[^Trailer.Length..]);
		return output;
	}

	// The 18-byte directory whose first entry starts with <paramref name="tag"/> stays where it was.
	static void AssertSameDirectory (byte[] before, byte[] after, byte[] tag)
	{
		var at = before.AsSpan ().IndexOf (tag);
		Assert.IsTrue (at >= 2, "directory");
		CollectionAssert.AreEqual (before[(at - 2)..(at - 2 + 18)], after[(at - 2)..(at - 2 + 18)]);
	}

	static byte[] PngChunkPayload (byte[] file, string type)
	{
		var at = file.AsSpan ().IndexOf (System.Text.Encoding.ASCII.GetBytes (type));
		Assert.IsTrue (at >= 4);
		var length = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian (file.AsSpan (at - 4));
		return file[(at + 4)..(at + 4 + length)];
	}

	static void AssertCom (byte[] output, int at) =>
		CollectionAssert.AreEqual (new byte[] { 0xFF, 0xFE, 0x00, 0x05, (byte)'N', (byte)'e', (byte)'w' }, output[at..(at + 7)]);

	[TestMethod]
	public void Comment_OfAJpegWhoseMakerNoteNamesTheTrailer_IsSaved ()
	{
		var fileBytes = JpegWithExternalNote (located: true, trailer: true, comment: null);
		var output = AssertCommentSaved (fileBytes, "a.jpg", "New");
		Assert.AreEqual (fileBytes.Length + 7, output.Length);
		AssertSameDirectory (fileBytes, output, new byte[] { 0x01, 0x00, 0x07, 0x00 });
	}

	[TestMethod]
	public void Comment_OfTheSameLength_LeavesTheTrailerWhereTheNoteNamesIt ()
	{
		var fileBytes = JpegWithExternalNote (located: true, trailer: true, comment: "old");
		var file = Open (fileBytes, "a.jpg");
		file.Tag!.Comment = "new";
		var save = file.SaveToFile ("/a.jpg", new MockFileSystem ());

		Assert.IsTrue (save.IsSuccess, save.Error);
		var output = file.Render ().ToArray ();
		CollectionAssert.AreEqual (Trailer, output[^Trailer.Length..]);
		Assert.AreEqual (fileBytes.Length, output.Length);
	}

	[TestMethod]
	public void Comment_OfAJpegWithAnUnlocatedNoteAndATrailer_IsSaved ()
	{
		var fileBytes = JpegWithExternalNote (located: false, trailer: true, comment: null);
		var file = Open (fileBytes, "a.jpg");
		file.Tag!.Comment = "New";
		var save = file.SaveToFile ("/a.jpg", new MockFileSystem ());

		Assert.IsTrue (save.IsSuccess, save.Error);
		var output = file.Render ().ToArray ();
		CollectionAssert.AreEqual (Trailer, output[^Trailer.Length..]);
		AssertCom (output, 115);
		CollectionAssert.AreEqual ("COMMENT!"u8.ToArray (), output[94..102]);
	}

	[TestMethod]
	public void Comment_OfAJpegWhoseNoteNamesTheByteAfterTheFile_IsSaved ()
	{
		var fileBytes = JpegWithExternalNote (located: true, trailer: false, comment: null);
		var file = Open (fileBytes, "a.jpg");
		file.Tag!.Comment = "New";
		var save = file.SaveToFile ("/a.jpg", new MockFileSystem ());

		Assert.IsTrue (save.IsSuccess, save.Error);
		var output = file.Render ().ToArray ();
		AssertCom (output, 107);
		Assert.AreEqual (-1, output.AsSpan ().IndexOf ("COMMENT!"u8));
	}

	[TestMethod]
	public void Comment_OfAJpegWithAnUnlocatedNoteAndNoTrailer_IsSaved ()
	{
		var fileBytes = JpegWithExternalNote (located: false, trailer: false, comment: null);
		var file = Open (fileBytes, "a.jpg");
		file.Tag!.Comment = "New";
		var save = file.SaveToFile ("/a.jpg", new MockFileSystem ());

		Assert.IsTrue (save.IsSuccess, save.Error);
		var output = file.Render ().ToArray ();
		AssertCom (output, 115);
		CollectionAssert.AreEqual ("COMMENT!"u8.ToArray (), output[94..102]);
	}

	[TestMethod]
	public void Comment_ThatGrowsTheXmpPacket_IsSavedWhenTheNoteNamesTheTrailer ()
	{
		var packet = "<x:xmpmeta xmlns:x='adobe:ns:meta/'><rdf:RDF xmlns:rdf='http://www.w3.org/1999/02/22-rdf-syntax-ns#'><rdf:Description rdf:about='' xmlns:exif='http://ns.adobe.com/exif/1.0/'><exif:UserComment><rdf:Alt><rdf:li xml:lang='x-default'>Old</rdf:li></rdf:Alt></exif:UserComment></rdf:Description></rdf:RDF></x:xmpmeta>";
		var fileBytes = JpegWithExternalNote (located: true, trailer: true, comment: "abcde", xmp: packet);
		var output = AssertCommentSaved (fileBytes, "a.jpg", "newer");
		Assert.IsTrue (output.Length > fileBytes.Length);
		AssertSameDirectory (fileBytes, output, new byte[] { 0x01, 0x00, 0x07, 0x00 });
	}

	[TestMethod]
	public void Comment_OfAPngWhoseMakerNoteNamesBytesAfterIend_IsSaved ()
	{
		var fileBytes = PngWithExternalNote ();
		var output = AssertCommentSaved (fileBytes, "a.png", "New");
		Assert.IsTrue (output.Length > fileBytes.Length);
		AssertSameDirectory (fileBytes, output, new byte[] { 0x01, 0x00, 0x07, 0x00 });
	}

	[TestMethod]
	public void ArtistAndComment_OfAPngWhoseNoteNamesBytesAfterIend_SavesBothFields ()
	{
		var fileBytes = PngWithExternalNote ();
		var file = Open (fileBytes, "a.png");
		file.Tag!.Artist = "Ada";
		file.Tag.Comment = "New";
		var save = file.SaveToFile ("/a.png", new MockFileSystem ());

		Assert.IsTrue (save.IsSuccess, save.Error);
		var output = file.Render ().ToArray ();
		var again = Open (output, "a.png");
		Assert.AreEqual ("Ada", again.Tag!.Artist);
		Assert.AreEqual ("New", again.Tag.Comment);
		CollectionAssert.AreEqual (Trailer, output[^Trailer.Length..]);
		Assert.IsTrue (output.Length > fileBytes.Length);
		AssertSameDirectory (fileBytes, output, new byte[] { 0x01, 0x00, 0x07, 0x00 });
	}

	[TestMethod]
	public void Comment_OfAPngWithAnUnlocatedNoteAndBytesAfterIend_IsSaved ()
	{
		var fileBytes = PngWithUnlocatedNote ();
		var file = Open (fileBytes, "a.png");
		file.Tag!.Comment = "New";
		var save = file.SaveToFile ("/a.png", new MockFileSystem ());

		Assert.IsTrue (save.IsSuccess, save.Error);
		var output = file.Render ().ToArray ();
		CollectionAssert.AreEqual (Trailer, output[^Trailer.Length..]);
		CollectionAssert.AreEqual ("Comment\0New"u8.ToArray (), output[135..146]);
	}

	[TestMethod]
	public void Comment_OfTheSameLength_IsSavedWhenAnUnlocatedNoteNamesNothing ()
	{
		var fileBytes = JpegWithExternalNote (located: false, trailer: true, comment: "old");
		var file = Open (fileBytes, "a.jpg");
		file.Tag!.Comment = "new";
		var save = file.SaveToFile ("/a.jpg", new MockFileSystem ());

		Assert.IsTrue (save.IsSuccess, save.Error);
		var output = file.Render ().ToArray ();
		CollectionAssert.AreEqual (Trailer, output[^Trailer.Length..]);
		Assert.AreEqual (fileBytes.Length, output.Length);
	}

	[TestMethod]
	public void Comment_OfAJpegWithAnUnlocatedNoteAndNoEndOfImage_IsSaved ()
	{
		var fileBytes = JpegWithExternalNote (located: false, trailer: false, comment: null);
		// Drop the EOI and leave a marker prefix with no second byte, so the scan has no end of image.
		fileBytes = [.. fileBytes[..^2], 0xFF];
		var file = Open (fileBytes, "a.jpg");
		file.Tag!.Comment = "New";
		var save = file.SaveToFile ("/a.jpg", new MockFileSystem ());

		Assert.IsTrue (save.IsSuccess, save.Error);
		var output = file.Render ().ToArray ();
		AssertCom (output, 115);
		CollectionAssert.AreEqual ("COMMENT!"u8.ToArray (), output[94..102]);
	}

	[TestMethod]
	public void Comment_OfAGifWithBytesAfterTheTrailer_IsSaved ()
	{
		var gif = Concat (Gif (GifComment ("old")), "AFTER"u8.ToArray ());
		var file = Open (gif, "a.gif");
		file.Tag!.Comment = "new";
		var save = file.SaveToFile ("/a.gif", new MockFileSystem ());

		Assert.IsTrue (save.IsSuccess, save.Error);
		var output = file.Render ().ToArray ();
		CollectionAssert.AreEqual ("AFTER"u8.ToArray (), output[^5..]);
	}

	// Maker note at the start of its blob. When located, its one entry names the trailer. The comment segment,
	// when present, is the same length as a later "newer" or "old"/"new" replacement.
	static byte[] JpegWithExternalNote (bool located, bool trailer, string? comment, string? xmp = null)
	{
		byte[] Tiff (int offset)
		{
			var header = located ? Array.Empty<byte> () : "OLYMP\0\u0001\0"u8.ToArray ();
			const int ifd0 = 8;
			var exif = ifd0 + 2 + 12 + 4;
			var note = exif + 2 + (2 * 12) + 4;
			var noteLen = header.Length + 2 + 12 + 4;
			var commentAt = note + noteLen;
			var length = commentAt + 8;
			var tiff = new TiffBuilder (length).Header (ifd0);
			tiff.Table (ifd0, [(0x8769, 4, 1, exif)]);
			tiff.Table (exif, [(0x927C, 7, noteLen, note), (0x9286, 7, 8, commentAt)]);
			tiff.Bytes (note, header);
			tiff.Entries (note + header.Length, (0x0001, 7, Trailer.Length, offset));
			tiff.Bytes (commentAt, "COMMENT!"u8);
			return tiff.ToArray ();
		}

		var segments = new List<byte[]> ();
		if (comment is not null)
			segments.Add (JpegSegment (0xFE, System.Text.Encoding.ASCII.GetBytes (comment)));
		if (xmp is not null)
			segments.Add (JpegXmp (xmp));
		byte[] Wrap (byte[] tiff)
		{
			var parts = new List<byte[]> { JpegExif (tiff) };
			parts.AddRange (segments);
			return Jpeg (parts.ToArray ());
		}

		var wrapped = Wrap (Tiff (0));
		var offset = wrapped.Length - 12;
		var jpeg = Wrap (Tiff (offset));
		return trailer ? Concat (jpeg, Trailer) : jpeg;
	}

	static byte[] PngWithExternalNote ()
	{
		byte[] Tiff (int offset)
		{
			const int ifd0 = 8;
			var exif = ifd0 + 2 + 12 + 4;
			var note = exif + 2 + (2 * 12) + 4;
			var noteLen = 2 + 12 + 4;
			var length = note + noteLen;
			var tiff = new TiffBuilder (length).Header (ifd0);
			tiff.Table (ifd0, [(0x8769, 4, 1, exif)]);
			tiff.Table (exif, [(0x927C, 7, noteLen, note), (0x9286, 7, 4, 0x41424344)]);
			tiff.Entries (note, (0x0001, 7, Trailer.Length, offset));
			return tiff.ToArray ();
		}

		byte[] Wrap (byte[] tiff) => Concat (Png (PngChunk ("eXIf", tiff)), Trailer);
		var probe = Wrap (Tiff (0));
		var marker = "II*"u8.ToArray ();
		var tiffBase = 0;
		for (var i = 0; i + 3 <= probe.Length; i++) {
			if (probe[i] == marker[0] && probe[i + 1] == marker[1] && probe[i + 2] == marker[2]) {
				tiffBase = i;
				break;
			}
		}

		var offset = probe.Length - Trailer.Length - tiffBase;
		return Wrap (Tiff (offset));
	}

	[TestMethod]
	public void Comment_OfAJpegWhoseMarkerByteIsStuffed_IsSavedWhenTheNoteIsUnlocated ()
	{
		var fileBytes = JpegWithExternalNote (located: false, trailer: true, comment: null);
		var eoi = fileBytes.Length - Trailer.Length - 2;
		fileBytes[eoi - 1] = 0x00;
		var file = Open (fileBytes, "a.jpg");
		file.Tag!.Comment = "New";

		var save = file.SaveToFile ("/a.jpg", new MockFileSystem ());

		Assert.IsTrue (save.IsSuccess, save.Error);
		var output = file.Render ().ToArray ();
		CollectionAssert.AreEqual (Trailer, output[^Trailer.Length..]);
		AssertCom (output, 115);
		CollectionAssert.AreEqual ("COMMENT!"u8.ToArray (), output[94..102]);
	}

	[TestMethod]
	public void Comment_OfTheSameLength_IsSavedWhenThePngTrailerStays ()
	{
		var fileBytes = PngNaming (fileAt: -1, comment: "abcd", between: false);
		var file = Open (fileBytes, "a.png");
		file.Tag!.Comment = "wxyz";

		var save = file.SaveToFile ("/a.png", new MockFileSystem ());

		Assert.IsTrue (save.IsSuccess, save.Error);
		var output = file.Render ().ToArray ();
		CollectionAssert.AreEqual (Trailer, output[^Trailer.Length..]);
		Assert.AreEqual (fileBytes.Length, output.Length);
	}

	[TestMethod]
	public void Comment_IsSavedWhenTheNamedByteIsStrictlyAfterThePngChunk ()
	{
		var fileBytes = PngNaming (fileAt: -1, comment: "abcd", between: true);
		var output = AssertCommentSaved (fileBytes, "a.png", "longer");
		Assert.IsTrue (output.Length > fileBytes.Length);
	}

	[TestMethod]
	public void Comment_OfTheSameLength_IsSavedWhenTheNoteNamesTheCrc ()
	{
		var fileBytes = PngNaming (fileAt: int.MinValue, comment: "abcd", between: true);
		var file = Open (fileBytes, "a.png");
		file.Tag!.Comment = "wxyz";

		var save = file.SaveToFile ("/a.png", new MockFileSystem ());

		Assert.IsTrue (save.IsSuccess, save.Error);
		var output = file.Render ().ToArray ();
		CollectionAssert.AreEqual (Trailer, output[^Trailer.Length..]);
		Assert.AreEqual (fileBytes.Length, output.Length);
	}

	[TestMethod]
	public void Comment_IsSavedWhenTheSignedNoteNamesTheByteAfterIdat ()
	{
		var fileBytes = PngNaming (fileAt: -4, comment: null, between: true, signature: true);
		var output = AssertCommentSaved (fileBytes, "a.png", "New");
		Assert.IsTrue (output.Length > fileBytes.Length);
		CollectionAssert.AreEqual (PngChunkPayload (fileBytes, "IDAT"), PngChunkPayload (output, "IDAT"));
	}

	[TestMethod]
	public void Comment_IsSavedWhenTheNoteNamesTheLastTrailerByte ()
	{
		var fileBytes = PngNaming (fileAt: -2, comment: "abcd", between: true);
		var output = AssertCommentSaved (fileBytes, "a.png", "longer");
		Assert.IsTrue (output.Length > fileBytes.Length);
	}

	[TestMethod]
	public void Comment_IsSavedWhenTheNoteNamesTheByteAfterIdat ()
	{
		var fileBytes = PngNaming (fileAt: -3, comment: "abcd", between: true);
		var output = AssertCommentSaved (fileBytes, "a.png", "longer");
		Assert.IsTrue (output.Length > fileBytes.Length);
		CollectionAssert.AreEqual (PngChunkPayload (fileBytes, "IDAT"), PngChunkPayload (output, "IDAT"));
	}

	[TestMethod]
	public void Comment_OfAPngWhoseHexProfileIsNotLocated_IsSaved ()
	{
		var fileBytes = PngWithUnlocatedHexProfile ();
		var file = Open (fileBytes, "a.png");
		file.Tag!.Comment = "longer";

		var save = file.SaveToFile ("/a.png", new MockFileSystem ());

		Assert.IsTrue (save.IsSuccess, save.Error);
		var output = file.Render ().ToArray ();
		// The raw profile is zlib, so its bytes are not at one index on every runtime. The comment chunk is exact.
		CollectionAssert.AreEqual (Trailer, output[^Trailer.Length..]);
		CollectionAssert.AreEqual (Text ("Comment", "longer"), PngTextChunk (output, "tEXt", "Comment"));
		Assert.AreEqual ("abcd", Open (fileBytes, "a.png").Tag!.Comment);
		Assert.AreEqual ("longer", Open (output, "a.png").Tag!.Comment);
	}

	// An Apple note carries its own "MM" header, so its offsets stay inside the note. The MPF image after the EOI
	// is the gain map ShiftMpEntries already rewrites. UserComment and XPComment are the two comment copies.
	[TestMethod]
	[DataRow (false)]
	[DataRow (true)]
	public void Comment_OfAnAppleNoteWithAnMpfImage_IsSaved (bool xpComment)
	{
		var second = Jpeg (JpegSegment (0xFE, "gain map"u8.ToArray ()));
		var fileBytes = MpfJpeg (JpegExif (AppleExif (xpComment)), [], second, out _);
		var file = Open (fileBytes, "a.jpg");
		file.Tag!.Comment = "new";

		var save = file.SaveToFile ("/a.jpg", new MockFileSystem ());

		Assert.IsTrue (save.IsSuccess, save.Error);
		var output = file.Render ().ToArray ();
		CollectionAssert.AreEqual ("Apple iOS\0"u8.ToArray (), output[90..100]);
		CollectionAssert.AreEqual (new byte[] { 0xFF, 0xFE, 0x00, 0x05, (byte)'n', (byte)'e', (byte)'w' }, output[201..208]);
		CollectionAssert.AreEqual (second, output[MpfSecondImage (output)..], xpComment ? "XPComment" : "UserComment");
	}

	// A kept entry can name an offset past the file (TIFF type 12, eight bytes, so the value is a pointer).
	// Bytes after the EOI are not that offset, so a comment edit still saves.
	[TestMethod]
	public void Comment_IsSavedWhenAKeptOffsetIsPastTheFileAndBytesFollowTheEoi ()
	{
		const int ifd0 = 8;
		var exif = ifd0 + 2 + 12 + 4;
		var commentAt = exif + 2 + (2 * 12) + 4;
		var tiff = new TiffBuilder (commentAt + 8).Header (ifd0);
		tiff.Table (ifd0, [(0x8769, 4, 1, exif)]);
		tiff.Table (exif, [(0x9003, 12, 1, 0x31323334), (0x9286, 7, 8, commentAt)]);
		tiff.Bytes (commentAt, "COMMENT!"u8);
		var fileBytes = Concat (Jpeg (JpegExif (tiff.ToArray ())), Trailer);
		var file = Open (fileBytes, "a.jpg");
		file.Tag!.Comment = "New";

		var save = file.SaveToFile ("/a.jpg", new MockFileSystem ());

		Assert.IsTrue (save.IsSuccess, save.Error);
		var output = file.Render ().ToArray ();
		CollectionAssert.AreEqual (Trailer, output[^Trailer.Length..]);
		AssertCom (output, 89);
		Assert.AreEqual (-1, output.AsSpan ().IndexOf ("COMMENT!"u8));
	}

	// "NOTE", then a two-entry IFD. Entry 0 is four inline ASCII bytes. Entry 1 names five bytes at a TIFF offset:
	// inside the file past the Exif block, past the end of the file, or exactly at that end.
	[TestMethod]
	[DataRow ("jpeg", "in-file", false, DisplayName = "jpeg entry past the Exif block")]
	[DataRow ("jpeg", "past-file", true, DisplayName = "jpeg offset past the file, bytes after EOI")]
	[DataRow ("jpeg", "past-file", false, DisplayName = "jpeg offset past the file, no trailing bytes")]
	[DataRow ("jpeg", "file-end", true, DisplayName = "jpeg offset at the end of the file")]
	[DataRow ("png", "in-file", false, DisplayName = "png entry past the eXIf chunk")]
	[DataRow ("png", "past-file", true, DisplayName = "png offset past the file, bytes after IEND")]
	[DataRow ("png", "past-file", false, DisplayName = "png offset past the file, no trailing bytes")]
	[DataRow ("png", "file-end", true, DisplayName = "png offset at the end of the file")]
	public void Comment_WhenAnAsciiPrefixedNoteNamesPastTheTiff (string carrier, string where, bool trailer)
	{
		var fileBytes = AsciiPrefixedNote (carrier, where, trailer);
		var file = Open (fileBytes, carrier == "jpeg" ? "a.jpg" : "a.png");
		file.Tag!.Comment = "New";
		var save = file.SaveToFile (carrier == "jpeg" ? "/a.jpg" : "/a.png", new MockFileSystem ());
		Assert.IsTrue (save.IsSuccess, save.Error);
		var output = file.Render ().ToArray ();
		var again = Open (output, carrier == "jpeg" ? "a.jpg" : "a.png");
		Assert.AreEqual ("New", again.Tag!.Comment);
		// The note is not located, so the old UserComment value stays where it was. The new comment is the marker
		// spliced in front of the scan or the IDAT.
		if (carrier == "jpeg") {
			Assert.AreEqual (trailer ? 148 : 140, fileBytes.Length);
			Assert.AreEqual (trailer ? 155 : 147, output.Length);
			CollectionAssert.AreEqual (new byte[] { 0xFF, 0xFE, 0x00, 0x05, (byte)'N', (byte)'e', (byte)'w' }, output[123..130]);
			CollectionAssert.AreEqual ("COMMENT!"u8.ToArray (), output[102..110]);
			CollectionAssert.AreEqual ("abcd"u8.ToArray (), output[82..86]);
		} else {
			Assert.AreEqual (trailer ? 179 : 171, fileBytes.Length);
			Assert.AreEqual (trailer ? 202 : 194, output.Length);
			CollectionAssert.AreEqual ("Comment\0New"u8.ToArray (), output[151..162]);
			CollectionAssert.AreEqual ("COMMENT!"u8.ToArray (), output[131..139]);
			CollectionAssert.AreEqual ("abcd"u8.ToArray (), output[111..115]);
		}

		if (trailer)
			CollectionAssert.AreEqual (Trailer, output[^Trailer.Length..]);
	}

	// A kept DOUBLE names an offset past the file, and bytes follow the EOI or IEND. An Apple note is not located,
	// but it does not name that offset. Tag 0x9004 is the same bytes with no maker note.
	[TestMethod]
	[DataRow ("jpeg", true, DisplayName = "jpeg Apple note, kept offset past the file, trailer")]
	[DataRow ("jpeg", false, DisplayName = "jpeg tag 0x9004, kept offset past the file, trailer")]
	[DataRow ("png", true, DisplayName = "png Apple note, kept offset past the file, trailer")]
	[DataRow ("png", false, DisplayName = "png tag 0x9004, kept offset past the file, trailer")]
	public void Comment_IsSavedWhenAKeptOffsetPastTheFileMeetsAnAppleNoteAndATrailer (string carrier, bool makerNote)
	{
		var fileBytes = KeptOffsetPastFileWithAppleNote (carrier, makerNote);
		var file = Open (fileBytes, carrier == "jpeg" ? "a.jpg" : "a.png");
		file.Tag!.Comment = "New";
		var save = file.SaveToFile (carrier == "jpeg" ? "/a.jpg" : "/a.png", new MockFileSystem ());

		Assert.IsTrue (save.IsSuccess, save.Error);
		var output = file.Render ().ToArray ();
		var again = Open (output, carrier == "jpeg" ? "a.jpg" : "a.png");
		Assert.AreEqual ("New", again.Tag!.Comment);
		var oldComment = makerNote ? "COMMENT!"u8.ToArray () : new byte[8];
		if (carrier == "jpeg") {
			Assert.AreEqual (158, fileBytes.Length);
			Assert.AreEqual (165, output.Length);
			CollectionAssert.AreEqual (new byte[] { 0xFF, 0xFE, 0x00, 0x05, (byte)'N', (byte)'e', (byte)'w' }, output[133..140]);
			CollectionAssert.AreEqual (oldComment, output[80..88]);
			CollectionAssert.AreEqual ("Apple iOS\0"u8.ToArray (), output[88..98]);
		} else {
			Assert.AreEqual (189, fileBytes.Length);
			Assert.AreEqual (212, output.Length);
			CollectionAssert.AreEqual ("Comment\0New"u8.ToArray (), output[161..172]);
			CollectionAssert.AreEqual (oldComment, output[109..117]);
			CollectionAssert.AreEqual ("Apple iOS\0"u8.ToArray (), output[117..127]);
		}

		CollectionAssert.AreEqual (Trailer, output[^Trailer.Length..]);
	}

	// Nikon type 3 ("Nikon", NUL, version, then its own TIFF header) plus a JPEG appended after the EOI.
	[TestMethod]
	public void Comment_OfANikonType3NoteWithAPreviewAfterTheEoi_IsSaved ()
	{
		var preview = Jpeg (JpegSegment (0xFE, "preview"u8.ToArray ()));
		var fileBytes = Concat (Jpeg (JpegExif (NikonExif ())), preview);
		var file = Open (fileBytes, "a.jpg");
		file.Tag!.Comment = "new";

		var save = file.SaveToFile ("/a.jpg", new MockFileSystem ());

		Assert.IsTrue (save.IsSuccess, save.Error);
		var output = file.Render ().ToArray ();
		CollectionAssert.AreEqual ("Nikon\0"u8.ToArray (), output[81..87]);
		CollectionAssert.AreEqual (new byte[] { 0xFF, 0xFE, 0x00, 0x05, (byte)'n', (byte)'e', (byte)'w' }, output[112..119]);
		CollectionAssert.AreEqual (preview, output[^preview.Length..]);
	}

	// 0x9003 names the eight bytes of an APP12 segment or a prVt chunk just after the Exif block. Those bytes sit
	// before the comment splice, so they stay put. 0x9004 names the trailer after EOI or IEND, which the splice moves.
	[TestMethod]
	[DataRow ("jpeg", true, DisplayName = "jpeg nearer DOUBLE and the trailer")]
	[DataRow ("png", true, DisplayName = "png nearer DOUBLE and the trailer")]
	[DataRow ("jpeg", false, DisplayName = "jpeg only the nearer DOUBLE")]
	[DataRow ("png", false, DisplayName = "png only the nearer DOUBLE")]
	public void Comment_WhenANearerKeptDoubleSitsBeforeTheSplice (string carrier, bool namesTrailer)
	{
		var fileBytes = NearerDouble (carrier, namesTrailer);
		var nearAt = fileBytes.AsSpan ().IndexOf ("LOWBYTES"u8);
		var file = Open (fileBytes, carrier == "jpeg" ? "a.jpg" : "a.png");
		file.Tag!.Comment = "New";
		var save = file.SaveToFile (carrier == "jpeg" ? "/a.jpg" : "/a.png", new MockFileSystem ());
		Assert.IsTrue (save.IsSuccess, save.Error);
		var output = file.Render ().ToArray ();
		Assert.AreEqual ("New", Open (output, carrier == "jpeg" ? "a.jpg" : "a.png").Tag!.Comment);
		Assert.AreEqual (nearAt, output.AsSpan ().IndexOf ("LOWBYTES"u8));
		CollectionAssert.AreEqual (Trailer, output[^Trailer.Length..]);
		Assert.IsTrue (output.Length > fileBytes.Length);
	}

	// The trailer entry is recorded first and the nearer entry second. Both stay: the nearer bytes do not move,
	// and the trailer keeps its contents at the new end.
	[TestMethod]
	[DataRow ("jpeg")]
	[DataRow ("png")]
	public void Comment_WhenTheTrailerDoubleIsRecordedBeforeTheNearerOne (string carrier)
	{
		var fileBytes = NearerDouble (carrier, namesTrailer: true, trailerFirst: true);
		var nearAt = fileBytes.AsSpan ().IndexOf ("LOWBYTES"u8);
		var output = AssertCommentSaved (fileBytes, carrier == "jpeg" ? "a.jpg" : "a.png", "New");
		Assert.AreEqual (nearAt, output.AsSpan ().IndexOf ("LOWBYTES"u8));
		Assert.IsTrue (output.Length > fileBytes.Length);
	}

	// A kept DOUBLE names an offset past the file, and bytes follow the EOI. The note's second entry starts inside
	// the TIFF and runs past its end, so it is not an offset past the file. The comment edit still saves.
	[TestMethod]
	public void Comment_IsSavedWhenAStraddlingNoteEntryMeetsAKeptOffsetPastTheFile ()
	{
		var fileBytes = StraddlingNoteWithKeptOffsetPastFile ();
		var file = Open (fileBytes, "a.jpg");
		file.Tag!.Comment = "New";
		var save = file.SaveToFile ("/a.jpg", new MockFileSystem ());

		Assert.IsTrue (save.IsSuccess, save.Error);
		var output = file.Render ().ToArray ();
		Assert.AreEqual ("New", Open (output, "a.jpg").Tag!.Comment);
		CollectionAssert.AreEqual (Trailer, output[^Trailer.Length..]);
		Assert.IsTrue (output.Length > fileBytes.Length);
	}

	// fileAt: -1 the trailer, -2 the last file byte, -3 the first IDAT payload byte, -4 the first byte of the IDAT
	// chunk, int.MinValue the first CRC byte of eXIf. between puts a Title chunk after eXIf. signature prefixes Exif\0\0.
	static byte[] PngNaming (int fileAt, string? comment, bool between, bool signature = false)
	{
		byte[] Tiff (int offset)
		{
			const int ifd0 = 8;
			var exif = ifd0 + 2 + 12 + 4;
			var note = exif + 2 + (2 * 12) + 4;
			var noteLen = 2 + 12 + 4;
			var length = note + noteLen;
			var tiff = new TiffBuilder (length).Header (ifd0);
			tiff.Table (ifd0, [(0x8769, 4, 1, exif)]);
			tiff.Table (exif, [(0x927C, 7, noteLen, note), (0x9286, 7, 4, 0x41424344)]);
			tiff.Entries (note, (0x0001, 7, Trailer.Length, offset));
			return tiff.ToArray ();
		}

		byte[] Wrap (byte[] tiff)
		{
			var payload = signature ? Concat ("Exif\0\0"u8.ToArray (), tiff) : tiff;
			var chunks = new List<byte[]> { PngChunk ("eXIf", payload) };
			if (between)
				chunks.Add (Text ("Title", "t"));
			if (comment is not null)
				chunks.Add (Text ("Comment", comment));
			return Concat (Png (chunks.ToArray ()), Trailer);
		}

		var probe = Wrap (Tiff (0));
		var marker = "II*"u8.ToArray ();
		var tiffBase = 0;
		for (var i = 0; i + 3 <= probe.Length; i++) {
			if (probe[i] == marker[0] && probe[i + 1] == marker[1] && probe[i + 2] == marker[2]) {
				tiffBase = i;
				break;
			}
		}

		var tiffLength = Tiff (0).Length;
		var at = fileAt switch {
			-1 => probe.Length - Trailer.Length,
			-2 => probe.Length - 1,
			-3 => IndexOf (probe, "IDAT"u8) + 4,
			-4 => IndexOf (probe, "IDAT"u8) - 3,
			_ => tiffBase + tiffLength
		};
		return Wrap (Tiff (at - tiffBase));
	}

	static int IndexOf (byte[] file, ReadOnlySpan<byte> needle)
	{
		var at = file.AsSpan ().IndexOf (needle);
		return at < 0 ? 0 : at;
	}

	// An unlocated maker note and a description that starts at the TIFF end, in a hex profile, with bytes after IEND.
	// The profile's offsets address the decoded TIFF, so the bytes after IEND do not refuse the edit.
	static byte[] PngWithUnlocatedHexProfile ()
	{
		var header = "OLYMP\0\u0001\0"u8.ToArray ();
		const int ifd0 = 8;
		var exif = ifd0 + 2 + (2 * 12) + 4;
		var note = exif + 2 + (2 * 12) + 4;
		var noteLen = header.Length + 2 + 12 + 4;
		var length = note + noteLen;
		var tiff = new TiffBuilder (length).Header (ifd0);
		tiff.Table (ifd0, [(0x010E, 2, 5, length), (0x8769, 4, 1, exif)]);
		tiff.Table (exif, [(0x927C, 7, noteLen, note), (0x9286, 7, 4, 0x41424344)]);
		tiff.Bytes (note, header);
		tiff.Entries (note + header.Length, (0x0001, 7, 4, 0));
		return Concat (Png (RawProfile ("exif", tiff.ToArray ()), Text ("Comment", "abcd")), Trailer);
	}

	// The note header is not a classic IFD, so the note is not located. Bytes after IEND are copied.
	static byte[] PngWithUnlocatedNote ()
	{
		var header = "OLYMP\0\u0001\0"u8.ToArray ();
		const int ifd0 = 8;
		var exif = ifd0 + 2 + 12 + 4;
		var note = exif + 2 + (2 * 12) + 4;
		var noteLen = header.Length + 2 + 12 + 4;
		var length = note + noteLen;
		var tiff = new TiffBuilder (length).Header (ifd0);
		tiff.Table (ifd0, [(0x8769, 4, 1, exif)]);
		tiff.Table (exif, [(0x927C, 7, noteLen, note), (0x9286, 7, 4, 0x41424344)]);
		tiff.Bytes (note, header);
		tiff.Entries (note + header.Length, (0x0001, 7, 4, 0));
		return Concat (Png (PngChunk ("eXIf", tiff.ToArray ())), Trailer);
	}

	// Big-endian Exif, as an iPhone writes it. The Apple note starts "Apple iOS", NUL, version 1, "MM".
	static byte[] AppleExif (bool xpComment)
	{
		var note = AppleMakerNote ([(0x0001, 4, 1, [0, 0, 0, 1])]);
		var comment = xpComment ? System.Text.Encoding.Unicode.GetBytes ("xp comment\0") : Concat ("ASCII\0\0\0"u8.ToArray (), "from the phone"u8.ToArray ());
		return ExifWithNote (note, comment, xpComment);
	}

	// "Nikon", NUL, type 3 version, then a TIFF header of the note's own. The version byte stops the prefix scan.
	static byte[] NikonExif ()
	{
		var note = new byte[18];
		"Nikon\0"u8.CopyTo (note);
		note[6] = 0x02;
		note[7] = 0x10;
		"MM\0*"u8.CopyTo (note.AsSpan (10));
		note[17] = 8;
		return ExifWithNote (note, Concat ("ASCII\0\0\0"u8.ToArray (), "blank"u8.ToArray ()), xpComment: false);
	}

	static byte[] ExifWithNote (byte[] note, byte[] comment, bool xpComment)
	{
		const int ifd0 = 8;
		var ifd0Count = xpComment ? 2 : 1;
		var exif = ifd0 + 2 + (12 * ifd0Count) + 4;
		var exifCount = xpComment ? 1 : 2;
		var commentAt = exif + 2 + (12 * exifCount) + 4;
		var noteAt = commentAt + comment.Length;
		var tiff = new TiffBuilder (noteAt + note.Length, bigEndian: true).Header (ifd0);
		if (xpComment)
			tiff.Table (ifd0, [(0x8769, 4, 1, exif), (0x9C9C, 1, comment.Length, commentAt)]);
		else
			tiff.Table (ifd0, [(0x8769, 4, 1, exif)]);
		if (xpComment)
			tiff.Table (exif, [(0x927C, 7, note.Length, noteAt)]);
		else
			tiff.Table (exif, [(0x927C, 7, note.Length, noteAt), (0x9286, 7, comment.Length, commentAt)]);
		tiff.Bytes (commentAt, comment);
		tiff.Bytes (noteAt, note);
		return tiff.ToArray ();
	}

	// TIFF is 98 bytes: IFD0, the Exif IFD, "NOTE", a two-entry directory, then "COMMENT!".
	// Entry 0's value field is the inline ASCII "abcd". Entry 1's offset is filled once the wrapped file's length is known.
	static byte[] AsciiPrefixedNote (string carrier, string where, bool trailer)
	{
		const int ifd0 = 8;
		const int exif = 26;
		const int note = 56;
		const int noteLen = 34;
		const int commentAt = 90;
		const int tiffLength = 98;

		byte[] Tiff (int offset)
		{
			var tiff = new TiffBuilder (tiffLength).Header (ifd0);
			tiff.Table (ifd0, [(0x8769, 4, 1, exif)]);
			tiff.Table (exif, [(0x927C, 7, noteLen, note), (0x9286, 7, 8, commentAt)]);
			tiff.Bytes (note, "NOTE"u8);
			tiff.Entries (note + 4, (0x0001, 2, 4, 0x64636261), (0x0002, 7, 5, offset));
			tiff.Bytes (commentAt, "COMMENT!"u8);
			return tiff.ToArray ();
		}

		byte[] Wrap (byte[] tiff) => carrier == "jpeg" ? Jpeg (JpegExif (tiff)) : Png (PngChunk ("eXIf", tiff));
		var probe = Wrap (Tiff (0));
		var tiffBase = probe.AsSpan ().IndexOf ("II*"u8);
		var fileLength = probe.Length + (trailer ? Trailer.Length : 0);
		var offset = where switch {
			"in-file" => carrier == "jpeg" ? probe.Length - 7 - tiffBase : IndexOf (probe, "IDAT"u8) + 4 - tiffBase,
			"past-file" => 0x100000,
			_ => fileLength - tiffBase
		};
		var body = Wrap (Tiff (offset));
		return trailer ? Concat (body, Trailer) : body;
	}

	// Exif IFD: a kept DOUBLE past the file, an Apple-style note (or the same bytes under tag 0x9004), and UserComment.
	static byte[] KeptOffsetPastFileWithAppleNote (string carrier, bool makerNote)
	{
		var note = AppleMakerNote ([(0x0001, 4, 1, new byte[] { 0, 0, 0, 1 })]);
		const int ifd0 = 8;
		const int exif = 26;
		const int commentAt = 68;
		const int noteAt = 76;
		var tiff = new TiffBuilder (noteAt + note.Length).Header (ifd0);
		tiff.Table (ifd0, [(0x8769, 4, 1, exif)]);
		tiff.Table (exif, [(0x9003, 12, 1, 0x31323334), (makerNote ? 0x927C : 0x9004, 7, note.Length, noteAt), (0x9286, 7, 8, commentAt)]);
		tiff.Bytes (commentAt, "COMMENT!"u8);
		tiff.Bytes (noteAt, note);
		var body = carrier == "jpeg" ? Jpeg (JpegExif (tiff.ToArray ())) : Png (PngChunk ("eXIf", tiff.ToArray ()));
		return Concat (body, Trailer);
	}

	// TIFF is 76 bytes: IFD0, an Exif IFD of three entries, then "COMMENT!". 0x9003's offset is the eight bytes
	// just after the Exif block. 0x9004's offset is the trailer when it names one; otherwise the value is inline.
	static byte[] NearerDouble (string carrier, bool namesTrailer, bool trailerFirst = false)
	{
		const int tiffLength = 76;

		byte[] Tiff (int near, int far)
		{
			var tiff = new TiffBuilder (tiffLength).Header (8);
			tiff.Table (8, [(0x8769, 4, 1, 26)]);
			(int, int, long, long) nearer = (trailerFirst ? 0x9004 : 0x9003, 12, 1, near);
			(int, int, long, long) farther = namesTrailer ? (trailerFirst ? 0x9003 : 0x9004, 12, 1, far) : (0x9004, 3, 1, 1);
			var first = trailerFirst ? farther : nearer;
			var second = trailerFirst ? nearer : farther;
			tiff.Table (26, [first, second, (0x9286, 7, 8, 68)]);
			tiff.Bytes (68, "COMMENT!"u8);
			return tiff.ToArray ();
		}

		byte[] Wrap (byte[] tiff) => carrier == "jpeg"
			? Concat (Jpeg (JpegExif (tiff), JpegSegment (0xEC, "LOWBYTES"u8.ToArray ())), Trailer)
			: Concat (Png (PngChunk ("eXIf", tiff), PngChunk ("prVt", "LOWBYTES"u8.ToArray ())), Trailer);

		var probe = Wrap (Tiff (0, 0));
		var tiffBase = probe.AsSpan ().IndexOf ("II*"u8);
		var near = probe.AsSpan ().IndexOf ("LOWBYTES"u8) - tiffBase;
		var far = probe.AsSpan ().IndexOf (Trailer) - tiffBase;
		return Wrap (Tiff (near, far));
	}

	// "NOTE" then a two-entry IFD. Entry 0 is four inline ASCII bytes. Entry 1 names eight bytes that start four
	// bytes before the TIFF ends. A kept DOUBLE names an offset past the file, and "TRAILER!" follows the EOI.
	static byte[] StraddlingNoteWithKeptOffsetPastFile ()
	{
		const int ifd0 = 8;
		const int exif = 26;
		const int note = 68;
		const int noteLen = 34;
		const int commentAt = 102;
		const int tiffLength = 110;
		var tiff = new TiffBuilder (tiffLength).Header (ifd0);
		tiff.Table (ifd0, [(0x8769, 4, 1, exif)]);
		tiff.Table (exif, [(0x9003, 12, 1, 0x31323334), (0x927C, 7, noteLen, note), (0x9286, 7, 8, commentAt)]);
		tiff.Bytes (note, "NOTE"u8);
		tiff.Entries (note + 4, (0x0001, 2, 4, 0x64636261), (0x0002, 7, 8, tiffLength - 4));
		tiff.Bytes (commentAt, "COMMENT!"u8);
		return Concat (Jpeg (JpegExif (tiff.ToArray ())), Trailer);
	}
}
