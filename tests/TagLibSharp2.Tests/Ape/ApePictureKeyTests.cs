// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Ape;
using TagLibSharp2.Core;

namespace TagLibSharp2.Tests.Ape;

/// <summary>
/// The APE "Cover Art (...)" item key of every picture role reads back as that role, through the key and through a
/// tag saved and read again; a key that is not a role's name reads as <see cref="PictureType.Other"/>.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Ape")]
public class ApePictureKeyTests
{
	public static IEnumerable<object[]> Roles =>
		Enum.GetValues<PictureType> ().Select (type => new object[] { type });

	[TestMethod]
	[DynamicData (nameof (Roles))]
	public void EveryRole_RoundTripsThroughItsKey_AndASavedTag (PictureType type)
	{
		var key = ApePicture.GetKeyForPictureType (type);

		Assert.AreEqual (type, ApePicture.GetPictureTypeForKey (key), key);
		var tag = new ApeTag { Pictures = [new ApePicture ("image/jpeg", type, "cover.jpg", new BinaryData ([0xFF, 0xD8]))] };
		Assert.AreEqual (type, ApeTag.Parse (tag.RenderWithOptions ().Span).Tag!.Pictures[0].PictureType, key);
	}

	[TestMethod]
	[DataRow ("Cover Art (Front)", PictureType.FrontCover)]
	[DataRow ("COVER ART (FRONT)", PictureType.FrontCover)]
	[DataRow ("Cover Art (Back)", PictureType.BackCover)]
	[DataRow ("cover art (back)", PictureType.BackCover)]
	[DataRow ("Cover Art (Media)", PictureType.Media)]
	[DataRow ("Cover Art (Artist)", PictureType.Artist)]
	[DataRow ("Cover Art (LeadArtist)", PictureType.LeadArtist)]
	[DataRow ("cover art (leadartist)", PictureType.LeadArtist)]
	[DataRow ("Cover Art (Lead Artist)", PictureType.LeadArtist)]
	[DataRow ("Cover Art (Leaflet Page)", PictureType.LeafletPage)]
	[DataRow ("Cover Art (3)", PictureType.Other)]
	[DataRow ("Cover Art (-1)", PictureType.Other)]
	[DataRow ("Cover Art (Other, BackCover)", PictureType.Other)]
	[DataRow ("Cover Art (BackCover|Media)", PictureType.Other)]
	[DataRow ("Cover Art ( FrontCover)", PictureType.Other)]
	[DataRow ("Cover Art (FrontCover )", PictureType.Other)]
	[DataRow ("Cover Art (Lead  Artist)", PictureType.Other)]
	[DataRow ("Cover Art ()", PictureType.Other)]
	[DataRow ("Cover Art (Unknown)", PictureType.Other)]
	[DataRow ("SomethingElse", PictureType.Other)]
	public void Key_ReadsAsTheRoleItNames (string key, PictureType expected)
	{
		Assert.AreEqual (expected, ApePicture.GetPictureTypeForKey (key));
	}
}
