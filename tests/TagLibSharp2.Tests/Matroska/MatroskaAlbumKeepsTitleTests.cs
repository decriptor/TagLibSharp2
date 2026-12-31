// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Text;
using TagLibSharp2.Core;
using TagLibSharp2.Matroska;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.Tests.Kit;
using static TagLibSharp2.Tests.TestBuilders.Matroska;

namespace TagLibSharp2.Tests.Matroska;

/// <summary>
/// Setting the album never changes the title (issue #188). ffprobe and MediaInfo show the TITLE of the last Tag
/// that has one as the file title, and ffprobe lets a TITLE in a Tag with no TargetType string replace the
/// segment title; a TITLE at target 50 is also the track title when no narrower TITLE exists (tagging.html,
/// "A tag defined for a given TargetTypeValue also applies to all Targets with numerically smaller
/// TargetTypeValues"). So the expected TITLE and ALBUM lists below, in file order, are what those readers
/// see: measured with ffprobe 8 and MediaInfo 26.10 on the same layouts.
/// </summary>
public partial class MatroskaFileTests
{
	const string OldTitle = "OldTitle";
	const string OldAlbum = "OldAlbum";
	const string NewAlbum = "NewAlbum";
	const string NewTitle = "NewTitle";

	static readonly Dictionary<string, Func<byte[]>> AlbumLayouts = new () {
		["none"] = () => AlbumLayout (null, Untargeted ()),
		["segment title"] = () => AlbumLayout (OldTitle, Untargeted ()),
		["untargeted TITLE"] = () => AlbumLayout (null, Untargeted (SimpleTag ("TITLE", OldTitle))),
		["segment title, untargeted TITLE"] = () => AlbumLayout (OldTitle, Untargeted (SimpleTag ("TITLE", OldAlbum))),
		["untargeted ALBUM"] = () => AlbumLayout (null, Untargeted (SimpleTag ("ALBUM", OldAlbum))),
		["segment title, untargeted ALBUM"] = () => AlbumLayout (OldTitle, Untargeted (SimpleTag ("ALBUM", OldAlbum))),
		["target 50 TITLE"] = () => AlbumLayout (null, Untargeted (), TagElement (50, SimpleTag ("TITLE", OldAlbum))),
		["segment title, target 50 TITLE"] = () => AlbumLayout (OldTitle, Untargeted (), TagElement (50, SimpleTag ("TITLE", OldAlbum))),
		["target 50 TITLE, untargeted ALBUM"] = () => AlbumLayout (null, Untargeted (SimpleTag ("ALBUM", OldAlbum)), TagElement (50, SimpleTag ("TITLE", OldAlbum))),
		["target 30 TITLE"] = () => AlbumLayout (null, Untargeted (), TagElement (30, SimpleTag ("TITLE", OldTitle))),
		["target 50 and 30 TITLE"] = () => AlbumLayout (null, TagElement (50, SimpleTag ("TITLE", OldAlbum)), TagElement (30, SimpleTag ("TITLE", OldTitle))),
		["target 70 TITLE"] = () => AlbumLayout (null, Untargeted (), TagElement (70, SimpleTag ("TITLE", "Coll"))),
		["segment title, no Tags"] = () => DocumentWithSegment (SegmentInfo (OldTitle), Master (0x1F43B675, new byte[] { 1 })),
		["untargeted TITLE, target 50 TITLE"] = () => AlbumLayout (null, Untargeted (SimpleTag ("TITLE", OldTitle)), TagElement (50, SimpleTag ("TITLE", OldAlbum))),
		["target 50 TITLE, untargeted TITLE"] = () => AlbumLayout (null, TagElement (50, SimpleTag ("TITLE", OldAlbum)), Untargeted (SimpleTag ("TITLE", OldTitle))),
		["target 30 TITLE, then target 50 TITLE"] = () => AlbumLayout (null, Untargeted (), TagElement (30, SimpleTag ("TITLE", OldTitle)), TagElement (50, SimpleTag ("TITLE", OldAlbum))),
		["target 30 ARTIST, then target 50 TITLE"] = () => AlbumLayout (null, Untargeted (), TagElement (30, SimpleTag ("ARTIST", "Art")), TagElement (50, SimpleTag ("TITLE", OldAlbum))),
		["target 50 and 40 TITLE"] = () => AlbumLayout (null, Untargeted (), TagElement (50, SimpleTag ("TITLE", OldAlbum)), TagElement (40, SimpleTag ("TITLE", "Part"))),
		["untargeted TITLE, target 50 TITLE in two languages"] = () => AlbumLayout (null, Untargeted (SimpleTag ("TITLE", OldTitle)), TagElement (50, SimpleTag ("TITLE", "AlbumFr", isDefault: false), SimpleTag ("TITLE", OldAlbum))),
	};

	static readonly Dictionary<string, Action<MatroskaTag>> AlbumEdits = new () {
		["set album"] = t => t.Album = NewAlbum,
		["clear album"] = t => t.Album = null,
		["write back album"] = t => t.Album = t.Album,
		["set album, then title"] = t => { t.Album = NewAlbum; t.Title = NewTitle; },
		["set title, then album"] = t => { t.Title = NewTitle; t.Album = NewAlbum; },
		["set album, then clear it"] = t => { t.Album = NewAlbum; t.Album = null; },
	};

	// (layout, edit) -> Title and Album this library reads back, and the TITLE and ALBUM texts of the Tags in file order.
	static readonly Dictionary<(string, string), (string? Title, string? Album, string[] Titles, string[] Albums)> AlbumExpected = new () {
		[("none", "set album")] = (null, NewAlbum, [], [NewAlbum]),
		[("none", "clear album")] = (null, null, [], []),
		[("none", "write back album")] = (null, null, [], []),
		[("none", "set album, then title")] = (NewTitle, NewAlbum, [NewTitle], [NewAlbum]),
		[("none", "set title, then album")] = (NewTitle, NewAlbum, [NewTitle], [NewAlbum]),

		[("segment title", "set album")] = (OldTitle, NewAlbum, [], [NewAlbum]),
		[("segment title", "clear album")] = (OldTitle, null, [], []),
		[("segment title", "write back album")] = (OldTitle, null, [], []),
		[("segment title", "set album, then title")] = (NewTitle, NewAlbum, [NewTitle], [NewAlbum]),
		[("segment title", "set title, then album")] = (NewTitle, NewAlbum, [NewTitle], [NewAlbum]),

		// The untargeted TITLE is the title alone, as ffprobe, exiftool and MediaInfo show it (#221): it is no album, a
		// clear of the album leaves it where it is, and a new title replaces it in place.
		[("untargeted TITLE", "set album")] = (OldTitle, NewAlbum, [OldTitle], [NewAlbum]),
		[("untargeted TITLE", "clear album")] = (OldTitle, null, [OldTitle], []),
		[("untargeted TITLE", "write back album")] = (OldTitle, null, [OldTitle], []),
		[("untargeted TITLE", "set album, then title")] = (NewTitle, NewAlbum, [NewTitle], [NewAlbum]),
		[("untargeted TITLE", "set title, then album")] = (NewTitle, NewAlbum, [NewTitle], [NewAlbum]),

		[("segment title, untargeted TITLE", "set album")] = (OldTitle, NewAlbum, [OldAlbum], [NewAlbum]),
		[("segment title, untargeted TITLE", "clear album")] = (OldTitle, null, [OldAlbum], []),
		[("segment title, untargeted TITLE", "write back album")] = (OldTitle, null, [OldAlbum], []),
		// The untargeted TITLE is a title beside the segment title: a new title replaces it in place too (review 8, N1).
		[("segment title, untargeted TITLE", "set album, then title")] = (NewTitle, NewAlbum, [NewTitle], [NewAlbum]),
		[("segment title, untargeted TITLE", "set title, then album")] = (NewTitle, NewAlbum, [NewTitle], [NewAlbum]),

		[("untargeted ALBUM", "set album")] = (null, NewAlbum, [], [NewAlbum]),
		[("untargeted ALBUM", "clear album")] = (null, null, [], []),
		[("untargeted ALBUM", "write back album")] = (null, OldAlbum, [], [OldAlbum]),
		[("untargeted ALBUM", "set album, then title")] = (NewTitle, NewAlbum, [NewTitle], [NewAlbum]),
		[("untargeted ALBUM", "set title, then album")] = (NewTitle, NewAlbum, [NewTitle], [NewAlbum]),

		[("segment title, untargeted ALBUM", "set album")] = (OldTitle, NewAlbum, [], [NewAlbum]),
		[("segment title, untargeted ALBUM", "clear album")] = (OldTitle, null, [], []),
		[("segment title, untargeted ALBUM", "write back album")] = (OldTitle, OldAlbum, [], [OldAlbum]),
		[("segment title, untargeted ALBUM", "set album, then title")] = (NewTitle, NewAlbum, [NewTitle], [NewAlbum]),
		[("segment title, untargeted ALBUM", "set title, then album")] = (NewTitle, NewAlbum, [NewTitle], [NewAlbum]),

		// The track inherits the album TITLE, so it keeps that title at 30, after the album's Tag.
		[("target 50 TITLE", "set album")] = (OldAlbum, NewAlbum, [NewAlbum, OldAlbum], []),
		[("target 50 TITLE", "clear album")] = (OldAlbum, null, [OldAlbum], []),
		[("target 50 TITLE", "write back album")] = (OldAlbum, OldAlbum, [OldAlbum], []),
		[("target 50 TITLE", "set album, then title")] = (NewTitle, NewAlbum, [NewAlbum, NewTitle], []),
		[("target 50 TITLE", "set title, then album")] = (NewTitle, NewAlbum, [NewAlbum, NewTitle], []),

		[("segment title, target 50 TITLE", "set album")] = (OldTitle, NewAlbum, [NewAlbum, OldTitle], []),
		[("segment title, target 50 TITLE", "clear album")] = (OldTitle, null, [OldTitle], []),
		[("segment title, target 50 TITLE", "write back album")] = (OldTitle, OldAlbum, [OldAlbum], []),
		[("segment title, target 50 TITLE", "set album, then title")] = (NewTitle, NewAlbum, [NewAlbum, NewTitle], []),
		[("segment title, target 50 TITLE", "set title, then album")] = (NewTitle, NewAlbum, [NewAlbum, NewTitle], []),

		[("target 50 TITLE, untargeted ALBUM", "set album")] = (OldAlbum, NewAlbum, [NewAlbum, OldAlbum], [NewAlbum]),
		[("target 50 TITLE, untargeted ALBUM", "clear album")] = (OldAlbum, null, [OldAlbum], []),
		[("target 50 TITLE, untargeted ALBUM", "write back album")] = (OldAlbum, OldAlbum, [OldAlbum], [OldAlbum]),
		[("target 50 TITLE, untargeted ALBUM", "set album, then title")] = (NewTitle, NewAlbum, [NewAlbum, NewTitle], [NewAlbum]),
		[("target 50 TITLE, untargeted ALBUM", "set title, then album")] = (NewTitle, NewAlbum, [NewAlbum, NewTitle], [NewAlbum]),

		[("target 30 TITLE", "set album")] = (OldTitle, NewAlbum, [OldTitle], [NewAlbum]),
		[("target 30 TITLE", "clear album")] = (OldTitle, null, [OldTitle], []),
		[("target 30 TITLE", "write back album")] = (OldTitle, null, [OldTitle], []),
		[("target 30 TITLE", "set album, then title")] = (NewTitle, NewAlbum, [NewTitle], [NewAlbum]),
		[("target 30 TITLE", "set title, then album")] = (NewTitle, NewAlbum, [NewTitle], [NewAlbum]),

		[("target 50 and 30 TITLE", "set album")] = (OldTitle, NewAlbum, [NewAlbum, OldTitle], []),
		[("target 50 and 30 TITLE", "clear album")] = (OldTitle, null, [OldTitle], []),
		[("target 50 and 30 TITLE", "write back album")] = (OldTitle, OldAlbum, [OldAlbum, OldTitle], []),
		[("target 50 and 30 TITLE", "set album, then title")] = (NewTitle, NewAlbum, [NewAlbum, NewTitle], []),
		[("target 50 and 30 TITLE", "set title, then album")] = (NewTitle, NewAlbum, [NewAlbum, NewTitle], []),

		// Nothing nearer holds a TITLE, so the collection's is the title, as ffprobe, MediaInfo and exiftool show it (#329).
		[("target 70 TITLE", "set album")] = ("Coll", NewAlbum, ["Coll"], [NewAlbum]),
		[("target 70 TITLE", "clear album")] = ("Coll", null, ["Coll"], []),
		[("target 70 TITLE", "write back album")] = ("Coll", null, ["Coll"], []),
		[("target 70 TITLE", "set album, then title")] = (NewTitle, NewAlbum, ["Coll", NewTitle], [NewAlbum]),
		[("target 70 TITLE", "set title, then album")] = (NewTitle, NewAlbum, ["Coll", NewTitle], [NewAlbum]),

		[("segment title, no Tags", "set album")] = (OldTitle, NewAlbum, [], [NewAlbum]),
		[("segment title, no Tags", "clear album")] = (OldTitle, null, [], []),
		[("segment title, no Tags", "write back album")] = (OldTitle, null, [], []),
		[("segment title, no Tags", "set album, then title")] = (NewTitle, NewAlbum, [NewTitle], [NewAlbum]),
		[("segment title, no Tags", "set title, then album")] = (NewTitle, NewAlbum, [NewTitle], [NewAlbum]),

		// With an explicit album TITLE beside it, ffmpeg's untargeted TITLE is the title, whichever Tag comes first, and a
		// new title replaces it there as well as at 30, so no reader shows the old one (#221).
		[("untargeted TITLE, target 50 TITLE", "set album")] = (OldTitle, NewAlbum, [OldTitle, NewAlbum, OldTitle], []),
		[("untargeted TITLE, target 50 TITLE", "clear album")] = (OldTitle, null, [OldTitle], []),
		[("untargeted TITLE, target 50 TITLE", "write back album")] = (OldTitle, OldAlbum, [OldTitle, OldAlbum], []),
		[("untargeted TITLE, target 50 TITLE", "set album, then title")] = (NewTitle, NewAlbum, [NewTitle, NewAlbum, NewTitle], []),
		[("untargeted TITLE, target 50 TITLE", "set title, then album")] = (NewTitle, NewAlbum, [NewTitle, NewAlbum, NewTitle], []),

		[("target 50 TITLE, untargeted TITLE", "set album")] = (OldTitle, NewAlbum, [NewAlbum, OldTitle, OldTitle], []),
		[("target 50 TITLE, untargeted TITLE", "clear album")] = (OldTitle, null, [OldTitle], []),
		[("target 50 TITLE, untargeted TITLE", "write back album")] = (OldTitle, OldAlbum, [OldAlbum, OldTitle], []),
		[("target 50 TITLE, untargeted TITLE", "set album, then title")] = (NewTitle, NewAlbum, [NewAlbum, NewTitle, NewTitle], []),
		[("target 50 TITLE, untargeted TITLE", "set title, then album")] = (NewTitle, NewAlbum, [NewAlbum, NewTitle, NewTitle], []),

		[("none", "set album, then clear it")] = (null, null, [], []),
		[("segment title", "set album, then clear it")] = (OldTitle, null, [], []),
		[("untargeted TITLE", "set album, then clear it")] = (OldTitle, null, [OldTitle], []),
		[("segment title, untargeted TITLE", "set album, then clear it")] = (OldTitle, null, [OldAlbum], []),
		[("untargeted ALBUM", "set album, then clear it")] = (null, null, [], []),
		[("segment title, untargeted ALBUM", "set album, then clear it")] = (OldTitle, null, [], []),
		[("target 50 TITLE", "set album, then clear it")] = (OldAlbum, null, [OldAlbum], []),
		[("segment title, target 50 TITLE", "set album, then clear it")] = (OldTitle, null, [OldTitle], []),
		[("target 50 TITLE, untargeted ALBUM", "set album, then clear it")] = (OldAlbum, null, [OldAlbum], []),
		[("target 30 TITLE", "set album, then clear it")] = (OldTitle, null, [OldTitle], []),
		[("target 50 and 30 TITLE", "set album, then clear it")] = (OldTitle, null, [OldTitle], []),
		[("target 70 TITLE", "set album, then clear it")] = ("Coll", null, ["Coll"], []),
		[("segment title, no Tags", "set album, then clear it")] = (OldTitle, null, [], []),
		[("untargeted TITLE, target 50 TITLE", "set album, then clear it")] = (OldTitle, null, [OldTitle], []),
		[("target 50 TITLE, untargeted TITLE", "set album, then clear it")] = (OldTitle, null, [OldTitle], []),

		// The track's Tag moves after the album's, so the last Tag with a TITLE is the track's.
		[("target 30 TITLE, then target 50 TITLE", "set album")] = (OldTitle, NewAlbum, [NewAlbum, OldTitle], []),
		[("target 30 TITLE, then target 50 TITLE", "clear album")] = (OldTitle, null, [OldTitle], []),
		[("target 30 TITLE, then target 50 TITLE", "write back album")] = (OldTitle, OldAlbum, [OldTitle, OldAlbum], []),
		[("target 30 TITLE, then target 50 TITLE", "set album, then title")] = (NewTitle, NewAlbum, [NewAlbum, NewTitle], []),
		[("target 30 TITLE, then target 50 TITLE", "set title, then album")] = (NewTitle, NewAlbum, [NewAlbum, NewTitle], []),
		[("target 30 TITLE, then target 50 TITLE", "set album, then clear it")] = (OldTitle, null, [OldTitle], []),

		[("target 30 ARTIST, then target 50 TITLE", "set album")] = (OldAlbum, NewAlbum, [NewAlbum, OldAlbum], []),
		[("target 30 ARTIST, then target 50 TITLE", "clear album")] = (OldAlbum, null, [OldAlbum], []),
		[("target 30 ARTIST, then target 50 TITLE", "write back album")] = (OldAlbum, OldAlbum, [OldAlbum], []),
		[("target 30 ARTIST, then target 50 TITLE", "set album, then title")] = (NewTitle, NewAlbum, [NewAlbum, NewTitle], []),
		[("target 30 ARTIST, then target 50 TITLE", "set title, then album")] = (NewTitle, NewAlbum, [NewAlbum, NewTitle], []),
		[("target 30 ARTIST, then target 50 TITLE", "set album, then clear it")] = (OldAlbum, null, [OldAlbum], []),

		// A part TITLE is narrower than the album's: the track reads it, so nothing is kept at 30.
		[("target 50 and 40 TITLE", "set album")] = ("Part", NewAlbum, [NewAlbum, "Part"], []),
		[("target 50 and 40 TITLE", "clear album")] = ("Part", null, ["Part"], []),
		[("target 50 and 40 TITLE", "write back album")] = ("Part", OldAlbum, [OldAlbum, "Part"], []),
		[("target 50 and 40 TITLE", "set album, then title")] = (NewTitle, NewAlbum, [NewAlbum, "Part", NewTitle], []),
		[("target 50 and 40 TITLE", "set title, then album")] = (NewTitle, NewAlbum, [NewAlbum, "Part", NewTitle], []),
		[("target 50 and 40 TITLE", "set album, then clear it")] = ("Part", null, ["Part"], []),

		// The default-language album TITLE is the album; a set keeps the other language, a clear removes both.
		[("untargeted TITLE, target 50 TITLE in two languages", "set album")] = (OldTitle, NewAlbum, [OldTitle, "AlbumFr", NewAlbum, OldTitle], []),
		[("untargeted TITLE, target 50 TITLE in two languages", "clear album")] = (OldTitle, null, [OldTitle], []),
		[("untargeted TITLE, target 50 TITLE in two languages", "write back album")] = (OldTitle, OldAlbum, [OldTitle, "AlbumFr", OldAlbum], []),
		[("untargeted TITLE, target 50 TITLE in two languages", "set album, then title")] = (NewTitle, NewAlbum, [NewTitle, "AlbumFr", NewAlbum, NewTitle], []),
		[("untargeted TITLE, target 50 TITLE in two languages", "set title, then album")] = (NewTitle, NewAlbum, [NewTitle, "AlbumFr", NewAlbum, NewTitle], []),
		[("untargeted TITLE, target 50 TITLE in two languages", "set album, then clear it")] = (OldTitle, null, [OldTitle], []),
	};

	static readonly string[] MatroskaEntryPoints = ["MatroskaFile.Read", "ReadFromData", "stream", "path", "async path"];

	public static IEnumerable<object[]> AlbumEditCases ()
	{
		foreach (var layout in AlbumLayouts.Keys) {
			foreach (var edit in AlbumEdits.Keys) {
				foreach (var entry in MatroskaEntryPoints)
					yield return [layout, edit, entry];
			}
		}
	}

	[TestMethod]
	[DynamicData (nameof (AlbumEditCases))]
	public async Task AlbumEdit_NeverChangesTheTitleReadersShow (string layout, string edit, string entry)
	{
		var original = AlbumLayouts[layout] ();
		var expected = AlbumExpected[(layout, edit)];

		var saved = await EditAndSave (original, entry, AlbumEdits[edit]);

		var again = MatroskaFile.Read (saved);
		Assert.IsTrue (again.IsSuccess, again.Error);
		var context = $"{layout} / {edit} / {entry}";
		Assert.AreEqual (expected.Title, again.File!.Tag.Title, context + ": Title");
		Assert.AreEqual (expected.Album, again.File.Tag.Album, context + ": Album");
		CollectionAssert.AreEqual (expected.Titles, FileLevelTexts (saved, "TITLE"), context + ": TITLE in file order");
		CollectionAssert.AreEqual (expected.Albums, FileLevelTexts (saved, "ALBUM"), context + ": ALBUM in file order");
	}

	// ffmpeg keeps ALBUM in its untargeted Tag; the album goes there, and a file without that Tag gets one Tag at 50.
	[TestMethod]
	[DataRow ("none", "ENCODER,ALBUM")]
	[DataRow ("segment title, no Tags", "50:ALBUM")]
	[DataRow ("target 30 TITLE", "ENCODER,ALBUM|30:TITLE")]
	public void Album_GoesInTheUntargetedTag_OrANewTargetFiftyTag (string layout, string expected)
	{
		var original = AlbumLayouts[layout] ();
		var file = MatroskaFile.Read (original).File!;

		file.Tag.Album = NewAlbum;

		Assert.AreEqual (expected, TagShapes (file.Render (original).ToArray ()), layout);
	}

	// Each Tag as "level:NAMES" (no level for an empty Targets), in file order.
	static string TagShapes (byte[] file)
	{
		Assert.IsTrue (TrySegmentBody (file, out var body, out _));
		var shapes = new List<string> ();
		foreach (var tags in Children (body, MatroskaIds.Tags)) {
			foreach (var tag in Children (tags, MatroskaIds.Tag)) {
				var levels = Children (Children (tag, MatroskaIds.Targets)[0], MatroskaIds.TargetTypeValue);
				var names = new List<string> ();
				foreach (var simple in Children (tag, MatroskaIds.SimpleTag))
					names.Add (Encoding.UTF8.GetString (Children (simple, MatroskaIds.TagName)[0]));
				shapes.Add ((levels.Count == 1 ? levels[0][^1] + ":" : "") + string.Join (",", names));
			}
		}

		return string.Join ("|", shapes);
	}

	// The album artist twin: ffprobe and MediaInfo show the ARTIST of the last Tag that has one, and a target-50
	// ARTIST is the track's artist while no narrower ARTIST exists. On a file with ffmpeg's untargeted Tag the album
	// artists go in ALBUM_ARTIST, ffmpeg's name (ffprobe ALBUM_ARTIST, MediaInfo ALBUM_ARTIST, exiftool AlbumArtist).
	// A file tagged by the spec alone keeps the spec's model, where the track inherits the album's ARTIST.
	static readonly Dictionary<string, Func<byte[]>> AlbumArtistLayouts = new () {
		["none"] = () => AlbumLayout (null, Untargeted ()),
		["untargeted ARTIST"] = () => AlbumLayout (null, Untargeted (SimpleTag ("ARTIST", "Art"))),
		["untargeted ARTIST and ALBUM_ARTIST"] = () => AlbumLayout (null, Untargeted (SimpleTag ("ARTIST", "Art"), SimpleTag ("ALBUM_ARTIST", "AArt"))),
		["target 50 ARTIST"] = () => AlbumLayout (null, TagElement (50, SimpleTag ("ARTIST", "AArt")), TagElement (30, SimpleTag ("TITLE", "Song"))),
		["target 50 and 30 ARTIST"] = () => AlbumLayout (null, TagElement (50, SimpleTag ("ARTIST", "AArt")), TagElement (30, SimpleTag ("ARTIST", "Art"))),
		["target 30 ARTIST"] = () => AlbumLayout (null, Untargeted (), TagElement (30, SimpleTag ("ARTIST", "Art"))),
		["untargeted Tag, target 50 ARTIST"] = () => AlbumLayout (null, Untargeted (), TagElement (50, SimpleTag ("ARTIST", "AArt"))),
		["untargeted Tag, target 70 ARTIST"] = () => AlbumLayout (null, Untargeted (), TagElement (70, SimpleTag ("ARTIST", "Coll")), TagElement (30, SimpleTag ("TITLE", "Song"))),
		["target 70 ARTIST"] = () => AlbumLayout (null, TagElement (70, SimpleTag ("ARTIST", "Coll")), TagElement (30, SimpleTag ("TITLE", "Song"))),
		["untargeted ARTIST, target 50 ARTIST"] = () => AlbumLayout (null, Untargeted (SimpleTag ("ARTIST", "Art")), TagElement (50, SimpleTag ("ARTIST", "AArt"))),
	};

	static readonly Dictionary<string, Action<MatroskaTag>> AlbumArtistEdits = new () {
		["set"] = t => t.AlbumArtists = ["NewAA"],
		["clear"] = t => t.AlbumArtists = [],
		["write back"] = t => t.AlbumArtists = t.AlbumArtists,
		["set, then artist"] = t => { t.AlbumArtists = ["NewAA"]; t.Artist = "NewArt"; },
		["artist, then set"] = t => { t.Artist = "NewArt"; t.AlbumArtists = ["NewAA"]; },
		["set, then clear"] = t => { t.AlbumArtists = ["NewAA"]; t.AlbumArtists = []; },
		["set to the artist"] = t => t.AlbumArtists = t.Artist is null ? [] : [t.Artist],
	};

	// (layout, edit) -> Artist, AlbumArtists joined, and the ARTIST and ALBUM_ARTIST texts of the Tags in file order.
	// Clearing ALBUM_ARTIST lets the album-level ARTIST show through, as AlbumArtists documents.
	static readonly Dictionary<(string, string), (string? Artist, string AlbumArtists, string[] Artists, string[] AlbumArtistNames)> AlbumArtistExpected = new () {
		[("none", "set")] = (null, "NewAA", [], ["NewAA"]),
		[("none", "clear")] = (null, "", [], []),
		[("none", "write back")] = (null, "", [], []),
		[("none", "set, then artist")] = ("NewArt", "NewAA", ["NewArt"], ["NewAA"]),
		[("none", "artist, then set")] = ("NewArt", "NewAA", ["NewArt"], ["NewAA"]),
		[("none", "set, then clear")] = (null, "", [], []),

		[("untargeted ARTIST", "set")] = ("Art", "NewAA", ["Art"], ["NewAA"]),
		[("untargeted ARTIST", "clear")] = ("Art", "", ["Art"], []),
		[("untargeted ARTIST", "write back")] = ("Art", "", ["Art"], []),
		[("untargeted ARTIST", "set, then artist")] = ("NewArt", "NewAA", ["NewArt"], ["NewAA"]),
		[("untargeted ARTIST", "artist, then set")] = ("NewArt", "NewAA", ["NewArt"], ["NewAA"]),
		[("untargeted ARTIST", "set, then clear")] = ("Art", "", ["Art"], []),

		[("untargeted ARTIST and ALBUM_ARTIST", "set")] = ("Art", "NewAA", ["Art"], ["NewAA"]),
		[("untargeted ARTIST and ALBUM_ARTIST", "clear")] = ("Art", "", ["Art"], []),
		[("untargeted ARTIST and ALBUM_ARTIST", "write back")] = ("Art", "AArt", ["Art"], ["AArt"]),
		[("untargeted ARTIST and ALBUM_ARTIST", "set, then artist")] = ("NewArt", "NewAA", ["NewArt"], ["NewAA"]),
		[("untargeted ARTIST and ALBUM_ARTIST", "artist, then set")] = ("NewArt", "NewAA", ["NewArt"], ["NewAA"]),
		[("untargeted ARTIST and ALBUM_ARTIST", "set, then clear")] = ("Art", "", ["Art"], []),

		// Tagged by the spec alone: the track inherits the target-50 ARTIST, so the artist follows the album artist.
		[("target 50 ARTIST", "set")] = ("NewAA", "NewAA", ["NewAA"], []),
		[("target 50 ARTIST", "clear")] = (null, "", [], []),
		[("target 50 ARTIST", "write back")] = ("AArt", "AArt", ["AArt"], []),
		[("target 50 ARTIST", "set, then artist")] = ("NewArt", "NewAA", ["NewAA", "NewArt"], []),
		[("target 50 ARTIST", "artist, then set")] = ("NewArt", "NewAA", ["NewAA", "NewArt"], []),
		[("target 50 ARTIST", "set, then clear")] = (null, "", [], []),

		[("target 50 and 30 ARTIST", "set")] = ("Art", "NewAA", ["NewAA", "Art"], []),
		[("target 50 and 30 ARTIST", "clear")] = ("Art", "", ["Art"], []),
		[("target 50 and 30 ARTIST", "write back")] = ("Art", "AArt", ["AArt", "Art"], []),
		[("target 50 and 30 ARTIST", "set, then artist")] = ("NewArt", "NewAA", ["NewAA", "NewArt"], []),
		[("target 50 and 30 ARTIST", "artist, then set")] = ("NewArt", "NewAA", ["NewAA", "NewArt"], []),
		[("target 50 and 30 ARTIST", "set, then clear")] = ("Art", "", ["Art"], []),

		[("target 30 ARTIST", "set")] = ("Art", "NewAA", ["Art"], ["NewAA"]),
		[("target 30 ARTIST", "clear")] = ("Art", "", ["Art"], []),
		[("target 30 ARTIST", "write back")] = ("Art", "", ["Art"], []),
		[("target 30 ARTIST", "set, then artist")] = ("NewArt", "NewAA", ["NewArt"], ["NewAA"]),
		[("target 30 ARTIST", "artist, then set")] = ("NewArt", "NewAA", ["NewArt"], ["NewAA"]),
		[("target 30 ARTIST", "set, then clear")] = ("Art", "", ["Art"], []),

		// An explicit target-50 ARTIST is the spec's album artist, beside ffmpeg's Tag too.
		[("untargeted Tag, target 50 ARTIST", "set")] = ("NewAA", "NewAA", ["NewAA"], []),
		[("untargeted Tag, target 50 ARTIST", "clear")] = (null, "", [], []),
		[("untargeted Tag, target 50 ARTIST", "write back")] = ("AArt", "AArt", ["AArt"], []),
		[("untargeted Tag, target 50 ARTIST", "set, then artist")] = ("NewArt", "NewAA", ["NewAA", "NewArt"], []),
		[("untargeted Tag, target 50 ARTIST", "artist, then set")] = ("NewArt", "NewAA", ["NewAA", "NewArt"], []),
		[("untargeted Tag, target 50 ARTIST", "set, then clear")] = (null, "", [], []),

		// The track inherits the collection's ARTIST; an album artist equal to it is a repeat, anything else ALBUM_ARTIST.
		[("untargeted Tag, target 70 ARTIST", "set")] = ("Coll", "NewAA", ["Coll"], ["NewAA"]),
		[("untargeted Tag, target 70 ARTIST", "clear")] = ("Coll", "", ["Coll"], []),
		[("untargeted Tag, target 70 ARTIST", "write back")] = ("Coll", "", ["Coll"], []),
		[("untargeted Tag, target 70 ARTIST", "set, then artist")] = ("NewArt", "NewAA", ["Coll", "NewArt"], ["NewAA"]),
		[("untargeted Tag, target 70 ARTIST", "artist, then set")] = ("NewArt", "NewAA", ["Coll", "NewArt"], ["NewAA"]),
		[("untargeted Tag, target 70 ARTIST", "set, then clear")] = ("Coll", "", ["Coll"], []),
		[("untargeted Tag, target 70 ARTIST", "set to the artist")] = ("Coll", "Coll", ["Coll"], ["Coll"]),

		// Tagged by the spec alone: a new target-50 Tag goes before the track's, and the track inherits its ARTIST.
		[("target 70 ARTIST", "set")] = ("NewAA", "NewAA", ["Coll", "NewAA"], []),
		[("target 70 ARTIST", "clear")] = ("Coll", "", ["Coll"], []),
		[("target 70 ARTIST", "write back")] = ("Coll", "", ["Coll"], []),
		[("target 70 ARTIST", "set, then artist")] = ("NewArt", "NewAA", ["Coll", "NewAA", "NewArt"], []),
		[("target 70 ARTIST", "artist, then set")] = ("NewArt", "NewAA", ["Coll", "NewAA", "NewArt"], []),
		[("target 70 ARTIST", "set, then clear")] = ("Coll", "", ["Coll"], []),
		[("target 70 ARTIST", "set to the artist")] = ("Coll", "Coll", ["Coll", "Coll"], []),

		[("none", "set to the artist")] = (null, "", [], []),
		[("untargeted ARTIST", "set to the artist")] = ("Art", "Art", ["Art"], ["Art"]),
		[("untargeted ARTIST and ALBUM_ARTIST", "set to the artist")] = ("Art", "Art", ["Art"], ["Art"]),
		[("target 50 ARTIST", "set to the artist")] = ("AArt", "AArt", ["AArt"], []),
		[("target 50 and 30 ARTIST", "set to the artist")] = ("Art", "Art", ["Art", "Art"], []),
		[("target 30 ARTIST", "set to the artist")] = ("Art", "Art", ["Art"], ["Art"]),
		[("untargeted Tag, target 50 ARTIST", "set to the artist")] = ("AArt", "AArt", ["AArt"], []),

		// ffmpeg's untargeted ARTIST is the artist and the explicit target-50 ARTIST the album artist (#246): an album
		// artist edit takes the explicit one alone, and an artist edit the untargeted one, with a copy at 30 after the
		// album's Tag for ffprobe and MediaInfo, which show the last ARTIST (#245).
		[("untargeted ARTIST, target 50 ARTIST", "set")] = ("Art", "NewAA", ["Art", "NewAA"], []),
		[("untargeted ARTIST, target 50 ARTIST", "clear")] = ("Art", "", ["Art"], []),
		[("untargeted ARTIST, target 50 ARTIST", "write back")] = ("Art", "AArt", ["Art", "AArt"], []),
		[("untargeted ARTIST, target 50 ARTIST", "set, then artist")] = ("NewArt", "NewAA", ["NewArt", "NewAA", "NewArt"], []),
		[("untargeted ARTIST, target 50 ARTIST", "artist, then set")] = ("NewArt", "NewAA", ["NewArt", "NewAA", "NewArt"], []),
		[("untargeted ARTIST, target 50 ARTIST", "set, then clear")] = ("Art", "", ["Art"], []),
		[("untargeted ARTIST, target 50 ARTIST", "set to the artist")] = ("Art", "Art", ["Art", "Art"], []),
	};

	public static IEnumerable<object[]> AlbumArtistEditCases ()
	{
		foreach (var layout in AlbumArtistLayouts.Keys) {
			foreach (var edit in AlbumArtistEdits.Keys) {
				foreach (var entry in MatroskaEntryPoints)
					yield return [layout, edit, entry];
			}
		}
	}

	[TestMethod]
	[DynamicData (nameof (AlbumArtistEditCases))]
	public async Task AlbumArtistEdit_OnAnFfmpegFile_KeepsTheArtistReadersShow (string layout, string edit, string entry)
	{
		var original = AlbumArtistLayouts[layout] ();
		var expected = AlbumArtistExpected[(layout, edit)];

		var saved = await EditAndSave (original, entry, AlbumArtistEdits[edit]);

		var again = MatroskaFile.Read (saved);
		Assert.IsTrue (again.IsSuccess, again.Error);
		var context = $"{layout} / {edit} / {entry}";
		Assert.AreEqual (expected.Artist, again.File!.Tag.Artist, context + ": Artist");
		Assert.AreEqual (expected.AlbumArtists, string.Join ("|", again.File.Tag.AlbumArtists), context + ": AlbumArtists");
		CollectionAssert.AreEqual (expected.Artists, FileLevelTexts (saved, "ARTIST"), context + ": ARTIST in file order");
		CollectionAssert.AreEqual (expected.AlbumArtistNames, FileLevelTexts (saved, "ALBUM_ARTIST"), context + ": ALBUM_ARTIST in file order");
	}

	// Each album edit visits every Tag a bounded number of times, at N and 4N Tags of the worst shape: track
	// TITLEs that move after the album's Tag, ffmpeg Tags each holding a TITLE and an ALBUM, and one album TITLE.
	[TestMethod]
	public void AlbumEdits_AreLinearInTheTags ()
	{
		static byte[] Build (int count)
		{
			var blocks = new List<byte[]> ();
			for (var i = 0; i < count; i++) {
				blocks.Add (TagElement (30, SimpleTag ("TITLE", $"t{i}")));
				blocks.Add (Untargeted (SimpleTag ("TITLE", $"u{i}"), SimpleTag ("ALBUM", $"a{i}")));
			}

			blocks.Add (TagElement (50, SimpleTag ("TITLE", OldAlbum)));
			return Document (Nesting.EbmlElement (0x18538067, Nesting.EbmlElement (0x1254C367, Nesting.Concat ([.. blocks]))));
		}

		foreach (var (name, op) in new (string, Action<MatroskaTag>)[] {
			("Album get", t => _ = t.Album),
			("Title get", t => _ = t.Title),
			("Album set", t => t.Album = NewAlbum),
			("Album clear", t => t.Album = null),
			("Album write back", t => t.Album = t.Album),
		}) {
			long Steps (int count)
			{
				var tag = MatroskaFile.Read (Build (count)).File!.Tag;
				MatroskaTag.LevelSteps = 0;
				op (tag);
				return MatroskaTag.LevelSteps;
			}

			var one = Steps (500);
			var four = Steps (2000);
			Assert.IsTrue (one >= 1000, $"{name}: visited only {one} Tags of 1001; the counter is not counting");
			Assert.IsTrue (four <= 5 * one, $"{name}: {one} visits at 1001 Tags, {four} at 4001; not linear");
		}
	}

	// #205: ffprobe shows every PART_NUMBER as a track number, whatever its target. A file that does not already keep
	// its disc as the specification's PART_NUMBER at target 50 gets ffmpeg's DISC ("n" or "n/m"), which ffprobe,
	// exiftool and MediaInfo show as the disc; a file that does keeps that layout.
	static readonly Dictionary<string, Func<byte[]>> DiscLayouts = new () {
		["no Tags"] = () => AlbumLayout (null),
		["untargeted Tag"] = () => AlbumLayout (null, Untargeted ()),
		["untargeted DISC with a total"] = () => AlbumLayout (null, Untargeted (SimpleTag ("DISC", "1/4"))),
		["target 50 PART_NUMBER"] = () => AlbumLayout (null, TagElement (50, SimpleTag ("PART_NUMBER", "1")), TagElement (30, SimpleTag ("TITLE", "Song"))),
	};

	static readonly Dictionary<string, Action<MatroskaTag>> DiscEdits = new () {
		["disc"] = tag => tag.DiscNumber = 2,
		["disc and total"] = tag => { tag.DiscNumber = 2; tag.TotalDiscs = 3; },
		["disc and track"] = tag => { tag.DiscNumber = 2; tag.Track = 5; },
		["clear disc"] = tag => tag.DiscNumber = null,
	};

	// layout, edit, entry, then the DISC texts, the PART_NUMBER texts, DiscNumber, TotalDiscs and Track read back.
	public static IEnumerable<object?[]> DiscCases ()
	{
		string? N (uint? value) => value?.ToString (System.Globalization.CultureInfo.InvariantCulture);
		var expected = new Dictionary<(string, string), (string Disc, string Part, uint? Number, uint? Total, uint? Track)> {
			[("no Tags", "disc")] = ("2", "", 2, null, null),
			[("no Tags", "disc and total")] = ("2/3", "", 2, 3, null),
			[("no Tags", "disc and track")] = ("2", "5", 2, null, 5),
			[("no Tags", "clear disc")] = ("", "", null, null, null),
			[("untargeted Tag", "disc")] = ("2", "", 2, null, null),
			[("untargeted Tag", "disc and total")] = ("2/3", "", 2, 3, null),
			[("untargeted Tag", "disc and track")] = ("2", "5", 2, null, 5),
			[("untargeted Tag", "clear disc")] = ("", "", null, null, null),
			[("untargeted DISC with a total", "disc")] = ("2/4", "", 2, 4, null),
			[("untargeted DISC with a total", "disc and total")] = ("2/3", "", 2, 3, null),
			[("untargeted DISC with a total", "disc and track")] = ("2/4", "5", 2, 4, 5),
			[("untargeted DISC with a total", "clear disc")] = ("", "", null, 4, null),
			[("target 50 PART_NUMBER", "disc")] = ("", "2", 2, null, null),
			[("target 50 PART_NUMBER", "disc and total")] = ("", "2", 2, 3, null),
			[("target 50 PART_NUMBER", "disc and track")] = ("", "2|5", 2, null, 5),
			[("target 50 PART_NUMBER", "clear disc")] = ("", "", null, null, null),
		};
		foreach (var ((layout, edit), e) in expected)
			foreach (var entry in new[] { "MatroskaFile.Read", "path" })
				yield return [layout, edit, entry, e.Disc, e.Part, N (e.Number), N (e.Total), N (e.Track)];
	}

	[TestMethod]
	[DynamicData (nameof (DiscCases))]
	public async Task DiscEdit_NeverShowsAsASecondTrack (string layout, string edit, string entry, string disc, string part, string? number, string? total, string? track)
	{
		var saved = await EditAndSave (DiscLayouts[layout] (), entry, DiscEdits[edit]);

		Assert.AreEqual (disc, string.Join ("|", FileLevelTexts (saved, "DISC")), "DISC");
		Assert.AreEqual (part, string.Join ("|", FileLevelTexts (saved, "PART_NUMBER")), "PART_NUMBER");
		var tag = MatroskaFile.Read (saved).File!.Tag;
		Assert.AreEqual (number, tag.DiscNumber?.ToString (System.Globalization.CultureInfo.InvariantCulture), "DiscNumber");
		Assert.AreEqual (total, tag.TotalDiscs?.ToString (System.Globalization.CultureInfo.InvariantCulture), "TotalDiscs");
		Assert.AreEqual (track, tag.Track?.ToString (System.Globalization.CultureInfo.InvariantCulture), "Track");
	}

	// The track total, as for the disc (#205): ffprobe shows TOTAL_PARTS only as a raw tag, and shows ffmpeg's
	// PART_NUMBER "n/m" as the track with its total, as MediaInfo does. A file that does not already keep its total as
	// TOTAL_PARTS gets the total after its track number; one that does keeps that layout. A total with no track number
	// to follow has only TOTAL_PARTS.
	static readonly Dictionary<string, Func<byte[]>> TrackLayouts = new () {
		["no Tags"] = () => AlbumLayout (null),
		["ffmpeg n/m"] = () => AlbumLayout (null, Untargeted (SimpleTag ("PART_NUMBER", "5/12"))),
		["untargeted number"] = () => AlbumLayout (null, Untargeted (SimpleTag ("PART_NUMBER", "5"))),
		["track at 30"] = () => AlbumLayout (null, TagElement (30, SimpleTag ("PART_NUMBER", "5"))),
		["total at 50"] = () => AlbumLayout (null, TagElement (50, SimpleTag ("TOTAL_PARTS", "12")), TagElement (30, SimpleTag ("PART_NUMBER", "5"))),
		["untargeted total"] = () => AlbumLayout (null, Untargeted (SimpleTag ("PART_NUMBER", "5"), SimpleTag ("TOTAL_PARTS", "12"))),
		// A TOTAL_PARTS with no number is no total; the new one replaces it.
		["empty total at 50"] = () => AlbumLayout (null, TagElement (50, SimpleTag ("TOTAL_PARTS", "")), TagElement (30, SimpleTag ("PART_NUMBER", "5"))),
	};

	static readonly Dictionary<string, Action<MatroskaTag>> TrackEdits = new () {
		["total"] = tag => tag.TotalTracks = 13,
		["track"] = tag => tag.Track = 6,
		["track and total"] = tag => { tag.Track = 5; tag.TotalTracks = 12; },
		["clear total"] = tag => tag.TotalTracks = null,
	};

	// layout, edit, entry, then the PART_NUMBER texts, the TOTAL_PARTS texts, Track and TotalTracks read back.
	public static IEnumerable<object?[]> TrackTotalCases ()
	{
		string? N (uint? value) => value?.ToString (System.Globalization.CultureInfo.InvariantCulture);
		var expected = new Dictionary<(string, string), (string Part, string Total, uint? Track, uint? Count)> {
			[("no Tags", "total")] = ("", "13", null, 13),
			[("no Tags", "track and total")] = ("5/12", "", 5, 12),
			[("no Tags", "clear total")] = ("", "", null, null),
			[("ffmpeg n/m", "total")] = ("5/13", "", 5, 13),
			[("ffmpeg n/m", "track")] = ("6/12", "", 6, 12),
			[("ffmpeg n/m", "track and total")] = ("5/12", "", 5, 12),
			[("ffmpeg n/m", "clear total")] = ("5", "", 5, null),
			[("untargeted number", "total")] = ("5/13", "", 5, 13),
			[("untargeted number", "track")] = ("6", "", 6, null),
			[("untargeted number", "clear total")] = ("5", "", 5, null),
			[("track at 30", "total")] = ("5/13", "", 5, 13),
			[("track at 30", "track and total")] = ("5/12", "", 5, 12),
			[("track at 30", "clear total")] = ("5", "", 5, null),
			[("total at 50", "total")] = ("5", "13", 5, 13),
			[("total at 50", "track")] = ("6", "12", 6, 12),
			[("total at 50", "track and total")] = ("5", "12", 5, 12),
			[("total at 50", "clear total")] = ("5", "", 5, null),
			[("untargeted total", "total")] = ("5", "13", 5, 13),
			[("untargeted total", "track")] = ("6", "12", 6, 12),
			[("untargeted total", "clear total")] = ("5", "", 5, null),
			[("empty total at 50", "total")] = ("5/13", "", 5, 13),
		};
		foreach (var ((layout, edit), e) in expected)
			foreach (var entry in new[] { "MatroskaFile.Read", "path" })
				yield return [layout, edit, entry, e.Part, e.Total, N (e.Track), N (e.Count)];
	}

	[TestMethod]
	[DynamicData (nameof (TrackTotalCases))]
	public async Task TrackTotal_IsWrittenWhereFfprobeShowsIt (string layout, string edit, string entry, string part, string total, string? track, string? count)
	{
		var saved = await EditAndSave (TrackLayouts[layout] (), entry, TrackEdits[edit]);

		Assert.AreEqual (part, string.Join ("|", FileLevelTexts (saved, "PART_NUMBER")), "PART_NUMBER");
		var totals = FileLevelTexts (saved, "TOTAL_PARTS");
		Assert.AreEqual (total, string.Join ("|", totals), "TOTAL_PARTS");
		if (total.Length == 0)
			Assert.IsEmpty (totals, "an empty TOTAL_PARTS is left");
		var tag = MatroskaFile.Read (saved).File!.Tag;
		Assert.AreEqual (track, tag.Track?.ToString (System.Globalization.CultureInfo.InvariantCulture), "Track");
		Assert.AreEqual (count, tag.TotalTracks?.ToString (System.Globalization.CultureInfo.InvariantCulture), "TotalTracks");
	}

	static async Task<byte[]> EditAndSave (byte[] original, string entry, Action<MatroskaTag> edit)
	{
		var fs = new MockFileSystem ();
		fs.AddFile ("/in.mka", original);
		var opened = entry switch {
			"MatroskaFile.Read" => MatroskaFile.Read (original).File,
			"ReadFromData" => (MatroskaFile?)MediaFile.ReadFromData (original, "in.mka").File,
			"stream" => (MatroskaFile?)MediaFile.Read (new MemoryStream (original), "in.mka").File,
			"path" => (MatroskaFile?)MediaFile.Read ("/in.mka", fs).File,
			"async path" => (MatroskaFile?)(await MediaFile.ReadAsync ("/in.mka", fs)).File,
			_ => throw new ArgumentException (entry),
		};
		Assert.IsNotNull (opened, entry);
		edit (opened.Tag);
		var result = entry switch {
			"path" => opened.SaveToFile ("/in.mka", fs),
			"async path" => await opened.SaveToFileAsync ("/in.mka", fs),
			_ => opened.SaveToFile ("/in.mka", original, fs),
		};
		Assert.IsTrue (result.IsSuccess, result.Error);
		return fs.ReadAllBytes ("/in.mka");
	}

	static byte[] AlbumLayout (string? segmentTitle, params byte[][] tags)
	{
		var info = segmentTitle is null ? [] : SegmentInfo (segmentTitle);
		return DocumentWithSegment (info, TagsElement (tags), Master (0x1F43B675, new byte[] { 1 }));
	}

	static byte[] SegmentInfo (string title) => Master (MatroskaIds.Info, Element (MatroskaIds.SegmentTitle, Encoding.UTF8.GetBytes (title)));

	// ffmpeg's untargeted Tag: an empty Targets and the muxer name.
	static byte[] Untargeted (params byte[][] simpleTags) =>
		Master (0x7373, Nesting.Concat (Master (0x63C0, Array.Empty<byte> ()), SimpleTag ("ENCODER", "Lavf"), Nesting.Concat (simpleTags)));

	/// <summary>The text of every top-level SimpleTag named <paramref name="name"/>, Tag by Tag in file order.</summary>
	static string[] FileLevelTexts (byte[] file, string name)
	{
		Assert.IsTrue (TrySegmentBody (file, out var body, out _));
		var texts = new List<string> ();
		foreach (var tags in Children (body, MatroskaIds.Tags)) {
			foreach (var tag in Children (tags, MatroskaIds.Tag)) {
				foreach (var simple in Children (tag, MatroskaIds.SimpleTag)) {
					var tagName = Children (simple, MatroskaIds.TagName);
					var text = Children (simple, MatroskaIds.TagString);
					if (tagName.Count == 1 && Encoding.UTF8.GetString (tagName[0]) == name && text.Count == 1)
						texts.Add (Encoding.UTF8.GetString (text[0]));
				}
			}
		}

		return [.. texts];
	}

	static List<byte[]> Children (byte[] body, ulong id)
	{
		var found = new List<byte[]> ();
		var offset = 0;
		while (offset < body.Length && EbmlReader.TryRead (body, offset, body.Length, out var element) && !element.UnknownSize) {
			if (element.Id == id)
				found.Add (body.AsSpan (element.DataOffset, (int)element.DataLength).ToArray ());
			offset = element.End;
		}

		return found;
	}
}
