// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Text;
using TagLibSharp2.Ape;
using TagLibSharp2.Asf;
using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Mp4;
using TagLibSharp2.Tests.Kit.Contracts;
using TagLibSharp2.Xiph;

namespace TagLibSharp2.Tests.Kit.Golden;

/// <summary>
/// The MusicBrainz and AcoustID members against MusicBrainz Picard's tag mapping (Picard documentation, appendix "Tag
/// Mapping", https://picard-docs.musicbrainz.org/en/v3.0/appendices/tag_mapping.html), the names Picard writes and reads in
/// each format (#324, #364). Picard stores the recording ID, which <see cref="Tag.MusicBrainzTrackId"/> and
/// <see cref="Tag.MusicBrainzRecordingId"/> both hold, in the UFID frame owned by "http://musicbrainz.org" in ID3v2
/// and under the track ID key elsewhere.
/// <para>
/// The input tags and the expected items are written out here from each format's layout, not built by the library:
/// an ID3v2 TXXX frame (ID3v2.4.0 §4.2.6, ID3v2.3.0 §4.2.2) or UFID frame (ID3v2.4.0 §4.1); an iTunes freeform
/// <c>----</c> item holding <c>mean</c>, <c>name</c> and a UTF-8 <c>data</c> box; an ASF Extended Content Description
/// descriptor (ASF specification §3.11) holding a Unicode string; an APEv2 text item (APEv2 item layout:
/// https://wiki.hydrogenaud.io/index.php?title=APE_Tag_Item); and a Vorbis comment (Xiph Vorbis I §5.2.1).
/// </para>
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class PicardTagMappingTests
{
	const string Value = "0d3a4b5c-1111-4222-8333-944455556666";
	const string OtherValue = "7e8f9a0b-aaaa-4bbb-8ccc-dddd00001111";
	const string ThirdValue = "1a2b3c4d-5e6f-4a7b-8c9d-0e1f2a3b4c5d";
	const string FourthValue = "99990000-1234-4abc-9def-555566667777";

	// Picard's name for each member in each format, from the "Tag Mapping" table. "UFID" is the UFID frame owned by
	// http://musicbrainz.org; any other ID3v2 entry is the description of a TXXX frame.
	static readonly (string Member, string Id3, string Vorbis, string Ape, string Mp4, string Asf)[] Picard = [
		("MusicBrainzTrackId", "UFID", "MUSICBRAINZ_TRACKID", "MUSICBRAINZ_TRACKID", "MusicBrainz Track Id", "MusicBrainz/Track Id"),
		("MusicBrainzRecordingId", "UFID", "MUSICBRAINZ_TRACKID", "MUSICBRAINZ_TRACKID", "MusicBrainz Track Id", "MusicBrainz/Track Id"),
		("MusicBrainzReleaseId", "MusicBrainz Album Id", "MUSICBRAINZ_ALBUMID", "MUSICBRAINZ_ALBUMID", "MusicBrainz Album Id", "MusicBrainz/Album Id"),
		("MusicBrainzArtistId", "MusicBrainz Artist Id", "MUSICBRAINZ_ARTISTID", "MUSICBRAINZ_ARTISTID", "MusicBrainz Artist Id", "MusicBrainz/Artist Id"),
		("MusicBrainzAlbumArtistId", "MusicBrainz Album Artist Id", "MUSICBRAINZ_ALBUMARTISTID", "MUSICBRAINZ_ALBUMARTISTID", "MusicBrainz Album Artist Id", "MusicBrainz/Album Artist Id"),
		("MusicBrainzReleaseGroupId", "MusicBrainz Release Group Id", "MUSICBRAINZ_RELEASEGROUPID", "MUSICBRAINZ_RELEASEGROUPID", "MusicBrainz Release Group Id", "MusicBrainz/Release Group Id"),
		("MusicBrainzWorkId", "MusicBrainz Work Id", "MUSICBRAINZ_WORKID", "MUSICBRAINZ_WORKID", "MusicBrainz Work Id", "MusicBrainz/Work Id"),
		("MusicBrainzDiscId", "MusicBrainz Disc Id", "MUSICBRAINZ_DISCID", "MUSICBRAINZ_DISCID", "MusicBrainz Disc Id", "MusicBrainz/Disc Id"),
		("MusicBrainzReleaseStatus", "MusicBrainz Album Status", "RELEASESTATUS", "MUSICBRAINZ_ALBUMSTATUS", "MusicBrainz Album Status", "MusicBrainz/Album Status"),
		("MusicBrainzReleaseType", "MusicBrainz Album Type", "RELEASETYPE", "MUSICBRAINZ_ALBUMTYPE", "MusicBrainz Album Type", "MusicBrainz/Album Type"),
		("MusicBrainzReleaseCountry", "MusicBrainz Album Release Country", "RELEASECOUNTRY", "RELEASECOUNTRY", "MusicBrainz Album Release Country", "MusicBrainz/Album Release Country"),
		("AcoustIdId", "Acoustid Id", "ACOUSTID_ID", "ACOUSTID_ID", "Acoustid Id", "Acoustid/Id"),
		("AcoustIdFingerprint", "Acoustid Fingerprint", "ACOUSTID_FINGERPRINT", "ACOUSTID_FINGERPRINT", "Acoustid Fingerprint", "Acoustid/Fingerprint"),
		("AmazonId", "ASIN", "ASIN", "ASIN", "ASIN", "ASIN"),
		("Barcode", "BARCODE", "BARCODE", "Barcode", "BARCODE", "WM/Barcode"),
		("CatalogNumber", "CATALOGNUMBER", "CATALOGNUMBER", "CatalogNumber", "CATALOGNUMBER", "WM/CatalogNo"),
	];

	// The names this library wrote before 0.8.0 where they differ from Picard's: read as a fallback and replaced on a
	// set. An MP4 name is (mean, name).
	static readonly (string Carrier, string Member, string Key)[] Legacy = [
		("ID3v2.4", "MusicBrainzTrackId", "MUSICBRAINZ_TRACKID"),
		("ID3v2.4", "MusicBrainzRecordingId", "MUSICBRAINZ_TRACKID"),
		("ID3v2.4", "MusicBrainzReleaseId", "MUSICBRAINZ_ALBUMID"),
		("ID3v2.4", "MusicBrainzArtistId", "MUSICBRAINZ_ARTISTID"),
		("ID3v2.4", "MusicBrainzAlbumArtistId", "MUSICBRAINZ_ALBUMARTISTID"),
		("ID3v2.4", "MusicBrainzReleaseGroupId", "MUSICBRAINZ_RELEASEGROUPID"),
		("ID3v2.4", "AcoustIdId", "ACOUSTID_ID"),
		("ID3v2.4", "AcoustIdFingerprint", "ACOUSTID_FINGERPRINT"),
		("ID3v2.3", "MusicBrainzTrackId", "MUSICBRAINZ_TRACKID"),
		("ID3v2.3", "MusicBrainzRecordingId", "MUSICBRAINZ_TRACKID"),
		("ID3v2.3", "MusicBrainzReleaseId", "MUSICBRAINZ_ALBUMID"),
		("ID3v2.3", "MusicBrainzArtistId", "MUSICBRAINZ_ARTISTID"),
		("ID3v2.3", "MusicBrainzAlbumArtistId", "MUSICBRAINZ_ALBUMARTISTID"),
		("ID3v2.3", "MusicBrainzReleaseGroupId", "MUSICBRAINZ_RELEASEGROUPID"),
		("ID3v2.3", "AcoustIdId", "ACOUSTID_ID"),
		("ID3v2.3", "AcoustIdFingerprint", "ACOUSTID_FINGERPRINT"),
		("APEv2", "MusicBrainzRecordingId", "MUSICBRAINZ_RECORDINGID"),
		("APEv2", "MusicBrainzTrackId", "MUSICBRAINZ_RECORDINGID"),
		// Not names this library wrote: the APE key table's own (https://wiki.hydrogenaud.io/index.php?title=APE_key,
		// rows "EAN/UPC | EAN-13/UPC-A bar code identifier" and "Catalog | Catalog number"), under the same rule (#383).
		("APEv2", "Barcode", "EAN/UPC"),
		("APEv2", "CatalogNumber", "Catalog"),
		("ASF", "MusicBrainzRecordingId", "MusicBrainz/Recording Id"),
		("ASF", "MusicBrainzTrackId", "MusicBrainz/Recording Id"),
		("MP4", "MusicBrainzRecordingId", "com.apple.iTunes|MusicBrainz Recording Id"),
		("MP4", "MusicBrainzRecordingId", "org.musicbrainz|MusicBrainz Recording Id"),
		("MP4", "MusicBrainzTrackId", "org.musicbrainz|MusicBrainz Track Id"),
		("MP4", "MusicBrainzReleaseId", "org.musicbrainz|MusicBrainz Album Id"),
		("MP4", "MusicBrainzArtistId", "org.musicbrainz|MusicBrainz Artist Id"),
		("MP4", "MusicBrainzAlbumArtistId", "org.musicbrainz|MusicBrainz Album Artist Id"),
		("MP4", "MusicBrainzReleaseGroupId", "org.musicbrainz|MusicBrainz Release Group Id"),
		("MP4", "MusicBrainzWorkId", "org.musicbrainz|MusicBrainz Work Id"),
		("MP4", "MusicBrainzDiscId", "org.musicbrainz|MusicBrainz Disc Id"),
		("MP4", "MusicBrainzReleaseStatus", "org.musicbrainz|MusicBrainz Album Status"),
		("MP4", "MusicBrainzReleaseType", "org.musicbrainz|MusicBrainz Album Type"),
		("MP4", "MusicBrainzReleaseCountry", "org.musicbrainz|MusicBrainz Album Release Country"),
	];

	static readonly string[] Carriers = ["ID3v2.4", "ID3v2.3", "MP4", "ASF", "APEv2", "Vorbis"];

	public static IEnumerable<object[]> PicardRows =>
		from carrier in Carriers from row in Picard select new object[] { carrier, row.Member };

	public static IEnumerable<object[]> LegacyRows =>
		Legacy.Select (row => new object[] { row.Carrier, row.Member, row.Key });

	[ContractTestMethod]
	[DynamicData (nameof (PicardRows))]
	public void PicardItem_IsRead (string carrier, string member)
	{
		var tag = Carrier.Read (carrier, [PicardItem (carrier, member, Value)]);

		Assert.AreEqual (Value, Get (tag.Tag, member), $"{carrier} {member} does not read Picard's {PicardKey (carrier, member)}");
	}

	[ContractTestMethod]
	[DynamicData (nameof (PicardRows))]
	public void Set_WritesPicardsItemAlone (string carrier, string member)
	{
		var tag = Carrier.Read (carrier, []);

		Set (tag.Tag, member, Value);
		var rendered = tag.Render ();

		var expected = PicardItem (carrier, member, Value);
		Assert.AreEqual (1, Count (rendered, expected), $"{carrier} {member} did not write Picard's {PicardKey (carrier, member)} item: {Convert.ToHexString (rendered)}");
		Assert.AreEqual (1, Count (rendered, ValueBytes (carrier, Value)), $"{carrier} {member} wrote the value more than once");
	}

	[ContractTestMethod]
	[DynamicData (nameof (PicardRows))]
	public void SetNull_RemovesPicardsItem (string carrier, string member)
	{
		var tag = Carrier.Read (carrier, [PicardItem (carrier, member, Value)]);

		Set (tag.Tag, member, null);
		var rendered = tag.Render ();

		Assert.IsNull (Get (tag.Tag, member));
		Assert.AreEqual (-1, IndexOf (rendered, ValueBytes (carrier, Value)), $"{carrier} {member} kept Picard's item after a clear");
	}

	[ContractTestMethod]
	[DynamicData (nameof (LegacyRows))]
	public void LegacyItem_IsReadAndReplacedInItsPlace (string carrier, string member, string legacyKey)
	{
		var before = Item (carrier, "BEFORE", "b");
		var after = Item (carrier, "AFTER", "a");
		var tag = Carrier.Read (carrier, [before, Item (carrier, legacyKey, Value), after]);
		Assert.AreEqual (Value, Get (tag.Tag, member), $"{carrier} {member} does not read the legacy {legacyKey}");

		Set (tag.Tag, member, OtherValue);
		var rendered = tag.Render ();

		var picard = PicardItem (carrier, member, OtherValue);
		Assert.AreEqual (-1, IndexOf (rendered, ValueBytes (carrier, Value)), $"{carrier} kept the legacy {legacyKey} after a set");
		var at = IndexOf (rendered, picard);
		Assert.IsTrue (IndexOf (rendered, before) < at && at < IndexOf (rendered, after),
			$"{carrier} {member} did not write Picard's item between the neighbours of the legacy {legacyKey}: {Convert.ToHexString (rendered)}");
	}

	[ContractTestMethod]
	[DynamicData (nameof (LegacyRows))]
	public void LegacyItem_WrittenBack_ChangesNothing (string carrier, string member, string legacyKey)
	{
		var tag = Carrier.Read (carrier, [Item (carrier, legacyKey, Value)]);
		var original = tag.Render ();

		Set (tag.Tag, member, Get (tag.Tag, member));

		CollectionAssert.AreEqual (original, tag.Render (), $"{carrier} {member}: writing back the value read from {legacyKey} changed the tag");
	}

	// A set over a tag that holds both writes in the place of Picard's item and drops the legacy one.
	[ContractTestMethod]
	[DynamicData (nameof (LegacyRows))]
	public void LegacyAndPicardItems_Set_WritesInPicardsPlaceAndDropsTheLegacyOne (string carrier, string member, string legacyKey)
	{
		var before = Item (carrier, "BEFORE", "b");
		var after = Item (carrier, "AFTER", "a");
		var tag = Carrier.Read (carrier, [Item (carrier, legacyKey, Value), before, PicardItem (carrier, member, OtherValue), after]);

		Set (tag.Tag, member, ThirdValue);
		var rendered = tag.Render ();

		Assert.AreEqual (-1, IndexOf (rendered, ValueBytes (carrier, Value)), $"{carrier} kept the legacy {legacyKey}");
		Assert.AreEqual (-1, IndexOf (rendered, ValueBytes (carrier, OtherValue)), $"{carrier} kept Picard's old item");
		var at = IndexOf (rendered, PicardItem (carrier, member, ThirdValue));
		Assert.IsTrue (IndexOf (rendered, before) < at && at < IndexOf (rendered, after),
			$"{carrier} {member} did not write Picard's item in its place: {Convert.ToHexString (rendered)}");
	}

	[ContractTestMethod]
	[DynamicData (nameof (LegacyRows))]
	public void LegacyItem_SetNull_RemovesIt (string carrier, string member, string legacyKey)
	{
		var tag = Carrier.Read (carrier, [Item (carrier, legacyKey, Value)]);

		Set (tag.Tag, member, null);

		Assert.IsNull (Get (tag.Tag, member));
		Assert.AreEqual (-1, IndexOf (tag.Render (), ValueBytes (carrier, Value)), $"{carrier} {member} kept the legacy {legacyKey} after a clear");
	}

	// MP4 has three names a recording ID was written under before 0.8.0; a set drops all of them.
	[TestMethod]
	public void Mp4_EveryLegacyRecordingIdItem_IsDroppedOnASet ()
	{
		var tag = Carrier.Read ("MP4", [
			Item ("MP4", "com.apple.iTunes|MusicBrainz Recording Id", Value),
			Item ("MP4", "org.musicbrainz|MusicBrainz Track Id", OtherValue),
			Item ("MP4", "org.musicbrainz|MusicBrainz Recording Id", ThirdValue),
		]);

		tag.Tag.MusicBrainzRecordingId = FourthValue;
		var rendered = tag.Render ();

		Assert.AreEqual (1, Count (rendered, PicardItem ("MP4", "MusicBrainzRecordingId", FourthValue)));
		foreach (var old in new[] { Value, OtherValue, ThirdValue })
			Assert.AreEqual (-1, IndexOf (rendered, Encoding.ASCII.GetBytes (old)), $"kept {old}");
		Assert.AreEqual (-1, IndexOf (rendered, "org.musicbrainz"u8.ToArray ()));
	}

	// "" over an ASF legacy attribute that holds an empty string and a number, which the string getter does not read,
	// clears it, as "" over a mapped attribute with such values does: it is not a write-back of the "" read.
	[TestMethod]
	public void Asf_EmptyOverANumericLegacyAttribute_ClearsIt ()
	{
		byte[] nameBytes = [.. Encoding.Unicode.GetBytes ("MusicBrainz/Recording Id"), 0, 0];
		var dword = new byte[6 + nameBytes.Length + 4];
		BinaryPrimitives.WriteUInt16LittleEndian (dword, (ushort)nameBytes.Length);
		nameBytes.CopyTo (dword, 2);
		BinaryPrimitives.WriteUInt16LittleEndian (dword.AsSpan (2 + nameBytes.Length), 3);
		BinaryPrimitives.WriteUInt16LittleEndian (dword.AsSpan (4 + nameBytes.Length), 4);
		BinaryPrimitives.WriteUInt32LittleEndian (dword.AsSpan (6 + nameBytes.Length), 7);
		var tag = Carrier.Read ("ASF", [Item ("ASF", "MusicBrainz/Recording Id", ""), dword]);
		Assert.AreEqual ("", tag.Tag.MusicBrainzRecordingId);

		tag.Tag.MusicBrainzRecordingId = "";

		Assert.AreEqual (-1, IndexOf (tag.Render (), nameBytes), "the numeric legacy attribute was kept");
	}

	// A tag holding both, with different values, reads Picard's; writing that back keeps both, as a write-back keeps a
	// field's other values (rule 5); the legacy item goes only on a set of another value.
	[ContractTestMethod]
	[DynamicData (nameof (LegacyRows))]
	public void LegacyAndPicardItems_WrittenBack_ChangesNothing (string carrier, string member, string legacyKey)
	{
		var tag = Carrier.Read (carrier, [Item (carrier, legacyKey, OtherValue), PicardItem (carrier, member, Value)]);
		var original = tag.Render ();

		Set (tag.Tag, member, Get (tag.Tag, member));

		CollectionAssert.AreEqual (original, tag.Render (), $"{carrier} {member}: writing back the value read changed a tag that also holds {legacyKey}");
	}

	// CopyTo writes the member through the same setter: the target keeps one item, Picard's.
	[ContractTestMethod]
	[DynamicData (nameof (LegacyRows))]
	public void CopyTo_OverALegacyItem_LeavesPicardsItemAlone (string carrier, string member, string legacyKey)
	{
		var source = Carrier.Read ("Vorbis", [PicardItem ("Vorbis", member, ThirdValue)]);
		var target = Carrier.Read (carrier, [Item (carrier, legacyKey, Value)]);

		source.Tag.CopyTo (target.Tag);
		var rendered = target.Render ();

		Assert.AreEqual (ThirdValue, Get (target.Tag, member));
		Assert.AreEqual (-1, IndexOf (rendered, ValueBytes (carrier, Value)), $"{carrier} kept the legacy {legacyKey} after a CopyTo");
		Assert.AreEqual (1, Count (rendered, PicardItem (carrier, member, ThirdValue)), $"{carrier} {member}: {Convert.ToHexString (rendered)}");
	}

	// A tag holding a Picard item and a legacy one with another value reads Picard's.
	[ContractTestMethod]
	[DynamicData (nameof (LegacyRows))]
	public void PicardItem_WinsOverLegacy (string carrier, string member, string legacyKey)
	{
		var tag = Carrier.Read (carrier, [Item (carrier, legacyKey, OtherValue), PicardItem (carrier, member, Value)]);

		Assert.AreEqual (Value, Get (tag.Tag, member));
	}

	static string PicardKey (string carrier, string member)
	{
		var row = Picard.Single (r => r.Member == member);
		return carrier switch {
			"ID3v2.4" or "ID3v2.3" => row.Id3,
			"MP4" => "com.apple.iTunes|" + row.Mp4,
			"ASF" => row.Asf,
			"APEv2" => row.Ape,
			_ => row.Vorbis,
		};
	}

	// A value as the format stores it: UTF-16LE in ASF, else ASCII for these values.
	static byte[] ValueBytes (string carrier, string value) =>
		carrier == "ASF" ? Encoding.Unicode.GetBytes (value) : Encoding.ASCII.GetBytes (value);

	static byte[] PicardItem (string carrier, string member, string value) => Item (carrier, PicardKey (carrier, member), value);

	static byte[] Item (string carrier, string key, string value) => carrier switch {
		"ID3v2.4" => key == "UFID" ? Id3Frame (4, "UFID", [.. "http://musicbrainz.org\0"u8, .. Encoding.ASCII.GetBytes (value)])
			: Id3Frame (4, "TXXX", [3, .. Encoding.UTF8.GetBytes (key), 0, .. Encoding.UTF8.GetBytes (value)]),
		"ID3v2.3" => key == "UFID" ? Id3Frame (3, "UFID", [.. "http://musicbrainz.org\0"u8, .. Encoding.ASCII.GetBytes (value)])
			: Id3Frame (3, "TXXX", [0, .. Encoding.Latin1.GetBytes (key), 0, .. Encoding.Latin1.GetBytes (value)]),
		"MP4" => Freeform (key.Contains ('|') ? key.Split ('|')[0] : "com.apple.iTunes", key.Contains ('|') ? key.Split ('|')[1] : key, value),
		"ASF" => AsfDescriptor (key, value),
		"APEv2" => ApeItem (key, value),
		_ => VorbisEntry (key, value),
	};

	static byte[] Id3Frame (int version, string id, byte[] body)
	{
		var frame = new byte[10 + body.Length];
		Encoding.ASCII.GetBytes (id).CopyTo (frame, 0);
		if (version == 4)
			Syncsafe.Write (frame.AsSpan (4, 4), body.Length);
		else
			BinaryPrimitives.WriteInt32BigEndian (frame.AsSpan (4, 4), body.Length);
		body.CopyTo (frame, 10);
		return frame;
	}

	static byte[] Box (string type, byte[] body)
	{
		var box = new byte[8 + body.Length];
		BinaryPrimitives.WriteInt32BigEndian (box, box.Length);
		Encoding.Latin1.GetBytes (type).CopyTo (box, 4);
		body.CopyTo (box, 8);
		return box;
	}

	static byte[] Freeform (string mean, string name, string value) =>
		Box ("----", [
			.. Box ("mean", [0, 0, 0, 0, .. Encoding.UTF8.GetBytes (mean)]),
			.. Box ("name", [0, 0, 0, 0, .. Encoding.UTF8.GetBytes (name)]),
			.. Box ("data", [0, 0, 0, 1, 0, 0, 0, 0, .. Encoding.UTF8.GetBytes (value)]),
		]);

	static byte[] AsfDescriptor (string name, string value)
	{
		byte[] nameBytes = [.. Encoding.Unicode.GetBytes (name), 0, 0];
		byte[] valueBytes = [.. Encoding.Unicode.GetBytes (value), 0, 0];
		var item = new byte[6 + nameBytes.Length + valueBytes.Length];
		BinaryPrimitives.WriteUInt16LittleEndian (item, (ushort)nameBytes.Length);
		nameBytes.CopyTo (item, 2);
		BinaryPrimitives.WriteUInt16LittleEndian (item.AsSpan (2 + nameBytes.Length), 0);
		BinaryPrimitives.WriteUInt16LittleEndian (item.AsSpan (4 + nameBytes.Length), (ushort)valueBytes.Length);
		valueBytes.CopyTo (item, 6 + nameBytes.Length);
		return item;
	}

	static byte[] ApeItem (string key, string value)
	{
		var valueBytes = Encoding.UTF8.GetBytes (value);
		var item = new byte[8 + key.Length + 1 + valueBytes.Length];
		BinaryPrimitives.WriteInt32LittleEndian (item, valueBytes.Length);
		Encoding.ASCII.GetBytes (key).CopyTo (item, 8);
		valueBytes.CopyTo (item, 8 + key.Length + 1);
		return item;
	}

	static byte[] VorbisEntry (string key, string value)
	{
		var text = Encoding.UTF8.GetBytes (key + "=" + value);
		var entry = new byte[4 + text.Length];
		BinaryPrimitives.WriteInt32LittleEndian (entry, text.Length);
		text.CopyTo (entry, 4);
		return entry;
	}

	/// <summary>A tag of one format read from items written out from its layout, and how it renders.</summary>
	sealed class Carrier
	{
		Carrier (Tag tag, Func<byte[]> render)
		{
			Tag = tag;
			Render = render;
		}

		public Tag Tag { get; }

		public Func<byte[]> Render { get; }

		public static Carrier Read (string carrier, byte[][] items)
		{
			byte[] all = [.. items.SelectMany (i => i)];
			switch (carrier) {
				case "ID3v2.4":
				case "ID3v2.3": {
						var header = new byte[10];
						"ID3"u8.CopyTo (header);
						header[3] = (byte)(carrier == "ID3v2.4" ? 4 : 3);
						Syncsafe.Write (header.AsSpan (6, 4), all.Length);
						var tag = Id3v2Tag.Read ([.. header, .. all]).Tag!;
						return new Carrier (tag, () => tag.Render ().ToArray ());
					}
				case "MP4": {
						var data = TestBuilders.Mp4.CreateWithIlstAtoms (items);
						var file = Mp4File.Read (data).File!;
						file.Tag ??= new Mp4Tag ();
						return new Carrier (file.Tag, () => file.Render (data).ToArray ());
					}
				case "ASF": {
						var count = new byte[2];
						BinaryPrimitives.WriteUInt16LittleEndian (count, (ushort)items.Length);
						var tag = new AsfTag (null, AsfExtendedContentDescription.Parse ([.. count, .. all]).Value);
						return new Carrier (tag, () => tag.Render ().ToArray ());
					}
				case "APEv2": {
						var footer = new byte[32];
						"APETAGEX"u8.CopyTo (footer);
						BinaryPrimitives.WriteInt32LittleEndian (footer.AsSpan (8), 2000);
						BinaryPrimitives.WriteInt32LittleEndian (footer.AsSpan (12), all.Length + 32);
						BinaryPrimitives.WriteInt32LittleEndian (footer.AsSpan (16), items.Length);
						var tag = ApeTag.Parse ([.. all, .. footer]).Tag!;
						return new Carrier (tag, () => tag.Render ().ToArray ());
					}
				default: {
						var head = new byte[4 + 4 + 4];
						BinaryPrimitives.WriteInt32LittleEndian (head, 4);
						"test"u8.CopyTo (head.AsSpan (4));
						BinaryPrimitives.WriteInt32LittleEndian (head.AsSpan (8), items.Length);
						var tag = VorbisComment.Read ([.. head, .. all]).Tag!;
						return new Carrier (tag, () => tag.Render ().ToArray ());
					}
			}
		}
	}

	static string? Get (Tag tag, string member) => (string?)typeof (Tag).GetProperty (member)!.GetValue (tag);

	static void Set (Tag tag, string member, string? value) => typeof (Tag).GetProperty (member)!.SetValue (tag, value);

	static int IndexOf (byte[] data, byte[] item) => data.AsSpan ().IndexOf (item);

	static int Count (byte[] data, byte[] item)
	{
		var count = 0;
		for (var at = 0; at <= data.Length - item.Length; at++) {
			if (data.AsSpan (at, item.Length).SequenceEqual (item))
				count++;
		}
		return count;
	}
}
