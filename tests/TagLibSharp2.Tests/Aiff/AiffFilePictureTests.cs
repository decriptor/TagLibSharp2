// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Aiff;
using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Id3.Id3v2.Frames;

namespace TagLibSharp2.Tests.Aiff;

[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Aiff")]
public class AiffFilePictureTests
{
	// The FORM declares 30 bytes of form data where the file holds 46.
	static BinaryData CreateMinimalAiff () =>
		TestBuilders.Aiff.FormDeclaring ("AIFF", 30,
			TestBuilders.Aiff.CommChunk (2, 0, 16, 44100),
			TestBuilders.Aiff.SsndChunk (0));

	[TestMethod]
	public void Pictures_ReturnsEmptyWhenNoId3Tag ()
	{
		AiffFile.TryRead (CreateMinimalAiff (), out var aiff);
		Assert.IsNotNull (aiff);

		var pictures = aiff.Pictures;

		Assert.IsNotNull (pictures);
		Assert.AreEqual (0, pictures.Length);
	}

	[TestMethod]
	public void Pictures_ReturnsId3Pictures ()
	{
		AiffFile.TryRead (CreateMinimalAiff (), out var aiff);
		Assert.IsNotNull (aiff);

		aiff.Id3v2Tag = new Id3v2Tag ();
		var pictureData = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }; // JPEG magic
		var picture = new PictureFrame ("image/jpeg", PictureType.FrontCover, "", new BinaryData (pictureData));
		aiff.Id3v2Tag!.AddPicture (picture);

		var pictures = aiff.Pictures;

		Assert.IsNotNull (pictures);
		Assert.AreEqual (1, pictures.Length);
		Assert.AreEqual (PictureType.FrontCover, pictures[0].PictureType);
	}

	[TestMethod]
	public void Pictures_ReturnsMultipleId3Pictures ()
	{
		AiffFile.TryRead (CreateMinimalAiff (), out var aiff);
		Assert.IsNotNull (aiff);

		aiff.Id3v2Tag = new Id3v2Tag ();
		var jpegData = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 };

		aiff.Id3v2Tag!.AddPicture (new PictureFrame ("image/jpeg", PictureType.FrontCover, "", new BinaryData (jpegData)));
		aiff.Id3v2Tag!.AddPicture (new PictureFrame ("image/jpeg", PictureType.BackCover, "", new BinaryData (jpegData)));

		var pictures = aiff.Pictures;

		Assert.IsNotNull (pictures);
		Assert.AreEqual (2, pictures.Length);
	}

	[TestMethod]
	public void HasPictures_ReturnsTrueWhenPicturesExist ()
	{
		AiffFile.TryRead (CreateMinimalAiff (), out var aiff);
		Assert.IsNotNull (aiff);

		aiff.Id3v2Tag = new Id3v2Tag ();
		aiff.Id3v2Tag!.AddPicture (new PictureFrame ("image/jpeg", PictureType.FrontCover, "", new BinaryData ([0xFF, 0xD8])));

		Assert.IsTrue (aiff.HasPictures);
	}

	[TestMethod]
	public void HasPictures_ReturnsFalseWhenNoPictures ()
	{
		AiffFile.TryRead (CreateMinimalAiff (), out var aiff);
		Assert.IsNotNull (aiff);

		Assert.IsFalse (aiff.HasPictures);
	}

	[TestMethod]
	public void CoverArt_ReturnsFirstFrontCover ()
	{
		AiffFile.TryRead (CreateMinimalAiff (), out var aiff);
		Assert.IsNotNull (aiff);

		aiff.Id3v2Tag = new Id3v2Tag ();
		var jpegData = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 };
		aiff.Id3v2Tag!.AddPicture (new PictureFrame ("image/jpeg", PictureType.BackCover, "back", new BinaryData (jpegData)));
		aiff.Id3v2Tag!.AddPicture (new PictureFrame ("image/jpeg", PictureType.FrontCover, "front", new BinaryData (jpegData)));

		var coverArt = aiff.CoverArt;

		Assert.IsNotNull (coverArt);
		Assert.AreEqual (PictureType.FrontCover, coverArt.PictureType);
	}

	[TestMethod]
	public void CoverArt_ReturnsNullWhenNoFrontCover ()
	{
		AiffFile.TryRead (CreateMinimalAiff (), out var aiff);
		Assert.IsNotNull (aiff);

		aiff.Id3v2Tag = new Id3v2Tag ();
		aiff.Id3v2Tag!.AddPicture (new PictureFrame ("image/jpeg", PictureType.BackCover, "", new BinaryData ([0xFF, 0xD8])));

		Assert.IsNull (aiff.CoverArt);
	}
}
