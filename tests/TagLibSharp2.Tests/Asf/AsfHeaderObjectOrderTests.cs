// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Asf;
using TagLibSharp2.Core;
using TagLibSharp2.Tests.Core;

namespace TagLibSharp2.Tests.Asf;

/// <summary>
/// An ASF save writes the header's objects in the order they were read (#257). The Content Description and Extended
/// Content Description Objects are rewritten where they were, so a save with no edit is byte for byte; one the file did
/// not have goes after the others, as before. The specification sets no order for header objects (ASF Specification
/// 01.20.03, Header Object), so the order read is the one kept.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Asf")]
public class AsfHeaderObjectOrderTests
{
	static readonly string[] Entries = ["render", "path", "source"];

	static readonly byte[] FileProperties = AsfTestBuilder.CreateFilePropertiesObject (1000, 128000);
	static readonly byte[] StreamProperties = AsfTestBuilder.CreateAudioStreamPropertiesObject (44100, 2, 16);
	static readonly byte[] Description = AsfTestBuilder.CreateContentDescriptionObject ("Title", "Artist");
	static readonly byte[] Extended = AsfTestBuilder.CreateExtendedContentDescriptionObject (
		AsfDescriptor.CreateString ("WM/AlbumTitle", "Album"));

	/// <summary>Every order of the four objects the file holds.</summary>
	public static IEnumerable<object[]> Orders ()
	{
		foreach (var order in Permutations ([0, 1, 2, 3]))
			yield return [string.Join ("", order)];
	}

	[TestMethod]
	[DynamicData (nameof (Orders))]
	public void NoEditSave_IsByteForByte (string order)
	{
		var original = Build (order);
		var files = new MockFileSystem ();
		files.AddFile ("/f.wma", original);

		foreach (var entry in Entries) {
			var file = entry == "source" ? (AsfFile)MediaFile.Read ("/f.wma", files).File! : AsfFile.ReadFromFile ("/f.wma", files).File!;
			var saved = entry == "render" ? file.Render (original) : Save (file, files);
			CollectionAssert.AreEqual (original, saved, $"{order}, {entry}");
		}
	}

	/// <summary>An edit rewrites the description objects where they were.</summary>
	[TestMethod]
	[DynamicData (nameof (Orders))]
	public void Edit_KeepsEveryObjectInItsPlace (string order)
	{
		var file = AsfFile.Read (Build (order)).File!;
		file.Tag.Title = "A longer title than before";
		file.Tag.Album = "A longer album than before";

		var saved = file.Render (Build (order));

		Assert.AreEqual (string.Join (",", Kinds (Build (order))), string.Join (",", Kinds (saved)), order);
	}

	/// <summary>A description object the file did not have goes after the others.</summary>
	[TestMethod]
	public void NewDescriptionObjects_GoLast ()
	{
		byte[] original = [.. AsfTestBuilder.CreateHeaderObject (StreamProperties, FileProperties), .. AsfTestBuilder.CreateDataObject (0)];
		var file = AsfFile.Read (original).File!;
		file.Tag.Title = "New";
		file.Tag.Album = "New album";

		var saved = file.Render (original);

		CollectionAssert.AreEqual ((string[])["stream", "file", "description", "extended"], Kinds (saved));
	}

	/// <summary>A second copy of a description object (the specification allows one) goes, as before; the first keeps its place.</summary>
	[TestMethod]
	[DataRow ("description")]
	[DataRow ("extended")]
	public void SecondDescriptionObject_IsDropped_TheFirstKeepsItsPlace (string kind)
	{
		var (first, second) = kind == "description"
			? (Description, AsfTestBuilder.CreateContentDescriptionObject ("Other", "Other"))
			: (Extended, AsfTestBuilder.CreateExtendedContentDescriptionObject (AsfDescriptor.CreateString ("WM/AlbumTitle", "Other")));
		byte[] original = [.. AsfTestBuilder.CreateHeaderObject (first, FileProperties, second, StreamProperties), .. AsfTestBuilder.CreateDataObject (0)];
		var file = AsfFile.Read (original).File!;
		file.Tag.Title = "Edited";
		file.Tag.Album = "Edited album";

		var saved = file.Render (original);

		var expected = kind == "description" ? "description,file,stream,extended" : "extended,file,stream,description";
		Assert.AreEqual (expected, string.Join (",", Kinds (saved)), kind);
	}

	static byte[] Save (AsfFile file, MockFileSystem files)
	{
		var result = file.SaveToFile ("/out.wma", files);
		Assert.IsTrue (result.IsSuccess, result.Error);
		return files.ReadAllBytes ("/out.wma");
	}

	static byte[] Build (string order)
	{
		byte[][] objects = [FileProperties, Extended, StreamProperties, Description];
		var header = AsfTestBuilder.CreateHeaderObject ([.. order.Select (c => objects[c - '0'])]);
		return [.. header, .. AsfTestBuilder.CreateDataObject (0)];
	}

	static string[] Kinds (byte[] file)
	{
		var size = (int)BinaryPrimitives.ReadUInt64LittleEndian (file.AsSpan (16));
		var kinds = new List<string> ();
		for (var offset = 30; offset + 24 <= size;) {
			var guid = AsfGuid.Parse (file.AsSpan (offset)).Value;
			kinds.Add (guid == AsfGuids.FilePropertiesObject ? "file"
				: guid == AsfGuids.StreamPropertiesObject ? "stream"
				: guid == AsfGuids.ContentDescriptionObject ? "description"
				: guid == AsfGuids.ExtendedContentDescriptionObject ? "extended"
				: "other");
			offset += (int)BinaryPrimitives.ReadUInt64LittleEndian (file.AsSpan (offset + 16));
		}

		return [.. kinds];
	}

	static IEnumerable<int[]> Permutations (int[] items)
	{
		if (items.Length <= 1) {
			yield return items;
			yield break;
		}

		for (var i = 0; i < items.Length; i++) {
			foreach (var rest in Permutations ([.. items[..i], .. items[(i + 1)..]]))
				yield return [items[i], .. rest];
		}
	}
}
