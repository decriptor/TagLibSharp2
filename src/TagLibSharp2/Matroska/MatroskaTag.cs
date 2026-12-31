// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Globalization;
using TagLibSharp2.Core;

namespace TagLibSharp2.Matroska;

/// <summary>
/// Matroska <c>Tags</c> element projected onto the common tag surface.
/// </summary>
/// <remarks>
/// A value applies from its <c>TargetTypeValue</c> down to more specific levels until a level
/// sets that name, including an empty string. <c>TITLE</c> at 50 is the album or movie.
/// <c>TITLE</c> at 30 is the track. Chapter and attachment targets are not the file.
/// <para>
/// <see cref="Track"/> is <c>PART_NUMBER</c> at 30 and <see cref="DiscNumber"/> is <c>PART_NUMBER</c> at 50.
/// <c>TOTAL_PARTS</c> counts the parts of the first lower level, so <see cref="TotalTracks"/> is
/// <c>TOTAL_PARTS</c> at 50 and <see cref="TotalDiscs"/> is <c>TOTAL_PARTS</c> at 60, as in
/// https://www.matroska.org/technical/tagging-audio-example.html. TagLib writes these totals at 30 and 50,
/// so a TagLib-written file with both totals reads its disc total as <see cref="TotalTracks"/>. A 30
/// <c>TOTAL_PARTS</c> is read as <see cref="TotalTracks"/> only when no other source exists, and an untargeted
/// <c>PART_NUMBER</c>, which ffmpeg writes, is read as the track. A <see cref="TotalDiscs"/> set on a file with
/// no 40 or 50 tag and no disc number is still written at 60, where the spec reads it as a count of the 30 tags.
/// </para>
/// </remarks>
public sealed class MatroskaTag : Tag
{
	const ulong CollectionLevel = 70;
	const ulong VolumeLevel = 60;
	const ulong AlbumLevel = 50;
	const ulong PartLevel = 40;
	const ulong TrackLevel = 30;
	const string AlbumArtistName = "ALBUM_ARTIST";
	const string AlbumArtistSortName = "ALBUM_ARTIST_SORT";

	readonly List<TagBlock> _blocks = new ();
	string? _segmentTitle;

	internal MatroskaTag ()
	{
	}

	/// <inheritdoc/>
	public override TagTypes TagType => TagTypes.Matroska;

	/// <inheritdoc/>
	public override string? Title {
		get => FirstOf (TitlesRead ());
		set {
			// A title read from the collection or above is not one a clear removes: nothing nearer holds a TITLE, so null
			// and "" are checked against no title, as they were before that title was read (#329), and take nothing with
			// them.
			var held = string.IsNullOrEmpty (value) && ReadsCollectionTitle () ? [] : TitlesRead ();
			if (IsWriteBackAt (value, held, TrackLevel, "TITLE"))
				return;
			// ffmpeg's untargeted TITLE is the title, beside a segment title too, so it takes the new one in place: no
			// reader is left showing the old one (exiftool shows the first TITLE, ffprobe and MediaInfo the last, and
			// all three the TITLE tag when a save leaves out an Info/Title that does not fit; #221). When the title read
			// is then the new one, an explicit album TITLE could still be the last TITLE a reader meets, so the title
			// also goes at 30, in a new Tag after it, with its languages and sort, as an album edit keeps it; a narrower
			// TITLE that shadows the untargeted one is written below as before.
			if (!string.IsNullOrEmpty (value) && UntargetedTitles ().Length > 0) {
				var copy = UntargetedCopyAtTrack ("TITLE");
				ReplaceUntargeted ("TITLE", [value!]);
				SetSegmentTitleEdit (value);
				if (FirstOf (TitlesRead ()) == value) {
					if (ExplicitAlbumTitles ().Length > 0)
						CopyUntargetedToTrack ("TITLE");
					return;
				}

				// The TITLEs at 30 are the copy an earlier edit made: they take the untargeted TITLEs again, every
				// language, so a second edit writes what one edit to this title writes.
				if (copy is not null) {
					ReplaceCopyAtTrack ("TITLE", copy);
					return;
				}
			}

			SetValue (TrackLevel, "TITLE", value, [], ["TITLE_SORT"], shadows: false);
			if (string.IsNullOrEmpty (value))
				ClearUntargeted ("TITLE", "TITLE_SORT");
			SetSegmentTitleEdit (value);
		}
	}

	/// <summary>
	/// The titles Title reads, the first of which it returns; its setter's write-back check reads the same list.
	/// TITLE at 30 is the track, and an empty one blocks every broader title. The segment title is the file
	/// title. Otherwise the most specific file-level TITLE still displays, so a part, edition, lone album, volume
	/// or collection title is not a blank name: a tag "also applies to all Targets with numerically smaller
	/// TargetTypeValues" (tagging.html, "Target Types"; #329). At 50, ffmpeg's untargeted TITLE comes before an
	/// explicit album TITLE, which <see cref="Album"/> reads, whichever Tag is first.
	/// </summary>
	string[] TitlesRead ()
	{
		if (HasFileLevelName (TrackLevel, "TITLE"))
			return AllAt (TrackLevel, "TITLE");
		if (!string.IsNullOrEmpty (_segmentTitle))
			return [_segmentTitle!];
		if (MostSpecificFileTitle () is not ulong level)
			return [];
		var untargeted = level == AlbumLevel ? UntargetedTitles () : [];
		return untargeted.Length > 0 ? untargeted : AllAt (level, "TITLE");
	}

	// Whether Title reads a TITLE at the collection level or above: no track TITLE, no segment title, and none nearer.
	bool ReadsCollectionTitle () =>
		!HasFileLevelName (TrackLevel, "TITLE") && string.IsNullOrEmpty (_segmentTitle)
		&& MostSpecificFileTitle () is >= CollectionLevel;

	string[] UntargetedTitles () => TextsOf (ValuesWhere (IsUntargeted, "TITLE"));

	/// <summary>
	/// Puts <paramref name="values"/> in the untargeted <paramref name="name"/> that its getter reads (the first
	/// default-language one), keeping its language and nested tags, and removes the other untargeted ones in that
	/// language, which would show the old value; a TagDefault 0 value beside default ones, which the getter never reads
	/// (RFC 9559 §5.1.8.1.2.4), stays. A further value goes after it, in its language. One in another
	/// language stays: it is that language's value (#221, #245).
	/// </summary>
	void ReplaceUntargeted (string name, string[] values)
	{
		if (SortParentWhere (IsUntargeted, name) is not { } read)
			return;
		var language = LanguageOf (read);
		foreach (var block in _blocks) {
			if (IsUntargeted (block))
				block.Tags.RemoveAll (tag => tag.Name == name && !ReferenceEquals (tag, read) && LanguageOf (tag) == language
					&& tag.IsDefault == read.IsDefault);
		}

		var holder = BlockContaining (read);
		var at = holder.Tags.IndexOf (read);
		holder.Tags[at] = CopyTag (read, values[0]);
		for (var i = 1; i < values.Length; i++)
			holder.Tags.Insert (at + i, new SimpleTag (name, values[i], read.IsDefault) { Language = read.Language, LanguageBcp47 = read.LanguageBcp47 });
	}

	// A SimpleTag's language: its BCP 47 tag when it has one, else its TagLanguage, whose default is "und" (RFC 9559
	// §5.1.8.1.2.2, §5.1.8.1.2.3). An empty element is its default (RFC 8794 §6.1), and language tags compare without
	// regard to case (RFC 5646 §2.1.1), so the language is the key in upper case.
	static string LanguageOf (SimpleTag tag) =>
		(string.IsNullOrEmpty (tag.LanguageBcp47)
			? string.IsNullOrEmpty (tag.Language) ? Undetermined : tag.Language!
			: tag.LanguageBcp47!).ToUpperInvariant ();

	// The undetermined language as LanguageOf gives it.
	const string Undetermined = "UND";

	// Whether Title reads ffmpeg's untargeted TITLE: no track TITLE, no segment title, and no narrower TITLE.
	bool ReadsUntargetedTitle () =>
		!HasFileLevelName (TrackLevel, "TITLE") && string.IsNullOrEmpty (_segmentTitle)
		&& MostSpecificFileTitle () == AlbumLevel && UntargetedTitles ().Length > 0;

	static string? FirstOf (string[] values) => values.Length > 0 ? values[0] : null;

	/// <summary>
	/// The list a one-name setter writes: the list read when <paramref name="value"/> is its first name, so
	/// writing it back keeps the other names (a copy still replaces them), else the one name, else empty, which
	/// the list setter clears or keeps by its own write-back rule.
	/// </summary>
	string[] FirstSet (string? value, string[] held) =>
		string.IsNullOrEmpty (value) ? [] : IsWriteBackAt (value, held, null, "") ? held : [value!];

	/// <summary>
	/// The artists Artist and Performers read: at target 50, ffmpeg's untargeted ARTIST, the track artist (#245), before an
	/// explicit target-50 ARTIST, the album's (RFC 9559 §5.1.8.1.1.1), which <see cref="AlbumArtists"/> reads, whichever
	/// Tag is first; otherwise the nearest level's ARTIST.
	/// </summary>
	string[] ArtistsRead ()
	{
		if (ChosenLevel ("ARTIST") == AlbumLevel && TextsOf (ValuesWhere (IsUntargeted, "ARTIST")) is { Length: > 0 } untargeted)
			return untargeted;
		return All ("ARTIST");
	}

	/// <inheritdoc/>
	public override string? Artist {
		get => FirstOf (ArtistsRead ());
		set {
			if (IsWriteBackAt (value, ArtistsRead (), TrackLevel, "ARTIST"))
				return;
			if (!string.IsNullOrEmpty (value) && ReplacedUntargetedArtists ([value!], () => FirstOf (ArtistsRead ()) == value))
				return;
			SetValue (TrackLevel, "ARTIST", value, ["ARTIST_SORT"], ["ARTIST_SORT"], shadows: true);
			if (string.IsNullOrEmpty (value))
				ClearUntargeted ("ARTIST", "ARTIST_SORT");
		}
	}

	/// <inheritdoc/>
	public override string[] Performers {
		get {
			var artists = ArtistsRead ();
			return artists.Length > 0 ? artists : All ("ACTOR");
		}
		set {
			if (IsListWriteBack (value, Performers, AnyTextAt (TrackLevel, "ARTIST"), clearsOneLevel: true))
				return;
			if (HasText (value) && ReplacedUntargetedArtists ([.. NonEmpty (value)], () => SameValues (value, Performers)))
				return;
			SetValues (TrackLevel, "ARTIST", value, ["ARTIST_SORT"], ["ARTIST_SORT"], shadows: true);
			if (!HasText (value))
				ClearUntargeted ("ARTIST", "ARTIST_SORT");
		}
	}

	/// <summary>
	/// ffmpeg's untargeted ARTIST is the artist, as ffprobe, exiftool and MediaInfo show it, though its Tag's
	/// TargetTypeValue is 50 by default (RFC 9559 §5.1.8.1.1.1). So <paramref name="values"/> take its place, in the
	/// language read, and no reader is left showing the old artist (exiftool shows the first ARTIST, ffprobe and
	/// MediaInfo the last; #245). When the getter then reads them (<paramref name="readsThem"/>), nothing more is
	/// written, unless an explicit target-50 ARTIST, the album artist, could be the last ARTIST a reader meets: then the
	/// untargeted ARTISTs are copied to 30, after it, as a title edit copies the untargeted TITLE (#221). A copy an
	/// earlier edit made takes them again. Otherwise the caller writes the narrower ARTIST that shadows them as before.
	/// </summary>
	bool ReplacedUntargetedArtists (string[] values, Func<bool> readsThem)
	{
		if (TextsOf (ValuesWhere (IsUntargeted, "ARTIST")).Length == 0)
			return false;
		var copy = UntargetedCopyAtTrack ("ARTIST");
		ReplaceUntargeted ("ARTIST", values);
		if (readsThem ()) {
			if (FirstBlock (IsExplicitAlbumArtist) is not null)
				CopyUntargetedToTrack ("ARTIST");
			return true;
		}

		if (copy is null)
			return false;
		ReplaceCopyAtTrack ("ARTIST", copy);
		return true;
	}

	/// <inheritdoc/>
	/// <remarks>
	/// <para>
	/// The Matroska tagging spec stores the album as <c>TITLE</c> at <c>TargetTypeValue</c> 50
	/// (https://www.matroska.org/technical/tagging.html), and ffmpeg's <c>-metadata album=</c> writes a
	/// simple tag named <c>ALBUM</c> in a Tag with an empty Targets, whose <c>TargetTypeValue</c> is 50 by
	/// default (RFC 9559 section 5.1.8.1.1.1). The getter reads the explicit target-50 <c>TITLE</c> first,
	/// then <c>ALBUM</c>, and nothing else: a <c>TITLE</c> in a Tag with no <c>TargetTypeValue</c> is the title, as
	/// ffprobe, exiftool and MediaInfo show it, though that Tag's <c>TargetTypeValue</c> is 50 by default (#221).
	/// </para>
	/// <para>
	/// Setting the album never changes <see cref="Title"/>, and never makes ffprobe or MediaInfo show the album
	/// as the title. Both show the <c>TITLE</c> of the last Tag that has one as the file title, and ffprobe lets
	/// one in a Tag with no <c>TargetType</c> string replace the segment title; both report <c>ALBUM</c> as the
	/// album. So a file with an explicit target-50 <c>TITLE</c> has that updated, with any <c>ALBUM</c> beside
	/// it, and any other file gets <c>ALBUM</c> at target 50, in the untargeted Tag ffmpeg writes or in a new
	/// target-50 Tag, and no <c>TITLE</c>. A target-50 <c>TITLE</c> also titles the track while no narrower
	/// <c>TITLE</c> exists ("A tag defined for a given TargetTypeValue also applies to all Targets with
	/// numerically smaller TargetTypeValues"), so before it changes or goes, the title shown is kept at target
	/// 30, and the Tags with a narrower <c>TITLE</c> are moved after the album's. A clear removes every album
	/// source, after keeping the title the same way; ffmpeg's untargeted <c>TITLE</c> is no album source, and stays.
	/// That includes one with no text that leaves the file untitled: removed, a broader <c>TITLE</c> would become
	/// the title.
	/// </para>
	/// </remarks>
	public override string? Album {
		get => FirstOf (AlbumValues ());
		set {
			var hasExplicit = ExplicitAlbumTitles ().Length > 0;
			var hasFlat = FileLevelValues ("ALBUM").Length > 0;
			// An ALBUM makes AlbumValues non-empty, so the name only matters with no album, where it is TITLE.
			if (IsWriteBackAt (value, AlbumValues (), AlbumLevel, "TITLE"))
				return;
			if (string.IsNullOrEmpty (value)) {
				// Only an explicit target-50 TITLE is an album TITLE; ffmpeg's untargeted one is the title (#221).
				if (hasExplicit) {
					KeepTrackTitle ();
					var untitled = UntargetedTagsLeavingNoTitle ();
					SetValue (AlbumLevel, "TITLE", null, [], ["ALBUM_SORT"], shadows: false);
					KeepUntargetedTitles (untitled);
				}

				WriteFlatAlbum (null);
				return;
			}

			if (!hasExplicit) {
				WriteFlatAlbum (value);
				return;
			}

			KeepTrackTitle ();
			WriteExplicitAlbumTitle (value!);
			KeepTrackTitleLast ();
			if (hasFlat)
				WriteFlatAlbum (value);
		}
	}

	/// <inheritdoc/>
	public override string? AlbumArtist {
		get => FirstOf (AlbumArtists);
		set => AlbumArtists = FirstSet (value, AlbumArtists);
	}

	/// <inheritdoc/>
	/// <remarks>
	/// The album artist is <c>ARTIST</c> at the album level (<c>TargetTypeValue</c> 50), per
	/// https://www.matroska.org/technical/tagging.html. A file that carries a flat <c>ALBUM_ARTIST</c>
	/// (the name ffmpeg writes) names its album artist there instead: it is read and written, and
	/// clearing it also removes its flat <c>ALBUM_ARTIST_SORT</c>, so the specification's album-level
	/// <c>ARTIST</c> shows through.
	/// <para>
	/// ffmpeg writes the file's artist as an <c>ARTIST</c> in a Tag with an empty Targets, and ffprobe, ExifTool and
	/// MediaInfo show it as the artist and show no album artist, though that Tag's <c>TargetTypeValue</c> is 50 by
	/// default (RFC 9559 section 5.1.8.1.1.1). So an untargeted <c>ARTIST</c> is never read as the album artist (#246),
	/// and on a file with ffmpeg's untargeted Tag and no explicit target-50 <c>ARTIST</c> the album artists are read
	/// from and written to <c>ALBUM_ARTIST</c>, ffmpeg's name, which ffprobe, MediaInfo and ExifTool report as the
	/// album artist; a write there never changes <see cref="Artist"/>. An explicit target-50 <c>ARTIST</c> beside
	/// ffmpeg's Tag is the album artist, and a write takes it alone. A file tagged by the spec alone keeps the spec's
	/// model: its target-50 <c>ARTIST</c> is written or removed, and the track inherits it.
	/// </para>
	/// </remarks>
	public override string[] AlbumArtists {
		get {
			if (AlbumArtistByName)
				return All (AlbumArtistName);
			if (FirstBlock (IsUntargeted) is not null)
				return TextsOf (ValuesWhere (IsExplicitAlbum, "ARTIST"));
			return ItemLevel >= AlbumLevel ? All ("ARTIST") : AllAt (AlbumLevel, "ARTIST");
		}
		set {
			// A clear of ALBUM_ARTIST removes every visible level; the spec-level write is one level.
			var byName = AlbumArtistByName;
			var anyAlbumArtist = byName
				? AnyText (AlbumArtistName)
				: UsesExplicitAlbumArtist
					? AnyTextWhere (IsExplicitAlbum, "ARTIST")
					: AnyTextAt (AlbumLevel, "ARTIST");
			if (IsListWriteBack (value, AlbumArtists, anyAlbumArtist, clearsOneLevel: !byName))
				return;
			if (!byName) {
				// Beside ffmpeg's untargeted ARTIST, which is the artist, only the explicit target-50 ARTIST is written.
				if (FirstBlock (block => IsUntargeted (block) && block.HasName ("ARTIST")) is not null) {
					WriteExplicitAlbumArtists (value);
					return;
				}

				// ALBUM_ARTIST_SORT at 50 is the album artist's whatever the track has, so only ARTIST_SORT can be the track's.
				SetValues (AlbumLevel, "ARTIST", value, ["ARTIST_SORT"], ["ARTIST_SORT", AlbumArtistSortName], shadows: true);
				return;
			}

			if (!HasText (value)) {
				RemoveVisible (AlbumArtistName);
				RemoveVisible (AlbumArtistSortName);
				return;
			}

			SetAtValues (ChosenLevel (AlbumArtistName) ?? AlbumLevel, AlbumArtistName, value);
		}
	}

	// The explicit target-50 ARTISTs take the album artists in place, or a clear removes them with their Tag's flat sorts
	// and any value-less broader ALBUM_ARTIST_SORT passing down to them.
	void WriteExplicitAlbumArtists (string[]? values)
	{
		if (HasText (values)) {
			SetValuesWhere (IsExplicitAlbum, "ARTIST", values, () => FirstBlock (IsExplicitAlbumArtist)!);
			return;
		}

		var broaderAlbumArtistSorts = new SortedSet<ulong> ();
		foreach (var at in OwnSortLevels (AlbumLevel, "ARTIST", AlbumArtistSortName, explicitAlbumOnly: true)) {
			if (at > AlbumLevel)
				broaderAlbumArtistSorts.Add (at);
		}

		RemoveWhere (IsExplicitAlbum, "ARTIST");
		RemoveWhere (IsExplicitAlbum, "ARTIST_SORT");
		RemoveWhere (IsExplicitAlbum, AlbumArtistSortName);
		RemoveAtLevels (broaderAlbumArtistSorts, AlbumArtistSortName);
		// An untargeted album artist sort, which the album artist's sort setter treats as its own, has no album artist
		// left to sort; kept, it would read as the sort of the next album artist the file finds.
		RemoveWhere (IsUntargeted, AlbumArtistSortName);
	}

	/// <inheritdoc/>
	/// <remarks>
	/// The tagging spec's release date is <c>DATE_RELEASED</c> (https://www.matroska.org/technical/tagging.html,
	/// "Temporal Information"). It defines no <c>DATE</c>, but ffmpeg writes its date there (<c>-metadata date=</c>), and
	/// ffprobe, ExifTool and MediaInfo show it, so the getter reads <c>DATE_RELEASED</c>, then <c>DATE</c>. A set
	/// replaces the value under each of the two names the file holds, in place, and writes <c>DATE_RELEASED</c> when it
	/// holds neither; a clear removes both (#291).
	/// </remarks>
	public override string? Year {
		get => First ("DATE_RELEASED") ?? First ("DATE");
		set => SetItemWithAlias ("DATE_RELEASED", "DATE", value, Year);
	}

	/// <inheritdoc/>
	public override string? OriginalReleaseDate {
		get => First ("DATE_RECORDED");
		set => SetItem ("DATE_RECORDED", value);
	}

	/// <inheritdoc/>
	public override string? Comment {
		get => First ("COMMENT");
		set => SetItem ("COMMENT", value);
	}

	/// <inheritdoc/>
	public override string? Genre {
		get => First ("GENRE");
		set => SetItem ("GENRE", value);
	}

	/// <inheritdoc/>
	public override string[] Genres {
		get => All ("GENRE");
		set => SetItemValues ("GENRE", value);
	}

	/// <inheritdoc/>
	public override uint? Track {
		get => ParseLeading (TrackPartNumber ());
		set {
			// Changing the number keeps TotalTracks, including a total read from the old "4/12".
			var total = TrackTotal ();
			if (value is null)
				RemoveWhere (IsTrackTarget, "PART_NUMBER");
			else
				SetTrackNumber (value.Value.ToString (CultureInfo.InvariantCulture));
			if (total is not null && TrackTotal () != total)
				SetTrackTotal (total);
		}
	}

	/// <inheritdoc/>
	public override uint? TotalTracks {
		get => TrackTotal ();
		set {
			if (!IsWriteBack (value, TrackTotal ()))
				SetTrackTotal (value);
		}
	}

	/// <inheritdoc/>
	public override uint? DiscNumber {
		// PART_NUMBER is the disc only when TargetTypeValue is stored and equal to 50.
		get => ParseLeading (DiscPartNumber ());
		set {
			// Writing back the number read leaves a DISCNUMBER, which a set replaces with DISC.
			if (IsWriteBack (value, DiscNumber))
				return;
			// Changing the number keeps TotalDiscs, including a total read from the old "2/3".
			var total = DiscTotal ();
			if (!KeepsSpecDisc ()) {
				WriteDisc (value, value is null ? null : total);
				if (value is null && total is not null)
					SetDiscTotal (total);
				return;
			}

			RemoveDiscNames ();
			if (value is null) {
				RemoveWhere (IsExplicitAlbum, "PART_NUMBER");
			} else {
				var home = DiscHome ();
				ReplaceNumber (home, "PART_NUMBER", value.Value.ToString (CultureInfo.InvariantCulture));
				RemoveOthers (IsExplicitAlbum, home, "PART_NUMBER");
			}

			if (total is not null && DiscTotal () != total)
				SetDiscTotal (total);
		}
	}

	/// <inheritdoc/>
	public override uint? TotalDiscs {
		get => DiscTotal ();
		set {
			if (!IsWriteBack (value, DiscTotal ()))
				SetDiscTotal (value);
		}
	}

	/// <inheritdoc/>
	public override string? Composer {
		get => FirstOf (Composers);
		set => Composers = FirstSet (value, Composers);
	}

	/// <inheritdoc/>
	public override string[] Composers {
		get => All ("COMPOSER");
		set {
			// The write-back check runs first, as in every setter. A clear takes the composers' flat sorts with
			// them; a COMPOSER_SORT with no COMPOSER is left alone.
			if (IsListWriteBack (value, Composers, AnyText ("COMPOSER"), clearsOneLevel: false))
				return;
			if (!HasText (value) && ChosenLevel ("COMPOSER") is not null)
				RemoveVisible ("COMPOSER_SORT");
			SetItemValues ("COMPOSER", value);
			if (!HasText (value))
				ClearUntargeted ("COMPOSER", "COMPOSER_SORT");
		}
	}

	/// <inheritdoc/>
	public override string? Copyright {
		get => First ("COPYRIGHT");
		set => SetItem ("COPYRIGHT", value);
	}

	/// <inheritdoc/>
	public override string? Description {
		get => First ("DESCRIPTION");
		set => SetItem ("DESCRIPTION", value);
	}

	/// <inheritdoc/>
	public override string? Lyrics {
		get => First ("LYRICS");
		set => SetItem ("LYRICS", value);
	}

	/// <inheritdoc/>
	public override string? Subtitle {
		get => First ("SUBTITLE");
		set => SetItem ("SUBTITLE", value);
	}

	/// <inheritdoc/>
	public override uint? BeatsPerMinute {
		get => ParseWholeOrDecimal (First ("BPM"));
		set {
			// "120.0" reads as 120; writing 120 back is not a change, but a copy replaces a list of them.
			if (value is not null && value == BeatsPerMinute && (!IsCopying || All ("BPM").Length == 1))
				return;
			SetItem ("BPM", value?.ToString (CultureInfo.InvariantCulture));
		}
	}

	/// <inheritdoc/>
	public override string? Conductor {
		get => First ("CONDUCTOR");
		set => SetItem ("CONDUCTOR", value);
	}

	/// <inheritdoc/>
	public override string? Publisher {
		get => First ("PUBLISHER") ?? First ("LABEL");
		set => SetItemWithFallback ("PUBLISHER", "LABEL", value, Publisher, replaceFallback: false);
	}

	/// <inheritdoc/>
	public override string? EncodedBy {
		get => First ("ENCODED_BY");
		set => SetItem ("ENCODED_BY", value);
	}

	/// <inheritdoc/>
	public override string? EncoderSettings {
		get => First ("ENCODER_SETTINGS");
		set => SetItem ("ENCODER_SETTINGS", value);
	}

	/// <inheritdoc/>
	public override string? Grouping {
		get => First ("GROUPING");
		set => SetItem ("GROUPING", value);
	}

	/// <inheritdoc/>
	public override string? Remixer {
		get => First ("REMIXED_BY");
		set => SetItem ("REMIXED_BY", value);
	}

	/// <inheritdoc/>
	public override string? Isrc {
		get => First ("ISRC");
		set => SetItem ("ISRC", value);
	}

	/// <inheritdoc/>
	public override string? CatalogNumber {
		get => First ("CATALOG_NUMBER");
		set => SetItem ("CATALOG_NUMBER", value);
	}

	/// <inheritdoc/>
	public override string? Barcode {
		get => First ("BARCODE");
		set => SetItem ("BARCODE", value);
	}

	/// <inheritdoc/>
	public override string? InitialKey {
		get => First ("INITIAL_KEY");
		set => SetItem ("INITIAL_KEY", value);
	}

	/// <inheritdoc/>
	public override string? Mood {
		get => First ("MOOD");
		set => SetItem ("MOOD", value);
	}

	/// <inheritdoc/>
	public override string? DateTagged {
		get => First ("DATE_TAGGED");
		set => SetItem ("DATE_TAGGED", value);
	}

	/// <inheritdoc/>
	public override string? TitleSort {
		get => UntargetedTitleSort () ?? ReadSort ("TITLE", "TITLE_SORT", TrackLevel);
		set {
			if (UntargetedTitleSort () is { } nested && IsValueRead (value, nested))
				return;
			if (IsSortWriteBack (value, "TITLE", "TITLE_SORT", TrackLevel))
				return;
			if (ReplaceUntargetedTitleSort (NullIfEmpty (value)))
				return;
			SetSort ("TITLE", "TITLE_SORT", value, TrackLevel);
		}
	}

	// The sort nested in ffmpeg's untargeted TITLE, when Title reads that TITLE: the title's sort (#221).
	string? UntargetedTitleSort () =>
		ReadsUntargetedTitle () ? NestedSortOf (SortParentWhere (IsUntargeted, "TITLE")) : null;

	bool ReplaceUntargetedTitleSort (string? value) =>
		ReadsUntargetedTitle () && ReplaceNestedSortOf (SortParentWhere (IsUntargeted, "TITLE"), value);

	/// <inheritdoc/>
	/// <remarks>
	/// <c>SORT_WITH</c> nested in the <c>ARTIST</c> that <see cref="Artist"/> reads, else the flat
	/// <c>ARTIST_SORT</c> that belongs to it: in its Tag, in a broader Tag that repeats the same artist, or
	/// passed down from a broader Tag with no <c>ARTIST</c>. A broader Tag with a different artist keeps its
	/// <c>ARTIST_SORT</c> for that artist.
	/// </remarks>
	public override string? ArtistSort {
		get => ReadSort ("ARTIST", "ARTIST_SORT", null);
		set {
			if (IsSortWriteBack (value, "ARTIST", "ARTIST_SORT", null))
				return;
			SplitSharedArtist (NullIfEmpty (value));
			SetSort ("ARTIST", "ARTIST_SORT", value, null);
		}
	}

	/// <inheritdoc/>
	public override string? AlbumSort {
		get => ReadSort ("TITLE", "ALBUM_SORT", AlbumLevel);
		set {
			if (IsSortWriteBack (value, "TITLE", "ALBUM_SORT", AlbumLevel))
				return;
			SetSort ("TITLE", "ALBUM_SORT", value, AlbumLevel);
		}
	}

	/// <inheritdoc/>
	/// <remarks>
	/// <para>
	/// The sort of the album artist that <see cref="AlbumArtists"/> reads: <c>SORT_WITH</c> nested in
	/// that SimpleTag, else the flat <c>ALBUM_ARTIST_SORT</c> that belongs to it: in its Tag, in a broader
	/// Tag that repeats the same artist, or passed down from one with no artist. For a flat <c>ALBUM_ARTIST</c> that is its own
	/// <c>SORT_WITH</c> or <c>ALBUM_ARTIST_SORT</c>.
	/// See https://www.matroska.org/technical/tagging.html ("Nested Information", "Target types")
	/// and RFC 9559 section 5.1.8.
	/// </para>
	/// <para>
	/// When the file has no tag below the album level, the album-level <c>ARTIST</c> is also the
	/// track's artist, and one <c>SORT_WITH</c> is read as both this and <see cref="ArtistSort"/>.
	/// Before a write would change one of them, the <c>ARTIST</c> is copied to the track level (30),
	/// so the track keeps its own sort and the two stay independent.
	/// </para>
	/// </remarks>
	public override string? AlbumArtistSort {
		get {
			var (nested, flatLevel) = AlbumArtistSortSource ();
			return nested ?? (flatLevel is ulong read ? ReadAlbumArtistFlatSort (read) : null);
		}
		set {
			var (nested, flatLevel) = AlbumArtistSortSource ();
			if (IsAlbumArtistSortWriteBack (value, nested, flatLevel))
				return;
			if (AlbumArtistByName) {
				SetSort (AlbumArtistName, AlbumArtistSortName, value, null);
				return;
			}

			SplitSharedArtist (NullIfEmpty (value));
			if (UsesExplicitAlbumArtist) {
				SetExplicitAlbumArtistSort (value);
				return;
			}

			SetSort ("ARTIST", AlbumArtistSortName, value, AlbumArtistSortLevel);
		}
	}

	/// <inheritdoc/>
	/// <remarks>
	/// <c>SORT_WITH</c> nested in the <c>COMPOSER</c> that <see cref="Composers"/> reads, else the flat
	/// <c>COMPOSER_SORT</c> that belongs to it: at its level, at a broader level that repeats the same
	/// composer, or passed down from one with no <c>COMPOSER</c>. See https://www.matroska.org/technical/tagging.html.
	/// </remarks>
	public override string? ComposerSort {
		get => ReadSort ("COMPOSER", "COMPOSER_SORT", null);
		set {
			if (IsSortWriteBack (value, "COMPOSER", "COMPOSER_SORT", null))
				return;
			SetSort ("COMPOSER", "COMPOSER_SORT", value, null);
		}
	}

	/// <inheritdoc/>
	public override string? ReplayGainTrackGain {
		get => First ("REPLAYGAIN_TRACK_GAIN") ?? First ("REPLAYGAIN_GAIN");
		set => SetItemReplacingLegacy ("REPLAYGAIN_TRACK_GAIN", "REPLAYGAIN_GAIN", value, ReplayGainTrackGain);
	}

	/// <inheritdoc/>
	public override string? ReplayGainTrackPeak {
		get => First ("REPLAYGAIN_TRACK_PEAK") ?? First ("REPLAYGAIN_PEAK");
		set => SetItemReplacingLegacy ("REPLAYGAIN_TRACK_PEAK", "REPLAYGAIN_PEAK", value, ReplayGainTrackPeak);
	}

	/// <inheritdoc/>
	public override string? ReplayGainAlbumGain {
		get => First ("REPLAYGAIN_ALBUM_GAIN");
		set => SetItem ("REPLAYGAIN_ALBUM_GAIN", value);
	}

	/// <inheritdoc/>
	public override string? ReplayGainAlbumPeak {
		get => First ("REPLAYGAIN_ALBUM_PEAK");
		set => SetItem ("REPLAYGAIN_ALBUM_PEAK", value);
	}

	/// <inheritdoc/>
	public override string? MusicBrainzTrackId {
		get => First ("MUSICBRAINZ_TRACKID");
		set => SetItem ("MUSICBRAINZ_TRACKID", value);
	}

	/// <inheritdoc/>
	/// <remarks>The same tag as <see cref="MusicBrainzTrackId"/>, MUSICBRAINZ_TRACKID, as in Vorbis comments (#364).</remarks>
	public override string? MusicBrainzRecordingId {
		get => MusicBrainzTrackId;
		set => MusicBrainzTrackId = value;
	}

	/// <inheritdoc/>
	public override string? MusicBrainzReleaseId {
		get => First ("MUSICBRAINZ_ALBUMID");
		set => SetItem ("MUSICBRAINZ_ALBUMID", value);
	}

	/// <inheritdoc/>
	public override string? MusicBrainzArtistId {
		get => First ("MUSICBRAINZ_ARTISTID");
		set => SetItem ("MUSICBRAINZ_ARTISTID", value);
	}

	/// <inheritdoc/>
	public override string? MusicBrainzReleaseGroupId {
		get => First ("MUSICBRAINZ_RELEASEGROUPID");
		set => SetItem ("MUSICBRAINZ_RELEASEGROUPID", value);
	}

	/// <inheritdoc/>
	public override string? MusicBrainzAlbumArtistId {
		get => First ("MUSICBRAINZ_ALBUMARTISTID");
		set => SetItem ("MUSICBRAINZ_ALBUMARTISTID", value);
	}

	/// <inheritdoc/>
	public override string? MusicBrainzWorkId {
		get => First ("MUSICBRAINZ_WORKID");
		set => SetItem ("MUSICBRAINZ_WORKID", value);
	}

	/// <inheritdoc/>
	public override string? MusicBrainzDiscId {
		get => First ("MUSICBRAINZ_DISCID");
		set => SetItem ("MUSICBRAINZ_DISCID", value);
	}

	readonly List<IPicture> _pictures = new ();

	/// <summary>
	/// Gets or sets the image attachments (RFC 9559 section 21).
	/// </summary>
	/// <remarks>
	/// <para>
	/// Reading returns every attachment with an <c>image/</c> media type. Fonts and other attachments
	/// are not pictures and saving never removes them.
	/// </para>
	/// <para>
	/// Setting this property makes the next save rewrite the image attachments. An attachment that
	/// matches a picture by media type, type, description and bytes keeps its <c>FileName</c>,
	/// <c>FileUID</c> and element bytes, and its place in storage order. The match uses the media type
	/// as stored, so every picture read from the file matches its own attachment. A removed picture
	/// removes only its attachment. <see cref="Clear"/> removes every picture, so the next save
	/// removes the image attachments too.
	/// </para>
	/// <para>
	/// A new front cover is named <c>cover.jpg</c> or <c>cover.png</c> after its media type; another
	/// image type keeps its own extension, such as <c>cover.gif</c>. It goes first, as the cover art
	/// guidance asks, unless the file keeps its normal cover (<c>cover.*</c>); that one keeps its
	/// place and the new one goes after the kept attachments. A kept <c>small_cover</c> or
	/// <c>cover_land</c> is not the normal cover. Another new picture is named after its type, such
	/// as <c>back.jpg</c> or <c>artist.png</c>, and goes after the existing attachments. The description is written to <c>FileDescription</c>, and reading maps those names
	/// back to the picture type. A new <c>FileUID</c> is random, nonzero and unlike every
	/// <c>FileUID</c> in the file.
	/// </para>
	/// <para>
	/// A picture must have an <c>image/</c> media type; an empty one is detected from the bytes.
	/// Any other media type fails the save. JPEG and PNG are the formats the guidance recommends;
	/// another image type is written with its own media type. WebM has no attachments, so a save
	/// that would add one to a WebM file fails. A new or moved <c>Attachments</c> element goes in a
	/// Void or after the last Cluster with an entry in the first SeekHead (RFC 9559 section 6.3).
	/// When that SeekHead has no room for the entry, the element goes right after the first
	/// SeekHead, which is written again to list it, and everything after it moves once with every
	/// Segment Position following. A file with no SeekHead gets the element before its first
	/// Cluster (section 25.3.4). The save fails when the first SeekHead cannot be read or has an
	/// unknown size, or when the later elements cannot be moved, for example because their Cues
	/// are malformed. A save that does not set this property leaves the <c>Attachments</c> element
	/// byte for byte.
	/// </para>
	/// </remarks>
	public override IPicture[] Pictures {
		get => _pictures.ToArray ();
		set {
			_picturesChanged = true;
			_pictures.Clear ();
			if (value is null)
				return;
			foreach (var picture in value) {
				if (picture is not null)
					_pictures.Add (picture);
			}
		}
	}

	/// <inheritdoc/>
	public override void Clear ()
	{
		_blocks.Clear ();
		_keptTags.Clear ();
		_pictures.Clear ();
		_picturesChanged = true;
		SetSegmentTitleEdit (null);
	}

	bool _picturesChanged;

	/// <summary>Gets a value indicating whether <see cref="Pictures"/> was set or cleared since reading.</summary>
	internal bool PicturesChanged => _picturesChanged;

	/// <inheritdoc/>
	public override bool SupportsCustomFields => true;

	/// <inheritdoc/>
	/// <remarks>
	/// Reads the file-level <c>SimpleTag</c> elements whose <c>TagName</c> equals <paramref name="name"/>
	/// exactly, the way <see cref="Comment"/> reads <c>COMMENT</c>: the nearest level at or above the item
	/// level that sets the name wins (RFC 9559 §5.1.8.1.1 and https://www.matroska.org/technical/tagging.html).
	/// A tag with only <c>TagBinary</c> has no text and is skipped.
	/// <para>
	/// A flat sort name (<c>TITLE_SORT</c>, <c>ARTIST_SORT</c>, <c>ALBUM_SORT</c>, <c>ALBUM_ARTIST_SORT</c>,
	/// <c>COMPOSER_SORT</c>) is read, set and removed through its sort property, so it pairs with its value the
	/// same way: a sort belongs to the value it sorts, and a nested <c>SORT_WITH</c> wins over the flat name.
	/// </para>
	/// </remarks>
	public override IReadOnlyList<string> GetCustomField (string name)
	{
		CustomFieldValues.ThrowIfNull (name);
		if (IsSortName (name))
			return SortByName (name) is string sort ? [sort] : CustomFieldValues.None;
		return CustomFieldValues.IsUsableName (name) ? All (name) : CustomFieldValues.None;
	}

	static bool IsSortName (string name) =>
		name is "TITLE_SORT" or "ARTIST_SORT" or "ALBUM_SORT" or AlbumArtistSortName or "COMPOSER_SORT";

	string? SortByName (string name) => name switch {
		"TITLE_SORT" => TitleSort,
		"ARTIST_SORT" => ArtistSort,
		"ALBUM_SORT" => AlbumSort,
		AlbumArtistSortName => AlbumArtistSort,
		_ => ComposerSort,
	};

	void SetSortByName (string name, string? value)
	{
		switch (name) {
			case "TITLE_SORT":
				TitleSort = value;
				break;
			case "ARTIST_SORT":
				ArtistSort = value;
				break;
			case "ALBUM_SORT":
				AlbumSort = value;
				break;
			case AlbumArtistSortName:
				AlbumArtistSort = value;
				break;
			default:
				ComposerSort = value;
				break;
		}
	}

	/// <inheritdoc/>
	/// <remarks>
	/// Writes one <c>SimpleTag</c> per value at the item level, the level <see cref="Comment"/> and
	/// <see cref="Genre"/> write. Matroska allows a name to repeat (https://www.matroska.org/technical/tagging.html).
	/// The same name at a broader level stays and is shadowed, as the format defines. The item level is the
	/// most specific file-level target in the file, or 50 (album) when there is none, so on a file with
	/// only album tags <c>"TITLE"</c> writes the album title; <see cref="Title"/> still prefers the segment
	/// title there.
	/// <para>
	/// A value name (<c>ARTIST</c>, <c>TITLE</c>, <c>COMPOSER</c>, <c>ALBUM_ARTIST</c>, ...) is written raw: no flat
	/// sort moves with it, so a sort can be left beside a value it no longer sorts. Use the properties
	/// (<see cref="Performers"/>, <see cref="Title"/>, <see cref="Composers"/>, <see cref="AlbumArtists"/>) to keep each
	/// flat sort with its value. A flat sort name goes through its sort property (see <see cref="GetCustomField"/>).
	/// </para>
	/// </remarks>
	public override bool SetCustomField (string name, params string[] values)
	{
		CustomFieldValues.ThrowIfNull (name);
		if (!CustomFieldValues.IsUsableName (name) || !CustomFieldValues.TryNormalize (values, out var kept))
			return false;

		if (IsSortName (name)) {
			// A sort is one name for its value.
			if (kept.Count > 1)
				return false;
			SetSortByName (name, kept.Count == 0 ? null : kept[0]);
			return true;
		}

		if (kept.Count == 0) {
			RemoveCustomField (name);
			return true;
		}

		SetItemValues (name, [.. kept]);
		return true;
	}

	/// <inheritdoc/>
	/// <remarks>
	/// Removes the name at every file level the getter can climb to, so a broader value does not show
	/// through afterwards.
	/// </remarks>
	public override bool RemoveCustomField (string name)
	{
		CustomFieldValues.ThrowIfNull (name);
		if (!CustomFieldValues.IsUsableName (name))
			return false;
		if (IsSortName (name)) {
			var had = SortByName (name) is not null;
			SetSortByName (name, null);
			return had;
		}

		var item = ItemLevel;
		var removed = false;
		foreach (var block in _blocks) {
			if (!block.IsFileLevel || block.Level < item)
				continue;
			removed |= block.Tags.RemoveAll (tag => tag.Name == name) > 0;
		}
		return removed;
	}

	internal void AddPicture (IPicture picture) => _pictures.Add (picture);

	/// <summary>
	/// Writes the current tags as one <c>Tags</c> element.
	/// </summary>
	/// <returns>The EBML element, or empty when there are no tags.</returns>
	public override BinaryData Render () => RenderWithout (null, null, out _);

	/// <summary>
	/// The <c>Tags</c> element a save writes over bytes whose tags read as <paramref name="inData"/> (#244). A Tag
	/// left empty is kept only where those bytes hold the same empty Tag, so a save writes what a fresh read of them
	/// would: a Tag an earlier save filled and a clear emptied goes, as on a fresh object.
	/// </summary>
	internal BinaryData RenderOver (MatroskaTag inData, ISet<ulong>? removedAttachments, out int entries)
	{
		// The empty Tags of the bytes, as a multiset ordered by content: a file sets how many there are and what they
		// hold, so each is rendered once and found in O(log n) comparisons, with no hash an input could make collide.
		var empty = new SortedDictionary<byte[], int> (CountedByteOrder.Instance);
		foreach (var block in inData._blocks) {
			t_levelSteps++;
			if (block.Tags.Count != 0)
				continue;
			var rendered = block.Render ().ToArray ();
			empty[rendered] = empty.TryGetValue (rendered, out var count) ? count + 1 : 1;
		}

		return RenderWithout (removedAttachments, rendered => {
			var key = rendered.ToArray ();
			if (!empty.TryGetValue (key, out var count))
				return false;
			if (count == 1)
				empty.Remove (key);
			else
				empty[key] = count - 1;
			return true;
		}, out entries);
	}

	/// <summary>
	/// Writes the tags without the attachments in <paramref name="removedAttachments"/>.
	/// A <c>TagAttachmentUID</c> MUST match an attachment in the Segment (RFC 9559 section 5.1.8.1.1.6).
	/// A tag left with no target at all is dropped, so it does not become a file-level tag.
	/// </summary>
	/// <remarks>
	/// <paramref name="entries"/> is the count of Tags and SimpleTags written before the kept ones: a read of them models
	/// that many, up to <see cref="MaxEntries"/>.
	/// </remarks>
	BinaryData RenderWithout (ISet<ulong>? removedAttachments, Func<BinaryData, bool>? keepsEmpty, out int entries)
	{
		using var tags = new BinaryDataBuilder ();
		var written = 0;
		entries = 0;
		foreach (var block in _blocks) {
			t_levelSteps++;
			// A Tag contains at least one SimpleTag (RFC 9559 section 5.1.8.1.2). One that a clear emptied is
			// dropped. One that was already empty when read is kept, so a save leaves it as it was; over given bytes,
			// one that is empty there is kept. Each Tag is rendered once.
			BinaryData? rendered = null;
			if (block.Tags.Count == 0) {
				if (keepsEmpty is null ? !block.WasEmpty : !keepsEmpty ((rendered = block.Render ()).Value))
					continue;
			}

			if (removedAttachments is { Count: > 0 } && block.TargetsAttachment (removedAttachments)) {
				var kept = block.RenderWithout (removedAttachments);
				if (kept is null)
					continue;
				tags.Add (kept.Value);
			} else
				tags.Add (rendered ?? block.Render ());
			entries += 1 + CountSimpleTags (block.Tags);
			written++;
		}

		// The Tags past the entry budget, as they were read (MaxEntries).
		foreach (var kept in _keptTags) {
			tags.Add (kept);
			written++;
		}

		return written == 0 ? BinaryData.Empty : EbmlWriter.Master (MatroskaIds.Tags, tags.ToBinaryData ().Span);
	}

	/// <summary>
	/// The Tags and SimpleTags a read models, as Chapters bounds its entries (<see cref="MatroskaChapters.MaxEntries"/>):
	/// a file sets how many there are. The Tag elements past it are kept as their bytes and written back after the
	/// modelled ones, unread and unedited.
	/// </summary>
	internal const int MaxEntries = MatroskaChapters.MaxEntries;

	readonly List<byte[]> _keptTags = new ();
	int _entries;

	// Adds a Tag built in code (tests).
	internal void AddBlock (TagBlock block) => _blocks.Add (block);

	/// <summary>
	/// Adds a Tag a read parsed, or keeps its <paramref name="raw"/> bytes when it would pass <see cref="MaxEntries"/>
	/// (with every Tag after it, so the order is the file's).
	/// </summary>
	internal void AddReadBlock (TagBlock block, byte[] raw)
	{
		var entries = 1 + CountSimpleTags (block.Tags);
		if (_keptTags.Count > 0 || _entries + entries > MaxEntries) {
			_keptTags.Add (raw);
			return;
		}

		_entries += entries;
		_blocks.Add (block);
	}

	static int CountSimpleTags (List<SimpleTag> tags)
	{
		var count = tags.Count;
		foreach (var tag in tags)
			count += CountSimpleTags (tag.Children);
		return count;
	}

	static bool IsDropped (TagBlock block) => block.Tags.Count == 0 && !block.WasEmpty;

	internal void SetSegmentTitle (string? title)
	{
		_segmentTitle = title;
		_hasSegmentTitle = title is not null;
	}

	// Whether Info held a Title when read, and whether a title edit or Clear changed it since (#210).
	bool _hasSegmentTitle;

	/// <summary>Whether a save must rewrite Info/Title to <see cref="SegmentTitle"/>.</summary>
	internal bool SegmentTitleChanged { get; private set; }

	/// <summary>The segment title a save writes; null removes it.</summary>
	internal string? SegmentTitle => _segmentTitle;

	// RFC 9559 §5.1.2.9: Info/Title is the segment's title, which exiftool and MediaInfo show before the TITLE tag.
	void SetSegmentTitleEdit (string? title)
	{
		if (!_hasSegmentTitle)
			return;
		_segmentTitle = string.IsNullOrEmpty (title) ? null : title;
		SegmentTitleChanged = true;
	}

	/// <summary>
	/// Takes <paramref name="written"/>, a read of the Tags a save over the source wrote, and the segment title it wrote,
	/// as a read of that file holds them (MatroskaRewrite.Adopt): a Tag a clear emptied is gone, and nothing is pending.
	/// </summary>
	internal void Adopt (MatroskaTag written, string? segmentTitle)
	{
		_blocks.Clear ();
		_blocks.AddRange (written._blocks);
		_keptTags.Clear ();
		_keptTags.AddRange (written._keptTags);
		_entries = written._entries;
		SetSegmentTitle (segmentTitle);
		SegmentTitleChanged = false;
		_picturesChanged = false;
	}

	internal ulong ItemLevel {
		get {
			ulong? level = null;
			foreach (var block in _blocks) {
				t_levelSteps++;
				// A Tag that a clear emptied is not rendered, so it is not the item either.
				if (!block.IsFileLevel || IsDropped (block))
					continue;
				if (level is null || block.Level < level)
					level = block.Level;
			}

			return level ?? AlbumLevel;
		}
	}

	ulong? MostSpecificFileTitle ()
	{
		ulong? best = null;
		foreach (var block in _blocks) {
			if (!block.IsFileLevel || !block.HasName ("TITLE"))
				continue;
			if (best is null || block.Level < best)
				best = block.Level;
		}

		return best;
	}

	bool HasFileLevelName (ulong level, string name)
	{
		foreach (var block in _blocks) {
			t_levelSteps++;
			if (block.IsFileLevel && block.Level == level && block.HasName (name))
				return true;
		}

		return false;
	}

	// A getter's value is the first of the list its setter's write-back check reads (All, AllAt).
	string? First (string name) => FirstOf (All (name));

	string[] All (string name) => TextsOf (Values (name));

	string? FirstAt (ulong level, string name) => FirstOf (AllAt (level, name));

	string[] AllAt (ulong level, string name) => TextsOf (ValuesAt (level, name));

	// The values that hold text, in order.
	static string[] TextsOf (List<string> values)
	{
		var count = 0;
		for (var i = 0; i < values.Count; i++) {
			if (values[i].Length > 0)
				count++;
		}

		if (count == 0)
			return [];

		var result = new string[count];
		var at = 0;
		for (var i = 0; i < values.Count; i++) {
			if (values[i].Length > 0)
				result[at++] = values[i];
		}

		return result;
	}

	/// <summary>
	/// The nearest level at or above the item that sets <paramref name="name"/> wins.
	/// An empty string at that level blocks a higher level.
	/// </summary>
	List<string> Values (string name)
	{
		var chosen = ChosenLevel (name);
		return chosen is null ? new List<string> () : ValuesAt (chosen.Value, name);
	}

	ulong? ChosenLevel (string name)
	{
		var item = ItemLevel;
		ulong? chosen = null;
		foreach (var block in _blocks) {
			t_levelSteps++;
			if (!block.IsFileLevel || block.Level < item)
				continue;
			if (!block.HasName (name))
				continue;
			if (chosen is null || block.Level < chosen)
				chosen = block.Level;
		}

		return chosen;
	}

	/// <summary>
	/// <c>SORT_WITH</c> on the same SimpleTag that supplies <paramref name="name"/>.
	/// An empty nested sort does not borrow one from a later tag.
	/// </summary>
	string? NestedSort (string name)
	{
		var chosen = ChosenLevel (name);
		return chosen is null ? null : NestedSortOf (ReadSortParent (chosen.Value, name));
	}

	/// <summary>
	/// The SimpleTag whose <c>SORT_WITH</c> the one-level sort of <paramref name="name"/> reads at <paramref name="level"/>:
	/// the value its getter reads. At target 50 that is ffmpeg's untargeted ARTIST before an explicit target-50 one,
	/// whichever Tag is first (<see cref="ArtistsRead"/>); the explicit one is the album artist's.
	/// </summary>
	SimpleTag? ReadSortParent (ulong level, string name) =>
		level == AlbumLevel && name == "ARTIST" && SortParentWhere (IsUntargeted, "ARTIST") is { } untargeted
			? untargeted
			: SortParentAt (level, name);

	void SetSort (string name, string flatName, string? value, ulong? level)
	{
		// An empty sort is no sort, the way an empty parent value removes the parent.
		if (string.IsNullOrEmpty (value))
			value = null;
		var replaced = level is ulong fixedLevel
			? ReplaceNestedSortAt (fixedLevel, name, value)
			: ReplaceNestedSort (name, value);
		// One sort per value: a nested sort that took the value, or a clear, leaves no flat copy of the old one
		// for another reader to show; a flat set replaces the copy the getter reads and drops the rest of its run.
		if (level is ulong fixedAt) {
			// The flat sorts of the level's run: a set keeps one, in the value's Tag, and a clear none.
			var flats = new SortedSet<ulong> ();
			foreach (var holding in RunFrom (fixedAt, name, flatName)) {
				if (holding.HasFlat && (value is null || replaced || holding.Level != fixedAt))
					flats.Add (holding.Level);
			}

			RemoveAtLevels (flats, flatName);
			if (value is not null && !replaced)
				SetAt (fixedAt, flatName, value);
		} else if (value is null || replaced) {
			RemovePairedFlat (name, flatName);
		} else {
			var target = PairedFlatWriteLevel (name);
			RemovePairedFlat (name, flatName, target);
			SetAtValues (target, flatName, [value]);
		}
	}

	[ThreadStatic]
	static long t_levelSteps;

	/// <summary>
	/// The Tags the sort pairing visits, counted per thread. Pairing a sort is linear in the Tags of the
	/// file, so tests bound this count instead of a wall-clock time.
	/// </summary>
	internal static long LevelSteps {
		get => t_levelSteps;
		set => t_levelSteps = value;
	}

	sealed class LevelHolding (ulong level)
	{
		public ulong Level { get; } = level;
		public bool HasFlat { get; set; }
		public List<SimpleTag> Tags { get; } = [];

		// The index of each value's Tag, as ReadTags looks for the language in the Tag of the first value.
		public List<int> Blocks { get; } = [];
		public bool HasValue => Tags.Count > 0;

		// The values a getter reads at this level: one language of them (ReadTags).
		public List<string> Read => ReadTags (Tags, Blocks).ConvertAll (tag => tag.Text ?? string.Empty);
	}

	/// <summary>
	/// One pass over the Tags: each level the getters climb (from the item up, skipping a Tag that is not
	/// rendered), in order, with its values of <paramref name="name"/> and whether it holds <paramref name="flatName"/>.
	/// </summary>
	List<LevelHolding> LevelsHolding (string name, string flatName, bool explicitAlbumOnly = false)
	{
		var item = ItemLevel;
		var levels = new SortedDictionary<ulong, LevelHolding> ();
		for (var b = 0; b < _blocks.Count; b++) {
			var block = _blocks[b];
			t_levelSteps++;
			if (!block.IsFileLevel || IsDropped (block) || block.Level < item)
				continue;
			if (explicitAlbumOnly && block.Level == AlbumLevel && !block.HasTargetTypeValue)
				continue;
			if (!levels.TryGetValue (block.Level, out var holding))
				levels[block.Level] = holding = new LevelHolding (block.Level);
			foreach (var tag in block.Tags) {
				if (tag.Name == flatName)
					holding.HasFlat = true;
				if (tag.Name != name)
					continue;
				holding.Tags.Add (tag);
				holding.Blocks.Add (b);
			}
		}

		return [.. levels.Values];
	}

	/// <summary>
	/// The levels whose flat sort belongs to the <paramref name="name"/> the getter reads, item first: its run.
	/// A flat sort sorts the value in its own Tag (the ffmpeg convention), and a Tag with no value of its own
	/// passes its sort down to the value below it (tagging.html, "Target types": a tag applies to every
	/// narrower target). A broader Tag that repeats the same value is the same value, which the spec allows
	/// ("you can also repeat the value for each track"), so the run goes on through it. The run ends below
	/// the first broader Tag whose value differs: that Tag's sort, and every one above it, is another value's.
	/// </summary>
	List<LevelHolding> PairedLevels (string name, string flatName)
	{
		var paired = new List<LevelHolding> ();
		List<string>? value = null;
		foreach (var holding in LevelsHolding (name, flatName)) {
			if (holding.HasValue) {
				if (value is null)
					value = holding.Read;
				else if (!SameText (value, holding.Read))
					break;
			}

			paired.Add (holding);
		}

		return paired;
	}

	static bool SameText (List<string> a, List<string> b)
	{
		if (a.Count != b.Count)
			return false;
		for (var i = 0; i < a.Count; i++) {
			if (a[i] != b[i])
				return false;
		}

		return true;
	}

	/// <summary>The level of the flat sort that belongs to the <paramref name="name"/> the getter reads.</summary>
	ulong? PairedFlatLevel (string name, string flatName)
	{
		foreach (var holding in PairedLevels (name, flatName)) {
			if (holding.HasFlat)
				return holding.Level;
		}

		return null;
	}

	string? PairedFlat (string name, string flatName) =>
		PairedFlatLevel (name, flatName) is ulong level ? FirstAt (level, flatName) : null;

	/// <summary>
	/// Removes the flat sort at every level <see cref="PairedFlat"/> can reach, and none that belongs to another value.
	/// </summary>
	void RemovePairedFlat (string name, string flatName, ulong? keep = null)
	{
		// A copy at the level about to be written is replaced in place there, so its position stays.
		var levels = new SortedSet<ulong> ();
		foreach (var holding in PairedLevels (name, flatName)) {
			if (holding.HasFlat && holding.Level != keep)
				levels.Add (holding.Level);
		}

		RemoveAtLevels (levels, flatName);
	}

	// One pass, so a clear over many levels stays linear in the Tags.
	void RemoveAtLevels (SortedSet<ulong> levels, string name)
	{
		if (levels.Count == 0)
			return;
		foreach (var block in _blocks) {
			t_levelSteps++;
			if (block.IsFileLevel && levels.Contains (block.Level))
				block.Remove (name);
		}
	}

	/// <summary>
	/// Where a new flat sort goes: in the Tag of the value it sorts, the ffmpeg pairing. A value above the album
	/// (where ordinary fields are not written), or none, has its sort at the ordinary level, which is still in
	/// its run. The caller removes the run's other copies first, so one copy is left for every reader.
	/// </summary>
	ulong PairedFlatWriteLevel (string name) =>
		ChosenLevel (name) is ulong parent && parent <= AlbumLevel ? parent : OrdinaryWriteLevel ();

	/// <summary>
	/// Removes <paramref name="name"/> at every file level the getters can still climb to.
	/// </summary>
	void RemoveVisible (string name)
	{
		var item = ItemLevel;
		foreach (var block in _blocks) {
			if (block.IsFileLevel && block.Level >= item)
				block.Remove (name);
		}
	}

	/// <summary>
	/// The flat <c>ALBUM_ARTIST</c> names the album artist when any level the item can see has one.
	/// </summary>
	bool UsesAlbumArtistName => ChosenLevel (AlbumArtistName) is not null;

	/// <summary>
	/// The album artist is the flat <c>ALBUM_ARTIST</c>: the file has one, or it has ffmpeg's untargeted Tag and no
	/// explicit target-50 <c>ARTIST</c>, where an <c>ARTIST</c> is the artist every reader shows (#246).
	/// </summary>
	bool AlbumArtistByName => UsesAlbumArtistName || (FirstBlock (IsUntargeted) is not null && FirstBlock (IsExplicitAlbumArtist) is null);

	/// <summary>
	/// The album artist is the explicit target-50 <c>ARTIST</c> beside ffmpeg's untargeted Tag (#245, #246):
	/// the untargeted Tag holds the track's artist and its sort, so album-artist reads and writes stay on the
	/// explicit target-50 Tag.
	/// </summary>
	bool UsesExplicitAlbumArtist => !AlbumArtistByName && FirstBlock (IsUntargeted) is not null;

	/// <summary>
	/// When the track has no <c>ARTIST</c> of its own, <see cref="ArtistSort"/> inherits the album's,
	/// and both it and <see cref="AlbumArtistSort"/> read the <c>SORT_WITH</c> of one SimpleTag.
	/// Before a write that would change that shared sort, copy every <c>ARTIST</c> at the inherited
	/// level to the track level, and to the album level when it came from above the album, so each
	/// property keeps its own sort and every parent reads the same names as before.
	/// </summary>
	void SplitSharedArtist (string? value)
	{
		if (AlbumArtistByName || ChosenLevel ("ARTIST") is not ulong level)
			return;
		var shared = ReadSortParent (level, "ARTIST");
		if (shared is null || !shared.Children.Exists (child => child.Name == "SORT_WITH"))
			return;
		if (UsesExplicitAlbumArtist && (level != AlbumLevel || !ReferenceEquals (shared, SortParentWhere (IsExplicitAlbum, "ARTIST"))))
			return;
		if (ItemLevel < AlbumLevel && level != AlbumLevel)
			return;
		if (value is not null && value == NestedSortOf (shared))
			return;

		// Each copy repeats the same value, so the runs of ARTIST_SORT and ALBUM_ARTIST_SORT still reach the
		// original's flat sorts: no flat sort is copied, and none is left as a second copy.
		var artists = TagsNamedAt (level, "ARTIST");

		CopyTags (artists, TrackLevel);
		if (level > AlbumLevel)
			CopyTags (artists, AlbumLevel);
	}

	// ffmpeg's untargeted TITLE or ARTIST, every language with its nested tags, copied to a Tag at 30 (#221, #245).
	void CopyUntargetedToTrack (string name) => CopyTags (TagsWhere (IsUntargeted, name), TrackLevel);

	/// <summary>
	/// The <paramref name="name"/>s at 30 when they are a copy of the untargeted ones (<see cref="CopyUntargetedToTrack"/>):
	/// the same tags in the same order, each with its language and nested tags. Otherwise null: one at 30 of the file's
	/// own is written as before.
	/// </summary>
	List<SimpleTag>? UntargetedCopyAtTrack (string name)
	{
		var track = TagsNamedAt (TrackLevel, name);
		var untargeted = TagsWhere (IsUntargeted, name);
		if (track.Count == 0 || track.Count != untargeted.Count)
			return null;
		for (var i = 0; i < track.Count; i++) {
			if (!track[i].Render ().Span.SequenceEqual (CopyTag (untargeted[i], untargeted[i].Text).Render ().Span))
				return null;
		}

		return track;
	}

	// The copy at 30 takes the untargeted values as they are now, where the first copied one was.
	// A file sets how many there are, so this is linear in them: one pass removes the copy, and the new one goes in
	// as a range.
	void ReplaceCopyAtTrack (string name, List<SimpleTag> copy)
	{
		var block = BlockContaining (copy[0]);
		var at = block.Tags.IndexOf (copy[0]);
		var gone = new HashSet<SimpleTag> (copy);
		foreach (var held in _blocks)
			held.Tags.RemoveAll (gone.Contains);
		block.Tags.InsertRange (at, TagsWhere (IsUntargeted, name).ConvertAll (tag => CopyTag (tag, tag.Text)));
	}

	List<SimpleTag> TagsWhere (Func<TagBlock, bool> match, string name)
	{
		var found = new List<SimpleTag> ();
		foreach (var block in _blocks) {
			t_levelSteps++;
			if (!match (block))
				continue;
			foreach (var tag in block.Tags) {
				t_levelSteps++;
				if (tag.Name == name)
					found.Add (tag);
			}
		}

		return found;
	}

	List<SimpleTag> TagsNamedAt (ulong level, string name)
	{
		var found = new List<SimpleTag> ();
		foreach (var block in _blocks) {
			t_levelSteps++;
			if (!block.IsFileLevel || block.Level != level)
				continue;
			foreach (var tag in block.Tags) {
				t_levelSteps++;
				if (tag.Name == name)
					found.Add (tag);
			}
		}

		return found;
	}

	void CopyTags (List<SimpleTag> tags, ulong level)
	{
		var block = FileBlock (level);
		foreach (var tag in tags)
			block.Tags.Add (CopyTag (tag, tag.Text));
	}

	static string? NullIfEmpty (string? value) => string.IsNullOrEmpty (value) ? null : value;

	static List<string> NonEmpty (string[]? values)
	{
		var kept = new List<string> ();
		if (values is not null) {
			foreach (var value in values) {
				if (!string.IsNullOrEmpty (value))
					kept.Add (value);
			}
		}

		return kept;
	}

	// The non-empty values, in order, are what the getter already returns: writing them back changes nothing.
	static bool SameValues (string[]? values, string[] current)
	{
		var at = 0;
		if (values is not null) {
			foreach (var value in values) {
				if (string.IsNullOrEmpty (value))
					continue;
				if (at >= current.Length || current[at] != value)
					return false;
				at++;
			}
		}

		return at == current.Length;
	}

	static bool HasText (string[]? values)
	{
		if (values is null)
			return false;
		foreach (var value in values) {
			if (!string.IsNullOrEmpty (value))
				return true;
		}

		return false;
	}

	bool ReplaceNestedSort (string name, string? value)
	{
		var chosen = ChosenLevel (name);
		return chosen is not null && ReplaceNestedSortOf (ReadSortParent (chosen.Value, name), value);
	}

	/// <summary>
	/// Rewrites <c>SORT_WITH</c> on the tag the getter reads. Returns false when that tag has none.
	/// </summary>
	bool ReplaceNestedSortAt (ulong level, string name, string? value) =>
		ReplaceNestedSortOf (SortParentAt (level, name), value);

	static bool ReplaceNestedSortOf (SimpleTag? tag, string? value)
	{
		if (tag is null || !tag.Children.Exists (child => child.Name == "SORT_WITH"))
			return false;
		tag.Children.RemoveAll (child => child.Name == "SORT_WITH");
		if (value is not null)
			tag.Children.Add (new SimpleTag ("SORT_WITH", value));
		return true;
	}

	string? NestedSortAt (ulong level, string name) =>
		NestedSortOf (SortParentAt (level, name));

	static string? NestedSortOf (SimpleTag? tag)
	{
		if (tag is null)
			return null;
		foreach (var child in tag.Children) {
			if (child.Name == "SORT_WITH" && !string.IsNullOrEmpty (child.Text))
				return child.Text;
		}

		return null;
	}

	/// <summary>
	/// The SimpleTag whose <c>SORT_WITH</c> the sort getters read: the first non-empty
	/// <paramref name="name"/> at <paramref name="level"/>, preferring a default-language one.
	/// </summary>
	SimpleTag? SortParentAt (ulong level, string name) =>
		// The album TITLE is in an explicit target-50 Tag: ffmpeg's untargeted TITLE is the title, and the sort nested
		// in it is the title's (#221).
		SortParentWhere (block =>
			block.IsFileLevel && block.Level == level && !(level == AlbumLevel && name == "TITLE" && !block.HasTargetTypeValue), name);

	SimpleTag? SortParentWhere (Func<TagBlock, bool> holds, string name)
	{
		var preferDefault = false;
		foreach (var block in _blocks) {
			if (!holds (block))
				continue;
			if (block.HasDefault (name))
				preferDefault = true;
		}

		// The first value, or the undetermined-language one in its Tag (see ReadTags).
		foreach (var block in _blocks) {
			if (!holds (block))
				continue;
			SimpleTag? first = null;
			foreach (var tag in block.Tags) {
				if (tag.Name != name || (preferDefault && !tag.IsDefault) || string.IsNullOrEmpty (tag.Text))
					continue;
				if (LanguageOf (tag) == Undetermined)
					return tag;
				first ??= tag;
			}

			if (first is not null)
				return first;
		}

		return null;
	}

	List<string> ValuesAt (ulong level, string name) =>
		ValuesWhere (block => block.IsFileLevel && block.Level == level, name);

	// The values a getter reads of the Tags that match, in order (ReadTags).
	List<string> ValuesWhere (Func<TagBlock, bool> match, string name)
	{
		var found = new List<SimpleTag> ();
		var blocks = new List<int> ();
		for (var b = 0; b < _blocks.Count; b++) {
			t_levelSteps++;
			if (!match (_blocks[b]))
				continue;
			_blocks[b].Collect (name, found);
			while (blocks.Count < found.Count)
				blocks.Add (b);
		}

		return ReadTags (found, blocks).ConvertAll (tag => tag.Text ?? string.Empty);
	}

	/// <summary>
	/// The SimpleTags a getter reads of <paramref name="found"/>, in order: one language of the field. TagDefault, 1 by
	/// default, marks the default/original language to use for the tag (RFC 9559 §5.1.8.1.2.4), so the default ones
	/// when any is, else all; of those, the ones in the undetermined language ("und", the default when a SimpleTag
	/// names none) when one holds text, else in the language of the first that holds text, by TagLanguageBCP47, else
	/// TagLanguage (§5.1.8.1.2.2, §5.1.8.1.2.3). A value in another language is that language's version of the same
	/// field, not another value: ffprobe (ARTIST-fre) and ExifTool (Artist (fre)) show it as its own field (#292). The
	/// undetermined one wins wherever it sits: for ffmpeg's <c>-metadata artist-fre=Vieux -metadata artist=Old</c>,
	/// which stores the French value first, ffprobe 9.1, ExifTool 13.55 and MediaInfo 26.10 all show Artist "Old".
	/// It is the language a set replaces in place (#221, #245). The undetermined value is looked for in the Tag of the
	/// first value only (<paramref name="blocks"/> gives each value's Tag): a language-less ARTIST in an explicit album
	/// Tag is the album artist, not a version of the untargeted ARTIST.
	/// </summary>
	static List<SimpleTag> ReadTags (List<SimpleTag> found, List<int>? blocks = null)
	{
		var preferDefault = found.Exists (tag => tag.IsDefault);
		string? language = null;
		var firstBlock = -1;
		for (var i = 0; i < found.Count; i++) {
			var tag = found[i];
			if ((preferDefault && !tag.IsDefault) || string.IsNullOrEmpty (tag.Text))
				continue;
			var block = blocks?[i] ?? 0;
			if (firstBlock < 0) {
				firstBlock = block;
				language = LanguageOf (tag);
			} else if (block != firstBlock) {
				break;
			}

			if (LanguageOf (tag) == Undetermined) {
				language = Undetermined;
				break;
			}
		}

		return found.FindAll (tag => (!preferDefault || tag.IsDefault) && (language is null || LanguageOf (tag) == language));
	}

	// A target broader than the album is not where ordinary fields are written. A Tag that holds only ARTIST
	// and its sort, such as the track copy that keeps ArtistSort apart from AlbumArtistSort or a track artist
	// whose sort was just set, does not move new fields to its level: a sort write does not change where
	// later fields land, and they reach the track by inheritance.
	ulong OrdinaryWriteLevel ()
	{
		ulong? level = null;
		foreach (var block in _blocks) {
			if (!block.IsFileLevel || IsDropped (block) || IsArtistOnly (block))
				continue;
			if (level is null || block.Level < level)
				level = block.Level;
		}

		var found = level ?? ItemLevel;
		return found > AlbumLevel ? AlbumLevel : found;
	}

	static bool IsArtistOnly (TagBlock block) =>
		block.Tags.Count > 0 && block.Tags.TrueForAll (tag => tag.Name is "ARTIST" or "ARTIST_SORT");

	/// <summary>
	/// Writes an item field where its getter reads it. A value inherited from a broader target
	/// (tagging.html, "Target types") is replaced in place, so a set is not hidden behind a copy at the
	/// item level and readers that look only at the broader target see it too. A clear removes the name at
	/// every level the getter climbs to, so no inherited value shows through.
	/// </summary>
	void SetItem (string name, string? value)
	{
		// Writing back the value read changes nothing. A clear always runs, so nothing a broader level
		// holds is left for another reader to show.
		if (IsWriteBackAt (value, All (name), null, name))
			return;
		if (string.IsNullOrEmpty (value)) {
			RemoveVisible (name);
			return;
		}

		SetAtValues (ItemWriteLevel (name), name, [value!]);
	}

	void SetItemValues (string name, string[]? values)
	{
		if (IsListWriteBack (values, All (name), AnyText (name), clearsOneLevel: false))
			return;
		if (!HasText (values)) {
			RemoveVisible (name);
			return;
		}

		SetAtValues (ItemWriteLevel (name), name, values);
	}

	void SetItemReplacingLegacy (string name, string legacy, string? value, string? current) =>
		SetItemWithFallback (name, legacy, value, current, replaceFallback: true);

	// Whether a set of a field read from name, else other, is the value read and changes nothing (#136): the value read,
	// or "" where neither name holds text. A copy still drops the other values of name.
	bool KeepsValueRead (string name, string other, string? value, string? current)
	{
		if (!IsValueRead (value, current) && !(value is { Length: 0 } && !AnyText (name) && !AnyText (other)))
			return false;
		if (IsCopying && !string.IsNullOrEmpty (value) && All (name).Length > 1 && First (name) == value)
			SetAtValues (ItemWriteLevel (name), name, [value!]);
		return true;
	}

	/// <summary>
	/// A field read from <paramref name="name"/>, else from <paramref name="fallback"/>. Writing back the value
	/// read changes nothing, in a copy too, as the fallback is its own field; a copy still drops the other
	/// values of <paramref name="name"/> (Tag.IsWriteBack, the Vorbis rule). A clear removes both names, so the
	/// getter reads null. A set writes <paramref name="name"/>; an older copy of the same value under
	/// <paramref name="fallback"/> goes when <paramref name="replaceFallback"/>, so no reader shows the old one.
	/// "" counts as the value read only when no value of either name holds text (#136), so a clear has nothing to remove.
	/// </summary>
	void SetItemWithFallback (string name, string fallback, string? value, string? current, bool replaceFallback)
	{
		if (KeepsValueRead (name, fallback, value, current))
			return;

		if (string.IsNullOrEmpty (value) || replaceFallback)
			RemoveVisible (fallback);
		SetItem (name, value);
	}

	/// <summary>
	/// A field read from <paramref name="name"/>, else from <paramref name="alias"/>, another writer's name for the same
	/// field. Writing back the value read changes nothing (the <see cref="SetItemWithFallback"/> rule). A set replaces the
	/// value under each name that holds one, in place, so no reader is left showing the old one, and writes
	/// <paramref name="name"/> when neither does; a clear removes both, so the getter reads null (#291).
	/// </summary>
	void SetItemWithAlias (string name, string alias, string? value, string? current)
	{
		if (KeepsValueRead (name, alias, value, current)) {
			// A copy leaves the target holding exactly the value, and the alias is the same field: a different value
			// under it would still show.
			if (IsCopying && !string.IsNullOrEmpty (value) && AnyText (alias) && !(All (alias) is [var only] && only == value))
				SetAtValues (ItemWriteLevel (alias), alias, [value!]);
			return;
		}

		if (string.IsNullOrEmpty (value)) {
			RemoveVisible (name);
			RemoveVisible (alias);
			return;
		}

		// The field changes, so each name is written whole: a name whose first value already matches still has its
		// other values replaced (SetItem's write-back rule looks at one name and would keep them).
		var hasAlias = AnyText (alias);
		if (hasAlias)
			SetAtValues (ItemWriteLevel (alias), alias, [value!]);
		if (AnyText (name) || !hasAlias)
			SetAtValues (ItemWriteLevel (name), name, [value!]);
	}

	/// <summary>
	/// The write-back rule of <see cref="Tag.IsWriteBack(string?, string?)"/> (#136): handed exactly the value
	/// its getter read, a setter changes nothing. A copy replaces the target's list, so while
	/// <see cref="Tag.CopyTo"/> runs a value is unchanged only when the target already holds exactly that one
	/// value. <paramref name="held"/> is the list the getter reads, whose first value it returns, so the check
	/// cannot read anything the getter does not. "" is the value read only when no value of the name holds text
	/// where the setter clears (<paramref name="level"/>, or every visible level), as #136 has it, so the clear
	/// would remove nothing. A null over a field that reads null is a no-op for a setter that writes one level,
	/// whose clear could only uncover a broader value; otherwise null clears every level the getter climbs.
	/// </summary>
	bool IsWriteBackAt (string? value, string[] held, ulong? level, string name)
	{
		var current = FirstOf (held);
		if (value is null)
			return current is null && level is not null;
		if (value.Length == 0)
			return current is null && !(level is ulong at ? AnyTextAt (at, name) : AnyText (name));
		if (!IsValueRead (value, current))
			return false;
		return !IsCopying || (held.Length == 1 && held[0] == value);
	}

	/// <summary>
	/// A sort handed the value its getter read changes nothing (Tag.IsWriteBack), in a copy too, unless the flat
	/// sort read sits beside other texts at its level, which a copy replaces so the target holds one sort. A
	/// nested sort read is the value's own, and a flat sort elsewhere in its run is another field (as a Vorbis
	/// fallback field is), so a copy of a nested sort leaves the file as it is: a sort the item inherits stays
	/// where it is and its value is not split.
	/// </summary>
	bool IsSortWriteBack (string? value, string name, string flatName, ulong? level)
	{
		var (nested, flatLevel) = SortSource (name, flatName, level);
		return IsSortWriteBack (value, nested, flatLevel, flatName);
	}

	bool IsSortWriteBack (string? value, string? nested, ulong? flatLevel, string flatName)
	{
		var current = nested ?? (flatLevel is ulong read ? FirstAt (read, flatName) : null);
		// A sort never reads "", so "" is never the value read and always clears.
		if (!IsValueRead (value, current))
			return false;
		if (!IsCopying || nested is not null)
			return true;
		foreach (var held in AllAt (flatLevel!.Value, flatName)) {
			if (held != value)
				return false;
		}

		return true;
	}

	bool IsAlbumArtistSortWriteBack (string? value, string? nested, ulong? flatLevel)
	{
		var current = nested ?? (flatLevel is ulong read ? ReadAlbumArtistFlatSort (read) : null);
		if (!IsValueRead (value, current))
			return false;
		if (!IsCopying || nested is not null)
			return true;
		var heldList = UsesExplicitAlbumArtist && flatLevel!.Value == AlbumLevel
			? TextsOf (ValuesWhere (IsExplicitAlbum, AlbumArtistSortName))
			: AllAt (flatLevel!.Value, AlbumArtistSortName);
		foreach (var held in heldList) {
			if (held != value)
				return false;
		}

		return true;
	}

	string? ReadAlbumArtistFlatSort (ulong level) =>
		UsesExplicitAlbumArtist && level == AlbumLevel
			? FirstOf (TextsOf (ValuesWhere (IsExplicitAlbum, AlbumArtistSortName)))
			: FirstAt (level, AlbumArtistSortName);

	(string? Nested, ulong? FlatLevel) AlbumArtistSortSource ()
	{
		if (!UsesExplicitAlbumArtist)
			return SortSource (AlbumArtistValueName, AlbumArtistSortName, AlbumArtistSortLevel);
		var nested = NestedSortOf (SortParentWhere (IsExplicitAlbum, "ARTIST"));
		foreach (var holding in RunFrom (AlbumLevel, "ARTIST", AlbumArtistSortName, explicitAlbumOnly: true)) {
			if (holding.HasFlat)
				return (nested, holding.Level);
		}

		return (nested, null);
	}

	void SetExplicitAlbumArtistSort (string? value)
	{
		if (string.IsNullOrEmpty (value))
			value = null;
		var replaced = ReplaceNestedSortOf (SortParentWhere (IsExplicitAlbum, "ARTIST"), value);
		var flats = new SortedSet<ulong> ();
		foreach (var holding in RunFrom (AlbumLevel, "ARTIST", AlbumArtistSortName, explicitAlbumOnly: true)) {
			if (holding.HasFlat && (value is null || replaced || holding.Level != AlbumLevel))
				flats.Add (holding.Level);
		}

		RemoveAtLevels (flats, AlbumArtistSortName);
		RemoveWhere (IsUntargeted, AlbumArtistSortName);
		if (value is not null && !replaced)
			SetValuesWhere (IsExplicitAlbum, AlbumArtistSortName, [value], () => FirstBlock (IsExplicitAlbumArtist) ?? FirstBlock (IsExplicitAlbum)!);
	}

	/// <summary>
	/// Where a sort is read: the <c>SORT_WITH</c> nested in the value the getter reads, and the level of the flat
	/// sort that belongs to it. A sort of a value the getter reads at one level (<paramref name="level"/>: the track
	/// title, the album title, the album-level <c>ARTIST</c>) belongs to that level's run, the level and each
	/// broader one up to a different value (<see cref="RunFrom"/>), so a value-less broader sort passes down to it
	/// as every other sort does. Any other sort belongs to the run of the value the item reads (<see cref="PairedLevels"/>).
	/// </summary>
	(string? Nested, ulong? FlatLevel) SortSource (string name, string flatName, ulong? level)
	{
		if (level is not ulong at)
			return (NestedSort (name), PairedFlatLevel (name, flatName));
		foreach (var holding in RunFrom (at, name, flatName)) {
			if (holding.HasFlat)
				return (NestedSortAt (at, name), holding.Level);
		}

		return (NestedSortAt (at, name), null);
	}

	string? ReadSort (string name, string flatName, ulong? level)
	{
		var (nested, flatLevel) = SortSource (name, flatName, level);
		return nested ?? (flatLevel is ulong read ? FirstAt (read, flatName) : null);
	}

	string AlbumArtistValueName => AlbumArtistByName ? AlbumArtistName : "ARTIST";

	// The album artist is the album-level ARTIST once the file has a track level (AlbumArtists reads level 50
	// then), so its sort belongs to that level's run; otherwise it is the value the item reads.
	ulong? AlbumArtistSortLevel => AlbumArtistByName || ItemLevel >= AlbumLevel ? null : AlbumLevel;

	/// <summary>
	/// The list form: the values read, in order, are a no-op, in a copy too, as the target then holds exactly
	/// that list. An empty list is the value read only when no value holds text where the setter clears; null
	/// over an empty list is a no-op only for a one-level setter (<paramref name="clearsOneLevel"/>).
	/// </summary>
	static bool IsListWriteBack (string[]? values, string[] current, bool anyText, bool clearsOneLevel)
	{
		if (values is null)
			return clearsOneLevel && current.Length == 0;
		if (!HasText (values))
			return current.Length == 0 && !anyText;
		return SameValues (values, current);
	}

	// Whether any visible file-level value of the name holds text.
	bool AnyText (string name)
	{
		var item = ItemLevel;
		foreach (var block in _blocks) {
			t_levelSteps++;
			if (!block.IsFileLevel || block.Level < item)
				continue;
			foreach (var tag in block.Tags) {
				if (tag.Name == name && !string.IsNullOrEmpty (tag.Text))
					return true;
			}
		}

		return false;
	}

	bool AnyTextAt (ulong level, string name) =>
		AnyTextWhere (block => block.IsFileLevel && block.Level == level, name);

	bool AnyTextWhere (Func<TagBlock, bool> match, string name)
	{
		foreach (var block in _blocks) {
			t_levelSteps++;
			if (!match (block))
				continue;
			foreach (var tag in block.Tags) {
				if (tag.Name == name && !string.IsNullOrEmpty (tag.Text))
					return true;
			}
		}

		return false;
	}

	// The level the getter reads, unless that is broader than the album, where ordinary fields are not written.
	ulong ItemWriteLevel (string name) =>
		ChosenLevel (name) is ulong level && level <= AlbumLevel ? level : OrdinaryWriteLevel ();

	string? TrackPartNumber ()
	{
		var atTrack = FirstAt (TrackLevel, "PART_NUMBER");
		if (atTrack is not null)
			return atTrack;
		// By the spec an omitted TargetTypeValue is 50, which would make this the disc. ffmpeg writes the
		// track number here and omits TargetTypeValue, so an untargeted PART_NUMBER is read as the track.
		return TextWhere (block => block.IsFileLevel && !block.HasTargetTypeValue, "PART_NUMBER");
	}

	/// <summary>
	/// Writes the track number where the getter reads it: the level 30 or untargeted <c>PART_NUMBER</c>.
	/// </summary>
	void SetTrackNumber (string text)
	{
		var home = FirstBlock (block => block.IsFileLevel && block.Level == TrackLevel && block.HasName ("PART_NUMBER"))
			?? FirstBlock (block => block.IsFileLevel && !block.HasTargetTypeValue && block.HasName ("PART_NUMBER"));
		if (home is null) {
			SetAt (TrackLevel, "PART_NUMBER", text);
			return;
		}

		ReplaceNumber (home, "PART_NUMBER", text);
		RemoveOthers (IsTrackTarget, home, "PART_NUMBER");
	}

	// TOTAL_PARTS is the "total number of parts defined at the first lower level"
	// (https://www.matroska.org/technical/tagging.html, Organization Information), so the album's
	// track count is TOTAL_PARTS at 50 and the set's disc count is TOTAL_PARTS at 60
	// (https://www.matroska.org/technical/tagging-audio-example.html, "Collection of CD sets").
	// A block that omits TargetTypeValue is 50. TRACKTOTAL and TOTALTRACKS are Vorbis names that ffmpeg
	// copies from FLAC; the spec does not name them. TOTAL_PARTS at 30 counts a track's own parts, but
	// TagLib writes the track total there, so it is read last and never written.
	uint? TrackTotal () =>
		SpecTrackTotal () ?? FirstNumberWhere (IsTrackLevel, "TOTAL_PARTS");

	uint? SpecTrackTotal () =>
		ParseLeading (AlbumTotalBlock () is { } album ? Text (album, "TOTAL_PARTS") : null)
		?? ParseEmbeddedTotal (TrackPartNumber ())
		?? ParseLeading (LowestLevelText ("TRACKTOTAL", "TOTALTRACKS"));

	void SetTrackTotal (uint? value)
	{
		var keepsTotalParts = KeepsTotalParts ();
		// The level 30 fallback goes when it is what the getter shows, and on a clear, which would otherwise expose it.
		if (value is null || SpecTrackTotal () is null)
			RemoveWhere (IsTrackLevel, "TOTAL_PARTS");
		RemoveFileLevel ("TRACKTOTAL");
		RemoveFileLevel ("TOTALTRACKS");

		// As for the disc (#205): ffprobe shows TOTAL_PARTS only as a raw tag, and shows ffmpeg's PART_NUMBER "n/m" as
		// the track with its total, as MediaInfo does. A file that does not already keep its total as TOTAL_PARTS
		// (the spec's at 50, ffmpeg's untargeted one, or TagLib's at 30) gets it after its track number; a total
		// with no number to follow is TOTAL_PARTS.
		if (value is not null && !keepsTotalParts && ParseLeading (TrackPartNumber ()) is uint number) {
			RemoveWhere (IsAlbumTarget, "TOTAL_PARTS");
			StripEmbeddedTotal (IsTrackTarget, "PART_NUMBER");
			SetTrackNumber (number.ToString (CultureInfo.InvariantCulture) + "/" + value.Value.ToString (CultureInfo.InvariantCulture));
			return;
		}

		if (value is null) {
			RemoveWhere (IsAlbumTarget, "TOTAL_PARTS");
			StripEmbeddedTotal (IsTrackTarget, "PART_NUMBER");
			return;
		}

		var home = TrackTotalHome ();
		ReplaceOrAdd (home, "TOTAL_PARTS", value.Value.ToString (CultureInfo.InvariantCulture));
		RemoveOthers (IsAlbumTarget, home, "TOTAL_PARTS");
		StripEmbeddedTotal (IsTrackTarget, "PART_NUMBER");
	}

	bool KeepsTotalParts () => AlbumTotalBlock () is not null || FirstNumberWhere (IsTrackLevel, "TOTAL_PARTS") is not null;

	// The album the file's disc belongs to first, then any stored 50, then a block that omits TargetTypeValue.
	TagBlock? AlbumTotalBlock () =>
		FirstBlock (block => IsExplicitAlbum (block) && Text (block, "PART_NUMBER") is not null && HasNumber (block, "TOTAL_PARTS"))
		?? FirstBlock (block => IsExplicitAlbum (block) && HasNumber (block, "TOTAL_PARTS"))
		?? FirstBlock (block => IsUntargeted (block) && HasNumber (block, "TOTAL_PARTS"));

	TagBlock TrackTotalHome () =>
		AlbumTotalBlock ()
		?? FirstBlock (block => IsAlbumTarget (block) && block.HasName ("TOTAL_PARTS"))
		?? FirstBlock (block => IsExplicitAlbum (block) && block.HasName ("PART_NUMBER"))
		?? FirstBlock (IsExplicitAlbum)
		?? FirstBlock (IsUntargeted)
		?? FileBlock (AlbumLevel);

	string? DiscPartNumber () => TextWhere (IsExplicitAlbum, "PART_NUMBER") ?? LowestLevelText ("DISCNUMBER", "DISC");

	uint? DiscTotal () =>
		FirstNumberWhere (IsVolume, "TOTAL_PARTS")
		?? ParseEmbeddedTotal (DiscPartNumber ())
		?? ParseLeading (LowestLevelText ("DISCTOTAL", "TOTALDISCS"));

	void SetDiscTotal (uint? value)
	{
		// A disc written as ffmpeg's DISC keeps its total there, as "n/m".
		if (!KeepsSpecDisc () && ParseLeading (LowestLevelText ("DISCNUMBER", "DISC")) is uint number) {
			WriteDisc (number, value);
			return;
		}

		// 60 TOTAL_PARTS counts "the first lower TargetTypeValue that is specified in the file"
		// (tagging.html, Target Types Parts). Without a 40 or 50 tag that is the track, so a known disc
		// number moves to 50 PART_NUMBER first and the 60 total then counts discs.
		if (value is not null && !HasAlbumOrPartTarget () && DiscNumber is { } disc)
			DiscNumber = disc;
		RemoveFileLevel ("DISCTOTAL");
		RemoveFileLevel ("TOTALDISCS");
		if (value is null) {
			RemoveWhere (IsVolume, "TOTAL_PARTS");
		} else {
			var home = FirstBlock (block => IsVolume (block) && HasNumber (block, "TOTAL_PARTS"))
				?? FirstBlock (block => IsVolume (block) && block.HasName ("TOTAL_PARTS"))
				?? FileBlock (VolumeLevel);
			ReplaceOrAdd (home, "TOTAL_PARTS", value.Value.ToString (CultureInfo.InvariantCulture));
			RemoveOthers (IsVolume, home, "TOTAL_PARTS");
		}

		StripEmbeddedTotal (IsExplicitAlbum, "PART_NUMBER");
		StripEmbeddedTotal (block => block.IsFileLevel, "DISC");
		StripEmbeddedTotal (block => block.IsFileLevel, "DISCNUMBER");
	}

	/// <summary>
	/// Whether the file keeps its disc as the specification's <c>PART_NUMBER</c> at an explicit target of 50
	/// (tagging.html, Target Types Parts). Any other file gets ffmpeg's <c>DISC</c>: ffprobe shows every
	/// <c>PART_NUMBER</c> as a track number, whatever its target, and ffprobe, exiftool and MediaInfo show
	/// <c>DISC</c> as the disc (#205).
	/// </summary>
	bool KeepsSpecDisc () => FirstBlock (block => IsExplicitAlbum (block) && block.HasName ("PART_NUMBER")) is not null;

	/// <summary>
	/// Writes ffmpeg's <c>DISC</c>, "n" or "n/m", in the untargeted Tag ffmpeg writes, else in a Tag at target 50, and
	/// removes the other copies of the disc and of its total. Null removes the disc.
	/// </summary>
	void WriteDisc (uint? number, uint? total)
	{
		RemoveDiscNames ();
		RemoveFileLevel ("DISCTOTAL");
		RemoveFileLevel ("TOTALDISCS");
		RemoveWhere (IsVolume, "TOTAL_PARTS");
		if (number is null)
			return;
		var home = FirstBlock (IsUntargeted) ?? FirstBlock (IsExplicitAlbum) ?? AddFileBlock (new TagBlock (AlbumLevel));
		var text = number.Value.ToString (CultureInfo.InvariantCulture);
		ReplaceOrAdd (home, "DISC", total is null ? text : text + "/" + total.Value.ToString (CultureInfo.InvariantCulture));
	}

	/// <summary>
	/// The explicit album target that stores the disc. An omitted <c>TargetTypeValue</c> is not this target.
	/// </summary>
	TagBlock DiscHome ()
	{
		var withPart = FirstBlock (block => IsExplicitAlbum (block) && block.HasName ("PART_NUMBER"));
		if (withPart is not null)
			return withPart;
		var withTotal = FirstBlock (block => IsExplicitAlbum (block) && block.HasName ("TOTAL_PARTS"));
		if (withTotal is not null)
			return withTotal;
		var album = FirstBlock (IsExplicitAlbum);
		if (album is not null)
			return album;
		return AddFileBlock (new TagBlock (AlbumLevel));
	}

	static bool IsTrackTarget (TagBlock block) =>
		block.IsFileLevel && (block.Level == TrackLevel || !block.HasTargetTypeValue);

	static bool IsExplicitAlbum (TagBlock block) =>
		block.IsFileLevel && block.HasTargetTypeValue && block.Level == AlbumLevel;

	// TITLE at an explicit target of 50. An untargeted TITLE is not this: ffmpeg's untargeted tag is
	// the file title's neighbour, and a TITLE added there is what ffprobe reports as the title.
	string[] ExplicitAlbumTitles () => TextsOf (ValuesWhere (IsExplicitAlbum, "TITLE"));

	string[] FileLevelValues (string name) => TextsOf (ValuesWhere (block => block.IsFileLevel, name));

	// The spec's album (an explicit target-50 TITLE), then ffmpeg's ALBUM. A TITLE in a Tag with an empty Targets is
	// the title, as every reader shows it, though its TargetTypeValue defaults to 50 (#221).
	string[] AlbumValues ()
	{
		var specified = ExplicitAlbumTitles ();
		return specified.Length > 0 ? specified : FileLevelValues ("ALBUM");
	}

	// Replace every ALBUM simple tag ffmpeg wrote, or add one at target 50. Do not add TITLE beside it.
	void WriteFlatAlbum (string? value)
	{
		if (string.IsNullOrEmpty (value)) {
			foreach (var block in _blocks) {
				t_levelSteps++;
				if (block.IsFileLevel)
					block.Remove ("ALBUM");
			}

			return;
		}

		// The ALBUM the getter reads takes the value, keeping its language; the others in that language go, as they
		// would show the old value, and one in another language stays, as ReplaceUntargeted keeps them (#292).
		if (SortParentWhere (block => block.IsFileLevel, "ALBUM") is { } read) {
			var language = LanguageOf (read);
			foreach (var block in _blocks) {
				t_levelSteps++;
				if (block.IsFileLevel)
					block.Tags.RemoveAll (tag => tag.Name == "ALBUM" && !ReferenceEquals (tag, read) && LanguageOf (tag) == language
						&& tag.IsDefault == read.IsDefault);
			}

			var holder = BlockContaining (read);
			holder.Tags[holder.Tags.IndexOf (read)] = CopyTag (read, value!);
			return;
		}

		ReplaceOrAdd (FirstBlock (IsUntargeted) ?? AddFileBlock (new TagBlock (AlbumLevel)), "ALBUM", value!);
	}

	// The album TITLE at an explicit target of 50. ffmpeg's untargeted TITLE is the file title: it stays.
	void WriteExplicitAlbumTitle (string value) =>
		SetValuesWhere (IsExplicitAlbum, "TITLE", [value], () => FirstBlock (IsExplicitAlbum) ?? AddFileBlock (new TagBlock (AlbumLevel)));

	/// <summary>
	/// Before a <c>TITLE</c> at 50 changes: while no narrower <c>TITLE</c> exists the track inherits it, so the
	/// title the file shows (<see cref="Title"/>, the segment title included) is written at 30. A new 30 Tag
	/// goes after the album's, where ffprobe and MediaInfo, which show the last Tag's <c>TITLE</c>, read it.
	/// </summary>
	void KeepTrackTitle ()
	{
		if (!HasFileLevelName (AlbumLevel, "TITLE") || HasFileLevelNameBelow (AlbumLevel, "TITLE"))
			return;
		// A title read from ffmpeg's untargeted TITLE is copied with its languages and nested sort, so the title and
		// its sort read as before (#221).
		if (ReadsUntargetedTitle ()) {
			CopyUntargetedToTrack ("TITLE");
			return;
		}

		var shown = FirstOf (TitlesRead ());
		if (!string.IsNullOrEmpty (shown))
			SetValue (TrackLevel, "TITLE", shown, [], ["TITLE_SORT"], shadows: false);
	}

	/// <summary>
	/// The untargeted Tags, each with its SimpleTags as they are, when the TITLEs at 50 are still the nearest after
	/// <see cref="KeepTrackTitle"/>, which keeps a title they give at 30: so they read as no title. That is an
	/// untargeted TITLE that holds no text and is the default (RFC 9559 §5.1.8.1.2.4), beside an album TITLE that is
	/// not. It is not the album's, and it is what stops a broader TITLE from being the title, so a clear of the album
	/// leaves it (<see cref="KeepUntargetedTitles"/>). Otherwise none.
	/// </summary>
	List<(TagBlock Block, SimpleTag[] Tags)> UntargetedTagsLeavingNoTitle ()
	{
		var held = new List<(TagBlock, SimpleTag[])> ();
		if (MostSpecificFileTitle () != AlbumLevel)
			return held;
		foreach (var block in _blocks) {
			if (IsUntargeted (block))
				held.Add ((block, block.Tags.ToArray ()));
		}

		return held;
	}

	// Puts back the TITLEs a clear of the album took from the untargeted Tags, each where it was: the clear only
	// removes SimpleTags, so what is left of a Tag is in the order it had.
	static void KeepUntargetedTitles (List<(TagBlock Block, SimpleTag[] Tags)> held)
	{
		foreach (var (block, tags) in held) {
			var merged = new List<SimpleTag> (tags.Length);
			var left = 0;
			foreach (var tag in tags) {
				if (tag.Name == "TITLE")
					merged.Add (tag);
				else if (left < block.Tags.Count && ReferenceEquals (block.Tags[left], tag))
					merged.Add (block.Tags[left++]);
			}

			block.Tags.Clear ();
			block.Tags.AddRange (merged);
		}
	}

	/// <summary>
	/// ffprobe and MediaInfo show the <c>TITLE</c> of the last Tag that has one, so the Tags holding a narrower
	/// <c>TITLE</c> move after the last explicit album Tag that has one. Tag order carries no meaning in the
	/// spec; this only changes which <c>TITLE</c> those readers meet last.
	/// </summary>
	void KeepTrackTitleLast ()
	{
		var lastAlbum = _blocks.FindLastIndex (IsAlbumTitleBlock);
		var narrower = new List<TagBlock> ();
		for (var i = 0; i < lastAlbum; i++) {
			t_levelSteps++;
			var block = _blocks[i];
			if (block.IsFileLevel && block.Level < AlbumLevel && block.HasName ("TITLE"))
				narrower.Add (block);
		}

		var moving = new HashSet<TagBlock> (narrower);
		_blocks.RemoveAll (moving.Contains);
		_blocks.InsertRange (_blocks.FindLastIndex (IsAlbumTitleBlock) + 1, narrower);
	}

	static bool IsAlbumTitleBlock (TagBlock block) => IsExplicitAlbum (block) && block.HasName ("TITLE");

	static bool IsExplicitAlbumArtist (TagBlock block) => IsExplicitAlbum (block) && block.HasName ("ARTIST");

	bool HasFileLevelNameBelow (ulong level, string name) =>
		FirstBlock (block => block.IsFileLevel && block.Level < level && block.HasName (name)) is not null;

	// A missing TargetTypeValue is 50, so this is an explicit or an untargeted album block.
	static bool IsAlbumTarget (TagBlock block) => block.IsFileLevel && block.Level == AlbumLevel;

	static bool IsUntargeted (TagBlock block) => block.IsFileLevel && !block.HasTargetTypeValue;

	static bool IsTrackLevel (TagBlock block) => block.IsFileLevel && block.Level == TrackLevel;

	static bool IsVolume (TagBlock block) => block.IsFileLevel && block.Level == VolumeLevel;

	bool HasAlbumOrPartTarget () => FirstBlock (block => block.IsFileLevel && block.Level is AlbumLevel or PartLevel) is not null;

	static bool HasNumber (TagBlock block, string name) => ParseLeading (Text (block, name)) is not null;

	// ffmpeg's untargeted tag holds the track's own values, so a clear of a track-level field removes them there too,
	// with their flat sort; an explicit target keeps the specification's inheritance (#211).
	void ClearUntargeted (string name, string sort)
	{
		RemoveWhere (IsUntargeted, name);
		RemoveWhere (IsUntargeted, sort);
	}

	void RemoveWhere (Func<TagBlock, bool> match, string name)
	{
		foreach (var block in _blocks) {
			if (match (block))
				block.Remove (name);
		}
	}

	void RemoveOthers (Func<TagBlock, bool> match, TagBlock keep, string name)
	{
		foreach (var block in _blocks) {
			if (match (block) && !ReferenceEquals (block, keep))
				block.Remove (name);
		}
	}

	void RemoveFileLevel (string name) => RemoveWhere (block => block.IsFileLevel, name);

	void StripEmbeddedTotal (Func<TagBlock, bool> match, string name)
	{
		foreach (var block in _blocks) {
			if (!match (block))
				continue;
			for (var i = 0; i < block.Tags.Count; i++) {
				var tag = block.Tags[i];
				var text = tag.Text;
				if (tag.Name != name || text is null || text.Length == 0)
					continue;
				var slash = SlashAt (text);
				if (slash <= 0)
					continue;
				block.Tags[i] = CopyTag (tag, text.Substring (0, slash));
			}
		}
	}

	uint? FirstNumberWhere (Func<TagBlock, bool> match, string name)
	{
		foreach (var block in _blocks) {
			if (!match (block))
				continue;
			var parsed = ParseLeading (Text (block, name));
			if (parsed is not null)
				return parsed;
		}

		return null;
	}

	// A name outside the tagging spec has no defined level, so the most specific file-level target wins.
	string? LowestLevelText (string name, string alias)
	{
		ulong? bestLevel = null;
		string? best = null;
		foreach (var block in _blocks) {
			if (!block.IsFileLevel)
				continue;
			var text = Text (block, name) ?? Text (block, alias);
			if (text is null)
				continue;
			if (bestLevel is null || block.Level < bestLevel.Value) {
				bestLevel = block.Level;
				best = text;
			}
		}

		return best;
	}

	void RemoveDiscNames ()
	{
		RemoveFileLevel ("DISC");
		RemoveFileLevel ("DISCNUMBER");
	}

	// The new number keeps the old element's "/total", so a reader of the slash form still sees the total.
	static void ReplaceNumber (TagBlock block, string name, string number)
	{
		var old = Text (block, name);
		var total = ParseEmbeddedTotal (old);
		ReplaceOrAdd (block, name, total is null ? number : number + "/" + total.Value.ToString (CultureInfo.InvariantCulture));
	}

	static void ReplaceOrAdd (TagBlock block, string name, string value)
	{
		for (var i = 0; i < block.Tags.Count; i++) {
			if (block.Tags[i].Name != name)
				continue;
			block.Tags[i] = CopyTag (block.Tags[i], value);
			for (var j = block.Tags.Count - 1; j > i; j--) {
				if (block.Tags[j].Name == name)
					block.Tags.RemoveAt (j);
			}

			return;
		}

		block.Tags.Add (new SimpleTag (name, value));
	}

	string? TextWhere (Func<TagBlock, bool> match, string name)
	{
		foreach (var block in _blocks) {
			if (!match (block))
				continue;
			var text = Text (block, name);
			if (text is not null)
				return text;
		}

		return null;
	}

	TagBlock? FirstBlock (Func<TagBlock, bool> match)
	{
		foreach (var block in _blocks) {
			if (match (block))
				return block;
		}

		return null;
	}

	static string? Text (TagBlock block, string name)
	{
		foreach (var tag in block.Tags) {
			if (tag.Name == name && !string.IsNullOrEmpty (tag.Text))
				return tag.Text;
		}

		return null;
	}

	void SetValue (ulong level, string name, string? value, string[] inherited, string[] owned, bool shadows) =>
		SetValues (level, name, string.IsNullOrEmpty (value) ? null : [value!], inherited, owned, shadows);

	/// <summary>
	/// Writes a value at one level and keeps each flat sort with the value it sorts (tagging.html, "Target
	/// types"; the ffmpeg convention keeps a value and its flat sort in one Tag). A new value in a Tag whose
	/// <paramref name="inherited"/> flat sort a narrower value reads moves that sort to the narrower value. A
	/// value removed from a Tag takes that Tag's <paramref name="owned"/> flat sorts with it. When the getters
	/// climb through this level (<paramref name="shadows"/>), a value equal to the broader one it now shadows is
	/// a repeat of it and copies its SimpleTags, nested <c>SORT_WITH</c> included, so the narrower levels that
	/// read the broader value keep reading the same sort.
	/// </summary>
	void SetValues (ulong level, string name, string[]? values, string[] inherited, string[] owned, bool shadows)
	{
		var had = HasFileLevelName (level, name);
		// The narrower value and the sorts of its run that sit in this Tag or above: the write must not take them.
		var narrower = ChosenLevel (name) is ulong n && n < level ? n : (ulong?)null;
		var kept = new List<(string Flat, ulong At)> ();
		if (narrower is not null) {
			foreach (var flat in inherited) {
				if (PairedFlatLevel (name, flat) is ulong at && at >= level)
					kept.Add ((flat, at));
			}
		}

		// A value that leaves this Tag takes the flat sorts of its run with it: its own Tag's, and a broader
		// value-less Tag's that passed down to it, which would otherwise pass on to another value.
		var run = new List<(string Flat, ulong At)> ();
		if (had && !HasText (values)) {
			foreach (var flat in owned) {
				foreach (var at in OwnSortLevels (level, name, flat))
					run.Add ((flat, at));
			}
		}

		if (!HasText (values))
			RemoveAt (level, name);
		else if (shadows && !had && ShadowedLevel (level, name, values!) is ulong shadowed)
			CopyTags (TagsNamedAt (shadowed, name), level);
		else
			SetAtValues (level, name, values);
		if (had && !HasFileLevelName (level, name)) {
			foreach (var flat in owned) {
				var levels = new SortedSet<ulong> ();
				foreach (var (runFlat, at) in run) {
					if (runFlat == flat && !kept.Contains ((flat, at)))
						levels.Add (at);
				}

				RemoveAtLevels (levels, flat);
			}
		}

		// A value placed between the narrower value and its sort, or a repeat of it renamed here, would leave
		// the sort with another value; it moves down to the value it sorts.
		foreach (var (flat, at) in kept) {
			if (PairedFlatLevel (name, flat) != at)
				MoveTags (at, narrower!.Value, flat);
		}
	}

	/// <summary>
	/// The levels whose flat sorts belong to the value at <paramref name="level"/> alone: its own Tag, and each
	/// value-less broader Tag up to the next one that holds a value. A broader Tag that repeats the same value
	/// keeps its own sort, which the narrower levels read once this value goes (tagging.html, "Target types": a
	/// tag applies to every narrower target).
	/// </summary>
	List<ulong> OwnSortLevels (ulong level, string name, string flatName, bool explicitAlbumOnly = false)
	{
		var own = new List<ulong> ();
		foreach (var holding in LevelsHolding (name, flatName, explicitAlbumOnly)) {
			if (holding.Level < level)
				continue;
			if (holding.Level > level && holding.HasValue)
				break;
			own.Add (holding.Level);
		}

		return own;
	}

	// The nearest broader level with a value of the name, when that value is the same list of texts as values.
	ulong? ShadowedLevel (ulong level, string name, string[] values)
	{
		var written = NonEmpty (values);
		foreach (var holding in LevelsHolding (name, name)) {
			if (holding.Level <= level || !holding.HasValue)
				continue;
			return SameText (NonEmpty ([.. holding.Read]), written) ? holding.Level : null;
		}

		return null;
	}

	/// <summary>The levels of the run that starts at <paramref name="level"/>: it, and each broader level up to a different value.</summary>
	List<LevelHolding> RunFrom (ulong level, string name, string flatName, bool explicitAlbumOnly = false)
	{
		var run = new List<LevelHolding> ();
		List<string>? value = null;
		foreach (var holding in LevelsHolding (name, flatName, explicitAlbumOnly)) {
			if (holding.Level < level)
				continue;
			if (holding.Level == level)
				value = holding.Read;
			else if (holding.HasValue && (value is null || !SameText (value, holding.Read)))
				break;
			run.Add (holding);
		}

		return run;
	}

	void MoveTags (ulong from, ulong to, string name)
	{
		// Only the sort the narrower value read moves, so the narrower level holds none of its own.
		var moving = TagsNamedAt (from, name);
		RemoveAt (from, name);
		var home = FileBlock (to);
		foreach (var tag in moving)
			home.Tags.Add (tag);
	}

	void SetAt (ulong level, string name, string? value)
	{
		if (string.IsNullOrEmpty (value)) {
			RemoveAt (level, name);
			return;
		}

		SetAtValues (level, name, new[] { value! });
	}

	void SetAtValues (ulong level, string name, string[]? values) =>
		SetValuesWhere (block => block.IsFileLevel && block.Level == level, name, values, () => FileBlock (level));

	/// <summary>
	/// Replaces the values of <paramref name="name"/> in the Tags that match: the default-language ones when there are
	/// any, in place, keeping the other languages. With none, the values go in <paramref name="home"/>.
	/// </summary>
	void SetValuesWhere (Func<TagBlock, bool> match, string name, string[]? values, Func<TagBlock> home)
	{
		var matches = new List<SimpleTag> ();
		var blocks = new List<int> ();
		for (var b = 0; b < _blocks.Count; b++) {
			if (!match (_blocks[b]))
				continue;
			foreach (var tag in _blocks[b].Tags) {
				if (tag.Name == name) {
					matches.Add (tag);
					blocks.Add (b);
				}
			}
		}

		// The values the getter reads take the new ones; another language's version of the field stays (#292).
		var primary = ReadTags (matches, blocks);

		var incoming = new List<string> ();
		if (values is not null) {
			foreach (var value in values) {
				if (!string.IsNullOrEmpty (value))
					incoming.Add (value);
			}
		}

		if (incoming.Count == 0) {
			RemoveTags (primary);
			return;
		}

		if (primary.Count == 0) {
			var block = home ();
			foreach (var value in incoming)
				block.Tags.Add (new SimpleTag (name, value));
			return;
		}

		var holder = BlockContaining (primary[0]);
		var first = CopyTag (primary[0], incoming[0]);
		ReplaceTag (primary[0], first);
		if (primary.Count > 1)
			RemoveTags (primary.GetRange (1, primary.Count - 1));
		// The further values follow the first, before a value in another language that stays (#292).
		var further = new List<SimpleTag> (incoming.Count - 1);
		for (var i = 1; i < incoming.Count; i++)
			further.Add (CopyTag (i < primary.Count ? primary[i] : primary[0], incoming[i]));
		holder.Tags.InsertRange (holder.Tags.IndexOf (first) + 1, further);
	}

	static SimpleTag CopyTag (SimpleTag previous, string? text)
	{
		var tag = new SimpleTag (previous.Name, text, previous.IsDefault) {
			Language = previous.Language,
			LanguageBcp47 = previous.LanguageBcp47,
			Binary = previous.Binary
		};
		tag.Children.AddRange (previous.Children);
		return tag;
	}

	void ReplaceTag (SimpleTag previous, SimpleTag replacement)
	{
		foreach (var block in _blocks) {
			var index = block.Tags.IndexOf (previous);
			if (index < 0)
				continue;
			block.Tags[index] = replacement;
			return;
		}
	}

	TagBlock BlockContaining (SimpleTag tag)
	{
		foreach (var block in _blocks) {
			if (block.Tags.Contains (tag))
				return block;
		}

		return FileBlock (ItemLevel);
	}

	void RemoveTags (List<SimpleTag> tags)
	{
		foreach (var block in _blocks) {
			block.Tags.RemoveAll (tag => tags.Contains (tag));
		}
	}

	void RemoveAt (ulong level, string name)
	{
		foreach (var block in _blocks) {
			t_levelSteps++;
			if (block.IsFileLevel && block.Level == level)
				block.Remove (name);
		}
	}

	// ffmpeg's untargeted tag is the file's level 50 tag. A disc-only 50 tag added before it is not the home of new fields.
	TagBlock FileBlock (ulong level) =>
		FirstBlock (block => block.IsFileLevel && block.Level == level && !block.HasTargetTypeValue)
		?? FirstBlock (block => block.IsFileLevel && block.Level == level)
		?? AddFileBlock (new TagBlock (level));

	// A new target goes before the file's narrower targets, as in the spec's examples (70, 60, 50, 30).
	// Readers that keep the last PART_NUMBER or TOTAL_PARTS they meet then still see the narrowest one.
	// ffmpeg's untargeted tag holds the track, so a new album or broader target goes before it too.
	TagBlock AddFileBlock (TagBlock created)
	{
		for (var i = 0; i < _blocks.Count; i++) {
			var block = _blocks[i];
			if (block.IsFileLevel && (block.Level < created.Level || (!block.HasTargetTypeValue && created.Level >= AlbumLevel))) {
				_blocks.Insert (i, created);
				return created;
			}
		}

		_blocks.Add (created);
		return created;
	}

	static uint? ParseNumber (string? text)
	{
		if (text is null)
			return null;
		return uint.TryParse (text, NumberStyles.None, CultureInfo.InvariantCulture, out var value)
			? value
			: null;
	}

	// The number before '/' is the part. The number after it is the total, not another part.
	static uint? ParseLeading (string? text)
	{
		if (text is null)
			return null;
		var slash = SlashAt (text);
		var head = slash > 0 ? text.Substring (0, slash) : text;
		return ParseNumber (head);
	}

	static uint? ParseEmbeddedTotal (string? text)
	{
		if (text is null)
			return null;
		var slash = SlashAt (text);
		if (slash <= 0 || slash >= text.Length - 1)
			return null;
		return ParseNumber (text.Substring (slash + 1));
	}

	static int SlashAt (string text)
	{
#if NETSTANDARD2_0
		return text.IndexOf ('/');
#else
		return text.IndexOf ('/', StringComparison.Ordinal);
#endif
	}

	static uint? ParseWholeOrDecimal (string? text)
	{
		var whole = ParseNumber (text);
		if (whole is not null || text is null)
			return whole;
		return decimal.TryParse (text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number)
			&& number >= 0
			&& number <= uint.MaxValue
			? (uint)number
			: null;
	}
}

/// <summary>One <c>Tag</c> element and the target it describes.</summary>
internal sealed class TagBlock
{
	public TagBlock (ulong level, bool hasTargetTypeValue = true)
	{
		Level = level;
		HasTargetTypeValue = hasTargetTypeValue;
	}

	public ulong Level { get; set; }

	public bool HasTargetTypeValue { get; set; }

	public bool HasChapter { get; set; }

	public bool HasAttachment { get; set; }

	public bool HasTrack { get; set; }

	public bool HasEdition { get; set; }

	// The block leaves the file only when every UID of a kind is nonzero.
	// A zero means every part of that kind and is not cancelled by another UID.
	public bool IsFileLevel => !HasChapter && !HasAttachment && !HasTrack && !HasEdition;

	public List<SimpleTag> Tags { get; } = new ();

	/// <summary>The Tag had no SimpleTag when it was read.</summary>
	public bool WasEmpty { get; set; }

	readonly List<byte[]> _targetChildren = [];

	byte[]? _original;

	internal void KeepOriginal (byte[] element) => _original = element;

	internal void KeepTarget (byte[] element) => _targetChildren.Add (element);

	/// <summary>Gets the nonzero <c>TagAttachmentUID</c> values in the targets.</summary>
	public List<ulong> AttachmentUids { get; } = [];

	public bool TargetsAttachment (ISet<ulong> uids)
	{
		foreach (var uid in AttachmentUids) {
			if (uids.Contains (uid))
				return true;
		}

		return false;
	}

	/// <summary>
	/// Renders the tag with the <c>TagAttachmentUID</c> elements in <paramref name="uids"/> removed.
	/// </summary>
	/// <returns>The element, or null when no target UID is left.</returns>
	public BinaryData? RenderWithout (ISet<ulong> uids)
	{
		var children = new List<byte[]> ();
		var targetsLeft = 0;
		foreach (var child in _targetChildren) {
			if (!EbmlReader.TryRead (child, 0, child.Length, out var element) || element.UnknownSize) {
				children.Add (child);
				continue;
			}

			var isUid = element.Id is MatroskaIds.TagAttachmentUid or MatroskaIds.TagTrackUid
				or MatroskaIds.TagChapterUid or MatroskaIds.TagEditionUid;
			if (element.Id == MatroskaIds.TagAttachmentUid
				&& uids.Contains (EbmlReader.ReadUInt (child.AsSpan (element.DataOffset, (int)element.DataLength))))
				continue;
			if (isUid)
				targetsLeft++;
			children.Add (child);
		}

		if (targetsLeft == 0)
			return null;

		return Render (children);
	}

	public bool HasName (string name)
	{
		foreach (var tag in Tags) {
			if (tag.Name == name)
				return true;
		}

		return false;
	}

	public bool HasDefault (string name)
	{
		foreach (var tag in Tags) {
			if (tag.Name == name && tag.IsDefault)
				return true;
		}

		return false;
	}

	public void Collect (string name, List<SimpleTag> found)
	{
		foreach (var tag in Tags) {
			if (tag.Name == name)
				found.Add (tag);
		}
	}

	public void Remove (string name) => Tags.RemoveAll (tag => tag.Name == name);

	public BinaryData Render () =>
		_original is not null ? new BinaryData (_original) : Render (_targetChildren);

	BinaryData Render (List<byte[]> targetChildren)
	{
		using var body = new BinaryDataBuilder ();
		if (HasTargetTypeValue)
			body.Add (EbmlWriter.Unsigned (MatroskaIds.TargetTypeValue, Level));
		foreach (var child in targetChildren)
			body.Add (child);
		using var tag = new BinaryDataBuilder ();
		var targets = body.ToBinaryData ();
		// Targets is mandatory. A block with no target type and no UIDs still writes an empty master.
		tag.Add (EbmlWriter.Master (MatroskaIds.Targets, targets.Span));
		foreach (var simple in Tags)
			tag.Add (simple.Render ());
		return EbmlWriter.Master (MatroskaIds.Tag, tag.ToBinaryData ().Span);
	}
}

/// <summary>One <c>SimpleTag</c>. Nested tags are attributes of this one.</summary>
internal sealed class SimpleTag
{
	public SimpleTag (string name, string? text, bool isDefault = true)
	{
		Name = name;
		Text = text;
		IsDefault = isDefault;
	}

	public string Name { get; }

	public string? Text { get; }

	public bool IsDefault { get; }

	public string? Language { get; set; }

	public string? LanguageBcp47 { get; set; }

	public byte[]? Binary { get; set; }

	public List<SimpleTag> Children { get; } = new ();

	/// <summary>
	/// Nested SimpleTags below <see cref="MatroskaFile.MaxSimpleTagDepth"/>, as their stored bytes.
	/// They are written back after <see cref="Children"/>, so the nesting is kept without being parsed.
	/// </summary>
	public List<byte[]> KeptChildren { get; } = new ();

	public BinaryData Render ()
	{
		using var body = new BinaryDataBuilder ();
		body.Add (EbmlWriter.String (MatroskaIds.TagName, Name));
		if (Language is not null)
			body.Add (EbmlWriter.String (MatroskaIds.TagLanguage, Language));
		if (LanguageBcp47 is not null)
			body.Add (EbmlWriter.String (MatroskaIds.TagLanguageBcp47, LanguageBcp47));
		if (!IsDefault)
			body.Add (EbmlWriter.Unsigned (MatroskaIds.TagDefault, 0));
		if (Text is not null)
			body.Add (EbmlWriter.String (MatroskaIds.TagString, Text));
		if (Binary is not null)
			body.Add (EbmlWriter.Master (MatroskaIds.TagBinary, Binary));
		foreach (var child in Children)
			body.Add (child.Render ());
		foreach (var child in KeptChildren)
			body.Add (child);
		return EbmlWriter.Master (MatroskaIds.SimpleTag, body.ToBinaryData ().Span);
	}
}

/// <summary>One image attachment.</summary>
sealed class MatroskaPicture : IPicture
{
	public MatroskaPicture (string mimeType, PictureType pictureType, string description, byte[] data)
	{
		MimeType = mimeType;
		PictureType = pictureType;
		Description = description;
		PictureData = new BinaryData (data);
	}

	public string MimeType { get; }

	public PictureType PictureType { get; }

	public string Description { get; }

	public BinaryData PictureData { get; }
}

/// <summary>
/// Byte arrays in order: shorter first, then by their bytes. An ordered structure keyed by content takes O(log n)
/// comparisons whatever the content, where a hash of it is a choice a file can make collide.
/// </summary>
internal static class ByteOrder
{
	public static int Compare (ReadOnlySpan<byte> x, ReadOnlySpan<byte> y) =>
		x.Length != y.Length ? x.Length.CompareTo (y.Length) : x.SequenceCompareTo (y);
}

/// <summary><see cref="ByteOrder"/>, each comparison counted in <see cref="MatroskaTag.LevelSteps"/>.</summary>
internal sealed class CountedByteOrder : IComparer<byte[]>
{
	public static readonly CountedByteOrder Instance = new ();

	public int Compare (byte[]? x, byte[]? y)
	{
		MatroskaTag.LevelSteps++;
		return ByteOrder.Compare (x, y);
	}
}

