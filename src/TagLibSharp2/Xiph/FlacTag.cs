// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;

namespace TagLibSharp2.Xiph;

/// <summary>
/// Unified tag view over the metadata of a FLAC stream: a <see cref="FlacFile"/>, or an <see cref="Ogg.OggFlacFile"/>,
/// whose header packets carry the same metadata blocks (Ogg FLAC mapping).
/// </summary>
/// <remarks>
/// <para>
/// FLAC can store pictures in two spec-defined locations:
/// </para>
/// <list type="bullet">
///   <item>Native PICTURE metadata blocks (block type 6), per RFC 9639 §8.8.</item>
///   <item>METADATA_BLOCK_PICTURE fields inside the VORBIS_COMMENT block (base64-encoded),
///     per https://wiki.xiph.org/VorbisComment#METADATA_BLOCK_PICTURE.</item>
/// </list>
/// <para>
/// This class provides a single Tag view that surfaces both so callers do not need
/// to know FLAC's internal storage layout.
/// </para>
/// </remarks>
public sealed class FlacTag : Tag
{
	readonly IFlacMetadataHost _file;
	readonly TagCreation _creation;

	// newComment: the comment the view's first write creates; a native FLAC file's names this library as its vendor.
	internal FlacTag (IFlacMetadataHost file, Func<VorbisComment>? newComment = null)
	{
		_file = file;
		_creation = new TagCreation (newComment ?? (() => new VorbisComment ("TagLibSharp2")), tag => _file.VorbisComment = (VorbisComment?)tag);
	}

	/// <inheritdoc/>
	/// <remarks>None while the file has no VORBIS_COMMENT and no PICTURE block, as for every view of a tagless file.</remarks>
	public override TagTypes TagType =>
		_file.VorbisComment is null && _file.Pictures.Count == 0 ? TagTypes.None : TagTypes.Xiph | TagTypes.FlacMetadata;

	/// <inheritdoc/>
	public override string? Title {
		get => _file.VorbisComment?.Title;
		set => Write (c => c.Title = value);
	}

	/// <inheritdoc/>
	public override string? Artist {
		get => _file.VorbisComment?.Artist;
		set => Write (c => c.Artist = value);
	}

	/// <inheritdoc/>
	public override string? Album {
		get => _file.VorbisComment?.Album;
		set => Write (c => c.Album = value);
	}

	/// <inheritdoc/>
	public override string? Year {
		get => _file.VorbisComment?.Year;
		set => Write (c => c.Year = value);
	}

	/// <inheritdoc/>
	public override string? Comment {
		get => _file.VorbisComment?.Comment;
		set => Write (c => c.Comment = value);
	}

	/// <inheritdoc/>
	public override string? Genre {
		get => _file.VorbisComment?.Genre;
		set => Write (c => c.Genre = value);
	}

	/// <inheritdoc/>
	public override uint? Track {
		get => _file.VorbisComment?.Track;
		set => Write (c => c.Track = value);
	}

	/// <inheritdoc/>
	public override string? OriginalReleaseDate {
		get => _file.VorbisComment?.OriginalReleaseDate;
		set => Write (c => c.OriginalReleaseDate = value);
	}

	/// <inheritdoc/>
	public override string? AlbumArtist {
		get => _file.VorbisComment?.AlbumArtist;
		set => Write (c => c.AlbumArtist = value);
	}

	/// <inheritdoc/>
	public override string? Composer {
		get => _file.VorbisComment?.Composer;
		set => Write (c => c.Composer = value);
	}

	/// <inheritdoc/>
	public override string? Conductor {
		get => _file.VorbisComment?.Conductor;
		set => Write (c => c.Conductor = value);
	}

	/// <inheritdoc/>
	public override string? Work {
		get => _file.VorbisComment?.Work;
		set => Write (c => c.Work = value);
	}

	/// <inheritdoc/>
	public override string? Movement {
		get => _file.VorbisComment?.Movement;
		set => Write (c => c.Movement = value);
	}

	/// <inheritdoc/>
	internal override IEnumerable<Tag> Leaves ()
	{
		yield return this;
		if (_file.VorbisComment is { } comment) {
			foreach (var leaf in comment.Leaves ())
				yield return leaf;
		}
	}

	/// <inheritdoc/>
	public override string? Copyright {
		get => _file.VorbisComment?.Copyright;
		set => Write (c => c.Copyright = value);
	}

	/// <inheritdoc/>
	public override string? PodcastFeedUrl {
		get => _file.VorbisComment?.PodcastFeedUrl;
		set => Write (c => c.PodcastFeedUrl = value);
	}

	/// <inheritdoc/>
	public override string? DiscSubtitle {
		get => _file.VorbisComment?.DiscSubtitle;
		set => Write (c => c.DiscSubtitle = value);
	}

	/// <inheritdoc/>
	public override string? Lyrics {
		get => _file.VorbisComment?.Lyrics;
		set => Write (c => c.Lyrics = value);
	}

	/// <inheritdoc/>
	public override string? Isrc {
		get => _file.VorbisComment?.Isrc;
		set => Write (c => c.Isrc = value);
	}

	/// <inheritdoc/>
	public override string? Publisher {
		get => _file.VorbisComment?.Publisher;
		set => Write (c => c.Publisher = value);
	}

	/// <inheritdoc/>
	public override string? EncodedBy {
		get => _file.VorbisComment?.EncodedBy;
		set => Write (c => c.EncodedBy = value);
	}

	/// <inheritdoc/>
	public override string? EncoderSettings {
		get => _file.VorbisComment?.EncoderSettings;
		set => Write (c => c.EncoderSettings = value);
	}

	/// <inheritdoc/>
	public override string? Grouping {
		get => _file.VorbisComment?.Grouping;
		set => Write (c => c.Grouping = value);
	}

	/// <inheritdoc/>
	public override string? Subtitle {
		get => _file.VorbisComment?.Subtitle;
		set => Write (c => c.Subtitle = value);
	}

	/// <inheritdoc/>
	public override string? Remixer {
		get => _file.VorbisComment?.Remixer;
		set => Write (c => c.Remixer = value);
	}

	/// <inheritdoc/>
	public override string? InitialKey {
		get => _file.VorbisComment?.InitialKey;
		set => Write (c => c.InitialKey = value);
	}

	/// <inheritdoc/>
	public override string? Mood {
		get => _file.VorbisComment?.Mood;
		set => Write (c => c.Mood = value);
	}

	/// <inheritdoc/>
	public override string? MediaType {
		get => _file.VorbisComment?.MediaType;
		set => Write (c => c.MediaType = value);
	}

	/// <inheritdoc/>
	public override string? Language {
		get => _file.VorbisComment?.Language;
		set => Write (c => c.Language = value);
	}

	/// <inheritdoc/>
	public override string? Barcode {
		get => _file.VorbisComment?.Barcode;
		set => Write (c => c.Barcode = value);
	}

	/// <inheritdoc/>
	public override string? CatalogNumber {
		get => _file.VorbisComment?.CatalogNumber;
		set => Write (c => c.CatalogNumber = value);
	}

	/// <inheritdoc/>
	public override string? AlbumSort {
		get => _file.VorbisComment?.AlbumSort;
		set => Write (c => c.AlbumSort = value);
	}

	/// <inheritdoc/>
	public override string? ArtistSort {
		get => _file.VorbisComment?.ArtistSort;
		set => Write (c => c.ArtistSort = value);
	}

	/// <inheritdoc/>
	public override string? TitleSort {
		get => _file.VorbisComment?.TitleSort;
		set => Write (c => c.TitleSort = value);
	}

	/// <inheritdoc/>
	public override string? AlbumArtistSort {
		get => _file.VorbisComment?.AlbumArtistSort;
		set => Write (c => c.AlbumArtistSort = value);
	}

	/// <inheritdoc/>
	public override string? ReplayGainTrackGain {
		get => _file.VorbisComment?.ReplayGainTrackGain;
		set => Write (c => c.ReplayGainTrackGain = value);
	}

	/// <inheritdoc/>
	public override string? ReplayGainTrackPeak {
		get => _file.VorbisComment?.ReplayGainTrackPeak;
		set => Write (c => c.ReplayGainTrackPeak = value);
	}

	/// <inheritdoc/>
	public override string? ReplayGainAlbumGain {
		get => _file.VorbisComment?.ReplayGainAlbumGain;
		set => Write (c => c.ReplayGainAlbumGain = value);
	}

	/// <inheritdoc/>
	public override string? ReplayGainAlbumPeak {
		get => _file.VorbisComment?.ReplayGainAlbumPeak;
		set => Write (c => c.ReplayGainAlbumPeak = value);
	}

	/// <inheritdoc/>
	public override string? R128TrackGain {
		get => _file.VorbisComment?.R128TrackGain;
		set => Write (c => c.R128TrackGain = value);
	}

	/// <inheritdoc/>
	public override string? R128AlbumGain {
		get => _file.VorbisComment?.R128AlbumGain;
		set => Write (c => c.R128AlbumGain = value);
	}

	/// <inheritdoc/>
	public override string? MusicBrainzTrackId {
		get => _file.VorbisComment?.MusicBrainzTrackId;
		set => Write (c => c.MusicBrainzTrackId = value);
	}

	/// <inheritdoc/>
	public override string? MusicBrainzReleaseId {
		get => _file.VorbisComment?.MusicBrainzReleaseId;
		set => Write (c => c.MusicBrainzReleaseId = value);
	}

	/// <inheritdoc/>
	public override string? MusicBrainzArtistId {
		get => _file.VorbisComment?.MusicBrainzArtistId;
		set => Write (c => c.MusicBrainzArtistId = value);
	}

	/// <inheritdoc/>
	public override string? MusicBrainzReleaseGroupId {
		get => _file.VorbisComment?.MusicBrainzReleaseGroupId;
		set => Write (c => c.MusicBrainzReleaseGroupId = value);
	}

	/// <inheritdoc/>
	public override string? MusicBrainzAlbumArtistId {
		get => _file.VorbisComment?.MusicBrainzAlbumArtistId;
		set => Write (c => c.MusicBrainzAlbumArtistId = value);
	}

	/// <inheritdoc/>
	public override string? MusicBrainzReleaseArtistId {
		get => _file.VorbisComment?.MusicBrainzReleaseArtistId;
		set => Write (c => c.MusicBrainzReleaseArtistId = value);
	}

	/// <inheritdoc/>
	public override string? MusicBrainzRecordingId {
		get => _file.VorbisComment?.MusicBrainzRecordingId;
		set => Write (c => c.MusicBrainzRecordingId = value);
	}

	/// <inheritdoc/>
	public override string? MusicBrainzWorkId {
		get => _file.VorbisComment?.MusicBrainzWorkId;
		set => Write (c => c.MusicBrainzWorkId = value);
	}

	/// <inheritdoc/>
	public override string? MusicBrainzDiscId {
		get => _file.VorbisComment?.MusicBrainzDiscId;
		set => Write (c => c.MusicBrainzDiscId = value);
	}

	/// <inheritdoc/>
	public override string? MusicBrainzReleaseStatus {
		get => _file.VorbisComment?.MusicBrainzReleaseStatus;
		set => Write (c => c.MusicBrainzReleaseStatus = value);
	}

	/// <inheritdoc/>
	public override string? MusicBrainzReleaseType {
		get => _file.VorbisComment?.MusicBrainzReleaseType;
		set => Write (c => c.MusicBrainzReleaseType = value);
	}

	/// <inheritdoc/>
	public override string? MusicBrainzReleaseCountry {
		get => _file.VorbisComment?.MusicBrainzReleaseCountry;
		set => Write (c => c.MusicBrainzReleaseCountry = value);
	}

	/// <inheritdoc/>
	public override string? AcoustIdId {
		get => _file.VorbisComment?.AcoustIdId;
		set => Write (c => c.AcoustIdId = value);
	}

	/// <inheritdoc/>
	public override string? AcoustIdFingerprint {
		get => _file.VorbisComment?.AcoustIdFingerprint;
		set => Write (c => c.AcoustIdFingerprint = value);
	}

	/// <inheritdoc/>
	public override string? ComposerSort {
		get => _file.VorbisComment?.ComposerSort;
		set => Write (c => c.ComposerSort = value);
	}

	/// <inheritdoc/>
	public override string? DateTagged {
		get => _file.VorbisComment?.DateTagged;
		set => Write (c => c.DateTagged = value);
	}

	/// <inheritdoc/>
	public override string? Description {
		get => _file.VorbisComment?.Description;
		set => Write (c => c.Description = value);
	}

	/// <inheritdoc/>
	public override string? AmazonId {
		get => _file.VorbisComment?.AmazonId;
		set => Write (c => c.AmazonId = value);
	}

	/// <inheritdoc/>
	public override uint? DiscNumber {
		get => _file.VorbisComment?.DiscNumber;
		set => Write (c => c.DiscNumber = value);
	}

	/// <inheritdoc/>
	public override uint? BeatsPerMinute {
		get => _file.VorbisComment?.BeatsPerMinute;
		set => Write (c => c.BeatsPerMinute = value);
	}

	/// <inheritdoc/>
	public override uint? MovementNumber {
		get => _file.VorbisComment?.MovementNumber;
		set => Write (c => c.MovementNumber = value);
	}

	/// <inheritdoc/>
	public override uint? MovementTotal {
		get => _file.VorbisComment?.MovementTotal;
		set => Write (c => c.MovementTotal = value);
	}

	/// <inheritdoc/>
	public override uint? TotalTracks {
		get => _file.VorbisComment?.TotalTracks;
		set => Write (c => c.TotalTracks = value);
	}

	/// <inheritdoc/>
	public override uint? TotalDiscs {
		get => _file.VorbisComment?.TotalDiscs;
		set => Write (c => c.TotalDiscs = value);
	}

	/// <inheritdoc/>
	public override bool IsCompilation {
		get => _file.VorbisComment?.IsCompilation ?? false;
		set => Write (c => c.IsCompilation = value);
	}

	/// <inheritdoc/>
#pragma warning disable CA1819 // Properties should not return arrays - Tag API contract
	public override string[] Performers {
		get => _file.VorbisComment?.Performers ?? [];
		set => Write (c => c.Performers = value);
	}
#pragma warning restore CA1819

	/// <inheritdoc/>
#pragma warning disable CA1819 // Properties should not return arrays - Tag API contract
	public override string[] Genres {
		get => _file.VorbisComment?.Genres ?? [];
		set => Write (c => c.Genres = value);
	}
#pragma warning restore CA1819

	/// <inheritdoc/>
#pragma warning disable CA1819 // Properties should not return arrays - Tag API contract
	public override string[] AlbumArtists {
		get => _file.VorbisComment?.AlbumArtists ?? [];
		set => Write (c => c.AlbumArtists = value);
	}
#pragma warning restore CA1819

	/// <inheritdoc/>
#pragma warning disable CA1819 // Properties should not return arrays - Tag API contract
	public override string[] Composers {
		get => _file.VorbisComment?.Composers ?? [];
		set => Write (c => c.Composers = value);
	}
#pragma warning restore CA1819

	/// <inheritdoc/>
#pragma warning disable CA1819 // Properties should not return arrays - Tag API contract
	public override string[]? PerformersSort {
		get => _file.VorbisComment?.PerformersSort;
		set => Write (c => c.PerformersSort = value);
	}
#pragma warning restore CA1819

	/// <inheritdoc/>
#pragma warning disable CA1819 // Properties should not return arrays - Tag API contract
	public override string[]? AlbumArtistsSort {
		get => _file.VorbisComment?.AlbumArtistsSort;
		set => Write (c => c.AlbumArtistsSort = value);
	}
#pragma warning restore CA1819

	/// <inheritdoc/>
#pragma warning disable CA1819 // Properties should not return arrays - Tag API contract
	public override string[]? ComposersSort {
		get => _file.VorbisComment?.ComposersSort;
		set => Write (c => c.ComposersSort = value);
	}
#pragma warning restore CA1819

	/// <inheritdoc/>
#pragma warning disable CA1819 // Properties should not return arrays - Tag API contract
	public override string[]? PerformersRole {
		get => _file.VorbisComment?.PerformersRole;
		set => Write (c => c.PerformersRole = value);
	}
#pragma warning restore CA1819

	// Text, ids, and ReplayGain live in the VORBIS_COMMENT block
	// (https://xiph.org/vorbis/doc/v-comment.html, https://wiki.xiph.org/VorbisComment).
	// PICTURE blocks stay on the file; this view only special-cases Pictures.

	// A file with no VORBIS_COMMENT gets one on the first write, and loses it again when a write leaves it empty, so a
	// save writes no empty block (TagCreation).
	void Write (Action<VorbisComment> write)
	{
		_creation.BeforeWrite (Stored);
		write (_file.VorbisComment!);
		_creation.AfterWrite (Stored ());
	}

	Tag?[] Stored () => [_file.VorbisComment];

	/// <summary>Before a save: drops the Vorbis comment this view created when it stores nothing (TagCreation.Settle).</summary>
	internal void Settle () => _creation.Settle (Stored ());

	/// <summary>Non-destructively omits a view-created Vorbis comment that stores nothing during rendering (#281).</summary>
	internal VorbisComment? WrittenComment (VorbisComment? comment) =>
		comment is { StoresNothing: true } && _creation.Holds (comment) ? null : comment;

	/// <summary>Whether the Vorbis comment currently stored on the file was created by this view.</summary>
	internal bool HasCreated => _creation.Holds (Stored ());

	/// <summary>After a save over the file the object describes: the Vorbis comment this view created is the file's (#269).</summary>
	internal void Written () => _creation.Written ();

	/// <inheritdoc/>
	public override bool SupportsCustomFields => true;

	/// <inheritdoc/>
	/// <remarks>Reads the VORBIS_COMMENT block (RFC 9639 §8.6).</remarks>
	public override IReadOnlyList<string> GetCustomField (string name)
	{
		CustomFieldValues.ThrowIfNull (name);
		return _file.VorbisComment?.GetCustomField (name) ?? CustomFieldValues.None;
	}

	/// <inheritdoc/>
	/// <remarks>
	/// Writes the VORBIS_COMMENT block (RFC 9639 §8.6). A block this view creates is removed again when the write
	/// leaves it empty, so a refused name does not add an empty block to the file.
	/// </remarks>
	public override bool SetCustomField (string name, params string[] values)
	{
		CustomFieldValues.ThrowIfNull (name);
		var stored = false;
		Write (c => stored = c.SetCustomField (name, values));
		return stored;
	}

	/// <inheritdoc/>
	public override bool RemoveCustomField (string name)
	{
		CustomFieldValues.ThrowIfNull (name);
		var removed = _file.VorbisComment?.RemoveCustomField (name) ?? false;
		_creation.AfterWrite (Stored ());
		return removed;
	}

	/// <inheritdoc/>
	/// <remarks>
	/// Every PICTURE block, then every METADATA_BLOCK_PICTURE field of the comment except one the same in every field
	/// (type, MIME type, description, dimensions, colours, data) as a PICTURE block, which is shown once. Two pictures
	/// that differ in any field are two pictures. A set keeps each picture read in the store it came from, and writes a
	/// new one as a PICTURE block; a picture left out is removed from its store. Writing back the list read changes
	/// neither store. An empty list or null removes every picture, a PICTURE block that does not parse too.
	/// </remarks>
#pragma warning disable CA1819 // Properties should not return arrays - Tag API contract
	public override IPicture[] Pictures {
		get {
			var blocks = _file.Pictures;
			IReadOnlyList<FlacPicture> embedded = _file.VorbisComment?.PictureBlocks ?? [];
			var merged = new List<IPicture> (blocks.Count + embedded.Count);
			var held = new SortedSet<PictureKey> ();
			foreach (var p in blocks) {
				merged.Add (p);
				held.Add (PictureKey.Of (p));
			}
			foreach (var p in embedded) {
				if (!held.Contains (PictureKey.Of (p)))
					merged.Add (p);
			}
			return [.. merged];
		}
		set => SetPictures (value);
	}
#pragma warning restore CA1819

	void SetPictures (IPicture[]? value)
	{
		// No picture leaves no cover for any reader: every PICTURE block goes, one this library cannot parse too.
		if (value is null || value.Length == 0) {
			_file.RemoveAllPictures ();
			_file.VorbisComment?.RemoveAllPictures ();
			return;
		}

		var blocks = _file.Pictures;
		var comment = _file.VorbisComment;
		IReadOnlyList<FlacPicture> embedded = comment?.PictureBlocks ?? [];
		var fromBlocks = new PictureStore (blocks);
		var fromComment = new PictureStore (embedded);
		var newBlocks = new List<FlacPicture> ();
		var keptFromComment = new List<FlacPicture> ();
		var inOrder = new List<FlacPicture> (value.Length);
		var fieldBeforeBlock = false;
		foreach (var picture in value) {
			// The picture read is found by reference first, so a picture is kept in the store it was read from.
			FlacPicture placed;
			var readBlock = false;
			if (fromBlocks.TakeSame (picture) is FlacPicture block) {
				newBlocks.Add (placed = block);
				readBlock = true;
			} else if (fromComment.TakeSame (picture) is FlacPicture field) {
				keptFromComment.Add (placed = field);
			} else if (fromBlocks.TakeEqual (picture) is FlacPicture equalBlock) {
				newBlocks.Add (placed = equalBlock);
				readBlock = true;
			} else if (fromComment.TakeEqual (picture) is FlacPicture equalField) {
				keptFromComment.Add (placed = equalField);
			} else {
				newBlocks.Add (placed = picture as FlacPicture ?? new FlacPicture (picture.MimeType, picture.PictureType, picture.Description, picture.PictureData, 0, 0, 0, 0));
			}
			inOrder.Add (placed);
			fieldBeforeBlock |= readBlock && keptFromComment.Count > 0;
		}

		// The getter lists the blocks first, so a set that moves a comment picture read in front of a PICTURE block read
		// asks for an order the two stores cannot keep: every picture is then a PICTURE block, FLAC's own, in the order
		// given. A new picture after a comment picture is the usual append, and goes in as a block as before.
		if (fieldBeforeBlock) {
			_file.RemoveAllPictures ();
			foreach (var picture in inOrder)
				_file.AddPicture (picture);
			comment?.RemoveAllPictures ();
			return;
		}

		// A field the getter hid behind an equal PICTURE block stays while that block does. The fields kept go back where
		// fields were, in the order the set gave them.
		var keptBlockKeys = new SortedSet<PictureKey> ();
		for (var i = 0; i < blocks.Count; i++) {
			if (fromBlocks.Taken (i))
				keptBlockKeys.Add (PictureKey.Of (blocks[i]));
		}
		var newFields = new List<FlacPicture> (embedded.Count);
		var next = 0;
		for (var i = 0; i < embedded.Count; i++) {
			if (fromComment.Taken (i))
				newFields.Add (keptFromComment[next++]);
			else if (keptBlockKeys.Contains (PictureKey.Of (embedded[i])))
				newFields.Add (embedded[i]);
		}

		if (!SameSequence (newBlocks, blocks)) {
			_file.RemoveAllPictures ();
			foreach (var block in newBlocks)
				_file.AddPicture (block);
		}
		if (comment is not null)
			comment.Pictures = [.. newFields];
	}

	static bool SameSequence (List<FlacPicture> left, IReadOnlyList<FlacPicture> right)
	{
		if (left.Count != right.Count)
			return false;
		for (var i = 0; i < left.Count; i++) {
			if (!ReferenceEquals (left[i], right[i]))
				return false;
		}
		return true;
	}

	/// <summary>Every field of a picture: two pictures with the same key are the same picture.</summary>
	readonly record struct PictureKey (PictureType Type, string MimeType, string Description, uint Width, uint Height, uint ColorDepth, uint ColorCount, BinaryData Data)
		: IComparable<PictureKey>
	{
		public static PictureKey Of (IPicture picture) => picture is FlacPicture flac
			? new (flac.PictureType, flac.MimeType, flac.Description, flac.Width, flac.Height, flac.ColorDepth, flac.ColorCount, flac.PictureData)
			: new (picture.PictureType, picture.MimeType, picture.Description, 0, 0, 0, 0, picture.PictureData);

		public int CompareTo (PictureKey other)
		{
			var cmp = ((int)Type).CompareTo ((int)other.Type);
			if (cmp != 0)
				return cmp;
			cmp = Width.CompareTo (other.Width);
			if (cmp != 0)
				return cmp;
			cmp = Height.CompareTo (other.Height);
			if (cmp != 0)
				return cmp;
			cmp = ColorDepth.CompareTo (other.ColorDepth);
			if (cmp != 0)
				return cmp;
			cmp = ColorCount.CompareTo (other.ColorCount);
			if (cmp != 0)
				return cmp;
			cmp = Data.Length.CompareTo (other.Data.Length);
			if (cmp != 0)
				return cmp;
			cmp = string.CompareOrdinal (MimeType, other.MimeType);
			if (cmp != 0)
				return cmp;
			cmp = string.CompareOrdinal (Description, other.Description);
			if (cmp != 0)
				return cmp;
			return Data.Span.SequenceCompareTo (other.Data.Span);
		}
	}

	/// <summary>
	/// The pictures of one store, each taken at most once: by reference, or by every field.
	/// Comparison-ordered by value so colliding picture hashes cannot degrade to quadratic work (#248).
	/// </summary>
	sealed class PictureStore
	{
		readonly IReadOnlyList<FlacPicture> _pictures;
		readonly bool[] _taken;
		readonly Dictionary<FlacPicture, Queue<int>> _byReference = new (ByReference<FlacPicture>.Instance);
		readonly SortedDictionary<PictureKey, Queue<int>> _byKey = new ();

		public PictureStore (IReadOnlyList<FlacPicture> pictures)
		{
			_pictures = pictures;
			_taken = new bool[pictures.Count];
			for (var i = 0; i < pictures.Count; i++) {
				Add (_byReference, pictures[i], i);
				Add (_byKey, PictureKey.Of (pictures[i]), i);
			}
		}

		public bool Taken (int index) => _taken[index];

		public FlacPicture? TakeSame (IPicture picture) =>
			picture is FlacPicture flac ? Take (_byReference, flac) : null;

		public FlacPicture? TakeEqual (IPicture picture) => Take (_byKey, PictureKey.Of (picture));

		FlacPicture? Take<TKey> (IDictionary<TKey, Queue<int>> index, TKey key) where TKey : notnull
		{
			if (!index.TryGetValue (key, out var places))
				return null;
			while (places.Count > 0) {
				var at = places.Dequeue ();
				if (!_taken[at]) {
					_taken[at] = true;
					return _pictures[at];
				}
			}
			return null;
		}

		static void Add<TKey> (IDictionary<TKey, Queue<int>> index, TKey key, int at) where TKey : notnull
		{
			if (!index.TryGetValue (key, out var places))
				index[key] = places = new Queue<int> ();
			places.Enqueue (at);
		}
	}

	/// <inheritdoc/>
	/// <exception cref="NotSupportedException">
	/// A FLAC file's tag state lives in multiple metadata blocks (VORBIS_COMMENT plus
	/// zero or more PICTURE blocks) and is rendered as part of the full file layout.
	/// It has no standalone binary representation. Render the owning
	/// <see cref="FlacFile"/> or <see cref="Ogg.OggFlacFile"/> instead.
	/// </exception>
	public override BinaryData Render () =>
		throw new NotSupportedException (
			"FlacTag is a view over multiple FLAC metadata blocks and has no standalone binary "
			+ "representation. Render the owning FlacFile or OggFlacFile instead.");

	/// <inheritdoc/>
	/// <remarks>
	/// Clears every metadata source this view surfaces: the VorbisComment fields
	/// (including any METADATA_BLOCK_PICTURE entries) and the native PICTURE blocks
	/// held on the <see cref="FlacFile"/> or <see cref="Ogg.OggFlacFile"/>.
	/// </remarks>
	public override void Clear ()
	{
		_file.VorbisComment?.Clear ();
		_file.RemoveAllPictures ();
		_creation.AfterWrite (Stored ());
	}
}
