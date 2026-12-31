// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Ape;
using TagLibSharp2.Core;
using TagLibSharp2.Tests.Core;

namespace TagLibSharp2.Tests.Ape;

/// <summary>
/// <see cref="Tag.Barcode"/> and <see cref="Tag.CatalogNumber"/> under the names of the APE key table (#383). The
/// table (https://wiki.hydrogenaud.io/index.php?title=APE_key; columns Key, Meaning, Recommended format of value) has
/// these rows:
/// <code>
/// EAN/UPC | EAN-13/UPC-A bar code identifier | 12- or 13-digit Integer
/// Catalog | Catalog number                   | sometimes in the EAN/UPC, often some letters followed by some numbers
/// </code>
/// MusicBrainz Picard writes "Barcode" and "CatalogNumber" in APEv2
/// (https://picard-docs.musicbrainz.org/en/v3.0/appendices/tag_mapping.html), and those are the names written here.
/// The table's names are read when Picard's item is absent or empty, and go on a set, so one copy is left.
/// <c>PicardTagMappingTests</c> runs the same rows through its alias matrix; these are the files, with the whole
/// saved file compared.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Ape")]
public class ApeKeyTableNameTests
{
	const string Ean = "0123456789012";
	const string Catalog = "CAT-001";

	static readonly string[] KeyTableItems = ["EAN/UPC=" + Ean, "Title=T", "Catalog=" + Catalog];

	[TestMethod]
	[DataRow (".ape")]
	[DataRow (".wv")]
	[DataRow (".mpc")]
	[DataRow (".aac")]
	public void KeyTableNames_AreRead_AndWrittenBackUnchanged (string extension)
	{
		var bytes = ApeTagItemOrderTests.Carrier (extension, ApeTagItemOrderTests.Tag (true, KeyTableItems));
		var (file, files) = Read (extension, bytes);

		Assert.AreEqual (Ean, file.Tag!.Barcode, extension);
		Assert.AreEqual (Catalog, file.Tag.CatalogNumber, extension);

		file.Tag.Barcode = file.Tag.Barcode;
		file.Tag.CatalogNumber = file.Tag.CatalogNumber;

		CollectionAssert.AreEqual (bytes, Save (file, files, extension), extension);
	}

	[TestMethod]
	[DataRow (".ape")]
	[DataRow (".wv")]
	[DataRow (".mpc")]
	[DataRow (".aac")]
	public void Set_WritesPicardsNamesInTheKeyTableItemsPlaces (string extension)
	{
		var (file, files) = Read (extension, ApeTagItemOrderTests.Carrier (extension, ApeTagItemOrderTests.Tag (true, KeyTableItems)));

		file.Tag!.Barcode = "4006381333931";
		file.Tag.CatalogNumber = "XYZ-42";

		var expected = ApeTagItemOrderTests.Carrier (extension,
			ApeTagItemOrderTests.Tag (true, ["Barcode=4006381333931", "Title=T", "CatalogNumber=XYZ-42"]));
		CollectionAssert.AreEqual (expected, Save (file, files, extension), extension);
	}

	[TestMethod]
	[DataRow (".ape")]
	[DataRow (".wv")]
	[DataRow (".mpc")]
	[DataRow (".aac")]
	public void SetNull_RemovesTheKeyTableItems (string extension)
	{
		var (file, files) = Read (extension, ApeTagItemOrderTests.Carrier (extension, ApeTagItemOrderTests.Tag (true, KeyTableItems)));

		file.Tag!.Barcode = null;
		file.Tag.CatalogNumber = null;

		Assert.IsNull (file.Tag.Barcode, extension);
		Assert.IsNull (file.Tag.CatalogNumber, extension);
		var expected = ApeTagItemOrderTests.Carrier (extension, ApeTagItemOrderTests.Tag (true, ["Title=T"]));
		CollectionAssert.AreEqual (expected, Save (file, files, extension), extension);
	}

	/// <summary>An empty Picard item holds no value, so the key table's item is read; a set leaves Picard's alone.</summary>
	[TestMethod]
	public void EmptyPicardItems_ReadTheKeyTableItems ()
	{
		var tag = ApeTag.Parse (ApeTagItemOrderTests.Tag (false,
			["Barcode=", "EAN/UPC=" + Ean, "Catalog=" + Catalog, "CatalogNumber="])).Tag!;

		Assert.AreEqual (Ean, tag.Barcode);
		Assert.AreEqual (Catalog, tag.CatalogNumber);

		tag.Barcode = "4006381333931";
		tag.CatalogNumber = "XYZ-42";

		CollectionAssert.AreEqual (
			ApeTagItemOrderTests.Tag (false, ["Barcode=4006381333931", "CatalogNumber=XYZ-42"]),
			tag.Render ().ToArray ());
	}

	/// <summary>
	/// The tag's item map compares keys without regard to case, as it does for every item, so the table's names are
	/// read in any case.
	/// </summary>
	[TestMethod]
	public void KeyTableNames_InAnotherCase_AreRead ()
	{
		var tag = ApeTag.Parse (ApeTagItemOrderTests.Tag (false, ["ean/upc=" + Ean, "CATALOG=" + Catalog])).Tag!;

		Assert.AreEqual (Ean, tag.Barcode);
		Assert.AreEqual (Catalog, tag.CatalogNumber);
	}

	static (IMediaFile File, MockFileSystem Files) Read (string extension, byte[] bytes)
	{
		var files = new MockFileSystem ();
		files.AddFile ("/f" + extension, bytes);
		return ((IMediaFile)MediaFile.Read ("/f" + extension, files).File!, files);
	}

	static byte[] Save (IMediaFile file, MockFileSystem files, string extension)
	{
		FileWriteResult saved = ((dynamic)file).SaveToFile ();
		Assert.IsTrue (saved.IsSuccess, saved.Error);
		return files.ReadAllBytes ("/f" + extension);
	}
}
