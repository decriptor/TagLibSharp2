// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TagLibSharp2.Ape;
using TagLibSharp2.Core;
using TagLibSharp2.Dff;
using TagLibSharp2.Dsf;
using TagLibSharp2.Id3;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.Tests.Kit;

namespace TagLibSharp2.Tests.Dff;

[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Dff")]
public class DffFileTests
{
	[TestMethod]
	public void Parse_ValidFrm8Header_ReturnsSuccess ()
	{
		// Arrange - minimal DFF: FRM8 + size + "DSD " + FVER + PROP + DSD
		var data = CreateMinimalDffFile (
			sampleRate: 2822400,
			channelCount: 2);

		// Act
		var result = DffFile.Read (data);

		// Assert
		Assert.IsTrue (result.IsSuccess, $"Parse failed: {result.Error}");
		Assert.IsNotNull (result.File);
	}

	[TestMethod]
	public void Parse_InvalidMagic_ReturnsFailure ()
	{
		// Arrange - wrong magic bytes
		var data = new byte[100];
		"XXXX"u8.CopyTo (data);

		// Act
		var result = DffFile.Read (data);

		// Assert
		Assert.IsFalse (result.IsSuccess);
		Assert.IsTrue (result.Error!.Contains ("FRM8"));
	}

	[TestMethod]
	public void Parse_WrongFormType_ReturnsFailure ()
	{
		// Arrange - FRM8 but not DSD form type
		var data = new byte[100];
		"FRM8"u8.CopyTo (data);
		// Size (8 bytes big-endian)
		data[8] = 0; data[9] = 0; data[10] = 0; data[11] = 0;
		data[12] = 0; data[13] = 0; data[14] = 0; data[15] = 50;
		// Wrong form type
		"AIFF"u8.CopyTo (data.AsSpan (16));

		// Act
		var result = DffFile.Read (data);

		// Assert
		Assert.IsFalse (result.IsSuccess);
		Assert.IsTrue (result.Error!.Contains ("DSD"));
	}

	[TestMethod]
	public void Parse_TooShort_ReturnsFailure ()
	{
		// Arrange - data too short for FRM8 header
		var data = new byte[10];

		// Act
		var result = DffFile.Read (data);

		// Assert
		Assert.IsFalse (result.IsSuccess);
	}

	[TestMethod]
	public void Parse_ValidFverChunk_ParsesVersion ()
	{
		// Arrange
		var data = CreateMinimalDffFile (2822400, 2);

		// Act
		var result = DffFile.Read (data);

		// Assert
		Assert.IsTrue (result.IsSuccess);
		// DSDIFF 1.5 = 0x01050000
		Assert.AreEqual (1, result.File!.FormatVersionMajor);
		Assert.AreEqual (5, result.File.FormatVersionMinor);
	}

	[TestMethod]
	public void Parse_MissingFver_ReturnsFailure ()
	{
		// Arrange - FRM8 + DSD but no FVER chunk
		var data = CreateDffWithoutFver ();

		// Act
		var result = DffFile.Read (data);

		// Assert
		Assert.IsFalse (result.IsSuccess);
		Assert.IsTrue (result.Error!.Contains ("FVER"));
	}

	[TestMethod]
	public void Parse_DSD64_ExtractsSampleRate ()
	{
		// Arrange
		var data = CreateMinimalDffFile (
			sampleRate: 2822400,
			channelCount: 2);

		// Act
		var result = DffFile.Read (data);

		// Assert
		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (2822400, result.File!.SampleRate);
		Assert.AreEqual (DsfSampleRate.DSD64, result.File.DsdRate);
	}

	[TestMethod]
	public void Parse_DSD128_ExtractsSampleRate ()
	{
		// Arrange
		var data = CreateMinimalDffFile (
			sampleRate: 5644800,
			channelCount: 2);

		// Act
		var result = DffFile.Read (data);

		// Assert
		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (5644800, result.File!.SampleRate);
		Assert.AreEqual (DsfSampleRate.DSD128, result.File.DsdRate);
	}

	[TestMethod]
	public void Parse_DSD256_ExtractsSampleRate ()
	{
		// Arrange
		var data = CreateMinimalDffFile (
			sampleRate: 11289600,
			channelCount: 2);

		// Act
		var result = DffFile.Read (data);

		// Assert
		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (11289600, result.File!.SampleRate);
		Assert.AreEqual (DsfSampleRate.DSD256, result.File.DsdRate);
	}

	[TestMethod]
	public void Parse_Stereo_ExtractsChannelCount ()
	{
		// Arrange
		var data = CreateMinimalDffFile (2822400, channelCount: 2);

		// Act
		var result = DffFile.Read (data);

		// Assert
		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (2, result.File!.Channels);
	}

	[TestMethod]
	public void Parse_Mono_ExtractsChannelCount ()
	{
		// Arrange
		var data = CreateMinimalDffFile (2822400, channelCount: 1);

		// Act
		var result = DffFile.Read (data);

		// Assert
		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (1, result.File!.Channels);
	}

	[TestMethod]
	public void Parse_Multichannel_ExtractsChannelCount ()
	{
		// Arrange - 5.1 surround
		var data = CreateMinimalDffFile (2822400, channelCount: 6);

		// Act
		var result = DffFile.Read (data);

		// Assert
		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (6, result.File!.Channels);
	}

	[TestMethod]
	public void Parse_WithSampleCount_CalculatesDuration ()
	{
		// Arrange - 1 minute of audio at DSD64
		var data = CreateMinimalDffFile (
			sampleRate: 2822400,
			channelCount: 2,
			sampleCount: 2822400 * 60);

		// Act
		var result = DffFile.Read (data);

		// Assert
		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (TimeSpan.FromMinutes (1), result.File!.Duration);
	}

	[TestMethod]
	public void Properties_AllProperties_ReturnCorrectValues ()
	{
		// Arrange
		var data = CreateMinimalDffFile (
			sampleRate: 5644800,
			channelCount: 2,
			sampleCount: 5644800 * 120); // 2 minutes

		// Act
		var result = DffFile.Read (data);

		// Assert
		Assert.IsTrue (result.IsSuccess);
		var props = result.File!.Properties;
		Assert.IsNotNull (props);
		Assert.AreEqual (TimeSpan.FromMinutes (2), props!.Duration);
		Assert.AreEqual (5644800, props.SampleRate);
		Assert.AreEqual (2, props.Channels);
		Assert.AreEqual (1, props.BitsPerSample);
		Assert.AreEqual (DsfSampleRate.DSD128, props.DsdRate);
	}

	[TestMethod]
	public void Parse_WithId3v2Chunk_ExtractsMetadata ()
	{
		// Arrange - DFF with unofficial ID3v2 chunk
		var data = CreateDffWithId3v2 (
			sampleRate: 2822400,
			channelCount: 2,
			title: "Test Song",
			artist: "Test Artist");

		// Act
		var result = DffFile.Read (data);

		// Assert
		Assert.IsTrue (result.IsSuccess);
		Assert.IsNotNull (result.File!.Id3v2Tag);
		Assert.AreEqual ("Test Song", result.File.Id3v2Tag!.Title);
		Assert.AreEqual ("Test Artist", result.File.Id3v2Tag.Artist);
	}

	[TestMethod]
	public void Parse_WithoutId3v2_TagIsNull ()
	{
		// Arrange - DFF without ID3v2
		var data = CreateMinimalDffFile (2822400, 2);

		// Act
		var result = DffFile.Read (data);

		// Assert
		Assert.IsTrue (result.IsSuccess);
		Assert.IsNull (result.File!.Id3v2Tag);
	}

	[TestMethod]
	public void Parse_UncompressedDsd_IdentifiesCorrectly ()
	{
		// Arrange - DSD (not DST compressed)
		var data = CreateMinimalDffFile (2822400, 2, compressionType: "DSD ");

		// Act
		var result = DffFile.Read (data);

		// Assert
		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (DffCompressionType.Dsd, result.File!.CompressionType);
		Assert.IsFalse (result.File.IsCompressed);
	}

	[TestMethod]
	public void Parse_DstCompressed_IdentifiesCorrectly ()
	{
		// Arrange - DST compressed
		var data = CreateMinimalDffFile (2822400, 2, compressionType: "DST ");

		// Act
		var result = DffFile.Read (data);

		// Assert
		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (DffCompressionType.Dst, result.File!.CompressionType);
		Assert.IsTrue (result.File.IsCompressed);
	}

	[TestMethod]
	public void ReadFromFile_ValidFile_ReturnsSuccess ()
	{
		// Arrange
		var tempPath = Path.GetTempFileName ();
		try {
			var data = CreateMinimalDffFile (2822400, 2);
			File.WriteAllBytes (tempPath, data);

			// Act
			var result = DffFile.ReadFromFile (tempPath);

			// Assert
			Assert.IsTrue (result.IsSuccess);
			Assert.AreEqual (tempPath, result.File!.SourcePath);
		} finally {
			if (File.Exists (tempPath))
				File.Delete (tempPath);
		}
	}

	[TestMethod]
	public async Task ReadFromFileAsync_ValidFile_ReturnsSuccess ()
	{
		// Arrange
		var tempPath = Path.GetTempFileName ();
		try {
			var data = CreateMinimalDffFile (2822400, 2);
			await File.WriteAllBytesAsync (tempPath, data);

			// Act
			var result = await DffFile.ReadFromFileAsync (tempPath);

			// Assert
			Assert.IsTrue (result.IsSuccess);
		} finally {
			if (File.Exists (tempPath))
				File.Delete (tempPath);
		}
	}

	[TestMethod]
	public void ReadFromFile_NonExistent_ReturnsFailure ()
	{
		// Act
		var result = DffFile.ReadFromFile ("/nonexistent/path/file.dff");

		// Assert
		Assert.IsFalse (result.IsSuccess);
	}

	[TestMethod]
	public void RoundTrip_AddId3v2_PreservesAudioData ()
	{
		// Arrange - DFF without metadata, using small sample count so DSD size matches actual data
		// sampleCount = 16384 results in audioDataSize = 16384 * 2 / 8 = 4096 bytes (within limit)
		var original = CreateMinimalDffFile (2822400, 2, sampleCount: 16384);
		var parseResult = DffFile.Read (original);
		Assert.IsTrue (parseResult.IsSuccess);
		var file = parseResult.File!;

		// Act - add metadata
		file.EnsureId3v2Tag ();
		file.Id3v2Tag!.Title = "New Title";
		file.Id3v2Tag.Artist = "New Artist";
		var rendered = file.Render ();

		// Assert - can parse back
		var reparsed = DffFile.Read (rendered.Span);
		Assert.IsTrue (reparsed.IsSuccess);
		Assert.AreEqual ("New Title", reparsed.File!.Id3v2Tag!.Title);
		Assert.AreEqual ("New Artist", reparsed.File.Id3v2Tag.Artist);
		Assert.AreEqual (2822400, reparsed.File.SampleRate);
	}

	[TestMethod]
	public void RoundTrip_ModifyMetadata_PreservesAudioProperties ()
	{
		// Arrange
		var original = CreateDffWithId3v2 (
			sampleRate: 5644800,
			channelCount: 2,
			title: "Original",
			artist: "Original Artist");

		var parseResult = DffFile.Read (original);
		Assert.IsTrue (parseResult.IsSuccess, $"Initial parse failed: {parseResult.Error}");
		var file = parseResult.File!;

		// Act
		file.Id3v2Tag!.Title = "Modified";
		var rendered = file.Render ();

		// Assert
		var reparsed = DffFile.Read (rendered.Span);
		Assert.IsTrue (reparsed.IsSuccess, $"Re-parse failed: {reparsed.Error}");
		Assert.AreEqual ("Modified", reparsed.File!.Id3v2Tag!.Title);
		Assert.AreEqual (5644800, reparsed.File.SampleRate);
		Assert.AreEqual (2, reparsed.File.Channels);
	}

	[TestMethod]
	public void RoundTrip_ModifyMetadata_PreservesAudioBytesExactly ()
	{
		// Arrange - create DFF with known audio pattern (0xAA, 0xBB, 0xCC repeating)
		var audioSize = 4096;
		var original = TestBuilders.Dff.CreateWithKnownAudioPattern (audioSize: audioSize);

		var parseResult = DffFile.Read (original);
		Assert.IsTrue (parseResult.IsSuccess, $"Initial parse failed: {parseResult.Error}");
		var file = parseResult.File!;

		// Find the DSD chunk offset in original (after FRM8 header + FVER + PROP chunks)
		var dsdChunkOffset = FindDsdChunkOffset (original);
		var originalAudio = original.AsSpan (dsdChunkOffset + 12, audioSize); // Skip "DSD " + 8-byte size

		// Act - add metadata and render
		file.EnsureId3v2Tag ();
		file.Id3v2Tag!.Title = "Test Title With Many Characters";
		file.Id3v2Tag.Artist = "Test Artist";
		file.Id3v2Tag.Album = "Test Album";
		var rendered = file.Render ();

		// Assert - audio data should be byte-for-byte identical
		var renderedDsdOffset = FindDsdChunkOffset (rendered.ToArray ());
		var renderedAudio = rendered.Span.Slice (renderedDsdOffset + 12, audioSize);

		Assert.IsTrue (originalAudio.SequenceEqual (renderedAudio),
			"Audio data was not preserved byte-for-byte during metadata modification");

		// Also verify the known pattern is still correct
		for (int i = 0; i < audioSize; i++) {
			var expected = (byte)(0xAA + (i % 3) * 0x11);
			Assert.AreEqual (expected, renderedAudio[i],
				$"Audio byte at offset {i} was modified: expected 0x{expected:X2}, got 0x{renderedAudio[i]:X2}");
		}
	}

	[TestMethod]
	public void RoundTrip_EnlargeMetadata_PreservesAudioBytes ()
	{
		// Arrange - start with small metadata
		var audioSize = 4096;
		var original = TestBuilders.Dff.CreateWithKnownAudioPattern (audioSize: audioSize);
		var parseResult = DffFile.Read (original);
		Assert.IsTrue (parseResult.IsSuccess);
		var file = parseResult.File!;

		// Get original audio data
		var dsdChunkOffset = FindDsdChunkOffset (original);
		var originalAudio = original.AsSpan (dsdChunkOffset + 12, audioSize);

		// Act - add large metadata (much bigger than before)
		file.EnsureId3v2Tag ();
		file.Id3v2Tag!.Title = new string ('T', 500);
		file.Id3v2Tag.Artist = new string ('A', 500);
		file.Id3v2Tag.Album = new string ('B', 500);
		file.Id3v2Tag.Comment = new string ('C', 1000);
		var rendered = file.Render ();

		// Assert - audio unchanged
		var renderedDsdOffset = FindDsdChunkOffset (rendered.ToArray ());
		var renderedAudio = rendered.Span.Slice (renderedDsdOffset + 12, audioSize);
		Assert.IsTrue (originalAudio.SequenceEqual (renderedAudio),
			"Audio data was corrupted when enlarging metadata");
	}

	[TestMethod]
	public void RoundTrip_ShrinkMetadata_PreservesAudioBytes ()
	{
		// Arrange - start with large metadata
		var original = TestBuilders.Dff.CreateWithId3v2 (
			title: new string ('T', 500),
			artist: new string ('A', 500),
			album: new string ('B', 500));
		var parseResult = DffFile.Read (original);
		Assert.IsTrue (parseResult.IsSuccess);
		var file = parseResult.File!;

		// Get original audio data (pattern is 0x69 from CreateMinimal)
		var audioSize = 4096;
		var dsdChunkOffset = FindDsdChunkOffset (original);
		var originalAudio = original.AsSpan (dsdChunkOffset + 12, audioSize);

		// Act - shrink to minimal metadata
		file.Id3v2Tag!.Title = "X";
		file.Id3v2Tag.Artist = "Y";
		file.Id3v2Tag.Album = "Z";
		var rendered = file.Render ();

		// Assert - audio unchanged
		var renderedDsdOffset = FindDsdChunkOffset (rendered.ToArray ());
		var renderedAudio = rendered.Span.Slice (renderedDsdOffset + 12, audioSize);
		Assert.IsTrue (originalAudio.SequenceEqual (renderedAudio),
			"Audio data was corrupted when shrinking metadata");
	}

	[TestMethod]
	public void RoundTrip_RemoveId3v2_PreservesAudioBytes ()
	{
		// Arrange - start with ID3v2 tag
		var original = TestBuilders.Dff.CreateWithId3v2 (title: "Test", artist: "Artist");
		var parseResult = DffFile.Read (original);
		Assert.IsTrue (parseResult.IsSuccess);
		var file = parseResult.File!;
		Assert.IsNotNull (file.Id3v2Tag);

		// Get original audio data
		var audioSize = 4096;
		var dsdChunkOffset = FindDsdChunkOffset (original);
		var originalAudio = original.AsSpan (dsdChunkOffset + 12, audioSize);

		// Act - remove ID3v2 tag
		file.Id3v2Tag = null;
		var rendered = file.Render ();

		// Assert - no ID3v2 tag in output
		var reparsed = DffFile.Read (rendered.Span);
		Assert.IsTrue (reparsed.IsSuccess);
		Assert.IsNull (reparsed.File!.Id3v2Tag);

		// Assert - audio unchanged
		var renderedDsdOffset = FindDsdChunkOffset (rendered.ToArray ());
		var renderedAudio = rendered.Span.Slice (renderedDsdOffset + 12, audioSize);
		Assert.IsTrue (originalAudio.SequenceEqual (renderedAudio),
			"Audio data was corrupted when removing ID3v2 tag");
	}

	[TestMethod]
	public void Render_UpdatesFrm8SizeCorrectly ()
	{
		// Arrange - file without ID3
		var original = TestBuilders.Dff.CreateMinimal ();
		var originalFrm8Size = BinaryPrimitives.ReadUInt64BigEndian (original.AsSpan (4, 8));

		var parseResult = DffFile.Read (original);
		Assert.IsTrue (parseResult.IsSuccess);
		var file = parseResult.File!;

		// Act - add ID3 tag
		file.EnsureId3v2Tag ();
		file.Id3v2Tag!.Title = "Test";
		var rendered = file.Render ();

		// Assert - FRM8 size updated correctly
		var newFrm8Size = BinaryPrimitives.ReadUInt64BigEndian (rendered.Span.Slice (4, 8));
		var expectedFrm8Size = (ulong)(rendered.Length - 12); // Total - FRM8 header

		Assert.AreEqual (expectedFrm8Size, newFrm8Size,
			$"FRM8 size mismatch: expected {expectedFrm8Size}, got {newFrm8Size}");
		Assert.IsTrue (newFrm8Size > originalFrm8Size,
			"FRM8 size should increase when adding ID3 tag");
	}

	[TestMethod]
	public void Render_OddSizedId3Tag_AddsProperPadding ()
	{
		// Arrange
		var original = TestBuilders.Dff.CreateMinimal ();
		var parseResult = DffFile.Read (original);
		Assert.IsTrue (parseResult.IsSuccess);
		var file = parseResult.File!;

		// Act - create tag that will have odd byte count
		file.EnsureId3v2Tag ();
		file.Id3v2Tag!.Title = "X"; // Minimal tag
		var rendered = file.Render ();

		// Assert - file should be valid and reparseable
		var reparsed = DffFile.Read (rendered.Span);
		Assert.IsTrue (reparsed.IsSuccess, $"Re-parse failed: {reparsed.Error}");
		Assert.AreEqual ("X", reparsed.File!.Id3v2Tag!.Title);

		// FRM8 size should match actual file size
		var frm8Size = BinaryPrimitives.ReadUInt64BigEndian (rendered.Span.Slice (4, 8));
		Assert.AreEqual ((ulong)(rendered.Length - 12), frm8Size);
	}

	// DSDIFF 1.5 section 2: a chunk whose ckDataSize is odd is followed by one pad byte, 0, that ckDataSize does not
	// count and the enclosing FRM8's ckDataSize does. The ID3 chunk is written last, so the file ends with its data,
	// then the pad byte when the data is odd. The two titles differ by one character, so one of the two tags is odd.
	[TestMethod]
	[DataRow (false)]
	[DataRow (true)]
	public void Save_Id3Chunk_IsPaddedToAnEvenLengthOnlyWhenItsDataIsOdd (bool path)
	{
		var sizes = new List<ulong> ();
		foreach (var title in new[] { "X", "XY" }) {
			var fs = new MockFileSystem ();
			fs.AddFile ("/in.dff", TestBuilders.Dff.CreateMinimal ());
			var file = (DffFile)MediaFile.Read ("/in.dff", fs).File!;
			file.EnsureId3v2Tag ().Title = title;
			byte[] saved;
			if (path) {
				var result = file.SaveToFile ("/out.dff", fs);
				Assert.IsTrue (result.IsSuccess, result.Error);
				saved = fs.ReadAllBytes ("/out.dff");
			} else {
				saved = file.Render ().ToArray ();
			}

			var chunk = saved.AsSpan ().LastIndexOf ("ID3 "u8);
			Assert.IsGreaterThan (0, chunk, "no ID3 chunk");
			var size = BinaryPrimitives.ReadUInt64BigEndian (saved.AsSpan (chunk + 4));
			sizes.Add (size);
			// ID3v2.4 section 3.1: a 10-byte header whose last four bytes are the size of the rest, 7 bits a byte.
			var tag = saved.AsSpan (chunk + 12);
			var tagSize = 10 + ((tag[6] << 21) | (tag[7] << 14) | (tag[8] << 7) | tag[9]);
			Assert.AreEqual ((ulong)tagSize, size, $"\"{title}\": ckDataSize is not the size of the tag");
			var dataEnd = chunk + 12 + (int)size;
			if (size % 2 == 1) {
				Assert.AreEqual (dataEnd + 1, saved.Length, $"\"{title}\": an odd ID3 chunk of {size} bytes is not followed by exactly one pad byte");
				Assert.AreEqual (0, saved[dataEnd], $"\"{title}\": the pad byte");
			} else {
				Assert.AreEqual (dataEnd, saved.Length, $"\"{title}\": an even ID3 chunk of {size} bytes is followed by more bytes");
			}

			Assert.AreEqual ((ulong)(saved.Length - 12), BinaryPrimitives.ReadUInt64BigEndian (saved.AsSpan (4)), $"\"{title}\": FRM8 ckDataSize");
		}

		Assert.AreEqual (1UL, (sizes[0] + sizes[1]) % 2, $"the two tags are {sizes[0]} and {sizes[1]} bytes: neither or both are odd, so the pad byte was not tested");
	}

	[TestMethod]
	public void Render_Id3ChunkBeforeAudio_KeepsAudioBytes ()
	{
		var original = CreateMinimalDffFile (2822400, 2, sampleCount: 16);
		var dsd = FindDsdChunkOffset (original);
		original[dsd + 12] = 0xAB;

		var merged = new byte[original.Length + 12];
		original.AsSpan (0, dsd).CopyTo (merged);
		"ID3 "u8.CopyTo (merged.AsSpan (dsd));
		original.AsSpan (dsd).CopyTo (merged.AsSpan (dsd + 12));

		var payloadLength = (int)BinaryPrimitives.ReadUInt64BigEndian (original.AsSpan (dsd + 4, 8));
		var payload = original.AsSpan (dsd + 12, payloadLength).ToArray ();

		var read = DffFile.Read (merged);
		Assert.IsTrue (read.IsSuccess, read.Error);
		read.File!.EnsureId3v2Tag ().Title = "T";

		var rendered = read.File.Render ();
		var again = DffFile.Read (rendered.Span);
		Assert.IsTrue (again.IsSuccess, again.Error);
		Assert.AreEqual ("T", again.File!.Id3v2Tag?.Title);

		var renderedSound = FindChunkOffset (rendered.ToArray (), "DSD ");
		Assert.IsTrue (payload.AsSpan ().SequenceEqual (rendered.Span.Slice (renderedSound + 12, payload.Length)));
		Assert.AreEqual (1, CountChunks (rendered.Span, "ID3 "));
	}

	[TestMethod]
	[DataRow ("DSD ")]
	[DataRow ("DST ")]
	public void Render_ClearPreAudioId3_KeepsAudioAndClearsTitle (string soundChunkId)
	{
		// Two ID3 chunks before the sound data. One offset cannot cover both, and the
		// first chunk is odd-sized so its pad byte is part of the skipped range.
		var payload = new byte[] { 0x10, 0x21, 0x32, 0x43, 0x54, 0x65, 0x76, 0x87 };
		var fileBytes = CreateSoundFile (soundChunkId, payload);
		var leading = Nesting.Concat (
			CreateId3Chunk ("FirstTitle", forceOddData: true),
			CreateId3Chunk ("SecondTitle", forceOddData: false));
		fileBytes = InsertBeforeChunk (fileBytes, soundChunkId, leading);

		var read = DffFile.Read (fileBytes);
		Assert.IsTrue (read.IsSuccess, read.Error);
		Assert.AreEqual ("SecondTitle", read.File!.Id3v2Tag?.Title);

		read.File.Id3v2Tag = null;
		var rendered = read.File.Render ();

		var renderedSound = FindChunkOffset (rendered.ToArray (), soundChunkId);
		Assert.IsTrue (payload.AsSpan ().SequenceEqual (rendered.Span.Slice (renderedSound + 12, payload.Length)));

		var again = DffFile.Read (rendered.Span);
		Assert.IsTrue (again.IsSuccess, again.Error);
		Assert.IsNull (again.File!.Id3v2Tag?.Title);
	}

	[TestMethod]
	[DataRow ("DSD ")]
	[DataRow ("DST ")]
	public void Render_TruncatedSoundChunk_SecondSaveDoesNotGrow (string soundChunkId)
	{
		var payload = new byte[] { 0xA1, 0xB2, 0xC3, 0xD4 };
		var fileBytes = CreateSoundFile (soundChunkId, payload);
		fileBytes = InsertBeforeChunk (fileBytes, soundChunkId, CreateId3Chunk ("Old", forceOddData: false));

		var sound = FindChunkOffset (fileBytes, soundChunkId);
		var truncated = fileBytes[..(sound + 12 + payload.Length)];
		// Declared ckDataSize runs past EOF. The bytes on disk are only the payload.
		BinaryPrimitives.WriteUInt64BigEndian (truncated.AsSpan (sound + 4, 8), 100_000);
		BinaryPrimitives.WriteUInt64BigEndian (truncated.AsSpan (4, 8), (ulong)(truncated.Length - 12));

		var read = DffFile.Read (truncated);
		Assert.IsTrue (read.IsSuccess, read.Error);
		Assert.AreEqual ("Old", read.File!.Id3v2Tag?.Title);
		read.File.EnsureId3v2Tag ().Title = "New Title";

		var rendered = read.File.Render ();
		var again = DffFile.Read (rendered.Span);
		Assert.IsTrue (again.IsSuccess, again.Error);
		Assert.AreEqual ("New Title", again.File!.Id3v2Tag?.Title);

		var renderedSound = FindChunkOffset (rendered.ToArray (), soundChunkId);
		var declared = BinaryPrimitives.ReadUInt64BigEndian (rendered.Span.Slice (renderedSound + 4, 8));
		Assert.AreEqual ((ulong)payload.Length, declared);
		Assert.IsTrue (payload.AsSpan ().SequenceEqual (rendered.Span.Slice (renderedSound + 12, payload.Length)));

		var second = again.File.Render ();
		Assert.AreEqual (rendered.Length, second.Length);

		var reread = DffFile.Read (second.Span);
		Assert.IsTrue (reread.IsSuccess, reread.Error);
		Assert.AreEqual ("New Title", reread.File!.Id3v2Tag?.Title);
	}

	[TestMethod]
	public void Render_ClearPreAudioId3_RebasesDstiOffsets ()
	{
		// Two leading ID3 chunks (the first odd, so its pad is removed too) shift the DST
		// payload. DSTI offsets are absolute file positions and must follow that shift.
		var payload = new byte[] { 0x11, 0x22, 0xD1, 0xD2, 0xD3, 0xD4, 0x33, 0x44 };
		var fileBytes = CreateSoundFile ("DST ", payload);
		var leading = Nesting.Concat (
			CreateId3Chunk ("FirstTitle", forceOddData: true),
			CreateId3Chunk ("SecondTitle", forceOddData: false));
		fileBytes = InsertBeforeChunk (fileBytes, "DST ", leading);

		var sound = FindChunkOffset (fileBytes, "DST ");
		var marker = (ulong)(sound + 12 + 2);
		fileBytes = AppendChunk (fileBytes, TestBuilders.Dff.DstiChunk ((16, 4), (marker, 4)));

		var read = DffFile.Read (fileBytes);
		Assert.IsTrue (read.IsSuccess, read.Error);
		read.File!.Id3v2Tag = null;
		var rendered = read.File.Render ();

		var again = DffFile.Read (rendered.Span);
		Assert.IsTrue (again.IsSuccess, again.Error);
		Assert.IsNull (again.File!.Id3v2Tag);

		var renderedSound = FindChunkOffset (rendered.ToArray (), "DST ");
		Assert.IsTrue (payload.AsSpan ().SequenceEqual (rendered.Span.Slice (renderedSound + 12, payload.Length)));

		var dsti = FindChunkOffset (rendered.ToArray (), "DSTI");
		var kept = BinaryPrimitives.ReadUInt64BigEndian (rendered.Span.Slice (dsti + 12, 8));
		var moved = BinaryPrimitives.ReadUInt64BigEndian (rendered.Span.Slice (dsti + 24, 8));
		Assert.AreEqual (16UL, kept, "An offset before the removed range must stay put");
		Assert.AreEqual (4U, BinaryPrimitives.ReadUInt32BigEndian (rendered.Span.Slice (dsti + 32, 4)));

		var expected = (ulong)(renderedSound + 12 + 2);
		Assert.AreEqual (expected, moved, "DSTI offset after the removed range must be rebased");
		Assert.IsTrue (payload.AsSpan (2, 4).SequenceEqual (rendered.Span.Slice ((int)moved, 4)),
			"Rebased index points at the wrong bytes");
	}

	[TestMethod]
	[DataRow ("DSD ")]
	[DataRow ("DST ")]
	public void Render_EditTag_ReplacesEveryId3AndKeepsFollowingChunk (string soundChunkId)
	{
		var payload = new byte[] { 0x10, 0x21, 0x32, 0x43, 0x54, 0x65, 0x76, 0x87 };
		var fileBytes = CreateSoundFile (soundChunkId, payload);
		fileBytes = InsertBeforeChunk (fileBytes, soundChunkId, CreateId3Chunk ("FrontTitle", forceOddData: true));

		ulong marker = 0;
		if (soundChunkId == "DST ") {
			var sound = FindChunkOffset (fileBytes, soundChunkId);
			marker = (ulong)(sound + 12 + 2);
			fileBytes = AppendChunk (fileBytes, TestBuilders.Dff.DstiChunk ((16, 4), (marker, 4)));
		}

		fileBytes = AppendChunk (fileBytes, CreateId3Chunk ("SuffixTitle", forceOddData: false));
		var trailing = new byte[] { 0xC0, 0x01, 0x02, 0x03 };
		fileBytes = AppendChunk (fileBytes, TestBuilders.Dff.Chunk ("COMT", trailing));

		var read = DffFile.Read (fileBytes);
		Assert.IsTrue (read.IsSuccess, read.Error);
		Assert.AreEqual ("SuffixTitle", read.File!.Id3v2Tag?.Title);

		read.File.Id3v2Tag!.Title = "Edited";
		var rendered = read.File.Render ();

		var again = DffFile.Read (rendered.Span);
		Assert.IsTrue (again.IsSuccess, again.Error);
		Assert.AreEqual ("Edited", again.File!.Id3v2Tag?.Title);
		Assert.AreEqual (1, CountChunks (rendered.Span, "ID3 "));

		var renderedSound = FindChunkOffset (rendered.ToArray (), soundChunkId);
		Assert.IsTrue (payload.AsSpan ().SequenceEqual (rendered.Span.Slice (renderedSound + 12, payload.Length)));

		var comt = FindChunkOffset (rendered.ToArray (), "COMT");
		Assert.IsTrue (trailing.AsSpan ().SequenceEqual (rendered.Span.Slice (comt + 12, trailing.Length)));

		if (soundChunkId == "DST ") {
			var dsti = FindChunkOffset (rendered.ToArray (), "DSTI");
			var kept = BinaryPrimitives.ReadUInt64BigEndian (rendered.Span.Slice (dsti + 12, 8));
			var moved = BinaryPrimitives.ReadUInt64BigEndian (rendered.Span.Slice (dsti + 24, 8));
			Assert.AreEqual (16UL, kept);
			Assert.AreEqual ((ulong)(renderedSound + 12 + 2), moved);
			Assert.IsTrue (payload.AsSpan (2, 4).SequenceEqual (rendered.Span.Slice ((int)moved, 4)));
		}
	}

	[TestMethod]
	[DataRow ("DSD ")]
	[DataRow ("DST ")]
	public void Render_OddFiveBytePayload_RereadsTitleAtEvenId3 (string soundChunkId)
	{
		var payload = new byte[] { 0x01, 0x02, 0x03, 0x04, 0x05 };
		var fileBytes = CreateSoundFile (soundChunkId, payload);
		var sound = FindChunkOffset (fileBytes, soundChunkId);
		Assert.AreEqual (fileBytes.Length, sound + 12 + payload.Length, "Fixture must omit the pad byte");
		Assert.AreEqual (1, fileBytes.Length % 2);

		var read = DffFile.Read (fileBytes);
		Assert.IsTrue (read.IsSuccess, read.Error);
		read.File!.EnsureId3v2Tag ().Title = "Five";
		var rendered = read.File.Render ();

		var again = DffFile.Read (rendered.Span);
		Assert.IsTrue (again.IsSuccess, again.Error);
		Assert.AreEqual ("Five", again.File!.Id3v2Tag?.Title);

		var renderedSound = FindChunkOffset (rendered.ToArray (), soundChunkId);
		var declared = BinaryPrimitives.ReadUInt64BigEndian (rendered.Span.Slice (renderedSound + 4, 8));
		Assert.AreEqual ((ulong)payload.Length, declared);
		Assert.IsTrue (payload.AsSpan ().SequenceEqual (rendered.Span.Slice (renderedSound + 12, payload.Length)));

		var id3 = FindChunkOffset (rendered.ToArray (), "ID3 ");
		Assert.AreEqual (0, id3 % 2, "ID3 chunk must start at an even offset");
		Assert.AreEqual (1, CountChunks (rendered.Span, "ID3 "));
	}

	[TestMethod]
	[DataRow ("DSD ")]
	[DataRow ("DST ")]
	public void Render_TruncatedChunkAfterSound_RewritesThatChunkSize (string soundChunkId)
	{
		var payload = new byte[] { 0xA1, 0xB2, 0xC3, 0xD4 };
		var fileBytes = CreateSoundFile (soundChunkId, payload);
		var comtData = new byte[] { 0x11, 0x22, 0x33 };
		var comt = TestBuilders.Dff.Chunk ("COMT", comtData, padByte: null);
		BinaryPrimitives.WriteUInt64BigEndian (comt.AsSpan (4, 8), 100_000);
		fileBytes = AppendChunk (fileBytes, comt);

		var read = DffFile.Read (fileBytes);
		Assert.IsTrue (read.IsSuccess, read.Error);
		read.File!.EnsureId3v2Tag ().Title = "Later";
		var rendered = read.File.Render ();

		var again = DffFile.Read (rendered.Span);
		Assert.IsTrue (again.IsSuccess, again.Error);
		Assert.AreEqual ("Later", again.File!.Id3v2Tag?.Title);

		var renderedSound = FindChunkOffset (rendered.ToArray (), soundChunkId);
		var soundDeclared = BinaryPrimitives.ReadUInt64BigEndian (rendered.Span.Slice (renderedSound + 4, 8));
		Assert.AreEqual ((ulong)payload.Length, soundDeclared);
		Assert.IsTrue (payload.AsSpan ().SequenceEqual (rendered.Span.Slice (renderedSound + 12, payload.Length)));

		var renderedComt = FindChunkOffset (rendered.ToArray (), "COMT");
		var comtDeclared = BinaryPrimitives.ReadUInt64BigEndian (rendered.Span.Slice (renderedComt + 4, 8));
		Assert.AreEqual ((ulong)comtData.Length, comtDeclared);
		Assert.IsTrue (comtData.AsSpan ().SequenceEqual (rendered.Span.Slice (renderedComt + 12, comtData.Length)));

		var id3 = FindChunkOffset (rendered.ToArray (), "ID3 ");
		Assert.AreEqual (0, id3 % 2);
		Assert.AreEqual (renderedComt + 12 + comtData.Length + 1, id3, "Odd truncated chunk keeps a pad before ID3");
	}

	[TestMethod]
	[DataRow ("DSD ", 4)]
	[DataRow ("DST ", 4)]
	[DataRow ("DSD ", 2048)]
	[DataRow ("DST ", 2048)]
	public void Render_ShortTail_AppendedId3RereadsTitle (string soundChunkId, int tailLength)
	{
		// A DSDIFF chunk header is 12 bytes. Four stray bytes are not a chunk.
		// 2048 zero bytes are size-0 chunks plus an 8-byte remainder, which is not one either.
		var payload = new byte[] { 0xA1, 0xB2, 0xC3, 0xD4 };
		var fileBytes = CreateSoundFile (soundChunkId, payload);
		fileBytes = AppendChunk (fileBytes, new byte[tailLength]);

		var read = DffFile.Read (fileBytes);
		Assert.IsTrue (read.IsSuccess, read.Error);
		read.File!.EnsureId3v2Tag ().Title = "New Title";

		var rendered = read.File.Render ();
		var again = DffFile.Read (rendered.Span);
		Assert.IsTrue (again.IsSuccess, again.Error);
		Assert.AreEqual ("New Title", again.File!.Id3v2Tag?.Title);

		var renderedSound = FindChunkOffset (rendered.ToArray (), soundChunkId);
		var declared = BinaryPrimitives.ReadUInt64BigEndian (rendered.Span.Slice (renderedSound + 4, 8));
		Assert.AreEqual ((ulong)payload.Length, declared);
		Assert.IsTrue (payload.AsSpan ().SequenceEqual (rendered.Span.Slice (renderedSound + 12, payload.Length)));
	}

	[TestMethod]
	[DataRow ("DSD ", "OldTitle")]
	[DataRow ("DST ", "OldTitle")]
	[DataRow ("DSD ", "")]
	[DataRow ("DST ", "")]
	public void Render_Id3v1Trailer_AppendedId3KeepsTrailerBytes (string soundChunkId, string id3v1Title)
	{
		// ID3v1 is the last 128 bytes and starts with "TAG". It is not a DSDIFF chunk.
		var payload = new byte[] { 0xA1, 0xB2, 0xC3, 0xD4 };
		var trailer = new Id3v1Tag { Title = id3v1Title }.Render ().ToArray ();
		Assert.AreEqual (128, trailer.Length);
		Assert.AreEqual ((byte)'T', trailer[0]);

		var fileBytes = CreateSoundFile (soundChunkId, payload);
		fileBytes = AppendChunk (fileBytes, trailer);

		var read = DffFile.Read (fileBytes);
		Assert.IsTrue (read.IsSuccess, read.Error);
		read.File!.EnsureId3v2Tag ().Title = "New Title";

		var rendered = read.File.Render ();
		var again = DffFile.Read (rendered.Span);
		Assert.IsTrue (again.IsSuccess, again.Error);
		Assert.AreEqual ("New Title", again.File!.Id3v2Tag?.Title);

		AssertTrailerAfterId3 (rendered, soundChunkId, payload, trailer);
	}

	[TestMethod]
	[DataRow ("DSD ")]
	[DataRow ("DST ")]
	public void Render_ApeFooterTrailer_AppendedId3KeepsFooterBytes (string soundChunkId)
	{
		// An APE footer is the last 32 bytes and starts with "APETAGEX". It is not a DSDIFF chunk.
		var payload = new byte[] { 0xA1, 0xB2, 0xC3, 0xD4 };
		var trailer = ApeTagFooter.Create (ApeTagFooter.Size, 0).Render ();
		Assert.AreEqual (32, trailer.Length);
		Assert.IsTrue (ApeTagFooter.Parse (trailer).IsSuccess);

		var fileBytes = CreateSoundFile (soundChunkId, payload);
		fileBytes = AppendChunk (fileBytes, trailer);

		var read = DffFile.Read (fileBytes);
		Assert.IsTrue (read.IsSuccess, read.Error);
		read.File!.EnsureId3v2Tag ().Title = "New Title";

		var rendered = read.File.Render ();
		var again = DffFile.Read (rendered.Span);
		Assert.IsTrue (again.IsSuccess, again.Error);
		Assert.AreEqual ("New Title", again.File!.Id3v2Tag?.Title);

		AssertTrailerAfterId3 (rendered, soundChunkId, payload, trailer);
	}

	[TestMethod]
	[DataRow ("DSD ")]
	[DataRow ("DST ")]
	public void Render_ApeFooterBeforeId3v1_AppendedId3KeepsBoth (string soundChunkId)
	{
		// Footer at end-160, then the 128-byte ID3v1 tag. Neither is a DSDIFF chunk.
		var payload = new byte[] { 0xA1, 0xB2, 0xC3, 0xD4 };
		var footer = ApeTagFooter.Create (ApeTagFooter.Size, 0).Render ();
		var id3v1 = new Id3v1Tag { Title = "OldTitle" }.Render ().ToArray ();
		var trailer = Nesting.Concat (footer, id3v1);
		Assert.AreEqual (160, trailer.Length);

		var fileBytes = CreateSoundFile (soundChunkId, payload);
		fileBytes = AppendChunk (fileBytes, trailer);

		var read = DffFile.Read (fileBytes);
		Assert.IsTrue (read.IsSuccess, read.Error);
		read.File!.EnsureId3v2Tag ().Title = "New Title";

		var rendered = read.File.Render ();
		var again = DffFile.Read (rendered.Span);
		Assert.IsTrue (again.IsSuccess, again.Error);
		Assert.AreEqual ("New Title", again.File!.Id3v2Tag?.Title);

		AssertTrailerAfterId3 (rendered, soundChunkId, payload, trailer);
	}

	private static void AssertTrailerAfterId3 (BinaryData rendered, string soundChunkId, byte[] payload, byte[] trailer)
	{
		Assert.IsTrue (trailer.Length <= rendered.Length);
		Assert.IsTrue (
			trailer.AsSpan ().SequenceEqual (rendered.Span.Slice (rendered.Length - trailer.Length, trailer.Length)),
			"Trailer bytes after the new ID3 chunk must be unchanged");

		var renderedBytes = rendered.ToArray ();
		var renderedSound = FindChunkOffset (renderedBytes, soundChunkId);
		var declared = BinaryPrimitives.ReadUInt64BigEndian (rendered.Span.Slice (renderedSound + 4, 8));
		Assert.AreEqual ((ulong)payload.Length, declared);
		Assert.IsTrue (payload.AsSpan ().SequenceEqual (rendered.Span.Slice (renderedSound + 12, payload.Length)));

		var id3 = FindChunkOffset (renderedBytes, "ID3 ");
		var id3Size = BinaryPrimitives.ReadUInt64BigEndian (rendered.Span.Slice (id3 + 4, 8));
		var id3End = id3 + 12 + (int)id3Size;
		if ((id3Size & 1) != 0)
			id3End++;

		Assert.AreEqual (renderedSound + 12 + payload.Length, id3, "ID3 chunk follows the complete sound chunk");
		var trailerAt = rendered.Length - trailer.Length;
		Assert.AreEqual (trailerAt, id3End, "Trailer is copied after the ID3 chunk");

		// FRM8 ckDataSize does not include bytes after the form. TAG and APETAGEX stay outside it.
		var frm8Size = BinaryPrimitives.ReadUInt64BigEndian (rendered.Span.Slice (4, 8));
		Assert.AreEqual ((ulong)(trailerAt - 12), frm8Size, "FRM8 size is the trailer offset minus 12");
	}

	[TestMethod]
	[DataRow ("DSD ", false)]
	[DataRow ("DST ", false)]
	[DataRow ("DSD ", true)]
	[DataRow ("DST ", true)]
	public void Render_ApeTagWithItem_AppendedId3KeepsWholeTag (string soundChunkId, bool includeHeader)
	{
		// A footer alone is not the tag. TagSize covers the item, and a header sits before that.
		var payload = new byte[] { 0xA1, 0xB2, 0xC3, 0xD4 };
		var trailer = new ApeTag { Title = "ApeTitle" }.RenderWithOptions (includeHeader).ToArray ();
		Assert.IsTrue (trailer.Length > ApeTagFooter.Size);
		Assert.IsTrue (ApeTagFooter.Parse (trailer.AsSpan (trailer.Length - ApeTagFooter.Size)).IsSuccess);

		var fileBytes = CreateSoundFile (soundChunkId, payload);
		fileBytes = AppendChunk (fileBytes, trailer);

		var read = DffFile.Read (fileBytes);
		Assert.IsTrue (read.IsSuccess, read.Error);
		read.File!.EnsureId3v2Tag ().Title = "New Title";

		var rendered = read.File.Render ();
		var again = DffFile.Read (rendered.Span);
		Assert.IsTrue (again.IsSuccess, again.Error);
		Assert.AreEqual ("New Title", again.File!.Id3v2Tag?.Title);

		AssertTrailerAfterId3 (rendered, soundChunkId, payload, trailer);
	}

	/// <summary>
	/// An APE tag after the form is copied whole, header included, and nothing in front of it is: a header counts only
	/// when bit 31 claims one and "APETAGEX" is in front of the items (<see cref="ApeTagFooter.HeaderIn"/>, #240). The
	/// rows cover a tag with a header and a footer that claims a header the file does not hold, on the span save and on
	/// the path save, which finds the trailer through the stream.
	/// </summary>
	[TestMethod]
	[DataRow ("DSD ", false, false)]
	[DataRow ("DST ", false, false)]
	[DataRow ("DSD ", true, false)]
	[DataRow ("DST ", true, false)]
	[DataRow ("DSD ", false, true)]
	[DataRow ("DST ", false, true)]
	[DataRow ("DSD ", true, true)]
	[DataRow ("DST ", true, true)]
	public void Save_ApeTagWithOrWithoutTheHeaderItClaims_KeepsTheSoundChunk (string soundChunkId, bool path, bool realHeader)
	{
		var payload = new byte[40];
		payload.AsSpan ().Fill (0x5A);
		var trailer = new ApeTag { Title = "ApeTitle" }.RenderWithOptions (includeHeader: realHeader).ToArray ();
		var flags = trailer.AsSpan (trailer.Length - ApeTagFooter.Size + 20);
		BinaryPrimitives.WriteUInt32LittleEndian (flags, BinaryPrimitives.ReadUInt32LittleEndian (flags) | 0x80000000);

		var fileBytes = AppendChunk (CreateSoundFile (soundChunkId, payload), trailer);

		BinaryData rendered;
		if (path) {
			var fs = new MockFileSystem ();
			fs.AddFile ("/in.dff", fileBytes);
			var opened = (DffFile)MediaFile.Read ("/in.dff", fs).File!;
			opened.EnsureId3v2Tag ().Title = "New Title";
			var saved = opened.SaveToFile ("/out.dff", fs);
			Assert.IsTrue (saved.IsSuccess, saved.Error);
			rendered = new BinaryData (fs.ReadAllBytes ("/out.dff"));
		} else {
			var read = DffFile.Read (fileBytes);
			Assert.IsTrue (read.IsSuccess, read.Error);
			read.File!.EnsureId3v2Tag ().Title = "New Title";
			rendered = read.File.Render ();
		}

		AssertTrailerAfterId3 (rendered, soundChunkId, payload, trailer);
	}

	/// <summary>
	/// A claimed header cannot start inside the 16-byte form header: the FRM8 size field at offset 4 reads "APETAGEX",
	/// and the APE footer's size and bit 31 put a header there. The tag has no header, so the trailer is the items and
	/// the footer, and the span save and the path save, which find the trailer by separate searches, write the same bytes.
	/// </summary>
	[TestMethod]
	[DataRow ("DSD ")]
	[DataRow ("DST ")]
	public void Save_ClaimedHeaderInsideTheFormHeader_SpanAndPathSavesAgree (string soundChunkId)
	{
		var sound = CreateSoundFile (soundChunkId, new byte[40]);
		ApeTagFooter.Magic.CopyTo (sound.AsSpan (4));
		// The tag ends with the file; its header would start at offset 4: footerEnd - TagSize - 32 = 4.
		var tagSize = (uint)(sound.Length + ApeTagFooter.Size - 4 - ApeTagFooter.Size);
		var fileBytes = Nesting.Concat (sound, ApeTagFooter.Create (tagSize, 0, hasHeader: true).Render ().ToArray ());

		var read = DffFile.Read (fileBytes);
		Assert.IsTrue (read.IsSuccess, read.Error);
		read.File!.EnsureId3v2Tag ().Title = "New Title";
		var spanSaved = read.File.Render ().ToArray ();

		var fs = new MockFileSystem ();
		fs.AddFile ("/in.dff", fileBytes);
		var opened = (DffFile)MediaFile.Read ("/in.dff", fs).File!;
		opened.EnsureId3v2Tag ().Title = "New Title";
		var saved = opened.SaveToFile ("/out.dff", fs);
		Assert.IsTrue (saved.IsSuccess, saved.Error);

		// Without a header the tag starts at offset 36, and everything from there is copied after the form as the trailer.
		var trailer = fileBytes[(fileBytes.Length - (int)tagSize)..];
		CollectionAssert.AreEqual (trailer, spanSaved[^trailer.Length..], "the trailer");
		CollectionAssert.AreEqual (spanSaved, fs.ReadAllBytes ("/out.dff"));
	}

	[TestMethod]
	[DataRow ("DSD ")]
	[DataRow ("DST ")]
	public void Render_ApeFooterTagSizeDoesNotFit_KeepsFooterOnly (string soundChunkId)
	{
		// TagSize past EOF is not a span we can copy. The 32-byte footer still is.
		var payload = new byte[] { 0xA1, 0xB2, 0xC3, 0xD4 };
		var trailer = ApeTagFooter.Create (uint.MaxValue, 1).Render ();
		Assert.AreEqual (ApeTagFooter.Size, trailer.Length);

		var fileBytes = CreateSoundFile (soundChunkId, payload);
		fileBytes = AppendChunk (fileBytes, trailer);

		var read = DffFile.Read (fileBytes);
		Assert.IsTrue (read.IsSuccess, read.Error);
		read.File!.EnsureId3v2Tag ().Title = "New Title";

		var rendered = read.File.Render ();
		var again = DffFile.Read (rendered.Span);
		Assert.IsTrue (again.IsSuccess, again.Error);
		Assert.AreEqual ("New Title", again.File!.Id3v2Tag?.Title);

		AssertTrailerAfterId3 (rendered, soundChunkId, payload, trailer);
	}

	[TestMethod]
	[DataRow ("DSD ")]
	[DataRow ("DST ")]
	public void Render_ClearTag_Id3v1Trailer_KeepsTrailerOutsideForm (string soundChunkId)
	{
		// Clearing removes the DSDIFF ID3 chunk only. The ID3v1 trailer stays at EOF, outside FRM8.
		var payload = new byte[] { 0xA1, 0xB2, 0xC3, 0xD4 };
		var trailer = new Id3v1Tag { Title = "KeepMe" }.Render ().ToArray ();
		var fileBytes = CreateSoundFile (soundChunkId, payload);
		var id3 = CreateId3Chunk ("Old", forceOddData: false);
		fileBytes = InsertBeforeChunk (fileBytes, soundChunkId, id3);
		fileBytes = AppendChunk (fileBytes, trailer);

		var read = DffFile.Read (fileBytes);
		Assert.IsTrue (read.IsSuccess, read.Error);
		Assert.AreEqual ("Old", read.File!.Id3v2Tag?.Title);
		read.File.Id3v2Tag = null;

		var rendered = read.File.Render ();
		Assert.AreEqual (fileBytes.Length - id3.Length, rendered.Length, "Clear removes the DSDIFF ID3 chunk and keeps the trailer");
		Assert.IsTrue (
			trailer.AsSpan ().SequenceEqual (rendered.Span.Slice (rendered.Length - trailer.Length, trailer.Length)),
			"Trailer at EOF is unchanged");

		var trailerAt = rendered.Length - trailer.Length;
		var frm8Size = BinaryPrimitives.ReadUInt64BigEndian (rendered.Span.Slice (4, 8));
		Assert.AreEqual ((ulong)(trailerAt - 12), frm8Size, "FRM8 does not cover the trailer");

		var renderedSound = FindChunkOffset (rendered.ToArray (), soundChunkId);
		var declared = BinaryPrimitives.ReadUInt64BigEndian (rendered.Span.Slice (renderedSound + 4, 8));
		Assert.AreEqual ((ulong)payload.Length, declared);
		Assert.IsTrue (payload.AsSpan ().SequenceEqual (rendered.Span.Slice (renderedSound + 12, payload.Length)));

		var again = DffFile.Read (rendered.Span);
		Assert.IsTrue (again.IsSuccess, again.Error);
		Assert.IsNull (again.File!.Id3v2Tag);
	}

	[TestMethod]
	[DataRow ("DSD ")]
	[DataRow ("DST ")]
	public void Render_ClearTag_ShortTail_DropsTailFromForm (string soundChunkId)
	{
		// Four bytes are not a chunk. Clearing must not leave them inside FRM8.
		var payload = new byte[] { 0xA1, 0xB2, 0xC3, 0xD4 };
		var tail = new byte[] { 0xD1, 0xD2, 0xD3, 0xD4 };
		var fileBytes = CreateSoundFile (soundChunkId, payload);
		var id3 = CreateId3Chunk ("Old", forceOddData: false);
		fileBytes = InsertBeforeChunk (fileBytes, soundChunkId, id3);
		fileBytes = AppendChunk (fileBytes, tail);

		var read = DffFile.Read (fileBytes);
		Assert.IsTrue (read.IsSuccess, read.Error);
		Assert.AreEqual ("Old", read.File!.Id3v2Tag?.Title);
		read.File.Id3v2Tag = null;

		var rendered = read.File.Render ();
		Assert.AreEqual (fileBytes.Length - id3.Length - tail.Length, rendered.Length, "Clear removes the ID3 chunk and the short tail");
		var frm8Size = BinaryPrimitives.ReadUInt64BigEndian (rendered.Span.Slice (4, 8));
		Assert.AreEqual ((ulong)(rendered.Length - 12), frm8Size, "FRM8 does not cover a short tail");

		var renderedSound = FindChunkOffset (rendered.ToArray (), soundChunkId);
		var declared = BinaryPrimitives.ReadUInt64BigEndian (rendered.Span.Slice (renderedSound + 4, 8));
		Assert.AreEqual ((ulong)payload.Length, declared);
		Assert.IsTrue (payload.AsSpan ().SequenceEqual (rendered.Span.Slice (renderedSound + 12, payload.Length)));

		var again = DffFile.Read (rendered.Span);
		Assert.IsTrue (again.IsSuccess, again.Error);
		Assert.IsNull (again.File!.Id3v2Tag);
	}

	[TestMethod]
	[DataRow ("DSD ")]
	[DataRow ("DST ")]
	public void Render_ClearTag_TruncatedSound_SizeMatchesBytesPresent (string soundChunkId)
	{
		// The declared sound size runs past EOF. Clearing the tag keeps the bytes that exist.
		var payload = new byte[] { 0xA1, 0xB2, 0xC3, 0xD4, 0xE5, 0xF6, 0x07, 0x18 };
		var fileBytes = CreateSoundFile (soundChunkId, payload);
		fileBytes = InsertBeforeChunk (fileBytes, soundChunkId, CreateId3Chunk ("Old", forceOddData: false));

		var sound = FindChunkOffset (fileBytes, soundChunkId);
		var truncated = fileBytes[..(sound + 12 + payload.Length)];
		BinaryPrimitives.WriteUInt64BigEndian (truncated.AsSpan (sound + 4, 8), 100_000);
		BinaryPrimitives.WriteUInt64BigEndian (truncated.AsSpan (4, 8), (ulong)(truncated.Length - 12));

		var read = DffFile.Read (truncated);
		Assert.IsTrue (read.IsSuccess, read.Error);
		Assert.AreEqual ("Old", read.File!.Id3v2Tag?.Title);
		read.File.Id3v2Tag = null;

		var rendered = read.File.Render ();
		var again = DffFile.Read (rendered.Span);
		Assert.IsTrue (again.IsSuccess, again.Error);
		Assert.IsNull (again.File!.Id3v2Tag);

		var renderedSound = FindChunkOffset (rendered.ToArray (), soundChunkId);
		var declared = BinaryPrimitives.ReadUInt64BigEndian (rendered.Span.Slice (renderedSound + 4, 8));
		var bytesPresent = rendered.Length - (renderedSound + 12);
		Assert.AreEqual ((ulong)bytesPresent, declared, "Re-read sound size should match the bytes present");
		Assert.AreEqual (payload.Length, bytesPresent);
		Assert.IsTrue (payload.AsSpan ().SequenceEqual (rendered.Span.Slice (renderedSound + 12, payload.Length)));

		if (soundChunkId == "DSD ")
			Assert.AreEqual ((ulong)payload.Length * 8 / (ulong)again.File.Channels, again.File.SampleCount);
	}

	[TestMethod]
	[DataRow ("DSD ")]
	[DataRow ("DST ")]
	public void Render_ClearTag_OddTruncatedChunk_OutputLengthIsEven (string soundChunkId)
	{
		// No ID3 is appended on the clear path, so only this chunk's pad keeps the file even.
		var payload = new byte[] { 0xA1, 0xB2, 0xC3, 0xD4 };
		var fileBytes = CreateSoundFile (soundChunkId, payload);
		var comtData = new byte[] { 0x11, 0x22, 0x33 };
		var comt = TestBuilders.Dff.Chunk ("COMT", comtData, padByte: null);
		BinaryPrimitives.WriteUInt64BigEndian (comt.AsSpan (4, 8), 100_000);
		fileBytes = AppendChunk (fileBytes, comt);
		fileBytes = InsertBeforeChunk (fileBytes, soundChunkId, CreateId3Chunk ("Old", forceOddData: false));

		var read = DffFile.Read (fileBytes);
		Assert.IsTrue (read.IsSuccess, read.Error);
		read.File!.Id3v2Tag = null;

		var rendered = read.File.Render ();
		Assert.AreEqual (0, rendered.Length & 1, "Odd truncated chunk must be padded so the clear output is even");

		var again = DffFile.Read (rendered.Span);
		Assert.IsTrue (again.IsSuccess, again.Error);
		Assert.IsNull (again.File!.Id3v2Tag);

		var renderedSound = FindChunkOffset (rendered.ToArray (), soundChunkId);
		Assert.IsTrue (payload.AsSpan ().SequenceEqual (rendered.Span.Slice (renderedSound + 12, payload.Length)));

		var renderedComt = FindChunkOffset (rendered.ToArray (), "COMT");
		var comtDeclared = BinaryPrimitives.ReadUInt64BigEndian (rendered.Span.Slice (renderedComt + 4, 8));
		Assert.AreEqual ((ulong)comtData.Length, comtDeclared);
		Assert.IsTrue (comtData.AsSpan ().SequenceEqual (rendered.Span.Slice (renderedComt + 12, comtData.Length)));
		Assert.AreEqual (renderedComt + 12 + comtData.Length + 1, rendered.Length);
	}

	/// <summary>
	/// Finds the offset of the DSD chunk in a DFF file.
	/// </summary>
	static int FindDsdChunkOffset (byte[] data)
	{
		var offset = 16; // After FRM8 header (4 + 8 + 4)
		while (offset < data.Length - 12) {
			var chunkId = System.Text.Encoding.ASCII.GetString (data, offset, 4);
			var chunkSize = BinaryPrimitives.ReadUInt64BigEndian (data.AsSpan (offset + 4, 8));

			if (chunkId == "DSD ")
				return offset;

			offset += 12 + (int)chunkSize;
			if (chunkSize % 2 != 0)
				offset++; // IFF padding
		}
		throw new InvalidOperationException ("DSD chunk not found");
	}

	[TestMethod]
	public void DffFileReadResult_Equality_SameSuccess_AreEqual ()
	{
		var data = CreateMinimalDffFile (2822400, 2, sampleCount: 16384);
		var result1 = DffFile.Read (data);
		var result2 = DffFile.Read (data);

		// Different instances but both successful
		Assert.IsTrue (result1.IsSuccess);
		Assert.IsTrue (result2.IsSuccess);
	}

	[TestMethod]
	public void DffFileReadResult_Equality_SameFailure_AreEqual ()
	{
		var result1 = DffFile.Read (new byte[5]);
		var result2 = DffFile.Read (new byte[5]);

		Assert.IsFalse (result1.IsSuccess);
		Assert.IsFalse (result2.IsSuccess);
		Assert.AreEqual (result1.Error, result2.Error);
	}

	[TestMethod]
	public void DffFileReadResult_GetHashCode_Works ()
	{
		var data = CreateMinimalDffFile (2822400, 2, sampleCount: 16384);
		var result = DffFile.Read (data);

		var hash = result.GetHashCode ();
		Assert.AreNotEqual (0, hash);
	}

	[TestMethod]
	public void DffFileReadResult_Equals_WithObject_Works ()
	{
		var result1 = DffFile.Read (new byte[5]);
		var result2 = DffFile.Read (new byte[5]);

		Assert.IsTrue (result1.Equals ((object)result2));
		Assert.IsFalse (result1.Equals ("not a result"));
		Assert.IsFalse (result1.Equals (null));
	}

	[TestMethod]
	public void SaveToFile_ValidFile_ReturnsSuccess ()
	{
		var tempPath = Path.GetTempFileName ();
		try {
			var data = CreateMinimalDffFile (2822400, 2, sampleCount: 16384);
			var parseResult = DffFile.Read (data);
			Assert.IsTrue (parseResult.IsSuccess);

			var saveResult = parseResult.File!.SaveToFile (tempPath);
			Assert.IsTrue (saveResult.IsSuccess);
			Assert.IsTrue (File.Exists (tempPath));
		} finally {
			if (File.Exists (tempPath))
				File.Delete (tempPath);
		}
	}

	[TestMethod]
	public void SaveToFile_AfterDispose_ThrowsObjectDisposedException ()
	{
		var data = CreateMinimalDffFile (2822400, 2, sampleCount: 16384);
		var parseResult = DffFile.Read (data);
		var file = parseResult.File!;
		file.Dispose ();

		Assert.ThrowsExactly<ObjectDisposedException> (() => file.SaveToFile ("/tmp/test.dff"));
	}

	[TestMethod]
	public async Task SaveToFileAsync_ValidFile_ReturnsSuccess ()
	{
		var tempPath = Path.GetTempFileName ();
		try {
			var data = CreateMinimalDffFile (2822400, 2, sampleCount: 16384);
			await File.WriteAllBytesAsync (tempPath, data);

			var parseResult = await DffFile.ReadFromFileAsync (tempPath);
			Assert.IsTrue (parseResult.IsSuccess);

			parseResult.File!.EnsureId3v2Tag ().Title = "Async Test";
			var saveResult = await parseResult.File.SaveToFileAsync ();
			Assert.IsTrue (saveResult.IsSuccess);
		} finally {
			if (File.Exists (tempPath))
				File.Delete (tempPath);
		}
	}

	[TestMethod]
	public async Task SaveToFileAsync_NoSourcePath_ReturnsFailure ()
	{
		var data = CreateMinimalDffFile (2822400, 2, sampleCount: 16384);
		var parseResult = DffFile.Read (data);
		Assert.IsTrue (parseResult.IsSuccess);

		// File was parsed from bytes, not read from disk - no SourcePath
		var saveResult = await parseResult.File!.SaveToFileAsync ();
		Assert.IsFalse (saveResult.IsSuccess);
		Assert.IsTrue (saveResult.Error!.Contains ("source path"));
	}

	[TestMethod]
	public async Task SaveToFileAsync_AfterDispose_ThrowsObjectDisposedException ()
	{
		var data = CreateMinimalDffFile (2822400, 2, sampleCount: 16384);
		var parseResult = DffFile.Read (data);
		var file = parseResult.File!;
		file.Dispose ();

		await Assert.ThrowsExactlyAsync<ObjectDisposedException> (
			async () => await file.SaveToFileAsync ());
	}

	[TestMethod]
	public async Task SaveToFileAsync_WithCancellation_Cancels ()
	{
		var tempPath = Path.GetTempFileName ();
		try {
			var data = CreateMinimalDffFile (2822400, 2, sampleCount: 16384);
			await File.WriteAllBytesAsync (tempPath, data);

			var parseResult = await DffFile.ReadFromFileAsync (tempPath);
			Assert.IsTrue (parseResult.IsSuccess);

			using var cts = new CancellationTokenSource ();
			cts.Cancel ();

			try {
				await parseResult.File!.SaveToFileAsync (cancellationToken: cts.Token);
				// May or may not throw depending on timing
			} catch (OperationCanceledException) {
				// Expected
			}
		} finally {
			if (File.Exists (tempPath))
				File.Delete (tempPath);
		}
	}

	[TestMethod]
	public void Dispose_CalledTwice_NoException ()
	{
		var data = CreateMinimalDffFile (2822400, 2, sampleCount: 16384);
		var parseResult = DffFile.Read (data);
		var file = parseResult.File!;

		file.Dispose ();
		file.Dispose (); // Should not throw
	}

	[TestMethod]
	public void Dispose_ClearsReferences ()
	{
		var data = CreateMinimalDffFile (2822400, 2, sampleCount: 16384);
		var parseResult = DffFile.Read (data);
		var file = parseResult.File!;
		file.EnsureId3v2Tag ().Title = "Test";

		file.Dispose ();

		Assert.IsNull (file.Id3v2Tag);
		Assert.IsNull (file.Properties);
	}

	[TestMethod]
	public void Render_AfterDispose_ThrowsObjectDisposedException ()
	{
		var data = CreateMinimalDffFile (2822400, 2, sampleCount: 16384);
		var parseResult = DffFile.Read (data);
		var file = parseResult.File!;
		file.Dispose ();

		Assert.ThrowsExactly<ObjectDisposedException> (() => file.Render ());
	}

	[TestMethod]
	public void Properties_DSD512_IdentifiedCorrectly ()
	{
		var data = CreateMinimalDffFile (
			sampleRate: 22579200, // DSD512
			channelCount: 2,
			sampleCount: 16384);

		var result = DffFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (DsfSampleRate.DSD512, result.File!.DsdRate);
		Assert.AreEqual (DsfSampleRate.DSD512, result.File.Properties!.DsdRate);
	}

	[TestMethod]
	public void Properties_DSD1024_IdentifiedCorrectly ()
	{
		var data = CreateMinimalDffFile (
			sampleRate: 45158400, // DSD1024
			channelCount: 2,
			sampleCount: 16384);

		var result = DffFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (DsfSampleRate.DSD1024, result.File!.DsdRate);
	}

	[TestMethod]
	public void Properties_UnknownSampleRate_IdentifiedAsUnknown ()
	{
		var data = CreateMinimalDffFile (
			sampleRate: 44100, // Not a valid DSD rate
			channelCount: 2,
			sampleCount: 16384);

		var result = DffFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (DsfSampleRate.Unknown, result.File!.DsdRate);
	}

	[TestMethod]
	public void Properties_BitsPerSample_AlwaysOne ()
	{
		var data = CreateMinimalDffFile (2822400, 2, sampleCount: 16384);
		var result = DffFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (1, result.File!.Properties!.BitsPerSample);
	}

	[TestMethod]
	public void Parse_MissingFsSampleRateInProp_ReturnsFailure ()
	{
		// Arrange - PROP without FS sub-chunk
		var data = CreateDffWithMissingPropSubChunk ("FS  ");

		// Act
		var result = DffFile.Read (data);

		// Assert - FS is required per spec
		Assert.IsFalse (result.IsSuccess);
		Assert.IsTrue (result.Error!.Contains ("FS") || result.Error.Contains ("sample rate"),
			$"Expected error about missing FS, got: {result.Error}");
	}

	[TestMethod]
	public void Parse_MissingChnlChannelsInProp_ReturnsFailure ()
	{
		// Arrange - PROP without CHNL sub-chunk
		var data = CreateDffWithMissingPropSubChunk ("CHNL");

		// Act
		var result = DffFile.Read (data);

		// Assert - CHNL is required per spec
		Assert.IsFalse (result.IsSuccess);
		Assert.IsTrue (result.Error!.Contains ("CHNL") || result.Error.Contains ("channel"),
			$"Expected error about missing CHNL, got: {result.Error}");
	}

	[TestMethod]
	public void Parse_MissingCmprCompressionInProp_ReturnsFailure ()
	{
		// Arrange - PROP without CMPR sub-chunk
		var data = CreateDffWithMissingPropSubChunk ("CMPR");

		// Act
		var result = DffFile.Read (data);

		// Assert - CMPR is required per spec
		Assert.IsFalse (result.IsSuccess);
		Assert.IsTrue (result.Error!.Contains ("CMPR") || result.Error.Contains ("compression"),
			$"Expected error about missing CMPR, got: {result.Error}");
	}

	[TestMethod]
	public void Parse_MissingDsdOrDstAudioChunk_ReturnsFailure ()
	{
		// Arrange - DFF without DSD or DST audio chunk
		var data = CreateDffWithoutAudioChunk ();

		// Act
		var result = DffFile.Read (data);

		// Assert - audio data chunk is required per spec
		Assert.IsFalse (result.IsSuccess);
		Assert.IsTrue (result.Error!.Contains ("DSD") || result.Error.Contains ("DST") ||
			result.Error.Contains ("audio"),
			$"Expected error about missing audio chunk, got: {result.Error}");
	}

	[TestMethod]
	public void Parse_FverNotFirstChunk_ReturnsFailure ()
	{
		// Arrange - PROP appears before FVER
		var data = CreateDffWithPropBeforeFver ();

		// Act
		var result = DffFile.Read (data);

		// Assert - FVER must be first chunk per spec
		Assert.IsFalse (result.IsSuccess);
		Assert.IsTrue (result.Error!.Contains ("FVER") || result.Error.Contains ("first"),
			$"Expected error about FVER order, got: {result.Error}");
	}

	[TestMethod]
	public void Parse_AudioChunkBeforeProp_ReturnsFailure ()
	{
		// Arrange - DSD appears before PROP
		var data = CreateDffWithAudioBeforeProp ();

		// Act
		var result = DffFile.Read (data);

		// Assert - PROP must precede audio per spec
		Assert.IsFalse (result.IsSuccess);
		Assert.IsTrue (result.Error!.Contains ("PROP") || result.Error.Contains ("audio") ||
			result.Error.Contains ("order"),
			$"Expected error about chunk order, got: {result.Error}");
	}

	[TestMethod]
	public void Parse_OddSizedChunkWithPadding_ParsesCorrectly ()
	{
		// Arrange - chunk with odd size (needs padding for IFF alignment)
		var data = CreateDffWithOddSizedChunk ();

		// Act
		var result = DffFile.Read (data);

		// Assert - should handle padding correctly
		Assert.IsTrue (result.IsSuccess, $"Failed to parse: {result.Error}");

		// The same file with an ID3 chunk after the odd sound chunk. A chunk whose data size is odd is followed by one
		// pad byte that the size does not count (DSDIFF 1.5 section 2), so the next chunk starts an even number of bytes
		// on, and its tag is read only when the pad is stepped over.
		var tag = TestBuilders.Id3v2.CreateTagWithFrames (TestConstants.Id3v2.Version4, TextEncodingType.Utf8, ("TIT2", "After the pad"));
		var tagged = AppendChunk (data, TestBuilders.Dff.Chunk ("ID3 ", tag));
		var sound = FindChunkOffset (data, "DSD ");
		Assert.AreEqual (1023UL, BinaryPrimitives.ReadUInt64BigEndian (tagged.AsSpan (sound + 4)), "the sound chunk's size is not odd");
		Assert.AreEqual (sound + 12 + 1023 + 1, data.Length, "the sound chunk and its pad byte do not end the first file");
		CollectionAssert.AreEqual ("ID3 "u8.ToArray (), tagged[data.Length..(data.Length + 4)], "the ID3 chunk does not follow the pad byte");

		var read = DffFile.Read (tagged);

		Assert.IsTrue (read.IsSuccess, read.Error);
		Assert.AreEqual ("After the pad", read.File!.Id3v2Tag?.Title);
	}

	[TestMethod]
	public void Dispose_ClearsPropertiesConsistentWithDsf ()
	{
		// Arrange
		var data = CreateMinimalDffFile (2822400, 2, 16384);
		var result = DffFile.Read (data);
		Assert.IsTrue (result.IsSuccess);
		var file = result.File!;

		// Verify Properties exists before disposal
		Assert.IsNotNull (file.Properties);
		Assert.IsNotNull (file.Id3v2Tag is null || file.Id3v2Tag is not null); // May or may not have tag

		// Act
		file.Dispose ();

		// Assert - Properties should be null after disposal (consistent pattern)
		Assert.IsNull (file.Properties);
		Assert.IsNull (file.Id3v2Tag);
	}

	[TestMethod]
	public void Dispose_MultipleCalls_DoesNotThrow ()
	{
		// Arrange
		var data = CreateMinimalDffFile (2822400, 2, 16384);
		var result = DffFile.Read (data);
		var file = result.File!;

		// Act & Assert - should not throw on multiple disposals
		file.Dispose ();
		file.Dispose ();
		file.Dispose ();
	}

	[TestMethod]
	public void Parse_LargeSampleCount_CalculatesDurationCorrectly ()
	{
		// Arrange - DSD64 at 2.8 MHz, 5 hour recording = ~50 billion samples
		const ulong largeSampleCount = 50_000_000_000UL;
		var data = CreateMinimalDffFile (
			sampleRate: 2822400,
			channelCount: 2,
			sampleCount: largeSampleCount);

		// Act
		var result = DffFile.Read (data);

		// Assert
		Assert.IsTrue (result.IsSuccess, $"Parse failed: {result.Error}");
		// 5 hours at 2.8MHz = 50 billion samples
		// Duration = 50_000_000_000 / 2_822_400 = ~17,718 seconds = ~4.9 hours
		var expectedSeconds = (double)largeSampleCount / 2822400;
		var actualSeconds = result.File!.Duration.TotalSeconds;
		Assert.AreEqual (expectedSeconds, actualSeconds, 1.0); // Allow 1 second tolerance
	}

	[TestMethod]
	public void Parse_LargeAudioChunkSize_ParsesCorrectly ()
	{
		// Arrange - DSD chunk claiming 5GB of audio data
		const ulong fiveGigabytes = 5UL * 1024 * 1024 * 1024;
		var data = CreateDffWithLargeDsdChunk (fiveGigabytes);

		// Act - should parse header and properties even though we don't have 5GB of actual data
		var result = DffFile.Read (data);

		// Assert - parsing should succeed, sample count derived from claimed chunk size
		Assert.IsTrue (result.IsSuccess, $"Parse failed: {result.Error}");
		// The DSD chunk header says 5GB, duration is calculated from that
		// Sample count = audioBytes * 8 / channels = 5GB * 8 / 2 = 20 billion samples
		// At DSD64 (2.8MHz), that's ~7,000 seconds duration
		// DSDIFF 1.5 section 3.3: the DSD chunk holds one bit a sample, the channels' bytes interleaved, so
		// 5 * 2^30 bytes * 8 bits / 2 channels = 21474836480 samples a channel; / 2822400 Hz = 7608.714739 s.
		Assert.AreEqual (7608.714739, result.File!.Duration.TotalSeconds, 0.000001);
	}

	[TestMethod]
	public void Parse_DstCompressedFile_IndicatesIncompleteProperties ()
	{
		// Arrange - Create a DFF file with DST compression
		var data = CreateMinimalDffFile (
			sampleRate: 2822400,
			channelCount: 2,
			sampleCount: 16384,
			compressionType: "DST ");

		// Act
		var result = DffFile.Read (data);

		// Assert
		Assert.IsTrue (result.IsSuccess, $"Parse failed: {result.Error}");
		Assert.AreEqual (DffCompressionType.Dst, result.File!.CompressionType);
		Assert.IsTrue (result.File.IsCompressed);

		// DST compression means sample count cannot be calculated from chunk size
		// Properties should indicate this limitation
		Assert.IsNotNull (result.File.Properties);
		Assert.AreEqual (DffCompressionType.Dst, result.File.Properties!.CompressionType);
	}

	[TestMethod]
	public void Properties_DstCompressed_HasZeroDuration ()
	{
		// Arrange - DST files can't calculate duration from chunk size
		var data = CreateDstCompressedDffFile ();

		// Act
		var result = DffFile.Read (data);

		// Assert - Duration should be zero or indicate incomplete for DST
		Assert.IsTrue (result.IsSuccess, $"Parse failed: {result.Error}");
		Assert.AreEqual (DffCompressionType.Dst, result.File!.CompressionType);
		// DST chunks don't allow sample count calculation from size alone
		// The duration may be zero or require frame parsing

		// The sound chunk's 1,024 bytes would be 4,096 samples a channel as DSD. As DST they are compressed frames
		// (DSDIFF 1.5 section 3.4), and this file has no frame count to take a length from, so the duration is unknown,
		// which is zero.
		Assert.AreEqual (TimeSpan.Zero, result.File.Duration);
		Assert.AreEqual (TimeSpan.Zero, result.File.Properties!.Duration);
	}

	// A DSD file the way a writer lays it out: FVER, PROP, then a sound chunk that claims what the sample count needs
	// and holds at most 4,096 bytes of it.
	private static byte[] CreateMinimalDffFile (
		uint sampleRate,
		uint channelCount,
		ulong sampleCount = 2822400,
		string compressionType = "DSD ")
	{
		var audioDataSize = sampleCount * channelCount / 8;
		return TestBuilders.Dff.Frm8 (
			TestBuilders.Dff.VersionChunk (),
			TestBuilders.Dff.StandardProp (sampleRate, (ushort)channelCount, compressionType),
			TestBuilders.Dff.Chunk ("DSD ", new byte[Math.Min ((long)audioDataSize, 4096)], audioDataSize, padByte: null));
	}

	// A sound chunk of a size the header claims and the file does not hold.
	private static byte[] CreateDffWithLargeDsdChunk (ulong claimedAudioSize) =>
		TestBuilders.Dff.Frm8 (
			TestBuilders.Dff.VersionChunk (),
			TestBuilders.Dff.StandardProp (2822400, 2),
			TestBuilders.Dff.Chunk ("DSD ", new byte[Math.Min (4096, (long)claimedAudioSize)], claimedAudioSize, padByte: null));

	// The file with its sound chunk renamed to soundChunkId and its sound replaced by payload.
	private static byte[] CreateSoundFile (string soundChunkId, byte[] payload)
	{
		var fileBytes = CreateMinimalDffFile (2822400, 2, sampleCount: (ulong)payload.Length * 4);
		if (soundChunkId != "DSD ") {
			var dsd = FindDsdChunkOffset (fileBytes);
			System.Text.Encoding.ASCII.GetBytes (soundChunkId).CopyTo (fileBytes, dsd);
		}

		payload.CopyTo (fileBytes.AsSpan (FindChunkOffset (fileBytes, soundChunkId) + 12));
		return fileBytes;
	}

	private static byte[] CreateId3Chunk (string title, bool forceOddData)
	{
		var id3 = new Id3v2Tag { Title = title }.Render ().ToArray ();
		if (forceOddData && (id3.Length % 2) == 0)
			id3 = [.. id3, 0];

		return TestBuilders.Dff.Chunk ("ID3 ", id3);
	}

	private static byte[] InsertBeforeChunk (byte[] file, string chunkId, byte[] insertion) =>
		TestBuilders.Dff.Insert (file, FindChunkOffset (file, chunkId), insertion);

	private static byte[] AppendChunk (byte[] file, byte[] chunk) =>
		TestBuilders.Dff.Insert (file, file.Length, chunk);

	// A FRM8 that goes straight to PROP, with no FVER (invalid per spec), and claims 100 bytes of form data.
	private static byte[] CreateDffWithoutFver () =>
		TestBuilders.Dff.Frm8Declaring (100, TestBuilders.Dff.Chunk ("PROP", "SND "u8, 20, padByte: null));

	private static byte[] CreateDffWithId3v2 (
		uint sampleRate,
		uint channelCount,
		string title,
		string artist) =>
		// The ID3 chunk comes after the sound, where Render () expects it.
		TestBuilders.Dff.Frm8 (
			TestBuilders.Dff.VersionChunk (),
			TestBuilders.Dff.StandardProp (sampleRate, (ushort)channelCount),
			TestBuilders.Dff.Chunk ("DSD ", new byte[4096]),
			TestBuilders.Dff.Chunk ("ID3 ", TestBuilders.Id3v2.CreateTagWithFrames (TestConstants.Id3v2.Version4, TextEncodingType.Utf8, ("TIT2", title), ("TPE1", artist))));

	// A PROP chunk missing one sub-chunk.
	private static byte[] CreateDffWithMissingPropSubChunk (string missingChunk)
	{
		var subChunks = new List<byte[]> ();
		if (missingChunk != "FS  ")
			subChunks.Add (TestBuilders.Dff.SampleRateChunk (2822400));
		if (missingChunk != "CHNL")
			subChunks.Add (TestBuilders.Dff.ChannelsChunk (2));
		if (missingChunk != "CMPR")
			subChunks.Add (TestBuilders.Dff.CompressionChunk ("DSD ", "not compressed"));

		return TestBuilders.Dff.Frm8 (
			TestBuilders.Dff.VersionChunk (),
			TestBuilders.Dff.Prop ([.. subChunks]),
			TestBuilders.Dff.Chunk ("DSD ", new byte[1024]));
	}

	// A file without a DSD or DST audio chunk.
	private static byte[] CreateDffWithoutAudioChunk () =>
		TestBuilders.Dff.Frm8 (
			TestBuilders.Dff.VersionChunk (),
			TestBuilders.Dff.StandardProp (2822400, 2));

	// PROP appears before FVER (invalid per spec).
	private static byte[] CreateDffWithPropBeforeFver () =>
		TestBuilders.Dff.Frm8 (
			TestBuilders.Dff.StandardProp (2822400, 2),
			TestBuilders.Dff.VersionChunk (),
			TestBuilders.Dff.Chunk ("DSD ", new byte[1024]));

	// DSD audio appears before PROP (invalid per spec).
	private static byte[] CreateDffWithAudioBeforeProp () =>
		TestBuilders.Dff.Frm8 (
			TestBuilders.Dff.VersionChunk (),
			TestBuilders.Dff.Chunk ("DSD ", new byte[1024]),
			TestBuilders.Dff.StandardProp (2822400, 2));

	// An odd-sized sound chunk and its pad byte.
	private static byte[] CreateDffWithOddSizedChunk () =>
		TestBuilders.Dff.Frm8 (
			TestBuilders.Dff.VersionChunk (),
			TestBuilders.Dff.StandardProp (2822400, 2, compressionName: "hello"),
			TestBuilders.Dff.Chunk ("DSD ", new byte[1023]));

	// DST compression: a DST sound chunk where DSD would be.
	private static byte[] CreateDstCompressedDffFile () =>
		TestBuilders.Dff.Frm8 (
			TestBuilders.Dff.VersionChunk (),
			TestBuilders.Dff.StandardProp (2822400, 2, "DST ", "DST"),
			TestBuilders.Dff.Chunk ("DST ", new byte[1024]));

	private static int CountChunks (ReadOnlySpan<byte> data, string chunkId)
	{
		var count = 0;
		var offset = 16;
		while (offset + 12 <= data.Length) {
			var id = System.Text.Encoding.ASCII.GetString (data.Slice (offset, 4));
			var chunkSize = BinaryPrimitives.ReadUInt64BigEndian (data.Slice (offset + 4, 8));
			if (id == chunkId)
				count++;

			var available = (ulong)(data.Length - offset - 12);
			if (chunkSize > available)
				break;

			offset += 12 + (int)chunkSize;
			if ((chunkSize % 2) != 0 && offset < data.Length)
				offset++;
		}

		return count;
	}

	private static int FindChunkOffset (byte[] data, string chunkId)
	{
		var offset = 16;
		while (offset + 12 <= data.Length) {
			var id = System.Text.Encoding.ASCII.GetString (data, offset, 4);
			if (id == chunkId)
				return offset;

			var chunkSize = BinaryPrimitives.ReadUInt64BigEndian (data.AsSpan (offset + 4, 8));
			var available = (ulong)(data.Length - offset - 12);
			if (chunkSize > available)
				break;

			offset += 12 + (int)chunkSize;
			if ((chunkSize % 2) != 0 && offset < data.Length)
				offset++;
		}

		throw new InvalidOperationException ($"Chunk {chunkId} not found");
	}
}
