// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Id3.Id3v2.Frames;
using TagLibSharp2.Mpeg;
using TagLibSharp2.Tests.Kit;

namespace TagLibSharp2.Tests.Id3.Id3v2;

/// <summary>
/// The frames embedded in CHAP and CTOC (ID3v2 Chapter Frame Addendum §3.1, §3.2: "zero or more frames, using the
/// same frame header format as the tag") are written and read with their tag's frame header: a big-endian size in
/// ID3v2.3 (https://id3.org/id3v2.3.0 §3.3) and a syncsafe one in ID3v2.4 (https://id3.org/id3v2.4.0-structure §4),
/// and each version's frame flags (issue #261).
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Id3")]
[TestCategory ("Id3v2")]
public class Id3v2EmbeddedFrameTests
{
	public enum Holder
	{
		Chapter,
		TableOfContents,
	}

	static void Add (Id3v2Tag tag, Holder holder, string title)
	{
		if (holder == Holder.Chapter) {
			tag.AddChapter (new ChapterFrame ("ch1", 0, 1000) { Title = title });
			return;
		}
		var toc = new TableOfContentsFrame ("toc") { Title = title, IsTopLevel = true };
		toc.AddChildElement ("ch1");
		tag.AddTableOfContents (toc);
	}

	static string? Title (Id3v2Tag tag, Holder holder) =>
		holder == Holder.Chapter ? tag.GetChapter ("ch1")?.Title : tag.GetTableOfContents ()?.Title;

	static readonly Id3v2Version[] Versions = [Id3v2Version.V23, Id3v2Version.V24];

	// TIT2 body sizes on each side of the largest size one and two syncsafe bytes hold.
	static readonly int[] BodySizes = [127, 128, 16383, 16384];

	static readonly bool[] ViaFile = [false, true];

	public static IEnumerable<object[]> SizeMatrix =>
		from holder in Enum.GetValues<Holder> ()
		from version in Versions
		from bodySize in BodySizes
		from viaFile in ViaFile
		select new object[] { holder, version, bodySize, viaFile };

	[TestMethod]
	[DynamicData (nameof (SizeMatrix))]
	public void Save_EmbeddedTitle_WritesTheTagVersionsSizeAndReadsBack (Holder holder, Id3v2Version version, int bodySize, bool viaFile)
	{
		// An ASCII title: the TIT2 body is the encoding byte and one byte a character in either version.
		var title = new string ('t', bodySize - 1);
		var tag = new Id3v2Tag (version);
		Add (tag, holder, title);

		byte[] written;
		Id3v2Tag reread;
		if (viaFile) {
			byte[] mp3 = [.. TestBuilders.Id3v2.CreateTagWithPadding ((byte)version, 16), .. new byte[256]];
			var file = Mp3File.Read (mp3).File!;
			Add (file.Id3v2Tag!, holder, title);
			written = file.Render (mp3).ToArray ();
			reread = Mp3File.Read (written).File!.Id3v2Tag!;
		} else {
			written = tag.Render ().ToArray ();
			reread = Id3v2Tag.Read (written).Tag!;
		}

		var at = written.AsSpan ().IndexOf ("TIT2"u8);
		var size = written.AsSpan (at + 4, 4).ToArray ();
		byte[] expected = version == Id3v2Version.V24
			? Syncsafe.Encode (bodySize)
			: [(byte)(bodySize >> 24), (byte)(bodySize >> 16), (byte)(bodySize >> 8), (byte)bodySize];
		CollectionAssert.AreEqual (expected, size, "embedded TIT2 size");
		Assert.AreEqual (title, Title (reread, holder));
	}

	/// <summary>A tag holding one CHAP or CTOC whose sub-frames are <paramref name="subFrames"/>.</summary>
	static byte[] TagWith (Holder holder, byte version, byte[] subFrames)
	{
		var body = holder == Holder.Chapter
			? TestBuilders.Id3v2.CreateChapterBody ("ch1", 0, 1000, 0xFFFFFFFF, 0xFFFFFFFF, subFrames)
			: TestBuilders.Id3v2.CreateTableOfContentsBody ("toc", true, true, ["ch1"], subFrames);
		return TestBuilders.Id3v2.CreateTag (version, TestBuilders.Id3v2.CreateFrame (holder == Holder.Chapter ? "CHAP" : "CTOC", body, version));
	}

	static readonly byte[] TitleBody = [0, .. "Intro"u8];

	/// <summary>
	/// An embedded TIT2 with each version's format flags: v2.3 grouping (0x20) and compression (0x80, a 4-byte
	/// decompressed size first), v2.4 grouping (0x40), data length indicator (0x01), unsynchronisation with it
	/// (0x03) and compression with it (0x09). The same rules as a top-level frame.
	/// </summary>
	public static IEnumerable<object[]> FlagRows ()
	{
		var deflated = TestBuilders.Id3v2.CompressZlib (TitleBody);
		var rows = new (string Name, byte Version, byte Format, byte[] Body)[] {
			("v2.3 grouping", 3, 0x20, [0x07, .. TitleBody]),
			("v2.3 compression", 3, 0x80, [0, 0, 0, (byte)TitleBody.Length, .. deflated]),
			("v2.4 grouping", 4, 0x40, [0x07, .. TitleBody]),
			("v2.4 data length", 4, 0x01, [0, 0, 0, (byte)TitleBody.Length, .. TitleBody]),
			("v2.4 unsync", 4, 0x03, [0, 0, 0, (byte)TitleBody.Length, .. TitleBody]),
			("v2.4 compression", 4, 0x09, [0, 0, 0, (byte)TitleBody.Length, .. deflated]),
		};
		foreach (var holder in Enum.GetValues<Holder> ()) {
			foreach (var row in rows)
				yield return [holder, row.Name, row.Version, row.Format, row.Body];
		}
	}

	[TestMethod]
	[DynamicData (nameof (FlagRows))]
	public void Read_EmbeddedTitleWithFrameFlags_ReadsTheTitle (Holder holder, string name, byte version, byte format, byte[] body)
	{
		var data = TagWith (holder, version, [.. TestBuilders.Id3v2.CreateFrameHeader ("TIT2", body.Length, version, formatFlags: format), .. body]);

		var tag = Id3v2Tag.Read (data).Tag!;

		Assert.AreEqual ("Intro", Title (tag, holder), name);
	}

	// A v2.3 tag this library wrote before #261 gave a TIT2 of 128 bytes or more a syncsafe size. The frame walk reads
	// a v2.3 size that does not fit, but whose bytes could be syncsafe, as syncsafe (iTunes writes them), so it reads.
	[TestMethod]
	[DataRow (Holder.Chapter)]
	[DataRow (Holder.TableOfContents)]
	public void Read_V23EmbeddedTitleWithSyncsafeSize_ReadsTheTitle (Holder holder)
	{
		var title = new string ('t', 199);
		byte[] body = [0, .. System.Text.Encoding.ASCII.GetBytes (title)];
		var data = TagWith (holder, 3, [.. TestBuilders.Id3v2.CreateFrameHeader ("TIT2", body.Length, 4, formatFlags: 0), .. body]);

		Assert.AreEqual (title, Title (Id3v2Tag.Read (data).Tag!, holder));
	}

	// A sub-frame before the title, of another ID, is stepped over by its size in the tag's version.
	[TestMethod]
	[DataRow (Holder.Chapter, (byte)3)]
	[DataRow (Holder.Chapter, (byte)4)]
	[DataRow (Holder.TableOfContents, (byte)3)]
	[DataRow (Holder.TableOfContents, (byte)4)]
	public void Read_EmbeddedTitleAfterLargeSubFrame_ReadsTheTitle (Holder holder, byte version)
	{
		var other = new byte[300];
		var data = TagWith (holder, version, [
			.. TestBuilders.Id3v2.CreateFrameHeader ("TIT3", other.Length, version, formatFlags: 0), .. other,
			.. TestBuilders.Id3v2.CreateFrameHeader ("TIT2", TitleBody.Length, version, formatFlags: 0), .. TitleBody]);

		Assert.AreEqual ("Intro", Title (Id3v2Tag.Read (data).Tag!, holder));
	}

	// Only a TIT2 is the title: another text frame after it is not read as one.
	[TestMethod]
	[DataRow (Holder.Chapter, (byte)3)]
	[DataRow (Holder.Chapter, (byte)4)]
	[DataRow (Holder.TableOfContents, (byte)3)]
	[DataRow (Holder.TableOfContents, (byte)4)]
	public void Read_EmbeddedTitleBeforeAnotherTextFrame_ReadsTheTitle (Holder holder, byte version)
	{
		byte[] subtitle = [0, .. "Sub"u8];
		var data = TagWith (holder, version, [
			.. TestBuilders.Id3v2.CreateFrameHeader ("TIT2", TitleBody.Length, version, formatFlags: 0), .. TitleBody,
			.. TestBuilders.Id3v2.CreateFrameHeader ("TIT3", subtitle.Length, version, formatFlags: 0), .. subtitle]);

		Assert.AreEqual ("Intro", Title (Id3v2Tag.Read (data).Tag!, holder));
	}

	// Two TIT2 sub-frames, which the addendum does not forbid: the last one that reads is the title, as before #261.
	[TestMethod]
	[DataRow (Holder.Chapter, (byte)3)]
	[DataRow (Holder.TableOfContents, (byte)4)]
	public void Read_TwoEmbeddedTitles_ReadsTheLast (Holder holder, byte version)
	{
		byte[] second = [0, .. "Outro"u8];
		var data = TagWith (holder, version, [
			.. TestBuilders.Id3v2.CreateFrameHeader ("TIT2", TitleBody.Length, version, formatFlags: 0), .. TitleBody,
			.. TestBuilders.Id3v2.CreateFrameHeader ("TIT2", second.Length, version, formatFlags: 0), .. second]);

		Assert.AreEqual ("Outro", Title (Id3v2Tag.Read (data).Tag!, holder));
	}

	/// <summary>One embedded frame as stored: its ID, status and format flags, and body.</summary>
	public sealed record Stored (string Id, byte[] Body, byte Status = 0, byte Format = 0)
	{
		public byte[] Bytes (byte version) => TestBuilders.Id3v2.CreateFrame (Id, Body, version, Status, Format);
	}

	/// <summary>The sub-frames each kind of CHAP or CTOC under test holds, in a tag of <paramref name="version"/>.</summary>
	static Stored[] SubFrames (string set, byte version) => set switch {
		// The frames chapter writers embed (ID3v2 Chapter Frame Addendum §3.1 example): a subtitle in UTF-16, the
		// title after it, a link and an image with a status flag, and a second TIT2, which the last-read rule makes the
		// title.
		"subtitle-title-url-picture-title" => [
			new ("TIT3", [1, 0xFF, 0xFE, (byte)'s', 0, (byte)'u', 0, (byte)'b', 0]),
			new ("TIT2", [0, .. "Intro"u8]),
			new ("WXXX", [0, .. "link"u8, 0, .. "http://a.b/c"u8], Status: version == 4 ? (byte)0x20 : (byte)0x40),
			new ("APIC", [0, .. "image/jpeg"u8, 0, 3, .. "img"u8, 0, 0xFF, 0xD8, 0xFF, 0xD9]),
			new ("TIT2", [0, .. "Again"u8])],
		// A frame of an ID this library does not know, grouped (v2.3 0x20, v2.4 0x40), and an empty one.
		_ => [
			new ("TIT2", [0, .. "Intro"u8]),
			new ("ZZZ1", [0x07, 1, 2, 3, 0, 255], Format: version == 4 ? (byte)0x40 : (byte)0x20),
			new ("ZZZ2", [])],
	};

	static readonly string[] Sets = ["subtitle-title-url-picture-title", "unknown"];
	static readonly string[] Edits = ["none", "title", "other-field"];
	static readonly byte[] VersionBytes = [3, 4];

	public static IEnumerable<object[]> KeepMatrix =>
		from format in Id3v22CarrierBuilder.Formats
		from holder in Enum.GetValues<Holder> ()
		from version in VersionBytes
		from set in Sets
		from edit in Edits
		from save in Id3v2WrittenEncodingCarrierTests.Saves
		where Id3v2WrittenEncodingCarrierTests.HasSave (format.Format, save)
		select new object[] { format.Format, format.Extension, holder, version, set, edit, save };

	// Every frame a CHAP or CTOC embeds is written back on every save, in every carrier (#265). A save that does not
	// change the title writes the CHAP or CTOC as it was read; one that does writes the new TIT2 where the first TIT2
	// was, drops any other TIT2, and writes every other sub-frame as it was stored, flags and all.
	[TestMethod]
	[DynamicData (nameof (KeepMatrix))]
	public async Task Save_EmbeddedSubFrames_AreWrittenBack (string format, string extension, Holder holder, byte version, string set, string edit, string save)
	{
		var stored = SubFrames (set, version);
		byte[] subFrames = [.. stored.SelectMany (f => f.Bytes (version))];
		var tag = TagWith (holder, version, subFrames);
		var id = holder == Holder.Chapter ? "CHAP" : "CTOC";
		var originalBody = Id3v2WrittenEncodingTests.WrittenFrames (tag).First (f => f.Id == id).Body;
		var original = Id3v22CarrierBuilder.Build (format, tag);

		var saved = Id3v2WrittenEncodingCarrierTests.WrittenTag (await Id3v2WrittenEncodingCarrierTests.ReadEditAndSaveAsync (original, extension, save, t => {
			if (edit == "title") {
				if (holder == Holder.Chapter)
					t.GetChapter ("ch1")!.Title = "Changed";
				else
					t.GetTableOfContents ()!.Title = "Changed";
			} else if (edit == "other-field")
				t.Title = "Song";
		}));

		var savedBody = Id3v2WrittenEncodingTests.WrittenFrames (saved).First (f => f.Id == id).Body;
		if (edit != "title") {
			CollectionAssert.AreEqual (originalBody, savedBody, "an unchanged " + id + " is written as read");
			return;
		}
		var fixedLength = originalBody.Length - subFrames.Length;
		CollectionAssert.AreEqual (originalBody[..fixedLength], savedBody[..fixedLength], "the fields before the sub-frames");
		// A new title is UTF-8 in v2.4 and ISO-8859-1 in v2.3 (#255), where the first TIT2 was; a later TIT2 goes.
		var newTitle = new Stored ("TIT2", [version == 4 ? (byte)3 : (byte)0, .. "Changed"u8]);
		var firstTitle = Array.FindIndex (stored, f => f.Id == "TIT2");
		var expected = stored.Where ((f, i) => f.Id != "TIT2" || i == firstTitle).Select ((f, i) => f.Id == "TIT2" ? newTitle : f);
		CollectionAssert.AreEqual (expected.SelectMany (f => f.Bytes (version)).ToArray (), savedBody[fixedLength..], "the sub-frames");
		Assert.AreEqual ("Changed", Title (Id3v2Tag.Read (saved).Tag!, holder));
	}

	// ID3v2.3 defines only encodings 0 and 1 (#255), and embedded frames count: a CHAP or CTOC read from a v2.3 tag with
	// a text frame in UTF-8 or UTF-16BE, as 0.6 and earlier wrote a chapter title, writes it in ISO-8859-1 or UTF-16 with
	// a BOM on any save, with the same text. An embedded frame in 0 or 1 keeps its bytes.
	[TestMethod]
	[DataRow (Holder.Chapter, (byte)3)]
	[DataRow (Holder.Chapter, (byte)2)]
	[DataRow (Holder.TableOfContents, (byte)3)]
	[DataRow (Holder.TableOfContents, (byte)2)]
	public void Render_V23EmbeddedTextInUndefinedEncoding_IsRewrittenInV23 (Holder holder, byte encoding)
	{
		byte[] Text (string text) => encoding == 3
			? [3, .. System.Text.Encoding.UTF8.GetBytes (text)]
			: [2, .. System.Text.Encoding.BigEndianUnicode.GetBytes (text)];
		var kept = new Stored ("TIT1", [1, 0xFF, 0xFE, (byte)'k', 0]);
		byte[] subFrames = [
			.. TestBuilders.Id3v2.CreateFrame ("TIT2", Text ("Caf\u00E9"), 3),
			.. TestBuilders.Id3v2.CreateFrame ("TIT3", Text ("\u65E5\u672C"), 3),
			.. kept.Bytes (3)];
		var tag = Id3v2Tag.Read (TagWith (holder, 3, subFrames)).Tag!;
		tag.Album = "edited";

		var written = tag.Render ().ToArray ();

		var frames = Id3v2WrittenEncodingTests.WrittenFrames (written);
		var holderAt = frames.FindIndex (f => f.Id == (holder == Holder.Chapter ? "CHAP" : "CTOC"));
		var sub = frames.Skip (holderAt + 1).Take (3).ToList ();
		Assert.AreEqual ("TIT2,TIT3,TIT1", string.Join (",", sub.Select (f => f.Id)));
		byte[] title = [0, .. System.Text.Encoding.Latin1.GetBytes ("Caf\u00E9")];
		byte[] subtitle = [1, 0xFF, 0xFE, .. System.Text.Encoding.Unicode.GetBytes ("\u65E5\u672C")];
		CollectionAssert.AreEqual (title, sub[0].Body);
		CollectionAssert.AreEqual (subtitle, sub[1].Body);
		CollectionAssert.AreEqual (kept.Body, sub[2].Body);
		Assert.AreEqual ("Caf\u00E9", Title (Id3v2Tag.Read (written).Tag!, holder));
	}

	/// <summary>
	/// A body in UTF-8 of each frame ID whose first byte is a text encoding, built by the frame's own render (#255's
	/// rule for embedded frames).
	/// </summary>
	public static IEnumerable<object[]> EncodedIds => new (string Id, byte[] Body)[] {
		("TIT3", new TextFrame ("TIT3", "\u00E9t\u00E9", TextEncodingType.Utf8).RenderContent ().ToArray ()),
		("TXXX", new UserTextFrame ("d\u00E9", "v", TextEncodingType.Utf8).RenderContent ().ToArray ()),
		("COMM", new CommentFrame ("t\u00E9", "eng", "d", TextEncodingType.Utf8).RenderContent ().ToArray ()),
		("USLT", new LyricsFrame ("t\u00E9", "eng", "d", TextEncodingType.Utf8).RenderContent ().ToArray ()),
		("APIC", new PictureFrame ("image/jpeg", TagLibSharp2.Core.PictureType.FrontCover, "d\u00E9", [0xFF, 0xD8], TextEncodingType.Utf8).RenderContent ().ToArray ()),
		("WXXX", new UserUrlFrame ("http://a.b/", "d\u00E9", TextEncodingType.Utf8).RenderContent ().ToArray ()),
		("GEOB", new GeneralObjectFrame ("x/y", "f\u00E9", "d", new TagLibSharp2.Core.BinaryData ([1]), TextEncodingType.Utf8).RenderContent ().ToArray ()),
		("SYLT", SyltBody ()),
		("IPLS", IplsBody ()),
		// The text frames ReadFrame reads besides T***: Apple's movement frames and the v2.3 sort frames (#271).
		("MVNM", [3, .. System.Text.Encoding.UTF8.GetBytes ("\u00E9t\u00E9")]),
		("MVIN", [3, .. System.Text.Encoding.UTF8.GetBytes ("\u00E9t\u00E9")]),
		("XSOA", [3, .. System.Text.Encoding.UTF8.GetBytes ("\u00E9t\u00E9")]),
		("XSOP", [3, .. System.Text.Encoding.UTF8.GetBytes ("\u00E9t\u00E9")]),
		("XSOT", [3, .. System.Text.Encoding.UTF8.GetBytes ("\u00E9t\u00E9")]),
	}.Select (r => new object[] { r.Id, r.Body });

	static byte[] SyltBody ()
	{
		var frame = new SyncLyricsFrame { Description = "d\u00E9", Encoding = TextEncodingType.Utf8 };
		frame.AddSyncItem ("l\u00E9", 1000);
		return frame.RenderContent ().ToArray ();
	}

	static byte[] IplsBody ()
	{
		var frame = new InvolvedPeopleFrame (InvolvedPeopleFrameType.InvolvedPeople) { Encoding = TextEncodingType.Utf8 };
		frame.Add ("r\u00E9", "p");
		return frame.RenderContent ().ToArray ();
	}

	// Every frame ID whose first byte is a text encoding is held to it when embedded in a v2.3 CHAP: one in UTF-8 is
	// written in ISO-8859-1 on a save (#255), whichever frame it is.
	[TestMethod]
	[DynamicData (nameof (EncodedIds))]
	public void Render_V23EmbeddedFrameOfEachEncodedIdInUtf8_IsRewrittenInV23 (string id, byte[] body)
	{
		Assert.AreEqual (3, body[0], id);
		var tag = Id3v2Tag.Read (TagWith (Holder.Chapter, 3, TestBuilders.Id3v2.CreateFrame (id, body, 3))).Tag!;
		tag.Album = "edited";

		var written = Id3v2WrittenEncodingTests.WrittenFrames (tag.Render ().ToArray ());

		var sub = written.Single (f => f.Id == id);
		Assert.AreEqual (0, sub.Body[0], id + " encoding byte");
		CollectionAssert.AreEqual (InLatin1 (body), sub.Body, id + " body");
	}

	// The same body in ISO-8859-1 (id3v2.3.0 §3.3, encoding $00), worked out from the bytes: the encoding byte is 00, and
	// each e-acute, C3 A9 in UTF-8, is the one byte E9. It is the only character past 7F in these bodies, no body has
	// C3 A9 outside its text, and both encodings end a string with a single 00, so every other byte stays.
	static byte[] InLatin1 (byte[] utf8Body)
	{
		var latin1 = new List<byte> { 0 };
		for (var i = 1; i < utf8Body.Length; i++) {
			if (utf8Body[i] == 0xC3 && i + 1 < utf8Body.Length && utf8Body[i + 1] == 0xA9) {
				latin1.Add (0xE9);
				i++;
			} else {
				latin1.Add (utf8Body[i]);
			}
		}
		return [.. latin1];
	}

	// A frame re-encoded for its tag's version keeps its status flags and group byte (v2.3: status 0x20 read-only,
	// format 0x20 grouping). Its compression does not carry: the frame is written again, uncompressed.
	[TestMethod]
	[DataRow (false)]
	[DataRow (true)]
	public void Render_V23GroupedEmbeddedFrameReEncoded_KeepsStatusAndGroupByte (bool compressed)
	{
		byte[] text = [3, .. "Sub"u8];
		byte[] body = compressed ? [0, 0, 0, (byte)text.Length, 0x07, .. TestBuilders.Id3v2.CompressZlib (text)] : [0x07, .. text];
		var tag = Id3v2Tag.Read (TagWith (Holder.Chapter, 3, TestBuilders.Id3v2.CreateFrame ("TIT3", body, 3, statusFlags: 0x20, formatFlags: compressed ? (byte)0xA0 : (byte)0x20))).Tag!;
		tag.Album = "edited";

		var rendered = tag.Render ().ToArray ();

		var at = rendered.AsSpan ().IndexOf ("TIT3"u8);
		byte[] expected = [.. "TIT3"u8, 0, 0, 0, 5, 0x20, 0x20, 0x07, 0, .. "Sub"u8];
		CollectionAssert.AreEqual (expected, rendered[at..(at + expected.Length)]);
	}

	// Deciding whether a compressed embedded text frame needs a new encoding inflates its first byte only: a save's
	// allocation does not grow with how far the frame inflates.
	[TestMethod]
	public void Render_V23CompressedEmbeddedText_DoesNotInflateTheWholeFrame ()
	{
		static Id3v2Tag TagInflatingTo (int size)
		{
			byte[] text = [0, .. Enumerable.Repeat ((byte)'a', size)];
			byte[] body = [(byte)(text.Length >> 24), (byte)(text.Length >> 16), (byte)(text.Length >> 8), (byte)text.Length, .. TestBuilders.Id3v2.CompressZlib (text)];
			return Id3v2Tag.Read (TagWith (Holder.Chapter, 3, TestBuilders.Id3v2.CreateFrame ("TIT3", body, 3, formatFlags: 0x80))).Tag!;
		}

		var small = TagInflatingTo (1 << 20);
		var large = TagInflatingTo (4 << 20);
		small.Render ();
		large.Render ();

		var smallBytes = Bounds.AllocatedBytes (() => small.Render ());
		var largeBytes = Bounds.AllocatedBytes (() => large.Render ());

		Assert.IsLessThan (512 * 1024, largeBytes - smallBytes, $"N: {smallBytes} bytes, 4N: {largeBytes} bytes");
	}

	// A compressed v2.3 text frame in UTF-8 whose stream inflates past its declared size cannot be read or re-encoded;
	// it is written as stored, never dropped, on a save with no edit and on one that changes the title.
	[TestMethod]
	[DataRow ("TIT2", false)]
	[DataRow ("TIT2", true)]
	[DataRow ("TIT3", false)]
	[DataRow ("TIT3", true)]
	public void Render_V23CompressedTextLongerThanDeclared_IsKeptAsStored (string id, bool editTitle)
	{
		byte[] text = [3, .. Enumerable.Repeat ((byte)'a', 5000)];
		var refused = TestBuilders.Id3v2.CreateFrame (id, [0, 0, 0, 100, .. TestBuilders.Id3v2.CompressZlib (text)], 3, formatFlags: 0x80);
		byte[] subFrames = [.. TestBuilders.Id3v2.CreateFrame ("XAAA", [1, 2], 3), .. refused, .. TestBuilders.Id3v2.CreateFrame ("XZZZ", [3, 4], 3)];
		var tag = TagWith (Holder.Chapter, 3, subFrames);
		var originalBody = Id3v2WrittenEncodingTests.WrittenFrames (tag).First (f => f.Id == "CHAP").Body;
		var read = Id3v2Tag.Read (tag).Tag!;
		if (editTitle)
			read.GetChapter ("ch1")!.Title = "Changed";

		var body = Id3v2WrittenEncodingTests.WrittenFrames (read.Render ().ToArray ()).First (f => f.Id == "CHAP").Body;

		var fixedLength = originalBody.Length - subFrames.Length;
		if (!editTitle) {
			CollectionAssert.AreEqual (originalBody, body);
			return;
		}
		// The refused TIT2 is the title being replaced, in its place; a refused TIT3 stays as stored, and the new title,
		// with no TIT2 to take the place of, comes first.
		var title = TestBuilders.Id3v2.CreateFrame ("TIT2", [0, .. "Changed"u8], 3);
		byte[] expected = id == "TIT2"
			? [.. TestBuilders.Id3v2.CreateFrame ("XAAA", [1, 2], 3), .. title, .. TestBuilders.Id3v2.CreateFrame ("XZZZ", [3, 4], 3)]
			: [.. title, .. TestBuilders.Id3v2.CreateFrame ("XAAA", [1, 2], 3), .. refused, .. TestBuilders.Id3v2.CreateFrame ("XZZZ", [3, 4], 3)];
		CollectionAssert.AreEqual (expected, body[fixedLength..]);
	}

	// An embedded frame in UTF-8 in a v2.3 tag that this library cannot read (a COMM too short for its language) cannot
	// be re-encoded; it is written as stored, its status flag too, never dropped.
	[TestMethod]
	public void Render_V23UnreadableEmbeddedFrameInUtf8_IsKeptAsStored ()
	{
		byte[] subFrames = [.. TestBuilders.Id3v2.CreateFrame ("TIT2", [0, .. "Intro"u8], 3), .. TestBuilders.Id3v2.CreateFrame ("COMM", [3, (byte)'e'], 3, statusFlags: 0x20)];
		var tag = TagWith (Holder.Chapter, 3, subFrames);
		var read = Id3v2Tag.Read (tag).Tag!;
		read.Album = "edited";

		var body = Id3v2WrittenEncodingTests.WrittenFrames (read.Render ().ToArray ()).First (f => f.Id == "CHAP").Body;

		CollectionAssert.AreEqual (Id3v2WrittenEncodingTests.WrittenFrames (tag).First (f => f.Id == "CHAP").Body, body);
	}

	// ID3v2.4 defines UTF-16BE and UTF-8, so an embedded frame in either keeps its bytes there.
	[TestMethod]
	[DataRow (Holder.Chapter)]
	[DataRow (Holder.TableOfContents)]
	public void Render_V24EmbeddedTextInUtf8OrUtf16BE_KeepsItsBytes (Holder holder)
	{
		byte[] subFrames = [
			.. TestBuilders.Id3v2.CreateFrame ("TIT2", [3, .. "Caf\u00E9"u8], 4),
			.. TestBuilders.Id3v2.CreateFrame ("TIT3", [2, 0, (byte)'s'], 4)];
		var tag = TagWith (holder, 4, subFrames);
		var id = holder == Holder.Chapter ? "CHAP" : "CTOC";
		var read = Id3v2Tag.Read (tag).Tag!;
		read.Album = "edited";

		var body = Id3v2WrittenEncodingTests.WrittenFrames (read.Render ().ToArray ()).First (f => f.Id == id).Body;

		CollectionAssert.AreEqual (Id3v2WrittenEncodingTests.WrittenFrames (tag).First (f => f.Id == id).Body, body);
	}

	// A CHAP moved between versions keeps a frame this library does not read that has format flags: its content is
	// carried without them, the decompressed bytes of a compressed frame and the bytes after a group byte (#265).
	[TestMethod]
	[DataRow (Holder.Chapter, (byte)3)]
	[DataRow (Holder.Chapter, (byte)4)]
	[DataRow (Holder.TableOfContents, (byte)3)]
	[DataRow (Holder.TableOfContents, (byte)4)]
	public void Render_FlaggedUnknownEmbeddedFrameMovedAcrossVersions_KeepsItsContent (Holder holder, byte from)
	{
		byte grouped = from == 4 ? (byte)0x40 : (byte)0x20;
		byte[] subFrames = [
			.. TestBuilders.Id3v2.CreateFrame ("TIT2", [0, .. "Intro"u8], from),
			.. TestBuilders.Id3v2.CreateFrame ("ZZZ1", [0x07, 1, 2, 3], from, formatFlags: grouped),
			// An encrypted frame (v2.3 0x40, v2.4 0x04) has no content to carry, and is left out.
			.. TestBuilders.Id3v2.CreateFrame ("ZZZ3", [0x80, 9, 9], from, formatFlags: from == 4 ? (byte)0x04 : (byte)0x40)];
		var source = Id3v2Tag.Read (TagWith (holder, from, subFrames)).Tag!;
		var target = new Id3v2Tag (from == 4 ? Id3v2Version.V23 : Id3v2Version.V24);
		if (holder == Holder.Chapter)
			target.AddChapter (source.GetChapter ("ch1")!);
		else
			target.AddTableOfContents (source.GetTableOfContents ()!);

		var written = target.Render ().ToArray ();

		var frames = Id3v2WrittenEncodingTests.WrittenFrames (written);
		Assert.IsFalse (frames.Any (f => f.Id == "ZZZ3"), "the encrypted frame");
		var unknown = frames.Single (f => f.Id == "ZZZ1");
		byte[] content = [1, 2, 3];
		CollectionAssert.AreEqual (content, unknown.Body);
		Assert.AreEqual ("Intro", Title (Id3v2Tag.Read (written).Tag!, holder));
	}

	// A CHAP read from a v2.4 tag and added to a v2.3 one: each sub-frame this library reads is written as that version
	// writes it (#255's encodings), and a frame it does not read with no format flags is kept as stored.
	[TestMethod]
	[DataRow (Holder.Chapter)]
	[DataRow (Holder.TableOfContents)]
	public void Render_EmbeddedSubFramesFromV24InV23Tag_AreWrittenInV23 (Holder holder)
	{
		byte[] subFrames = [
			.. TestBuilders.Id3v2.CreateFrame ("TIT2", [3, .. "Intro"u8], 4),
			.. TestBuilders.Id3v2.CreateFrame ("TIT3", [3, .. "Sub \u00E9"u8], 4),
			.. TestBuilders.Id3v2.CreateFrame ("ZZZ1", [9, 8, 7], 4)];
		var source = Id3v2Tag.Read (TagWith (holder, 4, subFrames)).Tag!;
		var target = new Id3v2Tag (Id3v2Version.V23);
		if (holder == Holder.Chapter)
			target.AddChapter (source.GetChapter ("ch1")!);
		else
			target.AddTableOfContents (source.GetTableOfContents ()!);

		var written = target.Render ().ToArray ();

		var frames = Id3v2WrittenEncodingTests.WrittenFrames (written);
		var sub = frames.Skip (1).ToList ();
		byte[] intro = [0, .. "Intro"u8];
		byte[] subtitle = [0, .. System.Text.Encoding.Latin1.GetBytes ("Sub \u00E9")];
		byte[] unknown = [9, 8, 7];
		Assert.AreEqual ("TIT2,TIT3,ZZZ1", string.Join (",", sub.Select (f => f.Id)));
		CollectionAssert.AreEqual (intro, sub[0].Body);
		CollectionAssert.AreEqual (subtitle, sub[1].Body);
		CollectionAssert.AreEqual (unknown, sub[2].Body);
		Assert.AreEqual ("Intro", Title (Id3v2Tag.Read (written).Tag!, holder));
	}

	// The embedded walk takes sizes and flags from the file: no cut or changed byte makes a read or a save throw.
	[TestMethod]
	[DataRow (Holder.Chapter, (byte)3)]
	[DataRow (Holder.Chapter, (byte)4)]
	[DataRow (Holder.TableOfContents, (byte)3)]
	[DataRow (Holder.TableOfContents, (byte)4)]
	public void ReadAndRender_DamagedEmbeddedFrames_DoNotThrow (Holder holder, byte version)
	{
		var data = TagWith (holder, version, [
			.. TestBuilders.Id3v2.CreateFrameHeader ("TIT3", 3, version, formatFlags: 0), 0, (byte)'a', (byte)'b',
			.. TestBuilders.Id3v2.CreateFrameHeader ("TIT2", 5, version, formatFlags: version == 4 ? (byte)0x01 : (byte)0x20), 0, 0, 0, 1, 0]);

		static void ReadAndRender (byte[] bytes)
		{
			if (Id3v2Tag.Read (bytes).Tag is { } tag)
				tag.Render ();
		}

		Assert.IsGreaterThan (0, Hostile.EveryTruncation (data, ReadAndRender));
		Assert.IsGreaterThan (0, Hostile.ByteFlips (data, ReadAndRender));
	}
}
