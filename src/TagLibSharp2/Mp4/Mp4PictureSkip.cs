// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Core;

namespace TagLibSharp2.Mp4;

/// <summary>
/// Copies an MP4 box tree and leaves out <c>covr</c> atoms and QuickTime artwork items.
/// Parent sizes are rewritten so the bytes still parse.
/// </summary>
internal static class Mp4PictureSkip
{
	static readonly HashSet<string> Containers = new (StringComparer.Ordinal) {
		"moov", "trak", "mdia", "minf", "udta", "meta", "ilst"
	};

	public static byte[] Read (Stream stream, List<long> positions)
	{
		if (stream.Position != 0)
			stream.Position = 0;

		using var kept = new MemoryStream ();
		CopyLevel (stream, stream.Length, kept, new HashSet<uint> (), positions, depth: 0, top: true, parent: "");
		return kept.ToArray ();
	}

	// A box the walk cannot measure, or one that runs past its parent, ends the walk of this level: it and the rest
	// of the level are copied as they are, so the parser meets the same box. A top-level box that runs past the file
	// is copied as it is too, as a full read copies it. Past Mp4BoxParser.MaxContainerDepth the parser keeps a
	// container as its bytes, so the walk copies it as it is and recurses no deeper either.
	static void CopyLevel (Stream stream, long limit, MemoryStream kept, HashSet<uint> artwork, List<long>? positions, int depth, bool top, string parent)
	{
		while (stream.Position + Mp4Box.HeaderSize <= limit) {
			var start = stream.Position;
			var probe = StreamBytes.ReadAtMost (stream, Mp4Box.ExtendedHeaderSize);
			stream.Position = start;
			if (!Mp4BoxParser.TryMeasureAt (probe, start, limit, out var type, out var boxEnd, out var headerSize)
				|| (boxEnd > limit && !top)) {
				if (!top)
					CopyRest (stream, limit, kept);
				break;
			}

			var truncated = boxEnd > limit;
			if (truncated)
				boxEnd = limit;
			var length = boxEnd - start;
			if (type == "mdat") {
				stream.Position = boxEnd;
				continue;
			}

			// The pictures a full read takes: an ilst covr item, and an ilst item whose key in an "mdta" meta is
			// artwork (Mp4QuickTimeKeys).
			if (parent == "ilst" && (type == Mp4AtomMapping.CoverArt || artwork.Contains (TypeCode (type)))) {
				PictureSkip.Discard (stream, length);
				continue;
			}

			// A position is recorded for each box the walk copies, as the full read's loop records it.
			var walked = Containers.Contains (type) && !truncated && depth < Mp4BoxParser.MaxContainerDepth;
			if (walked) {
				positions?.Add (start);
				CopyContainer (stream, type, headerSize, boxEnd, kept, artwork, depth + 1);
				continue;
			}

			if (length > int.MaxValue)
				break;
			var box = StreamBytes.ReadAtMost (stream, (int)length);
			StreamBytes.Append (kept, box);
			positions?.Add (start);
			if (truncated)
				break;
		}
	}

	static void CopyRest (Stream stream, long limit, MemoryStream kept)
	{
		var rest = limit - stream.Position;
		if (rest > 0 && rest <= int.MaxValue)
			StreamBytes.Append (kept, StreamBytes.ReadAtMost (stream, (int)rest));
	}

	// Mp4BoxParser.IsIsoMeta on the first bytes of the payload from `at` to `end`.
	static bool IsIsoMeta (Stream stream, long at, long end, byte[] probe)
	{
		stream.Position = at;
		var read = StreamBytes.Read (stream, probe, 0, (int)Math.Min (probe.Length, Math.Max (0, end - at)));
		return Mp4BoxParser.IsIsoMeta (probe.AsSpan (0, read), end - at);
	}

	static void CopyContainer (Stream stream, string type, int headerSize, long boxEnd, MemoryStream kept, HashSet<uint> artwork, int depth)
	{
		var header = StreamBytes.ReadAtMost (stream, headerSize);
		var origin = kept.Position;
		kept.Write (header, 0, header.Length);
		// ISO meta is a FullBox. QuickTime meta starts with a child box. The parser's rule decides.
		var payloadAt = stream.Position;
		if (type == "meta" && IsIsoMeta (stream, payloadAt, boxEnd, new byte[20])) {
			stream.Position = payloadAt;
			var flags = StreamBytes.ReadAtMost (stream, 4);
			kept.Write (flags, 0, flags.Length);
		} else {
			stream.Position = payloadAt;
		}

		var children = type == "meta" ? KeyedArtwork (stream, boxEnd) : artwork;
		CopyLevel (stream, boxEnd, kept, children, positions: null, depth, top: false, parent: type);
		stream.Position = boxEnd;
		PatchSize (kept, origin, headerSize);
	}

	// The ilst item types of this meta that are artwork, by the rule a full read uses: Mp4QuickTimeKeys.Read on the
	// meta's first hdlr and keys children (an "mdta" handler and undamaged keys), then the key each type names.
	static HashSet<uint> KeyedArtwork (Stream stream, long metaEnd)
	{
		var start = stream.Position;
		Mp4Box? hdlr = null;
		Mp4Box? keysBox = null;
		var hasIlst = false;
		var at = start;
		var probe = new byte[Mp4Box.ExtendedHeaderSize];
		while (at + Mp4Box.HeaderSize <= metaEnd && (hdlr is null || keysBox is null || !hasIlst)) {
			stream.Position = at;
			var read = StreamBytes.Read (stream, probe, 0, probe.Length);
			if (!Mp4BoxParser.TryMeasureAt (probe.AsSpan (0, read), at, metaEnd, out var type, out var end, out _)
				|| end <= at || end > metaEnd || end - at > int.MaxValue)
				break;
			hasIlst |= type == "ilst";
			if ((type == "hdlr" && hdlr is null) || (type == "keys" && keysBox is null)) {
				stream.Position = at;
				var parsed = Mp4BoxParser.ParseBox (StreamBytes.ReadAtMost (stream, (int)(end - at)));
				if (type == "hdlr")
					hdlr = parsed.Box;
				else
					keysBox = parsed.Box;
			}

			at = end;
		}

		stream.Position = start;
		if (hdlr is null)
			return NoArtwork;
		var children = new List<Mp4Box> (3) { hdlr };
		if (keysBox is not null)
			children.Add (keysBox);
		if (hasIlst)
			children.Add (new Mp4Box ("ilst", BinaryData.Empty));
		var keys = Mp4QuickTimeKeys.Read (new Mp4Box ("meta", BinaryData.Empty, children));
		if (keys is null || keys.Count == 0)
			return NoArtwork;

		var artwork = new HashSet<uint> ();
		for (uint index = 1; index <= (uint)keys.Count; index++) {
			if (keys.TryResolve (index, out var field) && field.Kind == Mp4KeyedKind.Artwork)
				artwork.Add (index);
		}

		return artwork;
	}

	static readonly HashSet<uint> NoArtwork = [];

	static void PatchSize (MemoryStream kept, long origin, int headerSize)
	{
		var size = kept.Length - origin;
		var patch = kept.GetBuffer ();
		if (headerSize >= 16)
			BinaryPrimitives.WriteUInt64BigEndian (patch.AsSpan ((int)origin + 8, 8), (ulong)size);
		else
			BinaryPrimitives.WriteUInt32BigEndian (patch.AsSpan ((int)origin, 4), (uint)size);
	}

	static uint TypeCode (string type)
	{
		if (type.Length != 4)
			return 0;
		return ((uint)type[0] << 24) | ((uint)type[1] << 16) | ((uint)type[2] << 8) | type[3];
	}

}
