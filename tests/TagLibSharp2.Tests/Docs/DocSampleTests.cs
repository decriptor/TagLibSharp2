// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Tests.Kit.Contracts;

namespace TagLibSharp2.Tests.Docs;

/// <summary>
/// Every C# sample in the documentation compiles against the library, and runs when it says it does (#237). A sample
/// is tested as its marker says (<see cref="DocSamples"/>); a sample with no marker must compile.
/// </summary>
[TestClass]
// A sample that runs does so in a directory of its own, set as the process's current directory.
[DoNotParallelize]
[TestCategory ("Docs")]
public sealed class DocSampleTests
{
	// Every file whose blocks all fail today, and the blocks that fail in the three files where some compile. A block that
	// compiles today is not listed, so an API change that breaks it fails its row instead of reading as #237.
	const string Failing =
		"CONTRIBUTING.md:*|docs/ARCHITECTURE.md:*|docs/BUILDING.md:*|docs/CORE-TYPES.md:*|docs/MIGRATION-FROM-TAGLIB.md:*|docs/MP4_COMPREHENSIVE_SPECIFICATION_ROADMAP.md:*|docs/NEW-FORMAT-CHECKLIST.md:*|examples/README.md:*|README.md:*|" +
		"docs/Cookbook.md:1007|docs/Cookbook.md:1029|docs/Cookbook.md:1060|docs/Cookbook.md:116|" +
		"docs/Cookbook.md:137|docs/Cookbook.md:166|docs/Cookbook.md:180|docs/Cookbook.md:190|" +
		"docs/Cookbook.md:211|docs/Cookbook.md:220|docs/Cookbook.md:238|docs/Cookbook.md:24|" +
		"docs/Cookbook.md:261|docs/Cookbook.md:286|docs/Cookbook.md:308|docs/Cookbook.md:324|" +
		"docs/Cookbook.md:357|docs/Cookbook.md:40|docs/Cookbook.md:400|docs/Cookbook.md:437|" +
		"docs/Cookbook.md:469|docs/Cookbook.md:552|docs/Cookbook.md:67|docs/Cookbook.md:726|" +
		"docs/Cookbook.md:756|docs/Cookbook.md:780|docs/Cookbook.md:814|docs/Cookbook.md:842|" +
		"docs/Cookbook.md:862|docs/Cookbook.md:89|docs/Cookbook.md:892|docs/Cookbook.md:976|" +
		"docs/Cookbook.md:98|docs/QuickStart.md:114|docs/QuickStart.md:136|docs/QuickStart.md:153|" +
		"docs/QuickStart.md:178|docs/QuickStart.md:194|docs/QuickStart.md:221|docs/QuickStart.md:236|" +
		"docs/QuickStart.md:260|docs/QuickStart.md:281|docs/QuickStart.md:310|docs/QuickStart.md:35|" +
		"src/TagLibSharp2/README.md:88";

	public static IEnumerable<object[]> Samples () => DocSamples.All.Select (sample => new object[] { sample.Name });

	[TestMethod]
	public void Documentation_HasSamples () =>
		Assert.IsGreaterThan (0, DocSamples.All.Count (sample => sample.Mode is DocSamples.Mode.Compile or DocSamples.Mode.Run));

	[ContractTestMethod]
	[DynamicData (nameof (Samples))]
	[KnownFailure (237, Failing, Expect = "does not compile",
		Why = "main's samples predate the documentation rewrite (PR #254); remove this entry when it lands")]
	public void Sample_DoesWhatItsMarkerSays (string name)
	{
		var sample = DocSamples.All.Single (s => s.Name == name);

		switch (sample.Mode) {
			case DocSamples.Mode.Skip:
				Assert.IsGreaterThan (0, sample.Reason.Length, $"{name}: a skipped sample says why");
				Assert.Inconclusive ($"{name} is skipped: {sample.Reason}");
				break;
			case DocSamples.Mode.Fragment:
				AssertNone (DocSamples.SyntaxErrors (sample.Code), name, "does not parse");
				break;
			case DocSamples.Mode.Fails:
				Assert.IsNotEmpty (DocSamples.CompileErrors (sample.Code, out _), $"{name} is marked as failing to compile, but compiles");
				break;
			default: {
					AssertNone (DocSamples.CompileErrors (sample.Code, out var assembly), name, "does not compile");
					if (sample.Mode == DocSamples.Mode.Run && DocSamples.Run (assembly!) is { } thrown)
						Assert.Fail ($"{name} threw {thrown.GetType ().Name}: {thrown.Message}");
					break;
				}
		}
	}

	static void AssertNone (IReadOnlyList<string> errors, string name, string what)
	{
		if (errors.Count > 0)
			Assert.Fail ($"{name} {what}:\n  " + string.Join ("\n  ", errors));
	}
}
