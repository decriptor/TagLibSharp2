// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Text;
using TagLibSharp2.Asf;

namespace TagLibSharp2.Tests.Asf;

/// <summary>
/// Values 2..n of a multi-valued attribute live in the Metadata Library Object inside the Header Extension
/// Object (ASF spec rev. 01.20.03 §3.4 and §4.8; the layout Windows writes, as recorded at
/// https://mutagen-specs.readthedocs.io/en/latest/asf/index.html "Multiple Values"). Every custom field read
/// sees them, and every write or remove leaves the file holding exactly the values asked for.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Asf")]
public class AsfMetadataLibraryTests
{
	// Forwarders for the Core tests that still call these by their old names; each is the Kit builder of the same
	// structure and goes once those callers use AsfTestBuilder.
	internal static byte[] Record (string name, string value, ushort stream = 0, ushort first = 0) =>
		AsfTestBuilder.CreateMetadataRecord (name, value, stream, first);

	internal static byte[] Object (AsfGuid guid, byte[] content) => AsfTestBuilder.CreateObject (guid, content);

	internal static byte[] Library (params byte[][] records) => AsfTestBuilder.CreateMetadataLibraryObject (records);

	internal static byte[] Metadata (params byte[][] records) => AsfTestBuilder.CreateMetadataObject (records);

	static byte[] Wma (byte[]? headerExtension, params AsfDescriptor[] descriptors)
	{
		var children = new List<byte[]> {
			AsfTestBuilder.CreateContentDescriptionObject ("Song", "First author"),
		};
		if (headerExtension is not null)
			children.Add (headerExtension);
		if (descriptors.Length > 0)
			children.Add (AsfTestBuilder.CreateExtendedContentDescriptionObject (descriptors));
		return AsfTestBuilder.CreateWmaFile ([.. children]);
	}

	static byte[] MultiValued () => Wma (
		AsfTestBuilder.CreateHeaderExtensionObject (AsfTestBuilder.CreateMetadataObject (), AsfTestBuilder.CreateMetadataLibraryObject (AsfTestBuilder.CreateMetadataRecord ("MyField", "second"), AsfTestBuilder.CreateMetadataRecord ("MyField", "third"))),
		AsfDescriptor.CreateString ("MyField", "first"));

	static AsfFile Read (byte[] data)
	{
		var result = AsfFile.Read (data);
		Assert.IsTrue (result.IsSuccess, result.Error);
		return result.File!;
	}

	static bool Holds (byte[] file, string text) =>
		file.AsSpan ().IndexOf (Encoding.Unicode.GetBytes (text)) >= 0;

	static void AssertValues (IReadOnlyList<string> actual, params string[] expected) =>
		CollectionAssert.AreEqual (expected, actual.ToArray ());

	// A recording ID 0.7.0 wrote as "MusicBrainz/Recording Id", here only in the Metadata Library, is read, and a set
	// writes Picard's "MusicBrainz/Track Id" and removes the library record (#364).
	[TestMethod]
	public void LegacyRecordingIdInTheLibrary_IsReadAndRemovedOnASet ()
	{
		var original = Wma (AsfTestBuilder.CreateHeaderExtensionObject (AsfTestBuilder.CreateMetadataObject (),
			AsfTestBuilder.CreateMetadataLibraryObject (AsfTestBuilder.CreateMetadataRecord ("MusicBrainz/Recording Id", "old-id"))));
		var file = Read (original);
		Assert.AreEqual ("old-id", file.Tag.MusicBrainzRecordingId);

		file.Tag.MusicBrainzRecordingId = "new-id";
		var saved = file.Render (original);

		Assert.IsFalse (Holds (saved, "old-id"));
		Assert.IsFalse (Holds (saved, "MusicBrainz/Recording Id"));
		AssertValues (Read (saved).Tag.GetCustomField ("MusicBrainz/Track Id"), "new-id");
	}

	[TestMethod]
	public void GetCustomField_ReadsTheValuesInTheMetadataLibrary ()
	{
		var file = Read (MultiValued ());

		AssertValues (file.Tag.GetCustomField ("MyField"), "first", "second", "third");
		AssertValues (file.Tag.GetCustomField ("myfield"), "first", "second", "third");
	}

	[TestMethod]
	public void SetCustomField_ReplacesTheLibraryValues ()
	{
		var original = MultiValued ();
		var file = Read (original);

		Assert.IsTrue (file.Tag.SetCustomField ("MyField", "x"));
		var saved = file.Render (original);

		AssertValues (Read (saved).Tag.GetCustomField ("MyField"), "x");
		Assert.IsFalse (Holds (saved, "second"));
		Assert.IsFalse (Holds (saved, "third"));
	}

	[TestMethod]
	public void RemoveCustomField_RemovesTheLibraryValues ()
	{
		var original = MultiValued ();
		var file = Read (original);

		Assert.IsTrue (file.Tag.RemoveCustomField ("MyField"));
		Assert.AreEqual (0, file.Tag.GetCustomField ("MyField").Count);
		var saved = file.Render (original);

		Assert.AreEqual (0, Read (saved).Tag.GetCustomField ("MyField").Count);
		Assert.IsFalse (Holds (saved, "MyField"));
	}

	[TestMethod]
	public void RemoveCustomField_ValueOnlyInTheLibrary_IsFoundAndRemoved ()
	{
		var original = Wma (AsfTestBuilder.CreateHeaderExtensionObject (AsfTestBuilder.CreateMetadataLibraryObject (AsfTestBuilder.CreateMetadataRecord ("OnlyHere", "v"))));
		var file = Read (original);

		AssertValues (file.Tag.GetCustomField ("OnlyHere"), "v");
		Assert.IsTrue (file.Tag.RemoveCustomField ("OnlyHere"));
		Assert.IsFalse (Holds (file.Render (original), "OnlyHere"));
	}

	[TestMethod]
	public void SetCustomField_SeveralValues_FirstInExtendedContentRestInLibrary ()
	{
		var original = Wma (AsfTestBuilder.CreateHeaderExtensionObject (AsfTestBuilder.CreateMetadataObject ()));
		var file = Read (original);

		Assert.IsTrue (file.Tag.SetCustomField ("MyField", "a", "b", "c"));
		var again = Read (file.Render (original));

		AssertValues (again.Tag.GetCustomField ("MyField"), "a", "b", "c");
		Assert.AreEqual (1, again.Tag.ExtendedContentDescription.Descriptors.Count (d => d.Name == "MyField"));
	}

	[TestMethod]
	public void SetCustomField_SeveralValues_FileWithoutHeaderExtension_GetsOne ()
	{
		var original = Wma (null);
		var file = Read (original);

		Assert.IsTrue (file.Tag.SetCustomField ("MyField", "a", "b"));
		var saved = file.Render (original);
		var again = Read (saved);

		AssertValues (again.Tag.GetCustomField ("MyField"), "a", "b");
		Assert.AreEqual (1, again.Tag.ExtendedContentDescription.Descriptors.Count (d => d.Name == "MyField"));
		Assert.IsTrue (saved.AsSpan ().IndexOf (AsfTestBuilder.HeaderExtensionReserved1) >= 0, "a Header Extension Object was written");

		// ASF spec rev. 01.20.03 §3.4: GUID, Object Size (QWORD), Reserved Field 1 (ASF_Reserved_1),
		// Reserved Field 2 "should be set to 6", Header Extension Data Size = Object Size - 46.
		var at = saved.AsSpan ().IndexOf (AsfGuids.HeaderExtensionObject.Render ().Span);
		Assert.IsTrue (at > 0);
		var objectSize = BinaryPrimitives.ReadUInt64LittleEndian (saved.AsSpan (at + 16));
		CollectionAssert.AreEqual (AsfTestBuilder.HeaderExtensionReserved1, saved.AsSpan (at + 24, 16).ToArray ());
		Assert.AreEqual ((ushort)6, BinaryPrimitives.ReadUInt16LittleEndian (saved.AsSpan (at + 40)));
		Assert.AreEqual (objectSize - 46, BinaryPrimitives.ReadUInt32LittleEndian (saved.AsSpan (at + 42)));
		var library = saved.AsSpan (at + 46).IndexOf (AsfGuids.MetadataLibraryObject.Render ().Span);
		Assert.AreEqual (0, library, "the Metadata Library Object is the extension's only child");
	}

	[TestMethod]
	public void ContentDescriptionName_FirstValueInTheFixedFieldRestInLibrary ()
	{
		var original = Wma (AsfTestBuilder.CreateHeaderExtensionObject (AsfTestBuilder.CreateMetadataLibraryObject (AsfTestBuilder.CreateMetadataRecord ("Author", "Second author"))));
		var file = Read (original);
		AssertValues (file.Tag.GetCustomField ("Author"), "First author", "Second author");

		Assert.IsTrue (file.Tag.SetCustomField ("Author", "A", "B"));
		var again = Read (file.Render (original));

		Assert.AreEqual ("A", again.Tag.Artist);
		AssertValues (again.Tag.GetCustomField ("Author"), "A", "B");
		Assert.IsTrue (again.Tag.RemoveCustomField ("Author"));
		Assert.AreEqual (0, again.Tag.GetCustomField ("Author").Count);
	}

	[TestMethod]
	public void MappedSetter_ReplacesTheLibraryValuesOfItsAttribute ()
	{
		var original = Wma (
			AsfTestBuilder.CreateHeaderExtensionObject (AsfTestBuilder.CreateMetadataLibraryObject (AsfTestBuilder.CreateMetadataRecord ("WM/AlbumTitle", "Old 2"))),
			AsfDescriptor.CreateString ("WM/AlbumTitle", "Old 1"));
		var file = Read (original);

		file.Tag.Album = "New";
		var saved = file.Render (original);

		AssertValues (Read (saved).Tag.GetCustomField ("WM/AlbumTitle"), "New");
		Assert.IsFalse (Holds (saved, "Old 2"));
	}

	[TestMethod]
	public void OtherRecords_AreKept ()
	{
		byte[] other = AsfTestBuilder.CreateMetadataRecord ("Other", "kept");
		byte[] streamOne = AsfTestBuilder.CreateMetadataRecord ("MyField", "stream one", stream: 1);
		byte[] language = AsfTestBuilder.CreateMetadataRecord ("MyField", "other language", first: 1);
		byte[] metadataRecord = AsfTestBuilder.CreateMetadataRecord ("MyField", "metadata stream", stream: 1);
		var original = Wma (
			AsfTestBuilder.CreateHeaderExtensionObject (AsfTestBuilder.CreateMetadataObject (metadataRecord), AsfTestBuilder.CreateMetadataLibraryObject (other, streamOne, AsfTestBuilder.CreateMetadataRecord ("MyField", "second"), language)),
			AsfDescriptor.CreateString ("MyField", "first"));
		var file = Read (original);
		AssertValues (file.Tag.GetCustomField ("MyField"), "first", "second", "other language");

		file.Tag.SetCustomField ("MyField", "x");
		var saved = file.Render (original);

		Assert.IsTrue (saved.AsSpan ().IndexOf (other) >= 0);
		Assert.IsTrue (saved.AsSpan ().IndexOf (streamOne) >= 0, "a stream's record is not the file's");
		Assert.IsTrue (saved.AsSpan ().IndexOf (metadataRecord) >= 0, "a stream's record is not the file's");
		Assert.IsFalse (Holds (saved, "other language"), "every language of the file-level name is replaced");
		AssertValues (Read (saved).Tag.GetCustomField ("MyField"), "x");
	}

	[TestMethod]
	public void NumericLibraryRecords_ReadAsDecimal ()
	{
		var dword = new byte[4];
		BinaryPrimitives.WriteUInt32LittleEndian (dword, 7);
		var original = Wma (AsfTestBuilder.CreateHeaderExtensionObject (AsfTestBuilder.CreateMetadataLibraryObject (
			AsfTestBuilder.CreateRawMetadataRecord ("N", 3, dword),
			AsfTestBuilder.CreateRawMetadataRecord ("N", 5, [9, 0]),
			AsfTestBuilder.CreateRawMetadataRecord ("N", 4, [1, 0, 0, 0, 0, 0, 0, 0]),
			AsfTestBuilder.CreateRawMetadataRecord ("N", 2, [1, 0]),
			AsfTestBuilder.CreateRawMetadataRecord ("N", 1, [1, 2, 3]))));

		AssertValues (Read (original).Tag.GetCustomField ("N"), "7", "9", "1");
	}

	[TestMethod]
	public void UnchangedSave_KeepsTheHeaderExtensionBytes ()
	{
		var original = MultiValued ();
		var extension = AsfTestBuilder.CreateHeaderExtensionObject (AsfTestBuilder.CreateMetadataObject (), AsfTestBuilder.CreateMetadataLibraryObject (AsfTestBuilder.CreateMetadataRecord ("MyField", "second"), AsfTestBuilder.CreateMetadataRecord ("MyField", "third")));
		var file = Read (original);

		file.Tag.Title = "Changed title";
		var saved = file.Render (original);

		Assert.IsTrue (saved.AsSpan ().IndexOf (extension) >= 0);
	}

	[TestMethod]
	public void MalformedLibrary_IsKeptAndIgnored ()
	{
		// Count says two records, the object holds one and a half.
		var library = AsfTestBuilder.CreateMetadataLibraryObject (AsfTestBuilder.CreateMetadataRecord ("MyField", "second"), AsfTestBuilder.CreateMetadataRecord ("Cut", "off"));
		BinaryPrimitives.WriteUInt64LittleEndian (library.AsSpan (16), (ulong)(library.Length - 6));
		var truncated = library.AsSpan (0, library.Length - 6).ToArray ();
		var original = Wma (AsfTestBuilder.CreateHeaderExtensionObject (truncated), AsfDescriptor.CreateString ("MyField", "first"));
		var file = Read (original);

		AssertValues (file.Tag.GetCustomField ("MyField"), "first");
		Assert.IsFalse (file.Tag.SetCustomField ("MyField", "x"), "values the tag cannot see would survive");
		Assert.IsFalse (file.Tag.RemoveCustomField ("MyField"));
		Assert.IsTrue (file.Render (original).AsSpan ().IndexOf (truncated) >= 0);
	}

	[TestMethod]
	public void DuplicateOrShortLibrary_MakesTheExtensionUnreadable ()
	{
		var twice = Wma (AsfTestBuilder.CreateHeaderExtensionObject (AsfTestBuilder.CreateMetadataLibraryObject (AsfTestBuilder.CreateMetadataRecord ("A", "1")), AsfTestBuilder.CreateMetadataLibraryObject (AsfTestBuilder.CreateMetadataRecord ("A", "2"))));
		var empty = Wma (AsfTestBuilder.CreateHeaderExtensionObject (AsfTestBuilder.CreateObject (AsfGuids.MetadataLibraryObject, [])));
		var shortRecord = Wma (AsfTestBuilder.CreateHeaderExtensionObject (AsfTestBuilder.CreateObject (AsfGuids.MetadataObject, [1, 0, 0, 0, 0])));

		foreach (var original in new[] { twice, empty, shortRecord }) {
			var file = Read (original);
			Assert.IsFalse (file.Tag.SetCustomField ("A", "x"));
			Assert.IsFalse (file.Tag.RemoveCustomField ("A"));
			file.Tag.Title = "Still writable";
			var saved = file.Render (original);
			Assert.AreEqual ("Still writable", Read (saved).Tag.Title);
		}
	}

	[TestMethod]
	public void HeaderExtensionChildThatDoesNotFit_MakesTheExtensionUnreadable ()
	{
		// A Metadata Library Object could hide past a child whose size runs off the end.
		var library = AsfTestBuilder.CreateMetadataLibraryObject (AsfTestBuilder.CreateMetadataRecord ("MyField", "second"));
		var oversized = (byte[])library.Clone ();
		BinaryPrimitives.WriteUInt64LittleEndian (oversized.AsSpan (16), 100_000);
		var original = Wma (AsfTestBuilder.CreateHeaderExtensionObject (oversized, library), AsfDescriptor.CreateString ("MyField", "first"));
		var file = Read (original);

		AssertValues (file.Tag.GetCustomField ("MyField"), "first");
		Assert.IsFalse (file.Tag.SetCustomField ("MyField", "x", "y"));
		Assert.IsTrue (file.Render (original).AsSpan ().IndexOf (oversized) >= 0, "the extension is kept as it was");
	}

	[TestMethod]
	public void Clear_RemovesFileLevelRecordsAndKeepsStreamRecords ()
	{
		byte[] streamOne = AsfTestBuilder.CreateMetadataRecord ("IsVBR", "1", stream: 1);
		var original = Wma (AsfTestBuilder.CreateHeaderExtensionObject (AsfTestBuilder.CreateMetadataLibraryObject (AsfTestBuilder.CreateMetadataRecord ("MyField", "second"), streamOne)),
			AsfDescriptor.CreateString ("MyField", "first"));
		var file = Read (original);

		file.Tag.Clear ();
		var saved = file.Render (original);

		Assert.AreEqual (0, Read (saved).Tag.GetCustomField ("MyField").Count);
		Assert.IsTrue (saved.AsSpan ().IndexOf (streamOne) >= 0);
	}
}
