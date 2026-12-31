// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Ape;
using TagLibSharp2.Core;
using TagLibSharp2.WavPack;

namespace TagLibSharp2.Tests.WavPack;

/// <summary>
/// Tests that verify WavPack data preservation through read-write-read cycles.
/// </summary>
[TestClass]
public class WavPackFileRoundTripTests
{
	[TestMethod]
	public void AllMetadataFields_SurviveRoundTrip ()
	{
		// Arrange
		var original = TestBuilders.WavPack.CreateWithMetadata (title: "Original");

		var result = WavPackFile.Read (original);
		Assert.IsTrue (result.IsSuccess, $"Parse failed: {result.Error}");
		var file = result.File!;
		var tag = file.EnsureApeTag ();

		// Set all standard metadata fields
		tag.Title = "Round Trip Title";
		tag.Artist = "Round Trip Artist";
		tag.Album = "Round Trip Album";
		tag.Year = "2025";
		tag.Genre = "Rock";
		tag.Track = 5;
		tag.DiscNumber = 1;
		tag.Composer = "Composer Name";
		tag.Comment = "This is a comment";

		// Act
		var written = file.Render (original);
		var result2 = WavPackFile.Read (written);
		Assert.IsTrue (result2.IsSuccess, $"Second parse failed: {result2.Error}");
		var reloaded = result2.File!.ApeTag!;

		// Assert
		Assert.AreEqual ("Round Trip Title", reloaded.Title);
		Assert.AreEqual ("Round Trip Artist", reloaded.Artist);
		Assert.AreEqual ("Round Trip Album", reloaded.Album);
		Assert.AreEqual ("2025", reloaded.Year);
		Assert.AreEqual ("Rock", reloaded.Genre);
		Assert.AreEqual (5u, reloaded.Track);
		Assert.AreEqual (1u, reloaded.DiscNumber);
		Assert.AreEqual ("Composer Name", reloaded.Composer);
		Assert.AreEqual ("This is a comment", reloaded.Comment);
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

		var original = TestBuilders.WavPack.CreateWithMetadata (title: "With Art");
		var result = WavPackFile.Read (original);
		Assert.IsTrue (result.IsSuccess, $"Parse failed: {result.Error}");
		var file = result.File!;

		var picture = new ApePicture ("cover.jpg", PictureType.FrontCover, new BinaryData (jpegData));
		file.EnsureApeTag ().Pictures = [picture];

		// Act
		var written = file.Render (original);
		var result2 = WavPackFile.Read (written);
		Assert.IsTrue (result2.IsSuccess, $"Second parse failed: {result2.Error}");
		var file2 = result2.File!;

		// Assert
		var pictures = file2.ApeTag?.Pictures;
		Assert.IsNotNull (pictures);
		Assert.AreEqual (1, pictures.Length);
		CollectionAssert.AreEqual (jpegData, pictures[0].PictureData.ToArray ());
	}

	[TestMethod]
	public void MusicBrainzIds_SurviveRoundTrip ()
	{
		// Arrange
		var original = TestBuilders.WavPack.CreateWithMetadata (title: "With MB IDs");
		var result = WavPackFile.Read (original);
		Assert.IsTrue (result.IsSuccess);
		var file = result.File!;
		var tag = file.EnsureApeTag ();

		var mbTrackId = "12345678-1234-1234-1234-123456789012";
		var mbReleaseId = "87654321-4321-4321-4321-210987654321";

		tag.MusicBrainzTrackId = mbTrackId;
		tag.MusicBrainzReleaseId = mbReleaseId;

		// Act
		var written = file.Render (original);
		var result2 = WavPackFile.Read (written);
		Assert.IsTrue (result2.IsSuccess);
		var reloaded = result2.File!.ApeTag!;

		// Assert
		Assert.AreEqual (mbTrackId, reloaded.MusicBrainzTrackId);
		Assert.AreEqual (mbReleaseId, reloaded.MusicBrainzReleaseId);
	}

	[TestMethod]
	public void ReplayGain_SurvivesRoundTrip ()
	{
		// Arrange
		var original = TestBuilders.WavPack.CreateWithMetadata (title: "With ReplayGain");
		var result = WavPackFile.Read (original);
		Assert.IsTrue (result.IsSuccess);
		var file = result.File!;
		var tag = file.EnsureApeTag ();

		tag.ReplayGainTrackGain = "-6.50 dB";
		tag.ReplayGainTrackPeak = "0.988547";
		tag.ReplayGainAlbumGain = "-7.25 dB";
		tag.ReplayGainAlbumPeak = "1.0";

		// Act
		var written = file.Render (original);
		var result2 = WavPackFile.Read (written);
		Assert.IsTrue (result2.IsSuccess);
		var reloaded = result2.File!.ApeTag!;

		// Assert
		Assert.AreEqual ("-6.50 dB", reloaded.ReplayGainTrackGain);
		Assert.AreEqual ("0.988547", reloaded.ReplayGainTrackPeak);
		Assert.AreEqual ("-7.25 dB", reloaded.ReplayGainAlbumGain);
		Assert.AreEqual ("1.0", reloaded.ReplayGainAlbumPeak);
	}

	[TestMethod]
	public void AudioProperties_PreservedAfterMetadataChange ()
	{
		// Arrange
		var original = TestBuilders.WavPack.CreateWithMetadata (title: "Original");
		var result = WavPackFile.Read (original);
		Assert.IsTrue (result.IsSuccess);
		var file = result.File!;
		Assert.IsNotNull (file.Properties, "Initial Properties should not be null");

		// Store original audio properties
		var originalSampleRate = file.Properties.SampleRate;
		var originalChannels = file.Properties.Channels;
		var originalBitsPerSample = file.Properties.BitsPerSample;

		// Modify metadata
		file.EnsureApeTag ().Title = "Modified Title";

		// Act
		var written = file.Render (original);
		var result2 = WavPackFile.Read (written);
		Assert.IsTrue (result2.IsSuccess);
		var file2 = result2.File!;

		// Assert: Audio properties unchanged
		Assert.AreEqual (originalSampleRate, file2.Properties!.SampleRate);
		Assert.AreEqual (originalChannels, file2.Properties.Channels);
		Assert.AreEqual (originalBitsPerSample, file2.Properties.BitsPerSample);
		Assert.AreEqual ("Modified Title", file2.ApeTag?.Title);
	}

}
