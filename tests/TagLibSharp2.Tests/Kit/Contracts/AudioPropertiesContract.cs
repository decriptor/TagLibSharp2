// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;

namespace TagLibSharp2.Tests.Kit.Contracts;

/// <summary>
/// A tag edit does not change what a file says about its audio: its duration, bitrate, sample rate, bits per sample,
/// channel count and codec read the same before and after the edit is saved. Each built fixture with a tag takes a long
/// title, two pictures and a Clear, saved on a save entry that rotates with the edit; both sides are path reads.
/// </summary>
[TestClass]
[TestCategory ("Contract")]
public sealed class AudioPropertiesContract
{
	/// <summary>The edits: one that grows the tag, one that adds picture bytes, one that empties it.</summary>
	public static readonly string[] Edits = ["title-long", "pictures-two", "clear"];

	public static IEnumerable<object[]> Rows ()
	{
		var place = 0;
		foreach (var fixture in FormatRegistry.Built.Where (fixture => fixture.FileType is not null && fixture.Peek (file => file.Tag is not null))) {
			var saves = SaveEntry.All.Where (save => save.IsOn (fixture.FileType!)).ToList ();
			foreach (var edit in Edits)
				yield return [fixture.Name, edit, saves[place++ % saves.Count].Name];
		}
	}

	[ContractTestMethod]
	[DynamicData (nameof (Rows))]
	[KnownFailure (285, "ape|ape.bare|mpc|mpc.bare|mpc.sv7|oga|oga.headers|opus|opus.chained|opus.empty|wv|wv.bare|wv.riff", Listed = "AudioProperties.285", Expect = "Bitrate: ",
		Why = "AudioProperties.Bitrate changes with the size of the tag")]
	[KnownFailure (269, "aac|dff|dsf|mp3.v23|mp3.v24|mp3.v24+v1|mpg", "clear", Expect = KnownIssues.Frameless, Why = KnownIssues.FramelessWhy)]
	[KnownFailure (298, "opus.chained", Expect = KnownIssues.ChainMerged, Why = KnownIssues.ChainMergedWhy)]
	[KnownFailure (299, KnownIssues.HeaderOnlyOgg, Expect = KnownIssues.EosLost, Why = KnownIssues.EosLostWhy)]
	public void TagEdit_LeavesTheAudioPropertiesAsTheyWere (string fixtureName, string editName, string saveName)
	{
		var fixture = FormatRegistry.Named (fixtureName);
		var save = SaveEntry.Named (saveName);
		var (file, files) = fixture.Open (ReadEntry.PathRead);
		using (file) {
			var before = Describe (file.AudioProperties);
			Edit.Named (fixture.FileType!, editName).Apply (file);

			var problems = new List<string> ();
			var result = save.Save (file, fixture.SourcePath, files, outputProblems: problems);
			if (result is not { IsSuccess: true })
				problems.Add ("the save failed: " + result?.Error);
			else if (MediaFile.Read (save.Destination (fixture.SourcePath), files) is { IsSuccess: true, File: IMediaFile reread }) {
				using (reread) {
					var after = Describe (reread.AudioProperties);
					problems.AddRange (before.Keys.Where (key => before[key] != after[key]).Select (key => $"{key}: {before[key]} before the edit, {after[key]} after"));
				}
			} else
				problems.Add ("the saved file does not read back");
			ContractRows.AssertNone (problems, $"{fixtureName}, {editName} saved on {saveName}");
		}
	}

	static Dictionary<string, string> Describe (IMediaProperties? properties) => new (StringComparer.Ordinal) {
		["Duration"] = properties?.Duration.ToString () ?? "none",
		["Bitrate"] = properties?.Bitrate.ToString (System.Globalization.CultureInfo.InvariantCulture) ?? "none",
		["SampleRate"] = properties?.SampleRate.ToString (System.Globalization.CultureInfo.InvariantCulture) ?? "none",
		["BitsPerSample"] = properties?.BitsPerSample.ToString (System.Globalization.CultureInfo.InvariantCulture) ?? "none",
		["Channels"] = properties?.Channels.ToString (System.Globalization.CultureInfo.InvariantCulture) ?? "none",
		["Codec"] = properties?.Codec ?? "none",
	};
}
