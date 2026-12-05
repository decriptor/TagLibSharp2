// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Id3.Id3v2.Frames;

namespace TagLibSharp2.Tests.Id3;

/// <summary>
/// How a stack merge (#195) combines its tags. It treats two frames as one field exactly when the tag's API does. The API matches the TXXX, WXXX
/// and GEOB descriptions, the UFID owner and the POPM e-mail without case, so a stack whose tags spell one of them in
/// different case merges to one frame, the outer tag's. Two frames left in the merged tag are read differently by every
/// reader (measured on an ID3v2.3 tag holding TXXX:replaygain_track_gain=-1 dB then TXXX:REPLAYGAIN_TRACK_GAIN=-9 dB:
/// ffprobe 9.1 shows -1 dB, MediaInfo 26.10 shows -9 dB, exiftool 13.55 shows both), so one frame is what keeps every
/// reader agreeing with the stack as ffprobe reads it, the outer tag first.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Id3")]
public sealed class Id3StackMergeTests
{
	[TestMethod]
	public void Merge_TxxxDescriptionsDifferingInCase_KeepsOnlyTheOuterFrame ()
	{
		var outer = new Id3v2Tag (Id3v2Version.V23);
		outer.SetUserText ("replaygain_track_gain", "-1 dB");
		var inner = new Id3v2Tag (Id3v2Version.V23);
		inner.SetUserText ("REPLAYGAIN_TRACK_GAIN", "-9 dB");

		var merged = Merge (outer, inner);

		Assert.AreEqual ("-1 dB", Assert.ContainsSingle (merged.UserTextFrames).Value);
	}

	[TestMethod]
	public void Merge_WxxxDescriptionsDifferingInCase_KeepsOnlyTheOuterFrame ()
	{
		var outer = new Id3v2Tag (Id3v2Version.V23);
		outer.SetUserUrl ("shop", "https://outer.example");
		var inner = new Id3v2Tag (Id3v2Version.V23);
		inner.SetUserUrl ("SHOP", "https://inner.example");

		var merged = Merge (outer, inner);

		Assert.AreEqual ("https://outer.example", Assert.ContainsSingle (merged.UserUrlFrames).Url);
	}

	[TestMethod]
	public void Merge_GeobDescriptionsDifferingInCase_KeepsOnlyTheOuterFrame ()
	{
		var outer = new Id3v2Tag (Id3v2Version.V23);
		outer.AddGeneralObject (new GeneralObjectFrame ("text/plain", "a.txt", "notes", new BinaryData ([1])));
		var inner = new Id3v2Tag (Id3v2Version.V23);
		inner.AddGeneralObject (new GeneralObjectFrame ("text/plain", "b.txt", "NOTES", new BinaryData ([2])));

		var merged = Merge (outer, inner);

		Assert.AreEqual ("a.txt", Assert.ContainsSingle (merged.GeneralObjectFrames).FileName);
	}

	[TestMethod]
	public void Merge_UfidOwnersDifferingInCase_KeepsOnlyTheOuterFrame ()
	{
		var outer = new Id3v2Tag (Id3v2Version.V23);
		outer.AddUniqueFileId (new UniqueFileIdFrame ("http://musicbrainz.org", "outer-id"));
		var inner = new Id3v2Tag (Id3v2Version.V23);
		inner.AddUniqueFileId (new UniqueFileIdFrame ("HTTP://MUSICBRAINZ.ORG", "inner-id"));

		var merged = Merge (outer, inner);

		Assert.AreEqual ("outer-id", Assert.ContainsSingle (merged.UniqueFileIdFrames).IdentifierString);
	}

	[TestMethod]
	public void Merge_PopmEmailsDifferingInCase_KeepsOnlyTheOuterFrame ()
	{
		var outer = new Id3v2Tag (Id3v2Version.V23);
		outer.SetPopularimeter ("me@example.com", 196);
		var inner = new Id3v2Tag (Id3v2Version.V23);
		inner.SetPopularimeter ("ME@EXAMPLE.COM", 64);

		var merged = Merge (outer, inner);

		Assert.AreEqual ((byte)196, Assert.ContainsSingle (merged.PopularimeterFrames).Rating);
	}

	// ID3v2.4 §3.2 flag b marks a tag as an update of an earlier one; ffprobe 9.1, exiftool 13.55 and MediaInfo 26.10
	// all show "Outer" for this stack, so the update flag doesn't let the inner tag win.
	[TestMethod]
	public void Merge_InnerV24TagFlaggedAsAnUpdate_StillReadsTheOuterValue ()
	{
		byte[] outer = [.. "ID3"u8, 4, 0, 0, 0, 0, 0, 16, .. "TIT2"u8, 0, 0, 0, 6, 0, 0, 3, .. "Outer"u8];
		// Extended header: size 6 (syncsafe), one flag byte, flags 0x40 (b: tag is an update).
		byte[] inner = [.. "ID3"u8, 4, 0, 0x40, 0, 0, 0, 22, 0, 0, 0, 6, 1, 0x40, .. "TIT2"u8, 0, 0, 0, 6, 0, 0, 3, .. "Inner"u8];

		var result = Id3v2Tag.ReadStack ([.. outer, .. inner], new InflateBudget (), out var tags);

		Assert.AreEqual (2, tags);
		Assert.AreEqual ("Outer", result.Tag!.Title);
	}

	// ID3v2.3 does not define TDRL, TDEN or TPRO, but ffprobe 9.1 shows them in a v2.3 tag (date, creation_time, TPRO)
	// and MediaInfo 26.10 does too (Released date, Encoded date, Producer_Copyright); only exiftool 13.55 hides them. So a
	// merge into a v2.3 tag keeps them, where dropping them would hide them from two readers of three.
	[TestMethod]
	public void Merge_V24OnlyTextFramesIntoAV23Tag_AreKept ()
	{
		var outer = new Id3v2Tag (Id3v2Version.V23) { Title = "Outer" };
		var inner = new Id3v2Tag (Id3v2Version.V24);
		inner.SetTextFrameValues ("TDRL", ["2001-02-03"]);
		inner.SetTextFrameValues ("TDEN", ["2002"]);
		inner.SetTextFrameValues ("TPRO", ["2003 P"]);

		var merged = Merge (outer, inner);

		Assert.AreEqual ("2001-02-03", merged.GetTextFrame ("TDRL"));
		Assert.AreEqual ("2002", merged.GetTextFrame ("TDEN"));
		Assert.AreEqual ("2003 P", merged.GetTextFrame ("TPRO"));
	}

	// A tag holding both forms of its date reads the form of its own version: a v2.3 tag's TYER, a v2.4 tag's TDRC.
	// Merged into the other version, the date converted from that form replaces the other form's frame, so the merged
	// tag holds one date frame and the year the inner tag showed.
	[TestMethod]
	[DataRow (3, "TYER", "2020", "TDRC", "2021", "2020")]
	[DataRow (4, "TDRC", "2024-05-01", "TYER", "1990", "2024")]
	public void Merge_InnerWithBothDateForms_KeepsTheOneItsVersionReads (int innerVersion, string ownId, string own, string otherId, string other, string year)
	{
		var outer = new Id3v2Tag (innerVersion == 3 ? Id3v2Version.V24 : Id3v2Version.V23) { Title = "Out" };
		var inner = TestBuilders.Id3v2.CreateTagWithFrames ((byte)innerVersion, (ownId, own), (otherId, other));
		byte[] stack = [.. outer.Render ().ToArray (), .. inner];

		var merged = Id3v2Tag.ReadStack (stack, new InflateBudget (), out _).Tag!;
		var dateIds = Id3v2.Id3v2WrittenEncodingTests.WrittenFrames (merged.Render ().ToArray ())
			.Select (f => f.Id).Where (id => id is "TYER" or "TDRC").ToArray ();

		Assert.AreEqual (year, merged.Year);
		Assert.AreEqual (1, dateIds.Length, string.Join (",", dateIds));
	}

	// A v2.3 inner tag merged into a v2.3 one is written by the v2.3 rules too: its XSOA sort becomes TSOA (#271, what
	// readers show) and its NUL-separated TPE1 list is joined with "/" (ID3v2.3.0 §4.2, #286), as a v2.4 inner's would be.
	[TestMethod]
	public void Merge_SameVersionInner_IsWrittenByThatVersionsRules ()
	{
		var outer = new Id3v2Tag (Id3v2Version.V23) { Title = "Outer" };
		var inner = TestBuilders.Id3v2.CreateTagWithFrames (3, ("XSOA", "SortMe"), ("TPE1", "A\0B"));
		byte[] stack = [.. outer.Render ().ToArray (), .. inner];

		var merged = Id3v2Tag.ReadStack (stack, new InflateBudget (), out _).Tag!;
		var ids = Id3v2.Id3v2WrittenEncodingTests.WrittenFrames (merged.Render ().ToArray ()).Select (f => f.Id).ToArray ();

		Assert.AreEqual ("SortMe", merged.AlbumSort);
		CollectionAssert.Contains (ids, "TSOA");
		CollectionAssert.DoesNotContain (ids, "XSOA");
		Assert.AreEqual ("A/B", merged.GetTextFrame ("TPE1"));
	}

	static Id3v2Tag Merge (Id3v2Tag outer, Id3v2Tag inner)
	{
		var stack = outer.Render ().ToArray ().Concat (inner.Render ().ToArray ()).ToArray ();
		var result = Id3v2Tag.ReadStack (stack, new InflateBudget (), out var tags);
		Assert.AreEqual (2, tags);
		return result.Tag!;
	}
}
