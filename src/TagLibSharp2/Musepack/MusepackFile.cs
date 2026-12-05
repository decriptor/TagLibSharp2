// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using TagLibSharp2.Ape;
using TagLibSharp2.Core;

#pragma warning disable CA2000 // Dispose objects before losing scope - factory method pattern

namespace TagLibSharp2.Musepack;

/// <summary>
/// Represents the result of parsing a Musepack file.
/// </summary>
public readonly struct MusepackFileReadResult : IEquatable<MusepackFileReadResult>, ISourceRecorder
{
	/// <summary>
	/// Gets the parsed Musepack file, or null if parsing failed.
	/// </summary>
	public MusepackFile? File { get; }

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

	private MusepackFileReadResult (MusepackFile? file, string? error)
	{
		File = file;
		Error = error;
	}

	/// <summary>
	/// Creates a successful parse result.
	/// </summary>
	/// <param name="file">The parsed Musepack file.</param>
	/// <returns>A successful result containing the file.</returns>
	public static MusepackFileReadResult Success (MusepackFile file) => new (file, null);

	/// <summary>
	/// Creates a failed parse result.
	/// </summary>
	/// <param name="error">The error message describing the failure.</param>
	/// <returns>A failed result containing the error.</returns>
	public static MusepackFileReadResult Failure (string error) => new (null, error);

	/// <inheritdoc/>
	public bool Equals (MusepackFileReadResult other) =>
		Equals (File, other.File) && Error == other.Error;

	/// <inheritdoc/>
	public override bool Equals (object? obj) =>
		obj is MusepackFileReadResult other && Equals (other);

	/// <inheritdoc/>
	public override int GetHashCode () => HashCode.Combine (File, Error);

	/// <summary>
	/// Determines whether two results are equal.
	/// </summary>
	public static bool operator == (MusepackFileReadResult left, MusepackFileReadResult right) =>
		left.Equals (right);

	/// <summary>
	/// Determines whether two results are not equal.
	/// </summary>
	public static bool operator != (MusepackFileReadResult left, MusepackFileReadResult right) =>
		!left.Equals (right);
}

/// <summary>
/// Represents a Musepack (.mpc, .mp+, .mpp) audio file.
/// Supports both SV7 (MP+) and SV8 (MPCK) stream formats.
/// </summary>
public sealed class MusepackFile : IMediaFile, IPictureSkippable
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
	private const int MinHeaderSize = 4;

	// SV7 magic: "MP+" followed by version nibble
	private static readonly byte[] SV7Magic = "MP+"u8.ToArray ();

	// SV8 magic: "MPCK"
	private static readonly byte[] SV8Magic = "MPCK"u8.ToArray ();

	// SV7 sample rate table
	private static readonly int[] SampleRateTable = [44100, 48000, 37800, 32000];

	// Samples per frame for SV7
	private const int SamplesPerFrameSV7 = 1152;

	private byte[] _originalData = [];

	// The audio: SV7's frames after its 24-byte header, or SV8's audio packets (AP), which end where the seek table (ST)
	// and the stream end (SE) packets begin. The trailing tags (APEv2, Lyrics3, ID3v1) are not audio. Neither stream
	// version has a bitrate field, so the bitrate is these bytes over the duration (#285).
	private long _audioStart;
	private long _audioEnd;

	private const int SV7HeaderSize = 24;

	// A stream read stops at the first audio packet; a file with more header packets than this is read whole.
	private const int MaxHeaderPackets = 64;
	private const int MaxLaterHeaderPacketBytes = 1024;

	/// <summary>
	/// Gets the source file path if the file was read from disk.
	/// </summary>
	public string? SourcePath { get; private set; }

	private IFileSystem? _sourceFileSystem;

	private MusepackFile () { }

	/// <summary>Stream version (7 for SV7, 8 for SV8)</summary>
	public int StreamVersion { get; private set; }

	/// <summary>Sample rate in Hz</summary>
	public int SampleRate { get; private set; }

	/// <summary>Number of audio channels</summary>
	public int Channels { get; private set; }

	/// <summary>Frame count (SV7 only)</summary>
	public uint FrameCount { get; private set; }

	/// <summary>Total samples (SV8, or calculated from frame count for SV7)</summary>
	public ulong TotalSamples { get; private set; }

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
	public MediaFormat Format => MediaFormat.Musepack;

	/// <summary>
	/// Parse a Musepack file from byte data.
	/// </summary>
	public static MusepackFileReadResult Read (ReadOnlySpan<byte> data) =>
		SourceLength.Recorded (Parse (data), data.Length);

	// The parse of Read without the length it records: a stream reader parses part of the stream and records the
	// stream's length.
	static MusepackFileReadResult Parse (ReadOnlySpan<byte> data, int tagFloor = 0)
	{
		if (data.Length < MinHeaderSize)
			return MusepackFileReadResult.Failure ("Invalid Musepack file: data too short for magic");

		// Check for SV7 magic "MP+"
		if (data[..3].SequenceEqual (SV7Magic))
			return ParseSV7 (data, tagFloor);

		// Check for SV8 magic "MPCK"
		if (data.Length >= 4 && data[..4].SequenceEqual (SV8Magic))
			return ParseSV8 (data, tagFloor);

		return MusepackFileReadResult.Failure ("Invalid Musepack file: missing magic (expected 'MP+' or 'MPCK')");
	}

	/// <summary>
	/// Parse SV7 format (MP+ magic).
	/// </summary>
	private static MusepackFileReadResult ParseSV7 (ReadOnlySpan<byte> data, int tagFloor)
	{
		// SV7 Header structure:
		// [0-2] Magic "MP+"
		// [3] Stream version in the low nibble. The high nibble holds flags such as PNS.
		// [4-7] Frame count (32-bit LE)
		// [8-9] Max level
		// [10] Sample-rate index in the low 2 bits

		if (data.Length < 16)
			return MusepackFileReadResult.Failure ("Invalid Musepack file: data too short for SV7 header");

		var file = new MusepackFile ();

		// The stream version is the low nibble. 0x17 is SV7 with the PNS flag in the high nibble.
		file.StreamVersion = data[3] & 0x0F;

		// Validate version (should be 7 for SV7)
		if (file.StreamVersion < 4 || file.StreamVersion > 7)
			return MusepackFileReadResult.Failure ($"Invalid Musepack file: unsupported SV7 version ({file.StreamVersion})");

		// Frame count (bytes 4-7, LE)
		file.FrameCount = BinaryPrimitives.ReadUInt32LittleEndian (data.Slice (4, 4));

		// The sample-rate index is the low 2 bits of the byte at offset 10.
		var sampleRateIndex = data[10] & 0x3;
		file.SampleRate = SampleRateTable[sampleRateIndex];

		// Channels: SV7 is always stereo unless mid-side only flag set
		// For simplicity, default to 2 channels
		file.Channels = 2;

		// Calculate total samples from frame count
		file.TotalSamples = (ulong)file.FrameCount * SamplesPerFrameSV7;

		// Store original data
		file._originalData = data.ToArray ();
		file._audioStart = SV7HeaderSize;
		file._audioEnd = ApeTagLocation.Locate (data).AudioEnd;

		// Calculate audio properties
		file.CalculateProperties ();

		// Parse APEv2 tag at end of file
		file.ParseApeTag (data, tagFloor);

		return MusepackFileReadResult.Success (file);
	}

	/// <summary>
	/// Parse SV8 format (MPCK magic).
	/// </summary>
	private static MusepackFileReadResult ParseSV8 (ReadOnlySpan<byte> data, int tagFloor)
	{
		// SV8 is packet-based format
		// Magic "MPCK" followed by packets
		// We need to find the SH (Stream Header) packet

		if (data.Length < 8)
			return MusepackFileReadResult.Failure ("Invalid Musepack file: data too short for SV8 header");

		var file = new MusepackFile {
			StreamVersion = 8
		};

		// Parse packets starting after magic
		var offset = 4;
		while (offset + 3 <= data.Length) {
			// Packet key (2 bytes)
			var key = data.Slice (offset, 2);
			offset += 2;

			// Packet size (variable-length integer), counting the key and the size field itself: a packet of 128 bytes
			// or more has a size of two bytes or more.
			var sizeResult = ReadVarInt (data, offset);
			if (!sizeResult.Success)
				break;

			var header = 2 + (sizeResult.NewOffset - offset);
			offset = sizeResult.NewOffset;
			// The size is a 63-bit number from the file: past the bytes left is no packet, and must not truncate to a small one.
			if (sizeResult.Value < (ulong)header || sizeResult.Value - (ulong)header > (ulong)(data.Length - offset))
				break;
			var payloadSize = (int)sizeResult.Value - header;

			// Parse SH (Stream Header) packet
			if (key[0] == 'S' && key[1] == 'H') {
				if (payloadSize > 0)
					ParseSV8StreamHeader (data.Slice (offset, payloadSize), file);
				break; // Found what we need
			}

			// Skip to next packet
			offset += payloadSize;
		}

		// Defaults if SH packet not found
		if (file.SampleRate == 0)
			file.SampleRate = 44100;
		if (file.Channels == 0)
			file.Channels = 2;

		// Store original data
		file._originalData = data.ToArray ();
		var tagsAt = ApeTagLocation.Locate (data).AudioEnd;
		file._audioStart = FindAudioPackets (data, tagFloor > 0 ? tagFloor : data.Length, tagsAt, out var audioEnd);
		file._audioEnd = audioEnd;

		// Calculate audio properties
		file.CalculateProperties ();

		// Parse APEv2 tag at end of file
		file.ParseApeTag (data, tagFloor);

		return MusepackFileReadResult.Success (file);
	}

	/// <summary>
	/// Where the audio packets of an SV8 stream start and end. The packets before the first AP packet are walked: the
	/// Seek Table Offset (SO) packet holds the offset of the Seek Table (ST) packet from its own start, and the audio
	/// ends there when that is past the audio start. With no such packet the audio ends where the tags begin. Within
	/// <paramref name="limit"/> bytes the walk ends at the first AP packet, or where the bytes run out, which is the
	/// audio start of a read that holds the header packets alone.
	/// </summary>
	static long FindAudioPackets (ReadOnlySpan<byte> data, int limit, long tagsAt, out long audioEnd)
	{
		const int MaxPackets = 64;
		limit = Math.Min (limit, data.Length);
		long seekTableAt = -1;
		var offset = 4;
		for (var packets = 0; packets < MaxPackets && offset + 3 <= limit; packets++) {
			var key = data.Slice (offset, 2);
			if (key[0] == 'A' && key[1] == 'P')
				break;

			// A packet's size counts its key and the size itself (SV8 stream specification), so it is at least that long.
			var size = ReadVarInt (data, offset + 2);
			if (!size.Success || size.Value < (ulong)(size.NewOffset - offset) || size.Value > (ulong)(limit - offset))
				break;

			if (key[0] == 'S' && key[1] == 'O') {
				var seek = ReadVarInt (data, size.NewOffset);
				if (seek.Success && seek.NewOffset <= offset + (long)size.Value && seek.Value <= long.MaxValue / 2)
					seekTableAt = offset + (long)seek.Value;
			}

			offset += (int)size.Value;
		}

		audioEnd = seekTableAt > offset && seekTableAt <= tagsAt ? seekTableAt : tagsAt;
		return offset;
	}

	/// <summary>
	/// Reads the stream header and the trailing APE tag. Audio packets stay on disk.
	/// </summary>
	internal static MusepackFileReadResult Read (Stream stream, string? sourcePath, IFileSystem? fileSystem) =>
		Read (stream, sourcePath, fileSystem, default);

	internal static MusepackFileReadResult Read (Stream stream, string? sourcePath, IFileSystem? fileSystem, MediaReadOptions options)
	{
		if (!stream.CanSeek && options.SkipPictures)
			return Read (new MemoryStream (StreamBytes.ReadToEnd (stream), writable: false), sourcePath, fileSystem, options);
		if (!stream.CanSeek)
			return Finish (Read (StreamBytes.ReadToEnd (stream)), sourcePath, fileSystem, keepPayload: sourcePath is null);

		var found = ApeTagTail.TryRead (stream, options.SkipPictures, out var tag, out var tagAt);
		stream.Position = 0;
		var magic = StreamBytes.ReadAtMost (stream, 4);
		using var kept = new MemoryStream ();
		StreamBytes.Append (kept, magic);
		long audioStartAt = -1;
		long seekTableAt = -1;
		if (magic.Length >= 3 && magic[0] == (byte)'M' && magic[1] == (byte)'P' && magic[2] == (byte)'+') {
			var rest = StreamBytes.ReadAtMost (stream, 12);
			StreamBytes.Append (kept, rest);
		} else {
			var headerPackets = 0;
			var sawStreamHeader = false;
			while (stream.Position + 3 <= stream.Length) {
				var packetAt = stream.Position;
				var key = StreamBytes.ReadAtMost (stream, 2);
				if (key.Length < 2 || !TryReadVarInt (stream, out var packetSize, out var sizeBytes)) {
					if (sawStreamHeader)
						audioStartAt = packetAt;
					break;
				}
				// The audio packets start here: the header packets are all the read keeps. Past the stream header only
				// the packets that stand in front of the audio are walked, and none that crosses into the tags.
				if (key[0] == (byte)'A' && key[1] == (byte)'P') {
					audioStartAt = packetAt;
					break;
				}

				var payloadLen = (long)packetSize - 2 - sizeBytes.Length;
				if (sawStreamHeader && (payloadLen < 0 || payloadLen > tagAt - stream.Position)) {
					audioStartAt = packetAt;
					break;
				}

				if (++headerPackets > MaxHeaderPackets) {
					if (sawStreamHeader)
						audioStartAt = packetAt;
					break;
				}
				// A header packet past the stream header larger than a small one (a chapter packet) is stepped over: its
				// size says where the next packet starts, and its bytes are not read. So is a packet of a key this reader
				// does not know, which a decoder skips (SV8 stream specification), as the span read skips it.
				if (sawStreamHeader && (!IsHeaderPacketKey (key) || payloadLen > MaxLaterHeaderPacketBytes)) {
					stream.Position += payloadLen;
					continue;
				}

				if (payloadLen < 0 || payloadLen > 1024 * 1024)
					break;

				var payload = StreamBytes.ReadAtMost (stream, (int)payloadLen);
				StreamBytes.Append (kept, key);
				StreamBytes.Append (kept, sizeBytes);
				StreamBytes.Append (kept, payload);
				if (key[0] == (byte)'S' && key[1] == (byte)'O' && ReadVarInt (payload, 0) is { Success: true, Value: <= long.MaxValue / 2 } seek)
					seekTableAt = packetAt + (long)seek.Value;
				sawStreamHeader |= key[0] == (byte)'S' && key[1] == (byte)'H';
			}

			if (sawStreamHeader && audioStartAt < 0)
				audioStartAt = stream.Position;
		}

		var header = kept.ToArray ();
		if (tagAt < Math.Max (header.Length, audioStartAt)) {
			stream.Position = 0;
			return Mark (Finish (Read (StreamBytes.ReadToEnd (stream)), sourcePath, fileSystem, keepPayload: sourcePath is null), options);
		}

		// The walk stopped where the audio starts; the Seek Table Offset packet it passed says where the audio ends.
		var tagsAt = ApeTagTail.AudioEnd (stream, found, tagAt);
		long? audioStart = null;
		var audioEnd = tagsAt;
		if (audioStartAt >= 0) {
			audioStart = audioStartAt;
			if (seekTableAt > audioStartAt && seekTableAt <= tagsAt)
				audioEnd = seekTableAt;
		}

		return Mark (Finish (SourceLength.Recorded (Parse (Join (header, tag), header.Length), stream.Length), sourcePath, fileSystem, keepPayload: false, audioStart, audioEnd), options);
	}

	static MusepackFileReadResult Mark (MusepackFileReadResult parsed, MediaReadOptions options)
	{
		if (options.SkipPictures && parsed.IsSuccess && parsed.File is not null) {
			parsed.File.MarkPicturesSkipped ();
		}

		return parsed;
	}

	// The packets SV8 puts between the stream header and the audio: replay gain, encoder info, the seek table offset and
	// table, and chapters.
	static bool IsHeaderPacketKey (byte[] key) =>
		key[0] switch {
			(byte)'R' => key[1] == (byte)'G',
			(byte)'E' => key[1] == (byte)'I',
			(byte)'S' => key[1] is (byte)'O' or (byte)'T',
			(byte)'C' => key[1] == (byte)'T',
			_ => false,
		};

	static bool TryReadVarInt (Stream stream, out ulong value, out byte[] raw)
	{
		var bytes = new List<byte> (4);
		value = 0;
		for (var i = 0; i < 9; i++) {
			var one = StreamBytes.ReadAtMost (stream, 1);
			if (one.Length == 0) {
				raw = [];
				return false;
			}

			bytes.Add (one[0]);
			value = (value << 7) | (uint)(one[0] & 0x7F);
			if ((one[0] & 0x80) == 0) {
				raw = bytes.ToArray ();
				return true;
			}
		}

		raw = [];
		return false;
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

	static MusepackFileReadResult Finish (
		MusepackFileReadResult result,
		string? sourcePath,
		IFileSystem? fileSystem,
		bool keepPayload,
		long? audioStart = null,
		long? audioEnd = null)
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
	/// Attempts to read a Musepack file from binary data.
	/// </summary>
	/// <param name="data">The file data.</param>
	/// <param name="file">When successful, contains the parsed file.</param>
	/// <returns>True if parsing succeeded; otherwise, false.</returns>
	public static bool TryRead (ReadOnlySpan<byte> data, out MusepackFile? file)
	{
		var result = Read (data);
		file = result.File;
		return result.IsSuccess;
	}

	/// <summary>
	/// Attempts to read a Musepack file from binary data.
	/// </summary>
	/// <param name="data">The file data.</param>
	/// <param name="file">When successful, contains the parsed file.</param>
	/// <returns>True if parsing succeeded; otherwise, false.</returns>
	public static bool TryRead (BinaryData data, out MusepackFile? file) =>
		TryRead (data.Span, out file);

	/// <summary>
	/// Checks if the data appears to be a valid Musepack file without fully parsing it.
	/// </summary>
	/// <param name="data">The data to check.</param>
	/// <returns>True if the data starts with "MPCK" (SV8) or "MP+" (SV7) magic bytes.</returns>
	public static bool IsValidFormat (ReadOnlySpan<byte> data)
	{
		// Need at least 3 bytes for minimum magic (MP+)
		if (data.Length < 3)
			return false;

		// Check for SV8 magic "MPCK"
		if (data.Length >= 4 && data[0] == 'M' && data[1] == 'P' && data[2] == 'C' && data[3] == 'K')
			return true;

		// Check for SV7 magic "MP+"
		return data[0] == 'M' && data[1] == 'P' && data[2] == '+';
	}

	/// <summary>
	/// Parse SV8 Stream Header (SH) packet payload.
	/// </summary>
	private static void ParseSV8StreamHeader (ReadOnlySpan<byte> payload, MusepackFile file)
	{
		if (payload.IsEmpty)
			return;

		var offset = 0;

		// Skip CRC32 (4 bytes) + Stream version (1 byte)
		// Per Musepack SV8 spec, SH payload starts with these 5 bytes
		if (payload.Length < 5)
			return;
		offset += 5;

		// Sample count (variable-length integer)
		var sampleCountResult = ReadVarInt (payload, offset);
		if (sampleCountResult.Success) {
			file.TotalSamples = sampleCountResult.Value;
			offset = sampleCountResult.NewOffset;
		} else {
			return;
		}

		// Beginning silence (variable-length integer)
		var silenceResult = ReadVarInt (payload, offset);
		if (silenceResult.Success) {
			offset = silenceResult.NewOffset;
		} else {
			return;
		}

		// The next 16 bits are packed MSB first: frequency index (3), max band (5),
		// channels minus 1 (4), mid-side (1), block power (3).
		if (offset >= payload.Length) return;
		var sampleRateIndex = payload[offset] >> 5;
		file.SampleRate = sampleRateIndex switch {
			0 => 44100,
			1 => 48000,
			2 => 37800,
			3 => 32000,
			_ => 44100
		};
		offset++;

		if (offset < payload.Length) {
			file.Channels = (payload[offset] >> 4) + 1;
		} else {
			file.Channels = 2;
		}
	}

	/// <summary>
	/// Read a variable-length integer from the data.
	/// </summary>
	private static (bool Success, ulong Value, int NewOffset) ReadVarInt (ReadOnlySpan<byte> data, int offset)
	{
		if (offset >= data.Length)
			return (false, 0, offset);

		ulong value = 0;
		int bytesRead = 0;
		const int maxBytes = 9; // Prevent infinite loop

		while (offset < data.Length && bytesRead < maxBytes) {
			var b = data[offset++];
			bytesRead++;

			// Shift existing value and add lower 7 bits
			value = (value << 7) | (uint)(b & 0x7F);

			// If high bit not set, this is the last byte
			if ((b & 0x80) == 0)
				return (true, value, offset);
		}

		return (false, value, offset);
	}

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
			16, // Musepack doesn't expose bits per sample directly, assume 16
			Channels,
			"Musepack"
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
	/// Read a Musepack file from disk.
	/// </summary>
	public static MusepackFileReadResult ReadFromFile (string path, IFileSystem? fileSystem = null)
	{
		var fs = fileSystem ?? DefaultFileSystem.Instance;
		var readResult = FileHelper.SafeReadAllBytes (path, fs);
		if (!readResult.IsSuccess)
			return MusepackFileReadResult.Failure ($"Failed to read file: {readResult.Error}");

		var result = Read (readResult.Data!.Value.Span);
		if (result.IsSuccess) {
			result.File!.SourcePath = path;
			result.File._sourceFileSystem = fs;
		}
		return result;
	}

	/// <summary>
	/// Read a Musepack file from disk asynchronously.
	/// </summary>
	public static async Task<MusepackFileReadResult> ReadFromFileAsync (
		string path,
		IFileSystem? fileSystem = null,
		CancellationToken cancellationToken = default)
	{
		var fs = fileSystem ?? DefaultFileSystem.Instance;
		var readResult = await FileHelper.SafeReadAllBytesAsync (path, fs, cancellationToken).ConfigureAwait (false);
		if (!readResult.IsSuccess)
			return MusepackFileReadResult.Failure ($"Failed to read file: {readResult.Error}");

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

		if (Source.Refuse ("Musepack", originalData.Length) is { } mismatch)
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

		if (Source.Refuse ("Musepack", originalData.Length) is { } mismatch)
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
		_originalData = [];
		SourcePath = null;
		_sourceFileSystem = null;
		_disposed = true;
	}
}
