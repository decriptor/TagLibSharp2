// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Text;

using TagLibSharp2.Core;

namespace TagLibSharp2.Id3;

/// <summary>
/// Represents an ID3v1 or ID3v1.1 tag.
/// ID3v1 is a fixed 128-byte structure stored at the end of an audio file.
/// </summary>
/// <remarks>
/// Title, Artist and Album hold 30 bytes, Comment 30 (28 with a track number) and Year 4. A longer value is cut to
/// its field on render, as the format holds no more. Text is Latin-1: a save of an MP3, AAC or MPEG-PS file fails,
/// and writes nothing, when a value has a character beyond U+00FF that no other tag of the file holds.
/// </remarks>
public sealed class Id3v1Tag : Tag
{
	/// <summary>
	/// The fixed size of an ID3v1 tag in bytes.
	/// </summary>
	public const int TagSize = 128;

	/// <inheritdoc/>
	public override TagTypes TagType => TagTypes.Id3v1;

	// Field offsets
	const int TitleOffset = 3;
	const int ArtistOffset = 33;
	const int AlbumOffset = 63;
	const int YearOffset = 93;
	const int CommentOffset = 97;
	const int GenreOffset = 127;

	// Field sizes
	const int TitleSize = 30;
	const int ArtistSize = 30;
	const int AlbumSize = 30;
	const int YearSize = 4;
	const int CommentSize = 30;
	const int CommentSizeV11 = 28;

	// ID3v1.1 track number position
	const int TrackNullOffset = 125;
	const int TrackNumberOffset = 126;

	// Backing fields
	string? _title;
	string? _artist;
	string? _album;
	string? _year;
	string? _comment;
	byte _genreIndex = 255;
	uint? _track;

	/// <inheritdoc/>
	public override string? Title {
		get => _title;
		set => _title = NullIfBlank (value);
	}

	/// <inheritdoc/>
	public override string? Artist {
		get => _artist;
		set => _artist = NullIfBlank (value);
	}

	/// <inheritdoc/>
	public override string? Album {
		get => _album;
		set => _album = NullIfBlank (value);
	}

	/// <inheritdoc/>
	public override string? Year {
		get => _year;
		set => _year = NullIfBlank (value);
	}

	/// <inheritdoc/>
	public override string? Comment {
		get => _comment;
		set => _comment = NullIfBlank (value);
	}

	/// <inheritdoc/>
	public override string? Genre {
		get => Id3v1Genre.GetName (_genreIndex);
		set => _genreIndex = Id3v1Genre.GetIndex (value);
	}

	/// <inheritdoc/>
	public override uint? Track {
		get => _track;
		set => _track = value;
	}

	/// <summary>
	/// Gets or sets the raw genre byte index (0-255).
	/// </summary>
	public byte GenreIndex {
		get => _genreIndex;
		set => _genreIndex = value;
	}

	/// <summary>
	/// Gets a value indicating whether this tag uses ID3v1.1 format (has track number).
	/// </summary>
	public bool IsVersion11 => _track.HasValue;

	/// <summary>
	/// Attempts to parse an ID3v1 tag from the provided data.
	/// </summary>
	/// <param name="data">The data to parse (must be at least 128 bytes).</param>
	/// <returns>A result indicating success, failure, or not found.</returns>
	public static TagReadResult<Id3v1Tag> Read (ReadOnlySpan<byte> data)
	{
		if (data.Length < TagSize)
			return TagReadResult<Id3v1Tag>.Failure ("Data is too short for ID3v1 tag");

		// Check for "TAG" magic
		if (data[0] != 'T' || data[1] != 'A' || data[2] != 'G')
			return TagReadResult<Id3v1Tag>.NotFound ();

		var tag = new Id3v1Tag ();

		// Parse fixed-width fields
		tag._title = ReadField (data, TitleOffset, TitleSize);
		tag._artist = ReadField (data, ArtistOffset, ArtistSize);
		tag._album = ReadField (data, AlbumOffset, AlbumSize);
		tag._year = ReadField (data, YearOffset, YearSize);
		tag._genreIndex = data[GenreOffset];

		// Check for ID3v1.1 (track number)
		// If byte 125 is 0 and byte 126 is non-zero, it's v1.1
		if (data[TrackNullOffset] == 0 && data[TrackNumberOffset] != 0) {
			tag._comment = ReadField (data, CommentOffset, CommentSizeV11);
			tag._track = data[TrackNumberOffset];
		} else {
			tag._comment = ReadField (data, CommentOffset, CommentSize);
			tag._track = null;
		}

		return TagReadResult<Id3v1Tag>.Success (tag, TagSize);
	}

	/// <summary>
	/// Attempts to parse an ID3v1 tag from the provided byte array.
	/// </summary>
	/// <param name="data">The byte array to parse.</param>
	/// <returns>A result indicating success, failure, or not found.</returns>
	public static TagReadResult<Id3v1Tag> Read (byte[] data) =>
		Read (data.AsSpan ());

	// The text fields, with the number of characters the field writes: Latin-1 writes one byte a character.
	static readonly (string Name, Func<Tag, string?> Read, Func<Id3v1Tag, int> Size)[] TextFields = [
		("Title", static tag => tag.Title, static _ => TitleSize),
		("Artist", static tag => tag.Artist, static _ => ArtistSize),
		("Album", static tag => tag.Album, static _ => AlbumSize),
		("Year", static tag => tag.Year, static _ => YearSize),
		("Comment", static tag => tag.Comment, static tag => tag._track.HasValue ? CommentSizeV11 : CommentSize),
	];

	// Whether another tag holds what an ID3v1 field writes, so the field is a copy that loses nothing. A field holds one
	// value, so the other tag's value must write the same: the same first characters, without trailing spaces and NULs.
	// Artist also matches a performer of the other tag, which a Performers write gives ID3v1 as its first name (#286).
	// ID3v2.3 (and 2.2) joins TPE1 with "/" (§4.2) and a read keeps the joined text as one performer, so there a run of
	// the names it joins is held too, as an ID3v1 copy of the run writes it.
	static bool Holds (Tag other, string name, Func<Tag, string?> read, string written, int size)
	{
		if (Written (read (other), size) == written)
			return true;
		if (name != "Artist")
			return false;

		var joinsWithSlash = other is Id3v2.Id3v2Tag { Version: <= 3 };
		foreach (var performer in other.Performers) {
			if (Written (performer, size) == written || (joinsWithSlash && HoldsRun (performer, written, size)))
				return true;
		}

		return false;
	}

	// What a field of the given size writes of a value: its first characters, without trailing spaces and NULs. A
	// character the cut splits (a surrogate pair) is kept whole, so only the same character holds it.
	static string? Written (string? value, int size)
	{
		if (value is null || value.Length <= size)
			return NullIfBlank (value);
		var cut = char.IsSurrogatePair (value[size - 1], value[size]) ? size + 1 : size;
		return NullIfBlank (value.Substring (0, cut));
	}

	// Whether a run of the names a "/"-joined text holds writes the value: the run's names, each as a field stores it,
	// joined with "/" and cut to the field. A run longer than the field writes what its first characters write, so no
	// longer run from the same name is tried: the file sets the number of names, and each start costs at most a field.
	static bool HoldsRun (string joined, string written, int size)
	{
		var names = Names (joined);
		var value = string.Join ("/", Names (written));
		var run = new StringBuilder ();
		for (var at = 0; at < names.Length; at++) {
			run.Clear ();
			for (var next = at; next < names.Length && run.Length <= size; next++) {
				if (next > at)
					run.Append ('/');
				run.Append (names[next]);
				if (Written (run.ToString (), size) == value)
					return true;
			}
		}

		return false;
	}

	static string[] Names (string joined) => Array.ConvertAll (joined.Split ('/'), static name => NullIfBlank (name) ?? "");

	/// <summary>
	/// Why a save that writes this tag is refused, or null. ID3v1 text is Latin-1 (ISO 8859-1), so a character beyond
	/// U+00FF would be written as '?', the #209 rule. A field whose text one of <paramref name="others"/> also holds is a
	/// short copy and loses nothing: a write through a file's Tag reaches every tag. Text read from a file is Latin-1,
	/// so only a value set can be refused. The 30-byte field size is the format's, and a longer value is cut to it.
	/// </summary>
	/// <param name="format">The format, as the message names it.</param>
	/// <param name="owner">The file type whose Id3v2Tag the message points to.</param>
	/// <param name="others">The file's other tags.</param>
	internal string? Latin1Refusal (string format, string owner, params Tag?[] others)
	{
		foreach (var (name, read, size) in TextFields) {
			var value = read (this);
			// Only the characters the field writes can become '?', and only they need another tag to hold them.
			if (Written (value, size (this)) is not { } written || !HasNonLatin1 (written)
				|| others.Any (other => other is not null && Holds (other, name, read, written, size (this))))
				continue;
			return $"Cannot save the {format} file: its ID3v1 tag stores Latin-1 text, and {name} ('{value}') has a character Latin-1 cannot hold. Store that text in {owner}.Id3v2Tag, or remove it from the ID3v1 tag.";
		}

		return null;
	}

	static bool HasNonLatin1 (string value)
	{
		foreach (var c in value) {
			if (c > '\u00FF')
				return true;
		}

		return false;
	}

	/// <inheritdoc/>
	public override BinaryData Render ()
	{
		using var builder = new BinaryDataBuilder (TagSize);

		// Magic "TAG"
		builder.Add ((byte)'T');
		builder.Add ((byte)'A');
		builder.Add ((byte)'G');

		// Fixed-width fields
		WriteField (builder, _title, TitleSize);
		WriteField (builder, _artist, ArtistSize);
		WriteField (builder, _album, AlbumSize);
		WriteField (builder, _year, YearSize);

		// Comment field handling differs for v1.0 vs v1.1
		if (_track.HasValue) {
			// ID3v1.1: 28 bytes comment + null + track
			WriteField (builder, _comment, CommentSizeV11);
			builder.Add (0); // Null separator
			builder.Add ((byte)Math.Min (_track.Value, 255));
		} else {
			// ID3v1.0: 30 bytes comment
			WriteField (builder, _comment, CommentSize);
		}

		// Genre
		builder.Add (_genreIndex);

		return builder.ToBinaryData ();
	}

	/// <inheritdoc/>
	public override void Clear ()
	{
		_title = null;
		_artist = null;
		_album = null;
		_year = null;
		_comment = null;
		_genreIndex = 255;
		_track = null;
	}

	/// <summary>
	/// The most ID3v1 tags a run holds (#195): a file one tagger appended an ID3v1 tag to without finding another's holds
	/// two or three, and more is not a run any tagger writes. Blocks before the last <see cref="MaxRun"/> tags are not the
	/// run's, on every carrier, so a crafted file of many "TAG" blocks costs at most this many steps and 2 KB to read, and
	/// the blocks past it stay audio.
	/// </summary>
	internal const int MaxRun = 16;

	/// <summary>
	/// How many ID3v1 tags end <paramref name="data"/> back to back (#195), at most <see cref="MaxRun"/>: the last 128
	/// bytes when they start with "TAG", and each 128 bytes before them that also start with "TAG", down to
	/// <paramref name="floor"/>, the first byte that can be a trailing tag. Each step reads three bytes.
	/// </summary>
	internal static int RunLength (ReadOnlySpan<byte> data, long floor)
	{
		var count = 0;
		var lowest = Math.Max (floor, 0);
		for (var at = (long)data.Length - TagSize; count < MaxRun && at >= lowest && IsMagic (data.Slice ((int)at, 3)); at -= TagSize)
			count++;
		return count;
	}

	/// <summary>
	/// The first byte of the ID3v1 run whose last tag starts at <paramref name="lastTag"/>, no earlier than
	/// <paramref name="floor"/>, found by <paramref name="magicAt"/> (whether the 128 bytes at an offset start with
	/// "TAG"): <see cref="RunLength"/>'s rule on a source that is not in memory. Nothing is parsed or copied.
	/// </summary>
	internal static long RunStart (long lastTag, long floor, Func<long, bool> magicAt)
	{
		var start = lastTag;
		var lowest = Math.Max (floor, 0);
		for (var count = 1; count < MaxRun && start - TagSize >= lowest && magicAt (start - TagSize); count++)
			start -= TagSize;
		return start;
	}

	/// <summary>Whether <paramref name="data"/> starts with "TAG".</summary>
	internal static bool IsMagic (ReadOnlySpan<byte> data) => data.Length >= 3 && data[0] == 'T' && data[1] == 'A' && data[2] == 'G';

	/// <summary>
	/// Reads a run of ID3v1 tags (<see cref="RunLength"/>) as one tag: the last tag, the one every reader reads, with
	/// each field it leaves empty taken from the nearest tag before it that holds one, so a field two tags hold reads the
	/// last one's value, and every value of the run is visible. <paramref name="run"/> is the run's bytes, a whole number
	/// of tags, at most <see cref="MaxRun"/>.
	/// </summary>
	internal static TagReadResult<Id3v1Tag> ReadRun (ReadOnlySpan<byte> run)
	{
		if (run.Length < TagSize)
			return TagReadResult<Id3v1Tag>.NotFound ();
		var last = Read (run.Slice (run.Length - TagSize));
		if (!last.IsSuccess || last.Tag is not { } tag)
			return last;

		// How far back the track and the comment were taken from: 0 for the last tag's own.
		var trackFrom = 0;
		var commentFrom = 0;
		var back = 0;
		for (var at = run.Length - 2 * TagSize; at >= 0; at -= TagSize) {
			if (Read (run.Slice (at, TagSize)).Tag is not { } inner)
				break;
			back++;
			tag._title ??= inner._title;
			tag._artist ??= inner._artist;
			tag._album ??= inner._album;
			tag._year ??= inner._year;
			if (tag._comment is null && inner._comment is { } comment) {
				tag._comment = comment;
				commentFrom = back;
			}

			if (tag._track is null && inner._track is { } track) {
				tag._track = track;
				trackFrom = back;
			}

			if (tag._genreIndex == 255)
				tag._genreIndex = inner._genreIndex;
		}

		// ID3v1.1 keeps the track in comment bytes 28-29: a tag holds a comment longer than 28 or a track, not both.
		// The one from the nearer tag stays, as for every field of the run, and the last tag's own is nearest, so an
		// edit writes the last tag's value whole; the one from further back goes.
		if (tag._track is not null && tag._comment is { Length: > CommentSizeV11 }) {
			if (trackFrom > commentFrom)
				tag._track = null;
			else
				tag._comment = null;
		}

		return TagReadResult<Id3v1Tag>.Success (tag, run.Length);
	}

	// A value as a read of it gives it back: the trailing spaces and NULs that pad a field are trimmed, so a value of
	// spaces alone is no value, and a field with no text is null, as in every other tag type (#211, #268).
	static string? NullIfBlank (string? value)
	{
		if (value is null)
			return null;
		var end = value.Length;
		while (end > 0 && (value[end - 1] == ' ' || value[end - 1] == '\0'))
			end--;
		return end == 0 ? null : value.Substring (0, end);
	}

	/// <inheritdoc/>
	/// <remarks>A genre byte with no name (192-254) is still a stored value, so a tag holding one is not empty.</remarks>
	public override bool IsEmpty => base.IsEmpty && _genreIndex == 255;

	/// <summary>
	/// Reads a null-padded Latin-1 field and trims trailing nulls and spaces. A field with no text reads null.
	/// </summary>
	static string? ReadField (ReadOnlySpan<byte> data, int offset, int size)
	{
		var field = data.Slice (offset, size);

		// Find the end of actual content (trim nulls and spaces from end)
		var end = size;
		while (end > 0 && (field[end - 1] == 0 || field[end - 1] == ' '))
			end--;

		if (end == 0)
			return null;

		return new BinaryData (field[..end]).ToStringLatin1 ();
	}

	/// <summary>
	/// Writes a string to the builder, truncating or null-padding to the specified size.
	/// </summary>
	static void WriteField (BinaryDataBuilder builder, string? value, int size)
	{
		if (string.IsNullOrEmpty (value)) {
			builder.AddZeros (size);
			return;
		}

		var encoded = BinaryData.FromStringLatin1 (value!);
		if (encoded.Length >= size) {
			// Truncate to fit
			builder.Add (encoded.Span[..size]);
		} else {
			// Write value and pad with zeros
			builder.Add (encoded);
			builder.AddZeros (size - encoded.Length);
		}
	}
}
