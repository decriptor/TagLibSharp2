// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Diagnostics.CodeAnalysis;

namespace TagLibSharp2.Id3.Id3v2;

/// <summary>
/// Text encoding types used in ID3v2 frames.
/// </summary>
/// <remarks>
/// A frame keeps the encoding it was given, and a tag writes it in one its version defines: an ID3v2.3 tag, and a
/// v2.2 tag, which is written as v2.3, writes a frame that asks for <see cref="Utf16BE"/> or <see cref="Utf8"/> in
/// <see cref="Latin1"/> when its text fits and in <see cref="Utf16WithBom"/> otherwise (https://id3.org/id3v2.3.0 §3.3).
/// A frame that asks for <see cref="Latin1"/> with text outside it is written in <see cref="Utf8"/> in v2.4 and in
/// <see cref="Utf16WithBom"/> in v2.3, never with that text replaced.
/// </remarks>
[SuppressMessage ("Design", "CA1028:Enum storage should be Int32", Justification = "Matches ID3v2 spec single-byte encoding field")]
public enum TextEncodingType : byte
{
	/// <summary>
	/// ISO-8859-1 (Latin-1) encoding. Null terminator is 1 byte.
	/// </summary>
	Latin1 = 0,

	/// <summary>
	/// UTF-16 with BOM. Null terminator is 2 bytes.
	/// </summary>
	Utf16WithBom = 1,

	/// <summary>
	/// UTF-16 Big Endian without BOM (ID3v2.4 only). Null terminator is 2 bytes.
	/// </summary>
	Utf16BE = 2,

	/// <summary>
	/// UTF-8 encoding (ID3v2.4 only). Null terminator is 1 byte.
	/// </summary>
	Utf8 = 3
}
