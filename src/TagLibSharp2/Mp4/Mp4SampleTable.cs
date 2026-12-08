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
		// Sample sizes that claim more bytes than the file holds, in the table or with the fragments, are no measure of
		// the audio, which the duration counts whole: the declared bitrate is the answer then.
		var fallback = Rates.Kbps (fallbackBitsPerSecond);
		long bytes = 0;
		if (TryTotalSampleSize (stsz, limit, out var tableBytes))
			bytes = tableBytes;
		else if (HasSamples (stsz))
			return fallback;

		if (fragments is { } totals) {
			if (bytes > limit - totals.Bytes)
				return fallback;
			bytes += totals.Bytes;
		}

		return bytes > 0 && duration > TimeSpan.Zero ? Rates.Kbps (bytes * 8 / duration.TotalSeconds) : fallback;
	}

	/// <summary>
	/// The duration of a track, which the reported duration and the bitrate both use (#307).
	/// <list type="number">
	/// <item>Movie fragments after samples in moov (a hybrid file, ffmpeg's <c>frag_keyframe</c>): mdhd and mvhd cover
	/// only the moov samples, so the duration is theirs plus the fragments' (ISO/IEC 14496-12 §8.8.2: without mehd
	/// the overall duration is found from the fragments). ffprobe reads such a file this way.</item>
	/// <item>An edit list: <paramref name="presentation"/>, the tkhd duration, which is the sum of the edits
	/// (§8.3.2.3) and leaves out the priming the edit skips. ffprobe's stream duration and MediaInfo's audio
	/// duration both report it (an ffmpeg AAC file: tkhd 10.000 s, mdhd 10.031 s).</item>
	/// <item>Otherwise <paramref name="media"/> (mdhd), else <paramref name="movie"/> (mvhd), else the fragments'
	/// sample durations over <paramref name="timescale"/> (the mdhd timescale): a fragmented file often has no
	/// duration in mdhd or mvhd.</item>
	/// </list>
	/// </summary>
	public static TimeSpan Duration (TimeSpan media, TimeSpan movie, FragmentTotals? fragments, uint timescale, TimeSpan presentation, bool moovHasSamples)
	{
		var fragmentDuration = fragments is { Ticks: > 0 } totals && timescale > 0
			? Mp4AudioPropertiesParser.FromSeconds ((double)totals.Ticks / timescale)
			: TimeSpan.Zero;

		if (fragmentDuration > TimeSpan.Zero && moovHasSamples) {
			var moovPart = media > TimeSpan.Zero ? media : movie;
			// Each part fits a TimeSpan; their sum may not, and then it is unknown like any other.
			return Durations.FromSeconds (moovPart.TotalSeconds + fragmentDuration.TotalSeconds);
		}
		if (fragmentDuration == TimeSpan.Zero && presentation > TimeSpan.Zero)
			return presentation;
		if (media > TimeSpan.Zero)
			return media;
		if (movie > TimeSpan.Zero)
			return movie;

		return fragmentDuration;
	}

	/// <summary>
	/// The presentation duration of a track with an edit list: its tkhd duration over the movie timescale
	/// (ISO/IEC 14496-12 §8.3.2.3). Zero when the track has no edit list, the timescale is 0, the box is short, or
	/// the duration is the all-ones value that means unknown.
	/// </summary>
	/// <param name="tkhd">The tkhd box body (version 0 or 1).</param>
	/// <param name="hasEditList">Whether the track holds an edts/elst box.</param>
	/// <param name="movieTimescale">The mvhd timescale, which tkhd durations use.</param>
	public static TimeSpan Presentation (ReadOnlySpan<byte> tkhd, bool hasEditList, uint movieTimescale)
	{
		if (!hasEditList || movieTimescale == 0 || tkhd.Length < 4)
			return TimeSpan.Zero;

		ulong duration;
		bool sixtyFourBits;
		if (tkhd[0] == 1) {
			if (tkhd.Length < 36)
				return TimeSpan.Zero;
			duration = BinaryPrimitives.ReadUInt64BigEndian (tkhd.Slice (28));
			sixtyFourBits = true;
		} else {
			if (tkhd.Length < 24)
				return TimeSpan.Zero;
			duration = BinaryPrimitives.ReadUInt32BigEndian (tkhd.Slice (20));
			sixtyFourBits = false;
		}

		return duration == 0 || Mp4AudioPropertiesParser.IsUnknownDuration (duration, sixtyFourBits)
			? TimeSpan.Zero
			: Mp4AudioPropertiesParser.FromSeconds ((double)duration / movieTimescale);
	}

	/// <summary>
	/// Whether an elst body (version, flags, entry_count, entries) maps anything: an edit list with no entries is the
	/// implicit one-to-one mapping of the whole media (ISO/IEC 14496-12 §8.6.6), so the track lasts its media.
	/// </summary>
	public static bool HasEdits (ReadOnlySpan<byte> elst) =>
		elst.Length >= 8 && BinaryPrimitives.ReadUInt32BigEndian (elst.Slice (4)) > 0;

	/// <summary>Whether an stsz box body lists at least one sample (its sample_count is above 0).</summary>
	public static bool HasSamples (ReadOnlySpan<byte> stsz) =>
		stsz.Length >= 12 && BinaryPrimitives.ReadUInt32BigEndian (stsz.Slice (8)) > 0;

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
