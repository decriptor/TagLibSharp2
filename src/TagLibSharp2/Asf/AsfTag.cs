// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Globalization;

using TagLibSharp2.Core;

namespace TagLibSharp2.Asf;

/// <summary>
/// Represents an ASF/WMA tag with metadata from Content Description and Extended Content Description objects.
/// </summary>
public sealed class AsfTag : Tag
{
	AsfContentDescription _contentDescription;
	readonly List<AsfDescriptor> _descriptors;

	/// <summary>
	/// Creates a new empty ASF tag.
	/// </summary>
	public AsfTag ()
	{
		_contentDescription = new AsfContentDescription ("", "", "", "", "");
		_descriptors = [];
	}

	/// <summary>
	/// Creates an ASF tag from parsed Content Description and Extended Content Description objects.
	/// </summary>
	public AsfTag (AsfContentDescription? contentDescription, AsfExtendedContentDescription? extendedContent)
	{
		_contentDescription = contentDescription ?? new AsfContentDescription ("", "", "", "", "");
		_descriptors = extendedContent?.Descriptors.ToList () ?? [];
	}

	/// <inheritdoc/>
	public override TagTypes TagType => TagTypes.Asf;

	// ═══════════════════════════════════════════════════════════════
	// Content Description Mappings (5 fixed fields)
	// ═══════════════════════════════════════════════════════════════

	/// <inheritdoc/>
	public override string? Title {
		get => ContentDescriptionText ("Title");
		set => SetContentDescriptionValue ("Title", value);
	}

	/// <inheritdoc/>
	public override string? Artist {
		get => ContentDescriptionText ("Author");
		set => SetContentDescriptionValue ("Author", value);
	}

	/// <inheritdoc/>
	public override string? Copyright {
		get => ContentDescriptionText ("Copyright");
		set => SetContentDescriptionValue ("Copyright", value);
	}

	/// <inheritdoc/>
	public override string? Comment {
		get => ContentDescriptionText ("Description");
		set => SetContentDescriptionValue ("Description", value);
	}

	/// <summary>
	/// Gets or sets the rating field from Content Description.
	/// </summary>
	public string Rating {
		get => ContentDescriptionText ("Rating") ?? "";
		set => SetContentDescriptionValue ("Rating", value);
	}

	// ═══════════════════════════════════════════════════════════════
	// Extended Content Description Mappings (WM/* attributes)
	// ═══════════════════════════════════════════════════════════════

	/// <inheritdoc/>
	public override string? Album {
		get => GetString ("WM/AlbumTitle") is { Length: > 0 } album ? album : null;
		set => SetString ("WM/AlbumTitle", value);
	}

	/// <inheritdoc/>
	public override string? Year {
		get => GetString ("WM/Year");
		set => SetString ("WM/Year", value);
	}

	/// <inheritdoc/>
	public override string? Genre {
		get => GetString ("WM/Genre") is { Length: > 0 } genre ? genre : null;
		set => SetString ("WM/Genre", value);
	}

	/// <inheritdoc/>
	public override uint? Track {
		get => GetNumber ("WM/TrackNumber");
		set => SetNumber ("WM/TrackNumber", value);
	}

	/// <inheritdoc/>
	public override string? AlbumArtist {
		get => GetString ("WM/AlbumArtist");
		set => SetString ("WM/AlbumArtist", value);
	}

	/// <inheritdoc/>
	public override string? Composer {
		get => GetString ("WM/Composer");
		set => SetString ("WM/Composer", value);
	}

	/// <inheritdoc/>
	public override string? Conductor {
		get => GetString ("WM/Conductor");
		set => SetString ("WM/Conductor", value);
	}

	/// <inheritdoc/>
	public override uint? DiscNumber {
		get => ParsePartOfSet ().disc;
		set {
			var (disc, count) = ParsePartOfSet ();
			if (IsWriteBack (value, disc))
				return;
			SetPartOfSet (value, count);
		}
	}

	/// <inheritdoc/>
	public override uint? TotalDiscs {
		get => ParsePartOfSet ().count;
		set {
			var (disc, count) = ParsePartOfSet ();
			if (IsWriteBack (value, count))
				return;
			SetPartOfSet (disc, value);
		}
	}

	/// <summary>
	/// Gets the disc count from WM/PartOfSet.
	/// </summary>
	public uint? DiscCount => TotalDiscs;

	/// <inheritdoc/>
	public override uint? BeatsPerMinute {
		get => GetNumber ("WM/BeatsPerMinute");
		set => SetNumber ("WM/BeatsPerMinute", value);
	}

	/// <inheritdoc/>
	public override string? Publisher {
		get => GetString ("WM/Publisher");
		set => SetString ("WM/Publisher", value);
	}

	/// <inheritdoc/>
	public override string? Lyrics {
		get => GetString ("WM/Lyrics");
		set => SetString ("WM/Lyrics", value);
	}

	/// <inheritdoc/>
	public override string? Isrc {
		get => GetString ("WM/ISRC");
		set => SetString ("WM/ISRC", value);
	}

	/// <inheritdoc/>
	public override bool IsCompilation {
		get => FirstBool ("WM/IsCompilation") == true;
		set {
			// Writing back true, or false when every stored value is a BOOL false (or none is stored), is a no-op.
			// False over any other value, a true the getter does not reach or a DWORD 1 say, is a clear, as is any
			// value a copy writes.
			if (!IsCopying && (value ? IsCompilation : OnlyFalseIsStored ("WM/IsCompilation")))
				return;
			SetBool ("WM/IsCompilation", value);
		}
	}

	/// <inheritdoc/>
	/// <remarks>The same attribute as <see cref="MusicBrainzRecordingId"/>, "MusicBrainz/Track Id" (#364).</remarks>
	public override string? MusicBrainzTrackId {
		get => MusicBrainzRecordingId;
		set => MusicBrainzRecordingId = value;
	}

	/// <inheritdoc/>
	public override string? MusicBrainzReleaseId {
		get => GetString ("MusicBrainz/Album Id");
		set => SetString ("MusicBrainz/Album Id", value);
	}

	/// <inheritdoc/>
	public override string? MusicBrainzArtistId {
		get => GetString ("MusicBrainz/Artist Id");
		set => SetString ("MusicBrainz/Artist Id", value);
	}

	/// <inheritdoc/>
	public override string? MusicBrainzAlbumArtistId {
		get => GetString ("MusicBrainz/Album Artist Id");
		set => SetString ("MusicBrainz/Album Artist Id", value);
	}

	/// <inheritdoc/>
	public override string? ReplayGainTrackGain {
		get => GetString ("REPLAYGAIN_TRACK_GAIN");
		set => SetString ("REPLAYGAIN_TRACK_GAIN", value);
	}

	/// <inheritdoc/>
	public override string? ReplayGainTrackPeak {
		get => GetString ("REPLAYGAIN_TRACK_PEAK");
		set => SetString ("REPLAYGAIN_TRACK_PEAK", value);
	}

	/// <inheritdoc/>
	public override string? ReplayGainAlbumGain {
		get => GetString ("REPLAYGAIN_ALBUM_GAIN");
		set => SetString ("REPLAYGAIN_ALBUM_GAIN", value);
	}

	/// <inheritdoc/>
	public override string? ReplayGainAlbumPeak {
		get => GetString ("REPLAYGAIN_ALBUM_PEAK");
		set => SetString ("REPLAYGAIN_ALBUM_PEAK", value);
	}

	/// <inheritdoc/>
	public override string? R128TrackGain {
		get => GetString ("R128_TRACK_GAIN");
		set => SetString ("R128_TRACK_GAIN", value);
	}

	/// <inheritdoc/>
	public override string? R128AlbumGain {
		get => GetString ("R128_ALBUM_GAIN");
		set => SetString ("R128_ALBUM_GAIN", value);
	}

	// ═══════════════════════════════════════════════════════════════
	// Extended Metadata Fields
	// ═══════════════════════════════════════════════════════════════

	/// <inheritdoc/>
	public override string? Subtitle {
		get => GetString ("WM/SubTitle");
		set => SetString ("WM/SubTitle", value);
	}

	/// <inheritdoc/>
	public override string? Language {
		get => GetString ("WM/Language");
		set => SetString ("WM/Language", value);
	}

	/// <inheritdoc/>
	public override string? OriginalReleaseDate {
		get => GetString ("WM/OriginalReleaseDate");
		set => SetString ("WM/OriginalReleaseDate", value);
	}

	/// <inheritdoc/>
	public override string? Barcode {
		get => GetString ("WM/Barcode");
		set => SetString ("WM/Barcode", value);
	}

	/// <inheritdoc/>
	public override string? CatalogNumber {
		get => GetString ("WM/CatalogNo");
		set => SetString ("WM/CatalogNo", value);
	}

	/// <inheritdoc/>
	public override uint? TotalTracks {
		get => GetNumber ("WM/TrackTotal");
		set => SetNumber ("WM/TrackTotal", value);
	}

	/// <inheritdoc/>
	public override string? Grouping {
		get => GetString ("WM/ContentGroupDescription");
		set => SetString ("WM/ContentGroupDescription", value);
	}

	/// <inheritdoc/>
	public override string? Remixer {
		get => GetString ("WM/ModifiedBy");
		set => SetString ("WM/ModifiedBy", value);
	}

	/// <inheritdoc/>
	public override string? InitialKey {
		get => GetString ("WM/InitialKey");
		set => SetString ("WM/InitialKey", value);
	}

	/// <inheritdoc/>
	public override string? Mood {
		get => GetString ("WM/Mood");
		set => SetString ("WM/Mood", value);
	}

	/// <inheritdoc/>
	public override string? MediaType {
		get => GetString ("WM/Media");
		set => SetString ("WM/Media", value);
	}

	/// <inheritdoc/>
	public override string? EncodedBy {
		get => GetString ("WM/EncodedBy");
		set => SetString ("WM/EncodedBy", value);
	}

	/// <inheritdoc/>
	public override string? EncoderSettings {
		get => GetString ("WM/EncodingSettings");
		set => SetString ("WM/EncodingSettings", value);
	}

	/// <inheritdoc/>
	public override string? Description {
		get => GetString ("WM/Description");
		set => SetString ("WM/Description", value);
	}

	/// <inheritdoc/>
	public override string? DateTagged {
		get => GetString ("WM/DateTagged");
		set => SetString ("WM/DateTagged", value);
	}

	/// <inheritdoc/>
	public override string? AmazonId {
		get => GetString ("ASIN");
		set => SetString ("ASIN", value);
	}

	// ═══════════════════════════════════════════════════════════════
	// MusicBrainz Extended IDs
	// ═══════════════════════════════════════════════════════════════

	/// <inheritdoc/>
	public override string? MusicBrainzReleaseGroupId {
		get => GetString ("MusicBrainz/Release Group Id");
		set => SetString ("MusicBrainz/Release Group Id", value);
	}

	/// <inheritdoc/>
	public override string? MusicBrainzWorkId {
		get => GetString ("MusicBrainz/Work Id");
		set => SetString ("MusicBrainz/Work Id", value);
	}

	/// <inheritdoc/>
	public override string? MusicBrainzDiscId {
		get => GetString ("MusicBrainz/Disc Id");
		set => SetString ("MusicBrainz/Disc Id", value);
	}

	/// <inheritdoc/>
	/// <remarks>
	/// "MusicBrainz/Track Id", where Picard stores the recording ID (Picard documentation, "Tag Mapping"). A
	/// "MusicBrainz/Recording Id", which this library wrote before 0.8.0, is read when there is none and is replaced on
	/// a set (#364).
	/// </remarks>
	public override string? MusicBrainzRecordingId {
		get => GetPicardString ("MusicBrainz/Track Id", "MusicBrainz/Recording Id");
		set => SetPicardString ("MusicBrainz/Track Id", "MusicBrainz/Recording Id", value);
	}

	/// <inheritdoc/>
	public override string? MusicBrainzReleaseStatus {
		get => GetString ("MusicBrainz/Album Status");
		set => SetString ("MusicBrainz/Album Status", value);
	}

	/// <inheritdoc/>
	public override string? MusicBrainzReleaseType {
		get => GetString ("MusicBrainz/Album Type");
		set => SetString ("MusicBrainz/Album Type", value);
	}

	/// <inheritdoc/>
	public override string? MusicBrainzReleaseCountry {
		get => GetString ("MusicBrainz/Album Release Country");
		set => SetString ("MusicBrainz/Album Release Country", value);
	}

	// ═══════════════════════════════════════════════════════════════
	// AcoustId Fields
	// ═══════════════════════════════════════════════════════════════

	/// <inheritdoc/>
	public override string? AcoustIdId {
		get => GetString ("Acoustid/Id");
		set => SetString ("Acoustid/Id", value);
	}

	/// <inheritdoc/>
	public override string? AcoustIdFingerprint {
		get => GetString ("Acoustid/Fingerprint");
		set => SetString ("Acoustid/Fingerprint", value);
	}

	/// <inheritdoc/>
	public override string? PodcastFeedUrl {
		get => GetString ("WM/PodcastFeedUrl");
		set => SetString ("WM/PodcastFeedUrl", value);
	}

	// ═══════════════════════════════════════════════════════════════
	// Classical Music Fields
	// ═══════════════════════════════════════════════════════════════

	/// <inheritdoc/>
	public override string? Work {
		get => GetString ("WM/Work");
		set => SetString ("WM/Work", value);
	}

	/// <inheritdoc/>
	public override string? Movement {
		get => GetString ("WM/Movement");
		set => SetString ("WM/Movement", value);
	}

	/// <inheritdoc/>
	public override uint? MovementNumber {
		get => GetNumber ("WM/MovementNumber");
		set => SetNumber ("WM/MovementNumber", value);
	}

	/// <inheritdoc/>
	public override uint? MovementTotal {
		get => GetNumber ("WM/MovementTotal");
		set => SetNumber ("WM/MovementTotal", value);
	}

	// ═══════════════════════════════════════════════════════════════
	// Sort Order Fields (WM/*)
	// ═══════════════════════════════════════════════════════════════

	/// <inheritdoc/>
	public override string? TitleSort {
		get => GetString ("WM/TitleSortOrder");
		set => SetString ("WM/TitleSortOrder", value);
	}

	/// <inheritdoc/>
	public override string? ArtistSort {
		get => GetString ("WM/ArtistSortOrder");
		set => SetString ("WM/ArtistSortOrder", value);
	}

	/// <inheritdoc/>
	public override string? AlbumSort {
		get => GetString ("WM/AlbumSortOrder");
		set => SetString ("WM/AlbumSortOrder", value);
	}

	/// <inheritdoc/>
	public override string? AlbumArtistSort {
		get => GetString ("WM/AlbumArtistSortOrder");
		set => SetString ("WM/AlbumArtistSortOrder", value);
	}

	/// <inheritdoc/>
	public override string? ComposerSort {
		get => GetString ("WM/ComposerSortOrder");
		set => SetString ("WM/ComposerSortOrder", value);
	}

	// ═══════════════════════════════════════════════════════════════
	// Multi-valued attributes (first value in CD/ECD, the rest in the Metadata Library)
	// ═══════════════════════════════════════════════════════════════

#pragma warning disable CA1819 // Properties should not return arrays - TagLib# API compatibility
	/// <inheritdoc/>
	/// <remarks>
	/// Every <c>Author</c> value: the Content Description field and then its Metadata Library values, the
	/// layout Windows writes for a multi-valued attribute
	/// (https://mutagen-specs.readthedocs.io/en/latest/asf/index.html, "Multiple Values").
	/// </remarks>
	public override string[] Performers {
		get => GetValues ("Author");
		set => SetValues ("Author", value, v => Artist = v);
	}

	/// <inheritdoc/>
	/// <remarks>Every <c>WM/AlbumArtist</c> value, from the Extended Content Description and the Metadata Library.</remarks>
	public override string[] AlbumArtists {
		get => GetValues ("WM/AlbumArtist");
		set => SetValues ("WM/AlbumArtist", value, v => AlbumArtist = v);
	}

	/// <inheritdoc/>
	/// <remarks>Every <c>WM/Composer</c> value, from the Extended Content Description and the Metadata Library.</remarks>
	public override string[] Composers {
		get => GetValues ("WM/Composer");
		set => SetValues ("WM/Composer", value, v => Composer = v);
	}

	/// <inheritdoc/>
	/// <remarks>Every <c>WM/Genre</c> value, from the Extended Content Description and the Metadata Library.</remarks>
	public override string[] Genres {
		get => GetValues ("WM/Genre");
		set => SetValues ("WM/Genre", value, v => Genre = v);
	}
#pragma warning restore CA1819

	// ═══════════════════════════════════════════════════════════════
	// Pictures (WM/Picture)
	// ═══════════════════════════════════════════════════════════════

	/// <inheritdoc/>
#pragma warning disable CA1819 // Properties should not return arrays - TagLib# API compatibility
	public override IPicture[] Pictures {
		get {
			var pictures = new List<IPicture> ();
			for (int i = 0; i < _descriptors.Count; i++) {
				var desc = _descriptors[i];
				if (AsfPicture.IsPictureName (desc.Name) && desc.Type == AsfAttributeType.Binary) {
					var pic = AsfPicture.Parse (desc.RawValue.Span);
					if (pic is not null)
						pictures.Add (pic);
				}
			}
			return [.. pictures];
		}
		set {
			// Remember the first existing picture's slot so edits keep picture position (#287).
			var at = _descriptors.FindIndex (d => AsfPicture.IsPictureName (d.Name));
			for (int i = _descriptors.Count - 1; i >= 0; i--) {
				if (AsfPicture.IsPictureName (_descriptors[i].Name))
					_descriptors.RemoveAt (i);
			}

			// Add new pictures
			if (value is { Length: > 0 }) {
				var added = new List<AsfDescriptor> (value.Length);
				foreach (var pic in value) {
					var asfPic = AsfPicture.FromPicture (pic);
					added.Add (AsfDescriptor.CreateBinary (AsfPicture.AttributeName, asfPic.Render ()));
				}
				_descriptors.InsertRange (at < 0 ? _descriptors.Count : at, added);
			}
		}
	}
#pragma warning restore CA1819

	// ═══════════════════════════════════════════════════════════════
	// Tag Interface Implementation
	// ═══════════════════════════════════════════════════════════════

	/// <inheritdoc/>
	public override bool IsEmpty =>
		string.IsNullOrEmpty (Title) &&
		string.IsNullOrEmpty (Artist) &&
		string.IsNullOrEmpty (Album) &&
		string.IsNullOrEmpty (Year) &&
		string.IsNullOrEmpty (Comment) &&
		string.IsNullOrEmpty (Genre) &&
		Track is null &&
		_descriptors.Count == 0;

	/// <inheritdoc/>
	/// <remarks>
	/// Also removes the file-level records of the Metadata and Metadata Library objects, which hold the extra
	/// values of multi-valued attributes. Records about one stream stay.
	/// </remarks>
	public override void Clear ()
	{
		_contentDescription = new AsfContentDescription ("", "", "", "", "");
		_descriptors.Clear ();
		DropExtraValues (null);
	}

	/// <inheritdoc/>
	public override BinaryData Render ()
	{
		// This renders just the extended content description
		// The Content Description is rendered separately when needed
		var extended = new AsfExtendedContentDescription (_descriptors);
		return extended.Render ();
	}

	/// <summary>
	/// Renders the Content Description object.
	/// </summary>
	public BinaryData RenderContentDescription () => _contentDescription.Render ();

	/// <summary>
	/// Gets the Content Description object.
	/// </summary>
	public AsfContentDescription ContentDescription => _contentDescription;

	/// <summary>
	/// Gets the Extended Content Description object.
	/// </summary>
	public AsfExtendedContentDescription ExtendedContentDescription => new (_descriptors);

	// ═══════════════════════════════════════════════════════════════
	// Custom Fields
	// ═══════════════════════════════════════════════════════════════

	// ASF spec rev. 01.20.03 §3.10 and §3.11: names and values carry 16-bit byte lengths, and
	// strings are UTF-16LE with a two-byte terminator.
	const int MaxLengthField = ushort.MaxValue;

	/// <inheritdoc/>
	public override bool SupportsCustomFields => true;

	/// <inheritdoc/>
	/// <remarks>
	/// <para>
	/// Reads every Extended Content Description attribute named <paramref name="name"/>, compared
	/// case-insensitively as the mapped properties compare them (ASF spec rev. 01.20.03 §3.11). A string
	/// attribute is its text. A WORD, DWORD, or QWORD attribute is its decimal value. BOOL and binary
	/// attributes have no text and are skipped.
	/// </para>
	/// <para>
	/// <c>Title</c>, <c>Author</c>, <c>Copyright</c>, <c>Description</c>, and <c>Rating</c> are the Content
	/// Description Object's fields (§3.10), the same ones the Windows Media Format SDK exposes under those
	/// attribute names.
	/// </para>
	/// <para>
	/// The file-level records with that name in the Metadata Object and the Metadata Library Object (§4.7 and
	/// §4.8, inside the Header Extension Object §3.4) follow, in any language. Windows writes the first value of
	/// a multi-valued attribute to the Content Description or Extended Content Description and the rest there
	/// (https://mutagen-specs.readthedocs.io/en/latest/asf/index.html, "Multiple Values").
	/// </para>
	/// </remarks>
	public override IReadOnlyList<string> GetCustomField (string name)
	{
		CustomFieldValues.ThrowIfNull (name);
		if (!IsCustomFieldName (name))
			return CustomFieldValues.None;

		var values = new List<string> ();
		// A Content Description field hides an Extended Content Description descriptor of its name, the copy ffmpeg
		// also writes, unless the field is empty.
		if (TryGetContentDescriptionField (name, out var fixedValue) && !string.IsNullOrEmpty (fixedValue)) {
			values.Add (fixedValue);
			AddExtraValues (name, values);
			return values;
		}

		foreach (var desc in _descriptors) {
			if (!string.Equals (desc.Name, name, StringComparison.OrdinalIgnoreCase))
				continue;
			var text = desc.Type switch {
				AsfAttributeType.UnicodeString => desc.StringValue,
				AsfAttributeType.Word => desc.WordValue?.ToString (CultureInfo.InvariantCulture),
				AsfAttributeType.Dword => desc.DwordValue?.ToString (CultureInfo.InvariantCulture),
				AsfAttributeType.Qword => desc.QwordValue?.ToString (CultureInfo.InvariantCulture),
				_ => null
			};
			if (!string.IsNullOrEmpty (text))
				values.Add (text!);
		}
		AddExtraValues (name, values);
		return values;
	}

	/// <inheritdoc/>
	/// <remarks>
	/// <para>
	/// Writes the first value as a Unicode string attribute in the Extended Content Description Object (ASF spec
	/// rev. 01.20.03 §3.11), at the position of the first attribute it replaces, or in the Content Description
	/// field (§3.10) for its five names. The other values become file-level records of the Metadata Library
	/// Object (§4.8), the layout Windows writes; a Header Extension Object (§3.4) is added when the file has
	/// none. Every earlier value of the name is removed from all four places.
	/// </para>
	/// <para>
	/// Returns false when the Metadata or Metadata Library Object in the file could not be parsed, because a
	/// value stored there would survive the write.
	/// </para>
	/// </remarks>
	public override bool SetCustomField (string name, params string[] values)
	{
		CustomFieldValues.ThrowIfNull (name);
		if (!IsCustomFieldName (name) || !CustomFieldValues.TryNormalize (values, out var kept))
			return false;
		foreach (var value in kept) {
			if (Utf16Length (value) > MaxLengthField)
				return false;
		}

		if (_extensionUnreadable || ExtraRecordCount () + kept.Count > ushort.MaxValue)
			return false;

		// The new library records go where the name's records were (#287): records before the first are not removed.
		var libraryAt = _library?.FindIndex (r => r.IsFileLevel && string.Equals (r.Name, name, StringComparison.OrdinalIgnoreCase)) ?? -1;
		if (TryGetContentDescriptionField (name, out _)) {
			ReplaceContentDescriptionField (name, kept.Count == 0 ? "" : kept[0]);
		} else {
			ReplaceDescriptor (name, kept.Count > 0 ? AsfDescriptor.CreateString (name, kept[0]) : null);
		}

		if (kept.Count > 1) {
			_library ??= [];
			var records = kept.Skip (1).Select (value => AsfMetadataRecord.CreateString (name, value));
			_library.InsertRange (libraryAt < 0 ? _library.Count : Math.Min (libraryAt, _library.Count), records);
			HeaderExtensionChanged = true;
		}
		return true;
	}

	/// <inheritdoc/>
	/// <remarks>
	/// Removes the name from the Content Description or Extended Content Description and its file-level
	/// records from the Metadata and Metadata Library objects. Returns false, and changes nothing, when one of
	/// those objects could not be parsed.
	/// </remarks>
	public override bool RemoveCustomField (string name)
	{
		CustomFieldValues.ThrowIfNull (name);
		if (!IsCustomFieldName (name) || _extensionUnreadable)
			return false;

		var before = _descriptors.Count;
		if (TryGetContentDescriptionField (name, out var fixedValue)) {
			var dropped = DropExtraValues (name);
			RemoveDescriptorOnly (name);
			SetContentDescriptionField (name, "");
			return !string.IsNullOrEmpty (fixedValue) || dropped || _descriptors.Count != before;
		}

		var droppedExtra = DropExtraValues (name);
		RemoveDescriptorOnly (name);
		return _descriptors.Count != before || droppedExtra;
	}

	// ═══════════════════════════════════════════════════════════════
	// Metadata Object and Metadata Library Object (Header Extension)
	// ═══════════════════════════════════════════════════════════════

	List<AsfMetadataRecord>? _metadata;
	List<AsfMetadataRecord>? _library;
	bool _extensionUnreadable;

	/// <summary>
	/// Records of the Metadata Object (§4.7), or null when the file has none or it could not be parsed.
	/// </summary>
	internal IReadOnlyList<AsfMetadataRecord>? MetadataRecords => _metadata;

	/// <summary>
	/// Records of the Metadata Library Object (§4.8), or null when the file has none or it could not be parsed.
	/// </summary>
	internal IReadOnlyList<AsfMetadataRecord>? LibraryRecords => _library;

	/// <summary>
	/// True after a write changed the records, so the Header Extension Object must be rebuilt on save.
	/// An unchanged tag keeps the object's bytes.
	/// </summary>
	internal bool HeaderExtensionChanged { get; private set; }

	/// <summary>
	/// Attaches the records read from the file's Header Extension Object.
	/// </summary>
	/// <param name="metadata">Metadata Object records, or null when absent.</param>
	/// <param name="library">Metadata Library Object records, or null when absent.</param>
	/// <param name="unreadable">True when one of the objects was present but could not be parsed.</param>
	internal void AttachHeaderExtension (List<AsfMetadataRecord>? metadata, List<AsfMetadataRecord>? library, bool unreadable)
	{
		_metadata = unreadable ? null : metadata;
		_library = unreadable ? null : library;
		_extensionUnreadable = unreadable;
		HeaderExtensionChanged = false;
	}

	int ExtraRecordCount () => (_library?.Count ?? 0);

	void AddExtraValues (string name, List<string> values)
	{
		foreach (var records in new[] { _metadata, _library }) {
			if (records is null)
				continue;
			foreach (var record in records) {
				if (!record.IsFileLevel || !string.Equals (record.Name, name, StringComparison.OrdinalIgnoreCase))
					continue;
				var text = record.Text;
				if (!string.IsNullOrEmpty (text))
					values.Add (text!);
			}
		}
	}

	/// <summary>
	/// Removes every Metadata and Metadata Library record named <c>WM/Picture</c> (<see cref="AsfPicture.IsPictureName"/>),
	/// for a skip read: the Header Extension Object is then rebuilt on render, without them.
	/// </summary>
	internal void RemoveRecordPictures ()
	{
		var removed = 0;
		foreach (var records in new[] { _metadata, _library })
			removed += records?.RemoveAll (r => AsfPicture.IsPictureName (r.Name)) ?? 0;
		if (removed > 0)
			HeaderExtensionChanged = true;
	}

	/// <summary>
	/// Removes the file-level records named <paramref name="name"/>, or every file-level record when it is null.
	/// </summary>
	bool DropExtraValues (string? name)
	{
		var removed = 0;
		foreach (var records in new[] { _metadata, _library }) {
			removed += records?.RemoveAll (r => r.IsFileLevel &&
				(name is null || string.Equals (r.Name, name, StringComparison.OrdinalIgnoreCase))) ?? 0;
		}
		if (removed > 0)
			HeaderExtensionChanged = true;
		return removed > 0;
	}

	/// <summary>
	/// Sets a Content Description field and removes the other values stored under its name, in the Extended Content
	/// Description (the copy ffmpeg writes) and the Metadata Library, so the name holds one value afterwards.
	/// </summary>
	void ReplaceContentDescriptionField (string name, string value)
	{
		DropExtraValues (name);
		RemoveDescriptorOnly (name);
		SetContentDescriptionField (name, value);
	}

	/// <summary>
	/// The mapped setter of a Content Description field: a no-op when the field already holds the value, so a
	/// write-back keeps the attribute's other values in the Metadata Library.
	/// </summary>
	void SetContentDescriptionValue (string name, string? value)
	{
		if (IsStringWriteBack (value, ContentDescriptionText (name), name))
			return;
		ReplaceContentDescriptionField (name, value ?? "");
	}

	/// <summary>
	/// <see cref="Tag.IsWriteBack(string?, string?)"/> for a mapped string attribute: the value the property read,
	/// never null, and never during a copy. "" counts as the value read only when no value of the attribute holds
	/// text, so "" over Metadata Library values is a clear.
	/// </summary>
	bool IsStringWriteBack (string? value, string? current, string name) =>
		IsWriteBack (value, current) && (value!.Length > 0 || GetCustomField (name).Count == 0);

	/// <summary>
	/// A mapped number attribute: its first non-empty DWORD or string value, from its Extended Content Description
	/// descriptors and then its file-level Metadata and Metadata Library records (ASF §4.7, §4.8), as
	/// <see cref="GetString"/> reads a string. A string must hold a number; a WORD or QWORD is not read.
	/// </summary>
	uint? GetNumber (string name)
	{
		foreach (var desc in _descriptors) {
			if (!string.Equals (desc.Name, name, StringComparison.OrdinalIgnoreCase))
				continue;
			if (desc.Type == AsfAttributeType.Dword)
				return desc.DwordValue;
			if (desc.Type == AsfAttributeType.UnicodeString && !string.IsNullOrEmpty (desc.StringValue))
				return ParseNumber (desc.StringValue);
		}
		foreach (var record in FileLevelRecords (name)) {
			if (record.Type == 3 || record.Type == 0 && !string.IsNullOrEmpty (record.Text))
				return record.Number;
		}
		return null;
	}

	static uint? ParseNumber (string? text) =>
		uint.TryParse (text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : null;

	/// <summary>
	/// A mapped BOOL attribute: its first BOOL value, from the Extended Content Description and then the file-level
	/// Metadata and Metadata Library records. Null when it stores no BOOL.
	/// </summary>
	bool? FirstBool (string name)
	{
		foreach (var desc in _descriptors) {
			if (desc.Type == AsfAttributeType.Bool && desc.BoolValue is { } value &&
				string.Equals (desc.Name, name, StringComparison.OrdinalIgnoreCase))
				return value;
		}
		foreach (var record in FileLevelRecords (name)) {
			if (record.Bool is { } value)
				return value;
		}
		return null;
	}

	/// <summary>True when every value of the attribute, in any object, is a BOOL false, or none is stored.</summary>
	bool OnlyFalseIsStored (string name)
	{
		foreach (var desc in _descriptors) {
			if (string.Equals (desc.Name, name, StringComparison.OrdinalIgnoreCase) && desc.BoolValue != false)
				return false;
		}
		foreach (var record in FileLevelRecords (name)) {
			if (record.Bool != false)
				return false;
		}
		return true;
	}

	/// <summary>The file-level Metadata and then Metadata Library records of an attribute, in file order.</summary>
	IEnumerable<AsfMetadataRecord> FileLevelRecords (string name)
	{
		foreach (var records in new[] { _metadata, _library }) {
			if (records is null)
				continue;
			foreach (var record in records) {
				if (record.IsFileLevel && string.Equals (record.Name, name, StringComparison.OrdinalIgnoreCase))
					yield return record;
			}
		}
	}

	/// <summary>
	/// Writes a mapped number attribute as a DWORD. Writing back the number the property read is a no-op
	/// (<see cref="Tag.IsWriteBack(uint?, uint?)"/>); null always clears whatever is stored.
	/// </summary>
	void SetNumber (string name, uint? value)
	{
		if (IsWriteBack (value, GetNumber (name)))
			return;
		if (value.HasValue)
			SetDword (name, value.Value);
		else
			RemoveDescriptor (name);
	}

	/// <summary>
	/// The array view of a multi-valued attribute: the Content Description or Extended Content Description value
	/// followed by its Metadata Library values, the same values <see cref="GetCustomField"/> reads.
	/// </summary>
	string[] GetValues (string name) => [.. GetCustomField (name)];

	/// <summary>
	/// Writes a multi-valued attribute: the first value where Windows keeps it and the others in the Metadata
	/// Library. Writing the values the array already reads is a no-op. When the values cannot be stored that way
	/// (an unreadable Header Extension, or a value too long), only the first value is written, as before.
	/// </summary>
	void SetValues (string name, string[]? values, Action<string?> setFirst)
	{
		var incoming = new List<string> ();
		foreach (var v in values ?? []) {
			if (!string.IsNullOrEmpty (v))
				incoming.Add (v);
		}
		if (!IsCopying && GetCustomField (name).SequenceEqual (incoming, StringComparer.Ordinal))
			return;
		if (!SetCustomField (name, [.. incoming]))
			setFirst (FirstNonEmpty (values));
	}

	/// <summary>
	/// A name that fits its 16-bit length field and is not <c>WM/Picture</c>, which <see cref="Pictures"/> owns.
	/// </summary>
	static bool IsCustomFieldName (string name) =>
		CustomFieldValues.IsUsableName (name) &&
		Utf16Length (name) <= MaxLengthField &&
		!string.Equals (name, AsfPicture.AttributeName, StringComparison.OrdinalIgnoreCase);

	/// <summary>
	/// Bytes of UTF-16LE text plus its two-byte terminator.
	/// </summary>
	static long Utf16Length (string text) => ((long)text.Length + 1) * 2;

	bool TryGetContentDescriptionField (string name, out string value)
	{
		if (string.Equals (name, "Title", StringComparison.OrdinalIgnoreCase))
			value = _contentDescription.Title;
		else if (string.Equals (name, "Author", StringComparison.OrdinalIgnoreCase))
			value = _contentDescription.Author;
		else if (string.Equals (name, "Copyright", StringComparison.OrdinalIgnoreCase))
			value = _contentDescription.Copyright;
		else if (string.Equals (name, "Description", StringComparison.OrdinalIgnoreCase))
			value = _contentDescription.Description;
		else if (string.Equals (name, "Rating", StringComparison.OrdinalIgnoreCase))
			value = _contentDescription.Rating;
		else {
			value = "";
			return false;
		}
		return true;
	}

	void SetContentDescriptionField (string name, string value)
	{
		var cd = _contentDescription;
		_contentDescription = name.ToUpperInvariant () switch {
			"TITLE" => new AsfContentDescription (value, cd.Author, cd.Copyright, cd.Description, cd.Rating),
			"AUTHOR" => new AsfContentDescription (cd.Title, value, cd.Copyright, cd.Description, cd.Rating),
			"COPYRIGHT" => new AsfContentDescription (cd.Title, cd.Author, value, cd.Description, cd.Rating),
			"DESCRIPTION" => new AsfContentDescription (cd.Title, cd.Author, cd.Copyright, value, cd.Rating),
			_ => new AsfContentDescription (cd.Title, cd.Author, cd.Copyright, cd.Description, value)
		};
	}

	// ═══════════════════════════════════════════════════════════════
	// Helper Methods
	// ═══════════════════════════════════════════════════════════════

	/// <summary>
	/// The value a mapped string property reads: the first non-empty string value of the attribute, from its
	/// Extended Content Description descriptors and then its file-level Metadata and Metadata Library records,
	/// as the ID3v2, APE, and Vorbis Comment getters read the first non-empty value. "" when every string
	/// value is empty, and null when the attribute holds no string.
	/// </summary>
	string? GetString (string name)
	{
		string? empty = null;
		foreach (var desc in _descriptors) {
			if (desc.Type != AsfAttributeType.UnicodeString ||
				!string.Equals (desc.Name, name, StringComparison.OrdinalIgnoreCase))
				continue;
			var text = desc.StringValue;
			if (!string.IsNullOrEmpty (text))
				return text;
			empty ??= text;
		}
		return FirstLibraryText (name) ?? empty;
	}

	/// <summary>
	/// A Content Description field as its property reads it: the field, or when it is empty, the first non-empty
	/// string value of that name in the Extended Content Description and then the Metadata or Metadata Library
	/// Object (<see cref="GetString"/>).
	/// </summary>
	// An empty field reads as null, as an absent field does in every format (#211).
	string? ContentDescriptionText (string name)
	{
		TryGetContentDescriptionField (name, out var value);
		var text = string.IsNullOrEmpty (value) ? GetString (name) ?? value : value;
		return string.IsNullOrEmpty (text) ? null : text;
	}

	string? FirstLibraryText (string name)
	{
		foreach (var record in FileLevelRecords (name)) {
			if (record.Type == 0 && record.Text is { Length: > 0 } text)
				return text;
		}
		return null;
	}

	void ReplaceDescriptor (string name, AsfDescriptor? replacement)
	{
		var at = _descriptors.FindIndex (d => string.Equals (d.Name, name, StringComparison.OrdinalIgnoreCase));
		RemoveDescriptor (name);
		if (replacement is not null)
			_descriptors.Insert (at < 0 ? _descriptors.Count : at, replacement);
	}

	/// <summary>
	/// Writes a mapped string attribute. Writing back the value the property read is a no-op, so the attribute's
	/// other values, in the Extended Content Description or the Metadata Library, stay; null always clears.
	/// </summary>
	void SetString (string name, string? value)
	{
		if (IsStringWriteBack (value, GetString (name), name))
			return;
		ReplaceDescriptor (name, string.IsNullOrEmpty (value) ? null : AsfDescriptor.CreateString (name, value!));
	}

	/// <summary>
	/// A string attribute under the name MusicBrainz Picard uses, else the name this library wrote before 0.8.0 (#364).
	/// </summary>
	string? GetPicardString (string name, string legacyName)
	{
		var text = GetString (name);
		return string.IsNullOrEmpty (text) ? GetString (legacyName) ?? text : text;
	}

	/// <summary>
	/// Writes a string attribute under Picard's name, in the place of the first descriptor of that name, else of the
	/// legacy name, and removes every value of both names (#364). Writing back the value read is a no-op, as in
	/// <see cref="SetString"/>.
	/// </summary>
	void SetPicardString (string name, string legacyName, string? value)
	{
		if (IsStringWriteBack (value, GetPicardString (name, legacyName), name) && (value!.Length > 0 || GetCustomField (legacyName).Count == 0))
			return;
		var at = _descriptors.FindIndex (d => string.Equals (d.Name, name, StringComparison.OrdinalIgnoreCase));
		if (at < 0)
			at = _descriptors.FindIndex (d => string.Equals (d.Name, legacyName, StringComparison.OrdinalIgnoreCase));
		var before = 0;
		for (var i = 0; i < at; i++) {
			if (IsEither (_descriptors[i].Name))
				before++;
		}
		RemoveDescriptor (name);
		RemoveDescriptor (legacyName);
		if (!string.IsNullOrEmpty (value))
			_descriptors.Insert (at < 0 ? _descriptors.Count : at - before, AsfDescriptor.CreateString (name, value!));

		bool IsEither (string descriptorName) =>
			string.Equals (descriptorName, name, StringComparison.OrdinalIgnoreCase) ||
			string.Equals (descriptorName, legacyName, StringComparison.OrdinalIgnoreCase);
	}

	void SetDword (string name, uint value) =>
		ReplaceDescriptor (name, AsfDescriptor.CreateDword (name, value));

	void SetBool (string name, bool value) =>
		ReplaceDescriptor (name, AsfDescriptor.CreateBool (name, value));

	/// <summary>
	/// Removes every value of an attribute: its Extended Content Description descriptors and its file-level
	/// Metadata and Metadata Library records. Every mapped setter goes through here.
	/// </summary>
	void RemoveDescriptor (string name)
	{
		DropExtraValues (name);
		RemoveDescriptorOnly (name);
	}

	void RemoveDescriptorOnly (string name)
	{
		for (int i = _descriptors.Count - 1; i >= 0; i--) {
			if (string.Equals (_descriptors[i].Name, name, StringComparison.OrdinalIgnoreCase))
				_descriptors.RemoveAt (i);
		}
	}

	(uint? disc, uint? count) ParsePartOfSet ()
	{
		var value = GetString ("WM/PartOfSet");
		if (string.IsNullOrEmpty (value))
			return (null, null);

		var parts = value!.Split ('/');
		uint? disc = null;
		uint? count = null;

		if (parts.Length >= 1 && uint.TryParse (parts[0].Trim (), NumberStyles.Integer, CultureInfo.InvariantCulture, out var d))
			disc = d;
		if (parts.Length >= 2 && uint.TryParse (parts[1].Trim (), NumberStyles.Integer, CultureInfo.InvariantCulture, out var c))
			count = c;

		return (disc, count);
	}

	void SetPartOfSet (uint? disc, uint? count)
	{
		if (!disc.HasValue && !count.HasValue) {
			RemoveDescriptor ("WM/PartOfSet");
			return;
		}

		string value;
		if (count.HasValue)
			value = $"{disc?.ToString (CultureInfo.InvariantCulture) ?? ""}/{count.Value}";
		else
			value = disc?.ToString (CultureInfo.InvariantCulture) ?? "";

		SetString ("WM/PartOfSet", value);
	}
}
