// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Globalization;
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

	[TestMethod]
	public void KnownFailure_DoesNotMatchAnEmptyArgumentList ()
	{
		using var _ = KnownFailureRows.WithTemporary ("Test.Empty", "aac Id3v2Tag.v3");
		Assert.IsFalse (new KnownFailureAttribute (1) { Listed = "Test.Empty" }.Matches ([]));
	}

	[TestMethod]
	public void KnownFailure_AnEmptyAlternativeExplainsNothing ()
	{
		var entry = new KnownFailureAttribute (1, "*") { Expect = "foo|" };

		Assert.IsFalse (entry.Explains ("unrelated"));
		Assert.IsTrue (entry.Explains ("foo happened"));
	}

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
			.Where (e => !CorpusOnly (e.Entry) && !BuiltRows (e.Method).Any (row => e.Entry.Matches (row)))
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
			var builtByKey = BuiltRows (e.Method)
				.ToDictionary (row => string.Join (' ', row.Select (value => Convert.ToString (value, System.Globalization.CultureInfo.InvariantCulture))), row => row, StringComparer.Ordinal);
			var rowProblems = new List<string> ();
			foreach (var row in KnownFailureRows.Rows (e.Entry.Listed)) {
				if (!builtByKey.TryGetValue (row, out var values))
					rowProblems.Add ($"{e.Entry.Listed}: {row}");
				else if (!entries.Where (other => other.Method == e.Method && other.Entry.Listed == e.Entry.Listed).Any (other => other.Entry.Matches (values)))
					rowProblems.Add ($"{e.Entry.Listed}: {row} does not match any entry's patterns");
			}
			return rowProblems;
		}).ToList ();
		problems.AddRange (KnownFailureRows.Names.Where (name => !entries.Any (e => e.Entry.Listed == name)).Select (name => $"{name}: no entry uses it"));

		ContractRows.AssertNone (problems, "known-failure lists");
	}

	[TestMethod]
	public void KnownFailure_MatchesUppercaseCorpusExtensions ()
	{
		var entry = new KnownFailureAttribute (269, "corpus:*.mp3|corpus:*.flac") { Expect = "x" };

		Assert.IsTrue (entry.Matches (["corpus:Album/TRACK01.MP3"]));
		Assert.IsTrue (entry.Matches (["corpus:SONG.FLAC"]));
		Assert.IsFalse (new KnownFailureAttribute (269, "mp3.v23") { Expect = "x" }.Matches (["MP3.V23"]));
	}

	[TestMethod]
	public void ReadBack_ASetValueThatReadsEmpty_IsNotTheClearedId3v1Failure ()
	{
		var entry = new KnownFailureAttribute (268, "*", "Id3v1Tag|Id3v1Tag.new") { Expect = "the saved file reads \"\", on the cleared step" };

		Assert.IsFalse (entry.Explains ("set Title: the object reported \"v-Title\", the saved file reads \"\""));
		Assert.IsFalse (entry.Explains ("set Title: the object reported <null>, the saved file reads \"\""));
		Assert.IsTrue (entry.Explains ("cleared Title: the object reported <null>, the saved file reads \"\", on the cleared step"));
	}

	[TestMethod]
	public void ReadBack_ARefusedFirstSave_IsNotTheClearedSpanRefusal ()
	{
		var entry = new KnownFailureAttribute (280, "*", "*", "span|span-async", "stream") { Expect = "cleared: the save failed: " + ContractRows.Refused };

		Assert.IsFalse (entry.Explains ("set: the save failed: " + ContractRows.Refused));
		Assert.IsTrue (entry.Explains ("cleared: the save failed: " + ContractRows.Refused));
	}

	[TestMethod]
	public void MemberCapability_AnEmptiedOrInventedList_IsNotTheFirstValueFailure ()
	{
		var entry = new KnownFailureAttribute (283, "m4a|m4a.*", "*") {
			Expect = "the tag keeps [Performers1]|the tag keeps [AlbumArtists1]|the tag keeps [Composers1]|the tag keeps [Genres1]",
		};

		Assert.IsFalse (entry.Explains ("Performers (ascii): set to [Performers1,Performers2], the tag keeps []"));
		Assert.IsFalse (entry.Explains ("Conductor (ascii): set to [Conductor1,Conductor2], the tag keeps [Conductor1]"));
		Assert.IsTrue (entry.Explains ("Performers (ascii): set to [Performers1,Performers2], the tag keeps [Performers1]"));
	}

	[TestMethod]
	public void FailedSave_AnInjectedFaultFromAnotherMethod_IsNotTheSourceRead ()
	{
		var entry = new KnownFailureAttribute (270, "aac|aac.*", "*", "*") {
			Expect = "threw IOException from AacTailSource.Read|threw IOException from AacTail.Locate|threw IOException from AsfFile.SaveFromSource",
		};

		Assert.IsFalse (entry.Explains ("fault at 1: threw IOException from Mp4File.SaveToFile: injected fault"));
		Assert.IsFalse (entry.Explains ("fault at 1: threw NullReferenceException from AsfFile.SaveFromSource: Object reference not set"));
		Assert.IsTrue (entry.Explains ("fault at 1: threw IOException from AacTailSource.Read: injected fault"));
		Assert.IsTrue (entry.Explains ("fault at 1: threw IOException from AacTail.Locate: injected fault"));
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
		StringAssert.Contains (message, "the first save failed: refused");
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

		var (outcome, message) = ContractTestMethodAttribute.Apply ([Wrote, Refused], UnitTestOutcome.Failed, Listed, corpus: false);

		Assert.AreEqual (UnitTestOutcome.Failed, outcome);
		StringAssert.Contains (message, "a third problem");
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
		using var _ = KnownFailureRows.WithTemporary ("Test.Listed", "aac Id3v2Tag.v3");
		var entry = new KnownFailureAttribute (263, "aac|aac.*|corpus:*.aac", "*") { Listed = "Test.Listed" };
		var listed = KnownFailureRows.Rows ("Test.Listed").First ().Split (' ');

		Assert.IsTrue (entry.Matches (listed));
		Assert.IsFalse (entry.Matches (["aac", "view"]));
		Assert.IsTrue (entry.Matches (["corpus:x.aac", "view"]));
	}

	// The rows a data-driven test method runs, but those of corpus files, which only some machines have.
	static IEnumerable<object?[]> BuiltRows (MethodInfo method) =>
		method.GetCustomAttributes ().OfType<ITestDataSource> ().SelectMany (source => source.GetData (method))
			.Where (row => row is not null && !(row is [string first, ..] && first.StartsWith (ContractTestMethodAttribute.CorpusPrefix, StringComparison.Ordinal)));

	// An entry that names only corpus files has no built row: the corpus is not in the suite until it is configured.
	static bool CorpusOnly (KnownFailureAttribute entry) =>
		entry.Row.Count > 0 && entry.Row[0].Split ('|').All (alternative => alternative.StartsWith (ContractTestMethodAttribute.CorpusPrefix, StringComparison.Ordinal));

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

			// A fixture no edit changes keeps one row for each save and read its pairs met, checked below with the rest.
			var noEdit = SaveAfterSaveContract.TakesNoEdit (fixture);
			if (noEdit ? rows.Select (row => (row.Save, row.Read)).Distinct ().Count () != rows.Count
				: rows.Count != edits.Count * edits.Count || rows.Select (row => (row.First, row.Second)).Distinct ().Count () != rows.Count)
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
			foreach (var read in ReadEntry.All.Where (read => !noEdit && saves.All (save => ContractRows.Expected (type, read, save).Outcome == SaveOutcome.Writes))) {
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
			// The bytes on disk change after the object was read. A span save has to write from those, not from the
			// bytes it saw at open.
			var changed = files.ReadAllBytes (fixture.SourcePath);
			var marker = "SPANMARK"u8.ToArray ();
			marker.CopyTo (changed, changed.Length / 2);
			files.AddFile (fixture.SourcePath, changed);

			var result = SaveEntry.Span.Save (file, fixture.SourcePath, files);

			Assert.IsTrue (result is { IsSuccess: true }, result?.Error);
			var written = files.ReadAllBytes (fixture.SourcePath);
			Assert.IsGreaterThanOrEqualTo (0, written.AsSpan ().IndexOf (marker));
			var reread = MediaFile.Read (fixture.SourcePath, files);
			using (reread.File as IDisposable)
				Assert.AreEqual ("Span", ((IMediaFile)reread.File!).Tag!.Title);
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
	public void RandomIdentifiers_ClearsTheCrcOfAMasterThatHoldsANewFileUid ()
	{
		byte[] file = [
			0x19, 0x41, 0xA4, 0x69, 0x91,
			0xBF, 0x84, 0xAA, 0xBB, 0xCC, 0xDD,
			0x46, 0xAE, 0x88, 0x92, 1, 2, 3, 4, 5, 6, 7];

		var masked = RandomIdentifiers.MaskNew (file);

		Assert.IsTrue (masked.AsSpan (7, 4).SequenceEqual (new byte[4]));
		Assert.IsTrue (masked.AsSpan (14, 8).SequenceEqual (new byte[8]));
	}

	[TestMethod]
	public void RandomIdentifiers_LeavesAClusterCrcWhenTheNewFileUidIsInALaterSibling ()
	{
		// Unknown-size Cluster with its own CRC, then Attachments whose CRC covers a new FileUID.
		byte[] file = [
			0x1F, 0x43, 0xB6, 0x75, 0xFF,
			0xBF, 0x84, 0x11, 0x22, 0x33, 0x44,
			0x19, 0x41, 0xA4, 0x69, 0x91,
			0xBF, 0x84, 0xAA, 0xBB, 0xCC, 0xDD,
			0x46, 0xAE, 0x88, 0x92, 1, 2, 3, 4, 5, 6, 7];

		var masked = RandomIdentifiers.MaskNew (file);

		Assert.IsTrue (masked.AsSpan (7, 4).SequenceEqual (new byte[] { 0x11, 0x22, 0x33, 0x44 }));
		Assert.IsTrue (masked.AsSpan (18, 4).SequenceEqual (new byte[4]));
	}

	[TestMethod]
	public void RandomIdentifiers_DoesNotWalkNonMasterBinaryPayloads ()
	{
		// AttachedFile (0x61A7) holds a FileData (0x465C) whose binary bytes look like a CRC-32 element and a new FileUID,
		// followed by a real FileUID element. The entire binary payload must stay byte-identical.
		byte[] fileData = [0x46, 0x5C, 0x91, 0xBF, 0x84, 0x11, 0x22, 0x33, 0x44, 0x46, 0xAE, 0x88, 0x91, 1, 2, 3, 4, 5, 6, 7];
		byte[] realUid = [0x46, 0xAE, 0x88, 0x92, 9, 8, 7, 6, 5, 4, 3];
		byte[] attached = [0x61, 0xA7, (byte)(0x80 | (fileData.Length + realUid.Length)), .. fileData, .. realUid];

		var masked = RandomIdentifiers.MaskNew (attached);

		Assert.IsTrue (masked.AsSpan (3, fileData.Length).SequenceEqual (fileData));
		Assert.IsTrue (masked.AsSpan (attached.Length - 8, 8).SequenceEqual (new byte[8]));
	}

	[TestMethod]
	public void RandomIdentifiers_DoesNotClearMasterCrcForFakeFileUidInsideFileData ()
	{
		// AttachedFile (0x61A7) has a real CRC-32 and a FileData payload containing a fake FileUID, with no real new FileUID.
		byte[] crc = [0xBF, 0x84, 0xAA, 0xBB, 0xCC, 0xDD];
		byte[] fileData = [0x46, 0x5C, 0x8B, 0x46, 0xAE, 0x88, 0x91, 1, 2, 3, 4, 5, 6, 7];
		byte[] attached = [0x61, 0xA7, (byte)(0x80 | (crc.Length + fileData.Length)), .. crc, .. fileData];

		var masked = RandomIdentifiers.MaskNew (attached);

		Assert.AreSame (attached, masked);
	}

	[TestMethod]
	public void RandomIdentifiers_ClearsAMasterCrcEvenWhenItFollowsTheNewFileUid ()
	{
		byte[] file = [
			0x19, 0x41, 0xA4, 0x69, 0x91,
			0x46, 0xAE, 0x88, 0x92, 1, 2, 3, 4, 5, 6, 7,
			0xBF, 0x84, 0xAA, 0xBB, 0xCC, 0xDD];

		var masked = RandomIdentifiers.MaskNew (file);

		Assert.IsTrue (masked.AsSpan (8, 8).SequenceEqual (new byte[8]));
		Assert.IsTrue (masked.AsSpan (18, 4).SequenceEqual (new byte[4]));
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

		var reread = MediaFile.ReadFromData (bytes, "/x.wav");
		using (reread.File as IDisposable)
			Assert.AreEqual ("Built", ((IMediaFile)reread.File!).Tag!.Title);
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

	/// <summary>
	/// A culture whose numbers are written as German ones are (0,5 and 1.234), made here so a test does not need the
	/// machine to have any culture's data.
	/// </summary>
	internal static CultureInfo CommaDecimal ()
	{
		var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone ();
		culture.NumberFormat.NumberDecimalSeparator = ",";
		culture.NumberFormat.NumberGroupSeparator = ".";
		culture.NumberFormat.NegativeSign = "\u2212";
		return culture;
	}

	/// <summary>
	/// What <paramref name="describe"/> gives with the thread's culture set to <paramref name="culture"/>. The culture
	/// belongs to the thread, and is put back, so no other test sees it.
	/// </summary>
	internal static T Under<T> (CultureInfo culture, Func<T> describe)
	{
		var (current, ui) = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
		try {
			(CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = (culture, culture);
			return describe ();
		} finally {
			(CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = (current, ui);
		}
	}

	/// <summary>
	/// The culture named <paramref name="name"/>, or the one <see cref="CommaDecimal"/> makes for an empty name. The test
	/// is inconclusive on a machine with no data for a named culture (invariant globalization), where it is the
	/// invariant one or is not found.
	/// </summary>
	internal static CultureInfo CultureOrInconclusive (string name)
	{
		if (name.Length == 0)
			return CommaDecimal ();
		CultureInfo culture;
		try {
			culture = CultureInfo.GetCultureInfo (name);
		} catch (CultureNotFoundException) {
			culture = CultureInfo.InvariantCulture;
		}

		if (culture.Name != name || culture.NumberFormat.NumberDecimalSeparator != ",")
			Assert.Inconclusive ($"this machine has no data for {name}; the comma-decimal row covers it");
		return culture;
	}

	// What the contracts compare as text: a value of each numeric kind a tag member has, every member of an Opus
	// view after each is set to its sample (its R128 gains are the members that hold a fraction), and the
	// description every read entry of a fixture is compared by.
	static List<string> Descriptions ()
	{
		var lines = new List<string> { TagMemberSamples.Describe (0.5), TagMemberSamples.Describe (-1234.5), TagMemberSamples.Describe (1234567u) };
		var (file, _) = FormatRegistry.Named ("opus").Open (ReadEntry.PathRead);
		using (file) {
			foreach (var member in TagMemberSamples.Settable)
				member.SetValue (file.Tag!, TagMemberSamples.Sample (member));
			lines.AddRange (TagMemberSamples.Settable.Select (member => member.Name + "=" + TagMemberSamples.Describe (member, file.Tag)));
		}

		lines.Add (FormatRegistryTests.Describe (FormatRegistry.Named ("flac.picture"), ReadEntry.PathRead) ?? "flac.picture does not read");
		return lines;
	}

	/// <summary>
	/// The descriptions are the same whatever the culture of the machine: under one that writes a half as 0,5, and under
	/// German and Turkish where the machine has them, they are what the invariant culture gives.
	/// </summary>
	[TestMethod]
	[DoNotParallelize]
	[DataRow ("")]
	[DataRow ("de-DE")]
	[DataRow ("tr-TR")]
	public void Descriptions_AreTheSameUnderEveryCulture (string cultureName)
	{
		var culture = CultureOrInconclusive (cultureName);
		var invariant = Under (CultureInfo.InvariantCulture, Descriptions);

		var (half, described) = Under (culture, () => (0.5.ToString (CultureInfo.CurrentCulture), Descriptions ()));

		Assert.AreEqual ("0,5", half, "the culture was not in force");
		CollectionAssert.Contains (invariant, "0.5");
		CollectionAssert.Contains (invariant, "R128TrackGainDb=0.5");
		CollectionAssert.AreEqual (invariant, described);
	}

	static readonly MethodInfo ReadBackRow = typeof (ReadBackContract).GetMethod (nameof (ReadBackContract.EverySetValue_ReadsBackAsTheObjectReportsIt))!;

	// The first ASCII read-back row of a built fixture through a variant.
	static object[] ReadBackRowOf (string fixtureName, string variant) =>
		ReadBackContract.Rows ().First (row => (string)row[0] == fixtureName && (string)row[1] == variant && (string)row[4] == "ascii");

	// What the runner reports for a read-back row run on a built fixture: the row is run, and the method's known
	// failures that match it are applied to how it ended (ContractTestMethodAttribute.ExecuteAsync does the same with
	// the result).
	static (UnitTestOutcome Outcome, string? Message, string? Failure) ReadBackOutcome (ContractFixture fixture, object[] row,
		Func<byte[], byte[]>? clearedFile = null, Func<PropertyInfo, object?>? cleared = null, IReadOnlyList<KnownFailureAttribute>? alsoKnown = null)
	{
		var outcome = UnitTestOutcome.Passed;
		string? failure = null;
		try {
			ReadBackContract.Check (fixture, (string)row[1], (string)row[2], (string)row[3], (string)row[4], clearedFile, cleared);
		} catch (AssertFailedException ex) {
			(outcome, failure) = (UnitTestOutcome.Failed, ex.Message);
		}

		// alsoKnown: entries a test supplies, as if they were on the row's method.
		var known = ReadBackRow.GetCustomAttributes<KnownFailureAttribute> ().Where (entry => entry.Matches (row)).Concat (alsoKnown ?? []).ToList ();
		var (applied, message) = ContractTestMethodAttribute.Apply (known, outcome, failure, corpus: false);
		return (applied, message, failure);
	}

	/// <summary>
	/// A read-back row that a known failure covers still has the file its cleared save wrote looked through: with a
	/// sample's text left in that file the row fails, and is not inconclusive under the known failure. No entry covers
	/// a read-back row whose cleared save is reached now (#370 and #384 are fixed), so the row is made to keep its disc
	/// number, by clearing that member with the value it holds, and is given an entry that says so. The text is planted
	/// in the bytes the check is given, since no writer leaves it today.
	/// </summary>
	[TestMethod]
	[DataRow ("m4a", "view")]
	[DataRow ("mp3.bare", "Id3v2Tag.v4")]
	[DataRow ("mp3.v24", "view")]
	public void ReadBack_ARowWithAKnownFailure_FailsWhenItsClearedFileStillHoldsASample (string fixtureName, string variant)
	{
		var fixture = FormatRegistry.Named (fixtureName);
		var row = ReadBackRowOf (fixtureName, variant);
		object? KeepsTheDisc (PropertyInfo member) => member.Name == "DiscNumber" ? ReadBackContract.Sample (member, "ascii") : TagMemberSamples.Cleared (member);
		KnownFailureAttribute[] entry = [DiscNumberKept (fixtureName, variant)];

		var asItIs = ReadBackOutcome (fixture, row, cleared: KeepsTheDisc, alsoKnown: entry);
		var withText = ReadBackOutcome (fixture, row, written => [.. written, .. "v-Mood"u8], KeepsTheDisc, entry);

		Assert.AreEqual (UnitTestOutcome.Inconclusive, asItIs.Outcome, asItIs.Message);
		StringAssert.Contains (asItIs.Message, "known failure #384 ", StringComparison.Ordinal);
		Assert.AreEqual (UnitTestOutcome.Failed, withText.Outcome, withText.Message);
		StringAssert.Contains (withText.Message, "the row fails otherwise than its Expect", StringComparison.Ordinal);
		StringAssert.Contains (withText.Message, "cleared DiscNumber: the tag still reports 2 after it was set to <null>", StringComparison.Ordinal);
		StringAssert.Contains (withText.Message, "cleared Mood: the saved file still holds \"v-Mood\" (utf-8)", StringComparison.Ordinal);
	}

	// A row no known failure covers fails the same way, and passes as it is.
	[TestMethod]
	public void ReadBack_ARowWithNoKnownFailure_FailsWhenItsClearedFileStillHoldsASample ()
	{
		var fixture = FormatRegistry.Named ("flac");
		var row = ReadBackRowOf ("flac", "view");

		var asItIs = ReadBackOutcome (fixture, row);
		var withText = ReadBackOutcome (fixture, row, written => [.. written, .. "v-Mood"u8]);

		Assert.AreEqual (UnitTestOutcome.Passed, asItIs.Outcome, asItIs.Message);
		Assert.AreEqual (UnitTestOutcome.Failed, withText.Outcome, withText.Message);
		StringAssert.Contains (withText.Failure, "1 problem(s)", StringComparison.Ordinal);
		StringAssert.Contains (withText.Failure, "cleared Mood: the saved file still holds \"v-Mood\" (utf-8)", StringComparison.Ordinal);
	}

	// A built fixture that holds a sample before anything is set fails its row for that, whatever the row would find:
	// here the text is after the audio, where every save keeps it, and the same file without it passes (the test above).
	[TestMethod]
	public void ReadBack_ABuiltFixtureThatAlreadyHoldsASample_FailsForTheFixture ()
	{
		var fixture = new ContractFixture ("flac+sample", ".flac", () => [.. FormatRegistry.Named ("flac").Bytes, .. "v-Mood"u8]);

		var (outcome, _, failure) = ReadBackOutcome (fixture, ReadBackRowOf ("flac", "view"));

		Assert.AreEqual (UnitTestOutcome.Failed, outcome);
		StringAssert.EndsWith (failure, "flac+sample holds \"v-Mood\" (utf-8), the ascii sample of Mood, before anything is set: change the fixture or the sample", StringComparison.Ordinal);
		Assert.IsFalse (failure!.Contains ("problem(s)", StringComparison.Ordinal), failure);
	}

	// A corpus file is held to none of this, as before: it may hold a sample's text already (here after the audio,
	// where every save keeps it), and its cleared step is compared with the object's report alone. A built fixture that holds a sample fails (the test above).
	[TestMethod]
	public void ReadBack_ACorpusFile_IsNotHeldToTheClearedChecksOfABuiltFixture ()
	{
		var fixture = new ContractFixture ("corpus:kit/mp3.v24+sample.mp3", ".mp3", () => [.. FormatRegistry.Named ("mp3.v24").Bytes, .. "v-Mood"u8], fromCorpus: true);
		var row = ReadBackRowOf ("mp3.v24", "view");

		ReadBackContract.Check (fixture, (string)row[1], (string)row[2], (string)row[3], (string)row[4]);
	}

	/// <summary>
	/// The disc number the rows set is 2. A tag that ignored <c>DiscNumber = null</c> would keep the 2: here the clear is
	/// made to do nothing by clearing the member with the value it holds, and the row, which passes as it is now that an
	/// ID3v2 tag invents no 1 when its total is cleared (#370), fails for the 2.
	/// </summary>
	[TestMethod]
	[DataRow ("mp3.bare", "Id3v2Tag.v4")]
	[DataRow ("mp3.v24", "view")]
	public void ReadBack_ADiscNumberTheClearLeaves_FailsTheRow (string fixtureName, string variant)
	{
		var fixture = FormatRegistry.Named (fixtureName);
		var row = ReadBackRowOf (fixtureName, variant);

		var asItIs = ReadBackOutcome (fixture, row);
		var ignored = ReadBackOutcome (fixture, row, cleared: member => member.Name == "DiscNumber" ? ReadBackContract.Sample (member, "ascii") : TagMemberSamples.Cleared (member));

		Assert.AreEqual (UnitTestOutcome.Passed, asItIs.Outcome, asItIs.Message);
		Assert.AreEqual (UnitTestOutcome.Failed, ignored.Outcome, ignored.Message);
		var lines = KnownFailureAttribute.Problems (ignored.Failure!);
		Assert.HasCount (1, lines, ignored.Failure);
		Assert.AreEqual ("  cleared DiscNumber: the tag still reports 2 after it was set to <null>", lines[0].TrimEnd ('\r'));
	}

	// A tag whose list still has an entry after the clear, though an empty one, which describes as an empty list does.
	sealed class TagThatKeepsAnEmptyRole : Tag
	{
		public override TagTypes TagType => TagTypes.None;
		public override string? Title { get; set; }
		public override string? Artist { get; set; }
		public override string? Album { get; set; }
		public override string? Year { get; set; }
		public override string? Comment { get; set; }
		public override string? Genre { get; set; }
		public override uint? Track { get; set; }
		public override string[]? PerformersRole { get => [""]; set { } }
		public override BinaryData Render () => BinaryData.Empty;
		public override void Clear () { }
	}

	[TestMethod]
	public void ReadBack_AListOfOneEmptyStringAfterTheClear_IsStillHeld ()
	{
		var tag = new TagThatKeepsAnEmptyRole ();
		foreach (var member in TagMemberSamples.Settable)
			member.SetValue (tag, TagMemberSamples.Cleared (member));

		var held = ReadBackContract.StillHeld (tag);

		Assert.AreEqual ("[]", TagMemberSamples.Describe (tag.PerformersRole));
		Assert.AreEqual ("cleared PerformersRole: the tag still reports 1 value(s) [] after it was set to []", string.Join ("; ", held));
	}

	// An entry for a disc number that outlives a null says the number: here the 2 the rows set. A row that ends with
	// another number, or a fraction that starts with it, is not that failure, and the entry takes no corpus row, on
	// which the cleared step that shows the failure does not run. (No such entry is in force now: #370 and #384, which
	// had them, are fixed.)
	[TestMethod]
	public void ReadBack_AnotherDiscNumberKept_IsNotTheKnownFailure ()
	{
		const string number = "2";
		var entry = DiscNumberKept ("m4a|m4a.*", "*");

		Assert.IsTrue (entry.ExplainsLine ($"  cleared DiscNumber: the tag still reports {number} after it was set to <null>"), entry.Expect);
		foreach (var other in new[] { "1", "3", number + "2", number + "00", number + ".5", $"\"{number}\"", "1" + number })
			Assert.IsFalse (entry.ExplainsLine ($"  cleared DiscNumber: the tag still reports {other} after it was set to <null>"), $"{entry.Expect} explains {other}");
		Assert.IsFalse (entry.ExplainsLine ($"  cleared TotalDiscs: the tag still reports {number} after it was set to <null>"), entry.Expect);
		foreach (var corpus in new[] { "corpus:song.mp3", "corpus:song.m4a", "corpus:m4a.x", "corpus:mp3.v24" })
			Assert.IsFalse (entry.Matches ([corpus, entry.Row[1].Split ('|')[0]]), $"#{entry.Issue} takes {corpus}");
	}

	// An entry of the kind #370 and #384 had: the number is followed by the rest of the sentence, so the text is in no
	// line that reports 22 or 2.5.
	static KnownFailureAttribute DiscNumberKept (params string[] row) => new (384, row) {
		Expect = "cleared DiscNumber: the tag still reports 2 after it was set to <null>",
		Why = "an entry for the Kit's own tests: a tag that keeps the disc number a null was set over",
	};
}
