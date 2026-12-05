// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

namespace TagLibSharp2.Tests.Kit.Contracts;

/// <summary>
/// The built rows a <see cref="KnownFailureAttribute"/> with <see cref="KnownFailureAttribute.Listed"/> covers, by list
/// name: each row's arguments joined by spaces, one row per line. A list holds exactly the built rows that fail for its
/// issue, so a row that passes today is never hidden by the issue, and a row that is fixed fails until its line goes.
/// When a contract's rows change, a list is regenerated from a run of the contract with no known failure applied.
/// </summary>
public static class KnownFailureRows
{
	static readonly Dictionary<string, HashSet<string>> ByName = [];

	static KnownFailureRows ()
	{
		Add ("ReadBack.263.271", """
			aac Id3v2Tag.v3 inplace path ascii
			aac Id3v2Tag.v3 inplace-async async-path unicode
			aac Id3v2Tag.v3 path format-path ascii
			aac Id3v2Tag.v3 path-async format-async-path unicode
			aac Id3v2Tag.v3 path-other path ascii
			aac Id3v2Tag.v3 span async-path unicode
			aac Id3v2Tag.v3 span-async stream ascii
			aac.ape Id3v2Tag.v3 inplace path ascii
			aac.ape Id3v2Tag.v3 inplace-async async-path unicode
			aac.ape Id3v2Tag.v3 path format-path ascii
			aac.ape Id3v2Tag.v3 path-async format-async-path unicode
			aac.ape Id3v2Tag.v3 path-other path ascii
			aac.ape Id3v2Tag.v3 span async-path unicode
			aac.ape Id3v2Tag.v3 span-async stream ascii
			aac.bare Id3v2Tag.v3 inplace format-async-path unicode
			aac.bare Id3v2Tag.v3 inplace-async path ascii
			aac.bare Id3v2Tag.v3 path async-path unicode
			aac.bare Id3v2Tag.v3 path-async format-path ascii
			aac.bare Id3v2Tag.v3 path-other format-async-path unicode
			aac.bare Id3v2Tag.v3 span path ascii
			aac.bare Id3v2Tag.v3 span-async async-path unicode
			aif Id3v2Tag.v3 inplace async-path unicode
			aif Id3v2Tag.v3 inplace-async format-path ascii
			aif Id3v2Tag.v3 path data unicode
			aif Id3v2Tag.v3 path-async format-path ascii
			aif Id3v2Tag.v3 path-other format-async-path unicode
			aif.id3 Id3v2Tag.v3 inplace format-path ascii
			aif.id3 Id3v2Tag.v3 inplace-async format-async-path unicode
			aif.id3 Id3v2Tag.v3 path format-path ascii
			aif.id3 Id3v2Tag.v3 path-async format-async-path unicode
			aif.id3 Id3v2Tag.v3 path-other path ascii
			avi Id3v2Tag.v3 inplace async-path unicode
			avi Id3v2Tag.v3 inplace-async format-path ascii
			avi Id3v2Tag.v3 path format-async-path unicode
			avi Id3v2Tag.v3 path-async path ascii
			avi Id3v2Tag.v3 path-other async-path unicode
			avi Id3v2Tag.v3 span format-path ascii
			avi Id3v2Tag.v3 span-async format-async-path unicode
			dff Id3v2Tag.v3 inplace format-path ascii
			dff Id3v2Tag.v3 inplace-async format-async-path unicode
			dff Id3v2Tag.v3 path format-path ascii
			dff Id3v2Tag.v3 path-async format-async-path unicode
			dff Id3v2Tag.v3 path-other path ascii
			dff Id3v2Tag.v3 span format-async-path unicode
			dff Id3v2Tag.v3 span-async path ascii
			dff.bare Id3v2Tag.v3 inplace async-path unicode
			dff.bare Id3v2Tag.v3 inplace-async format-path ascii
			dff.bare Id3v2Tag.v3 path data unicode
			dff.bare Id3v2Tag.v3 path-async format-path ascii
			dff.bare Id3v2Tag.v3 path-other format-async-path unicode
			dff.bare Id3v2Tag.v3 span format-path ascii
			dff.bare Id3v2Tag.v3 span-async format-async-path unicode
			dsf Id3v2Tag.v3 inplace format-path ascii
			dsf Id3v2Tag.v3 inplace-async format-async-path unicode
			dsf Id3v2Tag.v3 path path ascii
			dsf Id3v2Tag.v3 path-async async-path unicode
			dsf Id3v2Tag.v3 path-other format-path ascii
			dsf Id3v2Tag.v3 span format-async-path unicode
			dsf Id3v2Tag.v3 span-async path ascii
			dsf.bare Id3v2Tag.v3 inplace async-path unicode
			dsf.bare Id3v2Tag.v3 inplace-async format-path ascii
			dsf.bare Id3v2Tag.v3 path format-async-path unicode
			dsf.bare Id3v2Tag.v3 path-async path ascii
			dsf.bare Id3v2Tag.v3 path-other async-path unicode
			dsf.bare Id3v2Tag.v3 span format-path ascii
			dsf.bare Id3v2Tag.v3 span-async format-async-path unicode
			mp3.bare Id3v2Tag.v3 inplace format-path ascii
			mp3.bare Id3v2Tag.v3 inplace-async format-async-path unicode
			mp3.bare Id3v2Tag.v3 path path ascii
			mp3.bare Id3v2Tag.v3 path-async async-path unicode
			mp3.bare Id3v2Tag.v3 path-other format-path ascii
			mp3.bare Id3v2Tag.v3 span format-async-path unicode
			mp3.bare Id3v2Tag.v3 span-async path ascii
			mp3.v1 Id3v2Tag.v3 inplace format-async-path unicode
			mp3.v1 Id3v2Tag.v3 inplace-async path ascii
			mp3.v1 Id3v2Tag.v3 path async-path unicode
			mp3.v1 Id3v2Tag.v3 path-async format-path ascii
			mp3.v1 Id3v2Tag.v3 path-other format-async-path unicode
			mp3.v1 Id3v2Tag.v3 span path ascii
			mp3.v1 Id3v2Tag.v3 span-async async-path unicode
			mp3.v23 Id3v2Tag inplace format-path ascii
			mp3.v23 Id3v2Tag inplace-async format-async-path unicode
			mp3.v23 Id3v2Tag path path ascii
			mp3.v23 Id3v2Tag path-async async-path unicode
			mp3.v23 Id3v2Tag path-other format-path ascii
			mp3.v23 Id3v2Tag span format-async-path unicode
			mp3.v23 Id3v2Tag span-async path ascii
			mp3.v23 Id3v2Tag.v3 inplace format-async-path unicode
			mp3.v23 Id3v2Tag.v3 inplace-async path ascii
			mp3.v23 Id3v2Tag.v3 path async-path unicode
			mp3.v23 Id3v2Tag.v3 path-async format-path ascii
			mp3.v23 Id3v2Tag.v3 path-other format-async-path unicode
			mp3.v23 Id3v2Tag.v3 span path ascii
			mp3.v23 Id3v2Tag.v3 span-async async-path unicode
			mp3.v23 view inplace path ascii
			mp3.v23 view inplace-async async-path unicode
			mp3.v23 view path format-path ascii
			mp3.v23 view path-async format-async-path unicode
			mp3.v23 view path-other path ascii
			mp3.v23 view span data unicode
			mp3.v23 view span-async format-path ascii
			mp3.v24 Id3v2Tag.v3 inplace format-async-path unicode
			mp3.v24 Id3v2Tag.v3 inplace-async path ascii
			mp3.v24 Id3v2Tag.v3 path async-path unicode
			mp3.v24 Id3v2Tag.v3 path-async format-path ascii
			mp3.v24 Id3v2Tag.v3 path-other format-async-path unicode
			mp3.v24 Id3v2Tag.v3 span path ascii
			mp3.v24 Id3v2Tag.v3 span-async async-path unicode
			mp3.v24+v1 Id3v2Tag.v3 inplace path ascii
			mp3.v24+v1 Id3v2Tag.v3 inplace-async async-path unicode
			mp3.v24+v1 Id3v2Tag.v3 path format-path ascii
			mp3.v24+v1 Id3v2Tag.v3 path-async format-async-path unicode
			mp3.v24+v1 Id3v2Tag.v3 path-other path ascii
			mp3.v24+v1 Id3v2Tag.v3 span async-path unicode
			mp3.v24+v1 Id3v2Tag.v3 span-async stream ascii
			mpg Id3v2Tag.v3 inplace format-async-path unicode
			mpg Id3v2Tag.v3 inplace-async path ascii
			mpg Id3v2Tag.v3 path async-path unicode
			mpg Id3v2Tag.v3 path-async format-path ascii
			mpg Id3v2Tag.v3 path-other format-async-path unicode
			mpg Id3v2Tag.v3 span path ascii
			mpg Id3v2Tag.v3 span-async async-path unicode
			mpg.bare Id3v2Tag.v3 inplace format-path ascii
			mpg.bare Id3v2Tag.v3 inplace-async format-async-path unicode
			mpg.bare Id3v2Tag.v3 path path ascii
			mpg.bare Id3v2Tag.v3 path-async async-path unicode
			mpg.bare Id3v2Tag.v3 path-other format-path ascii
			mpg.bare Id3v2Tag.v3 span format-async-path unicode
			mpg.bare Id3v2Tag.v3 span-async path ascii
			wav Id3v2Tag.v3 inplace async-path unicode
			wav Id3v2Tag.v3 inplace-async format-path ascii
			wav Id3v2Tag.v3 path data unicode
			wav Id3v2Tag.v3 path-async format-path ascii
			wav Id3v2Tag.v3 path-other format-async-path unicode
			wav.id3v23 Id3v2Tag inplace async-path unicode
			wav.id3v23 Id3v2Tag inplace-async format-path ascii
			wav.id3v23 Id3v2Tag path data unicode
			wav.id3v23 Id3v2Tag path-async format-path ascii
			wav.id3v23 Id3v2Tag path-other format-async-path unicode
			wav.id3v23 Id3v2Tag.v3 inplace format-path ascii
			wav.id3v23 Id3v2Tag.v3 inplace-async format-async-path unicode
			wav.id3v23 Id3v2Tag.v3 path format-path ascii
			wav.id3v23 Id3v2Tag.v3 path-async format-async-path unicode
			wav.id3v23 Id3v2Tag.v3 path-other path ascii
			wav.id3v23 view inplace path ascii
			wav.id3v23 view inplace-async async-path unicode
			wav.id3v23 view path noseek ascii
			wav.id3v23 view path-async data unicode
			wav.id3v23 view path-other format-path ascii
			wav.info Id3v2Tag.v3 inplace async-path unicode
			wav.info Id3v2Tag.v3 inplace-async format-path ascii
			wav.info Id3v2Tag.v3 path data unicode
			wav.info Id3v2Tag.v3 path-async format-path ascii
			wav.info Id3v2Tag.v3 path-other format-async-path unicode
			""");
		Add ("TwoValues.263.271", """
			aac Id3v2Tag.v3
			aac.ape Id3v2Tag.v3
			aac.bare Id3v2Tag.v3
			aif Id3v2Tag.v3
			aif.id3 Id3v2Tag.v3
			avi Id3v2Tag.v3
			dff Id3v2Tag.v3
			dff.bare Id3v2Tag.v3
			dsf Id3v2Tag.v3
			dsf.bare Id3v2Tag.v3
			mp3.bare Id3v2Tag.v3
			mp3.v1 Id3v2Tag.v3
			mp3.v23 Id3v2Tag
			mp3.v23 Id3v2Tag.v3
			mp3.v24 Id3v2Tag.v3
			mp3.v24+v1 Id3v2Tag.v3
			mpg Id3v2Tag.v3
			mpg.bare Id3v2Tag.v3
			wav Id3v2Tag.v3
			wav.id3v23 Id3v2Tag
			wav.id3v23 Id3v2Tag.v3
			wav.id3v23 view
			wav.info Id3v2Tag.v3
			""");
	}

	/// <summary>The names of the lists.</summary>
	public static IEnumerable<string> Names => ByName.Keys;

	/// <summary>The rows of the list <paramref name="name"/>.</summary>
	public static IReadOnlyCollection<string> Rows (string name) => ByName[name];

	/// <summary>Whether the list <paramref name="name"/> holds the row <paramref name="values"/>.</summary>
	public static bool Lists (string name, IReadOnlyList<string> values) =>
		ByName.TryGetValue (name, out var rows) ? rows.Contains (string.Join (' ', values)) : throw new KeyNotFoundException ($"no known-failure row list {name}");

	static void Add (string name, string rows) =>
		ByName[name] = [.. rows.Split ('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
}
