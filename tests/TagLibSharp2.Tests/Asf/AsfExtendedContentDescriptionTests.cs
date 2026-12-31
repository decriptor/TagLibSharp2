// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Asf;

namespace TagLibSharp2.Tests.Asf;

[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Asf")]
public class AsfExtendedContentDescriptionTests
{
	// ═══════════════════════════════════════════════════════════════
	// Parsing Tests
	// ═══════════════════════════════════════════════════════════════

	[TestMethod]
	public void Parse_EmptyDescriptors_ReturnsEmptyList ()
	{
		// Just descriptor count = 0
		var data = new byte[] { 0x00, 0x00 };

		var result = AsfExtendedContentDescription.Parse (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (0, result.Value.Descriptors.Count);
	}

	[TestMethod]
	public void Parse_SingleStringDescriptor_ExtractsCorrectly ()
	{
		var data = AsfTestBuilder.CreateExtendedContentDescriptionData (
			AsfDescriptor.CreateString ("WM/AlbumTitle", "Test Album"));

		var result = AsfExtendedContentDescription.Parse (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (1, result.Value.Descriptors.Count);
		Assert.AreEqual ("WM/AlbumTitle", result.Value.Descriptors[0].Name);
		Assert.AreEqual ("Test Album", result.Value.Descriptors[0].StringValue);
	}

	[TestMethod]
	public void Parse_SingleDwordDescriptor_ExtractsCorrectly ()
	{
		var data = AsfTestBuilder.CreateExtendedContentDescriptionData (
			AsfDescriptor.CreateDword ("WM/TrackNumber", 5));

		var result = AsfExtendedContentDescription.Parse (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (1, result.Value.Descriptors.Count);
		Assert.AreEqual ("WM/TrackNumber", result.Value.Descriptors[0].Name);
		Assert.AreEqual (5u, result.Value.Descriptors[0].DwordValue);
	}

	[TestMethod]
	public void Parse_SingleQwordDescriptor_ExtractsCorrectly ()
	{
		var data = AsfTestBuilder.CreateExtendedContentDescriptionData (
			AsfDescriptor.CreateQword ("WM/Duration", 123456789UL));

		var result = AsfExtendedContentDescription.Parse (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (1, result.Value.Descriptors.Count);
		Assert.AreEqual ("WM/Duration", result.Value.Descriptors[0].Name);
		Assert.AreEqual (123456789UL, result.Value.Descriptors[0].QwordValue);
	}

	[TestMethod]
	public void Parse_SingleBoolDescriptor_ExtractsCorrectly ()
	{
		var data = AsfTestBuilder.CreateExtendedContentDescriptionData (
			AsfDescriptor.CreateBool ("WM/IsCompilation", true));

		var result = AsfExtendedContentDescription.Parse (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (1, result.Value.Descriptors.Count);
		Assert.AreEqual ("WM/IsCompilation", result.Value.Descriptors[0].Name);
		Assert.AreEqual (true, result.Value.Descriptors[0].BoolValue);
	}

	[TestMethod]
	public void Parse_SingleBinaryDescriptor_ExtractsCorrectly ()
	{
		var pictureData = new byte[] { 0x89, 0x50, 0x4E, 0x47 }; // PNG magic
		var data = AsfTestBuilder.CreateExtendedContentDescriptionData (
			AsfDescriptor.CreateBinary ("WM/Picture", pictureData));

		var result = AsfExtendedContentDescription.Parse (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (1, result.Value.Descriptors.Count);
		Assert.AreEqual ("WM/Picture", result.Value.Descriptors[0].Name);
		CollectionAssert.AreEqual (pictureData, result.Value.Descriptors[0].BinaryValue!.Value.ToArray ());
	}

	// The data of an Extended Content Description Object holding one descriptor of each value type, written out from
	// ASF specification rev. 01.20.03 §3.11: Descriptor Value Data Type 0 is a Unicode string, 1 a BYTE array, 2 a
	// BOOL (32 bits in this object), 3 a DWORD, 4 a QWORD, 5 a WORD. With these bytes as the object of a WMA that
	// ffmpeg 9.1 wrote, ffprobe 9.1 prints TAG:S=a, TAG:F=1, TAG:D=300, TAG:Q=72623859790382856, TAG:W=4660, and
	// MediaInfo 26.12 prints S: a, B: (Binary), F: Yes, D: 300, Q: 72623859790382856, W: 4660.
	static readonly byte[] EveryValueType = [
		0x06, 0x00,                                     // Content Descriptors Count
		0x04, 0x00, 0x53, 0x00, 0x00, 0x00,             // name length 4, "S"
		0x00, 0x00, 0x04, 0x00,                         // type 0 Unicode string, value length 4
		0x61, 0x00, 0x00, 0x00,                         // "a", terminator
		0x04, 0x00, 0x42, 0x00, 0x00, 0x00,             // "B"
		0x01, 0x00, 0x02, 0x00,                         // type 1 BYTE array, value length 2
		0xDE, 0xAD,
		0x04, 0x00, 0x46, 0x00, 0x00, 0x00,             // "F"
		0x02, 0x00, 0x04, 0x00,                         // type 2 BOOL, value length 4
		0x01, 0x00, 0x00, 0x00,                         // true
		0x04, 0x00, 0x44, 0x00, 0x00, 0x00,             // "D"
		0x03, 0x00, 0x04, 0x00,                         // type 3 DWORD, value length 4
		0x2C, 0x01, 0x00, 0x00,                         // 300
		0x04, 0x00, 0x51, 0x00, 0x00, 0x00,             // "Q"
		0x04, 0x00, 0x08, 0x00,                         // type 4 QWORD, value length 8
		0x08, 0x07, 0x06, 0x05, 0x04, 0x03, 0x02, 0x01, // 0x0102030405060708 = 72623859790382856
		0x04, 0x00, 0x57, 0x00, 0x00, 0x00,             // "W"
		0x05, 0x00, 0x02, 0x00,                         // type 5 WORD, value length 2
		0x34, 0x12,                                     // 0x1234 = 4660
	];

	[TestMethod]
	public void Parse_EveryValueType_ReadsEachByItsTypeCode ()
	{
		var result = AsfExtendedContentDescription.Parse (EveryValueType);

		Assert.IsTrue (result.IsSuccess, result.Error);
		var d = result.Value.Descriptors;
		Assert.AreEqual ("S,B,F,D,Q,W", string.Join (",", d.Select (x => x.Name)));
		Assert.AreEqual (AsfAttributeType.UnicodeString, d[0].Type);
		Assert.AreEqual ("a", d[0].StringValue);
		Assert.AreEqual (AsfAttributeType.Binary, d[1].Type);
		CollectionAssert.AreEqual (new byte[] { 0xDE, 0xAD }, d[1].BinaryValue!.Value.ToArray ());
		Assert.AreEqual (AsfAttributeType.Bool, d[2].Type);
		Assert.AreEqual (true, d[2].BoolValue);
		Assert.AreEqual (AsfAttributeType.Dword, d[3].Type);
		Assert.AreEqual (300u, d[3].DwordValue);
		Assert.AreEqual (AsfAttributeType.Qword, d[4].Type);
		Assert.AreEqual (72623859790382856UL, d[4].QwordValue);
		Assert.AreEqual (AsfAttributeType.Word, d[5].Type);
		Assert.AreEqual ((ushort)4660, d[5].WordValue);
		Assert.AreEqual (EveryValueType.Length, result.BytesConsumed);
	}

	[TestMethod]
	public void Render_EveryValueType_WritesItsTypeCodeAndValue ()
	{
		var ext = new AsfExtendedContentDescription ([
			AsfDescriptor.CreateString ("S", "a"),
			AsfDescriptor.CreateBinary ("B", [0xDE, 0xAD]),
			AsfDescriptor.CreateBool ("F", true),
			AsfDescriptor.CreateDword ("D", 300),
			AsfDescriptor.CreateQword ("Q", 72623859790382856UL),
			AsfDescriptor.CreateWord ("W", 4660),
		]);

		CollectionAssert.AreEqual (EveryValueType, ext.Render ().ToArray ());
	}

	[TestMethod]
	public void Parse_MultipleDescriptors_ExtractsAll ()
	{
		var data = AsfTestBuilder.CreateExtendedContentDescriptionData (
			AsfDescriptor.CreateString ("WM/AlbumTitle", "My Album"),
			AsfDescriptor.CreateString ("WM/Genre", "Rock"),
			AsfDescriptor.CreateDword ("WM/TrackNumber", 3),
			AsfDescriptor.CreateString ("WM/Year", "2025"));

		var result = AsfExtendedContentDescription.Parse (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (4, result.Value.Descriptors.Count);
		Assert.AreEqual ("My Album", result.Value.Descriptors[0].StringValue);
		Assert.AreEqual ("Rock", result.Value.Descriptors[1].StringValue);
		Assert.AreEqual (3u, result.Value.Descriptors[2].DwordValue);
		Assert.AreEqual ("2025", result.Value.Descriptors[3].StringValue);
	}

	[TestMethod]
	public void Parse_UnicodeNames_DecodesCorrectly ()
	{
		var data = AsfTestBuilder.CreateExtendedContentDescriptionData (
			AsfDescriptor.CreateString ("日本語/タイトル", "Value"));

		var result = AsfExtendedContentDescription.Parse (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual ("日本語/タイトル", result.Value.Descriptors[0].Name);
	}

	[TestMethod]
	public void Parse_UnicodeValues_DecodesCorrectly ()
	{
		var data = AsfTestBuilder.CreateExtendedContentDescriptionData (
			AsfDescriptor.CreateString ("WM/AlbumTitle", "Café 中文 日本語"));

		var result = AsfExtendedContentDescription.Parse (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual ("Café 中文 日本語", result.Value.Descriptors[0].StringValue);
	}

	[TestMethod]
	public void Parse_TruncatedInput_ReturnsFailure ()
	{
		// Claims 1 descriptor but has no data for it
		var data = new byte[] { 0x01, 0x00 };

		var result = AsfExtendedContentDescription.Parse (data);

		Assert.IsFalse (result.IsSuccess);
		Assert.IsNotNull (result.Error);
	}

	[TestMethod]
	public void Parse_EmptyInput_ReturnsFailure ()
	{
		var result = AsfExtendedContentDescription.Parse (ReadOnlySpan<byte>.Empty);

		Assert.IsFalse (result.IsSuccess);
	}

	// ═══════════════════════════════════════════════════════════════
	// Lookup Tests
	// ═══════════════════════════════════════════════════════════════

	[TestMethod]
	public void GetDescriptor_ExistingName_ReturnsDescriptor ()
	{
		var data = AsfTestBuilder.CreateExtendedContentDescriptionData (
			AsfDescriptor.CreateString ("WM/AlbumTitle", "Test Album"));

		var result = AsfExtendedContentDescription.Parse (data);
		var desc = result.Value.GetDescriptor ("WM/AlbumTitle");

		Assert.IsNotNull (desc);
		Assert.AreEqual ("Test Album", desc.StringValue);
	}

	[TestMethod]
	public void GetDescriptor_NonExistingName_ReturnsNull ()
	{
		var data = AsfTestBuilder.CreateExtendedContentDescriptionData (
			AsfDescriptor.CreateString ("WM/AlbumTitle", "Test Album"));

		var result = AsfExtendedContentDescription.Parse (data);
		var desc = result.Value.GetDescriptor ("WM/Genre");

		Assert.IsNull (desc);
	}

	[TestMethod]
	public void GetDescriptor_CaseInsensitive_Matches ()
	{
		var data = AsfTestBuilder.CreateExtendedContentDescriptionData (
			AsfDescriptor.CreateString ("WM/AlbumTitle", "Test Album"));

		var result = AsfExtendedContentDescription.Parse (data);
		var desc = result.Value.GetDescriptor ("wm/albumtitle");

		Assert.IsNotNull (desc);
		Assert.AreEqual ("Test Album", desc.StringValue);
	}

	// ═══════════════════════════════════════════════════════════════
	// Rendering Tests
	// ═══════════════════════════════════════════════════════════════

	[TestMethod]
	public void Render_EmptyDescriptors_WritesZeroCount ()
	{
		var ext = new AsfExtendedContentDescription ([]);

		var rendered = ext.Render ();

		Assert.AreEqual (2, rendered.Length);
		Assert.AreEqual (0, rendered.Span[0]);
		Assert.AreEqual (0, rendered.Span[1]);
	}

	[TestMethod]
	public void RoundTrip_SingleDescriptor_Preserves ()
	{
		var original = new AsfExtendedContentDescription ([
			AsfDescriptor.CreateString ("WM/AlbumTitle", "Test Album")
		]);

		var rendered = original.Render ();
		var parsed = AsfExtendedContentDescription.Parse (rendered.Span);

		Assert.IsTrue (parsed.IsSuccess);
		Assert.AreEqual (1, parsed.Value.Descriptors.Count);
		Assert.AreEqual ("WM/AlbumTitle", parsed.Value.Descriptors[0].Name);
		Assert.AreEqual ("Test Album", parsed.Value.Descriptors[0].StringValue);
	}

	[TestMethod]
	public void RoundTrip_MultipleDescriptors_PreservesAll ()
	{
		var original = new AsfExtendedContentDescription ([
			AsfDescriptor.CreateString ("WM/AlbumTitle", "Test Album"),
			AsfDescriptor.CreateString ("WM/Genre", "Rock"),
			AsfDescriptor.CreateDword ("WM/TrackNumber", 5),
			AsfDescriptor.CreateBool ("WM/IsCompilation", true),
			AsfDescriptor.CreateQword ("Duration", 180000000UL)
		]);

		var rendered = original.Render ();
		var parsed = AsfExtendedContentDescription.Parse (rendered.Span);

		Assert.IsTrue (parsed.IsSuccess);
		Assert.AreEqual (5, parsed.Value.Descriptors.Count);
		Assert.AreEqual ("Test Album", parsed.Value.Descriptors[0].StringValue);
		Assert.AreEqual ("Rock", parsed.Value.Descriptors[1].StringValue);
		Assert.AreEqual (5u, parsed.Value.Descriptors[2].DwordValue);
		Assert.AreEqual (true, parsed.Value.Descriptors[3].BoolValue);
		Assert.AreEqual (180000000UL, parsed.Value.Descriptors[4].QwordValue);
	}
}
