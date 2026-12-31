// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2;

namespace TagLibSharp2.Riff;

/// <summary>
/// An AVI file: a RIFF container with the <c>AVI </c> form type.
/// </summary>
/// <remarks>
/// <para>
/// The first RIFF form holds <c>LIST hdrl</c> (the main header and one <c>strl</c> per stream),
/// the <c>LIST movi</c> sample data, and an optional <c>idx1</c> index. OpenDML files add a
/// <c>LIST odml</c> with the total frame count, an <c>indx</c> super index per stream, and
/// <c>RIFF 'AVIX'</c> forms that continue the sample data.
/// </para>
/// <para>
/// Tags are read from every <c>LIST INFO</c> in the first form (the first list wins, a later
/// list fills empty fields; in <see cref="WavFile"/> a later list wins) and from an <c>ID32</c> or <c>id3 </c>
/// chunk holding an ID3v2 tag. The INFO list is the standard AVI tag and the one other tools read.
/// </para>
/// <para>
/// Saving never changes the <c>movi</c> sample bytes. The new tag chunks go into the space the
/// old tag chunks and <c>JUNK</c> chunks before <c>movi</c> used, so <c>movi</c> keeps its offset
/// and every index stays valid. When the tags do not fit, the data after the tags is moved and
/// every absolute offset that points past them is shifted: the RIFF size, <c>idx1</c> entries
/// when they are absolute, each <c>indx</c> super index entry, and each standard index's base offset.
/// A save that leaves the tags unchanged writes the original bytes.
/// </para>
/// <para>References:</para>
/// <list type="bullet">
/// <item>AVI RIFF File Reference: https://learn.microsoft.com/en-us/windows/win32/directshow/avi-riff-file-reference</item>
/// <item>OpenDML AVI File Format Extensions, Version 1.02 (OpenDML AVI M-JPEG File Format Subcommittee, 1996)</item>
/// <item>Multimedia Programming Interface and Data Specifications 1.0 (IBM and Microsoft, 1991), RIFF and the INFO list</item>
/// </list>
/// </remarks>
public sealed class AviFile : IMediaFile, IPictureSkippable
{
	/// <summary>The files this object describes; a save from caller bytes must be one of them (#178).</summary>
	internal SourceLength Source { get; } = new ();

	/// <summary>
	/// Gets whether picture bytes were loaded. False after a read with
	/// <see cref="MediaReadOptions.SkipPictures"/>.
	/// </summary>
	public bool PicturesLoaded { get; private set; } = true;

	void IPictureSkippable.MarkPicturesSkipped () => MarkPicturesSkipped ();

	internal void MarkPicturesSkipped ()
	{
		PicturesLoaded = false;
		PictureSkip.Forget (((IMediaFile)this).Tag);
	}

	/// <summary>
	/// A tag chunk larger than this is not read. An INFO list or an ID3v2 tag (at most 256 MiB) fits.
	/// </summary>
	internal const uint MaxTagChunkBytes = 256 * 1024 * 1024;

	IFileSystem? _sourceFileSystem;
	bool _disposed;

	AviFile (RiffInfoTag info, Id3v2Tag? id3, TimeSpan duration, AudioProperties? audio, VideoProperties? video)
	{
		InfoTag = info;
		Id3v2Tag = id3;
		Duration = duration;
		AudioProperties = audio;
		VideoProperties = video;
	}

	/// <summary>
	/// Gets the RIFF INFO tag. It is empty, not null, when the file has no <c>LIST INFO</c>.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Every INFO list in the first RIFF form is merged into this tag. Save writes one INFO list
	/// between <c>hdrl</c> and <c>movi</c> and turns the others into <c>JUNK</c>. Clearing the tag removes the list.
	/// </para>
	/// <para>
	/// INFO text is in the code page of the file's <c>CSET</c> chunk, ISO 8859-1 when there is none
	/// (Multimedia Programming Interface and Data Specifications 1.0, "CSET (Character Set) Chunk").
	/// A CSET of 65001 (UTF-8), 1252 (Windows-1252), 0 or 28591 (ISO 8859-1) is honoured. ffmpeg and
	/// TagLib# write UTF-8 without a CSET, so with no CSET valid UTF-8 is read as UTF-8 and other text
	/// as Windows-1252; another code page is read as a best effort.
	/// </para>
	/// <para>
	/// On save, a value that was not changed keeps its exact bytes, and the file keeps its CSET (or its
	/// absence). Changed values are written in the file's code page when they all fit it; with no CSET,
	/// or one this library does not encode, only ASCII fits. When one does not fit (#220):
	/// with no CSET and an unchanged value that is not UTF-8, or with a CSET of a code page this library does not decode
	/// (932 or 1251, say), every unchanged value keeps its bytes and the changes are written by the read rule
	/// (Windows-1252 when that reads back as the value, else UTF-8), and such a CSET is dropped: this library already
	/// reads that list by the no-CSET rule, so every value reads back as it read, and a reader that decodes the code page
	/// itself still has the original bytes. Otherwise (no CSET and only ASCII or UTF-8, or a code page this library
	/// decodes: 1252, 28591, 0) the list becomes UTF-8 with a CSET of code page 65001 in front of it:
	/// unchanged UTF-8 and ASCII values keep their bytes, and every other unchanged value is written as the UTF-8 of the
	/// text this reader returned for it (the same text when decoded exactly; the text read when a byte the code page
	/// leaves undefined, 0x81, 0x8D, 0x8F, 0x90 or 0x9D in 1252 or 0x80-0x9F under code page 0, made it a guess). The
	/// new CSET keeps the old one's country, language and dialect codes. A changed value is never refused. mediainfo
	/// ignores CSET.
	/// </para>
	/// </remarks>
	public RiffInfoTag InfoTag { get; }

	/// <summary>
	/// Gets or sets the ID3v2 tag stored in an <c>ID32</c> (or <c>id3 </c>) chunk, or null when there is none.
	/// </summary>
	/// <remarks>
	/// Few players read an ID3v2 tag in AVI. Assigning a tag adds an <c>ID32</c> chunk; assigning
	/// null removes the chunk the tag was read from. A chunk this reader could not parse is kept
	/// while this property stays null.
	/// </remarks>
	public Id3v2Tag? Id3v2Tag {
		get => _id3v2Tag;
		set {
			_id3v2Tag = value;
			_id3Gone = false;
		}
	}

	Id3v2Tag? _id3v2Tag;

	// The ID3v2 tag the view shows: an emptied tag a save over the source did not write is held for a caller who holds
	// it (review 2 B1) and written again once it holds a value, but the file holds no such chunk, so the view goes on as
	// a fresh read of that file does, over the INFO list alone (review 1 N7).
	Id3v2Tag? ViewId3 => _id3Gone && _id3v2Tag is { IsEmpty: true } ? null : _id3v2Tag;

	// Whether the source holds no chunk for the tag held: set by a save over the source that wrote none, cleared by one
	// that wrote it, and by an assignment. A save elsewhere leaves it as it was (contract suite round 3).
	bool _id3Gone;

	/// <summary>Gets the duration of the file.</summary>
	/// <remarks>
	/// Timed by the video stream's strh dwRate / dwScale. The frame count is the OpenDML
	/// <c>dmlh</c> dwTotalFrames when present, because avih dwTotalFrames counts only the first RIFF form.
	/// </remarks>
	public TimeSpan Duration { get; }

	/// <summary>Gets the first audio stream's properties, or null when the file has no audio stream.</summary>
	public AudioProperties? AudioProperties { get; }

	/// <summary>Gets the first video stream's properties, or null when the file has no video stream.</summary>
	/// <remarks><see cref="VideoProperties.Codec"/> is the BITMAPINFOHEADER biCompression FourCC, such as <c>FMP4</c> or <c>MJPG</c>.</remarks>
	public VideoProperties? VideoProperties { get; }

	/// <inheritdoc />
	public MediaTypes MediaTypes =>
		(AudioProperties is null ? MediaTypes.None : MediaTypes.Audio)
		| (VideoProperties is null ? MediaTypes.None : MediaTypes.Video);

	/// <summary>Gets the path the file was read from, when it was read from a path.</summary>
	public string? SourcePath { get; private set; }

	/// <summary>Gets <see cref="MediaFormat.Avi"/>.</summary>
	public MediaFormat Format => MediaFormat.Avi;

	/// <summary>Gets the file's tag view.</summary>
	/// <remarks>
	/// The INFO tag, combined with the ID3v2 tag when there is one; the INFO tag comes first, and a set or
	/// <see cref="Tag.Clear"/> writes both. INFO holds only its own fields (title, artist, album, comment, genre, year,
	/// track, copyright and custom INFO fields): on a file with no ID3v2 tag a field it cannot hold, such as a
	/// MusicBrainz ID, is not stored; assign <see cref="Id3v2Tag"/> first to keep one. A save writes no empty ID3v2 tag,
	/// and after a successful save over the source that emptied it this view is the INFO tag alone, as a fresh read of
	/// the file finds no ID3v2 tag; <see cref="Id3v2Tag"/> keeps it, as a new ID3v2.4 tag, so a value set later through it is written. A save
	/// to another path changes neither. Never null, after <see cref="Dispose"/> too, as <c>AsfFile.Tag</c> and <c>MatroskaFile.Tag</c>.
	/// </remarks>
	public Tag Tag => ViewId3 is { } id3 ? new CombinedTag (InfoTag, id3) : InfoTag;

	/// <inheritdoc />
	Tag? IMediaFile.Tag => Tag;

	IMediaProperties? IMediaFile.AudioProperties => AudioProperties;

	ImageProperties? IMediaFile.ImageProperties => null;

	/// <summary>Returns true when the data starts with a RIFF header whose form type is <c>AVI </c>.</summary>
	/// <param name="data">The start of the file, at least 12 bytes.</param>
	public static bool IsValidFormat (ReadOnlySpan<byte> data) => AviChunks.IsAvi (data);

	/// <summary>Reads an AVI file from its bytes.</summary>
	/// <param name="data">The whole file, or at least every chunk before <c>movi</c>.</param>
	/// <returns>The parsed file, or a failure when the data is not an AVI file.</returns>
	public static AviFileReadResult Read (ReadOnlySpan<byte> data) =>
		SourceLength.Recorded (Parse (data), data.Length);

	// The parse of Read without the length it records: a stream reader parses part of the stream and records the
	// stream's length.
	static AviFileReadResult Parse (ReadOnlySpan<byte> data)
	{
		if (!IsValidFormat (data))
			return AviFileReadResult.Failure ("Not an AVI file: missing RIFF 'AVI ' header");

		RiffInfoTag? info = null;
		Id3v2Tag? id3 = null;
		var sawHeaders = false;
		var sawId3 = false;
		AviHeaders? headers = null;
		var characterSet = AviChunks.CharacterSet (data);
		var codePage = AviChunks.CodePage (data);
		var reader = new AviChunkReader (data);
		while (reader.TryNext (out var chunk)) {
			if (!AviChunks.IsReadable (chunk))
				continue;
			if (!sawHeaders && chunk.IsList (AviChunks.Hdrl)) {
				sawHeaders = true;
				headers = AviHeaders.Parse (AviChunks.Body (data, chunk).Slice (4));
			} else if (chunk.IsList (AviChunks.Info)) {
				var parsed = RiffInfoTag.Parse (new BinaryData (AviChunks.Body (data, chunk)), characterSet, codePage);
				if (parsed is null)
					continue;
				if (info is null)
					info = parsed;
				else
					info.FillMissingFrom (parsed);
			} else if (!sawId3 && chunk.IsId3) {
				sawId3 = true;
				var result = Id3v2Tag.Read (AviChunks.Body (data, chunk));
				if (result.IsSuccess)
					id3 = result.Tag;
			}
		}

		if (headers is null)
			return AviFileReadResult.Failure ("Invalid AVI file: no hdrl list");

		// A streaming writer that never finalized the file leaves RIFF size 0xFFFFFFFF and
		// placeholder frame counts in avih and strh, so the header lengths are not durations.
		if (AviChunks.IsUnfinalized (data))
			headers.ForgetLengths ();

		var duration = AviProperties.Duration (headers);
		var file = new AviFile (
			info ?? new RiffInfoTag (characterSet, codePage),
			id3,
			duration,
			AviProperties.Audio (headers, duration),
			AviProperties.Video (headers, duration));
		return AviFileReadResult.Success (file);
	}

	/// <summary>
	/// Reads an AVI file from a stream. Only the header list and the tag chunks of the first
	/// RIFF form are copied; <c>movi</c>, <c>idx1</c>, <c>JUNK</c> and any <c>AVIX</c> form stay in the stream.
	/// A later save reloads the file from <paramref name="sourcePath"/>.
	/// </summary>
	internal static AviFileReadResult Read (Stream stream, string? sourcePath, IFileSystem? fileSystem) =>
		Read (stream, sourcePath, fileSystem, default);

	internal static AviFileReadResult Read (Stream stream, string? sourcePath, IFileSystem? fileSystem, MediaReadOptions options)
	{
		if (!stream.CanSeek)
			return Read (new MemoryStream (StreamBytes.ReadToEnd (stream), writable: false), sourcePath, fileSystem, options);

		if (stream.Position != 0)
			stream.Position = 0;

		var header = StreamBytes.ReadAtMost (stream, RiffFile.HeaderSize);
		if (!IsValidFormat (header))
			return AviFileReadResult.Failure ("Not an AVI file: missing RIFF 'AVI ' header");

		using var kept = new MemoryStream ();
		StreamBytes.Append (kept, header);
		var limit = AviChunks.FormEnd (BinaryPrimitives.ReadUInt32LittleEndian (header.AsSpan (4)), stream.Length);
		var probe = new byte[12];
		long position = RiffFile.HeaderSize;
		while (position + RiffChunk.HeaderSize <= limit) {
			stream.Position = position;
			var probed = StreamBytes.Read (stream, probe, 0, probe.Length);
			if (probed < RiffChunk.HeaderSize)
				break;

			var size = BinaryPrimitives.ReadUInt32LittleEndian (probe.AsSpan (4));
			var next = position + RiffChunk.HeaderSize + size + (size & 1);
			if (IsKept (probe, probed) && size <= MaxTagChunkBytes) {
				var length = Math.Min (next, limit) - position;
				stream.Position = position;
				byte[] bytes;
				if (options.SkipPictures && IsId3Chunk (probe))
					bytes = ReadId3Chunk (stream, size);
				else
					bytes = StreamBytes.ReadAtMost (stream, (int)length);
				StreamBytes.Append (kept, bytes);
				if (!options.SkipPictures && bytes.Length < length)
					break;
			}

			if (next >= limit)
				break;
			position = next;
		}

		var parsed = WithSource (SourceLength.Recorded (Parse (kept.GetBuffer ().AsSpan (0, (int)kept.Length)), stream.Length), sourcePath, fileSystem);
		if (options.SkipPictures && parsed.IsSuccess && parsed.File is not null)
			parsed.File.MarkPicturesSkipped ();
		return parsed;
	}

	static bool IsId3Chunk (byte[] probe)
	{
		var id = BinaryPrimitives.ReadUInt32LittleEndian (probe);
		return id == AviChunks.Id32 || id == AviChunks.Id3Lower;
	}

	static byte[] ReadId3Chunk (Stream stream, uint size)
	{
		var header = StreamBytes.ReadAtMost (stream, RiffChunk.HeaderSize);
		var bodyEnd = stream.Position + size;
		var body = TagLibSharp2.Id3.Id3v2.Id3v2Tag.CopyWithoutPictures (stream, bodyEnd).Bytes;
		if (stream.Position < bodyEnd)
			PictureSkip.Discard (stream, bodyEnd - stream.Position);
		if ((size & 1) == 1)
			PictureSkip.Discard (stream, 1);
		var chunk = new byte[RiffChunk.HeaderSize + body.Length + (body.Length & 1)];
		header.AsSpan (0, Math.Min (header.Length, 4)).CopyTo (chunk);
		BinaryPrimitives.WriteUInt32LittleEndian (chunk.AsSpan (4), (uint)body.Length);
		body.CopyTo (chunk, RiffChunk.HeaderSize);
		return chunk;
	}

	/// <summary>
	/// The asynchronous twin of <see cref="Read(Stream, string, IFileSystem)"/>: the same chunks are
	/// copied, with asynchronous reads.
	/// </summary>
	internal static async Task<AviFileReadResult> ReadAsync (
		Stream stream,
		string? sourcePath,
		IFileSystem? fileSystem,
		CancellationToken cancellationToken)
	{
		cancellationToken.ThrowIfCancellationRequested ();
		if (!stream.CanSeek)
			return WithSource (Read (await StreamBytes.ReadToEndAsync (stream, cancellationToken).ConfigureAwait (false)), sourcePath, fileSystem);

		if (stream.Position != 0)
			stream.Position = 0;

		var header = await StreamBytes.ReadAtMostAsync (stream, RiffFile.HeaderSize, cancellationToken).ConfigureAwait (false);
		if (!IsValidFormat (header))
			return AviFileReadResult.Failure ("Not an AVI file: missing RIFF 'AVI ' header");

		using var kept = new MemoryStream ();
		StreamBytes.Append (kept, header);
		var limit = AviChunks.FormEnd (BinaryPrimitives.ReadUInt32LittleEndian (header.AsSpan (4)), stream.Length);
		var probe = new byte[12];
		long position = RiffFile.HeaderSize;
		while (position + RiffChunk.HeaderSize <= limit) {
			stream.Position = position;
			var probed = await StreamBytes.ReadAsync (stream, probe, 0, probe.Length, cancellationToken).ConfigureAwait (false);
			if (probed < RiffChunk.HeaderSize)
				break;

			var size = BinaryPrimitives.ReadUInt32LittleEndian (probe.AsSpan (4));
			var next = position + RiffChunk.HeaderSize + size + (size & 1);
			if (IsKept (probe, probed) && size <= MaxTagChunkBytes) {
				var length = Math.Min (next, limit) - position;
				stream.Position = position;
				var bytes = await StreamBytes.ReadAtMostAsync (stream, (int)length, cancellationToken).ConfigureAwait (false);
				StreamBytes.Append (kept, bytes);
				if (bytes.Length < length)
					break;
			}

			if (next >= limit)
				break;
			position = next;
		}

		var parsed = WithSource (SourceLength.Recorded (Parse (kept.GetBuffer ().AsSpan (0, (int)kept.Length)), stream.Length), sourcePath, fileSystem);
		return parsed;
	}

	/// <summary>The chunks <see cref="Read(ReadOnlySpan{byte})"/> uses: <c>LIST hdrl</c>, <c>LIST INFO</c>, <c>CSET</c> (which decides how INFO text decodes), and an ID3v2 chunk.</summary>
	static bool IsKept (byte[] probe, int length)
	{
		var id = BinaryPrimitives.ReadUInt32LittleEndian (probe);
		if (id == AviChunks.Id32 || id == AviChunks.Id3Lower || id == AviChunks.Cset)
			return true;
		if (id != AviChunks.List || length < 12)
			return false;
		var listType = BinaryPrimitives.ReadUInt32LittleEndian (probe.AsSpan (8));
		return listType == AviChunks.Hdrl || listType == AviChunks.Info;
	}

	static AviFileReadResult WithSource (AviFileReadResult result, string? sourcePath, IFileSystem? fileSystem)
	{
		if (result.IsSuccess && result.File is not null) {
			result.File.SourcePath = sourcePath;
			result.File._sourceFileSystem = fileSystem;
		}

		return result;
	}

	/// <summary>Reads an AVI file from its bytes without an error string.</summary>
	/// <param name="data">The file data.</param>
	/// <param name="file">The parsed file when the read succeeds.</param>
	/// <returns>True when the data is an AVI file.</returns>
	public static bool TryRead (ReadOnlySpan<byte> data, out AviFile? file)
	{
		var result = Read (data);
		file = result.File;
		return result.IsSuccess;
	}

	/// <summary>Reads an AVI file from disk.</summary>
	/// <param name="path">The file path.</param>
	/// <param name="fileSystem">Optional file system abstraction.</param>
	/// <returns>The parsed file, or a failure.</returns>
	/// <remarks>Only the header list and the tag chunks are read; <c>movi</c> stays on disk.</remarks>
	public static AviFileReadResult ReadFromFile (string path, IFileSystem? fileSystem = null)
	{
		var fs = fileSystem ?? DefaultFileSystem.Instance;
		if (OpenFailure (path, fs) is { } missing)
			return missing;

		try {
			using var stream = fs.OpenRead (path);
			return Read (stream, path, fileSystem);
		} catch (IOException ex) {
			return AviFileReadResult.Failure ($"Failed to read file: {ex.Message}");
		} catch (UnauthorizedAccessException ex) {
			return AviFileReadResult.Failure ($"Access denied: {ex.Message}");
		}
	}

	/// <summary>Reads an AVI file from disk asynchronously.</summary>
	/// <param name="path">The file path.</param>
	/// <param name="fileSystem">Optional file system abstraction.</param>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>The parsed file, or a failure.</returns>
	/// <remarks>Only the header list and the tag chunks are read; <c>movi</c> stays on disk.</remarks>
	public static async Task<AviFileReadResult> ReadFromFileAsync (
		string path,
		IFileSystem? fileSystem = null,
		CancellationToken cancellationToken = default)
	{
		var fs = fileSystem ?? DefaultFileSystem.Instance;
		if (OpenFailure (path, fs) is { } missing)
			return missing;

		try {
			using var stream = fs.OpenRead (path);
			return await ReadAsync (stream, path, fileSystem, cancellationToken).ConfigureAwait (false);
		} catch (IOException ex) {
			return AviFileReadResult.Failure ($"Failed to read file: {ex.Message}");
		} catch (UnauthorizedAccessException ex) {
			return AviFileReadResult.Failure ($"Access denied: {ex.Message}");
		} catch (OperationCanceledException) {
			return AviFileReadResult.Failure ("Operation was cancelled");
		}
	}

	static AviFileReadResult? OpenFailure (string path, IFileSystem fileSystem)
	{
#if NETSTANDARD2_0 || NETSTANDARD2_1
		if (path is null)
			throw new ArgumentNullException (nameof (path));
#else
		ArgumentNullException.ThrowIfNull (path);
#endif
		return fileSystem.FileExists (path) ? null : AviFileReadResult.Failure ($"File not found: {path}");
	}

	/// <summary>
	/// Writes the current tags into a copy of <paramref name="originalData"/>.
	/// </summary>
	/// <remarks>
	/// The file the tags are written into, normally the file this instance was read from.
	/// </remarks>
	/// <returns>The rewritten file, or empty when the tags cannot be written (see <see cref="SaveToFile(string, ReadOnlySpan{byte}, IFileSystem)"/>).</returns>
	public BinaryData Render (ReadOnlySpan<byte> originalData) =>
		AviRewrite.TryRewrite (originalData, InfoTag, Id3v2Tag, out var rewritten, out _)
			? BinaryData.WrapUnsafe (rewritten)
			: BinaryData.Empty;

	/// <summary>Saves the tags into <paramref name="path"/> using <paramref name="originalData"/> as the container.</summary>
	/// <param name="path">The destination path.</param>
	/// <param name="originalData">The bytes of the file this object was read from, or of a file it has saved since; the
	/// payload is taken from them. Bytes of any other length fail with a result, and nothing is written.</param>
	/// <param name="fileSystem">Optional file system abstraction.</param>
	/// <returns>
	/// The write result. Fails without writing when the data is not an AVI file, has no <c>movi</c>
	/// list, or the tags need more room and an index cannot be verified before the data is moved.
	/// </returns>
	/// <remarks>
	/// The rewritten file is built in memory: one copy of the file when nothing moves, a second when
	/// the data has to move. A path save copies the sample data in chunks instead. The RIFF size is
	/// 32-bit, so a file that would grow past that limit is refused.
	/// </remarks>
	public FileWriteResult SaveToFile (string path, ReadOnlySpan<byte> originalData, IFileSystem? fileSystem = null)
	{
		// A tag a save renders that is too large for its size field fails the save, never throws (#275).
		try {
			if (PictureSkip.Refuse (this, Id3v2Tag, AviRewrite.Id3PaddingSize) is { } denied)
				return denied;

			if (Source.Refuse ("AVI", originalData.Length) is { } mismatch)
				return mismatch;

			if (!AviRewrite.TryRewrite (originalData, InfoTag, Id3v2Tag, out var rewritten, out var error, out var written))
				return FileWriteResult.Failure (error);

			var source = SavedOverSource.SourceFor (SourcePath, path, fileSystem ?? _sourceFileSystem, originalData);
			return Saved (AtomicFileWriter.Write (path, rewritten, fileSystem ?? _sourceFileSystem), path, fileSystem, source, written);
		} catch (Id3v2TagTooLargeException tooLarge) {
			return FileWriteResult.Failure (tooLarge.Message);
		}
	}

	/// <summary>Saves the tags into <paramref name="path"/>, copying the container from <see cref="SourcePath"/>.</summary>
	/// <param name="path">The destination path.</param>
	/// <param name="fileSystem">Optional file system abstraction.</param>
	/// <returns>The write result.</returns>
	/// <remarks>Sample bytes are copied in chunks. <see cref="Render"/> and the span overloads still build one buffer.</remarks>
	public FileWriteResult SaveToFile (string path, IFileSystem? fileSystem = null)
	{
		// A tag a save renders that is too large for its size field fails the save, never throws (#275).
		try {
			if (PictureSkip.Refuse (this, Id3v2Tag, AviRewrite.Id3PaddingSize) is { } denied)
				return denied;
			if (string.IsNullOrEmpty (SourcePath))
				return FileWriteResult.Failure ("No source path available. File was not read from disk.");

			return Saved (SaveStreaming (path, fileSystem ?? _sourceFileSystem, CancellationToken.None, out var written), path, fileSystem, SourcePath, written);
		} catch (Id3v2TagTooLargeException tooLarge) {
			return FileWriteResult.Failure (tooLarge.Message);
		}
	}

	/// <summary>Saves the tags back to <see cref="SourcePath"/>.</summary>
	/// <param name="fileSystem">Optional file system abstraction.</param>
	/// <returns>The write result.</returns>
	public FileWriteResult SaveToFile (IFileSystem? fileSystem = null)
	{
		// A tag a save renders that is too large for its size field fails the save, never throws (#275).
		try {
			if (PictureSkip.Refuse (this, Id3v2Tag, AviRewrite.Id3PaddingSize) is { } denied)
				return denied;
			if (string.IsNullOrEmpty (SourcePath))
				return FileWriteResult.Failure ("No source path available. File was not read from disk.");

			return SaveToFile (SourcePath!, fileSystem);
		} catch (Id3v2TagTooLargeException tooLarge) {
			return FileWriteResult.Failure (tooLarge.Message);
		}
	}

	/// <summary>Saves the tags into <paramref name="path"/> using <paramref name="originalData"/> as the container.</summary>
	/// <param name="path">The destination path.</param>
	/// <param name="originalData">The bytes of the file this object was read from, or of a file it has saved since; the
	/// payload is taken from them. Bytes of any other length fail with a result, and nothing is written.</param>
	/// <param name="fileSystem">Optional file system abstraction.</param>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>The write result.</returns>
	public Task<FileWriteResult> SaveToFileAsync (
		string path,
		ReadOnlyMemory<byte> originalData,
		IFileSystem? fileSystem = null,
		CancellationToken cancellationToken = default)
	{
		// A tag a save renders that is too large for its size field fails the save, never throws (#275).
		try {
			if (PictureSkip.Refuse (this, Id3v2Tag, AviRewrite.Id3PaddingSize) is { } denied)
				return Task.FromResult (denied);

			if (Source.Refuse ("AVI", originalData.Length) is { } mismatch)
				return Task.FromResult (mismatch);

			if (!AviRewrite.TryRewrite (originalData.Span, InfoTag, Id3v2Tag, out var rewritten, out var error, out var written))
				return Task.FromResult (FileWriteResult.Failure (error));

			var source = SavedOverSource.SourceFor (SourcePath, path, fileSystem ?? _sourceFileSystem, originalData.Span);
			return Saved (AtomicFileWriter.WriteAsync (path, rewritten, fileSystem ?? _sourceFileSystem, cancellationToken), path, fileSystem, source, written);
		} catch (Id3v2TagTooLargeException tooLarge) {
			return Task.FromResult (FileWriteResult.Failure (tooLarge.Message));
		}
	}

	/// <summary>Saves the tags into <paramref name="path"/>, copying the container from <see cref="SourcePath"/>.</summary>
	/// <param name="path">The destination path.</param>
	/// <param name="fileSystem">Optional file system abstraction.</param>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>The write result.</returns>
	/// <remarks>Sample bytes are copied in chunks. The span overload still builds one buffer.</remarks>
	public Task<FileWriteResult> SaveToFileAsync (
		string path,
		IFileSystem? fileSystem = null,
		CancellationToken cancellationToken = default)
	{
		// A tag a save renders that is too large for its size field fails the save, never throws (#275).
		try {
			if (PictureSkip.Refuse (this, Id3v2Tag, AviRewrite.Id3PaddingSize) is { } denied)
				return Task.FromResult (denied);
			if (string.IsNullOrEmpty (SourcePath))
				return Task.FromResult (FileWriteResult.Failure ("No source path available. File was not read from disk."));

			return Task.FromResult (Saved (SaveStreaming (path, fileSystem ?? _sourceFileSystem, cancellationToken, out var written), path, fileSystem, SourcePath, written));
		} catch (Id3v2TagTooLargeException tooLarge) {
			return Task.FromResult (FileWriteResult.Failure (tooLarge.Message));
		}
	}

	// Copies the file in chunks. movi payload is not read into one buffer. Indexes are patched
	// from values taken off the source, because the destination stream is not readable. written is what the save did
	// with the INFO list and the CSET chunk.
	FileWriteResult SaveStreaming (string path, IFileSystem? fileSystem, CancellationToken cancellationToken, out InfoWrite written)
	{
		written = InfoWrite.Unchanged (InfoTag.CharacterSet);
		OpenedFile? source = null;
		byte[]? chunk = null;
		try {
			if (!PathSave.TryOpen (SourcePath!, fileSystem, out source, out var openError))
				return openError;

			var opened = source!;
			chunk = StreamCopy.Rent ();
			AviRewrite.StreamPlan? plan;
			try {
				if (!AviRewrite.TryPlanStream (opened.Stream, opened.Length, InfoTag, Id3v2Tag, chunk, out plan, out var error))
					return FileWriteResult.Failure (error);
			} catch (UnauthorizedAccessException ex) {
				return FileWriteResult.Failure ($"Failed to re-read source file: Access denied: {ex.Message}");
			} catch (IOException ex) {
				return FileWriteResult.Failure ($"Failed to re-read source file: Failed to read file: {ex.Message}");
			}

			if (cancellationToken.IsCancellationRequested)
				return FileWriteResult.Failure ("Failed to re-read source file: Operation was cancelled");

			var copy = chunk;
			var rewrite = plan!;
			written = rewrite.Written;
			var replaced = PathSave.Replace (path, opened, output => AviRewrite.WritePlan (opened.Stream, output, rewrite, copy));
			source = null;
			return replaced;
		} finally {
			source?.Dispose ();
			if (chunk is not null)
				StreamCopy.Return (chunk);
		}
	}

	/// <summary>Saves the tags back to <see cref="SourcePath"/> asynchronously.</summary>
	/// <param name="fileSystem">Optional file system abstraction.</param>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>The write result.</returns>
	public Task<FileWriteResult> SaveToFileAsync (
		IFileSystem? fileSystem = null,
		CancellationToken cancellationToken = default)
	{
		// A tag a save renders that is too large for its size field fails the save, never throws (#275).
		try {
			if (PictureSkip.Refuse (this, Id3v2Tag, AviRewrite.Id3PaddingSize) is { } denied)
				return Task.FromResult (denied);
			if (string.IsNullOrEmpty (SourcePath))
				return Task.FromResult (FileWriteResult.Failure ("No source path available. File was not read from disk."));

			return SaveToFileAsync (SourcePath!, fileSystem, cancellationToken);
		} catch (Id3v2TagTooLargeException tooLarge) {
			return Task.FromResult (FileWriteResult.Failure (tooLarge.Message));
		}
	}

	// A successful save describes the file it wrote (SourceLength). It writes no empty ID3v2 tag, so after one over the
	// source the file holds none, and the view goes on as a fresh read's (ViewId3); the tag itself stays attached. After a
	// save elsewhere the object still describes its source, which holds the tag (contract suite round 3).
	// After a read with no source, the source is the file the save wrote over when it held the bytes the object
	// describes (#280).
	// The INFO tag settles as WAV's does (RiffInfoTag.SettleTo, #300): after a save over the source that rewrote the
	// list it holds the character set and bytes a fresh read of the saved file has (written), when anything differs.
	FileWriteResult Saved (FileWriteResult result, string path, IFileSystem? fileSystem, string? source, InfoWrite written)
	{
		var settlesInfo = written.Rewrote && InfoTag.NeedsSettle (written.List, written.After);
		if (result.IsSuccess
			&& (_id3v2Tag is { IsEmpty: true } || _id3Gone || settlesInfo)
			&& SavedOverSource.WroteOver (SourcePath, _sourceFileSystem, source, path, fileSystem ?? _sourceFileSystem)) {
			if (settlesInfo)
				InfoTag.SettleTo (written.List, written.After);
			if (_id3v2Tag is { IsEmpty: true } || _id3Gone) {
				_id3Gone = _id3v2Tag is { IsEmpty: true };
				// The tag kept is now a new one, as a tag assigned to the saved file would be, so its next value is
				// written as that one's (review 3 B1).
				if (_id3Gone)
					_id3v2Tag!.ResetToNew ();
			}
		}

		return Source.Saved (result);
	}

	async Task<FileWriteResult> Saved (Task<FileWriteResult> save, string path, IFileSystem? fileSystem, string? source, InfoWrite written) =>
		Saved (await save.ConfigureAwait (false), path, fileSystem, source, written);

	/// <summary>Releases the tags held by this instance.</summary>
	public void Dispose ()
	{
		if (_disposed)
			return;

		Id3v2Tag = null;
		_disposed = true;
	}
}

/// <summary>
/// The result of reading an AVI file.
/// </summary>
public readonly struct AviFileReadResult : IEquatable<AviFileReadResult>, ISourceRecorder
{
	AviFileReadResult (AviFile? file, string? error)
	{
		File = file;
		Error = error;
	}

	/// <summary>Gets the parsed file, or null when the read failed.</summary>
	public AviFile? File { get; }

	/// <inheritdoc />
	SourceLength? ISourceRecorder.Source => File?.Source;

	/// <summary>Gets the error message when the read failed.</summary>
	public string? Error { get; }

	/// <summary>Gets whether the read succeeded.</summary>
	public bool IsSuccess => File is not null && Error is null;

	/// <summary>Creates a successful result.</summary>
	/// <param name="file">The parsed file.</param>
	/// <returns>The result.</returns>
	public static AviFileReadResult Success (AviFile file) => new (file, null);

	/// <summary>Creates a failed result.</summary>
	/// <param name="error">The error message.</param>
	/// <returns>The result.</returns>
	public static AviFileReadResult Failure (string error) => new (null, error);

	/// <inheritdoc />
	public bool Equals (AviFileReadResult other) => ReferenceEquals (File, other.File) && Error == other.Error;

	/// <inheritdoc />
	public override bool Equals (object? obj) => obj is AviFileReadResult other && Equals (other);

	/// <inheritdoc />
	public override int GetHashCode () => HashCode.Combine (File, Error);

	/// <summary>Determines whether two results are equal.</summary>
	/// <param name="left">The first result.</param>
	/// <param name="right">The second result.</param>
	/// <returns>True when both results hold the same file and error.</returns>
	public static bool operator == (AviFileReadResult left, AviFileReadResult right) => left.Equals (right);

	/// <summary>Determines whether two results differ.</summary>
	/// <param name="left">The first result.</param>
	/// <param name="right">The second result.</param>
	/// <returns>True when the results differ.</returns>
	public static bool operator != (AviFileReadResult left, AviFileReadResult right) => !left.Equals (right);
}
