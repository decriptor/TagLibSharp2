// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Core;

namespace TagLibSharp2.Asf;

/// <summary>
/// Copies an ASF header object without its <c>WM/Picture</c> values. The header is walked with the rules of
/// <see cref="AsfFile.Read(ReadOnlySpan{byte})"/>: <see cref="AsfFile.MoreObjects"/> and
/// <see cref="AsfFile.ObjectContentSize"/> for its children, <see cref="AsfExtendedContentDescription.DescriptorError"/>
/// for descriptors and <see cref="AsfMetadataRecord.TryMeasure"/> for records. An object that a full read would fail
/// to parse is written so that it fails the same way, and every object ends at its declared size, so the copy parses
/// to the full read's tag without the pictures.
/// </summary>
internal static class AsfPictureSkip
{
	const int HeaderFixedSize = 30;
	const int ObjectHeaderSize = 24;
	const int ExtensionFixedSize = 22;

	// The buffer a header copy starts with; it grows as the walk keeps more.
	const int InitialCopyBytes = 4 * 1024;

	/// <summary>
	/// The header copy, or null when the header size is out of range or the stream does not hold the whole header:
	/// the full read of such a header fails before any picture is parsed, and the caller reads it that way. The
	/// copy is the first <c>Length</c> bytes of the returned buffer. The stream is left at the end of the header.
	/// </summary>
	public static MemoryStream? ReadHeader (Stream stream)
	{
		stream.Position = 0;
		var head = StreamBytes.ReadAtMost (stream, HeaderFixedSize);
		var headerSize = head.Length < HeaderFixedSize ? 0 : BinaryPrimitives.ReadUInt64LittleEndian (head.AsSpan (16));
		if (head.Length < HeaderFixedSize || headerSize < HeaderFixedSize || headerSize > int.MaxValue || headerSize > (ulong)stream.Length)
			return null;

		var length = (long)headerSize;
		var count = BinaryPrimitives.ReadUInt32LittleEndian (head.AsSpan (24));
		// The copy is never longer than the header, but the header size is the file's claim, and most of a header
		// with a picture is the picture: the buffer starts small and grows with what the walk keeps.
		var kept = new MemoryStream ((int)Math.Min (headerSize, InitialCopyBytes));
		kept.Write (head, 0, head.Length);
		var prefix = new byte[ObjectHeaderSize];
		for (uint i = 0; AsfFile.MoreObjects (i, count, stream.Position, length); i++) {
			var objectStart = stream.Position;
			StreamBytes.Read (stream, prefix, 0, ObjectHeaderSize);
			var contentSize = AsfFile.ObjectContentSize (prefix, length - objectStart - ObjectHeaderSize, out var guid);
			if (contentSize < 0)
				break;

			var objectEnd = objectStart + ObjectHeaderSize + contentSize;
			if (guid == AsfGuids.ExtendedContentDescriptionObject)
				WriteDescriptors (stream, kept, prefix, contentSize);
			else if (guid == AsfGuids.HeaderExtensionObject)
				WriteExtension (stream, kept, prefix, contentSize);
			else
				CopyObject (stream, kept, prefix, contentSize);
			stream.Position = objectEnd;
		}

		stream.Position = length;
		Patch64 (kept, 16, (ulong)kept.Length);
		return kept;
	}

	// The descriptors of an Extended Content Description Object, WM/Picture ones left out. A descriptor that does not
	// fit fails the full parse of the whole object, so the copy is then the count alone, which fails it too.
	static void WriteDescriptors (Stream stream, MemoryStream kept, byte[] prefix, int contentSize)
	{
		var start = stream.Position;
		var origin = kept.Length;
		if (contentSize < 2) {
			CopyObject (stream, kept, prefix, contentSize);
			return;
		}

		var countBytes = StreamBytes.ReadAtMost (stream, 2);
		var count = BinaryPrimitives.ReadUInt16LittleEndian (countBytes);
		kept.Write (prefix, 0, ObjectHeaderSize);
		kept.Write (countBytes, 0, 2);
		var end = start + contentSize;
		ushort keptCount = 0;
		// The name length, name, type and value length of one descriptor: at most 6 + 65535 bytes, grown as names need.
		var head = new byte[256];
		for (var i = 0; i < count; i++) {
			var at = stream.Position;
			var room = end - at;
			var read = StreamBytes.Read (stream, head, 0, (int)Math.Min (2, Math.Max (0, room)));
			var nameLength = read == 2 ? BinaryPrimitives.ReadUInt16LittleEndian (head) : 0;
			var withName = (int)Math.Min (Math.Max (0, room), 6 + nameLength);
			if (withName > head.Length)
				head = new byte[withName];
			stream.Position = at;
			StreamBytes.Read (stream, head, 0, withName);
			if (AsfExtendedContentDescription.DescriptorError (head.AsSpan (0, withName), room, i, out _, out var valueLength) is not null) {
				kept.SetLength (origin);
				kept.Write (prefix, 0, ObjectHeaderSize);
				kept.Write (countBytes, 0, 2);
				Patch64 (kept, origin + 16, ObjectHeaderSize + 2);
				return;
			}

			var name = AsfExtendedContentDescription.ReadUtf16String (head.AsSpan (2, nameLength));
			if (AsfPicture.IsPictureName (name)) {
				PictureSkip.Discard (stream, valueLength);
				continue;
			}

			kept.Write (head, 0, 6 + nameLength);
			CopyBytes (stream, kept, valueLength);
			keptCount++;
		}

		Patch64 (kept, origin + 16, (ulong)(kept.Length - origin));
		Patch16 (kept, origin + ObjectHeaderSize, keptCount);
	}

	// The Metadata and Metadata Library objects of a Header Extension Object, with WM/Picture records left out.
	// A child that does not fit, and everything after it, is copied as it is: the full walk stops there too.
	static void WriteExtension (Stream stream, MemoryStream kept, byte[] prefix, int contentSize)
	{
		var start = stream.Position;
		if (contentSize < ExtensionFixedSize) {
			CopyObject (stream, kept, prefix, contentSize);
			return;
		}

		var origin = kept.Length;
		kept.Write (prefix, 0, ObjectHeaderSize);
		var fixedBytes = StreamBytes.ReadAtMost (stream, ExtensionFixedSize);
		kept.Write (fixedBytes, 0, ExtensionFixedSize);
		var dataSize = BinaryPrimitives.ReadUInt32LittleEndian (fixedBytes.AsSpan (18));
		var dataEnd = start + ExtensionFixedSize + Math.Min (dataSize, (uint)(contentSize - ExtensionFixedSize));
		var childrenAt = kept.Length;
		var childPrefix = new byte[ObjectHeaderSize];
		while (dataEnd - stream.Position >= ObjectHeaderSize) {
			var childStart = stream.Position;
			StreamBytes.Read (stream, childPrefix, 0, ObjectHeaderSize);
			var guid = AsfGuid.Parse (childPrefix);
			var size = BinaryPrimitives.ReadUInt64LittleEndian (childPrefix.AsSpan (16));
			if (!guid.IsSuccess || size < ObjectHeaderSize || size > (ulong)(dataEnd - childStart)) {
				stream.Position = childStart;
				break;
			}

			var childContent = (int)size - ObjectHeaderSize;
			if (guid.Value == AsfGuids.MetadataObject || guid.Value == AsfGuids.MetadataLibraryObject)
				WriteRecords (stream, kept, childPrefix, childContent);
			else
				CopyObject (stream, kept, childPrefix, childContent);
			stream.Position = childStart + (long)size;
		}

		if (stream.Position < dataEnd)
			CopyBytes (stream, kept, (int)(dataEnd - stream.Position));
		Patch32 (kept, origin + ObjectHeaderSize + 18, (uint)(kept.Length - childrenAt));
		Patch64 (kept, origin + 16, (ulong)(kept.Length - origin));
	}

	// Records of a Metadata or Metadata Library Object, WM/Picture ones with their data left out. A record that does
	// not fit makes the full parse of the object fail, so the copy is then the count alone, which fails it too.
	static void WriteRecords (Stream stream, MemoryStream kept, byte[] prefix, int contentSize)
	{
		var start = stream.Position;
		if (contentSize < 2) {
			CopyObject (stream, kept, prefix, contentSize);
			return;
		}

		var origin = kept.Length;
		var countBytes = StreamBytes.ReadAtMost (stream, 2);
		var count = BinaryPrimitives.ReadUInt16LittleEndian (countBytes);
		kept.Write (prefix, 0, ObjectHeaderSize);
		kept.Write (countBytes, 0, 2);
		var end = start + contentSize;
		var header = new byte[AsfMetadataRecord.RecordHeaderSize];
		for (var i = 0; i < count; i++) {
			var room = end - stream.Position;
			var read = StreamBytes.Read (stream, header, 0, (int)Math.Min (header.Length, room));
			if (!AsfMetadataRecord.TryMeasure (header.AsSpan (0, read), room, out var nameLength, out var dataLength)) {
				kept.SetLength (origin + ObjectHeaderSize + 2);
				break;
			}

			var name = StreamBytes.ReadAtMost (stream, nameLength);
			var picture = AsfPicture.IsPictureName (AsfMetadataRecord.DecodeName (name));
			if (picture) {
				// The record stays with no data, so AsfTag.RemoveRecordPictures finds it and rebuilds the object on render.
				BinaryPrimitives.WriteUInt32LittleEndian (header.AsSpan (8), 0);
			}

			kept.Write (header, 0, header.Length);
			kept.Write (name, 0, name.Length);
			if (picture)
				PictureSkip.Discard (stream, dataLength);
			else
				CopyBytes (stream, kept, (int)dataLength);
		}

		Patch64 (kept, origin + 16, (ulong)(kept.Length - origin));
	}

	static void CopyObject (Stream stream, MemoryStream kept, byte[] prefix, int contentSize)
	{
		kept.Write (prefix, 0, ObjectHeaderSize);
		CopyBytes (stream, kept, contentSize);
	}

	static void CopyBytes (Stream stream, MemoryStream kept, int count)
	{
		var buffer = System.Buffers.ArrayPool<byte>.Shared.Rent (Math.Min (Math.Max (count, 1), 8192));
		try {
			while (count > 0) {
				var read = StreamBytes.Read (stream, buffer, 0, Math.Min (buffer.Length, count));
				if (read <= 0)
					break;
				kept.Write (buffer, 0, read);
				count -= read;
			}
		} finally {
			System.Buffers.ArrayPool<byte>.Shared.Return (buffer);
		}
	}

	static void Patch64 (MemoryStream kept, long at, ulong value) =>
		BinaryPrimitives.WriteUInt64LittleEndian (kept.GetBuffer ().AsSpan ((int)at, 8), value);

	static void Patch32 (MemoryStream kept, long at, uint value) =>
		BinaryPrimitives.WriteUInt32LittleEndian (kept.GetBuffer ().AsSpan ((int)at, 4), value);

	static void Patch16 (MemoryStream kept, long at, ushort value) =>
		BinaryPrimitives.WriteUInt16LittleEndian (kept.GetBuffer ().AsSpan ((int)at, 2), value);
}
