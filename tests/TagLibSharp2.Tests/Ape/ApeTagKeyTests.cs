// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Reflection;
using System.Text;
using TagLibSharp2.Ape;
using TagLibSharp2.Core;
using TagLibSharp2.Tests.Core;

namespace TagLibSharp2.Tests.Ape;

/// <summary>
/// The APEv2 item key each property is stored under. Another tagger finds a value by its key, so a property that
/// reads back what it wrote can still be lost to every other reader. Each row sets the property on an empty tag and
/// reads the one item of the rendered bytes from the item layout itself (<see cref="WrittenItem"/>), then reads an
/// item of that key, built by the Kit, through the property. The value is compared byte for byte: only a key's case is
/// insignificant, and a zero byte in a value would make it two values.
/// <see cref="Kit.Golden.PicardTagMappingTests"/> holds the MusicBrainz, AcoustID, ASIN, Barcode and CatalogNumber
/// keys, and <c>PicardMovementMappingTests</c> the movement keys.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Ape")]
public class ApeTagKeyTests
{
	/// <summary>
	/// The keys the APE key table defines (https://wiki.hydrogenaud.io/index.php?title=APE_key), in the case it gives
	/// them: Title, Subtitle, Artist, Album, Publisher ("Record label or publisher"), Conductor, Composer, Comment,
	/// Copyright, Year ("Release date"), Genre, Media ("Source"), ISRC and Language.
	/// </summary>
	[TestMethod]
	[DataRow ("Title", "Title")]
	[DataRow ("Subtitle", "Subtitle")]
	[DataRow ("Artist", "Artist")]
	[DataRow ("Album", "Album")]
	[DataRow ("Publisher", "Publisher")]
	[DataRow ("Conductor", "Conductor")]
	[DataRow ("Composer", "Composer")]
	[DataRow ("Comment", "Comment")]
	[DataRow ("Copyright", "Copyright")]
	[DataRow ("Year", "Year")]
	[DataRow ("Genre", "Genre")]
	[DataRow ("MediaType", "Media")]
	[DataRow ("Isrc", "ISRC")]
	[DataRow ("Language", "Language")]
	public void Property_IsStoredUnderTheKeyTheApeKeyTableDefines (string property, string key)
	{
		var (writtenKey, writtenValue) = WrittenItem (property);

		Assert.AreEqual (key, writtenKey, $"the key {property} is written under");
		CollectionAssert.AreEqual ("v1"u8.ToArray (), writtenValue, $"the value {property} is written as");
		AssertReads (property, key);
	}

	/// <summary>
	/// The keys the APE key table does not define, as MusicBrainz Picard names them in the APEv2 column of its tag
	/// mapping (https://picard-docs.musicbrainz.org/en/v3.0/appendices/tag_mapping.html): albumartist, discsubtitle,
	/// grouping, remixer, key, mood, encodedby, encodersettings, lyrics, work, the sort names and the ReplayGain
	/// values. The comparison of the key ignores case: two keys may not differ in case alone and a reader is to ignore
	/// it (APE Tag Item, https://wiki.hydrogenaud.io/index.php?title=APE_Tag_Item), so the case is not what another
	/// reader finds the item by. The value is the bytes given.
	/// </summary>
	[TestMethod]
	[DataRow ("AlbumArtist", "Album Artist")]
	[DataRow ("DiscSubtitle", "DiscSubtitle")]
	[DataRow ("Grouping", "Grouping")]
	[DataRow ("Remixer", "MixArtist")]
	[DataRow ("InitialKey", "Key")]
	[DataRow ("Mood", "Mood")]
	[DataRow ("EncodedBy", "EncodedBy")]
	[DataRow ("EncoderSettings", "EncoderSettings")]
	[DataRow ("Lyrics", "Lyrics")]
	[DataRow ("Work", "Work")]
	[DataRow ("TitleSort", "TITLESORT")]
	[DataRow ("ArtistSort", "ARTISTSORT")]
	[DataRow ("AlbumSort", "ALBUMSORT")]
	[DataRow ("AlbumArtistSort", "ALBUMARTISTSORT")]
	[DataRow ("ComposerSort", "COMPOSERSORT")]
	[DataRow ("ReplayGainTrackGain", "REPLAYGAIN_TRACK_GAIN")]
	[DataRow ("ReplayGainTrackPeak", "REPLAYGAIN_TRACK_PEAK")]
	[DataRow ("ReplayGainAlbumGain", "REPLAYGAIN_ALBUM_GAIN")]
	[DataRow ("ReplayGainAlbumPeak", "REPLAYGAIN_ALBUM_PEAK")]
	public void Property_IsStoredUnderTheKeyPicardUses (string property, string key)
	{
		var (writtenKey, writtenValue) = WrittenItem (property);

		Assert.IsTrue (string.Equals (key, writtenKey, StringComparison.OrdinalIgnoreCase), $"{property} is written under {writtenKey}, not {key}");
		CollectionAssert.AreEqual ("v1"u8.ToArray (), writtenValue, $"the value {property} is written as");
		AssertReads (property, key);
	}

	/// <summary>
	/// Picard's "bpm" is the item BPM, the number as text, and its "compilation" the item Compilation, "1 for Various
	/// Artist albums, otherwise empty" (Picard documentation, "Basic Tags").
	/// </summary>
	[TestMethod]
	public void BeatsPerMinuteAndCompilation_AreStoredAsPicardStoresThem ()
	{
		CollectionAssert.AreEqual ((string[])["BPM=120"], ApeTagItemOrderTests.Keys (new ApeTag { BeatsPerMinute = 120 }.Render ().ToArray ()));
		CollectionAssert.AreEqual ((string[])["Compilation=1"], ApeTagItemOrderTests.Keys (new ApeTag { IsCompilation = true }.Render ().ToArray ()));

		var read = ApeTag.Parse (ApeTagItemOrderTests.Tag (true, ["BPM=120", "Compilation=1"])).Tag!;
		Assert.AreEqual (120u, read.BeatsPerMinute);
		Assert.IsTrue (read.IsCompilation);
	}

	/// <summary>
	/// A comma in a value is part of the value: a name written "family name, given name" is one item value, and
	/// reads back whole. The keys are those of the two tables above, in any case. The value written is the text in
	/// ASCII, one byte a character, with nothing put in or taken out: a zero byte after the comma would make it two
	/// values, and a letter in another case another name.
	/// </summary>
	[TestMethod]
	[DataRow ("TitleSort", "TITLESORT", "Title, The")]
	[DataRow ("ArtistSort", "ARTISTSORT", "Beatles, The")]
	[DataRow ("ComposerSort", "COMPOSERSORT", "Beethoven, Ludwig van")]
	[DataRow ("Work", "Work", "Symphony No. 9 in D minor, Op. 125")]
	public void Property_KeepsACommaInItsValue (string property, string key, string value)
	{
		var (writtenKey, writtenValue) = WrittenItem (property, value);

		Assert.IsTrue (string.Equals (key, writtenKey, StringComparison.OrdinalIgnoreCase), $"{property} is written under {writtenKey}, not {key}");
		CollectionAssert.AreEqual (Encoding.ASCII.GetBytes (value), writtenValue, $"the value {property} is written as");
		AssertReads (property, key, value);
	}

	/// <summary>
	/// Lyrics of five lines, the third of them empty, in two scripts, with either line break. The item value is the
	/// text in UTF-8 with every line break as it was given (LF is 0A, CR LF is 0D 0A; 日本語の歌詞 is E6 97 A5, E6 9C
	/// AC, E8 AA 9E, E3 81 AE, E6 AD 8C, E8 A9 9E and 二行目 is E4 BA 8C, E8 A1 8C, E7 9B AE), and an item of those bytes
	/// reads as the whole text.
	/// </summary>
	[TestMethod]
	[DataRow ("\n")]
	[DataRow ("\r\n")]
	public void Lyrics_KeepEveryLineAndLineBreak (string lineBreak)
	{
		var lyrics = string.Join (lineBreak, "First verse", "Second line", "", "日本語の歌詞", "二行目");
		byte[] ending = lineBreak == "\n" ? [0x0A] : [0x0D, 0x0A];
		byte[] value = [
			.. "First verse"u8, .. ending,
			.. "Second line"u8, .. ending,
			.. ending,
			0xE6, 0x97, 0xA5, 0xE6, 0x9C, 0xAC, 0xE8, 0xAA, 0x9E, 0xE3, 0x81, 0xAE, 0xE6, 0xAD, 0x8C, 0xE8, 0xA9, 0x9E, .. ending,
			0xE4, 0xBA, 0x8C, 0xE8, 0xA1, 0x8C, 0xE7, 0x9B, 0xAE];
		var stored = TestBuilders.Ape.CreateItemTag (false, [("Lyrics", 0, value)]);

		var tag = new ApeTag { Lyrics = lyrics };

		Assert.AreEqual (lyrics, tag.Lyrics, "the lyrics set");
		CollectionAssert.AreEqual (stored, tag.Render ().ToArray (), "the tag written");
		var read = ApeTag.Parse (stored);
		Assert.IsTrue (read.IsSuccess, read.Error);
		Assert.AreEqual (lyrics, read.Tag!.Lyrics, "the lyrics read");
	}

	/// <summary>Every public settable property of an <see cref="ApeTag"/>, those of <see cref="Tag"/> and its own.</summary>
	public static IEnumerable<object[]> Members =>
		typeof (ApeTag).GetProperties (BindingFlags.Public | BindingFlags.Instance)
			.Where (property => property.GetSetMethod () is not null)
			.OrderBy (property => property.Name, StringComparer.Ordinal)
			.Select (property => new object[] { property.Name });

	// The members an APEv2 tag has no item for yet (#371, and a performer's role, which only ID3v2.4 defines): a set
	// writes nothing.
	static readonly string[] Unmapped = ["AlbumArtistsSort", "ComposersSort", "PerformersRole", "PerformersSort"];

	/// <summary>
	/// A member set to a value writes at least one item, and set to nothing (null, false, an empty list) leaves none:
	/// the rendered tag, read by <see cref="ApeTagItemOrderTests.Keys"/>, holds no item, and the member reads as
	/// nothing. A setter that ignored null or false would leave its item in the bytes.
	/// </summary>
	[TestMethod]
	[DynamicData (nameof (Members))]
	public void Member_SetToNothing_LeavesNoItem (string name)
	{
		var member = typeof (ApeTag).GetProperty (name)!;
		var tag = new ApeTag ();
		Assert.IsTrue (TagMemberSamples.IsNothing (TagMemberSamples.Describe (member, tag)), $"{name} of an empty tag reads {TagMemberSamples.Describe (member, tag)}");

		member.SetValue (tag, TagMemberSamples.Sample (member));
		var written = ApeTagItemOrderTests.Keys (tag.Render ().ToArray ());
		if (Unmapped.Contains (name)) {
			Assert.IsEmpty (written, $"{name} is listed as unmapped but wrote {string.Join (", ", written)}");
			return;
		}

		Assert.IsNotEmpty (written, $"{name} wrote no item");

		member.SetValue (tag, TagMemberSamples.Cleared (member));

		var left = ApeTagItemOrderTests.Keys (tag.Render ().ToArray ());
		Assert.IsEmpty (left, $"{name} set to nothing left {string.Join (", ", left)}");
		Assert.IsTrue (TagMemberSamples.IsNothing (TagMemberSamples.Describe (member, tag)), $"{name} set to nothing reads {TagMemberSamples.Describe (member, tag)}");
	}

	/// <summary>
	/// The key and the value bytes of the one item a tag holds after <paramref name="property"/> alone is set to
	/// <paramref name="value"/>, read from the rendered bytes by the item layout (APE Tag Item): the value size, the
	/// flags, the key, a zero byte and the value. The item is a text item (flags 0) and is all there is between the
	/// start of the tag, or its header, and the footer, whose item count is 1.
	/// </summary>
	static (string Key, byte[] Value) WrittenItem (string property, string value = "v1")
	{
		var tag = new ApeTag ();
		typeof (ApeTag).GetProperty (property)!.SetValue (tag, value);

		var bytes = tag.Render ().ToArray ();

		var start = bytes.AsSpan (0, 8).SequenceEqual ("APETAGEX"u8) && bytes.Length > 32 ? 32 : 0;
		var footer = bytes.Length - 32;
		Assert.AreEqual (1u, BinaryPrimitives.ReadUInt32LittleEndian (bytes.AsSpan (footer + 16)), $"{property}: the item count");
		var size = BinaryPrimitives.ReadInt32LittleEndian (bytes.AsSpan (start));
		Assert.AreEqual (0u, BinaryPrimitives.ReadUInt32LittleEndian (bytes.AsSpan (start + 4)), $"{property}: the item flags");
		var keyEnd = Array.IndexOf (bytes, (byte)0, start + 8);
		Assert.AreEqual (footer, keyEnd + 1 + size, $"{property}: the one item ends where the footer starts");
		return (Encoding.ASCII.GetString (bytes, start + 8, keyEnd - start - 8), bytes[(keyEnd + 1)..footer]);
	}

	static void AssertReads (string property, string key, string value = "v1")
	{
		var read = ApeTag.Parse (ApeTagItemOrderTests.Tag (true, [key + "=" + value]));

		Assert.IsTrue (read.IsSuccess, read.Error);
		Assert.AreEqual (value, typeof (ApeTag).GetProperty (property)!.GetValue (read.Tag), $"{property} does not read the item {key}");
	}
}
