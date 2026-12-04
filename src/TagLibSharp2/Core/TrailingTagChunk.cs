// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Id3.Id3v2;

namespace TagLibSharp2.Core;

/// <summary>
/// A tag chunk a tagger appended after a RIFF or IFF form without growing the form's size: the bytes right after the
/// form are one whole chunk whose identifier is the one the format reads its ID3 tag from, in either case (a WAV's
/// "id3 " or "ID3 "), and whose body is an ID3v2 tag (version 2.2, 2.3 or 2.4) that holds at least one field. exiftool
/// reads such a chunk in either format, and ffprobe in a WAV file. Every read takes it as the file's tag chunk when the
/// form holds none, so a save writes the tag in the form and the stale copy after it is gone. More such chunks right
/// after it, or right after a form that holds its own tag, are superseded
/// (<see cref="Superseded(ReadOnlySpan{byte}, bool, string[])"/>): a save that rewrites the form's tag drops them, so
/// ffprobe shows no old title beside the new one, and a save that leaves the tag as read carries them as they were.
/// Every other byte after the form is the form's trail (<see cref="FormTrail"/>), carried as it was: a chunk cut short
/// or declaring more than the file holds, a tag that reads no field (only its header is a tag's), and bytes before such
/// a chunk. An ID3v2.2 tag, such as taglib-samples' sample.aif holds, is read whole and written in the form as ID3v2.3
/// (#187).
/// </summary>
internal static class TrailingTagChunk
{
	/// <summary>
	/// The tag chunk at the start of <paramref name="trail"/>, the bytes after the form: its body and the bytes it takes
	/// (header, body and the pad byte of an odd body when it is there).
	/// </summary>
	public static bool TryRead (ReadOnlySpan<byte> trail, bool bigEndian, string[] tagIds, out TrailingTag tag)
	{
		tag = default;
		if (!TryHeader (trail, bigEndian, tagIds, out var size) || 8 + size > trail.Length)
			return false;

		var candidate = trail.Slice (8, (int)size);
		if (!IsTag (candidate, droppedPictures: false))
			return false;

		tag = new TrailingTag (candidate.ToArray (), 8 + size + ((size & 1) == 1 && 8 + size < trail.Length ? 1 : 0), false);
		return true;
	}

	/// <summary>
	/// The tag chunk at <paramref name="at"/> in <paramref name="stream"/>, <paramref name="length"/> bytes long, as
	/// <see cref="TryRead(ReadOnlySpan{byte}, bool, string[], out TrailingTag)"/> finds it in bytes. With
	/// <paramref name="skipPictures"/> the body is the tag copied without its pictures. The stream is left after the
	/// chunk when it is one, and where it was otherwise.
	/// </summary>
	public static bool TryRead (Stream stream, long at, long length, bool bigEndian, string[] tagIds, bool skipPictures,
		out TrailingTag tag)
	{
		tag = default;
		if (at + 8 > length)
			return false;

		var start = stream.Position;
		stream.Position = at;
		var header = StreamBytes.ReadAtMost (stream, 8);
		if (!TryHeader (header, bigEndian, tagIds, out var size) || at + 8 + size > length) {
			stream.Position = start;
			return false;
		}

		var bodyEnd = at + 8 + size;
		var stripped = skipPictures ? Id3v2Tag.CopyWithoutPictures (stream, bodyEnd) : default;
		var candidate = skipPictures ? stripped.Bytes : StreamBytes.ReadAtMost (stream, (int)size);
		if (!IsTag (candidate, stripped.DroppedPictures)) {
			stream.Position = start;
			return false;
		}

		var taken = 8 + size + ((size & 1) == 1 && bodyEnd < length ? 1 : 0);
		tag = new TrailingTag (candidate, taken, stripped.DroppedPictures);
		stream.Position = at + taken;
		return true;
	}

	/// <summary>
	/// How many bytes at the start of <paramref name="trail"/>, after a form whose tag is already read, are tag chunks
	/// that tag supersedes: one after another, each a whole chunk that <see cref="TryRead(ReadOnlySpan{byte}, bool, string[], out TrailingTag)"/>
	/// would take.
	/// </summary>
	public static long Superseded (ReadOnlySpan<byte> trail, bool bigEndian, string[] tagIds)
	{
		long superseded = 0;
		while (superseded < trail.Length && TryRead (trail[(int)superseded..], bigEndian, tagIds, out var tag))
			superseded += tag.Taken;
		return superseded;
	}

	/// <summary>
	/// <see cref="Superseded(ReadOnlySpan{byte}, bool, string[])"/> on the chunks at <paramref name="at"/> in
	/// <paramref name="stream"/>, <paramref name="length"/> bytes long. Their pictures are not read. The stream is left
	/// where it was.
	/// </summary>
	public static long Superseded (Stream stream, long at, long length, bool bigEndian, string[] tagIds)
	{
		var start = stream.Position;
		long superseded = 0;
		while (TryRead (stream, at + superseded, length, bigEndian, tagIds, skipPictures: true, out var tag))
			superseded += tag.Taken;
		stream.Position = start;
		return superseded;
	}

	// An ID3v2.2, v2.3 or v2.4 tag that reads and holds a field: a picture its copy left out is one. Deciding that
	// inflates no compressed frame (#275): one kept as stored is a field all the same.
	static bool IsTag (ReadOnlySpan<byte> body, bool droppedPictures) =>
		body.Length > 3 && body[3] is 2 or 3 or 4 && Id3v2Tag.Read (body, InflateBudget.None) is { IsSuccess: true, Tag: { } tag }
		&& (droppedPictures || !tag.IsEmpty);

	// The chunk's identifier is one of the format's tag chunk identifiers, in either case.
	static bool TryHeader (ReadOnlySpan<byte> header, bool bigEndian, string[] tagIds, out long size)
	{
		size = 0;
		if (header.Length < 8)
			return false;

		var fourCC = new string ([(char)header[0], (char)header[1], (char)header[2], (char)header[3]]);
		size = bigEndian ? BinaryPrimitives.ReadUInt32BigEndian (header.Slice (4)) : BinaryPrimitives.ReadUInt32LittleEndian (header.Slice (4));
		return Array.Exists (tagIds, id => string.Equals (fourCC.TrimEnd ('\0'), id, StringComparison.OrdinalIgnoreCase)) && size <= int.MaxValue;
	}
}

/// <summary>A tag chunk read after the form: its body (without its pictures when they were not read, and then
/// <see cref="DroppedPictures"/> says whether it had any) and the bytes it takes.</summary>
internal readonly record struct TrailingTag (byte[] Body, long Taken, bool DroppedPictures);
