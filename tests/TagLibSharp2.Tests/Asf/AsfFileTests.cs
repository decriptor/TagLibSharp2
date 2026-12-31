// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Asf;
using TagLibSharp2.Tests.Core;

namespace TagLibSharp2.Tests.Asf;

[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Asf")]
public class AsfFileTests
{
	// ═══════════════════════════════════════════════════════════════
	// Format Detection Tests
	// ═══════════════════════════════════════════════════════════════

	[TestMethod]
	public void Read_ValidAsfMagic_ReturnsSuccess ()
	{
		var data = AsfTestBuilder.CreateMinimalWma ();

		var result = AsfFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
	}

	[TestMethod]
	public void Read_InvalidMagic_ReturnsFailure ()
	{
		var data = new byte[100];
		data[0] = 0xFF; // Not ASF header GUID

		var result = AsfFile.Read (data);

		Assert.IsFalse (result.IsSuccess);
		Assert.IsNotNull (result.Error);
	}

	[TestMethod]
	public void Read_EmptyInput_ReturnsFailure ()
	{
		var result = AsfFile.Read ([]);

		Assert.IsFalse (result.IsSuccess);
	}

	[TestMethod]
	public void Read_TruncatedHeader_ReturnsFailure ()
	{
		// Only 20 bytes - not enough for header (needs 30 min)
		var data = new byte[20];
		var headerGuid = AsfGuids.HeaderObject.Render ().ToArray ();
		Array.Copy (headerGuid, data, 16);

		var result = AsfFile.Read (data);

		Assert.IsFalse (result.IsSuccess);
	}

	// ═══════════════════════════════════════════════════════════════
	// Parsing Tests
	// ═══════════════════════════════════════════════════════════════

	[TestMethod]
	public void Parse_ExtractsTitle ()
	{
		var data = AsfTestBuilder.CreateMinimalWma (title: "Test Song");

		var result = AsfFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual ("Test Song", result.File!.Tag.Title);
	}

	[TestMethod]
	public void Parse_ExtractsArtist ()
	{
		var data = AsfTestBuilder.CreateMinimalWma (artist: "Test Artist");

		var result = AsfFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual ("Test Artist", result.File!.Tag.Artist);
	}

	[TestMethod]
	public void Parse_ExtractsDuration ()
	{
		var data = AsfTestBuilder.CreateMinimalWma (durationMs: 180000); // 3 minutes

		var result = AsfFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		// Play Duration 1,800,000,000 units of 100 ns, no preroll (ASF specification §3.2): exactly 180 s.
		Assert.AreEqual (TimeSpan.FromSeconds (180), result.File!.Properties.Duration);
	}

	[TestMethod]
	public void Parse_Duration_IsThePlayDurationLessThePreroll ()
	{
		// ASF specification §3.2: Play Duration is in 100-nanosecond units and includes the Preroll, which is in
		// milliseconds. 1,837,500,000 units are 183.75 s; less a preroll of 3,750 ms that is exactly 180 s. The Send
		// Duration that follows it is a different number, 1,790,000,000 units (179 s), so it is not the one read.
		var properties = AsfTestBuilder.CreateFilePropertiesObject (1_837_500_000UL, 1_790_000_000UL, 3750, 128000, 0);
		// The object is its GUID and size (24 bytes), then File ID (16), File Size, Creation Date and Data Packets
		// Count (8 each): Play Duration is at 64, Send Duration at 72 and Preroll at 80, 64 bits little-endian each.
		Assert.AreEqual ("6066866D00000000", Convert.ToHexString (properties, 64, 8), "Play Duration, 1,837,500,000");
		Assert.AreEqual ("803BB16A00000000", Convert.ToHexString (properties, 72, 8), "Send Duration, 1,790,000,000");
		Assert.AreEqual ("A60E000000000000", Convert.ToHexString (properties, 80, 8), "Preroll, 3,750");
		var data = AsfTestBuilder.WithFileSize ([
			.. AsfTestBuilder.CreateHeaderObject (properties, AsfTestBuilder.CreateAudioStreamPropertiesObject ()),
			.. AsfTestBuilder.CreateDataObject (0)]);

		var result = AsfFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (TimeSpan.FromSeconds (180), result.File!.Properties.Duration);
	}

	[TestMethod]
	public void Parse_ExtractsBitrate ()
	{
		var data = AsfTestBuilder.CreateMinimalWma (bitrate: 320000);

		var result = AsfFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (320, result.File!.Properties.Bitrate);
	}

	[TestMethod]
	public void Parse_ExtractsSampleRate ()
	{
		var data = AsfTestBuilder.CreateMinimalWma (sampleRate: 48000);

		var result = AsfFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (48000, result.File!.Properties.SampleRate);
	}

	[TestMethod]
	public void Parse_ExtractsChannels ()
	{
		var data = AsfTestBuilder.CreateMinimalWma (channels: 2);

		var result = AsfFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (2, result.File!.Properties.Channels);
	}

	[TestMethod]
	public void Parse_ExtractsBitsPerSample ()
	{
		var data = AsfTestBuilder.CreateMinimalWma (bitsPerSample: 16);

		var result = AsfFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (16, result.File!.Properties.BitsPerSample);
	}

	// ═══════════════════════════════════════════════════════════════
	// Tag Access Tests
	// ═══════════════════════════════════════════════════════════════

	[TestMethod]
	public void Tag_Get_ReturnsAsfTag ()
	{
		var data = AsfTestBuilder.CreateMinimalWma ();

		var result = AsfFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.IsNotNull (result.File!.Tag);
		Assert.IsInstanceOfType<AsfTag> (result.File!.Tag);
	}

	[TestMethod]
	public void Title_Get_DelegatesToTag ()
	{
		var data = AsfTestBuilder.CreateMinimalWma (title: "Convenience Test");

		var result = AsfFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual ("Convenience Test", result.File!.Title);
	}

	// ═══════════════════════════════════════════════════════════════
	// Unicode Tests
	// ═══════════════════════════════════════════════════════════════

	[TestMethod]
	public void Parse_UnicodeTitle_Preserved ()
	{
		var data = AsfTestBuilder.CreateMinimalWma (title: "日本語タイトル");

		var result = AsfFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual ("日本語タイトル", result.File!.Tag.Title);
	}

	[TestMethod]
	public void Parse_UnicodeArtist_Preserved ()
	{
		var data = AsfTestBuilder.CreateMinimalWma (artist: "Café Français");

		var result = AsfFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual ("Café Français", result.File!.Tag.Artist);
	}

	// ═══════════════════════════════════════════════════════════════
	// File I/O Tests
	// ═══════════════════════════════════════════════════════════════

	[TestMethod]
	public void ReadFromFile_ValidFile_ReturnsSuccess ()
	{
		var data = AsfTestBuilder.CreateMinimalWma (title: "File Test");
		var mockFs = new MockFileSystem ();
		mockFs.AddFile ("/test.wma", data);

		var result = AsfFile.ReadFromFile ("/test.wma", mockFs);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual ("File Test", result.File!.Title);
	}

	[TestMethod]
	public void ReadFromFile_SetsSourcePath ()
	{
		var data = AsfTestBuilder.CreateMinimalWma ();
		var mockFs = new MockFileSystem ();
		mockFs.AddFile ("/music/song.wma", data);

		var result = AsfFile.ReadFromFile ("/music/song.wma", mockFs);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual ("/music/song.wma", result.File!.SourcePath);
	}

	[TestMethod]
	public void ReadFromFile_FileNotFound_ReturnsFailure ()
	{
		var mockFs = new MockFileSystem ();

		var result = AsfFile.ReadFromFile ("/nonexistent.wma", mockFs);

		Assert.IsFalse (result.IsSuccess);
		Assert.IsNotNull (result.Error);
	}

	[TestMethod]
	public async Task ReadFromFileAsync_ValidFile_ReturnsSuccess ()
	{
		var data = AsfTestBuilder.CreateMinimalWma (title: "Async Test");
		var mockFs = new MockFileSystem ();
		mockFs.AddFile ("/test.wma", data);

		var result = await AsfFile.ReadFromFileAsync ("/test.wma", mockFs);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual ("Async Test", result.File!.Title);
	}

	[TestMethod]
	public async Task ReadFromFileAsync_SetsSourcePath ()
	{
		var data = AsfTestBuilder.CreateMinimalWma ();
		var mockFs = new MockFileSystem ();
		mockFs.AddFile ("/music/async.wma", data);

		var result = await AsfFile.ReadFromFileAsync ("/music/async.wma", mockFs);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual ("/music/async.wma", result.File!.SourcePath);
	}

	[TestMethod]
	public async Task ReadFromFileAsync_FileNotFound_ReturnsFailure ()
	{
		var mockFs = new MockFileSystem ();

		var result = await AsfFile.ReadFromFileAsync ("/nonexistent.wma", mockFs);

		Assert.IsFalse (result.IsSuccess);
		Assert.IsNotNull (result.Error);
	}

	// ═══════════════════════════════════════════════════════════════
	// Convenience Property Setter Tests
	// ═══════════════════════════════════════════════════════════════

	[TestMethod]
	public void Title_Set_UpdatesTag ()
	{
		var data = AsfTestBuilder.CreateMinimalWma ();
		var result = AsfFile.Read (data);
		Assert.IsTrue (result.IsSuccess);

		result.File!.Title = "New Title";

		Assert.AreEqual ("New Title", result.File!.Title);
		Assert.AreEqual ("New Title", result.File!.Tag.Title);
	}

	[TestMethod]
	public void Artist_Set_UpdatesTag ()
	{
		var data = AsfTestBuilder.CreateMinimalWma ();
		var result = AsfFile.Read (data);
		Assert.IsTrue (result.IsSuccess);

		result.File!.Artist = "New Artist";

		Assert.AreEqual ("New Artist", result.File!.Artist);
		Assert.AreEqual ("New Artist", result.File!.Tag.Artist);
	}

	[TestMethod]
	public void Album_Get_DelegatesToTag ()
	{
		var data = AsfTestBuilder.CreateMinimalWmaWithExtended (album: "Test Album");
		var result = AsfFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual ("Test Album", result.File!.Album);
	}

	[TestMethod]
	public void Album_Set_UpdatesTag ()
	{
		var data = AsfTestBuilder.CreateMinimalWma ();
		var result = AsfFile.Read (data);
		Assert.IsTrue (result.IsSuccess);

		result.File!.Album = "New Album";

		Assert.AreEqual ("New Album", result.File!.Album);
		Assert.AreEqual ("New Album", result.File!.Tag.Album);
	}

	// ═══════════════════════════════════════════════════════════════
	// Dispose Tests
	// ═══════════════════════════════════════════════════════════════

	[TestMethod]
	public void Dispose_ClearsSourcePath ()
	{
		var data = AsfTestBuilder.CreateMinimalWma ();
		var mockFs = new MockFileSystem ();
		mockFs.AddFile ("/test.wma", data);

		var result = AsfFile.ReadFromFile ("/test.wma", mockFs);
		Assert.IsTrue (result.IsSuccess);
		Assert.IsNotNull (result.File!.SourcePath);

		result.File!.Dispose ();

		Assert.IsNull (result.File!.SourcePath);
	}

	[TestMethod]
	public void Dispose_CalledTwice_DoesNotThrow ()
	{
		var data = AsfTestBuilder.CreateMinimalWma ();
		var result = AsfFile.Read (data);
		Assert.IsTrue (result.IsSuccess);

		result.File!.Dispose ();
		result.File!.Dispose (); // Should not throw
	}

	// ═══════════════════════════════════════════════════════════════
	// Result Type Tests
	// ═══════════════════════════════════════════════════════════════

	[TestMethod]
	public void AsfFileReadResult_Success_IsSuccessTrue ()
	{
		var data = AsfTestBuilder.CreateMinimalWma ();
		var result = AsfFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.IsNull (result.Error);
	}

	[TestMethod]
	public void AsfFileReadResult_Failure_IsSuccessFalse ()
	{
		var result = AsfFile.Read ([]);

		Assert.IsFalse (result.IsSuccess);
		Assert.IsNotNull (result.Error);
	}

	[TestMethod]
	public void AsfFileReadResult_Equals_SameError_ReturnsTrue ()
	{
		var result1 = AsfFile.Read ([]);
		var result2 = AsfFile.Read ([]);

		Assert.IsTrue (result1.Equals (result2));
		Assert.IsTrue (result1 == result2);
	}

	[TestMethod]
	public void AsfFileReadResult_Equals_DifferentError_ReturnsFalse ()
	{
		// Empty array produces "Data too short for ASF header"
		var result1 = AsfFile.Read ([]);

		// 30+ bytes with invalid GUID produces "Invalid ASF header: not an ASF file"
		var invalidGuidData = new byte[30];
		var result2 = AsfFile.Read (invalidGuidData);

		// Different error messages should not be equal
		Assert.AreNotEqual (result1.Error, result2.Error);
		Assert.IsFalse (result1.Equals (result2));
		Assert.IsTrue (result1 != result2);
	}

	[TestMethod]
	public void AsfFileReadResult_Equals_Object_ReturnsCorrectly ()
	{
		var result1 = AsfFile.Read ([]);
		var result2 = AsfFile.Read ([]);
		object boxed = result2;

		Assert.IsTrue (result1.Equals (boxed));
		Assert.IsFalse (result1.Equals ("not a result"));
		Assert.IsFalse (result1.Equals (null));
	}

	[TestMethod]
	public void AsfFileReadResult_GetHashCode_SameError_SameHash ()
	{
		var result1 = AsfFile.Read ([]);
		var result2 = AsfFile.Read ([]);

		Assert.AreEqual (result1.GetHashCode (), result2.GetHashCode ());
	}

	// ═══════════════════════════════════════════════════════════════
	// Edge Case Tests
	// ═══════════════════════════════════════════════════════════════

	[TestMethod]
	public void Read_FileThatEndsAfterTheHeaderObject_ReadsTheHeader ()
	{
		// The builder's Data Object is the last 50 bytes (a 24-byte object header and 26 bytes of fields), so this
		// file is a whole Header Object and nothing else.
		var data = AsfTestBuilder.CreateMinimalWma (title: "Kept", durationMs: 2500);
		var headerOnly = data.AsSpan (0, data.Length - 50);

		var result = AsfFile.Read (headerOnly);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual ("Kept", result.File!.Tag.Title);
		Assert.AreEqual (TimeSpan.FromMilliseconds (2500), result.File.Properties.Duration);
	}

	[TestMethod]
	public void Read_HeaderSizeExceedsData_ReturnsFailure ()
	{
		// Create header claiming larger size than available
		var data = new byte[50];
		var headerGuid = AsfGuids.HeaderObject.Render ().ToArray ();
		Array.Copy (headerGuid, data, 16);
		// Write header size as very large number
		BitConverter.TryWriteBytes (data.AsSpan (16), 99999UL);

		var result = AsfFile.Read (data);

		Assert.IsFalse (result.IsSuccess);
		Assert.Contains ("size", result.Error!.ToLowerInvariant ());
	}
}
