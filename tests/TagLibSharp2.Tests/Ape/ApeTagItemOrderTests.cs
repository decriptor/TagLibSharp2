// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Text;
using TagLibSharp2.Ape;
using TagLibSharp2.Core;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.Tests.Kit;

namespace TagLibSharp2.Tests.Ape;

/// <summary>
/// An APE tag keeps its items in the order they were read (#238): a save with no edit writes them back as they were,
/// a changed value stays in its item's place, and a new item goes after the others, in the order the items were
/// added. So a save from the object that saved before and a save from a fresh read of that save write the same bytes.
/// APEv2 sets no item order; sorting by size is only a recommendation (https://wiki.hydrogenaud.io/index.php?title=APEv2_specification,
/// "Items ... can be sorted by size").
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Ape")]
public class ApeTagItemOrderTests
{
	// Each order holds items of unequal and of equal sizes: Title=A and Album=B render to the same length.
	static readonly string[][] Orders = [
		["Title=A", "Album=B", "Comment=a longer comment", "Genre=Rock"],
		["Comment=a longer comment", "Genre=Rock", "Album=B", "Title=A"],
		["Album=B", "Comment=a longer comment", "Title=A", "Genre=Rock"],
	];

	public static IEnumerable<object[]> OrderCases => Orders.Select ((order, i) => new object[] { i });

	[TestMethod]
	[DynamicData (nameof (OrderCases))]
	public void NoEditRender_IsTheTagAsRead (int order)
	{
		foreach (var header in new[] { false, true }) {
			var stored = Tag (header, Orders[order]);

			var read = ApeTag.Parse (stored).Tag!;

			CollectionAssert.AreEqual (stored, read.Render ().ToArray (), $"order {order}, header {header}");
			CollectionAssert.AreEqual (Orders[order], Keys (read.Render ().ToArray ()), $"order {order}, header {header}");
		}
	}

	/// <summary>The edits a caller makes, each keeping the order rule: replace in place, remove, add at the end.</summary>
	static readonly (string Name, Action<ApeTag> Apply)[] Edits = [
		("none", _ => { }),
		("set Title", t => t.Title = "New title"),
		("set Genre", t => t.Genre = "G"),
		("remove Album", t => t.Album = null),
		("remove Title", t => t.Title = null),
		("add Artist", t => t.Artist = "Z"),
		("add Composer", t => t.Composer = "Y"),
		("add custom", t => t.SetCustomField ("MYFIELD", "x")),
		("set custom over Comment", t => t.SetCustomField ("COMMENT", "c")),
		("remove custom Genre", t => t.RemoveCustomField ("Genre")),
		("add picture", t => t.Pictures = [new ApePicture ("image/jpeg", PictureType.FrontCover, "cover.jpg", Jpeg)]),
		("remove then add", t => { t.Album = null; t.Artist = "Z"; }),
		("set then remove", t => { t.Artist = "Z"; t.Artist = null; }),
	];

	static readonly BinaryData Jpeg = new ([0xFF, 0xD8, 0xFF, 0xD9]);

	public static IEnumerable<object[]> EditPairs =>
		from order in Enumerable.Range (0, Orders.Length)
		from first in Enumerable.Range (0, Edits.Length)
		from second in Enumerable.Range (0, Edits.Length)
		select new object[] { order, first, second };

	/// <summary>
	/// {order} x {first edit} x {second edit}: the object that rendered the first edit renders the second as a fresh
	/// read of the first render does.
	/// </summary>
	[TestMethod]
	[DynamicData (nameof (EditPairs))]
	public void SaveAfterSave_IsTheFreshReadsSave (int order, int first, int second)
	{
		var tag = ApeTag.Parse (Tag (false, Orders[order])).Tag!;
		Edits[first].Apply (tag);
		var saved = tag.Render ().ToArray ();
		Edits[second].Apply (tag);
		var again = tag.Render ().ToArray ();

		var fresh = ApeTag.Parse (saved).Tag!;
		Edits[second].Apply (fresh);

		CollectionAssert.AreEqual (Keys (fresh.Render ().ToArray ()), Keys (again), $"order {order}: {Edits[first].Name}, then {Edits[second].Name}");
		CollectionAssert.AreEqual (fresh.Render ().ToArray (), again, $"order {order}: {Edits[first].Name}, then {Edits[second].Name}");
	}

	/// <summary>Where each edit puts the items: a value set stays in its place, and new items follow the others in the order added.</summary>
	[TestMethod]
	[DataRow ("set Title", new[] { "Comment", "Genre", "Album", "Title" })]
	[DataRow ("remove Album", new[] { "Comment", "Genre", "Title" })]
	[DataRow ("add Artist", new[] { "Comment", "Genre", "Album", "Title", "Artist" })]
	[DataRow ("remove then add", new[] { "Comment", "Genre", "Title", "Artist" })]
	[DataRow ("set custom over Comment", new[] { "COMMENT", "Genre", "Album", "Title" })]
	[DataRow ("add picture", new[] { "Comment", "Genre", "Album", "Title", "Cover Art (Front)" })]
	public void Edit_PutsItemsWhereTheRuleSays (string edit, string[] expected)
	{
		var tag = ApeTag.Parse (Tag (false, Orders[1])).Tag!;

		Edits.Single (e => e.Name == edit).Apply (tag);

		CollectionAssert.AreEqual (expected, Keys (tag.Render ().ToArray ()).Select (k => k[..k.IndexOf ('=')]).ToArray (), edit);
	}

	/// <summary>
	/// A field read from its alias item (ALBUMARTIST) and written under its key ("Album Artist") takes the alias item's
	/// place; a key already there keeps its own place and the alias goes.
	/// </summary>
	[TestMethod]
	[DataRow ("AlbumArtist", new[] { "Title", "ALBUMARTIST", "Genre" }, new[] { "Title", "Album Artist", "Genre" })]
	[DataRow ("AlbumArtists", new[] { "Title", "ALBUMARTIST", "Genre" }, new[] { "Title", "Album Artist", "Genre" })]
	[DataRow ("AlbumArtist", new[] { "Album Artist", "ALBUMARTIST", "Genre" }, new[] { "Album Artist", "Genre" })]
	[DataRow ("AlbumArtist", new[] { "ALBUMARTIST", "Genre", "Album Artist" }, new[] { "Genre", "Album Artist" })]
	public void AliasItem_WrittenUnderItsKey_KeepsItsPlace (string property, string[] stored, string[] expected)
	{
		var tag = ApeTag.Parse (Tag (false, [.. stored.Select (key => key + "=v " + key)])).Tag!;

		if (property == "AlbumArtists")
			tag.AlbumArtists = ["New"];
		else
			tag.AlbumArtist = "New";

		CollectionAssert.AreEqual (expected, Keys (tag.Render ().ToArray ()).Select (k => k[..k.IndexOf ('=')]).ToArray (), property);
		Assert.AreEqual ("New", tag.AlbumArtist, property);
	}

	/// <summary>Writing back what was read moves nothing: values, custom fields and pictures.</summary>
	[TestMethod]
	public void WriteBack_KeepsTheBytes ()
	{
		byte[] picture = [.. "cover.jpg"u8, 0, .. Jpeg.ToArray ()];
		var stored = Tag (true, [
			("Title", 0, "A"u8.ToArray ()),
			("Cover Art (Front)", 2, picture),
			("MYFIELD", 0, "x\0y"u8.ToArray ()),
			("Album", 0, "B"u8.ToArray ())]);
		var tag = ApeTag.Parse (stored).Tag!;

		tag.Title = tag.Title;
		tag.SetCustomField ("MYFIELD", [.. tag.GetCustomField ("MYFIELD")]);
		tag.Pictures = tag.Pictures;

		CollectionAssert.AreEqual (stored, tag.Render ().ToArray ());
	}

	/// <summary>A key read twice (APEv2 allows one) keeps the place of its first item and the value of its last, as before.</summary>
	[TestMethod]
	public void DuplicateKey_KeepsTheFirstPlaceAndTheLastValue ()
	{
		var tag = ApeTag.Parse (Tag (false, ["Title=first", "Album=B", "TITLE=last"])).Tag!;

		CollectionAssert.AreEqual ((string[])["TITLE=last", "Album=B"], Keys (tag.Render ().ToArray ()));
	}

	/// <summary>A no-edit path save of each carrier writes the tag in the order it was read.</summary>
	[TestMethod]
	[DataRow (".ape")]
	[DataRow (".wv")]
	[DataRow (".mpc")]
	[DataRow (".aac")]
	public void NoEditPathSave_OfEachCarrier_IsByteIdentical (string extension)
	{
		var bytes = Carrier (extension, Tag (true, Orders[1]));
		var files = new MockFileSystem ();
		files.AddFile ("/f" + extension, bytes);
		var file = (IMediaFile)MediaFile.Read ("/f" + extension, files).File!;

		dynamic typed = file;
		FileWriteResult saved = typed.SaveToFile ();

		Assert.IsTrue (saved.IsSuccess, saved.Error);
		CollectionAssert.AreEqual (bytes, files.ReadAllBytes ("/f" + extension), extension);
	}

	/// <summary>
	/// Each carrier's path save after a save over its source writes what a fresh read of that file writes, given the
	/// same edit: remove an item and save, then add one of the same size and save.
	/// </summary>
	[TestMethod]
	[DataRow (".ape")]
	[DataRow (".wv")]
	[DataRow (".mpc")]
	[DataRow (".aac")]
	public void PathSaveAfterSave_OfEachCarrier_IsTheFreshReadsSave (string extension)
	{
		var bytes = Carrier (extension, Tag (false, Orders[0]));
		var same = new MockFileSystem ();
		same.AddFile ("/f" + extension, bytes);
		var file = (IMediaFile)MediaFile.Read ("/f" + extension, same).File!;
		dynamic typed = file;
		file.Tag!.Title = null;
		Assert.IsTrue (((FileWriteResult)typed.SaveToFile ()).IsSuccess);
		var fresh = new MockFileSystem ();
		fresh.AddFile ("/f" + extension, same.ReadAllBytes ("/f" + extension));

		file.Tag!.SetCustomField ("ZZZZZ", "Z");
		Assert.IsTrue (((FileWriteResult)typed.SaveToFile ()).IsSuccess);
		var reread = (IMediaFile)MediaFile.Read ("/f" + extension, fresh).File!;
		reread.Tag!.SetCustomField ("ZZZZZ", "Z");
		Assert.IsTrue (((FileWriteResult)((dynamic)reread).SaveToFile ()).IsSuccess);

		CollectionAssert.AreEqual (fresh.ReadAllBytes ("/f" + extension), same.ReadAllBytes ("/f" + extension), extension);
	}

	/// <summary>Reading n items, removing half, adding one and rendering allocates linearly in n.</summary>
	[TestMethod]
	public void EditAndRender_AllocateLinearlyInTheItemCount ()
	{
		Bounds.AssertLinearAllocation (
			n => Tag (false, [.. Enumerable.Range (0, n).Select (i => $"K{i:D6}=v")]),
			bytes => {
				var tag = ApeTag.Parse (bytes).Tag!;
				var n = tag.ItemCount;
				for (var i = 0; i < n; i += 2)
					tag.RemoveCustomField ($"K{i:D6}");
				tag.SetCustomField ("NEW", "x");
				_ = tag.Render ();
			},
			2000);
	}

	internal static byte[] Carrier (string extension, byte[] tag) => extension switch {
		".ape" => [.. TestBuilders.MonkeysAudio.CreateMinimal (), .. tag],
		".wv" => [.. TestBuilders.WavPack.CreateMinimal (), .. tag],
		".aac" => [.. TagLibSharp2.Tests.Aac.AacTestBuilder.Adts (8), .. tag],
		_ => [.. TestBuilders.Musepack.CreateMinimal (), .. tag],
	};

	/// <summary>An APEv2 tag holding text items "Key=value", in this order, with or without a header.</summary>
	internal static byte[] Tag (bool header, string[] items) =>
		Tag (header, [.. items.Select (item => (item[..item.IndexOf ('=')], 0u, Encoding.UTF8.GetBytes (item[(item.IndexOf ('=') + 1)..])))]);

	/// <summary>An APEv2 tag holding these items (key, item flags, value), in this order, with or without a header.</summary>
	static byte[] Tag (bool header, (string Key, uint Flags, byte[] Value)[] items)
	{
		var body = new List<byte> ();
		foreach (var (key, itemFlags, value) in items) {
			var field = new byte[8];
			BinaryPrimitives.WriteInt32LittleEndian (field, value.Length);
			BinaryPrimitives.WriteUInt32LittleEndian (field.AsSpan (4), itemFlags);
			body.AddRange (field);
			body.AddRange (Encoding.ASCII.GetBytes (key));
			body.Add (0);
			body.AddRange (value);
		}

		var tagSize = (uint)(body.Count + 32);
		var result = new List<byte> ();
		if (header)
			result.AddRange (Frame (tagSize, (uint)items.Length, isHeader: true));
		result.AddRange (body);
		result.AddRange (Frame (tagSize, (uint)items.Length, isHeader: false));
		return [.. result];

		byte[] Frame (uint size, uint count, bool isHeader)
		{
			var frame = new byte[32];
			"APETAGEX"u8.CopyTo (frame);
			BinaryPrimitives.WriteUInt32LittleEndian (frame.AsSpan (8), 2000);
			BinaryPrimitives.WriteUInt32LittleEndian (frame.AsSpan (12), size);
			BinaryPrimitives.WriteUInt32LittleEndian (frame.AsSpan (16), count);
			var flags = (header ? 0x80000000u : 0) | (isHeader ? 0x20000000u : 0);
			BinaryPrimitives.WriteUInt32LittleEndian (frame.AsSpan (20), flags);
			return frame;
		}
	}

	/// <summary>The items of a rendered tag as "Key=value", in the order they are stored.</summary>
	static string[] Keys (byte[] tag)
	{
		var start = tag.AsSpan (0, 8).SequenceEqual ("APETAGEX"u8) ? 32 : 0;
		var end = tag.Length - 32;
		var rows = new List<string> ();
		for (var pos = start; pos < end;) {
			var size = BinaryPrimitives.ReadInt32LittleEndian (tag.AsSpan (pos));
			var keyEnd = Array.IndexOf (tag, (byte)0, pos + 8);
			var key = Encoding.ASCII.GetString (tag, pos + 8, keyEnd - pos - 8);
			var flags = BinaryPrimitives.ReadUInt32LittleEndian (tag.AsSpan (pos + 4));
			var value = (flags & 6) == 2 ? "<binary>" : Encoding.UTF8.GetString (tag, keyEnd + 1, size);
			rows.Add (key + "=" + value);
			pos = keyEnd + 1 + size;
		}

		return [.. rows];
	}
}
