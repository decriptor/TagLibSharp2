// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using TagLibSharp2.Core;
using TagLibSharp2.Ogg;
using TagLibSharp2.Tests.Core;

namespace TagLibSharp2.Tests.Ogg;

[TestClass]
[TestCategory ("Unit")]
[TestCategory ("OggFlac")]
public class OggFlacFileTests
{
	[TestMethod]
	public void Parse_ValidOggFlac_ReturnsSuccess ()
	{
		var data = CreateMinimalOggFlacFile ();
		var result = OggFlacFile.Read (data);
		Assert.IsTrue (result.IsSuccess, result.Error);
	}

	[TestMethod]
	public void Parse_InvalidMagic_ReturnsError ()
	{
		var data = new byte[100];
		var result = OggFlacFile.Read (data);
		Assert.IsFalse (result.IsSuccess);
	}

	[TestMethod]
	public void Parse_TooShort_ReturnsError ()
	{
		var data = new byte[3];
		var result = OggFlacFile.Read (data);
		Assert.IsFalse (result.IsSuccess);
	}

	[TestMethod]
	public void Parse_RegularOggVorbis_ReturnsError ()
	{
		// An Ogg Vorbis file should not parse as Ogg FLAC
		var data = CreateMinimalOggVorbisFile ();
		var result = OggFlacFile.Read (data);
		Assert.IsFalse (result.IsSuccess);
		Assert.IsTrue (result.Error!.Contains ("FLAC") || result.Error.Contains ("stream"));
	}

	[TestMethod]
	public void Parse_ExtractsSampleRate ()
	{
		var data = CreateMinimalOggFlacFile (sampleRate: 44100);
		var result = OggFlacFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (44100, result.File!.SampleRate);
	}

	[TestMethod]
	public void Parse_ExtractsChannels ()
	{
		var data = CreateMinimalOggFlacFile (channels: 2);
		var result = OggFlacFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (2, result.File!.Channels);
	}

	[TestMethod]
	public void Parse_ExtractsBitsPerSample ()
	{
		var data = CreateMinimalOggFlacFile (bitsPerSample: 16);
		var result = OggFlacFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (16, result.File!.BitsPerSample);
	}

	[TestMethod]
	public void Parse_ExtractsTotalSamples ()
	{
		var data = CreateMinimalOggFlacFile (totalSamples: 441000);
		var result = OggFlacFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (441000UL, result.File!.TotalSamples);
	}

	[TestMethod]
	public void Parse_CalculatesDuration ()
	{
		// 441000 samples at 44100 Hz = 10 seconds
		var data = CreateMinimalOggFlacFile (sampleRate: 44100, totalSamples: 441000);
		var result = OggFlacFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.IsNotNull (result.File!.Properties);
		var duration = result.File.Properties!.Duration;
		Assert.IsTrue (duration.TotalSeconds > 9.9 && duration.TotalSeconds < 10.1);
		// STREAMINFO's total samples over its sample rate (RFC 9639 §8.2): 441000 / 44100 is 10 s exactly.
		Assert.AreEqual (TimeSpan.FromSeconds (10), duration);
	}

	[TestMethod]
	public void Properties_MatchesFileProperties ()
	{
		var data = CreateMinimalOggFlacFile (sampleRate: 48000, channels: 2, bitsPerSample: 24);
		var result = OggFlacFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		var file = result.File!;
		var props = file.Properties!;

		Assert.AreEqual (file.SampleRate, props.SampleRate);
		Assert.AreEqual (file.Channels, props.Channels);
		Assert.AreEqual (file.BitsPerSample, props.BitsPerSample);
		// What the first packet's STREAMINFO holds (RFC 9639 §8.2), as the builder was asked to write it: 48000 Hz,
		// 2 channels, 24 bits a sample.
		Assert.AreEqual (48000, props.SampleRate);
		Assert.AreEqual (2, props.Channels);
		Assert.AreEqual (24, props.BitsPerSample);
	}

	[TestMethod]
	public void Parse_NoComment_VorbisCommentIsNull ()
	{
		var data = CreateMinimalOggFlacFile (includeVorbisComment: false);
		var result = OggFlacFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.IsNull (result.File!.VorbisComment);
	}

	[TestMethod]
	public void Parse_WithVorbisComment_ReadsTitle ()
	{
		var data = CreateMinimalOggFlacFileWithComment (title: "Test Song");
		var result = OggFlacFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.IsNotNull (result.File!.VorbisComment);
		Assert.AreEqual ("Test Song", result.File.VorbisComment!.Title);
	}

	[TestMethod]
	public void Parse_WithVorbisComment_ReadsArtist ()
	{
		var data = CreateMinimalOggFlacFileWithComment (artist: "Test Artist");
		var result = OggFlacFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.IsNotNull (result.File!.VorbisComment);
		Assert.AreEqual ("Test Artist", result.File.VorbisComment!.Artist);
	}

	[TestMethod]
	public void EnsureVorbisComment_CreatesComment ()
	{
		var data = CreateMinimalOggFlacFile (includeVorbisComment: false);
		var result = OggFlacFile.Read (data);
		Assert.IsTrue (result.IsSuccess, result.Error);

		var file = result.File!;
		Assert.IsNull (file.VorbisComment);

		var comment = file.EnsureVorbisComment ();
		Assert.IsNotNull (comment);
		Assert.AreSame (comment, file.VorbisComment);
	}

	[TestMethod]
	public void RemoveVorbisComment_RemovesExistingComment ()
	{
		var data = CreateMinimalOggFlacFileWithComment (title: "Test");
		var result = OggFlacFile.Read (data);
		Assert.IsTrue (result.IsSuccess, result.Error);

		var file = result.File!;
		Assert.IsNotNull (file.VorbisComment);

		file.RemoveVorbisComment ();
		Assert.IsNull (file.VorbisComment);
	}

	[TestMethod]
	public void ReadFromFile_ValidFile_ReturnsSuccess ()
	{
		var data = CreateMinimalOggFlacFile ();
		var mockFs = new MockFileSystem ();
		mockFs.AddFile ("/test.oga", data);

		var result = OggFlacFile.ReadFromFile ("/test.oga", mockFs);
		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.IsNotNull (result.File);
	}

	[TestMethod]
	public async Task ReadFromFileAsync_ValidFile_ReturnsSuccess ()
	{
		var data = CreateMinimalOggFlacFile ();
		var mockFs = new MockFileSystem ();
		mockFs.AddFile ("/test.oga", data);

		var result = await OggFlacFile.ReadFromFileAsync ("/test.oga", mockFs);
		Assert.IsTrue (result.IsSuccess, result.Error);
	}

	[TestMethod]
	public void SaveToFile_PreservesAudioData ()
	{
		var data = CreateMinimalOggFlacFile ();
		var mockFs = new MockFileSystem ();
		mockFs.AddFile ("/test.oga", data);

		var readResult = OggFlacFile.ReadFromFile ("/test.oga", mockFs);
		Assert.IsTrue (readResult.IsSuccess);

		var file = readResult.File!;
		file.EnsureVorbisComment ().Title = "New Title";

		var saveResult = file.SaveToFile ("/output.oga", mockFs);
		Assert.IsTrue (saveResult.IsSuccess, saveResult.Error);

		// Re-read and verify
		var verifyResult = OggFlacFile.ReadFromFile ("/output.oga", mockFs);
		Assert.IsTrue (verifyResult.IsSuccess);
		Assert.AreEqual ("New Title", verifyResult.File!.VorbisComment!.Title);
	}

	[TestMethod]
	public void SaveToFile_WithoutPath_UsesSourcePath ()
	{
		var data = CreateMinimalOggFlacFile ();
		var mockFs = new MockFileSystem ();
		mockFs.AddFile ("/music/song.oga", data);

		var readResult = OggFlacFile.ReadFromFile ("/music/song.oga", mockFs);
		Assert.IsTrue (readResult.IsSuccess);

		var file = readResult.File!;
		file.EnsureVorbisComment ().Title = "Updated";

		var saveResult = file.SaveToFile (mockFs);
		Assert.IsTrue (saveResult.IsSuccess, saveResult.Error);

		// Verify saved to original path
		var verifyResult = OggFlacFile.ReadFromFile ("/music/song.oga", mockFs);
		Assert.AreEqual ("Updated", verifyResult.File!.VorbisComment!.Title);
	}

	[TestMethod]
	public void Parse_HighRes_96kHz24bit ()
	{
		var data = CreateMinimalOggFlacFile (sampleRate: 96000, bitsPerSample: 24);
		var result = OggFlacFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (96000, result.File!.SampleRate);
		Assert.AreEqual (24, result.File.BitsPerSample);
	}

	[TestMethod]
	public void Parse_Mono ()
	{
		var data = CreateMinimalOggFlacFile (channels: 1);
		var result = OggFlacFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (1, result.File!.Channels);
	}

	[TestMethod]
	public void Parse_5Point1Surround ()
	{
		var data = CreateMinimalOggFlacFile (channels: 6);
		var result = OggFlacFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (6, result.File!.Channels);
	}

	[TestMethod]
	public void OggFlacFileReadResult_OperatorEquals_Works ()
	{
		var failure1 = OggFlacFileReadResult.Failure ("Error A");
		var failure2 = OggFlacFileReadResult.Failure ("Error A");

		Assert.IsTrue (failure1 == failure2);
	}

	[TestMethod]
	public void OggFlacFileReadResult_OperatorNotEquals_Works ()
	{
		var failure1 = OggFlacFileReadResult.Failure ("Error A");
		var failure2 = OggFlacFileReadResult.Failure ("Error B");

		Assert.IsTrue (failure1 != failure2);
	}

	[TestMethod]
	public void OggFlacFile_SaveToFile_NoSourcePath_Fails ()
	{
		var data = CreateMinimalOggFlacFile ();
		var result = OggFlacFile.Read (data);
		Assert.IsTrue (result.IsSuccess);

		var mockFs = new MockFileSystem ();

		var saveResult = result.File!.SaveToFile (mockFs);
		Assert.IsFalse (saveResult.IsSuccess);
		Assert.IsTrue (saveResult.Error!.Contains ("source") || saveResult.Error.Contains ("path"));
	}

	[TestMethod]
	public async Task OggFlacFile_SaveToFileAsync_NoSourcePath_Fails ()
	{
		var data = CreateMinimalOggFlacFile ();
		var result = OggFlacFile.Read (data);
		Assert.IsTrue (result.IsSuccess);

		var mockFs = new MockFileSystem ();

		var saveResult = await result.File!.SaveToFileAsync (mockFs);
		Assert.IsFalse (saveResult.IsSuccess);
	}

	[TestMethod]
	public async Task OggFlacFile_SaveToFileAsync_WithPath_Works ()
	{
		var data = CreateMinimalOggFlacFile ();
		var mockFs = new MockFileSystem ();
		mockFs.AddFile ("/test.oga", data);

		var readResult = await OggFlacFile.ReadFromFileAsync ("/test.oga", mockFs);
		Assert.IsTrue (readResult.IsSuccess);

		readResult.File!.EnsureVorbisComment ().Title = "Test";

		var saveResult = await readResult.File.SaveToFileAsync ("/output.oga", mockFs);
		Assert.IsTrue (saveResult.IsSuccess);
	}

	[TestMethod]
	public void OggFlacFile_Dispose_ClearsProperties ()
	{
		var data = CreateMinimalOggFlacFile ();
		var result = OggFlacFile.Read (data);
		Assert.IsTrue (result.IsSuccess);
		Assert.IsTrue (result.File!.Properties.IsValid);

		result.File.Dispose ();

		Assert.IsFalse (result.File.Properties.IsValid);
		Assert.IsNull (result.File.VorbisComment);
	}

	[TestMethod]
	public void OggFlacFile_Dispose_MultipleCalls_DoesNotThrow ()
	{
		var data = CreateMinimalOggFlacFile ();
		var result = OggFlacFile.Read (data);
		Assert.IsTrue (result.IsSuccess);

		result.File!.Dispose ();
		result.File.Dispose (); // Second call should not throw
	}

	[TestMethod]
	public void OggFlacFile_Properties_ZeroSampleRate_ReturnsNull ()
	{
		var data = CreateMinimalOggFlacFile (sampleRate: 0);
		var result = OggFlacFile.Read (data);
		Assert.IsTrue (result.IsSuccess);
		Assert.IsFalse (result.File!.Properties.IsValid);
	}

	// STREAMINFO total 0 is unknown (RFC 9639 §8.2): the duration comes from the last granule position (#184). This
	// builder writes the header packet's length plus 20, 71, on its end page, a page with no segments that the
	// granule scan stopped one byte short of until #189.
	[TestMethod]
	public void OggFlacFile_Properties_ZeroTotalSamples_TakesTheGranule ()
	{
		var data = CreateMinimalOggFlacFile (totalSamples: 0);
		var result = OggFlacFile.Read (data);
		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (TimeSpan.FromSeconds (71 / 44_100d), result.File!.Properties.Duration);
		Assert.AreEqual (44_100, result.File.Properties.SampleRate);
	}

	[TestMethod]
	public void OggFlacFile_ReadFromFile_FileNotFound_Fails ()
	{
		var mockFs = new MockFileSystem ();
		var result = OggFlacFile.ReadFromFile ("/nonexistent.oga", mockFs);
		Assert.IsFalse (result.IsSuccess);
	}

	/// <summary>
	/// Creates a minimal Ogg FLAC file
	/// </summary>
	private static byte[] CreateMinimalOggFlacFile (
		int sampleRate = 44100,
		int channels = 2,
		int bitsPerSample = 16,
		ulong totalSamples = 44100,
		bool includeVorbisComment = true)
	{
		using var ms = new MemoryStream ();

		// Ogg page 1: FLAC header packet
		var headerPacket = TestBuilders.OggFlac.CreateIdentificationPacket (sampleRate, channels, bitsPerSample, totalSamples, lastMetadataBlock: true);
		WriteOggPage (ms, headerPacket, 0, true, false, 0);

		// Ogg page 2: Vorbis comment (if included)
		if (includeVorbisComment) {
			var commentPacket = TestBuilders.OggFlac.CreateCommentPacket ();
			WriteOggPage (ms, commentPacket, 1, false, false, headerPacket.Length);
		}

		// Ogg page 3: End of stream (minimal)
		WriteOggPage (ms, Array.Empty<byte> (), 2, false, true, headerPacket.Length + (includeVorbisComment ? 20 : 0));

		return ms.ToArray ();
	}

	private static byte[] CreateMinimalOggFlacFileWithComment (
		string? title = null,
		string? artist = null)
	{
		using var ms = new MemoryStream ();

		// Ogg page 1: FLAC header packet
		var headerPacket = TestBuilders.OggFlac.CreateIdentificationPacket (44100, 2, 16, 44100, lastMetadataBlock: true);
		WriteOggPage (ms, headerPacket, 0, true, false, 0);

		// Ogg page 2: Vorbis comment with title/artist
		var commentPacket = TestBuilders.OggFlac.CreateCommentPacket (title, artist);
		WriteOggPage (ms, commentPacket, 1, false, false, headerPacket.Length);

		// Ogg page 3: End of stream
		WriteOggPage (ms, Array.Empty<byte> (), 2, false, true, headerPacket.Length + commentPacket.Length);

		return ms.ToArray ();
	}

	private static byte[] CreateMinimalOggVorbisFile ()
	{
		using var ms = new MemoryStream ();

		// Vorbis identification header (minimal): the packet type and "vorbis", every other byte zero
		var identPacket = TestBuilders.Ogg.CreateIdentificationPacket (0, 0, 0, blockSizes: 0, framingBit: false);

		WriteOggPage (ms, identPacket, 0, true, false, 0);
		WriteOggPage (ms, Array.Empty<byte> (), 1, false, true, 30);

		return ms.ToArray ();
	}

	// One page of one packet with the CRC left zero and a lacing value for every 255 bytes the data holds (none for no data).
	private static void WriteOggPage (Stream ms, byte[] data, uint pageSequence, bool bos, bool eos, long granulePosition)
	{
		var flags = (bos ? OggPageFlags.BeginOfStream : OggPageFlags.None) | (eos ? OggPageFlags.EndOfStream : OggPageFlags.None);
		ms.Write (TestBuilders.Ogg.CreatePage (
			data,
			pageSequence,
			flags,
			calculateCrc: false,
			granulePosition: (ulong)granulePosition,
			segmentTable: TestBuilders.Ogg.CreateSegmentTable (data.Length, packetEnds: false)));
	}
}
