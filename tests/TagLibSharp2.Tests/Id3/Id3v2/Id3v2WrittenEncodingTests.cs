// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Id3.Id3v2.Frames;
using TagLibSharp2.Mpeg;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.Tests.Kit;
using TagLibSharp2.Xiph;

namespace TagLibSharp2.Tests.Id3.Id3v2;

/// <summary>
/// Every frame with a text encoding byte is written with an encoding its tag's version defines, and reads back
/// (issue #255). ID3v2.3 defines only $00 ISO-8859-1 and $01 UTF-16 with a BOM (https://id3.org/id3v2.3.0 §3.3), so a
/// v2.3 tag, and a v2.2 tag, which is written as v2.3 (#187), gets ISO-8859-1 when the text fits and UTF-16 with a
/// BOM otherwise. ID3v2.4 also defines $03 UTF-8 (https://id3.org/id3v2.4.0-structure §4), which a v2.4 tag keeps.
/// The matrix is {frame kind} × {version} × {text} × {save entry point}.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Id3")]
[TestCategory ("Id3v2")]
public class Id3v2WrittenEncodingTests
{
	static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10, 0x4A, 0x46, 0x49, 0x46, 0, 1, 0xFF, 0xD9];

	/// <summary>The frame IDs whose body starts with a text encoding byte, and the frames that embed one (CHAP, CTOC).</summary>
	static bool HasEncodingByte (string id) =>
		id[0] == 'T' || id is "IPLS" or "COMM" or "USLT" or "APIC" or "WXXX" or "GEOB" or "SYLT" or "MVNM" or "MVIN" or "XSOA" or "XSOP" or "XSOT";

	/// <summary>A way a caller puts <c>text</c> into a tag, and what a fresh read of that tag gives back.</summary>
	public sealed record Kind (string Name, Action<Id3v2Tag, string> Set, Func<Id3v2Tag, string?> Get, Func<string, Id3v2Version, string> Expected)
	{
		public Kind (string name, Action<Id3v2Tag, string> set, Func<Id3v2Tag, string?> get, Func<string, string> expected)
			: this (name, set, get, (s, _) => expected (s)) { }

		public override string ToString () => Name;
	}

	static string Same (string text) => text;

	static readonly Kind[] Kinds = [
		new ("TIT2 Title", (t, s) => t.Title = s, t => t.Title, Same),
		new ("TPE1 Performers multi-value", (t, s) => t.Performers = [s, s + "2"], t => string.Join ("|", t.Performers), (s, v) => v == Id3v2Version.V24 ? s + "|" + s + "2" : s + "/" + s + "2"),
		new ("TCOM SetTextFrameValues", (t, s) => t.SetTextFrameValues ("TCOM", [s]), t => t.Composers.FirstOrDefault (), Same),
		new ("TXXX SetUserText", (t, s) => t.SetUserText ("NOTE", s), t => t.GetUserText ("NOTE"), Same),
		new ("TXXX UserTextFrame description", (t, s) => t.AddUserTextFrame (new UserTextFrame (s, s)), t => t.UserTextFrames.Count == 1 ? t.UserTextFrames[0].Description + "=" + t.UserTextFrames[0].Value : null, s => s + "=" + s),
		new ("TXXX SetCustomField", (t, s) => t.SetCustomField ("NOTE", s, s + "2"), t => string.Join ("|", t.GetCustomField ("NOTE")), s => s + "|" + s + "2"),
		new ("COMM Comment", (t, s) => t.Comment = s, t => t.Comment, Same),
		new ("COMM CommentFrame description", (t, s) => t.AddComment (new CommentFrame (s, "eng", s)), t => t.Comments.Count == 1 ? t.Comments[0].Description + "=" + t.Comments[0].Text : null, s => s + "=" + s),
		new ("USLT Lyrics", (t, s) => t.Lyrics = s, t => t.Lyrics, Same),
		new ("USLT LyricsFrame description", (t, s) => t.AddLyrics (new LyricsFrame (s, "eng", s)), t => t.LyricsFrames.Count == 1 ? t.LyricsFrames[0].Description + "=" + t.LyricsFrames[0].Text : null, s => s + "=" + s),
		new ("APIC AddPicture", (t, s) => t.AddPicture (new PictureFrame ("image/jpeg", PictureType.FrontCover, s, Jpeg)), DescribePicture, Same),
		new ("APIC FromBytes", (t, s) => t.AddPicture (PictureFrame.FromBytes (Jpeg, PictureType.FrontCover, s)), DescribePicture, Same),
		new ("APIC CoverArt", (t, s) => t.CoverArt = new PictureFrame ("image/jpeg", PictureType.FrontCover, s, new BinaryData (Jpeg)), DescribePicture, Same),
		new ("APIC Pictures setter from FLAC", (t, s) => t.Pictures = [new FlacPicture ("image/jpeg", PictureType.FrontCover, s, new BinaryData (Jpeg), 1, 1, 24, 0)], DescribePicture, Same),
		new ("WXXX SetUserUrl", (t, s) => t.SetUserUrl (s, "http://a.b/"), t => t.UserUrlFrames.Count == 1 ? t.UserUrlFrames[0].Description + "=" + t.GetUserUrl (t.UserUrlFrames[0].Description) : null, s => s + "=http://a.b/"),
		new ("GEOB", (t, s) => t.AddGeneralObject (new GeneralObjectFrame ("application/octet-stream", s, s, new BinaryData ([1, 2, 3]))), t => t.GetGeneralObject () is { } g ? g.FileName + "=" + g.Description : null, s => s + "=" + s),
		new ("SYLT", AddSyncLyrics, t => t.GetSyncLyrics () is { SyncItems.Count: 2 } f ? f.Description + "=" + f.SyncItems[0].Text + "|" + f.SyncItems[1].Text : null, s => s + "=" + s + "|" + s + "2"),
		new ("TIPL InvolvedPeopleFrame", AddInvolvedPeople, t => t.InvolvedPeopleFrames is [{ Count: 1 } f] ? f.Pairs[0].Role + "=" + f.Pairs[0].Person : null, s => s + "=" + s),
		new ("CHAP title", (t, s) => t.AddChapter (new ChapterFrame ("ch1", 0, 1000) { Title = s }), t => t.GetChapter ("ch1")?.Title, Same),
		new ("CTOC title", AddTableOfContents, t => t.GetTableOfContents ()?.Title, Same),
		new ("CopyTo from Vorbis", CopyFromVorbis, t => t.Title + "|" + t.Comment + "|" + DescribePicture (t), s => s + "|" + s + "|" + s),
	];

	static string? DescribePicture (Id3v2Tag tag) => tag.Pictures.Length == 1 ? tag.Pictures[0].Description : null;

	static void AddSyncLyrics (Id3v2Tag tag, string text)
	{
		var frame = new SyncLyricsFrame { Description = text };
		frame.AddSyncItem (text, 1000);
		frame.AddSyncItem (text + "2", 2000);
		tag.AddSyncLyrics (frame);
	}

	static void AddInvolvedPeople (Id3v2Tag tag, string text)
	{
		var frame = new InvolvedPeopleFrame (InvolvedPeopleFrameType.InvolvedPeople);
		frame.Add (text, text);
		tag.AddInvolvedPeopleFrame (frame);
	}

	static void AddTableOfContents (Id3v2Tag tag, string text)
	{
		var toc = new TableOfContentsFrame ("toc") { Title = text, IsTopLevel = true };
		toc.AddChildElement ("ch1");
		tag.AddTableOfContents (toc);
	}

	static void CopyFromVorbis (Id3v2Tag tag, string text)
	{
		var source = new VorbisComment { Title = text, Comment = text };
		source.AddPicture (new FlacPicture ("image/jpeg", PictureType.FrontCover, text, new BinaryData (Jpeg), 1, 1, 24, 0));
		source.CopyTo (tag);
	}

	public enum Text
	{
		Ascii,
		Latin1,
		Wide,
	}

	static string Sample (Text text) => text switch {
		Text.Ascii => "Cover",
		Text.Latin1 => "Café Ñandú ÿ",
		_ => "日本語 \U0001F3B5",
	};

	public enum Entry
	{
		TagRender,
		SpanRender,
		PathWithData,
		Path,
		AsyncPathWithData,
		AsyncPath,
		InPlace,
		AsyncInPlace,
	}

	public static IEnumerable<object[]> Matrix =>
		from kind in Kinds
		from version in new[] { Id3v2Version.V22, Id3v2Version.V23, Id3v2Version.V24 }
		from text in Enum.GetValues<Text> ()
		from entry in Enum.GetValues<Entry> ()
		select new object[] { kind, version, text, entry };

	[TestMethod]
	[DynamicData (nameof (Matrix), DynamicDataDisplayName = nameof (RowName))]
	public async Task Save_FrameWithText_WritesEncodingTheVersionDefinesAndReadsBack (Kind kind, Id3v2Version version, Text text, Entry entry)
	{
		var value = Sample (text);

		var (written, reread) = await SaveAsync (version, entry, tag => kind.Set (tag, value));

		var writtenVersion = version == Id3v2Version.V24 ? 4 : 3;
		Assert.AreEqual (writtenVersion, written[3], "major version written");
		// A v2.4 tag keeps the UTF-8 every new frame starts with; a v2.3 tag gets ISO-8859-1 when the text fits.
		var expected = writtenVersion == 4 ? TextEncodingType.Utf8
			: text == Text.Wide ? TextEncodingType.Utf16WithBom : TextEncodingType.Latin1;
		var encodings = EncodingBytes (written);
		Assert.IsNotEmpty (encodings, "no frame with an encoding byte was written");
		foreach (var (id, encoding) in encodings)
			Assert.AreEqual ((byte)expected, encoding, $"{id} encoding byte");

		Assert.AreEqual (kind.Expected (value, version), kind.Get (reread), "fresh read");
	}

	/// <summary>A frame object built with an encoding the caller chose, and what a fresh read of a tag holding it gives back.</summary>
	public sealed record Framed (string Name, Func<string, TextEncodingType, object> Create, Func<Id3v2Tag, string?> Get, Func<string, string> Expected)
	{
		public override string ToString () => Name;
	}

	static readonly Framed[] FrameKinds = [
		new ("TIT2", (s, e) => new TextFrame ("TIT2", s, e), t => t.Title, Same),
		new ("TPE1 multi-value", (s, e) => new TextFrame ("TPE1", s + "\0" + s + "2", e), t => string.Join ("|", t.Performers), s => s + "|" + s + "2"),
		new ("TXXX", (s, e) => new UserTextFrame (s, s + "\0" + s + "2", e), t => t.UserTextFrames.Count == 1 ? t.UserTextFrames[0].Description + "=" + string.Join ("|", t.GetCustomField (t.UserTextFrames[0].Description)) : null, s => s + "=" + s + "|" + s + "2"),
		new ("COMM", (s, e) => new CommentFrame (s, "eng", s, e), t => t.Comments.Count == 1 ? t.Comments[0].Description + "=" + t.Comments[0].Text : null, s => s + "=" + s),
		new ("USLT", (s, e) => new LyricsFrame (s, "eng", s, e), t => t.LyricsFrames.Count == 1 ? t.LyricsFrames[0].Description + "=" + t.LyricsFrames[0].Text : null, s => s + "=" + s),
		new ("WXXX", (s, e) => new UserUrlFrame ("http://a.b/", s, e), t => t.UserUrlFrames.Count == 1 ? t.UserUrlFrames[0].Description + "=" + t.UserUrlFrames[0].Url : null, s => s + "=http://a.b/"),
		new ("GEOB", (s, e) => new GeneralObjectFrame ("application/octet-stream", s, s, new BinaryData ([1, 2, 3]), e), t => t.GetGeneralObject () is { } g ? g.FileName + "=" + g.Description : null, s => s + "=" + s),
		new ("APIC", (s, e) => new PictureFrame ("image/jpeg", PictureType.FrontCover, s, Jpeg, e), DescribePicture, Same),
		new ("SYLT", CreateSyncLyrics, t => t.GetSyncLyrics () is { SyncItems.Count: 2 } f ? f.Description + "=" + f.SyncItems[0].Text + "|" + f.SyncItems[1].Text : null, s => s + "=" + s + "|" + s + "2"),
		new ("TIPL", CreateInvolvedPeople, t => t.InvolvedPeopleFrames is [{ Count: 1 } f] ? f.Pairs[0].Role + "=" + f.Pairs[0].Person : null, s => s + "=" + s),
	];

	static SyncLyricsFrame CreateSyncLyrics (string text, TextEncodingType encoding)
	{
		var frame = new SyncLyricsFrame { Description = text, Encoding = encoding };
		frame.AddSyncItem (text, 1000);
		frame.AddSyncItem (text + "2", 2000);
		return frame;
	}

	static InvolvedPeopleFrame CreateInvolvedPeople (string text, TextEncodingType encoding)
	{
		var frame = new InvolvedPeopleFrame (InvolvedPeopleFrameType.InvolvedPeople) { Encoding = encoding };
		frame.Add (text, text);
		return frame;
	}

	/// <summary>The frame's ID and its body as its public <c>RenderContent ()</c> gives it, in the encoding it holds.</summary>
	static (string Id, byte[] Body) Body (object frame) => frame switch {
		TextFrame f => (f.Id, f.RenderContent ().ToArray ()),
		UserTextFrame f => ("TXXX", f.RenderContent ().ToArray ()),
		CommentFrame f => ("COMM", f.RenderContent ().ToArray ()),
		LyricsFrame f => ("USLT", f.RenderContent ().ToArray ()),
		UserUrlFrame f => ("WXXX", f.RenderContent ().ToArray ()),
		GeneralObjectFrame f => ("GEOB", f.RenderContent ().ToArray ()),
		PictureFrame f => ("APIC", f.RenderContent ().ToArray ()),
		SyncLyricsFrame f => ("SYLT", f.RenderContent ().ToArray ()),
		InvolvedPeopleFrame f => (f.Id, f.RenderContent ().ToArray ()),
		_ => throw new ArgumentException (frame.GetType ().Name),
	};

	/// <summary>
	/// Adds a frame object through the tag's public API. A <see cref="TextFrame"/> and a <see cref="UserUrlFrame"/> have
	/// none (the setters, in the first matrix, build their own).
	/// </summary>
	static bool TryAdd (Id3v2Tag tag, object frame)
	{
		switch (frame) {
			case UserTextFrame f: tag.AddUserTextFrame (f); return true;
			case CommentFrame f: tag.AddComment (f); return true;
			case LyricsFrame f: tag.AddLyrics (f); return true;
			case GeneralObjectFrame f: tag.AddGeneralObject (f); return true;
			case PictureFrame f: tag.AddPicture (f); return true;
			case SyncLyricsFrame f: tag.AddSyncLyrics (f); return true;
			case InvolvedPeopleFrame f: tag.AddInvolvedPeopleFrame (f); return true;
			default: return false;
		}
	}

	static readonly TextEncodingType[] AllEncodings = [TextEncodingType.Latin1, TextEncodingType.Utf16WithBom, TextEncodingType.Utf16BE, TextEncodingType.Utf8];

	static IEnumerable<(TextEncodingType Encoding, Text Text)> EncodingsAndTexts =>
		from encoding in AllEncodings
		from text in Enum.GetValues<Text> ()
		select (encoding, text);

	public static IEnumerable<object[]> AddedMatrix =>
		from kind in FrameKinds
		where TryAdd (new Id3v2Tag (), kind.Create ("x", TextEncodingType.Utf8))
		from version in new[] { Id3v2Version.V22, Id3v2Version.V23, Id3v2Version.V24 }
		from row in EncodingsAndTexts
		select new object[] { kind, version, row.Encoding, row.Text };

	// A file cannot hold the wide text in ISO-8859-1.
	public static IEnumerable<object[]> ReadMatrix =>
		from kind in FrameKinds
		from row in EncodingsAndTexts
		where !(row.Encoding == TextEncodingType.Latin1 && row.Text == Text.Wide)
		select new object[] { kind, row.Encoding, row.Text };

	public static string RowName (System.Reflection.MethodInfo method, object[] row) =>
		$"{method.Name} ({string.Join (", ", row)})";

	/// <summary>
	/// The encoding a v2.3 tag writes for a frame that asks for <paramref name="encoding"/>: that one when v2.3 defines
	/// it, otherwise ISO-8859-1 when the text fits and UTF-16 with a BOM when it does not.
	/// </summary>
	static TextEncodingType V23Encoding (TextEncodingType encoding, Text text) =>
		encoding == TextEncodingType.Utf16WithBom || (encoding == TextEncodingType.Latin1 && text != Text.Wide) ? encoding
		: text == Text.Wide ? TextEncodingType.Utf16WithBom : TextEncodingType.Latin1;

	/// <summary>
	/// The encoding a tag of <paramref name="version"/> writes for a frame that asks for <paramref name="encoding"/>. A
	/// frame never writes text its encoding cannot hold (#262): ISO-8859-1 with text outside it becomes UTF-16 with a
	/// BOM in v2.3 and UTF-8 in v2.4.
	/// </summary>
	static TextEncodingType ExpectedEncoding (TextEncodingType encoding, Id3v2Version version, Text text) =>
		version != Id3v2Version.V24 ? V23Encoding (encoding, text)
		: encoding == TextEncodingType.Latin1 && text == Text.Wide ? TextEncodingType.Utf8 : encoding;

	// A frame a caller builds with its own encoding and adds to the tag: v2.4 writes that encoding, v2.3 one it defines.
	[TestMethod]
	[DynamicData (nameof (AddedMatrix), DynamicDataDisplayName = nameof (RowName))]
	public void Render_FrameWithChosenEncoding_WritesEncodingTheVersionDefinesAndReadsBack (Framed kind, Id3v2Version version, TextEncodingType encoding, Text text)
	{
		var value = Sample (text);
		var tag = new Id3v2Tag (version);
		Assert.IsTrue (TryAdd (tag, kind.Create (value, encoding)));

		var rendered = tag.Render ().ToArray ();

		var expected = ExpectedEncoding (encoding, version, text);
		Assert.IsNotEmpty (EncodingBytes (rendered));
		foreach (var (id, written) in EncodingBytes (rendered))
			Assert.AreEqual ((byte)expected, written, $"{id} encoding byte");
		Assert.AreEqual (kind.Expected (value), kind.Get (Id3v2Tag.Read (rendered).Tag!), "fresh read");
	}

	// A frame read from a v2.3 or v2.2 tag in an encoding v2.3 does not define (as this library wrote before #255) is
	// written back in one it does, with the same text. A frame in an encoding v2.3 defines keeps its bytes.
	[TestMethod]
	[DynamicData (nameof (ReadMatrix), DynamicDataDisplayName = nameof (RowName))]
	public void Render_UnchangedFrameReadFromV23_WritesEncodingTheVersionDefines (Framed kind, TextEncodingType encoding, Text text)
	{
		var value = Sample (text);
		var (id, body) = Body (kind.Create (value, encoding));
		var original = Id3v2Tag.Read ([.. TestBuilders.Id3v2.CreateHeader (3, (uint)(10 + body.Length)), .. TestBuilders.Id3v2.CreateFrame (id, body, 3)]).Tag!;
		var read = kind.Get (original);

		var rendered = original.Render ().ToArray ();

		// A v2.3 tag writes a TIPL's pairs into its one IPLS (#263), with the same body.
		var written = WrittenFrames (rendered).Single (f => f.Id == (id == "TIPL" ? "IPLS" : id)).Body;
		var expected = V23Encoding (encoding, text);
		Assert.AreEqual ((byte)expected, written[0], $"{id} encoding byte");
		if (expected == encoding)
			CollectionAssert.AreEqual (body, written, "a frame in an encoding v2.3 defines keeps its bytes");
		Assert.AreEqual (read, kind.Get (Id3v2Tag.Read (rendered).Tag!), "fresh read");
	}

	const string W = "\u65E5";

	/// <summary>
	/// Frames with several strings where one alone is outside ISO-8859-1, each a frame, what a fresh read gives, and
	/// what it should give. The encoding byte covers every string in the frame, so that one string makes it UTF-16.
	/// </summary>
	public static IEnumerable<object[]> OneWideString => new (string Name, Action<Id3v2Tag> Add, Func<Id3v2Tag, string?> Get, string Expected)[] {
		("TPE1 second value", t => t.Performers = ["a", W], t => string.Join ("|", t.Performers), "a/" + W),
		("TXXX description", t => t.SetUserText (W, "v"), t => t.GetUserText (W), "v"),
		("TXXX value", t => t.SetUserText ("d", W), t => t.GetUserText ("d"), W),
		("TXXX second value", t => t.SetCustomField ("d", "a", W), t => string.Join ("|", t.GetCustomField ("d")), "a|" + W),
		("COMM description", t => t.AddComment (new CommentFrame ("t", "eng", W)), t => t.Comments[0].Description + "=" + t.Comments[0].Text, W + "=t"),
		("COMM text", t => t.AddComment (new CommentFrame (W, "eng", "d")), t => t.Comments[0].Description + "=" + t.Comments[0].Text, "d=" + W),
		("USLT description", t => t.AddLyrics (new LyricsFrame ("t", "eng", W)), t => t.LyricsFrames[0].Description + "=" + t.LyricsFrames[0].Text, W + "=t"),
		("USLT text", t => t.AddLyrics (new LyricsFrame (W, "eng", "d")), t => t.LyricsFrames[0].Description + "=" + t.LyricsFrames[0].Text, "d=" + W),
		("GEOB file name", t => t.AddGeneralObject (new GeneralObjectFrame ("x/y", W, "d", new BinaryData ([1]))), t => t.GetGeneralObject ()!.FileName + "=" + t.GetGeneralObject ()!.Description, W + "=d"),
		("GEOB description", t => t.AddGeneralObject (new GeneralObjectFrame ("x/y", "f", W, new BinaryData ([1]))), t => t.GetGeneralObject ()!.FileName + "=" + t.GetGeneralObject ()!.Description, "f=" + W),
		("SYLT description", t => t.AddSyncLyrics (SyncLyrics (W, "a", "b")), DescribeSyncLyrics, W + "=a|b"),
		("SYLT first item", t => t.AddSyncLyrics (SyncLyrics ("d", W, "b")), DescribeSyncLyrics, "d=" + W + "|b"),
		("SYLT last item", t => t.AddSyncLyrics (SyncLyrics ("d", "a", W)), DescribeSyncLyrics, "d=a|" + W),
		("TIPL role", t => t.AddInvolvedPeopleFrame (People ((W, "p"))), DescribePeople, W + "=p"),
		("TIPL person", t => t.AddInvolvedPeopleFrame (People (("r", W))), DescribePeople, "r=" + W),
		("TIPL last person", t => t.AddInvolvedPeopleFrame (People (("r", "p"), ("s", W))), DescribePeople, "r=p|s=" + W),
	}.Select (c => new object[] { c.Name, c.Add, c.Get, c.Expected });

	static SyncLyricsFrame SyncLyrics (string description, params string[] items)
	{
		var frame = new SyncLyricsFrame { Description = description };
		for (var i = 0; i < items.Length; i++)
			frame.AddSyncItem (items[i], (uint)(1000 * (i + 1)));
		return frame;
	}

	static string? DescribeSyncLyrics (Id3v2Tag tag) =>
		tag.GetSyncLyrics () is { } f ? f.Description + "=" + string.Join ("|", f.SyncItems.Select (i => i.Text)) : null;

	static InvolvedPeopleFrame People (params (string Role, string Person)[] pairs)
	{
		var frame = new InvolvedPeopleFrame (InvolvedPeopleFrameType.InvolvedPeople);
		foreach (var (role, person) in pairs)
			frame.Add (role, person);
		return frame;
	}

	static string? DescribePeople (Id3v2Tag tag) =>
		tag.InvolvedPeopleFrames is [var f] ? string.Join ("|", f.Pairs.Select (p => p.Role + "=" + p.Person)) : null;

	[TestMethod]
	[DynamicData (nameof (OneWideString))]
	public void Render_V23FrameWithOneStringOutsideLatin1_WritesUtf16 (string name, Action<Id3v2Tag> add, Func<Id3v2Tag, string?> get, string expected)
	{
		var tag = new Id3v2Tag (Id3v2Version.V23);
		add (tag);

		var rendered = tag.Render ().ToArray ();

		var encodings = EncodingBytes (rendered);
		Assert.HasCount (1, encodings, name);
		Assert.AreEqual ((byte)TextEncodingType.Utf16WithBom, encodings[0].Encoding, name);
		Assert.AreEqual (expected, get (Id3v2Tag.Read (rendered).Tag!), name);
	}

	/// <summary>
	/// Each public property that sets a frame's text or encoding after the frame exists, applied to a frame read in
	/// ISO-8859-1, with text ISO-8859-1 cannot hold (#262).
	/// </summary>
	public static IEnumerable<object[]> EditRows => new (string Name, Func<string, TextEncodingType, object> Create, Action<object> Edit)[] {
		("TextFrame.Text", (s, e) => new TextFrame ("TIT2", s, e), f => ((TextFrame)f).Text = W),
		("UserTextFrame.Description", (s, e) => new UserTextFrame (s, s, e), f => ((UserTextFrame)f).Description = W),
		("UserTextFrame.Value", (s, e) => new UserTextFrame (s, s, e), f => ((UserTextFrame)f).Value = W),
		("CommentFrame.Text", (s, e) => new CommentFrame (s, "eng", s, e), f => ((CommentFrame)f).Text = W),
		("CommentFrame.Description", (s, e) => new CommentFrame (s, "eng", s, e), f => ((CommentFrame)f).Description = W),
		("LyricsFrame.Text", (s, e) => new LyricsFrame (s, "eng", s, e), f => ((LyricsFrame)f).Text = W),
		("LyricsFrame.Description", (s, e) => new LyricsFrame (s, "eng", s, e), f => ((LyricsFrame)f).Description = W),
		("UserUrlFrame.Description", (s, e) => new UserUrlFrame ("http://a.b/", s, e), f => ((UserUrlFrame)f).Description = W),
		("GeneralObjectFrame.FileName", (s, e) => new GeneralObjectFrame ("x/y", s, s, new BinaryData ([1]), e), f => ((GeneralObjectFrame)f).FileName = W),
		("GeneralObjectFrame.Description", (s, e) => new GeneralObjectFrame ("x/y", s, s, new BinaryData ([1]), e), f => ((GeneralObjectFrame)f).Description = W),
		("SyncLyricsFrame.Description", CreateSyncLyrics, f => ((SyncLyricsFrame)f).Description = W),
		("SyncLyricsFrame.AddSyncItem", CreateSyncLyrics, f => ((SyncLyricsFrame)f).AddSyncItem (W, 3000)),
		("InvolvedPeopleFrame.Add", CreateInvolvedPeople, f => ((InvolvedPeopleFrame)f).Add ("r", W)),
		("InvolvedPeopleFrame.Set", CreateInvolvedPeople, f => ((InvolvedPeopleFrame)f).Set ("Cover", W)),
		("CommentFrame.Encoding", (s, e) => new CommentFrame (W, "eng", s, TextEncodingType.Utf8), f => ((CommentFrame)f).Encoding = TextEncodingType.Latin1),
		("TextFrame.Encoding", (s, e) => new TextFrame ("TIT2", W, TextEncodingType.Utf8), f => ((TextFrame)f).Encoding = TextEncodingType.Latin1),
	}.SelectMany (r => new[] { Id3v2Version.V23, Id3v2Version.V24 }.Select (v => new object[] { r.Name, r.Create, r.Edit, v }));

	/// <summary>A tag of <paramref name="version"/> holding the frame, read from its bytes, and that frame as read.</summary>
	static (Id3v2Tag Tag, object Frame) ReadBack (object frame, Id3v2Version version)
	{
		var (id, body) = Body (frame);
		var tag = Id3v2Tag.Read ([.. TestBuilders.Id3v2.CreateHeader ((byte)version, (uint)(10 + body.Length)), .. TestBuilders.Id3v2.CreateFrame (id, body, (byte)version)]).Tag!;
		object read = frame switch {
			TextFrame => tag.Frames[0],
			UserTextFrame => tag.UserTextFrames[0],
			CommentFrame => tag.Comments[0],
			LyricsFrame => tag.LyricsFrames[0],
			UserUrlFrame => tag.UserUrlFrames[0],
			GeneralObjectFrame => tag.GeneralObjectFrames[0],
			SyncLyricsFrame => tag.SyncLyricsFrames[0],
			_ => tag.InvolvedPeopleFrames[0],
		};
		return (tag, read);
	}

	// A frame read in ISO-8859-1 and then given text ISO-8859-1 cannot hold is written in UTF-16 with a BOM in v2.3 and
	// UTF-8 in v2.4, never as '?' (#262); what the edit set reads back.
	[TestMethod]
	[DynamicData (nameof (EditRows), DynamicDataDisplayName = nameof (RowName))]
	public void Render_FrameEditedToTextLatin1CannotHold_WritesAnEncodingThatHoldsIt (string name, Func<string, TextEncodingType, object> create, Action<object> edit, Id3v2Version version)
	{
		var (tag, frame) = ReadBack (create ("Cover", TextEncodingType.Latin1), version);
		edit (frame);
		var expected = Describe (frame);
		Assert.Contains (W, expected, name);

		var rendered = tag.Render ().ToArray ();

		var encodings = EncodingBytes (rendered);
		Assert.HasCount (1, encodings, name);
		Assert.AreEqual ((byte)(version == Id3v2Version.V24 ? TextEncodingType.Utf8 : TextEncodingType.Utf16WithBom), encodings[0].Encoding, name);
		Assert.AreEqual (expected, Describe (ReadBack (frame, version).Frame), name + " (the frame's own render)");
		var again = Id3v2Tag.Read (rendered).Tag!;
		Assert.AreEqual (expected, Describe (ReadBack (Frame (again, frame), version).Frame), name + " (fresh read)");
	}

	/// <summary>Every string a frame holds, in order.</summary>
	static string Describe (object frame) => frame switch {
		TextFrame f => f.Text,
		UserTextFrame f => f.Description + "=" + f.Value,
		CommentFrame f => f.Description + "=" + f.Text,
		LyricsFrame f => f.Description + "=" + f.Text,
		UserUrlFrame f => f.Description + "=" + f.Url,
		GeneralObjectFrame f => f.FileName + "=" + f.Description,
		SyncLyricsFrame f => f.Description + "=" + string.Join ("|", f.SyncItems.Select (i => i.Text)),
		InvolvedPeopleFrame f => string.Join ("|", f.Pairs.Select (p => p.Role + "=" + p.Person)),
		_ => throw new ArgumentException (frame.GetType ().Name),
	};

	/// <summary>The frame of <paramref name="like"/>'s kind in <paramref name="tag"/>.</summary>
	static object Frame (Id3v2Tag tag, object like) => like switch {
		TextFrame => tag.Frames[0],
		UserTextFrame => tag.UserTextFrames[0],
		CommentFrame => tag.Comments[0],
		LyricsFrame => tag.LyricsFrames[0],
		UserUrlFrame => tag.UserUrlFrames[0],
		GeneralObjectFrame => tag.GeneralObjectFrames[0],
		SyncLyricsFrame => tag.SyncLyricsFrames[0],
		_ => tag.InvolvedPeopleFrames[0],
	};

	// A frame's own RenderContent (), outside a tag, writes text ISO-8859-1 cannot hold in UTF-8 (#262), as a v2.4 tag
	// does; the picture's description too.
	[TestMethod]
	public void RenderContent_Latin1FrameWithWideText_WritesUtf8 ()
	{
		foreach (var kind in FrameKinds) {
			var (id, body) = Body (kind.Create (W, TextEncodingType.Latin1));
			Assert.AreEqual ((byte)TextEncodingType.Utf8, body[0], id);
			var tag = Id3v2Tag.Read ([.. TestBuilders.Id3v2.CreateHeader (4, (uint)(10 + body.Length)), .. TestBuilders.Id3v2.CreateFrame (id, body, 4)]).Tag!;
			Assert.AreEqual (kind.Expected (W), kind.Get (tag), id);
		}
	}

	// A CHAP or CTOC rendered on its own, outside a tag, embeds its title as ID3v2.4 does: in UTF-8.
	[TestMethod]
	public void RenderContent_ChapterAndTableOfContentsOnTheirOwn_EmbedUtf8Title ()
	{
		var chapter = new ChapterFrame ("ch1", 0, 1000) { Title = "Intro" }.RenderContent ().ToArray ();
		var toc = new TableOfContentsFrame ("toc") { Title = "Intro" }.RenderContent ().ToArray ();

		foreach (var body in new[] { chapter, toc }) {
			var at = body.AsSpan ().IndexOf ("TIT2"u8);
			Assert.AreEqual ((byte)TextEncodingType.Utf8, body[at + 10]);
		}
	}

	// The description of a v2.3 picture written in UTF-16 starts with a BOM (ID3v2.3 §3.3), which APIC writes itself.
	[TestMethod]
	public void Render_V23PictureWithWideDescription_WritesBomBeforeDescription ()
	{
		var tag = new Id3v2Tag (Id3v2Version.V23);
		tag.AddPicture (new PictureFrame ("image/jpeg", PictureType.FrontCover, W, Jpeg));

		var body = WrittenFrames (tag.Render ().ToArray ()).Single (f => f.Id == "APIC").Body;

		byte[] expected = [0x01, .. "image/jpeg"u8, 0, 0x03, 0xFF, 0xFE, .. System.Text.Encoding.Unicode.GetBytes (W), 0, 0, .. Jpeg];
		CollectionAssert.AreEqual (expected, body);
	}

	// An involved-people frame with no pairs still has an encoding byte, one v2.3 defines.
	[TestMethod]
	public void Render_V23EmptyInvolvedPeopleFrame_WritesLatin1EncodingByte ()
	{
		var tag = new Id3v2Tag (Id3v2Version.V23);
		tag.AddInvolvedPeopleFrame (new InvolvedPeopleFrame (InvolvedPeopleFrameType.InvolvedPeople));

		var encodings = EncodingBytes (tag.Render ().ToArray ());

		Assert.HasCount (1, encodings);
		Assert.AreEqual ((byte)TextEncodingType.Latin1, encodings[0].Encoding);
	}

	// A v2.3 picture in UTF-8 or UTF-16BE, as this library wrote one before #255, reads, and a save, from any entry
	// point, writes it in an encoding v2.3 defines, with the same description and picture data.
	public static IEnumerable<object[]> RecoveryRows =>
		from encoding in new[] { TextEncodingType.Utf8, TextEncodingType.Utf16BE }
		from text in Enum.GetValues<Text> ()
		from entry in Enum.GetValues<Entry> ()
		where entry != Entry.TagRender
		select new object[] { encoding, text, entry };

	[TestMethod]
	[DynamicData (nameof (RecoveryRows), DynamicDataDisplayName = nameof (RowName))]
	public async Task Save_V23PictureInUndefinedEncoding_ReadsAndIsRewritten (TextEncodingType encoding, Text text, Entry entry)
	{
		var value = Sample (text);
		var apic = new PictureFrame ("image/jpeg", PictureType.FrontCover, value, Jpeg, encoding).RenderContent ().ToArray ();
		Assert.AreEqual ((byte)encoding, apic[0]);
		byte[] tag = [.. TestBuilders.Id3v2.CreateHeader (3, (uint)(10 + apic.Length)), .. TestBuilders.Id3v2.CreateFrame ("APIC", apic, 3)];
		var source = Mp3File.Read ([.. tag, .. new byte[256]]).File!;
		Assert.AreEqual (value, DescribePicture (source.Id3v2Tag!), "read of the stored frame");

		var (written, reread) = await SaveAsync ([.. tag, .. new byte[256]], entry, _ => { });

		var body = WrittenFrames (written).Single (f => f.Id == "APIC").Body;
		Assert.AreEqual ((byte)(text == Text.Wide ? TextEncodingType.Utf16WithBom : TextEncodingType.Latin1), body[0]);
		Assert.AreEqual (value, DescribePicture (reread));
		CollectionAssert.AreEqual (Jpeg, reread.Pictures[0].PictureData.ToArray ());
	}

	/// <summary>
	/// Saves an MP3 whose tag is <paramref name="version"/> after <paramref name="edit"/>, through
	/// <paramref name="entry"/>, and returns the ID3v2 tag bytes written and a fresh read of them.
	/// </summary>
	static async Task<(byte[] Written, Id3v2Tag Reread)> SaveAsync (Id3v2Version version, Entry entry, Action<Id3v2Tag> edit)
	{
		if (entry == Entry.TagRender) {
			var tag = new Id3v2Tag (version);
			edit (tag);
			var rendered = tag.Render ().ToArray ();
			return (rendered, Id3v2Tag.Read (rendered).Tag!);
		}

		var original = Mp3 (version);
		Assert.AreEqual ((int)version, Mp3File.Read (original).File!.Id3v2Tag!.Version, "source tag version");
		return await SaveAsync (original, entry, edit);
	}

	/// <summary>Reads the MP3 <paramref name="original"/>, edits its ID3v2 tag and saves it through <paramref name="entry"/>.</summary>
	static async Task<(byte[] Written, Id3v2Tag Reread)> SaveAsync (byte[] original, Entry entry, Action<Id3v2Tag> edit)
	{
		var files = new MockFileSystem ();
		files.AddFile ("/in.mp3", original);
		var file = Mp3File.ReadFromFile ("/in.mp3", files).File!;
		edit (file.Id3v2Tag!);

		byte[] saved;
		switch (entry) {
			case Entry.SpanRender:
				saved = file.Render (original).ToArray ();
				break;
			case Entry.InPlace:
				Assert.IsTrue (file.SaveToFile (files).IsSuccess);
				saved = files.ReadAllBytes ("/in.mp3");
				break;
			case Entry.AsyncInPlace:
				Assert.IsTrue ((await file.SaveToFileAsync (files)).IsSuccess);
				saved = files.ReadAllBytes ("/in.mp3");
				break;
			default:
				var result = entry switch {
					Entry.PathWithData => file.SaveToFile ("/out.mp3", original, files),
					Entry.Path => file.SaveToFile ("/out.mp3", files),
					Entry.AsyncPathWithData => await file.SaveToFileAsync ("/out.mp3", original, files),
					_ => await file.SaveToFileAsync ("/out.mp3", files),
				};
				Assert.IsTrue (result.IsSuccess, result.Error);
				saved = files.ReadAllBytes ("/out.mp3");
				break;
		}

		var reread = Mp3File.Read (saved);
		Assert.IsTrue (reread.IsSuccess, reread.Error);
		var size = Id3v2Header.Read (saved).Header.TotalSize;
		return (saved[..(int)size], reread.File!.Id3v2Tag!);
	}

	/// <summary>An MP3 holding an ID3v2 tag of <paramref name="version"/> with no frames, only padding, and some audio bytes.</summary>
	static byte[] Mp3 (Id3v2Version version) =>
		[.. TestBuilders.Id3v2.CreateTagWithPadding ((byte)version, 64), .. new byte[256]];

	/// <summary>The encoding byte of every frame in a rendered tag that has one (<see cref="WrittenFrames"/>).</summary>
	static List<(string Id, byte Encoding)> EncodingBytes (byte[] tag) =>
		[.. WrittenFrames (tag).Where (f => HasEncodingByte (f.Id)).Select (f => (f.Id, f.Body[0]))];

	/// <summary>
	/// Every frame in a rendered v2.3 or v2.4 tag, as its ID and body, with the sub-frames of a CHAP or CTOC (ID3v2
	/// Chapter Frame Addendum §3.1, §3.2) right after it. The tags this library renders have no unsynchronisation, no
	/// extended header and no frame flags.
	/// </summary>
	internal static List<(string Id, byte[] Body)> WrittenFrames (byte[] tag)
	{
		var found = new List<(string, byte[])> ();
		var end = 10 + (int)Id3v2Header.Read (tag).Header.TagSize;
		Walk (tag.AsSpan (10, end - 10), tag[3] == 4, found);
		return found;
	}

	static void Walk (ReadOnlySpan<byte> frames, bool syncSafe, List<(string, byte[])> found)
	{
		var offset = 0;
		while (offset + 10 <= frames.Length && frames[offset] != 0) {
			var id = System.Text.Encoding.ASCII.GetString (frames.Slice (offset, 4));
			var s = frames.Slice (offset + 4, 4);
			var size = syncSafe
				? Syncsafe.Read (s)
				: (s[0] << 24) | (s[1] << 16) | (s[2] << 8) | s[3];
			var body = frames.Slice (offset + 10, size);
			found.Add ((id, body.ToArray ()));
			if (id == "CHAP")
				Walk (body.Slice (body.IndexOf ((byte)0) + 1 + 16), syncSafe, found);
			else if (id == "CTOC")
				Walk (AfterChildIds (body), syncSafe, found);
			offset += 10 + size;
		}
	}

	// CTOC: element ID, NUL, flags, entry count, then that many NUL-terminated child IDs.
	static ReadOnlySpan<byte> AfterChildIds (ReadOnlySpan<byte> body)
	{
		var offset = body.IndexOf ((byte)0) + 1;
		var count = body[offset + 1];
		offset += 2;
		for (var i = 0; i < count; i++)
			offset += body.Slice (offset).IndexOf ((byte)0) + 1;
		return body.Slice (offset);
	}
}
