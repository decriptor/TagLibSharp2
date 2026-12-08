// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Text;

namespace TagLibSharp2.Tests.Image;

/// <summary>
/// The TIFF and Exif structures the image tests compose into their fixtures, on <see cref="TiffBuilder"/>: a TIFF
/// header (TIFF 6.0 §2), an IFD with its entries (TIFF 6.0 §2; Exif 2.32 / CIPA DC-008 §4.6.2), the Exif values a
/// field edit removes (UserComment, §4.6.5), inline values (§4.6.2) and maker notes (§4.6.5). The Exif APP1 segment
/// (§4.5.4) is <see cref="ImageTestBuilder.JpegExif"/> and the PNG eXIf chunk is
/// <c>ImageTestBuilder.PngChunk ("eXIf", tiff)</c>; both wrap what these builders return. A test never writes an
/// entry, a count or an offset itself: a missing variant is a parameter here.
/// </summary>
public static class ExifTestBuilder
{
	/// <summary>The identifier that opens an Exif APP1 payload, "Exif" and two NULs (Exif 2.32 §4.5.4).</summary>
	public static byte[] Signature => "Exif\0\0"u8.ToArray ();

	/// <summary>A TIFF with the identifier of Exif 2.32 §4.5.4 in front, as an APP1 segment or a raw profile carries it.</summary>
	public static byte[] WithSignature (byte[] tiff) => [.. Signature, .. tiff];

	/// <summary>The 8-byte TIFF header (TIFF 6.0 §2): "II" or "MM", 42, and the offset of IFD0.</summary>
	public static byte[] TiffHeader (long ifd0, bool bigEndian = false) =>
		new TiffBuilder (8, bigEndian).Header (ifd0).ToArray ();

	/// <summary>
	/// One IFD on its own (TIFF 6.0 §2): the 2-byte entry count, the 12-byte entries, then the 4-byte next-IFD
	/// offset, which is left off when <paramref name="next"/> is null.
	/// </summary>
	public static byte[] Ifd (IReadOnlyList<(int Tag, int Type, long Count, long Value)> entries, bool bigEndian = false, long? next = 0) =>
		new TiffBuilder (2 + (12 * entries.Count) + (next is null ? 0 : 4), bigEndian).Table (0, [.. entries], next).ToArray ();

	/// <summary>One 12-byte IFD entry (TIFF 6.0 §2): tag, type, count, and the value or its offset.</summary>
	public static byte[] IfdEntry (int tag, int type, long count, long value, bool bigEndian = false) =>
		new TiffBuilder (12, bigEndian).Entry (0, tag, type, count, value).ToArray ();

	/// <summary>The first four bytes of an IFD entry, its tag and type: what a reader scans for to count entries.</summary>
	public static byte[] EntryHead (int tag, int type, bool bigEndian = false) =>
		new TiffBuilder (4, bigEndian).U16 (0, tag).U16 (2, type).ToArray ();

	/// <summary>
	/// An Exif UserComment value (Exif 2.32 §4.6.5, tag 0x9286, type UNDEFINED): the 8-byte character code
	/// "ASCII" and three NULs, then the text.
	/// </summary>
	public static byte[] UserComment (string text) => [.. "ASCII\0\0\0"u8, .. Encoding.ASCII.GetBytes (text)];

	/// <summary>
	/// A Windows XP tag value (XPTitle, XPComment and the like, tags 0x9C9B to 0x9C9F, type BYTE): UTF-16LE with a
	/// two-byte terminator, in either TIFF byte order.
	/// </summary>
	public static byte[] XpValue (string text) => Encoding.Unicode.GetBytes (text + "\0");

	/// <summary>
	/// The 4-byte value field of an entry holding <paramref name="value"/> in its own type (TIFF 6.0 §2): left-justified,
	/// 1 byte for BYTE, ASCII, SBYTE and UNDEFINED, 2 for SHORT and SSHORT, 4 otherwise; a count of 2 repeats a
	/// 1- or 2-byte value.
	/// </summary>
	public static byte[] InlineValue (int type, int count, int value, bool bigEndian)
	{
		var size = type switch { 1 or 2 or 6 or 7 => 1, 3 or 8 => 2, _ => 4 };
		var field = new TiffBuilder (4, bigEndian);
		switch (size) {
			case 1:
				field.Bytes (0, [(byte)value]);
				if (count == 2)
					field.Bytes (1, [(byte)value]);
				break;
			case 2:
				field.U16 (0, value);
				if (count == 2)
					field.U16 (2, value);
				break;
			default:
				field.U32 (0, value);
				break;
		}

		return field.ToArray ();
	}

	/// <summary>
	/// Up to four bytes as the integer an entry's value field holds so that <see cref="TiffBuilder.Table"/> writes them
	/// left-justified, in file order, in the given byte order (TIFF 6.0 §2, "the Value is left-justified").
	/// </summary>
	public static long InlineBytes (byte[] bytes, bool bigEndian)
	{
		long field = 0;
		for (var n = 0; n < bytes.Length; n++)
			field |= (long)bytes[n] << (bigEndian ? 8 * (3 - n) : 8 * n);
		return field;
	}

	/// <summary>
	/// Four ASCII bytes as the integer an entry's value field holds when the bytes are read little-endian, for
	/// <see cref="TiffBuilder.Table"/>, which writes the integer in the TIFF's own byte order.
	/// </summary>
	public static long InlineAscii (string text)
	{
		var bytes = Encoding.ASCII.GetBytes (text);
		return bytes[0] | (bytes[1] << 8) | (bytes[2] << 16) | (bytes[3] << 24);
	}

	/// <summary>The unsigned integers back to back, each <paramref name="size"/> bytes (1, 2 or 4) in the given byte order: an offset array or a SHORT or LONG value array.</summary>
	public static byte[] Pack (int size, IReadOnlyList<long> values, bool bigEndian = false)
	{
		var packed = new TiffBuilder (size * values.Count, bigEndian);
		for (var n = 0; n < values.Count; n++) {
			var at = size * n;
			switch (size) {
				case 1:
					packed.Bytes (at, [(byte)values[n]]);
					break;
				case 2:
					packed.U16 (at, (int)values[n]);
					break;
				default:
					packed.U32 (at, values[n]);
					break;
			}
		}

		return packed.ToArray ();
	}

	/// <summary>
	/// A big-endian Exif TIFF of <paramref name="makerNote"/>'s length plus 44: IFD0 holds an Exif IFD pointer (0x8769),
	/// the Exif IFD holds one MakerNote (0x927C, UNDEFINED, Exif 2.32 §4.6.5), and the note follows the two tables.
	/// </summary>
	public static byte[] ExifWithMakerNote (byte[] makerNote) =>
		new TiffBuilder (44 + makerNote.Length, bigEndian: true).Header (8)
			.Table (8, [(0x8769, 4, 1, 26)])
			.Table (26, [(0x927C, 7, makerNote.Length, 44)])
			.Bytes (44, makerNote)
			.ToArray ();

	/// <summary>
	/// A Nikon type 3 maker note with no entries of its own: "Nikon", NUL, version 2.16, two reserved bytes, then a
	/// big-endian TIFF header of the note's own whose first IFD is at offset 8. The version byte stops a prefix scan.
	/// </summary>
	public static byte[] NikonType3MakerNote () => [.. "Nikon\0\u0002\u0010\0\0"u8, .. TiffHeader (8, bigEndian: true)];
}
