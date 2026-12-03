// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Mp4;

namespace TagLibSharp2.Tests.Mp4;

/// <summary>
/// A covr picture keeps a role other than front cover across a save.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Mp4")]
public class Mp4PictureRoleTests
{
	[TestMethod]
	public void BackCover_RoundTrips ()
	{
		// covr's data type is the image format. The role rides in the locale's top byte.
		var data = TestBuilders.Mp4.CreateMinimalM4a (Mp4CodecType.Aac);
		var file = Mp4File.Read (data).File!;
		var jpeg = new BinaryData (new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 });
		file.AddPicture (new Mp4Picture ("image/jpeg", PictureType.BackCover, "", jpeg));

		var again = Mp4File.Read (file.Render (data).Span).File!;

		Assert.AreEqual (1, again.Pictures.Length);
		Assert.AreEqual (PictureType.BackCover, again.Pictures[0].PictureType);
	}

	[TestMethod]
	public void Other_RoundTrips ()
	{
		// A zero locale is the iTunes front cover. Other is a different role and has to survive a save.
		var data = TestBuilders.Mp4.CreateMinimalM4a (Mp4CodecType.Aac);
		var file = Mp4File.Read (data).File!;
		file.AddPicture (new Mp4Picture ("image/jpeg", PictureType.Other, "", new BinaryData (new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 })));

		var again = Mp4File.Read (file.Render (data).Span).File!;

		Assert.AreEqual (PictureType.Other, again.Pictures[0].PictureType);
	}

	/// <summary>
	/// The locale indicator is a 16-bit country (high half) and a 16-bit language (low half); 0 is every locale, 1 to 255
	/// in either half is a list index, and anything else is an ISO 3166 country or a packed ISO 639-2/T language (QTFF
	/// "Locale indicator"). Only a locale whose low 24 bits are 0 and whose top byte is 1 to 21 is a role this library
	/// wrote; that byte is below every ISO 3166 letter, so no real locale reads as a role.
	/// </summary>
	[TestMethod]
	[DataRow (0x00000000u, PictureType.FrontCover)]
	[DataRow (0x01000000u, PictureType.Other)]
	[DataRow (0x05000000u, PictureType.BackCover)]
	[DataRow (0x15000000u, PictureType.PublisherLogo)]
	[DataRow (0x16000000u, PictureType.FrontCover)]
	[DataRow (0x05000001u, PictureType.FrontCover)]
	[DataRow (0x00010000u, PictureType.FrontCover)]
	[DataRow (0x000015C7u, PictureType.FrontCover)]
	[DataRow (0x55530000u, PictureType.FrontCover)]
	[DataRow (0x555315C7u, PictureType.FrontCover)]
	public void Locale_ReadsAsTheRoleOnlyWhenThisLibraryWroteOne (uint locale, PictureType role)
	{
		byte[] jpeg = [0xFF, 0xD8, 0xFF, 0xD9];
		var data = TestBuilders.Mp4.CreateWithIlstAtoms (TestBuilders.Mp4.CreateIlstChild ("covr", 13, jpeg, locale));

		var picture = Mp4File.Read (data).File!.Pictures.Single ();

		Assert.AreEqual (role, picture.PictureType);
		Assert.AreEqual ("image/jpeg", picture.MimeType);
	}
}
