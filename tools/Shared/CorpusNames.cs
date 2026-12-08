// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

// The corpus name shared by FormatRegistry and tools/crosscheck/edits.cs. A file is corpus: and its path
// under the root that held it. Two roots that share that path each get a prefix, the shortest trailing part
// of the root that differs, so one root keeps the relative path the known-failure patterns already match.

static class CorpusNames
{
	static readonly char[] PathSeparators = [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar];
	/// <summary>
	/// The path under <c>corpus:</c> for each input, in order. One name per input, so a caller can index it. A file
	/// reached through two roots gets the same name both times, from the first root. A prefix that would match some
	/// other file's path is prefixed again until every distinct file has its own name.
	/// </summary>
	public static List<string> Paths (IReadOnlyList<(string Root, string Path)> files)
	{
		var full = new string[files.Count];
		var root = new string[files.Count];
		var first = new Dictionary<string, int> (StringComparer.Ordinal);
		for (var i = 0; i < files.Count; i++) {
			full[i] = Path.GetFullPath (files[i].Path);
			root[i] = Path.TrimEndingDirectorySeparator (Path.GetFullPath (files[i].Root));
			first.TryAdd (full[i], i);
		}

		var distinct = first.Values.Order ().ToList ();
		var assigned = new Dictionary<int, string> ();
		foreach (var index in distinct)
			assigned[index] = Relative (root[index], full[index]);

		// A prefix can land on a path some other root already uses. Prefix those together until the names differ.
		for (var round = 0; round < 64; round++) {
			var byName = new Dictionary<string, List<int>> (StringComparer.Ordinal);
			foreach (var index in distinct) {
				if (!byName.TryGetValue (assigned[index], out var indexes))
					byName[assigned[index]] = indexes = [];
				indexes.Add (index);
			}

			var collided = false;
			foreach (var indexes in byName.Values) {
				if (indexes.Count == 1)
					continue;
				collided = true;
				var roots = indexes.Select (index => root[index]).ToList ();
				// Two files under one root share a root mark, so prepending it leaves them one name. Mark each file
				// by the shortest trailing part of its own path that the others do not share.
				var sameRoot = roots.Distinct (StringComparer.Ordinal).Count () < indexes.Count;
				var paths = indexes.Select (index => full[index]).ToList ();
				foreach (var index in indexes)
					assigned[index] = Mark (sameRoot ? full[index] : root[index], sameRoot ? paths : roots) + "/" + assigned[index];
			}

			if (!collided)
				break;
		}

		var result = new string[files.Count];
		for (var i = 0; i < files.Count; i++)
			result[i] = assigned[first[full[i]]];
		return [.. result];
	}

	static string Relative (string fullRoot, string path)
	{
		if (StringComparer.Ordinal.Equals (fullRoot, path) || (File.Exists (fullRoot) && !Directory.Exists (fullRoot)))
			return Path.GetFileName (path).Replace ('\\', '/');
		return Path.GetRelativePath (fullRoot, path).Replace ('\\', '/');
	}

	// The shortest trailing part of path that no other path in group shares.
	static string Mark (string path, List<string> group)
	{
		var parts = path.Split (PathSeparators, StringSplitOptions.RemoveEmptyEntries);
		var others = new List<string[]> (group.Count);
		foreach (var other in group) {
			if (!StringComparer.Ordinal.Equals (other, path))
				others.Add (other.Split (PathSeparators, StringSplitOptions.RemoveEmptyEntries));
		}

		for (var take = 1; take <= parts.Length; take++) {
			var mark = string.Join ('/', parts[^take..]);
			var unique = true;
			foreach (var otherParts in others) {
				var otherMark = take >= otherParts.Length ? string.Join ('/', otherParts) : string.Join ('/', otherParts[^take..]);
				if (StringComparer.Ordinal.Equals (otherMark, mark)) {
					unique = false;
					break;
				}
			}

			if (unique)
				return mark;
		}

		return path.Replace ('\\', '/');
	}
}
