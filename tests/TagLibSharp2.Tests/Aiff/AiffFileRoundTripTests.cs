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
	public void AllMetadataFields_SurviveRoundTrip ()
	{
		// Arrange
		var original = CreateMinimalAiff ();
		Assert.IsTrue (AiffFile.TryRead (original, out var file));

		// Set all standard metadata fields via Id3v2Tag
		file!.Id3v2Tag = new Id3v2Tag {
			Title = "Round Trip Title",
			Artist = "Round Trip Artist",
			Album = "Round Trip Album",
			Year = "2025",
			Genre = "Rock",
			Track = 5,
			TotalTracks = 12,
			DiscNumber = 1,
			TotalDiscs = 2,
			Composer = "Composer Name",
			Comment = "This is a comment"
		};

		// Act
		var written = file.Render ();
		Assert.IsTrue (AiffFile.TryRead (written, out var reloaded));

		// Assert
		Assert.IsNotNull (reloaded?.Tag);
		Assert.AreEqual ("Round Trip Title", reloaded.Tag.Title);
		Assert.AreEqual ("Round Trip Artist", reloaded.Tag.Artist);
		Assert.AreEqual ("Round Trip Album", reloaded.Tag.Album);
		Assert.AreEqual ("2025", reloaded.Tag.Year);
		Assert.AreEqual ("Rock", reloaded.Tag.Genre);
		Assert.AreEqual (5u, reloaded.Tag.Track);
		Assert.AreEqual (12u, reloaded.Tag.TotalTracks);
		Assert.AreEqual (1u, reloaded.Tag.DiscNumber);
		Assert.AreEqual (2u, reloaded.Tag.TotalDiscs);
		Assert.AreEqual ("Composer Name", reloaded.Tag.Composer);
		Assert.AreEqual ("This is a comment", reloaded.Tag.Comment);
	}

	[TestMethod]
	public void CoverArt_PreservesBinaryData ()
	{
		// Arrange: Create minimal JPEG header bytes
		var jpegData = new byte[] {
			0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10,
			0x4A, 0x46, 0x49, 0x46, 0x00, 0x01,
			0x01, 0x00, 0x00, 0x01, 0x00, 0x01,
			0x00, 0x00, 0xFF, 0xD9
		};

		var original = CreateMinimalAiff ();
		Assert.IsTrue (AiffFile.TryRead (original, out var file));

		// Add picture via Id3v2Tag
		var tag = new Id3v2Tag { Title = "With Art" };
		var picture = new PictureFrame ("image/jpeg", PictureType.FrontCover, "Cover", new BinaryData (jpegData));
		tag.AddPicture (picture);
		file!.Id3v2Tag = tag;

		// Act
		var written = file.Render ();
		Assert.IsTrue (AiffFile.TryRead (written, out var reloaded));

		// Assert
		var pictures = reloaded!.Id3v2Tag!.PictureFrames;
		Assert.AreEqual (1, pictures.Count);
		CollectionAssert.AreEqual (jpegData, pictures[0].PictureData.ToArray ());
	}

	[TestMethod]
	public void AudioProperties_PreservedAfterMetadataChange ()
	{
		// Arrange
		var original = CreateMinimalAiff ();
		Assert.IsTrue (AiffFile.TryRead (original, out var file));
		Assert.IsNotNull (file?.Properties);

		// Store original audio properties
		var originalSampleRate = file.Properties.SampleRate;
		var originalChannels = file.Properties.Channels;
		var originalBitDepth = file.Properties.BitsPerSample;

		// Modify metadata
		file.Id3v2Tag = new Id3v2Tag { Title = "Modified Title" };

		// Act
		var written = file.Render ();
		Assert.IsTrue (AiffFile.TryRead (written, out var reloaded));
		Assert.IsNotNull (reloaded?.Properties);

		// Assert: Audio properties unchanged
		Assert.AreEqual (originalSampleRate, reloaded.Properties.SampleRate);
		Assert.AreEqual (originalChannels, reloaded.Properties.Channels);
		Assert.AreEqual (originalBitDepth, reloaded.Properties.BitsPerSample);
		Assert.AreEqual ("Modified Title", reloaded.Tag?.Title);
	}

	[TestMethod]
	public void RenderOfARenderedFile_WithNoEdit_IsByteIdentical ()
	{
		// Arrange
		var original = CreateMinimalAiff ();

		// Act: Write multiple times
		Assert.IsTrue (AiffFile.TryRead (original, out var file1));
		file1!.Id3v2Tag = new Id3v2Tag { Title = "Title", Artist = "Artist" };
		var written1 = file1.Render ();

		Assert.IsTrue (AiffFile.TryRead (written1, out var file2));
		var written2 = file2!.Render ();

		Assert.IsTrue (AiffFile.TryRead (written2, out var file3));
		var written3 = file3!.Render ();

		// A file this library wrote, read and written again with no edit, is the same bytes.
		CollectionAssert.AreEqual (written1.ToArray (), written2.ToArray ());
		CollectionAssert.AreEqual (written2.ToArray (), written3.ToArray ());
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

		// Writing back what was read changes nothing: each later write, made with no edit, is the write before it.
		CollectionAssert.AreEqual (written1.ToArray (), written2.ToArray (), "the second write");
		CollectionAssert.AreEqual (written2.ToArray (), written3.ToArray (), "the third write");
	}

	[TestMethod]
	public void MusicBrainzIds_SurviveRoundTrip ()
	{
		// Arrange
		var original = CreateMinimalAiff ();
		Assert.IsTrue (AiffFile.TryRead (original, out var file));

		var mbTrackId = "12345678-1234-1234-1234-123456789012";
		var mbReleaseId = "87654321-4321-4321-4321-210987654321";

		file!.Id3v2Tag = new Id3v2Tag {
			Title = "With MB IDs",
			MusicBrainzTrackId = mbTrackId,
			MusicBrainzReleaseId = mbReleaseId
		};

		// Act
		var written = file.Render ();
		Assert.IsTrue (AiffFile.TryRead (written, out var reloaded));

		// Assert
		Assert.AreEqual (mbTrackId, reloaded!.Tag!.MusicBrainzTrackId);
		Assert.AreEqual (mbReleaseId, reloaded.Tag.MusicBrainzReleaseId);
	}

	[TestMethod]
	public void ReplayGain_SurvivesRoundTrip ()
	{
		// Arrange
		var original = CreateMinimalAiff ();
		Assert.IsTrue (AiffFile.TryRead (original, out var file));

		file!.Id3v2Tag = new Id3v2Tag {
			Title = "With ReplayGain",
			ReplayGainTrackGain = "-6.50 dB",
			ReplayGainTrackPeak = "0.988547",
			ReplayGainAlbumGain = "-7.25 dB",
			ReplayGainAlbumPeak = "1.0"
		};

		// Act
		var written = file.Render ();
		Assert.IsTrue (AiffFile.TryRead (written, out var reloaded));

		// Assert
		Assert.AreEqual ("-6.50 dB", reloaded!.Tag!.ReplayGainTrackGain);
		Assert.AreEqual ("0.988547", reloaded.Tag.ReplayGainTrackPeak);
		Assert.AreEqual ("-7.25 dB", reloaded.Tag.ReplayGainAlbumGain);
		Assert.AreEqual ("1.0", reloaded.Tag.ReplayGainAlbumPeak);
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
