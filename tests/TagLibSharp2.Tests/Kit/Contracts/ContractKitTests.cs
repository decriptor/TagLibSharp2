// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Reflection;
using TagLibSharp2.Core;
using TagLibSharp2.Mpeg;
using TagLibSharp2.Riff;
using TagLibSharp2.Tests.Core;

namespace TagLibSharp2.Tests.Kit.Contracts;

/// <summary>The contract kit's own parts do what the contracts rely on.</summary>
[TestClass]
[TestCategory ("Kit")]
public sealed class ContractKitTests
{
	static readonly string[] Mp3Variants = ["view", "Id3v2Tag", "Id3v2Tag.v3", "Id3v2Tag.v4", "Id3v1Tag", "Id3v1Tag.new"];
	static readonly string[] WavStoreEdits = ["drop:InfoTag", "new:InfoTag", "drop:Id3v2Tag", "new:Id3v2Tag.v3", "new:Id3v2Tag.v4"];

	[TestMethod]
	[DataRow ("mp3.bare", new[] { "mp3.bare" }, true)]
	[DataRow ("mp3.bare", new[] { "*" }, true)]
	[DataRow ("mp3.bare", new[] { "*.bare" }, true)]
	[DataRow ("mp3.bare", new[] { "aac.bare|mp3.bare" }, true)]
	[DataRow ("mp3.bare", new[] { "mp3" }, false)]
	[DataRow ("mp3.bare", new[] { "mp3.*|aac" }, true)]
	[DataRow ("mp3.v23", new[] { "mp3.v2" }, false)]
	[DataRow ("mp3.v23", new[] { "mp3.v23", "path" }, true)]
	[DataRow ("mp3.v23", new[] { "mp3.v23", "span" }, false)]
	public void KnownFailure_MatchesARowByItsLeadingArguments (string fixture, string[] patterns, bool expected)
	{
		var entry = new KnownFailureAttribute (1, patterns);

		Assert.AreEqual (expected, entry.Matches ([fixture, "path", "extra"]));
	}

	[TestMethod]
	[DataRow ("x: 2 problem(s)\n  set Pictures: a\n  set Pictures: b", true)]
	[DataRow ("x: 2 problem(s)\n  set Pictures: a\n  set Composer: b", false)]
	[DataRow ("Assertion failed.\nthe second save wrote 1B, a fresh read 2B", false)]
	[DataRow ("Assertion failed.\nset Pictures: the object reported", true)]
	public void KnownFailure_ExplainsOnlyTheFailureItExpects (string message, bool expected) =>
		Assert.AreEqual (expected, new KnownFailureAttribute (1, "*") { Expect = "set Pictures:" }.Explains (message));

	[TestMethod]
	public void KnownFailure_WithoutAnExpectExplainsNothing () =>
		Assert.IsFalse (new KnownFailureAttribute (1, "*").Explains ("x: 1 problem(s)\n  anything"));

	[TestMethod]
	public void KnownFailure_DoesNotMatchARowWithFewerArguments () =>
		Assert.IsFalse (new KnownFailureAttribute (1, "a", "b").Matches (["a"]));

	/// <summary>
	/// Every known failure in the suite names a filed issue and says what its failure says: an entry with no issue or no
	/// Expect would hide whatever fails in its rows.
	/// </summary>
	[TestMethod]
	public void KnownFailures_EachNameAnIssueAndWhatTheFailureSays ()
	{
		var entries = KnownFailureEntries ();

		var unnamed = entries.Where (e => e.Entry.Issue <= 0 || string.IsNullOrWhiteSpace (e.Entry.Expect))
			.Select (e => $"{e.Method.DeclaringType!.Name}.{e.Method.Name}: issue {e.Entry.Issue}, Expect \"{e.Entry.Expect}\"").ToList ();

		Assert.IsNotEmpty (entries, "no known failure found: the reflection walk is broken");
		Assert.IsEmpty (unnamed, "known failures without an issue or an Expect:\n  " + string.Join ("\n  ", unnamed));
	}

	/// <summary>
	/// Every known failure matches some built row: an entry whose keys meet no row the method runs (a save and a read
	/// that the rows never pair) says nothing and would never report its fix.
	/// </summary>
	[TestMethod]
	[TestCategory ("Contract")]
	public void KnownFailures_EachMatchABuiltRow ()
	{
		var dead = KnownFailureEntries ()
			.Where (e => !BuiltRows (e.Method).Any (row => e.Entry.Matches (row)))
			.Select (e => $"{e.Method.DeclaringType!.Name}.{e.Method.Name}: #{e.Entry.Issue} [{string.Join (", ", e.Entry.Row)}]")
			.ToList ();

		Assert.IsEmpty (dead, "known failures that match no built row:\n  " + string.Join ("\n  ", dead));
	}

	/// <summary>
	/// Each listed known failure names only rows its method runs, and every list belongs to an entry: a line left behind
	/// after the rows change would cover nothing.
	/// </summary>
	[TestMethod]
	public void KnownFailureLists_NameOnlyRowsTheirMethodRuns ()
	{
		var entries = KnownFailureEntries ().Where (e => e.Entry.Listed.Length > 0).ToList ();
		var problems = entries.SelectMany (e => {
			var rows = BuiltRows (e.Method).Select (row => string.Join (' ', row.Select (value => Convert.ToString (value, System.Globalization.CultureInfo.InvariantCulture)))).ToHashSet ();
			return KnownFailureRows.Rows (e.Entry.Listed).Where (row => !rows.Contains (row)).Select (row => $"{e.Entry.Listed}: {row}");
		}).ToList ();
		problems.AddRange (KnownFailureRows.Names.Where (name => !entries.Any (e => e.Entry.Listed == name)).Select (name => $"{name}: no entry uses it"));

		ContractRows.AssertNone (problems, "known-failure lists");
	}

	static readonly KnownFailureAttribute Wrote = new (1, "*") { Expect = "the second save wrote", Why = "w" };
	static readonly KnownFailureAttribute Refused = new (2, "*") { Expect = "Cannot save this" };

	[TestMethod]
	public void Apply_AFailureAnEntryExplains_IsInconclusiveAndNamesItsIssue ()
	{
		var (outcome, message) = ContractTestMethodAttribute.Apply ([Wrote], UnitTestOutcome.Failed, "the second save wrote 1B, a fresh read 2B", corpus: false);

		Assert.AreEqual (UnitTestOutcome.Inconclusive, outcome);
		Assert.AreEqual ("known failure #1 (w)", message);
	}

	[TestMethod]
	[DataRow (false)]
	[DataRow (true)]
	public void Apply_AFailureNoEntryExplains_StaysFailed (bool corpus)
	{
		var (outcome, message) = ContractTestMethodAttribute.Apply ([Wrote], UnitTestOutcome.Failed, "the first save failed: refused", corpus);

		Assert.AreEqual (UnitTestOutcome.Failed, outcome);
		StringAssert.Contains (message, "fails otherwise than its Expect");
	}

	[TestMethod]
	public void Apply_ABuiltRowThatPasses_FailsSoTheEntryIsRemoved ()
	{
		var (outcome, message) = ContractTestMethodAttribute.Apply ([Wrote], UnitTestOutcome.Passed, null, corpus: false);

		Assert.AreEqual (UnitTestOutcome.Failed, outcome);
		StringAssert.Contains (message, "now passes");
	}

	[TestMethod]
	public void Apply_ACorpusRowThatPasses_Passes ()
	{
		var (outcome, message) = ContractTestMethodAttribute.Apply ([Wrote], UnitTestOutcome.Passed, null, corpus: true);

		Assert.AreEqual (UnitTestOutcome.Passed, outcome);
		Assert.IsNull (message);
	}

	[TestMethod]
	public void Apply_ACorpusRowTwoIssuesReach_IsExplainedByEither ()
	{
		var (outcome, message) = ContractTestMethodAttribute.Apply ([Wrote, Refused], UnitTestOutcome.Failed, "the second save failed: Cannot save this MP3 file", corpus: true);

		Assert.AreEqual (UnitTestOutcome.Inconclusive, outcome);
		Assert.AreEqual ("known failure #2", message);
	}

	[TestMethod]
	public void Apply_ABuiltRowAnEntryCoversButNoLongerReaches_Fails ()
	{
		var (outcome, message) = ContractTestMethodAttribute.Apply ([Wrote, Refused], UnitTestOutcome.Failed, "the second save failed: Cannot save this MP3 file", corpus: false);

		Assert.AreEqual (UnitTestOutcome.Failed, outcome);
		StringAssert.Contains (message, "known failure #1 (w) covers this row, but its failure is gone");
	}

	[TestMethod]
	public void Apply_AListWhoseLinesTwoIssuesExplain_IsInconclusiveAndNamesBoth ()
	{
		const string Listed = "the saved file is malformed: 2 problem(s)\n  the second save wrote 1B\n  Cannot save this MP3 file";

		var (outcome, message) = ContractTestMethodAttribute.Apply ([Wrote, Refused], UnitTestOutcome.Failed, Listed, corpus: false);

		Assert.AreEqual (UnitTestOutcome.Inconclusive, outcome);
		Assert.AreEqual ("known failure #1 (w), known failure #2", message);
	}

	[TestMethod]
	public void Apply_AListWithALineNoEntryExplains_StaysFailed ()
	{
		const string Listed = "the saved file is malformed: 2 problem(s)\n  the second save wrote 1B\n  a third problem";

		var (outcome, _) = ContractTestMethodAttribute.Apply ([Wrote, Refused], UnitTestOutcome.Failed, Listed, corpus: false);

		Assert.AreEqual (UnitTestOutcome.Failed, outcome);
	}

	[TestMethod]
	public void Apply_NoEntry_LeavesTheResult ()
	{
		var (outcome, message) = ContractTestMethodAttribute.Apply ([], UnitTestOutcome.Failed, "anything", corpus: false);

		Assert.AreEqual (UnitTestOutcome.Failed, outcome);
		Assert.AreEqual ("anything", message);
	}

	[TestMethod]
	public void KnownFailure_Listed_CoversOnlyTheListedBuiltRows_AndCorpusRowsByPattern ()
	{
		var entry = new KnownFailureAttribute (282, "wma|wma.bare|corpus:*.wma", "*", "*", "*", "format-path") { Listed = "SaveAfterSave.282" };
		var listed = KnownFailureRows.Rows ("SaveAfterSave.282").First ().Split (' ');

		Assert.IsTrue (entry.Matches (listed));
		Assert.IsFalse (entry.Matches (["wma", "none", "none", "path", "format-path"]));
		Assert.IsTrue (entry.Matches (["corpus:x.wma", "none", "none", "path", "format-path"]));
	}

	// The rows a data-driven test method runs, but those of corpus files, which only some machines have.
	static IEnumerable<object?[]> BuiltRows (MethodInfo method) =>
		method.GetCustomAttributes ().OfType<ITestDataSource> ().SelectMany (source => source.GetData (method))
			.Where (row => row is not null && !(row is [string first, ..] && first.StartsWith (ContractTestMethodAttribute.CorpusPrefix, StringComparison.Ordinal)));

	static List<(MethodInfo Method, KnownFailureAttribute Entry)> KnownFailureEntries () =>
		[.. typeof (ContractKitTests).Assembly.GetTypes ()
			.SelectMany (type => type.GetMethods (BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
			.SelectMany (method => method.GetCustomAttributes<KnownFailureAttribute> ().Select (entry => (method, entry)))];

	/// <summary>
	/// On each built fixture, every ordered pair of edits has one save-after-save row, and its save must write after its
	/// read, so every pair is compared on a second save; every read meets every save it must write on; a read after which
	/// every save writes meets every first and second edit; and every read and save that must refuse has a refusal row.
	/// </summary>
	[TestMethod]
	public void SaveAfterSaveRows_CompareEveryPairOnASecondSave_AndEveryRefusalHasItsRow ()
	{
		var problems = new List<string> ();
		foreach (var fixture in FormatRegistry.Built.Where (fixture => fixture.FileType is not null)) {
			var type = fixture.FileType!;
			var rows = SaveAfterSaveContract.Rows ().Where (row => (string)row[0] == fixture.Name)
				.Select (row => (First: (string)row[1], Second: (string)row[2], Save: SaveEntry.Named ((string)row[3]), Read: ReadEntry.Named ((string)row[4]))).ToList ();
			var refusals = SaveAfterSaveContract.RefusalRows ().Where (row => (string)row[0] == fixture.Name)
				.Select (row => ((string)row[2], (string)row[3])).ToHashSet ();
			var saves = SaveEntry.All.Where (save => save.IsOn (type)).ToList ();
			var edits = Edit.For (type).Select (edit => edit.Name).ToList ();

			if (rows.Count != edits.Count * edits.Count || rows.Select (row => (row.First, row.Second)).Distinct ().Count () != rows.Count)
				problems.Add ($"{fixture.Name}: {rows.Count} rows for {edits.Count} edits");
			problems.AddRange (rows.Where (row => ContractRows.Expected (type, row.Read, row.Save).Outcome != SaveOutcome.Writes)
				.Select (row => $"{fixture.Name}: {row.First} then {row.Second} is not compared: {row.Save} must refuse after {row.Read}"));
			foreach (var save in saves) {
				var missing = ContractRows.ReadsThatWrite (save, type).Where (read => !rows.Any (row => row.Save == save && row.Read == read)).Select (read => read.Name).ToList ();
				if (missing.Count > 0)
					problems.Add ($"{fixture.Name}: {save} never meets {string.Join (", ", missing)}");
				problems.AddRange (ContractRows.ReadsThatRefuse (save, type).Where (read => !refusals.Contains ((save.Name, read.Name)))
					.Select (read => $"{fixture.Name}: no refusal row for {save} after {read}"));
			}
			foreach (var read in ReadEntry.All.Where (read => saves.All (save => ContractRows.Expected (type, read, save).Outcome == SaveOutcome.Writes))) {
				if (!rows.Where (row => row.Read == read).Select (row => row.First).ToHashSet ().SetEquals (edits))
					problems.Add ($"{fixture.Name}: {read} misses a first edit");
				if (!rows.Where (row => row.Read == read).Select (row => row.Second).ToHashSet ().SetEquals (edits))
					problems.Add ($"{fixture.Name}: {read} misses a second edit");
			}
		}

		ContractRows.AssertNone (problems, "save-after-save rows");
	}

	/// <summary>
	/// Every file type a built fixture reads as declares what a path save does after a read with no source, and why.
	/// </summary>
	[TestMethod]
	public void EveryFileType_DeclaresItsPathSaveAfterASourcelessRead ()
	{
		var undeclared = FormatRegistry.Built.Select (fixture => fixture.FileType!.Name).Distinct ()
			.Where (name => !ContractRows.PathSaveAfterSourceless.ContainsKey (name)).ToList ();

		var unexplained = ContractRows.PathSaveAfterSourceless.Where (line => string.IsNullOrWhiteSpace (line.Value.Why)).Select (line => line.Key).ToList ();

		Assert.IsEmpty (undeclared, "add a line to ContractRows.PathSaveAfterSourceless for " + string.Join (", ", undeclared));
		Assert.IsEmpty (unexplained, "lines of ContractRows.PathSaveAfterSourceless that say no why: " + string.Join (", ", unexplained));
	}

	[TestMethod]
	public void SaveEntries_AreFoundOnAFormatThatHasThemAll ()
	{
		var missing = SaveEntry.All.Where (entry => !entry.IsOn (typeof (Mp3File))).Select (entry => entry.Name).ToList ();

		Assert.IsEmpty (missing, string.Join (", ", missing));
	}

	[TestMethod]
	public void SpanSave_IsNotFoundOnAFormatWithoutIt () =>
		Assert.IsFalse (SaveEntry.Span.IsOn (typeof (WavFile)));

	[TestMethod]
	public void SpanSave_WritesFromTheBytesOnDiskNow ()
	{
		var fixture = FormatRegistry.Named ("mp3.v24");
		var (file, files) = fixture.Open (ReadEntry.PathRead);
		using (file) {
			file.Tag!.Title = "Span";

			var result = SaveEntry.Span.Save (file, fixture.SourcePath, files);

			Assert.IsTrue (result is { IsSuccess: true }, result?.Error);
			Assert.AreEqual ("Span", ((IMediaFile)MediaFile.Read (fixture.SourcePath, files).File!).Tag!.Title);
		}
	}

	[TestMethod]
	public void PathOther_LeavesTheSourceAsItWas ()
	{
		var fixture = FormatRegistry.Named ("flac");
		var (file, files) = fixture.Open (ReadEntry.PathRead);
		using (file) {
			file.Tag!.Title = "Elsewhere";

			SaveEntry.PathOther.Save (file, fixture.SourcePath, files);

			CollectionAssert.AreEqual (fixture.Bytes, files.ReadAllBytes (fixture.SourcePath));
			Assert.IsTrue (files.FileExists (SaveEntry.PathOther.Destination (fixture.SourcePath)));
		}
	}

	[TestMethod]
	public void FormatOwnRead_IsFoundWithItsOptionalParameters ()
	{
		var fixture = FormatRegistry.Named ("ogg");

		var (file, error) = ReadEntry.FormatPath.Read (fixture.Bytes, fixture.SourcePath, fixture.NewFileSystem (), fixture.FileType!);

		Assert.IsNotNull (file, error);
		file.Dispose ();
	}

	[TestMethod]
	public void TagVariants_IncludeEveryWrittenId3v2Version ()
	{
		var names = TagVariant.Of (typeof (Mp3File)).Select (variant => variant.Name).ToList ();

		CollectionAssert.IsSubsetOf (Mp3Variants, names);
	}

	[TestMethod]
	public void RandomIdentifiers_MasksOnlyThoseNoInputHolds ()
	{
		byte[] kept = [0x46, 0xAE, 0x88, 0x81, 1, 2, 3, 4, 5, 6, 7];
		byte[] drawn = [0x46, 0xAE, 0x88, 0x92, 9, 9, 9, 9, 9, 9, 9];
		byte[] file = [.. kept, 0xEE, .. drawn];

		var masked = RandomIdentifiers.MaskNew (file, kept);

		CollectionAssert.AreEqual ((byte[])[.. kept, 0xEE, 0x46, 0xAE, 0x88, 0, 0, 0, 0, 0, 0, 0, 0], masked);
	}

	[TestMethod]
	public void RandomIdentifiers_LeavesAValueWithoutTheTopBit ()
	{
		byte[] file = [0x46, 0xAE, 0x88, 0x01, 2, 3, 4, 5, 6, 7, 8];

		Assert.AreSame (file, RandomIdentifiers.MaskNew (file));
	}

	[TestMethod]
	public void FaultInjectingFileSystem_FailsTheChosenOperation ()
	{
		var files = new FaultInjectingFileSystem ();
		files.AddFile ("/a", [1, 2, 3]);
		files.Arm (1);
		using var stream = files.OpenRead ("/a");

		Assert.ThrowsExactly<IOException> (() => stream.ReadExactly (new byte[3]));

		Assert.IsTrue (files.Faulted);
		Assert.AreEqual (2, files.Operations);
	}

	[TestMethod]
	public void FaultInjectingFileSystem_Arm_StartsANewCountWithNoFault ()
	{
		var files = new FaultInjectingFileSystem ();
		files.AddFile ("/a", [1, 2, 3]);
		files.Arm (0);
		Assert.ThrowsExactly<IOException> (() => files.ReadAllBytes ("/a"));

		files.Arm (null);
		var bytes = files.ReadAllBytes ("/a");

		Assert.HasCount (3, bytes);
		Assert.IsFalse (files.Faulted);
		Assert.AreEqual (1, files.Operations);
	}

	[TestMethod]
	public void Edits_IncludeAStoredTagRemovedAndReplaced ()
	{
		var names = Edit.For (typeof (WavFile)).Select (edit => edit.Name).ToList ();

		CollectionAssert.IsSubsetOf (WavStoreEdits, names);
	}

	[TestMethod]
	public void Edit_LeavesTwoObjectsOfOneFileDescribingTheSameFile ()
	{
		var fixture = FormatRegistry.Named ("flac");
		var (a, _) = fixture.Open (ReadEntry.PathRead);
		var (b, _) = fixture.Open (ReadEntry.PathRead);
		using (a)
		using (b) {
			foreach (var edit in Edit.For (fixture.FileType!)) {
				edit.Apply (a);
				edit.Apply (b);
			}

			Assert.AreEqual (Facts.Of (a, withoutPictures: false), Facts.Of (b, withoutPictures: false));
		}
	}

	[TestMethod]
	public void Edited_WritesTheEditThroughTheLibrary ()
	{
		var bytes = FormatRegistry.Edited (".wav", () => TestBuilders.Wav.CreateMinimal (soundBytes: 64), file => file.Tag!.Title = "Built");

		Assert.AreEqual ("Built", ((IMediaFile)MediaFile.ReadFromData (bytes, "/x.wav").File!).Tag!.Title);
	}

	[TestMethod]
	public void NewFileSystem_HoldsACopy_SoAWriteInPlaceLeavesTheFixtureAsItWas ()
	{
		var fixture = FormatRegistry.Named ("flac");
		var first = fixture.Bytes[0];
		var files = fixture.NewFileSystem ();

		using (var stream = files.OpenReadWrite (fixture.SourcePath))
			stream.WriteByte ((byte)~first);

		Assert.AreEqual (first, fixture.Bytes[0]);
		Assert.AreEqual ((byte)~first, files.ReadAllBytes (fixture.SourcePath)[0]);
	}
}
