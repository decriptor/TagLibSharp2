// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

namespace TagLibSharp2.Tests.Kit;

[TestClass]
public sealed class CorpusTests
{
	[TestMethod]
	public void Sample_FindsTheFileInAnyRootOfTheList ()
	{
		var empty = NewDirectory ();
		var root = NewDirectory ();
		try {
			var expected = Write (Path.Combine (root, "sub", "a.flac"));

			var found = Corpus.Sample (Path.Combine ("sub", "a.flac"), empty + Path.PathSeparator + root);

			Assert.AreEqual (expected, found);
		} finally {
			Directory.Delete (empty, true);
			Directory.Delete (root, true);
		}
	}

	[TestMethod]
	public void Sample_FindsATagLibSharpSampleUnderItsCheckoutRoot ()
	{
		var root = NewDirectory ();
		try {
			var expected = Write (Path.Combine (root, "tests", "TaglibSharp.Tests", "samples", "sample.jpg"));

			var found = Corpus.Sample ("sample.jpg", root);

			Assert.AreEqual (expected, found);
		} finally {
			Directory.Delete (root, true);
		}
	}

	[TestMethod]
	[DataRow (null)]
	[DataRow ("")]
	[DataRow ("/no/such/corpus/root")]
	public void Sample_IsInconclusiveWhenNoRootHoldsTheFile (string? roots)
	{
		Assert.ThrowsExactly<AssertInconclusiveException> (() => Corpus.Sample ("missing.flac", roots));
	}

	static string NewDirectory ()
	{
		var path = Path.Combine (Path.GetTempPath (), "tls-corpus-" + Guid.NewGuid ().ToString ("N"));
		Directory.CreateDirectory (path);
		return path;
	}

	static string Write (string path)
	{
		Directory.CreateDirectory (Path.GetDirectoryName (path)!);
		File.WriteAllBytes (path, [1]);
		return path;
	}
}
