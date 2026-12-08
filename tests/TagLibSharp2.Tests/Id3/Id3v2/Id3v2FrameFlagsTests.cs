// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.IO.Compression;
using System.Text;
using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Tests.Kit;

namespace TagLibSharp2.Tests.Id3.Id3v2;

[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Id3")]
[TestCategory ("Id3v2")]
public class Id3v2FrameFlagsTests
{
	// ===========================================================================
	// ID3v2.4 Frame Flags - Data Length Indicator Tests
	// ===========================================================================

	[TestMethod]
	public void Read_V24FrameWithDataLengthIndicator_ParsesCorrectly ()
	{
		// ID3v2.4 data length indicator: 4-byte syncsafe integer prepended to frame data
		// Flag is in byte 9, bit 0
		var frameData = CreateFrameWithDataLengthIndicator (
			TestConstants.FrameIds.Title,
			"Test Title",
			TestConstants.Id3v2.Version4);

		var data = TestBuilders.Id3v2.CreateTag (TestConstants.Id3v2.Version4, frameData);

		var result = Id3v2Tag.Read (data);

		Assert.IsTrue (result.IsSuccess, "Should parse successfully");
		Assert.AreEqual ("Test Title", result.Tag!.Title);
	}

	[TestMethod]
	public void Read_V24FrameWithDataLengthIndicator_SkipsDataLengthBytes ()
	{
		// Verify the 4-byte data length is properly skipped when reading frame content
		var frameData = CreateFrameWithDataLengthIndicator (
			TestConstants.FrameIds.Artist,
			"Test Artist",
			TestConstants.Id3v2.Version4);

		var data = TestBuilders.Id3v2.CreateTag (TestConstants.Id3v2.Version4, frameData);

		var result = Id3v2Tag.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual ("Test Artist", result.Tag!.Artist);
	}

	// ===========================================================================
	// ID3v2.4 Frame Flags - Per-Frame Unsynchronization Tests
	// ===========================================================================

	[TestMethod]
	public void Read_V24FrameWithUnsyncFlag_DecodesCorrectly ()
	{
		// ID3v2.4 per-frame unsync: flag in byte 9, bit 1
		// 0xFF 0x00 sequences in frame data should be converted to 0xFF
		var frameData = CreateFrameWithPerFrameUnsync (
			TestConstants.FrameIds.Title,
			"Test\xFFValue",
			TestConstants.Id3v2.Version4);

		var data = TestBuilders.Id3v2.CreateTag (TestConstants.Id3v2.Version4, frameData);

		var result = Id3v2Tag.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual ("Test\xFFValue", result.Tag!.Title);
	}

	// ===========================================================================
	// ID3v2.3/2.4 Frame Flags - Compression Tests
	// ===========================================================================

	[TestMethod]
	public void Read_V24FrameWithCompression_DecompressesCorrectly ()
	{
		// ID3v2.4 compression: flag in byte 9, bit 3
		// Requires data length indicator (bit 0) to also be set
		var frameData = CreateCompressedFrame (
			TestConstants.FrameIds.Title,
			"This is a test title that will be compressed using zlib deflate",
			TestConstants.Id3v2.Version4);

		var data = TestBuilders.Id3v2.CreateTag (TestConstants.Id3v2.Version4, frameData);

		var result = Id3v2Tag.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual ("This is a test title that will be compressed using zlib deflate", result.Tag!.Title);
	}

	[TestMethod]
	public void Read_V23FrameWithCompression_DecompressesCorrectly ()
	{
		// ID3v2.3 compression: flag in byte 9, bit 7
		// In v2.3, compressed frames have 4-byte decompressed size before data
		var frameData = CreateCompressedFrame (
			TestConstants.FrameIds.Title,
			"Compressed title text for version 2.3",
			TestConstants.Id3v2.Version3);

		var data = TestBuilders.Id3v2.CreateTag (TestConstants.Id3v2.Version3, frameData);

		var result = Id3v2Tag.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual ("Compressed title text for version 2.3", result.Tag!.Title);
	}

	[TestMethod]
	public void Read_CompressedFrame_DeclaredSizeWithinCap_KeepsIncompressiblePayload ()
	{
		// Compressed length * 1000 does not fit in an int (about 2.2MB). The declared
		// size stays under 16MB and matches the inflated payload, so the frame is kept.
		const int TextLength = 2_200_000;
		var chars = new char[TextLength];
		Array.Fill (chars, 'B');
		chars[0] = 'K';
		chars[1] = 'E';
		chars[2] = 'E';
		chars[3] = 'P';
		chars[TextLength - 3] = 'E';
		chars[TextLength - 2] = 'N';
		chars[TextLength - 1] = 'D';
		var text = new string (chars);
		var frameContent = new byte[1 + TextLength];
		frameContent[0] = TestConstants.Id3v2.EncodingLatin1;
		Encoding.Latin1.GetBytes (text).CopyTo (frameContent, 1);

		var compressed = TestBuilders.Id3v2.CompressZlib (frameContent, CompressionLevel.NoCompression);
		Assert.IsTrue (compressed.Length > int.MaxValue / 1000, "Fixture must overflow an int multiply by 1000.");
		Assert.IsTrue (frameContent.Length < 16 * 1024 * 1024);

		var frame = TestBuilders.Id3v2.CreateCompressedFrame (
			TestConstants.FrameIds.Title,
			compressed,
			frameContent.Length,
			TestConstants.Id3v2.Version4);
		var data = TestBuilders.Id3v2.CreateTag (TestConstants.Id3v2.Version4, frame);

		var result = Id3v2Tag.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.IsNotNull (result.Tag!.Title);
		Assert.AreEqual (TextLength, result.Tag.Title.Length);
		Assert.StartsWith ("KEEP", result.Tag.Title);
		Assert.EndsWith ("END", result.Tag.Title);
	}

	[TestMethod]
	public void Read_CompressedFrame_ExpansionPastDeclaredSize_DoesNotReturnOversizedText ()
	{
		const int Declared = 64;
		const int Extra = 4 * 1024;
		var frameContent = new byte[Declared + Extra];
		frameContent[0] = TestConstants.Id3v2.EncodingLatin1;
		for (var i = 1; i < frameContent.Length; i++)
			frameContent[i] = (byte)'A';

		var compressed = TestBuilders.Id3v2.CompressZlib (frameContent, CompressionLevel.Optimal);
		var frame = TestBuilders.Id3v2.CreateCompressedFrame (
			TestConstants.FrameIds.Title,
			compressed,
			Declared,
			TestConstants.Id3v2.Version4);
		var data = TestBuilders.Id3v2.CreateTag (TestConstants.Id3v2.Version4, frame);

		var result = Id3v2Tag.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.IsNull (result.Tag!.Title);
	}

	[TestMethod]
	public void Read_CompressedFrame_ExpansionAboveCap_DoesNotReturnExpandedTitle ()
	{
		const int Declared = 16 * 1024 * 1024 + 1;
		var payload = TestBuilders.Id3v2.CompressZlib (new byte[] { TestConstants.Id3v2.EncodingLatin1, (byte)'A' });
		var frame = TestBuilders.Id3v2.CreateCompressedFrame (
			TestConstants.FrameIds.Title,
			payload,
			Declared,
			TestConstants.Id3v2.Version4);
		var data = TestBuilders.Id3v2.CreateTag (TestConstants.Id3v2.Version4, frame);

		var result = Id3v2Tag.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.IsNull (result.Tag!.Title);
	}

	[TestMethod]
	public void Read_CompressedFrame_CapRejectsIncompressibleDeclaredSize ()
	{
		// About 17 KB stored, declared as 16 MiB + 1. The expansion ratio stays
		// under 1100, so only the cap can reject it.
		const int Stored = 17 * 1024;
		const int Declared = 16 * 1024 * 1024 + 1;
		var frameContent = new byte[Stored];
		frameContent[0] = TestConstants.Id3v2.EncodingLatin1;
		for (var i = 1; i < frameContent.Length; i++)
			frameContent[i] = (byte)(i * 17);

		var compressed = TestBuilders.Id3v2.CompressZlib (frameContent, CompressionLevel.NoCompression);
		Assert.IsTrue (compressed.Length > 16 * 1024, "Payload must stay large enough that the ratio allows it.");
		Assert.IsTrue ((long)Declared <= (long)compressed.Length * 1100L);
		Assert.IsTrue (Declared > 16 * 1024 * 1024);

		var frame = TestBuilders.Id3v2.CreateCompressedFrame (
			TestConstants.FrameIds.Title,
			compressed,
			Declared,
			TestConstants.Id3v2.Version4);
		var data = TestBuilders.Id3v2.CreateTag (TestConstants.Id3v2.Version4, frame);

		var result = Id3v2Tag.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.IsNull (result.Tag!.Title);
	}

	[TestMethod]
	public void Read_CompressedFrame_RatioRejectsWhenCapWouldNot ()
	{
		var frameContent = new byte[] { TestConstants.Id3v2.EncodingLatin1, (byte)'A' };
		var compressed = TestBuilders.Id3v2.CompressZlib (frameContent);
		var declared = compressed.Length * 1100 + 1;
		Assert.IsTrue (declared <= 16 * 1024 * 1024);

		var frame = TestBuilders.Id3v2.CreateCompressedFrame (
			TestConstants.FrameIds.Title,
			compressed,
			declared,
			TestConstants.Id3v2.Version4);
		var data = TestBuilders.Id3v2.CreateTag (TestConstants.Id3v2.Version4, frame);

		var result = Id3v2Tag.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.IsNull (result.Tag!.Title);
	}

	[TestMethod]
	public void Read_CompressedFrame_ExpansionBetween1000And1100_KeepsTitle ()
	{
		// Deflate of 800 KB of one byte is just over 1000:1 and under 1100:1, and under 16 MiB.
		const int TextLength = 800_000;
		var frameContent = new byte[1 + TextLength];
		frameContent[0] = TestConstants.Id3v2.EncodingLatin1;
		Array.Fill (frameContent, (byte)'A', 1, TextLength);

		var compressed = TestBuilders.Id3v2.CompressZlib (frameContent, CompressionLevel.Optimal);
		Assert.IsTrue ((long)frameContent.Length > (long)compressed.Length * 1000L);
		Assert.IsTrue ((long)frameContent.Length <= (long)compressed.Length * 1100L);
		Assert.IsTrue (frameContent.Length <= 16 * 1024 * 1024);

		var frame = TestBuilders.Id3v2.CreateCompressedFrame (
			TestConstants.FrameIds.Title,
			compressed,
			frameContent.Length,
			TestConstants.Id3v2.Version4);
		var data = TestBuilders.Id3v2.CreateTag (TestConstants.Id3v2.Version4, frame);

		var result = Id3v2Tag.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.IsNotNull (result.Tag!.Title);
		Assert.AreEqual (TextLength, result.Tag.Title.Length);
		Assert.AreEqual ('A', result.Tag.Title[0]);
		Assert.AreEqual ('A', result.Tag.Title[TextLength - 1]);
	}

	[TestMethod]
	[DataRow (TestConstants.Id3v2.Version4, 0x09)]
	[DataRow (TestConstants.Id3v2.Version3, 0x80)]
	public void Read_CompressedFrame_ShorterThanSizeField_TitleIsNull (int version, int formatFlags)
	{
		// Three bytes cannot hold the 4-byte decompressed-size field.
		var content = new byte[] { TestConstants.Id3v2.EncodingLatin1, (byte)'H', (byte)'i' };
		var frame = TestBuilders.Id3v2.CreateFrame (TestConstants.FrameIds.Title, content, (byte)version, formatFlags: (byte)formatFlags);
		var data = TestBuilders.Id3v2.CreateTag ((byte)version, frame);

		var result = Id3v2Tag.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.IsNull (result.Tag!.Title);
	}

	[TestMethod]
	[DataRow (TestConstants.Id3v2.Version4, 0x04)]
	[DataRow (TestConstants.Id3v2.Version3, 0x40)]
	public void Read_EncryptedFrame_TitleIsNull (int version, int formatFlags)
	{
		var text = Encoding.Latin1.GetBytes ("Secret");
		var content = new byte[1 + text.Length];
		content[0] = TestConstants.Id3v2.EncodingLatin1;
		text.CopyTo (content, 1);
		var frame = TestBuilders.Id3v2.CreateFrame (TestConstants.FrameIds.Title, content, (byte)version, formatFlags: (byte)formatFlags);
		var data = TestBuilders.Id3v2.CreateTag ((byte)version, frame);

		var result = Id3v2Tag.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.IsNull (result.Tag!.Title);
	}

	[TestMethod]
	public void Read_CompressedFrame_HugeDataLengthIndicator_StaysUnderAMegabyte ()
	{
		// Syncsafe 0x0FFFFFFF over a tiny zlib payload must not allocate hundreds of megabytes.
		const int Declared = 0x0FFFFFFF;
		var payload = TestBuilders.Id3v2.CompressZlib (new byte[] { TestConstants.Id3v2.EncodingLatin1, (byte)'A' });
		var frame = TestBuilders.Id3v2.CreateCompressedFrame (
			TestConstants.FrameIds.Title,
			payload,
			Declared,
			TestConstants.Id3v2.Version4);
		var data = TestBuilders.Id3v2.CreateTag (TestConstants.Id3v2.Version4, frame);

		Id3v2Tag.Read (data);
		TagReadResult<Id3v2Tag> result = default;
		var allocated = Bounds.AllocatedBytes (() => result = Id3v2Tag.Read (data));

		Assert.IsTrue (result.IsSuccess);
		Assert.IsNull (result.Tag!.Title);
		Assert.IsTrue (allocated < 1024 * 1024, $"Read allocated {allocated} bytes");
	}

	[TestMethod]
	[DataRow (TestConstants.Id3v2.Version4)]
	[DataRow (TestConstants.Id3v2.Version3)]
	public void Read_CompressedFrame_NotZlib_DoesNotParsePayloadAsText (int version)
	{
		var text = Encoding.Latin1.GetBytes ("Not zlib text");
		var payload = new byte[1 + text.Length];
		payload[0] = TestConstants.Id3v2.EncodingLatin1;
		text.CopyTo (payload, 1);

		var frame = TestBuilders.Id3v2.CreateCompressedFrame (
			TestConstants.FrameIds.Title,
			payload,
			payload.Length,
			(byte)version);
		var data = TestBuilders.Id3v2.CreateTag ((byte)version, frame);

		var result = Id3v2Tag.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.IsNull (result.Tag!.Title);
	}

	// ===========================================================================
	// ID3v2.3/2.4 Frame Flags - Grouping Identity Tests
	// ===========================================================================

	[TestMethod]
	public void Read_V24FrameWithGroupingIdentity_ParsesCorrectly ()
	{
		// ID3v2.4 grouping: flag in byte 9, bit 6
		// 1-byte group identifier prepended to frame data
		var frameData = CreateFrameWithGroupingIdentity (
			TestConstants.FrameIds.Title,
			"Grouped Title",
			groupId: 0x42,
			TestConstants.Id3v2.Version4);

		var data = TestBuilders.Id3v2.CreateTag (TestConstants.Id3v2.Version4, frameData);

		var result = Id3v2Tag.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual ("Grouped Title", result.Tag!.Title);
	}

	[TestMethod]
	public void Read_V23FrameWithGroupingIdentity_ParsesCorrectly ()
	{
		// ID3v2.3 grouping: flag in byte 9, bit 5
		var frameData = CreateFrameWithGroupingIdentity (
			TestConstants.FrameIds.Artist,
			"Grouped Artist",
			groupId: 0x01,
			TestConstants.Id3v2.Version3);

		var data = TestBuilders.Id3v2.CreateTag (TestConstants.Id3v2.Version3, frameData);

		var result = Id3v2Tag.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual ("Grouped Artist", result.Tag!.Artist);
	}

	// ===========================================================================
	// Combined Flags Tests
	// ===========================================================================

	[TestMethod]
	public void Read_V24FrameWithDataLengthAndGrouping_ParsesCorrectly ()
	{
		// Both data length indicator and grouping identity set
		var frameData = CreateFrameWithMultipleFlags (
			TestConstants.FrameIds.Album,
			"Test Album",
			TestConstants.Id3v2.Version4,
			hasDataLengthIndicator: true,
			hasGroupingIdentity: true,
			groupId: 0x10);

		var data = TestBuilders.Id3v2.CreateTag (TestConstants.Id3v2.Version4, frameData);

		var result = Id3v2Tag.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual ("Test Album", result.Tag!.Album);
	}

	// ===========================================================================
	// Helper Methods
	// ===========================================================================

	static byte[] CreateFrameWithDataLengthIndicator (string frameId, string text, byte version)
	{
		var frameContent = TestBuilders.Id3v2.CreateTextFrameData (TextEncodingType.Latin1, text);

		// Data length indicator: 4-byte syncsafe integer representing original content size, flag bit 0
		return TestBuilders.Id3v2.CreateFrame (frameId, [.. Syncsafe.Encode (frameContent.Length), .. frameContent], version, 0, 0x01);
	}

	static byte[] CreateFrameWithPerFrameUnsync (string frameId, string text, byte version)
	{
		var frameContent = TestBuilders.Id3v2.CreateTextFrameData (TextEncodingType.Latin1, text);

		// Unsynchronization flag: bit 1 of the second flags byte
		return TestBuilders.Id3v2.CreateFrame (frameId, TestBuilders.Id3v2.ApplyUnsynchronization (frameContent), version, 0, 0x02);
	}

	static byte[] CreateCompressedFrame (string frameId, string text, byte version)
	{
		var frameContent = TestBuilders.Id3v2.CreateTextFrameData (TextEncodingType.Latin1, text);

		return TestBuilders.Id3v2.CreateCompressedFrame (frameId, TestBuilders.Id3v2.CompressZlib (frameContent), frameContent.Length, version);
	}

	static byte[] CreateFrameWithGroupingIdentity (string frameId, string text, byte groupId, byte version)
	{
		var frameContent = TestBuilders.Id3v2.CreateTextFrameData (TextEncodingType.Latin1, text);

		// Group identifier (1 byte) + content; grouping identity is bit 6 of the second flags byte in v2.4, bit 5 in v2.3
		var groupingFlag = version == TestConstants.Id3v2.Version4 ? (byte)0x40 : (byte)0x20;
		return TestBuilders.Id3v2.CreateFrame (frameId, [groupId, .. frameContent], version, 0, groupingFlag);
	}

	static byte[] CreateFrameWithMultipleFlags (
		string frameId,
		string text,
		byte version,
		bool hasDataLengthIndicator,
		bool hasGroupingIdentity,
		byte groupId = 0)
	{
		var frameContent = TestBuilders.Id3v2.CreateTextFrameData (TextEncodingType.Latin1, text);

		// Extra data before content
		var extraData = new List<byte> ();

		if (hasGroupingIdentity)
			extraData.Add (groupId);

		if (hasDataLengthIndicator)
			extraData.AddRange (Syncsafe.Encode (frameContent.Length));

		// Build flags byte
		byte flags = 0;
		if (hasDataLengthIndicator)
			flags |= 0x01; // Bit 0
		if (hasGroupingIdentity)
			flags |= 0x40; // Bit 6

		return TestBuilders.Id3v2.CreateFrame (frameId, [.. extraData, .. frameContent], version, 0, flags);
	}
}
