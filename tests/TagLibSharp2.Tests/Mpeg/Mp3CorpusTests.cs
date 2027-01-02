// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Mpeg;
using TagLibSharp2.Tests.Kit;

namespace TagLibSharp2.Tests.Mpeg;

/// <summary>
/// A real MP3 from the corpus, read against what ffprobe 9.1, ExifTool 13.71 and MediaInfo 26.12 show for it. The test
/// is inconclusive where <see cref="Corpus.Variable"/> does not name the file.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Mpeg")]
public sealed class Mp3CorpusTests
{
	// taglib-samples/sample.mp3: 11,815 bytes, written by LAME 3.99r, with an ID3v2.3 tag in front and an ID3v1 tag
	// behind. The three readers agree on every ID3v2 value here; the ID3v1 values are as ExifTool shows that tag.
	[TestMethod]
	public void Corpus_SampleMp3_ReadsTheTagsTheReadersShow ()
	{
		var path = Corpus.Sample ("taglib-samples/sample.mp3");

		var file = Mp3File.Read (File.ReadAllBytes (path)).File!;

		var v2 = file.Id3v2Tag!;
		Assert.AreEqual (3, v2.Version);
		Assert.AreEqual ("Title", v2.Title);
		Assert.AreEqual ("Artist", v2.Artist);
		Assert.AreEqual ("Artist", v2.AlbumArtist);
		Assert.AreEqual ("Album", v2.Album);
		Assert.AreEqual ("2009", v2.Year);
		Assert.AreEqual (1u, v2.Track);
		Assert.AreEqual ("yepa", v2.Comment);
		var v1 = file.Id3v1Tag!;
		Assert.AreEqual ("Title", v1.Title);
		Assert.AreEqual ("Artist", v1.Artist);
		Assert.AreEqual ("Album", v1.Album);
		Assert.AreEqual ("2009", v1.Year);
		Assert.AreEqual ("yepa", v1.Comment);
		Assert.AreEqual (1u, v1.Track);
	}

	// The same file's audio. ExifTool: MPEG version 1, layer 3, 44,100 Hz, single channel, and a Xing header of 78
	// frames and 9,441 bytes. ffprobe and MediaInfo give the same rate and channel count, and ffprobe gives the stream
	// 37,068 bits a second: 9,441 x 8 over 78 x 1152 / 44100 = 2.03755 s. The duration is not compared: the readers
	// take the encoder delay and padding off it (2.000 s), which this library does not do yet (#337).
	[TestMethod]
	public void Corpus_SampleMp3_ReadsTheAudioTheReadersShow ()
	{
		var path = Corpus.Sample ("taglib-samples/sample.mp3");

		var audio = Mp3File.Read (File.ReadAllBytes (path)).File!.Properties!;

		Assert.AreEqual (MpegVersion.Version1, audio.Version);
		Assert.AreEqual (MpegLayer.Layer3, audio.Layer);
		Assert.AreEqual (44100, audio.SampleRate);
		Assert.AreEqual (1, audio.Channels);
		Assert.IsTrue (audio.IsVbr);
		Assert.AreEqual (78u, audio.FrameCount);
		Assert.AreEqual (37, audio.Bitrate);
	}
}
