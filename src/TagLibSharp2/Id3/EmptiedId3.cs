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

	/// <summary>
	/// The ID3v2 tag an object keeps after a save over its source that wrote none (#269, #280): what a fresh read of
	/// that file shows. Its view creates a tag on its first write only when the file stores no other tag
	/// (<see cref="TagCreation"/>), so <paramref name="tag"/> is kept, reset to the tag that view creates, only when
	/// <paramref name="others"/> are all null; next to an ID3v1 or APE tag a fresh read has none, and neither does this.
	/// </summary>
	public static Id3v2.Id3v2Tag? KeptAfterDrop (Id3v2.Id3v2Tag tag, params Tag?[] others)
	{
		if (!Array.TrueForAll (others, other => other is null))
			return null;
		tag.ResetToNew ();
		return tag;
	}

	/// <summary>
	/// The ID3 tags an object holds after a save over its source, as a fresh read of the file it wrote shows them (#269,
	/// #280): an ID3v1 tag the save did not write goes, so the view writes no ID3v1 tag the file does not hold; an ID3v2
	/// tag it did not write goes too unless the file now holds no tag (<see cref="KeptAfterDrop"/>); and the empty tags
	/// held are those the file now holds.
	/// </summary>
	/// <param name="id3v2">The ID3v2 tag the object holds.</param>
	/// <param name="id3v1">The ID3v1 tag the object holds.</param>
	/// <param name="wroteId3v2">Whether the file written holds an ID3v2 tag.</param>
	/// <param name="wroteId3v1">Whether the file written holds an ID3v1 tag.</param>
	/// <param name="others">The host's other tags, beside the ID3v1 tag, that a fresh read of the file finds.</param>
	public static (Id3v2.Id3v2Tag? Id3v2, Id3v1Tag? Id3v1, Id3v2.Id3v2Tag? HeldEmptyId3v2, Id3v1Tag? HeldBlankId3v1) Adopted (
		Id3v2.Id3v2Tag? id3v2, Id3v1Tag? id3v1, bool wroteId3v2, bool wroteId3v1, params Tag?[] others)
	{
		if (!wroteId3v1)
			id3v1 = null;
		if (!wroteId3v2 && id3v2 is not null)
			id3v2 = KeptAfterDrop (id3v2, [.. others, id3v1]);
		return (id3v2, id3v1, wroteId3v2 ? HeldEmpty (id3v2) : null, HeldEmpty (id3v1));
	}

	/// <summary>Whether a save drops <paramref name="tag"/>.</summary>
	public static bool Drops<T> (T? tag, T? heldEmpty) where T : Tag => tag is not null && Written (tag, heldEmpty) is null;
}
