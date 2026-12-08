// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

// The read half of the external cross-check, shared by tools/crosscheck/check.cs and TagLibSharp2.Tests.
// Uses only the .NET BCL — never references TagLibSharp2 — so the cross-check stays a black box.

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

static class CrossCheck
{
	public const int TimeoutExitCode = 124;

	public static readonly string[] AllTools = ["ffprobe", "exiftool", "mediainfo", "ffmpeg", "flac"];
	public static readonly string[] ReaderTools = ["ffprobe", "exiftool", "mediainfo"];

	static readonly HashSet<string> IgnoredGroups = new (StringComparer.Ordinal) { "ExifTool", "System", "File", "Composite" };

	static readonly Dictionary<string, HashSet<string>> ExifToolKeys = new (StringComparer.Ordinal) {
		["title"] = new (StringComparer.Ordinal) { "Title" },
		["artist"] = new (StringComparer.Ordinal) { "Artist", "Author" },
		["album"] = new (StringComparer.Ordinal) { "Album", "AlbumTitle" },
		["track"] = new (StringComparer.Ordinal) { "Track", "TrackNumber", "PartNumber" },
	};

	static readonly Dictionary<string, HashSet<string>> FfprobeKeys = new (StringComparer.Ordinal) {
		["title"] = new (StringComparer.OrdinalIgnoreCase) { "title" },
		["artist"] = new (StringComparer.OrdinalIgnoreCase) { "artist", "author" },
		["album"] = new (StringComparer.OrdinalIgnoreCase) { "album" },
		["track"] = new (StringComparer.OrdinalIgnoreCase) { "track" },
	};

	static readonly Dictionary<string, string[]> MediaInfoKeys = new (StringComparer.Ordinal) {
		["title"] = ["Title"],
		["artist"] = ["Performer", "Album_Performer"],
		["album"] = ["Album"],
		["track"] = ["Track_Position"],
	};

	static readonly string[] FfmpegVersionArgs = ["-version"];

	static readonly (string Tool, string[] Args)[] VersionChecks = [
		("exiftool", ["-ver"]),
		("mediainfo", ["--Version"]),
		("flac", ["--version"]),
	];

	static readonly ConcurrentDictionary<string, Regex> GlobCache = new (StringComparer.Ordinal);

	static readonly Regex LeadingTrackNumber = new (@"^\s*0*(\d+)", RegexOptions.CultureInvariant);

	public sealed record ManifestEntry (
		string Id,
		string Edit,
		string Status,
		string? Input,
		string? Output,
		IReadOnlyDictionary<string, string?> Expect);

	public sealed record ProbeOutcome<T> (bool TimedOut, T? Value)
	{
		public static ProbeOutcome<T> Timeout () => new (true, default);
		public static ProbeOutcome<T> Ok (T? value) => new (false, value);
	}

	public sealed record InputBaseline (
		Dictionary<string, Dictionary<string, List<string>>?> Values,
		List<string> ExifProblems,
		string? AudioHash,
		bool IsFlac,
		bool? FlacOk,
		List<(string Tool, string Side)> Timeouts);

	public sealed record Observed (
		ManifestEntry Entry,
		Dictionary<string, (Dictionary<string, List<string>>? Before, Dictionary<string, List<string>>? After)> Values,
		(List<string> Before, List<string> After) ExifProblems,
		(string? Before, string? After) Audio,
		(bool Before, bool After)? Flac,
		List<(string Tool, string Side)> Timeouts);

	public sealed class AllowlistEntry (string pattern, string reason)
	{
		readonly Regex _regex = CompileGlob (pattern);

		public string Pattern { get; } = pattern;
		public string Reason { get; } = reason;
		public int Hits { get; set; }

		public bool Matches (string value) => _regex.IsMatch (value);
	}

	public sealed class ToolRuntime
	{
		public Func<string, string?> Which { get; init; } = FindOnPath;
		public Func<string, IReadOnlyList<string>, int, (int ExitCode, string Stdout, string Stderr)> Run { get; init; } = RunProcess;
		public Func<string, ProbeOutcome<Dictionary<string, List<string>>>>? ProbeFfprobe { get; init; }
		public Func<string, ProbeOutcome<JsonElement>>? ProbeExifTool { get; init; }
		public Func<string, ProbeOutcome<Dictionary<string, List<string>>>>? ProbeMediaInfo { get; init; }
		public Func<string, ProbeOutcome<string>>? ProbeAudioHash { get; init; }
		public Func<string, ProbeOutcome<bool>>? ProbeFlacTest { get; init; }

		public ProbeOutcome<Dictionary<string, List<string>>> Ffprobe (string path) =>
			ProbeFfprobe is not null ? ProbeFfprobe (path) : RunFfprobe (path, Run);

		public ProbeOutcome<JsonElement> ExifTool (string path) =>
			ProbeExifTool is not null ? ProbeExifTool (path) : RunExifTool (path, Run);

		public ProbeOutcome<Dictionary<string, List<string>>> MediaInfo (string path) =>
			ProbeMediaInfo is not null ? ProbeMediaInfo (path) : RunMediaInfo (path, Run);

		public ProbeOutcome<string> AudioHash (string path) =>
			ProbeAudioHash is not null ? ProbeAudioHash (path) : RunAudioHash (path, Run);

		public ProbeOutcome<bool> FlacTest (string path) =>
			ProbeFlacTest is not null ? ProbeFlacTest (path) : RunFlacTest (path, Run);
	}

	public static string VersionLine (string tool, string stdout)
	{
		var lines = stdout.Split (['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
			.Select (line => line.Trim ())
			.Where (line => line.Length > 0)
			.ToList ();
		if (lines.Count == 0)
			return "unknown";
		return tool == "mediainfo" ? lines[^1] : lines[0];
	}

	public static string? FindOnPath (string tool)
	{
		var pathEnv = Environment.GetEnvironmentVariable ("PATH");
		if (string.IsNullOrEmpty (pathEnv))
			return null;
		var extensions = OperatingSystem.IsWindows ()
			? (Environment.GetEnvironmentVariable ("PATHEXT") ?? ".EXE;.CMD;.BAT").Split (';', StringSplitOptions.RemoveEmptyEntries)
			: [""];
		foreach (var rawDir in pathEnv.Split (Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)) {
			var dir = rawDir.Trim ().Trim ('"');
			if (dir.Length == 0)
				continue;
			foreach (var ext in extensions) {
				var candidate = Path.Combine (dir, tool + ext);
				if (File.Exists (candidate))
					return candidate;
			}
		}

		return null;
	}

	public static (int ExitCode, string Stdout, string Stderr) RunProcess (string fileName, IReadOnlyList<string> arguments, int timeoutMs = 120_000)
	{
		using var process = new Process ();
		process.StartInfo = new ProcessStartInfo {
			FileName = fileName,
			UseShellExecute = false,
			RedirectStandardInput = true,
			RedirectStandardOutput = true,
			RedirectStandardError = true,
			StandardOutputEncoding = Encoding.UTF8,
			StandardErrorEncoding = Encoding.UTF8,
		};
		foreach (var arg in arguments)
			process.StartInfo.ArgumentList.Add (arg);
		process.Start ();
		process.StandardInput.Close ();
		var stdoutTask = process.StandardOutput.ReadToEndAsync ();
		var stderrTask = process.StandardError.ReadToEndAsync ();
		if (!process.WaitForExit (timeoutMs)) {
			try {
				process.Kill (entireProcessTree: true);
			} catch (InvalidOperationException) {
			} catch (System.ComponentModel.Win32Exception) {
			}
			process.WaitForExit (5_000);
			return (TimeoutExitCode, "", "timeout");
		}

		process.WaitForExit ();
		return (process.ExitCode, stdoutTask.GetAwaiter ().GetResult (), stderrTask.GetAwaiter ().GetResult ());
	}

	public static string Normalize (string value) => value.Normalize (NormalizationForm.FormC).Trim ();

	public static string? TrackNumber (string value)
	{
		var match = LeadingTrackNumber.Match (value);
		return match.Success ? match.Groups[1].Value : null;
	}

	public static Dictionary<string, List<string>> EmptyFields () => new (StringComparer.Ordinal) {
		["title"] = [],
		["artist"] = [],
		["album"] = [],
		["track"] = [],
	};

	public static ProbeOutcome<Dictionary<string, List<string>>> RunFfprobe (
		string path,
		Func<string, IReadOnlyList<string>, int, (int ExitCode, string Stdout, string Stderr)> run)
	{
		var (code, stdout, _) = run ("ffprobe", ["-v", "error", "-show_entries", "format_tags:stream_tags", "-of", "json", path], 120_000);
		if (code == TimeoutExitCode)
			return ProbeOutcome<Dictionary<string, List<string>>>.Timeout ();
		if (code != 0)
			return ProbeOutcome<Dictionary<string, List<string>>>.Ok (null);
		try {
			using var doc = JsonDocument.Parse (stdout);
			return ProbeOutcome<Dictionary<string, List<string>>>.Ok (ParseFfprobeFields (doc.RootElement));
		} catch (JsonException) {
			return ProbeOutcome<Dictionary<string, List<string>>>.Ok (null);
		}
	}

	public static Dictionary<string, List<string>> ParseFfprobeFields (JsonElement root)
	{
		var found = EmptyFields ();
		var layers = new List<JsonElement> ();
		if (root.ValueKind == JsonValueKind.Object
			&& root.TryGetProperty ("format", out var format) && format.ValueKind == JsonValueKind.Object
			&& format.TryGetProperty ("tags", out var formatTags) && formatTags.ValueKind == JsonValueKind.Object) {
			layers.Add (formatTags);
		}
		if (root.ValueKind == JsonValueKind.Object
			&& root.TryGetProperty ("streams", out var streams) && streams.ValueKind == JsonValueKind.Array) {
			foreach (var stream in streams.EnumerateArray ()) {
				if (stream.ValueKind == JsonValueKind.Object
					&& stream.TryGetProperty ("tags", out var streamTags) && streamTags.ValueKind == JsonValueKind.Object) {
					layers.Add (streamTags);
				}
			}
		}

		foreach (var tags in layers) {
			foreach (var prop in tags.EnumerateObject ()) {
				foreach (var (field, wanted) in FfprobeKeys) {
					if (wanted.Contains (prop.Name))
						found[field].Add (JsonScalar (prop.Value));
				}
			}
		}

		return found;
	}

	public static ProbeOutcome<JsonElement> RunExifTool (
		string path,
		Func<string, IReadOnlyList<string>, int, (int ExitCode, string Stdout, string Stderr)> run)
	{
		// -G4 gives each duplicate tag its own key. -G1 alone keeps one Warning and one same-group tag.
		var (code, stdout, _) = run ("exiftool", ["-j", "-a", "-G1:4", "-Warning", "-Error", "-Validate", "-all", path], 120_000);
		if (code == TimeoutExitCode)
			return ProbeOutcome<JsonElement>.Timeout ();
		try {
			using var doc = JsonDocument.Parse (stdout);
			if (doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength () > 0)
				return ProbeOutcome<JsonElement>.Ok (doc.RootElement[0].Clone ());
		} catch (JsonException) {
		}

		return ProbeOutcome<JsonElement>.Ok (default);
	}

	public static Dictionary<string, List<string>>? ParseExifToolFields (JsonElement info)
	{
		if (info.ValueKind != JsonValueKind.Object)
			return null;
		if (info.TryGetProperty ("ExifTool:Error", out _))
			return null;
		if (info.TryGetProperty ("ExifTool:Warning", out _) && !info.TryGetProperty ("File:FileType", out _))
			return null;

		var found = EmptyFields ();
		foreach (var prop in info.EnumerateObject ()) {
			var colon = prop.Name.LastIndexOf (':');
			var group = colon >= 0 ? prop.Name[..colon] : "";
			var tail = colon >= 0 ? prop.Name[(colon + 1)..] : prop.Name;
			var firstColon = group.IndexOf (':');
			var family = firstColon >= 0 ? group[..firstColon] : group;
			if (IgnoredGroups.Contains (family))
				continue;
			// Track1:TrackNumber is the Matroska TrackEntry index, not a metadata track number.
			if (tail == "TrackNumber" && family.StartsWith ("Track", StringComparison.Ordinal) && IsAsciiDigits (family.AsSpan (5)))
				continue;
			foreach (var (field, keys) in ExifToolKeys) {
				if (!keys.Contains (tail))
					continue;
				if (prop.Value.ValueKind == JsonValueKind.Array) {
					foreach (var item in prop.Value.EnumerateArray ())
						found[field].Add (JsonScalar (item));
				} else {
					found[field].Add (JsonScalar (prop.Value));
				}
			}
		}

		return found;
	}

	public static ProbeOutcome<Dictionary<string, List<string>>> RunMediaInfo (
		string path,
		Func<string, IReadOnlyList<string>, int, (int ExitCode, string Stdout, string Stderr)> run)
	{
		var (code, stdout, _) = run ("mediainfo", ["--Output=JSON", path], 120_000);
		if (code == TimeoutExitCode)
			return ProbeOutcome<Dictionary<string, List<string>>>.Timeout ();
		try {
			using var doc = JsonDocument.Parse (stdout);
			return ProbeOutcome<Dictionary<string, List<string>>>.Ok (ParseMediaInfoFields (doc.RootElement));
		} catch (JsonException) {
			return ProbeOutcome<Dictionary<string, List<string>>>.Ok (null);
		}
	}

	public static Dictionary<string, List<string>>? ParseMediaInfoFields (JsonElement root)
	{
		if (root.ValueKind != JsonValueKind.Object
			|| !root.TryGetProperty ("media", out var media) || media.ValueKind != JsonValueKind.Object
			|| !media.TryGetProperty ("track", out var tracks) || tracks.ValueKind != JsonValueKind.Array) {
			return null;
		}

		JsonElement? general = null;
		foreach (var track in tracks.EnumerateArray ()) {
			if (track.ValueKind == JsonValueKind.Object
				&& track.TryGetProperty ("@type", out var typeProp) && typeProp.ValueKind == JsonValueKind.String
				&& typeProp.GetString () == "General") {
				general = track;
				break;
			}
		}

		if (general is null || !general.Value.TryGetProperty ("Format", out _))
			return null;

		var found = EmptyFields ();
		foreach (var (field, keys) in MediaInfoKeys) {
			foreach (var key in keys) {
				if (general.Value.TryGetProperty (key, out var val))
					found[field].Add (JsonScalar (val));
			}
		}

		return found;
	}

	public static List<string> ParseExifToolProblems (JsonElement info)
	{
		var problems = new List<string> ();
		if (info.ValueKind != JsonValueKind.Object)
			return problems;
		foreach (var prop in info.EnumerateObject ()) {
			var colon = prop.Name.LastIndexOf (':');
			var tail = colon >= 0 ? prop.Name[(colon + 1)..] : prop.Name;
			if (tail is not ("Warning" or "Error"))
				continue;
			if (prop.Value.ValueKind == JsonValueKind.Array) {
				foreach (var item in prop.Value.EnumerateArray ())
					problems.Add ($"{tail}: {JsonScalar (item)}");
			} else {
				problems.Add ($"{tail}: {JsonScalar (prop.Value)}");
			}
		}

		return problems;
	}

	public static ProbeOutcome<string> RunAudioHash (
		string path,
		Func<string, IReadOnlyList<string>, int, (int ExitCode, string Stdout, string Stderr)> run)
	{
		var (code, stdout, _) = run ("ffmpeg", ["-nostdin", "-v", "error", "-i", path, "-map", "0:a", "-f", "hash", "-"], 120_000);
		if (code == TimeoutExitCode)
			return ProbeOutcome<string>.Timeout ();
		var trimmed = stdout.Trim ();
		return ProbeOutcome<string>.Ok (code == 0 && trimmed.StartsWith ("SHA256=", StringComparison.Ordinal) ? trimmed : null);
	}

	public static ProbeOutcome<bool> RunFlacTest (
		string path,
		Func<string, IReadOnlyList<string>, int, (int ExitCode, string Stdout, string Stderr)> run)
	{
		var (code, _, _) = run ("flac", ["-t", "-s", path], 120_000);
		return code == TimeoutExitCode ? ProbeOutcome<bool>.Timeout () : ProbeOutcome<bool>.Ok (code == 0);
	}

	public static bool IsFlac (string path)
	{
		Span<byte> header = stackalloc byte[4];
		using var stream = File.OpenRead (path);
		return stream.ReadAtLeast (header, 4, throwOnEndOfStream: false) == 4 && header.SequenceEqual ("fLaC"u8);
	}

	public static (string Kind, string Detail)? FieldFinding (string field, string? expected, IReadOnlyList<string> observed)
	{
		var values = observed.Select (Normalize).ToList ();
		if (expected is null) {
			// A cleared track is absent or a bare zero. "0/12", "A1" and "Track 7" are still a track.
			var stale = values.Where (v => v.Length > 0 && !(field == "track" && IsAllZeros (v))).ToList ();
			return stale.Count > 0 ? ("stale", $"expected none, read [{string.Join (", ", stale.Select (Quote))}]") : null;
		}

		var expectedTrack = field == "track" ? TrackNumber (expected) ?? Normalize (expected) : null;
		var match = field == "track"
			? values.Any (v => TrackNumber (v) == expectedTrack)
			: values.Any (v => v == Normalize (expected));
		if (match)
			return null;
		return values.Count == 0
			? ("missing", "read nothing")
			: ("wrong", $"expected {Quote (expected)}, read [{string.Join (", ", values.Select (Quote))}]");
	}

	public static InputBaseline ProbeInput (string inputPath, IReadOnlySet<string> tools, ToolRuntime runtime)
	{
		var isFlac = tools.Contains ("flac") && IsFlac (inputPath);
		var (values, exifProblems, audio, flacOk, timeouts) = ProbeFile (inputPath, "input", tools, runtime, checkAudio: true, checkFlac: isFlac);
		return new InputBaseline (values, exifProblems, audio, isFlac, flacOk, timeouts);
	}

	public static Observed Observe (ManifestEntry entry, IReadOnlySet<string> tools, ToolRuntime runtime, InputBaseline? baseline = null)
	{
		var inputPath = entry.Input!;
		var outputPath = entry.Output!;
		var baseProbe = baseline ?? ProbeInput (inputPath, tools, runtime);
		var (afterValues, exifAfter, audioAfter, flacAfter, afterTimeouts) = ProbeFile (
			outputPath,
			"output",
			tools,
			runtime,
			checkAudio: baseProbe.AudioHash is not null,
			checkFlac: baseProbe.FlacOk == true);

		var timeouts = new List<(string Tool, string Side)> (baseProbe.Timeouts.Count + afterTimeouts.Count);
		timeouts.AddRange (baseProbe.Timeouts);
		timeouts.AddRange (afterTimeouts);

		var values = new Dictionary<string, (Dictionary<string, List<string>>? Before, Dictionary<string, List<string>>? After)> (StringComparer.Ordinal);
		foreach (var (tool, after) in afterValues)
			values[tool] = (baseProbe.Values.GetValueOrDefault (tool), after);

		// A FLAC input whose save drops the fLaC marker is still checked: flac -t fails on it.
		(bool Before, bool After)? flac = baseProbe.IsFlac && tools.Contains ("flac")
			? (baseProbe.FlacOk ?? false, flacAfter ?? false)
			: null;

		return new Observed (entry, values, (baseProbe.ExifProblems, exifAfter), (baseProbe.AudioHash, audioAfter), flac, timeouts);
	}

	static (
		Dictionary<string, Dictionary<string, List<string>>?> Values,
		List<string> ExifProblems,
		string? AudioHash,
		bool? FlacOk,
		List<(string Tool, string Side)> Timeouts) ProbeFile (
		string path,
		string side,
		IReadOnlySet<string> tools,
		ToolRuntime runtime,
		bool checkAudio,
		bool checkFlac)
	{
		var values = new Dictionary<string, Dictionary<string, List<string>>?> (StringComparer.Ordinal);
		var exifProblems = new List<string> ();
		string? audio = null;
		bool? flacOk = null;
		var timeouts = new List<(string Tool, string Side)> ();

		if (tools.Contains ("exiftool")) {
			var probe = runtime.ExifTool (path);
			if (probe.TimedOut) {
				timeouts.Add (("exiftool", side));
				values["exiftool"] = null;
			} else {
				values["exiftool"] = ParseExifToolFields (probe.Value);
				exifProblems = ParseExifToolProblems (probe.Value);
			}
		}

		if (tools.Contains ("ffprobe"))
			values["ffprobe"] = Unwrap (runtime.Ffprobe (path), "ffprobe", side, timeouts);

		if (tools.Contains ("mediainfo"))
			values["mediainfo"] = Unwrap (runtime.MediaInfo (path), "mediainfo", side, timeouts);

		if (checkAudio && tools.Contains ("ffmpeg"))
			audio = Unwrap (runtime.AudioHash (path), "ffmpeg", side, timeouts);

		if (checkFlac && tools.Contains ("flac")) {
			var probe = runtime.FlacTest (path);
			if (probe.TimedOut) {
				timeouts.Add (("flac", side));
				flacOk = false;
			} else {
				flacOk = probe.Value;
			}
		}

		return (values, exifProblems, audio, flacOk, timeouts);
	}

	static T? Unwrap<T> (ProbeOutcome<T> probe, string tool, string side, List<(string Tool, string Side)> timeouts)
	{
		if (probe.TimedOut) {
			timeouts.Add ((tool, side));
			return default;
		}

		return probe.Value;
	}

	public static HashSet<(string Id, string Tool)> BlindTools (IReadOnlyList<Observed> observed)
	{
		var sighted = new HashSet<(string Id, string Tool)> ();
		var timedOut = new HashSet<(string Id, string Tool)> ();
		var every = new HashSet<(string Id, string Tool)> ();
		foreach (var seen in observed) {
			foreach (var (tool, side) in seen.Timeouts) {
				if (side is "input" or "output")
					timedOut.Add ((seen.Entry.Id, tool));
			}

			foreach (var (tool, (before, after)) in seen.Values) {
				var pair = (seen.Entry.Id, tool);
				every.Add (pair);
				if (HasAnyField (before) || HasAnyField (after))
					sighted.Add (pair);
			}
		}

		every.ExceptWith (sighted);
		every.ExceptWith (timedOut);
		return every;
	}

	public static int FlacRuns (IReadOnlyList<Observed> observed) =>
		observed.Count (seen => seen.Flac is { Before: true });

	public static List<(string Key, string Detail)> Judge (Observed seen, IReadOnlySet<(string Id, string Tool)> blind)
	{
		var problems = new List<(string Key, string Detail)> ();
		var entry = seen.Entry;
		var entryKey = $"{entry.Id}|{entry.Edit}";
		var timedOut = new HashSet<(string Tool, string Side)> (seen.Timeouts);
		foreach (var (tool, side) in timedOut.OrderBy (t => t.Tool, StringComparer.Ordinal).ThenBy (t => t.Side, StringComparer.Ordinal))
			problems.Add (($"{entryKey}|{tool}|timeout|-", $"{tool} timed out on the {side} file"));

		foreach (var (tool, (before, after)) in seen.Values) {
			if (timedOut.Contains ((tool, "output")))
				continue;
			if (after is null) {
				var expectsValue = entry.Expect.Values.Any (v => v is not null);
				if (before is not null)
					problems.Add (($"{entryKey}|{tool}|unread|-", "the tool read the input but not the saved file"));
				else if (!blind.Contains ((entry.Id, tool)) && !timedOut.Contains ((tool, "input")) && expectsValue)
					problems.Add (($"{entryKey}|{tool}|unread|-", "the tool read another edit but not the saved file"));
				continue;
			}
			if (blind.Contains ((entry.Id, tool)))
				continue;
			foreach (var (field, expected) in entry.Expect) {
				if (after.TryGetValue (field, out var observedValues)
					&& FieldFinding (field, expected, observedValues) is { } found) {
					problems.Add (($"{entryKey}|{tool}|{found.Kind}|{field}", found.Detail));
				}
			}
		}

		if (!timedOut.Contains (("exiftool", "input")) && !timedOut.Contains (("exiftool", "output"))) {
			var inherited = new HashSet<string> (seen.ExifProblems.Before, StringComparer.Ordinal);
			foreach (var message in seen.ExifProblems.After.Distinct (StringComparer.Ordinal)) {
				if (!inherited.Contains (message))
					problems.Add (($"{entryKey}|exiftool|warning|{message}", message));
			}
		}

		if (seen.Audio.Before is not null && !timedOut.Contains (("ffmpeg", "output"))) {
			if (seen.Audio.After is null)
				problems.Add (($"{entryKey}|ffmpeg|audio|unreadable", "ffmpeg decodes the input's audio but not the saved file's"));
			else if (!StringComparer.Ordinal.Equals (seen.Audio.After, seen.Audio.Before))
				problems.Add (($"{entryKey}|ffmpeg|audio|changed", $"audio hash {seen.Audio.Before} became {seen.Audio.After}"));
		}

		if (seen.Flac is { Before: true, After: false } && !timedOut.Contains (("flac", "output")))
			problems.Add (($"{entryKey}|flac|test|failed", "flac -t passes on the input and fails on the saved file"));

		return problems;
	}

	public static List<(string Key, string Detail)> SaveFindings (IReadOnlyList<ManifestEntry> manifest)
	{
		var findings = new List<(string Key, string Detail)> ();
		foreach (var entry in manifest) {
			if (entry.Status == "ok") {
				if (string.IsNullOrEmpty (entry.Input) || string.IsNullOrEmpty (entry.Output))
					findings.Add (($"{entry.Id}|{entry.Edit}|save|unknown|-", "status 'ok' without input or output path"));
				continue;
			}
			var kind = entry.Status.StartsWith ("save threw", StringComparison.Ordinal) ? "threw"
				: entry.Status.StartsWith ("save refused", StringComparison.Ordinal) ? "refused"
				: entry.Status.StartsWith ("skipped:", StringComparison.Ordinal) ? (entry.Status == "skipped: no tag" ? "notag" : "skipped")
				: "unknown";
			findings.Add (($"{entry.Id}|{entry.Edit}|save|{kind}|-", string.IsNullOrEmpty (entry.Status) ? "missing status" : entry.Status));
		}

		return findings;
	}

	public static List<AllowlistEntry> LoadAllowlist (string path)
	{
		var allowlistEntries = new List<AllowlistEntry> ();
		var lines = File.ReadAllLines (path, Encoding.UTF8);
		for (var i = 0; i < lines.Length; i++) {
			var line = lines[i].TrimEnd ('\r', '\n');
			if (string.IsNullOrWhiteSpace (line) || line.StartsWith ('#'))
				continue;
			var tab = line.IndexOf ('\t');
			var reason = tab >= 0 ? line[(tab + 1)..].Trim () : "";
			if (tab < 0 || reason.Length == 0)
				throw new FormatException ($"{path}:{i + 1}: an allowlist entry needs a tab and a reason");
			allowlistEntries.Add (new AllowlistEntry (line[..tab], reason));
		}

		return allowlistEntries;
	}

	static Regex CompileGlob (string pattern)
	{
		var sb = new StringBuilder ("^");
		foreach (var ch in pattern) {
			if (ch == '*')
				sb.Append (".*");
			else if (ch == '?')
				sb.Append ('.');
			else
				sb.Append (Regex.Escape (ch.ToString ()));
		}
		sb.Append ('$');
		return new Regex (sb.ToString (), RegexOptions.CultureInvariant | RegexOptions.Singleline | RegexOptions.Compiled);
	}

	public static bool MatchesGlob (string value, string pattern) =>
		GlobCache.GetOrAdd (pattern, CompileGlob).IsMatch (value);

	public static string ResolvePath (string manifestDir, string path) =>
		Path.IsPathRooted (path) ? path : Path.Combine (manifestDir, path);

	public static List<ManifestEntry> LoadManifest (string path)
	{
		using var doc = JsonDocument.Parse (File.ReadAllText (path, Encoding.UTF8));
		var list = new List<ManifestEntry> ();
		foreach (var item in doc.RootElement.EnumerateArray ()) {
			var id = item.TryGetProperty ("id", out var idProp) ? idProp.GetString () ?? "" : "";
			var edit = item.TryGetProperty ("edit", out var editProp) ? editProp.GetString () ?? "" : "";
			var status = item.TryGetProperty ("status", out var stProp) ? stProp.GetString () ?? "" : "";
			var input = item.TryGetProperty ("input", out var inProp) && inProp.ValueKind == JsonValueKind.String ? inProp.GetString () : null;
			var output = item.TryGetProperty ("output", out var outProp) && outProp.ValueKind == JsonValueKind.String ? outProp.GetString () : null;
			var expect = new Dictionary<string, string?> (StringComparer.Ordinal);
			if (item.TryGetProperty ("expect", out var expProp) && expProp.ValueKind == JsonValueKind.Object) {
				foreach (var prop in expProp.EnumerateObject ())
					expect[prop.Name] = prop.Value.ValueKind == JsonValueKind.Null ? null : JsonScalar (prop.Value);
			}
			list.Add (new ManifestEntry (id, edit, status, input, output, expect));
		}

		return list;
	}

	sealed record CliOptions (string ManifestDir, string AllowlistPath, int Jobs, bool RequireAll);

	static CliOptions? ParseArgs (string[] args, string scriptDir, TextWriter stderr)
	{
		var allowlist = Path.Combine (scriptDir, "allowlist.tsv");
		var jobs = 4;
		var requireAll = false;
		var positional = new List<string> ();

		for (var i = 0; i < args.Length; i++) {
			var arg = args[i];
			if (arg == "--require-all") {
				requireAll = true;
			} else if (arg == "--allowlist") {
				if (i + 1 >= args.Length) {
					stderr.WriteLine ("--allowlist needs a file path");
					return null;
				}
				allowlist = args[++i];
			} else if (arg == "--jobs") {
				if (i + 1 >= args.Length || !int.TryParse (args[i + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out jobs) || jobs < 1) {
					stderr.WriteLine ("--jobs needs a positive integer");
					return null;
				}
				i++;
			} else if (arg.StartsWith ("--", StringComparison.Ordinal)) {
				stderr.WriteLine ($"unknown option: {arg}");
				return null;
			} else {
				positional.Add (arg);
			}
		}

		if (positional.Count != 1) {
			stderr.WriteLine ("usage: dotnet run tools/crosscheck/check.cs -- <out dir from edits.cs> [--allowlist FILE] [--jobs N] [--require-all]");
			return null;
		}

		return new CliOptions (Path.GetFullPath (positional[0]), allowlist, jobs, requireAll);
	}

	static void CheckDeclaredFixtures (
		IReadOnlyList<ManifestEntry> manifest,
		string scriptDir,
		List<(string Key, string Detail)> failures)
	{
		var fixtureIds = manifest
			.Select (e => e.Id)
			.Where (id => id.StartsWith ("fixture:", StringComparison.Ordinal))
			.Distinct (StringComparer.Ordinal)
			.OrderBy (id => id, StringComparer.Ordinal)
			.ToList ();
		if (fixtureIds.Count == 0)
			return;

		var declared = File.ReadAllLines (Path.Combine (scriptDir, "fixtures.txt"), Encoding.UTF8)
			.Select (line => line.Trim ())
			.Where (line => line.Length > 0 && !line.StartsWith ('#'))
			.ToHashSet (StringComparer.Ordinal);
		foreach (var id in fixtureIds) {
			if (!declared.Contains (id["fixture:".Length..]))
				failures.Add (($"{id}|-|-|undeclared|-", "a built fixture fixtures.txt does not list: run it locally and declare its findings"));
		}
	}

	public static int Run (string[] args, string scriptDir, TextWriter stdout, TextWriter stderr, ToolRuntime? runtime = null)
	{
		runtime ??= new ToolRuntime ();
		var cli = ParseArgs (args, scriptDir, stderr);
		if (cli is null)
			return 2;

		var manifestPath = Path.Combine (cli.ManifestDir, "manifest.json");
		List<ManifestEntry> manifest;
		try {
			manifest = LoadManifest (manifestPath);
		} catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException) {
			stderr.WriteLine ($"failed to load manifest {manifestPath}: {ex.Message}");
			return 1;
		}

		var tools = new HashSet<string> (AllTools.Where (t => runtime.Which (t) is not null), StringComparer.Ordinal);
		var missingTools = AllTools.Where (t => !tools.Contains (t)).OrderBy (t => t, StringComparer.Ordinal).ToList ();
		foreach (var tool in missingTools)
			stdout.WriteLine ($"# not installed, skipped: {tool}");
		if (cli.RequireAll && missingTools.Count > 0) {
			stderr.WriteLine ($"required cross-check tool(s) missing from PATH: {string.Join (", ", missingTools)}");
			return 1;
		}

		var readers = ReaderTools.Where (tools.Contains).ToHashSet (StringComparer.Ordinal);
		if (readers.Count == 0) {
			stderr.WriteLine ("no metadata readers (ffprobe, exiftool, mediainfo) are installed on PATH");
			return 1;
		}

		var ffmpegTool = tools.Contains ("ffmpeg") ? "ffmpeg" : tools.Contains ("ffprobe") ? "ffprobe" : null;
		if (ffmpegTool is not null)
			stdout.WriteLine ($"# {ffmpegTool}: {VersionLine (ffmpegTool, runtime.Run (ffmpegTool, FfmpegVersionArgs, 120_000).Stdout)}");
		foreach (var (tool, versionArgs) in VersionChecks) {
			if (tools.Contains (tool))
				stdout.WriteLine ($"# {tool}: {VersionLine (tool, runtime.Run (tool, versionArgs, 120_000).Stdout)}");
		}

		var rows = new List<ManifestEntry> ();
		foreach (var entry in manifest) {
			if (entry.Status == "ok" && !string.IsNullOrEmpty (entry.Input) && !string.IsNullOrEmpty (entry.Output)) {
				rows.Add (entry with {
					Input = ResolvePath (cli.ManifestDir, entry.Input),
					Output = ResolvePath (cli.ManifestDir, entry.Output),
				});
			}
		}

		var notSaved = manifest.Count - rows.Count;
		var unsaved = SaveFindings (manifest);
		List<AllowlistEntry> allowlistEntries;
		try {
			allowlistEntries = LoadAllowlist (cli.AllowlistPath);
		} catch (FormatException ex) {
			stderr.WriteLine (ex.Message);
			return 1;
		} catch (IOException ex) {
			stderr.WriteLine ($"failed to load allowlist {cli.AllowlistPath}: {ex.Message}");
			return 1;
		}

		var failures = new List<(string Key, string Detail)> ();
		var allowed = new List<(string Key, string Detail, string Reason)> ();
		var pending = new List<(string Key, string Detail)> (unsaved);

		CheckDeclaredFixtures (manifest, scriptDir, failures);

		var uniqueInputs = rows.Select (r => r.Input!).Distinct (StringComparer.Ordinal).OrderBy (p => p, StringComparer.Ordinal).ToList ();
		var baselines = new ConcurrentDictionary<string, InputBaseline> (StringComparer.Ordinal);
		var parallel = new ParallelOptions { MaxDegreeOfParallelism = cli.Jobs };
		Parallel.ForEach (uniqueInputs, parallel, inputPath => baselines[inputPath] = ProbeInput (inputPath, tools, runtime));

		var observed = new Observed[rows.Count];
		Parallel.For (0, rows.Count, parallel, i => observed[i] = Observe (rows[i], tools, runtime, baselines[rows[i].Input!]));

		var blind = BlindTools (observed);
		foreach (var (id, tool) in blind.OrderBy (p => p.Id, StringComparer.Ordinal).ThenBy (p => p.Tool, StringComparer.Ordinal)) {
			stdout.WriteLine ($"# {tool} reports none of the fields of {id}, or of any edit of it: fields not judged");
			pending.Add (($"{id}|-|{tool}|blind|-", $"{tool} reports none of the fields of this file or of any edit of it"));
		}

		foreach (var id in observed.Select (s => s.Entry.Id).Distinct (StringComparer.Ordinal).OrderBy (id => id, StringComparer.Ordinal)) {
			if (readers.All (tool => blind.Contains ((id, tool)))) {
				var key = $"{id}|-|reader|none|-";
				Classify (key, "no reader reports a field", allowlistEntries, allowed, failures, "no installed reader reports any field of this file or of its edits");
			}
		}

		foreach (var (key, detail) in pending)
			Classify (key, detail, allowlistEntries, allowed, failures);
		foreach (var seen in observed) {
			foreach (var (key, detail) in Judge (seen, blind))
				Classify (key, detail, allowlistEntries, allowed, failures);
		}

		foreach (var (key, detail, reason) in allowed)
			stdout.WriteLine ($"ALLOWED\t{key}\t{detail}\t{reason}");
		foreach (var (key, detail) in failures)
			stdout.WriteLine ($"FAIL\t{key}\t{detail}");
		foreach (var entry in allowlistEntries) {
			if (entry.Hits == 0)
				stdout.WriteLine ($"# allowlist entry matched nothing: {entry.Pattern}");
		}

		var audioCount = observed.Count (s => s.Audio.Before is not null);
		var flacCount = FlacRuns (observed);
		stdout.WriteLine ($"# audio hashes compared: {audioCount}; flac -t run on {flacCount} outputs");
		stdout.WriteLine ($"checked={rows.Count} not-saved={notSaved} allowed={allowed.Count} failures={failures.Count}");
		return failures.Count > 0 ? 1 : 0;
	}

	static void Classify (
		string key,
		string detail,
		IReadOnlyList<AllowlistEntry> allowlistEntries,
		List<(string Key, string Detail, string Reason)> allowed,
		List<(string Key, string Detail)> failures,
		string? failureDetail = null)
	{
		var hit = allowlistEntries.FirstOrDefault (e => e.Matches (key));
		if (hit is not null) {
			hit.Hits++;
			allowed.Add ((key, detail, hit.Reason));
		} else {
			failures.Add ((key, failureDetail ?? detail));
		}
	}

	static bool HasAnyField (Dictionary<string, List<string>>? fields) =>
		fields is not null && fields.Values.Any (v => v.Count > 0);

	static bool IsAllZeros (string value)
	{
		if (value.Length == 0)
			return false;
		foreach (var ch in value) {
			if (ch != '0')
				return false;
		}
		return true;
	}

	static bool IsAsciiDigits (ReadOnlySpan<char> text)
	{
		if (text.IsEmpty)
			return false;
		foreach (var ch in text) {
			if (ch is < '0' or > '9')
				return false;
		}
		return true;
	}

	static string JsonScalar (JsonElement value) =>
		value.ValueKind == JsonValueKind.String ? value.GetString () ?? "" : value.ToString ();

	static string Quote (string value) => "'" + value.Replace ("'", "\\'", StringComparison.Ordinal) + "'";
}
