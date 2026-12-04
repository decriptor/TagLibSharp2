// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Text;

namespace TagLibSharp2.Id3.Id3v2;

/// <summary>
/// Shared decoding for ID3 text. A trailing terminator is not part of the string.
/// </summary>
internal static class Id3Text
{
	/// <summary>
	/// Drops trailing terminators. A lone UTF-16 byte is not a terminator unit:
	/// pairing it with the previous byte would consume the last character.
	/// </summary>
	internal static ReadOnlySpan<byte> TrimTrailingTerminator (ReadOnlySpan<byte> data, TextEncodingType encoding)
	{
		if (encoding is TextEncodingType.Utf16WithBom or TextEncodingType.Utf16BE) {
			var length = data.Length;
			if ((length & 1) != 0)
				length--;

			while (length >= 2 && data[length - 2] == 0 && data[length - 1] == 0)
				length -= 2;

			return data.Slice (0, length);
		}

		while (data.Length > 0 && data[data.Length - 1] == 0)
			data = data.Slice (0, data.Length - 1);
		return data;
	}

	/// <summary>
	/// Ends one comment or lyric at the first NUL. Text-frame values stay separated.
	/// </summary>
	internal static ReadOnlySpan<byte> CutAtFirstNul (ReadOnlySpan<byte> data, TextEncodingType encoding)
	{
		data = TrimTrailingTerminator (data, encoding);
		if (encoding is TextEncodingType.Utf16WithBom or TextEncodingType.Utf16BE) {
			var split = IndexOfUtf16Nul (data);
			return split < 0 ? data : data.Slice (0, split);
		}

		var index = data.IndexOf ((byte)0);
		return index < 0 ? data : data.Slice (0, index);
	}

	/// <summary>
	/// Decodes UTF-16 text. Each NUL-separated value may start with its own BOM.
	/// A value with no BOM uses the frame's first BOM, or little-endian when there is none.
	/// </summary>
	/// <remarks>The one UTF-16 decoder, <see cref="Frames.Utf16Text"/>, does the work.</remarks>
	internal static string DecodeUtf16BomText (ReadOnlySpan<byte> data) => Frames.Utf16Text.Decode (data);

	/// <summary>
	/// The encoding a frame asking for <paramref name="encoding"/> is written with in a tag of <paramref name="version"/>.
	/// ID3v2.4 defines all four encodings (https://id3.org/id3v2.4.0-structure §4). ID3v2.3 defines only $00 ISO-8859-1
	/// and $01 UTF-16 with a BOM (https://id3.org/id3v2.3.0 §3.3), so there a frame asking for UTF-16BE or UTF-8 is written
	/// in ISO-8859-1 when every one of its <paramref name="texts"/> fits, and in UTF-16 with a BOM otherwise. A frame
	/// never writes text its encoding cannot hold: one asking for ISO-8859-1 with text outside it is written in UTF-8 in
	/// v2.4 and in UTF-16 with a BOM in v2.3 (#262).
	/// </summary>
	internal static TextEncodingType WrittenEncoding (TextEncodingType encoding, Id3v2Version version, params string[] texts)
	{
		if (encoding == TextEncodingType.Latin1)
			return FitLatin1 (texts) ? encoding : version >= Id3v2Version.V24 ? TextEncodingType.Utf8 : TextEncodingType.Utf16WithBom;
		if (version >= Id3v2Version.V24 || encoding == TextEncodingType.Utf16WithBom)
			return encoding;
		return FitLatin1 (texts) ? TextEncodingType.Latin1 : TextEncodingType.Utf16WithBom;
	}

	/// <summary>
	/// The bytes of a URL frame's URL, which ID3v2 stores as ISO-8859-1 (https://id3.org/id3v2.4.0-frames §4.3): each
	/// character ISO-8859-1 holds as that byte, and each other character as its UTF-8 bytes percent-encoded, as an IRI
	/// maps to a URI (RFC 3987 §3.1), never as '?' (#266). A URL that fits is written as given.
	/// </summary>
	internal static byte[] EncodeUrl (string url)
	{
		if (FitLatin1 ([url]))
			return Core.Polyfills.Latin1.GetBytes (url);

		var bytes = new List<byte> (url.Length + 16);
		for (var i = 0; i < url.Length; i++) {
			var c = url[i];
			if (c <= '\u00FF') {
				bytes.Add ((byte)c);
				continue;
			}

			// A surrogate pair is one character; a lone surrogate is encoded as U+FFFD, as UTF-8 cannot hold it.
			var length = char.IsHighSurrogate (c) && i + 1 < url.Length && char.IsLowSurrogate (url[i + 1]) ? 2 : 1;
			foreach (var b in Encoding.UTF8.GetBytes (url.Substring (i, length))) {
				bytes.Add ((byte)'%');
				bytes.Add ((byte)HexDigits[b >> 4]);
				bytes.Add ((byte)HexDigits[b & 0x0F]);
			}
			i += length - 1;
		}

		return [.. bytes];
	}

	const string HexDigits = "0123456789ABCDEF";

	/// <summary>True when ISO-8859-1 holds every character of every one of <paramref name="texts"/>.</summary>
	static bool FitLatin1 (string[] texts)
	{
		foreach (var text in texts) {
			foreach (var c in text) {
				if (c > '\u00FF')
					return false;
			}
		}

		return true;
	}

	static int IndexOfUtf16Nul (ReadOnlySpan<byte> data)
	{
		for (var i = 0; i + 1 < data.Length; i += 2) {
			if (data[i] == 0 && data[i + 1] == 0)
				return i;
		}

		return -1;
	}
}
