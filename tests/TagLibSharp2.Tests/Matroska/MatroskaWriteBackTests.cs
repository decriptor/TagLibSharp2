// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Matroska;
using TagLibSharp2.Tests.Kit;
using static TagLibSharp2.Tests.TestBuilders.Matroska;

namespace TagLibSharp2.Tests.Matroska;

// Library rule: writing back the value read changes nothing. Every setter this PR reaches, on every
// ownership shape plus item fields at 30, 50, 70 and untargeted, renders byte for byte as before.
public partial class MatroskaFileTests
{
	// Each property's value as the getter reads it, joined for arrays; writing it back is the operation.
	static readonly (string Name, Func<MatroskaTag, string?> Read, Action<MatroskaTag> WriteBack)[] WriteBacks = [
		("ArtistSort", t => t.ArtistSort, t => t.ArtistSort = t.ArtistSort),
		("AlbumArtistSort", t => t.AlbumArtistSort, t => t.AlbumArtistSort = t.AlbumArtistSort),
		("ComposerSort", t => t.ComposerSort, t => t.ComposerSort = t.ComposerSort),
		("TitleSort", t => t.TitleSort, t => t.TitleSort = t.TitleSort),
		("AlbumSort", t => t.AlbumSort, t => t.AlbumSort = t.AlbumSort),
		("Artist", t => t.Artist, t => t.Artist = t.Artist),
		("Performers", t => Joined (t.Performers), t => t.Performers = t.Performers),
		("AlbumArtists", t => Joined (t.AlbumArtists), t => t.AlbumArtists = t.AlbumArtists),
		("Composers", t => Joined (t.Composers), t => t.Composers = t.Composers),
		("Composer", t => t.Composer, t => t.Composer = t.Composer),
		("AlbumArtist", t => t.AlbumArtist, t => t.AlbumArtist = t.AlbumArtist),
		("Title", t => t.Title, t => t.Title = t.Title),
		("Album", t => t.Album, t => t.Album = t.Album),
		("Genre", t => t.Genre, t => t.Genre = t.Genre),
		("Genres", t => Joined (t.Genres), t => t.Genres = t.Genres),
		("Year", t => t.Year, t => t.Year = t.Year),
		("Comment", t => t.Comment, t => t.Comment = t.Comment),
		("BeatsPerMinute", t => t.BeatsPerMinute?.ToString (System.Globalization.CultureInfo.InvariantCulture), t => t.BeatsPerMinute = t.BeatsPerMinute),
		("Track", t => t.Track?.ToString (System.Globalization.CultureInfo.InvariantCulture), t => t.Track = t.Track),
		("TotalTracks", t => t.TotalTracks?.ToString (System.Globalization.CultureInfo.InvariantCulture), t => t.TotalTracks = t.TotalTracks),
		("DiscNumber", t => t.DiscNumber?.ToString (System.Globalization.CultureInfo.InvariantCulture), t => t.DiscNumber = t.DiscNumber),
		("TotalDiscs", t => t.TotalDiscs?.ToString (System.Globalization.CultureInfo.InvariantCulture), t => t.TotalDiscs = t.TotalDiscs),
		("Publisher", t => t.Publisher, t => t.Publisher = t.Publisher),
		("ReplayGainTrackGain", t => t.ReplayGainTrackGain, t => t.ReplayGainTrackGain = t.ReplayGainTrackGain),
		("ReplayGainTrackPeak", t => t.ReplayGainTrackPeak, t => t.ReplayGainTrackPeak = t.ReplayGainTrackPeak),
	];

	static string? Joined (string[] values) => values.Length == 0 ? null : string.Join ("|", values);

	// The one-name Composer and AlbumArtist read the first name of their list and write through it, as
	// Artist does: they read null and dropped every set before (#211 sweep). Writing the first name back keeps
	// the other names; another name replaces the list; "" and null clear it.
	[TestMethod]
	[DataRow ("COMPOSER", 30)]
	[DataRow ("ALBUM_ARTIST", 50)]
	public void OneNameSetter_ReadsAndWritesTheFirstNameOfTheList (string name, int level)
	{
		Func<MatroskaTag, string?> one = name == "COMPOSER" ? t => t.Composer : t => t.AlbumArtist;
		Action<MatroskaTag, string?> set = name == "COMPOSER" ? (t, v) => t.Composer = v : (t, v) => t.AlbumArtist = v;
		Func<MatroskaTag, string[]> all = name == "COMPOSER" ? t => t.Composers : t => t.AlbumArtists;
		var data = DocumentWithSegment (TagsElement (TagElement ((ulong)level, SimpleTag (name, "Ada"), SimpleTag (name, "Bea")), TagElement (30, SimpleTag ("TITLE", "Song"))));

		var tag = MatroskaFile.Read (data).File!.Tag;
		Assert.AreEqual ("Ada", one (tag));
		var before = tag.Render ().ToArray ();
		set (tag, "Ada");
		CollectionAssert.AreEqual (before, tag.Render ().ToArray (), "write-back");
		set (tag, "Cy");
		Assert.AreEqual ("Cy", Joined (all (tag)), "set");

		foreach (var empty in new[] { "", null }) {
			tag = MatroskaFile.Read (data).File!.Tag;
			set (tag, empty);
			Assert.IsNull (one (tag), empty is null ? "null" : "\"\"");
			Assert.IsEmpty (all (tag), empty is null ? "null" : "\"\"");
		}
	}

	// A value read back unchanged is a no-op: the bytes stay. Null is a clear: it still reads null afterwards,
	// and may remove a value a broader level held behind it.
	[TestMethod]
	public void WritingBackTheValueRead_ChangesNoBytes ()
	{
		var failures = new List<string> ();
		foreach (var (shape, data) in WriteBackShapes ()) {
			foreach (var (name, read, writeBack) in WriteBacks) {
				var tag = MatroskaFile.Read (data).File!.Tag;
				var before = tag.Render ().ToArray ();
				var value = read (tag);

				writeBack (tag);

				if (value is not null && !before.AsSpan ().SequenceEqual (tag.Render ().ToArray ()))
					failures.Add ($"{shape}: {name}");
				if (value is null && read (tag) is not null)
					failures.Add ($"{shape}: {name} null");
			}
		}

		var byName = failures.GroupBy (f => f[(f.LastIndexOf (": ", StringComparison.Ordinal) + 2)..]).Select (g => $"{g.Key}={g.Count ()}");
		Assert.IsEmpty (failures, $"{failures.Count} write-backs changed bytes ({string.Join (", ", byName)}), e.g. {string.Join ("; ", failures.Take (4))}");
	}

	static IEnumerable<(string Name, byte[] Data)> WriteBackShapes ()
	{
		foreach (var pair in SortPairs) {
			foreach (var (shape, data) in OwnershipShapes (pair))
				yield return ($"{pair.Name} {shape}", data);
		}

		foreach (var (shape, data) in ItemFieldShapes ())
			yield return ($"item {shape}", data);
		foreach (var (name, build) in SortShapes)
			yield return ($"sort {name}", build ());
		// The track and disc layouts: ffmpeg's untargeted "n/m" (mkv/ffdisc.mka in review 3), the spec's numbers at 30
		// and 50 with TOTAL_PARTS at 50 and 60, and ffmpeg's untargeted TOTAL_PARTS beside a plain number.
		yield return ("numbers ffmpeg", DocumentWithSegment (TagsElement (Master (0x7373, Nesting.Concat (Master (0x63C0, Array.Empty<byte> ()),
			SimpleTag ("TITLE", "Song"), SimpleTag ("PART_NUMBER", "5/12"), SimpleTag ("DISC", "2/3"))))));
		yield return ("numbers spec", DocumentWithSegment (TagsElement (TagElement (60, SimpleTag ("TOTAL_PARTS", "3")),
			TagElement (50, SimpleTag ("PART_NUMBER", "2"), SimpleTag ("TOTAL_PARTS", "12")), TagElement (30, SimpleTag ("PART_NUMBER", "5")))));
		// The Vorbis names ffmpeg copies from FLAC: a write-back leaves them, though a set writes DISC and "n/m".
		yield return ("numbers vorbis names", DocumentWithSegment (TagsElement (Master (0x7373, Nesting.Concat (Master (0x63C0, Array.Empty<byte> ()),
			SimpleTag ("PART_NUMBER", "5"), SimpleTag ("TRACKTOTAL", "12"), SimpleTag ("DISCNUMBER", "2"), SimpleTag ("TOTALDISCS", "3"))))));
		yield return ("numbers ffmpeg total", DocumentWithSegment (TagsElement (Master (0x7373, Nesting.Concat (Master (0x63C0, Array.Empty<byte> ()),
			SimpleTag ("PART_NUMBER", "5"), SimpleTag ("TOTAL_PARTS", "12"))))));
		yield return ("genre at 70", DocumentWithSegment (TagsElement (TagElement (70, SimpleTag ("GENRE", "Rock")), TagElement (30, SimpleTag ("TITLE", "Song")))));
		yield return ("untargeted ffmpeg", DocumentWithSegment (TagsElement (Master (0x7373, Nesting.Concat (Master (0x63C0, Array.Empty<byte> ()),
			SimpleTag ("TITLE", "Song"), SimpleTag ("ARTIST", "Ada"), SimpleTag ("ARTIST_SORT", "Ada sort"), SimpleTag ("GENRE", "Rock"))))));
		yield return ("fallback names", DocumentWithSegment (TagsElement (TagElement (50, SimpleTag ("BPM", "120.0"), SimpleTag ("LABEL", "Lbl"),
			SimpleTag ("REPLAYGAIN_GAIN", "-3 dB"), SimpleTag ("REPLAYGAIN_PEAK", "0.9")), TagElement (30, SimpleTag ("TITLE", "Song")))));
		yield return ("blockers at 30", DocumentWithSegment (TagsElement (
			TagElement (50, SimpleTag ("GENRE", "Rock"), SimpleTag ("COMPOSER", "Bach"), SimpleTag ("ARTIST", "Ada"), SimpleTag ("ARTIST_SORT", "ada")),
			TagElement (30, SimpleTag ("TITLE", "Song"), SimpleTag ("GENRE", ""), SimpleTag ("COMPOSER", ""), SimpleTag ("ARTIST", ""), SimpleTag ("ARTIST_SORT", "")))));
		yield return ("titles with sorts", DocumentWithSegment (TagsElement (
			TagElement (50, SimpleTagWithSort ("TITLE", "Album", "album"), SimpleTag ("ALBUM_SORT", "flat album")),
			TagElement (30, SimpleTag ("TITLE", "Song"), SimpleTag ("TITLE_SORT", "song")))));
		// A nested sort beside a flat one, and a value-less title sort above its title: the write-back reads the
		// nested sort first and the run above, so neither moves.
		yield return ("title sorts nested and flat", DocumentWithSegment (TagsElement (
			TagElement (50, SimpleTagWithSort ("TITLE", "Album", "album"), SimpleTag ("ALBUM_SORT", "flat album")),
			TagElement (30, SimpleTagWithSort ("TITLE", "Song", "song"), SimpleTag ("TITLE_SORT", "flat song")))));
		yield return ("title sorts above their titles", DocumentWithSegment (TagsElement (
			TagElement (60, SimpleTag ("ALBUM_SORT", "x")), TagElement (50, SimpleTag ("TITLE", "Al")),
			TagElement (40, SimpleTag ("TITLE_SORT", "y")), TagElement (30, SimpleTag ("TITLE", "S")))));
		// Two values of a name a fallback getter reads, and a value at the collection level: writing back the
		// first keeps the list and its level.
		yield return ("lists of fallback names", DocumentWithSegment (TagsElement (TagElement (50, SimpleTag ("PUBLISHER", "P"), SimpleTag ("PUBLISHER", "Q"),
			SimpleTag ("REPLAYGAIN_TRACK_GAIN", "-6 dB"), SimpleTag ("REPLAYGAIN_TRACK_GAIN", "-7 dB"), SimpleTag ("BPM", "120"), SimpleTag ("BPM", "130")),
			TagElement (30, SimpleTag ("TITLE", "Song")))));
		yield return ("fields at 70", DocumentWithSegment (TagsElement (TagElement (70, SimpleTag ("PUBLISHER", "P"), SimpleTag ("REPLAYGAIN_TRACK_GAIN", "-6 dB"), SimpleTag ("BPM", "120")),
			TagElement (30, SimpleTag ("TITLE", "Song")))));
	}

	[TestMethod]
	public void NullList_Clears_WithItsSorts ()
	{
		// Null is a clear (Tag.IsWriteBack never matches null), for a list too.
		var performers = MatroskaFile.Read (DocumentWithSegment (TagsElement (TagElement (30, SimpleTag ("ARTIST", "A"), SimpleTag ("ARTIST_SORT", "x"))))).File!.Tag;
		performers.Performers = null!;
		Assert.IsFalse (HasTagName (DocumentWithSegment (performers.Render ().ToArray ()), "ARTIST_SORT"));
		Assert.IsEmpty (performers.Performers);

		var albumArtists = MatroskaFile.Read (DocumentWithSegment (TagsElement (TagElement (50, SimpleTag ("ARTIST", "Ada"), SimpleTag ("ARTIST_SORT", "x")), TagElement (30, SimpleTag ("TITLE", "S"))))).File!.Tag;
		albumArtists.AlbumArtists = null!;
		Assert.IsFalse (HasTagName (DocumentWithSegment (albumArtists.Render ().ToArray ()), "ARTIST"));
		Assert.IsFalse (HasTagName (DocumentWithSegment (albumArtists.Render ().ToArray ()), "ARTIST_SORT"));

		var composers = MatroskaFile.Read (DocumentWithSegment (TagsElement (TagElement (50, SimpleTag ("COMPOSER", "Bach"), SimpleTag ("COMPOSER_SORT", "x"))))).File!.Tag;
		composers.Composers = null!;
		Assert.IsFalse (HasTagName (DocumentWithSegment (composers.Render ().ToArray ()), "COMPOSER_SORT"));
		Assert.IsEmpty (composers.Composers);

		var genres = MatroskaFile.Read (DocumentWithSegment (TagsElement (TagElement (50, SimpleTag ("GENRE", "Rock")), TagElement (30, SimpleTag ("GENRE", ""), SimpleTag ("TITLE", "S"))))).File!.Tag;
		Assert.IsEmpty (genres.Genres);
		genres.Genres = null!;
		Assert.IsFalse (HasTagName (DocumentWithSegment (genres.Render ().ToArray ()), "GENRE"), "the clear removes what the empty one hides");
	}

	[TestMethod]
	public void ListWrite_WithEmptyEntries_IsTheListRead ()
	{
		// Empty entries are not values: the rest, in order, is what the getter reads, here from the collection level,
		// where a write would otherwise add a copy at the album level.
		var tag = MatroskaFile.Read (DocumentWithSegment (TagsElement (TagElement (70, SimpleTag ("GENRE", "Rock"), SimpleTag ("GENRE", "Pop")), TagElement (30, SimpleTag ("TITLE", "S"))))).File!.Tag;
		var before = tag.Render ().ToArray ();

		tag.Genres = ["", "Rock", "", "Pop"];

		CollectionAssert.AreEqual (before, tag.Render ().ToArray ());
	}

	[TestMethod]
	public void WritingBackOtherValues_StillWrites ()
	{
		// The no-op is only for the values read, in order: a reorder, a subset or a new value is written.
		var tag = MatroskaFile.Read (DocumentWithSegment (TagsElement (TagElement (50, SimpleTag ("GENRE", "A"), SimpleTag ("GENRE", "B"))))).File!.Tag;

		tag.Genres = ["B", "A"];
		Assert.AreEqual ("B|A", string.Join ("|", tag.Genres));
		tag.Genres = ["B"];
		Assert.AreEqual ("B", string.Join ("|", tag.Genres));
		tag.Genres = ["B", "C"];
		Assert.AreEqual ("B|C", string.Join ("|", tag.Genres));
	}

	[TestMethod]
	public void Clear_OfANullField_RemovesWhatABroaderLevelHides ()
	{
		// A "" at 30 hides the album's GENRE from us (RFC 9559 section 24.2) but not from readers that ignore
		// levels. Writing null back is a clear, so the hidden value goes too, and so is "" or an empty list, as a value
		// still holds text (#136). A cleared track ARTIST keeps its
		// blocker, or the album's ARTIST would show through as the track's.
		var data = DocumentWithSegment (TagsElement (
			TagElement (50, SimpleTag ("GENRE", "Rock"), SimpleTag ("COMPOSER", "Bach"), SimpleTag ("COMPOSER_SORT", "bach"), SimpleTag ("ARTIST", "Ada")),
			TagElement (30, SimpleTag ("TITLE", "Song"), SimpleTag ("GENRE", ""), SimpleTag ("COMPOSER", ""), SimpleTag ("ARTIST", ""))));
		var tag = MatroskaFile.Read (data).File!.Tag;
		Assert.IsNull (tag.Genre);
		Assert.IsEmpty (tag.Composers);
		Assert.IsNull (tag.Artist);

		tag.Genre = null;
		tag.Composers = [];
		tag.Artist = null;
		tag.ComposerSort = null;

		var rendered = DocumentWithSegment (tag.Render ().ToArray ());
		Assert.IsFalse (HasTagName (rendered, "GENRE"));
		Assert.IsFalse (HasTagName (rendered, "COMPOSER"));
		Assert.IsFalse (HasTagName (rendered, "COMPOSER_SORT"));
		Assert.IsNull (tag.Artist);
		Assert.IsTrue (HasTagString (rendered, "Ada"), "the album artist is kept");
	}

	[TestMethod]
	public void Clear_OfANullSortOrAlbumArtist_RemovesWhatABroaderLevelHides ()
	{
		var sorts = MatroskaFile.Read (DocumentWithSegment (TagsElement (
			TagElement (50, SimpleTag ("COMPOSER", "Bach"), SimpleTag ("COMPOSER_SORT", "bach")),
			TagElement (30, SimpleTag ("TITLE", "Song"), SimpleTag ("COMPOSER_SORT", ""))))).File!.Tag;
		Assert.IsNull (sorts.ComposerSort);
		sorts.ComposerSort = null;
		Assert.IsFalse (HasTagName (DocumentWithSegment (sorts.Render ().ToArray ()), "COMPOSER_SORT"));

		var albumArtist = MatroskaFile.Read (DocumentWithSegment (TagsElement (
			TagElement (70, SimpleTag ("ALBUM_ARTIST", "AA70")),
			TagElement (50, SimpleTag ("TITLE", "Album"), SimpleTag ("ALBUM_ARTIST", ""))))).File!.Tag;
		Assert.IsEmpty (albumArtist.AlbumArtists);
		albumArtist.AlbumArtists = [];
		Assert.IsFalse (HasTagName (DocumentWithSegment (albumArtist.Render ().ToArray ()), "ALBUM_ARTIST"));
	}

	[TestMethod]
	public void FallbackNames_ClearAndReplaceWithTheirField ()
	{
		static MatroskaTag Read () => MatroskaFile.Read (DocumentWithSegment (TagsElement (TagElement (50, SimpleTag ("LABEL", "Lbl"),
			SimpleTag ("REPLAYGAIN_GAIN", "-3 dB"), SimpleTag ("REPLAYGAIN_PEAK", "0.9"))))).File!.Tag;

		var cleared = Read ();
		cleared.Publisher = null;
		cleared.ReplayGainTrackGain = null;
		cleared.ReplayGainTrackPeak = null;
		Assert.IsNull (cleared.Publisher);
		Assert.IsNull (cleared.ReplayGainTrackGain);
		Assert.IsNull (cleared.ReplayGainTrackPeak);

		var set = Read ();
		set.Publisher = "Pub";
		set.ReplayGainTrackGain = "-6 dB";
		set.ReplayGainTrackPeak = "0.5";
		var rendered = DocumentWithSegment (set.Render ().ToArray ());
		Assert.AreEqual ("Pub", set.Publisher);
		Assert.IsTrue (HasTagName (rendered, "LABEL"), "LABEL is its own tag");
		Assert.IsFalse (HasTagName (rendered, "REPLAYGAIN_GAIN"), "the older copy goes");
		Assert.IsFalse (HasTagName (rendered, "REPLAYGAIN_PEAK"), "the older copy goes");
		Assert.AreEqual ("-6 dB", set.ReplayGainTrackGain);
	}
}
