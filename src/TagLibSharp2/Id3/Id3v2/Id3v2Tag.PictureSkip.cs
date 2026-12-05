// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers;
using TagLibSharp2.Core;

namespace TagLibSharp2.Id3.Id3v2;

/// <summary>An ID3v2 tag copied without its picture frames.</summary>
internal readonly struct StrippedId3v2Tag
{
	public StrippedId3v2Tag (byte[] bytes, int consumed, bool droppedPictures = false)
	{
		Bytes = bytes;
		Consumed = consumed;
		DroppedPictures = droppedPictures;
	}

	/// <summary>Gets the copy: a tag with the same frames except APIC, which <see cref="Id3v2Tag.Read(ReadOnlySpan{byte})"/> reads.</summary>
	public byte[] Bytes { get; }

	/// <summary>Gets how many bytes of the original a full read reports as consumed (<see cref="TagReadResult{T}.BytesConsumed"/>).</summary>
	public int Consumed { get; }

	/// <summary>Gets whether the copy left out a picture frame, so a full read of the original reads a picture.</summary>
	public bool DroppedPictures { get; }
}

public sealed partial class Id3v2Tag
{
	/// <summary>
	/// Reads the ID3v2 tag at the stream position without its pictures. <paramref name="limit"/> ends the bytes a full
	/// read would be given (a chunk end, or the end of the tag region), so both reads see the same tag.
	/// </summary>
	/// <returns>The tag with <see cref="Pictures"/> empty, and the bytes a full read consumes.</returns>
	internal static TagReadResult<Id3v2Tag> ReadWithoutPictures (Stream stream, long limit = long.MaxValue) =>
		ReadWithoutPictures (stream, limit, out _);

	/// <inheritdoc cref="ReadWithoutPictures(Stream, long)"/>
	/// <param name="stream">A stream positioned at the tag header.</param>
	/// <param name="limit">The end of the bytes a full read would be given.</param>
	/// <param name="droppedPictures">Whether the copy left out a picture frame, so a full read reads a picture.</param>
	internal static TagReadResult<Id3v2Tag> ReadWithoutPictures (Stream stream, long limit, out bool droppedPictures)
	{
		droppedPictures = false;
		var start = stream.Position;
		var headerBytes = StreamBytes.ReadAtMost (stream, Id3v2Header.HeaderSize);
		stream.Position = start;
		if (!Id3v2Header.Read (headerBytes).IsSuccess)
			return Read (headerBytes);

		var stripped = CopyWithoutPictures (stream, limit);
		droppedPictures = stripped.DroppedPictures;
		var parsed = Read (stripped.Bytes);
		if (!parsed.IsSuccess || parsed.Tag is null)
			return parsed;
		parsed.Tag._pictures.Clear ();
		return TagReadResult<Id3v2Tag>.Success (parsed.Tag, stripped.Consumed, parsed.HasDuplicateTag);
	}

	/// <summary>
	/// Copies the ID3v2 tag at the stream position, leaving out every frame <see cref="Id3v2Tag.Read(ReadOnlySpan{byte})"/>
	/// would read as a picture. The frames are walked with the rules of that read (<see cref="ExtendedHeaderLength"/>,
	/// <see cref="NextFrame"/>), so the copy holds exactly the frames it would parse. A picture payload is seeked
	/// past, not read, unless the tag is unsynchronised as a whole (v2.2, v2.3), which has to be decoded.
	/// </summary>
	/// <param name="stream">A stream positioned at the tag header. It is left at the end of the tag. Bytes that do not
	/// start with a tag header are not a tag to a full read either, and are copied as they are.</param>
	/// <param name="limit">The end of the bytes a full read would be given.</param>
	internal static StrippedId3v2Tag CopyWithoutPictures (Stream stream, long limit = long.MaxValue)
	{
		var start = stream.Position;
		var end = Math.Min (limit, stream.Length);
		var available = (int)Math.Min (int.MaxValue, Math.Max (0, end - start));
		var headerBytes = StreamBytes.ReadAtMost (stream, Math.Min (Id3v2Header.HeaderSize, available));
		var headerResult = Id3v2Header.Read (headerBytes);
		if (!headerResult.IsSuccess) {
			// Not a tag: a full read parses nothing and keeps the bytes as they are, so the copy is those bytes.
			stream.Position = start;
			var raw = StreamBytes.ReadAtMost (stream, available);
			return new StrippedId3v2Tag (raw, raw.Length);
		}

		var header = headerResult.Header;
		var stored = (int)Math.Min (header.TagSize, (uint)(available - Id3v2Header.HeaderSize));
		var bodyStart = start + Id3v2Header.HeaderSize;
		var unsync = header.IsUnsynchronized && header.MajorVersion < 4;
		var reader = new BodyReader (stream, bodyStart, stored, unsync);
		var remaining = reader.DecodedLength;
		var headerSize = FrameHeaderLength (header.MajorVersion);
		using var kept = new MemoryStream ();
		kept.Write (headerBytes, 0, headerBytes.Length);

		var consumed = 0;
		var dropped = false;
		Span<byte> head = stackalloc byte[FrameHeaderSizeV23];
		if (header.HasExtendedHeader && remaining >= 4) {
			reader.Read (head.Slice (0, 4));
			// The size field has been read; the walk goes back to the body start and skips exactly what Read skips,
			// which is under 4 bytes when the size says so (v2.4 counts the field itself; a v2.3 size wraps).
			var ext = ExtendedHeaderLength (header, head, remaining);
			reader.Rewind ();
			reader.Skip (ext);
			remaining -= ext;
			consumed += ext;
		}

		var stopAt = reader.StoredPosition;
		while (true) {
			stopAt = reader.StoredPosition;
			var frameHead = head.Slice (0, remaining >= headerSize ? headerSize : 0);
			reader.Read (frameHead);
			var step = NextFrame (frameHead, remaining, header.MajorVersion);
			if (step.Kind == FrameStepKind.Stop)
				break;

			remaining -= headerSize + step.Size;
			consumed += headerSize + step.Size;
			if (step.Id == "APIC") {
				reader.Skip (step.Size);
				dropped = true;
				continue;
			}

			kept.Write (head.Slice (0, headerSize).ToArray (), 0, headerSize);
			reader.CopyTo (kept, step.Size);
		}

		// A footer counts only when its "3DI" is there, within the bytes a full read would be given (#202).
		var totalSize = start + header.FooterOffset <= end ? header.TotalSizeIn (stream, start) : header.FooterOffset;
		stream.Position = Math.Min (start + totalSize, end);
		return new StrippedId3v2Tag (Finish (kept, unsync), Consumed (totalSize, available, consumed, unsync ? stopAt - bodyStart : consumed), dropped);
	}

	// The BytesConsumed rule of Read: a tag that fits reports its total size; a tag cut short by the data reports
	// the bytes its frames took, counted in stored bytes.
	static int Consumed (uint totalSize, int available, int decodedConsumed, long storedConsumed)
	{
		int consumed;
		if (totalSize > (uint)available)
			consumed = decodedConsumed <= 0 ? Id3v2Header.HeaderSize : Id3v2Header.HeaderSize + (int)storedConsumed;
		else
			consumed = (int)totalSize;
		return consumed < Id3v2Header.HeaderSize ? Math.Min (Id3v2Header.HeaderSize, available) : consumed;
	}

	// The copy's header: the body is the kept frames, decoded when the whole tag was unsynchronised, with no
	// extended header (its bytes were dropped or were never one) and no footer.
	static byte[] Finish (MemoryStream kept, bool decoded)
	{
		var tag = kept.ToArray ();
		var flags = (Id3v2HeaderFlags)tag[5] & ~(Id3v2HeaderFlags.ExtendedHeader | Id3v2HeaderFlags.Footer);
		if (decoded)
			flags &= ~Id3v2HeaderFlags.Unsynchronization;
		tag[5] = (byte)flags;
		var size = tag.Length - Id3v2Header.HeaderSize;
		tag[6] = (byte)((size >> 21) & 0x7F);
		tag[7] = (byte)((size >> 14) & 0x7F);
		tag[8] = (byte)((size >> 7) & 0x7F);
		tag[9] = (byte)(size & 0x7F);
		return tag;
	}

	/// <summary>
	/// The tag body as <see cref="Id3v2Tag.Read(ReadOnlySpan{byte})"/> sees it: the stored bytes, or with whole-tag
	/// unsynchronisation removed the way <see cref="RemoveUnsynchronization"/> removes it (a 0x00 after 0xFF goes).
	/// </summary>
	sealed class BodyReader
	{
		readonly Stream _stream;
		readonly long _start;
		readonly long _end;
		readonly bool _unsync;
		int _lookahead = -1;

		public BodyReader (Stream stream, long start, int stored, bool unsync)
		{
			_stream = stream;
			_start = start;
			_end = start + stored;
			_unsync = unsync;
			stream.Position = start;
			DecodedLength = unsync ? CountDecoded (stream, start, stored) : stored;
		}

		/// <summary>Gets the length of the decoded body, which bounds every frame.</summary>
		public int DecodedLength { get; }

		/// <summary>Gets the stored offset of the next decoded byte.</summary>
		public long StoredPosition => _stream.Position - (_lookahead >= 0 ? 1 : 0);

		/// <summary>Goes back to the first byte of the body.</summary>
		public void Rewind ()
		{
			_stream.Position = _start;
			_lookahead = -1;
		}

		public int Read (Span<byte> destination)
		{
			var count = 0;
			while (count < destination.Length && Next (out var value))
				destination[count++] = value;
			return count;
		}

		public void CopyTo (Stream destination, int count)
		{
			var rented = ArrayPool<byte>.Shared.Rent (Math.Min (8192, Math.Max (count, 1)));
			try {
				var left = count;
				while (left > 0) {
					var read = Read (rented.AsSpan (0, Math.Min (rented.Length, left)));
					if (read == 0)
						break;
					destination.Write (rented, 0, read);
					left -= read;
				}
			} finally {
				ArrayPool<byte>.Shared.Return (rented);
			}
		}

		public void Skip (int count)
		{
			if (!_unsync) {
				PictureSkip.Discard (_stream, Math.Min (count, Math.Max (0, _end - _stream.Position)));
				return;
			}

			while (count > 0 && Next (out _))
				count--;
		}

		bool Next (out byte value)
		{
			if (!Raw (out value))
				return false;
			if (_unsync && value == 0xFF && Raw (out var following) && following != 0)
				_lookahead = following;
			return true;
		}

		bool Raw (out byte value)
		{
			if (_lookahead >= 0) {
				value = (byte)_lookahead;
				_lookahead = -1;
				return true;
			}

			value = 0;
			if (_stream.Position >= _end)
				return false;
			var read = _stream.ReadByte ();
			if (read < 0)
				return false;
			value = (byte)read;
			return true;
		}

		// The decoded length of an unsynchronised body, read through once in chunks and seeked back.
		static int CountDecoded (Stream stream, long start, int stored)
		{
			var rented = ArrayPool<byte>.Shared.Rent (8192);
			try {
				var decoded = 0;
				var afterFf = false;
				var left = stored;
				while (left > 0) {
					var read = stream.Read (rented, 0, Math.Min (rented.Length, left));
					if (read <= 0)
						break;
					for (var i = 0; i < read; i++) {
						if (afterFf && rented[i] == 0) {
							afterFf = false;
							continue;
						}

						decoded++;
						afterFf = rented[i] == 0xFF;
					}

					left -= read;
				}

				return decoded;
			} finally {
				ArrayPool<byte>.Shared.Return (rented);
				stream.Position = start;
			}
		}
	}
}
