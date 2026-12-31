// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Tests.Core;

namespace TagLibSharp2.Tests.Kit.Contracts;

/// <summary>
/// The oracles every contract save is checked by, each held to the faults it is there to see: the payload check and the
/// structure check of <see cref="SavedOutput"/>, the signatures of <see cref="TagSignatures"/>, and the byte checks of a
/// Clear (<see cref="ReadBackContract.ClearLeftovers"/>).
/// </summary>
[TestClass]
[TestCategory ("Kit")]
public sealed class OracleTests
{
	// A file of no structure the checker knows, around a run of the sound pattern: only the payload check applies.
	static readonly byte[] Prefix = "XXXXXXXX"u8.ToArray ();
	static readonly byte[] Sound = SpanSaveKit.Sound (256);
	static readonly byte[] Source = [.. Prefix, .. Sound, .. "YYYY"u8];

	[TestMethod]
	public void SavedOutput_AFileThatKeepsItsPayload_Passes () =>
		SavedOutput.Check (Source, [.. "ZZ"u8, .. Source]);

	[TestMethod]
	[DataRow ("dropped")]
	[DataRow ("duplicated")]
	[DataRow ("changed")]
	public void SavedOutput_APayloadDroppedDuplicatedOrChanged_Fails (string fault)
	{
		byte[] changed = [.. Sound];
		changed[100] ^= 0x01;
		byte[] written = fault switch {
			"dropped" => [.. Prefix, .. "YYYY"u8],
			"duplicated" => [.. Prefix, .. Sound, .. Sound, .. "YYYY"u8],
			_ => [.. Prefix, .. changed, .. "YYYY"u8],
		};

		var thrown = Assert.ThrowsExactly<SavedOutputException> (() => SavedOutput.Check (Source, written));

		Assert.Contains ("does not keep its payload", thrown.Message);
	}

	[TestMethod]
	[DataRow ("mp3.v24")]
	[DataRow ("aac.ape")]
	[DataRow ("wv")]
	public void SavedOutput_ASaveThatRemovesOnlyATagFromAStream_Passes (string fixture)
	{
		var source = FormatRegistry.Named (fixture).Bytes;
		var (start, end, _) = ContainerSizes.Extent (source);
		var written = source.AsSpan (start, end - start).ToArray ();

		SavedOutput.Check (source, written);
	}

	[TestMethod]
	public void SavedOutput_ASaveThatLosesTheStructureTheSourceHad_Fails ()
	{
		var source = FormatRegistry.Named ("wav").Bytes;
		byte[] written = [.. source];
		written[0] = (byte)'X';
		written[1] = (byte)'X';
		written[2] = (byte)'X';
		written[3] = (byte)'X';

		var thrown = Assert.ThrowsExactly<SavedOutputException> (() => SavedOutput.Check (source, written));

		Assert.Contains ("the saved file is malformed", thrown.Message);
	}

	[TestMethod]
	public void SavedOutput_AMalformedSaveOfAWellFormedFile_Fails ()
	{
		var source = FormatRegistry.Named ("wav").Bytes;
		byte[] written = [.. source];
		written[4]++;

		var thrown = Assert.ThrowsExactly<SavedOutputException> (() => SavedOutput.Check (source, written));

		Assert.Contains ("the saved file is malformed", thrown.Message);
	}

	[TestMethod]
	public void SavedOutput_AMalformedSaveThatAlsoLosesItsPayload_ReportsBoth ()
	{
		var source = FormatRegistry.Named ("wav").Bytes;
		var payload = SavedOutput.Payload (source);
		Assert.IsNotNull (payload);
		var runAt = source.AsSpan ().IndexOf (payload);
		Assert.IsGreaterThanOrEqualTo (0, runAt);
		byte[] written = [.. source];
		written[4]++;
		written.AsSpan (runAt, payload.Length).Clear ();

		var thrown = Assert.ThrowsExactly<SavedOutputException> (() => SavedOutput.Check (source, written));

		Assert.Contains ("the saved file is malformed", thrown.Message);
		Assert.Contains ("does not keep its payload", thrown.Message);
	}

	public static IEnumerable<object[]> Signatures () => [
		["ID3v2", "ID3\u0004\0\0\0\0\0\0"u8.ToArray ()],
		["APEv2", "APETAGEX"u8.ToArray ()],
		["ID3v1", (byte[])[.. "TAG"u8, .. new byte[125]]],
		["MP4 ilst", "....ilst"u8.ToArray ()],
		["RIFF INFO", "LIST\u0004\0\0\0INFO"u8.ToArray ()],
		["FLAC PICTURE", (byte[])[.. "fLaC"u8, 0x86, 0, 0, 0]],
		["Matroska SimpleTag", (byte[])[0x12, 0x54, 0xC3, 0x67, 0x80, 0x67, 0xC8, 0x80]],
		["ASF Content Description", new Guid ("75B22633-668E-11CF-A6D9-00AA0062CE6C").ToByteArray ()],
		["ASF Extended Content Description", new Guid ("D2D0A440-E307-11D2-97F0-00A0C95EA850").ToByteArray ()],
		["PNG tEXt", (byte[])[0x89, 0x50, 0x4E, 0x47, .. "tEXt"u8]],
		["PNG iTXt", (byte[])[0x89, 0x50, 0x4E, 0x47, .. "iTXt"u8]],
		["PNG zTXt", (byte[])[0x89, 0x50, 0x4E, 0x47, .. "zTXt"u8]],
	];

	[TestMethod]
	[DynamicData (nameof (Signatures))]
	public void TagSignatures_FindsEachSignature (string name, byte[] sample)
	{
		var found = TagSignatures.Of (sample);

		CollectionAssert.AreEqual (new[] { name }, found.ToArray ());
	}

	[TestMethod]
	public void TagSignatures_FindsNoneInAFileWithNoTag () =>
		Assert.IsEmpty (TagSignatures.Of (FormatRegistry.Named ("mp3.bare").Bytes));

	[TestMethod]
	public void TagSignatures_TakesAnId3WithAnotherVersionForNoTag () =>
		Assert.IsEmpty (TagSignatures.Of ("ID3\u0005\0\0\0\0\0\0"u8.ToArray ()));

	[TestMethod]
	public void SamplesIn_AFileWithNoneOfTheText_HasNone () =>
		Assert.IsEmpty (ReadBackContract.SamplesIn ([.. FormatRegistry.Named ("mp3.v24").Bytes, .. "Title 2021 eng Rock v-Moo"u8], "ascii"));

	// A fixed sample that does not name its member is looked for when it is long enough to be in no file by chance: the
	// ISRC, a MusicBrainz identifier and the feed URL (TagMemberSamples). A short one, a year or a language code, is not.
	[TestMethod]
	[DataRow ("USRC17607839", "Isrc")]
	[DataRow ("b1a9c0e9-d987-4042-ae91-78d6a3267d69", "MusicBrainzTrackId")]
	[DataRow ("https://example.com/feed", "PodcastFeedUrl")]
	public void SamplesIn_AFixedSampleLongEnoughToBeDistinctive_IsFound (string text, string member)
	{
		foreach (var encoding in new[] { System.Text.Encoding.UTF8, System.Text.Encoding.Unicode, System.Text.Encoding.BigEndianUnicode }) {
			var found = ReadBackContract.SamplesIn ([1, .. encoding.GetBytes (text), 2], "ascii");

			Assert.HasCount (1, found, $"{encoding.WebName}: {string.Join ("; ", found)}");
			Assert.AreEqual (member, found[0].Member, encoding.WebName);
		}

		// One character short of the sample is not the sample.
		Assert.IsEmpty (ReadBackContract.SamplesIn (System.Text.Encoding.UTF8.GetBytes (text[..^1]), "ascii"));
	}

	// "v-Mood" is the ASCII sample of Mood, "Ünï-日本-Mood" its unicode one and "Ünï-Mood" its Latin-1 one
	// (TagMemberSamples). The encoding named is the first that gives the bytes: UTF-8 for ASCII text in Latin-1, and
	// UTF-16 for either byte order.
	[TestMethod]
	[DataRow ("ascii", "v-Mood", "utf-8", "utf-8")]
	[DataRow ("ascii", "v-Mood", "iso-8859-1", "utf-8")]
	[DataRow ("ascii", "v-Mood", "utf-16", "utf-16")]
	[DataRow ("ascii", "v-Mood", "utf-16BE", "utf-16")]
	[DataRow ("unicode", "Ünï-日本-Mood", "utf-8", "utf-8")]
	[DataRow ("unicode", "Ünï-日本-Mood", "utf-16", "utf-16")]
	[DataRow ("unicode", "Ünï-日本-Mood", "utf-16BE", "utf-16")]
	[DataRow ("latin1", "Ünï-Mood", "utf-8", "utf-8")]
	[DataRow ("latin1", "Ünï-Mood", "iso-8859-1", "iso-8859-1")]
	public void SamplesIn_ASampleInTheBytes_IsFoundOnce (string samples, string text, string encoding, string named)
	{
		// Twice, and odd bytes before it, so a UTF-16 search cannot rely on alignment or count occurrences.
		var held = System.Text.Encoding.GetEncoding (encoding).GetBytes (text);
		byte[] file = [1, 2, 3, .. held, 4, .. held];

		var found = ReadBackContract.SamplesIn (file, samples);

		Assert.HasCount (1, found, string.Join ("; ", found));
		Assert.AreEqual (("Mood", $"\"{text}\" ({named})"), found[0]);
	}

	// The sample of Album starts those of AlbumArtist and AlbumArtistSort: text is the sample of the longest that is
	// there, and of a shorter one only where that stands by itself.
	[TestMethod]
	[DataRow ("v-AlbumArtistSort", "AlbumArtistSort")]
	[DataRow ("v-AlbumArtist.", "AlbumArtist")]
	[DataRow ("v-Album and more", "Album")]
	[DataRow ("v-AlbumArtistSort v-Album and more", "Album,AlbumArtistSort")]
	[DataRow ("v-Album v-AlbumArtist v-AlbumArtistSort", "Album,AlbumArtist,AlbumArtistSort")]
	public void SamplesIn_ASampleThatStartsALongerOne_IsFoundOnlyWhereItStandsByItself (string held, string members)
	{
		foreach (var encoding in new[] { System.Text.Encoding.UTF8, System.Text.Encoding.Unicode, System.Text.Encoding.BigEndianUnicode }) {
			var found = ReadBackContract.SamplesIn ([1, .. encoding.GetBytes (held), 2], "ascii");

			var named = encoding == System.Text.Encoding.UTF8 ? "utf-8" : "utf-16";
			Assert.AreEqual (members, string.Join (",", found.Select (sample => sample.Member)), encoding.WebName);
			Assert.IsTrue (found.All (sample => sample.Text == $"\"v-{sample.Member}\" ({named})"), encoding.WebName + ": " + string.Join ("; ", found));
		}
	}

	[TestMethod]
	public void ClearLeftovers_AFileThatComesBackAsItWas_HasNone () =>
		Assert.IsEmpty (ReadBackContract.ClearLeftovers ("mp3.bare", FormatRegistry.Named ("mp3.bare").Bytes, FormatRegistry.Named ("mp3.bare").Bytes, SaveTarget.Source));

	[TestMethod]
	public void ClearLeftovers_ATagLeftBehind_IsReported ()
	{
		var bare = FormatRegistry.Named ("mp3.bare").Bytes;
		byte[] written = [.. TestBuilders.Id3v2.CreateTagWithTextFrame ("TIT2", "Left", TestConstants.Id3v2.Version4), .. bare];

		var problems = ReadBackContract.ClearLeftovers ("mp3.bare", bare, written, SaveTarget.Source);

		Assert.IsTrue (problems.Any (problem => problem.Contains ("left tag structures the fixture did not have: ID3v2", StringComparison.Ordinal)), string.Join ("; ", problems));
	}

	[TestMethod]
	public void ClearLeftovers_ABareFileThatDoesNotComeBack_IsReported ()
	{
		var bare = FormatRegistry.Named ("mp3.bare").Bytes;
		byte[] written = [.. bare, 0];

		var problems = ReadBackContract.ClearLeftovers ("mp3.bare", bare, written, SaveTarget.Source);

		Assert.IsTrue (problems.Any (problem => problem.StartsWith ("a Clear and a save of a file with no tag wrote", StringComparison.Ordinal)), string.Join ("; ", problems));
	}

	[TestMethod]
	[DataRow (SaveTarget.Source, 0)]
	[DataRow (SaveTarget.OtherPath, 1)]
	public void ClearLeftovers_ABareFileListedOverTheSourceOnly_IsHeldOnlyOnASaveElsewhere (SaveTarget target, int expected)
	{
		var bare = FormatRegistry.Named ("mkv.bare").Bytes;
		byte[] written = [.. bare, 0xEC, 0x80];

		var problems = ReadBackContract.ClearLeftovers ("mkv.bare", bare, written, target);

		Assert.HasCount (expected, problems);
	}
}
