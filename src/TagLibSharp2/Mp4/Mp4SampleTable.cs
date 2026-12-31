// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Core;

namespace TagLibSharp2.Mp4;

/// <summary>
/// The measured bitrate of a track from its sample sizes (ISO/IEC 14496-12 §8.7.3, stsz or stz2).
/// </summary>
internal static class Mp4SampleTable
{
	/// <summary>
	/// The total size of the samples a sample size box lists: stsz (§8.7.3.2) or, when <paramref name="compact"/>,
	/// stz2 (§8.7.3.3). A constant sample size is multiplied by the count; a table is summed in place, with no
	/// allocation, and only when it holds every entry it declares.
	/// </summary>
	/// <param name="sizeBox">The stsz or stz2 box body: version and flags, sample_size (stsz) or field_size (stz2), sample_count, then the sizes.</param>
	/// <param name="compact">Whether <paramref name="sizeBox"/> is an stz2 body.</param>
	/// <param name="limit">The bytes present: a total above it cannot be the size of real samples.</param>
	/// <param name="total">The total size in bytes, when this returns true.</param>
	/// <returns>
	/// False when the box is cut short, a count does not fit, an stz2 field size is not 4, 8 or 16, or the total
	/// exceeds <paramref name="limit"/>. A box of no samples totals 0.
	/// </returns>
	public static bool TryTotalSampleSize (ReadOnlySpan<byte> sizeBox, bool compact, long limit, out long total)
	{
		total = 0;
		return Mp4SampleSizes.TryRead (sizeBox, compact, out var sizes) && sizes.TrySum (0, sizes.Count, out total, limit);
	}

	/// <summary>
	/// The bitrate in kbps of a track from its sample bytes over <paramref name="duration"/>: the stsz or stz2 sizes
	/// plus the sizes in <paramref name="fragments"/>. <paramref name="fallbackBitsPerSecond"/> (what the codec
	/// declares) is the answer when there are no sample bytes or the duration is not positive.
	/// </summary>
	/// <param name="sizeBox">The stsz or stz2 box body, or empty.</param>
	/// <param name="compact">Whether <paramref name="sizeBox"/> is an stz2 body.</param>
	/// <param name="fragments">The track's movie fragment totals, or null.</param>
	/// <param name="limit">The bytes present.</param>
	/// <param name="duration">The track's duration (see <see cref="Duration"/>).</param>
	/// <param name="fallbackBitsPerSecond">The codec's declared bitrate, or 0.</param>
	public static int Kbps (ReadOnlySpan<byte> sizeBox, bool compact, FragmentTotals? fragments, long limit, TimeSpan duration, long fallbackBitsPerSecond)
	{
		var fallback = Rates.Kbps (fallbackBitsPerSecond);
		if (duration <= TimeSpan.Zero)
			return fallback;

		// Sample sizes that claim more bytes than the file holds, in the table or with the fragments, are no measure of
		// the audio, and neither are the fragments alone when the table declares samples it does not hold: the header's
		// duration may cover those samples too. The declared bitrate is the answer then.
		long bytes = 0;
		if (TryTotalSampleSize (sizeBox, compact, limit, out var tableBytes))
			bytes = tableBytes;
		else if (HasSamples (sizeBox))
			return fallback;

		if (fragments is { } totals) {
			if (bytes > limit - totals.Bytes)
				return fallback;
			bytes += totals.Bytes;
		}

		return bytes > 0 ? Rates.Kbps (bytes * 8 / duration.TotalSeconds) : fallback;
	}

	/// <summary>
	/// The sample size box of an stbl: its stsz, else its stz2 (§8.7.3: a track has one or the other), else null.
	/// </summary>
	public static Mp4Box? SizeBox (Mp4Box? stbl) => stbl?.FindChild ("stsz") ?? stbl?.FindChild ("stz2");

	/// <summary>Whether <paramref name="sizeBox"/> (see <see cref="SizeBox"/>) is the compact stz2.</summary>
	public static bool IsCompact (Mp4Box? sizeBox) => sizeBox?.Type == "stz2";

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

	/// <summary>
	/// Whether a sample size box (see <see cref="SizeBox"/>) reads and lists at least one sample: moov then holds
	/// samples, and a fragmented file is a hybrid whose fragments come after them (<see cref="Duration"/>). A count
	/// alone does not say so: an stz2 of a field size the standard does not allow, or a table of either box shorter
	/// than its count, lists nothing that can be read (<see cref="Mp4SampleSizes"/>).
	/// </summary>
	public static bool ListsSamples (Mp4Box? sizeBox) =>
		sizeBox is not null && Mp4SampleSizes.TryRead (sizeBox.Content, IsCompact (sizeBox), out var sizes) && sizes.Count > 0;

	/// <summary>
	/// Whether an stsz or stz2 box body declares at least one sample: sample_count is the third 32-bit word of both
	/// (§8.7.3.2, §8.7.3.3), and is above 0.
	/// </summary>
	public static bool HasSamples (ReadOnlySpan<byte> sizeBox) =>
		sizeBox.Length >= 12 && BinaryPrimitives.ReadUInt32BigEndian (sizeBox.Slice (8)) > 0;

	/// <summary>The track_ID of a tkhd box body (version 0 or 1), or null when the box is too short.</summary>
	public static uint? TrackId (ReadOnlySpan<byte> tkhd)
	{
		if (tkhd.Length < 4)
			return null;

		var at = tkhd[0] == 1 ? 20 : 12;
		return tkhd.Length < at + 4 ? null : BinaryPrimitives.ReadUInt32BigEndian (tkhd.Slice (at));
	}

	/// <summary>
	/// The trex defaults (sample duration and size) for <paramref name="trackId"/> among the children of an mvex:
	/// those of the last trex that names the track, or 0 when none does.
	/// </summary>
	public static (uint Duration, uint Size) TrexDefaults (IReadOnlyList<Mp4Box> mvexChildren, uint trackId)
	{
		uint defaultDuration = 0;
		uint defaultSize = 0;
		foreach (var trex in mvexChildren) {
			if (trex.Type == "trex")
				ApplyTrex (trex.Data.Span, trackId, ref defaultDuration, ref defaultSize);
		}

		return (defaultDuration, defaultSize);
	}

	/// <summary>The trex defaults (sample duration and size) of a trex box body that names <paramref name="trackId"/>.</summary>
	static void ApplyTrex (ReadOnlySpan<byte> trex, uint trackId, ref uint defaultDuration, ref uint defaultSize)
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

/// <summary>
/// The sample sizes of an stbl (ISO/IEC 14496-12 §8.7.3): stsz (§8.7.3.2), a constant or one 32-bit entry per
/// sample, or stz2 (§8.7.3.3), entries of 4, 8, or 16 bits (4-bit entries two to a byte, high nibble first). The
/// bitrate and the chapter code that measures a track's media read both boxes through it. The read of a chapter track
/// reads an stz2 through it, and an stsz by itself, taking the entries a short table does hold. Nothing is copied:
/// the entries are read in place.
/// </summary>
internal readonly ref struct Mp4SampleSizes
{
	readonly ReadOnlySpan<byte> _entries;
	readonly uint _constant;
	readonly int _bits;

	Mp4SampleSizes (ReadOnlySpan<byte> entries, uint constant, int bits, long count)
	{
		_entries = entries;
		_constant = constant;
		_bits = bits;
		Count = count;
	}

	/// <summary>The sample_count the box declares. A table holds every one of them.</summary>
	public long Count { get; }

	/// <summary>The sizes of <paramref name="stbl"/>: its stsz, else its stz2. False when it has neither or the one it has does not read.</summary>
	public static bool TryRead (Mp4Box stbl, out Mp4SampleSizes sizes)
	{
		var box = Mp4SampleTable.SizeBox (stbl);
		if (box is not null)
			return TryRead (box.Content, Mp4SampleTable.IsCompact (box), out sizes);

		sizes = default;
		return false;
	}

	/// <summary>
	/// The sizes of an stsz body or, when <paramref name="compact"/>, an stz2 body. False when the body is shorter
	/// than its 12-byte header, a table is shorter than its sample_count, or an stz2 field_size is not 4, 8 or 16.
	/// </summary>
	public static bool TryRead (ReadOnlySpan<byte> body, bool compact, out Mp4SampleSizes sizes)
	{
		sizes = default;
		if (body.Length < 12)
			return false;

		var count = BinaryPrimitives.ReadUInt32BigEndian (body.Slice (8));
		if (!compact) {
			var constant = BinaryPrimitives.ReadUInt32BigEndian (body.Slice (4));
			if (constant == 0 && count > (ulong)(body.Length - 12) / 4)
				return false;
			sizes = new Mp4SampleSizes (body.Slice (12), constant, 32, count);
			return true;
		}

		// stz2: 24 reserved bits, then the 8-bit field_size.
		var bits = body[7];
		if (bits is not (4 or 8 or 16) || ((ulong)count * bits + 7) / 8 > (ulong)(body.Length - 12))
			return false;
		sizes = new Mp4SampleSizes (body.Slice (12), 0, bits, count);
		return true;
	}

	/// <summary>The size of sample <paramref name="index"/>, from 0 and below <see cref="Count"/>.</summary>
	public uint this[long index] => _constant != 0
		? _constant
		: _bits switch {
			32 => BinaryPrimitives.ReadUInt32BigEndian (_entries.Slice ((int)(index * 4))),
			16 => BinaryPrimitives.ReadUInt16BigEndian (_entries.Slice ((int)(index * 2))),
			8 => _entries[(int)index],
			_ => (uint)((index & 1) == 0 ? _entries[(int)(index / 2)] >> 4 : _entries[(int)(index / 2)] & 0x0F),
		};

	/// <summary>
	/// The total size of <paramref name="count"/> samples from <paramref name="first"/>; false when it passes
	/// <paramref name="limit"/>.
	/// </summary>
	public bool TrySum (long first, long count, out long total, long limit = long.MaxValue)
	{
		total = 0;
		if (count <= 0)
			return true;

		if (_constant != 0) {
			if (count > limit / _constant)
				return false;
			total = count * _constant;
			return true;
		}

		for (var i = first; i < first + count; i++) {
			long size = this[i];
			if (total > limit - size)
				return false;
			total += size;
		}

		return true;
	}
}
