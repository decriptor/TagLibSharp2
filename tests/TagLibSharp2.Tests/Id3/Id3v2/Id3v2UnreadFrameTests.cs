// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2;

namespace TagLibSharp2.Tests.Id3.Id3v2;

/// <summary>
/// A frame this library does not read is written back on save (#207): byte for byte, flags included, when the tag is
/// written in the version it was read in; under its ID3v2.3 ID when a v2.2 tag is saved as v2.3 (the bodies are the
/// same, id3v2-00 §4 and id3v2.3.0 §4). Clear removes them.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Id3v2")]
public class Id3v2UnreadFrameTests
{
	static byte[] Frame (string id, byte[] body, int version, byte status = 0, byte format = 0)
	{
		var size = version == 4
			? new[] { (byte)((body.Length >> 21) & 0x7F), (byte)((body.Length >> 14) & 0x7F), (byte)((body.Length >> 7) & 0x7F), (byte)(body.Length & 0x7F) }
			: new[] { (byte)(body.Length >> 24), (byte)(body.Length >> 16), (byte)(body.Length >> 8), (byte)body.Length };
		return [.. System.Text.Encoding.ASCII.GetBytes (id), .. size, status, format, .. body];
	}

	static byte[] FrameV22 (string id, byte[] body) =>
		[.. System.Text.Encoding.ASCII.GetBytes (id), (byte)(body.Length >> 16), (byte)(body.Length >> 8), (byte)body.Length, .. body];

	static byte[] Tag (int version, params byte[][] frames)
	{
		var body = frames.SelectMany (f => f).ToArray ();
		return [(byte)'I', (byte)'D', (byte)'3', (byte)version, 0, 0, (byte)((body.Length >> 21) & 0x7F), (byte)((body.Length >> 14) & 0x7F), (byte)((body.Length >> 7) & 0x7F), (byte)(body.Length & 0x7F), .. body];
	}

	static byte[] Title (int version) => Frame ("TIT2", [0, (byte)'T'], version);

	// The frames the review found dropped from built/v23many.mp3, with bodies of their own shape.
	static readonly (string Id, byte[] Body)[] Unread = [
		("PCNT", [0, 0, 0, 9]),
		("MCDI", [1, 2, 3, 4]),
		("RVAD", [3, 16, 0, 1]),
		("ETCO", [2, 3, 0, 0, 0, 1]),
		("USER", [0, (byte)'e', (byte)'n', (byte)'g', (byte)'T', (byte)'o', (byte)'U']),
		("COMR", [0, 0]),
		("XABC", [7, 8, 9]),
	];

	// The ID3v2 frames of a rendered tag, each as its whole stored bytes, keyed by ID.
	static Dictionary<string, byte[]> Frames (ReadOnlySpan<byte> tag)
	{
		var version = tag[3];
		var size = (tag[6] << 21) | (tag[7] << 14) | (tag[8] << 7) | tag[9];
		var frames = new Dictionary<string, byte[]> ();
		var at = 10;
		while (at + 10 <= 10 + size && tag[at] != 0) {
			var length = version == 4
				? (tag[at + 4] << 21) | (tag[at + 5] << 14) | (tag[at + 6] << 7) | tag[at + 7]
				: (tag[at + 4] << 24) | (tag[at + 5] << 16) | (tag[at + 6] << 8) | tag[at + 7];
			frames[System.Text.Encoding.ASCII.GetString (tag.Slice (at, 4))] = tag.Slice (at, 10 + length).ToArray ();
			at += 10 + length;
		}

		return frames;
	}

	[TestMethod]
	[DataRow (3)]
	[DataRow (4)]
	public void NoEditSave_KeepsEveryUnreadFrameByteForByte (int version)
	{
		var frames = Unread.Select (f => Frame (f.Id, f.Body, version)).ToList ();
		// A frame with flags keeps them and the bytes they add: a v2.4 data length indicator (id3v2.4.0-structure
		// §4.1.2), a v2.3 compressed frame's decompressed size and its file alter preservation flag (id3v2.3.0 §3.3.1).
		frames.Add (version == 4
			? Frame ("XFLG", [0, 0, 0, 2, 5, 6], 4, format: 0x01)
			: Frame ("XFLG", [0, 0, 0, 3, 1, 2, 3], 3, status: 0x40, format: 0x80));
		var tag = Id3v2Tag.Read (Tag (version, [Title (version), .. frames])).Tag!;

		var saved = Frames (tag.Render ().Span);

		foreach (var frame in frames)
			CollectionAssert.AreEqual (frame, saved[System.Text.Encoding.ASCII.GetString (frame, 0, 4)]);
	}

	[TestMethod]
	public void V22Tag_IsSavedWithItsUnreadFramesUnderTheirV23Ids ()
	{
		var tag = Id3v2Tag.Read (Tag (2,
			FrameV22 ("TT2", [0, (byte)'T']),
			FrameV22 ("CNT", [0, 0, 0, 9]),
			FrameV22 ("MCI", [1, 2, 3]),
			FrameV22 ("ETC", [2, 3, 0, 0, 0, 1]),
			FrameV22 ("LNK", [(byte)'T', (byte)'T', (byte)'2', (byte)'u', 0]))).Tag!;

		var saved = Frames (tag.Render ().Span);

		CollectionAssert.AreEqual (Frame ("PCNT", [0, 0, 0, 9], 3), saved["PCNT"]);
		CollectionAssert.AreEqual (Frame ("MCDI", [1, 2, 3], 3), saved["MCDI"]);
		CollectionAssert.AreEqual (Frame ("ETCO", [2, 3, 0, 0, 0, 1], 3), saved["ETCO"]);
		// A v2.2 LNK names a 3-character frame where a v2.3 LINK names a 4-character one: not the same body.
		Assert.IsFalse (saved.ContainsKey ("LINK"));
	}

	// Frames of IDs this library reads, each one its branch rejects: the frames of id3/bad23.mp3 in review 3.
	static readonly (string Id, byte[] Body)[] Rejected = [
		("APIC", [0]),
		("COMM", [0, (byte)'e', (byte)'n']),
		("USLT", [0, (byte)'e']),
		("SYLT", [0]),
		("GEOB", [0]),
		("POPM", [(byte)'a', (byte)'@', (byte)'b']),
		("UFID", [(byte)'h', (byte)'t', (byte)'t', (byte)'p']),
		("PRIV", [(byte)'o', (byte)'w', (byte)'n']),
		("CHAP", [(byte)'c', (byte)'h']),
		("CTOC", [(byte)'t', (byte)'o']),
		("TXXX", [0]),
		("WXXX", [0]),
		("TALB", [9, (byte)'A']),
		("TIPL", [9]),
		// Size 0: illegal (id3v2.3.0 §3.3), and kept as stored too.
		("TPE1", []),
	];

	// Every frame ID of a rendered tag, in order, one entry per frame.
	static List<string> Ids (ReadOnlySpan<byte> tag)
	{
		var version = tag[3];
		var size = (tag[6] << 21) | (tag[7] << 14) | (tag[8] << 7) | tag[9];
		var ids = new List<string> ();
		var at = 10;
		while (at + 10 <= 10 + size && tag[at] != 0) {
			var length = version == 4
				? (tag[at + 4] << 21) | (tag[at + 5] << 14) | (tag[at + 6] << 7) | tag[at + 7]
				: (tag[at + 4] << 24) | (tag[at + 5] << 16) | (tag[at + 6] << 8) | tag[at + 7];
			ids.Add (System.Text.Encoding.ASCII.GetString (tag.Slice (at, 4)));
			at += 10 + length;
		}

		return ids;
	}

	// What a set of TPE1 and every removal leaves: TXXX and WXXX have no call that removes every frame of the ID.
	static readonly string[] Kept = ["TIT2", "TPE1", "TXXX", "WXXX"];

	static Id3v2Tag WithRejected (int version) =>
		Id3v2Tag.Read (Tag (version, [Title (version), .. Rejected.Select (f => Frame (f.Id, f.Body, version))])).Tag!;

	// A frame a branch reads and rejects is written back as stored, as a frame no branch reads is, on a save with no
	// edit and on one that edits another field (review 3, N3).
	[TestMethod]
	[DataRow (3, false)]
	[DataRow (4, false)]
	[DataRow (3, true)]
	[DataRow (4, true)]
	public void Save_KeepsEveryRejectedFrameByteForByte (int version, bool editTitle)
	{
		var tag = WithRejected (version);
		Assert.IsNull (tag.Artist, "the empty TPE1 is rejected");
		Assert.IsNull (tag.Album, "the TALB with encoding 9 is rejected");
		Assert.IsEmpty (tag.Pictures, "the 1-byte APIC is rejected");
		if (editTitle)
			tag.Title = "New";

		var saved = Frames (tag.Render ().Span);

		foreach (var (id, body) in Rejected)
			CollectionAssert.AreEqual (Frame (id, body, version), saved[id], id);
	}

	// Writing or removing every frame of an ID takes the rejected frame of that ID with it, so a set leaves one frame
	// and a clear leaves none. Other rejected frames stay.
	[TestMethod]
	public void WritingOrRemovingEveryFrameOfAnId_ReplacesItsRejectedFrame ()
	{
		var tag = WithRejected (4);

		tag.Artist = "Ada";
		tag.Album = null;
		tag.Rating = null;
		tag.RemoveInvolvedPeopleFrames ();
		tag.Pictures = [];
		tag.RemoveComments ();
		tag.RemoveLyrics ();
		tag.RemoveSyncLyrics ();
		tag.RemoveGeneralObjects ();
		tag.RemoveUniqueFileIds ();
		tag.RemovePrivateFrames ();
		tag.RemoveChapters ();
		tag.RemoveTableOfContents ();

		var ids = Ids (tag.Render ().Span);
		CollectionAssert.AreEquivalent (Kept, ids);
		Assert.AreEqual ("Ada", Id3v2Tag.Read (tag.Render ().Span).Tag!.Artist);
	}

	// Writing a field through Tag, to a value, null or "", replaces the rejected frame of the ID it is stored in, as for
	// the single-instance IDs: the comment and the lyrics (review 4, N2). A rejected TXXX goes with the field that names
	// its description, when the body still shows one. A rejected WXXX, and the 1-byte TXXX above, name none (the WXXX
	// reader rejects only a body with nothing after its encoding byte, or an unknown encoding), so only Clear removes them.
	[TestMethod]
	[DataRow ("Comment", "COMM", null)]
	[DataRow ("Comment", "COMM", "")]
	[DataRow ("Comment", "COMM", "New")]
	[DataRow ("Lyrics", "USLT", null)]
	[DataRow ("Lyrics", "USLT", "")]
	[DataRow ("Lyrics", "USLT", "New")]
	public void WritingTheCommentOrLyrics_ReplacesItsRejectedFrame (string property, string id, string? value)
	{
		var tag = WithRejected (4);

		typeof (TagLibSharp2.Core.Tag).GetProperty (property)!.SetValue (tag, value);

		var ids = Ids (tag.Render ().Span);
		Assert.AreEqual (string.IsNullOrEmpty (value) ? 0 : 1, ids.Count (i => i == id), string.Join (",", ids));
		Assert.HasCount (Rejected.Length + (string.IsNullOrEmpty (value) ? 0 : 1), ids, "TIT2 and every other rejected frame kept");
	}

	// A TXXX whose description is readable but whose body is rejected (no terminator, so no value).
	static byte[] NamedRejected (string id, int version, int encoding = 0) => Frame (id, encoding switch {
		1 => [1, 0xFF, 0xFE, (byte)'M', 0, (byte)'o', 0, (byte)'o', 0, (byte)'d', 0],
		2 => [2, 0, (byte)'M', 0, (byte)'o', 0, (byte)'o', 0, (byte)'d'],
		3 => [3, (byte)'M', (byte)'o', (byte)'o', (byte)'d'],
		_ => [0, (byte)'M', (byte)'o', (byte)'o', (byte)'d'],
	}, version);

	[TestMethod]
	[DataRow ("TXXX", "custom null", 1)]
	[DataRow ("TXXX", "custom null", 2)]
	[DataRow ("TXXX", "custom null", 3)]
	[DataRow ("TXXX", "custom null")]
	[DataRow ("TXXX", "custom remove")]
	[DataRow ("TXXX", "custom set")]
	[DataRow ("TXXX", "user text")]
	[DataRow ("TXXX", "remove user text")]
	public void WritingTheFieldARejectedTxxxNames_RemovesIt (string id, string edit, int encoding = 0)
	{
		var tag = Id3v2Tag.Read (Tag (4, Title (4), NamedRejected (id, 4, encoding))).Tag!;
		Assert.IsEmpty (tag.UserTextFrames, "the TXXX is rejected");
		Assert.AreEqual (2, Ids (tag.Render ().Span).Count, "the frame is rejected and kept");
		var other = Id3v2Tag.Read (Tag (4, Title (4), NamedRejected (id, 4, encoding))).Tag!;
		other.SetCustomField ("OTHER", "x");
		Assert.AreEqual (2, Ids (other.Render ().Span).Count (i => i == id), "a field of another description leaves it");

		switch (edit) {
			case "custom null": tag.SetCustomField ("MOOD"); break;
			case "custom remove": tag.RemoveCustomField ("mood"); break;
			case "custom set": tag.SetCustomField ("Mood", "Calm"); break;
			case "remove user text": tag.RemoveUserTextFrames ("MOOD"); break;
			default: tag.SetUserText ("MOOD", null); break;
		}

		var ids = Ids (tag.Render ().Span);
		Assert.AreEqual (edit == "custom set" ? 1 : 0, ids.Count (i => i == id), string.Join (",", ids));
		if (edit == "custom set")
			Assert.AreEqual ("Calm", string.Join ("|", Id3v2Tag.Read (tag.Render ().Span).Tag!.GetCustomField ("Mood")));
	}

	// A v2.2 PIC body has a 3-character image format where an APIC body has a MIME type, so a rejected PIC is not
	// written into the v2.3 tag a v2.2 tag is saved as.
	[TestMethod]
	public void RejectedV22Picture_IsNotWrittenAsAnApic ()
	{
		var tag = Id3v2Tag.Read (Tag (2, FrameV22 ("TT2", [0, (byte)'T']), FrameV22 ("PIC", [0]), FrameV22 ("TAL", [9, (byte)'A']))).Tag!;

		var saved = Frames (tag.Render ().Span);

		Assert.IsFalse (saved.ContainsKey ("APIC"));
		CollectionAssert.AreEqual (Frame ("TALB", [9, (byte)'A'], 3), saved["TALB"]);
	}

	[TestMethod]
	public void UnreadFrames_AreTagContent_AndClearRemovesThem ()
	{
		var tag = Id3v2Tag.Read (Tag (3, Frame ("PCNT", [0, 0, 0, 9], 3))).Tag!;
		Assert.IsFalse (tag.IsEmpty);

		tag.Clear ();

		Assert.IsTrue (tag.IsEmpty);
		Assert.IsFalse (Frames (tag.Render ().Span).ContainsKey ("PCNT"));
	}
}
