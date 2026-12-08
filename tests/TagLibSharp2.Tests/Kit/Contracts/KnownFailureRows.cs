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

	// Per-thread overlay used by unit tests of the contract kit so temporary lists never race with
	// parallel tests or appear in Names.
	[ThreadStatic]
	static Dictionary<string, HashSet<string>>? t_temporary;

	/// <summary>The names of the lists.</summary>
	public static IEnumerable<string> Names => ByName.Keys;

	/// <summary>The rows of the list <paramref name="name"/>.</summary>
	public static IReadOnlyCollection<string> Rows (string name) =>
		t_temporary is not null && t_temporary.TryGetValue (name, out var temp) ? temp : ByName[name];

	/// <summary>Whether the list <paramref name="name"/> holds the row <paramref name="values"/>.</summary>
	public static bool Lists (string name, IReadOnlyList<string> values)
	{
		if (t_temporary is not null && t_temporary.TryGetValue (name, out var temp))
			return temp.Contains (string.Join (' ', values));
		return ByName.TryGetValue (name, out var rows) ? rows.Contains (string.Join (' ', values)) : throw new KeyNotFoundException ($"no known-failure row list {name}");
	}

	internal static IDisposable WithTemporary (string name, string rows)
	{
		t_temporary ??= [];
		t_temporary[name] = [.. rows.Split ('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
		return new TemporaryList (name);
	}

	sealed class TemporaryList (string name) : IDisposable
	{
		public void Dispose () => t_temporary?.Remove (name);
	}
}
