// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

namespace TagLibSharp2.Xiph;

/// <summary>
/// The one rule for whether a <c>METADATA_BLOCK_PICTURE</c> value is a picture: it decodes as base64
/// (<see cref="Convert.FromBase64String(string)"/>) and the decoded bytes pass the length checks of
/// <see cref="FlacPicture.Read(ReadOnlySpan{byte})"/> (RFC 9639 §8.8). The value is read once, in pieces, and only
/// the picture header's three lengths are kept, so a skip read can decide without holding or decoding the image.
/// </summary>
/// <remarks>
/// A value whose lengths make <see cref="FlacPicture.Read(ReadOnlySpan{byte})"/> throw (a length that overflows the
/// offset arithmetic) also counts: the full read does not keep it as text either.
/// https://wiki.xiph.org/VorbisComment#METADATA_BLOCK_PICTURE.
/// </remarks>
internal sealed class MetadataBlockPictureProbe
{
	// The fixed fields before and between the lengths: type (4) and MIME length (4); description length (4);
	// width, height, depth and colours (16); data length (4).
	const int MimeLengthAt = 4;

	readonly char[] _last = new char[4];
	int _quantum;
	int _padding;
	bool _invalid;
	long _decoded;
	uint _mimeLength;
	uint _descriptionLength;
	uint _dataLength;
	long _descriptionAt = -1;
	long _dataAt = -1;
	uint _value;
	int _bits;

	/// <summary>Whether the whole value is a picture to <see cref="VorbisComment.Read(ReadOnlySpan{byte})"/>.</summary>
	public static bool IsPicture (string value)
	{
		var probe = new MetadataBlockPictureProbe ();
		foreach (var c in value)
			probe.Step (c);
		return probe.Finish ();
	}

	/// <summary>Gets a value indicating whether the value can no longer be a picture, whatever follows.</summary>
	public bool Rejected => _invalid;

	/// <summary>Takes the next bytes of the value (UTF-8; anything past ASCII is not base64).</summary>
	public void Push (ReadOnlySpan<byte> bytes)
	{
		for (var i = 0; i < bytes.Length && !_invalid; i++)
			Step ((char)bytes[i]);
	}

	/// <summary>True when the value read so far, taken as the whole value, is a picture.</summary>
	public bool Finish ()
	{
		if (_invalid || _quantum != 0)
			return false;
		if (_padding > 0 && !LastQuantumDecodes ())
			return false;
		return HeaderFits (_decoded);
	}

	void Step (char c)
	{
		// Convert.FromBase64String skips these four between any two characters.
		if (c is ' ' or '\t' or '\r' or '\n')
			return;
		if (c == '=') {
			if (_quantum < 2 || _padding == 2)
				_invalid = true;
			else
				Take (c, 0, padding: true);
			return;
		}

		var sextet = c switch {
			>= 'A' and <= 'Z' => c - 'A',
			>= 'a' and <= 'z' => c - 'a' + 26,
			>= '0' and <= '9' => c - '0' + 52,
			'+' => 62,
			'/' => 63,
			_ => -1
		};
		if (sextet < 0 || _padding > 0) {
			_invalid = true;
			return;
		}

		Take (c, sextet, padding: false);
	}

	void Take (char c, int sextet, bool padding)
	{
		_last[_quantum] = c;
		if (padding)
			_padding++;
		else
			_bits = (_bits << 6) | sextet;
		_quantum++;
		if (_quantum < 4)
			return;

		// A quantum ends: its bytes go to the header measure. A padded quantum is the last one; whether the runtime
		// accepts its unused bits is left to Convert itself (LastQuantumDecodes).
		var bytes = 3 - _padding;
		var bits = _bits << (6 * _padding);
		for (var i = 0; i < bytes; i++)
			Measure ((byte)(bits >> (16 - (8 * i))));
		_quantum = 0;
		_bits = 0;
	}

	bool LastQuantumDecodes ()
	{
		try {
			Convert.FromBase64CharArray (_last, 0, 4);
			return true;
		} catch (FormatException) {
			return false;
		}
	}

	// Captures the MIME, description and data lengths (big-endian) as their bytes go past.
	void Measure (byte value)
	{
		var at = _decoded++;
		if (at >= MimeLengthAt && at < MimeLengthAt + 4) {
			_value = (_value << 8) | value;
			if (at == MimeLengthAt + 3) {
				_mimeLength = _value;
				if (_mimeLength <= int.MaxValue)
					_descriptionAt = 8L + _mimeLength;
			}

			return;
		}

		if (_descriptionAt >= 0 && at >= _descriptionAt && at < _descriptionAt + 4) {
			_value = (_value << 8) | value;
			if (at == _descriptionAt + 3) {
				_descriptionLength = _value;
				if (_descriptionLength <= int.MaxValue)
					_dataAt = _descriptionAt + 4 + _descriptionLength + 16;
			}

			return;
		}

		if (_dataAt >= 0 && at >= _dataAt && at < _dataAt + 4) {
			_value = (_value << 8) | value;
			if (at == _dataAt + 3)
				_dataLength = _value;
		}
	}

	// The checks of FlacPicture.Read in its order and with its int arithmetic: an offset that wraps passes the
	// check there and then throws in Slice, which is not text either.
	bool HeaderFits (long decodedLength)
	{
		if (decodedLength < 32 || decodedLength > int.MaxValue)
			return false;
		var length = (int)decodedLength;
		if (_mimeLength > int.MaxValue)
			return false;
		var offset = unchecked(8 + (int)_mimeLength);
		if (offset < 0)
			return true;
		if (offset > length || offset + 4 > length || _descriptionLength > int.MaxValue)
			return false;
		offset = unchecked(offset + 4 + (int)_descriptionLength);
		if (offset < 0)
			return true;
		if (offset > length || offset + 16 > length || offset + 20 > length || _dataLength > int.MaxValue)
			return false;
		var end = unchecked(offset + 20 + (int)_dataLength);
		return end < 0 || end <= length;
	}
}
