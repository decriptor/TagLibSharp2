// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

namespace TagLibSharp2.Id3.Id3v2;

/// <summary>
/// A frame this library does not read, or one of an ID it reads that its branch rejected, kept as it was stored so
/// that a save writes it back (#207): its ID (the ID3v2.3 one for a v2.2 frame), its status and format flags (none in
/// v2.2), its body as stored (still compressed, encrypted or unsynchronised when its flags say so), and the major
/// version of the tag it was read from.
/// </summary>
internal sealed record UnreadFrame (string Id, byte Status, byte Format, byte[] Body, int Version)
{
	/// <summary>
	/// Whether a tag written as <paramref name="writtenVersion"/> can hold this frame: as stored when the versions
	/// match; and from a v2.2 tag written as v2.3, under its v2.3 ID, whose body is the v2.2 one (id3v2-00 §4,
	/// id3v2.3.0 §4) except LINK's, which names a 3-character frame in v2.2 and a 4-character one in v2.3, and a
	/// rejected PIC's, whose 3-character image format is a MIME type in APIC.
	/// </summary>
	public bool FitsVersion (int writtenVersion) =>
		Version == writtenVersion || (Version == 2 && writtenVersion == 3 && Id is not ("LINK" or "APIC"));
}

/// <summary>
/// The frames a CHAP or CTOC embedded when it was read, each as stored, and the title its TIT2 read as
/// (<see cref="Id3v2Tag.ReadEmbeddedFrames"/>).
/// </summary>
internal sealed record EmbeddedFrames (string? Title, IReadOnlyList<UnreadFrame> Frames);
