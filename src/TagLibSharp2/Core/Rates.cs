// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

namespace TagLibSharp2.Core;

/// <summary>
/// Sample rates and bit rates from fields a file supplies, read into the <c>int</c> properties without wrapping (#194).
/// A sample rate an <c>int</c> cannot hold is no sample rate (0), as WavPack's reader rules; a bit rate is worked out
/// in 64 bits.
/// </summary>
internal static class Rates
{
	/// <summary>A 32-bit sample rate field, or 0 past <see cref="int.MaxValue"/>.</summary>
	public static int SampleRate (uint value) => Count (value);

	/// <summary>A count field of up to 64 bits (Matroska's channels), or 0 past <see cref="int.MaxValue"/>.</summary>
	public static int Count (ulong value) => value <= int.MaxValue ? (int)value : 0;

	/// <summary>A 32-bit count field (channels, bits, a block size), or 0 past <see cref="int.MaxValue"/>.</summary>
	public static int Count (uint value) => value <= int.MaxValue ? (int)value : 0;

	/// <summary>A sample rate stored as a real number (AIFF's 80-bit extended), rounded, or 0 when it is not a
	/// non-negative value an <c>int</c> holds.</summary>
	public static int SampleRate (double value)
	{
		var rounded = Math.Round (value);
		return rounded is >= 0 and <= int.MaxValue ? (int)rounded : 0;
	}

	/// <summary>
	/// Kilobits per second from a real number of bits per second (a size over a duration), or 0 when it is not a
	/// non-negative value an <c>int</c> holds (#198). The cast this replaces saturated on net9.0 and later and wrapped
	/// before.
	/// </summary>
	public static int Kbps (double bitsPerSecond)
	{
		var kbps = Math.Truncate (bitsPerSecond / 1000);
		return kbps is >= 0 and <= int.MaxValue ? (int)kbps : 0;
	}

	/// <summary>Kilobits per second from bits per second, or 0 past what an <c>int</c> holds.</summary>
	public static int Kbps (long bitsPerSecond)
	{
		var kbps = bitsPerSecond / 1000;
		return kbps is >= 0 and <= int.MaxValue ? (int)kbps : 0;
	}
}
