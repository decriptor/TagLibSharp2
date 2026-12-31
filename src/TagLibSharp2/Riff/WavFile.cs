// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Id3.Id3v2.Frames;

namespace TagLibSharp2.Riff;

/// <summary>
/// Represents a WAV audio file with its metadata.
/// </summary>
/// <remarks>
/// <para>
/// WAV files are RIFF containers with "WAVE" form type. They contain:
/// </para>
/// <list type="bullet">
/// <item><description>fmt chunk - audio format information (required)</description></item>
/// <item><description>data chunk - audio samples (required)</description></item>
/// <item><description>LIST INFO chunk - native metadata (optional)</description></item>
/// <item><description>id3  chunk - ID3v2 tag for richer metadata (optional)</description></item>
/// </list>
/// <para>
/// Reference: Microsoft RIFF Specification
/// </para>
/// </remarks>
public sealed class WavFile : IMediaFile, IPictureSkippable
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
		PictureSkip.Forget (((IMediaFile)this).Tag);
	}

	bool _disposed;
	IFileSystem? _sourceFileSystem;

	/// <summary>
	/// FourCC for the fmt (format) chunk.
	/// </summary>
	public const string FmtChunkId = "fmt ";

	/// <summary>
	/// FourCC for the data chunk.
	/// </summary>
	public const string DataChunkId = "data";

	// The sample count of a compressed stream (Multimedia Programming Interface and Data Specifications 1.0).
	const string FactChunkId = "fact";

	/// <summary>
	/// FourCC for the LIST chunk.
	/// </summary>
	public const string ListChunkId = "LIST";

	/// <summary>
	/// FourCC for the ID3v2 chunk.
	/// </summary>
	public const string Id3ChunkId = "id3 ";

	/// <summary>
	/// FourCC for the BWF bext chunk.
	/// </summary>
	public const string BextChunkId = "bext";

	/// <summary>
	/// FourCC for the RIFF CSET (character set) chunk.
	/// </summary>
	const string CsetChunkId = "CSET";

	enum CsetState
	{
		Original,
		Utf8,
		Dropped
	}

	CsetState _csetState;
	bool _originalCsetDropped;
	bool _hadInfoList;

	// Whether the file read holds a CSET chunk, which a first INFO list a save writes then declares the code page of.
	bool _hasCsetChunk;
	RiffInfoTag? _parsedInfoTag;

	RiffFile _riff;

	/// <summary>
	/// Gets or sets the RIFF INFO tag.
	/// </summary>
	/// <remarks>
	/// This is the native metadata format for WAV files.
	/// May be null if no LIST INFO chunk is present.
	/// Every LIST INFO is merged into this tag as one list holding the fields of all of them reads: a field a later list
	/// holds, an empty one too, replaces the earlier one. Save writes exactly one INFO list.
	/// Save writes that merged list at the end, not in its original position.
	/// </remarks>
	public RiffInfoTag? InfoTag {
		get => _infoTag;
		set {
			_infoTag = value;
			_infoGone = false;
		}
	}

	RiffInfoTag? _infoTag;

	/// <summary>
	/// Gets or sets the ID3v2 tag.
	/// </summary>
	/// <remarks>
	/// ID3v2 tags provide richer metadata than RIFF INFO.
	/// May be null if no id3 chunk is present.
	/// Assigning null removes an id3 chunk that was parsed into this property.
	/// An id3 chunk this reader could not parse is kept only while this property
	/// stays null. Assigning an <see cref="Id3v2Tag"/>, including <c>new Id3v2Tag()</c>,
	/// replaces that unparsed chunk.
	/// </remarks>
	public Id3v2Tag? Id3v2Tag {
		get => _id3v2Tag;
		set {
			_id3v2Tag = value;
			_id3Gone = false;
		}
	}

	Id3v2Tag? _id3v2Tag;

	/// <summary>
	/// Gets or sets the BWF bext tag (Broadcast Wave Extension).
	/// </summary>
	/// <remarks>
	/// The bext chunk contains broadcast metadata including description,
	/// originator, timestamps, and time reference. Commonly used in
	/// professional audio production.
	/// May be null if no bext chunk is present.
	/// Assigning null removes a bext chunk that was parsed into this property.
	/// A bext chunk shorter than <see cref="BextTag.MinimumSize"/> is kept only
	/// while this property stays null. Assigning a <see cref="BextTag"/>,
	/// including <c>new BextTag()</c>, replaces that unparsed chunk.
	/// </remarks>
	public BextTag? BextTag { get; set; }

	/// <summary>
	/// Gets the extended audio properties from WAVEFORMATEXTENSIBLE.
	/// </summary>
	/// <remarks>
	/// Only populated if the file uses WAVEFORMATEXTENSIBLE format (0xFFFE).
	/// Contains speaker channel mapping and actual sub-format.
	/// </remarks>
	public WavExtendedProperties? ExtendedProperties { get; private set; }

	/// <summary>
	/// Gets the audio properties.
	/// </summary>
	public AudioProperties Properties { get; private set; }

	/// <summary>
	/// Gets whether this file was successfully parsed.
	/// </summary>
	/// <remarks>
	/// A file is valid if the RIFF structure is valid and the fmt chunk was parsed.
	/// This does not require audio data to be present (Duration may be zero).
	/// </remarks>
	public bool IsValid => _riff?.IsValid == true && Properties.SampleRate > 0;

	/// <summary>
	/// Gets the source file path (not tracked for WAV files parsed from data).
	/// </summary>
	public string? SourcePath { get; private set; }

	/// <inheritdoc />
	/// <remarks>
	/// <para>
	/// A file with both an ID3v2 tag and a RIFF INFO list has a view over both, ID3v2 first: a get returns the ID3v2
	/// value, else the INFO one, and a set or <see cref="Tag.Clear"/> writes both, so ffprobe, ExifTool and MediaInfo,
	/// which read both, show no stale copy (INFO holds one value per field and only its own fields; a field it cannot
	/// hold is written to ID3v2 alone). A file with only one of them has that tag.
	/// </para>
	/// <para>
	/// A file with neither has a view whose first write creates an ID3v2 tag (the <c>id3 </c> chunk), which holds
	/// several values per field where INFO holds one and declares its text encoding where INFO has none; ffprobe,
	/// ExifTool and MediaInfo read it. A write that leaves that tag empty removes it again. Reading the view creates
	/// nothing, so <see cref="InfoTag"/> and <see cref="Id3v2Tag"/> stay null. A save writes no empty tag. After a
	/// successful save over its source this view goes on without a tag the save emptied, as a fresh read of the saved
	/// file holds none; <see cref="InfoTag"/> and <see cref="Id3v2Tag"/> keep it, so a value set later through them is
	/// written. The kept ID3v2 tag becomes a new ID3v2.4 tag, as a view creates one, and a view write that needs an
	/// ID3v2 tag uses it. A save to another path changes neither.
	/// </para>
	/// <para>Null after <see cref="Dispose"/>.</para>
	/// </remarks>
	public Tag? Tag {
		get {
			if (_disposed)
				return null;
			var id3 = ViewId3;
			var info = ViewInfo;
			if (id3 is not null && info is not null)
				return new CombinedTag (id3, info);
			if (id3 is null && info is not null)
				return info;
			return CombinedTag.SingleOrView (id3, () => ViewId3,
				_creation ??= new TagCreation (() => TakeGoneId3 () ?? new Id3v2Tag (), StoreCreatedId3));
		}
	}

	// The tags a view shows: an emptied tag a save over the source did not write is held for a caller who holds it
	// (review 2 B1) and written again once it holds a value, but the file holds no such tag, so the view goes on as a
	// fresh read of that file does: without it, its first write creating an ID3v2 tag (review 1 N7).
	Id3v2Tag? ViewId3 => _id3Gone && _id3v2Tag is { IsEmpty: true } ? null : _id3v2Tag;

	RiffInfoTag? ViewInfo => _infoGone && _infoTag is { WritesAList: false } ? null : _infoTag;

	// Whether the source holds no tag of the instance held: set by a save over the source that wrote none, as the tag was
	// empty; cleared by one that wrote it, and by an assignment. A save elsewhere leaves the source, and these, as they
	// were (contract suite round 3, R2).
	bool _id3Gone;
	bool _infoGone;

	// The ID3v2 tag a view write creates on a file that holds none: the hidden tag the object kept, when there is one, so
	// a caller who holds it still holds the file's tag (review 3 B1). A save over the source already made it a new tag
	// (ResetToNew), so it is what a fresh read's view creates.
	Id3v2Tag? TakeGoneId3 ()
	{
		if (!_id3Gone || _id3v2Tag is not { IsEmpty: true } kept)
			return null;
		kept.ResetToNew ();
		return kept;
	}

	// A view write that leaves the tag it created empty removes it (TagCreation); the hidden tag the object kept is hidden
	// again instead, as the file still holds none.
	void StoreCreatedId3 (Tag? tag)
	{
		if (tag is null && _id3v2Tag is { IsEmpty: true } && _id3Reused) {
			_id3Gone = true;
			return;
		}

		_id3Reused = tag is not null && ReferenceEquals (tag, _id3v2Tag) && _id3Gone;
		Id3v2Tag = (Id3v2Tag?)tag;
	}

	bool _id3Reused;

	// After a read with no source, the source is the file the save wrote over when it held the bytes the object
	// describes (#280).
	FileWriteResult SettleAfterSave (FileWriteResult result, string path, IFileSystem? fileSystem, string? source, InfoWrite written)
	{
		// The INFO tag settles when it holds anything a fresh read of the saved file would hold otherwise
		// (RiffInfoTag.NeedsSettle), and so does a first list beside a CSET the file already had. The file's own state
		// settles whatever the tag holds: the CSET the save wrote or dropped, and the parsed tag, which no longer
		// describes the list once a save wrote another tag's (a tag from another file may need nothing itself).
		var csetWrite = written.Cset;
		var needsCsetSettle = InfoTag is { WritesAList: true }
			? InfoTag.NeedsSettle (written.List, written.After)
				|| (!_hadInfoList && _hasCsetChunk)
				|| csetWrite != InfoCsetWrite.Keep
				|| (_parsedInfoTag is not null && !ReferenceEquals (InfoTag, _parsedInfoTag))
			: (_csetState != CsetState.Dropped && (_hadInfoList || _csetState != CsetState.Original))
				|| (_parsedInfoTag is not null && !ReferenceEquals (_infoTag, _parsedInfoTag));
		// A tag that writes no list (empty, or only fields no list holds) is gone from the file as an empty one is.
		var needsEmptySettle = _id3v2Tag is { IsEmpty: true } || _infoTag is { WritesAList: false } || _id3Gone || _infoGone;
		var hasCreated = _creation?.Holds (Id3v2Tag) == true;
		if (!result.IsSuccess
			|| (!needsCsetSettle && !needsEmptySettle && !hasCreated)
			|| !SavedOverSource.WroteOver (SourcePath, _sourceFileSystem, source, path, fileSystem ?? _sourceFileSystem))
			return result;

		_creation?.Written ();

		if (InfoTag is { WritesAList: true }) {
			if (csetWrite == InfoCsetWrite.Utf8) {
				_csetState = CsetState.Utf8;
			} else if (csetWrite == InfoCsetWrite.Drop) {
				_csetState = CsetState.Dropped;
				_originalCsetDropped = true;
			}

			// What is stored now is what a fresh read of the file holds (RiffInfoTag.SettleTo).
			if (ReferenceEquals (InfoTag, _parsedInfoTag))
				InfoTag.SettleTo (written.List, written.After);
			else
				_parsedInfoTag = null;

			// The file now holds an INFO list, as a fresh read of it would know.
			_hadInfoList = true;
		} else if (_hadInfoList || _csetState != CsetState.Original) {
			_csetState = CsetState.Dropped;
			_originalCsetDropped = true;
			if (ReferenceEquals (_infoTag, _parsedInfoTag))
				_infoTag?.SettleTo (BinaryData.Empty, InfoCharacterSet.None);
			else
				_parsedInfoTag = null;
		}

		if (_id3v2Tag is not { IsEmpty: true } && _infoTag is not { WritesAList: false } && !_id3Gone && !_infoGone)
			return result;
		_id3Gone = _id3v2Tag is { IsEmpty: true };
		_infoGone = _infoTag is { WritesAList: false };
		// The empty tag replaced any id3 chunk the read could not parse; the file written holds none. The tag kept is now
		// the one a view creates on that file, so its next value is written as a fresh read's would be (review 3 B1).
		if (_id3Gone) {
			_keepUnparsedId3 = false;
			_id3v2Tag!.ResetToNew ();
		}
		return result;
	}

	async Task<FileWriteResult> SettleAfterSave (Task<FileWriteResult> save, string path, IFileSystem? fileSystem, string? source, InfoWrite written) =>
		SettleAfterSave (await save.ConfigureAwait (false), path, fileSystem, source, written);

	TagCreation? _creation;

	/// <inheritdoc />
	IMediaProperties? IMediaFile.AudioProperties => Properties;

	/// <inheritdoc />
	VideoProperties? IMediaFile.VideoProperties => null;

	/// <inheritdoc />
	ImageProperties? IMediaFile.ImageProperties => null;

	/// <inheritdoc />
	MediaTypes IMediaFile.MediaTypes => Properties is { IsValid: true } ? MediaTypes.Audio : MediaTypes.None;

	/// <inheritdoc />
	public MediaFormat Format => MediaFormat.Wav;

	/// <summary>
	/// True when an id3 chunk was present and <see cref="Id3v2Tag.Read(ReadOnlySpan{byte})"/> did not accept it.
	/// A parsed tag that the caller later clears is not this case.
	/// </summary>
	bool _keepUnparsedId3;

	/// <summary>
	/// True when a bext chunk was present and shorter than <see cref="BextTag.MinimumSize"/>.
	/// </summary>
	bool _keepUnparsedBext;

	/// <summary>
	/// The <see cref="BextTag"/> instance produced by <see cref="Read(ReadOnlySpan{byte})"/>.
	/// Original bytes are copied only while <see cref="BextTag"/> is still this instance.
	/// </summary>
	BextTag? _parsedBext;

	/// <summary>File offset of sample bytes that were not copied during a stream read.</summary>
	readonly List<RiffFile.SkippedChunk> _skippedChunks = [];

	WavFile (RiffFile riff)
	{
		_riff = riff;
	}

	/// <summary>
	/// Releases resources used by this instance.
	/// </summary>
	public void Dispose ()
	{
		if (_disposed)
			return;

		InfoTag = null;
		_parsedInfoTag = null;
		Id3v2Tag = null;
		BextTag = null;
		Properties = default;
		ExtendedProperties = null;
		_riff = null!;
		_disposed = true;
	}

	/// <summary>
	/// Gets the title from available tags, preferring ID3v2.
	/// </summary>
	public string? Title => Id3v2Tag?.Title ?? InfoTag?.Title;

	/// <summary>
	/// Gets the performers/artists from available tags, preferring ID3v2.
	/// </summary>
#pragma warning disable CA1819 // Properties should not return arrays - API compatibility
	public string[]? Performers => Id3v2Tag?.Performers ?? InfoTag?.Performers;
#pragma warning restore CA1819

	/// <summary>
	/// Gets the album from available tags, preferring ID3v2.
	/// </summary>
	public string? Album => Id3v2Tag?.Album ?? InfoTag?.Album;

	/// <summary>
	/// Gets the year from available tags, preferring ID3v2.
	/// </summary>
	public string? Year => Id3v2Tag?.Year ?? InfoTag?.Year;

	/// <summary>
	/// Gets the track number from available tags, preferring ID3v2.
	/// </summary>
	public uint? Track => Id3v2Tag?.Track ?? InfoTag?.Track;

	/// <summary>
	/// Gets the comment from available tags, preferring ID3v2.
	/// </summary>
	public string? Comment => Id3v2Tag?.Comment ?? InfoTag?.Comment;

	/// <summary>
	/// Gets the genres from available tags, preferring ID3v2.
	/// </summary>
#pragma warning disable CA1819 // Properties should not return arrays - API compatibility
	public string[]? Genres => Id3v2Tag?.Genres ?? InfoTag?.Genres;
#pragma warning restore CA1819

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
	/// Reads a WAV file from binary data with detailed error information.
	/// </summary>
	/// <param name="data">The file data.</param>
	/// <returns>A result containing the parsed file or error information.</returns>
	public static WavFileReadResult Read (ReadOnlySpan<byte> data)
	{
		var result = ReadCore (data);
		// A read with no source keeps what identifies the bytes it read, so a path save can tell whether it writes over
		// them (#280).
		if (result.IsSuccess)
			result.File!._described = SourcelessFile.OfRiff (data);
		return result;
	}

	static WavFileReadResult ReadCore (ReadOnlySpan<byte> data)
	{
		if (!RiffFile.TryParse (new BinaryData (data.ToArray ()), Id3ChunkId, out var riff))
			return WavFileReadResult.Failure ("Invalid WAV file: invalid RIFF structure");

		return FromParsed (riff, null);
	}

	// The file an object read with no source describes; null after a read from a path or a stream that left samples on it.
	SourcelessFile? _described;

	/// <summary>
	/// Reads a WAV file from a stream. Sample bytes in the data chunk are skipped.
	/// A path save copies those bytes from <paramref name="sourcePath"/> when that path is set.
	/// </summary>
	internal static WavFileReadResult Read (Stream stream, string? sourcePath, IFileSystem? fileSystem) =>
		Read (stream, sourcePath, fileSystem, default);

	internal static WavFileReadResult Read (Stream stream, string? sourcePath, IFileSystem? fileSystem, MediaReadOptions options)
	{
		if (!stream.CanSeek && options.SkipPictures)
			return Read (new MemoryStream (StreamBytes.ReadToEnd (stream), writable: false), sourcePath, fileSystem, options);
		if (!stream.CanSeek)
			return Read (StreamBytes.ReadToEnd (stream));

		if (stream.Position != 0)
			stream.Position = 0;

		if (!RiffFile.TryRead (stream, options.SkipPictures, Id3ChunkId, out var riff, out var skipped))
			return WavFileReadResult.Failure ("Invalid WAV file: invalid RIFF structure");

		var result = FromParsed (riff, FirstDataBytes (riff, skipped));
		if (result.IsSuccess && result.File is not null) {
			result.File.SourcePath = sourcePath;
			result.File._sourceFileSystem = fileSystem;
			result.File._skippedChunks.AddRange (skipped);
			// With no path and nothing left on disk (no samples, and no bytes after the form, which a save over the file
			// refuses), the object holds the whole file, so it keeps what identifies those bytes, as a read from the
			// bytes does (#280). A skip read refuses a save, and must keep no copy of the cover, so it does not.
			if (sourcePath is null && skipped.Count == 0 && riff.Trail is null && !options.SkipPictures) {
				stream.Position = 0;
				result.File._described = SourcelessFile.OfRiff (StreamBytes.ReadToEnd (stream));
			}
			if (options.SkipPictures)
				result.File.MarkPicturesSkipped ();
		}

		return result;
	}

	static WavFileReadResult FromParsed (RiffFile riff, uint? sampleBytes)
	{
		if (riff.FormType != "WAVE")
			return WavFileReadResult.Failure ($"Invalid WAV file: invalid form type (expected 'WAVE', got '{riff.FormType}')");

		var wav = new WavFile (riff);

		// Parse fmt chunk for audio properties
		var fmtChunk = riff.GetChunk (FmtChunkId);
		var dataChunk = riff.GetChunk (DataChunkId);

		if (fmtChunk.HasValue) {
			// Duration uses the sample bytes held. A declared ckSize larger than
			// those bytes is not the audio that was parsed. A stream read passes
			// the skipped count, because those bytes exist and were not copied.
			var held = sampleBytes ?? (dataChunk is { } present ? (uint)present.Data.Length : 0u);
			long declared = dataChunk?.DataSize ?? 0;
			wav.Properties = WavAudioPropertiesParser.Parse (fmtChunk.Value.Data, held, declared, FirstSampleCount (riff)) ?? default;
			wav._clearedFactsEnd = ClearedFactsEnd (riff, fmtChunk.Value.Data, held, wav.Properties);

			// Parse WAVEFORMATEXTENSIBLE if present
			wav.ExtendedProperties = WavAudioPropertiesParser.ParseExtended (fmtChunk.Value.Data);
		}

		var csetChunk = riff.GetChunk (CsetChunkId);
		wav._hasCsetChunk = csetChunk.HasValue;
		var characterSet = csetChunk.HasValue
			? AviChunks.CharacterSetFromBody (csetChunk.Value.Data.Span)
			: InfoCharacterSet.None;

		// Merge every LIST INFO into one tag, a later list's fields over an earlier one's (#330). Other LIST types stay
		// in the chunk list.
		RiffInfoTag? info = null;
		foreach (var listChunk in riff.GetChunks (ListChunkId)) {
			if (!IsInfoList (listChunk))
				continue;

			wav._hadInfoList = true;
			var parsed = RiffInfoTag.Parse (listChunk.Data, characterSet);
			if (parsed is null)
				continue;

			if (info is null)
				info = parsed;
			else
				info.MergeLater (parsed);
		}

		wav.InfoTag = info;
		wav._parsedInfoTag = info;

		// Parse ID3v2 chunk
		var id3Chunk = riff.GetChunk (Id3ChunkId);
		if (id3Chunk.HasValue) {
			if (id3Chunk.Value.Data.Length > 0) {
				var id3Result = Id3v2Tag.Read (id3Chunk.Value.Data.Span);
				if (id3Result.IsSuccess)
					wav.Id3v2Tag = id3Result.Tag;
				else
					wav._keepUnparsedId3 = true;
			} else {
				wav._keepUnparsedId3 = true;
			}
		}

		// Parse bext chunk (BWF Broadcast Extension)
		var bextChunk = riff.GetChunk (BextChunkId);
		if (bextChunk.HasValue && bextChunk.Value.Data.Length >= BextTag.MinimumSize) {
			wav.BextTag = Riff.BextTag.Parse (bextChunk.Value.Data);
			wav._parsedBext = wav.BextTag;
		} else if (bextChunk.HasValue) {
			wav._keepUnparsedBext = true;
		}

		return WavFileReadResult.Success (wav);
	}

	/// <summary>
	/// Attempts to read a WAV file from binary data.
	/// </summary>
	/// <param name="data">The file data.</param>
	/// <param name="file">When successful, contains the parsed file.</param>
	/// <returns>True if parsing succeeded; otherwise, false.</returns>
	public static bool TryRead (ReadOnlySpan<byte> data, out WavFile? file)
	{
		var result = Read (data);
		file = result.File;
		return result.IsSuccess;
	}

	/// <summary>
	/// Attempts to read a WAV file from binary data.
	/// </summary>
	/// <param name="data">The file data.</param>
	/// <param name="file">When successful, contains the parsed file.</param>
	/// <returns>True if parsing succeeded; otherwise, false.</returns>
	public static bool TryRead (BinaryData data, out WavFile? file) =>
		TryRead (data.Span, out file);

	/// <summary>
	/// Checks if the data appears to be a valid WAV file without fully parsing it.
	/// </summary>
	/// <param name="data">The data to check.</param>
	/// <returns>True if the data starts with "RIFF" and contains "WAVE" form type.</returns>
	public static bool IsValidFormat (ReadOnlySpan<byte> data)
	{
		// Need at least 12 bytes: RIFF (4) + size (4) + WAVE (4)
		if (data.Length < 12)
			return false;

		// Check "RIFF" magic
		if (data[0] != 'R' || data[1] != 'I' || data[2] != 'F' || data[3] != 'F')
			return false;

		// Check "WAVE" form type at offset 8
		return data[8] == 'W' && data[9] == 'A' && data[10] == 'V' && data[11] == 'E';
	}

	/// <summary>
	/// Reads a WAV file from a file path.
	/// </summary>
	/// <param name="path">The file path.</param>
	/// <param name="fileSystem">Optional file system abstraction.</param>
	/// <returns>A result containing the parsed file or error information.</returns>
	public static WavFileReadResult ReadFromFile (string path, IFileSystem? fileSystem = null)
	{
		var fs = fileSystem ?? DefaultFileSystem.Instance;
		var readResult = FileHelper.SafeReadAllBytes (path, fs);
		if (!readResult.IsSuccess)
			return WavFileReadResult.Failure (readResult.Error!);

		var result = ReadCore (readResult.Data!.Value.Span);
		if (result.IsSuccess) {
			result.File!.SourcePath = path;
			result.File._sourceFileSystem = fs;
		}
		return result;
	}

	/// <summary>
	/// Reads a WAV file from a file path asynchronously.
	/// </summary>
	/// <param name="path">The file path.</param>
	/// <param name="fileSystem">Optional file system abstraction.</param>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>A result containing the parsed file or error information.</returns>
	public static async Task<WavFileReadResult> ReadFromFileAsync (
		string path,
		IFileSystem? fileSystem = null,
		CancellationToken cancellationToken = default)
	{
		var fs = fileSystem ?? DefaultFileSystem.Instance;
		var readResult = await FileHelper.SafeReadAllBytesAsync (path, fs, cancellationToken)
			.ConfigureAwait (false);

		if (!readResult.IsSuccess)
			return WavFileReadResult.Failure (readResult.Error!);

		var result = ReadCore (readResult.Data!.Value.Span);
		if (result.IsSuccess) {
			result.File!.SourcePath = path;
			result.File._sourceFileSystem = fs;
		}
		return result;
	}

	// The index past the last fact chunk whose count a save writes as 0; 0 when every fact chunk keeps its bytes.
	int _clearedFactsEnd;

	/// <summary>
	/// The index past the last fact chunk whose count a save writes as 0, so that a read of the saved file reports the
	/// duration and bit rate <paramref name="reported"/>, those this object reports.
	/// </summary>
	/// <remarks>
	/// A save writes the data chunk at the size <paramref name="held"/>, with no byte missing. The reader's own function,
	/// given that size, says what each count would report there. A read takes the first count that is not 0, so counts
	/// are cleared from the first on until one reports the same, which is kept with every fact chunk after it. With none
	/// left the bytes time the saved file, which is <paramref name="reported"/> then: a count that times this file
	/// (<see cref="WavAudioPropertiesParser.FactCountStands"/>) stands at the size held too, reports the same and is
	/// kept, so a count is cleared only where the bytes already time this one. That takes a format with no block layout
	/// and declared bytes that are missing: the size field changes nothing a block format reports, and PCM's counts time
	/// nothing.
	/// </remarks>
	static int ClearedFactsEnd (RiffFile riff, BinaryData fmtData, uint held, AudioProperties reported)
	{
		var end = 0;
		for (var index = 0; index < riff.AllChunks.Count; index++) {
			if (SampleCount (riff.AllChunks[index]) is not (> 0 and var count))
				continue;
			if ((WavAudioPropertiesParser.Parse (fmtData, held, held, count) ?? default) == reported)
				break;
			end = index + 1;
		}

		return end;
	}

	// A chunk of the file read, by its index, as a save writes it.
	RiffChunk AsSaved (int index, RiffChunk chunk)
	{
		if (index >= _clearedFactsEnd || SampleCount (chunk) == 0)
			return chunk;

		var data = chunk.Data.ToArray ();
		data.AsSpan (0, 4).Clear ();
		// The array is this chunk's own and is not changed again, so it is held without a second copy.
		return new RiffChunk (FactChunkId, BinaryData.WrapUnsafe (data));
	}

	// The sample count a fact chunk states, or 0 when it is too short to hold one or the chunk is another.
	static uint SampleCount (RiffChunk chunk) =>
		chunk.FourCC == FactChunkId && chunk.Data.Length >= 4 ? chunk.Data.ToUInt32LE (0) : 0;

	// The first fact chunk that states a count; one of 0 states none (ffprobe reads the same).
	static uint FirstSampleCount (RiffFile riff)
	{
		foreach (var chunk in riff.AllChunks) {
			if (SampleCount (chunk) is > 0 and var count)
				return count;
		}

		return 0;
	}

	/// <summary>
	/// True when <paramref name="chunk"/> is a LIST whose data begins with the INFO list type.
	/// </summary>
	static bool IsInfoList (RiffChunk chunk) =>
		chunk.FourCC == ListChunkId
		&& chunk.Data.Length >= 4
		&& chunk.Data.Slice (0, 4).ToStringLatin1 () == "INFO";

	/// <summary>
	/// Renders the WAV file to binary data.
	/// </summary>
	/// <returns>The complete WAV file as binary data.</returns>
	/// <exception cref="InvalidOperationException">
	/// Thrown if the file is not valid or has no data chunk, if its sample data was read from a stream (including
	/// <see cref="MediaFile.ReadFromData(ReadOnlyMemory{byte}, MediaReadOptions, string?)"/> with
	/// <see cref="MediaReadOptions.SkipPictures"/>) and was not kept, or if a text field of its
	/// <see cref="BextTag"/> has a character Latin-1 cannot hold.
	/// </exception>
	public BinaryData Render () => RenderCore (out _);

	BinaryData RenderCore (out InfoWrite written)
	{
		if (!IsValid)
			throw new InvalidOperationException ("Cannot render invalid WAV file");

		if (!HasDataChunk)
			throw new InvalidOperationException ("Cannot render a WAV file that has no data chunk.");

		if (BextTag?.Latin1Refusal () is { } refusal)
			throw new InvalidOperationException (refusal);

		if (!TryLoadSkippedSamples (out var skipped))
			throw new InvalidOperationException (skipped);

		// Start with a new RIFF structure
		var riff = new RiffFile ();
		var copyBext = ShouldCopyBextChunk ();
		PlanInfoAndCset (out var infoData, out var dropOriginalCset, out var writtenCset, out written);

		// Rewrite id3, bext, and every LIST INFO (and CSET when updated or dropped). Copy every other chunk,
		// including a second chunk with the same FourCC. One INFO list is written below.
		for (var index = 0; index < _riff.AllChunks.Count; index++) {
			var chunk = _riff.AllChunks[index];
			if (IsInfoList (chunk))
				continue;

			if (chunk.FourCC == CsetChunkId && dropOriginalCset)
				continue;

			if (chunk.FourCC == Id3ChunkId) {
				if (_keepUnparsedId3 && Id3v2Tag is null)
					riff.AddChunk (chunk);
				continue;
			}

			if (chunk.FourCC == BextChunkId) {
				if (copyBext)
					riff.AddChunk (chunk);
				continue;
			}

			riff.AddChunk (AsSaved (index, chunk));
		}

		// Add bext tag if present. An unmodified parsed bext is copied above.
		if (!copyBext && BextTag is not null && !BextTag.IsEmpty) {
			var bextData = BextTag.Render ();
			if (bextData.Length > 0)
				riff.SetChunk (new RiffChunk (BextChunkId, bextData));
		}

		// Add CSET immediately before LIST INFO when declaring UTF-8 (#300).
		if (writtenCset is { } csetPayload)
			riff.AddChunk (new RiffChunk (CsetChunkId, csetPayload));

		// Add INFO tag if present
		if (infoData.Length > 8) {
			// RiffInfoTag.RenderWithCset() returns a complete LIST chunk, so skip that header.
			// Append. SetChunk would replace a non-INFO LIST copied above.
			riff.AddChunk (new RiffChunk (ListChunkId, infoData.Slice (8)));
		}

		// Add ID3v2 tag if present
		if (Id3v2Tag is not null && !Id3v2Tag.IsEmpty) {
			var id3Data = Id3v2Tag.Render ();
			if (id3Data.Length > 0)
				riff.SetChunk (new RiffChunk (Id3ChunkId, id3Data));
		}

		var form = riff.Render ("WAVE");
		if (_riff.Trail?.For (TagRewritten) is not { } trail)
			return form;

		// The bytes after the RIFF form are written after it as they were (#192).
		if (form.Length + trail.Length > int.MaxValue)
			throw new InvalidOperationException ("Cannot render a WAV file larger than supported memory.");
		using var builder = new BinaryDataBuilder (form.Length + (int)trail.Length);
		builder.Add (form);
		builder.Add (trail.Bytes);
		return builder.ToBinaryData ();
	}

	/// <summary>
	/// True when a data chunk was parsed. A short payload still counts.
	/// A ckSize above <see cref="int.MaxValue"/> still counts; its samples stay in the file.
	/// </summary>
	bool HasDataChunk => _riff.GetChunk (DataChunkId) is not null;

	/// <summary>
	/// Duration follows the first data chunk, which is the chunk <see cref="RiffFile.GetChunk"/> returns.
	/// </summary>
	static uint? FirstDataBytes (RiffFile riff, List<RiffFile.SkippedChunk> skipped)
	{
		for (var i = 0; i < riff.AllChunks.Count; i++) {
			if (riff.AllChunks[i].FourCC != DataChunkId)
				continue;
			foreach (var chunk in skipped) {
				if (chunk.Index == i)
					return chunk.PresentBytes;
			}

			return (uint)riff.AllChunks[i].Data.Length;
		}

		return null;
	}

	/// <summary>
	/// Copy the original bext bytes only for the instance <see cref="Read(ReadOnlySpan{byte})"/> parsed,
	/// and only while that instance still matches its source.
	/// A <see cref="BextTag"/> assigned from another file is rendered instead.
	/// Null removes a parsed bext. An unparsed bext is kept while the property stays null.
	/// </summary>
	bool ShouldCopyBextChunk () =>
		_riff.GetChunk (BextChunkId) is not null
		&& ((_keepUnparsedBext && BextTag is null)
			|| (ReferenceEquals (BextTag, _parsedBext) && BextTag is { } tag && tag.MatchesSource ()));

	static uint MaxSampleBytes {
		get {
#if NET8_0_OR_GREATER
			return (uint)Array.MaxLength;
#else
			return 0x7FFFFFC7;
#endif
		}
	}

	bool TryLoadSkippedSamples (out string? error)
	{
		error = null;
		if (_skippedChunks.Count == 0 && _riff.Trail is null or { Held: true })
			return true;

		foreach (var chunk in _skippedChunks) {
			if (chunk.PresentBytes > MaxSampleBytes) {
				error = "Cannot save a WAV file whose sample data does not fit in memory.";
				return false;
			}
		}

		if (SourcePath is not { Length: > 0 } path) {
			error = _skippedChunks.Count > 0
				? "Cannot save a WAV file whose sample data was not loaded."
				: "Cannot save a WAV file whose bytes after its RIFF form were not loaded.";
			return false;
		}

		var fs = _sourceFileSystem ?? DefaultFileSystem.Instance;
		using var stream = fs.OpenRead (path);
		var length = stream.Length;
		foreach (var chunk in _skippedChunks) {
			if (length < chunk.Offset + chunk.PresentBytes) {
				error = "Cannot save a WAV file whose sample data is no longer in the source file.";
				return false;
			}
		}

		if (_riff.Trail is { } trail && !trail.TryLoad (stream, length)) {
			error = TrailMissing;
			return false;
		}

		var loaded = new List<byte[]> (_skippedChunks.Count);
		foreach (var chunk in _skippedChunks) {
			stream.Position = chunk.Offset;
			var samples = StreamBytes.ReadAtMost (stream, (int)chunk.PresentBytes);
			if (samples.Length != chunk.PresentBytes) {
				error = "Cannot save a WAV file whose sample data is no longer in the source file.";
				return false;
			}

			loaded.Add (samples);
		}

		for (var i = 0; i < _skippedChunks.Count; i++) {
			var chunk = _skippedChunks[i];
			var fourCC = _riff.AllChunks[chunk.Index].FourCC;
			_riff.ReplaceChunkAt (chunk.Index, new RiffChunk (fourCC, new BinaryData (loaded[i])));
		}

		_skippedChunks.Clear ();
		return true;
	}

	// Render throws for a file without a sample rate or a data chunk; a save returns a failure and writes nothing
	// (#194).
	FileWriteResult? SaveRefusal ()
	{
		if (_riff?.IsValid != true)
			return FileWriteResult.Failure ("Cannot save a WAV file whose RIFF structure is invalid.");
		if (!IsValid)
			return FileWriteResult.Failure ("Cannot save a WAV file that has no sample rate.");
		if (!HasDataChunk)
			return FileWriteResult.Failure ("Cannot save a WAV file that has no data chunk.");
		// bext text is written as Latin-1: a character it cannot hold fails the save (BextTag.Latin1Refusal, #386).
		if (BextTag?.Latin1Refusal () is { } refusal)
			return FileWriteResult.Failure (refusal);
		return null;
	}

	/// <summary>
	/// Saves the WAV file to the specified path.
	/// </summary>
	/// <param name="path">The file path.</param>
	/// <param name="fileSystem">Optional file system abstraction.</param>
	/// <returns>
	/// The write result. Fails without writing when the file has no sample rate or no data chunk.
	/// </returns>
	public FileWriteResult SaveToFile (string path, IFileSystem? fileSystem = null)
	{
		// A tag a save renders that is too large for its size field fails the save, never throws (#275).
		try {
			if (PictureSkip.Refuse (this, Id3v2Tag) is { } denied)
				return denied;
			if (SaveRefusal () is { } failure)
				return failure;

			if (_skippedChunks.Count == 0)
				return SettleAfterSave (SaveLoaded (path, fileSystem, out var source, out var written), path, fileSystem, source, written);

			return SettleAfterSave (SaveFromSource (path, fileSystem, default, out var streamWritten), path, fileSystem, SourcePath, streamWritten);
		} catch (Id3v2TagTooLargeException tooLarge) {
			return FileWriteResult.Failure (tooLarge.Message);
		}
	}

	/// <summary>
	/// Saves the WAV file to the specified path asynchronously.
	/// </summary>
	/// <param name="path">The file path.</param>
	/// <param name="fileSystem">Optional file system abstraction.</param>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>
	/// The write result. Fails without writing when the file has no sample rate or no data chunk.
	/// </returns>
	public Task<FileWriteResult> SaveToFileAsync (
		string path,
		IFileSystem? fileSystem = null,
		CancellationToken cancellationToken = default)
	{
		// A tag a save renders that is too large for its size field fails the save, never throws (#275).
		try {
			if (PictureSkip.Refuse (this, Id3v2Tag) is { } denied)
				return Task.FromResult (denied);
			if (SaveRefusal () is { } failure)
				return Task.FromResult (failure);

			if (_skippedChunks.Count == 0)
				return SettleAfterSave (SaveLoadedAsync (path, fileSystem, cancellationToken, out var source, out var written), path, fileSystem, source, written);

			// Length and "was not loaded" are decided before the token, matching the sync save.
			return Task.FromResult (SettleAfterSave (SaveFromSource (path, fileSystem, cancellationToken, out var streamWritten), path, fileSystem, SourcePath, streamWritten));
		} catch (Id3v2TagTooLargeException tooLarge) {
			return Task.FromResult (FileWriteResult.Failure (tooLarge.Message));
		}
	}

	FileWriteResult SaveLoaded (string path, IFileSystem? fileSystem, out string? source, out InfoWrite written)
	{
		source = null;
		written = InfoWrite.Unchanged (EffectiveCharacterSet ());
		if (!TryLoadSkippedSamples (out var skipped))
			return FileWriteResult.Failure (skipped!);

		var data = RenderCore (out written);
		fileSystem ??= _sourceFileSystem;
		source = SavedOverSource.SourceFor (SourcePath, path, fileSystem, _described);
		return Describe (AtomicFileWriter.Write (path, data.Span, fileSystem), source, data);
	}

	Task<FileWriteResult> SaveLoadedAsync (string path, IFileSystem? fileSystem, CancellationToken cancellationToken, out string? source, out InfoWrite written)
	{
		source = null;
		written = InfoWrite.Unchanged (EffectiveCharacterSet ());
		if (!TryLoadSkippedSamples (out var skipped))
			return Task.FromResult (FileWriteResult.Failure (skipped!));

		var data = RenderCore (out written);
		fileSystem ??= _sourceFileSystem;
		source = SavedOverSource.SourceFor (SourcePath, path, fileSystem, _described);
		return DescribeAsync (AtomicFileWriter.WriteAsync (path, data.Memory, fileSystem, cancellationToken), source, data);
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

	const string TrailMissing = "Cannot save a WAV file whose bytes after its RIFF form are no longer in the source file.";

	/// <summary>
	/// Whether a save writes the id3 chunk other than as the read found it, so the tag chunks after the form that it
	/// supersedes are dropped (<see cref="FormTrail.For(Func{bool})"/>, #192): the tag it writes, rendered, against the
	/// tag the chunk read, rendered, or a tag written or removed where there was none or one. A SkipPictures read that
	/// left a picture out of the tag writes what a full read cleared of its pictures writes, which is not the tag read.
	/// </summary>
	bool TagRewritten ()
	{
		if (_riff.TagPicturesDropped)
			return true;

		var chunk = _riff.GetChunk (Id3ChunkId);
		byte[]? read = null;
		if (chunk is { } found && found.Data.Length > 0
			&& Id3v2Tag.Read (found.Data.Span) is { IsSuccess: true, Tag: { IsEmpty: false } readTag }) {
			// A tag as read that cannot render, too large for its size field, is a changed one (#275).
			if (readTag.TryRender () is not { } rendered)
				return true;
			read = rendered.ToArray ();
		}
		byte[]? written = Id3v2Tag is { IsEmpty: false } tag ? tag.Render ().ToArray () : null;
		return read is null ? written is not null : written is null || !read.AsSpan ().SequenceEqual (written);
	}

	/// <summary>
	/// Writes the same bytes as <see cref="Render"/> without loading skipped samples.
	/// The read file system is the one from the stream read. <paramref name="fileSystem"/> is only the write target.
	/// </summary>
	FileWriteResult SaveFromSource (string path, IFileSystem? fileSystem, CancellationToken cancellationToken, out InfoWrite written)
	{
		written = InfoWrite.Unchanged (EffectiveCharacterSet ());
		// A chunk of any size is copied from the source in pieces, as an AIFF save copies its sound (#197); only the
		// RIFF's 32-bit size bounds the file (#203).
		if (SourcePath is not { Length: > 0 } sourcePath)
			return FileWriteResult.Failure ("Cannot save a WAV file whose sample data was not loaded.");

		var readFs = _sourceFileSystem ?? DefaultFileSystem.Instance;
		var writeFs = fileSystem ?? _sourceFileSystem;
		OpenedFile? source = null;
		byte[]? buffer = null;
		try {
			if (!TryOpenForSave (readFs, sourcePath, out source, out var openError))
				return openError;

			var open = source!;
			if (!SamplesStillPresent (open))
				return FileWriteResult.Failure ("Cannot save a WAV file whose sample data is no longer in the source file.");

			if (cancellationToken.IsCancellationRequested)
				return FileWriteResult.Failure ("Operation was cancelled");

			if (!TryPlanPieces (open.Stream, out var pieces, out written, out var planError))
				return planError;

			long chunksSize = 0;
			foreach (var piece in pieces)
				chunksSize += piece.Size;
			if (4 + chunksSize > uint.MaxValue)
				return FileWriteResult.Failure ("Cannot save a WAV file larger than its 32-bit RIFF size.");

			var rented = StreamCopy.Rent ();
			buffer = rented;
			var layout = new ChunkLayout ();
			var trail = _riff.Trail?.For (TagRewritten);
			var result = AtomicFileWriter.WriteStream (path, writeFs, output => {
				try {
					WritePlanned (output, open.Stream, pieces, rented, layout);
					trail?.Write (output, open.Stream, open.Length, rented);
					layout.Trail (trail?.Length ?? 0);
				} finally {
					open.Dispose ();
				}
			});
			// A save over the source moved the samples when a chunk ahead of them changed size: the next save copies
			// them from where this one wrote them.
			if (result.IsSuccess && layout.Holds (SourcePath, readFs)) {
				foreach (var (index, offset) in layout.Copied) {
					var moved = _skippedChunks[index];
					_skippedChunks[index] = new RiffFile.SkippedChunk (moved.Index, offset, moved.PresentBytes);
				}

				// The superseded tag chunks this save dropped are no longer in the source, so the next save copies the
				// bytes that were after them.
				_riff.Trail = trail;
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

	bool SamplesStillPresent (OpenedFile source)
	{
		var length = source.Length;
		foreach (var chunk in _skippedChunks) {
			if (chunk.Offset < 0 || chunk.Offset > length || length - chunk.Offset < chunk.PresentBytes)
				return false;
		}

		return true;
	}

	ReadOnlySpan<byte> OriginalCsetBody () =>
		!_originalCsetDropped && _riff.GetChunk (CsetChunkId) is { } chunk
			? chunk.Data.Span
			: ReadOnlySpan<byte>.Empty;

	InfoCharacterSet EffectiveCharacterSet () => _csetState switch {
		CsetState.Utf8 => InfoCharacterSet.Utf8,
		CsetState.Dropped => InfoCharacterSet.None,
		_ => _riff.GetChunk (CsetChunkId) is { } chunk
			? AviChunks.CharacterSetFromBody (chunk.Data.Span)
			: InfoCharacterSet.None,
	};

	// written says what the save does with the list and the CSET, and which character set the saved file declares, for
	// the tag to settle by after a save over the source (RiffInfoTag.SettleTo).
	void PlanInfoAndCset (out BinaryData infoData, out bool dropOriginalCset, out BinaryData? writtenCset, out InfoWrite written)
	{
		infoData = BinaryData.Empty;
		dropOriginalCset = false;
		writtenCset = null;
		var csetWrite = InfoCsetWrite.Keep;
		var effective = EffectiveCharacterSet ();

		if (InfoTag is { WritesAList: true }) {
			var rendered = ReferenceEquals (InfoTag, _parsedInfoTag)
				? InfoTag.RenderWithCset (out csetWrite)
				: InfoTag.RenderForCharacterSet (effective, keepStored: false, out csetWrite);
			if (rendered.Length > 8)
				infoData = rendered;

			switch (csetWrite) {
				case InfoCsetWrite.Utf8:
					dropOriginalCset = true;
					writtenCset = new BinaryData (AviChunks.Utf8CsetPayload (OriginalCsetBody ()));
					break;
				case InfoCsetWrite.Drop:
					dropOriginalCset = true;
					break;
				default:
					if (_csetState == CsetState.Utf8) {
						dropOriginalCset = true;
						writtenCset = new BinaryData (AviChunks.Utf8CsetPayload (OriginalCsetBody ()));
					} else if (_csetState == CsetState.Dropped) {
						dropOriginalCset = true;
					}
					break;
			}

			written = new InfoWrite (csetWrite, true, infoData, AfterSave (writtenCset is not null, dropOriginalCset, effective));
			return;
		}

		// Drop any CSET that belonged to an INFO list when the list is cleared or removed (#300).
		if (_hadInfoList || _csetState != CsetState.Original)
			dropOriginalCset = true;
		written = new InfoWrite (csetWrite, true, BinaryData.Empty, AfterSave (false, dropOriginalCset, effective));
	}

	// The character set the saved file declares: UTF-8 under a CSET of 65001 written, none once the CSET is dropped,
	// else the CSET kept (effective), or none.
	static InfoCharacterSet AfterSave (bool wroteUtf8Cset, bool droppedCset, InfoCharacterSet effective) =>
		wroteUtf8Cset ? InfoCharacterSet.Utf8 : droppedCset ? InfoCharacterSet.None : effective;

	/// <summary>
	/// Same chunk selection as <see cref="Render"/> after the skipped samples would have been loaded.
	/// A skipped LIST is an INFO list when its payload starts with INFO, which the empty placeholder cannot show.
	/// </summary>
	bool TryPlanPieces (Stream stream, out List<WavSavePiece> pieces, out InfoWrite written, out FileWriteResult error)
	{
		pieces = new List<WavSavePiece> (_riff.AllChunks.Count + 4);
		var copyBext = ShouldCopyBextChunk ();
		PlanInfoAndCset (out var infoData, out var dropOriginalCset, out var writtenCset, out written);
		for (var index = 0; index < _riff.AllChunks.Count; index++) {
			var chunk = _riff.AllChunks[index];
			if (IsInfoList (chunk))
				continue;

			if (chunk.FourCC == CsetChunkId && dropOriginalCset)
				continue;

			if (chunk.FourCC == Id3ChunkId) {
				if (_keepUnparsedId3 && Id3v2Tag is null && !TryAddChunk (pieces, stream, index, chunk, out error))
					return false;
				continue;
			}

			if (chunk.FourCC == BextChunkId) {
				if (copyBext && !TryAddChunk (pieces, stream, index, chunk, out error))
					return false;
				continue;
			}

			if (!TryAddChunk (pieces, stream, index, AsSaved (index, chunk), out error))
				return false;
		}

		if (!copyBext && BextTag is not null && !BextTag.IsEmpty) {
			var bextData = BextTag.Render ();
			if (bextData.Length > 0)
				AddInline (pieces, new RiffChunk (BextChunkId, bextData), replace: true);
		}

		if (writtenCset is { } csetPayload)
			AddInline (pieces, new RiffChunk (CsetChunkId, csetPayload), replace: false);

		if (infoData.Length > 8)
			AddInline (pieces, new RiffChunk (ListChunkId, infoData.Slice (8)), replace: false);

		if (Id3v2Tag is not null && !Id3v2Tag.IsEmpty) {
			var id3Data = Id3v2Tag.Render ();
			if (id3Data.Length > 0)
				AddInline (pieces, new RiffChunk (Id3ChunkId, id3Data), replace: true);
		}

		error = default;
		return true;
	}

	bool TryAddChunk (List<WavSavePiece> pieces, Stream stream, int index, RiffChunk chunk, out FileWriteResult error)
	{
		var skippedIndex = FindSkipped (index);
		if (skippedIndex >= 0) {
			if (chunk.FourCC == ListChunkId) {
				if (IsInfoPayload (stream, _skippedChunks[skippedIndex], out var probeError)) {
					error = default;
					return true;
				}

				if (probeError is not null) {
					error = FileWriteResult.Failure (probeError);
					return false;
				}
			}

			var present = _skippedChunks[skippedIndex].PresentBytes;
			var size = RiffChunk.HeaderSize + (long)present + (present & 1);
			pieces.Add (new WavSavePiece (chunk.FourCC, chunk.Data.ToArray (), skippedIndex, size));
			error = default;
			return true;
		}

		var rendered = chunk.Render ().ToArray ();
		pieces.Add (new WavSavePiece (chunk.FourCC, rendered, -1, rendered.Length));
		error = default;
		return true;
	}

	int FindSkipped (int chunkIndex)
	{
		for (var i = 0; i < _skippedChunks.Count; i++) {
			if (_skippedChunks[i].Index == chunkIndex)
				return i;
		}

		return -1;
	}

	static bool IsInfoPayload (Stream stream, RiffFile.SkippedChunk chunk, out string? error)
	{
		error = null;
		if (chunk.PresentBytes < 4)
			return false;

		stream.Position = chunk.Offset;
		var probe = new byte[4];
		var read = 0;
		while (read < 4) {
			var count = stream.Read (probe, read, 4 - read);
			if (count <= 0)
				break;
			read += count;
		}

		if (read != 4) {
			error = "Cannot save a WAV file whose sample data is no longer in the source file.";
			return false;
		}

		return probe[0] == (byte)'I'
			&& probe[1] == (byte)'N'
			&& probe[2] == (byte)'F'
			&& probe[3] == (byte)'O';
	}

	static void AddInline (List<WavSavePiece> pieces, RiffChunk chunk, bool replace)
	{
		var rendered = chunk.Render ().ToArray ();
		var piece = new WavSavePiece (chunk.FourCC, rendered, -1, rendered.Length);
		if (replace) {
			for (var i = 0; i < pieces.Count; i++) {
				if (pieces[i].FourCC != chunk.FourCC)
					continue;
				pieces[i] = piece;
				return;
			}
		}

		pieces.Add (piece);
	}

	/// <summary>
	/// ckSize is the bytes present, and an odd length gets a 0 pad that is not copied from the source.
	/// </summary>
	void WritePlanned (Stream output, Stream source, List<WavSavePiece> pieces, byte[] chunk, ChunkLayout layout)
	{
		long chunksSize = 0;
		foreach (var piece in pieces)
			chunksSize += piece.Size;

		var totalSize = RiffFile.HeaderSize + chunksSize;
		var header = new byte[RiffFile.HeaderSize];
		header[0] = (byte)'R';
		header[1] = (byte)'I';
		header[2] = (byte)'F';
		header[3] = (byte)'F';
		BinaryPrimitives.WriteUInt32LittleEndian (header.AsSpan (4), (uint)(totalSize - 8));
		header[8] = (byte)'W';
		header[9] = (byte)'A';
		header[10] = (byte)'V';
		header[11] = (byte)'E';
		output.Write (header, 0, header.Length);
		layout.Written (header);

		foreach (var piece in pieces) {
			if (piece.SkippedIndex < 0) {
				StreamCopy.Write (output, piece.Inline, chunk);
				layout.Written (piece.Inline);
				continue;
			}

			var chunkHeader = new byte[RiffChunk.HeaderSize];
			var skipped = _skippedChunks[piece.SkippedIndex];
			var fourCC = piece.FourCC;
			chunkHeader[0] = (byte)fourCC[0];
			chunkHeader[1] = (byte)fourCC[1];
			chunkHeader[2] = (byte)fourCC[2];
			chunkHeader[3] = (byte)fourCC[3];
			BinaryPrimitives.WriteUInt32LittleEndian (chunkHeader.AsSpan (4), skipped.PresentBytes);
			output.Write (chunkHeader, 0, chunkHeader.Length);
			layout.Copy (piece.SkippedIndex, chunkHeader, piece.Size);
			// The bytes the read held of the chunk, a fact chunk's count, are written as the save has them; the rest are
			// copied from after them.
			output.Write (piece.Inline, 0, piece.Inline.Length);
			source.Position = skipped.Offset + piece.Inline.Length;
			StreamCopy.Copy (source, output, skipped.PresentBytes - piece.Inline.Length, chunk);
			if ((skipped.PresentBytes & 1) == 0)
				continue;

			chunk[0] = 0;
			output.Write (chunk, 0, 1);
		}
	}

	readonly struct WavSavePiece
	{
		public WavSavePiece (string fourCC, byte[] inline, int skippedIndex, long size)
		{
			FourCC = fourCC;
			Inline = inline;
			SkippedIndex = skippedIndex;
			Size = size;
		}

		public string FourCC { get; }

		/// <summary>
		/// The chunk as it is written, header and pad included; or, of one left in the source, the first data bytes, which
		/// are written in place of the source's: a fact chunk's count, and none of any other.
		/// </summary>
		public byte[] Inline { get; }

		public int SkippedIndex { get; }

		public long Size { get; }
	}

	/// <summary>
	/// Saves the WAV file back to its source path.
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
	/// Saves the WAV file back to its source path asynchronously.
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
/// Represents the result of reading a WAV file.
/// </summary>
public readonly struct WavFileReadResult : IEquatable<WavFileReadResult>
{
	/// <summary>
	/// Gets the parsed WAV file, or null if parsing failed.
	/// </summary>
	public WavFile? File { get; }

	/// <summary>
	/// Gets the error message if parsing failed.
	/// </summary>
	public string? Error { get; }

	/// <summary>
	/// Gets whether the parsing was successful.
	/// </summary>
	public bool IsSuccess => File is not null;

	WavFileReadResult (WavFile? file, string? error)
	{
		File = file;
		Error = error;
	}

	/// <summary>
	/// Creates a successful result.
	/// </summary>
	public static WavFileReadResult Success (WavFile file) => new (file, null);

	/// <summary>
	/// Creates a failure result.
	/// </summary>
	public static WavFileReadResult Failure (string error) => new (null, error);

	/// <inheritdoc/>
	public bool Equals (WavFileReadResult other) =>
		ReferenceEquals (File, other.File) && Error == other.Error;

	/// <inheritdoc/>
	public override bool Equals (object? obj) =>
		obj is WavFileReadResult other && Equals (other);

	/// <inheritdoc/>
	public override int GetHashCode () =>
		HashCode.Combine (File, Error);

	/// <summary>
	/// Determines whether two results are equal.
	/// </summary>
	public static bool operator == (WavFileReadResult left, WavFileReadResult right) =>
		left.Equals (right);

	/// <summary>
	/// Determines whether two results are not equal.
	/// </summary>
	public static bool operator != (WavFileReadResult left, WavFileReadResult right) =>
		!left.Equals (right);
}
