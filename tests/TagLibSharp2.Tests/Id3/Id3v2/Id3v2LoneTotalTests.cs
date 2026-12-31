// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Ape;
using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Mp4;
using TagLibSharp2.Mpeg;
using TagLibSharp2.Tests.Aac;
using TagLibSharp2.Tests.Kit;
using TagLibSharp2.Xiph;

using Build = TagLibSharp2.Tests.TestBuilders.Id3v2;

namespace TagLibSharp2.Tests.Id3.Id3v2;

/// <summary>
/// A total with no number in TRCK and TPOS (issue #370). The frames documents give the total only as an extension of
/// the number ("a numeric string containing the order number of the audio-file on its original recording. This MAY be
/// extended with a '/' character and a numeric string containing the total number of tracks", https://id3.org/id3v2.4.0-frames
/// §4.2.1, and the same words in https://id3.org/id3v2.3.0 §4.2.1), so they define no form for a total alone. The rule
/// here is the one the APEv2 "Track" item has (#301): the total alone is "/12", which reads as no number and a total of
/// 12, and no number is written that nobody set.
/// </summary>
/// <remarks>
/// What other readers show for an MP3 whose TRCK is "/12" and TPOS is "/2", the same for an ID3v2.3 and an ID3v2.4 tag
/// (files built with the Kit: <c>Build.CreateTagWithFrames</c> and <c>AacTestBuilder.Mp3Frames (100)</c>):
/// <code>
/// ffprobe 9.1      TAG:track=/12                TAG:disc=/2
/// exiftool 13.71   Track : /12                  PartOfSet : /2
/// mediainfo 26.12  Track name/Total : 12        Part/Total : 2     (no Track name/Position, no Part/Position)
/// </code>
/// None of them shows a number: ffprobe and exiftool show the text, and mediainfo shows the total alone.
/// </remarks>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Id3")]
[TestCategory ("Id3v2")]
public class Id3v2LoneTotalTests
{
	/// <summary>The number and total of a frame, and the frame's ID in ID3v2.3 and v2.4 and in ID3v2.2.</summary>
	public sealed record Part (string Frame, string V22Frame, Func<Tag, uint?> Number, Func<Tag, uint?> Total, Action<Tag, uint?> SetNumber, Action<Tag, uint?> SetTotal)
	{
		public override string ToString () => Frame;
	}

	static readonly Part[] Parts = [
		new ("TRCK", "TRK", t => t.Track, t => t.TotalTracks, (t, v) => t.Track = v, (t, v) => t.TotalTracks = v),
		new ("TPOS", "TPA", t => t.DiscNumber, t => t.TotalDiscs, (t, v) => t.DiscNumber = v, (t, v) => t.TotalDiscs = v),
	];

	static readonly byte[] Versions = [3, 4];

	// The frame as a tag of the version is written: ISO-8859-1 in ID3v2.3, UTF-8 in ID3v2.4 (Id3v2WrittenEncodingTests).
	static byte[] Frame (string id, string text, byte version) =>
		Build.CreateTextFrame (id, text, version, version == 4 ? TextEncodingType.Utf8 : TextEncodingType.Latin1);

	static Id3v2Tag TagOf (Part part, string? text, byte version)
	{
		var title = Build.CreateTextFrame ("TIT2", "Song", version);
		var data = text is null ? Build.CreateTag (version, title) : Build.CreateTag (version, title, Build.CreateTextFrame (part.Frame, text, version));
		var read = Id3v2Tag.Read (data);
		Assert.IsTrue (read.IsSuccess, read.Error);
		return read.Tag!;
	}

	// What a stored text reads as. Only the rows marked "was" read otherwise before #370.
	static readonly (string Text, uint? Number, uint? Total)[] Stored = [
		("3", 3, null),
		("3/12", 3, 12),
		("/12", null, 12), // was: no total
		("0/12", 0, 12),
		("/", null, null),
		("12/", 12, null),
		(" /12", null, 12),
		("/0", null, 0), // was: no total; "3/0" reads a total of 0 too
		("/abc", null, null),
	];

	public static IEnumerable<object?[]> ReadRows =>
		from part in Parts
		from version in new byte[] { 2, 3, 4 }
		from stored in Stored
		select new object?[] { part, version, stored.Text, stored.Number, stored.Total };

	[TestMethod]
	[DynamicData (nameof (ReadRows))]
	public void Read_NumberAndTotal_AreEachReadFromTheirSideOfTheSlash (Part part, byte version, string text, uint? number, uint? total)
	{
		var data = version == 2 ? Build.CreateTagWithTextFrameV22 (part.V22Frame, text) : Build.CreateTagWithTextFrame (part.Frame, text, version);

		var read = Id3v2Tag.Read (data);

		Assert.IsTrue (read.IsSuccess, read.Error);
		Assert.AreEqual (number, part.Number (read.Tag!), "number");
		Assert.AreEqual (total, part.Total (read.Tag!), "total");
	}

	public enum Change { Number7, Total13, NoNumber, NoTotal }

	// The text each edit leaves (null: no frame) and what it reads as.
	static readonly (string? Stored, Change Change, string? Text, uint? Number, uint? Total)[] Edits = [
		(null, Change.Number7, "7", 7, null),
		(null, Change.Total13, "/13", null, 13),
		(null, Change.NoNumber, null, null, null),
		(null, Change.NoTotal, null, null, null),
		("3", Change.Number7, "7", 7, null),
		("3", Change.Total13, "3/13", 3, 13),
		("3", Change.NoNumber, null, null, null),
		("3", Change.NoTotal, "3", 3, null),
		("3/12", Change.Number7, "7/12", 7, 12),
		("3/12", Change.Total13, "3/13", 3, 13),
		("3/12", Change.NoNumber, "/12", null, 12),
		("3/12", Change.NoTotal, "3", 3, null),
		("/12", Change.Number7, "7/12", 7, 12),
		("/12", Change.Total13, "/13", null, 13),
		("/12", Change.NoNumber, "/12", null, 12),
		("/12", Change.NoTotal, null, null, null),
	];

	public static IEnumerable<object?[]> EditRows =>
		from part in Parts
		from version in Versions
		from edit in Edits
		select new object?[] { part, version, edit.Stored, edit.Change, edit.Text, edit.Number, edit.Total };

	[TestMethod]
	[DynamicData (nameof (EditRows))]
	public void Set_WritesTheFrameStated_AndItReadsBack (Part part, byte version, string? stored, Change change, string? text, uint? number, uint? total)
	{
		var tag = TagOf (part, stored, version);

		if (change == Change.Number7)
			part.SetNumber (tag, 7);
		else if (change == Change.Total13)
			part.SetTotal (tag, 13);
		else if (change == Change.NoNumber)
			part.SetNumber (tag, null);
		else
			part.SetTotal (tag, null);

		Assert.AreEqual (number, part.Number (tag), "number, on the object");
		Assert.AreEqual (total, part.Total (tag), "total, on the object");
		var rendered = tag.Render ().ToArray ();
		Assert.AreEqual (text is null ? 0 : 1, Bytes.Count (rendered, System.Text.Encoding.ASCII.GetBytes (part.Frame)), "frames of this ID");
		if (text is not null)
			Assert.AreEqual (1, Bytes.Count (rendered, Frame (part.Frame, text, version)), "the frame, whole");
		var reread = Id3v2Tag.Read (rendered).Tag!;
		Assert.AreEqual (number, part.Number (reread), "number, read back");
		Assert.AreEqual (total, part.Total (reread), "total, read back");
		Assert.AreEqual ("Song", reread.Title);
	}

	static readonly (string Name, Func<Tag> New)[] Kinds = [
		("vorbis", () => new VorbisComment ()),
		("ape", () => new ApeTag ()),
	];

	public static IEnumerable<object?[]> CopyRows =>
		from part in Parts
		from version in Versions
		from kind in Kinds
		from held in new string?[] { null, "3/9" }
		select new object?[] { part, version, kind.Name, held };

	// CopyTo copies the values that are not null (Tag.CopyTo), so a total alone replaces the total and leaves the number
	// the ID3v2 tag holds, which is none in a tag without the frame. The copy back gives the other tag no number.
	[TestMethod]
	[DynamicData (nameof (CopyRows))]
	public void CopyTo_ATotalAlone_IntoId3v2AndBack_BringsNoNumber (Part part, byte version, string kind, string? held)
	{
		var create = Kinds.First (k => k.Name == kind).New;
		var source = create ();
		part.SetTotal (source, 12);
		Assert.IsNull (part.Number (source), "the source holds a number");
		var target = TagOf (part, held, version);

		source.CopyTo (target);

		var text = held is null ? "/12" : "3/12";
		Assert.AreEqual (1, Bytes.Count (target.Render ().ToArray (), Frame (part.Frame, text, version)), "the frame, whole");
		Assert.AreEqual (held is null ? null : 3u, part.Number (target), "number");
		Assert.AreEqual (12u, part.Total (target), "total");

		if (held is not null)
			return;
		var back = create ();
		target.CopyTo (back);
		Assert.IsNull (part.Number (back), "number, copied back");
		Assert.AreEqual (12u, part.Total (back), "total, copied back");
	}

	public static IEnumerable<object[]> Mp4Rows =>
		from part in Parts
		from version in Versions
		select new object[] { part, version };

	// An MP4 tag has no total alone: its trkn and disk atoms hold a number beside the total, and Mp4Tag reads the 0
	// there as a number, which CopyTo copies like any other. The ID3v2 tag holds the 0 the source reports and invents
	// no 1. A total alone in ID3v2 gives the MP4 tag its total, and the number an MP4 tag reads beside one.
	[TestMethod]
	[DynamicData (nameof (Mp4Rows))]
	public void CopyTo_AnMp4Total_IntoId3v2AndBack_BringsTheNumberMp4Reads (Part part, byte version)
	{
		var source = new Mp4Tag ();
		part.SetTotal (source, 12);
		Assert.AreEqual (0u, part.Number (source), "the number an MP4 tag reads beside a total alone");
		var target = TagOf (part, null, version);

		source.CopyTo (target);

		Assert.AreEqual (1, Bytes.Count (target.Render ().ToArray (), Frame (part.Frame, "0/12", version)), "the frame, whole");

		var back = new Mp4Tag ();
		TagOf (part, "/12", version).CopyTo (back);
		Assert.AreEqual (0u, part.Number (back), "number, from a total alone in ID3v2");
		Assert.AreEqual (12u, part.Total (back), "total, from a total alone in ID3v2");
	}

	// An APEv2 item whose number is no number ("A1/12") reads as a total alone, and copies as one.
	[TestMethod]
	[DataRow ("Track", 0)]
	[DataRow ("Disc", 1)]
	public void CopyTo_AnApeItemWithNoNumberBeforeItsTotal_WritesTheTotalAlone (string key, int part)
	{
		var source = new ApeTag ();
		source.SetValue (key, "A1/12");
		var target = new Id3v2Tag (Id3v2Version.V24);

		source.CopyTo (target);

		Assert.AreEqual ("/12", target.GetTextFrame (Parts[part].Frame));
	}

	// The MP3 view is ID3v2 over ID3v1 (Mp3File.Tag): a write goes to both tags and a read takes the first tag that
	// has a value. ID3v1 has no total, so the total is in the ID3v2 tag alone, which gets no number: the ID3v1 tag keeps
	// its 3, and the view reads 3 of 9. A reader of the ID3v2 tag alone sees a total and no number.
	[TestMethod]
	[DataRow ((byte)3)]
	[DataRow ((byte)4)]
	public void View_TotalSetOverAnId3v1Track_LeavesTheNumberToId3v1 (byte version)
	{
		byte[] data = [
			.. Build.CreateTag (version, Build.CreateTextFrame ("TIT2", "Song", version)),
			.. AacTestBuilder.Mp3Frames (100),
			.. TestBuilders.Id3v1.CreateTagV11 (title: "Song", track: 3),
		];
		var file = Mp3File.Read (data).File!;

		file.Tag!.TotalTracks = 9;

		var saved = file.Render (data).ToArray ();
		Assert.AreEqual (1, Bytes.Count (saved, Frame ("TRCK", "/9", version)), "the frame, whole");
		Assert.AreEqual (1, Bytes.Count (saved, "TRCK"u8), "frames of this ID");
		Assert.AreEqual (Convert.ToHexString (data[^128..]), Convert.ToHexString (saved[^128..]), "the ID3v1 tag");
		var reread = Mp3File.Read (saved).File!;
		Assert.IsNull (reread.Id3v2Tag!.Track);
		Assert.AreEqual (9u, reread.Id3v2Tag.TotalTracks);
		Assert.AreEqual (3u, reread.Id3v1Tag!.Track);
		Assert.AreEqual (3u, reread.Tag!.Track);
		Assert.AreEqual (9u, reread.Tag.TotalTracks);
	}
}
