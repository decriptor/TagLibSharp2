// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Image;
using TagLibSharp2.Tests.Kit;
using TagLibSharp2.Tests.Kit.Contracts;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// A stream may return fewer bytes than a read asks for, and still not be at its end: <see cref="Stream.Read(byte[], int, int)"/>
/// returns "the total number of bytes read into the buffer. This can be less than the number of bytes requested if
/// that many bytes are not currently available". Network, pipe and decompression streams do. Every other stream and
/// file system double in the suite returns each read in full, so a reader that took one read for the whole count
/// passed everything. Here each read returns seven bytes at most.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Core")]
public sealed class ShortReadTests
{
	const int Most = 7;

	public static IEnumerable<object[]> BuiltFixtures => FormatRegistry.Built.Select (fixture => new object[] { fixture.Name });

	// The fixtures a save can edit: all but the still images this library reads and has no tag for (BMP, TIFF and the
	// like), which have nothing to change.
	public static IEnumerable<object[]> EditableFixtures => FormatRegistry.Built
		.Where (fixture => MediaFile.ReadFromData (fixture.Bytes, fixture.SourcePath).File is not StillImageFile { Tag: null })
		.Select (fixture => new object[] { fixture.Name });

	// 200 bytes, each its own index, so a byte that is missing, repeated or out of place shows.
	static byte[] Counted () => [.. Enumerable.Range (0, 200).Select (i => (byte)i)];

	[TestMethod]
	public void StreamCopy_Read_FillsTheCountFromShortReads ()
	{
		var destination = new byte[3 + 200];
		var chunk = new byte[StreamCopy.ChunkSize];

		StreamCopy.Read (new ShortReadStream (Counted ()), destination, 3, 200, chunk);

		CollectionAssert.AreEqual ((byte[])[0, 0, 0, .. Counted ()], destination);
	}

	[TestMethod]
	public void StreamCopy_Copy_WritesTheCountFromShortReads ()
	{
		var destination = new MemoryStream ();
		var chunk = new byte[StreamCopy.ChunkSize];

		StreamCopy.Copy (new ShortReadStream (Counted ()), destination, 150, chunk);

		CollectionAssert.AreEqual (Counted ()[..150], destination.ToArray ());
	}

	[TestMethod]
	[DynamicData (nameof (BuiltFixtures))]
	public void Read_FromAStreamThatReadsShort_IsTheReadFromAStreamThatDoesNot (string name)
	{
		var fixture = FormatRegistry.Named (name);

		var whole = MediaFile.Read (new MemoryStream (fixture.Bytes, writable: false), fixture.SourcePath);
		var shortened = MediaFile.Read (new ShortReadStream (fixture.Bytes), fixture.SourcePath);

		Assert.IsTrue (whole.IsSuccess, whole.Error);
		Assert.IsTrue (shortened.IsSuccess, shortened.Error);
		var expected = Facts.Of (whole.File, withoutPictures: false);
		var actual = Facts.Of (shortened.File, withoutPictures: false);
		Assert.AreEqual (expected, actual, Facts.FirstDifference (expected, actual));
	}

	// MediaFile.ReadAsync fills its reads in a loop of its own, apart from the one MediaFile.Read uses.
	[TestMethod]
	[DynamicData (nameof (BuiltFixtures))]
	public async Task ReadAsync_FromAStreamThatReadsShort_IsTheReadFromAStreamThatDoesNot (string name)
	{
		var fixture = FormatRegistry.Named (name);

		var whole = await MediaFile.ReadAsync (new MemoryStream (fixture.Bytes, writable: false), fixture.SourcePath);
		var shortened = await MediaFile.ReadAsync (new ShortReadStream (fixture.Bytes), fixture.SourcePath);

		Assert.IsTrue (whole.IsSuccess, whole.Error);
		Assert.IsTrue (shortened.IsSuccess, shortened.Error);
		var expected = Facts.Of (whole.File, withoutPictures: false);
		var actual = Facts.Of (shortened.File, withoutPictures: false);
		Assert.AreEqual (expected, actual, Facts.FirstDifference (expected, actual));
	}

	// Every read that takes a path and a file system, sync and async, MediaFile's and the format's own: the file
	// system's streams read short. A format with no read of its own of a kind has no row for it, and no other row is
	// left out: a read that fails fails its row.
	public static IEnumerable<object[]> PathReads =>
		from fixture in FormatRegistry.Built
		from entry in ReadEntry.All
		where entry.HasSource && !FormatHasNoSuchRead (fixture, entry)
		select new object[] { fixture.Name, entry.Name };

	static bool FormatHasNoSuchRead (ContractFixture fixture, ReadEntry entry) =>
		(entry == ReadEntry.FormatPath || entry == ReadEntry.FormatAsyncPath)
		&& entry.Read (fixture.Bytes, fixture.SourcePath, fixture.NewFileSystem (), fixture.FileType ?? typeof (object)) is (null, { } error)
		&& error.EndsWith (" (string, IFileSystem)", StringComparison.Ordinal);

	[TestMethod]
	[DynamicData (nameof (PathReads))]
	public void PathRead_FromAFileThatReadsShort_IsTheReadFromOneThatDoesNot (string name, string entryName)
	{
		var fixture = FormatRegistry.Named (name);
		var entry = ReadEntry.Named (entryName);

		var whole = fixture.Open (entry, fixture.NewFileSystem ());
		var shortened = fixture.Open (entry, new ShortReadFileSystem (fixture.NewFileSystem ()));

		var expected = Facts.Of (whole, withoutPictures: false);
		var actual = Facts.Of (shortened, withoutPictures: false);
		Assert.AreEqual (expected, actual, Facts.FirstDifference (expected, actual));
	}

	[TestMethod]
	[DynamicData (nameof (EditableFixtures))]
	public void PathSave_FromAFileThatReadsShort_WritesWhatOneThatDoesNotWrites (string name)
	{
		var fixture = FormatRegistry.Named (name);

		var whole = EditedAndSaved (fixture, shortReads: false);
		var shortened = EditedAndSaved (fixture, shortReads: true);

		CollectionAssert.AreNotEqual (fixture.Bytes, whole, "the edit changed the file");
		CollectionAssert.AreEqual (whole, shortened);
	}

	// The fixture read from its path, given a title (a still image a comment, which every one that has a tag holds),
	// and saved to another path: the bytes of that file.
	static byte[] EditedAndSaved (ContractFixture fixture, bool shortReads)
	{
		var stored = fixture.NewFileSystem ();
		IFileSystem files = shortReads ? new ShortReadFileSystem (stored) : stored;
		var read = MediaFile.Read (fixture.SourcePath, files);
		Assert.IsTrue (read.IsSuccess, read.Error);
		var file = (IMediaFile)read.File!;
		if (file is StillImageFile image)
			image.Tag!.Comment = "Short reads";
		else
			SpanSaveKit.Retitle (file, "Short reads");

		var saved = SpanSaveKit.SavePath (file, "/out" + fixture.Extension, sync: true, files).GetAwaiter ().GetResult ();

		Assert.IsTrue (saved.IsSuccess, saved.Error);
		return stored.ReadAllBytes ("/out" + fixture.Extension);
	}

	/// <summary>A seekable stream over bytes whose every read returns <see cref="Most"/> bytes at most.</summary>
	sealed class ShortReadStream (byte[] bytes) : Stream
	{
		readonly MemoryStream _inner = new (bytes, writable: false);

		public override bool CanRead => true;

		public override bool CanSeek => true;

		public override bool CanWrite => false;

		public override long Length => _inner.Length;

		public override long Position {
			get => _inner.Position;
			set => _inner.Position = value;
		}

		public override int Read (byte[] buffer, int offset, int count) => _inner.Read (buffer, offset, Math.Min (count, Most));

		public override int Read (Span<byte> buffer) => _inner.Read (buffer.Slice (0, Math.Min (buffer.Length, Most)));

		public override Task<int> ReadAsync (byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
			Task.FromResult (Read (buffer, offset, count));

		public override ValueTask<int> ReadAsync (Memory<byte> buffer, CancellationToken cancellationToken = default) =>
			new (Read (buffer.Span));

		public override long Seek (long offset, SeekOrigin origin) => _inner.Seek (offset, origin);

		public override void Flush () { }

		public override void SetLength (long value) => throw new NotSupportedException ();

		public override void Write (byte[] buffer, int offset, int count) => throw new NotSupportedException ();
	}

	/// <summary>The files of <paramref name="stored"/>, each opened for reading as a <see cref="ShortReadStream"/>.</summary>
	sealed class ShortReadFileSystem (MockFileSystem stored) : IFileSystem
	{
		public bool FileExists (string path) => stored.FileExists (path);

		public Stream OpenRead (string path) => new ShortReadStream (stored.ReadAllBytes (path));

		public Stream OpenReadWrite (string path) => stored.OpenReadWrite (path);

		public Stream Create (string path) => stored.Create (path);

		public byte[] ReadAllBytes (string path) => stored.ReadAllBytes (path);

		public Task<byte[]> ReadAllBytesAsync (string path, CancellationToken cancellationToken = default) =>
			stored.ReadAllBytesAsync (path, cancellationToken);

		public void WriteAllBytes (string path, ReadOnlySpan<byte> data) => stored.WriteAllBytes (path, data);

		public Task WriteAllBytesAsync (string path, ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default) =>
			stored.WriteAllBytesAsync (path, data, cancellationToken);

		public void Delete (string path) => stored.Delete (path);

		public void Move (string sourcePath, string destinationPath) => stored.Move (sourcePath, destinationPath);

		public string? GetDirectoryName (string path) => stored.GetDirectoryName (path);

		public string GetFileName (string path) => stored.GetFileName (path);

		public string CombinePath (string path1, string path2) => stored.CombinePath (path1, path2);
	}
}
