// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Reflection;
using System.Text;
using TagLibSharp2.Ape;
using TagLibSharp2.Asf;
using TagLibSharp2.Core;
using TagLibSharp2.Id3;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Id3.Id3v2.Frames;
using TagLibSharp2.Matroska;
using TagLibSharp2.Mp4;
using TagLibSharp2.Riff;
using TagLibSharp2.Tests.Asf;
using TagLibSharp2.Tests.Kit;
using TagLibSharp2.Xiph;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// The custom field API on every <see cref="Tag"/>: one name, its values, in the format's own storage.
/// </summary>
/// <remarks>
/// Invariant: after <c>SetCustomField (name, values)</c> returns true, <c>GetCustomField (name)</c> on the tag
/// and on the tag parsed from its rendering returns exactly the non-empty values, in order. After it returns
/// false, the tag renders the same bytes as before.
/// </remarks>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Core")]
public class CustomFieldTests
{
	// Each entry: a fresh tag, and a function that renders and reparses it.
	public static IEnumerable<object[]> MultiValueTags => [
		["Vorbis", "MY_FIELD"],
		["Ape", "My Field"],
		["Id3v24", "My Field"],
		["Id3v23", "My Field"],
		["Mp4", "My Field"],
		["Asf", "My/Field"],
		["Matroska", "MY_FIELD"],
	];

	public static IEnumerable<object[]> AllSupportingTags => [
		.. MultiValueTags,
		["RiffInfo", "IXYZ"],
	];

	static Tag Create (string format) => format switch {
		"Vorbis" => new VorbisComment ("test"),
		"Ape" => new ApeTag (),
		"Id3v24" => new Id3v2Tag (Id3v2Version.V24),
		"Id3v23" => new Id3v2Tag (Id3v2Version.V23),
		"Mp4" => new Mp4Tag (),
		"Asf" => new AsfTag (),
		"Matroska" => new MatroskaTag (),
		"RiffInfo" => new RiffInfoTag (),
		_ => throw new ArgumentOutOfRangeException (nameof (format))
	};

	static Tag Reparse (Tag tag) => tag switch {
		VorbisComment v => VorbisComment.Read (v.Render ().Span).Tag!,
		ApeTag a => ApeTag.Parse (a.RenderWithOptions (includeHeader: true).Span).Tag!,
		Id3v2Tag i => Id3v2Tag.Read (i.Render ().Span).Tag!,
		Mp4Tag m => ReparseMp4 (m),
		AsfTag a => ReparseAsf (a),
		MatroskaTag m => ReparseMatroska (m),
		RiffInfoTag r => r.IsEmpty ? new RiffInfoTag () : RiffInfoTag.Parse (r.Render ().Slice (8))!,
		_ => throw new ArgumentOutOfRangeException (nameof (tag))
	};

	static byte[] StoredMp4 (Mp4Tag tag)
	{
		var original = TestBuilders.Mp4.CreateMinimalM4a (Mp4CodecType.Aac);
		var file = Mp4File.Read (original).File!;
		file.Tag = tag;
		return file.Render (original).ToArray ();
	}

	// The bytes a tag is stored as: the tag itself, or a whole file where the tag is spread over one.
	static byte[] Stored (Tag tag) => tag switch {
		VorbisComment v => v.Render ().ToArray (),
		ApeTag a => a.RenderWithOptions (includeHeader: true).ToArray (),
		Id3v2Tag i => i.Render ().ToArray (),
		Mp4Tag m => StoredMp4 (m),
		AsfTag a => StoredAsf (a),
		MatroskaTag m => StoredMatroska (m),
		_ => throw new ArgumentOutOfRangeException (nameof (tag))
	};

	static Mp4Tag ReparseMp4 (Mp4Tag tag)
	{
		var again = Mp4File.Read (StoredMp4 (tag));
		Assert.IsTrue (again.IsSuccess, again.Error);
		// An empty ilst is not written, so the reopened file has no tag.
		return again.File!.Tag ?? new Mp4Tag ();
	}

	static AsfTag ReparseAsf (AsfTag tag)
	{
		var again = AsfFile.Read (StoredAsf (tag));
		Assert.IsTrue (again.IsSuccess, again.Error);
		return again.File!.Tag;
	}

	static byte[] StoredAsf (AsfTag tag)
	{
		// Values 2..n live in the Metadata Library Object, so go through a whole file.
		var original = AsfTestBuilder.CreateMinimalWma ();
		var file = AsfFile.Read (original).File!;
		foreach (var name in new[] { "Title", "Author", "Copyright", "Description", "Rating" })
			file.Tag.SetCustomField (name, [.. tag.GetCustomField (name)]);
		var names = tag.ExtendedContentDescription.Descriptors.Select (d => d.Name)
			.Concat (tag.LibraryRecords?.Select (r => r.Name) ?? [])
			.Distinct (StringComparer.OrdinalIgnoreCase);
		foreach (var name in names)
			file.Tag.SetCustomField (name, [.. tag.GetCustomField (name)]);
		return file.Render (original).ToArray ();
	}

	static byte[] StoredMatroska (MatroskaTag tag)
	{
		// The Tags element is the whole tag. Wrap it in a segment.
		var ebml = Nesting.EbmlElement (0x1A45DFA3, Nesting.EbmlElement (0x4282, "matroska"u8));
		var segment = Nesting.EbmlElement (0x18538067, tag.Render ().ToArray ());
		return [.. ebml, .. segment];
	}

	static MatroskaTag ReparseMatroska (MatroskaTag tag)
	{
		var again = MatroskaFile.Read (StoredMatroska (tag));
		Assert.IsTrue (again.IsSuccess, again.Error);
		return again.File!.Tag;
	}

	[TestMethod]
	[DynamicData (nameof (MultiValueTags))]
	public void SetCustomField_SeveralValues_ReadBackInOrderAfterRender (string format, string name)
	{
		var tag = Create (format);

		Assert.IsTrue (tag.SupportsCustomFields);
		Assert.IsTrue (tag.SetCustomField (name, "one", "two", "three"));

		AssertValues (tag.GetCustomField (name), "one", "two", "three");
		AssertValues (Reparse (tag).GetCustomField (name), "one", "two", "three");

		// And they are stored where the format's specification puts a list, whoever reads it.
		var stored = Stored (tag);
		foreach (var bytes in ThreeValuesAsStored (format))
			Assert.AreEqual (1, Bytes.Count (stored, bytes), $"{format}: {Convert.ToHexString (bytes)} in {Convert.ToHexString (stored)}");
	}

	static byte[] Utf16 (string text) => Encoding.Unicode.GetBytes (text + "\0");

	/// <summary>
	/// The bytes that hold "one", "two" and "three" under each row's name, written out from the format's specification.
	/// </summary>
	/// <remarks>
	/// What other readers show of these bytes, measured on the files this test stores (the ID3v2 tags in front of forty
	/// MPEG frames): ffprobe 9.1 shows "one" alone for ID3v2.3, ID3v2.4, MP4 and ASF; MediaInfo 26.12 shows "one" for
	/// ID3v2.3, ID3v2.4 and ASF and "one / two / three" for MP4 and Matroska; ExifTool 13.71 shows "one" for both ID3v2
	/// versions, "one, two, three" for MP4 and the three values for Matroska. So a second value is a thing of this
	/// library's in ID3v2 and ASF, and of some readers in MP4 and Matroska.
	/// </remarks>
	static byte[][] ThreeValuesAsStored (string format) => format switch {
		// Each comment is a 32-bit little-endian length and "NAME=value", and a name may be used more than once
		// (Ogg Vorbis I, comment header: "field names are not required to be unique").
		"Vorbis" => [[12, 0, 0, 0, .. "MY_FIELD=one"u8, 12, 0, 0, 0, .. "MY_FIELD=two"u8, 14, 0, 0, 0, .. "MY_FIELD=three"u8]],
		// An APEv2 item is its value's size, its flags, the key, a zero byte and the value, and a value that is a
		// list separates its entries with a zero byte (APEv2 specification, the item value).
		"Ape" => [[13, 0, 0, 0, 0, 0, 0, 0, .. "My Field"u8, 0, .. "one\0two\0three"u8]],
		// TXXX is an encoding byte, the description, a terminator and the value (ID3v2.4 frames §4.2.6). The text
		// information frames T000 to TZZZ, "excluding TXXX", hold "multiple strings, stored as a null separated
		// list" (§4.2); this library stores a TXXX value the same way. The frame is its ID, a size of 23, two flag
		// bytes and that body; encoding 3 is UTF-8.
		"Id3v24" => [[.. "TXXX"u8, 0, 0, 0, 23, 0, 0, 3, .. "My Field"u8, 0, .. "one\0two\0three"u8]],
		// ID3v2.3 §4.2.2 has the same frame and no list: what follows the first terminator "should be ignored and
		// not be displayed" (§4.2), so the values after the first are this library's alone. Encoding 0 is ISO-8859-1.
		"Id3v23" => [[.. "TXXX"u8, 0, 0, 0, 23, 0, 0, 0, .. "My Field"u8, 0, .. "one\0two\0three"u8]],
		// An iTunes freeform item ("----") holds a name atom and a data atom for each value: a size, "data", the
		// type 1 for UTF-8, a locale of 0 and the text.
		"Mp4" => [[
			0, 0, 0, 20, .. "name"u8, 0, 0, 0, 0, .. "My Field"u8,
			0, 0, 0, 19, .. "data"u8, 0, 0, 0, 1, 0, 0, 0, 0, .. "one"u8,
			0, 0, 0, 19, .. "data"u8, 0, 0, 0, 1, 0, 0, 0, 0, .. "two"u8,
			0, 0, 0, 21, .. "data"u8, 0, 0, 0, 1, 0, 0, 0, 0, .. "three"u8]],
		// ASF §3.11: an Extended Content Description descriptor is the name's length, the name, the type 0 (a
		// Unicode string), the value's length and the value, the strings UTF-16LE with a terminator. A name has
		// one descriptor, so the other values are Metadata Library records (§4.8): a language index, a stream
		// number, the name's length, the type, a 32-bit data length, the name and the data.
		"Asf" => [
			[18, 0, .. Utf16 ("My/Field"), 0, 0, 8, 0, .. Utf16 ("one")],
			[
				0, 0, 0, 0, 18, 0, 0, 0, 8, 0, 0, 0, .. Utf16 ("My/Field"), .. Utf16 ("two"),
				0, 0, 0, 0, 18, 0, 0, 0, 12, 0, 0, 0, .. Utf16 ("My/Field"), .. Utf16 ("three")],
		],
		// A SimpleTag (0x67C8) holds a TagName (0x45A3) and a TagString (0x4487), each with a one-byte size here,
		// and a Tag holds any number of them (RFC 9559 §5.1.8.1.2).
		"Matroska" => [[
			0x67, 0xC8, 0x91, 0x45, 0xA3, 0x88, .. "MY_FIELD"u8, 0x44, 0x87, 0x83, .. "one"u8,
			0x67, 0xC8, 0x91, 0x45, 0xA3, 0x88, .. "MY_FIELD"u8, 0x44, 0x87, 0x83, .. "two"u8,
			0x67, 0xC8, 0x93, 0x45, 0xA3, 0x88, .. "MY_FIELD"u8, 0x44, 0x87, 0x85, .. "three"u8]],
		_ => throw new ArgumentOutOfRangeException (nameof (format))
	};

	[TestMethod]
	[DynamicData (nameof (AllSupportingTags))]
	public void SetCustomField_OneValue_ReadBackAfterRender (string format, string name)
	{
		var tag = Create (format);

		Assert.IsTrue (tag.SetCustomField (name, "café"));

		AssertValues (Reparse (tag).GetCustomField (name), "café");
	}

	[TestMethod]
	[DynamicData (nameof (AllSupportingTags))]
	public void SetCustomField_ReplacesEarlierValues (string format, string name)
	{
		var tag = Create (format);
		tag.SetCustomField (name, "old");

		Assert.IsTrue (tag.SetCustomField (name, "new"));

		AssertValues (Reparse (tag).GetCustomField (name), "new");
	}

	[TestMethod]
	[DynamicData (nameof (AllSupportingTags))]
	public void SetCustomField_NullAndEmptyValuesSkipped (string format, string name)
	{
		var tag = Create (format);

		Assert.IsTrue (tag.SetCustomField (name, null!, "", "kept", ""));

		AssertValues (tag.GetCustomField (name), "kept");
	}

	[TestMethod]
	[DynamicData (nameof (AllSupportingTags))]
	public void SetCustomField_NoValues_RemovesTheField (string format, string name)
	{
		var tag = Create (format);
		tag.SetCustomField (name, "x");

		Assert.IsTrue (tag.SetCustomField (name));
		Assert.AreEqual (0, tag.GetCustomField (name).Count);
		Assert.IsTrue (tag.SetCustomField (name, (string[])null!));
		Assert.AreEqual (0, Reparse (tag).GetCustomField (name).Count);
	}

	[TestMethod]
	[DynamicData (nameof (AllSupportingTags))]
	public void SetCustomField_ValueWithNul_RefusedAndTagUnchanged (string format, string name)
	{
		var tag = Create (format);
		tag.SetCustomField (name, "before");
		var before = RenderOf (tag);

		Assert.IsFalse (tag.SetCustomField (name, "a\0b"));

		AssertValues (tag.GetCustomField (name), "before");
		CollectionAssert.AreEqual (before, RenderOf (tag));
	}

	[TestMethod]
	[DynamicData (nameof (AllSupportingTags))]
	public void CustomField_EmptyOrNulName_Refused (string format, string name)
	{
		_ = name;
		var tag = Create (format);
		var before = RenderOf (tag);

		Assert.IsFalse (tag.SetCustomField ("", "x"));
		Assert.IsFalse (tag.SetCustomField ("AB\0C", "x"));
		Assert.IsFalse (tag.RemoveCustomField (""));
		Assert.AreEqual (0, tag.GetCustomField ("").Count);
		CollectionAssert.AreEqual (before, RenderOf (tag));
	}

	[TestMethod]
	[DynamicData (nameof (AllSupportingTags))]
	public void RemoveCustomField_ReportsWhetherAValueWasThere (string format, string name)
	{
		var tag = Create (format);
		tag.SetCustomField (name, "x");

		Assert.IsTrue (tag.RemoveCustomField (name));
		Assert.IsFalse (tag.RemoveCustomField (name));
		Assert.AreEqual (0, Reparse (tag).GetCustomField (name).Count);
	}

	[TestMethod]
	[DynamicData (nameof (AllSupportingTags))]
	public void CustomField_NullName_Throws (string format, string name)
	{
		_ = name;
		var tag = Create (format);

		Assert.ThrowsExactly<ArgumentNullException> (() => tag.GetCustomField (null!));
		Assert.ThrowsExactly<ArgumentNullException> (() => tag.SetCustomField (null!, "x"));
		Assert.ThrowsExactly<ArgumentNullException> (() => tag.RemoveCustomField (null!));
	}

	[TestMethod]
	[DynamicData (nameof (AllSupportingTags))]
	public void SetCustomField_LeavesOtherFieldsAlone (string format, string name)
	{
		var tag = Create (format);
		tag.Comment = "comment";

		tag.SetCustomField (name, "x");
		tag.RemoveCustomField (name);

		Assert.AreEqual ("comment", Reparse (tag).Comment);
	}

	static void AssertValues (IReadOnlyList<string> actual, params string[] expected) =>
		CollectionAssert.AreEqual (expected, actual.ToArray ());

	static byte[] RenderOf (Tag tag) => tag switch {
		AsfTag a => [.. a.Render ().ToArray (), .. a.RenderContentDescription ().ToArray ()],
		_ => tag.Render ().ToArray ()
	};

	// ───────────────────────── Unsupported ─────────────────────────

	[TestMethod]
	public void Id3v1_DoesNotSupportCustomFields ()
	{
		var tag = new Id3v1Tag { Title = "t" };
		var before = tag.Render ().ToArray ();

		Assert.IsFalse (tag.SupportsCustomFields);
		Assert.IsFalse (tag.SetCustomField ("MY_FIELD", "x"));
		Assert.IsFalse (tag.RemoveCustomField ("MY_FIELD"));
		Assert.AreEqual (0, tag.GetCustomField ("MY_FIELD").Count);
		CollectionAssert.AreEqual (before, tag.Render ().ToArray ());
		Assert.ThrowsExactly<ArgumentNullException> (() => tag.GetCustomField (null!));
		Assert.ThrowsExactly<ArgumentNullException> (() => tag.SetCustomField (null!));
		Assert.ThrowsExactly<ArgumentNullException> (() => tag.RemoveCustomField (null!));
	}

	// ───────────────────────── Vorbis ─────────────────────────

	[TestMethod]
	public void Vorbis_NameIsCaseInsensitiveAndWrittenUpperCase ()
	{
		var tag = new VorbisComment ("test");

		tag.SetCustomField ("Mood", "calm");

		AssertValues (tag.GetCustomField ("MOOD"), "calm");
		Assert.AreEqual ("MOOD", tag.Fields[0].Name);
		Assert.IsTrue (tag.SetCustomField ("mood", "loud"));
		Assert.AreEqual (1, tag.Fields.Count);
	}

	[TestMethod]
	public void Vorbis_EachValueIsItsOwnField ()
	{
		var tag = new VorbisComment ("test");

		tag.SetCustomField ("MY_FIELD", "a", "b");

		var text = Encoding.UTF8.GetString (tag.Render ().ToArray ());
		StringAssert.Contains (text, "MY_FIELD=a");
		StringAssert.Contains (text, "MY_FIELD=b");
	}

	[TestMethod]
	public void Vorbis_ReplacedValuesKeepTheirPosition ()
	{
		var tag = new VorbisComment ("test");
		tag.AddField ("A", "1");
		tag.AddField ("MY_FIELD", "old");
		tag.AddField ("Z", "2");

		tag.SetCustomField ("MY_FIELD", "x", "y");

		AssertValues (tag.Fields.Select (f => f.Name).ToList (), "A", "MY_FIELD", "MY_FIELD", "Z");
	}

	[TestMethod]
	[DataRow ("A=B")]
	[DataRow ("TILDE~")]
	[DataRow ("CAFÉ")]
	[DataRow ("TAB\t")]
	[DataRow ("METADATA_BLOCK_PICTURE")]
	[DataRow ("metadata_block_picture")]
	public void Vorbis_InvalidOrReservedName_Refused (string name)
	{
		var tag = new VorbisComment ("test");

		Assert.IsFalse (tag.SetCustomField (name, "x"));
		Assert.IsFalse (tag.RemoveCustomField (name));
		Assert.AreEqual (0, tag.Fields.Count);
	}

	[TestMethod]
	public void Vorbis_MappedName_IsTheMappedProperty ()
	{
		var tag = new VorbisComment ("test") { Title = "Old" };

		tag.SetCustomField ("title", "New");

		Assert.AreEqual ("New", tag.Title);
		tag.Title = "Again";
		AssertValues (tag.GetCustomField ("TITLE"), "Again");
	}

	[TestMethod]
	public void Vorbis_PicturesUntouchedByCustomFields ()
	{
		var tag = new VorbisComment ("test");
		tag.AddPicture (new FlacPicture ("image/png", PictureType.FrontCover, "", new BinaryData ([1, 2, 3]), 1, 1, 24, 0));

		tag.SetCustomField ("MY_FIELD", "x");

		Assert.AreEqual (1, Reparse (tag).Pictures.Length);
		Assert.AreEqual (0, tag.GetCustomField ("METADATA_BLOCK_PICTURE").Count);
	}

	// ───────────────────────── APE ─────────────────────────

	[TestMethod]
	[DataRow ("A")]
	[DataRow ("ID3")]
	[DataRow ("tag")]
	[DataRow ("OggS")]
	[DataRow ("MP+")]
	[DataRow ("Café")]
	[DataRow ("Tab\tKey")]
	[DataRow ("Cover Art (Front)")]
	[DataRow ("cover art (custom)")]
	public void Ape_InvalidOrReservedKey_Refused (string key)
	{
		var tag = new ApeTag ();

		Assert.IsFalse (tag.SetCustomField (key, "x"));
		Assert.AreEqual (0, tag.ItemCount);
	}

	[TestMethod]
	public void Ape_KeyLengthBounds ()
	{
		var tag = new ApeTag ();

		Assert.IsTrue (tag.SetCustomField ("AB", "x"));
		Assert.IsTrue (tag.SetCustomField (new string ('K', 255), "x"));
		Assert.IsFalse (tag.SetCustomField (new string ('K', 256), "x"));
		Assert.AreEqual (2, tag.ItemCount);
	}

	[TestMethod]
	public void Ape_ValuesAreSeparatedByZeroInOneItem ()
	{
		var tag = new ApeTag ();

		tag.SetCustomField ("My Field", "a", "b");

		var rendered = tag.Render ().ToArray ();
		var needle = "My Field\0a\0b"u8.ToArray ();
		Assert.IsTrue (rendered.AsSpan ().IndexOf (needle) >= 0);
		Assert.AreEqual (1, tag.ItemCount);
	}

	[TestMethod]
	public void Ape_KeyIsCaseInsensitive ()
	{
		var tag = new ApeTag ();
		tag.SetCustomField ("My Field", "old");

		tag.SetCustomField ("MY FIELD", "new");

		Assert.AreEqual (1, tag.ItemCount);
		AssertValues (tag.GetCustomField ("my field"), "new");
	}

	[TestMethod]
	public void Ape_MappedKey_IsTheMappedProperty ()
	{
		var tag = new ApeTag { Title = "Old" };

		tag.SetCustomField ("TITLE", "New");

		Assert.AreEqual ("New", tag.Title);
		Assert.AreEqual (1, tag.ItemCount);
	}

	[TestMethod]
	public void Ape_BinaryItem_HasNoText ()
	{
		var tag = new ApeTag ();
		tag.SetBinaryItem ("Blob", "x.bin", [1, 2, 3]);

		Assert.AreEqual (0, tag.GetCustomField ("Blob").Count);
	}

	// ───────────────────────── ID3v2 ─────────────────────────

	[TestMethod]
	public void Id3v2_DescriptionMatchesIgnoringCase ()
	{
		var tag = new Id3v2Tag ();

		tag.SetCustomField ("Mood", "calm");
		tag.SetCustomField ("MOOD", "loud");

		AssertValues (tag.GetCustomField ("mood"), "loud");
		Assert.AreEqual (1, tag.UserTextFrames.Count);
		Assert.AreEqual ("MOOD", tag.UserTextFrames[0].Description);
	}

	[TestMethod]
	public void Id3v2_TxxxFromSetUserText_IsFoundReplacedAndRemovedInAnyCase ()
	{
		var tag = new Id3v2Tag ();
		tag.SetUserText ("FOO", "old");

		AssertValues (tag.GetCustomField ("foo"), "old");

		Assert.IsTrue (tag.SetCustomField ("foo", "new"));
		Assert.AreEqual (1, tag.UserTextFrames.Count);
		Assert.AreEqual ("new", tag.GetUserText ("FOO"));

		tag.SetUserText ("Foo", "again");
		Assert.AreEqual (1, tag.UserTextFrames.Count);
		AssertValues (tag.GetCustomField ("FOO"), "again");

		var reread = Id3v2Tag.Read (tag.Render ().Span).Tag!;
		Assert.AreEqual (1, reread.UserTextFrames.Count);
		Assert.IsTrue (reread.RemoveCustomField ("fOO"));
		Assert.AreEqual (0, reread.UserTextFrames.Count);
		Assert.IsNull (reread.GetUserText ("FOO"));
	}

	[TestMethod]
	public void Id3v2_StoresOneTxxxWithNulSeparatedValues ()
	{
		var tag = new Id3v2Tag (Id3v2Version.V24);

		tag.SetCustomField ("My Field", "a", "b");

		Assert.AreEqual (1, tag.UserTextFrames.Count);
		Assert.AreEqual ("My Field", tag.UserTextFrames[0].Description);
		Assert.AreEqual ("a\0b", tag.UserTextFrames[0].Value);
		Assert.AreEqual (TextEncodingType.Utf8, tag.UserTextFrames[0].Encoding);
	}

	[TestMethod]
	public void Id3v23_WritesUtf16 ()
	{
		var tag = new Id3v2Tag (Id3v2Version.V23);

		tag.SetCustomField ("My Field", "日本");

		var rendered = tag.Render ().ToArray ();
		var txxx = TagLibSharp2.Tests.Id3.Id3v2.Id3v2WrittenEncodingTests.WrittenFrames (rendered).Single (f => f.Id == "TXXX").Body;
		Assert.AreEqual ((byte)TextEncodingType.Utf16WithBom, txxx[0]);
		var again = Id3v2Tag.Read (rendered).Tag!;
		Assert.AreEqual (3, again.Version);
		AssertValues (again.GetCustomField ("My Field"), "日本");
	}

	[TestMethod]
	public void Id3v2_DuplicateTxxxFrames_ReadTogetherAndReplacedByOne ()
	{
		var tag = new Id3v2Tag ();
		tag.AddUserTextFrame (new UserTextFrame ("Dup", "a"));
		tag.AddUserTextFrame (new UserTextFrame ("Other", "o"));
		tag.AddUserTextFrame (new UserTextFrame ("Dup", "b\0c"));

		AssertValues (tag.GetCustomField ("Dup"), "a", "b", "c");

		tag.SetCustomField ("Dup", "z");
		AssertValues (tag.UserTextFrames.Select (f => f.Description).ToList (), "Dup", "Other");
	}

	[TestMethod]
	public void Id3v2_TxxxThatAMappedPropertyUses_IsThatProperty ()
	{
		var tag = new Id3v2Tag ();

		tag.SetCustomField ("REPLAYGAIN_TRACK_GAIN", "-6.5 dB");

		Assert.AreEqual ("-6.5 dB", tag.ReplayGainTrackGain);
		tag.ReplayGainTrackGain = "-1.0 dB";
		AssertValues (tag.GetCustomField ("REPLAYGAIN_TRACK_GAIN"), "-1.0 dB");
	}

	[TestMethod]
	public void Id3v2_NameNeverAddressesAStandardFrame ()
	{
		var tag = new Id3v2Tag { Title = "Song" };

		tag.SetCustomField ("TITLE", "custom");
		tag.SetCustomField ("TIT2", "custom");

		Assert.AreEqual ("Song", tag.Title);
		Assert.AreEqual (2, tag.UserTextFrames.Count);
	}

	[TestMethod]
	[DynamicData (nameof (AllSupportingTags))]
	public void Clear_RemovesEveryCustomField (string format, string name)
	{
		// docs/IMPLEMENTATION-GUIDE.md rule 7: Clear removes all tag metadata, mapped and unmapped.
		var tag = Create (format);
		Assert.IsTrue (tag.SetCustomField (name, "kept"));
		var read = Reparse (tag);
		Assert.AreEqual (1, read.GetCustomField (name).Count);

		read.Clear ();

		Assert.AreEqual (0, read.GetCustomField (name).Count, $"{format} Clear kept the field");
		Assert.AreEqual (0, Reparse (read).GetCustomField (name).Count, $"{format} Clear kept the field on render");
	}

	// ───────────────────────── MP4 ─────────────────────────

	[TestMethod]
	public void Mp4_UsesTheITunesMeanAndOneDataAtomPerValue ()
	{
		var original = TestBuilders.Mp4.CreateMinimalM4a (Mp4CodecType.Aac);
		var file = Mp4File.Read (original).File!;
		file.Tag = new Mp4Tag ();

		file.Tag.SetCustomField ("My Field", "a", "b");

		Assert.AreEqual ("a", file.GetFreeformTag ("com.apple.iTunes", "My Field"));
		// Two values read back from one freeform field: one data atom each.
		AssertValues (Reparse (file.Tag).GetCustomField ("My Field"), "a", "b");
	}

	[TestMethod]
	public void Mp4_MappedFreeformName_IsTheMappedProperty ()
	{
		var tag = new Mp4Tag { Conductor = "Old" };

		tag.SetCustomField ("CONDUCTOR", "New");

		Assert.AreEqual ("New", tag.Conductor);
		tag.Conductor = "Again";
		AssertValues (tag.GetCustomField ("CONDUCTOR"), "Again");
	}

	[TestMethod]
	public void Mp4_NameWithColon_SurvivesRender ()
	{
		var tag = new Mp4Tag ();

		tag.SetCustomField ("a:b:c", "x");

		AssertValues (Reparse (tag).GetCustomField ("a:b:c"), "x");
	}

	[TestMethod]
	public void Mp4_FreeformSetThroughTheFile_IsTheCustomField ()
	{
		var original = TestBuilders.Mp4.CreateMinimalM4a (Mp4CodecType.Aac);
		var file = Mp4File.Read (original).File!;

		file.SetFreeformTag ("com.apple.iTunes", "LABEL", "Acme");
		file.SetFreeformTag ("org.example", "LABEL", "Other");

		AssertValues (file.Tag!.GetCustomField ("LABEL"), "Acme");
		Assert.AreEqual (0, file.Tag.GetCustomField ("label").Count);
	}

	// ───────────────────────── ASF ─────────────────────────

	[TestMethod]
	[DataRow ("Title")]
	[DataRow ("AUTHOR")]
	[DataRow ("Copyright")]
	[DataRow ("Description")]
	[DataRow ("Rating")]
	public void Asf_ContentDescriptionName_IsTheFixedField (string name)
	{
		var tag = new AsfTag ();

		Assert.IsTrue (tag.SetCustomField (name, "value"));

		Assert.AreEqual (0, tag.ExtendedContentDescription.Descriptors.Count);
		AssertValues (Reparse (tag).GetCustomField (name), "value");
		Assert.IsTrue (tag.SetCustomField (name, "a", "b"));
		AssertValues (tag.GetCustomField (name), "a", "b");
		AssertValues (Reparse (tag).GetCustomField (name), "a", "b");
		Assert.IsTrue (tag.RemoveCustomField (name));
		Assert.AreEqual (0, tag.GetCustomField (name).Count);
	}

	[TestMethod]
	public void Asf_TitleName_IsTheTitleProperty ()
	{
		var tag = new AsfTag ();

		tag.SetCustomField ("title", "Song");

		Assert.AreEqual ("Song", tag.Title);
	}

	[TestMethod]
	public void Asf_MappedAttribute_IsTheMappedProperty ()
	{
		var tag = new AsfTag { Album = "Old", Track = 5 };

		tag.SetCustomField ("WM/AlbumTitle", "New");

		Assert.AreEqual ("New", tag.Album);
		AssertValues (tag.GetCustomField ("WM/TrackNumber"), "5");
	}

	[TestMethod]
	public void Asf_FirstValueInExtendedContentRestInMetadataLibrary ()
	{
		var tag = new AsfTag ();

		tag.SetCustomField ("My/Field", "a", "b", "c");

		var names = tag.ExtendedContentDescription.Descriptors.Select (d => d.Name).ToList ();
		AssertValues (names, "My/Field");
		AssertValues (tag.LibraryRecords!.Select (r => r.Text!).ToList (), "b", "c");
		AssertValues (tag.GetCustomField ("My/Field"), "a", "b", "c");
	}

	[TestMethod]
	public void Asf_PictureAndOverlongValues_Refused ()
	{
		var tag = new AsfTag ();

		Assert.IsFalse (tag.SetCustomField ("WM/Picture", "x"));
		Assert.IsFalse (tag.SetCustomField ("Long", new string ('x', 32767)));
		Assert.IsTrue (tag.SetCustomField ("Long", new string ('x', 32766)));
		Assert.IsFalse (tag.SetCustomField (new string ('N', 32767), "x"));
		Assert.AreEqual (1, tag.ExtendedContentDescription.Descriptors.Count);
	}

	// ───────────────────────── Matroska ─────────────────────────

	[TestMethod]
	public void Matroska_MappedName_IsTheMappedProperty ()
	{
		var tag = new MatroskaTag { Comment = "Old" };

		tag.SetCustomField ("COMMENT", "New");

		Assert.AreEqual ("New", tag.Comment);
		tag.Comment = "Again";
		AssertValues (tag.GetCustomField ("COMMENT"), "Again");
	}

	[TestMethod]
	public void Matroska_NameMatchesExactly ()
	{
		var tag = new MatroskaTag ();

		tag.SetCustomField ("MY_FIELD", "a");

		Assert.AreEqual (0, tag.GetCustomField ("my_field").Count);
	}

	// ───────────────────────── RIFF INFO ─────────────────────────

	[TestMethod]
	[DataRow ("ABC")]
	[DataRow ("ABCDE")]
	[DataRow ("ABÉD")]
	[DataRow ("AB\tD")]
	public void RiffInfo_NameNotAFourCC_Refused (string name)
	{
		var tag = new RiffInfoTag ();

		Assert.IsFalse (tag.SetCustomField (name, "x"));
		Assert.IsTrue (tag.IsEmpty);
	}

	[TestMethod]
	public void RiffInfo_OneValueOnly_AnyText ()
	{
		// An INFO subchunk holds one value. WAV INFO writes any text by the rule it is read with (#209, #216).
		var tag = new RiffInfoTag ();

		Assert.IsFalse (tag.SetCustomField ("IXYZ", "a", "b"));
		Assert.IsTrue (tag.IsEmpty);
		Assert.IsTrue (tag.SetCustomField ("IXYZ", "日"));
		AssertValues (RiffInfoTag.Parse (tag.Render ().Slice (8))!.GetCustomField ("IXYZ"), "日");
		Assert.IsTrue (tag.SetCustomField ("IXYZ", "ÿ"));
	}

	[TestMethod]
	public void RiffInfo_MappedCode_IsTheMappedProperty ()
	{
		var tag = new RiffInfoTag { Title = "Old" };

		tag.SetCustomField ("INAM", "New");

		Assert.AreEqual ("New", tag.Title);
		AssertValues (tag.GetCustomField ("inam"), "New");
	}

	// ───────────────────────── Unified views ─────────────────────────

	[TestMethod]
	public void CombinedTag_WritesEverySupportingTagAndSkipsId3v1 ()
	{
		var v2 = new Id3v2Tag ();
		var v1 = new Id3v1Tag { Title = "t" };
		var v1Before = v1.Render ().ToArray ();
		var combined = new CombinedTag (v2, v1);

		Assert.IsTrue (combined.SupportsCustomFields);
		Assert.IsTrue (combined.SetCustomField ("My Field", "a", "b"));

		AssertValues (v2.GetCustomField ("My Field"), "a", "b");
		AssertValues (combined.GetCustomField ("My Field"), "a", "b");
		CollectionAssert.AreEqual (v1Before, v1.Render ().ToArray ());
		Assert.IsTrue (combined.RemoveCustomField ("My Field"));
		Assert.AreEqual (0, combined.GetCustomField ("My Field").Count);
	}

	[TestMethod]
	public void CombinedTag_ReadsTheFirstTagThatHoldsTheName ()
	{
		var first = new ApeTag ();
		var second = new ApeTag ();
		second.SetCustomField ("Key", "from second");
		var combined = new CombinedTag (null, first, second);

		AssertValues (combined.GetCustomField ("Key"), "from second");
		first.SetCustomField ("Key", "from first");
		AssertValues (combined.GetCustomField ("Key"), "from first");
	}

	[TestMethod]
	public void CombinedTag_OnlyId3v1_ReportsUnsupported ()
	{
		var combined = new CombinedTag (null, new Id3v1Tag ());

		Assert.IsFalse (combined.SupportsCustomFields);
		Assert.IsFalse (combined.SetCustomField ("My Field", "x"));
		Assert.IsFalse (combined.RemoveCustomField ("My Field"));
		Assert.ThrowsExactly<ArgumentNullException> (() => combined.SetCustomField (null!, "x"));
		Assert.ThrowsExactly<ArgumentNullException> (() => combined.GetCustomField (null!));
		Assert.ThrowsExactly<ArgumentNullException> (() => combined.RemoveCustomField (null!));
	}
}

/// <summary>
/// Every concrete Tag type that is not a listed leaf (<see cref="TagTypeClassification.IsLeaf"/>) reads other tags,
/// and must forward the custom-field members, or a field written through <c>MediaFile.Tag</c> is refused. Using the
/// shared classification, a view of any shape is checked, whether or not it declares Leaves.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public class CustomFieldViewTests
{
	static readonly string[] CustomFieldMembers = ["SupportsCustomFields", "GetCustomField", "SetCustomField", "RemoveCustomField"];
	static readonly string[] OnlyRemove = ["RemoveCustomField"];

	/// <summary>The custom-field members <paramref name="type"/> does not declare itself.</summary>
	static List<string> MissingMembers (Type type) =>
		[.. CustomFieldMembers.Where (member => !type.GetMember (member, BindingFlags.Instance | BindingFlags.Public)
			.Any (m => m.DeclaringType == type))];

	/// <summary>The types this check holds to the custom-field members: every concrete Tag type but a listed leaf.</summary>
	static List<Type> NonLeafTypes (IEnumerable<Type> types) => [.. types.Where (t => !TagTypeClassification.IsLeaf (t))];

	[TestMethod]
	public void EveryViewType_ForwardsTheCustomFieldMembers ()
	{
		var views = NonLeafTypes (TagTypeClassification.ConcreteTagTypes ());
		var missing = views.SelectMany (v => MissingMembers (v).Select (m => $"{v.FullName}.{m}")).ToList ();

		Assert.IsEmpty (missing, string.Join (", ", missing));
		CollectionAssert.AreEquivalent (TagTypeClassification.ViewTypes ().ToList (), views, "every non-leaf is a view that names its tags");
		foreach (var name in new[] { "CombinedTag", "FlacTag", "AiffTag" })
			Assert.IsTrue (views.Any (v => v.Name == name), $"{name} is a view");
	}

	[TestMethod]
	public void ViewCheck_FlagsEveryGuardDummyShape ()
	{
		// #136's eleven shapes of a view that does not name its tags; none forwards the custom-field members.
		var dummies = typeof (GuardDummies).GetNestedTypes (BindingFlags.NonPublic)
			.Where (t => !t.IsAbstract && typeof (Tag).IsAssignableFrom (t)).ToList ();

		var checkedDummies = NonLeafTypes (dummies);
		var missed = checkedDummies.Where (t => MissingMembers (t).Count == 0).Select (t => t.Name).ToList ();

		Assert.HasCount (11, dummies);
		Assert.HasCount (11, checkedDummies);
		Assert.IsEmpty (missed, string.Join (",", missed));
	}

	[TestMethod]
	public void ViewCheck_FlagsAViewThatDoesNotForward ()
	{
		Assert.IsTrue (TagTypeClassification.IsView (typeof (ForwardingDummies.Silent)));
		CollectionAssert.AreEquivalent (CustomFieldMembers, MissingMembers (typeof (ForwardingDummies.Silent)));
		CollectionAssert.AreEqual (OnlyRemove, MissingMembers (typeof (ForwardingDummies.Partial)));
		Assert.IsEmpty (MissingMembers (typeof (ForwardingDummies.Forwarding)));
	}
}

/// <summary>Views over an inner tag: one forwards nothing, one forwards all but remove, one forwards everything.</summary>
static class ForwardingDummies
{
	internal abstract class DummyView : Tag
	{
		protected readonly Id3v2Tag Inner = new (Id3v2Version.V24);
		public override TagTypes TagType => TagTypes.None;
		public override string? Title { get; set; }
		public override string? Artist { get; set; }
		public override string? Album { get; set; }
		public override string? Year { get; set; }
		public override string? Comment { get; set; }
		public override string? Genre { get; set; }
		public override uint? Track { get; set; }
		public override BinaryData Render () => BinaryData.Empty;
		public override void Clear () { }
	}

	internal sealed class Silent : DummyView
	{
		internal override IEnumerable<Tag> Leaves () => [this, Inner];
	}

	internal sealed class Partial : DummyView
	{
		internal override IEnumerable<Tag> Leaves () => [this, Inner];
		public override bool SupportsCustomFields => true;
		public override IReadOnlyList<string> GetCustomField (string name) => Inner.GetCustomField (name);
		public override bool SetCustomField (string name, params string[] values) => Inner.SetCustomField (name, values);
	}

	internal sealed class Forwarding : DummyView
	{
		internal override IEnumerable<Tag> Leaves () => [this, Inner];
		public override bool SupportsCustomFields => true;
		public override IReadOnlyList<string> GetCustomField (string name) => Inner.GetCustomField (name);
		public override bool SetCustomField (string name, params string[] values) => Inner.SetCustomField (name, values);
		public override bool RemoveCustomField (string name) => Inner.RemoveCustomField (name);
	}
}
