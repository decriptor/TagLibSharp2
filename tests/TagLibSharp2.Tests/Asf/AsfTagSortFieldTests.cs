// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Asf;

namespace TagLibSharp2.Tests.Asf;

/// <summary>
/// The attribute each sort member is stored under, and its bytes, are checked in <see cref="AsfAttributeNameTests"/>.
/// </summary>
[TestClass]
public class AsfTagSortFieldTests
{
	[TestMethod]
	public void SortFields_ReturnNull_WhenNotSet ()
	{
		var tag = new AsfTag ();

		Assert.IsNull (tag.TitleSort);
		Assert.IsNull (tag.ArtistSort);
		Assert.IsNull (tag.AlbumSort);
		Assert.IsNull (tag.AlbumArtistSort);
		Assert.IsNull (tag.ComposerSort);
	}
}
