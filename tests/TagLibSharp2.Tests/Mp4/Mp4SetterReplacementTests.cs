// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Text;
using TagLibSharp2.Mp4;

namespace TagLibSharp2.Tests.Mp4;

/// <summary>
/// Setting a property replaces every item its getter reads, so a reader that shows all of
/// them (ffprobe joins them with ';') sees only the new value.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Mp4")]
public class Mp4SetterReplacementTests
{
	const string QuickTime = "com.apple.quicktime.";
	static readonly byte[] Location = TestBuilders.Mp4.CreateMdtaItem (2, "+12.3456-065.4321/");

	// Properties whose getter reads an iTunes atom, a legacy alias, and the QuickTime mdta key.
	[TestMethod]
	[DataRow ("Title", "©nam", "title")]
	[DataRow ("Artist", "©ART", "artist")]
	[DataRow ("Album", "©alb", "album")]
	[DataRow ("Comment", "©cmt", "comment")]
	[DataRow ("Year", "©day", "year")]
	[DataRow ("Description", "desc", "description")]
	[DataRow ("Publisher", "©pub", "publisher")]
	[DataRow ("Genre", "©gen", "genre")]
	[DataRow ("Copyright", "cprt", "copyright")]
	public void Setter_ReplacesEveryItemItsGetterReads (string property, string atom, string mdtaKey)
	{
		var items = new List<byte[]> {
			TestBuilders.Mp4.CreateMdtaItem (1, "Old-mdta"),
			Location,
			Text (atom, "Old-itunes")
		};
		if (property == "Genre")
			items.Add (TestBuilders.Mp4.CreateIlstChild ("gnre", 0, [0x00, 0x4A]));
		if (property == "Copyright")
			items.Add (Text ("©cpy", "Old-alias"));
		var data = TestBuilders.Mp4.CreateWithMdtaIlst ([QuickTime + mdtaKey, QuickTime + "location.ISO6709"], [.. items]);

		var file = Mp4File.Read (data).File!;
		Assert.AreEqual ("Old-itunes", Get (file.Tag!, property));

		Set (file.Tag!, property, "New");
		var rendered = file.Render (data).ToArray ();
		Assert.AreEqual (-1, rendered.AsSpan ().IndexOf ("Old-"u8), "an old value is still written");
		Assert.AreEqual (0, Count (rendered, "gnre"u8));
		Mp4QuickTimeKeysTests.AssertOnlyKeyedItems (rendered, keyCount: 2);
		Assert.AreEqual (1, Count (rendered, Location));
		Assert.AreEqual ("New", Get (Mp4File.Read (rendered).File!.Tag!, property));

		Set (file.Tag!, property, null);
		var cleared = file.Render (data).ToArray ();
		Assert.AreEqual (-1, cleared.AsSpan ().IndexOf ("Old-"u8), "an old value is still written");
		Assert.AreEqual (-1, cleared.AsSpan ().IndexOf ("New"u8));
		Assert.AreEqual (1, Count (cleared, Location));
		Assert.IsNull (Get (Mp4File.Read (cleared).File!.Tag!, property));
	}

	// An mdta item is read when no iTunes atom has the value. Apple names the keys
	// com.apple.quicktime.*; ffmpeg's use_metadata_tags writes the bare names.
	[TestMethod]
	[DataRow ("Title", "com.apple.quicktime.title")]
	[DataRow ("Title", "title")]
	[DataRow ("Artist", "artist")]
	[DataRow ("Album", "com.apple.quicktime.album")]
	[DataRow ("Comment", "comment")]
	[DataRow ("Year", "com.apple.quicktime.year")]
	[DataRow ("Description", "description")]
	[DataRow ("Publisher", "com.apple.quicktime.publisher")]
	[DataRow ("Genre", "genre")]
	[DataRow ("Copyright", "com.apple.quicktime.copyright")]
	public void Getter_ReadsQuickTimeKey (string property, string key)
	{
		var data = TestBuilders.Mp4.CreateWithMdtaIlst ([key], TestBuilders.Mp4.CreateMdtaItem (1, "From mdta"));

		var file = Mp4File.Read (data).File!;
		Assert.AreEqual ("From mdta", Get (file.Tag!, property));

		// An unedited save keeps the item as it was.
		var rendered = file.Render (data).ToArray ();
		Assert.AreEqual (1, Count (rendered, TestBuilders.Mp4.CreateMdtaItem (1, "From mdta")));
	}

	[TestMethod]
	public void Getter_IgnoresKeyIndexItemsOutsideAnMdtaHandler ()
	{
		// In an iTunes (mdir) meta, a numeric type is just an unknown atom, even beside a keys atom.
		var item = TestBuilders.Mp4.CreateMdtaItem (1, "Not a title");
		var data = TestBuilders.Mp4.CreateWithKeyedIlst ("mdir", ["title"], item);
		var file = Mp4File.Read (data).File!;
		Assert.IsNull (file.Title);

		file.Title = "New";
		Assert.AreEqual (1, Count (file.Render (data).ToArray (), item));
	}

	[TestMethod]
	public void Getter_IgnoresUnmappedAndOutOfRangeKeys ()
	{
		byte[][] items = [
			TestBuilders.Mp4.CreateMdtaItem (1, "A"),
			TestBuilders.Mp4.CreateMdtaItem (2, "B"),
			TestBuilders.Mp4.CreateMdtaItem (3, "C")];
		var data = TestBuilders.Mp4.CreateWithMdtaIlst (["com.apple.quicktime.title.extra", "custom"], items);
		var file = Mp4File.Read (data).File!;
		Assert.IsNull (file.Title);

		// Unmapped items are kept. Item 3 has no key, and the new title key takes index 3, so it goes.
		file.Title = "New";
		var rendered = file.Render (data).ToArray ();
		Assert.AreEqual (1, Count (rendered, items[0]));
		Assert.AreEqual (1, Count (rendered, items[1]));
		Assert.AreEqual (0, Count (rendered, items[2]));
		Assert.AreEqual ("New", Mp4File.Read (rendered).File!.Title);
	}

	[TestMethod]
	public void Clear_RemovesQuickTimeItems ()
	{
		var data = TestBuilders.Mp4.CreateWithMdtaIlst (["title"], TestBuilders.Mp4.CreateMdtaItem (1, "Old-mdta"));
		var file = Mp4File.Read (data).File!;
		file.Tag!.Clear ();
		Assert.IsNull (file.Title);
		file.Title = "New";

		var rendered = file.Render (data).ToArray ();
		Assert.AreEqual (-1, rendered.AsSpan ().IndexOf ("Old-"u8));
		Assert.AreEqual ("New", Mp4File.Read (rendered).File!.Title);
	}

	// Aliases: QuickTime user data atoms (©com composer, ©swr software), the 3GPP asset names titl,
	// albm and dscp as ExifTool reads them inside ilst, and ©st3, which ffprobe and ExifTool both read
	// as the subtitle.
	[TestMethod]
	[DataRow ("Title", "©nam", "titl")]
	[DataRow ("Album", "©alb", "albm")]
	[DataRow ("Description", "desc", "dscp")]
	[DataRow ("Composer", "©wrt", "©com")]
	[DataRow ("EncoderSettings", "©too", "©swr")]
	public void AliasAtom_IsReadAndReplaced (string property, string atom, string alias)
	{
		var aliasOnly = TestBuilders.Mp4.CreateWithIlstAtoms (Text (alias, "Old-alias"));
		var file = Mp4File.Read (aliasOnly).File!;
		Assert.AreEqual ("Old-alias", Get (file.Tag!, property));
		var unedited = file.Render (aliasOnly).ToArray ();
		Assert.AreEqual (1, Count (unedited, Text (alias, "Old-alias")));

		var data = TestBuilders.Mp4.CreateWithIlstAtoms (Text (alias, "Old-alias"), Text (atom, "Old-main"));
		file = Mp4File.Read (data).File!;
		Assert.AreEqual ("Old-main", Get (file.Tag!, property));

		Set (file.Tag!, property, "New");
		var rendered = file.Render (data).ToArray ();
		Assert.AreEqual (-1, rendered.AsSpan ().IndexOf ("Old-"u8));
		Assert.AreEqual (0, Count (rendered, TestBuilders.Mp4.CreateFourCc (alias)));
		Assert.AreEqual ("New", Get (Mp4File.Read (rendered).File!.Tag!, property));

		Set (file.Tag!, property, null);
		var cleared = file.Render (data).ToArray ();
		Assert.AreEqual (0, Count (cleared, TestBuilders.Mp4.CreateFourCc (alias)));
		Assert.AreEqual (0, Count (cleared, TestBuilders.Mp4.CreateFourCc (atom)));
	}

	[TestMethod]
	public void SubtitleAlias_IsReadAndReplaced ()
	{
		var data = TestBuilders.Mp4.CreateWithIlstAtoms (Text ("©st3", "Old-alias"));
		var file = Mp4File.Read (data).File!;
		Assert.AreEqual ("Old-alias", file.Tag!.Subtitle);

		file.Tag.Subtitle = "New";
		var rendered = file.Render (data).ToArray ();
		Assert.AreEqual (0, Count (rendered, TestBuilders.Mp4.CreateFourCc ("©st3")));
		Assert.AreEqual ("New", Mp4File.Read (rendered).File!.Tag!.Subtitle);
	}

	// Not aliases: Apple names ©aut (author) and ©inf (information) apart from artist and comment,
	// and only ExifTool folds ©des and grup into a mapped field. They are kept as they are.
	[TestMethod]
	[DataRow ("Artist", "©aut")]
	[DataRow ("Comment", "©inf")]
	[DataRow ("Description", "©des")]
	[DataRow ("Grouping", "grup")]
	public void NonAliasAtom_IsKept (string property, string atom)
	{
		var kept = Text (atom, "Kept");
		var data = TestBuilders.Mp4.CreateWithIlstAtoms (kept);
		var file = Mp4File.Read (data).File!;
		Assert.IsNull (Get (file.Tag!, property));

		Set (file.Tag!, property, "New");
		Assert.AreEqual (1, Count (file.Render (data).ToArray (), kept));
	}

	// Properties whose getter reads one iTunes atom. A malformed atom of the same type is kept on
	// other saves, so the setter must drop it too.
	[TestMethod]
	[DataRow ("AlbumArtist", "aART")]
	[DataRow ("Composer", "©wrt")]
	[DataRow ("Grouping", "©grp")]
	[DataRow ("Lyrics", "©lyr")]
	[DataRow ("EncoderSettings", "©too")]
	[DataRow ("EncodedBy", "©enc")]
	[DataRow ("AlbumSort", "soal")]
	[DataRow ("ArtistSort", "soar")]
	[DataRow ("TitleSort", "sonm")]
	[DataRow ("AlbumArtistSort", "soaa")]
	[DataRow ("ComposerSort", "soco")]
	[DataRow ("Work", "©wrk")]
	[DataRow ("Movement", "©mvn")]
	[DataRow ("PodcastFeedUrl", "purl")]
	[DataRow ("PodcastEpisodeGuid", "egid")]
	[DataRow ("PodcastCategory", "catg")]
	[DataRow ("PodcastKeywords", "keyw")]
	public void TextSetter_ReplacesItsAtomAndMalformedTwin (string property, string atom)
	{
		var data = TestBuilders.Mp4.CreateWithIlstAtoms (
			Text (atom, "Old-value"),
			TestBuilders.Mp4.CreateBox (atom, [0x01, 0x02, 0x03, 0x04]));

		var file = Mp4File.Read (data).File!;
		Assert.AreEqual ("Old-value", Get (file.Tag!, property));

		Set (file.Tag!, property, "New");
		var rendered = file.Render (data).ToArray ();
		Assert.AreEqual (1, Count (rendered, TestBuilders.Mp4.CreateFourCc (atom)));
		Assert.AreEqual (-1, rendered.AsSpan ().IndexOf ("Old-"u8));
		Assert.AreEqual ("New", Get (Mp4File.Read (rendered).File!.Tag!, property));

		Set (file.Tag!, property, null);
		Assert.AreEqual (0, Count (file.Render (data).ToArray (), TestBuilders.Mp4.CreateFourCc (atom)));
	}

	// Where each name comes from:
	// - The MusicBrainz names under com.apple.iTunes are Picard's (Picard documentation, "Tag Mapping", MP4 column); the
	//   recording ID is "MusicBrainz Track Id" there.
	// - The same names under org.musicbrainz, and "MusicBrainz Recording Id", are what this library wrote before 0.8.0
	//   (#364): no other writer uses them, and they are read and replaced so an old file loses its stale item.
	// - The lowercase replaygain_* names are the ones in taglib-samples/sample_replaygain.m4a, which ExifTool lists
	//   (measured for the audit in #350). Picard writes them in upper case; that spelling is read too and replaced
	//   by the lower-case one on a set (#393, ReplayGainSetter_ReplacesAnyCasing).
	// - "ORIGINAL YEAR", R128_TRACK_GAIN, R128_ALBUM_GAIN and date_tagged are this library's own choice: Picard's table
	//   has no MP4 name for them and no reader is known to show them. Their rows pin only that a set replaces the item
	//   the getter reads.
	[TestMethod]
	[DataRow ("GaplessInfo", "com.apple.iTunes", "iTunSMPB")]
	[DataRow ("MusicBrainzRecordingId", "com.apple.iTunes", "MusicBrainz Track Id")]
	[DataRow ("MusicBrainzReleaseId", "com.apple.iTunes", "MusicBrainz Album Id")]
	[DataRow ("MusicBrainzArtistId", "com.apple.iTunes", "MusicBrainz Artist Id")]
	[DataRow ("MusicBrainzAlbumArtistId", "com.apple.iTunes", "MusicBrainz Album Artist Id")]
	[DataRow ("MusicBrainzReleaseGroupId", "com.apple.iTunes", "MusicBrainz Release Group Id")]
	[DataRow ("MusicBrainzWorkId", "com.apple.iTunes", "MusicBrainz Work Id")]
	[DataRow ("MusicBrainzDiscId", "com.apple.iTunes", "MusicBrainz Disc Id")]
	[DataRow ("MusicBrainzReleaseStatus", "com.apple.iTunes", "MusicBrainz Album Status")]
	[DataRow ("MusicBrainzReleaseType", "com.apple.iTunes", "MusicBrainz Album Type")]
	[DataRow ("MusicBrainzReleaseCountry", "com.apple.iTunes", "MusicBrainz Album Release Country")]
	[DataRow ("MusicBrainzTrackId", "org.musicbrainz", "MusicBrainz Track Id")]
	[DataRow ("MusicBrainzReleaseId", "org.musicbrainz", "MusicBrainz Album Id")]
	[DataRow ("MusicBrainzArtistId", "org.musicbrainz", "MusicBrainz Artist Id")]
	[DataRow ("MusicBrainzAlbumArtistId", "org.musicbrainz", "MusicBrainz Album Artist Id")]
	[DataRow ("MusicBrainzReleaseGroupId", "org.musicbrainz", "MusicBrainz Release Group Id")]
	[DataRow ("MusicBrainzWorkId", "org.musicbrainz", "MusicBrainz Work Id")]
	[DataRow ("MusicBrainzRecordingId", "org.musicbrainz", "MusicBrainz Recording Id")]
	[DataRow ("MusicBrainzDiscId", "org.musicbrainz", "MusicBrainz Disc Id")]
	[DataRow ("MusicBrainzReleaseStatus", "org.musicbrainz", "MusicBrainz Album Status")]
	[DataRow ("MusicBrainzReleaseType", "org.musicbrainz", "MusicBrainz Album Type")]
	[DataRow ("MusicBrainzReleaseCountry", "org.musicbrainz", "MusicBrainz Album Release Country")]
	[DataRow ("Isrc", "com.apple.iTunes", "ISRC")]
	[DataRow ("Conductor", "com.apple.iTunes", "CONDUCTOR")]
	[DataRow ("OriginalReleaseDate", "com.apple.iTunes", "ORIGINAL YEAR")]
	[DataRow ("ReplayGainTrackGain", "com.apple.iTunes", "replaygain_track_gain")]
	[DataRow ("ReplayGainTrackPeak", "com.apple.iTunes", "replaygain_track_peak")]
	[DataRow ("ReplayGainAlbumGain", "com.apple.iTunes", "replaygain_album_gain")]
	[DataRow ("ReplayGainAlbumPeak", "com.apple.iTunes", "replaygain_album_peak")]
	[DataRow ("R128TrackGain", "com.apple.iTunes", "R128_TRACK_GAIN")]
	[DataRow ("R128AlbumGain", "com.apple.iTunes", "R128_ALBUM_GAIN")]
	[DataRow ("AcoustIdId", "com.apple.iTunes", "Acoustid Id")]
	[DataRow ("AcoustIdFingerprint", "com.apple.iTunes", "Acoustid Fingerprint")]
	[DataRow ("InitialKey", "com.apple.iTunes", "initialkey")]
	[DataRow ("Remixer", "com.apple.iTunes", "REMIXER")]
	[DataRow ("Mood", "com.apple.iTunes", "MOOD")]
	[DataRow ("Subtitle", "com.apple.iTunes", "SUBTITLE")]
	[DataRow ("Barcode", "com.apple.iTunes", "BARCODE")]
	[DataRow ("CatalogNumber", "com.apple.iTunes", "CATALOGNUMBER")]
	[DataRow ("AmazonId", "com.apple.iTunes", "ASIN")]
	[DataRow ("DateTagged", "com.apple.iTunes", "date_tagged")]
	[DataRow ("Language", "com.apple.iTunes", "LANGUAGE")]
	[DataRow ("MediaType", "com.apple.iTunes", "MEDIA")]
	public void FreeformSetter_ReplacesItsFieldAndEmptyTwin (string property, string mean, string name)
	{
		var data = TestBuilders.Mp4.CreateWithIlstAtoms (
			TestBuilders.Mp4.CreateFreeformAtom (mean, name, "Old-value"),
			TestBuilders.Mp4.CreateFreeformAtomWithoutData (mean, name));

		var file = Mp4File.Read (data).File!;
		Assert.AreEqual ("Old-value", Get (file.Tag!, property));

		Set (file.Tag!, property, "New");
		var rendered = file.Render (data).ToArray ();
		Assert.AreEqual (1, Count (rendered, "----"u8));
		Assert.AreEqual (-1, rendered.AsSpan ().IndexOf ("Old-"u8));
		Assert.AreEqual ("New", Get (Mp4File.Read (rendered).File!.Tag!, property));

		// A name under com.apple.iTunes is the one written: the item on disk is that mean, that name and one UTF-8 data
		// atom. (A pre-0.8.0 name is replaced by Picard's; Kit/Golden/PicardTagMappingTests has where it goes.)
		if (mean == "com.apple.iTunes")
			Assert.AreEqual (1, Count (rendered, TestBuilders.Mp4.CreateFreeformAtom (mean, name, "New")), $"{property} is not written as ----:{mean}:{name}");

		Set (file.Tag!, property, null);
		Assert.AreEqual (0, Count (file.Render (data).ToArray (), "----"u8));
	}

	[TestMethod]
	[DataRow ("ReplayGainTrackGain", "replaygain_track_gain", "REPLAYGAIN_TRACK_GAIN")]
	[DataRow ("ReplayGainTrackPeak", "replaygain_track_peak", "REPLAYGAIN_TRACK_PEAK")]
	[DataRow ("ReplayGainAlbumGain", "replaygain_album_gain", "REPLAYGAIN_ALBUM_GAIN")]
	[DataRow ("ReplayGainAlbumPeak", "replaygain_album_peak", "REPLAYGAIN_ALBUM_PEAK")]
	public void ReplayGainSetter_ReplacesAnyCasing (string property, string name, string upperName)
	{
		// Picard's upper-case spelling alone is read, and a set writes the lower-case name in its place.
		var data = TestBuilders.Mp4.CreateWithIlstAtoms (
			TestBuilders.Mp4.CreateFreeformAtom ("com.apple.iTunes", upperName, "-6.5 dB"));
		var file = Mp4File.Read (data).File!;
		Assert.AreEqual ("-6.5 dB", Get (file.Tag!, property));

		Set (file.Tag!, property, "-1.0 dB");
		var rendered = file.Render (data).ToArray ();
		Assert.AreEqual (1, Count (rendered, "----"u8));
		Assert.AreEqual (1, Count (rendered, TestBuilders.Mp4.CreateFreeformAtom ("com.apple.iTunes", name, "-1.0 dB")));
		Assert.AreEqual ("-1.0 dB", Get (Mp4File.Read (rendered).File!.Tag!, property));

		Set (file.Tag!, property, null);
		Assert.AreEqual (0, Count (file.Render (data).ToArray (), "----"u8));

		// Both spellings at once: the lower-case value is read, and a set drops the other spelling.
		var both = TestBuilders.Mp4.CreateWithIlstAtoms (
			TestBuilders.Mp4.CreateFreeformAtom ("com.apple.iTunes", upperName, "-9.0 dB"),
			TestBuilders.Mp4.CreateFreeformAtom ("com.apple.iTunes", name, "-6.5 dB"));
		var bothFile = Mp4File.Read (both).File!;
		Assert.AreEqual ("-6.5 dB", Get (bothFile.Tag!, property));

		Set (bothFile.Tag!, property, "-1.0 dB");
		var bothRendered = bothFile.Render (both).ToArray ();
		Assert.AreEqual (1, Count (bothRendered, "----"u8));
		Assert.AreEqual (-1, bothRendered.AsSpan ().IndexOf ("-9.0"u8));
		Assert.AreEqual ("-1.0 dB", Get (Mp4File.Read (bothRendered).File!.Tag!, property));
	}

	// Further shapes of #393, on one of the four names: the rule is the same for each (ReplayGainSetter_ReplacesAnyCasing).
	// Only the two spellings a known writer uses are read. Another casing is a custom field, left as it is.
	[TestMethod]
	public void ReplayGain_MixedCaseName_IsNotTheProperty ()
	{
		var item = TestBuilders.Mp4.CreateFreeformAtom ("com.apple.iTunes", "ReplayGain_Track_Gain", "-2.0 dB");
		var data = TestBuilders.Mp4.CreateWithIlstAtoms (item);
		var file = Mp4File.Read (data).File!;
		Assert.IsNull (file.Tag!.ReplayGainTrackGain);

		file.Tag.ReplayGainTrackGain = "-1.0 dB";

		var rendered = file.Render (data).ToArray ();
		Assert.AreEqual (2, Count (rendered, "----"u8));
		Assert.AreEqual (1, Count (rendered, item));
		Assert.AreEqual (1, Count (rendered, TestBuilders.Mp4.CreateFreeformAtom ("com.apple.iTunes", "replaygain_track_gain", "-1.0 dB")));
	}

	[TestMethod]
	public void ReplayGain_LowerCaseItemFirst_IsTheOneRead_AndASetDropsTheOther ()
	{
		var data = TestBuilders.Mp4.CreateWithIlstAtoms (
			TestBuilders.Mp4.CreateFreeformAtom ("com.apple.iTunes", "replaygain_track_gain", "-6.5 dB"),
			TestBuilders.Mp4.CreateFreeformAtom ("com.apple.iTunes", "REPLAYGAIN_TRACK_GAIN", "-9.0 dB"));
		var file = Mp4File.Read (data).File!;
		Assert.AreEqual ("-6.5 dB", file.Tag!.ReplayGainTrackGain);

		file.Tag.ReplayGainTrackGain = "-1.0 dB";

		var rendered = file.Render (data).ToArray ();
		Assert.AreEqual (1, Count (rendered, "----"u8));
		Assert.AreEqual (1, Count (rendered, TestBuilders.Mp4.CreateFreeformAtom ("com.apple.iTunes", "replaygain_track_gain", "-1.0 dB")));
	}

	[TestMethod]
	public void ReplayGain_WritingBackTheValueRead_KeepsTheUpperCaseItem ()
	{
		var item = TestBuilders.Mp4.CreateFreeformAtom ("com.apple.iTunes", "REPLAYGAIN_TRACK_GAIN", "-6.5 dB");
		var data = TestBuilders.Mp4.CreateWithIlstAtoms (item);
		var file = Mp4File.Read (data).File!;

		file.Tag!.ReplayGainTrackGain = file.Tag.ReplayGainTrackGain;

		var rendered = file.Render (data).ToArray ();
		Assert.AreEqual (1, Count (rendered, "----"u8));
		Assert.AreEqual (1, Count (rendered, item));
	}

	[TestMethod]
	public void ReplayGain_EmptyLowerCaseItem_DoesNotHideTheUpperCaseValue_AndAClearRemovesBoth ()
	{
		var data = TestBuilders.Mp4.CreateWithIlstAtoms (
			TestBuilders.Mp4.CreateFreeformAtom ("com.apple.iTunes", "replaygain_track_gain", ""),
			TestBuilders.Mp4.CreateFreeformAtom ("com.apple.iTunes", "REPLAYGAIN_TRACK_GAIN", "-9.0 dB"));
		var file = Mp4File.Read (data).File!;
		Assert.AreEqual ("-9.0 dB", file.Tag!.ReplayGainTrackGain);

		file.Tag.ReplayGainTrackGain = null;

		Assert.IsNull (file.Tag.ReplayGainTrackGain);
		Assert.AreEqual (0, Count (file.Render (data).ToArray (), "----"u8));
	}

	[TestMethod]
	public void ReplayGain_ASet_WritesTheLowerCaseItemWhereTheUpperCaseOneWas ()
	{
		var first = TestBuilders.Mp4.CreateFreeformAtom ("com.apple.iTunes", "AAA_FIRST", "1");
		var last = TestBuilders.Mp4.CreateFreeformAtom ("com.apple.iTunes", "ZZZ_LAST", "2");
		var data = TestBuilders.Mp4.CreateWithIlstAtoms (
			first, TestBuilders.Mp4.CreateFreeformAtom ("com.apple.iTunes", "REPLAYGAIN_TRACK_GAIN", "-9.0 dB"), last);
		var file = Mp4File.Read (data).File!;

		file.Tag!.ReplayGainTrackGain = "-1.0 dB";

		// The three items follow one another with nothing between: the new one is in the old one's place.
		byte[] expected = [
			.. first, .. TestBuilders.Mp4.CreateFreeformAtom ("com.apple.iTunes", "replaygain_track_gain", "-1.0 dB"), .. last];
		Assert.AreEqual (1, Count (file.Render (data).ToArray (), expected));
	}

	[TestMethod]
	public void ReplayGain_UpperCaseNameSetAsACustomField_IsReadByTheProperty ()
	{
		var tag = new Mp4Tag ();
		tag.SetFreeform ("com.apple.iTunes", "REPLAYGAIN_ALBUM_PEAK", "0.9");
		Assert.AreEqual ("0.9", tag.ReplayGainAlbumPeak);

		tag.ReplayGainAlbumPeak = "0.5";

		Assert.AreEqual ("0.5", tag.ReplayGainAlbumPeak);
		Assert.IsNull (tag.GetFreeform ("com.apple.iTunes", "REPLAYGAIN_ALBUM_PEAK"));
		Assert.AreEqual ("0.5", tag.GetFreeform ("com.apple.iTunes", "replaygain_album_peak"));
	}

	[TestMethod]
	[DataRow ("BeatsPerMinute", "tmpo", 120u)]
	[DataRow ("MovementNumber", "©mvi", 2u)]
	[DataRow ("MovementTotal", "©mvc", 4u)]
	[DataRow ("Track", "trkn", 3u)]
	[DataRow ("DiscNumber", "disk", 1u)]
	public void NumberSetter_ReplacesItsAtomAndMalformedTwin (string property, string atom, uint value)
	{
		var data = TestBuilders.Mp4.CreateWithIlstAtoms (
			TestBuilders.Mp4.CreateBox (atom, [0x01, 0x02, 0x03, 0x04]));

		var file = Mp4File.Read (data).File!;
		Set (file.Tag!, property, value);
		var rendered = file.Render (data).ToArray ();
		Assert.AreEqual (1, Count (rendered, TestBuilders.Mp4.CreateFourCc (atom)));
		Assert.AreEqual (value, Get (Mp4File.Read (rendered).File!.Tag!, property));

		Set (file.Tag!, property, null);
		Assert.AreEqual (0, Count (file.Render (data).ToArray (), TestBuilders.Mp4.CreateFourCc (atom)));
	}

	[TestMethod]
	[DataRow ("IsCompilation", "cpil")]
	[DataRow ("IsGapless", "pgap")]
	[DataRow ("IsPodcast", "pcst")]
	public void FlagSetter_ReplacesItsAtomAndMalformedTwin (string property, string atom)
	{
		var data = TestBuilders.Mp4.CreateWithIlstAtoms (
			TestBuilders.Mp4.CreateBox (atom, [0x01, 0x02, 0x03, 0x04]));

		var file = Mp4File.Read (data).File!;
		Set (file.Tag!, property, true);
		var rendered = file.Render (data).ToArray ();
		Assert.AreEqual (1, Count (rendered, TestBuilders.Mp4.CreateFourCc (atom)));
		Assert.AreEqual (true, Get (Mp4File.Read (rendered).File!.Tag!, property));

		Set (file.Tag!, property, false);
		Assert.AreEqual (0, Count (file.Render (data).ToArray (), TestBuilders.Mp4.CreateFourCc (atom)));
	}

	[TestMethod]
	public void ContentRatingSetter_ReplacesItsAtomAndMalformedTwin ()
	{
		var data = TestBuilders.Mp4.CreateWithIlstAtoms (TestBuilders.Mp4.CreateBox ("rtng", [0x01, 0x02, 0x03, 0x04]));

		var file = Mp4File.Read (data).File!;
		file.Tag!.ContentRating = Mp4ContentRating.Explicit;
		var rendered = file.Render (data).ToArray ();
		Assert.AreEqual (1, Count (rendered, "rtng"u8));
		Assert.AreEqual (Mp4ContentRating.Explicit, Mp4File.Read (rendered).File!.Tag!.ContentRating);

		file.Tag.ContentRating = Mp4ContentRating.None;
		Assert.AreEqual (0, Count (file.Render (data).ToArray (), "rtng"u8));
	}

	// Every property that stores one ilst atom, found by setting it on an empty tag. A file holding that
	// atom plus a malformed one of the same code must read the value and keep one atom after a set,
	// whether or not the box parser lists the code as a container.
	[TestMethod]
	public void EveryMappedAtom_IsReadAndReplacedWithItsTwin ()
	{
		var checkedCodes = new List<string> ();
		foreach (var property in typeof (Mp4Tag).GetProperties ()) {
			if (property.GetSetMethod () is null || property.GetIndexParameters ().Length > 0)
				continue;

			var (first, second) = SampleValues (property.PropertyType, property.Name);
			if (first is null)
				continue;

			var probe = new Mp4Tag ();
			property.SetValue (probe, first);
			var children = IlstChildren (probe.Render ().ToArray ());
			if (children.Count != 1)
				continue;

			var code = Encoding.Latin1.GetString (children[0], 4, 4);
			if (code == "----" || code == "covr")
				continue;

			var data = TestBuilders.Mp4.CreateWithIlstAtoms (children[0], TestBuilders.Mp4.CreateBox (code, [0x01, 0x02, 0x03, 0x04]));
			var file = Mp4File.Read (data).File!;
			Assert.AreEqual (first, property.GetValue (file.Tag), $"{property.Name} does not read {code}");

			property.SetValue (file.Tag, second);
			var rendered = file.Render (data).ToArray ();
			var expected = second is false || second is Mp4ContentRating.None ? 0 : 1;
			Assert.AreEqual (expected, Count (rendered, TestBuilders.Mp4.CreateFourCc (code)), $"{property.Name} leaves {code} beside the new value");
			var reread = Mp4File.Read (rendered).File!.Tag;
			if (expected == 1)
				Assert.AreEqual (second, property.GetValue (reread), property.Name);

			checkedCodes.Add (code);
		}

		Assert.IsGreaterThan (35, checkedCodes.Count, string.Join (",", checkedCodes));
	}

	static (object? First, object? Second) SampleValues (Type type, string name)
	{
		if (type == typeof (string))
			return ("v1-" + name, "v2-" + name);
		if (type == typeof (uint?))
			return (3u, 5u);
		if (type == typeof (bool))
			return (true, false);
		if (type == typeof (Mp4ContentRating))
			return (Mp4ContentRating.Explicit, Mp4ContentRating.Clean);
		return (null, null);
	}

	static List<byte[]> IlstChildren (byte[] ilst)
	{
		var children = new List<byte[]> ();
		var offset = 0;
		while (offset + 8 <= ilst.Length) {
			var size = (ilst[offset] << 24) | (ilst[offset + 1] << 16) | (ilst[offset + 2] << 8) | ilst[offset + 3];
			children.Add (ilst.AsSpan (offset, size).ToArray ());
			offset += size;
		}

		return children;
	}

	[TestMethod]
	public void RemovePictures_KeepsEveryOtherAtom ()
	{
		byte[][] others = [
			Text ("©nam", "Title"),
			TestBuilders.Mp4.CreateIlstChild ("gnre", 0, [0x00, 0x4A]),
			TestBuilders.Mp4.CreateFreeformAtom ("com.apple.iTunes", "MOOD", "Calm"),
			TestBuilders.Mp4.CreateBox ("orch", [0x0A, 0x0B])];
		var data = TestBuilders.Mp4.CreateWithIlstAtoms ([
			.. others,
			TestBuilders.Mp4.CreateCovrAtom ([0xFF, 0xD8, 0xFF], Mp4AtomMapping.TypeJpeg),
			TestBuilders.Mp4.CreateBox ("covr", [0x01, 0x02, 0x03, 0x04])]);

		var file = Mp4File.Read (data).File!;
		file.RemovePictures ();

		var rendered = file.Render (data).ToArray ();
		Assert.AreEqual (0, Count (rendered, "covr"u8));
		foreach (var atom in others)
			Assert.AreEqual (1, Count (rendered, atom));
		var reread = Mp4File.Read (rendered).File!;
		Assert.IsEmpty (reread.Pictures);
		Assert.AreEqual ("Title", reread.Title);
		Assert.AreEqual ("Acid Punk", reread.Tag!.Genre);
	}

	[TestMethod]
	public void RemovePictures_InAnMdtaMeta_KeepsEveryOtherItem ()
	{
		var title = TestBuilders.Mp4.CreateMdtaItem (1, "T");
		var custom = TestBuilders.Mp4.CreateMdtaItem (3, "xyz");
		var data = TestBuilders.Mp4.CreateWithMdtaIlst (["title", "com.apple.quicktime.artwork", "custom"],
			title, TestBuilders.Mp4.CreateMdtaItem (2, Mp4AtomMapping.TypeJpeg, [0xFF, 0xD8, 0xFF]), custom);

		var file = Mp4File.Read (data).File!;
		Assert.HasCount (1, file.Pictures);
		file.RemovePictures ();

		var rendered = file.Render (data).ToArray ();
		Assert.AreEqual (1, Count (rendered, title));
		Assert.AreEqual (1, Count (rendered, custom));
		Assert.AreEqual (-1, rendered.AsSpan ().IndexOf (new byte[] { 0xFF, 0xD8, 0xFF }));
		Assert.IsEmpty (Mp4File.Read (rendered).File!.Pictures);
	}

	static object? Get (Mp4Tag tag, string property) => typeof (Mp4Tag).GetProperty (property)!.GetValue (tag);

	static void Set (Mp4Tag tag, string property, object? value) => typeof (Mp4Tag).GetProperty (property)!.SetValue (tag, value);

	static byte[] Text (string atom, string value) => TestBuilders.Mp4.CreateIlstChild (atom, 1, Encoding.UTF8.GetBytes (value));

	static int Count (ReadOnlySpan<byte> data, ReadOnlySpan<byte> pattern)
	{
		var count = 0;
		var start = 0;
		while (start < data.Length) {
			var at = data.Slice (start).IndexOf (pattern);
			if (at < 0)
				break;
			count++;
			start += at + pattern.Length;
		}

		return count;
	}
}
