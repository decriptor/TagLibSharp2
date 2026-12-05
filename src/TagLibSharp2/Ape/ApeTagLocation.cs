// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;

namespace TagLibSharp2.Ape;

/// <summary>
/// Locates an APE tag at the end of a buffer. This is the only EOF placement rule.
/// A full footer (magic, version, reserved) at EOF is used when it parses and bit 29 is clear.
/// Bit 29 means the structure is a header. A header has the same layout as a footer but is not one,
/// so locating continues with the other candidate or the ID3v1-only path.
/// Otherwise, if the last 128 bytes start with "TAG", those bytes are ID3v1 and are not audio.
/// When LYRICS200 sits immediately before that tag and the 6 digits before it measure a body
/// that starts at LYRICSBEGIN, the Lyrics3 v2 block is not audio and is not the APE footer.
/// Lyrics3 v1 is the same kind of block when LYRICSEND sits immediately before TAG and
/// LYRICSBEGIN is within 64 KB before that marker. v1 has no size field.
/// The APE footer, if any, is the 32 bytes immediately before LYRICSBEGIN.
/// With no Lyrics3 block, the footer is the 32 bytes at EOF-160.
/// That placement applies only when those 128 bytes start with "TAG".
/// When that structure is not a footer, its size does not fit, or the bytes at the size's start
/// do not parse as the tag, the suffix is still ID3v1 and audio ends at length-128,
/// or at LYRICSBEGIN when a Lyrics3 block is present. An unparseable tag with a size that fits
/// stays as dead bytes in front of the replacement tag, including its footer.
/// Tag size includes the footer and excludes a header. The extra 32 header bytes count only when
/// the computed header start is "APETAGEX".
/// "APETAGEX" contains the letters TAG at offset 3, not offset 0, so the preamble is not ID3v1.
/// </summary>
internal readonly struct ApeTagLocation
{
	/// <summary>
	/// ID3v1 tags are a fixed 128-byte suffix.
	/// </summary>
	public const int Id3v1Size = 128;

	/// <summary>
	/// Lyrics3 v2 starts with this many bytes ("LYRICSBEGIN"). The size field includes them.
	/// </summary>
	private const int LyricsBeginLength = 11;

	/// <summary>
	/// Lyrics3 v2 stores its body size as 6 ASCII digits immediately before "LYRICS200".
	/// </summary>
	private const int LyricsSizeLength = 6;

	/// <summary>
	/// Lyrics3 v2 ends with this many bytes ("LYRICS200"), immediately before ID3v1.
	/// Lyrics3 v1 uses the same length for "LYRICSEND".
	/// </summary>
	private const int LyricsEndLength = 9;

	/// <summary>
	/// Lyrics3 v1 has no size field. Search back at most this far for LYRICSBEGIN.
	/// The tag is not huge; a longer gap is left as audio.
	/// </summary>
	private const int LyricsV1SearchLimit = 64 * 1024;

	/// <summary>
	/// Gets a value indicating whether a usable footer was found.
	/// </summary>
	public bool Found { get; }

	/// <summary>
	/// Gets the parsed footer when <see cref="Found"/> is true.
	/// </summary>
	public ApeTagFooter? Footer { get; }

	/// <summary>
	/// Gets the exclusive end of the APE tag.
	/// ID3v1 bytes start here when no Lyrics3 block is present. Otherwise the Lyrics3 block starts here.
	/// </summary>
	public int TagEnd { get; }

	/// <summary>
	/// Gets the first byte of the tag. A header is included only when its first eight bytes are APETAGEX.
	/// When only ID3v1 is present, this is length-128.
	/// When Lyrics3 precedes ID3v1 and no APE footer precedes LYRICSBEGIN, this is the start of that block.
	/// Equals the buffer length when no tag suffix was found.
	/// </summary>
	public int AudioEnd { get; }

	/// <summary>
	/// Gets the offset of a trailing ID3v1 tag that is not part of the audio, or -1.
	/// Lyrics3 bytes, when present, are not part of this tag.
	/// </summary>
	public int Id3v1Offset { get; }

	/// <summary>
	/// Gets the offset of a Lyrics3 block (LYRICSBEGIN through LYRICS200 or LYRICSEND) between the APE tag and ID3v1, or -1.
	/// </summary>
	public int LyricsOffset { get; }

	/// <summary>
	/// Gets the length of the Lyrics3 block at <see cref="LyricsOffset"/>, or 0 when there is none.
	/// </summary>
	public int LyricsLength { get; }

	/// <summary>
	/// Gets the footer error when <see cref="Found"/> is false.
	/// </summary>
	public string? Error { get; }

	private ApeTagLocation (
		bool found,
		ApeTagFooter? footer,
		int tagEnd,
		int audioEnd,
		int id3v1Offset,
		int lyricsOffset,
		int lyricsLength,
		string? error)
	{
		Found = found;
		Footer = footer;
		TagEnd = tagEnd;
		AudioEnd = audioEnd;
		Id3v1Offset = id3v1Offset;
		LyricsOffset = lyricsOffset;
		LyricsLength = lyricsLength;
		Error = error;
	}

	/// <summary>
	/// Finds the APE footer and the audio offset in front of that tag.
	/// </summary>
	/// <param name="data">The file bytes.</param>
	/// <returns>
	/// The located tag, or a miss. <see cref="AudioEnd"/> is length-128 when only ID3v1 follows the audio,
	/// the start of a Lyrics3 block when that block sits in front of ID3v1 and no APE tag does,
	/// otherwise the buffer length when no bounded tag was found.
	/// </returns>
	public static ApeTagLocation Locate (ReadOnlySpan<byte> data)
	{
		if (data.Length < ApeTagFooter.Size) {
			return Missing (data.Length, $"Data too short for APE tag: {data.Length} bytes");
		}

		// Prefer a full footer at EOF over a footer planted in front of a trailing "TAG".
		// Bit 29 marks a header, which is not a footer even though the bytes parse.
		var eofFooter = ApeTagFooter.Parse (data.Slice (data.Length - ApeTagFooter.Size, ApeTagFooter.Size));
		if (IsFooter (eofFooter)) {
			return FoundAt (data, eofFooter.Footer!, data.Length - ApeTagFooter.Size);
		}

		if (HasTrailingId3v1 (data)) {
			var error = eofFooter.IsSuccess
				? "APE structure at end of file is a header, not a footer"
				: eofFooter.Error!;

			// Lyrics3 v2, when present, occupies the bytes between the APE footer and ID3v1.
			// LYRICS200 is the 9 bytes immediately before TAG. The footer is not at EOF-160.
			if (TryReadLyrics3 (data, out var lyricsOffset, out var lyricsLength)) {
				if (lyricsOffset >= ApeTagFooter.Size) {
					var footerOffset = lyricsOffset - ApeTagFooter.Size;
					var lyricsFooter = ApeTagFooter.Parse (data.Slice (footerOffset, ApeTagFooter.Size));
					if (IsFooter (lyricsFooter)) {
						return FoundAt (data, lyricsFooter.Footer!, footerOffset, lyricsOffset, lyricsLength);
					}

					error = lyricsFooter.IsSuccess
						? "APE structure before Lyrics3 is a header, not a footer"
						: lyricsFooter.Error!;
				}

				return LyricsAndId3 (data.Length, lyricsOffset, lyricsLength, error);
			}

			if (data.Length >= Id3v1Size + ApeTagFooter.Size) {
				var beforeId3 = data.Length - Id3v1Size - ApeTagFooter.Size;
				var id3Footer = ApeTagFooter.Parse (data.Slice (beforeId3, ApeTagFooter.Size));
				if (IsFooter (id3Footer)) {
					return FoundAt (data, id3Footer.Footer!, beforeId3);
				}

				error = id3Footer.IsSuccess
					? "APE structure before ID3v1 is a header, not a footer"
					: id3Footer.Error!;
			}

			return Id3Only (data.Length, error);
		}

		return Missing (
			data.Length,
			eofFooter.IsSuccess
				? "APE structure at end of file is a header, not a footer"
				: eofFooter.Error!);
	}

	/// <summary>
	/// Exclusive end of an APE tag that is not a readable footer at EOF.
	/// Lyrics3 v2 is located from its size field. v1 searches at most 64 KB for LYRICSBEGIN.
	/// The audio in front of that window is not read.
	/// </summary>
	internal static bool TryTagEnd (Stream stream, out long tagEnd)
	{
		tagEnd = 0;
		if (stream.Length < Id3v1Size + ApeTagFooter.Size)
			return false;

		if (HasTrailingId3 (stream)) {
			if (TryLyricsStart (stream, out var lyricsStart)) {
				if (lyricsStart >= ApeTagFooter.Size && IsFooterAt (stream, lyricsStart)) {
					tagEnd = lyricsStart;
					return true;
				}

				return false;
			}

			var beforeId3 = stream.Length - Id3v1Size;
			if (IsFooterAt (stream, beforeId3)) {
				tagEnd = beforeId3;
				return true;
			}

			return false;
		}

		return false;
	}

	/// <summary>
	/// Writes audio, then the replacement tag, then the original Lyrics3 block when
	/// <paramref name="location"/> has one, then a trailing ID3v1 block.
	/// </summary>
	/// <param name="original">The original file bytes.</param>
	/// <param name="location">The location from <see cref="Locate"/> on <paramref name="original"/>.</param>
	/// <param name="tag">The replacement APE tag, or empty when the tag is being removed.</param>
	/// <returns>The rewritten file.</returns>
	public static byte[] Rewrite (ReadOnlySpan<byte> original, ApeTagLocation location, ReadOnlySpan<byte> tag)
	{
		var audioEnd = location.AudioEnd;
		var id3Offset = location.Id3v1Offset;
		var id3Length = id3Offset >= 0 ? Id3v1Size : 0;
		var lyricsOffset = location.LyricsOffset;
		var lyricsLength = lyricsOffset >= 0 ? location.LyricsLength : 0;
		var result = new byte[audioEnd + tag.Length + lyricsLength + id3Length];
		original[..audioEnd].CopyTo (result);
		tag.CopyTo (result.AsSpan (audioEnd));
		var cursor = audioEnd + tag.Length;
		if (lyricsLength > 0) {
			original.Slice (lyricsOffset, lyricsLength).CopyTo (result.AsSpan (cursor));
			cursor += lyricsLength;
		}

		if (id3Length > 0) {
			original.Slice (id3Offset, id3Length).CopyTo (result.AsSpan (cursor));
		}

		return result;
	}

	/// <summary>
	/// Writes the same bytes as <see cref="Rewrite"/> without reading the audio into one buffer.
	/// </summary>
	/// <param name="sourcePath">File whose tail is located and whose front is copied.</param>
	/// <param name="destinationPath">File replaced by the atomic write.</param>
	/// <param name="fileSystem">File system for both paths.</param>
	/// <param name="tag">Replacement APE tag bytes, or empty when the tag is removed.</param>
	/// <param name="cancellationToken">Checked after the source has been opened and the tail located, before the destination is replaced.</param>
	/// <returns>The result of the atomic write.</returns>
	internal static FileWriteResult WriteFromSource (
		string sourcePath,
		string destinationPath,
		IFileSystem? fileSystem,
		byte[] tag,
		CancellationToken cancellationToken = default) =>
		WriteFromSource (sourcePath, destinationPath, fileSystem, () => tag, cancellationToken);

	/// <summary>
	/// Writes the same bytes as <see cref="Rewrite"/> without reading the audio into one buffer, producing the tag bytes
	/// only after the source is opened and verified.
	/// </summary>
	internal static FileWriteResult WriteFromSource (
		string sourcePath,
		string destinationPath,
		IFileSystem? fileSystem,
		Func<byte[]> renderTag,
		CancellationToken cancellationToken = default)
	{
		OpenedFile? source = null;
		byte[]? chunk = null;
		try {
			if (!PathSave.TryOpen (sourcePath, fileSystem, out source, out var error))
				return error;

			chunk = StreamCopy.Rent ();
			var copyBuffer = chunk;
			var opened = source!;
			var fileLength = opened.Length;
			// A suffix past one buffer throws. That is this file's size, so it beats cancellation.
			var suffix = ReadSuffix (opened.Stream, fileLength, copyBuffer, out var suffixStart);

			if (cancellationToken.IsCancellationRequested)
				return FileWriteResult.Failure ("Failed to re-read source file: Operation was cancelled");

			var tag = renderTag ();
			var written = PathSave.Replace (destinationPath, opened, output =>
				CopyRewrite (opened.Stream, output, suffix, suffixStart, tag, copyBuffer));
			source = null;
			return written;
		} catch (Exception ex) when (PathSave.IsReadFailure (ex)) {
			return PathSave.ReadFailure (ex);
		} finally {
			source?.Dispose ();
			if (chunk is not null)
				StreamCopy.Return (chunk);
		}
	}

	// Locate only inspects the tail. Offsets from that tail are shifted by where the tail started.
	static void CopyRewrite (Stream source, Stream destination, byte[] suffix, long suffixStart, ReadOnlySpan<byte> tag, byte[] chunk)
	{
		var location = Locate (suffix);
		var audioEnd = suffixStart + location.AudioEnd;
		if (audioEnd > 0) {
			if (source.Position != 0)
				source.Position = 0;
			StreamCopy.Copy (source, destination, audioEnd, chunk);
		}

		if (tag.Length > 0)
			StreamCopy.Write (destination, tag, chunk);

		if (location.LyricsOffset >= 0 && location.LyricsLength > 0)
			StreamCopy.Write (destination, suffix.AsSpan (location.LyricsOffset, location.LyricsLength), chunk);

		if (location.Id3v1Offset >= 0)
			StreamCopy.Write (destination, suffix.AsSpan (location.Id3v1Offset, Id3v1Size), chunk);
	}

	// The probe is large enough to see a footer, ID3v1, and a Lyrics3 size field.
	// A tag or lyrics block that starts further forward is read on a later pass.
	const int ProbeTail = Id3v1Size + LyricsEndLength + LyricsSizeLength + (ApeTagFooter.Size * 2);

	static byte[] ReadSuffix (Stream source, long fileLength, byte[] chunk, out long suffixStart)
	{
		if (fileLength <= 0) {
			suffixStart = 0;
			return [];
		}

		var count = (int)Math.Min (fileLength, ProbeTail);
		suffixStart = fileLength - count;
		var suffix = ReadAt (source, suffixStart, count, chunk);
		for (var pass = 0; pass < 4 && suffixStart > 0; pass++) {
			var earliest = EarliestNeeded (suffix, suffixStart, fileLength);
			if (earliest < 0)
				earliest = 0;
			if (earliest >= suffixStart)
				break;

			var next = fileLength - earliest;
			if (next > int.MaxValue)
				throw new InvalidOperationException ("The APE tag does not fit in one buffer");

			suffixStart = earliest;
			suffix = ReadAt (source, suffixStart, (int)next, chunk);
		}

		return suffix;
	}

	static byte[] ReadAt (Stream source, long position, int count, byte[] chunk)
	{
		if (count <= 0)
			return [];

		if (source.Position != position)
			source.Position = position;

		var bytes = new byte[count];
		StreamCopy.Read (source, bytes, 0, count, chunk);
		return bytes;
	}

	static long EarliestNeeded (ReadOnlySpan<byte> tail, long tailStart, long fileLength)
	{
		if (fileLength < ApeTagFooter.Size || tail.Length < ApeTagFooter.Size)
			return tailStart;

		var eofFooterPos = fileLength - ApeTagFooter.Size;
		if (eofFooterPos >= tailStart) {
			var rel = (int)(eofFooterPos - tailStart);
			var eofFooter = ApeTagFooter.Parse (tail.Slice (rel, ApeTagFooter.Size));
			if (IsFooter (eofFooter))
				return TagBytesStart (eofFooter.Footer!, eofFooterPos + ApeTagFooter.Size);
		}

		if (!HasTrailingId3v1 (tail))
			return tailStart;

		if (TryReadLyrics3 (tail, out var lyricsOffset, out _)) {
			// The APE footer is the 32 bytes before LYRICSBEGIN. Read them first when the tail holds only part of them.
			if (lyricsOffset < ApeTagFooter.Size)
				return tailStart + lyricsOffset - ApeTagFooter.Size;

			var footerRel = lyricsOffset - ApeTagFooter.Size;
			var lyricsFooter = ApeTagFooter.Parse (tail.Slice (footerRel, ApeTagFooter.Size));
			if (IsFooter (lyricsFooter))
				return TagBytesStart (lyricsFooter.Footer!, tailStart + lyricsOffset);

			return tailStart;
		}

		var lyricsStart = LyricsExtent (tail, tailStart, fileLength);
		if (lyricsStart < tailStart)
			return lyricsStart;

		if (tail.Length >= Id3v1Size + ApeTagFooter.Size) {
			var before = tail.Length - Id3v1Size - ApeTagFooter.Size;
			var id3Footer = ApeTagFooter.Parse (tail.Slice (before, ApeTagFooter.Size));
			if (IsFooter (id3Footer))
				return TagBytesStart (id3Footer.Footer!, tailStart + before + ApeTagFooter.Size);
		}

		return tailStart;
	}

	static long LyricsExtent (ReadOnlySpan<byte> tail, long tailStart, long fileLength)
	{
		var endFile = fileLength - Id3v1Size - LyricsEndLength;
		if (endFile < 0 || endFile < tailStart)
			return tailStart;

		var endRel = (int)(endFile - tailStart);
		if (endRel + LyricsEndLength > tail.Length)
			return tailStart;

		if (tail.Slice (endRel, LyricsEndLength).SequenceEqual ("LYRICS200"u8)) {
			var sizeRel = endRel - LyricsSizeLength;
			if (sizeRel < 0 || !TryDecimal (tail.Slice (sizeRel, LyricsSizeLength), out var bodySize))
				return tailStart;

			var begin = tailStart + sizeRel - bodySize - ApeTagFooter.Size;
			return begin < 0 ? 0 : begin;
		}

		if (tail.Slice (endRel, LyricsEndLength).SequenceEqual ("LYRICSEND"u8)) {
			var search = endFile - LyricsV1SearchLimit - ApeTagFooter.Size;
			return search < 0 ? 0 : search;
		}

		return tailStart;
	}

	static bool TryDecimal (ReadOnlySpan<byte> digits, out int value)
	{
		value = 0;
		foreach (var digit in digits) {
			if (digit is < (byte)'0' or > (byte)'9')
				return false;

			value = (value * 10) + (digit - (byte)'0');
		}

		return true;
	}

	// The first byte a path save reads for the tag that ends at tagEnd. It takes in the 32 bytes a header would use when
	// bit 31 claims one, so that Locate can apply ApeTagFooter.HeaderIn to them; it sizes a read and decides nothing.
	static long TagBytesStart (ApeTagFooter footer, long tagEnd)
	{
		if (footer.TagSize < (uint)ApeTagFooter.Size || footer.TagSize > (ulong)tagEnd)
			return tagEnd - ApeTagFooter.Size;

		return footer.CanHaveHeader (tagEnd, 0) ? footer.HeaderStart (tagEnd) : tagEnd - (long)footer.TagSize;
	}

	private static bool HasTrailingId3v1 (ReadOnlySpan<byte> data) =>
		data.Length >= Id3v1Size &&
		data.Slice (data.Length - Id3v1Size, 3).SequenceEqual ("TAG"u8);

	/// <summary>
	/// The end of the audio of a stream that holds no readable APE tag (<see cref="ApeTagTail.TryRead(Stream, bool, out byte[], out long)"/>
	/// said so): in front of a Lyrics3 block or an ID3v1 tag, as <see cref="Locate"/> places <see cref="AudioEnd"/>, else
	/// the end of the stream.
	/// </summary>
	internal static long AudioEndWithoutApeTag (Stream stream)
	{
		if (stream.Length < Id3v1Size || !HasTrailingId3 (stream))
			return stream.Length;

		return TryLyricsStart (stream, out var lyricsStart) ? lyricsStart : stream.Length - Id3v1Size;
	}

	static bool HasTrailingId3 (Stream stream)
	{
		var marker = ReadExact (stream, stream.Length - Id3v1Size, 3);
		return marker.Length == 3
			&& marker[0] == (byte)'T'
			&& marker[1] == (byte)'A'
			&& marker[2] == (byte)'G';
	}

	static bool IsFooterAt (Stream stream, long end)
	{
		var bytes = ReadExact (stream, end - ApeTagFooter.Size, ApeTagFooter.Size);
		if (bytes.Length != ApeTagFooter.Size)
			return false;

		var parsed = ApeTagFooter.Parse (bytes);
		return parsed.IsSuccess && parsed.Footer is { IsHeader: false };
	}

	static bool TryLyricsStart (Stream stream, out long lyricsStart)
	{
		lyricsStart = -1;
		var endOffset = stream.Length - Id3v1Size - LyricsEndLength;
		var marker = ReadExact (stream, endOffset, LyricsEndLength);
		if (marker.Length != LyricsEndLength)
			return false;

		if (marker.AsSpan ().SequenceEqual ("LYRICS200"u8))
			return TryLyrics3V2Start (stream, endOffset, out lyricsStart);

		if (marker.AsSpan ().SequenceEqual ("LYRICSEND"u8))
			return TryLyrics3V1Start (stream, endOffset, out lyricsStart);

		return false;
	}

	static bool TryLyrics3V2Start (Stream stream, long endOffset, out long lyricsStart)
	{
		lyricsStart = -1;
		var sizeOffset = endOffset - LyricsSizeLength;
		if (sizeOffset < LyricsBeginLength)
			return false;

		var sizeDigits = ReadExact (stream, sizeOffset, LyricsSizeLength);
		if (sizeDigits.Length != LyricsSizeLength)
			return false;

		var bodySize = 0;
		foreach (var digit in sizeDigits) {
			if (digit is < (byte)'0' or > (byte)'9')
				return false;

			bodySize = (bodySize * 10) + (digit - (byte)'0');
		}

		if (bodySize < LyricsBeginLength || bodySize > sizeOffset)
			return false;

		var begin = sizeOffset - bodySize;
		var magic = ReadExact (stream, begin, LyricsBeginLength);
		if (!magic.AsSpan ().SequenceEqual ("LYRICSBEGIN"u8))
			return false;

		lyricsStart = begin;
		return true;
	}

	static bool TryLyrics3V1Start (Stream stream, long endOffset, out long lyricsStart)
	{
		lyricsStart = -1;
		var searchFrom = endOffset - LyricsV1SearchLimit;
		if (searchFrom < 0)
			searchFrom = 0;

		var length = endOffset - searchFrom;
		if (length < LyricsBeginLength || length > int.MaxValue)
			return false;

		var window = ReadExact (stream, searchFrom, (int)length);
		if (window.Length != length)
			return false;

		ReadOnlySpan<byte> beginMarker = "LYRICSBEGIN"u8;
		for (var i = window.Length - beginMarker.Length; i >= 0; i--) {
			if (!window.AsSpan (i, beginMarker.Length).SequenceEqual (beginMarker))
				continue;

			lyricsStart = searchFrom + i;
			return true;
		}

		return false;
	}

	static byte[] ReadExact (Stream stream, long position, int count)
	{
		if (count <= 0 || position < 0 || position > stream.Length - count)
			return [];

		stream.Position = position;
		var bytes = StreamBytes.ReadAtMost (stream, count);
		return bytes.Length == count ? bytes : [];
	}

	private static bool IsFooter (ApeTagFooterParseResult parsed) =>
		parsed.IsSuccess && !parsed.Footer!.IsHeader;

	private static ApeTagLocation FoundAt (
		ReadOnlySpan<byte> data,
		ApeTagFooter footer,
		int footerOffset,
		int lyricsOffset = -1,
		int lyricsLength = 0)
	{
		var tagEnd = footerOffset + ApeTagFooter.Size;
		// TagSize includes the footer and excludes a header. Add the header only when those bytes are APETAGEX.
		var total = (long)footer.TagSize + HeaderSpan (data, footer, tagEnd);
		// A size that fits is not the tag when those bytes do not parse. Keep the footer
		// and the over-claimed span; the next branches end the audio at the footer or the lyrics/ID3 boundary.
		var sizeFits = total >= ApeTagFooter.Size && total <= tagEnd;
		var bounded = sizeFits && ItemsMatch (data, footer, tagEnd);
		var boundError = sizeFits
			? $"APE tag items do not parse ({footer.TagSize} bytes ending at {tagEnd})"
			: $"APE tag size ({footer.TagSize}) exceeds data length ({tagEnd})";
		if (!bounded && lyricsOffset >= 0) {
			return LyricsAndId3 (data.Length, lyricsOffset, lyricsLength, boundError);
		}

		if (!bounded && tagEnd == data.Length - Id3v1Size && HasTrailingId3v1 (data)) {
			return Id3Only (data.Length, boundError);
		}

		var audioEnd = bounded ? tagEnd - (int)total : data.Length;
		var id3Offset = -1;
		if (bounded && lyricsOffset >= 0) {
			id3Offset = data.Length - Id3v1Size;
		} else if (bounded && tagEnd < data.Length) {
			id3Offset = tagEnd;
		}

		if (lyricsOffset < 0) {
			lyricsLength = 0;
		}

		return new ApeTagLocation (true, footer, tagEnd, audioEnd, id3Offset, lyricsOffset, lyricsLength, null);
	}

	/// <summary>
	/// Lyrics3 sits immediately before ID3v1.
	/// v2: the 9 bytes before TAG are LYRICS200, and the 6 ASCII digits before that are the decimal size
	/// of the body, which includes LYRICSBEGIN and excludes the size field and LYRICS200.
	/// v1: the 9 bytes before TAG are LYRICSEND. There is no size field. The block is the nearest
	/// LYRICSBEGIN within <see cref="LyricsV1SearchLimit"/> through LYRICSEND.
	/// A size that does not land on LYRICSBEGIN, or LYRICSEND with no begin inside that bound, is not lyrics.
	/// </summary>
	private static bool TryReadLyrics3 (ReadOnlySpan<byte> data, out int lyricsOffset, out int lyricsLength)
	{
		lyricsOffset = -1;
		lyricsLength = 0;

		var id3Offset = data.Length - Id3v1Size;
		var endOffset = id3Offset - LyricsEndLength;
		if (endOffset < 0)
			return false;

		if (data.Slice (endOffset, LyricsEndLength).SequenceEqual ("LYRICS200"u8))
			return TryReadLyrics3V2 (data, id3Offset, endOffset, out lyricsOffset, out lyricsLength);

		if (data.Slice (endOffset, LyricsEndLength).SequenceEqual ("LYRICSEND"u8))
			return TryReadLyrics3V1 (data, id3Offset, endOffset, out lyricsOffset, out lyricsLength);

		return false;
	}

	private static bool TryReadLyrics3V2 (
		ReadOnlySpan<byte> data,
		int id3Offset,
		int endOffset,
		out int lyricsOffset,
		out int lyricsLength)
	{
		lyricsOffset = -1;
		lyricsLength = 0;

		var sizeOffset = endOffset - LyricsSizeLength;
		if (sizeOffset < LyricsBeginLength)
			return false;

		var bodySize = 0;
		var sizeDigits = data.Slice (sizeOffset, LyricsSizeLength);
		foreach (var digit in sizeDigits) {
			if (digit is < (byte)'0' or > (byte)'9')
				return false;

			bodySize = (bodySize * 10) + (digit - (byte)'0');
		}

		// The body must contain at least LYRICSBEGIN and must start inside the buffer.
		if (bodySize < LyricsBeginLength || bodySize > sizeOffset)
			return false;

		var begin = sizeOffset - bodySize;
		if (!data.Slice (begin, LyricsBeginLength).SequenceEqual ("LYRICSBEGIN"u8))
			return false;

		lyricsOffset = begin;
		lyricsLength = id3Offset - begin;
		return true;
	}

	private static bool TryReadLyrics3V1 (
		ReadOnlySpan<byte> data,
		int id3Offset,
		int endOffset,
		out int lyricsOffset,
		out int lyricsLength)
	{
		lyricsOffset = -1;
		lyricsLength = 0;

		// Search back from LYRICSEND. The nearest LYRICSBEGIN within 64 KB starts the block.
		ReadOnlySpan<byte> beginMarker = "LYRICSBEGIN"u8;
		var searchFrom = endOffset - LyricsV1SearchLimit;
		if (searchFrom < 0)
			searchFrom = 0;

		var begin = -1;
		for (var i = endOffset - beginMarker.Length; i >= searchFrom; i--) {
			if (data.Slice (i, beginMarker.Length).SequenceEqual (beginMarker)) {
				begin = i;
				break;
			}
		}

		if (begin < 0)
			return false;

		lyricsOffset = begin;
		lyricsLength = id3Offset - begin;
		return true;
	}

	/// <summary>
	/// True when <paramref name="footer"/>'s item region, ending at <paramref name="tagEnd"/>, parses
	/// as that many items. An empty tag is only the footer. A size that fits but does not parse is not a tag.
	/// </summary>
	internal static bool ItemsMatch (ReadOnlySpan<byte> data, ApeTagFooter footer, int tagEnd)
	{
		if (footer.TagSize < (uint)ApeTagFooter.Size || tagEnd < ApeTagFooter.Size || footer.TagSize > (uint)tagEnd)
			return false;

		// The rules ApeTag.Parse and the skip read (ApeTagTail.TryWithoutCovers) apply, so every read entry takes the same
		// bytes for a tag: the count fits the bytes, each item measures, and fewer items than declared count only when
		// they fill the block (a declared count of 0 reads no item, whatever follows).
		var itemsSize = (int)footer.TagSize - ApeTagFooter.Size;
		if (ApeTag.ItemBudgetError (footer.ItemCount, itemsSize) is not null)
			return false;

		var itemsStart = tagEnd - (int)footer.TagSize;
		var items = data.Slice (itemsStart, itemsSize);
		var offset = 0;
		var parsed = 0;
		while (ApeTag.MoreItems (offset, items.Length, parsed, footer.ItemCount)) {
			// The item rules of ApeTagItem.Parse, without copying the value.
			if (!ApeTagItem.TryMeasure (items[offset..], items.Length - offset, out var consumed) || consumed <= 0)
				return false;

			offset += (int)consumed;
			parsed++;
		}

		return ApeTag.CountMismatchError (footer.ItemCount, parsed, offset, items.Length) is null;
	}

	/// <summary>
	/// The 32 bytes of a header when the tag that ends at <paramref name="tagEnd"/> in <paramref name="data"/> has one
	/// by <see cref="ApeTagFooter.HeaderIn"/>, else 0. A header cannot start before <paramref name="floor"/>.
	/// </summary>
	internal static int HeaderSpan (ReadOnlySpan<byte> data, ApeTagFooter footer, long tagEnd, long floor = 0)
	{
		var at = footer.HeaderStart (tagEnd);
		return footer.CanHaveHeader (tagEnd, floor) && at < data.Length && footer.HeaderIn (data[(int)at..]) ? ApeTagFooter.Size : 0;
	}

	/// <summary>
	/// <see cref="HeaderSpan(ReadOnlySpan{byte}, ApeTagFooter, long, long)"/> for a tag that ends at <paramref name="tagEnd"/> in a
	/// seekable stream. The header's first bytes are read only when bit 31 claims one.
	/// </summary>
	internal static int HeaderSpan (Stream stream, ApeTagFooter footer, long tagEnd, long floor = 0)
	{
		var at = footer.HeaderStart (tagEnd);
		if (!footer.CanHaveHeader (tagEnd, floor) || at >= stream.Length)
			return 0;

		stream.Position = at;
		return footer.HeaderIn (StreamBytes.ReadAtMost (stream, ApeTagFooter.Magic.Length)) ? ApeTagFooter.Size : 0;
	}

	private static ApeTagLocation Missing (int length, string error) =>
		new (false, null, length, length, -1, -1, 0, error);

	private static ApeTagLocation Id3Only (int length, string error)
	{
		var id3Offset = length - Id3v1Size;
		return new (false, null, id3Offset, id3Offset, id3Offset, -1, 0, error);
	}

	private static ApeTagLocation LyricsAndId3 (int length, int lyricsOffset, int lyricsLength, string error)
	{
		var id3Offset = length - Id3v1Size;
		return new (false, null, lyricsOffset, lyricsOffset, id3Offset, lyricsOffset, lyricsLength, error);
	}
}
