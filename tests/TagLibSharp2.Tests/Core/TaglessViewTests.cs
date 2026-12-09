// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Dff;
using TagLibSharp2.Dsf;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// The tag view of a tagless file, on every format whose files can be tagless and that can store text, every entry
/// point and every save. An edit that leaves nothing to store saves exactly what a save with no edit saves: the view
/// writes no empty tag. An edit that stores a value reads back with that value.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public class TaglessViewTests
{
	// Edits after which the file holds no value, whatever the format.
	static readonly string[] NoValueEdits = ["none", "null", "clear", "write-back", "set-then-clear", "custom-then-remove", "custom-refused", "set-then-clear-all"];

	// A tag the view created and the caller emptied through the stored-tag property, on the formats whose view
	// creates one: the save writes nothing for it, though it is still stored in memory.
	const string EmptiedDirectly = "set-then-empty-stored";

	// Edits that store a value when the format takes it.
	static readonly string[] ValueEdits = ["custom", "set-values"];

	const string Title = "新标题 Ünï 😀";
	static readonly string[] Performers = ["Ä", "Б"];

	// Formats that keep one artist, for a tagged file as well: the AVI INFO IART chunk (ffprobe and ExifTool read INFO
	// in AVI, not its ID3) and the Audible dictionary's author are one string each. An MP4 ©ART keeps one data atom per
	// artist (#283).
	static readonly string[] FirstPerformer = ["Ä"];
	static readonly string[] OneArtist = ["avi", "aa"];

	// The MediaFile entry points, and the format's own read from bytes.
	static readonly string[] Entries = [.. SkipPicturesFixtures.Entries, "own"];

	// The formats whose files can have no tag at all; the rest always carry a tag structure.
	static readonly string[] CanBeTagless = ["mp3", "aac", "mpg", "wav", "aiff", "flac", "dsf", "dff", "wv", "ape", "mpc", "m4a"];

	public static IEnumerable<object[]> Cases =>
		from fixture in TaglessFixtures.All.Keys
		from entry in Entries
		where Saves (fixture, entry)
		from edit in NoValueEdits.Concat (ValueEdits).Concat (CanBeTagless.Contains (fixture) ? [EmptiedDirectly] : [])
		from save in SaveMethods (entry)
		select new object[] { fixture, entry, edit, save };

	[TestMethod]
	[DynamicData (nameof (Cases))]
	public void TaglessView_SavesWhatTheEditStores (string fixture, string entry, string edit, string save)
	{
		var original = TaglessFixtures.All[fixture].Build ();
		var untouched = SaveAfter (fixture, entry, "none", save, original, out _);

		var saved = SaveAfter (fixture, entry, edit, save, original, out var stored);

		if (!stored) {
			CollectionAssert.AreEqual (untouched, saved);
			return;
		}

		var reread = MediaFile.ReadFromData (saved, "saved" + TaglessFixtures.All[fixture].Extension);
		Assert.IsTrue (reread.IsSuccess, reread.Error);
		AssertStored (fixture, edit, reread.Tag!);
	}

	static void AssertStored (string fixture, string edit, Tag tag)
	{
		switch (edit) {
			case "custom":
				Assert.AreEqual ("Calm", string.Join ("|", tag.GetCustomField ("MOOD")));
				break;
			case "set-values":
				Assert.AreEqual (Title, tag.Title);
				Assert.AreEqual (string.Join ("|", OneArtist.Contains (fixture) ? FirstPerformer : Performers), string.Join ("|", tag.Performers), fixture);
				break;
			default:
				throw new ArgumentOutOfRangeException (nameof (edit), edit, "not an edit that stores a value");
		}
	}


	public static IEnumerable<object[]> EmptyCases =>
		from fixture in CanBeTagless
		from entry in Entries
		from edit in NoValueEdits
		select new object[] { fixture, entry, edit };

	// The view of a file with no tag is empty and of no tag type, and an edit that leaves no value stores no tag, in
	// memory as on disk: every stored-tag property stays null.
	[TestMethod]
	[DynamicData (nameof (EmptyCases))]
	public void TaglessView_StaysEmptyAndOfNoTagType (string fixture, string entry, string edit)
	{
		var original = TaglessFixtures.All[fixture].Build ();
		var file = Read (fixture, entry, original, new MockFileSystem ());

		Edit (file, edit);

		TaglessFixtures.AssertStoresNoTag (file);
		// Every one of these formats stores custom fields (ID3v2 TXXX, Vorbis, APEv2, MP4 freeform).
		Assert.IsTrue (file.Tag!.SupportsCustomFields, "SupportsCustomFields");
	}

	// A WAV or AIFF file read from a stream or from bytes keeps no copy of its sound, and every save of it is refused,
	// tagged or not.
	static bool Saves (string fixture, string entry) =>
		!(fixture is "wav" or "aiff" && entry is "stream" or "noseek" or "data" or "async-stream");

	// A path save reads the file it was read from, so it applies to a file read from a path.
	static IEnumerable<string> SaveMethods (string entry) =>
		entry is "path" or "async-path" ? ["render", "path", "async"] : ["render"];

	static byte[] SaveAfter (string fixture, string entry, string edit, string save, byte[] original, out bool stored)
	{
		var files = new MockFileSystem ();
		var file = Read (fixture, entry, original, files);
		stored = Edit (file, edit);
		return Save (file, original, save, files);
	}

	static IMediaFile Read (string fixture, string entry, byte[] bytes, MockFileSystem files)
	{
		var tagless = TaglessFixtures.All[fixture];
		if (entry == "own")
			return (IMediaFile)tagless.ReadOwn (bytes)!;
		var result = SkipPicturesFixtures.Read (bytes, "file" + tagless.Extension, entry, skip: false, files);
		Assert.IsTrue (result.IsSuccess, result.Error);
		return (IMediaFile)result.File!;
	}

	// Each edit reads file.Tag again for every statement, as a caller would. True when the edit stored a value.
	static bool Edit (IMediaFile file, string edit)
	{
		switch (edit) {
			case "custom": {
					// The view says what the write does: a caller checks SupportsCustomFields first.
					var supports = file.Tag!.SupportsCustomFields;
					var stored = file.Tag.SetCustomField ("MOOD", "Calm");
					Assert.AreEqual (supports, stored, "SupportsCustomFields");
					return stored;
				}
			case "set-values":
				file.Tag!.Title = Title;
				file.Tag.Performers = Performers;
				return true;
			case "none":
				break;
			case "null":
				file.Tag!.Title = null;
				break;
			case "clear":
				file.Tag!.Clear ();
				break;
			case "write-back":
				file.Tag!.Title = file.Tag.Title;
				file.Tag.Performers = file.Tag.Performers;
				file.Tag.Genres = file.Tag.Genres;
				file.Tag.Pictures = file.Tag.Pictures;
				break;
			case "set-then-clear":
				file.Tag!.Title = "Temporary";
				file.Tag.Performers = ["A", "B"];
				file.Tag.Title = null;
				file.Tag.Performers = [];
				break;
			case "custom-then-remove":
				file.Tag!.SetCustomField ("MOOD", "Calm");
				file.Tag.RemoveCustomField ("MOOD");
				break;
			case "set-then-clear-all":
				file.Tag!.Title = "Temporary";
				file.Tag.Clear ();
				break;
			case "set-then-empty-stored":
				// Emptied through the stored-tag property (file.Id3v2Tag and the like), not through the view.
				file.Tag!.Title = "Temporary";
				foreach (var stored in StoredTags (file))
					stored.Clear ();
				break;
			case "custom-refused":
				// Every format refuses an empty name (CustomFieldValues.IsUsableName).
				Assert.IsFalse (file.Tag!.SetCustomField ("", "Calm"));
				break;
			default:
				throw new ArgumentOutOfRangeException (nameof (edit), edit, "unknown edit");
		}

		return false;
	}

	static List<Tag> StoredTags (IMediaFile file) =>
		TaglessFixtures.StoredTagProperties (file).Select (p => p.GetValue (file) as Tag).OfType<Tag> ().ToList ();

	// DSF and DFF read from a path or a stream leave the sound where it is, so their render is a save from the bytes.
	static byte[] Save (IMediaFile file, byte[] original, string save, MockFileSystem files)
	{
		var result = save switch {
			"render" => file switch {
				DsfFile dsf => dsf.SaveToFile ("/saved", original, files),
				DffFile dff => dff.SaveToFile ("/saved", original, files),
				_ => (FileWriteResult?)null
			},
			"path" => (FileWriteResult)file.GetType ().GetMethod ("SaveToFile", [typeof (string), typeof (IFileSystem)])!
				.Invoke (file, ["/saved", files])!,
			"async" => ((Task<FileWriteResult>)file.GetType ().GetMethod ("SaveToFileAsync", [typeof (string), typeof (IFileSystem), typeof (CancellationToken)])!
				.Invoke (file, ["/saved", files, CancellationToken.None])!).GetAwaiter ().GetResult (),
			_ => throw new ArgumentOutOfRangeException (nameof (save), save, "unknown save")
		};
		if (result is null)
			return SkipPicturesFixtures.Render (file, original)!;
		Assert.IsTrue (result.Value.IsSuccess, result.Value.Error);
		return files.ReadAllBytes ("/saved");
	}
}
