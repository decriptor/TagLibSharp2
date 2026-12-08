// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Mp4;
using TagLibSharp2.Tests.Kit;

namespace TagLibSharp2.Tests.Mp4;

/// <summary>
/// A save whose edits empty the tag drops udta/meta (#308). iTunes writes the meta box as
/// <c>meta {hdlr, ilst, free}</c>, with a 2048-byte free box after the item list: that is the layout of the corpus's
/// apple_tags.m4a (hdlr 34 bytes, ilst, free 2048). Padding holds no metadata, so a meta box left with only its
/// handler and padding is as empty as one with its handler alone.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Mp4")]
public sealed class Mp4EmptiedMetaTests
{
	[TestMethod]
	[DataRow ("free")]
	[DataRow ("skip")]
	public void Clear_ItunesMetaWithPadding_DropsTheUdta (string padding)
	{
		var title = TestBuilders.Mp4.CreateIlstChild ("©nam", 1, "Title"u8.ToArray ());
		var original = TestBuilders.Mp4.CreateWithKeyedMeta (
			"mdir", keysPayload: null, [title], inMovie: false, udtaExtra: null,
			metaTail: TestBuilders.Mp4.CreateBox (padding, new byte[2040]));
		using var file = Mp4File.Read (original).File!;
		file.Tag!.Clear ();

		var written = file.Render (original).ToArray ();

		Assert.IsLessThan (0, Find (written, "udta"u8), "the save kept a udta that holds only an empty meta");
		Assert.IsLessThan (0, Find (written, "meta"u8), "the save kept a meta box that holds no item");
	}

	static int Find (byte[] data, ReadOnlySpan<byte> type) => data.AsSpan ().IndexOf (type);
}
