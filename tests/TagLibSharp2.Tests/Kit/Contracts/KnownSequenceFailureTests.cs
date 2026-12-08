// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

namespace TagLibSharp2.Tests.Kit.Contracts;

/// <summary>A known sequence failure is matched on what failed, never on the seed that found it.</summary>
[TestClass]
[TestCategory ("Kit")]
public sealed class KnownSequenceFailureTests
{
	static readonly KnownSequenceFailure Emptied = SaveSequenceTests.Known.Single (known => known.Issue == 269 && known.Property == SequenceProperty.BytesFreshLonger);

	static readonly KnownSequenceFailure RoleFrames = new (1, "*", "*", "*", SequenceProperty.SavedOutput, "roles") { Expect = "frame TMCL" };

	static readonly KnownSequenceFailure V24Frames = new (2, "*", "*", "*", SequenceProperty.SavedOutput, "v2.4") { Expect = "frame TSOP" };

	static SaveSequence.Report Malformed (params string[] problems) =>
		new ("mp3.v23", 1, "path", false, [], new SaveSequence.Failure (2, ["title"], SequenceProperty.SavedOutput,
			$"the saved file is malformed: {problems.Length} problem(s)\n  " + string.Join ("\n  ", problems), true));

	static readonly KnownSequenceFailure[] OwnRead = [.. SaveSequenceTests.Known.Where (known => known.Issue == 282)];

	static SaveSequence.Report Report (string fixture, int seed, SequenceProperty property, params string[] pending) =>
		Report (fixture, "path", untagged: true, seed, property, pending);

	static SaveSequence.Report Report (string fixture, string read, bool untagged, int seed, SequenceProperty property, params string[] pending) =>
		Report (fixture, read, untagged, seed, property, afterASave: true, pending);

	static SaveSequence.Report Report (string fixture, string read, bool untagged, int seed, SequenceProperty property, bool afterASave, params string[] pending)
	{
		var direction = property switch {
			SequenceProperty.BytesFreshShorter => "shorter",
			SequenceProperty.BytesSameLength => "the same length",
			_ => "longer",
		};
		return new (fixture, seed, read, untagged, [], new SaveSequence.Failure (2, pending, property, $"step 2: the save wrote 1B, a fresh read is {direction}: 2B", afterASave));
	}

	[TestMethod]
	public void Emptied_RecognisesTheBugUnderASeedOtherThanTheOneThatFoundIt ()
	{
		// Seed 6 empties flac.bare's view-created tag at step 2 (an entry keyed on seed 3 missed it).
		var report = SaveSequence.Run (FormatRegistry.Named ("flac.bare"), 6, 8);

		Assert.IsTrue (Emptied.Explains (report), report.ToString ());
	}

	[TestMethod]
	[DataRow ("flac.bare", SequenceProperty.BytesFreshLonger, "title", DisplayName = "no emptying edit")]
	[DataRow ("flac.bare", SequenceProperty.BytesSameLength, "clear", DisplayName = "other bytes, same length")]
	[DataRow ("flac.bare", SequenceProperty.BytesFreshShorter, "clear", DisplayName = "the fresh read writes less")]
	[DataRow ("flac.bare", SequenceProperty.Threw, "clear", DisplayName = "the save threw")]
	[DataRow ("flac", SequenceProperty.BytesFreshLonger, "clear", DisplayName = "a file that had a tag")]
	public void Emptied_DoesNotHideAnotherFailureUnderTheSameSeed (string fixture, SequenceProperty property, string edit) =>
		Assert.IsFalse (Emptied.Explains (Report (fixture, 3, property, edit)));

	[TestMethod]
	[DataRow ("clear")]
	[DataRow ("title-null")]
	[DataRow ("set:Title=<null>")]
	[DataRow ("set:Performers=[]")]
	[DataRow ("set:Title=\"\"")]
	public void Emptied_MatchesAnyEmptyingEditAmongThePending (string edit)
	{
		Assert.IsTrue (Emptied.Explains (Report ("corpus:dir/untagged.flac", 11, SequenceProperty.BytesFreshLonger, "title", edit)));
		Assert.IsFalse (Emptied.Explains (Report ("corpus:dir/untagged.mp3", 11, SequenceProperty.BytesFreshLonger, "title", edit)));
	}

	// The fresh read keeps a frameless tag and the save wrote fewer bytes. Both lines are the emptied tag.
	[TestMethod]
	public void Emptied_AFramelessFileThatIsAlsoShorter_IsTheSameBug ()
	{
		var frameless = SaveSequenceTests.Known.Single (known => known.Issue == 269 && known.Property == SequenceProperty.SavedOutput && known.UntaggedOnly);
		var report = new SaveSequence.Report ("mp3.bare", 1, "path", true, [], new SaveSequence.Failure (2, ["clear"], SequenceProperty.SavedOutput,
			"step 2: 2 problem(s)\n  ID3v2 at 0: the tag holds no frame\n  the save wrote 1B, a fresh read is longer: 2B", true));

		Assert.IsTrue (frameless.Explains (report), report.ToString ());
	}

	[TestMethod]
	public void Frameless_DoesNotExplainAByteMismatchOnATaggedFile ()
	{
		var broad = SaveSequenceTests.Known.Single (known => known.Issue == 269 && known.Property == SequenceProperty.SavedOutput && !known.UntaggedOnly);

		Assert.IsFalse (broad.ExplainsLine ("the save wrote 1B, a fresh read is longer: 2B"));
	}

	[TestMethod]
	public void Emptied_DoesNotHideTheSameFailureOnAFileThatHadATag ()
	{
		// The fixture matches the entry. Only UntaggedOnly keeps the tagged file out.
		var tagged = Report ("flac.bare", "path", untagged: false, 11, SequenceProperty.BytesFreshLonger, "clear");
		var bare = Report ("flac.bare", "path", untagged: true, 11, SequenceProperty.BytesFreshLonger, "clear");

		Assert.IsTrue (Emptied.Explains (bare), bare.ToString ());
		Assert.IsFalse (Emptied.Explains (tagged), tagged.ToString ());
	}

	[TestMethod]
	[DataRow ("wma", 4)]
	[DataRow ("wma.bare", 6)]
	public void OwnRead_RecognisesTheBugUnderEverySeedThatReachesIt (string fixture, int seed)
	{
		var report = SaveSequence.Run (FormatRegistry.Named (fixture), seed, 8);

		Assert.IsTrue (OwnRead.Any (known => known.Explains (report)), report.ToString ());
	}

	[TestMethod]
	[DataRow ("path")]
	[DataRow ("async-path")]
	public void OwnRead_DoesNotHideTheSameDivergenceAfterAnotherRead (string read)
	{
		Assert.IsTrue (OwnRead.Any (known => known.Explains (Report ("wma", "format-path", untagged: false, 4, SequenceProperty.BytesSameLength, "performers"))));
		Assert.IsFalse (OwnRead.Any (known => known.Explains (Report ("wma", read, untagged: false, 4, SequenceProperty.BytesSameLength, "performers"))));
	}

	[TestMethod]
	public void Judge_ASequenceThatHeld_Passes ()
	{
		var report = new SaveSequence.Report ("flac", 1, "path", false, [], null);

		Assert.AreEqual ((UnitTestOutcome.Passed, (string?)null), SaveSequenceTests.Judge (report, [Emptied]));
	}

	[TestMethod]
	public void Judge_AFailureAnEntryExplains_IsInconclusiveAndNamesItsIssue ()
	{
		var report = Report ("flac.bare", "path", untagged: true, 6, SequenceProperty.BytesFreshLonger, afterASave: true, "title", "clear");

		var (outcome, message) = SaveSequenceTests.Judge (report, [Emptied]);

		Assert.AreEqual (UnitTestOutcome.Inconclusive, outcome);
		StringAssert.StartsWith (message, "known failure #269");
	}

	[TestMethod]
	public void Judge_AFailureNoEntryExplains_Fails ()
	{
		var report = Report ("flac.bare", "path", untagged: true, 6, SequenceProperty.BytesSameLength, afterASave: true, "title");

		var (outcome, message) = SaveSequenceTests.Judge (report, [Emptied, .. OwnRead]);

		Assert.AreEqual (UnitTestOutcome.Failed, outcome);
		StringAssert.Contains (message, "flac.bare seed 6");
	}

	[TestMethod]
	public void Emptied_DoesNotHideAFailureOfAFirstSave () =>
		Assert.IsFalse (Emptied.Explains (Report ("flac.bare", "path", untagged: true, 0, SequenceProperty.BytesFreshLonger, afterASave: false, "clear")));

	[TestMethod]
	public void Judge_AFailureWhoseLinesTwoEntriesExplain_IsInconclusiveAndNamesBoth ()
	{
		var report = Malformed ("ID3v2 at 0: frame TSOP, which only v2.4 defines, in a v2.3 tag", "ID3v2 at 0: frame TMCL, which only v2.4 defines, in a v2.3 tag");

		var (outcome, message) = SaveSequenceTests.Judge (report, [RoleFrames, V24Frames]);

		Assert.AreEqual (UnitTestOutcome.Inconclusive, outcome);
		StringAssert.StartsWith (message, $"known failure {RoleFrames}, {V24Frames}");
	}

	[TestMethod]
	public void Judge_AFailureWithALineNoEntryExplains_Fails ()
	{
		var report = Malformed ("ID3v2 at 0: frame TSOP, which only v2.4 defines, in a v2.3 tag", "ID3v2 at 0: the tag ends past the end of the file");

		var (outcome, _) = SaveSequenceTests.Judge (report, [RoleFrames, V24Frames]);

		Assert.AreEqual (UnitTestOutcome.Failed, outcome);
	}
}
