// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Aiff;
using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.Tests.Kit;
using TagLibSharp2.Tests.Kit.Contracts;

namespace TagLibSharp2.Tests.Aiff;

[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Aiff")]
public class AiffFileTests
{
	// AIFF format uses big-endian byte order and FORM container
	// Reference: http://paulbourke.net/dataformats/audio/

	[TestMethod]
	public void TryParse_ValidAiffFile_ReturnsTrue ()
	{
		// Minimal valid AIFF: FORM header + COMM chunk + SSND chunk
		var data = CreateMinimalAiffFile (44100, 16, 2, 1000);

		var result = AiffFile.TryRead (data, out var file);

		Assert.IsTrue (result);
		Assert.IsNotNull (file);
		Assert.IsTrue (file.IsValid);
		Assert.AreEqual ("AIFF", file.FormType);
	}

	[TestMethod]
	public void TryParse_InvalidMagic_ReturnsFalse ()
	{
		byte[] data = [
			0x52, 0x49, 0x46, 0x46, // "RIFF" instead of "FORM"
			0x00, 0x00, 0x00, 0x10, // Size
			0x41, 0x49, 0x46, 0x46, // "AIFF"
		];

		var result = AiffFile.TryRead (new BinaryData (data), out _);

		Assert.IsFalse (result);
	}

	[TestMethod]
	public void TryParse_TooShort_ReturnsFalse ()
	{
		byte[] data = [0x46, 0x4F, 0x52, 0x4D]; // Just "FORM"

		var result = AiffFile.TryRead (new BinaryData (data), out _);

		Assert.IsFalse (result);
	}

	[TestMethod]
	public void TryParse_AifcFormType_Succeeds ()
	{
		// AIFC is compressed AIFF
		var data = CreateMinimalAiffFile (44100, 16, 2, 1000, isAifc: true);

		var result = AiffFile.TryRead (data, out var file);

		Assert.IsTrue (result);
		Assert.AreEqual ("AIFC", file!.FormType);
	}

	[TestMethod]
	public void AudioProperties_AifcWithCompression_ParsesCompressionType ()
	{
		// AIFC with NONE (uncompressed) compression type
		var data = CreateAifcFileWithCompression (44100, 16, 2, 1000, "NONE", "not compressed");

		AiffFile.TryRead (data, out var file);

		Assert.IsNotNull (file?.Properties);
		Assert.AreEqual ("NONE", file.Properties.CompressionType);
		Assert.AreEqual ("not compressed", file.Properties.CompressionName);
	}

	[TestMethod]
	public void AudioProperties_AifcWithSowtCompression_ParsesCorrectly ()
	{
		// AIFC with sowt (little-endian PCM) compression
		var data = CreateAifcFileWithCompression (44100, 16, 2, 1000, "sowt", "");

		AiffFile.TryRead (data, out var file);

		Assert.IsNotNull (file?.Properties);
		Assert.AreEqual ("sowt", file.Properties.CompressionType);
	}

	[TestMethod]
	public void AudioProperties_StandardAiff_HasNoCompression ()
	{
		// Standard AIFF has no compression fields
		var data = CreateMinimalAiffFile (44100, 16, 2, 1000, isAifc: false);

		AiffFile.TryRead (data, out var file);

		Assert.IsNotNull (file?.Properties);
		Assert.IsNull (file.Properties.CompressionType);
		Assert.IsNull (file.Properties.CompressionName);
	}

	[TestMethod]
	public void AudioProperties_CommonChunk_ParsedCorrectly ()
	{
		var data = CreateMinimalAiffFile (
			sampleRate: 48000,
			bitsPerSample: 24,
			channels: 2,
			sampleFrames: 96000);

		AiffFile.TryRead (data, out var file);

		Assert.IsNotNull (file?.Properties);
		Assert.AreEqual (48000, file.Properties.SampleRate);
		Assert.AreEqual (24, file.Properties.BitsPerSample);
		Assert.AreEqual (2, file.Properties.Channels);
		Assert.AreEqual (96000u, file.Properties.SampleFrames);
	}

	[TestMethod]
	public void AudioProperties_Duration_CalculatedCorrectly ()
	{
		// 2 seconds of audio at 44100 Hz
		var data = CreateMinimalAiffFile (
			sampleRate: 44100,
			bitsPerSample: 16,
			channels: 2,
			sampleFrames: 88200);

		AiffFile.TryRead (data, out var file);

		Assert.AreEqual (TimeSpan.FromSeconds (2), file!.Properties!.Duration);
	}

	[TestMethod]
	public void AudioProperties_Bitrate_CalculatedCorrectly ()
	{
		// 44100 Hz, 16-bit, stereo = 1411.2 kbps
		var data = CreateMinimalAiffFile (44100, 16, 2, 44100);

		AiffFile.TryRead (data, out var file);

		Assert.AreEqual (1411, file!.Properties!.Bitrate);
	}

	[TestMethod]
	public void GetChunk_ExistingChunk_ReturnsChunk ()
	{
		var data = CreateMinimalAiffFile (44100, 16, 2, 1000);

		AiffFile.TryRead (data, out var file);

		var commChunk = file!.GetChunk ("COMM");
		Assert.IsNotNull (commChunk);
		Assert.AreEqual ("COMM", commChunk.FourCC);
	}

	[TestMethod]
	public void GetChunk_NonExistingChunk_ReturnsNull ()
	{
		var data = CreateMinimalAiffFile (44100, 16, 2, 1000);

		AiffFile.TryRead (data, out var file);

		var chunk = file!.GetChunk ("NONX");
		Assert.IsNull (chunk);
	}

	[TestMethod]
	public void TryParse_WithId3Chunk_ParsesTag ()
	{
		var data = CreateAiffWithId3Tag ("Test Title", "Test Artist");

		AiffFile.TryRead (data, out var file);

		Assert.IsNotNull (file?.Tag);
		Assert.AreEqual ("Test Title", file.Tag.Title);
		Assert.AreEqual ("Test Artist", file.Tag.Artist);
	}

	[TestMethod]
	public void AllChunks_ReturnsAllParsedChunks ()
	{
		var data = CreateMinimalAiffFile (44100, 16, 2, 1000);

		AiffFile.TryRead (data, out var file);

		Assert.IsTrue (file!.AllChunks.Count >= 2);  // At least COMM and SSND
	}

	[TestMethod]
	public void TryParse_ChunkPaddedToEvenBoundary_HandlesCorrectly ()
	{
		// Create AIFF with odd-sized chunk to test padding
		var data = CreateAiffWithOddChunk ();

		var result = AiffFile.TryRead (data, out var file);

		Assert.IsTrue (result);
		Assert.IsTrue (file!.AllChunks.Count >= 2);
	}

	// Helper methods to create test AIFF data

	// Helper methods to create test AIFF data

	static BinaryData CreateMinimalAiffFile (
		int sampleRate,
		int bitsPerSample,
		int channels,
		uint sampleFrames,
		bool isAifc = false) =>
		isAifc
			? CreateAifcFileWithCompression (sampleRate, bitsPerSample, channels, sampleFrames, "NONE", "not compressed")
			: TestBuilders.Aiff.Form ("AIFF",
				TestBuilders.Aiff.CommChunk (channels, sampleFrames, bitsPerSample, sampleRate),
				TestBuilders.Aiff.SsndChunk (8));

	// A conforming AIFF-C form: the FVER chunk it must have, first as ffmpeg writes it, then COMM with its compression
	// type and name, then SSND.
	static BinaryData CreateAifcFileWithCompression (int sampleRate, int bitsPerSample, int channels, uint sampleFrames,
		string compressionType, string compressionName) =>
		TestBuilders.Aiff.Form ("AIFC",
			TestBuilders.Aiff.FormatVersionChunk (),
			TestBuilders.Aiff.AifcCommChunk (channels, sampleFrames, bitsPerSample, sampleRate, compressionType, compressionName),
			TestBuilders.Aiff.SsndChunk (8));

	// COMM, an ID3 chunk with a UTF-8 ID3v2.4 tag, then SSND.
	static BinaryData CreateAiffWithId3Tag (string title, string artist) =>
		TestBuilders.Aiff.Form ("AIFF",
			TestBuilders.Aiff.CommChunk (2, 1000, 16, 44100),
			TestBuilders.Aiff.Chunk ("ID3 ", TestBuilders.Id3v2.CreateTagWithFrames (TestConstants.Id3v2.Version4, TextEncodingType.Utf8, ("TIT2", title), ("TPE1", artist))),
			TestBuilders.Aiff.SsndChunk (8));

	// COMM, an odd-sized ANNO chunk and its pad byte, then SSND.
	static BinaryData CreateAiffWithOddChunk () =>
		TestBuilders.Aiff.Form ("AIFF",
			TestBuilders.Aiff.CommChunk (2, 1000, 16, 44100),
			TestBuilders.Aiff.Chunk ("ANNO", "Hello"u8),
			TestBuilders.Aiff.SsndChunk (8));

	// Write support tests

	[TestMethod]
	public void Render_ProducesValidAiff ()
	{
		var data = CreateMinimalAiffFile (44100, 16, 2, 1000);
		AiffFile.TryRead (data, out var file);

		var rendered = file!.Render ();

		Assert.AreEqual ((byte)'F', rendered[0]);
		Assert.AreEqual ((byte)'O', rendered[1]);
		Assert.AreEqual ((byte)'R', rendered[2]);
		Assert.AreEqual ((byte)'M', rendered[3]);
		Assert.AreEqual ((byte)'A', rendered[8]);
		Assert.AreEqual ((byte)'I', rendered[9]);
		Assert.AreEqual ((byte)'F', rendered[10]);
		Assert.AreEqual ((byte)'F', rendered[11]);
	}

	[TestMethod]
	public void Render_RoundTrip_PreservesAudioProperties ()
	{
		var data = CreateMinimalAiffFile (48000, 24, 2, 96000);
		AiffFile.TryRead (data, out var file);

		var rendered = file!.Render ();
		AiffFile.TryRead (rendered, out var roundTripped);

		Assert.IsNotNull (roundTripped?.Properties);
		Assert.AreEqual (48000, roundTripped.Properties.SampleRate);
		Assert.AreEqual (24, roundTripped.Properties.BitsPerSample);
		Assert.AreEqual (2, roundTripped.Properties.Channels);
	}

	[TestMethod]
	public void Render_WithId3Tag_IncludesId3Chunk ()
	{
		var data = CreateMinimalAiffFile (44100, 16, 2, 1000);
		AiffFile.TryRead (data, out var file);

		file!.Id3v2Tag = new TagLibSharp2.Id3.Id3v2.Id3v2Tag { Title = "Test Title" };

		var rendered = file.Render ();
		AiffFile.TryRead (rendered, out var roundTripped);

		Assert.IsNotNull (roundTripped?.Tag);
		Assert.AreEqual ("Test Title", roundTripped.Tag.Title);
	}

	[TestMethod]
	public void Render_WithAnnoChunk_PreservesAnnoChunk ()
	{
		var data = CreateAiffWithOddChunk ();
		AiffFile.TryRead (data, out var file);

		var rendered = file!.Render ();

		// Verify ANNO chunk was preserved
		Assert.IsTrue (rendered.ToStringLatin1 ().Contains ("ANNO"));
	}

	[TestMethod]
	public void Render_AifcFile_PreservesFormType ()
	{
		var data = CreateMinimalAiffFile (44100, 16, 2, 1000, isAifc: true);
		AiffFile.TryRead (data, out var file);

		var rendered = file!.Render ();
		AiffFile.TryRead (rendered, out var roundTripped);

		Assert.AreEqual ("AIFC", roundTripped!.FormType);
	}

	static readonly string[] AifcSaveEdits = ["none", "title"];

	public static IEnumerable<object[]> AifcSaveRows () =>
		from save in SaveEntry.All
		where save.IsOn (typeof (AiffFile))
		from edit in AifcSaveEdits
		select new object[] { save.Name, edit };

	// An AIFF-C form must keep its FVER chunk ("One and only one Format Version Chunk must appear in a FORM AIFC",
	// AIFF-C draft 08/26/91): a save that dropped, moved or repeated it would write a file that is not AIFF-C. The
	// fixture is the contracts' aifc.ima4, on every save entry AiffFile has.
	[TestMethod]
	[DynamicData (nameof (AifcSaveRows))]
	public void Save_Aifc_KeepsTheFverChunkByteForByteAndInPlace (string saveName, string editName)
	{
		var fixture = FormatRegistry.Named ("aifc.ima4");
		var save = SaveEntry.Named (saveName);
		var version = TestBuilders.Aiff.FormatVersionChunk ();
		var source = fixture.Bytes;
		// The fixture itself: FORM header, FVER at 12, the 32-byte COMM chunk at 24, SSND at 56.
		Assert.IsTrue (source.AsSpan (12, 12).SequenceEqual (version), "the fixture does not start with FVER");
		Assert.IsTrue (source.AsSpan (24, 4).SequenceEqual ("COMM"u8) && source.AsSpan (56, 4).SequenceEqual ("SSND"u8), "the fixture is not FVER, COMM, SSND");
		var (file, files) = fixture.Open (ReadEntry.PathRead);

		using (file) {
			Edit.Named (typeof (AiffFile), editName).Apply (file);
			var result = save.Save (file, fixture.SourcePath, files);

			Assert.IsTrue (result is { IsSuccess: true }, $"{saveName} after {editName}: {result?.Error}");
		}

		var written = files.ReadAllBytes (save.Destination (fixture.SourcePath));
		Assert.AreEqual (1, Bytes.Count (written, "FVER"u8), "FVER chunks in the saved file");
		// Everything before the tag is the source's, byte for byte: FVER, COMM and the whole of SSND, where they were.
		Assert.IsTrue (written.AsSpan (8, source.Length - 8).SequenceEqual (source.AsSpan (8)), "the chunks the source had moved or changed");
		Assert.IsTrue (written.AsSpan (12, 12).SequenceEqual (version), "FVER is not the first chunk, as it was");
		if (editName == "none")
			Assert.IsTrue (written.AsSpan ().SequenceEqual (source), "a save with no edit changed the file");
		else
			Assert.IsTrue (written.AsSpan (source.Length, 4).SequenceEqual ("ID3 "u8), "the tag is not a chunk after the source's");

		Assert.IsTrue (AiffFile.TryRead (new BinaryData (written), out var read));
		Assert.AreEqual ("AIFC", read!.FormType);
		Assert.AreEqual ("ima4", read.Properties!.CompressionType);
		Assert.AreEqual (64u * 64 / 44100.0, read.Properties.Duration.TotalSeconds, 0.001);
		Assert.AreEqual (editName == "none" ? null : "T2", read.Tag?.Title);
	}

	[TestMethod]
	public void SaveToFile_WithMockFileSystem_WritesData ()
	{
		var data = CreateMinimalAiffFile (44100, 16, 2, 1000);
		AiffFile.TryRead (data, out var file);

		var mockFs = new MockFileSystem ();
		var result = file!.SaveToFile ("/test/output.aiff", mockFs);

		Assert.IsTrue (result.IsSuccess);
		Assert.IsTrue (mockFs.FileExists ("/test/output.aiff"));
	}

	[TestMethod]
	public async Task SaveToFileAsync_WithMockFileSystem_WritesData ()
	{
		var data = CreateMinimalAiffFile (44100, 16, 2, 1000);
		AiffFile.TryRead (data, out var file);

		var mockFs = new MockFileSystem ();
		var result = await file!.SaveToFileAsync ("/test/output.aiff", mockFs);

		Assert.IsTrue (result.IsSuccess);
		Assert.IsTrue (mockFs.FileExists ("/test/output.aiff"));
	}

	// ReadFromFile tests

	[TestMethod]
	public void ReadFromFile_ValidFile_ReturnsSuccess ()
	{
		var data = CreateMinimalAiffFile (44100, 16, 2, 1000);
		var mockFs = new MockFileSystem ();
		mockFs.AddFile ("/test.aiff", data.ToArray ());

		var result = AiffFile.ReadFromFile ("/test.aiff", mockFs);

		Assert.IsTrue (result.IsSuccess);
		Assert.IsNotNull (result.File);
		Assert.IsTrue (result.File.IsValid);
		Assert.AreEqual ("AIFF", result.File.FormType);
	}

	[TestMethod]
	public void ReadFromFile_FileNotFound_ReturnsFailure ()
	{
		var mockFs = new MockFileSystem ();

		var result = AiffFile.ReadFromFile ("/nonexistent.aiff", mockFs);

		Assert.IsFalse (result.IsSuccess);
		Assert.IsNull (result.File);
		Assert.IsNotNull (result.Error);
		StringAssert.Contains (result.Error, "not found");
	}

	[TestMethod]
	public void ReadFromFile_AccessDenied_ReturnsFailure ()
	{
		var data = CreateMinimalAiffFile (44100, 16, 2, 1000);
		var mockFs = new MockFileSystem ();
		mockFs.AddFile ("/test.aiff", data.ToArray ());
		mockFs.MarkInaccessible ("/test.aiff");

		var result = AiffFile.ReadFromFile ("/test.aiff", mockFs);

		Assert.IsFalse (result.IsSuccess);
		Assert.IsNull (result.File);
		Assert.IsNotNull (result.Error);
		StringAssert.Contains (result.Error, "Access denied");
	}

	[TestMethod]
	public void ReadFromFile_InvalidData_ReturnsFailure ()
	{
		var mockFs = new MockFileSystem ();
		mockFs.AddFile ("/invalid.aiff", [0x00, 0x01, 0x02, 0x03]); // Invalid AIFF data

		var result = AiffFile.ReadFromFile ("/invalid.aiff", mockFs);

		Assert.IsFalse (result.IsSuccess);
		Assert.IsNull (result.File);
		Assert.IsNotNull (result.Error);
	}

	[TestMethod]
	public async Task ReadFromFileAsync_ValidFile_ReturnsSuccess ()
	{
		var data = CreateMinimalAiffFile (44100, 16, 2, 1000);
		var mockFs = new MockFileSystem ();
		mockFs.AddFile ("/test.aiff", data.ToArray ());

		var result = await AiffFile.ReadFromFileAsync ("/test.aiff", mockFs);

		Assert.IsTrue (result.IsSuccess);
		Assert.IsNotNull (result.File);
		Assert.IsTrue (result.File.IsValid);
	}

	[TestMethod]
	public async Task ReadFromFileAsync_FileNotFound_ReturnsFailure ()
	{
		var mockFs = new MockFileSystem ();

		var result = await AiffFile.ReadFromFileAsync ("/nonexistent.aiff", mockFs);

		Assert.IsFalse (result.IsSuccess);
		Assert.IsNull (result.File);
		Assert.IsNotNull (result.Error);
	}

	[TestMethod]
	public async Task ReadFromFileAsync_Cancellation_ReturnsFailure ()
	{
		var data = CreateMinimalAiffFile (44100, 16, 2, 1000);
		var mockFs = new MockFileSystem ();
		mockFs.AddFile ("/test.aiff", data.ToArray ());
		var cts = new CancellationTokenSource ();
		cts.Cancel ();

		var result = await AiffFile.ReadFromFileAsync ("/test.aiff", mockFs, cts.Token);

		Assert.IsFalse (result.IsSuccess);
		Assert.IsNotNull (result.Error);
		StringAssert.Contains (result.Error, "cancelled");
	}

	[TestMethod]
	public void ReadFromFile_WithId3Tag_ParsesTag ()
	{
		var data = CreateAiffWithId3Tag ("Test Title", "Test Artist");
		var mockFs = new MockFileSystem ();
		mockFs.AddFile ("/tagged.aiff", data.ToArray ());

		var result = AiffFile.ReadFromFile ("/tagged.aiff", mockFs);

		Assert.IsTrue (result.IsSuccess);
		Assert.IsNotNull (result.File?.Tag);
		Assert.AreEqual ("Test Title", result.File.Tag.Title);
		Assert.AreEqual ("Test Artist", result.File.Tag.Artist);
	}
}
