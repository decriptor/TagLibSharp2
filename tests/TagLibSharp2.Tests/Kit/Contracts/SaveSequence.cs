// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;

namespace TagLibSharp2.Tests.Kit.Contracts;

/// <summary>
/// The random-sequence harness: one object is read, then edited and saved again and again, each save on an entry drawn
/// at random, and every save must write what a fresh read writes. A seed repeats a sequence exactly.
/// </summary>
/// <remarks>
/// <para>
/// Each step makes one to three edits (<see cref="Edit.For"/> and <see cref="Edit.RandomMember"/>), then saves. The
/// fresh read is of the file the object describes, given the edits since then, saved to another path: after a save over
/// its source the object describes the file it wrote, and after a save to another path it still describes its source,
/// so the edits since its last save over the source carry over. A save that fails must fail on the fresh object too, and
/// a save that succeeds must leave a file that reads.
/// </para>
/// <para>
/// This is the harness the v0.8.0 and follow-up reviews ran from scratch directories, where it found #238, #251, #252,
/// #257 and #259: a pair of edits is <see cref="SaveAfterSaveContract"/>; a sequence reaches states no pair does.
/// </para>
/// </remarks>
public static class SaveSequence
{
	static readonly ReadEntry[] Reads = [ReadEntry.PathRead, ReadEntry.AsyncPath, ReadEntry.FormatPath];

	/// <summary>
	/// What a sequence did, and the first failure it found, or null: the fixture, the seed, the read entry the object
	/// came from, whether the file had no stored tag when it was read, and every step.
	/// </summary>
	public sealed record Report (string Fixture, int Seed, string Read, bool Untagged, IReadOnlyList<string> Log, Failure? Failure)
	{
		/// <summary>The failure as text, or null when the sequence held.</summary>
		public string? Problem => Failure?.Message;

		/// <inheritdoc/>
		public override string ToString () =>
			$"{Fixture} seed {Seed}: {Problem ?? "ok"}\n  " + string.Join ("\n  ", Log);
	}

	/// <summary>
	/// The step that failed, what it broke, the edits made since the save the object last described the file with (the
	/// edits the fresh read was given), and whether an earlier save over the source had made the object describe the file
	/// it wrote, so a known failure is matched on what failed rather than on a seed.
	/// </summary>
	public sealed record Failure (int Step, IReadOnlyList<string> Pending, SequenceProperty Property, string Message, bool AfterASave = false);

	/// <summary>Runs <paramref name="steps"/> steps of the sequence <paramref name="seed"/> draws on <paramref name="fixture"/>.</summary>
	public static Report Run (ContractFixture fixture, int seed, int steps)
	{
		var random = new Random (seed);
		var type = fixture.FileType ?? throw new ArgumentException (fixture.Name + " does not read", nameof (fixture));
		var vocabulary = Edit.For (type);
		var saves = SaveEntry.All.Where (save => save.IsOn (type)).ToList ();
		var read = Reads[random.Next (Reads.Length)];
		var log = new List<string> { "read " + read };
		var files = fixture.NewFileSystem ();
		using var file = fixture.Open (read, files);
		var untagged = TagVariant.StoredTags (type).All (store => store.GetValue (file) is null);
		var described = fixture.Bytes;
		var afterASave = false;
		var pending = new List<Edit> ();

		for (var step = 0; step < steps; step++) {
			var edits = Enumerable.Range (0, 1 + random.Next (3))
				.Select (_ => random.Next (3) == 0 ? Edit.RandomMember (random) : vocabulary[random.Next (vocabulary.Count)]).ToList ();
			var save = saves[random.Next (saves.Count)];
			log.Add ($"{string.Join (", ", edits)} / {save}");
			foreach (var edit in edits)
				edit.Apply (file);
			pending.AddRange (edits);

			Report Failed (SequenceProperty property, string what) =>
				new (fixture.Name, seed, read.Name, untagged, log, new Failure (step, [.. pending.Select (edit => edit.Name)], property, $"step {step}: {what}", afterASave));
			var problems = new List<string> ();
			SequenceProperty? lengthProperty = null;
			var expected = ContractFixture.Fresh (described, fixture.Extension, pending, problems);
			FileWriteResult result;
			try {
				result = save.Save (file, fixture.SourcePath, files, outputProblems: problems)!.Value;
			} catch (Exception ex) when (ex is not UnitTestAssertException) {
				return Failed (SequenceProperty.Threw, $"the save threw {ex.GetType ().Name}: {ex.Message}");
			}

			if (result.IsSuccess != expected.Result.IsSuccess)
				problems.Add ($"the save {ContractRows.Describe (result)}; a fresh read {ContractRows.Describe (expected.Result)}");
			else if (!result.IsSuccess) {
				if (fixture.MustSave)
					problems.Add ($"the save of a built fixture failed: {result.Error}");
			} else if (expected.Bytes is null)
				problems.Add ("a fresh read saved nothing");
			else {
				var destination = save.Destination (fixture.SourcePath);
				var written = files.ReadAllBytes (destination);
				var inputs = new[] { fixture.Bytes, described };
				if (!RandomIdentifiers.MaskNew (written, inputs).AsSpan ().SequenceEqual (RandomIdentifiers.MaskNew (expected.Bytes, inputs))) {
					var direction = expected.Bytes.Length > written.Length ? "longer" : expected.Bytes.Length < written.Length ? "shorter" : "the same length";
					problems.Add ($"the save wrote {ContractRows.Label (written)}, a fresh read is {direction}: {ContractRows.Label (expected.Bytes)}");
					lengthProperty = expected.Bytes.Length > written.Length ? SequenceProperty.BytesFreshLonger
						: expected.Bytes.Length < written.Length ? SequenceProperty.BytesFreshShorter
						: SequenceProperty.BytesSameLength;
				}
				var reread = MediaFile.Read (destination, files);
				using (reread.File as IDisposable) {
					if (!reread.IsSuccess)
						problems.Add ($"the saved file does not read: {reread.Error}");
				}
				if (problems.Count == 0 && save.Target != SaveTarget.OtherPath) {
					described = written;
					afterASave = true;
					pending.Clear ();
				}
			}
			if (problems.Count > 0)
				return Failed (PropertyOf (problems, lengthProperty), $"{problems.Count} problem(s)\n  " + string.Join ("\n  ", problems));
		}

		return new (fixture.Name, seed, read.Name, untagged, log, null);
	}

	// A byte-length entry explains only a byte-length failure. A malformed file or a file that does not read is that
	// problem, even when the saved file is also shorter than a fresh read.
	static SequenceProperty PropertyOf (List<string> problems, SequenceProperty? lengthProperty)
	{
		static bool ByteLine (string problem) => problem.Contains ("the save wrote", StringComparison.Ordinal) && problem.Contains ("a fresh read", StringComparison.Ordinal);
		if (lengthProperty is { } length && problems.TrueForAll (ByteLine))
			return length;
		if (problems.TrueForAll (problem => problem.Contains ("does not read", StringComparison.Ordinal)))
			return SequenceProperty.ReadsBack;
		if (problems.TrueForAll (problem => problem.Contains ("the save of a built fixture failed", StringComparison.Ordinal)))
			return SequenceProperty.SaveFailed;
		if (problems.TrueForAll (problem => problem.Contains ("a fresh read", StringComparison.Ordinal) && problem.Contains ("the save ", StringComparison.Ordinal) && !ByteLine (problem)))
			return SequenceProperty.Outcome;
		return SequenceProperty.SavedOutput;
	}
}

/// <summary>What a failing step of a <see cref="SaveSequence"/> broke.</summary>
public enum SequenceProperty
{
	/// <summary>The save threw.</summary>
	Threw,

	/// <summary>The save succeeded where a fresh read's failed, or failed where it succeeded.</summary>
	Outcome,

	/// <summary>A save of a built fixture failed, as a fresh read's did.</summary>
	SaveFailed,

	/// <summary>The save wrote other bytes than a fresh read, and fewer: the fresh read kept something.</summary>
	BytesFreshLonger,

	/// <summary>The save wrote other bytes than a fresh read, and more.</summary>
	BytesFreshShorter,

	/// <summary>The save wrote other bytes than a fresh read, as many.</summary>
	BytesSameLength,

	/// <summary>The saved file does not read.</summary>
	ReadsBack,

	/// <summary>A save wrote a file that is malformed by its container fields or lost its payload (<see cref="SavedOutput"/>).</summary>
	SavedOutput,
}
