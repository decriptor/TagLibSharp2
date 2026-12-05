// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Ape;
using TagLibSharp2.Core;
using TagLibSharp2.Id3;
using TagLibSharp2.Id3.Id3v2;

namespace TagLibSharp2.Mpeg;

/// <summary>
/// The kind of stream an <see cref="MpegPsFile"/> holds.
/// </summary>
public enum MpegPsStreamType
{
	/// <summary>
	/// An MPEG-1 system stream (ISO/IEC 11172-1) or MPEG-2 program stream (ISO/IEC 13818-1 2.5):
	/// packs that start with 0x000001BA.
	/// </summary>
	ProgramStream,

	/// <summary>
	/// An MPEG-1 or MPEG-2 video elementary stream (ISO/IEC 11172-2, ISO/IEC 13818-2) that starts
	/// with a sequence header, 0x000001B3.
	/// </summary>
	VideoElementaryStream
}

/// <summary>
/// The result of reading an <see cref="MpegPsFile"/>.
/// </summary>
public readonly struct MpegPsFileReadResult : IEquatable<MpegPsFileReadResult>
{
	/// <summary>
	/// Gets the parsed file, or null if parsing failed.
	/// </summary>
	public MpegPsFile? File { get; }

	/// <summary>
	/// Gets the error message if parsing failed.
	/// </summary>
	public string? Error { get; }

	/// <summary>
	/// Gets a value indicating whether parsing succeeded.
	/// </summary>
	public bool IsSuccess => File is not null && Error is null;

	MpegPsFileReadResult (MpegPsFile? file, string? error)
	{
		File = file;
		Error = error;
	}

	/// <summary>
	/// Creates a successful result.
	/// </summary>
	/// <param name="file">The parsed file.</param>
	/// <returns>A result holding <paramref name="file"/>.</returns>
	public static MpegPsFileReadResult Success (MpegPsFile file) => new (file, null);

	/// <summary>
	/// Creates a failed result.
	/// </summary>
	/// <param name="error">Why parsing failed.</param>
	/// <returns>A result holding <paramref name="error"/>.</returns>
	public static MpegPsFileReadResult Failure (string error) => new (null, error);

	/// <inheritdoc/>
	public bool Equals (MpegPsFileReadResult other) =>
		ReferenceEquals (File, other.File) && Error == other.Error;

	/// <inheritdoc/>
	public override bool Equals (object? obj) => obj is MpegPsFileReadResult other && Equals (other);

	/// <inheritdoc/>
	public override int GetHashCode () => HashCode.Combine (File, Error);

	/// <summary>
	/// Determines whether two results are equal.
	/// </summary>
	public static bool operator == (MpegPsFileReadResult left, MpegPsFileReadResult right) => left.Equals (right);

	/// <summary>
	/// Determines whether two results are not equal.
	/// </summary>
	public static bool operator != (MpegPsFileReadResult left, MpegPsFileReadResult right) => !left.Equals (right);
}

/// <summary>
/// An MPEG-1 or MPEG-2 program stream (<c>.mpg</c>, <c>.mpeg</c>, <c>.mpe</c>, <c>.vob</c>) or an
/// MPEG video elementary stream (<c>.mpv</c>, <c>.m1v</c>, <c>.m2v</c>), with an optional ID3v2 tag
/// in front of or after the stream and an optional ID3v1 tag at the end.
/// </summary>
/// <remarks>
/// <para>
/// ISO/IEC 11172-1 and ISO/IEC 13818-1 define no tag container for a program stream. The tags
/// read and written here are the ones other tools read: exiftool reads an ID3v2 tag in front
/// of the first pack and an ID3v1 tag at the end. ffmpeg and ffprobe skip both and still
/// demux and decode the stream. ffprobe and mediainfo report no tags for either. TagLib#
/// writes an ID3v2.4 tag appended after the stream, with the footer ID3v2.4 structure 3.4
/// requires, before ID3v1; it reads that tag, and so does this class.
/// </para>
/// <para>
/// File structure:
/// </para>
/// <code>
/// [ID3v2 tag]        optional, prepended
/// [MPEG stream]      packs (0x000001BA) or a video sequence (0x000001B3); never modified
/// [ID3v2.4 tag]      optional, appended, ends with a "3DI" footer
/// [APEv2 tag]        optional, kept unchanged (it may also come before the appended tag)
/// [ID3v1 tag]        optional, last 128 bytes
/// </code>
/// <para>
/// ID3v2.4 section 5 searches for a prepended tag, then for a footer from the back of the file,
/// and "for every new tag that is found, the old tag should be discarded unless the update flag
/// in the extended header (section 3.2) is set". So an appended tag is <see cref="Id3v2Tag"/>
/// when present; with the update flag, the prepended tag supplies the values it lacks.
/// A tag is saved where it was read: an appended tag stays appended (TagLib# reads it there,
/// and cannot read a prepended ID3v2 tag next to ID3v1), with a footer and no padding (3.3).
/// A prepended tag that the appended one replaced is dropped once the appended tag changes, so
/// one ID3v2 tag remains. A tag that cannot carry a footer (v2.2, v2.3) is written in front.
/// </para>
/// <para>
/// Saving rewrites only the tags. The stream bytes, and anything else between the stream and
/// the ID3v1 tag (an APEv2 tag, for example), are copied unchanged. A save with no tag change
/// writes the original bytes. A new tag is ID3v2: a trailing ID3v1 tag after a video elementary
/// stream becomes part of its last picture to a decoder that does not look for it, so ID3v1 is
/// only kept or written when the file already has one or the caller sets
/// <see cref="Id3v1Tag"/>. ffmpeg probes the first megabyte, so an ID3v2 tag larger than about
/// 1 MiB (large cover art) can make ffmpeg take the file for MP3.
/// </para>
/// <para>
/// Reading uses the first and the last 256 KiB of the stream (4 MiB when those lack a codec
/// header or a time stamp). See <see cref="Duration"/> for how the length is measured.
/// </para>
/// </remarks>
public sealed class MpegPsFile : IMediaFile, IPictureSkippable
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

	const int Id3v1Size = 128;

	IFileSystem? _sourceFileSystem;
	bool _disposed;
	TagCreation? _creation;

	// Layout of the file that was read. Render checks the original bytes against it:
	// [prepended ID3v2][stream][APEv2?][appended ID3v2][APEv2?][ID3v1].
	// The stream ends at the first tag after it. Without an appended tag,
	// _appendedStart == _appendedEnd == _footerStart and everything before ID3v1 is copied. The file's length is
	// in Source.
	long _streamEnd;
	long _appendedStart;
	long _appendedEnd;
	long _footerStart;

	/// <summary>The files this object describes; a save from caller bytes must be one of them (#178).</summary>
	internal SourceLength Source { get; } = new ();

	Id3v2Tag? _readId3v2;
	Id3v2Tag? _readAppended;
	Id3v2Tag? _earlierId3v2;
	Id3v1Tag? _readId3v1;

	MpegPsFile ()
	{
	}

	/// <summary>
	/// Gets the source file path if the file was read from disk.
	/// </summary>
	public string? SourcePath { get; private set; }

	/// <summary>
	/// Gets whether the file is a program stream or a video elementary stream.
	/// </summary>
	public MpegPsStreamType StreamType { get; private set; }

	/// <summary>
	/// Gets the systems layer version from the first pack header: 1 for ISO/IEC 11172-1
	/// (marker '0010'), 2 for ISO/IEC 13818-1 (marker '01'), or 0 for an elementary stream.
	/// </summary>
	public int SystemsVersion { get; private set; }

	/// <summary>
	/// Gets the video coding version: 1 for ISO/IEC 11172-2, 2 when the sequence header is
	/// followed by an ISO/IEC 13818-2 sequence extension, or 0 when no sequence header was found.
	/// An MPEG-1 system stream may carry MPEG-2 video.
	/// </summary>
	public int VideoVersion { get; private set; }

	/// <summary>
	/// Gets the duration, or null when it cannot be measured.
	/// </summary>
	/// <remarks>
	/// For a program stream this is the span from the earliest presentation time stamp in the
	/// head to the latest one in the tail, plus the length of the frame that stamp starts
	/// (13818-1 2.4.3.7; 90 kHz, modulo 2^33, so one wrap is handled). It matches ffprobe's
	/// container duration. LPCM and DTS frames add no length, so a stream whose last packet is
	/// LPCM can read up to one packet short. Without time stamps, the SCR of the first and the
	/// last pack is used. For an elementary video stream, the pictures are counted from the
	/// GOP time codes (13818-2 6.3.8) and the pictures after the last GOP. When the time codes
	/// do not advance, it is the stream size over the sequence header's bit rate, which is the
	/// peak rate for a variable-rate stream.
	/// </remarks>
	public TimeSpan? Duration { get; private set; }

	/// <summary>
	/// Gets the properties of the first video stream, or null when no sequence header was found.
	/// The bitrate is the sequence header's bit_rate (the peak for a variable-rate stream), or
	/// 0 when it holds the all-ones code (11172-2 2.4.3.2: variable rate), which MPEG-2
	/// encoders also write when they set no peak rate.
	/// </summary>
	public VideoProperties? VideoProperties { get; private set; }

	/// <summary>
	/// Gets the properties of the first audio stream, or null when there is none.
	/// MPEG audio (stream_id 0xC0 to 0xDF) is read from its frame header; AC-3, DTS and LPCM
	/// in private_stream_1 are identified by their DVD sub-stream id. AC-3 reads its sample rate,
	/// bit rate and channels (ATSC A/52), LPCM its sample rate, sample size and channels. DTS is
	/// identified only.
	/// </summary>
	public AudioProperties? AudioProperties { get; private set; }

	/// <summary>
	/// Gets or sets the ID3v2 tag: the appended tag when the file has one (ID3v2.4 section 5),
	/// otherwise the tag in front of the stream. Set to null to remove every ID3v2 tag the file has.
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
	/// Gets or sets the ID3v1 tag after the stream. Set to null to remove it.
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
	/// Gets the size in bytes of the ID3v2 tag in front of the stream, including its padding and
	/// footer, or 0 when the file had none. The stream starts here. The file is the one the object read or, after a
	/// save over its source, the one that save wrote.
	/// </summary>
	public int Id3v2Size { get; private set; }

	/// <summary>
	/// Gets a view over the ID3v2 and ID3v1 tags: ID3v2 wins when it has a value, and a write
	/// goes to every tag in the view. An appended update tag is followed by the prepended tag it
	/// updates. Reading the view does not create a stored tag. The first write on a tagless file
	/// creates an ID3v2 tag, and a write that leaves that tag empty removes it again, so a save
	/// writes no empty tag.
	/// </summary>
	public Tag? Tag => _disposed ? null : CombinedTag.Over (TagSources,
		_creation ??= new TagCreation (() => new Id3v2Tag (), tag => Id3v2Tag = (Id3v2Tag?)tag));

	Tag?[] TagSources ()
	{
		var earlier = EarlierTag;
		return earlier is null
			? new Tag?[] { Id3v2Tag, Id3v1Tag }
			: new Tag?[] { Id3v2Tag, earlier, Id3v1Tag };
	}

	/// <summary>
	/// The prepended tag that an appended update tag extends, while the appended tag is still the one read.
	/// </summary>
	Id3v2Tag? EarlierTag =>
		_earlierId3v2 is not null && _readAppended is not null && ReferenceEquals (Id3v2Tag, _readAppended) ? _earlierId3v2 : null;

	// Whether the prepended tag an update tag extends was read empty: a tag read empty and left so is written back (#269).
	bool _earlierReadEmpty;

	/// <summary>
	/// The <see cref="EarlierTag"/> a save writes: none once an edit emptied it (#269), so the appended tag, with nothing
	/// in front to update, is written as no update.
	/// </summary>
	Id3v2Tag? WrittenEarlierTag => EarlierTag is { IsEmpty: true } && !_earlierReadEmpty ? null : EarlierTag;

	/// <inheritdoc />
	IMediaProperties? IMediaFile.AudioProperties => AudioProperties;

	/// <inheritdoc />
	ImageProperties? IMediaFile.ImageProperties => null;

	/// <inheritdoc />
	public MediaTypes MediaTypes { get; private set; }

	/// <inheritdoc />
	public MediaFormat Format => MediaFormat.MpegPs;

	/// <summary>
	/// Returns the ID3v2 tag, creating an empty one when the file has none.
	/// </summary>
	/// <returns>The ID3v2 tag.</returns>
	public Id3v2Tag EnsureId3v2Tag ()
	{
		Id3v2Tag ??= new Id3v2Tag ();
		return Id3v2Tag;
	}

	/// <summary>
	/// Checks whether <paramref name="data"/> starts with a pack header or a video sequence
	/// header, after an ID3v2 tag when one is present.
	/// </summary>
	/// <param name="data">The first bytes of the file. With an ID3v2 tag, the bytes after it are needed.</param>
	/// <returns>True when the data starts an MPEG program stream or video elementary stream.</returns>
	public static bool IsValidFormat (ReadOnlySpan<byte> data)
	{
		var tag = StackLength (data, TagLength (data, data.Length, AfterBody (data)));
		return tag < data.Length && MpegPsScanner.StreamStart (data.Slice (tag)) >= 0;
	}

	/// <summary>
	/// Reads a program stream or video elementary stream from its bytes. Only the tags and the
	/// first and last windows of the stream are parsed.
	/// </summary>
	/// <param name="data">The file bytes.</param>
	/// <returns>The file, or why it could not be read.</returns>
	public static MpegPsFileReadResult Read (ReadOnlySpan<byte> data)
	{
		var length = data.Length;
		var tagLength = StackLength (data, TagLength (data, length, AfterBody (data)));
		var trailer = new TrailerLocator (length, tagLength);
		while (trailer.Next (out var offset, out var count))
			trailer.Supply (count > 0 ? data.Slice ((int)offset, count) : []);

		var appended = trailer.AppendedLength > 0
			? data.Slice ((int)(trailer.AppendedEnd - trailer.AppendedLength), trailer.AppendedLength)
			: [];
		var streamEnd = trailer.StreamEnd;
		var window = MpegPsScanner.SmallWindow;
		while (true) {
			var head = data.Slice (tagLength, (int)Math.Min (window, streamEnd - tagLength));
			var tailStart = TailStart (tagLength, streamEnd, window);
			var tail = data.Slice ((int)tailStart, (int)(streamEnd - tailStart));
			var result = Build (data.Slice (0, tagLength), head, trailer, appended, tail, length, tailStart, window, tagLength, out var again);
			if (!again)
				return result;
			window = MpegPsScanner.LargeWindow;
		}
	}

	/// <summary>
	/// Reads a stream by its tags and the windows at both ends of the MPEG stream.
	/// A stream that cannot seek is copied once.
	/// </summary>
	internal static MpegPsFileReadResult Read (Stream stream, string? sourcePath, IFileSystem? fileSystem) =>
		Read (stream, sourcePath, fileSystem, default);

	internal static MpegPsFileReadResult Read (Stream stream, string? sourcePath, IFileSystem? fileSystem, MediaReadOptions options)
	{
		if (!stream.CanSeek)
			return Read (new MemoryStream (StreamBytes.ReadToEnd (stream), writable: false), sourcePath, fileSystem, options);

		var length = stream.Length;
		var first = ReadAt (stream, 0, (int)Math.Min (Id3v2Header.HeaderSize, length));
		var tagLength = TagLength (first, length, FooterIdentifier (stream, first, length));
		if (tagLength > 0 && tagLength < length)
			tagLength = (int)Math.Min (Id3v2Tag.StackEnd (stream, tagLength, length), int.MaxValue);
		byte[] tag;
		var droppedPictures = false;
		if (tagLength <= 0) {
			tag = [];
		} else if (options.SkipPictures) {
			stream.Position = 0;
			var copied = Id3v2Tag.CopyStackWithoutPictures (stream, tagLength);
			tag = copied.Bytes;
			droppedPictures |= copied.DroppedPictures;
		} else {
			tag = ReadAt (stream, 0, tagLength);
		}
		if (options.SkipPictures ? tagLength > length : tag.Length != tagLength)
			return MpegPsFileReadResult.Failure ("The stream ended inside the ID3v2 tag");
		var trailer = new TrailerLocator (length, tagLength);
		while (trailer.Next (out var offset, out var count))
			trailer.Supply (ReadAt (stream, offset, count));

		byte[] appended;
		if (trailer.AppendedLength <= 0) {
			appended = [];
		} else if (options.SkipPictures) {
			stream.Position = trailer.AppendedEnd - trailer.AppendedLength;
			var copy = Id3v2Tag.CopyWithoutPictures (stream, trailer.AppendedEnd);
			droppedPictures |= copy.DroppedPictures;
			appended = copy.Bytes;
		} else {
			appended = ReadAt (stream, trailer.AppendedEnd - trailer.AppendedLength, trailer.AppendedLength);
		}
		var streamEnd = trailer.StreamEnd;
		var window = MpegPsScanner.SmallWindow;
		while (true) {
			var head = ReadAt (stream, tagLength, (int)Math.Min (window, streamEnd - tagLength));
			var tailStart = TailStart (tagLength, streamEnd, window);
			var tail = ReadAt (stream, tailStart, (int)(streamEnd - tailStart));
			var result = Build (tag, head, trailer, appended, tail, length, tailStart, window, tagLength, out var again);
			if (!again) {
				if (options.SkipPictures && result.IsSuccess && result.File is not null) {
					// A tag empty only for the pictures left out is not one the file holds empty (#269).
					if (droppedPictures)
						result.File._heldEmptyId3v2 = null;
					result.File.MarkPicturesSkipped ();
				}
				return WithSource (result, sourcePath, fileSystem);
			}

			window = MpegPsScanner.LargeWindow;
		}
	}

	/// <summary>
	/// Asynchronously reads a stream by its tags and the windows at both ends of the MPEG stream.
	/// </summary>
	internal static async Task<MpegPsFileReadResult> ReadAsync (
		Stream stream,
		string? sourcePath,
		IFileSystem? fileSystem,
		CancellationToken cancellationToken)
	{
		cancellationToken.ThrowIfCancellationRequested ();
		if (!stream.CanSeek) {
			var all = await StreamBytes.ReadToEndAsync (stream, cancellationToken).ConfigureAwait (false);
			return WithSource (Read (all), sourcePath, fileSystem);
		}

		var length = stream.Length;
		var first = await ReadAtAsync (stream, 0, (int)Math.Min (Id3v2Header.HeaderSize, length), cancellationToken).ConfigureAwait (false);
		var footer = await FooterIdentifierAsync (stream, first, length, cancellationToken).ConfigureAwait (false);
		var tagLength = TagLength (first, length, footer);
		if (tagLength > 0 && tagLength < length)
			tagLength = (int)Math.Min (await Id3v2Tag.StackEndAsync (stream, tagLength, length, cancellationToken).ConfigureAwait (false), int.MaxValue);
		var tag = tagLength > 0 ? await ReadAtAsync (stream, 0, tagLength, cancellationToken).ConfigureAwait (false) : [];
		if (tag.Length != tagLength)
			return MpegPsFileReadResult.Failure ("The stream ended inside the ID3v2 tag");
		var trailer = new TrailerLocator (length, tagLength);
		while (trailer.Next (out var offset, out var count))
			trailer.Supply (await ReadAtAsync (stream, offset, count, cancellationToken).ConfigureAwait (false));

		var appended = trailer.AppendedLength > 0
			? await ReadAtAsync (stream, trailer.AppendedEnd - trailer.AppendedLength, trailer.AppendedLength, cancellationToken).ConfigureAwait (false)
			: [];
		var streamEnd = trailer.StreamEnd;
		var window = MpegPsScanner.SmallWindow;
		while (true) {
			var head = await ReadAtAsync (stream, tagLength, (int)Math.Min (window, streamEnd - tagLength), cancellationToken).ConfigureAwait (false);
			var tailStart = TailStart (tagLength, streamEnd, window);
			var tail = await ReadAtAsync (stream, tailStart, (int)(streamEnd - tailStart), cancellationToken).ConfigureAwait (false);
			var result = Build (tag, head, trailer, appended, tail, length, tailStart, window, tagLength, out var again);
			if (!again)
				return WithSource (result, sourcePath, fileSystem);
			window = MpegPsScanner.LargeWindow;
		}
	}

	/// <summary>
	/// Reads an MPEG program stream or video elementary stream from disk. Only the tags and
	/// the windows at both ends of the stream are read.
	/// </summary>
	/// <param name="path">The file path.</param>
	/// <param name="fileSystem">Optional file system abstraction for testing.</param>
	/// <returns>The file, or why it could not be read.</returns>
	public static MpegPsFileReadResult ReadFromFile (string path, IFileSystem? fileSystem = null)
	{
#if NETSTANDARD2_0 || NETSTANDARD2_1
		if (path is null)
			throw new ArgumentNullException (nameof (path));
#else
		ArgumentNullException.ThrowIfNull (path);
#endif
		var fs = fileSystem ?? DefaultFileSystem.Instance;
		if (!fs.FileExists (path))
			return MpegPsFileReadResult.Failure ($"File not found: {path}");

		try {
			using var stream = fs.OpenRead (path);
			return Read (stream, path, fileSystem);
		} catch (IOException ex) {
			return MpegPsFileReadResult.Failure ($"Failed to read file: {ex.Message}");
		} catch (UnauthorizedAccessException ex) {
			return MpegPsFileReadResult.Failure ($"Access denied: {ex.Message}");
		}
	}

	/// <summary>
	/// Asynchronously reads an MPEG program stream or video elementary stream from disk.
	/// </summary>
	/// <param name="path">The file path.</param>
	/// <param name="fileSystem">Optional file system abstraction for testing.</param>
	/// <param name="cancellationToken">A token to cancel the read.</param>
	/// <returns>The file, or why it could not be read.</returns>
	public static async Task<MpegPsFileReadResult> ReadFromFileAsync (
		string path,
		IFileSystem? fileSystem = null,
		CancellationToken cancellationToken = default)
	{
#if NETSTANDARD2_0 || NETSTANDARD2_1
		if (path is null)
			throw new ArgumentNullException (nameof (path));
#else
		ArgumentNullException.ThrowIfNull (path);
#endif
		var fs = fileSystem ?? DefaultFileSystem.Instance;
		if (!fs.FileExists (path))
			return MpegPsFileReadResult.Failure ($"File not found: {path}");

		try {
			using var stream = fs.OpenRead (path);
			return await ReadAsync (stream, path, fileSystem, cancellationToken).ConfigureAwait (false);
		} catch (IOException ex) {
			return MpegPsFileReadResult.Failure ($"Failed to read file: {ex.Message}");
		} catch (UnauthorizedAccessException ex) {
			return MpegPsFileReadResult.Failure ($"Access denied: {ex.Message}");
		} catch (OperationCanceledException) {
			return MpegPsFileReadResult.Failure ("Operation was cancelled");
		}
	}

	/// <summary>
	/// Reads a file without an error string.
	/// </summary>
	/// <param name="data">The file bytes.</param>
	/// <param name="file">The file when reading succeeded.</param>
	/// <returns>True when reading succeeded.</returns>
	public static bool TryRead (ReadOnlySpan<byte> data, out MpegPsFile? file)
	{
		var result = Read (data);
		file = result.File;
		return result.IsSuccess;
	}

	/// <summary>
	/// True when the bytes after the ID3v2 tag at the start of <paramref name="stream"/> start
	/// an MPEG stream. Reads the tag header and the first bytes after the tag.
	/// </summary>
	internal static bool StartsAfterId3v2 (Stream stream)
	{
		var length = stream.Length;
		var first = ReadAt (stream, 0, (int)Math.Min (Id3v2Header.HeaderSize, length));
		var tag = TagLength (first, length, FooterIdentifier (stream, first, length));
		if (tag <= 0)
			return false;
		// The stream starts after every tag stacked behind the first (#195).
		var stackEnd = Id3v2Tag.StackEnd (stream, tag, length);
		var next = ReadAt (stream, stackEnd, (int)Math.Min (64, length - stackEnd));
		return MpegPsScanner.StreamStart (next) >= 0;
	}

	// The end of a stack of ID3v2 tags behind the first, which ends at tagLength (#195): every complete tag that follows
	// is the stack's, read merged with the first, and the stream starts after the last.
	static int StackLength (ReadOnlySpan<byte> data, int tagLength) =>
		tagLength > 0 && tagLength < data.Length ? (int)Math.Min (Id3v2Tag.StackEnd (data, tagLength), int.MaxValue) : tagLength;

	/// <summary>
	/// The bytes of the ID3v2 tag at the start, or 0. A declared size past the end of the file
	/// is clamped, so nothing after it is read as the stream.
	/// </summary>
	/// <remarks>
	/// ID3v2.4 structure 3.1: "ID3", a version and revision below 0xFF, flags, and a syncsafe
	/// size whose bytes are below 0x80. A version this library does not parse is still skipped,
	/// as the specification asks, and its bytes are kept on save. A v2.4 footer adds 10 bytes when it
	/// is there (3.4: a copy of the header whose identifier is "3DI"); a footer flag with no "3DI"
	/// after the body does not take the 10 bytes after it from the stream (#202).
	/// https://id3.org/id3v2.4.0-structure
	/// </remarks>
	/// <param name="first">The tag's first 10 bytes, or more.</param>
	/// <param name="length">The file's length.</param>
	/// <param name="afterBody">The bytes after the tag's body, where a footer's "3DI" would be: <see cref="AfterBody"/>
	/// in data, <see cref="FooterIdentifier"/> from a stream.</param>
	static int TagLength (ReadOnlySpan<byte> first, long length, ReadOnlySpan<byte> afterBody)
	{
		if (first.Length < Id3v2Header.HeaderSize || first[0] != 'I' || first[1] != 'D' || first[2] != '3')
			return 0;
		if (first[3] == 0xFF || first[4] == 0xFF)
			return 0;
		if ((first[6] | first[7] | first[8] | first[9]) >= 0x80)
			return 0;

		var body = Id3v2Header.HeaderSize + DeclaredSize (first);
		var footer = first[3] >= 4 && (first[5] & 0x10) != 0 && Id3v2Header.IsFooterIdentifier (afterBody) ? Id3v2Header.FooterSize : 0;
		return (int)Math.Min (body + footer, length);
	}

	static long DeclaredSize (ReadOnlySpan<byte> first) =>
		((long)first[6] << 21) | ((long)first[7] << 14) | ((long)first[8] << 7) | first[9];

	// The bytes after the body of the ID3v2 tag that starts data, where a v2.4 footer's "3DI" would be, or empty.
	static ReadOnlySpan<byte> AfterBody (ReadOnlySpan<byte> data)
	{
		if (data.Length < Id3v2Header.HeaderSize || (data[6] | data[7] | data[8] | data[9]) >= 0x80)
			return [];
		var body = Id3v2Header.HeaderSize + DeclaredSize (data);
		return body < data.Length ? data.Slice ((int)body) : [];
	}

	// The stream twin of AfterBody: the three bytes after the body of the tag whose header is first, read there.
	static byte[] FooterIdentifier (Stream stream, ReadOnlySpan<byte> first, long length) =>
		FooterAt (first, length) is { } body ? ReadAt (stream, body, 3) : [];

	static async Task<byte[]> FooterIdentifierAsync (Stream stream, byte[] first, long length, CancellationToken cancellationToken) =>
		FooterAt (first, length) is { } body ? await ReadAtAsync (stream, body, 3, cancellationToken).ConfigureAwait (false) : [];

	// Where the footer identifier of the ID3v2.4 tag whose header is first would start, when its header flags a footer
	// and the stream holds the identifier's 3 bytes there; otherwise null.
	static long? FooterAt (ReadOnlySpan<byte> first, long length)
	{
		if (first.Length < Id3v2Header.HeaderSize || first[3] < 4 || (first[5] & 0x10) == 0 || (first[6] | first[7] | first[8] | first[9]) >= 0x80)
			return null;
		var body = Id3v2Header.HeaderSize + DeclaredSize (first);
		return body + 3 > length ? null : body;
	}

	/// <summary>
	/// The length of an appended ID3v2 tag whose footer is <paramref name="footer"/>, the 10 bytes
	/// before <paramref name="end"/>, or 0. The tag may not reach back past <paramref name="floor"/>.
	/// </summary>
	/// <remarks>
	/// ID3v2.4 structure 3.4: "It is REQUIRED to add a footer to an appended tag". The footer is a
	/// copy of the header with the identifier "3DI": version $04 00, flags with the footer bit
	/// (3.1 flag d) set, and the syncsafe size, which excludes the header and the footer.
	/// The tag spans size + 20 bytes. Footers exist only in v2.4.
	/// https://id3.org/id3v2.4.0-structure
	/// </remarks>
	static int AppendedLength (ReadOnlySpan<byte> footer, long end, long floor)
	{
		if (footer.Length != Id3v2Header.FooterSize || footer[0] != '3' || footer[1] != 'D' || footer[2] != 'I')
			return 0;
		if (footer[3] != 4 || footer[4] == 0xFF || (footer[5] & 0x10) == 0)
			return 0;
		if ((footer[6] | footer[7] | footer[8] | footer[9]) >= 0x80)
			return 0;

		var size = ((long)footer[6] << 21) | ((long)footer[7] << 14) | ((long)footer[8] << 7) | footer[9];
		var total = Id3v2Header.HeaderSize + size + Id3v2Header.FooterSize;
		return total <= end - floor ? (int)total : 0;
	}

	/// <summary>
	/// The APEv2 footer in <paramref name="footer"/>, the 32 bytes before the end of that tag, or null. Its tag is
	/// <see cref="ApeTagFooter.TagSize"/> bytes, and 32 more when <see cref="ApeTagFooter.HeaderIn"/> finds a header;
	/// the caller bounds the length by the prepended tag: an APEv2 tag may not start before the stream does.
	/// </summary>
	static ApeTagFooter? ApeFooter (ReadOnlySpan<byte> footer)
	{
		if (footer.Length != ApeTagFooter.Size)
			return null;
		var parsed = ApeTagFooter.Parse (footer);
		return parsed.IsSuccess && parsed.Footer is { IsHeader: false } ape && ape.TagSize > 0 ? ape : null;
	}

	/// <summary>
	/// True when <paramref name="header"/> is an "ID3" header that matches <paramref name="footer"/>,
	/// its "3DI" copy (3.4): the same version, flags and size.
	/// </summary>
	static bool HeaderMatches (ReadOnlySpan<byte> header, ReadOnlySpan<byte> footer) =>
		header.Length == Id3v2Header.HeaderSize && footer.Length == Id3v2Header.FooterSize
		&& header[0] == 'I' && header[1] == 'D' && header[2] == '3'
		&& header.Slice (3).SequenceEqual (footer.Slice (3));

	/// <summary>
	/// ID3v2.4 structure 3.2: the extended header (flag b of the header) holds its size, the number
	/// of flag bytes, and the flags; flag b there marks the tag as an update of an earlier one.
	/// </summary>
	static bool IsUpdate (ReadOnlySpan<byte> tag) =>
		tag.Length >= 16 && (tag[5] & 0x40) != 0 && tag[14] == 1 && (tag[15] & 0x40) != 0;

	static long TailStart (long streamStart, long streamEnd, int window) =>
		Math.Max (streamStart, streamEnd - window);

	static byte[] ReadAt (Stream stream, long offset, int count)
	{
		if (count <= 0)
			return [];
		stream.Position = offset;
		return StreamBytes.ReadAtMost (stream, count);
	}

	static async Task<byte[]> ReadAtAsync (Stream stream, long offset, int count, CancellationToken cancellationToken)
	{
		if (count <= 0)
			return [];
		stream.Position = offset;
		return await StreamBytes.ReadAtMostAsync (stream, count, cancellationToken).ConfigureAwait (false);
	}

	/// <summary>
	/// Builds the file from the prepended tag bytes, the head of the stream, the tags the
	/// <see cref="TrailerLocator"/> found after it, and the tail of the stream.
	/// <paramref name="again"/> asks for larger windows.
	/// </summary>
	static MpegPsFileReadResult Build (
		ReadOnlySpan<byte> tag,
		ReadOnlySpan<byte> head,
		TrailerLocator trailer,
		ReadOnlySpan<byte> appended,
		ReadOnlySpan<byte> tail,
		long length,
		long tailStart,
		int window,
		long storedTagLength,
		out bool again)
	{
		again = false;
		var zeros = MpegPsScanner.StreamStart (head);
		if (zeros < 0)
			return MpegPsFileReadResult.Failure ("Not an MPEG program stream or video elementary stream: no pack or sequence header");

		var streamStart = storedTagLength + zeros;
		var footerStart = trailer.FooterStart;
		var streamEnd = trailer.StreamEnd;
		var analysis = MpegPsScanner.Analyze (
			head.Slice (zeros),
			tail,
			Math.Max (0, streamEnd - streamStart),
			tailStart - streamStart);

		// A head that already reaches the tags after the stream gains nothing from a larger window.
		// The tail needs no such check: when it holds the whole stream it saw every stamp the head did.
		var headIsAll = storedTagLength + head.Length >= streamEnd;
		if (window < MpegPsScanner.LargeWindow
			&& ((analysis.NeedsLargerHead && !headIsAll) || analysis.NeedsLargerTail)) {
			again = true;
			return default;
		}

		var file = new MpegPsFile {
			StreamType = analysis.StreamType,
			SystemsVersion = analysis.SystemsVersion,
			Duration = analysis.Duration,
			Id3v2Size = (int)storedTagLength,
			_streamEnd = streamEnd,
			_appendedStart = appended.IsEmpty ? footerStart : trailer.AppendedEnd - trailer.AppendedLength,
			_appendedEnd = appended.IsEmpty ? footerStart : trailer.AppendedEnd,
			_footerStart = footerStart
		};
		file.Source.Record (length);

		// One inflation budget for both tags this read parses (#275).
		var budget = new InflateBudget ();
		if (tag.Length > 0) {
			// A stack of tags is read as one, merged (#195).
			var parsed = Id3v2Tag.ReadStack (tag, budget, out _);
			if (parsed.IsSuccess)
				file.Id3v2Tag = file._readId3v2 = parsed.Tag;
		}

		// ID3v2.4 section 5: "For every new tag that is found, the old tag should be discarded
		// unless the update flag in the extended header (section 3.2) is set." The appended tag
		// is found after the prepended one, so it replaces it, or updates it.
		if (!appended.IsEmpty) {
			var parsed = Id3v2Tag.Read (appended, budget);
			if (parsed.IsSuccess) {
				file._readAppended = parsed.Tag;
				if (IsUpdate (appended)) {
					file._earlierId3v2 = file._readId3v2;
					file._earlierReadEmpty = file._readId3v2?.IsEmpty == true;
				}
				file.Id3v2Tag = parsed.Tag;
			}
		}

		if (footerStart < length) {
			var parsed = Id3v1Tag.ReadRun (trailer.Footer);
			if (parsed.IsSuccess)
				file.Id3v1Tag = file._readId3v1 = parsed.Tag;
		}

		file._heldEmptyId3v2 = EmptiedId3.HeldEmpty (file.Id3v2Tag);
		file._heldBlankId3v1 = EmptiedId3.HeldEmpty (file.Id3v1Tag);

		var duration = analysis.Duration ?? TimeSpan.Zero;
		if (analysis.Video is MpegVideoSequenceHeader video) {
			file.VideoVersion = video.Version;
			file.VideoProperties = new VideoProperties (
				duration,
				video.Width,
				video.Height,
				(int)Math.Min (int.MaxValue, video.BitRate / 1000),
				video.FrameRate,
				video.Version == 2 ? "MPEG-2 Video" : "MPEG-1 Video");
		}

		if (analysis.Audio is MpegPsAudio audio) {
			file.AudioProperties = new AudioProperties (
				duration,
				audio.Bitrate,
				audio.SampleRate,
				audio.BitsPerSample,
				audio.Channels,
				audio.Codec);
		}

		var types = MediaTypes.None;
		if (analysis.HasVideo)
			types |= MediaTypes.Video;
		if (analysis.HasAudio)
			types |= MediaTypes.Audio;
		file.MediaTypes = types;
		return MpegPsFileReadResult.Success (file);
	}

	static MpegPsFileReadResult WithSource (MpegPsFileReadResult result, string? sourcePath, IFileSystem? fileSystem)
	{
		if (result.IsSuccess && result.File is not null) {
			result.File.SourcePath = sourcePath;
			result.File._sourceFileSystem = fileSystem;
		}

		return result;
	}

	// ID3v1 text is Latin-1: a value it cannot hold that no other tag holds fails the save (Id3v1Tag.Latin1Refusal).
	string? Id3v1Refusal () => Id3v1Tag?.Latin1Refusal ("MPEG-PS", nameof (MpegPsFile), Id3v2Tag, EarlierTag);

	/// <summary>
	/// Renders the file with the current tags around the original stream bytes.
	/// </summary>
	/// <remarks>
	/// The bytes of the file this instance was read from.
	/// </remarks>
	/// <returns>The new file bytes, or empty when <paramref name="originalData"/> is not that file.</returns>
	/// <exception cref="InvalidOperationException">The ID3v1 tag holds text Latin-1 cannot hold that no other tag of the file holds.</exception>
	public BinaryData Render (ReadOnlySpan<byte> originalData)
	{
		if (Id3v1Refusal () is string refusal)
			throw new InvalidOperationException (refusal);
		var rendered = Assemble (originalData, out _);
		if (!rendered.IsEmpty)
			_creation?.Settle (TagSources ());
		return rendered;
	}

	BinaryData Assemble (ReadOnlySpan<byte> originalData, out Written written)
	{
		written = default;
		if (!SameFile (originalData.Length))
			return BinaryData.Empty;
		if (MpegPsScanner.StreamStart (originalData.Slice (Id3v2Size, (int)Math.Min (64, _streamEnd - Id3v2Size))) < 0)
			return BinaryData.Empty;

		var appended = RenderAppendedId3v2 (
			originalData.Slice ((int)_appendedStart, (int)(_appendedEnd - _appendedStart)),
			out var appendedUnchanged);
		var head = RenderPrependedId3v2 (originalData.Slice (0, Id3v2Size), appendedUnchanged);
		var foot = RenderId3v1 (Id3v1Original (originalData));
		var stream = originalData.Slice (Id3v2Size, (int)(_appendedStart - Id3v2Size));
		var between = originalData.Slice ((int)_appendedEnd, (int)(_footerStart - _appendedEnd));
		written = new Written (head.Length, stream.Length, appended.Length, between.Length, foot.Length);
		using var builder = new BinaryDataBuilder (head.Length + stream.Length + appended.Length + between.Length + foot.Length);
		builder.Add (head);
		builder.Add (stream);
		builder.Add (appended);
		builder.Add (between);
		builder.Add (foot);
		return builder.ToBinaryData ();
	}

	// The lengths of the parts a save writes: the tag in front, the stream, the tag at the end, the bytes between it
	// and ID3v1, and ID3v1.
	readonly record struct Written (int Head, long Stream, int Appended, long Between, int Foot)
	{
		public long Length => Head + Stream + Appended + Between + Foot;
	}

	// A save that rewrote the source leaves the object describing the file it wrote (#179), as a read of that file
	// would: the parts sit where they were written, and the tags it wrote are the ones that file holds.
	FileWriteResult Adopt (
		FileWriteResult result,
		Written written,
		ReadOnlyMemory<byte> head,
		ReadOnlyMemory<byte> appended,
		ReadOnlyMemory<byte> foot,
		string? source,
		IFileSystem? fileSystem)
	{
		if (!result.IsSuccess)
			return result;
		_creation?.Settle (TagSources ());
		var length = written.Length;
		if (!SavedOverSource.Holds (source, fileSystem, length,
				new WrittenBytes (0, head),
				new WrittenBytes (written.Head + written.Stream, appended),
				new WrittenBytes (length - written.Foot, foot)))
			return result;

		// The tag in front is the one read there while an appended tag is written (RenderPrependedId3v2), else the
		// current tag; one that did not parse stays unparsed. An appended tag is written whenever WritesAppended
		// (RenderAppendedId3v2), and it is an update of the tag in front when it was written as one.
		var update = WrittenEarlierTag is not null;
		var front = written.Head == 0 ? null : WritesAppended || SavedId3v2 is null ? _readId3v2 : Id3v2Tag;
		var end = WritesAppended ? Id3v2Tag : null;
		_readId3v2 = front;
		_readAppended = end;
		_earlierId3v2 = end is not null && update ? front : null;
		// As a fresh read of the saved file sets it: a tag written empty in front of the update tag is one read empty.
		_earlierReadEmpty = _earlierId3v2?.IsEmpty == true;
		_readId3v1 = written.Foot > 0 ? Id3v1Tag : null;
		AdoptId3 (written.Head > 0 || written.Appended > 0, written.Foot > 0, end is null ? front : null);
		_creation?.Written ();
		_streamEnd = written.Head + (_streamEnd - Id3v2Size);
		Id3v2Size = written.Head;
		_appendedStart = written.Head + written.Stream;
		_appendedEnd = _appendedStart + written.Appended;
		_footerStart = _appendedEnd + written.Between;
		Source.Rewrote (length);
		return result;
	}

	FileWriteResult Adopt (FileWriteResult result, Written written, ReadOnlyMemory<byte> rendered, string? source, IFileSystem? fileSystem) =>
		Adopt (
			result,
			written,
			rendered[..written.Head],
			rendered.Slice ((int)(written.Head + written.Stream), written.Appended),
			rendered[(rendered.Length - written.Foot)..],
			source,
			fileSystem);

	async Task<FileWriteResult> Adopt (Task<FileWriteResult> save, Written written, ReadOnlyMemory<byte> rendered, string? source, IFileSystem? fileSystem) =>
		Adopt (await save.ConfigureAwait (false), written, rendered, source, fileSystem);

	bool SameFile (long length) =>
		Source.Describes (length)
		&& _footerStart <= length
		&& _appendedEnd <= _footerStart
		&& _appendedStart <= _appendedEnd
		&& _streamEnd <= _appendedStart
		&& Id3v2Size <= _streamEnd;

	// The ID3v1 tag read, or the run of tags read as one (#195), as the file holds it.
	ReadOnlySpan<byte> Id3v1Original (ReadOnlySpan<byte> originalData) =>
		Id3v1Tag is not null && ReferenceEquals (Id3v1Tag, _readId3v1)
			? originalData.Slice ((int)Math.Max (0, Math.Min (_footerStart, originalData.Length - Id3v1Size)))
			: [];

	/// <summary>
	/// A tag read from the end of the file is written back there while it is a v2.4 tag:
	/// only v2.4 has the footer an appended tag needs (ID3v2.4 structure 3.4). It has no padding,
	/// which 3.3 forbids with a footer. Any other tag goes in front of the stream.
	/// </summary>
	bool WritesAppended => _readAppended is not null && SavedId3v2 is { Version: 4 };

	// The empty tags the file the object describes holds as they were read; a save writes no other empty tag (#269).
	Id3v2Tag? _heldEmptyId3v2;
	Id3v1Tag? _heldBlankId3v1;

	// The ID3v2 tag a save writes: none for one an edit left empty (#269).
	Id3v2Tag? SavedId3v2 => EmptiedId3.Written (Id3v2Tag, _heldEmptyId3v2);

	// After a save over the file it describes, the object holds the tags that file holds (EmptiedId3.Adopted), except
	// that an ID3v2 tag is the file's when the save wrote it in either place: prepended, or appended after an earlier
	// tag (WritesAppended), so the rule tests the tag a save writes rather than the prepended bytes.
	// front is the tag a save wrote in front with no appended tag: the one a dropped update tag had updated, which is
	// then the file's tag, as a fresh read finds it.
	void AdoptId3 (bool wroteId3v2, bool wroteId3v1, Id3v2Tag? front)
	{
		var savedV2 = SavedId3v2;
		if (!wroteId3v1)
			Id3v1Tag = null;
		if (Id3v2Tag is not null && savedV2 is null)
			Id3v2Tag = front ?? EmptiedId3.KeptAfterDrop (Id3v2Tag, WrittenEarlierTag, Id3v1Tag);
		_heldEmptyId3v2 = wroteId3v2 && (savedV2 ?? front) is not null ? EmptiedId3.HeldEmpty (Id3v2Tag) : null;
		_heldBlankId3v1 = EmptiedId3.HeldEmpty (Id3v1Tag);
	}

	// The padding the tag a save writes is rendered with (#275): none for an appended tag, whose update form adds a
	// 7-byte extended header (RenderForEnd), and the default for a prepended one.
	internal int Id3PaddingSize => WritesAppended ? (WrittenEarlierTag is null ? 0 : 7) : Id3v2Tag.DefaultPaddingSize;

	// The tag that was read and still renders as it did keeps its original bytes, padding included.
	// A prepended tag whose bytes did not parse stays until a tag is written in front in its place.
	ReadOnlySpan<byte> RenderPrependedId3v2 (ReadOnlySpan<byte> original, bool appendedUnchanged)
	{
		var unparsed = Id3v2Size > 0 && _readId3v2 is null;
		if (WritesAppended) {
			if (unparsed)
				return original;
			if (WrittenEarlierTag is { } earlier)
				return KeepIfUnchanged (earlier, _readId3v2, original, earlier.Render (), static tag => tag.TryRender ());
			// An edit emptied the prepended tag an update tag extended: it is left out (#269).
			if (EarlierTag is not null)
				return [];

			// The appended tag replaced this one (section 5). An unchanged save keeps the file as it was.
			return appendedUnchanged ? original : [];
		}

		if (SavedId3v2 is not { } tag) {
			// An edit emptied the update tag: it is left out (#269), and the tag it updated stands alone again (section
			// 5), written as it was.
			if (WrittenEarlierTag is { } updated)
				return KeepIfUnchanged (updated, _readId3v2, original, updated.Render (), static tag => tag.TryRender ());
			return unparsed ? original : [];
		}

		return KeepIfUnchanged (tag, _readId3v2, original, tag.Render (), static tag => tag.TryRender ());
	}

	ReadOnlySpan<byte> RenderAppendedId3v2 (ReadOnlySpan<byte> original, out bool unchanged)
	{
		unchanged = true;
		if (original.IsEmpty || _readAppended is null)
			return original;

		unchanged = false;
		if (!WritesAppended)
			return [];

		var update = WrittenEarlierTag is not null;
		var rendered = RenderForEnd (Id3v2Tag!, update);
		// An update tag whose prepended tag the save drops is written again without the update flag.
		var kept = EarlierTag is not null && !update
			? rendered.Span
			: KeepIfUnchanged (Id3v2Tag!, _readAppended, original, rendered, tag => TryRenderForEnd (tag, update));
		unchanged = kept == original;
		return kept;
	}

	static ReadOnlySpan<byte> KeepIfUnchanged (
		Id3v2Tag tag,
		Id3v2Tag? read,
		ReadOnlySpan<byte> original,
		BinaryData rendered,
		Func<Id3v2Tag, BinaryData?> render)
	{
		// The tag as read, rendered again; one that cannot render, too large for its size field, is a changed one (#275).
		if (ReferenceEquals (tag, read)) {
			// A stack of tags read as one is reread as one (#195), and kept whole when the merged tag is unchanged.
			var reread = Id3v2Tag.ReadStack (original, new InflateBudget (), out _);
			if (reread.IsSuccess && render (reread.Tag!) is { } again && again.Span.SequenceEqual (rendered.Span))
				return original;
		}

		return rendered.Span;
	}

	/// <summary>
	/// An appended tag: v2.4 with a footer and no padding. An update tag keeps the extended
	/// header that says so (3.2): size 7, one flag byte with flag b set, and that flag's empty data.
	/// </summary>
	// RenderForEnd, or null when the tag is too large for its size field (#275).
	static BinaryData? TryRenderForEnd (Id3v2Tag tag, bool update)
	{
		try {
			return RenderForEnd (tag, update);
		} catch (Id3v2TagTooLargeException) {
			return null;
		}
	}

	static BinaryData RenderForEnd (Id3v2Tag tag, bool update)
	{
		var rendered = tag.Render (0, withFooter: true);
		if (!update)
			return rendered;

		ReadOnlySpan<byte> extended = [0x00, 0x00, 0x00, 0x07, 0x01, 0x40, 0x00];
		var bytes = rendered.Span;
		var body = bytes.Slice (Id3v2Header.HeaderSize, bytes.Length - Id3v2Header.HeaderSize - Id3v2Header.FooterSize);
		var size = body.Length + extended.Length;
		if (size > Id3v2TagTooLargeException.Limit)
			throw new Id3v2TagTooLargeException ("tag", size, Id3v2TagTooLargeException.Limit);
		Span<byte> header = stackalloc byte[Id3v2Header.HeaderSize];
		bytes.Slice (0, Id3v2Header.HeaderSize).CopyTo (header);
		header[5] |= 0x40;
		header[6] = (byte)((size >> 21) & 0x7F);
		header[7] = (byte)((size >> 14) & 0x7F);
		header[8] = (byte)((size >> 7) & 0x7F);
		header[9] = (byte)(size & 0x7F);
		using var builder = new BinaryDataBuilder (size + Id3v2Header.HeaderSize + Id3v2Header.FooterSize);
		builder.Add (header);
		builder.Add (extended);
		builder.Add (body);
		header[0] = (byte)'3';
		header[1] = (byte)'D';
		header[2] = (byte)'I';
		builder.Add (header);
		return builder.ToBinaryData ();
	}

	ReadOnlySpan<byte> RenderId3v1 (ReadOnlySpan<byte> original)
	{
		if (EmptiedId3.Written (Id3v1Tag, _heldBlankId3v1) is not { } tag)
			return [];

		var rendered = tag.Render ();
		if (ReferenceEquals (tag, _readId3v1)) {
			// A run read as one is kept whole while the merged tag renders as it did when read (#195).
			var reread = original.Length >= Id3v1Size ? Id3v1Tag.ReadRun (original) : default;
			if (reread.IsSuccess && reread.Tag!.Render ().Span.SequenceEqual (rendered.Span))
				return original;
		}

		return rendered.Span;
	}

	/// <summary>
	/// Saves the file to <paramref name="path"/> using <paramref name="originalData"/> for the stream.
	/// </summary>
	/// <param name="path">The target path.</param>
	/// <param name="originalData">The bytes of the file this object was read from or, after a save over its source, of the
	/// file that save wrote; the payload is taken from them at the offsets of that file. Bytes of any other length, a
	/// file it saved elsewhere among them, fail with a result, and nothing is written. An object read from a stream or from data has no
	/// source path: the first file it saves over that holds the bytes it describes becomes its source (#280), so the bytes
	/// it read, saved to another copy after that, fail as well.</param>
	/// <param name="fileSystem">Optional file system abstraction for testing.</param>
	/// <returns>Whether the write succeeded.</returns>
	public FileWriteResult SaveToFile (string path, ReadOnlySpan<byte> originalData, IFileSystem? fileSystem = null)
	{
		// A tag a save renders that is too large for its size field fails the save, never throws (#275).
		try {
			if (PictureSkip.Refuse (this, Id3v2Tag, Id3PaddingSize) is { } denied)
				return denied;
			if (Id3v1Refusal () is string refusal)
				return FileWriteResult.Failure (refusal);

			if (Source.Refuse ("MPEG-PS", originalData.Length) is { } mismatch)
				return mismatch;
			var rendered = Assemble (originalData, out var written);
			if (rendered.IsEmpty)
				return FileWriteResult.Failure ("The original data is not the MPEG stream that was read");

			fileSystem ??= _sourceFileSystem;
			var source = SavedOverSource.SourceFor (SourcePath, path, fileSystem, originalData);
			return Adopt (AtomicFileWriter.Write (path, rendered.Span, fileSystem), written, rendered.Memory, source, fileSystem);
		} catch (Id3v2TagTooLargeException tooLarge) {
			return FileWriteResult.Failure (tooLarge.Message);
		}
	}

	/// <summary>
	/// Saves the file to <paramref name="path"/>, copying the stream from <see cref="SourcePath"/>.
	/// </summary>
	/// <remarks>Writes the same bytes as <see cref="Render"/>. The stream is copied in chunks.</remarks>
	/// <param name="path">The target path.</param>
	/// <param name="fileSystem">Optional file system abstraction for testing.</param>
	/// <returns>Whether the write succeeded.</returns>
	public FileWriteResult SaveToFile (string path, IFileSystem? fileSystem = null)
	{
		// A tag a save renders that is too large for its size field fails the save, never throws (#275).
		try {
			if (PictureSkip.Refuse (this, Id3v2Tag, Id3PaddingSize) is { } denied)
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
	/// Saves the file back to <see cref="SourcePath"/>.
	/// </summary>
	/// <param name="fileSystem">Optional file system abstraction for testing.</param>
	/// <returns>Whether the write succeeded.</returns>
	public FileWriteResult SaveToFile (IFileSystem? fileSystem = null)
	{
		// A tag a save renders that is too large for its size field fails the save, never throws (#275).
		try {
			if (PictureSkip.Refuse (this, Id3v2Tag, Id3PaddingSize) is { } denied)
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
	/// Asynchronously saves the file to <paramref name="path"/> using <paramref name="originalData"/> for the stream.
	/// </summary>
	/// <param name="path">The target path.</param>
	/// <param name="originalData">The bytes of the file this object was read from or, after a save over its source, of the
	/// file that save wrote; the payload is taken from them at the offsets of that file. Bytes of any other length, a
	/// file it saved elsewhere among them, fail with a result, and nothing is written. An object read from a stream or from data has no
	/// source path: the first file it saves over that holds the bytes it describes becomes its source (#280), so the bytes
	/// it read, saved to another copy after that, fail as well.</param>
	/// <param name="fileSystem">Optional file system abstraction for testing.</param>
	/// <param name="cancellationToken">A token to cancel the write.</param>
	/// <returns>Whether the write succeeded.</returns>
	public Task<FileWriteResult> SaveToFileAsync (
		string path,
		ReadOnlyMemory<byte> originalData,
		IFileSystem? fileSystem = null,
		CancellationToken cancellationToken = default)
	{
		// A tag a save renders that is too large for its size field fails the save, never throws (#275).
		try {
			if (PictureSkip.Refuse (this, Id3v2Tag, Id3PaddingSize) is { } denied)
				return Task.FromResult (denied);
			if (Id3v1Refusal () is string refusal)
				return Task.FromResult (FileWriteResult.Failure (refusal));

			if (Source.Refuse ("MPEG-PS", originalData.Length) is { } mismatch)
				return Task.FromResult (mismatch);
			var rendered = Assemble (originalData.Span, out var written);
			if (rendered.IsEmpty)
				return Task.FromResult (FileWriteResult.Failure ("The original data is not the MPEG stream that was read"));

			if (cancellationToken.IsCancellationRequested)
				return Task.FromResult (FileWriteResult.Failure ("Operation was cancelled"));

			fileSystem ??= _sourceFileSystem;
			var source = SavedOverSource.SourceFor (SourcePath, path, fileSystem, originalData.Span);
			return Adopt (AtomicFileWriter.WriteAsync (path, rendered.Memory, fileSystem, cancellationToken), written, rendered.Memory, source, fileSystem);
		} catch (Id3v2TagTooLargeException tooLarge) {
			return Task.FromResult (FileWriteResult.Failure (tooLarge.Message));
		}
	}

	/// <summary>
	/// Asynchronously saves the file to <paramref name="path"/>, copying the stream from <see cref="SourcePath"/>.
	/// </summary>
	/// <remarks>
	/// A source that cannot be opened or rendered is reported before cancellation. A token that is already cancelled returns before the destination is replaced. The copy itself runs to completion.
	/// The bytes match <see cref="Render"/>.
	/// </remarks>
	/// <param name="path">The target path.</param>
	/// <param name="fileSystem">Optional file system abstraction for testing.</param>
	/// <param name="cancellationToken">A token to cancel the write.</param>
	/// <returns>Whether the write succeeded.</returns>
	public Task<FileWriteResult> SaveToFileAsync (
		string path,
		IFileSystem? fileSystem = null,
		CancellationToken cancellationToken = default)
	{
		// A tag a save renders that is too large for its size field fails the save, never throws (#275).
		try {
			if (PictureSkip.Refuse (this, Id3v2Tag, Id3PaddingSize) is { } denied)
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

	const string NotTheReadStream = "The original data is not the MPEG stream that was read";

	// Same bytes as Render. Tags are read; the stream and the bytes between the tags are copied.
	FileWriteResult SaveFromSource (string destinationPath, IFileSystem? fileSystem, CancellationToken cancellationToken = default)
	{
		OpenedFile? source = null;
		byte[]? chunk = null;
		try {
			if (!PathSave.TryOpen (SourcePath!, fileSystem, out source, out var error))
				return error;

			var opened = source!;
			var fileLength = opened.Length;
			if (!SameFile (fileLength))
				return FileWriteResult.Failure (NotTheReadStream);

			var appendedCount = _appendedEnd - _appendedStart;
			if (appendedCount > int.MaxValue)
				return FileWriteResult.Failure (NotTheReadStream);

			chunk = StreamCopy.Rent ();
			var copyBuffer = chunk;
			var stream = opened.Stream;
			var probeCount = (int)Math.Min (64, _streamEnd - Id3v2Size);
			if (probeCount < 0 || MpegPsScanner.StreamStart (ReadRange (stream, Id3v2Size, probeCount, copyBuffer)) < 0)
				return FileWriteResult.Failure (NotTheReadStream);

			var prepended = ReadRange (stream, 0, Id3v2Size, copyBuffer);
			var appendedOriginal = ReadRange (stream, _appendedStart, (int)appendedCount, copyBuffer);
			var id3Start = Math.Min (_footerStart, fileLength - Id3v1Size);
			var id3Original = Id3v1Tag is not null && ReferenceEquals (Id3v1Tag, _readId3v1)
				? ReadRange (stream, id3Start, (int)(fileLength - id3Start), copyBuffer)
				: [];
			var appended = RenderAppendedId3v2 (appendedOriginal, out var appendedUnchanged).ToArray ();
			var head = RenderPrependedId3v2 (prepended, appendedUnchanged).ToArray ();
			var foot = RenderId3v1 (id3Original).ToArray ();
			var streamCount = _appendedStart - Id3v2Size;
			var betweenCount = _footerStart - _appendedEnd;
			if (head.Length == 0 && streamCount <= 0 && appended.Length == 0 && betweenCount <= 0 && foot.Length == 0)
				return FileWriteResult.Failure (NotTheReadStream);

			if (cancellationToken.IsCancellationRequested)
				return FileWriteResult.Failure ("Failed to re-read source file: Operation was cancelled");

			var streamStart = (long)Id3v2Size;
			var betweenStart = _appendedEnd;
			var saved = PathSave.Replace (destinationPath, opened, output => {
				StreamCopy.Write (output, head, copyBuffer);
				CopyRange (stream, output, streamStart, streamCount, copyBuffer);
				StreamCopy.Write (output, appended, copyBuffer);
				CopyRange (stream, output, betweenStart, betweenCount, copyBuffer);
				StreamCopy.Write (output, foot, copyBuffer);
			});
			source = null;
			var written = new Written (head.Length, Math.Max (0, streamCount), appended.Length, Math.Max (0, betweenCount), foot.Length);
			return Adopt (saved, written, head, appended, foot, SourcePath, fileSystem);
		} catch (Exception ex) when (PathSave.IsReadFailure (ex)) {
			return PathSave.ReadFailure (ex);
		} finally {
			source?.Dispose ();
			if (chunk is not null)
				StreamCopy.Return (chunk);
		}
	}

	static byte[] ReadRange (Stream source, long offset, int count, byte[] chunk)
	{
		if (count <= 0)
			return [];

		var bytes = new byte[count];
		if (source.Position != offset)
			source.Position = offset;
		StreamCopy.Read (source, bytes, 0, count, chunk);
		return bytes;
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
	/// Asynchronously saves the file back to <see cref="SourcePath"/>.
	/// </summary>
	/// <param name="fileSystem">Optional file system abstraction for testing.</param>
	/// <param name="cancellationToken">A token to cancel the write.</param>
	/// <returns>Whether the write succeeded.</returns>
	public Task<FileWriteResult> SaveToFileAsync (
		IFileSystem? fileSystem = null,
		CancellationToken cancellationToken = default)
	{
		// A tag a save renders that is too large for its size field fails the save, never throws (#275).
		try {
			if (PictureSkip.Refuse (this, Id3v2Tag, Id3PaddingSize) is { } denied)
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
	/// Finds the tags after the stream from the back of the file (ID3v2.4 section 5: "Look for a
	/// tag footer, scanning from the back of the file"). A tag whose footer ends the file comes
	/// first: an ID3v2 "3DI" footer whose "ID3" header matches, or an APEv2 footer. Only when
	/// neither ends the file are the last 128 bytes ID3v1, so a "TAG" inside the last 128 bytes of
	/// an appended or APEv2 tag is not taken for one. An appended ID3v2 tag then ends just before
	/// ID3v1, or before an APEv2 tag ("before tags from other tagging systems").
	/// </summary>
	/// <remarks>
	/// The reads are small (8, 10, 32 and 128 bytes) and come one at a time, so the span, stream and
	/// async readers share this one sequence: <see cref="Next"/> names a range and
	/// <see cref="Supply"/> takes its bytes.
	/// </remarks>
	internal sealed class TrailerLocator
	{
		readonly long _length;
		readonly long _floor;
		Step _step;
		long _candidateEnd;
		int _candidateLength;
		byte[] _candidateFooter = [];
		Step _afterCandidate;
		long _boundary = -1;
		bool _peeled;
		int _runTags;

		// An APEv2 footer whose bit 31 claims a header: its tag ends at _apeEnd, and the bytes where the header would
		// start are read next (Step.ApeHeader) before the search that found it (_apeSearch) goes on.
		ApeTagFooter? _apeFooter;
		long _apeEnd;
		Step _apeSearch;

		public TrailerLocator (long length, long floor)
		{
			_length = length;
			_floor = floor;
			FooterStart = length;
			AppendedEnd = length;
			_candidateEnd = length;
			_afterCandidate = Step.EofApe;
			_step = Step.CandidateFooter;
		}

		enum Step
		{
			CandidateFooter,
			CandidateHeader,
			EofApe,
			Id3v1,
			Id3v1Run,
			Id3v1RunBytes,
			Id3v1Ape,
			StreamApe,
			ApeHeader,
			Done
		}

		/// <summary>Where a trailing ID3v1 tag starts, or the file length.</summary>
		public long FooterStart { get; private set; }

		/// <summary>
		/// The ID3v1 tag that ends the file, otherwise empty: the last 128 bytes, or a run of ID3v1 tags back to back that
		/// ends the file, read as one (#195).
		/// </summary>
		public byte[] Footer { get; private set; } = [];

		/// <summary>Where the appended ID3v2 tag ends, when <see cref="AppendedLength"/> is not 0.</summary>
		public long AppendedEnd { get; private set; }

		/// <summary>The bytes of the appended ID3v2 tag, or 0 when there is none.</summary>
		public int AppendedLength { get; private set; }

		/// <summary>
		/// The stream ends at the first tag after it: the appended tag, an APEv2 tag, ID3v1, or the
		/// end of the file. An APEv2 tag just before the appended tag (TagLib# writes one there) counts.
		/// </summary>
		public long StreamEnd { get; private set; }

		public bool Next (out long offset, out int count)
		{
			offset = 0;
			count = 0;
			switch (_step) {
				case Step.CandidateFooter:
					return Before (_candidateEnd, Id3v2Header.FooterSize, out offset, out count);
				case Step.CandidateHeader:
					offset = _candidateEnd - _candidateLength;
					count = Id3v2Header.HeaderSize;
					return true;
				case Step.EofApe:
					return Before (_length, ApeTagFooter.Size, out offset, out count);
				case Step.Id3v1:
					return Before (_length, Id3v1Size, out offset, out count);
				case Step.Id3v1Run:
					// The magic of the 128 bytes before the run, while they lie after the prepended tag.
					if (_runTags < Id3v1Tag.MaxRun && FooterStart - Id3v1Size >= _floor) {
						offset = FooterStart - Id3v1Size;
						count = 3;
						return true;
					}

					EndRun ();
					return Next (out offset, out count);
				case Step.Id3v1RunBytes:
					offset = FooterStart;
					count = (int)(_length - FooterStart);
					return true;
				case Step.Id3v1Ape:
					return Before (FooterStart, ApeTagFooter.Size, out offset, out count);
				case Step.StreamApe:
					return Before (_boundary, ApeTagFooter.Size, out offset, out count);
				case Step.ApeHeader:
					offset = _apeFooter!.HeaderStart (_apeEnd);
					count = ApeTagFooter.Magic.Length;
					return true;
				default:
					if (_peeled)
						return false;

					// Every search is over. Before the innermost tag found, one more APEv2 tag may end the stream.
					_peeled = true;
					_boundary = AppendedLength > 0 ? AppendedEnd - AppendedLength : _boundary >= 0 ? _boundary : FooterStart;
					_step = Step.StreamApe;
					return Before (_boundary, ApeTagFooter.Size, out offset, out count);
			}
		}

		public void Supply (ReadOnlySpan<byte> bytes)
		{
			switch (_step) {
				case Step.CandidateFooter:
					_candidateLength = AppendedLength (bytes, _candidateEnd, _floor);
					if (_candidateLength > 0) {
						_candidateFooter = bytes.ToArray ();
						_step = Step.CandidateHeader;
					} else {
						_step = _afterCandidate;
					}

					break;
				case Step.CandidateHeader:
					if (HeaderMatches (bytes, _candidateFooter)) {
						AppendedEnd = _candidateEnd;
						AppendedLength = _candidateLength;
						_step = Step.Done;
					} else {
						_step = _afterCandidate;
					}

					break;
				case Step.EofApe:
					// An APEv2 tag ends the file: there is no ID3v1, and an appended tag may sit before it.
					Ape (bytes, _length, Step.EofApe);
					break;
				case Step.Id3v1:
					// ID3v1 is the last 128 bytes after the stream; 128 bytes that start inside the
					// prepended tag are part of that tag, as every other trailing tag's floor says.
					if (bytes.Length == Id3v1Size && _length - Id3v1Size >= _floor && Id3v1Tag.Read (bytes).IsSuccess) {
						FooterStart = _length - Id3v1Size;
						Footer = bytes.ToArray ();
						_runTags = 1;
						_step = Step.Id3v1Run;
					} else {
						_step = Step.Done;
					}

					break;
				case Step.Id3v1Run:
					// ID3v1 tags back to back are one run (#195); each step reads three bytes.
					if (Id3v1Tag.IsMagic (bytes)) {
						FooterStart -= Id3v1Size;
						_runTags++;
					} else {
						EndRun ();
					}

					break;
				case Step.Id3v1RunBytes:
					if (bytes.Length == _length - FooterStart)
						Footer = bytes.ToArray ();
					else
						FooterStart = _length - Id3v1Size;
					Probe (FooterStart, Step.Id3v1Ape);
					break;
				case Step.Id3v1Ape:
					Ape (bytes, FooterStart, Step.Id3v1Ape);
					break;
				case Step.StreamApe:
					Ape (bytes, _boundary, Step.StreamApe);
					break;
				case Step.ApeHeader:
					ApeFound ((long)_apeFooter!.TagSize + (_apeFooter.HeaderIn (bytes) ? ApeTagFooter.Size : 0), _apeSearch);
					break;
			}
		}

		// The footer read before end for a search. A header the footer claims is read before the tag's length is known.
		// It starts after the prepended tag, as the APE tag does; bytes inside that tag are not one.
		void Ape (ReadOnlySpan<byte> bytes, long end, Step search)
		{
			var footer = ApeFooter (bytes);
			if (footer is not null && footer.CanHaveHeader (end, _floor)) {
				_apeFooter = footer;
				_apeEnd = end;
				_apeSearch = search;
				_step = Step.ApeHeader;
				return;
			}

			ApeFound (footer?.TagSize ?? 0, search);
		}

		// The search that read an APEv2 footer goes on with its tag's length, or 0 when there was no footer.
		void ApeFound (long length, Step search)
		{
			switch (search) {
				case Step.EofApe:
					_step = Step.Id3v1;
					if (length > 0 && length <= _length - _floor) {
						_boundary = _length - length;
						Probe (_boundary, Step.Done);
					}

					break;
				case Step.Id3v1Ape:
					_step = Step.Done;
					if (length > 0 && length <= FooterStart - _floor) {
						_boundary = FooterStart - length;
						Probe (_boundary, Step.Done);
					}

					break;
				default:
					_step = Step.Done;
					StreamEnd = length > 0 && length <= _boundary - _floor ? _boundary - length : _boundary;
					break;
			}
		}

		// A run of more than one tag reads its bytes next; the search for a tag before ID3v1 then goes on before the run.
		void EndRun ()
		{
			if (FooterStart < _length - Id3v1Size)
				_step = Step.Id3v1RunBytes;
			else
				Probe (FooterStart, Step.Id3v1Ape);
		}

		void Probe (long end, Step after)
		{
			_candidateEnd = end;
			_afterCandidate = after;
			_step = Step.CandidateFooter;
		}

		static bool Before (long end, int count, out long offset, out int length)
		{
			offset = end - count;
			length = count;
			if (offset < 0) {
				offset = 0;
				length = 0;
			}

			return true;
		}
	}

	/// <summary>
	/// Releases the tags and the source path.
	/// </summary>
	public void Dispose ()
	{
		if (_disposed)
			return;

		Id3v2Tag = null;
		Id3v1Tag = null;
		_readId3v2 = null;
		_readAppended = null;
		_earlierId3v2 = null;
		_readId3v1 = null;
		SourcePath = null;
		_sourceFileSystem = null;
		_disposed = true;
	}
}
