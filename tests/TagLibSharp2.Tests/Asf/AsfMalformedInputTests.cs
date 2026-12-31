// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Asf;

namespace TagLibSharp2.Tests.Asf;

[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Asf")]
[TestCategory ("Security")]
public class AsfMalformedInputTests
{
	// ═══════════════════════════════════════════════════════════════
	// Empty/Minimal Input Tests
	// ═══════════════════════════════════════════════════════════════

	[TestMethod]
	public void EmptyInput_ReturnsFailure ()
	{
		var result = AsfFile.Read ([]);

		Assert.IsFalse (result.IsSuccess);
		Assert.IsNotNull (result.Error);
	}

	[TestMethod]
	public void TruncatedGuid_ReturnsFailure ()
	{
		// Only 10 bytes - not enough for a GUID (16 bytes)
		var data = new byte[10];
		AsfGuids.HeaderObject.Render ().Span.Slice (0, 10).CopyTo (data);

		var result = AsfFile.Read (data);

		Assert.IsFalse (result.IsSuccess);
	}

	[TestMethod]
	public void TruncatedHeader_ReturnsFailure ()
	{
		// Full GUID but not enough for header size field
		var data = new byte[20];
		AsfGuids.HeaderObject.Render ().Span.CopyTo (data);

		var result = AsfFile.Read (data);

		Assert.IsFalse (result.IsSuccess);
	}

	// ═══════════════════════════════════════════════════════════════
	// Size Overflow Tests
	// ═══════════════════════════════════════════════════════════════

	[TestMethod]
	public void HeaderSizeExceedsFileSize_ReturnsFailure ()
	{
		// Header claims to be 1GB but file is only 50 bytes
		var data = new byte[50];
		AsfGuids.HeaderObject.Render ().Span.CopyTo (data);
		// Write a huge size (1GB) at offset 16
		BitConverter.GetBytes (0x40000000UL).CopyTo (data, 16);

		var result = AsfFile.Read (data);

		Assert.IsFalse (result.IsSuccess);
	}

	[TestMethod]
	public void ObjectSizeExceedsRemaining_StopsParsing ()
	{
		// The builder's header holds File Properties (104 bytes, at offset 30), Stream Properties (at 134) and the
		// Content Description. The second object's size is made larger than the file.
		var data = AsfTestBuilder.CreateMinimalWma (title: "After", durationMs: 2500);
		BinaryPrimitives.WriteUInt64LittleEndian (data.AsSpan (134 + 16), 0x7FFFFFFF);

		var result = AsfFile.Read (data);

		// The object before the bad one is read, and the one after it is not reached.
		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (TimeSpan.FromMilliseconds (2500), result.File!.Properties.Duration, "File Properties, before the bad object");
		Assert.AreEqual (0, result.File.Properties.SampleRate, "Stream Properties, the bad object");
		Assert.IsNull (result.File.Tag.Title, "Content Description, after the bad object");
	}

	// ═══════════════════════════════════════════════════════════════
	// Descriptor Count Overflow Tests
	// ═══════════════════════════════════════════════════════════════

	[TestMethod]
	public void DescriptorCountWithNoDescriptors_ReturnsFailure ()
	{
		// The Content Descriptors Count is a WORD (ASF specification §3.11): the largest count, and no descriptor.
		var result = AsfExtendedContentDescription.Parse ([0xFF, 0xFF]);

		Assert.IsFalse (result.IsSuccess);
		Assert.AreEqual ("Truncated at descriptor 0 name length", result.Error);
	}

	[TestMethod]
	public void DescriptorNameLongerThanTheData_ReturnsFailure ()
	{
		// Count 0xCA00 (little-endian 00 CA), then a Descriptor Name Length of 0x3B9A (9A 3B) and no name.
		var result = AsfExtendedContentDescription.Parse ([0x00, 0xCA, 0x9A, 0x3B]);

		Assert.IsFalse (result.IsSuccess);
		Assert.AreEqual ("Truncated at descriptor 0 name", result.Error);
	}

	[TestMethod]
	public void DescriptorNameCutShort_ReturnsFailure ()
	{
		// One descriptor whose name is declared as 16 bytes, of which 2 are present.
		var result = AsfExtendedContentDescription.Parse ([0x01, 0x00, 0x10, 0x00, 0x41, 0x00]);

		Assert.IsFalse (result.IsSuccess);
		Assert.AreEqual ("Truncated at descriptor 0 name", result.Error);
	}

	// ═══════════════════════════════════════════════════════════════
	// Invalid Encoding Tests
	// ═══════════════════════════════════════════════════════════════

	[TestMethod]
	public void InvalidUtf16_DoesNotCrash ()
	{
		// Create content description with odd-length string (invalid UTF-16)
		using var ms = new MemoryStream ();

		// String lengths (all 5 fixed fields)
		ms.Write ([0x03, 0x00], 0, 2); // Title: 3 bytes (invalid - not even), a little-endian WORD
		ms.Write (BitConverter.GetBytes ((ushort)0), 0, 2); // Author
		ms.Write (BitConverter.GetBytes ((ushort)0), 0, 2); // Copyright
		ms.Write (BitConverter.GetBytes ((ushort)0), 0, 2); // Description
		ms.Write (BitConverter.GetBytes ((ushort)0), 0, 2); // Rating

		// Invalid UTF-16 data (odd bytes)
		ms.WriteByte (0x41);
		ms.WriteByte (0x00);
		ms.WriteByte (0x42); // Orphan byte

		var result = AsfContentDescription.Parse (ms.ToArray ());

		// The whole code unit is read and the orphan byte becomes U+FFFD, the Unicode replacement character.
		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual ("A\uFFFD", result.Value.Title);
	}

	[TestMethod]
	public void StringLengthExceedsData_ReturnsFailure ()
	{
		// Content description claims title length of 1000 but only has 10 bytes
		using var ms = new MemoryStream ();

		// String lengths
		ms.Write (BitConverter.GetBytes ((ushort)1000), 0, 2); // Title: claims 1000 bytes
		ms.Write (BitConverter.GetBytes ((ushort)0), 0, 2);
		ms.Write (BitConverter.GetBytes ((ushort)0), 0, 2);
		ms.Write (BitConverter.GetBytes ((ushort)0), 0, 2);
		ms.Write (BitConverter.GetBytes ((ushort)0), 0, 2);

		// Only 10 bytes of actual data
		for (int i = 0; i < 10; i++)
			ms.WriteByte (0x41);

		var result = AsfContentDescription.Parse (ms.ToArray ());

		// Should fail gracefully
		Assert.IsFalse (result.IsSuccess);
	}

	// ═══════════════════════════════════════════════════════════════
	// Random/Fuzz Tests
	// ═══════════════════════════════════════════════════════════════

	[TestMethod]
	public void RandomData_DoesNotCrash ()
	{
		var random = new Random (42); // Fixed seed for reproducibility

		for (int i = 0; i < 100; i++) {
			var data = new byte[random.Next (1, 1000)];
			random.NextBytes (data);

			// This should not throw - just return failure
			var result = AsfFile.Read (data);
			Assert.IsNotNull (result);
		}
	}

	[TestMethod]
	public void RandomDataWithAsfHeader_DoesNotCrash ()
	{
		var random = new Random (123);

		for (int i = 0; i < 100; i++) {
			var data = new byte[random.Next (30, 500)];
			random.NextBytes (data);

			// Put valid ASF header GUID at start
			AsfGuids.HeaderObject.Render ().Span.CopyTo (data);
			// Put some size that fits
			BitConverter.GetBytes ((ulong)data.Length).CopyTo (data, 16);

			// This should not throw
			var result = AsfFile.Read (data);
			Assert.IsNotNull (result);
		}
	}

	// ═══════════════════════════════════════════════════════════════
	// Boundary Tests
	// ═══════════════════════════════════════════════════════════════

	[TestMethod]
	public void ExactMinimumSize_Parses ()
	{
		// Create exactly 30-byte minimum header
		var data = new byte[30];
		AsfGuids.HeaderObject.Render ().Span.CopyTo (data);
		BitConverter.GetBytes (30UL).CopyTo (data, 16); // Size
		BitConverter.GetBytes (0U).CopyTo (data, 24);   // Child count
		data[28] = 0x01; // Reserved
		data[29] = 0x02;

		var result = AsfFile.Read (data);

		// Should succeed with empty tag
		Assert.IsTrue (result.IsSuccess);
	}

	[TestMethod]
	public void ZeroChildCount_ReturnsEmptyTag ()
	{
		var data = new byte[30];
		AsfGuids.HeaderObject.Render ().Span.CopyTo (data);
		BitConverter.GetBytes (30UL).CopyTo (data, 16);
		BitConverter.GetBytes (0U).CopyTo (data, 24); // Zero children

		var result = AsfFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.IsTrue (result.File!.Tag.IsEmpty);
	}

	// A header child that is only its 24-byte header may end the data: the walk reads it (the twin of #189's 27-byte
	// Ogg page). One byte less and it does not fit.
	[TestMethod]
	[DataRow (76L, true)]
	[DataRow (77L, false)]
	[DataRow (99L, false)]
	public void HeaderWalk_ReadsAnObjectThatEndsTheData (long offset, bool more) =>
		Assert.AreEqual (more, AsfFile.MoreObjects (offset, 100));
}
