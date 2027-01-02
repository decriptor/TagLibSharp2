// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2;

namespace TagLibSharp2.Tests.Core;

[TestClass]
[TestCategory ("Unit")]
public class TagValidationTests
{
	[TestMethod]
	public void ValidationResult_IsValidByDefault ()
	{
		var result = new ValidationResult ();

		Assert.IsTrue (result.IsValid);
		Assert.IsFalse (result.HasErrors);
		Assert.IsFalse (result.HasWarnings);
		Assert.AreEqual (0, result.ErrorCount);
		Assert.AreEqual (0, result.WarningCount);
	}

	[TestMethod]
	public void ValidationResult_AddError_SetsHasErrors ()
	{
		var result = new ValidationResult ();

		result.AddError ("Field", "Error message");

		Assert.IsFalse (result.IsValid);
		Assert.IsTrue (result.HasErrors);
		Assert.AreEqual (1, result.ErrorCount);
	}

	[TestMethod]
	public void ValidationResult_AddWarning_SetsHasWarnings ()
	{
		var result = new ValidationResult ();

		result.AddWarning ("Field", "Warning message");

		Assert.IsFalse (result.IsValid);
		Assert.IsTrue (result.HasWarnings);
		Assert.AreEqual (1, result.WarningCount);
	}

	[TestMethod]
	public void ValidationResult_AddInfo_DoesNotAffectValidity ()
	{
		var result = new ValidationResult ();

		result.AddInfo ("Field", "Info message");

		Assert.IsTrue (result.IsValid);
		Assert.IsFalse (result.HasErrors);
		Assert.IsFalse (result.HasWarnings);
		Assert.HasCount (1, result.AllIssues);
	}

	// Informational messages never decide validity, however many there are and whatever else the result holds (#333).
	[TestMethod]
	[DataRow (2, 0, 0, true)]
	[DataRow (1, 1, 0, false)]
	[DataRow (1, 0, 1, false)]
	[DataRow (0, 1, 1, false)]
	[DataRow (2, 1, 1, false)]
	public void ValidationResult_IsValid_CountsErrorsAndWarningsOnly (int infos, int warnings, int errors, bool valid)
	{
		var result = new ValidationResult ();
		for (var i = 0; i < infos; i++)
			result.AddInfo ("Field", "Info message");
		for (var i = 0; i < warnings; i++)
			result.AddWarning ("Field", "Warning message");
		for (var i = 0; i < errors; i++)
			result.AddError ("Field", "Error message");

		Assert.AreEqual (valid, result.IsValid);
		Assert.AreEqual (errors > 0, result.HasErrors);
		Assert.AreEqual (warnings > 0, result.HasWarnings);
		Assert.HasCount (infos + warnings + errors, result.AllIssues);
	}

	[TestMethod]
	public void ValidationResult_GetIssues_FiltersBySeverity ()
	{
		var result = new ValidationResult ();
		result.AddError ("Field1", "Error");
		result.AddWarning ("Field2", "Warning");
		result.AddInfo ("Field3", "Info");

		var errors = result.GetIssues (ValidationSeverity.Error).ToList ();
		var warnings = result.GetIssues (ValidationSeverity.Warning).ToList ();

		Assert.HasCount (1, errors);
		Assert.HasCount (1, warnings);
	}

	[TestMethod]
	public void ValidationIssue_ToString_FormatsCorrectly ()
	{
		var issue = new ValidationIssue ("Track", ValidationSeverity.Warning, "Track exceeds total", "Fix it");

		var str = issue.ToString ();

		StringAssert.Contains (str, "[Warning]");
		StringAssert.Contains (str, "Track");
		StringAssert.Contains (str, "Track exceeds total");
		StringAssert.Contains (str, "Fix it");
	}

	[TestMethod]
	public void Validate_EmptyTag_ReturnsNoIssues ()
	{
		var tag = new Id3v2Tag ();

		var result = tag.Validate ();

		Assert.IsTrue (result.IsValid);
	}

	[TestMethod]
	public void Validate_TrackExceedsTotalTracks_ReturnsWarning ()
	{
		var tag = new Id3v2Tag {
			Track = 15,
			TotalTracks = 10
		};

		var result = tag.Validate ();

		Assert.IsTrue (result.HasWarnings);
		var warnings = result.GetIssues (ValidationSeverity.Warning).ToList ();
		Assert.HasCount (1, warnings);
		Assert.AreEqual ("Track", warnings[0].Field);
	}

	[TestMethod]
	public void Validate_DiscExceedsTotalDiscs_ReturnsWarning ()
	{
		var tag = new Id3v2Tag {
			DiscNumber = 3,
			TotalDiscs = 2
		};

		var result = tag.Validate ();

		Assert.IsTrue (result.HasWarnings);
		var warnings = result.GetIssues (ValidationSeverity.Warning).ToList ();
		Assert.HasCount (1, warnings);
		Assert.AreEqual ("DiscNumber", warnings[0].Field);
	}

	[TestMethod]
	public void Validate_InvalidYear_IsNotStored ()
	{
		// A year is four digits (TYER) or the year portion of a TDRC timestamp.
		// "500" is not a year, so the property does not keep it.
		var tag = new Id3v2Tag {
			Year = "500"
		};

		Assert.IsNull (tag.Year);
		Assert.IsFalse (tag.Validate ().GetIssues (ValidationSeverity.Warning).Any (i => i.Field == "Year"));
	}

	[TestMethod]
	public void Validate_ValidYear_ReturnsNoIssues ()
	{
		var tag = new Id3v2Tag {
			Year = "2024"
		};

		var result = tag.Validate ();

		Assert.IsFalse (result.HasWarnings);
	}

	[TestMethod]
	public void Validate_InvalidIsrc_ReturnsError ()
	{
		var tag = new Id3v2Tag ();
		tag.Isrc = "INVALID";

		var result = tag.Validate ();

		Assert.IsTrue (result.HasErrors);
		var errors = result.GetIssues (ValidationSeverity.Error).ToList ();
		Assert.HasCount (1, errors);
		Assert.AreEqual ("ISRC", errors[0].Field);
	}

	[TestMethod]
	public void Validate_ValidIsrc_ReturnsNoIssues ()
	{
		var tag = new Id3v2Tag ();
		tag.Isrc = "USRC17607839"; // Valid 12-char ISRC

		var result = tag.Validate ();

		Assert.IsFalse (result.HasErrors);
	}

	[TestMethod]
	public void Validate_ValidIsrcWithDashes_ReturnsNoIssues ()
	{
		var tag = new Id3v2Tag ();
		tag.Isrc = "US-RC1-76-07839"; // Valid ISRC with dashes

		var result = tag.Validate ();

		Assert.IsFalse (result.HasErrors);
	}

	[TestMethod]
	public void Validate_UnusualBpm_ReturnsWarning ()
	{
		var tag = new Id3v2Tag ();
		tag.BeatsPerMinute = 10; // Too low

		var result = tag.Validate ();

		Assert.IsTrue (result.HasWarnings);
		var warnings = result.GetIssues (ValidationSeverity.Warning).ToList ();
		Assert.HasCount (1, warnings);
		Assert.AreEqual ("BeatsPerMinute", warnings[0].Field);
	}

	[TestMethod]
	public void Validate_ValidBpm_ReturnsNoIssues ()
	{
		var tag = new Id3v2Tag ();
		tag.BeatsPerMinute = 120;

		var result = tag.Validate ();

		Assert.IsFalse (result.HasWarnings);
	}

	[TestMethod]
	public void Validate_ValidTag_ReturnsNoIssues ()
	{
		var tag = new Id3v2Tag {
			Title = "Test Song",
			Artist = "Test Artist",
			Album = "Test Album",
			Year = "2024",
			Track = 5,
			TotalTracks = 12,
			DiscNumber = 1,
			TotalDiscs = 2
		};
		tag.Isrc = "USRC17607839";
		tag.BeatsPerMinute = 128;

		var result = tag.Validate ();

		Assert.IsTrue (result.IsValid);
	}

	// The edges of what Validate warns about. The year and tempo ranges are the ones its warnings name to the caller,
	// "1000-2200" and "20-999": a value on an end of a range is inside it, and the next value out is not.
	[TestMethod]
	[DataRow ("0999", true)]
	[DataRow ("1000", false)]
	[DataRow ("2200", false)]
	[DataRow ("2201", true)]
	public void Validate_Year_WarnsOnlyOutsideTheRangeItsWarningNames (string year, bool warns)
	{
		var tag = new TagLibSharp2.Xiph.VorbisComment { Year = year };
		Assert.AreEqual (year, tag.Year, "the tag holds the year it was given");

		var issues = tag.Validate ().AllIssues.Where (issue => issue.Field == "Year").ToList ();

		Assert.HasCount (warns ? 1 : 0, issues);
		if (warns) {
			Assert.AreEqual (ValidationSeverity.Warning, issues[0].Severity);
			Assert.AreEqual ($"Year ({year}) is outside reasonable range (1000-2200)", issues[0].Message);
		}
	}

	[TestMethod]
	[DataRow (19u, true)]
	[DataRow (20u, false)]
	[DataRow (999u, false)]
	[DataRow (1000u, true)]
	public void Validate_BeatsPerMinute_WarnsOnlyOutsideTheRangeItsWarningNames (uint bpm, bool warns)
	{
		var tag = new TagLibSharp2.Xiph.VorbisComment { BeatsPerMinute = bpm };

		var issues = tag.Validate ().AllIssues.Where (issue => issue.Field == "BeatsPerMinute").ToList ();

		Assert.HasCount (warns ? 1 : 0, issues);
		if (warns) {
			Assert.AreEqual (ValidationSeverity.Warning, issues[0].Severity);
			Assert.AreEqual ($"BPM ({bpm}) is outside typical range (20-999)", issues[0].Message);
		}
	}

	// An ISRC is twelve characters: two for the country, three for the registrant, two for the year and five for the
	// designation; the hyphens it is printed with are not part of it (ISO 3901). One character fewer or more is an
	// error, with the hyphens or without, and the error counts the characters the rule is about: neither the hyphens
	// nor the spaces around the value.
	[TestMethod]
	[DataRow ("USRC1760783", 11)]
	[DataRow ("USRC17607839", 12)]
	[DataRow ("USRC176078390", 13)]
	[DataRow ("US-RC1-76-0783", 11)]
	[DataRow ("US-RC1-76-07839", 12)]
	[DataRow ("US-RC1-76-078390", 13)]
	[DataRow ("  US-RC1-76-078 ", 10)]
	public void Validate_Isrc_IsAnErrorUnlessItHasTwelveCharacters (string isrc, int characters)
	{
		var tag = new TagLibSharp2.Xiph.VorbisComment { Isrc = isrc };

		var issues = tag.Validate ().AllIssues.Where (issue => issue.Field == "ISRC").ToList ();

		Assert.HasCount (characters == 12 ? 0 : 1, issues);
		if (characters != 12) {
			Assert.AreEqual (ValidationSeverity.Error, issues[0].Severity);
			Assert.AreEqual ($"ISRC must be 12 characters (found {characters})", issues[0].Message);
		}
	}
}
