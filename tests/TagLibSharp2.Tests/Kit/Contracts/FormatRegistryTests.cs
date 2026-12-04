// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;

namespace TagLibSharp2.Tests.Kit.Contracts;

/// <summary>
/// The contracts' inputs cover the library: every format <see cref="MediaFile"/> reads has a fixture, each fixture reads
/// as the format its name says, and each has the save entries a contract needs.
/// </summary>
[TestClass]
[TestCategory ("Kit")]
public sealed class FormatRegistryTests
{
	[TestMethod]
	public void EveryMediaFormat_HasABuiltFixture ()
	{
		var covered = FormatRegistry.Built.Select (Format).ToHashSet ();

		var missing = Enum.GetValues<MediaFormat> ().Where (format => format != MediaFormat.Unknown && !covered.Contains (format)).ToList ();

		Assert.IsEmpty (missing, "add a fixture to FormatRegistry.Built for: " + string.Join (", ", missing));
	}

	/// <summary>
	/// A corpus that is set but yields no file would leave every corpus row out and the run green on nothing (an LFS
	/// checkout of pointer files, a wrong path). The files left out are listed, so a shrinking corpus shows.
	/// </summary>
	[TestMethod]
	public void Corpus_WhenSet_YieldsFiles ()
	{
		if (string.IsNullOrWhiteSpace (Environment.GetEnvironmentVariable (Corpus.Variable)))
			Assert.Inconclusive ($"{Corpus.Variable} is not set.");

		var read = FormatRegistry.FromCorpus.Count;

		TestContext.WriteLine ($"corpus: {read} files read, {FormatRegistry.CorpusSkipped.Count} left out:\n  " + string.Join ("\n  ", FormatRegistry.CorpusSkipped));
		Assert.IsGreaterThan (0, read, $"{Corpus.Variable} is set, but no file under it reads");
	}

	public TestContext TestContext { get; set; } = null!;

	[TestMethod]
	public void FixtureNames_AreUnique ()
	{
		var duplicates = FormatRegistry.All.GroupBy (fixture => fixture.Name).Where (group => group.Count () > 1).Select (group => group.Key).ToList ();

		Assert.IsEmpty (duplicates, string.Join (", ", duplicates));
	}

	[TestMethod]
	[DynamicData (nameof (ContractRows.Fixtures), typeof (ContractRows))]
	public void Fixture_ReadsOnEveryEntryThatLoadsIt (string fixtureName)
	{
		var fixture = FormatRegistry.Named (fixtureName);

		var failed = ReadEntry.All.Where (entry => entry.Read (fixture.Bytes, fixture.SourcePath, fixture.NewFileSystem (), fixture.FileType ?? typeof (object)).File is null)
			.Select (entry => entry.Name).ToList ();

		Assert.IsNotNull (fixture.FileType, $"{fixtureName} does not read");
		Assert.IsEmpty (failed, $"{fixtureName} does not read on " + string.Join (", ", failed));
	}

	[TestMethod]
	[DynamicData (nameof (ContractRows.Fixtures), typeof (ContractRows))]
	public void Fixture_HasAPathSave (string fixtureName)
	{
		var type = FormatRegistry.Named (fixtureName).FileType!;

		Assert.IsTrue (SaveEntry.Path.IsOn (type) && SaveEntry.PathOther.IsOn (type), $"{type.Name} has no SaveToFile (path, fileSystem)");
	}

	// The save entries a format lacks, and why. A format that loses an entry fails here rather than leaving the contracts
	// with fewer rows; one that gains an entry fails until its line here goes, so the contracts start running it.
	static readonly Dictionary<Type, (string[] Missing, string Why)> AbsentByDesign = new () {
		[typeof (TagLibSharp2.Riff.WavFile)] = (["span", "span-async"], "a WAV save streams the sound from the source and takes no span"),
		[typeof (TagLibSharp2.Aiff.AiffFile)] = (["span", "span-async"], "an AIFF save streams the sound from the source and takes no span"),
		[typeof (TagLibSharp2.Image.StillImageFile)] = (["span", "span-async"], "an image object holds its whole file, so a save needs no source bytes"),
	};

	[TestMethod]
	public void EveryFormat_HasEverySaveEntry_OrSaysWhyNot ()
	{
		var problems = new List<string> ();
		foreach (var type in FormatRegistry.Built.Select (fixture => fixture.FileType!).Distinct ()) {
			var missing = SaveEntry.All.Where (entry => !entry.IsOn (type)).Select (entry => entry.Name).ToArray ();
			var declared = AbsentByDesign.TryGetValue (type, out var absent) ? absent.Missing : [];
			if (!missing.SequenceEqual (declared))
				problems.Add ($"{type.Name}: missing [{string.Join (", ", missing)}], declared absent [{string.Join (", ", declared)}]");
		}

		ContractRows.AssertNone (problems, "save entries");
	}

	/// <summary>
	/// The built fixtures whose no-edit save (a path read saved to another path) is not their own bytes, each with why.
	/// Every other built fixture's no-edit save is byte for byte its input (rule 5 of the implementation guide).
	/// </summary>
	static readonly Dictionary<string, string> NotIdentity = new () {
		["flac"] = "a FLAC save rewrites the metadata with a 4,096-byte PADDING block last, for later edits in place",
		["flac.bare"] = "a FLAC save rewrites the metadata with a 4,096-byte PADDING block last, for later edits in place",
		["flac.picture"] = "a FLAC save rewrites the metadata with a 4,096-byte PADDING block last, for later edits in place",
		["dsf"] = "a DSF save renders its ID3v2 tag with the library's default 1,024 bytes of padding",
		["ogg"] = "an Ogg Vorbis save lays the comment and setup headers out on one page",
		["ogg.empty"] = "an Ogg Vorbis save lays the comment and setup headers out on one page",
	};

	public static IEnumerable<object[]> BuiltWithAType () =>
		FormatRegistry.Built.Where (fixture => fixture.FileType is not null).Select (fixture => new object[] { fixture.Name });

	[ContractTestMethod]
	[DynamicData (nameof (BuiltWithAType))]
	[KnownFailure (298, "opus.chained", Expect = KnownIssues.ChainMerged, Why = KnownIssues.ChainMergedWhy)]
	[KnownFailure (299, KnownIssues.HeaderOnlyOgg, Expect = KnownIssues.EosLost, Why = KnownIssues.EosLostWhy)]
	public void NoEditSave_WritesTheFixturesBytes_OrSaysWhyNot (string fixtureName)
	{
		var fixture = FormatRegistry.Named (fixtureName);

		var (result, written) = fixture.SaveElsewhere (_ => { });

		Assert.IsTrue (result.IsSuccess, $"{fixtureName} does not save: {result.Error}");
		var identity = written.AsSpan ().SequenceEqual (fixture.Bytes);
		if (NotIdentity.TryGetValue (fixtureName, out var why))
			Assert.IsFalse (identity, $"{fixtureName}'s no-edit save now writes its bytes; remove its line ({why})");
		else
			Assert.IsTrue (identity, $"{fixtureName}'s no-edit save wrote {ContractRows.Label (written)}, not its own {ContractRows.Label (fixture.Bytes)}");
	}

	[TestMethod]
	public void NotIdentity_NamesBuiltFixtures () =>
		CollectionAssert.IsSubsetOf (NotIdentity.Keys.ToList (), FormatRegistry.Built.Select (fixture => fixture.Name).ToList ());

	static MediaFormat Format (ContractFixture fixture) =>
		MediaFile.ReadFromData (fixture.Bytes, fixture.SourcePath) is { IsSuccess: true } read ? read.Format : MediaFormat.Unknown;
}
