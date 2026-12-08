// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Mpeg;
using TagLibSharp2.Tests.Aac;
using TagLibSharp2.Tests.Kit;

namespace TagLibSharp2.Tests.Id3.Id3v2;

/// <summary>
/// ID3v2.3.0 §4.2: TPE1 holds several performers separated by "/", and a rendered frame is that text in
/// ISO-8859-1. Read back it is one value, as ffprobe 9.1, exiftool 13.55 and MediaInfo 26.10 show a v2.3 TPE1 of
/// "A/B" (#286). ID3v2.3.0 §4.4 pairs each IPLS involvement with the next person: each role with one name as set.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Id3")]
[TestCategory ("Id3v2")]
public sealed class Id3v2V23MultiValueTests
{
	static readonly byte[] AlbumArtistSlashBody = [0, .. "AA1/AA2"u8];
	static readonly string[] JoinedAlbumArtist = ["AA1/AA2"];
	static readonly string[] TwoPerformers = ["A", "B"];
	static readonly string[] TwoRoles = ["guitar", "drums"];

	// ffmpeg 9.1 `-id3v2_version 3 -metadata artist="A/B"`: ffprobe, exiftool and MediaInfo all show "A/B".
	static readonly string[] JoinedPerformer = ["A/B"];

	// ID3v2.3.0 §4.2, encoding 0 is ISO-8859-1, several values joined by "/".
	static readonly byte[] SlashBody = [0x00, (byte)'A', (byte)'/', (byte)'B'];

	// ID3v2.3.0 §4.4: encoding byte, then null-terminated involvement/person strings.
	// guitar\0 A\0 drums\0 B\0
	static readonly byte[] IplsBody = [
		0x00,
		(byte)'g', (byte)'u', (byte)'i', (byte)'t', (byte)'a', (byte)'r', 0x00,
		(byte)'A', 0x00,
		(byte)'d', (byte)'r', (byte)'u', (byte)'m', (byte)'s', 0x00,
		(byte)'B', 0x00,
	];

	[TestMethod]
	public void PerformersRole_PairsEachRoleWithThePerformerInThatPlace ()
	{
		var tag = new Id3v2Tag (Id3v2Version.V23) {
			Performers = TwoPerformers,
			PerformersRole = TwoRoles,
		};
		var live = tag.GetInvolvedPeopleFrame ("TMCL") ?? tag.GetInvolvedPeopleFrame ("IPLS");

		var written = tag.Render ().ToArray ();
		var body = Id3v2WrittenEncodingTests.WrittenFrames (written).Single (frame => frame.Id == "IPLS").Body;
		var pairs = Id3v2Tag.Read (written).Tag!.GetInvolvedPeopleFrame ("IPLS")!.Pairs;

		Assert.AreEqual (("guitar", "A"), live!.Pairs[0]);
		Assert.AreEqual (("drums", "B"), live.Pairs[1]);
		CollectionAssert.AreEqual (IplsBody, body);
		Assert.AreEqual (("guitar", "A"), pairs[0]);
		Assert.AreEqual (("drums", "B"), pairs[1]);
	}

	[TestMethod]
	public void Performers_Render_WritesASlashThatReadsBackAsOneValue ()
	{
		var tag = new Id3v2Tag (Id3v2Version.V23) { Performers = TwoPerformers };

		var written = tag.Render ().ToArray ();
		var body = Id3v2WrittenEncodingTests.WrittenFrames (written).Single (frame => frame.Id == "TPE1").Body;
		var reread = Id3v2Tag.Read (written).Tag!;

		CollectionAssert.AreEqual (SlashBody, body);
		CollectionAssert.AreEqual (JoinedPerformer, reread.Performers);
	}

	// TPE2, the band or album artist, is not one of v2.3 §4.2's "/" frames, but a NUL list there shows only its first
	// name in ffprobe 9.1 and MediaInfo 26.10. Joined with "/" as TPE1 is, ffprobe shows album_artist=AA1/AA2, exiftool
	// 13.55 Band: AA1/AA2 and MediaInfo Album/Performer: AA1/AA2. Encoding 0, then "AA1/AA2".
	[TestMethod]
	public void AlbumArtists_Render_WritesASlashThatReadsBackAsOneValue ()
	{
		var tag = new Id3v2Tag (Id3v2Version.V23) { AlbumArtists = ["AA1", "AA2"] };

		var written = tag.Render ().ToArray ();
		var body = Id3v2WrittenEncodingTests.WrittenFrames (written).Single (frame => frame.Id == "TPE2").Body;

		CollectionAssert.AreEqual (AlbumArtistSlashBody, body);
		CollectionAssert.AreEqual (JoinedAlbumArtist, Id3v2Tag.Read (written).Tag!.AlbumArtists);
	}

	// A v2.4 TPE1 uses NUL (ID3v2.4.0 structure §4.2). Merged into the leading v2.3 tag, §4.2 of v2.3 writes "/".
	[TestMethod]
	public void Stack_V24PerformersUnderAV23Tag_MergedTpe1UsesASlash ()
	{
		var outer = new Id3v2Tag (Id3v2Version.V23) { Title = "Song" }.Render ().ToArray ();
		var tpe1 = TestBuilders.Id3v2.CreateTextFrame ("TPE1", "A\0B", 4);
		var inner = Nesting.Concat (TestBuilders.Id3v2.CreateHeader (4, (uint)tpe1.Length), tpe1);
		byte[] original = [.. outer, .. inner, .. AacTestBuilder.Mp3Frames (4)];
		using var file = Mp3File.Read (original).File!;
		file.Album = "x";

		var rendered = file.Render (original).ToArray ();
		var body = Id3v2WrittenEncodingTests.WrittenFrames (rendered).Single (frame => frame.Id == "TPE1").Body;

		CollectionAssert.AreEqual (SlashBody, body);
	}
}
