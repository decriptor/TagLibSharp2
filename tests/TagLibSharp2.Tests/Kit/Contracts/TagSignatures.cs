// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;

namespace TagLibSharp2.Tests.Kit.Contracts;

/// <summary>
/// The tag structures a file's bytes carry, found by their signatures and not through the library: what a
/// <see cref="Tag.Clear"/> and a save must not leave behind where the file had none.
/// </summary>
public static class TagSignatures
{
	// Matroska Tags and SimpleTag element IDs (RFC 9559 5.1.8 and 5.1.8.1.2), and the PNG signature (PNG 5.2).
	static readonly byte[] TagsId = [0x12, 0x54, 0xC3, 0x67];
	static readonly byte[] SimpleTagId = [0x67, 0xC8];
	static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47];
	static readonly byte[] AsfContentDescription = new Guid ("75B22633-668E-11CF-A6D9-00AA0062CE6C").ToByteArray ();
	static readonly byte[] AsfExtendedContentDescription = new Guid ("D2D0A440-E307-11D2-97F0-00A0C95EA850").ToByteArray ();

	/// <summary>The tag structures <paramref name="file"/> holds, by name.</summary>
	public static SortedSet<string> Of (byte[] file)
	{
		var found = new SortedSet<string> (StringComparer.Ordinal);
		var span = file.AsSpan ();
		// An ID3v2 header anywhere (at the start, or in a RIFF, AIFF, DSDIFF or DSF chunk): "ID3", a version of 2 to 4,
		// a revision of 0 (ID3v2.4.0 structure 3.1).
		for (var at = span.IndexOf ("ID3"u8); at >= 0 && at + 5 <= file.Length; at = Next (span, at, "ID3"u8)) {
			if (file[at + 3] is >= 2 and <= 4 && file[at + 4] == 0) {
				found.Add ("ID3v2");
				break;
			}
		}
		if (span.IndexOf ("APETAGEX"u8) >= 0)
			found.Add ("APEv2");
		if (file.Length >= 128 && span[^128..].StartsWith ("TAG"u8))
			found.Add ("ID3v1");
		if (span.IndexOf ("ilst"u8) >= 0)
			found.Add ("MP4 ilst");
		if (Contains (span, "LIST"u8, 8, "INFO"u8))
			found.Add ("RIFF INFO");
		if (FlacPicture (file))
			found.Add ("FLAC PICTURE");
		if (span.IndexOf (SimpleTagId) >= 0 && span.IndexOf (TagsId) >= 0)
			found.Add ("Matroska SimpleTag");
		if (span.IndexOf (AsfContentDescription) >= 0)
			found.Add ("ASF Content Description");
		if (span.IndexOf (AsfExtendedContentDescription) >= 0)
			found.Add ("ASF Extended Content Description");
		foreach (var text in new[] { "tEXt", "iTXt", "zTXt" }) {
			if (span.StartsWith (PngSignature) && span.IndexOf (System.Text.Encoding.ASCII.GetBytes (text)) >= 0)
				found.Add ("PNG " + text);
		}
		return found;
	}

	static int Next (ReadOnlySpan<byte> span, int at, ReadOnlySpan<byte> what)
	{
		var next = span[(at + 1)..].IndexOf (what);
		return next < 0 ? -1 : at + 1 + next;
	}

	// first, then any bytes for gap, then second.
	static bool Contains (ReadOnlySpan<byte> span, ReadOnlySpan<byte> first, int gap, ReadOnlySpan<byte> second)
	{
		for (var at = span.IndexOf (first); at >= 0; at = Next (span, at, first)) {
			if (at + gap + second.Length <= span.Length && span.Slice (at + gap, second.Length).SequenceEqual (second))
				return true;
		}
		return false;
	}

	// A PICTURE block (type 6) in a FLAC file's metadata chain (FLAC format, METADATA_BLOCK_HEADER).
	static bool FlacPicture (byte[] file)
	{
		var at = file.AsSpan ().IndexOf ("fLaC"u8);
		if (at < 0)
			return false;
		for (at += 4; at + 4 <= file.Length;) {
			var header = file[at];
			if ((header & 0x7F) == 6)
				return true;
			at += 4 + (int)(BinaryPrimitives.ReadUInt32BigEndian (file.AsSpan (at)) & 0xFF_FFFF);
			if ((header & 0x80) != 0)
				break;
		}
		return false;
	}
}
