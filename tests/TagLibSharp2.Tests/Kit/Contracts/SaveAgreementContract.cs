// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Collections.Concurrent;
using TagLibSharp2.Core;
using TagLibSharp2.Tests.Core;

namespace TagLibSharp2.Tests.Kit.Contracts;

/// <summary>
/// Contract 1: a save with no edit writes the same bytes on every entry point, after every read; and a save of a file
/// the library wrote is byte-identical to it.
/// </summary>
/// <remarks>
/// The reference is a path read saved to another path. Every other read and save of the same fixture must write those
/// bytes, or fail as the reference failed. A save that must refuse (<see cref="ContractRows.Expected"/>: after a read
/// that left the pictures out, a save over the source after a read that had none, a path save after a read the format
/// cannot save from) fails, writes nothing, and names its refusal. The first save of a file from another writer may lay it out again, which
/// rule 5 of the implementation guide allows; the second save of it may not, so the reference read again and saved
/// again is the reference.
/// </remarks>
[TestClass]
[TestCategory ("Contract")]
public sealed class SaveAgreementContract
{
	static readonly ConcurrentDictionary<string, (FileWriteResult Result, byte[]? Bytes, string[] Output)> References = new ();

	public static IEnumerable<object[]> Rows () => ContractRows.FixtureReads ();

	[ContractTestMethod]
	[DynamicData (nameof (Rows))]
	[KnownFailure (298, KnownIssues.Chained, Expect = KnownIssues.ChainMerged, Why = KnownIssues.ChainMergedWhy)]
	[KnownFailure (299, KnownIssues.HeaderOnlyOgg, Expect = KnownIssues.EosLost, Why = KnownIssues.EosLostWhy)]
	public void NoEditSave_WritesTheReferenceBytes_OnEverySaveEntry (string fixtureName, string readName)
	{
		var fixture = FormatRegistry.Named (fixtureName);
		var read = ReadEntry.Named (readName);
		var reference = ReferenceWithOutput (fixture);
		var problems = new List<string> (reference.Output);
		if (fixture.MustSave && !reference.Result.IsSuccess)
			problems.Add ("the reference save failed on a built fixture: " + reference.Result.Error);

		foreach (var save in SaveEntry.All.Where (save => save.IsOn (fixture.FileType!))) {
			var (file, files) = fixture.Open (read);
			using (file) {
				var destination = save.Destination (fixture.SourcePath);
				var before = ContractRows.Snapshot (files, fixture.SourcePath, destination);
				var result = Save (save, file, fixture, files, problems);
				var unchanged = ContractRows.Snapshot (files, fixture.SourcePath, destination).SequenceEqual (before);
				var written = result is { IsSuccess: true } ? files.ReadAllBytes (destination) : null;
				var expected = ContractRows.Expected (fixture.FileType!, read, save);
				if (file.PicturesLoaded != ContractRows.PicturesLoaded (fixture.FileType!, read))
					problems.Add ($"{save}: pictures loaded is {file.PicturesLoaded} after a {read} read");
				// A file the library refuses to save (a malformed corpus file) fails on every entry, each with its own error.
				if (!reference.Result.IsSuccess)
					expected = new (SaveOutcome.Fails, "");
				if (expected.Outcome == SaveOutcome.Fails) {
					if (written is not null)
						problems.Add ($"{save}: saved, where it must fail ({expected.Refusal})");
					else if (!unchanged)
						problems.Add ($"{save}: {ContractRows.Describe (result)}, and changed a file");
					else if (ContractRows.WrongRefusal (expected, result) is { } wrong)
						problems.Add ($"{save}: {wrong}");
				} else if (written is null)
					problems.Add ($"{save}: {ContractRows.Describe (result)}; the reference saved");
				else if (save.Target == SaveTarget.OtherPath && !files.ReadAllBytes (fixture.SourcePath).AsSpan ().SequenceEqual (fixture.Bytes))
					problems.Add ($"{save}: changed the source");
				else if (!written.AsSpan ().SequenceEqual (reference.Bytes))
					problems.Add ($"{save}: wrote {ContractRows.Label (written)}, the reference {ContractRows.Label (reference.Bytes)}");
			}
		}

		ContractRows.AssertNone (problems, $"{fixtureName} read on {readName}");
	}

	[ContractTestMethod]
	[DynamicData (nameof (ContractRows.Fixtures), typeof (ContractRows))]
	[KnownFailure (298, KnownIssues.Chained, Expect = KnownIssues.ChainMerged, Why = KnownIssues.ChainMergedWhy)]
	[KnownFailure (299, KnownIssues.HeaderOnlyOgg, Expect = KnownIssues.EosLost, Why = KnownIssues.EosLostWhy)]
	public void SaveOfASavedFile_IsByteIdentical (string fixtureName)
	{
		var fixture = FormatRegistry.Named (fixtureName);
		var reference = ReferenceWithOutput (fixture);
		if (!reference.Result.IsSuccess) {
			Assert.IsFalse (fixture.MustSave, "a built fixture does not save: " + reference.Result.Error);
			Assert.Inconclusive ($"the library does not save {fixtureName}: {reference.Result.Error}");
		}

		var saved = new ContractFixture (fixtureName + "#saved", fixture.Extension, () => reference.Bytes!);
		var again = ReferenceWithOutput (saved, cache: false);
		var problems = new List<string> (reference.Output);
		problems.AddRange (again.Output);
		if (!again.Result.IsSuccess)
			problems.Add ("the saved file does not save: " + again.Result.Error);
		else if (!again.Bytes.AsSpan ().SequenceEqual (reference.Bytes))
			problems.Add ($"a second save wrote {ContractRows.Label (again.Bytes)}, the first {ContractRows.Label (reference.Bytes)}");
		ContractRows.AssertNone (problems, fixtureName);
	}

	/// <summary>A path read saved to another path: what every no-edit save of the fixture must write.</summary>
	internal static (FileWriteResult Result, byte[]? Bytes) Reference (ContractFixture fixture)
	{
		var reference = ReferenceWithOutput (fixture);
		return (reference.Result, reference.Bytes);
	}

	static (FileWriteResult Result, byte[]? Bytes, string[] Output) ReferenceWithOutput (ContractFixture fixture, bool cache = true)
	{
		if (cache && References.TryGetValue (fixture.Name, out var known))
			return known;
		var output = new List<string> ();
		var reference = fixture.SaveElsewhere (_ => { }, output);
		var value = (reference.Result, reference.Bytes, output.ToArray ());
		return cache ? References.GetOrAdd (fixture.Name, value) : value;
	}

	static FileWriteResult? Save (SaveEntry save, IMediaFile file, ContractFixture fixture, MockFileSystem files, List<string> problems)
	{
		try {
			return save.Save (file, fixture.SourcePath, files, outputProblems: problems);
		} catch (Exception ex) when (ex is not UnitTestAssertException) {
			problems.Add ($"{save}: threw {ex.GetType ().Name}: {ex.Message}");
			return null;
		}
	}
}
