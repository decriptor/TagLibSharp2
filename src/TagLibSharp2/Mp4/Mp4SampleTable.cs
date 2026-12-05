// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Core;

namespace TagLibSharp2.Mp4;

/// <summary>
/// The measured bitrate of a track from its sample sizes (ISO/IEC 14496-12 §8.7.3, stsz).
/// </summary>
internal static class Mp4SampleTable
{
	/// <summary>
	/// The total size of the samples an stsz box lists. A constant sample size is multiplied by the count; a
	/// table is summed in place, with no allocation, and only when it holds every entry it declares.
	/// </summary>
	/// <param name="stsz">The stsz box body: version and flags, sample_size, sample_count, then the sizes.</param>
	/// <param name="limit">The bytes present: a total above it cannot be the size of real samples.</param>
	/// <param name="total">The total size in bytes, when this returns true.</param>
	/// <returns>False when the box is cut short, a count does not fit, or the total exceeds <paramref name="limit"/>.</returns>
	public static bool TryTotalSampleSize (ReadOnlySpan<byte> stsz, long limit, out long total)
	{
		total = 0;
		if (stsz.Length < 12 || limit <= 0)
			return false;

		var constant = BinaryPrimitives.ReadUInt32BigEndian (stsz.Slice (4));
		var count = BinaryPrimitives.ReadUInt32BigEndian (stsz.Slice (8));
		if (count == 0)
			return false;

		if (constant != 0) {
			var product = (ulong)constant * count; // at most 2^64 / 2^32 * 2^32, which fits
			if (product > (ulong)limit)
				return false;
			total = (long)product;
			return true;
		}

		if (count > (ulong)(stsz.Length - 12) / 4)
			return false;

		long sum = 0;
		for (var i = 0; i < (int)count; i++) {
			sum += BinaryPrimitives.ReadUInt32BigEndian (stsz.Slice (12 + i * 4)); // at most 2^32 * 2^30, which fits
			if (sum > limit)
				return false;
		}

		total = sum;
		return true;
	}

	/// <summary>
	/// The bitrate in kbps of a track whose stsz lists <paramref name="stsz"/> over <paramref name="duration"/>, or
	/// <paramref name="fallbackBitsPerSecond"/> (a codec's nominal rate) when the sample table is missing or
	/// unusable or the duration is not positive.
	/// </summary>
	public static int Kbps (ReadOnlySpan<byte> stsz, long limit, TimeSpan duration, long fallbackBitsPerSecond)
	{
		if (duration > TimeSpan.Zero && TryTotalSampleSize (stsz, limit, out var total)) {
			return Rates.Kbps (total * 8 / duration.TotalSeconds);
		}

		return Rates.Kbps (fallbackBitsPerSecond);
	}
}
