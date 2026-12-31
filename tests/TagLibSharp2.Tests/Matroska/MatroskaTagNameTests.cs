// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Matroska;
using static TagLibSharp2.Tests.TestBuilders.Matroska;

namespace TagLibSharp2.Tests.Matroska;

/// <summary>
/// The TagName each text member is stored under, against the Matroska tagging specification's list of official tags
/// (https://www.matroska.org/technical/tagging.html): COMMENT "any comment related to the content", REMIXED_BY
/// "interpreted, remixed, or otherwise modified by", ENCODER_SETTINGS "a list of the settings used for encoding this
/// item", INITIAL_KEY "the initial key that a musical track starts in", DATE_TAGGED "the time that the tags were done
/// for this item", and so on for each name below. On a file ffmpeg 9.1 wrote, with a target-30 Tag holding these
/// seventeen names, exiftool 13.71 prints each under its own label (Comment, Genre, Copyright, Description, Lyrics,
/// Subtitle, Conductor, Publisher, Encoded By, Encoder Settings, Remixed By, ISRC, Catalog Number, Barcode, Initial
/// Key, Mood, Date Tagged) and ffprobe 9.1 prints all seventeen by name.
/// </summary>
public partial class MatroskaFileTests
{
	// A value with a letter outside ASCII: a TagString is a UTF-8 string (RFC 9559, TagString).
	const string NamedValue = "Val\u00E9e";

	[TestMethod]
	[DataRow ("Comment", "COMMENT")]
	[DataRow ("Genre", "GENRE")]
	[DataRow ("Copyright", "COPYRIGHT")]
	[DataRow ("Description", "DESCRIPTION")]
	[DataRow ("Lyrics", "LYRICS")]
	[DataRow ("Subtitle", "SUBTITLE")]
	[DataRow ("Conductor", "CONDUCTOR")]
	[DataRow ("Publisher", "PUBLISHER")]
	[DataRow ("EncodedBy", "ENCODED_BY")]
	[DataRow ("EncoderSettings", "ENCODER_SETTINGS")]
	[DataRow ("Remixer", "REMIXED_BY")]
	[DataRow ("Isrc", "ISRC")]
	[DataRow ("CatalogNumber", "CATALOG_NUMBER")]
	[DataRow ("Barcode", "BARCODE")]
	[DataRow ("InitialKey", "INITIAL_KEY")]
	[DataRow ("Mood", "MOOD")]
	[DataRow ("DateTagged", "DATE_TAGGED")]
	public void TextMember_IsStoredUnderTheTaggingSpecsName_InTheTracksTag (string property, string name)
	{
		var p = typeof (MatroskaTag).GetProperty (property)!;
		var original = AlbumLayout (null, TagElement (50, SimpleTag ("TITLE", "Album")), TagElement (30, SimpleTag ("TITLE", "Track")));
		var file = MatroskaFile.Read (original).File!;

		p.SetValue (file.Tag, NamedValue);
		var saved = file.Render (original).ToArray ();

		// One SimpleTag of that name, after the TITLE of the Tag at TargetTypeValue 30 (the track); the album's Tag is as
		// it was.
		Assert.AreEqual (1, Kit.Bytes.Count (saved, TagElement (30, SimpleTag ("TITLE", "Track"), SimpleTag (name, NamedValue))), $"{property} did not write {name} in the track's Tag");
		Assert.AreEqual (1, Kit.Bytes.Count (saved, TagElement (50, SimpleTag ("TITLE", "Album"))), "the album's Tag");
		Assert.AreEqual (1, Kit.Bytes.Count (saved, System.Text.Encoding.UTF8.GetBytes (NamedValue)), "the value is in the file once");

		var read = MatroskaFile.Read (AlbumLayout (null, TagElement (30, SimpleTag (name, NamedValue)))).File!.Tag;
		Assert.AreEqual (NamedValue, p.GetValue (read), $"{property} does not read {name}");
	}
}
