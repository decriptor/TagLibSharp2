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
/// A lookup, a replacement and a removal take a dictionary operation; <see cref="InOrder"/> sorts by place, so any
/// number of edits and one render take O(n log n) in the values a file holds. The order comes from a counter, not from
/// the keys, so no choice of keys changes it. The dictionary underneath hashes the keys as any string dictionary does:
/// string hashing is randomized on .NET Core, and .NET Framework's string dictionaries switch to randomized hashing
/// after 100 collisions, so colliding keys from a file cannot make it quadratic (#248), and a comparison tree costs a
/// read of an APE tag about half again its time.
/// </remarks>
/// <param name="comparer">How keys compare.</param>
/// <param name="capacity">The number of values to allocate room for.</param>
/// <param name="places">
/// Where new places come from. Maps that share one write their values in one order between them (an MP4 ilst's
/// atoms and freeform fields, #252); a map given none has its own.
/// </param>
internal sealed class OrderedMap<TValue> (IEqualityComparer<string> comparer, int capacity = 0, Places? places = null)
{
	readonly Dictionary<string, (TValue Value, long Place)> _entries = new (capacity, comparer);

	// Places only grow, so a new value always goes after every value there is.
	readonly Places _places = places ?? new Places ();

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

	/// <summary>The value under <paramref name="key"/> and its place, when there is one.</summary>
	public bool TryGetValue (string key, [MaybeNullWhen (false)] out TValue value, out long place)
	{
		if (_entries.TryGetValue (key, out var entry)) {
			(value, place) = entry;
			return true;
		}

		value = default;
		place = -1;
		return false;
	}

	/// <summary>Stores <paramref name="value"/> under <paramref name="key"/>: in the place of the value it replaces, else last.</summary>
	public void Set (string key, TValue value) =>
		_entries[key] = (value, _entries.TryGetValue (key, out var entry) ? entry.Place : _places.Next ());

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
		var entries = Placed ();
		var ordered = new List<(string, TValue)> (entries.Count);
		foreach (var (key, value, _) in entries)
			ordered.Add ((key, value));
		return ordered;
	}

	/// <summary>Every value with its key and its place, in place order, to merge with another map's values.</summary>
	public List<(string Key, TValue Value, long Place)> Placed ()
	{
		var entries = new List<(string Key, TValue Value, long Place)> (_entries.Count);
		foreach (var pair in _entries)
			entries.Add ((pair.Key, pair.Value.Value, pair.Value.Place));

		// Places are unique, so the sort needs no tie-break and is the same however the dictionary enumerates.
		entries.Sort (static (a, b) => a.Place.CompareTo (b.Place));
		return entries;
	}
}

/// <summary>The places <see cref="OrderedMap{TValue}"/> gives new values; shared, they order several maps as one.</summary>
internal sealed class Places
{
	long _next;

	public long Next () => _next++;
}
