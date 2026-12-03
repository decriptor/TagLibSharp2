// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

namespace TagLibSharp2.Core;

/// <summary>
/// The layout a chunk save writes: the form header, each chunk it writes from memory, and each chunk it copies from
/// the source, with the offset the copied bytes land at. A save over the source moves the chunks it copies when a
/// chunk ahead of them changes size (an edited AIFF NAME, a WAV LIST INFO before the data), and the next save from the
/// same object has to copy them from where they now are. After a save, <see cref="Holds"/> reads the source back
/// (<see cref="SavedOverSource"/>): when it is this layout, the object takes <see cref="Copied"/> as the offsets of its
/// copied chunks, as a fresh read of the file would find them. A save elsewhere, or a source another program has
/// rewritten, keeps the offsets of the read.
/// </summary>
internal sealed class ChunkLayout
{
	readonly List<WrittenBytes> _parts = [];
	readonly List<(int Index, long Offset)> _copied = [];

	/// <summary>The bytes the layout covers so far, which is the offset of the next part.</summary>
	public long Length { get; private set; }

	/// <summary>The copied chunks: each one's index in the caller's list and the offset its bytes were written at.</summary>
	public IReadOnlyList<(int Index, long Offset)> Copied => _copied;

	/// <summary>Bytes written as they are: the form header, or a chunk rendered in memory.</summary>
	public void Written (ReadOnlyMemory<byte> bytes)
	{
		_parts.Add (new WrittenBytes (Length, bytes));
		Length += bytes.Length;
	}

	/// <summary>A chunk whose <paramref name="header"/> is written and whose bytes are copied from the source:
	/// <paramref name="size"/> bytes in all, header and pad included; caller's index <paramref name="index"/>.</summary>
	public void Copy (int index, ReadOnlyMemory<byte> header, long size)
	{
		_parts.Add (new WrittenBytes (Length, header));
		_copied.Add ((index, Length + header.Length));
		Length += size;
	}

	/// <summary>Bytes after the form, copied as they were; the layout checks only the length.</summary>
	public void Trail (long length) => Length += length;

	/// <summary>Whether the source is now this layout: as long, and holding every part written at its offset.</summary>
	public bool Holds (string? sourcePath, IFileSystem? fileSystem) =>
		SavedOverSource.Holds (sourcePath, fileSystem, Length, [.. _parts]);
}
