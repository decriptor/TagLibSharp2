// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Aac;
using TagLibSharp2.Core;
using TagLibSharp2.Id3;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Mpeg;
using TagLibSharp2.Tests.Aac;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.Tests.Mpeg;
using static TagLibSharp2.Tests.Core.SpanSaveKit;

namespace TagLibSharp2.Tests.Id3;

/// <summary>
/// ID3v1 text is Latin-1. A value it cannot hold, that no other tag of the file holds, fails every save and writes
/// nothing, as a WAV INFO value does (#209); it is never written as '?'. A value an ID3v2 tag holds too is not lost,
/// so ID3v1 keeps its short Latin-1 copy and the save goes ahead. MP3, AAC and MPEG-PS carry ID3v1.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class Id3v1TextTests
{
	const string NotLatin1 = "新标题 Ünï";

	static readonly string[] Formats = [".mp3", ".aac", ".mpg"];
	static readonly string[] Fields = ["Title", "Artist", "Album", "Comment", "Year"];
	static readonly string[] Saves = ["span", "span-async", "path", "path-async", "source", "source-async", "render"];

	static byte[] Audio (string format) => format switch {
		".mp3" => AacTestBuilder.Mp3Frames (100),
		".aac" => AacTestBuilder.Adts (8),
		_ => MpegPsTestBuilder.ProgramStream (new MpegPsTestBuilder.Options { VideoFrames = 1, AudioFrames = 0, AudioKind = MpegPsTestBuilder.Audio.None }),
	};

	static byte[] Id3v1Only (string format) => [.. Audio (format), .. TestBuilders.Id3v1.CreateTag (title: "Old")];

	static Id3v2Tag? Id3v2Of (IMediaFile file) => file switch {
		Mp3File f => f.Id3v2Tag,
		AacFile f => f.Id3v2Tag,
		MpegPsFile f => f.Id3v2Tag,
		_ => throw new ArgumentException (file.GetType ().Name, nameof (file)),
	};

	static Id3v1Tag? Id3v1Of (IMediaFile file) => file switch {
		Mp3File f => f.Id3v1Tag,
		AacFile f => f.Id3v1Tag,
		MpegPsFile f => f.Id3v1Tag,
		_ => throw new ArgumentException (file.GetType ().Name, nameof (file)),
	};

	static Task<FileWriteResult> Save (IMediaFile file, string save, string format, byte[] original, MockFileSystem files) => save switch {
		"span" => SaveSpan (file, "/in" + format, original, true, files),
		"span-async" => SaveSpan (file, "/in" + format, original, false, files),
		"path" => SavePath (file, "/in" + format, true, files),
		"path-async" => SavePath (file, "/in" + format, false, files),
		"source" => SavePath (file, null, true, files),
		_ => SavePath (file, null, false, files),
	};

	static byte[] Render (IMediaFile file, byte[] original) => (file switch {
		Mp3File f => f.Render (original),
		AacFile f => f.Render (original),
		MpegPsFile f => f.Render (original),
		_ => throw new ArgumentException (file.GetType ().Name, nameof (file)),
	}).ToArray ();

	public static IEnumerable<object[]> FormatsFieldsAndSaves =>
		from format in Formats from name in Fields from save in Saves select new object[] { format, name, save };

	[TestMethod]
	[DynamicData (nameof (FormatsFieldsAndSaves))]
	public async Task TextID3v1CannotHold_OnAFileWithOnlyID3v1_FailsEverySave_AndWritesNothing (string format, string field, string save)
	{
		var original = Id3v1Only (format);
		var files = new MockFileSystem ();
		var file = Open (format, "path", original, files);
		Assert.IsNull (Id3v2Of (file), "the fixture has only ID3v1");

		typeof (Tag).GetProperty (field)!.SetValue (file.Tag, NotLatin1);

		if (save == "render") {
			var thrown = Assert.ThrowsExactly<InvalidOperationException> (() => Render (file, original));
			StringAssert.Contains (thrown.Message, field);
			StringAssert.Contains (thrown.Message, "Latin-1");
			return;
		}

		var result = await Save (file, save, format, original, files);

		Assert.IsFalse (result.IsSuccess, "the save reported success");
		StringAssert.Contains (result.Error, field);
		StringAssert.Contains (result.Error, "Latin-1");
		CollectionAssert.AreEqual (original, files.ReadAllBytes ("/in" + format), "the save wrote the file");
	}

	// Through the file's Tag a value reaches ID3v2 too, which holds it; ID3v1 keeps its Latin-1 copy, as before.
	[TestMethod]
	[DataRow (".mp3")]
	[DataRow (".aac")]
	[DataRow (".mpg")]
	public void TextAnID3v2TagHoldsToo_Saves (string format)
	{
		byte[] original = [.. new Id3v2Tag { Title = "Old" }.Render ().Span, .. Id3v1Only (format)];
		var file = Open (format, "data", original, new MockFileSystem ());

		file.Tag!.Title = NotLatin1;

		var saved = MediaFile.ReadFromData (Render (file, original), "a" + format);
		Assert.AreEqual (NotLatin1, Id3v2Of ((IMediaFile)saved.File!)!.Title);
		Assert.AreEqual ("??? Ünï", Id3v1Of ((IMediaFile)saved.File!)!.Title);
	}

	// A value set on ID3v1 alone, that the ID3v2 tag beside it does not hold, would be lost.
	[TestMethod]
	[DataRow (".mp3")]
	[DataRow (".aac")]
	[DataRow (".mpg")]
	public void TextOnlyID3v1Holds_BesideAnID3v2Tag_FailsTheSave (string format)
	{
		byte[] original = [.. new Id3v2Tag { Title = "Old" }.Render ().Span, .. Id3v1Only (format)];
		var files = new MockFileSystem ();
		var file = Open (format, "path", original, files);

		Id3v1Of (file)!.Title = NotLatin1;

		var result = SavePath (file, null, true, files).GetAwaiter ().GetResult ();
		Assert.IsFalse (result.IsSuccess);
		StringAssert.Contains (result.Error, "Title");
		CollectionAssert.AreEqual (original, files.ReadAllBytes ("/in" + format));
	}

	// Latin-1 text saves, and a value longer than the field is cut to its 30 bytes: that limit is the format's.
	[TestMethod]
	[DataRow (".mp3")]
	[DataRow (".aac")]
	[DataRow (".mpg")]
	public void Latin1Text_Saves_AndALongValueIsCutToTheField (string format)
	{
		var original = Id3v1Only (format);
		var file = Open (format, "data", original, new MockFileSystem ());

		file.Tag!.Title = "Ünÿ " + new string ('x', 40);

		var saved = MediaFile.ReadFromData (Render (file, original), "a" + format);
		Assert.AreEqual (("Ünÿ " + new string ('x', 40))[..30], Id3v1Of ((IMediaFile)saved.File!)!.Title);
	}
}
