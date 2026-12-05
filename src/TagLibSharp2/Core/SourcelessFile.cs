// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Security.Cryptography;

namespace TagLibSharp2.Core;

/// <summary>
/// The file an object read from a stream or from data describes, when the object keeps no copy of it: its length and
/// SHA-256 (#280). A path save of such an object asks whether the file it writes over is this file
/// (<see cref="SavedOverSource.SourceFor(string?, string, IFileSystem?, SourcelessFile?)"/>); after a save over it, the
/// object describes the bytes it wrote, and this records them.
/// </summary>
internal sealed class SourcelessFile
{
	long _length;
	byte[] _hash;

	SourcelessFile (long length, byte[] hash)
	{
		_length = length;
		_hash = hash;
	}

	/// <summary>The file <paramref name="bytes"/> are.</summary>
	public static SourcelessFile Of (ReadOnlySpan<byte> bytes) => new (bytes.Length, Hash (bytes));

	/// <summary>Records <paramref name="bytes"/> as the file the object now describes.</summary>
	public void Describe (ReadOnlySpan<byte> bytes)
	{
		_length = bytes.Length;
		_hash = Hash (bytes);
	}

	/// <summary>Whether the file at <paramref name="path"/> is this file. A missing or unreadable file is not.</summary>
	public bool IsAt (string path, IFileSystem? fileSystem)
	{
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
