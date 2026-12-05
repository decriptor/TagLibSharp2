// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Id3;
using TagLibSharp2.Id3.Id3v2;

namespace TagLibSharp2.Mpeg;

/// <summary>
/// Represents an MP3 audio file with its metadata tags.
/// </summary>
/// <remarks>
/// <para>
/// MP3 files can contain both ID3v2 tags (at the beginning) and ID3v1 tags (at the end).
/// This class provides unified access to metadata, preferring ID3v2 values when both exist.
/// </para>
/// <para>
/// File structure:
/// </para>
/// <code>
/// [ID3v2 tag] (optional, at beginning)
/// [MPEG audio frames...]
/// [ID3v1 tag] (optional, last 128 bytes)
/// </code>
/// </remarks>
public sealed class Mp3File : IMediaFile, IPictureSkippable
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

	const int Id3v1Size = 128;
	bool _disposed;
	TagCreation? _creation;

	// The ID3v1 tag at the end of the file the object describes: 128 bytes, or 0 when it has none. The audio ends
	// there, whatever tag the object holds now.
	int _trailerSize;

	// A stack of ID3v2 tags, or a run of ID3v1 tags, read as one (#195): the merged tag as read, rendered. A save whose tag
	// renders the same keeps the stack or run as it is; any other writes the one tag in its place.
	BinaryData? _stackAsRead;
	BinaryData? _runAsRead;

	/// <summary>
	/// Gets the source file path if the file was read from disk.
	/// </summary>
	/// <remarks>
	/// This is set when using <see cref="ReadFromFile"/> or <see cref="ReadFromFileAsync"/>.
	/// It is null when the file was read from binary data using <see cref="Read(ReadOnlySpan{byte})"/>.
	/// </remarks>
	public string? SourcePath { get; private set; }

	IFileSystem? _sourceFileSystem;

	/// <summary>
	/// Remembers the file a stream read came from so a later path save can copy the audio.
	/// </summary>
	/// <param name="path">Path that was opened.</param>
	/// <param name="fileSystem">File system that opened <paramref name="path"/>.</param>
	internal void RememberSource (string path, IFileSystem? fileSystem)
	{
		SourcePath = path;
		_sourceFileSystem = fileSystem;
	}

	/// <summary>
	/// Gets or sets the ID3v2 tag.
	/// </summary>
	/// <remarks>
	/// May be null if the file has no ID3v2 tag. Will be automatically created
	/// when setting tag properties if no ID3v2 tag exists. A save writes no ID3v2 tag that holds no frame (ID3v2.3.0
	/// section 3.3, ID3v2.4.0 section 4) unless it is the tag the file was read with, empty as it was read (#269). After
	/// a successful save over the file that wrote no tag because this one was empty, the object goes on as a fresh read of
	/// the saved file would: this property keeps the same tag, cleared and made ID3v2.4, as a view creates one. A save
	/// elsewhere, a refused or failed save, and a save with no edit leave it as it was.
	/// </remarks>
	public Id3v2Tag? Id3v2Tag { get; set; }

	/// <summary>
	/// Gets or sets the ID3v1 tag.
	/// </summary>
	/// <remarks>
	/// May be null if the file has no ID3v1 tag. A save writes no ID3v1 tag with no field set unless it is the tag the
	/// file was read with, blank as it was read (#269). After a successful save over the file that wrote no ID3v1 tag
	/// because this one was blank, the object goes on as a fresh read of the saved file would and this property is null:
	/// a reference to the tag taken before that save no longer belongs to the file. A save elsewhere, a refused or failed
	/// save, and a save with no edit leave it as it was.
	/// </remarks>
	public Id3v1Tag? Id3v1Tag { get; set; }

	/// <summary>
	/// Gets the size of the ID3v2 tag in bytes (0 if no tag) of the file the object describes: the one it read or,
	/// after a save over its source, the one that save wrote.
	/// </summary>
	/// <remarks>A stack of ID3v2 tags back to back is read as one (#195), and this is the size of the whole stack.</remarks>
	public int Id3v2Size { get; private set; }

	/// <summary>
	/// Gets the audio properties (duration, bitrate, sample rate, etc.).
	/// </summary>
	/// <remarks>
	/// For VBR files with Xing or VBRI headers, duration is calculated accurately.
	/// For CBR files, duration is estimated from file size.
	/// May be null if audio properties could not be determined.
	/// </remarks>
	public MpegAudioProperties? Properties { get; private set; }

	/// <summary>
	/// Gets the duration of the audio. Convenience property that delegates to Properties.
	/// </summary>
	public TimeSpan? Duration => Properties?.Duration;

	/// <summary>
	/// Gets a value indicating whether this file has an ID3v1 tag.
	/// </summary>
	public bool HasId3v1Tag => Id3v1Tag is not null;

	/// <summary>
	/// Gets a value indicating whether this file has an ID3v2 tag.
	/// </summary>
	public bool HasId3v2Tag => Id3v2Tag is not null;

	/// <inheritdoc />
	/// <remarks>
	/// A <see cref="CombinedTag"/> over the ID3v2 and ID3v1 tags. ID3v2 takes priority; ID3v1
	/// supplies fallback values and receives mirrored writes. Reading the view does not create a
	/// stored tag. The first write on a tagless file creates an ID3v2 tag, and a write that leaves
	/// that tag empty removes it again, so a save writes no empty tag.
	/// </remarks>
	// Every read gets a new view. Two views then share the stored tags, which is what a copy from one view onto the
	// other relies on, and the tag creation, so a tag one view created is dropped when another view empties it.
	public Tag? Tag => _disposed ? null : CombinedTag.Over (() => [Id3v2Tag, Id3v1Tag],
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
	public MediaFormat Format => MediaFormat.Mp3;

	/// <summary>
	/// Gets or sets the title. Same rules as <see cref="Tag"/>: ID3v2 wins when
	/// it has a value, otherwise ID3v1. The setter writes every tag the file already has.
	/// </summary>
	public string? Title {
		get => Tag?.Title;
		set => EnsureTag ().Title = value;
	}

	/// <summary>
	/// Gets or sets the artist. Same rules as <see cref="Tag"/>.
	/// </summary>
	public string? Artist {
		get => Tag?.Artist;
		set => EnsureTag ().Artist = value;
	}

	/// <summary>
	/// Gets or sets the album. Same rules as <see cref="Tag"/>.
	/// </summary>
	public string? Album {
		get => Tag?.Album;
		set => EnsureTag ().Album = value;
	}

	/// <summary>
	/// Gets or sets the year. Same rules as <see cref="Tag"/>.
	/// </summary>
	public string? Year {
		get => Tag?.Year;
		set => EnsureTag ().Year = value;
	}

	/// <summary>
	/// Gets or sets the genre. Same rules as <see cref="Tag"/>.
	/// </summary>
	public string? Genre {
		get => Tag?.Genre;
		set => EnsureTag ().Genre = value;
	}

	/// <summary>
	/// Gets or sets the track number. Same rules as <see cref="Tag"/>.
	/// </summary>
	public uint? Track {
		get => Tag?.Track;
		set => EnsureTag ().Track = value;
	}

	/// <summary>
	/// Gets or sets the comment. Same rules as <see cref="Tag"/>.
	/// </summary>
	public string? Comment {
		get => Tag?.Comment;
		set => EnsureTag ().Comment = value;
	}

	/// <summary>
	/// Gets or sets the album artist. Only available in ID3v2.
	/// </summary>
	public string? AlbumArtist {
		get => Id3v2Tag?.AlbumArtist;
		set => EnsureId3v2Tag ().AlbumArtist = value;
	}

	/// <summary>
	/// Gets or sets the disc number. Only available in ID3v2.
	/// </summary>
	public uint? DiscNumber {
		get => Id3v2Tag?.DiscNumber;
		set => EnsureId3v2Tag ().DiscNumber = value;
	}

	/// <summary>
	/// Gets or sets the composer. Only available in ID3v2.
	/// </summary>
	public string? Composer {
		get => Id3v2Tag?.Composer;
		set => EnsureId3v2Tag ().Composer = value;
	}

	/// <summary>
	/// Gets or sets the BPM. Only available in ID3v2.
	/// </summary>
	public uint? BeatsPerMinute {
		get => Id3v2Tag?.BeatsPerMinute;
		set => EnsureId3v2Tag ().BeatsPerMinute = value;
	}

	/// <summary>
	/// Gets or sets the ReplayGain track gain. Only available in ID3v2.
	/// </summary>
	public string? ReplayGainTrackGain {
		get => Id3v2Tag?.ReplayGainTrackGain;
		set => EnsureId3v2Tag ().ReplayGainTrackGain = value;
	}

	/// <summary>
	/// Gets or sets the ReplayGain track peak. Only available in ID3v2.
	/// </summary>
	public string? ReplayGainTrackPeak {
		get => Id3v2Tag?.ReplayGainTrackPeak;
		set => EnsureId3v2Tag ().ReplayGainTrackPeak = value;
	}

	/// <summary>
	/// Gets or sets the ReplayGain album gain. Only available in ID3v2.
	/// </summary>
	public string? ReplayGainAlbumGain {
		get => Id3v2Tag?.ReplayGainAlbumGain;
		set => EnsureId3v2Tag ().ReplayGainAlbumGain = value;
	}

	/// <summary>
	/// Gets or sets the ReplayGain album peak. Only available in ID3v2.
	/// </summary>
	public string? ReplayGainAlbumPeak {
		get => Id3v2Tag?.ReplayGainAlbumPeak;
		set => EnsureId3v2Tag ().ReplayGainAlbumPeak = value;
	}

	/// <summary>
	/// Gets or sets the MusicBrainz Track ID. Only available in ID3v2.
	/// </summary>
	public string? MusicBrainzTrackId {
		get => Id3v2Tag?.MusicBrainzTrackId;
		set => EnsureId3v2Tag ().MusicBrainzTrackId = value;
	}

	/// <summary>
	/// Gets or sets the MusicBrainz Release ID. Only available in ID3v2.
	/// </summary>
	public string? MusicBrainzReleaseId {
		get => Id3v2Tag?.MusicBrainzReleaseId;
		set => EnsureId3v2Tag ().MusicBrainzReleaseId = value;
	}

	/// <summary>
	/// Gets or sets the MusicBrainz Artist ID. Only available in ID3v2.
	/// </summary>
	public string? MusicBrainzArtistId {
		get => Id3v2Tag?.MusicBrainzArtistId;
		set => EnsureId3v2Tag ().MusicBrainzArtistId = value;
	}

	/// <summary>
	/// Gets or sets the MusicBrainz Release Group ID. Only available in ID3v2.
	/// </summary>
	public string? MusicBrainzReleaseGroupId {
		get => Id3v2Tag?.MusicBrainzReleaseGroupId;
		set => EnsureId3v2Tag ().MusicBrainzReleaseGroupId = value;
	}

	/// <summary>
	/// Gets or sets the MusicBrainz Album Artist ID. Only available in ID3v2.
	/// </summary>
	public string? MusicBrainzAlbumArtistId {
		get => Id3v2Tag?.MusicBrainzAlbumArtistId;
		set => EnsureId3v2Tag ().MusicBrainzAlbumArtistId = value;
	}

	Mp3File ()
	{
	}

	/// <summary>
	/// Attempts to read an MP3 file from a file path.
	/// </summary>
	/// <param name="path">The path to the MP3 file.</param>
	/// <param name="fileSystem">Optional file system abstraction for testing.</param>
	/// <returns>A result indicating success or failure.</returns>
	public static Mp3FileReadResult ReadFromFile (string path, IFileSystem? fileSystem = null)
	{
		var readResult = FileHelper.SafeReadAllBytes (path, fileSystem);
		if (!readResult.IsSuccess)
			return Mp3FileReadResult.Failure (readResult.Error!);

		var result = Read (readResult.Data!.Value.Span);
		if (result.IsSuccess) {
			result.File!.SourcePath = path;
			result.File._sourceFileSystem = fileSystem;
		}
		return result;
	}

	/// <summary>
	/// Asynchronously attempts to read an MP3 file from a file path.
	/// </summary>
	/// <param name="path">The path to the MP3 file.</param>
	/// <param name="fileSystem">Optional file system abstraction for testing.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>A task containing a result indicating success or failure.</returns>
	public static async Task<Mp3FileReadResult> ReadFromFileAsync (
		string path,
		IFileSystem? fileSystem = null,
		CancellationToken cancellationToken = default)
	{
		var readResult = await FileHelper.SafeReadAllBytesAsync (path, fileSystem, cancellationToken)
			.ConfigureAwait (false);
		if (!readResult.IsSuccess)
			return Mp3FileReadResult.Failure (readResult.Error!);

		var result = Read (readResult.Data!.Value.Span);
		if (result.IsSuccess) {
			result.File!.SourcePath = path;
			result.File._sourceFileSystem = fileSystem;
		}
		return result;
	}

	/// <summary>
	/// Attempts to read an MP3 file from binary data.
	/// </summary>
	/// <param name="data">The file data.</param>
	/// <returns>A result indicating success or failure.</returns>
	public static Mp3FileReadResult Read (ReadOnlySpan<byte> data)
	{
		if (data.Length < 4)
			return Mp3FileReadResult.Failure ("Invalid MP3 file: data too short");

		var file = new Mp3File ();
		var binaryData = new BinaryData (data);

		// Read ID3v2 from the beginning: every tag of a stack, merged (#195)
		var id3v2Result = Id3v2Tag.ReadStack (data, new InflateBudget (), out var stacked);
		if (id3v2Result.IsSuccess) {
			file.Id3v2Tag = id3v2Result.Tag;
			file.Id3v2Size = id3v2Result.BytesConsumed;
			if (stacked > 1)
				file._stackAsRead = id3v2Result.Tag!.RenderAsRead ();
			file._heldEmptyId3v2 = EmptiedId3.HeldEmpty (file.Id3v2Tag);
		}

		// Read ID3v1 from the end: the last 128 bytes, and every ID3v1 tag back to back before them, merged (#195)
		if (data.Length >= Id3v1Size) {
			var run = Id3v1Tag.RunLength (data, file.Id3v2Size);
			var id3v1Result = run > 1
				? Id3v1Tag.ReadRun (data.Slice (data.Length - run * Id3v1Size))
				: Id3v1Tag.Read (data.Slice (data.Length - Id3v1Size, Id3v1Size));
			if (id3v1Result.IsSuccess) {
				file.Id3v1Tag = id3v1Result.Tag;
				file._trailerSize = id3v1Result.BytesConsumed;
				if (run > 1)
					file._runAsRead = id3v1Result.Tag!.Render ();
				file._heldBlankId3v1 = EmptiedId3.HeldEmpty (file.Id3v1Tag);
			}
		}

		// Parse audio properties (duration, bitrate, etc.)
		// Audio starts after ID3v2 tag and ends before any trailing ID3v1 tag(s).
		if (MpegAudioProperties.TryParse (binaryData, file.Id3v2Size, binaryData.Length, out var audioProps, out _, trailerBytes: file._trailerSize))
			file.Properties = audioProps;

		file.Source.Record (data.Length);
		return Mp3FileReadResult.Success (file);
	}

	/// <summary>
	/// Reads an MP3 from a stream. A seekable stream supplies the tag, the first
	/// audio frames, and the ID3v1 footer. The bytes between them stay unread.
	/// </summary>
	internal static Mp3FileReadResult Read (Stream stream) =>
		Read (stream, default);

	internal static Mp3FileReadResult Read (Stream stream, MediaReadOptions options)
	{
		if (!stream.CanSeek && options.SkipPictures)
			return Read (new MemoryStream (StreamBytes.ReadToEnd (stream), writable: false), options);
		if (!stream.CanSeek)
			return Read (StreamBytes.ReadToEnd (stream));

		if (options.SkipPictures)
			return ReadSkippingPictures (stream);

		return ReadWindow (stream, static (source, count) => StreamBytes.ReadAtMost (source, count));
	}

	// The window a full read takes (Mp3Window: the tag, a 32 KB audio probe, the ID3v1 footer), with the tag
	// copied without its pictures. The rest of the window keeps its bytes, so the audio is found at the same
	// offset after the tag and the file length the properties use is shortened by the bytes left out.
	static Mp3FileReadResult ReadSkippingPictures (Stream stream)
	{
		if (stream.Position != 0)
			stream.Position = 0;

		var length = stream.Length;
		var headerBytes = StreamBytes.ReadAtMost (stream, Id3v2Header.HeaderSize);
		var header = Id3v2Header.Read (headerBytes);
		stream.Position = 0;
		if (length < 4 || !header.IsSuccess)
			return MarkSkipped (ReadWindow (stream, static (source, count) => StreamBytes.ReadAtMost (source, count)));

		// A stack of tags in front (#195) is copied tag by tag without its pictures, and the probe follows it.
		var tagEnd = Math.Min ((long)header.Header.TotalSize, length);
		var firstEnd = Math.Min ((long)header.Header.TotalSizeIn (stream, 0), length);
		var stackEnd = Id3v2Tag.StackEnd (stream, firstEnd, length);
		if (stackEnd > firstEnd)
			tagEnd = stackEnd;
		stream.Position = 0;
		var prefixEnd = tagEnd + Math.Min (Mp3Window.AudioProbeBytes, length - tagEnd);
		var wholeFile = length - prefixEnd <= Id3v1Size;
		if (wholeFile)
			prefixEnd = length;

		var tag = stackEnd > firstEnd ? Id3v2Tag.CopyStackWithoutPictures (stream, stackEnd) : Id3v2Tag.CopyWithoutPictures (stream, prefixEnd);
		stream.Position = tag.Consumed;
		var rest = StreamBytes.ReadAtMost (stream, (int)Math.Max (0, prefixEnd - tag.Consumed));
		var prefix = new byte[tag.Bytes.Length + rest.Length];
		tag.Bytes.CopyTo (prefix, 0);
		rest.CopyTo (prefix, tag.Bytes.Length);

		// The ID3v1 footer is the last 128 bytes of the file, as a full read takes them, even when they overlap the tag.
		stream.Position = Math.Max (0, length - Mp3Window.TailBytes);
		var tail = StreamBytes.ReadAtMost (stream, (int)Math.Min (Mp3Window.TailBytes, length));
		var removed = tag.Consumed - tag.Bytes.Length;
		var parsed = ReadWindows (prefix, tail, length - removed, out var need, out var headEnd, removed, stackRead: true);
		if (need == WindowNeed.Run)
			parsed = ReadWindows (prefix, RunTail (stream, length, headEnd), length - removed, out need, out _, removed, stackRead: true, wholeRun: true);
		if (need != WindowNeed.None) {
			stream.Position = 0;
			return MarkSkipped (Read (StreamBytes.ReadToEnd (stream)));
		}

		if (parsed.IsSuccess && parsed.File?.Id3v2Tag is not null)
			parsed.File.Id3v2Size = tag.Consumed;
		// A tag empty only for the pictures left out is not one the file holds empty (#269).
		if (tag.DroppedPictures && parsed.File is not null)
			parsed.File._heldEmptyId3v2 = null;
		return MarkSkipped (parsed);
	}

	static Mp3FileReadResult MarkSkipped (Mp3FileReadResult parsed)
	{
		if (parsed.IsSuccess && parsed.File is not null) {
			parsed.File.MarkPicturesSkipped ();
		}

		return parsed;
	}

	internal static Task<Mp3FileReadResult> ReadAsync (Stream stream, CancellationToken cancellationToken) =>
		ReadAsync (stream, resumed: null, cancellationToken);

	// resumed, when given, is a first window over a stack of tags, which this window goes on from (#195).
	static async Task<Mp3FileReadResult> ReadAsync (Stream stream, Mp3Window? resumed, CancellationToken cancellationToken)
	{
		if (!stream.CanSeek)
			return Read (await StreamBytes.ReadToEndAsync (stream, cancellationToken).ConfigureAwait (false));

		var length = stream.Length;
		if (length < 4)
			return Mp3FileReadResult.Failure ("Invalid MP3 file: data too short");

		var window = resumed ?? new Mp3Window (length);
		stream.Position = window.Resumed;
		while (true) {
			cancellationToken.ThrowIfCancellationRequested ();
			switch (window.Next (stream.Position, out var count, out var seek)) {
				case Mp3WindowStep.ReadPrefix:
					await FillPrefixAsync (window, stream, count, cancellationToken).ConfigureAwait (false);
					break;
				case Mp3WindowStep.ReadTail:
					var asyncTail = await StreamBytes.ReadAtMostAsync (stream, count, cancellationToken).ConfigureAwait (false);
					var (asyncParsed, asyncNeed) = await FinishWindowAsync (stream, window, asyncTail, resumed is not null, cancellationToken).ConfigureAwait (false);
					if (asyncNeed == WindowNeed.None)
						return asyncParsed;
					if (asyncNeed == WindowNeed.Stack) {
						var stackEnd = await StackEndAfterFirstAsync (stream, length, cancellationToken).ConfigureAwait (false);
						return await ReadAsync (stream, window.Resume (stackEnd), cancellationToken).ConfigureAwait (false);
					}
					stream.Position = 0;
					return Read (await StreamBytes.ReadToEndAsync (stream, cancellationToken).ConfigureAwait (false));
				case Mp3WindowStep.Seek:
					stream.Position = seek;
					window.NoteSeek ();
					break;
				default:
					return Read (window.Prefix ());
			}
		}
	}

	static void FillPrefix (Mp3Window window, Stream stream, int count)
	{
		window.Prepare (count, out var buffer, out var offset);
		var read = count <= 0 ? 0 : StreamBytes.Read (stream, buffer, offset, count);
		window.Commit (read);
	}

	static async Task FillPrefixAsync (Mp3Window window, Stream stream, int count, CancellationToken cancellationToken)
	{
		window.Prepare (count, out var buffer, out var offset);
		var read = count <= 0
			? 0
			: await StreamBytes.ReadAsync (stream, buffer, offset, count, cancellationToken).ConfigureAwait (false);
		window.Commit (read);
	}

	// resumed, when given, is a first window over a stack of tags: the window goes on from its bytes to the end of the
	// stack the caller found, and reads its probe after it (#195).
	static Mp3FileReadResult ReadWindow (Stream stream, Func<Stream, int, byte[]> read, Mp3Window? resumed = null)
	{
		var length = stream.Length;
		if (length < 4)
			return Mp3FileReadResult.Failure ("Invalid MP3 file: data too short");

		var window = resumed ?? new Mp3Window (length);
		stream.Position = window.Resumed;
		while (true) {
			switch (window.Next (stream.Position, out var count, out var seek)) {
				case Mp3WindowStep.ReadPrefix:
					FillPrefix (window, stream, count);
					break;
				case Mp3WindowStep.ReadTail:
					var parsed = FinishWindow (stream, window, read (stream, count), resumed is not null, out var need);
					if (need == WindowNeed.None)
						return parsed;
					if (need == WindowNeed.Stack)
						return ReadWindow (stream, read, window.Resume (StackEndAfterFirst (stream, length)));
					stream.Position = 0;
					return Read (StreamBytes.ReadToEnd (stream));
				case Mp3WindowStep.Seek:
					stream.Position = seek;
					window.NoteSeek ();
					break;
				default:
					return Read (window.Prefix ());
			}
		}
	}

	// The window's prefix and tail read as a file, after the reads a stack or a run still needs: a run that fills the
	// tail is walked back on the stream and read whole (#195). A stack makes the caller read the window again over it.
	static Mp3FileReadResult FinishWindow (Stream stream, Mp3Window window, byte[] tail, bool stackRead, out WindowNeed need)
	{
		var prefix = window.Prefix ();
		var result = ReadWindows (prefix, tail, window.Length, out need, out var headEnd, stackRead: stackRead);
		if (need == WindowNeed.Run)
			result = ReadWindows (prefix, RunTail (stream, window.Length, headEnd), window.Length, out need, out _, stackRead: stackRead, wholeRun: true);
		if (need == WindowNeed.None)
			result.File?.Source.Record (window.Length);
		return result;
	}

	// FinishWindow through asynchronous reads: the whole of an ID3v1 run is read with ReadAsync (#195).
	static async Task<(Mp3FileReadResult Result, WindowNeed Need)> FinishWindowAsync (Stream stream, Mp3Window window, byte[] tail,
		bool stackRead, CancellationToken cancellationToken)
	{
		var prefix = window.Prefix ();
		var result = ReadWindows (prefix, tail, window.Length, out var need, out var headEnd, stackRead: stackRead);
		if (need == WindowNeed.Run) {
			var run = await RunTailAsync (stream, window.Length, headEnd, cancellationToken).ConfigureAwait (false);
			result = ReadWindows (prefix, run, window.Length, out need, out _, stackRead: stackRead, wholeRun: true);
		}

		if (need == WindowNeed.None)
			result.File?.Source.Record (window.Length);
		return (result, need);
	}

	// The end of the stack of tags that starts the stream, or of its first tag when none follows it (#195).
	static long StackEndAfterFirst (Stream stream, long length)
	{
		stream.Position = 0;
		var header = Id3v2Header.Read (StreamBytes.ReadAtMost (stream, Id3v2Header.HeaderSize));
		if (!header.IsSuccess)
			return 0;
		var first = Math.Min ((long)header.Header.TotalSizeIn (stream, 0), length);
		return Id3v2Tag.StackEnd (stream, first, length);
	}

	static async Task<long> StackEndAfterFirstAsync (Stream stream, long length, CancellationToken cancellationToken)
	{
		stream.Position = 0;
		var header = Id3v2Header.Read (await StreamBytes.ReadAtMostAsync (stream, Id3v2Header.HeaderSize, cancellationToken).ConfigureAwait (false));
		if (!header.IsSuccess)
			return 0;
		var first = Math.Min ((long)await header.Header.TotalSizeInAsync (stream, 0, length, cancellationToken).ConfigureAwait (false), length);
		return await Id3v2Tag.StackEndAsync (stream, first, length, cancellationToken).ConfigureAwait (false);
	}

	// The ID3v1 run that ends the stream, read whole: its start found by three-byte reads, at most Id3v1Tag.MaxRun tags,
	// none before floor, the end of the tags in front (#195).
	static byte[] RunTail (Stream stream, long length, long floor)
	{
		var magic = new byte[3];
		var start = Id3v1Tag.RunStart (length - Id3v1Size, floor, at => {
			stream.Position = at;
			return StreamBytes.Read (stream, magic, 0, magic.Length) == magic.Length && Id3v1Tag.IsMagic (magic);
		});
		stream.Position = start;
		return StreamBytes.ReadAtMost (stream, (int)(length - start));
	}

	// RunTail through asynchronous reads: the bytes a run can fill, at most Id3v1Tag.MaxRun tags and none before floor,
	// are read at once, and Id3v1Tag.RunLength, the rule RunStart follows on the stream, finds the run in them.
	static async Task<byte[]> RunTailAsync (Stream stream, long length, long floor, CancellationToken cancellationToken)
	{
		var reach = (int)Math.Min ((long)Id3v1Tag.MaxRun * Id3v1Size, length - Math.Max (floor, 0));
		stream.Position = length - reach;
		var reachable = await StreamBytes.ReadAtMostAsync (stream, reach, cancellationToken).ConfigureAwait (false);
		var run = Id3v1Tag.RunLength (reachable, 0) * Id3v1Size;
		return reachable.AsSpan (reachable.Length - run).ToArray ();
	}

	// What a windowed read needs before it can describe the file: nothing more, the window again over a stack of tags,
	// the whole of an ID3v1 run (#195), or the whole file for the MPEG frame count.
	enum WindowNeed
	{
		None,
		Stack,
		Run,
		EntireFile,
	}

	enum Mp3WindowStep
	{
		ReadPrefix,
		ReadTail,
		Seek,
		ParsePrefix
	}

	/// <summary>
	/// The seekable MP3 read, shared by the sync and async entry points.
	/// The audio between the probe and the ID3v1 footer stays unread.
	/// </summary>
	sealed class Mp3Window
	{
		public const int AudioProbeBytes = 32 * 1024;

		// The ID3v1 footer and the 128 bytes before it, where a second ID3v1 tag of a run would start (#195).
		public const int TailBytes = 2 * Id3v1Size;

		byte[] _prefix = [];
		int _count;
		readonly long _length;
		int _stage;

		long _headEnd;
		int _resumed;

		public Mp3Window (long length) => _length = length;

		/// <summary>Where the stream is read from next: 0, or the end of the prefix a resumed window kept.</summary>
		public int Resumed => _resumed;

		/// <summary>
		/// A window that goes on from this one's prefix, which the first read over a stack of tags left: it reads on to
		/// <paramref name="headEnd"/>, the end of the stack, and then its probe, so no byte of the prefix is read again
		/// (#195). The tail this window read is read again, 256 bytes.
		/// </summary>
		public Mp3Window Resume (long headEnd)
		{
			var prefix = Prefix ();
			var next = new Mp3Window (_length) {
				_prefix = prefix,
				_count = prefix.Length,
				_headEnd = Math.Max (headEnd, prefix.Length >= Id3v2Header.HeaderSize ? Id3v2Header.HeaderSize : 0),
				_resumed = prefix.Length,
				_stage = 1,
			};
			return next;
		}

		public long Length => _length;

		public byte[] Prefix ()
		{
			if (_count == _prefix.Length)
				return _prefix;
			if (_count == 0)
				return [];

			var exact = new byte[_count];
			Array.Copy (_prefix, exact, _count);
			return exact;
		}

		public void Prepare (int count, out byte[] buffer, out int offset)
		{
			offset = _count;
			if (count <= 0) {
				buffer = [];
				return;
			}

			var needed = offset + count;
			if (_prefix.Length < needed) {
				var next = new byte[needed];
				if (_count > 0)
					Array.Copy (_prefix, next, _count);
				_prefix = next;
			}

			buffer = _prefix;
		}

		public void Commit (int read)
		{
			if (read > 0)
				_count += read;
			_stage++;
		}

		public Mp3WindowStep Next (long position, out int count, out long seek)
		{
			count = 0;
			seek = 0;
			switch (_stage) {
				case 0:
					count = Id3v2Header.HeaderSize;
					return Mp3WindowStep.ReadPrefix;
				case 1:
					var remainder = Id3Remainder ();
					var afterTag = (long)_count + remainder;
					var room = _length - afterTag;
					var probe = room > AudioProbeBytes ? AudioProbeBytes : (int)Math.Max (0, room);
					if (remainder > 0) {
						count = remainder + probe;
						// The probe is contiguous with the tag, so one read fills both.
						// Commit then lands on the footer instead of reading the probe again.
						if (probe > 0)
							_stage = 2;
						return Mp3WindowStep.ReadPrefix;
					}

					_stage = 2;
					goto case 2;
				case 2:
					count = AudioProbeBytes;
					// A resumed window already holds part of the probe after the stack: it reads the rest (#195).
					if (_resumed > 0) {
						count = (int)Math.Max (0, Math.Min (_headEnd + AudioProbeBytes, _length) - _count);
						if (count == 0) {
							_stage = 3;
							goto case 3;
						}
					}

					return Mp3WindowStep.ReadPrefix;
				case 3:
					if (position < _length && _length - position <= TailBytes) {
						count = (int)(_length - position);
						return Mp3WindowStep.ReadPrefix;
					}

					_stage = 4;
					goto case 4;
				case 4:
					if (position >= _length)
						return Mp3WindowStep.ParsePrefix;
					seek = _length - TailBytes;
					return Mp3WindowStep.Seek;
				default:
					count = TailBytes;
					return Mp3WindowStep.ReadTail;
			}
		}

		public void NoteSeek () => _stage++;

		int Id3Remainder ()
		{
			// A stack of tags is read whole, to the end the caller found (#195).
			if (_headEnd > 0)
				return (int)Math.Max (0, Math.Min (_headEnd, _length) - _count);
			var header = Id3v2Header.Read (_prefix.AsSpan (0, _count));
			if (!header.IsSuccess)
				return 0;
			var total = Math.Min ((long)header.Header.TotalSize, _length);
			return (int)Math.Max (0, total - _count);
		}
	}

	// The window read as a file. headEnd is where the tags in front end, in the stream's coordinates. Without stackRead a
	// stack asks for the window again over all of it, so the probe follows it as on the span read; a run of ID3v1 tags
	// that fills the tail and may go on before it asks for the whole run (wholeRun once it is the tail) (#195).
	static Mp3FileReadResult ReadWindows (byte[] prefix, byte[] tail, long fileLength, out WindowNeed need, out long headEnd,
		long removedBytes = 0, bool stackRead = false, bool wholeRun = false)
	{
		need = WindowNeed.None;
		headEnd = 0;

		// A stack is found from its headers, before any frame is inflated, so the read again spends the read's one budget.
		if (!stackRead && Id3v2Tag.StartsAStack (prefix)) {
			need = WindowNeed.Stack;
			return Mp3FileReadResult.Failure ("A stack of tags is read again with the window over all of it");
		}

		// Every pass that sends the read elsewhere (the whole ID3v1 run, or the whole file for the MPEG frame count) is
		// decided from the headers, before a frame is parsed, so a read parses its tags once, within its one inflation
		// budget (#195, #275).
		var headSize = Id3v2Tag.HeadSize (prefix);
		headEnd = headSize + removedBytes;

		// The tail ends the file, so its first byte is fileLength - tail.Length in the read's coordinates, as is the tag's
		// end; floor is where the tags in front end, in the tail's coordinates, below 0 when the tail starts after them.
		var floor = headSize - (fileLength - tail.Length);
		var run = Id3v1Tag.RunLength (tail, Math.Max (0, floor));
		if (!wholeRun && run > 1 && run < Id3v1Tag.MaxRun && run * Id3v1Size == tail.Length && floor < 0) {
			need = WindowNeed.Run;
			return Mp3FileReadResult.Failure ("A run of ID3v1 tags is read whole");
		}

		var parsedProperties = MpegAudioProperties.TryParse (BinaryData.WrapUnsafe (prefix), headSize, fileLength, out var audioProps, out var needsEntireFile, removedBytes, trailerBytes: (long)run * Id3v1Size);
		if (!parsedProperties && needsEntireFile) {
			need = WindowNeed.EntireFile;
			return Mp3FileReadResult.Failure ("The MPEG frame count has to be read from the audio");
		}

		var file = new Mp3File ();
		var id3v2Result = Id3v2Tag.ReadStack (prefix, new InflateBudget (), out var stacked);
		if (id3v2Result.IsSuccess) {
			file.Id3v2Tag = id3v2Result.Tag;
			file.Id3v2Size = id3v2Result.BytesConsumed;
			file._heldEmptyId3v2 = EmptiedId3.HeldEmpty (file.Id3v2Tag);
		}

		if (stacked > 1)
			file._stackAsRead = file.Id3v2Tag!.RenderAsRead ();

		if (tail.Length >= Id3v1Size) {
			var id3v1Result = run > 1
				? Id3v1Tag.ReadRun (tail.AsSpan (tail.Length - run * Id3v1Size))
				: Id3v1Tag.Read (tail.AsSpan (tail.Length - Id3v1Size, Id3v1Size));
			if (id3v1Result.IsSuccess) {
				file.Id3v1Tag = id3v1Result.Tag;
				file._trailerSize = id3v1Result.BytesConsumed;
				if (run > 1)
					file._runAsRead = id3v1Result.Tag!.Render ();
				file._heldBlankId3v1 = EmptiedId3.HeldEmpty (file.Id3v1Tag);
			}
		}

		if (parsedProperties)
			file.Properties = audioProps;
		return Mp3FileReadResult.Success (file);
	}

	/// <summary>
	/// Attempts to read an MP3 file from binary data.
	/// </summary>
	/// <param name="data">The file data.</param>
	/// <param name="file">When successful, contains the parsed file.</param>
	/// <returns>True if parsing succeeded; otherwise, false.</returns>
	public static bool TryRead (ReadOnlySpan<byte> data, out Mp3File? file)
	{
		var result = Read (data);
		file = result.File;
		return result.IsSuccess;
	}

	/// <summary>
	/// Attempts to read an MP3 file from binary data.
	/// </summary>
	/// <param name="data">The file data.</param>
	/// <param name="file">When successful, contains the parsed file.</param>
	/// <returns>True if parsing succeeded; otherwise, false.</returns>
	public static bool TryRead (BinaryData data, out Mp3File? file) =>
		TryRead (data.Span, out file);

	/// <summary>
	/// Checks if the data appears to be a valid MP3 file without fully parsing it.
	/// </summary>
	/// <param name="data">The data to check.</param>
	/// <returns>
	/// True if the data starts with a complete MPEG frame, or with ID3 magic that is not followed by an
	/// AAC stream (see <see cref="Aac.AacFile.IsValidFormat(ReadOnlySpan{byte})"/>).
	/// </returns>
	public static bool IsValidFormat (ReadOnlySpan<byte> data)
	{
		if (data.Length < 2)
			return false;

		// Check for ID3v2 magic "ID3". ADTS or ADIF after the tag is a raw AAC file.
		if (data.Length >= 3 && data[0] == 'I' && data[1] == 'D' && data[2] == '3')
			return !Aac.AacFile.IsValidFormat (data);

		return MpegFrame.IsStartOfAudio (data);
	}

	Id3v2Tag EnsureId3v2Tag ()
	{
		Id3v2Tag ??= new Id3v2Tag ();
		return Id3v2Tag;
	}

	// A file with no tag gets an ID3v2 tag, which can store the full field.
	// A file that already has only ID3v1 keeps that tag; the combined view
	// writes through to it instead of leaving the footer stale.
	Tag EnsureTag ()
	{
		if (Id3v2Tag is null && Id3v1Tag is null)
			Id3v2Tag = new Id3v2Tag ();
		return Tag!;
	}

	// ID3v1 text is Latin-1: a value it cannot hold that no other tag holds fails the save (Id3v1Tag.Latin1Refusal).
	string? Id3v1Refusal () => Id3v1Tag?.Latin1Refusal ("MP3", nameof (Mp3File), Id3v2Tag);

	/// <summary>
	/// Renders the complete MP3 file with updated tags.
	/// </summary>
	/// <remarks>
	/// The original file data.
	/// </remarks>
	/// <returns>The rendered file data.</returns>
	/// <exception cref="InvalidOperationException">The ID3v1 tag holds text Latin-1 cannot hold that no other tag of the file holds.</exception>
	public BinaryData Render (ReadOnlySpan<byte> originalData)
	{
		if (Id3v1Refusal () is string refusal)
			throw new InvalidOperationException (refusal);
		var rendered = Assemble (originalData, Plan (originalData.Length));
		if (!rendered.IsEmpty)
			_creation?.Settle ([Id3v2Tag, Id3v1Tag]);
		return rendered;
	}

	static BinaryData Assemble (ReadOnlySpan<byte> originalData, Written written)
	{
		using var builder = new BinaryDataBuilder ((int)written.Length);
		builder.Add (written.Id3v2);
		if (written.AudioLength > 0)
			builder.Add (originalData.Slice ((int)written.AudioStart, (int)written.AudioLength));
		builder.Add (written.Id3v1);
		return builder.ToBinaryData ();
	}

	// The file a save writes: the current tags around the audio of the file it copies. A stack of ID3v2 tags or a run of
	// ID3v1 tags the save keeps as it is (KeptHead, KeptTail bytes) is copied with the audio (#195).
	readonly record struct Written (BinaryData Id3v2, long AudioStart, long AudioLength, BinaryData Id3v1, long KeptHead = 0, long KeptTail = 0)
	{
		public long Length => Id3v2.Length + AudioLength + Id3v1.Length;
	}

	// The audio runs from the end of the ID3v2 tag to the ID3v1 tag of the file the object describes. A stack or a run
	// whose merged tag renders as it did when read is kept, so a save with no edit writes the file as it is; any edit
	// writes one tag in its place (#195), or none when the edit left it empty (#269).
	Written Plan (long fileLength)
	{
		var id3v2 = EmptiedId3.Written (Id3v2Tag, _heldEmptyId3v2)?.Render () ?? BinaryData.Empty;
		var id3v1 = EmptiedId3.Written (Id3v1Tag, _heldBlankId3v1)?.Render () ?? BinaryData.Empty;
		var keptHead = RendersAsRead (_stackAsRead, id3v2) ? Id3v2Size : 0;
		var keptTail = RendersAsRead (_runAsRead, id3v1) ? _trailerSize : 0;
		return new (
			keptHead > 0 ? BinaryData.Empty : id3v2,
			keptHead > 0 ? 0 : Id3v2Size,
			AudioByteCount (fileLength) + keptHead + keptTail,
			keptTail > 0 ? BinaryData.Empty : id3v1,
			keptHead,
			keptTail);
	}

	static bool RendersAsRead (BinaryData? asRead, BinaryData rendered) =>
		asRead is { } read && read.Span.SequenceEqual (rendered.Span);

	// The empty tags the file the object describes holds as they were read; a save writes no other empty tag (#269).
	Id3v2Tag? _heldEmptyId3v2;
	Id3v1Tag? _heldBlankId3v1;

	// After a save over the file it describes, the object holds the tags that file holds (EmptiedId3.Adopted).
	void AdoptTags (Written written) =>
		(Id3v2Tag, Id3v1Tag, _heldEmptyId3v2, _heldBlankId3v1) = EmptiedId3.Adopted (
			Id3v2Tag, Id3v1Tag,
			wroteId3v2: written.Id3v2.Length > 0 || written.KeptHead > 0,
			wroteId3v1: written.Id3v1.Length > 0 || written.KeptTail > 0);

	// A save that rewrote the source leaves the object describing the file it wrote (#179): its ID3v2 tag ends where
	// the one written ends, and a save from those bytes, by span or by path, takes the audio from there.
	FileWriteResult Adopt (FileWriteResult result, Written written, string? source, IFileSystem? fileSystem)
	{
		if (!result.IsSuccess)
			return result;
		_creation?.Settle ([Id3v2Tag, Id3v1Tag]);
		if (SavedOverSource.Holds (source, fileSystem, written.Length,
				new WrittenBytes (0, written.Id3v2.Memory),
				new WrittenBytes (written.Length - written.Id3v1.Length, written.Id3v1.Memory))) {
			Id3v2Size = (int)(written.Id3v2.Length + written.KeptHead);
			_trailerSize = (int)(written.Id3v1.Length + written.KeptTail);
			// A stack or run the save replaced is one tag now.
			if (written.KeptHead == 0)
				_stackAsRead = null;
			if (written.KeptTail == 0)
				_runAsRead = null;
			AdoptTags (written);
			_creation?.Written ();
			Source.Rewrote (written.Length);
		}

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

			if (Source.Refuse ("MP3", originalData.Length) is { } mismatch)
				return mismatch;

			var written = Plan (originalData.Length);
			var rendered = Assemble (originalData, written);
			if (rendered.IsEmpty)
				return FileWriteResult.Failure ("Failed to render MP3 file");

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

			if (Source.Refuse ("MP3", originalData.Length) is { } mismatch)
				return Task.FromResult (mismatch);

			var written = Plan (originalData.Length);
			var rendered = Assemble (originalData.Span, written);
			if (rendered.IsEmpty)
				return Task.FromResult (FileWriteResult.Failure ("Failed to render MP3 file"));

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
	/// Saves the file to the specified path asynchronously, re-reading from the source file.
	/// </summary>
	/// <remarks>
	/// Copies the audio from <see cref="SourcePath"/> and writes the current tags.
	/// Requires that the file was read from a path.
	/// A source that cannot be opened or rendered is reported before cancellation. A token that is already cancelled returns before the destination is replaced.
	/// The copy itself runs to completion.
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

	/// <summary>
	/// Saves the file back to its source path asynchronously.
	/// </summary>
	/// <remarks>
	/// This convenience method saves the file back to the path it was read from.
	/// Requires that the file was read using <see cref="ReadFromFile"/> or
	/// <see cref="ReadFromFileAsync"/>.
	/// </remarks>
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
	/// Saves the file to the specified path, re-reading from the source file.
	/// </summary>
	/// <remarks>
	/// Copies the audio from <see cref="SourcePath"/> and writes the current tags.
	/// Requires that the file was read from a path.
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

	// Same bytes as Render: new ID3v2, the original audio, new ID3v1.
	// The audio stays in the source file.
	FileWriteResult SaveFromSource (string destinationPath, IFileSystem? fileSystem, CancellationToken cancellationToken = default)
	{
		OpenedFile? source = null;
		byte[]? chunk = null;
		try {
			if (!PathSave.TryOpen (SourcePath!, fileSystem, out source, out var error))
				return error;
			if (Source.Refuse ("MP3", source!.Length, "the source file") is { } changed)
				return changed;

			var written = Plan (source!.Length);
			var id3v2 = written.Id3v2;
			var id3v1 = written.Id3v1;
			var audioLength = written.AudioLength;
			if (written.Length == 0)
				return FileWriteResult.Failure ("Failed to render MP3 file");

			if (cancellationToken.IsCancellationRequested)
				return FileWriteResult.Failure ("Failed to re-read source file: Operation was cancelled");

			chunk = StreamCopy.Rent ();
			var copyBuffer = chunk;
			var opened = source;
			var saved = PathSave.Replace (destinationPath, opened, output => {
				StreamCopy.Write (output, id3v2.Span, copyBuffer);
				if (audioLength > 0) {
					var audioStart = written.AudioStart;
					if (opened.Stream.Position != audioStart)
						opened.Stream.Position = audioStart;
					StreamCopy.Copy (opened.Stream, output, audioLength, copyBuffer);
				}

				StreamCopy.Write (output, id3v1.Span, copyBuffer);
			});
			// Replace closes the source before the destination is replaced.
			source = null;
			return Adopt (saved, written, SourcePath, fileSystem);
		} finally {
			source?.Dispose ();
			if (chunk is not null)
				StreamCopy.Return (chunk);
		}
	}

	long AudioByteCount (long fileLength) => Math.Max (0, fileLength - _trailerSize - Id3v2Size);

	/// <summary>
	/// Saves the file back to its source path.
	/// </summary>
	/// <remarks>
	/// This convenience method saves the file back to the path it was read from.
	/// Requires that the file was read using <see cref="ReadFromFile"/> or
	/// <see cref="ReadFromFileAsync"/>.
	/// </remarks>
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
	/// Releases resources held by this instance.
	/// </summary>
	public void Dispose ()
	{
		if (_disposed)
			return;

		Id3v2Tag = null;
		Id3v1Tag = null;
		SourcePath = null;
		_sourceFileSystem = null;
		_disposed = true;
	}
}

/// <summary>
/// Represents the result of reading an MP3 file.
/// </summary>
public readonly struct Mp3FileReadResult : IEquatable<Mp3FileReadResult>
{
	/// <summary>
	/// Gets the parsed MP3 file, or null if parsing failed.
	/// </summary>
	public Mp3File? File { get; }

	/// <summary>
	/// Gets a value indicating whether parsing succeeded.
	/// </summary>
	public bool IsSuccess => File is not null && Error is null;

	/// <summary>
	/// Gets the error message if parsing failed.
	/// </summary>
	public string? Error { get; }

	Mp3FileReadResult (Mp3File? file, string? error)
	{
		File = file;
		Error = error;
	}

	/// <summary>
	/// Creates a successful result.
	/// </summary>
	public static Mp3FileReadResult Success (Mp3File file) => new (file, null);

	/// <summary>
	/// Creates a failure result.
	/// </summary>
	public static Mp3FileReadResult Failure (string error) => new (null, error);

	/// <inheritdoc/>
	public bool Equals (Mp3FileReadResult other) =>
		ReferenceEquals (File, other.File) && Error == other.Error;

	/// <inheritdoc/>
	public override bool Equals (object? obj) =>
		obj is Mp3FileReadResult other && Equals (other);

	/// <inheritdoc/>
	public override int GetHashCode () => HashCode.Combine (File, Error);

	/// <summary>
	/// Determines whether two results are equal.
	/// </summary>
	public static bool operator == (Mp3FileReadResult left, Mp3FileReadResult right) =>
		left.Equals (right);

	/// <summary>
	/// Determines whether two results are not equal.
	/// </summary>
	public static bool operator != (Mp3FileReadResult left, Mp3FileReadResult right) =>
		!left.Equals (right);
}
