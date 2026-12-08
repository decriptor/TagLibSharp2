// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Core;

namespace TagLibSharp2.Tests.Kit.Contracts;

/// <summary>
/// The tag structures a file's bytes carry, found by their signatures and not through the library: what a
/// <see cref="Tag.Clear"/> and a save must not leave behind where the file had none.
/// </summary>
public static class TagSignatures
{
	// Matroska Tags and SimpleTag element IDs (RFC 9559 5.1.8 and 5.1.8.1.2), and the PNG signature (PNG 5.2).
	internal static readonly byte[] TagsId = [0x12, 0x54, 0xC3, 0x67];
	static readonly byte[] SimpleTagId = [0x67, 0xC8];
	static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47];
	static readonly byte[] AsfContentDescription = new Guid ("75B22633-668E-11CF-A6D9-00AA0062CE6C").ToByteArray ();
	internal static readonly byte[] AsfExtendedContentDescription = new Guid ("D2D0A440-E307-11D2-97F0-00A0C95EA850").ToByteArray ();

	/// <summary>The tag structures <paramref name="file"/> holds, by name.</summary>
	public static SortedSet<string> Of (byte[] file)
	{
		var found = new SortedSet<string> (StringComparer.Ordinal);
		var span = file.AsSpan ();
		if (Id3v2At (span) is not null)
			found.Add ("ID3v2");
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
		if (span.StartsWith (PngSignature)) {
			if (span.IndexOf ("tEXt"u8) >= 0)
				found.Add ("PNG tEXt");
			if (span.IndexOf ("iTXt"u8) >= 0)
				found.Add ("PNG iTXt");
			if (span.IndexOf ("zTXt"u8) >= 0)
				found.Add ("PNG zTXt");
		}
		return found;
	}

	// An ID3v2 header anywhere (at the start, or in a RIFF, AIFF, DSDIFF or DSF chunk): "ID3", a version in
	// [minVersion, 4], and a revision of 0 (ID3v2.4.0 structure 3.1).
	internal static int? Id3v2At (ReadOnlySpan<byte> span, int minVersion = 2)
	{
		for (var at = span.IndexOf ("ID3"u8); at >= 0 && at + 10 <= span.Length; at = Next (span, at, "ID3"u8)) {
			if (span[at + 3] >= minVersion && span[at + 3] <= 4 && span[at + 4] == 0)
				return at;
		}
		return null;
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

	// A PICTURE block (type 6) in a native FLAC file's metadata chain (FLAC format, METADATA_BLOCK_HEADER).
	// Ogg FLAC wraps packets in Ogg pages, so its metadata chain cannot be walked linearly from "fLaC".
	static bool FlacPicture (byte[] file)
	{
		var span = file.AsSpan ();
		if (span.StartsWith ("OggS"u8))
			return false;
		var at = span.IndexOf ("fLaC"u8);
		if (at < 0)
			return false;
		for (at += 4; at + 4 <= file.Length;) {
			var header = file[at];
			if ((header & 0x7F) == 6)
				return true;
			at += 4 + (int)(BinaryPrimitives.ReadUInt32BigEndian (span[at..]) & 0xFF_FFFF);
			if ((header & 0x80) != 0)
				break;
		}
		return false;
	}
}
