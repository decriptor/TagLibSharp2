// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

namespace TagLibSharp2.Core;

/// <summary>
/// The one rule the RIFF (#192) and IFF (#197) chunk walks keep a chunk by, in memory and from a stream alike: a form
/// ends at its declared size, or at the end of the data when that size is the 0xFFFFFFFF a streamed writer leaves or
/// runs past the data; a chunk holds its bytes present, up to its declared size and never past the form's end. A size
/// past them (a cut-off file, a placeholder) keeps the bytes present, and bytes after the form are not the chunk's.
/// </summary>
internal static class ChunkExtent
{
	/// <summary>Where a form whose 8-byte header declares <paramref name="declared"/> ends in <paramref name="length"/> bytes.</summary>
	public static long FormEnd (uint declared, long length) =>
		declared == uint.MaxValue ? length : Math.Min (length, 8L + declared);

	/// <summary>The bytes a chunk that starts at <paramref name="dataStart"/> and declares <paramref name="size"/> keeps.</summary>
	public static long PresentBytes (uint size, long dataStart, long formEnd) =>
		Math.Max (0, Math.Min (size, formEnd - dataStart));
}
