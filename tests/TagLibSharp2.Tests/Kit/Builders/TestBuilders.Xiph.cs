// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Text;
using TagLibSharp2.Core;
using TagLibSharp2.Ogg;
using TagLibSharp2.Xiph;

namespace TagLibSharp2.Tests;

public static partial class TestBuilders
{
	/// <summary>
	/// Builders for FLAC file test data.
	/// </summary>
	/// <remarks>
	/// Spec: FLAC format (xiph.org/flac/format.html): "fLaC", then metadata blocks, each a 4-byte header
	/// (last-block flag, 7-bit type, 24-bit big-endian length) and its body, then audio frames.
	/// </remarks>
	public static class Flac
	{
		// The sample rate, channel count, bit depth and total samples the md5 and size builders have always written:
		// 0xAC 0x44 0xF0 0x00, then four zero bytes. They pin one STREAMINFO field and leave the rest as it was.
		static readonly byte[] FixedStreamInfoProperties = [0xAC, 0x44, 0xF0, 0x00, 0x00, 0x00, 0x00, 0x00];

		/// <summary>
		/// <paramref name="length"/> bytes of audio as a FLAC file holds them after its metadata: a frame sync code
		/// (RFC 9639 §9.1: 0xFF, 0xF8), then the kit's sound pattern. A save keeps such audio; it fails when the bytes after
		/// the metadata are not a frame (#204).
		/// </summary>
		public static byte[] Frames (int length) =>
			length <= 0 ? [] : length == 1 ? [0xFF] : [0xFF, 0xF8, .. Core.SpanSaveKit.Sound (length - 2)];

		/// <summary>
		/// Builds a metadata block header: the last-block flag and 7-bit type in the first byte, then the body length as a
		/// 24-bit big-endian value (FLAC format, "METADATA_BLOCK_HEADER"). The length is written as given, so a header can
		/// declare more or fewer bytes than its body holds.
		/// </summary>
		/// <param name="type">Block type (0 STREAMINFO, 1 PADDING, 2 APPLICATION, 3 SEEKTABLE, 4 VORBIS_COMMENT, 5 CUESHEET, 6 PICTURE).</param>
		/// <param name="length">The length the header declares.</param>
		/// <param name="last">True to set the last-block flag.</param>
		public static byte[] CreateMetadataBlockHeader (byte type, int length, bool last = false) =>
			[(byte)((last ? TestConstants.Flac.LastBlockFlag : 0) | type), (byte)(length >> 16), (byte)(length >> 8), (byte)length];

		/// <summary>
		/// Builds a metadata block: its header, whose length is the body's, then the body (FLAC format,
		/// "METADATA_BLOCK").
		/// </summary>
		/// <param name="type">Block type.</param>
		/// <param name="body">The block body.</param>
		/// <param name="last">True to set the last-block flag.</param>
		public static byte[] CreateMetadataBlock (byte type, byte[] body, bool last = false) =>
			[.. CreateMetadataBlockHeader (type, body.Length, last), .. body];

		/// <summary>
		/// Builds the 34-byte body of a STREAMINFO block (FLAC format, "METADATA_BLOCK_STREAMINFO"): block and frame
		/// sizes, then the packed sample rate (20 bits), channels minus one (3), bits per sample minus one (5) and total
		/// samples (36), then the MD5 signature.
		/// </summary>
		/// <param name="sampleRate">Sample rate in Hz.</param>
		/// <param name="channels">Number of channels (1-8).</param>
		/// <param name="bitsPerSample">Bits per sample (4-32).</param>
		/// <param name="totalSamples">Total number of samples per channel.</param>
		/// <param name="minBlockSize">Minimum block size (16 bits).</param>
		/// <param name="maxBlockSize">Maximum block size (16 bits).</param>
		/// <param name="minFrameSize">Minimum frame size (24 bits, 0 is unknown).</param>
		/// <param name="maxFrameSize">Maximum frame size (24 bits, 0 is unknown).</param>
		/// <param name="md5">The 16-byte MD5 signature, or null for all zeros.</param>
		public static byte[] CreateStreamInfoBody (
			int sampleRate = 44100,
			int channels = 2,
			int bitsPerSample = 16,
			ulong totalSamples = 0,
			int minBlockSize = 4096,
			int maxBlockSize = 4096,
			int minFrameSize = 0,
			int maxFrameSize = 0,
			byte[]? md5 = null)
		{
			var sr = sampleRate & 0xFFFFF;
			var ch = (channels - 1) & 0x07;
			var bps = (bitsPerSample - 1) & 0x1F;
			var samplesUpper = (int)((totalSamples >> 32) & 0x0F);
			var samplesLower = (uint)(totalSamples & 0xFFFFFFFF);

			byte[] properties = [
				(byte)((sr >> 12) & 0xFF),
				(byte)((sr >> 4) & 0xFF),
				(byte)(((sr & 0x0F) << 4) | ((ch & 0x07) << 1) | ((bps >> 4) & 0x01)),
				(byte)(((bps & 0x0F) << 4) | (samplesUpper & 0x0F)),
				(byte)((samplesLower >> 24) & 0xFF),
				(byte)((samplesLower >> 16) & 0xFF),
				(byte)((samplesLower >> 8) & 0xFF),
				(byte)(samplesLower & 0xFF)];
			return AssembleStreamInfoBody (minBlockSize, maxBlockSize, minFrameSize, maxFrameSize, properties, md5);
		}

		/// <summary>
		/// Builds one 18-byte seek point of a SEEKTABLE block: the first sample number and the byte offset of its frame
		/// (both 64-bit big-endian), and the number of samples in the frame (16-bit big-endian) (FLAC format,
		/// "METADATA_BLOCK_SEEKTABLE").
		/// </summary>
		public static byte[] CreateSeekPoint (ulong sampleNumber, ulong byteOffset, ushort sampleCount)
		{
			using var builder = new BinaryDataBuilder ();
			builder.AddUInt64BE (sampleNumber);
			builder.AddUInt64BE (byteOffset);
			builder.AddUInt16BE (sampleCount);
			return builder.ToArray ();
		}

		/// <summary>
		/// Builds the body of an APPLICATION block: a 4-character ASCII application ID, then the application's data
		/// (FLAC format, "METADATA_BLOCK_APPLICATION").
		/// </summary>
		/// <param name="applicationId">The ID, padded with spaces or cut to 4 characters.</param>
		/// <param name="content">The application data.</param>
		public static byte[] CreateApplicationBody (string applicationId, params byte[] content) =>
			[.. Encoding.ASCII.GetBytes (applicationId.PadRight (4)[..4]), .. content];

		/// <summary>
		/// Builds the body of a CUESHEET block that holds only the lead-out track (FLAC format,
		/// "METADATA_BLOCK_CUESHEET"): the 128-byte media catalog number, the 64-bit big-endian lead-in, a flag byte with the
		/// compact-disc bit and 258 reserved bytes, a track count of 1, and track 170 with no index points.
		/// </summary>
		/// <param name="mediaCatalogNumber">ASCII catalog number, null-padded to 128 bytes.</param>
		/// <param name="isCompactDisc">True to set the compact-disc bit.</param>
		/// <param name="leadInSamples">Lead-in samples.</param>
		public static byte[] CreateCueSheetBody (string mediaCatalogNumber = "", bool isCompactDisc = false, ulong leadInSamples = 0)
		{
			using var builder = new BinaryDataBuilder ();

			var catalogBytes = Encoding.ASCII.GetBytes (mediaCatalogNumber);
			builder.Add (catalogBytes);
			builder.AddZeros (128 - catalogBytes.Length);

			builder.AddUInt64BE (leadInSamples);
			builder.Add ((byte)(isCompactDisc ? 0x80 : 0x00));
			builder.AddZeros (258);
			builder.Add ((byte)1);

			// The lead-out track: offset 0, number 170, no ISRC, non-audio, 13 reserved bytes, no index points.
			builder.AddUInt64BE (0);
			builder.Add ((byte)170);
			builder.AddZeros (12);
			builder.Add ((byte)0x80);
			builder.AddZeros (13);
			builder.Add ((byte)0);

			return builder.ToArray ();
		}

		/// <summary>
		/// Creates a minimal valid FLAC file with STREAMINFO.
		/// Default properties: 44100Hz, 2 channels, 16-bit, 0 samples.
		/// </summary>
		public static byte[] CreateMinimal ()
		{
			return CreateWithStreamInfo (44100, 2, 16, 0);
		}

		/// <summary>
		/// Creates a FLAC file with custom STREAMINFO properties.
		/// </summary>
		/// <param name="sampleRate">Sample rate in Hz.</param>
		/// <param name="channels">Number of channels (1-8).</param>
		/// <param name="bitsPerSample">Bits per sample (4-32).</param>
		/// <param name="totalSamples">Total number of samples.</param>
		/// <param name="minBlockSize">Minimum block size (16 bits).</param>
		/// <param name="maxBlockSize">Maximum block size (16 bits).</param>
		public static byte[] CreateWithStreamInfo (int sampleRate, int channels, int bitsPerSample, ulong totalSamples, int minBlockSize = 4096, int maxBlockSize = 4096) =>
			[.. TestConstants.Magic.Flac, .. CreateMetadataBlock (TestConstants.Flac.BlockTypeStreamInfo, CreateStreamInfoBody (sampleRate, channels, bitsPerSample, totalSamples, minBlockSize, maxBlockSize), last: true)];

		/// <summary>
		/// Creates a FLAC file with a specific MD5 signature.
		/// </summary>
		/// <param name="md5">16-byte MD5 signature, or null for all zeros.</param>
		public static byte[] CreateWithMd5 (byte[]? md5 = null) =>
			[.. TestConstants.Magic.Flac, .. CreateMetadataBlock (TestConstants.Flac.BlockTypeStreamInfo, AssembleStreamInfoBody (4096, 4096, 0, 0, FixedStreamInfoProperties, md5), last: true)];

		/// <summary>
		/// Creates a FLAC file with custom block and frame sizes in STREAMINFO.
		/// </summary>
		/// <param name="minBlockSize">Minimum block size (16-bit, 16-65535).</param>
		/// <param name="maxBlockSize">Maximum block size (16-bit, 16-65535).</param>
		/// <param name="minFrameSize">Minimum frame size (24-bit, 0 = unknown).</param>
		/// <param name="maxFrameSize">Maximum frame size (24-bit, 0 = unknown).</param>
		public static byte[] CreateWithBlockAndFrameSizes (
			int minBlockSize,
			int maxBlockSize,
			int minFrameSize,
			int maxFrameSize) =>
			[.. TestConstants.Magic.Flac, .. CreateMetadataBlock (TestConstants.Flac.BlockTypeStreamInfo, AssembleStreamInfoBody (minBlockSize, maxBlockSize, minFrameSize, maxFrameSize, FixedStreamInfoProperties, null), last: true)];

		/// <summary>
		/// Creates a FLAC file with a Vorbis Comment block.
		/// </summary>
		public static byte[] CreateWithVorbisComment (string? title = null, string? artist = null)
		{
			var comment = new TagLibSharp2.Xiph.VorbisComment (TestConstants.Vendors.TagLibSharp2);
			if (!string.IsNullOrEmpty (title))
				comment.Title = title;
			if (!string.IsNullOrEmpty (artist))
				comment.Artist = artist;

			return [.. FileHead (), .. CreateMetadataBlock (TestConstants.Flac.BlockTypeVorbisComment, comment.Render ().ToArray (), last: true)];
		}

		/// <summary>
		/// Creates a FLAC file with a picture block.
		/// </summary>
		public static byte[] CreateWithPicture (PictureType pictureType = PictureType.FrontCover)
		{
			var jpegData = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10 };
			var picture = new FlacPicture ("image/jpeg", pictureType, "", new BinaryData (jpegData), 100, 100, 24, 0);

			return [.. FileHead (), .. CreateMetadataBlock (TestConstants.Flac.BlockTypePicture, picture.RenderContent ().ToArray (), last: true)];
		}

		/// <summary>
		/// Creates a FLAC file with multiple pictures.
		/// </summary>
		public static byte[] CreateWithMultiplePictures ()
		{
			var pic1Data = new FlacPicture ("image/jpeg", PictureType.FrontCover, "",
				new BinaryData (new byte[] { 0xFF, 0xD8 }), 100, 100, 24, 0).RenderContent ();
			var pic2Data = new FlacPicture ("image/jpeg", PictureType.BackCover, "",
				new BinaryData (new byte[] { 0xFF, 0xD9 }), 200, 200, 24, 0).RenderContent ();

			return [
				.. FileHead (),
				.. CreateMetadataBlock (TestConstants.Flac.BlockTypePicture, pic1Data.ToArray ()),
				.. CreateMetadataBlock (TestConstants.Flac.BlockTypePicture, pic2Data.ToArray (), last: true)];
		}

		/// <summary>
		/// Creates a FLAC file with audio data following the metadata.
		/// </summary>
		public static byte[] CreateWithAudioData (byte[] audioData) =>
			[.. TestConstants.Magic.Flac, .. CreateMetadataBlock (TestConstants.Flac.BlockTypeStreamInfo, CreateStreamInfoBody (), last: true), .. audioData];

		/// <summary>
		/// Creates a FLAC file with a SEEKTABLE block.
		/// </summary>
		public static byte[] CreateWithSeekTable ()
		{
			// Two seek points: sample 0 at offset 0, and sample 44100 at offset 12345, 4096 samples each.
			byte[] seekTable = [.. CreateSeekPoint (0, 0, 4096), .. CreateSeekPoint (44100, 12345, 4096)];

			return [.. FileHead (), .. CreateMetadataBlock (TestConstants.Flac.BlockTypeSeekTable, seekTable, last: true)];
		}

		/// <summary>
		/// Creates a FLAC file with an APPLICATION block.
		/// </summary>
		public static byte[] CreateWithApplicationBlock (string appId = "TEST") =>
			[.. FileHead (), .. CreateMetadataBlock (TestConstants.Flac.BlockTypeApplication, CreateApplicationBody (appId, 0x01, 0x02, 0x03, 0x04, 0x05), last: true)];

		/// <summary>
		/// Creates a FLAC file with both SEEKTABLE and APPLICATION blocks.
		/// </summary>
		public static byte[] CreateWithSeekTableAndApplication () =>
			[
				.. FileHead (),
				.. CreateMetadataBlock (TestConstants.Flac.BlockTypeSeekTable, CreateSeekPoint (0, 0, 0)),
				.. CreateMetadataBlock (TestConstants.Flac.BlockTypeApplication, CreateApplicationBody ("APPL", 0xAA, 0xBB), last: true)];

		/// <summary>
		/// Creates a FLAC file with an invalid STREAMINFO size for error testing.
		/// </summary>
		public static byte[] CreateWithInvalidStreamInfoSize (int size) =>
			[.. TestConstants.Magic.Flac, .. CreateMetadataBlockHeader (TestConstants.Flac.BlockTypeStreamInfo, size, last: true), .. new byte[size]];

		// "fLaC" and a STREAMINFO block (44100Hz, 2 channels, 16-bit, 0 samples) that is not the last block.
		static byte[] FileHead () =>
			[.. TestConstants.Magic.Flac, .. CreateMetadataBlock (TestConstants.Flac.BlockTypeStreamInfo, CreateStreamInfoBody ())];

		static byte[] AssembleStreamInfoBody (int minBlockSize, int maxBlockSize, int minFrameSize, int maxFrameSize, ReadOnlySpan<byte> properties, byte[]? md5)
		{
			using var builder = new BinaryDataBuilder ();
			builder.Add ((byte)((minBlockSize >> 8) & 0xFF));
			builder.Add ((byte)(minBlockSize & 0xFF));
			builder.Add ((byte)((maxBlockSize >> 8) & 0xFF));
			builder.Add ((byte)(maxBlockSize & 0xFF));
			builder.Add ((byte)((minFrameSize >> 16) & 0xFF));
			builder.Add ((byte)((minFrameSize >> 8) & 0xFF));
			builder.Add ((byte)(minFrameSize & 0xFF));
			builder.Add ((byte)((maxFrameSize >> 16) & 0xFF));
			builder.Add ((byte)((maxFrameSize >> 8) & 0xFF));
			builder.Add ((byte)(maxFrameSize & 0xFF));
			builder.Add (properties);
			if (md5 is { Length: 16 })
				builder.Add (md5);
			else
				builder.AddZeros (16);
			return builder.ToArray ();
		}
	}

	/// <summary>
	/// Builders for Ogg Vorbis file test data.
	/// </summary>
	/// <remarks>
	/// Spec: RFC 3533 (Ogg pages and packet lacing) and the Vorbis I specification (identification, comment and setup
	/// header packets).
	/// </remarks>
	public static class Ogg
	{
		/// <summary>
		/// Appends an audio page to an Ogg stream of header pages: the last page loses its end-of-stream flag (its CRC
		/// recomputed), and a new page of the same serial number, the next sequence number, <paramref name="granulePosition"/>
		/// and the end-of-stream flag carries <paramref name="packet"/> (RFC 3533 §6: the last page of a stream has EOS).
		/// </summary>
		/// <param name="stream">One logical stream's pages.</param>
		/// <param name="packet">The audio packet the new page holds.</param>
		/// <param name="granulePosition">The new page's granule position.</param>
		/// <returns>The longer stream.</returns>
		public static byte[] AppendAudioPage (byte[] stream, byte[] packet, ulong granulePosition)
		{
			var file = stream.ToArray ();
			var last = 0;
			for (var at = 0; at + 27 <= file.Length;) {
				last = at;
				at += PageLength (file, at);
			}
			var lastLength = file.Length - last;
			file[last + 5] = (byte)(file[last + 5] & ~(byte)OggPageFlags.EndOfStream);
			file.AsSpan (last + 22, 4).Clear ();
			BinaryPrimitives.WriteUInt32LittleEndian (file.AsSpan (last + 22), PageCrc (file.AsSpan (last, lastLength)));
			var serial = BinaryPrimitives.ReadUInt32LittleEndian (file.AsSpan (last + 14));
			var sequence = BinaryPrimitives.ReadUInt32LittleEndian (file.AsSpan (last + 18));
			// RFC 3533 §4: a later page's granule position is greater than the one it follows.
			// A granule of all ones means no packet finishes on the page (RFC 3533 §6). Adding to it wraps.
			var previous = BinaryPrimitives.ReadUInt64LittleEndian (file.AsSpan (last + 6));
			if (previous != ulong.MaxValue && granulePosition <= previous && previous <= ulong.MaxValue - 4096)
				granulePosition = previous + 4096;
			return [.. file, .. CreatePage (packet, sequence + 1, OggPageFlags.EndOfStream, serial, granulePosition: granulePosition)];
		}

		/// <summary>
		/// Returns <paramref name="stream"/> with every page moved to the logical stream <paramref name="serial"/>, each
		/// page's CRC recomputed: appended to another stream, it makes a chained file of two links (RFC 3533 §4).
		/// </summary>
		/// <param name="stream">A whole logical stream, its pages in order.</param>
		/// <param name="serial">The serial number its pages take.</param>
		/// <returns>The same pages under the new serial number.</returns>
		public static byte[] WithSerial (byte[] stream, uint serial)
		{
			var file = stream.ToArray ();
			for (var at = 0; at + 27 <= file.Length;) {
				var length = PageLength (file, at);
				BinaryPrimitives.WriteUInt32LittleEndian (file.AsSpan (at + 14), serial);
				file.AsSpan (at + 22, 4).Clear ();
				BinaryPrimitives.WriteUInt32LittleEndian (file.AsSpan (at + 22), PageCrc (file.AsSpan (at, length)));
				at += length;
			}
			return file;
		}

		/// <summary>
		/// The checksum of a page whose checksum field holds zeros (RFC 3533 §6): a CRC-32 with the generator polynomial
		/// 0x04C11DB7, an initial value and a final XOR of zero, and no bit reflection. Computed here and not by the
		/// library, so a page the builders make does not inherit the library's arithmetic.
		/// </summary>
		/// <param name="page">The whole page, its four checksum bytes zero.</param>
		/// <returns>The value the checksum field takes, stored little-endian.</returns>
		public static uint PageCrc (ReadOnlySpan<byte> page)
		{
			var crc = 0u;
			foreach (var value in page) {
				crc ^= (uint)value << 24;
				for (var bit = 0; bit < 8; bit++)
					crc = (crc & 0x8000_0000) != 0 ? (crc << 1) ^ 0x04C1_1DB7 : crc << 1;
			}

			return crc;
		}

		// The page that starts at at, header plus segment table plus body (RFC 3533 §6).
		static int PageLength (byte[] file, int at)
		{
			var segments = file[at + 26];
			var length = 27 + segments;
			for (var i = 0; i < segments; i++)
				length += file[at + 27 + i];
			return length;
		}

		/// <summary>
		/// Creates an Ogg page around one packet (RFC 3533 §6): the "OggS" header with its CRC, the segment table and the data.
		/// </summary>
		/// <param name="data">Page data (will be segmented automatically unless a segment table is given).</param>
		/// <param name="sequenceNumber">Page sequence number.</param>
		/// <param name="flags">Page flags (BOS, EOS, continuation).</param>
		/// <param name="serialNumber">Stream serial number.</param>
		/// <param name="calculateCrc">If true, calculate proper CRC; if false, use zeroes (for simpler testing).</param>
		/// <param name="granulePosition">The granule position of the page.</param>
		/// <param name="segmentTable">The lacing values, or null for the packet's own (<see cref="CreateSegmentTable"/>).
		/// Written as given, so it can lace more or fewer bytes than the page holds.</param>
		/// <returns>Complete Ogg page bytes.</returns>
		/// <exception cref="ArgumentException">The page would hold more than 255 lacing values.</exception>
		public static byte[] CreatePage (
			byte[] data,
			uint sequenceNumber,
			OggPageFlags flags,
			uint serialNumber = 1,
			bool calculateCrc = true,
			ulong granulePosition = 0,
			byte[]? segmentTable = null)
		{
			// RFC 3533 §6: the number of lacing values is one byte, so a page holds at most 255 of them. The table given
			// is at fault, or else the data the table is made from.
			var tableFrom = segmentTable is null ? nameof (data) : nameof (segmentTable);
			segmentTable ??= CreateSegmentTable (data.Length);
			if (segmentTable.Length > 255)
				throw new ArgumentException ($"{segmentTable.Length} lacing values do not fit the one-byte count of a page.", tableFrom);
			using var builder = new BinaryDataBuilder ();

			builder.Add (TestConstants.Magic.Ogg);
			builder.Add ((byte)0);
			builder.Add ((byte)flags);
			builder.AddUInt64LE (granulePosition);
			builder.AddUInt32LE (serialNumber);
			builder.AddUInt32LE (sequenceNumber);

			// CRC placeholder
			builder.AddUInt32LE (0);

			builder.Add ((byte)segmentTable.Length);
			builder.Add (segmentTable);
			builder.Add (data);

			var page = builder.ToArray ();

			if (calculateCrc) {
				var crc = PageCrc (page);
				page[22] = (byte)(crc & 0xFF);
				page[23] = (byte)((crc >> 8) & 0xFF);
				page[24] = (byte)((crc >> 16) & 0xFF);
				page[25] = (byte)((crc >> 24) & 0xFF);
			}

			return page;
		}

		/// <summary>
		/// Creates the lacing values of a packet of <paramref name="dataLength"/> bytes (RFC 3533 §6): one 255 for each full
		/// 255 bytes, then the remainder. A packet that ends here ends with a value below 255, which is 0 when the length is a
		/// multiple of 255; a packet that goes on to the next page has no such final value.
		/// </summary>
		/// <param name="dataLength">The packet's bytes on this page.</param>
		/// <param name="packetEnds">True when the packet ends on this page.</param>
		public static byte[] CreateSegmentTable (int dataLength, bool packetEnds = true)
		{
			var table = new List<byte> ();
			for (var remaining = dataLength; remaining >= 255; remaining -= 255)
				table.Add (255);
			var last = dataLength % 255;
			if (packetEnds || last > 0)
				table.Add ((byte)last);
			return [.. table];
		}

		/// <summary>
		/// Creates an Ogg page that holds several whole packets, each laced to its own end (RFC 3533 §6).
		/// </summary>
		/// <param name="packets">The packets, in order.</param>
		/// <param name="sequenceNumber">Page sequence number.</param>
		/// <param name="flags">Page flags.</param>
		/// <param name="serialNumber">Stream serial number.</param>
		/// <param name="granulePosition">The granule position of the page.</param>
		/// <param name="calculateCrc">If true, calculate the CRC.</param>
		public static byte[] CreatePageOfPackets (
			byte[][] packets,
			uint sequenceNumber,
			OggPageFlags flags,
			uint serialNumber = 1,
			ulong granulePosition = 0,
			bool calculateCrc = true) =>
			CreatePage (
				[.. packets.SelectMany (packet => packet)],
				sequenceNumber,
				flags,
				serialNumber,
				calculateCrc,
				granulePosition,
				[.. packets.SelectMany (packet => CreateSegmentTable (packet.Length))]);

		/// <summary>
		/// Creates one link of a chain, a whole logical stream (RFC 3533 §4): the first header packet alone on the
		/// beginning-of-stream page, the other header packets together on the second page, as the Vorbis (Vorbis I
		/// specification §A.2), Opus (RFC 7845 §3) and FLAC (https://xiph.org/flac/ogg_mapping.html) mappings place
		/// them, then one page for each entry of <paramref name="audioPages"/>. Every page carries
		/// <paramref name="serialNumber"/>, the sequence numbers count from 0, and the two header pages have the granule
		/// position 0. Several links one after another make a chain.
		/// </summary>
		/// <param name="serialNumber">The link's stream serial number.</param>
		/// <param name="headerPackets">The codec's header packets, at least two.</param>
		/// <param name="audioPages">Each audio page's whole packets, at least one, and its granule position. With no
		/// entry the link is its two header pages.</param>
		/// <param name="endOfStream">True to set the end-of-stream flag on the link's last page.</param>
		/// <exception cref="ArgumentException">There are fewer than two header packets, a page has no packet, or a
		/// page's packets need more than the 255 lacing values a page holds (RFC 3533 §6).</exception>
		public static byte[] CreateLink (
			uint serialNumber,
			byte[][] headerPackets,
			(byte[][] Packets, ulong GranulePosition)[] audioPages,
			bool endOfStream = true)
		{
			if (headerPackets.Length < 2)
				throw new ArgumentException ("A link has the first header packet on one page and the others on the next.", nameof (headerPackets));

			(byte[][] Packets, ulong GranulePosition)[] pages = [([headerPackets[0]], 0), (headerPackets[1..], 0), .. audioPages];
			var link = new List<byte> ();
			for (var i = 0; i < pages.Length; i++) {
				var (packets, granulePosition) = pages[i];
				if (packets.Length == 0)
					throw new ArgumentException ($"Page {i} has no packet.", nameof (audioPages));
				var lacingValues = packets.Sum (packet => CreateSegmentTable (packet.Length).Length);
				if (lacingValues > 255)
					throw new ArgumentException ($"Page {i} needs {lacingValues} lacing values and a page holds 255.", i < 2 ? nameof (headerPackets) : nameof (audioPages));

				var flags = i == 0 ? OggPageFlags.BeginOfStream : OggPageFlags.None;
				if (endOfStream && i == pages.Length - 1)
					flags |= OggPageFlags.EndOfStream;
				link.AddRange (CreatePageOfPackets (packets, (uint)i, flags, serialNumber, granulePosition));
			}

			return [.. link];
		}

		/// <summary>
		/// Creates the pages of one packet that spans pages (RFC 3533 §6): full pages of 255 lacing values of 255, then a
		/// page that ends the packet. The pages after the first carry the continuation flag. A packet that is a multiple of
		/// 65025 bytes ends on a page of its own with the single lacing value 0.
		/// </summary>
		/// <param name="packet">The packet.</param>
		/// <param name="firstPageFlags">Flags of the first page.</param>
		/// <param name="sequence">The sequence number of the first page; on return, the next unused one.</param>
		/// <param name="calculateCrc">If true, calculate the CRCs.</param>
		/// <param name="unfinishedPagesCarryMinusOne">True to give the pages on which the packet goes on the granule
		/// position -1, "no packets finish on this page" (RFC 3533 §6).</param>
		/// <param name="serialNumber">Stream serial number.</param>
		public static byte[] CreatePacketPages (
			byte[] packet,
			OggPageFlags firstPageFlags,
			ref uint sequence,
			bool calculateCrc = true,
			bool unfinishedPagesCarryMinusOne = false,
			uint serialNumber = 1)
		{
			const int maxPageBytes = 255 * 255;
			using var builder = new BinaryDataBuilder ();
			var offset = 0;
			var first = true;
			while (offset < packet.Length) {
				var remaining = packet.Length - offset;
				var flags = first ? firstPageFlags : OggPageFlags.Continuation;
				first = false;
				if (remaining >= maxPageBytes) {
					var granule = unfinishedPagesCarryMinusOne ? ulong.MaxValue : 0;
					builder.Add (CreatePage (packet[offset..(offset + maxPageBytes)], sequence++, flags, serialNumber, calculateCrc, granule, [.. Enumerable.Repeat ((byte)255, 255)]));
					offset += maxPageBytes;
				} else {
					builder.Add (CreatePage (packet[offset..], sequence++, flags, serialNumber, calculateCrc));
					return builder.ToArray ();
				}
			}

			// A packet that fills its last page to the segment limit cannot hold its terminating 0 there.
			if (packet.Length > 0)
				builder.Add (CreatePage ([], sequence++, OggPageFlags.Continuation, serialNumber, calculateCrc, 0, [0]));

			return builder.ToArray ();
		}

		/// <summary>
		/// Creates a Vorbis identification packet (Vorbis I specification §4.2.2): packet type 1, "vorbis", version,
		/// channels, sample rate, the three bitrates, the block sizes byte and the framing bit.
		/// </summary>
		/// <param name="sampleRate">Sample rate in Hz.</param>
		/// <param name="channels">Number of channels.</param>
		/// <param name="bitrateNominal">Nominal bitrate (the maximum and minimum are written as 0).</param>
		/// <param name="blockSizes">The byte that holds both block sizes, 4 bits each.</param>
		/// <param name="framingBit">The framing bit: true writes 1, false writes 0.</param>
		/// <param name="version">The vorbis_version, which the specification requires to be 0.</param>
		public static byte[] CreateIdentificationPacket (
			int sampleRate = TestConstants.AudioProperties.SampleRate44100,
			int channels = TestConstants.AudioProperties.ChannelsStereo,
			int bitrateNominal = 128000,
			byte blockSizes = 0xB8,
			bool framingBit = true,
			uint version = 0)
		{
			using var builder = new BinaryDataBuilder ();

			// Packet type + "vorbis"
			builder.Add (TestConstants.Ogg.PacketTypeIdentification);
			builder.Add (TestConstants.Magic.Vorbis);

			builder.AddUInt32LE (version);
			builder.Add ((byte)channels);
			builder.AddUInt32LE ((uint)sampleRate);

			// Bitrate (max, nominal, min)
			builder.AddUInt32LE (0);
			builder.AddUInt32LE ((uint)bitrateNominal);
			builder.AddUInt32LE (0);

			// Block sizes (4 bits each)
			builder.Add (blockSizes);

			builder.Add ((byte)(framingBit ? 0x01 : 0x00));

			return builder.ToArray ();
		}

		/// <summary>
		/// Creates a Vorbis comment packet with framing bit.
		/// </summary>
		public static byte[] CreateCommentPacket (TagLibSharp2.Xiph.VorbisComment comment, bool validFramingBit = true)
		{
			var commentData = comment.Render ().ToArray ();
			using var builder = new BinaryDataBuilder ();

			// Packet type + "vorbis"
			builder.Add (TestConstants.Ogg.PacketTypeComment);
			builder.Add (TestConstants.Magic.Vorbis);

			// Comment data
			builder.Add (commentData);

			// Framing bit. The spec requires 1; some files store 0.
			builder.Add ((byte)(validFramingBit ? 0x01 : 0x00));

			return builder.ToArray ();
		}

		/// <summary>
		/// Creates a Vorbis comment packet (Vorbis I specification §5.2) whose declared counts and lengths the caller
		/// sets: type 3, "vorbis", a 1-byte vendor "X", the declared comment count, each field's declared length and bytes,
		/// then the tail as given (a framing byte and any padding).
		/// </summary>
		/// <param name="declaredCount">The user comment list length the packet declares.</param>
		/// <param name="fields">Each field's declared length and its bytes.</param>
		/// <param name="tail">The bytes after the last field.</param>
		public static byte[] CreateCommentPacketWithDeclaredFields (uint declaredCount, (uint Length, byte[] Bytes)[] fields, params byte[] tail)
		{
			using var comment = new BinaryDataBuilder ();
			comment.Add (TestConstants.Ogg.PacketTypeComment);
			comment.Add (TestConstants.Magic.Vorbis);
			comment.AddUInt32LE (1);
			comment.Add ((byte)'X');
			comment.AddUInt32LE (declaredCount);
			foreach (var (length, bytes) in fields) {
				comment.AddUInt32LE (length);
				comment.Add (bytes);
			}

			if (tail.Length > 0)
				comment.Add (tail);
			return comment.ToArray ();
		}

		/// <summary>
		/// Creates a minimal Vorbis setup packet: type 5, "vorbis" and placeholder bytes (Vorbis I specification §4.2.4).
		/// </summary>
		/// <param name="placeholderLength">How many zero bytes follow the header.</param>
		public static byte[] CreateSetupPacket (int placeholderLength = 10)
		{
			using var builder = new BinaryDataBuilder ();
			builder.Add (TestConstants.Ogg.PacketTypeSetup);
			builder.Add (TestConstants.Magic.Vorbis);
			builder.Add (new byte[placeholderLength]);
			return builder.ToArray ();
		}

		/// <summary>
		/// Creates a minimal valid Ogg Vorbis file with metadata.
		/// </summary>
		/// <param name="title">Title metadata (null or empty to skip).</param>
		/// <param name="artist">Artist metadata (null or empty to skip).</param>
		/// <param name="calculateCrc">If true, pages have valid CRCs.</param>
		public static byte[] CreateMinimalFile (string title = "Test", string artist = "Artist", bool calculateCrc = true)
		{
			var comment = new TagLibSharp2.Xiph.VorbisComment (TestConstants.Vendors.TagLibSharp2);
			if (!string.IsNullOrEmpty (title))
				comment.Title = title;
			if (!string.IsNullOrEmpty (artist))
				comment.Artist = artist;

			return CreateFile (comment, calculateCrc: calculateCrc);
		}

		/// <summary>
		/// Creates an Ogg Vorbis file with custom audio properties.
		/// </summary>
		public static byte[] CreateFileWithProperties (
			int sampleRate = TestConstants.AudioProperties.SampleRate44100,
			int channels = TestConstants.AudioProperties.ChannelsStereo,
			int bitrateNominal = 128000,
			bool calculateCrc = true)
		{
			var comment = new TagLibSharp2.Xiph.VorbisComment (TestConstants.Vendors.TagLibSharp2);
			return CreateFile (comment, sampleRate, channels, bitrateNominal, calculateCrc: calculateCrc);
		}

		/// <summary>
		/// Creates an Ogg Vorbis file whose comment-packet framing bit is 0 and whose title is Loom.
		/// </summary>
		public static byte[] CreateFileWithInvalidFramingBit (bool calculateCrc = true)
		{
			var comment = new TagLibSharp2.Xiph.VorbisComment (TestConstants.Vendors.TagLibSharp2);
			comment.Title = "Loom";
			return CreateFile (comment, validFramingBit: false, calculateCrc: calculateCrc);
		}

		/// <summary>
		/// Creates an Ogg Vorbis file with a multi-page comment spanning 3+ pages.
		/// </summary>
		public static byte[] CreateFileWithMultiPageComment (bool calculateCrc = true)
		{
			var comment = new TagLibSharp2.Xiph.VorbisComment (TestConstants.Vendors.TagLibSharp2);
			comment.Title = "Multi-Page Title";
			// Create a 70KB+ field to span multiple pages
			comment.SetValue ("LONGFIELD", new string ('X', 70000));

			return CreateFile (comment, splitCommentAcrossPages: true, calculateCrc: calculateCrc);
		}

		/// <summary>
		/// Creates an Ogg page with non-Vorbis data for error testing.
		/// </summary>
		public static byte[] CreatePageWithNonVorbisData (bool calculateCrc = true)
		{
			var data = new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 };
			return CreatePage (data, 0, OggPageFlags.BeginOfStream | OggPageFlags.EndOfStream, calculateCrc: calculateCrc);
		}

		/// <summary>
		/// Creates an Ogg Vorbis file with an invalid vorbis_version for error testing.
		/// Per spec, vorbis_version must be 0. Any other value is invalid.
		/// </summary>
		public static byte[] CreateFileWithInvalidVorbisVersion (uint version = 1, bool calculateCrc = true)
		{
			using var builder = new BinaryDataBuilder ();

			var idPacket = CreateIdentificationPacket (44100, 2, 128000, version: version);
			builder.Add (CreatePage (idPacket, 0, OggPageFlags.BeginOfStream, calculateCrc: calculateCrc));

			var comment = new TagLibSharp2.Xiph.VorbisComment ("Test");
			var commentPacket = CreateCommentPacket (comment, validFramingBit: true);
			builder.Add (CreatePage (commentPacket, 1, OggPageFlags.None, calculateCrc: calculateCrc));

			var setupPacket = CreateSetupPacket ();
			builder.Add (CreatePage (setupPacket, 2, OggPageFlags.EndOfStream, calculateCrc: calculateCrc));

			return builder.ToArray ();
		}

		/// <summary>
		/// Creates a complete Ogg Vorbis file with full control over parameters.
		/// </summary>
		public static byte[] CreateFile (
			TagLibSharp2.Xiph.VorbisComment comment,
			int sampleRate = TestConstants.AudioProperties.SampleRate44100,
			int channels = TestConstants.AudioProperties.ChannelsStereo,
			int bitrateNominal = 128000,
			bool validFramingBit = true,
			bool splitCommentAcrossPages = false,
			bool calculateCrc = true)
		{
			using var builder = new BinaryDataBuilder ();

			var idPacket = CreateIdentificationPacket (sampleRate, channels, bitrateNominal);
			var commentPacket = CreateCommentPacket (comment, validFramingBit);
			var setupPacket = CreateSetupPacket ();

			// Page 1: BOS with identification header
			builder.Add (CreatePage (idPacket, 0, OggPageFlags.BeginOfStream, calculateCrc: calculateCrc));

			if (splitCommentAcrossPages) {
				// The comment packet spans pages; the setup packet and EOS follow on the next sequence number.
				var sequenceNum = 1u;
				builder.Add (CreatePacketPages (commentPacket, OggPageFlags.None, ref sequenceNum, calculateCrc));
				builder.Add (CreatePage (setupPacket, sequenceNum, OggPageFlags.EndOfStream, calculateCrc: calculateCrc));
			} else {
				// Page 2: Comment header
				builder.Add (CreatePage (commentPacket, 1, OggPageFlags.None, calculateCrc: calculateCrc));

				// Page 3: Setup + EOS
				builder.Add (CreatePage (setupPacket, 2, OggPageFlags.EndOfStream, calculateCrc: calculateCrc));
			}

			return builder.ToArray ();
		}
	}

	/// <summary>
	/// Builders for Ogg Opus file test data.
	/// </summary>
	/// <remarks>
	/// Spec: RFC 7845 (OpusHead and OpusTags packets in an Ogg stream) over RFC 3533 pages.
	/// </remarks>
	public static class Opus
	{
		/// <summary>
		/// Creates an OpusHead identification packet (RFC 7845 §5.1): "OpusHead", version, channel count, pre-skip, input
		/// sample rate, output gain and channel mapping family, then the mapping table the family needs.
		/// </summary>
		/// <param name="channels">Channel count.</param>
		/// <param name="preSkip">Pre-skip in 48 kHz samples.</param>
		/// <param name="inputSampleRate">The original input sample rate.</param>
		/// <param name="outputGain">Output gain in Q7.8 dB.</param>
		/// <param name="version">The version byte; the specification requires 1.</param>
		/// <param name="mappingFamily">Channel mapping family (0 has no table).</param>
		/// <param name="channelMappingTable">The bytes after the family: stream count, coupled count and the mapping, or null for none.</param>
		public static byte[] CreateOpusHeadPacket (
			int channels = TestConstants.AudioProperties.ChannelsStereo,
			ushort preSkip = 312,
			uint inputSampleRate = TestConstants.AudioProperties.SampleRate48000,
			short outputGain = 0,
			byte version = 1,
			byte mappingFamily = 0,
			byte[]? channelMappingTable = null)
		{
			using var builder = new BinaryDataBuilder ();

			// Magic "OpusHead" (8 bytes)
			builder.Add (TestConstants.Magic.OpusHead);

			builder.Add (version);
			builder.Add ((byte)channels);
			builder.AddUInt16LE (preSkip);
			builder.AddUInt32LE (inputSampleRate);

			// Output gain (little-endian, signed)
			builder.AddUInt16LE ((ushort)outputGain);

			builder.Add (mappingFamily);
			if (channelMappingTable is not null)
				builder.Add (channelMappingTable);

			return builder.ToArray ();
		}

		/// <summary>
		/// Creates an OpusTags packet (RFC 7845 §5.2; no framing bit, unlike Vorbis).
		/// </summary>
		public static byte[] CreateOpusTagsPacket (TagLibSharp2.Xiph.VorbisComment comment)
		{
			var commentData = comment.Render ().ToArray ();
			using var builder = new BinaryDataBuilder ();

			// Magic "OpusTags" (8 bytes)
			builder.Add (TestConstants.Magic.OpusTags);

			// Comment data (NO framing bit for Opus!)
			builder.Add (commentData);

			return builder.ToArray ();
		}

		/// <summary>
		/// Creates a minimal valid Ogg Opus file with metadata.
		/// </summary>
		/// <param name="title">Title metadata (null or empty to skip).</param>
		/// <param name="artist">Artist metadata (null or empty to skip).</param>
		/// <param name="calculateCrc">If true, pages have valid CRCs.</param>
		public static byte[] CreateMinimalFile (string title = "Test", string artist = "Artist", bool calculateCrc = true)
		{
			var comment = new TagLibSharp2.Xiph.VorbisComment (TestConstants.Vendors.TagLibSharp2);
			if (!string.IsNullOrEmpty (title))
				comment.Title = title;
			if (!string.IsNullOrEmpty (artist))
				comment.Artist = artist;

			return CreateFile (comment, calculateCrc: calculateCrc);
		}

		/// <summary>
		/// Creates an Ogg Opus file with custom audio properties.
		/// </summary>
		public static byte[] CreateFileWithProperties (
			int channels = TestConstants.AudioProperties.ChannelsStereo,
			ushort preSkip = 312,
			uint inputSampleRate = TestConstants.AudioProperties.SampleRate48000,
			ulong granulePosition = 480000, // 10 seconds at 48kHz
			bool calculateCrc = true)
		{
			var comment = new TagLibSharp2.Xiph.VorbisComment (TestConstants.Vendors.TagLibSharp2);
			return CreateFile (comment, channels, preSkip, inputSampleRate, granulePosition, calculateCrc: calculateCrc);
		}

		/// <summary>
		/// Creates a complete Ogg Opus file with full control over parameters.
		/// </summary>
		public static byte[] CreateFile (
			TagLibSharp2.Xiph.VorbisComment comment,
			int channels = TestConstants.AudioProperties.ChannelsStereo,
			ushort preSkip = 312,
			uint inputSampleRate = TestConstants.AudioProperties.SampleRate48000,
			ulong granulePosition = 480000, // 10 seconds at 48kHz
			bool calculateCrc = true) =>
			AssembleFile (CreateOpusHeadPacket (channels, preSkip, inputSampleRate), comment, granulePosition, calculateCrc);

		/// <summary>
		/// Creates an Ogg page with non-Opus data for error testing (Ogg container but not Opus content).
		/// </summary>
		public static byte[] CreatePageWithNonOpusData (bool calculateCrc = true)
		{
			var data = new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 };
			return Ogg.CreatePage (data, 0, OggPageFlags.BeginOfStream | OggPageFlags.EndOfStream, calculateCrc: calculateCrc);
		}

		/// <summary>
		/// Creates a complete Ogg Opus file with a specific version number.
		/// </summary>
		/// <remarks>
		/// RFC 7845 requires implementations to accept versions 0-15 (treating as version 1)
		/// and reject versions 16 and above.
		/// </remarks>
		public static byte[] CreateFileWithVersion (byte version) =>
			AssembleFile (CreateOpusHeadPacket (version: version), new TagLibSharp2.Xiph.VorbisComment (TestConstants.Vendors.TagLibSharp2), 480000, true);

		/// <summary>
		/// Creates an Ogg Opus file with a specific output gain value.
		/// </summary>
		/// <param name="outputGain">Output gain in Q7.8 format (divide by 256 to get dB).</param>
		public static byte[] CreateFileWithOutputGain (short outputGain) =>
			AssembleFile (CreateOpusHeadPacket (outputGain: outputGain), new TagLibSharp2.Xiph.VorbisComment (TestConstants.Vendors.TagLibSharp2), 480000, true);

		/// <summary>
		/// Creates an Ogg Opus file with an invalid channel count for error testing.
		/// </summary>
		public static byte[] CreateFileWithInvalidChannels (byte channels) =>
			Ogg.CreatePage (CreateOpusHeadPacket (channels), 0, OggPageFlags.BeginOfStream);

		/// <summary>
		/// Creates an Ogg Opus file without the BOS flag on the first page for error testing.
		/// </summary>
		public static byte[] CreateFileWithoutBosFlag () =>
			// Create page WITHOUT BOS flag (this is invalid per RFC 3533)
			Ogg.CreatePage (CreateOpusHeadPacket (), 0, OggPageFlags.None);

		/// <summary>
		/// Creates an Ogg Opus file with a specific channel mapping family.
		/// </summary>
		/// <remarks>
		/// Per RFC 7845 §5.1.1.2:
		/// - Family 0: Only 1 or 2 channels, no mapping table
		/// - Family 1: 1-8 channels, Vorbis order, mapping table required
		/// - Family 255: Discrete channels, mapping table required
		/// </remarks>
		public static byte[] CreateFileWithChannelMapping (byte channels, byte mappingFamily)
		{
			byte[]? table = null;

			// For mapping families > 0, include the channel mapping table
			if (mappingFamily > 0) {
				// Stream count: assume 1 coupled stream per 2 channels
				var coupledStreams = (byte)(channels / 2);
				var totalStreams = (byte)(coupledStreams + (channels % 2));

				// Channel mapping table (N bytes where N = channels)
				table = [totalStreams, coupledStreams, .. Enumerable.Range (0, channels).Select (i => (byte)i)];
			}

			return AssembleFile (CreateOpusHeadPacket (channels, mappingFamily: mappingFamily, channelMappingTable: table), new TagLibSharp2.Xiph.VorbisComment (TestConstants.Vendors.TagLibSharp2), 480000, true);
		}

		/// <summary>
		/// Creates an Ogg Opus file with specific stream count and coupled count values for testing
		/// RFC 7845 §5.1.1.2 validation.
		/// </summary>
		/// <param name="channels">Number of channels.</param>
		/// <param name="mappingFamily">Channel mapping family (1 or 255).</param>
		/// <param name="streamCount">Stream count (N).</param>
		/// <param name="coupledCount">Coupled stream count (M).</param>
		/// <returns>The file data.</returns>
		public static byte[] CreateFileWithStreamCounts (byte channels, byte mappingFamily, byte streamCount, byte coupledCount)
		{
			byte[]? table = null;

			// For mapping families > 0, include the channel mapping table with specified counts
			if (mappingFamily > 0)
				table = [streamCount, coupledCount, .. Enumerable.Range (0, channels).Select (i => (byte)(i % Math.Max (1, (int)streamCount)))];

			return AssembleFile (CreateOpusHeadPacket (channels, mappingFamily: mappingFamily, channelMappingTable: table), new TagLibSharp2.Xiph.VorbisComment (TestConstants.Vendors.TagLibSharp2), 480000, true);
		}

		/// <summary>
		/// Creates an Ogg Opus file with multi-page OpusTags (tags spanning multiple pages).
		/// </summary>
		/// <remarks>
		/// This tests handling of large comment packets that span multiple Ogg pages,
		/// which is common when embedded album art is present.
		/// </remarks>
		public static byte[] CreateFileWithMultiPageOpusTags (string title, string artist, int paddingSize = 300)
		{
			using var builder = new BinaryDataBuilder ();

			// Create a VorbisComment with enough padding to span multiple pages
			// A typical page holds ~250 segments × ~255 bytes = ~64KB
			// We'll create a comment that's larger than that
			var comment = new TagLibSharp2.Xiph.VorbisComment (TestConstants.Vendors.TagLibSharp2);
			if (!string.IsNullOrEmpty (title))
				comment.Title = title;
			if (!string.IsNullOrEmpty (artist))
				comment.Artist = artist;

			// Add large padding comment to force multi-page
			var padding = new string ('X', paddingSize);
			comment.SetValue ("PADDING", padding);

			// Page 1: BOS with OpusHead
			builder.Add (Ogg.CreatePage (CreateOpusHeadPacket (), 0, OggPageFlags.BeginOfStream));

			// Pages 2+: OpusTags, split across pages with continuation flags
			var pageSequence = 1u;
			builder.Add (Ogg.CreatePacketPages (CreateOpusTagsPacket (comment), OggPageFlags.None, ref pageSequence));

			// Final page: EOS with audio data
			builder.Add (Ogg.CreatePage (new byte[10], pageSequence, OggPageFlags.EndOfStream, granulePosition: 480000));

			return builder.ToArray ();
		}

		// OpusHead on a BOS page, OpusTags, then an EOS page of 10 audio bytes that carries the granule position.
		static byte[] AssembleFile (byte[] opusHeadPacket, TagLibSharp2.Xiph.VorbisComment comment, ulong granulePosition, bool calculateCrc)
		{
			using var builder = new BinaryDataBuilder ();

			builder.Add (Ogg.CreatePage (opusHeadPacket, 0, OggPageFlags.BeginOfStream, calculateCrc: calculateCrc));
			builder.Add (Ogg.CreatePage (CreateOpusTagsPacket (comment), 1, OggPageFlags.None, calculateCrc: calculateCrc));
			var audio = DecodingTo (granulePosition);
			builder.Add (Ogg.CreatePage (audio, 2, OggPageFlags.EndOfStream, calculateCrc: calculateCrc, granulePosition: granulePosition, segmentTable: [.. Enumerable.Repeat ((byte)2, audio.Length / 2)]));

			return builder.ToArray ();
		}

		/// <summary>
		/// The packets of an encoder's one audio page whose granule is <paramref name="samples"/>, laced back to back:
		/// code 3 packets of up to 48 CELT 2.5 ms frames (TOC 0x83: configuration 16, 120 samples a frame; the frame
		/// count in the next byte; RFC 6716 §3.1, §3.2.5), so they decode to <paramref name="samples"/> rounded up to
		/// 120, and a reader that counts the page's samples (RFC 7845 §4.5) finds the stream starting at 0. The frames
		/// are empty: no reader here decodes them. Each packet is 2 bytes, one lacing value.
		/// </summary>
		public static byte[] DecodingTo (ulong samples)
		{
			var frames = (samples + 119) / 120;
			var packets = new List<byte[]> ();
			for (; frames > 0; frames -= Math.Min (frames, 48))
				packets.Add ([0x83, (byte)Math.Min (frames, 48)]);
			return [.. packets.SelectMany (packet => packet)];
		}

		/// <summary>
		/// One-frame CELT packets (TOC 0xF8: configuration 31, 20 ms fullband, frame count code 0, so 960 samples
		/// each; RFC 6716 §3.1) holding <paramref name="totalBytes"/> between them and decoding to at least
		/// <paramref name="samples"/>: the packets of an audio page whose granule an encoder wrote. A count above
		/// <paramref name="samples"/> is end trimming, which RFC 7845 §4.4 allows only on an end-of-stream page and
		/// limits to the last packet's samples.
		/// </summary>
		public static byte[][] AudioPackets (int totalBytes, ulong samples)
		{
			var count = Math.Max (1, (int)((samples + 959) / 960));
			var size = Math.Max (1, totalBytes / count);
			var packets = new byte[count][];
			for (var i = 0; i < count; i++) {
				packets[i] = new byte[i == count - 1 ? Math.Max (1, totalBytes - (size * (count - 1))) : size];
				packets[i][0] = 0xF8;
			}

			return packets;
		}

		/// <summary>
		/// One Ogg packet of an Opus stream of <paramref name="streams"/> streams, each a 20 ms CELT frame of
		/// <paramref name="frameBytes"/> bytes (TOC 0xF8: configuration 31, mono, one frame; 960 samples; RFC 6716 §3.1).
		/// RFC 7845 §3: "The first (N - 1) Opus packets, if any, are packed one after another into the Ogg packet, using
		/// the self-delimiting framing from Appendix B of [RFC6716]. The remaining Opus packet is packed at the end of the
		/// Ogg packet using the regular, undelimited framing". Appendix B puts a one-frame packet's length after its TOC
		/// byte, in one byte when it is under 252 (§3.2.1). A mono packet is one an uncoupled stream holds; a coupled
		/// stream's decoder plays it on both of its channels (§3.1 lets any packet be mono or stereo).
		/// </summary>
		/// <param name="streams">The stream count N of the identification header, a byte that is not 0 (RFC 7845 §5.1.1): 1 to 255.</param>
		/// <param name="frameBytes">The bytes of each stream's frame, 1 to 251.</param>
		public static byte[] MultistreamPacket (int streams, int frameBytes)
		{
			if (streams is < 1 or > 255)
				throw new ArgumentOutOfRangeException (nameof (streams), "The stream count is one byte and is not 0.");
			if (frameBytes is < 1 or > 251)
				throw new ArgumentOutOfRangeException (nameof (frameBytes), "A length of 252 or more takes two bytes, which this builder does not write.");
			// Each byte is the one before plus 31, so no two neighbours are equal.
			var frame = Enumerable.Range (1, frameBytes).Select (i => (byte)(31 * i)).ToArray ();
			return [.. Enumerable.Repeat<byte[]> ([0xF8, (byte)frameBytes, .. frame], streams - 1).SelectMany (packet => packet), 0xF8, .. frame];
		}

		/// <summary>
		/// Two Opus links, each one audio page of <c>packets</c> one-frame CELT packets: TOC 0xF8 is configuration 31
		/// (20 ms fullband) with frame count code 0, so each packet decodes to 960 samples (RFC 6716 §3.1). Each link's
		/// audio page carries the granule given, which RFC 7845 §4.5 compares with the samples it completes.
		/// </summary>
		public static byte[] TwoLinkChain (ushort preSkip, int link1Packets, ulong link1Granule, int link2Packets, ulong link2Granule)
		{
			var link1 = Link (0x1001, preSkip, link1Packets, link1Granule, "One");
			var link2 = Link (0x1002, preSkip, link2Packets, link2Granule, "Two");
			return [.. link1, .. link2];
		}

		/// <summary>
		/// Two links of <paramref name="pagesPerLink"/> audio pages, each one packet of <paramref name="packetBytes"/>
		/// that decodes to 960 samples (TOC 0xF8: one 20 ms CELT frame, RFC 6716 §3.1), as each page's granule says.
		/// With <paramref name="sameSerial"/> the second link is the first again, as <c>cat a.opus a.opus</c> writes it.
		/// </summary>
		public static byte[] TwoLinkPaged (int pagesPerLink, int packetBytes, bool sameSerial = false) =>
			LinksPaged (2, pagesPerLink, packetBytes, sameSerial);

		/// <summary>
		/// <paramref name="links"/> links built as <see cref="TwoLinkPaged"/> builds two. With <paramref name="sameSerial"/>
		/// every link is the first again, as <c>cat a.opus a.opus a.opus</c> writes it. With <paramref name="fill"/> each
		/// packet's bytes after its TOC byte repeat that text, such as the capture pattern inside packet data.
		/// </summary>
		public static byte[] LinksPaged (int links, int pagesPerLink, int packetBytes, bool sameSerial = false, string? fill = null)
		{
			var packet = new byte[packetBytes];
			if (fill is not null) {
				var text = System.Text.Encoding.ASCII.GetBytes (fill);
				for (var i = 1; i < packetBytes; i++)
					packet[i] = text[(i - 1) % text.Length];
			}
			packet[0] = 0xF8;
			var bytes = new List<byte> ();
			for (var i = 0; i < links; i++)
				bytes.AddRange (Paged (sameSerial ? 0x2001u : 0x2001u + (uint)i, pagesPerLink, packet));
			return [.. bytes];
		}

		static byte[] Link (uint serial, ushort preSkip, int packets, ulong granule, string title)
		{
			var head = CreateOpusHeadPacket (channels: 2, preSkip: preSkip);
			var tags = CreateOpusTagsPacket (new TagLibSharp2.Xiph.VorbisComment { Title = title });
			var audio = new byte[packets][];
			for (var i = 0; i < packets; i++)
				audio[i] = [0xF8, 0x00, 0x00];
			return [
				.. Ogg.CreatePage (head, 0, OggPageFlags.BeginOfStream, serial),
				.. Ogg.CreatePage (tags, 1, OggPageFlags.None, serial),
				.. Ogg.CreatePageOfPackets (audio, 2, OggPageFlags.EndOfStream, serial, granule),
			];
		}

		static byte[] Paged (uint serial, int audioPages, byte[] packet)
		{
			var head = CreateOpusHeadPacket (channels: 2, preSkip: 0);
			var tags = CreateOpusTagsPacket (new TagLibSharp2.Xiph.VorbisComment { Title = "Link" });
			var bytes = new List<byte> ();
			bytes.AddRange (Ogg.CreatePage (head, 0, OggPageFlags.BeginOfStream, serial));
			bytes.AddRange (Ogg.CreatePage (tags, 1, OggPageFlags.None, serial));
			for (var i = 0; i < audioPages; i++) {
				var flags = i == audioPages - 1 ? OggPageFlags.EndOfStream : OggPageFlags.None;
				bytes.AddRange (Ogg.CreatePage (packet, (uint)(i + 2), flags, serial, granulePosition: (ulong)(i + 1) * 960));
			}

			return [.. bytes];
		}
	}

	/// <summary>
	/// Builders for Vorbis Comment test data.
	/// </summary>
	public static class VorbisComment
	{

		/// <summary>
		/// Creates a Vorbis Comment with the given fields.
		/// </summary>
		public static byte[] CreateWithFields (string vendor, params (string key, string value)[] fields)
		{
			var vendorBytes = Encoding.UTF8.GetBytes (vendor);
			using var builder = new BinaryDataBuilder ();

			// Vendor length + string
			builder.AddUInt32LE ((uint)vendorBytes.Length);
			builder.Add (vendorBytes);

			// Field count
			builder.AddUInt32LE ((uint)fields.Length);

			// Fields
			foreach (var (key, value) in fields) {
				var field = $"{key}={value}";
				var fieldBytes = Encoding.UTF8.GetBytes (field);
				builder.AddUInt32LE ((uint)fieldBytes.Length);
				builder.Add (fieldBytes);
			}

			return builder.ToArray ();
		}

		/// <summary>
		/// Creates raw Vorbis Comment content (vendor + fields) for embedding in FLAC metadata blocks.
		/// </summary>
		public static byte[] CreateCommentsContent (string? title = null, string? artist = null, string? album = null)
		{
			var fields = new List<(string, string)> ();
			if (!string.IsNullOrEmpty (title))
				fields.Add (("TITLE", title!));
			if (!string.IsNullOrEmpty (artist))
				fields.Add (("ARTIST", artist!));
			if (!string.IsNullOrEmpty (album))
				fields.Add (("ALBUM", album!));

			return CreateWithFields ("TagLibSharp2", [.. fields]);
		}
	}

	/// <summary>
	/// Builders for Ogg FLAC file test data.
	/// </summary>
	/// <remarks>
	/// Ogg FLAC wraps native FLAC in an Ogg container.
	/// First packet contains 0x7F + "FLAC" + mapping version + header count + STREAMINFO.
	/// Metadata stored in VorbisComment within second packet.
	/// Spec: xiph.org/flac/ogg_mapping.html
	/// </remarks>
	public static class OggFlac
	{
		/// <summary>
		/// Creates a minimal valid Ogg FLAC file.
		/// </summary>
		public static byte[] CreateMinimal (
			int sampleRate = TestConstants.AudioProperties.SampleRate44100,
			int channels = TestConstants.AudioProperties.ChannelsStereo,
			int bitsPerSample = TestConstants.AudioProperties.BitsPerSample16)
		{
			using var builder = new BinaryDataBuilder ();
			var serialNumber = 1u;

			// First page: Ogg FLAC identification header
			var idPacket = CreateIdentificationPacket (sampleRate, channels, bitsPerSample, (ulong)sampleRate);
			var page1 = Ogg.CreatePage (idPacket, 0, OggPageFlags.BeginOfStream, serialNumber);
			builder.Add (page1);

			// Second page: VorbisComment
			var commentPacket = CreateCommentPacket ();
			var page2 = Ogg.CreatePage (commentPacket, 1, OggPageFlags.EndOfStream, serialNumber);
			builder.Add (page2);

			return builder.ToArray ();
		}

		/// <summary>
		/// Creates an Ogg FLAC file with VorbisComment metadata.
		/// </summary>
		public static byte[] CreateWithMetadata (
			string? title = null,
			string? artist = null,
			string? album = null,
			int sampleRate = TestConstants.AudioProperties.SampleRate44100)
		{
			using var builder = new BinaryDataBuilder ();
			var serialNumber = 1u;

			// First page: Ogg FLAC identification header
			var idPacket = CreateIdentificationPacket (sampleRate, 2, 16, (ulong)sampleRate);
			var page1 = Ogg.CreatePage (idPacket, 0, OggPageFlags.BeginOfStream, serialNumber);
			builder.Add (page1);

			// Second page: VorbisComment with metadata
			var commentPacket = CreateCommentPacket (title, artist, album);
			var page2 = Ogg.CreatePage (commentPacket, 1, OggPageFlags.EndOfStream, serialNumber);
			builder.Add (page2);

			return builder.ToArray ();
		}

		/// <summary>
		/// Creates the Ogg FLAC first packet (Ogg FLAC mapping): 0x7F, "FLAC", mapping version 1.0, the number of header
		/// packets that follow (16-bit big-endian), "fLaC", and the STREAMINFO block.
		/// </summary>
		/// <param name="sampleRate">Sample rate in Hz.</param>
		/// <param name="channels">Number of channels.</param>
		/// <param name="bitsPerSample">Bits per sample.</param>
		/// <param name="totalSamples">Total samples; 0 means unknown.</param>
		/// <param name="headerPacketCount">The header packet count the packet declares.</param>
		/// <param name="lastMetadataBlock">True to set the last-block flag on the STREAMINFO block.</param>
		public static byte[] CreateIdentificationPacket (
			int sampleRate,
			int channels,
			int bitsPerSample,
			ulong totalSamples,
			ushort headerPacketCount = 1,
			bool lastMetadataBlock = false)
		{
			using var builder = new BinaryDataBuilder ();

			// Packet type (0x7F for FLAC)
			builder.Add ((byte)0x7F);

			// "FLAC" signature
			builder.AddStringLatin1 ("FLAC");

			// Ogg FLAC mapping version (1.0)
			builder.Add ((byte)1);
			builder.Add ((byte)0);

			// Number of header packets (non-audio, excluding this one)
			builder.AddUInt16BE (headerPacketCount);

			// Native FLAC signature "fLaC", then STREAMINFO
			builder.Add (TestConstants.Magic.Flac);
			builder.Add (Flac.CreateMetadataBlock (TestConstants.Flac.BlockTypeStreamInfo, Flac.CreateStreamInfoBody (sampleRate, channels, bitsPerSample, totalSamples), lastMetadataBlock));

			return builder.ToArray ();
		}

		/// <summary>
		/// Creates the Ogg FLAC comment packet: a VORBIS_COMMENT metadata block flagged last, holding the vendor and the given fields.
		/// </summary>
		public static byte[] CreateCommentPacket (string? title = null, string? artist = null, string? album = null) =>
			Flac.CreateMetadataBlock (TestConstants.Flac.BlockTypeVorbisComment, VorbisComment.CreateCommentsContent (title, artist, album), last: true);
	}
}
