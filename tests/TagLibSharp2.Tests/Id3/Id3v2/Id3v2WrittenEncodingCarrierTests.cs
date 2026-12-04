// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Id3.Id3v2.Frames;
using TagLibSharp2.Tests.Core;

namespace TagLibSharp2.Tests.Id3.Id3v2;

/// <summary>
/// Pictures and text added to the ID3v2 tag of every format that carries one (MP3, raw AAC, MPEG-PS, WAV, AIFF, DSF,
/// DFF and AVI) read back in order from the saved file, and every encoding byte written is one the tag's version
/// defines: ISO-8859-1 or UTF-16 with a BOM in ID3v2.3, the frame's own UTF-8 in ID3v2.4 (issue #255). Each carrier
/// is saved by every save entry point it has: its span render, path save with the original bytes (sync and async), path
/// save from its source (sync and async), and in-place save (sync and async).
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Id3")]
[TestCategory ("Id3v2")]
public class Id3v2WrittenEncodingCarrierTests
{
	static readonly byte[] Front = [0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10, 0x4A, 0x46, 0x49, 0x46, 0, 1, 0xFF, 0xD9];
	static readonly byte[] Back = [0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10, 0x4A, 0x46, 0x49, 0x46, 0, 2, 0xFF, 0xD9];

	/// <summary>Every save entry point the carriers have.</summary>
	internal static readonly string[] Saves = ["render", "path-with-data", "async-path-with-data", "path", "async-path", "in-place", "async-in-place"];

	/// <summary>Whether <paramref name="format"/> has the save <paramref name="save"/>: WAV and AIFF have none that takes the original bytes.</summary>
	internal static bool HasSave (string format, string save) =>
		!(format is "wav" or "aiff" && save.EndsWith ("with-data", StringComparison.Ordinal));

	/// <summary>
	/// Reads <paramref name="original"/> as a file named for <paramref name="extension"/> (from data for the span render,
	/// from a path otherwise), edits its ID3v2 tag, saves it through <paramref name="save"/> and returns the bytes saved.
	/// </summary>
	internal static async Task<byte[]> ReadEditAndSaveAsync (byte[] original, string extension, string save, Action<Id3v2Tag> edit)
	{
		var files = new MockFileSystem ();
		var name = "/file" + extension;
		files.AddFile (name, original);
		var read = save == "render" ? MediaFile.ReadFromData (original, name) : MediaFile.Read (name, files);
		Assert.IsTrue (read.IsSuccess, read.Error);
		var file = (IMediaFile)read.File!;
		edit (Id3v22CarrierBuilder.Id3 (file)!);
		return await SaveAsync (file, original, files, name, save);
	}
	static readonly byte[] Versions = [3, 4];
	static readonly string[] Texts = ["Cover", "日本語"];

	public static IEnumerable<object[]> Rows =>
		from format in Id3v22CarrierBuilder.Formats
		from version in Versions
		from text in Texts
		from save in Saves
		where HasSave (format.Format, save)
		select new object[] { format.Format, format.Extension, version, text, save };

	[TestMethod]
	[DynamicData (nameof (Rows))]
	public async Task Save_PicturesAndTitleInCarrier_ReadBackInOrderWithTheVersionsEncoding (string format, string extension, byte version, string text, string save)
	{
		var original = Id3v22CarrierBuilder.Build (format, [.. TestBuilders.Id3v2.CreateHeader (version, 16), .. new byte[16]]);
		var files = new MockFileSystem ();
		var name = "/file" + extension;
		files.AddFile (name, original);
		var read = save == "render" ? MediaFile.ReadFromData (original, name) : MediaFile.Read (name, files);
		Assert.IsTrue (read.IsSuccess, read.Error);
		var file = (IMediaFile)read.File!;
		var id3 = Id3v22CarrierBuilder.Id3 (file)!;
		Assert.AreEqual (version, id3.Version, "source tag version");

		id3.Title = text;
		id3.AddPicture (new PictureFrame ("image/jpeg", PictureType.FrontCover, text, Front));
		id3.AddPicture (new PictureFrame ("image/jpeg", PictureType.BackCover, "Back", Back));
		var saved = await SaveAsync (file, original, files, name, save);

		var reread = MediaFile.ReadFromData (saved, name);
		Assert.IsTrue (reread.IsSuccess, reread.Error);
		var tag = Id3v22CarrierBuilder.Id3 (reread.File!)!;
		Assert.AreEqual (text, tag.Title);
		Assert.AreEqual ($"FrontCover:{text}:{Front.Length}|BackCover:Back:{Back.Length}",
			string.Join ("|", tag.Pictures.Select (p => $"{p.PictureType}:{p.Description}:{p.PictureData.Length}")));
		CollectionAssert.AreEqual (Back, tag.Pictures[1].PictureData.ToArray ());

		var written = WrittenTag (saved);
		Assert.AreEqual (version, written[3], "written version");
		var expected = version == 4 ? (byte)TextEncodingType.Utf8
			: text == "Cover" ? (byte)TextEncodingType.Latin1 : (byte)TextEncodingType.Utf16WithBom;
		foreach (var (id, body) in Id3v2WrittenEncodingTests.WrittenFrames (written).Where (f => f.Id is "TIT2" || f.Id == "APIC" && f.Body.AsSpan ().IndexOf (System.Text.Encoding.ASCII.GetBytes ("Back")) < 0))
			Assert.AreEqual (expected, body[0], id + " encoding byte");
	}

	static async Task<byte[]> SaveAsync (IMediaFile file, byte[] original, MockFileSystem files, string name, string save)
	{
		if (save == "render")
			return SkipPicturesFixtures.Render (file, original)!;

		var result = await SaveResultAsync (file, original, files, name, save);
		Assert.IsTrue (result.IsSuccess, result.Error);
		return files.ReadAllBytes (save.EndsWith ("in-place", StringComparison.Ordinal) ? name : "/out");
	}

	/// <summary>
	/// The result of saving <paramref name="file"/> through <paramref name="save"/>, any entry but the span render: to
	/// "/out", or over <paramref name="name"/> in place.
	/// </summary>
	internal static async Task<FileWriteResult> SaveResultAsync (IMediaFile file, byte[] original, MockFileSystem files, string name, string save)
	{
		var type = file.GetType ();
		var result = save switch {
			"path-with-data" => file switch {
				TagLibSharp2.Mpeg.Mp3File f => f.SaveToFile ("/out", original, files),
				TagLibSharp2.Aac.AacFile f => f.SaveToFile ("/out", original, files),
				TagLibSharp2.Mpeg.MpegPsFile f => f.SaveToFile ("/out", original, files),
				TagLibSharp2.Dsf.DsfFile f => f.SaveToFile ("/out", original, files),
				TagLibSharp2.Dff.DffFile f => f.SaveToFile ("/out", original, files),
				TagLibSharp2.Riff.AviFile f => f.SaveToFile ("/out", original, files),
				_ => throw new ArgumentException (type.Name),
			},
			"async-path-with-data" => await (file switch {
				TagLibSharp2.Mpeg.Mp3File f => f.SaveToFileAsync ("/out", original, files),
				TagLibSharp2.Aac.AacFile f => f.SaveToFileAsync ("/out", original, files),
				TagLibSharp2.Mpeg.MpegPsFile f => f.SaveToFileAsync ("/out", original, files),
				TagLibSharp2.Dsf.DsfFile f => f.SaveToFileAsync ("/out", original, files),
				TagLibSharp2.Dff.DffFile f => f.SaveToFileAsync ("/out", original, files),
				TagLibSharp2.Riff.AviFile f => f.SaveToFileAsync ("/out", original, files),
				_ => throw new ArgumentException (type.Name),
			}),
			"path" => (FileWriteResult)type.GetMethod ("SaveToFile", [typeof (string), typeof (IFileSystem)])!.Invoke (file, ["/out", files])!,
			"async-path" => await (Task<FileWriteResult>)type.GetMethod ("SaveToFileAsync", [typeof (string), typeof (IFileSystem), typeof (CancellationToken)])!
				.Invoke (file, ["/out", files, CancellationToken.None])!,
			"async-in-place" => await (Task<FileWriteResult>)type.GetMethod ("SaveToFileAsync", [typeof (IFileSystem), typeof (CancellationToken)])!
				.Invoke (file, [files, CancellationToken.None])!,
			// SaveToFile (fileSystem), or, for WAV and AIFF, which have none, a path save over the source.
			_ => type.GetMethod ("SaveToFile", [typeof (IFileSystem)]) is { } inPlace
				? (FileWriteResult)inPlace.Invoke (file, [files])!
				: (FileWriteResult)type.GetMethod ("SaveToFile", [typeof (string), typeof (IFileSystem)])!.Invoke (file, [name, files])!,
		};
		return result;
	}

	/// <summary>The ID3v2.3 or ID3v2.4 tag in a saved carrier.</summary>
	internal static byte[] WrittenTag (byte[] file)
	{
		for (var at = file.AsSpan ().IndexOf ("ID3"u8); at >= 0;) {
			if (file[at + 3] is 3 or 4 && file[at + 4] == 0) {
				var size = Id3v2Header.Read (file.AsSpan (at)).Header.TotalSize;
				return file.AsSpan (at, (int)size).ToArray ();
			}
			var next = file.AsSpan (at + 1).IndexOf ("ID3"u8);
			at = next < 0 ? -1 : at + 1 + next;
		}
		Assert.Fail ("no ID3v2.3 or v2.4 tag in the saved file");
		return [];
	}
}
