// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Collections;
using System.Reflection;
using TagLibSharp2.Core;

namespace TagLibSharp2.Tests.Kit;

/// <summary>
/// Finds bytes that an object still holds: every field, public or not, followed through objects, arrays and
/// collections, and every byte array, <see cref="BinaryData"/> and byte memory searched for a needle.
/// </summary>
/// <remarks>
/// A file system and a stream are not followed: they are the caller's source, not what the read kept.
/// </remarks>
public static class Retention
{
	const int MaxDepth = 12;

	/// <summary>The path of the first field that holds <paramref name="needle"/>, or null.</summary>
	public static string? Find (object? root, byte[] needle)
	{
		var seen = new HashSet<object> (ReferenceEqualityComparer.Instance);
		return Find (root, needle, "file", 0, seen);
	}

	static string? Find (object? value, byte[] needle, string path, int depth, HashSet<object> seen)
	{
		switch (value) {
			case null or string or Stream or IFileSystem or Type or Delegate:
				return null;
			case byte[] bytes:
				return bytes.AsSpan ().IndexOf (needle) >= 0 ? path : null;
			case BinaryData data:
				return data.Span.IndexOf (needle) >= 0 ? path : null;
			case ReadOnlyMemory<byte> memory:
				return memory.Span.IndexOf (needle) >= 0 ? path : null;
			case Memory<byte> memory:
				return memory.Span.IndexOf (needle) >= 0 ? path : null;
		}

		var type = value.GetType ();
		if (type.IsPrimitive || type.IsEnum || depth > MaxDepth || (!type.IsValueType && !seen.Add (value)))
			return null;

		if (value is IEnumerable items) {
			var index = 0;
			foreach (var item in items) {
				if (Find (item, needle, $"{path}[{index++}]", depth + 1, seen) is { } found)
					return found;
			}

			return null;
		}

		for (var current = type; current is not null && current != typeof (object); current = current.BaseType) {
			foreach (var field in current.GetFields (BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)) {
				if (field.FieldType.IsPointer || field.FieldType.IsByRefLike)
					continue;
				if (Find (field.GetValue (value), needle, path + "." + field.Name, depth + 1, seen) is { } found)
					return found;
			}
		}

		return null;
	}
}
