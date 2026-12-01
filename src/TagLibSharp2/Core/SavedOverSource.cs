// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

namespace TagLibSharp2.Core;

/// <summary>Bytes a save wrote, and the offset in the file it wrote them at.</summary>
internal readonly struct WrittenBytes (long offset, ReadOnlyMemory<byte> bytes)
{
	/// <summary>The offset of the first byte in the file.</summary>
	public long Offset { get; } = offset;

	/// <summary>The bytes.</summary>
	public ReadOnlyMemory<byte> Bytes { get; } = bytes;
}

/// <summary>
/// Whether a save rewrote the file an object was read from (#179). A format that keeps the offsets of the file it read
/// (a tag size, a metadata size, a stream's extent) takes the offsets of the file it wrote when that file is now its
/// source, so its next save reads the source at offsets that fit it. The source is read back after the save, so the
/// answer holds under any spelling of its path (case, ".", "..", a link).
/// </summary>
internal static class SavedOverSource
{
	/// <summary>
	/// Whether the file at <paramref name="sourcePath"/> is <paramref name="length"/> bytes long and holds each of
	/// <paramref name="parts"/> at its offset. A save elsewhere leaves the source as it was, and answers false unless
	/// the source already held those bytes at those offsets, which then give it the same layout. A source that cannot
	/// be read answers false.
	/// </summary>
	public static bool Holds (string? sourcePath, IFileSystem? fileSystem, long length, params WrittenBytes[] parts)
	{
		if (sourcePath is null)
			return false;

		byte[]? chunk = null;
		try {
			using var stream = (fileSystem ?? DefaultFileSystem.Instance).OpenRead (sourcePath);
			if (stream.Length != length)
				return false;

			chunk = StreamCopy.Rent ();
			foreach (var part in parts) {
				if (!Matches (stream, part, chunk))
					return false;
			}

			return true;
		} catch (Exception ex) when (IsReadBackFailure (ex)) {
			return false;
		} finally {
			if (chunk is not null)
				StreamCopy.Return (chunk);
		}
	}

	/// <summary>
	/// The failures a read-back after a save can meet. The save has committed by then, so none of them turns its
	/// success into a failure; the object keeps the offsets it had.
	/// </summary>
	public static bool IsReadBackFailure (Exception ex) =>
		ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException
			or OperationCanceledException or InvalidOperationException; // InvalidOperation covers ObjectDisposed

	static bool Matches (Stream stream, WrittenBytes part, byte[] chunk)
	{
		var expected = part.Bytes.Span;
		stream.Position = part.Offset;
		var done = 0;
		while (done < expected.Length) {
			var read = stream.Read (chunk, 0, Math.Min (chunk.Length, expected.Length - done));
			if (read <= 0 || !chunk.AsSpan (0, read).SequenceEqual (expected.Slice (done, read)))
				return false;
			done += read;
		}

		return true;
	}
}
