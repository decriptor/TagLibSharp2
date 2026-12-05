// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System;
using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using TagLibSharp2.Core;

namespace TagLibSharp2.Ape;

/// <summary>
/// Represents the result of parsing a Monkey's Audio file.
/// </summary>
public readonly struct MonkeysAudioFileReadResult : IEquatable<MonkeysAudioFileReadResult>, ISourceRecorder
{
	/// <summary>
	/// Gets the parsed Monkey's Audio file, or null if parsing failed.
	/// </summary>
	public MonkeysAudioFile? File { get; }

	/// <inheritdoc />
	SourceLength? ISourceRecorder.Source => File?.Source;

	/// <summary>
	/// Gets the error message if parsing failed, or null if successful.
	/// </summary>
	public string? Error { get; }

	/// <summary>
	/// Gets a value indicating whether parsing was successful.
	/// </summary>
	public bool IsSuccess => File is not null && Error is null;

	private MonkeysAudioFileReadResult (MonkeysAudioFile? file, string? error)
	{
		File = file;
		Error = error;
	}

	/// <summary>
	/// Creates a successful parse result.
	/// </summary>
	/// <param name="file">The parsed Monkey's Audio file.</param>
	/// <returns>A successful result containing the file.</returns>
	public static MonkeysAudioFileReadResult Success (MonkeysAudioFile file) => new (file, null);

	/// <summary>
	/// Creates a failed parse result.
	/// </summary>
	/// <param name="error">The error message describing the failure.</param>
	/// <returns>A failed result containing the error.</returns>
	public static MonkeysAudioFileReadResult Failure (string error) => new (null, error);

	/// <inheritdoc/>
	public bool Equals (MonkeysAudioFileReadResult other) =>
		Equals (File, other.File) && Error == other.Error;

	/// <inheritdoc/>
	public override bool Equals (object? obj) =>
		obj is MonkeysAudioFileReadResult other && Equals (other);

	/// <inheritdoc/>
	public override int GetHashCode () => HashCode.Combine (File, Error);

	/// <summary>
	/// Determines whether two results are equal.
	/// </summary>
	public static bool operator == (MonkeysAudioFileReadResult left, MonkeysAudioFileReadResult right) =>
		left.Equals (right);

	/// <summary>
	/// Determines whether two results are not equal.
	/// </summary>
	public static bool operator != (MonkeysAudioFileReadResult left, MonkeysAudioFileReadResult right) =>
		!left.Equals (right);
}

/// <summary>
/// Represents a Monkey's Audio (.ape) file.
/// </summary>
public sealed class MonkeysAudioFile : IMediaFile, IPictureSkippable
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

	private bool _disposed;
	private const int MagicSize = 4;
	private static readonly byte[] Magic = "MAC "u8.ToArray ();

	// Version threshold for format change
	private const int NewFormatVersion = 3980;

	// Descriptor size for new format (≥3.98)
	private const int DescriptorSize = 52;
	private const int HeaderSize = 24;

	// Format flags for old format
	private const int FlagBits8 = 0x0001;
	private const int FlagBits24 = 0x0008;

	// Minimum sizes
	private const int MinOldFormatSize = 4 + 2 + 26; // Magic + version + old header
	private const int MinNewFormatSize = 4 + DescriptorSize + HeaderSize;

	private byte[] _originalData = Array.Empty<byte> ();

	// The audio: the compressed frames, after the descriptor, header, seek table and WAV header data, up to the trailing
	// tags (APEv2, Lyrics3, ID3v1), which are not audio. The bitrate is these bytes over the duration (#285).
	private long _audioStart;
	private long _audioEnd;
	private long _terminatingBytes;

	/// <summary>
	/// Gets the source file path if the file was read from disk.
	/// </summary>
	public string? SourcePath { get; private set; }

	private IFileSystem? _sourceFileSystem;

	private MonkeysAudioFile () { }

	/// <summary>File format version (e.g., 3990 = 3.99)</summary>
	public int Version { get; private set; }

	/// <summary>Sample rate in Hz</summary>
	public int SampleRate { get; private set; }

	/// <summary>Number of audio channels</summary>
	public int Channels { get; private set; }

	/// <summary>Bits per sample (typically 8, 16, or 24)</summary>
	public int BitsPerSample { get; private set; }

	/// <summary>Total number of audio frames</summary>
	public uint TotalFrames { get; private set; }

	/// <summary>Blocks per frame</summary>
	public uint BlocksPerFrame { get; private set; }

	/// <summary>Blocks in final frame</summary>
	public uint FinalFrameBlocks { get; private set; }

	/// <summary>Compression level (1000=Fast, 2000=Normal, 3000=High, 4000=Extra High, 5000=Insane)</summary>
	public int CompressionLevel { get; private set; }

	/// <summary>Audio properties</summary>
	public AudioProperties Properties { get; private set; }

	/// <summary>APEv2 tag (null if not present)</summary>
	public ApeTag? ApeTag { get; private set; }

	// The tag this file's read produced. A save writes it back with the header it had; any other tag is footer-only.
	ApeTag? _readApeTag;

	/// <inheritdoc />
	/// <remarks>
	/// The APEv2 tag. A file with none has a view whose first write creates one, and a write that leaves that tag
	/// empty removes it again, so a save writes no empty tag. Reading the view creates nothing.
	/// </remarks>
	public Tag? Tag => _disposed ? null : CombinedTag.SingleOrView (ApeTag, () => ApeTag,
		_creation ??= new TagCreation (() => new ApeTag (), tag => ApeTag = (ApeTag?)tag));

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
	public MediaFormat Format => MediaFormat.MonkeysAudio;

	/// <summary>
	/// Parse a Monkey's Audio file from byte data.
	/// </summary>
	/// <param name="data">The raw file bytes to parse.</param>
	/// <returns>A result indicating success with the parsed file, or failure with an error message.</returns>
	[SuppressMessage ("Reliability", "CA2000:Dispose objects before losing scope", Justification = "Factory method transfers ownership to caller")]
	public static MonkeysAudioFileReadResult Read (ReadOnlySpan<byte> data) =>
		SourceLength.Recorded (Parse (data), data.Length);

	// The parse of Read without the length it records: a stream reader parses part of the stream and records the
	// stream's length.
	static MonkeysAudioFileReadResult Parse (ReadOnlySpan<byte> data, int tagFloor = 0)
	{
		if (data.Length < MagicSize)
			return MonkeysAudioFileReadResult.Failure ("Invalid Monkey's Audio file: data too short for magic");

		// Verify magic "MAC "
		if (!data[..MagicSize].SequenceEqual (Magic))
			return MonkeysAudioFileReadResult.Failure ("Invalid Monkey's Audio file: missing magic (expected 'MAC ')");

		if (data.Length < MagicSize + 2)
			return MonkeysAudioFileReadResult.Failure ("Invalid Monkey's Audio file: data too short for version");

		var version = BinaryPrimitives.ReadUInt16LittleEndian (data.Slice (MagicSize, 2));

		var file = new MonkeysAudioFile { Version = version };

		if (version >= NewFormatVersion) {
			// New format with descriptor
			var parseResult = ParseNewFormat (data, file);
			if (!parseResult.IsSuccess) {
				file.Dispose ();
				return MonkeysAudioFileReadResult.Failure (parseResult.Error!);
			}
		} else {
			// Old format without descriptor
			var parseResult = ParseOldFormat (data, file);
			if (!parseResult.IsSuccess) {
				file.Dispose ();
				return MonkeysAudioFileReadResult.Failure (parseResult.Error!);
			}
		}

		// Store original data for calculations and rendering
		file._originalData = data.ToArray ();
		file._audioEnd = ApeTagLocation.Locate (data).AudioEnd;

		// Calculate audio properties
		file.CalculateProperties ();

		// Parse APEv2 tag at end of file
		file.ParseApeTag (data, tagFloor);

		return MonkeysAudioFileReadResult.Success (file);
	}

	/// <summary>
	/// Reads the descriptor and header, then the trailing APE tag. Audio bytes stay on disk.
	/// </summary>
	internal static MonkeysAudioFileReadResult Read (Stream stream, string? sourcePath, IFileSystem? fileSystem) =>
		Read (stream, sourcePath, fileSystem, default);

	internal static MonkeysAudioFileReadResult Read (Stream stream, string? sourcePath, IFileSystem? fileSystem, MediaReadOptions options)
	{
		if (!stream.CanSeek && options.SkipPictures)
			return Read (new MemoryStream (StreamBytes.ReadToEnd (stream), writable: false), sourcePath, fileSystem, options);
		if (!stream.CanSeek)
			return Finish (Read (StreamBytes.ReadToEnd (stream)), sourcePath, fileSystem, keepPayload: sourcePath is null);

		stream.Position = 0;
		var prefix = StreamBytes.ReadAtMost (stream, 16);
		if (prefix.Length < MagicSize + 2)
			return Finish (Read (prefix), sourcePath, fileSystem, keepPayload: true);

		var version = BinaryPrimitives.ReadUInt16LittleEndian (prefix.AsSpan (MagicSize, 2));
		int need;
		if (version >= NewFormatVersion) {
			if (prefix.Length < 16)
				return MonkeysAudioFileReadResult.Failure ("Invalid Monkey's Audio file: truncated descriptor");
			var descriptor = BinaryPrimitives.ReadUInt32LittleEndian (prefix.AsSpan (8, 4));
			need = (int)Math.Min (DescriptorEnd (descriptor), int.MaxValue);
			if (need < MinNewFormatSize)
				need = MinNewFormatSize;
		} else {
			need = MinOldFormatSize;
		}

		if (need > 1024 * 1024)
			return MonkeysAudioFileReadResult.Failure ("Invalid Monkey's Audio file: header is too large");

		byte[] header;
		if (need <= prefix.Length) {
			header = prefix.AsSpan (0, need).ToArray ();
		} else {
			var rest = StreamBytes.ReadAtMost (stream, need - prefix.Length);
			header = new byte[prefix.Length + rest.Length];
			prefix.CopyTo (header, 0);
			rest.CopyTo (header, prefix.Length);
		}

		var found = ApeTagTail.TryRead (stream, options.SkipPictures, out var tag, out var tagAt);
		if (tagAt < header.Length)
			return Mark (Finish (Read (ReadWhole (stream)), sourcePath, fileSystem, keepPayload: sourcePath is null), options);

		return Mark (Finish (SourceLength.Recorded (Parse (Join (header, tag), header.Length), stream.Length), sourcePath, fileSystem, keepPayload: false, audioEnd: ApeTagTail.AudioEnd (stream, found, tagAt)), options);
	}

	static MonkeysAudioFileReadResult Mark (MonkeysAudioFileReadResult parsed, MediaReadOptions options)
	{
		if (options.SkipPictures && parsed.IsSuccess && parsed.File is not null) {
			parsed.File.MarkPicturesSkipped ();
		}

		return parsed;
	}

	static byte[] ReadWhole (Stream stream)
	{
		stream.Position = 0;
		return StreamBytes.ReadToEnd (stream);
	}

	static byte[] Join (byte[] left, byte[] right)
	{
		if (right.Length == 0)
			return left;
		var combined = new byte[left.Length + right.Length];
		left.CopyTo (combined, 0);
		right.CopyTo (combined, left.Length);
		return combined;
	}

	static MonkeysAudioFileReadResult Finish (
		MonkeysAudioFileReadResult result,
		string? sourcePath,
		IFileSystem? fileSystem,
		bool keepPayload,
		long? audioEnd = null)
	{
		if (!result.IsSuccess || result.File is null)
			return result;

		result.File.SourcePath = sourcePath;
		result.File._sourceFileSystem = fileSystem;
		if (!keepPayload) {
			if (audioEnd is long end)
				result.File._audioEnd = end;
			result.File._originalData = [];
			result.File.CalculateProperties ();
		}

		return result;
	}

	/// <summary>
	/// Attempts to read a Monkey's Audio file from binary data.
	/// </summary>
	/// <param name="data">The file data.</param>
	/// <param name="file">When successful, contains the parsed file.</param>
	/// <returns>True if parsing succeeded; otherwise, false.</returns>
	public static bool TryRead (ReadOnlySpan<byte> data, out MonkeysAudioFile? file)
	{
		var result = Read (data);
		file = result.File;
		return result.IsSuccess;
	}

	/// <summary>
	/// Attempts to read a Monkey's Audio file from binary data.
	/// </summary>
	/// <param name="data">The file data.</param>
	/// <param name="file">When successful, contains the parsed file.</param>
	/// <returns>True if parsing succeeded; otherwise, false.</returns>
	public static bool TryRead (BinaryData data, out MonkeysAudioFile? file) =>
		TryRead (data.Span, out file);

	/// <summary>
	/// Checks if the data appears to be a valid Monkey's Audio file without fully parsing it.
	/// </summary>
	/// <param name="data">The data to check.</param>
	/// <returns>True if the data starts with "MAC " magic bytes.</returns>
	public static bool IsValidFormat (ReadOnlySpan<byte> data)
	{
		// Need at least 4 bytes for magic
		if (data.Length < 4)
			return false;

		// Check for "MAC " magic
		return data[0] == 'M' && data[1] == 'A' && data[2] == 'C' && data[3] == ' ';
	}

	// Where the APE header ends: the descriptor size, a uint from the file, and the header after it. Both reads take their
	// bounds from this, as a long, so a size with its high bit set is past the data, never a negative offset (#297).
	private static long DescriptorEnd (uint descriptorBytes) => (long)descriptorBytes + HeaderSize;

	private static ParseResult ParseNewFormat (ReadOnlySpan<byte> data, MonkeysAudioFile file)
	{
		// Minimum size check for new format
		if (data.Length < MinNewFormatSize)
			return ParseResult.Failure ("File too short for new format APE header");

		// APE_DESCRIPTOR layout (starts at byte 0):
		// [0-3]   Magic "MAC "
		// [4-5]   Version
		// [6-7]   Padding
		// [8-11]  nDescriptorBytes (size of descriptor = offset where header starts)
		// [12-15] nHeaderBytes
		// [16-19] nSeekTableBytes
		// [20-23] nWaveHeaderDataBytes
		// [24-27] nAudioDataBytes
		// [28-31] nAudioDataBytesHigh
		// [32-35] nTerminatingDataBytes
		// [36-51] MD5 (16 bytes)

		// Read descriptor size (this is the offset where header begins)
		var descriptorBytes = BinaryPrimitives.ReadUInt32LittleEndian (data.Slice (8, 4));

		// Ensure we can read the header
		if (data.Length < DescriptorEnd (descriptorBytes))
			return ParseResult.Failure ("File too short for APE header");

		// APE_HEADER starts at descriptorBytes offset (absolute from file start)
		var headerStart = (int)descriptorBytes;

		// [2] compression type
		file.CompressionLevel = BinaryPrimitives.ReadUInt16LittleEndian (data.Slice (headerStart, 2));

		// [2] format flags (skip)

		// [4] blocks per frame
		file.BlocksPerFrame = BinaryPrimitives.ReadUInt32LittleEndian (data.Slice (headerStart + 4, 4));

		// [4] final frame blocks
		file.FinalFrameBlocks = BinaryPrimitives.ReadUInt32LittleEndian (data.Slice (headerStart + 8, 4));

		// [4] total frames
		file.TotalFrames = BinaryPrimitives.ReadUInt32LittleEndian (data.Slice (headerStart + 12, 4));

		// [2] bits per sample
		file.BitsPerSample = BinaryPrimitives.ReadUInt16LittleEndian (data.Slice (headerStart + 16, 2));

		// [2] channels
		file.Channels = BinaryPrimitives.ReadUInt16LittleEndian (data.Slice (headerStart + 18, 2));

		// [4] sample rate
		file.SampleRate = Rates.SampleRate (BinaryPrimitives.ReadUInt32LittleEndian (data.Slice (headerStart + 20, 4)));

		// The frames follow the descriptor, the header, the seek table and the WAV header data, and the terminating
		// data follows them.
		file._audioStart = (long)descriptorBytes
			+ BinaryPrimitives.ReadUInt32LittleEndian (data.Slice (12, 4))
			+ BinaryPrimitives.ReadUInt32LittleEndian (data.Slice (16, 4))
			+ BinaryPrimitives.ReadUInt32LittleEndian (data.Slice (20, 4));
		file._terminatingBytes = BinaryPrimitives.ReadUInt32LittleEndian (data.Slice (32, 4));

		return ParseResult.Success ();
	}

	private static ParseResult ParseOldFormat (ReadOnlySpan<byte> data, MonkeysAudioFile file)
	{
		if (data.Length < MinOldFormatSize)
			return ParseResult.Failure ("File too short for old format APE header");

		var offset = MagicSize + 2; // After magic and version

		// APE_HEADER_OLD format (per MAC SDK source):
		// [0-1] compression type
		file.CompressionLevel = BinaryPrimitives.ReadUInt16LittleEndian (data.Slice (offset, 2));
		offset += 2;

		// [2-3] format flags
		var formatFlags = BinaryPrimitives.ReadUInt16LittleEndian (data.Slice (offset, 2));
		offset += 2;

		// [4-5] channels
		file.Channels = BinaryPrimitives.ReadUInt16LittleEndian (data.Slice (offset, 2));
		offset += 2;

		// [6-9] sample rate
		file.SampleRate = Rates.SampleRate (BinaryPrimitives.ReadUInt32LittleEndian (data.Slice (offset, 4)));
		offset += 4;

		// [10-13] header bytes (skip)
		offset += 4;

		// [14-17] terminating bytes
		file._terminatingBytes = BinaryPrimitives.ReadUInt32LittleEndian (data.Slice (offset, 4));
		offset += 4;

		// [18-21] total frames
		file.TotalFrames = BinaryPrimitives.ReadUInt32LittleEndian (data.Slice (offset, 4));
		offset += 4;

		// [22-25] final frame blocks
		file.FinalFrameBlocks = BinaryPrimitives.ReadUInt32LittleEndian (data.Slice (offset, 4));

		// Bits per sample is derived from format flags, not stored directly
		if ((formatFlags & FlagBits8) != 0)
			file.BitsPerSample = 8;
		else if ((formatFlags & FlagBits24) != 0)
			file.BitsPerSample = 24;
		else
			file.BitsPerSample = 16; // Default

		// The fixed header ends the fields read here. The optional peak level, seek table and WAV header data that follow
		// are a few hundred bytes, left in the audio for these old versions.
		file._audioStart = offset + 4;

		// BlocksPerFrame calculated based on version and compression per APE spec
		file.BlocksPerFrame = CalculateOldFormatBlocksPerFrame (file.Version, file.CompressionLevel);

		return ParseResult.Success ();
	}

	private static uint CalculateOldFormatBlocksPerFrame (int version, int compressionLevel)
	{
		// Not stored before 3.98. 3.95+ is 73728*4; 3.90+ and Extra High from 3.80 are 73728; else 9216.
		if (version >= 3950)
			return 73728 * 4;
		if (version >= 3900 || (version >= 3800 && compressionLevel >= 4000))
			return 73728;
		return 9216;
	}

	private void CalculateProperties ()
	{
		if (SampleRate <= 0 || TotalFrames == 0) {
			Properties = default;
			return;
		}

		// Total samples = (TotalFrames - 1) * BlocksPerFrame + FinalFrameBlocks
		var totalBlocks = (TotalFrames > 0)
			? (ulong)(TotalFrames - 1) * BlocksPerFrame + FinalFrameBlocks
			: 0UL;

		var durationSeconds = (double)totalBlocks / SampleRate;
		var duration = Durations.FromSeconds (durationSeconds);

		// The bitrate is the audio over the duration, never the file: tags and pictures are not audio (#285)
		var bitrate = 0;
		var audioBytes = _audioEnd - _terminatingBytes - _audioStart;
		if (audioBytes > 0 && durationSeconds > 0)
			bitrate = Rates.Kbps (audioBytes * 8 / durationSeconds);

		// AudioProperties: duration, bitrate, sampleRate, bitsPerSample, channels, codec
		Properties = new AudioProperties (
			duration,
			bitrate,
			SampleRate,
			BitsPerSample,
			Channels,
			"Monkey's Audio"
		);
	}

	// A stream read passes the length of the header bytes in front of the tail it read (ApeTag.Parse floor, #242).
	private void ParseApeTag (ReadOnlySpan<byte> data, int tagFloor)
	{
		// APEv2 tag is at end of file, look for footer
		var result = ApeTag.Parse (data, tagFloor);
		if (result.IsSuccess) {
			ApeTag = result.Tag;
			_readApeTag = result.Tag;
		}
	}

	byte[] ApeTagBytes () => ApeTag.RenderForSave (ApeTag, _readApeTag, defaultHeader: false).ToArray ();

	// A save writes no APE tag that holds nothing (#258). After a successful one over the source the file holds no tag,
	// so the tag the object holds, kept for a caller who holds it (review 2 B1), is no longer the tag read: a value set
	// next is written with the layout of a tag this file did not read (footer only), as a fresh read's view writes it.
	// After a save elsewhere the object still describes its source, whose tag it emptied, and keeps the read layout
	// (contract suite round 3, R1).
	// After a read with no source, the source is the file the save wrote over when it held the bytes the object
	// describes (#280). After a save over the source, an object that holds the file's bytes, read from a path or from
	// data, keeps the bytes it wrote in place of the ones it read.
	FileWriteResult Saved (FileWriteResult result, string path, IFileSystem? fileSystem, string? source, byte[]? written = null)
	{
		if (!result.IsSuccess)
			return Source.Saved (result);
		_creation?.Settle ([ApeTag]);
		// Asked at most once: under another spelling of the source's path the answer reads both files.
		bool? over = null;
		bool WroteOver () => over ??= SavedOverSource.WroteOver (SourcePath, _sourceFileSystem ?? fileSystem, source, path, fileSystem);
		// A save that wrote the bytes held has nothing to take, and reads nothing back.
		if (written is not null && _originalData.Length > 0 && !written.AsSpan ().SequenceEqual (_originalData) && WroteOver ())
			_originalData = written;
		if (((ApeTag is { StoresNothing: true } && _readApeTag is not null) || _creation?.Holds (ApeTag) == true) && WroteOver ()) {
			if (ApeTag is { StoresNothing: true })
				_readApeTag = null;
			_creation?.Written ();
		}

		return Source.Saved (result);
	}

	/// <summary>
	/// Ensures an APE tag exists, creating one if necessary.
	/// </summary>
	public ApeTag EnsureApeTag ()
	{
		ApeTag ??= new ApeTag ();
		return ApeTag;
	}

	/// <summary>
	/// Removes the APE tag.
	/// </summary>
	public void RemoveApeTag ()
	{
		ApeTag = null;
	}

	/// <summary>
	/// Renders the file to a byte array.
	/// </summary>
	public byte[] Render (ReadOnlySpan<byte> originalData)
	{
		var rendered = RenderBytes (originalData);
		_creation?.Settle ([ApeTag]);
		return rendered;
	}

	byte[] RenderBytes (ReadOnlySpan<byte> originalData)
	{
		byte[] tagData = ApeTagBytes ();
		var location = ApeTagLocation.Locate (originalData);
		return ApeTagLocation.Rewrite (originalData, location, tagData);
	}

	// ===== File I/O =====

	/// <summary>
	/// Read a Monkey's Audio file from disk.
	/// </summary>
	public static MonkeysAudioFileReadResult ReadFromFile (string path, IFileSystem? fileSystem = null)
	{
		var fs = fileSystem ?? DefaultFileSystem.Instance;
		var readResult = FileHelper.SafeReadAllBytes (path, fs);
		if (!readResult.IsSuccess)
			return MonkeysAudioFileReadResult.Failure ($"Failed to read file: {readResult.Error}");

		var result = Read (readResult.Data!.Value.Span);
		if (result.IsSuccess) {
			result.File!.SourcePath = path;
			result.File._sourceFileSystem = fs;
		}
		return result;
	}

	/// <summary>
	/// Read a Monkey's Audio file from disk asynchronously.
	/// </summary>
	public static async Task<MonkeysAudioFileReadResult> ReadFromFileAsync (
		string path,
		IFileSystem? fileSystem = null,
		CancellationToken cancellationToken = default)
	{
		var fs = fileSystem ?? DefaultFileSystem.Instance;
		var readResult = await FileHelper.SafeReadAllBytesAsync (path, fs, cancellationToken).ConfigureAwait (false);
		if (!readResult.IsSuccess)
			return MonkeysAudioFileReadResult.Failure ($"Failed to read file: {readResult.Error}");

		var result = Read (readResult.Data!.Value.Span);
		if (result.IsSuccess) {
			result.File!.SourcePath = path;
			result.File._sourceFileSystem = fs;
		}
		return result;
	}

	/// <summary>
	/// Save the file to a new path using the provided original data.
	/// </summary>
	/// <param name="path">The file path to save to.</param>
	/// <param name="originalData">The bytes of the file this object was read from, or of a file it has saved since; the
	/// payload is taken from them. Bytes of any other length fail with a result, and nothing is written.</param>
	/// <param name="fileSystem">Optional file system abstraction.</param>
	/// <returns>The result of the write operation.</returns>
	public FileWriteResult SaveToFile (string path, ReadOnlySpan<byte> originalData, IFileSystem? fileSystem = null)
	{
		if (PictureSkip.Refuse (this) is { } denied)
			return denied;

		if (Source.Refuse ("Monkey's Audio", originalData.Length) is { } mismatch)
			return mismatch;

		var fs = fileSystem ?? _sourceFileSystem ?? DefaultFileSystem.Instance;
		var rendered = RenderBytes (originalData);
		var source = SavedOverSource.SourceFor (SourcePath, path, fs, originalData);
		return Saved (AtomicFileWriter.Write (path, rendered, fs), path, fs, source, rendered);
	}

	/// <summary>
	/// Save the file to a new path using internally stored data.
	/// </summary>
	/// <remarks>
	/// When the audio was left on disk, copies it from <see cref="SourcePath"/> and writes the current APE tag.
	/// A file read from a byte array still renders from memory.
	/// </remarks>
	public FileWriteResult SaveToFile (string path, IFileSystem? fileSystem = null)
	{
		if (PictureSkip.Refuse (this) is { } denied)
			return denied;
		var fs = fileSystem ?? _sourceFileSystem;
		if (_originalData.Length > 0)
			return SaveToFile (path, _originalData, fs);
		if (SourcePath is not { Length: > 0 })
			return FileWriteResult.Failure ("No source path available. File was not read from disk.");

		return Saved (ApeTagLocation.WriteFromSource (SourcePath, path, fs, ApeTagBytes), path, fs, SourcePath);
	}

	/// <summary>
	/// Save the file back to its source path.
	/// </summary>
	public FileWriteResult SaveToFile (IFileSystem? fileSystem = null)
	{
		if (PictureSkip.Refuse (this) is { } denied)
			return denied;
		if (string.IsNullOrEmpty (SourcePath))
			return FileWriteResult.Failure ("No source path available. Use SaveToFile(path) instead.");

		return SaveToFile (SourcePath!, fileSystem);
	}

	/// <summary>
	/// Save the file asynchronously using the provided original data.
	/// </summary>
	/// <param name="path">The file path to save to.</param>
	/// <param name="originalData">The bytes of the file this object was read from, or of a file it has saved since; the
	/// payload is taken from them. Bytes of any other length fail with a result, and nothing is written.</param>
	/// <param name="fileSystem">Optional file system abstraction.</param>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>The result of the write operation.</returns>
	public async Task<FileWriteResult> SaveToFileAsync (
		string path,
		ReadOnlyMemory<byte> originalData,
		IFileSystem? fileSystem = null,
		CancellationToken cancellationToken = default)
	{
		if (PictureSkip.Refuse (this) is { } denied)
			return denied;

		if (Source.Refuse ("Monkey's Audio", originalData.Length) is { } mismatch)
			return mismatch;
		if (cancellationToken.IsCancellationRequested)
			return FileWriteResult.Failure ("Operation was cancelled");

		var fs = fileSystem ?? _sourceFileSystem ?? DefaultFileSystem.Instance;
		var rendered = RenderBytes (originalData.Span);
		var source = SavedOverSource.SourceFor (SourcePath, path, fs, originalData.Span);
		return Saved (await AtomicFileWriter.WriteAsync (path, rendered, fs, cancellationToken).ConfigureAwait (false), path, fs, source, rendered);
	}

	/// <summary>
	/// Save the file asynchronously using internally stored data.
	/// </summary>
	/// <remarks>
	/// When the audio was left on disk, copies it from <see cref="SourcePath"/> and writes the current APE tag.
	/// A source that cannot be opened is reported before cancellation. A token that is already cancelled returns before the destination is replaced.
	/// The copy itself runs to completion.
	/// </remarks>
	public Task<FileWriteResult> SaveToFileAsync (
		string path,
		IFileSystem? fileSystem = null,
		CancellationToken cancellationToken = default)
	{
		if (PictureSkip.Refuse (this) is { } denied)
			return Task.FromResult (denied);
		var fs = fileSystem ?? _sourceFileSystem;
		if (_originalData.Length > 0)
			return SaveToFileAsync (path, _originalData, fs, cancellationToken);
		if (SourcePath is not { Length: > 0 })
			return Task.FromResult (FileWriteResult.Failure ("No source path available. File was not read from disk."));

		return Task.FromResult (Saved (ApeTagLocation.WriteFromSource (SourcePath, path, fs, ApeTagBytes, cancellationToken), path, fs, SourcePath));
	}

	/// <summary>
	/// Save the file back to its source path asynchronously.
	/// </summary>
	public async Task<FileWriteResult> SaveToFileAsync (
		IFileSystem? fileSystem = null,
		CancellationToken cancellationToken = default)
	{
		if (PictureSkip.Refuse (this) is { } denied)
			return denied;
		if (string.IsNullOrEmpty (SourcePath))
			return FileWriteResult.Failure ("No source path available. Use SaveToFileAsync(path) instead.");

		return await SaveToFileAsync (SourcePath!, fileSystem, cancellationToken).ConfigureAwait (false);
	}

	/// <summary>
	/// Releases resources held by this instance.
	/// </summary>
	public void Dispose ()
	{
		if (_disposed)
			return;

		ApeTag = null;
		_readApeTag = null;
		Properties = default;
		_originalData = Array.Empty<byte> ();
		SourcePath = null;
		_sourceFileSystem = null;
		_disposed = true;
	}

	private readonly struct ParseResult
	{
		public bool IsSuccess { get; }
		public string? Error { get; }

		private ParseResult (bool success, string? error)
		{
			IsSuccess = success;
			Error = error;
		}

		public static ParseResult Success () => new (true, null);
		public static ParseResult Failure (string error) => new (false, error);
	}
}
