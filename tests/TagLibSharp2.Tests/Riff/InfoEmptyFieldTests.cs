// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Riff;
using TagLibSharp2.Tests.Kit;
using TagLibSharp2.Tests.Kit.Contracts;

namespace TagLibSharp2.Tests.Riff;

/// <summary>
/// An INFO field with no text (no data, one NUL, or several) is a value the caller did not change like any other: an
/// edit of another field writes it back byte for byte, in a WAV list, in the later of two WAV lists, where it replaces
/// the earlier value (#330), and in an AVI list.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class InfoEmptyFieldTests
{
	static readonly string[] Layouts = ["wav", "wav-later-list", "avi"];

	// The field's data: none, one NUL, an odd length (which takes a pad byte) and four NULs.
	static readonly int[] Sizes = [0, 1, 3, 4];

	public static IEnumerable<object[]> Rows () =>
		from layout in Layouts
		from size in Sizes
		select new object[] { layout, size };

	static byte[] List (params (string Id, byte[] Data)[] fields) =>
		TestBuilders.Riff.Chunk ("LIST", [.. "INFO"u8, .. fields.SelectMany (field => TestBuilders.Riff.Chunk (field.Id, field.Data))]);

	static ContractFixture Fixture (string layout, int size)
	{
		var empty = new byte[size];
		return new ContractFixture ($"{layout}.empty-{size}", layout == "avi" ? ".avi" : ".wav", () => {
			if (layout == "avi") {
				var builder = new AviTestBuilder ();
				builder.InfoBytes.Add (("INAM", "Title\0"u8.ToArray ()));
				builder.InfoBytes.Add (("ICMT", empty));
				return builder.Build ();
			}

			var wav = TestBuilders.Wav.CreateMinimal (soundBytes: 64);
			if (layout == "wav")
				return TestBuilders.Riff.AppendChunk (wav, List (("INAM", "Title\0"u8.ToArray ()), ("ICMT", empty)));
			wav = TestBuilders.Riff.AppendChunk (wav, List (("ICMT", "Emptied\0"u8.ToArray ()), ("INAM", "Title\0"u8.ToArray ())));
			return TestBuilders.Riff.AppendChunk (wav, List (("ICMT", empty)));
		});
	}

	static RiffInfoTag Info (IMediaFile file) => file is AviFile avi ? avi.InfoTag! : ((WavFile)file).InfoTag!;

	static RiffInfoTag Reread (string layout, byte[] saved)
	{
		var (file, _) = new ContractFixture ("saved", layout == "avi" ? ".avi" : ".wav", () => saved).Open (ReadEntry.PathRead);
		using (file)
			return Info (file);
	}

	[TestMethod]
	[DynamicData (nameof (Rows))]
	public void Read_AnEmptyField_IsAFieldWithNoText (string layout, int size)
	{
		var (file, _) = Fixture (layout, size).Open (ReadEntry.PathRead);
		using (file) {
			var info = Info (file);

			Assert.AreEqual ("", info.GetField ("ICMT"));
			Assert.AreEqual ("", info.Comment);
			Assert.IsEmpty (info.GetCustomField ("ICMT"));
			Assert.AreEqual ("Title", info.Title);
		}
	}

	[TestMethod]
	[DynamicData (nameof (Rows))]
	public void CopyTo_AnEmptyField_GivesTheTargetNoField (string layout, int size)
	{
		var (file, _) = Fixture (layout, size).Open (ReadEntry.PathRead);
		using (file) {
			var target = new RiffInfoTag { Comment = "Old" };

			Info (file).CopyTo (target);

			Assert.IsNull (target.GetField ("ICMT"));
			Assert.AreEqual ("Title", target.Title);
		}
	}

	[TestMethod]
	[DynamicData (nameof (Rows))]
	public void Save_AfterAnEditOfAnotherField_KeepsTheEmptyFieldsBytes (string layout, int size)
	{
		var (result, saved) = Fixture (layout, size).SaveElsewhere (file => Info (file).Genre = "Added");

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (1, Bytes.Count (saved!, "ICMT"u8));
		Assert.AreEqual (1, Bytes.Count (saved!, [.. "ICMT"u8, (byte)size, 0, 0, 0, .. new byte[size + (size & 1)]]));
		Assert.AreEqual (0, Bytes.Count (saved!, "Emptied"u8));
		var info = Reread (layout, saved!);
		Assert.AreEqual ("", info.Comment);
		Assert.AreEqual ("Added", info.Genre);
	}

	// The object that saved over its source and a fresh read of what it wrote write the same file next.
	[TestMethod]
	[DynamicData (nameof (Rows))]
	public void Save_ASecondTime_WritesTheSameBytes (string layout, int size)
	{
		var fixture = Fixture (layout, size);
		var (file, files) = fixture.Open (ReadEntry.PathRead);
		byte[] first;
		using (file) {
			Info (file).Genre = "Added";
			Assert.IsTrue (SaveEntry.InPlace.Save (file, fixture.SourcePath, files) is { IsSuccess: true });
			first = files.ReadAllBytes (fixture.SourcePath);

			Assert.IsTrue (SaveEntry.InPlace.Save (file, fixture.SourcePath, files) is { IsSuccess: true });

			CollectionAssert.AreEqual (first, files.ReadAllBytes (fixture.SourcePath));
		}

		var (again, resaved) = new ContractFixture ("saved", fixture.Extension, () => first).SaveElsewhere (_ => { });
		Assert.IsTrue (again.IsSuccess, again.Error);
		CollectionAssert.AreEqual (first, resaved);
	}

	public static IEnumerable<object?[]> SetRows () =>
		from row in Rows ()
		from value in new[] { null, "", "New" }
		select new object?[] { row[0], row[1], value };

	// Null and "" remove the field, and a value replaces it: nothing of the empty field's bytes is left.
	[TestMethod]
	[DynamicData (nameof (SetRows))]
	public void Save_AfterSettingTheEmptyField_RemovesOrReplacesIt (string layout, int size, string? value)
	{
		var (result, saved) = Fixture (layout, size).SaveElsewhere (file => Info (file).Comment = value);

		Assert.IsTrue (result.IsSuccess, result.Error);
		var info = Reread (layout, saved!);
		if (string.IsNullOrEmpty (value)) {
			Assert.AreEqual (0, Bytes.Count (saved!, "ICMT"u8));
			Assert.IsNull (info.Comment);
		} else {
			Assert.AreEqual (1, Bytes.Count (saved!, "ICMT"u8));
			Assert.AreEqual (1, Bytes.Count (saved!, TestBuilders.Riff.Chunk ("ICMT", "New\0"u8)));
			Assert.AreEqual (value, info.Comment);
		}

		Assert.AreEqual (0, Bytes.Count (saved!, "Emptied"u8));
		Assert.AreEqual ("Title", info.Title);
	}
}
