// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Riff;
using TagLibSharp2.Tests.Kit;
using TagLibSharp2.Tests.Kit.Contracts;

namespace TagLibSharp2.Tests.Riff;

/// <summary>
/// A WAV file with two LIST-INFO chunks reads as one list holding the fields of both would: a field the later list
/// holds, an empty one too, replaces the earlier one (#330). ffprobe 9.1 shows title=Second, artist=OnlyFirst, an empty
/// comment and album=OnlySecond for <see cref="Build"/>'s file, and ExifTool 13.71 the same four as the last of each
/// (MediaInfo 26.12 shows "Dropped / Second").
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class WavTwoInfoListTests
{
	static readonly (string, string)[] First = [("INAM", "Dropped"), ("IART", "OnlyFirst"), ("ICMT", "Emptied")];
	static readonly (string, string)[] Second = [("INAM", "Second"), ("ICMT", ""), ("IPRD", "OnlySecond")];

	static readonly string[] MergedIds = ["INAM", "IART", "ICMT", "IPRD"];

	static byte[] Build () => TwoLists (TestBuilders.Riff.InfoData (First), TestBuilders.Riff.InfoData (Second));

	static byte[] TwoLists (byte[] first, byte[] second)
	{
		var wav = TestBuilders.Wav.CreateMinimal (soundBytes: 64);
		wav = TestBuilders.Riff.AppendChunk (wav, TestBuilders.Riff.Chunk ("LIST", first));
		return TestBuilders.Riff.AppendChunk (wav, TestBuilders.Riff.Chunk ("LIST", second));
	}

	static readonly ContractFixture Fixture = new ("wav.two-info", ".wav", Build);

	public static IEnumerable<object[]> ReadRows () => ReadEntry.All.Select (entry => new object[] { entry.Name });

	public static IEnumerable<object[]> SaveRows () =>
		SaveEntry.All.Where (save => save.IsOn (typeof (WavFile))).Select (save => new object[] { save.Name });

	static void AssertMerged (RiffInfoTag? info, params string[] added)
	{
		Assert.IsNotNull (info);
		Assert.AreEqual ("Second", info.Title);
		Assert.AreEqual ("OnlyFirst", info.Artist);
		Assert.AreEqual ("", info.Comment);
		Assert.AreEqual ("OnlySecond", info.Album);
		// Each field in the place it was first read, as a field read again in one list keeps it.
		CollectionAssert.AreEqual (MergedIds.Concat (added).ToArray (), info.FieldIds.ToArray ());
	}

	[TestMethod]
	[DynamicData (nameof (ReadRows))]
	public void Read_TwoInfoLists_TheLaterListWins (string entryName)
	{
		var (file, _) = Fixture.Open (ReadEntry.Named (entryName));

		using (file)
			AssertMerged (((WavFile)file).InfoTag);
	}

	[TestMethod]
	public void Read_TwoInfoLists_ReadsAsOneListOfBoth ()
	{
		var one = TestBuilders.Riff.AppendChunk (
			TestBuilders.Wav.CreateMinimal (soundBytes: 64),
			TestBuilders.Riff.Chunk ("LIST", TestBuilders.Riff.InfoData (First.Concat (Second).ToArray ())));

		var merged = WavFile.Read (one).File!.InfoTag!;

		AssertMerged (merged);
	}

	[TestMethod]
	public void Read_ThreeInfoLists_TheLastListWins ()
	{
		var wav = TestBuilders.Riff.AppendChunk (Build (), TestBuilders.Riff.Chunk ("LIST", TestBuilders.Riff.InfoData (("INAM", "Third"))));

		var info = WavFile.Read (wav).File!.InfoTag!;

		Assert.AreEqual ("Third", info.Title);
		Assert.AreEqual ("OnlySecond", info.Album);
	}

	[TestMethod]
	public void Read_HostileTwoInfoLists_NeverThrows ()
	{
		var valid = Build ();

		Hostile.EveryTruncation (valid, data => MediaFile.ReadFromData (data, "a.wav"));
		Hostile.ByteFlips (valid, data => MediaFile.ReadFromData (data, "a.wav"));
		Hostile.ByteFlips (valid, data => MediaFile.Read (new MemoryStream (data), "a.wav"));
	}

	// A save writes one list. What it holds is what the two lists read as, so every read of the saved file agrees with
	// every read of the source, and a second save changes nothing.
	[TestMethod]
	[DynamicData (nameof (SaveRows))]
	public void Save_TwoInfoLists_WritesOneListThatReadsAsTheTwoDid (string saveName)
	{
		var save = SaveEntry.Named (saveName);
		var (file, files) = Fixture.Open (ReadEntry.PathRead);
		using (file) {
			var result = save.Save (file, Fixture.SourcePath, files);

			Assert.IsTrue (result is { IsSuccess: true }, result?.Error);
		}

		var saved = files.ReadAllBytes (save.Destination (Fixture.SourcePath));
		Assert.AreEqual (1, Bytes.Count (saved, "INFO"u8));
		Assert.AreEqual (0, Bytes.Count (saved, "Dropped"u8));
		Assert.AreEqual (0, Bytes.Count (saved, "Emptied"u8));
		var merged = new ContractFixture ("wav.merged", ".wav", () => saved);
		foreach (var entry in ReadEntry.All) {
			var (reread, _) = merged.Open (entry);
			using (reread)
				AssertMerged (((WavFile)reread).InfoTag);
		}

		var (again, resaved) = merged.SaveElsewhere (_ => { });
		Assert.IsTrue (again.IsSuccess, again.Error);
		CollectionAssert.AreEqual (saved, resaved);
	}

	[TestMethod]
	[DynamicData (nameof (SaveRows))]
	public void Save_AfterAnEdit_KeepsTheLaterListsValues (string saveName)
	{
		var save = SaveEntry.Named (saveName);
		var (file, files) = Fixture.Open (ReadEntry.PathRead);
		using (file) {
			((WavFile)file).InfoTag!.Genre = "Added";

			var result = save.Save (file, Fixture.SourcePath, files);

			Assert.IsTrue (result is { IsSuccess: true }, result?.Error);
		}

		var info = WavFile.Read (files.ReadAllBytes (save.Destination (Fixture.SourcePath))).File!.InfoTag;
		AssertMerged (info, "IGNR");
		Assert.AreEqual ("Added", info!.Genre);
	}

	// Each value as its data bytes without the terminator: not UTF-8 (0xE9), padded with NULs, and read by guess (0x81,
	// which Windows-1252 leaves undefined). The second list's INAM, ICMT and ISBJ replace the first's.
	static readonly (string Id, byte[] Data)[] FirstBytes = [
		("INAM", [.. "First"u8, 0xE9]), ("ICMT", [.. "Caf"u8, 0x81]), ("ISBJ", [.. "Padded"u8, 0, 0, 0]),
		("IART", [.. "Art"u8, 0xE9]), ("ICOP", [.. "Own"u8, 0, 0]), ("IENG", [.. "Eng"u8, 0x81]),
	];

	static readonly (string Id, byte[] Data)[] SecondBytes = [
		("INAM", [.. "Second"u8, 0, 0, 0]), ("ICMT", [.. "Caf"u8, 0x81]), ("ISBJ", [.. "Sub"u8, 0xE9]),
		("IPRD", [.. "Alb"u8, 0xE9]), ("IKEY", [.. "Key"u8, 0, 0]), ("ITCH", [.. "Tec"u8, 0x81]),
	];

	// An edit of another field keeps the bytes of every value it did not change, whichever list held the one read, and
	// writes none of the bytes of a value the later list replaced.
	[TestMethod]
	[DynamicData (nameof (SaveRows))]
	public void Save_AfterAnEdit_KeepsTheBytesOfTheValuesRead (string saveName)
	{
		var fixture = new ContractFixture ("wav.two-info-bytes", ".wav",
			() => TwoLists (TestBuilders.Riff.InfoData (FirstBytes), TestBuilders.Riff.InfoData (SecondBytes)));
		var save = SaveEntry.Named (saveName);
		var (file, files) = fixture.Open (ReadEntry.PathRead);
		using (file) {
			((WavFile)file).InfoTag!.Genre = "Added";

			var result = save.Save (file, fixture.SourcePath, files);

			Assert.IsTrue (result is { IsSuccess: true }, result?.Error);
		}

		var saved = files.ReadAllBytes (save.Destination (fixture.SourcePath));
		var kept = SecondBytes.Concat (FirstBytes.Where (first => SecondBytes.All (second => second.Id != first.Id)));
		foreach (var (id, data) in kept) {
			Assert.AreEqual (1, Bytes.Count (saved, TestBuilders.Riff.Chunk (id, [.. data, 0])), id);
			Assert.AreEqual (1, Bytes.Count (saved, System.Text.Encoding.ASCII.GetBytes (id)), id + " is written once");
		}
	}

	// Setting the later list's field replaces it, and clearing it leaves nothing of either list's value behind.
	[TestMethod]
	[DataRow ("New")]
	[DataRow (null)]
	public void Save_AfterSettingAFieldBothListsHold_WritesNeitherOldValue (string? title)
	{
		var (result, saved) = Fixture.SaveElsewhere (file => ((WavFile)file).InfoTag!.Title = title);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (0, Bytes.Count (saved!, "Dropped"u8));
		// The album, "OnlySecond", is the one place left that spells it.
		Assert.AreEqual (1, Bytes.Count (saved!, "Second"u8));
		Assert.AreEqual (title, WavFile.Read (saved!).File!.InfoTag!.Title);
	}
	// A later empty field takes the earlier one's stored bytes away with its value: the value set again is written
	// anew, not with the padding the first list had.
	[TestMethod]
	public void Save_AfterSettingTheValueALaterListEmptied_WritesItAnew ()
	{
		var fixture = new ContractFixture ("wav.two-info-emptied", ".wav", () => TwoLists (
			TestBuilders.Riff.InfoData (("ICMT", [.. "Pad"u8, 0, 0])),
			TestBuilders.Riff.InfoData (("ICMT", ""))));

		var (result, saved) = fixture.SaveElsewhere (file => ((WavFile)file).InfoTag!.Comment = "Pad");

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (1, Bytes.Count (saved!, TestBuilders.Riff.Chunk ("ICMT", "Pad\0"u8.ToArray ())));
		Assert.AreEqual (0, Bytes.Count (saved!, "Pad\0\0"u8));
	}
}
