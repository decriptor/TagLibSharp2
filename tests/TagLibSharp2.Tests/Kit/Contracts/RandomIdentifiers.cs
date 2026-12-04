// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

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
		foreach (var (at, value) in Find (bytes)) {
			if (known.Contains (value))
				continue;
			masked ??= [.. bytes];
			masked.AsSpan (at, Width).Clear ();
		}

		return masked ?? bytes;
	}

	static IEnumerable<(int At, ulong Value)> Find (byte[] bytes)
	{
		for (var at = bytes.AsSpan ().IndexOf (FileUid); at >= 0 && at + FileUid.Length + Width <= bytes.Length;) {
			var start = at + FileUid.Length;
			if (bytes[start] >= 0x80)
				yield return (start, System.Buffers.Binary.BinaryPrimitives.ReadUInt64BigEndian (bytes.AsSpan (start, Width)));
			var next = bytes.AsSpan (at + 1).IndexOf (FileUid);
			at = next < 0 ? -1 : at + 1 + next;
		}
	}
}
