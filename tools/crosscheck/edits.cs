#!/usr/bin/env dotnet
#:project ../../src/TagLibSharp2/TagLibSharp2.csproj
#:include ../Shared/ToolSupport.cs
#:property PublishAot=false
#:property AnalysisLevel=latest-recommended
#:property NoWarn=$(NoWarn);CA1031;CA1303;CA1305;CA1307;CA1310;CA1515;CA1812;CA1849;CA2007;CA5394;CS1591
// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

// The edit half of the external cross-check (tools/crosscheck/check.py is the other half). Every input gets the
// field edits below, each applied to a fresh read and saved through the file's own type. The inputs and the
// outputs are written under --out, with a manifest.json that names the output of each edit and the field values the
// edit set, for check.py to read with ffprobe, exiftool and mediainfo.
//
//   dotnet run tools/crosscheck/edits.cs -- --out <dir> [--lib <worktree|csproj>] [--fixtures <TagLibSharp2.Tests.dll>]
//       [--max-mb N] [<file|dir>...]
//
// Inputs are the files and directories given, or TAGLIBSHARP2_TEST_CORPUS when none are. --fixtures also takes
// the files the Kit builds in code (FormatRegistry.Built) from a built test assembly, read by reflection so this tool
// shares no code with the tests. See tools/README.md.

using System.Reflection;
using System.Text.Json;
using TagLibSharp2.Core;

var fromLibrary = ToolSupport.RunAgainstLibrary (args);
if (fromLibrary is int code)
	return code;

var options = args.ToList ();
var maxBytes = ToolSupport.Option (options, "--max-mb", 32) * 1024 * 1024;
var outDir = TakeValue (options, "--out") ?? throw new ArgumentException ("--out <dir> is required");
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

var corpusRoot = options.Count == 0 ? null : options;
var corpus = ToolSupport.MediaFiles (corpusRoot ?? [], all: false, maxBytes);
// With --fixtures and no paths, the TAGLIBSHARP2_TEST_* variables still apply: an unset corpus is simply empty.
foreach (var path in corpus)
	inputs.Add (("corpus:" + Path.GetFileName (path), path));
if (inputs.Count == 0) {
	Console.Error.WriteLine ($"no inputs: pass files or directories, set {ToolSupport.CorpusVariable}, or pass --fixtures");
	return 2;
}

// Each edit: the fields it sets (null: the field must read as absent afterwards).
var edits = new (string Name, Action<Tag> Apply, Dictionary<string, string?> Expect)[] {
	("title", t => t.Title = "Cross Title", new () { ["title"] = "Cross Title" }),
	("artist", t => t.Performers = ["Cross Artist"], new () { ["artist"] = "Cross Artist" }),
	("album", t => t.Album = "Cross Album", new () { ["album"] = "Cross Album" }),
	("track", t => t.Track = 7, new () { ["track"] = "7" }),
	("unicode", t => t.Title = "Ünïcödé – 日本語", new () { ["title"] = "Ünïcödé – 日本語" }),
	("clear", t => t.Clear (), new () { ["title"] = null, ["artist"] = null, ["album"] = null, ["track"] = null }),
};

var entries = new List<Dictionary<string, object?>> ();
var used = new HashSet<string> (StringComparer.Ordinal);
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

	foreach (var (name, apply, expect) in edits) {
		var entry = new Dictionary<string, object?> {
			["id"] = id, ["edit"] = name, ["input"] = Path.Combine (folder, "in" + extension), ["expect"] = expect,
		};
		entries.Add (entry);
		var outputPath = Path.Combine (folder, name + extension);
		try {
			var read = MediaFile.ReadFromData (original, input);
			if (read.File is not IMediaFile file || file.Tag is not { } tag) {
				entry["status"] = "skipped: " + (read.Error ?? "no tag");
				continue;
			}

			apply (tag);
			var saved = ToolSupport.Save (file, original, outputPath, null);
			(file as IDisposable)?.Dispose ();
			if (!saved.IsSuccess) {
				entry["status"] = "save refused: " + saved.Error;
				continue;
			}

			entry["status"] = "ok";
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
	var directory = Path.GetDirectoryName (Path.GetFullPath (dll))!;
	System.Runtime.Loader.AssemblyLoadContext.Default.Resolving += (context, name) => {
		var candidate = Path.Combine (directory, name.Name + ".dll");
		return File.Exists (candidate) ? context.LoadFromAssemblyPath (candidate) : null;
	};
	var assembly = Assembly.LoadFrom (dll);
	var registry = assembly.GetType ("TagLibSharp2.Tests.Kit.Contracts.FormatRegistry", throwOnError: true)!;
	var built = (System.Collections.IEnumerable)registry.GetProperty ("Built")!.GetValue (null)!;
	var result = new List<(string, string, byte[])> ();
	foreach (var fixture in built) {
		var type = fixture.GetType ();
		result.Add (((string)type.GetProperty ("Name")!.GetValue (fixture)!, (string)type.GetProperty ("Extension")!.GetValue (fixture)!, (byte[])type.GetProperty ("Bytes")!.GetValue (fixture)!));
	}

	return result;
}
