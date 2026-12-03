// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

namespace TagLibSharp2.Id3.Id3v2;

/// <summary>
/// The frame-walk rules of an ID3v2 tag body: where the extended header ends and what the next frame header
/// says. <see cref="Id3v2Tag.Read(ReadOnlySpan{byte})"/> and the picture skip both walk with these, so they stop at the same
/// frame and take the same size for every frame.
/// </summary>
/// <remarks>
/// ID3v2.2 §3.2 (6-byte frame headers), ID3v2.3 §3.3 and ID3v2.4 §4 (10-byte frame headers), https://id3.org/.
/// </remarks>
public sealed partial class Id3v2Tag
{
	internal enum FrameStepKind
	{
		/// <summary>Padding, an invalid ID or a size past the body: no more frames.</summary>
		Stop,

		/// <summary>A frame of size 0. Illegal, but the next frame starts after its header.</summary>
		Empty,

		/// <summary>A frame of <see cref="FrameStep.Size"/> bytes after its header.</summary>
		Frame,

		/// <summary>
		/// A v2.2 frame of <see cref="FrameStep.Size"/> bytes with no v2.3 ID (<see cref="Id3v22FrameIds"/>). It is
		/// not read, and the next frame starts after it.
		/// </summary>
		Unmapped
	}

	internal readonly struct FrameStep
	{
		public FrameStep (FrameStepKind kind, string id, int size)
		{
			Kind = kind;
			Id = id;
			Size = size;
		}

		public FrameStepKind Kind { get; }

		/// <summary>The frame ID; a v2.2 ID is mapped to its v2.3 equivalent, or kept when it has none.</summary>
		public string Id { get; }

		public int Size { get; }

		public static FrameStep Stop => new (FrameStepKind.Stop, "", 0);
	}

	/// <summary>The frame header length of a tag version: 6 bytes for v2.2, 10 bytes after.</summary>
	internal static int FrameHeaderLength (byte version) => version == 2 ? FrameHeaderSizeV22 : FrameHeaderSizeV23;

	/// <summary>
	/// How many bytes the extended header takes at the start of <paramref name="body"/>, or 0 when it is skipped:
	/// v2.2 has none, and a size that is not positive or runs past the body is not believed, so frames start at once.
	/// </summary>
	/// <param name="header">The tag header.</param>
	/// <param name="body">The (decoded) body, from its first byte.</param>
	/// <param name="remaining">Body bytes that belong to the tag.</param>
	internal static int ExtendedHeaderLength (Id3v2Header header, ReadOnlySpan<byte> body, int remaining)
	{
		if (!header.HasExtendedHeader || remaining < 4 || header.MajorVersion == 2)
			return 0;
		var size = GetExtendedHeaderSize (body, header.MajorVersion);
		return size > 0 && size <= remaining ? size : 0;
	}

	/// <summary>Reads the frame header at the front of <paramref name="head"/>.</summary>
	/// <param name="head">The (decoded) body from the next frame on; the header bytes are enough.</param>
	/// <param name="remaining">Body bytes left from this frame on.</param>
	/// <param name="version">The tag's major version.</param>
	internal static FrameStep NextFrame (ReadOnlySpan<byte> head, int remaining, byte version)
	{
		var headerSize = FrameHeaderLength (version);
		if (remaining < headerSize || head.Length < headerSize || head[0] == 0)
			return FrameStep.Stop;

		string id;
		int size;
		if (version == 2) {
			id = GetFrameIdV22 (head);
			if (string.IsNullOrEmpty (id))
				return FrameStep.Stop;
			size = GetFrameSizeV22 (head.Slice (3, 3));
		} else {
			id = GetFrameId (head);
			if (string.IsNullOrEmpty (id))
				return FrameStep.Stop;
			size = GetFrameSize (head.Slice (4, 4), version);

			// iTunes writes some v2.3 tags with syncsafe frame sizes. When the big-endian size does not fit, a size
			// whose bytes could be syncsafe (no MSB set) is read that way.
			if (version == 3 && (size <= 0 || size > remaining - headerSize)) {
				var sizeData = head.Slice (4, 4);
				var couldBeSyncsafe = (sizeData[0] & 0x80) == 0 && (sizeData[1] & 0x80) == 0
					&& (sizeData[2] & 0x80) == 0 && (sizeData[3] & 0x80) == 0;
				if (couldBeSyncsafe) {
					var syncsafeSize = GetFrameSizeSyncsafe (sizeData);
					if (syncsafeSize > 0 && syncsafeSize <= remaining - headerSize)
						size = syncsafeSize;
				}
			}
		}

		if (size == 0)
			return new FrameStep (FrameStepKind.Empty, id, 0);
		if (size < 0 || size > remaining - headerSize)
			return FrameStep.Stop;
		return new FrameStep (id.Length == 3 ? FrameStepKind.Unmapped : FrameStepKind.Frame, id, size);
	}
}
