// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Tests.Kit.Contracts;

namespace TagLibSharp2.Tests.Kit;

/// <summary><see cref="KitProgram"/>'s sequence command: every seed, and every file, including one the contract suite would skip for size.</summary>
[TestClass]
[TestCategory ("Kit")]
public sealed class KitProgramTests
{
	[TestMethod]
	public void CountSeeds_AKnownFailureDoesNotSkipLaterSeeds ()
	{
		var output = new StringWriter ();

		var (failed, known) = KitProgram.CountSeeds (2, seed => seed == 1
			? (UnitTestOutcome.Inconclusive, "known on seed 1")
			: (UnitTestOutcome.Failed, "a real failure on seed 2"), output);

		Assert.AreEqual (1, known);
		Assert.AreEqual (1, failed);
		Assert.Contains ("a real failure on seed 2", output.ToString ());
	}

	[TestMethod]
	public void SequenceFiles_ReadsAFilePastTheContractCutoff ()
	{
		var directory = Directory.CreateTempSubdirectory ("tls-seq-").FullName;
		var file = Path.Combine (directory, "album", "t.mp3");
		try {
			Directory.CreateDirectory (Path.GetDirectoryName (file)!);
			var small = FormatRegistry.Named ("mp3.v1").Bytes;
			using (var stream = File.Create (file)) {
				stream.Write (small);
				stream.SetLength (FormatRegistry.CorpusMaxBytes + 1);
			}

			var limited = new List<string> ();
			Assert.IsEmpty (FormatRegistry.FilesUnder ([directory], limited), "the contract cutoff should still skip this file");
			Assert.IsNotEmpty (limited);

			var found = KitProgram.SequenceFiles ([directory], []);

			Assert.HasCount (1, found);
		} finally {
			if (Directory.Exists (directory))
				Directory.Delete (directory, recursive: true);
		}
	}

	[TestMethod]
	public void Sequences_ZeroSeeds_IsNotASuccessfulRun ()
	{
		var directory = Directory.CreateTempSubdirectory ("tls-seq-").FullName;
		var output = new StringWriter ();
		try {
			var exit = KitProgram.Sequences (0, 16, [directory], output);

			Assert.AreEqual (KitProgram.UsageExitCode, exit, output.ToString ());
		} finally {
			if (Directory.Exists (directory))
				Directory.Delete (directory, recursive: true);
		}
	}

	[TestMethod]
	[DoNotParallelize]
	public void KnownSequences_Off_ListsNone ()
	{
		var previous = Environment.GetEnvironmentVariable (ContractTestMethodAttribute.SwitchVariable);
		Environment.SetEnvironmentVariable (ContractTestMethodAttribute.SwitchVariable, "off");
		try {
			Assert.IsEmpty (KitProgram.KnownSequences ());
		} finally {
			Environment.SetEnvironmentVariable (ContractTestMethodAttribute.SwitchVariable, previous);
		}
	}

	[TestMethod]
	public void Sequences_NoFile_ExitsWithFailure ()
	{
		var directory = Directory.CreateTempSubdirectory ("tls-seq-").FullName;
		var output = new StringWriter ();
		try {
			var exit = KitProgram.Sequences (1, 1, [directory], output);

			Assert.AreEqual (1, exit);
			Assert.Contains ("files=0", output.ToString ());
		} finally {
			if (Directory.Exists (directory))
				Directory.Delete (directory, recursive: true);
		}
	}
}
