// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System;
using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using TagLibSharp2.Ape;
using TagLibSharp2.Core;

namespace TagLibSharp2.WavPack;

/// <summary>
/// Represents the result of parsing a WavPack file.
/// </summary>
public readonly struct WavPackFileReadResult : IEquatable<WavPackFileReadResult>, ISourceRecorder
{
	/// <summary>
	/// Gets the parsed WavPack file, or null if parsing failed.
	/// </summary>
	public WavPackFile? File { get; }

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

	private WavPackFileReadResult (WavPackFile? file, string? error)
	{
		File = file;
		Error = error;
	}

	/// <summary>
	/// Creates a successful parse result.
	/// </summary>
	/// <param name="file">The parsed WavPack file.</param>
	/// <returns>A successful result containing the file.</returns>
	public static WavPackFileReadResult Success (WavPackFile file) => new (file, null);

	/// <summary>
	/// Creates a failed parse result.
	/// </summary>
	/// <param name="error">The error message describing the failure.</param>
	/// <returns>A failed result containing the error.</returns>
	public static WavPackFileReadResult Failure (string error) => new (null, error);

	/// <inheritdoc/>
	public bool Equals (WavPackFileReadResult other) =>
		Equals (File, other.File) && Error == other.Error;

	/// <inheritdoc/>
	public override bool Equals (object? obj) =>
		obj is WavPackFileReadResult other && Equals (other);

	/// <inheritdoc/>
	public override int GetHashCode () => HashCode.Combine (File, Error);

	/// <summary>
	/// Determines whether two results are equal.
	/// </summary>
	public static bool operator == (WavPackFileReadResult left, WavPackFileReadResult right) =>
		left.Equals (right);

	/// <summary>
	/// Determines whether two results are not equal.
	/// </summary>
	public static bool operator != (WavPackFileReadResult left, WavPackFileReadResult right) =>
		!left.Equals (right);
}

/// <summary>
/// Represents a WavPack (.wv) file.
/// </summary>
public sealed class WavPackFile : IMediaFile, IPictureSkippable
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
	private const int BlockHeaderSize = 32;

	// 0x100 and later is the 32-byte block header. Older files are RIFF/WAVE.
	private const int LegacyHeaderVersion = 0x100;

	// Version 1 is ckID + ckSize + version. Version 2 adds the bits field.
	// Version 3 adds flags and shift, then the sample count at offset 16.
	private const int LegacyV1HeaderBytes = 10;
	private const int LegacyV2HeaderBytes = 12;
	private const int LegacyV3HeaderBytes = 20;

	// Each chunk before "data" is skipped only up to this size. The data chunk may
	// start further in. The audio payload is not loaded. MediaFile uses the same cap.
	internal const int MaxRiffChunkSkip = 1024 * 1024;

	private static readonly byte[] Magic = "wvpk"u8.ToArray ();

	// Standard sample rate table (index 15 = custom rate stored in metadata sub-block 0x27)
	private static readonly int[] SampleRateTable = [
		6000, 8000, 9600, 11025, 12000, 16000, 22050, 24000,
		32000, 44100, 48000, 64000, 88200, 96000, 192000
	];

	// Metadata sub-block IDs (bits 4-0 of the ID byte)
	// Note: bit 5 (0x20) is the "optional data" flag, not part of the ID
	private const byte MetaIdSampleRate = 0x07; // Custom sample rate (appears as 0x27 with optional flag)
	private const byte MetaIdChannelInfo = 0x0D; // Multi-channel info

	private byte[] _originalData = Array.Empty<byte> ();

	// The audio: the blocks from the first block header to the trailing tags (APEv2, Lyrics3, ID3v1), which are not audio.
	// The WavPack file format has no bitrate field, so the bitrate is these bytes over the duration (#285).
	private long _audioStart;
	private long _audioEnd;

	/// <summary>
	/// Gets the source file path if the file was read from disk.
	/// </summary>
	public string? SourcePath { get; private set; }

	private IFileSystem? _sourceFileSystem;

	private WavPackFile () { }

	/// <summary>WavPack format version</summary>
	public int Version { get; private set; }

	/// <summary>Block size in bytes (excluding first 8 bytes of header)</summary>
	public uint BlockSize { get; private set; }

	/// <summary>Sample rate in Hz</summary>
	public int SampleRate { get; private set; }

	/// <summary>Number of audio channels</summary>
	public int Channels { get; private set; }

	/// <summary>Bits per sample</summary>
	public int BitsPerSample { get; private set; }

	/// <summary>Total samples in file</summary>
	public uint TotalSamples { get; private set; }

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
	public MediaFormat Format => MediaFormat.WavPack;

	/// <summary>
	/// Parse a WavPack file from byte data.
	/// </summary>
	/// <param name="data">The raw file bytes to parse.</param>
	/// <returns>A result indicating success with the parsed file, or failure with an error message.</returns>
	[SuppressMessage ("Reliability", "CA2000:Dispose objects before losing scope", Justification = "Factory method transfers ownership to caller")]
	public static WavPackFileReadResult Read (ReadOnlySpan<byte> data) =>
		SourceLength.Recorded (Parse (data), data.Length);

	// The parse of Read without the length it records: a stream reader parses part of the stream and records the
	// stream's length.
	static WavPackFileReadResult Parse (ReadOnlySpan<byte> data, int tagFloor = 0)
	{
		if (data.Length < MagicSize)
			return WavPackFileReadResult.Failure ("Invalid WavPack file: data too short for magic");

		if (!TryLocateBlock (data, out var blockOffset, out var fmt, out var dataChunkSize, out var sawDataChunk))
			return WavPackFileReadResult.Failure ("Invalid WavPack file: missing magic (expected 'wvpk')");

		var block = data.Slice (blockOffset);
		if (block.Length < LegacyV1HeaderBytes)
			return WavPackFileReadResult.Failure ("Invalid WavPack file: data too short for block header");

		var file = new WavPackFile ();

		// Parse block header
		// [4-7] Block size
		file.BlockSize = BinaryPrimitives.ReadUInt32LittleEndian (block.Slice (4, 4));

		// [8-9] Version
		file.Version = BinaryPrimitives.ReadUInt16LittleEndian (block.Slice (8, 2));

		if (file.Version >= LegacyHeaderVersion) {
			if (block.Length < BlockHeaderSize) {
				file.Dispose ();
				return WavPackFileReadResult.Failure ("Invalid WavPack file: data too short for block header");
			}

			// The block size counts the block after its first 8 bytes, and the header takes 24 of them. A smaller size
			// is no block, and its header fields are not the stream's: the properties are unknown (#201).
			if (HoldsBlockHeader (file.BlockSize))
				ApplyBlockHeader (file, block);
		} else if (!ApplyLegacyHeader (file, block, fmt, sawDataChunk, dataChunkSize)) {
			file.Dispose ();
			return WavPackFileReadResult.Failure ("Invalid WavPack file: data too short for block header");
		}

		// Store original data
		file._originalData = data.ToArray ();
		file._audioStart = blockOffset;
		file._audioEnd = ApeTagLocation.Locate (data).AudioEnd;

		// Calculate audio properties
		file.CalculateProperties ();

		// Parse APEv2 tag at end of file
		file.ParseApeTag (data, tagFloor);

		return WavPackFileReadResult.Success (file);
	}

	static void ApplyBlockHeader (WavPackFile file, ReadOnlySpan<byte> block)
	{
		// [12-15] Total samples
		file.TotalSamples = SampleCount (BinaryPrimitives.ReadUInt32LittleEndian (block.Slice (12, 4)));

		// [24-27] Flags
		var flags = BinaryPrimitives.ReadUInt32LittleEndian (block.Slice (24, 4));

		// Parse flags
		// Bits 0-1: bytes per sample - 1
		var bytesPerSample = (int)((flags & 0x3) + 1);
		file.BitsPerSample = bytesPerSample * 8;

		// Bit 2: mono
		var isMono = (flags & 0x4) != 0;
		file.Channels = isMono ? 1 : 2;

		// Bits 23-26: sample rate index (0-14 = table lookup, 15 = custom)
		var sampleRateIndex = (int)((flags >> 23) & 0xF);
		if (sampleRateIndex < SampleRateTable.Length) {
			file.SampleRate = SampleRateTable[sampleRateIndex];
		} else {
			// Custom sample rate - parse from metadata sub-block 0x27
			file.SampleRate = ParseCustomSampleRate (block) ?? 44100;
		}

		// Check for multi-channel configuration
		// Bit 10: false stereo (decorrelation disabled)
		// For multi-channel, we need to parse metadata sub-block 0x0D
		var channelCount = ParseMultiChannelCount (block);
		if (channelCount > 0) {
			file.Channels = channelCount;
		}

		// DSD_FLAG: the rate index is the combined byte rate. libwavpack reports
		// one 8-bit sample per stored sample at byteRate * 8 / channel.
		if ((flags & 0x80000000) != 0 && file.Channels > 0 && file.SampleRate > 0)
			file.SampleRate = file.SampleRate * 8 / file.Channels;
	}

	/// <summary>
	/// Reads the first block header and the trailing APE tag. Later blocks stay on disk.
	/// </summary>
	internal static WavPackFileReadResult Read (Stream stream, string? sourcePath, IFileSystem? fileSystem) =>
		Read (stream, sourcePath, fileSystem, default);

	internal static WavPackFileReadResult Read (Stream stream, string? sourcePath, IFileSystem? fileSystem, MediaReadOptions options)
	{
		if (!stream.CanSeek && options.SkipPictures)
			return Read (new MemoryStream (StreamBytes.ReadToEnd (stream), writable: false), sourcePath, fileSystem, options);
		if (!stream.CanSeek)
			return Finish (Read (StreamBytes.ReadToEnd (stream)), sourcePath, fileSystem, keepPayload: sourcePath is null);

		stream.Position = 0;
		var header = StreamBytes.ReadAtMost (stream, BlockHeaderSize);
		if (IsRiffWave (header))
			return ReadRiffWrapped (stream, sourcePath, fileSystem, options);

		if (header.Length < BlockHeaderSize)
			return Finish (Read (header), sourcePath, fileSystem, keepPayload: true);

		var blockSize = BinaryPrimitives.ReadUInt32LittleEndian (header.AsSpan (4, 4));
		var block = ReadFirstBlock (stream, header, blockSize);
		var found = ApeTagTail.TryRead (stream, options.SkipPictures, out var tag, out var tagAt);
		if (tagAt < block.Length)
			return Mark (Finish (Read (ReadWhole (stream)), sourcePath, fileSystem, keepPayload: sourcePath is null), options);

		return Mark (Finish (SourceLength.Recorded (Parse (Join (block, tag), block.Length), stream.Length), sourcePath, fileSystem, keepPayload: false, audioEnd: ApeTagTail.AudioEnd (stream, found, tagAt)), options);
	}

	static WavPackFileReadResult Mark (WavPackFileReadResult result, MediaReadOptions options)
	{
		if (options.SkipPictures && result.IsSuccess && result.File is not null) {
			result.File.MarkPicturesSkipped ();
		}

		return result;
	}

	static byte[] ReadWhole (Stream stream)
	{
		stream.Position = 0;
		return StreamBytes.ReadToEnd (stream);
	}

	// Whether a version 4 block size can hold the 32-byte block header: the size counts the bytes after its first 8.
	static bool HoldsBlockHeader (uint blockSize) => blockSize >= BlockHeaderSize - 8;

	static byte[] ReadFirstBlock (Stream stream, byte[] header, uint blockSize)
	{
		// A size too small to hold the block header still has the header's 32 bytes read, as a read of the whole file
		// sees them; the parse then reads no properties from them (#201).
		var total = 8L + (HoldsBlockHeader (blockSize) ? blockSize : BlockHeaderSize - 8);
		if (total <= header.Length)
			return header.AsSpan (0, (int)Math.Min (header.Length, Math.Max (total, 0))).ToArray ();
		if (total <= 64 * 1024) {
			var rest = StreamBytes.ReadAtMost (stream, (int)(total - header.Length));
			return Join (header, rest);
		}

		// The audio bitstream lives in this block. Keep small metadata sub-blocks and seek over the rest.
		using var kept = new MemoryStream ();
		kept.Write (header, 0, Math.Min (header.Length, BlockHeaderSize));
		var end = Math.Min (stream.Length, total);
		stream.Position = BlockHeaderSize;
		while (stream.Position + 2 <= end) {
			var idByte = StreamBytes.ReadAtMost (stream, 1);
			if (idByte.Length == 0)
				break;
			var large = (idByte[0] & 0x80) != 0;
			var sizeRaw = StreamBytes.ReadAtMost (stream, large ? 3 : 1);
			if (sizeRaw.Length != (large ? 3 : 1))
				break;
			var words = large
				? sizeRaw[0] | (sizeRaw[1] << 8) | (sizeRaw[2] << 16)
				: sizeRaw[0];
			var dataBytes = (long)words * 2;
			var actualId = (byte)(idByte[0] & 0x1F);
			var bitstream = actualId is 0x0A or 0x0B or 0x0C or 0x0E;
			if (bitstream || dataBytes > 4096) {
				StreamBytes.Skip (stream, dataBytes);
				continue;
			}

			var data = StreamBytes.ReadAtMost (stream, (int)dataBytes);
			StreamBytes.Append (kept, idByte);
			StreamBytes.Append (kept, sizeRaw);
			StreamBytes.Append (kept, data);
		}

		var bytes = kept.ToArray ();
		if (bytes.Length >= 8)
			BinaryPrimitives.WriteUInt32LittleEndian (bytes.AsSpan (4), (uint)(bytes.Length - 8));
		return bytes;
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

	// audioStart, audioEnd: where the audio is in the file, for a read that parsed a window of it (null: the parse's own).
	static WavPackFileReadResult Finish (WavPackFileReadResult result, string? sourcePath, IFileSystem? fileSystem, bool keepPayload, long? audioStart = null, long? audioEnd = null)
	{
		if (!result.IsSuccess || result.File is null)
			return result;

		result.File.SourcePath = sourcePath;
		result.File._sourceFileSystem = fileSystem;
		if (!keepPayload) {
			if (audioStart is long start)
				result.File._audioStart = start;
			if (audioEnd is long end)
				result.File._audioEnd = end;
			result.File._originalData = [];
			result.File.CalculateProperties ();
		}

		return result;
	}

	/// <summary>
	/// Attempts to read a WavPack file from binary data.
	/// </summary>
	/// <param name="data">The file data.</param>
	/// <param name="file">When successful, contains the parsed file.</param>
	/// <returns>True if parsing succeeded; otherwise, false.</returns>
	public static bool TryRead (ReadOnlySpan<byte> data, out WavPackFile? file)
	{
		var result = Read (data);
		file = result.File;
		return result.IsSuccess;
	}

	/// <summary>
	/// Attempts to read a WavPack file from binary data.
	/// </summary>
	/// <param name="data">The file data.</param>
	/// <param name="file">When successful, contains the parsed file.</param>
	/// <returns>True if parsing succeeded; otherwise, false.</returns>
	public static bool TryRead (BinaryData data, out WavPackFile? file) =>
		TryRead (data.Span, out file);

	/// <summary>
	/// Checks if the data appears to be a valid WavPack file without fully parsing it.
	/// </summary>
	/// <param name="data">The data to check.</param>
	/// <returns>True when the bytes start with "wvpk", or are RIFF/WAVE whose data chunk starts with "wvpk".</returns>
	public static bool IsValidFormat (ReadOnlySpan<byte> data) =>
		TryLocateBlock (data, out _, out _, out _, out _);

	static WavPackFileReadResult ReadRiffWrapped (Stream stream, string? sourcePath, IFileSystem? fileSystem, MediaReadOptions options = default)
	{
		stream.Position = 0;
		if (!TryCopyRiffWavPackHeader (stream, out var window, out var dataStart))
			return WavPackFileReadResult.Failure ("Invalid WavPack file: missing magic (expected 'wvpk')");

		var found = ApeTagTail.TryRead (stream, options.SkipPictures, out var tag, out var tagAt);
		if (tagAt < window.Length)
			return Mark (Finish (Read (ReadWhole (stream)), sourcePath, fileSystem, keepPayload: sourcePath is null), options);

		return Mark (Finish (SourceLength.Recorded (Parse (Join (window, tag), window.Length), stream.Length), sourcePath, fileSystem, keepPayload: false, audioStart: dataStart, audioEnd: ApeTagTail.AudioEnd (stream, found, tagAt)), options);
	}

	// Copies fmt and the wvpk header bytes that are present (at most 32). A declared
	// data size of 0–31 is common on a pipe; the header still follows that field.
	// The rest of the data chunk stays on disk.
	static bool TryCopyRiffWavPackHeader (Stream stream, out byte[] window, out long dataStart)
	{
		window = [];
		dataStart = 0;
		var header = StreamBytes.ReadAtMost (stream, 12);
		if (!IsRiffWave (header))
			return false;

		using var kept = new MemoryStream ();
		StreamBytes.Append (kept, header);
		while (stream.Position + 8 <= stream.Length) {
			var chunkHeader = StreamBytes.ReadAtMost (stream, 8);
			if (chunkHeader.Length < 8)
				break;

			var size = BinaryPrimitives.ReadUInt32LittleEndian (chunkHeader.AsSpan (4, 4));
			if (HasId (chunkHeader, 0, (byte)'d', (byte)'a', (byte)'t', (byte)'a')) {
				var available = stream.Length - stream.Position;
				if (available < 0)
					available = 0;
				var want = available > BlockHeaderSize ? BlockHeaderSize : (int)available;
				dataStart = stream.Position;
				var magic = StreamBytes.ReadAtMost (stream, want);
				if (magic.Length < MagicSize || !magic.AsSpan (0, MagicSize).SequenceEqual (Magic))
					return false;

				StreamBytes.Append (kept, chunkHeader);
				StreamBytes.Append (kept, magic);
				var unread = (long)size - magic.Length;
				if (unread > 0) {
					var pad = (size & 1) == 1 ? 1L : 0L;
					StreamBytes.Skip (stream, unread + pad);
				}

				window = kept.ToArray ();
				return true;
			}

			var padded = (long)size + ((size & 1) == 1 ? 1L : 0L);
			if (padded > MaxRiffChunkSkip)
				return false;

			var payload = StreamBytes.ReadAtMost (stream, (int)size);
			StreamBytes.Append (kept, chunkHeader);
			StreamBytes.Append (kept, payload);
			if (payload.Length < size)
				return false;

			if ((size & 1) == 1 && stream.Position < stream.Length)
				StreamBytes.Append (kept, StreamBytes.ReadAtMost (stream, 1));
		}

		return false;
	}

	// "wvpk" at byte 0, or at the start of a RIFF data chunk. The payload is not scanned.
	// dataChunkSize is the declared data ckSize. It is not the number of bytes copied.
	static bool TryLocateBlock (
		ReadOnlySpan<byte> data,
		out int blockOffset,
		out ReadOnlySpan<byte> fmt,
		out uint dataChunkSize,
		out bool sawDataChunk)
	{
		blockOffset = 0;
		fmt = default;
		dataChunkSize = 0;
		sawDataChunk = false;
		if (data.Length >= MagicSize && data[..MagicSize].SequenceEqual (Magic))
			return true;

		if (!IsRiffWave (data))
			return false;

		var offset = 12;
		while (offset + 8 <= data.Length) {
			var size = BinaryPrimitives.ReadUInt32LittleEndian (data.Slice (offset + 4, 4));
			var payload = offset + 8;
			if (HasId (data, offset, (byte)'d', (byte)'a', (byte)'t', (byte)'a')) {
				if (payload + MagicSize > data.Length || !data.Slice (payload, MagicSize).SequenceEqual (Magic))
					return false;

				blockOffset = payload;
				dataChunkSize = size;
				sawDataChunk = true;
				return true;
			}

			if (fmt.IsEmpty && HasId (data, offset, (byte)'f', (byte)'m', (byte)'t', (byte)' ')) {
				var available = data.Length - payload;
				if (available > 0) {
					var take = size > (uint)available ? available : (int)size;
					fmt = data.Slice (payload, take);
				}
			}

			var chunkBytes = (long)size + ((size & 1) == 1 ? 1L : 0L);
			if (chunkBytes > MaxRiffChunkSkip)
				return false;

			var padded = 8L + size + (size & 1);
			if ((long)offset + padded > data.Length)
				return false;

			offset += (int)padded;
		}

		return false;
	}

	// Version 3 stores the sample count at offset 16. Versions 1 and 2 are 16-bit,
	// and that count is the declared data-chunk size / channels / 2. Offset 16 is audio.
	static bool ApplyLegacyHeader (
		WavPackFile file,
		ReadOnlySpan<byte> block,
		ReadOnlySpan<byte> fmt,
		bool sawDataChunk,
		uint dataChunkSize)
	{
		if (file.Version == 3) {
			if (block.Length < LegacyV3HeaderBytes)
				return false;

			file.TotalSamples = SampleCount (BinaryPrimitives.ReadUInt32LittleEndian (block.Slice (16, 4)));
		} else if (file.Version == 2) {
			if (block.Length < LegacyV2HeaderBytes)
				return false;
		} else if (file.Version != 1) {
			ApplyWaveFormat (file, fmt);
			return true;
		}

		ApplyWaveFormat (file, fmt);
		// Bit 31 is an unknown length (0x80000000 or 0xFFFFFFFF), not a sample count.
		if (file.Version is 1 or 2 && sawDataChunk && file.Channels > 0 && (dataChunkSize & 0x80000000) == 0)
			file.TotalSamples = dataChunkSize / (uint)file.Channels / 2u;

		return true;
	}

	// The WavPack file format, of the version 4 block header: total_samples "is only valid if block_index == 0 and a
	// value of -1 indicates unknown length". The marker is no count, so the file has none, as when the header gives 0
	// (#191). The version 3 header, which that document does not describe, takes the same rule as the versions 1 and 2
	// data size, whose bit 31 already means an unknown length.
	static uint SampleCount (uint totalSamples) => totalSamples == uint.MaxValue ? 0 : totalSamples;

	// Version < 0x100 stores zeros in the v4 flag word, so that table reports 6000 Hz.
	static void ApplyWaveFormat (WavPackFile file, ReadOnlySpan<byte> fmt)
	{
		if (fmt.Length < 16)
			return;

		var channels = BinaryPrimitives.ReadUInt16LittleEndian (fmt.Slice (2, 2));
		var sampleRate = BinaryPrimitives.ReadUInt32LittleEndian (fmt.Slice (4, 4));
		var bits = BinaryPrimitives.ReadUInt16LittleEndian (fmt.Slice (14, 2));
		if (channels == 0 || sampleRate == 0 || sampleRate > int.MaxValue)
			return;

		file.Channels = channels;
		file.SampleRate = (int)sampleRate;
		file.BitsPerSample = bits;
	}

	static bool IsRiffWave (ReadOnlySpan<byte> data) =>
		data.Length >= 12
		&& data[0] == (byte)'R' && data[1] == (byte)'I' && data[2] == (byte)'F' && data[3] == (byte)'F'
		&& data[8] == (byte)'W' && data[9] == (byte)'A' && data[10] == (byte)'V' && data[11] == (byte)'E';

	static bool HasId (ReadOnlySpan<byte> data, int offset, byte a, byte b, byte c, byte d) =>
		offset + 4 <= data.Length
		&& data[offset] == a && data[offset + 1] == b && data[offset + 2] == c && data[offset + 3] == d;

	private void CalculateProperties ()
	{
		if (SampleRate <= 0 || TotalSamples == 0) {
			Properties = default;
			return;
		}

		var durationSeconds = (double)TotalSamples / SampleRate;
		var duration = Durations.FromSeconds (durationSeconds);

		// The bitrate is the audio over the duration, never the file: tags and pictures are not audio (#285)
		var bitrate = 0;
		var audioBytes = _audioEnd - _audioStart;
		if (audioBytes > 0 && durationSeconds > 0)
			bitrate = Rates.Kbps (audioBytes * 8 / durationSeconds);

		Properties = new AudioProperties (
			duration,
			bitrate,
			SampleRate,
			BitsPerSample,
			Channels,
			"WavPack"
		);
	}

	// A stream read passes the length of the header bytes in front of the tail it read (ApeTag.Parse floor, #242).
	private void ParseApeTag (ReadOnlySpan<byte> data, int tagFloor)
	{
		var result = ApeTag.Parse (data, tagFloor);
		if (result.IsSuccess) {
			ApeTag = result.Tag;
			_readApeTag = result.Tag;
		}
	}

	/// <summary>
	/// Parse custom sample rate from metadata sub-block 0x07.
	/// Per WavPack spec, when sample rate index is 15, the actual rate is in this sub-block.
	/// </summary>
	private static int? ParseCustomSampleRate (ReadOnlySpan<byte> data)
	{
		// Metadata sub-blocks start after the 32-byte block header
		var offset = BlockHeaderSize;

		// Get block size to know where sub-blocks end
		if (data.Length < 8)
			return null;

		var blockSize = BinaryPrimitives.ReadUInt32LittleEndian (data.Slice (4, 4));
		// Bounds check: blockSize shouldn't exceed reasonable file size
		if (blockSize > int.MaxValue - 8)
			return null;

		var blockEnd = Math.Min (8 + (int)blockSize, data.Length);

		while (offset + 2 <= blockEnd) {
			// Sub-block header: [0] ID, [1] size in words (2 bytes each)
			var subBlockId = data[offset];

			// Large sub-block flag (ID bit 7 set means 3-byte size field)
			var hasLargeSize = (subBlockId & 0x80) != 0;
			var actualId = (byte)(subBlockId & 0x1F); // Lower 5 bits are the ID per WavPack spec

			int subBlockSize;
			int dataOffset;
			if (hasLargeSize) {
				if (offset + 4 > blockEnd)
					break;
				// 3-byte size (24-bit) in words, multiply by 2 for bytes
				var sizeWords = data[offset + 1] | (data[offset + 2] << 8) | (data[offset + 3] << 16);
				// Bounds check to prevent overflow
				if (sizeWords > (int.MaxValue / 2))
					break;
				subBlockSize = sizeWords * 2;
				dataOffset = offset + 4;
			} else {
				subBlockSize = data[offset + 1] * 2;
				dataOffset = offset + 2;
			}

			// Prevent infinite loop: ensure we make forward progress
			if (subBlockSize < 0 || dataOffset + subBlockSize <= offset)
				break;

			// Bounds check for data access
			if (dataOffset + subBlockSize > blockEnd)
				break;

			// Odd size flag (bit 6) indicates last byte is padding
			var hasOddByte = (subBlockId & 0x40) != 0;
			var actualSize = hasOddByte && subBlockSize > 0 ? subBlockSize - 1 : subBlockSize;

			if (actualId == MetaIdSampleRate && actualSize >= 3) {
				// Sample rate stored as 3-byte little-endian value
				return data[dataOffset] |
					   (data[dataOffset + 1] << 8) |
					   (data[dataOffset + 2] << 16);
			}

			offset = dataOffset + subBlockSize;
		}

		return null;
	}

	/// <summary>
	/// Parse multi-channel count from metadata sub-block 0x0D.
	/// Returns 0 if not a multi-channel file.
	/// </summary>
	private static int ParseMultiChannelCount (ReadOnlySpan<byte> data)
	{
		// Metadata sub-blocks start after the 32-byte block header
		var offset = BlockHeaderSize;

		if (data.Length < 8)
			return 0;

		var blockSize = BinaryPrimitives.ReadUInt32LittleEndian (data.Slice (4, 4));
		// Bounds check: blockSize shouldn't exceed reasonable file size
		if (blockSize > int.MaxValue - 8)
			return 0;

		var blockEnd = Math.Min (8 + (int)blockSize, data.Length);

		while (offset + 2 <= blockEnd) {
			var subBlockId = data[offset];

			var hasLargeSize = (subBlockId & 0x80) != 0;
			var actualId = (byte)(subBlockId & 0x1F); // Lower 5 bits are the ID

			int subBlockSize;
			int dataOffset;
			if (hasLargeSize) {
				if (offset + 4 > blockEnd)
					break;
				var sizeWords = data[offset + 1] | (data[offset + 2] << 8) | (data[offset + 3] << 16);
				// Bounds check to prevent overflow
				if (sizeWords > (int.MaxValue / 2))
					break;
				subBlockSize = sizeWords * 2;
				dataOffset = offset + 4;
			} else {
				subBlockSize = data[offset + 1] * 2;
				dataOffset = offset + 2;
			}

			// Prevent infinite loop: ensure we make forward progress
			if (subBlockSize < 0 || dataOffset + subBlockSize <= offset)
				break;

			// Bounds check for data access
			if (dataOffset + subBlockSize > blockEnd)
				break;

			if (actualId == MetaIdChannelInfo && subBlockSize >= 1) {
				// First byte contains channel count
				return data[dataOffset];
			}

			offset = dataOffset + subBlockSize;
		}

		return 0;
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
	/// Read a WavPack file from disk.
	/// </summary>
	public static WavPackFileReadResult ReadFromFile (string path, IFileSystem? fileSystem = null)
	{
		var fs = fileSystem ?? DefaultFileSystem.Instance;
		var readResult = FileHelper.SafeReadAllBytes (path, fs);
		if (!readResult.IsSuccess)
			return WavPackFileReadResult.Failure ($"Failed to read file: {readResult.Error}");

		var result = Read (readResult.Data!.Value.Span);
		if (result.IsSuccess) {
			result.File!.SourcePath = path;
			result.File._sourceFileSystem = fs;
		}
		return result;
	}

	/// <summary>
	/// Read a WavPack file from disk asynchronously.
	/// </summary>
	public static async Task<WavPackFileReadResult> ReadFromFileAsync (
		string path,
		IFileSystem? fileSystem = null,
		CancellationToken cancellationToken = default)
	{
		var fs = fileSystem ?? DefaultFileSystem.Instance;
		var readResult = await FileHelper.SafeReadAllBytesAsync (path, fs, cancellationToken).ConfigureAwait (false);
		if (!readResult.IsSuccess)
			return WavPackFileReadResult.Failure ($"Failed to read file: {readResult.Error}");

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

		if (Source.Refuse ("WavPack", originalData.Length) is { } mismatch)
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

		if (Source.Refuse ("WavPack", originalData.Length) is { } mismatch)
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
}
