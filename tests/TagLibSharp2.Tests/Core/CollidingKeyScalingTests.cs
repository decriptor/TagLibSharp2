// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Text;
using TagLibSharp2.Ape;
using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Id3.Id3v2.Frames;
using TagLibSharp2.Image.Exif;
using TagLibSharp2.Image.Tiff;
using TagLibSharp2.Matroska;
using TagLibSharp2.Mp4;
using TagLibSharp2.Tests.Kit;
using TagLibSharp2.Tests.Kit.Contracts;
using TagLibSharp2.Xiph;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// #248: File-controlled keys use comparison-based structures (SortedSet / SortedDictionary) instead of hash-keyed
/// collections so colliding 64-bit integers ((k &lt;&lt; 32) | k) or unrandomized strings cannot degrade reads or saves
/// to quadratic work.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class CollidingKeyScalingTests
{
	// Every (k << 32) | k has 64-bit hash (high ^ low) == 0.
	static ulong ZeroHashUInt64 (uint k) => ((ulong)k << 32) | k;

	static byte[] WideTargetTagElement (ulong level, params byte[][] simpleTags)
	{
		var levelBytes = new byte[8];
		BinaryPrimitives.WriteUInt64BigEndian (levelBytes, level);
		var targets = TestBuilders.Matroska.Master (0x63C0, TestBuilders.Matroska.Element (0x68CA, levelBytes));
		return TestBuilders.Matroska.Master (0x7373, [targets, .. simpleTags]);
	}

	[TestMethod]
	public void MatroskaTag_CollidingTargetTypeValues_CompletesCorrectlyWithinStepBound ()
	{
		const int count = 1500;
		var blocks = new List<byte[]> (count + 1);
		// Base track-level block with TITLE and flat TITLE_SORT.
		blocks.Add (TestBuilders.Matroska.TagElement (30,
			TestBuilders.Matroska.SimpleTag ("TITLE", "Song"),
			TestBuilders.Matroska.SimpleTag ("TITLE_SORT", "Song, The")));

		// Many broader levels whose 64-bit TargetTypeValue all hash to 0, each carrying a flat TITLE_SORT.
		for (uint i = 1; i <= count; i++) {
			var level = ZeroHashUInt64 (i + 100);
			blocks.Add (WideTargetTagElement (level,
				TestBuilders.Matroska.SimpleTag ("TITLE_SORT", "Other")));
		}

		var tagsElement = TestBuilders.Matroska.ElementWithFourOctetSize (0x1254C367, Nesting.Concat ([.. blocks]));
		var segment = TestBuilders.Matroska.ElementWithFourOctetSize (0x18538067, Nesting.Concat (TestBuilders.Matroska.Info (), tagsElement));
		var mkv = TestBuilders.Matroska.Document (segment);

		var read = MatroskaFile.Read (mkv);
		Assert.IsTrue (read.IsSuccess, read.Error);
		Assert.AreEqual ("Song, The", read.File!.Tag!.TitleSort);

		MatroskaTag.LevelSteps = 0;
		MatroskaTag.LevelComparisons = 0;
		read.File.Tag.TitleSort = "Updated Sort";
		var steps = MatroskaTag.LevelSteps;
		var comparisons = MatroskaTag.LevelComparisons;

		Assert.AreEqual ("Updated Sort", read.File.Tag.TitleSort);
		Assert.IsLessThan (10L * count, steps, $"expected linear steps for {count} colliding levels, got {steps}");
		Assert.IsGreaterThan ((long)count, comparisons, "expected SortedSet/SortedDictionary comparisons to be observed");
		Assert.IsLessThan (150L * count, comparisons, $"expected O(N log N) comparisons for {count} colliding levels, got {comparisons}");
		var rendered = read.File.Render (mkv).ToArray ();
		Assert.AreEqual (-1, rendered.AsSpan ().IndexOf ("Other"u8), "all colliding TITLE_SORT levels should have been removed");
	}

	[TestMethod]
	public void FlacTag_CollidingPicturePayloads_StaysLogLinear ()
	{
		// BinaryData.GetHashCode samples only the first 32 and last 32 bytes for Length > 64 (and 6 bytes on netstandard2.0),
		// so payloads differing only in byte [32..35] collide deterministically on every TFM.
		const int count = 1500;
		var flacBytes = TestBuilders.Flac.CreateMinimal ();
		var flac = FlacFile.Read (flacBytes).File!;
		var expectedHash = 0;
		for (var i = 0; i < count; i++) {
			var payload = new byte[68];
			BinaryPrimitives.WriteInt32BigEndian (payload.AsSpan (32), i);
			var data = new BinaryData (payload);
			if (i == 0)
				expectedHash = data.GetHashCode ();
			else
				Assert.AreEqual (expectedHash, data.GetHashCode (), "payloads should share the same BinaryData hash");
			flac.AddPicture (new FlacPicture ("image/png", PictureType.FrontCover, "", data, 0, 0, 0, 0));
		}

		FlacTag.PictureComparisons = 0;
		var pictures = flac.Tag!.Pictures;
		var readComparisons = FlacTag.PictureComparisons;
		Assert.AreEqual (count, pictures.Length);
		Assert.IsGreaterThan ((long)count, readComparisons);
		Assert.IsLessThan (40L * count, readComparisons, $"expected O(N log N) comparisons on FlacTag.Pictures.get, got {readComparisons}");

		FlacTag.PictureComparisons = 0;
		flac.Tag!.Pictures = pictures;
		var writeComparisons = FlacTag.PictureComparisons;
		Assert.AreEqual (count, flac.Pictures.Count);
		Assert.IsGreaterThan ((long)count, writeComparisons);
		Assert.IsLessThan (80L * count, writeComparisons, $"expected O(N log N) comparisons on FlacTag.Pictures.set, got {writeComparisons}");
	}

	[TestMethod]
	public void CombinedTag_CollidingPicturePayloads_StaysLogLinear ()
	{
		const int count = 1500;
		var tag1 = new Id3v2Tag (Id3v2Version.V24);
		var tag2 = new Id3v2Tag (Id3v2Version.V24);
		for (var i = 0; i < count; i++) {
			var payload = new byte[68];
			BinaryPrimitives.WriteInt32BigEndian (payload.AsSpan (32), i);
			var pic = new PictureFrame ("image/png", PictureType.FrontCover, $"d{i}", new BinaryData (payload));
			tag1.AddPicture (pic);
			if (i < 10)
				tag2.AddPicture (new PictureFrame ("image/png", PictureType.FrontCover, $"d{i}", new BinaryData (payload)));
		}

		var combined = new CombinedTag (tag1, tag2);
		CombinedTag.PictureComparisons = 0;
		var merged = combined.Pictures;
		var comparisons = CombinedTag.PictureComparisons;

		Assert.AreEqual (count, merged.Length);
		Assert.IsGreaterThan ((long)count, comparisons);
		Assert.IsLessThan (40L * count, comparisons, $"expected O(N log N) comparisons on CombinedTag.Pictures, got {comparisons}");
	}

	[TestMethod]
	public void OrderedMap_ManyItems_PreservesInsertionAndEditOrder ()
	{
		const int count = 2000;
		var map = new OrderedMap<int> (StringComparer.OrdinalIgnoreCase);
		for (var i = 0; i < count; i++)
			map.Set ($"Key_{i:D4}", i);

		// Replace an early key and add a new one.
		map.Set ("key_0005", -5);
		map.Set ("Key_Last", count);

		var ordered = map.InOrder ();
		Assert.AreEqual (count + 1, ordered.Count);
		Assert.AreEqual ("Key_0000", ordered[0].Key);
		Assert.AreEqual (-5, ordered[5].Value);
		Assert.AreEqual ("Key_Last", ordered[^1].Key);
	}

	[TestMethod]
	public void ApeTag_ManyCustomFields_RoundTripsInOrder ()
	{
		const int count = 1500;
		var tag = new ApeTag ();
		for (var i = 0; i < count; i++)
			tag.SetValue ($"FIELD_{i:D4}", $"Value_{i}");

		var bytes = tag.Render ();
		var parsed = ApeTag.Parse (bytes.Span);
		Assert.IsTrue (parsed.IsSuccess, parsed.Error);
		Assert.AreEqual (count, parsed.Tag!.ItemCount);
		var keys = FieldOrderContract.Order (bytes.ToArray (), ".ape");
		Assert.AreEqual (count, keys.Count);
		for (var i = 0; i < count; i++)
			Assert.AreEqual ($"FIELD_{i:D4}", keys[i]);
		Assert.AreEqual ("Value_0", parsed.Tag.GetValue ("FIELD_0000"));
		Assert.AreEqual ($"Value_{count - 1}", parsed.Tag.GetValue ($"FIELD_{count - 1:D4}"));
	}

	[TestMethod]
	public void Mp4QuickTimeKeys_ManyKeys_ReadsAndResolvesWithoutRegression ()
	{
		const int count = 1500;
		var body = new BinaryDataBuilder ();
		body.AddUInt32BE (0); // version + flags
		body.AddUInt32BE (count + 1);
		var titleName = "com.apple.quicktime.title"u8;
		body.AddUInt32BE ((uint)(8 + titleName.Length));
		body.Add ("mdta"u8);
		body.Add (titleName);
		for (var i = 0; i < count; i++) {
			var name = Encoding.UTF8.GetBytes ($"com.example.key.{i:D4}");
			body.AddUInt32BE ((uint)(8 + name.Length));
			body.Add ("mdta"u8);
			body.Add (name);
		}

		var hdlr = new Mp4Box ("hdlr", new BinaryData ([0, 0, 0, 0, 0, 0, 0, 0, (byte)'m', (byte)'d', (byte)'t', (byte)'a']));
		var keysBox = new Mp4Box ("keys", body.ToBinaryData ());
		var meta = new Mp4Box ("meta", BinaryData.Empty, [hdlr, keysBox]);

		var keys = Mp4QuickTimeKeys.Read (meta);
		Assert.IsNotNull (keys);
		Assert.AreEqual (count + 1, keys.Count);
		Assert.IsTrue (keys.IsTextKey (1));
		Assert.IsTrue (keys.IsTextKey (count + 1));
		// Existing key hit returns its 1-based index; missing key appends at count + 2.
		Assert.AreEqual (1u, keys.IndexFor (Mp4KeyedField.Atom ("©nam")));
		Assert.AreEqual ((uint)(count + 2), keys.IndexFor (Mp4KeyedField.Atom ("©alb")));
	}

	[TestMethod]
	public void InvolvedPeopleFrame_ManyRoles_PreservesUniqueFirstOccurrenceOrder ()
	{
		const int count = 2000;
		var frame = new InvolvedPeopleFrame (InvolvedPeopleFrameType.InvolvedPeople);
		for (var i = 0; i < count; i++)
			frame.Add ($"Role_{i:D4}", $"Person_{i}");
		frame.Add ("role_0000", "DuplicateCase");

		var roles = frame.GetRoles ();
		Assert.AreEqual (count, roles.Count);
		Assert.AreEqual ("Role_0000", roles[0]);
		Assert.AreEqual ($"Role_{count - 1:D4}", roles[^1]);
	}

	[TestMethod]
	public void Mp4ChapterCodec_ManyTrackIds_FindsChaptersWithoutRegression ()
	{
		const int extraTracks = 500;
		const uint chapterTrackId = 999_999u;
		var traks = new List<Mp4Box> (extraTracks + 2);

		// Presentation audio track with tref/chap pointing at chapterTrackId.
		var audioTkhd = new byte[84];
		BinaryPrimitives.WriteUInt32BigEndian (audioTkhd.AsSpan (12), 1u);
		var chapBox = new byte[12];
		BinaryPrimitives.WriteUInt32BigEndian (chapBox.AsSpan (0), 12u);
		"chap"u8.CopyTo (chapBox.AsSpan (4));
		BinaryPrimitives.WriteUInt32BigEndian (chapBox.AsSpan (8), chapterTrackId);
		traks.Add (new Mp4Box ("trak", BinaryData.Empty, [
			new Mp4Box ("tkhd", new BinaryData (audioTkhd)),
			new Mp4Box ("tref", new BinaryData (chapBox)),
		]));

		for (uint i = 10; i < 10 + extraTracks; i++) {
			var tkhd = new byte[84];
			BinaryPrimitives.WriteUInt32BigEndian (tkhd.AsSpan (12), i * 17);
			traks.Add (new Mp4Box ("trak", BinaryData.Empty, [new Mp4Box ("tkhd", new BinaryData (tkhd))]));
		}

		// Text chapter track matching chapterTrackId.
		var chapterTkhd = new byte[84];
		BinaryPrimitives.WriteUInt32BigEndian (chapterTkhd.AsSpan (12), chapterTrackId);
		var hdlr = new byte[24];
		"text"u8.CopyTo (hdlr.AsSpan (8));
		var mdia = new Mp4Box ("mdia", BinaryData.Empty, [new Mp4Box ("hdlr", new BinaryData (hdlr))]);
		traks.Add (new Mp4Box ("trak", BinaryData.Empty, [
			new Mp4Box ("tkhd", new BinaryData (chapterTkhd)),
			mdia,
		]));

		var moov = new Mp4Box ("moov", BinaryData.Empty, traks);
		var found = Mp4ChapterCodec.FindChapterTracks (moov);
		Assert.AreEqual (1, found.Count);
		Assert.AreEqual (chapterTrackId, found[0].Id);
	}

	[TestMethod]
	public void TiffSizeAndIfdGraph_ChainOfIfds_StaysWithinBounds ()
	{
		// Build a classic little-endian TIFF with 64 chained IFDs, the last holding 320x240.
		const int ifdCount = 64;
		var buf = new List<byte> ();
		static void WriteU16LE (List<byte> target, ushort value)
		{
			Span<byte> b = stackalloc byte[2];
			BinaryPrimitives.WriteUInt16LittleEndian (b, value);
			target.Add (b[0]);
			target.Add (b[1]);
		}
		static void WriteU32LE (List<byte> target, uint value)
		{
			Span<byte> b = stackalloc byte[4];
			BinaryPrimitives.WriteUInt32LittleEndian (b, value);
			target.Add (b[0]);
			target.Add (b[1]);
			target.Add (b[2]);
			target.Add (b[3]);
		}

		buf.AddRange ("II"u8);
		WriteU16LE (buf, 42);
		WriteU32LE (buf, 8u); // IFD0 at offset 8

		for (var i = 0; i < ifdCount; i++) {
			var isLast = i == ifdCount - 1;
			ushort entries = isLast ? (ushort)3 : (ushort)0;
			var nextOffset = isLast ? 0u : (uint)(buf.Count + 2 + (entries * 12) + 4);
			WriteU16LE (buf, entries);
			if (isLast) {
				// Tag 254 (NewSubfileType) = 0 (full-resolution image), LONG, count 1
				WriteU16LE (buf, 254);
				WriteU16LE (buf, 4);
				WriteU32LE (buf, 1u);
				WriteU32LE (buf, 0u);
				// Tag 256 (ImageWidth) = 320, SHORT, count 1
				WriteU16LE (buf, 256);
				WriteU16LE (buf, 3);
				WriteU32LE (buf, 1u);
				WriteU32LE (buf, 320u);
				// Tag 257 (ImageHeight) = 240, SHORT, count 1
				WriteU16LE (buf, 257);
				WriteU16LE (buf, 3);
				WriteU32LE (buf, 1u);
				WriteU32LE (buf, 240u);
			}

			WriteU32LE (buf, nextOffset);
		}

		var tiffBytes = buf.ToArray ();
		TiffSize.IfdReads = 0;
		Assert.IsTrue (TiffSize.TryRead (tiffBytes, dng: false, out var props));
		Assert.AreEqual (320, props!.Value.Width);
		Assert.AreEqual (240, props.Value.Height);
		Assert.AreEqual (ifdCount, TiffSize.IfdReads);

		Assert.IsTrue (TiffReader.TryClassic (tiffBytes, out var reader, out var ifd0));
		var graph = IfdGraph.Walk (reader, ifd0);
		Assert.IsFalse (graph.OverBudget);
		Assert.AreEqual (ifdCount, graph.Tables.Count);
		Assert.IsNull (AppleHeadroom.Keep (tiffBytes));
	}
}
