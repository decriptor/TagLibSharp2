// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Text;

using TagLibSharp2.Asf;
using TagLibSharp2.Core;

namespace TagLibSharp2.Tests.Asf;

/// <summary>
/// Utility class for programmatically building ASF/WMA test files.
/// </summary>
public static class AsfTestBuilder
{
	/// <summary>
	/// Creates a minimal valid WMA file with optional metadata.
	/// </summary>
	public static byte[] CreateMinimalWma (
		string? title = null,
		string? artist = null,
		uint durationMs = 1000,
		uint bitrate = 128000,
		uint sampleRate = 44100,
		ushort channels = 2,
		ushort bitsPerSample = 16,
		bool headerExtension = false)
	{
		// Build header child objects
		var fileProps = CreateFilePropertiesObject (durationMs, bitrate);
		var streamProps = CreateAudioStreamPropertiesObject (sampleRate, channels, bitsPerSample);

		var children = new List<byte[]> { fileProps, streamProps };

		// ASF spec rev. 01.20.03 §3.4: the Header Extension Object is mandatory, exactly one.
		// ffmpeg 9.1 (`ffmpeg -f lavfi -i sine=duration=1 -c:a wmav2 out.wma`) writes an empty 46-byte one:
		// GUID, size 46, Reserved Field 1, Reserved Field 2 = 6, Header Extension Data Size 0.
		if (headerExtension)
			children.Add (CreateEmptyHeaderExtension ());

		if (title is not null || artist is not null)
			children.Add (CreateContentDescriptionObject (title, artist));

		// Build header
		var header = CreateHeaderObject ([.. children]);

		// Build minimal data object (just header, no packets)
		var data = CreateDataObject (0);

		return WithFileSize ([.. header, .. data]);
	}

	/// <summary>
	/// <paramref name="file"/> with its File Properties Object's File Size set to the file's length (ASF specification,
	/// section 3.2: the size of the entire file, in bytes).
	/// </summary>
	public static byte[] WithFileSize (byte[] file)
	{
		// Header Object: GUID (16), size (8), object count (4), two reserved bytes, then the objects.
		var headerEnd = (int)BinaryPrimitives.ReadUInt64LittleEndian (file.AsSpan (16));
		var guid = new byte[16];
		WriteGuid (guid, AsfGuids.FilePropertiesObject);
		for (var at = 30; at + 24 <= headerEnd;) {
			var size = (int)BinaryPrimitives.ReadUInt64LittleEndian (file.AsSpan (at + 16));
			if (file.AsSpan (at, 16).SequenceEqual (guid)) {
				// The File Size follows the object header (24) and the File ID (16).
				BinaryPrimitives.WriteUInt64LittleEndian (file.AsSpan (at + 40), (ulong)file.Length);
				break;
			}
			at += size;
		}

		return file;
	}

	/// <summary>
	/// An empty Header Extension Object, 46 bytes, as ffmpeg 9.1 writes it (ASF spec rev. 01.20.03 §3.4).
	/// </summary>
	public static byte[] CreateEmptyHeaderExtension ()
	{
		var result = new byte[46];
		WriteGuid (result.AsSpan (0), AsfGuids.HeaderExtensionObject);
		BinaryPrimitives.WriteUInt64LittleEndian (result.AsSpan (16), 46);
		// Reserved Field 1, the GUID ffmpeg wrote (11 D2 D3 AB BA A9 CF 11 8E E6 00 C0 0C 20 53 65).
		new byte[] { 0x11, 0xD2, 0xD3, 0xAB, 0xBA, 0xA9, 0xCF, 0x11, 0x8E, 0xE6, 0x00, 0xC0, 0x0C, 0x20, 0x53, 0x65 }
			.CopyTo (result, 24);
		BinaryPrimitives.WriteUInt16LittleEndian (result.AsSpan (40), 6);
		return result;
	}

	/// <summary>
	/// Creates an ASF Header Object containing the specified child objects.
	/// </summary>
	public static byte[] CreateHeaderObject (params byte[][] childObjects)
	{
		// Calculate content size: 6 bytes (object count + reserved) + all children
		var contentSize = 6;
		foreach (var child in childObjects)
			contentSize += child.Length;

		var totalSize = 24 + contentSize; // GUID(16) + Size(8) + content
		var result = new byte[totalSize];
		var offset = 0;

		// Write Header Object GUID
		WriteGuid (result.AsSpan (offset), AsfGuids.HeaderObject);
		offset += 16;

		// Write size
		BinaryPrimitives.WriteUInt64LittleEndian (result.AsSpan (offset), (ulong)totalSize);
		offset += 8;

		// Write number of header objects
		BinaryPrimitives.WriteUInt32LittleEndian (result.AsSpan (offset), (uint)childObjects.Length);
		offset += 4;

		// Write reserved bytes (0x01, 0x02)
		result[offset++] = 0x01;
		result[offset++] = 0x02;

		// Write child objects
		foreach (var child in childObjects) {
			Array.Copy (child, 0, result, offset, child.Length);
			offset += child.Length;
		}

		return result;
	}

	/// <summary>
	/// Creates a File Properties Object whose File ID is the Header Object GUID, with a play and send duration of
	/// <paramref name="durationMs"/> milliseconds and no preroll (ASF specification, section 3.2).
	/// </summary>
	public static byte[] CreateFilePropertiesObject (uint durationMs, uint bitrate) =>
		FilePropertiesObject (AsfGuids.HeaderObject, 0, (ulong)durationMs * 10000, 0, bitrate);

	/// <summary>
	/// Creates a File Properties Object with a zero File ID, a play and send duration of
	/// <paramref name="playDuration"/> (100-nanosecond units), a preroll in milliseconds, a File Size and a Maximum
	/// Bitrate (ASF specification, section 3.2).
	/// </summary>
	public static byte[] CreateFilePropertiesObject (ulong playDuration, ulong prerollMs, uint bitrate, ulong fileSize) =>
		FilePropertiesObject (null, fileSize, playDuration, prerollMs, bitrate);

	/// <summary>
	/// Creates a File Properties Object whose File ID is the Header Object GUID, as <see cref="CreateDataObject"/>
	/// writes it, and whose Send Duration differs from its Play Duration (both in 100-nanosecond units), so a reader
	/// that takes the wrong one of the two shows (ASF specification, section 3.2).
	/// </summary>
	public static byte[] CreateFilePropertiesObject (ulong playDuration, ulong sendDuration, ulong prerollMs, uint bitrate, ulong fileSize) =>
		FilePropertiesObject (AsfGuids.HeaderObject, fileSize, playDuration, prerollMs, bitrate, sendDuration);

	static byte[] FilePropertiesObject (AsfGuid? fileId, ulong fileSize, ulong playDuration, ulong prerollMs, uint bitrate, ulong? sendDuration = null)
	{
		const int contentSize = 80; // Fixed size per spec
		var result = new byte[24 + contentSize];
		var offset = 0;

		WriteGuid (result.AsSpan (offset), AsfGuids.FilePropertiesObject);
		offset += 16;

		BinaryPrimitives.WriteUInt64LittleEndian (result.AsSpan (offset), (ulong)result.Length);
		offset += 8;

		// File ID
		if (fileId is { } id)
			WriteGuid (result.AsSpan (offset), id);
		offset += 16;

		// File size
		BinaryPrimitives.WriteUInt64LittleEndian (result.AsSpan (offset), fileSize);
		offset += 8;

		// Creation date (FILETIME) is left zero.
		offset += 8;

		// Data packets count
		BinaryPrimitives.WriteUInt64LittleEndian (result.AsSpan (offset), 1);
		offset += 8;

		// Play duration and send duration (100-nanosecond units)
		BinaryPrimitives.WriteUInt64LittleEndian (result.AsSpan (offset), playDuration);
		offset += 8;
		BinaryPrimitives.WriteUInt64LittleEndian (result.AsSpan (offset), sendDuration ?? playDuration);
		offset += 8;

		// Preroll (ms)
		BinaryPrimitives.WriteUInt64LittleEndian (result.AsSpan (offset), prerollMs);
		offset += 8;

		// Flags: seekable
		BinaryPrimitives.WriteUInt32LittleEndian (result.AsSpan (offset), 0x02);
		offset += 4;

		// Minimum and maximum data packet size are left zero.
		offset += 8;

		// Maximum bitrate
		BinaryPrimitives.WriteUInt32LittleEndian (result.AsSpan (offset), bitrate);

		return result;
	}

	/// <summary>
	/// Creates an Audio Stream Properties Object: a WAVEFORMATEX of <paramref name="codecId"/> in stream
	/// <paramref name="streamNumber"/> (ASF specification, section 3.3).
	/// </summary>
	public static byte[] CreateAudioStreamPropertiesObject (
		uint sampleRate = 44100,
		ushort channels = 2,
		ushort bitsPerSample = 16,
		ushort codecId = 0x0161,
		ushort streamNumber = 1)
	{
		// Type-specific data: WAVEFORMATEX (18 bytes min)
		const int waveFormatSize = 18;
		const int contentSize = 54 + waveFormatSize; // Fixed fields + WAVEFORMATEX
		var result = new byte[24 + contentSize];
		var offset = 0;

		// Write GUID
		WriteGuid (result.AsSpan (offset), AsfGuids.StreamPropertiesObject);
		offset += 16;

		// Write size
		BinaryPrimitives.WriteUInt64LittleEndian (result.AsSpan (offset), (ulong)result.Length);
		offset += 8;

		// Stream Type GUID (Audio)
		WriteGuid (result.AsSpan (offset), AsfGuids.AudioMediaType);
		offset += 16;

		// Error Correction Type GUID (No Error Correction)
		WriteGuid (result.AsSpan (offset), AsfGuids.NoErrorCorrection);
		offset += 16;

		// Time Offset
		BinaryPrimitives.WriteUInt64LittleEndian (result.AsSpan (offset), 0);
		offset += 8;

		// Type-Specific Data Length
		BinaryPrimitives.WriteUInt32LittleEndian (result.AsSpan (offset), waveFormatSize);
		offset += 4;

		// Error Correction Data Length
		BinaryPrimitives.WriteUInt32LittleEndian (result.AsSpan (offset), 0);
		offset += 4;

		// Flags (stream number)
		BinaryPrimitives.WriteUInt16LittleEndian (result.AsSpan (offset), streamNumber);
		offset += 2;

		// Reserved
		BinaryPrimitives.WriteUInt32LittleEndian (result.AsSpan (offset), 0);
		offset += 4;

		// WAVEFORMATEX structure
		// wFormatTag (WMA standard = 0x0161)
		BinaryPrimitives.WriteUInt16LittleEndian (result.AsSpan (offset), codecId);
		offset += 2;

		// nChannels
		BinaryPrimitives.WriteUInt16LittleEndian (result.AsSpan (offset), channels);
		offset += 2;

		// nSamplesPerSec
		BinaryPrimitives.WriteUInt32LittleEndian (result.AsSpan (offset), sampleRate);
		offset += 4;

		// nAvgBytesPerSec
		var bytesPerSec = sampleRate * channels * (uint)(bitsPerSample / 8);
		BinaryPrimitives.WriteUInt32LittleEndian (result.AsSpan (offset), bytesPerSec);
		offset += 4;

		// nBlockAlign
		var blockAlign = (ushort)(channels * bitsPerSample / 8);
		BinaryPrimitives.WriteUInt16LittleEndian (result.AsSpan (offset), blockAlign);
		offset += 2;

		// wBitsPerSample
		BinaryPrimitives.WriteUInt16LittleEndian (result.AsSpan (offset), bitsPerSample);
		offset += 2;

		// cbSize (extra bytes)
		BinaryPrimitives.WriteUInt16LittleEndian (result.AsSpan (offset), 0);

		return result;
	}

	/// <summary>
	/// Creates a Content Description Object with 5 fixed fields.
	/// </summary>
	public static byte[] CreateContentDescriptionObject (
		string? title = null,
		string? author = null,
		string? copyright = null,
		string? description = null,
		string? rating = null)
	{
		var titleBytes = CreateUtf16String (title ?? "");
		var authorBytes = CreateUtf16String (author ?? "");
		var copyrightBytes = CreateUtf16String (copyright ?? "");
		var descriptionBytes = CreateUtf16String (description ?? "");
		var ratingBytes = CreateUtf16String (rating ?? "");

		var contentSize = 10 + titleBytes.Length + authorBytes.Length +
			copyrightBytes.Length + descriptionBytes.Length + ratingBytes.Length;
		var result = new byte[24 + contentSize];
		var offset = 0;

		// Write GUID
		WriteGuid (result.AsSpan (offset), AsfGuids.ContentDescriptionObject);
		offset += 16;

		// Write size
		BinaryPrimitives.WriteUInt64LittleEndian (result.AsSpan (offset), (ulong)result.Length);
		offset += 8;

		// Write lengths
		BinaryPrimitives.WriteUInt16LittleEndian (result.AsSpan (offset), (ushort)titleBytes.Length);
		offset += 2;
		BinaryPrimitives.WriteUInt16LittleEndian (result.AsSpan (offset), (ushort)authorBytes.Length);
		offset += 2;
		BinaryPrimitives.WriteUInt16LittleEndian (result.AsSpan (offset), (ushort)copyrightBytes.Length);
		offset += 2;
		BinaryPrimitives.WriteUInt16LittleEndian (result.AsSpan (offset), (ushort)descriptionBytes.Length);
		offset += 2;
		BinaryPrimitives.WriteUInt16LittleEndian (result.AsSpan (offset), (ushort)ratingBytes.Length);
		offset += 2;

		// Write strings
		Array.Copy (titleBytes, 0, result, offset, titleBytes.Length);
		offset += titleBytes.Length;
		Array.Copy (authorBytes, 0, result, offset, authorBytes.Length);
		offset += authorBytes.Length;
		Array.Copy (copyrightBytes, 0, result, offset, copyrightBytes.Length);
		offset += copyrightBytes.Length;
		Array.Copy (descriptionBytes, 0, result, offset, descriptionBytes.Length);
		offset += descriptionBytes.Length;
		Array.Copy (ratingBytes, 0, result, offset, ratingBytes.Length);

		return result;
	}

	/// <summary>
	/// Creates an Extended Content Description Object with the specified descriptors.
	/// </summary>
	public static byte[] CreateExtendedContentDescriptionObject (params AsfDescriptor[] descriptors) =>
		CreateObject (AsfGuids.ExtendedContentDescriptionObject, CreateExtendedContentDescriptionData (descriptors));

	/// <summary>
	/// Creates the content of an Extended Content Description Object (ASF specification, section 3.11): the
	/// descriptor count WORD, then each descriptor as its name length, name, value type, value length and value.
	/// </summary>
	public static byte[] CreateExtendedContentDescriptionData (params AsfDescriptor[] descriptors)
	{
		using var data = new BinaryDataBuilder ();
		data.AddUInt16LE ((ushort)descriptors.Length);
		foreach (var descriptor in descriptors) {
			var name = descriptor.RenderName ().ToArray ();
			var value = descriptor.RenderValue ().ToArray ();
			data.AddUInt16LE ((ushort)name.Length);
			data.Add (name);
			data.AddUInt16LE ((ushort)descriptor.Type);
			data.AddUInt16LE ((ushort)value.Length);
			data.Add (value);
		}

		return data.ToArray ();
	}

	/// <summary>
	/// Creates one content descriptor from its fields, with no use of the library's descriptor type (ASF specification,
	/// section 3.11): the Descriptor Name Length WORD, <paramref name="name"/> in UTF-16LE with its terminator, the
	/// Descriptor Value Data Type WORD (0 Unicode string, 1 BYTE array, 2 BOOL, 3 DWORD, 4 QWORD, 5 WORD), the
	/// Descriptor Value Length WORD and <paramref name="value"/> as given. Refuses a name or a value longer than its
	/// 16-bit length field counts.
	/// </summary>
	public static byte[] CreateRawDescriptor (string name, ushort type, byte[] value)
	{
		var nameBytes = Encoding.Unicode.GetBytes (name + "\0");
		if (nameBytes.Length > ushort.MaxValue)
			throw new ArgumentOutOfRangeException (nameof (name), nameBytes.Length, "The Descriptor Name Length is a WORD.");
		if (value.Length > ushort.MaxValue)
			throw new ArgumentOutOfRangeException (nameof (value), value.Length, "The Descriptor Value Length is a WORD.");

		var descriptor = new byte[2 + nameBytes.Length + 2 + 2 + value.Length];
		BinaryPrimitives.WriteUInt16LittleEndian (descriptor, (ushort)nameBytes.Length);
		nameBytes.CopyTo (descriptor, 2);
		BinaryPrimitives.WriteUInt16LittleEndian (descriptor.AsSpan (2 + nameBytes.Length), type);
		BinaryPrimitives.WriteUInt16LittleEndian (descriptor.AsSpan (4 + nameBytes.Length), (ushort)value.Length);
		value.CopyTo (descriptor, 6 + nameBytes.Length);
		return descriptor;
	}

	/// <summary>
	/// Creates the content of an Extended Content Description Object from descriptors already encoded
	/// (<see cref="CreateRawDescriptor"/>): the Content Descriptors Count WORD, then the descriptors (ASF
	/// specification, section 3.11). Refuses more descriptors than the WORD counts.
	/// </summary>
	public static byte[] CreateRawExtendedContentDescriptionData (params byte[][] descriptors)
	{
		if (descriptors.Length > ushort.MaxValue)
			throw new ArgumentOutOfRangeException (nameof (descriptors), descriptors.Length, "The Content Descriptors Count is a WORD.");

		var data = new byte[2 + descriptors.Sum (d => d.Length)];
		BinaryPrimitives.WriteUInt16LittleEndian (data, (ushort)descriptors.Length);
		var offset = 2;
		foreach (var descriptor in descriptors) {
			descriptor.CopyTo (data, offset);
			offset += descriptor.Length;
		}

		return data;
	}

	/// <summary>
	/// Creates a minimal Data Object.
	/// </summary>
	public static byte[] CreateDataObject (ulong packetCount)
	{
		const int contentSize = 26; // Fixed content size (File ID + packet count + reserved)
		var result = new byte[24 + contentSize];
		var offset = 0;

		// Write GUID
		WriteGuid (result.AsSpan (offset), AsfGuids.DataObject);
		offset += 16;

		// Write size
		BinaryPrimitives.WriteUInt64LittleEndian (result.AsSpan (offset), (ulong)result.Length);
		offset += 8;

		// File ID
		WriteGuid (result.AsSpan (offset), AsfGuids.HeaderObject);
		offset += 16;

		// Total data packets
		BinaryPrimitives.WriteUInt64LittleEndian (result.AsSpan (offset), packetCount);
		offset += 8;

		// Reserved
		BinaryPrimitives.WriteUInt16LittleEndian (result.AsSpan (offset), 0x0101);

		return result;
	}

	/// <summary>
	/// Creates a minimal WMA file with extended content description metadata.
	/// </summary>
	public static byte[] CreateMinimalWmaWithExtended (
		string? album = null,
		string? genre = null,
		string? year = null,
		uint? track = null)
	{
		var descriptors = new List<AsfDescriptor> ();
		if (album is not null)
			descriptors.Add (AsfDescriptor.CreateString ("WM/AlbumTitle", album));
		if (genre is not null)
			descriptors.Add (AsfDescriptor.CreateString ("WM/Genre", genre));
		if (year is not null)
			descriptors.Add (AsfDescriptor.CreateString ("WM/Year", year));
		if (track.HasValue)
			descriptors.Add (AsfDescriptor.CreateDword ("WM/TrackNumber", track.Value));

		var fileProps = CreateFilePropertiesObject (1000, 128000);
		var streamProps = CreateAudioStreamPropertiesObject ();
		var extendedDesc = CreateExtendedContentDescriptionObject ([.. descriptors]);

		var header = CreateHeaderObject (fileProps, streamProps, extendedDesc);
		var data = CreateDataObject (0);

		return WithFileSize ([.. header, .. data]);
	}

	/// <summary>
	/// Creates a UTF-16LE encoded string with null terminator.
	/// </summary>
	public static byte[] CreateUtf16String (string value)
	{
		var bytes = Encoding.Unicode.GetBytes (value);
		var result = new byte[bytes.Length + 2]; // +2 for null terminator
		Array.Copy (bytes, result, bytes.Length);
		return result;
	}

	/// <summary>
	/// ASF_Reserved_1, the fixed Reserved Field 1 of the Header Extension Object (ASF specification, section 3.4).
	/// </summary>
	public static readonly byte[] HeaderExtensionReserved1 = Guid.Parse ("ABD3D211-A9BA-11CF-8EE6-00C00C205365").ToByteArray ();

	/// <summary>
	/// Creates one Metadata or Metadata Library record holding a UTF-16 string: first WORD, stream number, name
	/// length, type 0 (Unicode string), data length, name, data (ASF specification, sections 4.7 and 4.8).
	/// </summary>
	public static byte[] CreateMetadataRecord (string name, string value, ushort stream = 0, ushort first = 0) =>
		CreateRawMetadataRecord (name, 0, Encoding.Unicode.GetBytes (value + "\0"), stream, first);

	/// <summary>
	/// Creates one Metadata or Metadata Library record with an explicit data type and raw data.
	/// </summary>
	public static byte[] CreateRawMetadataRecord (string name, ushort type, byte[] data, ushort stream = 0, ushort first = 0)
	{
		var nameBytes = Encoding.Unicode.GetBytes (name + "\0");
		var record = new byte[12 + nameBytes.Length + data.Length];
		BinaryPrimitives.WriteUInt16LittleEndian (record, first);
		BinaryPrimitives.WriteUInt16LittleEndian (record.AsSpan (2), stream);
		BinaryPrimitives.WriteUInt16LittleEndian (record.AsSpan (4), (ushort)nameBytes.Length);
		BinaryPrimitives.WriteUInt16LittleEndian (record.AsSpan (6), type);
		BinaryPrimitives.WriteUInt32LittleEndian (record.AsSpan (8), (uint)data.Length);
		nameBytes.CopyTo (record, 12);
		data.CopyTo (record, 12 + nameBytes.Length);
		return record;
	}

	/// <summary>
	/// Creates an ASF object: the object GUID, a 64-bit size that includes the 24-byte header, then the content
	/// (ASF specification, section 3).
	/// </summary>
	public static byte[] CreateObject (AsfGuid objectId, byte[] content)
	{
		var result = new byte[24 + content.Length];
		objectId.Render ().Span.CopyTo (result);
		BinaryPrimitives.WriteUInt64LittleEndian (result.AsSpan (16), (ulong)result.Length);
		content.CopyTo (result, 24);
		return result;
	}

	/// <summary>
	/// Creates a Metadata or Metadata Library object: a record count WORD, then the records.
	/// </summary>
	public static byte[] CreateRecordsObject (AsfGuid objectId, params byte[][] records)
	{
		var body = new byte[2 + records.Sum (r => r.Length)];
		BinaryPrimitives.WriteUInt16LittleEndian (body, (ushort)records.Length);
		var offset = 2;
		foreach (var r in records) {
			r.CopyTo (body, offset);
			offset += r.Length;
		}
		return CreateObject (objectId, body);
	}

	/// <summary>Creates a Metadata Library Object (ASF specification, section 4.8).</summary>
	public static byte[] CreateMetadataLibraryObject (params byte[][] records) =>
		CreateRecordsObject (AsfGuids.MetadataLibraryObject, records);

	/// <summary>Creates a Metadata Object (ASF specification, section 4.7).</summary>
	public static byte[] CreateMetadataObject (params byte[][] records) =>
		CreateRecordsObject (AsfGuids.MetadataObject, records);

	/// <summary>
	/// Creates a Header Extension Object around <paramref name="children"/>: Reserved Field 1, Reserved Field 2 (6),
	/// the data size, then the child objects (ASF specification, section 3.4).
	/// </summary>
	public static byte[] CreateHeaderExtensionObject (params byte[][] children)
	{
		var data = children.SelectMany (c => c).ToArray ();
		var content = new byte[16 + 2 + 4 + data.Length];
		HeaderExtensionReserved1.CopyTo (content, 0);
		BinaryPrimitives.WriteUInt16LittleEndian (content.AsSpan (16), 6);
		BinaryPrimitives.WriteUInt32LittleEndian (content.AsSpan (18), (uint)data.Length);
		data.CopyTo (content, 22);
		return CreateObject (AsfGuids.HeaderExtensionObject, content);
	}

	/// <summary>
	/// Creates a DWORD attribute value: four little-endian bytes (ASF specification, section 3.7).
	/// </summary>
	public static byte[] CreateDwordValue (uint value)
	{
		var data = new byte[4];
		BinaryPrimitives.WriteUInt32LittleEndian (data, value);
		return data;
	}

	/// <summary>
	/// Creates a BOOL value as stored in the Metadata and Metadata Library Objects: a WORD (ASF specification,
	/// sections 4.7 and 4.8).
	/// </summary>
	public static byte[] CreateRecordBoolValue (bool value) => [value ? (byte)1 : (byte)0, 0];

	/// <summary>
	/// Creates a WMA file: a Header Object holding File Properties (1000 ms, 128000 bps), an Audio Stream
	/// Properties object, then <paramref name="headerObjects"/>, followed by an empty Data Object.
	/// </summary>
	public static byte[] CreateWmaFile (params byte[][] headerObjects) =>
		WithFileSize ([.. CreateHeaderObject ([CreateFilePropertiesObject (1000, 128000), CreateAudioStreamPropertiesObject (), .. headerObjects]), .. CreateDataObject (0)]);

	/// <summary>
	/// Writes an AsfGuid to a span.
	/// </summary>
	static void WriteGuid (Span<byte> destination, AsfGuid guid) =>
		guid.Render ().Span.CopyTo (destination);
}
