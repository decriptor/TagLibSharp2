// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;

namespace TagLibSharp2.Tests.Kit.Contracts;

/// <summary>
/// Contract 2: a save after a save, from the same object, writes what a fresh read of the file it describes, given the
/// same edit, writes; and the first save writes what a fresh read given the first edit writes. Every ordered pair of edits
/// (<see cref="Edit.For"/>) runs on every fixture, and every pair's saves must write: the save entry rotates through the
/// format's entries, and the read entry through those after which that save must write
/// (<see cref="ContractRows.ReadsThatWrite"/>), so every pair is compared on a second save. The saves that must refuse
/// have their own rows (<see cref="RefusedSave_NamesItsRefusal_AndChangesNothing"/>).
/// </summary>
/// <remarks>
/// After a save over its source the object describes the file it wrote, so the fresh read is of that file with the
/// second edit. After a save to another path the object still describes its source, so the fresh read is of the source
/// with both edits. The fresh object saves to another path. A first save that fails must fail on the fresh object too.
/// </remarks>
[TestClass]
[TestCategory ("Contract")]
public sealed class SaveAfterSaveContract
{
	/// <summary>
	/// Every ordered pair of edits on a built fixture. A corpus file takes one pair per first edit, the second chosen by
	/// the file's place in the corpus, so the corpus as a whole meets every pair without the square of its size. The save
	/// entry rotates with the first place plus twice the second, and the read entry the object starts from, among those
	/// after which that save must write, with their difference, so on each built fixture every pair is compared on a
	/// second save and every read meets every save it can write on (<see cref="ContractKitTests"/> checks this).
	/// </summary>
	public static IEnumerable<object[]> Rows ()
	{
		var place = 0;
		foreach (var fixture in FormatRegistry.All.Where (fixture => fixture.FileType is not null)) {
			var type = fixture.FileType!;
			var edits = Edit.For (type);
			var saves = SaveEntry.All.Where (save => save.IsOn (type)).ToList ();
			var offset = fixture.FromCorpus ? place++ : 0;
			// The reads every save writes after come first, so the pair whose difference is a read's place meets that read
			// whatever its save: each of them meets every first and every second edit.
			var everySave = ReadEntry.All.Where (read => saves.All (save => ContractRows.Expected (type, read, save).Outcome == SaveOutcome.Writes)).ToList ();
			for (var i = 0; i < edits.Count; i++) {
				var seconds = fixture.FromCorpus ? [(i + offset) % edits.Count] : Enumerable.Range (0, edits.Count);
				foreach (var j in seconds) {
					var save = saves[(i + 2 * j) % saves.Count];
					var reads = everySave.Concat (ContractRows.ReadsThatWrite (save, type).Except (everySave)).ToList ();
					yield return [fixture.Name, edits[i].Name, edits[j].Name, save.Name, reads[(j - i + edits.Count) % edits.Count % reads.Count].Name];
				}
			}
		}
	}

	// Each known failure covers exactly the built rows its list names (KnownFailureRows), and corpus rows of the formats,
	// edits, saves and reads it was seen on.
	internal const string EmptiedWhy = "a tag the view created and a save wrote, then emptied, is dropped by the same object, as it should be, while a fresh read of that file writes it again as a frameless ID3v2 tag or an empty Vorbis comment; the fix writes no tag that holds nothing";

	[ContractTestMethod]
	[DynamicData (nameof (Rows))]
	[KnownFailure (269, "aac.bare|dff.bare|dsf.bare|mp3.bare|mpg.bare", "*", "*", "*", "*",
		Listed = "SaveAfterSave.269", Expect = KnownIssues.Frameless + "|the second save, a fresh read is longer", Why = EmptiedWhy)]
	[KnownFailure (269, "aac.bare|dff.bare|dsf.bare|mp3.bare|mpg.bare", "new:Id3v2Tag.v3|new:Id3v2Tag.v4", "*", "*", "*",
		Listed = "SaveAfterSave.269.assigned", Expect = KnownIssues.Frameless, Why = EmptiedWhy)]
	[KnownFailure (269, "aac|aac.ape|dff|dsf|mp3.v1|mp3.v23|mp3.v24|mp3.v24+v1|mpg", "*", "*", "*", "*",
		Listed = "SaveAfterSave.269", Expect = KnownIssues.Frameless, Why = EmptiedWhy)]
	[KnownFailure (269, "flac.bare|flac.picture", "*", "*", "*", "*",
		Listed = "SaveAfterSave.269", Expect = "the second save, a fresh read is longer", Why = "a second save of a bare or picture FLAC writes fewer bytes than a fresh read")]
	[KnownFailure (269, "corpus:*.flac", "*", "clear|title-null|custom-remove|pictures-none", "inplace|inplace-async|path|path-async|span|span-async", "*",
		Expect = "the second save, a fresh read is longer", Why = "a second save of a bare or picture FLAC writes fewer bytes than a fresh read")]
	[KnownFailure (269, KnownIssues.CorpusId3v2Bare, "*", "clear|title-null|custom-remove|pictures-none", "inplace|inplace-async|path|path-async|span|span-async", "*",
		Expect = KnownIssues.Frameless + "|the second save, a fresh read is longer", Why = EmptiedWhy)]
	[KnownFailure (269, KnownIssues.CorpusId3v2Bare, "*", "*", "*", "*",
		Expect = KnownIssues.Frameless, Why = EmptiedWhy)]
	[KnownFailure (280, "aa|aa.bare|aac|aac.ape|aac.bare|flac|flac.bare|flac.picture|mp3.bare|mp3.v1|mp3.v23|mp3.v24|mp3.v24+v1|mpg|mpg.bare|" + KnownIssues.CorpusRefusedSpan, "*", "*", "span|span-async", "async-stream|data|noseek|stream",
		Listed = "SaveAfterSave.280.refused", Expect = "the second save failed: " + ContractRows.Refused, Why = ContractRows.RefusedWhy)]
	[KnownFailure (280, "ape|mpc|mpc.sv7|png|wav.id3v23|wav.info|wma.bare|wv|wv.riff|" + KnownIssues.CorpusAiff + "|corpus:*.ape|" + KnownIssues.CorpusAsf + "|" + KnownIssues.CorpusMp4 + "|" + KnownIssues.CorpusMpc + "|corpus:*.png|corpus:*.wav|corpus:*.wv", "clear|custom|performers|title-null", "custom|performers|title|title-long", "path|path-async|span", "async-stream|data|noseek|skip-stream",
		Listed = "SaveAfterSave.280.missaved", Expect = "the second save, a fresh read", Why = "an object read from a stream or data saves again from the state of the first read")]
	[KnownFailure (282, "wma|wma.bare|" + KnownIssues.CorpusAsf, "custom|picture|pictures-two|title|title-long", "performers|title|title-long", "inplace|inplace-async|path|path-async", "format-async-path|format-path",
		Listed = "SaveAfterSave.282", Expect = "the second save, a fresh read", Why = "after the format's own read, a save after a save differs from a fresh read of the file it wrote")]
	[KnownFailure (298, KnownIssues.Chained, Expect = KnownIssues.ChainMerged, Why = KnownIssues.ChainMergedWhy)]
	[KnownFailure (299, KnownIssues.HeaderOnlyOgg, Expect = KnownIssues.EosLost, Why = KnownIssues.EosLostWhy)]
	public void SecondSave_WritesWhatAFreshReadWrites (string fixtureName, string firstName, string secondName, string saveName, string readName)
	{
		var fixture = FormatRegistry.Named (fixtureName);
		var edits = new[] { Edit.Named (fixture.FileType!, firstName), Edit.Named (fixture.FileType!, secondName) };
		var save = SaveEntry.Named (saveName);
		var (file, files) = fixture.Open (ReadEntry.Named (readName));
		using (file) {
			// The file the object describes, and the edits made to it since: what a fresh read is given.
			var described = fixture.Bytes;
			var pending = new List<Edit> ();
			var problems = new List<string> ();
			for (var step = 0; step < edits.Length; step++) {
				var what = step == 0 ? "the first save" : "the second save";
				edits[step].Apply (file);
				pending.Add (edits[step]);
				var output = new List<string> ();
				var expected = ContractFixture.Fresh (described, fixture.Extension, pending, output);
				var result = save.Save (file, fixture.SourcePath, files, outputProblems: output)!.Value;
				problems.AddRange (output);

				if (!result.IsSuccess) {
					if (expected.Result.IsSuccess)
						problems.Add ($"{what} {ContractRows.Describe (result)}; a fresh read with the same edits saved");
					else if (fixture.MustSave)
						problems.Add ($"{what} of a built fixture failed: {result.Error}");
					break;
				}
				if (!expected.Result.IsSuccess)
					problems.Add ($"{what} saved; a fresh read with the same edits {ContractRows.Describe (expected.Result)}");
				else if (expected.Bytes is null)
					problems.Add ($"{what} saved; a fresh read wrote nothing");
				else {
					var written = files.ReadAllBytes (save.Destination (fixture.SourcePath));
					var actual = RandomIdentifiers.MaskNew (written, fixture.Bytes, described);
					var fresh = RandomIdentifiers.MaskNew (expected.Bytes, fixture.Bytes, described);
					if (!actual.AsSpan ().SequenceEqual (fresh)) {
						var direction = expected.Bytes.Length > written.Length ? "longer" : expected.Bytes.Length < written.Length ? "shorter" : "the same length";
						problems.Add ($"{what}, a fresh read is {direction}: {ContractRows.Label (written)} vs {ContractRows.Label (expected.Bytes)}");
					} else if (save.Target != SaveTarget.OtherPath) {
						described = written;
						pending.Clear ();
					}
				}
			}

			ContractRows.AssertNone (problems, $"{fixtureName} saved on {saveName}");
		}
	}

	/// <summary>
	/// Each built fixture × each save entry × each read entry after which that save must refuse, with the edit made
	/// before the second save rotating through the format's edits.
	/// </summary>
	public static IEnumerable<object[]> RefusalRows ()
	{
		foreach (var fixture in FormatRegistry.Built.Where (fixture => fixture.FileType is not null)) {
			var type = fixture.FileType!;
			var edits = Edit.For (type);
			var place = 0;
			foreach (var save in SaveEntry.All.Where (save => save.IsOn (type))) {
				foreach (var read in ContractRows.ReadsThatRefuse (save, type))
					yield return [fixture.Name, edits[place++ % edits.Count].Name, save.Name, read.Name];
			}
		}
	}

	static readonly Edit ViewTitle = Edit.Common.Single (edit => edit.Name == "title");

	/// <summary>
	/// A save that must refuse (<see cref="ContractRows.Expected"/>: after a read that left the pictures out, a save over
	/// the source after a read that had none, a path save after a read the format cannot save from) fails, names its
	/// refusal (library rule 9), writes nothing and leaves the object as it was. The object takes a title through its view,
	/// is saved, then takes the row's edit and is saved again: a refusal must not change what a later edit meets.
	/// </summary>
	[ContractTestMethod]
	[DynamicData (nameof (RefusalRows))]
	[KnownFailure (281, "dff.bare|dsf.bare", "new:Id3v2Tag.v3|new:Id3v2Tag.v4", "inplace-async|path-async|path-other|span|span-async", "async-stream|skip-async-path|skip-data|skip-path|skip-stream|stream",
		Listed = "Refusal.281", Expect = "and changed the object", Why = "a refused save ends the view's pending tag creation, so the view becomes the stored ID3v2 tag")]
	public void RefusedSave_NamesItsRefusal_AndChangesNothing (string fixtureName, string editName, string saveName, string readName)
	{
		var fixture = FormatRegistry.Named (fixtureName);
		var save = SaveEntry.Named (saveName);
		var read = ReadEntry.Named (readName);
		var expected = ContractRows.Expected (fixture.FileType!, read, save);
		var (file, files) = fixture.Open (read);
		using (file) {
			var problems = new List<string> ();
			foreach (var (edit, what) in new[] { (ViewTitle, "the first save"), (Edit.Named (fixture.FileType!, editName), "the second save") }) {
				edit.Apply (file);
				var destination = save.Destination (fixture.SourcePath);
				var filesBefore = ContractRows.Snapshot (files, fixture.SourcePath, destination);
				var objectBefore = Facts.Of (file, withoutPictures: false);

				var result = save.Save (file, fixture.SourcePath, files)!.Value;

				if (result.IsSuccess) {
					problems.Add ($"{what} saved, where it must refuse ({expected.Refusal})");
					break;
				}
				if (ContractRows.WrongRefusal (expected, result) is { } wrong)
					problems.Add ($"{what} {wrong}");
				if (!ContractRows.Snapshot (files, fixture.SourcePath, destination).SequenceEqual (filesBefore))
					problems.Add ($"{what} failed ({result.Error}) and changed a file");
				var objectAfter = Facts.Of (file, withoutPictures: false);
				if (objectAfter != objectBefore)
					problems.Add ($"{what} failed ({result.Error}) and changed the object, {Facts.FirstDifference (objectBefore, objectAfter).Replace ("\n", " /")}");
			}

			ContractRows.AssertNone (problems, $"{fixtureName} read on {readName}, saved on {saveName}");
		}
	}

}
