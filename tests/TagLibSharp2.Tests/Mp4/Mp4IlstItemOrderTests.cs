// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Text;
using TagLibSharp2.Core;
using TagLibSharp2.Mp4;
using TagLibSharp2.Tests.Core;

namespace TagLibSharp2.Tests.Mp4;

/// <summary>
/// An MP4 ilst keeps its items in the order they were read (#252): a save with no edit writes them as they were, a
/// changed field stays in its item's place, and a new field goes after the others, in the order added. Standard atoms,
/// freeform (<c>----</c>) atoms, cover art and atoms the tag does not map share one order. So a save from the object
/// that saved before and a save from a fresh read of that save write the same bytes. QTFF sets no order for ilst items.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Mp4")]
public class Mp4IlstItemOrderTests
{
	const int Utf8 = 1;
	static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xD9];

	// An iTunes ilst whose kinds interleave: a standard atom, cover art, a freeform atom, an atom the tag does not map
	// ("orch"), and more standard atoms.
	static byte[] Itunes () => TestBuilders.Mp4.CreateWithIlstAtoms (
		TestBuilders.Mp4.CreateIlstChild ("©nam", Utf8, "Title"u8.ToArray ()),
		TestBuilders.Mp4.CreateCovrAtom (Jpeg, 13),
		TestBuilders.Mp4.CreateIlstChild ("©ART", Utf8, "Artist"u8.ToArray ()),
		TestBuilders.Mp4.CreateFreeformAtom ("com.apple.iTunes", "MOOD", "Calm"),
		TestBuilders.Mp4.CreateIlstChild ("orch", Utf8, "kept"u8.ToArray ()),
		TestBuilders.Mp4.CreateIlstChild ("©alb", Utf8, "Album"u8.ToArray ()),
		TestBuilders.Mp4.CreateIlstChild ("©gen", Utf8, "Genre"u8.ToArray ()),
		TestBuilders.Mp4.CreateIlstChild ("©cmt", Utf8, "Comment"u8.ToArray ()));

	// A QuickTime "mdta" meta, as ffmpeg writes it with -movflags use_metadata_tags.
	static byte[] Mdta () => TestBuilders.Mp4.CreateWithMdtaIlst (
		["title", "artist", "album", "genre", "comment"],
		TestBuilders.Mp4.CreateMdtaItem (1, "Title"),
		TestBuilders.Mp4.CreateMdtaItem (2, "Artist"),
		TestBuilders.Mp4.CreateMdtaItem (3, "Album"),
		TestBuilders.Mp4.CreateMdtaItem (4, "Genre"),
		TestBuilders.Mp4.CreateMdtaItem (5, "Comment"));

	// A QuickTime moov/meta with keys beside an iTunes udta/meta, as Apple software leaves an ffmpeg file: both metas
	// are written, so both keep their order.
	static byte[] BothMetas () => TestBuilders.Mp4.CreateWithKeyedMeta ("mdta",
		TestBuilders.Mp4.KeysPayload ("com.apple.quicktime.title", "com.apple.quicktime.artist", "com.apple.quicktime.genre"),
		[TestBuilders.Mp4.CreateMdtaItem (1, "Movie title"), TestBuilders.Mp4.CreateMdtaItem (2, "Artist"), TestBuilders.Mp4.CreateMdtaItem (3, "Genre")],
		inMovie: true,
		udtaExtra: TestBuilders.Mp4.CreateBox ("meta", [
			0, 0, 0, 0,
			.. TestBuilders.Mp4.CreateBox ("hdlr", [0, 0, 0, 0, 0, 0, 0, 0, .. "mdirappl"u8, 0, 0, 0, 0, 0, 0, 0, 0, 0]),
			.. TestBuilders.Mp4.CreateBox ("ilst", [
				.. TestBuilders.Mp4.CreateIlstChild ("©nam", Utf8, "Title"u8.ToArray ()),
				.. TestBuilders.Mp4.CreateIlstChild ("©alb", Utf8, "Album"u8.ToArray ()),
				.. TestBuilders.Mp4.CreateIlstChild ("©cmt", Utf8, "Comment"u8.ToArray ())])]));

	static readonly string[] Layouts = ["itunes", "mdta", "both"];

	static byte[] Build (string layout) => layout switch {
		"itunes" => Itunes (),
		"mdta" => Mdta (),
		_ => BothMetas ()
	};

	static readonly (string Name, Action<Tag> Apply)[] Edits = [
		("none", _ => { }),
		("set Title", t => t.Title = "New title"),
		("remove Title", t => t.Title = null),
		("remove Genre", t => t.Genre = null),
		("add Composer", t => t.Composer = "Composer"),
		("add Year", t => t.Year = "2001"),
		("add custom", t => t.SetCustomField ("NEWFIELD", "x")),
		("set custom MOOD", t => t.SetCustomField ("MOOD", "Loud")),
		("remove custom MOOD", t => t.RemoveCustomField ("MOOD")),
		("set pictures", t => t.Pictures = [new Mp4Picture ("image/png", PictureType.FrontCover, "", new BinaryData ([0x89, 0x50, 0x4E, 0x47]))]),
		("remove pictures", t => t.Pictures = []),
		("remove two, add three", t => { t.Title = null; t.Genre = null; t.Composer = "C"; t.Year = "2001"; t.Conductor = "D"; }),
	];

	public static IEnumerable<object[]> EditPairs =>
		from layout in Layouts
		from first in Enumerable.Range (0, Edits.Length)
		from second in Enumerable.Range (0, Edits.Length)
		select new object[] { layout, first, second };

	/// <summary>
	/// {iTunes ilst, mdta meta, mdta moov/meta beside an iTunes udta/meta} x {first edit} x {second edit}: the object that saved the first edit over its source
	/// saves the second as a fresh read of that file does.
	/// </summary>
	[TestMethod]
	[DynamicData (nameof (EditPairs))]
	public void SaveAfterSave_IsTheFreshReadsSave (string layout, int first, int second)
	{
		var files = new MockFileSystem ();
		files.AddFile ("/f.m4a", Build (layout));
		var file = Mp4File.ReadFromFile ("/f.m4a", files).File!;
		Edits[first].Apply (((IMediaFile)file).Tag!);
		Save (file, files);
		var fresh = new MockFileSystem ();
		fresh.AddFile ("/f.m4a", files.ReadAllBytes ("/f.m4a"));

		Edits[second].Apply (((IMediaFile)file).Tag!);
		Save (file, files);
		var reread = Mp4File.ReadFromFile ("/f.m4a", fresh).File!;
		Edits[second].Apply (((IMediaFile)reread).Tag!);
		Save (reread, fresh);

		var cell = $"{layout}: {Edits[first].Name}, then {Edits[second].Name}";
		CollectionAssert.AreEqual (Items (fresh.ReadAllBytes ("/f.m4a")), Items (files.ReadAllBytes ("/f.m4a")), cell);
		CollectionAssert.AreEqual (fresh.ReadAllBytes ("/f.m4a"), files.ReadAllBytes ("/f.m4a"), cell);
	}

	static readonly string[] SaveEntries = ["path", "async-path", "span", "async-span"];

	public static IEnumerable<object[]> EntryCases =>
		from layout in Layouts
		from entry in SaveEntries
		select new object[] { layout, entry };

	/// <summary>
	/// The removal saved over the source, then the field set again, on every save entry point: the object forgets the
	/// removed field once the file no longer holds it, as a fresh read does. A save to another path does not.
	/// </summary>
	[TestMethod]
	[DynamicData (nameof (EntryCases))]
	public void RemoveSaveSetAgain_OnEverySaveEntryPoint_IsTheFreshReadsSave (string layout, string entry)
	{
		var files = new MockFileSystem ();
		files.AddFile ("/f.m4a", Build (layout));
		var file = Mp4File.ReadFromFile ("/f.m4a", files).File!;
		((IMediaFile)file).Tag!.Title = null;
		SaveOn (entry, file, files, "/f.m4a");
		var fresh = new MockFileSystem ();
		fresh.AddFile ("/f.m4a", files.ReadAllBytes ("/f.m4a"));

		((IMediaFile)file).Tag!.Title = "Again";
		SaveOn (entry, file, files, "/f.m4a");
		var reread = Mp4File.ReadFromFile ("/f.m4a", fresh).File!;
		((IMediaFile)reread).Tag!.Title = "Again";
		SaveOn (entry, reread, fresh, "/f.m4a");

		CollectionAssert.AreEqual (fresh.ReadAllBytes ("/f.m4a"), files.ReadAllBytes ("/f.m4a"), $"{layout}, {entry}");
	}

	/// <summary>A clear saved to another path leaves the source as it was, so the object still sets the field where it was read.</summary>
	[TestMethod]
	[DataRow ("mdta")]
	[DataRow ("both")]
	public void RemoveSavedElsewhere_SetAgain_GoesBackWhereItWasRead (string layout)
	{
		var files = new MockFileSystem ();
		files.AddFile ("/f.m4a", Build (layout));
		var file = Mp4File.ReadFromFile ("/f.m4a", files).File!;
		((IMediaFile)file).Tag!.Title = null;
		SaveOn ("path", file, files, "/other.m4a");

		((IMediaFile)file).Tag!.Title = "Again";
		SaveOn ("path", file, files, "/other.m4a");

		var unsaved = Mp4File.ReadFromFile ("/f.m4a", files).File!;
		((IMediaFile)unsaved).Tag!.Title = null;
		((IMediaFile)unsaved).Tag!.Title = "Again";
		SaveOn ("path", unsaved, files, "/expected.m4a");
		CollectionAssert.AreEqual (files.ReadAllBytes ("/expected.m4a"), files.ReadAllBytes ("/other.m4a"), layout);
	}

	static void SaveOn (string entry, Mp4File file, MockFileSystem files, string path)
	{
		var source = files.ReadAllBytes (file.SourcePath!);
		var result = entry switch {
			"path" => file.SaveToFile (path, files),
			"async-path" => file.SaveToFileAsync (path, files).GetAwaiter ().GetResult (),
			"span" => file.SaveToFile (path, source, files),
			_ => file.SaveToFileAsync (path, source, files).GetAwaiter ().GetResult (),
		};
		Assert.IsTrue (result.IsSuccess, $"{entry}: {result.Error}");
	}

	/// <summary>A save with no edit writes the ilst as it was read, every kind in its place.</summary>
	[TestMethod]
	[DataRow ("itunes")]
	[DataRow ("mdta")]
	[DataRow ("both")]
	public void NoEditSave_KeepsTheItemsInTheirOrder (string layout)
	{
		var original = Build (layout);
		var files = new MockFileSystem ();
		files.AddFile ("/f.m4a", original);
		var file = Mp4File.ReadFromFile ("/f.m4a", files).File!;
		((IMediaFile)file).Tag!.Title = ((IMediaFile)file).Tag!.Title;

		Save (file, files);

		CollectionAssert.AreEqual (Items (original), Items (files.ReadAllBytes ("/f.m4a")), layout);
	}

	/// <summary>Where each edit puts the items of the iTunes ilst: a set field stays in its place, a new one goes last.</summary>
	[TestMethod]
	[DataRow ("set Title", new[] { "©nam", "covr", "©ART", "----:MOOD", "orch", "©alb", "©gen", "©cmt" })]
	[DataRow ("set custom MOOD", new[] { "©nam", "covr", "©ART", "----:MOOD", "orch", "©alb", "©gen", "©cmt" })]
	[DataRow ("set pictures", new[] { "©nam", "covr", "©ART", "----:MOOD", "orch", "©alb", "©gen", "©cmt" })]
	[DataRow ("remove two, add three", new[] { "covr", "©ART", "----:MOOD", "orch", "©alb", "©cmt", "©wrt", "©day", "----:CONDUCTOR" })]
	public void Edit_PutsItemsWhereTheRuleSays (string edit, string[] expected)
	{
		var files = new MockFileSystem ();
		files.AddFile ("/f.m4a", Itunes ());
		var file = Mp4File.ReadFromFile ("/f.m4a", files).File!;

		Edits.Single (e => e.Name == edit).Apply (((IMediaFile)file).Tag!);
		Save (file, files);

		CollectionAssert.AreEqual (expected, Items (files.ReadAllBytes ("/f.m4a")), edit);
	}

	/// <summary>Reading n items, removing half, adding one and rendering allocates linearly in n.</summary>
	[TestMethod]
	public void EditAndRender_AllocateLinearlyInTheItemCount ()
	{
		Kit.Bounds.AssertLinearAllocation (
			n => TestBuilders.Mp4.CreateWithIlstAtoms ([.. Enumerable.Range (0, n).Select (i => TestBuilders.Mp4.CreateFreeformAtom ("com.apple.iTunes", $"K{i:D6}", "v"))]),
			bytes => {
				var tag = Mp4File.Read (bytes).File!.Tag!;
				for (var i = 0; i < 2000; i += 2)
					tag.RemoveCustomField ($"K{i:D6}");
				tag.SetCustomField ("NEW", "x");
				_ = tag.Render ();
			},
			2000);
	}

	/// <summary>
	/// A read where a second meta overrides n freeform fields of the first allocates linearly in n (#252, review 1 B1):
	/// the field each override keeps is found by its id, not by a walk over every field. In both orders.
	/// </summary>
	[TestMethod]
	[DataRow (false)]
	[DataRow (true)]
	public void Read_SecondMetaOverridingEveryField_AllocatesLinearly (bool reverse)
	{
		Kit.Bounds.AssertLinearAllocation (
			n => OverriddenFreeform (n, reverse),
			bytes => _ = Mp4File.Read (bytes).File!.Tag!.Title,
			500);
	}

	// udta/meta (iTunes) with n freeform fields, and a keyed moov/meta holding a freeform atom for each of them.
	static byte[] OverriddenFreeform (int n, bool reverse)
	{
		var names = Enumerable.Range (0, n).Select (i => $"F{i:D6}").ToArray ();
		var movie = (reverse ? Enumerable.Reverse (names) : names).Select (name => TestBuilders.Mp4.CreateFreeformAtom ("com.apple.iTunes", name, "movie")).ToArray ();
		return TestBuilders.Mp4.CreateWithKeyedMeta ("mdta", TestBuilders.Mp4.KeysPayload ("com.apple.quicktime.title"), movie,
			inMovie: true,
			udtaExtra: TestBuilders.Mp4.CreateBox ("meta", [
				0, 0, 0, 0,
				.. TestBuilders.Mp4.CreateBox ("hdlr", [0, 0, 0, 0, 0, 0, 0, 0, .. "mdirappl"u8, 0, 0, 0, 0, 0, 0, 0, 0, 0]),
				.. TestBuilders.Mp4.CreateBox ("ilst", [.. names.SelectMany (name => TestBuilders.Mp4.CreateFreeformAtom ("com.apple.iTunes", name, "udta"))])]));
	}

	static readonly string[] RandomEdits = [
		"title=null", "title=T2", "genre=null", "genre=G2", "artist=null", "artist=A2", "cmt=null", "cmt=C2",
		"composer=A", "composer=B", "composer=null", "year=2001", "year=null", "custom=X", "custom=null",
		"pic", "pics", "nopic", "clear", "noop", "assign"];

	static readonly string[] RandomLayouts = ["itunes", "mdta", "both", "movie"];

	public static IEnumerable<object[]> RandomCases =>
		from layout in RandomLayouts
		from seed in Enumerable.Range (0, 60)
		select new object[] { layout, seed };

	/// <summary>
	/// Random sequences of up to three saves over the source, each after one to three edits, through a random one of the
	/// six save entry points, against a fresh read of the file before each step (review 1 B2; the reviewer's exhaustive
	/// two-step matrix runs offline). Every save of the object writes what the fresh read's save writes.
	/// </summary>
	[TestMethod]
	[DynamicData (nameof (RandomCases))]
	public void RandomSequence_EverySaveIsTheFreshReadsSave (string layout, int seed)
	{
		var rng = new Random (seed * 7919 + layout.Length);
		var files = new MockFileSystem ();
		files.AddFile ("/f.m4a", layout == "movie" ? MovieMeta () : Build (layout));
		var file = Mp4File.ReadFromFile ("/f.m4a", files).File!;
		var log = new List<string> ();
		for (var step = 0; step < 3; step++) {
			var fresh = new MockFileSystem ();
			fresh.AddFile ("/f.m4a", files.ReadAllBytes ("/f.m4a"));
			var reread = Mp4File.ReadFromFile ("/f.m4a", fresh).File!;
			var edits = Enumerable.Range (0, 1 + rng.Next (3)).Select (_ => RandomEdits[rng.Next (RandomEdits.Length)]).ToArray ();
			var entry = SaveEntries[rng.Next (SaveEntries.Length)];
			log.Add ($"[{string.Join (",", edits)}] {entry}");
			foreach (var edit in edits) {
				ApplyRandom (file, edit);
				ApplyRandom (reread, edit);
			}

			SaveOn (entry, file, files, "/f.m4a");
			SaveOn ("path", reread, fresh, "/f.m4a");
			CollectionAssert.AreEqual (fresh.ReadAllBytes ("/f.m4a"), files.ReadAllBytes ("/f.m4a"), $"{layout} seed {seed}: {string.Join (" SAVE ", log)}");
		}
	}

	static readonly BinaryData Png = new ([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0x0D]);

	static void ApplyRandom (Mp4File file, string edit)
	{
		var tag = ((IMediaFile)file).Tag!;
		switch (edit) {
			case "noop": break;
			case "clear": tag.Clear (); break;
			case "pic": tag.Pictures = [new Mp4Picture ("image/png", PictureType.FrontCover, "", Png)]; break;
			case "pics": tag.Pictures = [new Mp4Picture ("image/png", PictureType.BackCover, "", Png), new Mp4Picture ("image/jpeg", PictureType.FrontCover, "", new BinaryData (Jpeg))]; break;
			case "nopic": tag.Pictures = []; break;
			case "custom=X": tag.SetCustomField ("CUSTOM", "X"); break;
			case "custom=null": tag.RemoveCustomField ("CUSTOM"); break;
			// A tag assigned in place of the one read (its mapped fields replace the file's).
			case "assign": file.Tag = new Mp4Tag { Title = "Assigned", Comment = "C" }; break;
			default:
				var value = edit[(edit.IndexOf ('=') + 1)..] is "null" ? null : edit[(edit.IndexOf ('=') + 1)..];
				switch (edit[..edit.IndexOf ('=')]) {
					case "title": tag.Title = value; break;
					case "genre": tag.Genre = value; break;
					case "artist": tag.Artist = value; break;
					case "cmt": tag.Comment = value; break;
					case "composer": tag.Composer = value; break;
					default: tag.Year = value; break;
				}

				break;
		}
	}

	// A keyed meta in moov/meta and no udta/meta, as QuickTime writes it (qt-artwork.mov, review 1 N2).
	static byte[] MovieMeta () => TestBuilders.Mp4.CreateWithKeyedMeta ("mdta",
		TestBuilders.Mp4.KeysPayload ("com.apple.quicktime.title", "com.apple.quicktime.artist"),
		[TestBuilders.Mp4.CreateMdtaItem (1, "Movie title"), TestBuilders.Mp4.CreateMdtaItem (2, "Artist")],
		inMovie: true, udtaExtra: null);

	/// <summary>
	/// A save over the source is recognised by what the source holds, not by the path string or the file system object
	/// (review 1 N1, #179's rule): the path spelled with a "." segment, and the default file system passed explicitly
	/// after a read with none. Then a removed field set again writes what a fresh read writes.
	/// </summary>
	[TestMethod]
	[DataRow ("mdta", "dot")]
	[DataRow ("mdta", "default-fs")]
	[DataRow ("both", "dot")]
	[DataRow ("both", "default-fs")]
	public void SaveOverTheSource_UnderAnySpelling_IsTheFreshReadsSave (string layout, string spelling)
	{
		var dir = Path.Combine (Path.GetTempPath (), "tls2-adopt-" + Guid.NewGuid ().ToString ("N"));
		Directory.CreateDirectory (dir);
		try {
			var path = Path.Combine (dir, "a.m4a");
			File.WriteAllBytes (path, Build (layout));
			var file = Mp4File.ReadFromFile (path).File!;
			((IMediaFile)file).Tag!.Artist = null;
			var first = spelling == "dot"
				? file.SaveToFile (Path.Combine (dir, ".", "a.m4a"))
				: file.SaveToFile (path, DefaultFileSystem.Instance);
			Assert.IsTrue (first.IsSuccess, first.Error);
			var freshPath = Path.Combine (dir, "b.m4a");
			File.Copy (path, freshPath);

			((IMediaFile)file).Tag!.Artist = "Again";
			Assert.IsTrue (file.SaveToFile ().IsSuccess);
			var fresh = Mp4File.ReadFromFile (freshPath).File!;
			((IMediaFile)fresh).Tag!.Artist = "Again";
			Assert.IsTrue (fresh.SaveToFile ().IsSuccess);

			CollectionAssert.AreEqual (File.ReadAllBytes (freshPath), File.ReadAllBytes (path), $"{layout}, {spelling}");
		} finally {
			Directory.Delete (dir, recursive: true);
		}
	}

	/// <summary>
	/// Clear and an assigned tag start the cover art's place again (review 1 N5): pictures set after them go after the
	/// fields set before them, as in the order given.
	/// </summary>
	[TestMethod]
	[DataRow ("clear")]
	[DataRow ("assign")]
	public void ClearOrAssign_PicturesSetAfterATitleGoAfterIt (string how)
	{
		var files = new MockFileSystem ();
		files.AddFile ("/f.m4a", Itunes ());
		var file = Mp4File.ReadFromFile ("/f.m4a", files).File!;
		var picture = new Mp4Picture ("image/png", PictureType.FrontCover, "", Png);
		if (how == "clear") {
			file.Tag!.Clear ();
			file.Tag.Title = "First";
			file.Tag.Pictures = [picture];
		} else {
			var assigned = new Mp4Tag { Title = "First" };
			assigned.Pictures = [picture];
			file.Tag = assigned;
		}

		Save (file, files);

		var items = Items (files.ReadAllBytes ("/f.m4a"));
		Assert.IsLessThan (Array.IndexOf (items, "covr"), Array.IndexOf (items, "©nam"), $"{how}: {string.Join (",", items)}");
	}

	/// <summary>
	/// The tag the file read keeps its identity across a save over the source, so a reference taken before the save
	/// still edits the file (the state is adopted into it, not swapped for a new object).
	/// </summary>
	[TestMethod]
	[DataRow ("itunes")]
	[DataRow ("both")]
	public void SaveOverTheSource_KeepsTheReadTagLive (string layout)
	{
		var files = new MockFileSystem ();
		files.AddFile ("/f.m4a", Build (layout));
		var file = Mp4File.ReadFromFile ("/f.m4a", files).File!;
		var tag = file.Tag!;
		tag.Title = "One";
		Save (file, files);

		tag.Title = "Two";
		Save (file, files);

		Assert.AreSame (tag, file.Tag, layout);
		Assert.AreEqual ("Two", Mp4File.Read (files.ReadAllBytes ("/f.m4a")).File!.Tag!.Title, layout);
	}

	/// <summary>
	/// AdoptStateOf takes every field of the tag read back (review 1 B2): a state field added later and not adopted
	/// would leave the object describing the file before the save.
	/// </summary>
	[TestMethod]
	public void AdoptStateOf_TakesEveryField ()
	{
		var target = Mp4File.Read (Mdta ()).File!.Tag!;
		var source = Mp4File.Read (BothMetas ()).File!.Tag!;

		target.AdoptStateOf (source);

		foreach (var field in typeof (Mp4Tag).GetFields (System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)) {
			var mine = field.GetValue (target);
			var theirs = field.GetValue (source);
			Assert.IsTrue (field.FieldType.IsValueType ? Equals (mine, theirs) : ReferenceEquals (mine, theirs), field.Name);
		}
	}

	static void Save (Mp4File file, MockFileSystem files)
	{
		var result = file.SaveToFile (files);
		Assert.IsTrue (result.IsSuccess, result.Error);
	}

	/// <summary>The children of the file's moov/udta/meta/ilst, as their type, and "----:name" for a freeform atom.</summary>
	static string[] Items (byte[] file)
	{
		var ilst = Find (file, 0, file.Length, ["moov", "udta", "meta", "ilst"]);
		var items = new List<string> ();
		for (var pos = ilst.Start; pos + 8 <= ilst.End;) {
			var size = (int)BinaryPrimitives.ReadUInt32BigEndian (file.AsSpan (pos));
			var type = Encoding.Latin1.GetString (file, pos + 4, 4);
			if (type == "----") {
				var name = Find (file, pos + 8, pos + size, ["name"]);
				type += ":" + Encoding.UTF8.GetString (file, name.Start + 4, name.End - name.Start - 4);
			} else if (type[0] == '\0') {
				type = "key" + BinaryPrimitives.ReadUInt32BigEndian (file.AsSpan (pos + 4));
			}

			items.Add (type);
			pos += size;
		}

		return [.. items];
	}

	static (int Start, int End) Find (byte[] file, int start, int end, string[] path)
	{
		for (var pos = start; pos + 8 <= end;) {
			var size = (int)BinaryPrimitives.ReadUInt32BigEndian (file.AsSpan (pos));
			var type = Encoding.Latin1.GetString (file, pos + 4, 4);
			if (type == path[0]) {
				// udta/meta is a full atom (version and flags before its children); moov/meta is not.
				var content = pos + 8 + (type == "meta" && Encoding.Latin1.GetString (file, pos + 16, 4) == "hdlr" ? 4 : 0);
				return path.Length == 1 ? (content, pos + size) : Find (file, content, pos + size, path[1..]);
			}

			pos += size;
		}

		throw new AssertFailedException ("no " + string.Join ("/", path));
	}
}
