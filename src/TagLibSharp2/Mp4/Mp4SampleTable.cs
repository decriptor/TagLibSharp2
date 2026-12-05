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
	/// The bitrate in kbps of a track from its sample bytes over <paramref name="duration"/>: the stsz sizes plus
	/// the sizes in <paramref name="fragments"/>. <paramref name="fallbackBitsPerSecond"/> (what the codec declares)
	/// is the answer when there are no sample bytes or the duration is not positive.
	/// </summary>
	/// <param name="stsz">The stsz box body, or empty.</param>
	/// <param name="fragments">The track's movie fragment totals, or null.</param>
	/// <param name="limit">The bytes present.</param>
	/// <param name="duration">The track's duration (see <see cref="Duration"/>).</param>
	/// <param name="fallbackBitsPerSecond">The codec's declared bitrate, or 0.</param>
	public static int Kbps (ReadOnlySpan<byte> stsz, FragmentTotals? fragments, long limit, TimeSpan duration, long fallbackBitsPerSecond)
	{
		long bytes = 0;
		if (TryTotalSampleSize (stsz, limit, out var tableBytes))
			bytes = tableBytes;

		if (fragments is { } totals && bytes <= limit - totals.Bytes)
			bytes += totals.Bytes;

		return bytes > 0 && duration > TimeSpan.Zero ? Rates.Kbps (bytes * 8 / duration.TotalSeconds) : Rates.Kbps (fallbackBitsPerSecond);
	}

	/// <summary>
	/// The duration of a track: <paramref name="movie"/>, else <paramref name="media"/> (mdhd), else the sum of
	/// its movie fragments' sample durations over <paramref name="timescale"/> (the mdhd timescale). A fragmented
	/// file often has no duration in mvhd or mdhd. The bitrate and the reported duration both come from this.
	/// </summary>
	public static TimeSpan Duration (TimeSpan movie, TimeSpan media, FragmentTotals? fragments, uint timescale)
	{
		if (movie > TimeSpan.Zero)
			return movie;
		if (media > TimeSpan.Zero)
			return media;

		return fragments is { Ticks: > 0 } totals && timescale > 0
			? Mp4AudioPropertiesParser.FromSeconds ((double)totals.Ticks / timescale)
			: TimeSpan.Zero;
	}

	/// <summary>The track_ID of a tkhd box body (version 0 or 1), or null when the box is too short.</summary>
	public static uint? TrackId (ReadOnlySpan<byte> tkhd)
	{
		if (tkhd.Length < 4)
			return null;

		var at = tkhd[0] == 1 ? 20 : 12;
		return tkhd.Length < at + 4 ? null : BinaryPrimitives.ReadUInt32BigEndian (tkhd.Slice (at));
	}

	/// <summary>The trex defaults (sample duration and size) of a trex box body that names <paramref name="trackId"/>.</summary>
	public static void ApplyTrex (ReadOnlySpan<byte> trex, uint trackId, ref uint defaultDuration, ref uint defaultSize)
	{
		if (trex.Length < 20 || BinaryPrimitives.ReadUInt32BigEndian (trex.Slice (4)) != trackId)
			return;

		defaultDuration = BinaryPrimitives.ReadUInt32BigEndian (trex.Slice (12));
		defaultSize = BinaryPrimitives.ReadUInt32BigEndian (trex.Slice (16));
	}

	/// <summary>
	/// The bitrate in kbps of a track whose stsz lists the sample sizes over <paramref name="duration"/>, or
	/// <paramref name="fallbackBitsPerSecond"/> when the sample table is missing or unusable or the duration is not positive.
	/// </summary>
	public static int Kbps (ReadOnlySpan<byte> stsz, long limit, TimeSpan duration, long fallbackBitsPerSecond) =>
		Kbps (stsz, null, limit, duration, fallbackBitsPerSecond);

	/// <summary>The sample bytes and sample durations (in the track's timescale) of a track's movie fragments.</summary>
	public readonly record struct FragmentTotals (long Bytes, long Ticks);

	/// <summary>
	/// Totals the samples of track <paramref name="trackId"/> in <paramref name="moofs"/> (ISO/IEC 14496-12 §8.8):
	/// each trun's entries give a size and a duration, or the tfhd default or the trex default stands for them.
	/// A trun is summed in place, only when it holds every entry it declares; a total past
	/// <paramref name="limit"/> bytes is rejected. A trun that cannot be read is skipped.
	/// </summary>
	/// <param name="moofs">The movie fragment boxes of the file.</param>
	/// <param name="trackId">The track's tkhd track_ID.</param>
	/// <param name="defaultDuration">The trex default_sample_duration.</param>
	/// <param name="defaultSize">The trex default_sample_size.</param>
	/// <param name="limit">The bytes present.</param>
	/// <returns>The totals, or null when the track has no fragment samples.</returns>
	public static FragmentTotals? FragmentSamples (IEnumerable<Mp4Box> moofs, uint trackId, uint defaultDuration, uint defaultSize, long limit)
	{
		long bytes = 0;
		long ticks = 0;
		foreach (var moof in moofs) {
			foreach (var traf in moof.Children) {
				if (traf.Type != "traf")
					continue;

				var tfhdBox = traf.FindChild ("tfhd");
				if (tfhdBox is null)
					continue;

				var tfhd = tfhdBox.Data.Span;
				if (tfhd.Length < 8 || BinaryPrimitives.ReadUInt32BigEndian (tfhd.Slice (4)) != trackId)
					continue;

				var flags = BinaryPrimitives.ReadUInt32BigEndian (tfhd) & 0xFFFFFF;
				var at = 8;
				if ((flags & 0x1) != 0)
					at += 8; // base_data_offset
				if ((flags & 0x2) != 0)
					at += 4; // sample_description_index
				var trafDuration = defaultDuration;
				if ((flags & 0x8) != 0) {
					if (tfhd.Length < at + 4)
						continue;
					trafDuration = BinaryPrimitives.ReadUInt32BigEndian (tfhd.Slice (at));
					at += 4;
				}

				var trafSize = defaultSize;
				if ((flags & 0x10) != 0) {
					if (tfhd.Length < at + 4)
						continue;
					trafSize = BinaryPrimitives.ReadUInt32BigEndian (tfhd.Slice (at));
				}

				foreach (var trun in traf.Children) {
					if (trun.Type == "trun" && TryTrunTotals (trun.Data.Span, trafDuration, trafSize, out var runBytes, out var runTicks)) {
						if (runBytes > limit - bytes || runTicks > long.MaxValue - ticks)
							return null;
						bytes += runBytes;
						ticks += runTicks;
					}
				}
			}
		}

		return bytes > 0 ? new FragmentTotals (bytes, ticks) : null;
	}

	static bool TryTrunTotals (ReadOnlySpan<byte> trun, uint defaultDuration, uint defaultSize, out long bytes, out long ticks)
	{
		bytes = 0;
		ticks = 0;
		if (trun.Length < 8)
			return false;

		var flags = BinaryPrimitives.ReadUInt32BigEndian (trun) & 0xFFFFFF;
		var count = BinaryPrimitives.ReadUInt32BigEndian (trun.Slice (4));
		var at = 8;
		if ((flags & 0x1) != 0)
			at += 4; // data_offset
		if ((flags & 0x4) != 0)
			at += 4; // first_sample_flags

		var hasDuration = (flags & 0x100) != 0;
		var hasSize = (flags & 0x200) != 0;
		var entrySize = (hasDuration ? 4 : 0) + (hasSize ? 4 : 0) + ((flags & 0x400) != 0 ? 4 : 0) + ((flags & 0x800) != 0 ? 4 : 0);
		if (at > trun.Length)
			return false;

		if (entrySize == 0) {
			// count and default are 32-bit, so each product fits a ulong; one past 2^62 cannot be real samples
			var product = (ulong)count * defaultSize;
			var duration = (ulong)count * defaultDuration;
			if (product > long.MaxValue / 2 || duration > long.MaxValue / 2)
				return false;
			bytes = (long)product;
			ticks = (long)duration;
			return true;
		}

		if (count > (ulong)(trun.Length - at) / (uint)entrySize)
			return false;

		var sizeAt = at + (hasDuration ? 4 : 0);
		for (var i = 0; i < (int)count; i++) {
			var entry = at + i * entrySize;
			ticks += hasDuration ? BinaryPrimitives.ReadUInt32BigEndian (trun.Slice (entry)) : defaultDuration;
			bytes += hasSize ? BinaryPrimitives.ReadUInt32BigEndian (trun.Slice (sizeAt + i * entrySize)) : defaultSize;
		}

		return true;
	}
}
