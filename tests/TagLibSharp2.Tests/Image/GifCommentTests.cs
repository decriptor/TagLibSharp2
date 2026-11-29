// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using TagLibSharp2.Core;
using TagLibSharp2.Image;
using TagLibSharp2.Tests.Core;
using static TagLibSharp2.Tests.Image.ImageTestBuilder;

namespace TagLibSharp2.Tests.Image;

/// <summary>The GIF comment extension: reading, writing, and where a new one goes.</summary>
[TestClass]
[TestCategory ("Unit")]
public partial class GifCommentTests
{
	[TestMethod]
	public void Gif_RoundTripsComment_AndLeavesImageBytesThatLookLikeAComment ()
	{
		var trap = new byte[] { 0x21, 0xFE, 0x00, 0x99 };
		var data = GifWithComment ("hello", trap);
		var file = Open (data, "anim.gif");
		Assert.AreEqual ("hello", file.Tag!.Comment);
		file.Tag.Comment = "hello";
		CollectionAssert.AreEqual (data, file.Render ().ToArray ());

		file.Tag.Title = "Nope";
		Assert.IsNull (file.Tag.Title);
		CollectionAssert.AreEqual (data, file.Render ().ToArray ());
	}



	static byte[] GifWithCommentAfterImage (string comment, byte[] trap)
	{
		var imageFirst = GifWithComment (comment, trap);
		var commentAt = IndexOf (imageFirst, 0x21, 0xFE);
		var imageAt = IndexOf (imageFirst, 0x2C, -1);
		var header = imageFirst.AsSpan (0, commentAt).ToArray ();
		var commentBlock = imageFirst.AsSpan (commentAt, imageAt - commentAt).ToArray ();
		var rest = imageFirst.AsSpan (imageAt).ToArray ();
		return Concat (header, rest[..^1], commentBlock, [0x3B]);
	}
}
