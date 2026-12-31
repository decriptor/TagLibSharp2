// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;

namespace TagLibSharp2.Riff;

/// <summary>
/// Represents BWF (Broadcast Wave Format) bext chunk metadata.
/// </summary>
/// <remarks>
/// The bext chunk is defined by EBU Tech 3285 and contains professional
/// broadcast metadata including description, originator, timestamps, and
/// time reference for synchronization.
///
/// Structure (fixed 602 bytes + variable CodingHistory):
/// - Offset 0:   Description (256 bytes, ASCII null-padded)
/// - Offset 256: Originator (32 bytes, ASCII null-padded)
/// - Offset 288: OriginatorReference (32 bytes, ASCII null-padded)
/// - Offset 320: OriginationDate (10 bytes, YYYY-MM-DD)
/// - Offset 330: OriginationTime (8 bytes, HH:MM:SS)
/// - Offset 338: TimeReference (8 bytes, 64-bit LE sample count)
/// - Offset 346: Version (2 bytes, LE)
/// - Offset 348: UMID (64 bytes, Version 1+)
/// - Offset 412: Loudness fields (10 bytes, Version 2+)
/// - Offset 422: Reserved (180 bytes)
/// - Offset 602: CodingHistory (variable length, CR/LF lines)
/// </remarks>
public class BextTag
{
	/// <summary>
	/// Minimum size of a bext chunk (fixed portion).
	/// </summary>
	public const int MinimumSize = 602;

	/// <summary>
	/// FourCC identifier for the bext chunk.
	/// </summary>
	public const string ChunkId = "bext";

	// Field offsets
	const int DescriptionOffset = 0;
	const int DescriptionSize = 256;
	const int OriginatorOffset = 256;
	const int OriginatorSize = 32;
	const int OriginatorReferenceOffset = 288;
	const int OriginatorReferenceSize = 32;
	const int OriginationDateOffset = 320;
	const int OriginationDateSize = 10;
	const int OriginationTimeOffset = 330;
	const int OriginationTimeSize = 8;
	const int TimeReferenceOffset = 338;
	const int VersionOffset = 346;
	const int UmidOffset = 348;
	const int UmidSize = 64;
	const int LoudnessOffset = 412;
	// Loudness (10 bytes) plus the reserved region through the fixed 602-byte header.
	const int UninterpretedTailSize = 190;
	const int CodingHistoryOffset = 602;

	// Original chunk bytes. Render writes modeled fields back over this so loudness
	// and the reserved region are not replaced with zeros.
	byte[]? _source;

	/// <summary>
	/// Gets or sets the free-form description of the audio content (max 256 characters).
	/// </summary>
	public string? Description { get; set; }

	/// <summary>
	/// Gets or sets the name of the originator/creator (max 32 characters).
	/// </summary>
	public string? Originator { get; set; }

	/// <summary>
	/// Gets or sets a unique reference for the file (max 32 characters).
	/// </summary>
	public string? OriginatorReference { get; set; }

	/// <summary>
	/// Gets or sets the origination date in YYYY-MM-DD format.
	/// </summary>
	public string? OriginationDate { get; set; }

	/// <summary>
	/// Gets or sets the origination time in HH:MM:SS format.
	/// </summary>
	public string? OriginationTime { get; set; }

	/// <summary>
	/// Gets or sets the time reference as sample count from midnight.
	/// </summary>
	/// <remarks>
	/// This is a 64-bit sample count that can be used for synchronization.
	/// At 48kHz, the maximum value allows for over 12 million years.
	/// </remarks>
	public ulong TimeReference { get; set; }

	/// <summary>
	/// Gets or sets the BWF version (0, 1, or 2).
	/// </summary>
	/// <remarks>
	/// Version 0: Basic fields only
	/// Version 1: Adds UMID
	/// Version 2: Adds loudness metadata
	/// </remarks>
	public ushort Version { get; set; }

	byte[]? _umid;

	/// <summary>
	/// True after the caller assigns null, so a save does not copy a non-zero source UMID back.
	/// Bytes 348-411 that are already zero are not a change.
	/// </summary>
	bool _umidCleared;

	/// <summary>
	/// Gets or sets the SMPTE UMID (Unique Material Identifier).
	/// </summary>
	/// <remarks>
	/// Only present in Version 1 and later. 64 bytes, with the last 32
	/// set to zero if using basic (32-byte) UMID.
	/// Setting this to null clears a non-zero UMID. A later save writes zeros
	/// instead of those source bytes, including when the version word at
	/// offset 346 is less than 1. Bytes 348-411 that are already zero are not a change.
	/// </remarks>
#pragma warning disable CA1819 // Properties should not return arrays - UMID is a fixed-size identifier
	public byte[]? Umid {
		get => _umid;
		set {
			_umid = value;
			_umidCleared = value is null;
		}
	}
#pragma warning restore CA1819

	/// <summary>
	/// Gets or sets the coding history as a series of lines.
	/// </summary>
	/// <remarks>
	/// Each line describes a step in the audio's history, typically in the format:
	/// A=PCM,F=48000,W=24,M=stereo,T=original
	/// Lines are separated by CR/LF in the file.
	/// </remarks>
	public string? CodingHistory { get; set; }

	/// <summary>
	/// Gets whether this tag has no data.
	/// </summary>
	public bool IsEmpty =>
		string.IsNullOrEmpty (Description) &&
		string.IsNullOrEmpty (Originator) &&
		string.IsNullOrEmpty (OriginatorReference) &&
		string.IsNullOrEmpty (OriginationDate) &&
		string.IsNullOrEmpty (OriginationTime) &&
		TimeReference == 0 &&
		string.IsNullOrEmpty (CodingHistory);

	/// <summary>
	/// Parses a bext chunk from binary data.
	/// </summary>
	/// <param name="data">The bext chunk data (excluding chunk header).</param>
	/// <returns>The parsed tag, or null if invalid.</returns>
	public static BextTag? Parse (BinaryData data)
	{
		if (data.Length < MinimumSize)
			return null;

		var tag = new BextTag ();

		// Parse fixed-length ASCII fields
		tag.Description = ReadAsciiField (data, DescriptionOffset, DescriptionSize);
		tag.Originator = ReadAsciiField (data, OriginatorOffset, OriginatorSize);
		tag.OriginatorReference = ReadAsciiField (data, OriginatorReferenceOffset, OriginatorReferenceSize);
		tag.OriginationDate = ReadAsciiField (data, OriginationDateOffset, OriginationDateSize);
		tag.OriginationTime = ReadAsciiField (data, OriginationTimeOffset, OriginationTimeSize);

		// TimeReference (64-bit LE as low + high DWORDs)
		var timeLow = data.ToUInt32LE (TimeReferenceOffset);
		var timeHigh = data.ToUInt32LE (TimeReferenceOffset + 4);
		tag.TimeReference = timeLow | ((ulong)timeHigh << 32);

		// Version
		tag.Version = data.ToUInt16LE (VersionOffset);

		// UMID (Version 1+)
		if (tag.Version >= 1) {
			var umid = new byte[UmidSize];
			data.Slice (UmidOffset, UmidSize).Span.CopyTo (umid);
			// Only set if non-zero
			bool hasUmid = false;
			for (int i = 0; i < UmidSize; i++) {
				if (umid[i] != 0) {
					hasUmid = true;
					break;
				}
			}
			if (hasUmid)
				tag._umid = umid;
		}

		// CodingHistory (variable length after fixed portion)
		if (data.Length > CodingHistoryOffset) {
			var historyData = data.Slice (CodingHistoryOffset);
			var history = historyData.ToStringLatin1 ().TrimEnd ('\r', '\n', '\0');
			if (!string.IsNullOrEmpty (history))
				tag.CodingHistory = history;
		}

		tag._source = data.ToArray ();
		return tag;
	}

	/// <summary>
	/// True when the modeled fields still match the chunk this tag was parsed from.
	/// </summary>
	internal bool MatchesSource ()
	{
		if (_source is null || UmidClearChangesSource ())
			return false;

		var fresh = Parse (new BinaryData (_source));
		if (fresh is null)
			return false;

		return Description == fresh.Description
			&& Originator == fresh.Originator
			&& OriginatorReference == fresh.OriginatorReference
			&& OriginationDate == fresh.OriginationDate
			&& OriginationTime == fresh.OriginationTime
			&& TimeReference == fresh.TimeReference
			&& Version == fresh.Version
			&& CodingHistory == fresh.CodingHistory
			&& UmidEquals (Umid, fresh.Umid);
	}

	/// <summary>
	/// Why a save that writes this tag is refused, or null. EBU Tech 3285 calls the text fields ASCII; this library reads
	/// and writes them as Latin-1 (ISO 8859-1), so a byte above 0x7F that was read is written back, and a character
	/// beyond U+00FF, which would be written as '?', fails the save, as it does for an ID3v1 field. Only the characters
	/// a field writes count: text past the field's size is cut off.
	/// </summary>
	internal string? Latin1Refusal ()
	{
		foreach (var (name, value, size) in new[] {
			(nameof (Description), Description, DescriptionSize),
			(nameof (Originator), Originator, OriginatorSize),
			(nameof (OriginatorReference), OriginatorReference, OriginatorReferenceSize),
			(nameof (OriginationDate), OriginationDate, OriginationDateSize),
			(nameof (OriginationTime), OriginationTime, OriginationTimeSize),
			(nameof (CodingHistory), CodingHistory, int.MaxValue),
		}) {
			for (var i = 0; value is not null && i < value.Length && i < size; i++) {
				if (value[i] > '\u00FF')
					return $"Cannot save the WAV file: its bext chunk stores Latin-1 text, and {name} ('{value}') has a character Latin-1 cannot hold.";
			}
		}

		return null;
	}

	/// <summary>
	/// Renders this tag to binary data. Text is written as Latin-1, and a character beyond U+00FF as '?'.
	/// </summary>
	/// <returns>The complete bext chunk data.</returns>
	public BinaryData Render ()
	{
		var codingHistoryBytes = string.IsNullOrEmpty (CodingHistory)
			? Array.Empty<byte> ()
			: Latin1Bytes (CodingHistory + "\r\n");

		var totalSize = MinimumSize + codingHistoryBytes.Length;
		using var builder = new BinaryDataBuilder (totalSize);

		// Write fixed-length fields
		WriteField (builder, Description, DescriptionSize);
		WriteField (builder, Originator, OriginatorSize);
		WriteField (builder, OriginatorReference, OriginatorReferenceSize);
		WriteField (builder, OriginationDate, OriginationDateSize);
		WriteField (builder, OriginationTime, OriginationTimeSize);

		// TimeReference (64-bit LE as low + high DWORDs)
		builder.AddUInt32LE ((uint)(TimeReference & 0xFFFFFFFF));
		builder.AddUInt32LE ((uint)(TimeReference >> 32));

		// Version
		builder.AddUInt16LE (Version);

		// UMID (64 bytes)
		if (Umid is not null && Umid.Length == UmidSize) {
			builder.Add (Umid);
		} else {
			builder.Add (new byte[UmidSize]);
		}

		// Loudness and reserved bytes are not modeled. A parsed chunk restores them below.
		builder.Add (new byte[UninterpretedTailSize]);

		// CodingHistory
		if (codingHistoryBytes.Length > 0)
			builder.Add (codingHistoryBytes);

		var rendered = builder.ToBinaryData ();
		if (_source is not { Length: >= MinimumSize })
			return rendered;

		// Keep loudness and reserved bytes this writer does not model.
		// A cleared UMID stays zero. Version 0 reserves that region; do not copy it back
		// after the caller set Umid to null (the version word is at offset 346).
		var bytes = rendered.ToArray ();
		CopyRange (_source, bytes, LoudnessOffset, UninterpretedTailSize);
		if (!_umidCleared && Version < 1 && Umid is null)
			CopyRange (_source, bytes, UmidOffset, UmidSize);

		return new BinaryData (bytes);
	}

	/// <summary>
	/// Assigning null counts as a change only when source bytes 348-411 are non-zero.
	/// </summary>
	bool UmidClearChangesSource ()
	{
		if (!_umidCleared || _source is null || _source.Length < UmidOffset + UmidSize)
			return false;

		for (var i = 0; i < UmidSize; i++) {
			if (_source[UmidOffset + i] != 0)
				return true;
		}

		return false;
	}

	static bool UmidEquals (byte[]? left, byte[]? right)
	{
		if (left is null || right is null)
			return left is null && right is null;

		return left.AsSpan ().SequenceEqual (right);
	}

	static void CopyRange (byte[] source, byte[] destination, int offset, int count)
	{
		if (source.Length < offset + count || destination.Length < offset + count)
			return;

		Array.Copy (source, offset, destination, offset, count);
	}

	static string? ReadAsciiField (BinaryData data, int offset, int size)
	{
		var fieldData = data.Slice (offset, size);
		var str = fieldData.ToStringLatin1 ().TrimEnd ('\0');
		return string.IsNullOrEmpty (str) ? null : str;
	}

	static void WriteField (BinaryDataBuilder builder, string? value, int size)
	{
		var bytes = new byte[size];
		if (!string.IsNullOrEmpty (value)) {
			var encoded = Latin1Bytes (value!);
			var copyLen = Math.Min (encoded.Length, size);
			Array.Copy (encoded, bytes, copyLen);
		}
		builder.Add (bytes);
	}

	// One byte a character, and '?' for a character beyond U+00FF. Written out here because an Encoding's own
	// fallback may put another letter in its place (U+0100 as 'A').
	static byte[] Latin1Bytes (string text)
	{
		var bytes = new byte[text.Length];
		for (var i = 0; i < text.Length; i++)
			bytes[i] = text[i] <= '\u00FF' ? (byte)text[i] : (byte)'?';
		return bytes;
	}
}
