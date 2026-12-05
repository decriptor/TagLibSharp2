// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Xiph;

namespace TagLibSharp2.Tests.Xiph;

/// <summary>
/// A FLAC file can hold a picture as a PICTURE block and one as a METADATA_BLOCK_PICTURE comment field. The getter
/// lists the blocks first. A set keeps each picture in its store when it can, and keeps the order the caller gave:
/// one that puts a comment picture before a block cannot be kept across the two stores, so every picture is then
/// written as a PICTURE block, in that order.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class FlacPictureOrderTests
{
	[TestMethod]
	public void PicturesSetInAnotherOrderAcrossStores_ReadBackInThatOrder ()
	{
		var block = new FlacPicture ("image/png", PictureType.FrontCover, "block", new BinaryData ([0x89, 0x50, 0x4E, 0x47, 1]), 1, 1, 24, 0);
		var embedded = new FlacPicture ("image/png", PictureType.BackCover, "embedded", new BinaryData ([0x89, 0x50, 0x4E, 0x47, 2]), 1, 1, 24, 0);
		var built = FlacFile.Read (TestBuilders.Flac.CreateMinimal ()).File!;
		built.AddPicture (block);
		built.VorbisComment ??= new VorbisComment ();
		built.VorbisComment.AddPicture (embedded);
		var original = built.Render (TestBuilders.Flac.CreateMinimal ()).ToArray ();
		var file = FlacFile.Read (original).File!;
		var read = file.Tag!.Pictures;
		Assert.AreEqual ("block|embedded", string.Join ("|", read.Select (p => p.Description)), "read");

		file.Tag.Pictures = [read[1], read[0]];

		var reread = FlacFile.Read (file.Render (original).ToArray ()).File!.Tag!.Pictures;
		Assert.AreEqual ("embedded|block", string.Join ("|", reread.Select (p => p.Description)));
	}
}
