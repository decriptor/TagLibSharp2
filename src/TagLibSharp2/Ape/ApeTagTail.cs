// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;

namespace TagLibSharp2.Ape;

/// <summary>
/// Reads an APEv2 tag from the end of a seekable stream without the audio in front of it.
/// Placement matches <see cref="ApeTagLocation.Locate"/>: a footer at EOF, a footer before
/// Lyrics3 v1 or v2, or the 32 bytes at EOF-160 when ID3v1 follows and no Lyrics3 block is present.
/// </summary>
internal static class ApeTagTail
{
	public static bool TryRead (Stream stream, out byte[] tag, out long offset) =>
		TryRead (stream, skipPictures: false, out tag, out offset);

	public static bool TryRead (Stream stream, bool skipPictures, out byte[] tag, out long offset)
	{
		tag = [];
		offset = stream.Length;
		if (stream.Length < ApeTagFooter.Size)
			return false;

		if (TryReadEndingAt (stream, stream.Length, skipPictures, out tag, out offset))
			return true;

		if (!ApeTagLocation.TryTagEnd (stream, out var tagEnd))
			return false;

		return TryReadEndingAt (stream, tagEnd, skipPictures, out tag, out offset);
	}

	static bool TryReadEndingAt (Stream stream, long end, bool skipPictures, out byte[] tag, out long offset)
	{
		tag = [];
		offset = stream.Length;
		if (end < ApeTagFooter.Size || end > stream.Length)
			return false;

		stream.Position = end - ApeTagFooter.Size;
		var footerBytes = StreamBytes.ReadAtMost (stream, ApeTagFooter.Size);
		var parsed = ApeTagFooter.Parse (footerBytes);
		if (!parsed.IsSuccess || parsed.Footer is not { } footer || footer.IsHeader)
			return false;

		var header = (footer.Flags & 0x80000000) != 0 ? ApeTagFooter.Size : 0;
		var total = (long)footer.TagSize + header;
		if (total < ApeTagFooter.Size || total > end || total > int.MaxValue)
			return false;

		offset = end - total;
		if (skipPictures && TryWithoutCovers (stream, offset, end, footer, out tag))
			return true;

		stream.Position = offset;
		tag = StreamBytes.ReadAtMost (stream, (int)total);
		return tag.Length == total;
	}

	/// <summary>
	/// Copies the APEv2 tag that runs from <paramref name="start"/> to <paramref name="end"/> with each picture
	/// item's value left out. The items are walked with the rules of <see cref="ApeTag.Parse"/>
	/// (<see cref="ApeTagItem.TryMeasure"/>, <see cref="ApeTag.MoreItems"/>, <see cref="ApeTag.CountMismatchError"/>),
	/// and a picture item (<see cref="ApeTag.IsPictureItem(string, ApeItemType)"/>) keeps its key and flags with an empty value, so the
	/// copy holds the same items in the same order and parses to the same tag. <see cref="ApeTag.RemovePictureItems"/>
	/// then drops the emptied items. False when the full parse of this tag fails: the caller hands it the original.
	/// </summary>
	internal static bool TryWithoutCovers (Stream stream, long start, long end, ApeTagFooter footer, out byte[] tag)
	{
		tag = [];
		var itemsStart = end - footer.TagSize;
		var itemsEnd = end - ApeTagFooter.Size;
		var header = itemsStart - start >= ApeTagFooter.Size;
		if (itemsStart < start || itemsEnd < itemsStart || ApeTag.ItemBudgetError (footer.ItemCount, itemsEnd - itemsStart) is not null)
			return false;

		// The 32 bytes in front of the items are a header only when they start with "APETAGEX", the rule of
		// ApeTagLocation.HeaderSpan. Other bytes are copied as they are, so the copy parses as the full read does.
		byte[]? preamble = null;
		if (header) {
			stream.Position = start;
			preamble = StreamBytes.ReadAtMost (stream, ApeTagFooter.Size);
			if (preamble.Length != ApeTagFooter.Size)
				return false;
		}

		using var items = new MemoryStream ();
		stream.Position = itemsStart;
		var parsed = 0;
		var lastPlaceholder = -1L;
		while (ApeTag.MoreItems (stream.Position - itemsStart, itemsEnd - itemsStart, parsed, footer.ItemCount)) {
			var room = itemsEnd - stream.Position;
			var head = StreamBytes.ReadAtMost (stream, (int)Math.Min (room, ApeTagItem.MeasureWindow));
			if (!ApeTagItem.TryMeasure (head, room, out var consumed))
				return false;

			stream.Position -= head.Length;
			var keyEnd = Array.IndexOf (head, (byte)0, ApeTagItem.MinHeaderSize);
			var flags = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian (head.AsSpan (4)) & 0x07;
			var key = System.Text.Encoding.ASCII.GetString (head, ApeTagItem.MinHeaderSize, keyEnd - ApeTagItem.MinHeaderSize);
			parsed++;
			if (ApeTag.IsPictureItem (key, (ApeItemType)((flags >> 1) & 3))) {
				lastPlaceholder = items.Length;
				var placeholder = head.AsSpan (0, keyEnd + 1).ToArray ();
				System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian (placeholder, 0);
				StreamBytes.Append (items, placeholder);
				PictureSkip.Discard (stream, consumed);
				continue;
			}

			var item = StreamBytes.ReadAtMost (stream, (int)consumed);
			if (item.Length != consumed)
				return false;
			StreamBytes.Append (items, item);
		}

		if (ApeTag.CountMismatchError (footer.ItemCount, parsed, stream.Position - itemsStart, itemsEnd - itemsStart) is not null)
			return false;
		stream.Position = end;

		var body = WithBudget (items, footer.ItemCount, lastPlaceholder);
		var tagSize = (uint)(body.Length + ApeTagFooter.Size);
		var footerFlags = footer.Flags & ~0x20000000u;
		using var rebuilt = new MemoryStream ();
		if (preamble is not null) {
			if (preamble.AsSpan (0, ApeTagFooter.Magic.Length).SequenceEqual (ApeTagFooter.Magic))
				preamble = RenderPreamble (footer.Version, tagSize, footer.ItemCount, footerFlags | 0x20000000);
			rebuilt.Write (preamble, 0, preamble.Length);
		}

		rebuilt.Write (body, 0, body.Length);
		var footerBytes = RenderPreamble (footer.Version, tagSize, footer.ItemCount, footerFlags);
		rebuilt.Write (footerBytes, 0, footerBytes.Length);
		tag = rebuilt.ToArray ();
		return true;
	}

	// An emptied picture value can take the item region under the 11-bytes-per-item budget that ApeTag.Parse
	// checks before any item. The last emptied value is then padded with zeros, which no item reads.
	static byte[] WithBudget (MemoryStream items, uint count, long lastPlaceholder)
	{
		var body = items.ToArray ();
		var need = (long)count * (ApeTagItem.MinHeaderSize + ApeTagItem.MinKeyLength + 1) - body.Length;
		if (need <= 0 || lastPlaceholder < 0)
			return body;
		var padded = new byte[body.Length + need];
		var keyEnd = Array.IndexOf (body, (byte)0, (int)lastPlaceholder + ApeTagItem.MinHeaderSize);
		body.AsSpan (0, keyEnd + 1).CopyTo (padded);
		body.AsSpan (keyEnd + 1).CopyTo (padded.AsSpan (keyEnd + 1 + (int)need));
		System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian (padded.AsSpan ((int)lastPlaceholder), (uint)need);
		return padded;
	}

	static byte[] RenderPreamble (uint version, uint tagSize, uint itemCount, uint flags)
	{
		var data = new byte[ApeTagFooter.Size];
		"APETAGEX"u8.CopyTo (data);
		System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian (data.AsSpan (8), version);
		System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian (data.AsSpan (12), tagSize);
		System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian (data.AsSpan (16), itemCount);
		System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian (data.AsSpan (20), flags);
		return data;
	}
}
