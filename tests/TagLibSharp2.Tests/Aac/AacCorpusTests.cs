// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Aac;
using TagLibSharp2.Tests.Kit;

namespace TagLibSharp2.Tests.Aac;

/// <summary>
/// A real ADTS file from the corpus. The test is inconclusive where <see cref="Corpus.Variable"/> does not name the
/// file.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Aac")]
public sealed class AacCorpusTests
{
	// taglib-samples/sample.aac: 149,869 bytes, a 1,261-byte ID3v2.3 tag, ADTS frames, then a 128-byte ID3v1 tag.
	// ffprobe 9.1 and MediaInfo 26.12: AAC LC, 44,100 Hz, 2 channels.
	// The frame count is from a walk of the file by hand, each ADTS header giving the length of its frame (ISO/IEC
	// 13818-7 §6.2, aac_frame_length): 316 frames from offset 1,261 to 149,467. The header at 149,467 states 456 bytes
	// where 274 are left before the ID3v1 tag, so it is not a whole frame. 316 frames of 1024 samples at 44,100 Hz are
	// 7.337506 s. (ffprobe's 6.44 s is an estimate from a bit rate, not a count.)
	[TestMethod]
	public void Corpus_SampleAac_CountsTheWholeAdtsFrames ()
	{
		var path = Corpus.Sample ("taglib-samples/sample.aac");

		var file = AacFile.Read (File.ReadAllBytes (path)).File!;

		var audio = file.Properties!;
		Assert.AreEqual (AacStreamFormat.Adts, audio.StreamFormat);
		Assert.AreEqual (AacProfile.LowComplexity, audio.Profile);
		Assert.AreEqual (44100, audio.SampleRate);
		Assert.AreEqual (2, audio.Channels);
		Assert.AreEqual (316, audio.FrameCount);
		Assert.AreEqual (316 * 1024.0 / 44100, audio.Duration.TotalSeconds, 0.000001);
		Assert.AreEqual (1261, file.Id3v2Size);
		// ExifTool 13.71: the ID3v2.3 title and artist, and the ID3v1 album.
		Assert.AreEqual ("AAC title", file.Id3v2Tag!.Title);
		Assert.AreEqual ("AAC artist", file.Id3v2Tag.Artist);
		Assert.AreEqual ("AAC album", file.Id3v1Tag!.Album);
	}
}
