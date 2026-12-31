// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Xiph;

namespace TagLibSharp2.Tests.Xiph;

[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Flac")]
public class FlacCueSheetTests
{
	[TestMethod]
	public void Constructor_SetsDefaults ()
	{
		var cueSheet = new FlacCueSheet ();

		Assert.IsEmpty (cueSheet.Tracks);
		Assert.AreEqual ("", cueSheet.MediaCatalogNumber);
		Assert.AreEqual ((ulong)0, cueSheet.LeadInSamples);
		Assert.IsFalse (cueSheet.IsCompactDisc);
	}

	[TestMethod]
	public void AddTrack_AddsTrack ()
	{
		var cueSheet = new FlacCueSheet ();
		var track = new FlacCueSheetTrack (1, 0);

		cueSheet.AddTrack (track);

		Assert.HasCount (1, cueSheet.Tracks);
		Assert.AreEqual (1, cueSheet.Tracks[0].TrackNumber);
	}

	[TestMethod]
	public void ClearTracks_RemovesAllTracks ()
	{
		var cueSheet = new FlacCueSheet ();
		cueSheet.AddTrack (new FlacCueSheetTrack (1, 0));
		cueSheet.AddTrack (new FlacCueSheetTrack (2, 44100));

		cueSheet.ClearTracks ();

		Assert.IsEmpty (cueSheet.Tracks);
	}

	[TestMethod]
	public void Read_MinimalCueSheet_Succeeds ()
	{
		// Build minimal CUESHEET: catalog(128) + lead-in(8) + flags(1) + reserved(258) + numTracks(1) + leadout track(36)
		// Total minimum = 396 + 36 = 432 bytes
		var data = BuildMinimalCueSheet ();

		var result = FlacCueSheet.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.IsNotNull (result.CueSheet);
	}

	[TestMethod]
	public void Read_TooShort_ReturnsFailure ()
	{
		var data = new byte[10]; // Way too short

		var result = FlacCueSheet.Read (data);

		Assert.IsFalse (result.IsSuccess);
	}

	[TestMethod]
	public void Read_WithCatalogNumber_ParsesCatalog ()
	{
		var data = BuildCueSheetWithCatalog ("1234567890123");

		var result = FlacCueSheet.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual ("1234567890123", result.CueSheet!.MediaCatalogNumber);
	}

	[TestMethod]
	public void Read_CompactDiscFlag_ParsesFlag ()
	{
		var data = BuildMinimalCueSheet (isCompactDisc: true);

		var result = FlacCueSheet.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.IsTrue (result.CueSheet!.IsCompactDisc);
	}

	[TestMethod]
	public void Read_WithLeadIn_ParsesLeadIn ()
	{
		var data = BuildMinimalCueSheet (leadInSamples: 88200); // 2 seconds at 44.1kHz

		var result = FlacCueSheet.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual ((ulong)88200, result.CueSheet!.LeadInSamples);
	}

	[TestMethod]
	public void Read_WithTracks_ParsesTracks ()
	{
		var cueSheet = new FlacCueSheet {
			MediaCatalogNumber = "1234567890123",
			IsCompactDisc = true,
			LeadInSamples = 88200
		};

		// Track 1 at offset 0
		var track1 = new FlacCueSheetTrack (1, 0);
		track1.AddIndex (new FlacCueSheetIndex (1, 0));
		cueSheet.AddTrack (track1);

		// Track 2 at 5 minutes
		var track2 = new FlacCueSheetTrack (2, 44100 * 60 * 5);
		track2.AddIndex (new FlacCueSheetIndex (1, 0));
		cueSheet.AddTrack (track2);

		// Lead-out track (track 170 for CD audio)
		var leadOut = new FlacCueSheetTrack (170, 44100 * 60 * 10);
		cueSheet.AddTrack (leadOut);

		var rendered = cueSheet.Render ();
		var result = FlacCueSheet.Read (rendered.Span);

		Assert.IsTrue (result.IsSuccess);
		Assert.HasCount (3, result.CueSheet!.Tracks);
		Assert.AreEqual (1, result.CueSheet.Tracks[0].TrackNumber);
		Assert.AreEqual (2, result.CueSheet.Tracks[1].TrackNumber);
		Assert.AreEqual (170, result.CueSheet.Tracks[2].TrackNumber);
	}

	[TestMethod]
	public void RenderContent_RoundTrips ()
	{
		var cueSheet = new FlacCueSheet {
			MediaCatalogNumber = "1234567890123",
			IsCompactDisc = true,
			LeadInSamples = 88200
		};

		var track = new FlacCueSheetTrack (1, 0) { Isrc = "USRC17607839" };
		track.AddIndex (new FlacCueSheetIndex (0, 0)); // Pre-gap
		track.AddIndex (new FlacCueSheetIndex (1, 150 * 588)); // Index 1
		cueSheet.AddTrack (track);

		cueSheet.AddTrack (new FlacCueSheetTrack (170, 44100 * 60 * 5)); // Lead-out

		var rendered = cueSheet.Render ();
		var result = FlacCueSheet.Read (rendered.Span);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual ("1234567890123", result.CueSheet!.MediaCatalogNumber);
		Assert.IsTrue (result.CueSheet.IsCompactDisc);
		Assert.AreEqual ((ulong)88200, result.CueSheet.LeadInSamples);
		Assert.HasCount (2, result.CueSheet.Tracks);
		Assert.AreEqual ("USRC17607839", result.CueSheet.Tracks[0].Isrc);
		Assert.HasCount (2, result.CueSheet.Tracks[0].Indices);
	}

	// A CUESHEET block body written from RFC 9639 §8.7, with no library code: the media catalog number (128 bytes,
	// NUL-padded), the lead-in samples (64 bits big-endian), a byte whose top bit says the sheet is a compact disc's,
	// 258 reserved bytes, the number of tracks, then each track: its offset in samples (64 bits), its number, its ISRC
	// (12 bytes, all NUL when absent), a byte whose top bit is 0 for audio and 1 for non-audio and whose next bit is
	// pre-emphasis, 13 reserved bytes, the number of index points, then each index point: its offset in samples from
	// the track's (64 bits), its number and 3 reserved bytes.
	//
	// The sheet is a valid CD-DA one (§8.7: a lead-in of two seconds or more; track and index offsets divisible by
	// 588; a track's first index point numbered 0 or 1 and the rest counting up; the lead-out track numbered 170 with
	// no index points): track 1 at sample 2940 (5 × 588), audio with pre-emphasis, ISRC USRC17607839, index 0 at 0 and
	// index 1 at 176400 (300 × 588); track 2 at 588000 (1000 × 588), non-audio without pre-emphasis, no ISRC, index 1
	// at 0 and index 2 at 117600 (200 × 588); the lead-out at 1176000 (2000 × 588).
	static byte[] SpecCueSheet ()
	{
		static byte[] U64 (ulong value)
		{
			var bytes = new byte[8];
			System.Buffers.Binary.BinaryPrimitives.WriteUInt64BigEndian (bytes, value);
			return bytes;
		}

		static byte[] Index (ulong offset, byte number) => [.. U64 (offset), number, 0, 0, 0];

		static byte[] Track (ulong offset, byte number, byte[] isrc, byte flags, params byte[][] indexPoints) =>
			[.. U64 (offset), number, .. isrc, flags, .. new byte[13], (byte)indexPoints.Length, .. indexPoints.SelectMany (point => point)];

		return [
			.. "1234567890123"u8, .. new byte[128 - 13],
			.. U64 (88200),
			0x80, .. new byte[258],
			3,
			.. Track (2940, 1, "USRC17607839"u8.ToArray (), 0x40, Index (0, 0), Index (176400, 1)),
			.. Track (588000, 2, new byte[12], 0x80, Index (0, 1), Index (117600, 2)),
			.. Track (1176000, 170, new byte[12], 0x00)];
	}

	static string Describe (FlacCueSheet sheet) =>
		$"catalog {sheet.MediaCatalogNumber}, lead-in {sheet.LeadInSamples}, cd {sheet.IsCompactDisc}"
		+ string.Concat (sheet.Tracks.Select (track =>
			$"; track {track.TrackNumber} at {track.Offset}, isrc '{track.Isrc}', audio {track.IsAudio}, pre-emphasis {track.HasPreEmphasis}"
			+ string.Concat (track.Indices.Select (index => $", index {index.IndexNumber} at {index.Offset}"))));

	// What SpecCueSheet holds, field by field, as its comment lists them.
	const string SpecCueSheetFields =
		"catalog 1234567890123, lead-in 88200, cd True"
		+ "; track 1 at 2940, isrc 'USRC17607839', audio True, pre-emphasis True, index 0 at 0, index 1 at 176400"
		+ "; track 2 at 588000, isrc '', audio False, pre-emphasis False, index 1 at 0, index 2 at 117600"
		+ "; track 170 at 1176000, isrc '', audio True, pre-emphasis False";

	[TestMethod]
	public void Read_ACueSheetWrittenFromTheSpecification_ReadsEveryField ()
	{
		var data = SpecCueSheet ();

		var result = FlacCueSheet.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (SpecCueSheetFields, Describe (result.CueSheet!));
		Assert.AreEqual (data.Length, result.BytesConsumed, "the read takes the whole block");
	}

	[TestMethod]
	public void Render_ACueSheet_WritesTheLayoutOfTheSpecification ()
	{
		var sheet = new FlacCueSheet { MediaCatalogNumber = "1234567890123", LeadInSamples = 88200, IsCompactDisc = true };
		var track1 = new FlacCueSheetTrack (1, 2940) { Isrc = "USRC17607839", IsAudio = true, HasPreEmphasis = true };
		track1.AddIndex (new FlacCueSheetIndex (0, 0));
		track1.AddIndex (new FlacCueSheetIndex (1, 176400));
		var track2 = new FlacCueSheetTrack (2, 588000) { IsAudio = false, HasPreEmphasis = false };
		track2.AddIndex (new FlacCueSheetIndex (1, 0));
		track2.AddIndex (new FlacCueSheetIndex (2, 117600));
		sheet.AddTrack (track1);
		sheet.AddTrack (track2);
		sheet.AddTrack (new FlacCueSheetTrack (170, 1176000) { IsAudio = true });

		var rendered = sheet.Render ().ToArray ();

		var expected = SpecCueSheet ();
		CollectionAssert.AreEqual (expected, rendered, $"expected {Convert.ToHexString (expected)}, rendered {Convert.ToHexString (rendered)}");
	}

	// A save writes the cue sheet from what the read parsed, so a field the read or the render gets wrong changes the
	// file. The saved file is walked with XiphSpec.FlacBlocks (RFC 9639 §8.1), not read back by the library alone.
	[TestMethod]
	public void Save_AFileWithACueSheet_KeepsTheCueSheetBlockAndEveryOtherByte ()
	{
		var streamInfo = TestBuilders.Flac.CreateStreamInfoBody (44100, 2, 16, 1176000);
		var frames = TestBuilders.Flac.Frames (300);
		byte[] original = [
			.. "fLaC"u8,
			.. TestBuilders.Flac.CreateMetadataBlock (0, streamInfo),
			.. TestBuilders.Flac.CreateMetadataBlock (5, SpecCueSheet (), last: true),
			.. frames];
		var file = FlacFile.Read (original).File!;
		file.Title = "Dawn";

		var saved = file.Render (original).ToArray ();

		var (blocks, audioOffset) = XiphSpec.FlacBlocks (saved);
		CollectionAssert.AreEqual (frames, saved[audioOffset..], "the frames follow the block flagged last, unchanged");
		Assert.AreEqual (0, blocks[0].Type, "STREAMINFO is the first block (RFC 9639 §8.1)");
		CollectionAssert.AreEqual (streamInfo, blocks[0].Body, "STREAMINFO");
		var cueSheets = blocks.Where (block => block.Type == 5).ToList ();
		Assert.HasCount (1, cueSheets);
		CollectionAssert.AreEqual (SpecCueSheet (), cueSheets[0].Body, $"the CUESHEET block: {Convert.ToHexString (cueSheets[0].Body)}");
		var comments = blocks.Where (block => block.Type == 4).ToList ();
		Assert.HasCount (1, comments);
		var (_, fields, length) = XiphSpec.CommentHeader (comments[0].Body);
		Assert.AreEqual ("TITLE=Dawn", string.Join ("|", fields));
		Assert.AreEqual (comments[0].Body.Length, length, "a FLAC VORBIS_COMMENT block has no framing bit (RFC 9639 §8.6)");
		// What is left is padding: zero bytes (RFC 9639 §8.3).
		var others = blocks.Skip (1).Where (block => block.Type is not (4 or 5)).ToList ();
		Assert.IsTrue (others.All (block => block.Type == 1 && block.Body.All (value => value == 0)),
			$"blocks other than STREAMINFO, VORBIS_COMMENT, CUESHEET and zero PADDING: types {string.Join (", ", others.Select (block => block.Type))}");

		var reread = FlacFile.Read (saved);
		Assert.IsTrue (reread.IsSuccess, reread.Error);
		Assert.AreEqual ("Dawn", reread.File!.Title);
		Assert.AreEqual (SpecCueSheetFields, Describe (reread.File.CueSheet!));
	}

	// Helper methods to build test data

	static byte[] BuildMinimalCueSheet (bool isCompactDisc = false, ulong leadInSamples = 0) =>
		TestBuilders.Flac.CreateCueSheetBody (isCompactDisc: isCompactDisc, leadInSamples: leadInSamples);

	static byte[] BuildCueSheetWithCatalog (string catalog) =>
		TestBuilders.Flac.CreateCueSheetBody (catalog);
}
