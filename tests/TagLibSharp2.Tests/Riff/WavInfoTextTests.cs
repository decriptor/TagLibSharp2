// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Riff;
using TagLibSharp2.Tests.Core;

namespace TagLibSharp2.Tests.Riff;

/// <summary>
/// WAV RIFF INFO has no declared character set. It is read as AVI reads a list with no CSET: a field of valid UTF-8 is
/// UTF-8, as ffmpeg writes it, and any other is Windows-1252, as Windows writes it (#216). A changed value is written by
/// the same rule, Windows-1252 when its bytes read back as the value and UTF-8 otherwise, so whatever the reader
/// returns the writer stores and reads back unchanged, and no text is written as '?' or refused (#209). A field the
/// caller did not change keeps its bytes.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public class WavInfoTextTests
{
	static byte[] InfoOnlyWav ()
	{
		var wav = WavFile.Read (TestBuilders.Wav.CreateMinimal (soundBytes: 64)).File!;
		wav.InfoTag = new RiffInfoTag { Title = "Old" };
		return wav.Render ().ToArray ();
	}

	static readonly string[] Saves = ["path", "async", "async-source", "render"];

	static byte[] Save (WavFile file, string save, MockFileSystem files)
	{
		if (save == "render")
			return file.Render ().ToArray ();
		var result = save switch {
			"path" => file.SaveToFile ("/a.wav", files),
			"async" => file.SaveToFileAsync ("/a.wav", files).GetAwaiter ().GetResult (),
			_ => file.SaveToFileAsync (files).GetAwaiter ().GetResult (),
		};
		Assert.IsTrue (result.IsSuccess, result.Error);
		return files.ReadAllBytes ("/a.wav");
	}

	// A title Latin-1 cannot hold used to fail the save (#209); it is now UTF-8 on every save. What other readers
	// decode is Kit/Golden WavInfoCharsetTests' subject.
	[TestMethod]
	[DataRow ("path")]
	[DataRow ("async")]
	[DataRow ("async-source")]
	[DataRow ("render")]
	public void TitleLatin1CannotHold_IsWrittenAsUtf8_OnEverySave (string save)
	{
		var files = new MockFileSystem ();
		files.AddFile ("/a.wav", InfoOnlyWav ());
		var file = WavFile.ReadFromFile ("/a.wav", files).File!;

		((IMediaFile)file).Tag!.Title = "新标题 Ünï";

		var saved = Save (file, save, files);
		Assert.AreEqual ("新标题 Ünï", WavFile.Read (saved).File!.InfoTag!.Title);
		byte[] field = [.. "INAM"u8, .. BitConverter.GetBytes ((uint)Utf8 ("新标题 Ünï").Length + 1), .. Utf8 ("新标题 Ünï"), 0];
		Assert.IsGreaterThanOrEqualTo (0, saved.AsSpan ().IndexOf (field));
	}

	[TestMethod]
	public void Latin1Title_Saves ()
	{
		var original = InfoOnlyWav ();
		var file = WavFile.Read (original).File!;

		((IMediaFile)file).Tag!.Title = "Ünï";

		Assert.AreEqual ("Ünï", WavFile.Read (file.Render ().Span).File!.InfoTag!.Title);
	}

	// CSET 932, which this library does not decode, with only ASCII text: no old bytes need keeping, so a non-ASCII
	// title makes the list UTF-8 with CSET 65001 (#300), not bare UTF-8 with no CSET, which exiftool and MediaInfo
	// read as Latin-1. CSET's first field is the code page, little-endian: 932 is A4 03, 65001 is E9 FD.
	[TestMethod]
	public void Cset932_AsciiOnly_NonAsciiChange_WritesCset65001 ()
	{
		var original = TestBuilders.Riff.AppendChunk (
			WavWithInfo (("INAM", "Old"u8.ToArray ())),
			TestBuilders.Riff.Chunk ("CSET", [0xA4, 0x03, 0, 0, 0, 0, 0, 0]));
		var file = WavFile.Read (original).File!;

		file.InfoTag!.Title = "日本語";

		var saved = file.Render ().ToArray ();
		var cset = saved.AsSpan ().IndexOf ("CSET"u8);
		Assert.IsGreaterThanOrEqualTo (0, cset, "no CSET");
		CollectionAssert.AreEqual (Cset65001, saved.AsSpan (cset + 8, 2).ToArray ());
		Assert.AreEqual ("日本語", WavFile.Read (saved).File!.InfoTag!.Title);
	}

	static readonly byte[] Cset65001 = [0xE9, 0xFD];

	// Save after save (the SaveAfterSave contract): the held object's second save writes what a fresh read of the first
	// save's output writes for the same edit, so nothing the first save changed is remembered wrong.
	static void AssertSecondSaveMatchesAFreshRead (byte[] original, Action<WavFile> first, Action<WavFile> second)
	{
		var files = new MockFileSystem ();
		files.AddFile ("/a.wav", original);
		var held = (WavFile)MediaFile.Read ("/a.wav", files).File!;
		first (held);
		Assert.IsTrue (held.SaveToFile (files).IsSuccess, "first save");
		var afterFirst = files.ReadAllBytes ("/a.wav");
		second (held);
		Assert.IsTrue (held.SaveToFile (files).IsSuccess, "second save");

		var freshFiles = new MockFileSystem ();
		freshFiles.AddFile ("/a.wav", afterFirst);
		var fresh = (WavFile)MediaFile.Read ("/a.wav", freshFiles).File!;
		second (fresh);
		Assert.IsTrue (fresh.SaveToFile (freshFiles).IsSuccess, "fresh save");

		CollectionAssert.AreEqual (freshFiles.ReadAllBytes ("/a.wav"), files.ReadAllBytes ("/a.wav"));
	}

	// No CSET, a Windows-1252 value (0xE9, é) beside ASCII: a first save keeps the legacy bytes and writes the change
	// by the read rule (no CSET), and the second save must start from what the first one wrote.
	[TestMethod]
	public void NoCset_LegacyValue_SecondSave_MatchesAFreshRead () =>
		AssertSecondSaveMatchesAFreshRead (
			WavWithInfo (("INAM", [0xE9]), ("IART", "Old"u8.ToArray ())),
			wav => wav.InfoTag!.Artist = "Café",
			wav => wav.InfoTag!.Title = "日本語");

	// A CSET this library does not decode (932) and a legacy byte: a first save that leaves only ASCII keeps the CSET,
	// and the second save, with non-ASCII text, starts from that ASCII list, as a fresh read does (#300).
	[TestMethod]
	public void Cset932_FirstSaveLeavesAscii_SecondSave_MatchesAFreshRead () =>
		AssertSecondSaveMatchesAFreshRead (
			TestBuilders.Riff.AppendChunk (
				WavWithInfo (("INAM", [0xE9]), ("IART", "Old"u8.ToArray ())),
				TestBuilders.Riff.Chunk ("CSET", [0xA4, 0x03, 0, 0, 0, 0, 0, 0])),
			wav => wav.InfoTag!.Title = "New",
			wav => {
				wav.InfoTag!.Title = "é";
				wav.InfoTag!.Artist = "日本語";
			});

	// A CSET 1252 chunk and no INFO list: a first save writes one, so a Clear then removes the list and the CSET that
	// declared its code page, as it does on a fresh read of that file.
	[TestMethod]
	public void CsetWithoutInfo_FirstListThenClear_SecondSave_MatchesAFreshRead () =>
		AssertSecondSaveMatchesAFreshRead (
			TestBuilders.Riff.AppendChunk (TestBuilders.Wav.CreateMinimal (soundBytes: 64), TestBuilders.Riff.Chunk ("CSET", [0xE4, 0x04, 0, 0, 0, 0, 0, 0])),
			wav => wav.InfoTag = new RiffInfoTag { Title = "Hello" },
			wav => wav.InfoTag!.Clear ());

	// An INFO field ID is four bytes (RIFF INFO list), and a field with an ID that is not four one-byte characters is not
	// written. Its value is then no reason for a CSET, and a list with no field to write is no list.
	[TestMethod]
	[DataRow ("BAD")]
	[DataRow ("AB\u0100C")]
	public void FieldWithAnInvalidId_WritesNoCsetAndNoEmptyList (string id)
	{
		// "AB\u0100C" has four characters, and one of them takes more than a byte.
		var file = WavFile.Read (TestBuilders.Wav.CreateMinimal (soundBytes: 64)).File!;
		file.InfoTag = new RiffInfoTag ();
		file.InfoTag.SetField (id, "日本語");

		var saved = file.Render ().ToArray ();

		Assert.AreEqual (-1, saved.AsSpan ().IndexOf ("CSET"u8), "CSET written");
		Assert.AreEqual (-1, saved.AsSpan ().IndexOf ("INFO"u8), "empty INFO list written");
	}

	// The same, where a CSET declared the code page of a list the file held: a tag of only such fields writes no list,
	// so the CSET of the list it replaces goes with that list, as after a Clear; and after a save that wrote CSET 65001,
	// such a tag writes neither the list nor a CSET (#300).
	[TestMethod]
	public void OnlyInvalidIdFields_ReplacingAListUnderACset_WriteNoCsetAndNoList ()
	{
		var file = WavFile.Read (TestBuilders.Riff.AppendChunk (
			TestBuilders.Riff.AppendChunk (TestBuilders.Wav.CreateMinimal (soundBytes: 64), TestBuilders.Riff.Chunk ("CSET", [0xE4, 0x04, 0, 0, 0, 0, 0, 0])),
			TestBuilders.Riff.Chunk ("LIST", TestBuilders.Riff.InfoData (("INAM", "Old"u8.ToArray ()))))).File!;
		file.InfoTag = new RiffInfoTag ();
		file.InfoTag.SetField ("BAD", "日本語");

		var saved = file.Render ().ToArray ();

		Assert.AreEqual (-1, saved.AsSpan ().IndexOf ("CSET"u8), "CSET kept");
		Assert.AreEqual (-1, saved.AsSpan ().IndexOf ("INFO"u8), "INFO list written");
	}

	[TestMethod]
	public void OnlyInvalidIdFields_AfterASaveThatWroteCset65001_WriteNoCsetAndNoList ()
	{
		var files = new MockFileSystem ();
		files.AddFile ("/a.wav", TestBuilders.Wav.CreateMinimal (soundBytes: 64));
		var file = (WavFile)MediaFile.Read ("/a.wav", files).File!;
		file.InfoTag = new RiffInfoTag { Title = "日本語" };
		Assert.IsTrue (file.SaveToFile (files).IsSuccess, "first save");
		Assert.AreNotEqual (-1, files.ReadAllBytes ("/a.wav").AsSpan ().IndexOf ("CSET"u8), "the first save writes CSET 65001");

		file.InfoTag!.Clear ();
		file.InfoTag.SetField ("BAD", "日本語");
		Assert.IsTrue (file.SaveToFile (files).IsSuccess, "second save");

		var saved = files.ReadAllBytes ("/a.wav");
		Assert.AreEqual (-1, saved.AsSpan ().IndexOf ("CSET"u8), "CSET written");
		Assert.AreEqual (-1, saved.AsSpan ().IndexOf ("INFO"u8), "INFO list written");
	}

	// A WAV with no samples (a 0-byte data chunk) is read whole from a stream, so a read with no path can save over a
	// file that holds those bytes, as a read from the bytes can (#280). Both then go on from the file they wrote:
	// after two saves over it, the stream read and the data read leave the same bytes.
	[TestMethod]
	public void NoSamples_StreamAndDataReads_SaveOverTheFileAlike ()
	{
		// CSET 1252 and an INFO title "é" (0xE9) beside a 0-byte data chunk.
		var original = TestBuilders.Riff.AppendChunk (
			TestBuilders.Riff.AppendChunk (TestBuilders.Wav.CreateMinimal (soundBytes: 0), TestBuilders.Riff.Chunk ("CSET", [0xE4, 0x04, 0, 0, 0, 0, 0, 0])),
			TestBuilders.Riff.Chunk ("LIST", TestBuilders.Riff.InfoData (("INAM", [0xE9]))));

		byte[] SaveTwice (Func<byte[], WavFile> read)
		{
			var files = new MockFileSystem ();
			files.AddFile ("/a.wav", original);
			var file = read (original);
			file.InfoTag!.Title = "日本語";
			Assert.IsTrue (file.SaveToFile ("/a.wav", files).IsSuccess, "first save");
			file.InfoTag!.Title = "Café";
			Assert.IsTrue (file.SaveToFile ("/a.wav", files).IsSuccess, "second save");
			return files.ReadAllBytes ("/a.wav");
		}

		var fromStream = SaveTwice (bytes => (WavFile)MediaFile.Read (new MemoryStream (bytes), "x.wav").File!);
		var fromData = SaveTwice (bytes => (WavFile)MediaFile.ReadFromData (bytes, "x.wav").File!);

		CollectionAssert.AreEqual (fromData, fromStream);
	}

	// A WAV built from raw INFO fields: each value's bytes and a NUL, padded to even.
	static byte[] WavWithInfo (params (string Id, byte[] Value)[] fields) =>
		TestBuilders.Riff.AppendChunk (
			TestBuilders.Wav.CreateMinimal (soundBytes: 64),
			TestBuilders.Riff.Chunk ("LIST", TestBuilders.Riff.InfoData (fields)));

	static byte[] Utf8 (string text) => System.Text.Encoding.UTF8.GetBytes (text);

	static byte[] Latin1 (string text) => System.Text.Encoding.Latin1.GetBytes (text);

	// ffmpeg writes WAV INFO as UTF-8 (#216). The fields are read with AVI's rule for a list with no CSET:
	// valid UTF-8 is UTF-8, anything else Windows-1252 (InfoText.Decode), so ffmpeg's text is not mojibake.
	static byte[] FfmpegStyleInfo () => WavWithInfo (
		("INAM", Utf8 ("新标题")),
		("IART", Utf8 ("Ünï")),
		("ICMT", Latin1 ("Ünï")),
		("IPRD", [0x93, (byte)'x', 0x94]),
		("IGNR", Utf8 ("Rock")));

	public static IEnumerable<object[]> ReadEntries => SkipPicturesFixtures.Entries.Select (entry => new object[] { entry });

	[TestMethod]
	[DynamicData (nameof (ReadEntries))]
	public void Utf8Info_ReadsAsUtf8_AsAviInfoDoes (string entry)
	{
		var read = SkipPicturesFixtures.Read (FfmpegStyleInfo (), "a.wav", entry, skip: false);

		var tag = ((WavFile)read.File!).InfoTag!;
		Assert.AreEqual ("新标题", tag.Title);
		Assert.AreEqual ("Ünï", tag.Artist);
		Assert.AreEqual ("Ünï", tag.Comment);
		Assert.AreEqual ("\u201Cx\u201D", tag.Album);
		Assert.AreEqual ("Rock", tag.Genre);
	}

	// A field the caller did not change keeps its bytes, so a save writes ffmpeg's UTF-8 back as it was, whatever else
	// changed; a changed value that Windows-1252 holds is written in it.
	[TestMethod]
	public void UnchangedUtf8Field_KeepsItsBytes_ThroughASave ()
	{
		var original = FfmpegStyleInfo ();
		var file = WavFile.Read (original).File!;
		CollectionAssert.AreEqual (original, file.Render ().ToArray (), "a render with no edit");

		file.InfoTag!.Genre = "Jazz";
		file.InfoTag.Comment = "Ünï Ö";
		var saved = file.Render ().ToArray ();

		var again = WavFile.Read (saved).File!.InfoTag!;
		Assert.AreEqual ("新标题", again.Title);
		Assert.AreEqual ("Ünï", again.Artist);
		Assert.AreEqual ("\u201Cx\u201D", again.Album);
		Assert.AreEqual ("Jazz", again.Genre);
		Assert.AreEqual ("Ünï Ö", again.Comment);
		byte[] title = [.. "INAM"u8, .. BitConverter.GetBytes ((uint)Utf8 ("新标题").Length + 1), .. Utf8 ("新标题"), 0];
		byte[] comment = [.. "ICMT"u8, 6, 0, 0, 0, .. Latin1 ("Ünï Ö"), 0];
		Assert.IsGreaterThanOrEqualTo (0, saved.AsSpan ().IndexOf (title), "INAM keeps its UTF-8 bytes");
		Assert.IsGreaterThanOrEqualTo (0, saved.AsSpan ().IndexOf (comment), "the changed ICMT is Windows-1252");
	}

	// A changed value whose Windows-1252 bytes would read back as other text (valid UTF-8, or a C1 control 1252 maps
	// elsewhere) is written as UTF-8 instead; one that round-trips in Windows-1252 (a typographic apostrophe, 0x92, as
	// Windows writes it) is written in it.
	[TestMethod]
	[DataRow ("\u00C3\u00A9", null)]
	[DataRow ("a\u0093b", null)]
	[DataRow ("Don\u2019t", new byte[] { 0x44, 0x6F, 0x6E, 0x92, 0x74 })]
	[DataRow ("\u20AC\u2014\u2122\u2026", new byte[] { 0x80, 0x97, 0x99, 0x85 })]
	public void ChangedValue_IsWrittenByTheReadRule (string title, byte[]? windows1252)
	{
		var file = WavFile.Read (FfmpegStyleInfo ()).File!;

		file.InfoTag!.Title = title;

		var saved = file.Render ().ToArray ();
		Assert.AreEqual (title, WavFile.Read (saved).File!.InfoTag!.Title);
		var bytes = windows1252 ?? Utf8 (title);
		byte[] field = [.. "INAM"u8, .. BitConverter.GetBytes ((uint)bytes.Length + 1), .. bytes, 0];
		Assert.IsGreaterThanOrEqualTo (0, saved.AsSpan ().IndexOf (field));
	}

	// Review 4's cases: text the reader returned from one file or field, written to another, saved where main saved it
	// and #209's refusal did not.
	[TestMethod]
	public void TextReadFromAnotherFileOrField_Saves_AndReadsBackTheSame ()
	{
		var ffmpeg = WavFile.Read (FfmpegStyleInfo ()).File!;
		var windows = WavFile.Read (WavWithInfo (("INAM", [(byte)'D', (byte)'o', (byte)'n', 0x92, (byte)'t', (byte)' ', (byte)'S', (byte)'t', (byte)'o', (byte)'p']))).File!;
		Assert.AreEqual ("Don\u2019t Stop", windows.InfoTag!.Title);

		foreach (var source in new[] { ffmpeg, windows }) {
			var target = WavFile.Read (InfoOnlyWav ()).File!;
			((IMediaFile)source).Tag!.CopyTo (((IMediaFile)target).Tag!);
			var copied = WavFile.Read (target.Render ().Span).File!.InfoTag!;
			Assert.AreEqual (source.InfoTag!.Title, copied.Title, "CopyTo");

			var same = WavFile.Read (source.Render ().Span).File!;
			same.InfoTag!.Comment = same.InfoTag.Title;
			Assert.AreEqual (same.InfoTag.Title, WavFile.Read (same.Render ().Span).File!.InfoTag!.Comment, "Comment = Title");
		}
	}

	// The invariant, as a property: any text without a NUL (an INFO value ends at its first NUL) written to a field
	// reads back the same, from every read entry and every save, alone and beside fields of every kind.
	static IEnumerable<string> Texts ()
	{
		yield return "Old";
		yield return "新标题";
		yield return "Ünï";
		yield return "\u00C3\u00A9t\u00C3\u00A9";
		yield return "Don\u2019t";
		yield return "\u0081\u008D\u008F\u0090\u009D";
		yield return "\u0080\u0085\u009F";
		yield return "\u20AC\u201A\u0192";
		yield return "\U0001F3B5 note";
		yield return "\u00FF\u00A0\u00AD";
		var random = new Random (186);
		char[] pool = ['a', ' ', 'é', 'ÿ', '\u0080', '\u0092', '\u0093', '\u2019', '\u20AC', 'Ã', '©', '€', 'Ж', '新', '\u00C2', '\u00A0', '\u007F'];
		for (var n = 0; n < 60; n++)
			yield return new string (Enumerable.Range (0, 1 + random.Next (8)).Select (_ => pool[random.Next (pool.Length)]).ToArray ());
	}

	public static IEnumerable<object[]> TextCases => Texts ().Select ((text, n) => new object[] { n, text });

	[TestMethod]
	[DynamicData (nameof (TextCases))]
	public void WhatTheWriterStores_ReadsBackUnchanged (int n, string text)
	{
		foreach (var entry in SkipPicturesFixtures.Entries) {
			foreach (var save in Saves) {
				if (save != "render" && !entry.Contains ("path", StringComparison.Ordinal))
					continue;
				var files = new MockFileSystem ();
				var file = (WavFile)SkipPicturesFixtures.Read (FfmpegStyleInfo (), "a.wav", entry, skip: false, files).File!;
				Assert.AreEqual ("Ünï\u201Cx\u201D", file.InfoTag!.Artist + file.InfoTag.Album, $"{entry} read");
				((IMediaFile)file).Tag!.Title = text;
				file.InfoTag!.SetField ("IXYZ", text);
				// A stream or path read keeps the samples in the source, so only a path read saves, and Render needs a
				// read that loaded them.
				if (save == "render" && entry is "stream" or "async-stream" or "path" or "async-path")
					continue;
				var again = WavFile.Read (Save (file, save, files)).File!.InfoTag!;
				Assert.AreEqual (text, again.Title, $"{n} {entry} {save}");
				Assert.AreEqual (text, again.GetField ("IXYZ"), $"{n} {entry} {save} custom");
				Assert.AreEqual ("Ünï", again.Artist, $"{n} {entry} {save} unchanged UTF-8 field");
				Assert.AreEqual ("\u201Cx\u201D", again.Album, $"{n} {entry} {save} unchanged Windows-1252 field");
			}
		}
	}
}
