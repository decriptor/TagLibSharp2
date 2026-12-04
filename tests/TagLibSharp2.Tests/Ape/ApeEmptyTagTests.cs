// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Tests.Core;

namespace TagLibSharp2.Tests.Ape;

/// <summary>
/// A save writes no APE tag that holds no item (#258): Clear on a file with no tag writes no tag, Clear on a tagged file
/// removes the tag, and an emptied tag is gone from the object after the save, as from a fresh read of the saved file.
/// Every APE carrier: Monkey's Audio, WavPack, Musepack and raw AAC.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Ape")]
public class ApeEmptyTagTests
{
	static readonly string[] Carriers = [".ape", ".wv", ".mpc", ".aac"];
	static readonly string[] Starts = ["tagless", "footer", "header"];
	static readonly string[] Seconds = ["noop", "title", "clear"];

	public static IEnumerable<object[]> Cases =>
		from carrier in Carriers
		from start in Starts
		from second in Seconds
		select new object[] { carrier, start, second };

	/// <summary>{carrier} x {tagless, tag with a footer, tag with a header} x {second edit}: Clear, save, edit, save.</summary>
	[TestMethod]
	[DynamicData (nameof (Cases))]
	public void ClearThenSave_WritesNoTag_AndTheNextSaveIsTheFreshReadsSave (string carrier, string start, string second)
	{
		var audio = ApeTagItemOrderTests.Carrier (carrier, []);
		var original = start == "tagless" ? audio : ApeTagItemOrderTests.Carrier (carrier, ApeTagItemOrderTests.Tag (start == "header", ["Title=T", "Album=A"]));
		var path = "/f" + carrier;
		var files = new MockFileSystem ();
		files.AddFile (path, original);
		var file = (IMediaFile)MediaFile.Read (path, files).File!;

		file.Tag!.Clear ();
		Save (file, files);
		var cell = $"{carrier} {start} {second}";
		CollectionAssert.AreEqual (audio, files.ReadAllBytes (path), $"{cell}: Clear writes no APE tag");
		var fresh = new MockFileSystem ();
		fresh.AddFile (path, files.ReadAllBytes (path));

		Apply (file, second);
		Save (file, files);
		var reread = (IMediaFile)MediaFile.Read (path, fresh).File!;
		Apply (reread, second);
		Save (reread, fresh);

		CollectionAssert.AreEqual (fresh.ReadAllBytes (path), files.ReadAllBytes (path), cell);
	}

	static readonly string[] Emptying = ["title-null", "clear"];
	static readonly string[] Refills = ["title", "custom"];

	public static IEnumerable<object[]> ElsewhereCases =>
		from carrier in Carriers
		from start in Starts.Skip (1)
		from first in Emptying
		from second in Refills
		select new object[] { carrier, start, first, second };

	/// <summary>
	/// {carrier} x {tag with a footer, tag with a header} x {Title = null, Clear} x {title, custom field}, each saved to
	/// another path: the object still describes its source, whose tag it emptied, so a value set next goes into that tag
	/// with the layout it was read with, as a fresh read of the source given both edits writes it (contract suite round 3,
	/// R1).
	/// </summary>
	[TestMethod]
	[DynamicData (nameof (ElsewhereCases))]
	public void EmptyThenSaveElsewhere_TheNextSaveIsTheFreshReadsSave (string carrier, string start, string first, string second)
	{
		var source = ApeTagItemOrderTests.Carrier (carrier, ApeTagItemOrderTests.Tag (start == "header", ["Title=T"]));
		SaveElsewhere.AssertSecondSaveIsFresh (source, carrier, file => Apply (file, first), file => Apply (file, second),
			$"{carrier} {start} {first} {second}");
	}

	static void Apply (IMediaFile file, string step)
	{
		if (step == "title")
			file.Tag!.Title = "New";
		else if (step == "title-null")
			file.Tag!.Title = null;
		else if (step == "custom")
			file.Tag!.SetCustomField ("MYFIELD", "c1");
		else if (step == "clear")
			file.Tag!.Clear ();
	}

	static void Save (IMediaFile file, MockFileSystem files)
	{
		dynamic typed = file;
		FileWriteResult result = typed.SaveToFile ((IFileSystem)files);
		Assert.IsTrue (result.IsSuccess, result.Error);
	}
}
