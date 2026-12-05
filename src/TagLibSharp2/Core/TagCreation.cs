// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

namespace TagLibSharp2.Core;

/// <summary>
/// The stored tag that the tag views of a tagless file create on their first write, shared by every view the file
/// returns. A write that leaves that tag empty drops it again, so writing null, clearing, writing back an empty value,
/// or setting a value and clearing it later stores no empty tag, and a save writes the file as it was read. A tag the
/// file was read with, or one the caller assigned, is never dropped.
/// </summary>
/// <remarks>
/// A reference to the created tag taken from the file (such as <c>file.Id3v2Tag</c>) goes dead when a later write
/// through a view drops that tag: values set on it afterwards are not saved. Read the stored-tag property again, or
/// write through the view.
/// </remarks>
/// <param name="make">Makes a new, empty tag of the format.</param>
/// <param name="store">Stores a tag in the file, or removes the stored one when given null.</param>
internal sealed class TagCreation (Func<Tag> make, Action<Tag?> store)
{
	Tag? _created;
	Tag? _blank;

	/// <summary>
	/// Whether the tag this would create stores custom fields, so a view over a tagless file answers
	/// <see cref="Tag.SupportsCustomFields"/> for the tag its first write creates.
	/// </summary>
	public bool CreatesCustomFields => (_blank ??= make ()).SupportsCustomFields;

	/// <summary>Whether a view created the tag the file stores now.</summary>
	public bool Pending => _created is not null;

	/// <summary>
	/// Whether <paramref name="stored"/>, the tags the file stores now, hold the tag a view created. A tag the caller
	/// removed or replaced is not the view's, before the next write or save notices it too, so what a file's
	/// <c>Tag</c> returns does not hang on whether a save ran, or failed, in between (#281).
	/// </summary>
	public bool Holds (params Tag?[] stored) => _created is not null && Array.IndexOf (stored, _created) >= 0;

	/// <summary>
	/// Creates and stores the tag when the file stores none. <paramref name="read"/> reads the stored tags.
	/// </summary>
	public void BeforeWrite (Func<Tag?[]> read)
	{
		var stored = read ();
		// A tag the caller removed or replaced since the last write is no longer the view's.
		if (_created is not null && Array.IndexOf (stored, _created) < 0)
			_created = null;
		if (_created is not null || !Array.TrueForAll (stored, tag => tag is null))
			return;
		_created = make ();
		store (_created);
	}

	/// <summary>
	/// Called by a save before it writes: drops the created tag when the file still stores it and it stores nothing,
	/// however it was emptied (through a view or through the stored-tag property), so no empty tag is written.
	/// </summary>
	public void Settle (Tag?[] stored) => AfterWrite (stored);

	/// <summary>
	/// Called after a save over the file the object describes (#269): the created tag that save wrote is now a tag the
	/// file holds, as a fresh read of it finds one, so a write that empties it later keeps it, as that read's does. A tag
	/// the save dropped (<see cref="Settle"/>) is not pending, and this changes nothing.
	/// </summary>
	public void Written () => _created = null;

	/// <summary>Drops the created tag when the file still stores it and it holds nothing.</summary>
	public void AfterWrite (Tag?[] stored)
	{
		if (_created is null)
			return;
		// The caller replaced the tag the view created: it is theirs now.
		if (Array.IndexOf (stored, _created) < 0) {
			_created = null;
			return;
		}

		if (!_created.StoresNothing)
			return;
		_created = null;
		store (null);
	}
}
