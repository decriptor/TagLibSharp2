// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Mp4;
using TagLibSharp2.Tests.Kit.Contracts;

namespace TagLibSharp2.Tests.Kit.Golden;

/// <summary>
/// The bytes the library writes for the iTunes track, disc and tempo items, against the layout the iTunes metadata
/// format defines (Apple QuickTime File Format, "Metadata Item Keys Atom" and the iTunes <c>ilst</c> convention; ISO/IEC
/// 14496-12 §8.11.1 for the <c>meta</c> and <c>ilst</c> boxes). An item is a box of its four-character code holding one
/// <c>data</c> box: size, "data", one version byte and a 24-bit type indicator, a 32-bit locale, then the value.
/// <list type="bullet">
/// <item><c>trkn</c>: type 0 (implicit), 8 value bytes: 2 reserved, track u16, total u16, 2 reserved.</item>
/// <item><c>disk</c>: type 0 (implicit), 6 value bytes: 2 reserved, disc u16, total u16.</item>
/// <item><c>tmpo</c>: type 21 (0x15, a big-endian signed integer), 2 value bytes when the tempo fits (up to 32767).</item>
/// <item><c>©mvi</c> and <c>©mvc</c>: type 21, 2 value bytes, the movement number and count as u16; <c>rtng</c>: type 21,
/// 1 value byte. These have no published layout; exiftool 13.55 writes them so (<c>-MovementNumber=3 -MovementCount=5</c>
/// gives <c>©mvi</c> data 0003 and <c>©mvc</c> data 0005, <c>-ItemList:Rating=Explicit</c> gives <c>rtng</c> data 01).</item>
/// </list>
/// The expected bytes are written out here from that layout, not built by the library or a test builder.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Mp4")]
public sealed class Mp4ItunesLayoutTests
{
	public static IEnumerable<object[]> Atoms => [["trkn"], ["disk"], ["tmpo"], ["©mvi"], ["©mvc"], ["rtng"]];

	[ContractTestMethod]
	[DynamicData (nameof (Atoms))]
	public void Item_IsWrittenAsTheItunesLayoutDefines (string atom)
	{
		var tag = new Mp4Tag {
			Track = 3,
			TotalTracks = 12,
			DiscNumber = 1,
			TotalDiscs = 2,
			BeatsPerMinute = 120,
			MovementNumber = 3,
			MovementTotal = 5,
			ContentRating = Mp4ContentRating.Explicit,
		};
		byte[] expected = atom switch {
			"trkn" => Item ("trkn", 0, [0, 0, 0, 3, 0, 12, 0, 0]),
			"disk" => Item ("disk", 0, [0, 0, 0, 1, 0, 2]),
			"tmpo" => Item ("tmpo", 0x15, [0, 120]),
			"©mvi" => Item ("©mvi", 0x15, [0, 3]),
			"©mvc" => Item ("©mvc", 0x15, [0, 5]),
			_ => Item ("rtng", 0x15, [1]),
		};

		var written = Items (tag.Render ().ToArray ())[atom];

		CollectionAssert.AreEqual (expected, written, $"the {atom} bytes written differ from the iTunes layout: expected {Convert.ToHexString (expected)}, wrote {Convert.ToHexString (written)}");
	}

	[TestMethod]
	public void DiskWithoutTotal_WritesSixZeroPaddedBytes ()
	{
		var tag = new Mp4Tag { DiscNumber = 2 };
		var expected = Item ("disk", 0, [0, 0, 0, 2, 0, 0]);
		var written = Items (tag.Render ().ToArray ())["disk"];

		CollectionAssert.AreEqual (expected, written);
	}

	[TestMethod]
	public void TrackWithoutTotal_WritesEightZeroPaddedBytes ()
	{
		var tag = new Mp4Tag { Track = 7 };
		var expected = Item ("trkn", 0, [0, 0, 0, 7, 0, 0, 0, 0]);
		var written = Items (tag.Render ().ToArray ())["trkn"];

		CollectionAssert.AreEqual (expected, written);
	}

	// Type 21 is a big-endian signed integer (QTFF well-known types), so 2 bytes hold up to 32767: a larger tempo in
	// 2 bytes would read as negative (MediaInfo 26.10 shows 40000 written as 9C40 as -25536), and takes 4 bytes.
	[TestMethod]
	[DataRow (0u, new byte[] { 0, 0 })]
	[DataRow (128u, new byte[] { 0, 128 })]
	[DataRow (32767u, new byte[] { 0x7F, 0xFF })]
	[DataRow (32768u, new byte[] { 0, 0, 0x80, 0 })]
	[DataRow (65536u, new byte[] { 0, 1, 0, 0 })]
	public void Tempo_WritesTwoSignedBytesWhenItFits (uint bpm, byte[] value)
	{
		var tag = new Mp4Tag { BeatsPerMinute = bpm };
		var expected = Item ("tmpo", 0x15, value);
		var written = Items (tag.Render ().ToArray ())["tmpo"];

		CollectionAssert.AreEqual (expected, written);
	}

	/// <summary>An item box: its code, one <c>data</c> box of the given type indicator and locale 0, and the value.</summary>
	static byte[] Item (string code, uint typeIndicator, byte[] value)
	{
		var dataSize = 8 + 8 + value.Length;
		var item = new byte[8 + dataSize];
		BinaryPrimitives.WriteUInt32BigEndian (item, (uint)item.Length);
		System.Text.Encoding.Latin1.GetBytes (code).CopyTo (item, 4);
		BinaryPrimitives.WriteUInt32BigEndian (item.AsSpan (8), (uint)dataSize);
		System.Text.Encoding.ASCII.GetBytes ("data").CopyTo (item, 12);
		BinaryPrimitives.WriteUInt32BigEndian (item.AsSpan (16), typeIndicator);
		value.CopyTo (item, 24);
		return item;
	}

	/// <summary>The boxes of a rendered <c>ilst</c>, by their four-character code.</summary>
	static Dictionary<string, byte[]> Items (byte[] ilst)
	{
		var items = new Dictionary<string, byte[]> ();
		for (var offset = 0; offset < ilst.Length;) {
			var size = (int)BinaryPrimitives.ReadUInt32BigEndian (ilst.AsSpan (offset));
			items[System.Text.Encoding.Latin1.GetString (ilst, offset + 4, 4)] = ilst[offset..(offset + size)];
			offset += size;
		}

		return items;
	}
}
