// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.IO.Compression;
using TagLibSharp2.Core;
using TagLibSharp2.Image;
using TagLibSharp2.Tests.Core;
using static TagLibSharp2.Tests.Image.ImageTestBuilder;

namespace TagLibSharp2.Tests.Image;

/// <summary>The JPEG COM segment: reading and writing the comment before the scan.</summary>
[TestClass]
[TestCategory ("Unit")]
public class JpegCommentTests
{
	[TestMethod]
	public void Jpeg_RoundTripsComment_AndLeavesTheScan ()
	{
		var scan = new byte[] { 0xFF, 0xFE, 0x00, 0x03, 0x99, 0x88, 0xFF, 0xD9, 0xAA, 0xBB };
		var data = JpegWithCommentAndSof ("old", scan);
		var file = Open (data, "photo.jpg");
		Assert.AreEqual ("old", file.Tag!.Comment);
		Assert.AreEqual (8, file.ImageProperties!.Value.Width);
		file.Tag.Comment = "old";
		CollectionAssert.AreEqual (data, file.Render ().ToArray ());

		file.Tag.Comment = "門";
		var rendered = file.Render ().ToArray ();
		CollectionAssert.AreEqual (scan, rendered.Skip (rendered.Length - scan.Length).ToArray ());
		Assert.AreEqual ("門", Open (rendered, "photo.jpg").Tag!.Comment);
		Assert.AreEqual (8, Open (rendered, "photo.jpg").ImageProperties!.Value.Width);

		var longComment = new string ('B', 65534);
		file.Tag.Comment = longComment;
		var split = file.Render ().ToArray ();
		CollectionAssert.AreEqual (scan, split.Skip (split.Length - scan.Length).ToArray ());
		Assert.AreEqual (longComment, Open (split, "photo.jpg").Tag!.Comment);
	}

}
