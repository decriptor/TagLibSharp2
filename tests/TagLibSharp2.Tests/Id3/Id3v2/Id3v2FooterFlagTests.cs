// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Tests.Core;

namespace TagLibSharp2.Tests.Id3.Id3v2;

/// <summary>
/// #202: an ID3v2.4 tag whose footer flag (0x10) is set with no footer after it. The reader took the 10 bytes after the
/// body for the footer, so they were not the audio's, and a save dropped them. ID3v2.4 §3.4: the footer is a copy of the
/// header whose identifier is "3DI". A footer now counts only when its "3DI" is there, on every ID3v2 reader that finds
/// where a tag ends (the tag read, the picture-skipping copy, AAC's audio start and detection, MPEG-PS's tag length), on
/// every read and save entry point of the formats that start with a tag: MP3, AAC and MPEG-PS.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class Id3v2FooterFlagTests
{
	static readonly string[] Fixtures = [".mp3", ".aac", ".mpg"];

	static readonly string[] Reads = ["stream", "path", "data", "async-path", "format-path"];

	// flag-only: the footer flag with no footer. footer: the flag and a "3DI" footer, which is the tag's.
	static readonly string[] Shapes = ["flag-only", "footer"];

	public static IEnumerable<object[]> Rows () =>
		from fixture in Fixtures
		from shape in Shapes
		from read in Reads
		select new object[] { fixture, shape, read };

	[TestMethod]
	[DynamicData (nameof (Rows))]
	public async Task FooterFlag_TakesTheFooterOnlyWhenItIsThere (string fixture, string shape, string read)
	{
		var plain = SpanSaveKit.Fixtures[fixture].Build ();
		var (bytes, audioStart) = WithFooterFlag (plain, shape == "footer");
		var audio = bytes.AsSpan (audioStart, Math.Min (512, bytes.Length - audioStart)).ToArray ();
		var expected = Describe (SpanSaveKit.Open (fixture, read, plain, new MockFileSystem ()));

		var files = new MockFileSystem ();
		var file = SpanSaveKit.Open (fixture, read, bytes, files);

		Assert.AreEqual (expected, Describe (file), "the read");
		var source = "/in" + SpanSaveKit.Extension (fixture);
		var saved = read is "stream" or "data"
			? await SpanSaveKit.SaveSpan (file, source, bytes, sync: true, files)
			: await SpanSaveKit.SavePath (file, "/out" + SpanSaveKit.Extension (fixture), sync: true, files);
		Assert.IsTrue (saved.IsSuccess, saved.Error);
		var written = files.ReadAllBytes (read is "stream" or "data" ? source : "/out" + SpanSaveKit.Extension (fixture));
		Assert.IsGreaterThanOrEqualTo (0, written.AsSpan ().IndexOf (audio), "the bytes after the tag, whole");
		Assert.AreEqual (expected, Describe (MediaFile.ReadFromData (written, source).File as IMediaFile), "the saved file");
	}

	// A SkipPictures read copies the tag without its pictures (Id3v2Tag.CopyWithoutPictures) and ends it by the same
	// rule: its tag ends where a full read's does.
	[TestMethod]
	[DataRow (".mp3", "flag-only")]
	[DataRow (".mp3", "footer")]
	[DataRow (".aac", "flag-only")]
	[DataRow (".aac", "footer")]
	public void SkipPicturesRead_EndsTheTagWhereTheFullReadDoes (string fixture, string shape)
	{
		var (bytes, audioStart) = WithFooterFlag (SpanSaveKit.Fixtures[fixture].Build (), shape == "footer");
		var files = new MockFileSystem ();
		var source = "/in" + fixture;
		files.AddFile (source, bytes);

		var skip = MediaFile.Read (source, new MediaReadOptions { SkipPictures = true }, files);

		Assert.IsTrue (skip.IsSuccess, skip.Error);
		Assert.AreEqual (audioStart, skip.File switch {
			TagLibSharp2.Mpeg.Mp3File mp3 => mp3.Id3v2Size,
			TagLibSharp2.Aac.AacFile aac => aac.Id3v2Size,
			_ => -1,
		});
	}

	[TestMethod]
	public void Read_CountsTheFooterOnlyWhenItIsThere ()
	{
		var plain = new Id3v2Tag (Id3v2Version.V24) { Title = "Title" }.Render ().ToArray ();
		var (flagOnly, bodyEnd) = WithFooterFlag ([.. plain, .. new byte[16]], footer: false);
		var (footer, footerEnd) = WithFooterFlag ([.. plain, .. new byte[16]], footer: true);

		Assert.AreEqual (bodyEnd, Id3v2Tag.Read (flagOnly).BytesConsumed);
		Assert.AreEqual (footerEnd, Id3v2Tag.Read (footer).BytesConsumed);
		Assert.AreEqual (bodyEnd + 10, footerEnd);
	}

	static string Describe (IMediaFile? file) =>
		file is null ? "FAIL" : $"{file.AudioProperties?.Duration.Ticks}/{file.AudioProperties?.SampleRate}/{file.VideoProperties?.Duration.Ticks}/{file.Tag?.Title}";

	// The file with its leading v2.4 tag's footer flag set, and a footer after the body when asked; and where the bytes
	// after the tag start.
	static (byte[] Bytes, int AudioStart) WithFooterFlag (byte[] plain, bool footer)
	{
		Assert.AreEqual ((byte)4, plain[3], "a v2.4 tag");
		var bodyEnd = 10 + ((plain[6] << 21) | (plain[7] << 14) | (plain[8] << 7) | plain[9]);
		var bytes = (byte[])plain.Clone ();
		bytes[5] |= 0x10;
		if (!footer)
			return (bytes, bodyEnd);
		byte[] copy = [(byte)'3', (byte)'D', (byte)'I', .. bytes.AsSpan (3, 7)];
		return ([.. bytes.AsSpan (0, bodyEnd), .. copy, .. bytes.AsSpan (bodyEnd)], bodyEnd + 10);
	}
}
