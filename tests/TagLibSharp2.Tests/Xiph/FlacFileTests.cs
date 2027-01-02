// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.Xiph;

namespace TagLibSharp2.Tests.Xiph;

[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Xiph")]
public class FlacFileTests
{
	[TestMethod]
	public void Read_ValidFlac_ParsesMagicAndBlocks ()
	{
		var data = TestBuilders.Flac.CreateMinimal ();

		var result = FlacFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.IsNotNull (result.File);
	}

	[TestMethod]
	public void Read_InvalidMagic_ReturnsFailure ()
	{
		var data = new byte[] { 0x00, 0x00, 0x00, 0x00 };

		var result = FlacFile.Read (data);

		Assert.IsFalse (result.IsSuccess);
		Assert.Contains ("fLaC", result.Error!);
	}

	[TestMethod]
	public void Read_TooShort_ReturnsFailure ()
	{
		var data = new byte[] { 0x66, 0x4C, 0x61 }; // "fLa" - incomplete

		var result = FlacFile.Read (data);

		Assert.IsFalse (result.IsSuccess);
	}

	[TestMethod]
	public void Read_WithVorbisComment_ParsesMetadata ()
	{
		var data = TestBuilders.Flac.CreateWithVorbisComment (TestConstants.Metadata.Title, TestConstants.Metadata.Artist);

		var result = FlacFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.IsNotNull (result.File!.VorbisComment);
		Assert.AreEqual (TestConstants.Metadata.Title, result.File.VorbisComment.Title);
		Assert.AreEqual (TestConstants.Metadata.Artist, result.File.VorbisComment.Artist);
	}

	[TestMethod]
	public void Read_WithPicture_ParsesPicture ()
	{
		var data = TestBuilders.Flac.CreateWithPicture ();

		var result = FlacFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.IsNotEmpty (result.File!.Pictures);
		Assert.AreEqual (PictureType.FrontCover, result.File.Pictures[0].PictureType);
	}

	// A FLAC file written from RFC 9639 with no library code (XiphSpec): "fLaC", STREAMINFO, a VORBIS_COMMENT block
	// (§8.6: a Vorbis comment header without the framing bit), a PICTURE block (§8.8) flagged last, and 200 bytes of
	// frames. The comment's field names are in lower case, as the reference encoder's test file
	// flac/metadata/input-SCVA.flac holds artist=1 and title=2 (metaflac 1.4, #351), and the two values differ. Every
	// field of the picture differs from every other.
	[TestMethod]
	public void Read_ACommentAndAPictureWrittenFromTheSpecification_ReadsTheirFields ()
	{
		byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x07];
		byte[] data = [
			.. "fLaC"u8,
			.. TestBuilders.Flac.CreateMetadataBlock (0, TestBuilders.Flac.CreateStreamInfoBody (44100, 2, 16, 88200)),
			.. TestBuilders.Flac.CreateMetadataBlock (4, XiphSpec.CommentHeader ("Encoder 1.0", "artist=1", "title=2")),
			.. TestBuilders.Flac.CreateMetadataBlock (6, XiphSpec.Picture (4, "image/png", "caf\u00E9 \u65E5", 640, 480, 8, 256, png), last: true),
			.. TestBuilders.Flac.Frames (200)];

		var result = FlacFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		var file = result.File!;
		Assert.IsNotNull (file.VorbisComment);
		Assert.AreEqual ("Encoder 1.0|1|2", $"{file.VorbisComment.VendorString}|{file.VorbisComment.Artist}|{file.VorbisComment.Title}");
		Assert.HasCount (1, file.Pictures);
		var picture = file.Pictures[0];
		Assert.AreEqual (
			"BackCover image/png 'caf\u00E9 \u65E5' 640x480 depth 8 colours 256 data 89504E470D0A1A0A07",
			$"{picture.PictureType} {picture.MimeType} '{picture.Description}' {picture.Width}x{picture.Height} depth {picture.ColorDepth} colours {picture.ColorCount} data {Convert.ToHexString (picture.PictureData.ToArray ())}");
		Assert.AreEqual (data.Length - 200, file.MetadataSize, "the metadata ends where the frames start");
	}

	[TestMethod]
	public void Title_DelegatesToVorbisComment ()
	{
		var data = TestBuilders.Flac.CreateWithVorbisComment (title: "My Song");

		var result = FlacFile.Read (data);

		Assert.AreEqual ("My Song", result.File!.Title);
	}

	[TestMethod]
	public void Title_Set_CreatesVorbisComment ()
	{
		var data = TestBuilders.Flac.CreateMinimal ();
		var result = FlacFile.Read (data);
		var file = result.File!;

		file.Title = "New Title";

		Assert.IsNotNull (file.VorbisComment);
		Assert.AreEqual ("New Title", file.Title);
	}

	[TestMethod]
	public void Artist_DelegatesToVorbisComment ()
	{
		var data = TestBuilders.Flac.CreateWithVorbisComment (artist: TestConstants.Metadata.Artist);

		var result = FlacFile.Read (data);

		Assert.AreEqual (TestConstants.Metadata.Artist, result.File!.Artist);
	}

	[TestMethod]
	public void Pictures_ReturnsAllPictures ()
	{
		var data = TestBuilders.Flac.CreateWithMultiplePictures ();

		var result = FlacFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.HasCount (2, result.File!.Pictures);
	}

	[TestMethod]
	public void AddPicture_AddsToPictureList ()
	{
		var data = TestBuilders.Flac.CreateMinimal ();
		var result = FlacFile.Read (data);
		var file = result.File!;

		var picture = FlacPicture.FromBytes (new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 });
		file.AddPicture (picture);

		Assert.HasCount (1, file.Pictures);
	}

	[TestMethod]
	public void RemovePictures_RemovesMatchingType ()
	{
		var data = TestBuilders.Flac.CreateWithPicture ();
		var result = FlacFile.Read (data);
		var file = result.File!;

		file.RemovePictures (PictureType.FrontCover);

		Assert.IsEmpty (file.Pictures);
	}

	[TestMethod]
	public void MetadataSize_ReturnsCorrectSize ()
	{
		var data = TestBuilders.Flac.CreateWithVorbisComment ("Title", "Artist");

		var result = FlacFile.Read (data);

		Assert.IsGreaterThan (0, result.File!.MetadataSize);
		// The file is "fLaC" and two blocks, the second flagged last (RFC 9639 §6, §8.1), so its metadata ends where
		// the file does; with frames after them it ends where they start.
		Assert.AreEqual (data.Length, result.File.MetadataSize);
		Assert.AreEqual (data.Length, FlacFile.Read ([.. data, .. TestBuilders.Flac.Frames (50)]).File!.MetadataSize);
	}

	[TestMethod]
	public void Read_StreamInfoTooSmall_ReturnsFailure ()
	{
		var data = TestBuilders.Flac.CreateWithInvalidStreamInfoSize (33);

		var result = FlacFile.Read (data);

		Assert.IsFalse (result.IsSuccess);
		Assert.Contains ("STREAMINFO", result.Error!);
	}

	[TestMethod]
	public void Read_StreamInfoTooLarge_ReturnsFailure ()
	{
		var data = TestBuilders.Flac.CreateWithInvalidStreamInfoSize (35);

		var result = FlacFile.Read (data);

		Assert.IsFalse (result.IsSuccess);
		Assert.Contains ("STREAMINFO", result.Error!);
	}

	[TestMethod]
	public void Properties_ParsesSampleRateFromStreamInfo ()
	{
		var data = TestBuilders.Flac.CreateMinimal ();

		var result = FlacFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (44100, result.File!.Properties.SampleRate);
	}

	[TestMethod]
	public void Properties_ParsesChannelsFromStreamInfo ()
	{
		var data = TestBuilders.Flac.CreateMinimal ();

		var result = FlacFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (2, result.File!.Properties.Channels);
	}

	[TestMethod]
	public void Properties_ParsesBitsPerSampleFromStreamInfo ()
	{
		var data = TestBuilders.Flac.CreateMinimal ();

		var result = FlacFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (16, result.File!.Properties.BitsPerSample);
	}

	[TestMethod]
	public void Properties_MinimalFile_HasZeroDuration ()
	{
		var data = TestBuilders.Flac.CreateMinimal ();

		var result = FlacFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (TimeSpan.Zero, result.File!.Properties.Duration);
	}

	[TestMethod]
	public void Properties_WithSamples_CalculatesDuration ()
	{
		// 88200 samples at 44100 Hz = 2 seconds
		var data = TestBuilders.Flac.CreateWithStreamInfo (44100, 2, 16, 88200);

		var result = FlacFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (TimeSpan.FromSeconds (2), result.File!.Properties.Duration);
		Assert.AreEqual (44100, result.File.Properties.SampleRate);
		Assert.AreEqual (2, result.File.Properties.Channels);
		Assert.AreEqual (16, result.File.Properties.BitsPerSample);
	}

	[TestMethod]
	public void Properties_HighResAudio_ParsesCorrectly ()
	{
		// 96kHz, 24-bit, stereo - 5 seconds
		var totalSamples = 96000UL * 5;
		var data = TestBuilders.Flac.CreateWithStreamInfo (96000, 2, 24, totalSamples);

		var result = FlacFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (96000, result.File!.Properties.SampleRate);
		Assert.AreEqual (24, result.File.Properties.BitsPerSample);
		Assert.AreEqual (2, result.File.Properties.Channels);
		Assert.AreEqual (TimeSpan.FromSeconds (5), result.File.Properties.Duration);
	}

	// RFC 9639: 36-bit big-endian sample count (low 4 bits of byte 13 plus bytes 14-17).
	// Bit 31 of the low word is set. Read reports the full duration.
	[TestMethod]
	[DataRow (1UL << 31)]
	[DataRow (0xFFFFFFFFUL)]
	[DataRow ((1UL << 32) | (1UL << 31))]
	[DataRow (0xFFFFFFFFFUL)]
	public void Read_SampleCountWithBit31OfLowWordSet_ReportsFullDuration (ulong totalSamples)
	{
		var data = TestBuilders.Flac.CreateWithStreamInfo (44100, 2, 16, totalSamples);

		var result = FlacFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (TimeSpan.FromSeconds (totalSamples / 44100.0), result.File!.Properties.Duration);
	}

	// The STREAMINFO values of four files of the FLAC decoder testbench, as #351's audit read them from the files with
	// metaflac 1.4 and ffprobe: subset/19 (a sample rate of 35467 Hz), uncommon/05 (32 bits a sample, the most the
	// 5-bit field holds), subset/43 (8 channels, the most the 3-bit field holds) and uncommon/06 (768 kHz). RFC 9639
	// §8.2: the sample rate takes 20 bits, the channels less one 3, the bits a sample less one 5 and the total samples
	// 36; the length is the total over the rate. For subset/19 that is 353378 / 35467 = 9.9635718 s, and ffprobe
	// prints 9.963572 for the file.
	[TestMethod]
	[DataRow (35467, 2, 16, 353378UL)]
	[DataRow (44100, 2, 32, 515577UL)]
	[DataRow (44100, 8, 16, 438530UL)]
	[DataRow (768000, 2, 24, 8049619UL)]
	public void Read_StreamInfoOfAFileOfTheDecoderTestbench_ReadsItsProperties (int sampleRate, int channels, int bitsPerSample, ulong totalSamples)
	{
		var data = TestBuilders.Flac.CreateWithStreamInfo (sampleRate, channels, bitsPerSample, totalSamples);

		var result = FlacFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		var properties = result.File!.Properties;
		Assert.AreEqual ($"{sampleRate} Hz, {channels} channels, {bitsPerSample} bits", $"{properties.SampleRate} Hz, {properties.Channels} channels, {properties.BitsPerSample} bits");
		// To the 100 ns a TimeSpan holds; one sample of the fastest row is 1.3 µs.
		Assert.AreEqual (totalSamples / (double)sampleRate, properties.Duration.TotalSeconds, 1e-7);
	}

	[TestMethod]
	public void Properties_CodecIsFlac ()
	{
		var data = TestBuilders.Flac.CreateMinimal ();

		var result = FlacFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual ("FLAC", result.File!.Properties.Codec);
	}

	[TestMethod]
	public void Render_PreservesAudioData ()
	{
		var originalData = TestBuilders.Flac.CreateWithAudioData (new byte[] { 0xAA, 0xBB, 0xCC, 0xDD });
		var result = FlacFile.Read (originalData);
		Assert.IsTrue (result.IsSuccess);

		var rendered = result.File!.Render (originalData);

		var reResult = FlacFile.Read (rendered.Span);
		Assert.IsTrue (reResult.IsSuccess);

		var audioStart = reResult.File!.MetadataSize;
		var audioData = rendered.Span.Slice (audioStart);
		CollectionAssert.AreEqual (new byte[] { 0xAA, 0xBB, 0xCC, 0xDD }, audioData.ToArray ());
	}

	[TestMethod]
	public void Render_WritesVorbisComment ()
	{
		var data = TestBuilders.Flac.CreateMinimal ();
		var result = FlacFile.Read (data);
		var file = result.File!;

		file.Title = "New Title";
		file.Artist = "New Artist";

		var rendered = file.Render (data);
		var reResult = FlacFile.Read (rendered.Span);

		Assert.IsTrue (reResult.IsSuccess);
		Assert.AreEqual ("New Title", reResult.File!.Title);
		Assert.AreEqual ("New Artist", reResult.File.Artist);

		// The bytes, walked without the library (XiphSpec.FlacBlocks, RFC 9639 §8.1): the source's STREAMINFO first,
		// one VORBIS_COMMENT block holding the two comments and nothing after them (§8.6: no framing bit), and
		// padding, which is zero bytes (§8.3). The block flagged last ends the file, which has no frames.
		var (blocks, audioOffset) = XiphSpec.FlacBlocks (rendered.Span);
		Assert.AreEqual (rendered.Length, audioOffset);
		Assert.AreEqual (0, blocks[0].Type);
		CollectionAssert.AreEqual (data[8..], blocks[0].Body, "STREAMINFO");
		var commentBlocks = blocks.Where (block => block.Type == 4).ToList ();
		Assert.HasCount (1, commentBlocks);
		var (_, comments, length) = XiphSpec.CommentHeader (commentBlocks[0].Body);
		Assert.AreEqual ("ARTIST=New Artist | TITLE=New Title", string.Join (" | ", comments.Order (StringComparer.Ordinal)));
		Assert.AreEqual (commentBlocks[0].Body.Length, length);
		Assert.IsTrue (blocks.Skip (1).Where (block => block.Type != 4).All (block => block.Type == 1 && block.Body.All (value => value == 0)),
			$"block types {string.Join (", ", blocks.Select (block => block.Type))}");
	}

	[TestMethod]
	public void Render_WritesPictures ()
	{
		var data = TestBuilders.Flac.CreateMinimal ();
		var result = FlacFile.Read (data);
		var file = result.File!;

		var pictureData = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 };
		var picture = FlacPicture.FromBytes (pictureData);
		file.AddPicture (picture);

		var rendered = file.Render (data);
		var reResult = FlacFile.Read (rendered.Span);

		Assert.IsTrue (reResult.IsSuccess);
		Assert.HasCount (1, reResult.File!.Pictures);
	}

	[TestMethod]
	public void Render_RoundTrip_PreservesAllMetadata ()
	{
		var data = TestBuilders.Flac.CreateWithVorbisComment ("Original Title", "Original Artist");
		var result = FlacFile.Read (data);
		var file = result.File!;

		file.Title = "Modified Title";
		file.Album = "New Album";

		var rendered = file.Render (data);
		var reResult = FlacFile.Read (rendered.Span);

		Assert.IsTrue (reResult.IsSuccess);
		Assert.AreEqual ("Modified Title", reResult.File!.Title);
		Assert.AreEqual ("Original Artist", reResult.File.Artist);
		Assert.AreEqual ("New Album", reResult.File.Album);
	}

	[TestMethod]
	public void SaveToFile_WritesToFileSystem ()
	{
		var data = TestBuilders.Flac.CreateMinimal ();
		var result = FlacFile.Read (data);
		var file = result.File!;
		file.Title = "Saved Title";

		var fs = new MockFileSystem ();
		var writeResult = file.SaveToFile ("/output.flac", data, fs);

		Assert.IsTrue (writeResult.IsSuccess);
		Assert.IsTrue (fs.FileExists ("/output.flac"));

		var savedData = fs.ReadAllBytes ("/output.flac");
		var reResult = FlacFile.Read (savedData);
		Assert.IsTrue (reResult.IsSuccess);
		Assert.AreEqual ("Saved Title", reResult.File!.Title);
	}

	[TestMethod]
	public async Task SaveToFileAsync_WritesToFileSystem ()
	{
		var data = TestBuilders.Flac.CreateMinimal ();
		var result = FlacFile.Read (data);
		var file = result.File!;
		file.Artist = "Async Artist";

		var fs = new MockFileSystem ();
		var writeResult = await file.SaveToFileAsync ("/output.flac", data, fs);

		Assert.IsTrue (writeResult.IsSuccess);

		var savedData = fs.ReadAllBytes ("/output.flac");
		var reResult = FlacFile.Read (savedData);
		Assert.IsTrue (reResult.IsSuccess);
		Assert.AreEqual ("Async Artist", reResult.File!.Artist);
	}

	[TestMethod]
	public void Render_IncludesPaddingBlock ()
	{
		var data = TestBuilders.Flac.CreateMinimal ();
		var result = FlacFile.Read (data);
		var file = result.File!;

		var rendered = file.Render (data);

		Assert.IsGreaterThan (data.Length, rendered.Length);
		// The added bytes are one PADDING block (type 1) of zero bytes (RFC 9639 §8.3), and the walk of the blocks
		// (XiphSpec.FlacBlocks) ends at the file's end.
		var (blocks, audioOffset) = XiphSpec.FlacBlocks (rendered.Span);
		Assert.AreEqual (rendered.Length, audioOffset);
		Assert.AreEqual ("0, 1", string.Join (", ", blocks.Select (block => block.Type)));
		Assert.IsGreaterThan (0, blocks[1].Body.Length);
		Assert.IsTrue (blocks[1].Body.All (value => value == 0), "padding is zero bytes");
	}

	[TestMethod]
	public void Read_WithSeekTable_PreservesBlock ()
	{
		var data = TestBuilders.Flac.CreateWithSeekTable ();

		var result = FlacFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.HasCount (1, result.File!.PreservedBlocks);
		Assert.AreEqual (FlacBlockType.SeekTable, result.File.PreservedBlocks[0].BlockType);
	}

	[TestMethod]
	public void Read_WithApplicationBlock_PreservesBlock ()
	{
		var data = TestBuilders.Flac.CreateWithApplicationBlock ();

		var result = FlacFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.HasCount (1, result.File!.PreservedBlocks);
		Assert.AreEqual (FlacBlockType.Application, result.File.PreservedBlocks[0].BlockType);
	}

	[TestMethod]
	public void Render_WithSeekTable_PreservesSeekTable ()
	{
		var data = TestBuilders.Flac.CreateWithSeekTable ();
		var result = FlacFile.Read (data);
		var file = result.File!;

		file.Title = "New Title";

		var rendered = file.Render (data);
		var reResult = FlacFile.Read (rendered.Span);

		Assert.IsTrue (reResult.IsSuccess);
		Assert.HasCount (1, reResult.File!.PreservedBlocks);
		Assert.AreEqual (FlacBlockType.SeekTable, reResult.File.PreservedBlocks[0].BlockType);
		Assert.AreEqual (result.File!.PreservedBlocks[0].Data.Length, reResult.File.PreservedBlocks[0].Data.Length);
		AssertKeepsBlocks (data, rendered.Span, 3);
	}

	[TestMethod]
	public void Render_WithApplicationBlock_PreservesApplicationBlock ()
	{
		var data = TestBuilders.Flac.CreateWithApplicationBlock ();
		var result = FlacFile.Read (data);
		var file = result.File!;

		file.Title = "New Title";

		var rendered = file.Render (data);
		var reResult = FlacFile.Read (rendered.Span);

		Assert.IsTrue (reResult.IsSuccess);
		Assert.HasCount (1, reResult.File!.PreservedBlocks);
		Assert.AreEqual (FlacBlockType.Application, reResult.File.PreservedBlocks[0].BlockType);
		CollectionAssert.AreEqual (
			result.File!.PreservedBlocks[0].Data.Span.Slice (0, 4).ToArray (),
			reResult.File.PreservedBlocks[0].Data.Span.Slice (0, 4).ToArray ());
		AssertKeepsBlocks (data, rendered.Span, 2);
	}

	[TestMethod]
	public void Render_WithMultiplePreservedBlocks_PreservesAll ()
	{
		var data = TestBuilders.Flac.CreateWithSeekTableAndApplication ();
		var result = FlacFile.Read (data);
		var file = result.File!;

		file.Title = "Modified";

		var rendered = file.Render (data);
		var reResult = FlacFile.Read (rendered.Span);

		Assert.IsTrue (reResult.IsSuccess);
		Assert.HasCount (2, reResult.File!.PreservedBlocks);
		AssertKeepsBlocks (data, rendered.Span, 3, 2);
	}

	// The blocks of the given types (2 APPLICATION, 3 SEEKTABLE; RFC 9639 §8.4, §8.5), named in the order the source
	// holds them, which a tag edit has no reason to touch, are in the saved file byte for byte and in that order. Both files are walked without
	// the library (XiphSpec.FlacBlocks).
	static void AssertKeepsBlocks (ReadOnlySpan<byte> source, ReadOnlySpan<byte> saved, params byte[] types)
	{
		static string Describe (List<(byte Type, byte[] Body)> blocks, byte[] types) =>
			string.Join (" | ", blocks.Where (block => types.Contains (block.Type)).Select (block => $"{block.Type}:{Convert.ToHexString (block.Body)}"));

		var before = Describe (XiphSpec.FlacBlocks (source).Blocks, types);
		var after = Describe (XiphSpec.FlacBlocks (saved).Blocks, types);
		// The source holds exactly these blocks of these types, in this order: one of each type named, so a second
		// block of one type cannot stand in for a missing block of another.
		Assert.AreEqual (
			string.Join (",", types),
			string.Join (",", XiphSpec.FlacBlocks (source).Blocks.Select (block => block.Type).Where (type => types.Contains (type))),
			"the source's blocks of the types named, in order");
		Assert.AreEqual (types.Length, types.Distinct ().Count (), "each type is named once");
		Assert.AreEqual (before, after);
	}

	// ===========================================================================
	// MD5 Signature Tests
	// ===========================================================================

	[TestMethod]
	public void AudioMd5Signature_WithZeroMd5_ReturnsZeros ()
	{
		var data = TestBuilders.Flac.CreateWithMd5 ();

		var result = FlacFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		var md5 = result.File!.AudioMd5Signature;
		Assert.AreEqual (16, md5.Length);
		for (var i = 0; i < 16; i++)
			Assert.AreEqual (0, md5[i]);
	}

	[TestMethod]
	public void AudioMd5Signature_WithNonZeroMd5_ReturnsCorrectBytes ()
	{
		var expectedMd5 = new byte[] { 0x01, 0x23, 0x45, 0x67, 0x89, 0xAB, 0xCD, 0xEF, 0xFE, 0xDC, 0xBA, 0x98, 0x76, 0x54, 0x32, 0x10 };
		var data = TestBuilders.Flac.CreateWithMd5 (expectedMd5);

		var result = FlacFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		var md5 = result.File!.AudioMd5Signature;
		Assert.AreEqual (16, md5.Length);
		for (var i = 0; i < 16; i++)
			Assert.AreEqual (expectedMd5[i], md5[i]);
	}

	[TestMethod]
	public void AudioMd5SignatureHex_WithZeroMd5_ReturnsZeroString ()
	{
		var data = TestBuilders.Flac.CreateWithMd5 ();

		var result = FlacFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual ("00000000000000000000000000000000", result.File!.AudioMd5SignatureHex);
	}

	[TestMethod]
	public void AudioMd5SignatureHex_WithNonZeroMd5_ReturnsCorrectHexString ()
	{
		var md5 = new byte[] { 0x01, 0x23, 0x45, 0x67, 0x89, 0xAB, 0xCD, 0xEF, 0xFE, 0xDC, 0xBA, 0x98, 0x76, 0x54, 0x32, 0x10 };
		var data = TestBuilders.Flac.CreateWithMd5 (md5);

		var result = FlacFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual ("0123456789abcdeffedcba9876543210", result.File!.AudioMd5SignatureHex);
	}

	[TestMethod]
	public void HasAudioMd5Signature_WithZeroMd5_ReturnsFalse ()
	{
		var data = TestBuilders.Flac.CreateWithMd5 ();

		var result = FlacFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.IsFalse (result.File!.HasAudioMd5Signature);
	}

	[TestMethod]
	public void HasAudioMd5Signature_WithNonZeroMd5_ReturnsTrue ()
	{
		var md5 = new byte[] { 0x01, 0x23, 0x45, 0x67, 0x89, 0xAB, 0xCD, 0xEF, 0xFE, 0xDC, 0xBA, 0x98, 0x76, 0x54, 0x32, 0x10 };
		var data = TestBuilders.Flac.CreateWithMd5 (md5);

		var result = FlacFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.IsTrue (result.File!.HasAudioMd5Signature);
	}

	[TestMethod]
	public void HasAudioMd5Signature_WithSingleNonZeroByte_ReturnsTrue ()
	{
		// MD5 with only the last byte non-zero
		var md5 = new byte[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0x01 };
		var data = TestBuilders.Flac.CreateWithMd5 (md5);

		var result = FlacFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.IsTrue (result.File!.HasAudioMd5Signature);
	}

	// ===========================================================================
	// STREAMINFO Block/Frame Size Tests
	// ===========================================================================

	[TestMethod]
	public void MinBlockSize_ReturnsCorrectValue ()
	{
		// Default test files use 4096 for block sizes
		var data = TestBuilders.Flac.CreateMinimal ();

		var result = FlacFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (4096, result.File!.MinBlockSize);
	}

	[TestMethod]
	public void MaxBlockSize_ReturnsCorrectValue ()
	{
		var data = TestBuilders.Flac.CreateMinimal ();

		var result = FlacFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (4096, result.File!.MaxBlockSize);
	}

	[TestMethod]
	public void MinFrameSize_WithZeroValue_ReturnsZero ()
	{
		// Default test files use 0 for frame sizes (unknown)
		var data = TestBuilders.Flac.CreateMinimal ();

		var result = FlacFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (0, result.File!.MinFrameSize);
	}

	[TestMethod]
	public void MaxFrameSize_WithZeroValue_ReturnsZero ()
	{
		var data = TestBuilders.Flac.CreateMinimal ();

		var result = FlacFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (0, result.File!.MaxFrameSize);
	}

	[TestMethod]
	public void MinBlockSize_WithCustomValue_ReturnsCorrectValue ()
	{
		var data = TestBuilders.Flac.CreateWithBlockAndFrameSizes (
			minBlockSize: 576,
			maxBlockSize: 4608,
			minFrameSize: 1234,
			maxFrameSize: 56789);

		var result = FlacFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (576, result.File!.MinBlockSize);
	}

	[TestMethod]
	public void MaxBlockSize_WithCustomValue_ReturnsCorrectValue ()
	{
		var data = TestBuilders.Flac.CreateWithBlockAndFrameSizes (
			minBlockSize: 576,
			maxBlockSize: 4608,
			minFrameSize: 1234,
			maxFrameSize: 56789);

		var result = FlacFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (4608, result.File!.MaxBlockSize);
	}

	[TestMethod]
	public void MinFrameSize_WithCustomValue_ReturnsCorrectValue ()
	{
		var data = TestBuilders.Flac.CreateWithBlockAndFrameSizes (
			minBlockSize: 576,
			maxBlockSize: 4608,
			minFrameSize: 1234,
			maxFrameSize: 56789);

		var result = FlacFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (1234, result.File!.MinFrameSize);
	}

	[TestMethod]
	public void MaxFrameSize_WithCustomValue_ReturnsCorrectValue ()
	{
		var data = TestBuilders.Flac.CreateWithBlockAndFrameSizes (
			minBlockSize: 576,
			maxBlockSize: 4608,
			minFrameSize: 1234,
			maxFrameSize: 56789);

		var result = FlacFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (56789, result.File!.MaxFrameSize);
	}

	[TestMethod]
	public void MaxFrameSize_WithMaxValue_ReturnsCorrectValue ()
	{
		// Max frame size is 24 bits = 0xFFFFFF = 16777215
		var data = TestBuilders.Flac.CreateWithBlockAndFrameSizes (
			minBlockSize: 16,
			maxBlockSize: 65535,
			minFrameSize: 0xFFFFFF,
			maxFrameSize: 0xFFFFFF);

		var result = FlacFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (16777215, result.File!.MinFrameSize);
		Assert.AreEqual (16777215, result.File!.MaxFrameSize);
	}

	[TestMethod]
	public void BlockSizes_WithMaxValue_ReturnsCorrectValue ()
	{
		// Block sizes are 16 bits = 0xFFFF = 65535
		var data = TestBuilders.Flac.CreateWithBlockAndFrameSizes (
			minBlockSize: 65535,
			maxBlockSize: 65535,
			minFrameSize: 0,
			maxFrameSize: 0);

		var result = FlacFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (65535, result.File!.MinBlockSize);
		Assert.AreEqual (65535, result.File!.MaxBlockSize);
	}
}
