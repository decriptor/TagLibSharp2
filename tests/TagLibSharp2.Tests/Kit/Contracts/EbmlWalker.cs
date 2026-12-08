// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

namespace TagLibSharp2.Tests.Kit.Contracts;

/// <summary>
/// Shared EBML / Matroska VINT element header decoding and cluster-boundary walking (RFC 8794, RFC 9559),
/// used by <see cref="ContainerSizes"/>, <see cref="RandomIdentifiers"/>, and <see cref="FieldOrderContract"/>
/// so all three stay in lockstep.
/// </summary>
internal static class EbmlWalker
{
	public const uint SegmentId = 0x18538067;
	public const uint ClusterId = 0x1F43B675;
	public const uint SeekHeadId = 0x114D9B74;
	public const uint SeekId = 0x4DBB;
	public const uint SeekIdId = 0x53AB;
	public const uint SeekPositionId = 0x53AC;
	public const uint FileUidId = 0x46AE;
	public const uint Crc32Id = 0xBF;

	// RFC 9559 §5.1 level 1: the elements a Segment holds. An unknown-size Cluster ends where the next one of these begins
	// (RFC 8794 §6.2.2), so a run of clusters does not nest until the walk gives up.
	public static readonly HashSet<uint> SegmentLevel = [
		SeekHeadId, 0x1549A966, 0x1654AE6B, 0x1254C367, ClusterId, 0x1C53BB6B, 0x1941A469, 0x1043A770];

	// RFC 9559 §5.1: EBML header, Segment, SeekHead, Seek, Info, Tracks, TrackEntry, Tags, Tag, Targets, SimpleTag,
	// Attachments, AttachedFile, Cluster, Cues, CuePoint, CueTrackPositions, Chapters, EditionEntry, ChapterAtom,
	// ChapterDisplay, Video and Audio.
	public static readonly HashSet<uint> Masters = [
		0x1A45DFA3, SegmentId, SeekHeadId, SeekId, 0x1549A966, 0x1654AE6B, 0xAE, 0x1254C367, 0x7373, 0x63C0, 0x67C8,
		0x1941A469, 0x61A7, ClusterId, 0x1C53BB6B, 0xBB, 0xB7, 0x1043A770, 0x45B9, 0xB6, 0x80, 0xE0, 0xE1];

	/// <summary>True when <paramref name="size"/> bytes starting at <paramref name="at"/> stay within <paramref name="end"/>.</summary>
	public static bool Fits (int at, ulong size, int end) => at >= 0 && at <= end && size <= (ulong)(end - at);

	/// <summary>The length of a VINT from its first octet: one more than its leading zero bits, or 0 past <paramref name="max"/>.</summary>
	public static int VintLength (byte first, int max)
	{
		for (var length = 1; length <= max; length++) {
			if ((first & (0x80 >> (length - 1))) != 0)
				return length;
		}
		return 0;
	}

	/// <summary>Reads an EBML element ID VINT at <paramref name="at"/>, leaving at least one byte for its size within <paramref name="end"/>.</summary>
	public static bool TryReadId (byte[] file, int at, int end, out uint id, out int idLength)
	{
		id = 0;
		idLength = at < end ? VintLength (file[at], 4) : 0;
		if (idLength == 0 || at + idLength >= end)
			return false;
		for (var i = 0; i < idLength; i++)
			id = (id << 8) | file[at + i];
		return true;
	}

	/// <summary>Reads an EBML data-size VINT at <paramref name="at"/> within <paramref name="end"/>.</summary>
	public static bool TryReadSize (byte[] file, int at, int end, out ulong size, out bool unknown, out int sizeLength)
	{
		size = 0;
		unknown = false;
		sizeLength = at < end ? VintLength (file[at], 8) : 0;
		if (sizeLength == 0 || at + sizeLength > end)
			return false;
		size = (ulong)(file[at] & (0xFF >> sizeLength));
		unknown = size == (ulong)(0xFF >> sizeLength);
		for (var i = 1; i < sizeLength; i++) {
			size = (size << 8) | file[at + i];
			unknown &= file[at + i] == 0xFF;
		}
		return true;
	}

	/// <summary>
	/// The offset of the next Segment-level element, where an unknown-size Cluster ends. A cluster child is skipped by its
	/// declared size; a size this cannot read ends the cluster at <paramref name="end"/>.
	/// </summary>
	public static int UnknownClusterEnd (byte[] file, int from, int end)
	{
		var at = from;
		while (at < end) {
			if (!TryReadId (file, at, end, out var id, out var idLength))
				return end;
			if (SegmentLevel.Contains (id))
				return at;
			if (!TryReadSize (file, at + idLength, end, out var size, out var unknown, out var sizeLength))
				return end;
			var dataAt = at + idLength + sizeLength;
			if (unknown || !Fits (dataAt, size, end))
				return end;
			at = dataAt + (int)size;
		}
		return end;
	}

	/// <summary>Visitor invoked for each direct EBML element decoded by <see cref="WalkLevel"/>.</summary>
	public delegate void ElementVisitor (uint id, ulong size, bool unknown, int dataAt, int elementEnd, bool canDescend);

	/// <summary>
	/// Iterates the direct EBML child elements in [<paramref name="from"/>, <paramref name="end"/>), decoding each
	/// element's VINT ID and size and capping an unknown-size Cluster at the next Segment-level element.
	/// </summary>
	public static void WalkLevel (byte[] file, int from, int end, int depth, ElementVisitor visit)
	{
		var at = from;
		while (at + 2 <= end) {
			if (!TryReadId (file, at, end, out var id, out var idLength)
				|| !TryReadSize (file, at + idLength, end, out var size, out var unknown, out var sizeLength))
				break;
			var dataAt = at + idLength + sizeLength;
			// An unknown-size Cluster ends at the next Segment-level element (RFC 8794 §6.2.2) rather than consuming
			// the rest of the Segment, preventing sibling elements from being misattributed to the cluster or
			// causing unbounded per-cluster recursion.
			var elementEnd = unknown && id == ClusterId ? UnknownClusterEnd (file, dataAt, end)
				: unknown || !Fits (dataAt, size, end) ? end
				: dataAt + (int)size;
			var canDescend = Masters.Contains (id) && depth < 16 && dataAt > at && elementEnd > dataAt && elementEnd <= end;
			visit (id, size, unknown, dataAt, elementEnd, canDescend);
			if (unknown && id != ClusterId)
				break;
			at = elementEnd;
		}
	}
}
