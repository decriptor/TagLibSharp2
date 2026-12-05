// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Core;

namespace TagLibSharp2.Mp4;

/// <summary>
/// Parses audio properties from MP4/M4A files.
/// </summary>
/// <remarks>
/// <para>
/// Extracts duration, sample rate, channel count, bit depth, bitrate,
/// and codec information from the MP4 container structure.
/// </para>
/// <para>
/// Navigation paths:
/// - Duration: moov → mvhd (movie header) or moov → trak → mdia → mdhd (media header)
/// - Sample rate: moov → trak → mdia → minf → stbl → stsd → mp4a/alac → codec-specific box
/// - Channels: AudioSampleEntry or codec-specific configuration
/// - Bitrate: the sample bytes (stsz) over the duration; esds (AAC) or the alac magic cookie when there is no sample table
/// </para>
/// <para>
/// Reference: ISO/IEC 14496-12 (ISO Base Media File Format), ISO/IEC 14496-14 (MP4 File Format)
/// </para>
/// </remarks>
public static class Mp4AudioPropertiesParser
{
	/// <summary>
	/// Parses audio properties from MP4 file data.
	/// </summary>
	/// <param name="data">The complete MP4 file data.</param>
	/// <returns>Audio properties, or AudioProperties.Empty if parsing failed.</returns>
	public static AudioProperties Parse (ReadOnlySpan<byte> data)
	{
		// Find moov box
		var moovBox = FindBox (data, "moov");
		if (moovBox.IsEmpty)
			return AudioProperties.Empty;

		// Extract duration from mvhd
		var mvhdBox = FindBox (moovBox, "mvhd");
		var duration = TimeSpan.Zero;
		if (!mvhdBox.IsEmpty) {
			duration = ParseMvhdDuration (mvhdBox);
		}

		// Find first audio track
		var audioTrack = FindFirstAudioTrack (moovBox);
		if (audioTrack.IsEmpty)
			return AudioProperties.Empty;

		// Parse media header for more accurate duration and timescale
		var mediaDuration = TimeSpan.Zero;
		var mediaTimescale = 0u;
		var mdiaBox = FindBox (audioTrack, "mdia");
		if (!mdiaBox.IsEmpty) {
			var mdhdBox = FindBox (mdiaBox, "mdhd");
			if (!mdhdBox.IsEmpty) {
				mediaDuration = ParseMdhdDuration (mdhdBox);
				mediaTimescale = MdhdTimescale (mdhdBox);
			}
		}

		// One duration for the property and the bitrate: mdhd, else mvhd, else the movie fragments' sample durations
		var fragments = FragmentSamples (data, moovBox, audioTrack);
		duration = Mp4SampleTable.Duration (mediaDuration > TimeSpan.Zero ? mediaDuration : duration, TimeSpan.Zero, fragments, mediaTimescale);

		// Navigate to sample description
		var minfBox = FindBox (mdiaBox, "minf");
		var stblBox = FindBox (minfBox, "stbl");
		var stsdBox = FindBox (stblBox, "stsd");

		if (stsdBox.IsEmpty)
			return new AudioProperties (duration, 0, 0, 0, 0, null);

		// Parse sample description to get codec and properties
		var properties = ParseSampleDescription (stsdBox, duration);

		// The bitrate is the sample bytes over the duration; the codec's declared value is the fallback
		properties = properties with { Bitrate = Mp4SampleTable.Kbps (FindBox (stblBox, "stsz"), fragments, data.Length, duration, properties.Bitrate * 1000L) };

		return properties;
	}

	/// <summary>The media timescale of an mdhd box body, or 0 when the box is too short.</summary>
	static uint MdhdTimescale (ReadOnlySpan<byte> mdhd) => mdhd.Length switch {
		>= 24 when mdhd[0] == 0 => BinaryPrimitives.ReadUInt32BigEndian (mdhd.Slice (12, 4)),
		>= 36 when mdhd[0] == 1 => BinaryPrimitives.ReadUInt32BigEndian (mdhd.Slice (20, 4)),
		_ => 0
	};

	/// <summary>
	/// The sample bytes and durations of <paramref name="audioTrack"/> in the file's movie fragments, or null: the
	/// same walk as <c>Mp4File</c> (<see cref="Mp4SampleTable.FragmentSamples"/>), over the top-level moof boxes.
	/// </summary>
	static Mp4SampleTable.FragmentTotals? FragmentSamples (ReadOnlySpan<byte> data, ReadOnlySpan<byte> moov, ReadOnlySpan<byte> audioTrack)
	{
		var mvex = FindBox (moov, "mvex");
		if (mvex.IsEmpty || Mp4SampleTable.TrackId (FindBox (audioTrack, "tkhd")) is not uint trackId)
			return null;

		uint defaultDuration = 0;
		uint defaultSize = 0;
		for (var at = 0; TryReadBoxHeader (mvex, at, out var headerSize, out var size); at += size) {
			if (mvex.Slice (at + 4, 4).SequenceEqual ("trex"u8))
				Mp4SampleTable.ApplyTrex (mvex.Slice (at + headerSize, size - headerSize), trackId, ref defaultDuration, ref defaultSize);
		}

		var moofs = new List<Mp4Box> ();
		for (var at = 0; TryReadBoxHeader (data, at, out _, out var size); at += size) {
			if (data.Slice (at + 4, 4).SequenceEqual ("moof"u8) && Mp4BoxParser.ParseBox (data.Slice (at, size)) is { IsSuccess: true, Box: { } moof })
				moofs.Add (moof);
		}

		return moofs.Count == 0 ? null : Mp4SampleTable.FragmentSamples (moofs, trackId, defaultDuration, defaultSize, data.Length);
	}

	/// <summary>
	/// Finds a box with the specified 4-character code within parent data.
	/// </summary>
	/// <param name="data">The parent box data to search within.</param>
	/// <param name="fourCC">The 4-character box code (e.g., "moov", "trak").</param>
	/// <returns>The box data (excluding header), or empty if not found.</returns>
	internal static ReadOnlySpan<byte> FindBox (ReadOnlySpan<byte> data, string fourCC)
	{
		if (data.Length < 8 || fourCC.Length != 4)
			return ReadOnlySpan<byte>.Empty;

		var targetBytes = System.Text.Encoding.ASCII.GetBytes (fourCC);
		var offset = 0;

		while (TryReadBoxHeader (data, offset, out var headerSize, out var boxSize)) {
			if (data.Slice (offset + 4, 4).SequenceEqual (targetBytes))
				return data.Slice (offset + headerSize, boxSize - headerSize);

			offset += boxSize;
		}

		return ReadOnlySpan<byte>.Empty;
	}

	/// <summary>
	/// Reads the box header at <paramref name="offset"/>. A size of 0 runs to the end of <paramref name="data"/>
	/// and a size of 1 is followed by a 64-bit size (ISO/IEC 14496-12 §4.2).
	/// </summary>
	/// <returns>
	/// False when the header does not fit, or the box is smaller than its header or longer than what is left of
	/// <paramref name="data"/>. <paramref name="boxSize"/> then must not be used.
	/// </returns>
	static bool TryReadBoxHeader (ReadOnlySpan<byte> data, int offset, out int headerSize, out int boxSize)
	{
		headerSize = 8;
		boxSize = 0;
		var remaining = (long)data.Length - offset;
		if (offset < 0 || remaining < 8)
			return false;

		ulong size = BinaryPrimitives.ReadUInt32BigEndian (data.Slice (offset, 4));
		if (size == 1) {
			if (remaining < 16)
				return false;
			size = BinaryPrimitives.ReadUInt64BigEndian (data.Slice (offset + 8, 8));
			headerSize = 16;
		} else if (size == 0) {
			size = (ulong)remaining;
		}

		if (size < (ulong)headerSize || size > (ulong)remaining)
			return false;

		boxSize = (int)size;
		return true;
	}

	/// <summary>
	/// Finds the first audio track in the moov box.
	/// </summary>
	/// <param name="moovData">The moov box data.</param>
	/// <returns>The first audio trak box data, or empty if not found.</returns>
	private static ReadOnlySpan<byte> FindFirstAudioTrack (ReadOnlySpan<byte> moovData)
	{
		var offset = 0;

		// Iterate through all trak boxes
		while (TryReadBoxHeader (moovData, offset, out var headerSize, out var boxSize)) {
			// Check if this is a trak box
			if (moovData.Slice (offset + 4, 4).SequenceEqual ("trak"u8)) {
				var trakData = moovData.Slice (offset + headerSize, boxSize - headerSize);

				// Check if this is an audio track by looking for hdlr with 'soun'
				var mdiaBox = FindBox (trakData, "mdia");
				if (!mdiaBox.IsEmpty) {
					var hdlrBox = FindBox (mdiaBox, "hdlr");
					if (!hdlrBox.IsEmpty && hdlrBox.Length >= 12) {
						// hdlr format: version(1) + flags(3) + pre_defined(4) + handler_type(4)
						var handlerType = hdlrBox.Slice (8, 4);
						if (handlerType.SequenceEqual ("soun"u8)) {
							return trakData;
						}
					}
				}
			}

			offset += boxSize;
		}

		return ReadOnlySpan<byte>.Empty;
	}

	/// <summary>
	/// Parses duration from mvhd (movie header) box.
	/// </summary>
	/// <param name="mvhdData">The mvhd box data (after FullBox header).</param>
	/// <returns>The duration, or TimeSpan.Zero if parsing failed.</returns>
	private static TimeSpan ParseMvhdDuration (ReadOnlySpan<byte> mvhdData)
	{
		if (mvhdData.Length < 4)
			return TimeSpan.Zero;

		// FullBox: version(1) + flags(3)
		var version = mvhdData[0];

		if (version == 0) {
			// Version 0: creation_time(4) + modification_time(4) + timescale(4) + duration(4)
			if (mvhdData.Length < 20)
				return TimeSpan.Zero;

			var timescale = BinaryPrimitives.ReadUInt32BigEndian (mvhdData.Slice (12, 4));
			var duration = BinaryPrimitives.ReadUInt32BigEndian (mvhdData.Slice (16, 4));

			if (timescale == 0 || IsUnknownDuration (duration, sixtyFourBits: false))
				return TimeSpan.Zero;

			return FromSeconds ((double)duration / timescale);
		} else if (version == 1) {
			// Version 1: creation_time(8) + modification_time(8) + timescale(4) + duration(8)
			if (mvhdData.Length < 32)
				return TimeSpan.Zero;

			var timescale = BinaryPrimitives.ReadUInt32BigEndian (mvhdData.Slice (20, 4));
			var duration = BinaryPrimitives.ReadUInt64BigEndian (mvhdData.Slice (24, 8));

			if (timescale == 0 || IsUnknownDuration (duration, sixtyFourBits: true))
				return TimeSpan.Zero;

			return FromSeconds ((double)duration / timescale);
		}

		return TimeSpan.Zero;
	}

	/// <summary>
	/// <see cref="Durations.FromSeconds(double)"/>: a version 1 header holds a 64-bit duration, and a small timescale
	/// can put it past <see cref="TimeSpan.MaxValue"/> (ISO 14496-12 §8.2.2), which is unknown (#181).
	/// </summary>
	internal static TimeSpan FromSeconds (double seconds) => Durations.FromSeconds (seconds);

	/// <summary>
	/// Whether an mvhd, tkhd or mdhd duration is the value that means unknown: "If the duration cannot be determined
	/// then duration is set to all 1s" (ISO 14496-12 §8.2.2.3, §8.3.2.3, §8.4.2.3), in 32 bits in version 0 and 64
	/// in version 1 (#183).
	/// </summary>
	internal static bool IsUnknownDuration (ulong duration, bool sixtyFourBits) =>
		duration == (sixtyFourBits ? ulong.MaxValue : uint.MaxValue);

	/// <summary>
	/// Parses duration from mdhd (media header) box.
	/// </summary>
	/// <param name="mdhdData">The mdhd box data (after FullBox header).</param>
	/// <returns>The duration, or TimeSpan.Zero if parsing failed.</returns>
	private static TimeSpan ParseMdhdDuration (ReadOnlySpan<byte> mdhdData)
	{
		if (mdhdData.Length < 4)
			return TimeSpan.Zero;

		var version = mdhdData[0];

		if (version == 0) {
			if (mdhdData.Length < 24)
				return TimeSpan.Zero;

			var timescale = BinaryPrimitives.ReadUInt32BigEndian (mdhdData.Slice (12, 4));
			var duration = BinaryPrimitives.ReadUInt32BigEndian (mdhdData.Slice (16, 4));

			if (timescale == 0 || IsUnknownDuration (duration, sixtyFourBits: false))
				return TimeSpan.Zero;

			return FromSeconds ((double)duration / timescale);
		} else if (version == 1) {
			if (mdhdData.Length < 36)
				return TimeSpan.Zero;

			var timescale = BinaryPrimitives.ReadUInt32BigEndian (mdhdData.Slice (20, 4));
			var duration = BinaryPrimitives.ReadUInt64BigEndian (mdhdData.Slice (24, 8));

			if (timescale == 0 || IsUnknownDuration (duration, sixtyFourBits: true))
				return TimeSpan.Zero;

			return FromSeconds ((double)duration / timescale);
		}

		return TimeSpan.Zero;
	}

	/// <summary>
	/// Parses the sample description box to extract codec and audio properties.
	/// </summary>
	/// <param name="stsdData">The stsd box data.</param>
	/// <param name="duration">The duration from mvhd/mdhd.</param>
	/// <returns>The parsed audio properties.</returns>
	private static AudioProperties ParseSampleDescription (ReadOnlySpan<byte> stsdData, TimeSpan duration)
	{
		if (stsdData.Length < 16)
			return new AudioProperties (duration, 0, 0, 0, 0, null);

		// stsd: version(1) + flags(3) + entry_count(4)
		var entryCount = BinaryPrimitives.ReadUInt32BigEndian (stsdData.Slice (4, 4));
		if (entryCount == 0)
			return new AudioProperties (duration, 0, 0, 0, 0, null);

		var offset = 8;

		// Read first sample entry
		if (offset + 8 > stsdData.Length)
			return new AudioProperties (duration, 0, 0, 0, 0, null);

		var entrySizeRaw = BinaryPrimitives.ReadUInt32BigEndian (stsdData.Slice (offset, 4));
		var entryType = stsdData.Slice (offset + 4, 4);

		if (entrySizeRaw < 8 || entrySizeRaw > (uint)(stsdData.Length - offset))
			return new AudioProperties (duration, 0, 0, 0, 0, null);

		var entrySize = (int)entrySizeRaw;

		var entryData = stsdData.Slice (offset + 8, entrySize - 8);

		// Parse AudioSampleEntry
		// Format: reserved(6) + data_reference_index(2) + reserved(8) + channelcount(2) + samplesize(2) + reserved(4) + samplerate(4)
		if (entryData.Length < 28)
			return new AudioProperties (duration, 0, 0, 0, 0, null);

		var channels = BinaryPrimitives.ReadUInt16BigEndian (entryData.Slice (16, 2));
		var sampleSize = BinaryPrimitives.ReadUInt16BigEndian (entryData.Slice (18, 2));
		var sampleRateFixed = BinaryPrimitives.ReadUInt32BigEndian (entryData.Slice (24, 4));
		var sampleRateFromEntry = (int)(sampleRateFixed >> 16); // 16.16 fixed-point

		// Determine codec type and parse codec-specific configuration
		var codec = System.Text.Encoding.ASCII.GetString (entryType);
		var boxesOffset = AudioSampleEntryBoxesOffset (entryData);
		var codecSpecificData = entryData.Length > boxesOffset ? entryData.Slice (boxesOffset) : ReadOnlySpan<byte>.Empty;

		if (codec is "mp4a" or "aavd") {
			// AAC - look for esds box
			return ParseMp4aEntry (codecSpecificData, duration, channels, sampleSize, sampleRateFromEntry);
		} else if (codec == "alac") {
			// ALAC - look for alac magic cookie
			return ParseAlacEntry (codecSpecificData, duration, channels, sampleSize, sampleRateFromEntry);
		} else {
			// Unknown codec, use basic info
			return new AudioProperties (
				duration,
				0, // No bitrate available
				sampleRateFromEntry,
				sampleSize,
				channels,
				codec);
		}
	}

	/// <summary>
	/// Parses mp4a (AAC) sample entry with esds box.
	/// </summary>
	private static AudioProperties ParseMp4aEntry (
		ReadOnlySpan<byte> data,
		TimeSpan duration,
		int channelsFromEntry,
		int sampleSizeFromEntry,
		int sampleRateFromEntry)
	{
		// Find esds box within mp4a entry
		var esdsBox = FindBox (data, "esds");
		if (esdsBox.IsEmpty) {
			return new AudioProperties (duration, 0, sampleRateFromEntry, sampleSizeFromEntry, channelsFromEntry, "AAC");
		}

		// Parse esds (skip FullBox version/flags - 4 bytes)
		if (esdsBox.Length < 4)
			return new AudioProperties (duration, 0, sampleRateFromEntry, sampleSizeFromEntry, channelsFromEntry, "AAC");

		var esdsConfig = EsdsParser.Parse (esdsBox.Slice (4));
		if (esdsConfig is null)
			return new AudioProperties (duration, 0, sampleRateFromEntry, sampleSizeFromEntry, channelsFromEntry, "AAC");

		var config = esdsConfig.Value;

		// Prefer codec-specific values over AudioSampleEntry values
		var sampleRate = config.SampleRate > 0 ? config.SampleRate : sampleRateFromEntry;
		var channels = config.Channels > 0 ? config.Channels : channelsFromEntry;
		var bitrate = Rates.Kbps ((long)config.AvgBitrate);

		// Determine AAC sub-type from objectTypeIndication
		var codecName = config.ObjectTypeIndication switch {
			0x40 => "AAC-LC",
			0x66 => "AAC Main",
			0x67 => "AAC-LC",
			0x68 => "AAC-SSR",
			0x69 => "AAC-LTP",
			0x6B => "MP3",
			_ => "AAC"
		};

		return new AudioProperties (duration, bitrate, sampleRate, 0, channels, codecName);
	}

	/// <summary>
	/// Parses alac sample entry with magic cookie.
	/// </summary>
	private static AudioProperties ParseAlacEntry (
		ReadOnlySpan<byte> data,
		TimeSpan duration,
		int channelsFromEntry,
		int sampleSizeFromEntry,
		int sampleRateFromEntry)
	{
		// The cookie is the body of an 'alac' box nested in the 'alac' entry (or in its QuickTime 'wave' box)
		var alacConfig = AlacMagicCookie.ParseEntryBoxes (data);
		if (alacConfig is null)
			return new AudioProperties (duration, 0, sampleRateFromEntry, sampleSizeFromEntry, channelsFromEntry, "ALAC");

		var config = alacConfig.Value;
		var bitrate = Rates.Kbps ((long)config.AvgBitrate);

		// Prefer magic cookie values, fall back to AudioSampleEntry values
		var sampleRate = config.SampleRate > 0 ? config.SampleRate : sampleRateFromEntry;
		var channels = config.Channels > 0 ? config.Channels : channelsFromEntry;
		var sampleSize = config.SampleSize > 0 ? config.SampleSize : sampleSizeFromEntry;

		return new AudioProperties (
			duration,
			bitrate,
			sampleRate,
			sampleSize,
			channels,
			"ALAC");
	}

	/// <summary>
	/// Offset within an AudioSampleEntry body (after its 8-byte box header) where child boxes start:
	/// 28 bytes for ISO/IEC 14496-12 §12.2.3 v0, plus 16 bytes for QuickTime Sound Sample Description v1
	/// or 36 bytes for v2 (version stored at bytes 8..9 of the entry body).
	/// </summary>
	internal static int AudioSampleEntryBoxesOffset (ReadOnlySpan<byte> entryBody) =>
		(entryBody.Length >= 10 ? BinaryPrimitives.ReadUInt16BigEndian (entryBody.Slice (8, 2)) : 0) switch {
			1 => 28 + 16,
			2 => 28 + 36,
			_ => 28
		};
}
