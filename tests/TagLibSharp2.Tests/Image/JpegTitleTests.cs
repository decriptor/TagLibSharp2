// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Xml.Linq;
using TagLibSharp2.Core;
using TagLibSharp2.Image;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.Tests.Kit;
using static TagLibSharp2.Tests.Image.ExifTestData;
using static TagLibSharp2.Tests.Image.ImageTestBuilder;

namespace TagLibSharp2.Tests.Image;

/// <summary>
/// The JPEG title: XMP <c>dc:title</c> (XMP Part 1 §8.2.2.4), or, when the XMP holds none, the Windows XPTitle tag
/// (IFD0 0x9C9B) of the first Exif segment.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public class JpegTitleTests
{
	static byte[] SpacedXmp (string packet) =>
		JpegSegment (0xE1, Nesting.Concat ("http://ns.adobe.com/xap/1.0/ \0"u8.ToArray (), System.Text.Encoding.UTF8.GetBytes (packet)));

	static string Titles (string items) => XmpPacket ($"   <dc:title><rdf:Alt>{items}</rdf:Alt></dc:title>\n");

	// Expected values are what exiftool 13.55 reports as Title (XMP-dc) or XPTitle (IFD0) for the same bytes, except
	// where a row says otherwise.
	static IEnumerable<(string Shape, byte[] Jpeg, string? Title)> ReadRows ()
	{
		// XMP Part 1 §7.9: x-default is the value a reader shows when it has no language of its own.
		yield return ("x-default after another language", Jpeg (JpegXmp (Titles ("<rdf:li xml:lang='fr-FR'>Titre</rdf:li><rdf:li xml:lang='x-default'>Default</rdf:li>"))), "Default");
		// exiftool shows no plain Title here (only Title-fr-FR and Title-de); exiv2 lists both, the first first.
		yield return ("no x-default: the first item", Jpeg (JpegXmp (Titles ("<rdf:li xml:lang='fr-FR'>Titre</rdf:li><rdf:li xml:lang='de'>Titel</rdf:li>"))), "Titre");
		// exiftool -XMP-dc:Title="Tom's \"A\" & <B>" writes character and entity references.
		yield return ("entity and character references", Jpeg (JpegXmp (Titles ("<rdf:li xml:lang='x-default'>Tom&#39;s &quot;A&quot; &amp; &lt;B&gt; &#x263A;</rdf:li>"))), "Tom's \"A\" & <B> ☺");
		yield return ("CDATA", Jpeg (JpegXmp (Titles ("<rdf:li xml:lang='x-default'><![CDATA[a <b> & c]]></rdf:li>"))), "a <b> & c");
		yield return ("attribute form", Jpeg (JpegXmp (XmpPacket ("", " dc:title='Attr &amp; &#39;x&#39;'"))), "Attr & 'x'");
		yield return ("a title in a nested description is not the title", Jpeg (JpegXmp (XmpPacket ("   <xmp:Thing><rdf:Description><dc:title>nested</dc:title></rdf:Description></xmp:Thing>\n"))), null);
		// ImageIO ends the JPEG packet with a NUL after the trailer (XMP Part 1 §7.3: the trailer ends the packet).
		yield return ("NUL after the trailer (ImageIO)", Jpeg (JpegSegment (0xE1, Nesting.Concat ("http://ns.adobe.com/xap/1.0/\0"u8.ToArray (), System.Text.Encoding.UTF8.GetBytes (Titles ("<rdf:li xml:lang='x-default'>Nul</rdf:li>")), [0x0A, 0]))), "Nul");
		yield return ("byte order mark before the packet", Jpeg (JpegXmp ("\uFEFF" + Titles ("<rdf:li xml:lang='x-default'>Bom</rdf:li>"))), "Bom");
		// Some writers put a space before the NUL of the XMP signature. exiftool reads that packet (warning
		// "Non-standard header"), and ignores it once a standard one is in the file; ImageIO and exiv2 never read it.
		yield return ("XMP with a space in its signature", Jpeg (SpacedXmp (Titles ("<rdf:li xml:lang='x-default'>Spaced</rdf:li>"))), "Spaced");
		yield return ("standard XMP after a spaced one: the standard one", Jpeg (SpacedXmp (Titles ("<rdf:li xml:lang='x-default'>Spaced</rdf:li>")), JpegXmp (XmpPacket ("   <xmp:Label>l</xmp:Label>\n")), JpegExif (CameraExif ("Xp"))), "Xp");
		yield return ("XPTitle, little-endian", Jpeg (JpegExif (CameraExif ("Old ünï 🎵"))), "Old ünï 🎵");
		yield return ("XPTitle, big-endian", Jpeg (JpegExif (CameraExif ("Old ünï 🎵", bigEndian: true))), "Old ünï 🎵");
		yield return ("XMP and XPTitle: XMP wins", Jpeg (JpegExif (CameraExif ("Xp")), JpegXmp (Titles ("<rdf:li xml:lang='x-default'>Xmp</rdf:li>"))), "Xmp");
		yield return ("XMP without a title: XPTitle", Jpeg (JpegExif (CameraExif ("Xp")), JpegXmp (XmpPacket ("   <xmp:Label>l</xmp:Label>\n"))), "Xp");
		yield return ("XMP that is not well-formed: XPTitle", Jpeg (JpegExif (CameraExif ("Xp")), JpegXmp (Titles ("<rdf:li xml:lang='x-default'>Xmp</rdf:li>").Replace ("</rdf:RDF>", "", StringComparison.Ordinal))), "Xp");
		// A DTD is refused, so no entity is expanded. exiv2 shows no title; exiftool shows the text "&e;".
		yield return ("a DTD is not read", Jpeg (JpegXmp ("<!DOCTYPE x [<!ENTITY e 'Ent'>]>" + Titles ("<rdf:li xml:lang='x-default'>&e;</rdf:li>"))), null);
	}

	public static IEnumerable<object[]> Reads () => ReadRows ().Select (row => new object[] { row.Shape });

	[TestMethod]
	[DynamicData (nameof (Reads))]
	public void Read_TakesTheXmpTitle_ThenXpTitle (string shape)
	{
		var row = ReadRows ().Single (r => r.Shape == shape);
		Assert.AreEqual (row.Title, Open (row.Jpeg, "a.jpg").Tag!.Title, shape);
	}

	// The entry points (data, stream, path) and the saves (path, async path, Render).
	static readonly string[] Opens = ["data", "stream", "path"];

	static StillImageFile OpenBy (string how, byte[] data, MockFileSystem fs) => how switch {
		"stream" => (StillImageFile)MediaFile.Read (new MemoryStream (data, writable: false), "a.jpg").File!,
		"path" => (StillImageFile)MediaFile.Read ("/in.jpg", fs).File!,
		_ => Open (data, "a.jpg"),
	};

	// The edit through every entry point and save. Every one gives the same bytes, or the same refusal; the result is
	// those bytes (the input when refused) and the refusal.
	static (byte[] Output, string? Error) EditEveryWay (byte[] input, Action<Tag> edit)
	{
		byte[]? output = null;
		string? error = null;
		foreach (var how in Opens) {
			var fs = new MockFileSystem ();
			fs.AddFile ("/in.jpg", input);
			var file = OpenBy (how, input, fs);
			edit (file.Tag!);
			var sync = file.SaveToFile ("/out.jpg", fs);
			var async = file.SaveToFileAsync ("/async.jpg", fs).GetAwaiter ().GetResult ();
			var rendered = file.Render ().ToArray ();
			Assert.AreEqual (sync.Error, async.Error, how);
			if (!sync.IsSuccess) {
				Assert.IsFalse (fs.FileExists ("/out.jpg") || fs.FileExists ("/async.jpg"), $"{how}: a refused save writes nothing");
				CollectionAssert.AreEqual (input, rendered, $"{how}: Render of a refused edit is the input");
			} else {
				CollectionAssert.AreEqual (rendered, fs.ReadAllBytes ("/out.jpg"), $"{how}: path save");
				CollectionAssert.AreEqual (rendered, fs.ReadAllBytes ("/async.jpg"), $"{how}: async path save");
			}

			if (output is not null) {
				CollectionAssert.AreEqual (output, rendered, $"{how}: same bytes as the first entry point");
				Assert.AreEqual (error, sync.Error, how);
			}

			output = rendered;
			error = sync.Error;
		}

		return (output!, error);
	}

	// The x-default value of each dc:title in a packet (XMP Part 1 §7.9).
	static List<string?> DcTitles (string packet) => [
		.. XDocument.Parse (packet.TrimStart ('\uFEFF').TrimEnd ('\0', '\n'))
			.Descendants (Dc + "title")
			.Select (t => t.Element (Rdf + "Alt")?.Elements (Rdf + "li").SingleOrDefault (li => li.Attribute (XNamespace.Xml + "lang")?.Value == "x-default")?.Value)
	];

	static readonly bool[] ByteOrders = [false, true];
	static readonly string[] SetAndClear = ["New ✓ <&>", "(null)"];

	public static IEnumerable<object[]> ExifEdits () =>
		from bigEndian in ByteOrders
		from value in SetAndClear
		select new object[] { bigEndian, value };

	// A set or a clear removes XPTitle through the Exif field edit, which compacts IFD0 in place: every other table,
	// entry, value, pointer and next offset a reader sees keeps its bytes (the Exif IFD, interoperability and GPS
	// pointers, IFD1 and its thumbnail). The title then lives in XMP only, which Windows reads next
	// (System.Title photo metadata policy, JPEG read paths 1-3), and no second Exif segment is added.
	[TestMethod]
	[DynamicData (nameof (ExifEdits))]
	public void Edit_RemovesXpTitleThroughTheExifFieldEdit_AndWritesXmp (bool bigEndian, string value)
	{
		var title = value == "(null)" ? null : value;
		var tiff = CameraExif ("Old", bigEndian);
		var input = Jpeg (JpegExif (tiff), JpegSegment (0xFE, "c"u8.ToArray ()));

		var (output, error) = EditEveryWay (input, tag => tag.Title = title);

		Assert.IsNull (error);
		Assert.AreEqual (title, Open (output, "a.jpg").Tag!.Title);
		Assert.AreEqual ("c", Open (output, "a.jpg").Tag!.Comment);
		var exif = JpegExifBlocks (output);
		Assert.AreEqual (1, exif.Count, "one Exif segment");
		Assert.AreEqual (tiff.Length, exif[0].Length, "the Exif block keeps its size: nothing after IFD0's entries moves");
		AssertOnlyTheCopiesAreGone (tiff, exif[0], $"{bigEndian} {value}", 0x9C9B);
		var packets = JpegXmpPackets (output);
		Assert.AreEqual (title is null ? 0 : 1, packets.Count, "one XMP segment, only when there is a title to hold");
		if (title is not null)
			Assert.AreSequenceEqual ([title], DcTitles (packets[0]));
	}

	// Clearing the title and changing the comment in one save updates both fields' copies: the Exif ones go, and
	// the XMP comment holds the new value.
	[TestMethod]
	public void ClearTitle_AndEditComment_InOneSave_RemovesEveryCopyOfBoth ()
	{
		var tiff = ExifTiff ([(0x010F, "Canon"), (0x9C9B, "XP title"), (0x9C9C, "XP comment")], [(0x9286, "ASCII\0\0\0Old comment")]);
		var packet = XmpPacket (Alt ("dc:title", "Old title") + Alt ("exif:UserComment", "Old comment") + "   <xmp:Label>Keep</xmp:Label>\n");
		var input = Jpeg (JpegExif (tiff), JpegXmp (packet), JpegSegment (0xFE, "Old"u8.ToArray ()));

		var (output, error) = EditEveryWay (input, tag => {
			tag.Title = null;
			tag.Comment = "New";
		});

		Assert.IsNull (error);
		var reread = Open (output, "a.jpg").Tag!;
		Assert.IsNull (reread.Title);
		Assert.AreEqual ("New", reread.Comment);
		AssertOnlyTheCopiesAreGone (tiff, JpegExifBlocks (output).Single (), "Exif", 0x9C9B, 0x9C9C, 0x9286);
		var doc = XDocument.Parse (JpegXmpPackets (output).Single ());
		Assert.AreEqual (0, doc.Descendants (Dc + "title").Count (), "dc:title removed");
		Assert.AreEqual ("New", doc.Descendants (Exif + "UserComment").Single ().Value, "exif:UserComment holds the new comment");
		Assert.AreEqual ("Keep", doc.Descendants ().Single (e => e.Name.LocalName == "Label").Value);
	}

	static readonly byte[] Jfif = JpegApp (0xE0, "JFIF\0", "\x01\x02\0\0\x01\0\x01\0\0");
	static readonly byte[] Icc = JpegApp (0xE2, "ICC_PROFILE\0", "\x01\x01profile");
	static readonly byte[] Photoshop = JpegApp (0xED, "Photoshop 3.0\0", "8BIM");

	// A segment by its marker and the signature a reader knows it by.
	static string Kind ((byte Marker, byte[] Payload) segment) => segment.Marker switch {
		0xE0 => "JFIF",
		0xE1 when segment.Payload.AsSpan ().StartsWith ("Exif\0\0"u8) => "Exif",
		0xE1 => "XMP",
		0xE2 => "ICC",
		0xED => "Photoshop",
		0xFE => "COM",
		0xDB => "DQT",
		_ => $"0x{segment.Marker:X2}",
	};

	static IEnumerable<(string Shape, byte[] Jpeg, Action<Tag> Edit, string Order)> PlacementRows ()
	{
		Action<Tag> set = tag => {
			tag.Title = "新标题 ✓";
			tag.Comment = "新注释";
		};
		yield return ("no APPn", Jpeg (JpegSegment (0xFE, "c"u8.ToArray ())), set, "XMP COM");
		yield return ("JFIF", Jpeg (Jfif, JpegSegment (0xDB, [0, 1])), set, "JFIF XMP DQT COM");
		yield return ("JFIF, Exif, ICC", Jpeg (Jfif, JpegExif (CameraExif (null)), Icc), set, "JFIF Exif XMP ICC COM");
		yield return ("Exif, Photoshop", Jpeg (JpegExif (CameraExif ("Old")), Photoshop), set, "Exif XMP Photoshop COM");
		// ImageIO and exiv2 do not read a packet whose signature has a space, so the title goes to a new standard one
		// (as exiftool 13.55 does), and the old packet's own title, if any, is replaced as a copy.
		yield return ("XMP with a space in its signature", Jpeg (Jfif, SpacedXmp (XmpPacket (Alt ("dc:title", "Old")))), set, "JFIF XMP XMP COM");
		yield return ("XMP after the ICC profile", Jpeg (Jfif, Icc, JpegXmp (XmpPacket (""))), set, "JFIF ICC XMP COM");
		// Clear keeps an Ultra HDR primary's hdrgm properties in a new packet, which then also takes the title.
		yield return ("Clear of an Ultra HDR primary, then a title", Jpeg (Jfif, GainMapTestData.JpegXmpBytes (GainMapTestData.UltraHdrGainMap), Icc), tag => {
			tag.Clear ();
			set (tag);
		}, "JFIF XMP ICC COM");
		yield return ("Clear, then a title", Jpeg (Jfif, JpegExif (CameraExif ("Old")), JpegXmp (XmpPacket (Alt ("dc:title", "Old"))), Icc), tag => {
			tag.Clear ();
			set (tag);
		}, "JFIF XMP ICC COM");
	}

	public static IEnumerable<object[]> Placements () => PlacementRows ().Select (row => new object[] { row.Shape });

	// A title on an image with no XMP gets one new packet after the JFIF and Exif segments (where exiftool 13.55
	// puts one when no APP13 is there; measured). An image with XMP keeps its one packet where it is.
	[TestMethod]
	[DynamicData (nameof (Placements))]
	public void Edit_WritesOneXmpPacket_AfterTheJfifAndExifSegments (string shape)
	{
		var row = PlacementRows ().Single (r => r.Shape == shape);

		var (output, error) = EditEveryWay (row.Jpeg, row.Edit);

		Assert.IsNull (error, shape);
		Assert.AreEqual (row.Order, string.Join (" ", JpegSegments (output).Where (s => s.Marker != 0xC0).Select (Kind)), shape);
		Assert.AreSequenceEqual (["新标题 ✓"], DcTitles (JpegXmpPackets (output).Single ()), $"{shape}: one standard packet");
		foreach (var spaced in JpegSegments (output).Where (s => s.Payload.AsSpan ().StartsWith ("http://ns.adobe.com/xap/1.0/ \0"u8)))
			Assert.AreSequenceEqual (["新标题 ✓"], DcTitles (System.Text.Encoding.UTF8.GetString (spaced.Payload[30..])), $"{shape}: the spaced packet's copy");
		if (shape.Contains ("Ultra HDR", StringComparison.Ordinal))
			Assert.AreEqual ("1.0", ParsePacket (JpegXmpPackets (output).Single ()).Descendants ().SelectMany (e => e.Attributes ()).Single (a => a.Name.LocalName == "Version").Value, "the gain-map version stays");
		var reread = Open (output, "a.jpg").Tag!;
		Assert.AreEqual ("新标题 ✓", reread.Title, shape);
		Assert.AreEqual ("新注释", reread.Comment, shape);
		Assert.AreEqual (0, JpegExifBlocks (output).Sum (tiff => ExifReaderModel.AnyReader (tiff).CopiesOf (0x9C9B).Count), $"{shape}: no XPTitle is left");
	}

	const string RdfOpen = "<x:xmpmeta xmlns:x='adobe:ns:meta/'><rdf:RDF xmlns:rdf='http://www.w3.org/1999/02/22-rdf-syntax-ns#'>";
	const string RdfClose = "</rdf:RDF></x:xmpmeta>";

	// Packets with no dc:title. exiftool writes the namespace on the description that uses it, so a packet with
	// only xmp:Rating declares no dc prefix; Adobe writes simple properties as attributes of an empty description.
	static IEnumerable<(string Shape, string Packet)> AddRows ()
	{
		yield return ("dc declared on the description", XmpPacket ("   <xmp:Label>l</xmp:Label>\n"));
		yield return ("dc not declared (exiftool, a rating only)", "<?xpacket begin='\uFEFF' id='W5M0MpCehiHzreSzNTczkc9d'?>\n" + RdfOpen + "\n <rdf:Description rdf:about=''\n  xmlns:xmp='http://ns.adobe.com/xap/1.0/'>\n  <xmp:Rating>5</xmp:Rating>\n </rdf:Description>\n" + RdfClose + "\n<?xpacket end='w'?>");
		yield return ("empty description with attributes (Adobe)", RdfOpen + "<rdf:Description rdf:about=\"\" xmlns:xmp=\"http://ns.adobe.com/xap/1.0/\" xmp:Rating=\"5\"/>" + RdfClose);
		yield return ("dc bound to another namespace", RdfOpen + "<rdf:Description rdf:about='' xmlns:dc='urn:other'><dc:x>o</dc:x></rdf:Description>" + RdfClose);
		yield return ("dc declared on the root", "<x:xmpmeta xmlns:x='adobe:ns:meta/' xmlns:d='http://purl.org/dc/elements/1.1/'><rdf:RDF xmlns:rdf='http://www.w3.org/1999/02/22-rdf-syntax-ns#'><rdf:Description rdf:about=''><d:creator><rdf:Seq><rdf:li>c</rdf:li></rdf:Seq></d:creator></rdf:Description>" + RdfClose);
		yield return ("rdf as the default namespace", "<x:xmpmeta xmlns:x='adobe:ns:meta/'><RDF xmlns='http://www.w3.org/1999/02/22-rdf-syntax-ns#'><Description about=''/></RDF></x:xmpmeta>");
		yield return ("two descriptions", RdfOpen + "<rdf:Description rdf:about='' xmlns:xmp='http://ns.adobe.com/xap/1.0/' xmp:Rating='1'/><rdf:Description rdf:about='' xmlns:xmp='http://ns.adobe.com/xap/1.0/'><xmp:Label>l</xmp:Label></rdf:Description>" + RdfClose);
		// exiftool's packet once every property is gone (taglib-sharp sample_panasonic.jpg): no description at all.
		yield return ("no description: an empty rdf:RDF", "<?xpacket begin='\uFEFF' id='W5M0MpCehiHzreSzNTczkc9d'?>\n" + RdfOpen + "\n\n" + RdfClose + "\n<?xpacket end='r'?>");
		yield return ("no description: an empty rdf:RDF element", "<x:xmpmeta xmlns:x='adobe:ns:meta/'><rdf:RDF xmlns:rdf='http://www.w3.org/1999/02/22-rdf-syntax-ns#'/></x:xmpmeta>");
		yield return ("no description: rdf as the default namespace", "<x:xmpmeta xmlns:x='adobe:ns:meta/'><RDF xmlns='http://www.w3.org/1999/02/22-rdf-syntax-ns#'></RDF></x:xmpmeta>");
		yield return ("byte order mark, CRLF and a NUL tail", "\uFEFF" + XmpPacket ("   <xmp:Label>l</xmp:Label>\r\n").Replace ("\n", "\r\n", StringComparison.Ordinal) + "\n\0");
	}

	public static IEnumerable<object[]> Adds () => AddRows ().Select (row => new object[] { row.Shape });

	// The packet as XML, with every element that has no content written as an empty element.
	static string Canonical (XDocument doc)
	{
		foreach (var element in doc.Descendants ().Where (e => !e.Nodes ().Any ()))
			element.RemoveNodes ();
		return doc.ToString (SaveOptions.DisableFormatting);
	}

	static XDocument ParsePacket (string packet) => XDocument.Parse (packet.TrimStart ('\uFEFF').TrimEnd ('\0', '\n'));

	// A title added to a packet that has none goes into its first top-level description, with the dc namespace
	// declared on it when no prefix for it is in scope (XML Namespaces 1.0 §5). Everything else in the packet stays.
	[TestMethod]
	[DynamicData (nameof (Adds))]
	public void Edit_AddsTheTitleToAPacketWithout_AsWellFormedXmp (string shape)
	{
		var packet = AddRows ().Single (r => r.Shape == shape).Packet;
		var input = Jpeg (JpegXmp (packet), JpegSegment (0xFE, "c"u8.ToArray ()));

		var (output, error) = EditEveryWay (input, tag => tag.Title = "New ✓ <&>");

		Assert.IsNull (error, shape);
		Assert.AreEqual ("New ✓ <&>", Open (output, "a.jpg").Tag!.Title, shape);
		var updated = JpegXmpPackets (output).Single ();
		Assert.AreEqual (packet.StartsWith ('\uFEFF'), updated.StartsWith ('\uFEFF'), $"{shape}: the byte order mark is kept");
		Assert.AreEqual (packet.EndsWith ('\0'), updated.EndsWith ('\0'), $"{shape}: the tail is kept");
		var doc = ParsePacket (updated);
		var title = doc.Descendants (Dc + "title").Single ();
		var description = doc.Descendants (Rdf + "Description").First ();
		Assert.AreEqual (description, title.Parent, $"{shape}: in the first description");
		Assert.AreEqual ("New ✓ <&>", title.Element (Rdf + "Alt")!.Elements (Rdf + "li").Single (li => li.Attribute (XNamespace.Xml + "lang")?.Value == "x-default").Value, shape);
		title.Remove ();
		if (shape.StartsWith ("no description", StringComparison.Ordinal)) {
			// The new description is about the image itself (rdf:about="") and is the last child of rdf:RDF.
			Assert.AreEqual ("", description.Attribute (Rdf + "about")?.Value, shape);
			Assert.AreEqual (Rdf + "RDF", description.Parent!.Name, shape);
			Assert.IsNull (description.NextNode, shape);
			description.Remove ();
		}

		Assert.AreEqual (Canonical (ParsePacket (packet)), Canonical (doc), $"{shape}: everything else stays");
	}

	static IEnumerable<(string Shape, byte[] Jpeg, string Title, string Reason)> RefusalRows ()
	{
		var bare = Jpeg (JpegSegment (0xFE, "c"u8.ToArray ()));
		yield return ("XMP that is not well-formed", Jpeg (JpegXmp (XmpPacket ("").Replace ("</rdf:RDF>", "", StringComparison.Ordinal))), "New", "The JPEG XMP packet is not well-formed XML, so Title cannot be added to it.");
		yield return ("XMP with no rdf:RDF", Jpeg (JpegXmp ("<x:xmpmeta xmlns:x='adobe:ns:meta/'/>")), "New", "The JPEG XMP packet has no rdf:RDF, so Title cannot be added to it.");
		yield return ("a character XML cannot store", bare, "bad\u0001", "The new Title has a character XML cannot store, so it cannot be added to the new JPEG XMP packet.");
		// T.81 §B.1.1.4: a segment's 16-bit length counts itself, so an APP1 holds at most 65,533 bytes.
		yield return ("a title past one APP1 segment, new packet", bare, new string ('x', 65_500), "A new JPEG XMP packet with the edited fields would not fit in one APP1 segment.");
		yield return ("a title past one APP1 segment, existing packet", Jpeg (JpegXmp (XmpPacket (Alt ("dc:title", "Old")))), new string ('é', 33_000), "The JPEG XMP packet would no longer fit in one APP1 segment after the edit.");
	}

	public static IEnumerable<object[]> Refusals () => RefusalRows ().Select (row => new object[] { row.Shape });

	// A title the XMP cannot hold is refused with its own reason, and nothing is written.
	[TestMethod]
	[DynamicData (nameof (Refusals))]
	public void Edit_ThatXmpCannotHold_IsRefused_AndWritesNothing (string shape)
	{
		var row = RefusalRows ().Single (r => r.Shape == shape);

		var (output, error) = EditEveryWay (row.Jpeg, tag => tag.Title = row.Title);

		Assert.AreEqual (row.Reason, error, shape);
		CollectionAssert.AreEqual (row.Jpeg, output, shape);
	}

	// The longest title that fits makes an APP1 segment of exactly 65,535 bytes; one more character is refused.
	[TestMethod]
	[DataRow (false)]
	[DataRow (true)]
	public void Edit_TitleAtTheSegmentLimit_FitsExactly (bool existingPacket)
	{
		var input = existingPacket ? Jpeg (JpegXmp (XmpPacket ("")), JpegSegment (0xFE, "c"u8.ToArray ())) : Jpeg (JpegSegment (0xFE, "c"u8.ToArray ()));
		static int XmpSegmentLength (byte[] jpeg) => JpegSegments (jpeg).Single (s => s.Marker == 0xE1).Payload.Length + 2;
		var oneChar = EditEveryWay (input, tag => tag.Title = "x").Output;
		var longest = 1 + 65_535 - XmpSegmentLength (oneChar);

		var fits = EditEveryWay (input, tag => tag.Title = new string ('x', longest));
		var over = EditEveryWay (input, tag => tag.Title = new string ('x', longest + 1));

		Assert.IsNull (fits.Error);
		Assert.AreEqual (65_535, XmpSegmentLength (fits.Output));
		Assert.AreEqual (longest, Open (fits.Output, "a.jpg").Tag!.Title!.Length);
		StringAssert.Contains (over.Error, "would");
		CollectionAssert.AreEqual (input, over.Output);
	}

	// Inputs that grow with n: segments before the scan (COM, Exif and XMP APP1, only the first of each read), a
	// title with n language items and no x-default (each is read), and n properties before the title.
	static byte[] Grown (string shape, int n) => shape switch {
		"segments" => Jpeg ([.. Enumerable.Range (0, n).SelectMany (i => new[] { JpegSegment (0xFE, "c"u8.ToArray ()), JpegExif (CameraExif ("Xp")), JpegXmp (XmpPacket ("")) })]),
		"language items" => Jpeg (JpegXmp (Titles (string.Concat (Enumerable.Range (0, n).Select (i => $"<rdf:li xml:lang='l{i}'>Title {i}</rdf:li>"))))),
		_ => Jpeg (JpegXmp (XmpPacket (string.Concat (Enumerable.Range (0, n).Select (i => $"   <xmp:Label>{i}</xmp:Label>\n")) + Alt ("dc:title", "Old")))),
	};

	// The read, a set and a clear allocate in proportion to the input.
	[TestMethod]
	[DoNotParallelize]
	[DataRow ("segments", "read")]
	[DataRow ("language items", "read")]
	[DataRow ("properties", "read")]
	[DataRow ("segments", "set")]
	[DataRow ("language items", "set")]
	[DataRow ("properties", "set")]
	[DataRow ("properties", "clear")]
	public void ReadAndEdit_AllocateLinearly (string shape, string operation)
	{
		const int n = 300;
		Assert.AreEqual (shape == "language items" ? "Title 0" : shape == "segments" ? "Xp" : "Old", Open (Grown (shape, n), "a.jpg").Tag!.Title, shape);
		Bounds.AssertLinearAllocation (size => Grown (shape, size), data => {
			var file = Open (data, "a.jpg");
			if (operation == "read")
				return;
			file.Tag!.Title = operation == "set" ? "New" : null;
			Assert.IsTrue (file.SaveToFile ("/a.jpg", new MockFileSystem ()).IsSuccess, $"{shape} {operation}");
		}, n, runs: 3);
	}

	// XMP Part 3 §1.1.3 has one standard packet. When a file holds two, the title goes to the first, which readers
	// read; the second is left as it is.
	[TestMethod]
	public void Edit_OfAFileWithTwoStandardPackets_AddsTheTitleToTheFirst ()
	{
		var second = XmpPacket ("   <xmp:Label>second</xmp:Label>\n");
		var input = Jpeg (JpegXmp (XmpPacket ("   <xmp:Label>first</xmp:Label>\n")), JpegXmp (second));

		var (output, error) = EditEveryWay (input, tag => tag.Title = "New");

		Assert.IsNull (error);
		var packets = JpegXmpPackets (output);
		Assert.AreEqual (2, packets.Count);
		Assert.AreSequenceEqual (["New"], DcTitles (packets[0]));
		Assert.AreEqual (second, packets[1]);
	}

	// Windows and exiftool write XPTitle with no byte order mark; one written with it (this library's earlier
	// version did) reads without it, as exiftool 13.55 shows it.
	[TestMethod]
	public void Read_XpTitleWithAByteOrderMark_DropsTheMark ()
	{
		var tiff = new TiffBuilder (8 + 18 + 12).Header (8).Table (8, [(0x9C9B, 1, 12, 26)]).Bytes (26, [0xFF, 0xFE, (byte)'B', 0, (byte)'o', 0, (byte)'m', 0, 0, 0, 0, 0]).ToArray ();
		Assert.AreEqual ("Bom", Open (Jpeg (JpegExif (tiff)), "a.jpg").Tag!.Title);
	}
}
