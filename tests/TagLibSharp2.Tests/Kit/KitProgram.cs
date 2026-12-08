// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Globalization;

namespace TagLibSharp2.Tests.Kit;

/// <summary>
/// The entry point of the test assembly when <see cref="KitChild"/> runs it as a child process.
/// </summary>
/// <remarks>
/// The test project sets <c>GenerateProgramFile</c> to false so this Main replaces the empty one the
/// test SDK generates. The test host never calls it; <c>dotnet exec TagLibSharp2.Tests.dll</c> does.
/// <list type="bullet">
/// <item><c>kit-depth &lt;case&gt; &lt;depth&gt;</c>: runs <see cref="DepthProbe"/> on a 1 MiB stack.</item>
/// <item><c>kit-dff-chunk &lt;id&gt; &lt;hex size&gt;</c> / <c>kit-dff-size &lt;id&gt; &lt;hex size&gt;</c>: probes huge DFF chunk sizes.</item>
/// <item><c>kit-mp4-skip &lt;depth&gt; [box]</c>: probes deeply nested MP4 SkipPictures reads on a 1 MiB stack.</item>
/// <item><c>kit-selftest ok|overflow|stack|throw|allocate|hang</c>: proves the runner reports each way a child ends.</item>
/// <item><c>kit-exif-cross &lt;tables&gt;</c>: runs the cross-linked Exif IFD save probe for <c>tables</c> tables.</item>
/// <item><c>kit-seq &lt;seeds&gt; &lt;steps&gt; &lt;file|dir&gt;...</c>: runs <see cref="Contracts.SaveSequence"/> on real
/// files of any size, printing each sequence that fails with its seed and steps, and the issue when a known failure
/// explains it. A known failure does not stop the later seeds. Exits 1 when one failed that no known failure explains,
/// or when no file was read.</item>
/// </list>
/// </remarks>
public static class KitProgram
{
	/// <summary>Exit code for a command line this program does not know.</summary>
	public const int UsageExitCode = 64;

	/// <summary>
	/// The stack each case runs on: the Windows main-thread default, the smallest of the CI platforms,
	/// so a pass here holds on every platform.
	/// </summary>
	public const int StackBytes = 1024 * 1024;

	/// <summary>Dispatches a kit command.</summary>
	public static int Main (string[] args)
	{
		// A solution build can leave the project reference out of TagLibSharp2.Tests.deps.json.
		// The test host probes the output folder anyway; a plain `dotnet exec` does not, so do it here,
		// before Run touches a library type.
		System.Runtime.Loader.AssemblyLoadContext.Default.Resolving += (context, name) => {
			var candidate = Path.Combine (AppContext.BaseDirectory, name.Name + ".dll");
			return File.Exists (candidate) ? context.LoadFromAssemblyPath (candidate) : null;
		};
		return Run (args);
	}

	[System.Runtime.CompilerServices.MethodImpl (System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
	static int Run (string[] args)
	{
		ArgumentNullException.ThrowIfNull (args);
		if (args.Length == 3 && args[0] == "kit-depth"
			&& int.TryParse (args[2], NumberStyles.None, CultureInfo.InvariantCulture, out var depth))
			return OnSmallStack (() => DepthProbe.Run (DepthCases.Find (args[1]), depth, Console.Out));
		if (args.Length == 3 && args[0] == "kit-dff-chunk"
			&& ulong.TryParse (args[2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var chunkSize))
			return Dff.DffChunkSizeTests.ReadEveryWay (args[1], chunkSize);
		if (args.Length is 2 or 3 && args[0] == "kit-mp4-skip"
			&& int.TryParse (args[1], NumberStyles.None, CultureInfo.InvariantCulture, out var skipDepth))
			return OnSmallStack (() => TagLibSharp2.Tests.Core.SkipPicturesHostileTests.ReadNestedUdta (skipDepth, args.Length == 3 ? args[2] : "udta"));
		if (args.Length == 3 && args[0] == "kit-dff-size"
			&& ulong.TryParse (args[2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hugeSize))
			return TagLibSharp2.Tests.Core.SkipPicturesHostileTests.ReadDffWithHugeChunk (args[1], hugeSize);
		if (args.Length == 2 && args[0] == "kit-selftest")
			return OnSmallStack (() => SelfTest (args[1]));
		if (args.Length >= 4 && args[0] == "kit-seq"
			&& int.TryParse (args[1], NumberStyles.None, CultureInfo.InvariantCulture, out var seeds)
			&& int.TryParse (args[2], NumberStyles.None, CultureInfo.InvariantCulture, out var steps))
			return Sequences (seeds, steps, args[3..]);
		if (args.Length == 2 && args[0] == "kit-exif-cross"
			&& int.TryParse (args[1], NumberStyles.None, CultureInfo.InvariantCulture, out var tables))
			return Image.ExifPlainTests.CrossInChild (tables);

		Console.Error.WriteLine ("usage: TagLibSharp2.Tests kit-depth <case> <depth> | kit-dff-chunk <id> <hex size> | kit-dff-size <id> <hex size> | kit-mp4-skip <depth> [box] | kit-selftest ok|overflow|stack|throw|allocate|hang | kit-exif-cross <tables> | kit-seq <seeds> <steps> <file|dir>...");
		Console.Error.WriteLine ($"cases: {string.Join (", ", DepthCases.All.Select (c => c.Name))}");
		return UsageExitCode;
	}

	internal static int Sequences (int seeds, int steps, string[] roots, TextWriter? output = null)
	{
		output ??= Console.Out;
		if (seeds < 1 || steps < 1) {
			output.WriteLine ("kit-seq needs at least one seed and one step");
			return UsageExitCode;
		}

		var skipped = new List<string> ();
		var files = SequenceFiles (roots, skipped);
		foreach (var line in skipped)
			output.WriteLine ("skipped " + line);
		if (files.Count == 0) {
			output.WriteLine ($"files=0 seeds={seeds} steps={steps} failed=0 known=0");
			return 1;
		}

		var failed = 0;
		var known = 0;
		var activeKnown = KnownSequences ();
		foreach (var fixture in files) {
			var (fileFailed, fileKnown) = CountSeeds (seeds, seed =>
				Contracts.SaveSequenceTests.Judge (Contracts.SaveSequence.Run (fixture, seed, steps), activeKnown), output);
			failed += fileFailed;
			known += fileKnown;
		}

		output.WriteLine ($"files={files.Count} seeds={seeds} steps={steps} failed={failed} known={known}");
		return failed == 0 ? 0 : 1;
	}

	/// <summary>The known sequence failures for this run. <c>TAGLIBSHARP2_KNOWN_FAILURES=off</c> reports every one.</summary>
	internal static IReadOnlyList<Contracts.KnownSequenceFailure> KnownSequences () =>
		Contracts.SaveSequenceTests.ActiveKnown ();

	/// <summary>The files <c>kit-seq</c> runs. The contract suite's size cutoff does not apply: a sample is the point.</summary>
	internal static List<Contracts.ContractFixture> SequenceFiles (IReadOnlyList<string> roots, List<string> skipped) =>
		Contracts.FormatRegistry.FilesUnder (roots, skipped, maxBytes: null);

	/// <summary>Records every seed. A known failure is counted and the later seeds still run.</summary>
	internal static (int Failed, int Known) CountSeeds (int seeds, Func<int, (UnitTestOutcome Outcome, string? Message)> judge, TextWriter output)
	{
		var failed = 0;
		var known = 0;
		for (var seed = 1; seed <= seeds; seed++) {
			var (outcome, message) = judge (seed);
			if (outcome == UnitTestOutcome.Passed)
				continue;
			if (outcome == UnitTestOutcome.Inconclusive)
				known++;
			else
				failed++;
			output.WriteLine (message);
		}

		return (failed, known);
	}

	static int OnSmallStack (Func<int> body)
	{
		var code = 0;
		var thread = new Thread (() => code = body (), StackBytes);
		thread.Start ();
		thread.Join ();
		return code;
	}

	static int SelfTest (string mode)
	{
		switch (mode) {
			case "ok":
				Console.WriteLine ("selftest ok");
				return 0;
			case "overflow":
				return Recurse (0, int.MaxValue);
			case "stack":
				// Each frame holds at least 1 KiB, so the depth reached before the runtime reports the stack
				// nearly full is a lower bound on the stack size in KiB, whatever the JIT tier.
				Console.WriteLine ($"stack-kib={MeasureStack (0)}");
				return 0;
			case "throw":
				throw new InvalidOperationException ("selftest throw");
			case "allocate":
				var held = new List<byte[]> ();
				while (true)
					held.Add (new byte[64 * 1024 * 1024]);
			case "hang":
				Thread.Sleep (Timeout.Infinite);
				return 0;
			default:
				Console.Error.WriteLine ($"unknown selftest '{mode}' (kit-depth for cases)");
				return UsageExitCode;
		}
	}

	[System.Runtime.CompilerServices.MethodImpl (System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
	static int MeasureStack (int depth)
	{
		Span<byte> pad = stackalloc byte[1024];
		pad[^1] = (byte)depth;
		if (!System.Runtime.CompilerServices.RuntimeHelpers.TryEnsureSufficientExecutionStack ())
			return depth;
		var deepest = MeasureStack (depth + 1);
		return pad[^1] == (byte)depth ? deepest : -1;
	}

	// Each frame keeps a value live after the call, so the JIT cannot turn this into a loop.
	static int Recurse (int depth, int limit) => depth == limit ? depth : Recurse (depth + 1, limit) + 1;
}
