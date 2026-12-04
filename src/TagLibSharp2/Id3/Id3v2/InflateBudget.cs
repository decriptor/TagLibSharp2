// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

namespace TagLibSharp2.Id3.Id3v2;

/// <summary>
/// The bytes one read of a file, or one save, may inflate from compressed ID3v2 frames, shared by every frame of every
/// tag the read or save parses, top-level and embedded in CHAP or CTOC (#275). A frame whose declared decompressed size
/// would pass what is left is not decoded: it is kept as stored and written back byte for byte. So the work and memory of
/// a read or a save are bounded by this budget and the input, whatever the file declares.
/// </summary>
/// <remarks>
/// <see cref="PerTag"/> is four times the per-frame cap (16 MiB, with a 1,100:1 ratio, in the decompression): a tag with a
/// few large compressed frames, a comment and two pictures say, reads whole, and a file of many compressed frames, which
/// no tagger writes, cannot multiply it.
/// </remarks>
internal sealed class InflateBudget
{
	/// <summary>The bytes one read of a file may inflate.</summary>
	public const int PerTag = 64 * 1024 * 1024;

	/// <summary>
	/// The bytes one render may inflate to re-encode or convert the frames a CHAP or CTOC embeds. Smaller than a read's:
	/// each byte a save re-encodes is copied several times (inflated, decoded, encoded and written), and a save only
	/// re-encodes what an earlier version wrote in an encoding v2.3 does not define, or a chapter moved between versions.
	/// </summary>
	public const int PerSave = 16 * 1024 * 1024;

	/// <summary>A budget that allows nothing: a read that only decides whether bytes are a tag decodes no frame.</summary>
	public static InflateBudget None => new (0);

	/// <summary>
	/// For a frame whose declared size was already taken from the budget: a second inflation of the same frame, bounded
	/// by that size, takes nothing more.
	/// </summary>
	public static InflateBudget Charged => new (long.MaxValue);

	long _left;

	public InflateBudget (long size = PerTag) => _left = size;

	/// <summary>Takes <paramref name="bytes"/> from the budget, or returns false and takes nothing when they do not fit.</summary>
	public bool TryTake (int bytes)
	{
		if (bytes < 0 || bytes > _left)
			return false;
		_left -= bytes;
		return true;
	}
}
