// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Mpeg;
using TagLibSharp2.Tests.Kit;

namespace TagLibSharp2.Tests.Id3.Id3v2;

/// <summary>
/// One inflation budget per read and per render of an ID3v2 tag, shared by every compressed frame, top-level and
/// embedded (issue #275). A frame past the budget is kept as stored and written back byte for byte, so a crafted tag of
/// many small compressed frames that each declare a large size cannot make a read or a save allocate without bound, and
/// a save never throws on a size the format cannot hold.
/// </summary>
// Allocation bounds: parallel tests share the array pools, so a pool miss caused by another test would count here.
[TestClass]
[DoNotParallelize]
[TestCategory ("Unit")]
[TestCategory ("Id3")]
[TestCategory ("Id3v2")]
public class Id3v2InflateBudgetTests
{
	const int MiB = 1024 * 1024;

	/// <summary>A v2.3 compressed frame body: the 4-byte decompressed size, then the zlib stream.</summary>
	static byte[] Compressed (byte[] content) =>
		TestBuilders.Id3v2.CreateCompressedBody (TestBuilders.Id3v2.CompressZlib (content), content.Length, 3);

	/// <summary><paramref name="count"/> compressed top-level TXXX frames, each inflating to <paramref name="size"/> bytes.</summary>
	static byte[] TopLevel (int count, int size)
	{
		var frames = new List<byte> ();
		for (var i = 0; i < count; i++) {
			byte[] content = [0, .. System.Text.Encoding.ASCII.GetBytes ("d" + i), 0, .. Enumerable.Repeat ((byte)'a', size)];
			frames.AddRange (TestBuilders.Id3v2.CreateFrame ("TXXX", Compressed (content), 3, formatFlags: 0x80));
		}
		return TestBuilders.Id3v2.CreateTag (3, [.. frames]);
	}

	/// <summary>A CHAP holding <paramref name="count"/> compressed text frames of <paramref name="id"/> in UTF-8.</summary>
	static byte[] Embedded (int count, int size, string id)
	{
		var body = Compressed ([3, .. Enumerable.Repeat ((byte)'a', size)]);
		var sub = new List<byte> ();
		for (var i = 0; i < count; i++)
			sub.AddRange (TestBuilders.Id3v2.CreateFrame (id, body, 3, formatFlags: 0x80));
		var chap = TestBuilders.Id3v2.CreateChapterBody ("ch1", 0, 1000, 0xFFFFFFFF, 0xFFFFFFFF, [.. sub]);
		return TestBuilders.Id3v2.CreateTag (3, TestBuilders.Id3v2.CreateFrame ("CHAP", chap, 3));
	}

	/// <summary><paramref name="count"/> CHAPs, each holding one compressed text frame of <paramref name="id"/> in UTF-8.</summary>
	static byte[] Chapters (int count, int size, string id)
	{
		var sub = TestBuilders.Id3v2.CreateFrame (id, Compressed ([3, .. Enumerable.Repeat ((byte)'a', size)]), 3, formatFlags: 0x80);
		var frames = new List<byte> ();
		for (var i = 0; i < count; i++) {
			var chap = TestBuilders.Id3v2.CreateChapterBody ("c" + i, 0, 1000, 0xFFFFFFFF, 0xFFFFFFFF, sub);
			frames.AddRange (TestBuilders.Id3v2.CreateFrame ("CHAP", chap, 3));
		}
		return TestBuilders.Id3v2.CreateTag (3, [.. frames]);
	}

	// The budget is the tag's, not each CHAP's: many CHAPs each holding one compressed title, or one compressed text
	// frame to re-encode, share it on a read and on a save.
	[TestMethod]
	public void ReadAndRender_ManyChaptersWithACompressedFrameEach_ShareOneBudget ()
	{
		foreach (var id in new[] { "TIT2", "TIT3" }) {
			var n = Chapters (16, 4 * MiB, id);
			var fourN = Chapters (64, 4 * MiB, id);
			Id3v2Tag.Read (n);
			var nTag = Id3v2Tag.Read (n).Tag!;
			var fourNTag = Id3v2Tag.Read (fourN).Tag!;
			nTag.Render ();

			var readN = Bounds.LeastAllocated (() => Id3v2Tag.Read (n));
			var readFourN = Bounds.LeastAllocated (() => Id3v2Tag.Read (fourN));
			var renderN = Bounds.LeastAllocated (() => nTag.Render ());
			var renderFourN = Bounds.LeastAllocated (() => fourNTag.Render ());

			Assert.IsLessThan ((long)InflateBudget.PerTag, readFourN - readN, $"{id} read: N {readN} bytes, 4N {readFourN} bytes");
			Assert.IsLessThan ((long)InflateBudget.PerTag, renderFourN - renderN, $"{id} render: N {renderN} bytes, 4N {renderFourN} bytes");
		}
	}

	// A compressed URL frame past the budget is kept as stored, not written back empty.
	[TestMethod]
	public void Save_CompressedUrlFramePastTheBudget_IsWrittenAsStored ()
	{
		var big = Compressed ([0, .. Enumerable.Repeat ((byte)'b', 16 * MiB - 1)]);
		var url = Compressed ("http://a.example/"u8.ToArray ());
		var tag = TestBuilders.Id3v2.CreateTag (3, [
			.. TestBuilders.Id3v2.CreateFrame ("TIT2", big, 3, formatFlags: 0x80), .. TestBuilders.Id3v2.CreateFrame ("TPE1", big, 3, formatFlags: 0x80),
			.. TestBuilders.Id3v2.CreateFrame ("TALB", big, 3, formatFlags: 0x80),
			.. TestBuilders.Id3v2.CreateFrame ("TCOM", big, 3, formatFlags: 0x80), .. TestBuilders.Id3v2.CreateFrame ("WOAR", url, 3, formatFlags: 0x80)]);

		var written = Id3v2WrittenEncodingTests.WrittenFrames (Id3v2Tag.Read (tag).Tag!.Render ().ToArray ());

		CollectionAssert.AreEqual (url, written.Single (f => f.Id == "WOAR").Body);
	}

	// A read inflates at most the budget, however many compressed frames the tag holds: 4N frames allocate less than one
	// budget more than N frames that already fill it, where inflating the 3N more would take several budgets.
	[TestMethod]
	public void Read_ManyCompressedFrames_InflatesWithinOneBudget ()
	{
		var n = TopLevel (16, 4 * MiB);
		var fourN = TopLevel (64, 4 * MiB);
		Id3v2Tag.Read (n);

		var nBytes = Bounds.LeastAllocated (() => Id3v2Tag.Read (n));
		var fourNBytes = Bounds.LeastAllocated (() => Id3v2Tag.Read (fourN));

		Assert.IsLessThan ((long)InflateBudget.PerTag, fourNBytes - nBytes, $"N: {nBytes} bytes, 4N: {fourNBytes} bytes");
	}

	// The embedded titles a read inflates share the tag's budget.
	[TestMethod]
	public void Read_ManyCompressedEmbeddedTitles_InflatesWithinOneBudget ()
	{
		var n = Embedded (16, 4 * MiB, "TIT2");
		var fourN = Embedded (64, 4 * MiB, "TIT2");
		Id3v2Tag.Read (n);

		var nBytes = Bounds.LeastAllocated (() => Id3v2Tag.Read (n));
		var fourNBytes = Bounds.LeastAllocated (() => Id3v2Tag.Read (fourN));

		Assert.IsLessThan ((long)InflateBudget.PerTag, fourNBytes - nBytes, $"N: {nBytes} bytes, 4N: {fourNBytes} bytes");
	}

	// A v2.3 save re-encodes embedded UTF-8 text within one budget; the frames past it are written as stored.
	[TestMethod]
	public void Render_ManyCompressedEmbeddedTextFrames_ReEncodesWithinOneBudget ()
	{
		var n = Id3v2Tag.Read (Embedded (16, 4 * MiB, "TIT3")).Tag!;
		var fourN = Id3v2Tag.Read (Embedded (64, 4 * MiB, "TIT3")).Tag!;
		n.Render ();

		var nBytes = Bounds.LeastAllocated (() => n.Render ());
		var fourNBytes = Bounds.LeastAllocated (() => fourN.Render ());

		Assert.IsLessThan ((long)InflateBudget.PerTag, fourNBytes - nBytes, $"N: {nBytes} bytes, 4N: {fourNBytes} bytes");
	}

	// The reviewer's file: 50 compressed embedded text frames in UTF-8, each declaring 16 MiB, in an 819 KB tag. A read and
	// a save do not throw and write every frame, those past the budget as stored. A read inflates no TIT3 (only titles are
	// decoded); a save re-encodes within the save budget, one frame here. What they allocate is a small multiple of the
	// save budget plus the read budget, and the same for 200 such frames as for 50.
	[TestMethod]
	public void ReadAndSave_FiftyEmbeddedFramesOf16MiB_StayWithinTheBudget ()
	{
		(long Read, long Saved, byte[] Bytes) ReadEditSave (int count)
		{
			// [3] and 16 MiB - 1 characters: exactly the per-frame cap, so each frame alone would inflate.
			byte[] mp3 = [.. Embedded (count, 16 * MiB - 1, "TIT3"), .. new byte[256]];
			byte[] saved = [];
			var read = Bounds.LeastAllocated (() => Mp3File.Read (mp3));
			var all = Bounds.LeastAllocated (() => {
				var file = Mp3File.Read (mp3).File!;
				file.Id3v2Tag!.Album = "edited";
				saved = file.Render (mp3).ToArray ();
			});
			return (read, all, saved);
		}

		var (fiftyRead, fifty, saved) = ReadEditSave (50);
		var (_, twoHundred, _) = ReadEditSave (200);
		Console.WriteLine ($"50 frames: read {fiftyRead} bytes, read+edit+save {fifty} bytes; 200 frames: {twoHundred} bytes");

		// Each byte the save re-encodes is copied about eight times: inflated, decoded to UTF-16 (two bytes a byte),
		// encoded to ISO-8859-1, rendered into its frame, into the temporary tag, into the CHAP and, with the builders'
		// doubling, into the tag and the file. So k = 10.
		const long k = 10;
		Assert.IsLessThan (k * InflateBudget.PerSave + InflateBudget.PerTag, fifty, $"read+edit+save {fifty} bytes");
		// 150 more frames add their input's copies, not their inflation: one more frame re-encoded would add k × 16 MiB.
		Assert.IsLessThan (InflateBudget.PerTag, twoHundred - fifty, $"50 frames: {fifty} bytes, 200 frames: {twoHundred} bytes");
		Assert.IsLessThan (InflateBudget.PerSave + 2L * MiB, saved.Length, $"{saved.Length} bytes saved");
		Assert.AreEqual ("edited", Id3v2Tag.Read (saved).Tag!.Album);
		Assert.AreEqual (50, Id3v2WrittenEncodingTests.WrittenFrames (saved).Count (f => f.Id == "TIT3"), "every embedded frame is written");
	}



	// A compressed top-level frame past the budget is not decoded: it is kept and written back byte for byte.
	[TestMethod]
	public void Save_CompressedFramePastTheBudget_IsWrittenAsStored ()
	{
		var big = Compressed ([0, .. Enumerable.Repeat ((byte)'b', 16 * MiB - 1)]);
		var past = Compressed ([0, .. "x"u8, 0, .. Enumerable.Repeat ((byte)'c', 8)]);
		var tag = TestBuilders.Id3v2.CreateTag (3, [
			.. TestBuilders.Id3v2.CreateFrame ("TIT2", big, 3, formatFlags: 0x80), .. TestBuilders.Id3v2.CreateFrame ("TPE1", big, 3, formatFlags: 0x80),
			.. TestBuilders.Id3v2.CreateFrame ("TALB", big, 3, formatFlags: 0x80),
			.. TestBuilders.Id3v2.CreateFrame ("TCOM", big, 3, formatFlags: 0x80), .. TestBuilders.Id3v2.CreateFrame ("TXXX", past, 3, formatFlags: 0x80)]);

		var read = Id3v2Tag.Read (tag).Tag!;
		var written = Id3v2WrittenEncodingTests.WrittenFrames (read.Render ().ToArray ());

		Assert.AreEqual (16 * MiB - 1, read.Title?.Length, "the first four frames fill the budget and are read");
		var txxx = written.Single (f => f.Id == "TXXX");
		CollectionAssert.AreEqual (past, txxx.Body, "the frame past the budget is written as stored");
	}

	// Ordinary compressed frames read, and re-encode for v2.3 as before (#255, #265).
	[TestMethod]
	public void ReadAndRender_OrdinaryCompressedFrames_RoundTrip ()
	{
		var tag = TestBuilders.Id3v2.CreateTag (3, [
			.. TestBuilders.Id3v2.CreateFrame ("TIT2", Compressed ([0, .. "Song"u8]), 3, formatFlags: 0x80),
			.. TestBuilders.Id3v2.CreateFrame ("TPE1", Compressed ([0, .. "Band"u8]), 3, formatFlags: 0x80)]);

		var read = Id3v2Tag.Read (tag).Tag!;
		var again = Id3v2Tag.Read (read.Render ().ToArray ()).Tag!;

		Assert.AreEqual ("Song", again.Title);
		Assert.AreEqual ("Band", again.Performers.Single ());
	}

	// A frame or tag larger than an ID3v2 size can hold is refused with its own message, never written with a
	// wrapped size or an ArgumentOutOfRangeException from the syncsafe writer.
	[TestMethod]
	public void AddFrameHeader_SizePastSyncSafe_ThrowsTooLarge ()
	{
		using var builder = new BinaryDataBuilder (10);

		var error = Assert.ThrowsExactly<Id3v2TagTooLargeException> (() =>
			Id3v2Tag.AddFrameHeader (builder, "APIC", 0x10000000, Id3v2Version.V24));

		StringAssert.Contains (error.Message, "more than an ID3v2 size can hold");
	}

	// The tag's own size is checked too, before anything is allocated for it: padding that would carry the tag past
	// what its size can hold is refused with the same message.
	[TestMethod]
	public void Render_TagPastSyncSafe_ThrowsTooLarge ()
	{
		var tag = new Id3v2Tag (Id3v2Version.V24) { Title = "t" };

		var error = Assert.ThrowsExactly<Id3v2TagTooLargeException> (() => tag.Render (0x0FFFFFFF, withFooter: false));

		StringAssert.Contains (error.Message, "ID3v2 tag would be");
	}

	public static IEnumerable<object[]> CarrierSaves =>
		from format in Id3v22CarrierBuilder.Formats
		from save in Id3v2WrittenEncodingCarrierTests.Saves
		where save != "render" && Id3v2WrittenEncodingCarrierTests.HasSave (format.Format, save)
		select new object[] { format.Format, format.Extension, save };

	// A save whose ID3v2 tag would be larger than its size can hold fails with the reason, writes nothing, and leaves
	// the object as it was: with the limit back, the same object saves (#275). The limit is lowered for the test.
	[TestMethod]
	[DynamicData (nameof (CarrierSaves))]
	public async Task Save_TagTooLarge_FailsAndWritesNothing (string format, string extension, string save)
	{
		var original = Id3v22CarrierBuilder.Build (format, TestBuilders.Id3v2.CreateTagWithPadding (3, 16));
		var files = new TagLibSharp2.Tests.Core.MockFileSystem ();
		var name = "/file" + extension;
		files.AddFile (name, original);
		var file = (IMediaFile)MediaFile.Read (name, files).File!;
		Id3v22CarrierBuilder.Id3 (file)!.Title = new string ('x', 3000);

		FileWriteResult result;
		using (Id3v2TagTooLargeException.LowerLimit (2000))
			result = await Id3v2WrittenEncodingCarrierTests.SaveResultAsync (file, original, files, name, save);

		Assert.IsFalse (result.IsSuccess, "the save");
		StringAssert.Contains (result.Error!, "more than an ID3v2 size can hold");
		Assert.IsFalse (files.FileExists ("/out"), "nothing written to the destination");
		CollectionAssert.AreEqual (original, files.ReadAllBytes (name), "the source is byte-identical");

		var again = await Id3v2WrittenEncodingCarrierTests.SaveResultAsync (file, original, files, name, save);
		Assert.IsTrue (again.IsSuccess, again.Error);
		var saved = files.ReadAllBytes (save.EndsWith ("in-place", StringComparison.Ordinal) ? name : "/out");
		Assert.AreEqual (3000, Id3v22CarrierBuilder.Id3 (MediaFile.ReadFromData (saved, name).File!)!.Title!.Length);
	}

	// A render of a carrier's bytes cannot return a failure, so it throws the documented InvalidOperationException.
	[TestMethod]
	public void Render_Mp3WithTagTooLarge_ThrowsInvalidOperation ()
	{
		byte[] mp3 = [.. TestBuilders.Id3v2.CreateTagWithPadding (3, 16), .. new byte[256]];
		var file = Mp3File.Read (mp3).File!;
		file.Id3v2Tag!.Title = new string ('x', 3000);

		using (Id3v2TagTooLargeException.LowerLimit (2000)) {
			var error = Assert.Throws<InvalidOperationException> (() => file.Render (mp3));
			StringAssert.Contains (error.Message, "more than an ID3v2 size can hold");
		}
	}

	/// <summary>A v2.3 tag whose one compressed TIT2 declares 16 MiB, about 16 KB stored.</summary>
	static byte[] BombTag () => TestBuilders.Id3v2.CreateTag (3, TestBuilders.Id3v2.CreateFrame ("TIT2", Compressed ([0, .. Enumerable.Repeat ((byte)'a', 16 * MiB - 1)]), 3, formatFlags: 0x80));

	/// <summary>An AIFF with <paramref name="inForm"/> ID3 chunks in its FORM and <paramref name="trailing"/> after it.</summary>
	static byte[] Aiff (int inForm, int trailing)
	{
		var form = TestBuilders.Aiff.CreateMinimal ();
		var chunk = TestBuilders.Aiff.Chunk ("ID3 ", BombTag ());
		for (var i = 0; i < inForm; i++)
			form = TestBuilders.Aiff.AppendChunk (form, chunk);
		for (var i = 0; i < trailing; i++)
			form = [.. form, .. chunk];
		return form;
	}

	/// <summary>A WAV with one id3 chunk in its RIFF and <paramref name="trailing"/> after it.</summary>
	static byte[] Wav (int trailing)
	{
		var chunk = TestBuilders.Riff.Chunk ("id3 ", BombTag ());
		var riff = TestBuilders.Riff.AppendChunk (TestBuilders.Wav.CreateMinimal (), chunk);
		for (var i = 0; i < trailing; i++)
			riff = [.. riff, .. chunk];
		return riff;
	}

	public static IEnumerable<object[]> ManyTagFiles => [
		["AIFF ID3 chunks in the form", ".aif", (Func<int, byte[]>)(n => Aiff (n, 0))],
		["AIFF tag chunks after the form", ".aif", (Func<int, byte[]>)(n => Aiff (1, n))],
		["WAV tag chunks after the RIFF", ".wav", (Func<int, byte[]>)Wav],
	];

	// One budget per file read, shared by every tag chunk it parses (#275): N and 4N chunks whose tags each declare
	// 16 MiB, read from data and from a path, differ by at most the budget, not by 3N tags' worth.
	[TestMethod]
	[DynamicData (nameof (ManyTagFiles))]
	public void Read_FileWithManyTagChunks_InflatesWithinOneBudget (string name, string extension, Func<int, byte[]> build)
	{
		var n = build (4);
		var fourN = build (16);
		var files = new TagLibSharp2.Tests.Core.MockFileSystem ();
		files.AddFile ("/n" + extension, n);
		files.AddFile ("/4n" + extension, fourN);
		MediaFile.ReadFromData (n, "n" + extension);

		var nData = Bounds.LeastAllocated (() => MediaFile.ReadFromData (n, "n" + extension));
		var fourNData = Bounds.LeastAllocated (() => MediaFile.ReadFromData (fourN, "4n" + extension));
		var nPath = Bounds.LeastAllocated (() => MediaFile.Read ("/n" + extension, files));
		var fourNPath = Bounds.LeastAllocated (() => MediaFile.Read ("/4n" + extension, files));

		Assert.IsLessThan ((long)InflateBudget.PerTag, fourNData - nData, $"{name}, data: N {nData} bytes, 4N {fourNData} bytes");
		Assert.IsLessThan ((long)InflateBudget.PerTag, fourNPath - nPath, $"{name}, path: N {nPath} bytes, 4N {fourNPath} bytes");
	}

	// A legitimate tag with a few large compressed frames reads whole within the 64 MiB budget, whatever their order.
	[TestMethod]
	[DataRow ((byte)3)]
	[DataRow ((byte)4)]
	public void Read_FewLargeCompressedFrames_ReadWhole (byte version)
	{
		byte[] Big (int size) => [0, .. "eng"u8, 0, .. Enumerable.Repeat ((byte)'c', size)];
		byte[] F (string id, byte[] content) => TestBuilders.Id3v2.CreateCompressedFrame (id, TestBuilders.Id3v2.CompressZlib (content), content.Length, version);
		byte[] T (byte[] frames) => TestBuilders.Id3v2.CreateTag (version, frames);
		byte[] Picture (byte kind) => [0, .. "image/png"u8, 0, kind, 0, .. Enumerable.Repeat ((byte)'p', 10 * MiB)];

		var commentFirst = Id3v2Tag.Read (T ([.. F ("COMM", Big (16 * MiB - 10)), .. F ("TIT2", [0, .. "Song"u8])])).Tag!;
		var twoLarge = Id3v2Tag.Read (T ([.. F ("TXXX", [0, .. "d"u8, 0, .. Enumerable.Repeat ((byte)'x', 9 * MiB)]),
			.. F ("COMM", Big (9 * MiB)), .. F ("TIT2", [0, .. "Song"u8])])).Tag!;
		var pictures = Id3v2Tag.Read (T ([.. F ("APIC", Picture (3)), .. F ("APIC", Picture (4))])).Tag!;

		Assert.AreEqual ("Song", commentFirst.Title, "16 MiB comment, then the title");
		Assert.AreEqual (16 * MiB - 10, commentFirst.Comment?.Length);
		Assert.AreEqual ("Song", twoLarge.Title, "9 MiB TXXX, 9 MiB comment, then the title");
		Assert.AreEqual (9 * MiB, twoLarge.Comment?.Length);
		Assert.HasCount (2, pictures.Pictures, "two 10 MiB pictures");
	}

	// Past 64 MiB in all, the later compressed frames are kept as stored and written back byte for byte.
	[TestMethod]
	public void ReadAndSave_CompressedFramesPastTheBudget_KeepTheRestAsStored ()
	{
		var frames = new List<byte> ();
		var bodies = new List<byte[]> ();
		for (var i = 0; i < 5; i++) {
			var body = Compressed ([0, .. System.Text.Encoding.ASCII.GetBytes ("d" + i), 0, .. Enumerable.Repeat ((byte)'v', 16 * MiB - 16)]);
			bodies.Add (body);
			frames.AddRange (TestBuilders.Id3v2.CreateFrame ("TXXX", body, 3, formatFlags: 0x80));
		}

		var tag = Id3v2Tag.Read (TestBuilders.Id3v2.CreateTag (3, [.. frames])).Tag!;
		var written = Id3v2WrittenEncodingTests.WrittenFrames (tag.Render ().ToArray ()).Where (f => f.Id == "TXXX").ToList ();

		Assert.HasCount (4, tag.UserTextFrames, "four frames fit the budget");
		Assert.HasCount (5, written);
		CollectionAssert.AreEqual (bodies[4], written[4].Body, "the fifth is written as stored");
	}

	// The v2.3 encoding peek charges a compressed embedded frame once; its conversion takes nothing more, so 12 frames of
	// 1 MiB, 12 MiB in all, are all re-encoded within the 16 MiB save budget (charged twice, 7 would be).
	[TestMethod]
	public void Render_EmbeddedFramesPeekedAndConverted_AreChargedOnce ()
	{
		var tag = Id3v2Tag.Read (Embedded (12, MiB, "TIT3")).Tag!;

		var written = Id3v2WrittenEncodingTests.WrittenFrames (tag.Render ().ToArray ()).Where (f => f.Id == "TIT3").ToList ();

		Assert.HasCount (12, written);
		// Re-encoded: uncompressed, encoding 0 and the text; one kept as stored would be its small compressed body.
		Assert.AreEqual (12, written.Count (f => f.Body.Length == 1 + MiB && f.Body[0] == 0), "frames re-encoded in ISO-8859-1");
	}

	// The save's size check renders the tag only when a bound on its size could pass the limit (#275), so a save renders
	// a tag that fits once, not twice. For a tag with a 10 MiB cover the check allocates nothing (measured: 0 bytes): the
	// bound is arithmetic on the frames' sizes and rents nothing from the array pool, so the pool's state cannot change
	// the count.
	// A check that rendered the tag would allocate the cover twice over, 20 MiB, in arrays that are never pooled (the
	// picture frame's content and the rendered tag): measured with the check made to render, 20,973,560 bytes. The
	// bound, 64 KiB, is 320 times under that.
	[TestMethod]
	[DataRow ((byte)3)]
	[DataRow ((byte)4)]
	public void SizeCheck_LargeCoverThatFits_DoesNotRenderTheTag (byte version)
	{
		var cover = new byte[10 * MiB];
		cover[0] = 0xFF; cover[1] = 0xD8;
		var written = new Id3v2Tag ((Id3v2Version)version) { Title = "Title" };
		written.AddPicture (new TagLibSharp2.Id3.Id3v2.Frames.PictureFrame ("image/jpeg", PictureType.FrontCover, "", cover));
		var tag = Id3v2Tag.Read (written.Render ().Span).Tag!;
		Assert.HasCount (1, tag.Pictures);
		Assert.IsNull (Id3v2Tag.SizeRefusal (tag), "the tag fits, and the first call pays for anything one-off");

		var check = Bounds.AllocatedBytes (() => Id3v2Tag.SizeRefusal (tag));

		Assert.IsLessThan (64 * 1024, check, $"the size check allocated {check} bytes");
	}

	// Main's end-to-end check, as it was: the save of an edited file allocates one render of the tag and the copy of
	// the audio, not a second render. It compares two allocation measurements, and what each one counts depends on
	// which buffers the shared array pool happens to hold, so it has failed on a loaded machine (#382). It is therefore
	// in the Nightly category, which the pull-request run leaves out (--filter "TestCategory!=Nightly");
	// Save_LargeCover_WithThePoolEmptied_AllocatesOneRender below makes the same check with the pool in a known state.
	[TestMethod]
	[TestCategory ("Nightly")]
	[DataRow ((byte)3)]
	[DataRow ((byte)4)]
	public void Save_LargeCover_DoesNotRenderTheTagTwice (byte version)
	{
		var cover = new byte[10 * MiB];
		cover[0] = 0xFF; cover[1] = 0xD8;
		var tag = new Id3v2Tag ((Id3v2Version)version);
		tag.AddPicture (new TagLibSharp2.Id3.Id3v2.Frames.PictureFrame ("image/jpeg", PictureType.FrontCover, "", cover));
		var directory = Directory.CreateTempSubdirectory ("tls2-275-");
		try {
			var path = Path.Combine (directory.FullName, "in.mp3");
			File.WriteAllBytes (path, [.. tag.Render ().ToArray (), .. new byte[4096]]);
			var file = Mp3File.ReadFromFile (path).File!;
			file.Title = "warm";
			Assert.IsTrue (file.SaveToFile (Path.Combine (directory.FullName, "warm.mp3")).IsSuccess);
			file.Title = "edited";
			var render = Bounds.LeastAllocated (() => file.Id3v2Tag!.Render ());

			var check = Bounds.LeastAllocated (() => Assert.IsNull (Id3v2Tag.SizeRefusal (file.Id3v2Tag)));
			var save = Bounds.LeastAllocated (() => Assert.IsTrue (file.SaveToFile (Path.Combine (directory.FullName, "out.mp3")).IsSuccess));

			Assert.IsLessThan (64 * 1024, check, $"the size check allocated {check} bytes");
			Assert.IsLessThan (render + 2 * MiB, save, $"render {render} bytes, save {save} bytes");
		} finally {
			directory.Delete (recursive: true);
		}
	}

	// Rents from every bucket of the shared byte pool, 16 bytes to 32 MiB, until the rent allocates: a rent that finds
	// a pooled array allocates nothing, so one that allocates found the bucket empty. While the arrays are held, every
	// first rent of a size allocates, whatever ran before.
	static List<byte[]> EmptyTheSharedPool ()
	{
		var held = new List<byte[]> (1024);
		for (var size = 16; size <= 32 * MiB; size *= 2) {
			long allocated;
			do {
				var before = GC.GetAllocatedBytesForCurrentThread ();
				var rented = System.Buffers.ArrayPool<byte>.Shared.Rent (size);
				allocated = GC.GetAllocatedBytesForCurrentThread () - before;
				held.Add (rented);
			} while (allocated < size);
		}

		return held;
	}

	// The same end-to-end check with the pool's state taken out of the measurement (#382): with every bucket emptied
	// and held, each buffer the render or the save rents is allocated, whatever ran before, so the two counts compare.
	// Measured, net10.0 Release, over five runs: the render 37,750,776 to 37,758,392 bytes, the save 71,552 to 78,856
	// bytes more (the copy buffer and the file streams). A second render of the tag in the save allocates the cover
	// twice more, in arrays that are never pooled (the picture frame's content and the rendered tag): measured with a
	// render added to the plan, and then to the write instead, the save is 21,037,768 to 21,045,160 bytes over one
	// render. The margin, 1 MiB, is thirteen times the measured difference and a twentieth of a second render.
	[TestMethod]
	[DataRow ((byte)3)]
	[DataRow ((byte)4)]
	public void Save_LargeCover_WithThePoolEmptied_AllocatesOneRender (byte version)
	{
		var cover = new byte[10 * MiB];
		cover[0] = 0xFF; cover[1] = 0xD8;
		var tag = new Id3v2Tag ((Id3v2Version)version);
		tag.AddPicture (new TagLibSharp2.Id3.Id3v2.Frames.PictureFrame ("image/jpeg", PictureType.FrontCover, "", cover));
		var directory = Directory.CreateTempSubdirectory ("tls2-275-");
		try {
			var path = Path.Combine (directory.FullName, "in.mp3");
			File.WriteAllBytes (path, [.. tag.Render ().ToArray (), .. new byte[4096]]);
			var file = Mp3File.ReadFromFile (path).File!;
			file.Title = "warm";
			Assert.IsTrue (file.SaveToFile (Path.Combine (directory.FullName, "warm.mp3")).IsSuccess);
			file.Title = "edited";

			var held = EmptyTheSharedPool ();
			var render = Bounds.AllocatedBytes (() => file.Id3v2Tag!.Render ());
			held.ForEach (a => System.Buffers.ArrayPool<byte>.Shared.Return (a));
			held = EmptyTheSharedPool ();
			var save = Bounds.AllocatedBytes (() => Assert.IsTrue (file.SaveToFile (Path.Combine (directory.FullName, "out.mp3")).IsSuccess));
			held.ForEach (a => System.Buffers.ArrayPool<byte>.Shared.Return (a));

			Assert.IsGreaterThan (10 * MiB, render, "one render holds the 10 MiB cover");
			Assert.IsLessThan (render + MiB, save, $"render {render} bytes, save {save} bytes");
		} finally {
			directory.Delete (recursive: true);
		}
	}

	const int Large = 100_000;
	// Wide text: three UTF-8 bytes a character, and nine in a URL's percent-encoding (#266).
	static readonly string LongText = new ('\u65E5', Large);

	/// <summary>Each kind of frame the save's size bound counts, holding about <see cref="Large"/> bytes or characters.</summary>
	public static IEnumerable<object[]> LargeFrames => new (string Name, Action<Id3v2Tag> Add)[] {
		("text frame", t => t.Title = LongText),
		("picture", t => t.AddPicture (new TagLibSharp2.Id3.Id3v2.Frames.PictureFrame ("image/jpeg", PictureType.FrontCover, "", new byte[Large]))),
		("picture description", t => t.AddPicture (new TagLibSharp2.Id3.Id3v2.Frames.PictureFrame ("image/jpeg", PictureType.FrontCover, LongText, new byte[1]))),
		("comment", t => t.Comment = LongText),
		("comment description", t => t.AddComment (new TagLibSharp2.Id3.Id3v2.Frames.CommentFrame ("c", "eng", LongText))),
		("lyrics", t => t.Lyrics = LongText),
		("lyrics description", t => t.AddLyrics (new TagLibSharp2.Id3.Id3v2.Frames.LyricsFrame ("l", "eng", LongText))),
		("user text", t => t.SetUserText ("d", LongText)),
		("user text description", t => t.SetUserText (LongText, "v")),
		("unique file ID owner", t => t.AddUniqueFileId (new TagLibSharp2.Id3.Id3v2.Frames.UniqueFileIdFrame (LongText, [1]))),
		("involved people", t => { var f = new TagLibSharp2.Id3.Id3v2.Frames.InvolvedPeopleFrame (TagLibSharp2.Id3.Id3v2.Frames.InvolvedPeopleFrameType.InvolvedPeople); f.Add (LongText, "p"); t.AddInvolvedPeopleFrame (f); }),
		("involved person", t => { var f = new TagLibSharp2.Id3.Id3v2.Frames.InvolvedPeopleFrame (TagLibSharp2.Id3.Id3v2.Frames.InvolvedPeopleFrameType.InvolvedPeople); f.Add ("r", LongText); t.AddInvolvedPeopleFrame (f); }),
		("rating email", t => t.SetPopularimeter (LongText, 5)),
		("URL", t => t.SetUrl ("WOAR", LongText)),
		("user URL", t => t.SetUserUrl ("d", LongText)),
		("user URL description", t => t.SetUserUrl (LongText, "http://a/")),
		("synchronised lyrics description", t => t.AddSyncLyrics (new TagLibSharp2.Id3.Id3v2.Frames.SyncLyricsFrame { Description = LongText })),
		("synchronised lyrics item", t => { var f = new TagLibSharp2.Id3.Id3v2.Frames.SyncLyricsFrame (); f.AddSyncItem (LongText, 1); t.AddSyncLyrics (f); }),
		("object", t => t.AddGeneralObject (new TagLibSharp2.Id3.Id3v2.Frames.GeneralObjectFrame ("x/y", "f", "d", new BinaryData (new byte[Large])))),
		("object file name", t => t.AddGeneralObject (new TagLibSharp2.Id3.Id3v2.Frames.GeneralObjectFrame ("x/y", LongText, "d", new BinaryData ([1])))),
		("object description", t => t.AddGeneralObject (new TagLibSharp2.Id3.Id3v2.Frames.GeneralObjectFrame ("x/y", "f", LongText, new BinaryData ([1])))),
		("private data", t => t.AddPrivateFrame (new TagLibSharp2.Id3.Id3v2.Frames.PrivateFrame ("o", new BinaryData (new byte[Large])))),
		("private owner", t => t.AddPrivateFrame (new TagLibSharp2.Id3.Id3v2.Frames.PrivateFrame (LongText, new BinaryData ([1])))),
		("chapter title", t => t.AddChapter (new TagLibSharp2.Id3.Id3v2.Frames.ChapterFrame ("c", 0, 1) { Title = LongText })),
		("chapter element ID", t => t.AddChapter (new TagLibSharp2.Id3.Id3v2.Frames.ChapterFrame (LongText, 0, 1))),
		("contents title", t => t.AddTableOfContents (new TagLibSharp2.Id3.Id3v2.Frames.TableOfContentsFrame ("t") { Title = LongText })),
		("contents element ID", t => t.AddTableOfContents (new TagLibSharp2.Id3.Id3v2.Frames.TableOfContentsFrame (LongText))),
		("contents child", t => { var f = new TagLibSharp2.Id3.Id3v2.Frames.TableOfContentsFrame ("t"); f.AddChildElement (LongText); t.AddTableOfContents (f); }),
	}.Select (r => new object[] { r.Name, r.Add });

	// The save's size bound counts every kind of frame: it is at least what a tag holding one large frame of the kind
	// renders to, and with the limit below that the check refuses the tag, where a bound that left the frame out would
	// let the save throw (#275). With a CHAP or CTOC the bound also holds the inflation budget its re-encoding may add.
	[TestMethod]
	[DynamicData (nameof (LargeFrames))]
	public void SizeRefusal_LargeFrameOfEachKind_IsRefusedBelowItsSize (string name, Action<Id3v2Tag> add)
	{
		var tag = new Id3v2Tag (Id3v2Version.V24);
		add (tag);
		var chapters = tag.ChapterFrames.Count + tag.TableOfContentsFrames.Count > 0;
		var rendered = tag.Render ().Length;
		Assert.IsGreaterThan (Large / 2, rendered, name);

		Assert.IsGreaterThanOrEqualTo ((long)rendered + (chapters ? InflateBudget.PerSave : 0), tag.SizeBound (), name + ": the bound");
		if (chapters)
			return;
		using (Id3v2TagTooLargeException.LowerLimit (rendered - Id3v2Header.HeaderSize - 1))
			Assert.IsNotNull (Id3v2Tag.SizeRefusal (tag), name);
	}

	// An unread frame, kept as stored, counts too.
	[TestMethod]
	public void SizeRefusal_LargeUnreadFrame_IsRefusedBelowItsSize ()
	{
		var tag = Id3v2Tag.Read (TestBuilders.Id3v2.CreateTag (3, TestBuilders.Id3v2.CreateFrame ("ZZZZ", new byte[Large], 3))).Tag!;
		var rendered = tag.Render ().Length;

		using (Id3v2TagTooLargeException.LowerLimit (rendered - Id3v2Header.HeaderSize - 1))
			Assert.IsNotNull (Id3v2Tag.SizeRefusal (tag));
	}

	// A CHAP embedding a large UTF-8 frame that a v2.3 save re-encodes in UTF-16, twice its size (#275 review 7): the
	// save's size bound counts what the re-encode can write, so with the limit between the stored and the re-encoded
	// size the save fails with a result, and does not throw.
	[TestMethod]
	public void Save_ChapterEmbeddingLargeUtf8Frame_BoundsTheReEncodeAndFails ()
	{
		var stored = 80 * MiB;
		byte[] text = [3, .. Enumerable.Repeat ((byte)'a', stored - 4), 0xE6, 0x97, 0xA5];
		var chap = TestBuilders.Id3v2.CreateChapterBody ("ch1", 0, 1000, 0xFFFFFFFF, 0xFFFFFFFF, TestBuilders.Id3v2.CreateFrame ("TIT3", text, 3));
		byte[] mp3 = [.. TestBuilders.Id3v2.CreateTag (3, TestBuilders.Id3v2.CreateFrame ("CHAP", chap, 3)), .. new byte[256]];
		var files = new TagLibSharp2.Tests.Core.MockFileSystem ();
		files.AddFile ("/in.mp3", mp3);
		var file = Mp3File.ReadFromFile ("/in.mp3", files).File!;
		file.Title = "edited";
		var rendered = file.Id3v2Tag!.Render ().Length;
		Assert.IsGreaterThan (2L * stored - MiB, rendered, "the re-encode doubles the frame");

		Assert.IsGreaterThanOrEqualTo ((long)rendered, file.Id3v2Tag.SizeBound (), "the bound");
		FileWriteResult result;
		using (Id3v2TagTooLargeException.LowerLimit (150L * MiB))
			result = file.SaveToFile ("/out.mp3", files);
		Assert.IsFalse (result.IsSuccess);
		StringAssert.Contains (result.Error!, $"({150L * MiB})", "the message quotes the limit in force");
		Assert.IsFalse (files.FileExists ("/out.mp3"));
	}

	// An AIFF keeps the last ID3 chunk that reads. The chunks it supersedes are read without inflating anything, so the
	// one kept is decoded with the whole budget however many came before (#275 review 7).
	[TestMethod]
	public void Read_AiffWithManyId3Chunks_DecodesTheKeptOneWithTheBudget ()
	{
		var aiff = Aiff (40, 0);
		var files = new TagLibSharp2.Tests.Core.MockFileSystem ();
		files.AddFile ("/f.aif", aiff);

		var fromData = (TagLibSharp2.Aiff.AiffFile)MediaFile.ReadFromData (aiff, "f.aif").File!;
		var fromPath = (TagLibSharp2.Aiff.AiffFile)MediaFile.Read ("/f.aif", files).File!;

		Assert.AreEqual (16 * MiB - 1, fromData.Id3v2Tag!.Title?.Length, "data");
		Assert.AreEqual (16 * MiB - 1, fromPath.Id3v2Tag!.Title?.Length, "path");
	}

	/// <summary>A v2.4 tag of <paramref name="count"/> compressed TXXX frames of <paramref name="size"/>, with a footer when appended.</summary>
	static byte[] V24Tag (int count, int size, bool footer)
	{
		var frames = new List<byte> ();
		for (var i = 0; i < count; i++) {
			byte[] content = [0, .. System.Text.Encoding.ASCII.GetBytes ("d" + i), 0, .. Enumerable.Repeat ((byte)'a', size)];
			frames.AddRange (TestBuilders.Id3v2.CreateCompressedFrame ("TXXX", TestBuilders.Id3v2.CompressZlib (content), content.Length, 4));
		}
		byte flags = footer ? (byte)0x10 : (byte)0;
		byte[] header = TestBuilders.Id3v2.CreateHeader (4, 0, flags, (uint)frames.Count);
		return footer ? [.. header, .. frames, .. TestBuilders.Id3v2.CreateFooter (4, 0, flags, (uint)frames.Count)] : [.. header, .. frames];
	}

	// An MPEG program stream's front tag and appended tag share one read's budget (#275 review 7): a front tag that fills
	// it leaves the appended tag's compressed frames undecoded, so adding them costs less than one budget more.
	[TestMethod]
	public void Read_MpegPsFrontAndAppendedTags_ShareOneBudget ()
	{
		var stream = TagLibSharp2.Tests.Mpeg.MpegPsTestBuilder.ProgramStream (new TagLibSharp2.Tests.Mpeg.MpegPsTestBuilder.Options { VideoFrames = 1, AudioFrames = 0, AudioKind = TagLibSharp2.Tests.Mpeg.MpegPsTestBuilder.Audio.None });
		var front = V24Tag (4, 16 * MiB - 16, footer: false);
		byte[] small = [.. front, .. stream, .. V24Tag (1, 16, footer: true)];
		byte[] large = [.. front, .. stream, .. V24Tag (4, 16 * MiB - 16, footer: true)];
		Assert.IsTrue (TagLibSharp2.Mpeg.MpegPsFile.Read (large).IsSuccess);

		var smallBytes = Bounds.LeastAllocated (() => TagLibSharp2.Mpeg.MpegPsFile.Read (small));
		var largeBytes = Bounds.LeastAllocated (() => TagLibSharp2.Mpeg.MpegPsFile.Read (large));

		Assert.IsLessThan ((long)InflateBudget.PerTag, largeBytes - smallBytes, $"small {smallBytes} bytes, large {largeBytes} bytes");
	}

	// With the limit lowered, the failure names the limit in force.
	[TestMethod]
	public void Render_TagPastLoweredLimit_QuotesTheLimit ()
	{
		var tag = new Id3v2Tag (Id3v2Version.V24) { Title = new string ('x', 3000) };

		using (Id3v2TagTooLargeException.LowerLimit (2000)) {
			var error = Assert.ThrowsExactly<Id3v2TagTooLargeException> (() => tag.Render ());
			StringAssert.Contains (error.Message, "(2000)");
		}
	}

	// The bound's CTOC term counts its embedded frames four times over, as the CHAP term does: a CTOC embedding an 80 MiB
	// UTF-8 frame that a v2.3 render writes in UTF-16 is bounded (#275 review 8).
	[TestMethod]
	public void SizeBound_ContentsEmbeddingLargeUtf8Frame_CoversTheReEncode ()
	{
		var stored = 80 * MiB;
		byte[] text = [3, .. Enumerable.Repeat ((byte)'a', stored - 4), 0xE6, 0x97, 0xA5];
		var ctoc = TestBuilders.Id3v2.CreateTableOfContentsBody ("toc", true, true, ["ch1"], TestBuilders.Id3v2.CreateFrame ("TIT3", text, 3));
		var tag = Id3v2Tag.Read (TestBuilders.Id3v2.CreateTag (3, TestBuilders.Id3v2.CreateFrame ("CTOC", ctoc, 3))).Tag!;

		var rendered = tag.Render ().Length;

		Assert.IsGreaterThan (2L * stored - MiB, rendered, "the re-encode doubles the frame");
		Assert.IsGreaterThanOrEqualTo ((long)rendered, tag.SizeBound ());
	}

	// A compressed embedded frame inflates within the 16 MiB save budget and is then re-encoded, up to four times over: a
	// CHAP whose compressed UTF-8 frame declares 16 MiB renders to about 32 MiB in UTF-16, and the bound covers it with
	// the 4 × 16 MiB allowance, as the frame's few stored bytes alone could not (#275 review 8).
	[TestMethod]
	public void SizeBound_CompressedEmbeddedFrame_CoversTheInflatedReEncode ()
	{
		byte[] text = [3, .. Enumerable.Repeat ((byte)'a', 16 * MiB - 4), 0xE6, 0x97, 0xA5];
		var chap = TestBuilders.Id3v2.CreateChapterBody ("ch1", 0, 1000, 0xFFFFFFFF, 0xFFFFFFFF, TestBuilders.Id3v2.CreateFrame ("TIT3", Compressed (text), 3, formatFlags: 0x80));
		var tag = Id3v2Tag.Read (TestBuilders.Id3v2.CreateTag (3, TestBuilders.Id3v2.CreateFrame ("CHAP", chap, 3))).Tag!;

		var rendered = tag.Render ().Length;

		Assert.IsGreaterThan (31L * MiB, rendered, "inflated and written in UTF-16");
		Assert.IsGreaterThanOrEqualTo ((long)rendered, tag.SizeBound ());
	}
}
