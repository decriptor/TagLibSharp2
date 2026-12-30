// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Id3.Id3v2.Frames;

namespace TagLibSharp2.Aiff;

/// <summary>
/// Parses AIFF (Audio Interchange File Format) and AIFC files.
/// </summary>
/// <remarks>
/// AIFF file structure:
/// - Bytes 0-3:   "FORM" magic
/// - Bytes 4-7:   File size - 8 (32-bit big-endian)
/// - Bytes 8-11:  Form type ("AIFF" or "AIFC")
/// - Bytes 12+:   Chunks
///
/// Required chunks: COMM (audio properties), SSND (sound data)
/// Optional chunks: ID3, ANNO, COMT, NAME, AUTH, "(c) ", MARK, INST.
/// Native text is read as Mac OS Roman, or as UTF-8 when the whole value is valid
/// UTF-8 with a multibyte sequence. ID3 is not filled from it on read. Comment,
/// Title, Artist, and Copyright prefer a non-empty ID3 value and otherwise use the
/// native text. A COMT entry with marker id 0 is the file comment and ranks above
/// ANNO. Any other marker id is not the file comment.
///
/// ID3 is the only write target. Setting Comment, Title, Artist, Copyright, or
/// Performers, even to the value it already has, writes the ID3 tag and drops that
/// field's native chunks on save, so a reader that only looks at NAME, AUTH, ANNO,
/// or COMT no longer sees the edited field. Native chunks are never rewritten. When
/// a comment edit drops a COMT file comment, notes for other markers are written back
/// in a COMT chunk with their bytes unchanged. Fields that are not edited keep their
/// native chunks.
///
/// Unlike RIFF/WAV, AIFF uses big-endian byte order throughout.
/// </remarks>
public sealed class AiffFile : IMediaFile, IPictureSkippable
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

	bool _disposed;
	IFileSystem? _sourceFileSystem;

	/// <summary>
	/// Size of the FORM header (FORM + size + form type).
	/// </summary>
	public const int HeaderSize = 12;

	/// <summary>
	/// FORM magic bytes.
	/// </summary>
	public static readonly BinaryData FormMagic = BinaryData.FromStringLatin1 ("FORM");

	/// <summary>
	/// AIFF form type.
	/// </summary>
	public static readonly BinaryData AiffType = BinaryData.FromStringLatin1 ("AIFF");

	/// <summary>
	/// AIFC (compressed AIFF) form type.
	/// </summary>
	public static readonly BinaryData AifcType = BinaryData.FromStringLatin1 ("AIFC");

	/// <summary>
	/// Gets whether this file was successfully parsed.
	/// </summary>
	public bool IsValid { get; private set; }

	/// <summary>
	/// Gets the form type ("AIFF" or "AIFC").
	/// </summary>
	public string FormType { get; private set; } = string.Empty;

	/// <summary>
	/// Gets the file size as stored in the FORM header.
	/// </summary>
	public uint FileSize { get; private set; }

	/// <summary>
	/// Gets the audio properties from the COMM chunk.
	/// </summary>
	public AiffAudioProperties? Properties { get; private set; }

	/// <summary>
	/// Gets or sets the ID3v2 tag stored in the ID3 chunk.
	/// </summary>
	/// <remarks>
	/// Native ANNO, COMT, NAME, AUTH, and copyright text is not copied here.
	/// Null when the file has no ID3 chunk. Save writes this tag when it has any frame.
	/// </remarks>
	public Id3v2Tag? Id3v2Tag {
		get => _id3;
		set {
			_id3 = value;
			_id3Gone = false;
		}
	}

	// The ID3 tag the view shows: an emptied tag a save over the source did not write is held for a caller who holds it
	// (review 2 B1) and written again once it holds a value, but the file holds no ID3 chunk, so the view goes on as a
	// fresh read of that file does, its first write creating a tag.
	internal Id3v2Tag? ViewId3 => _id3Gone && _id3 is { IsEmpty: true } ? null : _id3;

	// Whether the source holds no ID3 chunk for the tag held: set by a save over the source that wrote none, cleared by
	// one that wrote it, and by an assignment. A save elsewhere leaves it as it was (contract suite round 3).
	bool _id3Gone;

	/// <summary>
	/// Gets the combined metadata view.
	/// </summary>
	/// <remarks>
	/// Comment, Title, Artist, and Copyright return the ID3 value when that field
	/// is non-empty, otherwise the native chunk. Other fields come from the ID3 tag.
	/// Every set writes the ID3 tag; see the class remarks. The view is cached. Clearing the last field does not make this null.
	/// Assign an <see cref="Id3v2Tag"/> through <see cref="Id3v2Tag"/>; this property
	/// has no setter, so the combined view cannot be downcast and drop the ID3 chunk.
	/// The view is always present, including on a file with no metadata, so
	/// <c>file.Tag.Title</c> can create the ID3 chunk. Reading it does not. A save
	/// writes that chunk only when it is not empty.
	/// </remarks>
	public Tag? Tag {
		get {
			if (_disposed)
				return null;
			return _metadata ??= new AiffTag (this);
		}
	}

	/// <summary>
	/// Gets or sets the comment. An ID3 comment wins when it is non-empty.
	/// </summary>
	public string? Comment {
		get => Prefer (Id3v2Tag?.Comment, NativeComment);
		set => SetComment (value);
	}

	/// <summary>
	/// Gets or sets the title. An ID3 title wins when it is non-empty.
	/// </summary>
	public string? Title {
		get => Prefer (Id3v2Tag?.Title, _name);
		set => SetTitle (value);
	}

	/// <summary>
	/// Gets or sets the artist. An ID3 artist wins when it is non-empty.
	/// </summary>
	public string? Artist {
		get => Prefer (Id3v2Tag?.Artist, _author);
		set => SetArtist (value);
	}

	/// <summary>
	/// Gets or sets the copyright. An ID3 copyright wins when it is non-empty.
	/// </summary>
	public string? Copyright {
		get => Prefer (Id3v2Tag?.Copyright, _copyright);
		set => SetCopyright (value);
	}

	/// <summary>
	/// Gets a value indicating whether this file has embedded pictures.
	/// </summary>
	public bool HasPictures => Id3v2Tag?.HasPictures ?? false;

	/// <summary>
	/// Gets the embedded pictures from the ID3v2 tag.
	/// </summary>
	/// <remarks>
	/// Pictures are only available when an ID3v2 tag is present.
	/// Returns an empty array if no ID3v2 tag exists.
	/// </remarks>
#pragma warning disable CA1819 // Properties should not return arrays - API compatibility
	public IPicture[] Pictures => Id3v2Tag?.Pictures ?? [];
#pragma warning restore CA1819

	/// <summary>
	/// Gets the front cover art from the ID3v2 tag.
	/// </summary>
	/// <remarks>
	/// Returns the first picture with type <see cref="PictureType.FrontCover"/>,
	/// or null if no front cover exists or no ID3v2 tag is present.
	/// </remarks>
	public PictureFrame? CoverArt => Id3v2Tag?.CoverArt;

	/// <summary>
	/// Gets all parsed chunks in order.
	/// </summary>
	public IReadOnlyList<AiffChunk> AllChunks => _chunks;

	/// <summary>
	/// Gets the source file path (not tracked for AIFF files parsed from data).
	/// </summary>
	public string? SourcePath { get; private set; }

	/// <inheritdoc />
	IMediaProperties? IMediaFile.AudioProperties => Properties;

	/// <inheritdoc />
	VideoProperties? IMediaFile.VideoProperties => null;

	/// <inheritdoc />
	ImageProperties? IMediaFile.ImageProperties => null;

	/// <inheritdoc />
	MediaTypes IMediaFile.MediaTypes => Properties is not null ? MediaTypes.Audio : MediaTypes.None;

	/// <inheritdoc />
	public MediaFormat Format => MediaFormat.Aiff;

	// '(', 'c', ')', ' ' — the trailing space is part of the FourCC.
	const string CopyrightChunkId = "(c) ";

	readonly List<AiffChunk> _chunks = [];
	readonly List<SkippedChunk> _skipped = [];

	// The bytes after the FORM ends: not its chunks, but the file's, and a save writes them after the FORM (#197).
	FormTrail? _trail;
	readonly List<MarkerNote> _markers = [];
	readonly List<string> _annotations = [];
	readonly List<string> _markerComments = [];
	Id3v2Tag? _id3;
	AiffTag? _metadata;
	string? _name;
	string? _author;
	string? _copyright;
	NativeCommentKind _commentKind;
	// Set when the field was edited: its native chunks are dropped on save.
	bool _commentEdited;
	bool _nameEdited;
	bool _authorEdited;
	bool _copyrightEdited;
	int _commentChunks;

	enum NativeCommentKind
	{
		None,
		Annotation,
		MarkerComment
	}

	// A COMT note for a marker other than 0. Its text bytes are kept as read, because
	// a note is never edited and its encoding is not known for certain.
	readonly struct MarkerNote
	{
		public MarkerNote (uint timestamp, ushort markerId, byte[] raw)
		{
			Timestamp = timestamp;
			MarkerId = markerId;
			Raw = raw;
		}

		public uint Timestamp { get; }

		public ushort MarkerId { get; }

		public byte[] Raw { get; }
	}

	readonly struct SkippedChunk
	{
		public SkippedChunk (int index, long offset, uint presentBytes)
		{
			Index = index;
			Offset = offset;
			PresentBytes = presentBytes;
		}

		public int Index { get; }

		public long Offset { get; }

		public uint PresentBytes { get; }
	}

	/// <summary>
	/// Releases resources used by this instance.
	/// </summary>
	public void Dispose ()
	{
		if (_disposed)
			return;

		_chunks.Clear ();
		_markers.Clear ();
		_annotations.Clear ();
		_markerComments.Clear ();
		Id3v2Tag = null;
		_metadata = null;
		_name = null;
		_author = null;
		_copyright = null;
		_commentKind = NativeCommentKind.None;
		Properties = null;
		_disposed = true;
	}

	/// <summary>
	/// Gets a chunk by its FourCC, or null if not found.
	/// </summary>
	/// <param name="fourCC">The 4-character chunk identifier.</param>
	/// <returns>The first chunk with the matching FourCC, or null.</returns>
	public AiffChunk? GetChunk (string fourCC)
	{
		foreach (var chunk in _chunks) {
			if (chunk.FourCC == fourCC)
				return chunk;
		}
		return null;
	}

	/// <summary>
	/// Attempts to read an AIFF file from binary data.
	/// </summary>
	/// <param name="data">The file data.</param>
	/// <param name="file">When successful, contains the parsed file.</param>
	/// <returns>True if parsing succeeded; otherwise, false.</returns>
	public static bool TryRead (ReadOnlySpan<byte> data, out AiffFile? file)
	{
		var result = Read (data);
		file = result.File;
		return result.IsSuccess;
	}

	/// <summary>
	/// Attempts to read an AIFF file from binary data.
	/// </summary>
	/// <param name="data">The file data.</param>
	/// <param name="file">When successful, contains the parsed file.</param>
	/// <returns>True if parsing succeeded; otherwise, false.</returns>
	public static bool TryRead (BinaryData data, out AiffFile? file) =>
		TryRead (data.Span, out file);

	/// <summary>
	/// Checks if the data appears to be a valid AIFF file without fully parsing it.
	/// </summary>
	/// <param name="data">The data to check.</param>
	/// <returns>True if the data starts with "FORM" and contains "AIFF" or "AIFC" form type.</returns>
	public static bool IsValidFormat (ReadOnlySpan<byte> data)
	{
		// Need at least 12 bytes: FORM (4) + size (4) + form type (4)
		if (data.Length < 12)
			return false;

		// Check "FORM" magic
		if (data[0] != 'F' || data[1] != 'O' || data[2] != 'R' || data[3] != 'M')
			return false;

		// Check form type at offset 8 - must be "AIFF" or "AIFC"
		var isAiff = data[8] == 'A' && data[9] == 'I' && data[10] == 'F' && data[11] == 'F';
		var isAifc = data[8] == 'A' && data[9] == 'I' && data[10] == 'F' && data[11] == 'C';
		return isAiff || isAifc;
	}

	/// <summary>
	/// Reads an AIFF file from binary data with detailed error information.
	/// </summary>
	/// <param name="data">The file data.</param>
	/// <returns>A result containing the parsed file or error information.</returns>
	public static AiffFileReadResult Read (ReadOnlySpan<byte> data)
	{
		var result = ReadCore (data);
		// A read with no source keeps what identifies the bytes it read, so a path save can tell whether it writes over
		// them (#280).
		if (result.IsSuccess)
			result.File!._described = SourcelessFile.OfAiff (data);
		return result;
	}

	// The file an object read with no source describes; null after a read from a path or a stream that left sound on it.
	SourcelessFile? _described;

	static AiffFileReadResult ReadCore (ReadOnlySpan<byte> data)
	{
		if (data.Length < HeaderSize)
			return AiffFileReadResult.Failure ("Invalid AIFF file: data too short for header");

		// Check FORM magic
		if (data[0] != 'F' || data[1] != 'O' || data[2] != 'R' || data[3] != 'M')
			return AiffFileReadResult.Failure ("Invalid AIFF file: missing magic (expected 'FORM')");

		// Read form type
		var formType = new BinaryData (data.Slice (8, 4).ToArray ()).ToStringLatin1 ();

		// Validate form type
		if (formType != "AIFF" && formType != "AIFC")
			return AiffFileReadResult.Failure ($"Invalid AIFF file: invalid form type (expected 'AIFF' or 'AIFC', got '{formType}')");

		// Use internal parsing from here
		var file = new AiffFile ();
		if (!file.Parse (new BinaryData (data.ToArray ()))) {
			file.Dispose ();
			return AiffFileReadResult.Failure ("Invalid AIFF file: failed to parse file structure");
		}

		return AiffFileReadResult.Success (file);
	}

	/// <summary>
	/// Reads an AIFF file from a stream. SSND sample bytes stay in the file.
	/// A path save copies those bytes from the source path when it is set.
	/// </summary>
	internal static AiffFileReadResult Read (Stream stream, string? sourcePath, IFileSystem? fileSystem) =>
		Read (stream, sourcePath, fileSystem, default);

	internal static AiffFileReadResult Read (Stream stream, string? sourcePath, IFileSystem? fileSystem, MediaReadOptions options)
	{
		if (!stream.CanSeek)
			return Read (new MemoryStream (StreamBytes.ReadToEnd (stream), writable: false), sourcePath, fileSystem, options);

		if (stream.Position != 0)
			stream.Position = 0;

		var header = StreamBytes.ReadAtMost (stream, HeaderSize);
		if (header.Length < HeaderSize || header[0] != (byte)'F' || header[1] != (byte)'O' || header[2] != (byte)'R' || header[3] != (byte)'M')
			return AiffFileReadResult.Failure ("Invalid AIFF file: missing magic (expected 'FORM')");

		AiffFile? file = new () {
			FileSize = ReadUInt32BE (header, 4),
			FormType = FourCC (header, 8)
		};
		if (file.FormType != "AIFF" && file.FormType != "AIFC") {
			var form = file.FormType;
			file.Dispose ();
			return AiffFileReadResult.Failure ($"Invalid AIFF file: invalid form type (expected 'AIFF' or 'AIFC', got '{form}')");
		}

		file.IsValid = true;
		var limit = ChunkExtent.FormEnd (file.FileSize, stream.Length);

		while (stream.Position + 8 <= limit) {
			var chunkHeader = StreamBytes.ReadAtMost (stream, 8);
			if (chunkHeader.Length < 8)
				break;

			var id = FourCC (chunkHeader, 0);
			var size = ReadUInt32BE (chunkHeader, 4);
			var dataPos = stream.Position;
			var present = (uint)ChunkExtent.PresentBytes (size, dataPos, limit);
			var pad = (size & 1) == 1 && present == size ? 1 : 0;
			// Sound is reloaded on save. Other chunks are copied, but only the bytes present, as the span walk keeps
			// them (#197); only bytes present past int.MaxValue, which no copy holds, stay in the file like sound.
			// Every byte left in the file is recorded, whatever its size: a save copies it from the source, and a
			// chunk with bytes left unrecorded would be written empty (review 4's big.aif lost its sound).
			if (id == "SSND" || present > int.MaxValue) {
				if (present > 0)
					file._skipped.Add (new SkippedChunk (file._chunks.Count, dataPos, present));
				file._chunks.Add (AiffChunk.WithDeclaredSize (id, size, BinaryData.Empty));
				var skip = (long)present + pad;
				var room = stream.Length - stream.Position;
				if (skip > room)
					skip = room < 0 ? 0 : room;
				stream.Position += skip;
				if (present < size)
					break;
				continue;
			}

			byte[] data;
			if (options.SkipPictures && (id is "ID3 " or "ID3")) {
				var bodyEnd = stream.Position + present;
				var stripped = Id3v2Tag.CopyWithoutPictures (stream, bodyEnd);
				data = stripped.Bytes;
				file._tagPicturesDropped |= stripped.DroppedPictures;
				if (stream.Position < bodyEnd)
					PictureSkip.Discard (stream, bodyEnd - stream.Position);
			} else {
				data = StreamBytes.ReadAtMost (stream, (int)present);
			}

			if (pad == 1 && stream.Position < limit)
				StreamBytes.ReadAtMost (stream, 1);
			var chunk = present == size
				? new AiffChunk (id, new BinaryData (data))
				: AiffChunk.WithDeclaredSize (id, size, new BinaryData (data));
			file._chunks.Add (chunk);
			file.ProcessChunk (chunk);
			if (present < size)
				break;
		}

		var trailStart = limit;
		if (!file.HasId3Chunk && TrailingTagChunk.TryRead (stream, limit, stream.Length, bigEndian: true, Id3ChunkIds, options.SkipPictures, out var tag)) {
			file.AddChunk (new AiffChunk ("ID3 ", new BinaryData (tag.Body)));
			file._tagPicturesDropped |= tag.DroppedPictures;
			trailStart += tag.Taken;
		}

		var superseded = file.HasId3Chunk ? TrailingTagChunk.Superseded (stream, trailStart, stream.Length, bigEndian: true, Id3ChunkIds) : 0;
		file._trail = FormTrail.InSource (trailStart, stream.Length, superseded);
		file.FinishNative ();
		file.SourcePath = sourcePath;
		file._sourceFileSystem = fileSystem;
		// With no path and nothing left on disk (no sound, as AIFF allows with no sample frames, and no bytes after the
		// form), the object holds the whole file, so it keeps what identifies those bytes, as a read from the bytes does
		// (#280), and as WavFile does. Bytes after the form stay on disk, and a save over the file refuses them, so they
		// are not read for it. A skip read refuses a save, and must keep no copy of the cover, so it does not.
		if (sourcePath is null && file._skipped.Count == 0 && file._trail is null && !options.SkipPictures) {
			stream.Position = 0;
			file._described = SourcelessFile.OfAiff (StreamBytes.ReadToEnd (stream));
		}

		if (options.SkipPictures)
			file.MarkPicturesSkipped ();
		var parsed = file;
		file = null;
		return AiffFileReadResult.Success (parsed);
	}

	static uint ReadUInt32BE (byte[] data, int offset) =>
		((uint)data[offset] << 24) | ((uint)data[offset + 1] << 16) | ((uint)data[offset + 2] << 8) | data[offset + 3];

	static string FourCC (byte[] data, int offset) =>
		new ([(char)data[offset], (char)data[offset + 1], (char)data[offset + 2], (char)data[offset + 3]]);

	/// <summary>
	/// Reads an AIFF file from a file path.
	/// </summary>
	/// <param name="path">The file path.</param>
	/// <param name="fileSystem">Optional file system abstraction.</param>
	/// <returns>A result containing the parsed file or error information.</returns>
	public static AiffFileReadResult ReadFromFile (string path, IFileSystem? fileSystem = null)
	{
		var fs = fileSystem ?? DefaultFileSystem.Instance;
		var readResult = FileHelper.SafeReadAllBytes (path, fs);
		if (!readResult.IsSuccess)
			return AiffFileReadResult.Failure (readResult.Error!);

		var result = ReadCore (readResult.Data!.Value.Span);
		if (result.IsSuccess) {
			result.File!.SourcePath = path;
			result.File._sourceFileSystem = fs;
		}
		return result;
	}

	/// <summary>
	/// Reads an AIFF file from a file path asynchronously.
	/// </summary>
	/// <param name="path">The file path.</param>
	/// <param name="fileSystem">Optional file system abstraction.</param>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>A result containing the parsed file or error information.</returns>
	public static async Task<AiffFileReadResult> ReadFromFileAsync (
		string path,
		IFileSystem? fileSystem = null,
		CancellationToken cancellationToken = default)
	{
		var fs = fileSystem ?? DefaultFileSystem.Instance;
		var readResult = await FileHelper.SafeReadAllBytesAsync (path, fs, cancellationToken)
			.ConfigureAwait (false);

		if (!readResult.IsSuccess)
			return AiffFileReadResult.Failure (readResult.Error!);

		var result = ReadCore (readResult.Data!.Value.Span);
		if (result.IsSuccess) {
			result.File!.SourcePath = path;
			result.File._sourceFileSystem = fs;
		}
		return result;
	}

	bool Parse (BinaryData data)
	{
		if (data.Length < HeaderSize)
			return false;

		var span = data.Span;

		// Check FORM magic
		if (span[0] != 'F' || span[1] != 'O' || span[2] != 'R' || span[3] != 'M')
			return false;

		// Read file size (big-endian)
		FileSize = (uint)(
			(span[4] << 24) |
			(span[5] << 16) |
			(span[6] << 8) |
			span[7]);

		// Read form type
		FormType = data.Slice (8, 4).ToStringLatin1 ();

		// Validate form type
		if (FormType != "AIFF" && FormType != "AIFC")
			return false;

		IsValid = true;

		// Parse chunks up to the FORM's end, each with its bytes present (#197), as the stream walk does. TotalSize is a
		// long so a size near int.MaxValue does not walk backward.
		var limit = ChunkExtent.FormEnd (FileSize, data.Length);
		long offset = HeaderSize;
		while (offset + AiffChunk.HeaderSize <= limit) {
			if (!AiffChunk.TryParse (data, (int)offset, (int)limit, out var chunk))
				break;

			// A chunk cut at the FORM's end declares more than it holds, so the next offset is past the end.
			_chunks.Add (chunk!);
			ProcessChunk (chunk!);
			offset += chunk!.TotalSize;
		}

		var trailStart = limit;
		if (!HasId3Chunk && TrailingTagChunk.TryRead (data.Span.Slice ((int)limit), bigEndian: true, Id3ChunkIds, out var tag)) {
			AddChunk (new AiffChunk ("ID3 ", new BinaryData (tag.Body)));
			trailStart += tag.Taken;
		}

		var superseded = HasId3Chunk ? TrailingTagChunk.Superseded (data.Span.Slice ((int)trailStart), bigEndian: true, Id3ChunkIds) : 0;
		_trail = FormTrail.Of (data.Memory, trailStart, superseded);
		FinishNative ();
		return true;
	}

	void ProcessChunk (AiffChunk chunk)
	{
		switch (chunk.FourCC) {
			case "COMM":
				ParseCommChunk (chunk);
				break;
			case "ID3 ":
			case "ID3":
				ParseId3Chunk (chunk);
				break;
			case "ANNO":
				// A file may carry more than one annotation. Keep each of them.
				AddText (_annotations, MacRoman.Decode (chunk.Data.Span));
				break;
			case "COMT":
				_commentChunks++;
				ReadComments (chunk.Data);
				break;
			case "NAME":
				_name ??= MacRoman.Decode (chunk.Data.Span);
				break;
			case "AUTH":
				_author ??= MacRoman.Decode (chunk.Data.Span);
				break;
			case CopyrightChunkId:
				_copyright ??= MacRoman.Decode (chunk.Data.Span);
				break;
		}
	}

	// Marker id 0 is the file comment and ranks above ANNO. Other marker ids stay out of Comment.
	void FinishNative ()
	{
		if (_keptId3Chunk is { } kept && Id3v2Tag.Read (kept.Data.Span, new InflateBudget ()) is { IsSuccess: true } decoded)
			Id3v2Tag = decoded.Tag;
		_keptId3Chunk = null;

		if (_markerComments.Count > 0)
			_commentKind = NativeCommentKind.MarkerComment;
		else if (_annotations.Count > 0)
			_commentKind = NativeCommentKind.Annotation;
		else
			_commentKind = NativeCommentKind.None;

		if (_id3 is not null || HasNativeFields)
			_metadata ??= new AiffTag (this);
	}

	internal bool HasNativeFields =>
		_annotations.Count > 0
		|| _markerComments.Count > 0
		|| _name is not null
		|| _author is not null
		|| _copyright is not null;

	string? NativeComment => _commentKind switch {
		NativeCommentKind.MarkerComment => Join (_markerComments),
		NativeCommentKind.Annotation => Join (_annotations),
		_ => null
	};

	static string? Prefer (string? primary, string? fallback) =>
		string.IsNullOrEmpty (primary) ? fallback : primary;

	void SetComment (string? value)
	{
		// ID3 can hold a comment, including one longer than a COMT text field.
		_commentEdited = true;
		_annotations.Clear ();
		_markerComments.Clear ();
		_commentKind = NativeCommentKind.None;
		if (string.IsNullOrEmpty (value)) {
			if (Id3v2Tag is not null)
				Id3v2Tag.Comment = null;
			return;
		}

		EnsureId3 ().Comment = value;
	}

	void SetTitle (string? value) =>
		SetId3Field (value, ref _nameEdited, ref _name, static (tag, text) => tag.Title = text);

	void SetArtist (string? value) =>
		SetId3Field (value, ref _authorEdited, ref _author, static (tag, text) => tag.Artist = text);

	void SetCopyright (string? value) =>
		SetId3Field (value, ref _copyrightEdited, ref _copyright, static (tag, text) => tag.Copyright = text);

	void SetId3Field (string? value, ref bool edited, ref string? native, Action<Id3v2Tag, string?> write)
	{
		edited = true;
		native = null;
		if (string.IsNullOrEmpty (value)) {
			if (Id3v2Tag is not null)
				write (Id3v2Tag, null);
			return;
		}

		write (EnsureId3 (), value);
	}

	internal void SetPerformers (string[]? value)
	{
		if (!HasText (value)) {
			SetArtist (null);
			return;
		}

		// Same TPE1 frame as Artist. Drop AUTH so an empty performers list cannot
		// leave the old author behind, and a new list cannot shadow it.
		_authorEdited = true;
		_author = null;
		EnsureId3 ().Performers = value!;
	}

	static bool HasText (string[]? value)
	{
		if (value is null)
			return false;
		for (var i = 0; i < value.Length; i++) {
			if (!string.IsNullOrEmpty (value[i]))
				return true;
		}

		return false;
	}

	internal Id3v2Tag EnsureId3 ()
	{
		Id3Creation.BeforeWrite (() => [ViewId3]);
		return Id3v2Tag!;
	}

	/// <summary>The ID3 tag the view creates on a first write, and drops while it stays empty.</summary>
	internal TagCreation Id3Creation => _id3Creation ??= new TagCreation (() => TakeGoneId3 () ?? new Id3v2Tag (), StoreCreatedId3);

	// The ID3 tag a view write creates on a file that holds none: the hidden tag the object kept, when there is one, so a
	// caller who holds it still holds the file's tag (review 3 B1). A save over the source already made it a new tag
	// (ResetToNew), so it is what a fresh read's view creates.
	Id3v2Tag? TakeGoneId3 ()
	{
		if (!_id3Gone || _id3 is not { IsEmpty: true } kept)
			return null;
		kept.ResetToNew ();
		return kept;
	}

	// A view write that leaves the tag it created empty removes it (TagCreation); the hidden tag the object kept is hidden
	// again instead, as the file still holds no ID3 chunk.
	void StoreCreatedId3 (Tag? tag)
	{
		if (tag is null && _id3 is { IsEmpty: true } && _id3Reused) {
			_id3Gone = true;
			return;
		}

		_id3Reused = tag is not null && ReferenceEquals (tag, _id3) && _id3Gone;
		Id3v2Tag = (Id3v2Tag?)tag;
	}

	bool _id3Reused;

	TagCreation? _id3Creation;

	internal void ClearMappedFields ()
	{
		SetComment (null);
		SetTitle (null);
		SetArtist (null);
		SetCopyright (null);
		Id3v2Tag?.Clear ();
	}

	static void AddText (List<string> parts, string? text)
	{
		if (!string.IsNullOrEmpty (text))
			parts.Add (text!);
	}

	static string? Join (List<string> parts) =>
		parts.Count == 0 ? null : string.Join ("\n", parts);

	void ReadComments (BinaryData data)
	{
		if (data.Length < 2)
			return;

		var count = data.ToUInt16BE ();
		var offset = 2;
		for (var i = 0; i < count; i++) {
			if (data.Length - offset < 8)
				break;

			var timestamp = data.ToUInt32BE (offset);
			var marker = data.ToUInt16BE (offset + 4);
			var textLength = data.ToUInt16BE (offset + 6);
			offset += 8;
			if (data.Length - offset < textLength)
				break;

			string? text = null;
			byte[] raw = [];
			if (textLength > 0) {
				raw = data.Slice (offset, textLength).ToArray ();
				text = MacRoman.Decode (raw);
			}

			offset += textLength;
			// Odd-length text is padded inside ckSize. The pad is not part of the text.
			if ((textLength & 1) == 1 && offset < data.Length)
				offset++;

			// A note for another marker is kept even with no text, so a rewrite keeps it.
			if (marker != 0)
				_markers.Add (new MarkerNote (timestamp, marker, raw));
			else if (!string.IsNullOrEmpty (text))
				_markerComments.Add (text!);
		}
	}

	void ParseCommChunk (AiffChunk chunk)
	{
		// Only AIFF-C has the compression fields (AIFF 1.3 §"Common Chunk" ends at the sample rate): in an AIFF form,
		// whatever follows is not a compression type, and does not change how the frames are counted.
		var comm = FormType == "AIFF" && chunk.Data.Length > AiffAudioProperties.MinCommSize
			? chunk.Data.Slice (0, AiffAudioProperties.MinCommSize)
			: chunk.Data;
		if (AiffAudioProperties.TryParse (comm, out var props))
			Properties = props;
	}

	// The ID3 chunk a read keeps: the last that reads. Each chunk is read first without inflating anything, and the one
	// kept is read again with the read's budget when the read finishes (FinishNative), so chunks it supersedes cannot
	// spend that budget first (#275).
	AiffChunk? _keptId3Chunk;

	void ParseId3Chunk (AiffChunk chunk)
	{
		// The ID3 chunk contains a complete ID3v2 tag. Native text is not copied into it.
		var result = Id3v2Tag.Read (chunk.Data.Span, InflateBudget.None);
		if (result.IsSuccess) {
			Id3v2Tag = result.Tag;
			_keptId3Chunk = chunk;
		}
	}

	/// <summary>
	/// Renders the AIFF file to binary data.
	/// </summary>
	/// <returns>The complete AIFF file as binary data.</returns>
	/// <exception cref="InvalidOperationException">
	/// Thrown if the file is not valid, or if its sound data was read from a stream (including
	/// <see cref="MediaFile.ReadFromData(ReadOnlyMemory{byte}, MediaReadOptions, string?)"/> with
	/// <see cref="MediaReadOptions.SkipPictures"/>) and was not kept.
	/// </exception>
	public BinaryData Render ()
	{
		if (!IsValid)
			throw new InvalidOperationException ("Cannot render invalid AIFF file");

		if (!TryLoadSkipped (null, out var skipped))
			throw new InvalidOperationException (skipped);

		var output = new List<AiffChunk> (_chunks.Count + 4);
		foreach (var chunk in _chunks) {
			if (IsId3Chunk (chunk.FourCC) || OmitNativeChunk (chunk.FourCC))
				continue;
			output.Add (chunk);
		}

		AppendMarkerNotes (output);
		if (Id3v2Tag is not null && !Id3v2Tag.IsEmpty) {
			var id3Data = Id3v2Tag.Render ();
			if (id3Data.Length > 0)
				output.Add (new AiffChunk ("ID3 ", id3Data));
		}

		// RenderedSize is a long file length, not a wrapped int, and the bytes each chunk holds, never a declared size.
		long chunksSize = 0;
		foreach (var chunk in output)
			chunksSize += chunk.RenderedSize;

		var trail = _trail?.For (TagRewritten);
		var trailLength = trail?.Length ?? 0;
		if (chunksSize + trailLength > int.MaxValue - HeaderSize)
			throw new InvalidOperationException ("Cannot render an AIFF file larger than supported memory.");

		var contentSize = 4 + chunksSize;
		var totalSize = (int)(HeaderSize + chunksSize + trailLength);

		using var builder = new BinaryDataBuilder (totalSize);
		builder.AddStringLatin1 ("FORM");
		builder.AddUInt32BE ((uint)contentSize);
		builder.AddStringLatin1 (FormType);
		foreach (var chunk in output)
			builder.Add (chunk.Render ());
		if (trail is not null)
			builder.Add (trail.Bytes);

		return builder.ToBinaryData ();
	}

	static bool IsId3Chunk (string fourCC) => fourCC is "ID3 " or "ID3";

	// The identifiers of an ID3 chunk, which a tag chunk after the FORM may have in either case (TrailingTagChunk).
	static readonly string[] Id3ChunkIds = ["ID3 ", "ID3"];

	// Whether a SkipPictures read left a picture out of the tag (TagRewritten).
	bool _tagPicturesDropped;

	/// <summary>
	/// Whether a save writes the ID3 chunk other than as the read found it, so the tag chunks after the FORM that it
	/// supersedes are dropped (<see cref="FormTrail.For(Func{bool})"/>, #197): the tag it writes, rendered, against the
	/// tag the ID3 chunks read (the last that reads, as <see cref="ParseId3Chunk"/> takes it), rendered, or a tag written
	/// or removed where there was none or one. A SkipPictures read that left a picture out of the tag writes what a full
	/// read cleared of its pictures writes, which is not the tag read.
	/// </summary>
	bool TagRewritten ()
	{
		if (_tagPicturesDropped)
			return true;

		// The last ID3 chunk that reads, found without inflating anything, then read with the save's budget (#275).
		AiffChunk? kept = null;
		foreach (var chunk in _chunks) {
			if (IsId3Chunk (chunk.FourCC) && Id3v2Tag.Read (chunk.Data.Span, InflateBudget.None).IsSuccess)
				kept = chunk;
		}
		var readTag = kept is null ? null : Id3v2Tag.Read (kept.Data.Span, new InflateBudget ()).Tag;

		byte[]? read = null;
		if (readTag is { IsEmpty: false }) {
			// A tag as read that cannot render, too large for its size field, is a changed one (#275).
			if (readTag.TryRender () is not { } rendered)
				return true;
			read = rendered.ToArray ();
		}
		byte[]? written = Id3v2Tag is { IsEmpty: false } tag ? tag.Render ().ToArray () : null;
		return read is null ? written is not null : written is null || !read.AsSpan ().SequenceEqual (written);
	}

	bool HasId3Chunk => _chunks.Exists (chunk => IsId3Chunk (chunk.FourCC));

	// A tag chunk after the FORM's end is read as one of its chunks (#197), so a save writes the tag in the FORM.
	void AddChunk (AiffChunk chunk)
	{
		_chunks.Add (chunk);
		ProcessChunk (chunk);
	}

	bool OmitNativeChunk (string fourCC)
	{
		if (fourCC is "ANNO" or "COMT")
			return _commentEdited;
		if (fourCC == "NAME")
			return _nameEdited;
		if (fourCC == "AUTH")
			return _authorEdited;
		if (fourCC == CopyrightChunkId)
			return _copyrightEdited;
		return false;
	}

	// An edited comment drops every COMT chunk. Notes for other markers were not
	// edited, so they go back in one COMT chunk. AIFF 1.3, Comments Chunk (AIFF-C
	// section 7.0): "No more than one Comments Chunk may appear in a single FORM AIFF."
	// numComments is 16 bits, so n > 65,535 notes can only come from an input that
	// already had several COMT chunks. Notes are spread evenly over
	// k = min (ceil (n / 65,534), input COMT chunks) chunks: never more chunks than
	// the input had, and no chunk holds 65,535 notes unless n > 65,534 x input chunks.
	// MediaInfo 26.10 hangs on a count of exactly 65,535.
	void AppendMarkerNotes (List<AiffChunk> output)
	{
		if (!_commentEdited || _markers.Count == 0)
			return;
		const int PerChunk = ushort.MaxValue - 1;
		var chunks = Math.Min ((_markers.Count + PerChunk - 1) / PerChunk, Math.Max (1, _commentChunks));
		var start = 0;
		for (var i = 0; i < chunks; i++) {
			var count = (_markers.Count - start) / (chunks - i);
			output.Add (new AiffChunk ("COMT", RenderComments (_markers, start, count)));
			start += count;
		}
	}

	static BinaryData RenderComments (List<MarkerNote> notes, int start, int count)
	{
		using var body = new BinaryDataBuilder ();
		body.AddUInt16BE ((ushort)count);
		for (var i = start; i < start + count; i++) {
			var note = notes[i];
			body.AddUInt32BE (note.Timestamp);
			body.AddUInt16BE (note.MarkerId);
			// Raw came from a 16-bit count, so it always fits.
			body.AddUInt16BE ((ushort)note.Raw.Length);
			body.Add (note.Raw);
			// Odd-length text is padded inside ckSize. The pad is not part of the text.
			if ((note.Raw.Length & 1) == 1)
				body.Add (0);
		}

		return body.ToBinaryData ();
	}

	/// <summary>
	/// Saves the AIFF file to the specified path.
	/// </summary>
	/// <param name="path">The file path.</param>
	/// <param name="fileSystem">Optional file system abstraction.</param>
	/// <returns>The write result.</returns>
	public FileWriteResult SaveToFile (string path, IFileSystem? fileSystem = null)
	{
		// A tag a save renders that is too large for its size field fails the save, never throws (#275).
		try {
			if (PictureSkip.Refuse (this, Id3v2Tag) is { } denied)
				return denied;
			if (SaveRefusal () is { } refused)
				return refused;
			if (_skipped.Count == 0)
				return SettleEmptyId3 (SaveLoaded (path, fileSystem, out var source), path, fileSystem, source);

			return SettleEmptyId3 (SaveFromSource (path, fileSystem, default), path, fileSystem, SourcePath);
		} catch (Id3v2TagTooLargeException tooLarge) {
			return FileWriteResult.Failure (tooLarge.Message);
		}
	}

	// A save writes no empty ID3 chunk. After a successful one over the source the file holds none, and the view goes on
	// as a fresh read's (ViewId3); the tag itself stays attached. After a save elsewhere the object still describes its
	// source, which holds the chunk (#235, review 1; contract suite round 3).
	// After a read with no source, the source is the file the save wrote over when it held the bytes the object
	// describes (#280).
	FileWriteResult SettleEmptyId3 (FileWriteResult result, string path, IFileSystem? fileSystem, string? source)
	{
		if (result.IsSuccess && (_id3 is { IsEmpty: true } || _id3Gone || _id3Creation?.Holds (_id3) == true)
			&& SavedOverSource.WroteOver (SourcePath, _sourceFileSystem, source, path, fileSystem ?? _sourceFileSystem)) {
			_id3Gone = _id3 is { IsEmpty: true };
			// The tag kept is now the one a view creates on that file, so its next value is written as a fresh read's
			// would be (review 3 B1).
			if (_id3Gone)
				_id3!.ResetToNew ();
			_id3Creation?.Written ();
		}

		return result;
	}

	async Task<FileWriteResult> SettleEmptyId3 (Task<FileWriteResult> save, string path, IFileSystem? fileSystem, string? source) =>
		SettleEmptyId3 (await save.ConfigureAwait (false), path, fileSystem, source);

	FileWriteResult SaveLoaded (string path, IFileSystem? fileSystem, out string? source)
	{
		source = null;
		var fs = fileSystem ?? _sourceFileSystem;
		if (!TryLoadSkipped (fs, out var skipped))
			return FileWriteResult.Failure (skipped!);

		if (InMemoryTooLarge () is { } tooLarge)
			return tooLarge;
		var data = Render ();
		source = SavedOverSource.SourceFor (SourcePath, path, fs, _described);
		return Describe (AtomicFileWriter.Write (path, data.Span, fs), source, data);
	}

	// A save over the file an object read with no source describes leaves it describing the bytes it wrote (#280).
	FileWriteResult Describe (FileWriteResult result, string? source, BinaryData written)
	{
		if (result.IsSuccess && SourcePath is null && source is not null)
			_described?.Describe (written.Span);
		return result;
	}

	async Task<FileWriteResult> DescribeAsync (Task<FileWriteResult> save, string? source, BinaryData written) =>
		Describe (await save.ConfigureAwait (false), source, written);

	// Render throws for an invalid file; a save returns a failure and writes nothing (#196). A file with no valid COMM
	// chunk, which every AIFF file needs (AIFF 1.3, "Common Chunk"), is refused too: such a file reads as one when its
	// FORM ends before COMM (review 4's aif-form-0.aif), and its save wrote the FORM header alone.
	FileWriteResult? SaveRefusal ()
	{
		if (!IsValid)
			return FileWriteResult.Failure ("Cannot save an invalid AIFF file.");
		if (Properties is null)
			return FileWriteResult.Failure ("Cannot save an AIFF file that has no valid COMM chunk.");
		return null;
	}

	FileWriteResult? InMemoryTooLarge ()
	{
		long chunksSize = 0;
		foreach (var chunk in PlanChunks ())
			chunksSize += chunk.RenderedSize;
		return chunksSize > int.MaxValue - HeaderSize
			? FileWriteResult.Failure ("Cannot save an AIFF file larger than supported memory.")
			: null;
	}

	bool TryLoadSkipped (IFileSystem? fileSystem, out string? error)
	{
		error = null;
		if (_skipped.Count == 0 && _trail is null or { Held: true })
			return true;

		foreach (var chunk in _skipped) {
			if (chunk.PresentBytes > int.MaxValue) {
				error = "Cannot save an AIFF file whose sound data does not fit in memory.";
				return false;
			}
		}

		if (SourcePath is not { Length: > 0 } path) {
			error = _skipped.Count > 0
				? "Cannot save an AIFF file whose sound data was not loaded."
				: "Cannot save an AIFF file whose bytes after its FORM were not loaded.";
			return false;
		}

		var fs = fileSystem ?? _sourceFileSystem ?? DefaultFileSystem.Instance;
		using var stream = fs.OpenRead (path);
		var length = stream.Length;
		foreach (var chunk in _skipped) {
			if (length < chunk.Offset + chunk.PresentBytes) {
				error = "Cannot save an AIFF file whose sound data is no longer in the source file.";
				return false;
			}
		}

		if (_trail is { } trail && !trail.TryLoad (stream, length)) {
			error = TrailMissing;
			return false;
		}

		foreach (var chunk in _skipped) {
			stream.Position = chunk.Offset;
			var samples = StreamBytes.ReadAtMost (stream, (int)chunk.PresentBytes);
			var existing = _chunks[chunk.Index];
			_chunks[chunk.Index] = AiffChunk.WithDeclaredSize (existing.FourCC, existing.Size, new BinaryData (samples));
		}

		_skipped.Clear ();
		return true;
	}

	const string TrailMissing = "Cannot save an AIFF file whose bytes after its FORM are no longer in the source file.";

	/// <summary>
	/// Saves the AIFF file to the specified path asynchronously.
	/// </summary>
	/// <param name="path">The file path.</param>
	/// <param name="fileSystem">Optional file system abstraction.</param>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>The write result.</returns>
	public Task<FileWriteResult> SaveToFileAsync (
		string path,
		IFileSystem? fileSystem = null,
		CancellationToken cancellationToken = default)
	{
		// A tag a save renders that is too large for its size field fails the save, never throws (#275).
		try {
			if (PictureSkip.Refuse (this, Id3v2Tag) is { } denied)
				return Task.FromResult (denied);
			if (SaveRefusal () is { } refused)
				return Task.FromResult (refused);
			if (_skipped.Count == 0)
				return SettleEmptyId3 (SaveLoadedAsync (path, fileSystem, cancellationToken, out var source), path, fileSystem, source);

			// "Was not loaded" and a short source are decided before the token, matching the sync save.
			return Task.FromResult (SettleEmptyId3 (SaveFromSource (path, fileSystem, cancellationToken), path, fileSystem, SourcePath));
		} catch (Id3v2TagTooLargeException tooLarge) {
			return Task.FromResult (FileWriteResult.Failure (tooLarge.Message));
		}
	}

	Task<FileWriteResult> SaveLoadedAsync (string path, IFileSystem? fileSystem, CancellationToken cancellationToken, out string? source)
	{
		source = null;
		var fs = fileSystem ?? _sourceFileSystem;
		if (!TryLoadSkipped (fs, out var skipped))
			return Task.FromResult (FileWriteResult.Failure (skipped!));

		if (InMemoryTooLarge () is { } tooLarge)
			return Task.FromResult (tooLarge);
		var data = Render ();
		source = SavedOverSource.SourceFor (SourcePath, path, fs, _described);
		return DescribeAsync (AtomicFileWriter.WriteAsync (path, data.Memory, fs, cancellationToken), source, data);
	}

	/// <summary>
	/// Writes the same bytes as <see cref="Render"/> without loading skipped sound data.
	/// The file system argument is both the read source and the write target, as <see cref="TryLoadSkipped"/> used it.
	/// </summary>
	FileWriteResult SaveFromSource (string path, IFileSystem? fileSystem, CancellationToken cancellationToken)
	{
		// A chunk of any size is copied from the source in pieces; only the FORM's 32-bit size bounds the file.
		if (SourcePath is not { Length: > 0 } sourcePath)
			return FileWriteResult.Failure ("Cannot save an AIFF file whose sound data was not loaded.");

		var fs = fileSystem ?? _sourceFileSystem;
		var readFs = fs ?? DefaultFileSystem.Instance;
		OpenedFile? source = null;
		byte[]? buffer = null;
		try {
			if (!TryOpenForSave (readFs, sourcePath, out source, out var openError))
				return openError;

			var open = source!;
			if (!SoundStillPresent (open))
				return FileWriteResult.Failure ("Cannot save an AIFF file whose sound data is no longer in the source file.");

			// Each chunk is written with the bytes it holds: its own, or the sound present in the source (#197). The
			// FORM size is 32 bits; a streamed save needs no more memory than one chunk.
			var output = PlanChunks ();
			long chunksSize = 0;
			foreach (var chunk in output)
				chunksSize += FindSkipped (chunk) is var skipped and >= 0
					? AiffChunk.HeaderSize + (long)_skipped[skipped].PresentBytes + (_skipped[skipped].PresentBytes & 1)
					: chunk.RenderedSize;

			if (4 + chunksSize > uint.MaxValue)
				return FileWriteResult.Failure ("Cannot save an AIFF file larger than its 32-bit FORM size.");

			if (cancellationToken.IsCancellationRequested)
				return FileWriteResult.Failure ("Operation was cancelled");

			var rented = StreamCopy.Rent ();
			buffer = rented;
			var layout = new ChunkLayout ();
			var trail = _trail?.For (TagRewritten);
			var result = AtomicFileWriter.WriteStream (path, fs, outputStream => {
				try {
					WritePlanned (outputStream, open.Stream, output, chunksSize, rented, layout);
					trail?.Write (outputStream, open.Stream, open.Length, rented);
					layout.Trail (trail?.Length ?? 0);
				} finally {
					open.Dispose ();
				}
			});
			// A save over the source moved the sound when a chunk ahead of it changed size: the next save copies it
			// from where this one wrote it.
			if (result.IsSuccess && layout.Holds (SourcePath, readFs)) {
				foreach (var (index, offset) in layout.Copied)
					_skipped[index] = new SkippedChunk (_skipped[index].Index, offset, _skipped[index].PresentBytes);

				// The superseded tag chunks this save dropped are no longer in the source, so the next save copies the
				// bytes that were after them.
				_trail = trail;
			}

			return result;
		} finally {
			if (buffer is not null)
				StreamCopy.Return (buffer);
			source?.Dispose ();
		}
	}

	/// <summary>
	/// Opens <paramref name="path"/> for a streaming save. A missing, unreadable,
	/// or non-seekable source is a failure result, with no re-read prefix.
	/// </summary>
	static bool TryOpenForSave (IFileSystem fileSystem, string path, out OpenedFile? source, out FileWriteResult error)
	{
		source = null;
		if (!fileSystem.FileExists (path)) {
			error = FileWriteResult.Failure ($"File not found: {path}");
			return false;
		}

		Stream? stream = null;
		try {
			stream = fileSystem.OpenRead (path);
			if (!stream.CanSeek) {
				error = FileWriteResult.Failure ("source is not seekable");
				return false;
			}

			var length = stream.Length;
			source = new OpenedFile (stream, length, fileSystem);
			stream = null;
			error = default;
			return true;
		} catch (FileNotFoundException) {
			error = FileWriteResult.Failure ($"File not found: {path}");
			return false;
		} catch (IOException ex) {
			error = FileWriteResult.Failure ($"Failed to read file: {ex.Message}");
			return false;
		} catch (UnauthorizedAccessException ex) {
			error = FileWriteResult.Failure ($"Access denied: {ex.Message}");
			return false;
		} finally {
			stream?.Dispose ();
		}
	}

	bool SoundStillPresent (OpenedFile source)
	{
		var length = source.Length;
		foreach (var chunk in _skipped) {
			if (chunk.Offset < 0 || chunk.Offset > length || length - chunk.Offset < chunk.PresentBytes)
				return false;
		}

		return true;
	}

	/// <summary>
	/// Same chunk list <see cref="Render"/> builds after skipped sound would have been loaded.
	/// </summary>
	List<AiffChunk> PlanChunks ()
	{
		var output = new List<AiffChunk> (_chunks.Count + 4);
		foreach (var chunk in _chunks) {
			if (IsId3Chunk (chunk.FourCC) || OmitNativeChunk (chunk.FourCC))
				continue;
			output.Add (chunk);
		}

		AppendMarkerNotes (output);
		if (Id3v2Tag is not null && !Id3v2Tag.IsEmpty) {
			var id3Data = Id3v2Tag.Render ();
			if (id3Data.Length > 0)
				output.Add (new AiffChunk ("ID3 ", id3Data));
		}

		return output;
	}

	int FindSkipped (AiffChunk chunk)
	{
		for (var index = 0; index < _chunks.Count; index++) {
			if (!ReferenceEquals (_chunks[index], chunk))
				continue;

			for (var skipped = 0; skipped < _skipped.Count; skipped++) {
				if (_skipped[skipped].Index == index)
					return skipped;
			}

			return -1;
		}

		return -1;
	}

	/// <summary>
	/// Each chunk is written with the size of the bytes it holds, and an odd size gets a 0 pad that is not copied from
	/// the source (#197): a chunk read with a size past its bytes is written as the bytes present, as <see cref="Render"/>
	/// writes it.
	/// </summary>
	void WritePlanned (Stream output, Stream source, List<AiffChunk> chunks, long chunksSize, byte[] scratch, ChunkLayout layout)
	{
		var header = new byte[HeaderSize];
		header[0] = (byte)'F';
		header[1] = (byte)'O';
		header[2] = (byte)'R';
		header[3] = (byte)'M';
		BinaryPrimitives.WriteUInt32BigEndian (header.AsSpan (4), (uint)(4 + chunksSize));
		header[8] = (byte)FormType[0];
		header[9] = (byte)FormType[1];
		header[10] = (byte)FormType[2];
		header[11] = (byte)FormType[3];
		output.Write (header, 0, header.Length);
		layout.Written (header);

		foreach (var chunk in chunks) {
			var skippedIndex = FindSkipped (chunk);
			if (skippedIndex < 0) {
				var rendered = chunk.Render ();
				StreamCopy.Write (output, rendered.Span, scratch);
				layout.Written (rendered.Memory);
				continue;
			}

			var chunkHeader = new byte[AiffChunk.HeaderSize];
			var fourCC = chunk.FourCC;
			chunkHeader[0] = (byte)fourCC[0];
			chunkHeader[1] = (byte)fourCC[1];
			chunkHeader[2] = (byte)fourCC[2];
			chunkHeader[3] = (byte)fourCC[3];
			var skipped = _skipped[skippedIndex];
			BinaryPrimitives.WriteUInt32BigEndian (chunkHeader.AsSpan (4), skipped.PresentBytes);
			output.Write (chunkHeader, 0, chunkHeader.Length);
			layout.Copy (skippedIndex, chunkHeader, AiffChunk.HeaderSize + (long)skipped.PresentBytes + (skipped.PresentBytes & 1));

			source.Position = skipped.Offset;
			StreamCopy.Copy (source, output, skipped.PresentBytes, scratch);
			if ((skipped.PresentBytes & 1) == 0)
				continue;

			scratch[0] = 0;
			output.Write (scratch, 0, 1);
		}
	}

	/// <summary>
	/// Saves the AIFF file back to its source path.
	/// </summary>
	/// <remarks>
	/// This convenience method saves the file back to the path it was read from, through the file system it was read
	/// with unless <paramref name="fileSystem"/> is given, as <see cref="SaveToFile(string, IFileSystem)"/> does.
	/// Requires that the file was read using <see cref="ReadFromFile"/> or
	/// <see cref="ReadFromFileAsync"/>.
	/// </remarks>
	/// <param name="fileSystem">Optional file system abstraction.</param>
	/// <returns>The write result.</returns>
	public FileWriteResult SaveToFile (IFileSystem? fileSystem = null)
	{
		// A tag a save renders that is too large for its size field fails the save, never throws (#275).
		try {
			if (PictureSkip.Refuse (this, Id3v2Tag) is { } denied)
				return denied;
			if (string.IsNullOrEmpty (SourcePath))
				return FileWriteResult.Failure ("No source path available. File was not read from disk.");

			var fs = fileSystem ?? _sourceFileSystem;
			return SaveToFile (SourcePath!, fs);
		} catch (Id3v2TagTooLargeException tooLarge) {
			return FileWriteResult.Failure (tooLarge.Message);
		}
	}

	/// <summary>
	/// Saves the AIFF file back to its source path asynchronously.
	/// </summary>
	/// <remarks>
	/// This convenience method saves the file back to the path it was read from.
	/// Requires that the file was read using <see cref="ReadFromFile"/> or
	/// <see cref="ReadFromFileAsync"/>.
	/// </remarks>
	/// <param name="fileSystem">Optional file system abstraction.</param>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>The write result.</returns>
	public Task<FileWriteResult> SaveToFileAsync (
		IFileSystem? fileSystem = null,
		CancellationToken cancellationToken = default)
	{
		// A tag a save renders that is too large for its size field fails the save, never throws (#275).
		try {
			if (PictureSkip.Refuse (this, Id3v2Tag) is { } denied)
				return Task.FromResult (denied);
			if (string.IsNullOrEmpty (SourcePath))
				return Task.FromResult (FileWriteResult.Failure ("No source path available. File was not read from disk."));

			var fs = fileSystem ?? _sourceFileSystem;
			return SaveToFileAsync (SourcePath!, fs, cancellationToken);
		} catch (Id3v2TagTooLargeException tooLarge) {
			return Task.FromResult (FileWriteResult.Failure (tooLarge.Message));
		}
	}
}

/// <summary>
/// Represents the result of reading an AIFF file.
/// </summary>
public readonly struct AiffFileReadResult : IEquatable<AiffFileReadResult>
{
	/// <summary>
	/// Gets the parsed AIFF file, or null if parsing failed.
	/// </summary>
	public AiffFile? File { get; }

	/// <summary>
	/// Gets the error message if parsing failed.
	/// </summary>
	public string? Error { get; }

	/// <summary>
	/// Gets whether the parsing was successful.
	/// </summary>
	public bool IsSuccess => File is not null;

	AiffFileReadResult (AiffFile? file, string? error)
	{
		File = file;
		Error = error;
	}

	/// <summary>
	/// Creates a successful result.
	/// </summary>
	public static AiffFileReadResult Success (AiffFile file) => new (file, null);

	/// <summary>
	/// Creates a failure result.
	/// </summary>
	public static AiffFileReadResult Failure (string error) => new (null, error);

	/// <inheritdoc/>
	public bool Equals (AiffFileReadResult other) =>
		ReferenceEquals (File, other.File) && Error == other.Error;

	/// <inheritdoc/>
	public override bool Equals (object? obj) =>
		obj is AiffFileReadResult other && Equals (other);

	/// <inheritdoc/>
	public override int GetHashCode () =>
		HashCode.Combine (File, Error);

	/// <summary>
	/// Determines whether two results are equal.
	/// </summary>
	public static bool operator == (AiffFileReadResult left, AiffFileReadResult right) =>
		left.Equals (right);

	/// <summary>
	/// Determines whether two results are not equal.
	/// </summary>
	public static bool operator != (AiffFileReadResult left, AiffFileReadResult right) =>
		!left.Equals (right);
}
