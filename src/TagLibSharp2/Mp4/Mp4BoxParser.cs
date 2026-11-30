// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Core;

namespace TagLibSharp2.Mp4;

/// <summary>
/// Internal helper for parsing ISO 14496-12 boxes from binary data.
/// Implements the exact box header parsing logic per the specification.
/// </summary>
internal static class Mp4BoxParser
{
	// Container boxes that contain child boxes (ISO 14496-12 + common extensions)
	static readonly HashSet<string> ContainerBoxes = new ()
	{
		"moov", "trak", "mdia", "minf", "stbl", "udta", "meta",
		"ilst", "edts", "dinf", "mvex", "moof", "traf", "mfra",
		"skip", "free", "wide", // Can contain padding
		"----", // iTunes freeform
		"covr", // Can have multiple data atoms
		// iTunes metadata atoms (ilst children that contain data sub-boxes)
		"©nam", "©ART", "©alb", "©day", "©cmt", "©gen", "©wrt", "©grp",
		"©lyr", "©too", "©pub", "©enc", "cprt", "©cpy", "aART", "desc", "ldes",
		"trkn", "disk", "gnre", "tmpo", "cpil", "pgap", "rtng", // track, disc, genre, tempo, rating, etc.
		"soal", "soaa", "soar", "soco", "sonm", // sort fields
		"©mvn", "©mvi", "©mvc", "©wrk", "shwm", // classical music
		"purl", "egid", "catg", "keyw", "pcst", // podcast
	};

	/// <summary>
	/// The deepest nesting of container boxes whose children are parsed. ISO 14496-12 §4.2 lets any box hold boxes
	/// and sets no limit, and the file controls the depth (#174). The boxes the library reads sit a few levels
	/// down, so a container nested deeper is kept as its bytes: it renders as it was read, and nothing recurses
	/// once per level.
	/// </summary>
	internal const int MaxContainerDepth = 32;

	/// <summary>
	/// Measures one box at <paramref name="start"/> inside a container that ends at <paramref name="containerEnd"/>.
	/// </summary>
	/// <remarks>
	/// ISO/IEC 14496-12 §4.2: a size of 1 is followed by a 64-bit largesize, and a size of 0
	/// extends to the end of the enclosing container. The largesize is unsigned. A size that
	/// does not fit in a signed end (<c>start + size</c> would wrap) is rejected here, so a measured
	/// end is never less than <paramref name="start"/>.
	/// A size that fits but passes <paramref name="containerEnd"/> is still returned; the caller
	/// decides whether that box is truncated or malformed.
	/// </remarks>
	internal static bool TryMeasureAt (ReadOnlySpan<byte> probe, long start, long containerEnd, out string type, out long boxEnd, out int headerSize)
	{
		type = "";
		boxEnd = start;
		headerSize = Mp4Box.HeaderSize;
		if (probe.Length < Mp4Box.HeaderSize || start < 0 || containerEnd < start)
			return false;

		var size32 = BinaryPrimitives.ReadUInt32BigEndian (probe);
		type = new string ([(char)probe[4], (char)probe[5], (char)probe[6], (char)probe[7]]);
		if (size32 == 1) {
			if (probe.Length < Mp4Box.ExtendedHeaderSize)
				return false;
			headerSize = Mp4Box.ExtendedHeaderSize;
			var boxSize = BinaryPrimitives.ReadUInt64BigEndian (probe.Slice (8, 8));
			if (boxSize < (ulong)headerSize || boxSize > (ulong)long.MaxValue - (ulong)start)
				return false;
			boxEnd = start + (long)boxSize;
			return true;
		}

		if (size32 == 0) {
			boxEnd = containerEnd;
			return true;
		}

		if (size32 < (uint)Mp4Box.HeaderSize || (ulong)size32 > (ulong)long.MaxValue - (ulong)start)
			return false;

		boxEnd = start + size32;
		return true;
	}

	/// <summary>
	/// Parses a single box from the data at the specified offset.
	/// Follows ISO 14496-12 box header parsing exactly.
	/// </summary>
	/// <param name="data">The data to parse from.</param>
	/// <param name="offset">The byte offset to start parsing at.</param>
	/// <param name="maxSize">Maximum size constraint (for bounds checking), or 0 for end of data.</param>
	/// <returns>Parse result containing the box and bytes consumed, or failure.</returns>
	public static Mp4BoxReadResult ParseBox (ReadOnlySpan<byte> data, int offset = 0, long maxSize = 0)
	{
		if (offset >= data.Length || offset < 0)
			return Mp4BoxReadResult.Failure ();

		// The box's bytes are copied once; every box under it is a view of that copy.
		var measured = Measure (data.Slice (offset), maxSize);
		if (measured.BoxSize == 0)
			return Mp4BoxReadResult.Failure ();
		var owned = data.Slice (offset, (int)measured.BoxSize).ToArray ();
		return ParseBox (owned, 0, maxSize, depth: 0);
	}

	readonly struct BoxMeasure (long boxSize, int headerSize, bool usesExtendedSize, string type)
	{
		public long BoxSize { get; } = boxSize;

		public int HeaderSize { get; } = headerSize;

		public bool UsesExtendedSize { get; } = usesExtendedSize;

		public string Type { get; } = type;
	}

	// The header of the box at the start of remaining, or a BoxSize of 0 when it is not a box that fits.
	static BoxMeasure Measure (ReadOnlySpan<byte> remaining, long maxSize)
	{
		// Minimum box size is 8 bytes (size + type)
		if (remaining.Length < 8)
			return default;

		// Read basic header: size (4 bytes) + type (4 bytes)
		var size32 = BinaryPrimitives.ReadUInt32BigEndian (remaining);
		var type = Polyfills.Latin1.GetString (remaining.Slice (4, 4));

		long boxSize;
		int headerSize;
		bool usesExtendedSize;

		// Handle special size values per ISO 14496-12 §4.2
		if (size32 == 1) {
			// Extended 64-bit size
			if (remaining.Length < 16)
				return default;

			boxSize = (long)BinaryPrimitives.ReadUInt64BigEndian (remaining.Slice (8));
			headerSize = 16;
			usesExtendedSize = true;
		} else if (size32 == 0) {
			// Box extends to end of file (only valid for last box)
			boxSize = remaining.Length;
			headerSize = 8;
			usesExtendedSize = false;
		} else {
			// Standard 32-bit size
			boxSize = size32;
			headerSize = 8;
			usesExtendedSize = false;
		}

		// Validate size per ISO 14496-12 (must be at least header size)
		if (boxSize < headerSize)
			return default;

		// Check bounds
		if (maxSize > 0 && boxSize > maxSize)
			return default;

		if (boxSize > remaining.Length)
			return default;

		return new BoxMeasure (boxSize, headerSize, usesExtendedSize, type);
	}

	// data holds the box at offset; the box is at nesting depth (0 for the box a caller asked for).
	static Mp4BoxReadResult ParseBox (ReadOnlyMemory<byte> data, int offset, long maxSize, int depth)
	{
		if (offset >= data.Length || offset < 0)
			return Mp4BoxReadResult.Failure ();

		var measured = Measure (data.Span.Slice (offset), maxSize);
		if (measured.BoxSize == 0)
			return Mp4BoxReadResult.Failure ();

		// Everything after the header, as a view: it is copied only when the box's Data is read.
		var headerSize = measured.HeaderSize;
		var type = measured.Type;
		var boxData = data.Slice (offset + headerSize, (int)(measured.BoxSize - headerSize));

		// Parse children if this is a container box
		IReadOnlyList<Mp4Box>? children = null;
		BinaryData? unparsedTail = null;
		BinaryData? headerPrefix = null;
		if (IsContainerBox (type) && depth < MaxContainerDepth) {
			// ISO meta is a FullBox. QuickTime meta starts with a child box and has no prefix.
			var childData = boxData;
			var prefix = 0;
			if (type == "meta" && IsIsoMeta (boxData.Span)) {
				headerPrefix = new BinaryData (boxData.Span.Slice (0, 4));
				childData = boxData.Slice (4);
				prefix = 4;
			}

			children = ParseChildren (childData, depth + 1, out var consumed);
			if (consumed < childData.Length)
				unparsedTail = new BinaryData (boxData.Span.Slice (prefix + consumed));
		}

		var box = new Mp4Box (type, boxData, children, measured.UsesExtendedSize, unparsedTail, headerPrefix);
		return new Mp4BoxReadResult (box, (int)measured.BoxSize);
	}

	/// <summary>
	/// Determines if a box type is a container that holds child boxes.
	/// </summary>
	/// <param name="type">The 4-character box type.</param>
	/// <returns>True if the box is a container.</returns>
	public static bool IsContainerBox (string type)
	{
		return ContainerBoxes.Contains (type);
	}

	/// <summary>
	/// True when <paramref name="payload"/> is version and flags followed by a child box.
	/// A child box at offset 0 is QuickTime meta and is not a FullBox.
	/// </summary>
	internal static bool IsIsoMeta (ReadOnlySpan<byte> payload) => IsIsoMeta (payload, payload.Length);

	/// <summary>
	/// <see cref="IsIsoMeta(ReadOnlySpan{byte})"/> when only the first bytes of the payload are at hand:
	/// <paramref name="head"/> holds at least its first 20 bytes (or all of a shorter payload), and
	/// <paramref name="payloadLength"/> is its full length, against which a child's size is checked.
	/// </summary>
	internal static bool IsIsoMeta (ReadOnlySpan<byte> head, long payloadLength)
	{
		if (payloadLength < 12 || LooksLikeBox (head, payloadLength))
			return false;
		return LooksLikeBox (head.Slice (4), payloadLength - 4);
	}

	static bool LooksLikeBox (ReadOnlySpan<byte> data, long length)
	{
		if (length < 8)
			return false;

		var size = BinaryPrimitives.ReadUInt32BigEndian (data);
		if (size == 1) {
			if (length < 16)
				return false;
			var large = BinaryPrimitives.ReadUInt64BigEndian (data.Slice (8));
			if (large < 16 || large > (ulong)length)
				return false;
		} else if (size < 8 || size > (ulong)length) {
			return false;
		}

		for (var i = 4; i < 8; i++) {
			var value = data[i];
			if (value < 0x20 || value > 0x7E)
				return false;
		}

		return true;
	}

	/// <summary>
	/// Parses all child boxes from container data.
	/// </summary>
	/// <param name="data">The container's data (excluding container header).</param>
	/// <returns>List of parsed child boxes.</returns>
	public static IReadOnlyList<Mp4Box> ParseChildren (ReadOnlySpan<byte> data)
	{
		return ParseChildren (data, out _);
	}

	/// <summary>
	/// Parses child boxes until one cannot be read.
	/// </summary>
	/// <param name="data">The container's data (excluding container header).</param>
	/// <param name="bytesConsumed">Bytes covered by successfully parsed children. The remainder is unread.</param>
	/// <returns>List of parsed child boxes.</returns>
	public static IReadOnlyList<Mp4Box> ParseChildren (ReadOnlySpan<byte> data, out int bytesConsumed) =>
		ParseChildren (data.ToArray (), depth: 1, out bytesConsumed);

	static List<Mp4Box> ParseChildren (ReadOnlyMemory<byte> data, int depth, out int bytesConsumed)
	{
		var children = new List<Mp4Box> ();
		var offset = 0;

		while (offset < data.Length) {
			var result = ParseBox (data, offset, data.Length - offset, depth);
			if (!result.IsSuccess)
				break;

			children.Add (result.Box!);
			offset += result.BytesConsumed;
		}

		bytesConsumed = offset;
		return children;
	}

	/// <summary>
	/// Parses a FullBox from the data (version + flags + content).
	/// Many MP4 boxes extend FullBox.
	/// </summary>
	/// <param name="type">The box type.</param>
	/// <param name="data">The box data.</param>
	/// <param name="children">Optional child boxes if this is a container.</param>
	/// <param name="usesExtendedSize">Whether the box uses extended size.</param>
	/// <returns>Parsed FullBox or null if data is too short.</returns>
	public static Mp4FullBox? ParseFullBox (string type, BinaryData data, IReadOnlyList<Mp4Box>? children = null, bool usesExtendedSize = false)
	{
		if (data.Length < 4)
			return null;

		return Mp4FullBox.Parse (type, data, children, usesExtendedSize);
	}
}
