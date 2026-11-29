// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using TagLibSharp2.Core;
using TagLibSharp2.Image;
using TagLibSharp2.Image.Tiff;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.Tests.Kit;
using static TagLibSharp2.Tests.Image.ImageTestBuilder;

namespace TagLibSharp2.Tests.Image;

/// <summary>PNG text chunks: reading and writing the mapped keywords, compression, the shared inflation budget, and keyword copies.</summary>
[TestClass]
[TestCategory ("Unit")]
public partial class PngTextTests
{
	[TestMethod]
	public void Png_InflationBudget_SpentLeavesLaterChunksUncompressed ()
	{
		// One Title chunk inflates to exactly the 1 MiB budget; every later compressed text chunk must be skipped
		// without decompressing anything.
		var bomb = CompressedText ("Title", Enumerable.Repeat ((byte)'a', Mib).ToArray ());
		var small = CompressedText ("Title", "x"u8.ToArray ());
		static byte[] With (byte[] bomb, byte[] small, int n) => Png ([bomb, .. Enumerable.Repeat (small, n)]);
		var none = With (bomb, small, 0);
		var many = With (bomb, small, 2000);
		_ = MediaFile.ReadFromData (none, "a.png");
		_ = MediaFile.ReadFromData (many, "a.png");

		var baseline = Bounds.AllocatedBytes (() => MediaFile.ReadFromData (none, "a.png"));
		var withMore = Bounds.AllocatedBytes (() => MediaFile.ReadFromData (many, "a.png"));

		Assert.IsTrue (withMore - baseline < 2000 * 256, $"2000 chunks after the budget cost {withMore - baseline} bytes");
		Assert.AreEqual (Mib, MediaFile.ReadFromData (many, "a.png").Tag!.Title!.Length);
	}



	[TestMethod]
	public void Png_CompressedTextOverTheCap_IsLeftUnread ()
	{
		var huge = new byte[1024 * 1024 + 1];
		var ztxt = MinimalPng (CompressedTextChunk ("zTXt", "Title", huge, utf8: false), PngChunk ("IDAT", [0x11]));
		var itxt = MinimalPng (CompressedTextChunk ("iTXt", "Comment", huge, utf8: true), PngChunk ("IDAT", [0x11]));
		var zTitle = Open (ztxt, "bomb.png").Tag!.Title;
		var iComment = Open (itxt, "bomb.png").Tag!.Comment;
		Assert.IsTrue (zTitle is null, $"zTXt inflated to {zTitle?.Length}");
		Assert.IsTrue (iComment is null, $"iTXt inflated to {iComment?.Length}");
		Assert.AreEqual (1, Open (ztxt, "bomb.png").ImageProperties!.Value.Width);
		CollectionAssert.AreEqual (new byte[] { 0x11 }, PngPayload (ztxt, "IDAT"));
	}

	[TestMethod]
	public void Png_SmallCompressedInternationalText_IsRead ()
	{
		var data = MinimalPng (CompressedTextChunk ("iTXt", "Title", System.Text.Encoding.UTF8.GetBytes ("門"), utf8: true));
		Assert.AreEqual ("門", Open (data, "photo.png").Tag!.Title);
	}


	[TestMethod]
	public void Png_TextWithABadCrc_IsNotLoaded ()
	{
		var chunk = Text ("Title", "Door");
		chunk[^1] ^= 0xFF;
		var data = MinimalPng (chunk, PngChunk ("IDAT", [0x01]));

		var opened = Open (data, "photo.png");

		Assert.IsNull (opened.Tag!.Title);
		Assert.AreEqual (1, opened.ImageProperties!.Value.Width);
	}

	[TestMethod]
	public void Png_InflationBudget_IsSharedAcrossChunks ()
	{
		var author = new byte[700_000];
		var description = new byte[700_000];
		var comment = new byte[1000];
		Array.Fill (author, (byte)'A');
		Array.Fill (description, (byte)'D');
		Array.Fill (comment, (byte)'n');
		var data = MinimalPng (
			Text ("Title", "one"),
			CompressedTextChunk ("zTXt", "Author", author, utf8: false),
			CompressedTextChunk ("zTXt", "Description", description, utf8: false),
			CompressedTextChunk ("zTXt", "Comment", comment, utf8: false),
			PngChunk ("IDAT", [0x01]));

		var tag = Open (data, "photo.png").Tag!;

		Assert.AreEqual ("one", tag.Title);
		Assert.AreEqual (700_000, tag.Artist?.Length);
		Assert.IsNull (tag.Description);
		Assert.AreEqual (new string ('n', 1000), tag.Comment);
	}

	static void AssertPng (byte[] file)
	{
		var i = 8;
		while (i + 12 <= file.Length) {
			var length = BinaryPrimitives.ReadInt32BigEndian (file.AsSpan (i));
			var crcInput = new byte[4 + length];
			Array.Copy (file, i + 4, crcInput, 0, crcInput.Length);
			var actual = BinaryPrimitives.ReadInt32BigEndian (file.AsSpan (i + 8 + length));
			Assert.AreEqual (new BinaryData (crcInput).ComputeCrc32 (), (uint)actual);
			i += 12 + length;
			if (Encoding.ASCII.GetString (file, i - 12 - length + 4, 4) == "IEND")
				return;
		}

		Assert.Fail ("PNG has no IEND");
	}

	static byte[] TextBytes (byte[] file, string type, string keyword)
	{
		var chunk = PngTextChunk (file, type, keyword);
		var key = Encoding.ASCII.GetBytes (keyword);
		var start = 8 + key.Length + 1;
		if (type == "iTXt") {
			start += 2;
			while (start < chunk.Length - 4 && chunk[start] != 0)
				start++;
			start++;
			while (start < chunk.Length - 4 && chunk[start] != 0)
				start++;
			start++;
		}

		var count = chunk.Length - 4 - start;
		var text = new byte[count];
		Array.Copy (chunk, start, text, 0, count);
		return text;
	}

	static int ChunkAt (byte[] file, string type)
	{
		var i = 8;
		while (i + 12 <= file.Length) {
			if (Encoding.ASCII.GetString (file, i + 4, 4) == type)
				return i;
			i += 12 + BinaryPrimitives.ReadInt32BigEndian (file.AsSpan (i));
		}

		return -1;
	}

	static byte[] CompressedTextChunk (string type, string keyword, byte[] raw, bool utf8)
	{
		var key = System.Text.Encoding.ASCII.GetBytes (keyword);
		var zlib = Zlib (raw, CompressionLevel.SmallestSize);
		if (type == "zTXt") {
			var payload = new byte[key.Length + 2 + zlib.Length];
			key.CopyTo (payload, 0);
			zlib.CopyTo (payload, key.Length + 2);
			return PngChunk ("zTXt", payload);
		}

		var text = new byte[key.Length + 5 + zlib.Length];
		key.CopyTo (text, 0);
		text[key.Length + 1] = 1;
		zlib.CopyTo (text, key.Length + 5);
		return PngChunk (utf8 ? "iTXt" : type, text);
	}

	[TestMethod]
	public void Read_ExiftoolArtistKeyword_IsTheArtistWhenThereIsNoAuthor ()
	{
		Assert.AreEqual ("From exiftool", Open (Png (Text ("Artist", "From exiftool")), "a.png").Tag!.Artist);
		Assert.AreEqual ("Author wins", Open (Png (Text ("Artist", "From exiftool"), Text ("Author", "Author wins")), "a.png").Tag!.Artist);
		Assert.AreEqual ("Author wins", Open (Png (Text ("Author", "Author wins"), Text ("Artist", "From exiftool")), "a.png").Tag!.Artist);
	}


	static byte[] ManyCompressedPackets (int n, int spaces) =>
		Png ([Text ("Title", "Old"), .. Enumerable.Range (0, n).Select (_ => Xmp (XmpPacket (Alt ("dc:title", "Old") + new string (' ', spaces)), compressed: true))]);

	// One 1 MiB inflation budget for the whole file, shared by every compressed copy, as when it is read.
}
