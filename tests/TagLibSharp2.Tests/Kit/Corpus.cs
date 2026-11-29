// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

namespace TagLibSharp2.Tests.Kit;

/// <summary>
/// Finds real sample files for the tests that need them. <c>TAGLIBSHARP2_TEST_CORPUS</c> lists the roots,
/// separated by <see cref="Path.PathSeparator"/>. A test whose file is in no root is inconclusive, so CI,
/// which has no corpus, skips it.
/// </summary>
public static class Corpus
{
	/// <summary>The environment variable that lists the corpus roots.</summary>
	public const string Variable = "TAGLIBSHARP2_TEST_CORPUS";

	/// <summary>The path of <paramref name="name"/> under a root in <see cref="Variable"/>.</summary>
	public static string Sample (string name) => Sample (name, Environment.GetEnvironmentVariable (Variable));

	/// <summary>
	/// The path of <paramref name="name"/> under one of <paramref name="roots"/>: the root itself, or a TagLib#
	/// checkout's <c>tests/TaglibSharp.Tests/samples</c>.
	/// </summary>
	public static string Sample (string name, string? roots)
	{
		foreach (var root in (roots ?? "").Split (Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)) {
			var path = Path.Combine (root, name);
			if (File.Exists (path))
				return path;
			path = Path.Combine (root, "tests", "TaglibSharp.Tests", "samples", name);
			if (File.Exists (path))
				return path;
		}

		Assert.Inconclusive ($"Set {Variable} to a directory that contains {name}.");
		return "";
	}
}
