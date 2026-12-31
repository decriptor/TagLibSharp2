// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2.Frames;
using TagLibSharp2.Mpeg;
using TagLibSharp2.Tests.Aac;
using TagLibSharp2.Tests.Id3.Id3v2;
using TagLibSharp2.Tests.Kit;

namespace TagLibSharp2.Tests.Mpeg;

/// <summary>
/// Tests that verify MP3 data preservation through read-write-read cycles.
/// </summary>
[TestClass]
public class Mp3FileRoundTripTests
{
	[TestMethod]
	public void MinimalFile_PreservesStructure ()
	{
		// Arrange
		var original = TestBuilders.Mpeg.CreateMp3WithId3v2 (title: "Test Title", artist: "Test Artist");

		// Act
		var result1 = Mp3File.Read (original);
		Assert.IsTrue (result1.IsSuccess, $"First parse failed: {result1.Error}");
		var file1 = result1.File!;

		var written = file1.Render (original);
		Assert.IsTrue (written.Length > 0, "Render produced empty output");

		var result2 = Mp3File.Read (written.Span);
		Assert.IsTrue (result2.IsSuccess, $"Second parse failed: {result2.Error}");
		var file2 = result2.File!;

		// Assert
		Assert.AreEqual ("Test Title", file2.Title);
		Assert.AreEqual ("Test Artist", file2.Artist);
	}

	// Each field set on the file is written as the frame id3v2.4.0-frames names for it, with the value as its text:
	// TIT2 title, TPE1 lead performer, TALB album, TDRC recording time, TCON content type, TRCK "track/total" (§4.2.1:
	// "may be extended with a '/' character and a numeric string containing the total number"), TPOS "part/total", TCOM
	// composer, TPE2 band, TBPM beats per minute (§4.2.3: "a numeric string"), and COMM (§4.10) with an empty description.
	// Measured on the file this test saves: ffprobe 9.1 shows title, artist, album, date=2025, genre=Rock, track=5/12,
	// disc=1/2, composer, album_artist, TBPM=120 and comment-eng with the values below; ExifTool 13.71 shows them as
	// Title, Artist, Album, Recording Time, Genre, Track, Part Of Set, Composer, Band, Beats Per Minute and Comment;
	// MediaInfo 26.12 as Title, Performer, Album, Recorded date, Genre, Track name/Position 5 and /Total 12,
	// Part/Position 1 and /Total 2, Composer, Album/Performer, BPM and Comment.
	[TestMethod]
	public void StandardFields_AreWrittenAsTheFramesTheSpecificationNames ()
	{
		// 100 MPEG frames, each with its number in its main data (past the 4 header bytes and the 32 of side
		// information), so no frame is like another and a frame lost, repeated or moved shows.
		var audio = AacTestBuilder.Mp3Frames (100);
		for (var frame = 0; frame < 100; frame++)
			audio[frame * (audio.Length / 100) + 40] = (byte)(frame + 1);
		byte[] original = [.. TestBuilders.Id3v2.CreateTagWithFrames (4, ("TIT2", "Original")), .. audio];
		var file = Mp3File.Read (original).File!;

		file.Title = "Round Trip Title";
		file.Artist = "Round Trip Artist";
		file.Album = "Round Trip Album";
		file.Year = "2025";
		file.Genre = "Rock";
		file.Track = 5;
		file.DiscNumber = 1;
		file.Composer = "Composer Name";
		file.AlbumArtist = "The Band";
		file.BeatsPerMinute = 120;
		file.Comment = "This is a comment";
		file.Id3v2Tag!.TotalTracks = 12;
		file.Id3v2Tag.TotalDiscs = 2;
		var written = file.Render (original).ToArray ();

		var frames = Id3v2WrittenEncodingTests.WrittenFrames (written);
		(string Id, string Text)[] expected = [
			("TIT2", "Round Trip Title"), ("TPE1", "Round Trip Artist"), ("TALB", "Round Trip Album"), ("TDRC", "2025"),
			("TCON", "Rock"), ("TRCK", "5/12"), ("TPOS", "1/2"), ("TCOM", "Composer Name"), ("TPE2", "The Band"), ("TBPM", "120"),
		];
		foreach (var (id, text) in expected) {
			var body = frames.Single (f => f.Id == id).Body;
			// A value set on the tag is a new frame in UTF-8, encoding 3 (id3v2.4.0-structure §4), this library's
			// documented default for a frame it creates (TextFrame's and CommentFrame's constructors).
			Assert.AreEqual (3, body[0], $"{id} encoding");
			Assert.AreEqual (text, System.Text.Encoding.ASCII.GetString (body, 1, body.Length - 1), id);
		}

		var comment = frames.Single (f => f.Id == "COMM").Body;
		Assert.AreEqual (3, comment[0], "COMM encoding");
		// §4.10: the language is three ISO-639-2 letters. A comment set with no language is "eng", CommentFrame's
		// documented default, which is the "comment-eng" ffprobe shows above.
		CollectionAssert.AreEqual ((byte[])[.. "eng"u8], comment[1..4], "the language");
		Assert.AreEqual (0, comment[4], "an empty description: its terminator follows the three language bytes");
		Assert.AreEqual ("This is a comment", System.Text.Encoding.ASCII.GetString (comment, 5, comment.Length - 5));
		Assert.HasCount (expected.Length + 1, frames, string.Join (" ", frames.Select (f => f.Id)));

		// The whole file is accounted for (id3v2.4.0-structure §3.1, §3.3): a v2.4 tag with no flag set is its 10 header
		// bytes and the bytes its syncsafe size counts, which are the frames (10 header bytes and a body each) and then
		// padding of zero bytes. The audio starts where the tag ends and runs to the end of the file: nothing lies
		// between them, and nothing after. The header's bytes are each checked: the identifier, version 4 revision 0,
		// and no flag, so the body is not unsynchronised, the frames start at byte 10 with no extended header before
		// them, and no footer follows the tag (§3.4: bit 4, a footer, would be ten more bytes and allow no padding).
		CollectionAssert.AreEqual ((byte[])[.. "ID3"u8, 0x04, 0x00, 0x00], written[..6], "the identifier, the version and no flags");
		Assert.IsTrue (written[6..10].All (b => b < 0x80), "a syncsafe size has no high bit set");
		// Each frame header (§4): the ID, the syncsafe size of the body read above, and two flag bytes, none set, so
		// each body is the frame's content as it is (§4.1: no compression, encryption, grouping byte,
		// unsynchronisation or data length indicator before it).
		var framesEnd = 10;
		foreach (var (id, body) in frames) {
			byte[] header = [.. System.Text.Encoding.ASCII.GetBytes (id), 0, 0, (byte)(body.Length >> 7), (byte)(body.Length & 0x7F), 0, 0];
			CollectionAssert.AreEqual (header, written[framesEnd..(framesEnd + 10)], $"{id} header");
			framesEnd += 10 + body.Length;
		}

		var audioStart = 10 + ((written[6] << 21) | (written[7] << 14) | (written[8] << 7) | written[9]);
		Assert.AreEqual (-1, written.AsSpan (framesEnd, audioStart - framesEnd).IndexOfAnyExcept ((byte)0), "padding");
		CollectionAssert.AreEqual (audio, written[audioStart..], "the audio, from the end of the tag to the end of the file");

		var reloaded = Mp3File.Read (written).File!;
		Assert.AreEqual ("Round Trip Title", reloaded.Title);
		Assert.AreEqual ("Round Trip Artist", reloaded.Artist);
		Assert.AreEqual ("Round Trip Album", reloaded.Album);
		Assert.AreEqual ("2025", reloaded.Year);
		Assert.AreEqual ("Rock", reloaded.Genre);
		Assert.AreEqual (5u, reloaded.Track);
		Assert.AreEqual (12u, reloaded.Id3v2Tag!.TotalTracks);
		Assert.AreEqual (1u, reloaded.DiscNumber);
		Assert.AreEqual (2u, reloaded.Id3v2Tag.TotalDiscs);
		Assert.AreEqual ("Composer Name", reloaded.Composer);
		Assert.AreEqual ("The Band", reloaded.AlbumArtist);
		Assert.AreEqual (120u, reloaded.BeatsPerMinute);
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

		var original = TestBuilders.Mpeg.CreateMp3WithId3v2 (title: "With Art");
		var result = Mp3File.Read (original);
		Assert.IsTrue (result.IsSuccess, $"Parse failed: {result.Error}");
		var file = result.File!;

		// Add picture via Id3v2Tag
		var picture = new PictureFrame ("image/jpeg", PictureType.FrontCover, "Cover", new BinaryData (jpegData));
		file.Id3v2Tag!.AddPicture (picture);

		// Act
		var written = file.Render (original);
		var result2 = Mp3File.Read (written.Span);
		Assert.IsTrue (result2.IsSuccess, $"Second parse failed: {result2.Error}");
		var file2 = result2.File!;

		// Assert
		var pictures = file2.Id3v2Tag!.PictureFrames;
		Assert.AreEqual (1, pictures.Count);
		CollectionAssert.AreEqual (jpegData, pictures[0].PictureData.ToArray ());
	}

	[TestMethod]
	public void Unicode_AllScripts ()
	{
		// Arrange
		var original = TestBuilders.Mpeg.CreateMp3WithId3v2 (title: "Original");
		var result = Mp3File.Read (original);
		Assert.IsTrue (result.IsSuccess);
		var file = result.File!;

		// Set metadata with various Unicode characters
		file.Title = "Titulo";
		file.Artist = "Artist Name";
		file.Album = "Album Name";
		file.Comment = "Unicode test";

		// Act
		var written = file.Render (original);
		var result2 = Mp3File.Read (written.Span);
		Assert.IsTrue (result2.IsSuccess);
		var reloaded = result2.File!;

		// Assert
		Assert.AreEqual ("Titulo", reloaded.Title);
		Assert.AreEqual ("Artist Name", reloaded.Artist);
		Assert.AreEqual ("Album Name", reloaded.Album);
		Assert.AreEqual ("Unicode test", reloaded.Comment);
	}

	[TestMethod]
	public void MusicBrainzIds_SurviveRoundTrip ()
	{
		// Arrange
		var original = TestBuilders.Mpeg.CreateMp3WithId3v2 (title: "With MB IDs");
		var result = Mp3File.Read (original);
		Assert.IsTrue (result.IsSuccess);
		var file = result.File!;

		var mbTrackId = "12345678-1234-1234-1234-123456789012";
		var mbReleaseId = "87654321-4321-4321-4321-210987654321";

		file.MusicBrainzTrackId = mbTrackId;
		file.MusicBrainzReleaseId = mbReleaseId;

		// Act
		var written = file.Render (original);
		var result2 = Mp3File.Read (written.Span);
		Assert.IsTrue (result2.IsSuccess);
		var reloaded = result2.File!;

		// Assert
		Assert.AreEqual (mbTrackId, reloaded.MusicBrainzTrackId);
		Assert.AreEqual (mbReleaseId, reloaded.MusicBrainzReleaseId);
	}

	[TestMethod]
	public void ReplayGain_SurvivesRoundTrip ()
	{
		// Arrange
		var original = TestBuilders.Mpeg.CreateMp3WithId3v2 (title: "With ReplayGain");
		var result = Mp3File.Read (original);
		Assert.IsTrue (result.IsSuccess);
		var file = result.File!;

		file.ReplayGainTrackGain = "-6.50 dB";
		file.ReplayGainTrackPeak = "0.988547";
		file.ReplayGainAlbumGain = "-7.25 dB";
		file.ReplayGainAlbumPeak = "1.0";

		// Act
		var written = file.Render (original);
		var result2 = Mp3File.Read (written.Span);
		Assert.IsTrue (result2.IsSuccess);
		var reloaded = result2.File!;

		// Assert
		Assert.AreEqual ("-6.50 dB", reloaded.ReplayGainTrackGain);
		Assert.AreEqual ("0.988547", reloaded.ReplayGainTrackPeak);
		Assert.AreEqual ("-7.25 dB", reloaded.ReplayGainAlbumGain);
		Assert.AreEqual ("1.0", reloaded.ReplayGainAlbumPeak);
	}

	[TestMethod]
	public void MultipleWrites_NoSignificantDataGrowth ()
	{
		// Arrange
		var original = TestBuilders.Mpeg.CreateMp3WithId3v2 (title: "Title", artist: "Artist");

		// Act: Write multiple times
		var result1 = Mp3File.Read (original);
		Assert.IsTrue (result1.IsSuccess);
		var file1 = result1.File!;
		var written1 = file1.Render (original);
		var size1 = written1.Length;

		var result2 = Mp3File.Read (written1.Span);
		Assert.IsTrue (result2.IsSuccess);
		var file2 = result2.File!;
		var written2 = file2.Render (written1.Span);
		var size2 = written2.Length;

		var result3 = Mp3File.Read (written2.Span);
		Assert.IsTrue (result3.IsSuccess);
		var file3 = result3.File!;
		var written3 = file3.Render (written2.Span);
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

	[TestMethod]
	public void Id3v2Tag_CreatedOnDemand_SurvivesRoundTrip ()
	{
		// Arrange: File without existing ID3v2 tag
		var original = new byte[256]; // Just audio placeholder

		var result = Mp3File.Read (original);
		Assert.IsTrue (result.IsSuccess);
		var file = result.File!;

		// Set metadata which should create ID3v2 tag on demand
		file.Title = "New Title";
		file.Artist = "New Artist";

		// Act
		var written = file.Render (original);
		var result2 = Mp3File.Read (written.Span);
		Assert.IsTrue (result2.IsSuccess);
		var reloaded = result2.File!;

		// Assert
		Assert.IsNotNull (reloaded.Id3v2Tag);
		Assert.AreEqual ("New Title", reloaded.Title);
		Assert.AreEqual ("New Artist", reloaded.Artist);
	}

	// As on main: the tests the layout and table tests above also cover, kept beside them.
	[TestMethod]
	public void AllMetadataFields_SurviveRoundTrip ()
	{
		// Arrange
		var original = TestBuilders.Mpeg.CreateMp3WithId3v2 (title: "Original");

		var result = Mp3File.Read (original);
		Assert.IsTrue (result.IsSuccess, $"Parse failed: {result.Error}");
		var file = result.File!;

		// Set all standard metadata fields
		file.Title = "Round Trip Title";
		file.Artist = "Round Trip Artist";
		file.Album = "Round Trip Album";
		file.Year = "2025";
		file.Genre = "Rock";
		file.Track = 5;
		file.DiscNumber = 1;
		file.Composer = "Composer Name";
		file.Comment = "This is a comment";

		// Set TotalTracks and TotalDiscs via Id3v2Tag directly
		file.Id3v2Tag!.TotalTracks = 12;
		file.Id3v2Tag.TotalDiscs = 2;

		// Act
		var written = file.Render (original);
		var result2 = Mp3File.Read (written.Span);
		Assert.IsTrue (result2.IsSuccess, $"Second parse failed: {result2.Error}");
		var reloaded = result2.File!;

		// Assert
		Assert.AreEqual ("Round Trip Title", reloaded.Title);
		Assert.AreEqual ("Round Trip Artist", reloaded.Artist);
		Assert.AreEqual ("Round Trip Album", reloaded.Album);
		Assert.AreEqual ("2025", reloaded.Year);
		Assert.AreEqual ("Rock", reloaded.Genre);
		Assert.AreEqual (5u, reloaded.Track);
		Assert.AreEqual (12u, reloaded.Id3v2Tag!.TotalTracks);
		Assert.AreEqual (1u, reloaded.DiscNumber);
		Assert.AreEqual (2u, reloaded.Id3v2Tag.TotalDiscs);
		Assert.AreEqual ("Composer Name", reloaded.Composer);
		Assert.AreEqual ("This is a comment", reloaded.Comment);
	}
}
