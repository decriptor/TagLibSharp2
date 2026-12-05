// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Ogg;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.Xiph;

namespace TagLibSharp2.Tests.Ogg;

/// <summary>
/// Tests for Ogg Vorbis write operations.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class OggVorbisFileWriteTests
{
	/// <summary>
	/// Creates a minimal valid Ogg Vorbis file for testing.
	/// </summary>
	static byte[] CreateMinimalOggVorbis (string title = "Test", string artist = "Artist")
	{
		// This creates a minimal Ogg Vorbis stream with:
		// - Page 1: Identification header (required for parsing)
		// - Page 2: Comment header with given metadata
		// - Page 3: Setup header (minimal, just enough to be valid)
		// - No audio pages (not needed for metadata tests)

		var pages = new List<byte[]> ();

		// Page 1: Identification header: 44100 Hz stereo, no bitrates, block sizes 8 and 8 (256 and 256 samples)
		var identPacket = TestBuilders.Ogg.CreateIdentificationPacket (44100, 2, 0, blockSizes: 0x88);
		pages.Add (TestBuilders.Ogg.CreatePage (identPacket, 0, OggPageFlags.BeginOfStream, serialNumber: 0));

		// Page 2: Comment header + Setup header (minimal)
		var comment = new VorbisComment ("TagLibSharp2");
		comment.Title = title;
		comment.Artist = artist;
		var commentPacket = TestBuilders.Ogg.CreateCommentPacket (comment);

		// Just the type, "vorbis" and one byte of placeholder data
		var setupPacket = TestBuilders.Ogg.CreateSetupPacket (placeholderLength: 1);

		// Comment and setup on one page with proper segment boundaries
		pages.Add (TestBuilders.Ogg.CreatePageOfPackets ([commentPacket, setupPacket], 1, OggPageFlags.None));

		// Combine all pages
		var totalSize = pages.Sum (p => p.Length);
		var result = new byte[totalSize];
		var offset = 0;
		foreach (var page in pages) {
			page.CopyTo (result, offset);
			offset += page.Length;
		}

		return result;
	}

	static byte[] CombinePackets (byte[] packet1, byte[] packet2)
	{
		var result = new byte[packet1.Length + packet2.Length];
		packet1.CopyTo (result, 0);
		packet2.CopyTo (result, packet1.Length);
		return result;
	}

	[TestMethod]
	public void CreateMinimalOggVorbis_CanBeRead ()
	{
		var data = CreateMinimalOggVorbis ("Test Song", "Test Artist");

		var result = OggVorbisFile.Read (data);

		Assert.IsTrue (result.IsSuccess, $"Failed to read: {result.Error}");
		Assert.IsNotNull (result.File!.VorbisComment);
		Assert.AreEqual ("Test Song", result.File.VorbisComment.Title);
		Assert.AreEqual ("Test Artist", result.File.VorbisComment.Artist);
	}



	[TestMethod]
	public void Render_ModifyTitle_PreservesChange ()
	{
		var originalData = CreateMinimalOggVorbis ("Original Title", "Original Artist");
		var result = OggVorbisFile.Read (originalData);
		Assert.IsTrue (result.IsSuccess);

		result.File!.Title = "Modified Title";

		var rendered = result.File.Render (originalData);
		Assert.IsFalse (rendered.IsEmpty);

		var reRead = OggVorbisFile.Read (rendered.Span);
		Assert.IsTrue (reRead.IsSuccess, $"Failed to re-read: {reRead.Error}");
		Assert.AreEqual ("Modified Title", reRead.File!.Title);
		Assert.AreEqual ("Original Artist", reRead.File.Artist);
	}

	[TestMethod]
	public void Render_AddReplayGain_PreservesChange ()
	{
		var originalData = CreateMinimalOggVorbis ();
		var result = OggVorbisFile.Read (originalData);
		Assert.IsTrue (result.IsSuccess);

		result.File!.VorbisComment!.ReplayGainTrackGain = "-6.50 dB";
		result.File.VorbisComment.ReplayGainTrackPeak = "0.988547";

		var rendered = result.File.Render (originalData);
		var reRead = OggVorbisFile.Read (rendered.Span);

		Assert.IsTrue (reRead.IsSuccess);
		Assert.AreEqual ("-6.50 dB", reRead.File!.VorbisComment!.ReplayGainTrackGain);
		Assert.AreEqual ("0.988547", reRead.File.VorbisComment.ReplayGainTrackPeak);
	}

	[TestMethod]
	public void Render_AddMusicBrainz_PreservesChange ()
	{
		var originalData = CreateMinimalOggVorbis ();
		var result = OggVorbisFile.Read (originalData);
		Assert.IsTrue (result.IsSuccess);

		result.File!.VorbisComment!.MusicBrainzTrackId = "f4e7c9d8-1234-5678-9abc-def012345678";

		var rendered = result.File.Render (originalData);
		var reRead = OggVorbisFile.Read (rendered.Span);

		Assert.IsTrue (reRead.IsSuccess);
		Assert.AreEqual ("f4e7c9d8-1234-5678-9abc-def012345678", reRead.File!.VorbisComment!.MusicBrainzTrackId);
	}

	[TestMethod]
	public void Render_ClearsMetadata_WorksCorrectly ()
	{
		var originalData = CreateMinimalOggVorbis ("Original", "Artist");
		var result = OggVorbisFile.Read (originalData);
		Assert.IsTrue (result.IsSuccess);

		result.File!.Title = null;
		result.File.Artist = null;

		var rendered = result.File.Render (originalData);
		var reRead = OggVorbisFile.Read (rendered.Span);

		Assert.IsTrue (reRead.IsSuccess);
		Assert.IsNull (reRead.File!.Title);
		Assert.IsNull (reRead.File.Artist);
	}

	[TestMethod]
	public async Task SaveToFileAsync_NoSourcePath_ReturnsFailure ()
	{
		var data = CreateMinimalOggVorbis ();
		var result = OggVorbisFile.Read (data);
		Assert.IsTrue (result.IsSuccess);

		var saveResult = await result.File!.SaveToFileAsync ();

		Assert.IsFalse (saveResult.IsSuccess);
		Assert.IsTrue (saveResult.Error!.Contains ("No source path"));
	}

	[TestMethod]
	public async Task SaveToFileAsync_WithSourcePath_SavesBack ()
	{
		var originalData = CreateMinimalOggVorbis ("Original", "Artist");
		var tempPath = Path.Combine (Path.GetTempPath (), $"test_{Guid.NewGuid ()}.ogg");

		try {
			File.WriteAllBytes (tempPath, originalData);
			var result = await OggVorbisFile.ReadFromFileAsync (tempPath);
			Assert.IsTrue (result.IsSuccess);

			result.File!.Title = "Modified";
			var saveResult = await result.File.SaveToFileAsync ();

			Assert.IsTrue (saveResult.IsSuccess, $"Save failed: {saveResult.Error}");

			var reRead = await OggVorbisFile.ReadFromFileAsync (tempPath);
			Assert.IsTrue (reRead.IsSuccess);
			Assert.AreEqual ("Modified", reRead.File!.Title);
		} finally {
			if (File.Exists (tempPath))
				File.Delete (tempPath);
		}
	}

	[TestMethod]
	public async Task SaveToFileAsync_ToNewPath_SavesCorrectly ()
	{
		var originalData = CreateMinimalOggVorbis ("Original", "Artist");
		var sourcePath = Path.Combine (Path.GetTempPath (), $"source_{Guid.NewGuid ()}.ogg");
		var newPath = Path.Combine (Path.GetTempPath (), $"dest_{Guid.NewGuid ()}.ogg");

		try {
			File.WriteAllBytes (sourcePath, originalData);
			var result = await OggVorbisFile.ReadFromFileAsync (sourcePath);
			Assert.IsTrue (result.IsSuccess);

			result.File!.Title = "Modified";
			var saveResult = await result.File.SaveToFileAsync (newPath);

			Assert.IsTrue (saveResult.IsSuccess, $"Save failed: {saveResult.Error}");
			Assert.IsTrue (File.Exists (newPath));

			var reRead = await OggVorbisFile.ReadFromFileAsync (newPath);
			Assert.IsTrue (reRead.IsSuccess);
			Assert.AreEqual ("Modified", reRead.File!.Title);
		} finally {
			if (File.Exists (sourcePath))
				File.Delete (sourcePath);
			if (File.Exists (newPath))
				File.Delete (newPath);
		}
	}

	// ==========================================================================
	// Cancellation Token Tests
	// ==========================================================================

	[TestMethod]
	public async Task ReadFromFileAsync_Cancellation_ReturnsFailure ()
	{
		var data = CreateMinimalOggVorbis ("Test", "Artist");
		var mockFs = new MockFileSystem ();
		mockFs.AddFile ("/test.ogg", data);
		var cts = new CancellationTokenSource ();
		cts.Cancel ();

		var result = await OggVorbisFile.ReadFromFileAsync ("/test.ogg", mockFs, cancellationToken: cts.Token);

		Assert.IsFalse (result.IsSuccess);
		Assert.IsNotNull (result.Error);
		StringAssert.Contains (result.Error, "cancel", StringComparison.OrdinalIgnoreCase);
	}

	[TestMethod]
	public async Task SaveToFileAsync_Cancellation_ReturnsFailure ()
	{
		var originalData = CreateMinimalOggVorbis ("Test", "Artist");
		var result = OggVorbisFile.Read (originalData);
		var mockFs = new MockFileSystem ();
		var cts = new CancellationTokenSource ();
		cts.Cancel ();

		var saveResult = await result.File!.SaveToFileAsync ("/test.ogg", originalData, mockFs, cts.Token);

		Assert.IsFalse (saveResult.IsSuccess);
		Assert.IsNotNull (saveResult.Error);
		StringAssert.Contains (saveResult.Error, "cancel", StringComparison.OrdinalIgnoreCase);
	}

	// ==========================================================================
	// Picture Round-Trip Tests (METADATA_BLOCK_PICTURE)
	// ==========================================================================

	[TestMethod]
	public void Render_AddPicture_PreservesAsMETADATA_BLOCK_PICTURE ()
	{
		// Arrange: Create minimal JPEG header
		var jpegData = new byte[] {
			0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10,
			0x4A, 0x46, 0x49, 0x46, 0x00, 0x01,
			0x01, 0x00, 0x00, 0x01, 0x00, 0x01,
			0x00, 0x00, 0xFF, 0xD9
		};

		var originalData = CreateMinimalOggVorbis ("Test", "Artist");
		var result = OggVorbisFile.Read (originalData);
		Assert.IsTrue (result.IsSuccess);

		// Add picture
		var picture = new FlacPicture ("image/jpeg", PictureType.FrontCover, "Cover Art",
			new BinaryData (jpegData), 100, 100, 24, 0);
		result.File!.VorbisComment!.AddPicture (picture);

		// Act
		var rendered = result.File.Render (originalData);
		var reRead = OggVorbisFile.Read (rendered.Span);

		// Assert
		Assert.IsTrue (reRead.IsSuccess, $"Failed to re-read: {reRead.Error}");
		Assert.IsNotNull (reRead.File!.VorbisComment);
		Assert.HasCount (1, reRead.File.VorbisComment.Pictures);
		Assert.AreEqual (PictureType.FrontCover, reRead.File.VorbisComment.Pictures[0].PictureType);
		Assert.AreEqual ("image/jpeg", reRead.File.VorbisComment.Pictures[0].MimeType);
		CollectionAssert.AreEqual (jpegData, reRead.File.VorbisComment.Pictures[0].PictureData.ToArray ());
	}

	[TestMethod]
	public void Render_MultiplePictures_AllPreserved ()
	{
		// Arrange
		var jpegData = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46 };
		var pngData = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

		var originalData = CreateMinimalOggVorbis ();
		var result = OggVorbisFile.Read (originalData);
		Assert.IsTrue (result.IsSuccess);

		// Add multiple pictures
		result.File!.VorbisComment!.AddPicture (
			new FlacPicture ("image/jpeg", PictureType.FrontCover, "Front", new BinaryData (jpegData), 0, 0, 0, 0));
		result.File.VorbisComment.AddPicture (
			new FlacPicture ("image/png", PictureType.BackCover, "Back", new BinaryData (pngData), 0, 0, 0, 0));

		// Act
		var rendered = result.File.Render (originalData);
		var reRead = OggVorbisFile.Read (rendered.Span);

		// Assert
		Assert.IsTrue (reRead.IsSuccess);
		Assert.HasCount (2, reRead.File!.VorbisComment!.Pictures);
		Assert.AreEqual (PictureType.FrontCover, reRead.File.VorbisComment.Pictures[0].PictureType);
		Assert.AreEqual (PictureType.BackCover, reRead.File.VorbisComment.Pictures[1].PictureType);
	}

	[TestMethod]
	public void Render_RemovePicture_Removes ()
	{
		// Arrange
		var jpegData = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46 };

		var originalData = CreateMinimalOggVorbis ();
		var result = OggVorbisFile.Read (originalData);
		Assert.IsTrue (result.IsSuccess);

		// Add and save with picture
		result.File!.VorbisComment!.AddPicture (
			new FlacPicture ("image/jpeg", PictureType.FrontCover, "", new BinaryData (jpegData), 0, 0, 0, 0));
		var withPicture = result.File.Render (originalData);
		var reRead = OggVorbisFile.Read (withPicture.Span);
		Assert.HasCount (1, reRead.File!.VorbisComment!.Pictures);

		// Remove and save
		reRead.File.VorbisComment.RemoveAllPictures ();
		var withoutPicture = reRead.File.Render (withPicture.Span);
		var finalRead = OggVorbisFile.Read (withoutPicture.Span);

		// Assert
		Assert.IsTrue (finalRead.IsSuccess);
		Assert.IsEmpty (finalRead.File!.VorbisComment!.Pictures);
	}

}
