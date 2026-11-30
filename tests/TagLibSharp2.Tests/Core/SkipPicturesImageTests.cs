// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Text;
using TagLibSharp2.Core;
using TagLibSharp2.Image;
using TagLibSharp2.Tests.Image;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// A still image is the picture, so a SkipPictures read keeps its bytes, reports the pictures as loaded,
/// and saves. A file no reader recognizes fails the same way with or without the option.
/// </summary>
[TestClass]
public sealed class SkipPicturesImageTests
{
	static readonly MediaReadOptions Skip = new () { SkipPictures = true };

	[TestMethod]
	[DataRow ("jpeg", "path")]
	[DataRow ("jpeg", "stream")]
	[DataRow ("jpeg", "data")]
	[DataRow ("jpeg", "async")]
	[DataRow ("png", "path")]
	[DataRow ("png", "stream")]
	[DataRow ("png", "data")]
	[DataRow ("png", "async")]
	[DataRow ("gif", "path")]
	[DataRow ("gif", "stream")]
	[DataRow ("gif", "data")]
	[DataRow ("gif", "async")]
	public void SkipPictures_OfAStillImage_KeepsTheImageAndSaves (string format, string entry)
	{
		var image = Build (format);
		var source = TempPath ("." + format);
		var destination = TempPath ("." + format);
		File.WriteAllBytes (source, image);
		try {
			var result = Open (entry, source, image, Skip);

			Assert.IsTrue (result.IsSuccess, result.Error);
			var file = Assert.IsInstanceOfType<StillImageFile> (result.File);
			Assert.IsTrue (file.PicturesLoaded);
			Assert.AreEqual ("keep me", file.Tag!.Comment);
			CollectionAssert.AreEqual (image, file.Render ().ToArray ());
			var save = file.SaveToFile (destination);
			Assert.IsTrue (save.IsSuccess, save.Error);
			CollectionAssert.AreEqual (image, File.ReadAllBytes (destination));
		} finally {
			File.Delete (source);
			File.Delete (destination);
		}
	}

	[TestMethod]
	[DataRow ("path")]
	[DataRow ("stream")]
	[DataRow ("data")]
	[DataRow ("async")]
	public void SkipPictures_OfAnUnknownFile_FailsAsADefaultReadDoes (string entry)
	{
		var bytes = Encoding.ASCII.GetBytes ("this is not a media file of any kind, just text\n");
		var source = TempPath (".bin");
		File.WriteAllBytes (source, bytes);
		try {
			var plain = Open (entry, source, bytes, default);

			var skipped = Open (entry, source, bytes, Skip);

			Assert.IsFalse (plain.IsSuccess);
			Assert.IsFalse (skipped.IsSuccess);
			Assert.AreEqual (plain.Error, skipped.Error);
		} finally {
			File.Delete (source);
		}
	}

	static MediaFileResult Open (string entry, string path, byte[] bytes, MediaReadOptions options)
	{
		switch (entry) {
			case "path":
				return MediaFile.Read (path, options);
			case "stream": {
					using var stream = new MemoryStream (bytes, writable: false);
					return MediaFile.Read (stream, options, Path.GetFileName (path));
				}
			case "async":
				return MediaFile.ReadAsync (path, options).GetAwaiter ().GetResult ();
			default:
				return MediaFile.ReadFromData (bytes, options, Path.GetFileName (path));
		}
	}

	static byte[] Build (string format) => format switch {
		"jpeg" => ImageTestBuilder.Jpeg (ImageTestBuilder.JpegSegment (0xFE, Encoding.ASCII.GetBytes ("keep me"))),
		"png" => ImageTestBuilder.Png (ImageTestBuilder.PngChunk ("tEXt", Encoding.ASCII.GetBytes ("Comment\0keep me"))),
		_ => ImageTestBuilder.Gif (ImageTestBuilder.GifComment ("keep me")),
	};

	static string TempPath (string extension) =>
		Path.Combine (Path.GetTempPath (), "tls-skip-image-" + Guid.NewGuid ().ToString ("N") + extension);
}
