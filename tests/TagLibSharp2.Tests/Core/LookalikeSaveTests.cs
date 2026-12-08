// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Aac;
using TagLibSharp2.Ape;
using TagLibSharp2.Core;
using TagLibSharp2.Id3;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Mpeg;
using TagLibSharp2.Tests.Aac;
using TagLibSharp2.Tests.Image;
using TagLibSharp2.Tests.Kit;
using TagLibSharp2.Tests.Mpeg;
using static TagLibSharp2.Tests.Core.SpanSaveKit;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// A save elsewhere can write a file of the source's length with another layout: a tag in front grown by the 128 bytes
/// of an ID3v1 tag it dropped, or an ID3v1 tag in place of a 128-byte tag in front. The source is untouched, so the
/// object must keep the layout of the source (#179): the read-back compares the bytes the save wrote, not the length
/// alone. The next save in place writes what a fresh read of the source, given the same edits, writes.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class LookalikeSaveTests
{
	static readonly string Grown = new ('x', 128);

	public static IEnumerable<object[]> Rows () => Cases.Keys.Select (key => new object[] { key });

	static readonly Dictionary<string, (string Extension, Func<byte[]> Build, Action<IMediaFile> Elsewhere, Action<IMediaFile> InPlace)> Cases = new () {
		["mp3: the ID3v1 tag's bytes moved to the tag in front"] = (".mp3",
			() => [.. new Id3v2Tag { Title = "Title" }.Render ().Span, .. AacTestBuilder.Mp3Frames (20), .. TestBuilders.Id3v1.CreateTag (title: "Title")],
			file => { var mp3 = (Mp3File)file; mp3.Id3v1Tag = null; mp3.Id3v2Tag!.Title = "Title" + Grown; },
			file => ((Mp3File)file).Id3v2Tag!.Title = "Next"),
		["mp3: an ID3v1 tag in place of a 128-byte tag in front"] = (".mp3",
			() => [.. Id3v2Of128Bytes (), .. AacTestBuilder.Mp3Frames (20)],
			file => { var mp3 = (Mp3File)file; mp3.Id3v2Tag = null; mp3.Id3v1Tag = Id3v1 ("Added"); },
			file => ((Mp3File)file).Id3v1Tag!.Title = "Next"),
		["aac: the ID3v1 tag's bytes moved to the tag in front"] = (".aac",
			() => [.. AacTestBuilder.Id3v2Bytes ("Title"), .. AacTestBuilder.Adts (8), .. TestBuilders.Id3v1.CreateTag ("Back")],
			file => { var aac = (AacFile)file; aac.Id3v1Tag = null; aac.Id3v2Tag!.Title = "Title" + Grown; },
			file => ((AacFile)file).Id3v2Tag!.Title = "Next"),
		["aac: an ID3v1 tag in place of a 128-byte tag in front"] = (".aac",
			() => [.. Id3v2Of128Bytes (), .. AacTestBuilder.Adts (8)],
			file => { var aac = (AacFile)file; aac.Id3v2Tag = null; aac.Id3v1Tag = Id3v1 ("Added"); },
			file => ((AacFile)file).Id3v1Tag!.Title = "Next"),
		["mpg: the ID3v1 tag's bytes moved to the tag in front"] = (".mpg",
			() => [.. new Id3v2Tag { Title = "Title" }.Render ().Span, .. MpegPsTestBuilder.ProgramStream (), .. TestBuilders.Id3v1.CreateTag ("Back")],
			file => { var mpg = (MpegPsFile)file; mpg.Id3v1Tag = null; mpg.Id3v2Tag!.Title = "Title" + Grown; },
			file => ((MpegPsFile)file).Id3v2Tag!.Title = "Next"),
		["mpg: an ID3v1 tag in place of a 128-byte tag in front"] = (".mpg",
			() => [.. Id3v2Of128Bytes (), .. MpegPsTestBuilder.ProgramStream ()],
			file => { var mpg = (MpegPsFile)file; mpg.Id3v2Tag = null; mpg.Id3v1Tag = Id3v1 ("Added"); },
			file => ((MpegPsFile)file).Id3v1Tag!.Title = "Next"),
		["aac: an APEv2 tag in place of a 128-byte tag in front"] = (".aac",
			() => [.. Id3v2Of128Bytes (), .. AacTestBuilder.Adts (8)],
			file => { var aac = (AacFile)file; aac.Id3v2Tag = null; aac.ApeTag = Ape128 (); },
			file => ((AacFile)file).ApeTag!.Artist = "Next"),
		// The appended tag is rewritten, so the tag in front goes (RenderPrependedId3v2); the appended one grows by
		// the front tag's length.
		["mpg: an appended tag grown by the length of the tag in front it drops"] = (".mpg",
			() => [.. FrontTag (), .. MpegPsTestBuilder.ProgramStream (), .. MpegPsAppendedTagTests.Appended ("App"), .. TestBuilders.Id3v1.CreateTag ("Back")],
			file => ((MpegPsFile)file).Id3v2Tag!.Title = "App" + new string ('x', FrontTag ().Length),
			file => ((MpegPsFile)file).Id3v2Tag!.Title = "Next"),
		// The comment after the image data goes; a title of the same chunk length is written in front of it.
		["png: a title chunk in front of the image data in place of a comment after it"] = (".png",
			() => Nesting.Concat (
				ImageTestBuilder.PngSignature,
				ImageTestBuilder.PngChunk ("IHDR", [0, 0, 0, 2, 0, 0, 0, 3, 8, 0, 0, 0, 0]),
				ImageTestBuilder.PngChunk ("IDAT", new byte[300]),
				ImageTestBuilder.Text ("Comment", "Old"),
				ImageTestBuilder.PngChunk ("IEND", [])),
			file => { file.Tag!.Comment = null; file.Tag.Title = "ABCDE"; },
			file => file.Tag!.Title = "Next"),
	};

	[TestMethod]
	[DynamicData (nameof (Rows))]
	public async Task SaveInPlaceAfterALookalikeSaveElsewhere_WritesWhatAFreshReadWrites (string name)
	{
		var (extension, build, elsewhere, inPlace) = Cases[name];
		var original = build ();
		var files = new MockFileSystem ();
		var file = Open (extension, "path", original, files);
		elsewhere (file);
		Assert.IsTrue ((await SavePath (file, "/else" + extension, sync: true, files)).IsSuccess);
		Assert.HasCount (original.Length, files.ReadAllBytes ("/else" + extension), "the save elsewhere has the source's length");
		inPlace (file);

		var saved = await SavePath (file, null, sync: true, files);

		Assert.IsTrue (saved.IsSuccess, saved.Error);
		files.AddFile ("/oracle" + extension, original);
		var fresh = (IMediaFile)MediaFile.Read ("/oracle" + extension, files).File!;
		elsewhere (fresh);
		inPlace (fresh);
		Assert.IsTrue ((await SavePath (fresh, null, sync: true, files)).IsSuccess);
		CollectionAssert.AreEqual (files.ReadAllBytes ("/oracle" + extension), files.ReadAllBytes ("/in" + extension));
	}

	// An ID3v2.3 tag of exactly 128 bytes: the header, a TIT2 frame "Title" (ISO-8859-1), and zero padding
	// (ID3v2.3 section 3.0: the size excludes the 10-byte header).
	static byte[] Id3v2Of128Bytes ()
	{
		byte[] frame = [.. "TIT2"u8, 0, 0, 0, 6, 0, 0, 0, .. "Title"u8];
		byte[] header = [.. "ID3"u8, 3, 0, 0, 0, 0, 0, 118];
		return [.. header, .. frame, .. new byte[128 - header.Length - frame.Length]];
	}

	static byte[] FrontTag () => new Id3v2Tag (Id3v2Version.V24) { Title = "Front" }.Render ().ToArray ();

	// An APEv2 tag of 128 bytes with its header: 32 + one 64-byte item ("Title", 50 characters: 8 + 5 + 1 + 50) + 32.
	static ApeTag Ape128 () => new () { Title = new string ('a', 50) };

	static Id3v1Tag Id3v1 (string title) => Id3v1Tag.Read (TestBuilders.Id3v1.CreateTag (title: title)).Tag!;
}
