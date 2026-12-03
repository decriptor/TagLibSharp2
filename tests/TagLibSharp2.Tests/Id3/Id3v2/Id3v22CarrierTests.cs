// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.Tests.Kit;

using V22 = TagLibSharp2.Tests.TestBuilders.Id3v2;

namespace TagLibSharp2.Tests.Id3.Id3v2;

/// <summary>
/// An ID3v2.2 tag in every format that carries ID3v2, read through every entry point, then saved with no edit, with
/// one field edited, and after <see cref="Tag.Clear"/> (issue #187). A save that writes the tag writes it as ID3v2.3
/// with every field; one that does not keeps the original v2.2 bytes.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Id3")]
[TestCategory ("Id3v2")]
public class Id3v22CarrierTests
{
	static readonly byte[] Cover = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01, 0x3C, 0xC3, 0xFF, 0xD9];

	// XYZ (experimental, no v2.3 ID) sits between frames, so a walk that stops there loses the rest.
	static readonly byte[] Tag = V22.CreateTagV22 (
		V22.CreateTextFrameV22 ("TT2", "A/B"),
		V22.CreateTextFrameV22 ("TP1", "C/D"),
		V22.CreateTextFrameV22 ("TAL", "Album"),
		V22.CreateFrameV22 ("XYZ", [1, 2, 3]),
		V22.CreateTextFrameV22 ("TYE", "1999"),
		V22.CreateTextFrameV22 ("TRK", "3/9"),
		V22.CreateTextFrameV22 ("TCP", "1"),
		V22.CreateFrameV22 ("COM", [0, .. "eng"u8.ToArray (), 0, .. "Comment"u8.ToArray ()]),
		V22.CreatePictureFrameV22 ("JPG", 3, "Front", Cover));

	const string AllFields = "A/B|C/D|Album|1999|3/9|True|Comment|image/jpeg FrontCover Front 16";
	const string Edited = "Edited|C/D|Album|1999|3/9|True|Comment|image/jpeg FrontCover Front 16";
	const string NoTag = "no ID3v2 fields";

	static readonly string[] Edits = ["none", "title", "clear"];

	// An AIFF read from a stream does not keep its sound, and every save of it is refused whatever its tags.
	public static IEnumerable<object[]> Cases =>
		from format in Id3v22CarrierBuilder.Formats
		from entry in SkipPicturesFixtures.Entries.Append ("own")
		where !(format.Format == "aiff" && entry is "stream" or "async-stream")
		from edit in Edits
		select new object[] { format.Format, format.Extension, entry, edit };

	[TestMethod]
	[DynamicData (nameof (Cases))]
	public void Save_V22Tag_WritesAReadableTagWithEveryField (string format, string extension, string entry, string edit)
	{
		var original = Id3v22CarrierBuilder.Build (format, Tag);
		var file = Read (original, format, extension, entry);
		var id3 = Id3v22CarrierBuilder.Id3 (file)!;
		Assert.AreEqual (AllFields, Fields (id3), "read");

		if (edit == "title")
			id3.Title = "Edited";
		else if (edit == "clear")
			id3.Clear ();
		var saved = Save (file, original);

		var reread = MediaFile.ReadFromData (saved, "saved" + extension);
		Assert.IsTrue (reread.IsSuccess, reread.Error);
		var expected = edit switch { "title" => Edited, "clear" => NoTag, _ => AllFields };
		Assert.AreEqual (expected, Fields (Id3v22CarrierBuilder.Id3 (reread.File!)));
		AssertOnlyV23OrTheOriginal (saved, original);
	}

	public static IEnumerable<object[]> SkipCases =>
		from format in Id3v22CarrierBuilder.Formats
		from entry in SkipPicturesFixtures.Entries
		select new object[] { format.Format, format.Extension, entry };

	// A SkipPictures read copies the tag without its pictures, walking the frames with the same rules.
	[TestMethod]
	[DynamicData (nameof (SkipCases))]
	public void SkipPicturesRead_V22Tag_ReadsEveryFieldButThePicture (string format, string extension, string entry)
	{
		var original = Id3v22CarrierBuilder.Build (format, Tag);

		var read = SkipPicturesFixtures.Read (original, "file" + extension, entry, skip: true);

		Assert.IsTrue (read.IsSuccess, read.Error);
		Assert.AreEqual ("A/B|C/D|Album|1999|3/9|True|Comment|", Fields (Id3v22CarrierBuilder.Id3 (read.File!)));
	}

	// A cut or changed v2.2 tag is read and saved without an exception, through the span read, a stream read and a
	// SkipPictures stream read.
	[TestMethod]
	public void HostileV22Tag_ReadsAndSavesWithoutThrowing ()
	{
		var file = Id3v22CarrierBuilder.Build ("mp3", Tag);
		var tagLength = (int)Id3v2Header.Read (file).Header.TotalSize;
		static void ReadAndSave (byte[] data)
		{
			var span = TagLibSharp2.Mpeg.Mp3File.Read (data);
			if (span.IsSuccess)
				_ = span.File!.Render (data);
			_ = MediaFile.Read (new MemoryStream (data, writable: false), "file.mp3");
			_ = MediaFile.Read (new MemoryStream (data, writable: false), new MediaReadOptions { SkipPictures = true }, "file.mp3");
		}

		Hostile.EveryTruncation (file.AsSpan (0, tagLength + 64).ToArray (), ReadAndSave);
		Hostile.ByteFlips (file, ReadAndSave, start: 0, length: tagLength);
	}

	// Every ID3v2 header in the saved file is v2.3, or the original v2.2 tag kept byte for byte.
	static void AssertOnlyV23OrTheOriginal (byte[] saved, byte[] original)
	{
		var at = saved.AsSpan ().IndexOf ("ID3\u0002"u8);
		if (at >= 0) {
			var from = original.AsSpan ().IndexOf ("ID3\u0002"u8);
			var stored = original.AsSpan (from, (int)Id3v2Header.Read (original.AsSpan (from)).Header.TotalSize);
			Assert.IsTrue (saved.AsSpan (at).StartsWith (stored), "a v2.2 header over bytes that are not the original tag");
		}
		Assert.AreEqual (-1, saved.AsSpan ().IndexOf ("ID3\u0004"u8), "a v2.4 tag");
	}

	// DSF and DFF read from a path or a stream leave the sound where it is, so they are saved to a file; the rest render.
	static byte[] Save (object file, byte[] original)
	{
		var files = new MockFileSystem ();
		FileWriteResult? result = file switch {
			TagLibSharp2.Dsf.DsfFile dsf => dsf.SaveToFile ("/saved", original, files),
			TagLibSharp2.Dff.DffFile dff => dff.SaveToFile ("/saved", original, files),
			_ => null
		};
		if (result is null)
			return SkipPicturesFixtures.Render (file, original)!;
		Assert.IsTrue (result.Value.IsSuccess, result.Value.Error);
		return files.ReadAllBytes ("/saved");
	}

	static string Fields (Id3v2Tag? tag)
	{
		if (tag is null || tag.IsEmpty)
			return NoTag;
		var pictures = string.Join (",", tag.Pictures.Select (p => $"{p.MimeType} {p.PictureType} {p.Description} {p.PictureData.Length}"));
		return $"{tag.Title}|{string.Join (";", tag.Performers)}|{tag.Album}|{tag.Year}|{tag.Track}/{tag.TotalTracks}|{tag.IsCompilation}|{tag.Comment}|{pictures}";
	}

	static object Read (byte[] bytes, string format, string extension, string entry)
	{
		if (entry != "own") {
			var result = SkipPicturesFixtures.Read (bytes, "file" + extension, entry, skip: false);
			Assert.IsTrue (result.IsSuccess, result.Error);
			return result.File!;
		}

		object? file = format switch {
			"mp3" => TagLibSharp2.Mpeg.Mp3File.Read (bytes).File,
			"aac" => TagLibSharp2.Aac.AacFile.Read (bytes).File,
			"mpg" => TagLibSharp2.Mpeg.MpegPsFile.Read (bytes).File,
			"wav" => TagLibSharp2.Riff.WavFile.Read (bytes).File,
			"aiff" => TagLibSharp2.Aiff.AiffFile.Read (bytes).File,
			"dsf" => TagLibSharp2.Dsf.DsfFile.Read (bytes).File,
			"dff" => TagLibSharp2.Dff.DffFile.Read (bytes).File,
			"avi" => TagLibSharp2.Riff.AviFile.Read (bytes).File,
			_ => null
		};
		Assert.IsNotNull (file, format);
		return file;
	}
}
