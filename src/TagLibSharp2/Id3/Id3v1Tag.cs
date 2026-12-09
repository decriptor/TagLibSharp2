// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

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
		set => _title = NullIfEmpty (value);
	}

	/// <inheritdoc/>
	public override string? Artist {
		get => _artist;
		set => _artist = NullIfEmpty (value);
	}

	/// <inheritdoc/>
	public override string? Album {
		get => _album;
		set => _album = NullIfEmpty (value);
	}

	/// <inheritdoc/>
	public override string? Year {
		get => _year;
		set => _year = NullIfEmpty (value);
	}

	/// <inheritdoc/>
	public override string? Comment {
		get => _comment;
		set => _comment = NullIfEmpty (value);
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

	static readonly (string Name, Func<Tag, string?> Read)[] TextFields = [
		("Title", static tag => tag.Title),
		("Artist", static tag => tag.Artist),
		("Album", static tag => tag.Album),
		("Year", static tag => tag.Year),
		("Comment", static tag => tag.Comment),
	];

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
		foreach (var (name, read) in TextFields) {
			var value = read (this);
			if (value is null || !HasNonLatin1 (value) || others.Any (other => other is not null && read (other) == value))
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

		for (var at = run.Length - 2 * TagSize; at >= 0; at -= TagSize) {
			if (Read (run.Slice (at, TagSize)).Tag is not { } inner)
				break;
			tag._title ??= inner._title;
			tag._artist ??= inner._artist;
			tag._album ??= inner._album;
			tag._year ??= inner._year;
			tag._comment ??= inner._comment;
			tag._track ??= inner._track;
			if (tag._genreIndex == 255)
				tag._genreIndex = inner._genreIndex;
		}

		return TagReadResult<Id3v1Tag>.Success (tag, run.Length);
	}

	// A field with no text is null, as in every other tag type (#211, #268).
	static string? NullIfEmpty (string? value) => string.IsNullOrEmpty (value) ? null : value;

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
