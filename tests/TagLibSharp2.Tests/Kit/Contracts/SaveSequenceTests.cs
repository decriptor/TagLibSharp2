// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Globalization;

namespace TagLibSharp2.Tests.Kit.Contracts;

/// <summary>
/// <see cref="SaveSequence"/> on every built fixture, a few seeds each, and on the corpus with as many seeds as
/// <see cref="SeedsVariable"/> asks for (the nightly run sets it). A failure prints the seed and every step, and
/// <c>dotnet exec TagLibSharp2.Tests.dll kit-seq</c> runs the same sequence on any file.
/// </summary>
[TestClass]
public sealed class SaveSequenceTests
{
	/// <summary>The environment variable that sets how many seeds each corpus file runs.</summary>
	public const string SeedsVariable = "TAGLIBSHARP2_SEQUENCE_SEEDS";

	const int BuiltSeeds = 3;

	// The seeds KnownSequenceFailures_EachStillHappens searches for each entry's bug.
	const int StaleSeeds = 48;
	const int Steps = 8;

	public static IEnumerable<object[]> Built () =>
		from fixture in FormatRegistry.Built
		where fixture.FileType is not null
		from seed in Enumerable.Range (1, BuiltSeeds)
		select new object[] { fixture.Name, seed };

	/// <summary>Every corpus file × <see cref="CorpusSeeds"/> seeds, or one row that is inconclusive when there is no corpus.</summary>
	public static IEnumerable<object[]> FromCorpus () =>
		FormatRegistry.FromCorpus.Count == 0
			? [[NoCorpus, 0]]
			: from fixture in FormatRegistry.FromCorpus
			  from seed in Enumerable.Range (1, CorpusSeeds)
			  select new object[] { fixture.Name, seed };

	const string NoCorpus = "no corpus";

	static int CorpusSeeds =>
		int.TryParse (Environment.GetEnvironmentVariable (SeedsVariable), NumberStyles.None, CultureInfo.InvariantCulture, out var seeds) && seeds > 0 ? seeds : 1;

	/// <summary>
	/// The sequence failures filed issues explain, keyed on what failed: a seed that reaches the same bug is recognised,
	/// a seed that reaches another bug is not hidden, and <see cref="KnownSequenceFailures_EachStillHappens"/> fails
	/// an entry once its bug is fixed.
	/// </summary>
	internal static readonly KnownSequenceFailure[] Known = [
		// #269: an untagged file, a step after a save wrote the tag the view created, an emptying edit among the pending
		// ones, and a fresh read that writes more (it keeps the emptied tag).
		// Only FLAC's empty comment is a longer file with no frameless line. An ID3v2 carrier's emptied tag holds no frame.
		new (269, "flac.bare|flac.picture|corpus:*.flac", "*", Emptying, SequenceProperty.BytesFreshLonger, SaveAfterSaveContract.EmptiedWhy) { UntaggedOnly = true, AfterASaveOnly = true, Expect = "a fresh read is longer" },
		// The same bug also leaves the emptied tag frameless. The longer fresh read counts only together with that line.
		new (269, Untagged, "*", Emptying, SequenceProperty.SavedOutput, SaveAfterSaveContract.EmptiedWhy) { UntaggedOnly = true, AfterASaveOnly = true, Expect = KnownIssues.Frameless + "|a fresh read is longer" },
		// #282: ASF after the format's own read, a step after a save over the source: the second save writes other header
		// objects than a fresh read of the file the first wrote. The bug needs no particular edit (seeds 4 to 12 of wma
		// reach it with disjoint edits), so the edits are not narrowed; the read, the earlier save and the property are.
		new (282, OwnReadDiverges, OwnRead, "*", SequenceProperty.BytesSameLength, OwnReadWhy) { AfterASaveOnly = true, Expect = "a fresh read is the same length" },
		new (282, OwnReadDiverges, OwnRead, "*", SequenceProperty.BytesFreshLonger, OwnReadWhy) { AfterASaveOnly = true, Expect = "a fresh read is longer" },
		// The saved files that are malformed (SavedOutput), by what the problem says: any step whose save leaves an ID3v2
		// tag with no frame (#269), writes a performer-role frame (#263; a step can set PerformersRole) or another
		// v2.4-only frame (#271) in a v2.3 tag, or merges a chained Ogg file (#298).
		new (269, Id3v2Carriers, "*", "*", SequenceProperty.SavedOutput, KnownIssues.FramelessWhy) { Expect = KnownIssues.Frameless },
		new (263, Id3v2Carriers, "*", "*", SequenceProperty.SavedOutput, KnownIssues.PerformerRoleFramesWhy) { Expect = KnownIssues.PerformerRoleFrames },
		new (271, Id3v2Carriers, "*", "*", SequenceProperty.SavedOutput, KnownIssues.V24FramesWhy) { Expect = KnownIssues.V24Frames },
		new (298, KnownIssues.Chained, "*", "*", SequenceProperty.SavedOutput, KnownIssues.ChainMergedWhy) { Expect = KnownIssues.ChainMerged },
		// #299: every save of a header-only Ogg stream, the fresh read's first among them, clears its EOS flag.
		new (299, KnownIssues.HeaderOnlyOgg, "*", "*", SequenceProperty.SavedOutput, KnownIssues.EosLostWhy) { Expect = KnownIssues.EosLost },
	];

	// The formats whose stored ID3v2 tag the sequences write, built and from the corpus.
	const string Id3v2Carriers = KnownIssues.Id3v2CarrierFamilies + "|" + KnownIssues.CorpusId3v2;

	// #269's ID3v2 fixtures: the built files with no tag, and the corpus files of the same formats (UntaggedOnly keeps a
	// tagged one out; FLAC has its own BytesFreshLonger entry above because it writes no ID3v2 tag).
	const string Untagged = "aac.bare|dff.bare|dsf.bare|mp3.bare|mpg.bare|" + KnownIssues.CorpusId3v2Bare;
	const string OwnReadDiverges = "wma|wma.bare|" + KnownIssues.CorpusAsf;
	const string OwnRead = "format-path";
	const string OwnReadWhy = "after the format's own read, a save after a save differs from a fresh read of the file it wrote";

	/// <summary>The edits that empty a member or the whole tag: the named ones, and a member set to its cleared or empty value.</summary>
	internal const string Emptying = "clear|title-null|custom-remove|pictures-none|set:*=<null>|set:*=[]|set:*=pictures:|set:*=False|set:*=\"\"";

	[TestMethod]
	public void Id3v2Carriers_CoverAviAndTheExtensionAliases ()
	{
		foreach (var name in new[] { "avi", "avi.id3", "corpus:album/t.aiff", "corpus:album/t.aifc", "corpus:album/t.avi", "corpus:album/t.mpeg", "corpus:album/t.vob" })
			Assert.IsTrue (KnownFailureAttribute.Matches (Id3v2Carriers, name), name);
	}

	[TestMethod]
	[TestCategory ("Contract")]
	[DynamicData (nameof (Built))]
	public void Sequence_EverySaveWritesWhatAFreshReadWrites (string fixtureName, int seed) =>
		AssertSequence (fixtureName, seed, Steps);

	[TestMethod]
	[TestCategory ("Nightly")]
	[DynamicData (nameof (FromCorpus))]
	public void CorpusSequence_EverySaveWritesWhatAFreshReadWrites (string fixtureName, int seed)
	{
		if (fixtureName == NoCorpus)
			Assert.Inconclusive ($"Set {Corpus.Variable} to run the sequences on real files.");
		AssertSequence (fixtureName, seed, Steps * 2);
	}

	/// <summary>
	/// Each known failure names a filed issue and still happens: some built fixture it covers fails as it says on one
	/// of the first <see cref="StaleSeeds"/> seeds, more than the suite runs, since an entry may stand for a bug only a
	/// longer search or the corpus reaches. Once the bug is fixed, the entry fails here and is removed.
	/// </summary>
	[TestMethod]
	[TestCategory ("Contract")]
	public void KnownSequenceFailures_EachStillHappens ()
	{
		var stale = Known.Where (known => known.Issue <= 0 || known.Why.Length == 0 || !FormatRegistry.Built
				.Where (fixture => fixture.FileType is not null && known.CoversFixture (fixture.Name))
				.Any (fixture => Enumerable.Range (1, StaleSeeds).Any (seed => known.Reaches (SaveSequence.Run (fixture, seed, Steps)))))
			.ToList ();

		Assert.IsEmpty (stale, "known sequence failures that name no issue, or that no built sequence shows any more (remove them): "
			+ string.Join (", ", stale));
	}

	/// <summary>The known sequence failures active for this run (<see cref="ContractTestMethodAttribute.SwitchVariable"/>=<c>off</c> disables them).</summary>
	internal static IReadOnlyList<KnownSequenceFailure> ActiveKnown () =>
		Environment.GetEnvironmentVariable (ContractTestMethodAttribute.SwitchVariable) == "off" ? [] : Known;

	static void AssertSequence (string fixtureName, int seed, int steps)
	{
		var (outcome, message) = Judge (SaveSequence.Run (FormatRegistry.Named (fixtureName), seed, steps), ActiveKnown ());

		if (outcome == UnitTestOutcome.Inconclusive)
			Assert.Inconclusive (message ?? "");
		if (outcome == UnitTestOutcome.Failed)
			Assert.Fail (message ?? "");
	}

	/// <summary>
	/// What a sequence's <paramref name="report"/> comes to, given the <paramref name="known"/> failures: a sequence that
	/// held passes; a failure whose every problem line an entry covering it explains is inconclusive and names the
	/// entries; any other failure fails.
	/// </summary>
	internal static (UnitTestOutcome Outcome, string? Message) Judge (SaveSequence.Report report, IReadOnlyList<KnownSequenceFailure> known)
	{
		if (report.Failure is null)
			return (UnitTestOutcome.Passed, null);
		var covering = known.Where (entry => entry.Covers (report)).ToList ();
		var lines = KnownSequenceFailure.Lines (report);
		if (covering.Count > 0 && lines.All (line => covering.Any (entry => entry.ExplainsLineAmong (line, lines)))) {
			var explaining = covering.Where (entry => lines.Any (line => entry.ExplainsLineAmong (line, lines)));
			return (UnitTestOutcome.Inconclusive, $"known failure {string.Join (", ", explaining)}: {report}");
		}
		return (UnitTestOutcome.Failed, report.ToString ());
	}
}
