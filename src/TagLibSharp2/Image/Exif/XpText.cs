// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Text;
using TagLibSharp2.Image.Tiff;

namespace TagLibSharp2.Image.Exif;

/// <summary>
/// Reads a Windows XP text tag (IFD0 0x9C9B-0x9C9F: XPTitle, XPComment, XPAuthor, XPKeywords, XPSubject): a BYTE
/// array of UTF-16LE text, ended by a two-byte NUL, in either TIFF byte order. Windows and exiftool 13.55 write it
/// that way, with no byte order mark (measured); a leading U+FEFF is not part of the text.
/// </summary>
static class XpText
{
	/// <summary>The text of IFD0's <paramref name="tag"/> in a classic TIFF, or null when there is none.</summary>
	public static string? Read (ReadOnlySpan<byte> tiff, int tag)
	{
		if (!TiffReader.TryClassic (tiff, out var reader, out var ifd0) || !reader.TryTable (ifd0, out var count))
			return null;
		for (var n = 0; n < count; n++) {
			var entry = reader.Entry (ifd0, n);
			if (reader.Tag (entry) == tag)
				return reader.TryValueBytes (entry, out var value) ? Decode (value) : null;
		}

		return null;
	}

	// The text ends at the first NUL code unit.
	static string? Decode (ReadOnlySpan<byte> value)
	{
		var end = 0;
		while (end + 1 < value.Length && (value[end] | value[end + 1]) != 0)
			end += 2;
		var text = Encoding.Unicode.GetString (value.Slice (0, end).ToArray ()).TrimStart ('\uFEFF');
		return text.Length == 0 ? null : text;
	}
}
