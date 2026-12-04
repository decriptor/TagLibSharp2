// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.IO.Compression;

using TagLibSharp2.Id3.Id3v2;

namespace TagLibSharp2.Tests.Id3.Id3v2;

/// <summary>
/// The bytes a frame's format flags add after its header come in the flags' order (issue #272). ID3v2.3 §3.3.1
/// (https://id3.org/id3v2.3.0): compression (a 4-byte decompressed size), then encryption (a method byte), then grouping
/// (a group byte). ID3v2.4 §4.1.2 (https://id3.org/id3v2.4.0-structure): grouping (a group byte), then encryption, then
/// the data length indicator.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Id3")]
[TestCategory ("Id3v2")]
public class Id3v2FrameFlagOrderTests
{
	// A long, repetitive title compresses well: a size read from the wrong bytes is then far past what the compressed
	// bytes can hold, and the frame is rejected as a decompression bomb, as it was before #272.
	static readonly string Title = new ('a', 4000);
	static readonly byte[] TitleBody = [0, .. System.Text.Encoding.ASCII.GetBytes (Title)];

	static byte[] Size (int size, bool syncSafe) => syncSafe
		? [(byte)((size >> 21) & 0x7F), (byte)((size >> 14) & 0x7F), (byte)((size >> 7) & 0x7F), (byte)(size & 0x7F)]
		: [(byte)(size >> 24), (byte)(size >> 16), (byte)(size >> 8), (byte)size];

	static byte[] Deflate (byte[] data)
	{
		using var output = new MemoryStream ();
		using (var zlib = new ZLibStream (output, CompressionLevel.Optimal))
			zlib.Write (data);
		return output.ToArray ();
	}

	static byte[] Tag (byte version, byte format, byte[] body)
	{
		var frame = TestBuilders.Id3v2.CreateFrame ("TIT2", body, version);
		frame[9] = format;
		return [.. TestBuilders.Id3v2.CreateHeader (version, (uint)frame.Length), .. frame];
	}

	[TestMethod]
	public void Read_V23CompressedAndGroupedFrame_ReadsSizeThenGroupByte ()
	{
		byte[] body = [.. Size (TitleBody.Length, false), 0x07, .. Deflate (TitleBody)];

		Assert.AreEqual (Title, Id3v2Tag.Read (Tag (3, 0xA0, body)).Tag!.Title);
	}

	[TestMethod]
	public void Read_V24CompressedAndGroupedFrame_ReadsGroupByteThenSize ()
	{
		byte[] body = [0x07, .. Size (TitleBody.Length, true), .. Deflate (TitleBody)];

		Assert.AreEqual (Title, Id3v2Tag.Read (Tag (4, 0x49, body)).Tag!.Title);
	}

	// A compressed frame with nothing to inflate after its size is not text, grouped or not.
	[TestMethod]
	public void Read_V23CompressedAndGroupedFrameWithOnlyItsSize_ReadsNothing ()
	{
		Assert.IsNull (Id3v2Tag.Read (Tag (3, 0xA0, [0, 0, 0, 0x70])).Tag!.Title);
	}

	[TestMethod]
	public void Read_V23GroupedFrame_SkipsTheGroupByte ()
	{
		Assert.AreEqual (Title, Id3v2Tag.Read (Tag (3, 0x20, [0x07, .. TitleBody])).Tag!.Title);
	}
}
