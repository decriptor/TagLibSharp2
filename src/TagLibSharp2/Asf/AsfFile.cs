// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;

using TagLibSharp2.Core;

namespace TagLibSharp2.Asf;

/// <summary>
/// Represents an ASF/WMA audio file.
/// </summary>
public sealed class AsfFile : IMediaFile, IPictureSkippable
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

	bool _disposed;
	byte[] _originalData = [];

	/// <summary>
	/// Gets the ASF tag.
	/// </summary>
	public AsfTag Tag { get; }

	/// <summary>
	/// Gets the audio properties.
	/// </summary>
	public AudioProperties Properties { get; }

	/// <summary>
	/// Gets the File Properties Object the header holds, or null when it has none (ASF Specification 01.20.03, File
	/// Properties Object).
	/// </summary>
	/// <remarks>
	/// <see cref="Properties"/> takes its duration from this object, so <see cref="AsfFileProperties.IsBroadcast"/>
	/// tells why a file still being written reads a duration of 0. A header with more than one (the specification allows
	/// one) gives the last. A save copies the object and writes the length it wrote as its File Size when the length
	/// changed (#253). After a successful save over the source this is the object that save wrote, as a fresh read of
	/// the file shows it; after a save to another path it is still the source's, as the object still describes the source.
	/// </remarks>
	public AsfFileProperties? FileProperties { get; private set; }

	// The length of the file the object describes: -1 until a save over the source, when it is the length that save
	// wrote (#253); until then it is the length the read saw. A save elsewhere leaves the source described.
	long _describedLength = -1;

	/// <summary>
	/// Gets the source file path if the file was read from disk.
	/// </summary>
	public string? SourcePath { get; private set; }

	IFileSystem? _sourceFileSystem;

	/// <inheritdoc />
	Tag? IMediaFile.Tag => Tag;

	/// <inheritdoc />
	IMediaProperties? IMediaFile.AudioProperties => Properties;

	/// <inheritdoc />
	VideoProperties? IMediaFile.VideoProperties => null;

	/// <inheritdoc />
	ImageProperties? IMediaFile.ImageProperties => null;

	/// <inheritdoc />
	MediaTypes IMediaFile.MediaTypes => Properties.IsValid ? MediaTypes.Audio : MediaTypes.None;

	/// <inheritdoc />
	public MediaFormat Format => MediaFormat.Asf;

	AsfFile (AsfTag tag, AudioProperties audioProperties, AsfFileProperties? fileProperties)
	{
		Tag = tag;
		Properties = audioProperties;
		FileProperties = fileProperties;
	}

	// ═══════════════════════════════════════════════════════════════
	// Convenience Properties (delegating to Tag)
	// ═══════════════════════════════════════════════════════════════

	/// <summary>
	/// Gets or sets the title (delegates to Tag.Title).
	/// </summary>
	public string? Title {
		get => Tag.Title;
		set => Tag.Title = value;
	}

	/// <summary>
	/// Gets or sets the artist (delegates to Tag.Artist).
	/// </summary>
	public string? Artist {
		get => Tag.Artist;
		set => Tag.Artist = value;
	}

	/// <summary>
	/// Gets or sets the album (delegates to Tag.Album).
	/// </summary>
	public string? Album {
		get => Tag.Album;
		set => Tag.Album = value;
	}

	// ═══════════════════════════════════════════════════════════════
	// Parsing
	// ═══════════════════════════════════════════════════════════════

	/// <summary>
	/// Reads an ASF file from binary data.
	/// </summary>
	public static AsfFileReadResult Read (ReadOnlySpan<byte> data) =>
		SourceLength.Recorded (Parse (data), data.Length);

	// The parse of Read without the length it records: a stream reader parses part of the stream and records the
	// stream's length.
	static AsfFileReadResult Parse (ReadOnlySpan<byte> data)
	{
		// Minimum size: Header GUID (16) + Size (8) + Count (4) + Reserved (2) = 30
		if (data.Length < 30)
			return AsfFileReadResult.Failure ("Invalid ASF file: data too short for header");

		var offset = 0;

		// Verify header GUID
		var headerGuidResult = AsfGuid.Parse (data[offset..]);
		if (!headerGuidResult.IsSuccess)
			return AsfFileReadResult.Failure ($"Failed to parse header GUID: {headerGuidResult.Error}");

		if (headerGuidResult.Value != AsfGuids.HeaderObject)
			return AsfFileReadResult.Failure ("Invalid ASF file: not an ASF file");

		offset += 16;

		// Read header size
		var headerSize = BinaryPrimitives.ReadUInt64LittleEndian (data[offset..]);
		offset += 8;

		if (headerSize > (ulong)data.Length)
			return AsfFileReadResult.Failure ("Invalid ASF file: header size exceeds available data");

		// Skip the child object count: the objects that fill the header size are its objects (#200)
		offset += 4;

		// Skip reserved bytes (2)
		offset += 2;

		// Parse child objects
		AsfContentDescription? contentDesc = null;
		AsfExtendedContentDescription? extendedDesc = null;
		AsfFileProperties? fileProps = null;
		AsfStreamProperties? streamProps = null;
		List<AsfMetadataRecord>? metadata = null;
		List<AsfMetadataRecord>? library = null;
		var extensionUnreadable = false;

		// The header's objects are those that fill its size, whatever the count says (#200).
		var headerEnd = (int)headerSize;
		while (MoreObjects (offset, headerEnd)) {
			var contentSize = ObjectContentSize (data.Slice (offset, 24), headerEnd - offset - 24, out var objectGuid);
			if (contentSize < 0)
				break; // Stop parsing but don't fail completely
			offset += 24;

			var objectContent = data.Slice (offset, contentSize);

			// Parse known objects
			if (objectGuid == AsfGuids.ContentDescriptionObject) {
				var result = AsfContentDescription.Parse (objectContent);
				if (result.IsSuccess)
					contentDesc = result.Value;
			} else if (objectGuid == AsfGuids.ExtendedContentDescriptionObject) {
				var result = AsfExtendedContentDescription.Parse (objectContent);
				if (result.IsSuccess)
					extendedDesc = result.Value;
			} else if (objectGuid == AsfGuids.FilePropertiesObject) {
				var result = AsfFileProperties.Parse (objectContent);
				if (result.IsSuccess)
					fileProps = result.Value;
			} else if (objectGuid == AsfGuids.StreamPropertiesObject) {
				var result = AsfStreamProperties.Parse (objectContent);
				if (result.IsSuccess && result.Value.IsAudio)
					streamProps = result.Value;
			} else if (objectGuid == AsfGuids.HeaderExtensionObject) {
				ReadHeaderExtension (objectContent, ref metadata, ref library, ref extensionUnreadable);
			}

			offset += contentSize;
		}

		// Create tag
		var tag = new AsfTag (contentDesc, extendedDesc);
		tag.AttachHeaderExtension (metadata, library, extensionUnreadable);

		// Create audio properties
		var audioProps = CreateAudioProperties (fileProps, streamProps);

		var file = new AsfFile (tag, audioProps, fileProps);
		file._originalData = data.ToArray ();
		return AsfFileReadResult.Success (file);
	}

	// The header-object walk of Read (ASF spec rev. 01.20.03 §3.1, §3.2), shared with the picture skip so both
	// stop at the same object.

	/// <summary>
	/// Whether another header child is read: a 24-byte header fits before the end of the header, which an object of
	/// only a header ending it does (the 27-byte Ogg page twin of #189). The declared count is not trusted (#200):
	/// the header's objects are the ones that fill its declared size, so a count short of them reads them all, and a
	/// save carries them all.
	/// </summary>
	internal static bool MoreObjects (long offset, long length) =>
		offset <= length - 24;

	/// <summary>
	/// The content size of the object whose GUID and size are <paramref name="header"/>, or -1 when the walk stops:
	/// a GUID that does not parse, a size below the 24-byte header or above int.MaxValue, or content past the
	/// <paramref name="room"/> bytes after the header.
	/// </summary>
	internal static int ObjectContentSize (ReadOnlySpan<byte> header, long room, out AsfGuid guid)
	{
		guid = default;
		var guidResult = AsfGuid.Parse (header);
		if (!guidResult.IsSuccess)
			return -1;
		guid = guidResult.Value;
		var objectSize = BinaryPrimitives.ReadUInt64LittleEndian (header.Slice (16));
		if (objectSize < 24 || objectSize > int.MaxValue)
			return -1;
		var contentSize = (int)(objectSize - 24);
		return contentSize > room ? -1 : contentSize;
	}

	// Header Extension Object (ASF spec rev. 01.20.03 §3.4): Reserved Field 1 (GUID), Reserved Field 2 (WORD),
	// Header Extension Data Size (DWORD), then child objects.
	const int HeaderExtensionFixedSize = 16 + 2 + 4;

	// ASF_Reserved_1, the value of Reserved Field 1 (§3.4).
	static readonly AsfGuid HeaderExtensionReserved1 = AsfGuid.Parse (
		new byte[] { 0x11, 0xD2, 0xD3, 0xAB, 0xBA, 0xA9, 0xCF, 0x11, 0x8E, 0xE6, 0x00, 0xC0, 0x0C, 0x20, 0x53, 0x65 }).Value;

	/// <summary>
	/// Reads the Metadata Object (§4.7) and Metadata Library Object (§4.8) out of a Header Extension Object.
	/// A second copy of either, or one whose records run past it, makes the extension unreadable: the tag can
	/// then not promise which values a name holds.
	/// </summary>
	static void ReadHeaderExtension (ReadOnlySpan<byte> content, ref List<AsfMetadataRecord>? metadata,
		ref List<AsfMetadataRecord>? library, ref bool unreadable)
	{
		var children = HeaderExtensionChildren (content, out var complete);
		if (!complete)
			unreadable = true;
		foreach (var (guid, body, _) in children) {
			if (guid != AsfGuids.MetadataObject && guid != AsfGuids.MetadataLibraryObject)
				continue;

			var isLibrary = guid == AsfGuids.MetadataLibraryObject;
			if ((isLibrary ? library : metadata) is not null ||
				!AsfMetadataRecord.TryParseObject (body, out var records)) {
				unreadable = true;
				continue;
			}

			if (isLibrary)
				library = records;
			else
				metadata = records;
		}
	}

	/// <summary>
	/// The child objects of a Header Extension Object's content: GUID, body after GUID and size, and the whole
	/// object. A child that does not fit ends the walk, and <paramref name="complete"/> is then false: a Metadata
	/// Library Object could hide past it.
	/// </summary>
	static List<(AsfGuid Guid, byte[] Body, byte[] Whole)> HeaderExtensionChildren (ReadOnlySpan<byte> content, out bool complete)
	{
		var children = new List<(AsfGuid, byte[], byte[])> ();
		complete = false;
		if (content.Length < HeaderExtensionFixedSize)
			return children;

		var dataSize = BinaryPrimitives.ReadUInt32LittleEndian (content.Slice (18));
		var data = content.Slice (HeaderExtensionFixedSize);
		if (dataSize < (uint)data.Length)
			data = data.Slice (0, (int)dataSize);

		var offset = 0;
		while (data.Length - offset >= 24) {
			var guid = AsfGuid.Parse (data.Slice (offset));
			var size = BinaryPrimitives.ReadUInt64LittleEndian (data.Slice (offset + 16));
			if (!guid.IsSuccess || size < 24 || size > (ulong)(data.Length - offset))
				break;
			var whole = data.Slice (offset, (int)size);
			children.Add ((guid.Value, whole.Slice (24).ToArray (), whole.ToArray ()));
			offset += (int)size;
		}

		complete = offset == data.Length;
		return children;
	}

	/// <summary>
	/// Rebuilds a Header Extension Object with the tag's Metadata and Metadata Library records in place of the
	/// old objects, dropping emptied metadata objects and returning null when no child objects remain (#308).
	/// Other children keep their bytes and order. Null <paramref name="original"/> builds a new
	/// object holding only the records.
	/// </summary>
	static byte[]? RenderHeaderExtension (byte[]? original, AsfTag tag)
	{
		var reserved1 = HeaderExtensionReserved1.Render ().ToArray ();
		ushort reserved2 = 6;
		var children = new List<byte[]> ();
		var wroteMetadata = false;
		var wroteLibrary = false;
		if (original is not null && original.Length >= 24 + HeaderExtensionFixedSize) {
			var content = original.AsSpan (24);
			reserved1 = content.Slice (0, 16).ToArray ();
			reserved2 = BinaryPrimitives.ReadUInt16LittleEndian (content.Slice (16));
			foreach (var (guid, _, whole) in HeaderExtensionChildren (content, out _)) {
				if (guid == AsfGuids.MetadataObject) {
					if (!wroteMetadata && tag.MetadataRecords is { Count: > 0 } metadata)
						children.Add (AsfMetadataRecord.RenderObject (AsfGuids.MetadataObject, metadata));
					wroteMetadata = true;
				} else if (guid == AsfGuids.MetadataLibraryObject) {
					if (!wroteLibrary && tag.LibraryRecords is { Count: > 0 } library)
						children.Add (AsfMetadataRecord.RenderObject (AsfGuids.MetadataLibraryObject, library));
					wroteLibrary = true;
				} else {
					children.Add (whole);
				}
			}
		}
		if (!wroteLibrary && tag.LibraryRecords is { Count: > 0 } added)
			children.Add (AsfMetadataRecord.RenderObject (AsfGuids.MetadataLibraryObject, added));

		// The Header Extension Object is mandatory, one only (ASF specification §3.4), so a file that had one keeps it
		// with no children, 46 bytes, as ffmpeg writes it; only a header that had none gets none (#308).
		if (children.Count == 0 && original is null)
			return null;

		var dataSize = 0;
		foreach (var child in children)
			dataSize += child.Length;
		var result = new byte[24 + HeaderExtensionFixedSize + dataSize];
		AsfGuids.HeaderExtensionObject.Render ().Span.CopyTo (result);
		BinaryPrimitives.WriteUInt64LittleEndian (result.AsSpan (16), (ulong)result.Length);
		reserved1.CopyTo (result, 24);
		BinaryPrimitives.WriteUInt16LittleEndian (result.AsSpan (40), reserved2);
		BinaryPrimitives.WriteUInt32LittleEndian (result.AsSpan (42), (uint)dataSize);
		var offset = 24 + HeaderExtensionFixedSize;
		foreach (var child in children) {
			child.CopyTo (result, offset);
			offset += child.Length;
		}
		return result;
	}

	/// <summary>
	/// Reads the header object. The data object that follows is not copied.
	/// </summary>
	internal static AsfFileReadResult Read (Stream stream, string? sourcePath, IFileSystem? fileSystem) =>
		Read (stream, sourcePath, fileSystem, default);

	internal static AsfFileReadResult Read (Stream stream, string? sourcePath, IFileSystem? fileSystem, MediaReadOptions options)
	{
		if (!stream.CanSeek)
			return Read (new MemoryStream (StreamBytes.ReadToEnd (stream), writable: false), sourcePath, fileSystem, options);

		if (options.SkipPictures) {
			// A header the stream does not hold whole, or whose size is out of range, fails the full read before any
			// picture is parsed, so that read is used as it is.
			using var stripped = AsfPictureSkip.ReadHeader (stream);
			var skipped = stripped is not null
				? Finish (Parse (stripped.GetBuffer ().AsSpan (0, (int)stripped.Length)), sourcePath, fileSystem, dropPayload: stream.Position < stream.Length)
				: ReadHeaderBytes (stream, sourcePath, fileSystem);
			if (skipped.IsSuccess && skipped.File is not null)
				skipped.File.MarkPicturesSkipped ();
			return skipped;
		}

		return ReadHeaderBytes (stream, sourcePath, fileSystem);
	}

	static AsfFileReadResult ReadHeaderBytes (Stream stream, string? sourcePath, IFileSystem? fileSystem)
	{
		stream.Position = 0;
		var head = StreamBytes.ReadAtMost (stream, 30);
		if (head.Length < 30)
			return Finish (Read (head), sourcePath, fileSystem, dropPayload: false);

		var headerSize = BinaryPrimitives.ReadUInt64LittleEndian (head.AsSpan (16));
		if (headerSize < 30 || headerSize > int.MaxValue)
			return AsfFileReadResult.Failure ("Invalid ASF file: header size is out of range");

		var rest = StreamBytes.ReadAtMost (stream, (int)headerSize - head.Length);
		var header = new byte[head.Length + rest.Length];
		head.CopyTo (header, 0);
		rest.CopyTo (header, head.Length);
		var coversFile = headerSize >= (ulong)stream.Length;
		return Finish (SourceLength.Recorded (Parse (header), stream.Length), sourcePath, fileSystem, dropPayload: !coversFile);
	}

	static AsfFileReadResult Finish (AsfFileReadResult result, string? sourcePath, IFileSystem? fileSystem, bool dropPayload)
	{
		if (!result.IsSuccess || result.File is null)
			return result;

		result.File.SourcePath = sourcePath;
		result.File._sourceFileSystem = fileSystem;
		if (dropPayload)
			result.File._originalData = [];
		return result;
	}

	/// <summary>
	/// Attempts to read an ASF file from binary data.
	/// </summary>
	/// <param name="data">The file data.</param>
	/// <param name="file">When successful, contains the parsed file.</param>
	/// <returns>True if parsing succeeded; otherwise, false.</returns>
	public static bool TryRead (ReadOnlySpan<byte> data, out AsfFile? file)
	{
		var result = Read (data);
		file = result.File;
		return result.IsSuccess;
	}

	/// <summary>
	/// Attempts to read an ASF file from binary data.
	/// </summary>
	/// <param name="data">The file data.</param>
	/// <param name="file">When successful, contains the parsed file.</param>
	/// <returns>True if parsing succeeded; otherwise, false.</returns>
	public static bool TryRead (BinaryData data, out AsfFile? file) =>
		TryRead (data.Span, out file);

	/// <summary>
	/// Checks if the data appears to be a valid ASF file without fully parsing it.
	/// </summary>
	/// <param name="data">The data to check.</param>
	/// <returns>True if the data starts with the ASF Header Object GUID.</returns>
	public static bool IsValidFormat (ReadOnlySpan<byte> data)
	{
		// Need at least 16 bytes for GUID
		if (data.Length < 16)
			return false;

		// Check for ASF Header Object GUID: 30 26 B2 75 8E 66 CF 11 A6 D9 00 AA 00 62 CE 6C
		return data[0] == 0x30 && data[1] == 0x26 && data[2] == 0xB2 && data[3] == 0x75 &&
			   data[4] == 0x8E && data[5] == 0x66 && data[6] == 0xCF && data[7] == 0x11 &&
			   data[8] == 0xA6 && data[9] == 0xD9 && data[10] == 0x00 && data[11] == 0xAA &&
			   data[12] == 0x00 && data[13] == 0x62 && data[14] == 0xCE && data[15] == 0x6C;
	}

	/// <summary>
	/// Reads an ASF file from a file path.
	/// </summary>
	/// <remarks>
	/// The same read <see cref="MediaFile.Read(string, IFileSystem?)"/> makes: the Data Object stays on disk, and a save copies
	/// it from the file the object describes, which after a save over the source is the file that save wrote.
	/// </remarks>
	public static AsfFileReadResult ReadFromFile (string path, IFileSystem? fileSystem = null)
	{
		// The stream read MediaFile.Read makes, so both give the same object (#282).
		return PathRead.Read (path, fileSystem, (stream, fs) => Read (stream, path, fs, default), AsfFileReadResult.Failure);
	}

	/// <summary>
	/// Reads an ASF file from a file path asynchronously.
	/// </summary>
	public static Task<AsfFileReadResult> ReadFromFileAsync (
		string path,
		IFileSystem? fileSystem = null,
		CancellationToken cancellationToken = default)
	{
		// The stream read MediaFile.ReadAsync makes, so both give the same object (#282).
		return PathRead.ReadAsync (path, fileSystem, (stream, fs) => Read (stream, path, fs, default), AsfFileReadResult.Failure,
			cancellationToken);
	}

	static AudioProperties CreateAudioProperties (AsfFileProperties? fileProps, AsfStreamProperties? streamProps)
	{
		var duration = fileProps?.Duration ?? TimeSpan.Zero;
		var bitrate = Rates.Kbps ((long)(fileProps?.MaxBitrate ?? 0));
		var sampleRate = Rates.SampleRate (streamProps?.SampleRate ?? 0);
		var channels = streamProps?.Channels ?? 0;
		var bitsPerSample = streamProps?.BitsPerSample ?? 0;
		var codec = streamProps?.CodecName;

		return new AudioProperties (duration, bitrate, sampleRate, bitsPerSample, channels, codec);
	}

	// ═══════════════════════════════════════════════════════════════
	// Rendering
	// ═══════════════════════════════════════════════════════════════

	/// <summary>
	/// Renders the ASF file with updated metadata to a byte array.
	/// </summary>
	/// <remarks>
	/// The original file data to preserve audio content from.
	/// </remarks>
	/// <returns>The rendered file bytes, or empty when the header's objects do not fill it whole (#200).</returns>
	public byte[] Render (ReadOnlySpan<byte> originalData) => Render (originalData, out _);

	byte[] Render (ReadOnlySpan<byte> originalData, out ulong? fileSize) => Render (originalData, out fileSize, out _);

	// headerLength is the length of the rebuilt header at the front of the bytes returned: 0 when the header did not parse.
	byte[] Render (ReadOnlySpan<byte> originalData, out ulong? fileSize, out int headerLength)
	{
		fileSize = null;
		headerLength = 0;

		// Parse original header to find structure
		var headerInfo = ParseHeaderStructure (originalData);
		if (!headerInfo.IsValid)
			return originalData.ToArray (); // Can't parse, return unchanged
		if (headerInfo.IsRefused)
			return [];

		var newHeader = RenderRebuiltHeader (headerInfo, originalData.Length, out fileSize);
		headerLength = newHeader.Length;

		// Combine header with data object and remainder
		using var ms = new MemoryStream ();
		ms.Write (newHeader, 0, newHeader.Length);
		ms.Write (originalData[headerInfo.HeaderEndOffset..].ToArray (), 0,
			originalData.Length - headerInfo.HeaderEndOffset);
		return ms.ToArray ();
	}

	// Same child objects Render writes. The bytes after HeaderEndOffset stay in the source file, which is
	// sourceLength bytes long. fileSize is the File Size written, or null when the header has no File Properties Object.
	byte[] RenderRebuiltHeader (HeaderParseInfo headerInfo, long sourceLength, out ulong? fileSize)
	{
		var childObjects = new List<byte[]> ();

		// Every object goes back in the order it was read (#257); the specification sets no order. The Content
		// Description and Extended Content Description Objects are rendered from the tag where the first of each was,
		// and a later copy of either (the specification allows one) is dropped. The Header Extension Object is rebuilt
		// only when a write changed its Metadata or Metadata Library records.
		var contentDesc = Tag.ContentDescription;
		var hasDescription = !string.IsNullOrEmpty (contentDesc.Title) ||
			!string.IsNullOrEmpty (contentDesc.Author) ||
			!string.IsNullOrEmpty (contentDesc.Copyright) ||
			!string.IsNullOrEmpty (contentDesc.Description) ||
			!string.IsNullOrEmpty (contentDesc.Rating);
		var extendedDesc = Tag.ExtendedContentDescription;
		var hasExtended = extendedDesc.Descriptors.Count > 0;
		var wroteExtension = false;
		var placedDescription = false;
		var placedExtended = false;
		foreach (var obj in headerInfo.Objects) {
			var guid = AsfGuid.Parse (obj).Value;
			if (guid == AsfGuids.ContentDescriptionObject) {
				if (!placedDescription && hasDescription)
					childObjects.Add (RenderContentDescriptionObject (contentDesc));
				placedDescription = true;
				continue;
			}

			if (guid == AsfGuids.ExtendedContentDescriptionObject) {
				if (!placedExtended && hasExtended)
					childObjects.Add (RenderExtendedContentDescriptionObject (extendedDesc));
				placedExtended = true;
				continue;
			}

			if (guid == AsfGuids.HeaderExtensionObject && Tag.HeaderExtensionChanged && !wroteExtension) {
				if (RenderHeaderExtension (obj, Tag) is { } renderedExtension)
					childObjects.Add (renderedExtension);
				wroteExtension = true;
				continue;
			}
			childObjects.Add (obj);
		}
		if (!wroteExtension && Tag.HeaderExtensionChanged && Tag.LibraryRecords is { Count: > 0 }
			&& RenderHeaderExtension (null, Tag) is { } addedExtension)
			childObjects.Add (addedExtension);

		// A description object the file did not have goes after the others.
		if (!placedDescription && hasDescription)
			childObjects.Add (RenderContentDescriptionObject (contentDesc));
		if (!placedExtended && hasExtended)
			childObjects.Add (RenderExtendedContentDescriptionObject (extendedDesc));

		var header = RenderHeaderObject ([.. childObjects]);
		var writtenLength = sourceLength - headerInfo.HeaderEndOffset + header.Length;
		fileSize = FileProperties is { } properties
			? AsfFileProperties.SavedFileSize (properties.FileSize, properties.Flags,
				_describedLength >= 0 ? _describedLength : Source.First ?? sourceLength, writtenLength)
			: null;
		if (fileSize is { } size)
			PatchFileSize (header, size);
		return header;
	}

	// Writes fileSize into the File Properties Object the read takes (#253): the last of the rebuilt header that holds a
	// whole one. The value comes from the object, not from the source bytes, so a save writes the same File Size whichever
	// file the payload is copied from (the one read, or one saved since). The specification allows one File Properties
	// Object; any other one a header holds stays as stored, so a save with no edit is byte for byte (review 2). The rest
	// of the header holds no length or offset that moves: the Header Object's size and count are written fresh, and
	// nothing records where the Data Object starts.
	static void PatchFileSize (byte[] header, ulong fileSize)
	{
		var offset = 30;
		var last = -1;
		while (MoreObjects (offset, header.Length)) {
			var size = (int)BinaryPrimitives.ReadUInt64LittleEndian (header.AsSpan (offset + 16));
			if (AsfGuid.Parse (header.AsSpan (offset)).Value == AsfGuids.FilePropertiesObject && size >= 24 + AsfFileProperties.MinContentSize)
				last = offset;

			offset += size;
		}

		if (last >= 0)
			BinaryPrimitives.WriteUInt64LittleEndian (header.AsSpan (last + 24 + AsfFileProperties.FileSizeOffset, 8), fileSize);
	}

	// After a successful save over the source the object describes the file it wrote: its length, and the File Properties
	// that save wrote. A save elsewhere leaves the source described, as a fresh read of it given the same edits describes
	// it (contract suite round 3, R3); a failed save changes neither. Either way the payload of a later span save may come
	// from any file the object saved (SourceLength).
	// After a read with no source, the source is the file the save wrote over when it held the bytes the object describes
	// (#280); an object read from data then keeps the bytes it wrote, which it now describes, in place of the ones it read.
	FileWriteResult Wrote (
		FileWriteResult result, ulong? fileSize, long writtenLength, ReadOnlyMemory<byte> header, string? source, IFileSystem? fileSystem,
		byte[]? written = null)
	{
		var files = SourcePath is null ? fileSystem : _sourceFileSystem ?? fileSystem;
		if (result.IsSuccess && SavedOverSource.Holds (source, files, writtenLength, new WrittenBytes (0, header))) {
			_describedLength = writtenLength;
			if (fileSize is { } size && FileProperties is { } properties)
				FileProperties = properties.WithFileSize (size);
			if (SourcePath is null && written is not null && _originalData.Length > 0)
				_originalData = written;
		}

		return Source.Saved (result);
	}

	static byte[] RenderHeaderObject (byte[][] childObjects)
	{
		// Calculate content size
		var contentSize = 6; // Object count (4) + Reserved (2)
		foreach (var child in childObjects)
			contentSize += child.Length;

		var totalSize = 24 + contentSize; // GUID (16) + Size (8) + content
		var result = new byte[totalSize];
		var offset = 0;

		// Write Header Object GUID
		AsfGuids.HeaderObject.Render ().ToArray ().CopyTo (result, offset);
		offset += 16;

		// Write size
		BinaryPrimitives.WriteUInt64LittleEndian (result.AsSpan (offset), (ulong)totalSize);
		offset += 8;

		// Write number of header objects
		BinaryPrimitives.WriteUInt32LittleEndian (result.AsSpan (offset), (uint)childObjects.Length);
		offset += 4;

		// Write reserved bytes (0x01, 0x02 per spec)
		result[offset++] = 0x01;
		result[offset++] = 0x02;

		// Write child objects
		foreach (var child in childObjects) {
			child.CopyTo (result, offset);
			offset += child.Length;
		}

		return result;
	}

	static byte[] RenderContentDescriptionObject (AsfContentDescription contentDesc)
	{
		var rendered = contentDesc.Render ();
		var contentBytes = rendered.ToArray ();

		// Object = GUID (16) + Size (8) + Content
		var result = new byte[24 + contentBytes.Length];
		AsfGuids.ContentDescriptionObject.Render ().ToArray ().CopyTo (result, 0);
		BinaryPrimitives.WriteUInt64LittleEndian (result.AsSpan (16), (ulong)result.Length);
		contentBytes.CopyTo (result, 24);
		return result;
	}

	static byte[] RenderExtendedContentDescriptionObject (AsfExtendedContentDescription extendedDesc)
	{
		var rendered = extendedDesc.Render ();
		var contentBytes = rendered.ToArray ();

		// Object = GUID (16) + Size (8) + Content
		var result = new byte[24 + contentBytes.Length];
		AsfGuids.ExtendedContentDescriptionObject.Render ().ToArray ().CopyTo (result, 0);
		BinaryPrimitives.WriteUInt64LittleEndian (result.AsSpan (16), (ulong)result.Length);
		contentBytes.CopyTo (result, 24);
		return result;
	}

	readonly struct HeaderParseInfo
	{
		public bool IsValid { get; }
		public int HeaderEndOffset { get; }
		/// <summary>Every object of the header, in the order read.</summary>
		public List<byte[]> Objects { get; }

		/// <summary>The header parsed, but its objects do not fill it whole: a save would drop bytes, and fails.</summary>
		public bool IsRefused { get; }

		public HeaderParseInfo (bool isValid, int headerEndOffset, List<byte[]> preservedObjects, bool isRefused = false)
		{
			IsValid = isValid;
			HeaderEndOffset = headerEndOffset;
			Objects = preservedObjects;
			IsRefused = isRefused;
		}

		public static HeaderParseInfo Invalid () => new (false, 0, []);

		public static HeaderParseInfo Refused () => new (true, 0, [], isRefused: true);
	}

	const string HeaderNotWhole = "Cannot save an ASF file whose header objects do not fill its header.";

	static HeaderParseInfo ParseHeaderStructure (ReadOnlySpan<byte> data)
	{
		var preservedObjects = new List<byte[]> ();

		if (data.Length < 30)
			return HeaderParseInfo.Invalid ();

		// Verify header GUID
		var headerGuidResult = AsfGuid.Parse (data);
		if (!headerGuidResult.IsSuccess || headerGuidResult.Value != AsfGuids.HeaderObject)
			return HeaderParseInfo.Invalid ();

		// Read header size
		var headerSize = BinaryPrimitives.ReadUInt64LittleEndian (data[16..]);
		if (headerSize > (ulong)data.Length)
			return HeaderParseInfo.Invalid ();


		var offset = 30; // After header: GUID (16) + Size (8) + Count (4) + Reserved (2)

		// Every object in the header is carried across byte for byte, whatever the count says, and the objects must
		// fill the header whole: bytes in it that are no object, or an object that runs past its end (a header size
		// that cuts the header short), would be dropped or written twice, so the save fails instead (#200).
		var headerEnd = (int)headerSize;
		while (MoreObjects (offset, headerEnd)) {
			var guidResult = AsfGuid.Parse (data[offset..]);
			if (!guidResult.IsSuccess)
				return HeaderParseInfo.Refused ();

			var objectSize = BinaryPrimitives.ReadUInt64LittleEndian (data[(offset + 16)..]);
			if (objectSize < 24 || objectSize > int.MaxValue)
				return HeaderParseInfo.Refused ();

			var objSize = (int)objectSize;
			if (offset + objSize > headerEnd)
				return HeaderParseInfo.Refused ();

			// Every object is kept in order; the description objects are rendered from the tag in their place.
			preservedObjects.Add (data.Slice (offset, objSize).ToArray ());

			offset += objSize;
		}

		if (offset != headerEnd)
			return HeaderParseInfo.Refused ();
		return new HeaderParseInfo (true, (int)headerSize, preservedObjects);
	}

	// ═══════════════════════════════════════════════════════════════
	// File I/O
	// ═══════════════════════════════════════════════════════════════

	/// <summary>
	/// Saves the file to the specified path using the provided original data.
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

		if (Source.Refuse ("ASF", originalData.Length) is { } mismatch)
			return mismatch;

		var fs = fileSystem ?? _sourceFileSystem ?? DefaultFileSystem.Instance;
		var rendered = Render (originalData, out var fileSize, out var headerLength);
		if (rendered.Length == 0)
			return FileWriteResult.Failure (HeaderNotWhole);
		var source = SavedOverSource.SourceFor (SourcePath, path, fs, originalData);
		return Wrote (AtomicFileWriter.Write (path, rendered, fs), fileSize, rendered.Length, rendered.AsMemory (0, headerLength), source, fs, rendered);
	}

	/// <summary>
	/// Saves the file to the specified path using internally stored data.
	/// </summary>
	/// <remarks>
	/// When the data object was left on disk, copies that range from <see cref="SourcePath"/>
	/// and writes a rebuilt header. A file read from a byte array still renders from memory.
	/// </remarks>
	/// <param name="path">The file path to save to.</param>
	/// <param name="fileSystem">Optional file system abstraction.</param>
	/// <returns>The result of the write operation.</returns>
	public FileWriteResult SaveToFile (string path, IFileSystem? fileSystem = null)
	{
		if (PictureSkip.Refuse (this) is { } denied)
			return denied;
		var fs = fileSystem ?? _sourceFileSystem;
		if (_originalData.Length > 0)
			return SaveToFile (path, _originalData, fs);
		if (SourcePath is not { Length: > 0 })
			return FileWriteResult.Failure ("No source path available. Use SaveToFile(path) instead.");

		return SaveFromSource (path, fs);
	}

	// Same bytes as Render: rebuilt header, then every byte after the declared header size.
	// A header that does not parse is copied through unchanged.
	FileWriteResult SaveFromSource (string destinationPath, IFileSystem? fileSystem, CancellationToken cancellationToken = default)
	{
		OpenedFile? source = null;
		byte[]? chunk = null;
		try {
			if (!PathSave.TryOpen (SourcePath!, fileSystem, out source, out var error))
				return error;

			if (cancellationToken.IsCancellationRequested)
				return FileWriteResult.Failure ("Failed to re-read source file: Operation was cancelled");

			chunk = StreamCopy.Rent ();
			var copyBuffer = chunk;
			var opened = source!;
			var fileLength = opened.Length;
			byte[]? headerBytes = null;
			ulong? fileSize = null;
			long copyStart = 0;
			var copyWhole = true;
			if (fileLength >= 30) {
				var probe = new byte[30];
				StreamCopy.Read (opened.Stream, probe, 0, 30, copyBuffer);
				if (TryDeclaredHeaderSize (probe, fileLength, out var headerSize)) {
					var header = new byte[headerSize];
					probe.AsSpan (0, 30).CopyTo (header);
					if (headerSize > 30)
						StreamCopy.Read (opened.Stream, header, 30, headerSize - 30, copyBuffer);

					var info = ParseHeaderStructure (header);
					if (info.IsRefused)
						return FileWriteResult.Failure (HeaderNotWhole);
					if (info.IsValid) {
						headerBytes = RenderRebuiltHeader (info, fileLength, out fileSize);
						copyStart = info.HeaderEndOffset;
						copyWhole = false;
					}
				}
			}

			if (copyWhole)
				copyStart = 0;

			if (opened.Stream.Position != copyStart)
				opened.Stream.Position = copyStart;

			var tail = fileLength - copyStart;
			var written = PathSave.Replace (destinationPath, opened, output => {
				if (headerBytes is not null)
					StreamCopy.Write (output, headerBytes, copyBuffer);
				if (tail > 0)
					StreamCopy.Copy (opened.Stream, output, tail, copyBuffer);
			});
			source = null;
			return Wrote (written, fileSize, (headerBytes?.Length ?? 0) + tail, headerBytes ?? ReadOnlyMemory<byte>.Empty, SourcePath, fileSystem);
		} catch (Exception ex) when (PathSave.IsReadFailure (ex)) {
			return PathSave.ReadFailure (ex);
		} finally {
			source?.Dispose ();
			if (chunk is not null)
				StreamCopy.Return (chunk);
		}
	}

	static bool TryDeclaredHeaderSize (ReadOnlySpan<byte> head, long fileLength, out int headerSize)
	{
		headerSize = 0;
		if (head.Length < 30 || fileLength < 30)
			return false;

		var headerGuid = AsfGuid.Parse (head);
		if (!headerGuid.IsSuccess || headerGuid.Value != AsfGuids.HeaderObject)
			return false;

		var size = BinaryPrimitives.ReadUInt64LittleEndian (head[16..]);
		if (size < 30 || size > (ulong)fileLength || size > int.MaxValue)
			return false;

		headerSize = (int)size;
		return true;
	}

	/// <summary>
	/// Saves the file back to its source path.
	/// </summary>
	/// <param name="fileSystem">Optional file system abstraction.</param>
	/// <returns>The result of the write operation.</returns>
	public FileWriteResult SaveToFile (IFileSystem? fileSystem = null)
	{
		if (PictureSkip.Refuse (this) is { } denied)
			return denied;
		if (string.IsNullOrEmpty (SourcePath))
			return FileWriteResult.Failure ("No source path available. Use SaveToFile(path) instead.");

		return SaveToFile (SourcePath!, fileSystem);
	}

	/// <summary>
	/// Saves the file to the specified path asynchronously using the provided original data.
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

		if (Source.Refuse ("ASF", originalData.Length) is { } mismatch)
			return mismatch;

		var fs = fileSystem ?? _sourceFileSystem ?? DefaultFileSystem.Instance;
		var rendered = Render (originalData.Span, out var fileSize, out var headerLength);
		if (rendered.Length == 0)
			return FileWriteResult.Failure (HeaderNotWhole);
		var source = SavedOverSource.SourceFor (SourcePath, path, fs, originalData.Span);
		return Wrote (await AtomicFileWriter.WriteAsync (path, rendered, fs, cancellationToken).ConfigureAwait (false), fileSize, rendered.Length, rendered.AsMemory (0, headerLength), source, fs, rendered);
	}

	/// <summary>
	/// Saves the file to the specified path asynchronously using internally stored data.
	/// </summary>
	/// <remarks>
	/// When the data object was left on disk, copies that range from <see cref="SourcePath"/>
	/// and writes a rebuilt header. A source that cannot be opened is reported before cancellation.
	/// A token that is already cancelled returns before the destination is replaced.
	/// The copy itself runs to completion.
	/// </remarks>
	/// <param name="path">The file path to save to.</param>
	/// <param name="fileSystem">Optional file system abstraction.</param>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>The result of the write operation.</returns>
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
			return Task.FromResult (FileWriteResult.Failure ("No source path available. Use SaveToFileAsync(path) instead."));

		return Task.FromResult (SaveFromSource (path, fs, cancellationToken));
	}

	/// <summary>
	/// Saves the file back to its source path asynchronously.
	/// </summary>
	/// <param name="fileSystem">Optional file system abstraction.</param>
	/// <param name="cancellationToken">Cancellation token.</param>
	/// <returns>The result of the write operation.</returns>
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

		SourcePath = null;
		_sourceFileSystem = null;
		_originalData = [];
		_disposed = true;
	}
}

/// <summary>
/// Result of reading an ASF file.
/// </summary>
public readonly struct AsfFileReadResult : IEquatable<AsfFileReadResult>, ISourceRecorder
{
	/// <summary>
	/// Gets the parsed ASF file, or null if parsing failed.
	/// </summary>
	public AsfFile? File { get; }

	/// <inheritdoc />
	SourceLength? ISourceRecorder.Source => File?.Source;

	/// <summary>
	/// Gets the error message if reading failed.
	/// </summary>
	public string? Error { get; }

	/// <summary>
	/// Gets whether reading was successful.
	/// </summary>
	public bool IsSuccess => File is not null && Error is null;

	AsfFileReadResult (AsfFile? file, string? error)
	{
		File = file;
		Error = error;
	}

	/// <summary>
	/// Creates a successful read result.
	/// </summary>
	public static AsfFileReadResult Success (AsfFile file) => new (file, null);

	/// <summary>
	/// Creates a failed read result.
	/// </summary>
	public static AsfFileReadResult Failure (string error) => new (null, error);

	/// <inheritdoc/>
	public bool Equals (AsfFileReadResult other) => Equals (File, other.File) && Error == other.Error;

	/// <inheritdoc/>
	public override bool Equals (object? obj)
		=> obj is AsfFileReadResult other && Equals (other);

	/// <inheritdoc/>
	public override int GetHashCode () => HashCode.Combine (File, Error);

	/// <summary>
	/// Equality operator.
	/// </summary>
	public static bool operator == (AsfFileReadResult left, AsfFileReadResult right)
		=> left.Equals (right);

	/// <summary>
	/// Inequality operator.
	/// </summary>
	public static bool operator != (AsfFileReadResult left, AsfFileReadResult right)
		=> !left.Equals (right);
}
