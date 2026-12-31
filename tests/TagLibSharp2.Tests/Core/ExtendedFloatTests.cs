// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;

namespace TagLibSharp2.Tests.Core;

[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Core")]
public class ExtendedFloatTests
{
	// 80-bit IEEE 754 extended precision format (big-endian):
	// - 1 bit sign
	// - 15 bits exponent (bias 16383)
	// - 64 bits mantissa (with explicit integer bit)

	// Known values from AIFF specification and reference implementations
	// These were verified against actual AIFF files created by audio software

	[TestMethod]
	public void ToDouble_44100Hz_ReturnsCorrectValue ()
	{
		// 44100 Hz - most common sample rate
		// 80-bit representation: 400EAC4400000000 0000 (exponent 15 + bias 16383 = 0x400E)
		byte[] bytes = [0x40, 0x0E, 0xAC, 0x44, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00];

		var result = ExtendedFloat.ToDouble (bytes);

		Assert.AreEqual (44100.0, result, 0.001);
	}

	[TestMethod]
	public void ToDouble_48000Hz_ReturnsCorrectValue ()
	{
		// 48000 Hz - professional audio standard
		// 80-bit representation: 400EBB8000000000 0000
		byte[] bytes = [0x40, 0x0E, 0xBB, 0x80, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00];

		var result = ExtendedFloat.ToDouble (bytes);

		Assert.AreEqual (48000.0, result, 0.001);
	}

	[TestMethod]
	public void ToDouble_96000Hz_ReturnsCorrectValue ()
	{
		// 96000 Hz - high-res audio
		// 80-bit representation: 400FBB8000000000 0000
		byte[] bytes = [0x40, 0x0F, 0xBB, 0x80, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00];

		var result = ExtendedFloat.ToDouble (bytes);

		Assert.AreEqual (96000.0, result, 0.001);
	}

	[TestMethod]
	public void ToDouble_192000Hz_ReturnsCorrectValue ()
	{
		// 192000 Hz - ultra high-res
		// 80-bit representation: 4010BB8000000000 0000
		byte[] bytes = [0x40, 0x10, 0xBB, 0x80, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00];

		var result = ExtendedFloat.ToDouble (bytes);

		Assert.AreEqual (192000.0, result, 0.001);
	}

	[TestMethod]
	public void ToDouble_22050Hz_ReturnsCorrectValue ()
	{
		// 22050 Hz - half of CD quality
		// 80-bit representation: 400DAC4400000000 0000 (exponent 14 + bias 16383 = 0x400D)
		byte[] bytes = [0x40, 0x0D, 0xAC, 0x44, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00];

		var result = ExtendedFloat.ToDouble (bytes);

		Assert.AreEqual (22050.0, result, 0.001);
	}

	[TestMethod]
	public void ToDouble_Zero_ReturnsZero ()
	{
		byte[] bytes = [0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00];

		var result = ExtendedFloat.ToDouble (bytes);

		Assert.AreEqual (0.0, result);
	}

	[TestMethod]
	public void ToDouble_One_ReturnsOne ()
	{
		// 1.0 in 80-bit: exponent = 16383 (0x3FFF), mantissa = 0x8000000000000000
		byte[] bytes = [0x3F, 0xFF, 0x80, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00];

		var result = ExtendedFloat.ToDouble (bytes);

		Assert.AreEqual (1.0, result, 0.0001);
	}

	[TestMethod]
	public void ToDouble_NegativeOne_ReturnsNegativeOne ()
	{
		// -1.0 in 80-bit: sign=1, exponent = 16383 (0x3FFF), mantissa = 0x8000000000000000
		byte[] bytes = [0xBF, 0xFF, 0x80, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00];

		var result = ExtendedFloat.ToDouble (bytes);

		Assert.AreEqual (-1.0, result, 0.0001);
	}

	[TestMethod]
	public void ToDouble_FromSpan_WorksCorrectly ()
	{
		byte[] bytes = [0x40, 0x0E, 0xAC, 0x44, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00];

		var result = ExtendedFloat.ToDouble (bytes.AsSpan ());

		Assert.AreEqual (44100.0, result, 0.001);
	}

	[TestMethod]
	public void ToDouble_FromBinaryData_WorksCorrectly ()
	{
		var data = new BinaryData ([0x40, 0x0E, 0xAC, 0x44, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00]);

		var result = ExtendedFloat.ToDouble (data);

		Assert.AreEqual (44100.0, result, 0.001);
	}

	[TestMethod]
	public void FromDouble_44100Hz_ProducesCorrectBytes ()
	{
		var bytes = ExtendedFloat.FromDouble (44100.0);

		Assert.AreEqual (10, bytes.Length);
		// Verify first 4 bytes which encode the key information
		// Exponent: 15 + 16383 = 16398 = 0x400E
		Assert.AreEqual ((byte)0x40, bytes[0]);
		Assert.AreEqual ((byte)0x0E, bytes[1]);
		Assert.AreEqual ((byte)0xAC, bytes[2]);
		Assert.AreEqual ((byte)0x44, bytes[3]);
	}

	[TestMethod]
	public void FromDouble_Zero_ProducesZeroBytes ()
	{
		var bytes = ExtendedFloat.FromDouble (0.0);

		Assert.AreEqual (10, bytes.Length);
		foreach (var b in bytes)
			Assert.AreEqual (0, b);
	}

	[TestMethod]
	public void FromDouble_RoundTrip_PreservesValue ()
	{
		var values = new[] { 44100.0, 48000.0, 96000.0, 192000.0, 22050.0, 8000.0, 1.0, 0.5 };

		foreach (var original in values) {
			var bytes = ExtendedFloat.FromDouble (original);
			var roundTripped = ExtendedFloat.ToDouble (bytes);

			Assert.AreEqual (original, roundTripped, original * 0.0001,
				$"Round-trip failed for {original}");
		}
	}

	[TestMethod]
	public void FromDouble_NegativeValues_RoundTrip ()
	{
		var original = -44100.0;
		var bytes = ExtendedFloat.FromDouble (original);
		var roundTripped = ExtendedFloat.ToDouble (bytes);

		Assert.AreEqual (original, roundTripped, 0.001);
	}

	// Each value as its ten bytes, worked out by hand from the layout above: the value is 1.f x 2^e, the exponent
	// field is e + 16383 (0x3FFF) and the mantissa is the value's bits from its leading 1, left-aligned in 64 bits.
	// 48000 = 0xBB80 has 16 bits, so e = 15: 0x400E, mantissa BB80; 96000 and 192000 are that doubled (0x400F,
	// 0x4010). 22050 = 0x5622 has 15 bits: e = 14, and 0x5622 shifted up one is AC44. 8000 = 0x1F40 has 13 bits:
	// e = 12 (0x400B), and 0x1F40 shifted up three is FA00. 1 is e = 0 (0x3FFF) and 0.5 is e = -1 (0x3FFE), both
	// with the mantissa's leading 1 alone, 80. A negative value sets the top bit of the first byte.
	[TestMethod]
	[DataRow (44100.0, "400EAC44000000000000")]
	[DataRow (48000.0, "400EBB80000000000000")]
	[DataRow (96000.0, "400FBB80000000000000")]
	[DataRow (192000.0, "4010BB80000000000000")]
	[DataRow (22050.0, "400DAC44000000000000")]
	[DataRow (8000.0, "400BFA00000000000000")]
	[DataRow (1.0, "3FFF8000000000000000")]
	[DataRow (0.5, "3FFE8000000000000000")]
	[DataRow (-44100.0, "C00EAC44000000000000")]
	public void FromDouble_AndToDouble_AreTheTenBytesOfTheValue (double value, string hex)
	{
		Assert.AreEqual (hex, Convert.ToHexString (ExtendedFloat.FromDouble (value).ToArray ()), "written");
		Assert.AreEqual (value, ExtendedFloat.ToDouble (Convert.FromHexString (hex)), "read");
	}

	[TestMethod]
	public void ToDouble_TooShort_ThrowsArgumentException ()
	{
		byte[] bytes = [0x40, 0x0D, 0xAC]; // Only 3 bytes

		Assert.ThrowsExactly<ArgumentException> (() => ExtendedFloat.ToDouble (bytes));
	}

	[TestMethod]
	public void ToDouble_AtOffset_WorksCorrectly ()
	{
		// Prefix data + 80-bit float at offset 5
		byte[] data = [
			0xFF, 0xFF, 0xFF, 0xFF, 0xFF, // 5 bytes prefix
			0x40, 0x0E, 0xAC, 0x44, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00
		];

		var result = ExtendedFloat.ToDouble (data.AsSpan (5));

		Assert.AreEqual (44100.0, result, 0.001);
	}
}
