// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Runtime.InteropServices;

namespace TagLibSharp2.Core;

/// <summary>
/// The source bytes a render needs when a read left the sound on disk (#176). Render returns one buffer, so the
/// whole source is read; a save streams it instead.
/// </summary>
internal static class RenderSource
{
	/// <summary>The bytes of the file at <paramref name="sourcePath"/>, or an exception that says why there are none.</summary>
	/// <exception cref="InvalidOperationException">
	/// The file was read from a stream, or with <see cref="MediaReadOptions.SkipPictures"/> from memory, which reads
	/// the bytes as a stream read does; or its source cannot be read.
	/// </exception>
	public static byte[] Read (string? sourcePath, IFileSystem? fileSystem, string format)
	{
		if (sourcePath is not { Length: > 0 })
			throw new InvalidOperationException (
				$"Cannot render this {format} file: its sound stayed in the stream it was read from, and a render needs a source path to read it from. Read the file from a path, or with ReadFromData without SkipPictures.");

		var read = FileHelper.SafeReadAllBytes (sourcePath, fileSystem);
		if (!read.IsSuccess)
			throw new InvalidOperationException ($"Cannot render this {format} file: its sound is read from the source file, which could not be read ({read.Error}).");

		// The array the file system returned, not a copy of it: a DSD file is usually large (#176).
		var data = read.Data!.Value;
		return MemoryMarshal.TryGetArray (data, out var whole) && whole.Offset == 0 && whole.Count == whole.Array!.Length
			? whole.Array
			: data.ToArray ();
	}
}
