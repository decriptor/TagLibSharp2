// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.IO.Compression;
using System.Text;
using TagLibSharp2.Id3.Id3v2;

namespace TagLibSharp2.Tests;

public static partial class TestBuilders
{
	/// <summary>
	/// Builders for ID3v2 tag test data.
	/// </summary>
	public static class Id3v2
	{
		/// <summary>
		/// Creates a minimal valid ID3v2 header.
		/// </summary>
		/// <param name="version">Major version (3 or 4).</param>
		/// <param name="size">Tag body size (syncsafe encoded).</param>
		/// <returns>10-byte ID3v2 header.</returns>
		public static byte[] CreateHeader (byte version, uint size) => CreateHeader (version, TestConstants.Id3v2.MinorVersion, 0, size);

		/// <summary>
		/// Creates the 10-byte ID3v2 tag header of ID3v2.4.0 structure §3.1: "ID3", the version and revision bytes,
		/// the flags byte and the syncsafe tag size (the size of the tag after the header, footer excluded).
		/// </summary>
		/// <param name="version">Major version byte, whatever its value (a test may want 5, or 2).</param>
		/// <param name="revision">Revision byte.</param>
		/// <param name="flags">Flags byte.</param>
		/// <param name="size">Tag size, written syncsafe (28 bits).</param>
		public static byte[] CreateHeader (byte version, byte revision, byte flags, uint size)
		{
			var data = new byte[TestConstants.Id3v2.HeaderSize];
			TestConstants.Magic.Id3.CopyTo (data, 0);
			data[3] = version;
			data[4] = revision;
			data[5] = flags;
			Kit.Syncsafe.Write (data.AsSpan (6), size);
			return data;
		}

		/// <summary>
		/// Creates the 10-byte ID3v2.4 footer of ID3v2.4.0 structure §3.4: the header with "3DI" for "ID3".
		/// </summary>
		/// <param name="version">Major version byte.</param>
		/// <param name="revision">Revision byte.</param>
		/// <param name="flags">Flags byte.</param>
		/// <param name="size">Tag size, written syncsafe (28 bits).</param>
		public static byte[] CreateFooter (byte version, byte revision, byte flags, uint size)
		{
			var data = CreateHeader (version, revision, flags, size);
			data[0] = (byte)'3';
			data[1] = (byte)'D';
			data[2] = (byte)'I';
			return data;
		}

		/// <summary>
		/// Creates the ID3v2.4 extended header of ID3v2.4.0 structure §3.2: its size counting itself (syncsafe), the
		/// number of flag bytes, the flag byte, then for each flag set a length byte and its data in flag order
		/// (b, tag is an update: none; c, CRC: 5 bytes; d, restrictions: 1 byte).
		/// </summary>
		/// <param name="flagBytes">The number of flag bytes the header states.</param>
		/// <param name="flags">The flag byte: 0x40 update, 0x20 CRC, 0x10 restrictions.</param>
		public static byte[] CreateExtendedHeader (byte flagBytes, byte flags)
		{
			var flagData = new List<byte> ();
			if ((flags & 0x40) != 0)
				flagData.Add (0x00);
			if ((flags & 0x20) != 0)
				flagData.AddRange ([0x05, 0x00, 0x00, 0x00, 0x00, 0x00]);
			if ((flags & 0x10) != 0)
				flagData.AddRange ([0x01, 0x00]);

			return [.. Kit.Syncsafe.Encode (6 + flagData.Count), flagBytes, flags, .. flagData];
		}

		/// <summary>
		/// Creates the 10-byte frame header of ID3v2.3.0 §3.3 and ID3v2.4.0 §4: the 4-character ID, the size
		/// (big-endian in 2.3, syncsafe in 2.4), the status flags byte and the format flags byte.
		/// </summary>
		/// <param name="frameId">4-character frame ID.</param>
		/// <param name="size">Size of the frame body after the header, as the header states it.</param>
		/// <param name="version">ID3v2 major version; 4 writes a syncsafe size, any other a big-endian size.</param>
		/// <param name="statusFlags">The first flags byte (tag and file alter preservation, read only).</param>
		/// <param name="formatFlags">The second flags byte (grouping, compression, encryption, unsynchronisation, data length indicator).</param>
		public static byte[] CreateFrameHeader (string frameId, int size, byte version, byte statusFlags = 0, byte formatFlags = 0)
		{
			var frame = new byte[TestConstants.Id3v2.FrameHeaderSize];
			Encoding.ASCII.GetBytes (frameId).CopyTo (frame, 0);
			CreateSize (size, version).CopyTo (frame, 4);
			frame[8] = statusFlags;
			frame[9] = formatFlags;
			return frame;
		}

		/// <summary>
		/// Creates a 4-byte size field as a frame header or a compressed frame states it: big-endian in
		/// ID3v2.3.0 §3.3, syncsafe (28 bits) in ID3v2.4.0 §4.
		/// </summary>
		/// <param name="size">The size.</param>
		/// <param name="version">ID3v2 major version; 4 writes a syncsafe size, any other a big-endian size.</param>
		public static byte[] CreateSize (int size, byte version) =>
			version == TestConstants.Id3v2.Version4
				? Kit.Syncsafe.Encode (size)
				: [(byte)((size >> 24) & 0xFF), (byte)((size >> 16) & 0xFF), (byte)((size >> 8) & 0xFF), (byte)(size & 0xFF)];

		/// <summary>
		/// Creates a text frame (TIT2, TPE1, etc.) with Latin-1 encoding.
		/// </summary>
		/// <param name="frameId">4-character frame ID.</param>
		/// <param name="text">Text content.</param>
		/// <param name="version">ID3v2 major version (3 or 4).</param>
		/// <returns>Complete frame bytes (header + content).</returns>
		public static byte[] CreateTextFrame (string frameId, string text, byte version)
		{
			var textBytes = Encoding.Latin1.GetBytes (text);
			var frameContent = new byte[1 + textBytes.Length];
			frameContent[0] = TestConstants.Id3v2.EncodingLatin1;
			Array.Copy (textBytes, 0, frameContent, 1, textBytes.Length);

			return CreateFrame (frameId, frameContent, version);
		}

		/// <summary>
		/// Creates a text frame (TIT2, TPE1, etc.) in <paramref name="encoding"/>: the frame header, the encoding
		/// byte, then the text (ID3v2.4.0 §4.2).
		/// </summary>
		/// <param name="frameId">4-character frame ID.</param>
		/// <param name="text">Text content.</param>
		/// <param name="version">ID3v2 major version (3 or 4).</param>
		/// <param name="encoding">Text encoding type.</param>
		/// <returns>Complete frame bytes (header + content).</returns>
		public static byte[] CreateTextFrame (string frameId, string text, byte version, TextEncodingType encoding) =>
			CreateFrame (frameId, CreateTextFrameData (encoding, text), version);

		/// <summary>
		/// Creates a raw frame with the given content.
		/// </summary>
		/// <param name="frameId">4-character frame ID.</param>
		/// <param name="content">Frame content bytes.</param>
		/// <param name="version">ID3v2 major version (3 or 4).</param>
		/// <param name="statusFlags">The first flags byte.</param>
		/// <param name="formatFlags">The second flags byte.</param>
		/// <returns>Complete frame bytes (header + content).</returns>
		public static byte[] CreateFrame (string frameId, byte[] content, byte version, byte statusFlags = 0, byte formatFlags = 0) =>
			[.. CreateFrameHeader (frameId, content.Length, version, statusFlags, formatFlags), .. content];

		/// <summary>
		/// Creates a frame whose header states a size as four raw bytes, as ID3v2.3.0 §3.3 lays the size out but
		/// with bytes the caller picks (a syncsafe size in a 2.3 tag, or a size that does not match the body).
		/// </summary>
		public static byte[] CreateFrameWithRawSize (string frameId, byte[] content, byte s0, byte s1, byte s2, byte s3)
		{
			var header = CreateFrameHeader (frameId, 0, TestConstants.Id3v2.Version3);
			header[4] = s0;
			header[5] = s1;
			header[6] = s2;
			header[7] = s3;
			return [.. header, .. content];
		}

		/// <summary>
		/// Creates a compressed frame as ID3v2.3.0 §3.3.1 (v2.3: flag 0x80, a 4-byte big-endian decompressed size
		/// before the data) and ID3v2.4.0 §4.1.2 (v2.4: flags 0x09, a syncsafe data length indicator before the data) lay it out.
		/// </summary>
		/// <param name="frameId">4-character frame ID.</param>
		/// <param name="compressedData">The zlib stream, stored as is.</param>
		/// <param name="declaredSize">The decompressed size the frame states.</param>
		/// <param name="version">ID3v2 major version; 4 for the v2.4 layout, any other for the v2.3 layout.</param>
		public static byte[] CreateCompressedFrame (string frameId, byte[] compressedData, int declaredSize, byte version) =>
			CreateFrame (frameId, CreateCompressedBody (compressedData, declaredSize, version), version, 0, version == TestConstants.Id3v2.Version4 ? (byte)0x09 : (byte)0x80);

		/// <summary>
		/// Creates the body of a compressed frame: the decompressed size the frame states (a 4-byte big-endian
		/// integer in ID3v2.3, a syncsafe data length indicator in ID3v2.4) and then the zlib stream as it is.
		/// </summary>
		public static byte[] CreateCompressedBody (byte[] compressedData, int declaredSize, byte version)
		{
			return [.. CreateSize (declaredSize, version), .. compressedData];
		}

		/// <summary>
		/// Compresses <paramref name="data"/> to a zlib stream (RFC 1950) with <see cref="ZLibStream"/>, as the
		/// compressed frames of ID3v2.3 and 2.4 store their body.
		/// </summary>
		public static byte[] Deflate (byte[] data)
		{
			using var output = new MemoryStream ();
			using (var zlib = new ZLibStream (output, CompressionLevel.Optimal))
				zlib.Write (data);
			return output.ToArray ();
		}

		/// <summary>
		/// Compresses <paramref name="data"/> to a zlib stream (RFC 1950) written out by hand: the header
		/// 0x78 0x9C, a raw deflate stream at <paramref name="level"/> and the big-endian Adler-32 of the data.
		/// </summary>
		public static byte[] CompressZlib (byte[] data, CompressionLevel level = CompressionLevel.Optimal)
		{
			using var output = new MemoryStream ();
			output.WriteByte (0x78);
			output.WriteByte (0x9C);

			using (var deflate = new DeflateStream (output, level, leaveOpen: true))
				deflate.Write (data, 0, data.Length);

			const uint modAdler = 65521;
			uint a = 1, b = 0;
			foreach (var value in data) {
				a = (a + value) % modAdler;
				b = (b + a) % modAdler;
			}

			var adler = (b << 16) | a;
			output.WriteByte ((byte)((adler >> 24) & 0xFF));
			output.WriteByte ((byte)((adler >> 16) & 0xFF));
			output.WriteByte ((byte)((adler >> 8) & 0xFF));
			output.WriteByte ((byte)(adler & 0xFF));

			return output.ToArray ();
		}

		/// <summary>
		/// Creates a tag of <paramref name="version"/>: the header of ID3v2.4.0 structure §3.1 with no flags and a
		/// syncsafe size, then <paramref name="frames"/> in order.
		/// </summary>
		public static byte[] CreateTag (byte version, params byte[][] frames)
		{
			var body = frames.SelectMany (f => f).ToArray ();
			return [.. CreateHeader (version, (uint)body.Length), .. body];
		}

		/// <summary>
		/// Creates a tag whose body is <paramref name="bodySize"/> zero bytes (padding, ID3v2.4.0 §3.3) with
		/// <paramref name="content"/> written at body offset <paramref name="at"/>.
		/// </summary>
		public static byte[] CreateTagWithBody (byte version, int bodySize, byte[] content, int at)
		{
			var tag = new byte[TestConstants.Id3v2.HeaderSize + bodySize];
			CreateHeader (version, (uint)bodySize).CopyTo (tag, 0);
			content.CopyTo (tag, TestConstants.Id3v2.HeaderSize + at);
			return tag;
		}

		/// <summary>
		/// Creates a complete ID3v2 tag with a single text frame.
		/// </summary>
		/// <param name="frameId">4-character frame ID.</param>
		/// <param name="text">Text content.</param>
		/// <param name="version">ID3v2 major version (3 or 4).</param>
		/// <returns>Complete tag bytes (header + frame).</returns>
		public static byte[] CreateTagWithTextFrame (string frameId, string text, byte version)
		{
			return CreateTag (version, CreateTextFrame (frameId, text, version));
		}

		/// <summary>
		/// Creates a URL frame (W*** except WXXX) with the given URL.
		/// </summary>
		/// <param name="frameId">4-character frame ID (e.g., WOAR, WFED).</param>
		/// <param name="url">URL content (Latin-1 encoded).</param>
		/// <param name="version">ID3v2 major version (3 or 4).</param>
		/// <returns>Complete frame bytes (header + content).</returns>
		public static byte[] CreateUrlFrame (string frameId, string url, byte version)
		{
			var urlBytes = Encoding.Latin1.GetBytes (url);
			return CreateFrame (frameId, urlBytes, version);
		}

		/// <summary>
		/// Creates a complete ID3v2 tag with a single URL frame.
		/// </summary>
		/// <param name="frameId">4-character frame ID (e.g., WOAR, WFED).</param>
		/// <param name="url">URL content.</param>
		/// <param name="version">ID3v2 major version (3 or 4).</param>
		/// <returns>Complete tag bytes (header + frame).</returns>
		public static byte[] CreateTagWithUrlFrame (string frameId, string url, byte version)
		{
			return CreateTag (version, CreateUrlFrame (frameId, url, version));
		}

		/// <summary>
		/// Creates a complete ID3v2 tag with multiple text frames.
		/// </summary>
		/// <param name="version">ID3v2 major version (3 or 4).</param>
		/// <param name="frames">Dictionary of frame ID to text value.</param>
		/// <returns>Complete tag bytes.</returns>
		public static byte[] CreateTagWithFrames (byte version, params (string frameId, string text)[] frames)
		{
			return CreateTag (version, [.. frames.Select (f => CreateTextFrame (f.frameId, f.text, version))]);
		}

		/// <summary>
		/// Creates a tag of <paramref name="version"/> holding one text frame per entry of <paramref name="frames"/>,
		/// in order, each in <paramref name="encoding"/> (ID3v2.4.0 §4.2).
		/// </summary>
		/// <param name="version">ID3v2 major version (3 or 4).</param>
		/// <param name="encoding">Text encoding type of every frame.</param>
		/// <param name="frames">The frame IDs and their text values.</param>
		/// <returns>Complete tag bytes.</returns>
		public static byte[] CreateTagWithFrames (byte version, TextEncodingType encoding, params (string frameId, string text)[] frames) =>
			CreateTag (version, [.. frames.Select (f => CreateTextFrame (f.frameId, f.text, version, encoding))]);

		/// <summary>
		/// Creates raw text frame content with specified encoding.
		/// Used for testing text frame parsing with different encodings.
		/// </summary>
		/// <param name="encoding">Text encoding type.</param>
		/// <param name="text">Text content.</param>
		/// <returns>Frame content bytes (encoding byte + encoded text).</returns>
		public static byte[] CreateTextFrameData (TextEncodingType encoding, string text) => encoding switch {
			TextEncodingType.Latin1 => [(byte)encoding, .. Encoding.Latin1.GetBytes (text)],
			TextEncodingType.Utf16WithBom => [(byte)encoding, 0xFF, 0xFE, .. Encoding.Unicode.GetBytes (text)],
			TextEncodingType.Utf16BE => [(byte)encoding, .. Encoding.BigEndianUnicode.GetBytes (text)],
			TextEncodingType.Utf8 => [(byte)encoding, .. Encoding.UTF8.GetBytes (text)],
			_ => throw new ArgumentException ($"Unsupported encoding: {encoding}", nameof (encoding))
		};

		/// <summary>
		/// Creates a minimal empty ID3v2 tag (header only, size = 0).
		/// </summary>
		public static byte[] CreateEmptyTag (byte version = 4) => CreateHeader (version, 0);

		/// <summary>
		/// Creates an ID3v2 tag with padding.
		/// </summary>
		public static byte[] CreateTagWithPadding (byte version, int paddingSize)
		{
			var header = CreateHeader (version, (uint)paddingSize);
			var result = new byte[header.Length + paddingSize];
			Array.Copy (header, result, header.Length);
			return result;
		}

		/// <summary>
		/// Creates a minimal valid ID3v2 header with flags.
		/// </summary>
		public static byte[] CreateHeaderWithFlags (byte version, uint size, byte flags)
		{
			return CreateHeader (version, TestConstants.Id3v2.MinorVersion, flags, size);
		}

		/// <summary>
		/// Creates an ID3v2.2 text frame (3-byte ID, 3-byte size).
		/// </summary>
		/// <param name="frameId">3-character frame ID (e.g., "TT2").</param>
		/// <param name="text">Text content.</param>
		/// <returns>Complete frame bytes (6-byte header + content).</returns>
		public static byte[] CreateTextFrameV22 (string frameId, string text)
		{
			var textBytes = Encoding.Latin1.GetBytes (text);
			var frameContent = new byte[1 + textBytes.Length];
			frameContent[0] = TestConstants.Id3v2.EncodingLatin1;
			Array.Copy (textBytes, 0, frameContent, 1, textBytes.Length);

			return CreateFrameV22 (frameId, frameContent);
		}

		/// <summary>
		/// Creates a raw ID3v2.2 frame (6-byte header).
		/// </summary>
		public static byte[] CreateFrameV22 (string frameId, byte[] content)
		{
			var frameSize = content.Length;
			var frame = new byte[TestConstants.Id3v2.FrameHeaderSizeV22 + frameSize];

			// Frame ID (3 bytes)
			Encoding.ASCII.GetBytes (frameId).CopyTo (frame, 0);

			// Size (3-byte big-endian)
			frame[3] = (byte)((frameSize >> 16) & 0xFF);
			frame[4] = (byte)((frameSize >> 8) & 0xFF);
			frame[5] = (byte)(frameSize & 0xFF);

			// Content
			Array.Copy (content, 0, frame, TestConstants.Id3v2.FrameHeaderSizeV22, frameSize);

			return frame;
		}

		/// <summary>
		/// Creates a complete ID3v2.2 tag with a single text frame.
		/// </summary>
		public static byte[] CreateTagWithTextFrameV22 (string frameId, string text)
		{
			return CreateTag (TestConstants.Id3v2.Version2, CreateTextFrameV22 (frameId, text));
		}

		/// <summary>
		/// Creates an ID3v2.2 tag (header version 2, no flags) holding <paramref name="frames"/> in order.
		/// </summary>
		public static byte[] CreateTagV22 (params byte[][] frames) => CreateTag (TestConstants.Id3v2.Version2, frames);

		/// <summary>
		/// Creates an ID3v2.2 PIC frame as ID3v2.2 §4.15 lays it out: encoding 0, a 3-character image
		/// format, the picture type, a NUL-terminated Latin-1 description and the picture data.
		/// </summary>
		public static byte[] CreatePictureFrameV22 (string imageFormat, byte pictureType, string description, byte[] data) =>
			CreateFrameV22 ("PIC", [0, .. Encoding.ASCII.GetBytes (imageFormat), pictureType, .. Encoding.Latin1.GetBytes (description), 0, .. data]);

		/// <summary>
		/// Applies unsynchronization to data (inserts 0x00 after each 0xFF).
		/// </summary>
		public static byte[] ApplyUnsynchronization (byte[] data)
		{
			// Count how many 0xFF bytes need unsync
			var count = 0;
			foreach (var b in data) {
				if (b == 0xFF)
					count++;
			}

			if (count == 0)
				return data;

			// Create unsynchronized output
			var output = new byte[data.Length + count];
			var outIndex = 0;
			foreach (var b in data) {
				output[outIndex++] = b;
				if (b == 0xFF)
					output[outIndex++] = 0x00;
			}

			return output;
		}

		/// <summary>
		/// Creates an ID3v2 tag with unsynchronization applied.
		/// </summary>
		public static byte[] CreateTagWithUnsynchronization (byte version, byte[] frameData)
		{
			var unsyncData = ApplyUnsynchronization (frameData);
			return [.. CreateHeaderWithFlags (version, (uint)unsyncData.Length, TestConstants.Id3v2.FlagUnsynchronization), .. unsyncData];
		}

		/// <summary>
		/// Creates the bytes of <paramref name="text"/> in <paramref name="encoding"/> as an ID3v2 text field stores
		/// them, without a terminator: Latin-1, UTF-8, UTF-16 big-endian without a BOM, or UTF-16 little-endian
		/// led by the BOM FF FE (ID3v2.4.0 §4, "Text encoding").
		/// </summary>
		public static byte[] CreateEncodedText (TextEncodingType encoding, string text) => encoding switch {
			TextEncodingType.Latin1 => Encoding.Latin1.GetBytes (text),
			TextEncodingType.Utf8 => Encoding.UTF8.GetBytes (text),
			TextEncodingType.Utf16WithBom => CreateUtf16String (text),
			TextEncodingType.Utf16BE => CreateUtf16String (text, bigEndian: true, bom: false),
			_ => throw new ArgumentException ($"Unsupported encoding: {encoding}", nameof (encoding))
		};

		/// <summary>
		/// Creates the terminator that ends a text field in <paramref name="encoding"/>: one NUL byte, or two for
		/// the UTF-16 encodings (ID3v2.4.0 §4, "Text encoding").
		/// </summary>
		public static byte[] CreateTerminator (TextEncodingType encoding) =>
			encoding is TextEncodingType.Utf16WithBom or TextEncodingType.Utf16BE ? [0, 0] : [0];

		/// <summary>
		/// Creates a UTF-16 string as ID3v2 stores it: optionally led by a byte order mark (FF FE little-endian,
		/// FE FF big-endian), then the code units in that order, with no terminator.
		/// </summary>
		/// <param name="text">The text.</param>
		/// <param name="bigEndian">True for UTF-16BE, false for UTF-16LE.</param>
		/// <param name="bom">True to lead the string with its byte order mark.</param>
		public static byte[] CreateUtf16String (string text, bool bigEndian = false, bool bom = true)
		{
			var chars = bigEndian ? Encoding.BigEndianUnicode.GetBytes (text) : Encoding.Unicode.GetBytes (text);
			if (!bom)
				return chars;

			return [.. bigEndian ? new byte[] { 0xFE, 0xFF } : [0xFF, 0xFE], .. chars];
		}

		/// <summary>
		/// Creates the body of a frame that holds a language, a description and a text: COMM (ID3v2.4.0 §4.10) and
		/// USLT (§4.9) lay it out as the encoding byte, a 3-byte language, the description and its terminator, then the text.
		/// </summary>
		/// <param name="encoding">Text encoding of the description and the text.</param>
		/// <param name="language">ISO 639-2 language, padded with spaces or cut to 3 characters.</param>
		/// <param name="description">The content description.</param>
		/// <param name="text">The text (the comment or the lyrics).</param>
		public static byte[] CreateDescribedTextBody (TextEncodingType encoding, string language, string description, string text) =>
			[(byte)encoding, .. Encoding.ASCII.GetBytes (language.PadRight (3).Substring (0, 3)), .. CreateEncodedText (encoding, description), .. CreateTerminator (encoding), .. CreateEncodedText (encoding, text)];

		/// <summary>
		/// Creates the body of a user-defined frame: TXXX (ID3v2.4.0 §4.2.6) holds the encoding byte, a description
		/// and its terminator, then the value.
		/// </summary>
		public static byte[] CreateUserTextBody (TextEncodingType encoding, string description, string value) =>
			[(byte)encoding, .. CreateEncodedText (encoding, description), .. CreateTerminator (encoding), .. CreateEncodedText (encoding, value)];

		/// <summary>
		/// Creates the body of a WXXX frame (ID3v2.4.0 §4.3.2): the encoding byte, a description in that encoding
		/// and its terminator, then the URL, which is always Latin-1.
		/// </summary>
		public static byte[] CreateUserUrlBody (TextEncodingType encoding, string description, string url) =>
			[(byte)encoding, .. CreateEncodedText (encoding, description), .. CreateTerminator (encoding), .. Encoding.Latin1.GetBytes (url)];

		/// <summary>
		/// Creates the body of an APIC frame (ID3v2.4.0 §4.14): the encoding byte, the NUL-terminated ASCII MIME type,
		/// the picture type byte, the description and its terminator, then the picture data.
		/// </summary>
		public static byte[] CreatePictureBody (TextEncodingType encoding, string mimeType, byte pictureType, string description, byte[] imageData) =>
			[(byte)encoding, .. Encoding.ASCII.GetBytes (mimeType), 0, pictureType, .. CreateEncodedText (encoding, description), .. CreateTerminator (encoding), .. imageData];

		/// <summary>
		/// Creates the body of a GEOB frame (ID3v2.4.0 §4.15): the encoding byte, the NUL-terminated Latin-1 MIME
		/// type, the file name and the description, each in the encoding and terminated, then the object.
		/// </summary>
		public static byte[] CreateGeneralObjectBody (TextEncodingType encoding, string mimeType, string fileName, string description, byte[] objectData) =>
			[(byte)encoding, .. Encoding.Latin1.GetBytes (mimeType), 0, .. CreateEncodedText (encoding, fileName), .. CreateTerminator (encoding), .. CreateEncodedText (encoding, description), .. CreateTerminator (encoding), .. objectData];

		/// <summary>
		/// Creates the body of a frame that is an owner identifier and binary data: UFID (ID3v2.4.0 §4.1, the
		/// identifier) and PRIV (§4.27, the private data) hold the NUL-terminated Latin-1 owner, then the bytes.
		/// </summary>
		public static byte[] CreateOwnedDataBody (string owner, byte[] data) =>
			[.. Encoding.Latin1.GetBytes (owner), 0, .. data];

		/// <summary>
		/// Creates the body of a POPM frame (ID3v2.4.0 §4.17): the NUL-terminated Latin-1 e-mail, the rating byte,
		/// then the play counter as the fewest big-endian bytes that hold it (none when it is zero).
		/// </summary>
		public static byte[] CreatePopularimeterBody (string email, byte rating, ulong playCount)
		{
			var body = new List<byte> ([.. Encoding.Latin1.GetBytes (email), 0, rating]);
			if (playCount > 0) {
				var byteCount = playCount <= 0xFF ? 1 : playCount <= 0xFFFF ? 2 : playCount <= 0xFFFFFF ? 3 : playCount <= 0xFFFFFFFF ? 4 : 8;
				for (var i = byteCount - 1; i >= 0; i--)
					body.Add ((byte)((playCount >> (i * 8)) & 0xFF));
			}

			return [.. body];
		}

		/// <summary>
		/// Creates the body of a CHAP frame (ID3v2 Chapter Frame Addendum 1.0 §3.1): the NUL-terminated element ID,
		/// the start and end time in milliseconds and the start and end byte offset, each a big-endian 32-bit
		/// integer, then any embedded sub-frames.
		/// </summary>
		public static byte[] CreateChapterBody (string elementId, uint startMs, uint endMs, uint startOffset, uint endOffset, params byte[][] subFrames) =>
			[.. Encoding.Latin1.GetBytes (elementId), 0, .. BigEndian (startMs), .. BigEndian (endMs), .. BigEndian (startOffset), .. BigEndian (endOffset), .. subFrames.SelectMany (f => f)];

		/// <summary>
		/// Creates the body of a CTOC frame (ID3v2 Chapter Frame Addendum 1.0 §3.2): the NUL-terminated element ID,
		/// the flags byte (bit 1 top level, bit 0 ordered), the entry count, the NUL-terminated child element IDs,
		/// then any embedded sub-frames.
		/// </summary>
		public static byte[] CreateTableOfContentsBody (string elementId, bool isTopLevel, bool isOrdered, string[] childIds, params byte[][] subFrames)
		{
			var flags = (byte)((isTopLevel ? 0x02 : 0) | (isOrdered ? 0x01 : 0));
			return [.. Encoding.Latin1.GetBytes (elementId), 0, flags, (byte)childIds.Length, .. childIds.SelectMany (id => Encoding.Latin1.GetBytes (id).Append ((byte)0)), .. subFrames.SelectMany (f => f)];
		}

		static byte[] BigEndian (uint value) => [(byte)((value >> 24) & 0xFF), (byte)((value >> 16) & 0xFF), (byte)((value >> 8) & 0xFF), (byte)(value & 0xFF)];
	}

	/// <summary>
	/// Builders for ID3v1 tag test data.
	/// </summary>
	public static class Id3v1
	{
		/// <summary>
		/// Creates a complete ID3v1.0 tag.
		/// </summary>
		public static byte[] CreateTag (
			string title = "",
			string artist = "",
			string album = "",
			string year = "",
			string comment = "",
			byte genre = 0xFF)
		{
			var data = new byte[TestConstants.Id3v1.TagSize];
			TestConstants.Id3v1.Signature.CopyTo (data, 0);

			WriteFixedString (data, 3, title, TestConstants.Id3v1.TitleLength);
			WriteFixedString (data, 33, artist, TestConstants.Id3v1.ArtistLength);
			WriteFixedString (data, 63, album, TestConstants.Id3v1.AlbumLength);
			WriteFixedString (data, 93, year, TestConstants.Id3v1.YearLength);
			WriteFixedString (data, 97, comment, TestConstants.Id3v1.CommentLength);
			data[127] = genre;

			return data;
		}

		/// <summary>
		/// Creates a complete ID3v1.1 tag with track number.
		/// </summary>
		public static byte[] CreateTagV11 (
			string title = "",
			string artist = "",
			string album = "",
			string year = "",
			string comment = "",
			byte track = 0,
			byte genre = 0xFF)
		{
			var data = CreateTag (title, artist, album, year, comment, genre);

			// ID3v1.1: byte 125 = 0, byte 126 = track number
			data[125] = 0;
			data[126] = track;

			return data;
		}

		static void WriteFixedString (byte[] data, int offset, string value, int length)
		{
			var bytes = Encoding.Latin1.GetBytes (value);
			var copyLength = Math.Min (bytes.Length, length);
			Array.Copy (bytes, 0, data, offset, copyLength);
		}
	}
}
