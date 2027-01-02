// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using TagLibSharp2.Core;
using TagLibSharp2.Matroska;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.Tests.Kit;
using static TagLibSharp2.Tests.TestBuilders.Matroska;

namespace TagLibSharp2.Tests.Matroska;

[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Matroska")]
public partial class MatroskaFileTests
{
	[TestMethod]
	public void Read_AlbumAndTrackTargets_KeepsEachLevel ()
	{
		var file = DocumentWithSegment (TagsElement (
			TagElement (50,
				SimpleTag ("ARTIST", "Album Artist"),
				SimpleTag ("TITLE", "Album Name"),
				SimpleTag ("TOTAL_PARTS", "10")),
			TagElement (30,
				SimpleTag ("TITLE", "Track Name"),
				SimpleTag ("PART_NUMBER", "3"),
				SimpleTag ("TOTAL_PARTS", "7"),
				SimpleTag ("ARTIST", ""))));

		var result = MatroskaFile.Read (file);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual ("Track Name", result.File!.Tag.Title);
		Assert.AreEqual ("Album Name", result.File.Tag.Album);
		Assert.IsNull (result.File.Tag.Artist);
		Assert.AreEqual (0, result.File.Tag.Performers.Length);
		// TOTAL_PARTS counts the parts of the first lower level: 10 tracks on the album, 7 parts in this track.
		Assert.AreEqual (3u, result.File.Tag.Track);
		Assert.AreEqual (10u, result.File.Tag.TotalTracks);
		Assert.IsNull (result.File.Tag.DiscNumber);
		Assert.IsNull (result.File.Tag.TotalDiscs);
		Assert.AreEqual (1, result.File.Tag.AlbumArtists.Length);
		Assert.AreEqual ("Album Artist", result.File.Tag.AlbumArtists[0]);
	}

	[TestMethod]
	public void Read_ExplicitAlbumPartNumber_IsTheDisc_AndVolumeIsNot ()
	{
		var file = DocumentWithSegment (TagsElement (
			TagElement (60, SimpleTag ("PART_NUMBER", "2"), SimpleTag ("TOTAL_PARTS", "4"), SimpleTag ("PART_OFFSET", "9")),
			TagElement (50, SimpleTag ("TOTAL_PARTS", "10"), SimpleTag ("PART_NUMBER", "8")),
			TagElement (30, SimpleTag ("PART_NUMBER", "3"))));

		var tag = MatroskaFile.Read (file).File!.Tag;

		Assert.AreEqual (8u, tag.DiscNumber);
		Assert.AreEqual (4u, tag.TotalDiscs);
		Assert.AreEqual (3u, tag.Track);
		Assert.AreEqual (10u, tag.TotalTracks);
	}

	[TestMethod]
	public void Read_PartOffsetAlone_IsNotADiscNumber ()
	{
		var tag = MatroskaFile.Read (DocumentWithSegment (TagsElement (TagElement (60, SimpleTag ("PART_OFFSET", "2"))))).File!.Tag;

		Assert.IsNull (tag.DiscNumber);
		Assert.IsNull (tag.TotalDiscs);
		Assert.IsNull (tag.Track);
	}

	[TestMethod]
	public void DiscNumber_Set_DoesNotChangeTheTrackNumber ()
	{
		var tag = MatroskaFile.Read (DocumentWithSegment (TagsElement (
			TagElement (60, SimpleTag ("PART_NUMBER", "1"), SimpleTag ("TOTAL_PARTS", "2")),
			TagElement (30, SimpleTag ("PART_NUMBER", "3"), SimpleTag ("TOTAL_PARTS", "10"))))).File!.Tag;

		// No level 50 count, so the level 30 TOTAL_PARTS that TagLib writes is the fallback track total.
		Assert.IsNull (tag.DiscNumber);
		Assert.AreEqual (2u, tag.TotalDiscs);
		Assert.AreEqual (10u, tag.TotalTracks);
		Assert.AreEqual (3u, tag.Track);

		tag.DiscNumber = 2;
		Assert.AreEqual (2u, tag.DiscNumber);
		Assert.AreEqual (3u, tag.Track);
		Assert.AreEqual (10u, tag.TotalTracks);
		Assert.AreEqual (2u, tag.TotalDiscs);

		tag.Track = 4;
		Assert.AreEqual (4u, tag.Track);
		Assert.AreEqual (2u, tag.DiscNumber);

		tag.TotalDiscs = 6;
		Assert.AreEqual (6u, tag.TotalDiscs);
		Assert.AreEqual (2u, tag.DiscNumber);
		Assert.AreEqual (10u, tag.TotalTracks);
		Assert.AreEqual (4u, tag.Track);

		tag.TotalTracks = 11;
		Assert.AreEqual (11u, tag.TotalTracks);
		Assert.AreEqual (6u, tag.TotalDiscs);

		tag.DiscNumber = null;
		Assert.IsNull (tag.DiscNumber);
		Assert.AreEqual (4u, tag.Track);
		Assert.AreEqual (6u, tag.TotalDiscs);
		Assert.AreEqual (11u, tag.TotalTracks);
	}

	[TestMethod]
	public void AlbumTotalParts_IsTheTrackTotal_AndVolumeTotalPartsIsTheDiscTotal ()
	{
		// The spec's "Collection of CD sets": 60 TOTAL_PARTS is the CDs in the set, 50 TOTAL_PARTS the tracks on the CD.
		var tag = MatroskaFile.Read (DocumentWithSegment (TagsElement (
			TagElement (60, SimpleTag ("TOTAL_PARTS", "4")),
			TagElement (50, SimpleTag ("PART_NUMBER", "2"), SimpleTag ("TOTAL_PARTS", "12")),
			TagElement (30, SimpleTag ("PART_NUMBER", "3"))))).File!.Tag;

		Assert.AreEqual (2u, tag.DiscNumber);
		Assert.AreEqual (3u, tag.Track);
		Assert.AreEqual (4u, tag.TotalDiscs);
		Assert.AreEqual (12u, tag.TotalTracks);

		tag.TotalDiscs = 6;
		Assert.AreEqual (6u, tag.TotalDiscs);
		Assert.AreEqual (12u, tag.TotalTracks);
		Assert.AreEqual (2u, tag.DiscNumber);
		Assert.AreEqual (3u, tag.Track);

		tag.TotalTracks = 8;
		Assert.AreEqual (8u, tag.TotalTracks);
		Assert.AreEqual (6u, tag.TotalDiscs);

		tag.TotalTracks = null;
		Assert.IsNull (tag.TotalTracks);
		Assert.AreEqual (6u, tag.TotalDiscs);
		Assert.AreEqual (3u, tag.Track);

		tag.TotalTracks = 8;
		tag.TotalDiscs = null;
		Assert.IsNull (tag.TotalDiscs);
		Assert.AreEqual (8u, tag.TotalTracks);
		Assert.AreEqual (2u, tag.DiscNumber);
	}

	[TestMethod]
	public void Read_PartNumberWithoutTargetType_IsTheTrackNotTheDisc ()
	{
		var tag = MatroskaFile.Read (DocumentWithSegment (TagsElement (TagWithoutTargets (SimpleTag ("PART_NUMBER", "5"))))).File!.Tag;

		Assert.AreEqual (5u, tag.Track);
		Assert.IsNull (tag.DiscNumber);
		Assert.IsNull (tag.TotalDiscs);
	}

	[TestMethod]
	public void Read_ExplicitVolumePartNumber_IsNotTheDisc ()
	{
		var tag = MatroskaFile.Read (DocumentWithSegment (TagsElement (
			TagElement (60, SimpleTag ("PART_NUMBER", "2"), SimpleTag ("TOTAL_PARTS", "4"))))).File!.Tag;

		// 60 PART_NUMBER is the set in a collection, not the disc. 60 TOTAL_PARTS is the discs in the set.
		Assert.IsNull (tag.DiscNumber);
		Assert.AreEqual (4u, tag.TotalDiscs);
		Assert.IsNull (tag.Track);
	}

	[TestMethod]
	public void Read_DiscNames_UseTheMostSpecificWhenAlbumPartNumberIsAbsent ()
	{
		var tag = MatroskaFile.Read (DocumentWithSegment (TagsElement (
			TagElement (60, SimpleTag ("PART_NUMBER", "9"), SimpleTag ("DISC", "1")),
			TagElement (50, SimpleTag ("DISCNUMBER", "2")),
			TagElement (30, SimpleTag ("DISC", "4"))))).File!.Tag;

		Assert.AreEqual (4u, tag.DiscNumber);
		Assert.IsNull (tag.Track);
	}

	[TestMethod]
	public void Read_ExplicitAlbumPartNumber_BeatsADiscName ()
	{
		var tag = MatroskaFile.Read (DocumentWithSegment (TagsElement (
			TagElement (50, SimpleTag ("PART_NUMBER", "2")),
			TagElement (30, SimpleTag ("DISCNUMBER", "9"))))).File!.Tag;

		Assert.AreEqual (2u, tag.DiscNumber);
		Assert.IsNull (tag.Track);
	}

	[TestMethod]
	public void Save_DiscNumberAndTotalDiscs_RoundTripAsTheDisc ()
	{
		var original = DocumentWithSegment (
			TagsElement (TagElement (30, SimpleTag ("TITLE", "Song"), SimpleTag ("PART_NUMBER", "4"))),
			Master (0x1F43B675, new byte[] { 1 }));
		var parsed = MatroskaFile.Read (original).File!;
		Assert.IsNull (parsed.Tag.DiscNumber);
		Assert.AreEqual (4u, parsed.Tag.Track);

		parsed.Tag.DiscNumber = 2;
		parsed.Tag.TotalDiscs = 3;
		Assert.AreEqual (4u, parsed.Tag.Track);
		Assert.IsNull (parsed.Tag.TotalTracks);

		var fs = new MockFileSystem ();
		fs.AddFile ("/disc.mkv", original);
		var saved = parsed.SaveToFile ("/disc.mkv", original, fs);

		Assert.IsTrue (saved.IsSuccess, saved.Error);
		var bytes = fs.ReadAllBytes ("/disc.mkv");
		var again = MatroskaFile.Read (bytes).File!.Tag;
		Assert.AreEqual (2u, again.DiscNumber);
		Assert.AreEqual (3u, again.TotalDiscs);
		Assert.IsNull (again.TotalTracks);
		Assert.AreEqual (4u, again.Track);
		// A file that does not keep its disc as PART_NUMBER at 50 gets ffmpeg's DISC "n/m" (#205): ffprobe shows
		// every PART_NUMBER as a track number.
		Assert.IsTrue (FileTargetHas (bytes, 50, "DISC"));
		Assert.IsFalse (FileTargetHas (bytes, 50, "PART_NUMBER"));
		Assert.IsFalse (FileTargetHas (bytes, 60, "TOTAL_PARTS"));
		Assert.IsFalse (FileTargetHas (bytes, 50, "TOTAL_PARTS"));
		Assert.IsTrue (FileTargetHas (bytes, 30, "PART_NUMBER"));
		Assert.IsTrue (IndexOf (bytes, "DISC_NUMBER"u8) < 0);
		Assert.IsTrue (IndexOf (bytes, "PART_OFFSET"u8) < 0);
	}

	[TestMethod]
	public void DiscNumber_Set_DoesNotMoveGenreOrYearToVolumeLevel ()
	{
		var original = DocumentWithSegment (
			TagsElement (
				TagElement (50, SimpleTag ("GENRE", "Jazz"), SimpleTag ("DATE_RELEASED", "1991")),
				TagElement (30, SimpleTag ("PART_NUMBER", "3"), SimpleTag ("TITLE", "Song"))),
			Master (0x1F43B675, new byte[] { 1 }));
		var parsed = MatroskaFile.Read (original).File!;
		parsed.Tag.DiscNumber = 2;
		parsed.Tag.TotalDiscs = 4;

		var fs = new MockFileSystem ();
		fs.AddFile ("/stay.mkv", original);
		var saved = parsed.SaveToFile ("/stay.mkv", original, fs);

		Assert.IsTrue (saved.IsSuccess, saved.Error);
		var bytes = fs.ReadAllBytes ("/stay.mkv");
		var again = MatroskaFile.Read (bytes).File!.Tag;
		Assert.AreEqual ("Jazz", again.Genre);
		Assert.AreEqual ("1991", again.Year);
		Assert.AreEqual ("Song", again.Title);
		Assert.AreEqual (2u, again.DiscNumber);
		Assert.AreEqual (4u, again.TotalDiscs);
		Assert.AreEqual (3u, again.Track);
		Assert.IsTrue (FileTargetHas (bytes, 50, "DISC"));
		Assert.IsFalse (FileTargetHas (bytes, 60, "TOTAL_PARTS"));
		Assert.IsTrue (FileTargetHas (bytes, 50, "GENRE"));
		Assert.IsTrue (FileTargetHas (bytes, 50, "DATE_RELEASED"));
		Assert.IsFalse (FileTargetHas (bytes, 60, "GENRE"));
		Assert.IsFalse (FileTargetHas (bytes, 60, "DATE_RELEASED"));
	}

	[TestMethod]
	public void Save_OnlyBroadTarget_StoresGenreAndYearAtExplicitAlbumLevel ()
	{
		foreach (var broad in new ulong[] { 70, 60 }) {
			var original = DocumentWithSegment (
				TagsElement (TagElement (broad, SimpleTag ("TITLE", "Broad"))),
				Master (0x1F43B675, new byte[] { 1 }));
			var parsed = MatroskaFile.Read (original).File!;
			Assert.IsNull (parsed.Tag.Track);
			parsed.Tag.Genre = "Jazz";
			parsed.Tag.Year = "1991";

			var fs = new MockFileSystem ();
			var path = "/broad-" + broad.ToString (System.Globalization.CultureInfo.InvariantCulture) + ".mkv";
			fs.AddFile (path, original);
			var saved = parsed.SaveToFile (path, original, fs);

			Assert.IsTrue (saved.IsSuccess, saved.Error);
			var bytes = fs.ReadAllBytes (path);
			var again = MatroskaFile.Read (bytes).File!.Tag;
			Assert.AreEqual ("Jazz", again.Genre);
			Assert.AreEqual ("1991", again.Year);
			Assert.IsNull (again.Track);
			Assert.IsFalse (IndexOf (bytes, "PART_NUMBER"u8) >= 0);
			Assert.IsTrue (FileTargetHas (bytes, 50, "GENRE"));
			Assert.IsTrue (FileTargetHas (bytes, 50, "DATE_RELEASED"));
			Assert.IsTrue (TargetTypeIsExplicit (bytes, 50));
			Assert.IsFalse (FileTargetHas (bytes, broad, "GENRE"));
			Assert.IsFalse (FileTargetHas (bytes, broad, "DATE_RELEASED"));
			Assert.IsTrue (FileTargetHas (bytes, broad, "TITLE"));
		}
	}

	[TestMethod]
	public void Save_BroadTarget_LeavesTheTrackPartNumber ()
	{
		foreach (var broad in new ulong[] { 70, 60 }) {
			var original = DocumentWithSegment (
				TagsElement (
					TagElement (broad, SimpleTag ("TITLE", "Broad")),
					TagElement (30, SimpleTag ("PART_NUMBER", "4"))),
				Master (0x1F43B675, new byte[] { 1 }));
			var parsed = MatroskaFile.Read (original).File!;
			parsed.Tag.Genre = "Jazz";
			parsed.Tag.Year = "1991";

			var fs = new MockFileSystem ();
			var path = "/track-" + broad.ToString (System.Globalization.CultureInfo.InvariantCulture) + ".mkv";
			fs.AddFile (path, original);
			var saved = parsed.SaveToFile (path, original, fs);

			Assert.IsTrue (saved.IsSuccess, saved.Error);
			var bytes = fs.ReadAllBytes (path);
			var again = MatroskaFile.Read (bytes).File!.Tag;
			Assert.AreEqual (4u, again.Track);
			Assert.AreEqual ("Jazz", again.Genre);
			Assert.AreEqual ("1991", again.Year);
			Assert.IsTrue (FileTargetHas (bytes, 30, "PART_NUMBER"));
			Assert.IsFalse (FileTargetHas (bytes, broad, "GENRE"));
			Assert.IsFalse (FileTargetHas (bytes, broad, "PART_NUMBER"));
			Assert.IsFalse (FileTargetHas (bytes, 50, "PART_NUMBER"));
		}
	}

	[TestMethod]
	public void Save_BarePartNumber_StaysWithoutTargetType50AfterTitleEdit ()
	{
		var marker = new byte[] { 0xB1, 0xB2 };
		var original = DocumentWithSegment (
			TagsElement (TagWithoutTargets (SimpleTag ("PART_NUMBER", "5"))),
			Master (0x1F43B675, marker));
		var parsed = MatroskaFile.Read (original).File!;
		Assert.AreEqual (5u, parsed.Tag.Track);
		Assert.IsNull (parsed.Tag.DiscNumber);
		parsed.Tag.Title = "Renamed";

		var fs = new MockFileSystem ();
		fs.AddFile ("/bare.mkv", original);
		var saved = parsed.SaveToFile ("/bare.mkv", original, fs);

		Assert.IsTrue (saved.IsSuccess, saved.Error);
		var bytes = fs.ReadAllBytes ("/bare.mkv");
		var again = MatroskaFile.Read (bytes).File!.Tag;
		Assert.AreEqual ("Renamed", again.Title);
		Assert.AreEqual (5u, again.Track);
		Assert.IsNull (again.DiscNumber);
		Assert.IsTrue (IndexOf (bytes, Element (0x68CA, new byte[] { 50 })) < 0);
		Assert.IsTrue (IndexOf (bytes, Nesting.EbmlId (MatroskaIds.Targets)) >= 0);
		Assert.IsTrue (AllTagsHaveTargets (bytes));
		Assert.AreEqual (1, CountOf (bytes, marker));
	}

	[TestMethod]
	public void Save_ExplicitAlbumTarget_KeepsTargetType50 ()
	{
		var original = DocumentWithSegment (
			TagsElement (TagElement (50, SimpleTag ("TITLE", "Album"), SimpleTag ("PART_NUMBER", "2"))),
			Master (0x1F43B675, new byte[] { 1 }));
		var parsed = MatroskaFile.Read (original).File!;
		Assert.AreEqual (2u, parsed.Tag.DiscNumber);
		parsed.Tag.Album = "Renamed";

		var fs = new MockFileSystem ();
		fs.AddFile ("/keep50.mkv", original);
		var saved = parsed.SaveToFile ("/keep50.mkv", original, fs);

		Assert.IsTrue (saved.IsSuccess, saved.Error);
		var bytes = fs.ReadAllBytes ("/keep50.mkv");
		var again = MatroskaFile.Read (bytes).File!.Tag;
		Assert.AreEqual ("Renamed", again.Album);
		Assert.AreEqual (2u, again.DiscNumber);
		Assert.IsNull (again.Track);
		Assert.IsTrue (IndexOf (bytes, Element (0x68CA, new byte[] { 50 })) >= 0);
		Assert.IsTrue (TargetTypeIsExplicit (bytes, 50));
	}

	[TestMethod]
	public void Read_UntargetedTotalParts_IsTheTrackTotal ()
	{
		var tag = MatroskaFile.Read (DocumentWithSegment (TagsElement (TagWithoutTargets (
			SimpleTag ("PART_NUMBER", "4"),
			SimpleTag ("TOTAL_PARTS", "12"))))).File!.Tag;

		Assert.AreEqual (4u, tag.Track);
		Assert.AreEqual (12u, tag.TotalTracks);
		Assert.IsNull (tag.DiscNumber);
		Assert.IsNull (tag.TotalDiscs);
	}

	[TestMethod]
	public void Read_SlashForm_ParsesTheLeadingNumberAndOptionalTotal ()
	{
		// The number after the slash is the total, not a second disc or track number.
		var targeted = MatroskaFile.Read (DocumentWithSegment (TagsElement (
			TagElement (30, SimpleTag ("PART_NUMBER", "4/12"), SimpleTag ("DISC", "2/3"))))).File!.Tag;

		Assert.AreEqual (4u, targeted.Track);
		Assert.AreEqual (12u, targeted.TotalTracks);
		Assert.AreEqual (2u, targeted.DiscNumber);
		Assert.AreEqual (3u, targeted.TotalDiscs);

		var bare = MatroskaFile.Read (DocumentWithSegment (TagsElement (
			TagWithoutTargets (SimpleTag ("PART_NUMBER", "4/12"), SimpleTag ("DISC", "2/3"))))).File!.Tag;

		Assert.AreEqual (4u, bare.Track);
		Assert.AreEqual (12u, bare.TotalTracks);
		Assert.AreEqual (2u, bare.DiscNumber);
		Assert.AreEqual (3u, bare.TotalDiscs);

		var album = MatroskaFile.Read (DocumentWithSegment (TagsElement (TagElement (50, SimpleTag ("PART_NUMBER", "2/3"))))).File!.Tag;

		Assert.AreEqual (2u, album.DiscNumber);
		Assert.AreEqual (3u, album.TotalDiscs);
		Assert.IsNull (album.Track);
		Assert.IsNull (album.TotalTracks);
	}

	[TestMethod]
	public void CopyTo_Disc1Of2AndTrack3Of12_KeepsBothTotals ()
	{
		var source = MatroskaFile.Read (DocumentWithSegment (TagsElement (
			TagWithoutTargets (SimpleTag ("DISC", "1/2"), SimpleTag ("PART_NUMBER", "3/12"))))).File!.Tag;
		Assert.AreEqual (1u, source.DiscNumber);
		Assert.AreEqual (2u, source.TotalDiscs);
		Assert.AreEqual (3u, source.Track);
		Assert.AreEqual (12u, source.TotalTracks);

		var target = MatroskaFile.Read (DocumentWithSegment (Master (0x1F43B675, new byte[] { 1 }))).File!.Tag;
		source.CopyTo (target);

		Assert.AreEqual (1u, target.DiscNumber);
		Assert.AreEqual (2u, target.TotalDiscs);
		Assert.AreEqual (3u, target.Track);
		Assert.AreEqual (12u, target.TotalTracks);
	}

	[TestMethod]
	public void Total_SetOne_DoesNotInventOrClearTheOther ()
	{
		var original = DocumentWithSegment (
			TagsElement (TagElement (30, SimpleTag ("TITLE", "Song"))),
			Master (0x1F43B675, new byte[] { 1 }));
		var discs = MatroskaFile.Read (original).File!;
		discs.Tag.TotalDiscs = 2;
		Assert.AreEqual (2u, discs.Tag.TotalDiscs);
		Assert.IsNull (discs.Tag.TotalTracks);

		var fs = new MockFileSystem ();
		fs.AddFile ("/discs.mkv", original);
		Assert.IsTrue (discs.SaveToFile ("/discs.mkv", original, fs).IsSuccess);
		var discBytes = fs.ReadAllBytes ("/discs.mkv");
		var discAgain = MatroskaFile.Read (discBytes).File!.Tag;
		Assert.AreEqual (2u, discAgain.TotalDiscs);
		Assert.IsNull (discAgain.TotalTracks);
		Assert.IsTrue (FileTargetHas (discBytes, 60, "TOTAL_PARTS"));
		Assert.IsFalse (FileTargetHas (discBytes, 50, "TOTAL_PARTS"));
		Assert.IsFalse (FileTargetHas (discBytes, 30, "TOTAL_PARTS"));

		var tracks = MatroskaFile.Read (original).File!;
		tracks.Tag.TotalTracks = 12;
		Assert.AreEqual (12u, tracks.Tag.TotalTracks);
		Assert.IsNull (tracks.Tag.TotalDiscs);
		fs.AddFile ("/tracks.mkv", original);
		Assert.IsTrue (tracks.SaveToFile ("/tracks.mkv", original, fs).IsSuccess);
		var trackBytes = fs.ReadAllBytes ("/tracks.mkv");
		var trackAgain = MatroskaFile.Read (trackBytes).File!.Tag;
		Assert.AreEqual (12u, trackAgain.TotalTracks);
		Assert.IsNull (trackAgain.TotalDiscs);
		Assert.IsTrue (FileTargetHas (trackBytes, 50, "TOTAL_PARTS"));
		Assert.IsFalse (FileTargetHas (trackBytes, 30, "TOTAL_PARTS"));
		Assert.IsFalse (FileTargetHas (trackBytes, 60, "TOTAL_PARTS"));
	}

	[TestMethod]
	public void Total_ClearOne_LeavesTheOtherAfterSave ()
	{
		var original = DocumentWithSegment (
			TagsElement (
				TagElement (60, SimpleTag ("TOTAL_PARTS", "2")),
				TagElement (50, SimpleTag ("PART_NUMBER", "1"), SimpleTag ("TOTAL_PARTS", "12")),
				TagElement (30, SimpleTag ("PART_NUMBER", "3"))),
			Master (0x1F43B675, new byte[] { 1 }));
		var fs = new MockFileSystem ();

		var clearTracks = MatroskaFile.Read (original).File!;
		clearTracks.Tag.TotalTracks = null;
		fs.AddFile ("/clear-tracks.mkv", original);
		Assert.IsTrue (clearTracks.SaveToFile ("/clear-tracks.mkv", original, fs).IsSuccess);
		var tracks = MatroskaFile.Read (fs.ReadAllBytes ("/clear-tracks.mkv")).File!.Tag;
		Assert.IsNull (tracks.TotalTracks);
		Assert.AreEqual (2u, tracks.TotalDiscs);
		Assert.AreEqual (3u, tracks.Track);
		Assert.AreEqual (1u, tracks.DiscNumber);

		var clearDiscs = MatroskaFile.Read (original).File!;
		clearDiscs.Tag.TotalDiscs = null;
		fs.AddFile ("/clear-discs.mkv", original);
		Assert.IsTrue (clearDiscs.SaveToFile ("/clear-discs.mkv", original, fs).IsSuccess);
		var discs = MatroskaFile.Read (fs.ReadAllBytes ("/clear-discs.mkv")).File!.Tag;
		Assert.IsNull (discs.TotalDiscs);
		Assert.AreEqual (12u, discs.TotalTracks);
		Assert.AreEqual (1u, discs.DiscNumber);
		Assert.AreEqual (3u, discs.Track);
	}

	[TestMethod]
	public void Total_Clear_StripsTheSlashWithoutClearingTheNumber ()
	{
		var original = DocumentWithSegment (
			TagsElement (TagElement (30, SimpleTag ("PART_NUMBER", "4/12"), SimpleTag ("DISC", "2/3"))),
			Master (0x1F43B675, new byte[] { 1 }));
		var parsed = MatroskaFile.Read (original).File!;
		Assert.AreEqual (4u, parsed.Tag.Track);
		Assert.AreEqual (12u, parsed.Tag.TotalTracks);
		Assert.AreEqual (2u, parsed.Tag.DiscNumber);
		Assert.AreEqual (3u, parsed.Tag.TotalDiscs);

		parsed.Tag.TotalTracks = null;
		Assert.AreEqual (4u, parsed.Tag.Track);
		Assert.IsNull (parsed.Tag.TotalTracks);
		Assert.AreEqual (3u, parsed.Tag.TotalDiscs);

		parsed.Tag.TotalDiscs = null;
		Assert.AreEqual (2u, parsed.Tag.DiscNumber);
		Assert.IsNull (parsed.Tag.TotalDiscs);
		Assert.AreEqual (4u, parsed.Tag.Track);

		var fs = new MockFileSystem ();
		fs.AddFile ("/slash.mkv", original);
		Assert.IsTrue (parsed.SaveToFile ("/slash.mkv", original, fs).IsSuccess);
		var again = MatroskaFile.Read (fs.ReadAllBytes ("/slash.mkv")).File!.Tag;
		Assert.AreEqual (4u, again.Track);
		Assert.IsNull (again.TotalTracks);
		Assert.AreEqual (2u, again.DiscNumber);
		Assert.IsNull (again.TotalDiscs);
	}

	[TestMethod]
	public void Track_Clear_RemovesUntargetedPartNumber ()
	{
		var original = DocumentWithSegment (
			TagsElement (TagWithoutTargets (SimpleTag ("PART_NUMBER", "4"))),
			Master (0x1F43B675, new byte[] { 1 }));
		var parsed = MatroskaFile.Read (original).File!;
		Assert.AreEqual (4u, parsed.Tag.Track);
		parsed.Tag.Track = null;

		var fs = new MockFileSystem ();
		fs.AddFile ("/untargeted-track.mkv", original);
		Assert.IsTrue (parsed.SaveToFile ("/untargeted-track.mkv", original, fs).IsSuccess);

		Assert.IsNull (MatroskaFile.Read (fs.ReadAllBytes ("/untargeted-track.mkv")).File!.Tag.Track);
	}

	[TestMethod]
	public void Track_Clear_RemovesLevel30AndUntargetedPartNumbers ()
	{
		var original = DocumentWithSegment (
			TagsElement (
				TagWithoutTargets (SimpleTag ("PART_NUMBER", "4")),
				TagElement (30, SimpleTag ("PART_NUMBER", "9"))),
			Master (0x1F43B675, new byte[] { 1 }));
		var parsed = MatroskaFile.Read (original).File!;
		Assert.AreEqual (9u, parsed.Tag.Track);
		parsed.Tag.Track = null;

		var fs = new MockFileSystem ();
		fs.AddFile ("/both-tracks.mkv", original);
		Assert.IsTrue (parsed.SaveToFile ("/both-tracks.mkv", original, fs).IsSuccess);

		Assert.IsNull (MatroskaFile.Read (fs.ReadAllBytes ("/both-tracks.mkv")).File!.Tag.Track);
	}

	[TestMethod]
	public void DiscNumber_Clear_RemovesExplicitPartAndDiscNames ()
	{
		var original = DocumentWithSegment (
			TagsElement (
				TagElement (50, SimpleTag ("PART_NUMBER", "3")),
				TagElement (30, SimpleTag ("DISC", "2"), SimpleTag ("PART_NUMBER", "4")),
				TagElement (60, SimpleTag ("DISCNUMBER", "8"))),
			Master (0x1F43B675, new byte[] { 1 }));
		var parsed = MatroskaFile.Read (original).File!;
		Assert.AreEqual (3u, parsed.Tag.DiscNumber);
		Assert.AreEqual (4u, parsed.Tag.Track);
		parsed.Tag.DiscNumber = null;

		var fs = new MockFileSystem ();
		fs.AddFile ("/disc.mkv", original);
		Assert.IsTrue (parsed.SaveToFile ("/disc.mkv", original, fs).IsSuccess);
		var again = MatroskaFile.Read (fs.ReadAllBytes ("/disc.mkv")).File!.Tag;

		Assert.IsNull (again.DiscNumber);
		Assert.AreEqual (4u, again.Track);
	}

	// Each shape: the file's Tags element, then the track and disc number texts as stored, then what it reads.
	static IEnumerable<(string Name, byte[] Tags, string TrackText, string DiscText, uint Track, uint TotalTracks, uint Disc, uint TotalDiscs)> NumberAndTotalShapes ()
	{
		var emptyTargets = Master (0x63C0, Array.Empty<byte> ());
		yield return ("ffmpeg mp3 (empty Targets, slash forms)", TagsElement (Master (0x7373, Nesting.Concat (emptyTargets,
			SimpleTag ("PART_NUMBER", "4/12"), SimpleTag ("DISC", "2/3")))), "4/12", "2/3", 4, 12, 2, 3);
		yield return ("ffmpeg flac (empty Targets, total names)", TagsElement (Master (0x7373, Nesting.Concat (emptyTargets,
			SimpleTag ("PART_NUMBER", "4"), SimpleTag ("TRACKTOTAL", "12"), SimpleTag ("DISC", "2"), SimpleTag ("DISCTOTAL", "3")))),
			"4", "2", 4, 12, 2, 3);
		yield return ("no Targets, slash forms", TagsElement (TagWithoutTargets (SimpleTag ("PART_NUMBER", "4/12"), SimpleTag ("DISC", "2/3"))),
			"4/12", "2/3", 4, 12, 2, 3);
		yield return ("T30 slash + T50 slash", TagsElement (TagElement (30, SimpleTag ("PART_NUMBER", "4/12")), TagElement (50, SimpleTag ("PART_NUMBER", "2/3"))),
			"4/12", "2/3", 4, 12, 2, 3);
		yield return ("T30 slash + T60 DISCNUMBER slash", TagsElement (TagElement (30, SimpleTag ("PART_NUMBER", "4/12")), TagElement (60, SimpleTag ("DISCNUMBER", "8/9"))),
			"4/12", "8/9", 4, 12, 8, 9);
		yield return ("spec CD set (TOTAL_PARTS at 60 and 50)", TagsElement (
			TagElement (60, SimpleTag ("PART_NUMBER", "9"), SimpleTag ("TOTAL_PARTS", "2")),
			TagElement (50, SimpleTag ("PART_NUMBER", "1"), SimpleTag ("TOTAL_PARTS", "12")),
			TagElement (30, SimpleTag ("PART_NUMBER", "3"))),
			"3", "1", 3, 12, 1, 2);
		yield return ("spec track parts (TOTAL_PARTS at 30 counts the track's parts)", TagsElement (
			TagElement (60, SimpleTag ("TOTAL_PARTS", "2")),
			TagElement (50, SimpleTag ("PART_NUMBER", "1"), SimpleTag ("TOTAL_PARTS", "12")),
			TagElement (30, SimpleTag ("PART_NUMBER", "3"), SimpleTag ("TOTAL_PARTS", "4"))),
			"3", "1", 3, 12, 1, 2);
		yield return ("untargeted TOTAL_PARTS + T50 slash", TagsElement (
			TagWithoutTargets (SimpleTag ("PART_NUMBER", "4"), SimpleTag ("TOTAL_PARTS", "12")),
			TagElement (50, SimpleTag ("PART_NUMBER", "2/3"))),
			"4", "2/3", 4, 12, 2, 3);
	}

	// The layouts from https://www.matroska.org/technical/tagging-audio-example.html and tagging.html.
	static IEnumerable<(string Name, byte[] Tags, uint? Track, uint? TotalTracks, uint? Disc, uint? TotalDiscs)> SpecLayouts ()
	{
		yield return ("one file per track: 50 TOTAL_PARTS is the album's tracks", TagsElement (
			TagElement (50, SimpleTag ("TITLE", "Album"), SimpleTag ("TOTAL_PARTS", "12")),
			TagElement (30, SimpleTag ("TITLE", "Song"), SimpleTag ("PART_NUMBER", "4"))), 4, 12, null, null);
		yield return ("collection of CD sets: 60 TOTAL_PARTS is the CDs in the set", TagsElement (
			TagElement (70, SimpleTag ("TITLE", "Collection")),
			TagElement (60, SimpleTag ("PART_NUMBER", "1"), SimpleTag ("TOTAL_PARTS", "3")),
			TagElement (50, SimpleTag ("PART_NUMBER", "2"), SimpleTag ("TOTAL_PARTS", "12")),
			TagElement (30, SimpleTag ("PART_NUMBER", "4"))), 4, 12, 2, 3);
		yield return ("disc in a set", TagsElement (
			TagElement (60, SimpleTag ("TOTAL_PARTS", "3")),
			TagElement (50, SimpleTag ("PART_NUMBER", "2"), SimpleTag ("TOTAL_PARTS", "12")),
			TagElement (30, SimpleTag ("PART_NUMBER", "4"))), 4, 12, 2, 3);
		yield return ("track parts: 30 TOTAL_PARTS counts the track's own parts", TagsElement (
			TagElement (50, SimpleTag ("TOTAL_PARTS", "6")),
			TagElement (30, SimpleTag ("PART_NUMBER", "1"), SimpleTag ("TOTAL_PARTS", "4"))), 1, 6, null, null);
	}

	[TestMethod]
	public void Read_SpecLayouts_FollowTheTaggingSpec ()
	{
		foreach (var layout in SpecLayouts ()) {
			var tag = MatroskaFile.Read (DocumentWithSegment (layout.Tags)).File!.Tag;
			AssertNumbers (tag, layout.Track, layout.TotalTracks, layout.Disc, layout.TotalDiscs, layout.Name);
		}
	}

	[TestMethod]
	public void Total_SetOnSpecLayouts_WritesTotalPartsAt50And60 ()
	{
		foreach (var layout in SpecLayouts ()) {
			var original = DocumentWithSegment (layout.Tags, Master (0x1F43B675, new byte[] { 1 }));

			var discs = MatroskaFile.Read (original).File!;
			discs.Tag.TotalDiscs = 7;
			var discsAgain = SaveAndReread (discs, original, out var discBytes);
			AssertNumbers (discsAgain, layout.Track, layout.TotalTracks, layout.Disc, 7, layout.Name + ": TotalDiscs = 7");
			Assert.IsTrue (FileTargetHas (discBytes, 60, "TOTAL_PARTS"), layout.Name);
			Assert.IsFalse (HasTagString (discBytes, layout.TotalDiscs?.ToString (CultureInfo.InvariantCulture) ?? "none"), layout.Name);

			var tracks = MatroskaFile.Read (original).File!;
			tracks.Tag.TotalTracks = 13;
			var tracksAgain = SaveAndReread (tracks, original, out var trackBytes);
			AssertNumbers (tracksAgain, layout.Track, 13, layout.Disc, layout.TotalDiscs, layout.Name + ": TotalTracks = 13");
			Assert.IsTrue (FileTargetHas (trackBytes, 50, "TOTAL_PARTS"), layout.Name);
			Assert.IsFalse (HasTagString (trackBytes, "12"), layout.Name);

			var cleared = MatroskaFile.Read (original).File!;
			cleared.Tag.TotalTracks = null;
			cleared.Tag.TotalDiscs = null;
			AssertNumbers (SaveAndReread (cleared, original, out _), layout.Track, null, layout.Disc, null, layout.Name + ": both cleared");
		}
	}

	[TestMethod]
	public void Total_Set_KeepsTheTracksOwnPartCount ()
	{
		var original = DocumentWithSegment (TagsElement (
			TagElement (50, SimpleTag ("TOTAL_PARTS", "6")),
			TagElement (30, SimpleTag ("PART_NUMBER", "1"), SimpleTag ("TOTAL_PARTS", "4"))), Master (0x1F43B675, new byte[] { 1 }));
		var parsed = MatroskaFile.Read (original).File!;
		parsed.Tag.TotalTracks = 7;
		parsed.Tag.TotalDiscs = 2;

		var again = SaveAndReread (parsed, original, out var bytes);
		AssertNumbers (again, 1, 7, null, 2, "set");
		Assert.IsTrue (FileTargetHas (bytes, 30, "TOTAL_PARTS"), "the level 30 count is the track's parts, not a total");
		Assert.IsTrue (HasTagString (bytes, "4"));
	}

	[TestMethod]
	public void TotalTracks_Set_OnAnUntargetedTag_StaysInThatTag ()
	{
		// An omitted TargetTypeValue is 50 already, so ffmpeg's single tag is the album total's home.
		var original = DocumentWithSegment (
			TagsElement (Master (0x7373, Nesting.Concat (Master (0x63C0, Array.Empty<byte> ()), SimpleTag ("PART_NUMBER", "4"), SimpleTag ("TITLE", "Song")))),
			Master (0x1F43B675, new byte[] { 1 }));
		var parsed = MatroskaFile.Read (original).File!;
		parsed.Tag.TotalTracks = 12;

		var again = SaveAndReread (parsed, original, out var bytes);
		AssertNumbers (again, 4, 12, null, null, "set");
		Assert.IsTrue (IndexOf (bytes, Element (0x68CA, new byte[] { 50 })) < 0, "no new album target");
		Assert.AreEqual (1, CountOf (bytes, Nesting.EbmlId (0x7373)));
	}

	[TestMethod]
	public void Save_NewTargets_GoBeforeNarrowerOnes ()
	{
		// MediaInfo keeps the last PART_NUMBER and TOTAL_PARTS it meets, so a new 50 or 60 tag after the
		// track's tag would show the disc as the track. The spec's examples list 60, 50, then 30.
		var original = DocumentWithSegment (TagsElement (TagElement (30, SimpleTag ("PART_NUMBER", "4"))), Master (0x1F43B675, new byte[] { 1 }));
		var parsed = MatroskaFile.Read (original).File!;
		parsed.Tag.DiscNumber = 2;
		parsed.Tag.TotalTracks = 12;
		parsed.Tag.TotalDiscs = 3;

		var again = SaveAndReread (parsed, original, out var bytes);
		AssertNumbers (again, 4, 12, 2, 3, "saved");
		CollectionAssert.AreEqual (new ulong[] { 50, 30 }, TargetLevelsInOrder (bytes));
		Assert.IsTrue (FileTargetHas (bytes, 50, "DISC"));

		// ffmpeg's single untargeted tag holds the track; the disc goes there as DISC (#205), so no tag is added.
		var ffmpeg = DocumentWithSegment (
			TagsElement (Master (0x7373, Nesting.Concat (Master (0x63C0, Array.Empty<byte> ()), SimpleTag ("PART_NUMBER", "4/12")))),
			Master (0x1F43B675, new byte[] { 1 }));
		var fromFfmpeg = MatroskaFile.Read (ffmpeg).File!;
		fromFfmpeg.Tag.DiscNumber = 2;
		fromFfmpeg.Tag.TotalDiscs = 3;
		var ffAgain = SaveAndReread (fromFfmpeg, ffmpeg, out var ffBytes);
		AssertNumbers (ffAgain, 4, 12, 2, 3, "ffmpeg saved");
		CollectionAssert.AreEqual (Array.Empty<ulong> (), TargetLevelsInOrder (ffBytes));
		Assert.IsTrue (IndexOf (ffBytes, "2/3"u8) > 0, "DISC 2/3");
	}

	[TestMethod]
	public void Album_FfmpegUntargetedName_ReadsAndWritesWithoutAddingTitle ()
	{
		// ffmpeg -metadata album= writes a simple tag named ALBUM and no target.
		// ffprobe reports that name as ALBUM. A TITLE added to the same tag is what
		// ffprobe then reports as the file title (https://www.matroska.org/technical/tagging.html
		// stores the album as TITLE at target 50; this name is the ffmpeg form).
		var original = DocumentWithSegment (
			TagsElement (Master (0x7373, Nesting.Concat (Master (0x63C0, Array.Empty<byte> ()), SimpleTag ("ALBUM", "OldAlbum")))),
			Master (0x1F43B675, new byte[] { 1 }));
		var parsed = MatroskaFile.Read (original).File!;
		Assert.AreEqual ("OldAlbum", parsed.Tag.Album);

		parsed.Tag.Album = "NewAlbum";

		var again = SaveAndReread (parsed, original, out var bytes);
		Assert.AreEqual ("NewAlbum", again.Album);
		Assert.IsTrue (HasTagName (bytes, "ALBUM"));
		Assert.IsFalse (HasTagName (bytes, "TITLE"));
	}

	[TestMethod]
	public void Album_ExplicitTitleAndFlatAlbum_UpdatesBoth ()
	{
		// A file can carry the spec TITLE at target 50 and ffmpeg's ALBUM together.
		// Changing the album has to change both, and the track title stays.
		var original = DocumentWithSegment (
			TagsElement (
				TagElement (50, SimpleTag ("TITLE", "SpecAlbum")),
				Master (0x7373, Nesting.Concat (Master (0x63C0, Array.Empty<byte> ()), SimpleTag ("ALBUM", "FlatAlbum"), SimpleTag ("TITLE", "KeepTitle")))),
			Master (0x1F43B675, new byte[] { 1 }));
		var parsed = MatroskaFile.Read (original).File!;

		parsed.Tag.Album = "NewAlbum";

		var again = SaveAndReread (parsed, original, out var bytes);
		Assert.AreEqual ("NewAlbum", again.Album);
		Assert.IsTrue (IndexOf (bytes, "FlatAlbum"u8) < 0);
		Assert.IsTrue (IndexOf (bytes, "SpecAlbum"u8) < 0);
		Assert.IsTrue (IndexOf (bytes, "KeepTitle"u8) >= 0);
		Assert.IsTrue (IndexOf (bytes, "NewAlbum"u8) >= 0);
	}

	[TestMethod]
	public void Album_OnAFileWhoseTitleIsTheOnlyTitle_KeepsThatTitle ()
	{
		// Writing the album as TITLE at target 50 must not become the only TITLE ffprobe will show.
		var original = DocumentWithSegment (
			TagsElement (Master (0x7373, Nesting.Concat (Master (0x63C0, Array.Empty<byte> ()), SimpleTag ("TITLE", "KeepTitle")))),
			Master (0x1F43B675, new byte[] { 1 }));
		var parsed = MatroskaFile.Read (original).File!;
		Assert.AreEqual ("KeepTitle", parsed.Tag.Title);

		parsed.Tag.Album = "NewAlbum";

		var again = SaveAndReread (parsed, original, out var bytes);
		Assert.AreEqual ("NewAlbum", again.Album);
		Assert.AreEqual ("KeepTitle", again.Title);
		// The album is an ALBUM beside the TITLE, in the one untargeted Tag, and no second TITLE is written. On that Tag
		// ffprobe 9.1 prints TAG:TITLE=KeepTitle and TAG:ALBUM=NewAlbum, exiftool 13.71 "Title: KeepTitle" and
		// "Album: NewAlbum", and MediaInfo 26.12 "Title: KeepTitle" and "ALBUM: NewAlbum".
		CollectionAssert.AreEqual (Master (0x7373, Master (0x63C0, Array.Empty<byte> ()), SimpleTag ("TITLE", "KeepTitle"), SimpleTag ("ALBUM", "NewAlbum")), TagsBody (bytes));
		Assert.AreEqual (1, Kit.Bytes.Count (bytes, Element (0x45A3, "TITLE"u8)), "TITLE SimpleTags in the file");
	}

	[TestMethod]
	public void NewFields_AfterDiscNumber_GoToFfmpegsUntargetedTag ()
	{
		// The disc tag goes before ffmpeg's tag. Both are level 50, but TagLib drops a COMPOSER in the disc-only tag.
		var original = DocumentWithSegment (
			TagsElement (Master (0x7373, Nesting.Concat (
				Master (0x63C0, Array.Empty<byte> ()),
				SimpleTag ("ARTIST", "Art"), SimpleTag ("ALBUM", "Alb"), SimpleTag ("GENRE", "Rock"), SimpleTag ("PART_NUMBER", "4/12")))),
			Master (0x1F43B675, new byte[] { 1 }));
		var parsed = MatroskaFile.Read (original).File!;
		parsed.Tag.DiscNumber = 2;
		parsed.Tag.Composers = ["Comp"];
		parsed.Tag.Comment = "Note";

		var again = SaveAndReread (parsed, original, out var bytes);
		Assert.AreEqual (2u, again.DiscNumber);
		Assert.AreEqual ("Comp", again.Composers.Single ());
		Assert.AreEqual ("Note", again.Comment);
		Assert.IsFalse (FileTargetHas (bytes, 50, "PART_NUMBER"));
		Assert.IsTrue (HasTagName (bytes, "DISC"));
		Assert.IsFalse (FileTargetHas (bytes, 50, "COMPOSER"), "COMPOSER went into the disc-only tag");
		Assert.IsFalse (FileTargetHas (bytes, 50, "COMMENT"), "COMMENT went into the disc-only tag");
	}

	[TestMethod]
	public void TotalDiscs_Set_OnATrackOnlyFile_KeepsTheDiscWithItsTotal ()
	{
		// 60 TOTAL_PARTS counts the first lower level in the file. With only a 30 tag that would be tracks.
		var original = DocumentWithSegment (
			TagsElement (TagElement (30, SimpleTag ("PART_NUMBER", "4"), SimpleTag ("DISC", "2"))),
			Master (0x1F43B675, new byte[] { 1 }));
		var parsed = MatroskaFile.Read (original).File!;
		parsed.Tag.TotalDiscs = 3;

		var again = SaveAndReread (parsed, original, out var bytes);
		AssertNumbers (again, 4, null, 2, 3, "set");
		Assert.IsFalse (FileTargetHas (bytes, 50, "PART_NUMBER"));
		Assert.IsFalse (FileTargetHas (bytes, 60, "TOTAL_PARTS"));
		Assert.IsTrue (FileTargetHas (bytes, 50, "DISC"));
		CollectionAssert.AreEqual (new ulong[] { 50, 30 }, TargetLevelsInOrder (bytes));
	}

	[TestMethod]
	public void TotalTracks_Clear_RemovesAnUntargetedTotal ()
	{
		var original = DocumentWithSegment (
			TagsElement (Master (0x7373, Nesting.Concat (Master (0x63C0, Array.Empty<byte> ()), SimpleTag ("PART_NUMBER", "7"), SimpleTag ("TOTAL_PARTS", "12")))),
			Master (0x1F43B675, new byte[] { 1 }));
		var parsed = MatroskaFile.Read (original).File!;
		Assert.AreEqual (12u, parsed.Tag.TotalTracks);
		parsed.Tag.TotalTracks = null;
		Assert.IsNull (parsed.Tag.TotalTracks);

		var again = SaveAndReread (parsed, original, out var bytes);
		AssertNumbers (again, 7, null, null, null, "cleared");
		Assert.IsFalse (HasTagName (bytes, "TOTAL_PARTS"));
	}

	[TestMethod]
	public void Clear_ThatEmptiesATag_DropsTheTag ()
	{
		// RFC 9559 section 5.1.8.1.2: a Tag contains at least one SimpleTag.
		var original = DocumentWithSegment (
			TagsElement (
				TagElement (60, SimpleTag ("TOTAL_PARTS", "3")),
				TagElement (50, SimpleTag ("PART_NUMBER", "2")),
				TagElement (30, SimpleTag ("TITLE", "Song"), SimpleTag ("PART_NUMBER", "4"))),
			Master (0x1F43B675, new byte[] { 1 }));
		var parsed = MatroskaFile.Read (original).File!;
		parsed.Tag.DiscNumber = null;
		parsed.Tag.TotalDiscs = null;

		var again = SaveAndReread (parsed, original, out var bytes);
		AssertNumbers (again, 4, null, null, null, "cleared");
		Assert.AreEqual ("Song", again.Title);
		Assert.AreEqual (0, TagsWithoutSimpleTag (bytes));
		CollectionAssert.AreEqual (new ulong[] { 30 }, TargetLevelsInOrder (bytes));

		// With every Tag emptied, no Tag is left at all.
		var discOnly = DocumentWithSegment (TagsElement (TagElement (50, SimpleTag ("PART_NUMBER", "2"))), Master (0x1F43B675, new byte[] { 1 }));
		var cleared = MatroskaFile.Read (discOnly).File!;
		cleared.Tag.DiscNumber = null;
		var none = SaveAndReread (cleared, discOnly, out var noneBytes);
		Assert.IsNull (none.DiscNumber);
		Assert.AreEqual (0, TagsWithoutSimpleTag (noneBytes));
		Assert.AreEqual (0, TargetLevelsInOrder (noneBytes).Count);
	}

	[TestMethod]
	public void Save_ATagThatWasEmptyWhenRead_IsKept ()
	{
		// Only a Tag this library empties is dropped, so a save does not rewrite what it did not change.
		var empty = TagElement (50);
		var original = DocumentWithSegment (
			TagsElement (empty, TagElement (30, SimpleTag ("TITLE", "Song"))),
			Master (0x1F43B675, new byte[] { 1 }));
		var parsed = MatroskaFile.Read (original).File!;
		Assert.IsTrue (parsed.Tag.Render ().Span.IndexOf (empty) >= 0);

		parsed.Tag.Title = "Renamed";
		var again = SaveAndReread (parsed, original, out var bytes);
		Assert.AreEqual ("Renamed", again.Title);
		Assert.AreEqual (1, TagsWithoutSimpleTag (bytes));
	}

	[TestMethod]
	public void Read_TagLibWrittenTotals_FollowTheSpecLevels ()
	{
		// TagLib writes the track total at 30 and the disc total at 50. The spec makes 50 the track total.
		var both = MatroskaFile.Read (DocumentWithSegment (TagsElement (
			TagElement (30, SimpleTag ("PART_NUMBER", "4"), SimpleTag ("TOTAL_PARTS", "12")),
			TagElement (50, SimpleTag ("PART_NUMBER", "2"), SimpleTag ("TOTAL_PARTS", "3"))))).File!.Tag;
		AssertNumbers (both, 4, 3, 2, null, "TagLib 4/12 and 2/3");

		// With no level 50 count, the level 30 TOTAL_PARTS is read as the track total.
		var original = DocumentWithSegment (TagsElement (TagElement (30, SimpleTag ("PART_NUMBER", "4"), SimpleTag ("TOTAL_PARTS", "12"))),
			Master (0x1F43B675, new byte[] { 1 }));
		var trackOnly = MatroskaFile.Read (original).File!;
		AssertNumbers (trackOnly.Tag, 4, 12, null, null, "TagLib 4/12");

		trackOnly.Tag.TotalTracks = 20;
		var set = SaveAndReread (trackOnly, original, out var setBytes);
		AssertNumbers (set, 4, 20, null, null, "set");
		Assert.IsFalse (FileTargetHas (setBytes, 30, "TOTAL_PARTS"), "the replaced level 30 total is not left beside the new one");
		Assert.IsTrue (FileTargetHas (setBytes, 50, "TOTAL_PARTS"));

		var clear = MatroskaFile.Read (original).File!;
		clear.Tag.TotalTracks = null;
		Assert.IsNull (clear.Tag.TotalTracks);
		AssertNumbers (SaveAndReread (clear, original, out _), 4, null, null, null, "clear");
	}

	[TestMethod]
	public void NumberEdit_KeepsBothTotalsAndLeavesNoStaleNumber ()
	{
		// Setting or clearing Track or DiscNumber changes only that number, whichever form holds the totals.
		var ops = new (string Name, Action<MatroskaTag> Apply, uint? Track, uint? Disc)[] {
			("Track = 7", tag => tag.Track = 7, 7, null),
			("Track = null", tag => tag.Track = null, null, null),
			("DiscNumber = 5", tag => tag.DiscNumber = 5, null, 5),
			("DiscNumber = null", tag => tag.DiscNumber = null, null, null),
			("Track = 7, DiscNumber = 5", tag => { tag.Track = 7; tag.DiscNumber = 5; }, 7, 5),
		};
		foreach (var shape in NumberAndTotalShapes ()) {
			var original = DocumentWithSegment (shape.Tags, Master (0x1F43B675, new byte[] { 1 }));
			var source = MatroskaFile.Read (original).File!.Tag;
			Assert.AreEqual (shape.Track, source.Track, shape.Name);
			Assert.AreEqual (shape.TotalTracks, source.TotalTracks, shape.Name);
			Assert.AreEqual (shape.Disc, source.DiscNumber, shape.Name);
			Assert.AreEqual (shape.TotalDiscs, source.TotalDiscs, shape.Name);

			foreach (var op in ops) {
				var touchesTrack = op.Name.StartsWith ("Track", StringComparison.Ordinal);
				var touchesDisc = op.Name.Contains ("DiscNumber");
				var expectTrack = touchesTrack ? op.Track : shape.Track;
				var expectDisc = touchesDisc ? op.Disc : shape.Disc;
				var parsed = MatroskaFile.Read (original).File!;
				op.Apply (parsed.Tag);
				var context = $"{shape.Name}: {op.Name}";
				AssertNumbers (parsed.Tag, expectTrack, shape.TotalTracks, expectDisc, shape.TotalDiscs, context + " (memory)");

				var again = SaveAndReread (parsed, original, out var bytes);
				AssertNumbers (again, expectTrack, shape.TotalTracks, expectDisc, shape.TotalDiscs, context + " (saved)");
				if (touchesTrack)
					Assert.IsFalse (HasTagString (bytes, shape.TrackText), context + ": the old track number is still in the file");
				if (touchesDisc)
					Assert.IsFalse (HasTagString (bytes, shape.DiscText), context + ": the old disc number is still in the file");
			}
		}
	}

	[TestMethod]
	public void CopyTo_NumbersOnly_KeepsTheTargetsTotals ()
	{
		var source = MatroskaFile.Read (DocumentWithSegment (TagsElement (TagElement (30, SimpleTag ("PART_NUMBER", "3")), TagElement (50, SimpleTag ("PART_NUMBER", "1"))))).File!.Tag;
		Assert.IsNull (source.TotalTracks);
		Assert.IsNull (source.TotalDiscs);
		foreach (var shape in NumberAndTotalShapes ()) {
			var original = DocumentWithSegment (shape.Tags, Master (0x1F43B675, new byte[] { 1 }));
			var parsed = MatroskaFile.Read (original).File!;
			source.CopyTo (parsed.Tag);

			AssertNumbers (parsed.Tag, 3, shape.TotalTracks, 1, shape.TotalDiscs, shape.Name + " (memory)");
			AssertNumbers (SaveAndReread (parsed, original, out _), 3, shape.TotalTracks, 1, shape.TotalDiscs, shape.Name + " (saved)");
		}
	}

	[TestMethod]
	public void Track_Set_KeepsTheSlashFormOfItsOwnElement ()
	{
		// ffmpeg reads "7/12" back as track 7 of 12. It does not read TOTAL_PARTS as the track total.
		var original = DocumentWithSegment (TagsElement (TagWithoutTargets (SimpleTag ("PART_NUMBER", "4/12"))), Master (0x1F43B675, new byte[] { 1 }));
		var parsed = MatroskaFile.Read (original).File!;
		parsed.Tag.Track = 7;

		var again = SaveAndReread (parsed, original, out var bytes);
		Assert.AreEqual (7u, again.Track);
		Assert.AreEqual (12u, again.TotalTracks);
		Assert.IsTrue (HasTagString (bytes, "7/12"));
		Assert.IsFalse (FileTargetHas (bytes, 30, "PART_NUMBER"));
	}

	[TestMethod]
	public void Track_Set_RemovesTheUntargetedNumberBesideLevel30 ()
	{
		// The level 30 number wins on read, but another reader would still see the untargeted 4 as a second track.
		var original = DocumentWithSegment (
			TagsElement (TagWithoutTargets (SimpleTag ("PART_NUMBER", "4")), TagElement (30, SimpleTag ("PART_NUMBER", "9"))),
			Master (0x1F43B675, new byte[] { 1 }));
		var parsed = MatroskaFile.Read (original).File!;
		Assert.AreEqual (9u, parsed.Tag.Track);
		parsed.Tag.Track = 7;

		var again = SaveAndReread (parsed, original, out var bytes);
		Assert.AreEqual (7u, again.Track);
		Assert.IsFalse (HasTagString (bytes, "4"));
		Assert.IsFalse (HasTagString (bytes, "9"));
	}

	[TestMethod]
	public void Read_TrackTotalAndDiscTotalNames_AreTheTotals ()
	{
		// ffmpeg copies Vorbis TRACKTOTAL and DISCTOTAL from FLAC into an untargeted Matroska tag.
		var ffmpeg = MatroskaFile.Read (DocumentWithSegment (TagsElement (TagWithoutTargets (
			SimpleTag ("PART_NUMBER", "4"), SimpleTag ("TRACKTOTAL", "12"),
			SimpleTag ("DISC", "2"), SimpleTag ("DISCTOTAL", "3"))))).File!.Tag;
		Assert.AreEqual (4u, ffmpeg.Track);
		Assert.AreEqual (12u, ffmpeg.TotalTracks);
		Assert.AreEqual (2u, ffmpeg.DiscNumber);
		Assert.AreEqual (3u, ffmpeg.TotalDiscs);

		var aliases = MatroskaFile.Read (DocumentWithSegment (TagsElement (TagElement (30,
			SimpleTag ("TOTALTRACKS", "13"), SimpleTag ("TOTALDISCS", "4"))))).File!.Tag;
		Assert.AreEqual (13u, aliases.TotalTracks);
		Assert.AreEqual (4u, aliases.TotalDiscs);

		// The spec's TOTAL_PARTS wins over the Vorbis names.
		var both = MatroskaFile.Read (DocumentWithSegment (TagsElement (
			TagElement (50, SimpleTag ("TOTAL_PARTS", "10"), SimpleTag ("TRACKTOTAL", "99")),
			TagElement (60, SimpleTag ("TOTAL_PARTS", "2"), SimpleTag ("DISCTOTAL", "98"))))).File!.Tag;
		Assert.AreEqual (10u, both.TotalTracks);
		Assert.AreEqual (2u, both.TotalDiscs);
	}

	[TestMethod]
	public void Total_SetOrClear_ReplacesTheTotalNames ()
	{
		var original = DocumentWithSegment (TagsElement (TagWithoutTargets (
			SimpleTag ("PART_NUMBER", "4"), SimpleTag ("TRACKTOTAL", "12"), SimpleTag ("TOTALTRACKS", "12"),
			SimpleTag ("DISC", "2"), SimpleTag ("DISCTOTAL", "3"), SimpleTag ("TOTALDISCS", "3"))),
			Master (0x1F43B675, new byte[] { 1 }));

		var set = MatroskaFile.Read (original).File!;
		set.Tag.TotalTracks = 20;
		set.Tag.TotalDiscs = 5;
		var setAgain = SaveAndReread (set, original, out var setBytes);
		AssertNumbers (setAgain, 4, 20, 2, 5, "set");
		foreach (var stale in new[] { "TRACKTOTAL", "TOTALTRACKS", "DISCTOTAL", "TOTALDISCS" })
			Assert.IsFalse (HasTagName (setBytes, stale), "set left " + stale);

		var clearTracks = MatroskaFile.Read (original).File!;
		clearTracks.Tag.TotalTracks = null;
		AssertNumbers (SaveAndReread (clearTracks, original, out _), 4, null, 2, 3, "clear tracks");

		var clearDiscs = MatroskaFile.Read (original).File!;
		clearDiscs.Tag.TotalDiscs = null;
		AssertNumbers (SaveAndReread (clearDiscs, original, out _), 4, 12, 2, null, "clear discs");
	}

	[TestMethod]
	public void Read_TwoAlbumTargets_TotalTracksComesFromTheDiscBlock ()
	{
		// The setter writes beside the disc PART_NUMBER, so the getter reads from there too.
		var original = DocumentWithSegment (
			TagsElement (
				TagElement (50, SimpleTag ("TOTAL_PARTS", "12")),
				TagElement (50, SimpleTag ("PART_NUMBER", "1"), SimpleTag ("TOTAL_PARTS", "10"))),
			Master (0x1F43B675, new byte[] { 1 }));
		var parsed = MatroskaFile.Read (original).File!;
		Assert.AreEqual (1u, parsed.Tag.DiscNumber);
		Assert.AreEqual (10u, parsed.Tag.TotalTracks);

		parsed.Tag.TotalTracks = 11;
		var again = SaveAndReread (parsed, original, out var bytes);
		Assert.AreEqual (1u, again.DiscNumber);
		Assert.AreEqual (11u, again.TotalTracks);
		Assert.IsFalse (HasTagString (bytes, "12"));
		Assert.IsFalse (HasTagString (bytes, "10"));
	}

	[TestMethod]
	public void DiscNumber_Clear_RemovesEveryExplicitAlbumPart ()
	{
		var original = DocumentWithSegment (
			TagsElement (TagElement (50, SimpleTag ("PART_NUMBER", "7")), TagElement (50, SimpleTag ("PART_NUMBER", "3"))),
			Master (0x1F43B675, new byte[] { 1 }));
		var parsed = MatroskaFile.Read (original).File!;
		Assert.AreEqual (7u, parsed.Tag.DiscNumber);
		parsed.Tag.DiscNumber = null;
		Assert.IsNull (parsed.Tag.DiscNumber);

		var again = SaveAndReread (parsed, original, out var bytes);
		Assert.IsNull (again.DiscNumber);
		Assert.IsFalse (FileTargetHas (bytes, 50, "PART_NUMBER"));
	}

	[TestMethod]
	public void DiscNumber_Set_LeavesOneExplicitAlbumPart ()
	{
		var original = DocumentWithSegment (
			TagsElement (TagElement (50, SimpleTag ("PART_NUMBER", "7")), TagElement (50, SimpleTag ("PART_NUMBER", "3"))),
			Master (0x1F43B675, new byte[] { 1 }));
		var parsed = MatroskaFile.Read (original).File!;
		parsed.Tag.DiscNumber = 5;

		var again = SaveAndReread (parsed, original, out var bytes);
		Assert.AreEqual (5u, again.DiscNumber);
		Assert.IsFalse (HasTagString (bytes, "7"));
		Assert.IsFalse (HasTagString (bytes, "3"));
	}

	[TestMethod]
	public void TotalDiscs_Set_LeavesOneVolumeTotal ()
	{
		var original = DocumentWithSegment (
			TagsElement (TagElement (60, SimpleTag ("TOTAL_PARTS", "9")), TagElement (60, SimpleTag ("TOTAL_PARTS", "8"))),
			Master (0x1F43B675, new byte[] { 1 }));
		var parsed = MatroskaFile.Read (original).File!;
		parsed.Tag.TotalDiscs = 5;

		var again = SaveAndReread (parsed, original, out var bytes);
		Assert.AreEqual (5u, again.TotalDiscs);
		Assert.IsFalse (HasTagString (bytes, "9"));
		Assert.IsFalse (HasTagString (bytes, "8"));
	}

	[TestMethod]
	public void TotalTracks_Set_LeavesOneTrackTotal ()
	{
		var original = DocumentWithSegment (
			TagsElement (TagElement (50, SimpleTag ("TOTAL_PARTS", "9")), TagWithoutTargets (SimpleTag ("TOTAL_PARTS", "8"))),
			Master (0x1F43B675, new byte[] { 1 }));
		var parsed = MatroskaFile.Read (original).File!;
		Assert.AreEqual (9u, parsed.Tag.TotalTracks);
		parsed.Tag.TotalTracks = 12;

		var again = SaveAndReread (parsed, original, out var bytes);
		Assert.AreEqual (12u, again.TotalTracks);
		Assert.IsFalse (HasTagString (bytes, "9"));
		Assert.IsFalse (HasTagString (bytes, "8"));
	}

	[TestMethod]
	public void TotalTracks_Set_ReplacesTheSlashTotal ()
	{
		// A file that keeps its total after the track number, as ffmpeg writes it, keeps that form (#205): the old
		// "/12" goes, and no TOTAL_PARTS is added beside the new one.
		var original = DocumentWithSegment (TagsElement (TagElement (30, SimpleTag ("PART_NUMBER", "4/12"))), Master (0x1F43B675, new byte[] { 1 }));
		var parsed = MatroskaFile.Read (original).File!;
		parsed.Tag.TotalTracks = 20;

		var again = SaveAndReread (parsed, original, out var bytes);
		Assert.AreEqual (4u, again.Track);
		Assert.AreEqual (20u, again.TotalTracks);
		Assert.IsFalse (HasTagString (bytes, "4/12"));
		Assert.IsTrue (HasTagString (bytes, "4/20"));
		Assert.IsFalse (HasTagName (bytes, "TOTAL_PARTS"));
	}

	static void AssertNumbers (MatroskaTag tag, uint? track, uint? totalTracks, uint? disc, uint? totalDiscs, string context)
	{
		Assert.AreEqual (track, tag.Track, context + ": Track");
		Assert.AreEqual (totalTracks, tag.TotalTracks, context + ": TotalTracks");
		Assert.AreEqual (disc, tag.DiscNumber, context + ": DiscNumber");
		Assert.AreEqual (totalDiscs, tag.TotalDiscs, context + ": TotalDiscs");
	}

	static MatroskaTag SaveAndReread (MatroskaFile parsed, byte[] original, out byte[] bytes)
	{
		var fs = new MockFileSystem ();
		fs.AddFile ("/numbers.mkv", original);
		var saved = parsed.SaveToFile ("/numbers.mkv", original, fs);
		Assert.IsTrue (saved.IsSuccess, saved.Error);
		bytes = fs.ReadAllBytes ("/numbers.mkv");
		var result = MatroskaFile.Read (bytes);
		Assert.IsTrue (result.IsSuccess, result.Error);
		return result.File!.Tag;
	}

	static List<ulong> TargetLevelsInOrder (byte[] file)
	{
		var levels = new List<ulong> ();
		var pattern = Nesting.EbmlId (0x68CA);
		foreach (var i in PlacesOf (file, pattern)) {
			var at = i + pattern.Length;
			if (at + 1 < file.Length && file[at] == 0x81)
				levels.Add (file[at + 1]);
		}

		return levels;
	}

	// A TagString element holding exactly this text.
	static bool HasTagString (byte[] file, string text) =>
		IndexOf (file, Element (0x4487, Encoding.UTF8.GetBytes (text))) >= 0;

	static bool HasTagName (byte[] file, string name) =>
		IndexOf (file, Element (0x45A3, Encoding.UTF8.GetBytes (name))) >= 0;

	[TestMethod]
	public void Save_EmptyTargets_StaysEmptyAndOmitsTargetType50 ()
	{
		var original = DocumentWithSegment (
			TagsElement (Master (0x7373, Nesting.Concat (
				Master (0x63C0, Array.Empty<byte> ()),
				SimpleTag ("TITLE", "Old"),
				SimpleTag ("PART_NUMBER", "4")))),
			Master (0x1F43B675, new byte[] { 1 }));
		var parsed = MatroskaFile.Read (original).File!;
		Assert.AreEqual (4u, parsed.Tag.Track);
		Assert.IsNull (parsed.Tag.DiscNumber);
		parsed.Tag.Title = "Renamed";

		var fs = new MockFileSystem ();
		fs.AddFile ("/empty-targets.mkv", original);
		Assert.IsTrue (parsed.SaveToFile ("/empty-targets.mkv", original, fs).IsSuccess);
		var bytes = fs.ReadAllBytes ("/empty-targets.mkv");
		var again = MatroskaFile.Read (bytes).File!.Tag;

		Assert.AreEqual ("Renamed", again.Title);
		Assert.AreEqual (4u, again.Track);
		Assert.IsNull (again.DiscNumber);
		Assert.IsTrue (IndexOf (bytes, Nesting.EbmlId (MatroskaIds.Targets)) >= 0);
		Assert.IsTrue (AllTagsHaveTargets (bytes));
		Assert.IsTrue (IndexOf (bytes, Element (0x68CA, new byte[] { 50 })) < 0);
	}

	[TestMethod]
	public void Read_EmptyTargetTypeValue_MatchesStoredAlbumLevel ()
	{
		var empty = Master (0x7373, Nesting.Concat (
			Master (0x63C0, Element (0x68CA, Array.Empty<byte> ())),
			SimpleTag ("PART_NUMBER", "3"),
			SimpleTag ("TOTAL_PARTS", "4"),
			SimpleTag ("TITLE", "Album")));
		var stored = TagsElement (TagElement (50,
			SimpleTag ("PART_NUMBER", "3"),
			SimpleTag ("TOTAL_PARTS", "4"),
			SimpleTag ("TITLE", "Album")));
		var fromEmpty = MatroskaFile.Read (DocumentWithSegment (TagsElement (empty))).File!.Tag;
		var fromStored = MatroskaFile.Read (DocumentWithSegment (stored)).File!.Tag;

		Assert.AreEqual (fromStored.DiscNumber, fromEmpty.DiscNumber);
		Assert.AreEqual (fromStored.TotalDiscs, fromEmpty.TotalDiscs);
		Assert.AreEqual (fromStored.Track, fromEmpty.Track);
		Assert.AreEqual (fromStored.TotalTracks, fromEmpty.TotalTracks);
		Assert.AreEqual (3u, fromEmpty.DiscNumber);
		Assert.AreEqual (4u, fromEmpty.TotalTracks);
		Assert.IsNull (fromEmpty.Track);
		Assert.IsNull (fromEmpty.TotalDiscs);

		var original = DocumentWithSegment (TagsElement (empty), Master (0x1F43B675, new byte[] { 1 }));
		var parsed = MatroskaFile.Read (original).File!;
		parsed.Tag.Album = "Saved";
		var fs = new MockFileSystem ();
		fs.AddFile ("/empty-level.mkv", original);
		Assert.IsTrue (parsed.SaveToFile ("/empty-level.mkv", original, fs).IsSuccess);
		var bytes = fs.ReadAllBytes ("/empty-level.mkv");
		var again = MatroskaFile.Read (bytes).File!.Tag;

		Assert.AreEqual ("Saved", again.Album);
		Assert.AreEqual (3u, again.DiscNumber);
		Assert.AreEqual (4u, again.TotalTracks);
		Assert.IsNull (again.Track);
		Assert.IsNull (again.TotalDiscs);
		Assert.IsTrue (IndexOf (bytes, Element (0x68CA, new byte[] { 50 })) >= 0);
		Assert.IsTrue (IndexOf (bytes, Element (0x68CA, Array.Empty<byte> ())) < 0);
		Assert.IsTrue (IndexOf (bytes, Element (0x68CA, new byte[] { 0 })) < 0);
	}

	[TestMethod]
	public void Read_ArtistOnlyOnAlbum_AppliesToTheTrack ()
	{
		var file = DocumentWithSegment (TagsElement (
			TagElement (50, SimpleTag ("ARTIST", "Album Artist"), SimpleTag ("TITLE", "Album Name")),
			TagElement (30, SimpleTag ("TITLE", "Track Name"))));

		var tag = MatroskaFile.Read (file).File!.Tag;

		Assert.AreEqual ("Track Name", tag.Title);
		Assert.AreEqual ("Album Name", tag.Album);
		Assert.AreEqual ("Album Artist", tag.Artist);
		Assert.AreEqual (1, tag.AlbumArtists.Length);
		Assert.AreEqual ("Album Artist", tag.AlbumArtists[0]);
	}

	[TestMethod]
	public void Read_SeveralArtistsAtTheTrack_StaySeparate ()
	{
		var file = DocumentWithSegment (TagsElement (TagElement (30, SimpleTag ("ARTIST", "Ada"), SimpleTag ("ARTIST", "Bea"))));

		var tag = MatroskaFile.Read (file).File!.Tag;

		Assert.AreEqual ("Ada", tag.Artist);
		Assert.AreEqual (2, tag.Performers.Length);
		Assert.AreEqual ("Ada", tag.Performers[0]);
		Assert.AreEqual ("Bea", tag.Performers[1]);
	}

	[TestMethod]
	public void Performers_ReplacingTwoArtists_DropsTheExtraName ()
	{
		var file = DocumentWithSegment (TagsElement (
			TagElement (50, SimpleTag ("TITLE", "Album")),
			TagElement (30, SimpleTag ("ARTIST", "Ada"), SimpleTag ("ARTIST", "Bea"))));
		var tag = MatroskaFile.Read (file).File!.Tag;

		tag.Performers = new[] { "Cara" };

		Assert.AreEqual ("Cara", tag.Artist);
		Assert.AreEqual (1, tag.Performers.Length);
		Assert.AreEqual ("Cara", tag.Performers[0]);
		Assert.AreEqual ("Album", tag.Album);
	}

	[TestMethod]
	public void Performers_TwoNewNames_KeepBothWhenOneArtistWasStored ()
	{
		var file = DocumentWithSegment (TagsElement (TagElement (30, SimpleTag ("ARTIST", "Ada"))));
		var tag = MatroskaFile.Read (file).File!.Tag;

		tag.Performers = new[] { "Cara", "Dee" };

		Assert.AreEqual (2, tag.Performers.Length);
		Assert.AreEqual ("Cara", tag.Performers[0]);
		Assert.AreEqual ("Dee", tag.Performers[1]);
	}

	[TestMethod]
	public void Performers_Blank_RemovesTheStoredArtists ()
	{
		var file = DocumentWithSegment (TagsElement (TagElement (30, SimpleTag ("ARTIST", "Ada"), SimpleTag ("ARTIST", "Bea"))));
		var tag = MatroskaFile.Read (file).File!.Tag;

		tag.Performers = new[] { "", null! };

		Assert.AreEqual (0, tag.Performers.Length);
		Assert.IsNull (tag.Artist);
	}

	[TestMethod]
	public void AlbumArtists_Empty_RemovesTheAlbumArtist ()
	{
		var file = DocumentWithSegment (TagsElement (
			TagElement (50, SimpleTag ("ARTIST", "Album Artist"), SimpleTag ("TITLE", "Album")),
			TagElement (30, SimpleTag ("TITLE", "Track"))));
		var tag = MatroskaFile.Read (file).File!.Tag;

		tag.AlbumArtists = Array.Empty<string> ();

		Assert.AreEqual (0, tag.AlbumArtists.Length);
		Assert.AreEqual ("Album", tag.Album);
		Assert.AreEqual ("Track", tag.Title);
	}

	[TestMethod]
	public void Read_ChapterTitle_IsNotTheFileTitle ()
	{
		var file = DocumentWithSegment (TagsElement (
			TagElement (50, SimpleTag ("TITLE", "Movie")),
			ChapterTagElement (30, TagChapterUid (1), SimpleTag ("TITLE", "Chapter"))));

		var tag = MatroskaFile.Read (file).File!.Tag;

		Assert.AreEqual ("Movie", tag.Title);
		Assert.AreEqual ("Movie", tag.Album);
	}

	[TestMethod]
	public void Read_TrackTitle_IsNotTheFileTitle ()
	{
		// Turning Lime stores TITLE on track UID 2. The file title is the segment title.
		var info = SegmentInfo ("Turning Lime");
		var file = DocumentWithSegment (info, TagsElement (
			TagElement (50, SimpleTag ("GENRE", "Test")),
			ChapterTagElement (50, TagTrackUid (2),
				SimpleTag ("TITLE", "The Noise"),
				SimpleTag ("DESCRIPTION", "Useless background noise"))));

		var tag = MatroskaFile.Read (file).File!.Tag;

		Assert.AreEqual ("Turning Lime", tag.Title);
		Assert.AreEqual ("Test", tag.Genre);
		Assert.IsNull (tag.Description);
	}

	[TestMethod]
	public void Read_EditionTitle_IsNotTheFileTitle ()
	{
		var info = SegmentInfo ("Segment Title");
		var file = DocumentWithSegment (info, TagsElement (ChapterTagElement (50, TagEditionUid (1), SimpleTag ("TITLE", "Edition"))));

		Assert.AreEqual ("Segment Title", MatroskaFile.Read (file).File!.Tag.Title);
	}

	[TestMethod]
	public void Read_NonDefaultLanguage_LosesToTheDefault ()
	{
		var file = DocumentWithSegment (TagsElement (TagElement (30,
			SimpleTag ("TITLE", "Bonjour", isDefault: false),
			SimpleTag ("TITLE", "Hello"))));

		Assert.AreEqual ("Hello", MatroskaFile.Read (file).File!.Tag.Title);
	}

	[TestMethod]
	public void Read_SegmentTitle_FillsInWhenTagsHaveNoTitle ()
	{
		var info = SegmentInfo ("Segment Title");
		var tagged = DocumentWithSegment (info, TagsElement (TagElement (30, SimpleTag ("TITLE", "Real Title"))));
		var bare = Document (Master (0x18538067, info));

		Assert.AreEqual ("Real Title", MatroskaFile.Read (tagged).File!.Tag.Title);
		Assert.AreEqual ("Segment Title", MatroskaFile.Read (bare).File!.Tag.Title);
	}

	[TestMethod]
	public void Read_GenreOnly_KeepsSegmentTitle ()
	{
		var info = SegmentInfo ("Segment Title");
		var file = DocumentWithSegment (info, TagsElement (TagElement (30, SimpleTag ("GENRE", "Drama"))));

		var tag = MatroskaFile.Read (file).File!.Tag;

		Assert.AreEqual ("Segment Title", tag.Title);
		Assert.AreEqual ("Drama", tag.Genre);
	}

	[TestMethod]
	public void Read_EmptyTitle_BlocksSegmentTitle ()
	{
		var info = SegmentInfo ("Segment Title");
		var file = DocumentWithSegment (info, TagsElement (TagElement (30, SimpleTag ("TITLE", ""))));

		Assert.IsNull (MatroskaFile.Read (file).File!.Tag.Title);
	}

	[TestMethod]
	public void Read_HugeDuration_DoesNotThrow ()
	{
		// 1e20 ticks at the default 1 ms scale is 1e17 seconds, past TimeSpan.
		var info = Master (0x1549A966, Element (0x4489, FloatData4 (1e20f)));
		var file = Document (Master (0x18538067, info));

		var result = MatroskaFile.Read (file);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.IsNull (result.File!.Duration);
	}

	// RFC 9559 §5.1.2.10: Duration is the "Duration of the Segment, expressed in Segment Ticks, which are based on
	// TimestampScale", and §5.1.2.9: TimestampScale is the "Base unit for Segment Ticks and Track Ticks, in nanoseconds".
	// So 1,008 ticks are 1.008 s at 1,000,000 ns (0x0F4240) and 0.1008 s at 100,000 ns (0x0186A0). ffmpeg 9.1 wrote the
	// first pair for `ffmpeg -f lavfi -i sine=duration=1 -c:a libopus x.mka` (ffprobe 9.1: duration=1.008000); with the
	// scale of that file changed to 0x0186A0, ffprobe 9.1 prints duration=0.100800, MediaInfo 26.12 101 ms and exiftool
	// 13.71 0.10 s.
	[TestMethod]
	[DataRow (new byte[] { 0x0F, 0x42, 0x40 }, 1500f, 1500.0)]
	[DataRow (new byte[] { 0x0F, 0x42, 0x40 }, 1008f, 1008.0)]
	[DataRow (new byte[] { 0x01, 0x86, 0xA0 }, 1008f, 100.8)]
	public void Read_Duration_UsesTimestampScale (byte[] nanosecondsPerTick, float ticks, double milliseconds)
	{
		var scale = Element (0x2AD7B1, nanosecondsPerTick);
		var duration = Element (0x4489, FloatData4 (ticks));
		var info = Master (0x1549A966, Nesting.Concat (scale, duration));
		var audio = TracksElement (Master (0xAE, Element (0x83, new byte[] { 2 })));
		var video = TracksElement (Master (0xAE, Element (0x83, new byte[] { 1 })));
		var file = Document (Master (0x18538067, Nesting.Concat (info, audio, video, TagsElement (TagElement (30, SimpleTag ("GENRE", "Drama"))))));

		var result = MatroskaFile.Read (file);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (TimeSpan.FromMilliseconds (milliseconds), result.File!.Duration);
		Assert.AreEqual (MediaTypes.Audio | MediaTypes.Video, result.File.MediaTypes);
		Assert.AreEqual ("Drama", result.File.Tag.Genre);
	}

	[TestMethod]
	public void Read_PaddingBeforeInfo_StillReadsTheSegment ()
	{
		// A live-style segment uses an unknown size and then padding before the first element.
		var info = Master (0x1549A966, Nesting.Concat (
			Element (0x7BA9, "After Junk"u8),
			Element (0x4489, FloatData4 (2000f))));
		var segment = Nesting.Concat (Nesting.EbmlId (0x18538067), new byte[] { 0xFF }, new byte[] { 0x0A, 0x0A, 0x0A, 0x0A }, info);
		var result = MatroskaFile.Read (Document (segment));

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual ("After Junk", result.File!.Tag.Title);
		Assert.AreEqual (TimeSpan.FromSeconds (2), result.File.Duration);
	}

	[TestMethod]
	public void Read_Tracks_ReportAudioAndVideoProperties ()
	{
		var audio = Master (0xAE, Nesting.Concat (
			Element (0x83, new byte[] { 2 }),
			Element (0x86, "A_VORBIS"u8),
			Master (0xE1, Nesting.Concat (
				Element (0xB5, FloatData4 (48000f)),
				Element (0x9F, new byte[] { 2 }),
				Element (0x6264, new byte[] { 16 })))));
		var video = Master (0xAE, Nesting.Concat (
			Element (0x83, new byte[] { 1 }),
			Element (0x86, "V_VP8"u8),
			Master (0xE0, Nesting.Concat (
				Element (0xB0, new byte[] { 0x02, 0x80 }),
				Element (0xBA, new byte[] { 0x01, 0x68 })))));
		var file = DocumentWithSegment (TracksElement (Nesting.Concat (audio, video)));

		IMediaFile media = MatroskaFile.Read (file).File!;

		Assert.AreEqual (48000, media.AudioProperties!.SampleRate);
		Assert.AreEqual (2, media.AudioProperties.Channels);
		Assert.AreEqual (16, media.AudioProperties.BitsPerSample);
		Assert.AreEqual ("Vorbis", media.AudioProperties.Codec);
		var videoProps = media.VideoProperties!.Value;
		Assert.AreEqual (640, videoProps.Width);
		Assert.AreEqual (360, videoProps.Height);
		Assert.AreEqual ("VP8", videoProps.Codec);
	}

	/// <summary>
	/// RFC 9559 §15: ProjectionPoseRoll asks for a counter-clockwise turn at presentation, so the clockwise rotation is
	/// its negative. ffmpeg writes -display_rotation 90 as roll 90 and ffprobe reads it back as rotation 90 (counter-
	/// clockwise); the same picture from MP4 is exiftool's and mediainfo's Rotation 270. Yaw, pitch or a projection
	/// other than rectangular (0) is not a flat rotation (§5.1.4.1.28.42 to .46), so those report 0.
	/// </summary>
	[TestMethod]
	[DataRow (0u, 0.0, 0.0, 90.0, 270)]
	[DataRow (0u, 0.0, 0.0, -90.0, 90)]
	[DataRow (0u, 0.0, 0.0, 180.0, 180)]
	[DataRow (0u, 0.0, 0.0, -180.0, 180)]
	[DataRow (0u, 0.0, 0.0, 45.0, 315)]
	[DataRow (0u, 0.0, 0.0, 0.0, 0)]
	[DataRow (0u, 180.0, 0.0, 90.0, 0)]
	[DataRow (0u, 0.0, 30.0, 90.0, 0)]
	[DataRow (1u, 0.0, 0.0, 90.0, 0)]
	[DataRow (0u, 0.0, 0.0, 270.0, 0)]
	public void Read_ProjectionPoseRoll_IsTheClockwiseRotation (uint projectionType, double yaw, double pitch, double roll, int rotation)
	{
		var projection = Master (0x7670,
			Element (0x7671, [(byte)projectionType]),
			Element (0x7673, FloatData8 (yaw)),
			Element (0x7674, FloatData8 (pitch)),
			Element (0x7675, FloatData8 (roll)));
		var video = Master (0xAE, Nesting.Concat (
			Element (0x83, new byte[] { 1 }),
			Element (0x86, "V_MPEG4/ISO/AVC"u8),
			Master (0xE0, Nesting.Concat (Element (0xB0, new byte[] { 0x01, 0x40 }), Element (0xBA, new byte[] { 0xF0 }), projection))));
		var file = DocumentWithSegment (TracksElement (video));

		IMediaFile media = MatroskaFile.Read (file).File!;

		Assert.AreEqual (new VideoProperties (TimeSpan.Zero, 320, 240, 0, 0, "H.264") { Rotation = rotation }, media.VideoProperties);
	}

	[TestMethod]
	public void Read_VideoWithoutProjection_HasNoRotation ()
	{
		var video = Master (0xAE, Nesting.Concat (
			Element (0x83, new byte[] { 1 }),
			Master (0xE0, Nesting.Concat (Element (0xB0, new byte[] { 0x01, 0x40 }), Element (0xBA, new byte[] { 0xF0 })))));

		IMediaFile media = MatroskaFile.Read (DocumentWithSegment (TracksElement (video))).File!;

		Assert.AreEqual (0, media.VideoProperties!.Value.Rotation);
	}

	[TestMethod]
	public void Read_DefaultTrack_WinsOverAnEarlierDisabledTrack ()
	{
		// FlagDefault defaults to 1. A commentary track marked 0 must not hide the main track.
		var commentary = Master (0xAE, Nesting.Concat (
			Element (0x83, new byte[] { 2 }),
			Element (0x88, new byte[] { 0 }),
			Master (0xE1, Element (0xB5, FloatData4 (22050f)))));
		var main = Master (0xAE, Nesting.Concat (
			Element (0x83, new byte[] { 2 }),
			Master (0xE1, Element (0xB5, FloatData4 (48000f)))));
		var small = Master (0xAE, Nesting.Concat (
			Element (0x83, new byte[] { 1 }),
			Element (0x88, new byte[] { 0 }),
			Master (0xE0, Nesting.Concat (Element (0xB0, new byte[] { 1, 0x40 }), Element (0xBA, new byte[] { 0xF0 })))));
		var picture = Master (0xAE, Nesting.Concat (
			Element (0x83, new byte[] { 1 }),
			Master (0xE0, Nesting.Concat (Element (0xB0, new byte[] { 0x02, 0x80 }), Element (0xBA, new byte[] { 0x01, 0x68 })))));
		var file = DocumentWithSegment (TracksElement (Nesting.Concat (commentary, main, small, picture)));

		IMediaFile media = MatroskaFile.Read (file).File!;
		var video = media.VideoProperties!.Value;

		Assert.AreEqual (48000, media.AudioProperties!.SampleRate);
		Assert.AreEqual (640, video.Width);
		Assert.AreEqual (360, video.Height);
	}

	[TestMethod]
	public void Read_VfwFourCc_Mp42_IsMpeg4Visual ()
	{
		var header = new byte[40];
		header[0] = 40;
		"MP42"u8.CopyTo (header.AsSpan (16));
		var video = Master (0xAE, Nesting.Concat (
			Element (0x83, new byte[] { 1 }),
			Element (0x86, "V_MS/VFW/FOURCC"u8),
			Element (0x63A2, header),
			Master (0xE0, Nesting.Concat (Element (0xB0, new byte[] { 0x03, 0x56 }), Element (0xBA, new byte[] { 0x01, 0xE0 })))));
		var file = DocumentWithSegment (TracksElement (video));

		var videoProps = ((IMediaFile)MatroskaFile.Read (file).File!).VideoProperties!.Value;

		Assert.AreEqual ("MPEG-4 Visual", videoProps.Codec);
	}

	[TestMethod]
	public void Read_VfwFourCc_UnknownPrintable_IsTheFourCc ()
	{
		var header = new byte[40];
		header[0] = 40;
		"H264"u8.CopyTo (header.AsSpan (16));
		var video = Master (0xAE, Nesting.Concat (
			Element (0x83, new byte[] { 1 }),
			Element (0x86, "V_MS/VFW/FOURCC"u8),
			Element (0x63A2, header),
			Master (0xE0, Nesting.Concat (Element (0xB0, new byte[] { 0x02, 0x80 }), Element (0xBA, new byte[] { 0x01, 0x68 })))));
		var file = DocumentWithSegment (TracksElement (video));

		var videoProps = ((IMediaFile)MatroskaFile.Read (file).File!).VideoProperties!.Value;

		Assert.AreEqual ("H264", videoProps.Codec);
	}

	[TestMethod]
	public void Read_NestedSortWith_FillsTheSortNames ()
	{
		var file = DocumentWithSegment (TagsElement (
			TagElement (50, SimpleTagWithSort ("TITLE", "The Album", "album")),
			TagElement (30,
				SimpleTagWithSort ("TITLE", "The Song", "song"),
				SimpleTagWithSort ("ARTIST", "Ada", "ada"),
				SimpleTag ("TITLE_SORT", "flat"))));

		var tag = MatroskaFile.Read (file).File!.Tag;

		Assert.AreEqual ("song", tag.TitleSort);
		Assert.AreEqual ("ada", tag.ArtistSort);
		Assert.AreEqual ("album", tag.AlbumSort);
		Assert.AreEqual ("The Song", tag.Title);
		Assert.AreEqual ("The Album", tag.Album);
	}

	[TestMethod]
	public void Read_ZeroTargetUid_StaysOnTheFile ()
	{
		foreach (var id in new ulong[] { 0x63C5, 0x63C9, 0x63C4, 0x63C6 }) {
			var file = DocumentWithSegment (TagsElement (ChapterTagElement (30, Element (id, new byte[] { 0 }), SimpleTag ("TITLE", "All"))));
			Assert.AreEqual ("All", MatroskaFile.Read (file).File!.Tag.Title, id.ToString ("X", System.Globalization.CultureInfo.InvariantCulture));
		}

		var empty = DocumentWithSegment (TagsElement (ChapterTagElement (30, Element (0x63C5, Array.Empty<byte> ()), SimpleTag ("TITLE", "Empty"))));
		Assert.AreEqual ("Empty", MatroskaFile.Read (empty).File!.Tag.Title);
	}

	[TestMethod]
	public void Read_MixedTargetUids_ZeroMeansAll_RegardlessOfOrder ()
	{
		foreach (var id in new ulong[] { 0x63C5, 0x63C9, 0x63C4, 0x63C6 }) {
			var label = id.ToString ("X", System.Globalization.CultureInfo.InvariantCulture);
			var zeroThenSpecific = Nesting.Concat (Element (id, new byte[] { 0 }), Element (id, new byte[] { 1 }));
			var specificThenZero = Nesting.Concat (Element (id, new byte[] { 1 }), Element (id, new byte[] { 0 }));
			var twoSpecific = Nesting.Concat (Element (id, new byte[] { 1 }), Element (id, new byte[] { 2 }));

			Assert.AreEqual ("All", TitleOf (zeroThenSpecific), label);
			Assert.AreEqual ("All", TitleOf (specificThenZero), label);
			Assert.IsNull (TitleOf (twoSpecific), label);
		}
	}

	static string? TitleOf (byte[] targetUids)
	{
		var file = DocumentWithSegment (TagsElement (ChapterTagElement (30, targetUids, SimpleTag ("TITLE", "All"))));
		return MatroskaFile.Read (file).File!.Tag.Title;
	}

	[TestMethod]
	public void Read_DocTypeTerminatedByNul_StillOpens ()
	{
		var file = Document (Master (0x18538067, TagsElement (TagElement (30, SimpleTag ("TITLE", "Kept")))), "matroska\0");

		var result = MatroskaFile.Read (file);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual ("Kept", result.File!.Tag.Title);
	}

	[TestMethod]
	public void Read_TagString_StopsAtTheFirstNul ()
	{
		var file = DocumentWithSegment (TagsElement (TagElement (30, SimpleTag ("TITLE", "eb\0l"))));

		Assert.AreEqual ("eb", MatroskaFile.Read (file).File!.Tag.Title);
	}

	[TestMethod]
	public void SortSet_ReplacesTheNestedSort ()
	{
		var file = DocumentWithSegment (TagsElement (
			TagElement (50, SimpleTagWithSort ("TITLE", "The Album", "album")),
			TagElement (30,
				SimpleTagWithSort ("TITLE", "The Song", "song"),
				SimpleTagWithSort ("ARTIST", "Ada", "ada"))));
		var tag = MatroskaFile.Read (file).File!.Tag;

		tag.TitleSort = "other";
		tag.ArtistSort = "other artist";
		tag.AlbumSort = "other album";

		Assert.AreEqual ("other", tag.TitleSort);
		Assert.AreEqual ("other artist", tag.ArtistSort);
		Assert.AreEqual ("other album", tag.AlbumSort);
		Assert.AreEqual ("The Song", tag.Title);
		Assert.AreEqual ("Ada", tag.Artist);
		Assert.AreEqual ("The Album", tag.Album);

		tag.TitleSort = null;
		tag.ArtistSort = null;
		tag.AlbumSort = null;

		Assert.IsNull (tag.TitleSort);
		Assert.IsNull (tag.ArtistSort);
		Assert.IsNull (tag.AlbumSort);
	}

	[TestMethod]
	public void SortSet_SharedAlbumTitle_KeepsBothSorts ()
	{
		var file = DocumentWithSegment (TagsElement (
			TagElement (50, SimpleTagWithSort ("TITLE", "The Album", "album")),
			TagElement (30, SimpleTag ("GENRE", "Jazz"))));
		var tag = MatroskaFile.Read (file).File!.Tag;

		Assert.AreEqual ("The Album", tag.Title);
		Assert.AreEqual ("The Album", tag.Album);
		Assert.AreEqual ("album", tag.AlbumSort);

		tag.TitleSort = "track sort";

		Assert.AreEqual ("track sort", tag.TitleSort);
		Assert.AreEqual ("album", tag.AlbumSort);
		Assert.AreEqual ("The Album", tag.Title);
		Assert.AreEqual ("The Album", tag.Album);

		tag.AlbumSort = "other";

		Assert.AreEqual ("track sort", tag.TitleSort);
		Assert.AreEqual ("other", tag.AlbumSort);
	}

	[TestMethod]
	public void SortSet_Null_ClearsAFlatSortAboveTheItem ()
	{
		var album = MatroskaFile.Read (DocumentWithSegment (TagsElement (
			TagElement (50, SimpleTagWithSort ("TITLE", "The Album", "album"), SimpleTag ("ALBUM_SORT", "flat")),
			TagElement (30, SimpleTag ("GENRE", "Jazz"))))).File!.Tag;
		Assert.AreEqual ("album", album.AlbumSort);
		album.AlbumSort = null;
		Assert.IsNull (album.AlbumSort);

		var title = MatroskaFile.Read (DocumentWithSegment (TagsElement (
			TagElement (50, SimpleTag ("TITLE", "The Album"), SimpleTag ("TITLE_SORT", "flat")),
			TagElement (30, SimpleTag ("TITLE", "The Song"))))).File!.Tag;
		Assert.IsNull (title.TitleSort);
		title.TitleSort = null;
		Assert.IsNull (title.TitleSort);

		var artist = MatroskaFile.Read (DocumentWithSegment (TagsElement (
			TagElement (50, SimpleTag ("ARTIST_SORT", "flat")),
			TagElement (30, SimpleTag ("ARTIST", "Ada"))))).File!.Tag;
		Assert.AreEqual ("flat", artist.ArtistSort);
		artist.ArtistSort = null;
		Assert.IsNull (artist.ArtistSort);
	}

	[TestMethod]
	public void Read_DecimalBpm_Truncates ()
	{
		var whole = DocumentWithSegment (TagsElement (TagElement (30, SimpleTag ("BPM", "120.0"))));
		var fraction = DocumentWithSegment (TagsElement (TagElement (30, SimpleTag ("BPM", "98.7"))));

		Assert.AreEqual (120u, MatroskaFile.Read (whole).File!.Tag.BeatsPerMinute);
		Assert.AreEqual (98u, MatroskaFile.Read (fraction).File!.Tag.BeatsPerMinute);
	}

	[TestMethod]
	public void Read_OmittedSamplingFrequency_DefaultsTo8000 ()
	{
		var audio = Master (0xAE, Nesting.Concat (
			Element (0x83, new byte[] { 2 }),
			Master (0xE1, Element (0x9F, new byte[] { 2 }))));
		var file = DocumentWithSegment (TracksElement (audio));

		var media = (IMediaFile)MatroskaFile.Read (file).File!;

		Assert.AreEqual (8000, media.AudioProperties!.SampleRate);
		Assert.AreEqual (2, media.AudioProperties.Channels);
	}

	[TestMethod]
	public void Read_OutputSamplingFrequency_IsThePlaybackRate ()
	{
		var audio = Master (0xAE, Nesting.Concat (
			Element (0x83, new byte[] { 2 }),
			Element (0x86, "A_AAC"u8),
			Master (0xE1, Nesting.Concat (
				Element (0xB5, FloatData4 (24000f)),
				Element (0x78B5, FloatData4 (48000f))))));
		var file = DocumentWithSegment (TracksElement (audio));

		Assert.AreEqual (48000, ((IMediaFile)MatroskaFile.Read (file).File!).AudioProperties!.SampleRate);
	}

	[TestMethod]
	public void Read_Opus_Reports48000UnlessTheOutputFrequencyIsSet ()
	{
		var stored = Master (0xAE, Nesting.Concat (
			Element (0x83, new byte[] { 2 }),
			Element (0x86, "A_OPUS"u8),
			Master (0xE1, Element (0xB5, FloatData4 (44100f)))));
		var overridden = Master (0xAE, Nesting.Concat (
			Element (0x83, new byte[] { 2 }),
			Element (0x86, "A_OPUS"u8),
			Master (0xE1, Nesting.Concat (
				Element (0xB5, FloatData4 (44100f)),
				Element (0x78B5, FloatData4 (16000f))))));

		Assert.AreEqual (48000, ((IMediaFile)MatroskaFile.Read (DocumentWithSegment (TracksElement (stored))).File!).AudioProperties!.SampleRate);
		Assert.AreEqual (16000, ((IMediaFile)MatroskaFile.Read (DocumentWithSegment (TracksElement (overridden))).File!).AudioProperties!.SampleRate);
	}

	[TestMethod]
	public void Read_ImageAttachment_IsAPicture_AndAFontIsNot ()
	{
		var png = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3 };
		var cover = Master (0x61A7, Nesting.Concat (
			Element (0x466E, "cover.png"u8),
			Element (0x4660, "image/png"u8),
			Element (0x467E, "Front"u8),
			Element (0x465C, png)));
		var font = Master (0x61A7, Nesting.Concat (
			Element (0x466E, "font.ttf"u8),
			Element (0x4660, "application/x-truetype-font"u8),
			Element (0x465C, new byte[] { 1, 2, 3, 4 })));
		var file = DocumentWithSegment (Master (0x1941A469, Nesting.Concat (cover, font)));

		var pictures = MatroskaFile.Read (file).File!.Tag.Pictures;

		Assert.AreEqual (1, pictures.Length);
		Assert.AreEqual ("image/png", pictures[0].MimeType);
		Assert.AreEqual (PictureType.FrontCover, pictures[0].PictureType);
		Assert.AreEqual ("Front", pictures[0].Description);
		CollectionAssert.AreEqual (png, pictures[0].PictureData.ToArray ());
	}

	[TestMethod]
	public void Read_OfficialTagNames_FillTheCommonProperties ()
	{
		var file = DocumentWithSegment (TagsElement (TagElement (30,
			SimpleTag ("DATE_RECORDED", "2017"),
			SimpleTag ("ACTOR", "Lime"),
			SimpleTag ("SUBTITLE", "Theme"),
			SimpleTag ("BPM", "96"),
			SimpleTag ("MUSICBRAINZ_TRACKID", "abc"),
			SimpleTag ("TITLE_SORT", "lime"))));

		var tag = MatroskaFile.Read (file).File!.Tag;

		Assert.AreEqual ("2017", tag.OriginalReleaseDate);
		Assert.IsNull (tag.Artist);
		Assert.AreEqual ("Lime", tag.Performers[0]);
		Assert.AreEqual ("Theme", tag.Subtitle);
		Assert.AreEqual (96u, tag.BeatsPerMinute);
		Assert.AreEqual ("abc", tag.MusicBrainzTrackId);
		Assert.AreEqual ("abc", tag.MusicBrainzRecordingId, "MUSICBRAINZ_TRACKID holds the recording ID, as in Vorbis comments (#364)");
		Assert.AreEqual ("lime", tag.TitleSort);
	}

	[TestMethod]
	public void Read_TagsAfterKnownCluster_AreRead ()
	{
		var cluster = Master (0x1F43B675, Element (0xEC, new byte[4]));
		var file = Document (Master (0x18538067, Nesting.Concat (cluster, TagsElement (TagElement (30, SimpleTag ("TITLE", "After"))))));

		Assert.AreEqual ("After", MatroskaFile.Read (file).File!.Tag.Title);
	}

	[TestMethod]
	public void Read_UnknownSizeCluster_DoesNotSwallowTheFollowingTags ()
	{
		var cluster = Nesting.Concat (Nesting.EbmlId (0x1F43B675), new byte[] { 0xFF }, Element (0xEC, new byte[4]));
		var file = Document (Master (0x18538067, Nesting.Concat (cluster, TagsElement (TagElement (30, SimpleTag ("TITLE", "After"))))));

		Assert.AreEqual ("After", MatroskaFile.Read (file).File!.Tag.Title);
	}

	[TestMethod]
	public void Read_Stream_UnknownSizeCluster_KeepsTheFollowingTitle ()
	{
		var cluster = Nesting.Concat (Nesting.EbmlId (0x1F43B675), new byte[] { 0xFF }, Element (0xEC, new byte[4]));
		var file = Document (Master (0x18538067, Nesting.Concat (cluster, TagsElement (TagElement (30, SimpleTag ("TITLE", "After"))))));

		var opened = MatroskaFile.Read (new MemoryStream (file), null, null);

		Assert.IsTrue (opened.IsSuccess, opened.Error);
		Assert.AreEqual ("After", opened.File!.Tag.Title);
	}

	[TestMethod]
	public void Read_Stream_UnknownSizeSeekHead_KeepsTheFollowingTitle ()
	{
		var seek = Nesting.Concat (Nesting.EbmlId (MatroskaIds.SeekHead), new byte[] { 0xFF });
		var file = Document (Master (0x18538067, Nesting.Concat (seek, TagsElement (TagElement (30, SimpleTag ("TITLE", "After"))))));

		var opened = MatroskaFile.Read (new MemoryStream (file), null, null);

		Assert.IsTrue (opened.IsSuccess, opened.Error);
		Assert.AreEqual ("After", opened.File!.Tag.Title);
	}

	[TestMethod]
	public void Read_Stream_KnownCluster_KeepsTheFollowingTitle ()
	{
		var cluster = Master (0x1F43B675, Element (0xEC, new byte[4]));
		var file = Document (Master (0x18538067, Nesting.Concat (cluster, TagsElement (TagElement (30, SimpleTag ("TITLE", "After"))))));

		var opened = MatroskaFile.Read (new MemoryStream (file), null, null);

		Assert.IsTrue (opened.IsSuccess, opened.Error);
		Assert.AreEqual ("After", opened.File!.Tag.Title);
	}

	[TestMethod]
	public void Read_WebM_ReadsTags ()
	{
		var file = Document (Master (0x18538067, TagsElement (TagElement (50, SimpleTag ("TITLE", "Web")))), "webm");

		var tag = MatroskaFile.Read (file).File!.Tag;
		Assert.AreEqual ("Web", tag.Title);
		Assert.AreEqual ("Web", tag.Album);
	}

	// A Tag whose TargetTypeValue is stored in four octets, 00 00 00 32 for 50: an Unsigned Integer Element is "from
	// zero to eight octets" of a big-endian number (RFC 8794 section 7.2), so leading zero octets are the same value.
	// #349's audit found this form in a file HandBrake wrote (TargetTypeValue 00000032).
	static byte[] TagWithFourOctetLevel (byte level, params byte[][] simpleTags) =>
		Master (0x7373, [Master (0x63C0, Element (0x68CA, [0, 0, 0, level])), .. simpleTags]);

	[TestMethod]
	public void Read_TargetTypeValueInFourOctets_IsTheLevelItsValueGives ()
	{
		var file = DocumentWithSegment (TagsElement (
			TagWithFourOctetLevel (50, SimpleTag ("TITLE", "Album")),
			TagWithFourOctetLevel (30, SimpleTag ("TITLE", "Track"))));

		var tag = MatroskaFile.Read (file).File!.Tag;

		Assert.AreEqual ("Track", tag.Title);
		Assert.AreEqual ("Album", tag.Album);
	}

	[TestMethod]
	public void Album_Set_OnATargetTypeValueInFourOctets_ReplacesThatTagsTitle ()
	{
		var original = DocumentWithSegment (
			TagsElement (
				TagWithFourOctetLevel (50, SimpleTag ("TITLE", "Album")),
				TagWithFourOctetLevel (30, SimpleTag ("TITLE", "Track"))),
			Cluster);
		var file = MatroskaFile.Read (original).File!;

		file.Tag.Album = "Renamed";
		var again = Reopen (file, original, out var saved);

		Assert.AreEqual ("Renamed", again.Tag.Album);
		Assert.AreEqual ("Track", again.Tag.Title);
		// The file still holds two Tags and the old album title is in neither: the edit found the album's Tag and did
		// not add a second one at the same level.
		Assert.AreEqual (2, Elements (TagsBody (saved)).Count (element => element.Id == 0x7373), "Tag elements");
		Assert.AreEqual (0, Kit.Bytes.Count (saved, "Album"u8), "the old album title");
		// And each title is still a TITLE at its own level: the album's at 50 and the track's at 30.
		Assert.IsTrue (FileTargetHas (saved, 50, "TITLE"), "TITLE at level 50");
		Assert.IsTrue (FileTargetHas (saved, 30, "TITLE"), "TITLE at level 30");
		Assert.IsFalse (FileTargetHas (saved, 50, "ALBUM"), "no ALBUM field at level 50");
	}

	[TestMethod]
	public void Read_TruncatedHeader_ReturnsFailure ()
	{
		byte[] data = [0x1A, 0x45, 0xDF, 0xA3, 0xB2];

		var result = MatroskaFile.Read (data);

		Assert.IsFalse (result.IsSuccess);
		Assert.IsNull (result.File);
	}

	[TestMethod]
	public void DetectFormat_EbmlMagicAndExtensions ()
	{
		var file = Document (Master (0x18538067, TagsElement (TagElement (30, SimpleTag ("TITLE", "A")))));

		Assert.AreEqual (MediaFormat.Matroska, MediaFile.DetectFormat (file));
		Assert.AreEqual (MediaFormat.Matroska, MediaFile.DetectFormat (new byte[] { 1, 2, 3, 4 }, "movie.mkv"));
		Assert.AreEqual (MediaFormat.Matroska, MediaFile.DetectFormat (new byte[] { 1, 2, 3, 4 }, "clip.webm"));
		Assert.AreEqual ("A", MediaFile.ReadFromData (file).Tag!.Title);
	}

	[TestMethod]
	public void Title_Set_ReplacesOnlyTheTrackTitle ()
	{
		var file = DocumentWithSegment (TagsElement (
			TagElement (50, SimpleTag ("TITLE", "Album Name")),
			TagElement (30, SimpleTag ("TITLE", "Track Name"))));
		var tag = MatroskaFile.Read (file).File!.Tag;

		tag.Title = "Renamed";

		Assert.AreEqual ("Renamed", tag.Title);
		Assert.AreEqual ("Album Name", tag.Album);
	}

	[TestMethod]
	public void Read_RejectsAFileThatIsNotMatroska ()
	{
		AssertFailure (new byte[] { 1, 2, 3, 4 }, "missing EBML header");
		AssertFailure (new byte[] { 0x1A, 0x45, 0xDF, 0xA3 }, "truncated");
		AssertFailure (Document (Master (0x18538067), "mkv"), "DocType is mkv");
		AssertFailure (Nesting.Concat (EbmlHeaderWithoutDocType (), Master (0x18538067)), "DocType is missing");
		AssertFailure (Nesting.Concat (EbmlHeader (), new byte[] { 0xEC, 0xFF }), "unknown before Segment");
		AssertFailure (EbmlHeader (), "no Segment");
	}

	[TestMethod]
	public void Read_ZeroByteBeforeInfo_StillReadsTheTitle ()
	{
		var file = Document (Master (0x18538067, Nesting.Concat (new byte[] { 0 }, TagsElement (TagElement (30, SimpleTag ("TITLE", "Kept"))))));

		Assert.AreEqual ("Kept", MatroskaFile.Read (file).File!.Tag.Title);
	}

	[TestMethod]
	public void Read_EightByteDuration_IsUsed ()
	{
		var payload = new byte[8];
		BinaryPrimitives.WriteDoubleBigEndian (payload, 1000d);
		var file = DocumentWithSegment (Master (0x1549A966, Element (0x4489, payload)));

		Assert.AreEqual (TimeSpan.FromSeconds (1), MatroskaFile.Read (file).File!.Duration);
	}

	[TestMethod]
	public void Read_AudioOnlyFile_ExposesAudioAndNotVideo ()
	{
		var audio = Master (0xAE, Nesting.Concat (
			Element (0x83, new byte[] { 2 }),
			Element (0x258688, "Pretty"u8),
			Master (0xE1, Element (0xB5, FloatData4 (44100f)))));
		IMediaFile media = MatroskaFile.Read (DocumentWithSegment (TracksElement (audio))).File!;

		Assert.AreEqual ("Pretty", media.AudioProperties!.Codec);
		Assert.AreEqual (44100, media.AudioProperties.SampleRate);
		Assert.AreEqual (1, media.AudioProperties.Channels);
		Assert.IsNull (media.VideoProperties);
		Assert.IsNull (media.ImageProperties);
		Assert.AreEqual (MediaFormat.Matroska, media.Format);
	}

	[TestMethod]
	public void Read_KnownCodecIds_UseTheFriendlyName ()
	{
		Assert.AreEqual ("MP3", CodecOf ("A_MPEG/L3"));
		Assert.AreEqual ("Opus", CodecOf ("A_OPUS"));
		Assert.AreEqual ("AC-3", CodecOf ("A_AC3"));
		Assert.AreEqual ("DTS", CodecOf ("A_DTS"));
		Assert.AreEqual ("FLAC", CodecOf ("A_FLAC"));
		Assert.AreEqual ("PCM", CodecOf ("A_PCM/INT/BIG"));
		Assert.AreEqual ("AAC", CodecOf ("A_AAC/MPEG2/LC"));
		Assert.AreEqual ("VP9", CodecOf ("V_VP9", video: true));
		Assert.AreEqual ("AV1", CodecOf ("V_AV1", video: true));
		Assert.AreEqual ("HEVC", CodecOf ("V_MPEGH/ISO/HEVC", video: true));
		Assert.AreEqual ("H.264", CodecOf ("V_MPEG4/ISO/AVC", video: true));
		Assert.AreEqual ("Theora", CodecOf ("V_THEORA", video: true));
		Assert.AreEqual ("Matroska", CodecOf (null, video: true));
	}

	[TestMethod]
	public void Read_VfwFourCc_RejectsAHeaderThatIsNotAFourCc ()
	{
		Assert.AreEqual ("V_MS/VFW/FOURCC", FourCcCodec (new byte[10]));
		var shortSize = new byte[40];
		shortSize[0] = 10;
		Assert.AreEqual ("V_MS/VFW/FOURCC", FourCcCodec (shortSize));
		var binary = new byte[40];
		binary[0] = 40;
		binary[16] = 1;
		Assert.AreEqual ("V_MS/VFW/FOURCC", FourCcCodec (binary));
		var blank = new byte[40];
		blank[0] = 40;
		"    "u8.CopyTo (blank.AsSpan (16));
		Assert.AreEqual ("V_MS/VFW/FOURCC", FourCcCodec (blank));
	}

	[TestMethod]
	public void Read_UnknownSizeInsideACluster_StopsAtTheParent ()
	{
		var cluster = Nesting.Concat (new byte[] { 0x1F, 0x43, 0xB6, 0x75, 0xFF, 0xEC, 0xFF });
		var file = Document (Master (0x18538067, Nesting.Concat (TagsElement (TagElement (30, SimpleTag ("TITLE", "Before"))), cluster)));

		Assert.AreEqual ("Before", MatroskaFile.Read (file).File!.Tag.Title);
	}

	[TestMethod]
	public void Tag_Setters_RoundTripThroughRender ()
	{
		var tag = MatroskaFile.Read (DocumentWithSegment (TagsElement (TagElement (30, SimpleTag ("TITLE", "Seed"))))).File!.Tag;
		tag.Title = "Song";
		tag.Artist = "Ada";
		tag.Performers = new[] { "Ada", "Bea" };
		tag.Album = "Album";
		tag.AlbumArtists = new[] { "Ada" };
		tag.Year = "2010";
		tag.OriginalReleaseDate = "2009";
		tag.Comment = "café";
		tag.Genres = new[] { "Jazz", "Blues" };
		tag.Track = 2;
		tag.TotalTracks = 9;
		tag.Composers = new[] { "Ada" };
		tag.Copyright = "c";
		tag.Description = "d";
		tag.Lyrics = "la";
		tag.Subtitle = "sub";
		tag.BeatsPerMinute = 120;
		tag.Conductor = "con";
		tag.Publisher = "pub";
		tag.EncodedBy = "enc";
		tag.EncoderSettings = "set";
		tag.Grouping = "grp";
		tag.Remixer = "mix";
		tag.Isrc = "ISRC";
		tag.CatalogNumber = "CAT";
		tag.Barcode = "BAR";
		tag.InitialKey = "C";
		tag.Mood = "glad";
		tag.DateTagged = "2020";
		tag.TitleSort = "song";
		tag.ArtistSort = "ada";
		tag.AlbumSort = "album";
		tag.ReplayGainTrackGain = "-1";
		tag.ReplayGainTrackPeak = "1";
		tag.ReplayGainAlbumGain = "-2";
		tag.ReplayGainAlbumPeak = "0.9";
		tag.MusicBrainzTrackId = "t";
		tag.MusicBrainzReleaseId = "r";
		tag.MusicBrainzArtistId = "a";
		tag.MusicBrainzReleaseGroupId = "g";
		tag.MusicBrainzAlbumArtistId = "aa";
		tag.MusicBrainzWorkId = "w";
		tag.MusicBrainzDiscId = "d";
		tag.Pictures = new IPicture[] { new MatroskaPicture ("image/png", PictureType.FrontCover, "not-in-the-tags", new byte[] { 9, 8, 7 }) };

		Assert.AreEqual (1, tag.Pictures.Length);
		Assert.AreEqual ("not-in-the-tags", tag.Pictures[0].Description);
		Assert.AreEqual (3, tag.Pictures[0].PictureData.Length);
		Assert.AreEqual (9, tag.Pictures[0].PictureData[0]);
		Assert.AreEqual (8, tag.Pictures[0].PictureData[1]);
		Assert.AreEqual (7, tag.Pictures[0].PictureData[2]);
		Assert.IsTrue (tag.Render ().Span.IndexOf ("not-in-the-tags"u8) < 0);

		var again = Reread (tag);

		Assert.AreEqual (0, again.Pictures.Length);
		Assert.AreEqual ("Song", again.Title);
		Assert.AreEqual ("Ada", again.Artist);
		Assert.AreEqual (2, again.Performers.Length);
		Assert.AreEqual ("Ada", again.Performers[0]);
		Assert.AreEqual ("Bea", again.Performers[1]);
		Assert.AreEqual ("Album", again.Album);
		Assert.AreEqual (1, again.AlbumArtists.Length);
		Assert.AreEqual ("Ada", again.AlbumArtists[0]);
		Assert.AreEqual ("2010", again.Year);
		Assert.AreEqual ("2009", again.OriginalReleaseDate);
		Assert.AreEqual ("café", again.Comment);
		Assert.AreEqual ("Jazz", again.Genre);
		Assert.AreEqual (2, again.Genres.Length);
		Assert.AreEqual ("Jazz", again.Genres[0]);
		Assert.AreEqual ("Blues", again.Genres[1]);
		Assert.AreEqual (2u, again.Track);
		Assert.AreEqual (9u, again.TotalTracks);
		Assert.AreEqual (1, again.Composers.Length);
		Assert.AreEqual ("Ada", again.Composers[0]);
		Assert.AreEqual ("c", again.Copyright);
		Assert.AreEqual ("d", again.Description);
		Assert.AreEqual ("la", again.Lyrics);
		Assert.AreEqual ("sub", again.Subtitle);
		Assert.AreEqual (120u, again.BeatsPerMinute);
		Assert.AreEqual ("con", again.Conductor);
		Assert.AreEqual ("pub", again.Publisher);
		Assert.AreEqual ("enc", again.EncodedBy);
		Assert.AreEqual ("set", again.EncoderSettings);
		Assert.AreEqual ("grp", again.Grouping);
		Assert.AreEqual ("mix", again.Remixer);
		Assert.AreEqual ("ISRC", again.Isrc);
		Assert.AreEqual ("CAT", again.CatalogNumber);
		Assert.AreEqual ("BAR", again.Barcode);
		Assert.AreEqual ("C", again.InitialKey);
		Assert.AreEqual ("glad", again.Mood);
		Assert.AreEqual ("2020", again.DateTagged);
		Assert.AreEqual ("song", again.TitleSort);
		Assert.AreEqual ("ada", again.ArtistSort);
		Assert.AreEqual ("album", again.AlbumSort);
		Assert.AreEqual ("-1", again.ReplayGainTrackGain);
		Assert.AreEqual ("1", again.ReplayGainTrackPeak);
		Assert.AreEqual ("-2", again.ReplayGainAlbumGain);
		Assert.AreEqual ("0.9", again.ReplayGainAlbumPeak);
		Assert.AreEqual ("t", again.MusicBrainzTrackId);
		Assert.AreEqual ("r", again.MusicBrainzReleaseId);
		Assert.AreEqual ("a", again.MusicBrainzArtistId);
		Assert.AreEqual ("g", again.MusicBrainzReleaseGroupId);
		Assert.AreEqual ("aa", again.MusicBrainzAlbumArtistId);
		Assert.AreEqual ("w", again.MusicBrainzWorkId);
		Assert.AreEqual ("d", again.MusicBrainzDiscId);

		tag.Pictures = null!;
		Assert.AreEqual (0, tag.Pictures.Length);
	}

	[TestMethod]
	public void Render_CommentAtTheFourByteSizeBoundary_RoundTrips ()
	{
		// 0x1FFFFF is the first payload length whose EBML size is four octets.
		var comment = new string ('b', 0x1F_FFFF);
		var tag = MatroskaFile.Read (DocumentWithSegment (TagsElement (TagElement (30, SimpleTag ("TITLE", "Song"))))).File!.Tag;
		tag.Comment = comment;

		var again = Reread (tag);

		Assert.AreEqual (comment, again.Comment);
		Assert.AreEqual ("Song", again.Title);
	}

	[TestMethod]
	public void Render_KeepsANonDefaultCommentBehindTheDefault ()
	{
		var only = MatroskaFile.Read (DocumentWithSegment (TagsElement (TagElement (30, SimpleTag ("COMMENT", "quiet", isDefault: false))))).File!.Tag;
		Assert.AreEqual ("quiet", Reread (only).Comment);

		var both = MatroskaFile.Read (DocumentWithSegment (TagsElement (TagElement (30,
			SimpleTag ("COMMENT", "quiet", isDefault: false),
			SimpleTag ("COMMENT", "loud"))))).File!.Tag;
		Assert.AreEqual ("loud", both.Comment);
		Assert.AreEqual ("loud", Reread (both).Comment);
	}

	[TestMethod]
	public void AlbumSort_OnAnAlbumLevelFile_RoundTripsTheFlatName ()
	{
		var tag = MatroskaFile.Read (DocumentWithSegment (TagsElement (TagElement (50, SimpleTag ("TITLE", "Album"))))).File!.Tag;
		tag.AlbumSort = "album sort";

		var again = Reread (tag);
		Assert.AreEqual ("album sort", again.AlbumSort);

		again.AlbumSort = null;
		Assert.IsNull (Reread (again).AlbumSort);
	}

	[TestMethod]
	public void Artist_Set_DoesNotReplaceTheAlbumArtist ()
	{
		var tag = MatroskaFile.Read (DocumentWithSegment (TagsElement (
			TagElement (50, SimpleTag ("ARTIST", "Album Person"))))).File!.Tag;

		Assert.AreEqual ("Album Person", tag.Artist);
		tag.Artist = "Track Person";

		Assert.AreEqual ("Track Person", tag.Artist);
		Assert.AreEqual ("Album Person", tag.AlbumArtists[0]);
		var again = Reread (tag);
		Assert.AreEqual ("Track Person", again.Artist);
		Assert.AreEqual ("Album Person", again.AlbumArtists[0]);
	}

	[TestMethod]
	public void Title_BelowACollection_DisplaysWithoutBecomingTheAlbum ()
	{
		foreach (var level in new ulong[] { 10, 20, 40, 60 }) {
			var tag = MatroskaFile.Read (DocumentWithSegment (TagsElement (TagElement (level, SimpleTag ("TITLE", "Part"))))).File!.Tag;

			Assert.AreEqual ("Part", tag.Title, $"level {level}");
			Assert.IsNull (tag.Album, $"level {level}");
		}
	}

	[TestMethod]
	public void Title_OnAPartTarget_StaysOffTheAlbumTitle ()
	{
		var tag = MatroskaFile.Read (DocumentWithSegment (TagsElement (
			TagElement (40, SimpleTag ("TITLE", "Part")),
			TagElement (50, SimpleTag ("TITLE", "Album"))))).File!.Tag;

		Assert.AreEqual ("Part", tag.Title);
		Assert.AreEqual ("Album", tag.Album);
	}

	[TestMethod]
	public void TitleAndAlbum_OnAnAlbumTarget_StayIndependent ()
	{
		var tag = MatroskaFile.Read (DocumentWithSegment (TagsElement (TagElement (50, SimpleTag ("TITLE", "Album"))))).File!.Tag;

		Assert.AreEqual ("Album", tag.Title);
		Assert.AreEqual ("Album", tag.Album);

		tag.Title = "Song";

		Assert.AreEqual ("Song", tag.Title);
		Assert.AreEqual ("Album", tag.Album);
		var again = Reread (tag);
		Assert.AreEqual ("Song", again.Title);
		Assert.AreEqual ("Album", again.Album);
	}

	[TestMethod]
	public void Title_SetEmpty_RemovesOnlyTheTrackTitle ()
	{
		var tag = MatroskaFile.Read (DocumentWithSegment (TagsElement (
			TagElement (50, SimpleTag ("TITLE", "Album")),
			TagElement (30, SimpleTag ("TITLE", "Song"))))).File!.Tag;

		tag.Title = "";

		Assert.AreEqual ("Album", tag.Title);
		Assert.AreEqual ("Album", tag.Album);
		var again = Reread (tag);
		Assert.AreEqual ("Album", again.Title);
		Assert.AreEqual ("Album", again.Album);
	}

	[TestMethod]
	public void Clear_DropsEveryTag ()
	{
		var tag = MatroskaFile.Read (DocumentWithSegment (TagsElement (TagElement (30, SimpleTag ("TITLE", "Song"))))).File!.Tag;

		tag.Clear ();

		Assert.IsNull (tag.Title);
		Assert.AreEqual (0, tag.Render ().Length);
		Assert.IsNull (Reread (tag).Title);
	}

	[TestMethod]
	public void Read_RejectsAnElementThatDoesNotFit ()
	{
		Assert.IsFalse (EbmlReader.TryRead (new byte[4], 4, 4, out _));
		Assert.IsFalse (EbmlReader.TryRead (new byte[4], 0, 8, out _));

		var four = new byte[4];
		BinaryPrimitives.WriteSingleBigEndian (four, 1.5f);
		Assert.IsTrue (EbmlReader.TryReadFloat (four, out var value));
		Assert.AreEqual (1.5, value, 0.0001);
		Assert.IsFalse (EbmlReader.TryReadFloat (new byte[2], out _));
	}

	[TestMethod]
	public void Write_Unsigned_UsesTheNarrowestPayload ()
	{
		var one = EbmlWriter.Unsigned (0x88, 1);
		Assert.AreEqual (3, one.Length);
		Assert.AreEqual (0x88, one[0]);
		Assert.AreEqual (0x81, one[1]);
		Assert.AreEqual (0x01, one[2]);

		var wide = EbmlWriter.Unsigned (0x88, 0x1_0000);
		Assert.AreEqual (5, wide.Length);
		Assert.AreEqual (0x88, wide[0]);
		Assert.AreEqual (0x83, wide[1]);
		Assert.AreEqual (0x01, wide[2]);
		Assert.AreEqual (0x00, wide[3]);
		Assert.AreEqual (0x00, wide[4]);
	}

	[TestMethod]
	public void Read_VoidBeforeTheSegment_StillReadsTheTitle ()
	{
		var file = Document (Nesting.Concat (Element (0xEC, Array.Empty<byte> ()), Master (0x18538067, TagsElement (TagElement (30, SimpleTag ("TITLE", "After"))))));

		Assert.AreEqual ("After", MatroskaFile.Read (file).File!.Tag.Title);
	}

	[TestMethod]
	public void Read_DefaultDuration_SetsTheFrameRate ()
	{
		var video = Master (0xAE, Nesting.Concat (
			Element (0x83, new byte[] { 1 }),
			Element (0x86, "V_VP8"u8),
			Element (0x23E383, new byte[] { 0x02, 0x62, 0x5A, 0x00 }),
			Master (0xE0, Nesting.Concat (Element (0xB0, new byte[] { 1 }), Element (0xBA, new byte[] { 1 })))));
		var fps = ((IMediaFile)MatroskaFile.Read (DocumentWithSegment (TracksElement (video))).File!).VideoProperties!.Value.FrameRate;

		Assert.AreEqual (25, fps, 0.1);
	}

	[TestMethod]
	public void Read_UnknownSizeInfo_LeavesTheTitle ()
	{
		var unknownInfo = Nesting.Concat (new byte[] { 0x15, 0x49, 0xA9, 0x66, 0xFF }, Element (0xEC, Array.Empty<byte> ()));
		var file = Document (Master (0x18538067, Nesting.Concat (TagsElement (TagElement (30, SimpleTag ("TITLE", "Kept"))), unknownInfo)));

		Assert.AreEqual ("Kept", MatroskaFile.Read (file).File!.Tag.Title);
	}

	[TestMethod]
	public void Read_UnknownSizeTagsStartingWithABadByte_HasNoTitle ()
	{
		var broken = Nesting.Concat (new byte[] { 0x12, 0x54, 0xC3, 0x67, 0xFF, 0x00 });
		var file = Document (Master (0x18538067, broken));

		Assert.IsNull (MatroskaFile.Read (file).File!.Tag.Title);
	}

	[TestMethod]
	public void Read_TitleOnly_LeavesTheOtherFieldsEmpty ()
	{
		var tag = MatroskaFile.Read (DocumentWithSegment (TagsElement (TagElement (30, SimpleTag ("TITLE", "Only"))))).File!.Tag;

		Assert.AreEqual ("Only", tag.Title);
		Assert.AreEqual (TagTypes.Matroska, tag.TagType);
		Assert.IsNull (tag.Year);
		Assert.IsNull (tag.Album);
		Assert.IsNull (tag.Lyrics);
		Assert.AreEqual (0, tag.Genres.Length);
		Assert.AreEqual (0, tag.Composers.Length);
		Assert.AreEqual (0, tag.AlbumArtists.Length);
		Assert.IsNull (tag.Track);
		Assert.IsNull (tag.BeatsPerMinute);
	}

	static MatroskaTag Reread (MatroskaTag tag)
	{
		var segment = EbmlWriter.Master (0x18538067, tag.Render ().Span);
		var result = MatroskaFile.Read (Nesting.Concat (EbmlHeader (), segment.Span.ToArray ()));
		Assert.IsTrue (result.IsSuccess, result.Error);
		return result.File!.Tag;
	}

	static void AssertFailure (byte[] data, string fragment)
	{
		var result = MatroskaFile.Read (data);
		Assert.IsFalse (result.IsSuccess);
		StringAssert.Contains (result.Error, fragment);
	}

	static string CodecOf (string? codecId, bool video = false)
	{
		var body = new List<byte[]> { Element (0x83, new byte[] { (byte)(video ? 1 : 2) }) };
		if (codecId is not null)
			body.Add (Element (0x86, Encoding.ASCII.GetBytes (codecId)));
		body.Add (video
			? Master (0xE0, Nesting.Concat (Element (0xB0, new byte[] { 1 }), Element (0xBA, new byte[] { 1 })))
			: Master (0xE1, Element (0xB5, FloatData4 (44100f))));
		var parsed = MatroskaFile.Read (DocumentWithSegment (TracksElement (Master (0xAE, Nesting.Concat (body.ToArray ()))))).File!;
		IMediaFile media = parsed;
		return video ? media.VideoProperties!.Value.Codec! : media.AudioProperties!.Codec!;
	}

	static string FourCcCodec (byte[] header)
	{
		var video = Master (0xAE, Nesting.Concat (
			Element (0x83, new byte[] { 1 }),
			Element (0x86, "V_MS/VFW/FOURCC"u8),
			Element (0x63A2, header),
			Master (0xE0, Nesting.Concat (Element (0xB0, new byte[] { 1 }), Element (0xBA, new byte[] { 1 })))));
		IMediaFile media = MatroskaFile.Read (DocumentWithSegment (TracksElement (video))).File!;
		return media.VideoProperties!.Value.Codec!;
	}

	static bool AllTagsHaveTargets (byte[] file)
	{
		if (!TrySegmentBody (file, out var body, out _))
			return false;
		var offset = 0;
		var saw = false;
		while (offset < body.Length && EbmlReader.TryRead (body, offset, body.Length, out var element) && !element.UnknownSize) {
			if (element.Id == MatroskaIds.Tags) {
				var tags = body.AsSpan (element.DataOffset, (int)element.DataLength);
				var tagAt = 0;
				while (tagAt < tags.Length && EbmlReader.TryRead (tags, tagAt, tags.Length, out var tag) && !tag.UnknownSize) {
					if (tag.Id == MatroskaIds.Tag) {
						saw = true;
						if (!TagBodyHasTargets (tags.Slice (tag.DataOffset, (int)tag.DataLength)))
							return false;
					}

					tagAt = tag.End;
				}
			}

			offset = element.End;
		}

		return saw;
	}

	static int TagsWithoutSimpleTag (byte[] file)
	{
		if (!TrySegmentBody (file, out var body, out _))
			return -1;
		var count = 0;
		var offset = 0;
		while (offset < body.Length && EbmlReader.TryRead (body, offset, body.Length, out var element) && !element.UnknownSize) {
			if (element.Id == MatroskaIds.Tags) {
				var tags = body.AsSpan (element.DataOffset, (int)element.DataLength);
				var tagAt = 0;
				while (tagAt < tags.Length && EbmlReader.TryRead (tags, tagAt, tags.Length, out var tag) && !tag.UnknownSize) {
					if (tag.Id == MatroskaIds.Tag && !TagBodyHas (tags.Slice (tag.DataOffset, (int)tag.DataLength), MatroskaIds.SimpleTag))
						count++;
					tagAt = tag.End;
				}
			}

			offset = element.End;
		}

		return count;
	}

	static bool TagBodyHas (ReadOnlySpan<byte> body, ulong id)
	{
		var offset = 0;
		while (offset < body.Length && EbmlReader.TryRead (body, offset, body.Length, out var child) && !child.UnknownSize) {
			if (child.Id == id)
				return true;
			offset = child.End;
		}

		return false;
	}

	static bool TagBodyHasTargets (ReadOnlySpan<byte> body)
	{
		var offset = 0;
		while (offset < body.Length && EbmlReader.TryRead (body, offset, body.Length, out var child) && !child.UnknownSize) {
			if (child.Id == MatroskaIds.Targets)
				return true;
			offset = child.End;
		}

		return false;
	}

	static bool FileTargetHas (byte[] file, ulong level, string name)
	{
		if (!TrySegmentBody (file, out var body, out _))
			return false;
		var offset = 0;
		while (offset < body.Length && EbmlReader.TryRead (body, offset, body.Length, out var element) && !element.UnknownSize) {
			if (element.Id == MatroskaIds.Tags) {
				var tags = body.AsSpan (element.DataOffset, (int)element.DataLength);
				if (TagsHave (tags, level, name))
					return true;
			}

			offset = element.End;
		}

		return false;
	}

	static bool TagsHave (ReadOnlySpan<byte> tags, ulong level, string name)
	{
		var offset = 0;
		while (offset < tags.Length && EbmlReader.TryRead (tags, offset, tags.Length, out var tag) && !tag.UnknownSize) {
			if (tag.Id == MatroskaIds.Tag) {
				var body = tags.Slice (tag.DataOffset, (int)tag.DataLength);
				ulong? target = null;
				var names = new List<string> ();
				ReadTagBody (body, ref target, names);
				if (target == level && names.Contains (name))
					return true;
			}

			offset = tag.End;
		}

		return false;
	}

	static bool TargetTypeIsExplicit (byte[] file, ulong level)
	{
		if (!TrySegmentBody (file, out var body, out _))
			return false;
		var offset = 0;
		while (offset < body.Length && EbmlReader.TryRead (body, offset, body.Length, out var element) && !element.UnknownSize) {
			if (element.Id == MatroskaIds.Tags) {
				var tags = body.AsSpan (element.DataOffset, (int)element.DataLength);
				var tagAt = 0;
				while (tagAt < tags.Length && EbmlReader.TryRead (tags, tagAt, tags.Length, out var tag) && !tag.UnknownSize) {
					if (tag.Id == MatroskaIds.Tag) {
						ulong? target = null;
						ReadTagBody (tags.Slice (tag.DataOffset, (int)tag.DataLength), ref target, new List<string> ());
						if (target == level)
							return true;
					}

					tagAt = tag.End;
				}
			}

			offset = element.End;
		}

		return false;
	}

	static void ReadTagBody (ReadOnlySpan<byte> body, ref ulong? level, List<string> names)
	{
		var offset = 0;
		while (offset < body.Length && EbmlReader.TryRead (body, offset, body.Length, out var child) && !child.UnknownSize) {
			if (child.Id == MatroskaIds.Targets)
				ReadTargetLevel (body.Slice (child.DataOffset, (int)child.DataLength), ref level);
			else if (child.Id == MatroskaIds.SimpleTag)
				names.Add (ReadTagName (body.Slice (child.DataOffset, (int)child.DataLength)));
			offset = child.End;
		}
	}

	static void ReadTargetLevel (ReadOnlySpan<byte> body, ref ulong? level)
	{
		var offset = 0;
		while (offset < body.Length && EbmlReader.TryRead (body, offset, body.Length, out var child) && !child.UnknownSize) {
			if (child.Id == MatroskaIds.TargetTypeValue && child.DataLength > 0)
				level = EbmlReader.ReadUInt (body.Slice (child.DataOffset, (int)child.DataLength));
			offset = child.End;
		}
	}

	static string ReadTagName (ReadOnlySpan<byte> body)
	{
		var offset = 0;
		while (offset < body.Length && EbmlReader.TryRead (body, offset, body.Length, out var child) && !child.UnknownSize) {
			if (child.Id == MatroskaIds.TagName)
				return EbmlReader.ReadString (body.Slice (child.DataOffset, (int)child.DataLength));
			offset = child.End;
		}

		return string.Empty;
	}

	// Forwarders for the Core tests that still call these by their old names; each is the Kit builder of the same
	// structure and goes once those callers use TestBuilders.Matroska.
	internal static byte[] Matroska (byte[] segment, string docType = "matroska") => TestBuilders.Matroska.Document (segment, docType);

	internal static byte[] Master (ulong id, params byte[][] children) => TestBuilders.Matroska.Master (id, children);

	internal static byte[] Element (ulong id, ReadOnlySpan<byte> payload) => TestBuilders.Matroska.Element (id, payload);

}
