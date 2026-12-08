// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Ogg;

namespace TagLibSharp2.Tests.Ogg;

[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Ogg")]
public class OggPageTests
{
	[TestMethod]
	public void Read_ValidPage_ParsesHeader ()
	{
		var data = BuildSimpleOggPage (
			flags: OggPageFlags.None,
			granulePosition: 0,
			serialNumber: 12345,
			sequenceNumber: 0,
			segmentData: new byte[] { 0x01, 0x02, 0x03, 0x04 });

		var result = OggPage.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual ((byte)0, result.Page.Version);
		Assert.AreEqual (OggPageFlags.None, result.Page.Flags);
		Assert.AreEqual (0UL, result.Page.GranulePosition);
		Assert.AreEqual (12345U, result.Page.SerialNumber);
		Assert.AreEqual (0U, result.Page.SequenceNumber);
	}

	[TestMethod]
	public void Read_BeginOfStream_ParsesFlag ()
	{
		var data = BuildSimpleOggPage (
			flags: OggPageFlags.BeginOfStream,
			granulePosition: 0,
			serialNumber: 1,
			sequenceNumber: 0,
			segmentData: new byte[] { 0x01 });

		var result = OggPage.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.IsTrue (result.Page.IsBeginOfStream);
		Assert.IsFalse (result.Page.IsEndOfStream);
		Assert.IsFalse (result.Page.IsContinuation);
	}

	[TestMethod]
	public void Read_EndOfStream_ParsesFlag ()
	{
		var data = BuildSimpleOggPage (
			flags: OggPageFlags.EndOfStream,
			granulePosition: 44100,
			serialNumber: 1,
			sequenceNumber: 5,
			segmentData: new byte[] { 0xFF });

		var result = OggPage.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.IsTrue (result.Page.IsEndOfStream);
		Assert.IsFalse (result.Page.IsBeginOfStream);
	}

	[TestMethod]
	public void Read_Continuation_ParsesFlag ()
	{
		var data = BuildSimpleOggPage (
			flags: OggPageFlags.Continuation,
			granulePosition: 0,
			serialNumber: 1,
			sequenceNumber: 1,
			segmentData: new byte[] { 0x00 });

		var result = OggPage.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.IsTrue (result.Page.IsContinuation);
	}

	[TestMethod]
	public void Read_InvalidMagic_ReturnsFailure ()
	{
		// Need at least 27 bytes to pass the length check and reach the magic check
		var data = new byte[OggPage.MinHeaderSize];

		var result = OggPage.Read (data);

		Assert.IsFalse (result.IsSuccess);
		Assert.Contains ("OggS", result.Error!);
	}

	[TestMethod]
	public void Read_TooShort_ReturnsFailure ()
	{
		var data = new byte[] { 0x4F, 0x67, 0x67, 0x53 }; // Just "OggS"

		var result = OggPage.Read (data);

		Assert.IsFalse (result.IsSuccess);
	}

	[TestMethod]
	public void Read_GranulePosition_ParsesCorrectly ()
	{
		var data = BuildSimpleOggPage (
			flags: OggPageFlags.None,
			granulePosition: 0x123456789ABCDEF0,
			serialNumber: 1,
			sequenceNumber: 0,
			segmentData: new byte[] { 0x00 });

		var result = OggPage.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (0x123456789ABCDEF0UL, result.Page.GranulePosition);
	}

	[TestMethod]
	public void Read_MultipleSegments_ParsesData ()
	{
		// Build page with multiple segments
		var segmentData = new byte[300]; // More than one segment (max segment is 255)
		for (var i = 0; i < 300; i++)
			segmentData[i] = (byte)(i % 256);

		var data = BuildOggPageWithData (segmentData);

		var result = OggPage.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (300, result.Page.Data.Length);
	}

	[TestMethod]
	public void BytesConsumed_ReturnsCorrectSize ()
	{
		var segmentData = new byte[] { 0x01, 0x02, 0x03 };
		var data = BuildSimpleOggPage (
			flags: OggPageFlags.None,
			granulePosition: 0,
			serialNumber: 1,
			sequenceNumber: 0,
			segmentData: segmentData);

		var result = OggPage.Read (data);

		Assert.IsTrue (result.IsSuccess);
		// Header (27) + segment table (1 entry) + data (3) = 31
		Assert.AreEqual (31, result.BytesConsumed);
	}


	// One packet in one page with the CRC left zero (validation is skipped in the basic tests).
	static byte[] BuildSimpleOggPage (OggPageFlags flags, ulong granulePosition, uint serialNumber,
		uint sequenceNumber, byte[] segmentData) =>
		TestBuilders.Ogg.CreatePage (segmentData, sequenceNumber, flags, serialNumber, calculateCrc: false, granulePosition: granulePosition);

	// A page of 300 bytes or so, one lacing value for every 255 bytes the data holds.
	static byte[] BuildOggPageWithData (byte[] data) =>
		TestBuilders.Ogg.CreatePage (data, 0, OggPageFlags.None, calculateCrc: false,
			segmentTable: TestBuilders.Ogg.CreateSegmentTable (data.Length, packetEnds: false));

	[TestMethod]
	public void Read_ValidCrc_Succeeds ()
	{
		// Build a page with correct CRC
		var segmentData = new byte[] { 0x01, 0x02, 0x03, 0x04 };
		var data = BuildSimpleOggPageWithCrc (
			flags: OggPageFlags.None,
			granulePosition: 0,
			serialNumber: 12345,
			sequenceNumber: 0,
			segmentData: segmentData);

		var result = OggPage.Read (data, validateCrc: true);

		Assert.IsTrue (result.IsSuccess);
	}

	[TestMethod]
	public void Read_InvalidCrc_ReturnsFailure ()
	{
		// Build a page and corrupt the CRC
		var data = BuildSimpleOggPage (
			flags: OggPageFlags.None,
			granulePosition: 0,
			serialNumber: 12345,
			sequenceNumber: 0,
			segmentData: new byte[] { 0x01, 0x02 });

		// Corrupt the CRC bytes (positions 22-25)
		data[22] = 0xFF;
		data[23] = 0xFF;
		data[24] = 0xFF;
		data[25] = 0xFF;

		var result = OggPage.Read (data, validateCrc: true);

		Assert.IsFalse (result.IsSuccess);
		Assert.Contains ("CRC", result.Error!, StringComparison.OrdinalIgnoreCase);
	}

	[TestMethod]
	public void Read_CrcValidationDisabled_IgnoresInvalidCrc ()
	{
		var data = BuildSimpleOggPage (
			flags: OggPageFlags.None,
			granulePosition: 0,
			serialNumber: 12345,
			sequenceNumber: 0,
			segmentData: new byte[] { 0x01, 0x02 });

		// Corrupt the CRC
		data[22] = 0xFF;

		// Default is validateCrc: false
		var result = OggPage.Read (data);

		Assert.IsTrue (result.IsSuccess);
	}

	static byte[] BuildSimpleOggPageWithCrc (OggPageFlags flags, ulong granulePosition, uint serialNumber,
		uint sequenceNumber, byte[] segmentData) =>
		TestBuilders.Ogg.CreatePage (segmentData, sequenceNumber, flags, serialNumber, granulePosition: granulePosition);

}
