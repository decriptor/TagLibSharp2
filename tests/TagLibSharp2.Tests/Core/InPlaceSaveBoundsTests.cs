// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Image;
using TagLibSharp2.Tests.Aac;
using TagLibSharp2.Tests.Image;
using TagLibSharp2.Tests.Kit;
using TagLibSharp2.Tests.Mpeg;
using static TagLibSharp2.Tests.Core.SpanSaveKit;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// A save over its source reads the source back to see whether it wrote over it (#179): the bytes it wrote at their
/// offsets, in chunks, never the payload. Measured on real files at payloads of 1 MiB and 4 MiB, an in-place save of
/// an audio file stays under a fixed ceiling. A PNG, JPEG or GIF object holds its whole file, and after a save over
/// its source it holds the file it wrote: that costs one copy of the file.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[DoNotParallelize]
public sealed class InPlaceSaveBoundsTests
{
	const int N = 1024 * 1024;
	const long Ceiling = 256 * 1024;

	static readonly Dictionary<string, Func<int, byte[]>> Audio = new () {
		[".mp3"] = n => [.. new Id3v2Tag { Title = "Title" }.Render ().Span, .. AacTestBuilder.Mp3Frames (n / 417), .. TestBuilders.Id3v1.CreateTag (title: "Title")],
		[".flac"] = n => [.. TestBuilders.Flac.CreateWithVorbisComment (title: "Title"), .. Sound (n)],
		[".aac"] = n => [.. AacTestBuilder.Id3v2Bytes ("Title"), .. AacTestBuilder.Adts (n / 1024, length: 1024), .. TestBuilders.Id3v1.CreateTag ("Back")],
		[".mpg"] = n => [
			.. new Id3v2Tag { Title = "Title" }.Render ().Span,
			.. MpegPsTestBuilder.ProgramStream (new MpegPsTestBuilder.Options {
				VideoFrames = 1, AudioFrames = 0, AudioKind = MpegPsTestBuilder.Audio.None, PaddingBytes = n, PaddingPack = 0 })],
		[".untagged.dsf"] = UntaggedDsf,
	};

	[TestMethod]
	[DataRow (".mp3")]
	[DataRow (".flac")]
	[DataRow (".aac")]
	[DataRow (".mpg")]
	[DataRow (".untagged.dsf")]
	public void InPlaceSave_StaysUnderACeilingAsThePayloadGrows (string fixture)
	{
		var one = InPlaceSave (Audio[fixture] (N), Extension (fixture));
		var four = InPlaceSave (Audio[fixture] (4 * N), Extension (fixture));

		Assert.IsLessThanOrEqualTo (Ceiling, one.Allocated, $"{fixture} at 1 MiB");
		Assert.IsLessThanOrEqualTo (Ceiling, four.Allocated, $"{fixture} at 4 MiB");
		Assert.IsLessThanOrEqualTo (Ceiling, one.Rented, $"{fixture} at 1 MiB, rented");
		Assert.IsLessThanOrEqualTo (Ceiling, four.Rented, $"{fixture} at 4 MiB, rented");
	}

	[TestMethod]
	public void ImageInPlaceSave_CopiesTheFileOnce ()
	{
		static byte[] Png (int n) => Nesting.Concat (
			ImageTestBuilder.PngSignature,
			ImageTestBuilder.PngChunk ("IHDR", [0, 0, 0, 2, 0, 0, 0, 3, 8, 0, 0, 0, 0]),
			ImageTestBuilder.Text ("Comment", "Old"),
			ImageTestBuilder.PngChunk ("IDAT", new byte[n]),
			ImageTestBuilder.PngChunk ("IEND", []));

		var one = InPlaceSave (Png (N), ".png");
		var four = InPlaceSave (Png (4 * N), ".png");

		// The file is copied once more for each 3 MiB it grows, and not twice.
		Assert.IsGreaterThanOrEqualTo (3L * N, four.Allocated - one.Allocated);
		Assert.IsLessThan (6L * N, four.Allocated - one.Allocated);
		// The copy is the save's own array. What it rents is scratch that does not grow with the file.
		Assert.IsLessThanOrEqualTo (Ceiling, one.Rented);
		Assert.IsLessThanOrEqualTo (Ceiling, four.Rented);
	}

	// TestBuilders.Dsf.CreateMinimal with n bytes of sound: the DSD chunk's file size (offset 12) and the data
	// chunk's size (offset 84) grow with it.
	static byte[] UntaggedDsf (int n)
	{
		var head = TestBuilders.Dsf.CreateMinimal ()[..92];
		BinaryPrimitives.WriteUInt64LittleEndian (head.AsSpan (12), (ulong)(92 + n));
		BinaryPrimitives.WriteUInt64LittleEndian (head.AsSpan (84), (ulong)(12 + n));
		return [.. head, .. Sound (n)];
	}

	// The least a save over the source allocates once the object describes that file, edited each time, and what one
	// more such save rents from the shared pools. The rented buffers are not in the first count: the pool allocates
	// them when it holds none, whatever the payload. They are in the second, 68 KB to 140 KB at either size, so a save
	// that rents a buffer the size of its payload is over the ceiling there.
	static (long Allocated, long Rented) InPlaceSave (byte[] bytes, string extension)
	{
		var dir = Path.Combine (Path.GetTempPath (), "tls-inplace-" + Guid.NewGuid ().ToString ("N"));
		Directory.CreateDirectory (dir);
		try {
			var path = Path.Combine (dir, "in" + extension);
			File.WriteAllBytes (path, bytes);
			var read = MediaFile.Read (path);
			Assert.IsTrue (read.IsSuccess, read.Error);
			var file = (IMediaFile)read.File!;
			// Every save is checked: one that fails allocates less than one that works, and would be the least.
			var edits = 0;
			void Save ()
			{
				Edit (file, "Saved " + edits++);
				var saved = SavePath (file, null, sync: true, DefaultFileSystem.Instance).GetAwaiter ().GetResult ();
				Assert.IsTrue (saved.IsSuccess, saved.Error);
			}

			return (Bounds.LeastAllocatedOutsidePools (Save), Bounds.RentedBytes (Save));
		} finally {
			Directory.Delete (dir, recursive: true);
		}
	}

	static void Edit (IMediaFile file, string text)
	{
		if (file is StillImageFile image)
			image.Tag!.Comment = text;
		else
			Retitle (file, text);
	}
}
