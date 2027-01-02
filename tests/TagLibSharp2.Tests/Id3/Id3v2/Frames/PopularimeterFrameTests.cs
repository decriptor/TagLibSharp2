// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Id3.Id3v2.Frames;

namespace TagLibSharp2.Tests.Id3.Id3v2.Frames;

[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Id3")]
public class PopularimeterFrameTests
{
	[TestMethod]
	public void Constructor_DefaultValues_HasCorrectDefaults ()
	{
		var frame = new PopularimeterFrame ("user@example.com");

		Assert.AreEqual ("user@example.com", frame.Email);
		Assert.AreEqual ((byte)0, frame.Rating);
		Assert.AreEqual (0UL, frame.PlayCount);
	}

	[TestMethod]
	public void Constructor_AllValues_StoresCorrectly ()
	{
		var frame = new PopularimeterFrame ("test@test.com", 196, 42);

		Assert.AreEqual ("test@test.com", frame.Email);
		Assert.AreEqual ((byte)196, frame.Rating);
		Assert.AreEqual (42UL, frame.PlayCount);
	}

	[TestMethod]
	public void FrameId_ReturnsPOPM ()
	{
		Assert.AreEqual ("POPM", PopularimeterFrame.FrameId);
	}

	[TestMethod]
	public void Read_SimpleFrame_ParsesCorrectly ()
	{
		// POPM: email(null-term) + rating(1) + counter(variable)
		var data = TestBuilders.Id3v2.CreatePopularimeterBody ("user@example.com", 128, 100);

		var result = PopularimeterFrame.Read (data, Id3v2Version.V24);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual ("user@example.com", result.Frame!.Email);
		Assert.AreEqual ((byte)128, result.Frame.Rating);
		Assert.AreEqual (100UL, result.Frame.PlayCount);
	}

	[TestMethod]
	public void Read_FiveStarRating_ParsesCorrectly ()
	{
		// 255 = 5 stars (max rating)
		var data = TestBuilders.Id3v2.CreatePopularimeterBody ("foobar@example.com", 255, 9999);

		var result = PopularimeterFrame.Read (data, Id3v2Version.V24);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual ((byte)255, result.Frame!.Rating);
		Assert.AreEqual (9999UL, result.Frame.PlayCount);
	}

	[TestMethod]
	public void Read_ZeroRating_ParsesCorrectly ()
	{
		// 0 = unknown/not rated
		var data = TestBuilders.Id3v2.CreatePopularimeterBody ("nobody@nobody.com", 0, 0);

		var result = PopularimeterFrame.Read (data, Id3v2Version.V24);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual ((byte)0, result.Frame!.Rating);
		Assert.AreEqual (0UL, result.Frame.PlayCount);
	}

	[TestMethod]
	public void Read_LargePlayCount_ParsesCorrectly ()
	{
		// Counter can be 4+ bytes - test large value
		var data = TestBuilders.Id3v2.CreatePopularimeterBody ("test@test.com", 200, 0x01020304);

		var result = PopularimeterFrame.Read (data, Id3v2Version.V24);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (0x01020304UL, result.Frame!.PlayCount);
	}

	[TestMethod]
	public void Read_NoPlayCount_ParsesCorrectly ()
	{
		// Just email + rating, no counter bytes
		byte[] data = TestBuilders.Id3v2.CreatePopularimeterBody ("wmp@microsoft.com", 192, 0);

		var result = PopularimeterFrame.Read (data, Id3v2Version.V24);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual ("wmp@microsoft.com", result.Frame!.Email);
		Assert.AreEqual ((byte)192, result.Frame.Rating);
		Assert.AreEqual (0UL, result.Frame.PlayCount);
	}

	[TestMethod]
	public void Read_EmptyData_ReturnsFailure ()
	{
		var result = PopularimeterFrame.Read ([], Id3v2Version.V24);

		Assert.IsFalse (result.IsSuccess);
	}

	[TestMethod]
	public void Read_OnlyEmail_ReturnsFailure ()
	{
		// Email without null terminator and rating
		byte[] data = System.Text.Encoding.Latin1.GetBytes ("user@test.com");

		var result = PopularimeterFrame.Read (data, Id3v2Version.V24);

		Assert.IsFalse (result.IsSuccess);
	}

	[TestMethod]
	public void RenderContent_RoundTrips ()
	{
		var original = new PopularimeterFrame ("media@player.com", 220, 12345);

		var rendered = original.RenderContent ();
		var parsed = PopularimeterFrame.Read (rendered.Span, Id3v2Version.V24);

		Assert.IsTrue (parsed.IsSuccess);
		Assert.AreEqual ("media@player.com", parsed.Frame!.Email);
		Assert.AreEqual ((byte)220, parsed.Frame.Rating);
		Assert.AreEqual (12345UL, parsed.Frame.PlayCount);
	}

	[TestMethod]
	public void RenderContent_LargePlayCount_RoundTrips ()
	{
		ulong largeCount = 0xFFFFFFFF; // Max 32-bit value
		var original = new PopularimeterFrame ("big@count.com", 255, largeCount);

		var rendered = original.RenderContent ();
		var parsed = PopularimeterFrame.Read (rendered.Span, Id3v2Version.V24);

		Assert.IsTrue (parsed.IsSuccess);
		Assert.AreEqual (largeCount, parsed.Frame!.PlayCount);
	}

	[TestMethod]
	public void RatingToStars_ConvertsCorrectly ()
	{
		// According to common conventions:
		// 0 = unknown, 1-31 = 1 star, 32-95 = 2 stars, 96-159 = 3 stars, 160-223 = 4 stars, 224-255 = 5 stars
		Assert.AreEqual (0, PopularimeterFrame.RatingToStars (0));   // Unknown
		Assert.AreEqual (1, PopularimeterFrame.RatingToStars (1));   // 1 star
		Assert.AreEqual (1, PopularimeterFrame.RatingToStars (31));  // 1 star
		Assert.AreEqual (2, PopularimeterFrame.RatingToStars (64));  // 2 stars
		Assert.AreEqual (3, PopularimeterFrame.RatingToStars (128)); // 3 stars
		Assert.AreEqual (4, PopularimeterFrame.RatingToStars (196)); // 4 stars
		Assert.AreEqual (5, PopularimeterFrame.RatingToStars (255)); // 5 stars
	}

	// Both ends of each range of the Windows convention for a POPM rating, the one whose written values are 1, 64, 128,
	// 196 and 255: 1 to 31 reads as one star, 32 to 95 two, 96 to 159 three, 160 to 223 four and 224 to 255 five; 0 is
	// no rating.
	[TestMethod]
	[DataRow (0, 0)]
	[DataRow (1, 1)]
	[DataRow (31, 1)]
	[DataRow (32, 2)]
	[DataRow (95, 2)]
	[DataRow (96, 3)]
	[DataRow (159, 3)]
	[DataRow (160, 4)]
	[DataRow (223, 4)]
	[DataRow (224, 5)]
	[DataRow (255, 5)]
	public void RatingToStars_AtEachEndOfARange_IsTheRangesStars (int rating, int stars)
	{
		Assert.AreEqual (stars, PopularimeterFrame.RatingToStars ((byte)rating));
	}

	[TestMethod]
	public void StarsToRating_ConvertsCorrectly ()
	{
		Assert.AreEqual ((byte)0, PopularimeterFrame.StarsToRating (0));     // Unknown
		Assert.AreEqual ((byte)1, PopularimeterFrame.StarsToRating (1));     // 1 star
		Assert.AreEqual ((byte)64, PopularimeterFrame.StarsToRating (2));    // 2 stars
		Assert.AreEqual ((byte)128, PopularimeterFrame.StarsToRating (3));   // 3 stars
		Assert.AreEqual ((byte)196, PopularimeterFrame.StarsToRating (4));   // 4 stars
		Assert.AreEqual ((byte)255, PopularimeterFrame.StarsToRating (5));   // 5 stars
	}

	// As on main: the tests the layout and table tests above also cover, kept beside them.
	[TestMethod]
	public void RenderContent_ZeroPlayCount_DoesNotWriteCounter ()
	{
		var frame = new PopularimeterFrame ("test@test.com", 128, 0);

		var rendered = frame.RenderContent ();

		// Should be email + null + rating = 14 + 1 + 1 = 16 bytes
		Assert.AreEqual ("test@test.com".Length + 2, rendered.Length);
	}
}
