// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Reflection;
using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2.Frames;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// A sample value for every settable <see cref="Tag"/> member, for tests that walk the whole
/// tag surface so a member added later is covered without editing the test.
/// </summary>
static class TagMemberSamples
{
	// Values that ID3 stores verbatim. Anything else gets a generic sample by type.
	static readonly Dictionary<string, object> Special = new () {
		["Year"] = "2021",
		// A genre ID3v1 can hold: its genre is an index into a fixed list (ID3v1 genre table).
		["Genre"] = "Rock",
		["DateTagged"] = "2021-03-04",
		["OriginalReleaseDate"] = "2019-05-06",
		["Isrc"] = "USRC17607839",
		["Language"] = "eng",
		["Track"] = 3u,
		["TotalTracks"] = 9u,
		["DiscNumber"] = 1u,
		["TotalDiscs"] = 2u,
		["BeatsPerMinute"] = 120u,
		["R128TrackGain"] = "-512",
		["R128AlbumGain"] = "-256",
		["ReplayGainTrackGain"] = "-6.50 dB",
		["ReplayGainAlbumGain"] = "-7.25 dB",
		["ReplayGainTrackPeak"] = "0.988547",
		["ReplayGainAlbumPeak"] = "0.999969",
		["MusicBrainzTrackId"] = "b1a9c0e9-d987-4042-ae91-78d6a3267d69",
		["MusicBrainzReleaseId"] = "c1a9c0e9-d987-4042-ae91-78d6a3267d69",
		["MusicBrainzArtistId"] = "d1a9c0e9-d987-4042-ae91-78d6a3267d69",
		["MusicBrainzReleaseGroupId"] = "e1a9c0e9-d987-4042-ae91-78d6a3267d69",
		["MusicBrainzAlbumArtistId"] = "f1a9c0e9-d987-4042-ae91-78d6a3267d69",
		["MusicBrainzRecordingId"] = "01a9c0e9-d987-4042-ae91-78d6a3267d69",
		["MusicBrainzWorkId"] = "11a9c0e9-d987-4042-ae91-78d6a3267d69",
		["MusicBrainzReleaseArtistId"] = "21a9c0e9-d987-4042-ae91-78d6a3267d69",
		["AcoustIdId"] = "31a9c0e9-d987-4042-ae91-78d6a3267d69",
		["MusicBrainzReleaseCountry"] = "GB",
		["MusicBrainzReleaseStatus"] = "official",
		["MusicBrainzReleaseType"] = "album",
		["PodcastFeedUrl"] = "https://example.com/feed",
	};

	/// <summary>Every public settable instance property of <see cref="Tag"/>, by name.</summary>
	public static IReadOnlyList<PropertyInfo> Settable { get; } =
		[.. typeof (Tag).GetProperties (BindingFlags.Public | BindingFlags.Instance)
			.Where (p => p.GetSetMethod () is not null)
			.OrderBy (p => p.Name, StringComparer.Ordinal)];

	/// <summary>
	/// The sample sets: ASCII values every tag can hold, and non-ASCII values (<c>latin1</c> keeps to the characters a
	/// Latin-1 tag such as ID3v1 holds; <c>unicode</c> goes beyond them).
	/// </summary>
	public static readonly string[] SampleSets = ["ascii", "unicode"];

	/// <summary>
	/// <paramref name="p"/>'s sample in <paramref name="set"/>: <c>ascii</c> is <see cref="Sample(PropertyInfo)"/>;
	/// <c>unicode</c> gives every free text member, list and picture description non-ASCII text (Latin-1 and beyond), a
	/// back cover and other picture bytes, and keeps the members whose form a format defines (dates, codes, numbers).
	/// </summary>
	public static object Sample (PropertyInfo p, string set)
	{
		if (set == "ascii" || Special.ContainsKey (p.Name))
			return Sample (p);
		var wide = set == "unicode" ? "日本-" : "";
		var type = Nullable.GetUnderlyingType (p.PropertyType) ?? p.PropertyType;
		if (type == typeof (string))
			return "Ünï-" + wide + p.Name;
		if (type == typeof (string[]))
			return new[] { "Äö-" + p.Name + "1", "Ñ-" + wide + p.Name + "2" };
		if (type == typeof (IPicture[]))
			return new IPicture[] { new PictureFrame ("image/jpeg", PictureType.BackCover, "Bïld" + (set == "unicode" ? "-説明" : ""), new BinaryData ([0xFF, 0xD8, 0xFF, 0xE0, 9, 8, 7, 0xFF, 0xD9])) };
		return Sample (p);
	}

	public static object Sample (PropertyInfo p)
	{
		if (Special.TryGetValue (p.Name, out var value))
			return value;
		var type = Nullable.GetUnderlyingType (p.PropertyType) ?? p.PropertyType;
		if (type == typeof (string))
			return "v-" + p.Name;
		if (type == typeof (uint))
			return 7u;
		if (type == typeof (double))
			return 0.5;
		if (type == typeof (bool))
			return true;
		if (type == typeof (string[]))
			return new[] { p.Name + "1", p.Name + "2" };
		if (type == typeof (IPicture[]))
			return new IPicture[] { new PictureFrame ("image/png", PictureType.FrontCover, "front", new BinaryData ([0x89, 0x50, 0x4E, 0x47, 1, 2])) };
		throw new AssertFailedException ($"No sample for {p.Name} ({p.PropertyType.Name}); add one.");
	}

	public static object? Cleared (PropertyInfo p)
	{
		if (p.PropertyType == typeof (bool))
			return false;
		if (p.PropertyType == typeof (string[]))
			return Array.Empty<string> ();
		if (p.PropertyType == typeof (IPicture[]))
			return Array.Empty<IPicture> ();
		return null;
	}

	// A picture by what a reader sees: its type, description and MIME type, and a hash of its data.
	static string Describe (IPicture picture) => Describe (picture, picture.Description);

	static string Describe (IPicture picture, string description) =>
		$"{picture.PictureType}/{description}/{picture.MimeType}/{Convert.ToHexString (System.Security.Cryptography.SHA256.HashData (picture.PictureData.Span))[..12]}";

	/// <summary>A member of <paramref name="tag"/> as <see cref="Describe(PropertyInfo, Tag?)"/> gives it, its pictures without their descriptions.</summary>
	public static string DescribeWithoutPictureDescriptions (PropertyInfo p, Tag? tag) =>
		tag is not null && p.GetValue (tag) is IPicture[] pictures ? "pictures:" + string.Join (",", pictures.Select (picture => Describe (picture, ""))) : Describe (p, tag);

	/// <summary>Whether <paramref name="description"/>, from <see cref="Describe(object?)"/>, is a member that holds nothing.</summary>
	public static bool IsNothing (string description) => description is "<null>" or "[]" or "False" or "pictures:";

	/// <summary>
	/// Whether <paramref name="value"/>, a member's value, is a member that holds nothing: what
	/// <see cref="IsNothing(string)"/> says of its description, but for a list of empty strings, which holds its
	/// entries and is described like a list of none.
	/// </summary>
	public static bool IsNothing (object? value) => value is not string[] { Length: > 0 } && IsNothing (Describe (value));

	/// <summary>A comparable text form of a member's value; null tag reads as unset.</summary>
	public static string Describe (PropertyInfo p, Tag? tag) => Describe (tag is null ? null : p.GetValue (tag));

	/// <summary>
	/// A comparable text form of a value, the same under every culture: a number is written as the invariant culture
	/// writes it (0.5, never 0,5), so a description compares equal on every machine and with a recorded one.
	/// </summary>
	public static string Describe (object? value) => value switch {
		null => "<null>",
		string s => "\"" + s + "\"",
		string[] a => "[" + string.Join (",", a) + "]",
		IPicture[] pictures => "pictures:" + string.Join (",", pictures.Select (Describe)),
		_ => Convert.ToString (value, System.Globalization.CultureInfo.InvariantCulture) ?? "?"
	};
}
