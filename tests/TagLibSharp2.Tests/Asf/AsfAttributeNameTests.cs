// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Text;
using TagLibSharp2.Asf;
using TagLibSharp2.Core;
using TagLibSharp2.Tests.Kit;
using TagLibSharp2.Tests.Kit.Contracts;
using TagLibSharp2.Xiph;

namespace TagLibSharp2.Tests.Asf;

/// <summary>
/// The attribute each <see cref="AsfTag"/> member is stored under, against the names other software uses, and the
/// bytes of the descriptor a set writes, against the layout of the Extended Content Description Object.
/// <para>
/// Names: the "Attribute List" of the Windows Media Format 11 SDK
/// (https://learn.microsoft.com/en-us/windows/win32/wmformat/attribute-list), marked WMF below, and the ASF/Windows
/// Media column of MusicBrainz Picard's "Tag Mapping" appendix (picard-docs, appendices/tag_mapping), marked Picard.
/// Picard's rows for the MusicBrainz and AcoustID identifiers, ASIN, WM/Barcode and WM/CatalogNo are pinned by
/// <c>PicardTagMappingTests</c>.
/// </para>
/// <para>
/// Layout: ASF specification rev. 01.20.03 §3.11. The object's data is a Content Descriptors Count WORD, then per
/// descriptor a Descriptor Name Length WORD, the name in UTF-16LE with its terminator, a Descriptor Value Data Type
/// WORD (0 Unicode string, 1 BYTE array, 2 BOOL, 3 DWORD, 4 QWORD, 5 WORD), a Descriptor Value Length WORD and the
/// value; a BOOL value is 32 bits. The expected descriptors are encoded here from that layout, not by the library.
/// ffmpeg 9.1 writes the same bytes: <c>ffmpeg -f lavfi -i sine=duration=1 -c:a wmav2 -metadata album=Al a.wma</c>
/// holds the descriptor of <see cref="Album_Al_IsTheDescriptorFfmpegWrites"/>.
/// </para>
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Asf")]
public class AsfAttributeNameTests
{
	// ASF_Extended_Content_Description_Object, D2D0A440-E307-11D2-97F0-00A0C95EA850 (ASF specification §10.1), as its
	// 16 bytes are stored: the first three fields little-endian.
	static readonly byte[] ExtendedContentDescriptionGuid =
		[0x40, 0xA4, 0xD0, 0xD2, 0x07, 0xE3, 0xD2, 0x11, 0x97, 0xF0, 0x00, 0xA0, 0xC9, 0x5E, 0xA8, 0x50];

	// A value with a Latin-1 letter, two CJK characters, a character outside the Basic Multilingual Plane (U+1F3B5,
	// two UTF-16 code units) and a line break: UTF-16LE holds each as it is.
	const string Value = "Zo\u00EB \u4E2D\u6587 \uD83C\uDFB5\nline 2";

	// A descriptor's value length and value for that text, in hex: 34 bytes, the sixteen UTF-16LE code units and the
	// terminator. Album_Al_IsTheDescriptorFfmpegWrites checks the encoder that the messages below are compared with.
	const string SampleValueHex = "2200" + "5A006F00EB002000" + "2D4E87652000" + "3CD8B5DF" + "0A00" + "6C0069006E0065002000" + "3200" + "0000";

	/// <summary>Members stored as one Unicode string descriptor, and the attribute that holds each.</summary>
	public static IEnumerable<object[]> StringAttributes => [
		// WMF and Picard (album, albumartist, date, genre, composer, conductor, label, lyrics, isrc, subtitle,
		// language, grouping, remixer, key, mood, encodedby, encodersettings).
		["Album", "WM/AlbumTitle"],
		["AlbumArtist", "WM/AlbumArtist"],
		["Year", "WM/Year"],
		["Genre", "WM/Genre"],
		["Composer", "WM/Composer"],
		["Conductor", "WM/Conductor"],
		["Publisher", "WM/Publisher"],
		["Lyrics", "WM/Lyrics"],
		["Isrc", "WM/ISRC"],
		["Subtitle", "WM/SubTitle"],
		["Language", "WM/Language"],
		["Grouping", "WM/ContentGroupDescription"],
		["Remixer", "WM/ModifiedBy"],
		["InitialKey", "WM/InitialKey"],
		["Mood", "WM/Mood"],
		["EncodedBy", "WM/EncodedBy"],
		["EncoderSettings", "WM/EncodingSettings"],
		// Picard only (media, work, titlesort, artistsort, albumsort, albumartistsort, composersort and the four
		// replaygain_* rows).
		["MediaType", "WM/Media"],
		["Work", "WM/Work"],
		["TitleSort", "WM/TitleSortOrder"],
		["ArtistSort", "WM/ArtistSortOrder"],
		["AlbumSort", "WM/AlbumSortOrder"],
		["AlbumArtistSort", "WM/AlbumArtistSortOrder"],
		["ComposerSort", "WM/ComposerSortOrder"],
		["ReplayGainTrackGain", "REPLAYGAIN_TRACK_GAIN"],
		["ReplayGainTrackPeak", "REPLAYGAIN_TRACK_PEAK"],
		["ReplayGainAlbumGain", "REPLAYGAIN_ALBUM_GAIN"],
		["ReplayGainAlbumPeak", "REPLAYGAIN_ALBUM_PEAK"],
		// Picard's originaldate (Picard 1.3.1 and later) and the WMF list: WM/OriginalReleaseTime. exiftool 13.71
		// (-listx -ASF:All) lists OriginalReleaseTime and OriginalReleaseYear and no OriginalReleaseDate.
		["OriginalReleaseDate", "WM/OriginalReleaseTime"],
	];

	[ContractTestMethod]
	[DynamicData (nameof (StringAttributes))]
	[KnownFailure (327, "OriginalReleaseDate", Why = "written as WM/OriginalReleaseDate, which no reader knows",
		// The data in hex: one descriptor, the name "WM/OriginalReleaseDate" (46 bytes with its terminator), type 0, and
		// the 34 bytes of the sample text.
		Expect = "OriginalReleaseDate wrote 0100" + "2E00" + "57004D002F004F0072006900670069006E0061006C00520065006C006500610073006500440061007400650000000000" + SampleValueHex + " where ")]
	public void StringMember_Set_WritesItsAttributeAsOneUnicodeStringDescriptor (string property, string attribute)
	{
		var original = AsfTestBuilder.CreateMinimalWma ();
		var file = Read (original);

		var p = typeof (AsfTag).GetProperty (property)!;
		p.SetValue (file.Tag, Value);
		Assert.AreEqual (Value, p.GetValue (file.Tag), $"{property}, read from the tag it was set on");
		var written = ExtendedContentDescription (file.Render (original));

		// The message is the object's data, every byte, so a known failure is one exact outcome.
		var expected = Descriptors (Descriptor (attribute, 0, Text (Value)));
		if (!written.AsSpan ().SequenceEqual (expected))
			Assert.Fail ($"{property} wrote {Convert.ToHexString (written)} where {Convert.ToHexString (expected)} is expected");
	}

	[ContractTestMethod]
	[DynamicData (nameof (StringAttributes))]
	[KnownFailure (327, "OriginalReleaseDate", Why = "read from WM/OriginalReleaseDate only",
		Expect = "OriginalReleaseDate reads nothing from WM/OriginalReleaseTime, where the sample text is expected")]
	public void StringMember_ReadsItsAttribute (string property, string attribute)
	{
		var file = Read (FileHolding (Descriptor (attribute, 0, Text (Value))));

		var read = (string?)typeof (AsfTag).GetProperty (property)!.GetValue (file.Tag);
		if (read != Value)
			Assert.Fail ($"{property} reads {(read is null ? "nothing" : "UTF-16 " + Convert.ToHexString (Encoding.BigEndianUnicode.GetBytes (read)))} from {attribute}, where the sample text is expected");
	}

	[ContractTestMethod]
	[DynamicData (nameof (StringAttributes))]
	[KnownFailure (327, "OriginalReleaseDate", Why = "a clear leaves WM/OriginalReleaseTime",
		// The data in hex: two descriptors, "Kept" as it was (type 0, "k"), then "WM/OriginalReleaseTime" as it was.
		Expect = "OriginalReleaseDate = null left 0200" + "0A004B006500700074000000000004006B000000" + "2E00" + "57004D002F004F0072006900670069006E0061006C00520065006C006500610073006500540069006D00650000000000" + SampleValueHex + " where ")]
	public void StringMember_SetNull_RemovesItsDescriptor (string property, string attribute)
	{
		var original = FileHolding (Descriptor ("Kept", 0, Text ("k")), Descriptor (attribute, 0, Text (Value)));
		var file = Read (original);

		var p = typeof (AsfTag).GetProperty (property)!;
		p.SetValue (file.Tag, null);
		Assert.IsNull (p.GetValue (file.Tag), $"{property}, read from the tag it was cleared on");
		var written = ExtendedContentDescription (file.Render (original));

		var expected = Descriptors (Descriptor ("Kept", 0, Text ("k")));
		if (!written.AsSpan ().SequenceEqual (expected))
			Assert.Fail ($"{property} = null left {Convert.ToHexString (written)} where {Convert.ToHexString (expected)} is expected");
	}

	/// <summary>
	/// The helper above against bytes it did not make: the WM/AlbumTitle descriptor ffmpeg 9.1 wrote for
	/// <c>-metadata album=Al</c>, copied from the file.
	/// </summary>
	[TestMethod]
	public void Album_Al_IsTheDescriptorFfmpegWrites ()
	{
		byte[] ffmpeg = [
			0x01, 0x00,                                     // Content Descriptors Count
			0x1C, 0x00,                                     // Descriptor Name Length: 28
			0x57, 0x00, 0x4D, 0x00, 0x2F, 0x00, 0x41, 0x00, // W M / A
			0x6C, 0x00, 0x62, 0x00, 0x75, 0x00, 0x6D, 0x00, // l b u m
			0x54, 0x00, 0x69, 0x00, 0x74, 0x00, 0x6C, 0x00, // T i t l
			0x65, 0x00, 0x00, 0x00,                         // e, terminator
			0x00, 0x00,                                     // Descriptor Value Data Type: Unicode string
			0x06, 0x00,                                     // Descriptor Value Length: 6
			0x41, 0x00, 0x6C, 0x00, 0x00, 0x00,             // A l, terminator
		];
		CollectionAssert.AreEqual (ffmpeg, Descriptors (Descriptor ("WM/AlbumTitle", 0, Text ("Al"))), "the test's own encoder");

		var original = AsfTestBuilder.CreateMinimalWma ();
		var file = Read (original);
		file.Tag.Album = "Al";

		CollectionAssert.AreEqual (ffmpeg, ExtendedContentDescription (file.Render (original)));
		Assert.AreEqual ("Al", Read (AsfTestBuilder.CreateWmaFile (AsfTestBuilder.CreateObject (AsfGuids.ExtendedContentDescriptionObject, ffmpeg))).Tag.Album);
	}

	/// <summary>
	/// The number members. Picard maps tracknumber to WM/TrackNumber and bpm to WM/BeatsPerMinute. Both are in the WMF
	/// list as strings.
	/// <para>
	/// "WM/TrackNumber" (https://learn.microsoft.com/en-us/windows/win32/wmformat/wm-tracknumber): "Data Type
	/// WMT_TYPE_STRING" and, under Remarks, "Many existing applications write the value for WM/TrackNumber as a DWORD.
	/// If you create an application that plays files from unknown sources, you should include code to handle both
	/// string and DWORD values."
	/// </para>
	/// <para>
	/// "WM/BeatsPerMinute" (https://learn.microsoft.com/en-us/windows/win32/wmformat/wm-beatsperminute): "Data Type
	/// WMT_TYPE_STRING" and, under Remarks, "The value of a BeatsPerMinute attribute is an integer stored as a
	/// string.", with the example value "120". The page has no note about a DWORD.
	/// </para>
	/// </summary>
	public static IEnumerable<object[]> NumberAttributes => [
		["Track", "WM/TrackNumber"],
		["BeatsPerMinute", "WM/BeatsPerMinute"],
	];

	// 300 as each of the two forms. A DWORD descriptor is type 3 with a four-byte little-endian value (§3.11): 300 is
	// 0x0000012C, so a value written as a WORD, or big-endian, differs. The string is type 0, the digits in UTF-16LE
	// with their terminator.
	static readonly byte[] Dword300 = [0x2C, 0x01, 0x00, 0x00];
	static readonly byte[] String300 = [0x33, 0x00, 0x30, 0x00, 0x30, 0x00, 0x00, 0x00];

	/// <summary>
	/// WM/TrackNumber is written as one of the two forms its WMF page names: the string of its data type, or the
	/// DWORD that "many existing applications write". ffprobe 9.1 prints <c>TAG:track=300</c>, exiftool 13.71
	/// <c>Track Number: 300</c> and MediaInfo 26.12 <c>Track name/Position: 300</c> on a file holding the DWORD;
	/// ffmpeg 9.1 writes the string (<c>-metadata track=5</c>: type 0, "5").
	/// </summary>
	[TestMethod]
	public void Track_Set_WritesWmTrackNumberAsAStringOrADword ()
	{
		var original = AsfTestBuilder.CreateMinimalWma ();
		var file = Read (original);

		file.Tag.Track = 300;
		Assert.AreEqual ((uint?)300, file.Tag.Track, "read from the tag it was set on");
		var written = ExtendedContentDescription (file.Render (original));

		var asString = Descriptors (Descriptor ("WM/TrackNumber", 0, String300));
		var asDword = Descriptors (Descriptor ("WM/TrackNumber", 3, Dword300));
		if (!written.AsSpan ().SequenceEqual (asString) && !written.AsSpan ().SequenceEqual (asDword))
			Assert.Fail ($"Track = 300 wrote {Convert.ToHexString (written)} where {Convert.ToHexString (asString)} or {Convert.ToHexString (asDword)} is expected");
	}

	/// <summary>
	/// WM/BeatsPerMinute is written as its WMF page types it: "an integer stored as a string". The page names no
	/// other form, so the DWORD the library writes is not one a reader of that page has to expect (#389).
	/// </summary>
	[ContractTestMethod]
	[DataRow ("WM/BeatsPerMinute")]
	[KnownFailure (389, "WM/BeatsPerMinute", Why = "written as a DWORD, where the WMF list types it as a string",
		// The data in hex: one descriptor, the name "WM/BeatsPerMinute" (36 bytes with its terminator), type 3, four
		// bytes, 300.
		Expect = "BeatsPerMinute = 300 wrote 0100" + "2400" + "57004D002F00420065006100740073005000650072004D0069006E0075007400650000000300" + "0400" + "2C010000" + " where ")]
	public void BeatsPerMinute_Set_WritesTheIntegerAsAString (string attribute)
	{
		var original = AsfTestBuilder.CreateMinimalWma ();
		var file = Read (original);

		file.Tag.BeatsPerMinute = 300;
		Assert.AreEqual ((uint?)300, file.Tag.BeatsPerMinute, "read from the tag it was set on");
		var written = ExtendedContentDescription (file.Render (original));

		var expected = Descriptors (Descriptor (attribute, 0, String300));
		if (!written.AsSpan ().SequenceEqual (expected))
			Assert.Fail ($"BeatsPerMinute = 300 wrote {Convert.ToHexString (written)} where {Convert.ToHexString (expected)} is expected");
	}

	[TestMethod]
	[DynamicData (nameof (NumberAttributes))]
	public void NumberMember_ReadsADwordAndAString (string property, string attribute)
	{
		var p = typeof (AsfTag).GetProperty (property)!;

		// On a file holding the two DWORD descriptors ffprobe 9.1 prints TAG:track=300 and TAG:WM/BeatsPerMinute=300,
		// exiftool 13.71 "Track Number: 300" and "Beats Per Minute: 300", MediaInfo 26.12 "Track name/Position: 300"
		// and "BPM: 300".
		Assert.AreEqual ((uint?)300, p.GetValue (Read (FileHolding (Descriptor (attribute, 3, Dword300))).Tag), $"{property} from a DWORD");
		// The string form the WMF list gives the attribute, as ffmpeg 9.1 writes it (-metadata track=5: type 0, "5").
		Assert.AreEqual ((uint?)300, p.GetValue (Read (FileHolding (Descriptor (attribute, 0, String300))).Tag), $"{property} from a string");
	}

	[TestMethod]
	[DynamicData (nameof (NumberAttributes))]
	public void NumberMember_SetNull_RemovesItsDescriptor (string property, string attribute)
	{
		var original = FileHolding (Descriptor ("Kept", 0, Text ("k")), Descriptor (attribute, 3, Dword300));
		var file = Read (original);

		var p = typeof (AsfTag).GetProperty (property)!;
		p.SetValue (file.Tag, null);
		Assert.IsNull (p.GetValue (file.Tag), $"{property}, read from the tag it was cleared on");

		CollectionAssert.AreEqual (Descriptors (Descriptor ("Kept", 0, Text ("k"))), ExtendedContentDescription (file.Render (original)), property);
	}

	/// <summary>
	/// Picard maps compilation to WM/IsCompilation. The WMF list has no such attribute (and
	/// learn.microsoft.com/en-us/windows/win32/wmformat/wm-iscompilation no page), so the type is the one the
	/// readers below show as a flag. A BOOL descriptor is type 2 and, in this object, 32 bits (§3.11).
	/// On a file holding the true descriptor ffprobe 9.1 prints <c>TAG:WM/IsCompilation=1</c> and MediaInfo 26.12
	/// <c>WM/IsCompilation: Yes</c>.
	/// </summary>
	[TestMethod]
	[DataRow (true, (byte)1)]
	[DataRow (false, (byte)0)]
	public void IsCompilation_Set_WritesWmIsCompilationAsA32BitBool (bool value, byte first)
	{
		// The other value is stored first, so the set is not a write-back.
		var original = FileHolding (Descriptor ("WM/IsCompilation", 2, [(byte)(1 - first), 0, 0, 0]));
		var file = Read (original);
		Assert.AreEqual (!value, file.Tag.IsCompilation, "the stored value");

		file.Tag.IsCompilation = value;
		Assert.AreEqual (value, file.Tag.IsCompilation, "read from the tag it was set on");

		CollectionAssert.AreEqual (Descriptors (Descriptor ("WM/IsCompilation", 2, [first, 0, 0, 0])), ExtendedContentDescription (file.Render (original)));
	}

	/// <summary>
	/// Picard maps discnumber and totaldiscs to WM/PartOfSet. WMF, "WM/PartOfSet": "contains the part number and the
	/// total number of parts in the set to which the file belongs. The two values are separated by a slash", "Data
	/// Type WMT_TYPE_STRING", example value "2/3". On a file holding "2/3" ffprobe 9.1 prints <c>TAG:disc=2/3</c>, exiftool 13.71
	/// <c>Part Of Set: 2/3</c> and MediaInfo 26.12 <c>Part/Position: 2</c>, <c>Part/Total: 3</c>.
	/// </summary>
	[TestMethod]
	[DataRow (2u, 3u, "2/3", "number then total")]
	[DataRow (2u, 3u, "2/3", "total then number")]
	[DataRow (12u, null, "12", "number only")]
	public void DiscNumberAndTotal_Set_WriteWmPartOfSet (uint number, uint? total, string stored, string order)
	{
		var original = AsfTestBuilder.CreateMinimalWma ();
		var file = Read (original);

		if (order == "total then number")
			file.Tag.TotalDiscs = total;
		file.Tag.DiscNumber = number;
		if (order == "number then total")
			file.Tag.TotalDiscs = total;
		Assert.AreEqual ((uint?)number, file.Tag.DiscNumber, order);
		Assert.AreEqual (total, file.Tag.TotalDiscs, order);

		CollectionAssert.AreEqual (Descriptors (Descriptor ("WM/PartOfSet", 0, Text (stored))), ExtendedContentDescription (file.Render (original)), order);
	}

	[TestMethod]
	public void DiscNumberAndTotal_ReadWmPartOfSet ()
	{
		var tag = Read (FileHolding (Descriptor ("WM/PartOfSet", 0, Text ("2/3")))).Tag;

		Assert.AreEqual (2u, tag.DiscNumber);
		Assert.AreEqual (3u, tag.TotalDiscs);
	}

	[TestMethod]
	public void DiscNumber_SetNullWithNoTotal_RemovesWmPartOfSet ()
	{
		var original = FileHolding (Descriptor ("Kept", 0, Text ("k")), Descriptor ("WM/PartOfSet", 0, Text ("2")));
		var file = Read (original);

		file.Tag.DiscNumber = null;
		Assert.IsNull (file.Tag.DiscNumber);

		CollectionAssert.AreEqual (Descriptors (Descriptor ("Kept", 0, Text ("k"))), ExtendedContentDescription (file.Render (original)));
	}

	/// <summary>Descriptors are written in the order their members were first set, each once.</summary>
	[TestMethod]
	public void SeveralMembers_AreWrittenInTheOrderSet ()
	{
		var original = AsfTestBuilder.CreateMinimalWma ();
		var file = Read (original);

		file.Tag.Genre = "Rock";
		file.Tag.Year = "1999";
		file.Tag.Album = "First";
		file.Tag.IsCompilation = true;
		file.Tag.Album = "Al";

		CollectionAssert.AreEqual (
			Descriptors (
				Descriptor ("WM/Genre", 0, Text ("Rock")),
				Descriptor ("WM/Year", 0, Text ("1999")),
				Descriptor ("WM/AlbumTitle", 0, Text ("Al")),
				Descriptor ("WM/IsCompilation", 2, [1, 0, 0, 0])),
			ExtendedContentDescription (file.Render (original)));
	}

	// ASF_Content_Description_Object, 75B22633-668E-11CF-A6D9-00AA0062CE6C (ASF specification §10.1), as stored.
	static readonly byte[] ContentDescriptionGuid =
		[0x33, 0x26, 0xB2, 0x75, 0x8E, 0x66, 0xCF, 0x11, 0xA6, 0xD9, 0x00, 0xAA, 0x00, 0x62, 0xCE, 0x6C];

	// The data of a Content Description Object (ASF specification §3.10): the lengths of Title, Author, Copyright,
	// Description and Rating, then the five strings in that order. ffmpeg 9.1 writes -metadata title=Ti
	// -metadata artist=Ar as the first two (see AsfContentDescriptionTests); Picard maps title to Title, artist to
	// Author, copyright to Copyright and comment to Description.
	static readonly byte[] FiveFields = [
		0x06, 0x00, 0x06, 0x00, 0x06, 0x00, 0x06, 0x00, 0x06, 0x00,
		0x54, 0x00, 0x69, 0x00, 0x00, 0x00, // T i, terminator: Title
		0x41, 0x00, 0x72, 0x00, 0x00, 0x00, // A r: Author
		0x43, 0x00, 0x6F, 0x00, 0x00, 0x00, // C o: Copyright
		0x44, 0x00, 0x65, 0x00, 0x00, 0x00, // D e: Description
		0x52, 0x00, 0x61, 0x00, 0x00, 0x00, // R a: Rating
	];

	[TestMethod]
	public void ContentDescriptionMembers_Set_FillTheirFields ()
	{
		var original = AsfTestBuilder.CreateMinimalWma ();
		var file = Read (original);

		file.Tag.Rating = "Ra";
		file.Tag.Comment = "De";
		file.Tag.Copyright = "Co";
		file.Tag.Artist = "Ar";
		file.Tag.Title = "Ti";
		Assert.AreEqual ("Ti|Ar|Co|De|Ra", string.Join ("|", file.Tag.Title, file.Tag.Artist, file.Tag.Copyright, file.Tag.Comment, file.Tag.Rating), "read from the tag they were set on");

		CollectionAssert.AreEqual (FiveFields, ObjectData (file.Render (original), ContentDescriptionGuid));
	}

	[TestMethod]
	public void ContentDescriptionMembers_ReadTheirFields ()
	{
		var tag = Read (AsfTestBuilder.CreateWmaFile (AsfTestBuilder.CreateObject (AsfGuids.ContentDescriptionObject, FiveFields))).Tag;

		Assert.AreEqual ("Ti", tag.Title);
		Assert.AreEqual ("Ar", tag.Artist);
		Assert.AreEqual ("Co", tag.Copyright);
		Assert.AreEqual ("De", tag.Comment);
		Assert.AreEqual ("Ra", tag.Rating);
	}

	// Two WM/Picture values as they are stored (the layout and the readers that confirm it are in AsfPictureTests):
	// type, data length, MIME type, description, data. WM/Picture is in the WMF list as a WM_PICTURE, a binary value:
	// Descriptor Value Data Type 1.
	static readonly byte[] BackPng = [
		0x04, 0x04, 0x00, 0x00, 0x00,
		.. Encoding.Unicode.GetBytes ("image/png\0Verso\0"),
		0x89, 0x50, 0x4E, 0x47,
	];

	static readonly byte[] FrontJpeg = [
		0x03, 0x03, 0x00, 0x00, 0x00,
		.. Encoding.Unicode.GetBytes ("image/jpeg\0Recto\0"),
		0xFF, 0xD8, 0xFF,
	];

	[TestMethod]
	public void Pictures_ReadEveryWmPictureDescriptorInOrder ()
	{
		var pictures = Read (FileHolding (Descriptor ("WM/Picture", 1, BackPng), Descriptor ("WM/Picture", 1, FrontJpeg))).Tag.Pictures;

		Assert.AreEqual (2, pictures.Length);
		Assert.AreEqual (PictureType.BackCover, pictures[0].PictureType);
		Assert.AreEqual ("image/png", pictures[0].MimeType);
		Assert.AreEqual ("Verso", pictures[0].Description);
		CollectionAssert.AreEqual (new byte[] { 0x89, 0x50, 0x4E, 0x47 }, pictures[0].PictureData.ToArray ());
		Assert.AreEqual (PictureType.FrontCover, pictures[1].PictureType);
		Assert.AreEqual ("image/jpeg", pictures[1].MimeType);
		Assert.AreEqual ("Recto", pictures[1].Description);
		CollectionAssert.AreEqual (new byte[] { 0xFF, 0xD8, 0xFF }, pictures[1].PictureData.ToArray ());
	}

	[TestMethod]
	public void Pictures_SetTwo_AreReadBackInOrderFromTheSavedFile ()
	{
		var original = AsfTestBuilder.CreateMinimalWma ();
		var file = Read (original);

		file.Tag.Pictures = [
			new AsfPicture ("image/png", PictureType.BackCover, "Verso", new BinaryData ([0x89, 0x50, 0x4E, 0x47])),
			// A picture of another format's type is stored the same way.
			new FlacPicture ("image/jpeg", PictureType.FrontCover, "Recto", new BinaryData ([0xFF, 0xD8, 0xFF]), 0, 0, 0, 0),
		];
		Assert.AreEqual ("image/png:BackCover:Verso|image/jpeg:FrontCover:Recto",
			string.Join ("|", file.Tag.Pictures.Select (p => $"{p.MimeType}:{p.PictureType}:{p.Description}")), "read from the tag they were set on");

		// Which object a second picture is stored in is not asserted: no outside reader's output for a file of two
		// pictures is recorded here. The values are compared after a save and a fresh read.
		var reread = Read (file.Render (original).ToArray ()).Tag.Pictures;
		Assert.AreEqual ("image/png:BackCover:Verso:89504E47|image/jpeg:FrontCover:Recto:FFD8FF",
			string.Join ("|", reread.Select (p => $"{p.MimeType}:{p.PictureType}:{p.Description}:{Convert.ToHexString (p.PictureData.ToArray ())}")));
	}

	[TestMethod]
	public void Pictures_SetOne_ReplacesEveryStoredPicture_AndEmptyRemovesThem ()
	{
		var original = FileHolding (Descriptor ("Kept", 0, Text ("k")), Descriptor ("WM/Picture", 1, BackPng), Descriptor ("WM/Picture", 1, BackPng));
		var file = Read (original);

		file.Tag.Pictures = [new AsfPicture ("image/jpeg", PictureType.FrontCover, "Recto", new BinaryData ([0xFF, 0xD8, 0xFF]))];
		CollectionAssert.AreEqual (
			Descriptors (Descriptor ("Kept", 0, Text ("k")), Descriptor ("WM/Picture", 1, FrontJpeg)),
			ExtendedContentDescription (file.Render (original)), "one picture over two");

		file.Tag.Pictures = [];
		CollectionAssert.AreEqual (Descriptors (Descriptor ("Kept", 0, Text ("k"))), ExtendedContentDescription (file.Render (original)), "no picture");
	}

	// ASF_Language_List_Object, 7C4346A9-EFE0-4BFC-B229-393EDE415C85 (ASF specification §10.2), as stored, with its
	// Object Size (33) and its data (§4.6): a Language ID Records Count of 1, then one record, a Language ID Length
	// BYTE (6) and the Language ID "en" in UTF-16LE with its terminator. It is an object of the Header Extension
	// Object that is neither of the two metadata objects.
	static readonly byte[] LanguageList = [
		0xA9, 0x46, 0x43, 0x7C, 0xE0, 0xEF, 0xFC, 0x4B, 0xB2, 0x29, 0x39, 0x3E, 0xDE, 0x41, 0x5C, 0x85,
		0x21, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
		0x01, 0x00,
		0x06, 0x65, 0x00, 0x6E, 0x00, 0x00, 0x00,
	];

	static readonly string[] ThreeValues = ["One", "Two", "Three"];

	/// <summary>
	/// A list of several values. "For tags which can be in ExtendedContentDescription (WM/Composer) write the first
	/// value there and the rest in MetadataLibrary", of the keys that "support multiple values in Win8", WM/Genre and
	/// WM/Composer among them (https://mutagen-specs.readthedocs.io/en/latest/asf/index.html, "Multiple Values").
	/// The Metadata Library Object's data is a Description Records Count WORD, then per record a Language List Index
	/// WORD, a Stream Number WORD (0: the file), a Name Length WORD, a Data Type WORD (0: Unicode string), a Data
	/// Length DWORD, the name and the data (ASF specification §4.8). It is an object of the Header Extension Object,
	/// whose other objects stay as they were. On the two files this test saves, exiftool 13.71 prints the attribute
	/// three times (<c>Genre: Two</c>, <c>Genre: Three</c>, <c>Genre: One</c>, and the same for Composer), and
	/// ffprobe 9.1 (<c>TAG:genre=One</c>, <c>TAG:composer=One</c>) and MediaInfo 26.12 (<c>Genre: One</c>,
	/// <c>Composer: One</c>) print the first value.
	/// </summary>
	[TestMethod]
	[DataRow ("Genres", "WM/Genre")]
	[DataRow ("Composers", "WM/Composer")]
	public void ListMember_SetThreeValues_WritesTheFirstAsADescriptorAndTheOthersAsLibraryRecords (string property, string attribute)
	{
		var original = AsfTestBuilder.CreateWmaFile (AsfTestBuilder.CreateHeaderExtensionObject (LanguageList));
		var file = Read (original);

		typeof (AsfTag).GetProperty (property)!.SetValue (file.Tag, ThreeValues);
		var saved = file.Render (original);

		CollectionAssert.AreEqual (Descriptors (Descriptor (attribute, 0, Text ("One"))), ExtendedContentDescription (saved), "the first value");
		CollectionAssert.AreEqual (
			(byte[])[0x02, 0x00, .. AsfTestBuilder.CreateMetadataRecord (attribute, "Two"), .. AsfTestBuilder.CreateMetadataRecord (attribute, "Three")],
			ObjectData (saved, MetadataLibraryGuid), "the other values");

		// The Header Extension Object holds the Language List Object as it was and the Metadata Library Object, and
		// nothing else. ObjectData has checked its Data Size against the two.
		var inExtension = HeaderObjects (saved).Extension;
		Assert.AreEqual (2, inExtension.Count, "objects of the Header Extension Object");
		Assert.AreEqual (1, inExtension.Count (o => saved.AsSpan (o.At, o.Size).SequenceEqual (LanguageList)), "the Language List Object, byte for byte");
	}

	static AsfFile Read (byte[] data)
	{
		var result = AsfFile.Read (data);
		Assert.IsTrue (result.IsSuccess, result.Error);
		return result.File!;
	}

	// A descriptor laid out as §3.11 gives it, by the Kit's encoder (pinned in BuilderTests).
	static byte[] Descriptor (string name, ushort type, byte[] value) => AsfTestBuilder.CreateRawDescriptor (name, type, value);

	// UTF-16LE text with its two-byte terminator.
	static byte[] Text (string text) => AsfTestBuilder.CreateUtf16String (text);

	// The data of an Extended Content Description Object: the count, then the descriptors.
	static byte[] Descriptors (params byte[][] descriptors) => AsfTestBuilder.CreateRawExtendedContentDescriptionData (descriptors);

	static byte[] FileHolding (params byte[][] descriptors) =>
		AsfTestBuilder.CreateWmaFile (AsfTestBuilder.CreateObject (AsfGuids.ExtendedContentDescriptionObject, Descriptors (descriptors)));

	// The data of the file's one Extended Content Description Object.
	static byte[] ExtendedContentDescription (byte[] file) => ObjectData (file, ExtendedContentDescriptionGuid);

	// ASF_Header_Object, 75B22630-668E-11CF-A6D9-00AA0062CE6C, ASF_Header_Extension_Object,
	// 5FBF03B5-A92E-11CF-8EE3-00C00C205365, and ASF_Reserved_1, ABD3D211-A9BA-11CF-8EE6-00C00C205365 (ASF
	// specification §10.1 and §10.6), as stored.
	static readonly byte[] HeaderGuid =
		[0x30, 0x26, 0xB2, 0x75, 0x8E, 0x66, 0xCF, 0x11, 0xA6, 0xD9, 0x00, 0xAA, 0x00, 0x62, 0xCE, 0x6C];

	static readonly byte[] HeaderExtensionGuid =
		[0xB5, 0x03, 0xBF, 0x5F, 0x2E, 0xA9, 0xCF, 0x11, 0x8E, 0xE3, 0x00, 0xC0, 0x0C, 0x20, 0x53, 0x65];

	static readonly byte[] Reserved1Guid =
		[0x11, 0xD2, 0xD3, 0xAB, 0xBA, 0xA9, 0xCF, 0x11, 0x8E, 0xE6, 0x00, 0xC0, 0x0C, 0x20, 0x53, 0x65];

	// ASF_Metadata_Object, C5F8CBEA-5BAF-4877-8467-AA8C44FA4CCA, and ASF_Metadata_Library_Object,
	// 44231C94-9498-49D1-A141-1D134E457054 (ASF specification §10.2), as stored.
	static readonly byte[] MetadataGuid =
		[0xEA, 0xCB, 0xF8, 0xC5, 0xAF, 0x5B, 0x77, 0x48, 0x84, 0x67, 0xAA, 0x8C, 0x44, 0xFA, 0x4C, 0xCA];

	static readonly byte[] MetadataLibraryGuid =
		[0x94, 0x1C, 0x23, 0x44, 0x98, 0x94, 0xD1, 0x49, 0xA1, 0x41, 0x1D, 0x13, 0x4E, 0x45, 0x70, 0x54];

	// The data of the one object of that GUID, in the place the specification gives it. The Metadata and Metadata
	// Library Objects are objects of the Header Extension Object (§4.7, §4.8: "Header Extension Object" objects); every
	// other object asked for here (the Content Description and Extended Content Description Objects, §3.10 and §3.11)
	// is an object of the Header Object itself. An object of the GUID in the other of the two places, or anywhere else
	// in the file, is not one a reader finds, and fails the lookup.
	static byte[] ObjectData (byte[] file, byte[] guid)
	{
		var (header, extension) = HeaderObjects (file);
		var inExtension = guid.AsSpan ().SequenceEqual (MetadataGuid) || guid.AsSpan ().SequenceEqual (MetadataLibraryGuid);
		List<(int At, int Size)> Of (List<(int At, int Size)> objects) => [.. objects.Where (o => file.AsSpan (o.At, 16).SequenceEqual (guid))];

		var found = Of (inExtension ? extension : header);
		Assert.AreEqual (0, Of (inExtension ? header : extension).Count,
			$"objects of the GUID {Convert.ToHexString (guid)} {(inExtension ? "directly in the Header Object" : "in the Header Extension Object")}, where a reader does not look for one");
		Assert.AreEqual (1, found.Count, $"objects of the GUID {Convert.ToHexString (guid)} {(inExtension ? "in the Header Extension Object" : "directly in the Header Object")}");
		return file[(found[0].At + 24)..(found[0].At + found[0].Size)];
	}

	// Where each object of the header is, walked as the specification lays the header out. §3.1, the Header Object,
	// first in the file: its GUID, an Object Size QWORD that counts these 30 bytes and the objects, a Number of Header
	// Objects DWORD, Reserved1 (0x01) and Reserved2 (0x02), then the objects. §3.4, the Header Extension Object: after
	// its 24-byte object header, Reserved Field 1 (ASF_Reserved_1), Reserved Field 2 (a WORD, 6) and a Header
	// Extension Data Size DWORD (the object's size less these 46 bytes), then that many bytes of objects. The two
	// lists are the objects of the Header Object and those of its Header Extension Object (at most one, §3.4).
	static (List<(int At, int Size)> Header, List<(int At, int Size)> Extension) HeaderObjects (byte[] file)
	{
		Assert.IsTrue (file.Length >= 30 && file.AsSpan (0, 16).SequenceEqual (HeaderGuid), "the file starts with a Header Object");
		var headerSize = BinaryPrimitives.ReadUInt64LittleEndian (file.AsSpan (16));
		Assert.IsTrue (headerSize >= 30 && headerSize <= (ulong)file.Length, $"the Header Object's size is {headerSize} in a file of {file.Length} bytes");
		Assert.AreEqual ((byte)0x01, file[28], "Reserved1");
		Assert.AreEqual ((byte)0x02, file[29], "Reserved2");

		var objects = Objects (file, 30, (int)headerSize, "the Header Object");
		Assert.AreEqual ((long)BinaryPrimitives.ReadUInt32LittleEndian (file.AsSpan (24)), objects.Count, "Number of Header Objects, against the objects the header holds");

		var extensions = objects.Where (o => file.AsSpan (o.At, 16).SequenceEqual (HeaderExtensionGuid)).ToList ();
		Assert.IsTrue (extensions.Count <= 1, $"{extensions.Count} Header Extension Objects");
		var inExtension = new List<(int At, int Size)> ();
		foreach (var (at, size) in extensions) {
			Assert.IsTrue (size >= 46, $"the Header Extension Object's size is {size}");
			CollectionAssert.AreEqual (Reserved1Guid, file[(at + 24)..(at + 40)], "Reserved Field 1");
			Assert.AreEqual ((ushort)6, BinaryPrimitives.ReadUInt16LittleEndian (file.AsSpan (at + 40)), "Reserved Field 2");
			Assert.AreEqual ((long)(size - 46), BinaryPrimitives.ReadUInt32LittleEndian (file.AsSpan (at + 42)), "Header Extension Data Size");
			inExtension.AddRange (Objects (file, at + 46, at + size, "the Header Extension Object"));
		}

		return (objects, inExtension);
	}

	// The objects that fill the bytes from..end exactly (§2.1: each is a GUID and an Object Size QWORD that counts
	// those 24 bytes and the data). A size under 24, or one that passes the end (so any over the int range), fails, and
	// so do bytes left over after the last object: the sizes add up to the room there is.
	static List<(int At, int Size)> Objects (byte[] file, int from, int end, string where)
	{
		var objects = new List<(int At, int Size)> ();
		for (var at = from; at < end;) {
			Assert.IsTrue (end - at >= 24, $"{where}: {end - at} byte(s) at {at} are not an object");
			var size = BinaryPrimitives.ReadUInt64LittleEndian (file.AsSpan (at + 16));
			Assert.IsTrue (size >= 24 && size <= (ulong)(end - at), $"{where}: the object at {at} has size {size}, with {end - at} byte(s) to the end");
			objects.Add ((at, (int)size));
			at += (int)size;
		}

		return objects;
	}

	/// <summary>
	/// The lookup above, on files it must refuse: each is a file <see cref="AsfFile.Read"/> does not read the object
	/// from, or reads otherwise, though the object's bytes are in it.
	/// </summary>
	[TestMethod]
	[DataRow ("album", "as written", true)]
	[DataRow ("album", "after the Data Object", false)]
	[DataRow ("album", "a high-order size byte", false)]
	[DataRow ("album", "a size one too large", false)]
	[DataRow ("album", "Number of Header Objects one too many", false)]
	[DataRow ("album", "Number of Header Objects one too few", false)]
	[DataRow ("album", "Header Object size one too large", false)]
	[DataRow ("album", "Header Object size one too small", false)]
	[DataRow ("album", "twice", false)]
	[DataRow ("album", "in the Header Extension", false)]
	[DataRow ("album", "in the Header Object and in the Header Extension", false)]
	[DataRow ("library", "in the Header Extension", true)]
	[DataRow ("library", "in the Header Extension, Data Size one too small", false)]
	[DataRow ("library", "in the Header Extension, Reserved Field 2 of 7", false)]
	[DataRow ("library", "in a second Header Extension", false)]
	[DataRow ("library", "as written", false)]
	[DataRow ("library", "in the Header Object and in the Header Extension", false)]
	public void ObjectData_IsTheObjectWhereTheSpecificationPutsIt_AndNoOther (string which, string file, bool found)
	{
		// The album as an Extended Content Description Object, which belongs in the Header Object, and a Metadata
		// Library Object of no records, which belongs in the Header Extension Object.
		var data = which == "album" ? Descriptors (Descriptor ("WM/AlbumTitle", 0, Text ("Al"))) : new byte[] { 0x00, 0x00 };
		var guid = which == "album" ? ExtendedContentDescriptionGuid : MetadataLibraryGuid;
		byte[] placed = [.. guid, .. new byte[8], .. data];
		BinaryPrimitives.WriteUInt64LittleEndian (placed.AsSpan (16), (ulong)placed.Length);
		var properties = AsfTestBuilder.CreateFilePropertiesObject (1000, 128000);
		var stream = AsfTestBuilder.CreateAudioStreamPropertiesObject ();
		var dataObject = AsfTestBuilder.CreateDataObject (0);
		// File Properties is 104 bytes and Stream Properties 96, so the third object of the header is at 30 + 104 + 96 = 230.
		byte[] InHeader () => [.. AsfTestBuilder.CreateHeaderObject (properties, stream, placed), .. dataObject];
		byte[] InExtension () => [.. AsfTestBuilder.CreateHeaderObject (properties, stream, AsfTestBuilder.CreateHeaderExtensionObject (placed)), .. dataObject];
		byte[] With (byte[] bytes, int at, int add)
		{
			bytes[at] = (byte)(bytes[at] + add);
			return bytes;
		}

		var built = file switch {
			"as written" => InHeader (),
			"after the Data Object" => [.. AsfTestBuilder.CreateHeaderObject (properties, stream), .. dataObject, .. placed],
			"a high-order size byte" => With (InHeader (), 230 + 16 + 7, 1),
			"a size one too large" => With (InHeader (), 230 + 16, 1),
			"Number of Header Objects one too many" => With (InHeader (), 24, 1),
			"Number of Header Objects one too few" => With (InHeader (), 24, -1),
			"Header Object size one too large" => With (InHeader (), 16, 1),
			"Header Object size one too small" => With (InHeader (), 16, -1),
			"twice" => [.. AsfTestBuilder.CreateHeaderObject (properties, stream, placed, placed), .. dataObject],
			"in the Header Extension" => InExtension (),
			// In the Header Extension Object at 230, Reserved Field 2 is 40 bytes in and the Data Size DWORD 42.
			"in the Header Extension, Data Size one too small" => With (InExtension (), 230 + 42, -1),
			"in the Header Extension, Reserved Field 2 of 7" => With (InExtension (), 230 + 40, 1),
			"in a second Header Extension" => [.. AsfTestBuilder.CreateHeaderObject (properties, stream, AsfTestBuilder.CreateHeaderExtensionObject (), AsfTestBuilder.CreateHeaderExtensionObject (placed)), .. dataObject],
			_ => [.. AsfTestBuilder.CreateHeaderObject (properties, stream, placed, AsfTestBuilder.CreateHeaderExtensionObject (placed)), .. dataObject],
		};
		Assert.AreEqual (file is "twice" or "in the Header Object and in the Header Extension" ? 2 : 1, Bytes.Count (built, guid), "the object's GUID is in the file");

		if (found)
			CollectionAssert.AreEqual (data, ObjectData (built, guid), file);
		else
			Assert.ThrowsExactly<AssertFailedException> (() => ObjectData (built, guid), file);
	}
}
