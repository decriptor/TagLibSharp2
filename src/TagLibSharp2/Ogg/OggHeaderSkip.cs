// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Core;
using TagLibSharp2.Xiph;

namespace TagLibSharp2.Ogg;

/// <summary>
/// Header pages with picture payloads removed, laced again so the existing page parser can read them.
/// </summary>
/// <remarks>
/// The pages are walked with the loop of <see cref="ReadHeaders(Stream, OggHeaderKind)"/> (the same header read, stop
/// rule and packet count), so the same pages are taken. Their packets are rebuilt: a comment packet goes through
/// <see cref="VorbisCommentFilter"/>, an Ogg FLAC PICTURE block becomes an empty packet, and every other packet is
/// copied. When the pages cannot be rebuilt faithfully (see <see cref="ReadHeadersSkipping"/>), they are read as they
/// are and the caller drops the pictures.
/// </remarks>
internal static partial class OggWindow
{
	/// <summary>
	/// The rebuilt header pages, or <paramref name="fullRead"/> true when the pages must be read as they are: the
	/// first page is not a beginning of stream, an Ogg FLAC page's continuation flag does not match the open packet,
	/// a packet is past the packet scan's size limit, the pages, read or rebuilt, are past its page limit, the last
	/// page leaves a packet open, no packet is complete, a dropped comment value was not a picture, or the header page
	/// loop would stop within the rebuilt pages. The packet scan
	/// (<see cref="OggPageHelper.ExtractHeaderPackets"/>) stops or fails on the first four before their packets matter,
	/// and a packet left open at the end of the pages is cut there by the packet scan, which a rebuilt packet cannot
	/// be.
	/// </summary>
	static byte[] ReadHeadersSkipping (Stream stream, OggHeaderKind kind, out bool fullRead, out long headerEnd)
	{
		headerEnd = 0;
		if (stream.Position != 0)
			stream.Position = 0;

		var packets = new List<byte[]> ();
		uint serial = 0;
		var complete = 0;
		var open = false;
		var first = true;
		var pages = 0;
		var flac = kind == OggHeaderKind.Flac;
		var maxPages = flac ? OggPageHelper.MaxFlacHeaderPages : OggPageHelper.MaxHeaderPages;
		var maxPacket = flac ? OggFlacFile.MaxFlacMetadataPacketSize : OggPageHelper.MaxPacketSize;
		fullRead = false;
		using var assembler = new PacketAssembler (flac);
		while (stream.Position < stream.Length) {
			var pageAt = stream.Position;
			if (!TryReadHeader (stream, out var header))
				break;

			// The next link of a chained file ends the first link's header pages, as the packet scan ends them (#298).
			var bodyAt = stream.Position;
			var flacHeaders = flac && packets.Count > 0 ? OggPageHelper.OggFlacHeaderPackets (packets[0]) : 0;
			if ((!first && header.BeginsStream) || ShouldStop (stream, header, kind, complete, open, flacHeaders)) {
				stream.Position = pageAt;
				break;
			}

			// A page whose body is cut short is not taken by a full read (ReadAtMost then a length check).
			if (header.BodySize > stream.Length - bodyAt)
				break;

			if (first) {
				if (header.Prefix.Length < 18 || (header.Prefix[5] & (byte)OggPageFlags.BeginOfStream) == 0) {
					fullRead = true;
					return [];
				}

				serial = BinaryPrimitives.ReadUInt32LittleEndian (header.Prefix.AsSpan (14));
			}

			first = false;

			// The Ogg FLAC packet scan (stopAtFlacAudio) stops at a continuation flag that does not match the open
			// packet, or a continued page with no lacing; the rebuilt pages could not show either.
			var continued = (header.Prefix[5] & (byte)OggPageFlags.Continuation) != 0;
			if (flac && (continued != assembler.IsOpen || (continued && header.Lacing.Length == 0))) {
				fullRead = true;
				return [];
			}

			if (++pages > maxPages) {
				fullRead = true;
				return [];
			}

			stream.Position = bodyAt;
			for (var i = 0; i < header.Lacing.Length; i++)
				assembler.Take (stream, header.Lacing[i], ends: header.Lacing[i] < 255, packets);
			headerEnd = bodyAt + header.BodySize;

			CountPackets (header, ref complete, ref open);
		}

		// The rebuilt pages are read by the same scan, so they must stay within its page limit too.
		if (PagesFor (packets) > maxPages) {
			fullRead = true;
			return [];
		}

		fullRead = packets.Count == 0 || assembler.Lost || assembler.LargestPacket > maxPacket || assembler.IsOpen;
		if (fullRead)
			return [];

		// The rebuilt pages go to the packet scan, which reads the same packets from them as from the original
		// pages. Only the Ogg FLAC continuation rule depends on where pages begin, and it forces a full read above.
		return Lace (packets, serial);
	}

	// The lacing values a packet takes: one per 255 bytes and the one below 255 that ends it (RFC 3533 §6).
	static long SegmentsFor (int length) => (length / 255) + 1;

	// The pages Lace writes: the first packet alone, then runs of whole packets of up to 255 lacing values to a page,
	// and a packet longer than a page on pages of its own.
	static long PagesFor (List<byte[]> packets)
	{
		if (packets.Count == 0)
			return 0;
		long pages = 1;
		long run = 0;
		for (var i = 1; i < packets.Count; i++) {
			var segments = SegmentsFor (packets[i].Length);
			if (segments > OggPageHelper.MaxSegmentsPerPage) {
				pages += (run > 0 ? 1 : 0) + ((segments + OggPageHelper.MaxSegmentsPerPage - 1) / OggPageHelper.MaxSegmentsPerPage);
				run = 0;
			} else if (run + segments > OggPageHelper.MaxSegmentsPerPage) {
				pages++;
				run = segments;
			} else {
				run += segments;
			}
		}

		return pages + (run > 0 ? 1 : 0);
	}

	// The packets on fresh pages, copied once into a buffer of the exact length. The identification packet is alone on
	// the beginning-of-stream page (Vorbis I §4.3.2, RFC 7845 §3, RFC 9639 §10.1); the rest share pages, so many short
	// packets take no more pages than the original did.
	static byte[] Lace (List<byte[]> packets, uint serial)
	{
		var pages = new List<byte[]> ();
		uint sequence = 0;
		var run = new List<byte[]> ();
		long runSegments = 0;

		void Flush ()
		{
			if (run.Count == 0)
				return;
			pages.Add (OggPageHelper.BuildOggPage ([.. run], OggPageFlags.None, 0, serial, sequence++));
			run.Clear ();
			runSegments = 0;
		}

		for (var i = 0; i < packets.Count; i++) {
			var segments = SegmentsFor (packets[i].Length);
			if (i == 0 || segments > OggPageHelper.MaxSegmentsPerPage) {
				Flush ();
				var flags = i == 0 ? OggPageFlags.BeginOfStream : OggPageFlags.None;
				var (built, next) = OggPageHelper.BuildMultiPagePacket (packets[i], flags, 0, serial, sequence);
				sequence = next;
				pages.AddRange (built);
				continue;
			}

			if (runSegments + segments > OggPageHelper.MaxSegmentsPerPage)
				Flush ();
			run.Add (packets[i]);
			runSegments += segments;
		}

		Flush ();
		var total = 0L;
		foreach (var page in pages)
			total += page.Length;
		var laced = new byte[total];
		var offset = 0;
		foreach (var page in pages) {
			page.CopyTo (laced, offset);
			offset += page.Length;
		}

		return laced;
	}

	/// <summary>Rebuilds one packet at a time from its lacing segments.</summary>
	sealed class PacketAssembler : IDisposable
	{
		// Long enough for the longest packet signature: "OpusTags" and a FLAC block header.
		const int SignatureBytes = 8;
		const int FlacBlockHeaderSize = 4;

		readonly bool _flac;
		readonly MemoryStream _head = new ();
		readonly MemoryStream _raw = new ();
		VorbisCommentFilter? _comment;
		Kind _kind = Kind.Undecided;
		int _index;
		long _flacBlockLeft;
		long _packetBytes;
		byte[] _flacHeader = [];

		enum Kind
		{
			Undecided,
			Raw,
			Comment,
			FlacComment,
			FlacPicture
		}

		public PacketAssembler (bool flac) => _flac = flac;

		/// <summary>Gets a value indicating whether a dropped comment value was not a picture after all.</summary>
		public bool Lost { get; private set; }

		/// <summary>Gets the size of the largest packet as it was in the file, the open one included.</summary>
		public long LargestPacket { get; private set; }

		/// <summary>Gets a value indicating whether the last packet has no terminating lacing value.</summary>
		public bool IsOpen => _packetBytes > 0;

		public void Take (Stream stream, int size, bool ends, List<byte[]> done)
		{
			_packetBytes += size;
			LargestPacket = Math.Max (LargestPacket, _packetBytes);
			var buffer = System.Buffers.ArrayPool<byte>.Shared.Rent (Math.Max (size, 1));
			try {
				if (_kind == Kind.FlacPicture) {
					PictureSkip.Discard (stream, size);
					_flacBlockLeft -= size;
				} else {
					var read = StreamBytes.Read (stream, buffer, 0, size);
					Feed (buffer.AsSpan (0, read));
				}
			} finally {
				System.Buffers.ArrayPool<byte>.Shared.Return (buffer);
			}

			if (ends)
				Finish (done);
		}

		void Feed (ReadOnlySpan<byte> bytes)
		{
			if (_kind == Kind.Undecided) {
				var take = (int)Math.Min (bytes.Length, SignatureBytes - _head.Length);
				StreamBytes.Write (_head, bytes.Slice (0, take));
				bytes = bytes.Slice (take);
				if (_head.Length < SignatureBytes)
					return;
				Classify ();
			}

			switch (_kind) {
				case Kind.Comment:
					_comment!.Push (bytes);
					break;
				case Kind.FlacComment:
					FeedFlacComment (bytes);
					break;
				case Kind.FlacPicture:
					_flacBlockLeft -= bytes.Length;
					break;
				default:
					StreamBytes.Write (_raw, bytes);
					break;
			}
		}

		// Decides what the packet is from its first bytes, then hands those bytes on.
		void Classify ()
		{
			var head = _head.ToArray ();
			_head.SetLength (0);
			if (IsOpusTags (head) || IsVorbisComment (head)) {
				var ident = IsOpusTags (head) ? 8 : 7;
				_comment = new VorbisCommentFilter (head.AsSpan (0, ident));
				_kind = Kind.Comment;
				_comment.Push (head.AsSpan (ident));
				return;
			}

			if (_flac && _index > 0 && head.Length >= FlacBlockHeaderSize && (head[0] & 0x7F) is 4 or 6) {
				_flacHeader = head.AsSpan (0, FlacBlockHeaderSize).ToArray ();
				_flacBlockLeft = (head[1] << 16) | (head[2] << 8) | head[3];
				if ((head[0] & 0x7F) == 6) {
					_kind = Kind.FlacPicture;
					_flacBlockLeft -= head.Length - FlacBlockHeaderSize;
					return;
				}

				_comment = new VorbisCommentFilter ();
				_kind = Kind.FlacComment;
				FeedFlacComment (head.AsSpan (FlacBlockHeaderSize));
				return;
			}

			_kind = Kind.Raw;
			_raw.Write (head, 0, head.Length);
		}

		// The block's comment goes through the filter; bytes after the block's declared length are not read by
		// ClosePacket, and are copied as they are.
		void FeedFlacComment (ReadOnlySpan<byte> bytes)
		{
			var take = (int)Math.Min (bytes.Length, _flacBlockLeft);
			_comment!.Push (bytes.Slice (0, take));
			_flacBlockLeft -= take;
			StreamBytes.Write (_raw, bytes.Slice (take));
		}

		void Finish (List<byte[]> done)
		{
			if (_kind == Kind.Undecided && _head.Length > 0) {
				// A packet shorter than a signature is copied as it is.
				StreamBytes.Write (_raw, _head.GetBuffer ().AsSpan (0, (int)_head.Length));
				_head.SetLength (0);
			}

			done.Add (_kind switch {
				Kind.Comment => _comment!.Finish (),
				Kind.FlacComment => FlacComment (),
				// A whole PICTURE block becomes an empty packet, which ClosePacket skips. A cut one keeps its
				// declared length with no body, so ClosePacket fails it as it fails the original.
				Kind.FlacPicture => _flacBlockLeft > 0 ? _flacHeader : [],
				_ => _raw.ToArray ()
			});
			Lost |= _comment?.Lost == true;
			Reset ();
		}

		byte[] FlacComment ()
		{
			var body = _comment!.Finish ();
			var header = (byte[])_flacHeader.Clone ();
			// A block cut short by its packet keeps its declared length, so ClosePacket fails it the same way.
			var length = _flacBlockLeft > 0 ? (header[1] << 16) | (header[2] << 8) | header[3] : body.Length;
			header[1] = (byte)((length >> 16) & 0xFF);
			header[2] = (byte)((length >> 8) & 0xFF);
			header[3] = (byte)(length & 0xFF);
			return Concat (header, body, _raw.ToArray ());
		}

		void Reset ()
		{
			_comment?.Dispose ();
			_comment = null;
			_raw.SetLength (0);
			_head.SetLength (0);
			_kind = Kind.Undecided;
			_flacBlockLeft = 0;
			_packetBytes = 0;
			_index++;
		}

		static byte[] Concat (byte[] a, byte[] b, byte[] c)
		{
			var result = new byte[a.Length + b.Length + c.Length];
			a.CopyTo (result, 0);
			b.CopyTo (result, a.Length);
			c.CopyTo (result, a.Length + b.Length);
			return result;
		}

		static bool IsOpusTags (byte[] data) => data.AsSpan ().StartsWith ("OpusTags"u8);

		static bool IsVorbisComment (byte[] data) => data.AsSpan ().StartsWith ("\u0003vorbis"u8);

		public void Dispose ()
		{
			_comment?.Dispose ();
			_head.Dispose ();
			_raw.Dispose ();
		}
	}
}
