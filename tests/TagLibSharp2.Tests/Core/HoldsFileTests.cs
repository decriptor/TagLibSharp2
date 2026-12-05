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

	// A save writes a tag at the start of a file or at its end, so two files of one length that are not the same file
	// differ at one end or the other: the compare looks at both ends before the middle, and stops at the first chunk
	// that differs, so a copy saved elsewhere costs a chunk or two of each file, not both files whole.
	[TestMethod]
	[DataRow (0)]
	[DataRow (Size - 1)]
	public void SameLength_DifferingAtAnEnd_ReadsAtMostTwoChunksOfEach (int differsAt)
	{
		var files = new CountingFileSystem ();
		var source = new byte[Size];
		var written = new byte[Size];
		written[differsAt] = 1;
		files.AddFile ("/dir/f.wav", source);
		files.AddFile ("/dir/g.wav", written);

		Assert.IsFalse (SavedOverSource.HoldsFile ("/dir/f.wav", files, "/dir/g.wav", files));
		Assert.IsLessThanOrEqualTo (4L * StreamCopy.ChunkSize, files.BytesRead);
	}

	[TestMethod]
	[DataRow (Size / 2)]
	[DataRow (StreamCopy.ChunkSize)]
	[DataRow (Size - StreamCopy.ChunkSize - 1)]
	public void SameLength_DifferingInTheMiddle_IsNotTheSource (int differsAt)
	{
		var files = new MockFileSystem ();
		var written = new byte[Size];
		written[differsAt] = 1;
		files.AddFile ("/dir/f.wav", new byte[Size]);
		files.AddFile ("/dir/g.wav", written);

		Assert.IsFalse (SavedOverSource.HoldsFile ("/dir/f.wav", files, "/dir/g.wav", files));
	}

	[TestMethod]
	public void AnotherSpelling_OfALargeFile_IsComparedWhole ()
	{
		var files = new CountingFileSystem ();
		var bytes = new byte[Size];
		bytes[Size / 2] = 7;
		files.AddFile ("/dir/f.wav", bytes);
		files.AddFile ("/dir/sub/../g.wav", bytes);

		Assert.IsTrue (SavedOverSource.HoldsFile ("/dir/f.wav", files, "/dir/sub/../g.wav", files));
		Assert.AreEqual (2L * Size, files.BytesRead);
	}

	const int Size = 1024 * 1024 + 17;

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
