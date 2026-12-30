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
}
