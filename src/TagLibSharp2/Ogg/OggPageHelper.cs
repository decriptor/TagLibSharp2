// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using TagLibSharp2.Core;

namespace TagLibSharp2.Ogg;

/// <summary>
/// Shared utilities for parsing and building Ogg pages.
/// </summary>
/// <remarks>
/// This class contains common functionality used by <see cref="OggVorbisFile"/>,
/// <see cref="OggOpusFile"/>, and <see cref="OggFlacFile"/> to avoid code duplication.
/// </remarks>
internal static class OggPageHelper
{
	/// <summary>
	/// Maximum number of segments per Ogg page.
	/// </summary>
	/// <remarks>
	/// Per RFC 3533 Section 6, the segment count field is a single byte (0-255).
	/// Each segment can hold up to 255 bytes, so the maximum page payload is 65,025 bytes.
	/// Packets larger than this must be split across multiple pages using continuation.
	/// </remarks>
	internal const int MaxSegmentsPerPage = 255;

	/// <summary>
	/// Maximum payload of one Ogg page, in bytes.
	/// </summary>
	const int MaxBytesPerPage = MaxSegmentsPerPage * 255;

	/// <summary>
	/// Maximum allowed packet size when extracting headers (16 MB).
	/// </summary>
	/// <remarks>
	/// This limit prevents DoS attacks via memory exhaustion from malicious files that
	/// claim packets spanning many pages. 16 MB is generous for audio metadata - even
	/// large album art rarely exceeds 10 MB.
	/// </remarks>
	internal const int MaxPacketSize = 16 * 1024 * 1024;

	/// <summary>
	/// Pages read while reassembling Vorbis and Opus header packets.
	/// </summary>
	/// <remarks>
	/// https://xiph.org/ogg/doc/framing.html: a lacing value of 255 continues a packet, and a
	/// full page holds 255 such segments (<see cref="MaxBytesPerPage"/> bytes). A packet of
	/// <see cref="MaxPacketSize"/> fills (<see cref="MaxPacketSize"/> / <see cref="MaxBytesPerPage"/>)
	/// of those pages and needs one more page to terminate it, including a lacing value of 0 when
	/// the length is an exact multiple of <see cref="MaxBytesPerPage"/>. Vorbis places that packet
	/// after a one-page identification header and before a one-page setup header. One less stops
	/// on the comment and drops the setup page. FLAC does not use this cap;
	/// see <see cref="MaxFlacHeaderPages"/>.
	/// </remarks>
	internal const int MaxHeaderPages = (MaxPacketSize / MaxBytesPerPage) + 3;

	/// <summary>
	/// Pages the Ogg FLAC metadata walk may read before the first audio page.
	/// </summary>
	/// <remarks>
	/// RFC 9639 section 10.1 lets metadata packets span pages. A picture from flac --ogg can use
	/// far more pages than <see cref="MaxHeaderPages"/>. The per-packet size cap still bounds
	/// memory. Reaching this budget before the audio page is a failed walk, not an audio offset.
	/// </remarks>
	internal const int MaxFlacHeaderPages = 10_000;

	/// <summary>
	/// Reads an Ogg page and extracts individual packets based on segment table.
	/// </summary>
	/// <param name="data">The binary data to parse.</param>
	/// <param name="validateCrc">Whether to validate CRC checksum.</param>
	/// <returns>The parse result containing page and extracted packets.</returns>
	public static OggPageWithSegmentsResult ReadOggPageWithSegments (ReadOnlySpan<byte> data, bool validateCrc = false)
	{
		const int minHeaderSize = 27;

		if (data.Length < minHeaderSize)
			return OggPageWithSegmentsResult.Failure ("Data too short");

		// Read basic page structure (validates magic and CRC if requested)
		var pageResult = OggPage.Read (data, validateCrc);
		if (!pageResult.IsSuccess)
			return OggPageWithSegmentsResult.Failure (pageResult.Error ?? "Unknown error");

		// Extract segment table info - magic already validated by OggPage.Read
		var segmentCount = data[26];
		if (data.Length < 27 + segmentCount)
			return OggPageWithSegmentsResult.Failure ("Data too short for segment table");

		var segmentTable = data.Slice (27, segmentCount);

		// Extract packets from segments
		// A segment of 255 bytes means the packet continues
		// A segment < 255 bytes ends the packet
		var segments = new List<byte[]> ();
		var isPacketComplete = new List<bool> ();
		var currentPacket = new List<byte> ();
		var pageDataOffset = 0;

		for (var i = 0; i < segmentCount; i++) {
			var segmentSize = segmentTable[i];
			if (pageDataOffset + segmentSize > pageResult.Page.Data.Length)
				break;

			// Add segment to current packet using efficient batch copy
			var segmentData = pageResult.Page.Data.Span.Slice (pageDataOffset, segmentSize);
			AppendSpanToList (currentPacket, segmentData);

			pageDataOffset += segmentSize;

			// If segment < 255, packet is complete
			if (segmentSize < 255) {
				segments.Add (currentPacket.ToArray ());
				isPacketComplete.Add (true);
				currentPacket.Clear ();
			}
		}

		// If there's remaining data in currentPacket, it continues to next page
		if (currentPacket.Count > 0) {
			segments.Add (currentPacket.ToArray ());
			isPacketComplete.Add (false);
		}

		return OggPageWithSegmentsResult.Success (pageResult.Page, pageResult.BytesConsumed, segments, isPacketComplete);
	}

	/// <summary>
	/// The granule of the last page in <paramref name="first"/> followed by <paramref name="second"/>, as if they were
	/// one buffer, whose granule is not -1. The readers pass the header pages and the one page the duration comes
	/// from, so an end-of-stream flag can only be on a header page, where RFC 3533 §6 ("the last page of a logical
	/// bitstream") does not put it: the flag does not pick the granule, and every entry point reads the same whatever
	/// flags a read rebuilds its header pages with (#190).
	/// </summary>
	internal static ulong FindLastGranulePosition (ReadOnlySpan<byte> first, ReadOnlySpan<byte> second)
	{
		var data = new JoinedBytes (first, second);
		ulong lastGranulePosition = 0;
		var offset = 0;

		// A page with no segments is 27 bytes (RFC 3533 §6), so one may start exactly 27 bytes from the end (#189).
		while (offset <= data.Length - 27) {
			// Look for "OggS" magic
			if (data[offset] == 'O' && data[offset + 1] == 'g' &&
				data[offset + 2] == 'g' && data[offset + 3] == 'S') {

				// Read granule position (8 bytes little-endian at offset 6)
				var granule = (ulong)data[offset + 6] |
					((ulong)data[offset + 7] << 8) |
					((ulong)data[offset + 8] << 16) |
					((ulong)data[offset + 9] << 24) |
					((ulong)data[offset + 10] << 32) |
					((ulong)data[offset + 11] << 40) |
					((ulong)data[offset + 12] << 48) |
					((ulong)data[offset + 13] << 56);

				// Only update if this looks like a valid granule position
				// (not -1 which is used for non-audio pages)
				if (granule != 0xFFFFFFFFFFFFFFFF)
					lastGranulePosition = granule;

				// Skip to after this page to find next page
				var segmentCount = data[offset + 26];
				if (offset + 27 + segmentCount <= data.Length) {
					var pageDataSize = 0;
					for (var i = 0; i < segmentCount; i++)
						pageDataSize += data[offset + 27 + i];

					var totalPageSize = 27 + segmentCount + pageDataSize;
					// Verify the entire page fits in the data (handles truncated files)
					if (offset + totalPageSize > data.Length)
						break;

					offset += totalPageSize;
					continue;
				}
			}

			offset++;
		}

		return lastGranulePosition;
	}

	// Two spans read as one buffer, so a scan over both does not have to join them.
	readonly ref struct JoinedBytes
	{
		readonly ReadOnlySpan<byte> _first;
		readonly ReadOnlySpan<byte> _second;

		public JoinedBytes (ReadOnlySpan<byte> first, ReadOnlySpan<byte> second)
		{
			_first = first;
			_second = second;
		}

		public int Length => _first.Length + _second.Length;

		public byte this[int index] => index < _first.Length ? _first[index] : _second[index - _first.Length];
	}

	/// <summary>
	/// Builds an Ogg page from multiple packets with proper segment boundaries.
	/// </summary>
	/// <param name="packets">The packets to include in the page.</param>
	/// <param name="flags">Page flags (BOS, EOS, continuation).</param>
	/// <param name="granulePosition">The granule position for this page.</param>
	/// <param name="serialNumber">The stream serial number.</param>
	/// <param name="sequenceNumber">The page sequence number.</param>
	/// <returns>The built Ogg page as a byte array.</returns>
	/// <exception cref="ArgumentException">
	/// Thrown when packets require more than 255 segments. Per RFC 3533, the segment
	/// count field is a single byte, limiting each page to 255 segments maximum.
	/// Large packets must be split across multiple pages.
	/// </exception>
	public static byte[] BuildOggPage (byte[][] packets, OggPageFlags flags, ulong granulePosition,
		uint serialNumber, uint sequenceNumber)
	{
		// Build segment table - each packet needs proper segmentation
		var segments = new List<byte> ();
		var totalDataSize = 0;

		foreach (var packet in packets) {
			var remaining = packet.Length;
			while (remaining >= 255) {
				segments.Add (255);
				remaining -= 255;
			}
			// Final segment < 255 marks end of this packet
			segments.Add ((byte)remaining);
			totalDataSize += packet.Length;
		}

		// Ensure at least one segment
		if (segments.Count == 0)
			segments.Add (0);

		// RFC 3533: Segment count is a single byte, max 255 segments per page
		if (segments.Count > MaxSegmentsPerPage)
			throw new ArgumentException (
				$"Packets require {segments.Count} segments, but Ogg pages support at most {MaxSegmentsPerPage}. " +
				"Large packets must be split across multiple pages.", nameof (packets));

		var headerSize = 27 + segments.Count;
		var page = new byte[headerSize + totalDataSize];

		// Magic "OggS"
		page[0] = (byte)'O';
		page[1] = (byte)'g';
		page[2] = (byte)'g';
		page[3] = (byte)'S';

		// Version
		page[4] = 0;

		// Flags
		page[5] = (byte)flags;

		// Granule position (8 bytes LE)
		for (var i = 0; i < 8; i++)
			page[6 + i] = (byte)(granulePosition >> (i * 8));

		// Serial number (4 bytes LE)
		for (var i = 0; i < 4; i++)
			page[14 + i] = (byte)(serialNumber >> (i * 8));

		// Sequence number (4 bytes LE)
		for (var i = 0; i < 4; i++)
			page[18 + i] = (byte)(sequenceNumber >> (i * 8));

		// CRC placeholder (will be calculated)
		page[22] = 0;
		page[23] = 0;
		page[24] = 0;
		page[25] = 0;

		// Segment count
		page[26] = (byte)segments.Count;

		// Segment table
		for (var i = 0; i < segments.Count; i++)
			page[27 + i] = segments[i];

		// Data - concatenate all packets
		var dataOffset = headerSize;
		foreach (var packet in packets) {
			packet.CopyTo (page, dataOffset);
			dataOffset += packet.Length;
		}

		// Calculate and set CRC
		var crc = OggCrc.Calculate (page);
		page[22] = (byte)(crc & 0xFF);
		page[23] = (byte)((crc >> 8) & 0xFF);
		page[24] = (byte)((crc >> 16) & 0xFF);
		page[25] = (byte)((crc >> 24) & 0xFF);

		return page;
	}

	/// <summary>
	/// Builds multiple Ogg pages for a large packet that exceeds the single-page segment limit.
	/// </summary>
	/// <remarks>
	/// Per RFC 3533, a page has at most 255 lacing values. A lacing value of 255 means the
	/// packet continues, so a packet whose size is a positive multiple of 65025 ends with a
	/// lacing value of 0 on the next page. Pages that do not finish the packet use granule
	/// position -1. The page that finishes the packet uses <paramref name="granulePosition"/>.
	/// </remarks>
	/// <param name="packet">The packet data to split across pages.</param>
	/// <param name="firstPageFlags">Flags for the first page (subsequent pages use Continuation).</param>
	/// <param name="granulePosition">Granule position of the page that finishes the packet.</param>
	/// <param name="serialNumber">The stream serial number.</param>
	/// <param name="startSequence">The starting sequence number.</param>
	/// <returns>Array of Ogg pages containing the packet, and the next sequence number to use.</returns>
	public static (byte[][] Pages, uint NextSequence) BuildMultiPagePacket (
		byte[] packet,
		OggPageFlags firstPageFlags,
		ulong granulePosition,
		uint serialNumber,
		uint startSequence)
	{
		const int maxSegmentsPerPage = 255;
		const int maxBytesPerSegment = 255;
		const int maxBytesPerPage = maxSegmentsPerPage * maxBytesPerSegment; // 65025

		// If packet fits in one page, use BuildOggPage
		var segmentsNeeded = (packet.Length / maxBytesPerSegment) + (packet.Length % maxBytesPerSegment != 0 ? 1 : 0);
		if (packet.Length % maxBytesPerSegment == 0 && packet.Length > 0)
			segmentsNeeded++; // Need a 0-byte terminator segment

		if (segmentsNeeded <= maxSegmentsPerPage) {
			var page = BuildOggPage ([packet], firstPageFlags, granulePosition, serialNumber, startSequence);
			return ([page], startSequence + 1);
		}

		// Split packet across multiple pages. A full page is 255 lacing values of 255.
		// When that also ends the packet, the terminating 0 lacing does not fit and is
		// emitted afterwards — storing 256 in the segment-count byte would wrap to 0.
		var pages = new List<byte[]> ();
		var packetOffset = 0;
		var sequenceNumber = startSequence;
		var packetFinished = false;

		while (packetOffset < packet.Length) {
			var isFirstPage = packetOffset == 0;
			var remaining = packet.Length - packetOffset;
			var pageDataSize = Math.Min (remaining, maxBytesPerPage);

			// Build segment table for this page
			var segments = new List<byte> ();
			var bytesInPage = pageDataSize;
			while (bytesInPage >= maxBytesPerSegment) {
				segments.Add (maxBytesPerSegment);
				bytesInPage -= maxBytesPerSegment;
			}

			// A page that already holds 255 segments cannot also carry the terminating 0.
			var consumedAllRemaining = packetOffset + pageDataSize >= packet.Length;
			if (consumedAllRemaining && segments.Count < maxSegmentsPerPage) {
				segments.Add ((byte)bytesInPage);
				packetFinished = true;
			} else if (!consumedAllRemaining && bytesInPage > 0)
				segments.Add ((byte)bytesInPage);

			// Build page header
			var pageFlags = isFirstPage ? firstPageFlags : OggPageFlags.Continuation;
			var headerSize = 27 + segments.Count;
			var page = new byte[headerSize + pageDataSize];

			// Magic "OggS"
			page[0] = (byte)'O';
			page[1] = (byte)'g';
			page[2] = (byte)'g';
			page[3] = (byte)'S';

			// Version
			page[4] = 0;

			// Flags
			page[5] = (byte)pageFlags;

			// No packet finishes on this page: granule -1. The finishing page uses the caller's granule.
			var gp = packetFinished ? granulePosition : ulong.MaxValue;
			for (var i = 0; i < 8; i++) {
				page[6 + i] = (byte)(gp & 0xFF);
				gp >>= 8;
			}

			// Serial number (4 bytes little-endian)
			page[14] = (byte)(serialNumber & 0xFF);
			page[15] = (byte)((serialNumber >> 8) & 0xFF);
			page[16] = (byte)((serialNumber >> 16) & 0xFF);
			page[17] = (byte)((serialNumber >> 24) & 0xFF);

			// Sequence number (4 bytes little-endian)
			page[18] = (byte)(sequenceNumber & 0xFF);
			page[19] = (byte)((sequenceNumber >> 8) & 0xFF);
			page[20] = (byte)((sequenceNumber >> 16) & 0xFF);
			page[21] = (byte)((sequenceNumber >> 24) & 0xFF);

			// CRC placeholder (will be calculated below)
			page[22] = 0;
			page[23] = 0;
			page[24] = 0;
			page[25] = 0;

			// Segment count
			page[26] = (byte)segments.Count;

			// Segment table
			for (var i = 0; i < segments.Count; i++)
				page[27 + i] = segments[i];

			// Copy packet data for this page
			Array.Copy (packet, packetOffset, page, headerSize, pageDataSize);

			// Calculate CRC
			var crc = OggCrc.Calculate (page);
			page[22] = (byte)(crc & 0xFF);
			page[23] = (byte)((crc >> 8) & 0xFF);
			page[24] = (byte)((crc >> 16) & 0xFF);
			page[25] = (byte)((crc >> 24) & 0xFF);

			pages.Add (page);
			packetOffset += pageDataSize;
			sequenceNumber++;
		}

		if (!packetFinished) {
			// Positive multiple of 65025: the packet ends with a lacing value of 0 on the next page.
			var terminator = BuildOggPage (
				new[] { Array.Empty<byte> () },
				OggPageFlags.Continuation,
				granulePosition,
				serialNumber,
				sequenceNumber);
			pages.Add (terminator);
			sequenceNumber++;
		}

		return (pages.ToArray (), sequenceNumber);
	}

	/// <summary>
	/// The audio pages a save writes after the header pages it rebuilt: the pages of <paramref name="file"/> from
	/// <paramref name="audioStart"/>, renumbered as <see cref="RenumberAudioPages(ReadOnlySpan{byte}, uint, uint)"/> does,
	/// or null when that would not carry every audio page across (#199). Two shapes drop audio: bytes that are not a page
	/// with a readable page after them (the walk stops there and drops the rest), and a page the duration comes from
	/// that lies among the header pages (a header page whose declared body runs over audio pages). A save that gets null
	/// fails and writes nothing, as an Ogg Vorbis save of a file whose header packets it cannot find does. Bytes after
	/// the last page that hold no page (a page cut short, or other bytes at the end) are not audio.
	/// </summary>
	internal static byte[]? CarryAudioPages (ReadOnlySpan<byte> file, int audioStart, uint serialNumber, uint startSequence)
	{
		var audio = audioStart < file.Length ? file[audioStart..] : [];
		var pages = WholePages (audio, out var walked);
		if (OggWindow.DurationPageBefore (file, audioStart))
			return null;

		// A chained file's later links are other logical streams (RFC 3533 section 4): they are written as they were,
		// with every byte after them, and only the first link's pages are renumbered (#298).
		if (NextLink (audio, pages) is int link) {
			var linkStart = pages[link].Offset;
			return [.. Renumber (audio, pages.GetRange (0, link), linkStart, serialNumber, startSequence, endsStream: true), .. audio[linkStart..]];
		}

		var tail = audio[walked..];
		if (HasPageFrom (audio, walked))
			return null;

		// The bytes after the last whole page (a last page the end cuts short, or bytes that are no page) are written
		// after the pages as they were (#215). A page cut short ends the stream as in the source, so the last whole page
		// is not marked as the end.
		var renumbered = Renumber (audio, pages, walked, serialNumber, startSequence, endsStream: !IsPageCutShort (tail, tail.Length));
		return [.. renumbered, .. tail];
	}

	/// <summary>
	/// Renumbers audio pages with sequential sequence numbers and ensures EOS flag on last page.
	/// </summary>
	/// <param name="audioData">The raw audio page data.</param>
	/// <param name="serialNumber">The stream serial number to set on all pages.</param>
	/// <param name="startSequence">The starting sequence number (typically 2 after header pages).</param>
	/// <returns>The fixed audio pages with correct serial/sequence numbers and EOS flag.</returns>
	/// <remarks>
	/// Only the pages before the first beginning-of-stream page are renumbered: that page starts the next link of a
	/// chained file, another logical stream with its own serial number and page sequence (RFC 3533 section 4), so it and
	/// every page after it are copied as they are (#298).
	/// </remarks>
	public static byte[] RenumberAudioPages (ReadOnlySpan<byte> audioData, uint serialNumber, uint startSequence)
	{
		var pages = WholePages (audioData, out var walked);
		if (NextLink (audioData, pages) is not int link)
			return Renumber (audioData, pages, walked, serialNumber, startSequence, endsStream: true);

		var linkStart = pages[link].Offset;
		return [.. Renumber (audioData, pages.GetRange (0, link), linkStart, serialNumber, startSequence, endsStream: true), .. audioData[linkStart..walked]];
	}

	/// <summary>
	/// The index of the first page with the beginning-of-stream flag, which starts the next link of a chained file
	/// (RFC 3533 section 4: a chained bitstream is the end-of-stream page of one logical stream followed by the
	/// beginning-of-stream page of the next), or null when the pages hold one link.
	/// </summary>
	static int? NextLink (ReadOnlySpan<byte> audioData, List<(int Offset, int Length)> pages)
	{
		for (var i = 0; i < pages.Count; i++) {
			if (BeginsStream (audioData[pages[i].Offset..]))
				return i;
		}

		return null;
	}

	/// <summary>
	/// Whether <paramref name="head"/> starts with the header of a page that begins a stream: the next link of a chained
	/// file, at the end of the first link's header pages when that link has no audio page. The save then ends the first
	/// link on its last header page (<see cref="EndStream"/>), as it ends it on its last audio page otherwise (RFC 3533
	/// section 4: each logical stream has one EOS page) (#298). The next link's first page may be cut short: the source's
	/// first link still ended there, and its bytes are written as they were.
	/// </summary>
	internal static bool BeginsLink (ReadOnlySpan<byte> head) =>
		head.Length >= LinkHeadBytes && head[..4].SequenceEqual ("OggS"u8) && BeginsStream (head);

	const int LinkHeadBytes = 6;

	/// <summary>
	/// Whether the first link ends on its last header page, with no audio page of its own after
	/// <paramref name="after"/> (<paramref name="left"/> bytes to the end of the file): at the end of the file (#299),
	/// before the next link's beginning-of-stream page (#298), or before trailing bytes that are neither a whole page
	/// nor a page cut short. A cut-short audio page ends the stream as in the source (#215), so the header page before
	/// it is not marked.
	/// </summary>
	internal static bool EndsStreamBefore (ReadOnlySpan<byte> after, long left)
	{
		if (left <= 0 || after.IsEmpty)
			return true;
		if (BeginsLink (after))
			return true;
		if (IsPageAt (after, left) || IsPageCutShort (after, left))
			return false;
		return true;
	}

	/// <summary><see cref="EndsStreamBefore(ReadOnlySpan{byte}, long)"/> for the bytes at <paramref name="at"/> in <paramref name="file"/>.</summary>
	internal static bool EndsStreamAt (ReadOnlySpan<byte> file, int at) =>
		at < 0 || at >= file.Length || EndsStreamBefore (file[at..], file.Length - at);

	/// <summary><see cref="EndsStreamBefore(ReadOnlySpan{byte}, long)"/> at the current position of <paramref name="source"/>, leaving the stream where it was.</summary>
	internal static bool EndsStreamAt (Stream source)
	{
		var at = source.Position;
		var left = source.Length - at;
		if (left <= 0)
			return true;
		var head = StreamBytes.ReadAtMost (source, 27 + MaxSegmentsPerPage);
		source.Position = at;
		return EndsStreamBefore (head, left);
	}

	/// <summary>Marks <paramref name="page"/>, one whole page, as the end of its stream, and sets its CRC again.</summary>
	internal static void EndStream (Span<byte> page)
	{
		page[5] |= (byte)OggPageFlags.EndOfStream;
		SetCrc (page);
	}

	static void SetCrc (Span<byte> page)
	{
		page[22] = 0;
		page[23] = 0;
		page[24] = 0;
		page[25] = 0;
		var crc = OggCrc.Calculate (page);
		page[22] = (byte)crc;
		page[23] = (byte)(crc >> 8);
		page[24] = (byte)(crc >> 16);
		page[25] = (byte)(crc >> 24);
	}

	// walked: where the pages end, at the first bytes that are not a whole page.
	// The whole pages from the start of <paramref name="audioData"/>, and where their walk stops.
	static List<(int Offset, int Length)> WholePages (ReadOnlySpan<byte> audioData, out int walked)
	{
		// First pass: collect all pages to know which is the last one
		var pages = new List<(int Offset, int Length)> ();
		var offset = 0;

		// A page with no segments is 27 bytes and may end the data (#189).
		while (offset <= audioData.Length - 27) {
			// Check for OggS magic
			if (audioData[offset] != 'O' || audioData[offset + 1] != 'g' ||
				audioData[offset + 2] != 'g' || audioData[offset + 3] != 'S')
				break;

			var segmentCount = audioData[offset + 26];
			if (offset + 27 + segmentCount > audioData.Length)
				break;

			var pageDataSize = 0;
			for (var i = 0; i < segmentCount; i++)
				pageDataSize += audioData[offset + 27 + i];

			var totalPageSize = 27 + segmentCount + pageDataSize;
			if (offset + totalPageSize > audioData.Length)
				break;

			pages.Add ((offset, totalPageSize));
			offset += totalPageSize;
		}

		walked = offset;
		return pages;
	}

	static byte[] Renumber (ReadOnlySpan<byte> audioData, List<(int Offset, int Length)> pages, int walked, uint serialNumber, uint startSequence, bool endsStream)
	{
		if (pages.Count == 0)
			return Array.Empty<byte> ();
		var offset = walked;

		// Second pass: copy pages with renumbering and EOS fix
		var result = new byte[offset];
		var sequence = startSequence;

		for (var i = 0; i < pages.Count; i++) {
			var (pageOffset, pageLength) = pages[i];
			var isLastPage = endsStream && i == pages.Count - 1;

			// Copy the page
			audioData.Slice (pageOffset, pageLength).CopyTo (result.AsSpan (pageOffset));

			// Fix serial number (bytes 14-17, little-endian)
			result[pageOffset + 14] = (byte)(serialNumber & 0xFF);
			result[pageOffset + 15] = (byte)((serialNumber >> 8) & 0xFF);
			result[pageOffset + 16] = (byte)((serialNumber >> 16) & 0xFF);
			result[pageOffset + 17] = (byte)((serialNumber >> 24) & 0xFF);

			// Fix sequence number (bytes 18-21, little-endian)
			result[pageOffset + 18] = (byte)(sequence & 0xFF);
			result[pageOffset + 19] = (byte)((sequence >> 8) & 0xFF);
			result[pageOffset + 20] = (byte)((sequence >> 16) & 0xFF);
			result[pageOffset + 21] = (byte)((sequence >> 24) & 0xFF);

			// Fix EOS flag on last page (byte 5)
			if (isLastPage)
				result[pageOffset + 5] |= 0x04; // Set EOS bit

			// Recalculate CRC (must zero CRC bytes first)
			result[pageOffset + 22] = 0;
			result[pageOffset + 23] = 0;
			result[pageOffset + 24] = 0;
			result[pageOffset + 25] = 0;

			var crc = OggCrc.Calculate (result.AsSpan (pageOffset, pageLength));
			result[pageOffset + 22] = (byte)(crc & 0xFF);
			result[pageOffset + 23] = (byte)((crc >> 8) & 0xFF);
			result[pageOffset + 24] = (byte)((crc >> 16) & 0xFF);
			result[pageOffset + 25] = (byte)((crc >> 24) & 0xFF);

			sequence++;
		}

		return result;
	}

	/// <summary>
	/// Whether a readable page (OggS, version 0, its segment table and body inside the data) starts at or after
	/// <paramref name="from"/>.
	/// </summary>
	static bool HasPageFrom (ReadOnlySpan<byte> data, int from)
	{
		for (var at = from; at <= data.Length - 27; at++) {
			var found = data[at..].IndexOf ("OggS"u8);
			if (found < 0)
				return false;
			at += found;
			if (IsPageAt (data[at..], data.Length - at))
				return true;
		}

		return false;
	}

	// A page header at the start of <paramref name="header"/> (OggS, version 0, its segment table held) whose page fits
	// in the <paramref name="left"/> bytes from there to the end.
	static bool IsPageAt (ReadOnlySpan<byte> header, long left)
	{
		if (header.Length < 27 || !header[..4].SequenceEqual ("OggS"u8) || header[4] != 0)
			return false;
		var segmentCount = header[26];
		if (header.Length < 27 + segmentCount)
			return false;
		var body = 0;
		for (var i = 0; i < segmentCount; i++)
			body += header[27 + i];
		return left >= 27 + segmentCount + body;
	}

	/// <summary>
	/// Copies complete pages from <paramref name="source"/> to <paramref name="destination"/>,
	/// applying the same serial, sequence, end-of-stream, and CRC update as
	/// <see cref="RenumberAudioPages(ReadOnlySpan{byte}, uint, uint)"/>.
	/// </summary>
	/// <param name="source">Seekable stream positioned at the first audio page.</param>
	/// <param name="destination">Stream that receives the patched pages.</param>
	/// <param name="serialNumber">Serial number written onto every page.</param>
	/// <param name="startSequence">Sequence number of the first audio page.</param>
	/// <remarks>
	/// A short read or a header that is not <c>OggS</c> ends the copy. The bytes from there to the end (a last page cut
	/// short, or bytes that are no page) are written after the pages as they were (#215), and the last complete page
	/// gets the end-of-stream bit unless a page cut short follows it, which ends the stream as in the source. The next page
	/// header is consumed instead of rewound, and reads are filled one maximum page at a time.
	/// The stream length is read once: on Unix, <see cref="FileStream.Length"/> is an fstat.
	/// The page buffer is reused. A page that begins a stream starts the next link of a chained file: the copy ends the
	/// first link on the page before it, and copies that page and every byte after it as they were, through the page
	/// buffer (#298).
	/// </remarks>
	/// <returns>False when a readable page follows the bytes the copy stopped at, so the pages after them were not
	/// carried across (#199), as <see cref="CarryAudioPages(ReadOnlySpan{byte}, int, uint, uint)"/> decides it. A copy
	/// that reaches the end neither seeks nor asks for the length again.</returns>
	public static bool CopyRenumberedPages (Stream source, Stream destination, uint serialNumber, uint startSequence)
	{
		var page = new byte[OggWindow.MaxPageBytes];
		var tailHead = new byte[27 + 255];
		var peekHeader = new byte[27];
		var peekSegments = new byte[255];
		var sequence = startSequence;
		// Snapshot before wrapping. Later length checks would fstat a FileStream once per page.
		var start = source.Position;
		var sourceLength = source.Length;
		var left = sourceLength - start;
		using var buffered = new BufferedStream (new NonClosingStream (source), OggWindow.MaxPageBytes);

		// The bytes read past the last whole page when the copy stops: a header that is no page, or one whose page
		// runs past the end. Unless a readable page follows them, they and every byte after them are written as they
		// were (#215), as the scan for such a page reads them.
		if (!TryReadCompletePage (buffered, page, ref left, out var length, out var pending))
			return !HasPageAfter (page.AsSpan (0, pending), buffered, start, sourceLength, destination);

		// A first audio page that begins a stream starts the next link: the first link has no audio page, and every
		// link is written as it was (#298).
		if (BeginsStream (page)) {
			destination.Write (page, 0, length);
			StreamCopy.Copy (buffered, destination, left, page);
			return true;
		}

		while (true) {
			var next = sourceLength - left;
			var last = !TryReadNextHeader (buffered, peekHeader, peekSegments, ref left, out var segmentCount, out var body, out pending);

			// The next page begins a stream: it starts the next link of a chained file, another logical stream with its
			// own serial number and page sequence (RFC 3533 section 4). This page ends the first link, and the next
			// link and every byte after it are written as they were (#298), as CarryAudioPages writes them.
			if (!last && BeginsStream (peekHeader)) {
				PatchCopiedPage (page.AsSpan (0, length), serialNumber, sequence, endOfStream: true);
				destination.Write (page, 0, length);
				destination.Write (peekHeader, 0, 27);
				destination.Write (peekSegments, 0, segmentCount);
				StreamCopy.Copy (buffered, destination, left, page);
				return true;
			}

			if (last) {
				Buffer.BlockCopy (peekHeader, 0, tailHead, 0, Math.Min (pending, 27));
				if (pending > 27)
					Buffer.BlockCopy (peekSegments, 0, tailHead, 27, pending - 27);
			}

			// A last page the end cuts short ends the stream as in the source: the page before it is not marked.
			var cutAfter = last && IsPageCutShort (tailHead.AsSpan (0, pending), sourceLength - next);
			PatchCopiedPage (page.AsSpan (0, length), serialNumber, sequence, last && !cutAfter);
			destination.Write (page, 0, length);
			if (last)
				return !HasPageAfter (tailHead.AsSpan (0, pending), buffered, next, sourceLength, destination);

			sequence++;
			if (!TakePageBody (buffered, page, peekHeader, peekSegments, segmentCount, body, ref left, out length))
				return true;
		}
	}

	/// <summary>
	/// Whether a readable page starts at or after <paramref name="stoppedAt"/>, where a copy stopped: the stream twin of
	/// <see cref="HasPageFrom(ReadOnlySpan{byte}, int)"/>. <paramref name="pending"/> holds the bytes the copy read from
	/// there; the rest is read on from <paramref name="rest"/> in order, so the stream is not rewound. Each window holds
	/// a page header and segment table past the bytes searched in it, so a header across two windows is read whole, and
	/// no read asks for more than one maximum page.
	/// </summary>
	static bool HasPageAfter (ReadOnlySpan<byte> pending, Stream rest, long stoppedAt, long sourceLength, Stream echo)
	{
		const int Piece = 32 * 1024;
		var window = new byte[Piece + 27 + 255];
		pending.CopyTo (window);
		var held = pending.Length;
		var windowAt = stoppedAt;
		while (true) {
			held += Fill (rest, window, held, window.Length - held);
			var atEnd = windowAt + held >= sourceLength || held < window.Length;
			var searched = atEnd ? held : Piece;
			var span = window.AsSpan (0, held);
			for (var i = 0; i + 27 <= held && i < searched; i++) {
				var found = span[i..].IndexOf ("OggS"u8);
				if (found < 0 || i + found >= searched)
					break;
				i += found;
				if (IsPageAt (span[i..], sourceLength - (windowAt + i)))
					return true;
			}

			echo.Write (window, 0, searched);
			if (atEnd)
				return false;

			Buffer.BlockCopy (window, searched, window, 0, held - searched);
			held -= searched;
			windowAt += searched;
		}
	}

	// Whether the header type flags of the page header at the start of header mark the first page of a stream.
	static bool BeginsStream (ReadOnlySpan<byte> header) => (header[5] & (byte)OggPageFlags.BeginOfStream) != 0;

	static int Fill (Stream source, byte[] buffer, int offset, int count)
	{
		var filled = 0;
		while (filled < count) {
			var read = source.Read (buffer, offset + filled, count - filled);
			if (read == 0)
				break;
			filled += read;
		}

		return filled;
	}

	// consumed: the bytes read into page when the result is false.
	static bool TryReadCompletePage (Stream source, byte[] page, ref long left, out int length, out int consumed)
	{
		length = 0;
		consumed = 0;
		// A page with no segments is 27 bytes, as RenumberAudioPages reads it (#189).
		if (left < 27)
			return false;
		consumed = 27;
		if (!ReadExact (source, page, 0, 27) || !IsOggS (page, 0))
			return false;

		left -= 27;
		var segmentCount = page[26];
		if (left < segmentCount)
			return false;
		if (segmentCount > 0 && !ReadExact (source, page, 27, segmentCount))
			return false;

		consumed = 27 + segmentCount;
		left -= segmentCount;
		var body = SegmentSum (page, 27, segmentCount);
		if (left < body)
			return false;
		if (body > 0 && !ReadExact (source, page, 27 + segmentCount, body))
			return false;

		left -= body;
		length = 27 + segmentCount + body;
		return true;
	}

	/// <summary>
	/// Reads the next page header and segment table without rewinding.
	/// A false result has consumed whatever prefix was present; that tail is not a page.
	/// </summary>
	// consumed: the bytes read into header, then segments.
	static bool TryReadNextHeader (Stream source, byte[] header, byte[] segments, ref long left, out int segmentCount, out int body, out int consumed)
	{
		segmentCount = 0;
		body = 0;
		consumed = 0;
		// Fewer bytes than a header are read too, so the copy asks whether they start a page cut short, as a save of the
		// bytes asks it of the whole tail (review 7, N1).
		if (left < 27) {
			consumed = (int)left;
			_ = ReadExact (source, header, 0, consumed);
			return false;
		}

		var remaining = left;
		consumed = 27;
		if (!ReadExact (source, header, 0, 27) || !IsOggS (header, 0))
			return false;

		left -= 27;
		segmentCount = header[26];
		if (remaining < 27 + segmentCount)
			return false;
		if (segmentCount > 0 && !ReadExact (source, segments, 0, segmentCount))
			return false;

		consumed = 27 + segmentCount;
		left -= segmentCount;
		body = SegmentSum (segments, 0, segmentCount);
		return remaining >= 27 + segmentCount + body;
	}

	static bool TakePageBody (Stream source, byte[] page, byte[] header, byte[] segments, int segmentCount, int body, ref long left, out int length)
	{
		Buffer.BlockCopy (header, 0, page, 0, 27);
		if (segmentCount > 0)
			Buffer.BlockCopy (segments, 0, page, 27, segmentCount);
		if (body > 0 && !ReadExact (source, page, 27 + segmentCount, body)) {
			length = 0;
			return false;
		}

		left -= body;
		length = 27 + segmentCount + body;
		return true;
	}

	static void PatchCopiedPage (Span<byte> page, uint serialNumber, uint sequence, bool endOfStream)
	{
		page[14] = (byte)serialNumber;
		page[15] = (byte)(serialNumber >> 8);
		page[16] = (byte)(serialNumber >> 16);
		page[17] = (byte)(serialNumber >> 24);
		page[18] = (byte)sequence;
		page[19] = (byte)(sequence >> 8);
		page[20] = (byte)(sequence >> 16);
		page[21] = (byte)(sequence >> 24);
		if (endOfStream)
			page[5] |= 0x04;

		SetCrc (page);
	}

	static bool ReadExact (Stream source, byte[] buffer, int offset, int count) =>
		count == 0 || StreamBytes.Read (source, buffer, offset, count) == count;

	static bool IsOggS (byte[] data, int offset) =>
		data[offset] == (byte)'O'
		&& data[offset + 1] == (byte)'g'
		&& data[offset + 2] == (byte)'g'
		&& data[offset + 3] == (byte)'S';

	static int SegmentSum (byte[] data, int offset, int count)
	{
		var sum = 0;
		for (var i = 0; i < count; i++)
			sum += data[offset + i];
		return sum;
	}

	/// <summary>
	/// Extracts header packets from an Ogg stream.
	/// </summary>
	/// <param name="data">The binary data to parse.</param>
	/// <param name="maxPackets">Maximum number of packets to extract.</param>
	/// <param name="validateCrc">Whether to validate CRC checksums.</param>
	/// <param name="maxPacketSize">Maximum allowed packet size in bytes. Defaults to 16 MB.</param>
	/// <returns>A result containing the extracted packets, or an error.</returns>
	/// <remarks>
	/// This method reads Ogg pages and reassembles packets that may span multiple pages.
	/// It handles continuation flags and multi-page packets correctly. Reading stops after
	/// <see cref="MaxHeaderPages"/> pages, which covers one <see cref="MaxPacketSize"/> packet,
	/// the page that terminates it, and the one-page headers on either side.
	/// </remarks>
	public static HeaderPacketsResult ExtractHeaderPackets (
		ReadOnlySpan<byte> data,
		int maxPackets,
		bool validateCrc = false,
		int maxPacketSize = MaxPacketSize) =>
		ScanPackets (data, maxPackets, validateCrc, maxPacketSize, stopAtFlacAudio: false, MaxHeaderPages);

	/// <summary>
	/// Reassembles packets and stops at the first packet whose first byte is 0xFF.
	/// </summary>
	/// <param name="data">The binary data to parse.</param>
	/// <param name="maxPackets">Maximum number of packets to extract before stopping.</param>
	/// <param name="validateCrc">Whether to validate CRC checksums.</param>
	/// <param name="maxPacketSize">Maximum allowed packet size in bytes. Defaults to 16 MB.</param>
	/// <returns>
	/// The packets before audio, and <see cref="HeaderPacketsResult.BytesConsumed"/> set to the
	/// file offset of the audio page. The audio packet itself is not returned.
	/// </returns>
	/// <remarks>
	/// RFC 9639 section 10.1 requires the first FLAC audio packet to start on a fresh page.
	/// A FLAC frame sync begins with 0xFF (section 9.1). A continued metadata packet is not
	/// audio, even when a later byte of that packet is 0xFF. Lacing, granule position, and CRC
	/// follow the same rules as <see cref="ExtractHeaderPackets"/>.
	/// </remarks>
	public static HeaderPacketsResult ExtractPacketsUntilAudio (
		ReadOnlySpan<byte> data,
		int maxPackets,
		bool validateCrc = false,
		int maxPacketSize = MaxPacketSize) =>
		ScanPackets (data, maxPackets, validateCrc, maxPacketSize, stopAtFlacAudio: true, MaxFlacHeaderPages);

	/// <summary>
	/// The number of header packets after the first that an Ogg FLAC first packet declares, or 0 when it says unknown
	/// or <paramref name="firstPacket"/> is not one. The Ogg FLAC mapping (xiph.org/flac/ogg_mapping.html): 0x7F,
	/// "FLAC", the mapping version (2 bytes), then "the number of header packets, not including this one", 16 bits
	/// big-endian, which "may be zero (0x0000) to signify 'unknown'".
	/// </summary>
	internal static int OggFlacHeaderPackets (ReadOnlySpan<byte> firstPacket) =>
		firstPacket.Length >= 9 && firstPacket[0] == 0x7F && firstPacket.Slice (1, 4).SequenceEqual ("FLAC"u8)
			? BinaryPrimitives.ReadUInt16BigEndian (firstPacket.Slice (7, 2))
			: 0;

	/// <summary>
	/// Whether a page with <paramref name="segments"/> segments ends the Ogg FLAC header pages: a page that holds no
	/// packet (RFC 3533 §6 allows one), after every header packet the first packet declares, is no header page but the
	/// stream's, as an end-of-stream page carrying the final granule is (#189). An unknown count (0) cannot tell, and
	/// such a page stays with the headers. The packet walk and the stream header reads (<c>OggWindow.ShouldStop</c>,
	/// which the SkipPictures read shares) ask this, so every walk ends the header pages at the same page.
	/// </summary>
	internal static bool EndsOggFlacHeaders (int declared, int completePackets, int segments) =>
		declared > 0 && completePackets >= 1 + declared && segments == 0;

	static HeaderPacketsResult ScanPackets (
		ReadOnlySpan<byte> data,
		int maxPackets,
		bool validateCrc,
		int maxPacketSize,
		bool stopAtFlacAudio,
		int maxPages)
	{
		var packets = new List<byte[]> ();
		var packetBuffer = new List<byte> ();
		var offset = 0;
		var pageCount = 0;
		uint serialNumber = 0;
		var isFirstPage = true;
		var headerCut = false;

		while (offset < data.Length && packets.Count < maxPackets && pageCount < maxPages) {
			var pageStart = offset;
			var pageResult = ReadOggPageWithSegments (data.Slice (offset), validateCrc);
			if (!pageResult.IsSuccess) {
				if (pageCount == 0)
					return HeaderPacketsResult.Failure ($"Invalid Ogg file: {pageResult.Error}");
				if (stopAtFlacAudio && packetBuffer.Count > 0)
					return HeaderPacketsResult.Failure (
						"Ogg FLAC packet continues past a readable page",
						packets, serialNumber, offset);
				// https://xiph.org/ogg/doc/framing.html: a page starts with OggS.
				// Bytes that are not a page are not the audio packet, unless the headers are already done
				// (or the truncated page is the first audio page / next link), matching OggWindow.ReadHeaders (#310).
				if (stopAtFlacAudio && offset < data.Length) {
					var declared = packets.Count > 0 ? OggFlacHeaderPackets (packets[0]) : 0;
					if (IsCutAfterFlacHeaders (data[offset..], declared, packets.Count))
						break;
					return HeaderPacketsResult.Failure (
						$"Ogg FLAC stopped before a readable audio page: {pageResult.Error}",
						packets, serialNumber, offset);
				}
				// A cut page that begins the next link is no header page of this one, as OggWindow.ReadHeaders decides.
				headerCut = !BeginsLink (data[offset..]) && IsPageCutShort (data[offset..], data.Length - offset);
				break;
			}

			// A beginning-of-stream page after the first starts the next link of a chained file, another logical stream
			// (RFC 3533 section 4): the first link's header packets end before it, as at the end of the data (#298).
			if (!isFirstPage && pageResult.Page.IsBeginOfStream)
				break;

			// First page must have BOS flag
			if (isFirstPage) {
				if (!pageResult.Page.IsBeginOfStream)
					return HeaderPacketsResult.Failure ("First page must have BOS flag");
				serialNumber = pageResult.Page.SerialNumber;
				isFirstPage = false;
			}

			if (stopAtFlacAudio && pageResult.Page.IsContinuation && packetBuffer.Count == 0)
				return HeaderPacketsResult.Failure (
					"Ogg continuation page has no open packet",
					packets, serialNumber, pageStart);

			if (stopAtFlacAudio && !pageResult.Page.IsContinuation && packetBuffer.Count > 0)
				return HeaderPacketsResult.Failure (
					"Ogg FLAC packet was not finished before the next page",
					packets, serialNumber, pageStart);

			if (stopAtFlacAudio
				&& !pageResult.Page.IsContinuation
				&& packetBuffer.Count == 0
				&& packets.Count > 0
				&& EndsOggFlacHeaders (OggFlacHeaderPackets (packets[0]), packets.Count, pageResult.Segments.Count))
				return HeaderPacketsResult.Success (packets, serialNumber, pageStart);

			// RFC 9639 section 10.1: the first audio packet begins a fresh page. Do not consume it.
			if (stopAtFlacAudio
				&& !pageResult.Page.IsContinuation
				&& packetBuffer.Count == 0
				&& pageResult.Segments.Count > 0
				&& pageResult.Segments[0].Length > 0
				&& pageResult.Segments[0][0] == 0xFF)
				return HeaderPacketsResult.Success (packets, serialNumber, pageStart);

			offset += pageResult.BytesConsumed;
			pageCount++;

			// Handle continuation from previous page
			var segmentIndex = 0;
			if (pageResult.Page.IsContinuation && packetBuffer.Count > 0) {
				if (pageResult.Segments.Count == 0) {
					if (stopAtFlacAudio)
						return HeaderPacketsResult.Failure (
							"Ogg continuation page has no lacing values",
							packets, serialNumber, pageStart);
				} else {
					if (ExceedsPacketSize (packetBuffer.Count, pageResult.Segments[0].Length, maxPacketSize))
						return PacketTooLarge (stopAtFlacAudio, packets, serialNumber, offset, maxPacketSize);

					packetBuffer.AddRange (pageResult.Segments[0]);
					if (pageResult.IsPacketComplete[0]) {
						packets.Add (packetBuffer.ToArray ());
						packetBuffer.Clear ();
					}

					segmentIndex = 1;
				}
			}

			// Process remaining segments
			for (var i = segmentIndex; i < pageResult.Segments.Count && packets.Count < maxPackets; i++) {
				var segment = pageResult.Segments[i];
				if (stopAtFlacAudio && packetBuffer.Count > 0)
					return HeaderPacketsResult.Failure (
						"Unexpected lacing after an open packet",
						packets, serialNumber, pageStart);

				// A 0xFF packet that does not start this page cannot be spliced as audio.
				if (stopAtFlacAudio && segment.Length > 0 && segment[0] == 0xFF)
					return HeaderPacketsResult.Failure (
						"FLAC audio packet does not begin a fresh page",
						packets, serialNumber, pageStart);

				if (pageResult.IsPacketComplete[i]) {
					if (packetBuffer.Count > 0) {
						if (ExceedsPacketSize (packetBuffer.Count, segment.Length, maxPacketSize))
							return PacketTooLarge (stopAtFlacAudio, packets, serialNumber, offset, maxPacketSize);

						packetBuffer.AddRange (segment);
						packets.Add (packetBuffer.ToArray ());
						packetBuffer.Clear ();
					} else {
						if (segment.Length > maxPacketSize)
							return PacketTooLarge (stopAtFlacAudio, packets, serialNumber, offset, maxPacketSize);

						packets.Add (segment);
					}
				} else {
					// A lacing value of 255 continues this packet. A later segment on the
					// same page is more of that packet, even when the next page forgot
					// the continuation flag.
					if (ExceedsPacketSize (packetBuffer.Count, segment.Length, maxPacketSize))
						return PacketTooLarge (stopAtFlacAudio, packets, serialNumber, offset, maxPacketSize);

					packetBuffer.AddRange (segment);
				}
			}

			if (packetBuffer.Count > maxPacketSize)
				return PacketTooLarge (stopAtFlacAudio, packets, serialNumber, offset, maxPacketSize);
		}

		if (stopAtFlacAudio && packetBuffer.Count > 0)
			return HeaderPacketsResult.Failure (
				"Ogg FLAC packet is missing its terminating lacing value",
				packets, serialNumber, offset);

		// A finished packet is not the audio page. flac --ogg can end a picture on this page
		// and still have a padding block before audio (RFC 9639 section 10.1).
		if (stopAtFlacAudio && offset < data.Length && (pageCount >= maxPages || packets.Count >= maxPackets))
			return HeaderPacketsResult.Failure (
				"Ogg FLAC metadata exceeds the page limit",
				packets, serialNumber, offset);

		// The data ended inside a header packet: the walk had not finished its packets when it reached a page the end
		// cuts short, or the end itself with a packet open (#199).
		if (headerCut || (packetBuffer.Count > 0 && offset >= data.Length))
			return HeaderPacketsResult.Success (packets, serialNumber, offset, headerCut: true);

		return HeaderPacketsResult.Success (packets, serialNumber, offset);
	}

	/// <summary>
	/// Whether <paramref name="page"/>, the bytes at the start of a page with <paramref name="left"/> bytes from there to
	/// the end of the file, is a page the end cuts short: the capture pattern "OggS" (as much of it as there is), stream
	/// structure version 0, and a header, segment table or body that runs past the end. Other bytes that are no page are
	/// not one. A header walk that stops at such a page before its header packets are done, or reaches the end with a
	/// packet open, has a header packet cut off at the end of the file, and a save refuses it (#199): the packet walk
	/// tells it (<see cref="HeaderPacketsResult.HeaderCut"/>), and so does the stream header read
	/// (<c>OggWindow.ReadHeaders</c>).
	/// </summary>
	internal static bool IsPageCutShort (ReadOnlySpan<byte> page, long left)
	{
		var pattern = "OggS"u8;
		var held = Math.Min (page.Length, pattern.Length);
		if (held == 0 || !page[..held].SequenceEqual (pattern[..held]))
			return false;
		if (page.Length > 4 && page[4] != 0)
			return false;
		return !IsPageAt (page, left);
	}

	/// <summary>
	/// Whether incomplete bytes at <paramref name="tail"/> after complete Ogg FLAC header packets belong after the
	/// headers (so the headers are complete and audio/tail copying decides the rest) rather than cutting a header
	/// packet short, matching <see cref="OggWindow.ReadHeaders(Stream, OggHeaderKind, out bool)"/> (#310).
	/// </summary>
	internal static bool IsCutAfterFlacHeaders (ReadOnlySpan<byte> tail, int declaredHeaders, int completePackets)
	{
		if (BeginsLink (tail))
			return true;
		if (tail.Length >= 27 && tail[..4].SequenceEqual ("OggS"u8) && tail[4] == 0) {
			var segments = tail[26];
			var bodyOffset = 27 + segments;
			if (tail.Length >= bodyOffset) {
				if ((tail[5] & (byte)OggPageFlags.Continuation) != 0)
					return false;
				if (tail.Length > bodyOffset)
					return tail[bodyOffset] == 0xFF;
				return declaredHeaders > 0 && completePackets >= 1 + declaredHeaders;
			}
		}

		return !IsPageCutShort (tail, tail.Length) || (declaredHeaders > 0 && completePackets >= 1 + declaredHeaders);
	}

	static bool ExceedsPacketSize (int buffered, int fragmentLength, int maxPacketSize) =>
		(long)buffered + fragmentLength > maxPacketSize;

	static HeaderPacketsResult PacketTooLarge (
		bool keepPackets,
		List<byte[]> packets,
		uint serialNumber,
		int bytesConsumed,
		int maxPacketSize)
	{
		var error = $"Packet size exceeds maximum allowed size of {maxPacketSize / (1024 * 1024)} MB";
		return keepPackets
			? HeaderPacketsResult.Failure (error, packets, serialNumber, bytesConsumed)
			: HeaderPacketsResult.Failure (error);
	}

	/// <summary>
	/// Efficiently appends a span to a list without unnecessary allocations.
	/// </summary>
	/// <param name="list">The target list.</param>
	/// <param name="span">The span to append.</param>
	/// <remarks>
	/// On .NET 5+, uses CollectionsMarshal for zero-copy append.
	/// On older frameworks, pre-allocates capacity and adds bytes individually to avoid
	/// the allocation that would occur from calling span.ToArray().
	/// </remarks>
	internal static void AppendSpanToList (List<byte> list, ReadOnlySpan<byte> span)
	{
		if (span.IsEmpty)
			return;

#if NET5_0_OR_GREATER
		var oldCount = list.Count;
		list.EnsureCapacity (oldCount + span.Length);
		System.Runtime.InteropServices.CollectionsMarshal.SetCount (list, oldCount + span.Length);
		span.CopyTo (System.Runtime.InteropServices.CollectionsMarshal.AsSpan (list).Slice (oldCount));
#else
		// Pre-allocate to avoid multiple resizes during the loop
		var requiredCapacity = list.Count + span.Length;
		if (list.Capacity < requiredCapacity)
			list.Capacity = requiredCapacity;

		// Add bytes individually (avoids span.ToArray() allocation)
		foreach (var b in span)
			list.Add (b);
#endif
	}

	/// <summary>
	/// Forwards reads and keeps <see cref="BufferedStream"/> from disposing the caller's stream.
	/// </summary>
	[SuppressMessage ("Reliability", "CA2213:Disposable fields should be disposed", Justification = "The caller's stream stays open after the page copy")]
	sealed class NonClosingStream : Stream
	{
		readonly Stream _inner;

		public NonClosingStream (Stream inner) => _inner = inner;

		public override bool CanRead => _inner.CanRead;
		public override bool CanSeek => _inner.CanSeek;
		public override bool CanWrite => _inner.CanWrite;
		public override long Length => _inner.Length;
		public override long Position {
			get => _inner.Position;
			set => _inner.Position = value;
		}

		public override void Flush () => _inner.Flush ();

		public override int Read (byte[] buffer, int offset, int count) =>
			_inner.Read (buffer, offset, count);

#if !NETSTANDARD2_0
		public override int Read (Span<byte> buffer) => _inner.Read (buffer);

		public override void Write (ReadOnlySpan<byte> buffer) => _inner.Write (buffer);
#endif

		public override long Seek (long offset, SeekOrigin origin) => _inner.Seek (offset, origin);

		public override void SetLength (long value) => _inner.SetLength (value);

		public override void Write (byte[] buffer, int offset, int count) =>
			_inner.Write (buffer, offset, count);
	}
}

/// <summary>
/// Result of reading an Ogg page with extracted packet segments.
/// </summary>
internal readonly struct OggPageWithSegmentsResult
{
	public OggPage Page { get; }
	public bool IsSuccess { get; }
	public string? Error { get; }
	public int BytesConsumed { get; }
	public IReadOnlyList<byte[]> Segments { get; }
	public IReadOnlyList<bool> IsPacketComplete { get; }

	OggPageWithSegmentsResult (OggPage page, bool isSuccess, string? error, int bytesConsumed,
		IReadOnlyList<byte[]> segments, IReadOnlyList<bool> isPacketComplete)
	{
		Page = page;
		IsSuccess = isSuccess;
		Error = error;
		BytesConsumed = bytesConsumed;
		Segments = segments;
		IsPacketComplete = isPacketComplete;
	}

	public static OggPageWithSegmentsResult Success (OggPage page, int bytesConsumed,
		List<byte[]> segments, List<bool> isPacketComplete) =>
		new (page, true, null, bytesConsumed, segments, isPacketComplete);

	public static OggPageWithSegmentsResult Failure (string error) =>
		new (default, false, error, 0, Array.Empty<byte[]> (), Array.Empty<bool> ());
}

/// <summary>
/// Result of extracting header packets from an Ogg stream.
/// </summary>
internal readonly struct HeaderPacketsResult
{
	/// <summary>
	/// Gets a value indicating whether the extraction was successful.
	/// </summary>
	public bool IsSuccess { get; }

	/// <summary>
	/// Gets the error message if extraction failed.
	/// </summary>
	public string? Error { get; }

	/// <summary>
	/// Gets the extracted packets.
	/// </summary>
	public IReadOnlyList<byte[]> Packets { get; }

	/// <summary>
	/// Gets the serial number from the first page.
	/// </summary>
	public uint SerialNumber { get; }

	/// <summary>
	/// Gets the number of bytes consumed from the input.
	/// </summary>
	/// <remarks>
	/// This indicates where the last extracted packet ends, which is useful
	/// for determining where audio data starts after header packets.
	/// </remarks>
	public int BytesConsumed { get; }

	/// <summary>
	/// Whether the data ended inside a header packet: at a page the end cuts short, or with a packet open, before the
	/// walk had its packets (<see cref="OggPageHelper.IsPageCutShort(ReadOnlySpan{byte}, long)"/>). A save refuses such
	/// a file (#199).
	/// </summary>
	public bool HeaderCut { get; }

	HeaderPacketsResult (bool isSuccess, string? error, IReadOnlyList<byte[]> packets, uint serialNumber, int bytesConsumed, bool headerCut = false)
	{
		IsSuccess = isSuccess;
		Error = error;
		Packets = packets;
		SerialNumber = serialNumber;
		BytesConsumed = bytesConsumed;
		HeaderCut = headerCut;
	}

	public static HeaderPacketsResult Success (List<byte[]> packets, uint serialNumber, int bytesConsumed, bool headerCut = false) =>
		new (true, null, packets, serialNumber, bytesConsumed, headerCut);

	public static HeaderPacketsResult Failure (string error) =>
		new (false, error, Array.Empty<byte[]> (), 0, 0);

	public static HeaderPacketsResult Failure (string error, List<byte[]> packets, uint serialNumber, int bytesConsumed) =>
		new (false, error, packets, serialNumber, bytesConsumed);
}
