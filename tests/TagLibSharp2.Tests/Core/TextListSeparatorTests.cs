// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Tests.Kit.Contracts;
using TagLibSharp2.Xiph;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// A text list splits on NUL only: a slash is part of a value in an ID3v2.4 tag (ID3v2.4 structure §4: NUL separates the
/// values of a text frame) and in Vorbis comments, which repeat the field. ID3v2.3 defines no NUL separator: its text
/// frames end at the first NUL and its §4.2 separates several artists, composers, lyricists and original artists with a
/// slash. The v2.3 rows assert that layout and fail until #286 decides the library's v2.3 rule (and what a name that
/// holds a slash, AC/DC, becomes).
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public class TextListSeparatorTests
{
	[TestMethod]
	public void Id3v24_SingleNameWithSlash_StaysOneValue ()
	{
		// ID3v2.4 structure §4: NUL separates text values, a slash does not.
		var tag = new Id3v2Tag (Id3v2Version.V24) {
			Performers = ["AC/DC"],
			AlbumArtist = "Au/Ra"
		};
		tag.SetTextFrameValues ("TCON", ["Rock/Pop"]);
		var round = Id3v2Tag.Read (tag.Render ().Span).Tag!;

		Assert.AreEqual ("AC/DC", string.Join ("|", round.Performers));
		Assert.AreEqual ("AC/DC", round.Artist);
		Assert.AreEqual ("Au/Ra", string.Join ("|", round.AlbumArtists));
		Assert.AreEqual ("Rock/Pop", string.Join ("|", round.Genres));
	}

	// ID3v2.3.0 §4.2's slash rule names TPE1, TCOM, TEXT, TOLY and TOPE. TPE2 and TCON are not among them, so a slash in
	// either stays part of the one value.
	[TestMethod]
	public void Id3v23_AlbumArtistAndGenreWithSlash_StayOneValue ()
	{
		var tag = new Id3v2Tag (Id3v2Version.V23) { AlbumArtist = "Au/Ra" };
		tag.SetTextFrameValues ("TCON", ["Rock/Pop"]);
		var round = Id3v2Tag.Read (tag.Render ().Span).Tag!;

		Assert.AreEqual ("Au/Ra", string.Join ("|", round.AlbumArtists));
		Assert.AreEqual ("Rock/Pop", string.Join ("|", round.Genres));
	}

	// ID3v2.3.0 §4.2: TPE1 (lead performers), TCOM (composers), TEXT (lyricists) and TOLY and TOPE (original lyricists
	// and artists) separate several names with "/", and a text frame's information ends at its first termination.
	[ContractTestMethod]
	[DataRow ("TPE1")]
	[DataRow ("TCOM")]
	[DataRow ("TEXT")]
	[DataRow ("TOLY")]
	[DataRow ("TOPE")]
	[KnownFailure (286, "TPE1|TCOM|TEXT|TOLY|TOPE", Expect = "written as 00410042", Why = "an ID3v2.3 text frame holds several values NUL-separated, the ID3v2.4 rule")]
	public void Id3v23_SeveralNames_AreOneSlashSeparatedString (string frameId)
	{
		var tag = new Id3v2Tag (Id3v2Version.V23);
		tag.SetTextFrameValues (frameId, ["A", "B"]);

		var content = Id3.Id3v2.Id3v2WrittenEncodingTests.WrittenFrames (tag.Render ().ToArray ()).Single (f => f.Id == frameId).Body;

		byte[] expected = [0x00, .. "A/B"u8];
		Assert.AreEqual (Convert.ToHexString (expected), Convert.ToHexString (content), $"{frameId} in a v2.3 tag is written as {Convert.ToHexString (content)}");
	}

	[TestMethod]
	public void Id3_NulSeparatedNames_StaySeparate_AndNumericGenreResolves ()
	{
		// ID3v2.4 structure §4 separates values with NUL.
		var tag = new Id3v2Tag { Performers = ["AC", "DC"] };
		var round = Id3v2Tag.Read (tag.Render ().Span).Tag!;
		Assert.AreEqual ("AC|DC", string.Join ("|", round.Performers));

		// ID3v2.3 TCON "(n)" is still an ID3v1 genre reference. That parse does not use "/".
		var genres = new Id3v2Tag (Id3v2Version.V23);
		genres.SetTextFrameValues ("TCON", ["(17)"]);
		Assert.AreEqual ("Rock", genres.Genres[0]);
	}

	[TestMethod]
	public void Vorbis_SinglePerformerWithSlash_StaysOneField ()
	{
		// Vorbis comments repeat the field. A slash is only the n/m form of a track number.
		var comment = new VorbisComment ("test") { Performers = ["AC/DC"] };
		Assert.AreEqual ("AC/DC", string.Join ("|", comment.Performers));
		Assert.AreEqual ("AC/DC", comment.Artist);
	}
}
