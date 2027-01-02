// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Matroska;
using TagLibSharp2.Tests.Core;
using static TagLibSharp2.Tests.TestBuilders.Matroska;

namespace TagLibSharp2.Tests.Matroska;

/// <summary>
/// The Matroska tagging spec names the release date <c>DATE_RELEASED</c> ("Temporal Information"); it defines no
/// <c>DATE</c>, but ffmpeg writes its generic date there (<c>-metadata date=</c>), and ffprobe (DATE), exiftool (Date)
/// and MediaInfo (Recorded date) show it. So Year reads <c>DATE_RELEASED</c>, then <c>DATE</c>, and a new year replaces
/// the value under each name the file holds, in place, so no reader is left showing the old year (#291), the shape of
/// #221 and #245.
/// </summary>
public partial class MatroskaFileTests
{
	static readonly string[] Year2024 = ["2024"];

	// ffmpeg -f lavfi -i anullsrc -t 1 -metadata date=1999 x.mka writes this Tag.
	static byte[] FfmpegDateFile () => AlbumLayout (null, Untargeted (SimpleTag ("DATE", "1999")));

	[TestMethod]
	public void FfmpegDate_IsTheYear ()
	{
		Assert.AreEqual ("1999", MatroskaFile.Read (FfmpegDateFile ()).File!.Tag.Year);
	}

	[TestMethod]
	public void DateReleased_ComesBeforeFfmpegDate ()
	{
		var tag = MatroskaFile.Read (AlbumLayout (null, Untargeted (SimpleTag ("DATE", "1999"), SimpleTag ("DATE_RELEASED", "2000")))).File!.Tag;

		Assert.AreEqual ("2000", tag.Year);
	}

	// The Tag as ffmpeg 9.1 orders it: `ffmpeg -f lavfi -i sine=duration=1 -c:a libopus -metadata artist=Old
	// -metadata date=1999 x.mka` writes an empty Targets, the values in the order given, then ENCODER last (the file's
	// Tags element holds a CRC-32 and a second Tag for the track as well). With the muxer name after the values, a value
	// replaced in place stays before ENCODER and one removed and added again lands after it.
	static byte[] FfmpegOrderedTag (params byte[][] simpleTags) =>
		Master (0x7373, [Master (0x63C0, Array.Empty<byte> ()), .. simpleTags, SimpleTag ("ENCODER", "Lavf63.16.100")]);

	[TestMethod]
	[DataRow ("year")]
	[DataRow ("artist")]
	[DataRow ("performers")]
	[DataRow ("album")]
	public async Task FfmpegOrderedTag_ANewValueTakesTheOldOnesPlace (string edit)
	{
		var original = AlbumLayout (null, FfmpegOrderedTag (SimpleTag ("ARTIST", "Old"), SimpleTag ("DATE", "1999"), SimpleTag ("ALBUM", "Alb")));

		var saved = await EditAndSave (original, "path", tag => {
			switch (edit) {
				case "year": tag.Year = "2024"; break;
				case "artist": tag.Artist = "New"; break;
				case "performers": tag.Performers = ["New"]; break;
				default: tag.Album = "New"; break;
			}
		});

		Assert.AreEqual ("ARTIST,DATE,ALBUM,ENCODER", TagShapes (saved), edit);
		// The whole Tags element: the one Tag, untargeted as it was, with the new value where the old one was.
		CollectionAssert.AreEqual (
			FfmpegOrderedTag (SimpleTag ("ARTIST", edit is "artist" or "performers" ? "New" : "Old"), SimpleTag ("DATE", edit == "year" ? "2024" : "1999"), SimpleTag ("ALBUM", edit == "album" ? "New" : "Alb")),
			TagsBody (saved), edit);
		var (name, old, replaced) = edit switch {
			"year" => ("DATE", "1999", "2024"),
			"album" => ("ALBUM", "Alb", "New"),
			_ => ("ARTIST", "Old", "New"),
		};
		CollectionAssert.AreEqual (new[] { replaced }, FileLevelTexts (saved, name), edit);
		Assert.AreEqual (0, Kit.Bytes.Count (saved, SimpleTag (name, old)), $"{edit}: the old {name} is still in the file");
	}

	// The second Tag of that file, for its one track: a Targets holding the TagTrackUID, the encoder's name and the
	// track's DURATION, whose text ends in a NUL. These are the bytes ffmpeg 9.1 wrote.
	static byte[] FfmpegTrackTag () => Master (0x7373,
		Master (0x63C0, Element (0x63C5, [0x2D, 0x64, 0x00, 0x48, 0x19, 0x3A, 0x39, 0x8C])),
		SimpleTag ("ENCODER", "Lavc63.24.100 libopus"),
		SimpleTag ("DURATION", "00:00:01.008000000\0"));

	/// <summary>
	/// The whole Tags element of <c>ffmpeg -f lavfi -i sine=duration=1 -c:a libopus -metadata artist=Old x.mka</c>
	/// (ffmpeg 9.1): a CRC-32 element, the file's Tag and the track's Tag. ffprobe 9.1 prints ARTIST and the ENCODER
	/// "Lavf63.16.100" as the file's tags, and the other ENCODER and DURATION as the stream's. A new artist changes
	/// the Tags element's data, which the CRC-32 covers (RFC 8794 section 11.3.1), so the saved element holds no
	/// CRC-32 or one computed over its new data; the track's Tag stays byte for byte.
	/// </summary>
	[TestMethod]
	public async Task FfmpegTagsElement_ANewArtist_KeepsTheTracksTag_AndNoCrcOfTheOldData ()
	{
		var tags = WithCrc (0x1254C367, Kit.Nesting.Concat (FfmpegOrderedTag (SimpleTag ("ARTIST", "Old")), FfmpegTrackTag ()));
		// The element is ffmpeg's, byte for byte: it starts as that file's does, and its CRC-32 is the one ffmpeg wrote.
		CollectionAssert.AreEqual (new byte[] { 0x12, 0x54, 0xC3, 0x67, 0x40, 0x95, 0xBF, 0x84, 0x5D, 0xD3, 0xDF, 0x27 }, tags[..12], "the fixture");
		var original = DocumentWithSegment (tags, Master (0x1F43B675, new byte[] { 1 }));

		var read = MatroskaFile.Read (original).File!.Tag;
		Assert.AreEqual ("Old", read.Artist);
		Assert.AreEqual ("Lavf63.16.100", string.Join ("|", read.GetCustomField ("ENCODER")), "the file's ENCODER, not the track's");
		Assert.AreEqual (0, read.GetCustomField ("DURATION").Count, "DURATION is the track's");

		var saved = await EditAndSave (original, "path", tag => tag.Artist = "New");

		var expected = Kit.Nesting.Concat (FfmpegOrderedTag (SimpleTag ("ARTIST", "New")), FfmpegTrackTag ());
		// The same data after a CRC-32 element over it: the Tags element less its ID (four octets) and size (two).
		var withCrc = WithCrc (0x1254C367, expected)[6..];
		var written = TagsBody (saved);
		if (!written.AsSpan ().SequenceEqual (expected) && !written.AsSpan ().SequenceEqual (withCrc))
			Assert.Fail ($"The Tags element holds {Convert.ToHexString (written)} where {Convert.ToHexString (expected)}, alone or after a CRC-32 of it, is expected");
	}

	public static IEnumerable<object[]> DateEditCases ()
	{
		foreach (var entry in MatroskaEntryPoints)
			yield return [entry];
	}

	// A new year replaces ffmpeg's DATE in place: ffprobe, exiftool and MediaInfo show it, and no DATE_RELEASED is added
	// beside it for them to disagree with.
	[TestMethod]
	[DynamicData (nameof (DateEditCases))]
	public async Task FfmpegDate_ANewYearReplacesItInPlace (string entry)
	{
		var saved = await EditAndSave (FfmpegDateFile (), entry, tag => tag.Year = "2024");

		Assert.AreEqual ("2024", MatroskaFile.Read (saved).File!.Tag.Year);
		CollectionAssert.AreEqual (Year2024, FileLevelTexts (saved, "DATE"));
		Assert.IsEmpty (FileLevelTexts (saved, "DATE_RELEASED"));
		Assert.AreEqual (-1, saved.AsSpan ().IndexOf ("1999"u8), "no byte of the old year");
	}

	// With both names, each takes the new year, so neither is left with an old one.
	[TestMethod]
	[DataRow ("MatroskaFile.Read")]
	[DataRow ("path")]
	public async Task DateReleasedAndFfmpegDate_ANewYearReplacesBoth (string entry)
	{
		var original = AlbumLayout (null, Untargeted (SimpleTag ("DATE", "1999"), SimpleTag ("DATE_RELEASED", "2000")));

		var saved = await EditAndSave (original, entry, tag => tag.Year = "2024");

		Assert.AreEqual ("2024", MatroskaFile.Read (saved).File!.Tag.Year);
		CollectionAssert.AreEqual (Year2024, FileLevelTexts (saved, "DATE"));
		CollectionAssert.AreEqual (Year2024, FileLevelTexts (saved, "DATE_RELEASED"));
	}

	// A file with neither gets the spec's DATE_RELEASED, as before; one with DATE_RELEASED alone keeps that name.
	[TestMethod]
	[DataRow (false)]
	[DataRow (true)]
	public async Task NoFfmpegDate_ANewYearIsDateReleased (bool hasReleased)
	{
		var original = hasReleased ? AlbumLayout (null, Untargeted (SimpleTag ("DATE_RELEASED", "2000"))) : AlbumLayout (null, Untargeted ());

		var saved = await EditAndSave (original, "path", tag => tag.Year = "2024");

		CollectionAssert.AreEqual (Year2024, FileLevelTexts (saved, "DATE_RELEASED"));
		Assert.IsEmpty (FileLevelTexts (saved, "DATE"));
	}

	// A clear removes the year under both names, so Year reads null and no reader shows one.
	[TestMethod]
	[DataRow ("null")]
	[DataRow ("empty")]
	[DataRow ("Clear")]
	public async Task FfmpegDate_AClearRemovesBothNames (string how)
	{
		var original = AlbumLayout (null, Untargeted (SimpleTag ("DATE", "1999"), SimpleTag ("DATE_RELEASED", "2000")));

		var saved = await EditAndSave (original, "path", tag => {
			if (how == "Clear")
				tag.Clear ();
			else
				tag.Year = how == "null" ? null : "";
		});

		Assert.IsNull (MatroskaFile.Read (saved).File!.Tag.Year);
		Assert.IsEmpty (FileLevelTexts (saved, "DATE"));
		Assert.IsEmpty (FileLevelTexts (saved, "DATE_RELEASED"));
	}

	// "" clears ffmpeg's DATE alone too: it is the value read, not an empty field (#136 counts "" as the value read only
	// when no name holds text).
	[TestMethod]
	public async Task FfmpegDateAlone_AnEmptyYearClearsIt ()
	{
		var saved = await EditAndSave (FfmpegDateFile (), "path", tag => tag.Year = "");

		Assert.IsNull (MatroskaFile.Read (saved).File!.Tag.Year);
		Assert.IsEmpty (FileLevelTexts (saved, "DATE"));
	}

	// Writing back the year read changes nothing, and a copy writes it through the same setter.
	[TestMethod]
	public async Task FfmpegDate_WriteBackChangesNothing_AndACopyReplacesIt ()
	{
		var original = FfmpegDateFile ();

		CollectionAssert.AreEqual (original, await EditAndSave (original, "path", tag => tag.Year = tag.Year));

		var copied = await EditAndSave (original, "path", tag => new TagLibSharp2.Xiph.VorbisComment { Year = "2024" }.CopyTo (tag));
		CollectionAssert.AreEqual (Year2024, FileLevelTexts (copied, "DATE"));
		Assert.IsEmpty (FileLevelTexts (copied, "DATE_RELEASED"));
	}

	// Truncated and flipped copies of a file holding both names: the span read, the stream read and a year set saved
	// from the bytes never throw.
	[TestMethod]
	public void FfmpegDate_HostileInput_NeverThrows ()
	{
		var original = AlbumLayout (null, Untargeted (SimpleTag ("DATE", "1999"), SimpleTag ("DATE_RELEASED", "2000")), TagElement (30, SimpleTag ("TITLE", "Song")));

		Kit.Hostile.EveryTruncation (original, ReadEditAndSaveYear);
		Kit.Hostile.ByteFlips (original, ReadEditAndSaveYear);
	}

	static void ReadEditAndSaveYear (byte[] bytes)
	{
		MediaFile.Read (new MemoryStream (bytes, writable: false), "x.mka");
		if (MatroskaFile.Read (bytes).File is not { } file)
			return;
		_ = file.Tag.Year;
		file.Tag.Year = "2024";
		var fs = new MockFileSystem ();
		file.SaveToFile ("/x.mka", bytes, fs);
	}

	// ffmpeg's DATE in a broader Tag than the item: the item inherits it, and a new year replaces it there.
	[TestMethod]
	public async Task InheritedFfmpegDate_ANewYearReplacesItWhereItIs ()
	{
		var original = AlbumLayout (null, Untargeted (SimpleTag ("DATE", "1999")), TagElement (30, SimpleTag ("TITLE", "Song")));
		Assert.AreEqual ("1999", MatroskaFile.Read (original).File!.Tag.Year);

		var saved = await EditAndSave (original, "path", tag => tag.Year = "2024");

		CollectionAssert.AreEqual (Year2024, FileLevelTexts (saved, "DATE"));
		Assert.IsEmpty (FileLevelTexts (saved, "DATE_RELEASED"));
	}

	// Year reads DATE_RELEASED before ffmpeg's DATE, the same field under another writer's name (#291). A set of a new
	// year replaces every value of each name that holds one, so no reader is left showing an old year, even when the
	// first DATE already holds the new one.
	[TestMethod]
	public void Year_SetToTheFirstDatesValue_ReplacesTheOtherDates ()
	{
		var original = AlbumLayout (null, Untargeted (SimpleTag ("DATE", "1999"), SimpleTag ("DATE", "1998"), SimpleTag ("DATE_RELEASED", "2000")));
		var file = MatroskaFile.Read (original).File!;

		file.Tag.Year = "1999";

		var saved = file.Render (original).ToArray ();
		Assert.AreEqual ("1999", MatroskaFile.Read (saved).File!.Tag.Year);
		Assert.AreEqual (-1, saved.AsSpan ().IndexOf ("1998"u8), "an old DATE is left");
		Assert.AreEqual (-1, saved.AsSpan ().IndexOf ("2000"u8), "the old DATE_RELEASED is left");
	}

	// A copy makes the target hold exactly the source's year. The target's DATE_RELEASED already holds it, so that
	// name is unchanged, but its DATE, the same field, holds another year that ffprobe would still show (as date).
	[TestMethod]
	public void CopyTo_TheYearTheTargetReads_DropsADifferentDate ()
	{
		var source = MatroskaFile.Read (AlbumLayout (null, Untargeted (SimpleTag ("DATE_RELEASED", "1999")))).File!.Tag;
		var original = AlbumLayout (null, Untargeted (SimpleTag ("DATE_RELEASED", "1999"), SimpleTag ("DATE", "1985")));
		var target = MatroskaFile.Read (original).File!;

		source.CopyTo (target.Tag);

		var saved = target.Render (original).ToArray ();
		Assert.AreEqual ("1999", MatroskaFile.Read (saved).File!.Tag.Year);
		Assert.AreEqual (-1, saved.AsSpan ().IndexOf ("1985"u8), "the stale DATE is left");
	}
}
