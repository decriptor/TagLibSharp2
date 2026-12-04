// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;

namespace TagLibSharp2.Tests.Core;

[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Core")]
public class PictureTests
{

	[TestMethod]
	public void DetectMimeType_Jpeg_ReturnsCorrectType ()
	{
		var jpegData = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00 };
		Assert.AreEqual ("image/jpeg", Picture.DetectMimeType (jpegData));
	}

	[TestMethod]
	public void DetectMimeType_Png_ReturnsCorrectType ()
	{
		var pngData = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
		Assert.AreEqual ("image/png", Picture.DetectMimeType (pngData));
	}

	[TestMethod]
	public void DetectMimeType_Gif_ReturnsCorrectType ()
	{
		var gifData = new byte[] { 0x47, 0x49, 0x46, 0x38, 0x39, 0x61 };
		Assert.AreEqual ("image/gif", Picture.DetectMimeType (gifData));
	}

	[TestMethod]
	public void DetectMimeType_Bmp_ReturnsCorrectType ()
	{
		var bmpData = new byte[] { 0x42, 0x4D, 0x00, 0x00 };
		Assert.AreEqual ("image/bmp", Picture.DetectMimeType (bmpData));
	}

	/// <summary>
	/// A RIFF file is WebP only when its form type at offset 8 is <c>WEBP</c> (RFC 9649 §2.4: "RIFF", the file size,
	/// then "WEBP"). Any other form (WAVE, AVI, a cut-off header) is not an image the bytes identify, so the extension
	/// decides, and without one the type is unknown (#234).
	/// </summary>
	[TestMethod]
	[DynamicData (nameof (RiffForms))]
	public void DetectMimeType_RiffIsWebPOnlyWithTheWebPFormType (string form, string? path, string expected)
	{
		Assert.AreEqual (expected, Picture.DetectMimeType (Riff (form), path), $"form '{form}', path '{path}'");
	}

	/// <summary>Every prefix of a WebP file is typed without reading past it: WebP from the twelfth byte on, unknown before.</summary>
	[TestMethod]
	public void DetectMimeType_RiffPrefix_IsWebPOnceTheFormTypeIsThere ()
	{
		var webp = Riff ("WEBP");
		for (var length = 0; length <= webp.Length; length++) {
			var expected = length >= 12 ? "image/webp" : "application/octet-stream";
			Assert.AreEqual (expected, Picture.DetectMimeType (webp.AsSpan (0, length)), $"{length} bytes");
		}
	}

	public static IEnumerable<object?[]> RiffForms ()
	{
		foreach (var path in new string?[] { null, "cover.webp", "cover.jpg", "cover.bin" }) {
			var byExtension = path switch {
				"cover.webp" => "image/webp",
				"cover.jpg" => "image/jpeg",
				_ => "application/octet-stream"
			};
			yield return ["WEBP", path, "image/webp"];
			foreach (var form in new[] { "WAVE", "AVI ", "webp", "WEBQ", "", "WEB" })
				yield return [form, path, byExtension];
		}
	}

	/// <summary>
	/// Every picture type that detects its MIME type from the bytes (ID3v2, FLAC, APE, the Audible cover, and a Matroska
	/// picture given no type) types WAV and AVI bytes as anything but WebP, and a WebP image as WebP (#234).
	/// </summary>
	[TestMethod]
	[DynamicData (nameof (DetectingPictures))]
	public void DetectingPictures_TypeRiffByItsFormType (string carrier, string form, string? expected)
	{
		var data = Riff (form);
		var mime = carrier switch {
			"id3v2" => TagLibSharp2.Id3.Id3v2.Frames.PictureFrame.FromBytes (data).MimeType,
			"flac" => TagLibSharp2.Xiph.FlacPicture.FromBytes (data).MimeType,
			"ape" => new TagLibSharp2.Ape.ApePicture ("cover", PictureType.FrontCover, new BinaryData (data)).MimeType,
			"audible" => new TagLibSharp2.Audible.AudibleCoverPicture (data).MimeType,
			"matroska" => TagLibSharp2.Matroska.MatroskaAttachments.MediaTypeOf (
				new TestPicture ("", PictureType.FrontCover, "", new BinaryData (data))),
			_ => throw new ArgumentOutOfRangeException (nameof (carrier))
		};
		Assert.AreEqual (expected, mime, $"{carrier}, form '{form}'");
	}

	public static IEnumerable<object?[]> DetectingPictures ()
	{
		foreach (var carrier in new[] { "id3v2", "flac", "ape", "audible", "matroska" }) {
			yield return [carrier, "WEBP", "image/webp"];
			// A Matroska picture's attachment needs an image/ type; bytes that are not one get none.
			var other = carrier == "matroska" ? null : "application/octet-stream";
			yield return [carrier, "WAVE", other];
			yield return [carrier, "AVI ", other];
		}
	}

	/// <summary>A RIFF header with <paramref name="form"/> as its form type, followed by a chunk.</summary>
	static byte[] Riff (string form) =>
		[.. "RIFF"u8, 0x1C, 0x00, 0x00, 0x00, .. System.Text.Encoding.ASCII.GetBytes (form), .. "VP8L"u8, 0x0A, 0x00, 0x00, 0x00,
			0x2F, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00];

	[TestMethod]
	public void DetectMimeType_Unknown_ReturnsOctetStream ()
	{
		var unknownData = new byte[] { 0x00, 0x01, 0x02, 0x03 };
		Assert.AreEqual ("application/octet-stream", Picture.DetectMimeType (unknownData));
	}

	[TestMethod]
	public void DetectMimeType_FallbackToExtension_Works ()
	{
		var unknownData = new byte[] { 0x00, 0x01, 0x02, 0x03 };
		Assert.AreEqual ("image/jpeg", Picture.DetectMimeType (unknownData, "cover.jpg"));
		Assert.AreEqual ("image/png", Picture.DetectMimeType (unknownData, "cover.PNG"));
		Assert.AreEqual ("image/tiff", Picture.DetectMimeType (unknownData, "image.tiff"));
	}

	[TestMethod]
	public void DetectMimeType_EmptyData_ReturnsOctetStream ()
	{
		Assert.AreEqual ("application/octet-stream", Picture.DetectMimeType ([]));
	}



	[TestMethod]
	public void SaveToFile_WritesCorrectData ()
	{
		var imageData = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46 };
		var picture = new TestPicture ("image/jpeg", PictureType.FrontCover, "Test", new BinaryData (imageData));

		var tempPath = Path.GetTempFileName ();
		try {
			picture.SaveToFile (tempPath);
			var savedData = File.ReadAllBytes (tempPath);
			CollectionAssert.AreEqual (imageData, savedData);
		} finally {
			File.Delete (tempPath);
		}
	}

	[TestMethod]
	public void ToStream_ReturnsCorrectData ()
	{
		var imageData = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
		var picture = new TestPicture ("image/png", PictureType.BackCover, "Test PNG", new BinaryData (imageData));

		using var stream = picture.ToStream ();
		var streamData = stream.ToArray ();
		CollectionAssert.AreEqual (imageData, streamData);
	}

	[TestMethod]
	public void ToStream_IsNotWritable ()
	{
		var imageData = new byte[] { 0x01, 0x02, 0x03 };
		var picture = new TestPicture ("image/jpeg", PictureType.FrontCover, "", new BinaryData (imageData));

		using var stream = picture.ToStream ();
		Assert.IsFalse (stream.CanWrite);
	}



	/// <summary>
	/// Concrete implementation for testing the abstract Picture class.
	/// </summary>
	sealed class TestPicture : Picture
	{
		public TestPicture (string mimeType, PictureType pictureType, string description, BinaryData pictureData)
		{
			MimeType = mimeType;
			PictureType = pictureType;
			Description = description;
			PictureData = pictureData;
		}

		public override string MimeType { get; }
		public override PictureType PictureType { get; }
		public override string Description { get; }
		public override BinaryData PictureData { get; }
	}

}
