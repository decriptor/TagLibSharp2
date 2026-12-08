// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Reflection;
using TagLibSharp2.Core;
using TagLibSharp2.Id3;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Image;
using TagLibSharp2.Tests.Core;

namespace TagLibSharp2.Tests.Kit.Contracts;

/// <summary>
/// Which <see cref="Tag"/> members each stored tag holds: every member, set alone on a fresh read to its
/// <see cref="TagMemberSamples"/> value, reports that value, but for the members the tag's line in <see cref="Capabilities"/>
/// says it drops, which report the value the line pins. <see cref="ReadBackContract"/> holds a saved file to what the
/// object reports; this holds the object to what it was given, so a setter that drops a value its tag can hold fails here.
/// </summary>
/// <remarks>
/// A line is the tag's type (with the ID3v2 version, or an image's extension) and the members it drops, each with why: a
/// citation where the format has no place for the member, or the issue that tracks mapping it where it has one. A line
/// that holds only a fixed set says so once, with its citation. A change in what a tag holds fails until its line changes
/// with it. The view of a format (<see cref="CombinedTag"/>) is not listed: it writes to the stored tags listed here.
/// </remarks>
[TestClass]
[TestCategory ("Contract")]
public sealed class MemberCapabilityContract
{
	static readonly IReadOnlyList<PropertyInfo> Members = TagMemberSamples.Settable;

	// Only ID3v2.4 defines a performer's role (TMCL and TIPL, ID3v2.4.0 frames section 4.2.2); no other tag has a field.
	const string NoRole = "no role field: only ID3v2.4 defines one (TMCL/TIPL, ID3v2.4.0 frames 4.2.2)";
	const string ApeUnmapped = "#301: APEv2 keys are free-form (APEv2 Item Key), so it has a place; not mapped";
	const string AsfUnmapped = "#302: WM/SetSubTitle and the WM/...SortOrder attributes; not mapped";
	const string MatroskaUnmapped = "#303: a Matroska TagName may be any name (RFC 9559 5.1.8.1.2.1); not mapped";
	const string Mp4Unmapped = "#304: soaa, soco, soar and a ----:com.apple.iTunes item; not mapped";

	/// <summary>The members each stored tag drops, by tag, each with why and the value that remains.</summary>
	static readonly Dictionary<string, Line> Capabilities = new () {
		["AiffTag"] = Line.Drops (),
		["ApeTag"] = Line.Drops (
			("AlbumArtistsSort", ApeUnmapped), ("ComposersSort", ApeUnmapped), ("PerformersSort", ApeUnmapped),
			("TotalDiscs", ApeUnmapped), ("TotalTracks", ApeUnmapped), ("PerformersRole", NoRole))
			.Keeping ("Pictures", CoverFileName, "an APEv2 cover item holds a file name in place of a description (APEv2 Binary item)"),
		["AsfTag"] = Line.Drops (
			("AlbumArtistsSort", AsfUnmapped), ("ComposersSort", AsfUnmapped), ("PerformersSort", AsfUnmapped),
			("DiscSubtitle", AsfUnmapped), ("PerformersRole", NoRole)),
		["AudibleTag"] = Line.Holds ("an Audible .aa file holds a fixed dictionary of keys, of which these map to a member",
			"Artist", "Copyright", "Description", "Title", "Year").Keeping ("Performers", First),
		["FlacTag"] = Line.Drops (),
		["Id3v1Tag"] = Line.Holds ("ID3v1.1 holds title, artist, album, year, comment, track and a genre index, and nothing else",
			"Album", "Artist", "Comment", "Genre", "Title", "Track", "Year").Keeping ("Performers", First)
			.Keeping ("Genres", Id3v1GenreOrNothing, "ID3v1 holds one genre, and only a name from its list"),
		// TORY is the original release year (ID3v2.3.0 section 4.2.1): the year of the date set remains.
		["Id3v2Tag.v3"] = Line.Drops ().Keeping ("OriginalReleaseDate", _ => "2019", "ID3v2.3 TORY holds a year only (ID3v2.3.0 4.2.1)"),
		["Id3v2Tag.v4"] = Line.Drops (),
		["ImageTag.gif"] = Line.Holds ("GIF89a holds text only in a comment extension (GIF89a section 24)", "Comment"),
		["ImageTag.jpg"] = Line.Holds ("a JPEG comment (COM) and the Exif ImageDescription; Exif Artist and Copyright are #167", "Comment", "Title"),
		["ImageTag.png"] = Line.Holds ("the members with a predefined PNG keyword (PNG 11.3.4.2); others have none",
			"Artist", "Comment", "Copyright", "Description", "Title", "Year").Keeping ("Performers", First),
		["MatroskaTag"] = Line.Drops (
			[.. new[] {
				"AcoustIdFingerprint", "AcoustIdId", "AlbumArtistsSort", "AmazonId", "ComposersSort", "DiscSubtitle", "IsCompilation",
				"Language", "MediaType", "Movement", "MovementNumber", "MovementTotal", "MusicBrainzRecordingId",
				"MusicBrainzReleaseCountry", "MusicBrainzReleaseStatus", "MusicBrainzReleaseType", "PerformersSort", "PodcastFeedUrl",
				"R128AlbumGain", "R128AlbumGainDb", "R128TrackGain", "R128TrackGainDb", "Work",
			}.Select (member => (member, MatroskaUnmapped)), ("PerformersRole", NoRole)]),
		// AlbumArtists, Composers, Genres and Performers keep only their first value: #283, marked on the rows.
		["Mp4Tag"] = Line.Drops (
			("AlbumArtistsSort", Mp4Unmapped), ("ComposersSort", Mp4Unmapped), ("PerformersSort", Mp4Unmapped),
			("DiscSubtitle", Mp4Unmapped), ("PerformersRole", NoRole)),
		["RiffInfoTag"] = Line.Holds ("RIFF INFO has a fixed set of FOURCC fields (Microsoft RIFF, INFO list); ISFT, IENG, ISBJ and IKEY are #305",
			"Album", "Artist", "Comment", "Copyright", "Genre", "Title", "Track", "Year")
			.Keeping ("Performers", First).Keeping ("Genres", First),
		["VorbisComment"] = Line.Drops (),
	};

	/// <summary>What a tag drops: each member with why, and the value it reports after a sample is set.</summary>
	sealed class Line
	{
		readonly Dictionary<string, (string Why, Func<object, object?> Remains)> _drops = new (StringComparer.Ordinal);
		readonly string[]? _holds;
		readonly string _holdsWhy = "";

		Line (string[]? holds, string holdsWhy)
		{
			_holds = holds;
			_holdsWhy = holdsWhy;
		}

		public static Line Drops (params (string Member, string Why)[] members)
		{
			var line = new Line (null, "");
			foreach (var (member, why) in members)
				line._drops[member] = (why, _ => null);
			return line;
		}

		public static Line Holds (string why, params string[] members) => new (members, why);

		/// <summary>This line, where <paramref name="member"/> keeps <paramref name="remains"/> of the sample set, for why.</summary>
		public Line Keeping (string member, Func<object, object?> remains, string? why = null)
		{
			_drops[member] = (why ?? _holdsWhy, remains);
			return this;
		}

		/// <summary>Why <paramref name="member"/> is not held whole, or null when the tag holds it.</summary>
		public string? Why (string member) =>
			_drops.TryGetValue (member, out var drop) ? drop.Why : _holds is { } holds && !holds.Contains (member) ? _holdsWhy : null;

		/// <summary>What <paramref name="member"/> reports after <paramref name="sample"/> is set, or null for nothing.</summary>
		public object? Remains (PropertyInfo member, object sample) =>
			_drops.TryGetValue (member.Name, out var drop) ? drop.Remains (sample) : null;

		/// <summary>Every member the line names, for a check that each still exists.</summary>
		public IEnumerable<string> Named => (_holds ?? []).Concat (_drops.Keys);

		/// <summary>Every reason the line gives.</summary>
		public IEnumerable<string> Reasons => _holds is not null ? [_holdsWhy, .. _drops.Values.Select (drop => drop.Why)] : _drops.Values.Select (drop => drop.Why);
	}

	// A tag with one artist or genre field holds the first of several: Performers is Artist, Genres is Genre.
	static object? First (object sample) => new[] { ((string[])sample)[0] };

	// "Genres1" is not an ID3v1 genre, so it stores nothing. "Rock" is, and the tag keeps that one name.
	static object? Id3v1GenreOrNothing (object sample) =>
		sample is string[] { Length: > 0 } names && Id3v1Genre.GetIndex (names[0]) != 255 ? new[] { names[0] } : null;

	// An APEv2 cover item holds a file name, a NUL and the data (APEv2 Binary item): no description of its own.
	static object? CoverFileName (object sample) => ((IPicture[])sample).Select (picture => (IPicture)new TagLibSharp2.Id3.Id3v2.Frames.PictureFrame (
		picture.MimeType, picture.PictureType, "cover." + (picture.MimeType == "image/jpeg" ? "jpg" : picture.MimeType.Split ('/')[^1]), picture.PictureData)).ToArray ();

	public static IEnumerable<object[]> Rows () =>
		from fixture in FormatRegistry.Built
		where fixture.FileType is not null
		from variant in TagVariant.Of (fixture.FileType!)
		where fixture.Peek (file => variant.AppliesTo (file) && variant.ReadBack (file) is not CombinedTag)
		select new object[] { fixture.Name, variant.Name };

	[ContractTestMethod]
	[DynamicData (nameof (Rows))]
	[KnownFailure (283, "m4a|m4a.*", "*", Expect = "the tag keeps [Performers1]|the tag keeps [AlbumArtists1]|the tag keeps [Composers1]|the tag keeps [Genres1]|the tag keeps [Äö-Performers1]|the tag keeps [Äö-AlbumArtists1]|the tag keeps [Äö-Composers1]|the tag keeps [Äö-Genres1]", Why = Mp4FirstValueOnly)]
	public void EveryMember_HoldsItsValue_UnlessItsTagDropsIt (string fixtureName, string variantName)
	{
		var fixture = FormatRegistry.Named (fixtureName);
		var variant = TagVariant.Named (fixture.FileType!, variantName);
		string? key = null;
		var problems = new List<string> ();

		foreach (var (member, set) in Members.SelectMany (member => TagMemberSamples.SampleSets.Select (set => (member, set)))) {
			var (file, _) = fixture.Open (ReadEntry.PathRead);
			using (file) {
				var tag = variant.Select (file)!;
				key ??= Key (tag, fixture);
				Assert.IsTrue (Capabilities.TryGetValue (key, out var line), $"{key} has no line in Capabilities: add one");
				var sample = key == "Id3v1Tag" && member.Name == "Genres" && set == "ascii"
					? new[] { "Rock", "Pop" }
					: TagMemberSamples.Sample (member, set);
				member.SetValue (tag, sample);
				var got = TagMemberSamples.Describe (member, tag);
				var why = line.Why (member.Name);
				var remains = why is null ? sample : line.Remains (member, sample);
				// A dropped member keeps nothing, however its tag shows nothing (null, [], no picture, false), or the
				// value its line pins.
				var expected = remains is null ? "nothing" : TagMemberSamples.Describe (remains);
				if (remains is null ? !TagMemberSamples.IsNothing (got) : got != expected)
					problems.Add (why is null
						? $"{member.Name} ({set}): set to {TagMemberSamples.Describe (sample)}, the tag keeps {got}"
						: $"{member.Name} ({set}): dropped by {key} ({why}), so it should keep {expected}; it keeps {got}");
			}
		}

		ContractRows.AssertNone (problems, $"{fixtureName} through {variantName}");
	}

	/// <summary>Every line names members that exist, and gives each drop a citation or an issue.</summary>
	[TestMethod]
	public void EveryLine_NamesRealMembers_AndSaysWhyEachIsDropped ()
	{
		var names = Members.Select (member => member.Name).ToHashSet (StringComparer.Ordinal);

		var unknown = Capabilities.SelectMany (line => line.Value.Named.Where (member => !names.Contains (member)).Select (member => line.Key + "." + member)).ToList ();
		var unexplained = Capabilities.Where (line => line.Value.Reasons.Any (string.IsNullOrWhiteSpace)).Select (line => line.Key).ToList ();

		Assert.IsEmpty (unknown, "lines name members Tag does not have: " + string.Join (", ", unknown));
		Assert.IsEmpty (unexplained, "lines drop a member without saying why: " + string.Join (", ", unexplained));
	}

	/// <summary>The rows of <see cref="Rows"/> whose tag holds a list member: the rows of <see cref="TwoValues_SurviveASave"/>.</summary>
	public static IEnumerable<object[]> ListRows () => Rows ().Where (row => {
		var fixture = FormatRegistry.Named ((string)row[0]);
		var variant = TagVariant.Named (fixture.FileType!, (string)row[1]);
		return fixture.Peek (file => variant.Select (file) is { } tag && ListMembers (Capabilities[Key (tag, fixture)]).Any ());
	});

	// The string[] members a tag's line says it holds whole.
	static IEnumerable<PropertyInfo> ListMembers (Line line) =>
		Members.Where (member => member.PropertyType == typeof (string[]) && line.Why (member.Name) is null);

	/// <summary>Every multi-value member a tag holds, given two values and saved, reads back with both.</summary>
	[ContractTestMethod]
	[DynamicData (nameof (ListRows))]
	[KnownFailure (283, "m4a|m4a.*", "*", Expect = "[One,Two] reads back [One]", Why = Mp4FirstValueOnly)]
	[KnownFailure (263, KnownIssues.Id3v2Carriers, "Id3v2Tag|Id3v2Tag.v3|view", Listed = "TwoValues.263.271", Expect = KnownIssues.PerformerRoleFrames, Why = KnownIssues.PerformerRoleFramesWhy)]
	[KnownFailure (271, KnownIssues.Id3v2Carriers, "Id3v2Tag|Id3v2Tag.v3|view", Listed = "TwoValues.263.271", Expect = KnownIssues.V24Frames, Why = KnownIssues.V24FramesWhy)]
	[KnownFailure (298, "opus.chained", Expect = KnownIssues.ChainMerged, Why = KnownIssues.ChainMergedWhy)]
	[KnownFailure (299, KnownIssues.HeaderOnlyOgg, Expect = KnownIssues.EosLost, Why = KnownIssues.EosLostWhy)]
	public void TwoValues_SurviveASave (string fixtureName, string variantName)
	{
		var fixture = FormatRegistry.Named (fixtureName);
		var variant = TagVariant.Named (fixture.FileType!, variantName);
		var (file, files) = fixture.Open (ReadEntry.PathRead);
		var problems = new List<string> ();
		using (file) {
			var tag = variant.Select (file)!;
			var lists = ListMembers (Capabilities[Key (tag, fixture)]).ToList ();
			foreach (var member in lists)
				member.SetValue (tag, TwoValues);

			var saved = SaveEntry.PathOther.Save (file, fixture.SourcePath, files, outputProblems: problems);

			if (saved is not { IsSuccess: true })
				problems.Add ("the save failed: " + saved?.Error);
			else if (MediaFile.Read (SaveEntry.PathOther.Destination (fixture.SourcePath), files) is { IsSuccess: true, File: IMediaFile reread }) {
				using (reread) {
					var back = variant.ReadBack (reread);
					foreach (var member in lists) {
						var got = TagMemberSamples.Describe (member, back);
						if (got != "[One,Two]")
							problems.Add ($"{member.Name}: [One,Two] reads back {got}");
					}
				}
			} else
				problems.Add ("the saved file does not read back");
		}

		ContractRows.AssertNone (problems, $"{fixtureName} through {variantName}");
	}

	static readonly string[] TwoValues = ["One", "Two"];

	const string Mp4FirstValueOnly = "an MP4 list item keeps only its first value (Performers, AlbumArtists, Composers, Genres)";

	static string Key (Tag tag, ContractFixture fixture) => tag switch {
		Id3v2Tag id3 => $"Id3v2Tag.v{id3.Version}",
		ImageTag => "ImageTag" + fixture.Extension,
		_ => tag.GetType ().Name,
	};

}
