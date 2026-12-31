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
/// <para>
/// A setter writes only the text of its part, the text in front of the first '/' of the value read or the text behind
/// it, as the APEv2 "Track" item is written (the table at <c>NumberAndTotal</c> in ApeTag.cs, whose rows "3", "3/12",
/// "/12", "3/", "/", "A/12" and "3/12/9" these follow). What each stored text reads as and what each setter leaves
/// ("same": the frame is not touched, and keeps its bytes; "gone": the frame is removed):
/// </para>
/// <code>
/// stored     | number | total | number = 7 | total = 13 | number = null | total = null | both written back
/// (no frame) | null   | null  | 7          | /13        | same          | same         | same
/// 3          | 3      | null  | 7          | 3/13       | gone          | same         | same
/// 3/12       | 3      | 12    | 7/12       | 3/13       | /12           | 3            | same
/// /12, /9    | null   | 12, 9 | 7/12, 7/9  | /13        | same          | gone         | same
/// A1/9       | null   | 9     | 7/9        | A1/13      | /9            | A1           | /9
/// 03/9       | 3      | 9     | 7/9        | 03/13      | /9            | 03           | same
/// 3/09       | 3      | 9     | 7/09       | 3/13       | /09           | 3            | same
/// A1         | null   | null  | 7          | A1/13      | gone          | same         | gone
/// " 3 / 9 "  | 3      | 9     | "7/ 9 "    | " 3 /13"   | "/ 9 "        | " 3 "        | same
/// 3/9/extra  | 3      | null  | 7/9/extra  | 3/13       | /9/extra      | 3            | 3
/// abc        | null   | null  | 7          | abc/13     | gone          | same         | gone
/// /abc       | null   | null  | 7/abc      | /13        | same          | gone         | gone
/// 3/         | 3      | null  | 7/         | 3/13       | gone          | same         | same
/// /          | null   | null  | 7/         | /13        | same          | same         | same
/// 3/9 NUL x  | 3      | 9     | 7/9        | 3/13       | /9            | 3            | same
/// 3 NUL x    | 3      | null  | 7          | 3/13       | gone          | 3            | 3
/// NUL 3/9    | 3      | 9     | 7/9        | 3/13       | /9            | 3            | same
/// NUL NUL    | null   | null  | 7          | /13        | same          | same         | same
/// </code>
/// <list type="bullet">
/// <item>Setting a part to the number it reads changes nothing ("03" stays "03"), except in a <see cref="Tag.CopyTo"/>,
/// which writes the digits. Both as in APEv2.</item>
/// <item>Null removes the text of its part, a number or not, and null for a part with no text changes nothing, as in
/// APEv2. So a part that reads as null because its text is no number ("A1", "9/extra", "abc") is removed when that
/// null is written back, as it is by any null: the last column. Before #370 a null number removed the whole frame,
/// and a null total rewrote it from the number read ("1" where there was none).</item>
/// <item>The separator is written when the total has text, and stays when the number is set and the value had one.</item>
/// <item>ID3v2's own: the value read is the first string of the frame that is not empty (ID3v2.4.0 frames §4.2: a
/// text frame holds strings a NUL separates). A change leaves one frame holding one string, as every text setter does: the
/// strings around the value read go, and so do a second frame of the ID and one that could not be read, so no reader
/// finds a number or a total that was replaced or cleared. Null for a part with no text removes those other strings
/// and frames too ("3 NUL x" with a null total is left as "3"), and changes nothing when there are none. A frame of only empty strings is read as its terminators (Id3v2TrailingTerminatorTests): it holds no
/// text. The text is written in the encoding the tag's version writes, where an APEv2 item keeps its bytes. A space is part of the text, and a part with
/// spaces around its digits reads as its number, as <see cref="uint.TryParse(string, out uint)"/> reads it.</item>
/// </list>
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

	public enum Change { Number7, Total13, NoNumber, NoTotal, WriteBack }

	const string Same = "same";
	const string? Gone = null;

	// The table in the class comment: the text each edit leaves.
	static readonly (string? Stored, string? Number7, string? Total13, string? NoNumber, string? NoTotal, string? WriteBack)[] Edits = [
		(null, "7", "/13", Same, Same, Same),
		("3", "7", "3/13", Gone, Same, Same),
		("3/12", "7/12", "3/13", "/12", "3", Same),
		("/12", "7/12", "/13", Same, Gone, Same),
		("/9", "7/9", "/13", Same, Gone, Same),
		("A1/9", "7/9", "A1/13", "/9", "A1", "/9"),
		("03/9", "7/9", "03/13", "/9", "03", Same),
		("3/09", "7/09", "3/13", "/09", "3", Same),
		("A1", "7", "A1/13", Gone, Same, Gone),
		(" 3 / 9 ", "7/ 9 ", " 3 /13", "/ 9 ", " 3 ", Same),
		("3/9/extra", "7/9/extra", "3/13", "/9/extra", "3", "3"),
		("abc", "7", "abc/13", Gone, Same, Gone),
		("/abc", "7/abc", "/13", Same, Gone, Gone),
		("3/", "7/", "3/13", Gone, Same, Same),
		("/", "7/", "/13", Same, Same, Same),
		("3/9\0x", "7/9", "3/13", "/9", "3", Same),
		("3\0x", "7", "3/13", Gone, "3", "3"),
		("\03/9", "7/9", "3/13", "/9", "3", Same),
		("\0\0", "7", "/13", Same, Same, Same),
	];

	// What each text of the table reads as: the number, then the total.
	static readonly Dictionary<string, (uint? Number, uint? Total)> Reads = new (StringComparer.Ordinal) {
		["3"] = (3, null),
		["7"] = (7, null),
		["/13"] = (null, 13),
		["3/13"] = (3, 13),
		["3/12"] = (3, 12),
		["7/12"] = (7, 12),
		["/12"] = (null, 12),
		["/9"] = (null, 9),
		["7/9"] = (7, 9),
		["A1/9"] = (null, 9),
		["A1/13"] = (null, 13),
		["A1"] = (null, null),
		["A1/12"] = (null, 12),
		["03/9"] = (3, 9),
		["03/13"] = (3, 13),
		["03"] = (3, null),
		["03/12"] = (3, 12),
		["3/09"] = (3, 9),
		["7/09"] = (7, 9),
		["/09"] = (null, 9),
		[" 3 / 9 "] = (3, 9),
		["7/ 9 "] = (7, 9),
		[" 3 /13"] = (3, 13),
		["/ 9 "] = (null, 9),
		[" 3 "] = (3, null),
		["3/9/extra"] = (3, null),
		["7/9/extra"] = (7, null),
		["/9/extra"] = (null, null),
		["abc"] = (null, null),
		["abc/13"] = (null, 13),
		["/abc"] = (null, null),
		["7/abc"] = (7, null),
		["3/"] = (3, null),
		["7/"] = (7, null),
		["/"] = (null, null),
		["3/9\0x"] = (3, 9),
		["7/9\0x"] = (7, 9),
		["3/13\0x"] = (3, 13),
		["/9\0x"] = (null, 9),
		["3\0x"] = (3, null),
		["7\0x"] = (7, null),
		["\03/9"] = (3, 9),
		["\07/9"] = (7, 9),
		["\03/13"] = (3, 13),
		["\0/9"] = (null, 9),
		["\03"] = (3, null),
		["\0\0"] = (null, null),
		["/12\07/15"] = (null, 12),
		["3\07/15"] = (3, null),
		["3/9"] = (3, 9),
		["5/9"] = (5, 9),
		["5/12"] = (5, 12),
	};

	public static IEnumerable<object?[]> EditRows =>
		from part in Parts
		from version in Versions
		from edit in Edits
		from change in Enum.GetValues<Change> ()
		select new object?[] {
			part, version, edit.Stored, change, change switch {
				Change.Number7 => edit.Number7,
				Change.Total13 => edit.Total13,
				Change.NoNumber => edit.NoNumber,
				Change.NoTotal => edit.NoTotal,
				_ => edit.WriteBack,
			},
		};

	// The stored frame is ISO-8859-1, which an ID3v2.4 tag does not write: a frame that is not touched keeps it.
	static void AssertFrame (Part part, byte version, string? stored, string? text, Id3v2Tag tag)
	{
		var expected = text == Same ? stored : text;
		var (number, total) = expected is null ? (null, null) : Reads[expected];
		Assert.AreEqual (number, part.Number (tag), "number, on the object");
		Assert.AreEqual (total, part.Total (tag), "total, on the object");
		var rendered = tag.Render ().ToArray ();
		Assert.AreEqual (expected is null ? 0 : 1, Bytes.Count (rendered, System.Text.Encoding.ASCII.GetBytes (part.Frame)), "frames of this ID");
		// A frame of empty strings is not rendered with the bytes it was read with, whether or not anything is set
		// (Id3v2TrailingTerminatorTests), so there the frame is only counted.
		if (expected is not null && expected != "\0\0") {
			var frame = text == Same ? Build.CreateTextFrame (part.Frame, expected, version) : Frame (part.Frame, expected, version);
			Assert.AreEqual (1, Bytes.Count (rendered, frame), "the frame, whole");
		}

		var reread = Id3v2Tag.Read (rendered).Tag!;
		Assert.AreEqual (number, part.Number (reread), "number, read back");
		Assert.AreEqual (total, part.Total (reread), "total, read back");
		Assert.AreEqual ("Song", reread.Title);
	}

	[TestMethod]
	[DynamicData (nameof (EditRows))]
	public void Set_WritesTheFrameStated_AndItReadsBack (Part part, byte version, string? stored, Change change, string? text)
	{
		var tag = TagOf (part, stored, version);

		if (change == Change.Number7)
			part.SetNumber (tag, 7);
		else if (change == Change.Total13)
			part.SetTotal (tag, 13);
		else if (change == Change.NoNumber)
			part.SetNumber (tag, null);
		else if (change == Change.NoTotal)
			part.SetTotal (tag, null);
		else {
			var (number, total) = (part.Number (tag), part.Total (tag));
			part.SetNumber (tag, number);
			part.SetTotal (tag, total);
		}

		AssertFrame (part, version, stored, text, tag);
	}

	static readonly (string Name, Func<Tag> New)[] Kinds = [
		("vorbis", () => new VorbisComment ()),
		("ape", () => new ApeTag ()),
		("id3v2", () => new Id3v2Tag (Id3v2Version.V24)),
	];

	public static IEnumerable<object?[]> CopyRows =>
		from part in Parts
		from version in Versions
		from kind in Kinds
		from held in new (string? Text, string After)[] { (null, "/12"), ("3/9", "3/12"), ("A1/9", "A1/12"), ("03/9", "03/12") }
		select new object?[] { part, version, kind.Name, held.Text, held.After };

	// CopyTo copies the values that are not null (Tag.CopyTo), so a total alone replaces the total and leaves the text
	// in front of the slash as the ID3v2 tag holds it, a number or not, which is none in a tag without the frame. The
	// copy back gives the other tag no number.
	[TestMethod]
	[DynamicData (nameof (CopyRows))]
	public void CopyTo_ATotalAlone_IntoId3v2AndBack_BringsNoNumber (Part part, byte version, string kind, string? held, string after)
	{
		var create = Kinds.First (k => k.Name == kind).New;
		var source = create ();
		part.SetTotal (source, 12);
		Assert.IsNull (part.Number (source), "the source holds a number");
		var target = TagOf (part, held, version);

		source.CopyTo (target);

		AssertFrame (part, version, held, after, target);

		if (held is not null)
			return;
		var back = create ();
		target.CopyTo (back);
		Assert.IsNull (part.Number (back), "number, copied back");
		Assert.AreEqual (12u, part.Total (back), "total, copied back");
	}

	public static IEnumerable<object[]> CopyFromId3v2Rows =>
		from part in Parts
		from version in Versions
		from row in new (string Source, string Target, string After)[] { ("A1/9", "/12", "/9"), ("A1/9", "5/12", "5/9"), ("03/9", "03/9", "3/9") }
		select new object[] { part, version, row.Source, row.Target, row.After };

	// The other way: a source whose number is no number reads none, so CopyTo copies its total alone and the target
	// keeps its own number, or stays a total alone. A copy writes a number as its digits, where setting the number read
	// leaves "03".
	[TestMethod]
	[DynamicData (nameof (CopyFromId3v2Rows))]
	public void CopyTo_FromId3v2_CopiesThePartsTheSourceReads (Part part, byte version, string source, string held, string after)
	{
		var target = TagOf (part, held, version);

		TagOf (part, source, version).CopyTo (target);

		AssertFrame (part, version, held, after, target);
	}

	// Two frames of one ID are outside the frames documents ("There may only be one text information frame of its kind
	// in an tag", ID3v2.4.0 frames §4.2). The first is the one read. A set or a clear leaves one frame, so a reader
	// that takes the second finds no number that was cleared: null on the first frame's empty number removes the
	// second frame's 7 and keeps the first frame's total.
	[TestMethod]
	[DynamicData (nameof (Mp4Rows))]
	public void TwoFramesOfTheId_ASetOrAClearLeavesOne (Part part, byte version)
	{
		Id3v2Tag Two () => Id3v2Tag.Read (Build.CreateTag (version,
			Build.CreateTextFrame ("TIT2", "Song", version),
			Build.CreateTextFrame (part.Frame, "/12", version),
			Build.CreateTextFrame (part.Frame, "7/15", version))).Tag!;

		var cleared = Two ();
		Assert.IsNull (part.Number (cleared), "the first frame is the one read");
		part.SetNumber (cleared, null);
		AssertFrame (part, version, "/12", "/12", cleared);

		var set = Two ();
		part.SetTotal (set, 13);
		AssertFrame (part, version, "/12", "/13", set);

		var noTotal = Two ();
		part.SetTotal (noTotal, null);
		AssertFrame (part, version, "/12", Gone, noTotal);
	}

	// One frame holding two strings, the first a total alone and the second with a number: null on the first string's
	// empty number leaves the first string alone in the frame, so the second string's 7 is not left for a reader of
	// every string.
	[TestMethod]
	[DynamicData (nameof (Mp4Rows))]
	public void SecondStringOfTheFrame_ANullOnAnEmptyPartRemovesIt (Part part, byte version)
	{
		var number = TagOf (part, "/12\07/15", version);
		part.SetNumber (number, null);
		AssertFrame (part, version, "/12\07/15", "/12", number);

		var total = TagOf (part, "3\07/15", version);
		part.SetTotal (total, null);
		AssertFrame (part, version, "3\07/15", "3", total);
	}

	// A CopyTo replaces what the target holds: the strings behind the target's first value go, as they do for a set.
	[TestMethod]
	[DynamicData (nameof (Mp4Rows))]
	public void CopyTo_OverATargetOfSeveralStrings_LeavesOneValue (Part part, byte version)
	{
		var target = TagOf (part, "03/09\07/12", version);

		TagOf (part, "3/9", version).CopyTo (target);

		AssertFrame (part, version, "03/09\07/12", "3/9", target);
	}

	// A UTF-16 frame of three empty strings, each a byte-order mark and a terminator, holds no text: a total set on it
	// is the frame's only string, with no empty string in front of it for a reader that stops at the first terminator.
	[TestMethod]
	[DynamicData (nameof (Mp4Rows))]
	public void Utf16FrameOfEmptyStrings_ATotalSet_IsTheOnlyString (Part part, byte version)
	{
		byte[] body = [0x01, 0xFF, 0xFE, 0x00, 0x00, 0xFF, 0xFE, 0x00, 0x00, 0xFF, 0xFE];
		var tag = Id3v2Tag.Read (Build.CreateTag (version,
			Build.CreateTextFrame ("TIT2", "Song", version), Build.CreateFrame (part.Frame, body, version))).Tag!;
		Assert.IsNull (part.Number (tag));
		Assert.IsNull (part.Total (tag));

		part.SetTotal (tag, 13);

		AssertFrame (part, version, null, "/13", tag);
	}

	public static IEnumerable<object[]> Mp4Rows =>
		from part in Parts
		from version in Versions
		select new object[] { part, version };

	// An MP4 tag's trkn and disk atoms hold a number beside the total, and a total alone is stored as 0 of the total,
	// which Mp4Tag reads as no number (#384). So a total alone copies as a total alone, in both directions.
	[TestMethod]
	[DynamicData (nameof (Mp4Rows))]
	public void CopyTo_AnMp4Total_IntoId3v2AndBack_IsATotalAlone (Part part, byte version)
	{
		var source = new Mp4Tag ();
		part.SetTotal (source, 12);
		Assert.IsNull (part.Number (source), "the number an MP4 tag reads beside a total alone");
		var target = TagOf (part, null, version);

		source.CopyTo (target);

		Assert.AreEqual (1, Bytes.Count (target.Render ().ToArray (), Frame (part.Frame, "/12", version)), "the frame, whole");

		var back = new Mp4Tag ();
		TagOf (part, "/12", version).CopyTo (back);
		Assert.IsNull (part.Number (back), "number, from a total alone in ID3v2");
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
