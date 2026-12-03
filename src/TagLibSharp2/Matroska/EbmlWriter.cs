// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;

namespace TagLibSharp2.Matroska;

/// <summary>
/// Writes EBML element headers. The ID value already contains its width marker.
/// </summary>
internal static class EbmlWriter
{
	public static BinaryData Master (ulong id, ReadOnlySpan<byte> payload)
	{
		using var builder = new BinaryDataBuilder ();
		builder.Add (Id (id));
		builder.Add (Size (payload.Length));
		builder.Add (payload);
		return builder.ToBinaryData ();
	}

	public static BinaryData Unsigned (ulong id, ulong value)
	{
		var payload = new byte[WidthOf (value)];
		for (var i = payload.Length - 1; i >= 0; i--) {
			payload[i] = (byte)value;
			value >>= 8;
		}

		return Master (id, payload);
	}

	public static BinaryData String (ulong id, string value) =>
		Master (id, System.Text.Encoding.UTF8.GetBytes (value));

	static byte[] Id (ulong id)
	{
		var width = id > 0xFFFFFF ? 4 : id > 0xFFFF ? 3 : id > 0xFF ? 2 : 1;
		var bytes = new byte[width];
		for (var i = width - 1; i >= 0; i--) {
			bytes[i] = (byte)id;
			id >>= 8;
		}

		return bytes;
	}

	/// <summary>
	/// The shortest size that is not the all-ones unknown size (RFC 8794 section 6.2).
	/// </summary>
	internal static byte[] Size (int value)
	{
		var width = 1;
		while (width < 8 && (ulong)value > (1UL << (7 * width)) - 2)
			width++;
		var raw = (1UL << (7 * width)) | (uint)value;
		var bytes = new byte[width];
		for (var i = width - 1; i >= 0; i--) {
			bytes[i] = (byte)raw;
			raw >>= 8;
		}

		return bytes;
	}

	/// <summary>
	/// <paramref name="value"/> as a size of exactly <paramref name="width"/> bytes (RFC 8794 §6.1 allows a longer
	/// encoding than the shortest), or null when it does not fit there without being the unknown size.
	/// </summary>
	internal static byte[]? Size (int value, int width)
	{
		if (width is < 1 or > 8 || (ulong)value > (1UL << (7 * width)) - 2)
			return null;
		var raw = (1UL << (7 * width)) | (uint)value;
		var bytes = new byte[width];
		for (var i = width - 1; i >= 0; i--) {
			bytes[i] = (byte)raw;
			raw >>= 8;
		}

		return bytes;
	}

	static int WidthOf (ulong value)
	{
		if (value <= 0xFF)
			return 1;
		var width = 0;
		while (value > 0) {
			width++;
			value >>= 8;
		}

		return width;
	}
}
