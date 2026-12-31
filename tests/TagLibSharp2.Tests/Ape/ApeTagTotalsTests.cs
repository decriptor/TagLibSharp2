// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Aac;
using TagLibSharp2.Ape;
using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Mp4;
using TagLibSharp2.Musepack;
using TagLibSharp2.Tests.Aac;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.Tests.Kit;
using TagLibSharp2.Tests.Kit.Contracts;
using TagLibSharp2.WavPack;
using TagLibSharp2.Xiph;

namespace TagLibSharp2.Tests.Ape;

/// <summary>
/// Track and disc totals without a number in APEv2 (#301). The keys are those of MusicBrainz Picard's tag mapping
/// (https://picard-docs.musicbrainz.org/en/v3.0/appendices/tag_mapping.html): "Track" and "Disc" for number and total.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Ape")]
public sealed class ApeTagTotalsTests
{
	public sealed record Part (string Key, Func<Tag, uint?> Number, Func<Tag, uint?> Total, Action<Tag, uint?> SetNumber, Action<Tag, uint?> SetTotal)
	{
		public override string ToString () => Key;
	}

	static readonly Part[] Parts = [
		new ("Track", t => t.Track, t => t.TotalTracks, (t, v) => t.Track = v, (t, v) => t.TotalTracks = v),
		new ("Disc", t => t.DiscNumber, t => t.TotalDiscs, (t, v) => t.DiscNumber = v, (t, v) => t.TotalDiscs = v),
	];

	/// <summary>A number and total as a tag reports them.</summary>
	public sealed record Read (uint? Number, uint? Total);

	/// <summary>The item text an edit leaves (null: no item) and what it reads as.</summary>
	public sealed record After (string? Text, uint? Number, uint? Total);

	/// <summary>A stored item, what it reads as, and what each edit leaves.</summary>
	/// <remarks><c>WriteBack</c> is null when setting both parts to what they read leaves the bytes as they were.</remarks>
	public sealed record Stored (string? Text, Read Read, After Number7, After Total9, After NoNumber, After NoTotal, Read? Id3, Read Vorbis, Read Mp4, After? WriteBack, bool AnyNumberInMp4)
	{
		public override string ToString () => Text is null ? "no item" : "[" + Text.Replace ("\0", "\\0", StringComparison.Ordinal) + "]";
	}

	static readonly Read None = new (null, null);
	static readonly After Gone = new (null, null, null);

	static Stored Row (string? text, Read read, After number7, After total9, After noNumber, After noTotal, Read? mp4 = null, After? writeBack = null, bool loneTotal = false) =>
		new (text, read, number7, total9, noNumber, noTotal, loneTotal ? null : read, read, mp4 ?? read, writeBack, loneTotal);

	// Id3 null: the copy into ID3v2 is LoneTotal_CopiedIntoId3v2_StaysALoneTotal (#370). Mp4 number null beside a total
	// with no number is not asserted (AnyNumber): the number Mp4Tag reports there is its own rule, not this branch's.
	// Mp4 reads a number of 0 as no number, since 0 is how its items store a total alone (#384).
	// A part that reads as no number writes back as null, which removes its text.
	static readonly Stored[] Table = [
		Row (null, None, new ("7", 7, null), new ("/9", null, 9), Gone, Gone),
		Row ("", None, new ("7", 7, null), new ("/9", null, 9), new ("", null, null), new ("", null, null)),
		Row ("5", new (5, null), new ("7", 7, null), new ("5/9", 5, 9), Gone, new ("5", 5, null)),
		Row ("5/12", new (5, 12), new ("7/12", 7, 12), new ("5/9", 5, 9), new ("/12", null, 12), new ("5", 5, null)),
		Row ("0/12", new (0, 12), new ("7/12", 7, 12), new ("0/9", 0, 9), new ("/12", null, 12), new ("0", 0, null), mp4: new (null, 12)),
		Row ("/12", new (null, 12), new ("7/12", 7, 12), new ("/9", null, 9), new ("/12", null, 12), Gone,
			loneTotal: true),
		Row ("0", new (0, null), new ("7", 7, null), new ("0/9", 0, 9), Gone, new ("0", 0, null), mp4: None),
		Row ("0/0", new (0, 0), new ("7/0", 7, 0), new ("0/9", 0, 9), new ("/0", null, 0), new ("0", 0, null), mp4: None),
		Row ("A1", None, new ("7", 7, null), new ("A1/9", null, 9), Gone, new ("A1", null, null), writeBack: Gone),
		Row ("A1/12", new (null, 12), new ("7/12", 7, 12), new ("A1/9", null, 9), new ("/12", null, 12), new ("A1", null, null),
			loneTotal: true, writeBack: new ("/12", null, 12)),
		Row ("5/x", new (5, null), new ("7/x", 7, null), new ("5/9", 5, 9), new ("/x", null, null), new ("5", 5, null), writeBack: new ("5", 5, null)),
		Row ("05/012", new (5, 12), new ("7/012", 7, 12), new ("05/9", 5, 9), new ("/012", null, 12), new ("05", 5, null)),
	];

	public enum Change { WriteBack, Number7, Total9, NoNumber, NoTotal, Clear, CopyToId3v2, CopyToVorbis, CopyToMp4 }

	public static IEnumerable<object[]> Matrix =>
		from part in Parts
		from stored in Table
		from change in Enum.GetValues<Change> ()
		where change != Change.CopyToId3v2 || stored.Id3 is not null
		select new object[] { part, stored, change };

	// The item under an upper-case key, so a rewrite under this library's key would change the bytes.
	static ApeTag With (string key, string? item)
	{
		var tag = new ApeTag ();
		if (item is not null)
			tag.SetValue (key.ToUpperInvariant (), item);
		return tag;
	}

	static Read ReadOf (Part part, Tag tag) => new (part.Number (tag), part.Total (tag));

	[TestMethod]
	[DynamicData (nameof (Matrix))]
	public void NumberAndTotal (Part part, Stored stored, Change change)
	{
		var tag = With (part.Key, stored.Text);
		var before = tag.Render ().ToArray ();
		Assert.AreEqual (stored.Read, ReadOf (part, tag), "read");

		switch (change) {
			case Change.WriteBack:
				part.SetNumber (tag, part.Number (tag));
				part.SetTotal (tag, part.Total (tag));
				if (stored.WriteBack is { } written)
					Assert.AreEqual (written.Text, tag.GetValue (part.Key), "item");
				else
					CollectionAssert.AreEqual (before, tag.Render ().ToArray (), "a write-back changed the tag");
				break;
			case Change.Number7:
				Edit (part.SetNumber, 7, stored.Number7);
				break;
			case Change.Total9:
				Edit (part.SetTotal, 9, stored.Total9);
				break;
			case Change.NoNumber:
				Edit (part.SetNumber, null, stored.NoNumber);
				break;
			case Change.NoTotal:
				Edit (part.SetTotal, null, stored.NoTotal);
				break;
			case Change.Clear:
				tag.Clear ();
				Assert.AreEqual (None, ReadOf (part, tag));
				Assert.AreEqual (0, tag.ItemCount);
				break;
			case Change.CopyToId3v2:
				Copy (new Id3v2Tag (), stored.Id3!);
				break;
			case Change.CopyToVorbis:
				Copy (new VorbisComment (), stored.Vorbis);
				break;
			default:
				Copy (new Mp4Tag (), stored.Mp4);
				break;
		}

		void Edit (Action<Tag, uint?> set, uint? value, After after)
		{
			set (tag, value);

			Assert.AreEqual (after.Text, tag.GetValue (part.Key), "item");
			Assert.AreEqual (new Read (after.Number, after.Total), ReadOf (part, tag), "read back");
			if (after.Text == stored.Text)
				CollectionAssert.AreEqual (before, tag.Render ().ToArray (), "an unchanged item changed its bytes");
		}

		void Copy (Tag target, Read expected)
		{
			tag.CopyTo (target);

			if (target is Mp4Tag && stored.AnyNumberInMp4)
				Assert.AreEqual (expected.Total, part.Total (target));
			else
				Assert.AreEqual (expected, ReadOf (part, target));
		}
	}

	/// <summary>
	/// The value bytes of a stored item, one character a byte (null: no item), and the value bytes each operation
	/// leaves: <see cref="Same"/> when the item stays byte for byte, key and flags too; null when no item is left; any
	/// other text is the whole value of a text item under the key "Track" or "Disc".
	/// </summary>
	public sealed record Split (string? Value, string? Number7, string? Total13, string? NoNumber, string? NoTotal, string? WriteNumber, string? WriteTotal, string? WriteBoth, string? Both)
	{
		public override string ToString () => Value is null ? "none" : Convert.ToHexString (Latin1.GetBytes (Value)) + ".";
	}

	static readonly System.Text.Encoding Latin1 = System.Text.Encoding.Latin1;

	const string Same = "(same)";

	// A row whose parts both read as what they hold or hold nothing: writing back what was read changes nothing.
	static Split Kept (string? value, string? number7, string? total13, string? noNumber, string? noTotal, string? both) =>
		new (value, number7, total13, noNumber, noTotal, Same, Same, Same, both);

	// UTF-8 of full-width "3" and "12" and of Arabic-Indic "3", one character a byte: digits that are no number here.
	const string Wide3 = "\u00EF\u00BC\u0093";
	const string Wide12 = "\u00EF\u00BC\u0091\u00EF\u00BC\u0092";
	const string Arabic3 = "\u00D9\u00A3";

	// The rule at ApeTag.NumberAndTotal for a text item, with or without the read-only flag. The part an operation does
	// not name keeps its bytes, whatever they are: no number, no UTF-8, padded, empty. So do the values behind the first,
	// unless nothing is left of the first, when the item goes. A part whose text is no number reads as null, and null,
	// written back or not, removes its text.
	static readonly Split[] TextItems = [
		Kept (null, "7", "/13", Same, Same, "7/13"),
		Kept ("3", "7", "3/13", null, Same, "7/13"),
		Kept ("03", "7", "03/13", null, Same, "7/13"),
		Kept (" 3", "7", " 3/13", null, Same, "7/13"),
		Kept ("+3", "7", "+3/13", null, Same, "7/13"),
		Kept ("3/12", "7/12", "3/13", "/12", "3", "7/13"),
		Kept ("/12", "7/12", "/13", Same, null, "7/13"),
		Kept ("3/", "7/", "3/13", null, Same, "7/13"),
		Kept ("/", "7/", "/13", Same, Same, "7/13"),
		Kept ("0/0", "7/0", "0/13", "/0", "0", "7/13"),
		Kept ("-0/+12", "7/+12", "-0/13", "/+12", "-0", "7/13"),
		Kept ("4294967295/4294967295", "7/4294967295", "4294967295/13", "/4294967295", "4294967295", "7/13"),
		Kept (" 3 /\t12 ", "7/\t12 ", " 3 /13", "/\t12 ", " 3 ", "7/13"),
		Kept ("", "7", "/13", Same, Same, "7/13"),
		Kept ("\0", "7", "/13", Same, Same, "7/13"),
		// Everything behind the first '/' is the total, so a second '/' makes it no number.
		new ("3/12/9", "7/12/9", "3/13", "/12/9", "3", Same, "3", "3", "7/13"),
		new ("A", "7", "A/13", null, Same, null, Same, null, "7/13"),
		new ("A/12", "7/12", "A/13", "/12", "A", "/12", Same, "/12", "7/13"),
		new ("3/B", "7/B", "3/13", "/B", "3", Same, "3", "3", "7/13"),
		new ("A/B", "7/B", "A/13", "/B", "A", "/B", "A", null, "7/13"),
		new ("A/", "7/", "A/13", null, Same, null, Same, null, "7/13"),
		new ("4294967296/12", "7/12", "4294967296/13", "/12", "4294967296", "/12", Same, "/12", "7/13"),
		new ("3/4294967296", "7/4294967296", "3/13", "/4294967296", "3", Same, "3", "3", "7/13"),
		new ("-1/12", "7/12", "-1/13", "/12", "-1", "/12", Same, "/12", "7/13"),
		new ("3.0/1,2", "7/1,2", "3.0/13", "/1,2", "3.0", "/1,2", "3.0", null, "7/13"),
		new (Wide3 + "/" + Wide12, "7/" + Wide12, Wide3 + "/13", "/" + Wide12, Wide3, "/" + Wide12, Wide3, null, "7/13"),
		new (Arabic3, "7", Arabic3 + "/13", null, Same, null, Same, null, "7/13"),
		// Bytes that are no UTF-8: E9 2F 31 32, 33 2F E9, FF FE, C3 2F C3 28.
		new ("\u00E9/12", "7/12", "\u00E9/13", "/12", "\u00E9", "/12", Same, "/12", "7/13"),
		new ("3/\u00E9", "7/\u00E9", "3/13", "/\u00E9", "3", Same, "3", "3", "7/13"),
		new ("\u00FF\u00FE", "7", "\u00FF\u00FE/13", null, Same, null, Same, null, "7/13"),
		new ("\u00C3/\u00C3(", "7/\u00C3(", "\u00C3/13", "/\u00C3(", "\u00C3", "/\u00C3(", "\u00C3", null, "7/13"),
		// A second value, and a third, behind a zero byte: kept, and a '/' in one is no separator of the first.
		Kept ("3/12\0 5/12", "7/12\0 5/12", "3/13\0 5/12", "/12\0 5/12", "3\0 5/12", "7/13\0 5/12"),
		Kept ("3/12\0\u00E9/9", "7/12\0\u00E9/9", "3/13\0\u00E9/9", "/12\0\u00E9/9", "3\0\u00E9/9", "7/13\0\u00E9/9"),
		Kept ("3\0" + "9/12", "7\0" + "9/12", "3/13\0" + "9/12", null, Same, "7/13\0" + "9/12"),
		Kept ("3\0x\0/y", "7\0x\0/y", "3/13\0x\0/y", null, Same, "7/13\0x\0/y"),
		Kept ("/12\0" + "5", "7/12\0" + "5", "/13\0" + "5", Same, null, "7/13\0" + "5"),
		Kept ("\0" + "3/12\0", "\0" + "7/12\0", "\0" + "3/13\0", "\0/12\0", "\0" + "3\0", "\0" + "7/13\0"),
		Kept ("\0\0" + "3\0\0" + "5/12", "\0\0" + "7\0\0" + "5/12", "\0\0" + "3/13\0\0" + "5/12", null, Same, "\0\0" + "7/13\0\0" + "5/12"),
		new ("A/12\0" + "5/9", "7/12\0" + "5/9", "A/13\0" + "5/9", "/12\0" + "5/9", "A\0" + "5/9", "/12\0" + "5/9", Same, "/12\0" + "5/9", "7/13\0" + "5/9"),
	];

	// An external locator is read as text is, and what leaves a text item alone leaves it alone. Anything else replaces
	// it with a text item of the part set and, of the locator, the other part when it reads as a number: nothing else of
	// its first value, and no other value.
	static readonly Split[] LocatorItems = [
		Kept ("3", "7", "3/13", null, Same, "7/13"),
		Kept (" 3", "7", " 3/13", null, Same, "7/13"),
		Kept ("03/012", "7/012", "03/13", "/012", "03", "7/13"),
		Kept ("/12", "7/12", "/13", Same, null, "7/13"),
		Kept ("", "7", "/13", Same, Same, "7/13"),
		Kept ("3/12\0u/9", "7/12", "3/13", "/12", "3", "7/13"),
		Kept ("5\0B/12", "7", "5/13", null, Same, "7/13"),
		Kept ("\0" + "3/12", "7/12", "3/13", "/12", "3", "7/13"),
		new ("3/\u00E9", "7", "3/13", null, "3", Same, "3", "3", "7/13"),
		new ("\u00E9/12", "7/12", "/13", "/12", null, "/12", Same, "/12", "7/13"),
		new ("\u00E9", "7", "/13", null, Same, null, Same, null, "7/13"),
		new ("5/a/b", "7", "5/13", null, "5", Same, "5", "5", "7/13"),
		new ("https:/12", "7/12", "/13", "/12", null, "/12", Same, "/12", "7/13"),
		new ("https://example.com/track", "7", "/13", null, null, null, null, null, "7/13"),
	];

	// A binary item, and one of the reserved type, has no parts: it reads as nothing, null removes it, and a number set
	// replaces it.
	static readonly Split[] BinaryItems = [
		new ("3/12", "7", "/13", null, null, null, null, null, "7/13"),
		new ("\0\u0001", "7", "/13", null, null, null, null, null, "7/13"),
		new ("", "7", "/13", null, null, null, null, null, "7/13"),
	];

	// What the first value of a text or locator item reads as, for every value the tables store or leave. Stated here,
	// not derived: a number is optional white space, an optional sign, ASCII digits and optional white space, up to
	// 4294967295.
	static readonly Dictionary<string, Read> Reads = new () {
		[""] = None,
		["\0"] = None,
		["/"] = None,
		["A"] = None,
		["A/"] = None,
		["A/B"] = None,
		["/B"] = None,
		["3"] = new (3, null),
		["03"] = new (3, null),
		[" 3"] = new (3, null),
		["+3"] = new (3, null),
		[" 3 "] = new (3, null),
		["-0"] = new (0, null),
		["0"] = new (0, null),
		["5"] = new (5, null),
		["7"] = new (7, null),
		["-1"] = None,
		["3.0"] = None,
		["4294967295"] = new (4294967295, null),
		["4294967296"] = None,
		[Wide3] = None,
		[Arabic3] = None,
		["\u00E9"] = None,
		["\u00FF\u00FE"] = None,
		["\u00C3"] = None,
		["3/"] = new (3, null),
		["7/"] = new (7, null),
		["3/12"] = new (3, 12),
		["7/12"] = new (7, 12),
		["3/13"] = new (3, 13),
		["7/13"] = new (7, 13),
		["/12"] = new (null, 12),
		["/13"] = new (null, 13),
		["/0"] = new (null, 0),
		["/012"] = new (null, 12),
		["03/13"] = new (3, 13),
		[" 3/13"] = new (3, 13),
		["+3/13"] = new (3, 13),
		["5/13"] = new (5, 13),
		["0/0"] = new (0, 0),
		["7/0"] = new (7, 0),
		["0/13"] = new (0, 13),
		["-0/+12"] = new (0, 12),
		["7/+12"] = new (7, 12),
		["-0/13"] = new (0, 13),
		["/+12"] = new (null, 12),
		["4294967295/4294967295"] = new (4294967295, 4294967295),
		["7/4294967295"] = new (7, 4294967295),
		["4294967295/13"] = new (4294967295, 13),
		["/4294967295"] = new (null, 4294967295),
		[" 3 /\t12 "] = new (3, 12),
		["7/\t12 "] = new (7, 12),
		[" 3 /13"] = new (3, 13),
		["/\t12 "] = new (null, 12),
		["3/12/9"] = new (3, null),
		["7/12/9"] = new (7, null),
		["/12/9"] = None,
		["A/13"] = new (null, 13),
		["A/12"] = new (null, 12),
		["3/B"] = new (3, null),
		["7/B"] = new (7, null),
		["4294967296/12"] = new (null, 12),
		["4294967296/13"] = new (null, 13),
		["3/4294967296"] = new (3, null),
		["7/4294967296"] = new (7, null),
		["/4294967296"] = None,
		["-1/12"] = new (null, 12),
		["-1/13"] = new (null, 13),
		["3.0/1,2"] = None,
		["7/1,2"] = new (7, null),
		["3.0/13"] = new (null, 13),
		["/1,2"] = None,
		[Wide3 + "/" + Wide12] = None,
		["7/" + Wide12] = new (7, null),
		[Wide3 + "/13"] = new (null, 13),
		["/" + Wide12] = None,
		[Arabic3 + "/13"] = new (null, 13),
		["\u00E9/12"] = new (null, 12),
		["\u00E9/13"] = new (null, 13),
		["3/\u00E9"] = new (3, null),
		["7/\u00E9"] = new (7, null),
		["/\u00E9"] = None,
		["\u00FF\u00FE/13"] = new (null, 13),
		["\u00C3/\u00C3("] = None,
		["7/\u00C3("] = new (7, null),
		["\u00C3/13"] = new (null, 13),
		["/\u00C3("] = None,
		["3/12\0 5/12"] = new (3, 12),
		["7/12\0 5/12"] = new (7, 12),
		["3/13\0 5/12"] = new (3, 13),
		["/12\0 5/12"] = new (null, 12),
		["3\0 5/12"] = new (3, null),
		["7/13\0 5/12"] = new (7, 13),
		["3/12\0\u00E9/9"] = new (3, 12),
		["7/12\0\u00E9/9"] = new (7, 12),
		["3/13\0\u00E9/9"] = new (3, 13),
		["/12\0\u00E9/9"] = new (null, 12),
		["3\0\u00E9/9"] = new (3, null),
		["7/13\0\u00E9/9"] = new (7, 13),
		["3\0" + "9/12"] = new (3, null),
		["7\0" + "9/12"] = new (7, null),
		["3/13\0" + "9/12"] = new (3, 13),
		["7/13\0" + "9/12"] = new (7, 13),
		["3\0x\0/y"] = new (3, null),
		["7\0x\0/y"] = new (7, null),
		["3/13\0x\0/y"] = new (3, 13),
		["7/13\0x\0/y"] = new (7, 13),
		["/12\0" + "5"] = new (null, 12),
		["7/12\0" + "5"] = new (7, 12),
		["/13\0" + "5"] = new (null, 13),
		["7/13\0" + "5"] = new (7, 13),
		["\0" + "3/12\0"] = new (3, 12),
		["\0" + "7/12\0"] = new (7, 12),
		["\0" + "3/13\0"] = new (3, 13),
		["\0/12\0"] = new (null, 12),
		["\0" + "3\0"] = new (3, null),
		["\0" + "7/13\0"] = new (7, 13),
		["\0\0" + "3\0\0" + "5/12"] = new (3, null),
		["\0\0" + "7\0\0" + "5/12"] = new (7, null),
		["\0\0" + "3/13\0\0" + "5/12"] = new (3, 13),
		["\0\0" + "7/13\0\0" + "5/12"] = new (7, 13),
		["A/12\0" + "5/9"] = new (null, 12),
		["7/12\0" + "5/9"] = new (7, 12),
		["A/13\0" + "5/9"] = new (null, 13),
		["/12\0" + "5/9"] = new (null, 12),
		["A\0" + "5/9"] = None,
		["7/13\0" + "5/9"] = new (7, 13),
		["03/012"] = new (3, 12),
		["7/012"] = new (7, 12),
		["3/12\0u/9"] = new (3, 12),
		["5\0B/12"] = new (5, null),
		["5/a/b"] = new (5, null),
		["\0" + "3/12"] = new (3, 12),
		["https:/12"] = new (null, 12),
		["https://example.com/track"] = None,
	};

	public enum Operation { Number7, Total13, NoNumber, NoTotal, WriteNumber, WriteTotal, WriteBoth, Both, Clear }

	// APEv2 item flags (wiki.hydrogenaudio.org, "Ape Tags Flags"): bit 0 is read-only, and bits 2 and 1 are the type,
	// 0 text, 1 binary, 2 an external locator, 3 reserved.
	const uint Text = 0, ReadOnlyText = 1, Binary = 2, Locator = 4, Reserved = 6;

	static readonly (uint Flags, Split[] Items)[] Kinds = [
		(Text, TextItems), (ReadOnlyText, TextItems), (Locator, LocatorItems), (Binary, BinaryItems), (Reserved, BinaryItems)];

	public static IEnumerable<object[]> SplitRows =>
		from part in Parts
		from kind in Kinds
		from item in kind.Items
		where item.Value is not null || kind.Flags == Text
		from operation in Enum.GetValues<Operation> ()
		select new object[] { part, kind.Flags, item, operation };

	// The tag of one item, under its key in upper case, so that a rewrite under this library's key changes the bytes of
	// an item meant to be left alone. No item: a tag with none.
	static ApeTag Holding (string key, uint flags, string? value) =>
		value is null
			? new ApeTag ()
			: ApeTag.Parse (TestBuilders.Ape.CreateItemTag (header: false, [(key.ToUpperInvariant (), flags, Latin1.GetBytes (value))])).Tag!;

	// The bytes of the items a tag renders, between its header, when it has one, and its footer.
	static byte[] ItemBytes (ApeTag tag)
	{
		if (tag.ItemCount == 0)
			return [];

		var rendered = tag.Render ().ToArray ();
		var items = rendered.AsSpan (0, rendered.Length - 32);
		// A header is the tag's first 32 bytes, and no item begins with its preamble: an item begins with its value size.
		return (items.StartsWith ("APETAGEX"u8) ? items[32..] : items).ToArray ();
	}

	[TestMethod]
	[DynamicData (nameof (SplitRows))]
	public void EveryOperation_OnEveryStoredForm_LeavesTheItemBytesAndReadsTheRuleGives (Part part, uint flags, Split item, Operation operation)
	{
		var tag = Holding (part.Key, flags, item.Value);
		var stored = ItemBytes (tag);
		var isBinary = flags is Binary or Reserved;
		var storedRead = item.Value is null || isBinary ? None : Reads[item.Value];
		Assert.AreEqual (storedRead, ReadOf (part, tag), "the stored item reads");

		string? expected;
		switch (operation) {
			case Operation.Number7:
				part.SetNumber (tag, 7);
				expected = item.Number7;
				break;
			case Operation.Total13:
				part.SetTotal (tag, 13);
				expected = item.Total13;
				break;
			case Operation.NoNumber:
				part.SetNumber (tag, null);
				expected = item.NoNumber;
				break;
			case Operation.NoTotal:
				part.SetTotal (tag, null);
				expected = item.NoTotal;
				break;
			case Operation.WriteNumber:
				part.SetNumber (tag, part.Number (tag));
				expected = item.WriteNumber;
				break;
			case Operation.WriteTotal:
				part.SetTotal (tag, part.Total (tag));
				expected = item.WriteTotal;
				break;
			case Operation.WriteBoth:
				part.SetNumber (tag, part.Number (tag));
				part.SetTotal (tag, part.Total (tag));
				expected = item.WriteBoth;
				break;
			case Operation.Both:
				part.SetNumber (tag, 7);
				part.SetTotal (tag, 13);
				expected = item.Both;
				// The other order leaves the same bytes.
				var other = Holding (part.Key, flags, item.Value);
				part.SetTotal (other, 13);
				part.SetNumber (other, 7);
				Assert.AreEqual (Convert.ToHexString (ItemBytes (tag)), Convert.ToHexString (ItemBytes (other)), "total first, then number");
				break;
			default:
				tag.Clear ();
				expected = null;
				break;
		}

		var after = ItemBytes (tag);
		var wanted = expected switch {
			null => [],
			Same => stored,
			_ => TestBuilders.Ape.CreateItem (part.Key, Text, Latin1.GetBytes (expected)),
		};
		Assert.AreEqual (Convert.ToHexString (wanted), Convert.ToHexString (after), "the item bytes");
		Assert.AreEqual (expected is null || (expected == Same && item.Value is null) ? 0 : 1, tag.ItemCount, "items");

		var read = expected switch {
			null => None,
			Same => storedRead,
			_ => Reads[expected],
		};
		Assert.AreEqual (read, ReadOf (part, tag), "the item left reads");
	}

	// The matrix cannot shrink unseen, and every stored form and every value an operation leaves has its stated read.
	[TestMethod]
	public void Matrix_HoldsEveryStoredFormAndOperation ()
	{
		Assert.HasCount (9, Enum.GetValues<Operation> ());
		Assert.HasCount (39, TextItems);
		Assert.HasCount (14, LocatorItems);
		Assert.HasCount (3, BinaryItems);
		// Two pairs of members, nine operations, and the stored forms: text with and without the read-only flag (no
		// item once), locators, and binary and reserved items.
		Assert.AreEqual (2 * 9 * (39 + 38 + 14 + 3 + 3), SplitRows.Count ());

		foreach (var kind in Kinds) {
			foreach (var item in kind.Items) {
				// A binary item's bytes are not read as text.
				var stored = kind.Flags is Binary or Reserved ? null : item.Value;
				string?[] values = [stored, item.Number7, item.Total13, item.NoNumber, item.NoTotal, item.WriteNumber, item.WriteTotal, item.WriteBoth, item.Both];
				foreach (var value in values) {
					if (value is not null && value != Same)
						Assert.IsTrue (Reads.ContainsKey (value), $"no read is stated for {Convert.ToHexString (Latin1.GetBytes (value))}");
				}
			}
		}
	}

	static readonly string[] Cultures = ["", "tr-TR", "ar-SA", "fa-IR", "de-DE"];

	public static IEnumerable<object[]> CultureRows =>
		from part in Parts
		from culture in Cultures
		select new object[] { part, culture };

	// A number is read and written the same under every culture: ASCII digits, "+" and "-", no group separator.
	[TestMethod]
	[DynamicData (nameof (CultureRows))]
	public void NumberAndTotal_AreReadAndWrittenTheSameUnderEveryCulture (Part part, string culture)
	{
		var before = System.Globalization.CultureInfo.CurrentCulture;
		System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo (culture);
		try {
			var tag = new ApeTag ();
			part.SetNumber (tag, 1234567);
			part.SetTotal (tag, uint.MaxValue);
			Assert.AreEqual (
				Convert.ToHexString (TestBuilders.Ape.CreateItem (part.Key, Text, "1234567/4294967295"u8.ToArray ())),
				Convert.ToHexString (ItemBytes (tag)));
			Assert.AreEqual (new Read (1234567, uint.MaxValue), ReadOf (part, tag));

			part.SetNumber (tag, 0);
			Assert.AreEqual ("0/4294967295", tag.GetValue (part.Key));

			foreach (var (text, read) in new (string, Read)[] {
				("+3/-0", new (3, 0)), (" 3 /\t12 ", new (3, 12)), ("1,234/1.5", None), ("3/" + "\u0663", new (3, null)), ("\uFF13/12", new (null, 12)),
			})
				Assert.AreEqual (read, ReadOf (part, With (part.Key, text)), text);
		} finally {
			System.Globalization.CultureInfo.CurrentCulture = before;
		}
	}

	sealed record Carrier (string Extension, Type Type, Func<byte[]> Audio, Func<IMediaFile, ApeTag?> Tag);

	static readonly Dictionary<string, Carrier> Carriers = new () {
		["ape"] = new (".ape", typeof (MonkeysAudioFile), () => TestBuilders.MonkeysAudio.CreateMinimal (), f => ((MonkeysAudioFile)f).ApeTag),
		["wv"] = new (".wv", typeof (WavPackFile), () => TestBuilders.WavPack.CreateMinimal (), f => ((WavPackFile)f).ApeTag),
		["mpc"] = new (".mpc", typeof (MusepackFile), () => TestBuilders.Musepack.CreateMinimal (), f => ((MusepackFile)f).ApeTag),
		["aac"] = new (".aac", typeof (AacFile), () => AacTestBuilder.Adts (8), f => ((AacFile)f).ApeTag),
	};

	/// <summary>
	/// A file's "Track" or "Disc" item (null: none), what is done to it, the item the saved file holds (null: none;
	/// <see cref="Same"/>: the file byte for byte) and what a read of the saved file gives.
	/// </summary>
	sealed record FileCase (string? Stored, Action<Part, Tag> Edit, string? Saved, Read Read);

	static readonly Dictionary<string, FileCase> FileCases = new () {
		["a lone total"] = new (null, (p, t) => p.SetTotal (t, 12), "/12", new (null, 12)),
		["a lone number"] = new (null, (p, t) => p.SetNumber (t, 3), "3", new (3, null)),
		["number and total"] = new (null, (p, t) => { p.SetNumber (t, 3); p.SetTotal (t, 12); }, "3/12", new (3, 12)),
		["total, then number"] = new (null, (p, t) => { p.SetTotal (t, 12); p.SetNumber (t, 3); }, "3/12", new (3, 12)),
		["the number cleared"] = new ("3/12", (p, t) => p.SetNumber (t, null), "/12", new (null, 12)),
		["the total cleared"] = new ("3/12", (p, t) => p.SetTotal (t, null), "3", new (3, null)),
		["a lone total cleared"] = new ("/12", (p, t) => p.SetTotal (t, null), null, None),
		["a total set beside bytes that are no UTF-8, and a second value"] = new ("\u00E9/12\0x", (p, t) => p.SetTotal (t, 13), "\u00E9/13\0x", new (null, 13)),
		["a number set beside a total that is no number"] = new ("3/\u00E9", (p, t) => p.SetNumber (t, 7), "7/\u00E9", new (7, null)),
		["both written back"] = new ("03/012", (p, t) => { p.SetNumber (t, p.Number (t)); p.SetTotal (t, p.Total (t)); }, Same, new (3, 12)),
		["a lone total written back"] = new ("/12", (p, t) => { p.SetNumber (t, p.Number (t)); p.SetTotal (t, p.Total (t)); }, Same, new (null, 12)),
	};

	public enum Through { ApeTag, View }

	public static IEnumerable<object[]> FileRows =>
		from carrier in Carriers
		from part in Parts
		from name in FileCases.Keys
		from through in Enum.GetValues<Through> ()
		from save in SaveEntry.All
		where save.IsOn (carrier.Value.Type)
		select new object[] { carrier.Key, part, name, through, save.Name };

	// The file's tag: a header, a title, the item (in upper case, as the split rows hold it) and a footer.
	static byte[] FileTag (string key, string? value) =>
		TestBuilders.Ape.CreateItemTag (header: true, value is null
			? [("Title", Text, "T"u8.ToArray ())]
			: [("Title", Text, "T"u8.ToArray ()), (key, Text, Latin1.GetBytes (value))]);

	/// <summary>
	/// Through files: Monkey's Audio, WavPack, Musepack and raw AAC × each case × the edit made on the APE tag or
	/// through <see cref="IMediaFile.Tag"/> × every save entry after every read that lets it write. The saved file is the
	/// audio and the tag stated, byte for byte, and every read entry reads the number and the total stated, from the APE
	/// tag and through the view.
	/// </summary>
	[TestMethod]
	[DynamicData (nameof (FileRows))]
	public void Save_WritesTheItemStated_AndEveryReadEntryReadsIt (string format, Part part, string name, Through through, string saveName)
	{
		var carrier = Carriers[format];
		var row = FileCases[name];
		var save = SaveEntry.Named (saveName);
		var audio = carrier.Audio ();
		var original = Nesting.Concat (audio, FileTag (part.Key.ToUpperInvariant (), row.Stored));
		var expected = row.Saved == Same ? original : Nesting.Concat (audio, FileTag (part.Key, row.Saved));
		var fixture = new ContractFixture ($"{format}.{part.Key}", carrier.Extension, () => original);
		var reads = ContractRows.ReadsThatWrite (save, carrier.Type);
		Assert.IsNotEmpty (reads, "no read lets this entry write");

		var problems = new List<string> ();
		foreach (var read in reads) {
			try {
				var (file, files) = fixture.Open (read);
				byte[] saved;
				using (file) {
					row.Edit (part, through == Through.View ? file.Tag! : carrier.Tag (file)!);
					var result = save.Save (file, fixture.SourcePath, files)!.Value;
					Assert.IsTrue (result.IsSuccess, result.Error);
					saved = files.ReadAllBytes (save.Destination (fixture.SourcePath));
				}

				Assert.AreEqual (Convert.ToHexString (expected), Convert.ToHexString (saved), "the saved file");
				foreach (var entry in ReadEntry.All) {
					var fresh = new MockFileSystem ();
					var path = "/saved" + carrier.Extension;
					fresh.AddFile (path, saved);
					var (reread, error) = entry.Read (saved, path, fresh, carrier.Type);
					Assert.IsNotNull (reread, $"the saved file does not read on {entry}: {error}");
					using (reread) {
						Assert.AreEqual (row.Read, ReadOf (part, carrier.Tag (reread)!), $"read on {entry}: the APE tag");
						Assert.AreEqual (row.Read, ReadOf (part, reread.Tag!), $"read on {entry}: the view");
					}
				}
			} catch (UnitTestAssertException ex) {
				problems.Add ($"read on {read}: {ex.Message}");
			}
		}

		ContractRows.AssertNone (problems, $"{format}, {part.Key}, {name}, through {through}, saved on {saveName}");
	}

	static readonly string[] LoneTotals = ["/12", "A1/12"];

	public static IEnumerable<object[]> LoneTotalRows =>
		from part in Parts
		from text in LoneTotals
		select new object[] { part, text };

	// A lone total copies as a lone total. Asserted through the members: #370 leaves open what ID3v2 writes for one.
	[ContractTestMethod]
	[DynamicData (nameof (LoneTotalRows))]
	[KnownFailure (370, "*", "*", Why = "ID3v2 invents number 1 for a lone total", Expect = "reads number 1, total 12")]
	public void LoneTotal_CopiedIntoId3v2_StaysALoneTotal (Part part, string text)
	{
		var target = new Id3v2Tag ();

		With (part.Key, text).CopyTo (target);

		var read = ReadOf (part, target);
		if (read != new Read (null, 12))
			Assert.Fail ($"the copy reads number {read.Number?.ToString (System.Globalization.CultureInfo.InvariantCulture) ?? "none"}, total {read.Total?.ToString (System.Globalization.CultureInfo.InvariantCulture) ?? "none"}");
	}

	// What a source holds, as each kind of tag stores it.
	static readonly Read[] Sources = [new (5, 12), new (5, null), new (null, 12), new (0, 12)];

	static readonly (string Name, Func<Tag> New)[] TagKinds = [
		("ape", () => new ApeTag ()),
		("id3v2", () => new Id3v2Tag ()),
		("vorbis", () => new VorbisComment ()),
		("mp4", () => new Mp4Tag ()),
	];

	// The "Track" or "Disc" item an APE target holds before the copy.
	static readonly string?[] Held = [null, "3", "3/9", "/9", "A1/9", "03/09"];

	public static IEnumerable<object?[]> CopyIntoRows =>
		from part in Parts
		from kind in TagKinds
		from source in Sources
		from held in Held
		select new object?[] { part, kind.Name, source, held };

	static Tag SourceOf (Part part, string kind, Read holds)
	{
		var source = TagKinds.First (k => k.Name == kind).New ();
		if (holds.Number is { } number)
			part.SetNumber (source, number);
		if (holds.Total is { } total)
			part.SetTotal (source, total);
		return source;
	}

	// CopyTo copies the values that are not null (Tag.CopyTo): a part the source reads replaces the target's, and a part
	// it does not read leaves the target's as it is. What the source reads is the contract's input, whatever it was
	// handed (#370: ID3v2 reads a number beside a lone total).
	[TestMethod]
	[DynamicData (nameof (CopyIntoRows))]
	public void CopyTo_IntoAnApeTag_ReplacesThePartsTheSourceReads (Part part, string kind, Read holds, string? held)
	{
		var source = SourceOf (part, kind, holds);
		var read = ReadOf (part, source);
		var target = With (part.Key, held);
		var before = ReadOf (part, target);

		source.CopyTo (target);

		Assert.AreEqual (new Read (read.Number ?? before.Number, read.Total ?? before.Total), ReadOf (part, target));
		if (read == None)
			Assert.AreEqual (held, target.GetValue (part.Key), "a source with neither part changed the item");
	}

	public static IEnumerable<object?[]> ViewRows =>
		from part in Parts
		from source in Sources
		from held in Held
		select new object?[] { part, source, held };

	// Raw AAC's view, ID3v2 over APE: a copy into it reaches the APE tag behind the ID3v2 one, part by part.
	[TestMethod]
	[DynamicData (nameof (ViewRows))]
	public void CopyTo_IntoAViewOverId3v2AndApe_ReplacesThePartsTheSourceReadsInTheApeTag (Part part, Read holds, string? held)
	{
		var source = SourceOf (part, "vorbis", holds);
		var ape = With (part.Key, held);
		var before = ReadOf (part, ape);
		var view = new CombinedTag (new Id3v2Tag (), ape);

		source.CopyTo (view);

		Assert.AreEqual (new Read (holds.Number ?? before.Number, holds.Total ?? before.Total), ReadOf (part, ape));
	}

	// Out of an APE tag through the view: the view reads the lone total of the APE tag behind an ID3v2 tag without one.
	[TestMethod]
	[DynamicData (nameof (ViewRows))]
	public void CopyTo_OutOfAViewOverId3v2AndApe_CarriesWhatTheApeTagReads (Part part, Read holds, string? held)
	{
		var ape = (ApeTag)SourceOf (part, "ape", holds);
		var view = new CombinedTag (new Id3v2Tag (), ape);
		var target = new VorbisComment ();
		if (held is not null && ReadOf (part, With (part.Key, held)) is var was) {
			part.SetNumber (target, was.Number);
			part.SetTotal (target, was.Total);
		}

		var before = ReadOf (part, target);
		view.CopyTo (target);

		Assert.AreEqual (holds, ReadOf (part, view), "the view");
		Assert.AreEqual (new Read (holds.Number ?? before.Number, holds.Total ?? before.Total), ReadOf (part, target));
	}

	// A view copied into one of its own tags only adds what that tag does not show (Tag.CopyTo): the APE tag gets the
	// number the ID3v2 tag holds, and the total it already holds keeps its bytes.
	[TestMethod]
	[DynamicData (nameof (PartRows))]
	public void CopyTo_AViewIntoItsOwnApeTag_AddsTheNumberAndLeavesTheTotalItHolds (Part part)
	{
		var id3 = new Id3v2Tag ();
		part.SetNumber (id3, 5);
		var ape = With (part.Key, "/012");
		var view = new CombinedTag (id3, ape);
		Assert.AreEqual (new Read (5, 12), ReadOf (part, view));

		view.CopyTo (ape);

		Assert.AreEqual ("5/012", ape.GetValue (part.Key));
		Assert.AreEqual (new Read (5, null), ReadOf (part, id3));
	}

	// The other way: an APE tag that shows all the view shows is left as it is, byte for byte.
	[TestMethod]
	[DynamicData (nameof (PartRows))]
	public void CopyTo_AViewIntoItsOwnApeTagThatShowsItAll_ChangesNothing (Part part)
	{
		var ape = With (part.Key, "05/012");
		var view = new CombinedTag (new Id3v2Tag (), ape);
		var before = ape.Render ().ToArray ();

		view.CopyTo (ape);

		CollectionAssert.AreEqual (before, ape.Render ().ToArray ());
	}

	// A copy is not a write-back (Tag.IsWriteBack): the number the target already reads is written as its digits, and
	// the other part keeps its bytes.
	[TestMethod]
	[DynamicData (nameof (PartRows))]
	public void CopyTo_OfTheNumberTheTargetReads_WritesItsDigitsAndKeepsTheOtherPart (Part part)
	{
		var source = new VorbisComment ();
		part.SetNumber (source, 3);
		var target = With (part.Key, "03/012");

		source.CopyTo (target);

		Assert.AreEqual ("3/012", target.GetValue (part.Key));
	}

	public static IEnumerable<object[]> PartRows => Parts.Select (part => new object[] { part });
}
