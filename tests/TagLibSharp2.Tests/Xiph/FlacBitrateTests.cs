// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Numerics;
using TagLibSharp2.Core;
using TagLibSharp2.Id3;
using TagLibSharp2.Tests.Aac;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.Tests.Kit;
using TagLibSharp2.Tests.Kit.Contracts;
using TagLibSharp2.Xiph;

namespace TagLibSharp2.Tests.Xiph;

/// <summary>
/// #321: a FLAC file's bitrate is the bytes of its frames, the file without its metadata blocks (RFC 9639 §8, §9),
/// over its playing time. It was sample rate × bits × channels, the rate of the uncompressed PCM: 1,411 kbps for every
/// 44.1 kHz 16-bit stereo file. The sizes are a real file's: the FLAC ffmpeg 9.1 writes for
/// <c>-f lavfi -i sine=duration=10 -ar 44100 -ac 2</c> is 163,265 bytes, 8,288 of them metadata blocks, and ffprobe
/// lists its packets as the other 154,977: 123,981.6 bits a second.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Flac")]
public sealed class FlacBitrateTests
{
	const int FrameBytes = 154_977;
	const ulong TenSeconds = 441_000;
	const string LongTitle = "tttttttttttttttttttttttttttttttttttttttttttttttttttttttttttttttttttttttttttttttttttttttttttttttttt";

	const string In = "/in.flac";

	// A file in two parts: the metadata blocks a read takes, and every byte after them, which a save copies unchanged.
	// Kbps is the bitrate read, SavedKbps that of the file a save writes.
	sealed record Shape (Func<(byte[] Metadata, byte[] After)> Build, long Ticks, int Kbps, int SavedKbps);

	static Shape Known (Func<(byte[], byte[])> build, long ticks, int kbps) => new (build, ticks, kbps, kbps);

	static Shape Unknown (Func<(byte[], byte[])> build, long ticks, int savedKbps) => new (build, ticks, 0, savedKbps);

	// One row for each shape: the file, its duration in ticks and its bitrates. All are 44.1 kHz, 16 bits, stereo, but
	// for the rate of 0. The bitrates are worked out by hand: bytes after the metadata × 8 × rate ÷ samples ÷ 1000.
	static readonly Dictionary<string, Shape> Shapes = new () {
		// 154,977 bytes over 10 s: 123.98.
		["bare"] = Known (() => Parts (TenSeconds, FrameBytes), 100_000_000, 123),
		// The same with 200,000 bytes of picture, which a rate over the whole file would count (284).
		["tagged"] = Known (() => Parts (TenSeconds, FrameBytes, Comment ("Title"), Picture (200_000)), 100_000_000, 123),
		// Padding of another length than the 4,096 bytes a save writes; over the whole file 163.
		["padded"] = Known (() => Parts (TenSeconds, FrameBytes, Comment ("Title"), Padding (50_000)), 100_000_000, 123),
		// Every byte after the metadata counts: 128 of an ID3v1 tag make 155,105, 124.08, and 2,000 of an APEv2 tag
		// 156,977, 125.58.
		["id3v1-trailer"] = Known (() => (Metadata (TenSeconds, Comment ("Title")), [.. TestBuilders.Flac.Frames (FrameBytes), .. new Id3v1Tag { Title = "Title" }.Render ().Span]), 100_000_000, 124),
		["ape-trailer"] = Known (() => (Metadata (TenSeconds, Comment ("Title")), [.. TestBuilders.Flac.Frames (FrameBytes), .. AacTestBuilder.ApeBytes (new string ('a', 1_922))]), 100_000_000, 125),
		// The flag on a block that more blocks follow: the metadata ends at the flag, and the 1,000 bytes of the block
		// after it count with the frames, 155,977 bytes, 124.78.
		["block-after-the-last"] = Known (() => (Metadata (TenSeconds, Comment ("Title")), [.. Flagged (Padding (996)), .. TestBuilders.Flac.Frames (FrameBytes)]), 100_000_000, 124),
		// 16 samples are 3,628.1 ticks. 99 bytes over them are 2,182.95, where over 3,628 ticks they are 2,183.02.
		["sixteen-samples"] = Known (() => Parts (16, 99), 3_628, 2_182),
		// A total of 0 is unknown (RFC 9639 §8.2), and a sample rate of 0 is not audio's: neither gives a time.
		["no-total"] = Known (() => Parts (0, FrameBytes), 0, 0),
		["no-sample-rate"] = Known (() => ([.. TestConstants.Magic.Flac, .. StreamInfo (TenSeconds, last: true, sampleRate: 0)], TestBuilders.Flac.Frames (FrameBytes)), 0, 0),
		["no-frames"] = Known (() => Parts (TenSeconds, 0, Comment ("Title")), 100_000_000, 0),
		// The table at FlacFile._audioStartKnown, the rows whose boundary is unknown until a save flags its padding last.
		// A PICTURE block that declares 200,000 bytes of which the file holds 100,000: with its header 100,004, 80.00.
		["block-past-the-end"] = Unknown (() => (Head (TenSeconds), [.. TestBuilders.Flac.CreateMetadataBlockHeader (TestConstants.Flac.BlockTypePicture, 200_000, last: true), .. new byte[100_000]]), 100_000_000, 80),
		// Frames after a STREAMINFO not flagged last, and after a later block not flagged last. Their first bytes are a
		// header of the forbidden type 127 that declares more than the file holds.
		["no-last-block"] = Unknown (() => (Head (TenSeconds), TestBuilders.Flac.Frames (FrameBytes)), 100_000_000, 123),
		["later-block-not-last"] = Unknown (() => ([.. Head (TenSeconds), .. Comment ("Title"), .. Picture (1_000)], TestBuilders.Flac.Frames (FrameBytes)), 100_000_000, 123),
		// A header of the forbidden type that declares bytes the file holds, flagged last and not, with a block after it:
		// 1,000 and 1,000 bytes before the frames, 156,977, 125.58.
		["forbidden-block-flagged"] = Unknown (() => ([.. Head (TenSeconds), .. Comment ("Title")], [.. Forbidden (996, last: true), .. Flagged (Padding (996)), .. TestBuilders.Flac.Frames (FrameBytes)]), 100_000_000, 125),
		["forbidden-block-unflagged"] = Unknown (() => ([.. Head (TenSeconds), .. Picture (1_000)], [.. Forbidden (996, last: false), .. Flagged (Padding (996)), .. TestBuilders.Flac.Frames (FrameBytes)]), 100_000_000, 125),
		// The file ends before a block flagged last, with 3 bytes that are no header (over 16 samples, 66.15) and with none.
		["ends-before-the-last-block"] = Unknown (() => (Head (16), [0x01, 0x02, 0x03]), 3_628, 66),
		["ends-after-a-block-not-last"] = Unknown (() => ([.. Head (TenSeconds), .. Comment ("Title")], []), 100_000_000, 0),
	};

	static readonly bool[] Edited = [false, true];

	public static IEnumerable<object[]> Rows () =>
		from shape in Shapes.Keys
		from edited in Edited
		select new object[] { shape, edited };

	public static IEnumerable<object[]> ShapeRows () => Shapes.Keys.Select (shape => new object[] { shape });

	// Every shape on every read entry, as it is and after an edit that writes a longer title and other padding. The edit
	// moves the bytes after the metadata and keeps them; the saved file's boundary is known whatever the source's was.
	[TestMethod]
	[DynamicData (nameof (Rows))]
	public void AudioBoundary_GivesTheSameBitrate_OnEveryReadEntry_BeforeAndAfterATagEdit (string shape, bool edited)
	{
		var row = Shapes[shape];
		var (metadata, after) = row.Build ();
		byte[] bytes = [.. metadata, .. after];
		if (edited) {
			var source = FlacFile.Read (bytes);
			Assert.IsTrue (source.IsSuccess, source.Error);
			Assert.AreEqual (metadata.Length, source.File!.MetadataSize, "where the metadata walk ends");
			source.File.Title = LongTitle;
			bytes = source.File.Render (bytes).ToArray ();
			Assert.AreNotEqual (metadata.Length, AssertSaved (bytes, after, "render"), "the edit moves the frames");
		}

		var kbps = edited ? row.SavedKbps : row.Kbps;
		var files = new MockFileSystem ();
		files.AddFile (In, bytes);
		foreach (var entry in ReadEntry.All) {
			var (file, error) = entry.Read (bytes, In, files, typeof (FlacFile));
			Check (shape, row, kbps, entry.Name, file, error, edited);
		}

		var span = FlacFile.Read (bytes);
		Check (shape, row, kbps, "span", span.File, span.Error, edited);
		Assert.IsTrue (FlacFile.TryRead (new BinaryData (bytes), out var tried));
		Check (shape, row, kbps, "try-read", tried, null, edited);
	}

	// Every shape, read on every entry and saved on every entry that writes after that read, and rendered. Each save
	// writes the same file, whose metadata ends, flagged last, exactly where the bytes after the source's metadata
	// begin. The object that saved reports the bitrate of the file it describes: the saved one after a save over its
	// source, and the source after a save elsewhere or a render.
	[TestMethod]
	[DynamicData (nameof (ShapeRows))]
	public void AudioBoundary_EverySave_FlagsItsLastBlock_KeepsTheBytesAfterIt_AndTheObjectDescribesItsFile (string shape)
	{
		var row = Shapes[shape];
		var (metadata, after) = row.Build ();
		byte[] bytes = [.. metadata, .. after];
		byte[]? reference = null;

		foreach (var read in ReadEntry.All) {
			foreach (var save in SaveEntry.All) {
				if (ContractRows.Expected (typeof (FlacFile), read, save).Outcome != SaveOutcome.Writes)
					continue;
				var what = $"{read.Name}, {save.Name}";
				var files = new MockFileSystem ();
				files.AddFile (In, bytes);
				var (opened, error) = read.Read (bytes, In, files, typeof (FlacFile));
				Check (shape, row, row.Kbps, what, opened, error, titled: false);
				var file = (FlacFile)opened!;
				file.Title = LongTitle;

				var result = save.Save (file, In, files, checkOutput: false)!.Value;

				Assert.IsTrue (result.IsSuccess, $"{what}: {result.Error}");
				var written = files.ReadAllBytes (save.Destination (In));
				if (reference is null) {
					reference = written;
					AssertSaved (written, after, what);
					Check (shape, row, row.SavedKbps, what + ", read again", FlacFile.Read (written).File, null, titled: true);
				} else
					Assert.IsTrue (written.AsSpan ().SequenceEqual (reference), what + ": the same bytes as every other save");

				var overSource = save.Target != SaveTarget.OtherPath;
				Check (shape, row, overSource ? row.SavedKbps : row.Kbps, what + ", the same object", file, null, titled: true);
				Assert.AreEqual (overSource ? written.Length - after.Length : metadata.Length, file.MetadataSize, what);
				// A second save from the same object writes the same file again.
				var again = save.Save (file, In, files, checkOutput: false)!.Value;
				Assert.IsTrue (again.IsSuccess, $"{what}, again: {again.Error}");
				Assert.IsTrue (files.ReadAllBytes (save.Destination (In)).AsSpan ().SequenceEqual (reference), what + ", again");
				Check (shape, row, overSource ? row.SavedKbps : row.Kbps, what + ", again", file, null, titled: true);
			}
		}

		Assert.IsNotNull (reference);
		var rendered = FlacFile.Read (bytes).File!;
		rendered.Title = LongTitle;
		Assert.IsTrue (rendered.Render (bytes).Span.SequenceEqual (reference), "render");
		Check (shape, row, row.Kbps, "render, the same object", rendered, null, titled: true);

		// From the bytes to a file that is not the source: the object still describes its source.
		var elsewhere = new MockFileSystem ();
		Assert.IsTrue (rendered.SaveToFile ("/out.flac", bytes, elsewhere).IsSuccess);
		Assert.IsTrue (elsewhere.ReadAllBytes ("/out.flac").AsSpan ().SequenceEqual (reference), "span elsewhere");
		Check (shape, row, row.Kbps, "span elsewhere, the same object", rendered, null, titled: true);
		Assert.IsTrue (rendered.SaveToFileAsync ("/out2.flac", bytes, elsewhere).GetAwaiter ().GetResult ().IsSuccess);
		Assert.IsTrue (elsewhere.ReadAllBytes ("/out2.flac").AsSpan ().SequenceEqual (reference), "span-async elsewhere");
		Check (shape, row, row.Kbps, "span-async elsewhere, the same object", rendered, null, titled: true);
	}

	// A save that fails leaves the boundary unknown on the object.
	[TestMethod]
	public void AudioBoundary_AFailedSave_LeavesTheBitrateUnknown ()
	{
		var (metadata, after) = Shapes["no-last-block"].Build ();
		var files = new MockFileSystem ();
		files.AddFile (In, [.. metadata, .. after]);
		var file = FlacFile.ReadFromFile (In, files).File!;

		Assert.IsFalse (file.SaveToFileAsync (files, new CancellationToken (canceled: true)).GetAwaiter ().GetResult ().IsSuccess);
		Assert.IsFalse (file.SaveToFile (In, metadata, files).IsSuccess);

		Assert.AreEqual (0, file.Properties.Bitrate);
	}

	// Frames after a STREAMINFO not flagged last, in a file long enough to hold the 16,304,408 bytes their first bytes
	// seem to declare. Taken for a block, the 695,592 bytes after it read 556 kbps and a save put its padding among the
	// frames. The saved file's 17,000,004 bytes are 13,600.00.
	[TestMethod]
	public void AudioBoundary_FramesThatReadAsAForbiddenBlock_StayWholeAfterTheMetadata ()
	{
		var bytes = ForbiddenBlock ();
		var after = bytes[42..];
		var files = new MockFileSystem ();
		files.AddFile (In, bytes);
		foreach (var entry in ReadEntry.All) {
			var (opened, error) = entry.Read (bytes, In, files, typeof (FlacFile));
			Assert.IsNotNull (opened, $"{entry.Name}: {error}");
			Assert.AreEqual (0, opened.AudioProperties!.Bitrate, entry.Name);
			Assert.AreEqual (42, ((FlacFile)opened).MetadataSize, entry.Name);
		}

		var file = (FlacFile)ReadEntry.PathRead.Read (bytes, In, files, typeof (FlacFile)).File!;
		file.Title = LongTitle;
		var result = file.SaveToFile (files);

		Assert.IsTrue (result.IsSuccess, result.Error);
		var written = files.ReadAllBytes (In);
		AssertSaved (written, after, "in place");
		Assert.AreEqual (13_600, file.Properties.Bitrate);
		Assert.AreEqual (13_600, FlacFile.Read (written).File!.Properties.Bitrate);
	}

	static void Check (string shape, Shape row, int kbps, string entry, IMediaFile? file, string? error, bool titled)
	{
		Assert.IsNotNull (file, $"{entry}: {error}");
		var properties = file.AudioProperties!;
		Assert.AreEqual (TimeSpan.FromTicks (row.Ticks), properties.Duration, entry);
		Assert.AreEqual (kbps, properties.Bitrate, entry);
		Assert.AreEqual (shape == "no-sample-rate" ? 0 : 44_100, properties.SampleRate, entry);
		Assert.AreEqual (16, properties.BitsPerSample, entry);
		Assert.AreEqual (2, properties.Channels, entry);
		Assert.AreEqual ("FLAC", properties.Codec, entry);
		if (titled)
			Assert.AreEqual (LongTitle, file.Tag?.Title, entry);
	}

	// Walks a saved file's metadata by RFC 9639 §8.1, apart from the library: blocks of the defined types up to the one
	// flagged last, and right after it the bytes that followed the source's metadata, unchanged. Returns that offset.
	static int AssertSaved (byte[] written, byte[] after, string what)
	{
		Assert.IsNotEmpty (written, what);
		var offset = TestConstants.Flac.MagicSize;
		while (true) {
			Assert.IsLessThanOrEqualTo (written.Length, offset + 4, what + ": a block flagged last");
			var type = written[offset] & 0x7F;
			Assert.IsLessThan (7, type, what + ": a defined block type");
			var last = (written[offset] & TestConstants.Flac.LastBlockFlag) != 0;
			offset += 4 + ((written[offset + 1] << 16) | (written[offset + 2] << 8) | written[offset + 3]);
			if (last)
				break;
		}

		Assert.AreEqual (written.Length - after.Length, offset, what + ": the metadata ends where the bytes after it begin");
		Assert.IsTrue (written.AsSpan (offset).SequenceEqual (after), what + ": the bytes after the metadata, unchanged");
		return offset;
	}

	// "fLaC" is a FLAC file's first four bytes (RFC 9639 §6), and an ID3v2 tag ahead of them is no part of the format.
	// FlacFile's own reads refuse such a file and MediaFile does not open it as FLAC, so no FlacFile counts the tag.
	[TestMethod]
	public void Id3v2TagBeforeTheMagic_IsNotOpenedAsFlac_OnAnyReadEntry ()
	{
		byte[] bytes = [.. new TagLibSharp2.Id3.Id3v2.Id3v2Tag { Title = "Title" }.Render ().Span, .. File (TenSeconds, FrameBytes)];
		var files = new MockFileSystem ();
		files.AddFile ("/in.flac", bytes);

		foreach (var entry in ReadEntry.All) {
			var (file, error) = entry.Read (bytes, "/in.flac", files, typeof (FlacFile));

			Assert.IsNotInstanceOfType<FlacFile> (file, entry.Name);
			if (entry == ReadEntry.FormatPath || entry == ReadEntry.FormatAsyncPath)
				Assert.AreEqual ("Invalid FLAC file: missing magic (expected 'fLaC')", error, entry.Name);
		}
	}

	// A file cut anywhere, or with any byte changed, does not throw, and every read entry says the same of it: the walk
	// that buffers the metadata of a stream, the one that leaves the pictures out and the parse of all the bytes find one
	// audio boundary. The save of what still reads does not throw either, and an object that saved over its source
	// reports what a read of the saved file does.
	static byte[] Small () => File (16, 40, Comment ("T"), Picture (20), Padding (12));

	static void ReadsAgree (byte[] bytes)
	{
		var whole = FlacFile.Read (bytes);
		var files = new MockFileSystem ();
		files.AddFile ("/in.flac", bytes);
		foreach (var entry in ReadEntry.All) {
			var (file, _) = entry.Read (bytes, "/in.flac", files, typeof (FlacFile));
			if (whole.IsSuccess || file is FlacFile)
				Assert.AreEqual (whole.File?.Properties, (file as FlacFile)?.Properties, entry.Name);
		}

		if (whole.IsSuccess) {
			whole.File!.Render (bytes);
			if (whole.File.SaveToFile (In, bytes, files).IsSuccess)
				Assert.AreEqual (FlacFile.Read (files.ReadAllBytes (In)).File?.Properties, whole.File.Properties, "the object that saved over its source");
		}
	}

	[TestMethod]
	public void EveryTruncation_DoesNotThrow_AndEveryReadEntryAgrees () =>
		Assert.AreEqual (Small ().Length + 1, Hostile.EveryTruncation (Small (), ReadsAgree));

	[TestMethod]
	public void EveryByteFlip_DoesNotThrow_AndEveryReadEntryAgrees () =>
		Assert.IsGreaterThan (Small ().Length * 3, Hostile.ByteFlips (Small (), ReadsAgree));

	static readonly MediaReadOptions Skip = new () { SkipPictures = true };

	static readonly Dictionary<string, Func<Stream, MediaFileResult>> StreamReads = new () {
		["stream"] = stream => MediaFile.Read (stream, "/in.flac"),
		["async-stream"] = stream => MediaFile.ReadAsync (stream, "/in.flac").GetAwaiter ().GetResult (),
		["skip-stream"] = stream => MediaFile.Read (stream, Skip, "/in.flac"),
		["skip-async-stream"] = stream => MediaFile.ReadAsync (stream, Skip, "/in.flac").GetAwaiter ().GetResult (),
	};

	public static IEnumerable<object[]> StreamRows () => StreamReads.Keys.Select (entry => new object[] { entry });

	// A stream read stops where the metadata walk stops. The 16 MB the forbidden type seems to declare are audio, and
	// were read into memory.
	[TestMethod]
	[DynamicData (nameof (StreamRows))]
	public void StreamRead_DoesNotReadTheAudio_AfterABlockNotFlaggedLast (string entry)
	{
		using var stream = new CountingStream (new MemoryStream (ForbiddenBlock (), writable: false));

		var read = StreamReads[entry] (stream);

		Assert.IsTrue (read.IsSuccess, read.Error);
		Assert.IsLessThan (1_000, stream.BytesRead);
	}

	// The forbidden type in STREAMINFO's place is refused on every read entry with the words the parse of the bytes uses.
	[TestMethod]
	[DataRow (false)]
	[DataRow (true)]
	public void ForbiddenTypeAsTheFirstBlock_IsRefusedAlike_OnEveryReadEntry (bool last)
	{
		byte[] bytes = [.. TestConstants.Magic.Flac, .. Forbidden (34, last), .. TestBuilders.Flac.Frames (100)];
		var files = new MockFileSystem ();
		files.AddFile (In, bytes);

		foreach (var entry in ReadEntry.All) {
			var (file, error) = entry.Read (bytes, In, files, typeof (FlacFile));
			Assert.IsNull (file, entry.Name);
			Assert.AreEqual ("Invalid FLAC file: first block must be STREAMINFO", error, entry.Name);
		}
	}

	// 3,000,000,000 bytes of frames after one picture, over 10 s: the length of the audio is not narrowed to an int.
	[TestMethod]
	[DynamicData (nameof (StreamRows))]
	public void AudioLongerThan2Gb_IsNotNarrowed (string entry)
	{
		using var stream = new ManyPictures (1, 3_000_000_000);

		var read = StreamReads[entry] (stream);

		Assert.IsTrue (read.IsSuccess, read.Error);
		Assert.AreEqual (2_400_000, ((FlacFile)read.File!).Properties.Bitrate);
	}

	// The offset past 2^31: a SkipPictures read leaves the pictures' bytes out of what it parses and adds them back to
	// the offset, which 128 pictures of the largest size (16,777,215 bytes each) put past int.MaxValue. Narrowed to an
	// int it wrapped, and 10 s of 154,977 bytes of frames read 3,436,097 kbps.
	[TestMethod]
	[DataRow ("skip-stream")]
	[DataRow ("skip-async-stream")]
	public void AudioBoundary_Past2GbOfPictures_IsNotNarrowed (string entry)
	{
		using var stream = new ManyPictures (128, FrameBytes);

		var read = StreamReads[entry] (stream);

		Assert.IsTrue (read.IsSuccess, read.Error);
		var file = (FlacFile)read.File!;
		Assert.AreEqual (TimeSpan.FromSeconds (10), file.Properties.Duration);
		Assert.AreEqual (123, file.Properties.Bitrate);
		Assert.AreEqual (int.MaxValue, file.MetadataSize);
	}

	// The rate against BigInteger, which neither rounds nor overflows, over random field values: FLAC's own widths (a
	// length up to 2^63, a 36-bit total, a 20-bit rate) and all the overload takes.
	[TestMethod]
	public void FromFlac_Bitrate_IsTheExactQuotientRoundedDown ()
	{
		var random = new Random (321);
		long Bits (int most) => random.NextInt64 () >> (63 - random.Next (1, most + 1));
		var past = 0;
		for (var i = 0; i < 200_000; i++) {
			var flac = i % 2 == 0;
			var bytes = Bits (63);
			var samples = flac ? (ulong)Bits (36) : ((ulong)Bits (63) << 1) | (uint)(i >> 1 & 1);
			var rate = (int)Bits (flac ? 20 : 31);
			var exact = samples == 0 ? 0 : (BigInteger)bytes * 8 * rate / samples / 1000;
			if (exact > int.MaxValue)
				past++;

			Assert.AreEqual (exact > int.MaxValue ? 0 : (int)exact, AudioProperties.FromFlac (samples, rate, 16, 2, bytes).Bitrate, $"{bytes} bytes, {samples} samples, {rate} Hz");
		}

		Assert.IsGreaterThan (1_000, past);
		Assert.IsLessThan (150_000, past);
	}

	// The largest arguments do not overflow: (2^63 - 1) × 8 × (2^31 - 1) ÷ (2^64 - 1) ÷ 1000 is 8,589,934.58. In the
	// second row the quotient is 800,000,000 less 1 part in 2.5 × 10^19, nearer to it than 28 digits tell, and is still
	// rounded down.
	[TestMethod]
	[DataRow (long.MaxValue, ulong.MaxValue, int.MaxValue, 8_589_934)]
	[DataRow (9_173_527_310_450_774_017, 196_999_998_845_009_294UL, int.MaxValue, 799_999_999)]
	public void FromFlac_LargestArguments_KeepTheExactRate (long audioBytes, ulong totalSamples, int sampleRate, int kbps) =>
		Assert.AreEqual (kbps, AudioProperties.FromFlac (totalSamples, sampleRate, 16, 2, audioBytes).Bitrate);

	// "fLaC", STREAMINFO for 10 s, `pictures` PICTURE blocks of the largest size (a picture of no type, MIME type or
	// description whose data fills the block; the last flagged last), then `frames` bytes. Nothing is held: each
	// read works its bytes out.
	sealed class ManyPictures (int pictures, long frames) : Stream
	{
		const int Block = 4 + 0xFFFFFF;
		readonly byte[] _head = Head (TenSeconds);

		public override bool CanRead => true;
		public override bool CanSeek => true;
		public override bool CanWrite => false;
		public override long Length => _head.Length + ((long)pictures * Block) + frames;
		public override long Position { get; set; }

		public override int Read (byte[] buffer, int offset, int count)
		{
			var take = (int)Math.Max (0, Math.Min (count, Length - Position));
			for (var i = 0; i < take; i++)
				buffer[offset + i] = At (Position + i);
			Position += take;
			return take;
		}

		byte At (long position)
		{
			if (position < _head.Length)
				return _head[position];
			var inBlocks = position - _head.Length;
			if (inBlocks >= (long)pictures * Block)
				return inBlocks == (long)pictures * Block ? (byte)0xFF : inBlocks == ((long)pictures * Block) + 1 ? (byte)0xF8 : (byte)0;
			var (block, within) = (inBlocks / Block, (int)(inBlocks % Block));
			// The block header: type 6 (flagged last on the last one) and the length 0xFFFFFF; then 28 bytes of zero
			// fields and the length of the picture data, the block's other 0xFFFFFF - 32 bytes.
			return within switch {
				0 => (byte)(block == pictures - 1 ? 0x86 : 0x06),
				1 or 2 or 3 => 0xFF,
				4 + 28 => 0x00,
				4 + 29 or 4 + 30 => 0xFF,
				4 + 31 => 0xFF - 32,
				_ => 0,
			};
		}

		public override long Seek (long offset, SeekOrigin origin) =>
			Position = origin switch { SeekOrigin.Begin => offset, SeekOrigin.Current => Position + offset, _ => Length + offset };

		public override void Flush () { }
		public override void SetLength (long value) => throw new NotSupportedException ();
		public override void Write (byte[] buffer, int offset, int count) => throw new NotSupportedException ();
	}

	// "fLaC" and a STREAMINFO that is not flagged last.
	static byte[] Head (ulong totalSamples) => [.. TestConstants.Magic.Flac, .. StreamInfo (totalSamples, last: false)];

	// Frames after a STREAMINFO not flagged last, 17,000,004 bytes of them.
	static byte[] ForbiddenBlock () => [.. Head (TenSeconds), 0xFF, 0xF8, 0xC9, 0x18, .. new byte[17_000_000]];

	static byte[] StreamInfo (ulong totalSamples, bool last, int sampleRate = 44_100) =>
		TestBuilders.Flac.CreateMetadataBlock (TestConstants.Flac.BlockTypeStreamInfo, TestBuilders.Flac.CreateStreamInfoBody (sampleRate, 2, 16, totalSamples), last);

	static byte[] File (ulong totalSamples, int frameBytes, params byte[][] blocks) =>
		[.. Metadata (totalSamples, blocks), .. TestBuilders.Flac.Frames (frameBytes)];

	static (byte[], byte[]) Parts (ulong totalSamples, int frameBytes, params byte[][] blocks) =>
		(Metadata (totalSamples, blocks), TestBuilders.Flac.Frames (frameBytes));

	// "fLaC", STREAMINFO and the blocks, the last of them flagged last.
	static byte[] Metadata (ulong totalSamples, params byte[][] blocks)
	{
		if (blocks.Length > 0)
			Flagged (blocks[^1]);
		return [.. TestConstants.Magic.Flac, .. StreamInfo (totalSamples, last: blocks.Length == 0), .. blocks.SelectMany (block => block)];
	}

	static byte[] Flagged (byte[] block)
	{
		block[0] |= TestConstants.Flac.LastBlockFlag;
		return block;
	}

	static byte[] Forbidden (int bytes, bool last) => TestBuilders.Flac.CreateMetadataBlock (127, new byte[bytes], last);

	static byte[] Comment (string title) =>
		TestBuilders.Flac.CreateMetadataBlock (TestConstants.Flac.BlockTypeVorbisComment, new VorbisComment (TestConstants.Vendors.TagLibSharp2) { Title = title }.Render ().ToArray ());

	static byte[] Picture (int bytes) =>
		TestBuilders.Flac.CreateMetadataBlock (TestConstants.Flac.BlockTypePicture,
			new FlacPicture ("image/jpeg", PictureType.FrontCover, "", new BinaryData (new byte[bytes]), 100, 100, 24, 0).RenderContent ().ToArray ());

	static byte[] Padding (int bytes) =>
		TestBuilders.Flac.CreateMetadataBlock (TestConstants.Flac.BlockTypePadding, new byte[bytes]);
}
