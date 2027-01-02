// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Ape;
using TagLibSharp2.Core;

namespace TagLibSharp2.Tests.Ape;

/// <summary>
/// Tests that verify Monkey's Audio (.ape) data preservation through read-write-read cycles.
/// </summary>
[TestClass]
public class MonkeysAudioFileRoundTripTests
{
	[TestMethod]
	public void MinimalFile_PreservesStructure ()
	{
		// Arrange
		var original = TestBuilders.MonkeysAudio.CreateWithMetadata (title: "Test Title", artist: "Test Artist");

		// Act
		var result1 = MonkeysAudioFile.Read (original);
		Assert.IsTrue (result1.IsSuccess, $"First parse failed: {result1.Error}");
		var file1 = result1.File!;

		var written = file1.Render (original);
		Assert.IsTrue (written.Length > 0, "Render produced empty output");

		var result2 = MonkeysAudioFile.Read (written);
		Assert.IsTrue (result2.IsSuccess, $"Second parse failed: {result2.Error}");
		var file2 = result2.File!;

		// Assert
		Assert.AreEqual ("Test Title", file2.ApeTag?.Title);
		Assert.AreEqual ("Test Artist", file2.ApeTag?.Artist);
	}

	[TestMethod]
	public void AllMetadataFields_SurviveRoundTrip ()
	{
		// Arrange
		var original = TestBuilders.MonkeysAudio.CreateWithMetadata (title: "Original");

		var result = MonkeysAudioFile.Read (original);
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
		var result2 = MonkeysAudioFile.Read (written);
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

		var original = TestBuilders.MonkeysAudio.CreateWithMetadata (title: "With Art");
		var result = MonkeysAudioFile.Read (original);
		Assert.IsTrue (result.IsSuccess, $"Parse failed: {result.Error}");
		var file = result.File!;

		var picture = new ApePicture ("cover.jpg", PictureType.FrontCover, new BinaryData (jpegData));
		file.EnsureApeTag ().Pictures = [picture];

		// Act
		var written = file.Render (original);
		var result2 = MonkeysAudioFile.Read (written);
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
		var original = TestBuilders.MonkeysAudio.CreateWithMetadata (title: "With MB IDs");
		var result = MonkeysAudioFile.Read (original);
		Assert.IsTrue (result.IsSuccess);
		var file = result.File!;
		var tag = file.EnsureApeTag ();

		var mbTrackId = "12345678-1234-1234-1234-123456789012";
		var mbReleaseId = "87654321-4321-4321-4321-210987654321";

		tag.MusicBrainzTrackId = mbTrackId;
		tag.MusicBrainzReleaseId = mbReleaseId;

		// Act
		var written = file.Render (original);
		var result2 = MonkeysAudioFile.Read (written);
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
		var original = TestBuilders.MonkeysAudio.CreateWithMetadata (title: "With ReplayGain");
		var result = MonkeysAudioFile.Read (original);
		Assert.IsTrue (result.IsSuccess);
		var file = result.File!;
		var tag = file.EnsureApeTag ();

		tag.ReplayGainTrackGain = "-6.50 dB";
		tag.ReplayGainTrackPeak = "0.988547";
		tag.ReplayGainAlbumGain = "-7.25 dB";
		tag.ReplayGainAlbumPeak = "1.0";

		// Act
		var written = file.Render (original);
		var result2 = MonkeysAudioFile.Read (written);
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
		var original = TestBuilders.MonkeysAudio.CreateWithMetadata (title: "Original");
		var result = MonkeysAudioFile.Read (original);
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
		var result2 = MonkeysAudioFile.Read (written);
		Assert.IsTrue (result2.IsSuccess);
		var file2 = result2.File!;

		// Assert: Audio properties unchanged
		Assert.AreEqual (originalSampleRate, file2.Properties!.SampleRate);
		Assert.AreEqual (originalChannels, file2.Properties.Channels);
		Assert.AreEqual (originalBitsPerSample, file2.Properties.BitsPerSample);
		Assert.AreEqual ("Modified Title", file2.ApeTag?.Title);
	}

	[TestMethod]
	public void MultipleWrites_NoSignificantDataGrowth ()
	{
		// Arrange
		var original = TestBuilders.MonkeysAudio.CreateWithMetadata (title: "Title", artist: "Artist");

		// Act: Write multiple times
		var result1 = MonkeysAudioFile.Read (original);
		Assert.IsTrue (result1.IsSuccess);
		var file1 = result1.File!;
		var written1 = file1.Render (original);
		var size1 = written1.Length;

		var result2 = MonkeysAudioFile.Read (written1);
		Assert.IsTrue (result2.IsSuccess);
		var file2 = result2.File!;
		var written2 = file2.Render (written1);
		var size2 = written2.Length;

		var result3 = MonkeysAudioFile.Read (written2);
		Assert.IsTrue (result3.IsSuccess);
		var file3 = result3.File!;
		var written3 = file3.Render (written2);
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

	/// <summary>
	/// A saved tag holds each value in UTF-8 (Ape Tags Flags: a text item is "text information coded in UTF-8"), in
	/// three scripts: the Japanese title in three bytes a character, the Cyrillic artist and the Arabic album in two
	/// (The Unicode Standard, section 3.9, table 3-6). The file's own tag has a header and a Title item, so the saved
	/// tag has a header, the title in its place and the new items after it. ExifTool 13.71 reads the saved file as
	/// Title 日本語タイトル, Artist Артист, Album مقطوعة موسيقية and Comment Unicode test.
	/// </summary>
	[TestMethod]
	public void Unicode_AllScripts ()
	{
		// Arrange
		var audio = TestBuilders.MonkeysAudio.CreateMinimal ();
		var original = TestBuilders.MonkeysAudio.CreateWithMetadata (title: "Original");
		var result = MonkeysAudioFile.Read (original);
		Assert.IsTrue (result.IsSuccess);
		var file = result.File!;
		var tag = file.EnsureApeTag ();

		// Set metadata with various Unicode characters
		tag.Title = "日本語タイトル";
		tag.Artist = "Артист";
		tag.Album = "مقطوعة موسيقية";
		tag.Comment = "Unicode test";

		// Act
		var written = file.Render (original);
		var result2 = MonkeysAudioFile.Read (written);
		Assert.IsTrue (result2.IsSuccess);
		var reloaded = result2.File!.ApeTag!;

		// Assert
		Assert.AreEqual ("日本語タイトル", reloaded.Title);
		Assert.AreEqual ("Артист", reloaded.Artist);
		Assert.AreEqual ("مقطوعة موسيقية", reloaded.Album);
		Assert.AreEqual ("Unicode test", reloaded.Comment);

		byte[] title = [0xE6, 0x97, 0xA5, 0xE6, 0x9C, 0xAC, 0xE8, 0xAA, 0x9E, 0xE3, 0x82, 0xBF, 0xE3, 0x82, 0xA4, 0xE3, 0x83, 0x88, 0xE3, 0x83, 0xAB];
		byte[] artist = [0xD0, 0x90, 0xD1, 0x80, 0xD1, 0x82, 0xD0, 0xB8, 0xD1, 0x81, 0xD1, 0x82];
		byte[] album = [
			0xD9, 0x85, 0xD9, 0x82, 0xD8, 0xB7, 0xD9, 0x88, 0xD8, 0xB9, 0xD8, 0xA9, 0x20,
			0xD9, 0x85, 0xD9, 0x88, 0xD8, 0xB3, 0xD9, 0x8A, 0xD9, 0x82, 0xD9, 0x8A, 0xD8, 0xA9];
		CollectionAssert.AreEqual (audio, written[..audio.Length], "the audio");
		CollectionAssert.AreEqual (
			TestBuilders.Ape.CreateItemTag (true, [("Title", 0, title), ("Artist", 0, artist), ("Album", 0, album), ("Comment", 0, "Unicode test"u8.ToArray ())]),
			written[audio.Length..],
			"the tag written");
	}

	/// <summary>
	/// A title, an artist and a front cover saved onto a file with no tag are the tag another reader finds at its end:
	/// the audio as it was, then a header, a Title item, an Artist item, a binary "Cover Art (Front)" item (the file
	/// name, a zero byte, the image) and a footer (APE Tags Header and APE Tag Item,
	/// https://wiki.hydrogenaud.io/index.php?title=APE_Tag_Item). ExifTool 13.71 reads the saved file as Title Saved
	/// Title, Artist Saved Artist and CoverArtFrontDesc cover.jpg with 4 bytes of binary data; ffprobe 9.1 reads the
	/// format tags Title=Saved Title and Artist=Saved Artist and an attached picture stream tagged
	/// "Cover Art (Front)=cover.jpg". The audio has a seek table entry for its one frame, which ffprobe asks for.
	/// </summary>
	[TestMethod]
	public void SavedTag_IsTheTagOutsideReadersRead ()
	{
		var audio = TestBuilders.MonkeysAudio.CreateNewFormat (
			version: 3990, totalFrames: 1, finalFrameBlocks: 44100, seekTableBytes: 4, frameDataBytes: 3996);
		byte[] image = [0xFF, 0xD8, 0xFF, 0xD9];
		var read = MonkeysAudioFile.Read (audio);
		Assert.IsTrue (read.IsSuccess, read.Error);
		var tag = read.File!.EnsureApeTag ();
		tag.Title = "Saved Title";
		tag.Artist = "Saved Artist";
		tag.Pictures = [new ApePicture ("cover.jpg", PictureType.FrontCover, new BinaryData (image))];

		var saved = read.File.Render (audio);

		CollectionAssert.AreEqual (audio, saved[..audio.Length], "the audio");
		CollectionAssert.AreEqual (
			TestBuilders.Ape.CreateItemTag (true, [
				("Title", 0, "Saved Title"u8.ToArray ()),
				("Artist", 0, "Saved Artist"u8.ToArray ()),
				("Cover Art (Front)", 2, [.. "cover.jpg"u8, 0, .. image])]),
			saved[audio.Length..],
			"the tag written");
	}
}
