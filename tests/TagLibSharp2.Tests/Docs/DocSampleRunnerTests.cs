// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

namespace TagLibSharp2.Tests.Docs;

/// <summary>The doc-sample runner reads each block's marker, and compiles, parses and runs as the marker says.</summary>
[TestClass]
// A sample that runs does so in a directory of its own, set as the process's current directory.
[DoNotParallelize]
[TestCategory ("Kit")]
public sealed class DocSampleRunnerTests
{
	static readonly string[] Page = [
		"# Title",
		"```csharp",
		"var x = 1;",
		"```",
		"<!-- doc-test: run -->",
		"",
		"```cs",
		"Console.WriteLine (2);",
		"```",
		"<!-- doc-test: fragment -->",
		"```C#",
		"tag.Title = \"x\";",
		"```",
		"<!-- doc-test: fails -->",
		"```csharp",
		"var file = TagLib.File.Create (\"a.mp3\");",
		"```",
		"<!-- doc-test: skip needs a device -->",
		"```csharp",
		"Play ();",
		"```",
		"```bash",
		"dotnet build",
		"```",
	];

	[TestMethod]
	public void Extract_ReadsEachCSharpBlockWithItsMarker ()
	{
		var samples = DocSamples.Extract ("page.md", Page).ToList ();

		CollectionAssert.AreEqual (
			new[] { DocSamples.Mode.Compile, DocSamples.Mode.Run, DocSamples.Mode.Fragment, DocSamples.Mode.Fails, DocSamples.Mode.Skip },
			samples.Select (sample => sample.Mode).ToArray ());
		Assert.AreEqual ("page.md:2", samples[0].Name);
		Assert.AreEqual ("needs a device", samples[4].Reason);
		Assert.AreEqual ("Console.WriteLine (2);", samples[1].Code);
	}

	[TestMethod]
	public void Extract_RefusesAMisspeltMarker ()
	{
		var error = Assert.ThrowsExactly<FormatException> (() => DocSamples.Extract ("page.md", ["<!-- doc-test: runs -->", "```csharp", "x", "```"]).ToList ());

		Assert.Contains ("page.md:1", error.Message);
	}

	[TestMethod]
	public void Extract_AllowsProseMentioningDocTestAndArrowsInSkipReasons ()
	{
		string[] markdown = [
			"Add a `doc-test` comment before a block:",
			"```csharp",
			"var a = 1;",
			"```",
			"<!-- doc-test: skip TagLib# -> TagLibSharp2 -->",
			"```csharp",
			"var b = 2;",
			"```",
		];

		var samples = DocSamples.Extract ("guide.md", markdown).ToList ();

		Assert.HasCount (2, samples);
		Assert.AreEqual (DocSamples.Mode.Compile, samples[0].Mode);
		Assert.AreEqual (DocSamples.Mode.Skip, samples[1].Mode);
		Assert.AreEqual ("TagLib# -> TagLibSharp2", samples[1].Reason);
	}

	[TestMethod]
	public void Extract_IgnoresNestedCSharpInsideNonCSharpFence_AndRejectsUnclosedFence ()
	{
		string[] nested = [
			"````markdown",
			"```csharp",
			"not a sample",
			"```",
			"````",
			"```csharp",
			"var real = 1;",
			"```",
		];

		var samples = DocSamples.Extract ("nested.md", nested).ToList ();

		Assert.HasCount (1, samples);
		Assert.AreEqual ("var real = 1;", samples[0].Code);
		Assert.ThrowsExactly<FormatException> (() => DocSamples.Extract ("unclosed.md", ["```csharp", "var x = 1;"]).ToList ());
	}

	[TestMethod]
	public void Extract_IgnoresNestedCSharpInsideOuterFenceWithInfoAttributes ()
	{
		string[] nested = [
			"````markdown title=\"demo\"",
			"```csharp",
			"not a sample",
			"```",
			"````",
			"```csharp",
			"var real = 1;",
			"```",
		];

		var samples = DocSamples.Extract ("attrs.md", nested).ToList ();

		Assert.HasCount (1, samples);
		Assert.AreEqual ("var real = 1;", samples[0].Code);
	}

	[TestMethod]
	public void CompileErrors_NamesAnUndefinedName ()
	{
		var errors = DocSamples.CompileErrors ("tag.Title = \"x\";", out _);

		Assert.IsNotEmpty (errors);
		Assert.IsTrue (errors.Any (error => error.Contains ("CS0103", StringComparison.Ordinal) && error.Contains ("tag", StringComparison.Ordinal)),
			string.Join ("\n", errors));
	}

	[TestMethod]
	public void CompileErrors_NoneForAProgramUsingTheLibrary () =>
		Assert.IsEmpty (DocSamples.CompileErrors ("using TagLibSharp2.Core;\nvar result = MediaFile.ReadFromData (new byte[16]);\nConsole.WriteLine (result.IsSuccess);", out _));

	[TestMethod]
	public void SyntaxErrors_NoneForAFragmentThatParses () =>
		Assert.IsEmpty (DocSamples.SyntaxErrors ("tag.Title = \"x\";"));

	[TestMethod]
	public void Run_ReportsWhatTheSampleThrew ()
	{
		Assert.IsEmpty (DocSamples.CompileErrors ("throw new InvalidOperationException (\"boom\");", out var assembly));

		Assert.IsInstanceOfType<InvalidOperationException> (DocSamples.Run (assembly!));
	}

	[TestMethod]
	public void Run_IsNullForASampleThatFinishes ()
	{
		Assert.IsEmpty (DocSamples.CompileErrors ("using TagLibSharp2.Core;\nFile.WriteAllText (\"x.txt\", \"ok\");\n_ = MediaFile.ReadFromData (new byte[16]);\nawait Task.Yield ();", out var assembly));

		Assert.IsNull (DocSamples.Run (assembly!));
	}
}
