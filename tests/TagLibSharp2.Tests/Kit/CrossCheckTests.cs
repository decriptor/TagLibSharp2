// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Text;
using System.Text.Json;

namespace TagLibSharp2.Tests.Kit;

/// <summary>
/// Unit tests for <c>tools/crosscheck/CrossCheck.cs</c> (<c>check.cs</c>).
/// </summary>
[TestClass]
[TestCategory ("Kit")]
public sealed class CrossCheckTests
{
	static readonly string[] ExpectedBothTitles = ["Cross Title", "Old Title"];
	static readonly string[] ExpectedCrossTitle = ["Cross Title"];

	static string ScriptDir => Path.Combine (Docs.DocSamples.Root, "tools", "crosscheck");

	static Dictionary<string, List<string>> Fields (string? title = null, string? artist = null, string? album = null, string? track = null)
	{
		var found = CrossCheck.EmptyFields ();
		if (title is not null)
			found["title"].Add (title);
		if (artist is not null)
			found["artist"].Add (artist);
		if (album is not null)
			found["album"].Add (album);
		if (track is not null)
			found["track"].Add (track);
		return found;
	}

	static CrossCheck.Observed Seen (
		Dictionary<string, List<string>>? before,
		Dictionary<string, List<string>>? after,
		Dictionary<string, string?> expect,
		List<(string Tool, string Side)>? timeouts = null) =>
		new (
			new CrossCheck.ManifestEntry ("fixture:wv.bare", "title", "ok", "in", "out", expect),
			new Dictionary<string, (Dictionary<string, List<string>>?, Dictionary<string, List<string>>?)> (StringComparer.Ordinal) { ["ffprobe"] = (before, after) },
			([], []),
			(null, null),
			null,
			timeouts ?? []);

	static (int Code, string Stdout, string Stderr) RunMain (string manifestJson, string allowlist, CrossCheck.ToolRuntime? runtime = null, params string[] extraArgs)
	{
		var directory = Directory.CreateTempSubdirectory ("tls-crosscheck-test-");
		try {
			File.WriteAllText (Path.Combine (directory.FullName, "manifest.json"), manifestJson, Encoding.UTF8);
			var allowPath = Path.Combine (directory.FullName, "allow.tsv");
			File.WriteAllText (allowPath, allowlist, Encoding.UTF8);
			using var stdout = new StringWriter ();
			using var stderr = new StringWriter ();
			runtime ??= new CrossCheck.ToolRuntime {
				Which = tool => tool == "ffprobe" ? "/usr/bin/ffprobe" : null,
				Run = (_, _, _) => (0, "", ""),
			};
			string[] args = [directory.FullName, "--allowlist", allowPath, .. extraArgs];
			var code = CrossCheck.Run (args, ScriptDir, stdout, stderr, runtime);
			return (code, stdout.ToString (), stderr.ToString ());
		} finally {
			directory.Delete (recursive: true);
		}
	}

	[TestMethod]
	public void FfprobeFields_KeepsBothFormatAndStreamTitles ()
	{
		using var doc = JsonDocument.Parse ("""
			{
				"format": { "tags": { "title": "Cross Title" } },
				"streams": [{ "tags": { "title": "Old Title" } }]
			}
			""");
		var fields = CrossCheck.ParseFfprobeFields (doc.RootElement);

		CollectionAssert.AreEqual (ExpectedBothTitles, fields["title"]);
		Assert.IsNull (CrossCheck.FieldFinding ("title", "Cross Title", fields["title"]));
	}

	[TestMethod]
	public void SkippedInput_FailsTheRun ()
	{
		var (code, _, _) = RunMain ("""[{"id":"corpus:bare","edit":"title","status":"skipped: no tag"}]""", "# none\n");
		Assert.AreEqual (1, code);
	}

	[TestMethod]
	public void ReadError_StillFailsWhenMissingTagIsAllowed ()
	{
		var (code, _, _) = RunMain (
			"""[{"id":"corpus:bare","edit":"title","status":"skipped: not a media file"}]""",
			"corpus:*|*|save|notag|-\tthe fixture has no tag to edit\n");
		Assert.AreEqual (1, code);
	}

	[TestMethod]
	public void AllowlistedMissingTag_DoesNotFail ()
	{
		var (code, _, _) = RunMain (
			"""[{"id":"corpus:bare","edit":"title","status":"skipped: no tag"}]""",
			"corpus:bare|title|save|notag|-\tthe fixture has no tag to edit\n");
		Assert.AreEqual (0, code);
	}

	[TestMethod]
	public void SavedValue_IsJudgedWhenInputCouldNotBeRead ()
	{
		var problems = CrossCheck.Judge (Seen (null, Fields (title: "Wrong"), new () { ["title"] = "Cross Title" }), new HashSet<(string, string)> ());
		Assert.IsTrue (problems.Any (p => p.Key.EndsWith ("|ffprobe|wrong|title", StringComparison.Ordinal)));
	}

	[TestMethod]
	public void MatchingSavedValue_PassesWhenInputCouldNotBeRead ()
	{
		var problems = CrossCheck.Judge (Seen (null, Fields (title: "Cross Title"), new () { ["title"] = "Cross Title" }), new HashSet<(string, string)> ());
		Assert.IsEmpty (problems);
	}

	[TestMethod]
	public void BlindTool_ThatReadsNeitherFile_IsNotUnread ()
	{
		var problems = CrossCheck.Judge (
			Seen (null, null, new () { ["title"] = "Cross Title" }),
			new HashSet<(string, string)> { ("fixture:wv.bare", "ffprobe") });
		Assert.IsEmpty (problems);
	}

	[TestMethod]
	public void SightedTool_ThatMissesOneEdit_IsUnread ()
	{
		var problems = CrossCheck.Judge (Seen (null, null, new () { ["title"] = "Cross Title" }), new HashSet<(string, string)> ());
		Assert.IsTrue (problems.Any (p => p.Key.Contains ("|ffprobe|unread|", StringComparison.Ordinal)));
	}

	[TestMethod]
	public void FlacInputThatFails_IsNotCountedAsACheck ()
	{
		CrossCheck.Observed Row ((bool, bool)? flac) =>
			new (new CrossCheck.ManifestEntry ("fixture:flac", "title", "ok", "in", "out", new Dictionary<string, string?> ()),
				new Dictionary<string, (Dictionary<string, List<string>>?, Dictionary<string, List<string>>?)> (),
				([], []), (null, null), flac, []);

		Assert.AreEqual (1, CrossCheck.FlacRuns ([Row ((false, false)), Row ((true, false)), Row (null)]));
	}

	[TestMethod]
	public void Clear_ThatNeitherReadingHas_IsNotUnread ()
	{
		var problems = CrossCheck.Judge (Seen (null, null, new () { ["title"] = null, ["artist"] = null }), new HashSet<(string, string)> ());
		Assert.IsEmpty (problems);
	}

	[TestMethod]
	public void ToolThatLosesAFileItCouldRead_IsUnread ()
	{
		var problems = CrossCheck.Judge (Seen (Fields (), null, new () { ["title"] = "Cross Title" }), new HashSet<(string, string)> ());
		Assert.IsTrue (problems.Any (p => p.Key.Contains ("|ffprobe|unread|", StringComparison.Ordinal)));
	}

	[TestMethod]
	public void Clear_KeepsTrackThatIsNotABareZero ()
	{
		foreach (var stale in new[] { "A1", "/12", "Track 7", "0/12", "0 of 12" }) {
			var found = CrossCheck.FieldFinding ("track", null, [stale]);
			Assert.IsNotNull (found, stale);
			Assert.AreEqual ("stale", found.Value.Kind, stale);
		}
		Assert.IsNull (CrossCheck.FieldFinding ("track", null, ["0"]));
		Assert.IsNull (CrossCheck.FieldFinding ("track", null, ["00"]));
		Assert.IsNull (CrossCheck.FieldFinding ("track", null, ["", "  "]));
	}

	[TestMethod]
	public void MatroskaTrackIndex_IsNotATrackTag ()
	{
		using var doc = JsonDocument.Parse ("""
			{
				"File:FileType": "MKV",
				"Track1:TrackNumber": 1,
				"Tags:Title": "Cross Title"
			}
			""");
		var fields = CrossCheck.ParseExifToolFields (doc.RootElement);
		Assert.IsNotNull (fields);
		Assert.IsEmpty (fields["track"]);
		CollectionAssert.AreEqual (ExpectedCrossTitle, fields["title"]);
	}

	[TestMethod]
	public void VersionLine_UsesLastLineForMediaInfo_AndReportsEmpty ()
	{
		Assert.AreEqual ("MediaInfoLib - v26.10", CrossCheck.VersionLine ("mediainfo", "MediaInfo Command line, \nMediaInfoLib - v26.10\n"));
		Assert.AreEqual ("ffmpeg version 9.1", CrossCheck.VersionLine ("ffmpeg", "ffmpeg version 9.1\n"));
		Assert.AreEqual ("unknown", CrossCheck.VersionLine ("ffmpeg", ""));
	}

	[TestMethod]
	public void FlacWhoseOutputLostItsMarker_IsStillChecked ()
	{
		var directory = Directory.CreateTempSubdirectory ("tls-crosscheck-flac-");
		try {
			var source = Path.Combine (directory.FullName, "in.flac");
			var saved = Path.Combine (directory.FullName, "out.dat");
			File.WriteAllBytes (source, [.. "fLaC"u8, 0, 0, 0, 0, 0, 0, 0, 0]);
			File.WriteAllBytes (saved, [.. "XXXX"u8, 0, 0, 0, 0, 0, 0, 0, 0]);

			var calls = new List<string> ();
			var runtime = new CrossCheck.ToolRuntime {
				ProbeFlacTest = path => {
					calls.Add (path);
					return CrossCheck.ProbeOutcome<bool>.Ok (path == source);
				},
			};
			var seen = CrossCheck.Observe (
				new CrossCheck.ManifestEntry ("fixture:flac", "title", "ok", source, saved, new Dictionary<string, string?> ()),
				new HashSet<string> (StringComparer.Ordinal) { "flac" },
				runtime);

			Assert.AreEqual ((true, false), seen.Flac);
			CollectionAssert.Contains (calls, saved);
			var problems = CrossCheck.Judge (seen, new HashSet<(string, string)> ());
			Assert.IsTrue (problems.Any (p => p.Key.EndsWith ("|flac|test|failed", StringComparison.Ordinal)));
		} finally {
			directory.Delete (recursive: true);
		}
	}

	[TestMethod]
	public void ExifToolWarningWithoutFileType_IsUnreadableEvenWithSystemKeys ()
	{
		using var doc = JsonDocument.Parse ("""
			{
				"SourceFile": "x.bin",
				"ExifTool:ExifToolVersion": 13.55,
				"ExifTool:Validate": "0 1 0",
				"ExifTool:Warning": "Unknown file type",
				"System:FileName": "x.bin",
				"System:Directory": "/tmp",
				"System:FileSize": "12 bytes",
				"System:FilePermissions": "-rw-r--r--",
				"System:FileModifyDate": "2026:01:01 00:00:00+00:00"
			}
			""");
		Assert.IsNull (CrossCheck.ParseExifToolFields (doc.RootElement));
	}

	[TestMethod]
	public void UnrecognizedManifestStatus_FailsInsteadOfDropping ()
	{
		var (code, stdout, _) = RunMain ("""[{"id":"corpus:bare","edit":"title","status":"unexpected"}]""", "# none\n");
		Assert.AreEqual (1, code);
		Assert.Contains ("|save|unknown|-", stdout);
	}

	[TestMethod]
	public void ToolTimeout_IsReportedAsAFailure ()
	{
		var seen = Seen (Fields (title: "Old"), null, new () { ["title"] = "Cross Title" }, [("ffmpeg", "input"), ("ffprobe", "output")]);
		var problems = CrossCheck.Judge (seen, new HashSet<(string, string)> ());
		Assert.IsTrue (problems.Any (p => p.Key.EndsWith ("|ffmpeg|timeout|-", StringComparison.Ordinal)));
		Assert.IsTrue (problems.Any (p => p.Key.EndsWith ("|ffprobe|timeout|-", StringComparison.Ordinal)));
		Assert.IsFalse (problems.Any (p => p.Key.EndsWith ("|ffprobe|unread|-", StringComparison.Ordinal)));
	}

	[TestMethod]
	public void MissingReaders_AndRequireAll_Fail ()
	{
		var none = new CrossCheck.ToolRuntime { Which = _ => null };
		var (codeNone, _, errNone) = RunMain ("[]", "# none\n", none);
		Assert.AreEqual (1, codeNone);
		Assert.Contains ("no metadata readers", errNone);

		var oneOnly = new CrossCheck.ToolRuntime { Which = tool => tool == "ffprobe" ? "/usr/bin/ffprobe" : null };
		var (codeReq, _, errReq) = RunMain ("[]", "# none\n", oneOnly, "--require-all");
		Assert.AreEqual (1, codeReq);
		Assert.Contains ("missing from PATH", errReq);
	}

	[TestMethod]
	public void SharedInput_IsProbedOnce_AndRelativePathsResolveToManifestDir ()
	{
		var directory = Directory.CreateTempSubdirectory ("tls-crosscheck-cache-");
		try {
			var source = Path.Combine (directory.FullName, "in.mp3");
			var out1 = Path.Combine (directory.FullName, "title.mp3");
			var out2 = Path.Combine (directory.FullName, "artist.mp3");
			File.WriteAllBytes (source, "ID3"u8.ToArray ());
			File.WriteAllBytes (out1, "ID3"u8.ToArray ());
			File.WriteAllBytes (out2, "ID3"u8.ToArray ());

			File.WriteAllText (Path.Combine (directory.FullName, "manifest.json"), """
				[
					{"id":"corpus:a.mp3","edit":"title","status":"ok","input":"in.mp3","output":"title.mp3","expect":{"title":"T"}},
					{"id":"corpus:a.mp3","edit":"artist","status":"ok","input":"in.mp3","output":"artist.mp3","expect":{"artist":"A"}}
				]
				""", Encoding.UTF8);
			var allowPath = Path.Combine (directory.FullName, "allow.tsv");
			File.WriteAllText (allowPath, "# none\n", Encoding.UTF8);

			var calls = new List<string> ();
			var runtime = new CrossCheck.ToolRuntime {
				Which = tool => tool == "ffprobe" ? "/usr/bin/ffprobe" : null,
				Run = (_, _, _) => (0, "", ""),
				ProbeFfprobe = path => {
					calls.Add (path);
					if (path == source)
						return CrossCheck.ProbeOutcome<Dictionary<string, List<string>>>.Ok (Fields (title: "Old"));
					if (path == out1)
						return CrossCheck.ProbeOutcome<Dictionary<string, List<string>>>.Ok (Fields (title: "T"));
					return CrossCheck.ProbeOutcome<Dictionary<string, List<string>>>.Ok (Fields (artist: "A"));
				},
			};
			using var stdout = new StringWriter ();
			using var stderr = new StringWriter ();
			var code = CrossCheck.Run ([directory.FullName, "--allowlist", allowPath, "--jobs", "1"], ScriptDir, stdout, stderr, runtime);

			Assert.AreEqual (0, code, stdout.ToString () + stderr.ToString ());
			Assert.AreEqual (1, calls.Count (p => p == source));
			Assert.AreEqual (1, calls.Count (p => p == out1));
			Assert.AreEqual (1, calls.Count (p => p == out2));
		} finally {
			directory.Delete (recursive: true);
		}
	}

	[TestMethod]
	public void EditsTool_BuiltFixturesReflectionContract_StaysInSync ()
	{
		// tools/crosscheck/edits.cs loads TagLibSharp2.Tests.dll by reflection without sharing test code.
		// Pin the exact type and property names it reflects so a rename fails in PR CI instead of during a local cross-check run.
		var assembly = typeof (CrossCheckTests).Assembly;
		var registry = assembly.GetType ("TagLibSharp2.Tests.Kit.Contracts.FormatRegistry", throwOnError: true)!;
		var builtProp = registry.GetProperty ("Built");
		Assert.IsNotNull (builtProp);
		var built = (System.Collections.IEnumerable)builtProp.GetValue (null)!;
		var count = 0;
		foreach (var fixture in built) {
			var type = fixture.GetType ();
			Assert.IsInstanceOfType<string> (type.GetProperty ("Name")?.GetValue (fixture));
			Assert.IsInstanceOfType<string> (type.GetProperty ("Extension")?.GetValue (fixture));
			Assert.IsInstanceOfType<byte[]> (type.GetProperty ("Bytes")?.GetValue (fixture));
			count++;
		}

		Assert.IsGreaterThan (0, count);
	}

	[TestMethod]
	public void ResolvePath_PrefersManifestDirOverCurrentDirectory ()
	{
		var existingInCwd = Path.GetFileName (Directory.EnumerateFiles (Directory.GetCurrentDirectory ()).First ());
		Assert.IsTrue (File.Exists (existingInCwd));
		var manifestDir = Path.Combine (Path.GetTempPath (), "tls-crosscheck-manifest");

		Assert.AreEqual (Path.Combine (manifestDir, existingInCwd), CrossCheck.ResolvePath (manifestDir, existingInCwd));
		var rooted = Path.Combine (manifestDir, "in.mp3");
		Assert.AreEqual (rooted, CrossCheck.ResolvePath (manifestDir, rooted));
	}

	[TestMethod]
	public void ExifProblems_SkippedWhenExifToolTimesOut_AndDeduplicated ()
	{
		var entry = new CrossCheck.ManifestEntry ("corpus:a.mp3", "title", "ok", "in", "out", new Dictionary<string, string?> ());
		var emptyValues = new Dictionary<string, (Dictionary<string, List<string>>?, Dictionary<string, List<string>>?)> (StringComparer.Ordinal);
		var noBlind = new HashSet<(string, string)> ();

		var inputTimedOut = new CrossCheck.Observed (entry, emptyValues, ([], ["Warning: late"]), (null, null), null, [("exiftool", "input")]);
		var inputProblems = CrossCheck.Judge (inputTimedOut, noBlind);
		Assert.IsTrue (inputProblems.Any (p => p.Key.EndsWith ("|exiftool|timeout|-", StringComparison.Ordinal)));
		Assert.IsFalse (inputProblems.Any (p => p.Key.Contains ("|exiftool|warning|", StringComparison.Ordinal)));

		var outputTimedOut = new CrossCheck.Observed (entry, emptyValues, ([], ["Warning: late"]), (null, null), null, [("exiftool", "output")]);
		var outputProblems = CrossCheck.Judge (outputTimedOut, noBlind);
		Assert.IsTrue (outputProblems.Any (p => p.Key.EndsWith ("|exiftool|timeout|-", StringComparison.Ordinal)));
		Assert.IsFalse (outputProblems.Any (p => p.Key.Contains ("|exiftool|warning|", StringComparison.Ordinal)));

		var duplicateWarnings = new CrossCheck.Observed (entry, emptyValues, ([], ["Warning: dup", "Warning: dup"]), (null, null), null, []);
		var dupProblems = CrossCheck.Judge (duplicateWarnings, noBlind);
		Assert.AreEqual (1, dupProblems.Count (p => p.Key.EndsWith ("|exiftool|warning|Warning: dup", StringComparison.Ordinal)));
	}

	[TestMethod]
	public void TimedOutTool_IsNotClassifiedAsBlind ()
	{
		var timedOutInput = Seen (null, null, new () { ["title"] = "T" }, [("ffprobe", "input")]);
		var timedOutOutput = Seen (null, null, new () { ["title"] = "T" }, [("ffprobe", "output")]);
		Assert.IsEmpty (CrossCheck.BlindTools ([timedOutInput]));
		Assert.IsEmpty (CrossCheck.BlindTools ([timedOutOutput]));

		var runtime = new CrossCheck.ToolRuntime {
			Which = tool => tool == "ffprobe" ? "/usr/bin/ffprobe" : null,
			Run = (_, _, _) => (0, "", ""),
			ProbeFfprobe = _ => CrossCheck.ProbeOutcome<Dictionary<string, List<string>>>.Timeout (),
		};
		var (code, stdout, _) = RunMain (
			"""[{"id":"corpus:a.mp3","edit":"title","status":"ok","input":"in.mp3","output":"out.mp3","expect":{"title":"T"}}]""",
			"# none\n",
			runtime);

		Assert.AreEqual (1, code);
		Assert.Contains ("|ffprobe|timeout|-", stdout);
		Assert.IsFalse (stdout.Contains ("|ffprobe|blind|-", StringComparison.Ordinal));
		Assert.IsFalse (stdout.Contains ("|reader|none|-", StringComparison.Ordinal));
	}

	[TestMethod]
	public void AllReadersBlind_EmitsFiveSegmentReaderNoneKey ()
	{
		var runtime = new CrossCheck.ToolRuntime {
			Which = tool => tool == "ffprobe" ? "/usr/bin/ffprobe" : null,
			Run = (_, _, _) => (0, "", ""),
			ProbeFfprobe = _ => CrossCheck.ProbeOutcome<Dictionary<string, List<string>>>.Ok (Fields ()),
		};
		const string manifest = """[{"id":"corpus:a.mp3","edit":"title","status":"ok","input":"in.mp3","output":"out.mp3","expect":{"title":"T"}}]""";

		var (failCode, failOut, _) = RunMain (manifest, "# none\n", runtime);
		Assert.AreEqual (1, failCode);
		Assert.Contains ("FAIL\tcorpus:a.mp3|-|reader|none|-", failOut);

		const string allowlist = "corpus:a.mp3|-|ffprobe|blind|-\tstub\ncorpus:a.mp3|-|reader|none|-\tstub\n";
		var (passCode, passOut, _) = RunMain (manifest, allowlist, runtime);
		Assert.AreEqual (0, passCode, passOut);
		Assert.Contains ("ALLOWED\tcorpus:a.mp3|-|reader|none|-", passOut);
	}

	[TestMethod]
	public void UnknownOption_MissingManifest_AndMalformedOkRow_FailCleanly ()
	{
		var (optCode, _, optErr) = RunMain ("[]", "# none\n", extraArgs: "--unknown-flag");
		Assert.AreEqual (2, optCode);
		Assert.Contains ("unknown option", optErr);

		var missingDir = Path.Combine (Path.GetTempPath (), "tls-crosscheck-missing-" + Guid.NewGuid ().ToString ("N"));
		using var stdout = new StringWriter ();
		using var stderr = new StringWriter ();
		var missingCode = CrossCheck.Run ([missingDir], ScriptDir, stdout, stderr);
		Assert.AreEqual (1, missingCode);
		Assert.Contains ("failed to load manifest", stderr.ToString ());

		var (badOkCode, badOkOut, _) = RunMain ("""[{"id":"corpus:a.mp3","edit":"title","status":"ok","input":"in.mp3"}]""", "# none\n");
		Assert.AreEqual (1, badOkCode);
		Assert.Contains ("|save|unknown|-", badOkOut);

		Assert.IsNull (CrossCheck.FieldFinding ("track", "07", ["7/12"]));
	}
}
