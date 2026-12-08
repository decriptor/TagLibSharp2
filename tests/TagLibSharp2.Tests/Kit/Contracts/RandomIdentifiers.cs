// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;

namespace TagLibSharp2.Tests.Kit.Contracts;

/// <summary>
/// The identifiers a format draws at random when a save adds an item, which two saves of the same edit draw
/// differently. A Matroska attachment's <c>FileUID</c> is "as random as possible" (RFC 9559 §5.1.6.1.5); the library
/// writes it 8 bytes wide with the top bit set, so it is found as the element ID <c>46 AE</c>, the size <c>88</c>, then 8
/// bytes whose first has its top bit set.
/// </summary>
/// <remarks>
/// Only identifiers that are not in the inputs are masked. One that a save should have kept (the attachment of a
/// picture that did not change) is in the input, so a save that drew a new one in its place still differs.
/// </remarks>
public static class RandomIdentifiers
{
	static readonly byte[] FileUid = [0x46, 0xAE, 0x88];
	const int Width = 8;

	/// <summary>
	/// <paramref name="bytes"/> with every drawn identifier that none of <paramref name="inputs"/> holds set to zero, so
	/// two saves that drew different ones compare equal. The array is copied only when an identifier is masked.
	/// </summary>
	public static byte[] MaskNew (byte[] bytes, params byte[][] inputs)
	{
		var known = new HashSet<ulong> (inputs.SelectMany (Find).Select (at => at.Value));
		byte[]? masked = null;
		var cleared = new List<int> ();
		foreach (var (at, value) in Find (bytes)) {
			if (known.Contains (value))
				continue;
			masked ??= [.. bytes];
			masked.AsSpan (at, Width).Clear ();
			cleared.Add (at);
		}
		if (masked is not null && StartsWithMaster (masked))
			ClearCoveringCrcs (masked, cleared);

		return masked ?? bytes;
	}

	// A master's CRC-32 is recomputed over its body, FileUID included (RFC 8794 §11.3.1, RFC 9559 §5.1.6.1.5). Zero the
	// CRC of every master that holds a FileUID this just masked, so two saves compare equal.
	static void ClearCoveringCrcs (byte[] file, List<int> uidAt)
	{
		void Walk (int from, int end, int depth)
		{
			int? crc = null;
			var anyCovered = false;
			EbmlWalker.WalkLevel (file, from, end, depth, (id, size, _, dataAt, elementEnd, canDescend) => {
				if (crc is null && id == EbmlWalker.Crc32Id && size == 4 && dataAt + 4 <= elementEnd)
					crc = dataAt;
				var covers = false;
				foreach (var uid in uidAt)
					covers |= uid >= dataAt && uid < elementEnd;
				anyCovered |= covers;
				// Only EBML masters that actually hold a masked FileUID can hold a covering CRC-32; skipping binary
				// payloads (FileData, SimpleBlock, Void) and untouched siblings keeps us from parsing media bytes as EBML.
				if (covers && canDescend)
					Walk (dataAt, elementEnd, depth + 1);
			});
			if (anyCovered && crc is int payload && payload >= from && payload + 4 <= end)
				file.AsSpan (payload, 4).Clear ();
		}

		Walk (0, file.Length, 0);
	}

	static List<(int At, ulong Value)> Find (byte[] bytes)
	{
		if (StartsWithMaster (bytes)) {
			var found = new List<(int At, ulong Value)> ();
			FindInMasters (bytes, 0, bytes.Length, 0, found);
			return found;
		}

		return FindRaw (bytes);
	}

	static bool StartsWithMaster (byte[] file) =>
		file.Length >= 2 && EbmlWalker.TryReadId (file, 0, file.Length, out var id, out _) && EbmlWalker.Masters.Contains (id);

	// Walks only EBML master elements so binary payloads (FileData, SimpleBlock, Void) cannot masquerade as FileUIDs.
	static void FindInMasters (byte[] file, int from, int end, int depth, List<(int At, ulong Value)> found) =>
		EbmlWalker.WalkLevel (file, from, end, depth, (id, size, unknown, dataAt, elementEnd, canDescend) => {
			if (id == EbmlWalker.FileUidId && !unknown && size == Width && dataAt + Width <= elementEnd && file[dataAt] >= 0x80)
				found.Add ((dataAt, BinaryPrimitives.ReadUInt64BigEndian (file.AsSpan (dataAt, Width))));
			else if (canDescend)
				FindInMasters (file, dataAt, elementEnd, depth + 1, found);
		});

	static List<(int At, ulong Value)> FindRaw (byte[] bytes)
	{
		var found = new List<(int At, ulong Value)> ();
		for (var at = bytes.AsSpan ().IndexOf (FileUid); at >= 0 && at + FileUid.Length + Width <= bytes.Length;) {
			var start = at + FileUid.Length;
			if (bytes[start] >= 0x80)
				found.Add ((start, BinaryPrimitives.ReadUInt64BigEndian (bytes.AsSpan (start, Width))));
			var next = bytes.AsSpan (at + 1).IndexOf (FileUid);
			at = next < 0 ? -1 : at + 1 + next;
		}
		return found;
	}
}
