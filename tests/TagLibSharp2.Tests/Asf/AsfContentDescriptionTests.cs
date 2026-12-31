// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Text;
using TagLibSharp2.Asf;

namespace TagLibSharp2.Tests.Asf;

[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Asf")]
public class AsfContentDescriptionTests
{
	// ═══════════════════════════════════════════════════════════════
	// Parsing Tests
	// ═══════════════════════════════════════════════════════════════

	[TestMethod]
	public void Parse_ExtractsTitle ()
	{
		var data = CreateContentDescriptionData ("Test Title", null, null, null, null);

		var result = AsfContentDescription.Parse (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual ("Test Title", result.Value.Title);
	}

	[TestMethod]
	public void Parse_ExtractsAuthor ()
	{
		var data = CreateContentDescriptionData (null, "Test Artist", null, null, null);

		var result = AsfContentDescription.Parse (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual ("Test Artist", result.Value.Author);
	}

	[TestMethod]
	public void Parse_ExtractsCopyright ()
	{
		var data = CreateContentDescriptionData (null, null, "2025 Test", null, null);

		var result = AsfContentDescription.Parse (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual ("2025 Test", result.Value.Copyright);
	}

	[TestMethod]
	public void Parse_ExtractsDescription ()
	{
		var data = CreateContentDescriptionData (null, null, null, "A description", null);

		var result = AsfContentDescription.Parse (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual ("A description", result.Value.Description);
	}

	[TestMethod]
	public void Parse_ExtractsRating ()
	{
		var data = CreateContentDescriptionData (null, null, null, null, "5 stars");

		var result = AsfContentDescription.Parse (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual ("5 stars", result.Value.Rating);
	}

	[TestMethod]
	public void Parse_AllFields_ExtractsAll ()
	{
		var data = CreateContentDescriptionData (
			"My Title",
			"My Author",
			"Copyright 2025",
			"Track description",
			"Excellent");

		var result = AsfContentDescription.Parse (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual ("My Title", result.Value.Title);
		Assert.AreEqual ("My Author", result.Value.Author);
		Assert.AreEqual ("Copyright 2025", result.Value.Copyright);
		Assert.AreEqual ("Track description", result.Value.Description);
		Assert.AreEqual ("Excellent", result.Value.Rating);
	}

	[TestMethod]
	public void Parse_EmptyStrings_ReturnsEmpty ()
	{
		var data = CreateContentDescriptionData ("", "", "", "", "");

		var result = AsfContentDescription.Parse (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual ("", result.Value.Title);
		Assert.AreEqual ("", result.Value.Author);
		Assert.AreEqual ("", result.Value.Copyright);
		Assert.AreEqual ("", result.Value.Description);
		Assert.AreEqual ("", result.Value.Rating);
	}

	[TestMethod]
	public void Parse_Unicode_DecodesCorrectly ()
	{
		var data = CreateContentDescriptionData ("Café 中文", "日本語 Artist", null, null, null);

		var result = AsfContentDescription.Parse (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual ("Café 中文", result.Value.Title);
		Assert.AreEqual ("日本語 Artist", result.Value.Author);
	}

	[TestMethod]
	public void Parse_TruncatedInput_ReturnsFailure ()
	{
		// Only 8 bytes - not enough for 5 length fields (10 bytes minimum)
		var data = new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 };

		var result = AsfContentDescription.Parse (data);

		Assert.IsFalse (result.IsSuccess);
		Assert.IsNotNull (result.Error);
	}

	[TestMethod]
	public void Parse_LengthExceedsData_ReturnsFailure ()
	{
		// Claims title is 100 bytes but data is shorter
		var data = new byte[] {
			0x64, 0x00, // Title length = 100
			0x00, 0x00, // Author length = 0
			0x00, 0x00, // Copyright length = 0
			0x00, 0x00, // Description length = 0
			0x00, 0x00  // Rating length = 0
			// Missing 100 bytes of title data
		};

		var result = AsfContentDescription.Parse (data);

		Assert.IsFalse (result.IsSuccess);
	}

	// ═══════════════════════════════════════════════════════════════
	// Rendering Tests
	// ═══════════════════════════════════════════════════════════════

	[TestMethod]
	public void Render_AllFields_WritesCorrectFormat ()
	{
		var desc = new AsfContentDescription (
			"Title",
			"Author",
			"Copyright",
			"Description",
			"Rating");

		var rendered = desc.Render ();

		// Parse it back to verify
		var result = AsfContentDescription.Parse (rendered.Span);
		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual ("Title", result.Value.Title);
		Assert.AreEqual ("Author", result.Value.Author);
		Assert.AreEqual ("Copyright", result.Value.Copyright);
		Assert.AreEqual ("Description", result.Value.Description);
		Assert.AreEqual ("Rating", result.Value.Rating);
	}

	// The data of the Content Description Object ffmpeg 9.1 wrote for
	// `ffmpeg -f lavfi -i sine=duration=1 -c:a wmav2 -metadata title=Ti -metadata artist=Ar a.wma`, copied from
	// the file. ASF specification rev. 01.20.03 §3.10: five length WORDs (Title, Author, Copyright, Description,
	// Rating), then the five strings in that order, UTF-16LE, each length counting its terminator.
	static readonly byte[] FfmpegTiAr = [
		0x06, 0x00,                         // Title Length
		0x06, 0x00,                         // Author Length
		0x00, 0x00,                         // Copyright Length
		0x00, 0x00,                         // Description Length
		0x00, 0x00,                         // Rating Length
		0x54, 0x00, 0x69, 0x00, 0x00, 0x00, // T i, terminator
		0x41, 0x00, 0x72, 0x00, 0x00, 0x00, // A r, terminator
	];

	[TestMethod]
	public void Parse_TheObjectFfmpegWrote_ReadsTitleAndAuthor ()
	{
		var result = AsfContentDescription.Parse (FfmpegTiAr);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual ("Ti", result.Value.Title);
		Assert.AreEqual ("Ar", result.Value.Author);
		Assert.AreEqual ("", result.Value.Copyright);
		Assert.AreEqual ("", result.Value.Description);
		Assert.AreEqual ("", result.Value.Rating);
		Assert.AreEqual (FfmpegTiAr.Length, result.BytesConsumed);
	}

	[TestMethod]
	public void Render_AllFields_WritesFiveLengthsThenFiveTerminatedStrings ()
	{
		var desc = new AsfContentDescription ("Title", "Author", "Copyright", "Description", "Rating");

		var rendered = desc.Render ();

		// §3.10. Each length is two bytes a character plus the two-byte terminator: Title 5 characters, 12 bytes;
		// Author 6, 14; Copyright 9, 20; Description 11, 24; Rating 6, 14.
		byte[] expected = [
			12, 0, 14, 0, 20, 0, 24, 0, 14, 0,
			.. Encoding.Unicode.GetBytes ("Title\0Author\0Copyright\0Description\0Rating\0"),
		];
		CollectionAssert.AreEqual (expected, rendered.ToArray ());
	}

	[TestMethod]
	public void Render_Ti_WritesItsLengthAndItsTerminator ()
	{
		var rendered = new AsfContentDescription ("Ti", "Ar", "Co", "De", "Ra").Render ();

		byte[] expected = [
			0x06, 0x00, 0x06, 0x00, 0x06, 0x00, 0x06, 0x00, 0x06, 0x00,
			0x54, 0x00, 0x69, 0x00, 0x00, 0x00, // T i, terminator
			0x41, 0x00, 0x72, 0x00, 0x00, 0x00, // A r
			0x43, 0x00, 0x6F, 0x00, 0x00, 0x00, // C o
			0x44, 0x00, 0x65, 0x00, 0x00, 0x00, // D e
			0x52, 0x00, 0x61, 0x00, 0x00, 0x00, // R a
		];
		CollectionAssert.AreEqual (expected, rendered.ToArray ());
	}

	[TestMethod]
	public void Render_EmptyFields_WritesZeroLengths ()
	{
		var desc = new AsfContentDescription ("", "", "", "", "");

		var rendered = desc.Render ();

		// First 10 bytes should be lengths (all zero or just null terminators)
		Assert.IsTrue (rendered.Length >= 10);

		// Parse back
		var result = AsfContentDescription.Parse (rendered.Span);
		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual ("", result.Value.Title);
	}

	[TestMethod]
	public void RoundTrip_PreservesAllFields ()
	{
		var original = new AsfContentDescription (
			"Test Title 中文",
			"Test Author",
			"© 2025",
			"A longer description with special chars: ñ é ü",
			"★★★★★");

		var rendered = original.Render ();
		var parsed = AsfContentDescription.Parse (rendered.Span);

		Assert.IsTrue (parsed.IsSuccess);
		Assert.AreEqual (original.Title, parsed.Value.Title);
		Assert.AreEqual (original.Author, parsed.Value.Author);
		Assert.AreEqual (original.Copyright, parsed.Value.Copyright);
		Assert.AreEqual (original.Description, parsed.Value.Description);
		Assert.AreEqual (original.Rating, parsed.Value.Rating);
	}

	// ═══════════════════════════════════════════════════════════════
	// Helper Methods
	// ═══════════════════════════════════════════════════════════════

	static byte[] CreateContentDescriptionData (
		string? title,
		string? author,
		string? copyright,
		string? description,
		string? rating) =>
		AsfTestBuilder.CreateContentDescriptionObject (title, author, copyright, description, rating)[24..]; // Skip GUID+size
}
