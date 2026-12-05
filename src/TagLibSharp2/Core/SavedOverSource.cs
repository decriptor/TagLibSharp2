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
	/// The file a save treats as the object's source (#280): <paramref name="sourcePath"/> for an object read from a
	/// path; for an object read from a stream or from data, which has none, the path the save writes when the file there
	/// holds <paramref name="described"/> now, before the save writes it, or null. <paramref name="described"/> is the
	/// file the object describes: the original data a span save is given, or the bytes the object holds. A save over
	/// that file leaves the object describing what it wrote, as a save over its source does after a path read; a save
	/// to any other file leaves the object as it was. Call it before the save writes. A file that is missing, of
	/// another length or that cannot be read holds nothing.
	/// </summary>
	public static string? SourceFor (string? sourcePath, string path, IFileSystem? fileSystem, ReadOnlySpan<byte> described) =>
		sourcePath ?? (FileHolds (path, fileSystem, described) ? path : null);

	/// <summary>
	/// <see cref="SourceFor(string?, string, IFileSystem?, ReadOnlySpan{byte})"/> for an object that holds no copy of
	/// the file it describes, only what identifies it: its length and its non-sample bytes, or its SHA-256 when no sample
	/// chunk is found (<see cref="SourcelessFile"/>).
	/// </summary>
	public static string? SourceFor (string? sourcePath, string path, IFileSystem? fileSystem, SourcelessFile? described) =>
		sourcePath ?? (described is not null && described.IsAt (path, fileSystem) ? path : null);

	/// <summary>
	/// Whether a save to <paramref name="path"/> wrote over the file the object describes: for an object read from a path,
	/// <see cref="HoldsFile"/> of its source; for an object read with no source (<paramref name="sourcePath"/> null),
	/// whether <see cref="SourceFor(string?, string, IFileSystem?, ReadOnlySpan{byte})"/> found that file at the path before
	/// the save (<paramref name="source"/>).
	/// </summary>
	public static bool WroteOver (string? sourcePath, IFileSystem? sourceFileSystem, string? source, string path, IFileSystem? fileSystem) =>
		sourcePath is null ? source is not null : HoldsFile (sourcePath, sourceFileSystem, path, fileSystem);

	/// <summary>Whether the file at <paramref name="path"/> is exactly <paramref name="bytes"/>: as long, byte for byte.</summary>
	public static bool FileHolds (string path, IFileSystem? fileSystem, ReadOnlySpan<byte> bytes)
	{
		byte[]? chunk = null;
		try {
			var files = fileSystem ?? DefaultFileSystem.Instance;
			if (!files.FileExists (path))
				return false;
			using var stream = files.OpenRead (path);
			if (stream.Length != bytes.Length)
				return false;

			chunk = StreamCopy.Rent ();
			var done = 0;
			while (done < bytes.Length) {
				var read = stream.Read (chunk, 0, Math.Min (chunk.Length, bytes.Length - done));
				if (read <= 0 || !chunk.AsSpan (0, read).SequenceEqual (bytes.Slice (done, read)))
					return false;
				done += read;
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
	/// Whether the file at <paramref name="sourcePath"/> now holds exactly what the save wrote to <paramref name="path"/>:
	/// as long, byte for byte. That is true after a save over the source under any spelling of its path, and false after
	/// a save elsewhere, which leaves the source as it was, unless the source already held those bytes, when a fresh read
	/// of either file is the same. A carrier asks it before it drops a tag a save emptied and did not write: after a save
	/// elsewhere the object still describes its source, which holds that tag (contract suite round 3). A source or a
	/// written file that cannot be read answers false. Both files are read in chunks, the two ends first, and only when the
	/// save could have gone to an alias of the source: a save to the same full path on the same file system wrote over the source, and
	/// answers true without a read (review 3). Another process that rewrites the source between the save and the compare
	/// gets whatever answer its bytes give; a wrong false only keeps the object's earlier bookkeeping, as a save elsewhere
	/// does.
	/// </summary>
	public static bool HoldsFile (string? sourcePath, IFileSystem? sourceFileSystem, string path, IFileSystem? fileSystem)
	{
		if (sourcePath is null)
			return false;
		if (SamePath (sourcePath, sourceFileSystem, path, fileSystem))
			return true;

		byte[]? left = null;
		byte[]? right = null;
		try {
			using var source = (sourceFileSystem ?? DefaultFileSystem.Instance).OpenRead (sourcePath);
			using var written = (fileSystem ?? DefaultFileSystem.Instance).OpenRead (path);
			if (source.Length != written.Length)
				return false;

			left = StreamCopy.Rent ();
			right = StreamCopy.Rent ();
			var length = source.Length;
			var chunk = Math.Min (left.Length, right.Length);
			// A save writes its tags at the start of a file or at its end, so a file it wrote elsewhere differs from the
			// source at one end or the other: the last chunk is compared right after the first, and the middle last.
			if (length <= 2L * chunk || !source.CanSeek || !written.CanSeek)
				return SameRange (source, written, 0, length, left, right);
			return SameRange (source, written, 0, chunk, left, right)
				&& SameRange (source, written, length - chunk, chunk, left, right)
				&& SameRange (source, written, chunk, length - 2L * chunk, left, right);
		} catch (Exception ex) when (IsReadBackFailure (ex)) {
			return false;
		} finally {
			if (left is not null)
				StreamCopy.Return (left);
			if (right is not null)
				StreamCopy.Return (right);
		}
	}

	// The same full path, compared ordinally, on the same file system instance. A path that differs only by case, a link
	// or another spelling the full path does not settle falls through to the compare.
	static bool SamePath (string sourcePath, IFileSystem? sourceFileSystem, string path, IFileSystem? fileSystem)
	{
		if (!ReferenceEquals (sourceFileSystem ?? DefaultFileSystem.Instance, fileSystem ?? DefaultFileSystem.Instance))
			return false;
		try {
			return string.Equals (Path.GetFullPath (sourcePath), Path.GetFullPath (path), StringComparison.Ordinal);
		} catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or System.Security.SecurityException) {
			return false;
		}
	}

	// Whether the two streams hold the same bytes from offset on for count bytes, read in chunks of the buffers' size.
	static bool SameRange (Stream source, Stream written, long offset, long count, byte[] left, byte[] right)
	{
		if (source.CanSeek && written.CanSeek) {
			source.Position = offset;
			written.Position = offset;
		}

		var remaining = count;
		while (remaining > 0) {
			var length = (int)Math.Min (Math.Min (left.Length, right.Length), remaining);
			if (!ReadAll (source, left, length) || !ReadAll (written, right, length)
				|| !left.AsSpan (0, length).SequenceEqual (right.AsSpan (0, length)))
				return false;
			remaining -= length;
		}

		return true;
	}

	static bool ReadAll (Stream stream, byte[] buffer, int count)
	{
		var done = 0;
		while (done < count) {
			var read = stream.Read (buffer, done, count - done);
			if (read <= 0)
				return false;
			done += read;
		}

		return true;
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
