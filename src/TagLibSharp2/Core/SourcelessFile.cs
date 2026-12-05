// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Security.Cryptography;

namespace TagLibSharp2.Core;

/// <summary>
/// The file an object read from a stream or from data describes, when the object keeps no copy of it (#280). A path
/// save of such an object asks whether the file it writes over is this file
/// (<see cref="SavedOverSource.SourceFor(string?, string, IFileSystem?, SourcelessFile?)"/>); after a save over it, the
/// object describes the bytes it wrote, and this records them.
/// </summary>
/// <remarks>
/// What is kept is the file's length and every byte but its sample payload (a RIFF <c>data</c> or an AIFF <c>SSND</c>
/// chunk's): the headers and the tag chunks, which are what a save takes offsets from. Two files that differ only in
/// their samples have the same layout, so taking one for the other moves no offset; and the check reads only those
/// ranges of the target, not its samples, while a read pays for nothing but the copy of its non-sample bytes. A file
/// whose payload chunk is not found is kept as its length and SHA-256.
/// </remarks>
internal sealed class SourcelessFile
{
	readonly string _payloadChunk;
	readonly bool _bigEndian;
	long _length;
	WrittenBytes[]? _parts;
	byte[]? _hash;

	SourcelessFile (string payloadChunk, bool bigEndian)
	{
		_payloadChunk = payloadChunk;
		_bigEndian = bigEndian;
	}

	/// <summary>The RIFF (WAV) file <paramref name="bytes"/> are; its samples are the <c>data</c> chunk's payload.</summary>
	public static SourcelessFile OfRiff (ReadOnlySpan<byte> bytes) => Of (bytes, "data", bigEndian: false);

	/// <summary>The AIFF file <paramref name="bytes"/> are; its samples are the <c>SSND</c> chunk's payload.</summary>
	public static SourcelessFile OfAiff (ReadOnlySpan<byte> bytes) => Of (bytes, "SSND", bigEndian: true);

	static SourcelessFile Of (ReadOnlySpan<byte> bytes, string payloadChunk, bool bigEndian)
	{
		var file = new SourcelessFile (payloadChunk, bigEndian);
		file.Describe (bytes);
		return file;
	}

	/// <summary>Records <paramref name="bytes"/> as the file the object now describes.</summary>
	public void Describe (ReadOnlySpan<byte> bytes)
	{
		_length = bytes.Length;
		if (TryFindPayload (bytes, _payloadChunk, _bigEndian, out var start, out var end)) {
			_parts = [
				new WrittenBytes (0, bytes.Slice (0, start).ToArray ()),
				new WrittenBytes (end, bytes.Slice (end).ToArray ()),
			];
			_hash = null;
		} else {
			_parts = null;
			_hash = Hash (bytes);
		}
	}

	/// <summary>Whether the file at <paramref name="path"/> is this file. A missing or unreadable file is not.</summary>
	public bool IsAt (string path, IFileSystem? fileSystem)
	{
		if (_parts is not null)
			return SavedOverSource.Holds (path, fileSystem, _length, _parts);

		try {
			var files = fileSystem ?? DefaultFileSystem.Instance;
			if (!files.FileExists (path))
				return false;
			using var stream = files.OpenRead (path);
			if (stream.Length != _length)
				return false;
			using var sha = SHA256.Create ();
			return sha.ComputeHash (stream).AsSpan ().SequenceEqual (_hash);
		} catch (Exception ex) when (SavedOverSource.IsReadBackFailure (ex)) {
			return false;
		}
	}

	// The payload range of the first chunk named payloadChunk after the 12-byte RIFF or FORM header: chunks are an ID,
	// a 32-bit size (little-endian in RIFF, big-endian in AIFF) and the payload, padded to an even length.
	static bool TryFindPayload (ReadOnlySpan<byte> bytes, string payloadChunk, bool bigEndian, out int start, out int end)
	{
		start = end = 0;
		long at = 12;
		while (at + 8 <= bytes.Length) {
			var header = bytes.Slice ((int)at, 8);
			var size = bigEndian ? BinaryPrimitives.ReadUInt32BigEndian (header.Slice (4)) : BinaryPrimitives.ReadUInt32LittleEndian (header.Slice (4));
			var payload = at + 8;
			if (header[0] == (byte)payloadChunk[0] && header[1] == (byte)payloadChunk[1]
				&& header[2] == (byte)payloadChunk[2] && header[3] == (byte)payloadChunk[3]) {
				if (payload + size > bytes.Length)
					return false;
				start = (int)payload;
				end = (int)(payload + size);
				return true;
			}

			at = payload + size + (size & 1);
		}

		return false;
	}

	static byte[] Hash (ReadOnlySpan<byte> bytes)
	{
		// In pieces, so a large file is not copied whole.
		using var sha = SHA256.Create ();
		var chunk = StreamCopy.Rent ();
		try {
			for (var done = 0; done < bytes.Length;) {
				var count = Math.Min (chunk.Length, bytes.Length - done);
				bytes.Slice (done, count).CopyTo (chunk);
				sha.TransformBlock (chunk, 0, count, null, 0);
				done += count;
			}
			sha.TransformFinalBlock ([], 0, 0);
			return sha.Hash!;
		} finally {
			StreamCopy.Return (chunk);
		}
	}
}
