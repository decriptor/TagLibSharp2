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
/// <item><c>tmpo</c>: type 21 (0x15, a big-endian signed integer), 2 value bytes: the tempo as u16.</item>
/// </list>
/// The expected bytes are written out here from that layout, not built by the library or a test builder.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Mp4")]
public sealed class Mp4ItunesLayoutTests
{
	public static IEnumerable<object[]> Atoms => [["trkn"], ["disk"], ["tmpo"]];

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
		};
		byte[] expected = atom switch {
			"trkn" => Item ("trkn", 0, [0, 0, 0, 3, 0, 12, 0, 0]),
			"disk" => Item ("disk", 0, [0, 0, 0, 1, 0, 2]),
			_ => Item ("tmpo", 0x15, [0, 120]),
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

	[TestMethod]
	[DataRow (0u, new byte[] { 0, 0 })]
	[DataRow (128u, new byte[] { 0, 128 })]
	[DataRow (65535u, new byte[] { 0xFF, 0xFF })]
	public void TempoWithinUInt16_WritesTwoBytes (uint bpm, byte[] value)
	{
		var tag = new Mp4Tag { BeatsPerMinute = bpm };
		var expected = Item ("tmpo", 0x15, value);
		var written = Items (tag.Render ().ToArray ())["tmpo"];

		CollectionAssert.AreEqual (expected, written);
	}

	[TestMethod]
	public void TempoAboveUInt16_FallsBackToFourBytes ()
	{
		var tag = new Mp4Tag { BeatsPerMinute = 65536u };
		var expected = Item ("tmpo", 0x15, [0, 1, 0, 0]);
		var written = Items (tag.Render ().ToArray ())["tmpo"];

		CollectionAssert.AreEqual (expected, written);
	}

	/// <summary>An item box: its code, one <c>data</c> box of the given type indicator and locale 0, and the value.</summary>
	static byte[] Item (string code, uint typeIndicator, byte[] value)
	{
		var dataSize = 8 + 8 + value.Length;
		var item = new byte[8 + dataSize];
		BinaryPrimitives.WriteUInt32BigEndian (item, (uint)item.Length);
		System.Text.Encoding.ASCII.GetBytes (code).CopyTo (item, 4);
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
			items[System.Text.Encoding.ASCII.GetString (ilst, offset + 4, 4)] = ilst[offset..(offset + size)];
			offset += size;
		}

		return items;
	}
}
