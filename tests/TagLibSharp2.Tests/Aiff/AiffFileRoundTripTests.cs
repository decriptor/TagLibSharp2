// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Aiff;
using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Id3.Id3v2.Frames;
using TagLibSharp2.Tests.Core;

namespace TagLibSharp2.Tests.Aiff;

/// <summary>
/// Tests that verify AIFF data preservation through read-write-read cycles.
/// </summary>
[TestClass]
public class AiffFileRoundTripTests
{
	static BinaryData CreateMinimalAiff () =>
		TestBuilders.Aiff.Form ("AIFF",
			TestBuilders.Aiff.CommChunk (2, 1000, 16, 44100),
			TestBuilders.Aiff.SsndChunk (0));

	[TestMethod]
	public void MinimalFile_PreservesStructure ()
	{
		// Arrange
		var original = CreateMinimalAiff ();

		// Act
		Assert.IsTrue (AiffFile.TryRead (original, out var file1), "First parse failed");

		file1!.Id3v2Tag = new Id3v2Tag { Title = "Test Title", Artist = "Test Artist" };

		var written = file1.Render ();
		Assert.IsTrue (written.Length > 0, "Render produced empty output");

		Assert.IsTrue (AiffFile.TryRead (written, out var file2), "Second parse failed");

		// Assert
		Assert.AreEqual ("Test Title", file2!.Tag?.Title);
		Assert.AreEqual ("Test Artist", file2.Tag?.Artist);
	}

	[TestMethod]
	public void MultipleWrites_NoSignificantDataGrowth ()
	{
		// Arrange
		var original = CreateMinimalAiff ();

		// Act: Write multiple times
		Assert.IsTrue (AiffFile.TryRead (original, out var file1));
		file1!.Id3v2Tag = new Id3v2Tag { Title = "Title", Artist = "Artist" };
		var written1 = file1.Render ();
		var size1 = written1.Length;

		Assert.IsTrue (AiffFile.TryRead (written1, out var file2));
		var written2 = file2!.Render ();
		var size2 = written2.Length;

		Assert.IsTrue (AiffFile.TryRead (written2, out var file3));
		var written3 = file3!.Render ();
		var size3 = written3.Length;

		// Assert: Sizes should be stable (allowing for small padding variations)
		var maxDelta = Math.Max (size1, size2) * 0.1; // Allow 10% variance for padding
		Assert.IsTrue (
			Math.Abs (size2 - size1) <= maxDelta,
			$"Size grew unexpectedly from {size1} to {size2}");
		Assert.IsTrue (
			Math.Abs (size3 - size2) <= maxDelta,
			$"Size grew unexpectedly from {size2} to {size3}");
	}

	[TestMethod]
	public void Id3TagWithOnlyAlbumArtist_IsWritten ()
	{
		Assert.IsTrue (AiffFile.TryRead (CreateMinimalAiff (), out var file));
		file!.Id3v2Tag = new Id3v2Tag { AlbumArtist = "Various" };

		Assert.IsTrue (AiffFile.TryRead (file.Render (), out var reloaded));

		Assert.AreEqual ("Various", reloaded!.Id3v2Tag?.AlbumArtist);
	}

	// An AIFF with no sample frames may have no SSND chunk (AIFF 1.3: "If numSampleFrames is zero, then a Sound Data
	// chunk need not be present"), so a stream read holds the whole file, as a read from the bytes does. Both then save
	// over a file holding those bytes alike (#280, as for a WAV with no samples): after a Clear and a first save, the
	// second save starts from the file the first wrote.
	[TestMethod]
	public void NoSoundChunk_StreamAndDataReads_SaveOverTheFileAlike ()
	{
		var original = TestBuilders.Aiff.Form ("AIFF",
			TestBuilders.Aiff.CommChunk (2, 0, 16, 44100),
			TestBuilders.Aiff.Chunk ("ID3 ", new Id3v2Tag (Id3v2Version.V23) { Title = "Old" }.Render ().ToArray ()));

		byte[] SaveTwice (Func<byte[], IMediaFile> read)
		{
			var files = new MockFileSystem ();
			files.AddFile ("/a.aif", original);
			var file = read (original);
			file.Tag!.Clear ();
			Assert.IsTrue (((AiffFile)file).SaveToFile ("/a.aif", files).IsSuccess, "first save");
			file.Tag!.Title = "New";
			Assert.IsTrue (((AiffFile)file).SaveToFile ("/a.aif", files).IsSuccess, "second save");
			return files.ReadAllBytes ("/a.aif");
		}

		var fromData = SaveTwice (bytes => (IMediaFile)MediaFile.ReadFromData (bytes, "x.aif").File!);
		var fromStream = SaveTwice (bytes => (IMediaFile)MediaFile.Read (new MemoryStream (bytes), "x.aif").File!);

		CollectionAssert.AreEqual (fromData, fromStream);
	}

	// A sample-less file read from a stream keeps what identifies its bytes only when the form is the whole stream:
	// bytes after the form stay on disk, and a save over the file refuses them, so reading them to describe the file
	// would be a whole extra pass. With 4 MiB after the form, the read takes the form and the probe of what follows it.
	[TestMethod]
	[DataRow ("aif")]
	[DataRow ("wav")]
	public void NoSamples_BytesAfterTheForm_AStreamReadDoesNotReadThem (string format)
	{
		var form = format == "aif"
			? TestBuilders.Aiff.Form ("AIFF",
				TestBuilders.Aiff.CommChunk (2, 0, 16, 44100),
				TestBuilders.Aiff.Chunk ("ID3 ", new Id3v2Tag (Id3v2Version.V23) { Title = "Old" }.Render ().ToArray ()))
			: TestBuilders.Wav.CreateMinimal (soundBytes: 0);
		byte[] file = [.. form, .. new byte[4 * 1024 * 1024]];
		using var stream = new Kit.CountingStream (new MemoryStream (file, writable: false));

		var read = MediaFile.Read (stream, "x." + format);

		Assert.IsTrue (read.IsSuccess, read.Error);
		Assert.IsLessThan (64 * 1024, stream.BytesRead, $"{stream.BytesRead} of {file.Length} bytes");
	}
}
