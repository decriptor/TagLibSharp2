// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

namespace TagLibSharp2.Core;

/// <summary>
/// Represents audio stream properties extracted from a media file.
/// </summary>
/// <remarks>
/// <para>
/// This is an immutable value type for optimal performance in batch operations.
/// Being a struct, it avoids heap allocations and provides excellent cache locality.
/// </para>
/// <para>
/// Use <see cref="IsValid"/> to check if properties were successfully extracted.
/// Use the factory methods (<see cref="FromFlac(ulong, int, int, int, long)"/>, <see cref="FromVorbis"/>, etc.)
/// for format-specific construction.
/// </para>
/// </remarks>
/// <param name="Duration">The duration of the audio.</param>
/// <param name="Bitrate">The bitrate in kilobits per second (kbps). 0 if unknown.</param>
/// <param name="SampleRate">The sample rate in Hertz (Hz). 0 if unknown.</param>
/// <param name="BitsPerSample">The bits per sample. 0 for lossy formats.</param>
/// <param name="Channels">The number of audio channels. 0 if unknown.</param>
/// <param name="Codec">The codec name (e.g., "FLAC", "Vorbis", "MP3").</param>
public readonly record struct AudioProperties (
	TimeSpan Duration,
	int Bitrate,
	int SampleRate,
	int BitsPerSample,
	int Channels,
	string? Codec = null) : IMediaProperties
{
	/// <summary>
	/// Gets a value indicating whether this instance contains valid audio properties.
	/// </summary>
	/// <remarks>
	/// Returns true if at least duration and sample rate are non-zero.
	/// </remarks>
	public bool IsValid => Duration > TimeSpan.Zero && SampleRate > 0;

	/// <summary>
	/// Gets an empty instance with no audio properties.
	/// </summary>
	public static AudioProperties Empty => default;

	/// <summary>
	/// Creates audio properties from FLAC stream info, without a bitrate.
	/// </summary>
	/// <param name="totalSamples">The total number of audio samples.</param>
	/// <param name="sampleRate">The sample rate in Hz.</param>
	/// <param name="bitsPerSample">The bits per sample.</param>
	/// <param name="channels">The number of audio channels.</param>
	/// <returns>A new <see cref="AudioProperties"/> instance.</returns>
	/// <remarks>
	/// STREAMINFO does not say how many bytes the frames take, so the bitrate is 0, unknown. Pass the length of the
	/// audio to <see cref="FromFlac(ulong, int, int, int, long)"/> for it. Before 0.8.0 this returned the rate of the
	/// uncompressed PCM (sample rate × bits × channels), which is not the stream's (#321).
	/// </remarks>
	[Obsolete ("Returns a bitrate of 0: it is not told the length of the audio. Use FromFlac (totalSamples, sampleRate, bitsPerSample, channels, audioBytes), passing 0 for audioBytes when it is unknown.")]
	public static AudioProperties FromFlac (
		ulong totalSamples,
		int sampleRate,
		int bitsPerSample,
		int channels) =>
		FromFlac (totalSamples, sampleRate, bitsPerSample, channels, 0);

	/// <summary>
	/// Creates audio properties from FLAC stream info and the length of the audio.
	/// </summary>
	/// <param name="totalSamples">The total number of audio samples.</param>
	/// <param name="sampleRate">The sample rate in Hz.</param>
	/// <param name="bitsPerSample">The bits per sample.</param>
	/// <param name="channels">The number of audio channels.</param>
	/// <param name="audioBytes">
	/// The length in bytes of the audio: the frames (RFC 9639 §9). <c>FlacFile</c> passes every byte after the
	/// metadata blocks, which counts a tag appended after the frames (an ID3v1 or APEv2 tag) as well. 0 or less when
	/// unknown.
	/// </param>
	/// <returns>A new <see cref="AudioProperties"/> instance.</returns>
	/// <remarks>
	/// The bitrate is the rate of the compressed stream: <paramref name="audioBytes"/> × 8 ×
	/// <paramref name="sampleRate"/> ÷ <paramref name="totalSamples"/>, in whole kilobits per second, rounded down. It is
	/// 0, unknown, when any of the three is 0 or less, and when it is more than an <c>int</c> holds.
	/// </remarks>
	public static AudioProperties FromFlac (
		ulong totalSamples,
		int sampleRate,
		int bitsPerSample,
		int channels,
		long audioBytes)
	{
		var duration = sampleRate > 0
			? Durations.FromSeconds ((double)totalSamples / sampleRate)
			: TimeSpan.Zero;

		// From the sample count and the rate, in integers, not from the duration: that is rounded to ticks (and to
		// milliseconds on older runtimes), and 75 bytes over 16 samples at 192 kHz read 7,202 kbps for 7,200.
		var bitrate = Rates.Kbps (audioBytes, totalSamples, sampleRate);

		return new AudioProperties (duration, bitrate, sampleRate, bitsPerSample, channels, "FLAC");
	}

	/// <summary>
	/// Creates audio properties from Vorbis identification header.
	/// </summary>
	/// <param name="totalSamples">The total number of audio samples (from granule position).</param>
	/// <param name="sampleRate">The sample rate in Hz.</param>
	/// <param name="channels">The number of audio channels.</param>
	/// <param name="bitrateNominal">The nominal bitrate from Vorbis header (0 if VBR).</param>
	/// <returns>A new <see cref="AudioProperties"/> instance.</returns>
	public static AudioProperties FromVorbis (
		ulong totalSamples,
		int sampleRate,
		int channels,
		int bitrateNominal)
	{
		var duration = sampleRate > 0
			? Durations.FromSeconds ((double)totalSamples / sampleRate)
			: TimeSpan.Zero;

		// Use nominal bitrate if available, otherwise 0 (VBR without average)
		var bitrate = bitrateNominal > 0 ? bitrateNominal / 1000 : 0;

		return new AudioProperties (duration, bitrate, sampleRate, 0, channels, "Vorbis");
	}

	/// <summary>
	/// Creates audio properties from Opus identification header.
	/// </summary>
	/// <param name="granulePosition">The granule position from the last page (at 48kHz).</param>
	/// <param name="preSkip">The pre-skip samples to subtract.</param>
	/// <param name="inputSampleRate">The original input sample rate (informational).</param>
	/// <param name="channels">The number of audio channels.</param>
	/// <param name="fileSize">The length in bytes of the Opus audio pages for the bitrate calculation. The OpusHead and OpusTags packets (RFC 7845 §3) and the tags they hold are not audio.</param>
	/// <returns>A new <see cref="AudioProperties"/> instance.</returns>
	/// <remarks>
	/// Opus always outputs at 48kHz regardless of the input sample rate.
	/// The inputSampleRate is stored for informational purposes only.
	/// </remarks>
	public static AudioProperties FromOpus (
		ulong granulePosition,
		ushort preSkip,
		uint inputSampleRate,
		int channels,
		long fileSize)
	{
		// Opus always outputs at 48kHz
		const int OutputSampleRate = 48000;

		// Subtract pre-skip for accurate sample count
		var totalSamples = granulePosition > preSkip ? granulePosition - preSkip : 0;

		var duration = totalSamples > 0
			? Durations.FromSeconds ((double)totalSamples / OutputSampleRate)
			: TimeSpan.Zero;

		// Calculate bitrate from the audio length and duration
		var bitrate = duration.TotalSeconds > 0
			? Rates.Kbps (fileSize * 8 / duration.TotalSeconds)
			: 0;

		return new AudioProperties (duration, bitrate, OutputSampleRate, 0, channels, "Opus");
	}

	/// <summary>
	/// Creates audio properties from DSF file information.
	/// </summary>
	/// <param name="duration">The audio duration.</param>
	/// <param name="sampleRate">The sample rate in Hz (e.g., 2822400 for DSD64).</param>
	/// <param name="channels">The number of audio channels.</param>
	/// <returns>A new <see cref="AudioProperties"/> instance.</returns>
	/// <remarks>
	/// DSD always uses 1 bit per sample. Bitrate is calculated as:
	/// sampleRate * channels / 1000 (since 1 bit per sample).
	/// </remarks>
	public static AudioProperties FromDsf (
		TimeSpan duration,
		int sampleRate,
		int channels)
	{
		// DSD bitrate: sampleRate * 1 bit * channels / 1000
		// Use long arithmetic to prevent overflow with high sample rates + many channels
		var bitrate = sampleRate > 0 ? Rates.Kbps ((long)sampleRate * channels) : 0;

		return new AudioProperties (duration, bitrate, sampleRate, 1, channels, "DSD");
	}

	/// <summary>
	/// Creates audio properties from DFF file information.
	/// </summary>
	/// <param name="duration">The audio duration.</param>
	/// <param name="sampleRate">The sample rate in Hz (e.g., 2822400 for DSD64).</param>
	/// <param name="channels">The number of audio channels.</param>
	/// <param name="isDst">True if the audio uses DST compression.</param>
	/// <returns>A new <see cref="AudioProperties"/> instance.</returns>
	/// <remarks>
	/// DFF uses DSD audio (1 bit per sample), optionally with DST compression.
	/// Bitrate is calculated as: sampleRate * channels / 1000.
	/// </remarks>
	public static AudioProperties FromDff (
		TimeSpan duration,
		int sampleRate,
		int channels,
		bool isDst = false)
	{
		// DSD bitrate: sampleRate * 1 bit * channels / 1000
		// Use long arithmetic to prevent overflow with high sample rates + many channels
		var bitrate = sampleRate > 0 ? Rates.Kbps ((long)sampleRate * channels) : 0;
		var codec = isDst ? "DST" : "DSD";

		return new AudioProperties (duration, bitrate, sampleRate, 1, channels, codec);
	}

	/// <inheritdoc/>
	public override string ToString ()
	{
		var parts = new List<string> ();

		if (Duration > TimeSpan.Zero)
			parts.Add ($"{Duration:mm\\:ss}");
		if (Bitrate > 0)
			parts.Add ($"{Bitrate}kbps");
		if (SampleRate > 0)
			parts.Add ($"{SampleRate}Hz");
		if (BitsPerSample > 0)
			parts.Add ($"{BitsPerSample}bit");
		if (Channels > 0)
			parts.Add (Channels == 1 ? "Mono" : Channels == 2 ? "Stereo" : $"{Channels}ch");
		if (!string.IsNullOrEmpty (Codec))
			parts.Add (Codec!);

		return parts.Count > 0 ? string.Join (", ", parts) : "No audio properties";
	}
}
