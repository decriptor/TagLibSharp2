// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Matroska;
using static TagLibSharp2.Tests.TestBuilders.Matroska;

namespace TagLibSharp2.Tests.Matroska;

/// <summary>
/// The ARTIST twin of #221. A Tag with an empty Targets has a TargetTypeValue of 50 by default (RFC 9559 §5.1.8.1.1.1),
/// but ffmpeg writes the file's own artist there (<c>-metadata artist=</c>), and ffprobe, exiftool and MediaInfo show
/// it as the artist and show no album artist. So an untargeted ARTIST is the artist alone: a new artist replaces it in
/// place, in the language read, and AlbumArtists does not read it (#245, #246). An explicit target-50 ARTIST is the
/// specification's album artist (tagging.html, "ARTIST" at TargetTypeValue 50) and an artist edit leaves it alone.
/// </summary>
public partial class MatroskaFileTests
{
	const string OldArtist = "OldArtist";
	const string NewArtist = "NewArtist";
	static readonly string[] NewArtistOnly = [NewArtist];
	static readonly string[] OldArtistOnly = [OldArtist];
	static readonly string[] AlbumArtOnly = ["AlbumArt"];
	static readonly string[] NewArtistTwice = [NewArtist, NewArtist];

	// ffmpeg -f lavfi -i anullsrc -t 1 -metadata artist=OldArtist x.mka writes this Tag.
	static byte[] FfmpegArtistFile () => AlbumLayout (null, Untargeted (SimpleTag ("ARTIST", OldArtist)));

	[TestMethod]
	public void FfmpegArtist_IsTheArtist_AndNoAlbumArtist ()
	{
		var tag = MatroskaFile.Read (FfmpegArtistFile ()).File!.Tag;

		Assert.AreEqual (OldArtist, tag.Artist);
		CollectionAssert.AreEqual (OldArtistOnly, tag.Performers);
		Assert.IsEmpty (tag.AlbumArtists, "ffprobe, exiftool and MediaInfo show no album artist");
		Assert.IsNull (tag.AlbumArtist);
	}

	// The sort nested in the untargeted ARTIST is the artist's: AlbumArtistSort reads none.
	[TestMethod]
	public void FfmpegArtist_ItsSortIsTheArtistSort_NotTheAlbumArtistSort ()
	{
		var tag = MatroskaFile.Read (AlbumLayout (null, Untargeted (SimpleTagWithSort ("ARTIST", OldArtist, "Artist key")))).File!.Tag;

		Assert.AreEqual ("Artist key", tag.ArtistSort);
		Assert.IsNull (tag.AlbumArtistSort);
	}

	// ffmpeg's album_artist is the album artist, beside the untargeted ARTIST.
	[TestMethod]
	public void FfmpegArtistAndAlbumArtist_EachReadsItsOwn ()
	{
		var tag = MatroskaFile.Read (AlbumLayout (null, Untargeted (SimpleTag ("ARTIST", OldArtist), SimpleTag ("ALBUM_ARTIST", "AlbumArt")))).File!.Tag;

		Assert.AreEqual (OldArtist, tag.Artist);
		CollectionAssert.AreEqual (AlbumArtOnly, tag.AlbumArtists);
	}

	public static IEnumerable<object[]> ArtistEditCases ()
	{
		foreach (var entry in MatroskaEntryPoints) {
			yield return ["Artist", entry];
			yield return ["Performers", entry];
		}
	}

	static void SetArtist (MatroskaTag tag, string how, params string[] values)
	{
		if (how == "Artist")
			tag.Artist = values[0];
		else
			tag.Performers = values;
	}

	// A new artist takes the untargeted ARTIST's place: no reader is left showing the old one (exiftool shows the first
	// ARTIST, ffprobe and MediaInfo the last), and no album artist appears.
	[TestMethod]
	[DynamicData (nameof (ArtistEditCases))]
	public async Task FfmpegArtist_ANewArtistReplacesItInPlace (string how, string entry)
	{
		var saved = await EditAndSave (FfmpegArtistFile (), entry, tag => SetArtist (tag, how, NewArtist));

		var tag = MatroskaFile.Read (saved).File!.Tag;
		Assert.AreEqual (NewArtist, tag.Artist);
		Assert.IsEmpty (tag.AlbumArtists);
		CollectionAssert.AreEqual (NewArtistOnly, FileLevelTexts (saved, "ARTIST"), "one ARTIST, the new one");
		Assert.AreEqual ("ENCODER,ARTIST", TagShapes (saved), "in the untargeted Tag");
		Assert.AreEqual (-1, saved.AsSpan ().IndexOf ("OldArtist"u8), "no byte of the old artist");
	}

	static readonly string[] TwoPerformers = ["P1", "P2"];

	[TestMethod]
	[DataRow ("MatroskaFile.Read")]
	[DataRow ("path")]
	public async Task FfmpegArtist_NewPerformersReplaceItInPlace (string entry)
	{
		var saved = await EditAndSave (FfmpegArtistFile (), entry, tag => tag.Performers = TwoPerformers);

		var tag = MatroskaFile.Read (saved).File!.Tag;
		CollectionAssert.AreEqual (TwoPerformers, tag.Performers);
		Assert.IsEmpty (tag.AlbumArtists);
		CollectionAssert.AreEqual (TwoPerformers, FileLevelTexts (saved, "ARTIST"));
		Assert.AreEqual ("ENCODER,ARTIST,ARTIST", TagShapes (saved));
	}

	static readonly string[] NewArtistAndFrench = [NewArtist, "Vieux"];

	static readonly string[] JoinedArtists = ["A1;A2"];

	// ffmpeg 9.1 does not write one ARTIST per value: remuxing a FLAC that holds ARTIST=A1 and ARTIST=A2
	// (`ffmpeg -i two.flac -c copy two.mka`) writes one SimpleTag, ARTIST "A1;A2". ffprobe 9.1 (TAG:ARTIST=A1;A2),
	// exiftool 13.71 (Artist: A1;A2) and MediaInfo 26.12 (Performer: A1;A2) show that one string, and the tagging spec
	// gives a TagString no separator ("Multiple items SHOULD NOT be stored as a list in a single TagString"), so it
	// is one performer.
	[TestMethod]
	public void FfmpegJoinedArtists_AreOnePerformer ()
	{
		var tag = MatroskaFile.Read (AlbumLayout (null, Untargeted (SimpleTag ("ARTIST", "A1;A2")))).File!.Tag;

		Assert.AreEqual ("A1;A2", tag.Artist);
		CollectionAssert.AreEqual (JoinedArtists, tag.Performers);
	}

	// An artist in two languages: the one Artist reads (the first default-language ARTIST) takes the new artist, and
	// the other language stays. ffmpeg writes -metadata artist-fre=Vieux as an ARTIST whose TagLanguage is fre.
	[TestMethod]
	[DataRow ("eng", "MatroskaFile.Read")]
	[DataRow ("eng", "path")]
	[DataRow (null, "MatroskaFile.Read")]
	[DataRow (null, "stream")]
	public async Task FfmpegArtistInTwoLanguages_ANewArtistReplacesTheOneRead (string? language, string entry)
	{
		var read = language is null ? SimpleTag ("ARTIST", OldArtist) : SimpleInLanguage ("ARTIST", OldArtist, language);
		var original = AlbumLayout (null, Untargeted (read, SimpleInLanguage ("ARTIST", "Vieux", "fre")));

		var saved = await EditAndSave (original, entry, tag => tag.Artist = NewArtist);

		Assert.AreEqual (NewArtist, MatroskaFile.Read (saved).File!.Tag.Artist);
		CollectionAssert.AreEqual (NewArtistAndFrench, FileLevelTexts (saved, "ARTIST"));
		Assert.AreEqual (-1, saved.AsSpan ().IndexOf ("OldArtist"u8), "no byte of the old artist");
	}

	// Two untargeted ARTISTs in one language, the form the tagging spec recommends for several values ("it is
	// RECOMMENDED to use separate SimpleTags with that name for each value"): both are the old artist list.
	[TestMethod]
	public async Task TwoFfmpegArtists_ANewArtistLeavesOne ()
	{
		var original = AlbumLayout (null, Untargeted (SimpleTag ("ARTIST", OldArtist), SimpleTag ("ARTIST", "Second")));

		var saved = await EditAndSave (original, "path", tag => tag.Artist = NewArtist);

		CollectionAssert.AreEqual (NewArtistOnly, FileLevelTexts (saved, "ARTIST"));
		CollectionAssert.AreEqual (NewArtistOnly, MatroskaFile.Read (saved).File!.Tag.Performers);
	}

	static readonly string[] NewArtistAlbumArtistNewArtist = [NewArtist, "AlbumArt", NewArtist];

	// An explicit target-50 ARTIST after the untargeted one is the album artist, and an artist edit leaves it alone. It
	// is the last ARTIST ffprobe and MediaInfo meet, so the new artist also goes at 30, in a new Tag after it, as a title
	// edit does beside an explicit album TITLE (#221); the untargeted one takes it too, for exiftool, which shows the
	// first.
	[TestMethod]
	[DynamicData (nameof (ArtistEditCases))]
	public async Task FfmpegArtistBeforeAnAlbumArtist_ANewArtistLeavesTheAlbumArtist (string how, string entry)
	{
		var original = AlbumLayout (null, Untargeted (SimpleTag ("ARTIST", OldArtist)), TagElement (50, SimpleTag ("ARTIST", "AlbumArt")));

		var saved = await EditAndSave (original, entry, tag => SetArtist (tag, how, NewArtist));

		var tag = MatroskaFile.Read (saved).File!.Tag;
		Assert.AreEqual (NewArtist, tag.Artist);
		CollectionAssert.AreEqual (AlbumArtOnly, tag.AlbumArtists);
		CollectionAssert.AreEqual (NewArtistAlbumArtistNewArtist, FileLevelTexts (saved, "ARTIST"));
		Assert.AreEqual (-1, saved.AsSpan ().IndexOf ("OldArtist"u8), "no byte of the old artist");
	}

	// A second edit replaces the copy at 30 the first one made, so two edits write what one edit to the last artist
	// writes.
	[TestMethod]
	[DataRow ("MatroskaFile.Read")]
	[DataRow ("path")]
	public async Task FfmpegArtistBeforeAnAlbumArtist_TwoEditsWriteWhatOneWrites (string entry)
	{
		var original = AlbumLayout (null, Untargeted (SimpleTag ("ARTIST", OldArtist)), TagElement (50, SimpleTag ("ARTIST", "AlbumArt")));

		var twice = await EditAndSave (original, entry, tag => { tag.Artist = "First"; tag.Artist = NewArtist; });
		var savedOnce = await EditAndSave (original, entry, tag => tag.Artist = "First");
		var again = await EditAndSave (savedOnce, entry, tag => tag.Artist = NewArtist);
		var once = await EditAndSave (original, entry, tag => tag.Artist = NewArtist);

		CollectionAssert.AreEqual (NewArtistAlbumArtistNewArtist, FileLevelTexts (once, "ARTIST"));
		CollectionAssert.AreEqual (once, twice, "two edits on one object");
		// The first save moves what follows the Tags it grows, so the Tags element is compared.
		CollectionAssert.AreEqual (TagsOf (once), TagsOf (again), "an edit of the first save");
	}

	// The album artist first: Artist reads it (a target-50 ARTIST applies to every narrower target), so the new artist
	// goes at 30 as before, the untargeted ARTIST takes it in place, and the album artist stays.
	[TestMethod]
	public async Task AlbumArtistBeforeAnFfmpegArtist_ANewArtistLeavesTheAlbumArtist ()
	{
		var original = AlbumLayout (null, TagElement (50, SimpleTag ("ARTIST", "AlbumArt")), Untargeted (SimpleTag ("ARTIST", OldArtist)));

		var saved = await EditAndSave (original, "path", tag => tag.Artist = NewArtist);

		var tag = MatroskaFile.Read (saved).File!.Tag;
		Assert.AreEqual (NewArtist, tag.Artist);
		CollectionAssert.AreEqual (AlbumArtOnly, tag.AlbumArtists);
		Assert.AreEqual (NewArtist, FileLevelTexts (saved, "ARTIST")[^1], "the last ARTIST, which ffprobe and MediaInfo show");
		Assert.AreEqual (-1, saved.AsSpan ().IndexOf ("OldArtist"u8), "no byte of the old artist");
	}

	// A narrower ARTIST at 30 is the one Artist reads, and it takes the new artist as before; the untargeted ARTIST,
	// which exiftool shows when its Tag is first, takes it too.
	[TestMethod]
	public async Task FfmpegArtistAndATrackArtist_ANewArtistLeavesNoOldArtist ()
	{
		var original = AlbumLayout (null, Untargeted (SimpleTag ("ARTIST", OldArtist)), TagElement (30, SimpleTag ("ARTIST", "TrackArt")));

		var saved = await EditAndSave (original, "path", tag => tag.Artist = NewArtist);

		CollectionAssert.AreEqual (NewArtistTwice, FileLevelTexts (saved, "ARTIST"));
	}

	// The sort nested in the untargeted ARTIST stays with it, as a title edit keeps the untargeted TITLE's nested tags.
	[TestMethod]
	public async Task FfmpegArtist_ANewArtistKeepsItsNestedTags ()
	{
		var original = AlbumLayout (null, Untargeted (SimpleTagWithSort ("ARTIST", OldArtist, "Artist key")));

		var saved = await EditAndSave (original, "path", tag => tag.Artist = NewArtist);

		var tag = MatroskaFile.Read (saved).File!.Tag;
		Assert.AreEqual (NewArtist, tag.Artist);
		Assert.AreEqual ("Artist key", tag.ArtistSort);
		CollectionAssert.AreEqual (NewArtistOnly, FileLevelTexts (saved, "ARTIST"));
	}

	// A copy writes the artist and the album artist through the same setters: the untargeted ARTIST takes the new artist
	// in place, and the album artist goes in ALBUM_ARTIST, so no reader shows the copied album artist as the artist.
	[TestMethod]
	public async Task FfmpegArtist_ACopyReplacesItAndAddsTheAlbumArtistByName ()
	{
		var saved = await EditAndSave (FfmpegArtistFile (), "path", tag => new TagLibSharp2.Xiph.VorbisComment { Artist = NewArtist, AlbumArtist = "AlbumArt" }.CopyTo (tag));

		var tag = MatroskaFile.Read (saved).File!.Tag;
		Assert.AreEqual (NewArtist, tag.Artist);
		CollectionAssert.AreEqual (AlbumArtOnly, tag.AlbumArtists);
		CollectionAssert.AreEqual (NewArtistOnly, FileLevelTexts (saved, "ARTIST"));
		CollectionAssert.AreEqual (AlbumArtOnly, FileLevelTexts (saved, "ALBUM_ARTIST"));
	}

	// Assigning null or Clear removes the untargeted ARTIST (#211), and no album artist is left to show through.
	[TestMethod]
	[DataRow ("null")]
	[DataRow ("Clear")]
	public async Task FfmpegArtist_NullOrClear_RemovesIt (string how)
	{
		var saved = await EditAndSave (FfmpegArtistFile (), "path", tag => {
			if (how == "null")
				tag.Artist = null;
			else
				tag.Clear ();
		});

		var tag = MatroskaFile.Read (saved).File!.Tag;
		Assert.IsNull (tag.Artist);
		Assert.IsEmpty (tag.AlbumArtists);
		Assert.IsEmpty (FileLevelTexts (saved, "ARTIST"));
	}

	static readonly string[] NewArtistFrenchAlbumArtistNewArtistFrench = [NewArtist, "Vieux", "AlbumArt", NewArtist, "Vieux"];

	// In two languages before an album artist, the copy at 30 holds both languages, and a second edit renames the copy's
	// artist in its language and keeps the other, as one edit does (the title's review 9 nit, for the artist).
	[TestMethod]
	public async Task FfmpegArtistInTwoLanguagesBeforeAnAlbumArtist_ASecondEditKeepsTheOtherLanguage ()
	{
		var original = AlbumLayout (null,
			Untargeted (SimpleInLanguage ("ARTIST", OldArtist, "eng"), SimpleInLanguage ("ARTIST", "Vieux", "fre")),
			TagElement (50, SimpleTag ("ARTIST", "AlbumArt")));

		var once = await EditAndSave (original, "path", tag => tag.Artist = NewArtist);
		var twice = await EditAndSave (original, "path", tag => { tag.Artist = "First"; tag.Artist = NewArtist; });

		CollectionAssert.AreEqual (NewArtistFrenchAlbumArtistNewArtistFrench, FileLevelTexts (once, "ARTIST"));
		CollectionAssert.AreEqual (once, twice, "two edits on one object");
	}

	// A new artist sort on an ffmpeg file is the artist's alone: no album artist shares it, so the ARTIST is not split
	// into a copy at 30, and its nested sort takes the new one in place.
	[TestMethod]
	public async Task FfmpegArtist_ANewArtistSortReplacesItsNestedSort_WithNoCopy ()
	{
		var original = AlbumLayout (null, Untargeted (SimpleTagWithSort ("ARTIST", OldArtist, "Artist key")));

		var saved = await EditAndSave (original, "path", tag => tag.ArtistSort = "New key");

		var tag = MatroskaFile.Read (saved).File!.Tag;
		Assert.AreEqual ("New key", tag.ArtistSort);
		Assert.IsNull (tag.AlbumArtistSort);
		CollectionAssert.AreEqual (OldArtistOnly, FileLevelTexts (saved, "ARTIST"), "no copy at 30");
	}

	// An album artist sort on an ffmpeg file is ALBUM_ARTIST's, ffmpeg's pairing, with or without an album artist: the
	// artist's nested sort stays, and the sort goes flat beside where ALBUM_ARTIST is or goes.
	[TestMethod]
	[DataRow (false, false)]
	[DataRow (true, false)]
	[DataRow (false, true)]
	[DataRow (true, true)]
	public async Task FfmpegArtist_AnAlbumArtistSortLeavesTheArtistSort (bool withTrackTag, bool sortOnly)
	{
		var original = withTrackTag
			? AlbumLayout (null, Untargeted (SimpleTagWithSort ("ARTIST", OldArtist, "Artist key")), TagElement (30, SimpleTag ("TITLE", "Song")))
			: AlbumLayout (null, Untargeted (SimpleTagWithSort ("ARTIST", OldArtist, "Artist key")));

		var saved = await EditAndSave (original, "path", tag => {
			if (!sortOnly)
				tag.AlbumArtists = ["AlbumArt"];
			tag.AlbumArtistSort = "AA key";
		});

		var tag = MatroskaFile.Read (saved).File!.Tag;
		Assert.AreEqual ("Artist key", tag.ArtistSort);
		Assert.AreEqual ("AA key", tag.AlbumArtistSort);
		CollectionAssert.AreEqual (sortOnly ? Array.Empty<string> () : AlbumArtOnly, tag.AlbumArtists);
		CollectionAssert.AreEqual (OldArtistOnly, FileLevelTexts (saved, "ARTIST"));
		CollectionAssert.AreEqual (AaKeyOnly, FileLevelTexts (saved, "ALBUM_ARTIST_SORT"));
	}

	static readonly string[] AaKeyOnly = ["AA key"];

	// Beside ffmpeg's ARTIST, a clear of the explicit album artist takes its Tag's flat sorts with it.
	[TestMethod]
	public async Task FfmpegArtistBesideAnAlbumArtist_AnAlbumArtistClearTakesItsSorts ()
	{
		var original = AlbumLayout (null, Untargeted (SimpleTag ("ARTIST", OldArtist)),
			TagElement (50, SimpleTag ("ARTIST", "AlbumArt"), SimpleTag ("ARTIST_SORT", "AA artist key"), SimpleTag ("ALBUM_ARTIST_SORT", "AA key")));

		var saved = await EditAndSave (original, "path", tag => tag.AlbumArtists = []);

		var tag = MatroskaFile.Read (saved).File!.Tag;
		Assert.AreEqual (OldArtist, tag.Artist);
		Assert.IsEmpty (tag.AlbumArtists);
		Assert.IsNull (tag.AlbumArtistSort);
		Assert.IsEmpty (FileLevelTexts (saved, "ARTIST_SORT"));
		Assert.IsEmpty (FileLevelTexts (saved, "ALBUM_ARTIST_SORT"));
	}

	public static IEnumerable<object[]> UntargetedArtistShapes ()
	{
		yield return ["ffmpeg artist"];
		yield return ["two languages"];
		yield return ["before an album artist"];
		yield return ["album artist first"];
		yield return ["with a track artist"];
		yield return ["with ALBUM_ARTIST"];
	}

	// At target 50 an explicit ARTIST is the album's (RFC 9559 §5.1.8.1.1.1, TargetTypeValue 50 is ALBUM), which
	// AlbumArtists reads; ffmpeg's untargeted ARTIST is the track artist (#245). So the artist getters read the untargeted
	// one in either Tag order, and a set of the album artist doesn't change them.
	[TestMethod]
	[DataRow ("before an album artist")]
	[DataRow ("album artist first")]
	public void ArtistGetters_BesideAnExplicitAlbumArtist_ReadTheUntargetedArtist (string shape)
	{
		var tag = MatroskaFile.Read (UntargetedArtistShape (shape)).File!.Tag;

		Assert.AreEqual (OldArtist, tag.Artist);
		CollectionAssert.AreEqual (new[] { OldArtist }, tag.Performers);

		tag.AlbumArtists = ["NA"];

		CollectionAssert.AreEqual (new[] { OldArtist }, tag.Performers);
	}

	static byte[] UntargetedArtistShape (string shape) => shape switch {
		"ffmpeg artist" => FfmpegArtistFile (),
		"two languages" => AlbumLayout (null, Untargeted (SimpleTag ("ARTIST", OldArtist), SimpleInLanguage ("ARTIST", "Vieux", "fre"))),
		"before an album artist" => AlbumLayout (null, Untargeted (SimpleTag ("ARTIST", OldArtist)), TagElement (50, SimpleTag ("ARTIST", "AlbumArt"))),
		"album artist first" => AlbumLayout (null, TagElement (50, SimpleTag ("ARTIST", "AlbumArt")), Untargeted (SimpleTag ("ARTIST", OldArtist))),
		"with a track artist" => AlbumLayout (null, Untargeted (SimpleTag ("ARTIST", OldArtist)), TagElement (30, SimpleTag ("ARTIST", "TrackArt"))),
		"with ALBUM_ARTIST" => AlbumLayout (null, Untargeted (SimpleTag ("ARTIST", OldArtist), SimpleTag ("ALBUM_ARTIST", "AlbumArt"))),
		_ => throw new ArgumentException (shape),
	};

	// Every save entry writes the same file for the same edit.
	[TestMethod]
	[DynamicData (nameof (UntargetedArtistShapes))]
	public async Task UntargetedArtistEdits_EverySaveWritesTheSameFile (string shape)
	{
		var original = UntargetedArtistShape (shape);
		var first = await EditAndSave (original, MatroskaEntryPoints[0], tag => tag.Artist = NewArtist);
		foreach (var entry in MatroskaEntryPoints)
			CollectionAssert.AreEqual (first, await EditAndSave (original, entry, tag => tag.Artist = NewArtist), entry);
		Assert.AreEqual (-1, first.AsSpan ().IndexOf ("OldArtist"u8), "no byte of the old artist");
	}

	// Writing back the artists read changes nothing.
	[TestMethod]
	[DynamicData (nameof (UntargetedArtistShapes))]
	public async Task UntargetedArtist_WriteBack_ChangesNothing (string shape)
	{
		var original = UntargetedArtistShape (shape);

		var saved = await EditAndSave (original, "path", tag => { tag.Artist = tag.Artist; tag.Performers = tag.Performers; tag.AlbumArtists = tag.AlbumArtists; });

		CollectionAssert.AreEqual (original, saved);
	}

	static readonly string[] OldAlbumArtistArray = ["Old Album Artist"];
	static readonly string[] NewAlbumArtistArray = ["New Album Artist"];

	[TestMethod]
	public void AlbumArtistsSet_WithEmptyUntargetedArtistAndExplicitTarget50Artist_UpdatesExplicitTarget50 ()
	{
		var original = AlbumLayout (
			null,
			Untargeted (SimpleTag ("ARTIST", "")),
			TagElement (50, SimpleTag ("ARTIST", "Old Album Artist")));

		var file = MatroskaFile.Read (original).File!;
		CollectionAssert.AreEqual (OldAlbumArtistArray, file.Tag!.AlbumArtists);

		file.Tag.AlbumArtists = ["New Album Artist"];
		var reread = MatroskaFile.Read (file.Render (original).Span).File!;
		CollectionAssert.AreEqual (NewAlbumArtistArray, reread.Tag!.AlbumArtists);
	}

	static readonly string[] OldArtistAndAlbumArtist = [OldArtist, "AlbumArt"];

	// The artist is the untargeted ARTIST and the album artist the explicit target-50 one, whichever Tag comes first
	// (ArtistsRead, #245); each sort is its own parent's SORT_WITH, and setting the album artist's sort leaves the
	// artist, its sort and the performers as they were.
	[TestMethod]
	[DataRow (true)]
	[DataRow (false)]
	public void ArtistAndAlbumArtistSorts_FollowTheirOwnArtist_InEitherTagOrder (bool explicitFirst)
	{
		var untargeted = Untargeted (SimpleTagWithSort ("ARTIST", OldArtist, "Artist key"));
		var album = TagElement (50, SimpleTagWithSort ("ARTIST", "AlbumArt", "AlbumArt key"));
		var original = explicitFirst ? AlbumLayout (null, album, untargeted) : AlbumLayout (null, untargeted, album);
		var file = MatroskaFile.Read (original).File!;
		Assert.AreEqual ("Artist key", file.Tag!.ArtistSort, "read");

		file.Tag.AlbumArtistSort = "AA key";

		var reread = MatroskaFile.Read (file.Render (original).Span).File!.Tag!;
		Assert.AreEqual (OldArtist, reread.Artist);
		CollectionAssert.AreEqual (OldArtistOnly, reread.Performers);
		Assert.AreEqual ("Artist key", reread.ArtistSort);
		Assert.AreEqual ("AA key", reread.AlbumArtistSort);
	}

	// An untargeted ALBUM_ARTIST_SORT beside an explicit target-50 album artist that has no sort of its own reads as no
	// album artist sort. Clearing the album artist leaves that sort nothing to sort, so it goes too, rather than
	// coming to light as the sort of an album artist the file no longer has.
	[TestMethod]
	public void ClearingTheExplicitAlbumArtist_DoesNotBringAHiddenSortToLight ()
	{
		var original = AlbumLayout (null,
			Untargeted (SimpleTag ("ARTIST", OldArtist), SimpleTag ("ALBUM_ARTIST_SORT", "StaleSort")),
			TagElement (50, SimpleTag ("ARTIST", "AlbumArt")));
		var file = MatroskaFile.Read (original).File!;
		Assert.IsNull (file.Tag!.AlbumArtistSort, "read");

		file.Tag.AlbumArtists = [];

		Assert.IsNull (file.Tag.AlbumArtistSort, "after the clear");
		Assert.IsNull (MatroskaFile.Read (file.Render (original).Span).File!.Tag!.AlbumArtistSort, "saved");
	}

	[TestMethod]
	public async Task FfmpegArtistWithSortBesideExplicitAlbumArtist_AlbumArtistSortIsScopedToExplicitAlbumTag ()
	{
		var original = AlbumLayout (
			null,
			Untargeted (SimpleTagWithSort ("ARTIST", OldArtist, "Artist key")),
			TagElement (50, SimpleTag ("ARTIST", "AlbumArt")));

		var initial = MatroskaFile.Read (original).File!.Tag!;
		Assert.AreEqual ("Artist key", initial.ArtistSort);
		Assert.IsNull (initial.AlbumArtistSort, "untargeted ARTIST's SORT_WITH is the artist's, not the album artist's");

		var saved = await EditAndSave (original, "path", tag => tag.AlbumArtistSort = "AA key");

		var reread = MatroskaFile.Read (saved).File!.Tag!;
		Assert.AreEqual ("Artist key", reread.ArtistSort, "untargeted ARTIST's nested sort must stay intact");
		Assert.AreEqual ("AA key", reread.AlbumArtistSort);
		CollectionAssert.AreEqual (OldArtistAndAlbumArtist, FileLevelTexts (saved, "ARTIST"), "must not split untargeted ARTIST to level 30");
		Assert.AreEqual ("ENCODER,ARTIST|50:ARTIST,ALBUM_ARTIST_SORT", TagShapes (saved), "flat ALBUM_ARTIST_SORT must land in explicit target-50 Tag");
	}

	[TestMethod]
	public async Task FfmpegArtistWithSortBesideExplicitAlbumArtistWithNestedSort_UpdatesOnlyExplicitNestedSort ()
	{
		var original = AlbumLayout (
			null,
			Untargeted (SimpleTagWithSort ("ARTIST", OldArtist, "Artist key")),
			TagElement (50, SimpleTagWithSort ("ARTIST", "AlbumArt", "Old AA key")));

		var initial = MatroskaFile.Read (original).File!.Tag!;
		Assert.AreEqual ("Artist key", initial.ArtistSort);
		Assert.AreEqual ("Old AA key", initial.AlbumArtistSort);

		var saved = await EditAndSave (original, "path", tag => tag.AlbumArtistSort = "New AA key");

		var reread = MatroskaFile.Read (saved).File!.Tag!;
		Assert.AreEqual ("Artist key", reread.ArtistSort);
		Assert.AreEqual ("New AA key", reread.AlbumArtistSort);
		CollectionAssert.AreEqual (OldArtistAndAlbumArtist, FileLevelTexts (saved, "ARTIST"), "must not split ARTIST to level 30");
		Assert.AreEqual ("ENCODER,ARTIST|50:ARTIST", TagShapes (saved));
	}

	[TestMethod]
	public async Task FfmpegArtistBesideEmptyExplicitAlbumArtist_WritingBackEmptyAlbumArtists_IsNoOp ()
	{
		var original = AlbumLayout (
			null,
			Untargeted (SimpleTag ("ARTIST", OldArtist)),
			TagElement (50, SimpleTag ("ARTIST", ""), SimpleTag ("ALBUM_ARTIST_SORT", "AA key")));

		var saved = await EditAndSave (original, "path", tag => {
			Assert.IsEmpty (tag.AlbumArtists);
			tag.AlbumArtists = [];
		});

		CollectionAssert.AreEqual (original, saved, "writing back empty AlbumArtists must not strip explicit target-50 tags");
	}

	[TestMethod]
	public async Task FfmpegArtistBesideExplicitAlbumArtistWithLevel70Sort_PairsWithExplicitAlbumArtistOnly ()
	{
		// Matching Level-70 ARTIST passes ALBUM_ARTIST_SORT down to explicit target-50 ARTIST despite untargeted ARTIST.
		var matching = AlbumLayout (
			null,
			Untargeted (SimpleTag ("ARTIST", OldArtist)),
			TagElement (50, SimpleTag ("ARTIST", "AlbumArt")),
			TagElement (70, SimpleTag ("ARTIST", "AlbumArt"), SimpleTag ("ALBUM_ARTIST_SORT", "AlbumArt, The")));

		var matchedTag = MatroskaFile.Read (matching).File!.Tag!;
		Assert.AreEqual ("AlbumArt, The", matchedTag.AlbumArtistSort);

		var cleared = await EditAndSave (matching, "path", tag => tag.AlbumArtistSort = null);
		var clearedTag = MatroskaFile.Read (cleared).File!.Tag!;
		Assert.IsNull (clearedTag.AlbumArtistSort);
		Assert.IsEmpty (FileLevelTexts (cleared, "ALBUM_ARTIST_SORT"));

		// Non-matching Level-70 ARTIST (matching untargeted ARTIST, not explicit target-50) must NOT pair with AlbumArtistSort.
		var nonMatching = AlbumLayout (
			null,
			Untargeted (SimpleInLanguage ("ARTIST", OldArtist, "eng")),
			TagElement (50, SimpleInLanguage ("ARTIST", "AlbumArt", "fre")),
			TagElement (70, SimpleInLanguage ("ARTIST", OldArtist, "eng"), SimpleTag ("ALBUM_ARTIST_SORT", "WrongSort")));

		var nonMatchedTag = MatroskaFile.Read (nonMatching).File!.Tag!;
		Assert.IsNull (nonMatchedTag.AlbumArtistSort, "must not borrow Level-70 sort that matches only the untargeted ARTIST");
	}

	[TestMethod]
	public void FfmpegArtistWithUntargetedAlbumArtistSortBesideExplicitAlbumArtistSort_ReadsExplicitTarget50Sort ()
	{
		var original = AlbumLayout (
			null,
			Untargeted (SimpleTag ("ARTIST", OldArtist), SimpleTag ("ALBUM_ARTIST_SORT", "UntargetedSort")),
			TagElement (50, SimpleTag ("ARTIST", "AlbumArt"), SimpleTag ("ALBUM_ARTIST_SORT", "ExplicitSort")));

		var tag = MatroskaFile.Read (original).File!.Tag!;
		Assert.AreEqual ("ExplicitSort", tag.AlbumArtistSort);
	}

	[TestMethod]
	public async Task FfmpegArtistBesideExplicitAlbumArtistWithBroaderValuelessSort_ClearingAlbumArtistsRemovesBroaderSort ()
	{
		var original = AlbumLayout (
			null,
			Untargeted (SimpleTag ("ARTIST", OldArtist)),
			TagElement (50, SimpleTag ("ARTIST", "AlbumArt")),
			TagElement (70, SimpleTag ("ALBUM_ARTIST_SORT", "AA key")));

		var initial = MatroskaFile.Read (original).File!.Tag!;
		Assert.AreEqual ("AA key", initial.AlbumArtistSort);

		var saved = await EditAndSave (original, "path", tag => tag.AlbumArtists = []);
		var reread = MatroskaFile.Read (saved).File!.Tag!;
		Assert.IsEmpty (reread.AlbumArtists);
		Assert.IsNull (reread.AlbumArtistSort);
		Assert.IsEmpty (FileLevelTexts (saved, "ALBUM_ARTIST_SORT"));
	}

	[TestMethod]
	public async Task FfmpegArtistWithStaleUntargetedAlbumArtistSortBesideExplicitNestedSort_UpdateOrClearDropsStaleFlatSort ()
	{
		var original = AlbumLayout (
			null,
			Untargeted (SimpleTag ("ARTIST", OldArtist), SimpleTag ("ALBUM_ARTIST_SORT", "StaleSort")),
			TagElement (50, SimpleTagWithSort ("ARTIST", "AlbumArt", "Old AA key")));

		var updated = await EditAndSave (original, "path", tag => tag.AlbumArtistSort = "New AA key");
		Assert.AreEqual ("New AA key", MatroskaFile.Read (updated).File!.Tag!.AlbumArtistSort);
		Assert.IsEmpty (FileLevelTexts (updated, "ALBUM_ARTIST_SORT"), "updating explicit nested sort must remove stale untargeted flat sort");

		var cleared = await EditAndSave (original, "path", tag => tag.AlbumArtistSort = null);
		Assert.IsNull (MatroskaFile.Read (cleared).File!.Tag!.AlbumArtistSort);
		Assert.IsEmpty (FileLevelTexts (cleared, "ALBUM_ARTIST_SORT"), "clearing explicit nested sort must remove stale untargeted flat sort");
	}
}
