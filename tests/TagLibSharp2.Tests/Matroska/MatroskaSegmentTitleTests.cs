// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Matroska;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.Tests.Kit;

namespace TagLibSharp2.Tests.Matroska;

/// <summary>
/// Setting the title also changes the segment title (Info/Title, RFC 9559 §5.1.2.9), which exiftool and MediaInfo
/// show (#210). Info keeps its size, so nothing after it moves: the new title is written in Info when it fits, and
/// otherwise Info/Title is removed and the TITLE tag is the title every reader shows. Null and Clear remove it.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Matroska")]
public class MatroskaSegmentTitleTests
{
	const ulong MuxingApp = 0x4D80;
	const ulong WritingApp = 0x5741;

	// EBML header, then a Segment with Info (scale, title, apps, and a 20-byte Void when asked), and one Cluster.
	static byte[] File (bool voidInInfo = false) => Nesting.Concat (
		Nesting.EbmlElement (0x1A45DFA3, Nesting.EbmlElement (MatroskaIds.DocType, "matroska"u8)),
		Nesting.EbmlElement (MatroskaIds.Segment, Nesting.Concat (
			Nesting.EbmlElement (MatroskaIds.Info, Nesting.Concat (
				Nesting.EbmlElement (MatroskaIds.TimestampScale, [0x0F, 0x42, 0x40]),
				Nesting.EbmlElement (MatroskaIds.SegmentTitle, "OldTitle"u8),
				Nesting.EbmlElement (MuxingApp, "mux"u8),
				Nesting.EbmlElement (WritingApp, "app"u8),
				voidInInfo ? Nesting.EbmlElement (MatroskaIds.Void, new byte[18]) : [])),
			Nesting.EbmlElement (MatroskaIds.Cluster, Nesting.EbmlElement (0xE7, [0x00])))));

	static readonly string[] Edits = ["short", "same", "long", "null", "clear"];
	static readonly string[] Saves = ["render", "path"];
	static readonly byte[] InfoId = [0x15, 0x49, 0xA9, 0x66];

	public static IEnumerable<object[]> Cases =>
		from edit in Edits
		from save in Saves
		select new object[] { edit, save };

	[TestMethod]
	[DynamicData (nameof (Cases))]
	public void TitleEdit_ChangesTheSegmentTitle_AndMovesNothing (string edit, string save)
	{
		var original = File ();
		var files = new MockFileSystem ();
		files.AddFile ("/a.mka", original);
		var file = MatroskaFile.ReadFromFile ("/a.mka", files).File!;
		var expected = edit switch { "short" => "New", "same" => "NewTitle", "long" => new string ('x', 40), _ => null };
		if (edit == "clear")
			file.Tag!.Clear ();
		else
			file.Tag!.Title = expected;

		var saved = save == "render" ? SkipPicturesFixtures.Render (file, original)! : SaveByPath (file, files);

		Assert.AreEqual (expected, MatroskaFile.Read (saved).File!.Tag!.Title, "library title");
		// The segment title is the new title when it fits in Info, and gone otherwise; never the old one.
		var segmentTitle = SegmentTitle (saved);
		Assert.AreNotEqual ("OldTitle", segmentTitle);
		Assert.AreEqual (edit is "short" or "same" ? expected : null, segmentTitle);
		Assert.AreEqual (InfoRange (original), InfoRange (saved), "Info moved or changed size");
	}

	// A Void inside Info is room: a title longer than the old one goes in Info when the Void makes it fit.
	[TestMethod]
	public void LongerTitle_UsesTheVoidInInfo ()
	{
		var original = File (voidInInfo: true);
		var file = MatroskaFile.Read (original).File!;

		file.Tag.Title = "OldTitle and fifteen";
		var saved = SkipPicturesFixtures.Render (file, original)!;

		Assert.AreEqual ("OldTitle and fifteen", SegmentTitle (saved));
		Assert.AreEqual (InfoRange (original), InfoRange (saved));
	}

	static byte[] SaveByPath (MatroskaFile file, MockFileSystem files)
	{
		var result = file.SaveToFile ("/b.mka", files);
		Assert.IsTrue (result.IsSuccess, result.Error);
		return files.ReadAllBytes ("/b.mka");
	}

	// The first Info's offset and length.
	static (int, int) InfoRange (byte[] data)
	{
		var at = data.AsSpan ().IndexOf (InfoId);
		Assert.IsGreaterThanOrEqualTo (0, at);
		Assert.IsTrue (EbmlReader.TryRead (data, at, data.Length, out var info));
		return (at, info.End - at);
	}

	static string? SegmentTitle (byte[] data)
	{
		var (at, length) = InfoRange (data);
		EbmlReader.TryRead (data, at, data.Length, out var info);
		var offset = info.DataOffset;
		while (offset < at + length && EbmlReader.TryRead (data, offset, at + length, out var child)) {
			if (child.Id == MatroskaIds.SegmentTitle)
				return System.Text.Encoding.UTF8.GetString (data, child.DataOffset, (int)child.DataLength);
			offset = child.End;
		}

		return null;
	}
}
