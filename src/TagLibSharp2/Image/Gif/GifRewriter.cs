// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Text;
using TagLibSharp2.Core;

namespace TagLibSharp2.Image.Gif;

/// <summary>
/// Reads a GIF's comment extensions (GIF89a §24) and encodes a comment extension.
/// </summary>
static class GifRewriter
{

	public static void Read (ReadOnlySpan<byte> data, ImageTag tag)
	{
		if (TryComments (data, out var text))
			tag.ReadField (ImageStores.Comment, text);
	}

	static bool TryComments (ReadOnlySpan<byte> data, out string? text)
	{
		text = null;
		if (!TryHeader (data, out var header))
			return false;
		var collected = new List<byte> ();
		var i = header;
		while (i < data.Length) {
			var introducer = data[i];
			if (introducer == 0x3B) {
				text = collected.Count == 0 ? null : Encoding.UTF8.GetString (collected.ToArray ());
				return true;
			}

			var skipped = introducer switch {
				0x21 => i + 2 <= data.Length && SkipSubBlocks (data, ref i, startAtLabel: true, data[i + 1] == 0xFE ? collected : null),
				0x2C => SkipImage (data, ref i),
				_ => false
			};
			if (!skipped)
				return false;
		}

		return false;
	}

	static bool TryHeader (ReadOnlySpan<byte> data, out int header)
	{
		header = 0;
		if (data.Length < 13 || (!data.StartsWith ("GIF87a"u8) && !data.StartsWith ("GIF89a"u8)))
			return false;
		var colors = (data[10] & 0x80) == 0 ? 0 : 3 * (1 << ((data[10] & 0x07) + 1));
		header = 13 + colors;
		return header <= data.Length;
	}

	static bool SkipImage (ReadOnlySpan<byte> data, ref int i)
	{
		if (i + 10 > data.Length)
			return false;
		var packed = data[i + 9];
		i += 10;
		if ((packed & 0x80) != 0) {
			var table = 3 * (1 << ((packed & 0x07) + 1));
			if (i + table > data.Length)
				return false;
			i += table;
		}

		if (i >= data.Length)
			return false;
		i++;
		return SkipSubBlocks (data, ref i, startAtLabel: false);
	}

	static bool SkipSubBlocks (ReadOnlySpan<byte> data, ref int i, bool startAtLabel, List<byte>? payload = null)
	{
		if (startAtLabel) {
			if (i + 2 > data.Length)
				return false;
			i += 2;
		}

		while (i < data.Length) {
			var size = data[i++];
			if (size == 0)
				return true;
			if (i + size > data.Length)
				return false;
			if (payload is not null) {
				for (var n = 0; n < size; n++)
					payload.Add (data[i + n]);
			}

			i += size;
		}

		return false;
	}

	/// <summary>A comment extension (GIF89a §24): sub-blocks of at most 255 bytes, split between UTF-8 sequences.</summary>
	public static void AddComment (BinaryDataBuilder builder, string comment)
	{
		var bytes = Encoding.UTF8.GetBytes (comment);
		builder.Add (0x21);
		builder.Add (0xFE);
		var offset = 0;
		while (offset < bytes.Length) {
			var take = Math.Min (255, bytes.Length - offset);
			while (take > 0 && offset + take < bytes.Length && (bytes[offset + take] & 0xC0) == 0x80)
				take--;
			if (take == 0)
				take = Math.Min (255, bytes.Length - offset);
			builder.Add ((byte)take);
			builder.Add (bytes.AsSpan (offset, take));
			offset += take;
		}

		builder.Add (0);
	}
}
