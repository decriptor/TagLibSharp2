// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Xiph;

namespace TagLibSharp2.Ogg;

/// <summary>
/// Represents an Ogg Vorbis audio file with its metadata.
/// </summary>
/// <remarks>
/// <para>
/// Ogg Vorbis files contain Vorbis audio data encapsulated in an Ogg container.
/// The Vorbis stream begins with three required header packets:
/// </para>
/// <list type="number">
/// <item>Identification header (packet type 1) - codec parameters</item>
/// <item>Comment header (packet type 3) - Vorbis Comments metadata</item>
/// <item>Setup header (packet type 5) - codebook data</item>
/// </list>
/// <para>
/// Reference: https://xiph.org/vorbis/doc/Vorbis_I_spec.html
/// </para>
/// </remarks>
public sealed class OggVorbisFile : IMediaFile, IPictureSkippable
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

	const int MinVorbisHeaderSize = 7; // 1 byte type + 6 bytes "vorbis"
	static readonly byte[] VorbisMagic = [(byte)'v', (byte)'o', (byte)'r', (byte)'b', (byte)'i', (byte)'s'];
	bool _disposed;

	/// <summary>
	/// Gets the source file path if the file was read from disk.
	/// </summary>
	/// <remarks>
	/// This is set when using <see cref="ReadFromFile"/> or <see cref="ReadFromFileAsync"/>.
	/// It is null when the file was read from binary data using <see cref="Read(ReadOnlySpan{byte}, bool)"/>.
	/// </remarks>
	public string? SourcePath { get; private set; }

	IFileSystem? _sourceFileSystem;

	/// <summary>
	/// Gets or sets the Vorbis Comment block containing metadata tags.
	/// </summary>
	public VorbisComment? VorbisComment { get; set; }

	/// <summary>
	/// Gets the audio properties (duration, bitrate, sample rate, etc.).
	/// </summary>
	/// <remarks>
	/// Duration is calculated from the granule position of the last Ogg page.
	/// If the file cannot be fully scanned, duration will be zero.
	/// </remarks>
	public AudioProperties Properties { get; private set; }

	/// <summary>
	/// Gets or sets the title tag.
	/// </summary>
	public string? Title {
		get => VorbisComment?.Title;
		set => EnsureVorbisComment ().Title = value;
	}

	/// <summary>
	/// Gets or sets the artist tag.
	/// </summary>
	public string? Artist {
		get => VorbisComment?.Artist;
		set => EnsureVorbisComment ().Artist = value;
	}

	/// <summary>
	/// Gets or sets the album tag.
	/// </summary>
	public string? Album {
		get => VorbisComment?.Album;
		set => EnsureVorbisComment ().Album = value;
	}

	/// <summary>
	/// Gets or sets the year tag.
	/// </summary>
	public string? Year {
		get => VorbisComment?.Year;
		set => EnsureVorbisComment ().Year = value;
	}

	/// <summary>
	/// Gets or sets the genre tag.
	/// </summary>
	public string? Genre {
		get => VorbisComment?.Genre;
		set => EnsureVorbisComment ().Genre = value;
	}

	/// <summary>
	/// Gets or sets the track number.
	/// </summary>
	public uint? Track {
		get => VorbisComment?.Track;
		set => EnsureVorbisComment ().Track = value;
	}

	/// <summary>
	/// Gets or sets the comment tag.
	/// </summary>
	public string? Comment {
		get => VorbisComment?.Comment;
		set => EnsureVorbisComment ().Comment = value;
	}

	/// <inheritdoc />
	/// <remarks>
	/// The Vorbis comment. A file without one (it was removed) has a view whose first write creates one, and a write
	/// that leaves that comment empty removes it again, as on a FLAC file. Reading the view creates nothing. Null after
	/// Dispose.
	/// </remarks>
	public Tag? Tag => _disposed ? null : CombinedTag.SingleOrView (VorbisComment, () => VorbisComment,
		_creation ??= new TagCreation (NewComment, tag => VorbisComment = (VorbisComment?)tag));

	TagCreation? _creation;

	static VorbisComment NewComment () => new ("TagLibSharp2");

	/// <inheritdoc />
	IMediaProperties? IMediaFile.AudioProperties => Properties;

	/// <inheritdoc />
	VideoProperties? IMediaFile.VideoProperties => null;

	/// <inheritdoc />
	ImageProperties? IMediaFile.ImageProperties => null;

	/// <inheritdoc />
	MediaTypes IMediaFile.MediaTypes => Properties.IsValid ? MediaTypes.Audio : MediaTypes.None;

	/// <inheritdoc />
	public MediaFormat Format => MediaFormat.OggVorbis;

	OggVorbisFile (AudioProperties properties)
	{
		Properties = properties;
	}

	/// <summary>
	/// Attempts to read an Ogg Vorbis file from a file path.
	/// </summary>
	/// <param name="path">The path to the Ogg Vorbis file.</param>
	/// <param name="fileSystem">Optional file system abstraction for testing.</param>
	/// <param name="validateCrc">Whether to validate CRC-32 checksums. Defaults to false for performance.</param>
	/// <returns>A result indicating success or failure.</returns>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
	public static OggVorbisFileReadResult ReadFromFile (string path, IFileSystem? fileSystem = null, bool validateCrc = false)
	{
		var readResult = FileHelper.SafeReadAllBytes (path, fileSystem);
		if (!readResult.IsSuccess)
			return OggVorbisFileReadResult.Failure (readResult.Error!);

		var result = Read (readResult.Data!.Value.Span, validateCrc);
		if (result.IsSuccess) {
			result.File!.SourcePath = path;
			result.File._sourceFileSystem = fileSystem;
		}
		return result;
	}

	/// <summary>
	/// Asynchronously attempts to read an Ogg Vorbis file from a file path.
	/// </summary>
	/// <param name="path">The path to the Ogg Vorbis file.</param>
	/// <param name="fileSystem">Optional file system abstraction for testing.</param>
	/// <param name="validateCrc">Whether to validate CRC-32 checksums. Defaults to false for performance.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>A task containing a result indicating success or failure.</returns>
	/// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
	public static async Task<OggVorbisFileReadResult> ReadFromFileAsync (
		string path,
		IFileSystem? fileSystem = null,
		bool validateCrc = false,
		CancellationToken cancellationToken = default)
	{
		var readResult = await FileHelper.SafeReadAllBytesAsync (path, fileSystem, cancellationToken)
			.ConfigureAwait (false);
		if (!readResult.IsSuccess)
			return OggVorbisFileReadResult.Failure (readResult.Error!);

		var result = Read (readResult.Data!.Value.Span, validateCrc);
		if (result.IsSuccess) {
			result.File!.SourcePath = path;
			result.File._sourceFileSystem = fileSystem;
		}
		return result;
	}

	/// <summary>
	/// Attempts to read an Ogg Vorbis file from binary data.
	/// </summary>
	/// <param name="data">The file data.</param>
	/// <param name="validateCrc">Whether to validate CRC-32 checksums. Defaults to false for performance.</param>
	/// <returns>A result indicating success or failure.</returns>
	public static OggVorbisFileReadResult Read (ReadOnlySpan<byte> data, bool validateCrc = false) =>
		SourceLength.Recorded (Parse (data, validateCrc), data.Length);

	// The parse of Read without the length it records: a stream reader parses part of the stream and records the
	// stream's length.
	// granulePage: the page a stream read found the duration in; null when data is the whole file.
	static OggVorbisFileReadResult Parse (ReadOnlySpan<byte> data, bool validateCrc, byte[]? granulePage = null, OggChainTotals? chain = null)
	{
		// Extract the first 2 header packets (identification and comment)
		// We don't need setup header for metadata reading
		var packetsResult = OggPageHelper.ExtractHeaderPackets (data, maxPackets: 2, validateCrc);
		if (!packetsResult.IsSuccess)
			return OggVorbisFileReadResult.Failure (packetsResult.Error!);

		if (packetsResult.Packets.Count < 1)
			return OggVorbisFileReadResult.Failure ("Invalid Ogg Vorbis file: no packets found");

		// Packet 0: Vorbis identification header
		var identPacket = packetsResult.Packets[0];
		if (!IsVorbisIdentificationHeader (identPacket))
			return OggVorbisFileReadResult.Failure ("Invalid Ogg Vorbis file: not a Vorbis stream (expected identification header)");

		var (sampleRate, channels, bitrateNominal) = ParseIdentificationHeader (identPacket);
		if (sampleRate == 0 || channels == 0)
			return OggVorbisFileReadResult.Failure ("Invalid Ogg Vorbis file: invalid identification header (invalid version or missing audio info)");

		// Packet 1: Vorbis comment header
		VorbisComment? vorbisComment = null;
		if (packetsResult.Packets.Count >= 2) {
			var commentPacket = packetsResult.Packets[1];
			if (IsVorbisCommentHeader (commentPacket)) {
				var commentResult = TryParseCommentPacket (commentPacket);
				if (!commentResult.IsSuccess)
					return OggVorbisFileReadResult.Failure (commentResult.Error ?? "Failed to parse comment header");
				vorbisComment = commentResult.Tag;
			}
		}

		// Chained files sum every link's duration (#309); single-link files stay on the tail-page path (#175, #185).
		var tailPage = granulePage is null ? OggWindow.GranulePage (data) : granulePage.AsSpan ();
		if (granulePage is null && chain is null && OggWindow.IsChained (data, tailPage))
			chain = OggWindow.TryReadChainTotals (data, OggHeaderKind.Vorbis);

		AudioProperties properties;
		if (chain is { } totals) {
			var bitrate = bitrateNominal > 0 ? bitrateNominal / 1000 : 0;
			properties = new AudioProperties (totals.Duration, bitrate, sampleRate, 0, channels, "Vorbis");
		} else {
			var totalSamples = OggWindow.DurationGranule (data, packetsResult.BytesConsumed, tailPage);
			properties = AudioProperties.FromVorbis (totalSamples, sampleRate, channels, bitrateNominal);
		}

		// Create the file and set properties
		var file = new OggVorbisFile (properties) {
			VorbisComment = vorbisComment
		};

		return OggVorbisFileReadResult.Success (file, data.Length);
	}

	/// <summary>
	/// Reads header pages and the page the duration comes from. Audio pages are not copied.
	/// </summary>
	internal static OggVorbisFileReadResult Read (Stream stream, string? sourcePath, IFileSystem? fileSystem, bool validateCrc = false) =>
		Read (stream, sourcePath, fileSystem, validateCrc, default);

	internal static OggVorbisFileReadResult Read (Stream stream, string? sourcePath, IFileSystem? fileSystem, bool validateCrc, MediaReadOptions options)
	{
		if (!stream.CanSeek && options.SkipPictures)
			return Read (new MemoryStream (StreamBytes.ReadToEnd (stream), writable: false), sourcePath, fileSystem, validateCrc, options);
		if (!stream.CanSeek) {
			var copied = Read (StreamBytes.ReadToEnd (stream), validateCrc);
			return WithSource (copied, sourcePath, fileSystem);
		}

		var headers = OggWindow.ReadHeaders (stream, OggHeaderKind.Vorbis, options.SkipPictures);
		var granulePage = OggWindow.ReadGranulePage (stream);
		var chain = OggWindow.IsChained (headers, granulePage)
			? OggWindow.TryReadChainTotals (stream, OggHeaderKind.Vorbis)
			: null;
		var result = WithSource (SourceLength.Recorded (Parse (headers, validateCrc, granulePage, chain), stream.Length), sourcePath, fileSystem);
		if (options.SkipPictures && result.IsSuccess && result.File is not null)
			result.File.MarkPicturesSkipped ();
		return result;
	}

	static OggVorbisFileReadResult WithSource (OggVorbisFileReadResult result, string? sourcePath, IFileSystem? fileSystem)
	{
		if (result.IsSuccess && result.File is not null) {
			result.File.SourcePath = sourcePath;
			result.File._sourceFileSystem = fileSystem;
		}

		return result;
	}

	/// <summary>
	/// Attempts to read an Ogg Vorbis file from binary data.
	/// </summary>
	/// <param name="data">The file data.</param>
	/// <param name="file">When successful, contains the parsed file.</param>
	/// <param name="validateCrc">Whether to validate CRC-32 checksums.</param>
	/// <returns>True if parsing succeeded; otherwise, false.</returns>
	public static bool TryRead (ReadOnlySpan<byte> data, out OggVorbisFile? file, bool validateCrc = false)
	{
		var result = Read (data, validateCrc);
		file = result.File;
		return result.IsSuccess;
	}

	/// <summary>
	/// Attempts to read an Ogg Vorbis file from binary data.
	/// </summary>
	/// <param name="data">The file data.</param>
	/// <param name="file">When successful, contains the parsed file.</param>
	/// <param name="validateCrc">Whether to validate CRC-32 checksums.</param>
	/// <returns>True if parsing succeeded; otherwise, false.</returns>
	public static bool TryRead (BinaryData data, out OggVorbisFile? file, bool validateCrc = false) =>
		TryRead (data.Span, out file, validateCrc);

	/// <summary>
	/// Checks if the data appears to be a valid Ogg Vorbis file without fully parsing it.
	/// </summary>
	/// <param name="data">The data to check.</param>
	/// <returns>True if the data starts with OggS and contains a Vorbis identification header.</returns>
	public static bool IsValidFormat (ReadOnlySpan<byte> data)
	{
		// Need at least 35 bytes: OggS header (27) + segment table (1) + vorbis header (7)
		if (data.Length < 35)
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
		if (data.Length < packetOffset + MinVorbisHeaderSize)
			return false;

		// Check for Vorbis identification header: 0x01 + "vorbis"
		return data[packetOffset] == 0x01 &&
			   data[packetOffset + 1] == 'v' &&
			   data[packetOffset + 2] == 'o' &&
			   data[packetOffset + 3] == 'r' &&
			   data[packetOffset + 4] == 'b' &&
			   data[packetOffset + 5] == 'i' &&
			   data[packetOffset + 6] == 's';
	}

	static VorbisCommentReadResult TryParseCommentPacket (ReadOnlySpan<byte> packet)
	{
		if (!IsVorbisCommentHeader (packet))
			return VorbisCommentReadResult.Failure ("Not a Vorbis comment header");

		// https://xiph.org/vorbis/doc/v-comment.html: after the declared comments, "[framing_bit] = read a
		// single bit as boolean"; "if ( [framing_bit] unset or end of packet ) then ERROR". Vorbis I spec
		// 2.1.4 packs bits from the least significant bit, so that bit is the low bit of the next byte.
		// Bytes after it are padding.
		if (packet.Length < MinVorbisHeaderSize + 1)
			return VorbisCommentReadResult.Failure ("Comment header too short for framing bit");

		var body = packet.Slice (MinVorbisHeaderSize);
		var commentResult = VorbisComment.Read (body);
		if (!commentResult.IsSuccess)
			return commentResult;

		var consumed = commentResult.BytesConsumed;
		if (consumed >= body.Length)
			return VorbisCommentReadResult.Failure ("No framing byte after the comment list");

		var framing = body[consumed];
		if ((framing & 1) == 0)
			return VorbisCommentReadResult.Failure ($"Framing bit unset (byte after the comment list is 0x{framing:X2})");

		return commentResult;
	}

	static VorbisCommentReadResult TryParseCommentPacket (byte[] packet) =>
		TryParseCommentPacket (packet.AsSpan ());

	static bool IsVorbisIdentificationHeader (ReadOnlySpan<byte> data)
	{
		if (data.Length < MinVorbisHeaderSize)
			return false;

		// Packet type 1 + "vorbis"
		return data[0] == 1 &&
			data[1] == VorbisMagic[0] && data[2] == VorbisMagic[1] &&
			data[3] == VorbisMagic[2] && data[4] == VorbisMagic[3] &&
			data[5] == VorbisMagic[4] && data[6] == VorbisMagic[5];
	}

	static bool IsVorbisCommentHeader (ReadOnlySpan<byte> data)
	{
		if (data.Length < MinVorbisHeaderSize)
			return false;

		// Packet type 3 + "vorbis"
		return data[0] == 3 &&
			data[1] == VorbisMagic[0] && data[2] == VorbisMagic[1] &&
			data[3] == VorbisMagic[2] && data[4] == VorbisMagic[3] &&
			data[5] == VorbisMagic[4] && data[6] == VorbisMagic[5];
	}

	/// <summary>
	/// Parses the Vorbis identification header for audio properties.
	/// </summary>
	/// <remarks>
	/// Identification header layout (after 7-byte common header):
	/// <code>
	/// Bytes 0-3:   vorbis_version (must be 0)
	/// Byte 4:      audio_channels
	/// Bytes 5-8:   audio_sample_rate (little-endian)
	/// Bytes 9-12:  bitrate_maximum (little-endian, signed)
	/// Bytes 13-16: bitrate_nominal (little-endian, signed)
	/// Bytes 17-20: bitrate_minimum (little-endian, signed)
	/// Byte 21:     blocksize_0 (4 bits) | blocksize_1 (4 bits)
	/// Byte 22:     framing_flag (1 bit)
	/// </code>
	/// </remarks>
	static (int sampleRate, int channels, int bitrateNominal) ParseIdentificationHeader (ReadOnlySpan<byte> data)
	{
		// Minimum size: 7 (common header) + 23 (identification data) = 30 bytes
		if (data.Length < 30)
			return (0, 0, 0);

		// Skip common header (1 byte type + 6 bytes "vorbis")
		var ident = data.Slice (MinVorbisHeaderSize);

		// vorbis_version must be 0
		var version = ident[0] | (ident[1] << 8) | (ident[2] << 16) | (ident[3] << 24);
		if (version != 0)
			return (0, 0, 0);

		var channels = ident[4];
		var sampleRate = ident[5] | (ident[6] << 8) | (ident[7] << 16) | (ident[8] << 24);

		// Bitrate nominal (signed 32-bit little-endian) at offset 13-16 from ident start
		var bitrateNominal = ident[13] | (ident[14] << 8) | (ident[15] << 16) | (ident[16] << 24);

		return (sampleRate, channels, bitrateNominal);
	}

	VorbisComment EnsureVorbisComment ()
	{
		VorbisComment ??= NewComment ();
		return VorbisComment;
	}

	/// <summary>
	/// Renders the complete Ogg Vorbis file with updated metadata.
	/// </summary>
	/// <remarks>
	/// The original file data.
	/// </remarks>
	/// <returns>The rendered file data, or empty if rendering failed.</returns>
	/// <remarks>
	/// The Vorbis stream structure is preserved:
	/// <list type="number">
	/// <item>Identification header (unchanged)</item>
	/// <item>Comment header (rebuilt with current VorbisComment)</item>
	/// <item>Setup header (unchanged)</item>
	/// <item>Audio data (unchanged)</item>
	/// </list>
	/// </remarks>
	public BinaryData Render (ReadOnlySpan<byte> originalData) =>
		RenderCore (originalData, checkEndOfStream: true);

	BinaryData RenderCore (ReadOnlySpan<byte> originalData, bool checkEndOfStream)
	{
		// Parse original to extract header packets and find where audio starts
		var headerInfo = ExtractHeaderInfo (originalData);
		if (!headerInfo.IsSuccess)
			return BinaryData.Empty;

		// Build new comment packet
		// A file with no comment is written with an empty one, which the stream needs; the object stays as it is, so a
		// save that fails changes nothing (#281).
		var commentData = (VorbisComment ?? NewComment ()).Render ();
		var commentPacket = new byte[7 + commentData.Length + 1];
		commentPacket[0] = 3; // Type 3 = comment
		commentPacket[1] = (byte)'v';
		commentPacket[2] = (byte)'o';
		commentPacket[3] = (byte)'r';
		commentPacket[4] = (byte)'b';
		commentPacket[5] = (byte)'i';
		commentPacket[6] = (byte)'s';
		commentData.Span.CopyTo (commentPacket.AsSpan (7));
		commentPacket[commentPacket.Length - 1] = 1; // Framing bit

		// Build the output
		using var builder = new BinaryDataBuilder ();

		// Page 1: Identification header (BOS)
		// Uses shared OggPageHelper which validates segment table limits per RFC 3533
		var page1 = OggPageHelper.BuildOggPage (
			new[] { headerInfo.IdentificationPacket },
			OggPageFlags.BeginOfStream,
			0, // Granule position
			headerInfo.SerialNumber,
			0); // Sequence 0
		builder.Add (page1);

		// Pages 2+: Comment header (may span multiple pages) + Setup header
		// Try to fit comment and setup on one page; if comment is too large, split across pages
		var combinedSegments = CalculateSegmentsNeeded (commentPacket.Length) + CalculateSegmentsNeeded (headerInfo.SetupPacket.Length);
		uint nextSequence;

		// A stream or first link with no audio page ends on its last header page (#298, #299).
		var endsStream = checkEndOfStream && OggPageHelper.EndsStreamAt (originalData, headerInfo.AudioDataStart);

		if (combinedSegments <= 255) {
			// Both packets fit on one page
			var page2 = OggPageHelper.BuildOggPage (
				new[] { commentPacket, headerInfo.SetupPacket },
				OggPageFlags.None,
				0, // Granule position (header pages have 0)
				headerInfo.SerialNumber,
				1); // Sequence 1
			if (endsStream)
				OggPageHelper.EndStream (page2);
			builder.Add (page2);
			nextSequence = 2;
		} else {
			// Comment is too large - split it, then add setup on its own page
			var (commentPages, seqAfterComment) = OggPageHelper.BuildMultiPagePacket (
				commentPacket,
				OggPageFlags.None,
				0,
				headerInfo.SerialNumber,
				1);
			foreach (var page in commentPages)
				builder.Add (page);

			// Setup can itself exceed 255 segments; the single-page builder throws past that.
			var (setupPages, seqAfterSetup) = OggPageHelper.BuildMultiPagePacket (
				headerInfo.SetupPacket,
				OggPageFlags.None,
				0,
				headerInfo.SerialNumber,
				seqAfterComment);
			if (endsStream)
				OggPageHelper.EndStream (setupPages[^1]);
			foreach (var page in setupPages)
				builder.Add (page);
			nextSequence = seqAfterSetup;
		}

		// Renumber and fix audio pages (sequence numbers + EOS flag)
		// The audio pages, carried across whole or not at all (#199).
		var audio = OggPageHelper.CarryAudioPages (originalData, headerInfo.AudioDataStart, headerInfo.SerialNumber, nextSequence);
		if (audio is null)
			return BinaryData.Empty;
		builder.Add (audio);

		return builder.ToBinaryData ();
	}

	/// <summary>
	/// Saves the file to the specified path using atomic write.
	/// </summary>
	/// <param name="path">The target file path.</param>
	/// <param name="originalData">The bytes of the file this object was read from, or of a file it has saved since; the
	/// payload is taken from them. Bytes of any other length fail with a result, and nothing is written.</param>
	/// <param name="fileSystem">Optional file system abstraction for testing.</param>
	/// <returns>A result indicating success or failure.</returns>
	public FileWriteResult SaveToFile (string path, ReadOnlySpan<byte> originalData, IFileSystem? fileSystem = null)
	{
		if (PictureSkip.Refuse (this) is { } denied)
			return denied;

		if (Source.Refuse ("Ogg Vorbis", originalData.Length) is { } mismatch)
			return mismatch;

		var rendered = Render (originalData);
		if (rendered.IsEmpty)
			return FileWriteResult.Failure ("Failed to render Ogg Vorbis file");

		fileSystem ??= _sourceFileSystem;
		var source = SavedOverSource.SourceFor (SourcePath, path, fileSystem, originalData);
		return Saved (AtomicFileWriter.Write (path, rendered.Span, fileSystem), path, fileSystem, source);
	}

	FileWriteResult Saved (FileWriteResult result, string path, IFileSystem? fileSystem, string? source)
	{
		if (result.IsSuccess && _creation?.Holds (VorbisComment) == true
			&& SavedOverSource.WroteOver (SourcePath, _sourceFileSystem, source, path, fileSystem ?? _sourceFileSystem))
			_creation.Written ();
		return Source.Saved (result);
	}

	async Task<FileWriteResult> Saved (Task<FileWriteResult> save, string path, IFileSystem? fileSystem, string? source) =>
		Saved (await save.ConfigureAwait (false), path, fileSystem, source);

	/// <summary>
	/// Asynchronously saves the file to the specified path using atomic write.
	/// </summary>
	/// <param name="path">The target file path.</param>
	/// <param name="originalData">The bytes of the file this object was read from, or of a file it has saved since; the
	/// payload is taken from them. Bytes of any other length fail with a result, and nothing is written.</param>
	/// <param name="fileSystem">Optional file system abstraction for testing.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>A task containing a result indicating success or failure.</returns>
	public Task<FileWriteResult> SaveToFileAsync (
		string path,
		ReadOnlyMemory<byte> originalData,
		IFileSystem? fileSystem = null,
		CancellationToken cancellationToken = default)
	{
		if (PictureSkip.Refuse (this) is { } denied)
			return Task.FromResult (denied);

		if (Source.Refuse ("Ogg Vorbis", originalData.Length) is { } mismatch)
			return Task.FromResult (mismatch);

		var rendered = Render (originalData.Span);
		if (rendered.IsEmpty)
			return Task.FromResult (FileWriteResult.Failure ("Failed to render Ogg Vorbis file"));

		fileSystem ??= _sourceFileSystem;
		var source = SavedOverSource.SourceFor (SourcePath, path, fileSystem, originalData.Span);
		return Saved (AtomicFileWriter.WriteAsync (path, rendered.Memory, fileSystem, cancellationToken), path, fileSystem, source);
	}

	/// <summary>
	/// Saves the file to the specified path, copying audio from the source file one page at a time.
	/// </summary>
	/// <remarks>
	/// Header pages are rebuilt from <see cref="SourcePath"/>. Each audio page is rewritten in a
	/// reused buffer. Requires that the file was read using <see cref="ReadFromFile"/>,
	/// <see cref="ReadFromFileAsync"/>, or <see cref="MediaFile.Read(string, IFileSystem?)"/>.
	/// </remarks>
	/// <param name="path">The target file path.</param>
	/// <param name="fileSystem">Optional file system abstraction for testing.</param>
	/// <returns>A result indicating success or failure.</returns>
	public FileWriteResult SaveToFile (string path, IFileSystem? fileSystem = null) =>
		SaveStreaming (path, fileSystem, default);

	FileWriteResult SaveStreaming (string path, IFileSystem? fileSystem, CancellationToken cancellationToken)
	{
		if (PictureSkip.Refuse (this) is { } denied)
			return denied;

		if (string.IsNullOrEmpty (SourcePath))
			return FileWriteResult.Failure ("No source path available. File was not read from disk.");

		var fs = fileSystem ?? _sourceFileSystem;
		return Saved (OggStreamSave.Save (
			SourcePath!,
			path,
			fs,
			OggHeaderKind.Vorbis,
			headers => {
				var rendered = RenderCore (headers, checkEndOfStream: false);
				return rendered.IsEmpty ? null : rendered.ToArray ();
			},
			"Failed to render Ogg Vorbis file",
			cancellationToken), path, fs, SourcePath);
	}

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
		if (PictureSkip.Refuse (this) is { } denied)
			return denied;
		if (string.IsNullOrEmpty (SourcePath))
			return FileWriteResult.Failure ("No source path available. File was not read from disk.");

		return SaveToFile (SourcePath!, fileSystem);
	}

	/// <summary>
	/// Asynchronously saves the file to the specified path, re-reading from the source file.
	/// </summary>
	/// <param name="path">The target file path.</param>
	/// <param name="fileSystem">Optional file system abstraction for testing.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>A task containing a result indicating success or failure.</returns>
	public Task<FileWriteResult> SaveToFileAsync (
		string path,
		IFileSystem? fileSystem = null,
		CancellationToken cancellationToken = default) =>
		Task.FromResult (SaveStreaming (path, fileSystem, cancellationToken));

	/// <summary>
	/// Asynchronously saves the file back to its source path.
	/// </summary>
	/// <param name="fileSystem">Optional file system abstraction for testing.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>A task containing a result indicating success or failure.</returns>
	public Task<FileWriteResult> SaveToFileAsync (
		IFileSystem? fileSystem = null,
		CancellationToken cancellationToken = default)
	{
		if (PictureSkip.Refuse (this) is { } denied)
			return Task.FromResult (denied);
		if (string.IsNullOrEmpty (SourcePath))
			return Task.FromResult (FileWriteResult.Failure ("No source path available. File was not read from disk."));

		return SaveToFileAsync (SourcePath!, fileSystem, cancellationToken);
	}

	/// <summary>
	/// Calculates the number of Ogg segments needed for a packet of the given size.
	/// </summary>
	/// <remarks>
	/// Per the Ogg specification, segment values of 255 signal continuation.
	/// A segment &lt; 255 bytes signals packet end. Therefore:
	/// - A 254-byte packet needs 1 segment (value 254)
	/// - A 255-byte packet needs 2 segments (255, then 0 to signal end)
	/// - A 256-byte packet needs 2 segments (255, then 1)
	/// The formula works out to (length / 255) + 1 for all non-zero lengths.
	/// </remarks>
	static int CalculateSegmentsNeeded (int packetLength)
	{
		if (packetLength == 0)
			return 1; // Empty packet needs one 0-byte segment

		// Both cases (remainder == 0 and remainder != 0) require segments + 1:
		// - remainder == 0: need extra 0-byte segment to signal packet end
		// - remainder != 0: need one more segment for the remaining bytes
		return (packetLength / 255) + 1;
	}

	/// <summary>
	/// Header extraction result containing packets and position info.
	/// </summary>
	readonly struct HeaderInfo
	{
		public bool IsSuccess { get; }
		public byte[] IdentificationPacket { get; }
		public byte[] SetupPacket { get; }
		public uint SerialNumber { get; }
		public int AudioDataStart { get; }

		public HeaderInfo (byte[] identPacket, byte[] setupPacket, uint serialNumber, int audioDataStart)
		{
			IsSuccess = true;
			IdentificationPacket = identPacket;
			SetupPacket = setupPacket;
			SerialNumber = serialNumber;
			AudioDataStart = audioDataStart;
		}

		public static HeaderInfo Failure () => new ();
	}

	/// <summary>
	/// Extracts the header packets from the original file.
	/// </summary>
	/// <remarks>
	/// Uses the shared <see cref="OggPageHelper.ExtractHeaderPackets"/> for packet reassembly.
	/// Vorbis has 3 header packets: identification (0), comment (1), setup (2).
	/// Audio data starts after the page containing the setup header.
	/// </remarks>
	static HeaderInfo ExtractHeaderInfo (ReadOnlySpan<byte> data)
	{
		// Extract all 3 header packets: identification, comment, setup
		// BytesConsumed gives us where audio data starts
		var packetsResult = OggPageHelper.ExtractHeaderPackets (data, maxPackets: 3);
		if (!packetsResult.IsSuccess || packetsResult.Packets.Count < 3)
			return HeaderInfo.Failure ();

		var identPacket = packetsResult.Packets[0];
		if (!IsVorbisIdentificationHeader (identPacket))
			return HeaderInfo.Failure ();

		// Skip packet 1 (comment) - we rebuild it
		var setupPacket = packetsResult.Packets[2];
		if (!IsVorbisSetupHeader (setupPacket))
			return HeaderInfo.Failure ();

		return new HeaderInfo (identPacket, setupPacket, packetsResult.SerialNumber, packetsResult.BytesConsumed);
	}

	static bool IsVorbisSetupHeader (ReadOnlySpan<byte> data)
	{
		if (data.Length < MinVorbisHeaderSize)
			return false;

		// Packet type 5 + "vorbis"
		return data[0] == 5 &&
			data[1] == VorbisMagic[0] && data[2] == VorbisMagic[1] &&
			data[3] == VorbisMagic[2] && data[4] == VorbisMagic[3] &&
			data[5] == VorbisMagic[4] && data[6] == VorbisMagic[5];
	}

	static bool IsVorbisSetupHeader (byte[] data) =>
		IsVorbisSetupHeader (data.AsSpan ());

	/// <summary>
	/// Releases resources used by this instance.
	/// </summary>
	/// <remarks>
	/// Clears internal references to allow garbage collection.
	/// </remarks>
	public void Dispose ()
	{
		if (_disposed)
			return;

		VorbisComment = null;
		SourcePath = null;
		_sourceFileSystem = null;
		_disposed = true;
	}
}

/// <summary>
/// Represents the result of reading an <see cref="OggVorbisFile"/> from binary data.
/// </summary>
public readonly struct OggVorbisFileReadResult : IEquatable<OggVorbisFileReadResult>, ISourceRecorder
{
	/// <summary>
	/// Gets the parsed file, or null if parsing failed.
	/// </summary>
	public OggVorbisFile? File { get; }

	/// <inheritdoc />
	SourceLength? ISourceRecorder.Source => File?.Source;

	/// <summary>
	/// Gets a value indicating whether parsing was successful.
	/// </summary>
	public bool IsSuccess => File is not null && Error is null;

	/// <summary>
	/// Gets the error message if parsing failed, or null if successful.
	/// </summary>
	public string? Error { get; }

	/// <summary>
	/// Gets the number of bytes consumed from the input data.
	/// </summary>
	public int BytesConsumed { get; }

	OggVorbisFileReadResult (OggVorbisFile? file, string? error, int bytesConsumed)
	{
		File = file;
		Error = error;
		BytesConsumed = bytesConsumed;
	}

	/// <summary>
	/// Creates a successful result.
	/// </summary>
	/// <param name="file">The parsed file.</param>
	/// <param name="bytesConsumed">The number of bytes consumed.</param>
	/// <returns>A successful result.</returns>
	public static OggVorbisFileReadResult Success (OggVorbisFile file, int bytesConsumed) =>
		new (file, null, bytesConsumed);

	/// <summary>
	/// Creates a failure result.
	/// </summary>
	/// <param name="error">The error message.</param>
	/// <returns>A failure result.</returns>
	public static OggVorbisFileReadResult Failure (string error) =>
		new (null, error, 0);

	/// <inheritdoc/>
	public bool Equals (OggVorbisFileReadResult other) =>
		ReferenceEquals (File, other.File) &&
		Error == other.Error &&
		BytesConsumed == other.BytesConsumed;

	/// <inheritdoc/>
	public override bool Equals (object? obj) =>
		obj is OggVorbisFileReadResult other && Equals (other);

	/// <inheritdoc/>
	public override int GetHashCode () => HashCode.Combine (File, Error, BytesConsumed);

	/// <summary>
	/// Determines whether two results are equal.
	/// </summary>
	public static bool operator == (OggVorbisFileReadResult left, OggVorbisFileReadResult right) =>
		left.Equals (right);

	/// <summary>
	/// Determines whether two results are not equal.
	/// </summary>
	public static bool operator != (OggVorbisFileReadResult left, OggVorbisFileReadResult right) =>
		!left.Equals (right);
}
