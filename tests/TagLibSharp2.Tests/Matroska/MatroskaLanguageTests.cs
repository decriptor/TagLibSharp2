// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Matroska;
using static TagLibSharp2.Tests.TestBuilders.Matroska;
using TagLibSharp2.Tests.Core;

namespace TagLibSharp2.Tests.Matroska;

/// <summary>
/// A SimpleTag's TagLanguage (or TagLanguageBCP47) names the language of its value, and TagDefault, 1 by default, marks
/// the default/original language to use for the tag (RFC 9559 §5.1.8.1.2.2 to §5.1.8.1.2.4). A value in another language
/// is that language's version of the same field, as ffmpeg writes <c>-metadata artist-fre=</c>, and ffprobe (ARTIST-fre)
/// and exiftool (Artist (fre)) show it as its own field. So a getter reads one language: the default-flagged values in the
/// language of the first of them, the language a set replaces in place (#221, #245). The others stay on a set and go on
/// a clear (#292).
/// </summary>
public partial class MatroskaFileTests
{
	static readonly string[] OldOnly = ["Old"];
	static readonly string[] OldAndSecond = ["Old", "Second"];
	static readonly string[] P1P2 = ["P1", "P2"];
	static readonly string[] P1P2Vieux = ["P1", "P2", "Vieux"];
	static readonly string[] NewAndVieux = ["New", "Vieux"];
	static readonly string[] NewOnlyValue = ["New"];
	static readonly string[] VieuxOnly = ["Vieux"];

	// (Tag property, SimpleTag name) for every list getter that reads a name.
	public static IEnumerable<object[]> ListFields ()
	{
		yield return ["Performers", "ARTIST"];
		yield return ["Genres", "GENRE"];
		yield return ["Composers", "COMPOSER"];
		yield return ["AlbumArtists", "ALBUM_ARTIST"];
	}

	static string[] GetList (MatroskaTag tag, string property) => property switch {
		"Performers" => tag.Performers,
		"Genres" => tag.Genres,
		"Composers" => tag.Composers,
		"AlbumArtists" => tag.AlbumArtists,
		_ => throw new ArgumentException (property),
	};

	static void SetList (MatroskaTag tag, string property, string[] values)
	{
		switch (property) {
			case "Performers": tag.Performers = values; break;
			case "Genres": tag.Genres = values; break;
			case "Composers": tag.Composers = values; break;
			case "AlbumArtists": tag.AlbumArtists = values; break;
			default: throw new ArgumentException (property);
		}
	}

	// ffmpeg -metadata artist=Old -metadata artist-fre=Vieux: the French value has no TagDefault, so it is flagged default
	// too, and it is the same field in French, not a second value.
	static byte[] TwoLanguageFile (string name) =>
		AlbumLayout (null, Untargeted (SimpleTag (name, "Old"), SimpleInLanguage (name, "Vieux", "fre")));

	[TestMethod]
	[DynamicData (nameof (ListFields))]
	public void ListGetter_ReadsTheFirstValuesLanguageOnly (string property, string name)
	{
		var tag = MatroskaFile.Read (TwoLanguageFile (name)).File!.Tag;

		CollectionAssert.AreEqual (OldOnly, GetList (tag, property));
	}

	// Two values in the language read are both read; the other language's is not.
	[TestMethod]
	[DynamicData (nameof (ListFields))]
	public void ListGetter_ReadsEveryValueInTheLanguageRead (string property, string name)
	{
		var original = AlbumLayout (null, Untargeted (SimpleTag (name, "Old"), SimpleInLanguage (name, "Vieux", "fre"), SimpleTag (name, "Second")));

		CollectionAssert.AreEqual (OldAndSecond, GetList (MatroskaFile.Read (original).File!.Tag, property));
	}

	// The language read is the first default value's that holds text, whichever it is; a BCP 47 tag names it when present.
	[TestMethod]
	[DataRow ("fre first")]
	[DataRow ("bcp47")]
	[DataRow ("not default")]
	[DataRow ("empty first")]
	public void Performers_LanguageRead (string shape)
	{
		var original = shape switch {
			"fre first" => AlbumLayout (null, Untargeted (SimpleInLanguage ("ARTIST", "Vieux", "fre"), SimpleTag ("ARTIST", "Old"))),
			"empty first" => AlbumLayout (null, Untargeted (SimpleInLanguage ("ARTIST", "", "fre"), SimpleTag ("ARTIST", "Old"))),
			"bcp47" => AlbumLayout (null, Untargeted (SimpleInBcp47 ("ARTIST", "Old", "en"), SimpleInBcp47 ("ARTIST", "Vieux", "fr"))),
			_ => AlbumLayout (null, Untargeted (SimpleTag ("ARTIST", "Vieux", isDefault: false), SimpleTag ("ARTIST", "Old"))),
		};

		var expected = shape == "fre first" ? VieuxOnly : OldOnly;
		CollectionAssert.AreEqual (expected, MatroskaFile.Read (original).File!.Tag.Performers, shape);
	}

	// A set replaces the values in the language read, in place, and keeps the other language; the list then reads back
	// as set, so no copy is written elsewhere.
	[TestMethod]
	[DynamicData (nameof (ListFields))]
	public async Task ListSet_ReplacesTheLanguageRead_AndKeepsTheOther (string property, string name)
	{
		var saved = await EditAndSave (TwoLanguageFile (name), "path", tag => SetList (tag, property, P1P2));

		CollectionAssert.AreEqual (P1P2, GetList (MatroskaFile.Read (saved).File!.Tag, property));
		CollectionAssert.AreEqual (P1P2Vieux, FileLevelTexts (saved, name));
		Assert.AreEqual (1, TagShapes (saved).Split ('|').Length, "one Tag: no copy at another level");
	}

	// The same at an explicit target, where a value is replaced by the level writer (SetValuesWhere).
	[TestMethod]
	public async Task TrackLevelPerformers_ASetKeepsTheOtherLanguage ()
	{
		var original = AlbumLayout (null, TagElement (30, SimpleTag ("ARTIST", "Old"), SimpleInLanguage ("ARTIST", "Vieux", "fre")));

		var saved = await EditAndSave (original, "path", tag => tag.Performers = ["New"]);

		CollectionAssert.AreEqual (NewOnlyValue, MatroskaFile.Read (saved).File!.Tag.Performers);
		CollectionAssert.AreEqual (NewAndVieux, FileLevelTexts (saved, "ARTIST"));
	}

	// A clear removes every language, so the getter reads nothing and no reader shows a value.
	[TestMethod]
	[DynamicData (nameof (ListFields))]
	public async Task ListClear_RemovesEveryLanguage (string property, string name)
	{
		var saved = await EditAndSave (TwoLanguageFile (name), "path", tag => SetList (tag, property, []));

		Assert.IsEmpty (GetList (MatroskaFile.Read (saved).File!.Tag, property));
		Assert.IsEmpty (FileLevelTexts (saved, name));
	}

	// Writing back the list read changes nothing.
	[TestMethod]
	[DynamicData (nameof (ListFields))]
	public async Task ListWriteBack_ChangesNothing (string property, string name)
	{
		var original = TwoLanguageFile (name);

		CollectionAssert.AreEqual (original, await EditAndSave (original, "path", tag => SetList (tag, property, GetList (tag, property))));
	}

	// Every entry point reads one language and writes the same file.
	[TestMethod]
	[DynamicData (nameof (DateEditCases))]
	public async Task TwoLanguagePerformers_EveryEntryReadsAndWritesTheSame (string entry)
	{
		var original = TwoLanguageFile ("ARTIST");
		var expected = await EditAndSave (original, "path", tag => tag.Performers = P1P2);

		var saved = await EditAndSave (original, entry, tag => {
			CollectionAssert.AreEqual (OldOnly, tag.Performers, entry);
			tag.Performers = P1P2;
		});

		CollectionAssert.AreEqual (expected, saved, entry);
	}

	// Truncated and flipped copies of a two-language file: the span read, the stream read and a list set saved from the
	// bytes never throw.
	[TestMethod]
	public void TwoLanguages_HostileInput_NeverThrows ()
	{
		var original = AlbumLayout (null, Untargeted (SimpleTag ("ARTIST", "Old"), SimpleInLanguage ("ARTIST", "Vieux", "fre"),
			SimpleInBcp47 ("GENRE", "Rock", "en"), SimpleInBcp47 ("GENRE", "Roche", "fr")), TagElement (30, SimpleTag ("TITLE", "Song")));

		Kit.Hostile.EveryTruncation (original, ReadEditAndSaveLists);
		Kit.Hostile.ByteFlips (original, ReadEditAndSaveLists);
	}

	static void ReadEditAndSaveLists (byte[] bytes)
	{
		MediaFile.Read (new MemoryStream (bytes, writable: false), "x.mka");
		if (MatroskaFile.Read (bytes).File is not { } file)
			return;
		_ = file.Tag.Performers;
		_ = file.Tag.Genres;
		file.Tag.Performers = P1P2;
		file.Tag.Genres = ["Jazz"];
		file.SaveToFile ("/x.mka", bytes, new MockFileSystem ());
	}
}
