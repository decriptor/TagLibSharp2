// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Text;
using TagLibSharp2.Core;
using TagLibSharp2.Matroska;
using TagLibSharp2.Tests.Core;
using static TagLibSharp2.Tests.TestBuilders.Matroska;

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

	// TagDefault 0 marks a value that is not the default for its language (RFC 9559 §5.1.8.1.2.4); the getter reads the
	// default ones, so a set of the artist replaces those and leaves the alternate it never read.
	// ffmpeg's -metadata album-fre=VieuxAlbum -metadata album=OldAlbum stores the French value first; readers show
	// Album "OldAlbum" (#292). A set replaces that undetermined value and keeps the French one, as an artist set does.
	[TestMethod]
	public void AlbumSet_ReplacesTheValueReadAndKeepsAnotherLanguage ()
	{
		var original = AlbumLayout (null, Untargeted (SimpleInLanguage ("ALBUM", "VieuxAlbum", "fre"), SimpleTag ("ALBUM", "OldAlbum")));
		var file = MatroskaFile.Read (original).File!;
		Assert.AreEqual ("OldAlbum", file.Tag.Album);

		file.Tag.Album = "NewAlbum";

		var saved = file.Render (original).ToArray ();
		Assert.AreEqual ("NewAlbum", MatroskaFile.Read (saved).File!.Tag.Album);
		Assert.AreEqual (-1, saved.AsSpan ().IndexOf ("OldAlbum"u8), "the value read is still there");
		Assert.IsGreaterThanOrEqualTo (0, saved.AsSpan ().IndexOf ("VieuxAlbum"u8), "the set deleted the French value");
		var reread = MatroskaFile.Read (saved).File!.Tag;
		reread.Album = null;
		Assert.IsNull (reread.Album);
	}

	// One language is read (#292). Language tags compare case-insensitively (RFC 5646 §2.1.1: "en-US" and "en-us" are
	// one), and an empty TagLanguage is its default "und" (RFC 8794 §6.1: an empty element takes its default value),
	// so the undetermined value is the one read over a French one stored first.
	[TestMethod]
	[DataRow ("bcp47 case", "A|B")]
	[DataRow ("empty language", "Old")]
	[DataRow ("upper UND", "Old")]
	public void LanguageRead_IgnoresCaseAndReadsAnEmptyLanguageAsUnd (string shape, string expected)
	{
		var original = shape switch {
			"bcp47 case" => AlbumLayout (null, Untargeted (SimpleInBcp47 ("ARTIST", "A", "en-US"), SimpleInBcp47 ("ARTIST", "B", "en-us"))),
			"empty language" => AlbumLayout (null, Untargeted (SimpleInLanguage ("ARTIST", "Vieux", "fre"), SimpleInLanguage ("ARTIST", "Old", ""))),
			_ => AlbumLayout (null, Untargeted (SimpleInLanguage ("ARTIST", "Vieux", "fre"), SimpleInLanguage ("ARTIST", "Old", "UND"))),
		};

		var performers = MatroskaFile.Read (original).File!.Tag.Performers;

		Assert.AreEqual (expected, string.Join ("|", performers));
	}

	// The getter reads one language, looked for in the Tag of the first value (ReadTags): at target 50 the French
	// "Ravel" is read, and "Debussy" in the next Tag is not a version of it. The target-70 sort sorts "Debussy", a
	// value the getter does not read, so it is not this field's sort.
	[TestMethod]
	public void SortOfAValueTheGetterDoesNotRead_IsNotTheSort ()
	{
		var original = AlbumLayout (null,
			TagElement (50, SimpleInLanguage ("COMPOSER", "Ravel", "fre")),
			TagElement (50, SimpleTag ("COMPOSER", "Debussy")),
			TagElement (70, SimpleTag ("COMPOSER", "Debussy"), SimpleTag ("COMPOSER_SORT", "Debussy, Claude")));

		var tag = MatroskaFile.Read (original).File!.Tag;

		CollectionAssert.AreEqual (RavelOnly, tag.Composers);
		Assert.IsNull (tag.ComposerSort);
	}

	static readonly string[] RavelOnly = ["Ravel"];

	[TestMethod]
	public void ArtistSet_KeepsANonDefaultValueTheGetterNeverRead ()
	{
		var original = AlbumLayout (null, Untargeted (SimpleTag ("ARTIST", "Old"), SimpleTag ("ARTIST", "Alternate", isDefault: false)));
		var file = MatroskaFile.Read (original).File!;

		file.Tag.Artist = "New";

		var saved = file.Render (original).ToArray ();
		CollectionAssert.AreEqual (NewOnlyValue, MatroskaFile.Read (saved).File!.Tag.Performers);
		Assert.IsGreaterThanOrEqualTo (0, saved.AsSpan ().IndexOf ("Alternate"u8), "the set deleted the TagDefault 0 value");
	}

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

		// ffmpeg -metadata artist-fre=Vieux -metadata artist=Old writes ARTIST[fre] then an ARTIST with no
		// language. ffprobe 9.1 (`ffprobe -show_entries format_tags`), exiftool 13.55 and MediaInfo v26.10
		// all show Artist = Old. The undetermined value is the one a getter reads, whichever is stored first.
		CollectionAssert.AreEqual (OldOnly, MatroskaFile.Read (original).File!.Tag.Performers, shape);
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

	// ARTIST[fre]=Vieux stored first, then ARTIST with no language = Old. Readers show Artist = Old
	// (ffprobe 9.1 format tag ARTIST=Old, exiftool 13.55 Artist : Old, MediaInfo v26.10 Performer = Old,
	// on `ffmpeg -f lavfi -i sine=duration=1 -c:a libopus -metadata artist-fre=Vieux -metadata artist=Old`).
	[TestMethod]
	public void Artist_FrenchValueStoredFirst_ReadsTheUndeterminedValue ()
	{
		var original = AlbumLayout (null, Untargeted (SimpleInLanguage ("ARTIST", "Vieux", "fre"), SimpleTag ("ARTIST", "Old")));

		var tag = MatroskaFile.Read (original).File!.Tag;

		Assert.AreEqual ("Old", tag.Artist);
		CollectionAssert.AreEqual (OldOnly, tag.Performers);
	}

	// Setting Artist replaces the undetermined value and leaves the other language (RFC 9559 §5.1.8.1.2.2:
	// a missing TagLanguage is undetermined, the value the readers show as the field).
	[TestMethod]
	public async Task Artist_Set_ReplacesTheUndeterminedValueAndKeepsFrench ()
	{
		var original = AlbumLayout (null, Untargeted (SimpleInLanguage ("ARTIST", "Vieux", "fre"), SimpleTag ("ARTIST", "Old")));

		var saved = await EditAndSave (original, "path", tag => tag.Artist = "New");

		var texts = LanguageTexts (saved, "ARTIST");
		CollectionAssert.Contains (texts, "und=New");
		CollectionAssert.Contains (texts, "fre=Vieux");
		Assert.AreEqual ("New", MatroskaFile.Read (saved).File!.Tag.Artist);
	}

	// TagLanguage is omitted when the value is undetermined (RFC 9559 §5.1.8.1.2.2, default "und").
	static List<string> LanguageTexts (byte[] file, string name)
	{
		Assert.IsTrue (TrySegmentBody (file, out var body, out _));
		var texts = new List<string> ();
		foreach (var tags in Children (body, MatroskaIds.Tags)) {
			foreach (var tag in Children (tags, MatroskaIds.Tag)) {
				foreach (var simple in Children (tag, MatroskaIds.SimpleTag)) {
					var tagName = Children (simple, MatroskaIds.TagName);
					var text = Children (simple, MatroskaIds.TagString);
					if (tagName.Count != 1 || Encoding.UTF8.GetString (tagName[0]) != name || text.Count != 1)
						continue;
					var language = Children (simple, MatroskaIds.TagLanguage);
					var code = language.Count == 1 ? Encoding.ASCII.GetString (language[0]) : "und";
					texts.Add (code + "=" + Encoding.UTF8.GetString (text[0]));
				}
			}
		}

		return texts;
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
