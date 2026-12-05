// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Globalization;
using System.Text;
using TagLibSharp2.Core;
using TagLibSharp2.Mp4;
using TagLibSharp2.Tests.Kit;

namespace TagLibSharp2.Tests.Mp4;

/// <summary>
/// Preserved ilst children, freeform names, copyright aliases, and cover types.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Mp4")]
public class Mp4PreservationTests
{
	// Reads must stay linear in the number of ilst children, whatever their kind, because the file is untrusted. Each
	// shape is read with n and 16n children. The item visits the tag counts (Mp4Tag.ItemSteps), which see a lookup or a
	// drop that walks the items read so far, grow at most 1.5 times as fast as the children; the allocations, which see
	// a copy per item, grow linearly. Neither depends on the machine or its load.
	[TestMethod]
	[DoNotParallelize]
	[DataRow ("unknown-then-title")]
	[DataRow ("malformed-title-alternating")]
	[DataRow ("malformed-cover-alternating")]
	[DataRow ("distinct-unknown-types")]
	[DataRow ("distinct-freeforms")]
	[DataRow ("invalid-then-valid-freeforms")]
	[DataRow ("quicktime-items-one-key")]
	[DataRow ("quicktime-distinct-unmapped-keys")]
	public void Read_ManyIlstChildren_VisitsEachChildAConstantNumberOfTimes (string shape)
	{
		const int n = 1000;
		static void Read (byte[] data) => Assert.IsTrue (Mp4File.Read (data).IsSuccess);

		var one = ItemStepsOf (ShapeFile (shape, n), Read);
		var sixteen = ItemStepsOf (ShapeFile (shape, 16 * n), Read);

		AssertVisitsGrowLinearly (shape, n, one, sixteen);
		Bounds.AssertLinearAllocation (count => ShapeFile (shape, count), Read, n);
	}

	// Replacing the tag reads the file's tag again and walks its kept items, so it must stay linear too. Same bounds as
	// above, over a read, a replacement and a render.
	[TestMethod]
	[DoNotParallelize]
	[DataRow ("unknown-then-title", "assign")]
	[DataRow ("distinct-unknown-types", "assign")]
	[DataRow ("distinct-unknown-types", "copy")]
	[DataRow ("distinct-freeforms", "clear")]
	[DataRow ("malformed-title-alternating", "null")]
	[DataRow ("quicktime-distinct-unmapped-keys", "assign")]
	[DataRow ("quicktime-distinct-unmapped-keys", "copy")]
	public void ReplacingTheTag_ManyIlstChildren_VisitsEachChildAConstantNumberOfTimes (string shape, string operation)
	{
		const int n = 1000;
		var plain = TestBuilders.Mp4.CreateMinimalM4a (Mp4CodecType.Aac);
		void Replace (byte[] data)
		{
			var file = Mp4File.Read (data).File!;
			var target = file;
			var bytes = data;
			switch (operation) {
				case "assign":
					file.Tag = new Mp4Tag { Title = "x" };
					break;
				case "clear":
					file.Tag!.Clear ();
					break;
				case "null":
					file.Tag = null;
					break;
				default:
					target = Mp4File.Read (plain).File!;
					target.Tag = file.Tag;
					bytes = plain;
					break;
			}

			Assert.IsFalse (target.Render (bytes).IsEmpty);
		}

		var one = ItemStepsOf (ShapeFile (shape, n), Replace);
		var sixteen = ItemStepsOf (ShapeFile (shape, 16 * n), Replace);

		AssertVisitsGrowLinearly ($"{shape} {operation}", n, one, sixteen);
		Bounds.AssertLinearAllocation (count => ShapeFile (shape, count), Replace, n);
	}

	// Every public operation of a tag, then the render that writes it, visits each item a constant number of times. A
	// loop over the items is counted where it is written (Mp4Tag.ItemSteps): this row set drives each operation a caller
	// has, on three item kinds at n and 16n, so an operation whose loops are not counted fails the lower bound (the
	// render after it walks every item) and one whose counted loops are quadratic fails the upper bound. A copy per item
	// fails the allocation bound.
	static readonly string[] OperationShapes = ["distinct-unknown-types", "distinct-freeforms", "quicktime-distinct-unmapped-keys"];

	static readonly string[] Operations = ["render", "set-title", "set-performers", "set-pictures", "get-custom", "set-custom", "remove-custom", "clear", "assign", "null", "copy"];

	public static IEnumerable<object[]> TagOperations () =>
		from shape in OperationShapes
		from operation in Operations
		select new object[] { shape, operation };

	[TestMethod]
	[DoNotParallelize]
	[DynamicData (nameof (TagOperations))]
	public void EveryTagOperation_ThenARender_VisitsEachItemAConstantNumberOfTimes (string shape, string operation)
	{
		const int n = 1000;
		var plain = TestBuilders.Mp4.CreateMinimalM4a (Mp4CodecType.Aac);
		void OperateAndRender (byte[] data)
		{
			var file = Mp4File.Read (data).File!;
			Mp4Tag.ItemSteps = 0;
			var target = file;
			var bytes = data;
			var tag = file.Tag!;
			switch (operation) {
				case "set-title":
					tag.Title = "x";
					break;
				case "set-performers":
					tag.Performers = ["P1", "P2"];
					break;
				case "set-pictures":
					tag.Pictures = [new TagLibSharp2.Id3.Id3v2.Frames.PictureFrame ("image/png", PictureType.FrontCover, "", new BinaryData ([0x89, 0x50, 0x4E, 0x47]))];
					break;
				case "get-custom":
					_ = tag.GetCustomField ("N7");
					break;
				case "set-custom":
					tag.SetCustomField ("ADDED", "v");
					break;
				case "remove-custom":
					tag.RemoveCustomField ("N7");
					break;
				case "clear":
					tag.Clear ();
					break;
				case "assign":
					file.Tag = new Mp4Tag { Title = "x" };
					break;
				case "null":
					file.Tag = null;
					break;
				case "copy":
					target = Mp4File.Read (plain).File!;
					Mp4Tag.ItemSteps = 0;
					target.Tag = tag;
					bytes = plain;
					break;
			}

			Assert.IsFalse (target.Render (bytes).IsEmpty);
		}

		var one = OperationSteps (ShapeFile (shape, n), OperateAndRender);
		var sixteen = OperationSteps (ShapeFile (shape, 16 * n), OperateAndRender);

		// A Clear leaves no item to visit, so only the upper bound holds for it.
		if (operation == "clear")
			Assert.IsLessThanOrEqualTo (24L * n, sixteen, $"{shape} clear: {sixteen} item visits for {16 * n} children: not linear");
		else
			AssertVisitsGrowLinearly ($"{shape} {operation}", n, one, sixteen);
		Bounds.AssertLinearAllocation (count => ShapeFile (shape, count), OperateAndRender, n);
	}

	// The item visits counted from the point step resets the counter (after its read) to its end.
	static long OperationSteps (byte[] file, Action<byte[]> step)
	{
		step (file);
		return Mp4Tag.ItemSteps;
	}

	// The item visits of one call of step on file.
	static long ItemStepsOf (byte[] file, Action<byte[]> step)
	{
		Mp4Tag.ItemSteps = 0;
		step (file);
		return Mp4Tag.ItemSteps;
	}

	// At least one visit per child, and at most 1.5 times linear from n to 16n children: a walk of the items so far per
	// item is 16 times that.
	static void AssertVisitsGrowLinearly (string what, int n, long one, long sixteen)
	{
		Assert.IsGreaterThanOrEqualTo (n, one, $"{what}: {one} item visits for {n} children: the counter is not counting");
		Assert.IsLessThanOrEqualTo (24 * one, sixteen, $"{what}: {one} item visits for {n} children, {sixteen} for {16 * n}: not linear");
	}

	[TestMethod]
	public void Freeform_NameWithColon_RoundTripsOnTitleSave ()
	{
		const string colonName = "UFIDhttp://www.cddb.com/id3/taginfo1";
		var data = TestBuilders.Mp4.CreateWithIlstAtoms (
			TestBuilders.Mp4.CreateIlstChild ("©nam", 1, Encoding.UTF8.GetBytes ("Old")),
			TestBuilders.Mp4.CreateFreeformAtom ("com.apple.iTunes", colonName, "disc-id"),
			TestBuilders.Mp4.CreateFreeformAtom ("com.apple.iTunes", "ORCHID", "kept"));

		var result = Mp4File.Read (data);
		Assert.IsTrue (result.IsSuccess, result.Error);
		var file = result.File!;
		Assert.AreEqual ("disc-id", file.GetFreeformTag ("com.apple.iTunes", colonName));
		Assert.AreEqual ("kept", file.GetFreeformTag ("com.apple.iTunes", "ORCHID"));

		file.Title = "New";

		var rendered = file.Render (data);
		var reread = Mp4File.Read (rendered.Span);
		Assert.IsTrue (reread.IsSuccess, reread.Error);
		Assert.AreEqual ("New", reread.File!.Title);
		Assert.AreEqual ("disc-id", reread.File.GetFreeformTag ("com.apple.iTunes", colonName));
		Assert.AreEqual ("kept", reread.File.GetFreeformTag ("com.apple.iTunes", "ORCHID"));
		Assert.AreEqual (2, Count (rendered.Span, "----"u8));
	}

	[TestMethod]
	public void Freeform_Set_DropsEmptyPreservedTwin ()
	{
		var valued = TestBuilders.Mp4.CreateFreeformAtom ("com.apple.iTunes", "CUSTOM", "old");
		var empty = TestBuilders.Mp4.CreateFreeformAtomWithoutData ("com.apple.iTunes", "CUSTOM");
		var data = TestBuilders.Mp4.CreateWithIlstAtoms (valued, empty);

		var result = Mp4File.Read (data);
		Assert.IsTrue (result.IsSuccess, result.Error);
		var file = result.File!;
		Assert.AreEqual ("old", file.GetFreeformTag ("com.apple.iTunes", "CUSTOM"));

		file.SetFreeformTag ("com.apple.iTunes", "CUSTOM", "updated");

		var rendered = file.Render (data);
		Assert.AreEqual (1, Count (rendered.Span, "----"u8));
		Assert.AreEqual (1, Count (rendered.Span, "CUSTOM"u8));

		var reread = Mp4File.Read (rendered.Span);
		Assert.IsTrue (reread.IsSuccess, reread.Error);
		Assert.AreEqual ("updated", reread.File!.GetFreeformTag ("com.apple.iTunes", "CUSTOM"));
	}

	[TestMethod]
	public void Copyright_CopyAliasOnly_ReturnsText ()
	{
		var data = TestBuilders.Mp4.CreateWithIlstAtoms (
			TestBuilders.Mp4.CreateIlstChild ("©cpy", 1, Encoding.UTF8.GetBytes ("Alias Only")));

		var result = Mp4File.Read (data);
		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual ("Alias Only", result.File!.Tag!.Copyright);
	}

	[TestMethod]
	public void Copyright_CprtWinsOverCopyAlias ()
	{
		var data = TestBuilders.Mp4.CreateWithIlstAtoms (
			TestBuilders.Mp4.CreateIlstChild ("©cpy", 1, Encoding.UTF8.GetBytes ("Alias")),
			TestBuilders.Mp4.CreateIlstChild ("cprt", 1, Encoding.UTF8.GetBytes ("Standard")));

		var result = Mp4File.Read (data);
		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual ("Standard", result.File!.Tag!.Copyright);
	}

	[TestMethod]
	public void Copyright_Set_WritesCprtAndDropsAlias ()
	{
		var data = TestBuilders.Mp4.CreateWithIlstAtoms (
			TestBuilders.Mp4.CreateIlstChild ("©cpy", 1, Encoding.UTF8.GetBytes ("Alias Only")));

		var result = Mp4File.Read (data);
		Assert.IsTrue (result.IsSuccess, result.Error);
		var file = result.File!;
		file.Tag!.Copyright = "New Rights";

		Assert.AreEqual ("New Rights", file.Tag.Copyright);
		var rendered = file.Render (data);
		Assert.AreEqual (0, Count (rendered.Span, TestBuilders.Mp4.CreateFourCc ("©cpy")));
		Assert.AreEqual (1, Count (rendered.Span, "cprt"u8));

		var reread = Mp4File.Read (rendered.Span);
		Assert.IsTrue (reread.IsSuccess, reread.Error);
		Assert.AreEqual ("New Rights", reread.File!.Tag!.Copyright);
	}

	[TestMethod]
	public void Copyright_Clear_RemovesCprtAndAlias ()
	{
		var data = TestBuilders.Mp4.CreateWithIlstAtoms (
			TestBuilders.Mp4.CreateIlstChild ("©cpy", 1, Encoding.UTF8.GetBytes ("Alias")),
			TestBuilders.Mp4.CreateIlstChild ("cprt", 1, Encoding.UTF8.GetBytes ("Standard")));

		var result = Mp4File.Read (data);
		Assert.IsTrue (result.IsSuccess, result.Error);
		var file = result.File!;
		file.Tag!.Copyright = null;

		Assert.IsNull (file.Tag.Copyright);
		var rendered = file.Render (data);
		Assert.AreEqual (0, Count (rendered.Span, TestBuilders.Mp4.CreateFourCc ("©cpy")));
		Assert.AreEqual (0, Count (rendered.Span, "cprt"u8));

		var reread = Mp4File.Read (rendered.Span);
		Assert.IsTrue (reread.IsSuccess, reread.Error);
		// An ilst with no children is omitted, so the reread tag itself may be absent.
		Assert.IsNull (reread.File!.Tag?.Copyright);
	}

	[TestMethod]
	public void MalformedName_TitleEdit_WritesOneNameAtom ()
	{
		var parsed = TestBuilders.Mp4.CreateIlstChild ("©nam", 1, Encoding.UTF8.GetBytes ("OldTitle"));
		var malformed = TestBuilders.Mp4.CreateBox ("©nam", [0x01, 0x02, 0x03, 0x04]);
		var data = TestBuilders.Mp4.CreateWithIlstAtoms (parsed, malformed);

		var result = Mp4File.Read (data);
		Assert.IsTrue (result.IsSuccess, result.Error);
		var file = result.File!;
		Assert.AreEqual ("OldTitle", file.Title);

		file.Title = "NewTitle";

		var rendered = file.Render (data);
		Assert.AreEqual (1, Count (rendered.Span, TestBuilders.Mp4.CreateFourCc ("©nam")));

		var reread = Mp4File.Read (rendered.Span);
		Assert.IsTrue (reread.IsSuccess, reread.Error);
		Assert.AreEqual ("NewTitle", reread.File!.Title);
	}

	[TestMethod]
	public void NewBmpPicture_RoundTripsAsBmp ()
	{
		var bmp = new byte[] { (byte)'B', (byte)'M', 0x00, 0x00 };
		var data = TestBuilders.Mp4.CreateMinimalM4a (Mp4CodecType.Aac);
		var result = Mp4File.Read (data);
		Assert.IsTrue (result.IsSuccess, result.Error);
		var file = result.File!;
		file.AddPicture (new Mp4Picture ("image/bmp", PictureType.FrontCover, "", new BinaryData (bmp)));

		var rendered = file.Render (data);
		Assert.AreEqual (Mp4AtomMapping.TypeBmp, CoverTypeIndicator (rendered.Span));

		var reread = Mp4File.Read (rendered.Span);
		Assert.IsTrue (reread.IsSuccess, reread.Error);
		Assert.HasCount (1, reread.File!.Pictures);
		Assert.AreEqual ("image/bmp", reread.File.Pictures[0].MimeType);
		CollectionAssert.AreEqual (bmp, reread.File.Pictures[0].PictureData.ToArray ());
	}

	[TestMethod]
	public void NewGifAndUnknownPicture_AreNotWrittenAsPng ()
	{
		var gif = new byte[] { (byte)'G', (byte)'I', (byte)'F', (byte)'8', (byte)'9', (byte)'a' };
		var unknown = new byte[] { 0x01, 0x02, 0x03, 0x04 };
		var data = TestBuilders.Mp4.CreateMinimalM4a (Mp4CodecType.Aac);
		var gifFile = Mp4File.Read (data).File!;
		gifFile.AddPicture (new Mp4Picture ("image/gif", PictureType.FrontCover, "", new BinaryData (gif)));
		var gifRendered = gifFile.Render (data);
		Assert.AreEqual (Mp4AtomMapping.TypeGif, CoverTypeIndicator (gifRendered.Span));
		var gifRead = Mp4File.Read (gifRendered.Span);
		Assert.AreEqual ("image/gif", gifRead.File!.Pictures[0].MimeType);

		var other = Mp4File.Read (data).File!;
		other.AddPicture (new Mp4Picture ("image/tiff", PictureType.FrontCover, "", new BinaryData (unknown)));
		var otherRendered = other.Render (data);
		Assert.AreNotEqual (Mp4AtomMapping.TypePng, CoverTypeIndicator (otherRendered.Span));
		var otherRead = Mp4File.Read (otherRendered.Span);
		Assert.AreNotEqual ("image/png", otherRead.File!.Pictures[0].MimeType);
		Assert.AreEqual ("image/unknown", otherRead.File.Pictures[0].MimeType);
	}

	// Bytes that are not recognised fall back to the MIME type. 0 (no type) is used only when
	// neither identifies the image, because ffmpeg does not expose a type-0 cover.
	[TestMethod]
	[DataRow ("image/jpeg", Mp4AtomMapping.TypeJpeg)]
	[DataRow ("image/JPG", Mp4AtomMapping.TypeJpeg)]
	[DataRow ("image/png", Mp4AtomMapping.TypePng)]
	[DataRow ("image/gif", Mp4AtomMapping.TypeGif)]
	[DataRow ("image/bmp", Mp4AtomMapping.TypeBmp)]
	[DataRow ("image/x-ms-bmp", Mp4AtomMapping.TypeBmp)]
	[DataRow ("image/tiff", Mp4AtomMapping.TypeBinary)]
	[DataRow ("", Mp4AtomMapping.TypeBinary)]
	public void NewPicture_UnrecognisedBytes_FallsBackToMimeType (string mimeType, int expected)
	{
		var junk = new byte[] { 0x01, 0x02, 0x03, 0x04 };
		var data = TestBuilders.Mp4.CreateMinimalM4a (Mp4CodecType.Aac);
		var file = Mp4File.Read (data).File!;
		file.AddPicture (new Mp4Picture (mimeType, PictureType.FrontCover, "", new BinaryData (junk)));

		Assert.AreEqual (expected, CoverTypeIndicator (file.Render (data).Span));
	}

	[TestMethod]
	public void NewPicture_RecognisedBytes_WinOverMimeType ()
	{
		var jpeg = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 };
		var data = TestBuilders.Mp4.CreateMinimalM4a (Mp4CodecType.Aac);
		var file = Mp4File.Read (data).File!;
		file.AddPicture (new Mp4Picture ("image/png", PictureType.FrontCover, "", new BinaryData (jpeg)));

		Assert.AreEqual (Mp4AtomMapping.TypeJpeg, CoverTypeIndicator (file.Render (data).Span));
	}

	[TestMethod]
	[DataRow (true, Mp4AtomMapping.TypeJpeg)]
	[DataRow (false, Mp4AtomMapping.TypePng)]
	public void NewPicture_IsJpegConstructor_WritesThatTypeForUnrecognisedBytes (bool isJpeg, int expected)
	{
		var data = TestBuilders.Mp4.CreateMinimalM4a (Mp4CodecType.Aac);
		var file = Mp4File.Read (data).File!;
		file.AddPicture (new Mp4Picture ([0x01, 0x02, 0x03, 0x04], isJpeg));

		Assert.AreEqual (expected, CoverTypeIndicator (file.Render (data).Span));
	}

	[TestMethod]
	public void ParsedBmp_TitleEdit_KeepsTypeCode ()
	{
		var bmp = new byte[] { (byte)'B', (byte)'M', 0x11, 0x22 };
		var data = TestBuilders.Mp4.CreateWithCoverArt (bmp, Mp4AtomMapping.TypeBmp);
		var result = Mp4File.Read (data);
		Assert.IsTrue (result.IsSuccess, result.Error);
		var file = result.File!;
		Assert.AreEqual ("image/bmp", file.Pictures[0].MimeType);

		file.Title = "Retitled";

		var rendered = file.Render (data);
		Assert.AreEqual (Mp4AtomMapping.TypeBmp, CoverTypeIndicator (rendered.Span));
		var reread = Mp4File.Read (rendered.Span);
		Assert.AreEqual ("image/bmp", reread.File!.Pictures[0].MimeType);
		Assert.AreEqual ("Retitled", reread.File.Title);
	}

	// "US" + packed ISO 639-2/T "eng": a value atom's locale indicator, which says which readers
	// the value is for (https://developer.apple.com/documentation/quicktime-file-format/locale_indicator).
	const uint UsEnglish = 0x555315C7;

	[TestMethod]
	public void UneditedAtoms_NonZeroLocale_KeptOnTitleSave ()
	{
		var copyAlias = TestBuilders.Mp4.CreateIlstChild ("©cpy", 1, Encoding.UTF8.GetBytes ("(c) Alias"), UsEnglish);
		var artist = TestBuilders.Mp4.CreateIlstChild ("©ART", 1, Encoding.UTF8.GetBytes ("Artist"), UsEnglish);
		var freeform = TestBuilders.Mp4.CreateFreeformAtom ("com.apple.iTunes", "MOOD", "Calm", UsEnglish);
		var cover = TestBuilders.Mp4.CreateIlstChild ("covr", Mp4AtomMapping.TypeJpeg, [0xFF, 0xD8, 0xFF, 0xE0], UsEnglish);
		var data = TestBuilders.Mp4.CreateWithIlstAtoms (
			TestBuilders.Mp4.CreateIlstChild ("©nam", 1, Encoding.UTF8.GetBytes ("Old")),
			copyAlias, artist, freeform, cover);

		var file = Mp4File.Read (data).File!;
		Assert.AreEqual ("(c) Alias", file.Tag!.Copyright);
		file.Title = "New";

		var rendered = file.Render (data);
		Assert.AreEqual (1, Count (rendered.Span, copyAlias));
		Assert.AreEqual (1, Count (rendered.Span, artist));
		Assert.AreEqual (1, Count (rendered.Span, freeform));
		Assert.AreEqual (1, Count (rendered.Span, cover));
		Assert.AreEqual ("New", Mp4File.Read (rendered.Span).File!.Title);
	}

	[TestMethod]
	public void EditedAtom_GetsDefaultLocale ()
	{
		var data = TestBuilders.Mp4.CreateWithIlstAtoms (
			TestBuilders.Mp4.CreateIlstChild ("©nam", 1, Encoding.UTF8.GetBytes ("Old"), UsEnglish));

		var file = Mp4File.Read (data).File!;
		file.Title = "New";

		var expected = TestBuilders.Mp4.CreateIlstChild ("©nam", 1, Encoding.UTF8.GetBytes ("New"));
		Assert.AreEqual (1, Count (file.Render (data).Span, expected));
	}

	[TestMethod]
	public void Clear_ThenSet_WritesOnlyTheNewFields ()
	{
		const string mean = "com.apple.iTunes";
		var data = TestBuilders.Mp4.CreateWithIlstAtoms (
			TestBuilders.Mp4.CreateBox ("orch", [0x0A, 0x0B]),
			TestBuilders.Mp4.CreateBox ("©nam", [0x01, 0x02, 0x03, 0x04]),
			TestBuilders.Mp4.CreateIlstChild ("©ART", 1, Encoding.UTF8.GetBytes ("Artist")),
			TestBuilders.Mp4.CreateFreeformAtom (mean, "CUSTOM", "old"),
			TestBuilders.Mp4.CreateFreeformAtom (mean, "OTHER", "gone"),
			TestBuilders.Mp4.CreateFreeformAtomWithoutData (mean, "EMPTYF"));

		var result = Mp4File.Read (data);
		Assert.IsTrue (result.IsSuccess, result.Error);
		var file = result.File!;

		file.Tag!.Clear ();
		file.Title = "New";
		file.SetFreeformTag (mean, "CUSTOM", "again");
		file.SetFreeformTag (mean, "EMPTYF", "filled");

		var rendered = file.Render (data);
		// Clear removes all metadata, including an atom the tag does not map.
		Assert.AreEqual (0, Count (rendered.Span, "orch"u8));
		Assert.AreEqual (1, Count (rendered.Span, TestBuilders.Mp4.CreateFourCc ("©nam")));
		Assert.AreEqual (0, Count (rendered.Span, "Artist"u8));
		Assert.AreEqual (2, Count (rendered.Span, "----"u8));
		Assert.AreEqual (0, Count (rendered.Span, "OTHER"u8));

		var reread = Mp4File.Read (rendered.Span);
		Assert.IsTrue (reread.IsSuccess, reread.Error);
		Assert.AreEqual ("New", reread.File!.Title);
		Assert.AreEqual ("again", reread.File.GetFreeformTag (mean, "CUSTOM"));
		Assert.AreEqual ("filled", reread.File.GetFreeformTag (mean, "EMPTYF"));
		Assert.IsNull (reread.File.Tag!.Artist);
	}

	[TestMethod]
	public void MalformedTitle_TitleCleared_LeavesNoTitleAtom ()
	{
		var data = TestBuilders.Mp4.CreateWithIlstAtoms (
			TestBuilders.Mp4.CreateIlstChild ("©nam", 1, Encoding.UTF8.GetBytes ("OldTitle")),
			TestBuilders.Mp4.CreateBox ("©nam", [0x01, 0x02, 0x03, 0x04]),
			TestBuilders.Mp4.CreateIlstChild ("©ART", 1, Encoding.UTF8.GetBytes ("Artist")));

		var file = Mp4File.Read (data).File!;
		file.Title = null;

		var rendered = file.Render (data);
		Assert.AreEqual (0, Count (rendered.Span, TestBuilders.Mp4.CreateFourCc ("©nam")));
		var reread = Mp4File.Read (rendered.Span);
		Assert.IsTrue (reread.IsSuccess, reread.Error);
		Assert.IsNull (reread.File!.Title);
		Assert.AreEqual ("Artist", reread.File.Tag!.Artist);
	}

	[TestMethod]
	public void Freeform_Remove_DropsEmptyPreservedTwin ()
	{
		const string mean = "com.apple.iTunes";
		var data = TestBuilders.Mp4.CreateWithIlstAtoms (
			TestBuilders.Mp4.CreateFreeformAtom (mean, "CUSTOM", "old"),
			TestBuilders.Mp4.CreateFreeformAtomWithoutData (mean, "CUSTOM"),
			TestBuilders.Mp4.CreateIlstChild ("©ART", 1, Encoding.UTF8.GetBytes ("Artist")));

		var file = Mp4File.Read (data).File!;
		file.SetFreeformTag (mean, "CUSTOM", null);

		var rendered = file.Render (data);
		Assert.AreEqual (0, Count (rendered.Span, "----"u8));
		Assert.AreEqual (0, Count (rendered.Span, "CUSTOM"u8));
	}

	[TestMethod]
	public void MalformedCover_PicturesReplaced_WritesOnlyTheNewCover ()
	{
		var jpeg = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 };
		var data = TestBuilders.Mp4.CreateWithIlstAtoms (
			TestBuilders.Mp4.CreateBox ("covr", [0x01, 0x02, 0x03, 0x04]),
			TestBuilders.Mp4.CreateIlstChild ("©nam", 1, Encoding.UTF8.GetBytes ("T")));

		var replaced = Mp4File.Read (data).File!;
		Assert.IsEmpty (replaced.Pictures);
		replaced.Tag!.Pictures = [new Mp4Picture (jpeg, isJpeg: true)];
		var rendered = replaced.Render (data);
		Assert.AreEqual (1, Count (rendered.Span, "covr"u8));
		var reread = Mp4File.Read (rendered.Span);
		Assert.HasCount (1, reread.File!.Pictures);
		CollectionAssert.AreEqual (jpeg, reread.File.Pictures[0].PictureData.ToArray ());

		var removed = Mp4File.Read (data).File!;
		removed.Tag!.Pictures = [];
		Assert.AreEqual (0, Count (removed.Render (data).Span, "covr"u8));
	}

	[TestMethod]
	public void MalformedCoverAndInvalidFreeforms_TitleSave_KeptByteForByte ()
	{
		var malformedCover = TestBuilders.Mp4.CreateBox ("covr", [0x01, 0x02, 0x03, 0x04]);
		var noData = TestBuilders.Mp4.CreateFreeformAtomWithoutData ("com.apple.iTunes", "EMPTYF");
		var noName = TestBuilders.Mp4.CreateBox ("----", TestBuilders.Mp4.CreateBox ("data", [0, 0, 0, 1, 0, 0, 0, 0, (byte)'x']));
		var data = TestBuilders.Mp4.CreateWithIlstAtoms (
			TestBuilders.Mp4.CreateIlstChild ("©nam", 1, Encoding.UTF8.GetBytes ("Old")),
			malformedCover,
			noData,
			noName);

		var file = Mp4File.Read (data).File!;
		file.Title = "New";

		var rendered = file.Render (data);
		Assert.AreEqual (1, Count (rendered.Span, malformedCover));
		Assert.AreEqual (1, Count (rendered.Span, noData));
		Assert.AreEqual (1, Count (rendered.Span, noName));
		Assert.AreEqual ("New", Mp4File.Read (rendered.Span).File!.Title);
	}

	// A free padding box anywhere in moov (here directly in moov and in trak) goes back as its
	// original bytes, not rebuilt from what its zeros parse as.
	[TestMethod]
	[DataRow ("moov")]
	[DataRow ("trak")]
	public void FreePaddingInMovie_IsKeptByteForByte (string parent)
	{
		var padding = TestBuilders.Mp4.CreateBox ("free", new byte[64]);
		var data = InsertChild (TestBuilders.Mp4.CreateWithIlstAtoms (TestBuilders.Mp4.CreateIlstChild ("©nam", 1, Encoding.UTF8.GetBytes ("T"))), parent, padding);
		var file = Mp4File.Read (data).File!;
		CollectionAssert.AreEqual (data, file.Render (data).ToArray ());

		file.Title = "New";
		Assert.AreEqual (1, Count (file.Render (data).ToArray (), padding));
	}

	// Inserts a box as the first child of the first box of that type (moov, or trak inside it),
	// growing every enclosing box.
	static byte[] InsertChild (byte[] file, string parent, byte[] child)
	{
		var bytes = new List<byte> (file);
		var path = parent == "trak" ? new[] { "moov", "trak" } : new[] { "moov" };
		var starts = new List<int> ();
		var offset = 0;
		var end = bytes.Count;
		foreach (var type in path) {
			while (offset + 8 <= end) {
				var size = (bytes[offset] << 24) | (bytes[offset + 1] << 16) | (bytes[offset + 2] << 8) | bytes[offset + 3];
				if (Encoding.Latin1.GetString ([bytes[offset + 4], bytes[offset + 5], bytes[offset + 6], bytes[offset + 7]]) == type) {
					starts.Add (offset);
					end = offset + size;
					offset += 8;
					break;
				}

				offset += size;
			}
		}

		bytes.InsertRange (offset, child);
		foreach (var start in starts) {
			var size = ((bytes[start] << 24) | (bytes[start + 1] << 16) | (bytes[start + 2] << 8) | bytes[start + 3]) + child.Length;
			bytes[start] = (byte)(size >> 24);
			bytes[start + 1] = (byte)(size >> 16);
			bytes[start + 2] = (byte)(size >> 8);
			bytes[start + 3] = (byte)size;
		}

		return [.. bytes];
	}

	static byte[] ShapeFile (string shape, int count)
	{
		if (!shape.StartsWith ("quicktime-", StringComparison.Ordinal))
			return TestBuilders.Mp4.CreateWithIlstAtoms (IlstShape (shape, count));

		// One key "title" for every item (one property), or a distinct unmapped key per item.
		var keys = new string[count];
		var items = new byte[count][];
		for (var i = 0; i < count; i++) {
			keys[i] = shape == "quicktime-items-one-key" ? "title" : "k" + i.ToString (CultureInfo.InvariantCulture);
			items[i] = TestBuilders.Mp4.CreateMdtaItem ((uint)i + 1, "T");
		}

		return TestBuilders.Mp4.CreateWithMdtaIlst (keys, items);
	}

	static byte[][] IlstShape (string shape, int count)
	{
		var atoms = new byte[count][];
		var half = count / 2;
		var title = TestBuilders.Mp4.CreateIlstChild ("©nam", 1, Encoding.UTF8.GetBytes ("T"));
		var malformedTitle = TestBuilders.Mp4.CreateBox ("©nam", [0x01, 0x02, 0x03, 0x04]);
		var cover = TestBuilders.Mp4.CreateCovrAtom ([0xFF, 0xD8, 0xFF], Mp4AtomMapping.TypeJpeg);
		var malformedCover = TestBuilders.Mp4.CreateBox ("covr", [0x01, 0x02, 0x03, 0x04]);
		for (var i = 0; i < count; i++) {
			atoms[i] = shape switch {
				"unknown-then-title" => i < half ? TestBuilders.Mp4.CreateBox ("orch", new byte[16]) : title,
				"malformed-title-alternating" => i % 2 == 0 ? malformedTitle : title,
				"malformed-cover-alternating" => i % 2 == 0 ? malformedCover : cover,
				"distinct-unknown-types" => TestBuilders.Mp4.CreateBox (DistinctType (i), new byte[16]),
				"distinct-freeforms" => TestBuilders.Mp4.CreateFreeformAtom ("com.example", $"N{i}", "v"),
				"invalid-then-valid-freeforms" => i < half
					? TestBuilders.Mp4.CreateFreeformAtomWithoutData ("com.example", $"E{i}")
					: TestBuilders.Mp4.CreateFreeformAtom ("com.example", $"N{i}", "v"),
				_ => throw new ArgumentOutOfRangeException (nameof (shape), shape, null)
			};
		}

		return atoms;
	}

	// Four Latin-1 characters, none of them a type the parser knows.
	static string DistinctType (int i) => new ([
		(char)('z' - (i / 17576 % 26)),
		(char)('a' + (i / 676 % 26)),
		(char)('a' + (i / 26 % 26)),
		(char)('a' + (i % 26))]);

	static int Count (ReadOnlySpan<byte> data, ReadOnlySpan<byte> pattern)
	{
		var count = 0;
		var start = 0;
		while (start < data.Length) {
			var at = data.Slice (start).IndexOf (pattern);
			if (at < 0)
				break;
			count++;
			start += at + pattern.Length;
		}

		return count;
	}

	static int CoverTypeIndicator (ReadOnlySpan<byte> file)
	{
		var covr = file.IndexOf ("covr"u8);
		Assert.IsTrue (covr >= 4, "covr missing");
		var size = (file[covr - 4] << 24) | (file[covr - 3] << 16) | (file[covr - 2] << 8) | file[covr - 1];
		var box = file.Slice (covr - 4, size);
		var data = box.IndexOf ("data"u8);
		Assert.IsTrue (data >= 4, "covr data atom missing");
		return file[covr - 4 + data + 7];
	}
}
