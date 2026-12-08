// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Xiph;

namespace TagLibSharp2.Tests.Xiph;

/// <summary>
/// Rippers (EAC, fre:ac, metaflac users) write TRACKTOTAL, DISCTOTAL and MOVEMENTCOUNT; this library writes TOTALTRACKS,
/// TOTALDISCS and MOVEMENTTOTAL. ffprobe 9.1, exiftool 13.55 and MediaInfo 26.10 show either name as the total (measured
/// on metaflac-tagged FLAC files). A new total renames the field where it stands (#287: an edit keeps the field order),
/// and writing back the total read changes nothing.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Xiph")]
public sealed class VorbisTotalAliasOrderTests
{
	[TestMethod]
	[DataRow ("TRACKTOTAL", "TOTALTRACKS")]
	[DataRow ("DISCTOTAL", "TOTALDISCS")]
	[DataRow ("MOVEMENTCOUNT", "MOVEMENTTOTAL")]
	public void NewTotal_OnARippersAlias_IsWrittenInTheAliasPlace (string alias, string name)
	{
		var comment = Ripped (alias);

		Set (comment, name, 13);

		CollectionAssert.AreEqual (new[] { "TITLE", name, "ALBUM" }, comment.Fields.Select (f => f.Name).ToArray ());
		Assert.AreEqual ("13", comment.GetValue (name));
	}

	[TestMethod]
	[DataRow ("TRACKTOTAL", "TOTALTRACKS")]
	[DataRow ("DISCTOTAL", "TOTALDISCS")]
	[DataRow ("MOVEMENTCOUNT", "MOVEMENTTOTAL")]
	public void TotalRead_WrittenBack_KeepsTheAlias (string alias, string name)
	{
		var comment = Ripped (alias);

		Set (comment, name, 12);

		CollectionAssert.AreEqual (new[] { "TITLE", alias, "ALBUM" }, comment.Fields.Select (f => f.Name).ToArray ());
	}

	static VorbisComment Ripped (string alias)
	{
		var comment = new VorbisComment ("vendor");
		comment.AddField ("TITLE", "T");
		comment.AddField (alias, "12");
		comment.AddField ("ALBUM", "A");
		return comment;
	}

	static void Set (VorbisComment comment, string name, uint value)
	{
		switch (name) {
			case "TOTALTRACKS": comment.TotalTracks = value; break;
			case "TOTALDISCS": comment.TotalDiscs = value; break;
			default: comment.MovementTotal = value; break;
		}
	}
}
