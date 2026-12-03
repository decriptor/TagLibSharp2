// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;

namespace TagLibSharp2.Matroska;

static partial class MatroskaRewrite
{
	/// <summary>
	/// The first Info element with its Title (RFC 9559 §5.1.2.9) set to <paramref name="title"/>, at exactly the
	/// length it has, so that nothing after it moves. Its Void children are dropped and one Void (RFC 8794 §11.3.1)
	/// pads the payload back to its length. A title that does not fit, or that leaves one byte a Void cannot fill, is
	/// left out, as is a null one: the TITLE tag then gives the title (exiftool and MediaInfo show it when Info has no
	/// Title). Null when there is no Info of known size to rewrite, or it has no room even without the title.
	/// </summary>
	static byte[]? RenderInfo (ReadOnlySpan<byte> data, Layout layout, string? title)
	{
		var index = layout.Pieces.FindIndex (piece => piece.Id == MatroskaIds.Info && !piece.UnknownSize);
		if (index < 0)
			return null;
		var piece = layout.Pieces[index];
		if (!EbmlReader.TryRead (data, piece.Offset, piece.Offset + piece.Length, out var info) || info.UnknownSize || info.End != piece.Offset + piece.Length)
			return null;

		using var kept = new BinaryDataBuilder ((int)info.DataLength);
		var offset = info.DataOffset;
		while (offset < info.End) {
			if (!EbmlReader.TryRead (data, offset, info.End, out var child) || child.UnknownSize)
				return null;
			if (child.Id is not (MatroskaIds.SegmentTitle or MatroskaIds.Void))
				kept.Add (data.Slice (offset, child.End - offset));
			offset = child.End;
		}

		var room = (int)info.DataLength;
		var withTitle = title is null ? null : EbmlWriter.String (MatroskaIds.SegmentTitle, title).ToArray ();
		if (withTitle is not null && Void (room - kept.Length - withTitle.Length) is null)
			withTitle = null;
		var padding = Void (room - kept.Length - (withTitle?.Length ?? 0));
		if (padding is null)
			return null;

		using var element = new BinaryDataBuilder (piece.Length);
		element.Add (data.Slice (piece.Offset, info.DataOffset - piece.Offset));
		element.Add (kept.ToBinaryData ().Span);
		if (withTitle is not null)
			element.Add (withTitle);
		element.Add (padding);
		return element.ToArray ();
	}

	// A Void element of exactly `length` bytes (0 for none), or null when no Void has that length (1 byte, or a
	// negative length).
	static byte[]? Void (int length)
	{
		if (length == 0)
			return [];
		for (var width = 1; width <= 8 && length >= 1 + width; width++) {
			if (EbmlWriter.Size (length - 1 - width, width) is not byte[] size)
				continue;
			var bytes = new byte[length];
			bytes[0] = (byte)MatroskaIds.Void;
			size.CopyTo (bytes, 1);
			return bytes;
		}

		return null;
	}
}
