// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Core;
using TagLibSharp2.Tests.Core;

namespace TagLibSharp2.Tests.WavPack;

/// <summary>
/// #201: a WavPack file whose first block declares a size too small to hold the 32-byte block header (0, 1, 23: the
/// size counts the block after its first 8 bytes). A stream or path read took the 8 bytes it named and the APE tag after
/// them for the block header, and read 2 days 20 hours at 6,000 Hz; a read of the bytes read the header as a block.
/// Such a size is no block: every entry point reads the file's properties as unknown and its tag as it is, and a save
/// keeps the audio whole or fails and writes nothing.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class WavPackBlockSizeTests
{
	const int Audio = 1024;

	static readonly uint[] Sizes = [0, 1, 23];

	static readonly string[] Reads = ["stream", "path", "data", "async-path", "format-path"];

	static readonly string[] Saves = ["sync-path", "async-path", "span-sync", "span-async", "sync-in-place", "async-in-place"];

	public static IEnumerable<object[]> ReadRows () =>
		from size in Sizes
		from read in Reads
		select new object[] { size, read };

	[TestMethod]
	[DynamicData (nameof (ReadRows))]
	public void BlockSizeTooSmallForTheHeader_ReadsNoProperties (uint size, string read)
	{
		var file = SpanSaveKit.Open (".wv", read, Build (size), new MockFileSystem ());

		Assert.AreEqual (TimeSpan.Zero, file.AudioProperties?.Duration ?? TimeSpan.Zero, read);
		Assert.AreEqual (0, file.AudioProperties?.SampleRate ?? 0, read);
		Assert.AreEqual ("Title", file.Tag?.Title, read);
	}

	// Without a tag after the block, a stream read held only the 8 bytes the size named and failed, where a read of the
	// bytes read the header as a block. Both now read the file with no properties.
	[TestMethod]
	[DynamicData (nameof (ReadRows))]
	public void BlockSizeTooSmallForTheHeader_NoTag_ReadsNoProperties (uint size, string read)
	{
		var file = SpanSaveKit.Open (".wv", read, Build (size, tag: false), new MockFileSystem ());

		Assert.AreEqual (TimeSpan.Zero, file.AudioProperties?.Duration ?? TimeSpan.Zero, read);
		Assert.AreEqual (0, file.AudioProperties?.SampleRate ?? 0, read);
	}

	// The same file with a block size that holds its header, just (24) or with the audio, reads its properties, on every
	// entry point.
	public static IEnumerable<object[]> ValidRows () =>
		from size in new uint[] { 24, 24 + Audio }
		from read in Reads
		select new object[] { size, read };

	[TestMethod]
	[DynamicData (nameof (ValidRows))]
	public void BlockSizeThatHoldsTheHeader_ReadsTheProperties (uint size, string read)
	{
		var file = SpanSaveKit.Open (".wv", read, Build (size), new MockFileSystem ());

		Assert.AreEqual (44_100, file.AudioProperties!.SampleRate, read);
		Assert.AreNotEqual (TimeSpan.Zero, file.AudioProperties.Duration, read);
	}

	public static IEnumerable<object[]> SaveRows () =>
		from size in Sizes
		from save in Saves
		select new object[] { size, save };

	[TestMethod]
	[DynamicData (nameof (SaveRows))]
	public async Task BlockSizeTooSmallForTheHeader_SaveKeepsTheAudio (uint size, string save)
	{
		var bytes = Build (size);
		var files = new MockFileSystem ();
		var read = save.StartsWith ("span", StringComparison.Ordinal) ? "data" : "path";
		var file = SpanSaveKit.Open (".wv", read, bytes, files);
		file.Tag!.Title = "New";

		var result = save switch {
			"sync-path" => await SpanSaveKit.SavePath (file, "/out.wv", sync: true, files),
			"async-path" => await SpanSaveKit.SavePath (file, "/out.wv", sync: false, files),
			"span-sync" => await SpanSaveKit.SaveSpan (file, "/in.wv", bytes, sync: true, files),
			"span-async" => await SpanSaveKit.SaveSpan (file, "/in.wv", bytes, sync: false, files),
			"sync-in-place" => await SpanSaveKit.SavePath (file, null, sync: true, files),
			_ => await SpanSaveKit.SavePath (file, null, sync: false, files),
		};

		Assert.IsTrue (result.IsSuccess, result.Error);
		var written = files.ReadAllBytes (save.EndsWith ("path", StringComparison.Ordinal) ? "/out.wv" : "/in.wv");
		Assert.IsGreaterThanOrEqualTo (0, written.AsSpan ().IndexOf (bytes.AsSpan (0, 32 + Audio)), "the block and the audio, whole");
		var back = MediaFile.ReadFromData (written, "/back.wv");
		Assert.IsTrue (back.IsSuccess, back.Error);
		Assert.AreEqual ("New", ((IMediaFile)back.File!).Tag?.Title);
	}

	// A version 4 block header (44.1 kHz, 16 bits, stereo, 44,100 samples) declaring blockSize, then the audio, then the
	// builder's APE tag with the title "Title" when asked.
	static byte[] Build (uint blockSize, bool tag = true)
	{
		var built = TestBuilders.WavPack.CreateWithMetadata (title: "Title");
		var header = built.AsSpan (0, 32).ToArray ();
		BinaryPrimitives.WriteUInt32LittleEndian (header.AsSpan (4), blockSize);
		return [.. header, .. SpanSaveKit.Sound (Audio), .. (tag ? built.AsSpan (32) : [])];
	}
}
