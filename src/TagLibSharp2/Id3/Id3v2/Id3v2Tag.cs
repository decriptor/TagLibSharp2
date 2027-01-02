// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Globalization;
using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2.Frames;

namespace TagLibSharp2.Id3.Id3v2;

/// <summary>
/// Represents an ID3v2 tag containing frames with metadata.
/// </summary>
/// <remarks>
/// <para>
/// ID3v2 tags store metadata as typed "frames". Standard frames include text frames
/// (TALB, TPE1, etc.), pictures (APIC), comments (COMM), and user-defined frames (TXXX).
/// </para>
///
/// <para><b>Basic Property Access</b></para>
/// <para>
/// Common metadata is exposed via Tag base class properties (Title, Artist, Album, etc.).
/// These map to the corresponding ID3v2 frames automatically.
/// </para>
///
/// <para><b>Frame Management</b></para>
/// <para>
/// For advanced use cases, access frames directly through the typed collections:
/// <see cref="Frames"/>, <see cref="Pictures"/>, <see cref="Comments"/>,
/// <see cref="UserTextFrames"/>, etc.
/// </para>
/// </remarks>
/// <example>
/// <para><b>Reading basic metadata:</b></para>
/// <code>
/// var tag = mp3File.Id3v2Tag!;
/// Console.WriteLine($"Title: {tag.Title}");
/// Console.WriteLine($"Artist: {tag.Artist}");
/// Console.WriteLine($"Album: {tag.Album}");
/// </code>
///
/// <para><b>Accessing pictures:</b></para>
/// <code>
/// foreach (var picture in tag.Pictures)
/// {
///     Console.WriteLine($"Type: {picture.PictureType}, Size: {picture.PictureData.Length}");
/// }
/// // Add a new picture
/// tag.Pictures = [.. tag.Pictures, new PictureFrame("image/jpeg", PictureType.FrontCover, "", coverArtBytes)];
/// </code>
///
/// <para><b>Working with user-defined text frames (TXXX):</b></para>
/// <code>
/// // Read custom tag
/// var customTag = tag.UserTextFrames.FirstOrDefault(f => f.Description == "CUSTOM_FIELD");
///
/// // Add/update custom tag
/// tag.SetUserText("CUSTOM_FIELD", "custom value");
/// </code>
///
/// <para><b>Working with comments (COMM):</b></para>
/// <code>
/// // Add a comment
/// tag.AddComment(new CommentFrame("My comment text", "eng", "Comment description"));
/// </code>
///
/// <para><b>Copying tags between files:</b></para>
/// <code>
/// // Copy all metadata from source to destination
/// sourceTag.CopyTo(destinationTag);
/// </code>
/// </example>
public sealed partial class Id3v2Tag : Tag
{
	const int FrameHeaderSizeV23 = 10;  // v2.3 and v2.4: 4-byte ID + 4-byte size + 2-byte flags
	const int FrameHeaderSizeV22 = 6;   // v2.2: 3-byte ID + 3-byte size (no flags)
	internal const int DefaultPaddingSize = 1024;

	readonly List<TextFrame> _frames = new (16);
	readonly List<PictureFrame> _pictures = new (2);
	readonly List<CommentFrame> _comments = new (2);
	readonly List<UserTextFrame> _userTextFrames = new (8);
	readonly List<LyricsFrame> _lyricsFrames = new (2);
	readonly List<UniqueFileIdFrame> _uniqueFileIdFrames = new (2);
	readonly List<InvolvedPeopleFrame> _involvedPeopleFrames = new (2);
	readonly List<PopularimeterFrame> _popularimeterFrames = new (2);
	readonly List<UrlFrame> _urlFrames = new (8);
	readonly List<UserUrlFrame> _userUrlFrames = new (4);
	readonly List<SyncLyricsFrame> _syncLyricsFrames = new (2);
	readonly List<GeneralObjectFrame> _generalObjectFrames = new (2);
	readonly List<PrivateFrame> _privateFrames = new (4);

	// Frames no branch of the read handles, written back on save (#207).
	readonly List<UnreadFrame> _unreadFrames = [];
	readonly List<ChapterFrame> _chapterFrames = new (8);
	readonly List<TableOfContentsFrame> _tableOfContentsFrames = new (2);

	// Order in which frames appeared in the tag or were added, so edits keep each frame in place and
	// untouched frames of different kinds (COMM, WXXX, text, ...) stay in file order (#287).
	readonly Dictionary<object, long> _framePlaces = new (ByReference<object>.Instance);
	long _nextFramePlace;
	// The frame AddPlaced added last: every branch of the read adds the frame it reads with AddPlaced, so after a branch
	// reads a frame this is the frame it became.
	object? _lastPlaced;

	// Each frame read from a compressed frame, as it was stored (#277), with a SHA-256 digest of the content the read
	// inflated. Render writes the stored bytes back while the tag is written in the version they were read in and the
	// frame is unchanged (StillAsStored), so a frame no edit touched stays compressed. Keyed by the frame object: an edit
	// puts a new object in the frame's place, and a removal (Unplace) or a Clear drops the stored copy.
	readonly Dictionary<object, StoredFrame> _storedFrames = new (ByReference<object>.Instance);

	sealed record StoredFrame (string Id, byte Status, byte Format, byte[] Body, int Version, byte[] Inflated);

	// Cache for PerformersRole to avoid recalculating on each access
	string[]? _performersRoleCache;
	bool _performersRoleCacheValid;

	/// <summary>
	/// Gets the ID3v2 version the tag was read as or created with (2, 3, or 4).
	/// </summary>
	/// <remarks>
	/// A version 2 tag is written as ID3v2.3: this library writes 4-character frame IDs only, and holds each
	/// ID3v2.2 frame under its v2.3 ID. <see cref="Version"/> still reports 2 after a save; reading the saved
	/// file reports 3. A frame this library does not read, or cannot parse, is written back as it was stored, flags
	/// included, when the tag is saved in the version it was read in, and a v2.2 one under its v2.3 ID (UnreadFrame).
	/// A v2.2 frame with no v2.3 ID (<c>CRM</c>, experimental IDs) is not written back, nor is a v2.2 <c>LNK</c> or a
	/// v2.2 <c>PIC</c> that cannot be parsed. A WAV, AIFF or AVI file that keeps this tag after a save over its source
	/// wrote it empty makes it a new tag, as a view creates one: version 4 from then on.
	/// </remarks>
	public int Version { get; private set; }

	/// <summary>
	/// Makes this tag the one a view creates for a file that holds no ID3v2 tag (<c>new Id3v2Tag ()</c>): no frame, and
	/// ID3v2.4. A file whose save over its source wrote no ID3v2 tag, as this one was empty, keeps this instance for a
	/// caller who holds it (review 2 B1, review 3 B1), so its next value is written as a fresh read's view would write it.
	/// </summary>
	internal void ResetToNew ()
	{
		Clear ();
		Version = (int)Id3v2Version.V24;
	}

	/// <inheritdoc/>
	public override TagTypes TagType => TagTypes.Id3v2;

	/// <summary>
	/// Gets the list of text frames in this tag.
	/// </summary>
	public IReadOnlyList<TextFrame> Frames => _frames;

	/// <summary>
	/// Gets the list of picture frames (album art) in this tag.
	/// </summary>
	public IReadOnlyList<PictureFrame> PictureFrames => _pictures;

	/// <summary>
	/// Gets a value indicating whether this tag contains any pictures.
	/// </summary>
	public bool HasPictures => _pictures.Count > 0;

	/// <inheritdoc/>
#pragma warning disable CA1819 // Properties should not return arrays - TagLib# API compatibility
	public override IPicture[] Pictures {
		get => [.. _pictures];
		set {
			var oldPlaces = new List<long> (_pictures.Count);
			// A picture put back keeps its stored copy (#277).
			var stored = new Dictionary<object, StoredFrame> (ByReference<object>.Instance);
			for (var i = 0; i < _pictures.Count; i++) {
				if (_storedFrames.TryGetValue (_pictures[i], out var copy))
					stored[_pictures[i]] = copy;
				if (_framePlaces.TryGetValue (_pictures[i], out var place)) {
					oldPlaces.Add (place);
					Unplace (_pictures[i]);
				}
			}
			oldPlaces.Sort ();
			_pictures.Clear ();
			DropUnread ("APIC");
			if (value is not null) {
				for (var i = 0; i < value.Length; i++) {
					var pic = value[i];
					var frame = pic as PictureFrame ?? new PictureFrame (pic.MimeType, pic.PictureType, pic.Description, pic.PictureData);
					_pictures.Add (frame);
					_framePlaces[frame] = i < oldPlaces.Count ? oldPlaces[i] : _nextFramePlace++;
					if (stored.TryGetValue (frame, out var copy))
						_storedFrames[frame] = copy;
				}
			}
		}
	}
#pragma warning restore CA1819

	/// <summary>
	/// Gets or sets the front cover art.
	/// </summary>
	/// <remarks>
	/// Getting returns the first <see cref="PictureType.FrontCover"/> picture, or null if none exists.
	/// Setting replaces any existing front cover with the new picture.
	/// Set to null to remove all front cover pictures.
	/// </remarks>
	public PictureFrame? CoverArt {
		get => GetPicture (Core.PictureType.FrontCover);
		set => SetPicture (Core.PictureType.FrontCover, value);
	}

	/// <inheritdoc/>
	public override string? Title {
		get => GetTextFrame ("TIT2");
		set => SetTextFrameProperty ("TIT2", value, Title);
	}

	/// <inheritdoc/>
	public override string? Artist {
		get => GetTextFrame ("TPE1");
		set => SetTextFrameProperty ("TPE1", value, Artist);
	}

	/// <inheritdoc/>
	public override string? Album {
		get => GetTextFrame ("TALB");
		set => SetTextFrameProperty ("TALB", value, Album);
	}

	/// <inheritdoc/>
	public override string? Year {
		get => NormalizeYear (Version == 4 ? GetTextFrame ("TDRC") : GetTextFrame ("TYER"));
		set {
			if (IsWriteBack (value, Year))
				return;
			SetDateFrame (Version == 4 ? "TDRC" : "TYER", value, Version == 4, keepMatchingYear: Version == 4);
		}
	}

	/// <inheritdoc/>
	/// <remarks>
	/// ID3v2.4 TDRC is a timestamp (yyyy-MM-ddTHH:mm:ss, precision may be reduced).
	/// https://id3.org/id3v2.4.0-structure says timestamps are UTC. iTunes appends Z.
	/// For v2.4, copy returns NormalizeReleaseTimestamp of TDRC. That keeps any string
	/// that starts with four digits, including values that are not the strict timestamp
	/// grammar. Anything else copies the four-digit year.
	/// </remarks>
	private protected override string? CopyableDate {
		get {
			if (Version == 4) {
				var recorded = NormalizeReleaseTimestamp (GetTextFrame ("TDRC"));
				if (recorded is not null)
					return recorded;
			}

			return Year;
		}
	}

	/// <inheritdoc/>
	/// <remarks>
	/// In ID3v2.4, uses the TDOR (Original Release Time) frame.
	/// In ID3v2.3, uses the TORY (Original Release Year) frame.
	/// When reading, falls back to the other version's frame if the primary is missing or holds no date.
	/// Writing back the value already read changes nothing. Any other set, or a clear, removes both
	/// frames, then writes the frame for this version.
	/// </remarks>
	public override string? OriginalReleaseDate {
		get {
			// TDOR is an ID3v2.4 timestamp. TORY uses the four-digit TYER form.
			// A primary frame that holds no date (empty or invalid) does not hide the other one,
			// so a write-back of the value read cannot clear a date that is still there.
			if (Version == 4)
				return NormalizeReleaseTimestamp (GetTextFrame ("TDOR")) ?? NormalizeYear (GetTextFrame ("TORY"));

			return NormalizeYear (GetTextFrame ("TORY")) ?? NormalizeReleaseTimestamp (GetTextFrame ("TDOR"));
		}
		set {
			// The value read changes nothing, in a copy too: in a v2.3 tag, TDOR beside TORY is the only
			// place the month and day live (TORY holds the year, ID3v2.3 §4.2.1).
			if (IsValueRead (value, OriginalReleaseDate))
				return;
			SetDateFrame (
				Version == 4 ? "TDOR" : "TORY",
				value,
				Version == 4,
				keepMatchingYear: false,
				alsoClear: Version == 4 ? "TORY" : "TDOR");
		}
	}

	/// <inheritdoc/>
	public override string? Comment {
		get => GetComment ();
		set {
			if (!IsWriteBack (value, Comment))
				SetComment (value);
		}
	}

	/// <summary>
	/// Gets the list of comment frames in this tag.
	/// </summary>
	public IReadOnlyList<CommentFrame> Comments => _comments;

	/// <summary>
	/// Gets the list of user-defined text frames (TXXX) in this tag.
	/// </summary>
	public IReadOnlyList<UserTextFrame> UserTextFrames => _userTextFrames;

	/// <summary>
	/// Gets the list of lyrics frames (USLT) in this tag.
	/// </summary>
	public IReadOnlyList<LyricsFrame> LyricsFrames => _lyricsFrames;

	/// <summary>
	/// Gets the list of unique file identifier frames (UFID) in this tag.
	/// </summary>
	public IReadOnlyList<UniqueFileIdFrame> UniqueFileIdFrames => _uniqueFileIdFrames;

	/// <summary>
	/// Gets the list of popularimeter frames (POPM) in this tag.
	/// </summary>
	public IReadOnlyList<PopularimeterFrame> PopularimeterFrames => _popularimeterFrames;

	/// <summary>
	/// Gets or sets the rating (0-255) for the default email identifier.
	/// </summary>
	/// <remarks>
	/// Uses the first POPM frame if multiple exist.
	/// Setting creates a new POPM frame with a default email if none exists.
	/// </remarks>
	public byte? Rating {
		get => _popularimeterFrames.Count > 0 ? _popularimeterFrames[0].Rating : null;
		set {
			if (value is null) {
				ClearPlaced (_popularimeterFrames);
				DropUnread ("POPM");
				return;
			}
			if (_popularimeterFrames.Count == 0)
				AddPlaced (_popularimeterFrames, new PopularimeterFrame ("no@email", value.Value, 0));
			else
				_popularimeterFrames[0].Rating = value.Value;
		}
	}

	/// <summary>
	/// Gets or sets the play count for the default email identifier.
	/// </summary>
	/// <remarks>
	/// Uses the first POPM frame if multiple exist.
	/// Setting creates a new POPM frame with a default email if none exists.
	/// </remarks>
	public ulong? PlayCount {
		get => _popularimeterFrames.Count > 0 ? _popularimeterFrames[0].PlayCount : null;
		set {
			if (value is null) {
				if (_popularimeterFrames.Count > 0)
					_popularimeterFrames[0].PlayCount = 0;
				return;
			}
			if (_popularimeterFrames.Count == 0)
				AddPlaced (_popularimeterFrames, new PopularimeterFrame ("no@email", 0, value.Value));
			else
				_popularimeterFrames[0].PlayCount = value.Value;
		}
	}

	/// <summary>
	/// Gets the popularimeter frame for a specific email identifier.
	/// </summary>
	/// <param name="email">The email identifier.</param>
	/// <returns>The popularimeter frame, or null if not found.</returns>
	public PopularimeterFrame? GetPopularimeter (string email)
	{
		for (var i = 0; i < _popularimeterFrames.Count; i++) {
			if (string.Equals (_popularimeterFrames[i].Email, email, StringComparison.OrdinalIgnoreCase))
				return _popularimeterFrames[i];
		}
		return null;
	}

	/// <summary>
	/// Sets or adds a popularimeter frame for a specific email identifier.
	/// </summary>
	/// <param name="email">The email identifier.</param>
	/// <param name="rating">The rating value (0-255).</param>
	/// <param name="playCount">The play count (optional).</param>
	public void SetPopularimeter (string email, byte rating, ulong playCount = 0)
	{
		for (var i = 0; i < _popularimeterFrames.Count; i++) {
			if (string.Equals (_popularimeterFrames[i].Email, email, StringComparison.OrdinalIgnoreCase)) {
				_popularimeterFrames[i].Rating = rating;
				_popularimeterFrames[i].PlayCount = playCount;
				return;
			}
		}
		AddPlaced (_popularimeterFrames, new PopularimeterFrame (email, rating, playCount));
	}

	/// <summary>
	/// Gets the list of URL frames (W*** except WXXX) in this tag.
	/// </summary>
	public IReadOnlyList<UrlFrame> UrlFrames => _urlFrames;

	/// <summary>
	/// Gets the list of user-defined URL frames (WXXX) in this tag.
	/// </summary>
	public IReadOnlyList<UserUrlFrame> UserUrlFrames => _userUrlFrames;

	/// <summary>
	/// Gets the list of synchronized lyrics frames (SYLT) in this tag.
	/// </summary>
	public IReadOnlyList<SyncLyricsFrame> SyncLyricsFrames => _syncLyricsFrames;

	/// <summary>
	/// Gets the list of general encapsulated object frames (GEOB) in this tag.
	/// </summary>
	public IReadOnlyList<GeneralObjectFrame> GeneralObjectFrames => _generalObjectFrames;

	/// <summary>
	/// Gets the list of private frames (PRIV) in this tag.
	/// </summary>
	public IReadOnlyList<PrivateFrame> PrivateFrames => _privateFrames;

	/// <summary>
	/// Gets the list of chapter frames (CHAP) in this tag.
	/// </summary>
	/// <remarks>
	/// CHAP frames define chapters within audio content, commonly used in podcasts and audiobooks.
	/// Each chapter has a unique element ID, time range, and optional title.
	/// </remarks>
	public IReadOnlyList<ChapterFrame> ChapterFrames => _chapterFrames;

	/// <summary>
	/// Gets the list of table of contents frames (CTOC) in this tag.
	/// </summary>
	/// <remarks>
	/// CTOC frames define the structure of chapters. A tag typically has one top-level CTOC
	/// that references CHAP frames by their element IDs.
	/// </remarks>
	public IReadOnlyList<TableOfContentsFrame> TableOfContentsFrames => _tableOfContentsFrames;

	/// <summary>
	/// Gets the URL for a specific frame ID.
	/// </summary>
	/// <param name="frameId">The frame ID (e.g., "WOAR", "WPUB").</param>
	/// <returns>The URL, or null if not found.</returns>
#pragma warning disable CA1055 // URI return type - ID3v2 URLs may be malformed
	public string? GetUrl (string frameId)
#pragma warning restore CA1055
	{
		for (var i = 0; i < _urlFrames.Count; i++) {
			if (_urlFrames[i].Id == frameId)
				return _urlFrames[i].Url;
		}
		return null;
	}

	/// <summary>
	/// Sets or adds a URL frame.
	/// </summary>
	/// <param name="frameId">The frame ID (e.g., "WOAR", "WPUB").</param>
	/// <param name="url">The URL, or null to remove the frame. Characters outside ISO-8859-1 are written
	/// percent-encoded as UTF-8 (RFC 3987 §3.1); characters U+0080 to U+00FF stay ISO-8859-1 bytes. A read of the file
	/// returns the encoded form.</param>
#pragma warning disable CA1054 // URI parameter - ID3v2 URLs may be malformed
	public void SetUrl (string frameId, string? url)
#pragma warning restore CA1054
	{
		DropUnread (frameId);
		for (var i = 0; i < _urlFrames.Count; i++) {
			if (_urlFrames[i].Id == frameId) {
				if (string.IsNullOrEmpty (url)) {
					Unplace (_urlFrames[i]);
					_urlFrames.RemoveAt (i);
				} else {
					_urlFrames[i].Url = url!;
				}
				return;
			}
		}
		if (!string.IsNullOrEmpty (url))
			AddPlaced (_urlFrames, new UrlFrame (frameId, url!));
	}

	/// <summary>
	/// Gets a user-defined URL by description.
	/// </summary>
	/// <param name="description">The URL description.</param>
	/// <returns>The URL, or null if not found.</returns>
#pragma warning disable CA1055 // URI return type - ID3v2 URLs may be malformed
	public string? GetUserUrl (string description)
#pragma warning restore CA1055
	{
		for (var i = 0; i < _userUrlFrames.Count; i++) {
			if (string.Equals (_userUrlFrames[i].Description, description, StringComparison.OrdinalIgnoreCase))
				return _userUrlFrames[i].Url;
		}
		return null;
	}

	/// <summary>
	/// Sets or adds a user-defined URL.
	/// </summary>
	/// <param name="description">The URL description.</param>
	/// <param name="url">The URL, or null to remove the frame. Characters outside ISO-8859-1 are written
	/// percent-encoded as UTF-8 (RFC 3987 §3.1); characters U+0080 to U+00FF stay ISO-8859-1 bytes. A read of the file
	/// returns the encoded form.</param>
#pragma warning disable CA1054 // URI parameter - ID3v2 URLs may be malformed
	public void SetUserUrl (string description, string? url)
#pragma warning restore CA1054
	{
		for (var i = 0; i < _userUrlFrames.Count; i++) {
			if (string.Equals (_userUrlFrames[i].Description, description, StringComparison.OrdinalIgnoreCase)) {
				if (url is null) {
					Unplace (_userUrlFrames[i]);
					_userUrlFrames.RemoveAt (i);
				} else {
					_userUrlFrames[i].Url = url;
				}
				return;
			}
		}
		if (url is not null)
			AddPlaced (_userUrlFrames, new UserUrlFrame (url, description));
	}

	/// <inheritdoc/>
	public override string? Genre {
		get {
			// An empty first value reads "", like every other text frame, so writing it back keeps the frame.
			var raw = GetTextFrame ("TCON");
			return raw is { Length: 0 } ? raw : ResolveGenreDisplay (raw, Version);
		}
		set => SetTextFrameProperty ("TCON", value, Genre);
	}

	/// <inheritdoc/>
	public override uint? Track {
		get {
			var trackStr = GetTextFrame ("TRCK");
			if (string.IsNullOrEmpty (trackStr))
				return null;

			// Handle "5/12" format
#if NETSTANDARD2_0
			var slashIndex = trackStr!.IndexOf ('/');
#else
			var slashIndex = trackStr!.IndexOf ('/', StringComparison.Ordinal);
#endif
			if (slashIndex > 0)
				trackStr = trackStr.Substring (0, slashIndex);

			return uint.TryParse (trackStr, out var track) ? track : null;
		}
		set => SetNumberOrTotal ("TRCK", total: false, value, Track);
	}

	/// <inheritdoc/>
	public override string? AlbumArtist {
		get => GetTextFrame ("TPE2");
		set => SetTextFrameProperty ("TPE2", value, AlbumArtist);
	}

	/// <inheritdoc/>
	public override uint? DiscNumber {
		get {
			var discStr = GetTextFrame ("TPOS");
			if (string.IsNullOrEmpty (discStr))
				return null;

			// Handle "2/3" format
#if NETSTANDARD2_0
			var slashIndex = discStr!.IndexOf ('/');
#else
			var slashIndex = discStr!.IndexOf ('/', StringComparison.Ordinal);
#endif
			if (slashIndex > 0)
				discStr = discStr.Substring (0, slashIndex);

			return uint.TryParse (discStr, out var disc) ? disc : null;
		}
		set => SetNumberOrTotal ("TPOS", total: false, value, DiscNumber);
	}

	/// <inheritdoc/>
	public override string? Composer {
		get => GetTextFrame ("TCOM");
		set => SetTextFrameProperty ("TCOM", value, Composer);
	}

	/// <inheritdoc/>
	public override uint? BeatsPerMinute {
		get {
			var bpmStr = GetTextFrame ("TBPM");
			if (string.IsNullOrEmpty (bpmStr))
				return null;
			return uint.TryParse (bpmStr, out var bpm) ? bpm : null;
		}
		set => SetTextFrame ("TBPM", value?.ToString (System.Globalization.CultureInfo.InvariantCulture));
	}

	/// <inheritdoc/>
	public override string? Conductor {
		get => GetTextFrame ("TPE3");
		set => SetTextFrameProperty ("TPE3", value, Conductor);
	}

	/// <inheritdoc/>
	public override string? Copyright {
		get => GetTextFrame ("TCOP");
		set => SetTextFrameProperty ("TCOP", value, Copyright);
	}

	/// <inheritdoc/>
	public override bool IsCompilation {
		get => GetTextFrame ("TCMP") == "1";
		set {
			if (value)
				SetTextFrame ("TCMP", "1");
			else
				SetTextFrame ("TCMP", null);
		}
	}

	/// <inheritdoc/>
	/// <remarks>
	/// Reads from Apple's proprietary WFED frame used for podcast feeds.
	/// </remarks>
	public override string? PodcastFeedUrl {
		get {
			// The first frame that holds a URL: an empty one ahead of it names no feed.
			string? first = null;
			for (var i = 0; i < _urlFrames.Count; i++) {
				if (_urlFrames[i].Id != "WFED")
					continue;
				if (_urlFrames[i].Url.Length > 0)
					return _urlFrames[i].Url;
				first ??= _urlFrames[i].Url;
			}
			return first;
		}
		set {
			if (IsWriteBack (value, PodcastFeedUrl))
				return;
			// A change leaves one WFED frame: a second one would show its old URL to a reader that takes the last,
			// and to this one after a clear.
			var kept = false;
			RemoveAllPlaced (_urlFrames, f => {
				if (f.Id != "WFED")
					return false;
				var extra = kept;
				kept = true;
				return extra;
			});
			SetUrl ("WFED", value);
		}
	}

	/// <inheritdoc/>
	public override string? Isrc {
		get => GetTextFrame ("TSRC");
		set => SetTextFrameProperty ("TSRC", value, Isrc);
	}

	/// <inheritdoc/>
	public override string? Publisher {
		get => GetTextFrame ("TPUB");
		set => SetTextFrameProperty ("TPUB", value, Publisher);
	}

	/// <inheritdoc/>
	public override string? EncodedBy {
		get => GetTextFrame ("TENC");
		set => SetTextFrameProperty ("TENC", value, EncodedBy);
	}

	/// <inheritdoc/>
	public override string? EncoderSettings {
		get => GetTextFrame ("TSSE");
		set => SetTextFrameProperty ("TSSE", value, EncoderSettings);
	}

	/// <inheritdoc/>
	public override string? Grouping {
		get => GetTextFrame ("TIT1");
		set => SetTextFrameProperty ("TIT1", value, Grouping);
	}

	/// <inheritdoc/>
	public override string? Subtitle {
		get => GetTextFrame ("TIT3");
		set => SetTextFrameProperty ("TIT3", value, Subtitle);
	}

	/// <inheritdoc/>
	public override string? DiscSubtitle {
		get => GetVersionedTextOrUserText ("TSST", "DISCSUBTITLE");
		set => SetVersionedTextOrUserText ("TSST", "DISCSUBTITLE", value, DiscSubtitle);
	}

	/// <inheritdoc/>
	public override string? Remixer {
		get => GetTextFrame ("TPE4");
		set => SetTextFrameProperty ("TPE4", value, Remixer);
	}

	/// <inheritdoc/>
	public override string? InitialKey {
		get => GetTextFrame ("TKEY");
		set => SetTextFrameProperty ("TKEY", value, InitialKey);
	}

	/// <inheritdoc/>
	public override string? Mood {
		get => GetVersionedTextOrUserText ("TMOO", "MOOD");
		set => SetVersionedTextOrUserText ("TMOO", "MOOD", value, Mood);
	}

	/// <inheritdoc/>
	public override string? MediaType {
		get => GetTextFrame ("TMED");
		set => SetTextFrameProperty ("TMED", value, MediaType);
	}

	/// <inheritdoc/>
	public override string? Language {
		get => GetTextFrame ("TLAN");
		set => SetTextFrameProperty ("TLAN", value, Language);
	}

	/// <inheritdoc/>
	public override string? Barcode {
		get => GetUserText ("BARCODE");
		set => SetUserTextProperty ("BARCODE", value, Barcode);
	}

	/// <inheritdoc/>
	public override string? CatalogNumber {
		get => GetUserText ("CATALOGNUMBER");
		set => SetUserTextProperty ("CATALOGNUMBER", value, CatalogNumber);
	}

	/// <inheritdoc/>
	/// <remarks>The TSOA frame in every version, XSOA read as a fallback (see <see cref="GetSortFrame"/>).</remarks>
	public override string? AlbumSort {
		get => GetSortFrame ("TSOA", "XSOA");
		set => SetSortFrame ("TSOA", "XSOA", value, AlbumSort);
	}

	/// <inheritdoc/>
	/// <remarks>The TSOP frame in every version, XSOP read as a fallback (see <see cref="GetSortFrame"/>).</remarks>
	public override string? ArtistSort {
		get => GetSortFrame ("TSOP", "XSOP");
		set => SetSortFrame ("TSOP", "XSOP", value, ArtistSort);
	}

	/// <inheritdoc/>
	/// <remarks>The TSOT frame in every version, XSOT read as a fallback (see <see cref="GetSortFrame"/>).</remarks>
	public override string? TitleSort {
		get => GetSortFrame ("TSOT", "XSOT");
		set => SetSortFrame ("TSOT", "XSOT", value, TitleSort);
	}

	/// <inheritdoc/>
	public override string? AlbumArtistSort {
		get => GetTextFrame ("TSO2");
		set => SetTextFrameProperty ("TSO2", value, AlbumArtistSort);
	}

	/// <inheritdoc/>
	/// <remarks>
	/// Uses TSOP in every version, XSOP read as a fallback (see <see cref="GetSortFrame"/>). Multiple values are
	/// stored with null separators.
	/// </remarks>
#pragma warning disable CA1819 // Properties should not return arrays - TagLib# API compatibility
	public override string[]? PerformersSort {
		get {
			const string primary = "TSOP";
			const string fallback = "XSOP";
			var values = GetTextFrameValues (primary);
			if (values.Count == 0)
				values = GetTextFrameValues (fallback);
			return values.Count > 0 ? [.. values] : null;
		}
		set {
			const string primary = "TSOP";
			const string fallback = "XSOP";
			if (value is null || value.Length == 0) {
				SetTextFrame (primary, null);
				SetTextFrame (fallback, null);
				return;
			}
			// Writing back the list read changes nothing (Tag.IsWriteBack, #136), so XSOP stays where a file has it.
			if (!IsCopying && PerformersSort is { } held && held.SequenceEqual (value, StringComparer.Ordinal))
				return;
			var fallbackPlace = FirstPlace (_frames, f => f.Id == fallback);
			SetTextFrame (fallback, null);
			// Join with null separator for multi-value support
			SetTextFrame (primary, string.Join (MultiValueSeparator (primary), value), fallbackPlace);
		}
	}

	/// <inheritdoc/>
	/// <remarks>
	/// Uses the TSO2 (Album Artist sort order) frame. Multiple values are stored
	/// with null separators per ID3v2.4 spec. TSO2 is an iTunes extension.
	/// </remarks>
	public override string[]? AlbumArtistsSort {
		get {
			var values = GetTextFrameValues ("TSO2");
			return values.Count > 0 ? [.. values] : null;
		}
		set {
			if (value is null || value.Length == 0) {
				SetTextFrame ("TSO2", null);
				return;
			}
			// Join with null separator for ID3v2.4 multi-value support
			SetTextFrame ("TSO2", string.Join (MultiValueSeparator ("TSO2"), value));
		}
	}

	/// <inheritdoc/>
	/// <remarks>
	/// Uses the TSOC (Composer sort order) frame. Multiple values are stored
	/// with null separators per ID3v2.4 spec. TSOC is an iTunes extension.
	/// </remarks>
	public override string[]? ComposersSort {
		get {
			var values = GetTextFrameValues ("TSOC");
			return values.Count > 0 ? [.. values] : null;
		}
		set {
			if (value is null || value.Length == 0) {
				SetTextFrame ("TSOC", null);
				return;
			}
			// Join with null separator for ID3v2.4 multi-value support
			SetTextFrame ("TSOC", string.Join (MultiValueSeparator ("TSOC"), value));
		}
	}
#pragma warning restore CA1819

	/// <inheritdoc/>
	public override uint? TotalTracks {
		get {
			var trackStr = GetTextFrame ("TRCK");
			if (string.IsNullOrEmpty (trackStr))
				return null;

#if NETSTANDARD2_0
			var slashIndex = trackStr!.IndexOf ('/');
#else
			var slashIndex = trackStr!.IndexOf ('/', StringComparison.Ordinal);
#endif
			if (slashIndex >= 0) {
				var totalPart = trackStr.Substring (slashIndex + 1);
				if (uint.TryParse (totalPart, out var total))
					return total;
			}
			return null;
		}
		set => SetNumberOrTotal ("TRCK", total: true, value, TotalTracks);
	}

	/// <inheritdoc/>
	public override uint? TotalDiscs {
		get {
			var discStr = GetTextFrame ("TPOS");
			if (string.IsNullOrEmpty (discStr))
				return null;

#if NETSTANDARD2_0
			var slashIndex = discStr!.IndexOf ('/');
#else
			var slashIndex = discStr!.IndexOf ('/', StringComparison.Ordinal);
#endif
			if (slashIndex >= 0) {
				var totalPart = discStr.Substring (slashIndex + 1);
				if (uint.TryParse (totalPart, out var total))
					return total;
			}
			return null;
		}
		set => SetNumberOrTotal ("TPOS", total: true, value, TotalDiscs);
	}

	// Writes one part of TRCK or TPOS: the text in front of the first '/' of the value read, or the text behind it. The
	// rule is the one the APEv2 "Track" item has (ApeTag.NumberAndTotal). The other part keeps its text, a number or
	// not. A total with no number is "/total": the ID3v2 frames documents define the total only as an extension of the
	// number, and a number nobody set is not written. Setting a part to the number it reads changes nothing, except in
	// a CopyTo, which writes the digits. Null removes the text of its part. A change leaves one frame holding one
	// value, as every text setter does: a second frame of the ID, one that could not be read, and the strings around
	// the value read all go. Null for a part with no text changes nothing only when there is none of those to remove.
	void SetNumberOrTotal (string frameId, bool total, uint? value, uint? current)
	{
		var raw = GetRawTextFrame (frameId) ?? "";
		// The value read is the first that is not empty, as FirstTextValue finds it.
		var start = 0;
		while (start < raw.Length && raw[start] == '\0')
			start++;
		var end = raw.IndexOf ('\0', start);
		if (end < 0)
			end = raw.Length;
		var read = raw.Substring (start, end - start);
#if NETSTANDARD2_0
		var slash = read.IndexOf ('/');
#else
		var slash = read.IndexOf ('/', StringComparison.Ordinal);
#endif
		var number = slash < 0 ? read : read.Substring (0, slash);
		var rest = slash < 0 ? "" : read.Substring (slash + 1);
		if (value is null ? (total ? rest : number).Length == 0 && read.Length == raw.Length && HoldsNoOtherFrame (frameId) : IsWriteBack (value, current))
			return;

		var part = value?.ToString (System.Globalization.CultureInfo.InvariantCulture) ?? "";
		if (total)
			rest = part;
		else
			number = part;
		// A total has a separator in front of it. One with no total behind it stays when only the number is set.
		// With nothing left of the value read the frame goes (SetTextFrame removes it for an empty text).
		var separator = rest.Length > 0 || (!total && slash >= 0 && number.Length > 0);
		SetTextFrame (frameId, number + (separator ? "/" : "") + rest);
	}

	// Whether the tag holds at most one text frame of this ID and none of it that could not be read.
	bool HoldsNoOtherFrame (string frameId)
	{
		var frames = 0;
		for (var i = 0; i < _frames.Count; i++) {
			if (_frames[i].Id == frameId)
				frames++;
		}

		for (var i = 0; i < _unreadFrames.Count; i++) {
			if (_unreadFrames[i].Id == frameId)
				return false;
		}

		return frames <= 1;
	}

	/// <inheritdoc/>
	public override string? Lyrics {
		get => GetLyrics ();
		set {
			if (!IsWriteBack (value, Lyrics))
				SetLyrics (value);
		}
	}

	/// <inheritdoc/>
	public override string? ReplayGainTrackGain {
		get => GetUserText ("REPLAYGAIN_TRACK_GAIN");
		set => SetUserTextProperty ("REPLAYGAIN_TRACK_GAIN", value, ReplayGainTrackGain);
	}

	/// <inheritdoc/>
	public override string? ReplayGainTrackPeak {
		get => GetUserText ("REPLAYGAIN_TRACK_PEAK");
		set => SetUserTextProperty ("REPLAYGAIN_TRACK_PEAK", value, ReplayGainTrackPeak);
	}

	/// <inheritdoc/>
	public override string? ReplayGainAlbumGain {
		get => GetUserText ("REPLAYGAIN_ALBUM_GAIN");
		set => SetUserTextProperty ("REPLAYGAIN_ALBUM_GAIN", value, ReplayGainAlbumGain);
	}

	/// <inheritdoc/>
	public override string? ReplayGainAlbumPeak {
		get => GetUserText ("REPLAYGAIN_ALBUM_PEAK");
		set => SetUserTextProperty ("REPLAYGAIN_ALBUM_PEAK", value, ReplayGainAlbumPeak);
	}

	/// <inheritdoc/>
	public override string? R128TrackGain {
		get => GetUserText ("R128_TRACK_GAIN");
		set => SetUserTextProperty ("R128_TRACK_GAIN", value, R128TrackGain);
	}

	/// <inheritdoc/>
	public override string? R128AlbumGain {
		get => GetUserText ("R128_ALBUM_GAIN");
		set => SetUserTextProperty ("R128_ALBUM_GAIN", value, R128AlbumGain);
	}

	/// <inheritdoc/>
	/// <remarks>
	/// The same field as <see cref="MusicBrainzRecordingId"/>: the UFID frame owned by "http://musicbrainz.org", where
	/// Picard stores the recording ID (#364).
	/// </remarks>
	public override string? MusicBrainzTrackId {
		get => MusicBrainzRecordingId;
		set => MusicBrainzRecordingId = value;
	}

	/// <inheritdoc/>
	public override string? MusicBrainzReleaseId {
		get => GetPicardUserText ("MusicBrainz Album Id", "MUSICBRAINZ_ALBUMID");
		set => SetPicardUserText ("MusicBrainz Album Id", "MUSICBRAINZ_ALBUMID", value, MusicBrainzReleaseId);
	}

	/// <inheritdoc/>
	public override string? MusicBrainzArtistId {
		get => GetPicardUserText ("MusicBrainz Artist Id", "MUSICBRAINZ_ARTISTID");
		set => SetPicardUserText ("MusicBrainz Artist Id", "MUSICBRAINZ_ARTISTID", value, MusicBrainzArtistId);
	}

	/// <inheritdoc/>
	public override string? MusicBrainzReleaseGroupId {
		get => GetPicardUserText ("MusicBrainz Release Group Id", "MUSICBRAINZ_RELEASEGROUPID");
		set => SetPicardUserText ("MusicBrainz Release Group Id", "MUSICBRAINZ_RELEASEGROUPID", value, MusicBrainzReleaseGroupId);
	}

	/// <inheritdoc/>
	public override string? MusicBrainzAlbumArtistId {
		get => GetPicardUserText ("MusicBrainz Album Artist Id", "MUSICBRAINZ_ALBUMARTISTID");
		set => SetPicardUserText ("MusicBrainz Album Artist Id", "MUSICBRAINZ_ALBUMARTISTID", value, MusicBrainzAlbumArtistId);
	}

	/// <inheritdoc/>
	public override string? MusicBrainzWorkId {
		get => GetUserText ("MusicBrainz Work Id");
		set => SetUserTextProperty ("MusicBrainz Work Id", value, MusicBrainzWorkId);
	}

	/// <inheritdoc/>
	public override string? MusicBrainzDiscId {
		get => GetUserText ("MusicBrainz Disc Id");
		set => SetUserTextProperty ("MusicBrainz Disc Id", value, MusicBrainzDiscId);
	}

	/// <inheritdoc/>
	public override string? MusicBrainzReleaseStatus {
		get => GetUserText ("MusicBrainz Album Status");
		set => SetUserTextProperty ("MusicBrainz Album Status", value, MusicBrainzReleaseStatus);
	}

	/// <inheritdoc/>
	public override string? MusicBrainzReleaseType {
		get => GetUserText ("MusicBrainz Album Type");
		set => SetUserTextProperty ("MusicBrainz Album Type", value, MusicBrainzReleaseType);
	}

	/// <inheritdoc/>
	public override string? MusicBrainzReleaseCountry {
		get => GetUserText ("MusicBrainz Album Release Country");
		set => SetUserTextProperty ("MusicBrainz Album Release Country", value, MusicBrainzReleaseCountry);
	}

	/// <inheritdoc/>
	public override string? ComposerSort {
		get => GetTextFrame ("TSOC");
		set => SetTextFrameProperty ("TSOC", value, ComposerSort);
	}

	/// <inheritdoc/>
	/// <remarks>
	/// Uses TDTG in ID3v2.4 and TXXX:DATETAGGED in ID3v2.3 (falling back to the other on read) (#271).
	/// </remarks>
	public override string? DateTagged {
		get => GetVersionedTextOrUserText ("TDTG", "DATETAGGED");
		set => SetVersionedTextOrUserText ("TDTG", "DATETAGGED", value, DateTagged);
	}

	/// <inheritdoc/>
	public override string? Description {
		get => GetUserText ("DESCRIPTION");
		set => SetUserTextProperty ("DESCRIPTION", value, Description);
	}

	/// <inheritdoc/>
	public override string? AmazonId {
		get => GetUserText ("ASIN");
		set => SetUserTextProperty ("ASIN", value, AmazonId);
	}

	/// <inheritdoc/>
	public override string? AcoustIdId {
		get => GetPicardUserText ("Acoustid Id", "ACOUSTID_ID");
		set => SetPicardUserText ("Acoustid Id", "ACOUSTID_ID", value, AcoustIdId);
	}

	/// <inheritdoc/>
	public override string? AcoustIdFingerprint {
		get => GetPicardUserText ("Acoustid Fingerprint", "ACOUSTID_FINGERPRINT");
		set => SetPicardUserText ("Acoustid Fingerprint", "ACOUSTID_FINGERPRINT", value, AcoustIdFingerprint);
	}

	/// <inheritdoc/>
	public override string? Work {
		get => GetUserText ("WORK");
		set => SetUserTextProperty ("WORK", value, Work);
	}

	/// <inheritdoc/>
	/// <remarks>
	/// Reads from Apple's MVNM frame first, then falls back to TXXX:MOVEMENT when MVNM is missing or empty.
	/// Writing back the value already read changes nothing. Any other write stores the same value in both,
	/// and a clear removes both.
	/// </remarks>
	public override string? Movement {
		get {
			var apple = GetTextFrame ("MVNM");
			if (!string.IsNullOrEmpty (apple))
				return apple;
			var user = GetUserText ("MOVEMENT");
			return string.IsNullOrEmpty (user) ? apple ?? user : user;
		}
		set {
			if (IsWriteBack (value, Movement))
				return;
			SetTextFrame ("MVNM", value);
			SetUserText ("MOVEMENT", value);
		}
	}

	/// <inheritdoc/>
	/// <remarks>
	/// Reads from Apple's MVIN frame first (index part), then falls back to TXXX:MOVEMENTNUMBER.
	/// Writing back the value already read changes nothing. Any other write updates MVIN and the
	/// TXXX field together so the other half of MVIN is kept.
	/// </remarks>
	public override uint? MovementNumber {
		get {
			// Check Apple's MVIN frame first (format: "index" or "index/total")
			var mvin = GetTextFrame ("MVIN");
			if (!string.IsNullOrEmpty (mvin)) {
				var index = mvin!.Split ('/')[0];
				if (uint.TryParse (index, out var num))
					return num;
			}
			// Fall back to TXXX:MOVEMENTNUMBER
			var value = GetUserText ("MOVEMENTNUMBER");
			return uint.TryParse (value, out var result) ? result : null;
		}
		set {
			if (IsWriteBack (value, MovementNumber))
				return;
			var total = MovementTotal;
			SetUserText ("MOVEMENTNUMBER", value?.ToString (CultureInfo.InvariantCulture));
			if (total is not null)
				SetUserText ("MOVEMENTTOTAL", total.Value.ToString (CultureInfo.InvariantCulture));
			WriteMovementIndex (value, total);
		}
	}

	/// <inheritdoc/>
	/// <remarks>
	/// Reads from Apple's MVIN frame first (total part), then falls back to TXXX:MOVEMENTTOTAL.
	/// Writing back the value already read changes nothing. Any other write updates MVIN and the
	/// TXXX field together so the index half of MVIN is kept.
	/// </remarks>
	public override uint? MovementTotal {
		get {
			// Check Apple's MVIN frame first (format: "index/total")
			var mvin = GetTextFrame ("MVIN");
			if (!string.IsNullOrEmpty (mvin)) {
				var parts = mvin!.Split ('/');
				if (parts.Length > 1 && uint.TryParse (parts[1], out var num))
					return num;
			}
			// Fall back to TXXX:MOVEMENTTOTAL
			var value = GetUserText ("MOVEMENTTOTAL");
			return uint.TryParse (value, out var result) ? result : null;
		}
		set {
			if (IsWriteBack (value, MovementTotal))
				return;
			var number = MovementNumber;
			SetUserText ("MOVEMENTTOTAL", value?.ToString (CultureInfo.InvariantCulture));
			if (number is not null)
				SetUserText ("MOVEMENTNUMBER", number.Value.ToString (CultureInfo.InvariantCulture));
			WriteMovementIndex (number, value);
		}
	}

	/// <summary>
	/// Stores the movement index in MVIN. A null index removes MVIN; the total then lives
	/// only in TXXX:MOVEMENTTOTAL, which the getter already reads.
	/// </summary>
	void WriteMovementIndex (uint? number, uint? total)
	{
		if (number is null) {
			SetTextFrame ("MVIN", null);
			return;
		}

		var index = number.Value.ToString (CultureInfo.InvariantCulture);
		SetTextFrame ("MVIN", total is null
			? index
			: index + "/" + total.Value.ToString (CultureInfo.InvariantCulture));
	}

	/// <summary>
	/// Gets or sets the roles of the performers.
	/// </summary>
	/// <remarks>
	/// <para>
	/// This is a parallel array to the <see cref="Performers"/> list. Each element
	/// describes the role of the corresponding performer at the same index.
	/// For example, if Performers = ["John", "Jane"], PerformersRole might be ["vocals", "guitar"].
	/// </para>
	/// <para>
	/// The getter returns roles from the TMCL (Musician Credits List) frame.
	/// The setter combines roles with the current Performers to create role-person pairs.
	/// For full control over TMCL content, use <see cref="InvolvedPeopleFrames"/> directly.
	/// </para>
	/// <para>
	/// ID3v2.3 has one involved-people list, IPLS, for musicians and technicians alike (https://id3.org/id3v2.3.0
	/// §4.4), and a tag written as v2.3 puts every pair of its TIPL, TMCL and IPLS frames into it. So in a v2.2 or v2.3
	/// tag the getter returns the roles of every involved-people frame, in order, which is what that IPLS reads back as,
	/// and the setter replaces them all.
	/// </para>
	/// </remarks>
#pragma warning disable CA1819 // Properties should not return arrays - TagLib# API compatibility
	public override string[]? PerformersRole {
		get {
			// Return cached value if valid
			if (_performersRoleCacheValid)
				return _performersRoleCache;

			var tmcl = Version >= 4
				? GetInvolvedPeopleFrame ("TMCL")
				: WrittenInvolvedPeople (Id3v2Version.V23) is [var list] ? list : null;
			if (tmcl is null || tmcl.Count == 0) {
				_performersRoleCache = null;
				_performersRoleCacheValid = true;
				return null;
			}

			var pairs = tmcl.Pairs;
			var roles = new string[pairs.Count];
			for (var i = 0; i < pairs.Count; i++)
				roles[i] = pairs[i].Role;

			_performersRoleCache = roles;
			_performersRoleCacheValid = true;
			return roles;
		}
		set {
			var match = Version >= 4 ? (Predicate<InvolvedPeopleFrame>)(f => f.Id == "TMCL") : (_ => true);
			InvolvedPeopleFrame? frame = null;
			if (value is { Length: > 0 }) {
				// Validate and construct before mutating existing frames or unread entries.
				frame = new InvolvedPeopleFrame (InvolvedPeopleFrameType.MusicianCredits);
				var artists = PerformerNames ();
				for (var i = 0; i < value.Length; i++) {
					var person = (i < artists.Length) ? artists[i] : "";
					frame.Add (value[i], person);
				}
			}

			RemoveAllPlaced (_unreadFrames, f => Version >= 4 ? f.Id == "TMCL" : f.Id is "TIPL" or "TMCL" or "IPLS");
			InvalidatePerformersRoleCache ();
			ReplacePlaced (_involvedPeopleFrames, match, frame);
		}
	}
#pragma warning restore CA1819

	/// <summary>
	/// The involved-people frames a tag of <paramref name="version"/> writes. ID3v2.4 has TIPL and TMCL
	/// (https://id3.org/id3v2.4.0-frames §4.2.2), and they are written as they are. ID3v2.3 has neither, only IPLS, and
	/// "there may only be one 'IPLS' frame in each tag" (https://id3.org/id3v2.3.0 §4.4), so every pair goes into one
	/// IPLS, in the first frame's encoding: an IPLS read from the file, alone, is written with the bytes it was read from.
	/// </summary>
	List<InvolvedPeopleFrame> WrittenInvolvedPeople (Id3v2Version version) =>
		version == Id3v2Version.V24
		|| _involvedPeopleFrames.Count == 0
		|| (_involvedPeopleFrames.Count == 1 && _involvedPeopleFrames[0].Id == "IPLS")
			? _involvedPeopleFrames
			: [InvolvedPeopleFrame.Merge ("IPLS", _involvedPeopleFrames)];

	/// <summary>
	/// Gets the list of involved people frames (TIPL/TMCL) in this tag.
	/// </summary>
	public IReadOnlyList<InvolvedPeopleFrame> InvolvedPeopleFrames => _involvedPeopleFrames;

	/// <summary>
	/// Gets an involved people frame by ID.
	/// </summary>
	/// <param name="frameId">The frame ID (TIPL or TMCL).</param>
	/// <returns>The frame, or null if not found.</returns>
	public InvolvedPeopleFrame? GetInvolvedPeopleFrame (string frameId)
	{
		for (var i = 0; i < _involvedPeopleFrames.Count; i++) {
			if (_involvedPeopleFrames[i].Id == frameId)
				return _involvedPeopleFrames[i];
		}
		return null;
	}

	/// <summary>
	/// Adds an involved people frame to the tag.
	/// </summary>
	/// <param name="frame">The frame to add.</param>
	public void AddInvolvedPeopleFrame (InvolvedPeopleFrame frame)
	{
#if NETSTANDARD2_0 || NETSTANDARD2_1
		if (frame is null)
			throw new ArgumentNullException (nameof (frame));
#else
		ArgumentNullException.ThrowIfNull (frame);
#endif
		AddPlaced (_involvedPeopleFrames, frame);
		InvalidatePerformersRoleCache ();
	}

	/// <summary>
	/// Removes all involved people frames with the specified ID.
	/// </summary>
	/// <param name="frameId">The frame ID to remove (TIPL or TMCL), or null to remove all.</param>
	public void RemoveInvolvedPeopleFrames (string? frameId = null)
	{
		if (frameId is null)
			ClearPlaced (_involvedPeopleFrames);
		else
			RemoveAllPlaced (_involvedPeopleFrames, f => f.Id == frameId);
		RemoveAllPlaced (_unreadFrames, f => frameId is null ? f.Id is "TIPL" or "TMCL" or "IPLS" : f.Id == frameId);
		InvalidatePerformersRoleCache ();
	}

	/// <inheritdoc/>
	/// <remarks>
	/// Uses a UFID frame with owner "http://musicbrainz.org", where Picard stores the recording ID. A TXXX
	/// "MUSICBRAINZ_TRACKID", which this library wrote before 0.8.0, is read when there is no UFID and is replaced by
	/// the UFID on a set (#364).
	/// </remarks>
	public override string? MusicBrainzRecordingId {
		get => FirstNonEmptyOrFallback (GetUniqueFileId (UniqueFileIdFrame.MusicBrainzOwner)?.IdentifierString, GetUserText (LegacyMusicBrainzTrackId));
		set {
			if (IsWriteBack (value, MusicBrainzRecordingId))
				return;
			var fallbackPlace = FirstPlace (_userTextFrames, f => string.Equals (f.Description, LegacyMusicBrainzTrackId, StringComparison.OrdinalIgnoreCase));
			SetUserText (LegacyMusicBrainzTrackId, null);
			ReplacePlaced (
				_uniqueFileIdFrames,
				f => string.Equals (f.Owner, UniqueFileIdFrame.MusicBrainzOwner, StringComparison.OrdinalIgnoreCase),
				string.IsNullOrEmpty (value) ? null : new UniqueFileIdFrame (UniqueFileIdFrame.MusicBrainzOwner, value!),
				fallbackPlace);
		}
	}

	// The TXXX description this library wrote the MusicBrainz recording ID under before 0.8.0 (#364).
	const string LegacyMusicBrainzTrackId = "MUSICBRAINZ_TRACKID";

	/// <summary>
	/// Initializes a new instance of the <see cref="Id3v2Tag"/> class.
	/// </summary>
	/// <param name="version">The ID3v2 version to use.</param>
	public Id3v2Tag (Id3v2Version version = Id3v2Version.V24)
	{
		Version = (int)version;
	}

	Id3v2Tag (int version)
	{
		Version = version;
	}

	/// <summary>
	/// Reads a frame of an ID this library reads into its list, and returns whether it did: false for an ID no branch
	/// reads, and for a frame its branch rejects (a 1-byte APIC, a POPM with no terminator, an empty TPE1, a TALB with
	/// an invalid encoding byte). The caller keeps either as stored (<see cref="UnreadFrame"/>).
	/// </summary>
	bool ReadFrame (string frameId, ReadOnlySpan<byte> content, Id3v2Version version, InflateBudget budget)
	{
		// Handle text frames (T***) - exclude TXXX (user text) and TIPL/TMCL (involved people)
		// Also handle Apple proprietary text frames (MVNM, MVIN) and ID3v2.3 experimental sort frames (XSOA, XSOP, XSOT) (#271).
		if ((frameId[0] == 'T' && frameId != "TXXX" && frameId != "TIPL" && frameId != "TMCL") ||
			frameId is "MVNM" or "MVIN" or "XSOA" or "XSOP" or "XSOT") {
			var frameResult = TextFrame.Read (frameId, content, version);
			if (frameResult.IsSuccess)
				AddPlaced (_frames, frameResult.Frame!);
			return frameResult.IsSuccess;
		}

		// Handle picture frames (APIC)
		if (frameId == "APIC") {
			var pictureResult = PictureFrame.Read (content, version);
			if (pictureResult.IsSuccess)
				AddPlaced (_pictures, pictureResult.Frame!);
			return pictureResult.IsSuccess;
		}

		// Handle comment frames (COMM)
		if (frameId == "COMM") {
			var commentResult = CommentFrame.Read (content, version);
			if (commentResult.IsSuccess)
				AddPlaced (_comments, commentResult.Frame!);
			return commentResult.IsSuccess;
		}

		// Handle user-defined text frames (TXXX)
		if (frameId == "TXXX") {
			var userTextResult = UserTextFrame.Read (content, version);
			if (userTextResult.IsSuccess)
				AddPlaced (_userTextFrames, userTextResult.Frame!);
			return userTextResult.IsSuccess;
		}

		// Handle lyrics frames (USLT)
		if (frameId == "USLT") {
			var lyricsResult = LyricsFrame.Read (content, version);
			if (lyricsResult.IsSuccess)
				AddPlaced (_lyricsFrames, lyricsResult.Frame!);
			return lyricsResult.IsSuccess;
		}

		// Handle unique file identifier frames (UFID)
		if (frameId == "UFID") {
			var ufidResult = UniqueFileIdFrame.Read (content, version);
			if (ufidResult.IsSuccess)
				AddPlaced (_uniqueFileIdFrames, ufidResult.Frame!);
			return ufidResult.IsSuccess;
		}

		// Handle involved people frames (TIPL, TMCL, IPLS)
		if (frameId is "TIPL" or "TMCL" or "IPLS") {
			var involvedResult = InvolvedPeopleFrame.Read (frameId, content, version);
			if (involvedResult.IsSuccess)
				AddPlaced (_involvedPeopleFrames, involvedResult.Frame!);
			return involvedResult.IsSuccess;
		}

		// Handle popularimeter frames (POPM)
		if (frameId == "POPM") {
			var popmResult = PopularimeterFrame.Read (content, version);
			if (popmResult.IsSuccess)
				AddPlaced (_popularimeterFrames, popmResult.Frame!);
			return popmResult.IsSuccess;
		}

		// Handle user URL frames (WXXX)
		if (frameId == "WXXX") {
			var wxxxResult = UserUrlFrame.Read (content, version);
			if (wxxxResult.IsSuccess)
				AddPlaced (_userUrlFrames, wxxxResult.Frame!);
			return wxxxResult.IsSuccess;
		}

		// Handle standard URL frames (W*** except WXXX)
		if (UrlFrame.IsUrlFrameId (frameId)) {
			var urlResult = UrlFrame.Read (frameId, content, version);
			if (urlResult.IsSuccess)
				AddPlaced (_urlFrames, urlResult.Frame!);
			return urlResult.IsSuccess;
		}

		// Handle synchronized lyrics frames (SYLT)
		if (frameId == "SYLT") {
			var syltResult = SyncLyricsFrame.Read (content, version);
			if (syltResult.IsSuccess)
				AddPlaced (_syncLyricsFrames, syltResult.Frame!);
			return syltResult.IsSuccess;
		}

		// Handle general encapsulated object frames (GEOB)
		if (frameId == "GEOB") {
			var geobResult = GeneralObjectFrame.Read (content, version);
			if (geobResult.IsSuccess)
				AddPlaced (_generalObjectFrames, geobResult.Frame!);
			return geobResult.IsSuccess;
		}

		// Handle private frames (PRIV)
		if (frameId == "PRIV") {
			var privResult = PrivateFrame.Read (content, version);
			if (privResult.IsSuccess)
				AddPlaced (_privateFrames, privResult.Frame!);
			return privResult.IsSuccess;
		}

		// Handle chapter frames (CHAP)
		if (frameId == "CHAP") {
			var chapResult = ChapterFrame.Read (content, version, budget);
			if (chapResult.IsSuccess)
				AddPlaced (_chapterFrames, chapResult.Frame!);
			return chapResult.IsSuccess;
		}

		// Handle table of contents frames (CTOC)
		if (frameId == "CTOC") {
			var ctocResult = TableOfContentsFrame.Read (content, version, budget);
			if (ctocResult.IsSuccess)
				AddPlaced (_tableOfContentsFrames, ctocResult.Frame!);
			return ctocResult.IsSuccess;
		}

		return false;
	}

	/// <summary>
	/// Attempts to read an ID3v2 tag from the provided data.
	/// </summary>
	/// <param name="data">The data to parse.</param>
	/// <returns>A result indicating success, failure, or not found.</returns>
	public static TagReadResult<Id3v2Tag> Read (ReadOnlySpan<byte> data) => Read (data, new InflateBudget ());

	/// <summary>
	/// Reads a tag, inflating its compressed frames within <paramref name="budget"/>, which a file read that parses more
	/// than one tag shares among them (#275).
	/// </summary>
	internal static TagReadResult<Id3v2Tag> Read (ReadOnlySpan<byte> data, InflateBudget budget) => Read (data, budget, into: null);

	/// <summary>
	/// <see cref="Read(ReadOnlySpan{byte}, InflateBudget)"/> into <paramref name="into"/> when it is given: a tag a stack
	/// read reuses for each inner tag (#195), emptied of the frames the last one held, so a stack of many small tags does
	/// not build a tag for each.
	/// </summary>
	static TagReadResult<Id3v2Tag> Read (ReadOnlySpan<byte> data, InflateBudget budget, Id3v2Tag? into)
	{
		var headerResult = Id3v2Header.Read (data);

		if (headerResult.IsNotFound)
			return TagReadResult<Id3v2Tag>.NotFound ();

		if (!headerResult.IsSuccess)
			return TagReadResult<Id3v2Tag>.Failure (headerResult.Error!);

		var header = headerResult.Header;
		var tag = into ?? new Id3v2Tag (header.MajorVersion);
		if (into is not null) {
			into.ClearFrames ();
			into.Version = header.MajorVersion;
		}

		// Determine frame header size based on version
		// v2.2: 6 bytes (3-byte ID + 3-byte size)
		// v2.3/v2.4: 10 bytes (4-byte ID + 4-byte size + 2-byte flags)
		var isV22 = header.MajorVersion == 2;
		var frameHeaderSize = isV22 ? FrameHeaderSizeV22 : FrameHeaderSizeV23;

		// Skip header and get tag data
		var tagData = data.Slice (Id3v2Header.HeaderSize);

		// Limit remaining to actual available data to handle truncated files gracefully.
		// The header may claim a larger size than what's actually present in the data.
		var availableData = data.Length - Id3v2Header.HeaderSize;
		var remaining = (int)Math.Min (header.TagSize, (uint)availableData);
		var storedBodyLength = remaining;

		// v2.3 unsynchronises the whole tag. v2.4 unsynchronises each frame, and the
		// syncsafe size counts the stored bytes, so stripping first would break sizes.
		ReadOnlySpan<byte> frameData;
		ReadOnlySpan<byte> storedBody = default;
		byte[]? unsyncBuffer = null;
		if (header.IsUnsynchronized && header.MajorVersion < 4) {
			storedBody = tagData.Slice (0, storedBodyLength);
			unsyncBuffer = RemoveUnsynchronization (storedBody);
			frameData = unsyncBuffer;
			remaining = unsyncBuffer.Length;
		} else {
			frameData = tagData;
		}

		// Skip extended header if present (not used in v2.2)
		var extHeaderSize = ExtendedHeaderLength (header, frameData, remaining);
		frameData = frameData.Slice (extHeaderSize);
		remaining -= extHeaderSize;

		while (true) {
			var step = NextFrame (frameData, remaining, header.MajorVersion);
			if (step.Kind == FrameStepKind.Stop)
				break;

			if (step.Kind != FrameStepKind.Frame) {
				// A size of 0 is illegal, but the next frame starts after this header, and the frame is kept as
				// stored, as a frame a branch rejects is. A v2.2 frame with no v2.3 ID is stepped over by its size.
				if (step.Kind == FrameStepKind.Empty && step.Id.Length == 4)
					tag.AddPlaced (tag._unreadFrames, new UnreadFrame (step.Id, isV22 ? (byte)0 : frameData[8], isV22 ? (byte)0 : frameData[9], [], header.MajorVersion));
				frameData = frameData.Slice (frameHeaderSize + step.Size);
				remaining -= frameHeaderSize + step.Size;
				continue;
			}

			var frameId = step.Id;
			var frameSize = step.Size;

			// Read frame flags (v2.3/v2.4 only - v2.2 has no flags)
			byte formatFlags = 0;
			if (!isV22)
				formatFlags = frameData[9]; // Format flags in byte 9

			// Parse frame content
			var frameContent = frameData.Slice (frameHeaderSize, frameSize);

			// Process frame flags (v2.3/v2.4 only)
			if (!isV22 && formatFlags != 0) {
				frameContent = ProcessFrameFlags (frameContent, formatFlags, header.MajorVersion, budget);
			}

			// A frame no branch reads, or one its branch rejects, is kept as stored, flags and all, so a save writes it
			// back. A rejected frame goes when the tag writes or removes every frame of its ID (DropUnread).
			// A frame whose flags leave no content (encrypted, not inflating, or past the inflation budget) is rejected by
			// its branch, as every branch rejects empty content, and kept as stored.
			tag._lastPlaced = null;
			if (!tag.ReadFrame (frameId, frameContent, (Id3v2Version)header.MajorVersion, budget)) {
				tag.AddPlaced (tag._unreadFrames, new UnreadFrame (frameId, isV22 ? (byte)0 : frameData[8], formatFlags,
					frameData.Slice (frameHeaderSize, frameSize).ToArray (), header.MajorVersion));
			} else if (IsCompressed (formatFlags, header.MajorVersion) && tag._lastPlaced is { } read
				&& !InUndefinedEncoding (frameId, frameContent, (Id3v2Version)header.MajorVersion)
				&& !EmbedsUndefinedEncoding (read, (Id3v2Version)header.MajorVersion)) {
				// A compressed frame the read decoded is kept as stored too (#277), unless it holds text in an encoding its
				// version does not define, itself or in a frame a CHAP or CTOC embeds, which a save writes again (#255).
				tag._storedFrames[read] = new StoredFrame (frameId, frameData[8], formatFlags, frameData.Slice (frameHeaderSize, frameSize).ToArray (),
					header.MajorVersion, Digest (frameContent));
			}

			// Move to next frame
			var totalFrameSize = frameHeaderSize + frameSize;
			frameData = frameData.Slice (totalFrameSize);
			remaining -= totalFrameSize;
		}

		tag._lastPlaced = null;

		// Check for duplicate ID3v2 tag following this one
		// This can happen when multiple taggers write separate tags to the same file
		// (e.g., WMP writes v2.3, then iTunes writes v2.4)
		// A declared size past the buffer is not tag. Claim only the header plus the
		// frames actually parsed, so the audio that follows a short file is kept.
		// Whole-tag unsync deletes FF 00 pairs, so the de-unsynced end is not a
		// stored offset. Walk those pairs instead of using the buffer length.
		int bytesConsumed;
		var totalSize = header.TotalSizeIn (data);
		if (totalSize > (uint)data.Length) {
			if (unsyncBuffer is null)
				bytesConsumed = data.Length - frameData.Length;
			else {
				var decodedConsumed = unsyncBuffer.Length - frameData.Length;
				if (decodedConsumed < 0)
					decodedConsumed = 0;
				bytesConsumed = Id3v2Header.HeaderSize + StoredBytesForDecodedPrefix (storedBody, decodedConsumed);
			}
		} else
			bytesConsumed = (int)Math.Min (totalSize, (uint)data.Length);
		if (bytesConsumed < Id3v2Header.HeaderSize)
			bytesConsumed = Math.Min (Id3v2Header.HeaderSize, data.Length);

		var hasDuplicateTag = totalSize <= (uint)data.Length && HasDuplicateTagAfter (data, bytesConsumed);

		return TagReadResult<Id3v2Tag>.Success (tag, bytesConsumed, hasDuplicateTag);
	}

	/// <summary>
	/// Checks if there's another ID3v2 tag following the first one.
	/// </summary>
	static bool HasDuplicateTagAfter (ReadOnlySpan<byte> data, int firstTagEnd)
	{
		// Need at least 10 bytes for a valid ID3v2 header
		if (data.Length < firstTagEnd + Id3v2Header.HeaderSize)
			return false;

		var afterFirstTag = data.Slice (firstTagEnd);

		// Check for ID3 magic
		return afterFirstTag.Length >= 3 &&
			   afterFirstTag[0] == 'I' &&
			   afterFirstTag[1] == 'D' &&
			   afterFirstTag[2] == '3';
	}

	/// <summary>
	/// Gets the first value of a text frame by ID.
	/// </summary>
	/// <param name="frameId">The frame ID (e.g., TIT2, TPE1).</param>
	/// <returns>
	/// The first non-empty value, "" when every value is empty, or null when the frame is absent.
	/// A NUL separates values and is not included. A slash is not a separator here.
	/// </returns>
	public string? GetTextFrame (string frameId)
	{
		var text = GetRawTextFrame (frameId);
		if (text is null)
			return null;

		return FirstTextValue (text);
	}

	/// <summary>
	/// Gets the stored frame text, including NUL separators between values.
	/// </summary>
	string? GetRawTextFrame (string frameId)
	{
		// Use for loop instead of LINQ for better performance
		for (var i = 0; i < _frames.Count; i++) {
			if (_frames[i].Id == frameId)
				return _frames[i].Text;
		}
		return null;
	}

	/// <summary>
	/// Returns the first non-empty value of NUL-separated text, or "" when every value is empty.
	/// ID3v2.4 §4.2 stores several strings as a NUL-separated list, so after an empty first value the
	/// next one is still a value. Reading it means a write-back of what was read keeps the frame,
	/// and "" is only read back when no value holds text.
	/// </summary>
	static string FirstTextValue (string text)
	{
		var start = 0;
		for (var i = 0; i <= text.Length; i++) {
			if (i == text.Length || text[i] == '\0') {
				if (i > start)
					return text.Substring (start, i - start);
				start = i + 1;
			}
		}

		return "";
	}

	/// <summary>
	/// Gets all values from a text frame (multi-value support).
	/// </summary>
	/// <param name="frameId">The frame ID (e.g., TPE1 for artists).</param>
	/// <returns>
	/// A list of values, split on U+0000 (each value as written, empty values skipped). A slash is
	/// not a separator, and a slash cannot be told from a name that contains one. ffprobe reports one
	/// TPE1 <c>AC/DC</c> as a single artist.
	/// </returns>
	/// <remarks>
	/// <para>The same rule is used for every text frame in ID3v2.2, v2.3 and v2.4, including tags
	/// carried by MP3, WAV, AIFF, DSF, DFF, AAC and MPEG program streams:</para>
	/// <list type="bullet">
	/// <item><description>ID3v2.4 text frames hold several strings as a list separated by the encoding's
	/// NUL (https://id3.org/id3v2.4.0-frames, §4.2).</description></item>
	/// <item><description>ID3v2.3 §4.2 (https://id3.org/id3v2.3.0) and ID3v2.2 §4.2
	/// (https://id3.org/id3v2-00) define one string: "If the textstring is followed by a termination
	/// ($00 (00)) all the following information should be ignored and not be displayed". This reader
	/// reads what follows a NUL as further values instead, as it does for v2.4, so a list written in
	/// the v2.4 style survives in an older tag.</description></item>
	/// <item><description>ID3v2.3 says TPE1, TCOM, TEXT, TOLY and TOPE separate names with "/", as
	/// ID3v2.2 does for TP1, TCM, TXT, TOA and TOL. This reader does not apply that.</description></item>
	/// </list>
	/// <para>Vorbis, APE, ASF and Matroska store repeated names as separate fields or NUL-separated
	/// text, not as a slash-split string. Track and disc numbers still use <c>n/m</c>.</para>
	/// </remarks>
	public IReadOnlyList<string> GetTextFrameValues (string frameId)
	{
		// Raw text. GetTextFrame returns only the first value, which would drop the rest.
		var text = GetRawTextFrame (frameId);
		if (string.IsNullOrEmpty (text))
			return Array.Empty<string> ();

		// NUL is the only multi-value separator (ID3v2.4 §4.2), in every version. A value with no NUL is one value,
		// so "AC/DC" stays one performer and "Rock/Pop" stays one genre. "(17)" is still resolved
		// by the genre reader, which looks for parentheses rather than a slash.
#if NETSTANDARD2_0
		if (text!.IndexOf ('\0') >= 0) {
#else
		if (text!.Contains ('\0', StringComparison.Ordinal)) {
#endif
			var parts = text.Split ('\0');
			var result = new List<string> (parts.Length);
			for (var i = 0; i < parts.Length; i++) {
				if (parts[i].Length != 0)
					result.Add (parts[i]);
			}
			return result;
		}

		return new List<string> { text! };
	}

	/// <summary>
	/// Sets a text frame with multiple values.
	/// </summary>
	/// <param name="frameId">The frame ID.</param>
	/// <param name="values">The values to set.</param>
	/// <remarks>
	/// In ID3v2.4, values are joined with NUL per ID3v2.4.0 structure §4.
	/// In ID3v2.3 (and v2.2 rendered as v2.3), the frames ID3v2.3.0 §4.2 defines as slash-separated
	/// (<c>TPE1</c>, <c>TCOM</c>, <c>TEXT</c>, <c>TOLY</c>, <c>TOPE</c>) are joined with <c>"/"</c>
	/// so strict v2.3 readers do not truncate after a NUL terminator (#286). The getter then returns the one joined
	/// value, as the saved file reads back and as ffprobe, exiftool and MediaInfo show it: no reader splits a v2.3
	/// value on "/", so "AC/DC" in another tagger's file stays one name.
	/// </remarks>
	public void SetTextFrameValues (string frameId, IEnumerable<string>? values)
	{
		if (values is null) {
			SetTextFrame (frameId, null);
			return;
		}

		var list = new List<string> ();
		foreach (var v in values) {
			if (!string.IsNullOrEmpty (v))
				list.Add (v);
		}

		if (list.Count == 0) {
			SetTextFrame (frameId, null);
			return;
		}

		var joined = string.Join (MultiValueSeparator (frameId), list);
		SetTextFrame (frameId, joined);
	}

	// ID3v2.3.0 §4.2 separates multiple values with "/" in TPE1, TCOM, TEXT, TOLY and TOPE (#286). TPE2, the band or
	// album artist, is joined the same way: a NUL list there shows only its first name in ffprobe 9.1 and MediaInfo
	// 26.10, and "AA1/AA2" shows whole in them and in exiftool 13.55. TCON and TXXX stay NUL lists: "/" occurs inside
	// genre and free-text values.
	internal static bool IsV23SlashFrame (string frameId) =>
		frameId is "TPE1" or "TPE2" or "TCOM" or "TEXT" or "TOLY" or "TOPE";

	string MultiValueSeparator (string frameId) =>
		Version <= 3 && IsV23SlashFrame (frameId) ? "/" : "\0";

	/// <inheritdoc/>
	/// <remarks>
	/// Uses the TPE1 (Lead performer) frame. Multiple values are separated with NUL in ID3v2.4
	/// and with <c>"/"</c> in ID3v2.3 per ID3v2.3.0 §4.2.
	/// </remarks>
#pragma warning disable CA1819 // Properties should not return arrays - TagLib# API compatibility
	public override string[] Performers {
		get {
			var values = GetTextFrameValues ("TPE1");
			return values.Count > 0 ? [.. values] : [];
		}
		set {
			SetTextFrameValues ("TPE1", value);
			// A copy: the caller may change its array after the set.
			_performerNames = value is null ? null : [.. value];
		}
	}

	// The names Performers was last set to: an ID3v2.3 tag joins them into one "A/B" value (#286), but
	// PerformersRole pairs each role with one name. Used only while TPE1 still holds what they joined to.
	string[]? _performerNames;

	string[] PerformerNames ()
	{
		var current = Performers;
		if (_performerNames is null || current.Length != 1)
			return current;

		var names = new List<string> (_performerNames.Length);
		foreach (var name in _performerNames) {
			if (!string.IsNullOrEmpty (name))
				names.Add (name);
		}

		return string.Equals (string.Join (MultiValueSeparator ("TPE1"), names), current[0], StringComparison.Ordinal)
			? [.. names]
			: current;
	}

	/// <inheritdoc/>
	/// <remarks>
	/// Uses the TPE2 (Album artist) frame. Multiple values are separated with NUL in ID3v2.4
	/// and with <c>"/"</c> in ID3v2.3 (#286).
	/// </remarks>
	public override string[] AlbumArtists {
		get {
			var values = GetTextFrameValues ("TPE2");
			return values.Count > 0 ? [.. values] : [];
		}
		set => SetTextFrameValues ("TPE2", value);
	}

	/// <inheritdoc/>
	/// <remarks>
	/// Uses the TCOM (Composer) frame. Multiple values are separated with NUL in ID3v2.4
	/// and with <c>"/"</c> in ID3v2.3 per ID3v2.3.0 §4.2.
	/// </remarks>
	public override string[] Composers {
		get {
			var values = GetTextFrameValues ("TCOM");
			return values.Count > 0 ? [.. values] : [];
		}
		set => SetTextFrameValues ("TCOM", value);
	}

	/// <inheritdoc/>
	/// <remarks>
	/// Uses the TCON (Genre) frame. Multiple values are stored
	/// with null separators per ID3v2.4 spec.
	/// </remarks>
	public override string[] Genres {
		get {
			var values = GetTextFrameValues ("TCON");
			if (values.Count == 0)
				return [];
			var resolved = new List<string> (values.Count);
			for (var i = 0; i < values.Count; i++)
				AddResolvedGenres (resolved, values[i], Version);
			return resolved.Count > 0 ? [.. resolved] : [];
		}
		set {
			if (value is null || value.Length == 0) {
				SetTextFrame ("TCON", null);
				return;
			}
			SetTextFrame ("TCON", string.Join (MultiValueSeparator ("TCON"), value));
		}
	}
#pragma warning restore CA1819

	/// <summary>
	/// Writes a year or timestamp frame.
	/// </summary>
	/// <remarks>
	/// A four-digit year written onto a v2.4 timestamp that already starts with that year
	/// leaves the timestamp in place. An invalid value also leaves the existing frame.
	/// Null or empty still clears it.
	/// </remarks>
	void SetDateFrame (string frameId, string? value, bool timestamp, bool keepMatchingYear, string? alsoClear = null)
	{
		if (value is null || value.Length == 0) {
			SetTextFrame (frameId, null);
			if (alsoClear is not null)
				SetTextFrame (alsoClear, null);
			return;
		}

		if (keepMatchingYear && value.Length == 4 && IsAllDigits (value)) {
			var existing = GetTextFrame (frameId);
			if (existing is not null && existing.StartsWith (value, StringComparison.Ordinal))
				return;
		}

		var normalized = timestamp ? NormalizeReleaseTimestamp (value) : NormalizeYear (value);
		if (normalized is null)
			return;

		long? fallbackPlace = null;
		if (alsoClear is not null) {
			fallbackPlace = FirstPlace (_frames, f => f.Id == alsoClear);
			SetTextFrame (alsoClear, null);
		}
		SetTextFrame (frameId, normalized, fallbackPlace);
	}

	/// <summary>
	/// Writes a single-value text property. Writing back the value its getter returned is a no-op
	/// (<see cref="Tag.IsWriteBack(string?, string?)"/>), so the other values of a multi-value frame
	/// (ID3v2.4 §4.2, NUL-separated) stay as they are. Any other value replaces the frame. Null removes it,
	/// and so does an empty string unless every value in the frame is already empty.
	/// </summary>
	void SetTextFrameProperty (string frameId, string? value, string? current)
	{
		if (!IsWriteBack (value, current))
			SetTextFrame (frameId, value);
	}

	static string? FirstNonEmptyOrFallback (string? primary, string? fallback) =>
		!string.IsNullOrEmpty (primary) ? primary : !string.IsNullOrEmpty (fallback) ? fallback : primary ?? fallback;

	string? GetVersionedTextOrUserText (string v24FrameId, string v23UserTextDescription) =>
		Version >= 4
			? FirstNonEmptyOrFallback (GetTextFrame (v24FrameId), GetUserText (v23UserTextDescription))
			: FirstNonEmptyOrFallback (GetUserText (v23UserTextDescription), GetTextFrame (v24FrameId));

	void SetVersionedTextOrUserText (string v24FrameId, string v23UserTextDescription, string? value, string? current)
	{
		if (IsWriteBack (value, current))
			return;
		if (Version >= 4) {
			var fallbackPlace = FirstPlace (_userTextFrames, f => string.Equals (f.Description, v23UserTextDescription, StringComparison.OrdinalIgnoreCase));
			SetUserText (v23UserTextDescription, null);
			SetTextFrame (v24FrameId, value, fallbackPlace);
		} else {
			var fallbackPlace = FirstPlace (_frames, f => f.Id == v24FrameId);
			SetTextFrame (v24FrameId, null);
			SetUserTextCore (v23UserTextDescription, value, fallbackPlace);
		}
	}

	/// <summary>
	/// A sort-order frame: TSOA, TSOP or TSOT in every version, else the XSOA, XSOP or XSOT fallback (#271). ID3v2.3
	/// does not define TSOA/TSOP/TSOT, but iTunes, Mp3tag and Picard write them in v2.3 tags, and they are what
	/// readers show: ffprobe 9.1, MediaInfo 26.10 and exiftool 13.55 read a v2.3 TSOP as the artist sort and show
	/// nothing for XSOP (exiftool: "Don't know how to handle XSOP frame").
	/// </summary>
	string? GetSortFrame (string frameId, string fallbackId) =>
		FirstNonEmptyOrFallback (GetTextFrame (frameId), GetTextFrame (fallbackId));

	// Writes the TSO* frame, in the place of an XSO* fallback when there is no TSO* yet, and drops the fallback.
	void SetSortFrame (string frameId, string fallbackId, string? value, string? current)
	{
		if (IsWriteBack (value, current))
			return;
		var fallbackPlace = FirstPlace (_frames, f => f.Id == fallbackId);
		SetTextFrame (fallbackId, null);
		SetTextFrame (frameId, value, fallbackPlace);
	}

	/// <summary>
	/// Writes a single-value TXXX property, with the same write-back rule as <see cref="SetTextFrameProperty"/>.
	/// </summary>
	void SetUserTextProperty (string description, string? value, string? current)
	{
		if (!IsWriteBack (value, current))
			SetUserText (description, value);
	}

	/// <summary>
	/// A TXXX value under the description MusicBrainz Picard uses, else the description this library wrote before 0.8.0
	/// (#324). Picard's tag mapping (Picard documentation, "Tag Mapping") names "MusicBrainz Album Id", "Acoustid Id"
	/// and so on; ffprobe and exiftool show any description.
	/// </summary>
	string? GetPicardUserText (string description, string legacyDescription) =>
		FirstNonEmptyOrFallback (GetUserText (description), GetUserText (legacyDescription));

	// Writes the TXXX under Picard's description, in the place of a legacy one when there is no Picard one yet, and drops
	// the legacy one (#324).
	void SetPicardUserText (string description, string legacyDescription, string? value, string? current)
	{
		if (IsWriteBack (value, current))
			return;
		var fallbackPlace = FirstPlace (_userTextFrames, f => string.Equals (f.Description, legacyDescription, StringComparison.OrdinalIgnoreCase));
		SetUserText (legacyDescription, null);
		SetUserTextCore (description, value, fallbackPlace);
	}

	/// <summary>
	/// Sets or creates a text frame.
	/// </summary>
	/// <param name="frameId">The frame ID.</param>
	/// <param name="value">The text value, or null to remove.</param>
	/// <param name="fallbackPlace">Optional render place inherited from a migrated frame (#271, #287).</param>
	void SetTextFrame (string frameId, string? value, long? fallbackPlace = null)
	{
		DropUnread (frameId);
		ReplacePlaced (
			_frames,
			f => f.Id == frameId,
			string.IsNullOrEmpty (value) ? null : new TextFrame (frameId, value!, TextEncodingType.Utf8),
			fallbackPlace);
	}

	long? FirstPlace<T> (List<T> list, Predicate<T> match) where T : class
	{
		for (var i = 0; i < list.Count; i++) {
			if (match (list[i]) && _framePlaces.TryGetValue (list[i], out var place))
				return place;
		}
		return null;
	}

	void AddPlaced<T> (List<T> list, T frame) where T : class
	{
		list.Add (frame);
		_framePlaces[frame] = _nextFramePlace++;
		_lastPlaced = frame;
	}

	// A frame leaves the tag: its place and any stored copy of it go.
	void Unplace (object frame)
	{
		_framePlaces.Remove (frame);
		_storedFrames.Remove (frame);
	}

	void ClearPlaced<T> (List<T> list) where T : class
	{
		for (var i = 0; i < list.Count; i++)
			Unplace (list[i]);
		list.Clear ();
	}

	int RemoveAllPlaced<T> (List<T> list, Predicate<T> match) where T : class =>
		list.RemoveAll (item => {
			if (!match (item))
				return false;
			Unplace (item);
			return true;
		});

	/// <summary>
	/// Replaces all frames matching <paramref name="match"/> in <paramref name="list"/> with
	/// <paramref name="replacement"/> (if non-null), keeping the first matching frame's list index
	/// and render order place (#287). A new frame with no prior match inherits <paramref name="fallbackPlace"/>
	/// if provided, else is appended at the end.
	/// </summary>
	void ReplacePlaced<T> (List<T> list, Predicate<T> match, T? replacement, long? fallbackPlace = null) where T : class
	{
		var firstIndex = -1;
		long? firstPlace = null;
		var write = 0;
		for (var read = 0; read < list.Count; read++) {
			var item = list[read];
			if (match (item)) {
				if (firstIndex < 0) {
					firstIndex = write;
					if (_framePlaces.TryGetValue (item, out var place))
						firstPlace = place;
				}
				Unplace (item);
			} else {
				list[write++] = item;
			}
		}

		if (write < list.Count)
			list.RemoveRange (write, list.Count - write);
		if (replacement is null)
			return;

		var placeToUse = firstPlace ?? fallbackPlace;
		if (firstIndex >= 0) {
			list.Insert (firstIndex, replacement);
			_framePlaces[replacement] = placeToUse ?? _nextFramePlace++;
		} else {
			list.Add (replacement);
			_framePlaces[replacement] = placeToUse ?? _nextFramePlace++;
		}
	}

	long PlaceOf (object frame) =>
		_framePlaces.TryGetValue (frame, out var place) ? place : long.MaxValue;

	readonly struct RenderedFrame (long place, int order, BinaryData header, BinaryData content)
	{
		public long Place { get; } = place;
		public int Order { get; } = order;
		public BinaryData Header { get; } = header;
		public BinaryData Content { get; } = content;
	}

	/// <summary>
	/// Drops the frames of <paramref name="frameId"/> kept as stored, for a write or removal of every frame of that ID.
	/// For an ID a branch reads, those are the frames it rejected (<see cref="ReadFrame"/>): a set leaves the one frame
	/// written, and a clear leaves none, where the rejected frame would still show in another reader.
	/// </summary>
	void DropUnread (string frameId) => RemoveAllPlaced (_unreadFrames, f => f.Id == frameId);

	/// <summary>
	/// Drops the TXXX frames kept as stored whose description is <paramref name="description"/> ignoring case, for a
	/// write or removal of that field, and returns how many went. A rejected frame's description is the text after its
	/// encoding byte (see <see cref="UnreadDescription"/>). An empty body or an unknown encoding names no field. (WXXX needs no such rule: its reader rejects only a body with nothing after
	/// the encoding byte or an unknown encoding, which name no field either.)
	/// </summary>
	int DropUnreadDescribed (string frameId, string description) =>
		RemoveAllPlaced (_unreadFrames, f => f.Id == frameId && string.Equals (UnreadDescription (f), description, StringComparison.OrdinalIgnoreCase));

	// The TXXX reader rejects a frame only when it is too short, has an unknown encoding, or has no terminator after
	// its description, so a rejected frame with a known encoding is all description.
	static string? UnreadDescription (UnreadFrame frame)
	{
		var body = frame.Body;
		if (body.Length == 0)
			return null;
		var field = body.AsSpan (1).ToArray ();
		return (TextEncodingType)body[0] switch {
			TextEncodingType.Latin1 => Polyfills.Latin1.GetString (field),
			TextEncodingType.Utf8 => System.Text.Encoding.UTF8.GetString (field),
			TextEncodingType.Utf16BE => System.Text.Encoding.BigEndianUnicode.GetString (field),
			TextEncodingType.Utf16WithBom => Utf16Text.Decode (field),
			_ => null,
		};
	}

	/// <summary>
	/// Adds a picture frame to the tag.
	/// </summary>
	/// <param name="picture">The picture frame to add.</param>
	public void AddPicture (PictureFrame picture)
	{
#if NETSTANDARD2_0 || NETSTANDARD2_1
		if (picture is null)
			throw new ArgumentNullException (nameof (picture));
#else
		ArgumentNullException.ThrowIfNull (picture);
#endif
		AddPlaced (_pictures, picture);
	}

	/// <summary>
	/// Removes all pictures of a specific type.
	/// </summary>
	/// <param name="pictureType">The picture type to remove.</param>
	public void RemovePictures (Core.PictureType pictureType)
	{
		RemoveAllPlaced (_pictures, p => p.PictureType == pictureType);
	}

	/// <summary>
	/// Gets the first picture of a specific type.
	/// </summary>
	/// <param name="pictureType">The picture type to find.</param>
	/// <returns>The picture frame, or null if not found.</returns>
	public PictureFrame? GetPicture (Core.PictureType pictureType)
	{
		// Use for loop instead of LINQ for better performance
		for (var i = 0; i < _pictures.Count; i++) {
			if (_pictures[i].PictureType == pictureType)
				return _pictures[i];
		}
		return null;
	}

	/// <summary>
	/// Sets or removes a picture of a specific type.
	/// </summary>
	/// <param name="pictureType">The picture type to set.</param>
	/// <param name="picture">The picture to set, or null to remove all pictures of this type.</param>
	/// <remarks>
	/// This method performs an atomic replace: it removes all existing pictures of the
	/// specified type and adds the new picture (if not null) in a single operation.
	/// </remarks>
	public void SetPicture (Core.PictureType pictureType, PictureFrame? picture)
	{
		ReplacePlaced (_pictures, p => p.PictureType == pictureType, picture);
	}

	/// <summary>
	/// Removes all pictures from this tag.
	/// </summary>
	public void RemoveAllPictures ()
	{
		ClearPlaced (_pictures);
		DropUnread ("APIC");
	}

	/// <inheritdoc/>
	/// <exception cref="InvalidOperationException">
	/// The tag, or one of its frames, would be larger than an ID3v2 size can hold (268,435,455 bytes). The message says
	/// which; a file save reports this as a failure result instead.
	/// </exception>
	public override BinaryData Render () => Render (DefaultPaddingSize, withFooter: false);

	/// <summary>
	/// The tag rendered, or null when it, or one of its frames, would be larger than an ID3v2 size can hold (#275): for a
	/// save that renders a tag only to compare it, where a tag that cannot render is a changed one.
	/// </summary>
	internal BinaryData? TryRender (int paddingSize = DefaultPaddingSize, bool withFooter = false)
	{
		try {
			return Render (paddingSize, withFooter);
		} catch (Id3v2TagTooLargeException) {
			return null;
		}
	}

	/// <summary>
	/// A failure when <paramref name="tag"/> would render larger than an ID3v2 size can hold (#275), so a save can
	/// refuse before it writes anything. Null when the tag fits, or there is none.
	/// </summary>
	/// <param name="tag">The tag the save writes, or null.</param>
	/// <param name="paddingSize">The padding the carrier renders the tag with, so the check refuses exactly the tags its
	/// render would.</param>
	internal static FileWriteResult? SizeRefusal (Id3v2Tag? tag, int paddingSize = DefaultPaddingSize)
	{
		// The render, which copies the whole tag, runs only when a cheap bound on its size could pass the limit.
		if (tag is null || tag.SizeBound () <= Id3v2TagTooLargeException.Limit)
			return null;
		try {
			tag.Render (paddingSize, withFooter: false);
			return null;
		} catch (Id3v2TagTooLargeException error) {
			return FileWriteResult.Failure (error.Message);
		}
	}

	/// <summary>
	/// A bound on the bytes <see cref="Render()"/> writes, from each frame's payload without rendering it: the binary
	/// bytes as they are, <see cref="PerChar"/> bytes for each UTF-16 unit of text, <see cref="PerFrame"/> for each frame,
	/// and the header, footer, padding and, with a CHAP or CTOC, four times what its embedded frames hold and the save's
	/// inflation budget, the most a re-encode of them can write.
	/// </summary>
	internal long SizeBound ()
	{
		static long Text (string? text) => PerChar * (long)(text?.Length ?? 0);

		// The default padding is the most any carrier renders the tag with, so the bound holds for all of them.
		long size = 2 * Id3v2Header.HeaderSize + DefaultPaddingSize;
		// A compressed embedded frame inflates within the save budget, and is then re-encoded as above.
		if (_chapterFrames.Count + _tableOfContentsFrames.Count > 0)
			size += 4L * InflateBudget.PerSave;
		foreach (var f in _frames)
			size += PerFrame + Text (f.Text);
		foreach (var f in _pictures)
			size += PerFrame + f.MimeType.Length + Text (f.Description) + f.PictureData.Length;
		foreach (var f in _comments)
			size += PerFrame + Text (f.Description) + Text (f.Text);
		foreach (var f in _lyricsFrames)
			size += PerFrame + Text (f.Description) + Text (f.Text);
		foreach (var f in _userTextFrames)
			size += PerFrame + Text (f.Description) + Text (f.Value);
		foreach (var f in _uniqueFileIdFrames)
			size += PerFrame + Text (f.Owner) + f.Identifier.Length;
		foreach (var f in _involvedPeopleFrames)
			size += PerFrame + f.Pairs.Sum (p => PerFrame + Text (p.Role) + Text (p.Person));
		foreach (var f in _popularimeterFrames)
			size += PerFrame + Text (f.Email);
		foreach (var f in _urlFrames)
			size += PerFrame + Text (f.Url);
		foreach (var f in _userUrlFrames)
			size += PerFrame + Text (f.Description) + Text (f.Url);
		foreach (var f in _syncLyricsFrames)
			size += PerFrame + Text (f.Description) + f.SyncItems.Sum (i => PerFrame + Text (i.Text));
		foreach (var f in _generalObjectFrames)
			size += PerFrame + f.MimeType.Length + Text (f.FileName) + Text (f.Description) + f.Data.Length;
		foreach (var f in _privateFrames)
			size += PerFrame + Text (f.OwnerId) + f.Data.Length;
		// A frame a CHAP or CTOC embeds is written as stored, or re-encoded: UTF-8 to UTF-16 doubles it, and a string of NULs
		// gains a BOM and a terminator a value, so four times what is stored bounds it (#275).
		foreach (var f in _chapterFrames)
			size += 2 * PerFrame + Text (f.ElementId) + Text (f.Title) + 4 * f.EmbeddedStoredBytes;
		foreach (var f in _tableOfContentsFrames)
			size += 2 * PerFrame + Text (f.ElementId) + Text (f.Title) + f.ChildElementIds.Sum (id => PerFrame + Text (id)) + 4 * f.EmbeddedStoredBytes;
		foreach (var f in _unreadFrames)
			size += PerFrame + f.Body.Length;
		// A frame written as stored can be far larger than the content counted above: a zlib stream may hold empty blocks.
		foreach (var f in _storedFrames.Values)
			size += f.Body.Length;
		return size;
	}

	// A UTF-16 unit is at most 3 UTF-8 bytes, 2 UTF-16 bytes with a BOM and a terminator per string, or a URL's 9 bytes
	// of %XX%XX%XX (#266).
	const int PerChar = 9;

	// A frame header, its fixed fields (encoding, language, terminators, BOMs, counts, times) and up to 255 kept UTF-16
	// terminators.
	const int PerFrame = 10 + 32 + 2 * 255;

	/// <summary>
	/// Renders the tag to binary data with specified padding.
	/// </summary>
	/// <remarks>
	/// The header and frames are ID3v2.4 for a version 4 tag and ID3v2.3 otherwise, including a tag read as
	/// ID3v2.2 (see <see cref="Version"/>). The tag is written with no unsynchronisation. A frame is written with no
	/// format flags, except one read compressed that renders the content the read inflated, in a tag written in the
	/// version it was read in: it is written as stored, its flags and compressed bytes unchanged (#277).
	/// </remarks>
	/// <param name="paddingSize">The amount of padding to include.</param>
	/// <param name="withFooter">If true and version is 2.4, includes a footer.</param>
	/// <returns>The rendered tag data.</returns>
	/// <exception cref="InvalidOperationException">
	/// The tag, or one of its frames, would be larger than an ID3v2 size can hold (268,435,455 bytes).
	/// </exception>
	public BinaryData Render (int paddingSize, bool withFooter = false)
	{
		// Every frame with a text encoding is written in one this version defines (Id3Text.WrittenEncoding).
		var version = (Id3v2Version)WrittenVersion;
		// One inflation budget for the embedded frames a render re-encodes (#275).
		var budget = new InflateBudget (InflateBudget.PerSave);

		// Render all frames and calculate size in single pass, preserving file/edit order (#287).
		var renderedFrames = new List<RenderedFrame> (_frames.Count + _pictures.Count + _comments.Count + _userTextFrames.Count);
		long framesSize = 0;
		var inOrder = true;
		var lastPlace = long.MinValue;

		void AddRendered (long place, BinaryData header, BinaryData content)
		{
			if (place < lastPlace)
				inOrder = false;
			else
				lastPlace = place;
			renderedFrames.Add (new RenderedFrame (place, renderedFrames.Count, header, content));
			framesSize += header.Length + content.Length;
		}

		// A frame read compressed that is unchanged is written as stored (#277); any other frame is written as rendered,
		// with no format flags.
		void AddFrame (object frame, long place, string id, BinaryData content)
		{
			if (_storedFrames.TryGetValue (frame, out var stored) && StillAsStored (stored, content, version, budget))
				AddRendered (place, RenderFrameHeader (id, stored.Body.Length, stored.Status, stored.Format), new BinaryData (stored.Body));
			else
				AddRendered (place, RenderFrameHeader (id, content.Length), content);
		}

		for (var i = 0; i < _frames.Count; i++) {
			var content = RenderedContent (_frames[i], version, budget);
			AddFrame (_frames[i], PlaceOf (_frames[i]), _frames[i].Id, content);
		}

		// Render picture frames
		for (var i = 0; i < _pictures.Count; i++) {
			var content = RenderedContent (_pictures[i], version, budget);
			AddFrame (_pictures[i], PlaceOf (_pictures[i]), "APIC", content);
		}

		// Render comment frames
		for (var i = 0; i < _comments.Count; i++) {
			var content = RenderedContent (_comments[i], version, budget);
			AddFrame (_comments[i], PlaceOf (_comments[i]), "COMM", content);
		}

		// Render user-defined text frames (TXXX)
		for (var i = 0; i < _userTextFrames.Count; i++) {
			var content = RenderedContent (_userTextFrames[i], version, budget);
			AddFrame (_userTextFrames[i], PlaceOf (_userTextFrames[i]), "TXXX", content);
		}

		// Render lyrics frames (USLT)
		for (var i = 0; i < _lyricsFrames.Count; i++) {
			var content = RenderedContent (_lyricsFrames[i], version, budget);
			AddFrame (_lyricsFrames[i], PlaceOf (_lyricsFrames[i]), "USLT", content);
		}

		// Render unique file identifier frames (UFID)
		for (var i = 0; i < _uniqueFileIdFrames.Count; i++) {
			var content = RenderedContent (_uniqueFileIdFrames[i], version, budget);
			AddFrame (_uniqueFileIdFrames[i], PlaceOf (_uniqueFileIdFrames[i]), "UFID", content);
		}

		// Render involved people frames: TIPL and TMCL in v2.4, the one merged IPLS in v2.3 (#263).
		var involvedPeople = WrittenInvolvedPeople (version);
		long mergedInvolvedPlace = long.MaxValue;
		if (version != Id3v2Version.V24 && _involvedPeopleFrames.Count > 0) {
			for (var i = 0; i < _involvedPeopleFrames.Count; i++) {
				var p = PlaceOf (_involvedPeopleFrames[i]);
				if (p < mergedInvolvedPlace)
					mergedInvolvedPlace = p;
			}
		}
		for (var i = 0; i < involvedPeople.Count; i++) {
			var content = RenderedContent (involvedPeople[i], version, budget);
			var place = version == Id3v2Version.V24 ? PlaceOf (involvedPeople[i]) : mergedInvolvedPlace;
			AddFrame (involvedPeople[i], place, involvedPeople[i].Id, content);
		}

		// Render popularimeter frames (POPM)
		for (var i = 0; i < _popularimeterFrames.Count; i++) {
			var content = RenderedContent (_popularimeterFrames[i], version, budget);
			AddFrame (_popularimeterFrames[i], PlaceOf (_popularimeterFrames[i]), "POPM", content);
		}

		// Render URL frames (W*** except WXXX)
		for (var i = 0; i < _urlFrames.Count; i++) {
			var content = RenderedContent (_urlFrames[i], version, budget);
			AddFrame (_urlFrames[i], PlaceOf (_urlFrames[i]), _urlFrames[i].Id, content);
		}

		// Render user URL frames (WXXX)
		for (var i = 0; i < _userUrlFrames.Count; i++) {
			var content = RenderedContent (_userUrlFrames[i], version, budget);
			AddFrame (_userUrlFrames[i], PlaceOf (_userUrlFrames[i]), "WXXX", content);
		}

		// Render synchronized lyrics frames (SYLT)
		for (var i = 0; i < _syncLyricsFrames.Count; i++) {
			var content = RenderedContent (_syncLyricsFrames[i], version, budget);
			AddFrame (_syncLyricsFrames[i], PlaceOf (_syncLyricsFrames[i]), "SYLT", content);
		}

		// Render general encapsulated object frames (GEOB)
		for (var i = 0; i < _generalObjectFrames.Count; i++) {
			var content = RenderedContent (_generalObjectFrames[i], version, budget);
			AddFrame (_generalObjectFrames[i], PlaceOf (_generalObjectFrames[i]), "GEOB", content);
		}

		// Render private frames (PRIV)
		for (var i = 0; i < _privateFrames.Count; i++) {
			var content = RenderedContent (_privateFrames[i], version, budget);
			AddFrame (_privateFrames[i], PlaceOf (_privateFrames[i]), "PRIV", content);
		}

		// Render chapter frames (CHAP)
		for (var i = 0; i < _chapterFrames.Count; i++) {
			var content = RenderedContent (_chapterFrames[i], version, budget);
			AddFrame (_chapterFrames[i], PlaceOf (_chapterFrames[i]), "CHAP", content);
		}

		// Render table of contents frames (CTOC)
		for (var i = 0; i < _tableOfContentsFrames.Count; i++) {
			var content = RenderedContent (_tableOfContentsFrames[i], version, budget);
			AddFrame (_tableOfContentsFrames[i], PlaceOf (_tableOfContentsFrames[i]), "CTOC", content);
		}

		// Frames this library does not read, as they were stored (UnreadFrame.FitsVersion).
		for (var i = 0; i < _unreadFrames.Count; i++) {
			var unread = _unreadFrames[i];
			if (!unread.FitsVersion (WrittenVersion))
				continue;
			// ID3v2.3 holds at most one involved-people list (IPLS, §4.4): writing the merged IPLS replaces
			// any rejected TIPL, TMCL or IPLS frame (#267).
			if (version != Id3v2Version.V24 && involvedPeople.Count > 0 && unread.Id is "TIPL" or "TMCL" or "IPLS")
				continue;
			var frameHeader = RenderFrameHeader (unread.Id, unread.Body.Length,
				unread.Version == WrittenVersion ? unread.Status : (byte)0, unread.Version == WrittenVersion ? unread.Format : (byte)0);
			AddRendered (PlaceOf (unread), frameHeader, new BinaryData (unread.Body));
		}

		if (!inOrder) {
			renderedFrames.Sort (static (a, b) => {
				var cmp = a.Place.CompareTo (b.Place);
				return cmp != 0 ? cmp : a.Order.CompareTo (b.Order);
			});
		}

		var totalSize = framesSize + paddingSize;
		var limit = Id3v2TagTooLargeException.Limit;
		if (totalSize > limit)
			throw new Id3v2TagTooLargeException ("tag", totalSize, limit);

		// Footer is only valid for ID3v2.4
		var includeFooter = withFooter && Version == 4;

		// Render header with optional footer flag
		var flags = includeFooter ? Id3v2HeaderFlags.Footer : Id3v2HeaderFlags.None;
		var header = new Id3v2Header (
			WrittenVersion,
			0,
			flags,
			(uint)totalSize);

		var outputSize = Id3v2Header.HeaderSize + totalSize +
			(includeFooter ? Id3v2Header.FooterSize : 0);

		using var builder = new BinaryDataBuilder ((int)outputSize);
		builder.Add (header.Render ());

		for (var i = 0; i < renderedFrames.Count; i++) {
			builder.Add (renderedFrames[i].Header);
			builder.Add (renderedFrames[i].Content);
		}

		builder.AddZeros (paddingSize);

		// Append footer if requested (v2.4 only)
		if (includeFooter)
			builder.Add (header.RenderFooter ());

		return builder.ToBinaryData ();
	}

	/// <summary>
	/// The major version <see cref="Render(int, bool)"/> writes: <see cref="Version"/>, except that a v2.2 tag is
	/// written as v2.3. This library writes 4-character frame IDs only (ID3v2.3 §3.3), and every ID3v2.2 frame it
	/// reads has a v2.3 frame with the same body, so a v2.2 header over those frames would be unreadable.
	/// </summary>
	byte WrittenVersion => Version == 2 ? (byte)3 : (byte)Version;

	/// <summary>
	/// Whether a frame's format flags mark it compressed: 0x80 in ID3v2.3 (§3.3.1), 0x08 in ID3v2.4 (§4.1.2). ID3v2.2 frames
	/// have no flags.
	/// </summary>
	static bool IsCompressed (byte formatFlags, int majorVersion) => majorVersion switch {
		3 => (formatFlags & 0x80) != 0,
		4 => (formatFlags & 0x08) != 0,
		_ => false,
	};

	/// <summary>The content <paramref name="frame"/>, one of this tag's frames, renders in a tag written as <paramref name="version"/>.</summary>
	static BinaryData RenderedContent (object frame, Id3v2Version version, InflateBudget budget) => frame switch {
		TextFrame f => f.RenderContent (version),
		PictureFrame f => f.RenderContent (version),
		CommentFrame f => f.RenderContent (version),
		UserTextFrame f => f.RenderContent (version),
		LyricsFrame f => f.RenderContent (version),
		UniqueFileIdFrame f => f.RenderContent (),
		InvolvedPeopleFrame f => f.RenderContent (version),
		PopularimeterFrame f => f.RenderContent (),
		UrlFrame f => f.RenderContent (),
		UserUrlFrame f => f.RenderContent (version),
		SyncLyricsFrame f => f.RenderContent (version),
		GeneralObjectFrame f => f.RenderContent (version),
		PrivateFrame f => f.RenderContent (),
		ChapterFrame f => f.RenderContent (version, budget),
		TableOfContentsFrame f => f.RenderContent (version, budget),
		_ => throw new ArgumentException ("Not a frame this tag renders", nameof (frame)),
	};

	// SHA-256 of a frame's content: what a stored copy keeps instead of a second copy of the inflated content.
	static byte[] Digest (ReadOnlySpan<byte> content)
	{
#if NET5_0_OR_GREATER
		return System.Security.Cryptography.SHA256.HashData (content);
#else
		using var sha = System.Security.Cryptography.SHA256.Create ();
		return sha.ComputeHash (content.ToArray ());
#endif
	}

	// A v2.3 CHAP or CTOC that embeds a frame in an encoding v2.3 does not define, which a render writes again (#255).
	static bool EmbedsUndefinedEncoding (object frame, Id3v2Version version)
	{
		var embedded = frame switch {
			ChapterFrame f => f.Embedded,
			TableOfContentsFrame f => f.Embedded,
			_ => null,
		};
		if (embedded is null || version == Id3v2Version.V24)
			return false;
		foreach (var sub in embedded.Frames) {
			if (sub.FitsVersion ((int)version) && InUndefinedEncoding (sub, version, InflateBudget.Charged))
				return true;
		}
		return false;
	}

	/// <summary>
	/// Whether the frame that renders <paramref name="content"/> in a tag written as <paramref name="version"/> is still
	/// the frame the read made of <paramref name="stored"/>, so the stored bytes can be
	/// written in its place (#277). It is when it renders the content the read inflated; failing that, when it renders what
	/// the stored bytes inflated and read again render, the same frame in a shape this library writes otherwise (a
	/// terminated string, a big-endian BOM). The stored frame inflates again within its own declared size, which the read
	/// already took from its budget.
	/// </summary>
	static bool StillAsStored (StoredFrame stored, BinaryData content, Id3v2Version version, InflateBudget budget)
	{
		if (stored.Version != (int)version)
			return false;
		var rendered = Digest (content.Span);
		if (rendered.AsSpan ().SequenceEqual (stored.Inflated))
			return true;
		var inflated = ProcessFrameFlags (stored.Body, stored.Format, stored.Version, InflateBudget.Charged);
		var again = new Id3v2Tag (version);
		if (!again.ReadFrame (stored.Id, inflated, version, budget) || again._lastPlaced is not { } frame)
			return false;
		return Digest (RenderedContent (frame, version, budget).Span).AsSpan ().SequenceEqual (rendered);
	}

	BinaryData RenderFrameHeader (string frameId, int contentSize, byte status = 0, byte format = 0)
	{
		// Always render in v2.3/v2.4 format (10-byte headers). Flags: status, then format (zero for every frame this
		// library renders itself).
		using var builder = new BinaryDataBuilder (FrameHeaderSizeV23);
		AddFrameHeader (builder, frameId, contentSize, (Id3v2Version)WrittenVersion, status, format);
		return builder.ToBinaryData ();
	}

	/// <inheritdoc/>
	/// <remarks>
	/// Empty means no frames of any kind are stored, including lyrics, ratings,
	/// pictures, and private frames. The base check only looks at the standard fields.
	/// </remarks>
	public override bool IsEmpty {
		get {
			foreach (var list in FrameLists) {
				// A frame kept as stored counts only when the version the tag is written as can hold it: Render leaves
				// out the others (a v2.2 LNK in v2.3), so a tag of only those writes no frame.
				if (ReferenceEquals (list, _unreadFrames)) {
					foreach (var frame in _unreadFrames) {
						if (frame.FitsVersion (WrittenVersion))
							return false;
					}
					continue;
				}
				if (list.Count > 0)
					return false;
			}
			return true;
		}
	}

	/// <inheritdoc/>
	public override void Clear ()
	{
		foreach (var list in FrameLists)
			list.Clear ();
		_framePlaces.Clear ();
		_storedFrames.Clear ();
		_nextFramePlace = 0;
		_performerNames = null;
		InvalidatePerformersRoleCache ();
	}

	/// <summary>
	/// Invalidates the cached PerformersRole value.
	/// </summary>
	void InvalidatePerformersRoleCache ()
	{
		_performersRoleCacheValid = false;
		_performersRoleCache = null;
	}

	/// <summary>
	/// Gets the first comment with an empty description, or the first comment if none have empty description.
	/// </summary>
	string? GetComment ()
	{
		if (_comments.Count == 0)
			return null;

		// The first non-empty comment without a description (the user-facing comment, in any language),
		// as for text frames. ffprobe and TagLib# show the same frame.
		string? empty = null;
		for (var i = 0; i < _comments.Count; i++) {
			if (!string.IsNullOrEmpty (_comments[i].Description))
				continue;
			if (_comments[i].Text.Length != 0)
				return _comments[i].Text;
			empty = "";
		}

		// iTunes stores gapless and normalization data in COM frames. Those are
		// not the comment. Any other described comment can still be shown.
		for (var i = 0; i < _comments.Count; i++) {
			if (IsToolPrivateComment (_comments[i].Description))
				continue;
			if (_comments[i].Text.Length != 0)
				return _comments[i].Text;
			empty = "";
		}

		return empty;
	}

	static bool IsToolPrivateComment (string? description) =>
		description is not null && description.StartsWith ("iTun", StringComparison.Ordinal);

	/// <summary>
	/// Sets or creates a comment with an empty description.
	/// </summary>
	void SetComment (string? value)
	{
		// Remove existing comments with empty description, and a COMM frame that could not be read, whose
		// description is unknown: the comment written, or cleared, is the one comment shown.
		DropUnread ("COMM");
		ReplacePlaced (
			_comments,
			c => string.IsNullOrEmpty (c.Description),
			string.IsNullOrEmpty (value) ? null : new CommentFrame (value!));
	}

	/// <summary>
	/// Adds a comment frame to the tag.
	/// </summary>
	/// <param name="comment">The comment frame to add.</param>
	public void AddComment (CommentFrame comment)
	{
#if NETSTANDARD2_0 || NETSTANDARD2_1
		if (comment is null)
			throw new ArgumentNullException (nameof (comment));
#else
		ArgumentNullException.ThrowIfNull (comment);
#endif
		AddPlaced (_comments, comment);
	}

	/// <summary>
	/// Removes all comments with the specified language and description.
	/// </summary>
	/// <param name="language">The language code to match (null matches any).</param>
	/// <param name="description">The description to match (null matches any).</param>
	public void RemoveComments (string? language = null, string? description = null)
	{
		RemoveAllPlaced (_comments, c =>
			(language is null || c.Language == language) &&
			(description is null || c.Description == description));
		if (language is null && description is null)
			DropUnread ("COMM");
	}

	/// <summary>
	/// Gets the first comment matching the specified criteria.
	/// </summary>
	/// <param name="language">The language code to match (null matches any).</param>
	/// <param name="description">The description to match (null matches any).</param>
	/// <returns>The comment frame, or null if not found.</returns>
	public CommentFrame? GetCommentFrame (string? language = null, string? description = null)
	{
		for (var i = 0; i < _comments.Count; i++) {
			var c = _comments[i];
			if ((language is null || c.Language == language) &&
				(description is null || c.Description == description))
				return c;
		}
		return null;
	}

	/// <summary>
	/// Gets the value of a user-defined text frame (TXXX) by description.
	/// </summary>
	/// <param name="description">The description (key) of the TXXX frame.</param>
	/// <returns>
	/// The first non-empty value, "" when every value is empty, or null when the frame is absent.
	/// An embedded NUL separates values and is not included. The frame still stores the rest of the text.
	/// </returns>
	public string? GetUserText (string description)
	{
		for (var i = 0; i < _userTextFrames.Count; i++) {
			if (string.Equals (_userTextFrames[i].Description, description, StringComparison.OrdinalIgnoreCase))
				return FirstTextValue (_userTextFrames[i].Value);
		}
		return null;
	}

	/// <summary>
	/// Sets or removes a user-defined text frame (TXXX) by description.
	/// </summary>
	/// <param name="description">The description (key) of the TXXX frame.</param>
	/// <param name="value">The value to set, or null to remove the frame.</param>
	public void SetUserText (string description, string? value) =>
		SetUserTextCore (description, value, fallbackPlace: null);

	void SetUserTextCore (string description, string? value, long? fallbackPlace)
	{
		DropUnreadDescribed ("TXXX", description);
		ReplacePlaced (
			_userTextFrames,
			f => string.Equals (f.Description, description, StringComparison.OrdinalIgnoreCase),
			string.IsNullOrEmpty (value) ? null : new UserTextFrame (description, value!, TextEncodingType.Utf8),
			fallbackPlace);
	}

	/// <summary>
	/// Adds a user-defined text frame to the tag.
	/// </summary>
	/// <param name="frame">The TXXX frame to add.</param>
	public void AddUserTextFrame (UserTextFrame frame)
	{
#if NETSTANDARD2_0 || NETSTANDARD2_1
		if (frame is null)
			throw new ArgumentNullException (nameof (frame));
#else
		ArgumentNullException.ThrowIfNull (frame);
#endif
		AddPlaced (_userTextFrames, frame);
	}

	/// <summary>
	/// Removes all user-defined text frames with the specified description.
	/// </summary>
	/// <param name="description">The description to match (case-insensitive).</param>
	public void RemoveUserTextFrames (string description)
	{
		RemoveAllPlaced (_userTextFrames, f =>
			string.Equals (f.Description, description, StringComparison.OrdinalIgnoreCase));
		DropUnreadDescribed ("TXXX", description);
	}

	/// <inheritdoc/>
	public override bool SupportsCustomFields => true;

	/// <inheritdoc/>
	/// <remarks>
	/// Reads every <c>TXXX</c> frame whose description matches <paramref name="name"/> ignoring case, the
	/// same rule <see cref="GetUserText"/> and the mapped properties use, so <c>"MOOD"</c> and <c>"Mood"</c>
	/// are one field. The spec allows one <c>TXXX</c> per description (https://id3.org/id3v2.4.0-frames
	/// §4.2.6). The value is split at U+0000, the ID3v2.4 separator for multiple strings
	/// (https://id3.org/id3v2.4.0-structure §4).
	/// </remarks>
	public override IReadOnlyList<string> GetCustomField (string name)
	{
		CustomFieldValues.ThrowIfNull (name);
		if (!CustomFieldValues.IsUsableName (name))
			return CustomFieldValues.None;

		var values = new List<string> ();
		for (var i = 0; i < _userTextFrames.Count; i++) {
			if (string.Equals (_userTextFrames[i].Description, name, StringComparison.OrdinalIgnoreCase))
				CustomFieldValues.AddSplit (_userTextFrames[i].Value, values);
		}
		return values;
	}

	/// <inheritdoc/>
	/// <remarks>
	/// <para>
	/// Replaces every <c>TXXX</c> frame whose description matches ignoring case, as <see cref="SetUserText"/>
	/// does, by one frame with <paramref name="name"/> as its description, kept at the position of the first (https://id3.org/id3v2.4.0-frames §4.2.6). The values are joined with U+0000
	/// (https://id3.org/id3v2.4.0-structure §4).
	/// </para>
	/// <para>
	/// An ID3v2.4 tag writes UTF-8. An older tag writes ISO-8859-1 when the text fits and UTF-16 with a byte order
	/// mark otherwise, because ID3v2.3 defines only ISO-8859-1 and UCS-2 text (https://id3.org/id3v2.3.0 §3.3). ID3v2.3
	/// has no multiple-value text: a reader that follows it strictly shows only the first value.
	/// </para>
	/// </remarks>
	public override bool SetCustomField (string name, params string[] values)
	{
		CustomFieldValues.ThrowIfNull (name);
		if (!CustomFieldValues.IsUsableName (name) || !CustomFieldValues.TryNormalize (values, out var kept))
			return false;

		DropUnreadDescribed ("TXXX", name);
		// Written in an encoding the tag's version defines (Id3Text.WrittenEncoding).
		ReplacePlaced (
			_userTextFrames,
			f => string.Equals (f.Description, name, StringComparison.OrdinalIgnoreCase),
			kept.Count == 0 ? null : new UserTextFrame (name, string.Join ("\0", kept)));
		return true;
	}

	/// <inheritdoc/>
	/// <remarks>Removes every <c>TXXX</c> frame whose description matches <paramref name="name"/> ignoring case.</remarks>
	public override bool RemoveCustomField (string name)
	{
		CustomFieldValues.ThrowIfNull (name);
		if (!CustomFieldValues.IsUsableName (name))
			return false;
		var dropped = DropUnreadDescribed ("TXXX", name);
		return RemoveAllPlaced (_userTextFrames, f => string.Equals (f.Description, name, StringComparison.OrdinalIgnoreCase)) + dropped > 0;
	}

	System.Collections.IList[]? _frameLists;

	/// <summary>
	/// Every list of frames this tag holds, the one source <see cref="Clear"/> and <see cref="IsEmpty"/> read.
	/// A new frame list belongs here, or a container may drop a tag that holds only that kind of frame.
	/// </summary>
	System.Collections.IList[] FrameLists => _frameLists ??= [
		_frames, _pictures, _comments, _userTextFrames, _lyricsFrames, _uniqueFileIdFrames,
		_involvedPeopleFrames, _popularimeterFrames, _urlFrames, _userUrlFrames, _syncLyricsFrames,
		_generalObjectFrames, _privateFrames, _chapterFrames, _tableOfContentsFrames, _unreadFrames,
	];

	/// <summary>
	/// Gets the first lyrics with an empty description, or the first lyrics if none have empty description.
	/// </summary>
	string? GetLyrics ()
	{
		if (_lyricsFrames.Count == 0)
			return null;

		// The first non-empty lyrics without a description (the default lyrics, in any language),
		// then the first non-empty lyrics of any description, and "" when every frame is empty.
		for (var i = 0; i < _lyricsFrames.Count; i++) {
			if (string.IsNullOrEmpty (_lyricsFrames[i].Description) && _lyricsFrames[i].Text.Length != 0)
				return _lyricsFrames[i].Text;
		}

		for (var i = 0; i < _lyricsFrames.Count; i++) {
			if (_lyricsFrames[i].Text.Length != 0)
				return _lyricsFrames[i].Text;
		}

		return "";
	}

	/// <summary>
	/// Sets or creates lyrics with an empty description.
	/// </summary>
	void SetLyrics (string? value)
	{
		// Remove existing lyrics with empty description, and a USLT frame that could not be read.
		DropUnread ("USLT");
		ReplacePlaced (
			_lyricsFrames,
			l => string.IsNullOrEmpty (l.Description),
			string.IsNullOrEmpty (value) ? null : new LyricsFrame (value!));
	}

	/// <summary>
	/// Adds a lyrics frame to the tag.
	/// </summary>
	/// <param name="lyrics">The lyrics frame to add.</param>
	public void AddLyrics (LyricsFrame lyrics)
	{
#if NETSTANDARD2_0 || NETSTANDARD2_1
		if (lyrics is null)
			throw new ArgumentNullException (nameof (lyrics));
#else
		ArgumentNullException.ThrowIfNull (lyrics);
#endif
		AddPlaced (_lyricsFrames, lyrics);
	}

	/// <summary>
	/// Removes all lyrics with the specified language and description.
	/// </summary>
	/// <param name="language">The language code to match (null matches any).</param>
	/// <param name="description">The description to match (null matches any).</param>
	public void RemoveLyrics (string? language = null, string? description = null)
	{
		RemoveAllPlaced (_lyricsFrames, l =>
			(language is null || l.Language == language) &&
			(description is null || l.Description == description));
		if (language is null && description is null)
			DropUnread ("USLT");
	}

	/// <summary>
	/// Gets the first lyrics matching the specified criteria.
	/// </summary>
	/// <param name="language">The language code to match (null matches any).</param>
	/// <param name="description">The description to match (null matches any).</param>
	/// <returns>The lyrics frame, or null if not found.</returns>
	public LyricsFrame? GetLyricsFrame (string? language = null, string? description = null)
	{
		for (var i = 0; i < _lyricsFrames.Count; i++) {
			var l = _lyricsFrames[i];
			if ((language is null || l.Language == language) &&
				(description is null || l.Description == description))
				return l;
		}
		return null;
	}

	/// <summary>
	/// Adds a unique file identifier frame to the tag.
	/// </summary>
	/// <param name="frame">The UFID frame to add.</param>
	public void AddUniqueFileId (UniqueFileIdFrame frame)
	{
#if NETSTANDARD2_0 || NETSTANDARD2_1
		if (frame is null)
			throw new ArgumentNullException (nameof (frame));
#else
		ArgumentNullException.ThrowIfNull (frame);
#endif
		AddPlaced (_uniqueFileIdFrames, frame);
	}

	/// <summary>
	/// Gets the first unique file identifier frame with the specified owner.
	/// </summary>
	/// <param name="owner">The owner identifier to match (case-insensitive).</param>
	/// <returns>The UFID frame, or null if not found.</returns>
	public UniqueFileIdFrame? GetUniqueFileId (string owner)
	{
		for (var i = 0; i < _uniqueFileIdFrames.Count; i++) {
			if (string.Equals (_uniqueFileIdFrames[i].Owner, owner, StringComparison.OrdinalIgnoreCase))
				return _uniqueFileIdFrames[i];
		}
		return null;
	}

	/// <summary>
	/// Removes all unique file identifier frames with the specified owner.
	/// </summary>
	/// <param name="owner">The owner identifier to match (case-insensitive), or null to remove all.</param>
	public void RemoveUniqueFileIds (string? owner = null)
	{
		if (owner is null) {
			ClearPlaced (_uniqueFileIdFrames);
			DropUnread ("UFID");
			return;
		}

		RemoveAllPlaced (_uniqueFileIdFrames, f =>
			string.Equals (f.Owner, owner, StringComparison.OrdinalIgnoreCase));
	}

	/// <summary>
	/// Adds a synchronized lyrics frame to the tag.
	/// </summary>
	/// <param name="frame">The SYLT frame to add.</param>
	public void AddSyncLyrics (SyncLyricsFrame frame)
	{
#if NETSTANDARD2_0 || NETSTANDARD2_1
		if (frame is null)
			throw new ArgumentNullException (nameof (frame));
#else
		ArgumentNullException.ThrowIfNull (frame);
#endif
		AddPlaced (_syncLyricsFrames, frame);
	}

	/// <summary>
	/// Gets the first synchronized lyrics frame matching the specified criteria.
	/// </summary>
	/// <param name="language">The language code to match (null matches any).</param>
	/// <param name="description">The description to match (null matches any).</param>
	/// <returns>The SYLT frame, or null if not found.</returns>
	public SyncLyricsFrame? GetSyncLyrics (string? language = null, string? description = null)
	{
		for (var i = 0; i < _syncLyricsFrames.Count; i++) {
			var frame = _syncLyricsFrames[i];
			if ((language is null || frame.Language == language) &&
				(description is null || frame.Description == description))
				return frame;
		}
		return null;
	}

	/// <summary>
	/// Removes all synchronized lyrics frames matching the specified criteria.
	/// </summary>
	/// <param name="language">The language code to match (null matches any).</param>
	/// <param name="description">The description to match (null matches any).</param>
	public void RemoveSyncLyrics (string? language = null, string? description = null)
	{
		if (language is null && description is null) {
			ClearPlaced (_syncLyricsFrames);
			DropUnread ("SYLT");
			return;
		}

		RemoveAllPlaced (_syncLyricsFrames, f =>
			(language is null || f.Language == language) &&
			(description is null || f.Description == description));
	}

	/// <summary>
	/// Adds a general encapsulated object frame to the tag.
	/// </summary>
	/// <param name="frame">The GEOB frame to add.</param>
	public void AddGeneralObject (GeneralObjectFrame frame)
	{
#if NETSTANDARD2_0 || NETSTANDARD2_1
		if (frame is null)
			throw new ArgumentNullException (nameof (frame));
#else
		ArgumentNullException.ThrowIfNull (frame);
#endif
		AddPlaced (_generalObjectFrames, frame);
	}

	/// <summary>
	/// Gets the first general encapsulated object frame matching the specified criteria.
	/// </summary>
	/// <param name="description">The description to match (case-insensitive), or null to match any.</param>
	/// <returns>The GEOB frame, or null if not found.</returns>
	public GeneralObjectFrame? GetGeneralObject (string? description = null)
	{
		for (var i = 0; i < _generalObjectFrames.Count; i++) {
			if (description is null ||
				string.Equals (_generalObjectFrames[i].Description, description, StringComparison.OrdinalIgnoreCase))
				return _generalObjectFrames[i];
		}
		return null;
	}

	/// <summary>
	/// Removes all general encapsulated object frames matching the specified description.
	/// </summary>
	/// <param name="description">The description to match (case-insensitive), or null to remove all.</param>
	public void RemoveGeneralObjects (string? description = null)
	{
		if (description is null) {
			ClearPlaced (_generalObjectFrames);
			DropUnread ("GEOB");
			return;
		}

		RemoveAllPlaced (_generalObjectFrames, f =>
			string.Equals (f.Description, description, StringComparison.OrdinalIgnoreCase));
	}

	/// <summary>
	/// Adds a private frame to the tag.
	/// </summary>
	/// <param name="frame">The PRIV frame to add.</param>
	public void AddPrivateFrame (PrivateFrame frame)
	{
#if NETSTANDARD2_0 || NETSTANDARD2_1
		if (frame is null)
			throw new ArgumentNullException (nameof (frame));
#else
		ArgumentNullException.ThrowIfNull (frame);
#endif
		AddPlaced (_privateFrames, frame);
	}

	/// <summary>
	/// Gets the first private frame with the specified owner ID.
	/// </summary>
	/// <param name="ownerId">The owner ID to match (case-insensitive), or null to match any.</param>
	/// <returns>The PRIV frame, or null if not found.</returns>
	public PrivateFrame? GetPrivateFrame (string? ownerId = null)
	{
		for (var i = 0; i < _privateFrames.Count; i++) {
			if (ownerId is null ||
				string.Equals (_privateFrames[i].OwnerId, ownerId, StringComparison.OrdinalIgnoreCase))
				return _privateFrames[i];
		}
		return null;
	}

	/// <summary>
	/// Removes all private frames with the specified owner ID.
	/// </summary>
	/// <param name="ownerId">The owner ID to match (case-insensitive), or null to remove all.</param>
	public void RemovePrivateFrames (string? ownerId = null)
	{
		if (ownerId is null) {
			ClearPlaced (_privateFrames);
			DropUnread ("PRIV");
			return;
		}

		RemoveAllPlaced (_privateFrames, f =>
			string.Equals (f.OwnerId, ownerId, StringComparison.OrdinalIgnoreCase));
	}

	/// <summary>
	/// Adds a chapter frame to the tag.
	/// </summary>
	/// <param name="frame">The CHAP frame to add.</param>
	public void AddChapter (ChapterFrame frame)
	{
#if NETSTANDARD2_0 || NETSTANDARD2_1
		if (frame is null)
			throw new ArgumentNullException (nameof (frame));
#else
		ArgumentNullException.ThrowIfNull (frame);
#endif
		AddPlaced (_chapterFrames, frame);
	}

	/// <summary>
	/// Gets a chapter frame by element ID.
	/// </summary>
	/// <param name="elementId">The element ID to match (case-sensitive), or null to get the first chapter.</param>
	/// <returns>The CHAP frame, or null if not found.</returns>
	public ChapterFrame? GetChapter (string? elementId = null)
	{
		for (var i = 0; i < _chapterFrames.Count; i++) {
			if (elementId is null || _chapterFrames[i].ElementId == elementId)
				return _chapterFrames[i];
		}
		return null;
	}

	/// <summary>
	/// Removes a chapter frame by element ID.
	/// </summary>
	/// <param name="elementId">The element ID to match (case-sensitive), or null to remove all chapters.</param>
	public void RemoveChapters (string? elementId = null)
	{
		if (elementId is null) {
			ClearPlaced (_chapterFrames);
			DropUnread ("CHAP");
			return;
		}

		RemoveAllPlaced (_chapterFrames, f => f.ElementId == elementId);
	}

	/// <summary>
	/// Adds a table of contents frame to the tag.
	/// </summary>
	/// <param name="frame">The CTOC frame to add.</param>
	public void AddTableOfContents (TableOfContentsFrame frame)
	{
#if NETSTANDARD2_0 || NETSTANDARD2_1
		if (frame is null)
			throw new ArgumentNullException (nameof (frame));
#else
		ArgumentNullException.ThrowIfNull (frame);
#endif
		AddPlaced (_tableOfContentsFrames, frame);
	}

	/// <summary>
	/// Gets the top-level table of contents frame, or the first one if none is marked top-level.
	/// </summary>
	/// <returns>The CTOC frame, or null if no table of contents exists.</returns>
#pragma warning disable CA1024 // Method has business logic to find top-level TOC first
	public TableOfContentsFrame? GetTableOfContents ()
#pragma warning restore CA1024
	{
		// First try to find the top-level TOC
		for (var i = 0; i < _tableOfContentsFrames.Count; i++) {
			if (_tableOfContentsFrames[i].IsTopLevel)
				return _tableOfContentsFrames[i];
		}

		// Fall back to first TOC if no top-level exists
		return _tableOfContentsFrames.Count > 0 ? _tableOfContentsFrames[0] : null;
	}

	/// <summary>
	/// Gets a table of contents frame by element ID.
	/// </summary>
	/// <param name="elementId">The element ID to match (case-sensitive).</param>
	/// <returns>The CTOC frame, or null if not found.</returns>
	public TableOfContentsFrame? GetTableOfContentsById (string elementId)
	{
		for (var i = 0; i < _tableOfContentsFrames.Count; i++) {
			if (_tableOfContentsFrames[i].ElementId == elementId)
				return _tableOfContentsFrames[i];
		}
		return null;
	}

	/// <summary>
	/// Removes a table of contents frame by element ID.
	/// </summary>
	/// <param name="elementId">The element ID to match (case-sensitive), or null to remove all.</param>
	public void RemoveTableOfContents (string? elementId = null)
	{
		if (elementId is null) {
			ClearPlaced (_tableOfContentsFrames);
			DropUnread ("CTOC");
			return;
		}

		RemoveAllPlaced (_tableOfContentsFrames, f => f.ElementId == elementId);
	}

	static string GetFrameId (ReadOnlySpan<byte> data)
	{
		if (data.Length < 4)
			return string.Empty;

		// Frame ID must be uppercase A-Z or 0-9
		for (var i = 0; i < 4; i++) {
			var c = data[i];
			if (!((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')))
				return string.Empty;
		}

		return System.Text.Encoding.ASCII.GetString (data.Slice (0, 4));
	}

	static int GetFrameSize (ReadOnlySpan<byte> data, byte version)
	{
		if (version == 4) {
			// Syncsafe integer (7 bits per byte, max 28 bits = 268MB)
			return GetFrameSizeSyncsafe (data);
		} else {
			// Big-endian 32-bit unsigned, cast to uint to avoid overflow when MSB >= 0x80.
			// Values > int.MaxValue are unrealistic for frame sizes and will fail
			// bounds checking in the caller, so we safely cast back to int.
			return (int)(((uint)data[0] << 24) |
						 ((uint)data[1] << 16) |
						 ((uint)data[2] << 8) |
						 (uint)data[3]);
		}
	}

	/// <summary>
	/// Decodes a syncsafe integer (7 bits per byte) used in ID3v2.4 frame sizes.
	/// Also used as fallback for buggy taggers that write syncsafe sizes in v2.3.
	/// </summary>
	static int GetFrameSizeSyncsafe (ReadOnlySpan<byte> data)
	{
		return ((data[0] & 0x7F) << 21) |
			   ((data[1] & 0x7F) << 14) |
			   ((data[2] & 0x7F) << 7) |
			   (data[3] & 0x7F);
	}

	static int GetExtendedHeaderSize (ReadOnlySpan<byte> data, byte version)
	{
		if (data.Length < 4)
			return 0;

		if (version == 4) {
			// v2.4: Size is syncsafe and INCLUDES the size field itself
			return ((data[0] & 0x7F) << 21) |
				   ((data[1] & 0x7F) << 14) |
				   ((data[2] & 0x7F) << 7) |
				   (data[3] & 0x7F);
		} else {
			// v2.3: Size is big-endian and EXCLUDES the size field
			// Total size = 4 (size field) + extended header size
			var extSize = (int)(((uint)data[0] << 24) |
								((uint)data[1] << 16) |
								((uint)data[2] << 8) |
								(uint)data[3]);
			return extSize + 4;
		}
	}

	/// <summary>
	/// Gets the frame ID for ID3v2.2 (3-byte) frames.
	/// </summary>
	static string GetFrameIdV22 (ReadOnlySpan<byte> data)
	{
		if (data.Length < 3)
			return string.Empty;

		// Frame ID must be uppercase A-Z or 0-9
		for (var i = 0; i < 3; i++) {
			var c = data[i];
			if (!((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')))
				return string.Empty;
		}

		var v22Id = System.Text.Encoding.ASCII.GetString (data.Slice (0, 3));

		// The v2.3 ID, or the 3-character ID of a frame that has none.
		return Id3v22FrameIds.TryGetV23Id (v22Id, out var mapped) ? mapped : v22Id;
	}

	/// <summary>
	/// Gets the frame size for ID3v2.2 (3-byte big-endian).
	/// </summary>
	static int GetFrameSizeV22 (ReadOnlySpan<byte> data)
	{
		// 3-byte big-endian unsigned integer
		return (data[0] << 16) | (data[1] << 8) | data[2];
	}

	/// <summary>
	/// Removes ID3v2 unsynchronization from the data.
	/// </summary>
	/// <remarks>
	/// ID3v2 unsynchronization replaces 0xFF followed by 0x00 or any byte >= 0xE0
	/// with 0xFF 0x00 to avoid false sync patterns. This method reverses the process
	/// by removing the inserted 0x00 bytes after 0xFF.
	/// </remarks>
	static byte[] RemoveUnsynchronization (ReadOnlySpan<byte> data)
	{
		// First pass: count the output size
		var outputSize = 0;
		for (var i = 0; i < data.Length; i++) {
			outputSize++;
			// Skip the 0x00 that was inserted after 0xFF
			if (data[i] == 0xFF && i + 1 < data.Length && data[i + 1] == 0x00)
				i++;
		}

		// If no unsynchronization was found, return copy of original
		if (outputSize == data.Length)
			return data.ToArray ();

		// Second pass: build the output
		var output = new byte[outputSize];
		var outIndex = 0;
		for (var i = 0; i < data.Length; i++) {
			output[outIndex++] = data[i];
			// Skip the 0x00 that was inserted after 0xFF
			if (data[i] == 0xFF && i + 1 < data.Length && data[i + 1] == 0x00)
				i++;
		}

		return output;
	}

	/// <summary>
	/// Processes ID3v2 frame flags and transforms the frame content accordingly.
	/// </summary>
	/// <remarks>
	/// <para>ID3v2.3 format flags (byte 9):</para>
	/// <list type="bullet">
	/// <item><description>bit 7 (0x80): compression</description></item>
	/// <item><description>bit 6 (0x40): encryption</description></item>
	/// <item><description>bit 5 (0x20): grouping identity</description></item>
	/// </list>
	/// <para>ID3v2.4 format flags (byte 9):</para>
	/// <list type="bullet">
	/// <item><description>bit 6 (0x40): grouping identity</description></item>
	/// <item><description>bit 3 (0x08): compression</description></item>
	/// <item><description>bit 2 (0x04): encryption</description></item>
	/// <item><description>bit 1 (0x02): unsynchronization</description></item>
	/// <item><description>bit 0 (0x01): data length indicator</description></item>
	/// </list>
	/// <para>
	/// When multiple flags are set, the extra data follows the flags' order: in ID3v2.3 the decompressed size (4 bytes),
	/// then the group identity (1 byte) (https://id3.org/id3v2.3.0 §3.3.1); in ID3v2.4 the group identity (1 byte), then
	/// the data length indicator (4 bytes) (https://id3.org/id3v2.4.0-structure §4.1.2).
	/// </para>
	/// </remarks>
	static ReadOnlySpan<byte> ProcessFrameFlags (ReadOnlySpan<byte> content, byte formatFlags, int majorVersion, InflateBudget budget, int inflateAtMost = int.MaxValue)
	{
		if (content.Length == 0 || formatFlags == 0)
			return content;

		var offset = 0;

		// Parse flags based on version
		bool hasGrouping, hasCompression, hasEncryption, hasUnsync, hasDataLengthIndicator;
		if (majorVersion == 4) {
			// ID3v2.4 flags
			hasGrouping = (formatFlags & 0x40) != 0;
			hasCompression = (formatFlags & 0x08) != 0;
			hasEncryption = (formatFlags & 0x04) != 0;
			hasUnsync = (formatFlags & 0x02) != 0;
			hasDataLengthIndicator = (formatFlags & 0x01) != 0;
		} else {
			// ID3v2.3 flags
			hasGrouping = (formatFlags & 0x20) != 0;
			hasCompression = (formatFlags & 0x80) != 0;
			hasEncryption = (formatFlags & 0x40) != 0;
			hasUnsync = false; // Per-frame unsync is v2.4 only
			hasDataLengthIndicator = false; // Separate flag is v2.4 only
		}

		// An encrypted frame is not text. The method byte is not a text encoding.
		if (hasEncryption)
			return ReadOnlySpan<byte>.Empty;

		// The extra bytes follow the flags' order (#272). v2.3 §3.3.1: the decompressed size (compression), then the
		// group byte. v2.4 §4.1.2: the group byte, then the data length indicator.
		var groupFirst = majorVersion == 4;
		if (hasGrouping && groupFirst) {
			if (content.Length <= offset)
				return content;
			offset += 1;
		}

		// v2.4: Skip data length indicator if present (4-byte syncsafe integer)
		// v2.3 with compression: first 4 bytes are decompressed size (handled in decompression)
		int decompressedSize = 0;
		if (majorVersion == 4 && hasDataLengthIndicator) {
			// A compressed frame without its size field is not text.
			if (content.Length < offset + 4)
				return hasCompression ? ReadOnlySpan<byte>.Empty : content;
			decompressedSize = ReadSyncsafeInt32 (content.Slice (offset, 4));
			offset += 4;
		} else if (majorVersion == 3 && hasCompression) {
			// v2.3: 4-byte big-endian decompressed size precedes compressed data
			if (content.Length < offset + 4)
				return ReadOnlySpan<byte>.Empty;
			decompressedSize = (content[offset] << 24) | (content[offset + 1] << 16) |
							   (content[offset + 2] << 8) | content[offset + 3];
			offset += 4;
		}

		if (hasGrouping && !groupFirst) {
			// A compressed frame with nothing to inflate is not text.
			if (content.Length <= offset)
				return hasCompression ? ReadOnlySpan<byte>.Empty : content;
			offset += 1;
		}

		var data = content.Slice (offset);

		// Apply per-frame unsynchronization if set (v2.4 only)
		byte[]? unsyncBuffer = null;
		if (hasUnsync) {
			unsyncBuffer = RemoveUnsynchronization (data);
			data = unsyncBuffer;
		}

		// A compressed frame that does not inflate is not text. Skip it. Nor is one whose inflation the tag's budget
		// cannot hold (#275): the caller keeps it as stored.
		if (hasCompression) {
			if (decompressedSize <= 0 || !budget.TryTake (decompressedSize))
				return ReadOnlySpan<byte>.Empty;

			var decompressed = DecompressZlib (data, decompressedSize, inflateAtMost);
			if (decompressed is null)
				return ReadOnlySpan<byte>.Empty;

			return decompressed;
		}

		return data;
	}

	static string? ResolveGenreDisplay (string? raw, int version)
	{
		if (raw is null || raw.Length == 0)
			return null;

		var genres = new List<string> (2);
		return CollectGenres (raw, version, genres);
	}

	static void AddResolvedGenres (List<string> target, string raw, int version)
	{
		if (raw.Length == 0)
			return;

		CollectGenres (raw, version, target);
	}

	// ID3v2.3 TCON: "(n)" is an ID3v1 reference, "(n)text" is that reference plus a
	// refinement, and "((" begins a refinement whose text starts with '('. "(RX)" and
	// "(CR)" are Remix and Cover. ID3v2.4 also accepts a bare numeric string.
	static string? CollectGenres (string raw, int version, List<string> target)
	{
		var start = target.Count;
		if (raw.Length >= 2 && raw[0] == '(' && raw[1] == '(') {
			var text = raw.Substring (1);
			target.Add (text);
			return text;
		}

		if (raw[0] != '(') {
			var text = ResolveNumericGenre (raw, version) ?? raw;
			target.Add (text);
			return text;
		}

		var index = 0;
		string? refinement = null;
		var sawReference = false;
		while (index < raw.Length) {
			if (raw[index] != '(' || (index + 1 < raw.Length && raw[index + 1] == '(')) {
				refinement = raw[index] == '(' ? raw.Substring (index + 1) : raw.Substring (index);
				break;
			}

			var close = raw.IndexOf (')', index + 1);
			if (close < 0) {
				refinement = raw.Substring (index);
				break;
			}

			var token = raw.Substring (index + 1, close - index - 1);
			if (!TryResolveGenreToken (token, out var name)) {
				refinement = raw.Substring (index);
				break;
			}

			sawReference = true;
			if (name is not null)
				target.Add (name);
			index = close + 1;
		}

		if (!sawReference) {
			target.Add (raw);
			return raw;
		}

		if (refinement is { Length: > 0 })
			target.Add (refinement);

		if (target.Count == start) {
			target.Add (raw);
			return raw;
		}

		if (refinement is { Length: > 0 })
			return refinement;

		return target[start];
	}

	static string? ResolveNumericGenre (string raw, int version)
	{
		if (version != 4 || !TryParseGenreIndex (raw, out var index))
			return null;

		return Id3v1Genre.GetName (index);
	}

	static bool TryResolveGenreToken (string token, out string? name)
	{
		if (token == "RX") {
			name = "Remix";
			return true;
		}

		if (token == "CR") {
			name = "Cover";
			return true;
		}

		if (!TryParseGenreIndex (token, out var index)) {
			name = null;
			return false;
		}

		name = Id3v1Genre.GetName (index);
		return true;
	}

	// A numeric string is digits only. Signs and surrounding spaces are not an index.
	static bool TryParseGenreIndex (string token, out byte index)
	{
		index = 0;
		if (!IsAllDigits (token))
			return false;

		return byte.TryParse (token, NumberStyles.None, CultureInfo.InvariantCulture, out index);
	}

	static bool IsAllDigits (string value)
	{
		if (value.Length == 0)
			return false;

		for (var i = 0; i < value.Length; i++) {
			var c = value[i];
			if (c < '0' || c > '9')
				return false;
		}

		return true;
	}

	static string? NormalizeYear (string? raw)
	{
		if (raw is null || raw.Length < 4)
			return null;

		var year = raw.Substring (0, 4);
		if (!IsAllDigits (year))
			return null;

		return uint.TryParse (year, NumberStyles.None, CultureInfo.InvariantCulture, out _) ? year : null;
	}

	static string? NormalizeReleaseTimestamp (string? raw)
	{
		if (NormalizeYear (raw) is null)
			return null;

		return raw;
	}

	// stored is the unsynchronised tag body. decodedCount is how many bytes remain
	// after FF 00 pairs are removed. The returned length includes those inserted zeros.
	static int StoredBytesForDecodedPrefix (ReadOnlySpan<byte> stored, int decodedCount)
	{
		if (decodedCount <= 0)
			return 0;

		var decoded = 0;
		var index = 0;
		while (index < stored.Length && decoded < decodedCount) {
			var value = stored[index];
			index++;
			decoded++;
			if (value == 0xFF && index < stored.Length && stored[index] == 0x00)
				index++;
		}

		return index;
	}

	/// <summary>
	/// Reads a 4-byte syncsafe integer.
	/// </summary>
	static int ReadSyncsafeInt32 (ReadOnlySpan<byte> data)
	{
		return ((data[0] & 0x7F) << 21) |
			   ((data[1] & 0x7F) << 14) |
			   ((data[2] & 0x7F) << 7) |
			   (data[3] & 0x7F);
	}

	/// <summary>
	/// Decompresses zlib-compressed data.
	/// </summary>
	/// <param name="data">The zlib data.</param>
	/// <param name="expectedSize">The decompressed size the frame declares; the bounds are checked against it.</param>
	/// <param name="atMost">Inflate only this many bytes from the start, for a caller that needs only those.</param>
	static byte[]? DecompressZlib (ReadOnlySpan<byte> data, int expectedSize, int atMost = int.MaxValue)
	{
		const int MaxDecompressedBytes = 16 * 1024 * 1024;
		// A repeated byte passes 1000:1 (about 1001:1 at 800 KB) and stays under 16 MiB.
		// 1100 keeps that legal frame. The cap still bounds the allocation.
		const int MaxExpansionRatio = 1100;
		if (data.Length < 2 || expectedSize <= 0 || expectedSize > MaxDecompressedBytes)
			return null;
		if ((long)expectedSize > (long)data.Length * MaxExpansionRatio)
			return null;

		try {
			// zlib format: CMF (1 byte) + FLG (1 byte) + compressed data + Adler-32 (4 bytes)
			// Skip the 2-byte zlib header, DeflateStream expects raw deflate
			var deflateData = data.Slice (2);

			// Remove Adler-32 checksum at the end if present (4 bytes)
			if (deflateData.Length >= 4)
				deflateData = deflateData.Slice (0, deflateData.Length - 4);

			using var input = new System.IO.MemoryStream (deflateData.ToArray ());
			using var deflate = new System.IO.Compression.DeflateStream (input, System.IO.Compression.CompressionMode.Decompress);

			// expectedSize is already within the cap. A full read returns this buffer.
			var prefix = atMost < expectedSize;
			var buffer = new byte[prefix ? atMost : expectedSize];
			var total = 0;
			while (total < buffer.Length) {
				var read = deflate.Read (buffer, total, buffer.Length - total);
				if (read == 0)
					break;
				total += read;
			}

			if (total == 0)
				return null;

			// A prefix read accepts what a full read accepts: the rest is inflated through a small buffer and counted,
			// so a stream that inflates past the declared size is refused here too, with no more allocated.
			if (prefix && total == buffer.Length) {
				var counted = total;
				var scratch = new byte[Math.Min (4096, expectedSize)];
				while (counted < expectedSize) {
					var read = deflate.Read (scratch, 0, Math.Min (scratch.Length, expectedSize - counted));
					if (read == 0)
						break;
					counted += read;
				}
			}

			var extra = new byte[1];
			if (deflate.Read (extra, 0, 1) > 0)
				return null;

			if (total == buffer.Length)
				return buffer;

			var inflated = new byte[total];
			Array.Copy (buffer, 0, inflated, 0, total);
			return inflated;
		} catch (System.IO.InvalidDataException) {
			return null;
		} catch (System.IO.IOException) {
			return null;
		} catch (ArgumentOutOfRangeException) {
			return null;
		}
	}
}
