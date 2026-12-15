// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;

namespace TagLibSharp2.Id3.Id3v2.Frames;

/// <summary>
/// Represents an ID3v2 CTOC (Table of Contents) frame.
/// </summary>
/// <remarks>
/// <para>
/// CTOC frames define the structure of chapters in audio content, commonly used in podcasts
/// and audiobooks. A tag typically has one top-level CTOC that references CHAP frames.
/// </para>
/// <para>
/// Frame format:
/// </para>
/// <code>
/// Element ID (null-terminated Latin-1 string)
/// Flags (1 byte): bit 1 = top-level, bit 0 = ordered
/// Entry count (1 byte)
/// Child element IDs (null-terminated Latin-1 strings)
/// Optional embedded sub-frames (TIT2 for title, etc.)
/// </code>
/// </remarks>
public sealed class TableOfContentsFrame
{
	readonly List<string> _childElementIds = new (8);

	/// <summary>
	/// Gets the frame ID (always "CTOC").
	/// </summary>
	public static string FrameId => "CTOC";

	/// <summary>
	/// Gets or sets the unique element ID for this table of contents.
	/// </summary>
	/// <remarks>
	/// This ID can be referenced by other CTOC frames for nested tables of contents.
	/// </remarks>
	public string ElementId { get; set; }

	/// <summary>
	/// Gets or sets a value indicating whether this is the top-level table of contents.
	/// </summary>
	/// <remarks>
	/// Only one CTOC in a tag should have this flag set. This is the entry point
	/// for chapter navigation.
	/// </remarks>
	public bool IsTopLevel { get; set; }

	/// <summary>
	/// Gets or sets a value indicating whether the child elements are ordered.
	/// </summary>
	/// <remarks>
	/// When true, the child elements should be played/displayed in the order listed.
	/// </remarks>
	public bool IsOrdered { get; set; }

	/// <summary>
	/// Gets or sets the title of this table of contents (from embedded TIT2 frame).
	/// </summary>
	public string? Title { get; set; }

	// The frames embedded when this frame was read, written back by a save (#265); null for a frame built here.
	EmbeddedFrames? _embedded;

	// The frames this one embeds as the read found them, or null for a frame built or edited since.
	internal EmbeddedFrames? Embedded => _embedded;

	/// <summary>The bytes of the embedded frames read, headers included, as stored (<see cref="Id3v2Tag.SizeRefusal"/>).</summary>
	internal long EmbeddedStoredBytes => _embedded?.Frames.Sum (f => 10L + f.Body.Length) ?? 0;

	/// <summary>
	/// Gets the list of child element IDs (references to CHAP or other CTOC frames).
	/// </summary>
	public IReadOnlyList<string> ChildElementIds => _childElementIds;

	/// <summary>
	/// Initializes a new instance of the <see cref="TableOfContentsFrame"/> class.
	/// </summary>
	/// <param name="elementId">The unique element ID.</param>
	public TableOfContentsFrame (string elementId)
	{
		ElementId = elementId;
	}

	/// <summary>
	/// Adds a child element ID to this table of contents.
	/// </summary>
	/// <param name="childId">The element ID of a CHAP or CTOC frame.</param>
	public void AddChildElement (string childId)
	{
		_childElementIds.Add (childId);
	}

	/// <summary>
	/// Removes a child element ID from this table of contents.
	/// </summary>
	/// <param name="childId">The element ID to remove.</param>
	/// <returns>True if the element was found and removed.</returns>
	public bool RemoveChildElement (string childId)
	{
		return _childElementIds.Remove (childId);
	}

	/// <summary>
	/// Clears all child element IDs from this table of contents.
	/// </summary>
	public void ClearChildElements ()
	{
		_childElementIds.Clear ();
	}

	/// <summary>
	/// Attempts to read a CTOC frame from the provided data.
	/// </summary>
	/// <param name="data">The frame content data (excluding frame header).</param>
	/// <param name="version">The ID3v2 version.</param>
	/// <returns>A result indicating success or failure.</returns>
	public static TableOfContentsFrameReadResult Read (ReadOnlySpan<byte> data, Id3v2Version version) =>
		Read (data, version, new InflateBudget ());

	/// <summary>Reads the frame, inflating its compressed embedded frames within <paramref name="budget"/> (#275).</summary>
	internal static TableOfContentsFrameReadResult Read (ReadOnlySpan<byte> data, Id3v2Version version, InflateBudget budget)
	{
		// Minimum size: element ID (1 + null) + flags (1) + entry count (1) = 4 bytes minimum
		if (data.Length < 4)
			return TableOfContentsFrameReadResult.Failure ("CTOC frame data is too short");

		// Read element ID (null-terminated)
		var nullIndex = data.IndexOf ((byte)0);
		if (nullIndex < 0 || nullIndex == 0)
			return TableOfContentsFrameReadResult.Failure ("CTOC frame missing element ID");

		var elementId = Polyfills.Latin1.GetString (data.Slice (0, nullIndex));
		var offset = nullIndex + 1;

		// Need at least 2 more bytes for flags and entry count
		if (offset + 2 > data.Length)
			return TableOfContentsFrameReadResult.Failure ("CTOC frame missing flags or entry count");

		// Flags: bit 1 = top-level, bit 0 = ordered
		var flags = data[offset];
		var isTopLevel = (flags & 0x02) != 0;
		var isOrdered = (flags & 0x01) != 0;
		offset++;

		// Entry count
		var entryCount = data[offset];
		offset++;

		var frame = new TableOfContentsFrame (elementId) {
			IsTopLevel = isTopLevel,
			IsOrdered = isOrdered
		};

		// Read child element IDs
		for (var i = 0; i < entryCount; i++) {
			if (offset >= data.Length)
				break;

			var childNullIndex = data.Slice (offset).IndexOf ((byte)0);
			if (childNullIndex < 0)
				break;

			var childId = Polyfills.Latin1.GetString (data.Slice (offset, childNullIndex));
			frame.AddChildElement (childId);
			offset += childNullIndex + 1;
		}

		// Embedded sub-frames, with the tag's frame header and flags: the title is read, and every frame is kept.
		frame._embedded = Id3v2Tag.ReadEmbeddedFrames (data.Slice (offset), version, budget);
		frame.Title = frame._embedded.Title;

		return TableOfContentsFrameReadResult.Success (frame, data.Length);
	}

	/// <summary>
	/// Renders the frame content to binary data.
	/// </summary>
	/// <returns>The frame content.</returns>
	public BinaryData RenderContent () => RenderContent (Id3v2Version.V24, new InflateBudget (InflateBudget.PerSave));

	/// <summary>
	/// Renders the frame content for a tag of <paramref name="version"/>: the embedded TIT2 is in an encoding that
	/// version defines (<see cref="Id3Text.WrittenEncoding"/>).
	/// </summary>
	internal BinaryData RenderContent (Id3v2Version version, InflateBudget budget)
	{
		var elementIdBytes = Polyfills.Latin1.GetBytes (ElementId);

		// Calculate child IDs size
		var childIdsSize = 0;
		for (var i = 0; i < _childElementIds.Count; i++)
			childIdsSize += Polyfills.Latin1.GetByteCount (_childElementIds[i]) + 1; // +1 for null

		var baseSize = elementIdBytes.Length + 1 + 1 + 1 + childIdsSize; // +1 null, +1 flags, +1 count
		var totalSize = baseSize;


		using var builder = new BinaryDataBuilder (totalSize);

		// Element ID (null-terminated)
		builder.Add (elementIdBytes);
		builder.Add ((byte)0x00);

		// Flags: bit 1 = top-level, bit 0 = ordered
		byte flags = 0;
		if (IsTopLevel)
			flags |= 0x02;
		if (IsOrdered)
			flags |= 0x01;
		builder.Add (flags);

		// Entry count
		builder.Add ((byte)_childElementIds.Count);

		// Child element IDs (null-terminated)
		for (var i = 0; i < _childElementIds.Count; i++) {
			builder.Add (Polyfills.Latin1.GetBytes (_childElementIds[i]));
			builder.Add ((byte)0x00);
		}

		// Embedded frames, with the tag's frame header: the title, and every other frame read (#265)
		Id3v2Tag.AddEmbeddedFrames (builder, Title, _embedded, version, budget);

		return builder.ToBinaryData ();
	}



}

/// <summary>
/// Represents the result of reading a CTOC frame.
/// </summary>
public readonly struct TableOfContentsFrameReadResult : IEquatable<TableOfContentsFrameReadResult>
{
	/// <summary>
	/// Gets the parsed frame, or null if parsing failed.
	/// </summary>
	public TableOfContentsFrame? Frame { get; }

	/// <summary>
	/// Gets a value indicating whether parsing succeeded.
	/// </summary>
	public bool IsSuccess => Frame is not null && Error is null;

	/// <summary>
	/// Gets the error message if parsing failed.
	/// </summary>
	public string? Error { get; }

	/// <summary>
	/// Gets the number of bytes consumed.
	/// </summary>
	public int BytesConsumed { get; }

	TableOfContentsFrameReadResult (TableOfContentsFrame? frame, string? error, int bytesConsumed)
	{
		Frame = frame;
		Error = error;
		BytesConsumed = bytesConsumed;
	}

	/// <summary>
	/// Creates a successful result.
	/// </summary>
	public static TableOfContentsFrameReadResult Success (TableOfContentsFrame frame, int bytesConsumed) =>
		new (frame, null, bytesConsumed);

	/// <summary>
	/// Creates a failure result.
	/// </summary>
	public static TableOfContentsFrameReadResult Failure (string error) =>
		new (null, error, 0);

	/// <inheritdoc/>
	public bool Equals (TableOfContentsFrameReadResult other) =>
		ReferenceEquals (Frame, other.Frame) &&
		Error == other.Error &&
		BytesConsumed == other.BytesConsumed;

	/// <inheritdoc/>
	public override bool Equals (object? obj) =>
		obj is TableOfContentsFrameReadResult other && Equals (other);

	/// <inheritdoc/>
	public override int GetHashCode () =>
		HashCode.Combine (Frame, Error, BytesConsumed);

	/// <summary>
	/// Determines whether two results are equal.
	/// </summary>
	public static bool operator == (TableOfContentsFrameReadResult left, TableOfContentsFrameReadResult right) =>
		left.Equals (right);

	/// <summary>
	/// Determines whether two results are not equal.
	/// </summary>
	public static bool operator != (TableOfContentsFrameReadResult left, TableOfContentsFrameReadResult right) =>
		!left.Equals (right);
}
