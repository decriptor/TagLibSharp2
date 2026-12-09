// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Dff;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Tests.Core;

namespace TagLibSharp2.Tests.Dff;

/// <summary>
/// A path save copies the DSD payload. It does not read or write the file as one buffer,
/// and the bytes match <see cref="DffFile.Render"/>. Render and the span save stay one buffer.
/// Held sample bytes win when the file on disk differs, and that save does not open the source.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Dff")]
public sealed class DffSaveStreamsAudioTests
{
	const int AudioBytes = 256 * 1024;

	[TestMethod]
	[DataRow (false)]
	[DataRow (true)]
	public void SaveToFile_CopiesSoundWithoutLoadingTheFile (bool heldBytes)
	{
		var built = Build ();
		var (file, fs, expected) = Open (built, heldBytes);

		fs.ResetSourceLengthGets ();
		var before = GC.GetAllocatedBytesForCurrentThread ();
		var save = file.SaveToFile ("/out.dff", fs);
		var allocated = GC.GetAllocatedBytesForCurrentThread () - before;

		AssertSaved (save, fs, expected, SourceLength (built, heldBytes), allocated, heldBytes);
	}

	[TestMethod]
	[DataRow (false)]
	[DataRow (true)]
	public async Task SaveToFileAsync_CopiesSoundWithoutLoadingTheFile (bool heldBytes)
	{
		var built = Build ();
		var (file, fs, expected) = Open (built, heldBytes);

		fs.ResetSourceLengthGets ();
		var before = GC.GetAllocatedBytesForCurrentThread ();
		var save = await file.SaveToFileAsync ("/out.dff", fs);
		var allocated = GC.GetAllocatedBytesForCurrentThread () - before;

		AssertSaved (save, fs, expected, SourceLength (built, heldBytes), allocated, heldBytes);
	}

	/// <summary>
	/// Saving with no path writes the source. A windowed file is copied, not read as one buffer. A file that holds its
	/// bytes was read from bytes, and has no source to save over.
	/// </summary>
	[TestMethod]
	[DataRow (false)]
	public async Task SaveToFileAsync_NoPath_CopiesSoundWithoutLoadingTheFile (bool heldBytes)
	{
		var built = Build ();
		var (file, fs, expected) = Open (built, heldBytes);

		fs.ResetSourceLengthGets ();
		var before = GC.GetAllocatedBytesForCurrentThread ();
		var save = await file.SaveToFileAsync (fs);
		var allocated = GC.GetAllocatedBytesForCurrentThread () - before;

		Assert.IsTrue (save.IsSuccess, save.Error);
		Assert.AreEqual (heldBytes ? 0 : 1, fs.SourceLengthGets, "source length reads");
		var originalLength = SourceLength (built, heldBytes);
		Assert.IsTrue (
			allocated < originalLength / 2,
			$"save allocated {allocated} bytes for a {originalLength} byte file");
		AssertSameBytes (expected, fs.Bytes ("/in.dff"));
	}

	/// <summary>
	/// The buffer argument is the file when nothing is held. Held bytes win, and the disk file is not read.
	/// </summary>
	[TestMethod]
	[DataRow (false)]
	[DataRow (true)]
	public async Task SaveToFileAsync_WithOriginalData_MatchesTheSpanOverload (bool heldBytes)
	{
		var built = Build ();
		var (file, _, expectedHeld) = Open (built, heldBytes);
		var supplied = (byte[])built.File.Clone ();
		supplied[built.AudioByte + 100] ^= 0xFF;

		var oracle = DffFile.Read (supplied);
		Assert.IsTrue (oracle.IsSuccess, oracle.Error);
		oracle.File!.EnsureId3v2Tag ().Title = "Changed";
		var expectedSupplied = oracle.File.Render ().ToArray ();

		var disk = new MockFileSystem ();
		disk.AddFile ("/in.dff", built.File);
		var save = await file.SaveToFileAsync ("/out.dff", supplied, disk);

		Assert.IsTrue (save.IsSuccess, save.Error);
		AssertSameBytes (heldBytes ? expectedHeld : expectedSupplied, disk.ReadAllBytes ("/out.dff"));
	}

	static int SourceLength (Built built, bool heldBytes) =>
		(heldBytes ? built.WithTrailer : built.File).Length;

	// No ID3 chunk and no tag edit. Render returns the original bytes, including a short tail
	// that a chunk walk would drop. The path save has to copy those bytes.
	[TestMethod]
	public void SaveToFile_UnchangedFile_CopiesWithoutLoadingTheFile ()
	{
		var original = BuildPlain ();
		var expected = DffFile.Read (original);
		Assert.IsTrue (expected.IsSuccess, expected.Error);
		Assert.IsTrue (expected.File!.Render ().Span.SequenceEqual (original));

		var fs = new ChunkBoundedFileSystem (original.Length + ChunkBoundedFileSystem.MaxChunk);
		fs.Add ("/in.dff", original);
		var read = MediaFile.Read ("/in.dff", fs);
		Assert.IsTrue (read.IsSuccess, read.Error);

		fs.ResetSourceLengthGets ();
		var before = GC.GetAllocatedBytesForCurrentThread ();
		var save = ((DffFile)read.File!).SaveToFile ("/out.dff", fs);
		var allocated = GC.GetAllocatedBytesForCurrentThread () - before;

		Assert.IsTrue (save.IsSuccess, save.Error);
		Assert.AreEqual (1, fs.SourceLengthGets, "source length reads");
		Assert.IsTrue (allocated < original.Length / 2, $"save allocated {allocated} bytes");
		AssertSameBytes (original, fs.Bytes ("/out.dff"));
	}

	/// <summary>
	/// A windowed save opens the source. The source is closed when the destination directory is missing.
	/// </summary>
	[TestMethod]
	public void SaveToFile_DestinationNeverCreated_DisposesTheSource ()
	{
		var original = BuildPlain ();
		var fs = new SaveProbeFileSystem (original, throwOnCreate: true);
		using var readStream = new MemoryStream (original, writable: false);
		var read = DffFile.Read (readStream, "/in.dff", fs);
		Assert.IsTrue (read.IsSuccess, read.Error);

		var save = read.File!.SaveToFile ("/out.dff", fs);

		Assert.IsFalse (save.IsSuccess, save.Error);
		Assert.AreEqual ("I/O error writing file: missing parent", save.Error);
		Assert.IsFalse (fs.FileExists ("/out.dff"));
		Assert.IsNotNull (fs.Opened);
		Assert.IsTrue (fs.Opened.WasDisposed, "source stream still open after Create threw");
	}

	static void AssertSaved (
		FileWriteResult save,
		ChunkBoundedFileSystem fs,
		byte[] expected,
		int originalLength,
		long allocated,
		bool heldBytes)
	{
		Assert.IsTrue (save.IsSuccess, save.Error);
		Assert.AreEqual (heldBytes ? 0 : 1, fs.SourceLengthGets, "source length reads");
		Assert.IsTrue (
			allocated < originalLength / 2,
			$"save allocated {allocated} bytes for a {originalLength} byte file");
		AssertSameBytes (expected, fs.Bytes ("/out.dff"));
	}

	static (DffFile File, ChunkBoundedFileSystem Fs, byte[] Expected) Open (Built built, bool heldBytes)
	{
		// A trailer after FRM8 is not a chunk. The windowed read appends the sound header after
		// that tail and then cannot see it, so the disk case leaves the trailer off.
		var source = heldBytes ? built.WithTrailer : built.File;
		var expected = heldBytes ? built.TrailerExpected : built.Expected;
		if (!heldBytes) {
			var fs = new ChunkBoundedFileSystem (expected.Length + ChunkBoundedFileSystem.MaxChunk);
			fs.Add ("/in.dff", source);
			var read = MediaFile.Read ("/in.dff", fs);
			Assert.IsTrue (read.IsSuccess, read.Error);
			var file = (DffFile)read.File!;
			file.EnsureId3v2Tag ().Title = "Changed";
			return (file, fs, expected);
		}

		// A read from bytes holds them; a path read, DffFile.ReadFromFile included, leaves the sound on disk (#282).
		var stored = DffFile.Read (source);
		Assert.IsTrue (stored.IsSuccess, stored.Error);
		var held = stored.File!;
		held.EnsureId3v2Tag ().Title = "Changed";

		var onDisk = (byte[])source.Clone ();
		onDisk[built.AudioByte] ^= 0xFF;
		var chunkFs = new ChunkBoundedFileSystem (expected.Length + ChunkBoundedFileSystem.MaxChunk);
		chunkFs.Add ("/in.dff", onDisk);
		return (held, chunkFs, expected);
	}

	readonly record struct Built (byte[] File, byte[] WithTrailer, int AudioByte, byte[] Expected, byte[] TrailerExpected);

	// A leading odd ID3 chunk sits in front of the sound data, so removing it moves the DSD
	// payload and the DSTI offset that points into it. An APE footer and ID3v1 tag sit after FRM8.
	static Built Build ()
	{
		var id3 = new Id3v2Tag { Title = "Old" }.Render ().ToArray ();
		if ((id3.Length & 1) == 0)
			id3 = [.. id3, 0];

		var audio = new byte[AudioBytes];
		for (var i = 0; i < audio.Length; i++)
			audio[i] = (byte)((i * 17) % 200 + 1);

		var version = TestBuilders.Dff.VersionChunk ();
		var prop = TestBuilders.Dff.StandardProp (2822400, 2);
		var id3Chunk = TestBuilders.Dff.Chunk ("ID3 ", id3);
		var audioByte = 16 + version.Length + prop.Length + id3Chunk.Length + 12;

		var marker = (ulong)(audioByte + 17);
		var file = TestBuilders.Dff.Frm8 (
			version,
			prop,
			id3Chunk,
			TestBuilders.Dff.Chunk ("DSD ", audio, padByte: null),
			TestBuilders.Dff.DstiChunk ((16, 4), (marker, 4)));

		byte[] withTrailer = [
			.. file,
			.. TestBuilders.Ape.CreateFramedTag ([], headerFlags: null, footerFlags: 0),
			.. TestBuilders.Id3v1.CreateTag (genre: 0)];

		return new Built (file, withTrailer, audioByte, ExpectedOf (file), ExpectedOf (withTrailer));
	}

	// FRM8 with its sound and five bytes after the form.
	static byte[] BuildPlain () =>
		[.. TestBuilders.Dff.Frm8 (
			TestBuilders.Dff.VersionChunk (),
			TestBuilders.Dff.StandardProp (2822400, 2),
			TestBuilders.Dff.Chunk ("DSD ", new byte[AudioBytes], padByte: null)),
		1, 2, 3, 4, 5];

	static byte[] ExpectedOf (byte[] file)
	{
		var parsed = DffFile.Read (file);
		Assert.IsTrue (parsed.IsSuccess, parsed.Error);
		parsed.File!.EnsureId3v2Tag ().Title = "Changed";
		return parsed.File.Render ().ToArray ();
	}

	static void AssertSameBytes (byte[] expected, byte[] actual)
	{
		Assert.AreEqual (expected.Length, actual.Length, "saved length");
		var mismatch = -1;
		var length = Math.Min (expected.Length, actual.Length);
		for (var i = 0; i < length; i++) {
			if (expected[i] == actual[i])
				continue;
			mismatch = i;
			break;
		}

		Assert.AreEqual (-1, mismatch, $"first mismatched byte at {mismatch}");
	}

}
