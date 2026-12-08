// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

namespace TagLibSharp2.Tests.Kit;

/// <summary>
/// Writes bit fields most significant bit first, as the headers of ISO/IEC 13818-7 (AAC: ADIF and the
/// program_config_element) and ATSC A/52 (AC-3: the bit stream information) lay them out.
/// </summary>
public sealed class BitWriter
{
	readonly List<byte> _bytes = [];
	int _bit;

	/// <summary>Writes the low <paramref name="count"/> bits of <paramref name="value"/>, the highest of them first.</summary>
	public void Write (int value, int count)
	{
		ArgumentOutOfRangeException.ThrowIfNegative (count);
		ArgumentOutOfRangeException.ThrowIfGreaterThan (count, 32);
		for (var i = count - 1; i >= 0; i--) {
			if (_bit == 0)
				_bytes.Add (0);
			if (((value >> i) & 1) == 1)
				_bytes[^1] |= (byte)(0x80 >> _bit);
			_bit = (_bit + 1) & 7;
		}
	}

	/// <summary>Writes zero bits up to the next byte boundary.</summary>
	public void AlignToByte ()
	{
		while (_bit != 0)
			Write (0, 1);
	}

	/// <summary>The bytes written, the last one padded with zero bits.</summary>
	public byte[] ToArray () => [.. _bytes];

	/// <summary>
	/// Sets the bits written into <paramref name="buffer"/> from <paramref name="offset"/> on, leaving the
	/// bits of <paramref name="buffer"/> that are already set.
	/// </summary>
	public void OrInto (byte[] buffer, int offset)
	{
		for (var i = 0; i < _bytes.Count; i++)
			buffer[offset + i] |= _bytes[i];
	}
}
