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
/// After a save over its source the object holds what a read of that file holds (#179), beyond offsets: which tag it
/// read in front, at the end and as ID3v1, whether its APEv2 tag had only a footer, and an image's text with nothing
/// pending. Each row edits, saves over the source, edits again and saves again; the second save writes what a fresh
/// read of the first save's file, given the second edit, writes.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class SecondSaveStateTests
{
	static readonly Dictionary<string, (string Extension, Func<byte[]> Build, Action<IMediaFile> First, Action<IMediaFile> Second)> Cases = new () {
		// The tag written in front is now the tag read there: removing it removes it, and does not keep its bytes as
		// a tag that did not parse.
		["mpg: a tag written in front, then removed"] = (".mpg",
			() => MpegPsTestBuilder.ProgramStream (),
			file => ((MpegPsFile)file).EnsureId3v2Tag ().Title = "Front",
			file => ((MpegPsFile)file).Id3v2Tag = null),
		// The appended tag moved to the front as v2.3; a v2.4 tag after that is written in front too.
		["mpg: an appended tag moved to the front, then a v2.4 tag"] = (".mpg",
			() => [.. MpegPsTestBuilder.ProgramStream (), .. MpegPsAppendedTagTests.Appended ("App"), .. TestBuilders.Id3v1.CreateTag ("Back")],
			file => ((MpegPsFile)file).Id3v2Tag = new Id3v2Tag (Id3v2Version.V23) { Title = "Front" },
			file => ((MpegPsFile)file).Id3v2Tag = new Id3v2Tag (Id3v2Version.V24) { Title = "Next" }),
		// An appended tag that is not an update stays one: the tag kept in front is not made its earlier tag.
		["mpg: a tag in front and an appended tag kept, ID3v1 edited twice"] = (".mpg",
			() => [.. new Id3v2Tag (Id3v2Version.V24) { Title = "Front" }.Render ().Span, .. MpegPsTestBuilder.ProgramStream (),
				.. MpegPsAppendedTagTests.Appended ("App"), .. TestBuilders.Id3v1.CreateTag ("Back")],
			file => ((MpegPsFile)file).Id3v1Tag!.Title = "One",
			file => ((MpegPsFile)file).Id3v1Tag!.Title = "Two"),
		// An update tag replaced by a new tag is not an update of the tag that was in front.
		["mpg: an update tag replaced, then edited"] = (".mpg",
			() => [.. new Id3v2Tag (Id3v2Version.V24) { Title = "Front", Album = "Front Album" }.Render ().Span,
				.. MpegPsTestBuilder.ProgramStream (), .. MpegPsAppendedTagTests.UpdateTag ("Back")],
			file => ((MpegPsFile)file).Id3v2Tag = new Id3v2Tag (Id3v2Version.V24) { Title = "New" },
			file => ((MpegPsFile)file).Id3v2Tag!.Title = "Next"),
		// A footer-only APEv2 tag replaced by one written with a header; the first tag assigned back is written with a
		// header too, as a read of the saved file would write it.
		["aac: a footer-only APEv2 tag replaced, then assigned back"] = (".aac",
			() => [.. AacTestBuilder.Adts (8), .. new ApeTag { Title = "Ape" }.RenderWithOptions (includeHeader: false).Span],
			file => { var aac = (AacFile)file; Read = aac.ApeTag; aac.ApeTag = new ApeTag { Title = "Other" }; },
			file => ((AacFile)file).ApeTag = Read),
		// A tag parsed from footer-only bytes elsewhere and assigned is written with AAC's header; a second save with
		// no edit writes it so again, as a read of the saved file would, not with the layout it was parsed with.
		["aac: a footer-only APEv2 tag parsed elsewhere and assigned, then no edit"] = (".aac",
			() => [.. AacTestBuilder.Adts (8)],
			file => ((AacFile)file).ApeTag = ApeTag.Parse (new ApeTag { Title = "Other" }.RenderWithOptions (includeHeader: false).Span).Tag,
			NoEdit),
		// The comment written is the text of the file, with nothing pending: a title edit after it changes only the
		// title.
		["png: a comment, then a title"] = (".png",
			() => Nesting.Concat (
				ImageTestBuilder.PngSignature,
				ImageTestBuilder.PngChunk ("IHDR", [0, 0, 0, 2, 0, 0, 0, 3, 8, 0, 0, 0, 0]),
				ImageTestBuilder.Text ("Comment", "Old"),
				ImageTestBuilder.PngChunk ("IDAT", new byte[300]),
				ImageTestBuilder.Text ("Title", "Old"),
				ImageTestBuilder.PngChunk ("IEND", [])),
			file => file.Tag!.Comment = "A comment written by the first save",
			file => file.Tag!.Title = "Next"),
		["png: cleared, then a title"] = (".png",
			() => Nesting.Concat (
				ImageTestBuilder.PngSignature,
				ImageTestBuilder.PngChunk ("IHDR", [0, 0, 0, 2, 0, 0, 0, 3, 8, 0, 0, 0, 0]),
				ImageTestBuilder.Text ("Comment", "Old"),
				ImageTestBuilder.Text ("Software", "Unmapped"),
				ImageTestBuilder.PngChunk ("IDAT", new byte[300]),
				ImageTestBuilder.PngChunk ("IEND", [])),
			file => file.Tag!.Clear (),
			file => file.Tag!.Title = "Next"),
	};

	// A second save with no edit.
	static void NoEdit (IMediaFile file)
	{
	}

	// The tag a row reads before its first edit, for a row that assigns it back.
	static ApeTag? Read;

	public static IEnumerable<object[]> Rows () => Cases.Keys.Select (key => new object[] { key });

	[TestMethod]
	[DynamicData (nameof (Rows))]
	[DoNotParallelize]
	public async Task SecondSave_WritesWhatAFreshReadOfTheFirstSaveWrites (string name)
	{
		var (extension, build, first, second) = Cases[name];
		var files = new MockFileSystem ();
		var file = Open (extension, "path", build (), files);
		first (file);
		Assert.IsTrue ((await SavePath (file, null, sync: true, files)).IsSuccess);
		var afterFirst = files.ReadAllBytes ("/in" + extension);
		second (file);

		var saved = await SavePath (file, null, sync: true, files);

		Assert.IsTrue (saved.IsSuccess, saved.Error);
		files.AddFile ("/oracle" + extension, afterFirst);
		var fresh = (IMediaFile)MediaFile.Read ("/oracle" + extension, files).File!;
		// The fresh read's own tag, for the row that assigns one back: the same text, read with a header.
		if (fresh is AacFile)
			Read = new ApeTag { Title = "Ape" };
		second (fresh);
		Assert.IsTrue ((await SavePath (fresh, null, sync: true, files)).IsSuccess);
		CollectionAssert.AreEqual (files.ReadAllBytes ("/oracle" + extension), files.ReadAllBytes ("/in" + extension), name);
	}
}
