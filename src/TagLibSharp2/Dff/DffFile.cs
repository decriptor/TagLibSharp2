// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System;
using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using TagLibSharp2.Ape;
using TagLibSharp2.Core;
using TagLibSharp2.Dsf;
using TagLibSharp2.Id3;
using TagLibSharp2.Id3.Id3v2;

#pragma warning disable CA1815 // Override equals and operator equals on value types
#pragma warning disable CA2231 // Overload operator equals on overriding value type Equals
#pragma warning disable CA1031 // Do not catch general exception types
#pragma warning disable CA1822 // Mark members as static
#pragma warning disable CA1513 // Use ObjectDisposedException.ThrowIf
#pragma warning disable CA2000 // Dispose objects before losing scope

namespace TagLibSharp2.Dff;

/// <summary>
/// Result of parsing a DFF file.
/// </summary>
public readonly struct DffFileReadResult : IEquatable<DffFileReadResult>
{
	/// <summary>Gets the parsed file, if successful.</summary>
	public DffFile? File { get; }

	/// <summary>Gets the error message, if failed.</summary>
	public string? Error { get; }

	/// <summary>Gets whether parsing was successful.</summary>
	public bool IsSuccess => File is not null && Error is null;

	private DffFileReadResult (DffFile? file, string? error)
	{
		File = file;
		Error = error;
	}

	/// <summary>Creates a successful result.</summary>
	public static DffFileReadResult Success (DffFile file) => new (file, null);

	/// <summary>Creates a failure result.</summary>
	public static DffFileReadResult Failure (string error) => new (null, error);

	/// <inheritdoc/>
	public bool Equals (DffFileReadResult other) =>
		Equals (File, other.File) && Error == other.Error;

	/// <inheritdoc/>
	public override bool Equals (object? obj) =>
		obj is DffFileReadResult other && Equals (other);

	/// <inheritdoc/>
	public override int GetHashCode () => HashCode.Combine (File, Error);
}

/// <summary>
/// Audio properties for DFF files.
/// </summary>
public sealed class DffAudioProperties : Core.IMediaProperties
{
	/// <summary>Gets the audio duration.</summary>
	public TimeSpan Duration { get; }

	/// <summary>Gets the sample rate in Hz.</summary>
	public int SampleRate { get; }

	/// <summary>Gets the number of audio channels.</summary>
	public int Channels { get; }

	/// <summary>Gets the bits per sample (always 1 for DSD).</summary>
	public int BitsPerSample => 1;

	/// <summary>Gets the bitrate in kbps.</summary>
	/// <remarks>
	/// For DSD, bitrate is calculated as: sampleRate * channels / 1000.
	/// </remarks>
	public int Bitrate { get; }

	/// <summary>Gets the codec name.</summary>
	/// <remarks>
	/// Returns "DSD" for uncompressed or "DST" for DST-compressed files.
	/// </remarks>
	public string? Codec { get; }

	/// <summary>Gets the DSD rate classification.</summary>
	public DsfSampleRate DsdRate { get; }

	/// <summary>Gets the compression type.</summary>
	public DffCompressionType CompressionType { get; }

	internal DffAudioProperties (
		uint sampleRate,
		uint channelCount,
		ulong sampleCount,
		DffCompressionType compressionType)
	{
		SampleRate = Rates.SampleRate (sampleRate);
		Channels = Rates.Count (channelCount);
		CompressionType = compressionType;
		Codec = compressionType == DffCompressionType.Dst ? "DST" : "DSD";

		// Calculate bitrate: sampleRate * channels / 1000 (1 bit per sample for DSD)
		Bitrate = Rates.Kbps ((long)SampleRate * Channels);

		// Calculate duration
		if (sampleRate > 0 && sampleCount > 0)
			Duration = Durations.FromSeconds ((double)sampleCount / sampleRate);

		// Classify DSD rate
		DsdRate = sampleRate switch {
			2822400 => DsfSampleRate.DSD64,
			5644800 => DsfSampleRate.DSD128,
			11289600 => DsfSampleRate.DSD256,
			22579200 => DsfSampleRate.DSD512,
			45158400 => DsfSampleRate.DSD1024,
			_ => DsfSampleRate.Unknown
		};
	}
}

/// <summary>
/// Represents a DFF (DSDIFF) audio file.
/// </summary>
public sealed class DffFile : IMediaFile, IPictureSkippable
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

	private const int MinHeaderSize = 20; // FRM8(4) + size(8) + DSD (4) + some content
	private static readonly byte[] Frm8Magic = { 0x46, 0x52, 0x4D, 0x38 }; // "FRM8"
	private static readonly byte[] DsdFormType = { 0x44, 0x53, 0x44, 0x20 }; // "DSD "

	private byte[]? _originalData;
	private bool _disposed;
	TagCreation? _creation;
	private IFileSystem? _sourceFileSystem;
	private ulong _sampleCount;

	/// <summary>
	/// The samples per channel of a DSD chunk: its bits (DSD is 1 bit per sample, DSDIFF 1.5) over the channels, worked
	/// out without wrapping (#182). A count past 64 bits is 0, unknown.
	/// </summary>
	static ulong SamplesPerChannel (ulong bytes, ulong channels)
	{
		var whole = bytes / channels;
		if (whole > ulong.MaxValue / 8)
			return 0;
		return whole * 8 + bytes % channels * 8 / channels;
	}
	/// <summary>The files this object describes; a save from caller bytes must be one of them (#178).</summary>
	internal SourceLength Source { get; } = new ();

	/// <summary>Gets the source file path, if read from disk.</summary>
	public string? SourcePath { get; private set; }

	/// <summary>Gets the format version major number.</summary>
	public int FormatVersionMajor { get; private set; }

	/// <summary>Gets the format version minor number.</summary>
	public int FormatVersionMinor { get; private set; }

	/// <summary>Gets the sample rate in Hz.</summary>
	public int SampleRate { get; private set; }

	/// <summary>Gets the number of audio channels.</summary>
	public int Channels { get; private set; }

	/// <summary>Gets the bits per sample (always 1 for DSD).</summary>
	public int BitsPerSample => 1;

	/// <summary>Gets the total sample count.</summary>
	public ulong SampleCount => _sampleCount;

	/// <summary>Gets the DSD rate classification.</summary>
	public DsfSampleRate DsdRate { get; private set; }

	/// <summary>Gets the audio duration.</summary>
	public TimeSpan Duration { get; private set; }

	/// <summary>Gets the compression type.</summary>
	public DffCompressionType CompressionType { get; private set; }

	/// <summary>Gets whether the audio is compressed (DST).</summary>
	public bool IsCompressed => CompressionType == DffCompressionType.Dst;

	/// <summary>Gets the audio properties.</summary>
	public DffAudioProperties? Properties { get; private set; }

	/// <summary>Gets or sets the ID3v2 tag (unofficial extension).</summary>
	/// <remarks>
	/// A save writes no ID3v2 tag that holds no frame (ID3v2.3.0 section 3.3, ID3v2.4.0 section 4) unless it is the tag
	/// the file was read with, empty as it was read (#269). After a successful save over the file that wrote no ID3 chunk
	/// because this one was empty, the object goes on as a fresh read of the saved file would: this property keeps the
	/// same tag, cleared and made ID3v2.4, as a view creates one. A save elsewhere, a refused or failed save, and a save
	/// with no edit leave it as it was.
	/// </remarks>
	public Id3v2Tag? Id3v2Tag { get; set; }

	/// <inheritdoc />
	/// <remarks>
	/// Reading the view does not create a stored tag. The first write creates an ID3v2 tag, and a
	/// write that leaves that tag empty removes it again, so a save writes no empty tag. While it is
	/// there, this is the view, not the <see cref="Id3v2Tag"/> itself.
	/// </remarks>
	public Tag? Tag {
		get {
			if (_disposed)
				return null;
			return CombinedTag.SingleOrView (Id3v2Tag, () => Id3v2Tag,
				_creation ??= new TagCreation (() => new Id3v2Tag (), tag => Id3v2Tag = (Id3v2Tag?)tag));
		}
	}

	/// <inheritdoc />
	IMediaProperties? IMediaFile.AudioProperties => Properties;

	/// <inheritdoc />
	VideoProperties? IMediaFile.VideoProperties => null;

	/// <inheritdoc />
	ImageProperties? IMediaFile.ImageProperties => null;

	/// <inheritdoc />
	MediaTypes IMediaFile.MediaTypes => Properties is not null ? MediaTypes.Audio : MediaTypes.None;

	/// <inheritdoc />
	public MediaFormat Format => MediaFormat.Dff;

	/// <summary>
	/// Gets a value indicating whether this file has an ID3v2 tag.
	/// </summary>
	public bool HasId3v2Tag => Id3v2Tag is not null;

	private readonly struct RemovedRange (int offset, int length)
	{
		public int Offset { get; } = offset;

		public int Length { get; } = length;
	}

	private DffFile () { }

	/// <summary>
	/// Parses a DFF file from binary data.
	/// </summary>
	public static DffFileReadResult Read (ReadOnlySpan<byte> data)
	{
		var result = Parse (data, audioElided: false);
		result.File?.Source.Record (data.Length);
		return result;
	}

	// The chunk parser of every read. With audioElided, data is the stream walk's copy: each DSD and DST chunk is
	// its 12-byte header alone, in its place, and its sound stays in the source. Such a chunk is passed over with
	// its declared size as a span read passes over it; one that ran past the file ended the walk, so it is last
	// here too.
	static DffFileReadResult Parse (ReadOnlySpan<byte> data, bool audioElided)
	{
		if (data.Length < MinHeaderSize)
			return DffFileReadResult.Failure ($"Data too short for DFF file: {data.Length} bytes");

		// Check FRM8 magic
		if (!data[..4].SequenceEqual (Frm8Magic))
			return DffFileReadResult.Failure ("Invalid DFF file: missing FRM8 magic");

		// Read form size (big-endian)
		var formSize = BinaryPrimitives.ReadUInt64BigEndian (data[4..12]);

		// Check DSD form type
		if (!data[12..16].SequenceEqual (DsdFormType))
			return DffFileReadResult.Failure ("Invalid DFF file: expected DSD form type");

		var file = new DffFile {
			_originalData = audioElided ? null : data.ToArray ()
		};

		// Parse chunks
		var offset = 16;
		var foundFver = false;
		var foundProp = false;
		var foundAudio = false;
		var isFirstChunk = true;

		// Track PROP sub-chunks
		var foundFs = false;
		var foundChnl = false;
		var foundCmpr = false;

		while (offset + 12 <= data.Length) {
			var chunkId = System.Text.Encoding.ASCII.GetString (data.Slice (offset, 4));
			var chunkSize = BinaryPrimitives.ReadUInt64BigEndian (data.Slice (offset + 4, 8));
			var availableData = (ulong)(data.Length - offset - 12);
			var elided = audioElided && chunkId is "DSD " or "DST ";
			var chunkExtendsData = !elided && chunkSize > availableData;

			// FVER must be the first chunk per DSDIFF spec
			if (isFirstChunk && chunkId != "FVER")
				return DffFileReadResult.Failure ("Invalid DFF file: FVER must be the first chunk");

			switch (chunkId) {
				case "FVER":
					if (chunkSize >= 4 && availableData >= 4) {
						var version = BinaryPrimitives.ReadUInt32BigEndian (data.Slice (offset + 12, 4));
						file.FormatVersionMajor = (int)((version >> 24) & 0xFF);
						file.FormatVersionMinor = (int)((version >> 16) & 0xFF);
					}
					foundFver = true;
					break;

				case "PROP":
					if (!chunkExtendsData)
						ParsePropChunk (data.Slice (offset + 12, (int)chunkSize), file, ref foundFs, ref foundChnl, ref foundCmpr);
					foundProp = true;
					break;

				case "DSD ":
					// PROP must precede audio data per spec
					if (!foundProp)
						return DffFileReadResult.Failure ("Invalid DFF file: PROP chunk must precede audio data");

					// Use chunk SIZE (not available data) to calculate samples
					if (file.Channels > 0)
						file._sampleCount = SamplesPerChannel (chunkSize, (ulong)file.Channels);
					foundAudio = true;
					break;

				case "DST ":
					// PROP must precede audio data per spec
					if (!foundProp)
						return DffFileReadResult.Failure ("Invalid DFF file: PROP chunk must precede audio data");

					file.CompressionType = DffCompressionType.Dst;
					foundAudio = true;
					break;

				case "ID3 ":
					// ID3 is not a DSDIFF chunk. A chunk that runs past EOF has no tag bytes to read.
					if (!chunkExtendsData) {
						var id3Data = data.Slice (offset + 12, (int)chunkSize);
						var id3Result = Id3v2Tag.Read (id3Data);
						if (id3Result.IsSuccess) {
							file.Id3v2Tag = id3Result.Tag;
							file._heldEmptyId3v2 = EmptiedId3.HeldEmpty (id3Result.Tag);
						}
					}
					break;
			}

			isFirstChunk = false;

			// Move to next chunk (IFF chunks are padded to even byte boundaries)
			if (elided) {
				offset += 12;
			} else if (chunkExtendsData) {
				// Declared size runs past the buffer, so this is the last chunk present.
				offset += 12 + (int)availableData;
			} else {
				offset += 12 + (int)chunkSize;
				// Add padding for odd-sized chunks (IFF alignment requirement)
				if (chunkSize % 2 != 0 && offset < data.Length)
					offset++;
			}
		}

		if (!foundFver)
			return DffFileReadResult.Failure ("Invalid DFF file: missing FVER chunk");

		if (!foundProp)
			return DffFileReadResult.Failure ("Invalid DFF file: missing PROP chunk");

		// Validate required PROP sub-chunks
		if (!foundFs)
			return DffFileReadResult.Failure ("Invalid DFF file: missing FS (sample rate) in PROP chunk");

		if (!foundChnl)
			return DffFileReadResult.Failure ("Invalid DFF file: missing CHNL (channels) in PROP chunk");

		if (!foundCmpr)
			return DffFileReadResult.Failure ("Invalid DFF file: missing CMPR (compression) in PROP chunk");

		// Audio data chunk is required
		if (!foundAudio)
			return DffFileReadResult.Failure ("Invalid DFF file: missing DSD or DST audio data chunk");

		// Calculate duration
		if (file.SampleRate > 0 && file._sampleCount > 0)
			file.Duration = Durations.FromSeconds ((double)file._sampleCount / file.SampleRate);

		// Create properties object
		file.Properties = new DffAudioProperties (
			(uint)file.SampleRate,
			(uint)file.Channels,
			file._sampleCount,
			file.CompressionType);

		return DffFileReadResult.Success (file);
	}

	/// <summary>
	/// Reads metadata chunks and records audio chunk sizes. DSD and DST payloads are not copied.
	/// </summary>
	internal static DffFileReadResult Read (Stream stream, string? sourcePath, IFileSystem? fileSystem) =>
		Read (stream, sourcePath, fileSystem, default);

	internal static DffFileReadResult Read (Stream stream, string? sourcePath, IFileSystem? fileSystem, MediaReadOptions options)
	{
		if (!stream.CanSeek && options.SkipPictures)
			return Read (new MemoryStream (StreamBytes.ReadToEnd (stream), writable: false), sourcePath, fileSystem, options);
		if (!stream.CanSeek) {
			var copied = Read (StreamBytes.ReadToEnd (stream));
			if (sourcePath is not null && copied.IsSuccess && copied.File is not null)
				copied.File._originalData = null;
			return WithSource (copied, sourcePath, fileSystem);
		}

		if (stream.Position != 0)
			stream.Position = 0;

		var head = StreamBytes.ReadAtMost (stream, 16);
		if (head.Length < 16)
			return DffFileReadResult.Failure ($"Data too short for DFF file: {stream.Length} bytes");

		using var kept = new MemoryStream ();
		var droppedPictures = false;
		StreamBytes.Append (kept, head);
		long pos = 16;
		var length = stream.Length;
		while (pos + 12 <= length) {
			stream.Position = pos;
			var chunkHeader = StreamBytes.ReadAtMost (stream, 12);
			if (chunkHeader.Length < 12)
				break;

			var id = System.Text.Encoding.ASCII.GetString (chunkHeader, 0, 4);
			var size = BinaryPrimitives.ReadUInt64BigEndian (chunkHeader.AsSpan (4));
			// The size is a 64-bit unsigned count (DSDIFF 1.5 §2.2). It is compared with the bytes left before any
			// cast, so a size near 2^64 cannot wrap the end back onto this chunk and stall the walk: a chunk that
			// does not fit ends past the file.
			var dataEnd = size <= (ulong)(length - pos - 12) ? pos + 12 + (long)size : length + 1;
			var pad = (size & 1) == 1 ? 1 : 0;
			if (id is "DSD " or "DST ") {
				// The header alone, in its place (see Parse); the sound is not copied.
				StreamBytes.Append (kept, chunkHeader);
				pos = dataEnd + pad;
				if (pos > length)
					pos = length;
				continue;
			}

			var chunkEnd = dataEnd + pad;
			if (dataEnd > length) {
				var rest = (int)Math.Min (length - pos, int.MaxValue);
				stream.Position = pos;
				StreamBytes.Append (kept, StreamBytes.ReadAtMost (stream, rest));
				break;
			}

			// A chunk too long for one copy ends the walk, on both reads.
			var chunkLen = chunkEnd - pos;
			if (chunkLen > int.MaxValue)
				break;

			if (options.SkipPictures && id == "ID3 ") {
				stream.Position = pos + 12;
				var copy = Id3v2Tag.CopyWithoutPictures (stream, dataEnd);
				droppedPictures |= copy.DroppedPictures;
				var stripped = copy.Bytes;
				if (stream.Position < chunkEnd)
					PictureSkip.Discard (stream, chunkEnd - stream.Position);
				var chunk = new byte[12 + stripped.Length + (stripped.Length & 1)];
				chunkHeader.AsSpan (0, 4).CopyTo (chunk);
				BinaryPrimitives.WriteUInt64BigEndian (chunk.AsSpan (4), (ulong)stripped.Length);
				stripped.CopyTo (chunk, 12);
				StreamBytes.Append (kept, chunk);
				pos = chunkEnd;
				continue;
			}

			stream.Position = pos;
			StreamBytes.Append (kept, StreamBytes.ReadAtMost (stream, (int)chunkLen));
			pos = chunkEnd;
		}

		var result = Parse (kept.GetBuffer ().AsSpan (0, (int)kept.Length), audioElided: true);
		if (result.IsSuccess && result.File is not null) {
			result.File.Source.Record (length);
			// A tag empty only for the pictures left out is not one the file holds empty (#269).
			if (droppedPictures)
				result.File._heldEmptyId3v2 = null;
			if (options.SkipPictures)
				result.File.MarkPicturesSkipped ();
		}
		return WithSource (result, sourcePath, fileSystem);
	}

	static DffFileReadResult WithSource (DffFileReadResult result, string? sourcePath, IFileSystem? fileSystem)
	{
		if (result.IsSuccess && result.File is not null) {
			result.File.SourcePath = sourcePath;
			result.File._sourceFileSystem = fileSystem;
		}

		return result;
	}

	/// <summary>
	/// Attempts to read a DFF file from binary data.
	/// </summary>
	/// <param name="data">The file data.</param>
	/// <param name="file">When successful, contains the parsed file.</param>
	/// <returns>True if parsing succeeded; otherwise, false.</returns>
	public static bool TryRead (ReadOnlySpan<byte> data, out DffFile? file)
	{
		var result = Read (data);
		file = result.File;
		return result.IsSuccess;
	}

	/// <summary>
	/// Attempts to read a DFF file from binary data.
	/// </summary>
	/// <param name="data">The file data.</param>
	/// <param name="file">When successful, contains the parsed file.</param>
	/// <returns>True if parsing succeeded; otherwise, false.</returns>
	public static bool TryRead (BinaryData data, out DffFile? file) =>
		TryRead (data.Span, out file);

	/// <summary>
	/// Checks if the data appears to be a valid DFF file without fully parsing it.
	/// </summary>
	/// <param name="data">The data to check.</param>
	/// <returns>True if the data starts with "FRM8" and contains "DSD " form type.</returns>
	public static bool IsValidFormat (ReadOnlySpan<byte> data)
	{
		// Need at least 16 bytes: FRM8 (4) + size (8) + DSD  (4)
		if (data.Length < 16)
			return false;

		// Check "FRM8" magic
		if (data[0] != 'F' || data[1] != 'R' || data[2] != 'M' || data[3] != '8')
			return false;

		// Check "DSD " form type at offset 12
		return data[12] == 'D' && data[13] == 'S' && data[14] == 'D' && data[15] == ' ';
	}

	private static void ParsePropChunk (ReadOnlySpan<byte> data, DffFile file, ref bool foundFs, ref bool foundChnl, ref bool foundCmpr)
	{
		if (data.Length < 4) return;

		// Property type should be "SND "
		var propType = System.Text.Encoding.ASCII.GetString (data[..4]);
		if (propType != "SND ") return;

		var offset = 4;
		while (offset + 12 <= data.Length) {
			var chunkId = System.Text.Encoding.ASCII.GetString (data.Slice (offset, 4));
			var chunkSize = BinaryPrimitives.ReadUInt64BigEndian (data.Slice (offset + 4, 8));

			if (chunkSize > (ulong)(data.Length - offset - 12))
				break;

			switch (chunkId) {
				case "FS  ": // Sample rate
					if (chunkSize >= 4) {
						file.SampleRate = Rates.SampleRate (BinaryPrimitives.ReadUInt32BigEndian (data.Slice (offset + 12, 4)));
						file.DsdRate = file.SampleRate switch {
							2822400 => DsfSampleRate.DSD64,
							5644800 => DsfSampleRate.DSD128,
							11289600 => DsfSampleRate.DSD256,
							22579200 => DsfSampleRate.DSD512,
							45158400 => DsfSampleRate.DSD1024,
							_ => DsfSampleRate.Unknown
						};
						foundFs = true;
					}
					break;

				case "CHNL": // Channels
					if (chunkSize >= 2) {
						file.Channels = BinaryPrimitives.ReadUInt16BigEndian (data.Slice (offset + 12, 2));
						foundChnl = true;
					}
					break;

				case "CMPR": // Compression type
					if (chunkSize >= 4) {
						var cmprType = System.Text.Encoding.ASCII.GetString (data.Slice (offset + 12, 4));
						file.CompressionType = cmprType switch {
							"DSD " => DffCompressionType.Dsd,
							"DST " => DffCompressionType.Dst,
							_ => DffCompressionType.Unknown
						};
						foundCmpr = true;
					}
					break;
			}

			offset += 12 + (int)chunkSize;
			// Add padding for odd-sized chunks within PROP
			if (chunkSize % 2 != 0 && offset < data.Length)
				offset++;
		}
	}

	/// <summary>
	/// Reads a DFF file from disk.
	/// </summary>
	/// <remarks>
	/// The same read <see cref="MediaFile.Read(string, IFileSystem?)"/> makes: the sound stays on disk, and a save copies
	/// it from the file the object describes, which after a save over the source is the file that save wrote.
	/// </remarks>
	public static DffFileReadResult ReadFromFile (string path, IFileSystem? fileSystem = null)
	{
		// The stream read MediaFile.Read makes, so both give the same object (#282).
		return PathRead.Read (path, fileSystem, (stream, fs) => Read (stream, path, fs, default), DffFileReadResult.Failure);
	}

	/// <summary>
	/// Reads a DFF file from disk asynchronously.
	/// </summary>
	public static Task<DffFileReadResult> ReadFromFileAsync (
		string path,
		IFileSystem? fileSystem = null,
		CancellationToken cancellationToken = default)
	{
		// The stream read MediaFile.ReadAsync makes, so both give the same object (#282).
		return PathRead.ReadAsync (path, fileSystem, (stream, fs) => Read (stream, path, fs, default), DffFileReadResult.Failure,
			cancellationToken);
	}

	/// <summary>
	/// Ensures an ID3v2 tag exists, creating one if necessary.
	/// </summary>
	public Id3v2Tag EnsureId3v2Tag ()
	{
		Id3v2Tag ??= new Id3v2Tag ();
		return Id3v2Tag;
	}

	/// <summary>
	/// Renders the DFF file to binary data.
	/// </summary>
	/// <exception cref="ObjectDisposedException">The object has been disposed.</exception>
	/// <exception cref="InvalidOperationException">
	/// The file was read from a stream, or with
	/// <see cref="MediaFile.ReadFromData(ReadOnlyMemory{byte}, MediaReadOptions, string?)"/> and
	/// <see cref="MediaReadOptions.SkipPictures"/>, so there is no source to read its sound from; or its source can no longer be
	/// read.
	/// </exception>
	public BinaryData Render ()
	{
		if (_disposed)
			throw new ObjectDisposedException (nameof (DffFile));

		// A path or stream read leaves the sound on disk: it is read back from the source, as a path save reads it.
		var rendered = RenderBytes (_originalData ?? RenderSource.Read (SourcePath, _sourceFileSystem, "DFF"));
		_creation?.Settle ([Id3v2Tag]);
		return rendered;
	}

	BinaryData RenderBytes (byte[] original)
	{
		// Nothing to remove and nothing to write.
		if (SavedId3v2 is null && !HasId3Chunk (original))
			return new BinaryData (original);

		// Sized for the copy and the new tag, so the stream does not grow by doubling: a DSD file is usually large.
		// The most it adds is a pad byte before the tag chunk, its 12-byte header and a pad byte after it.
		var id3Data = SavedId3v2?.Render () ?? BinaryData.Empty;
		using var ms = new MemoryStream (original.Length + id3Data.Length + 14);
		var removed = new List<RemovedRange> (2);
		var dstiRegions = new List<(int Position, int Length)> (1);
		CopySkippingId3Chunks (ms, original, removed, dstiRegions, out var trailerOffset);

		// The copied length is odd only when the last on-disk chunk had no pad byte.
		if (SavedId3v2 is not null && (ms.Length & 1) != 0)
			ms.WriteByte (0);

		if (SavedId3v2 is not null) {
			var id3ChunkId = System.Text.Encoding.ASCII.GetBytes ("ID3 ");
			ms.Write (id3ChunkId, 0, id3ChunkId.Length);
			WriteUInt64BE (ms, (ulong)id3Data.Length);
			var id3Bytes = id3Data.ToArray ();
			ms.Write (id3Bytes, 0, id3Bytes.Length);

			// Pad to even boundary
			if (id3Data.Length % 2 != 0)
				ms.WriteByte (0);
		}

		// ID3v1 and APE are not DSDIFF chunks. FRM8 ends before them.
		var formEnd = ms.Length;
		if (trailerOffset >= 0)
			ms.Write (original, trailerOffset, original.Length - trailerOffset);

		var result = ms.ToArray ();
		RebaseDstiEntries (result, dstiRegions, removed);

		if (formEnd >= 12) {
			var newSize = (ulong)(formEnd - 12);
			BinaryPrimitives.WriteUInt64BigEndian (result.AsSpan (4, 8), newSize);
		}

		// The result is this render's own array.
		return BinaryData.WrapUnsafe (result);
	}

	/// <summary>
	/// Saves the file to disk with explicit original data.
	/// </summary>
	/// <param name="path">The path to save to.</param>
	/// <param name="originalData">The bytes of the file this object was read from, or of a file it has saved since; the
	/// payload is taken from them. Bytes of any other length fail with a result, and nothing is written. A file read from
	/// memory holds its bytes and saves them, and these are not used.</param>
	/// <param name="fileSystem">Optional file system abstraction.</param>
	/// <returns>A result indicating success or failure.</returns>
	public FileWriteResult SaveToFile (string path, ReadOnlySpan<byte> originalData, IFileSystem? fileSystem = null)
	{
		// A tag a save renders that is too large for its size field fails the save, never throws (#275).
		try {
			if (_disposed)
				throw new ObjectDisposedException (nameof (DffFile));
			if (PictureSkip.Refuse (this, Id3v2Tag) is { } denied)
				return denied;

			if (_originalData is null && Source.Refuse ("DFF", originalData.Length) is { } mismatch)
				return mismatch;

			var fs = fileSystem ?? _sourceFileSystem;
			try {
				var rendered = RenderBytes (_originalData ?? originalData.ToArray ());
				var source = SavedOverSource.SourceFor (SourcePath, path, fs, _originalData is { } held ? held : originalData);
				return Described (AtomicFileWriter.Write (path, rendered.Span, fs), source, rendered.Memory, path, fs);
			} catch (Exception ex) when (ex is not Id3v2TagTooLargeException) {
				return FileWriteResult.Failure ($"Failed to save file: {ex.Message}");
			}
		} catch (Id3v2TagTooLargeException tooLarge) {
			return FileWriteResult.Failure (tooLarge.Message);
		}
	}

	/// <summary>
	/// Saves the file to disk asynchronously with explicit original data.
	/// </summary>
	/// <remarks>
	/// <paramref name="originalData"/> must be the bytes of the file this object was read from, or of a file it has saved
	/// since; the payload is taken from them. Bytes of any other length fail with a result, and nothing is written. A file
	/// read from memory holds its bytes and saves them, and these are not used.
	/// </remarks>
	public Task<FileWriteResult> SaveToFileAsync (
		string path,
		ReadOnlyMemory<byte> originalData,
		IFileSystem? fileSystem = null,
		CancellationToken cancellationToken = default)
	{
		// A tag a save renders that is too large for its size field fails the save, never throws (#275).
		try {
			if (_disposed)
				throw new ObjectDisposedException (nameof (DffFile));
			if (PictureSkip.Refuse (this, Id3v2Tag) is { } denied)
				return Task.FromResult (denied);

			if (_originalData is null && Source.Refuse ("DFF", originalData.Length) is { } mismatch)
				return Task.FromResult (mismatch);

			var fs = fileSystem ?? _sourceFileSystem;
			try {
				var rendered = RenderBytes (_originalData ?? originalData.ToArray ());
				if (cancellationToken.IsCancellationRequested)
					return Task.FromResult (FileWriteResult.Failure ("Operation was cancelled"));
				var source = SavedOverSource.SourceFor (SourcePath, path, fs, _originalData is { } held ? held : originalData.Span);
				return DescribedAsync (AtomicFileWriter.WriteAsync (path, rendered.Memory, fs, cancellationToken), source, rendered, path, fs);
			} catch (Exception ex) when (ex is not Id3v2TagTooLargeException) {
				return Task.FromResult (FileWriteResult.Failure ($"Failed to save file: {ex.Message}"));
			}
		} catch (Id3v2TagTooLargeException tooLarge) {
			return Task.FromResult (FileWriteResult.Failure (tooLarge.Message));
		}
	}

	/// <summary>
	/// Saves the file to a new path.
	/// </summary>
	/// <remarks>
	/// Copies the sound chunks from the source. A file that still holds its original bytes
	/// writes those bytes and does not open the source. <see cref="Render"/> and the span save stay one buffer.
	/// </remarks>
	/// <param name="path">The path to save to.</param>
	/// <param name="fileSystem">Optional file system abstraction.</param>
	/// <returns>A result indicating success or failure.</returns>
	public FileWriteResult SaveToFile (string path, IFileSystem? fileSystem = null)
	{
		// A tag a save renders that is too large for its size field fails the save, never throws (#275).
		try {
			if (_disposed)
				throw new ObjectDisposedException (nameof (DffFile));
			if (PictureSkip.Refuse (this, Id3v2Tag) is { } denied)
				return denied;
			if (_originalData is null && SourcePath is not { Length: > 0 })
				return FileWriteResult.Failure (NoSourcePath);

			var source = HeldSource (path, fileSystem ?? _sourceFileSystem);
			return DescribedPath (SaveStreaming (path, fileSystem ?? _sourceFileSystem, default), source, path, fileSystem ?? _sourceFileSystem);
		} catch (Id3v2TagTooLargeException tooLarge) {
			return FileWriteResult.Failure (tooLarge.Message);
		}
	}

	/// <summary>
	/// Saves the file back to its source path.
	/// </summary>
	/// <param name="fileSystem">Optional file system abstraction. If null, uses the file system from ReadFromFile.</param>
	/// <returns>A result indicating success or failure.</returns>
	public FileWriteResult SaveToFile (IFileSystem? fileSystem = null)
	{
		// A tag a save renders that is too large for its size field fails the save, never throws (#275).
		try {
			if (_disposed)
				throw new ObjectDisposedException (nameof (DffFile));
			if (PictureSkip.Refuse (this, Id3v2Tag) is { } denied)
				return denied;

			if (string.IsNullOrEmpty (SourcePath))
				return FileWriteResult.Failure ("No source path available. File was not read from disk.");

			fileSystem ??= _sourceFileSystem;
			return SaveToFile (SourcePath!, fileSystem);
		} catch (Id3v2TagTooLargeException tooLarge) {
			return FileWriteResult.Failure (tooLarge.Message);
		}
	}

	/// <summary>
	/// Saves the file asynchronously to a new path.
	/// </summary>
	public Task<FileWriteResult> SaveToFileAsync (
		string path,
		IFileSystem? fileSystem = null,
		CancellationToken cancellationToken = default)
	{
		// A tag a save renders that is too large for its size field fails the save, never throws (#275).
		try {
			if (_disposed)
				throw new ObjectDisposedException (nameof (DffFile));
			if (PictureSkip.Refuse (this, Id3v2Tag) is { } denied)
				return Task.FromResult (denied);
			if (_originalData is null && SourcePath is not { Length: > 0 })
				return Task.FromResult (FileWriteResult.Failure (NoSourcePath));

			var source = HeldSource (path, fileSystem ?? _sourceFileSystem);
			return Task.FromResult (DescribedPath (SaveStreaming (path, fileSystem ?? _sourceFileSystem, cancellationToken), source, path, fileSystem ?? _sourceFileSystem));
		} catch (Id3v2TagTooLargeException tooLarge) {
			return Task.FromResult (FileWriteResult.Failure (tooLarge.Message));
		}
	}

	/// <summary>
	/// Saves the file asynchronously back to its source path.
	/// </summary>
	/// <param name="fileSystem">Optional file system abstraction. If null, uses the file system from ReadFromFile.</param>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>A result indicating success or failure.</returns>
	public Task<FileWriteResult> SaveToFileAsync (
		IFileSystem? fileSystem = null,
		CancellationToken cancellationToken = default)
	{
		// A tag a save renders that is too large for its size field fails the save, never throws (#275).
		try {
			if (_disposed)
				throw new ObjectDisposedException (nameof (DffFile));
			if (PictureSkip.Refuse (this, Id3v2Tag) is { } denied)
				return Task.FromResult (denied);

			if (string.IsNullOrEmpty (SourcePath))
				return Task.FromResult (FileWriteResult.Failure ("No source path available. File was not read from disk."));

			fileSystem ??= _sourceFileSystem;
			return SaveToFileAsync (SourcePath!, fileSystem, cancellationToken);
		} catch (Id3v2TagTooLargeException tooLarge) {
			return Task.FromResult (FileWriteResult.Failure (tooLarge.Message));
		}
	}

	const string NoSourcePath = "No source path available. File was not read from disk.";

	// An object read from data renders from the bytes it holds. After a save over the file it describes (#280) it holds
	// the bytes that save wrote, which it now describes, as an object read from a path reads its source again; a save
	// elsewhere leaves them. Without this the next save rendered the file it read, not the one it wrote.
	// The bytes are kept, not copied: a DSD file runs to hundreds of megabytes, and the rendered or read-back array
	// is the object's alone (#36 of the #317 review: a path save held the file three times).
	FileWriteResult Described (FileWriteResult result, string? source, ReadOnlyMemory<byte> written, string path, IFileSystem? fileSystem)
	{
		if (result.IsSuccess && SourcePath is null && source is not null && _originalData is not null)
			_originalData = Owned (written);
		return Saved (result, path, fileSystem, source);
	}

	async Task<FileWriteResult> DescribedAsync (Task<FileWriteResult> save, string? source, BinaryData written, string path, IFileSystem? fileSystem) =>
		Described (await save.ConfigureAwait (false), source, written.Memory, path, fileSystem);

	// A path save streams the bytes it writes, so the object reads them back.
	FileWriteResult DescribedPath (FileWriteResult result, string? source, string path, IFileSystem? fileSystem)
	{
		if (result.IsSuccess && SourcePath is null && source is not null && _originalData is not null
			&& FileHelper.SafeReadAllBytes (path, fileSystem) is { IsSuccess: true, Data: { } written })
			_originalData = Owned (written);
		return Saved (result, path, fileSystem, source);
	}

	// The array behind memory that spans the whole of it, else a copy.
	static byte[] Owned (ReadOnlyMemory<byte> memory) =>
		MemoryMarshal.TryGetArray (memory, out var segment) && segment.Offset == 0 && segment.Count == segment.Array!.Length
			? segment.Array
			: memory.ToArray ();

	// The empty ID3v2 tag the file the object describes holds as it was read; a save writes no other empty tag (#269).
	Id3v2Tag? _heldEmptyId3v2;

	// The ID3v2 tag a save writes: none for one an edit left empty (#269).
	Id3v2Tag? SavedId3v2 => EmptiedId3.Written (Id3v2Tag, _heldEmptyId3v2);

	// After a save over the file the object describes, it holds the tag that file holds, as a fresh read of it does: a
	// tag the save dropped is no longer the file's, and stays for a caller who holds it as a view creates one
	// (ResetToNew) (#269). The source is SavedOverSource.SourceFor, taken before the save wrote; the check runs only
	// when the save dropped a tag or wrote over an empty one.
	FileWriteResult Saved (FileWriteResult result, string path, IFileSystem? fileSystem, string? source)
	{
		if (!result.IsSuccess)
			return Source.Saved (result);
		_creation?.Settle ([Id3v2Tag]);
		var written = SavedId3v2;
		if ((_heldEmptyId3v2 is not null || (Id3v2Tag is not null && written is null) || _creation?.Holds (Id3v2Tag) == true)
			&& SavedOverSource.WroteOver (SourcePath, _sourceFileSystem, source, path, fileSystem ?? _sourceFileSystem)) {
			if (written is null)
				Id3v2Tag?.ResetToNew ();
			_heldEmptyId3v2 = EmptiedId3.HeldEmpty (written);
			_creation?.Written ();
		}
		return Source.Saved (result);
	}

	// The file a path save writes over, taken before it writes: an object read from data writes from the bytes it holds.
	string? HeldSource (string path, IFileSystem? fileSystem) =>
		SourcePath ?? (_originalData is { } held ? SavedOverSource.SourceFor (null, path, fileSystem, held) : null);

	// Same bytes as Render. Sound is copied in chunks. The destination is seekable, so the form
	// size and DSTI offsets are patched after the copy. DSTI values are taken from the source
	// because the destination stream does not have to be readable.
	FileWriteResult SaveStreaming (string path, IFileSystem? fileSystem, CancellationToken cancellationToken)
	{
		if (_originalData is not null) {
			var id3Bytes = SavedId3v2?.Render ().ToArray ();
			if (cancellationToken.IsCancellationRequested)
				return FileWriteResult.Failure ("Failed to re-read source file: Operation was cancelled");

			var held = _originalData;
			var stream = new MemoryStream (held, writable: false);
			try {
				return WriteFrom (path, stream, held.Length, fileSystem, opened: null, id3Bytes);
			} finally {
				stream.Dispose ();
			}
		}

		if (SourcePath is not { Length: > 0 } sourcePath)
			return FileWriteResult.Failure (NoSourcePath);

		if (!PathSave.TryOpen (sourcePath, fileSystem, out var opened, out var error))
			return error;

		byte[]? renderedId3;
		try {
			renderedId3 = SavedId3v2?.Render ().ToArray ();
		} catch {
			opened!.Dispose ();
			throw;
		}

		if (cancellationToken.IsCancellationRequested) {
			opened!.Dispose ();
			return FileWriteResult.Failure ("Failed to re-read source file: Operation was cancelled");
		}

		return WriteFrom (path, opened!.Stream, opened.Length, fileSystem, opened, renderedId3);
	}

	FileWriteResult WriteFrom (string path, Stream source, long length, IFileSystem? fileSystem, OpenedFile? opened, byte[]? id3Bytes)
	{
		var chunk = StreamCopy.Rent ();
		try {
			if (opened is not null)
				return PathSave.Replace (path, opened, output => WriteBody (source, length, output, chunk, id3Bytes));

			return AtomicFileWriter.WriteStream (path, fileSystem, output => WriteBody (source, length, output, chunk, id3Bytes));
		} finally {
			// Held bytes pass a null open. The caller disposes that stream. A windowed open is closed
			// here as well, including when the destination is never created.
			opened?.Dispose ();
			StreamCopy.Return (chunk);
		}
	}

	void WriteBody (Stream source, long length, Stream output, byte[] chunk, byte[]? id3Bytes)
	{
		var trailer = FindTrailerStart (source, length, chunk);
		var limit = trailer >= 0 ? trailer : length;
		if (id3Bytes is null && !ContainsId3 (source, limit, chunk)) {
			if (length > 0) {
				source.Position = 0;
				StreamCopy.Copy (source, output, length, chunk);
			}

			return;
		}

		var removed = new List<(long Offset, long Length)> ();
		var dsti = new List<(long At, ulong Value)> ();
		long outPos = 0;
		var headerBytes = limit < 16 ? limit : 16;
		if (headerBytes > 0) {
			source.Position = 0;
			StreamCopy.Copy (source, output, headerBytes, chunk);
			outPos = headerBytes;
		}

		var header = new byte[12];
		var offset = 16L;
		while (offset + 12 <= limit) {
			ReadExact (source, offset, header, 12);
			var declared = BinaryPrimitives.ReadUInt64BigEndian (header.AsSpan (4));
			var fits = TryChunkEnd (offset, declared, limit, out var chunkEnd);
			var available = (ulong)(limit - offset - 12);
			var dataLength = fits ? declared : available;
			var id3 = IsId (header, (byte)'I', (byte)'D', (byte)'3', (byte)' ');
			var dstiChunk = IsId (header, (byte)'D', (byte)'S', (byte)'T', (byte)'I');

			if (id3) {
				var skipEnd = fits ? chunkEnd : limit;
				if (skipEnd > offset)
					removed.Add ((offset, skipEnd - offset));
				offset = skipEnd;
				if (!fits)
					break;
				continue;
			}

			if (!fits) {
				output.Write (header, 0, 4);
				outPos += 4;
				WriteBe (output, chunk, dataLength);
				outPos += 8;
			} else if (!dstiChunk || dataLength < 12) {
				source.Position = offset;
				var count = chunkEnd - offset;
				StreamCopy.Copy (source, output, count, chunk);
				outPos += count;
				offset = chunkEnd;
				continue;
			} else {
				output.Write (header, 0, 12);
				outPos += 12;
			}

			if (dstiChunk && dataLength >= 12) {
				var region = dataLength - (dataLength % 12);
				var entryAt = offset + 12;
				var entries = region / 12;
				for (var i = 0UL; i < entries; i++) {
					ReadExact (source, entryAt, header, 12);
					dsti.Add ((outPos, BinaryPrimitives.ReadUInt64BigEndian (header.AsSpan (0, 8))));
					output.Write (header, 0, 12);
					outPos += 12;
					entryAt += 12;
				}

				var rest = (long)dataLength - (long)region;
				if (rest > 0) {
					source.Position = offset + 12 + (long)region;
					StreamCopy.Copy (source, output, rest, chunk);
					outPos += rest;
				}
			} else if (dataLength > 0) {
				source.Position = offset + 12;
				StreamCopy.Copy (source, output, (long)dataLength, chunk);
				outPos += (long)dataLength;
			}

			if (!fits) {
				if ((dataLength & 1) != 0) {
					chunk[0] = 0;
					output.Write (chunk, 0, 1);
					outPos++;
				}

				break;
			}

			var pad = chunkEnd - (offset + 12 + (long)dataLength);
			if (pad > 0) {
				source.Position = offset + 12 + (long)dataLength;
				StreamCopy.Copy (source, output, pad, chunk);
				outPos += pad;
			}

			offset = chunkEnd;
		}

		if (id3Bytes is not null) {
			if ((outPos & 1) != 0) {
				chunk[0] = 0;
				output.Write (chunk, 0, 1);
				outPos++;
			}

			chunk[0] = (byte)'I';
			chunk[1] = (byte)'D';
			chunk[2] = (byte)'3';
			chunk[3] = (byte)' ';
			output.Write (chunk, 0, 4);
			outPos += 4;
			WriteBe (output, chunk, (ulong)id3Bytes.Length);
			outPos += 8;
			StreamCopy.Write (output, id3Bytes, chunk);
			outPos += id3Bytes.Length;
			if ((id3Bytes.Length & 1) != 0) {
				chunk[0] = 0;
				output.Write (chunk, 0, 1);
				outPos++;
			}
		}

		var formEnd = outPos;
		if (trailer >= 0 && trailer < length) {
			source.Position = trailer;
			StreamCopy.Copy (source, output, length - trailer, chunk);
		}

		if (formEnd >= 12) {
			output.Position = 4;
			WriteBe (output, chunk, (ulong)(formEnd - 12));
		}

		foreach (var entry in dsti) {
			var rebased = RebaseOffset (entry.Value, removed);
			if (rebased == entry.Value)
				continue;

			output.Position = entry.At;
			WriteBe (output, chunk, rebased);
		}
	}

	static bool ContainsId3 (Stream source, long limit, byte[] chunk)
	{
		var header = new byte[12];
		var offset = 16L;
		while (offset + 12 <= limit) {
			ReadExact (source, offset, header, 12);
			if (IsId (header, (byte)'I', (byte)'D', (byte)'3', (byte)' '))
				return true;

			var declared = BinaryPrimitives.ReadUInt64BigEndian (header.AsSpan (4));
			if (!TryChunkEnd (offset, declared, limit, out var next))
				return false;

			offset = next;
		}

		return false;
	}

	// ID3v1 is the last 128 bytes. An APE tag ends at EOF, or just before that ID3v1.
	static long FindTrailerStart (Stream source, long length, byte[] chunk)
	{
		const int localChunkStart = 16;
		if (length < localChunkStart)
			return -1;

		long? id3Start = null;
		if (length >= localChunkStart + Id3v1Tag.TagSize) {
			ReadExact (source, length - Id3v1Tag.TagSize, chunk, Id3v1Tag.TagSize);
			if (Id3v1Tag.Read (chunk.AsSpan (0, Id3v1Tag.TagSize)).IsSuccess)
				id3Start = length - Id3v1Tag.TagSize;
		}

		var footerEnd = id3Start ?? length;
		if (footerEnd < localChunkStart + ApeTagFooter.Size)
			return id3Start ?? -1;

		var footerOffset = footerEnd - ApeTagFooter.Size;
		ReadExact (source, footerOffset, chunk, ApeTagFooter.Size);
		var parsed = ApeTagFooter.Parse (chunk.AsSpan (0, ApeTagFooter.Size));
		if (!parsed.IsSuccess || parsed.Footer is null)
			return id3Start ?? -1;

		var apeStart = ApeStart (source, footerEnd, parsed.Footer, localChunkStart);
		if (apeStart < localChunkStart)
			apeStart = footerOffset;

		return apeStart;
	}

	static long ApeStart (Stream source, long footerEnd, ApeTagFooter footer, long floor)
	{
		var tagSize = (long)footer.TagSize;
		if (tagSize < ApeTagFooter.Size)
			return -1;

		var start = footerEnd - tagSize;
		if (start < 0)
			return -1;

		return start - ApeTagLocation.HeaderSpan (source, footer, footerEnd, floor);
	}

	static void ReadExact (Stream source, long offset, byte[] buffer, int count)
	{
		source.Position = offset;
		var got = 0;
		while (got < count) {
			var read = source.Read (buffer, got, count - got);
			if (read <= 0)
				throw new EndOfStreamException ("The source ended before the requested bytes were copied");

			got += read;
		}
	}

	static bool TryChunkEnd (long offset, ulong declared, long limit, out long chunkEnd)
	{
		var available = (ulong)(limit - offset - 12);
		if (declared > available) {
			chunkEnd = limit;
			return false;
		}

		var end = offset + 12 + (long)declared;
		if ((declared & 1) != 0 && end < limit)
			end++;

		chunkEnd = end;
		return true;
	}

	static bool IsId (byte[] header, byte b0, byte b1, byte b2, byte b3) =>
		header[0] == b0 && header[1] == b1 && header[2] == b2 && header[3] == b3;

	static void WriteBe (Stream output, byte[] chunk, ulong value)
	{
		BinaryPrimitives.WriteUInt64BigEndian (chunk.AsSpan (0, 8), value);
		output.Write (chunk, 0, 8);
	}

	static ulong RebaseOffset (ulong offset, List<(long Offset, long Length)> removed)
	{
		ulong shift = 0;
		foreach (var range in removed) {
			var rangeEnd = (ulong)range.Offset + (ulong)range.Length;
			if (offset >= rangeEnd)
				shift += (ulong)range.Length;
		}

		return offset - shift;
	}

	private static bool HasId3Chunk (byte[] data)
	{
		if (data.Length < 16)
			return false;

		// The same trailer the writer copies after FRM8. Do not read it as a chunk.
		var trailer = FindNonChunkTrailerStart (data);
		var limit = trailer >= 0 ? trailer : data.Length;
		var offset = 16;
		while (offset + 12 <= limit) {
			if (IsChunkId (data, offset, (byte)'I', (byte)'D', (byte)'3', (byte)' '))
				return true;

			if (!TryGetChunkEnd (data, offset, limit, out var next))
				break;
			offset = next;
		}

		return false;
	}

	private static void CopySkippingId3Chunks (
		MemoryStream destination,
		byte[] original,
		List<RemovedRange> removed,
		List<(int Position, int Length)> dstiRegions,
		out int trailerOffset)
	{
		// Locate from EOF. A chunk walk would treat APE items as a ckDataSize and rewrite them.
		trailerOffset = FindNonChunkTrailerStart (original);
		var limit = trailerOffset >= 0 ? trailerOffset : original.Length;

		var headerBytes = limit < 16 ? limit : 16;
		if (headerBytes > 0)
			destination.Write (original, 0, headerBytes);

		var offset = 16;
		while (offset + 12 <= limit) {
			var fits = TryGetChunkEnd (original, offset, limit, out var chunkEnd);
			var available = (ulong)(limit - offset - 12);
			var declared = BinaryPrimitives.ReadUInt64BigEndian (original.AsSpan (offset + 4, 8));
			var dataLength = fits ? declared : available;
			var dataLengthInt = (int)dataLength;

			if (IsChunkId (original, offset, (byte)'I', (byte)'D', (byte)'3', (byte)' ')) {
				var skipEnd = fits ? chunkEnd : limit;
				if (skipEnd > offset)
					removed.Add (new RemovedRange (offset, skipEnd - offset));
				offset = skipEnd;
				if (!fits)
					break;
				continue;
			}

			var chunkStart = (int)destination.Length;
			if (!fits) {
				// ckDataSize past the bytes kept in the form must shrink.
				// Otherwise the appended ID3 sits inside the declared data and will not re-read.
				destination.Write (original, offset, 4);
				WriteUInt64BE (destination, dataLength);
				if (dataLengthInt > 0)
					destination.Write (original, offset + 12, dataLengthInt);

				// Pad is not part of ckDataSize. Keep the following chunk on an even offset.
				if ((dataLength & 1) != 0)
					destination.WriteByte (0);
			} else {
				destination.Write (original, offset, chunkEnd - offset);
			}

			if (IsChunkId (original, offset, (byte)'D', (byte)'S', (byte)'T', (byte)'I') && dataLengthInt >= 12)
				dstiRegions.Add ((chunkStart + 12, dataLengthInt - (dataLengthInt % 12)));

			if (!fits)
				break;

			offset = chunkEnd;
		}

		// Fewer than 12 bytes are not a chunk. Leaving them in the form makes a fake chunk.
		// Drop that tail on write and on clear. A located trailer is copied after the form.
	}

	// ID3v1 is the last 128 bytes. An APE tag ends at EOF, or just before that ID3v1.
	// TagSize includes the footer and the items, and excludes a header.
	private static int FindNonChunkTrailerStart (byte[] data)
	{
		const int localChunkStart = 16;
		if (data.Length < localChunkStart)
			return -1;

		var end = data.Length;
		int? id3Start = null;
		if (end >= localChunkStart + Id3v1Tag.TagSize && IsId3v1 (data, end - Id3v1Tag.TagSize))
			id3Start = end - Id3v1Tag.TagSize;

		var footerEnd = id3Start ?? end;
		if (footerEnd < localChunkStart + ApeTagFooter.Size)
			return id3Start ?? -1;

		var footerOffset = footerEnd - ApeTagFooter.Size;
		var parsed = ApeTagFooter.Parse (data.AsSpan (footerOffset, ApeTagFooter.Size));
		if (!parsed.IsSuccess || parsed.Footer is null)
			return id3Start ?? -1;

		var apeStart = ApeContentStart (data, footerEnd, parsed.Footer, localChunkStart);
		// TagSize does not fit in front of the footer. Keep the 32-byte footer only.
		if (apeStart < localChunkStart)
			apeStart = footerOffset;

		return apeStart;
	}

	// Negative when TagSize cannot hold the footer or would start before byte 0.
	private static int ApeContentStart (byte[] data, int footerEnd, ApeTagFooter footer, int floor)
	{
		var tagSize = (long)footer.TagSize;
		if (tagSize < ApeTagFooter.Size)
			return -1;

		var start = footerEnd - tagSize;
		if (start < 0)
			return -1;

		// TagSize does not include a header; ApeTagFooter.HeaderIn decides whether there is one, after the form header.
		return (int)start - ApeTagLocation.HeaderSpan (data, footer, footerEnd, floor);
	}

	private static bool IsId3v1 (byte[] data, int offset)
	{
		if (offset < 0 || offset + Id3v1Tag.TagSize > data.Length)
			return false;

		return Id3v1Tag.Read (data.AsSpan (offset, Id3v1Tag.TagSize)).IsSuccess;
	}

	// DSTI entries are absolute file offsets. Only an offset past a removed range moves.
	private static void RebaseDstiEntries (
		byte[] rendered,
		List<(int Position, int Length)> dstiRegions,
		List<RemovedRange> removed)
	{
		if (removed.Count == 0)
			return;

		foreach (var region in dstiRegions) {
			var entries = region.Length / 12;
			for (var i = 0; i < entries; i++) {
				var at = region.Position + (i * 12);
				if (at < 0 || at + 8 > rendered.Length)
					break;

				var entryOffset = BinaryPrimitives.ReadUInt64BigEndian (rendered.AsSpan (at, 8));
				var rebased = RebaseFileOffset (entryOffset, removed);
				if (rebased != entryOffset)
					BinaryPrimitives.WriteUInt64BigEndian (rendered.AsSpan (at, 8), rebased);
			}
		}
	}

	private static ulong RebaseFileOffset (ulong offset, List<RemovedRange> removed)
	{
		ulong shift = 0;
		foreach (var range in removed) {
			var rangeEnd = (ulong)range.Offset + (ulong)range.Length;
			if (offset >= rangeEnd)
				shift += (ulong)range.Length;
		}

		return offset - shift;
	}

	// Returns false when ckDataSize runs past limit. chunkEnd includes the pad byte when one is present.
	private static bool TryGetChunkEnd (byte[] data, int offset, out int chunkEnd) =>
		TryGetChunkEnd (data, offset, data.Length, out chunkEnd);

	private static bool TryGetChunkEnd (byte[] data, int offset, int limit, out int chunkEnd)
	{
		var declared = BinaryPrimitives.ReadUInt64BigEndian (data.AsSpan (offset + 4, 8));
		var available = (ulong)(limit - offset - 12);
		if (declared > available) {
			chunkEnd = limit;
			return false;
		}

		var end = offset + 12 + (int)declared;
		if ((declared & 1) != 0 && end < limit)
			end++;

		chunkEnd = end;
		return true;
	}

	private static bool IsChunkId (byte[] data, int offset, byte b0, byte b1, byte b2, byte b3) =>
		data[offset] == b0
		&& data[offset + 1] == b1
		&& data[offset + 2] == b2
		&& data[offset + 3] == b3;

	private static void WriteUInt64BE (Stream stream, ulong value)
	{
		for (int i = 7; i >= 0; i--)
			stream.WriteByte ((byte)(value >> (i * 8)));
	}

	/// <summary>
	/// Releases resources used by this instance.
	/// </summary>
	public void Dispose ()
	{
		if (_disposed) return;
		_originalData = null;
		Id3v2Tag = null;
		Properties = null;
		_disposed = true;
	}
}
