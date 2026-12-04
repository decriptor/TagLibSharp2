// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Diagnostics.CodeAnalysis;

namespace TagLibSharp2.Core;

/// <summary>
/// Values by key in the order a save writes them: the order they were read in, a replaced value in the place of the
/// value it replaces, and a new value after the others, in the order added. A tag whose format sets no order (APEv2
/// items, #238) keeps the order it was read in, so a save from the object that saved before writes what a fresh read
/// of that save writes, and a save with no edit writes the values as they were.
/// </summary>
/// <remarks>
/// A lookup, a replacement and a removal take constant time; <see cref="InOrder"/> sorts by place, so any number of
/// edits and one render take O(n log n) in the values a file holds. The places come from a counter, not from the keys,
/// so no choice of keys makes the work grow faster.
/// </remarks>
/// <param name="comparer">How keys compare.</param>
/// <param name="capacity">The number of values to allocate room for.</param>
internal sealed class OrderedMap<TValue> (IEqualityComparer<string> comparer, int capacity = 0)
{
	readonly Dictionary<string, (TValue Value, long Place)> _entries = new (capacity, comparer);

	// The place of the next new value. Places only grow, so a new value always goes after every value there is.
	long _next;

	public int Count => _entries.Count;

	public bool ContainsKey (string key) => _entries.ContainsKey (key);

	public bool TryGetValue (string key, [MaybeNullWhen (false)] out TValue value)
	{
		if (_entries.TryGetValue (key, out var entry)) {
			value = entry.Value;
			return true;
		}

		value = default;
		return false;
	}

	/// <summary>Stores <paramref name="value"/> under <paramref name="key"/>: in the place of the value it replaces, else last.</summary>
	public void Set (string key, TValue value) =>
		_entries[key] = (value, _entries.TryGetValue (key, out var entry) ? entry.Place : _next++);

	/// <summary>
	/// Removes <paramref name="alias"/> and stores <paramref name="value"/> under <paramref name="key"/>: in the place of
	/// the value it replaces, else in the alias's place, else last. A field read from its alias and written back under
	/// its key keeps its place.
	/// </summary>
	public void Set (string key, TValue value, string alias)
	{
		if (!_entries.ContainsKey (key) && _entries.TryGetValue (alias, out var aliased)) {
			_entries.Remove (alias);
			_entries[key] = (value, aliased.Place);
			return;
		}

		_entries.Remove (alias);
		Set (key, value);
	}

	public bool Remove (string key) => _entries.Remove (key);

	public void Clear () => _entries.Clear ();

	/// <summary>The keys of the values <paramref name="match"/> selects, in place order.</summary>
	public List<string> KeysWhere (Func<string, TValue, bool> match)
	{
		var keys = new List<string> ();
		foreach (var (key, value) in InOrder ()) {
			if (match (key, value))
				keys.Add (key);
		}

		return keys;
	}

	/// <summary>Every value with the key it is stored under, in the order a save writes them.</summary>
	public List<(string Key, TValue Value)> InOrder ()
	{
		var entries = new List<(string Key, TValue Value, long Place)> (_entries.Count);
		foreach (var pair in _entries)
			entries.Add ((pair.Key, pair.Value.Value, pair.Value.Place));

		// Places are unique, so the sort needs no tie-break and is the same however the dictionary enumerates.
		entries.Sort (static (a, b) => a.Place.CompareTo (b.Place));
		var ordered = new List<(string, TValue)> (entries.Count);
		foreach (var (key, value, _) in entries)
			ordered.Add ((key, value));
		return ordered;
	}
}
