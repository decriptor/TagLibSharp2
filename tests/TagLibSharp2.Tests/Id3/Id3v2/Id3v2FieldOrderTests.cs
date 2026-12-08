// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Asf;
using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Id3.Id3v2.Frames;
using TagLibSharp2.Xiph;

namespace TagLibSharp2.Tests.Id3.Id3v2;

/// <summary>
/// #287: Edits in ID3v2, VorbisComment and ASF keep existing fields in place, keep untouched
/// frames of different types (such as COMM and WXXX) in file order, and place new fields at the end.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Id3")]
[TestCategory ("Id3v2")]
public sealed class Id3v2FieldOrderTests
{
	static readonly string[] ExpectedInitialOrder = ["TIT2", "COMM", "WXXX", "TALB", "TXXX", "TPE1"];
	static readonly string[] ExpectedEditedOrder = ["TIT2", "COMM", "WXXX", "TALB", "TXXX", "TPE1", "TCON"];
	static readonly string[] ExpectedV23MergedOrder = ["TIT2", "IPLS", "TALB"];
	static readonly string[] ExpectedMigratedToryOrder = ["TIT2", "TORY", "TALB"];
	static readonly string[] ExpectedMigratedTdorOrder = ["TIT2", "TDOR", "TALB"];
	static readonly string[] ExpectedVorbisOrder = ["TITLE", "ARTIST", "ARTIST", "PERFORMER_ROLE", "ALBUM", "GENRE", "CUSTOM"];
	static readonly string[] ExpectedAsfOrder = ["WM/AlbumTitle", "WM/Genre", "WM/TrackNumber", "WM/PartOfSet", "WM/IsCompilation", "WM/Picture", "WM/Composer"];
	static readonly string[] ExpectedAppendedPictures = ["p0", "p1", "p2"];
	static readonly string[] ExpectedAppendedPictureFrames = ["TIT2", "APIC", "TALB", "APIC", "APIC"];
	static readonly string[] ExpectedReorderedPictures = ["p2", "p0", "p1"];

	[TestMethod]
	public void Id3v2_EditKeepsEditedAndUntouchedCommAndWxxxInPlace_NewGoesAtEnd ()
	{
		var tag = new Id3v2Tag (Id3v2Version.V24);
		tag.Title = "Original Title";
		tag.AddComment (new CommentFrame ("Note", "eng", ""));
		tag.SetUserUrl ("home", "https://example.test/");
		tag.Album = "Original Album";
		tag.SetUserText ("MOOD", "Calm");
		tag.Artist = "Original Artist";

		var first = tag.Render ().ToArray ();
		var initialIds = Id3v2WrittenEncodingTests.WrittenFrames (first).Select (f => f.Id).ToArray ();
		CollectionAssert.AreEqual (ExpectedInitialOrder, initialIds);

		var reread = Id3v2Tag.Read (first).Tag!;
		reread.Title = "Updated Title";
		reread.SetUserText ("MOOD", "Bright");
		reread.Genre = "Jazz";

		var second = reread.Render ().ToArray ();
		var editedIds = Id3v2WrittenEncodingTests.WrittenFrames (second).Select (f => f.Id).ToArray ();
		CollectionAssert.AreEqual (ExpectedEditedOrder, editedIds);
	}

	[TestMethod]
	public void Id3v2_V23MergedInvolvedPeople_KeepsPosition ()
	{
		// TIPL before TALB and TMCL after TALB merge into one IPLS at the earliest involved-people position.
		var tag = new Id3v2Tag (Id3v2Version.V23);
		tag.Title = "Song";
		var tipl = new InvolvedPeopleFrame (InvolvedPeopleFrameType.InvolvedPeople);
		tipl.Add ("producer", "Alex");
		tag.AddInvolvedPeopleFrame (tipl);
		tag.Album = "Record";
		var tmcl = new InvolvedPeopleFrame (InvolvedPeopleFrameType.MusicianCredits);
		tmcl.Add ("guitar", "Sam");
		tag.AddInvolvedPeopleFrame (tmcl);

		var first = tag.Render ().ToArray ();
		var initialIds = Id3v2WrittenEncodingTests.WrittenFrames (first).Select (f => f.Id).ToArray ();
		CollectionAssert.AreEqual (ExpectedV23MergedOrder, initialIds);

		var reread = Id3v2Tag.Read (first).Tag!;
		reread.Title = "Song 2";

		var second = reread.Render ().ToArray ();
		var ids = Id3v2WrittenEncodingTests.WrittenFrames (second).Select (f => f.Id).ToArray ();
		CollectionAssert.AreEqual (ExpectedV23MergedOrder, ids);
	}

	[TestMethod]
	public void Id3v2_PicturesSetter_PreservesNonPictureOrderAndCallerPictureOrder ()
	{
		var p0 = new PictureFrame ("image/png", PictureType.FrontCover, "p0", new BinaryData ([1, 2]));
		var p1 = new PictureFrame ("image/png", PictureType.BackCover, "p1", new BinaryData ([3, 4]));
		var p2 = new PictureFrame ("image/png", PictureType.Artist, "p2", new BinaryData ([5, 6]));

		var tag = new Id3v2Tag (Id3v2Version.V24);
		tag.Title = "Song";
		tag.AddPicture (p0);
		tag.Album = "Record";
		tag.AddPicture (p1);

		// Append via documented idiom: new picture goes at end, existing pictures keep their slots.
		tag.Pictures = [.. tag.Pictures, p2];
		var appended = Id3v2Tag.Read (tag.Render ().ToArray ()).Tag!;
		CollectionAssert.AreEqual (ExpectedAppendedPictures, appended.PictureFrames.Select (p => p.Description).ToArray ());
		CollectionAssert.AreEqual (ExpectedAppendedPictureFrames, Id3v2WrittenEncodingTests.WrittenFrames (tag.Render ().ToArray ()).Select (f => f.Id).ToArray ());

		// Reorder existing pictures: caller order wins.
		appended.Pictures = [appended.PictureFrames[2], appended.PictureFrames[0], appended.PictureFrames[1]];
		var reordered = Id3v2Tag.Read (appended.Render ().ToArray ()).Tag!;
		CollectionAssert.AreEqual (ExpectedReorderedPictures, reordered.PictureFrames.Select (p => p.Description).ToArray ());
	}

	[TestMethod]
	public void Id3v2_OriginalReleaseDateMigration_PreservesFrameSlot ()
	{
		// v2.3 holding legacy TDOR migrates to TORY in place.
		var v23Frames = new[] {
			TestBuilders.Id3v2.CreateTextFrame ("TIT2", "Song", 3),
			TestBuilders.Id3v2.CreateTextFrame ("TDOR", "1999", 3),
			TestBuilders.Id3v2.CreateTextFrame ("TALB", "Record", 3),
		};
		byte[] rawV23 = [.. TestBuilders.Id3v2.CreateHeader (3, (uint)v23Frames.Sum (f => f.Length)), .. v23Frames.SelectMany (f => f)];
		var v23 = Id3v2Tag.Read (rawV23).Tag!;
		v23.OriginalReleaseDate = "2001";
		var v23Ids = Id3v2WrittenEncodingTests.WrittenFrames (v23.Render ().ToArray ()).Select (f => f.Id).ToArray ();
		CollectionAssert.AreEqual (ExpectedMigratedToryOrder, v23Ids);

		// v2.4 holding legacy TORY migrates to TDOR in place.
		var v24Frames = new[] {
			TestBuilders.Id3v2.CreateTextFrame ("TIT2", "Song", 4),
			TestBuilders.Id3v2.CreateTextFrame ("TORY", "1999", 4),
			TestBuilders.Id3v2.CreateTextFrame ("TALB", "Record", 4),
		};
		byte[] rawV24 = [.. TestBuilders.Id3v2.CreateHeader (4, (uint)v24Frames.Sum (f => f.Length)), .. v24Frames.SelectMany (f => f)];
		var v24 = Id3v2Tag.Read (rawV24).Tag!;
		v24.OriginalReleaseDate = "2001-05-06";
		var v24Ids = Id3v2WrittenEncodingTests.WrittenFrames (v24.Render ().ToArray ()).Select (f => f.Id).ToArray ();
		CollectionAssert.AreEqual (ExpectedMigratedTdorOrder, v24Ids);
	}

	[TestMethod]
	public void VorbisComment_MultiValueEditKeepsFirstPosition_NewGoesAtEnd ()
	{
		var comment = new VorbisComment {
			Title = "Song",
			Performers = ["Alice", "Bob", "Carol"],
			PerformersRole = ["vocals", "guitar"],
			Album = "Record",
			Genre = "Rock",
		};

		var reread = VorbisComment.Read (comment.Render ().Span).Tag!;
		reread.Performers = ["Dave", "Eve"];
		reread.PerformersRole = ["drums"];
		reread.Genre = "Jazz";
		reread.SetCustomField ("CUSTOM", "val");

		var after = VorbisComment.Read (reread.Render ().Span).Tag!;
		var names = after.Fields.Select (f => f.Name.ToUpperInvariant ()).ToArray ();
		CollectionAssert.AreEqual (ExpectedVorbisOrder, names);
	}

	[TestMethod]
	public void AsfTag_EditExtendedDescriptorsAndPicturesKeepsOrder_NewGoesAtEnd ()
	{
		var tag = new AsfTag {
			Album = "Album 1",
			Genre = "Rock",
			Track = 3,
			DiscNumber = 1,
			IsCompilation = true,
			Pictures = [new AsfPicture ("image/png", PictureType.FrontCover, "a", new BinaryData ([1, 2]))],
		};

		tag.Genre = "Jazz";
		tag.Track = 7;
		tag.IsCompilation = false;
		tag.Pictures = [new AsfPicture ("image/png", PictureType.FrontCover, "b", new BinaryData ([3, 4]))];
		tag.Composer = "Bach";

		var rendered = tag.ExtendedContentDescription.Render ();
		var reparsed = AsfExtendedContentDescription.Parse (rendered.Span).Value!;
		var names = reparsed.Descriptors.Select (d => d.Name).ToArray ();
		CollectionAssert.AreEqual (ExpectedAsfOrder, names);
		Assert.AreEqual ("Jazz", reparsed.GetString ("WM/Genre"));
		Assert.AreEqual (7u, reparsed.GetDword ("WM/TrackNumber"));
	}
}
