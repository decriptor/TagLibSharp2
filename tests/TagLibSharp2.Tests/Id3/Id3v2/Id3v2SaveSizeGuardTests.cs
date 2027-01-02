// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Tests.Core;

namespace TagLibSharp2.Tests.Id3.Id3v2;

/// <summary>
/// No save throws on an ID3v2 size (#275). Some saves render the tag as it was read to see whether the caller changed it
/// (MPEG-PS, AVI, WAV and AIFF), and a tag as read can render larger than it is stored: v2.3 text in UTF-8 is written in
/// UTF-16, and a compressed frame it re-encodes is written inflated. With the size limit lowered below that re-render, and the
/// caller's tag made small, every save of every carrier returns a result and never throws: a save whose own tag fits
/// succeeds, one whose tag does not fails and writes nothing.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Id3")]
[TestCategory ("Id3v2")]
public class Id3v2SaveSizeGuardTests
{
	static readonly string Text = new string ('a', 3000) + "日";

	/// <summary>Tags that re-render larger than they are stored.</summary>
	static byte[] OriginalTag (string kind)
	{
		var utf8 = System.Text.Encoding.UTF8.GetBytes (Text);
		var (version, frames) = kind switch {
			"utf8-title" => ((byte)3, TestBuilders.Id3v2.CreateFrame ("TIT2", [3, .. utf8], 3)),
			"utf8-comment" => ((byte)3, TestBuilders.Id3v2.CreateFrame ("COMM", [3, .. "eng"u8, 0, .. utf8], 3)),
			"embedded-utf8-subtitle" => ((byte)3, TestBuilders.Id3v2.CreateFrame ("CHAP", TestBuilders.Id3v2.CreateChapterBody ("ch1", 0, 1000, 0xFFFFFFFF, 0xFFFFFFFF, TestBuilders.Id3v2.CreateFrame ("TIT3", [3, .. utf8], 3)), 3)),
			_ => ((byte)3, CompressedUtf8Title ()),
		};
		return [.. TestBuilders.Id3v2.CreateHeader (version, (uint)frames.Length), .. frames];
	}

	/// <summary>A v2.4 TIT2 of 3000 bytes, compressed, with its data length indicator (3000 is syncsafe 0x17 0x38).</summary>
	static byte[] CompressedTitle ()
	{
		byte[] content = [0, .. System.Text.Encoding.ASCII.GetBytes (new string ('a', 2999))];
		return TestBuilders.Id3v2.CreateCompressedFrame ("TIT2", TestBuilders.Id3v2.CompressZlib (content), content.Length, 4);
	}

	/// <summary>
	/// A v2.3 TIT2 of 3000 bytes in UTF-8, compressed (§3.3.1: flag 0x80, then the decompressed size as 4 bytes). ID3v2.3
	/// does not define UTF-8, so a render writes the frame again, inflated and in UTF-16 (#255). An unchanged compressed
	/// frame it can write as stored would not re-render larger (#277).
	/// </summary>
	static byte[] CompressedUtf8Title ()
	{
		byte[] content = [3, .. System.Text.Encoding.ASCII.GetBytes (new string ('a', 2999))];
		return TestBuilders.Id3v2.CreateCompressedFrame ("TIT2", TestBuilders.Id3v2.CompressZlib (content), content.Length, 3);
	}

	static readonly string[] Kinds = ["utf8-title", "utf8-comment", "embedded-utf8-subtitle", "compressed-v23-utf8-title"];
	static readonly string[] Edits = ["title", "clear", "assign"];

	static readonly bool[] NoTrail = [false];
	static readonly bool[] Trails = [false, true];

	// WAV and AIFF also run with a tag chunk after the form, so the save compares the tag it writes with the tag as
	// read to decide whether that chunk is superseded (TagRewritten).
	public static IEnumerable<object[]> Rows =>
		from format in Id3v22CarrierBuilder.Formats
		from trailing in format.Format is "wav" or "aiff" ? Trails : NoTrail
		from kind in Kinds
		from edit in Edits
		from save in Id3v2WrittenEncodingCarrierTests.Saves
		where Id3v2WrittenEncodingCarrierTests.HasSave (format.Format, save)
		select new object[] { format.Format, format.Extension, trailing, kind, edit, save };

	/// <summary>A small tag in a chunk after the form: "id3 " with a little-endian size in WAV, "ID3 " big-endian in AIFF.</summary>
	static byte[] TrailingChunk (string format)
	{
		var tag = TestBuilders.Id3v2.CreateTag (3, TestBuilders.Id3v2.CreateFrame ("TIT2", [0, .. "tail"u8], 3));
		return format == "wav" ? TestBuilders.Riff.Chunk ("id3 ", tag) : TestBuilders.Aiff.Chunk ("ID3 ", tag);
	}

	[TestMethod]
	[DynamicData (nameof (Rows))]
	public async Task Save_TagAsReadRendersPastTheLimit_ReturnsAResultAndNeverThrows (string format, string extension, bool trailing, string kind, string edit, string save)
	{
		var tag = OriginalTag (kind);
		var reRendered = Id3v2Tag.Read (tag).Tag!.Render (0).Length;
		var original = Id3v22CarrierBuilder.Build (format, tag);
		if (trailing)
			original = [.. original, .. TrailingChunk (format)];
		var files = new MockFileSystem ();
		var name = "/file" + extension;
		files.AddFile (name, original);
		var read = save == "render" ? MediaFile.ReadFromData (original, name) : MediaFile.Read (name, files);
		Assert.IsTrue (read.IsSuccess, read.Error);
		var file = (IMediaFile)read.File!;
		var id3 = Id3v22CarrierBuilder.Id3 (file)!;
		switch (edit) {
			case "title":
				id3.Title = "x";
				break;
			case "clear":
				id3.Clear ();
				break;
			default:
				file.GetType ().GetProperty ("Id3v2Tag")!.SetValue (file, new Id3v2Tag (Id3v2Version.V24) { Title = "x" });
				break;
		}

		// Below the tag as read, rendered again, and above the caller's small tag.
		using var lowered = Id3v2TagTooLargeException.LowerLimit (reRendered - Id3v2Header.HeaderSize - 1);
		if (save == "render") {
			// A render cannot return a failure: it may throw the documented InvalidOperationException, and nothing else.
			try {
				SkipPicturesFixtures.Render (file, original);
			} catch (Exception error) {
				var thrown = error is System.Reflection.TargetInvocationException { InnerException: { } inner } ? inner : error;
				Assert.IsInstanceOfType<InvalidOperationException> (thrown);
				StringAssert.Contains (thrown.Message, "more than an ID3v2 size can hold");
			}
			return;
		}

		// The caller's tag decides: one that fits saves, whatever the tag as read renders to; one that does not fails.
		var current = Id3v22CarrierBuilder.Id3 (file);
		var fits = current is null || current.TryRender () is not null;
		// Worked out by hand: the limit is 11 bytes under what the tag as read renders to, about 6,000 bytes. The large
		// frame is all that tag holds, so a tag without it is far under the limit: after "clear" and "assign" it is
		// gone, and a title edit replaces it where it is the title. Where it is a comment or a chapter, the title edit
		// adds a frame to it and the tag is over the limit.
		var largeFrameIsTheTitle = kind is "utf8-title" or "compressed-v23-utf8-title";
		Assert.AreEqual (edit != "title" || largeFrameIsTheTitle, fits, "whether the caller's tag fits");

		var result = await Id3v2WrittenEncodingCarrierTests.SaveResultAsync (file, original, files, name, save);

		Assert.AreEqual (fits, result.IsSuccess, result.Error);
		if (!result.IsSuccess) {
			StringAssert.Contains (result.Error!, "more than an ID3v2 size can hold");
			CollectionAssert.AreEqual (original, files.ReadAllBytes (name), "a failed save leaves the source as it was");
			Assert.IsFalse (files.FileExists ("/out"), "a failed save writes nothing");
		}
	}

	/// <summary>A v2.4 tag with a footer, as appended to an MPEG program stream, holding a compressed TIT2 of 3000 bytes.</summary>
	static byte[] AppendedCompressedTag ()
	{
		var frame = CompressedTitle ();
		return [.. TestBuilders.Id3v2.CreateHeader (4, 0, 0x10, (uint)frame.Length), .. frame, .. TestBuilders.Id3v2.CreateFooter (4, 0, 0x10, (uint)frame.Length)];
	}

	public static IEnumerable<object[]> MpegPsSaves =>
		from save in Id3v2WrittenEncodingCarrierTests.Saves
		where save != "render"
		select new object[] { save };

	// An MPEG program stream with a front tag and an appended tag compares the appended tag it writes with the one it
	// read (TryRenderForEnd). With the limit below the appended tag as read, re-rendered, a save that makes the tag small
	// saves (#275 review 9).
	[TestMethod]
	[DynamicData (nameof (MpegPsSaves))]
	public async Task Save_MpegPsAppendedTagAsReadPastTheLimit_SavesASmallerTag (string save)
	{
		var appended = AppendedCompressedTag ();
		var reRendered = Id3v2Tag.Read (appended).Tag!.Render (0, withFooter: true).Length;
		var stream = TagLibSharp2.Tests.Mpeg.MpegPsTestBuilder.ProgramStream (new TagLibSharp2.Tests.Mpeg.MpegPsTestBuilder.Options { VideoFrames = 1, AudioFrames = 0, AudioKind = TagLibSharp2.Tests.Mpeg.MpegPsTestBuilder.Audio.None });
		byte[] front = new Id3v2Tag (Id3v2Version.V24) { Album = "front" }.Render (0).ToArray ();
		byte[] original = [.. front, .. stream, .. appended];
		var files = new MockFileSystem ();
		files.AddFile ("/file.mpg", original);
		var file = (IMediaFile)MediaFile.Read ("/file.mpg", files).File!;
		Id3v22CarrierBuilder.Id3 (file)!.Title = "x";

		FileWriteResult result;
		using (Id3v2TagTooLargeException.LowerLimit (reRendered - 2 * Id3v2Header.HeaderSize - 1))
			result = await Id3v2WrittenEncodingCarrierTests.SaveResultAsync (file, original, files, "/file.mpg", save);

		Assert.IsTrue (result.IsSuccess, result.Error);
	}

	// "mpg-update": an MPEG program stream whose tag is an appended update tag, rendered with no padding and a 7-byte
	// extended header (RenderForEnd).
	static readonly (string Format, string Extension, int Padding)[] PaddedCarriers = [("avi", ".avi", 0), ("mp3", ".mp3", 1024), ("mpg-update", ".mpg", 7)];
	static readonly string[] BoundarySaves = ["path", "in-place"];
	static readonly bool[] Below = [false, true];

	public static IEnumerable<object[]> BoundaryRows =>
		from format in PaddedCarriers
		from save in BoundarySaves
		from below in Below
		select new object[] { format.Format, format.Extension, format.Padding, save, below };

	// The save's size check refuses exactly the tags the carrier's own render would: AVI renders with no padding, MP3
	// with the default 1 KiB, and an MPEG-PS appended update tag with none and a 7-byte extended header. At a limit equal
	// to the carrier's render the save succeeds; one byte below, it fails (#275 reviews 9 and 10).
	[TestMethod]
	[DynamicData (nameof (BoundaryRows))]
	public async Task Save_TagAtTheLimit_IsRefusedExactlyWhenTheCarriersRenderIs (string format, string extension, int padding, string save, bool below)
	{
		var update = format == "mpg-update";
		byte[] original = update
			? [.. new Id3v2Tag (Id3v2Version.V24) { Album = "front" }.Render (0).ToArray (),
				.. TagLibSharp2.Tests.Mpeg.MpegPsTestBuilder.ProgramStream (new TagLibSharp2.Tests.Mpeg.MpegPsTestBuilder.Options { VideoFrames = 1, AudioFrames = 0, AudioKind = TagLibSharp2.Tests.Mpeg.MpegPsTestBuilder.Audio.None }),
				.. TagLibSharp2.Tests.Mpeg.MpegPsAppendedTagTests.UpdateTag ("u")]
			: Id3v22CarrierBuilder.Build (format, [.. TestBuilders.Id3v2.CreateHeader (3, 16), .. new byte[16]]);
		var files = new MockFileSystem ();
		var name = "/file" + extension;
		files.AddFile (name, original);
		var file = (IMediaFile)MediaFile.Read (name, files).File!;
		var id3 = Id3v22CarrierBuilder.Id3 (file)!;
		id3.Title = new string ('t', 3000);
		// An update tag's size counts its body and the extended header; the others', their body and padding.
		var size = update
			? id3.Render (0, withFooter: true).Length - 2 * Id3v2Header.HeaderSize + padding
			: id3.Render (padding, withFooter: false).Length - Id3v2Header.HeaderSize;

		FileWriteResult result;
		FileWriteResult? gate;
		var spanRenderThrew = false;
		using (Id3v2TagTooLargeException.LowerLimit (below ? size - 1 : size)) {
			// The save's own gate, before anything is rendered: it refuses exactly where the carrier's render would.
			gate = PictureSkip.Refuse (file, id3, file switch {
				TagLibSharp2.Mpeg.MpegPsFile mpg => mpg.Id3PaddingSize,
				TagLibSharp2.Riff.AviFile => TagLibSharp2.Riff.AviRewrite.Id3PaddingSize,
				_ => Id3v2Tag.DefaultPaddingSize,
			});
			// A render of the bytes has no gate: the carrier's render itself refuses, with the documented exception.
			try {
				SkipPicturesFixtures.Render (file, original);
			} catch (Exception error) {
				var thrown = error is System.Reflection.TargetInvocationException { InnerException: { } inner } ? inner : error;
				Assert.IsInstanceOfType<InvalidOperationException> (thrown);
				spanRenderThrew = true;
			}
			result = await Id3v2WrittenEncodingCarrierTests.SaveResultAsync (file, original, files, name, save);
		}

		Assert.AreEqual (below, gate is not null, "the gate");
		Assert.AreEqual (below, spanRenderThrew, "the carrier's render");
		Assert.AreEqual (!below, result.IsSuccess, result.Error);
	}
}
