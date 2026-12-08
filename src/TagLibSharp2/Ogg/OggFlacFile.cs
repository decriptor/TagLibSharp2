// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using TagLibSharp2.Core;
using TagLibSharp2.Xiph;

#pragma warning disable CA2000 // Dispose objects before losing scope - factory method pattern

namespace TagLibSharp2.Ogg;

/// <summary>
/// Represents the result of parsing an Ogg FLAC file.
/// </summary>
public readonly struct OggFlacFileReadResult : IEquatable<OggFlacFileReadResult>, ISourceRecorder
{
	/// <summary>
	/// Gets the parsed Ogg FLAC file, or null if parsing failed.
	/// </summary>
	public OggFlacFile? File { get; }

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

	private OggFlacFileReadResult (OggFlacFile? file, string? error)
	{
		File = file;
		Error = error;
	}

	/// <summary>
	/// Creates a successful parse result.
	/// </summary>
	/// <param name="file">The parsed Ogg FLAC file.</param>
	/// <returns>A successful result containing the file.</returns>
	public static OggFlacFileReadResult Success (OggFlacFile file) => new (file, null);

	/// <summary>
	/// Creates a failed parse result.
	/// </summary>
	/// <param name="error">The error message describing the failure.</param>
	/// <returns>A failed result containing the error.</returns>
	public static OggFlacFileReadResult Failure (string error) => new (null, error);

	/// <inheritdoc/>
	public bool Equals (OggFlacFileReadResult other) =>
		Equals (File, other.File) && Error == other.Error;

	/// <inheritdoc/>
	public override bool Equals (object? obj) =>
		obj is OggFlacFileReadResult other && Equals (other);

	/// <inheritdoc/>
	public override int GetHashCode () => HashCode.Combine (File, Error);

	/// <summary>
	/// Determines whether two results are equal.
	/// </summary>
	public static bool operator == (OggFlacFileReadResult left, OggFlacFileReadResult right) =>
		left.Equals (right);

	/// <summary>
	/// Determines whether two results are not equal.
	/// </summary>
	public static bool operator != (OggFlacFileReadResult left, OggFlacFileReadResult right) =>
		!left.Equals (right);
}

/// <summary>
/// Represents an Ogg FLAC (.oga/.ogg) file.
/// </summary>
public sealed class OggFlacFile : IMediaFile, IPictureSkippable, IFlacMetadataHost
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
		// A PICTURE packet that does not parse as a picture is held as a raw block; the stream walk left it out, so a
		// read that holds the bytes drops it too, and both render what a full read with its pictures cleared renders.
		_metadataBlocks.RemoveAll (block => block.Type == PictureBlockType);
	}

	const byte PictureBlockType = 6;

	/// <summary>The files this object describes; a save from caller bytes must be one of them (#178).</summary>
	internal SourceLength Source { get; } = new ();

	private const int MinHeaderSize = 27; // Minimum Ogg page header

	// The mapping's first packet: 0x7F "FLAC", the major and minor version, the 2-byte header packet count, "fLaC", and
	// the STREAMINFO block (a 4-byte block header and 34 bytes; Ogg FLAC mapping, RFC 9639 §8.2).
	private const int MappingHeaderSize = 13 + 4 + 34;

	// RFC 9639 section 8.1: the length after the 4-byte header is 24 bits. Do not wrap it.
	private const int MaxFlacBlockDataLength = 0xFFFFFF;
	internal const int MaxFlacMetadataPacketSize = 4 + MaxFlacBlockDataLength;

	private static readonly byte[] OggMagic = "OggS"u8.ToArray ();
	private static readonly byte[] FlacMagic = "FLAC"u8.ToArray ();

	private byte[] _originalData = Array.Empty<byte> ();
	private long _fileLength;

	// Where the audio pages start. The metadata packets, the VORBIS_COMMENT and PICTURE blocks among them, are in front
	// of them and are not audio: the bitrate is the audio pages' bytes over the duration (#285).
	private long _audioStart;

	// The last granule position: the stream's samples when STREAMINFO does not give them.
	private ulong _granuleSamples;
	private OggChainTotals? _chainTotals;
	private PacketWalkResult? _cachedWalk;

	// Counts packet walks. A cache hit does not increment. Test hook only.
	internal int PacketWalkCount { get; private set; }

	private string? _sourcePath;
	private IFileSystem? _sourceFileSystem;
	private readonly List<FlacMetadataBlock> _metadataBlocks = new ();

	// The PICTURE packets that parse as pictures (RFC 9639 §8.8), the file's pictures as a native FLAC file's PICTURE
	// blocks are (#284). _readPictures maps each picture read to the block bytes it was read from, which a save writes
	// back as they were; _metadataBlocks holds a slot where the first of them was, and the pictures are written there.
	private readonly List<FlacPicture> _pictures = new ();
	private readonly Dictionary<FlacPicture, byte[]> _readPictures = new (ByReference<FlacPicture>.Instance);
	private bool _disposed;

	private OggFlacFile () { }

	/// <summary>Sample rate in Hz</summary>
	public int SampleRate { get; private set; }

	/// <summary>Number of audio channels</summary>
	public int Channels { get; private set; }

	/// <summary>Bits per sample</summary>
	public int BitsPerSample { get; private set; }

	/// <summary>Total number of samples</summary>
	public ulong TotalSamples { get; private set; }

	/// <summary>Audio properties</summary>
	public AudioProperties Properties { get; private set; }

	/// <summary>Vorbis Comment metadata (null if not present)</summary>
	public VorbisComment? VorbisComment { get; private set; }

	VorbisComment? IFlacMetadataHost.VorbisComment {
		get => VorbisComment;
		set => VorbisComment = value;
	}

	IReadOnlyList<FlacPicture> IFlacMetadataHost.Pictures => _pictures;

	void IFlacMetadataHost.AddPicture (FlacPicture picture) => _pictures.Add (picture);

	// Every PICTURE packet goes, one that does not parse as a picture too: a set or a clear leaves no other cover.
	void IFlacMetadataHost.RemoveAllPictures ()
	{
		_pictures.Clear ();
		_metadataBlocks.RemoveAll (block => block.Type == PictureBlockType && block.Picture is null);
	}

	/// <summary>
	/// Returns the payload of the first preserved metadata block of <paramref name="type"/>,
	/// excluding the block header. Pictures are type 6; a PICTURE packet read as a picture gives the bytes it was read from.
	/// </summary>
	internal bool TryGetMetadataBlock (byte type, out byte[] data)
	{
		foreach (var block in _metadataBlocks) {
			if (block.Type == type) {
				data = block.Data;
				return true;
			}
		}

		data = Array.Empty<byte> ();
		return false;
	}

	/// <summary>
	/// Returns every preserved metadata payload of <paramref name="type"/>, in file order.
	/// Pictures are type 6. Test hook.
	/// </summary>
	internal List<byte[]> MetadataBlockPayloads (byte type)
	{
		var payloads = new List<byte[]> ();
		foreach (var block in _metadataBlocks) {
			if (block.Type == type)
				payloads.Add (block.Data);
		}

		return payloads;
	}

	/// <summary>
	/// Gets the source file path if the file was read from disk.
	/// </summary>
	public string? SourcePath => _sourcePath;

	/// <inheritdoc />
	/// <remarks>
	/// A view over the Vorbis comment and the PICTURE packets, as <see cref="FlacFile.Tag"/> is over a FLAC file's
	/// blocks: <see cref="Tag.Pictures"/> holds the PICTURE packets and the comment's METADATA_BLOCK_PICTURE fields, and
	/// a set writes PICTURE packets (#284). A file without a comment (it was removed) has a view whose first write
	/// creates one, and a write that leaves that comment empty removes it again, as on a FLAC file. Reading the view
	/// creates nothing. Null after Dispose.
	/// </remarks>
	public Tag? Tag => _disposed ? null : _tag ??= new FlacTag (this, NewComment);

	FlacTag? _tag;

	static VorbisComment NewComment () => new ();

	/// <inheritdoc />
	IMediaProperties? IMediaFile.AudioProperties => Properties;

	/// <inheritdoc />
	VideoProperties? IMediaFile.VideoProperties => null;

	/// <inheritdoc />
	ImageProperties? IMediaFile.ImageProperties => null;

	/// <inheritdoc />
	MediaTypes IMediaFile.MediaTypes => Properties is { IsValid: true } ? MediaTypes.Audio : MediaTypes.None;

	/// <inheritdoc />
	public MediaFormat Format => MediaFormat.OggFlac;

	/// <summary>
	/// Parse an Ogg FLAC file from byte data.
	/// </summary>
	public static OggFlacFileReadResult Read (ReadOnlySpan<byte> data) =>
		SourceLength.Recorded (Parse (data), data.Length);

	// The parse of Read without the length it records: a stream reader parses part of the stream and records the
	// stream's length.
	// granulePage: the page a stream read found the duration in; null when data is the whole file.
	static OggFlacFileReadResult Parse (ReadOnlySpan<byte> data, byte[]? granulePage = null, OggChainTotals? chain = null)
	{
		if (data.Length < MinHeaderSize)
			return OggFlacFileReadResult.Failure ("Invalid Ogg FLAC file: data too short for header");

		// Verify Ogg magic
		if (!data[..4].SequenceEqual (OggMagic))
			return OggFlacFileReadResult.Failure ("Invalid Ogg FLAC file: missing Ogg magic");

		// Find first packet and verify it's FLAC
		var firstPacketResult = ExtractFirstPacket (data);
		if (!firstPacketResult.IsSuccess)
			return OggFlacFileReadResult.Failure (firstPacketResult.Error!);

		var firstPacket = firstPacketResult.Data!;

		// Verify FLAC stream marker: 0x7F "FLAC"
		if (firstPacket.Length < 9 || firstPacket[0] != 0x7F)
			return OggFlacFileReadResult.Failure ("Invalid Ogg FLAC file: missing 0x7F marker");

		if (!firstPacket.AsSpan (1, 4).SequenceEqual (FlacMagic))
			return OggFlacFileReadResult.Failure ("Invalid Ogg FLAC file: missing FLAC magic");

		var file = new OggFlacFile ();

		// Parse FLAC mapping header
		// [0] 0x7F
		// [1-4] "FLAC"
		// [5] Major version
		// [6] Minor version
		// [7-8] Number of header packets (big-endian)
		// [9-12] "fLaC" (native FLAC marker)
		// [13+] STREAMINFO block

		if (firstPacket.Length < MappingHeaderSize)
			return OggFlacFileReadResult.Failure ("FLAC header too short for STREAMINFO");

		// Verify native FLAC marker
		if (!firstPacket.AsSpan (9, 4).SequenceEqual ("fLaC"u8))
			return OggFlacFileReadResult.Failure ("Missing native FLAC marker");

		// Parse STREAMINFO block
		var blockOffset = 13;
		var blockHeader = firstPacket[blockOffset];
		var blockType = blockHeader & 0x7F;

		if (blockType != 0) // Type 0 = STREAMINFO
			return OggFlacFileReadResult.Failure ($"Expected STREAMINFO block, got type {blockType}");

		var blockSize = (firstPacket[blockOffset + 1] << 16) |
						(firstPacket[blockOffset + 2] << 8) |
						firstPacket[blockOffset + 3];

		if (blockSize != 34)
			return OggFlacFileReadResult.Failure ($"Invalid STREAMINFO size: {blockSize}");

		var streamInfoOffset = blockOffset + 4;
		ParseStreamInfo (firstPacket.AsSpan (streamInfoOffset, 34), file);

		// Store original data
		file._originalData = data.ToArray ();

		// Parse Vorbis Comment from subsequent Ogg pages
		var headerBytes = file.ParseVorbisComment (data);
		file._audioStart = headerBytes;

		// Chained files sum every link's duration and audio bytes (#309); single-link files stay on the tail-page path (#175, #185).
		var tailPage = granulePage is null ? OggWindow.GranulePage (data) : granulePage.AsSpan ();
		if (granulePage is null && chain is null)
			chain = OggWindow.ReadChain (data, tailPage, OggHeaderKind.Flac, headerBytes);

		file._chainTotals = chain;
		file._granuleSamples = OggWindow.DurationGranule (data, headerBytes, tailPage);

		// Calculate audio properties
		file.CalculateProperties ();

		return OggFlacFileReadResult.Success (file);
	}

	/// <summary>
	/// Reads header pages and stops at the first FLAC audio page. Cluster-sized audio is not copied.
	/// </summary>
	internal static OggFlacFileReadResult Read (Stream stream, string? sourcePath, IFileSystem? fileSystem) =>
		Read (stream, sourcePath, fileSystem, default);

	internal static OggFlacFileReadResult Read (Stream stream, string? sourcePath, IFileSystem? fileSystem, MediaReadOptions options)
	{
		if (!stream.CanSeek && options.SkipPictures)
			return Read (new MemoryStream (StreamBytes.ReadToEnd (stream), writable: false), sourcePath, fileSystem, options);
		if (!stream.CanSeek) {
			var copied = Read (StreamBytes.ReadToEnd (stream));
			return WithSource (copied, sourcePath, fileSystem, sourcePath is null ? null : stream.CanSeek ? stream.Length : null);
		}

		var headers = OggWindow.ReadHeaders (stream, OggHeaderKind.Flac, options.SkipPictures, out var headerEnd);
		var granulePage = OggWindow.ReadGranulePage (stream);
		var chain = OggWindow.ReadChain (stream, headers, granulePage, OggHeaderKind.Flac, headerEnd);
		var result = SourceLength.Recorded (Parse (headers, granulePage, chain), stream.Length);
		if (options.SkipPictures && result.IsSuccess && result.File is not null)
			result.File.MarkPicturesSkipped ();
		return WithSource (result, sourcePath, fileSystem, stream.Length, headerEnd);
	}

	static OggFlacFileReadResult WithSource (OggFlacFileReadResult result, string? sourcePath, IFileSystem? fileSystem, long? fileLength, long? headerEnd = null)
	{
		if (!result.IsSuccess || result.File is null)
			return result;

		var file = result.File;
		file._sourcePath = sourcePath;
		file._sourceFileSystem = fileSystem;
		if (fileLength is long length) {
			file._fileLength = length;
			// A windowed read parsed the header pages alone (a skip read, rebuilt ones): where the audio starts is the
			// file's.
			if (headerEnd is long audioStart)
				file._audioStart = audioStart;
			file._originalData = [];
			file._cachedWalk = null;
			file.CalculateProperties ();
		}

		return result;
	}

	/// <summary>
	/// Attempts to read an Ogg FLAC file from binary data.
	/// </summary>
	/// <param name="data">The file data.</param>
	/// <param name="file">When successful, contains the parsed file.</param>
	/// <returns>True if parsing succeeded; otherwise, false.</returns>
	public static bool TryRead (ReadOnlySpan<byte> data, out OggFlacFile? file)
	{
		var result = Read (data);
		file = result.File;
		return result.IsSuccess;
	}

	/// <summary>
	/// Attempts to read an Ogg FLAC file from binary data.
	/// </summary>
	/// <param name="data">The file data.</param>
	/// <param name="file">When successful, contains the parsed file.</param>
	/// <returns>True if parsing succeeded; otherwise, false.</returns>
	public static bool TryRead (BinaryData data, out OggFlacFile? file) =>
		TryRead (data.Span, out file);

	/// <summary>
	/// Checks if the data appears to be a valid Ogg FLAC file without fully parsing it.
	/// </summary>
	/// <param name="data">The data to check.</param>
	/// <returns>True if the data starts with OggS and contains a FLAC mapping header.</returns>
	public static bool IsValidFormat (ReadOnlySpan<byte> data)
	{
		// Need at least 33 bytes: OggS header (27) + segment table (1) + FLAC header (5)
		if (data.Length < 33)
			return false;

		// Check "OggS" magic
		if (data[0] != 'O' || data[1] != 'g' || data[2] != 'g' || data[3] != 'S')
			return false;

		// Get segment count (at offset 26)
		var segmentCount = data[26];
		if (segmentCount == 0)
			return false;

		// First packet starts after header (27) + segment table (segmentCount)
		var packetOffset = 27 + segmentCount;
		if (data.Length < packetOffset + 5)
			return false;

		// Check for FLAC mapping header: 0x7F + "FLAC"
		return data[packetOffset] == 0x7F &&
			   data[packetOffset + 1] == 'F' &&
			   data[packetOffset + 2] == 'L' &&
			   data[packetOffset + 3] == 'A' &&
			   data[packetOffset + 4] == 'C';
	}

	private static void ParseStreamInfo (ReadOnlySpan<byte> data, OggFlacFile file)
	{
		// STREAMINFO layout (34 bytes):
		// [0-1] Min block size
		// [2-3] Max block size
		// [4-6] Min frame size
		// [7-9] Max frame size
		// [10-17] Sample rate (20 bits) + channels-1 (3 bits) + bits-1 (5 bits) + total samples (36 bits)
		// [18-33] MD5 signature

		// Read the packed 64-bit field at offset 10
		ulong packed = BinaryPrimitives.ReadUInt64BigEndian (data.Slice (10, 8));

		// Extract fields
		file.SampleRate = (int)((packed >> 44) & 0xFFFFF);
		file.Channels = (int)(((packed >> 41) & 0x7) + 1);
		file.BitsPerSample = (int)(((packed >> 36) & 0x1F) + 1);
		file.TotalSamples = packed & 0xFFFFFFFFF;
	}

	// STREAMINFO's total of 0 means unknown (RFC 9639 §8.2), as ffmpeg writes it into Ogg; the duration then comes
	// from the last granule position, as for Ogg Vorbis and Opus (#184). The other properties are STREAMINFO's.
	private void CalculateProperties ()
	{
		if (SampleRate <= 0) {
			Properties = default;
			return;
		}

		if (_chainTotals is { } totals) {
			Properties = new AudioProperties (
				totals.Duration,
				totals.Kbps,
				SampleRate,
				BitsPerSample,
				Channels,
				"FLAC"
			);
			return;
		}

		var samples = TotalSamples > 0 ? TotalSamples : _granuleSamples;
		var durationSeconds = (double)samples / SampleRate;
		var duration = Durations.FromSeconds (durationSeconds);

		var bitrate = 0;
		var length = _fileLength > 0 ? _fileLength : _originalData.Length;
		if (length > _audioStart && duration > TimeSpan.Zero)
			bitrate = Rates.Kbps ((length - _audioStart) * 8 / durationSeconds);

		Properties = new AudioProperties (
			duration,
			bitrate,
			SampleRate,
			BitsPerSample,
			Channels,
			"FLAC"
		);
	}

	// Returns the bytes of the header pages the walk read: the audio pages start there.
	private int ParseVorbisComment (ReadOnlySpan<byte> data)
	{
		_metadataBlocks.Clear ();
		var walk = GetWalk (data);

		// A later page can fail after a comment or block was already closed. Keep those.
		// A walk that fails before any of them finishes leaves the comment unset.
		if (walk.Comment is not null)
			VorbisComment = walk.Comment;
		_pictures.Clear ();
		_readPictures.Clear ();
		foreach (var block in walk.Blocks) {
			// A PICTURE packet whose fields fill it exactly is a picture; any other is kept as it is, as FlacFile keeps
			// what it cannot parse from being rewritten.
			if (block.Type == PictureBlockType && FlacPicture.Read (block.Data) is { IsSuccess: true } read
				&& read.BytesConsumed == block.Data.Length) {
				_pictures.Add (read.Picture!);
				_readPictures[read.Picture!] = block.Data;
				_metadataBlocks.Add (new FlacMetadataBlock (block.Type, block.Data, read.Picture));
				continue;
			}

			_metadataBlocks.Add (block);
		}

		return walk.AudioDataStart;
	}

	private static ExtractPacketResult ExtractFirstPacket (ReadOnlySpan<byte> data)
	{
		if (data.Length < 27)
			return ExtractPacketResult.Failure ("File too short");

		// Check for BOS flag
		var flags = data[5];
		if ((flags & 0x02) == 0)
			return ExtractPacketResult.Failure ("First page is not beginning of stream");

		var numSegments = data[26];
		var segmentTableEnd = 27 + numSegments;

		if (data.Length < segmentTableEnd)
			return ExtractPacketResult.Failure ("File too short for segment table");

		// Calculate packet size from segment table
		var packetSize = 0;
		for (int i = 0; i < numSegments; i++) {
			packetSize += data[27 + i];
		}

		if (data.Length < segmentTableEnd + packetSize)
			return ExtractPacketResult.Failure ("File too short for packet data");

		var packet = data.Slice (segmentTableEnd, packetSize).ToArray ();
		return ExtractPacketResult.Success (packet);
	}

	/// <summary>
	/// Ensures a Vorbis Comment exists, creating one if necessary.
	/// </summary>
	public VorbisComment EnsureVorbisComment ()
	{
		VorbisComment ??= NewComment ();
		return VorbisComment;
	}

	/// <summary>
	/// Removes the Vorbis Comment.
	/// </summary>
	public void RemoveVorbisComment ()
	{
		VorbisComment = null;
	}

	/// <summary>
	/// Renders the file to a byte array.
	/// </summary>
	/// <returns>
	/// The rendered file, or an empty array when packets cannot be reassembled or a metadata
	/// block is longer than the 24-bit length field.
	/// </returns>
	public byte[] Render (ReadOnlySpan<byte> originalData) =>
		RenderCore (originalData, checkEndOfStream: true);

	byte[] RenderCore (ReadOnlySpan<byte> originalData, bool checkEndOfStream)
	{
		// Do not splice metadata in front of a continuation we failed to reassemble.
		var headerInfo = ExtractHeaderInfo (originalData);
		if (!headerInfo.IsSuccess)
			return Array.Empty<byte> ();

		// Build list of metadata blocks to write. Reject before replacing any bytes:
		// SaveToFile treats an empty render as failure.
		var blocksToWrite = new List<(byte type, byte[] data)> ();

		// Ogg FLAC mapping: "The first packet is followed by one or more header packets. [...] The first of these must be
		// a VORBIS_COMMENT block." A file without a comment (removed, or read without one) is written with an empty one,
		// which the render does not store.
		var commentData = (VorbisComment ?? NewComment ()).Render ();
		if (commentData.Length > MaxFlacBlockDataLength)
			return Array.Empty<byte> ();
		blocksToWrite.Add ((4, commentData.ToArray ()));

		// Preserved blocks (CUESHEET, SEEKTABLE, etc.) and the pictures use the same 24-bit length. The pictures go where
		// the first PICTURE packet read was, or after the comment when the file had none; a picture read is written as
		// the bytes it was read from.
		var pictures = new List<(byte type, byte[] data)> (_pictures.Count);
		foreach (var picture in _pictures)
			pictures.Add ((PictureBlockType, _readPictures.TryGetValue (picture, out var read) ? read : picture.RenderContent ().ToArray ()));
		var picturesPlaced = !_metadataBlocks.Exists (block => block.Picture is not null);
		if (picturesPlaced)
			blocksToWrite.AddRange (pictures);
		foreach (var block in _metadataBlocks) {
			if (block.Picture is not null) {
				if (!picturesPlaced)
					blocksToWrite.AddRange (pictures);
				picturesPlaced = true;
				continue;
			}

			blocksToWrite.Add ((block.Type, block.Data));
		}

		foreach (var (_, data) in blocksToWrite) {
			if (data.Length > MaxFlacBlockDataLength)
				return Array.Empty<byte> ();
		}

		using var builder = new MemoryStream ();

		// Page 1: FLAC header packet (BOS)
		var page1 = OggPageHelper.BuildOggPage (
			new[] { CountedHeaderPacket (headerInfo.HeaderPacket!, headerInfo.MetadataPackets, blocksToWrite.Count) },
			OggPageFlags.BeginOfStream,
			0,
			headerInfo.SerialNumber,
			0);
		builder.Write (page1, 0, page1.Length);

		uint nextSequence = 1;
		var lastPage = (At: 0, Length: page1.Length);

		// Write each metadata block as a separate Ogg page.
		// Length bytes come from FlacMetadataBlockHeader, which refuses a value above 24 bits.
		for (int i = 0; i < blocksToWrite.Count; i++) {
			var (blockType, blockData) = blocksToWrite[i];
			var isLastBlock = (i == blocksToWrite.Count - 1);
			var blockHeader = new FlacMetadataBlockHeader (isLastBlock, (FlacBlockType)blockType, blockData.Length);
			var headerBytes = blockHeader.Render ();
			var packet = new byte[headerBytes.Length + blockData.Length];
			headerBytes.Span.CopyTo (packet);
			blockData.CopyTo (packet, headerBytes.Length);

			// A picture larger than 255 Ogg segments must span pages. BuildOggPage throws
			// past that limit. Vorbis and Opus already use the multi-page helper.
			var (pages, next) = OggPageHelper.BuildMultiPagePacket (
				packet,
				OggPageFlags.None,
				0,
				headerInfo.SerialNumber,
				nextSequence);
			foreach (var page in pages) {
				lastPage = ((int)builder.Length, page.Length);
				builder.Write (page, 0, page.Length);
			}

			nextSequence = next;
		}

		// A stream or first link with no audio page ends on its last header page (#298, #299).
		if (checkEndOfStream && OggPageHelper.EndsStreamAt (originalData, headerInfo.AudioDataStart))
			OggPageHelper.EndStream (builder.GetBuffer ().AsSpan (lastPage.At, lastPage.Length));

		// Remaining pages: Audio data (renumbered)
		// The audio pages, carried across whole or not at all (#199).
		var audio = OggPageHelper.CarryAudioPages (originalData, headerInfo.AudioDataStart, headerInfo.SerialNumber, nextSequence);
		if (audio is null)
			return Array.Empty<byte> ();
		builder.Write (audio, 0, audio.Length);

		return builder.ToArray ();
	}

	/// <summary>
	/// The mapping's first packet with its count of the header packets after it (bytes 7 and 8, big-endian; 0 means the
	/// count is not given) kept true: a save that writes another number of metadata packets than it read writes the
	/// number it writes. One that writes as many keeps the field as it was, so a save with no edit changes no byte.
	/// </summary>
	static byte[] CountedHeaderPacket (byte[] headerPacket, int packetsRead, int packetsWritten)
	{
		// The walk takes only a whole mapping header as the first packet (IsMappingHeader); the length is checked again
		// here, before the fixed offsets are read.
		if (headerPacket.Length < MappingHeaderSize)
			return headerPacket;
		var declared = BinaryPrimitives.ReadUInt16BigEndian (headerPacket.AsSpan (7, 2));
		// The save writes at least the VORBIS_COMMENT after STREAMINFO (byte 13 holds its block header), so STREAMINFO is
		// not the last metadata block (RFC 9639 §8.1); a header-only stream may have flagged it so.
		var streamInfoLast = packetsWritten > 0 && (headerPacket[13] & 0x80) != 0;
		var recount = declared != 0 && packetsRead != packetsWritten;
		if (!streamInfoLast && !recount)
			return headerPacket;

		var counted = (byte[])headerPacket.Clone ();
		if (streamInfoLast)
			counted[13] &= 0x7F;
		// A count past 16 bits is written as 0, "not given", rather than left stale.
		if (recount)
			BinaryPrimitives.WriteUInt16BigEndian (counted.AsSpan (7, 2), packetsWritten > ushort.MaxValue ? (ushort)0 : (ushort)packetsWritten);
		return counted;
	}

	private OggFlacHeaderInfo ExtractHeaderInfo (ReadOnlySpan<byte> data)
	{
		var walk = GetWalk (data);
		if (!walk.IsSuccess || walk.HeaderPacket is null)
			return OggFlacHeaderInfo.Failure (walk.Error ?? "Failed to reassemble Ogg FLAC packets");

		return OggFlacHeaderInfo.Success (walk.HeaderPacket, walk.SerialNumber, walk.AudioDataStart, walk.MetadataPackets);
	}

	/// <summary>
	/// Returns the walk of <paramref name="data"/>, reusing the cached walk of the bytes stored
	/// at read time. A render of those same bytes does not walk again. A render with no cached
	/// successful walk walks once.
	/// </summary>
	private PacketWalkResult GetWalk (ReadOnlySpan<byte> data)
	{
		if (_cachedWalk is { IsSuccess: true } cached && data.SequenceEqual (_originalData))
			return cached;

		var walk = WalkPackets (data);
		if (walk.IsSuccess && data.SequenceEqual (_originalData))
			_cachedWalk = walk;
		return walk;
	}

	/// <summary>
	/// Reassembles Ogg packets before FLAC metadata is parsed.
	/// Lacing is delegated to <see cref="OggPageHelper.ExtractPacketsUntilAudio"/>: a lacing value
	/// of 255 continues a packet, and a shorter value, including 0, ends it. Audio starts at the
	/// first packet whose first byte is 0xFF, which must begin a fresh page (RFC 9639 section 10.1).
	/// </summary>
	private PacketWalkResult WalkPackets (ReadOnlySpan<byte> data)
	{
		PacketWalkCount++;

		// One page can finish at most 255 packets. Stay above the page budget so scanning
		// stops at the audio packet or at MaxFlacHeaderPages, not at a short packet count.
		var scan = OggPageHelper.ExtractPacketsUntilAudio (
			data,
			maxPackets: OggPageHelper.MaxFlacHeaderPages * OggPageHelper.MaxSegmentsPerPage,
			maxPacketSize: MaxFlacMetadataPacketSize);

		var blocks = new List<FlacMetadataBlock> ();
		byte[]? headerPacket = null;
		VorbisComment? comment = null;
		string? error = scan.IsSuccess ? null : scan.Error;

		var metadataPackets = 0;
		foreach (var packet in scan.Packets) {
			if (headerPacket is not null && packet.Length > 0)
				metadataPackets++;
			if (!ClosePacket (packet, blocks, ref headerPacket, ref comment, out var closeError)) {
				error = closeError;
				break;
			}
		}

		if (error is not null)
			return PacketWalkResult.Failure (error, comment, blocks);

		if (headerPacket is null)
			return PacketWalkResult.Failure ("Missing Ogg FLAC header packet");

		return PacketWalkResult.Success (headerPacket, scan.SerialNumber, scan.BytesConsumed, comment, blocks, metadataPackets);
	}

	private static bool ClosePacket (
		byte[] packet,
		List<FlacMetadataBlock> blocks,
		ref byte[]? headerPacket,
		ref VorbisComment? comment,
		out string? error)
	{
		error = null;

		if (headerPacket is null) {
			if (packet.Length == 0) {
				error = "Empty Ogg FLAC header packet";
				return false;
			}

			// A save walks the bytes it is given, not the bytes read, so the first packet is checked here too.
			if (!IsMappingHeader (packet)) {
				error = "Invalid Ogg FLAC header packet: not a FLAC mapping header with STREAMINFO";
				return false;
			}

			headerPacket = packet;
			return true;
		}

		if (packet.Length == 0)
			return true;

		if (packet.Length < 4) {
			error = "Ogg FLAC metadata packet is shorter than a block header";
			return false;
		}

		var blockType = (byte)(packet[0] & 0x7F);
		var blockSize = (packet[1] << 16) | (packet[2] << 8) | packet[3];
		if (blockSize < 0 || packet.Length < 4 + blockSize) {
			error = "Ogg FLAC metadata block extends outside its packet";
			return false;
		}

		if (blockType == 4) {
			var commentResult = VorbisComment.Read (packet.AsSpan (4, blockSize));
			if (commentResult.IsSuccess)
				comment = commentResult.Tag;
		} else if (blockType != 0) {
			var blockData = new byte[blockSize];
			Array.Copy (packet, 4, blockData, 0, blockSize);
			blocks.Add (new FlacMetadataBlock (blockType, blockData));
		}

		return true;
	}

	// 0x7F "FLAC" at the start, "fLaC" after the version and count, and room for the STREAMINFO block.
	static bool IsMappingHeader (byte[] packet) =>
		packet.Length >= MappingHeaderSize
		&& packet[0] == 0x7F
		&& packet.AsSpan (1, 4).SequenceEqual (FlacMagic)
		&& packet.AsSpan (9, 4).SequenceEqual ("fLaC"u8);

	private readonly struct OggFlacHeaderInfo
	{
		public bool IsSuccess { get; }
		public byte[]? HeaderPacket { get; }
		public uint SerialNumber { get; }
		public int AudioDataStart { get; }
		public int MetadataPackets { get; }
		public string? Error { get; }

		private OggFlacHeaderInfo (bool success, byte[]? headerPacket, uint serialNumber, int audioStart, int metadataPackets, string? error)
		{
			IsSuccess = success;
			HeaderPacket = headerPacket;
			SerialNumber = serialNumber;
			AudioDataStart = audioStart;
			MetadataPackets = metadataPackets;
			Error = error;
		}

		public static OggFlacHeaderInfo Success (byte[] headerPacket, uint serialNumber, int audioStart, int metadataPackets)
			=> new (true, headerPacket, serialNumber, audioStart, metadataPackets, null);

		public static OggFlacHeaderInfo Failure (string error)
			=> new (false, null, 0, 0, 0, error);
	}

	private readonly struct PacketWalkResult
	{
		public bool IsSuccess { get; }
		public string? Error { get; }
		public byte[]? HeaderPacket { get; }
		public uint SerialNumber { get; }
		public int AudioDataStart { get; }
		public VorbisComment? Comment { get; }
		public List<FlacMetadataBlock> Blocks { get; }

		// The metadata packets after the first, empty ones left out: what the first packet's header count counts.
		public int MetadataPackets { get; }

		private PacketWalkResult (bool success, string? error, byte[]? headerPacket, uint serialNumber, int audioStart, VorbisComment? comment, List<FlacMetadataBlock> blocks, int metadataPackets)
		{
			IsSuccess = success;
			Error = error;
			HeaderPacket = headerPacket;
			SerialNumber = serialNumber;
			AudioDataStart = audioStart;
			Comment = comment;
			Blocks = blocks;
			MetadataPackets = metadataPackets;
		}

		public static PacketWalkResult Success (byte[] headerPacket, uint serialNumber, int audioStart, VorbisComment? comment, List<FlacMetadataBlock> blocks, int metadataPackets)
			=> new (true, null, headerPacket, serialNumber, audioStart, comment, blocks, metadataPackets);

		public static PacketWalkResult Failure (string error, VorbisComment? comment = null, List<FlacMetadataBlock>? blocks = null)
			=> new (false, error, null, 0, 0, comment, blocks ?? new List<FlacMetadataBlock> (), 0);
	}

	// ===== File I/O =====

	/// <summary>
	/// Read an Ogg FLAC file from disk.
	/// </summary>
	public static OggFlacFileReadResult ReadFromFile (string path, IFileSystem? fileSystem = null)
	{
		var fs = fileSystem ?? DefaultFileSystem.Instance;
		var readResult = FileHelper.SafeReadAllBytes (path, fs);
		if (!readResult.IsSuccess)
			return OggFlacFileReadResult.Failure ($"Failed to read file: {readResult.Error}");

		var result = Read (readResult.Data!.Value.Span);
		if (result.IsSuccess) {
			result.File!._sourcePath = path;
			result.File._sourceFileSystem = fs;
		}
		return result;
	}

	/// <summary>
	/// Read an Ogg FLAC file from disk asynchronously.
	/// </summary>
	public static async Task<OggFlacFileReadResult> ReadFromFileAsync (
		string path,
		IFileSystem? fileSystem = null,
		CancellationToken cancellationToken = default)
	{
		var fs = fileSystem ?? DefaultFileSystem.Instance;
		var readResult = await FileHelper.SafeReadAllBytesAsync (path, fs, cancellationToken).ConfigureAwait (false);
		if (!readResult.IsSuccess)
			return OggFlacFileReadResult.Failure ($"Failed to read file: {readResult.Error}");

		var result = Read (readResult.Data!.Value.Span);
		if (result.IsSuccess) {
			result.File!._sourcePath = path;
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

		if (Source.Refuse ("Ogg FLAC", originalData.Length) is { } mismatch)
			return mismatch;

		var fs = fileSystem ?? _sourceFileSystem ?? DefaultFileSystem.Instance;
		var rendered = Render (originalData);
		if (rendered.Length == 0)
			return FileWriteResult.Failure ("Failed to render Ogg FLAC file");

		var source = SavedOverSource.SourceFor (_sourcePath, path, fs, originalData);
		return Saved (AtomicFileWriter.Write (path, rendered, fs), path, fs, source, rendered);
	}

	// After a save over its source the object describes the file it wrote, as a fresh read of it would (#280). An object
	// that holds the bytes it read keeps the bytes it wrote in their place, so its next save renders from the file as it
	// is and counts the header packets that file declares (#284); a save that wrote the bytes it holds (a copy with no
	// edit) has nothing to take, and reads nothing back. A file saved with no picture holds no PICTURE packet, so no
	// place for one a later save adds.
	FileWriteResult Saved (FileWriteResult result, string path, IFileSystem? fileSystem, string? source, byte[]? written = null)
	{
		var holdsBytes = written is not null && _originalData.Length > 0 && !written.AsSpan ().SequenceEqual (_originalData);
		var pictureSlotGone = _pictures.Count == 0 && _metadataBlocks.Exists (block => block.Picture is not null);
		if (!result.IsSuccess || (_tag?.HasCreated != true && !holdsBytes && !pictureSlotGone)
			|| !SavedOverSource.WroteOver (_sourcePath, _sourceFileSystem, source, path, fileSystem ?? _sourceFileSystem))
			return Source.Saved (result);

		if (pictureSlotGone)
			_metadataBlocks.RemoveAll (block => block.Picture is not null);
		if (_tag?.HasCreated == true)
			_tag.Written ();
		if (holdsBytes) {
			_originalData = written!;
			_cachedWalk = null;
		}
		return Source.Saved (result);
	}

	/// <summary>
	/// Save the file to a new path. A byte-array read still renders <see cref="_originalData"/>.
	/// A stream read copies audio from the source path one page at a time.
	/// </summary>
	public FileWriteResult SaveToFile (string path, IFileSystem? fileSystem = null)
	{
		if (PictureSkip.Refuse (this) is { } denied)
			return denied;
		var fs = fileSystem ?? _sourceFileSystem;
		if (_originalData.Length > 0)
			return SaveToFile (path, _originalData, fs);

		return Saved (SaveStreaming (path, fs, default), path, fs, _sourcePath);
	}

	FileWriteResult SaveStreaming (string path, IFileSystem? fileSystem, CancellationToken cancellationToken)
	{
		if (_sourcePath is not { Length: > 0 } source)
			return FileWriteResult.Failure ("No source path available. File was not read from disk.");

		return OggStreamSave.Save (
			source,
			path,
			fileSystem,
			OggHeaderKind.Flac,
			headers => {
				var rendered = RenderCore (headers, checkEndOfStream: false);
				return rendered.Length == 0 ? null : rendered;
			},
			"Failed to render Ogg FLAC file",
			cancellationToken);
	}

	/// <summary>
	/// Save the file back to its source path.
	/// </summary>
	public FileWriteResult SaveToFile (IFileSystem? fileSystem = null)
	{
		if (PictureSkip.Refuse (this) is { } denied)
			return denied;
		if (string.IsNullOrEmpty (_sourcePath))
			return FileWriteResult.Failure ("No source path available. Use SaveToFile(path) instead.");

		return SaveToFile (_sourcePath!, fileSystem);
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

		if (Source.Refuse ("Ogg FLAC", originalData.Length) is { } mismatch)
			return mismatch;

		var fs = fileSystem ?? _sourceFileSystem ?? DefaultFileSystem.Instance;
		var rendered = Render (originalData.Span);
		if (rendered.Length == 0)
			return FileWriteResult.Failure ("Failed to render Ogg FLAC file");

		var source = SavedOverSource.SourceFor (_sourcePath, path, fs, originalData.Span);
		return Saved (await AtomicFileWriter.WriteAsync (path, rendered, fs, cancellationToken).ConfigureAwait (false), path, fs, source, rendered);
	}

	/// <summary>
	/// Save the file asynchronously using internally stored data.
	/// </summary>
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

		return Task.FromResult (Saved (SaveStreaming (path, fs, cancellationToken), path, fs, _sourcePath));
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
		if (string.IsNullOrEmpty (_sourcePath))
			return FileWriteResult.Failure ("No source path available. Use SaveToFileAsync(path) instead.");

		return await SaveToFileAsync (_sourcePath!, fileSystem, cancellationToken).ConfigureAwait (false);
	}

	private readonly struct ExtractPacketResult
	{
		public bool IsSuccess { get; }
		public byte[]? Data { get; }
		public string? Error { get; }

		private ExtractPacketResult (byte[]? data, string? error)
		{
			Data = data;
			Error = error;
			IsSuccess = data is not null;
		}

		public static ExtractPacketResult Success (byte[] data) => new (data, null);
		public static ExtractPacketResult Failure (string error) => new (null, error);
	}

	/// <summary>
	/// Releases resources held by this instance.
	/// </summary>
	public void Dispose ()
	{
		if (_disposed)
			return;

		VorbisComment = null;
		Properties = default;
		_originalData = Array.Empty<byte> ();
		_cachedWalk = null;
		_sourcePath = null;
		_sourceFileSystem = null;
		_metadataBlocks.Clear ();
		_pictures.Clear ();
		_readPictures.Clear ();
		_disposed = true;
	}

	private readonly struct FlacMetadataBlock
	{
		/// <summary>Block type (0=STREAMINFO, 1=PADDING, 2=APPLICATION, 3=SEEKTABLE, 4=VORBIS_COMMENT, 5=CUESHEET, 6=PICTURE)</summary>
		public byte Type { get; }

		/// <summary>Raw block data (without the 4-byte header)</summary>
		public byte[] Data { get; }

		/// <summary>The picture a PICTURE block was read as: the block marks where the file's pictures are written.</summary>
		public FlacPicture? Picture { get; }

		public FlacMetadataBlock (byte type, byte[] data, FlacPicture? picture = null)
		{
			Type = type;
			Data = data;
			Picture = picture;
		}
	}
}
