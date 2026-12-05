// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;

namespace TagLibSharp2.Core;

/// <summary>
/// Tells objects apart by reference, so two equal values are two entries (netstandard2.0 has no
/// ReferenceEqualityComparer).
/// </summary>
internal sealed class ByReference<T> : IEqualityComparer<T> where T : class
{
	public static readonly ByReference<T> Instance = new ();

	public bool Equals (T? x, T? y) => ReferenceEquals (x, y);

	public int GetHashCode (T obj) => RuntimeHelpers.GetHashCode (obj);
}
