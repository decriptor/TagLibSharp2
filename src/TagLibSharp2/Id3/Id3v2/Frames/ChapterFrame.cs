// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;

namespace TagLibSharp2.Id3.Id3v2.Frames;

/// <summary>
/// Represents an ID3v2 CHAP (Chapter) frame.
/// </summary>
/// <remarks>
/// <para>
/// CHAP frames define chapters within audio content, commonly used in podcasts and audiobooks.
/// Each chapter has a unique element ID, time range, and optional embedded frames for metadata.
/// </para>
/// <para>
/// Frame format:
/// </para>
/// <code>
/// Element ID (null-terminated Latin-1 string)
/// Start time in milliseconds (4 bytes, big-endian)
/// End time in milliseconds (4 bytes, big-endian)
/// Start byte offset (4 bytes, big-endian, 0xFFFFFFFF if not used)
/// End byte offset (4 bytes, big-endian, 0xFFFFFFFF if not used)
/// Optional embedded sub-frames (TIT2 for title, etc.)
/// </code>
/// </remarks>
public sealed class ChapterFrame
{
	const uint UnusedOffset = 0xFFFFFFFF;

	/// <summary>
	/// Gets the frame ID (always "CHAP").
	/// </summary>
	public static string FrameId => "CHAP";

	/// <summary>
	/// Gets or sets the unique element ID for this chapter.
	/// </summary>
	/// <remarks>
	/// This ID is used by CTOC frames to reference this chapter.
	/// Should be unique within the tag.
	/// </remarks>
	public string ElementId { get; set; }

	/// <summary>
	/// Gets or sets the chapter start time in milliseconds.
	/// </summary>
	public uint StartTimeMs { get; set; }

	/// <summary>
	/// Gets or sets the chapter end time in milliseconds.
	/// </summary>
	public uint EndTimeMs { get; set; }

	/// <summary>
	/// Gets or sets the chapter start byte offset.
	/// </summary>
	/// <remarks>
	/// Set to 0xFFFFFFFF if byte offsets are not used (common).
	/// </remarks>
	public uint StartByteOffset { get; set; }

	/// <summary>
	/// Gets or sets the chapter end byte offset.
	/// </summary>
	/// <remarks>
	/// Set to 0xFFFFFFFF if byte offsets are not used (common).
	/// </remarks>
	public uint EndByteOffset { get; set; }

	/// <summary>
	/// Gets or sets the chapter title (from embedded TIT2 frame).
	/// </summary>
	public string? Title { get; set; }

	// The frames embedded when this frame was read, written back by a save (#265); null for a frame built here.
	EmbeddedFrames? _embedded;

	// The frames this one embeds as the read found them, or null for a frame built or edited since.
	internal EmbeddedFrames? Embedded => _embedded;

	/// <summary>The bytes of the embedded frames read, headers included, as stored (<see cref="Id3v2Tag.SizeRefusal"/>).</summary>
	internal long EmbeddedStoredBytes => _embedded?.Frames.Sum (f => 10L + f.Body.Length) ?? 0;

	/// <summary>
	/// Initializes a new instance of the <see cref="ChapterFrame"/> class.
	/// </summary>
	/// <param name="elementId">The unique element ID.</param>
	/// <param name="startTimeMs">The start time in milliseconds.</param>
	/// <param name="endTimeMs">The end time in milliseconds.</param>
	public ChapterFrame (string elementId, uint startTimeMs, uint endTimeMs)
	{
		ElementId = elementId;
		StartTimeMs = startTimeMs;
		EndTimeMs = endTimeMs;
		StartByteOffset = UnusedOffset;
		EndByteOffset = UnusedOffset;
	}

	/// <summary>
	/// Attempts to read a CHAP frame from the provided data.
	/// </summary>
	/// <param name="data">The frame content data (excluding frame header).</param>
	/// <param name="version">The ID3v2 version.</param>
	/// <returns>A result indicating success or failure.</returns>
	public static ChapterFrameReadResult Read (ReadOnlySpan<byte> data, Id3v2Version version) =>
		Read (data, version, new InflateBudget ());

	/// <summary>Reads the frame, inflating its compressed embedded frames within <paramref name="budget"/> (#275).</summary>
	internal static ChapterFrameReadResult Read (ReadOnlySpan<byte> data, Id3v2Version version, InflateBudget budget)
	{
		// Minimum size: element ID (1 + null) + times (16) = 18 bytes minimum
		if (data.Length < 18)
			return ChapterFrameReadResult.Failure ("CHAP frame data is too short");

		// Read element ID (null-terminated)
		var nullIndex = data.IndexOf ((byte)0);
		if (nullIndex < 0 || nullIndex == 0)
			return ChapterFrameReadResult.Failure ("CHAP frame missing element ID");

		var elementId = Polyfills.Latin1.GetString (data.Slice (0, nullIndex));
		var offset = nullIndex + 1;

		// Need at least 16 more bytes for time/offset fields
		if (offset + 16 > data.Length)
			return ChapterFrameReadResult.Failure ("CHAP frame missing time data");

		// Start time (4 bytes, big-endian)
		var startTime = ReadUInt32BE (data.Slice (offset, 4));
		offset += 4;

		// End time (4 bytes, big-endian)
		var endTime = ReadUInt32BE (data.Slice (offset, 4));
		offset += 4;

		// Start byte offset (4 bytes, big-endian)
		var startOffset = ReadUInt32BE (data.Slice (offset, 4));
		offset += 4;

		// End byte offset (4 bytes, big-endian)
		var endOffset = ReadUInt32BE (data.Slice (offset, 4));
		offset += 4;

		var frame = new ChapterFrame (elementId, startTime, endTime) {
			StartByteOffset = startOffset,
			EndByteOffset = endOffset
		};

		// Embedded sub-frames, with the tag's frame header and flags: the title is read, and every frame is kept.
		frame._embedded = Id3v2Tag.ReadEmbeddedFrames (data.Slice (offset), version, budget);
		frame.Title = frame._embedded.Title;

		return ChapterFrameReadResult.Success (frame, data.Length);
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
		var baseSize = elementIdBytes.Length + 1 + 16; // +1 for null, +16 for times/offsets
		var totalSize = baseSize;


		using var builder = new BinaryDataBuilder (totalSize);

		// Element ID (null-terminated)
		builder.Add (elementIdBytes);
		builder.Add ((byte)0x00);

		// Start time (4 bytes, big-endian)
		AddUInt32BE (builder, StartTimeMs);

		// End time (4 bytes, big-endian)
		AddUInt32BE (builder, EndTimeMs);

		// Start byte offset (4 bytes, big-endian)
		AddUInt32BE (builder, StartByteOffset);

		// End byte offset (4 bytes, big-endian)
		AddUInt32BE (builder, EndByteOffset);

		// Embedded frames, with the tag's frame header: the title, and every other frame read (#265)
		Id3v2Tag.AddEmbeddedFrames (builder, Title, _embedded, version, budget);

		return builder.ToBinaryData ();
	}

	static uint ReadUInt32BE (ReadOnlySpan<byte> data)
	{
		return ((uint)data[0] << 24) |
			   ((uint)data[1] << 16) |
			   ((uint)data[2] << 8) |
			   (uint)data[3];
	}


	static void AddUInt32BE (BinaryDataBuilder builder, uint value)
	{
		builder.Add ((byte)((value >> 24) & 0xFF));
		builder.Add ((byte)((value >> 16) & 0xFF));
		builder.Add ((byte)((value >> 8) & 0xFF));
		builder.Add ((byte)(value & 0xFF));
	}

}

/// <summary>
/// Represents the result of reading a CHAP frame.
/// </summary>
public readonly struct ChapterFrameReadResult : IEquatable<ChapterFrameReadResult>
{
	/// <summary>
	/// Gets the parsed frame, or null if parsing failed.
	/// </summary>
	public ChapterFrame? Frame { get; }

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

	ChapterFrameReadResult (ChapterFrame? frame, string? error, int bytesConsumed)
	{
		Frame = frame;
		Error = error;
		BytesConsumed = bytesConsumed;
	}

	/// <summary>
	/// Creates a successful result.
	/// </summary>
	public static ChapterFrameReadResult Success (ChapterFrame frame, int bytesConsumed) =>
		new (frame, null, bytesConsumed);

	/// <summary>
	/// Creates a failure result.
	/// </summary>
	public static ChapterFrameReadResult Failure (string error) =>
		new (null, error, 0);

	/// <inheritdoc/>
	public bool Equals (ChapterFrameReadResult other) =>
		ReferenceEquals (Frame, other.Frame) &&
		Error == other.Error &&
		BytesConsumed == other.BytesConsumed;

	/// <inheritdoc/>
	public override bool Equals (object? obj) =>
		obj is ChapterFrameReadResult other && Equals (other);

	/// <inheritdoc/>
	public override int GetHashCode () =>
		HashCode.Combine (Frame, Error, BytesConsumed);

	/// <summary>
	/// Determines whether two results are equal.
	/// </summary>
	public static bool operator == (ChapterFrameReadResult left, ChapterFrameReadResult right) =>
		left.Equals (right);

	/// <summary>
	/// Determines whether two results are not equal.
	/// </summary>
	public static bool operator != (ChapterFrameReadResult left, ChapterFrameReadResult right) =>
		!left.Equals (right);
}
