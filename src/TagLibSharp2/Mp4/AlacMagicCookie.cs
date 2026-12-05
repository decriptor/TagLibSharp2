// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Core;

namespace TagLibSharp2.Mp4;

/// <summary>
/// Parses the ALAC (Apple Lossless Audio Codec) magic cookie.
/// </summary>
/// <remarks>
/// <para>
/// In MP4/M4A the cookie is the body of the 'alac' box inside the 'alac' AudioSampleEntry. The box is a
/// full box: 4 bytes of version and flags, then the 24-byte ALACSpecificConfig. QuickTime-style files
/// carry the same 'alac' box inside a 'wave' box that also holds an 'frma' box.
/// </para>
/// <para>
/// Box body (offsets from the start of the body):
/// - 0 (4): version and flags (0)
/// - 4 (4): frameLength (samples per frame, typically 4096)
/// - 8 (1): compatibleVersion (0)
/// - 9 (1): bitDepth (16, 20, 24, 32)
/// - 10 (1): pb (rice history mult, 40)
/// - 11 (1): mb (rice initial history, 10)
/// - 12 (1): kb (rice parameter limit, 14)
/// - 13 (1): numChannels (1-8)
/// - 14 (2): maxRun (255)
/// - 16 (4): maxFrameBytes (0 = unknown)
/// - 20 (4): avgBitRate in bits per second (0 = unknown)
/// - 24 (4): sampleRate in Hz
/// </para>
/// <para>
/// Reference: Apple's ALAC magic cookie description (ALACSpecificConfig).
/// </para>
/// </remarks>
internal static class AlacMagicCookie
{
	/// <summary>The size of the version and flags that start the 'alac' box body.</summary>
	public const int VersionFlagsSize = 4;

	/// <summary>The size of the ALACSpecificConfig.</summary>
	public const int ConfigSize = 24;

	/// <summary>
	/// The minimum size of an 'alac' box body: version and flags plus the ALACSpecificConfig.
	/// </summary>
	public const int MinCookieSize = VersionFlagsSize + ConfigSize;

	/// <summary>
	/// Parses the body of an 'alac' box (version and flags, then the ALACSpecificConfig).
	/// </summary>
	/// <param name="data">The box body. Bytes after the config (such as a channel layout) are ignored.</param>
	/// <returns>The parsed configuration, or null if the body is too short or a field is invalid.</returns>
	public static AlacConfig? Parse (ReadOnlySpan<byte> data)
	{
		if (data.Length < MinCookieSize)
			return null;

		return ParseSpecificConfig (data.Slice (VersionFlagsSize));
	}

	/// <summary>
	/// Finds the 'alac' box among the boxes that follow an 'alac' AudioSampleEntry's fields, directly or inside
	/// the QuickTime 'wave' box, and parses it.
	/// </summary>
	/// <returns>The parsed configuration, or null if there is no usable cookie.</returns>
	public static AlacConfig? ParseEntryBoxes (ReadOnlySpan<byte> boxes)
	{
		var cookie = Mp4AudioPropertiesParser.FindBox (boxes, "alac");
		if (cookie.IsEmpty)
			cookie = Mp4AudioPropertiesParser.FindBox (Mp4AudioPropertiesParser.FindBox (boxes, "wave"), "alac");

		return Parse (cookie);
	}

	/// <summary>
	/// Parses an ALACSpecificConfig (the 24 bytes without the version and flags).
	/// </summary>
	public static AlacConfig? ParseSpecificConfig (ReadOnlySpan<byte> config)
	{
		if (config.Length < ConfigSize)
			return null;

		var sampleSize = config[5];
		if (sampleSize != 16 && sampleSize != 20 && sampleSize != 24 && sampleSize != 32)
			return null;

		var channels = config[9];
		if (channels < 1 || channels > 8)
			return null;

		var avgBitrate = BinaryPrimitives.ReadUInt32BigEndian (config.Slice (16, 4));
		var sampleRate = BinaryPrimitives.ReadUInt32BigEndian (config.Slice (20, 4));

		return new AlacConfig {
			SampleSize = sampleSize,
			Channels = channels,
			AvgBitrate = avgBitrate,
			SampleRate = Rates.SampleRate (sampleRate)
		};
	}
}

/// <summary>
/// Represents the parsed configuration from an ALAC magic cookie.
/// </summary>
internal struct AlacConfig
{
	/// <summary>
	/// Gets the sample size in bits (16, 20, 24, or 32).
	/// </summary>
	public int SampleSize { get; set; }

	/// <summary>
	/// Gets the number of audio channels (1-8).
	/// </summary>
	public int Channels { get; set; }

	/// <summary>
	/// Gets the average bitrate in bits per second (0 if unknown).
	/// </summary>
	public uint AvgBitrate { get; set; }

	/// <summary>
	/// Gets the sample rate in Hz.
	/// </summary>
	public int SampleRate { get; set; }
}
