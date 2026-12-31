// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using TagLibSharp2.Core;

#pragma warning disable CA1307 // Specify StringComparison for clarity - IndexOf with char doesn't need it

namespace TagLibSharp2.Ape;

/// <summary>
/// Represents the result of parsing an APE tag.
/// </summary>
public readonly struct ApeTagParseResult : IEquatable<ApeTagParseResult>
{
	/// <summary>
	/// Gets the parsed APE tag, or null if parsing failed.
	/// </summary>
	public ApeTag? Tag { get; }

	/// <summary>
	/// Gets the error message if parsing failed, or null if successful.
	/// </summary>
	public string? Error { get; }

	/// <summary>
	/// Gets a value indicating whether parsing was successful.
	/// </summary>
	public bool IsSuccess => Tag is not null && Error is null;

	private ApeTagParseResult (ApeTag? tag, string? error)
	{
		Tag = tag;
		Error = error;
	}

	/// <summary>
	/// Creates a successful parse result.
	/// </summary>
	/// <param name="tag">The parsed APE tag.</param>
	/// <returns>A successful result containing the tag.</returns>
	public static ApeTagParseResult Success (ApeTag tag) => new (tag, null);

	/// <summary>
	/// Creates a failed parse result.
	/// </summary>
	/// <param name="error">The error message describing the failure.</param>
	/// <returns>A failed result containing the error.</returns>
	public static ApeTagParseResult Failure (string error) => new (null, error);

	/// <inheritdoc/>
	public bool Equals (ApeTagParseResult other) =>
		Equals (Tag, other.Tag) && Error == other.Error;

	/// <inheritdoc/>
	public override bool Equals (object? obj) =>
		obj is ApeTagParseResult other && Equals (other);

	/// <inheritdoc/>
	public override int GetHashCode () => HashCode.Combine (Tag, Error);

	/// <summary>
	/// Determines whether two results are equal.
	/// </summary>
	public static bool operator == (ApeTagParseResult left, ApeTagParseResult right) =>
		left.Equals (right);

	/// <summary>
	/// Determines whether two results are not equal.
	/// </summary>
	public static bool operator != (ApeTagParseResult left, ApeTagParseResult right) =>
		!left.Equals (right);
}

/// <summary>
/// APE Tag v2 implementation.
/// </summary>
public sealed class ApeTag : Tag
{
	// The items in the order a save writes them: as read, a replaced item in its place, a new one last (#238).
	private readonly OrderedMap<ApeTagItem> _items;

	// Whether the tag was read with a header; null for a tag created here. The header is optional at the end of a
	// file (APEv2: "must have at least a footer"), so a save writes the tag back the way it was read. A file save
	// writes a tag created here with one (HeaderForSave, #239).
	private readonly bool? _readWithHeader;

	/// <summary>
	/// Standard APE key names (Title-case per spec).
	/// </summary>
	private static class Keys
	{
		public const string Title = "Title";
		public const string Artist = "Artist";
		public const string Album = "Album";
		public const string AlbumArtist = "Album Artist";
		public const string AlbumArtistAlias = "ALBUMARTIST";
		public const string Year = "Year";
		public const string Date = "Date"; // Alternative to Year
		public const string Comment = "Comment";
		public const string Genre = "Genre";
		public const string Track = "Track";
		public const string Disc = "Disc";
		public const string Composer = "Composer";
		public const string Conductor = "Conductor";
		public const string Copyright = "Copyright";
		public const string Subtitle = "Subtitle";
		public const string Publisher = "Publisher";
		public const string Isrc = "ISRC";
		public const string Barcode = "Barcode";
		public const string CatalogNumber = "CatalogNumber";
		// The APE key table's names for the two above (https://wiki.hydrogenaud.io/index.php?title=APE_key, #383).
		public const string KeyTableBarcode = "EAN/UPC";
		public const string KeyTableCatalogNumber = "Catalog";
		public const string Language = "Language";
		public const string CoverArtFront = "Cover Art (Front)";
		public const string CoverArtBack = "Cover Art (Back)";
		public const string ReplayGainTrackGain = "REPLAYGAIN_TRACK_GAIN";
		public const string ReplayGainTrackPeak = "REPLAYGAIN_TRACK_PEAK";
		public const string ReplayGainAlbumGain = "REPLAYGAIN_ALBUM_GAIN";
		public const string ReplayGainAlbumPeak = "REPLAYGAIN_ALBUM_PEAK";
		public const string MusicBrainzTrackId = "MUSICBRAINZ_TRACKID";
		public const string MusicBrainzAlbumId = "MUSICBRAINZ_ALBUMID";
		public const string MusicBrainzArtistId = "MUSICBRAINZ_ARTISTID";
		public const string MusicBrainzAlbumArtistId = "MUSICBRAINZ_ALBUMARTISTID";
		public const string MusicBrainzReleaseGroupId = "MUSICBRAINZ_RELEASEGROUPID";
		public const string MusicBrainzWorkId = "MUSICBRAINZ_WORKID";
		public const string MusicBrainzDiscId = "MUSICBRAINZ_DISCID";
		public const string Bpm = "BPM";
		public const string Compilation = "Compilation";
		public const string OriginalDate = "OriginalDate";
		public const string Work = "WORK";
		public const string Movement = "MOVEMENT";
		public const string MovementNumber = "MOVEMENTNUMBER";
		public const string MovementName = "MOVEMENTNAME";
		public const string MovementTotal = "MOVEMENTTOTAL";
		public const string Grouping = "Grouping";
		public const string Remixer = "MixArtist";
		public const string InitialKey = "Key";
		public const string Mood = "Mood";
		public const string MediaType = "Media";
		public const string EncodedBy = "EncodedBy";
		public const string EncoderSettings = "EncoderSettings";
		public const string Description = "Description";
		public const string DateTagged = "DateTagged";
		public const string AmazonId = "ASIN";
		// The key this library wrote the recording ID under before 0.8.0 (#364).
		public const string LegacyMusicBrainzRecordingId = "MUSICBRAINZ_RECORDINGID";
		public const string MusicBrainzReleaseStatus = "MUSICBRAINZ_ALBUMSTATUS";
		public const string MusicBrainzReleaseType = "MUSICBRAINZ_ALBUMTYPE";
		public const string MusicBrainzReleaseCountry = "RELEASECOUNTRY";
		public const string AcoustIdId = "ACOUSTID_ID";
		public const string AcoustIdFingerprint = "ACOUSTID_FINGERPRINT";
		public const string PodcastFeedUrl = "PODCASTFEEDURL";
	}

	/// <summary>
	/// Creates a new empty APE tag.
	/// </summary>
	public ApeTag ()
	{
		_items = new OrderedMap<ApeTagItem> (StringComparer.OrdinalIgnoreCase);
	}

	/// <summary>
	/// Creates an APE tag with the specified items, read with or without a header.
	/// </summary>
	private ApeTag (OrderedMap<ApeTagItem> items, bool readWithHeader)
	{
		_items = items;
		_readWithHeader = readWithHeader;
	}

	/// <inheritdoc/>
	public override TagTypes TagType => TagTypes.Ape;

	/// <summary>
	/// Gets the number of items in the tag.
	/// </summary>
	public int ItemCount => _items.Count;

	/// <inheritdoc/>
	internal override bool StoresNothing => _items.Count == 0;

	/// <inheritdoc/>
	public override string? Title {
		get => GetValue (Keys.Title);
		set => SetOrRemoveProperty (Keys.Title, value, Title);
	}

	/// <inheritdoc/>
	/// <remarks>
	/// The first performer. Other names stay on <see cref="Performers"/>; a comma does not join them.
	/// </remarks>
	public override string? Artist {
		get => ReadFirstName (Keys.Artist);
		set => SetOrRemoveProperty (Keys.Artist, value, Artist);
	}

	/// <inheritdoc/>
	/// <remarks>
	/// Names share one item. A NUL separates them, and a single name has no extra NUL.
	/// </remarks>
#pragma warning disable CA1819 // Properties should not return arrays - TagLib# API compatibility
	public override string[] Performers {
		get => GetTextList (Keys.Artist);
		set => SetTextList (Keys.Artist, value);
	}
#pragma warning restore CA1819

	/// <inheritdoc/>
	public override string? Album {
		get => GetValue (Keys.Album);
		set => SetOrRemoveProperty (Keys.Album, value, Album);
	}

	/// <summary>
	/// Gets or sets the album artist.
	/// </summary>
	/// <remarks>
	/// The first album artist. A text name on "Album Artist" wins, then a text name on
	/// "ALBUMARTIST". A locator is used only when neither item has text.
	/// Setting or clearing removes both items and stores the name in "Album Artist".
	/// </remarks>
	public override string? AlbumArtist {
		get => ReadFirstName (Keys.AlbumArtist, Keys.AlbumArtistAlias);
		set => SetOrRemoveProperty (Keys.AlbumArtist, value, AlbumArtist, Keys.AlbumArtistAlias);
	}

	/// <inheritdoc/>
	/// <remarks>
	/// Names share one "Album Artist" item, separated by NUL. A single name has no extra NUL.
	/// Reading also accepts "ALBUMARTIST". Setting or clearing removes both items.
	/// </remarks>
#pragma warning disable CA1819 // Properties should not return arrays - TagLib# API compatibility
	public override string[] AlbumArtists {
		get {
			var values = GetTextList (Keys.AlbumArtist);
			return values.Length > 0 ? values : GetTextList (Keys.AlbumArtistAlias);
		}
		set => SetTextList (Keys.AlbumArtist, value, Keys.AlbumArtistAlias);
	}
#pragma warning restore CA1819

	/// <inheritdoc/>
	/// <remarks>
	/// Reads "Year", then "Date" when "Year" is missing or empty. Writing back the value already read changes nothing.
	/// A new value is written to "Year" and to an existing "Date". Clearing removes both.
	/// </remarks>
	public override string? Year {
		get {
			var year = GetValue (Keys.Year);
			if (!string.IsNullOrEmpty (year))
				return year;
			var date = GetValue (Keys.Date);
			return string.IsNullOrEmpty (date) ? year ?? date : date;
		}
		set {
			// The value read changes nothing, in a copy too: Date is its own item and keeps its full date.
			if (IsValueRead (value, Year))
				return;

			if (string.IsNullOrEmpty (value)) {
				_items.Remove (Keys.Year);
				_items.Remove (Keys.Date);
				return;
			}

			SetValue (Keys.Year, value!);
			if (_items.ContainsKey (Keys.Date))
				SetValue (Keys.Date, value!);
		}
	}

	/// <inheritdoc/>
	public override string? Comment {
		get => GetValue (Keys.Comment);
		set => SetOrRemoveProperty (Keys.Comment, value, Comment);
	}

	/// <inheritdoc/>
	/// <remarks>
	/// The first genre. Other names stay on <see cref="Genres"/>; a comma does not join them.
	/// </remarks>
	public override string? Genre {
		get => ReadFirstName (Keys.Genre);
		set => SetOrRemoveProperty (Keys.Genre, value, Genre);
	}

	/// <inheritdoc/>
	/// <remarks>
	/// Names share one item. A NUL separates them, and a single name has no extra NUL.
	/// </remarks>
#pragma warning disable CA1819 // Properties should not return arrays - TagLib# API compatibility
	public override string[] Genres {
		get => GetTextList (Keys.Genre);
		set => SetTextList (Keys.Genre, value);
	}
#pragma warning restore CA1819

	/// <inheritdoc/>
	/// <remarks>
	/// The "Track" item holds "number/total" (MusicBrainz Picard's tag mapping names it for both). The number and the
	/// total are each read by itself, from the first value of the item, and a total with no number is written "/total".
	/// Setting one part writes only its bytes; null removes its text. The whole rule is the table at
	/// <c>NumberAndTotal</c> in this file.
	/// </remarks>
	public override uint? Track {
		get => ReadPart (Keys.Track, total: false);
		set => SetPart (Keys.Track, total: false, value);
	}

	/// <summary>
	/// Gets or sets the total number of tracks, the part of the "Track" item after the slash.
	/// </summary>
	public override uint? TotalTracks {
		get => ReadPart (Keys.Track, total: true);
		set => SetPart (Keys.Track, total: true, value);
	}

	/// <summary>
	/// Gets or sets the disc number.
	/// </summary>
	/// <remarks>The "Disc" item, as "Track" holds the track number and total.</remarks>
	public uint? Disc {
		get => ReadPart (Keys.Disc, total: false);
		set => SetPart (Keys.Disc, total: false, value);
	}

	/// <inheritdoc/>
	public override uint? DiscNumber {
		get => Disc;
		set => Disc = value;
	}

	/// <summary>
	/// Gets or sets the total number of discs, the part of the "Disc" item after the slash.
	/// </summary>
	public override uint? TotalDiscs {
		get => ReadPart (Keys.Disc, total: true);
		set => SetPart (Keys.Disc, total: true, value);
	}

	/// <summary>
	/// The bytes of a "number/total" item ("Track", "Disc"): the value that is read, split at its first '/'.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The value read is the first that is not empty, of a text or external locator item, whose values a zero byte
	/// separates, as <see cref="GetCustomField"/> reads them. Only that value is searched for the '/', so one in a later
	/// value is never the separator. '/' is never part of a longer UTF-8 character, so the parts are found in the bytes,
	/// and a part that is no UTF-8 is kept as it is. A binary item, an empty one and no item have no value: both parts are
	/// empty. A part reads as a number when its text, as UTF-8, is one to <see cref="uint.TryParse(string, NumberStyles, IFormatProvider, out uint)"/>
	/// with <see cref="NumberStyles.Integer"/> and the invariant culture ("03", " 3" and "+3" are 3); any other text, and
	/// no text, reads as null.
	/// </para>
	/// <para>The rule for a text item, by its first value ("same": no byte of the item changes; "gone": the item is removed):</para>
	/// <code>
	/// first value | number | total | number = 7 | total = 13 | number = null | total = null
	/// (no item)   | null   | null  | 7          | /13        | same          | same
	/// 3           | 3      | null  | 7          | 3/13       | gone          | same
	/// 3/12        | 3      | 12    | 7/12       | 3/13       | /12           | 3
	/// /12         | null   | 12    | 7/12       | /13        | same          | gone
	/// 3/          | 3      | null  | 7/         | 3/13       | gone          | same
	/// /           | null   | null  | 7/         | /13        | same          | same
	/// A/12        | null   | 12    | 7/12       | A/13       | /12           | A
	/// 3/B         | 3      | null  | 7/B        | 3/13       | /B            | 3
	/// 3/12/9      | 3      | null  | 7/12/9     | 3/13       | /12/9         | 3
	/// </code>
	/// <list type="bullet">
	/// <item>A part set to a number has its bytes replaced by the digits of the number. Every other byte of the item
	/// stays: the other part, whatever it holds, the empty values in front of the value read, and the values behind
	/// it.</item>
	/// <item>A part set to the number it reads changes nothing ("03" stays "03"), except in a <see cref="Tag.CopyTo"/>,
	/// which writes the digits.</item>
	/// <item>Null removes the text of its part, a number or not, and leaves the other part. Null for a part with no text
	/// changes nothing. So a part that reads as null because its text is no number is removed when the null read is
	/// written back, as it is by any null.</item>
	/// <item>The separator is written when the total has text. It also stays when the number is set and the value had
	/// one ("3/" becomes "7/").</item>
	/// <item>The item is removed, with the values behind the one read, when an operation leaves both parts of that value
	/// without text: the next value would otherwise be read in its place.</item>
	/// <item>An external locator item is read as a text item is, and what changes nothing in a text item changes nothing
	/// in it. Any other operation replaces it with a text item that holds the part set and, of the locator, only the
	/// other part and only when that part reads as a number: none of the rest of its value, and none of its other
	/// values. When that leaves no part with text, the item is removed.</item>
	/// <item>A binary item, or one of the reserved type, has no parts. Null for either part removes it, and a number set
	/// replaces it with a text item of that part alone.</item>
	/// <item>The item written is a text item under this library's key ("Track", "Disc"), with no read-only flag.</item>
	/// </list>
	/// </remarks>
	readonly ref struct NumberAndTotal
	{
		readonly ReadOnlySpan<byte> _item;
		readonly int _start;
		readonly int _end;

		public NumberAndTotal (ApeTagItem? item)
		{
			_item = item is { ItemType: ApeItemType.Text or ApeItemType.ExternalLocator } ? item.RawValue : [];
			_start = 0;
			while (_start < _item.Length && _item[_start] == 0)
				_start++;
			if (_start == _item.Length) {
				_item = [];
				_start = 0;
			}

			var length = _item[_start..].IndexOf ((byte)0);
			_end = length < 0 ? _item.Length : _start + length;
			var slash = _item[_start.._end].IndexOf ((byte)'/');
			HasSeparator = slash >= 0;
			Number = HasSeparator ? _item.Slice (_start, slash) : _item[_start.._end];
			Total = HasSeparator ? _item[(_start + slash + 1).._end] : [];
		}

		/// <summary>The bytes in front of the separator, or the value when it has none.</summary>
		public ReadOnlySpan<byte> Number { get; }

		/// <summary>The bytes behind the separator.</summary>
		public ReadOnlySpan<byte> Total { get; }

		public bool HasSeparator { get; }

		/// <summary>The values in front of the one read, all empty, and the zero byte behind each.</summary>
		public ReadOnlySpan<byte> Before => _item[.._start];

		/// <summary>The values behind the one read, and the zero byte in front of each.</summary>
		public ReadOnlySpan<byte> After => _item[_end..];
	}

	NumberAndTotal PartsOf (string key) => new (_items.TryGetValue (key, out var item) ? item : null);

	uint? ReadPart (string key, bool total)
	{
		var parts = PartsOf (key);
		return ParseNumber (total ? parts.Total : parts.Number);
	}

	// Writes one part of a "number/total" item by the rule at NumberAndTotal.
	void SetPart (string key, bool total, uint? value)
	{
		_items.TryGetValue (key, out var item);
		var parts = new NumberAndTotal (item);
		var own = total ? parts.Total : parts.Number;
		var other = total ? parts.Number : parts.Total;
		var isLocator = item is { ItemType: ApeItemType.ExternalLocator };
		if (value is null) {
			// A binary item has no text to clear a part of: null removes it.
			if (item is not null && item.ItemType is not (ApeItemType.Text or ApeItemType.ExternalLocator)) {
				_items.Remove (key);
				return;
			}

			if (own.IsEmpty)
				return;
		} else if (IsWriteBack (value, ParseNumber (own))) {
			return;
		}

		// The text that replaces a locator carries only the other part, and only when it is a number: the rest is a URL.
		if (isLocator && ParseNumber (other) is null)
			other = [];
		ReadOnlySpan<byte> part = value is null ? [] : Encoding.ASCII.GetBytes (value.Value.ToString (CultureInfo.InvariantCulture));
		var number = total ? other : part;
		var rest = total ? part : other;
		// Nothing left of the value read: the item goes, as the value behind it would be read in its place.
		if (number.IsEmpty && rest.IsEmpty) {
			_items.Remove (key);
			return;
		}

		// A total has a separator in front of it. One with no total behind it stays when only the number is set.
		var separator = !rest.IsEmpty || (!total && !isLocator && parts.HasSeparator);
		byte[] bytes = [
			.. isLocator ? [] : parts.Before,
			.. number,
			.. separator ? "/"u8 : [],
			.. rest,
			.. isLocator ? [] : parts.After,
		];
		_items.Set (key, ApeTagItem.CreateText (key, bytes));
	}

	/// <inheritdoc/>
	public override string? DiscSubtitle {
		get => GetValue ("DiscSubtitle");
		set => SetOrRemoveProperty ("DiscSubtitle", value, DiscSubtitle);
	}

	/// <inheritdoc/>
	/// <remarks>
	/// The first composer. Other names stay on <see cref="Composers"/>; a comma does not join them.
	/// </remarks>
	public override string? Composer {
		get => ReadFirstName (Keys.Composer);
		set => SetOrRemoveProperty (Keys.Composer, value, Composer);
	}

	/// <inheritdoc/>
	/// <remarks>
	/// Names share one item. A NUL separates them, and a single name has no extra NUL.
	/// </remarks>
#pragma warning disable CA1819 // Properties should not return arrays - TagLib# API compatibility
	public override string[] Composers {
		get => GetTextList (Keys.Composer);
		set => SetTextList (Keys.Composer, value);
	}
#pragma warning restore CA1819

	/// <inheritdoc/>
	public override string? Conductor {
		get => GetValue (Keys.Conductor);
		set => SetOrRemoveProperty (Keys.Conductor, value, Conductor);
	}

	/// <inheritdoc/>
	public override string? Copyright {
		get => GetValue (Keys.Copyright);
		set => SetOrRemoveProperty (Keys.Copyright, value, Copyright);
	}

	/// <inheritdoc/>
	/// <remarks>The same item as <see cref="MusicBrainzRecordingId"/>, "MUSICBRAINZ_TRACKID" (#364).</remarks>
	public override string? MusicBrainzTrackId {
		get => MusicBrainzRecordingId;
		set => MusicBrainzRecordingId = value;
	}

	/// <inheritdoc/>
	public override string? MusicBrainzReleaseId {
		get => GetValue (Keys.MusicBrainzAlbumId);
		set => SetOrRemoveProperty (Keys.MusicBrainzAlbumId, value, MusicBrainzReleaseId);
	}

	/// <inheritdoc/>
	public override string? MusicBrainzArtistId {
		get => GetValue (Keys.MusicBrainzArtistId);
		set => SetOrRemoveProperty (Keys.MusicBrainzArtistId, value, MusicBrainzArtistId);
	}

	/// <inheritdoc/>
	public override string? MusicBrainzAlbumArtistId {
		get => GetValue (Keys.MusicBrainzAlbumArtistId);
		set => SetOrRemoveProperty (Keys.MusicBrainzAlbumArtistId, value, MusicBrainzAlbumArtistId);
	}

	/// <inheritdoc/>
	public override string? MusicBrainzReleaseGroupId {
		get => GetValue (Keys.MusicBrainzReleaseGroupId);
		set => SetOrRemoveProperty (Keys.MusicBrainzReleaseGroupId, value, MusicBrainzReleaseGroupId);
	}

	/// <inheritdoc/>
	public override string? MusicBrainzWorkId {
		get => GetValue (Keys.MusicBrainzWorkId);
		set => SetOrRemoveProperty (Keys.MusicBrainzWorkId, value, MusicBrainzWorkId);
	}

	/// <inheritdoc/>
	public override string? MusicBrainzDiscId {
		get => GetValue (Keys.MusicBrainzDiscId);
		set => SetOrRemoveProperty (Keys.MusicBrainzDiscId, value, MusicBrainzDiscId);
	}

	/// <inheritdoc/>
	public override string? ReplayGainTrackGain {
		get => GetValue (Keys.ReplayGainTrackGain);
		set => SetOrRemoveProperty (Keys.ReplayGainTrackGain, value, ReplayGainTrackGain);
	}

	/// <inheritdoc/>
	public override string? ReplayGainTrackPeak {
		get => GetValue (Keys.ReplayGainTrackPeak);
		set => SetOrRemoveProperty (Keys.ReplayGainTrackPeak, value, ReplayGainTrackPeak);
	}

	/// <inheritdoc/>
	public override string? ReplayGainAlbumGain {
		get => GetValue (Keys.ReplayGainAlbumGain);
		set => SetOrRemoveProperty (Keys.ReplayGainAlbumGain, value, ReplayGainAlbumGain);
	}

	/// <inheritdoc/>
	public override string? ReplayGainAlbumPeak {
		get => GetValue (Keys.ReplayGainAlbumPeak);
		set => SetOrRemoveProperty (Keys.ReplayGainAlbumPeak, value, ReplayGainAlbumPeak);
	}

	/// <inheritdoc/>
	public override string? R128TrackGain {
		get => GetValue ("R128_TRACK_GAIN");
		set => SetOrRemoveProperty ("R128_TRACK_GAIN", value, R128TrackGain);
	}

	/// <inheritdoc/>
	public override string? R128AlbumGain {
		get => GetValue ("R128_ALBUM_GAIN");
		set => SetOrRemoveProperty ("R128_ALBUM_GAIN", value, R128AlbumGain);
	}

	/// <inheritdoc/>
	public override string? Subtitle {
		get => GetValue (Keys.Subtitle);
		set => SetOrRemoveProperty (Keys.Subtitle, value, Subtitle);
	}

	/// <inheritdoc/>
	public override string? Publisher {
		get => GetValue (Keys.Publisher);
		set => SetOrRemoveProperty (Keys.Publisher, value, Publisher);
	}

	/// <inheritdoc/>
	public override string? Isrc {
		get => GetValue (Keys.Isrc);
		set => SetOrRemoveProperty (Keys.Isrc, value, Isrc);
	}

	/// <inheritdoc/>
	/// <remarks>
	/// "Barcode", the name MusicBrainz Picard writes (Picard documentation, "Tag Mapping"). An "EAN/UPC", the APE key
	/// table's name (https://wiki.hydrogenaud.io/index.php?title=APE_key), is read when there is none or it is empty,
	/// and is replaced on a set (#383).
	/// </remarks>
	public override string? Barcode {
		get {
			var value = GetValue (Keys.Barcode);
			return string.IsNullOrEmpty (value) ? GetValue (Keys.KeyTableBarcode) ?? value : value;
		}
		set => SetOrRemoveProperty (Keys.Barcode, value, Barcode, Keys.KeyTableBarcode);
	}

	/// <inheritdoc/>
	/// <remarks>
	/// "CatalogNumber", the name MusicBrainz Picard writes (Picard documentation, "Tag Mapping"). A "Catalog", the APE
	/// key table's name (https://wiki.hydrogenaud.io/index.php?title=APE_key), is read when there is none or it is
	/// empty, and is replaced on a set (#383).
	/// </remarks>
	public override string? CatalogNumber {
		get {
			var value = GetValue (Keys.CatalogNumber);
			return string.IsNullOrEmpty (value) ? GetValue (Keys.KeyTableCatalogNumber) ?? value : value;
		}
		set => SetOrRemoveProperty (Keys.CatalogNumber, value, CatalogNumber, Keys.KeyTableCatalogNumber);
	}

	/// <inheritdoc/>
	public override string? Language {
		get => GetValue (Keys.Language);
		set => SetOrRemoveProperty (Keys.Language, value, Language);
	}

	/// <inheritdoc/>
	public override string? Lyrics {
		get => GetValue ("Lyrics");
		set => SetOrRemoveProperty ("Lyrics", value, Lyrics);
	}

	// ═══════════════════════════════════════════════════════════════
	// Extended Metadata Fields
	// ═══════════════════════════════════════════════════════════════

	/// <inheritdoc/>
	public override uint? BeatsPerMinute {
		get {
			var value = GetValue (Keys.Bpm);
			if (string.IsNullOrEmpty (value))
				return null;
			return uint.TryParse (value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var bpm) ? bpm : null;
		}
		set {
			if (value.HasValue)
				SetValue (Keys.Bpm, value.Value.ToString (CultureInfo.InvariantCulture));
			else
				_items.Remove (Keys.Bpm);
		}
	}

	/// <inheritdoc/>
	public override bool IsCompilation {
		get {
			var value = GetValue (Keys.Compilation);
			return value == "1" || string.Equals (value, "true", StringComparison.OrdinalIgnoreCase);
		}
		set {
			if (value)
				SetValue (Keys.Compilation, "1");
			else
				_items.Remove (Keys.Compilation);
		}
	}

	/// <inheritdoc/>
	public override string? OriginalReleaseDate {
		get => GetValue (Keys.OriginalDate);
		set => SetOrRemoveProperty (Keys.OriginalDate, value, OriginalReleaseDate);
	}

	/// <inheritdoc/>
	public override string? Grouping {
		get => GetValue (Keys.Grouping);
		set => SetOrRemoveProperty (Keys.Grouping, value, Grouping);
	}

	/// <inheritdoc/>
	public override string? Remixer {
		get => GetValue (Keys.Remixer);
		set => SetOrRemoveProperty (Keys.Remixer, value, Remixer);
	}

	/// <inheritdoc/>
	public override string? InitialKey {
		get => GetValue (Keys.InitialKey);
		set => SetOrRemoveProperty (Keys.InitialKey, value, InitialKey);
	}

	/// <inheritdoc/>
	public override string? Mood {
		get => GetValue (Keys.Mood);
		set => SetOrRemoveProperty (Keys.Mood, value, Mood);
	}

	/// <inheritdoc/>
	public override string? MediaType {
		get => GetValue (Keys.MediaType);
		set => SetOrRemoveProperty (Keys.MediaType, value, MediaType);
	}

	/// <inheritdoc/>
	public override string? EncodedBy {
		get => GetValue (Keys.EncodedBy);
		set => SetOrRemoveProperty (Keys.EncodedBy, value, EncodedBy);
	}

	/// <inheritdoc/>
	public override string? EncoderSettings {
		get => GetValue (Keys.EncoderSettings);
		set => SetOrRemoveProperty (Keys.EncoderSettings, value, EncoderSettings);
	}

	/// <inheritdoc/>
	public override string? Description {
		get => GetValue (Keys.Description);
		set => SetOrRemoveProperty (Keys.Description, value, Description);
	}

	/// <inheritdoc/>
	public override string? DateTagged {
		get => GetValue (Keys.DateTagged);
		set => SetOrRemoveProperty (Keys.DateTagged, value, DateTagged);
	}

	/// <inheritdoc/>
	public override string? AmazonId {
		get => GetValue (Keys.AmazonId);
		set => SetOrRemoveProperty (Keys.AmazonId, value, AmazonId);
	}

	// ═══════════════════════════════════════════════════════════════
	// MusicBrainz Extended IDs
	// ═══════════════════════════════════════════════════════════════

	/// <inheritdoc/>
	/// <remarks>
	/// "MUSICBRAINZ_TRACKID", where Picard stores the recording ID (Picard documentation, "Tag Mapping"). A
	/// "MUSICBRAINZ_RECORDINGID", which this library wrote before 0.8.0, is read when there is none and is replaced on
	/// a set (#364).
	/// </remarks>
	public override string? MusicBrainzRecordingId {
		get {
			var value = GetValue (Keys.MusicBrainzTrackId);
			return string.IsNullOrEmpty (value) ? GetValue (Keys.LegacyMusicBrainzRecordingId) ?? value : value;
		}
		set => SetOrRemoveProperty (Keys.MusicBrainzTrackId, value, MusicBrainzRecordingId, Keys.LegacyMusicBrainzRecordingId);
	}

	/// <inheritdoc/>
	public override string? MusicBrainzReleaseStatus {
		get => GetValue (Keys.MusicBrainzReleaseStatus);
		set => SetOrRemoveProperty (Keys.MusicBrainzReleaseStatus, value, MusicBrainzReleaseStatus);
	}

	/// <inheritdoc/>
	public override string? MusicBrainzReleaseType {
		get => GetValue (Keys.MusicBrainzReleaseType);
		set => SetOrRemoveProperty (Keys.MusicBrainzReleaseType, value, MusicBrainzReleaseType);
	}

	/// <inheritdoc/>
	public override string? MusicBrainzReleaseCountry {
		get => GetValue (Keys.MusicBrainzReleaseCountry);
		set => SetOrRemoveProperty (Keys.MusicBrainzReleaseCountry, value, MusicBrainzReleaseCountry);
	}

	// ═══════════════════════════════════════════════════════════════
	// AcoustId Fields
	// ═══════════════════════════════════════════════════════════════

	/// <inheritdoc/>
	public override string? AcoustIdId {
		get => GetValue (Keys.AcoustIdId);
		set => SetOrRemoveProperty (Keys.AcoustIdId, value, AcoustIdId);
	}

	/// <inheritdoc/>
	public override string? AcoustIdFingerprint {
		get => GetValue (Keys.AcoustIdFingerprint);
		set => SetOrRemoveProperty (Keys.AcoustIdFingerprint, value, AcoustIdFingerprint);
	}

	/// <inheritdoc/>
	public override string? PodcastFeedUrl {
		get => GetValue (Keys.PodcastFeedUrl);
		set => SetOrRemoveProperty (Keys.PodcastFeedUrl, value, PodcastFeedUrl);
	}

	// ═══════════════════════════════════════════════════════════════
	// Classical Music Fields
	// ═══════════════════════════════════════════════════════════════

	/// <inheritdoc/>
	public override string? Work {
		get => GetValue (Keys.Work);
		set => SetOrRemoveProperty (Keys.Work, value, Work);
	}

	/// <inheritdoc/>
	/// <remarks>
	/// Follows MusicBrainz Picard's tag mapping (https://picard-docs.musicbrainz.org/en/v3.0/appendices/tag_mapping.html):
	/// the movement name is MOVEMENTNAME and the movement number is MOVEMENT. A MOVEMENT that is not a
	/// number is still read as the name when there is no MOVEMENTNAME, as earlier versions wrote it.
	/// Writing back the value read changes nothing. A new name goes to MOVEMENTNAME, and also to MOVEMENT
	/// when MOVEMENT holds a name. Clearing removes MOVEMENTNAME and a MOVEMENT that holds a name; a
	/// numeric MOVEMENT stays the number, so a clear never changes how the other half reads.
	/// </remarks>
	public override string? Movement {
		get {
			var name = GetValue (Keys.MovementName);
			if (!string.IsNullOrEmpty (name))
				return name;
			var legacy = LegacyMovementName;
			return string.IsNullOrEmpty (legacy) ? name ?? legacy : legacy;
		}
		set {
			if (IsWriteBack (value, Movement))
				return;
			var legacy = LegacyMovementName;
			if (string.IsNullOrEmpty (value)) {
				_items.Remove (Keys.MovementName);
				if (legacy is not null)
					_items.Remove (Keys.Movement);
				return;
			}
			SetValue (Keys.MovementName, value!);
			// A name in MOVEMENT is kept in step, unless the new name is a number, which MOVEMENT would
			// turn into the movement number.
			if (legacy is not null) {
				if (uint.TryParse (value, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
					_items.Remove (Keys.Movement);
				else
					SetValue (Keys.Movement, value!);
			}
		}
	}

	/// <summary>
	/// MOVEMENT when it holds a movement name (it is not a number), as earlier versions wrote it; otherwise null.
	/// </summary>
	string? LegacyMovementName {
		get {
			var value = GetValue (Keys.Movement);
			return value is not null && ParseMovementNumber (Keys.Movement) is null ? value : null;
		}
	}

	uint? ParseMovementNumber (string key)
	{
		var value = GetValue (key);
		if (string.IsNullOrEmpty (value))
			return null;
		return uint.TryParse (value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var num) ? num : null;
	}

	/// <inheritdoc/>
	/// <remarks>
	/// Reads the MOVEMENTNUMBER item, then a numeric MOVEMENT (Picard's movement number). A write goes to MOVEMENT,
	/// and to an existing MOVEMENTNUMBER, unless MOVEMENT holds a movement name; then it goes to
	/// MOVEMENTNUMBER. Clearing removes MOVEMENTNUMBER and a numeric MOVEMENT.
	/// </remarks>
	public override uint? MovementNumber {
		get => ParseMovementNumber (Keys.MovementNumber) ?? ParseMovementNumber (Keys.Movement);
		set {
			if (IsWriteBack (value, MovementNumber))
				return;
			if (LegacyMovementName is not null) {
				SetNumber (Keys.MovementNumber, value);
				return;
			}
			SetNumber (Keys.Movement, value);
			if (value is null || _items.ContainsKey (Keys.MovementNumber))
				SetNumber (Keys.MovementNumber, value);
		}
	}

	void SetNumber (string key, uint? value)
	{
		if (value.HasValue)
			SetValue (key, value.Value.ToString (CultureInfo.InvariantCulture));
		else
			_items.Remove (key);
	}

	/// <inheritdoc/>
	public override uint? MovementTotal {
		get {
			var value = GetValue (Keys.MovementTotal);
			if (string.IsNullOrEmpty (value))
				return null;
			return uint.TryParse (value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var num) ? num : null;
		}
		set {
			if (value.HasValue)
				SetValue (Keys.MovementTotal, value.Value.ToString (CultureInfo.InvariantCulture));
			else
				_items.Remove (Keys.MovementTotal);
		}
	}

	// ═══════════════════════════════════════════════════════════════
	// Sort Order Fields
	// ═══════════════════════════════════════════════════════════════

	/// <inheritdoc/>
	public override string? TitleSort {
		get => GetValue ("TitleSort") ?? GetValue ("TITLESORT");
		set => SetOrRemoveProperty ("TitleSort", value, TitleSort);
	}

	/// <inheritdoc/>
	public override string? ArtistSort {
		get => GetValue ("ArtistSort") ?? GetValue ("ARTISTSORT");
		set => SetOrRemoveProperty ("ArtistSort", value, ArtistSort);
	}

	/// <inheritdoc/>
	public override string? AlbumSort {
		get => GetValue ("AlbumSort") ?? GetValue ("ALBUMSORT");
		set => SetOrRemoveProperty ("AlbumSort", value, AlbumSort);
	}

	/// <inheritdoc/>
	public override string? AlbumArtistSort {
		get => GetValue ("AlbumArtistSort") ?? GetValue ("ALBUMARTISTSORT");
		set => SetOrRemoveProperty ("AlbumArtistSort", value, AlbumArtistSort);
	}

	/// <inheritdoc/>
	public override string? ComposerSort {
		get => GetValue ("ComposerSort") ?? GetValue ("COMPOSERSORT");
		set => SetOrRemoveProperty ("ComposerSort", value, ComposerSort);
	}

	// ═══════════════════════════════════════════════════════════════
	// Pictures (Cover Art)
	// ═══════════════════════════════════════════════════════════════

	/// <summary>
	/// The one picture rule of an APEv2 item, used by <see cref="Pictures"/>, the skip walk and
	/// <see cref="RemovePictureItems"/>: a binary item whose key starts with "Cover Art" (any case).
	/// A text or external-locator item under such a key is not a picture.
	/// </summary>
	internal static bool IsPictureItem (string key, ApeItemType type) =>
		type == ApeItemType.Binary && key.StartsWith ("Cover Art", StringComparison.OrdinalIgnoreCase);

	static bool IsPictureItem (ApeTagItem item) => IsPictureItem (item.Key, item.ItemType);

	/// <summary>Removes every item <see cref="Pictures"/> would return, and nothing else.</summary>
	internal void RemovePictureItems ()
	{
		foreach (var key in _items.KeysWhere (static (_, item) => IsPictureItem (item)))
			_items.Remove (key);
	}

	/// <inheritdoc/>
#pragma warning disable CA1819 // Properties should not return arrays - TagLib# API compatibility
	public override IPicture[] Pictures {
		get {
			var pictures = new List<IPicture> ();

			// Check standard cover art keys
			if (_items.TryGetValue (Keys.CoverArtFront, out var front) && IsPictureItem (front))
				pictures.Add (ApePicture.FromBinaryData (Keys.CoverArtFront, front.BinaryValue!));

			if (_items.TryGetValue (Keys.CoverArtBack, out var back) && IsPictureItem (back))
				pictures.Add (ApePicture.FromBinaryData (Keys.CoverArtBack, back.BinaryValue!));

			// Check for other cover art keys
			foreach (var (key, item) in _items.InOrder ()) {
				if (IsPictureItem (item) &&
					!string.Equals (key, Keys.CoverArtFront, StringComparison.OrdinalIgnoreCase) &&
					!string.Equals (key, Keys.CoverArtBack, StringComparison.OrdinalIgnoreCase)) {
					pictures.Add (ApePicture.FromBinaryData (key, item.BinaryValue!));
				}
			}

			return [.. pictures];
		}
		set {
			// Every "Cover Art" item goes, text and locator items too, but a picture whose key was there takes that
			// item's place, so writing back the pictures read moves nothing (#238).
			var pictures = new List<(string Key, ApeTagItem Item)> ();
			var kept = new SortedSet<string> (StringComparer.OrdinalIgnoreCase);
			foreach (var pic in value ?? []) {
				var apePic = ApePicture.FromPicture (pic);
				var key = apePic.GetKey ();
				pictures.Add ((key, ApeTagItem.CreateBinary (key, apePic.Filename, apePic.PictureData.ToArray ())));
				kept.Add (key);
			}

			foreach (var key in _items.KeysWhere ((key, _) => key.StartsWith ("Cover Art", StringComparison.OrdinalIgnoreCase) && !kept.Contains (key)))
				_items.Remove (key);
			foreach (var (key, item) in pictures)
				_items.Set (key, item);
		}
	}
#pragma warning restore CA1819

	/// <summary>
	/// Gets a text value by key (case-insensitive).
	/// </summary>
	public string? GetValue (string key)
	{
		return _items.TryGetValue (key, out var item) ? item.ValueAsString : null;
	}

	/// <summary>
	/// Sets a text value by key.
	/// </summary>
	public void SetValue (string key, string value)
	{
		_items.Set (key, ApeTagItem.CreateText (key, value));
	}

	/// <summary>
	/// Reads every non-empty NUL-separated value. Internal NULs are separators, not stripped text.
	/// </summary>
	string[] GetTextList (string key)
	{
		if (!_items.TryGetValue (key, out var item) || item.ItemType != ApeItemType.Text)
			return [];

		var text = Encoding.UTF8.GetString (item.RawValue);
		if (text.Length == 0)
			return [];

		var parts = text.Split ('\0');
		var result = new List<string> (parts.Length);
		for (var i = 0; i < parts.Length; i++) {
			if (parts[i].Length != 0)
				result.Add (parts[i]);
		}

		return result.Count == 0 ? [] : result.ToArray ();
	}

	/// <summary>
	/// The first text name on <paramref name="key"/>, or on <paramref name="alias"/>
	/// when the primary item has none. A locator, an empty text item, or a binary
	/// item is used only when neither key has a text name, and then it matches
	/// <see cref="GetValue"/>.
	/// </summary>
	string? ReadFirstName (string key, string? alias = null)
	{
		var text = FirstTextName (key);
		if (text is null && alias is not null)
			text = FirstTextName (alias);
		if (text is not null)
			return text;

		var primary = ReadListedOrRaw (key);
		if (!string.IsNullOrEmpty (primary) || alias is null)
			return primary;

		var secondary = ReadListedOrRaw (alias);
		return string.IsNullOrEmpty (secondary) ? primary ?? secondary : secondary;
	}

	string? FirstTextName (string key)
	{
		var names = GetTextList (key);
		return names.Length == 0 ? null : names[0];
	}

	string? ReadListedOrRaw (string key)
	{
		if (!_items.TryGetValue (key, out var item))
			return null;

		if (item.ItemType == ApeItemType.Text) {
			var names = GetTextList (key);
			if (names.Length > 0)
				return names[0];
		}

		return item.ValueAsString;
	}

	/// <summary>
	/// Stores names in one item. A single name has no extra NUL.
	/// <paramref name="alias"/> is removed on set and on clear so a second item cannot outlive the write.
	/// </summary>
	void SetTextList (string key, string[]? values, string? alias = null)
	{
		var kept = new List<string> (values?.Length ?? 0);
		foreach (var value in values ?? []) {
			if (!string.IsNullOrEmpty (value))
				kept.Add (value);
		}

		SetOrRemove (key, kept.Count == 0 ? null : string.Join ("\0", kept), alias);
	}

	/// <summary>
	/// Gets a binary item by key (e.g., cover art).
	/// </summary>
	public ApeBinaryData? GetBinaryItem (string key)
	{
		return _items.TryGetValue (key, out var item) ? item.BinaryValue : null;
	}

	/// <summary>
	/// Sets a binary item by key (e.g., cover art).
	/// </summary>
	public void SetBinaryItem (string key, string filename, byte[] data)
	{
		_items.Set (key, ApeTagItem.CreateBinary (key, filename, data));
	}

	/// <summary>
	/// Writes a single-value property. Writing back the value its getter returned is a no-op, so a
	/// text item that holds several values (APEv2 items separate them with a zero byte), an empty item,
	/// or the alias item the getter read stays as it is (<see cref="Tag.IsWriteBack(string?, string?)"/>).
	/// Any other value goes through <see cref="SetOrRemove"/>. The getters skip empty values, so they return ""
	/// only when no value holds text, and "" over a list with text is not a write-back.
	/// </summary>
	void SetOrRemoveProperty (string key, string? value, string? current, string? alias = null)
	{
		if (!IsWriteBack (value, current))
			SetOrRemove (key, value, alias);
	}

	/// <summary>
	/// Removes an item by key.
	/// </summary>
	public bool Remove (string key) => _items.Remove (key);

	/// <inheritdoc/>
	public override bool SupportsCustomFields => true;

	/// <inheritdoc/>
	/// <remarks>
	/// Reads a text or external locator item. Keys compare case-insensitively, and a zero byte separates
	/// values (https://wiki.hydrogenaud.io/index.php?title=APE_key and
	/// https://wiki.hydrogenaud.io/index.php?title=APE_Item_Value). A binary item has no text and returns
	/// no values.
	/// </remarks>
	public override IReadOnlyList<string> GetCustomField (string name)
	{
		CustomFieldValues.ThrowIfNull (name);
		if (!IsCustomFieldKey (name) || !_items.TryGetValue (name, out var item))
			return CustomFieldValues.None;
		if (item.ItemType is not (ApeItemType.Text or ApeItemType.ExternalLocator))
			return CustomFieldValues.None;

		var values = new List<string> ();
		CustomFieldValues.AddSplit (System.Text.Encoding.UTF8.GetString (item.RawValue), values);
		return values;
	}

	/// <inheritdoc/>
	/// <remarks>
	/// Writes one UTF-8 text item with the values separated by a zero byte
	/// (https://wiki.hydrogenaud.io/index.php?title=APE_Item_Value). The key replaces any item whose key
	/// differs only in case, because APEv2 does not allow two such keys
	/// (https://wiki.hydrogenaud.io/index.php?title=APE_key).
	/// </remarks>
	public override bool SetCustomField (string name, params string[] values)
	{
		CustomFieldValues.ThrowIfNull (name);
		if (!IsCustomFieldKey (name) || !CustomFieldValues.TryNormalize (values, out var kept))
			return false;

		// The item takes the place of the one it replaces, whatever the case of its key.
		if (kept.Count > 0)
			_items.Set (name, ApeTagItem.CreateText (name, string.Join ("\0", kept)));
		else
			_items.Remove (name);
		return true;
	}

	/// <inheritdoc/>
	public override bool RemoveCustomField (string name)
	{
		CustomFieldValues.ThrowIfNull (name);
		return IsCustomFieldKey (name) && _items.Remove (name);
	}

	/// <summary>
	/// A valid APEv2 key that is not one of the <c>Cover Art</c> keys <see cref="Pictures"/> owns.
	/// </summary>
	static bool IsCustomFieldKey (string name) =>
		ApeTagItem.IsValidKey (name) &&
		!name.StartsWith ("Cover Art", StringComparison.OrdinalIgnoreCase);

	/// <summary>
	/// Stores <paramref name="value"/> as the text item <paramref name="key"/>, or removes that item when it is null or
	/// empty. <paramref name="alias"/> is removed either way; a value stored when only the alias item was there takes
	/// its place.
	/// </summary>
	void SetOrRemove (string key, string? value, string? alias = null)
	{
		if (string.IsNullOrEmpty (value)) {
			if (alias is not null)
				_items.Remove (alias);
			_items.Remove (key);
		} else if (alias is not null) {
			_items.Set (key, ApeTagItem.CreateText (key, value!), alias);
		} else {
			SetValue (key, value!);
		}
	}

	/// <summary>
	/// Parses an APE tag from binary data.
	/// A full footer at EOF is used when it parses.
	/// Otherwise, when ID3v1 follows, a Lyrics3 block immediately before that tag is not the footer.
	/// v2 ends with LYRICS200 and a 6-digit size. v1 ends with LYRICSEND and has no size field;
	/// LYRICSBEGIN must sit within 64 KB. The footer is the 32 bytes before LYRICSBEGIN,
	/// or at EOF-160 when ID3v1 follows and no Lyrics3 block is present.
	/// </summary>
	public static ApeTagParseResult Parse (ReadOnlySpan<byte> data) => Parse (data, floor: 0);

	/// <summary>
	/// <see cref="Parse(ReadOnlySpan{byte})"/> for a tag that cannot start before <paramref name="floor"/>. A path or
	/// stream read parses the header bytes it keeps joined to the tag it read from the end of the file, and passes
	/// their length: a tag in those bytes is not the file's (#242). Whether the tag has a header is decided where the
	/// tail is read, and the tail's footer says so (ApeTagTail).
	/// </summary>
	internal static ApeTagParseResult Parse (ReadOnlySpan<byte> data, int floor)
	{
		var location = ApeTagLocation.Locate (data);
		if (!location.Found) {
			return ApeTagParseResult.Failure (location.Error!);
		}

		var footer = location.Footer!;
		var apeRegionLength = location.TagEnd;

		// Validate tag size against the bytes that belong to the APE tag.
		if (footer.TagSize > (uint)apeRegionLength) {
			return ApeTagParseResult.Failure (
				$"APE tag size ({footer.TagSize}) exceeds data length ({apeRegionLength})");
		}

		// TagSize includes the footer and not a header.
		var itemsSize = (int)footer.TagSize - ApeTagFooter.Size;
		var itemsStart = location.TagEnd - (int)footer.TagSize;

		if (itemsStart < 0 || itemsSize < 0) {
			return ApeTagParseResult.Failure ("Invalid APE tag layout");
		}

		if (itemsStart < floor)
			return ApeTagParseResult.Failure ($"APE tag starts at {itemsStart}, before the tail at {floor}");

		if (ItemBudgetError (footer.ItemCount, itemsSize) is { } budget)
			return ApeTagParseResult.Failure (budget);

		var items = new OrderedMap<ApeTagItem> (StringComparer.OrdinalIgnoreCase, (int)Math.Min (footer.ItemCount, 256u));

		var itemsData = data.Slice (itemsStart, itemsSize);
		var offset = 0;
		var itemsParsed = 0;

		while (MoreItems (offset, itemsData.Length, itemsParsed, footer.ItemCount)) {
			var itemResult = ApeTagItem.Parse (itemsData[offset..]);

			if (!itemResult.IsSuccess) {
				return ApeTagParseResult.Failure (itemResult.Error!);
			}

			// A key read again (APEv2 allows one) keeps the first item's place and takes the last item's value.
			items.Set (itemResult.Item!.Key, itemResult.Item);
			offset += itemResult.BytesConsumed;
			itemsParsed++;
		}

		if (CountMismatchError (footer.ItemCount, itemsParsed, offset, itemsData.Length) is { } mismatch)
			return ApeTagParseResult.Failure (mismatch);

		var readWithHeader = ApeTagLocation.HeaderSpan (data, footer, location.TagEnd) > 0;
		return ApeTagParseResult.Success (new ApeTag (items, readWithHeader));
	}

	// The item-region rules of Parse, shared with the skip walk (ApeTagTail) so both stop at the same item.

	/// <summary>
	/// An item is the 8-byte header, a key of at least 2 bytes, and a NUL (11), not one byte. A count above
	/// int.MaxValue cannot fit that budget inside an int-sized item region.
	/// </summary>
	internal static string? ItemBudgetError (uint count, long itemsSize)
	{
		const int minItemSize = ApeTagItem.MinHeaderSize + ApeTagItem.MinKeyLength + 1;
		return (ulong)count * (ulong)minItemSize > (ulong)itemsSize
			? $"APE item count ({count}) exceeds item data ({itemsSize} bytes)"
			: null;
	}

	/// <summary>Whether another item is read: bytes remain and fewer than the declared count were read.</summary>
	internal static bool MoreItems (long offset, long length, int parsed, uint count) =>
		offset < length && parsed < count;

	/// <summary>
	/// Fewer items than declared are accepted only when they fill the item region exactly; bytes after the last
	/// declared item are not items.
	/// </summary>
	internal static string? CountMismatchError (uint count, int parsed, long offset, long length) =>
		parsed != count && (offset != length || parsed == 0)
			? $"Item count mismatch: expected {count}, parsed {parsed}"
			: null;

	/// <summary>
	/// Clears all items from the tag.
	/// </summary>
	public override void Clear () => _items.Clear ();

	/// <summary>
	/// Renders the tag to binary data: with a header when it was read with one, otherwise footer-only. A file save
	/// (Monkey's Audio, WavPack, Musepack, raw AAC) writes a tag the file did not hold with a header and a footer; use
	/// <see cref="RenderWithOptions"/> to choose.
	/// </summary>
	public override BinaryData Render () => RenderWithOptions (_readWithHeader ?? false);

	/// <summary>
	/// The bytes a save writes for <paramref name="tag"/>, or none when it is null or holds no item (#258), in a file whose read produced
	/// <paramref name="readTag"/>, with the layout <see cref="HeaderForSave"/> gives it.
	/// </summary>
	internal static BinaryData RenderForSave (ApeTag? tag, ApeTag? readTag) =>
		tag is null || tag.StoresNothing ? BinaryData.Empty : tag.RenderWithOptions (HeaderForSave (tag, readTag, null));

	/// <summary>
	/// Whether a save of a file whose read produced <paramref name="readTag"/> writes <paramref name="tag"/> with a
	/// header. This is the one rule for every carrier that writes an APE tag (Monkey's Audio, WavPack, Musepack and raw
	/// AAC):
	/// <list type="bullet">
	/// <item>The tag the file held keeps the layout it was read with, a header and a footer or a footer alone ("An APE
	/// tag at the end of a file ... must have at least a footer", APEv2 specification), so a save with no edit
	/// reproduces the file and an edit neither adds nor drops a header. An APEv1 tag, which has no header, stays
	/// footer-only.</item>
	/// <item>Any other tag is new to the file and is written with a header and a footer (#239): a tag created here,
	/// after a removal or after a save over the source left the file with no tag included, and a tag parsed from other
	/// bytes and assigned. Both blocks carry the same version, size (the items and the footer, not the header) and
	/// item count; tag flags bit 31 ("Tag contains a header") is set in both, and bit 29 ("This is the header, not the
	/// footer") in the header alone.</item>
	/// </list>
	/// A tag with no item is not written at all (<see cref="RenderForSave"/>, #258).
	/// <paramref name="readHeader"/>, when given, is the layout the file holds for <paramref name="readTag"/>: a
	/// carrier that saved over its source takes the tag it wrote as the tag read, with the layout it wrote, as a read
	/// of that file would (#179), whatever layout the tag was parsed with.
	/// </summary>
	internal static bool HeaderForSave (ApeTag tag, ApeTag? readTag, bool? readHeader) =>
		!ReferenceEquals (tag, readTag) || (readHeader ?? tag._readWithHeader ?? true);

	/// <summary>
	/// Renders the tag to binary data with optional header.
	/// </summary>
	public BinaryData RenderWithOptions (bool includeHeader = false)
	{
		// The items in the order they were read, new ones last (#238). APEv2 only recommends sorting by size, and a
		// sort would change a file that stores them in another order on a save with no edit.
		var renderedItems = _items.InOrder ()
			.Select (entry => entry.Value.Render ())
			.ToList ();

		var itemsSize = renderedItems.Sum (data => data.Length);
		var tagSize = (uint)(itemsSize + ApeTagFooter.Size);

		// Create footer
		var footer = ApeTagFooter.Create (tagSize, (uint)_items.Count, isHeader: false, hasHeader: includeHeader);
		var footerData = footer.Render ();

		// Calculate total size
		var totalSize = includeHeader
			? ApeTagHeader.Size + itemsSize + ApeTagFooter.Size
			: itemsSize + ApeTagFooter.Size;

		var result = new byte[totalSize];
		var offset = 0;

		// Write header if requested
		if (includeHeader) {
			var header = ApeTagHeader.Create (tagSize, (uint)_items.Count);
			var headerData = header.Render ();
			headerData.CopyTo (result, offset);
			offset += ApeTagHeader.Size;
		}

		// Write items
		foreach (var itemData in renderedItems) {
			itemData.CopyTo (result, offset);
			offset += itemData.Length;
		}

		// Write footer
		footerData.CopyTo (result, offset);

		return new BinaryData (result);
	}

	// The number a part of a "number/total" item holds, or null for one that is empty or no number.
	static uint? ParseNumber (ReadOnlySpan<byte> text) =>
		!text.IsEmpty && uint.TryParse (Encoding.UTF8.GetString (text.ToArray ()), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : null;
}
