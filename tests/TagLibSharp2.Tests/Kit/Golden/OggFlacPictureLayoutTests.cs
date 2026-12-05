// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Text;
using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2.Frames;
using TagLibSharp2.Ogg;
using TagLibSharp2.Tests.Kit.Contracts;
using TagLibSharp2.Xiph;

namespace TagLibSharp2.Tests.Kit.Golden;

/// <summary>
/// The packet the library writes for a picture in an Ogg FLAC file, against the FLAC format specification
/// (xiph.org/flac/format.html, METADATA_BLOCK_PICTURE) and the Ogg mapping (xiph.org/flac/ogg_mapping.html: each
/// metadata block after the identification header is one packet, led by the block header). A PICTURE block is a header
/// byte (the last-block flag and type 6), a 24-bit big-endian length, then the picture type u32, the MIME type's length
/// u32 and its ASCII bytes, the description's length u32 and its UTF-8 bytes, the width, height, colour depth and
/// number of colours (u32 each), and the data's length u32 and its bytes, all big-endian. The expected bytes are
/// written out here from that layout. The library writes a <c>METADATA_BLOCK_PICTURE</c> Vorbis comment instead (#284).
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Ogg")]
public sealed class OggFlacPictureLayoutTests
{
	static readonly byte[] Image = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4, 5];

	public static IEnumerable<object[]> Rows => [["ascii", "front"], ["utf8", "café 日"]];

	[ContractTestMethod]
	[DynamicData (nameof (Rows))]
	[KnownFailure (284, "ascii|utf8", Expect = "differ from the FLAC PICTURE layout", Why = "Ogg FLAC pictures are written as a Vorbis comment, not a PICTURE packet")]
	public void Picture_IsWrittenAsAPicturePacket (string name, string description)
	{
		var original = TestBuilders.OggFlac.CreateMinimal ();
		var file = OggFlacFile.Read (original).File!;
		file.EnsureVorbisComment ().Pictures = [new FlacPicture ("image/png", PictureType.FrontCover, description, new BinaryData (Image), 600, 400, 24, 0)];
		byte[] expected = Block (3, "image/png", description, 600, 400, 24, 0, Image);

		var packets = Packets (file.Render (original));

		var pictures = packets.Where (packet => packet.Length > 0 && (packet[0] & 0x7F) == 6).ToList ();
		var found = pictures.Count == 1 ? pictures[0][1..] : [];
		CollectionAssert.AreEqual (expected, found, $"{name}: the {pictures.Count} PICTURE packet(s) written differ from the FLAC PICTURE layout: expected a 24-bit length and {Convert.ToHexString (expected)}, found {Convert.ToHexString (found)}");
	}

	/// <summary>A PICTURE block's body after its header byte: the 24-bit length, then the fields.</summary>
	static byte[] Block (uint type, string mime, string description, uint width, uint height, uint depth, uint colours, byte[] data)
	{
		var mime8 = Encoding.ASCII.GetBytes (mime);
		var description8 = Encoding.UTF8.GetBytes (description);
		var body = new List<byte> ();
		void U32 (uint value) => body.AddRange ([(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value]);
		U32 (type);
		U32 ((uint)mime8.Length);
		body.AddRange (mime8);
		U32 ((uint)description8.Length);
		body.AddRange (description8);
		U32 (width);
		U32 (height);
		U32 (depth);
		U32 (colours);
		U32 ((uint)data.Length);
		body.AddRange (data);
		return [(byte)(body.Count >> 16), (byte)(body.Count >> 8), (byte)body.Count, .. body];
	}

	/// <summary>The packets of one Ogg stream: pages ("OggS", a 27-byte header, a segment table), whose segments of 255 bytes continue a packet.</summary>
	static List<byte[]> Packets (byte[] ogg)
	{
		var packets = new List<byte[]> ();
		var current = new List<byte> ();
		for (var offset = 0; offset + 27 <= ogg.Length && Encoding.ASCII.GetString (ogg, offset, 4) == "OggS";) {
			var segments = ogg[offset + 26];
			var data = offset + 27 + segments;
			for (var i = 0; i < segments; i++) {
				var lace = ogg[offset + 27 + i];
				current.AddRange (ogg.AsSpan (data, lace).ToArray ());
				data += lace;
				if (lace < 255) {
					packets.Add ([.. current]);
					current.Clear ();
				}
			}

			offset = data;
		}

		return packets;
	}
}
