// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Text;
using TagLibSharp2.Core;
using TagLibSharp2.Mp4;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.Tests.Kit;
using TagLibSharp2.Xiph;

namespace TagLibSharp2.Tests.Mp4;

/// <summary>
/// An MP4 list field keeps every value (#283): each value is one <c>data</c> atom of the item, and each <c>data</c> atom
/// of an item is one value, as ffprobe, ExifTool, MediaInfo and mutagen read them. A single-value getter reads the first
/// value, as the other tag types do, and writing back what a getter read changes nothing.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Mp4")]
public class Mp4MultiValueTests
{
	const int Utf8 = 1;
	const string Path = "/music/multi.m4a";

	// The list members and the ilst item each one is stored in.
	static readonly (string Member, string Atom)[] Members = [
		("Performers", "©ART"), ("AlbumArtists", "aART"), ("Composers", "©wrt"), ("Genres", "©gen"),
		("PerformersSort", "soar"), ("AlbumArtistsSort", "soaa"), ("ComposersSort", "soco"),
	];

	static readonly string[][] ValueSets = [
		["One"], ["One", "Two"], ["One", "Two", "Three"], ["A; B", "C"], ["Ünï", "日本"],
	];

	static readonly string[] OfOneTwo = ["One", "Two"];
	static readonly string[] OfFfAFfB = ["FfA;FfB"];
	static readonly string[] OfNew = ["New"];
	static readonly string[] OfRock = ["Rock"];
	static readonly string[] OfRockJazz = ["Rock", "Jazz"];
	static readonly string[] OfQ1Q2 = ["Q1", "Q2"];
	static readonly string[] OfC1C2 = ["C1", "C2"];
	static readonly string[] OfP1P2 = ["P1", "P2"];
	static readonly string[] OfG1G2 = ["G1", "G2"];
	static readonly string[] OfA1A2 = ["A1", "A2"];
	static readonly string[] OfS1S2 = ["S1", "S2"];
	static readonly string[] OfOld1 = ["Old1"];

	static readonly string[] Entries = ["span", "stream", "path"];

	public static IEnumerable<object[]> Rows () =>
		from member in Members
		from values in ValueSets
		from entry in Entries
		select new object[] { member.Member, member.Atom, string.Join ("|", values), entry };

	[TestMethod]
	[DynamicData (nameof (Rows))]
	public void AList_SurvivesASave_OneDataAtomPerValue (string member, string atom, string joined, string entry)
	{
		var values = joined.Split ('|');
		var fs = new MockFileSystem ();
		var original = TestBuilders.Mp4.CreateWithIlstAtoms (TestBuilders.Mp4.CreateIlstChild ("©nam", Utf8, "Title"u8.ToArray ()));
		fs.AddFile (Path, original);
		var file = Open (entry, original, fs);

		Set (file.Tag!, member, values);
		CollectionAssert.AreEqual (values, Get (file.Tag!, member), "before the save");
		var result = entry == "path" ? file.SaveToFile (fs) : file.SaveToFile (Path, original, fs);
		Assert.IsTrue (result.IsSuccess, result.Error);

		var saved = fs.ReadAllBytes (Path);
		var reread = (Mp4File)MediaFile.ReadFromData (saved, Path).File!;
		CollectionAssert.AreEqual (values, Get (reread.Tag!, member), "after the save");
		CollectionAssert.AreEqual (values, DataTexts (saved, atom), "data atoms on disk");
	}

	[TestMethod]
	[DataRow ("Performers", "©ART", "Artist")]
	[DataRow ("AlbumArtists", "aART", "AlbumArtist")]
	[DataRow ("Composers", "©wrt", "Composer")]
	[DataRow ("Genres", "©gen", "Genre")]
	[DataRow ("PerformersSort", "soar", "ArtistSort")]
	[DataRow ("AlbumArtistsSort", "soaa", "AlbumArtistSort")]
	[DataRow ("ComposersSort", "soco", "ComposerSort")]
	public void AnItemOfTwoDataAtoms_ReadsTwoValues_AndTheSingleGetterTheFirst (string member, string atom, string oneValue)
	{
		var data = WithItem (atom, "One", "Two");
		var file = (Mp4File)MediaFile.ReadFromData (data, Path).File!;

		CollectionAssert.AreEqual (OfOneTwo, Get (file.Tag!, member));
		Assert.AreEqual ("One", typeof (Tag).GetProperty (oneValue)!.GetValue (file.Tag));
	}

	[TestMethod]
	[DataRow ("©ART", "Performers", "Artist")]
	[DataRow ("aART", "AlbumArtists", "AlbumArtist")]
	[DataRow ("©wrt", "Composers", "Composer")]
	[DataRow ("©gen", "Genres", "Genre")]
	[DataRow ("soar", "PerformersSort", "ArtistSort")]
	[DataRow ("soaa", "AlbumArtistsSort", "AlbumArtistSort")]
	[DataRow ("soco", "ComposersSort", "ComposerSort")]
	public void WritingBackWhatWasRead_ChangesNothing (string atom, string member, string oneValue)
	{
		// Type 0 (implicit) atoms too: a rewrite would give them type 1, so only leaving the item alone keeps its bytes.
		foreach (var data in new[] { WithItem (atom, "One", "Two"), WithItem (atom, "One; Two"), WithItem (atom, "One"), WithTypedItem (atom, 0, "One", "Two") }) {
			foreach (var write in new Action<Tag>[] {
				tag => Set (tag, member, Get (tag, member)),
				tag => typeof (Tag).GetProperty (oneValue)!.SetValue (tag, typeof (Tag).GetProperty (oneValue)!.GetValue (tag)),
			}) {
				var fs = new MockFileSystem ();
				fs.AddFile (Path, data);
				var file = (Mp4File)MediaFile.Read (Path, fs).File!;
				write (file.Tag!);
				Assert.IsTrue (file.SaveToFile (fs).IsSuccess);
				CollectionAssert.AreEqual (data, fs.ReadAllBytes (Path), $"{atom} {member}/{oneValue} on {DataTexts (data, atom).Count} atom(s)");
			}
		}
	}

	[TestMethod]
	public void OneDataAtomHoldingASeparator_IsOneValue ()
	{
		var file = (Mp4File)MediaFile.ReadFromData (WithItem ("©ART", "FfA;FfB"), Path).File!;

		CollectionAssert.AreEqual (OfFfAFfB, file.Tag!.Performers);
		Assert.AreEqual ("FfA;FfB", file.Tag.Artist);
	}

	[TestMethod]
	public void SettingTheSingleValue_ReplacesEveryValue ()
	{
		var fs = new MockFileSystem ();
		fs.AddFile (Path, WithItem ("©ART", "One", "Two"));
		var file = (Mp4File)MediaFile.Read (Path, fs).File!;

		file.Tag!.Artist = "New";
		Assert.IsTrue (file.SaveToFile (fs).IsSuccess);

		CollectionAssert.AreEqual (OfNew, DataTexts (fs.ReadAllBytes (Path), "©ART"));
	}

	[TestMethod]
	public void AnEmptyOrNullList_ClearsTheItem ()
	{
		foreach (var clear in new string[]?[] { null, [], [""] }) {
			var file = (Mp4File)MediaFile.ReadFromData (WithItem ("©ART", "One", "Two"), Path).File!;
			var input = WithItem ("©ART", "One", "Two");
			file.Tag!.Performers = clear!;
			Assert.IsEmpty (file.Tag.Performers);
			Assert.IsNull (file.Tag.Artist);

			// The item is gone from the saved file, not only from the object.
			Assert.AreNotEqual (-1, Find (input, "©ART"), "the input has no ©ART item");
			var rendered = file.Render (input).ToArray ();
			// A failed render is no bytes, in which nothing is found: the file is read again first.
			Assert.IsGreaterThan (0, rendered.Length, "the render failed");
			var again = MediaFile.ReadFromData (rendered, Path);
			Assert.IsTrue (again.IsSuccess, again.Error);
			Assert.AreEqual (MediaFormat.Mp4, again.Format);
			// With its last item gone the file may hold no tag at all.
			Assert.IsEmpty (((Mp4File)again.File!).Tag?.Performers ?? []);
			Assert.AreEqual (-1, Find (rendered, "©ART"), "a cleared list left its ©ART item in the saved file");
		}
	}

	[TestMethod]
	public void EmptyValuesInAList_AreNotWritten ()
	{
		var fs = new MockFileSystem ();
		fs.AddFile (Path, WithItem ("©nam", "Title"));
		var file = (Mp4File)MediaFile.Read (Path, fs).File!;

		file.Tag!.Performers = ["", "One", "", "Two"];
		Assert.IsTrue (file.SaveToFile (fs).IsSuccess);

		CollectionAssert.AreEqual (OfOneTwo, DataTexts (fs.ReadAllBytes (Path), "©ART"));
		Assert.AreEqual ("One", file.Tag.Artist);
	}

	[TestMethod]
	public void Genres_ReadTheNumericGenre_WhenNoTextGenreExists_AndAListReplacesIt ()
	{
		// gnre holds an ID3v1 genre code plus one (Apple, iTunes metadata "gnre").
		var data = TestBuilders.Mp4.CreateWithIlstAtoms (TestBuilders.Mp4.CreateIlstChild ("gnre", 0, [0, 18]));
		var fs = new MockFileSystem ();
		fs.AddFile (Path, data);
		var file = (Mp4File)MediaFile.Read (Path, fs).File!;
		CollectionAssert.AreEqual (OfRock, file.Tag!.Genres);

		file.Tag.Genres = file.Tag.Genres;
		Assert.IsTrue (file.SaveToFile (fs).IsSuccess);
		CollectionAssert.AreEqual (data, fs.ReadAllBytes (Path), "a write-back keeps gnre");
		file.Tag.Genre = file.Tag.Genre;
		Assert.IsTrue (file.SaveToFile (fs).IsSuccess);
		CollectionAssert.AreEqual (data, fs.ReadAllBytes (Path), "a single write-back keeps gnre");

		file.Tag.Genres = ["Rock", "Jazz"];
		Assert.IsTrue (file.SaveToFile (fs).IsSuccess);
		var saved = fs.ReadAllBytes (Path);
		CollectionAssert.AreEqual (OfRockJazz, DataTexts (saved, "©gen"));
		Assert.AreEqual (-1, Find (saved, "gnre"), "a new list removes gnre, which would read again once ©gen is cleared");
	}

	[TestMethod]
	public void Composers_ReadTheQuickTimeComposer_AndAListReplacesIt ()
	{
		var data = WithItem ("©com", "Q1", "Q2");
		var fs = new MockFileSystem ();
		fs.AddFile (Path, data);
		var file = (Mp4File)MediaFile.Read (Path, fs).File!;
		CollectionAssert.AreEqual (OfQ1Q2, file.Tag!.Composers);

		file.Tag.Composers = ["C1", "C2"];
		Assert.IsTrue (file.SaveToFile (fs).IsSuccess);
		var saved = fs.ReadAllBytes (Path);
		CollectionAssert.AreEqual (OfC1C2, DataTexts (saved, "©wrt"));
		Assert.AreEqual (-1, Find (saved, "©com"));
	}

	[TestMethod]
	public void AKeyedMeta_TakesAList_OneDataAtomPerValue ()
	{
		var data = TestBuilders.Mp4.CreateWithMdtaIlst (["artist"], TestBuilders.Mp4.CreateMdtaItem (1, "Old"));
		var fs = new MockFileSystem ();
		fs.AddFile (Path, data);
		var file = (Mp4File)MediaFile.Read (Path, fs).File!;

		file.Tag!.Performers = ["One", "Two"];
		Assert.IsTrue (file.SaveToFile (fs).IsSuccess);

		var reread = (Mp4File)MediaFile.ReadFromData (fs.ReadAllBytes (Path), Path).File!;
		CollectionAssert.AreEqual (OfOneTwo, reread.Tag!.Performers);

		// On disk: the keyed item (its type is the key's index, 1) holds one data atom per value, as an iTunes item does
		// (ffprobe shows two data atoms as "One;Two").
		byte[] item = [0, 0, 0, 1,
			.. TestBuilders.Mp4.CreateBox ("data", [0, 0, 0, Utf8, 0, 0, 0, 0, .. "One"u8]),
			.. TestBuilders.Mp4.CreateBox ("data", [0, 0, 0, Utf8, 0, 0, 0, 0, .. "Two"u8])];
		Assert.AreEqual (1, Kit.Bytes.Count (fs.ReadAllBytes (Path), item), "the keyed item does not hold the two values as two data atoms");
		Assert.AreEqual (0, Kit.Bytes.Count (fs.ReadAllBytes (Path), "Old"u8), "the replaced value is still in the file");
	}

	[TestMethod]
	public void CopyTo_AnMp4Tag_KeepsEveryValue ()
	{
		var source = new VorbisComment ("v");
		foreach (var (name, value) in new[] { ("ARTIST", "P1"), ("ARTIST", "P2"), ("GENRE", "G1"), ("GENRE", "G2"),
			("ALBUMARTIST", "A1"), ("ALBUMARTIST", "A2"), ("COMPOSER", "C1"), ("COMPOSER", "C2"),
			("ARTISTSORT", "S1"), ("ARTISTSORT", "S2") })
			source.AddField (name, value);
		var target = new Mp4Tag { Performers = ["Old1", "Old2", "Old3"] };

		source.CopyTo (target);

		CollectionAssert.AreEqual (OfP1P2, target.Performers);
		CollectionAssert.AreEqual (OfG1G2, target.Genres);
		CollectionAssert.AreEqual (OfA1A2, target.AlbumArtists);
		CollectionAssert.AreEqual (OfC1C2, target.Composers);
		CollectionAssert.AreEqual (OfS1S2, target.PerformersSort);
	}

	[TestMethod]
	public void CopyTo_AnEqualFirstValue_StillReplacesTheList ()
	{
		var source = new VorbisComment ("v");
		source.AddField ("ARTIST", "Old1");
		var target = new Mp4Tag { Performers = ["Old1", "Old2"] };

		source.CopyTo (target);

		CollectionAssert.AreEqual (OfOld1, target.Performers);
	}

	// Every list item at once: two-atom items, the gnre and ©com fallbacks and a two-atom freeform field.
	static byte[] HostileSeed () => TestBuilders.Mp4.CreateWithIlstAtoms (
		TestBuilders.Mp4.CreateBox ("©ART", [.. DataAtom ("One"), .. DataAtom ("Two")]),
		TestBuilders.Mp4.CreateBox ("©gen", [.. DataAtom ("Rock"), .. DataAtom ("Jazz")]),
		TestBuilders.Mp4.CreateIlstChild ("gnre", 0, [0, 18]),
		TestBuilders.Mp4.CreateBox ("©com", [.. DataAtom ("Q1"), .. DataAtom ("Q2")]),
		TestBuilders.Mp4.CreateBox ("soar", [.. DataAtom ("S1"), .. DataAtom ("S2")]),
		TestBuilders.Mp4.CreateFreeformAtom ("com.apple.iTunes", "MOOD", "Calm"));

	static byte[] DataAtom (string value) =>
		TestBuilders.Mp4.CreateBox ("data", [0, 0, 0, Utf8, 0, 0, 0, 0, .. Encoding.UTF8.GetBytes (value)]);

	// Reads every list and single member, writes each back, sets new lists and saves from the given bytes.
	static void ReadEditAndSave (Mp4File? file, byte[] originalData)
	{
		if (file?.Tag is not { } tag)
			return;
		foreach (var (member, _) in Members) {
			Set (tag, member, Get (tag, member));
			_ = typeof (Tag).GetProperty (member)!.GetValue (tag);
		}
		_ = (tag.Artist, tag.Genre, tag.Composer, tag.ArtistSort, tag.GetCustomField ("MOOD"));
		tag.Genre = tag.Genre;
		tag.Composer = tag.Composer;
		tag.Performers = ["N1", "N2"];
		tag.Genres = ["G1", "G2"];
		tag.Composers = ["C1", "C2"];
		tag.SetCustomField ("MOOD", "M1", "M2");
		_ = file.SaveToFile (Path, originalData, new MockFileSystem ());
	}

	[TestMethod]
	public void HostileBytes_ThroughEveryListMember_NeverThrow ()
	{
		var seed = HostileSeed ();
		Assert.AreEqual ("One|Two", string.Join ("|", ((Mp4File)MediaFile.ReadFromData (seed, Path).File!).Tag!.Performers));

		// Span read, stream read, and a save of a clean read given hostile original bytes.
		Action<byte[]>[] paths = [
			bytes => ReadEditAndSave (MediaFile.ReadFromData (bytes, Path).File as Mp4File, bytes),
			bytes => ReadEditAndSave (MediaFile.Read (new MemoryStream (bytes), Path).File as Mp4File, bytes),
			bytes => ReadEditAndSave ((Mp4File)MediaFile.ReadFromData (seed, Path).File!, bytes),
		];
		foreach (var path in paths) {
			Assert.AreEqual (seed.Length + 1, Hostile.EveryTruncation (seed, path));
			Assert.IsGreaterThan (0, Hostile.ByteFlips (seed, path));
		}
	}

	static Mp4File Open (string entry, byte[] data, MockFileSystem fs) => entry switch {
		"span" => (Mp4File)MediaFile.ReadFromData (data, Path).File!,
		"stream" => (Mp4File)MediaFile.Read (new MemoryStream (data), Path).File!,
		_ => (Mp4File)MediaFile.Read (Path, fs).File!,
	};

	static string[] Get (Tag tag, string member) =>
		(string[]?)typeof (Tag).GetProperty (member)!.GetValue (tag) ?? [];

	static void Set (Tag tag, string member, string[]? values) =>
		typeof (Tag).GetProperty (member)!.SetValue (tag, values);

	// A file whose ilst holds an item of one UTF-8 data atom per value.
	static byte[] WithItem (string atom, params string[] values) => WithTypedItem (atom, Utf8, values);

	// The same with data atoms of another type code.
	static byte[] WithTypedItem (string atom, byte type, params string[] values)
	{
		var children = values.SelectMany (value => TestBuilders.Mp4.CreateBox ("data", [0, 0, 0, type, 0, 0, 0, 0, .. Encoding.UTF8.GetBytes (value)])).ToArray ();
		return TestBuilders.Mp4.CreateWithIlstAtoms (TestBuilders.Mp4.CreateBox (atom, children));
	}

	// The texts of the data atoms of the first item named atom.
	static List<string> DataTexts (byte[] file, string atom)
	{
		var texts = new List<string> ();
		var at = Find (file, atom);
		if (at < 0)
			return texts;
		var end = at - 4 + (int)BinaryPrimitives.ReadUInt32BigEndian (file.AsSpan (at - 4));
		for (var child = at + 4; child + 8 <= end;) {
			var size = (int)BinaryPrimitives.ReadUInt32BigEndian (file.AsSpan (child));
			if (file.AsSpan (child + 4, 4).SequenceEqual ("data"u8))
				texts.Add (Encoding.UTF8.GetString (file, child + 16, size - 16));
			child += size;
		}
		return texts;
	}

	static readonly string[] ExpectedAliasComposers = ["Bach", "Vivaldi"];

	[TestMethod]
	public void WriteBack_OnAliasAtoms_KeepsMultiValueAliasAndDoesNotMutate ()
	{
		var com = TestBuilders.Mp4.CreateBox ("©com", [
			.. TestBuilders.Mp4.CreateBox ("data", [0, 0, 0, Utf8, 0, 0, 0, 0, .. "Bach"u8]),
			.. TestBuilders.Mp4.CreateBox ("data", [0, 0, 0, Utf8, 0, 0, 0, 0, .. "Vivaldi"u8]),
		]);
		var cpy = TestBuilders.Mp4.CreateBox ("©cpy",
			TestBuilders.Mp4.CreateBox ("data", [0, 0, 0, Utf8, 0, 0, 0, 0, .. "2026"u8]));
		var st3 = TestBuilders.Mp4.CreateBox ("©st3",
			TestBuilders.Mp4.CreateBox ("data", [0, 0, 0, Utf8, 0, 0, 0, 0, .. "Sub"u8]));
		var conductor = TestBuilders.Mp4.CreateBox ("----", [
			.. TestBuilders.Mp4.CreateBox ("mean", [0, 0, 0, 0, .. "com.apple.iTunes"u8]),
			.. TestBuilders.Mp4.CreateBox ("name", [0, 0, 0, 0, .. "CONDUCTOR"u8]),
			.. TestBuilders.Mp4.CreateBox ("data", [0, 0, 0, Utf8, 0, 0, 0, 0, .. "Karajan"u8]),
			.. TestBuilders.Mp4.CreateBox ("data", [0, 0, 0, Utf8, 0, 0, 0, 0, .. "Bernstein"u8]),
		]);
		var data = TestBuilders.Mp4.CreateWithIlstAtoms (com, cpy, st3, conductor);

		var file = Mp4File.Read (data).File!;
		Assert.AreEqual ("Bach", file.Tag!.Composer);
		Assert.AreEqual ("2026", file.Tag.Copyright);
		Assert.AreEqual ("Sub", file.Tag.Subtitle);
		Assert.AreEqual ("Karajan", file.Tag.Conductor);

		// Writing back the value read must be a no-op and must not drop extra values or rewrite aliases.
		file.Tag.Composer = file.Tag.Composer;
		file.Tag.Copyright = file.Tag.Copyright;
		file.Tag.Subtitle = file.Tag.Subtitle;
		file.Tag.Conductor = file.Tag.Conductor;

		CollectionAssert.AreEqual (ExpectedAliasComposers, file.Tag.Composers);
		var rendered = file.Render (data).ToArray ();
		Assert.IsGreaterThan (0, Find (rendered, "©com"));
		Assert.AreEqual (-1, Find (rendered, "©wrt"));
		Assert.IsGreaterThan (0, Find (rendered, "©cpy"));
		Assert.AreEqual (-1, Find (rendered, "cprt"));
		Assert.IsGreaterThan (0, Find (rendered, "©st3"));
		Assert.AreEqual (-1, rendered.AsSpan ().IndexOf ("SUBTITLE"u8));
		Assert.IsGreaterThan (0, rendered.AsSpan ().IndexOf ("Bernstein"u8), "write-back on freeform must keep extra data atoms");
	}

	[TestMethod]
	public void GetFreeform_SkipsLeadingEmptyDataAtom ()
	{
		var conductor = TestBuilders.Mp4.CreateBox ("----", [
			.. TestBuilders.Mp4.CreateBox ("mean", [0, 0, 0, 0, .. "com.apple.iTunes"u8]),
			.. TestBuilders.Mp4.CreateBox ("name", [0, 0, 0, 0, .. "CONDUCTOR"u8]),
			.. TestBuilders.Mp4.CreateBox ("data", [0, 0, 0, Utf8, 0, 0, 0, 0]),
			.. TestBuilders.Mp4.CreateBox ("data", [0, 0, 0, Utf8, 0, 0, 0, 0, .. "Karajan"u8]),
		]);
		var data = TestBuilders.Mp4.CreateWithIlstAtoms (conductor);

		var file = Mp4File.Read (data).File!;
		Assert.AreEqual ("Karajan", file.Tag!.Conductor);
	}

	// The offset of the type of the first box named name.
	static int Find (byte[] file, string name)
	{
		var type = Encoding.Latin1.GetBytes (name);
		for (var i = 4; i + 4 <= file.Length; i++) {
			if (file.AsSpan (i, 4).SequenceEqual (type) && BinaryPrimitives.ReadUInt32BigEndian (file.AsSpan (i - 4)) >= 8)
				return i;
		}
		return -1;
	}
}
