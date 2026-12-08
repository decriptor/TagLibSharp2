// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Mpeg;
using TagLibSharp2.Tests.Aac;
using TagLibSharp2.Tests.Kit;

namespace TagLibSharp2.Tests.Id3.Id3v2;

/// <summary>
/// ID3v2.4.0 frames §4.2.1 defines TSOA, TSOP and TSOT. iTunes and Mp3tag write those IDs in a v2.3 tag.
/// Measured on a v2.3 tag built with those frames (and the same file with XSOA/XSOP/XSOT instead), prepended
/// to a 0.2 s lame MP3:
/// <c>ffprobe -v error -show_entries format_tags</c> (ffprobe 9.1) reports album-sort, artist-sort and title-sort
/// for TSOA/TSOP/TSOT and only the title for XSOA/XSOP/XSOT.
/// MediaInfo v26.10 reports "Album/Sorted by", "Performer/Sorted by" and "Track name/Sorted by" for the TSO*
/// file and no sort lines for the XSO* file.
/// exiftool 13.55 lists AlbumSortOrder, PerformerSortOrder and TitleSortOrder for TSO* (with a minor "not valid
/// for this ID3 version" warning) and warns "Don't know how to handle XSOA frame" (and XSOP, XSOT) without a value.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Id3")]
[TestCategory ("Id3v2")]
public sealed class Id3v2V23SortOrderTests
{
	static readonly string[] SortIds = ["TSOA", "TSOP", "TSOT"];
	static readonly string[] ExperimentalIds = ["XSOA", "XSOP", "XSOT"];

	[TestMethod]
	public void SortProperties_Render_WritesTsoaTsopTsot ()
	{
		var tag = new Id3v2Tag (Id3v2Version.V23) {
			AlbumSort = "AlbumSort",
			ArtistSort = "ArtistSort",
			TitleSort = "TitleSort",
		};

		var frames = Id3v2WrittenEncodingTests.WrittenFrames (tag.Render ().ToArray ());
		var ids = frames.Select (frame => frame.Id).ToList ();

		foreach (var id in SortIds)
			CollectionAssert.Contains (ids, id);
		foreach (var id in ExperimentalIds)
			CollectionAssert.DoesNotContain (ids, id);
		Assert.AreEqual ("AlbumSort", Text (frames, "TSOA"));
		Assert.AreEqual ("ArtistSort", Text (frames, "TSOP"));
		Assert.AreEqual ("TitleSort", Text (frames, "TSOT"));
	}

	[TestMethod]
	public void ArtistSort_OnATagThatAlreadyHasTsop_ReplacesTsop ()
	{
		var tsop = TestBuilders.Id3v2.CreateTextFrame ("TSOP", "Old", 3);
		byte[] raw = [.. TestBuilders.Id3v2.CreateHeader (3, (uint)tsop.Length), .. tsop];
		var tag = Id3v2Tag.Read (raw).Tag!;

		tag.ArtistSort = "New";

		var frames = Id3v2WrittenEncodingTests.WrittenFrames (tag.Render ().ToArray ());
		var ids = frames.Select (frame => frame.Id).ToList ();
		CollectionAssert.Contains (ids, "TSOP");
		CollectionAssert.DoesNotContain (ids, "XSOP");
		Assert.AreEqual ("New", Text (frames, "TSOP"));
	}

	// The leading tag is v2.3, so the merged tag is v2.3 and keeps the inner tag's TSOA (id3v2.4.0 frames §4.2.1).
	[TestMethod]
	public void Stack_V24TsoaUnderAV23Tag_MergedTagKeepsTsoa ()
	{
		var outer = new Id3v2Tag (Id3v2Version.V23) { Title = "Outer" }.Render ().ToArray ();
		var tsoa = TestBuilders.Id3v2.CreateTextFrame ("TSOA", "Inner", 4);
		var inner = Nesting.Concat (TestBuilders.Id3v2.CreateHeader (4, (uint)tsoa.Length), tsoa);
		byte[] original = [.. outer, .. inner, .. AacTestBuilder.Mp3Frames (4)];
		using var file = Mp3File.Read (original).File!;
		file.Album = "x";

		var frames = Id3v2WrittenEncodingTests.WrittenFrames (file.Render (original).ToArray ());
		var ids = frames.Select (frame => frame.Id).ToList ();

		CollectionAssert.Contains (ids, "TSOA");
		CollectionAssert.DoesNotContain (ids, "XSOA");
		Assert.AreEqual ("Inner", Text (frames, "TSOA"));
	}

	// An inner tag's XSOP, read as the artist sort, is written into the merged v2.3 tag as TSOP: the frame ffprobe 9.1,
	// MediaInfo 26.10 and exiftool 13.55 show in a v2.3 tag, where they show nothing for XSOP.
	[TestMethod]
	public void Stack_InnerXsopUnderAV23Tag_MergedTagWritesTsop ()
	{
		var outer = new Id3v2Tag (Id3v2Version.V23) { Title = "Outer" }.Render ().ToArray ();
		var xsop = TestBuilders.Id3v2.CreateTextFrame ("XSOP", "Inner", 4);
		var inner = Nesting.Concat (TestBuilders.Id3v2.CreateHeader (4, (uint)xsop.Length), xsop);
		byte[] original = [.. outer, .. inner, .. AacTestBuilder.Mp3Frames (4)];
		using var file = Mp3File.Read (original).File!;
		file.Album = "x";

		var frames = Id3v2WrittenEncodingTests.WrittenFrames (file.Render (original).ToArray ());

		CollectionAssert.DoesNotContain (frames.Select (frame => frame.Id).ToList (), "XSOP");
		Assert.AreEqual ("Inner", Text (frames, "TSOP"));
	}

	// Encoding byte 0, then the ISO-8859-1 text (ID3v2.3.0 §4.2).
	static string Text (List<(string Id, byte[] Body)> frames, string id)
	{
		var body = frames.Single (frame => frame.Id == id).Body;
		Assert.AreEqual (0, body[0], id);
		return System.Text.Encoding.Latin1.GetString (body.AsSpan (1));
	}
}
