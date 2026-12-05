// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Aac;
using TagLibSharp2.Core;
using TagLibSharp2.Id3;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Mpeg;
using TagLibSharp2.Tests.Aac;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.Tests.Mpeg;
using static TagLibSharp2.Tests.Core.SpanSaveKit;

namespace TagLibSharp2.Tests.Id3;

/// <summary>
/// ID3v1 text is Latin-1. A value it cannot hold, that no other tag of the file holds, fails every save and writes
/// nothing, as a WAV INFO value does (#209); it is never written as '?'. A value an ID3v2 tag holds too is not lost,
/// so ID3v1 keeps its short Latin-1 copy and the save goes ahead. MP3, AAC and MPEG-PS carry ID3v1.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class Id3v1TextTests
{
	const string NotLatin1 = "新标题 Ünï";

	static readonly string[] Formats = [".mp3", ".aac", ".mpg"];
	static readonly string[] Fields = ["Title", "Artist", "Album", "Comment", "Year"];
	static readonly string[] Saves = ["span", "span-async", "path", "path-async", "source", "source-async", "render"];

	static byte[] Audio (string format) => format switch {
		".mp3" => AacTestBuilder.Mp3Frames (100),
		".aac" => AacTestBuilder.Adts (8),
		_ => MpegPsTestBuilder.ProgramStream (new MpegPsTestBuilder.Options { VideoFrames = 1, AudioFrames = 0, AudioKind = MpegPsTestBuilder.Audio.None }),
	};

	static byte[] Id3v1Only (string format) => [.. Audio (format), .. TestBuilders.Id3v1.CreateTag (title: "Old")];

	static Id3v2Tag? Id3v2Of (IMediaFile file) => file switch {
		Mp3File f => f.Id3v2Tag,
		AacFile f => f.Id3v2Tag,
		MpegPsFile f => f.Id3v2Tag,
		_ => throw new ArgumentException (file.GetType ().Name, nameof (file)),
	};

	static Id3v1Tag? Id3v1Of (IMediaFile file) => file switch {
		Mp3File f => f.Id3v1Tag,
		AacFile f => f.Id3v1Tag,
		MpegPsFile f => f.Id3v1Tag,
		_ => throw new ArgumentException (file.GetType ().Name, nameof (file)),
	};

	static Task<FileWriteResult> Save (IMediaFile file, string save, string format, byte[] original, MockFileSystem files) => save switch {
		"span" => SaveSpan (file, "/in" + format, original, true, files),
		"span-async" => SaveSpan (file, "/in" + format, original, false, files),
		"path" => SavePath (file, "/in" + format, true, files),
		"path-async" => SavePath (file, "/in" + format, false, files),
		"source" => SavePath (file, null, true, files),
		_ => SavePath (file, null, false, files),
	};

	static byte[] Render (IMediaFile file, byte[] original) => (file switch {
		Mp3File f => f.Render (original),
		AacFile f => f.Render (original),
		MpegPsFile f => f.Render (original),
		_ => throw new ArgumentException (file.GetType ().Name, nameof (file)),
	}).ToArray ();

	public static IEnumerable<object[]> FormatsFieldsAndSaves =>
		from format in Formats from name in Fields from save in Saves select new object[] { format, name, save };

	[TestMethod]
	[DynamicData (nameof (FormatsFieldsAndSaves))]
	public async Task TextID3v1CannotHold_OnAFileWithOnlyID3v1_FailsEverySave_AndWritesNothing (string format, string field, string save)
	{
		var original = Id3v1Only (format);
		var files = new MockFileSystem ();
		var file = Open (format, "path", original, files);
		Assert.IsNull (Id3v2Of (file), "the fixture has only ID3v1");

		typeof (Tag).GetProperty (field)!.SetValue (file.Tag, NotLatin1);

		if (save == "render") {
			var thrown = Assert.ThrowsExactly<InvalidOperationException> (() => Render (file, original));
			StringAssert.Contains (thrown.Message, field);
			StringAssert.Contains (thrown.Message, "Latin-1");
			return;
		}

		var result = await Save (file, save, format, original, files);

		Assert.IsFalse (result.IsSuccess, "the save reported success");
		StringAssert.Contains (result.Error, field);
		StringAssert.Contains (result.Error, "Latin-1");
		CollectionAssert.AreEqual (original, files.ReadAllBytes ("/in" + format), "the save wrote the file");
	}

	// Through the file's Tag a value reaches ID3v2 too, which holds it; ID3v1 keeps its Latin-1 copy, as before.
	[TestMethod]
	[DataRow (".mp3")]
	[DataRow (".aac")]
	[DataRow (".mpg")]
	public void TextAnID3v2TagHoldsToo_Saves (string format)
	{
		byte[] original = [.. new Id3v2Tag { Title = "Old" }.Render ().Span, .. Id3v1Only (format)];
		var file = Open (format, "data", original, new MockFileSystem ());

		file.Tag!.Title = NotLatin1;

		var saved = MediaFile.ReadFromData (Render (file, original), "a" + format);
		Assert.AreEqual (NotLatin1, Id3v2Of ((IMediaFile)saved.File!)!.Title);
		Assert.AreEqual ("??? Ünï", Id3v1Of ((IMediaFile)saved.File!)!.Title);
	}

	// ID3v1 pads a field with spaces or NULs, so it stores a value without its trailing ones; the ID3v2 tag still holds
	// the whole value, so the ID3v1 copy loses nothing it alone would hold. (A trailing NUL is no row: ID3v2 drops it
	// too, so the two values already agree.)
	[TestMethod]
	[DataRow (".mp3", " ")]
	[DataRow (".aac", " ")]
	[DataRow (".mpg", " ")]
	public void TextWithTrailingPaddingAnID3v2TagHolds_Saves (string format, string padding)
	{
		byte[] original = [.. new Id3v2Tag { Title = "Old" }.Render ().Span, .. Id3v1Only (format)];
		var files = new MockFileSystem ();
		var file = Open (format, "path", original, files);

		file.Tag!.Title = NotLatin1 + padding;

		var result = SavePath (file, null, true, files).GetAwaiter ().GetResult ();
		Assert.IsTrue (result.IsSuccess, result.Error);
		var saved = MediaFile.ReadFromData (files.ReadAllBytes ("/in" + format), "a" + format);
		Assert.AreEqual ("??? Ünï", Id3v1Of ((IMediaFile)saved.File!)!.Title);
	}

	// Every write through the file's Tag reaches the ID3v2 tag, which holds the value whole, so no such write refuses the
	// save, whatever ID3v1 keeps of it: its first performer, a value cut to the 30-byte field, or a value without its
	// trailing spaces. One row per view write, ID3v2 version and carrier.
	static readonly int[] Versions = [3, 4];
	static readonly string[] ViewWriteNames = [
		"title", "title-padded", "title-long", "album", "comment", "performers-first", "performers-second", "performers-slash",
		"performers-first-padded", "performers-slash-padded", "artist"];

	public static IEnumerable<object[]> ViewWrites () =>
		from format in Formats
		from version in Versions
		from write in ViewWriteNames
		select new object[] { format, version, write };

	[TestMethod]
	[DynamicData (nameof (ViewWrites))]
	public void AWriteThroughTheTag_ThatID3v2Holds_Saves (string format, int version, string write)
	{
		var v2 = new Id3v2Tag (version == 3 ? Id3v2Version.V23 : Id3v2Version.V24) { Title = "Old" };
		byte[] original = [.. v2.Render ().Span, .. Id3v1Only (format)];
		var files = new MockFileSystem ();
		var file = Open (format, "path", original, files);
		var tag = file.Tag!;
		var longValue = string.Concat (Enumerable.Repeat (NotLatin1, 5));

		var held = write switch {
			"title" => Set (() => tag.Title = NotLatin1, t => t.Title == NotLatin1),
			"title-padded" => Set (() => tag.Title = NotLatin1 + " ", t => t.Title == NotLatin1 + " "),
			"title-long" => Set (() => tag.Title = longValue, t => t.Title == longValue),
			"album" => Set (() => tag.Album = NotLatin1, t => t.Album == NotLatin1),
			"comment" => Set (() => tag.Comment = NotLatin1, t => t.Comment == NotLatin1),
			"artist" => Set (() => tag.Artist = NotLatin1, t => t.Artist == NotLatin1),
			"performers-first" => Set (() => tag.Performers = [NotLatin1, "Bob"], t => t.Performers.Contains (NotLatin1) || t.Artist!.Contains (NotLatin1, StringComparison.Ordinal)),
			"performers-slash" => Set (() => tag.Performers = ["日本語/東京", "Bob"], t => t.Performers.Contains ("日本語/東京") || t.Artist!.StartsWith ("日本語/東京/", StringComparison.Ordinal)),
			// ID3v1 stores a name without its trailing spaces, as it stores any field.
			"performers-first-padded" => Set (() => tag.Performers = [NotLatin1 + " ", "Bob"], t => t.Performers.Contains (NotLatin1 + " ") || t.Artist!.StartsWith (NotLatin1 + " /", StringComparison.Ordinal)),
			"performers-slash-padded" => Set (() => tag.Performers = ["日本語/東京 ", "Bob"], t => t.Performers.Contains ("日本語/東京 ") || t.Artist!.StartsWith ("日本語/東京 /", StringComparison.Ordinal)),
			_ => Set (() => tag.Performers = ["Bob", NotLatin1], t => t.Performers.Contains (NotLatin1) || t.Artist!.Contains (NotLatin1, StringComparison.Ordinal)),
		};

		var result = SavePath (file, null, true, files).GetAwaiter ().GetResult ();

		Assert.IsTrue (result.IsSuccess, result.Error);
		var saved = (IMediaFile)MediaFile.ReadFromData (files.ReadAllBytes ("/in" + format), "a" + format).File!;
		Assert.IsTrue (held (Id3v2Of (saved)!), "the ID3v2 tag holds the value");
	}

	static Func<Id3v2Tag, bool> Set (Action write, Func<Id3v2Tag, bool> holds)
	{
		write ();
		return holds;
	}

	// Which ID3v1 values the ID3v2 tag beside them holds, so a save may write them as '?', decided from the ID3v2 field's
	// meaning (ID3v2.3.0 and ID3v2.4.0 §4.2), not from its text: Title, Album and Comment hold one value, which must be
	// the same; TPE1 is a list of names, joined with "/" in ID3v2.3 and with NUL in ID3v2.4, and ID3v1's Artist is held
	// when it is one of the names, or in ID3v2.3 a run of them joined with "/" (a name holding "/", as a Performers
	// write gives ID3v1 the first). Every other value is ID3v1's alone, and its save is refused with the file unchanged.
	// "X" stands for text Latin-1 cannot hold; "|" separates the names of a Performers list. A name is held as ID3v1 stores
	// a field, without trailing spaces; a name that only starts or ends with the value is another name.
	const string Wide = "新标题";
	static readonly string[] SingleValues = ["X", "Live/X", "X/Band", "Live/X/Band", "X X"];
	static readonly string[] PerformerLists = ["X", "Live|X", "X|Band", "X/Band", "Live|X/Band|Solo", "A|X |B", "A|XZ|B", "A|ZX|B"];
	static readonly string[] Id3v1Values = ["X", "Live/X", "X/Band", "Live/X/Band", "X/Band/Solo"];
	static readonly string[] HeldFields = ["Title", "Album", "Comment", "Artist"];

	public static IEnumerable<object[]> HeldMatrix () =>
		from format in Formats
		from version in Versions
		from field in HeldFields
		from held in field == "Artist" ? PerformerLists : SingleValues
		from value in Id3v1Values
		select new object[] { format, version, field, held, value };

	static string Expand (string shape) => shape.Replace ("X", Wide, StringComparison.Ordinal);

	// The model: what the ID3v2 field holds as the specification reads it, and whether that holds the ID3v1 value.
	static bool HeldBySpecification (string field, int version, string held, string value)
	{
		if (field != "Artist")
			return held == value;
		var names = held.Split ('|');
		if (version == 3)
			names = string.Join ("/", names).Split ('/');
		names = [.. names.Select (name => name.TrimEnd (' '))];
		if (names.Contains (value))
			return true;
		var parts = value.Split ('/');
		return version == 3 && Enumerable.Range (0, Math.Max (0, names.Length - parts.Length + 1))
			.Any (at => names.Skip (at).Take (parts.Length).SequenceEqual (parts));
	}

	[TestMethod]
	[DynamicData (nameof (HeldMatrix))]
	public void Id3v1Text_RefusedExactlyWhenTheID3v2FieldDoesNotHoldIt (string format, int version, string field, string held, string value)
	{
		var v2 = new Id3v2Tag (version == 3 ? Id3v2Version.V23 : Id3v2Version.V24);
		if (field == "Artist")
			v2.Performers = [.. held.Split ('|').Select (Expand)];
		else
			typeof (Tag).GetProperty (field)!.SetValue (v2, Expand (held));
		byte[] original = [.. v2.Render ().Span, .. Id3v1Only (format)];
		var files = new MockFileSystem ();
		var file = Open (format, "path", original, files);
		typeof (Tag).GetProperty (field)!.SetValue (Id3v1Of (file), Expand (value));

		var result = SavePath (file, null, true, files).GetAwaiter ().GetResult ();

		if (HeldBySpecification (field, version, held, value)) {
			Assert.IsTrue (result.IsSuccess, result.Error);
			var saved = (IMediaFile)MediaFile.ReadFromData (files.ReadAllBytes ("/in" + format), "a" + format).File!;
			Assert.AreEqual (value.Replace ("X", "???", StringComparison.Ordinal), typeof (Tag).GetProperty (field)!.GetValue (Id3v1Of (saved)));
		} else {
			Assert.IsFalse (result.IsSuccess, "a value only ID3v1 holds was saved");
			StringAssert.Contains (result.Error, field);
			CollectionAssert.AreEqual (original, files.ReadAllBytes ("/in" + format), "the refused save wrote the file");
		}
	}

	// ID3v1 writes the first 30 characters of a field (Comment 28 beside a track, Year 4), so only those can become '?':
	// a value whose wider characters fall past the field is cut, not refused, as a value too long always is.
	[TestMethod]
	[DataRow (".mp3", "Year", "2024年", true)]
	[DataRow (".mp3", "Year", "年2024", false)]
	[DataRow (".mp3", "Title", "123456789012345678901234567890年", true)]
	[DataRow (".mp3", "Title", "12345678901234567890123456789年", false)]
	[DataRow (".aac", "Year", "2024年", true)]
	[DataRow (".mpg", "Year", "2024年", true)]
	public void Id3v1Text_PastTheFieldsLength_IsCutNotRefused (string format, string field, string value, bool saves)
	{
		byte[] original = [.. new Id3v2Tag { Title = "Old" }.Render ().Span, .. Id3v1Only (format)];
		var files = new MockFileSystem ();
		var file = Open (format, "path", original, files);
		typeof (Tag).GetProperty (field)!.SetValue (Id3v1Of (file), value);

		var result = SavePath (file, null, true, files).GetAwaiter ().GetResult ();

		Assert.AreEqual (saves, result.IsSuccess, result.Error);
	}

	// Each field's length: the last character written can become '?', the first one past the field cannot. Title, Artist
	// and Album hold 30, Year 4, Comment 30 with no track.
	[TestMethod]
	[DataRow ("Title", 30)]
	[DataRow ("Artist", 30)]
	[DataRow ("Album", 30)]
	[DataRow ("Comment", 30)]
	[DataRow ("Year", 4)]
	public void Id3v1Text_TheLastCharacterAFieldWrites_IsRefused_TheNextIsCut (string field, int length)
	{
		foreach (var (at, saves) in new[] { (length, false), (length + 1, true) }) {
			byte[] original = [.. new Id3v2Tag { Title = "Old" }.Render ().Span, .. Id3v1Only (".mp3")];
			var files = new MockFileSystem ();
			var file = Open (".mp3", "path", original, files);
			typeof (Tag).GetProperty (field)!.SetValue (Id3v1Of (file), new string ('1', at - 1) + "年");

			var result = SavePath (file, null, true, files).GetAwaiter ().GetResult ();

			Assert.AreEqual (saves, result.IsSuccess, $"wide character at {at}: {result.Error}");
		}
	}

	// What ID3v1 writes of a value is what counts on both sides: a value longer than the field whose written characters
	// the ID3v2 tag holds is held, whichever of the two is the longer.
	[TestMethod]
	[DataRow (".mp3", 10, 0)]
	[DataRow (".mp3", 0, 10)]
	[DataRow (".aac", 10, 0)]
	[DataRow (".mpg", 0, 10)]
	public void Id3v1Text_WhoseWrittenCharactersID3v2Holds_Saves (string format, int id3v1Extra, int id3v2Extra)
	{
		var written = "日" + new string ('a', 29);
		byte[] original = [.. new Id3v2Tag { Title = written + new string ('c', id3v2Extra) }.Render ().Span, .. Id3v1Only (format)];
		var files = new MockFileSystem ();
		var file = Open (format, "path", original, files);
		Id3v1Of (file)!.Title = written + new string ('b', id3v1Extra);

		var result = SavePath (file, null, true, files).GetAwaiter ().GetResult ();

		Assert.IsTrue (result.IsSuccess, result.Error);
	}

	// The same for the artist against a performer of a list: the performer's first 30 characters are what an ID3v1 copy of
	// it writes, wherever it stands in the list, and in ID3v2.3 a run of names is held as the copy of the run writes it.
	// "L" stands for a name of 34 characters, "W" for the 30 an ID3v1 copy of it writes, "M" for a name of 29, which with
	// the "/" after it fills the field; "|" separates the names.
	const string LongName = "日aaaaaaaaaaaaaaaaaaaaaaaaaaaaacccc";

	static string ExpandLong (string shape) =>
		shape.Replace ("L", LongName, StringComparison.Ordinal).Replace ("W", LongName[..30], StringComparison.Ordinal)
			.Replace ("M", LongName[..29], StringComparison.Ordinal);

	[TestMethod]
	[DataRow (".mp3", 4, "Bob|L", "W")]
	[DataRow (".aac", 4, "Bob|L", "W")]
	[DataRow (".mpg", 4, "Bob|L", "W")]
	[DataRow (".mp3", 4, "Bob|L", "L")]
	[DataRow (".mp3", 3, "Bob|L", "W")]
	[DataRow (".mp3", 3, "Bob|L", "L")]
	[DataRow (".mp3", 3, "A|L|B", "L")]
	[DataRow (".mp3", 3, "Z|A|L", "A/L")]
	[DataRow (".mp3", 3, "L|Bob", "L")]
	[DataRow (".mp3", 3, "Z|M|Q", "M/Q")]
	[DataRow (".aac", 3, "Bob|L", "L")]
	[DataRow (".mpg", 3, "A|L|B", "L")]
	public void Id3v1Artist_WhoseWrittenCharactersAPerformerHolds_Saves (string format, int version, string performers, string value)
	{
		var v2 = new Id3v2Tag (version == 3 ? Id3v2Version.V23 : Id3v2Version.V24) { Performers = [.. performers.Split ('|').Select (ExpandLong)] };
		byte[] original = [.. v2.Render ().Span, .. Id3v1Only (format)];
		var files = new MockFileSystem ();
		var file = Open (format, "path", original, files);
		Id3v1Of (file)!.Artist = ExpandLong (value);

		var result = SavePath (file, null, true, files).GetAwaiter ().GetResult ();

		Assert.IsTrue (result.IsSuccess, result.Error);
	}

	// A character past U+FFFF is two UTF-16 units. When the field's cut falls between them it is still one character, held
	// only by the same character: another one that shares its first unit does not hold it.
	[TestMethod]
	[DataRow (".mp3", "\U0001F600", "\U0001F600", true)]
	[DataRow (".mp3", "\U0001F601", "\U0001F600", false)]
	[DataRow (".aac", "\U0001F601", "\U0001F600", false)]
	[DataRow (".mpg", "\U0001F601", "\U0001F600", false)]
	public void Id3v1Title_WhoseLastWrittenCharacterIsSplitByTheCut_IsHeldOnlyByTheSameCharacter (string format, string id3v2Last, string id3v1Last, bool saves)
	{
		var start = new string ('a', 29);
		byte[] original = [.. new Id3v2Tag { Title = start + id3v2Last }.Render ().Span, .. Id3v1Only (format)];
		var files = new MockFileSystem ();
		var file = Open (format, "path", original, files);
		Id3v1Of (file)!.Title = start + id3v1Last;

		var result = SavePath (file, null, true, files).GetAwaiter ().GetResult ();

		Assert.AreEqual (saves, result.IsSuccess, result.Error);
		if (!saves)
			CollectionAssert.AreEqual (original, files.ReadAllBytes ("/in" + format), "the refused save wrote the file");
	}

	// A TPE1 the file gives can join any number of names. A run longer than the field writes what its first characters
	// write, so a search through the runs stops there: 100,000 names that hold no copy of the artist are refused at once.
	[TestMethod]
	[Timeout (60_000)]
	public void Id3v1Artist_BesideAnID3v23ListOfManyNames_IsDecidedInLinearTime ()
	{
		var v2 = new Id3v2Tag (Id3v2Version.V23) { Performers = [.. Enumerable.Repeat ("a", 100_000)] };
		byte[] original = [.. v2.Render ().Span, .. Id3v1Only (".mp3")];
		var files = new MockFileSystem ();
		var file = Open (".mp3", "path", original, files);
		Id3v1Of (file)!.Artist = NotLatin1;

		var result = SavePath (file, null, true, files).GetAwaiter ().GetResult ();

		Assert.IsFalse (result.IsSuccess, "an artist no name holds was saved");
		StringAssert.Contains (result.Error, "Artist");
	}

	// A field drops the spaces it ends with after the cut, as a read of it does: a value whose 30th character is a space
	// writes the 29 before it, so the other tag holds it with those 29.
	[TestMethod]
	public void Id3v1Title_WhoseCutEndsInASpace_IsHeldByTheCharactersBeforeIt ()
	{
		var start = "日" + new string ('a', 28);
		byte[] original = [.. new Id3v2Tag { Title = start }.Render ().Span, .. Id3v1Only (".mp3")];
		var files = new MockFileSystem ();
		var file = Open (".mp3", "path", original, files);
		Id3v1Of (file)!.Title = start + " Z";

		var result = SavePath (file, null, true, files).GetAwaiter ().GetResult ();

		Assert.IsTrue (result.IsSuccess, result.Error);
	}

	// A lone first half of a pair at the cut is not a character: ID3v1 writes it as one unit, like any other, and cuts the
	// unit after it, so values that differ only past it write the same.
	[TestMethod]
	public void Id3v1Title_WithALoneHighSurrogateAtTheCut_IsHeldByTheSameWrittenUnits ()
	{
		var start = new string ('a', 29) + '\uD83D';
		byte[] original = [.. new Id3v2Tag { Title = "Old" }.Render ().Span, .. Id3v1Only (".mp3")];
		var files = new MockFileSystem ();
		var file = Open (".mp3", "path", original, files);
		Id3v2Of (file)!.Title = start + "c";
		Id3v1Of (file)!.Title = start + "b";

		var result = SavePath (file, null, true, files).GetAwaiter ().GetResult ();

		Assert.IsTrue (result.IsSuccess, result.Error);
	}

	// A value is held only in its own field: a title equal to a performer of the other tag is the title's alone.
	[TestMethod]
	[DataRow (".mp3", 3)]
	[DataRow (".mp3", 4)]
	[DataRow (".aac", 4)]
	[DataRow (".mpg", 3)]
	public void Id3v1Title_EqualToAnotherTagsPerformer_IsRefused (string format, int version)
	{
		var v2 = new Id3v2Tag (version == 3 ? Id3v2Version.V23 : Id3v2Version.V24) { Performers = [NotLatin1] };
		byte[] original = [.. v2.Render ().Span, .. Id3v1Only (format)];
		var files = new MockFileSystem ();
		var file = Open (format, "path", original, files);
		Id3v1Of (file)!.Title = NotLatin1;

		var result = SavePath (file, null, true, files).GetAwaiter ().GetResult ();

		Assert.IsFalse (result.IsSuccess, "a title only ID3v1 holds was saved");
		StringAssert.Contains (result.Error, "Title");
	}

	// ID3v2.2 joins TP1 with "/" as ID3v2.3 does (ID3v2.2.0 §4.2), so a run of its names is held there too.
	[TestMethod]
	[DataRow ("A/X/B", "X", true)]
	[DataRow ("A/X /B", "X", true)]
	[DataRow ("A/X/B", "A/X", true)]
	[DataRow ("A/XZ/B", "X", false)]
	[DataRow ("A/ZX/B", "X", false)]
	[DataRow ("Bob/L", "L", true)]
	[DataRow ("A/L/B", "L", true)]
	[DataRow ("Bob/L", "W", true)]
	[DataRow ("Z/M/Q", "M/Q", true)]
	// A name is held as ID3v1 stores a field, without trailing spaces, on either side of the "/".
	[DataRow ("A/X/B", "X /B", true)]
	public void Id3v1Artist_HeldByAnID3v22Performer (string performers, string value, bool saves)
	{
		byte[] frame = [0x01, 0xFF, 0xFE, .. System.Text.Encoding.Unicode.GetBytes (ExpandLong (Expand (performers)))];
		byte[] original = [.. TestBuilders.Id3v2.CreateTag (2, TestBuilders.Id3v2.CreateFrameV22 ("TP1", frame)), .. Id3v1Only (".mp3")];
		var files = new MockFileSystem ();
		var file = Open (".mp3", "path", original, files);
		Assert.AreEqual (2, Id3v2Of (file)!.Version, "an ID3v2.2 read");
		Id3v1Of (file)!.Artist = ExpandLong (Expand (value));

		var result = SavePath (file, null, true, files).GetAwaiter ().GetResult ();

		Assert.AreEqual (saves, result.IsSuccess, result.Error);
	}

	// The 29th character is cut beside a track, the 28th is written.
	[TestMethod]
	[DataRow (".mp3", "1234567890123456789012345678年", true)]
	[DataRow (".mp3", "123456789012345678901234567年", false)]
	public void Id3v1Comment_BesideATrack_HoldsTwentyEightCharacters (string format, string value, bool saves)
	{
		byte[] original = [.. new Id3v2Tag { Title = "Old" }.Render ().Span, .. Id3v1Only (format)];
		var files = new MockFileSystem ();
		var file = Open (format, "path", original, files);
		var id3v1 = Id3v1Of (file)!;
		id3v1.Track = 7;
		id3v1.Comment = value;

		var result = SavePath (file, null, true, files).GetAwaiter ().GetResult ();

		Assert.AreEqual (saves, result.IsSuccess, result.Error);
	}

	// A value set on ID3v1 alone, that the ID3v2 tag beside it does not hold, would be lost.
	[TestMethod]
	[DataRow (".mp3")]
	[DataRow (".aac")]
	[DataRow (".mpg")]
	public void TextOnlyID3v1Holds_BesideAnID3v2Tag_FailsTheSave (string format)
	{
		byte[] original = [.. new Id3v2Tag { Title = "Old" }.Render ().Span, .. Id3v1Only (format)];
		var files = new MockFileSystem ();
		var file = Open (format, "path", original, files);

		Id3v1Of (file)!.Title = NotLatin1;

		var result = SavePath (file, null, true, files).GetAwaiter ().GetResult ();
		Assert.IsFalse (result.IsSuccess);
		StringAssert.Contains (result.Error, "Title");
		CollectionAssert.AreEqual (original, files.ReadAllBytes ("/in" + format));
	}

	// Latin-1 text saves, and a value longer than the field is cut to its 30 bytes: that limit is the format's.
	[TestMethod]
	[DataRow (".mp3")]
	[DataRow (".aac")]
	[DataRow (".mpg")]
	public void Latin1Text_Saves_AndALongValueIsCutToTheField (string format)
	{
		var original = Id3v1Only (format);
		var file = Open (format, "data", original, new MockFileSystem ());

		file.Tag!.Title = "Ünÿ " + new string ('x', 40);

		var saved = MediaFile.ReadFromData (Render (file, original), "a" + format);
		Assert.AreEqual (("Ünÿ " + new string ('x', 40))[..30], Id3v1Of ((IMediaFile)saved.File!)!.Title);
	}
}
