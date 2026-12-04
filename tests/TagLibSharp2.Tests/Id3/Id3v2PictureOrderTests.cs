// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Mp4;
using TagLibSharp2.Tests.Core;

namespace TagLibSharp2.Tests.Id3;

/// <summary>
/// Pictures set on an ID3v2 tag read back in the order given, in an ID3v2.3 tag as in an ID3v2.4 one, on every ID3v2
/// carrier, and the next save from the object is the fresh read's (#259). The v2.3 rows fail until #255 is on main: a
/// picture is written into an ID3v2.3 tag with text encoding 3 (UTF-8), which ID3v2.3 does not define and which this
/// library's reader rejects, so a fresh read of the saved file has no pictures and writes the APIC frames after the
/// comments. #255 fixes the encoding; this test pins the property for every carrier.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public class Id3v2PictureOrderTests
{
	static readonly string[] Carriers = ["mp3", "aac", "wav", "aiff", "dsf", "dff", "mpg", "avi"];
	static readonly Id3v2Version[] Versions = [Id3v2Version.V23, Id3v2Version.V24];

	public static IEnumerable<object[]> Cases =>
		from carrier in Carriers
		from version in Versions
		select new object[] { carrier, (int)version };

	static readonly PictureType[] ExpectedTypes = [PictureType.BackCover, PictureType.FrontCover];
	static readonly string[] ExpectedDescriptions = ["Back ☕", "Café"];

	static readonly BinaryData Png = new ([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0x0D]);
	static readonly BinaryData Jpeg = new ([0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10, 0x4A, 0x46, 0x49, 0x46, 0, 1]);

	[TestMethod]
	[DynamicData (nameof (Cases))]
	public void PicturesSet_ReadBackInTheOrderGiven_AndTheNextSaveIsTheFreshReadsSave (string carrier, int version)
	{
		var fixture = TaglessFixtures.All[carrier];
		var path = "/f" + fixture.Extension;
		var files = new MockFileSystem ();
		files.AddFile (path, WithId3 (carrier, (Id3v2Version)version));
		var file = (IMediaFile)MediaFile.Read (path, files).File!;

		file.Tag!.Pictures = [new Mp4Picture ("image/png", PictureType.BackCover, "Back ☕", Png), new Mp4Picture ("image/jpeg", PictureType.FrontCover, "Café", Jpeg)];
		Save (file, files);

		var cell = $"{carrier} v2.{version}";
		var reread = (IMediaFile)MediaFile.Read (path, files).File!;
		CollectionAssert.AreEqual (ExpectedTypes, reread.Tag!.Pictures.Select (p => p.PictureType).ToArray (), cell);
		CollectionAssert.AreEqual (ExpectedDescriptions, reread.Tag.Pictures.Select (p => p.Description).ToArray (), $"{cell}: descriptions, Latin-1 and not");

		var fresh = new MockFileSystem ();
		fresh.AddFile (path, files.ReadAllBytes (path));
		file.Tag.Title = "Later";
		Save (file, files);
		var freshFile = (IMediaFile)MediaFile.Read (path, fresh).File!;
		freshFile.Tag!.Title = "Later";
		Save (freshFile, fresh);
		CollectionAssert.AreEqual (fresh.ReadAllBytes (path), files.ReadAllBytes (path), cell);
	}

	/// <summary>The fixture with an ID3v2 tag of <paramref name="version"/> holding a title, saved by the library.</summary>
	static byte[] WithId3 (string carrier, Id3v2Version version)
	{
		var fixture = TaglessFixtures.All[carrier];
		var path = "/build" + fixture.Extension;
		var files = new MockFileSystem ();
		files.AddFile (path, fixture.Build ());
		var file = MediaFile.Read (path, files).File!;
		file.GetType ().GetProperty ("Id3v2Tag")!.SetValue (file, new Id3v2Tag (version) { Title = "Title", Comment = "Comment" });
		Save ((IMediaFile)file, files);
		return files.ReadAllBytes (path);
	}

	static void Save (IMediaFile file, MockFileSystem files)
	{
		dynamic typed = file;
		FileWriteResult result = typed.SaveToFile ((IFileSystem)files);
		Assert.IsTrue (result.IsSuccess, result.Error);
	}
}
