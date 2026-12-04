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
	public static IEnumerable<object[]> Samples () => DocSamples.All.Select (sample => new object[] { sample.Name });

	[TestMethod]
	public void Documentation_HasSamples () =>
		Assert.IsGreaterThan (0, DocSamples.All.Count (sample => sample.Mode is DocSamples.Mode.Compile or DocSamples.Mode.Run));

	[ContractTestMethod]
	[DynamicData (nameof (Samples))]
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
