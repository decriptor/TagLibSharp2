// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Matroska;
using TagLibSharp2.Xiph;
using static TagLibSharp2.Tests.TestBuilders.Matroska;

namespace TagLibSharp2.Tests.Matroska;

/// <summary>
/// "A tag defined for a given TargetTypeValue also applies to all Targets with numerically smaller TargetTypeValues"
/// (https://www.matroska.org/technical/tagging.html, "Target Types"), so a TITLE at the collection level (70) is the
/// title when nothing nearer holds one, as a TITLE at 40, 50 or 60 already was. ffprobe 9.1, MediaInfo 26.12 and
/// ExifTool 13.71 show a lone TITLE at 60, 70 or 80 the same way (#329). Only the read changed: a set writes the track's
/// own TITLE at 30 and null removes the track's own, as for a title read from 40, 50 or 60.
/// </summary>
public partial class MatroskaFileTests
{
	static readonly Dictionary<string, Func<byte[]>> CollectionTitleLayouts = new () {
		["collection"] = () => AlbumLayout (null, TagElement (70, SimpleTag ("TITLE", "Coll"))),
		["above collection"] = () => AlbumLayout (null, TagElement (80, SimpleTag ("TITLE", "Coll"))),
		["collection beside ffmpeg's Tag"] = () => AlbumLayout (null, Untargeted (), TagElement (70, SimpleTag ("TITLE", "Coll"))),
		["collection and volume"] = () => AlbumLayout (null, TagElement (70, SimpleTag ("TITLE", "Coll")), TagElement (60, SimpleTag ("TITLE", "Vol"))),
		["collection and album"] = () => AlbumLayout (null, TagElement (70, SimpleTag ("TITLE", "Coll")), TagElement (50, SimpleTag ("TITLE", "Alb"))),
		["collection and track"] = () => AlbumLayout (null, TagElement (70, SimpleTag ("TITLE", "Coll")), TagElement (30, SimpleTag ("TITLE", "Song"))),
		["collection and an empty track title"] = () => AlbumLayout (null, TagElement (70, SimpleTag ("TITLE", "Coll")), TagElement (30, SimpleTag ("TITLE", ""))),
		["collection and untargeted"] = () => AlbumLayout (null, TagElement (70, SimpleTag ("TITLE", "Coll")), Untargeted (SimpleTag ("TITLE", "Old"))),
		["collection and segment title"] = () => AlbumLayout ("Seg", TagElement (70, SimpleTag ("TITLE", "Coll"))),
		["collection of a chapter"] = () => AlbumLayout (null, ChapterTagElement (70, TagChapterUid (1), SimpleTag ("TITLE", "Coll"))),
	};

	[TestMethod]
	[DataRow ("collection", "Coll")]
	[DataRow ("above collection", "Coll")]
	[DataRow ("collection beside ffmpeg's Tag", "Coll")]
	[DataRow ("collection and volume", "Vol")]
	[DataRow ("collection and album", "Alb")]
	[DataRow ("collection and track", "Song")]
	[DataRow ("collection and an empty track title", null)]
	[DataRow ("collection and untargeted", "Old")]
	[DataRow ("collection and segment title", "Seg")]
	[DataRow ("collection of a chapter", null)]
	public async Task Title_ReadsTheNearestTitle_UpToTheCollection (string layout, string? expected)
	{
		var original = CollectionTitleLayouts[layout] ();

		foreach (var entry in MatroskaEntryPoints) {
			string? read = null;
			var unedited = await EditAndSave (original, entry, tag => read = tag.Title);
			var writtenBack = await EditAndSave (original, entry, tag => tag.Title = tag.Title);

			Assert.AreEqual (expected, read, entry);
			CollectionAssert.AreEqual (original, unedited, entry);
			CollectionAssert.AreEqual (original, writtenBack, entry);
		}
	}

	// A title read from the collection or above is not the track's to clear: null or "" removes nothing, as before the
	// collection's title was read at all, so a TITLE_SORT in ffmpeg's untargeted Tag, which has no TITLE of its own to go
	// with, stays, and the file is written as it was.
	[TestMethod]
	[DataRow (70UL, null)]
	[DataRow (70UL, "")]
	[DataRow (80UL, null)]
	[DataRow (80UL, "")]
	public async Task TitleClear_OfATitleReadFromTheCollection_RemovesNothing (ulong level, string? value)
	{
		var original = AlbumLayout (null, TagElement (level, SimpleTag ("TITLE", "Coll")), Untargeted (SimpleTag ("TITLE_SORT", "sort"), SimpleTag ("ARTIST", "A")));

		foreach (var entry in MatroskaEntryPoints) {
			string? after = null;
			var saved = await EditAndSave (original, entry, tag => {
				tag.Title = value;
				after = tag.Title;
			});

			Assert.AreEqual ("Coll", after, entry);
			CollectionAssert.AreEqual (original, saved, entry);
		}
	}

	// A title read from a broader level is that level's name, and the setter writes the track's: what it did for 60 it
	// does for 70 and above.
	[TestMethod]
	[DataRow (60UL)]
	[DataRow (70UL)]
	[DataRow (80UL)]
	public async Task Title_ReadFromABroaderLevel_IsSetAndClearedAtTheTrack (ulong level)
	{
		var original = AlbumLayout (null, TagElement (level, SimpleTag ("TITLE", "Coll")));

		foreach (var entry in MatroskaEntryPoints) {
			var set = await EditAndSave (original, entry, tag => tag.Title = "New");
			var copied = await EditAndSave (original, entry, tag => new VorbisComment { Title = "New" }.CopyTo (tag));
			var copiedSame = await EditAndSave (original, entry, tag => new VorbisComment { Title = "Coll" }.CopyTo (tag));
			var nulled = await EditAndSave (original, entry, tag => tag.Title = null);
			var setThenNulled = await EditAndSave (set, entry, tag => tag.Title = null);
			var cleared = await EditAndSave (original, entry, tag => tag.Clear ());

			Assert.AreEqual ("New", MatroskaFile.Read (set).File!.Tag.Title, entry);
			Assert.AreEqual ("Coll|New", string.Join ("|", FileLevelTexts (set, "TITLE")), entry);
			CollectionAssert.AreEqual (set, copied, entry);
			CollectionAssert.AreEqual (original, copiedSame, entry);
			// Null removes the track's own TITLE, so the broader one is read again; it is not the track's to remove.
			CollectionAssert.AreEqual (original, nulled, entry);
			Assert.AreEqual ("Coll", MatroskaFile.Read (setThenNulled).File!.Tag.Title, entry);
			Assert.AreEqual ("Coll", string.Join ("|", FileLevelTexts (setThenNulled, "TITLE")), entry);
			Assert.IsNull (MatroskaFile.Read (cleared).File!.Tag.Title, entry);
			Assert.IsEmpty (FileLevelTexts (cleared, "TITLE"), entry);
		}

		var target = new VorbisComment ();
		MatroskaFile.Read (original).File!.Tag.CopyTo (target);
		Assert.AreEqual ("Coll", target.Title);
	}

	// Field isolation (IMPLEMENTATION-GUIDE.md, "Every write path": a setter changes only its mapped field): now that a
	// TITLE at any broader level can be the title, no album edit may uncover one, and no title edit may change the album.
	// A Tag with no TargetTypeValue is at 50 (RFC 9559 §5.1.8.1.1.1), so an empty TITLE there stops a broader TITLE
	// from being the title, whichever TITLE the album is.
	static readonly Dictionary<string, byte[][]> IsolationUntargeted = new () {
		["absent"] = [],
		["empty default"] = [SimpleTag ("TITLE", "")],
		["empty non-default"] = [SimpleTag ("TITLE", "", isDefault: false)],
		["text"] = [SimpleTag ("TITLE", "Song")],
	};

	static readonly Dictionary<string, byte[][]> IsolationExplicit = new () {
		["absent"] = [],
		["text default"] = [TagElement (50, SimpleTag ("TITLE", "Alb"))],
		["text non-default"] = [TagElement (50, SimpleTag ("TITLE", "Alb", isDefault: false))],
	};

	static readonly Dictionary<string, (Action<MatroskaTag> Edit, bool EditsTitle, bool EditsAlbum)> IsolationEdits = new () {
		["Album = null"] = (tag => tag.Album = null, false, true),
		["Album = \"\""] = (tag => tag.Album = "", false, true),
		["Album = X"] = (tag => tag.Album = "X", false, true),
		["Title = null"] = (tag => tag.Title = null, true, false),
		["Title = Y"] = (tag => tag.Title = "Y", true, false),
		["no edit"] = (_ => { }, false, false),
	};

	public static IEnumerable<object[]> IsolationCases ()
	{
		foreach (var untargeted in IsolationUntargeted.Keys) {
			foreach (var album in IsolationExplicit.Keys) {
				foreach (var broader in new[] { 0UL, 60UL, 70UL }) {
					foreach (var edit in IsolationEdits.Keys)
						yield return [untargeted, album, broader, edit];
				}
			}
		}
	}

	[TestMethod]
	[DynamicData (nameof (IsolationCases))]
	public async Task AlbumAndTitleEdits_LeaveTheOtherFieldAsItRead (string untargeted, string album, ulong broader, string edit)
	{
		var original = AlbumLayout (null, [
			Untargeted (IsolationUntargeted[untargeted]),
			.. IsolationExplicit[album],
			.. broader > 0 ? new[] { TagElement (broader, SimpleTag ("TITLE", "Coll")) } : [],
		]);
		var (apply, editsTitle, editsAlbum) = IsolationEdits[edit];

		foreach (var entry in MatroskaEntryPoints) {
			(string? Title, string? Album) before = default;
			await EditAndSave (original, entry, tag => before = (tag.Title, tag.Album));

			var saved = await EditAndSave (original, entry, apply);

			foreach (var reader in MatroskaEntryPoints) {
				(string? Title, string? Album) after = default;
				await EditAndSave (saved, reader, tag => after = (tag.Title, tag.Album));
				if (!editsTitle)
					Assert.AreEqual (before.Title, after.Title, $"Title, saved by {entry}, read by {reader}");
				if (!editsAlbum)
					Assert.AreEqual (before.Album, after.Album, $"Album, saved by {entry}, read by {reader}");
			}

			if (!editsTitle && !editsAlbum)
				CollectionAssert.AreEqual (original, saved, entry);
		}
	}

	// The album here is the explicit TITLE in another language; the untargeted TITLE holds no text and is the default.
	static readonly Dictionary<string, Func<byte[]>> UntitledLayouts = new () {
		["collection"] = () => AlbumLayout (null,
			Untargeted (SimpleTag ("ALBUM_SORT", "Sort"), SimpleTag ("TITLE", ""), SimpleTag ("GENRE", "Rock"), SimpleTag ("TITLE", "Autre", isDefault: false)),
			TagElement (50, SimpleTag ("TITLE", "Alb", isDefault: false)),
			TagElement (70, SimpleTag ("TITLE", "Coll"))),
		["no broader TITLE"] = () => AlbumLayout (null,
			Untargeted (SimpleTag ("TITLE", "")),
			TagElement (50, SimpleTag ("TITLE", "Alb", isDefault: false))),
		["empty track TITLE"] = () => AlbumLayout (null,
			Untargeted (SimpleTag ("TITLE", "")),
			TagElement (50, SimpleTag ("TITLE", "Alb", isDefault: false)),
			TagElement (70, SimpleTag ("TITLE", "Coll")),
			TagElement (30, SimpleTag ("TITLE", ""))),
		["empty part TITLE"] = () => AlbumLayout (null,
			Untargeted (SimpleTag ("TITLE", "")),
			TagElement (50, SimpleTag ("TITLE", "Alb", isDefault: false)),
			TagElement (70, SimpleTag ("TITLE", "Coll")),
			TagElement (40, SimpleTag ("TITLE", ""))),
	};

	// A clear of the album leaves the untargeted TITLEs that keep the file untitled, each where it was. Where a
	// narrower TITLE does that, they go, as before.
	[TestMethod]
	[DataRow ("collection", "ENCODER,TITLE,GENRE,TITLE|70:TITLE", ",Autre,Coll")]
	[DataRow ("no broader TITLE", "ENCODER,TITLE", "")]
	[DataRow ("empty track TITLE", "ENCODER|70:TITLE|30:TITLE", "Coll,")]
	[DataRow ("empty part TITLE", "ENCODER|70:TITLE|40:TITLE", "Coll,")]
	public async Task AlbumClear_LeavesTheUntargetedTitlesThatKeepTheFileUntitled (string layout, string expected, string titles)
	{
		var original = UntitledLayouts[layout] ();

		foreach (var entry in MatroskaEntryPoints) {
			var saved = await EditAndSave (original, entry, tag => tag.Album = null);

			var tag = MatroskaFile.Read (saved).File!.Tag;
			Assert.IsNull (tag.Title, entry);
			Assert.IsNull (tag.Album, entry);
			Assert.AreEqual (expected, TagShapes (saved), entry);
			Assert.AreEqual (titles, string.Join (",", FileLevelTexts (saved, "TITLE")), entry);
		}
	}
}
