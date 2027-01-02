// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Id3.Id3v2.Frames;
using TagLibSharp2.Riff;
using TagLibSharp2.Tests.Core;

namespace TagLibSharp2.Tests.Riff;

/// <summary>
/// Tests that verify WAV data preservation through read-write-read cycles.
/// </summary>
[TestClass]
public class WavFileRoundTripTests
{
	[TestMethod]
	public void Save_Id3HoldingAnySingleMember_KeepsTheId3Chunk ()
	{
		// WAV writes its ID3 chunk only when Id3v2Tag.IsEmpty is false. A tag that holds just
		// a composer, a publisher, lyrics or a BPM is not empty and must survive a save.
		var failures = new List<string> ();
		foreach (var p in TagMemberSamples.Settable) {
			var id3 = new Id3v2Tag ();
			p.SetValue (id3, TagMemberSamples.Sample (p));
			var expected = TagMemberSamples.Describe (p, Id3v2Tag.Read (id3.Render ().Span).Tag);

			WavFile.TryRead (TestBuilders.Wav.CreateMinimal (), out var wav);
			wav!.Id3v2Tag = id3;
			WavFile.TryRead (wav.Render (), out var again);
			var actual = TagMemberSamples.Describe (p, again!.Id3v2Tag);
			if (actual != expected)
				failures.Add ($"{p.Name}: {actual}, expected {expected}");
		}

		Assert.AreEqual (0, failures.Count, string.Join ("\n", failures));
	}

	[TestMethod]
	public void MinimalFile_PreservesStructure ()
	{
		// Arrange
		var original = TestBuilders.Wav.CreateMinimal ();

		// Act
		WavFile.TryRead (original, out var file1);
		Assert.IsNotNull (file1, "First parse failed");
		file1.Id3v2Tag = new Id3v2Tag { Title = "Test Title", Artist = "Test Artist" };

		var written = file1.Render ();
		Assert.IsTrue (written.Length > 0, "Render produced empty output");

		WavFile.TryRead (written, out var file2);
		Assert.IsNotNull (file2, "Second parse failed");

		// Assert
		Assert.AreEqual ("Test Title", file2.Id3v2Tag?.Title);
		Assert.AreEqual ("Test Artist", file2.Id3v2Tag?.Artist);
	}

	[TestMethod]
	public void Id3v2Tag_AllMetadataFields_SurviveRoundTrip ()
	{
		// Arrange
		var original = TestBuilders.Wav.CreateMinimal ();
		WavFile.TryRead (original, out var file);
		Assert.IsNotNull (file);

		// Set all standard metadata fields via Id3v2Tag
		file.Id3v2Tag = new Id3v2Tag {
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
		WavFile.TryRead (written, out var reloaded);
		Assert.IsNotNull (reloaded?.Id3v2Tag);

		// Assert
		Assert.AreEqual ("Round Trip Title", reloaded.Id3v2Tag.Title);
		Assert.AreEqual ("Round Trip Artist", reloaded.Id3v2Tag.Artist);
		Assert.AreEqual ("Round Trip Album", reloaded.Id3v2Tag.Album);
		Assert.AreEqual ("2025", reloaded.Id3v2Tag.Year);
		Assert.AreEqual ("Rock", reloaded.Id3v2Tag.Genre);
		Assert.AreEqual (5u, reloaded.Id3v2Tag.Track);
		Assert.AreEqual (12u, reloaded.Id3v2Tag.TotalTracks);
		Assert.AreEqual (1u, reloaded.Id3v2Tag.DiscNumber);
		Assert.AreEqual (2u, reloaded.Id3v2Tag.TotalDiscs);
		Assert.AreEqual ("Composer Name", reloaded.Id3v2Tag.Composer);
		Assert.AreEqual ("This is a comment", reloaded.Id3v2Tag.Comment);
	}

	[TestMethod]
	public void InfoTag_SurvivesRoundTrip ()
	{
		// Arrange
		var original = TestBuilders.Wav.CreateMinimal ();
		WavFile.TryRead (original, out var file);
		Assert.IsNotNull (file);

		file.InfoTag = new RiffInfoTag {
			Title = "Info Title",
			Artist = "Info Artist",
			Album = "Info Album",
			Year = "2025",
			Genre = "Classical",
			Comment = "Info Comment"
		};

		// Act
		var written = file.Render ();
		WavFile.TryRead (written, out var reloaded);
		Assert.IsNotNull (reloaded?.InfoTag);

		// Assert
		Assert.AreEqual ("Info Title", reloaded.InfoTag.Title);
		Assert.AreEqual ("Info Artist", reloaded.InfoTag.Artist);
		Assert.AreEqual ("Info Album", reloaded.InfoTag.Album);
		Assert.AreEqual ("2025", reloaded.InfoTag.Year);
		Assert.AreEqual ("Classical", reloaded.InfoTag.Genre);
		Assert.AreEqual ("Info Comment", reloaded.InfoTag.Comment);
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

		var original = TestBuilders.Wav.CreateMinimal ();
		WavFile.TryRead (original, out var file);
		Assert.IsNotNull (file);

		// Add picture via Id3v2Tag
		file.Id3v2Tag = new Id3v2Tag { Title = "With Art" };
		var picture = new PictureFrame ("image/jpeg", PictureType.FrontCover, "Cover", new BinaryData (jpegData));
		file.Id3v2Tag.AddPicture (picture);

		// Act
		var written = file.Render ();
		WavFile.TryRead (written, out var reloaded);
		Assert.IsNotNull (reloaded?.Id3v2Tag);

		// Assert
		var pictures = reloaded.Id3v2Tag.PictureFrames;
		Assert.AreEqual (1, pictures.Count);
		CollectionAssert.AreEqual (jpegData, pictures[0].PictureData.ToArray ());
	}

	[TestMethod]
	public void AudioProperties_PreservedAfterMetadataChange ()
	{
		// Arrange
		var original = TestBuilders.Wav.CreateMinimal ();
		WavFile.TryRead (original, out var file);
		Assert.IsNotNull (file?.Properties);

		// Store original audio properties
		var originalSampleRate = file.Properties.SampleRate;
		var originalChannels = file.Properties.Channels;
		var originalBitDepth = file.Properties.BitsPerSample;

		// Modify metadata
		file.Id3v2Tag = new Id3v2Tag { Title = "Modified Title" };

		// Act
		var written = file.Render ();
		WavFile.TryRead (written, out var reloaded);
		Assert.IsNotNull (reloaded?.Properties);

		// Assert: Audio properties unchanged
		Assert.AreEqual (originalSampleRate, reloaded.Properties.SampleRate);
		Assert.AreEqual (originalChannels, reloaded.Properties.Channels);
		Assert.AreEqual (originalBitDepth, reloaded.Properties.BitsPerSample);
		Assert.AreEqual ("Modified Title", reloaded.Id3v2Tag?.Title);
	}

	[TestMethod]
	public void RenderOfARenderedFile_WithNoEdit_IsByteIdentical ()
	{
		// Arrange
		var original = TestBuilders.Wav.CreateMinimal ();

		// Act: Write multiple times
		WavFile.TryRead (original, out var file1);
		Assert.IsNotNull (file1);
		file1.Id3v2Tag = new Id3v2Tag { Title = "Title", Artist = "Artist" };
		var written1 = file1.Render ();

		WavFile.TryRead (written1, out var file2);
		Assert.IsNotNull (file2);
		var written2 = file2.Render ();

		WavFile.TryRead (written2, out var file3);
		Assert.IsNotNull (file3);
		var written3 = file3.Render ();

		// A file this library wrote, read and written again with no edit, is the same bytes.
		CollectionAssert.AreEqual (written1.ToArray (), written2.ToArray ());
		CollectionAssert.AreEqual (written2.ToArray (), written3.ToArray ());
	}

	[TestMethod]
	public void MultipleWrites_NoSignificantDataGrowth ()
	{
		// Arrange
		var original = TestBuilders.Wav.CreateMinimal ();

		// Act: Write multiple times
		WavFile.TryRead (original, out var file1);
		Assert.IsNotNull (file1);
		file1.Id3v2Tag = new Id3v2Tag { Title = "Title", Artist = "Artist" };
		var written1 = file1.Render ();
		var size1 = written1.Length;

		WavFile.TryRead (written1, out var file2);
		Assert.IsNotNull (file2);
		var written2 = file2.Render ();
		var size2 = written2.Length;

		WavFile.TryRead (written2, out var file3);
		Assert.IsNotNull (file3);
		var written3 = file3.Render ();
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
	public void BothTags_PreferenceMaintained ()
	{
		// Arrange: Set both InfoTag and Id3v2Tag
		var original = TestBuilders.Wav.CreateMinimal ();
		WavFile.TryRead (original, out var file);
		Assert.IsNotNull (file);

		file.InfoTag = new RiffInfoTag { Title = "Info Title" };
		file.Id3v2Tag = new Id3v2Tag { Title = "ID3 Title" };

		// Act
		var written = file.Render ();
		WavFile.TryRead (written, out var reloaded);
		Assert.IsNotNull (reloaded);

		// Assert: Id3v2 takes precedence, but both preserved
		Assert.AreEqual ("ID3 Title", reloaded.Title);
		Assert.AreEqual ("Info Title", reloaded.InfoTag?.Title);
		Assert.AreEqual ("ID3 Title", reloaded.Id3v2Tag?.Title);
	}

	[TestMethod]
	public void Id3TagWithOnlyAlbumArtist_IsWritten ()
	{
		WavFile.TryRead (TestBuilders.Wav.CreateMinimal (), out var file);
		file!.Id3v2Tag = new Id3v2Tag { AlbumArtist = "Various" };

		WavFile.TryRead (file.Render (), out var reloaded);

		Assert.AreEqual ("Various", reloaded?.Id3v2Tag?.AlbumArtist);
	}
}
