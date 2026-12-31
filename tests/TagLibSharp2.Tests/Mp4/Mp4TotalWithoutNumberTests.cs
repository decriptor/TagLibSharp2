// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Mp4;
using TagLibSharp2.Tests.Kit;

namespace TagLibSharp2.Tests.Mp4;

/// <summary>
/// A track or disc total with no number in the iTunes <c>trkn</c> and <c>disk</c> items (#384). The value of
/// <c>trkn</c> is 8 bytes (2 reserved, track u16, total u16, 2 reserved) and of <c>disk</c> 6 bytes (2 reserved, disc
/// u16, total u16), both big-endian under a <c>data</c> box of type 0. Neither has a way to say "no number" but a
/// number of 0, which is how iTunes writes a total alone, so 0 reads as no number and a null number is written as 0.
/// </summary>
/// <remarks>
/// What other readers show for the two items as the Kit builds them (<c>CreateWithDiscNumber (0, 2)</c> and
/// <c>CreateWithTrackNumber (0, 12)</c>), recorded with ffprobe 9.1, ExifTool 13.71 and MediaInfo 26.12:
/// <list type="bullet">
/// <item><c>disk</c> 0/2: ffprobe <c>-show_entries format_tags</c> prints <c>TAG:disc=0/2</c>; <c>exiftool -a -G1 -s</c>
/// prints <c>[ItemList] DiskNumber : 0 of 2</c>; <c>mediainfo --Output=JSON</c> has <c>"Part_Position_Total": "2"</c> and
/// no <c>Part_Position</c>.</item>
/// <item><c>trkn</c> 0/12: ffprobe prints <c>TAG:track=0/12</c>; exiftool prints <c>[ItemList] TrackNumber : 0 of 12</c>;
/// mediainfo has <c>"Track_Position_Total": "12"</c> and no <c>Track_Position</c>.</item>
/// </list>
/// Under a QuickTime key (<c>CreateWithMdtaIlst (["track"], CreateMdtaItem (1, "0/12"))</c>) ffprobe prints
/// <c>TAG:track=0/12</c>, exiftool <c>[Keys] Track : 0/12</c> and mediainfo <c>"extra":{"track":"0/12"}</c>.
/// The expected items are written out here from the layout, through the Kit's item builder, and never taken from
/// what the library writes.
/// </remarks>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Mp4")]
public sealed class Mp4TotalWithoutNumberTests
{
	// The pair, its atom, a number and a total that differ, and the two reserved bytes trkn ends with.
	public static IEnumerable<object[]> Pairs => [
		["trkn", (byte)7, (byte)12, new byte[] { 0, 0 }],
		["disk", (byte)3, (byte)5, Array.Empty<byte> ()],
	];

	static byte[] Item (string atom, byte number, byte total, byte[] tail) =>
		TestBuilders.Mp4.CreateIlstChild (atom, 0, [0, 0, 0, number, 0, total, .. tail]);

	static byte[] FileWith (params byte[][] items) => TestBuilders.Mp4.CreateWithIlstAtoms (items);

	static uint? Number (Mp4File file, string atom) => atom == "trkn" ? file.Track : file.DiscNumber;

	static uint? Total (Mp4File file, string atom) => atom == "trkn" ? file.TotalTracks : file.TotalDiscs;

	static void SetNumber (Mp4File file, string atom, uint? value)
	{
		if (atom == "trkn")
			file.Track = value;
		else
			file.DiscNumber = value;
	}

	static void SetTotal (Mp4File file, string atom, uint? value)
	{
		if (atom == "trkn")
			file.TotalTracks = value;
		else
			file.TotalDiscs = value;
	}

	static Mp4File Read (byte[] data)
	{
		var result = Mp4File.Read (data);
		Assert.IsTrue (result.IsSuccess, result.Error);
		return result.File!;
	}

	// The saved file holds the item once, whole, and the atom's name nowhere else.
	static void AssertHoldsOnly (byte[] saved, string atom, byte[] item)
	{
		Assert.AreEqual (1, Bytes.Count (saved, item), $"the {atom} item {Convert.ToHexString (item)} is not in the saved file once");
		Assert.AreEqual (1, Bytes.Count (saved, System.Text.Encoding.ASCII.GetBytes (atom)), $"the saved file holds more than one {atom}");
	}

	[TestMethod]
	[DynamicData (nameof (Pairs))]
	public void StoredTotalAlone_ReadsAsNoNumberAndTheTotal (string atom, byte number, byte total, byte[] tail)
	{
		_ = number;
		var file = Read (FileWith (Item (atom, 0, total, tail)));

		Assert.IsNull (Number (file, atom));
		Assert.AreEqual ((uint)total, Total (file, atom));
	}

	[TestMethod]
	[DynamicData (nameof (Pairs))]
	public void StoredZeroOverZero_ReadsAsNeither (string atom, byte number, byte total, byte[] tail)
	{
		_ = (number, total);
		var file = Read (FileWith (Item (atom, 0, 0, tail)));

		Assert.IsNull (Number (file, atom));
		Assert.IsNull (Total (file, atom));
	}

	[TestMethod]
	[DynamicData (nameof (Pairs))]
	public void NumberNull_ClearsTheNumberAndKeepsTheTotal (string atom, byte number, byte total, byte[] tail)
	{
		var data = FileWith (Item (atom, number, total, tail));
		var file = Read (data);

		SetNumber (file, atom, null);

		Assert.IsNull (Number (file, atom));
		Assert.AreEqual ((uint)total, Total (file, atom));
		var saved = file.Render (data).ToArray ();
		AssertHoldsOnly (saved, atom, Item (atom, 0, total, tail));
		var reread = Read (saved);
		Assert.IsNull (Number (reread, atom));
		Assert.AreEqual ((uint)total, Total (reread, atom));
	}

	[TestMethod]
	[DynamicData (nameof (Pairs))]
	public void TotalNull_ClearsTheTotalAndKeepsTheNumber (string atom, byte number, byte total, byte[] tail)
	{
		var data = FileWith (Item (atom, number, total, tail));
		var file = Read (data);

		SetTotal (file, atom, null);

		Assert.AreEqual ((uint)number, Number (file, atom));
		Assert.IsNull (Total (file, atom));
		AssertHoldsOnly (file.Render (data).ToArray (), atom, Item (atom, number, 0, tail));
	}

	[TestMethod]
	[DynamicData (nameof (Pairs))]
	public void BothNull_InEitherOrder_RemovesTheItem (string atom, byte number, byte total, byte[] tail)
	{
		foreach (var numberFirst in new[] { true, false }) {
			var data = FileWith (Item (atom, number, total, tail));
			var file = Read (data);

			if (numberFirst)
				SetNumber (file, atom, null);
			SetTotal (file, atom, null);
			if (!numberFirst)
				SetNumber (file, atom, null);

			Assert.IsNull (Number (file, atom), $"number first: {numberFirst}");
			Assert.IsNull (Total (file, atom), $"number first: {numberFirst}");
			var saved = file.Render (data).ToArray ();
			Assert.AreEqual (0, Bytes.Count (saved, System.Text.Encoding.ASCII.GetBytes (atom)), $"number first: {numberFirst}");
		}
	}

	[TestMethod]
	[DynamicData (nameof (Pairs))]
	public void NumberNull_WithNoTotal_RemovesTheItem (string atom, byte number, byte total, byte[] tail)
	{
		_ = total;
		var data = FileWith (Item (atom, number, 0, tail));
		var file = Read (data);

		SetNumber (file, atom, null);

		Assert.IsNull (Number (file, atom));
		Assert.AreEqual (0, Bytes.Count (file.Render (data).ToArray (), System.Text.Encoding.ASCII.GetBytes (atom)));
	}

	[TestMethod]
	[DynamicData (nameof (Pairs))]
	public void TotalSetAlone_IsWrittenAsZeroOverTheTotal (string atom, byte number, byte total, byte[] tail)
	{
		_ = number;
		var data = TestBuilders.Mp4.CreateMinimalM4a (Mp4CodecType.Aac);
		var file = Read (data);

		SetTotal (file, atom, total);

		Assert.IsNull (Number (file, atom));
		Assert.AreEqual ((uint)total, Total (file, atom));
		var saved = file.Render (data).ToArray ();
		AssertHoldsOnly (saved, atom, Item (atom, 0, total, tail));
		var reread = Read (saved);
		Assert.IsNull (Number (reread, atom));
		Assert.AreEqual ((uint)total, Total (reread, atom));
	}

	[TestMethod]
	[DynamicData (nameof (Pairs))]
	public void NumberSetOverATotalAlone_KeepsTheTotal (string atom, byte number, byte total, byte[] tail)
	{
		var data = FileWith (Item (atom, 0, total, tail));
		var file = Read (data);

		SetNumber (file, atom, number);

		Assert.AreEqual ((uint)number, Number (file, atom));
		Assert.AreEqual ((uint)total, Total (file, atom));
		AssertHoldsOnly (file.Render (data).ToArray (), atom, Item (atom, number, total, tail));
	}

	// A null written back to a number that reads null changes nothing: ffmpeg's disk, 8 value bytes where iTunes
	// writes 6, and a trkn of 6, keep their length.
	[TestMethod]
	[DataRow ("trkn", (byte)12, new byte[0])]
	[DataRow ("disk", (byte)5, new byte[] { 0, 0 })]
	public void NumberNull_OnATotalAlone_KeepsTheItemAsStored (string atom, byte total, byte[] tail)
	{
		var item = Item (atom, 0, total, tail);
		var data = FileWith (item);
		var file = Read (data);

		SetNumber (file, atom, null);

		AssertHoldsOnly (file.Render (data).ToArray (), atom, item);
	}

	// Under a QuickTime "mdta" key the pair is "n/m" text, and the same rule holds: the number goes, the total stays.
	[TestMethod]
	[DataRow ("track", "7/12", "0/12", 12u)]
	[DataRow ("disc", "3/5", "0/5", 5u)]
	public void NumberNull_UnderAQuickTimeKey_KeepsTheTotal (string key, string stored, string expected, uint total)
	{
		var atom = key == "track" ? "trkn" : "disk";
		var data = TestBuilders.Mp4.CreateWithMdtaIlst ([key], TestBuilders.Mp4.CreateMdtaItem (1, stored));
		var file = Read (data);

		SetNumber (file, atom, null);

		Assert.IsNull (Number (file, atom));
		Assert.AreEqual (total, Total (file, atom));
		var saved = file.Render (data).ToArray ();
		Assert.AreEqual (1, Bytes.Count (saved, TestBuilders.Mp4.CreateMdtaItem (1, expected)));
		Assert.AreEqual (0, Bytes.Count (saved, TestBuilders.Mp4.CreateMdtaItem (1, stored)));
		var reread = Read (saved);
		Assert.IsNull (Number (reread, atom));
		Assert.AreEqual (total, Total (reread, atom));
	}
}
