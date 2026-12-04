// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Riff;
using TagLibSharp2.Tests.Core;

namespace TagLibSharp2.Tests.Riff;

/// <summary>
/// A RIFF INFO list keeps its fields in the order they were read, in WAV and in AVI: a changed value stays in its
/// field's place, and a new field goes after the others, in the order added. A field added after a removal used to
/// take the removed field's place, so a save from the object that saved before and a save from a fresh read of that
/// save wrote the fields in different orders.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public class RiffInfoFieldOrderTests
{
	static readonly (string Id, string Value)[] Stored = [("IART", "Artist"), ("INAM", "Title"), ("ISFT", "Lavf")];

	static readonly (string Name, Action<RiffInfoTag> Apply)[] Edits = [
		("none", _ => { }),
		("set INAM", t => t.Title = "New title"),
		("remove INAM", t => t.Title = null),
		("remove IART", t => t.Artist = null),
		("add IPRD", t => t.Album = "Album"),
		("add ICMT", t => t.Comment = "Comment"),
		("add custom", t => t.SetCustomField ("IXYZ", "x")),
		("remove custom ISFT", t => t.RemoveCustomField ("ISFT")),
		("remove then add", t => { t.Title = null; t.Album = "Album"; }),
	];

	static readonly string[] Formats = ["wav", "avi"];

	public static IEnumerable<object[]> EditPairs =>
		from format in Formats
		from first in Enumerable.Range (0, Edits.Length)
		from second in Enumerable.Range (0, Edits.Length)
		select new object[] { format, first, second };

	/// <summary>
	/// {WAV, AVI} x {first edit} x {second edit}: the object that saved the first edit over its source saves the second
	/// as a fresh read of that file does.
	/// </summary>
	[TestMethod]
	[DynamicData (nameof (EditPairs))]
	public void SaveAfterSave_IsTheFreshReadsSave (string format, int first, int second)
	{
		var files = new MockFileSystem ();
		var path = "/f." + format;
		files.AddFile (path, Build (format));
		var file = Read (format, path, files);
		Edits[first].Apply (InfoTag (file));
		Save (file, files);
		var fresh = new MockFileSystem ();
		fresh.AddFile (path, files.ReadAllBytes (path));

		Edits[second].Apply (InfoTag (file));
		Save (file, files);
		var reread = Read (format, path, fresh);
		Edits[second].Apply (InfoTag (reread));
		Save (reread, fresh);

		var cell = $"{format}: {Edits[first].Name}, then {Edits[second].Name}";
		CollectionAssert.AreEqual (FieldIds (fresh.ReadAllBytes (path), format), FieldIds (files.ReadAllBytes (path), format), cell);
		CollectionAssert.AreEqual (fresh.ReadAllBytes (path), files.ReadAllBytes (path), cell);
	}

	/// <summary>Where each edit puts the fields: a value set stays in its place, and new fields follow the others in the order added.</summary>
	[TestMethod]
	[DataRow ("wav", "set INAM", new[] { "IART", "INAM", "ISFT" })]
	[DataRow ("wav", "remove then add", new[] { "IART", "ISFT", "IPRD" })]
	[DataRow ("avi", "set INAM", new[] { "IART", "INAM", "ISFT" })]
	[DataRow ("avi", "remove then add", new[] { "IART", "ISFT", "IPRD" })]
	public void Edit_PutsFieldsWhereTheRuleSays (string format, string edit, string[] expected)
	{
		var files = new MockFileSystem ();
		var path = "/f." + format;
		files.AddFile (path, Build (format));
		var file = Read (format, path, files);

		Edits.Single (e => e.Name == edit).Apply (InfoTag (file));

		CollectionAssert.AreEqual (expected, InfoTag (file).FieldIds.ToArray (), edit);
		Save (file, files);
		CollectionAssert.AreEqual (expected, FieldIds (files.ReadAllBytes (path), format), edit);
	}

	/// <summary>A field read twice keeps the place of the first and the value of the last, as before.</summary>
	[TestMethod]
	public void DuplicateField_KeepsTheFirstPlaceAndTheLastValue ()
	{
		byte[] list = [.. "INFO"u8, .. "INAM"u8, 2, 0, 0, 0, .. "a\0"u8, .. "IART"u8, 2, 0, 0, 0, .. "b\0"u8, .. "INAM"u8, 2, 0, 0, 0, .. "c\0"u8];

		var tag = RiffInfoTag.Parse (new BinaryData (list))!;

		CollectionAssert.AreEqual ((string[])["INAM", "IART"], tag.FieldIds.ToArray ());
		Assert.AreEqual ("c", tag.Title);
	}

	static byte[] Build (string format)
	{
		if (format == "avi") {
			var builder = new AviTestBuilder ();
			foreach (var (id, value) in Stored)
				builder.Info.Add ((id, value));
			return builder.Build ();
		}

		var wav = WavFile.Read (TestBuilders.Wav.CreateMinimal (soundBytes: 64)).File!;
		wav.InfoTag = new RiffInfoTag ();
		foreach (var (id, value) in Stored)
			wav.InfoTag.SetField (id, value);
		var files = new MockFileSystem ();
		Assert.IsTrue (wav.SaveToFile ("/build.wav", files).IsSuccess);
		return files.ReadAllBytes ("/build.wav");
	}

	static IMediaFile Read (string format, string path, MockFileSystem files) =>
		format == "avi" ? AviFile.ReadFromFile (path, files).File! : WavFile.ReadFromFile (path, files).File!;

	static RiffInfoTag InfoTag (IMediaFile file) => file is AviFile avi ? avi.InfoTag : ((WavFile)file).InfoTag!;

	static void Save (IMediaFile file, MockFileSystem files)
	{
		var result = file is AviFile avi ? avi.SaveToFile (files) : ((WavFile)file).SaveToFile (files);
		Assert.IsTrue (result.IsSuccess, result.Error);
	}

	/// <summary>The field IDs of the file's INFO list, in the order they are stored.</summary>
	static string[] FieldIds (byte[] file, string format)
	{
		var info = format == "avi" ? AviFile.Read (file).File!.InfoTag : WavFile.Read (file).File!.InfoTag;
		return info is null ? [] : [.. info.FieldIds];
	}
}
