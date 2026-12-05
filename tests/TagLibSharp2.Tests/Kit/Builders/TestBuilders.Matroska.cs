// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Text;
using TagLibSharp2.Core;
using TagLibSharp2.Tests.Kit;

namespace TagLibSharp2.Tests;

public static partial class TestBuilders
{
	/// <summary>
	/// Builders for Matroska and WebM test data: EBML elements, the EBML header, Segment children (Info, Tracks,
	/// SeekHead, Cues, Tags, Chapters, Attachments) and the filler elements (Void, CRC-32).
	/// </summary>
	/// <remarks>
	/// Elements are written as RFC 8794 section 4 describes: an element ID that keeps its length-marker bits, a
	/// data size VINT, then the data. <see cref="Element(ulong, ReadOnlySpan{byte})"/> writes the shortest size that its two octets allow;
	/// <see cref="Nesting.EbmlElement"/> writes an 8-octet size. The element IDs are those of RFC 9559
	/// section 27.
	/// </remarks>
	public static class Matroska
	{
		/// <summary>
		/// Creates an EBML element whose data size is a 1-octet VINT, or a 2-octet one from 127 bytes on
		/// (RFC 8794 section 4.4). A payload of 16,383 bytes or more does not fit and is not encoded correctly.
		/// </summary>
		public static byte[] Element (ulong id, ReadOnlySpan<byte> payload)
		{
			var size = payload.Length < 0x7F
				? new[] { (byte)(0x80 | payload.Length) }
				: new[] { (byte)(0x40 | (payload.Length >> 8)), (byte)payload.Length };
			var idBytes = Nesting.EbmlId (id);
			var result = new byte[idBytes.Length + size.Length + payload.Length];
			idBytes.CopyTo (result, 0);
			size.CopyTo (result, idBytes.Length);
			payload.CopyTo (result.AsSpan (idBytes.Length + size.Length));
			return result;
		}

		/// <summary>
		/// Creates a master element: an element whose data is the concatenation of <paramref name="children"/>
		/// (RFC 8794 section 6.3).
		/// </summary>
		public static byte[] Master (ulong id, params byte[][] children) => Element (id, Nesting.Concat (children));

		/// <summary>
		/// Creates an element whose data size is a VINT of exactly <paramref name="sizeWidth"/> octets, 1 to 8: the
		/// length-marker bit in the first octet, then the size, big-endian (RFC 8794 section 4.4). A size that
		/// needs fewer octets is written with leading zeros, which RFC 8794 section 6.1 allows.
		/// </summary>
		/// <param name="id">The element ID, marker bits included.</param>
		/// <param name="payload">The element data.</param>
		/// <param name="sizeWidth">The octets of the size field; 1 holds up to 126 bytes of data, 2 up to 16,382, 3 up to 2,097,150, 4 up to 268,435,454.</param>
		public static byte[] Element (ulong id, ReadOnlySpan<byte> payload, int sizeWidth)
		{
			ArgumentOutOfRangeException.ThrowIfLessThan (sizeWidth, 1);
			ArgumentOutOfRangeException.ThrowIfGreaterThan (sizeWidth, 8);
			var marked = 1UL << (7 * sizeWidth);
			// All data bits set is the unknown size (RFC 8794 section 6.2), not a length.
			ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual ((ulong)payload.Length, marked - 1, nameof (payload));
			var idBytes = Nesting.EbmlId (id);
			var result = new byte[idBytes.Length + sizeWidth + payload.Length];
			idBytes.CopyTo (result, 0);
			var size = marked | (uint)payload.Length;
			for (var i = sizeWidth - 1; i >= 0; i--) {
				result[idBytes.Length + i] = (byte)size;
				size >>= 8;
			}

			payload.CopyTo (result.AsSpan (idBytes.Length + sizeWidth));
			return result;
		}

		/// <summary>
		/// Creates an element with a 4-octet data size, for a payload longer than <see cref="Element(ulong, ReadOnlySpan{byte})"/> encodes
		/// (RFC 8794 section 4.4).
		/// </summary>
		public static byte[] ElementWithFourOctetSize (ulong id, byte[] payload) => Element (id, payload, 4);

		/// <summary>
		/// Creates an element of unknown size: a 1-octet size VINT with every data bit set (RFC 8794 section 6.2).
		/// </summary>
		public static byte[] ElementOfUnknownSize (ulong id, byte[] payload)
		{
			var idBytes = Nesting.EbmlId (id);
			var result = new byte[idBytes.Length + 1 + payload.Length];
			idBytes.CopyTo (result, 0);
			result[idBytes.Length] = 0xFF;
			payload.CopyTo (result, idBytes.Length + 1);
			return result;
		}

		/// <summary>Creates an element with no data: a 1-octet size of zero.</summary>
		public static byte[] EmptyElement (ulong id)
		{
			var idBytes = Nesting.EbmlId (id);
			var result = new byte[idBytes.Length + 1];
			idBytes.CopyTo (result, 0);
			result[idBytes.Length] = 0x80;
			return result;
		}

		/// <summary>
		/// Creates a Void element (ID 0xEC) of exactly <paramref name="total"/> octets, 2 or more, with a 1-octet size
		/// where one fits (RFC 9559 section 6.2).
		/// </summary>
		public static byte[] Void (int total) =>
			total == 2 ? [0xEC, 0x80] : Element (0xEC, new byte[total - 2]);

		/// <summary>
		/// Creates a Void element of exactly <paramref name="total"/> octets, 5 or more, with a 4-octet size.
		/// </summary>
		public static byte[] VoidWithFourOctetSize (int total)
		{
			var bytes = new byte[total];
			var payload = total - 5;
			bytes[0] = 0xEC;
			bytes[1] = 0x10;
			bytes[2] = (byte)(payload >> 16);
			bytes[3] = (byte)(payload >> 8);
			bytes[4] = (byte)payload;
			return bytes;
		}

		/// <summary>
		/// Creates an element that opens with a CRC-32 element (ID 0xBF, 4 octets, little-endian) over
		/// <paramref name="payload"/>, then the payload (RFC 8794 section 11.3).
		/// </summary>
		public static byte[] WithCrc (ulong id, byte[] payload)
		{
			var crc = new BinaryData (payload).ComputeCrc32 ();
			var crcBytes = new byte[4];
			BinaryPrimitives.WriteUInt32LittleEndian (crcBytes, crc);
			return Master (id, Element (0xBF, crcBytes), payload);
		}

		/// <summary>
		/// Creates a document: the EBML header with the given DocType, then <paramref name="segment"/>
		/// (RFC 8794 section 11.2).
		/// </summary>
		public static byte[] Document (byte[] segment, string docType = "matroska")
		{
			var ebml = Master (0x1A45DFA3, Element (0x4282, Encoding.ASCII.GetBytes (docType)));
			return Nesting.Concat (ebml, segment);
		}

		/// <summary>
		/// Creates a document of a "matroska" EBML header and a Segment holding <paramref name="segmentChildren"/>.
		/// </summary>
		public static byte[] DocumentWithSegment (params byte[][] segmentChildren) =>
			Document (Master (0x18538067, Nesting.Concat (segmentChildren)));

		/// <summary>Creates an EBML header whose only child is the DocType "matroska".</summary>
		public static byte[] EbmlHeader () => Master (0x1A45DFA3, Element (0x4282, "matroska"u8));

		/// <summary>
		/// Creates an EBML header of DocType "matroska" whose sizes are all <paramref name="sizeWidth"/> octets wide
		/// (RFC 8794 section 4.4: a size may use more octets than its value needs).
		/// </summary>
		public static byte[] EbmlHeader (int sizeWidth) => Element (0x1A45DFA3, Element (0x4282, "matroska"u8, sizeWidth), sizeWidth);

		/// <summary>Creates an EBML header that has an empty child and no DocType.</summary>
		public static byte[] EbmlHeaderWithoutDocType () => Master (0x1A45DFA3, Element (0xEC, Array.Empty<byte> ()));

		/// <summary>The data of a 4-octet float element: big-endian IEEE 754 (RFC 8794 section 7.3).</summary>
		public static byte[] FloatData4 (float value)
		{
			var bytes = new byte[4];
			BinaryPrimitives.WriteSingleBigEndian (bytes, value);
			return bytes;
		}

		/// <summary>The data of an 8-octet float element: big-endian IEEE 754 (RFC 8794 section 7.3).</summary>
		public static byte[] FloatData8 (double value)
		{
			var bytes = new byte[8];
			BinaryPrimitives.WriteInt64BigEndian (bytes, BitConverter.DoubleToInt64Bits (value));
			return bytes;
		}

		/// <summary>
		/// The data of an unsigned integer element: big-endian, in the fewest octets that hold
		/// <paramref name="value"/> (RFC 8794 section 7.1).
		/// </summary>
		public static byte[] UIntPayload (ulong value)
		{
			var width = 1;
			for (var probe = value >> 8; probe != 0; probe >>= 8)
				width++;
			return FixedWidth (value, width);
		}

		/// <summary>The low <paramref name="width"/> octets of <paramref name="value"/>, big-endian.</summary>
		public static byte[] FixedWidth (ulong value, int width)
		{
			var bytes = new byte[width];
			for (var i = width - 1; i >= 0; i--) {
				bytes[i] = (byte)value;
				value >>= 8;
			}

			return bytes;
		}

		/// <summary>Creates an unsigned integer element in the fewest octets (RFC 8794 section 7.1).</summary>
		public static byte[] UnsignedElement (ulong id, ulong value) => Element (id, UIntPayload (value));

		/// <summary>
		/// Creates a Seek element (ID 0x4DBB) for <paramref name="id"/>, with its SeekPosition in the fewest octets
		/// (RFC 9559 section 6.3).
		/// </summary>
		public static byte[] SeekEntry (ulong id, ulong position) =>
			Master (0x4DBB, Element (0x53AB, Nesting.EbmlId (id)), Element (0x53AC, UIntPayload (position)));

		/// <summary>
		/// Creates a Seek element for <paramref name="id"/> whose SeekPosition is <paramref name="positionWidth"/>
		/// octets, so that its length does not depend on the offset (RFC 9559 section 6.3).
		/// </summary>
		public static byte[] SeekEntry (ulong id, ulong position, int positionWidth) =>
			Master (0x4DBB, Element (0x53AB, Nesting.EbmlId (id)), Element (0x53AC, FixedWidth (position, positionWidth)));

		/// <summary>
		/// Creates a CuePoint element (ID 0xBB) with a one-octet CueTime and one CueTrackPositions for track 1 at
		/// <paramref name="clusterPosition"/>, followed by <paramref name="extra"/> children of the CueTrackPositions
		/// (RFC 9559 section 6.4).
		/// </summary>
		public static byte[] CuePoint (byte time, byte[] clusterPosition, params byte[][] extra) =>
			Master (0xBB, Element (0xB3, [time]), Master (0xB7, [Element (0xF7, [1]), Element (0xF1, clusterPosition), .. extra]));

		/// <summary>
		/// Creates a Cues element (ID 0x1C53BB6B) that holds <paramref name="cuePoints"/> (RFC 9559 section 6.4).
		/// </summary>
		public static byte[] Cues (params byte[][] cuePoints) => Master (0x1C53BB6B, cuePoints);

		/// <summary>
		/// Creates a Cues element (ID 0x1C53BB6B) that holds <paramref name="cuePoints"/> after a CRC-32 element
		/// (RFC 9559 section 6.4; RFC 8794 section 11.3.1).
		/// </summary>
		public static byte[] CuesWithCrc (params byte[][] cuePoints) => WithCrc (0x1C53BB6B, Nesting.Concat (cuePoints));

		/// <summary>
		/// Creates a Tracks element (ID 0x1654AE6B) that holds <paramref name="entries"/> (RFC 9559 section 5.1.4).
		/// </summary>
		public static byte[] TracksElement (params byte[][] entries) => Master (0x1654AE6B, entries);

		/// <summary>
		/// Creates the children of an audio TrackEntry (RFC 9559 section 5.1.4.1): TrackNumber, TrackUID
		/// (<c>100 + number</c>), TrackType 2 (audio), <paramref name="extra"/> elements, then an Audio master
		/// holding SamplingFrequency as a 4-byte float.
		/// </summary>
		public static byte[] AudioTrackEntryBody (ulong number, int rate, params byte[][] extra) => Nesting.Concat (
			Element (0xD7, [(byte)number]),
			Element (0x73C5, [(byte)(100 + number)]),
			Element (0x83, [2]),
			Nesting.Concat (extra),
			Master (0xE1, Element (0xB5, FloatData4 (rate))));

		/// <summary>
		/// Creates an audio TrackEntry element (ID 0xAE) of <see cref="AudioTrackEntryBody"/> (RFC 9559 section 5.1.4.1).
		/// </summary>
		public static byte[] AudioTrackEntry (ulong number, int rate, params byte[][] extra) =>
			Master (0xAE, AudioTrackEntryBody (number, rate, extra));

		/// <summary>
		/// Creates a video TrackEntry element (ID 0xAE) (RFC 9559 section 5.1.4.1): TrackNumber, TrackUID
		/// (<c>100 + number</c>), TrackType 1 (video), <paramref name="extra"/> elements, then a Video master holding
		/// PixelWidth <paramref name="width"/> and a one-octet PixelHeight of 0xF0.
		/// </summary>
		public static byte[] VideoTrackEntry (ulong number, int width, params byte[][] extra) => Master (0xAE, Nesting.Concat (
			Element (0xD7, [(byte)number]),
			Element (0x73C5, [(byte)(100 + number)]),
			Element (0x83, [1]),
			Nesting.Concat (extra),
			Master (0xE0, Nesting.Concat (Element (0xB0, UIntPayload ((ulong)width)), Element (0xBA, [0xF0])))));

		/// <summary>
		/// Creates an Info element (ID 0x1549A966) whose only child is the SegmentTitle (ID 0x7BA9) of
		/// <paramref name="title"/>, as UTF-8 (RFC 9559 section 5.1.2).
		/// </summary>
		public static byte[] SegmentInfo (string title) => Master (0x1549A966, Element (0x7BA9, Encoding.UTF8.GetBytes (title)));

		/// <summary>
		/// Creates an Info element (ID 0x1549A966) that holds a TimestampScale of 1,000,000 ns (RFC 9559
		/// section 5.1.2).
		/// </summary>
		public static byte[] Info () => Master (0x1549A966, Element (0x2AD7B1, [0x0F, 0x42, 0x40]));

		/// <summary>Creates a Tags element (ID 0x1254C367) around <paramref name="tags"/> (RFC 9559 section 5.1.8).</summary>
		public static byte[] TagsElement (params byte[][] tags) => Master (0x1254C367, Nesting.Concat (tags));

		/// <summary>
		/// Creates a Tag element (ID 0x7373) targeting <paramref name="level"/> (TargetTypeValue), then
		/// <paramref name="simpleTags"/> (RFC 9559 section 5.1.8.1).
		/// </summary>
		public static byte[] TagElement (ulong level, params byte[][] simpleTags) =>
			ChapterTagElement (level, null, simpleTags);

		/// <summary>
		/// Creates a Tag element whose Targets (ID 0x63C0) hold a TargetTypeValue and, optionally,
		/// <paramref name="targetUid"/> (a TagChapterUID, TagTrackUID or TagEditionUID element), then
		/// <paramref name="simpleTags"/>.
		/// </summary>
		public static byte[] ChapterTagElement (ulong level, byte[]? targetUid, params byte[][] simpleTags)
		{
			var targets = Master (0x63C0, Element (0x68CA, [(byte)level]), targetUid ?? Array.Empty<byte> ());
			return Master (0x7373, targets, Nesting.Concat (simpleTags));
		}

		/// <summary>Creates a Tag element that has no Targets, only <paramref name="simpleTags"/>.</summary>
		public static byte[] TagWithoutTargets (params byte[][] simpleTags) => Master (0x7373, Nesting.Concat (simpleTags));

		/// <summary>Creates a TagChapterUID element (ID 0x63C4) of one octet.</summary>
		public static byte[] TagChapterUid (ulong uid) => Element (0x63C4, new[] { (byte)uid });

		/// <summary>Creates a TagTrackUID element (ID 0x63C5) of one octet.</summary>
		public static byte[] TagTrackUid (ulong uid) => Element (0x63C5, new[] { (byte)uid });

		/// <summary>Creates a TagEditionUID element (ID 0x63C9) of one octet.</summary>
		public static byte[] TagEditionUid (ulong uid) => Element (0x63C9, new[] { (byte)uid });

		/// <summary>
		/// Creates a SimpleTag element (ID 0x67C8): a TagName, a TagString and, when not the default, a TagDefault
		/// of 0 (RFC 9559 section 5.1.8.1.2).
		/// </summary>
		public static byte[] SimpleTag (string name, string text, bool isDefault = true)
		{
			var body = Nesting.Concat (Element (0x45A3, Encoding.UTF8.GetBytes (name)), Element (0x4487, Encoding.UTF8.GetBytes (text)));
			if (!isDefault)
				body = Nesting.Concat (body, Element (0x4484, [0]));
			return Master (0x67C8, body);
		}

		/// <summary>
		/// Creates a SimpleTag element that has a nested "SORT_WITH" SimpleTag holding
		/// <paramref name="sort"/> (RFC 9559 section 5.1.8.1.2).
		/// </summary>
		public static byte[] SimpleTagWithSort (string name, string text, string sort)
		{
			var sortTag = Master (0x67C8, Nesting.Concat (
				Element (0x45A3, "SORT_WITH"u8),
				Element (0x4487, Encoding.UTF8.GetBytes (sort))));
			return Master (0x67C8, Nesting.Concat (
				Element (0x45A3, Encoding.UTF8.GetBytes (name)),
				Element (0x4487, Encoding.UTF8.GetBytes (text)),
				sortTag));
		}

		/// <summary>Creates a Chapters element (ID 0x1043A770) around <paramref name="editions"/> (RFC 9559 section 5.1.7).</summary>
		public static byte[] ChaptersElement (params byte[][] editions) => Master (0x1043A770, Nesting.Concat (editions));

		/// <summary>Creates an EditionEntry element (ID 0x45B9) around <paramref name="children"/> (RFC 9559 section 5.1.7.1).</summary>
		public static byte[] EditionEntry (params byte[][] children) => Master (0x45B9, Nesting.Concat (children));

		/// <summary>
		/// Creates a ChapterAtom element (ID 0xB6): a ChapterUID, a ChapterTimeStart, a ChapterTimeEnd when there is
		/// one, then <paramref name="children"/> (RFC 9559 section 5.1.7.1.4).
		/// </summary>
		public static byte[] ChapterAtom (ulong uid, ulong start, ulong? end, params byte[][] children) =>
			Master (0xB6, Nesting.Concat (
				UnsignedElement (0x73C4, uid),
				UnsignedElement (0x91, start),
				end is ulong value ? UnsignedElement (0x92, value) : Array.Empty<byte> (),
				Nesting.Concat (children)));

		/// <summary>
		/// Creates a ChapDisplay element (ID 0x80): a ChapString, then a ChapLanguage and a ChapCountry when given
		/// (RFC 9559 section 5.1.7.1.4.9).
		/// </summary>
		public static byte[] ChapterDisplay (string text, string? language = null, string? country = null)
		{
			var body = Element (0x85, Encoding.UTF8.GetBytes (text));
			if (language is not null)
				body = Nesting.Concat (body, Element (0x437C, Encoding.ASCII.GetBytes (language)));
			if (country is not null)
				body = Nesting.Concat (body, Element (0x437E, Encoding.ASCII.GetBytes (country)));
			return Master (0x80, body);
		}

		/// <summary>Creates an Attachments element (ID 0x1941A469) around <paramref name="files"/> (RFC 9559 section 5.1.6).</summary>
		public static byte[] AttachmentsElement (params byte[][] files) => Master (0x1941A469, Nesting.Concat (files));

		/// <summary>
		/// Creates an AttachedFile element (ID 0x61A7): a FileDescription when given, then FileName, FileMediaType,
		/// FileData and a one-octet FileUID (RFC 9559 section 5.1.6.1).
		/// </summary>
		public static byte[] AttachedFile (string name, string mediaType, string? description, byte[] data, byte uid)
		{
			var parts = new List<byte[]> ();
			if (description is not null)
				parts.Add (Element (0x467E, Encoding.UTF8.GetBytes (description)));
			parts.Add (Element (0x466E, Encoding.UTF8.GetBytes (name)));
			parts.Add (Element (0x4660, Encoding.UTF8.GetBytes (mediaType)));
			parts.Add (Element (0x465C, data));
			parts.Add (Element (0x46AE, [uid]));
			return Master (0x61A7, Nesting.Concat (parts.ToArray ()));
		}

		/// <summary>Creates a FlagEnabled element (ID 0xB9) of one octet (RFC 9559 section 5.1.4.1.5).</summary>
		public static byte[] TrackFlagEnabled (byte value) => Element (0xB9, [value]);

		/// <summary>Creates a FlagDefault element (ID 0x88) of one octet (RFC 9559 section 5.1.4.1.6).</summary>
		public static byte[] TrackFlagDefault (byte value) => Element (0x88, [value]);
	}
}
