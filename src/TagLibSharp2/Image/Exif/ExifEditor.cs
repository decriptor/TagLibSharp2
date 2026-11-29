// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Image;

namespace TagLibSharp2.Image.Exif;

/// <summary>
/// Refuses a field edit while the file holds any Exif block. The block is not opened. Removing the copy comes
/// later; until then a save that would leave the old block beside the new text is not written. Clear does not
/// use this.
/// </summary>
static class ExifEditor
{
	/// <summary>The refusal, naming the block and the fields once.</summary>
	internal static string Reason (string carrier, string what) =>
		$"The {carrier} block holds Exif, so the edit of {what} is refused until that copy can be removed.";

	/// <summary>
	/// The stored fields being edited, or null for Clear and when none of them changed. One pass, no IFD walk.
	/// </summary>
	internal static string? EditedFields (ImageTag tag)
	{
		if (tag.DropUnmapped)
			return null;
		var names = new List<string> ();
		if (tag.Changed (ImageStores.Title))
			names.Add ("Title");
		if (tag.Changed (ImageStores.Artist))
			names.Add ("Artist");
		if (tag.Changed (ImageStores.Description))
			names.Add ("Description");
		if (tag.Changed (ImageStores.Copyright))
			names.Add ("Copyright");
		if (tag.Changed (ImageStores.Year))
			names.Add ("Year");
		if (tag.Changed (ImageStores.Comment))
			names.Add ("Comment");
		return names.Count == 0 ? null : string.Join (", ", names);
	}
}
