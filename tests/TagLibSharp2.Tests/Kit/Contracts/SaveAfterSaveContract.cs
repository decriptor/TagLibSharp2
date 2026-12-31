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
	/// Every ordered pair of edits on a built fixture; on a built fixture no edit changes (an image with no tag), where
	/// every pair is two saves with no edit, one row for each save and read the pairs meet. A corpus file takes one pair per first edit, the second chosen by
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
			// On a file no edit changes, two rows with the same save and read run the same thing: one of them is kept.
			var entries = !fixture.FromCorpus && TakesNoEdit (fixture) ? new HashSet<(string, string)> () : null;
			for (var i = 0; i < edits.Count; i++) {
				var seconds = fixture.FromCorpus ? [(i + offset) % edits.Count] : Enumerable.Range (0, edits.Count);
				foreach (var j in seconds) {
					var save = saves[(i + 2 * j) % saves.Count];
					var reads = everySave.Concat (ContractRows.ReadsThatWrite (save, type).Except (everySave)).ToList ();
					var read = reads[(j - i + edits.Count) % edits.Count % reads.Count];
					if (entries is null || entries.Add ((save.Name, read.Name)))
						yield return [fixture.Name, edits[i].Name, edits[j].Name, save.Name, read.Name];
				}
			}
		}
	}

	/// <summary>
	/// Whether no edit changes <paramref name="fixture"/>: its file has no tag (<see cref="Edit"/> leaves such a file as it
	/// is) and its type stores none an edit could drop or replace. Every pair of edits on it is two saves with no edit.
	/// </summary>
	internal static bool TakesNoEdit (ContractFixture fixture) =>
		Edit.For (fixture.FileType!).Count == Edit.Common.Count && !fixture.Peek (file => file.Tag is not null);

	[ContractTestMethod]
	[DynamicData (nameof (Rows))]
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
