#!/usr/bin/env dotnet
#:project ../../src/TagLibSharp2/TagLibSharp2.csproj
#:include ../Shared/MediaExtensions.cs
#:include ../Shared/ToolSupport.cs
#:include ../Shared/CorpusNames.cs
#:property PublishAot=false
#:property AnalysisLevel=latest-recommended
#:property NoWarn=$(NoWarn);CA1031;CA1303;CA1305;CA1307;CA1310;CA1515;CA1812;CA1849;CA2007;CS1591
// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

// The edit half of the external cross-check (tools/crosscheck/check.cs is the other half). Every input gets the
// field edits below, each applied to a fresh read and saved through the file's own type. The inputs and the
// outputs are written under --out, with a manifest.json that names the output of each edit and the field values the
// edit set, for check.cs to read with ffprobe, exiftool, mediainfo, ffmpeg and flac.
//
//   dotnet run tools/crosscheck/edits.cs -- --out <dir> [--lib <worktree|csproj>] [--fixtures <TagLibSharp2.Tests.dll>]
//       [--max-mb N] [<file|dir>...]
//
// Inputs are the files and directories given, or TAGLIBSHARP2_TEST_CORPUS when neither paths nor --fixtures are
// passed. --fixtures takes the files the Kit builds in code (FormatRegistry.Built) from a built test assembly,
// read by reflection so this tool shares no code with the tests. See tools/README.md.

using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using TagLibSharp2.Core;

var fromLibrary = ToolSupport.RunAgainstLibrary (args);
if (fromLibrary is int code)
	return code;

var options = args.ToList ();
var maxBytes = ToolSupport.Option (options, "--max-mb", 32) * 1024 * 1024;
var outDir = Path.GetFullPath (TakeValue (options, "--out") ?? throw new ArgumentException ("--out <dir> is required"));
var fixturesDll = TakeValue (options, "--fixtures");

Directory.CreateDirectory (outDir);
var inputs = new List<(string Id, string Path)> ();
if (fixturesDll is not null) {
	var fixtureDir = Path.Combine (outDir, "fixtures");
	Directory.CreateDirectory (fixtureDir);
	foreach (var (name, extension, bytes) in BuiltFixtures (fixturesDll)) {
		var path = Path.Combine (fixtureDir, name + extension);
		File.WriteAllBytes (path, bytes);
		inputs.Add (("fixture:" + name, path));
	}
}

// When --fixtures is given with no paths, run only the built fixtures rather than also pulling in the
// environment corpus. The id is the path under the root, the same name FormatRegistry gives the file, so
// two files that share a name do not share an allowlist key.
var corpus = options.Count > 0 || fixturesDll is null ? CorpusFiles (options, maxBytes) : [];
var corpusIds = CorpusNames.Paths (corpus);
var seenIds = new HashSet<string> (StringComparer.Ordinal);
for (var i = 0; i < corpus.Count; i++) {
	var id = "corpus:" + corpusIds[i];
	if (seenIds.Add (id))
		inputs.Add ((id, corpus[i].Path));
}
if (inputs.Count == 0) {
	Console.Error.WriteLine ($"no inputs: pass files or directories, set {ToolSupport.CorpusVariable}, or pass --fixtures");
	return 2;
}

// Each edit: the fields it sets (null: the field must read as absent afterwards). An edit with a second step is saved
// after the first step; that saved file is then read afresh, given the second step and saved over itself. The output
// is the second save, which must hold what both steps set.
var edits = new (string Name, Action<Tag> Apply, Action<Tag>? Then, Dictionary<string, string?> Expect)[] {
	("title", t => t.Title = "Cross Title", null, new () { ["title"] = "Cross Title" }),
	("artist", t => t.Performers = ["Cross Artist"], null, new () { ["artist"] = "Cross Artist" }),
	("album", t => t.Album = "Cross Album", null, new () { ["album"] = "Cross Album" }),
	("track", t => t.Track = 7, null, new () { ["track"] = "7" }),
	("unicode", t => t.Title = "Ünïcödé – 日本語", null, new () { ["title"] = "Ünïcödé – 日本語" }),
	("clear", t => t.Clear (), null, new () { ["title"] = null, ["artist"] = null, ["album"] = null, ["track"] = null }),
	("second", t => t.Title = "Cross Title", t => t.Performers = ["Cross Artist"], new () { ["title"] = "Cross Title", ["artist"] = "Cross Artist" }),
};

var entries = new List<Dictionary<string, object?>> ();
var used = new HashSet<string> (StringComparer.OrdinalIgnoreCase);
foreach (var (id, input) in inputs) {
	var stem = new string ($"{Path.GetFileName (Path.GetDirectoryName (input))}_{Path.GetFileNameWithoutExtension (input)}"
		.Select (c => char.IsLetterOrDigit (c) || c is '.' or '-' ? c : '_').ToArray ());
	while (!used.Add (stem))
		stem += "_";
	var extension = Path.GetExtension (input);
	var folder = Path.Combine (outDir, "out", stem);
	Directory.CreateDirectory (folder);
	var original = File.ReadAllBytes (input);
	File.WriteAllBytes (Path.Combine (folder, "in" + extension), original);

	foreach (var (name, apply, then, expect) in edits) {
		var entry = new Dictionary<string, object?> {
			["id"] = id, ["edit"] = name, ["input"] = Path.Combine (folder, "in" + extension), ["expect"] = expect,
		};
		entries.Add (entry);
		var outputPath = Path.Combine (folder, name + extension);
		try {
			var status = SaveEdit (original, input, apply, outputPath);
			if (status == "ok" && then is not null)
				status = SaveEdit (File.ReadAllBytes (outputPath), outputPath, then, outputPath);
			entry["status"] = status;
			if (status == "ok")
				entry["output"] = outputPath;
		} catch (Exception ex) {
			entry["status"] = $"save threw: {ex.GetType ().Name}: {ex.Message}";
		}
	}
}

File.WriteAllText (Path.Combine (outDir, "manifest.json"), JsonSerializer.Serialize (entries, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
Console.WriteLine ($"inputs={inputs.Count} edits={entries.Count} saved={entries.Count (e => (string?)e["status"] == "ok")} out={outDir}");
foreach (var entry in entries.Where (e => (string?)e["status"] is string s && s != "ok" && !s.StartsWith ("skipped", StringComparison.Ordinal)))
	Console.WriteLine ($"{entry["id"]}\t{entry["edit"]}\t{entry["status"]}");
return 0;

// Reads source (the bytes of the file at sourcePath) afresh, applies the edit to its tag and saves to outputPath
// through the file's own type. Returns the manifest status: "ok", or why there is no saved file.
static string SaveEdit (byte[] source, string sourcePath, Action<Tag> apply, string outputPath)
{
	var read = MediaFile.ReadFromData (source, sourcePath);
	using var disposable = read.File as IDisposable;
	if (!read.IsSuccess || read.File is not IMediaFile file)
		return "skipped: " + (read.Error ?? "read failed");
	if (file.Tag is not { } tag)
		return "skipped: no tag";

	apply (tag);
	var saved = ToolSupport.Save (file, source, outputPath, null);
	return saved.IsSuccess ? "ok" : "save refused: " + saved.Error;
}

// The roots MediaFiles would open, kept with each file so two directories that hold the same relative path
// do not share a corpus id. An empty list is the environment corpus, as MediaFiles with no paths.
static List<(string Root, string Path)> CorpusFiles (IReadOnlyList<string> given, long maxBytes)
{
	var roots = new List<string> ();
	if (given.Count > 0)
		roots.AddRange (given);
	else {
		var corpus = Environment.GetEnvironmentVariable (ToolSupport.CorpusVariable);
		if (!string.IsNullOrEmpty (corpus))
			roots.AddRange (corpus.Split (Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries));
		foreach (System.Collections.DictionaryEntry variable in Environment.GetEnvironmentVariables ()) {
			if (variable.Key is string key && key.StartsWith ("TAGLIBSHARP2_TEST_", StringComparison.Ordinal)
				&& key != ToolSupport.CorpusVariable && variable.Value is string value && File.Exists (value))
				roots.Add (value);
		}
	}

	var files = new List<(string Root, string Path)> ();
	foreach (var root in roots) {
		foreach (var path in ToolSupport.MediaFiles ([root], all: false, maxBytes))
			files.Add ((root, path));
	}

	return files;
}

static string? TakeValue (List<string> args, string name)
{
	var at = args.IndexOf (name);
	if (at < 0)
		return null;
	if (at + 1 >= args.Count)
		throw new ArgumentException ($"{name} needs a value");
	var value = args[at + 1];
	args.RemoveRange (at, 2);
	return value;
}

// FormatRegistry.Built of a built test assembly: (Name, Extension, Bytes) of each fixture, by reflection.
static List<(string Name, string Extension, byte[] Bytes)> BuiltFixtures (string dll)
{
	// The test assembly's TagLibSharp2 is the one beside it. The default context already holds --lib's copy, and
	// LoadFrom would build the fixtures with that copy.
	var directory = Path.GetDirectoryName (Path.GetFullPath (dll))!;
	var assembly = new FixtureLoadContext (directory).LoadFromAssemblyPath (Path.GetFullPath (dll));
	var registry = assembly.GetType ("TagLibSharp2.Tests.Kit.Contracts.FormatRegistry", throwOnError: true)!;
	var built = (System.Collections.IEnumerable)registry.GetProperty ("Built")!.GetValue (null)!;
	var result = new List<(string, string, byte[])> ();
	foreach (var fixture in built) {
		var type = fixture.GetType ();
		result.Add (((string)type.GetProperty ("Name")!.GetValue (fixture)!, (string)type.GetProperty ("Extension")!.GetValue (fixture)!, (byte[])type.GetProperty ("Bytes")!.GetValue (fixture)!));
	}

	return result;
}

// Resolves the test assembly's references from its own directory, never from the default context's TagLibSharp2.
sealed class FixtureLoadContext (string directory) : AssemblyLoadContext
{
	protected override Assembly? Load (AssemblyName name)
	{
		if (name.Name is null)
			return null;
		var candidate = Path.Combine (directory, name.Name + ".dll");
		return File.Exists (candidate) ? LoadFromAssemblyPath (candidate) : null;
	}
}
