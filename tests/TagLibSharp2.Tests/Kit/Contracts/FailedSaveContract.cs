// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;

namespace TagLibSharp2.Tests.Kit.Contracts;

/// <summary>
/// Contract 4: a save that fails leaves the files and the object as they were. Each save entry runs once with no fault
/// to count the file operations it makes, then once with each operation failing in turn
/// (<see cref="FaultInjectingFileSystem"/>). A save that reports failure must not throw, must leave every file's bytes
/// as they were and leave no other file behind, and must leave the object describing what it did, so a save after it
/// writes what the save with no fault wrote. A save that reports success despite the fault (the fault hit an
/// operation it could do without) must have written those bytes.
/// The object is read on a read entry after which the save must write, the entry rotating through the rows.
/// </summary>
[TestClass]
[TestCategory ("Contract")]
public sealed class FailedSaveContract
{
	// Past this many operations a save's faults are sampled evenly, first and last included.
	const int MaxFaults = 48;

	const string NonSpanSaves = "inplace|inplace-async|path|path-async|path-other";
	// AacTail.Locate is the same read once the runtime inlines AacTailSource.Read into it.
	const string SourceFault = "threw IOException from AacTailSource.Read|threw IOException from AacTail.Locate|threw IOException from ApeTagLocation.ReadAt|threw IOException from ApeTagLocation.WriteFromSource|threw IOException from AsfFile.SaveFromSource|threw IOException from MpegPsFile.ReadRange|threw IOException from MpegPsFile.SaveFromSource";
	const string SourceFaultWhy = "an error reading the source during the save throws IOException from AacTailSource.Read or AacTail.Locate, ApeTagLocation.ReadAt or ApeTagLocation.WriteFromSource, AsfFile.SaveFromSource, or MpegPsFile.ReadRange or MpegPsFile.SaveFromSource";

	static readonly Edit Retitle = Edit.Common.Single (edit => edit.Name == "title-long");

	/// <summary>The built fixtures × their save entries: a fault takes the same path through a writer whatever the file.</summary>
	/// <remarks>Each row's object is read on a read entry after which its save must write, rotating with the row.</remarks>
	public static IEnumerable<object[]> Rows () =>
		ContractRows.FixtureSaves (FormatRegistry.Built).Select ((row, place) => {
			var reads = ContractRows.ReadsThatWrite (SaveEntry.Named ((string)row[1]), FormatRegistry.Named ((string)row[0]).FileType!);
			return new object[] { row[0], row[1], reads[place % reads.Count].Name };
		});

	[ContractTestMethod]
	[DynamicData (nameof (Rows))]
	// After a format's own read, an APEv2 carrier and ASF keep what the save needs, so the fault does not reach #270's
	// source read; AAC and MPEG-PS still read the source.
	[KnownFailure (270, "ape|ape.*|mpc|mpc.*|wv|wv.*|wma|wma.*", NonSpanSaves, "path|async-path", Expect = SourceFault, Why = SourceFaultWhy)]
	[KnownFailure (270, "aac|aac.*|mpg|mpg.*", NonSpanSaves, "path|async-path|format-path|format-async-path", Expect = SourceFault, Why = SourceFaultWhy)]
	[KnownFailure (298, "opus.chained", Expect = KnownIssues.ChainMerged, Why = KnownIssues.ChainMergedWhy)]
	[KnownFailure (299, KnownIssues.HeaderOnlyOgg, Expect = KnownIssues.EosLost, Why = KnownIssues.EosLostWhy)]
	public void FailedSave_LeavesTheFilesAndTheObjectAsTheyWere (string fixtureName, string saveName, string readName)
	{
		var fixture = FormatRegistry.Named (fixtureName);
		var save = SaveEntry.Named (saveName);
		var read = ReadEntry.Named (readName);
		var (operations, reference) = Run (fixture, save, read, null);
		if (reference.Thrown is not null)
			Assert.Fail ($"{fixtureName} threw on {saveName} with no fault: {reference.Thrown.GetType ().Name}: {reference.Thrown.Message}");
		if (reference.Written is null && fixture.MustSave && reference.Output.Count == 0)
			Assert.Fail ($"{fixtureName} does not save on {saveName} with no fault: {reference.Error}");
		if (reference.Written is null && reference.Output.Count == 0)
			Assert.Inconclusive ($"{fixtureName} does not save on {saveName} with no fault: {reference.Error}");

		var problems = new List<string> (reference.Output);
		foreach (var fault in Sample (operations))
			problems.AddRange (Run (fixture, save, read, fault).Run.Problems (fault, reference.Written ?? []));
		ContractRows.AssertNone (problems, $"{fixtureName} saved on {saveName}, {operations} file operations");
	}

	static IEnumerable<int> Sample (int operations) =>
		operations <= MaxFaults
			? Enumerable.Range (0, operations)
			: Enumerable.Range (0, MaxFaults).Select (i => (int)((long)i * (operations - 1) / (MaxFaults - 1))).Distinct ();

	static (int Operations, Outcome Run) Run (ContractFixture fixture, SaveEntry save, ReadEntry read, int? fault)
	{
		var files = new FaultInjectingFileSystem ();
		files.AddFile (fixture.SourcePath, [.. fixture.Bytes]);
		using var file = fixture.Open (read, files);
		Retitle.Apply (file);
		var before = Facts.Of (file, withoutPictures: false);
		var filesBefore = Snapshot (files);
		var destination = save.Destination (fixture.SourcePath);

		FileWriteResult? result = null;
		Exception? thrown = null;
		var output = new List<string> ();
		try {
			result = save.Save (file, fixture.SourcePath, files, () => files.Arm (fault), output);
		} catch (Exception ex) when (ex is not UnitTestAssertException) {
			thrown = ex;
		}
		var operations = files.Operations;
		var faulted = files.Faulted;
		files.Arm (null);

		var outcome = new Outcome {
			Thrown = thrown,
			Result = result,
			Faulted = faulted,
			Written = result is { IsSuccess: true } ? files.Files.GetValueOrDefault (destination, []) : null,
			Error = result?.Error,
			Output = output,
		};
		if (thrown is not null || result is { IsSuccess: false }) {
			outcome.FilesChanged = !Snapshot (files).SequenceEqual (filesBefore);
			outcome.ObjectChanged = Facts.Of (file, withoutPictures: false) is var after && after != before ? Facts.FirstDifference (before, after).Replace ("\n", " /", StringComparison.Ordinal) : null;
		}
		if (result is { IsSuccess: false }) {
			var retryOutput = new List<string> ();
			var retry = save.Save (file, fixture.SourcePath, files, outputProblems: retryOutput);
			output.AddRange (retryOutput);
			outcome.Retry = retry is { IsSuccess: true } ? files.Files.GetValueOrDefault (destination, []) : null;
			outcome.RetryError = retry?.Error;
		}

		return (operations, outcome);
	}

	static string[] Snapshot (FaultInjectingFileSystem files) =>
		[.. files.Files.OrderBy (entry => entry.Key, StringComparer.Ordinal).Select (entry => entry.Key + "=" + ContractRows.Label (entry.Value))];

	// Extracts Type.Method from a single stack-trace frame line.
	static string FrameName (string frame)
	{
		var paren = frame.IndexOf ('(');
		var head = paren > 0 ? frame[..paren] : frame;
		var space = head.LastIndexOf (' ');
		var method = space >= 0 ? head[(space + 1)..] : head;
		var parts = method.Split ('.');
		return parts.Length >= 2 ? parts[^2] + "." + parts[^1] : method;
	}

	// The innermost library frame of an exception, for a failure message.
	// The injection itself is StreamBytes. The frame that names the save is the next library frame.
	static string LibraryFrame (Exception ex) =>
		(ex.StackTrace ?? "").Split ('\n').Select (line => line.Trim ())
			.FirstOrDefault (line => line.Contains ("TagLibSharp2.", StringComparison.Ordinal) && !line.Contains ("TagLibSharp2.Tests", StringComparison.Ordinal)
				&& !line.Contains ("StreamBytes.", StringComparison.Ordinal) && !line.Contains ("StreamCopy.", StringComparison.Ordinal)
				&& !line.Contains ("FaultInjecting", StringComparison.Ordinal)) ?? "";

	sealed class Outcome
	{
		public Exception? Thrown { get; init; }
		public FileWriteResult? Result { get; init; }
		public bool Faulted { get; init; }
		public byte[]? Written { get; init; }
		public string? Error { get; init; }
		public bool FilesChanged { get; set; }
		public string? ObjectChanged { get; set; }
		public byte[]? Retry { get; set; }
		public string? RetryError { get; set; }
		public List<string> Output { get; set; } = [];

		public IEnumerable<string> Problems (int fault, byte[] reference)
		{
			var at = $"fault at {fault}:";
			foreach (var line in Output)
				yield return $"{at} {line}";
			if (Thrown is not null) {
				yield return $"{at} threw {Thrown.GetType ().Name} from {FrameName (LibraryFrame (Thrown))}: {Thrown.Message}";
				if (FilesChanged)
					yield return $"{at} threw and changed the files";
				if (ObjectChanged is not null)
					yield return $"{at} threw and changed the object, {ObjectChanged}";
				yield break;
			}
			if (Written is not null) {
				if (!Written.AsSpan ().SequenceEqual (reference))
					yield return $"{at} saved despite the fault, writing {ContractRows.Label (Written)}, not {ContractRows.Label (reference)}";
				yield break;
			}
			if (!Faulted)
				yield return $"{at} failed with no fault raised: {Error}";
			if (FilesChanged)
				yield return $"{at} failed ({Error}) and changed the files";
			if (ObjectChanged is not null)
				yield return $"{at} failed ({Error}) and changed the object, {ObjectChanged}";
			if (Retry is null)
				yield return $"{at} failed ({Error}), and the save after it failed too: {RetryError}";
			else if (!Retry.AsSpan ().SequenceEqual (reference))
				yield return $"{at} failed ({Error}), and the save after it wrote {ContractRows.Label (Retry)}, not {ContractRows.Label (reference)}";
		}
	}
}
