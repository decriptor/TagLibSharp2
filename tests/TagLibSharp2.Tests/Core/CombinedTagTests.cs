// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Id3;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Xiph;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// Tests for <see cref="CombinedTag"/> — a Tag facade that exposes a unified view
/// over multiple underlying Tag instances in a well-defined priority order.
/// </summary>
/// <remarks>
/// The motivating case is an MP3 file that contains both an ID3v2 tag and an
/// ID3v1 tag. Per the ID3v1 specification (https://id3.org/ID3v1), ID3v1 has
/// strict field length limits (title/artist/album capped at 30 bytes, year at
/// 4 bytes, etc.). ID3v2 has no such limits. When both are present, taggers
/// generally treat ID3v2 as authoritative and ID3v1 as a legacy-compat copy,
/// so reads must prefer ID3v2 and fall back to ID3v1 for fields missing in v2.
/// </remarks>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Core")]
public class CombinedTagTests
{
	/// <summary>
	/// When the primary tag has a field value, that value wins regardless of what
	/// later tags hold. This implements the "ID3v2 is authoritative" convention.
	/// </summary>
	[TestMethod]
	public void Title_PrimaryTagValueWinsOverSecondary ()
	{
		var primary = new Id3v2Tag { Title = "From Primary" };
		var secondary = new Id3v1Tag { Title = "From Secondary" };

		var combined = new CombinedTag (primary, secondary);

		Assert.AreEqual ("From Primary", combined.Title);
	}

	/// <summary>
	/// When the primary tag does not have a value for a field, the combined tag
	/// falls back to later tags. This prevents ID3v1-only information (typical
	/// for files tagged prior to widespread ID3v2 adoption) from being lost.
	/// </summary>
	[TestMethod]
	public void Title_FallsBackToSecondaryWhenPrimaryIsEmpty ()
	{
		var primary = new Id3v2Tag ();
		var secondary = new Id3v1Tag { Title = "Only In Secondary" };

		var combined = new CombinedTag (primary, secondary);

		Assert.AreEqual ("Only In Secondary", combined.Title);
	}

	/// <summary>
	/// A frame that is there and holds no text is not a value: "Text uses the first non-empty value so a blank ID3v2
	/// frame falls through to ID3v1" (the <see cref="CombinedTag"/> remarks). The first test above has no frame at all,
	/// which a view that only skipped null would pass too.
	/// </summary>
	[TestMethod]
	public void Title_EmptyFrameInTheFirstTag_FallsThroughToTheLaterTag ()
	{
		var primary = Id3v2Tag.Read (TestBuilders.Id3v2.CreateTagWithTextFrame ("TIT2", "", version: 4)).Tag!;
		Assert.AreEqual ("", primary.Title, "the fixture holds an empty title frame");
		var secondary = new Id3v1Tag { Title = "Song" };

		Assert.AreEqual ("Song", new CombinedTag (primary, secondary).Title);
	}

	/// <summary>
	/// The same through a file, as rippers and tag cleaners leave them: an ID3v2.4 tag whose TIT2 is empty, forty
	/// MPEG frames and an ID3v1 tag titled "Song". Measured on these bytes, ffprobe 9.1 (TAG:title=Song) and MediaInfo
	/// 26.12 (Title: Song) show the ID3v1 title; ExifTool 13.71 lists both tags' titles.
	/// </summary>
	[TestMethod]
	public void Mp3_EmptyId3v2TitleFrame_ShowsTheId3v1Title ()
	{
		byte[] bytes = [
			.. TestBuilders.Id3v2.CreateTagWithTextFrame ("TIT2", "", version: 4),
			.. TagLibSharp2.Tests.Aac.AacTestBuilder.Mp3Frames (40),
			.. TestBuilders.Id3v1.CreateTag (title: "Song")];

		var file = TagLibSharp2.Mpeg.Mp3File.Read (bytes).File!;

		Assert.AreEqual ("", file.Id3v2Tag!.Title, "the ID3v2 tag holds an empty title frame");
		Assert.AreEqual ("Song", file.Id3v1Tag!.Title);
		Assert.AreEqual ("Song", file.Tag!.Title);
	}

	/// <summary>
	/// The same for an APEv2 item with an empty value in front of an ID3v1 tag, the pair a raw AAC file's view reads.
	/// </summary>
	[TestMethod]
	public void Aac_EmptyApeTitleItem_ShowsTheId3v1Title ()
	{
		var ape = new TagLibSharp2.Ape.ApeTag ();
		ape.SetValue ("Title", "");
		byte[] bytes = [
			.. TagLibSharp2.Tests.Aac.AacTestBuilder.Adts (4),
			.. ape.Render ().Span,
			.. TestBuilders.Id3v1.CreateTag (title: "Song")];

		var file = TagLibSharp2.Aac.AacFile.Read (bytes).File!;

		Assert.AreEqual ("", file.ApeTag!.Title, "the APE tag holds an empty title item");
		Assert.AreEqual ("Song", file.Id3v1Tag!.Title);
		Assert.AreEqual ("Song", file.Tag!.Title);
	}

	/// <summary>
	/// A null tag in the priority list is skipped. This supports the common
	/// case where a file is being read and one of the tag blocks is absent.
	/// </summary>
	[TestMethod]
	public void Title_SkipsNullTagsInPriorityList ()
	{
		var secondary = new Id3v1Tag { Title = "From Secondary" };

		var combined = new CombinedTag (null, secondary);

		Assert.AreEqual ("From Secondary", combined.Title);
	}

	/// <summary>
	/// All string fields follow the same first-non-empty selection across the
	/// priority list. This test locks in the uniform behavior rather than
	/// relying on only Title/Genre from earlier tests.
	/// </summary>
	[TestMethod]
	public void AllStringFields_ReturnFirstNonEmptyValueAcrossTags ()
	{
		var primary = new Id3v2Tag { Artist = "Primary Artist" };
		var secondary = new Id3v1Tag {
			Album = "Secondary Album",
			Year = "2001",
			Comment = "Secondary Comment",
			Genre = "Rock", // must be a valid ID3v1 genre (https://id3.org/ID3v1)
		};

		var combined = new CombinedTag (primary, secondary);

		Assert.AreEqual ("Primary Artist", combined.Artist, "Artist from primary");
		Assert.AreEqual ("Secondary Album", combined.Album, "Album falls back to secondary");
		Assert.AreEqual ("2001", combined.Year, "Year falls back to secondary");
		Assert.AreEqual ("Secondary Comment", combined.Comment, "Comment falls back to secondary");
		Assert.AreEqual ("Rock", combined.Genre, "Genre falls back to secondary");
	}

	/// <summary>
	/// Track (uint?) follows the same first-non-null pattern as string fields.
	/// </summary>
	[TestMethod]
	public void Track_ReturnsFirstNonNullValueAcrossTags ()
	{
		var primary = new Id3v2Tag ();
		var secondary = new Id3v1Tag { Track = 7 };

		var combined = new CombinedTag (primary, secondary);

		Assert.AreEqual ((uint)7, combined.Track);
	}

	/// <summary>
	/// <see cref="CombinedTag.TagType"/> aggregates the tag type flags of every
	/// non-null member. This lets callers check "does this file have Xiph data?"
	/// via a single bitwise query.
	/// </summary>
	[TestMethod]
	public void TagType_AggregatesFlagsAcrossMembers ()
	{
		var combined = new CombinedTag (new Id3v2Tag (), new Id3v1Tag ());

		Assert.AreEqual (TagTypes.Id3v2 | TagTypes.Id3v1, combined.TagType);
	}

	/// <summary>
	/// <see cref="CombinedTag.Pictures"/> unions pictures across member tags and
	/// deduplicates on (PictureType, MimeType, PictureData). The dedup behavior
	/// mirrors FlacTag's and is the library convention (see also TagLib C++,
	/// Jaudiotagger).
	/// </summary>
	[TestMethod]
	public void Pictures_UnionsAcrossTagsWithDedup ()
	{
		var sharedBytes = new byte[] { 0x01, 0x02 };
		var primary = new Id3v2Tag ();
		primary.Pictures = [new FlacPicture ("image/jpeg", PictureType.FrontCover, "first tag's",
			new BinaryData (sharedBytes), 0, 0, 0, 0)];
		var secondary = new Id3v2Tag ();
		secondary.Pictures = [
			new FlacPicture ("image/jpeg", PictureType.FrontCover, "second tag's",
				new BinaryData (sharedBytes), 0, 0, 0, 0),
			new FlacPicture ("image/jpeg", PictureType.BackCover, "",
				new BinaryData (new byte[] { 0x03 }), 0, 0, 0, 0),
		];

		var combined = new CombinedTag (primary, secondary);

		Assert.AreEqual (2, combined.Pictures.Length,
			"duplicate front cover across tags dedupes; distinct back cover remains");
		// Which two: the front cover once, from the first tag, then the back cover the second tag adds. The two
		// front covers differ only in their descriptions, which are not part of what makes them the same picture,
		// so the description says which tag's copy was kept.
		Assert.AreEqual (PictureType.FrontCover, combined.Pictures[0].PictureType);
		Assert.AreEqual ("first tag's", combined.Pictures[0].Description);
		CollectionAssert.AreEqual (sharedBytes, combined.Pictures[0].PictureData.ToArray ());
		Assert.AreEqual (PictureType.BackCover, combined.Pictures[1].PictureType);
		CollectionAssert.AreEqual (new byte[] { 0x03 }, combined.Pictures[1].PictureData.ToArray ());
	}

	/// <summary>
	/// Setters write through to every non-null underlying tag so content stays
	/// consistent across formats. For MP3, that means a single
	/// <c>file.Tag.Title = "x"</c> updates both ID3v2 and ID3v1, matching the
	/// round-trip expectation that saving a file emits matching values in both.
	/// Per-format length/encoding limits (e.g. ID3v1's 30-byte cap,
	/// https://id3.org/ID3v1) still apply when each member stores the value.
	/// </summary>
	[TestMethod]
	public void Setters_WriteThroughToEveryMember ()
	{
		var primary = new Id3v2Tag { Title = "Original 2", Track = 1 };
		var secondary = new Id3v1Tag { Title = "Original 1", Track = 2 };
		var combined = new CombinedTag (primary, secondary);

		combined.Title = "Changed";
		combined.Track = 42;

		Assert.AreEqual ("Changed", primary.Title);
		Assert.AreEqual ("Changed", secondary.Title);
		Assert.AreEqual ((uint)42, primary.Track);
		Assert.AreEqual ((uint)42, secondary.Track);
	}

	/// <summary>
	/// A <see cref="CombinedTag"/> is a view — it has no standalone binary
	/// representation. Callers should render the owning file or a specific
	/// underlying tag; calling <see cref="Tag.Render"/> on the facade throws
	/// to surface the misuse instead of silently returning empty bytes.
	/// </summary>
	[TestMethod]
	public void Render_ThrowsNotSupported ()
	{
		var combined = new CombinedTag (new Id3v2Tag { Title = "x" });

		Assert.ThrowsExactly<NotSupportedException> (() => combined.Render ());
	}

	/// <summary>
	/// <see cref="Tag.Clear"/> on the facade clears every non-null underlying
	/// tag. Callers expect "clear the tag" to actually zero out the metadata,
	/// not silently succeed with the old values intact.
	/// </summary>
	[TestMethod]
	public void Clear_ClearsEveryUnderlyingMember ()
	{
		var primary = new Id3v2Tag { Title = "Wipe Me" };
		var secondary = new Id3v1Tag { Title = "Also Wipe Me" };
		var combined = new CombinedTag (primary, secondary);

		combined.Clear ();

		Assert.IsTrue (string.IsNullOrEmpty (primary.Title));
		Assert.IsTrue (string.IsNullOrEmpty (secondary.Title));
	}

	/// <summary>
	/// Album artist is an ID3v2 TPE2 frame and a Vorbis ALBUMARTIST field.
	/// ID3v1 has no such field (https://id3.org/ID3v1). The facade must still
	/// return the primary value, and fall through when the primary is blank.
	/// </summary>
	[TestMethod]
	public void AlbumArtist_PrefersPrimaryThenFallsBack ()
	{
		var primary = new Id3v2Tag { AlbumArtist = "Primary" };
		var secondary = new Id3v2Tag { AlbumArtist = "Secondary" };

		Assert.AreEqual ("Primary", new CombinedTag (primary, secondary).AlbumArtist);

		var emptyPrimary = new Id3v2Tag ();
		Assert.AreEqual ("Secondary", new CombinedTag (emptyPrimary, secondary).AlbumArtist);
	}

	/// <summary>
	/// Performers is the full artist list (ID3v2 TPE1 can repeat; Vorbis allows
	/// multiple ARTIST fields, https://xiph.org/vorbis/doc/v-comment.html).
	/// The base Tag implementation collapses that to the first name. The facade
	/// must not.
	/// </summary>
	[TestMethod]
	public void Performers_ReturnsEveryNameFromThePrimaryTag ()
	{
		var primary = new Id3v2Tag { Performers = ["Ada", "Bea"] };
		var secondary = new Id3v1Tag { Artist = "Only One" };

		var combined = new CombinedTag (primary, secondary);

		Assert.HasCount (2, combined.Performers);
		Assert.AreEqual ("Ada", combined.Performers[0]);
		Assert.AreEqual ("Bea", combined.Performers[1]);
	}

	/// <summary>
	/// The compilation flag of the first tag is the view's, whether that tag stores the flag as 0 or does not store
	/// it: the rule <see cref="CombinedTag"/> documents ("IsCompilation uses the first tag's value, including
	/// false"). TCMP is iTunes' frame, a text frame holding "1" or "0"; it is in no ID3v2 specification.
	/// </summary>
	[TestMethod]
	[DataRow ("0", DisplayName = "TCMP of 0 in the first tag")]
	[DataRow (null, DisplayName = "no TCMP in the first tag")]
	public void IsCompilation_PrimaryFalseWins (string? tcmp)
	{
		var primary = tcmp is null
			? new Id3v2Tag { IsCompilation = false }
			: Id3v2Tag.Read (TestBuilders.Id3v2.CreateTagWithTextFrame ("TCMP", tcmp, version: 4)).Tag!;
		Assert.AreEqual (tcmp, primary.GetTextFrame ("TCMP"), "the fixture stores the flag as the row says");
		var secondary = new Id3v2Tag { IsCompilation = true };
		Assert.AreEqual ("1", secondary.GetTextFrame ("TCMP"));

		Assert.IsFalse (new CombinedTag (primary, secondary).IsCompilation);
	}

	/// <summary>
	/// Writing album artist updates the ID3v2 tag. ID3v1 cannot store it, so
	/// its value stays null (https://id3.org/ID3v1).
	/// </summary>
	[TestMethod]
	public void AlbumArtist_WriteThroughUpdatesId3v2Only ()
	{
		var primary = new Id3v2Tag ();
		var secondary = new Id3v1Tag { Title = "Keep" };
		var combined = new CombinedTag (primary, secondary);

		combined.AlbumArtist = "Various";

		Assert.AreEqual ("Various", primary.AlbumArtist);
		Assert.IsNull (secondary.AlbumArtist);
		Assert.AreEqual ("Keep", secondary.Title);
	}
}
