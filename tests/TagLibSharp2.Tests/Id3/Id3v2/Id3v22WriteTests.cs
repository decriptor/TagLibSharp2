// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Tests.Kit;

using V22 = TagLibSharp2.Tests.TestBuilders.Id3v2;

namespace TagLibSharp2.Tests.Id3.Id3v2;

/// <summary>
/// A tag read as ID3v2.2 is written as ID3v2.3 (issue #187): every v2.2 frame has a v2.3 frame with the same body,
/// except PIC, whose 3-character image format becomes a MIME type.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Id3")]
[TestCategory ("Id3v2")]
public class Id3v22WriteTests
{
	static readonly byte[] TitleAndArtist = V22.CreateTagV22 (
		V22.CreateTextFrameV22 ("TT2", "A/B"),
		V22.CreateTextFrameV22 ("TP1", "C/D"));

	[TestMethod]
	public void Render_TagReadAsV22_WritesV23HeaderAndFrames ()
	{
		var tag = Id3v2Tag.Read (TitleAndArtist).Tag!;

		var rendered = tag.Render ().ToArray ();

		// "ID3", major 3, revision 0, no flags; then the first frame as a 10-byte v2.3 header.
		CollectionAssert.AreEqual (new byte[] { 0x49, 0x44, 0x33, 3, 0, 0 }, rendered[..6]);
		CollectionAssert.AreEqual ("TIT2\0\0\0\u0004\0\0"u8.ToArray (), rendered[10..20]);
		var reread = Id3v2Tag.Read (rendered).Tag!;
		Assert.AreEqual (3, reread.Version);
		Assert.AreEqual ("A/B", reread.Title);
		Assert.AreEqual ("C/D", string.Join ("|", reread.Performers));
	}

	// ID3v2.2 §3.1: bit 7 is unsynchronisation, which the read undoes; bit 6 is compression, for which no scheme was
	// ever defined, and the frames are read as they are (Read_V22CompressionFlag_KeepsTitleByLeniency). v2.3 gives
	// bit 6 another meaning (extended header), so neither bit is written.
	[TestMethod]
	[DataRow ((byte)0x80)]
	[DataRow ((byte)0x40)]
	public void Render_V22TagWithHeaderFlags_WritesNoFlags (byte flags)
	{
		var frame = V22.CreateTextFrameV22 ("TT2", "Title\u00FFTest");
		var frames = flags == 0x80 ? V22.ApplyUnsynchronization (frame) : frame;
		byte[] data = [.. V22.CreateHeaderWithFlags (2, (uint)frames.Length, flags), .. frames];

		var rendered = Id3v2Tag.Read (data).Tag!.Render ().ToArray ();

		CollectionAssert.AreEqual (new byte[] { 0x49, 0x44, 0x33, 3, 0, 0 }, rendered[..6]);
		Assert.AreEqual ("Title\u00FFTest", Id3v2Tag.Read (rendered).Tag!.Title);
	}

	// Id3v2Version.V22 asks for a v2.2 tag, which this library writes as v2.3 too; its setters take the v2.3 frames.
	[TestMethod]
	public void Render_TagCreatedAsV22_WritesV23 ()
	{
		var tag = new Id3v2Tag (Id3v2Version.V22) { Title = "T", Year = "1999" };

		var rendered = tag.Render ().ToArray ();

		Assert.AreEqual (2, tag.Version);
		Assert.AreEqual (3, rendered[3]);
		Assert.IsGreaterThanOrEqualTo (0, rendered.AsSpan ().IndexOf ("TYER"u8));
		var reread = Id3v2Tag.Read (rendered).Tag!;
		Assert.AreEqual ("T", reread.Title);
		Assert.AreEqual ("1999", reread.Year);
	}

	// Each row: a v2.2 frame ID, the v2.3 frame ID with the same body, and a body as this library renders it.
	// The pairs are from the frame lists of ID3v2.2 §4 (https://id3.org/id3v2-00) and ID3v2.3 §4
	// (https://id3.org/id3v2.3.0). TCP, TS2, TSA, TSC, TSP and TST are not in ID3v2.2; they are the v2.2 IDs
	// exiftool and mutagen read as TCMP, TSO2, TSOA, TSOC, TSOP and TSOT.
	const string Text = "0056616C7565";
	const string Url = "687474703A2F2F612E62";

	[TestMethod]
	[DataRow ("TAL", "TALB", Text)]
	[DataRow ("TBP", "TBPM", Text)]
	[DataRow ("TCM", "TCOM", Text)]
	[DataRow ("TCO", "TCON", Text)]
	[DataRow ("TCR", "TCOP", Text)]
	[DataRow ("TDA", "TDAT", Text)]
	[DataRow ("TDY", "TDLY", Text)]
	[DataRow ("TEN", "TENC", Text)]
	[DataRow ("TFT", "TFLT", Text)]
	[DataRow ("TIM", "TIME", Text)]
	[DataRow ("TKE", "TKEY", Text)]
	[DataRow ("TLA", "TLAN", Text)]
	[DataRow ("TLE", "TLEN", Text)]
	[DataRow ("TMT", "TMED", Text)]
	[DataRow ("TOA", "TOPE", Text)]
	[DataRow ("TOF", "TOFN", Text)]
	[DataRow ("TOL", "TOLY", Text)]
	[DataRow ("TOR", "TORY", Text)]
	[DataRow ("TOT", "TOAL", Text)]
	[DataRow ("TP1", "TPE1", Text)]
	[DataRow ("TP2", "TPE2", Text)]
	[DataRow ("TP3", "TPE3", Text)]
	[DataRow ("TP4", "TPE4", Text)]
	[DataRow ("TPA", "TPOS", Text)]
	[DataRow ("TPB", "TPUB", Text)]
	[DataRow ("TRC", "TSRC", Text)]
	[DataRow ("TRD", "TRDA", Text)]
	[DataRow ("TRK", "TRCK", Text)]
	[DataRow ("TSI", "TSIZ", Text)]
	[DataRow ("TSS", "TSSE", Text)]
	[DataRow ("TT1", "TIT1", Text)]
	[DataRow ("TT2", "TIT2", Text)]
	[DataRow ("TT3", "TIT3", Text)]
	[DataRow ("TXT", "TEXT", Text)]
	[DataRow ("TYE", "TYER", Text)]
	[DataRow ("TCP", "TCMP", Text)]
	[DataRow ("TS2", "TSO2", Text)]
	[DataRow ("TSA", "TSOA", Text)]
	[DataRow ("TSC", "TSOC", Text)]
	[DataRow ("TSP", "TSOP", Text)]
	[DataRow ("TST", "TSOT", Text)]
	[DataRow ("TXX", "TXXX", "004B0056")]
	[DataRow ("WAF", "WOAF", Url)]
	[DataRow ("WAR", "WOAR", Url)]
	[DataRow ("WAS", "WOAS", Url)]
	[DataRow ("WCM", "WCOM", Url)]
	[DataRow ("WCP", "WCOP", Url)]
	[DataRow ("WPB", "WPUB", Url)]
	[DataRow ("WXX", "WXXX", "004400" + Url)]
	[DataRow ("COM", "COMM", "00656E670054657874")]
	[DataRow ("ULT", "USLT", "00656E670054657874")]
	[DataRow ("UFI", "UFID", "6F776E6572006964")]
	[DataRow ("IPL", "IPLS", "0070726F647563657200426F6200")]
	[DataRow ("POP", "POPM", "6140622E6300C407")]
	[DataRow ("GEO", "GEOB", "006D696D650066006400010203")]
	[DataRow ("SLT", "SYLT", "00656E6702016400730000000010")]
	public void Render_V22Frame_KeepsItsBodyUnderItsV23Id (string v22Id, string v23Id, string bodyHex)
	{
		var body = Convert.FromHexString (bodyHex);
		var tag = Id3v2Tag.Read (V22.CreateTagV22 (V22.CreateFrameV22 (v22Id, body), After)).Tag!;

		var rendered = tag.Render ().ToArray ();

		Assert.AreEqual (3, rendered[3]);
		byte[] v23Frame = [.. System.Text.Encoding.ASCII.GetBytes (v23Id), 0, 0, 0, (byte)body.Length, 0, 0, .. body];
		Assert.IsGreaterThanOrEqualTo (0, rendered.AsSpan ().IndexOf (v23Frame), v22Id + " was not written as " + v23Id + " with its body");
		Assert.IsTrue (HasMarker (Id3v2Tag.Read (rendered).Tag!), "the frames after " + v22Id);
	}

	// A frame the walk must step over by its size. MCI, ETC, MLL, STC, RVA, EQU, REV, CNT, BUF, CRA and LNK have
	// v2.3 forms this library does not keep in any version; CRM has none (ID3v2.3 replaced it with frame
	// encryption, §3.3.1); XYZ is experimental and TZZ an undeclared text frame, which have no v2.3 ID.
	[TestMethod]
	[DataRow ("MCI", "0102")]
	[DataRow ("ETC", "0200000010")]
	[DataRow ("MLL", "00010000010000011808")]
	[DataRow ("STC", "0278")]
	[DataRow ("RVA", "030800010001")]
	[DataRow ("EQU", "10")]
	[DataRow ("REV", "00010001010101010101")]
	[DataRow ("CNT", "00000009")]
	[DataRow ("BUF", "00100000")]
	[DataRow ("CRA", "6F00000000")]
	[DataRow ("LNK", "5454326100")]
	[DataRow ("CRM", "6F00650001")]
	[DataRow ("XYZ", "6578")]
	[DataRow ("TZZ", "007A7A")]
	public void Read_V22FrameThisLibraryDoesNotKeep_IsSteppedOver (string v22Id, string bodyHex)
	{
		var tag = Id3v2Tag.Read (V22.CreateTagV22 (
			V22.CreateTextFrameV22 ("TT2", "Before"),
			V22.CreateFrameV22 (v22Id, Convert.FromHexString (bodyHex)),
			After)).Tag!;

		var reread = Id3v2Tag.Read (tag.Render ().ToArray ()).Tag!;

		Assert.AreEqual ("Before", reread.Title);
		Assert.IsTrue (HasMarker (reread));
		Assert.AreEqual ("TIT2", string.Join (",", reread.Frames.Select (f => f.Id)));
	}

	// Stepping over a frame with no v2.3 ID costs the same for every frame, so the walk stays linear in the tag.
	[TestMethod]
	public void Read_ManyV22FramesWithNoV23Id_AllocatesLinearly ()
	{
		static byte[] Build (int count) =>
			V22.CreateTagV22 ([.. Enumerable.Repeat (V22.CreateFrameV22 ("XYZ", [1]), count), After]);

		Assert.IsTrue (HasMarker (Id3v2Tag.Read (Build (4000)).Tag!));
		Bounds.AssertLinearAllocation (Build, data => Id3v2Tag.Read (data), 2000, runs: 3);
	}

	// ID3v2.2 §4.15: PIC holds a 3-character image format, "PNG" or "JPG" preferably, or "-->" for a link. ID3v2.3
	// §4.15 APIC holds a MIME type, "-->" for a link, and "image/" is implied when the subtype is left out.
	[TestMethod]
	[DataRow ("JPG", "image/jpeg")]
	[DataRow ("jpg", "image/jpeg")]
	[DataRow ("PNG", "image/png")]
	[DataRow ("GIF", "image/gif")]
	[DataRow ("BMP", "image/bmp")]
	[DataRow ("-->", "-->")]
	public void Render_V22Picture_WritesItsImageFormatAsAMimeType (string imageFormat, string mimeType)
	{
		var tag = Id3v2Tag.Read (V22.CreateTagV22 (V22.CreatePictureFrameV22 (imageFormat, 3, "Front", Cover), After)).Tag!;

		var rendered = tag.Render ().ToArray ();

		byte[] apic = [.. "APIC"u8.ToArray (), 0, 0, 0, (byte)(1 + mimeType.Length + 1 + 1 + 6 + Cover.Length), 0, 0,
			0, .. System.Text.Encoding.ASCII.GetBytes (mimeType), 0, 3, .. "Front"u8.ToArray (), 0, .. Cover];
		Assert.IsGreaterThanOrEqualTo (0, rendered.AsSpan ().IndexOf (apic), imageFormat + " was not written as " + mimeType);
		var picture = Id3v2Tag.Read (rendered).Tag!.Pictures.Single ();
		Assert.AreEqual (mimeType, picture.MimeType);
		Assert.AreEqual (TagLibSharp2.Core.PictureType.FrontCover, picture.PictureType);
		Assert.AreEqual ("Front", picture.Description);
		CollectionAssert.AreEqual (Cover, picture.PictureData.ToArray ());
	}

	// Some writers put the APIC layout (a NUL-terminated MIME type) in a PIC frame, as the sample
	// generated-covers/pic-v22.mp3 does. Read by the letter of §4.15 its picture data would start with the
	// picture type and the description, so the MIME type is kept, as this reader has always taken it.
	[TestMethod]
	public void Render_V22PictureHoldingAMimeType_KeepsIt ()
	{
		byte[] body = [0, .. "image/jpeg"u8.ToArray (), 0, 3, .. "thumbnail"u8.ToArray (), 0, .. Cover];
		var tag = Id3v2Tag.Read (V22.CreateTagV22 (V22.CreateFrameV22 ("PIC", body), After)).Tag!;

		var picture = Id3v2Tag.Read (tag.Render ().ToArray ()).Tag!.Pictures.Single ();

		Assert.AreEqual ("image/jpeg", picture.MimeType);
		Assert.AreEqual (TagLibSharp2.Core.PictureType.FrontCover, picture.PictureType);
		Assert.AreEqual ("thumbnail", picture.Description);
		CollectionAssert.AreEqual (Cover, picture.PictureData.ToArray ());
	}

	// §4.15: a PIC body ends its description with a terminator. Five bytes (encoding, format, type) have none and
	// are not a picture; six bytes are a picture with an empty description and no data. "image/j" with no NUL is
	// not a MIME type, so it is read as §4.15 lays it out: format "ima", type 103, the rest picture data.
	[TestMethod]
	[DataRow ("00 4A5047 03", "")]
	[DataRow ("00 4A5047 03 00", "image/jpeg FrontCover  0")]
	[DataRow ("00 696D61 67", "")]
	[DataRow ("00 696D61 67 652F6A", "image/ima 103  3")]
	public void Read_V22PictureCutShort (string bodyHex, string expected)
	{
		var tag = Id3v2Tag.Read (V22.CreateTagV22 (V22.CreateFrameV22 ("PIC", Convert.FromHexString (bodyHex.Replace (" ", ""))), After)).Tag!;

		var pictures = string.Join (",", tag.Pictures.Select (p => $"{p.MimeType} {p.PictureType} {p.Description} {p.PictureData.Length}"));

		Assert.AreEqual (expected, pictures);
		Assert.IsTrue (HasMarker (tag));
	}

	static readonly byte[] Cover = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01, 0x3C, 0xC3, 0xFF, 0xD9];

	// A COM frame after the frame under test: read back only if the walk went past that frame.
	static readonly byte[] After = V22.CreateFrameV22 ("COM", [0, .. "eng"u8.ToArray (), .. "Marker"u8.ToArray (), 0, .. "After"u8.ToArray ()]);

	static bool HasMarker (Id3v2Tag tag) => tag.Comments.Any (c => c.Description == "Marker" && c.Text == "After");
}
