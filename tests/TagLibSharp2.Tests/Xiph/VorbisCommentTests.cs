// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Xiph;

namespace TagLibSharp2.Tests.Xiph;

[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Xiph")]
public class VorbisCommentTests
{
	[TestMethod]
	public void Constructor_InitializesEmptyTag ()
	{
		var comment = new VorbisComment ();

		Assert.AreEqual ("", comment.VendorString);
		Assert.IsEmpty (comment.Fields);
	}

	[TestMethod]
	public void Constructor_WithVendor_SetsVendorString ()
	{
		var comment = new VorbisComment ("TagLibSharp2 1.0");

		Assert.AreEqual ("TagLibSharp2 1.0", comment.VendorString);
	}

	[TestMethod]
	[DataRow ("Title", "My Song", "TITLE")]
	[DataRow ("Artist", "The Band", "ARTIST")]
	[DataRow ("Album", "Greatest Hits", "ALBUM")]
	[DataRow ("Year", "2024", "DATE")]
	[DataRow ("Genre", "Rock", "GENRE")]
	[DataRow ("Comment", "A great song", "COMMENT")]
	[DataRow ("AlbumArtist", "Various Artists", "ALBUMARTIST")]
	[DataRow ("Composer", "Johann Sebastian Bach", "COMPOSER")]
	public void StringProperty_GetSet_Works (string propertyName, string value, string expectedField)
	{
		var comment = new VorbisComment ();

		// Set property using reflection
		var property = typeof (VorbisComment).GetProperty (propertyName)!;
		property.SetValue (comment, value);

		// Verify getter returns same value
		Assert.AreEqual (value, property.GetValue (comment), $"{propertyName} getter mismatch");

		// Verify it maps to correct Vorbis field
		Assert.AreEqual (value, comment.GetValue (expectedField), $"{propertyName} should map to {expectedField}");
	}

	[TestMethod]
	[DataRow ("Track", 5u, "TRACKNUMBER", "5")]
	[DataRow ("DiscNumber", 2u, "DISCNUMBER", "2")]
	[DataRow ("BeatsPerMinute", 140u, "BPM", "140")]
	[DataRow ("TotalTracks", 12u, "TOTALTRACKS", "12")]
	[DataRow ("TotalDiscs", 3u, "TOTALDISCS", "3")]
	public void UIntProperty_GetSet_Works (string propertyName, uint value, string expectedField, string expectedString)
	{
		var comment = new VorbisComment ();

		// Set property using reflection
		var property = typeof (VorbisComment).GetProperty (propertyName)!;
		property.SetValue (comment, value);

		// Verify getter returns same value
		Assert.AreEqual (value, property.GetValue (comment), $"{propertyName} getter mismatch");

		// Verify it maps to correct Vorbis field
		Assert.AreEqual (expectedString, comment.GetValue (expectedField), $"{propertyName} should map to {expectedField}");
	}

	[TestMethod]
	public void AddField_AddsToFieldList ()
	{
		var comment = new VorbisComment ();

		comment.AddField ("CUSTOM", "Value");

		Assert.HasCount (1, comment.Fields);
		Assert.AreEqual ("CUSTOM", comment.Fields[0].Name);
		Assert.AreEqual ("Value", comment.Fields[0].Value);
	}

	[TestMethod]
	public void GetValues_MultipleFields_ReturnsAll ()
	{
		var comment = new VorbisComment ();

		comment.AddField ("ARTIST", "John Lennon");
		comment.AddField ("ARTIST", "Paul McCartney");
		comment.AddField ("ARTIST", "George Harrison");
		comment.AddField ("ARTIST", "Ringo Starr");

		var artists = comment.GetValues ("ARTIST");

		Assert.HasCount (4, artists);
		Assert.IsTrue (artists.Contains ("John Lennon"));
		Assert.IsTrue (artists.Contains ("Paul McCartney"));
		Assert.IsTrue (artists.Contains ("George Harrison"));
		Assert.IsTrue (artists.Contains ("Ringo Starr"));
		Assert.AreEqual ("John Lennon|Paul McCartney|George Harrison|Ringo Starr", string.Join ("|", artists), "in the order the fields were added");
	}

	[TestMethod]
	public void GetValue_MultipleFields_ReturnsFirst ()
	{
		var comment = new VorbisComment ();

		comment.AddField ("ARTIST", "First Artist");
		comment.AddField ("ARTIST", "Second Artist");

		Assert.AreEqual ("First Artist", comment.GetValue ("ARTIST"));
	}

	[TestMethod]
	public void GetValue_CaseInsensitive ()
	{
		var comment = new VorbisComment ();

		comment.AddField ("TITLE", "Test");

		Assert.AreEqual ("Test", comment.GetValue ("title"));
		Assert.AreEqual ("Test", comment.GetValue ("Title"));
		Assert.AreEqual ("Test", comment.GetValue ("TITLE"));
	}

	[TestMethod]
	public void GetValue_NonExistentField_ReturnsNull ()
	{
		// This test verifies that GetValue returns null for non-existent fields
		// rather than relying on struct default behavior (which can be confusing)
		var comment = new VorbisComment ();
		comment.AddField ("TITLE", "Test");

		var result = comment.GetValue ("NONEXISTENT");

		Assert.IsNull (result);
	}

	[TestMethod]
	public void GetValue_EmptyFields_ReturnsNull ()
	{
		var comment = new VorbisComment ();

		var result = comment.GetValue ("TITLE");

		Assert.IsNull (result);
	}

	[TestMethod]
	public void SetValue_ReplacesExisting ()
	{
		var comment = new VorbisComment ();

		comment.AddField ("TITLE", "Old Title");
		comment.AddField ("TITLE", "Another Title");

		comment.SetValue ("TITLE", "New Title");

		Assert.HasCount (1, comment.GetValues ("TITLE"));
		Assert.AreEqual ("New Title", comment.GetValue ("TITLE"));
	}

	[TestMethod]
	public void SetValue_Null_RemovesField ()
	{
		var comment = new VorbisComment ();

		comment.AddField ("TITLE", "Test");
		comment.SetValue ("TITLE", null);

		Assert.IsEmpty (comment.GetValues ("TITLE"));
		Assert.IsNull (comment.GetValue ("TITLE"));
	}

	[TestMethod]
	public void SetValue_EmptyString_SetsEmptyValue ()
	{
		// Empty strings are valid in Vorbis Comments and should NOT be treated as null.
		// A field with an empty value is semantically different from no field at all.
		var comment = new VorbisComment ();

		comment.AddField ("TITLE", "Test");
		comment.SetValue ("TITLE", "");

		// Empty value should persist, not be removed
		Assert.HasCount (1, comment.GetValues ("TITLE"));
		Assert.AreEqual ("", comment.GetValue ("TITLE"));
	}

	[TestMethod]
	public void RemoveAll_RemovesAllMatchingFields ()
	{
		var comment = new VorbisComment ();

		comment.AddField ("ARTIST", "Artist 1");
		comment.AddField ("ARTIST", "Artist 2");
		comment.AddField ("TITLE", "Title");

		comment.RemoveAll ("ARTIST");

		Assert.IsEmpty (comment.GetValues ("ARTIST"));
		Assert.AreEqual ("Title", comment.GetValue ("TITLE"));
	}

	[TestMethod]
	public void Clear_RemovesAllFieldsButKeepsVendor ()
	{
		var comment = new VorbisComment ("TestVendor");

		comment.Title = "Test";
		comment.Artist = "Artist";

		comment.Clear ();

		Assert.AreEqual ("TestVendor", comment.VendorString);
		Assert.IsEmpty (comment.Fields);
		Assert.IsNull (comment.Title);
	}

	[TestMethod]
	public void Read_ValidData_ParsesCorrectly ()
	{
		// Build a Vorbis Comment block manually
		// Format: [vendor_len:4 LE][vendor:n][field_count:4 LE][fields...]
		using var builder = new BinaryDataBuilder ();

		// Vendor string "Test"
		var vendorBytes = System.Text.Encoding.UTF8.GetBytes ("Test");
		builder.Add (LittleEndian ((uint)vendorBytes.Length));
		builder.Add (vendorBytes);

		// 2 fields
		builder.Add (LittleEndian ((uint)2));

		// Field 1: TITLE=Song Name
		var field1 = System.Text.Encoding.UTF8.GetBytes ("TITLE=Song Name");
		builder.Add (LittleEndian ((uint)field1.Length));
		builder.Add (field1);

		// Field 2: ARTIST=The Artist
		var field2 = System.Text.Encoding.UTF8.GetBytes ("ARTIST=The Artist");
		builder.Add (LittleEndian ((uint)field2.Length));
		builder.Add (field2);

		var data = builder.ToBinaryData ();
		var result = VorbisComment.Read (data.ToArray ());

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual ("Test", result.Tag!.VendorString);
		Assert.AreEqual ("Song Name", result.Tag.Title);
		Assert.AreEqual ("The Artist", result.Tag.Artist);
	}

	[TestMethod]
	public void Read_EmptyFields_ParsesCorrectly ()
	{
		using var builder = new BinaryDataBuilder ();

		// Empty vendor
		builder.Add (LittleEndian ((uint)0));

		// 0 fields
		builder.Add (LittleEndian ((uint)0));

		var data = builder.ToBinaryData ();
		var result = VorbisComment.Read (data.ToArray ());

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual ("", result.Tag!.VendorString);
		Assert.IsEmpty (result.Tag.Fields);
	}

	[TestMethod]
	public void Read_TooShort_ReturnsFailure ()
	{
		var result = VorbisComment.Read (new byte[] { 0x01, 0x00 });

		Assert.IsFalse (result.IsSuccess);
		Assert.IsNotNull (result.Error);
	}

	[TestMethod]
	public void Render_ProducesValidData ()
	{
		var comment = new VorbisComment (TestConstants.Vendors.TagLibSharp2);
		comment.Title = TestConstants.Metadata.Title;
		comment.Artist = TestConstants.Metadata.Artist;

		var rendered = comment.Render ();

		// Parse it back
		var result = VorbisComment.Read (rendered.ToArray ());

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (TestConstants.Vendors.TagLibSharp2, result.Tag!.VendorString);
		Assert.AreEqual (TestConstants.Metadata.Title, result.Tag.Title);
		Assert.AreEqual (TestConstants.Metadata.Artist, result.Tag.Artist);

		// The bytes, as the Vorbis I specification §5.2.1 lays a comment header out (XiphSpec.CommentHeader writes them
		// without the library): the vendor, then TITLE and ARTIST (https://xiph.org/vorbis/doc/v-comment.html names
		// both) in the order they were set.
		var expected = XiphSpec.CommentHeader (TestConstants.Vendors.TagLibSharp2, "TITLE=" + TestConstants.Metadata.Title, "ARTIST=" + TestConstants.Metadata.Artist);
		CollectionAssert.AreEqual (expected, rendered.ToArray (), $"rendered {Convert.ToHexString (rendered.ToArray ())}");
	}

	[TestMethod]
	public void Render_MultipleArtists_PreservesAll ()
	{
		var comment = new VorbisComment ();
		comment.AddField ("ARTIST", "Artist 1");
		comment.AddField ("ARTIST", "Artist 2");

		var rendered = comment.Render ();
		var result = VorbisComment.Read (rendered.ToArray ());

		Assert.IsTrue (result.IsSuccess);
		var artists = result.Tag!.GetValues ("ARTIST");
		Assert.HasCount (2, artists);
		Assert.IsTrue (artists.Contains ("Artist 1"));
		Assert.IsTrue (artists.Contains ("Artist 2"));
		Assert.AreEqual ("Artist 1|Artist 2", string.Join ("|", artists), "in the order the fields were added");
		// An empty vendor string and the two fields in order (Vorbis I specification §5.2.1).
		var expected = XiphSpec.CommentHeader ("", "ARTIST=Artist 1", "ARTIST=Artist 2");
		CollectionAssert.AreEqual (expected, rendered.ToArray (), $"rendered {Convert.ToHexString (rendered.ToArray ())}");
	}

	[TestMethod]
	public void Render_ProducesLittleEndianBytes ()
	{
		var comment = new VorbisComment ("Test");
		var rendered = comment.Render ().ToArray ();

		// Vendor string "Test" is 4 bytes
		// Little-endian format: 0x04, 0x00, 0x00, 0x00
		Assert.AreEqual ((byte)4, rendered[0], "Byte 0 should be 4 (length LSB)");
		Assert.AreEqual ((byte)0, rendered[1], "Byte 1 should be 0");
		Assert.AreEqual ((byte)0, rendered[2], "Byte 2 should be 0");
		Assert.AreEqual ((byte)0, rendered[3], "Byte 3 should be 0 (length MSB)");
		// The whole header (Vorbis I specification §5.2.1): the vendor's length 4, "Test", and a comment count of 0.
		byte[] expected = [0x04, 0x00, 0x00, 0x00, (byte)'T', (byte)'e', (byte)'s', (byte)'t', 0x00, 0x00, 0x00, 0x00];
		CollectionAssert.AreEqual (expected, rendered, $"rendered {Convert.ToHexString (rendered)}");
	}

	[TestMethod]
	public void Read_VendorLengthOverflow_ReturnsFailure ()
	{
		// Build data with vendor length that would overflow int.MaxValue
		var data = new byte[12];
		// Set vendor length to 0xFFFFFFFF (> int.MaxValue)
		data[0] = 0xFF;
		data[1] = 0xFF;
		data[2] = 0xFF;
		data[3] = 0xFF;

		var result = VorbisComment.Read (data);

		Assert.IsFalse (result.IsSuccess);
		Assert.Contains ("overflow", result.Error!.ToLowerInvariant ());
	}

	[TestMethod]
	public void Read_FieldLengthOverflow_ReturnsFailure ()
	{
		using var builder = new BinaryDataBuilder ();

		// Empty vendor
		builder.Add (LittleEndian (0u));

		// 1 field
		builder.Add (LittleEndian (1u));

		// Field with length > int.MaxValue
		builder.Add (new byte[] { 0xFF, 0xFF, 0xFF, 0xFF });

		var result = VorbisComment.Read (builder.ToBinaryData ().ToArray ());

		Assert.IsFalse (result.IsSuccess);
		Assert.Contains ("overflow", result.Error!.ToLowerInvariant ());
	}

	[TestMethod]
	public void DiscNumber_WithFormat_ParsesCorrectly ()
	{
		var comment = new VorbisComment ();
		comment.SetValue ("DISCNUMBER", "2/3");

		Assert.AreEqual (2u, comment.DiscNumber);
	}

	[TestMethod]
	public void TotalDiscs_FromDiscNumber_ParsesSlashFormat ()
	{
		var comment = new VorbisComment ();
		comment.SetValue ("DISCNUMBER", "2/3");

		Assert.AreEqual (3u, comment.TotalDiscs);
		Assert.AreEqual (2u, comment.DiscNumber);
	}

	[TestMethod]
	public void TotalDiscs_UnusableFields_FallsBackToDiscNumberSlash ()
	{
		var comment = new VorbisComment ();
		comment.SetValue ("TOTALDISCS", "abc");
		comment.SetValue ("DISCTOTAL", "nope");
		comment.SetValue ("DISCNUMBER", "2/3");

		Assert.AreEqual (2u, comment.DiscNumber);
		Assert.AreEqual (3u, comment.TotalDiscs);
	}

	[TestMethod]
	public void TotalDiscs_PrefersDiscTotalOverSlash ()
	{
		var comment = new VorbisComment ();
		comment.SetValue ("DISCTOTAL", "5");
		comment.SetValue ("DISCNUMBER", "2/3");

		Assert.AreEqual (5u, comment.TotalDiscs);
		Assert.AreEqual (2u, comment.DiscNumber);
	}

	[TestMethod]
	public void DiscNumber_Set_PreservesSlashTotalAsTotalDiscs ()
	{
		var comment = new VorbisComment ();
		comment.SetValue ("DISCNUMBER", "2/3");

		comment.DiscNumber = 1;

		Assert.AreEqual (1u, comment.DiscNumber);
		Assert.AreEqual (3u, comment.TotalDiscs);
		Assert.AreEqual ("1", comment.GetValue ("DISCNUMBER"));
		Assert.AreEqual ("3", comment.GetValue ("TOTALDISCS"));
	}

	[TestMethod]
	public void TotalDiscs_SetNull_StripsSlashTotal ()
	{
		var comment = new VorbisComment ();
		comment.SetValue ("DISCNUMBER", "2/3");

		comment.TotalDiscs = null;

		Assert.IsNull (comment.TotalDiscs);
		Assert.AreEqual (2u, comment.DiscNumber);
		Assert.AreEqual ("2", comment.GetValue ("DISCNUMBER"));
		Assert.IsNull (comment.GetValue ("DISCTOTAL"));
	}

	[TestMethod]
	public void TotalDiscs_Set_StripsSlashFromDiscNumber ()
	{
		var comment = new VorbisComment ();
		comment.SetValue ("DISCNUMBER", "2/3");

		comment.TotalDiscs = 4;

		Assert.AreEqual (4u, comment.TotalDiscs);
		Assert.AreEqual (2u, comment.DiscNumber);
		Assert.AreEqual ("2", comment.GetValue ("DISCNUMBER"));
		Assert.AreEqual ("4", comment.GetValue ("TOTALDISCS"));
	}

	[TestMethod]
	public void TotalDiscs_Set_RewritesEachDiscNumberInPlace ()
	{
		var comment = new VorbisComment ();
		comment.AddField ("DISCNUMBER", "2/3");
		comment.AddField ("DISCNUMBER", "1");

		comment.TotalDiscs = 4;

		var discs = comment.GetValues ("DISCNUMBER");
		Assert.HasCount (2, discs);
		Assert.AreEqual ("2", discs[0]);
		Assert.AreEqual ("1", discs[1]);
		Assert.AreEqual (4u, comment.TotalDiscs);
		Assert.IsNull (comment.GetValue ("DISCTOTAL"));
		Assert.AreEqual ("4", comment.GetValue ("TOTALDISCS"));
	}

	[TestMethod]
	public void DiscNumber_Set_ReplacesUnusableTotalDiscsWithSlashTotal ()
	{
		var comment = new VorbisComment ();
		comment.SetValue ("TOTALDISCS", "abc");
		comment.SetValue ("DISCNUMBER", "2/3");

		comment.DiscNumber = 1;

		Assert.AreEqual (1u, comment.DiscNumber);
		Assert.AreEqual (3u, comment.TotalDiscs);
		Assert.AreEqual ("3", comment.GetValue ("TOTALDISCS"));
	}

	[TestMethod]
	public void DiscNumber_SetNull_PreservesSlashTotal ()
	{
		var comment = new VorbisComment ();
		comment.SetValue ("DISCNUMBER", "2/3");

		comment.DiscNumber = null;

		Assert.IsNull (comment.DiscNumber);
		Assert.AreEqual (3u, comment.TotalDiscs);
		Assert.IsNull (comment.GetValue ("DISCNUMBER"));
		Assert.AreEqual ("3", comment.GetValue ("TOTALDISCS"));
	}

	[TestMethod]
	public void TotalTracks_FromTrackNumber_ParsesCorrectly ()
	{
		var comment = new VorbisComment ();
		comment.SetValue ("TRACKNUMBER", "5/12");

		Assert.AreEqual (12u, comment.TotalTracks);
	}

	[TestMethod]
	public void TotalTracks_FromTrackTotal_ParsesCorrectly ()
	{
		var comment = new VorbisComment ();
		comment.SetValue ("TRACKNUMBER", "19");
		comment.SetValue ("TRACKTOTAL", "20");

		Assert.AreEqual (19u, comment.Track);
		Assert.AreEqual (20u, comment.TotalTracks);
	}

	[TestMethod]
	public void TotalTracks_PrefersTotalTracksOverTrackTotal ()
	{
		var comment = new VorbisComment ();
		comment.SetValue ("TOTALTRACKS", "12");
		comment.SetValue ("TRACKTOTAL", "20");

		Assert.AreEqual (12u, comment.TotalTracks);
	}

	[TestMethod]
	public void TotalTracks_TrackTotalAlias_WinsOverTrackNumberSlash ()
	{
		var comment = new VorbisComment ();
		comment.SetValue ("TRACKNUMBER", "5/12");
		comment.SetValue ("TRACKTOTAL", "20");

		Assert.AreEqual (5u, comment.Track);
		Assert.AreEqual (20u, comment.TotalTracks);
	}

	[TestMethod]
	public void TotalTracks_Set_ReplacesTrackTotalWithTotalTracks ()
	{
		var comment = new VorbisComment ();
		comment.SetValue ("TRACKNUMBER", "5");
		comment.SetValue ("TRACKTOTAL", "20");

		comment.TotalTracks = 7;

		Assert.AreEqual (7u, comment.TotalTracks);
		Assert.AreEqual ("7", comment.GetValue ("TOTALTRACKS"));
		Assert.IsNull (comment.GetValue ("TRACKTOTAL"));
		Assert.AreEqual (5u, comment.Track);
	}

	[TestMethod]
	public void TotalTracks_SetNull_ClearsTrackTotal ()
	{
		var comment = new VorbisComment ();
		comment.SetValue ("TRACKNUMBER", "5");
		comment.SetValue ("TRACKTOTAL", "20");

		comment.TotalTracks = 7;
		comment.TotalTracks = null;

		Assert.IsNull (comment.TotalTracks);
		Assert.IsNull (comment.GetValue ("TOTALTRACKS"));
		Assert.IsNull (comment.GetValue ("TRACKTOTAL"));
		Assert.AreEqual (5u, comment.Track);
	}

	[TestMethod]
	public void TotalTracks_UnusableTotalTracks_FallsBackToTrackTotal ()
	{
		var comment = new VorbisComment ();
		comment.SetValue ("TOTALTRACKS", "abc");
		comment.SetValue ("TRACKTOTAL", "12");
		comment.SetValue ("TRACKNUMBER", "5");

		Assert.AreEqual (5u, comment.Track);
		Assert.AreEqual (12u, comment.TotalTracks);
	}

	[TestMethod]
	public void TotalTracks_EmptyTotalTracks_FallsBackToTrackTotal ()
	{
		var comment = new VorbisComment ();
		comment.SetValue ("TOTALTRACKS", "");
		comment.SetValue ("TRACKTOTAL", "12");
		comment.SetValue ("TRACKNUMBER", "5");

		Assert.AreEqual (5u, comment.Track);
		Assert.AreEqual (12u, comment.TotalTracks);
	}

	[TestMethod]
	public void TotalTracks_UnusableFields_FallsBackToTrackNumberSlash ()
	{
		var comment = new VorbisComment ();
		comment.SetValue ("TOTALTRACKS", "abc");
		comment.SetValue ("TRACKTOTAL", "nope");
		comment.SetValue ("TRACKNUMBER", "5/12");

		Assert.AreEqual (5u, comment.Track);
		Assert.AreEqual (12u, comment.TotalTracks);
	}

	[TestMethod]
	public void Track_Set_PreservesSlashTotalAsTotalTracks ()
	{
		var comment = new VorbisComment ();
		comment.SetValue ("TRACKNUMBER", "5/12");

		comment.Track = 6;

		Assert.AreEqual (6u, comment.Track);
		Assert.AreEqual (12u, comment.TotalTracks);
		Assert.AreEqual ("6", comment.GetValue ("TRACKNUMBER"));
		Assert.AreEqual ("12", comment.GetValue ("TOTALTRACKS"));
	}

	[TestMethod]
	public void Track_SetNull_PreservesSlashTotal ()
	{
		var comment = new VorbisComment ();
		comment.SetValue ("TRACKNUMBER", "5/12");

		comment.Track = null;

		Assert.IsNull (comment.Track);
		Assert.AreEqual (12u, comment.TotalTracks);
		Assert.IsNull (comment.GetValue ("TRACKNUMBER"));
		Assert.AreEqual ("12", comment.GetValue ("TOTALTRACKS"));
	}

	[TestMethod]
	public void Track_Set_DoesNotOverwriteExistingTotalTracks ()
	{
		var comment = new VorbisComment ();
		comment.SetValue ("TOTALTRACKS", "20");
		comment.SetValue ("TRACKNUMBER", "5/12");

		comment.Track = 6;

		Assert.AreEqual (6u, comment.Track);
		Assert.AreEqual (20u, comment.TotalTracks);
		Assert.AreEqual ("20", comment.GetValue ("TOTALTRACKS"));
		Assert.AreEqual ("6", comment.GetValue ("TRACKNUMBER"));
	}

	[TestMethod]
	public void Track_Set_ReplacesUnusableTotalTracksWithSlashTotal ()
	{
		var comment = new VorbisComment ();
		comment.SetValue ("TOTALTRACKS", "abc");
		comment.SetValue ("TRACKNUMBER", "5/12");

		comment.Track = 6;

		Assert.AreEqual (6u, comment.Track);
		Assert.AreEqual (12u, comment.TotalTracks);
		Assert.AreEqual ("12", comment.GetValue ("TOTALTRACKS"));
		Assert.AreEqual ("6", comment.GetValue ("TRACKNUMBER"));
	}

	[TestMethod]
	public void TotalTracks_Set_StripsSlashFromTrackNumber ()
	{
		var comment = new VorbisComment ();
		comment.SetValue ("TRACKNUMBER", "5/12");

		comment.TotalTracks = 9;

		Assert.AreEqual (9u, comment.TotalTracks);
		Assert.AreEqual (5u, comment.Track);
		Assert.AreEqual ("5", comment.GetValue ("TRACKNUMBER"));
		Assert.AreEqual ("9", comment.GetValue ("TOTALTRACKS"));
		Assert.IsNull (comment.GetValue ("TRACKTOTAL"));
	}

	[TestMethod]
	public void TotalTracks_Set_RewritesEachTrackNumberInPlace ()
	{
		var comment = new VorbisComment ();
		comment.AddField ("TRACKNUMBER", "5/12");
		comment.AddField ("TRACKNUMBER", "7");

		comment.TotalTracks = 9;

		var tracks = comment.GetValues ("TRACKNUMBER");
		Assert.HasCount (2, tracks);
		Assert.AreEqual ("5", tracks[0]);
		Assert.AreEqual ("7", tracks[1]);
		Assert.AreEqual (9u, comment.TotalTracks);
		Assert.IsNull (comment.GetValue ("TRACKTOTAL"));
		Assert.AreEqual ("9", comment.GetValue ("TOTALTRACKS"));
	}

	[TestMethod]
	public void TotalTracks_Set_StripsSlashFromALaterTrackNumber ()
	{
		var comment = new VorbisComment ();
		comment.AddField ("ALBUM", "Album");
		comment.AddField ("TRACKNUMBER", "7");
		comment.AddField ("TRACKNUMBER", "5/12");
		comment.AddField ("TITLE", "Song");

		comment.TotalTracks = 9;

		var tracks = comment.GetValues ("TRACKNUMBER");
		Assert.HasCount (2, tracks);
		Assert.AreEqual ("7", tracks[0]);
		Assert.AreEqual ("5", tracks[1]);
		Assert.AreEqual ("ALBUM", comment.Fields[0].Name);
		Assert.AreEqual ("Album", comment.Fields[0].Value);
		Assert.AreEqual ("TRACKNUMBER", comment.Fields[1].Name);
		Assert.AreEqual ("7", comment.Fields[1].Value);
		Assert.AreEqual ("TRACKNUMBER", comment.Fields[2].Name);
		Assert.AreEqual ("5", comment.Fields[2].Value);
		Assert.AreEqual ("TITLE", comment.Fields[3].Name);
		Assert.AreEqual ("Song", comment.Fields[3].Value);
	}

	[TestMethod]
	public void TotalTracks_Set_LeavesTrackNumberThatIsNotSlashForm ()
	{
		var comment = new VorbisComment ();
		comment.AddField ("TRACKNUMBER", "5/nope");
		comment.AddField ("TRACKNUMBER", "7");

		comment.TotalTracks = 9;

		var tracks = comment.GetValues ("TRACKNUMBER");
		Assert.HasCount (2, tracks);
		Assert.AreEqual ("5/nope", tracks[0]);
		Assert.AreEqual ("7", tracks[1]);
		Assert.AreEqual (9u, comment.TotalTracks);
	}

	[TestMethod]
	public void Track_Set_KeepsExistingTrackTotal ()
	{
		var comment = new VorbisComment ();
		comment.SetValue ("TRACKTOTAL", "20");
		comment.SetValue ("TRACKNUMBER", "5/12");

		comment.Track = 6;

		Assert.AreEqual (6u, comment.Track);
		Assert.AreEqual (20u, comment.TotalTracks);
		Assert.IsNull (comment.GetValue ("TOTALTRACKS"));
		Assert.AreEqual ("20", comment.GetValue ("TRACKTOTAL"));
		Assert.AreEqual ("6", comment.GetValue ("TRACKNUMBER"));
	}

	[TestMethod]
	public void TotalTracks_SetNull_StripsSlashTotal ()
	{
		var comment = new VorbisComment ();
		comment.SetValue ("TRACKNUMBER", "5/12");

		comment.TotalTracks = null;

		Assert.IsNull (comment.TotalTracks);
		Assert.AreEqual (5u, comment.Track);
		Assert.AreEqual ("5", comment.GetValue ("TRACKNUMBER"));
		Assert.IsNull (comment.GetValue ("TOTALTRACKS"));
		Assert.IsNull (comment.GetValue ("TRACKTOTAL"));
	}

	[TestMethod]
	public void TotalTracks_DuplicateNonNumericThenNumeric_ReturnsFirstNumeric ()
	{
		var comment = new VorbisComment ();
		comment.AddField ("TOTALTRACKS", "abc");
		comment.AddField ("TOTALTRACKS", "12");

		Assert.AreEqual (12u, comment.TotalTracks);
	}

	[TestMethod]
	public void TotalTracks_EmptyThenNumericDuplicate_ReturnsNumeric ()
	{
		var comment = new VorbisComment ();
		comment.AddField ("TOTALTRACKS", "");
		comment.AddField ("TOTALTRACKS", "12");

		Assert.AreEqual (12u, comment.TotalTracks);
	}

	[TestMethod]
	public void TotalTracks_DuplicateNumeric_ReturnsFirstNumeric ()
	{
		var comment = new VorbisComment ();
		comment.AddField ("TOTALTRACKS", "12");
		comment.AddField ("TOTALTRACKS", "99");

		Assert.AreEqual (12u, comment.TotalTracks);
	}

	[TestMethod]
	public void Artists_ReturnsAllArtistValues ()
	{
		var comment = new VorbisComment ();
		comment.AddField ("ARTIST", "Artist 1");
		comment.AddField ("ARTIST", "Artist 2");
		comment.AddField ("ARTIST", "Artist 3");

		var artists = comment.Performers;

		Assert.HasCount (3, artists);
		Assert.IsTrue (artists.Contains ("Artist 1"));
		Assert.IsTrue (artists.Contains ("Artist 2"));
		Assert.IsTrue (artists.Contains ("Artist 3"));
		Assert.AreEqual ("Artist 1|Artist 2|Artist 3", string.Join ("|", artists), "in the order the fields were added");
	}

	[TestMethod]
	public void Genres_ReturnsAllGenreValues ()
	{
		var comment = new VorbisComment ();
		comment.AddField ("GENRE", "Rock");
		comment.AddField ("GENRE", "Alternative");

		var genres = comment.Genres;

		Assert.HasCount (2, genres);
		Assert.IsTrue (genres.Contains ("Rock"));
		Assert.IsTrue (genres.Contains ("Alternative"));
		Assert.AreEqual ("Rock|Alternative", string.Join ("|", genres), "in the order the fields were added");
	}

	[TestMethod]
	public void Composers_ReturnsAllComposerValues ()
	{
		var comment = new VorbisComment ();
		comment.AddField ("COMPOSER", "Lennon");
		comment.AddField ("COMPOSER", "McCartney");

		var composers = comment.Composers;

		Assert.HasCount (2, composers);
		Assert.IsTrue (composers.Contains ("Lennon"));
		Assert.IsTrue (composers.Contains ("McCartney"));
		Assert.AreEqual ("Lennon|McCartney", string.Join ("|", composers), "in the order the fields were added");
	}

	[TestMethod]
	public void Pictures_InitiallyEmpty ()
	{
		var comment = new VorbisComment ();

		Assert.IsEmpty (comment.Pictures);
	}

	[TestMethod]
	public void AddPicture_AddsToPictureList ()
	{
		var comment = new VorbisComment ();
		var picture = FlacPicture.FromBytes (new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 });

		comment.AddPicture (picture);

		Assert.HasCount (1, comment.Pictures);
		Assert.AreEqual (picture, comment.Pictures[0]);
	}

	[TestMethod]
	public void RemovePictures_RemovesByType ()
	{
		var comment = new VorbisComment ();
		comment.AddPicture (new FlacPicture ("image/jpeg", PictureType.FrontCover, "", new BinaryData (new byte[] { 0xFF, 0xD8 }), 0, 0, 0, 0));
		comment.AddPicture (new FlacPicture ("image/jpeg", PictureType.BackCover, "", new BinaryData (new byte[] { 0xFF, 0xD8 }), 0, 0, 0, 0));

		comment.RemovePictures (PictureType.FrontCover);

		Assert.HasCount (1, comment.Pictures);
		Assert.AreEqual (PictureType.BackCover, comment.Pictures[0].PictureType);
	}

	[TestMethod]
	public void RemoveAllPictures_ClearsAll ()
	{
		var comment = new VorbisComment ();
		comment.AddPicture (FlacPicture.FromBytes (new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }));
		comment.AddPicture (FlacPicture.FromBytes (new byte[] { 0x89, 0x50, 0x4E, 0x47 }));

		comment.RemoveAllPictures ();

		Assert.IsEmpty (comment.Pictures);
	}

	[TestMethod]
	public void Render_WithPictures_RoundTripsCorrectly ()
	{
		var comment = new VorbisComment ("TestVendor");
		comment.Title = "Test";
		var picture = new FlacPicture ("image/jpeg", PictureType.FrontCover, "", new BinaryData (new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }), 100, 100, 24, 0);
		comment.AddPicture (picture);

		var rendered = comment.Render ();

		// Parse it back - should have picture in Pictures collection
		var result = VorbisComment.Read (rendered.ToArray ());
		Assert.IsTrue (result.IsSuccess);
		Assert.HasCount (1, result.Tag!.Pictures);
		Assert.AreEqual (PictureType.FrontCover, result.Tag.Pictures[0].PictureType);
		Assert.AreEqual ("image/jpeg", result.Tag.Pictures[0].MimeType);
	}

	[TestMethod]
	public void Read_WithMetadataBlockPicture_ParsesPicture ()
	{
		// Create a picture and encode to base64
		var picture = new FlacPicture ("image/jpeg", PictureType.FrontCover, "", new BinaryData (new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }), 100, 100, 24, 0);
		var pictureData = picture.RenderContent ();
		var base64 = Convert.ToBase64String (pictureData.ToArray ());

		// Build Vorbis Comment with METADATA_BLOCK_PICTURE field
		using var builder = new BinaryDataBuilder ();
		var vendorBytes = System.Text.Encoding.UTF8.GetBytes ("Test");
		builder.Add (LittleEndian ((uint)vendorBytes.Length));
		builder.Add (vendorBytes);
		builder.Add (LittleEndian (1u)); // 1 field
		var fieldBytes = System.Text.Encoding.UTF8.GetBytes ($"METADATA_BLOCK_PICTURE={base64}");
		builder.Add (LittleEndian ((uint)fieldBytes.Length));
		builder.Add (fieldBytes);

		var result = VorbisComment.Read (builder.ToBinaryData ().ToArray ());

		Assert.IsTrue (result.IsSuccess);
		Assert.HasCount (1, result.Tag!.Pictures);
		Assert.AreEqual (PictureType.FrontCover, result.Tag.Pictures[0].PictureType);
		Assert.AreEqual ("image/jpeg", result.Tag.Pictures[0].MimeType);
	}

	[TestMethod]
	public void Read_WithMetadataBlockPicture_DoesNotDuplicateInFields ()
	{
		// Create a picture and encode to base64
		var picture = new FlacPicture ("image/jpeg", PictureType.FrontCover, "Cover", new BinaryData (new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }), 100, 100, 24, 0);
		var pictureData = picture.RenderContent ();
		var base64 = Convert.ToBase64String (pictureData.ToArray ());

		// Build Vorbis Comment with METADATA_BLOCK_PICTURE field and a regular field
		using var builder = new BinaryDataBuilder ();
		var vendorBytes = System.Text.Encoding.UTF8.GetBytes ("Test");
		builder.Add (LittleEndian ((uint)vendorBytes.Length));
		builder.Add (vendorBytes);
		builder.Add (LittleEndian (2u)); // 2 fields

		// Field 1: Regular TITLE field
		var titleBytes = System.Text.Encoding.UTF8.GetBytes ("TITLE=Test Song");
		builder.Add (LittleEndian ((uint)titleBytes.Length));
		builder.Add (titleBytes);

		// Field 2: METADATA_BLOCK_PICTURE
		var fieldBytes = System.Text.Encoding.UTF8.GetBytes ($"METADATA_BLOCK_PICTURE={base64}");
		builder.Add (LittleEndian ((uint)fieldBytes.Length));
		builder.Add (fieldBytes);

		var result = VorbisComment.Read (builder.ToBinaryData ().ToArray ());

		Assert.IsTrue (result.IsSuccess);
		// Picture should be parsed into Pictures collection
		Assert.HasCount (1, result.Tag!.Pictures);

		// METADATA_BLOCK_PICTURE should NOT be in Fields when successfully parsed as picture
		// Fields should only contain the TITLE field
		Assert.HasCount (1, result.Tag.Fields, "Successfully parsed METADATA_BLOCK_PICTURE should not be duplicated in Fields");
		Assert.AreEqual ("TITLE", result.Tag.Fields[0].Name);
	}

	[TestMethod]
	public void Read_WithCorruptedBase64Picture_PreservesInFields ()
	{
		// Build Vorbis Comment with corrupted METADATA_BLOCK_PICTURE (invalid base64)
		using var builder = new BinaryDataBuilder ();
		var vendorBytes = System.Text.Encoding.UTF8.GetBytes ("Test");
		builder.Add (LittleEndian ((uint)vendorBytes.Length));
		builder.Add (vendorBytes);
		builder.Add (LittleEndian (1u)); // 1 field

		// Corrupted base64 that won't parse as a picture
		var fieldBytes = System.Text.Encoding.UTF8.GetBytes ("METADATA_BLOCK_PICTURE=!!!not-valid-base64!!!");
		builder.Add (LittleEndian ((uint)fieldBytes.Length));
		builder.Add (fieldBytes);

		var result = VorbisComment.Read (builder.ToBinaryData ().ToArray ());

		Assert.IsTrue (result.IsSuccess);
		// No valid pictures parsed
		Assert.IsEmpty (result.Tag!.Pictures);

		// The corrupted field should be preserved in Fields so data isn't lost
		Assert.HasCount (1, result.Tag.Fields);
		Assert.AreEqual ("METADATA_BLOCK_PICTURE", result.Tag.Fields[0].Name);
	}

	// The picture a comment holds, as https://wiki.xiph.org/VorbisComment#METADATA_BLOCK_PICTURE gives it: a field
	// named METADATA_BLOCK_PICTURE whose value is the base64 (RFC 4648 §4) of a FLAC PICTURE block's body, which
	// XiphSpec.Picture writes from RFC 9639 §8.8 without the library. Every field of the picture differs from every
	// other, so a reader or writer that swaps two of them shows.
	static readonly byte[] PngStart = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x01, 0x02, 0x03];

	static byte[] SpecPicture () => XiphSpec.Picture (4, "image/png", "caf\u00E9 \u65E5", 640, 480, 8, 256, PngStart);

	[TestMethod]
	public void Read_APictureWrittenFromTheSpecification_ReadsEveryField ()
	{
		var data = XiphSpec.CommentHeader ("Test", "TITLE=Dawn", "METADATA_BLOCK_PICTURE=" + Convert.ToBase64String (SpecPicture ()));

		var result = VorbisComment.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.HasCount (1, result.Tag!.Pictures);
		var picture = (FlacPicture)result.Tag.Pictures[0];
		Assert.AreEqual (
			"BackCover image/png 'caf\u00E9 \u65E5' 640x480 depth 8 colours 256 data 89504E470D0A1A0A010203",
			$"{picture.PictureType} {picture.MimeType} '{picture.Description}' {picture.Width}x{picture.Height} depth {picture.ColorDepth} colours {picture.ColorCount} data {Convert.ToHexString (picture.PictureData.ToArray ())}");
		Assert.AreEqual ("Dawn", result.Tag.Title);
	}

	[TestMethod]
	public void Render_APicture_WritesABase64PictureBlockInAMetadataBlockPictureField ()
	{
		var comment = new VorbisComment ("Test") { Title = "Dawn" };
		comment.AddPicture (new FlacPicture ("image/png", PictureType.BackCover, "caf\u00E9 \u65E5", new BinaryData (PngStart), 640, 480, 8, 256));

		var rendered = comment.Render ().ToArray ();

		var (vendor, comments, length) = XiphSpec.CommentHeader (rendered);
		Assert.AreEqual ("Test", vendor);
		// The specification gives the comments no order between names, so they are compared sorted.
		string[] expected = ["METADATA_BLOCK_PICTURE=" + Convert.ToBase64String (SpecPicture ()), "TITLE=Dawn"];
		CollectionAssert.AreEqual (expected, comments.Order (StringComparer.Ordinal).ToList (), string.Join (" | ", comments));
		Assert.AreEqual (rendered.Length, length, "nothing follows the last comment");
	}

	// https://xiph.org/vorbis/doc/v-comment.html: "The field name is case-insensitive", and it names TITLE, ALBUM,
	// TRACKNUMBER, ARTIST, GENRE and DATE. A FLAC file from the reference encoder's test files holds artist=1 and
	// title=2 in lower case. Each value here differs, so a member that reads another member's field shows.
	[TestMethod]
	public void Read_FieldNamesInLowerOrMixedCase_ReadThroughTheMembers ()
	{
		var data = XiphSpec.CommentHeader ("reference", "artist=1", "title=2", "Album=3", "tracknumber=4", "gEnRe=5", "date=1996");

		var result = VorbisComment.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		var tag = result.Tag!;
		Assert.AreEqual ("1|2|3|4|5|1996", $"{tag.Artist}|{tag.Title}|{tag.Album}|{tag.Track}|{tag.Genre}|{tag.Year}");
		Assert.AreEqual (data.Length, result.BytesConsumed, "the read takes the whole header");
	}

	// A 32-bit length as a comment header stores it: little-endian (Vorbis I specification §5.2.1).
	static byte[] LittleEndian (uint value) => [(byte)value, (byte)(value >> 8), (byte)(value >> 16), (byte)(value >> 24)];
}
