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
		Expect = "OriginalReleaseDate wrote [WM/OriginalReleaseDate (type 0, the sample text)] where [WM/OriginalReleaseTime (type 0, the sample text)] is expected")]
	public void StringMember_Set_WritesItsAttributeAsOneUnicodeStringDescriptor (string property, string attribute)
	{
		var original = AsfTestBuilder.CreateMinimalWma ();
		var file = Read (original);

		var p = typeof (AsfTag).GetProperty (property)!;
		p.SetValue (file.Tag, Value);
		Assert.AreEqual (Value, p.GetValue (file.Tag), $"{property}, read from the tag it was set on");
		var written = ExtendedContentDescription (file.Render (original));

		// The message says what was written, descriptor by descriptor, so a known failure is one exact outcome.
		var expected = Descriptors (Descriptor (attribute, 0, Text (Value)));
		if (!written.AsSpan ().SequenceEqual (expected))
			Assert.Fail ($"{property} wrote {Describe (written)} where {Describe (expected)} is expected");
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
			Assert.Fail ($"{property} reads {(read is null ? "nothing" : $"\"{read}\"")} from {attribute}, where the sample text is expected");
	}

	[ContractTestMethod]
	[DynamicData (nameof (StringAttributes))]
	[KnownFailure (327, "OriginalReleaseDate", Why = "a clear leaves WM/OriginalReleaseTime",
		Expect = "OriginalReleaseDate = null left [Kept (type 0, 6B000000), WM/OriginalReleaseTime (type 0, the sample text)] where [Kept (type 0, 6B000000)] is expected")]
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
			Assert.Fail ($"{property} = null left {Describe (written)} where {Describe (expected)} is expected");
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
			Assert.Fail ($"Track = 300 wrote {Describe (written)} where {Describe (asString)} or {Describe (asDword)} is expected");
	}

	/// <summary>
	/// WM/BeatsPerMinute is written as its WMF page types it: "an integer stored as a string". The page names no
	/// other form, so the DWORD the library writes is not one a reader of that page has to expect (#389).
	/// </summary>
	[ContractTestMethod]
	[DataRow ("WM/BeatsPerMinute")]
	[KnownFailure (389, "WM/BeatsPerMinute", Why = "written as a DWORD, where the WMF list types it as a string",
		Expect = "BeatsPerMinute = 300 wrote [WM/BeatsPerMinute (type 3, 2C010000)] where [WM/BeatsPerMinute (type 0, 3300300030000000)] is expected")]
	public void BeatsPerMinute_Set_WritesTheIntegerAsAString (string attribute)
	{
		var original = AsfTestBuilder.CreateMinimalWma ();
		var file = Read (original);

		file.Tag.BeatsPerMinute = 300;
		Assert.AreEqual ((uint?)300, file.Tag.BeatsPerMinute, "read from the tag it was set on");
		var written = ExtendedContentDescription (file.Render (original));

		var expected = Descriptors (Descriptor (attribute, 0, String300));
		if (!written.AsSpan ().SequenceEqual (expected))
			Assert.Fail ($"BeatsPerMinute = 300 wrote {Describe (written)} where {Describe (expected)} is expected");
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
	public void Pictures_Set_WritesOneWmPictureDescriptorEach_InOrder ()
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

		CollectionAssert.AreEqual (
			Descriptors (Descriptor ("WM/Picture", 1, BackPng), Descriptor ("WM/Picture", 1, FrontJpeg)),
			ExtendedContentDescription (file.Render (original)));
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

	static AsfFile Read (byte[] data)
	{
		var result = AsfFile.Read (data);
		Assert.IsTrue (result.IsSuccess, result.Error);
		return result.File!;
	}

	// A descriptor laid out as §3.11 gives it.
	static byte[] Descriptor (string name, ushort type, byte[] value)
	{
		var nameBytes = Text (name);
		var descriptor = new byte[2 + nameBytes.Length + 2 + 2 + value.Length];
		BinaryPrimitives.WriteUInt16LittleEndian (descriptor, (ushort)nameBytes.Length);
		nameBytes.CopyTo (descriptor, 2);
		BinaryPrimitives.WriteUInt16LittleEndian (descriptor.AsSpan (2 + nameBytes.Length), type);
		BinaryPrimitives.WriteUInt16LittleEndian (descriptor.AsSpan (4 + nameBytes.Length), (ushort)value.Length);
		value.CopyTo (descriptor, 6 + nameBytes.Length);
		return descriptor;
	}

	// The data of an Extended Content Description Object as text: "[name (type N, value), ...]", the value as its
	// bytes in hex, or "the sample text" for the bytes of Value. Data that is not exactly the descriptors shown (a
	// count that disagrees, a name with no terminator or two, bytes left over) is shown whole, in hex.
	static string Describe (byte[] data)
	{
		var shown = new List<string> ();
		var again = new List<byte[]> ();
		for (var at = 2; at + 2 <= data.Length;) {
			var nameLength = BinaryPrimitives.ReadUInt16LittleEndian (data.AsSpan (at));
			if (at + 6 + nameLength > data.Length)
				break;
			var name = Encoding.Unicode.GetString (data, at + 2, nameLength).TrimEnd ('\0');
			var type = BinaryPrimitives.ReadUInt16LittleEndian (data.AsSpan (at + 2 + nameLength));
			var valueLength = BinaryPrimitives.ReadUInt16LittleEndian (data.AsSpan (at + 4 + nameLength));
			if (at + 6 + nameLength + valueLength > data.Length)
				break;
			var value = data[(at + 6 + nameLength)..(at + 6 + nameLength + valueLength)];
			shown.Add ($"{name} (type {type}, {(value.AsSpan ().SequenceEqual (Text (Value)) ? "the sample text" : Convert.ToHexString (value))})");
			again.Add (Descriptor (name, type, value));
			at += 6 + nameLength + valueLength;
		}

		return data.AsSpan ().SequenceEqual (Descriptors ([.. again])) ? $"[{string.Join (", ", shown)}]" : Convert.ToHexString (data);
	}

	// UTF-16LE text with its two-byte terminator.
	static byte[] Text (string text) => Encoding.Unicode.GetBytes (text + "\0");

	// The data of an Extended Content Description Object: the count, then the descriptors.
	static byte[] Descriptors (params byte[][] descriptors) =>
		[(byte)descriptors.Length, 0, .. descriptors.SelectMany (d => d)];

	static byte[] FileHolding (params byte[][] descriptors) =>
		AsfTestBuilder.CreateWmaFile (AsfTestBuilder.CreateObject (AsfGuids.ExtendedContentDescriptionObject, Descriptors (descriptors)));

	// The data of the file's one Extended Content Description Object, found by its GUID: the object's 64-bit size
	// follows the GUID and counts the 24-byte object header (ASF specification §3.11).
	static byte[] ExtendedContentDescription (byte[] file) => ObjectData (file, ExtendedContentDescriptionGuid);

	static byte[] ObjectData (byte[] file, byte[] guid)
	{
		Assert.AreEqual (1, Bytes.Count (file, guid), "objects of the GUID in the file");
		var at = file.AsSpan ().IndexOf (guid);
		var size = (int)BinaryPrimitives.ReadUInt64LittleEndian (file.AsSpan (at + 16));
		return file[(at + 24)..(at + size)];
	}
}
