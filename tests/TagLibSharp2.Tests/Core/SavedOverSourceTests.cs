// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using static TagLibSharp2.Tests.Core.SpanSaveKit;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// The read-back that tells a format whether its save rewrote its source (#179): the file's length, and the bytes the
/// save wrote at their offsets.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class SavedOverSourceTests
{
	// Longer than one 64 KiB copy chunk, so a part is compared in more than one read.
	static readonly byte[] File = [.. Sound (70_000)];

	static MockFileSystem Disk ()
	{
		var files = new MockFileSystem ();
		files.AddFile ("/f", File);
		return files;
	}

	[TestMethod]
	public void Holds_TheBytesAtTheirOffsets_IsTrue () =>
		Assert.IsTrue (SavedOverSource.Holds ("/f", Disk (), File.Length,
			new WrittenBytes (0, File.AsMemory (0, 66_000)),
			new WrittenBytes (69_000, File.AsMemory (69_000))));

	[TestMethod]
	public void Holds_NoParts_IsTheLengthAlone ()
	{
		Assert.IsTrue (SavedOverSource.Holds ("/f", Disk (), File.Length));
		Assert.IsFalse (SavedOverSource.Holds ("/f", Disk (), File.Length - 1));
	}

	[TestMethod]
	[DataRow (0)]
	[DataRow (65_536)]
	[DataRow (69_999)]
	public void Holds_ADifferentByte_IsFalse (int at)
	{
		var expected = (byte[])File.Clone ();
		expected[at] ^= 0x80;

		Assert.IsFalse (SavedOverSource.Holds ("/f", Disk (), File.Length, new WrittenBytes (0, expected)));
	}

	[TestMethod]
	public void Holds_APartPastTheEnd_IsFalse () =>
		Assert.IsFalse (SavedOverSource.Holds ("/f", Disk (), File.Length, new WrittenBytes (File.Length - 1, File.AsMemory (0, 2))));

	// The file ends after the bytes that match: the rest of the part is not there.
	[TestMethod]
	public void Holds_APartThatRunsPastTheEnd_IsFalse () =>
		Assert.IsFalse (SavedOverSource.Holds ("/f", Disk (), File.Length, new WrittenBytes (File.Length - 1, new byte[] { File[^1], 0 })));

	[TestMethod]
	public void Holds_ANegativeOffset_IsFalse () =>
		Assert.IsFalse (SavedOverSource.Holds ("/f", Disk (), File.Length, new WrittenBytes (-1, File.AsMemory (0, 1))));

	[TestMethod]
	public void Holds_NoSourcePath_IsFalse () =>
		Assert.IsFalse (SavedOverSource.Holds (null, Disk (), File.Length));

	[TestMethod]
	public void Holds_ASourceThatCannotBeRead_IsFalse ()
	{
		var files = Disk ();
		files.MarkInaccessible ("/f");

		Assert.IsFalse (SavedOverSource.Holds ("/f", files, File.Length));
	}

	[TestMethod]
	public void Holds_AMissingSource_IsFalse () =>
		Assert.IsFalse (SavedOverSource.Holds ("/missing", Disk (), File.Length));

	// A read-back that fails after a save over the source leaves the object with the offsets of the file it had. The
	// next path save then finds a source of another length and fails instead of applying them to it.
	[TestMethod]
	[DataRow (".mp3")]
	[DataRow (".flac")]
	[DataRow (".aac")]
	public async Task ReadBackThatFails_TheNextSaveFailsAndWritesNothing (string fixture)
	{
		var original = Fixtures[fixture].Build ();
		var files = new FailingReadBack (new MockFileSystem ());
		var file = Open (fixture, "path", original, files.Inner);
		Retitle (file, "A first title that is longer than the one it was read with " + new string ('x', 4000));
		var first = await SavePath (file, null, sync: true, files);
		Assert.IsTrue (first.IsSuccess, first.Error);
		var onDisk = files.Inner.ReadAllBytes ("/in" + fixture);
		Retitle (file, "Second");

		var second = await SavePath (file, null, sync: true, files.Inner);

		Assert.AreEqual (
			$"Cannot save this {Fixtures[fixture].Name} file: the source file is {onDisk.Length} bytes, but the file it was read from was {original.Length} bytes.",
			second.Error);
		CollectionAssert.AreEqual (onDisk, files.Inner.ReadAllBytes ("/in" + fixture));
	}

	// Reads fail once a move has replaced a file, as when the source becomes unreadable right after a save.
	sealed class FailingReadBack (MockFileSystem inner) : IFileSystem
	{
		bool _moved;

		public MockFileSystem Inner => inner;

		public bool FileExists (string path) => inner.FileExists (path);

		public Stream OpenRead (string path) => _moved ? throw new IOException ("unreadable") : inner.OpenRead (path);

		public Stream OpenReadWrite (string path) => inner.OpenReadWrite (path);

		public Stream Create (string path) => inner.Create (path);

		public byte[] ReadAllBytes (string path) => inner.ReadAllBytes (path);

		public Task<byte[]> ReadAllBytesAsync (string path, CancellationToken cancellationToken = default) =>
			inner.ReadAllBytesAsync (path, cancellationToken);

		public void WriteAllBytes (string path, ReadOnlySpan<byte> data) => inner.WriteAllBytes (path, data);

		public Task WriteAllBytesAsync (string path, ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default) =>
			inner.WriteAllBytesAsync (path, data, cancellationToken);

		public void Delete (string path) => inner.Delete (path);

		public void Move (string sourcePath, string destinationPath)
		{
			inner.Move (sourcePath, destinationPath);
			_moved = true;
		}

		public string? GetDirectoryName (string path) => inner.GetDirectoryName (path);

		public string GetFileName (string path) => inner.GetFileName (path);

		public string CombinePath (string path1, string path2) => inner.CombinePath (path1, path2);
	}
}
