// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Id3.Id3v2;

namespace TagLibSharp2.Tests.Id3.Id3v2;

/// <summary>
/// #271: ID3v2.3 tags must not write TSST, TMOO or TDTG, which only ID3v2.4 defines; v2.3 writes TXXX
/// (DISCSUBTITLE, MOOD, DATETAGGED) instead and still reads those v2.4 frames as a fallback.
/// The sort frames are different: v2.3 keeps TSOA, TSOP and TSOT, the frames iTunes, Mp3tag and Picard write in
/// v2.3 and the ones readers show. ffprobe 9.1, MediaInfo 26.10 and exiftool 13.55 show TSOA/TSOP/TSOT in a v2.3
/// tag as album/artist/title sort and show nothing for XSOA/XSOP/XSOT (exiftool: "Don't know how to handle XSOA
/// frame"). XSOA/XSOP/XSOT are read only as a fallback.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Id3")]
[TestCategory ("Id3v2")]
public sealed class Id3v2V23FrameCompatibilityTests
{
	static readonly string[] V24OnlyWrittenIds = ["TSST", "TMOO", "TDTG"];
	static readonly string[] SortIds = ["TSOA", "TSOP", "TSOT"];
	static readonly string[] FallbackSortIds = ["XSOA", "XSOP", "XSOT"];
	static readonly string[] TwoSortValues = ["Alpha", "Beta"];
	static readonly string[] ExpectedMigratedV24Ids = ["TIT2", "TSOA", "TSOP", "TSOT", "TMOO", "TALB"];
	static readonly string[] BeatlesSort = ["Beatles, The"];
	static readonly string[] BachOnly = ["Bach"];
	static readonly string[] ExpectedStackedUserTextDescriptions = ["DISCSUBTITLE", "MOOD", "DATETAGGED"];

	[TestMethod]
	[DataRow (Id3v2Version.V22)]
	[DataRow (Id3v2Version.V23)]
	public void PreV24Tag_WritesV23CompatibleFrames_AndRoundTrips (Id3v2Version version)
	{
		var tag = new Id3v2Tag (version) {
			DiscSubtitle = "Bonus Disc",
			Mood = "Energetic",
			DateTagged = "2026-01-02",
			AlbumSort = "Album, The",
			ArtistSort = "Artist, The",
			TitleSort = "Title, The",
		};

		var written = tag.Render ().ToArray ();
		var ids = Id3v2WrittenEncodingTests.WrittenFrames (written).Select (f => f.Id).ToList ();

		foreach (var v24Only in V24OnlyWrittenIds)
			CollectionAssert.DoesNotContain (ids, v24Only, $"v2.{(int)version} tag must not write {v24Only}");

		foreach (var sort in SortIds)
			CollectionAssert.Contains (ids, sort);
		foreach (var fallback in FallbackSortIds)
			CollectionAssert.DoesNotContain (ids, fallback);
		CollectionAssert.Contains (ids, "TXXX");

		var reread = Id3v2Tag.Read (written).Tag!;
		Assert.AreEqual ("Bonus Disc", reread.DiscSubtitle);
		Assert.AreEqual ("Energetic", reread.Mood);
		Assert.AreEqual ("2026-01-02", reread.DateTagged);
		Assert.AreEqual ("Album, The", reread.AlbumSort);
		Assert.AreEqual ("Artist, The", reread.ArtistSort);
		Assert.AreEqual ("Title, The", reread.TitleSort);
		Assert.AreEqual ("Bonus Disc", reread.GetUserText ("DISCSUBTITLE"));
		Assert.AreEqual ("Energetic", reread.GetUserText ("MOOD"));
		Assert.AreEqual ("2026-01-02", reread.GetUserText ("DATETAGGED"));
	}

	[TestMethod]
	public void V24Tag_ContinuesWritingV24Frames ()
	{
		var tag = new Id3v2Tag (Id3v2Version.V24) {
			DiscSubtitle = "Bonus Disc",
			Mood = "Energetic",
			DateTagged = "2026-01-02",
			AlbumSort = "Album, The",
			ArtistSort = "Artist, The",
			TitleSort = "Title, The",
		};

		var written = tag.Render ().ToArray ();
		var ids = Id3v2WrittenEncodingTests.WrittenFrames (written).Select (f => f.Id).ToList ();

		foreach (var expected in V24OnlyWrittenIds.Concat (SortIds))
			CollectionAssert.Contains (ids, expected);

		CollectionAssert.DoesNotContain (ids, "XSOA");
		CollectionAssert.DoesNotContain (ids, "XSOP");
		CollectionAssert.DoesNotContain (ids, "XSOT");
	}

	[TestMethod]
	public void V23Tag_PerformersSort_WritesTsopAndRoundTripsMultipleValues ()
	{
		var tag = new Id3v2Tag (Id3v2Version.V23) { PerformersSort = TwoSortValues };

		var written = tag.Render ().ToArray ();
		var ids = Id3v2WrittenEncodingTests.WrittenFrames (written).Select (f => f.Id).ToList ();

		CollectionAssert.Contains (ids, "TSOP");
		CollectionAssert.DoesNotContain (ids, "XSOP");

		var reread = Id3v2Tag.Read (written).Tag!;
		CollectionAssert.AreEqual (TwoSortValues, reread.PerformersSort);
	}

	[TestMethod]
	public void V23Tag_ReadsLegacyV24FramesAsFallback_AndReplacesThemOnEdit ()
	{
		var frames = new[] {
			TestBuilders.Id3v2.CreateTextFrame ("TSST", "Old Disc", 3),
			TestBuilders.Id3v2.CreateTextFrame ("TMOO", "Old Mood", 3),
			TestBuilders.Id3v2.CreateTextFrame ("TDTG", "2020-01-01", 3),
			TestBuilders.Id3v2.CreateTextFrame ("TSOA", "Old Album", 3),
			TestBuilders.Id3v2.CreateTextFrame ("TSOP", "Old Artist", 3),
			TestBuilders.Id3v2.CreateTextFrame ("TSOT", "Old Title", 3),
		};
		var total = frames.Sum (f => f.Length);
		byte[] raw = [.. TestBuilders.Id3v2.CreateHeader (3, (uint)total), .. frames.SelectMany (f => f)];

		var tag = Id3v2Tag.Read (raw).Tag!;
		Assert.AreEqual ("Old Disc", tag.DiscSubtitle);
		Assert.AreEqual ("Old Mood", tag.Mood);
		Assert.AreEqual ("2020-01-01", tag.DateTagged);
		Assert.AreEqual ("Old Album", tag.AlbumSort);
		Assert.AreEqual ("Old Artist", tag.ArtistSort);
		Assert.AreEqual ("Old Title", tag.TitleSort);

		tag.DiscSubtitle = "New Disc";
		tag.Mood = "New Mood";
		tag.DateTagged = "2026-05-06";
		tag.AlbumSort = "New Album";
		tag.ArtistSort = "New Artist";
		tag.TitleSort = "New Title";

		var written = tag.Render ().ToArray ();
		var ids = Id3v2WrittenEncodingTests.WrittenFrames (written).Select (f => f.Id).ToList ();
		foreach (var v24Only in V24OnlyWrittenIds)
			CollectionAssert.DoesNotContain (ids, v24Only);

		var reread = Id3v2Tag.Read (written).Tag!;
		Assert.AreEqual ("New Disc", reread.DiscSubtitle);
		Assert.AreEqual ("New Mood", reread.Mood);
		Assert.AreEqual ("2026-05-06", reread.DateTagged);
		Assert.AreEqual ("New Album", reread.AlbumSort);
		Assert.AreEqual ("New Artist", reread.ArtistSort);
		Assert.AreEqual ("New Title", reread.TitleSort);
	}

	[TestMethod]
	public void V23Tag_ClearingLegacyV24Frames_RemovesAllOfThem ()
	{
		var frames = new[] {
			TestBuilders.Id3v2.CreateTextFrame ("TSST", "Disc", 3),
			TestBuilders.Id3v2.CreateTextFrame ("TMOO", "Mood", 3),
			TestBuilders.Id3v2.CreateTextFrame ("TDTG", "2020-01-01", 3),
			TestBuilders.Id3v2.CreateTextFrame ("TSOA", "Album", 3),
			TestBuilders.Id3v2.CreateTextFrame ("TSOP", "Artist", 3),
			TestBuilders.Id3v2.CreateTextFrame ("TSOT", "Title", 3),
		};
		var total = frames.Sum (f => f.Length);
		byte[] raw = [.. TestBuilders.Id3v2.CreateHeader (3, (uint)total), .. frames.SelectMany (f => f)];

		var tag = Id3v2Tag.Read (raw).Tag!;
		tag.DiscSubtitle = null;
		tag.Mood = null;
		tag.DateTagged = null;
		tag.AlbumSort = null;
		tag.PerformersSort = null;
		tag.TitleSort = null;

		Assert.IsTrue (tag.IsEmpty);
		Assert.AreEqual (0, Id3v2WrittenEncodingTests.WrittenFrames (tag.Render ().ToArray ()).Count);
	}

	[TestMethod]
	public void V24Tag_ReadsV23FallbackFrames_AndMigratesInPlaceOnEdit ()
	{
		byte[] moodContent = [0x03, .. "MOOD"u8, 0x00, .. "Old Mood"u8];
		var frames = new[] {
			TestBuilders.Id3v2.CreateTextFrame ("TIT2", "Song", 4),
			TestBuilders.Id3v2.CreateTextFrame ("XSOA", "Old Album", 4),
			TestBuilders.Id3v2.CreateTextFrame ("XSOP", "Old Artist", 4),
			TestBuilders.Id3v2.CreateTextFrame ("XSOT", "Old Title", 4),
			TestBuilders.Id3v2.CreateFrame ("TXXX", moodContent, 4),
			TestBuilders.Id3v2.CreateTextFrame ("TALB", "Record", 4),
		};
		var total = frames.Sum (f => f.Length);
		byte[] raw = [.. TestBuilders.Id3v2.CreateHeader (4, (uint)total), .. frames.SelectMany (f => f)];

		var tag = Id3v2Tag.Read (raw).Tag!;
		Assert.AreEqual ("Old Album", tag.AlbumSort);
		Assert.AreEqual ("Old Artist", tag.ArtistSort);
		Assert.AreEqual ("Old Title", tag.TitleSort);
		Assert.AreEqual ("Old Mood", tag.Mood);

		tag.AlbumSort = "New Album";
		tag.PerformersSort = ["New Artist"];
		tag.TitleSort = "New Title";
		tag.Mood = "New Mood";

		var ids = Id3v2WrittenEncodingTests.WrittenFrames (tag.Render ().ToArray ()).Select (f => f.Id).ToArray ();
		CollectionAssert.AreEqual (ExpectedMigratedV24Ids, ids);
	}

	// Writing back the value read changes nothing (Tag.IsWriteBack, #136): a v2.3 file whose artist sort is in XSOP,
	// the fallback, keeps that frame when an editor writes PerformersSort back, as it does for ArtistSort.
	[TestMethod]
	[DataRow ("PerformersSort")]
	[DataRow ("ArtistSort")]
	public void SortWrittenBack_KeepsTheFallbackFrame (string member)
	{
		var raw = TestBuilders.Id3v2.CreateTagWithFrames (3, ("XSOP", "Beatles, The"));
		var tag = Id3v2Tag.Read (raw).Tag!;
		var property = typeof (Id3v2Tag).GetProperty (member)!;

		property.SetValue (tag, property.GetValue (tag));

		var ids = Id3v2WrittenEncodingTests.WrittenFrames (tag.Render ().ToArray ()).Select (f => f.Id).ToArray ();
		CollectionAssert.AreEqual (XsopOnly, ids);
	}

	static readonly string[] XsopOnly = ["XSOP"];

	// TSOP is the sort frame in every version, XSOP the v2.3 fallback (#271): an empty TSOP falls back to XSOP.
	[TestMethod]
	public void EmptyPrimarySortFrame_FallsBackToNonEmptyAlternateFrame ()
	{
		var frames = new[] {
			TestBuilders.Id3v2.CreateTextFrame ("TSOP", "", 3),
			TestBuilders.Id3v2.CreateTextFrame ("XSOP", "Beatles, The", 3),
		};
		var total = frames.Sum (f => f.Length);
		byte[] raw = [.. TestBuilders.Id3v2.CreateHeader (3, (uint)total), .. frames.SelectMany (f => f)];

		var tag = Id3v2Tag.Read (raw).Tag!;
		Assert.AreEqual ("Beatles, The", tag.ArtistSort);
		CollectionAssert.AreEqual (BeatlesSort, tag.PerformersSort);
	}

	[TestMethod]
	public void V23PerformersAndComposers_IgnoreEmptyEntriesWithoutStraySlash ()
	{
		var tag = new Id3v2Tag (Id3v2Version.V23) {
			Performers = ["", ""],
			Composers = ["Bach", ""],
		};

		Assert.IsNull (tag.Artist);
		Assert.AreEqual (0, tag.Performers.Length);
		Assert.AreEqual ("Bach", tag.Composer);
		CollectionAssert.AreEqual (BachOnly, tag.Composers);
	}

	static readonly string[] AllEmpty = ["", ""];
	static readonly string[] BandAcDc = ["band=AC/DC"];
	static readonly string[] OneEmpty = ["Alice", "", "Bob"];

	// Every list a v2.3 tag joins with "/" (ID3v2.3.0 §4.2: TPE1, TCOM, and TPE2 as decided in #286) drops empty
	// entries: an empty name is no value, and "Alice//Bob" would show a stray slash in every reader.
	[TestMethod]
	[DataRow ("Performers", "TPE1")]
	[DataRow ("AlbumArtists", "TPE2")]
	[DataRow ("Composers", "TCOM")]
	public void V23SlashLists_DropEmptyEntries (string member, string frameId)
	{
		var empty = new Id3v2Tag (Id3v2Version.V23);
		var mixed = new Id3v2Tag (Id3v2Version.V23);
		var property = typeof (Id3v2Tag).GetProperty (member)!;
		property.SetValue (empty, AllEmpty);
		property.SetValue (mixed, OneEmpty);

		Assert.IsNull (empty.GetTextFrame (frameId), "all-empty list writes no frame");
		Assert.AreEqual ("Alice/Bob", mixed.GetTextFrame (frameId));
	}

	// The names a v2.3 Performers set joined ("AC" and "DC" into "AC/DC") pair with roles only while TPE1 holds that
	// join. After Clear, an Artist of "AC/DC" is one name, so the role pairs with all of it: the IPLS frame (ID3v2.3.0
	// §4.4) written holds the one pair "band", "AC/DC".
	[TestMethod]
	public void V23PerformerRoles_AfterClear_PairWithTheNewArtist ()
	{
		var tag = new Id3v2Tag (Id3v2Version.V23) { Performers = ["AC", "DC"] };
		tag.Clear ();
		tag.Artist = "AC/DC";
		tag.PerformersRole = ["band"];

		var reread = Id3v2Tag.Read (tag.Render ().ToArray ()).Tag!;
		var pairs = reread.GetInvolvedPeopleFrame ("IPLS")!.Pairs.Select (p => p.Role + "=" + p.Person).ToArray ();
		CollectionAssert.AreEqual (BandAcDc, pairs);
	}

	[TestMethod]
	public void StackedV23OuterAndV24Inner_ConvertsAndDeduplicatesVersionedFrames ()
	{
		var outer = new Id3v2Tag (Id3v2Version.V23) {
			Title = "Outer Title",
			Mood = "Outer Mood",
		};
		var inner = new Id3v2Tag (Id3v2Version.V24) {
			AlbumSort = "Inner Album Sort",
			ArtistSort = "Inner Artist Sort",
			TitleSort = "Inner Title Sort",
			DiscSubtitle = "Inner Disc",
			Mood = "Inner Mood",
			DateTagged = "2026-04-01",
		};

		byte[] stacked = [.. outer.Render ().ToArray (), .. inner.Render ().ToArray ()];
		var read = Id3v2Tag.ReadStack (stacked, new InflateBudget (), out var tagCount);
		Assert.IsTrue (read.IsSuccess, read.Error);
		Assert.AreEqual (2, tagCount);

		var merged = read.Tag!;
		Assert.AreEqual ("Outer Mood", merged.Mood);
		Assert.AreEqual ("Inner Album Sort", merged.AlbumSort);
		Assert.AreEqual ("Inner Artist Sort", merged.ArtistSort);
		Assert.AreEqual ("Inner Title Sort", merged.TitleSort);
		Assert.AreEqual ("Inner Disc", merged.DiscSubtitle);
		Assert.AreEqual ("2026-04-01", merged.DateTagged);

		var ids = Id3v2WrittenEncodingTests.WrittenFrames (merged.Render ().ToArray ()).Select (f => f.Id).ToArray ();
		foreach (var forbidden in V24OnlyWrittenIds.Concat (FallbackSortIds))
			CollectionAssert.DoesNotContain (ids, forbidden);
		foreach (var sort in SortIds)
			CollectionAssert.Contains (ids, sort);
		Assert.AreEqual (1, merged.UserTextFrames.Count (f => string.Equals (f.Description, "MOOD", StringComparison.OrdinalIgnoreCase)));
	}

	[TestMethod]
	public void StackedV24OuterAndV23Inner_ConvertsAndDeduplicatesVersionedFrames ()
	{
		var outer = new Id3v2Tag (Id3v2Version.V24) {
			Title = "Outer Title",
			Mood = "Outer Mood",
		};
		var inner = new Id3v2Tag (Id3v2Version.V23) {
			AlbumSort = "Inner Album Sort",
			ArtistSort = "Inner Artist Sort",
			TitleSort = "Inner Title Sort",
			DiscSubtitle = "Inner Disc",
			Mood = "Inner Mood",
			DateTagged = "2026-04-01",
		};

		byte[] stacked = [.. outer.Render ().ToArray (), .. inner.Render ().ToArray ()];
		var read = Id3v2Tag.ReadStack (stacked, new InflateBudget (), out var tagCount);
		Assert.IsTrue (read.IsSuccess, read.Error);
		Assert.AreEqual (2, tagCount);

		var merged = read.Tag!;
		Assert.AreEqual ("Outer Mood", merged.Mood);
		Assert.AreEqual ("Inner Album Sort", merged.AlbumSort);
		Assert.AreEqual ("Inner Disc", merged.DiscSubtitle);
		Assert.AreEqual ("2026-04-01", merged.DateTagged);

		var ids = Id3v2WrittenEncodingTests.WrittenFrames (merged.Render ().ToArray ()).Select (f => f.Id).ToArray ();
		foreach (var v23Only in new[] { "XSOA", "XSOP", "XSOT" })
			CollectionAssert.DoesNotContain (ids, v23Only);
		CollectionAssert.Contains (ids, "TSOA");
		CollectionAssert.Contains (ids, "TSOP");
		CollectionAssert.Contains (ids, "TSOT");
		CollectionAssert.Contains (ids, "TSST");
		CollectionAssert.Contains (ids, "TMOO");
		CollectionAssert.Contains (ids, "TDTG");
		Assert.IsEmpty (merged.UserTextFrames);
	}

	[TestMethod]
	public void StackedInnerDuplicateVersionedFrames_FirstOccurrenceWinsAndPreservesOrder ()
	{
		var outer = new Id3v2Tag (Id3v2Version.V23) { Title = "Outer" };
		var innerFrames = new[] {
			TestBuilders.Id3v2.CreateTextFrame ("TSOA", "First Album Sort", 4),
			TestBuilders.Id3v2.CreateTextFrame ("TSOA", "Second Album Sort", 4),
			TestBuilders.Id3v2.CreateTextFrame ("TSST", "First Disc", 4),
			TestBuilders.Id3v2.CreateTextFrame ("TMOO", "First Mood", 4),
			TestBuilders.Id3v2.CreateTextFrame ("TMOO", "Second Mood", 4),
			TestBuilders.Id3v2.CreateTextFrame ("TDTG", "2026-01-01", 4),
		};
		byte[] innerRaw = [.. TestBuilders.Id3v2.CreateHeader (4, (uint)innerFrames.Sum (f => f.Length)), .. innerFrames.SelectMany (f => f)];
		byte[] stacked = [.. outer.Render ().ToArray (), .. innerRaw];

		var read = Id3v2Tag.ReadStack (stacked, new InflateBudget (), out var tagCount);
		Assert.IsTrue (read.IsSuccess, read.Error);
		Assert.AreEqual (2, tagCount);

		var merged = read.Tag!;
		Assert.AreEqual ("First Album Sort", merged.AlbumSort);
		Assert.AreEqual ("First Disc", merged.DiscSubtitle);
		Assert.AreEqual ("First Mood", merged.Mood);
		Assert.AreEqual ("2026-01-01", merged.DateTagged);
		CollectionAssert.AreEqual (ExpectedStackedUserTextDescriptions, merged.UserTextFrames.Select (f => f.Description).ToArray ());
	}

	[TestMethod]
	public void StackedMixedInnerTag_NativePrimaryWinsOverStaleOrEmptyFallback ()
	{
		// Outer v2.3 + inner v2.4 holding native TMOO="Energetic" + stale TXXX:MOOD="Stale",
		// native TSOA="Beatles, The" + empty XSOA="", and empty TSOT="" + non-empty XSOT="Fallback Title".
		var outerV23 = new Id3v2Tag (Id3v2Version.V23) { Title = "Outer" };
		byte[] staleMood = [0x03, .. "MOOD"u8, 0x00, .. "Stale"u8];
		var innerV24Frames = new[] {
			TestBuilders.Id3v2.CreateFrame ("TXXX", staleMood, 4),
			TestBuilders.Id3v2.CreateTextFrame ("TMOO", "Energetic", 4),
			TestBuilders.Id3v2.CreateTextFrame ("XSOA", "", 4),
			TestBuilders.Id3v2.CreateTextFrame ("TSOA", "Beatles, The", 4),
			TestBuilders.Id3v2.CreateTextFrame ("TSOT", "", 4),
			TestBuilders.Id3v2.CreateTextFrame ("XSOT", "Fallback Title", 4),
		};
		byte[] innerV24Raw = [.. TestBuilders.Id3v2.CreateHeader (4, (uint)innerV24Frames.Sum (f => f.Length)), .. innerV24Frames.SelectMany (f => f)];
		var mergedV23 = Id3v2Tag.ReadStack ([.. outerV23.Render ().ToArray (), .. innerV24Raw], new InflateBudget (), out _).Tag!;

		Assert.AreEqual ("Energetic", mergedV23.Mood);
		Assert.AreEqual ("Beatles, The", mergedV23.AlbumSort);
		Assert.AreEqual ("Fallback Title", mergedV23.TitleSort);
		Assert.AreEqual (1, mergedV23.UserTextFrames.Count (f => string.Equals (f.Description, "MOOD", StringComparison.OrdinalIgnoreCase)));

		// Outer v2.4 + inner v2.3 holding TSOP="Native Sort" (what readers show in v2.3) + XSOP="Other Sort",
		// native TXXX:MOOD="Calm" + empty TMOO="", and empty XSOA="" + non-empty TSOA="Fallback Album".
		var outerV24 = new Id3v2Tag (Id3v2Version.V24) { Title = "Outer" };
		byte[] nativeMood = [0x00, .. "MOOD"u8, 0x00, .. "Calm"u8];
		var innerV23Frames = new[] {
			TestBuilders.Id3v2.CreateTextFrame ("TSOP", "Native Sort", 3),
			TestBuilders.Id3v2.CreateTextFrame ("XSOP", "Other Sort", 3),
			TestBuilders.Id3v2.CreateTextFrame ("TMOO", "", 3),
			TestBuilders.Id3v2.CreateFrame ("TXXX", nativeMood, 3),
			TestBuilders.Id3v2.CreateTextFrame ("XSOA", "", 3),
			TestBuilders.Id3v2.CreateTextFrame ("TSOA", "Fallback Album", 3),
		};
		byte[] innerV23Raw = [.. TestBuilders.Id3v2.CreateHeader (3, (uint)innerV23Frames.Sum (f => f.Length)), .. innerV23Frames.SelectMany (f => f)];
		var mergedV24 = Id3v2Tag.ReadStack ([.. outerV24.Render ().ToArray (), .. innerV23Raw], new InflateBudget (), out _).Tag!;

		Assert.AreEqual ("Native Sort", mergedV24.ArtistSort);
		Assert.AreEqual ("Calm", mergedV24.Mood);
		Assert.AreEqual ("Fallback Album", mergedV24.AlbumSort);
		Assert.IsEmpty (mergedV24.UserTextFrames);
	}
}
