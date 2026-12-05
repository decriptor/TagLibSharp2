// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Musepack;

namespace TagLibSharp2.Tests.Musepack;

/// <summary>
/// An SV8 packet is a 2-byte key, its size as a variable-length integer (7 bits a byte, high bit set on every byte but
/// the last), then the payload; the size counts the key and the size field (Musepack SV8 specification, "Packet").
/// A packet of 128 bytes or more takes a size of two bytes or more.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Musepack")]
public sealed class MusepackSv8PacketSizeTests
{
	[TestMethod]
	public void StreamHeader_AfterAPacketWithATwoByteSize_IsRead ()
	{
		// RG packet: key, size 200 as the varint 0x81 0x48 (1 * 128 + 72), 196 payload bytes.
		byte[] replayGain = [(byte)'R', (byte)'G', 0x81, 0x48, .. new byte[196]];
		// SH payload: CRC (4), version 8, sample count 48000 (0x82 0xF7 0x00), silence 0, then frequency index 1
		// (48000 Hz) in the top 3 bits and channels minus 1 = 0 (mono) in the top 4 bits of the next byte.
		byte[] payload = [0, 0, 0, 0, 8, 0x82, 0xF7, 0x00, 0, 1 << 5, 0];
		byte[] streamHeader = [(byte)'S', (byte)'H', (byte)(3 + payload.Length), .. payload];
		byte[] file = [.. "MPCK"u8, .. replayGain, .. streamHeader, (byte)'S', (byte)'E', 3];

		var read = MusepackFile.Read (file).File!;

		Assert.AreEqual (48000, read.SampleRate);
		Assert.AreEqual (1, read.Channels);
	}
}
