// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Xiph;

namespace TagLibSharp2.Tests.Xiph;

/// <summary>
/// Tests for the FLAC tag abstraction surfaced by <see cref="FlacFile.Tag"/>.
/// </summary>
/// <remarks>
/// FLAC can store pictures in two locations:
/// <list type="bullet">
///   <item>Native PICTURE metadata blocks (block type 6) — RFC 9639 §8.8.</item>
///   <item>METADATA_BLOCK_PICTURE fields inside the VORBIS_COMMENT block (base64-encoded) —
///     https://wiki.xiph.org/VorbisComment#METADATA_BLOCK_PICTURE.</item>
/// </list>
/// The <see cref="FlacFile.Tag"/> view must surface pictures from both locations (Issue #6).
/// </remarks>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Xiph")]
public class FlacTagTests
{
	/// <summary>
	/// Reproduces GitHub Issue #6: a FLAC file with a native PICTURE block must
	/// surface that picture through the unified <see cref="FlacFile.Tag"/> view.
	/// </summary>
	/// <remarks>
	/// Per RFC 9639 §8.8 and https://xiph.org/flac/format.html#metadata_block_picture,
	/// the PICTURE metadata block (type 6) is the canonical picture storage for FLAC.
	/// Prior to this fix, <c>FlacFile.Tag</c> returned the raw VorbisComment, whose
	/// Pictures property only reflects METADATA_BLOCK_PICTURE entries, missing the
	/// native PICTURE block.
	/// </remarks>
	[TestMethod]
	public void Tag_Pictures_IncludesNativePictureBlocks ()
	{
		var data = TestBuilders.Flac.CreateWithPicture (PictureType.FrontCover);

		var result = FlacFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (1, result.File!.Pictures.Count, "precondition: file has one PICTURE block");
		Assert.IsNotNull (result.File.Tag, "Tag view must be available");
		Assert.AreEqual (1, result.File.Tag!.Pictures.Length,
			"Tag.Pictures must surface native PICTURE blocks (Issue #6 / RFC 9639 §8.8)");
	}

	/// <summary>
	/// A FLAC file whose picture is embedded as a METADATA_BLOCK_PICTURE field inside
	/// the VORBIS_COMMENT block (with no separate PICTURE metadata block) must still
	/// surface the picture through <see cref="FlacFile.Tag"/>.
	/// </summary>
	/// <remarks>
	/// Per https://wiki.xiph.org/VorbisComment#METADATA_BLOCK_PICTURE, pictures may be
	/// embedded directly in the Vorbis comment as base64-encoded METADATA_BLOCK_PICTURE
	/// fields whose decoded payload is identical to a FLAC PICTURE block body. This is
	/// the canonical storage for Ogg Vorbis/Opus and is legal (though discouraged) inside
	/// FLAC files written by older or Ogg-oriented tools.
	/// </remarks>
	[TestMethod]
	public void Tag_Pictures_IncludesMetadataBlockPictureFromVorbisComment ()
	{
		var data = BuildFlacWithEmbeddedPicture ();

		var result = FlacFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (0, result.File!.Pictures.Count,
			"precondition: file has no native PICTURE blocks");
		Assert.IsNotNull (result.File.VorbisComment);
		Assert.AreEqual (1, result.File.VorbisComment!.Pictures.Length,
			"precondition: picture is in VorbisComment via METADATA_BLOCK_PICTURE");
		Assert.AreEqual (1, result.File.Tag!.Pictures.Length,
			"Tag.Pictures must surface METADATA_BLOCK_PICTURE entries (Vorbis Comment spec)");
	}

	// The same, in a file no library code wrote (XiphSpec): "fLaC", STREAMINFO and a VORBIS_COMMENT block flagged last
	// (RFC 9639 §8.1, §8.6) that holds a title and a METADATA_BLOCK_PICTURE field, whose value is the base64 (RFC 4648
	// §4) of a PICTURE block's body (RFC 9639 §8.8), as https://wiki.xiph.org/VorbisComment#METADATA_BLOCK_PICTURE
	// gives it. Every field of the picture differs from every other. Its 52 bytes encode with two '=' of padding.
	[TestMethod]
	public void Tag_Pictures_ReadsAMetadataBlockPictureFieldWrittenFromTheSpecification ()
	{
		byte[] jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x05];
		var field = "METADATA_BLOCK_PICTURE=" + Convert.ToBase64String (XiphSpec.Picture (3, "image/jpeg", "Front", 300, 200, 24, 0, jpeg));
		Assert.EndsWith ("==", field);
		byte[] data = [
			.. "fLaC"u8,
			.. TestBuilders.Flac.CreateMetadataBlock (0, TestBuilders.Flac.CreateStreamInfoBody (44100, 2, 16, 88200)),
			.. TestBuilders.Flac.CreateMetadataBlock (4, XiphSpec.CommentHeader ("Encoder 1.0", "TITLE=Dawn", field), last: true)];

		var result = FlacFile.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.HasCount (0, result.File!.Pictures, "the file has no PICTURE block");
		var tag = result.File.Tag!;
		Assert.AreEqual ("Dawn", tag.Title);
		Assert.HasCount (1, tag.Pictures);
		var picture = tag.Pictures[0];
		Assert.AreEqual (
			"FrontCover image/jpeg 'Front' data FFD8FFE005",
			$"{picture.PictureType} {picture.MimeType} '{picture.Description}' data {Convert.ToHexString (picture.PictureData.ToArray ())}");
		var flac = Assert.IsInstanceOfType<FlacPicture> (picture);
		Assert.AreEqual ("300x200 depth 24 colours 0", $"{flac.Width}x{flac.Height} depth {flac.ColorDepth} colours {flac.ColorCount}");
	}

	/// <summary>
	/// Setting <see cref="FlacFile.Tag"/>.Pictures must write to the canonical FLAC
	/// PICTURE metadata blocks (per RFC 9639 §8.8), not the legacy METADATA_BLOCK_PICTURE
	/// entries in the VorbisComment block. The FLAC spec defines PICTURE blocks as the
	/// native picture storage for FLAC; METADATA_BLOCK_PICTURE exists primarily for
	/// Ogg Vorbis/Opus containers that lack metadata blocks.
	/// </summary>
	[TestMethod]
	public void Tag_SetPictures_WritesToNativePictureBlocks ()
	{
		// The view is always present. Setting a field creates the Vorbis comment.
		var data = TestBuilders.Flac.CreateWithVorbisComment ("seed", "seed");
		var file = FlacFile.Read (data).File!;

		var picture = new FlacPicture ("image/jpeg", PictureType.FrontCover, "",
			new BinaryData (new byte[] { 0xFF, 0xD8, 0xCA, 0xFE }), 10, 10, 24, 0);
		file.Tag!.Pictures = [picture];

		Assert.AreEqual (1, file.Pictures.Count,
			"Tag.Pictures setter must write to native PICTURE blocks (RFC 9639 §8.8)");
		Assert.AreEqual (PictureType.FrontCover, file.Pictures[0].PictureType);
	}

	/// <summary>
	/// After setting <see cref="FlacFile.Tag"/>.Pictures, any pre-existing
	/// METADATA_BLOCK_PICTURE entries in the VorbisComment must be stripped so that
	/// Tag.Pictures has a single source of truth (the PICTURE metadata blocks) and
	/// the file does not carry duplicated/divergent picture data after a round-trip.
	/// </summary>
	[TestMethod]
	public void Tag_SetPictures_StripsLegacyMetadataBlockPictureEntries ()
	{
		var seed = TestBuilders.Flac.CreateWithVorbisComment ("seed", "seed");
		var file = FlacFile.Read (seed).File!;
		file.VorbisComment!.Pictures = [new FlacPicture ("image/jpeg", PictureType.BackCover, "",
			new BinaryData (new byte[] { 0xDE, 0xAD }), 10, 10, 24, 0)];
		Assert.AreEqual (1, file.VorbisComment.Pictures.Length, "precondition: embedded picture present");

		file.Tag!.Pictures = [new FlacPicture ("image/jpeg", PictureType.FrontCover, "",
			new BinaryData (new byte[] { 0xBE, 0xEF }), 10, 10, 24, 0)];

		Assert.AreEqual (0, file.VorbisComment.Pictures.Length,
			"Legacy METADATA_BLOCK_PICTURE entries must be cleared when Tag.Pictures is set");
		Assert.AreEqual (1, file.Pictures.Count, "New picture lives in native PICTURE block");
	}

	/// <summary>
	/// Text fields read through <see cref="FlacFile.Tag"/> reflect the values stored
	/// in the VorbisComment, since the Vorbis comment block is the only tag-field
	/// storage defined for FLAC (RFC 9639 §8.6). Writes must also round-trip through
	/// the VorbisComment.
	/// </summary>
	[TestMethod]
	public void Tag_TextFields_ReadAndWriteThroughVorbisComment ()
	{
		var data = TestBuilders.Flac.CreateWithVorbisComment ("Original Title", "Original Artist");
		var file = FlacFile.Read (data).File!;

		Assert.AreEqual ("Original Title", file.Tag!.Title);
		Assert.AreEqual ("Original Artist", file.Tag.Artist);

		file.Tag.Title = "New Title";
		file.Tag.Album = "New Album";

		Assert.AreEqual ("New Title", file.VorbisComment!.Title);
		Assert.AreEqual ("New Album", file.VorbisComment.Album);
	}

	/// <summary>
	/// When the same picture appears in both a native PICTURE block and as a
	/// METADATA_BLOCK_PICTURE entry in the VorbisComment, the unified Tag view
	/// must deduplicate — the caller should see one logical picture, not two.
	/// </summary>
	/// <remarks>
	/// This duplicated-storage state is a real-world pattern: some older taggers
	/// write to both locations for compatibility, and modern libraries (TagLib,
	/// Mutagen, Jaudiotagger) all dedupe on read so callers see one entry per
	/// logical picture. Two pictures are the same when every field is: type, media type, description, width, height,
	/// colour depth, colour count and data: FlacPictureWriteBackTests shows two that differ only in the description,
	/// or only in the dimensions, as two pictures.
	/// </remarks>
	[TestMethod]
	public void Tag_Pictures_DedupesWhenBothSourcesHoldSamePicture ()
	{
		var data = BuildFlacWithPictureInBothLocations ();

		var result = FlacFile.Read (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (1, result.File!.Pictures.Count, "precondition: one native PICTURE block");
		Assert.AreEqual (1, result.File.VorbisComment!.Pictures.Length,
			"precondition: one METADATA_BLOCK_PICTURE entry");
		Assert.AreEqual (1, result.File.Tag!.Pictures.Length,
			"identical pictures in both storage locations must dedupe to one");
	}

	/// <summary>
	/// When distinct pictures are present in both storage locations, the unified
	/// Tag view returns all of them. Dedup applies only to identical content.
	/// </summary>
	[TestMethod]
	public void Tag_Pictures_UnionsDistinctPicturesFromBothSources ()
	{
		var seed = TestBuilders.Flac.CreateWithVorbisComment ("seed", "seed");
		var file = FlacFile.Read (seed).File!;

		file.VorbisComment!.Pictures = [new FlacPicture ("image/jpeg", PictureType.BackCover, "",
			new BinaryData (new byte[] { 0xCA, 0xFE }), 10, 10, 24, 0)];
		file.AddPicture (new FlacPicture ("image/jpeg", PictureType.FrontCover, "",
			new BinaryData (new byte[] { 0xFE, 0xED }), 10, 10, 24, 0));

		var rendered = file.Render (seed).ToArray ();
		var result = FlacFile.Read (rendered);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (2, result.File!.Tag!.Pictures.Length,
			"Distinct pictures from both storage locations must union to 2");
	}

	/// <summary>
	/// Integration: direct reproduction of GitHub Issue #6. Reading a FLAC file via
	/// <see cref="MediaFile.ReadFromData"/> must yield a <see cref="MediaFileResult"/>
	/// whose <c>Tag.Pictures</c> matches the underlying file's pictures.
	/// </summary>
	[TestMethod]
	public void MediaFile_ReadFromData_Flac_TagPicturesMatchFilePictures ()
	{
		var data = TestBuilders.Flac.CreateWithPicture (PictureType.FrontCover);

		var result = MediaFile.ReadFromData (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.IsNotNull (result.File);
		Assert.IsNotNull (result.Tag);

		var flac = (FlacFile)result.File!;
		Assert.AreEqual (flac.Pictures.Count, result.Tag!.Pictures.Length,
			"MediaFileResult.Tag.Pictures must match File.Pictures (Issue #6)");
	}

	/// <summary>
	/// All text fields read through <see cref="FlacFile.Tag"/> reflect the
	/// VorbisComment's values, and writes create a VorbisComment if none exists.
	/// Extends <see cref="Tag_TextFields_ReadAndWriteThroughVorbisComment"/> to
	/// every abstract string/uint field defined on <see cref="Tag"/>.
	/// </summary>
	[TestMethod]
	public void Tag_AllTextFields_DelegateToVorbisComment ()
	{
		// Start from a file with a VorbisComment so Tag is non-null;
		// the facade still auto-creates the comment on first write, but
		// accessing Tag on a truly empty FLAC returns null (see
		// Tag_AbsentMetadata_ReturnsNull).
		var data = TestBuilders.Flac.CreateWithVorbisComment ("seed", "seed");
		var file = FlacFile.Read (data).File!;

		file.Tag!.Artist = "A";
		file.Tag.Year = "2026";
		file.Tag.Comment = "C";
		file.Tag.Genre = "Rock";
		file.Tag.Track = 3;

		Assert.AreEqual ("A", file.VorbisComment!.Artist);
		Assert.AreEqual ("2026", file.VorbisComment.Year);
		Assert.AreEqual ("C", file.VorbisComment.Comment);
		Assert.AreEqual ("Rock", file.VorbisComment.Genre);
		Assert.AreEqual ((uint)3, file.VorbisComment.Track);
	}

	/// <summary>
	/// <see cref="FlacTag.TagType"/> advertises both Xiph (the comment block)
	/// and FlacMetadata (the native PICTURE/CueSheet blocks it also fronts).
	/// </summary>
	[TestMethod]
	public void Tag_TagType_AdvertisesXiphAndFlacMetadata ()
	{
		var data = TestBuilders.Flac.CreateWithVorbisComment ("seed", "seed");
		var file = FlacFile.Read (data).File!;

		Assert.AreEqual (TagTypes.Xiph | TagTypes.FlacMetadata, file.Tag!.TagType);
	}

	/// <summary>
	/// A FLAC file with no Vorbis comment still has a tag view. Reading it does
	/// not create a comment block. Setting a field does.
	/// </summary>
	[TestMethod]
	public void Tag_AbsentMetadata_ViewDoesNotCreateBlockUntilSet ()
	{
		var file = FlacFile.Read (TestBuilders.Flac.CreateMinimal ()).File!;

		Assert.IsNull (file.VorbisComment);
		Assert.AreEqual (0, file.Pictures.Count);
		Assert.IsNotNull (file.Tag);
		Assert.IsTrue (file.Tag!.IsEmpty);
		Assert.IsNull (file.VorbisComment);

		file.Tag.Title = "Hello";

		Assert.AreEqual ("Hello", file.VorbisComment!.Title);
	}

	/// <summary>
	/// <see cref="FlacTag.Render"/> throws because the tag's state is spread
	/// across multiple FLAC metadata blocks and is rendered as part of the full
	/// file layout. Callers should render via <see cref="FlacFile.Render"/>.
	/// </summary>
	[TestMethod]
	public void Tag_Render_ThrowsNotSupported ()
	{
		var data = TestBuilders.Flac.CreateWithVorbisComment ("x", "y");
		var file = FlacFile.Read (data).File!;

		Assert.ThrowsExactly<NotSupportedException> (() => file.Tag!.Render ());
	}

	/// <summary>
	/// Text metadata in a FLAC file lives in the VORBIS_COMMENT block
	/// (https://xiph.org/flac/format.html, https://xiph.org/vorbis/doc/v-comment.html).
	/// The tag view has to read and write those fields, not only title and pictures.
	/// ALBUMARTIST, LYRICS, REPLAYGAIN_TRACK_GAIN, and MUSICBRAINZ_TRACKID are the
	/// names VorbisComment already stores (https://wiki.xiph.org/VorbisComment).
	/// </summary>
	[TestMethod]
	public void Tag_ExtendedFields_DelegateToVorbisComment ()
	{
		var data = TestBuilders.Flac.CreateWithVorbisComment ("Title", "Artist");
		var file = FlacFile.Read (data).File!;

		file.Tag!.AlbumArtist = "The Band";
		file.Tag.Lyrics = "la la";
		file.Tag.ReplayGainTrackGain = "-3.50 dB";
		file.Tag.MusicBrainzTrackId = "9b1d6b8a-8c0e-4c0a-9f1a-6e5d4c3b2a10";
		file.Tag.Performers = ["Ada", "Bea"];

		Assert.AreEqual ("The Band", file.VorbisComment!.AlbumArtist);
		Assert.AreEqual ("la la", file.Tag.Lyrics);
		Assert.AreEqual ("-3.50 dB", file.VorbisComment.ReplayGainTrackGain);
		Assert.AreEqual ("9b1d6b8a-8c0e-4c0a-9f1a-6e5d4c3b2a10", file.VorbisComment.MusicBrainzTrackId);
		Assert.HasCount (2, file.Tag.Performers);
		Assert.AreEqual ("Ada", file.Tag.Performers[0]);
		Assert.AreEqual ("Bea", file.Tag.Performers[1]);
	}

	/// <summary>
	/// <see cref="FlacTag.Clear"/> clears every metadata source this view surfaces:
	/// the VorbisComment fields (including embedded METADATA_BLOCK_PICTURE entries)
	/// and the native PICTURE blocks held on the file.
	/// </summary>
	[TestMethod]
	public void Tag_Clear_ClearsCommentAndPictureBlocks ()
	{
		var seed = TestBuilders.Flac.CreateWithVorbisComment ("Wipe Me", "Wipe Artist");
		var file = FlacFile.Read (seed).File!;
		file.AddPicture (new FlacPicture ("image/jpeg", PictureType.FrontCover, "",
			new BinaryData (new byte[] { 0x01 }), 10, 10, 24, 0));

		file.Tag!.Clear ();

		Assert.IsTrue (string.IsNullOrEmpty (file.VorbisComment!.Title),
			"VorbisComment text fields cleared");
		Assert.AreEqual (0, file.Pictures.Count, "Native PICTURE blocks removed");
	}

	/// <summary>
	/// Setting Tag.Pictures to null clears pictures rather than throwing.
	/// </summary>
	[TestMethod]
	public void Tag_SetPictures_NullValueClearsWithoutThrowing ()
	{
		var data = TestBuilders.Flac.CreateWithPicture (PictureType.FrontCover);
		var file = FlacFile.Read (data).File!;
		Assert.AreEqual (1, file.Pictures.Count, "precondition: one picture");

		file.Tag!.Pictures = null!;

		Assert.AreEqual (0, file.Pictures.Count);
	}

	static byte[] BuildFlacWithPictureInBothLocations ()
	{
		var seed = TestBuilders.Flac.CreateWithVorbisComment ("seed", "seed");
		var file = FlacFile.Read (seed).File!;

		var pictureBytes = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x01, 0x02 };
		file.VorbisComment!.Pictures = [new FlacPicture ("image/jpeg", PictureType.FrontCover, "",
			new BinaryData (pictureBytes), 10, 10, 24, 0)];
		file.AddPicture (new FlacPicture ("image/jpeg", PictureType.FrontCover, "",
			new BinaryData (pictureBytes), 10, 10, 24, 0));

		return file.Render (seed).ToArray ();
	}

	static byte[] BuildFlacWithEmbeddedPicture ()
	{
		// Start from a valid FLAC with a VorbisComment, attach an in-comment picture,
		// then round-trip through Render so the result uses METADATA_BLOCK_PICTURE
		// (per VorbisComment spec) rather than a separate PICTURE metadata block.
		var seed = TestBuilders.Flac.CreateWithVorbisComment ("seed", "seed");
		var seedRead = FlacFile.Read (seed);
		Assert.IsTrue (seedRead.IsSuccess);

		var picture = new FlacPicture ("image/jpeg", PictureType.FrontCover, "",
			new BinaryData (new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }), 10, 10, 24, 0);
		seedRead.File!.VorbisComment!.Pictures = [picture];

		return seedRead.File.Render (seed).ToArray ();
	}

	// Pictures alone are FLAC tag data (PICTURE blocks), so such a view is not the empty view of a tagless file.
	[TestMethod]
	public void PicturesWithoutVorbisComment_ReportTheFlacTagType ()
	{
		var file = FlacFile.Read (TestBuilders.Flac.CreateWithPicture ()).File!;
		Assert.IsNull (file.VorbisComment);

		Assert.AreEqual (TagTypes.Xiph | TagTypes.FlacMetadata, file.Tag!.TagType);
	}
}
