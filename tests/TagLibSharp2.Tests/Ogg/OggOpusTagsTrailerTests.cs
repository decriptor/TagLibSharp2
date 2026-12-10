// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Ogg;
using TagLibSharp2.Tests.Kit;
using TagLibSharp2.Xiph;

namespace TagLibSharp2.Tests.Ogg;

/// <summary>
/// RFC 7845 §5.2: an OpusTags packet may carry data after the comment list. "If the least significant bit of the first
/// byte of this data is 1, then editors SHOULD preserve the contents of this data when updating the tags, but if this
/// bit is 0, all such data MAY be treated as padding, and truncated or discarded as desired."
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Ogg")]
public sealed class OggOpusTagsTrailerTests
{
	static readonly byte[] Kept = [0x01, 0xAA, 0xBB, 0xCC];

	[TestMethod]
	[DataRow (false)]
	[DataRow (true)]
	public void Save_TrailerWhoseFirstByteHasBit0Set_IsKeptAfterTheComments (bool edit)
	{
		var original = File (Kept);
		using var file = OggOpusFile.Read (original).File!;
		if (edit)
			file.Title = "Edited";

		var tags = TagsPacket (file.Render (original).ToArray ());

		CollectionAssert.AreEqual (Kept, tags[^Kept.Length..]);
	}

	static byte[] File (byte[] trailer)
	{
		var comment = new VorbisComment ("vendor") { Title = "Title" };
		byte[] tags = [.. TestBuilders.Opus.CreateOpusTagsPacket (comment), .. trailer];
		return [
			.. TestBuilders.Ogg.CreatePage (TestBuilders.Opus.CreateOpusHeadPacket (), 0, OggPageFlags.BeginOfStream),
			.. TestBuilders.Ogg.CreatePage (tags, 1, OggPageFlags.None),
			.. TestBuilders.Ogg.CreatePage (new byte[10], 2, OggPageFlags.EndOfStream, granulePosition: 48312),
		];
	}

	// The second packet of a file whose first two pages each hold one whole packet, as File writes them: the lacing
	// values of page 2 sum to its body.
	static byte[] TagsPacket (byte[] file)
	{
		var page2 = 27 + file[26] + file.AsSpan (27, file[26]).ToArray ().Sum (b => b);
		var segments = file[page2 + 26];
		var length = file.AsSpan (page2 + 27, segments).ToArray ().Sum (b => b);
		return file.AsSpan (page2 + 27 + segments, length).ToArray ();
	}
}
