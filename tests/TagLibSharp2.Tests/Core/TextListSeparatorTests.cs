// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Xiph;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// A text list splits on NUL only: a slash is part of a value in ID3v2 (ID3v2.4 structure §4) and in Vorbis comments,
/// which repeat the field.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public class TextListSeparatorTests
{
	[TestMethod]
	public void Id3_SingleNameWithSlash_StaysOneValue ()
	{
		// ID3v2.4 §4: NUL separates text values. A slash does not.
		foreach (var version in new[] { Id3v2Version.V23, Id3v2Version.V24 }) {
			var tag = new Id3v2Tag (version) {
				Performers = ["AC/DC"],
				AlbumArtist = "Au/Ra"
			};
			tag.SetTextFrameValues ("TCON", ["Rock/Pop"]);
			var round = Id3v2Tag.Read (tag.Render ().Span).Tag!;

			Assert.AreEqual ("AC/DC", string.Join ("|", round.Performers), version.ToString ());
			Assert.AreEqual ("AC/DC", round.Artist, version.ToString ());
			Assert.AreEqual ("Au/Ra", string.Join ("|", round.AlbumArtists), version.ToString ());
			Assert.AreEqual ("Rock/Pop", string.Join ("|", round.Genres), version.ToString ());
		}
	}

	[TestMethod]
	public void Id3_NulSeparatedNames_StaySeparate_AndNumericGenreResolves ()
	{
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
