// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.Xiph;

namespace TagLibSharp2.Tests.Xiph;

/// <summary>
/// #204: a FLAC save writes the first STREAMINFO, SEEKTABLE, APPLICATION and the reserved block types as they are, the
/// comment, pictures and cue sheet from what it parsed of them, and fresh padding, then copies every byte after the
/// last block it read. A block whose bytes that does not write back was lost: a VORBIS_COMMENT length grown from 35 to
/// 255 took in the first 220 bytes of the audio, past its last comment, and the save dropped them. Such a save fails
/// and writes nothing, on every save. Padding is refused only when it holds a byte that is not zero and does not end
/// where a block header, a frame or the end of the file begins: its length grew into what follows it. Nothing else is
/// refused: stray bytes in padding (a save writes fresh padding in its place), a block that runs past the end of the
/// file, a file whose blocks are not flagged last, bytes after the metadata that do not start with a frame, and a
/// preserved block grown into the audio keep every byte, as main kept them (review 6's 446 files), and a block that
/// runs past the end of the file keeps its header, which the save dropped.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class FlacBlockLengthSaveTests
{
	const int Audio = 1024;

	static readonly string[] Saves = ["sync-path", "async-path", "span-sync", "span-async", "sync-in-place", "async-in-place"];

	// Each shape: a comment, and a block after it, the last one flagged, with one declared length changed, so the save
	// would drop bytes the block holds.
	static readonly Dictionary<string, Func<byte[]>> Lost = new () {
		// The comment's length grown into the audio: 1 byte, and 220 (35 to 255, review 6's byte 45).
		["comment-into-audio-1"] = () => Build (Comment (), extra: 1),
		["comment-into-audio-220"] = () => Build (Comment (), extra: 220),
		// Cut short: the comment no longer parses.
		["comment-short"] = () => Build (Comment (), extra: -4),
		// Grown into the next block: the comment holds the picture's header past its last comment.
		["comment-into-next-block"] = () => Build (Comment (), extra: 4, next: Picture ()),
		// A picture grown into the audio.
		["picture-into-audio"] = () => Build (Comment (), extra: 0, next: Picture (), nextExtra: 8),
		// Padding grown into the audio: it took in the first frame's first 8 bytes, and a frame does not follow it.
		["padding-into-audio"] = () => Build (Comment (), extra: 0, next: Padding (), nextExtra: 8),
		// Padding grown into the next block: it took in that block's header, and what follows it is no block header.
		["padding-into-next-block"] = () => Build (Padding (), extra: 4, next: Application ()),
		// Padding with stray bytes, not flagged last, then 3 bytes: no block header, and every read finds the same 3 bytes
		// (a stream read does not buffer a header it cannot read whole).
		["padding-not-zeros-then-cut-header"] = () => Build (Comment (), extra: 0, next: StrayPadding (), lastFlag: false, audio: 3),
		// Padding with stray bytes, then the header of a block of type 127, which RFC 9639 §8.1 forbids.
		["padding-not-zeros-then-type-127"] = () => Build (StrayPadding (), extra: 0, next: (127, [1, 2, 3, 4])),
		// A second comment, and a second STREAMINFO: the save writes one of each.
		["second-comment"] = () => Build (Comment (), extra: 0, next: Comment ()),
		["second-streaminfo"] = () => Build (Comment (), extra: 0, next: (0, TestBuilders.Flac.CreateMinimal ().AsSpan (8, 34).ToArray ())),
		// A cue sheet that does not parse: the save writes no cue sheet.
		["cuesheet-unparsable"] = () => Build (Comment (), extra: 0, next: (5, [.. "not a cue sheet"u8])),
	};

	public static IEnumerable<object[]> LostRows () =>
		from shape in Lost.Keys
		from save in Saves
		select new object[] { shape, save };

	[TestMethod]
	[DynamicData (nameof (LostRows))]
	public async Task BlockWhoseBytesTheSaveWouldNotWriteBack_SaveFailsAndWritesNothing (string shape, string save)
	{
		var bytes = Lost[shape] ();
		var files = new MockFileSystem ();
		var file = Open (bytes, save, files);

		var result = await Save (file, bytes, save, files);

		Assert.IsFalse (result.IsSuccess, shape + " " + save);
		Assert.AreEqual ("Cannot save a FLAC file with a metadata block whose bytes the save would not write back.", result.Error);
		CollectionAssert.AreEqual (bytes, files.ReadAllBytes ("/in.flac"), "the source");
		Assert.IsFalse (files.FileExists ("/out.flac"));
	}

	// A read of the bytes, a stream read and a SkipPictures stream read refuse alike, with the pictures cleared: the
	// SkipPictures walk reads a picture's fields before its data to tell a picture block that holds more than the
	// picture, and clearing the pictures does not make the bytes such a block took in the picture's.
	static readonly string[] Reads = ["data", "stream", "skip-stream"];

	public static IEnumerable<object[]> LostReads () =>
		from shape in Lost.Keys
		from read in Reads
		select new object[] { shape, read };

	[TestMethod]
	[DynamicData (nameof (LostReads))]
	public void BlockWhoseBytesTheSaveWouldNotWriteBack_RendersNothing (string shape, string read)
	{
		var bytes = Lost[shape] ();
		var file = ReadBy (read, bytes);
		file.RemoveAllPictures ();

		Assert.IsTrue (file.Render (bytes).IsEmpty);
	}

	static FlacFile ReadBy (string read, byte[] bytes) => read switch {
		"data" => FlacFile.Read (bytes).File!,
		"stream" => (FlacFile)MediaFile.Read (new MemoryStream (bytes, writable: false), "/in.flac").File!,
		_ => (FlacFile)MediaFile.Read (new MemoryStream (bytes, writable: false), new MediaReadOptions { SkipPictures = true }, "/in.flac").File!,
	};

	// Every length right, with and without audio, with a picture, padding, a seek table and a block of a reserved type
	// (RFC 9639 §8.1: 7 to 126, written back as they are, like SEEKTABLE and APPLICATION; a save dropped them), and the
	// damaged shapes that lose nothing: a seek table or an APPLICATION block grown into the audio (written back with the
	// bytes it took in), a block that runs past the end of the file (review 6's faulty/11 shape), no block flagged last
	// (the walk reads the frame header as a block that runs past the end), and audio that does not start with a frame.
	// Padding is padding whatever bytes it holds when a block header, a frame or the end of the file follows it, so
	// padding with bytes that are not zeros saves with fresh padding in its place: before a block, before a frame of
	// either blocking strategy, and at the end of a file with no audio.
	static readonly Dictionary<string, Func<byte[]>> Kept = new () {
		["comment"] = () => Build (Comment (), extra: 0),
		["comment-no-audio"] = () => Build (Comment (), extra: 0, audio: 0),
		// A variable-blocksize stream: its frames' sync code ends in 1 (0xFF, 0xF9).
		["comment-variable-blocksize"] = () => Build (Comment (), extra: 0, variable: true),
		["comment-picture"] = () => Build (Comment (), extra: 0, next: Picture ()),
		["padding"] = () => Build (Comment (), extra: 0, next: Padding ()),
		// Zeros hold nothing, so what follows padding of zeros is not checked: here, audio that does not start with a frame.
		["padding-then-audio-not-a-frame"] = () => Build (Comment (), extra: 0, next: Padding (), noFrame: true),
		["padding-not-zeros"] = () => Build (Comment (), extra: 0, next: StrayPadding ()),
		["padding-not-zeros-then-block"] = () => Build (StrayPadding (), extra: 0, next: Comment ()),
		["padding-not-zeros-variable-blocksize"] = () => Build (Comment (), extra: 0, next: StrayPadding (), variable: true),
		["padding-not-zeros-no-audio"] = () => Build (Comment (), extra: 0, next: StrayPadding (), audio: 0),
		// After a picture, which a SkipPictures read leaves out of what it buffers: the frame after the padding is still
		// found where it is in the file.
		["picture-then-padding-not-zeros"] = () => Build (Picture (), extra: 0, next: StrayPadding ()),
		["seektable"] = () => Build (Comment (), extra: 0, next: SeekTable ()),
		["reserved-7"] = () => Build (Comment (), extra: 0, next: Reserved (7)),
		["reserved-126"] = () => Build (Comment (), extra: 0, next: Reserved (126)),
		["seektable-into-audio"] = () => Build (Comment (), extra: 0, next: SeekTable (), nextExtra: 8),
		["application-into-audio"] = () => Build (Comment (), extra: 0, next: Application (), nextExtra: 8),
		["block-past-the-end"] = () => Build (Comment (), extra: 0, next: Application (), nextExtra: 1_000_000),
		["no-last-flag"] = () => Build (Comment (), extra: 0, lastFlag: false),
		["audio-not-a-frame"] = () => Build (Comment (), extra: 0, noFrame: true),
	};

	public static IEnumerable<object[]> KeptRows () =>
		from shape in Kept.Keys
		from save in Saves
		select new object[] { shape, save };

	[TestMethod]
	[DynamicData (nameof (KeptRows))]
	public async Task BlocksTheSaveWritesBack_SaveKeepsEveryByte (string shape, string save)
	{
		var bytes = Kept[shape] ();
		var files = new MockFileSystem ();
		var file = Open (bytes, save, files);
		file.Tag!.Title = "New";

		var result = await Save (file, bytes, save, files);

		Assert.IsTrue (result.IsSuccess, result.Error);
		var written = files.ReadAllBytes (save.EndsWith ("path", StringComparison.Ordinal) ? "/out.flac" : "/in.flac");
		var after = bytes.AsSpan (WalkEnd (bytes));
		Assert.IsTrue (written.AsSpan ().EndsWith (after), $"the {after.Length} bytes after the blocks read, whole, after the metadata");
		var back = FlacFile.Read (written);
		Assert.IsTrue (back.IsSuccess, back.Error);
		Assert.AreEqual ("New", back.File!.VorbisComment?.Title);
		// Every block but STREAMINFO, the comment the save rewrote and the padding it writes fresh is written as it was.
		var kept = Blocks (written);
		foreach (var (type, body) in Blocks (bytes).Where (block => block.Type is not (0 or 1 or 4)))
			Assert.IsTrue (kept.Any (block => block.Type == type && block.Body.SequenceEqual (body)), $"block type {type}, as it was");
	}

	public static IEnumerable<object[]> KeptReads () =>
		from shape in Kept.Keys
		from read in Reads
		select new object[] { shape, read };

	// Every read takes these as a save would write them back, a SkipPictures stream read too, so each renders.
	[TestMethod]
	[DynamicData (nameof (KeptReads))]
	public void BlocksTheSaveWritesBack_Render (string shape, string read)
	{
		var bytes = Kept[shape] ();
		var file = ReadBy (read, bytes);
		file.RemoveAllPictures ();

		var rendered = file.Render (bytes).ToArray ();

		Assert.AreNotEqual (0, rendered.Length, shape + " " + read);
		// What the render holds, checked against the source's bytes with this class's own walk: every byte after the
		// blocks the walk reads whole, and no other, after the block the render flags last, and every block but STREAMINFO, the comment and the padding, which a
		// save writes anew, and the pictures, which the test removed, as it was.
		var after = bytes.AsSpan (WalkEnd (bytes));
		Assert.IsTrue (rendered.AsSpan (XiphSpec.FlacBlocks (rendered).AudioOffset).SequenceEqual (after), $"{shape} {read}: the {after.Length} bytes after the blocks read, whole, and nothing else after the block the render flags last");
		var kept = Blocks (rendered);
		foreach (var (type, body) in Blocks (bytes).Where (block => block.Type is not (0 or 1 or 4 or 6)))
			Assert.IsTrue (kept.Any (block => block.Type == type && block.Body.SequenceEqual (body)), $"{shape} {read}: block type {type}, as it was");
	}

	// Where a walk of the blocks by their declared lengths stops: after the one flagged last, or at the header of one
	// that runs past the end of the file.
	static int WalkEnd (byte[] bytes)
	{
		var offset = 4;
		while (offset + 4 <= bytes.Length) {
			var length = (bytes[offset + 1] << 16) | (bytes[offset + 2] << 8) | bytes[offset + 3];
			if (offset + 4 + length > bytes.Length)
				return offset;
			offset += 4 + length;
			if ((bytes[offset - 4 - length] & 0x80) != 0)
				return offset;
		}

		return offset;
	}

	// The metadata blocks of a FLAC file that the walk reads whole.
	static List<(int Type, byte[] Body)> Blocks (byte[] bytes)
	{
		var blocks = new List<(int, byte[])> ();
		var offset = 4;
		var end = WalkEnd (bytes);
		while (offset < end) {
			var length = (bytes[offset + 1] << 16) | (bytes[offset + 2] << 8) | bytes[offset + 3];
			blocks.Add ((bytes[offset] & 0x7F, bytes.AsSpan (offset + 4, length).ToArray ()));
			offset += 4 + length;
		}

		return blocks;
	}

	static IMediaFile Open (byte[] bytes, string save, MockFileSystem files) =>
		SpanSaveKit.Open (".flac", save.StartsWith ("span", StringComparison.Ordinal) ? "data" : "path", bytes, files);

	static Task<FileWriteResult> Save (IMediaFile file, byte[] bytes, string save, MockFileSystem files) => save switch {
		"sync-path" => SpanSaveKit.SavePath (file, "/out.flac", sync: true, files),
		"async-path" => SpanSaveKit.SavePath (file, "/out.flac", sync: false, files),
		"span-sync" => SpanSaveKit.SaveSpan (file, "/in.flac", bytes, sync: true, files),
		"span-async" => SpanSaveKit.SaveSpan (file, "/in.flac", bytes, sync: false, files),
		"sync-in-place" => SpanSaveKit.SavePath (file, null, sync: true, files),
		_ => SpanSaveKit.SavePath (file, null, sync: false, files),
	};

	// fLaC, STREAMINFO, the block (and the next one), then the audio: frames, which begin with the sync code. Each
	// block's declared length is its body's plus extra (nextExtra for the next one); the last block is flagged unless
	// lastFlag is false; the frames are a variable-blocksize stream's when variable is true, and do not start with the
	// sync code when noFrame is true.
	static byte[] Build ((byte Type, byte[] Body) block, int extra, (byte Type, byte[] Body)? next = null, int nextExtra = 0,
		bool lastFlag = true, int audio = Audio, bool variable = false, bool noFrame = false)
	{
		var head = TestBuilders.Flac.CreateMinimal ();
		head[4] &= 0x7F;
		byte[] blocks = next is { } following
			? [.. TestBuilders.Flac.CreateMetadataBlockHeader (block.Type, block.Body.Length + extra, last: false), .. block.Body, .. TestBuilders.Flac.CreateMetadataBlockHeader (following.Type, following.Body.Length + nextExtra, lastFlag), .. following.Body]
			: [.. TestBuilders.Flac.CreateMetadataBlockHeader (block.Type, block.Body.Length + extra, lastFlag), .. block.Body];
		var frames = TestBuilders.Flac.Frames (audio);
		if (variable)
			frames[1] = 0xF9;
		if (noFrame)
			frames[0] = 0x00;
		return [.. head, .. blocks, .. frames];
	}

	static (byte, byte[]) Comment () => (4, new VorbisComment ("TagLibSharp2") { Title = "Title" }.Render ().ToArray ());

	static (byte, byte[]) Padding () => (1, new byte[16]);

	static (byte, byte[]) StrayPadding () => (1, [.. Enumerable.Range (1, 16).Select (b => (byte)b)]);

	// One seek point: sample 0 at offset 0, 4,096 samples.
	static (byte, byte[]) SeekTable () => (3, TestBuilders.Flac.CreateSeekPoint (0, 0, 4096));

	static (byte, byte[]) Application () => (2, TestBuilders.Flac.CreateApplicationBody ("TEST", 1, 2, 3, 4));

	static (byte, byte[]) Picture () =>
		(6, new FlacPicture ("image/png", PictureType.FrontCover, "", new BinaryData ([1, 2, 3]), 1, 1, 24, 0).RenderContent ().ToArray ());

	static (byte, byte[]) Reserved (byte type) => (type, [.. "reserved"u8]);
}
