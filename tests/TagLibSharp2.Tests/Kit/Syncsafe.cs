// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

namespace TagLibSharp2.Tests.Kit;

/// <summary>
/// The ID3v2 syncsafe integer: 28 bits in 4 bytes, 7 bits each, most significant first, the top bit of each byte clear
/// (ID3v2.4.0 structure, section 6.2). Bits past the 28th are dropped, as a builder of a malformed size wants.
/// </summary>
public static class Syncsafe
{
	/// <summary>Writes <paramref name="value"/> into the first 4 bytes of <paramref name="destination"/>.</summary>
	public static void Write (Span<byte> destination, long value)
	{
		destination[0] = (byte)((value >> 21) & 0x7F);
		destination[1] = (byte)((value >> 14) & 0x7F);
		destination[2] = (byte)((value >> 7) & 0x7F);
		destination[3] = (byte)(value & 0x7F);
	}

	/// <summary>
	/// Reads the syncsafe integer in the first 4 bytes of <paramref name="source"/>, most significant byte first, seven
	/// bits each (ID3v2.4.0 structure, section 6.2).
	/// </summary>
	/// <remarks>
	/// The top bit of a byte is not masked: a size that sets it is malformed, and decodes to the larger value a reader
	/// that trusts the bit would, so a test over a corrupt tag sees it.
	/// </remarks>
	public static int Read (ReadOnlySpan<byte> source) =>
		(source[0] << 21) | (source[1] << 14) | (source[2] << 7) | source[3];

	/// <summary>
	/// Reads the syncsafe integer masking each byte's top bit, so a structural validator can continue past a header
	/// whose top bit was already flagged as malformed.
	/// </summary>
	public static int ReadMasked (ReadOnlySpan<byte> source) =>
		((source[0] & 0x7F) << 21) | ((source[1] & 0x7F) << 14) | ((source[2] & 0x7F) << 7) | (source[3] & 0x7F);

	/// <summary>The 4 bytes of <paramref name="value"/>.</summary>
	public static byte[] Encode (long value)
	{
		var bytes = new byte[4];
		Write (bytes, value);
		return bytes;
	}
}
