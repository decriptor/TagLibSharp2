// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Runtime.InteropServices;
using TagLibSharp2.Ape;
using TagLibSharp2.Core;
using TagLibSharp2.Id3;
using TagLibSharp2.Id3.Id3v2;

#pragma warning disable CA2000 // Dispose objects before losing scope - factory method pattern

namespace TagLibSharp2.Aac;

/// <summary>
/// Represents a raw AAC file: an ADTS or ADIF stream with optional ID3v2, APEv2, and ID3v1 tags.
/// </summary>
/// <remarks>
/// <para>
/// File structure:
/// </para>
/// <code>
/// [ID3v2 tag]          optional (https://id3.org/id3v2.4.0-structure)
/// [ADTS frames | ADIF header + raw data blocks]   (ISO/IEC 13818-7 §6.1, §6.2)
/// [APEv2 tag]          optional (https://wiki.hydrogenaud.io/index.php?title=APEv2_specification)
/// [ID3v1 tag]          optional, last 128 bytes (https://id3.org/ID3v1)
/// </code>
/// <para>
/// <see cref="Tag"/> reads ID3v2 first, then APEv2, then ID3v1, and writes every tag the file has.
/// A file with no tag gets an ID3v2 tag on the first write through <see cref="EnsureId3v2Tag"/>.
/// </para>
/// <para>
/// Saving rewrites only the tags. The bytes between the end of the original ID3v2 tag and the start
/// of the trailing tags are copied unchanged, so every ADTS frame stays byte-identical.
/// </para>
/// <para>
/// AAC inside an MP4 container is read by <see cref="Mp4.Mp4File"/>.
/// </para>
/// </remarks>
public sealed class AacFile : IMediaFile, IPictureSkippable
{
	/// <summary>
	/// Gets whether picture bytes were loaded. False after a read with
	/// <see cref="MediaReadOptions.SkipPictures"/>.
	/// </summary>
	public bool PicturesLoaded { get; private set; } = true;

	void IPictureSkippable.MarkPicturesSkipped () => MarkPicturesSkipped ();

	internal void MarkPicturesSkipped ()
	{
		PicturesLoaded = false;
		PictureSkip.Forget (Tag);
	}

	/// <summary>The files this object describes; a save from caller bytes must be one of them (#178).</summary>
	internal SourceLength Source { get; } = new ();

	bool _disposed;
	TagCreation? _creation;
	IFileSystem? _sourceFileSystem;

	// The first byte after the leading ID3v2 tag's header, size, and footer: where the read placed the audio start,
	// even when the tag's body did not parse. Render places the tail against it, as the read did.
	long _audioStart;

	// The APEv2 tag this file's read produced. A save writes it back with the header it had. Any other tag, a new
	// one or one assigned in its place (parsed elsewhere or taken from another file), gets a header and a footer,
	// as ffmpeg writes it; some readers (mediainfo) find the tag only through the header.
	ApeTag? _readApeTag;

	// The layout the file holds for _readApeTag after a save over the source wrote it; null after a read, where the
	// tag's own read layout is the file's.
	bool? _readApeHeader;

	// A stack of ID3v2 tags, or a run of ID3v1 tags, read as one (#195): the merged tag as read, rendered. A save whose tag
	// renders the same keeps the stack or run as it is; any other writes the one tag in its place.
	BinaryData? _stackAsRead;
	BinaryData? _runAsRead;

	AacFile ()
	{
	}

	/// <summary>
	/// Gets the source file path if the file was read from disk.
	/// </summary>
	public string? SourcePath { get; private set; }

	/// <summary>
	/// Gets or sets the ID3v2 tag in front of the stream. Set to null to remove it on save.
	/// </summary>
	/// <remarks>
	/// A save writes no ID3v2 tag that holds no frame (ID3v2.3.0 section 3.3, ID3v2.4.0 section 4) unless it is the tag
	/// the file was read with, empty as it was read (#269). After a successful save over the file that wrote no tag
	/// because this one was empty, the object goes on as a fresh read of the saved file would: this property keeps the
	/// same tag, cleared and made ID3v2.4, as a view creates one. A save elsewhere, a refused or failed save, and a save
	/// with no edit leave it as it was.
	/// </remarks>
	public Id3v2Tag? Id3v2Tag { get; set; }

	/// <summary>
	/// Gets or sets the APEv2 tag after the stream. Set to null to remove it on save.
	/// </summary>
	public ApeTag? ApeTag {
		get => _apeTag;
		set {
			_apeTag = value;
			_apeGone = false;
		}
	}

	ApeTag? _apeTag;

	// The APE tag the view shows: an emptied tag a save over the source did not write is held for a caller who holds it
	// (review 2 B1) and written again once it holds a value, but the file holds no APE tag, so the view goes on as a fresh
	// read of that file does, its first write creating an ID3v2 tag.
	ApeTag? ViewApe => _apeGone && _apeTag is { StoresNothing: true } ? null : _apeTag;

	// Whether the source holds no APE tag for the tag held: set by a save over the source that wrote none, cleared by one
	// that wrote it, and by an assignment. A save elsewhere does not change it (contract suite round 3, R1).
	bool _apeGone;

	/// <summary>
	/// Gets or sets the ID3v1 tag in the last 128 bytes. Set to null to remove it on save.
	/// </summary>
	/// <remarks>
	/// A save writes no ID3v1 tag with no field set unless it is the tag the file was read with, blank as it was read
	/// (#269). After a successful save over the file that wrote no ID3v1 tag because this one was blank, the object goes
	/// on as a fresh read of the saved file would and this property is null: a reference to the tag taken before that
	/// save no longer belongs to the file. A save elsewhere, a refused or failed save, and a save with no edit leave it as
	/// it was.
	/// </remarks>
	public Id3v1Tag? Id3v1Tag { get; set; }

	/// <summary>
	/// Gets the size in bytes of the ID3v2 tag of the file the object describes (0 if none): the one it read or, after
	/// a save over its source, the one that save wrote.
	/// </summary>
	public int Id3v2Size { get; private set; }

	/// <summary>
	/// Gets the stream properties.
	/// </summary>
	public AacAudioProperties? Properties { get; private set; }

	/// <summary>
	/// Gets the duration. Convenience property that delegates to <see cref="Properties"/>.
	/// </summary>
	public TimeSpan? Duration => Properties?.Duration;

	/// <summary>
	/// Gets a value indicating whether this file has an ID3v2 tag.
	/// </summary>
	public bool HasId3v2Tag => Id3v2Tag is not null;

	/// <summary>
	/// Gets a value indicating whether this file has an APEv2 tag.
	/// </summary>
	public bool HasApeTag => ApeTag is not null;

	/// <summary>
	/// Gets a value indicating whether this file has an ID3v1 tag.
	/// </summary>
	public bool HasId3v1Tag => Id3v1Tag is not null;

	/// <inheritdoc />
	/// <remarks>
	/// A <see cref="CombinedTag"/> over ID3v2, APEv2, and ID3v1 in that order. Reads take the first
	/// tag with a value. Writes go to every tag present. Reading the view does not create a stored
	/// tag. The first write on a tagless file creates an ID3v2 tag, and a write that leaves that tag
	/// empty removes it again, so a save writes no empty tag.
	/// </remarks>
	public Tag? Tag => _disposed ? null : CombinedTag.Over (() => [Id3v2Tag, ViewApe, Id3v1Tag],
		_creation ??= new TagCreation (() => new Id3v2Tag (), tag => Id3v2Tag = (Id3v2Tag?)tag));

	/// <inheritdoc />
	IMediaProperties? IMediaFile.AudioProperties => Properties;

	/// <inheritdoc />
	VideoProperties? IMediaFile.VideoProperties => null;

	/// <inheritdoc />
	ImageProperties? IMediaFile.ImageProperties => null;

	/// <inheritdoc />
	MediaTypes IMediaFile.MediaTypes => Properties is not null ? MediaTypes.Audio : MediaTypes.None;

	/// <inheritdoc />
	public MediaFormat Format => MediaFormat.Aac;

	/// <summary>
	/// Returns the ID3v2 tag, creating an empty one when the file has none.
	/// </summary>
	public Id3v2Tag EnsureId3v2Tag ()
	{
		Id3v2Tag ??= new Id3v2Tag ();
		return Id3v2Tag;
	}

	/// <summary>
	/// Reads an AAC file from binary data.
	/// </summary>
	/// <param name="data">The file data.</param>
	/// <returns>A result indicating success or failure.</returns>
	public static AacFileReadResult Read (ReadOnlySpan<byte> data)
	{
		var copy = data.ToArray ();
		using var stream = new MemoryStream (copy, writable: false);
		return ReadSeekable (stream, copy);
	}

	/// <summary>
	/// Reads from memory without copying it when it is backed by an array.
	/// </summary>
	internal static AacFileReadResult Read (ReadOnlyMemory<byte> data)
	{
		if (!MemoryMarshal.TryGetArray (data, out var segment) || segment.Array is null)
			return Read (data.Span);

		using var stream = new MemoryStream (segment.Array, segment.Offset, segment.Count, writable: false);
		return ReadSeekable (stream, data);
	}

	/// <summary>
	/// Reads the tags and walks the frame headers of a stream. The audio payload is skipped, not kept.
	/// A stream that cannot seek is copied once.
	/// </summary>
	internal static AacFileReadResult Read (Stream stream, string? sourcePath, IFileSystem? fileSystem) =>
		Read (stream, sourcePath, fileSystem, default);

	internal static AacFileReadResult Read (Stream stream, string? sourcePath, IFileSystem? fileSystem, MediaReadOptions options)
	{
		AacFileReadResult result;
		if (stream.CanSeek) {
			result = ReadSeekable (stream, default, options);
		} else {
			using var copy = new MemoryStream (StreamBytes.ReadToEnd (stream), writable: false);
			result = ReadSeekable (copy, default, options);
		}

		if (result.IsSuccess) {
			result.File!.SourcePath = sourcePath;
			result.File._sourceFileSystem = fileSystem;
			if (options.SkipPictures)
				result.File.MarkPicturesSkipped ();
		}
		return result;
	}

	// bytes, when given, are the stream's own bytes in memory: the trailing tags are then located and parsed on them
	// directly instead of being read out of the stream again.
	static AacFileReadResult ReadSeekable (Stream stream, ReadOnlyMemory<byte> bytes = default, MediaReadOptions options = default)
	{
		var length = stream.Length;
		if (length < 4)
			return AacFileReadResult.Failure ("Invalid AAC file: data too short");

		var file = new AacFile ();
		long audioStart = 0;
		stream.Position = 0;
		var prefix = StreamBytes.ReadAtMost (stream, Id3v2Header.HeaderSize);
		var header = Id3v2Header.Read (prefix);
		if (header.IsSuccess) {
			// The audio starts after the tag, and after its footer only when one is there (#202), and after every tag
			// stacked behind it, which are read merged with it (#195).
			audioStart = Math.Min ((long)header.Header.TotalSizeIn (stream, 0), length);
			audioStart = Id3v2Tag.StackEnd (stream, audioStart, length);
			stream.Position = 0;
			int stacked;
			var droppedPictures = false;
			var tag = options.SkipPictures
				? Id3v2Tag.ReadStackWithoutPictures (stream, audioStart, out stacked, out droppedPictures)
				: Id3v2Tag.ReadStack (StreamBytes.ReadAtMost (stream, (int)audioStart), new InflateBudget (), out stacked);
			if (tag.IsSuccess && tag.Tag is not null) {
				file.Id3v2Tag = tag.Tag;
				file.Id3v2Size = tag.BytesConsumed;
				if (stacked > 1)
					file._stackAsRead = tag.Tag.RenderAsRead ();
				// A tag empty only for the pictures left out is not one the file holds empty (#269).
				file._heldEmptyId3v2 = droppedPictures ? null : EmptiedId3.HeldEmpty (tag.Tag);
			}
		}

		file._audioStart = audioStart;
		var tail = bytes.Length == length
			? AacTail.Locate (new AacTailSource (bytes.Span), audioStart, readTags: true, options.SkipPictures)
			: AacTail.Locate (new AacTailSource (stream), audioStart, readTags: true, options.SkipPictures);
		file.TakeTags (tail);
		if (tail.Id3v1Tag is { } run && tail.Id3v1Start < length - Id3v1Tag.TagSize)
			file._runAsRead = run.Render ();
		var audioEnd = tail.AudioEnd;
		if (!AacStream.TryRead (stream, audioStart, audioEnd, out var properties)) {
			file.Dispose ();
			return AacFileReadResult.Failure ("Invalid AAC file: no ADTS frame or ADIF header found");
		}

		file.Properties = properties;
		file.Source.Record (stream.Length);
		return AacFileReadResult.Success (file);
	}

	void TakeTags (AacTail tail)
	{
		ApeTag = tail.ApeTag;
		_readApeTag = tail.ApeTag;
		_readApeHeader = null;
		Id3v1Tag = tail.Id3v1Tag;
		_heldBlankId3v1 = EmptiedId3.HeldEmpty (tail.Id3v1Tag);
	}

	// The empty tags the file the object describes holds as they were read; a save writes no other empty tag (#269).
	Id3v2Tag? _heldEmptyId3v2;
	Id3v1Tag? _heldBlankId3v1;

	// After a save over the file it describes, the object holds the tags that file holds (EmptiedId3.Adopted).
	void AdoptId3 (Written written) =>
		(Id3v2Tag, Id3v1Tag, _heldEmptyId3v2, _heldBlankId3v1) = EmptiedId3.Adopted (
			Id3v2Tag, Id3v1Tag,
			wroteId3v2: written.Id3v2.Length > 0 || written.KeptHead > 0,
			wroteId3v1: written.Id3v1.Length > 0,
			// The APE tag the file holds after the save: none once an emptied one was dropped (ViewApe).
			ViewApe);

	/// <summary>
	/// The end of the audio in <paramref name="data"/>, which starts at the first byte after a leading ID3v2 tag and
	/// runs to the end of the file, by <see cref="AacTail.Locate(AacTailSource, long, bool)"/>: the one tail rule detection, both reads and the
	/// save share. Nothing is copied.
	/// </summary>
	internal static long AudioEnd (ReadOnlySpan<byte> data) => AacTail.Locate (new AacTailSource (data), 0, readTags: false).AudioEnd;

	/// <summary>The stream twin of <see cref="AudioEnd(ReadOnlySpan{byte})"/>. The stream position moves.</summary>
	internal static long AudioEnd (Stream stream, long audioStart) =>
		AacTail.Locate (new AacTailSource (stream), audioStart, readTags: false).AudioEnd;

	/// <summary>
	/// Reads an AAC file from a file path.
	/// </summary>
	/// <param name="path">The path to the file.</param>
	/// <param name="fileSystem">Optional file system abstraction for testing.</param>
	/// <returns>A result indicating success or failure.</returns>
	public static AacFileReadResult ReadFromFile (string path, IFileSystem? fileSystem = null)
	{
		var readResult = FileHelper.SafeReadAllBytes (path, fileSystem);
		if (!readResult.IsSuccess)
			return AacFileReadResult.Failure (readResult.Error!);

		return Remember (Read (readResult.Data!.Value), path, fileSystem);
	}

	/// <summary>
	/// Asynchronously reads an AAC file from a file path.
	/// </summary>
	/// <param name="path">The path to the file.</param>
	/// <param name="fileSystem">Optional file system abstraction for testing.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>A task containing a result indicating success or failure.</returns>
	public static async Task<AacFileReadResult> ReadFromFileAsync (
		string path,
		IFileSystem? fileSystem = null,
		CancellationToken cancellationToken = default)
	{
		var readResult = await FileHelper.SafeReadAllBytesAsync (path, fileSystem, cancellationToken)
			.ConfigureAwait (false);
		if (!readResult.IsSuccess)
			return AacFileReadResult.Failure (readResult.Error!);

		return Remember (Read (readResult.Data!.Value), path, fileSystem);
	}

	static AacFileReadResult Remember (AacFileReadResult result, string path, IFileSystem? fileSystem)
	{
		if (result.IsSuccess) {
			result.File!.SourcePath = path;
			result.File._sourceFileSystem = fileSystem;
		}
		return result;
	}

	/// <summary>
	/// Attempts to read an AAC file from binary data.
	/// </summary>
	/// <param name="data">The file data.</param>
	/// <param name="file">When successful, contains the parsed file.</param>
	/// <returns>True if parsing succeeded; otherwise, false.</returns>
	public static bool TryRead (ReadOnlySpan<byte> data, out AacFile? file)
	{
		var result = Read (data);
		file = result.File;
		return result.IsSuccess;
	}

	/// <summary>
	/// Checks whether the data is a raw AAC file, by the rule <see cref="Read(ReadOnlySpan{byte})"/> uses
	/// to find the stream.
	/// </summary>
	/// <param name="data">The data to check.</param>
	/// <returns>
	/// <para>
	/// True when the stream starts at offset 0, or after a leading ID3v2 tag within the next 8 KB. The audio ends at
	/// the first trailing tag (APEv2, a Lyrics3 block in front of ID3v1, or ID3v1) or at the end of the data, and
	/// every check below is made against that end, so a trailing tag never changes the answer. "ADIF" counts only
	/// at the first byte and only when its header parses inside the audio. Each 0xFF byte in the window is judged in turn:
	/// </para>
	/// <list type="bullet">
	/// <item>An ADTS header (sync 0xFFF, layer '00') whose next frame header, inside the audio, names the same stream
	/// makes the data AAC.</item>
	/// <item>An ADTS header whose frame runs to or past the end of the audio cannot be checked. It makes the data AAC
	/// only at the first byte.</item>
	/// <item>An MPEG audio frame header (layer other than '00') ends the search as not AAC when its successor
	/// confirms it or its frame runs past the audio, so an ID3-tagged MP3, even a truncated one, stays MP3.</item>
	/// <item>A header its successor contradicts, or one cut by a trailing tag, is skipped.</item>
	/// </list>
	/// <para>
	/// <see cref="Read(ReadOnlySpan{byte})"/> uses the same rule against the same bytes, so data this accepts opens.
	/// </para>
	/// </returns>
	public static bool IsValidFormat (ReadOnlySpan<byte> data)
	{
		var start = StreamStart (data);
		if (start >= data.Length)
			return false;

		// The audio end is found only when a candidate needs it, on the span, without a copy.
		return AacStream.FindStart (data[start..], SearchBytes (start), -1, out _) >= 0;
	}

	/// <summary>
	/// The stream twin of <see cref="IsValidFormat(ReadOnlySpan{byte})"/>. The stream position moves.
	/// </summary>
	internal static bool IsValidFormat (Stream stream)
	{
		stream.Position = 0;
		var header = Id3v2Header.Read (StreamBytes.ReadAtMost (stream, Id3v2Header.HeaderSize));
		var start = header.IsSuccess
			? (int)Math.Min (Id3v2Tag.StackEnd (stream, header.Header.TotalSizeIn (stream, 0), stream.Length), int.MaxValue)
			: 0;
		return AacStream.FindStart (stream, start, SearchBytes (start), -1, out _) >= 0;
	}

	// A leading ID3v2 tag says this is an audio file, so the first frame may sit after padding, as
	// AacFile.Read allows. Without a tag only offset 0 counts; the .aac extension covers the rest.
	static int SearchBytes (int start) => start > 0 ? AacStream.FirstFrameSearchBytes : 1;

	// The byte after a leading ID3v2 tag (header, body, and a v2.4 footer that is there) and every tag stacked behind it
	// (#195), or 0 without one.
	static int StreamStart (ReadOnlySpan<byte> data)
	{
		var header = Id3v2Header.Read (data);
		if (!header.IsSuccess)
			return 0;
		var total = (long)header.Header.TotalSizeIn (data);
		if (total < data.Length)
			total = Id3v2Tag.StackEnd (data, total);
		return total > int.MaxValue ? int.MaxValue : (int)total;
	}

	// ID3v1 text is Latin-1: a value it cannot hold that no other tag holds fails the save (Id3v1Tag.Latin1Refusal).
	string? Id3v1Refusal () => Id3v1Tag?.Latin1Refusal ("AAC", nameof (AacFile), Id3v2Tag, ApeTag);

	/// <summary>
	/// Renders the file with the current tags.
	/// </summary>
	/// <remarks>
	/// The original file data.
	/// </remarks>
	/// <returns>
	/// The new ID3v2 tag, the original bytes from the end of the read ID3v2 tag to the start of the
	/// trailing tags, the new APEv2 tag, any Lyrics3 block that sat in front of ID3v1, and the new ID3v1 tag.
	/// The APEv2 tag has a header and a footer unless it is the tag that was read and that tag had only a footer.
	/// </returns>
	/// <exception cref="InvalidOperationException">The ID3v1 tag holds text Latin-1 cannot hold that no other tag of the file holds.</exception>
	public BinaryData Render (ReadOnlySpan<byte> originalData)
	{
		if (Id3v1Refusal () is string refusal)
			throw new InvalidOperationException (refusal);
		var rendered = Assemble (originalData, Plan (new AacTailSource (originalData)));
		if (!rendered.IsEmpty)
			_creation?.Settle ([Id3v2Tag, ApeTag, Id3v1Tag]);
		return rendered;
	}

	static BinaryData Assemble (ReadOnlySpan<byte> originalData, Written written)
	{
		using var builder = new BinaryDataBuilder ((int)written.Length);
		builder.Add (written.Id3v2);
		builder.Add (originalData.Slice ((int)written.AudioStart, (int)written.AudioLength));
		builder.Add (written.Ape);
		builder.Add (originalData.Slice ((int)written.LyricsStart, (int)written.LyricsLength));
		builder.Add (written.Id3v1);
		return builder.ToBinaryData ();
	}

	// The file a save writes: the current tags, the audio and any Lyrics3 block in front of ID3v1, both copied from the
	// file at the offsets the object describes.
	readonly record struct Written (
		BinaryData Id3v2,
		long AudioStart,
		long AudioLength,
		BinaryData Ape,
		bool ApeHeader,
		long LyricsStart,
		long LyricsLength,
		BinaryData Id3v1,
		long KeptHead = 0,
		bool KeptRun = false)
	{
		public long Length => Id3v2.Length + AudioLength + Ape.Length + LyricsLength + Id3v1.Length;
	}

	// The read's tail rule against the read's audio start, so a save keeps every frame the read counted. A stack of ID3v2
	// tags or a run of ID3v1 tags whose merged tag renders as it did when read is kept as it is, copied with the audio or
	// from the file, so a save with no edit writes the file as it is; any edit writes one tag in its place (#195).
	Written Plan (AacTailSource source)
	{
		var fileLength = source.Length;
		// An edit that empties a tag drops it (#269).
		var id3v2 = EmptiedId3.Written (Id3v2Tag, _heldEmptyId3v2)?.Render () ?? BinaryData.Empty;
		var keptHead = _stackAsRead is { } stack && stack.Span.SequenceEqual (id3v2.Span) ? Math.Min ((long)Id3v2Size, fileLength) : 0;
		var audioStart = keptHead > 0 ? 0 : Math.Min ((long)Id3v2Size, fileLength);
		var tail = AacTail.Locate (source, Math.Min (_audioStart, fileLength), readTags: false);
		var audioEnd = Math.Max (tail.AudioEnd, audioStart);

		// Lyrics3 belongs in front of ID3v1 and goes when that tag goes.
		var id3v1Tag = EmptiedId3.Written (Id3v1Tag, _heldBlankId3v1);
		var keepsLyrics = id3v1Tag is not null && tail.LyricsStart >= audioEnd && tail.Id3v1Start > tail.LyricsStart;
		// An APE tag that holds nothing is not written (#258).
		var ape = ApeTag is { StoresNothing: false } ? ApeTag : null;
		var apeHeader = ape is not null && ApeTag.HeaderForSave (ape, _readApeTag, _readApeHeader, defaultHeader: true);
		var id3v1 = id3v1Tag?.Render () ?? BinaryData.Empty;
		var keptRun = _runAsRead is { } run && run.Span.SequenceEqual (id3v1.Span) && tail.Id3v1Start >= 0;
		if (keptRun)
			id3v1 = new BinaryData (source.Read (tail.Id3v1Start, (int)(fileLength - tail.Id3v1Start)));
		return new Written (
			keptHead > 0 ? BinaryData.Empty : id3v2,
			audioStart,
			audioEnd - audioStart,
			ape?.RenderWithOptions (apeHeader) ?? BinaryData.Empty,
			apeHeader,
			keepsLyrics ? tail.LyricsStart : 0,
			keepsLyrics ? tail.Id3v1Start - tail.LyricsStart : 0,
			id3v1,
			keptHead,
			keptRun);
	}

	// A save that rewrote the source leaves the object describing the file it wrote (#179), as a read of it would: the
	// audio starts after the ID3v2 tag written (at the start when none was), the tail is found from there, and the
	// APEv2 tag written is the tag read, with the layout it was written with: the file's, not the one it was parsed with.
	FileWriteResult Adopt (FileWriteResult result, Written written, string? source, IFileSystem? fileSystem)
	{
		if (!result.IsSuccess)
			return result;
		_creation?.Settle ([Id3v2Tag, ApeTag, Id3v1Tag]);
		var length = written.Length;
		if (!SavedOverSource.Holds (source, fileSystem, length,
				new WrittenBytes (0, written.Id3v2.Memory),
				new WrittenBytes (written.Id3v2.Length + written.AudioLength, written.Ape.Memory),
				new WrittenBytes (length - written.Id3v1.Length, written.Id3v1.Memory)))
			return result;

		_audioStart = written.Id3v2.Length + written.KeptHead;
		Id3v2Size = (int)(written.Id3v2.Length + written.KeptHead);
		// A stack or run the save replaced is one tag now.
		if (written.KeptHead == 0)
			_stackAsRead = null;
		if (!written.KeptRun)
			_runAsRead = null;
		// No empty APE tag was written (#258), so the file holds none: the tag the object holds, kept for a caller who
		// holds it (review 2 B1), is then not a tag the file read, and a value set next is written with the layout of a
		// tag this file did not read, as a fresh read's view writes it. A save elsewhere does not get here (round 3, R1).
		_apeGone = _apeTag is { StoresNothing: true };
		_readApeTag = _apeGone ? null : _apeTag;
		_readApeHeader = written.ApeHeader;
		AdoptId3 (written);
		_creation?.Written ();
		Source.Rewrote (length);
		return result;
	}

	async Task<FileWriteResult> Adopt (Task<FileWriteResult> save, Written written, string? source, IFileSystem? fileSystem) =>
		Adopt (await save.ConfigureAwait (false), written, source, fileSystem);

	/// <summary>
	/// Saves the file to the specified path using atomic write.
	/// </summary>
	/// <param name="path">The target file path.</param>
	/// <param name="originalData">The bytes of the file this object was read from or, after a save over its source, of the
	/// file that save wrote; the payload is taken from them at the offsets of that file. Bytes of any other length, a
	/// file it saved elsewhere among them, fail with a result, and nothing is written. An object read from a stream or from data has no
	/// source path: the first file it saves over that holds the bytes it describes becomes its source (#280), so the bytes
	/// it read, saved to another copy after that, fail as well.</param>
	/// <param name="fileSystem">Optional file system abstraction for testing.</param>
	/// <returns>A result indicating success or failure.</returns>
	public FileWriteResult SaveToFile (string path, ReadOnlySpan<byte> originalData, IFileSystem? fileSystem = null)
	{
		// A tag a save renders that is too large for its size field fails the save, never throws (#275).
		try {
			if (PictureSkip.Refuse (this, Id3v2Tag) is { } denied)
				return denied;
			if (Id3v1Refusal () is string refusal)
				return FileWriteResult.Failure (refusal);

			if (Source.Refuse ("AAC", originalData.Length) is { } mismatch)
				return mismatch;

			var written = Plan (new AacTailSource (originalData));
			var rendered = Assemble (originalData, written);
			if (rendered.IsEmpty)
				return FileWriteResult.Failure ("Failed to render AAC file");

			fileSystem ??= _sourceFileSystem;
			var source = SavedOverSource.SourceFor (SourcePath, path, fileSystem, originalData);
			return Adopt (AtomicFileWriter.Write (path, rendered.Span, fileSystem), written, source, fileSystem);
		} catch (Id3v2TagTooLargeException tooLarge) {
			return FileWriteResult.Failure (tooLarge.Message);
		}
	}

	/// <summary>
	/// Asynchronously saves the file to the specified path using atomic write.
	/// </summary>
	/// <param name="path">The target file path.</param>
	/// <param name="originalData">The bytes of the file this object was read from or, after a save over its source, of the
	/// file that save wrote; the payload is taken from them at the offsets of that file. Bytes of any other length, a
	/// file it saved elsewhere among them, fail with a result, and nothing is written. An object read from a stream or from data has no
	/// source path: the first file it saves over that holds the bytes it describes becomes its source (#280), so the bytes
	/// it read, saved to another copy after that, fail as well.</param>
	/// <param name="fileSystem">Optional file system abstraction for testing.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>A task containing a result indicating success or failure.</returns>
	public Task<FileWriteResult> SaveToFileAsync (
		string path,
		ReadOnlyMemory<byte> originalData,
		IFileSystem? fileSystem = null,
		CancellationToken cancellationToken = default)
	{
		// A tag a save renders that is too large for its size field fails the save, never throws (#275).
		try {
			if (PictureSkip.Refuse (this, Id3v2Tag) is { } denied)
				return Task.FromResult (denied);
			if (Id3v1Refusal () is string refusal)
				return Task.FromResult (FileWriteResult.Failure (refusal));

			if (Source.Refuse ("AAC", originalData.Length) is { } mismatch)
				return Task.FromResult (mismatch);

			var written = Plan (new AacTailSource (originalData.Span));
			var rendered = Assemble (originalData.Span, written);
			if (rendered.IsEmpty)
				return Task.FromResult (FileWriteResult.Failure ("Failed to render AAC file"));

			if (cancellationToken.IsCancellationRequested)
				return Task.FromResult (FileWriteResult.Failure ("Operation was cancelled"));

			fileSystem ??= _sourceFileSystem;
			var source = SavedOverSource.SourceFor (SourcePath, path, fileSystem, originalData.Span);
			return Adopt (AtomicFileWriter.WriteAsync (path, rendered.Memory, fileSystem, cancellationToken), written, source, fileSystem);
		} catch (Id3v2TagTooLargeException tooLarge) {
			return Task.FromResult (FileWriteResult.Failure (tooLarge.Message));
		}
	}

	/// <summary>
	/// Saves the file to the specified path, copying the audio from <see cref="SourcePath"/>.
	/// </summary>
	/// <remarks>
	/// Writes the same bytes as <see cref="Render"/>: the current ID3v2 tag, the original audio, the current
	/// APEv2 tag, any Lyrics3 block in front of ID3v1, and the current ID3v1 tag. The audio is copied in chunks.
	/// </remarks>
	/// <param name="path">The target file path.</param>
	/// <param name="fileSystem">Optional file system abstraction for testing.</param>
	/// <returns>A result indicating success or failure.</returns>
	public FileWriteResult SaveToFile (string path, IFileSystem? fileSystem = null)
	{
		// A tag a save renders that is too large for its size field fails the save, never throws (#275).
		try {
			if (PictureSkip.Refuse (this, Id3v2Tag) is { } denied)
				return denied;
			if (Id3v1Refusal () is string refusal)
				return FileWriteResult.Failure (refusal);
			if (string.IsNullOrEmpty (SourcePath))
				return FileWriteResult.Failure ("No source path available. File was not read from disk.");

			return SaveFromSource (path, fileSystem ?? _sourceFileSystem);
		} catch (Id3v2TagTooLargeException tooLarge) {
			return FileWriteResult.Failure (tooLarge.Message);
		}
	}

	/// <summary>
	/// Saves the file back to its source path.
	/// </summary>
	/// <param name="fileSystem">Optional file system abstraction for testing.</param>
	/// <returns>A result indicating success or failure.</returns>
	public FileWriteResult SaveToFile (IFileSystem? fileSystem = null)
	{
		// A tag a save renders that is too large for its size field fails the save, never throws (#275).
		try {
			if (PictureSkip.Refuse (this, Id3v2Tag) is { } denied)
				return denied;
			if (Id3v1Refusal () is string refusal)
				return FileWriteResult.Failure (refusal);
			if (string.IsNullOrEmpty (SourcePath))
				return FileWriteResult.Failure ("No source path available. File was not read from disk.");

			return SaveToFile (SourcePath!, fileSystem);
		} catch (Id3v2TagTooLargeException tooLarge) {
			return FileWriteResult.Failure (tooLarge.Message);
		}
	}

	/// <summary>
	/// Asynchronously saves the file to the specified path, copying the audio from <see cref="SourcePath"/>.
	/// </summary>
	/// <remarks>
	/// A source that cannot be opened or rendered is reported before cancellation. A token that is already cancelled returns before the destination is replaced. The copy itself runs to completion.
	/// The bytes match <see cref="Render"/>.
	/// </remarks>
	/// <param name="path">The target file path.</param>
	/// <param name="fileSystem">Optional file system abstraction for testing.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>A task containing a result indicating success or failure.</returns>
	public Task<FileWriteResult> SaveToFileAsync (
		string path,
		IFileSystem? fileSystem = null,
		CancellationToken cancellationToken = default)
	{
		// A tag a save renders that is too large for its size field fails the save, never throws (#275).
		try {
			if (PictureSkip.Refuse (this, Id3v2Tag) is { } denied)
				return Task.FromResult (denied);
			if (Id3v1Refusal () is string refusal)
				return Task.FromResult (FileWriteResult.Failure (refusal));
			if (string.IsNullOrEmpty (SourcePath))
				return Task.FromResult (FileWriteResult.Failure ("No source path available. File was not read from disk."));

			return Task.FromResult (SaveFromSource (path, fileSystem ?? _sourceFileSystem, cancellationToken));
		} catch (Id3v2TagTooLargeException tooLarge) {
			return Task.FromResult (FileWriteResult.Failure (tooLarge.Message));
		}
	}

	// Same bytes as Render. The audio and any Lyrics3 block are copied; the tags are rendered.
	FileWriteResult SaveFromSource (string destinationPath, IFileSystem? fileSystem, CancellationToken cancellationToken = default)
	{
		OpenedFile? source = null;
		byte[]? chunk = null;
		try {
			if (!PathSave.TryOpen (SourcePath!, fileSystem, out source, out var error))
				return error;
			if (Source.Refuse ("AAC", source!.Length, "the source file") is { } changed)
				return changed;

			var opened = source!;
			var written = Plan (new AacTailSource (opened.Stream, opened.Length));
			if (written.Length == 0)
				return FileWriteResult.Failure ("Failed to render AAC file");

			if (cancellationToken.IsCancellationRequested)
				return FileWriteResult.Failure ("Failed to re-read source file: Operation was cancelled");

			chunk = StreamCopy.Rent ();
			var copyBuffer = chunk;
			var stream = opened.Stream;
			var saved = PathSave.Replace (destinationPath, opened, output => {
				StreamCopy.Write (output, written.Id3v2.Span, copyBuffer);
				CopyRange (stream, output, written.AudioStart, written.AudioLength, copyBuffer);
				StreamCopy.Write (output, written.Ape.Span, copyBuffer);
				CopyRange (stream, output, written.LyricsStart, written.LyricsLength, copyBuffer);
				StreamCopy.Write (output, written.Id3v1.Span, copyBuffer);
			});
			source = null;
			return Adopt (saved, written, SourcePath, fileSystem);
		} catch (Exception ex) when (PathSave.IsReadFailure (ex)) {
			return PathSave.ReadFailure (ex);
		} finally {
			source?.Dispose ();
			if (chunk is not null)
				StreamCopy.Return (chunk);
		}
	}

	static void CopyRange (Stream source, Stream destination, long start, long count, byte[] chunk)
	{
		if (count <= 0)
			return;

		if (source.Position != start)
			source.Position = start;
		StreamCopy.Copy (source, destination, count, chunk);
	}

	/// <summary>
	/// Asynchronously saves the file back to its source path.
	/// </summary>
	/// <param name="fileSystem">Optional file system abstraction for testing.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>A task containing a result indicating success or failure.</returns>
	public Task<FileWriteResult> SaveToFileAsync (
		IFileSystem? fileSystem = null,
		CancellationToken cancellationToken = default)
	{
		// A tag a save renders that is too large for its size field fails the save, never throws (#275).
		try {
			if (PictureSkip.Refuse (this, Id3v2Tag) is { } denied)
				return Task.FromResult (denied);
			if (Id3v1Refusal () is string refusal)
				return Task.FromResult (FileWriteResult.Failure (refusal));
			if (string.IsNullOrEmpty (SourcePath))
				return Task.FromResult (FileWriteResult.Failure ("No source path available. File was not read from disk."));

			return SaveToFileAsync (SourcePath!, fileSystem, cancellationToken);
		} catch (Id3v2TagTooLargeException tooLarge) {
			return Task.FromResult (FileWriteResult.Failure (tooLarge.Message));
		}
	}

	/// <summary>
	/// Releases resources held by this instance.
	/// </summary>
	public void Dispose ()
	{
		if (_disposed)
			return;

		Id3v2Tag = null;
		ApeTag = null;
		_readApeTag = null;
		_readApeHeader = null;
		Id3v1Tag = null;
		SourcePath = null;
		_sourceFileSystem = null;
		_disposed = true;
	}
}

/// <summary>
/// Represents the result of reading an AAC file.
/// </summary>
public readonly struct AacFileReadResult : IEquatable<AacFileReadResult>
{
	AacFileReadResult (AacFile? file, string? error)
	{
		File = file;
		Error = error;
	}

	/// <summary>
	/// Gets the parsed file, or null if parsing failed.
	/// </summary>
	public AacFile? File { get; }

	/// <summary>
	/// Gets a value indicating whether parsing succeeded.
	/// </summary>
	public bool IsSuccess => File is not null && Error is null;

	/// <summary>
	/// Gets the error message if parsing failed.
	/// </summary>
	public string? Error { get; }

	/// <summary>
	/// Creates a successful result.
	/// </summary>
	public static AacFileReadResult Success (AacFile file) => new (file, null);

	/// <summary>
	/// Creates a failure result.
	/// </summary>
	public static AacFileReadResult Failure (string error) => new (null, error);

	/// <inheritdoc/>
	public bool Equals (AacFileReadResult other) =>
		ReferenceEquals (File, other.File) && Error == other.Error;

	/// <inheritdoc/>
	public override bool Equals (object? obj) =>
		obj is AacFileReadResult other && Equals (other);

	/// <inheritdoc/>
	public override int GetHashCode () => HashCode.Combine (File, Error);

	/// <summary>
	/// Determines whether two results are equal.
	/// </summary>
	public static bool operator == (AacFileReadResult left, AacFileReadResult right) =>
		left.Equals (right);

	/// <summary>
	/// Determines whether two results are not equal.
	/// </summary>
	public static bool operator != (AacFileReadResult left, AacFileReadResult right) =>
		!left.Equals (right);
}
