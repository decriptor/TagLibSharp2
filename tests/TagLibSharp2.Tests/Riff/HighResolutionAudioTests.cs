// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Riff;

namespace TagLibSharp2.Tests.Riff;

/// <summary>
/// Tests for high-resolution WAV audio format support.
/// Validates WAVEFORMATEXTENSIBLE parsing for high sample rates and surround sound.
/// </summary>
/// <remarks>
/// Added per audiophile review recommendation to validate edge cases
/// at extreme audio resolutions before v0.5.0 release.
/// </remarks>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("HighResolution")]
public class HighResolutionAudioTests
{
	[TestMethod]
	public void Wav_51Surround_ChannelMask_ParsesCorrectly ()
	{
		// Arrange - 5.1 surround (FL, FR, FC, LFE, BL, BR)
		const uint channelMask51 =
			WavChannelMask.FrontLeft |
			WavChannelMask.FrontRight |
			WavChannelMask.FrontCenter |
			WavChannelMask.LowFrequency |
			WavChannelMask.BackLeft |
			WavChannelMask.BackRight;

		var fmtData = TestBuilders.Wav.ExtensiblePayload (
			channels: 6,
			sampleRate: 48000,
			bitsPerSample: 24,
			validBitsPerSample: 24,
			channelMask: channelMask51,
			subFormat: WavSubFormat.Pcm);

		// Act
		var extended = WavAudioPropertiesParser.ParseExtended (fmtData);

		// Assert
		Assert.IsNotNull (extended);
		Assert.AreEqual (6, extended.Value.Channels);
		Assert.AreEqual (48000, extended.Value.SampleRate);
		Assert.AreEqual (24, extended.Value.BitsPerSample);
		Assert.AreEqual (channelMask51, extended.Value.ChannelMask);
		Assert.AreEqual (WavSubFormat.Pcm, extended.Value.SubFormat);
	}

	[TestMethod]
	public void Wav_71Surround_ChannelMask_ParsesCorrectly ()
	{
		// Arrange - 7.1 surround (FL, FR, FC, LFE, BL, BR, SL, SR)
		const uint channelMask71 =
			WavChannelMask.FrontLeft |
			WavChannelMask.FrontRight |
			WavChannelMask.FrontCenter |
			WavChannelMask.LowFrequency |
			WavChannelMask.BackLeft |
			WavChannelMask.BackRight |
			WavChannelMask.SideLeft |
			WavChannelMask.SideRight;

		var fmtData = TestBuilders.Wav.ExtensiblePayload (
			channels: 8,
			sampleRate: 48000,
			bitsPerSample: 24,
			validBitsPerSample: 24,
			channelMask: channelMask71,
			subFormat: WavSubFormat.Pcm);

		// Act
		var extended = WavAudioPropertiesParser.ParseExtended (fmtData);

		// Assert
		Assert.IsNotNull (extended);
		Assert.AreEqual (8, extended.Value.Channels);
		Assert.AreEqual (channelMask71, extended.Value.ChannelMask);
	}

	[TestMethod]
	public void Wav_24bit192kHz_ParsesCorrectly ()
	{
		// Arrange - 24-bit/192kHz stereo WAV (high-res PCM)
		var fmtData = TestBuilders.Wav.ExtensiblePayload (
			channels: 2,
			sampleRate: 192000,
			bitsPerSample: 24,
			validBitsPerSample: 24,
			channelMask: WavChannelMask.FrontLeft | WavChannelMask.FrontRight,
			subFormat: WavSubFormat.Pcm);

		// Act
		var extended = WavAudioPropertiesParser.ParseExtended (fmtData);

		// Assert
		Assert.IsNotNull (extended);
		Assert.AreEqual (192000, extended.Value.SampleRate);
		Assert.AreEqual (24, extended.Value.BitsPerSample);
		Assert.AreEqual (24, extended.Value.ValidBitsPerSample);
	}

	[TestMethod]
	public void Wav_32bitFloat_ParsesCorrectly ()
	{
		// Arrange - 32-bit IEEE float (common in DAWs)
		var fmtData = TestBuilders.Wav.ExtensiblePayload (
			channels: 2,
			sampleRate: 96000,
			bitsPerSample: 32,
			validBitsPerSample: 32,
			channelMask: WavChannelMask.FrontLeft | WavChannelMask.FrontRight,
			subFormat: WavSubFormat.IeeeFloat);

		// Act
		var extended = WavAudioPropertiesParser.ParseExtended (fmtData);

		// Assert
		Assert.IsNotNull (extended);
		Assert.AreEqual (32, extended.Value.BitsPerSample);
		Assert.AreEqual (WavSubFormat.IeeeFloat, extended.Value.SubFormat);
	}
}
