// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Text;
using TagLibSharp2.Core;
using TagLibSharp2.Image;

namespace TagLibSharp2.Image.Jpeg;

/// <summary>
/// Reads a JPEG's COM segments (ITU-T T.81 §B.2.4.5) and encodes a COM segment.
/// </summary>
static class JpegRewriter
{
	public static void Read (ReadOnlySpan<byte> data, ImageTag tag)
	{
		if (TryComment (data, out var text))
			tag.ReadField (ImageStores.Comment, text);
	}


	static bool IsSoi (ReadOnlySpan<byte> data) => data.Length >= 2 && data[0] == 0xFF && data[1] == 0xD8;

	static bool TryComment (ReadOnlySpan<byte> data, out string? text)
	{
		text = null;
		if (!IsSoi (data))
			return false;
		var collected = new List<byte> ();
		var i = 2;
		while (i < data.Length) {
			if (data[i] != 0xFF)
				return collected.Count > 0;
			while (i < data.Length && data[i] == 0xFF)
				i++;
			if (i >= data.Length)
				return false;
			var marker = data[i++];
			if (marker is 0x01 or (>= 0xD0 and <= 0xD9)) {
				if (marker == 0xD9)
					break;
				continue;
			}

			if (i + 1 >= data.Length)
				return false;
			var length = Endian.U16 (data, i, le: false);
			if (length < 2 || i + length > data.Length)
				return false;
			if (marker == 0xDA)
				break;
			if (marker == 0xFE)
				collected.AddRange (data.Slice (i + 2, length - 2).ToArray ());
			i += length;
		}

		text = collected.Count == 0 ? null : Encoding.UTF8.GetString (collected.ToArray ());
		return true;
	}

	/// <summary>COM segments of at most 65,533 bytes each, split between UTF-8 sequences.</summary>
	public static byte[] EncodeComment (string comment)
	{
		var bytes = Encoding.UTF8.GetBytes (comment);
		using var builder = new BinaryDataBuilder (bytes.Length + 8);
		var offset = 0;
		while (offset < bytes.Length) {
			var take = Math.Min (65533, bytes.Length - offset);
			while (take > 0 && offset + take < bytes.Length && (bytes[offset + take] & 0xC0) == 0x80)
				take--;
			if (take == 0)
				take = Math.Min (65533, bytes.Length - offset);
			builder.Add (0xFF);
			builder.Add (0xFE);
			builder.AddUInt16BE ((ushort)(take + 2));
			builder.Add (bytes.AsSpan (offset, take));
			offset += take;
		}

		return builder.ToArray ();
	}
}
