// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Security.Cryptography;
using TagLibSharp2.Core;
using TagLibSharp2.Image;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.Tests.Kit;
using static TagLibSharp2.Tests.Image.ImageTestBuilder;

namespace TagLibSharp2.Tests.Image;

/// <summary>
/// A still-image path save writes the same bytes as <see cref="StillImageFile.Render"/>.
/// The hashes are the bytes a path save wrote at 1322374a.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class ImagePathSaveTests
{
	[TestMethod]
	[DataRow ("noop", "E8B358D41E5ED04327921256E0EC031B72CC47AE60BBCF45B0EB7C739D88967E")]
	[DataRow ("comment-same", "E8B358D41E5ED04327921256E0EC031B72CC47AE60BBCF45B0EB7C739D88967E")]
	public void JpegPathSave_BytesEqualRender (string op, string expectedHash)
	{
		var data = JpegInput (op);
		var fs = new MockFileSystem ();
		fs.AddFile ("/in.jpg", data);
		var read = StillImageFile.ReadFromFile ("/in.jpg", fs);
		Assert.IsTrue (read.IsSuccess, read.Error);
		Apply (read.File!, op);
		var rendered = read.File!.Render ().ToArray ();

		var save = read.File.SaveToFile ("/out.jpg", fs);

		Assert.IsTrue (save.IsSuccess, save.Error);
		var written = fs.ReadAllBytes ("/out.jpg");
		CollectionAssert.AreEqual (rendered, written, op);
		Assert.AreEqual (expectedHash, Convert.ToHexString (SHA256.HashData (written)), op);
	}

	// An empty source path is not a file to re-open. The save writes the bytes already read, even if that path
	// later holds something shorter.
	[TestMethod]
	public void JpegPathSave_EmptySourcePath_WritesTheOpenedBytes ()
	{
		var data = Jpeg (JpegSegment (0xFE, "old"u8.ToArray ()));
		var fs = new MockFileSystem ();
		fs.AddFile ("", data);
		var read = StillImageFile.ReadFromFile ("", fs);
		Assert.IsTrue (read.IsSuccess, read.Error);
		fs.AddFile ("", [0x00]);

		var save = read.File!.SaveToFile ("/out.jpg", fs);

		Assert.IsTrue (save.IsSuccess, save.Error);
		CollectionAssert.AreEqual (data, fs.ReadAllBytes ("/out.jpg"));
	}

	/// <summary>The scan is 80 KB of 0x11. The hash is the path save of that edit at 1322374a.</summary>

	/// <summary>
	/// SOS, the entropy bytes and EOI are one range. Twelve of those bytes are SOS and EOI, so 65524
	/// entropy bytes make a range of one chunk. The hash is that edit's Render at 1322374a.
	/// </summary>

	/// <summary>One entropy byte more makes the scan range one byte past a chunk.</summary>

	/// <summary>
	/// A path save stays under a fixed ceiling at three scan sizes. Render of the same edit grows with the scan.
	/// </summary>

	[TestMethod]
	[DataRow ("noop", "52B843CD828B9210F16992640E8C8BA9704B65E8F1C6F1D46492DCF130D6A55B")]
	[DataRow ("comment-same", "0B09E5A56B0EDE41FCF1C6C6E835F80CD87AE103BBE932F4F6E2E315FB7E4B59")]
	public void PngPathSave_BytesEqualRender (string op, string expectedHash)
	{
		var data = PngInput (op);
		var fs = new MockFileSystem ();
		fs.AddFile ("/in.png", data);
		var read = StillImageFile.ReadFromFile ("/in.png", fs);
		Assert.IsTrue (read.IsSuccess, read.Error);
		ApplyPng (read.File!, op);
		var rendered = read.File!.Render ().ToArray ();

		var save = read.File.SaveToFile ("/out.png", fs);

		Assert.IsTrue (save.IsSuccess, save.Error);
		var written = fs.ReadAllBytes ("/out.png");
		CollectionAssert.AreEqual (rendered, written, op);
		Assert.AreEqual (expectedHash, Convert.ToHexString (SHA256.HashData (written)), op);
	}

	/// <summary>The IDAT chunk is 80 KB. The hash is the path save of that title edit at 1322374a.</summary>

	/// <summary>
	/// The IDAT chunk and IEND are one range. A payload of 65512 leaves that range at one chunk.
	/// The hash is that title edit's Render at 1322374a.
	/// </summary>

	/// <summary>One payload byte more makes the IDAT and IEND range one byte past a chunk.</summary>


	[TestMethod]
	[DataRow ("tiff", "59753EFEE53644237F9F0F4299A3B7178C949D9447626418365C7D4E15005DBC")]
	[DataRow ("dng", "96507B9AA0101B7949BE6B6E9761FE0B57B58BB977DED0232CD9096A1374BE5C")]
	public void TiffPathSave_BytesEqualRender (string format, string expectedHash) =>
		AssertPathSaveMatchesRender (TiffHeader (format), format, expectedHash);

	/// <summary>The file is a TIFF or DNG header followed by 80 KB. A path save copies that range in chunks.</summary>
	[TestMethod]
	[DataRow ("tiff", false)]
	[DataRow ("tiff", true)]
	[DataRow ("dng", false)]
	[DataRow ("dng", true)]
	public async Task TiffPathSave_OverOneChunk_CopiesTheFileInChunks (string format, bool saveAsync)
	{
		var data = HeaderAndTrailingBytes (TiffHeader (format));
		await AssertWholeFileCopiedInChunks (data, "/in." + format, "/out." + format, saveAsync);
	}

	[TestMethod]
	[DataRow ("noop", "5B86097573C47754ABA72DC155E0C91A7862DD79EE5E83CA5A0C0D0CB533F4AE")]
	[DataRow ("comment-same", "5B86097573C47754ABA72DC155E0C91A7862DD79EE5E83CA5A0C0D0CB533F4AE")]
	public void GifPathSave_BytesEqualRender (string op, string expectedHash)
	{
		var data = GifInput (op);
		var fs = new MockFileSystem ();
		fs.AddFile ("/in.gif", data);
		var read = StillImageFile.ReadFromFile ("/in.gif", fs);
		Assert.IsTrue (read.IsSuccess, read.Error);
		ApplyGif (read.File!, op);
		var rendered = read.File!.Render ().ToArray ();

		var save = read.File.SaveToFile ("/out.gif", fs);

		Assert.IsTrue (save.IsSuccess, save.Error);
		var written = fs.ReadAllBytes ("/out.gif");
		CollectionAssert.AreEqual (rendered, written, op);
		Assert.AreEqual (expectedHash, Convert.ToHexString (SHA256.HashData (written)), op);
	}

	/// <summary>The image block is 80 KB. The hash is the path save of that comment edit at 1322374a.</summary>

	/// <summary>
	/// The image descriptor through its terminator, plus the trailer, are one range.
	/// An image block of 65535 leaves that range at one chunk. The hash is that comment edit's Render at 1322374a.
	/// </summary>

	/// <summary>One image byte more makes that range one byte past a chunk.</summary>


	[TestMethod]
	[DataRow ("A838D2A6E158A95650468B27AE71DADC92C08B08C5173C822A932E7B7703E774")]
	public void BmpPathSave_BytesEqualRender (string expectedHash) =>
		AssertPathSaveMatchesRender (Bmp (4, 2), "bmp", expectedHash);

	/// <summary>
	/// The file is a BMP header followed by pixels out to 80 KB. A path save copies that range in chunks.
	/// </summary>
	[TestMethod]
	[DataRow (false)]
	[DataRow (true)]
	public async Task BmpPathSave_OverOneChunk_CopiesTheFileInChunks (bool saveAsync)
	{
		var data = HeaderAndTrailingBytes (Bmp (1, 1));
		await AssertWholeFileCopiedInChunks (data, "/in.bmp", "/out.bmp", saveAsync);
	}

	[TestMethod]
	[DataRow ("70D06D76319B1B57A94CE8A15C61DDBA97CAE09449EDCCFF98DDA08CBC790AF6")]
	public void PcxPathSave_BytesEqualRender (string expectedHash) =>
		AssertPathSaveMatchesRender (Pcx (0, 0, 1, 1, planes: 1), "pcx", expectedHash);

	/// <summary>An 80 KB PCX is a header and the bytes after it. A path save copies that range in chunks.</summary>
	[TestMethod]
	[DataRow (false)]
	[DataRow (true)]
	public async Task PcxPathSave_OverOneChunk_CopiesTheFileInChunks (bool saveAsync)
	{
		var data = HeaderAndTrailingBytes (Pcx (0, 0, 1, 1, planes: 1));
		await AssertWholeFileCopiedInChunks (data, "/in.pcx", "/out.pcx", saveAsync);
	}

	[TestMethod]
	[DataRow ("P4", "pbm", "D4A32CD03B3F1505B9C4F1C75FA6486FCA66966838AC6CF05116F187D0B67F26")]
	[DataRow ("P5", "pgm", "163DA6D87F525A13D835FACB08F325319D1B1A27EEB3449C357902F2475B9019")]
	[DataRow ("P6", "ppm", "418B52874B4A321F1008AFE7BE2880BF8BE33DF6EA82B04FB122E0D0F902ED36")]
	public void NetpbmPathSave_BytesEqualRender (string magic, string extension, string expectedHash) =>
		AssertPathSaveMatchesRender (NetpbmHeader (magic), extension, expectedHash);

	/// <summary>
	/// An 80 KB Netpbm file is a header and the bytes after it. A path save copies that range in chunks.
	/// </summary>
	[TestMethod]
	[DataRow ("P4", "pbm", false)]
	[DataRow ("P4", "pbm", true)]
	[DataRow ("P5", "pgm", false)]
	[DataRow ("P5", "pgm", true)]
	[DataRow ("P6", "ppm", false)]
	[DataRow ("P6", "ppm", true)]
	public async Task NetpbmPathSave_OverOneChunk_CopiesTheFileInChunks (string magic, string extension, bool saveAsync)
	{
		var data = HeaderAndTrailingBytes (NetpbmHeader (magic));
		await AssertWholeFileCopiedInChunks (data, "/in." + extension, "/out." + extension, saveAsync);
	}

	[TestMethod]
	[DataRow ("41E5A673AEAFEF7655FF3785442EF6EFB7469DAC0D9E86FE9E5840832FC8541F")]
	public void SvgPathSave_BytesEqualRender (string expectedHash) =>
		AssertPathSaveMatchesRender ("<svg width=\"2\" height=\"3\"></svg>"u8.ToArray (), "svg", expectedHash);

	/// <summary>
	/// The padding sits inside the root element, so the file stays an SVG and is longer than one chunk.
	/// </summary>
	[TestMethod]
	[DataRow (false)]
	[DataRow (true)]
	public async Task SvgPathSave_OverOneChunk_CopiesTheFileInChunks (bool saveAsync)
	{
		await AssertWholeFileCopiedInChunks (SvgOfLength (BytesPastOneChunk), "/in.svg", "/out.svg", saveAsync);
	}

	/// <summary>
	/// A file of exactly one chunk used to be a single write. The path save still re-reads the source once.
	/// </summary>
	[TestMethod]
	[DataRow ("tiff", false)]
	[DataRow ("tiff", true)]
	[DataRow ("dng", false)]
	[DataRow ("dng", true)]
	[DataRow ("bmp", false)]
	[DataRow ("bmp", true)]
	[DataRow ("pcx", false)]
	[DataRow ("pcx", true)]
	[DataRow ("pbm", false)]
	[DataRow ("pbm", true)]
	[DataRow ("pgm", false)]
	[DataRow ("pgm", true)]
	[DataRow ("ppm", false)]
	[DataRow ("ppm", true)]
	[DataRow ("svg", false)]
	[DataRow ("svg", true)]
	public async Task WholeFilePathSave_ExactChunk_RereadsTheSource (string format, bool saveAsync)
	{
		var data = WholeFile (format, ChunkBoundedFileSystem.MaxChunk);
		await AssertWholeFileCopiedInChunks (data, "/in." + format, "/out." + format, saveAsync);
	}

	/// <summary>One byte past a chunk is still copied from the source, not written as one buffer.</summary>
	[TestMethod]
	[DataRow ("tiff", false)]
	[DataRow ("tiff", true)]
	[DataRow ("dng", false)]
	[DataRow ("dng", true)]
	[DataRow ("bmp", false)]
	[DataRow ("bmp", true)]
	[DataRow ("pcx", false)]
	[DataRow ("pcx", true)]
	[DataRow ("pbm", false)]
	[DataRow ("pbm", true)]
	[DataRow ("pgm", false)]
	[DataRow ("pgm", true)]
	[DataRow ("ppm", false)]
	[DataRow ("ppm", true)]
	[DataRow ("svg", false)]
	[DataRow ("svg", true)]
	public async Task WholeFilePathSave_OneBytePastOneChunk_CopiesInChunks (string format, bool saveAsync)
	{
		var data = WholeFile (format, ChunkBoundedFileSystem.MaxChunk + 1);
		await AssertWholeFileCopiedInChunks (data, "/in." + format, "/out." + format, saveAsync);
	}

	/// <summary>
	/// These formats copy one range and Render shares that buffer.
	/// The path save of a 1, 2 and 4 MiB file stays under a fixed ceiling.
	/// </summary>
	[TestMethod]
	[DoNotParallelize]
	[DataRow ("tiff")]
	[DataRow ("dng")]
	[DataRow ("bmp")]
	[DataRow ("pcx")]
	[DataRow ("pbm")]
	[DataRow ("pgm")]
	[DataRow ("ppm")]
	[DataRow ("svg")]
	public void WholeFilePathSave_AllocationStaysUnderTheCeiling (string format)
	{
		const int n = 1024 * 1024;
		const long ceiling = 256 * 1024;
		var saves = new long[3];
		for (var size = 0; size < 3; size++) {
			var length = n << size;
			var data = WholeFile (format, length);
			var fs = new ChunkBoundedFileSystem (data.Length + ChunkBoundedFileSystem.MaxChunk);
			var source = "/in." + format;
			var path = "/out-" + length + "." + format;
			fs.Add (source, data);
			fs.MaxRead = data.Length;
			var read = StillImageFile.ReadFromFile (source, fs);
			fs.MaxRead = ChunkBoundedFileSystem.MaxChunk;
			Assert.IsTrue (read.IsSuccess, read.Error);
			var warm = read.File!.SaveToFile (path, fs);
			Assert.IsTrue (warm.IsSuccess, warm.Error);

			FileWriteResult save = default;
			saves[size] = LeastAllocated (() => save = read.File.SaveToFile (path, fs));
			Assert.IsTrue (save.IsSuccess, save.Error);
			Assert.AreEqual (length, fs.Bytes (path).Length);
			Assert.IsLessThanOrEqualTo (ceiling, saves[size]);
		}

		var high = Math.Max (saves[0], Math.Max (saves[1], saves[2]));
		var low = Math.Min (saves[0], Math.Min (saves[1], saves[2]));
		Assert.IsLessThan (64 * 1024, high - low, $"{format} allocated {saves[0]}, {saves[1]}, {saves[2]}");
	}

	/// <summary>
	/// These formats have no tag, so a field edit and Clear cannot run.
	/// A path save writes the original bytes. The hashes are those files at 1322374a.
	/// </summary>
	[TestMethod]
	[DataRow ("tiff", "59753EFEE53644237F9F0F4299A3B7178C949D9447626418365C7D4E15005DBC")]
	[DataRow ("dng", "96507B9AA0101B7949BE6B6E9761FE0B57B58BB977DED0232CD9096A1374BE5C")]
	[DataRow ("bmp", "A838D2A6E158A95650468B27AE71DADC92C08B08C5173C822A932E7B7703E774")]
	[DataRow ("pcx", "70D06D76319B1B57A94CE8A15C61DDBA97CAE09449EDCCFF98DDA08CBC790AF6")]
	[DataRow ("pbm", "D4A32CD03B3F1505B9C4F1C75FA6486FCA66966838AC6CF05116F187D0B67F26")]
	[DataRow ("pgm", "163DA6D87F525A13D835FACB08F325319D1B1A27EEB3449C357902F2475B9019")]
	[DataRow ("ppm", "418B52874B4A321F1008AFE7BE2880BF8BE33DF6EA82B04FB122E0D0F902ED36")]
	[DataRow ("svg", "41E5A673AEAFEF7655FF3785442EF6EFB7469DAC0D9E86FE9E5840832FC8541F")]
	public void WholeFilePathSave_HasNoTag_AndSavedBytesEqualTheOriginal (string format, string expectedHash)
	{
		var data = OriginalWholeFile (format);
		var fs = new MockFileSystem ();
		var source = "/in." + format;
		fs.AddFile (source, data);
		var read = StillImageFile.ReadFromFile (source, fs);
		Assert.IsTrue (read.IsSuccess, read.Error);
		Assert.IsNull (read.File!.Tag, format);

		var save = read.File.SaveToFile ("/out." + format, fs);

		Assert.IsTrue (save.IsSuccess, save.Error);
		var written = fs.ReadAllBytes ("/out." + format);
		CollectionAssert.AreEqual (data, written, format);
		CollectionAssert.AreEqual (read.File.Render ().ToArray (), written, format);
		Assert.AreEqual (expectedHash, Convert.ToHexString (SHA256.HashData (written)), format);
	}

	static async Task AssertEditedRangeCopiedInChunks (
		StillImageFile file,
		ChunkBoundedFileSystem fs,
		string destination,
		bool saveAsync,
		int writtenLength,
		string expectedHash)
	{
		fs.ResetSourceLengthGets ();
		var rendered = file.Render ().ToArray ();

		var save = saveAsync
			? await file.SaveToFileAsync (destination, fs)
			: file.SaveToFile (destination, fs);

		Assert.IsTrue (save.IsSuccess, save.Error);
		Assert.AreEqual (1, fs.SourceLengthGets);
		var written = fs.Bytes (destination);
		Assert.AreEqual (writtenLength, written.Length);
		CollectionAssert.AreEqual (rendered, written);
		Assert.AreEqual (expectedHash, Convert.ToHexString (SHA256.HashData (written)));
	}

	static byte[] OriginalWholeFile (string format) => format switch {
		"tiff" => TiffHeader ("tiff"),
		"dng" => TiffHeader ("dng"),
		"bmp" => Bmp (4, 2),
		"pcx" => Pcx (0, 0, 1, 1, planes: 1),
		"pbm" => NetpbmHeader ("P4"),
		"pgm" => NetpbmHeader ("P5"),
		"ppm" => NetpbmHeader ("P6"),
		_ => "<svg width=\"2\" height=\"3\"></svg>"u8.ToArray ()
	};

	static byte[] WholeFile (string format, int length) => format switch {
		"tiff" => HeaderAndTrailingBytes (TiffHeader ("tiff"), length),
		"dng" => HeaderAndTrailingBytes (TiffHeader ("dng"), length),
		"bmp" => HeaderAndTrailingBytes (Bmp (1, 1), length),
		"pcx" => HeaderAndTrailingBytes (Pcx (0, 0, 1, 1, planes: 1), length),
		"pbm" => HeaderAndTrailingBytes (NetpbmHeader ("P4"), length),
		"pgm" => HeaderAndTrailingBytes (NetpbmHeader ("P5"), length),
		"ppm" => HeaderAndTrailingBytes (NetpbmHeader ("P6"), length),
		_ => SvgOfLength (length)
	};

	static byte[] SvgOfLength (int length)
	{
		var open = "<svg width=\"2\" height=\"3\">"u8;
		var close = "</svg>"u8;
		var data = new byte[length];
		open.CopyTo (data);
		Array.Fill (data, (byte)' ', open.Length, length - open.Length - close.Length);
		close.CopyTo (data.AsSpan (length - close.Length));
		return data;
	}

	const int BytesPastOneChunk = 80 * 1024;

	static byte[] HeaderAndTrailingBytes (byte[] header, int length = BytesPastOneChunk)
	{
		var data = new byte[length];
		header.CopyTo (data, 0);
		return data;
	}

	static byte[] NetpbmHeader (string magic) => magic switch {
		"P5" => "P5\n1 1\n"u8.ToArray (),
		"P6" => "P6\n1 1\n"u8.ToArray (),
		_ => "P4\n1 1\n"u8.ToArray ()
	};

	static void AssertPathSaveMatchesRender (byte[] data, string extension, string expectedHash)
	{
		var fs = new MockFileSystem ();
		var source = "/in." + extension;
		var destination = "/out." + extension;
		fs.AddFile (source, data);
		var read = StillImageFile.ReadFromFile (source, fs);
		Assert.IsTrue (read.IsSuccess, read.Error);
		var rendered = read.File!.Render ().ToArray ();

		var save = read.File.SaveToFile (destination, fs);

		Assert.IsTrue (save.IsSuccess, save.Error);
		var written = fs.ReadAllBytes (destination);
		CollectionAssert.AreEqual (rendered, written, extension);
		Assert.AreEqual (expectedHash, Convert.ToHexString (SHA256.HashData (written)), extension);
	}

	static async Task AssertWholeFileCopiedInChunks (byte[] data, string source, string destination, bool saveAsync)
	{
		var fs = new ChunkBoundedFileSystem (data.Length + ChunkBoundedFileSystem.MaxChunk);
		fs.Add (source, data);
		fs.MaxRead = data.Length;
		var read = StillImageFile.ReadFromFile (source, fs);
		fs.MaxRead = ChunkBoundedFileSystem.MaxChunk;
		Assert.IsTrue (read.IsSuccess, read.Error);
		fs.ResetSourceLengthGets ();

		var save = saveAsync
			? await read.File!.SaveToFileAsync (destination, fs)
			: read.File!.SaveToFile (destination, fs);

		Assert.IsTrue (save.IsSuccess, save.Error);
		Assert.AreEqual (1, fs.SourceLengthGets);
		CollectionAssert.AreEqual (data, fs.Bytes (destination));
	}

	static (StillImageFile File, ChunkBoundedFileSystem Fs) OpenEditedGif (int imageLength)
	{
		var data = Concat (GifScreen (1, 1, flags: 0), GifComment ("Old"), GifImage (imageLength), [0x3B]);
		var fs = new ChunkBoundedFileSystem (data.Length + ChunkBoundedFileSystem.MaxChunk);
		fs.Add ("/in.gif", data);
		fs.MaxRead = data.Length;
		var read = StillImageFile.ReadFromFile ("/in.gif", fs);
		fs.MaxRead = ChunkBoundedFileSystem.MaxChunk;
		Assert.IsTrue (read.IsSuccess, read.Error);
		read.File!.Tag!.Comment = "PathSave";
		return (read.File, fs);
	}

	static (StillImageFile File, ChunkBoundedFileSystem Fs) OpenEditedPng (int payloadLength)
	{
		var data = Concat (
			PngSignature,
			PngChunk ("IHDR", [0, 0, 0, 2, 0, 0, 0, 3, 8, 0, 0, 0, 0]),
			Text ("Title", "Old"),
			PngChunk ("IDAT", new byte[payloadLength]),
			PngChunk ("IEND", []));
		var fs = new ChunkBoundedFileSystem (data.Length + ChunkBoundedFileSystem.MaxChunk);
		fs.Add ("/in.png", data);
		fs.MaxRead = data.Length;
		var read = StillImageFile.ReadFromFile ("/in.png", fs);
		fs.MaxRead = ChunkBoundedFileSystem.MaxChunk;
		Assert.IsTrue (read.IsSuccess, read.Error);
		read.File!.Tag!.Title = "PathSave";
		return (read.File, fs);
	}

	static (StillImageFile File, ChunkBoundedFileSystem Fs) OpenEditedScan (int scanLength)
	{
		var scan = new byte[scanLength];
		Array.Fill (scan, (byte)0x11);
		var data = Concat (
			[0xFF, 0xD8],
			JpegSegment (0xFE, "Old"u8.ToArray ()),
			JpegSegment (0xC0, [0x08, 0x00, 0x01, 0x00, 0x01, 0x01, 0x01, 0x11, 0x00]),
			JpegSegment (0xDA, [0x01, 0x01, 0x00, 0x00, 0x3F, 0x00]),
			scan,
			[0xFF, 0xD9]);
		var fs = new ChunkBoundedFileSystem (data.Length + ChunkBoundedFileSystem.MaxChunk);
		fs.Add ("/in.jpg", data);
		fs.MaxRead = data.Length;
		var read = StillImageFile.ReadFromFile ("/in.jpg", fs);
		fs.MaxRead = ChunkBoundedFileSystem.MaxChunk;
		Assert.IsTrue (read.IsSuccess, read.Error);
		read.File!.Tag!.Comment = "PathSave";
		return (read.File, fs);
	}

	static long LeastAllocated (Action action) => Bounds.LeastAllocated (action);

	static byte[] JpegInput (string op) => op switch {
		"exif-comment" => Jpeg (JpegExif (ExifTiff ([(0x010F, "Canon")], [])), JpegSegment (0xFE, "Old"u8.ToArray ())),
		"xmp-comment" => Jpeg (JpegXmp (XmpPacket (Alt ("exif:UserComment", "Old")))),
		"mpf-comment" => MpfJpeg (JpegSegment (0xFE, "Old"u8.ToArray ()), [], out _),
		_ => Jpeg (JpegSegment (0xFE, "Old"u8.ToArray ()))
	};

	static byte[] TiffHeader (string format) => format == "dng" ? TiffImage (2, 3, dng: true) : TiffImage (2, 3);

	static byte[] GifInput (string op) => op switch {
		"clear" => Gif (GifComment ("Old")),
		"xmp-comment" => Gif (GifXmp (XmpPacket (Alt ("exif:UserComment", "Old")))),
		_ => Gif (GifComment ("Old"))
	};

	static void ApplyGif (StillImageFile file, string op)
	{
		if (op is "comment" or "xmp-comment")
			file.Tag!.Comment = "PathSave";
		else if (op == "comment-same")
			file.Tag!.Comment = file.Tag.Comment;
		else if (op == "comment-null")
			file.Tag!.Comment = null;
		else if (op == "clear")
			file.Tag!.Clear ();
	}

	static byte[] GifImage (int length)
	{
		var data = new byte[length];
		data[0] = 0x2C;
		data[6] = 1;
		data[8] = 1;
		var at = 11;
		var remain = length - 12;
		while (remain > 0) {
			var take = Math.Min (255, remain - 1);
			if (take <= 0)
				break;
			data[at++] = (byte)take;
			at += take;
			remain -= 1 + take;
		}

		return data;
	}

	static byte[] PngInput (string op) => op switch {
		"noop" or "clear" => Png (Text ("Title", "Old"), Text ("Comment", "Old")),
		"title" => Png (Text ("Title", "Old")),
		"xmp-title" => Png (Xmp (XmpPacket (Alt ("dc:title", "Old")))),
		"exif-artist" => Png (
			PngChunk ("eXIf", ExifTiff ([(0x010F, "Canon"), (0x013B, "Jane")], [])),
			Text ("Author", "Jane")),
		"raw-title" => Png (RawProfile ("xmp", "abcd"u8.ToArray ()), Text ("Title", "Old")),
		"idot-title" => IdotPng (),
		"idot-comment" => IdotPng (Text ("Comment", "Old")),
		_ => Png (Text ("Comment", "Old"))
	};

	static byte[] IdotPng (params byte[][] between) =>
		Concat (
			PngSignature,
			PngChunk ("IHDR", [0, 0, 0, 2, 0, 0, 0, 3, 8, 0, 0, 0, 0]),
			Text ("Title", "Old"),
			PngChunk ("iDOT", new byte[28]),
			Concat (between),
			PngChunk ("IDAT", [0x78, 0x9C, 0x03, 0x00]),
			PngChunk ("IEND", []));

	static void ApplyPng (StillImageFile file, string op)
	{
		if (op is "title" or "xmp-title" or "raw-title" or "idot-title")
			file.Tag!.Title = "PathSave";
		else if (op is "comment" or "idot-comment")
			file.Tag!.Comment = op == "idot-comment" ? "A longer comment" : "PathSave";
		else if (op == "comment-same")
			file.Tag!.Comment = file.Tag.Comment;
		else if (op == "comment-null")
			file.Tag!.Comment = null;
		else if (op == "exif-artist")
			file.Tag!.Artist = "New";
		else if (op == "clear")
			file.Tag!.Clear ();
	}

	static void Apply (StillImageFile file, string op)
	{
		if (op is "comment" or "exif-comment" or "xmp-comment" or "mpf-comment")
			file.Tag!.Comment = "PathSave";
		else if (op == "comment-same")
			file.Tag!.Comment = file.Tag.Comment;
		else if (op == "comment-null")
			file.Tag!.Comment = null;
		else if (op == "clear")
			file.Tag!.Clear ();
	}
}
