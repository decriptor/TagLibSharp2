// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;

namespace TagLibSharp2.Id3;

/// <summary>
/// Which ID3 tags a save writes (#269). An ID3v2 tag must hold at least one frame (ID3v2.3.0 §3.3, ID3v2.4.0 main
/// structure §4), and an ID3v1 tag with no field set says nothing, so a save drops a tag an edit left empty, whether the
/// file was read with it or a view created it. A tag the file was read with empty, and still holds as it was read, is
/// written back: a save with no edit, or one that writes back the value read, changes nothing.
/// </summary>
internal static class EmptiedId3
{
	/// <summary>The tag as the read found it, when it was empty: the one empty tag a save writes.</summary>
	public static T? HeldEmpty<T> (T? read) where T : Tag => read is { IsEmpty: true } ? read : null;

	/// <summary><paramref name="tag"/>, or null when a save drops it: empty, and not the empty tag the file holds.</summary>
	public static T? Written<T> (T? tag, T? heldEmpty) where T : Tag =>
		tag is { IsEmpty: true } && !ReferenceEquals (tag, heldEmpty) ? null : tag;

	/// <summary>Whether a save drops <paramref name="tag"/>.</summary>
	public static bool Drops<T> (T? tag, T? heldEmpty) where T : Tag => tag is not null && Written (tag, heldEmpty) is null;
}
