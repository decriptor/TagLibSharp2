// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Tests.Kit;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// SavedOverSource.HoldsFile, which a carrier asks before it settles a tag a save emptied: a save to the source's own
/// full path on its own file system answers true without reading either file (review 3); another spelling of that
/// path is compared byte for byte; another file is not the source.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class HoldsFileTests
{
	static readonly byte[] Bytes = [1, 2, 3, 4, 5];

	[TestMethod]
	public void SamePath_SameFileSystem_IsTrueWithoutARead ()
	{
		var files = new CountingFileSystem ();
		files.AddFile ("/dir/f.wav", Bytes);

		Assert.IsTrue (SavedOverSource.HoldsFile ("/dir/f.wav", files, "/dir/f.wav", files));
		Assert.AreEqual (0L, files.BytesRead);
	}

	[TestMethod]
	public void AnotherSpelling_IsCompared ()
	{
		var files = new CountingFileSystem ();
		files.AddFile ("/dir/f.wav", Bytes);
		files.AddFile ("/dir/sub/../g.wav", Bytes);

		Assert.IsTrue (SavedOverSource.HoldsFile ("/dir/f.wav", files, "/dir/sub/../g.wav", files), "same bytes");
		Assert.AreEqual (2L * Bytes.Length, files.BytesRead);
	}

	[TestMethod]
	public void AnotherFile_IsNotTheSource ()
	{
		var files = new CountingFileSystem ();
		files.AddFile ("/dir/f.wav", Bytes);
		files.AddFile ("/dir/g.wav", [1, 2, 3, 4, 6]);

		Assert.IsFalse (SavedOverSource.HoldsFile ("/dir/f.wav", files, "/dir/g.wav", files));
	}

	[TestMethod]
	public void SamePath_AnotherFileSystem_IsCompared ()
	{
		var source = new CountingFileSystem ();
		source.AddFile ("/dir/f.wav", Bytes);
		var other = new MockFileSystem ();
		other.AddFile ("/dir/f.wav", [9, 9]);

		Assert.IsFalse (SavedOverSource.HoldsFile ("/dir/f.wav", source, "/dir/f.wav", other));
	}
}
