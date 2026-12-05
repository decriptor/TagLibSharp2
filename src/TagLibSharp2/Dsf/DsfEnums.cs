// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

#pragma warning disable CA1008 // Enums should have zero value
#pragma warning disable CA1028 // Enum storage should be Int32
#pragma warning disable CA1069 // Enum values should not be duplicated: Surround50/Surround51 keep their numeric values for compatibility

namespace TagLibSharp2.Dsf;

/// <summary>
/// Standard DSD sample rates.
/// </summary>
public enum DsfSampleRate
{
	/// <summary>Unknown or non-standard sample rate.</summary>
	Unknown = 0,

	/// <summary>DSD64 - 2.8224 MHz (64x CD sample rate).</summary>
	DSD64 = 2822400,

	/// <summary>DSD128 - 5.6448 MHz (128x CD sample rate).</summary>
	DSD128 = 5644800,

	/// <summary>DSD256 - 11.2896 MHz (256x CD sample rate).</summary>
	DSD256 = 11289600,

	/// <summary>DSD512 - 22.5792 MHz (512x CD sample rate).</summary>
	DSD512 = 22579200,

	/// <summary>DSD1024 - 45.1584 MHz (1024x CD sample rate).</summary>
	DSD1024 = 45158400
}

/// <summary>
/// DSF channel type identifiers, as defined by the Channel Type field of the DSF File Format
/// Specification v1.01 (fmt chunk, Annotation 1).
/// </summary>
public enum DsfChannelType
{
	/// <summary>Mono (1 channel).</summary>
	Mono = 1,

	/// <summary>Stereo (2 channels: front left, front right).</summary>
	Stereo = 2,

	/// <summary>3 channels (front left, front right, center).</summary>
	ThreeChannels = 3,

	/// <summary>Quad (4 channels: front left, front right, back left, back right).</summary>
	Quad = 4,

	/// <summary>4 channels, 3.1 (front left, front right, center, LFE). Specification value 5.</summary>
	ThreePointOne = 5,

	/// <summary>5 channels, 5.0 surround (front left, front right, center, back left, back right). Specification value 6.</summary>
	FivePointZero = 6,

	/// <summary>6 channels, 5.1 surround (front left, front right, center, LFE, back left, back right). Specification value 7.</summary>
	FivePointOne = 7,

	// The obsolete names come after the names they share a value with: .NET's Enum.ToString gives the first declared
	// name for a value, so (DsfChannelType)5 prints ThreePointOne and 6 prints FivePointZero.

	/// <summary>Value 5 is four channels with an LFE, not 5.0 surround.</summary>
	[Obsolete ("Value 5 is four channels (front left, front right, center, LFE) in the DSF specification. Use ThreePointOne.")]
	Surround50 = 5,

	/// <summary>Value 6 is 5.0 surround (5 channels), not 5.1. For 5.1 (value 7) use FivePointOne.</summary>
	[Obsolete ("Value 6 is 5.0 surround (5 channels) in the DSF specification. Use FivePointZero, or FivePointOne for 5.1 (value 7).")]
	Surround51 = 6
}

/// <summary>
/// DSF format identifiers.
/// </summary>
public enum DsfFormatId
{
	/// <summary>Raw DSD data.</summary>
	DsdRaw = 0
}
