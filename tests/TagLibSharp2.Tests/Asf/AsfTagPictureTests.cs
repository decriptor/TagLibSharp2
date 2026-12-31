// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Asf;
using TagLibSharp2.Core;

namespace TagLibSharp2.Tests.Asf;

[TestClass]
public class AsfTagPictureTests
{
	[TestMethod]
	public void Pictures_Get_ReturnsEmpty_WhenNoPictures ()
	{
		// Arrange
		var tag = new AsfTag ();

		// Act
		var pictures = tag.Pictures;

		// Assert
		Assert.IsNotNull (pictures);
		Assert.AreEqual (0, pictures.Length);
	}

	[TestMethod]
	public void Pictures_Set_Null_ClearsPictures ()
	{
		// Arrange
		var tag = new AsfTag ();
		var picture = new AsfPicture ("image/jpeg", PictureType.FrontCover, "Test", new BinaryData ([0xFF, 0xD8]));
		tag.Pictures = [picture];

		// Act
		tag.Pictures = null!;

		// Assert
		Assert.AreEqual (0, tag.Pictures.Length);
	}

	[TestMethod]
	public void Pictures_RoundTrip_PreservesData ()
	{
		// Arrange
		var tag = new AsfTag ();
		var imageData = new byte[256];
		for (int i = 0; i < 256; i++)
			imageData[i] = (byte)i;

		var original = new AsfPicture ("image/jpeg", PictureType.FrontCover, "Album artwork", new BinaryData (imageData));
		tag.Pictures = [original];

		// Act - Get pictures back
		var retrieved = tag.Pictures;

		// Assert
		Assert.AreEqual (1, retrieved.Length);
		Assert.AreEqual ("image/jpeg", retrieved[0].MimeType);
		Assert.AreEqual (PictureType.FrontCover, retrieved[0].PictureType);
		Assert.AreEqual ("Album artwork", retrieved[0].Description);
		CollectionAssert.AreEqual (imageData, retrieved[0].PictureData.ToArray ());
	}
}
