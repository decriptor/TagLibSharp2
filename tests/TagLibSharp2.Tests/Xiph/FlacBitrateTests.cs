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

	// One row for each shape: the file, its duration in ticks and its bitrate. All are 44.1 kHz, 16 bits, stereo, but
	// for the rate of 0. The bitrates are worked out by hand: bytes after the metadata × 8 × rate ÷ samples ÷ 1000.
	static readonly Dictionary<string, (Func<byte[]> Build, long Ticks, int Kbps)> Shapes = new () {
		// 154,977 bytes over 10 s: 123.98.
		["bare"] = (() => File (TenSeconds, FrameBytes), 100_000_000, 123),
		// The same with 200,000 bytes of picture, which a rate over the whole file would count (284).
		["tagged"] = (() => File (TenSeconds, FrameBytes, Comment ("Title"), Picture (200_000)), 100_000_000, 123),
		// Padding of another length than the 4,096 bytes a save writes; over the whole file 163.
		["padded"] = (() => File (TenSeconds, FrameBytes, Comment ("Title"), Padding (50_000)), 100_000_000, 123),
		// Every byte after the metadata counts: 128 of an ID3v1 tag make 155,105, 124.08, and 2,000 of an APEv2 tag
		// 156,977, 125.58.
		["id3v1-trailer"] = (() => [.. File (TenSeconds, FrameBytes, Comment ("Title")), .. new Id3v1Tag { Title = "Title" }.Render ().Span], 100_000_000, 124),
		["ape-trailer"] = (() => [.. File (TenSeconds, FrameBytes, Comment ("Title")), .. AacTestBuilder.ApeBytes (new string ('a', 1_922))], 100_000_000, 125),
		// 16 samples are 3,628.1 ticks. 99 bytes over them are 2,182.95, where over 3,628 ticks they are 2,183.02.
		["sixteen-samples"] = (() => File (16, 99), 3_628, 2_182),
		// A total of 0 is unknown (RFC 9639 §8.2), and a sample rate of 0 is not audio's: neither gives a time.
		["no-total"] = (() => File (0, FrameBytes), 0, 0),
		["no-sample-rate"] = (() => [.. TestConstants.Magic.Flac, .. StreamInfo (TenSeconds, last: true, sampleRate: 0), .. TestBuilders.Flac.Frames (FrameBytes)], 0, 0),
		["no-frames"] = (() => File (TenSeconds, 0, Comment ("Title")), 100_000_000, 0),
		// The table at FlacFile._audioStartKnown, the rows whose boundary is unknown. A PICTURE block that declares 200,000
		// bytes of which the file holds 100,000: taken for audio, 80 kbps.
		["block-past-the-end"] = (() => [.. Head (TenSeconds), .. TestBuilders.Flac.CreateMetadataBlockHeader (TestConstants.Flac.BlockTypePicture, 200_000, last: true), .. new byte[100_000]], 100_000_000, 0),
		// Frames after a STREAMINFO not flagged last. Their first bytes are a header of the forbidden type 127 that
		// declares more than the file holds, and in the next shape, FF F8 C9 18, 16,304,408 bytes the file does hold: the
		// 695,596 after them are 556 kbps.
		["no-last-block"] = (() => [.. Head (TenSeconds), .. TestBuilders.Flac.Frames (FrameBytes)], 100_000_000, 0),
		["forbidden-block"] = (() => ForbiddenBlock (), 100_000_000, 0),
		// The file ends before a block flagged last, with 3 bytes that are no header: over 16 samples, 66 kbps.
		["ends-before-the-last-block"] = (() => [.. Head (16), 0x01, 0x02, 0x03], 3_628, 0),
	};

	static readonly bool[] Edited = [false, true];

	public static IEnumerable<object[]> Rows () =>
		from shape in Shapes.Keys
		from edited in Edited
		select new object[] { shape, edited };

	// Every shape on every read entry, as it is and after an edit that writes a longer title and other padding: the edit
	// moves the frames and changes neither their length nor whether the boundary is known. A save whose padding was
	// flagged last made the bytes after an unknown boundary audio.
	[TestMethod]
	[DynamicData (nameof (Rows))]
	public void AudioBoundary_GivesTheSameBitrate_OnEveryReadEntry_BeforeAndAfterATagEdit (string shape, bool edited)
	{
		var (build, ticks, kbps) = Shapes[shape];
		var bytes = build ();
		if (edited) {
			var source = FlacFile.Read (bytes);
			Assert.IsTrue (source.IsSuccess, source.Error);
			source.File!.Title = LongTitle;
			var before = source.File.MetadataSize;
			bytes = source.File.Render (bytes).ToArray ();
			Assert.IsNotEmpty (bytes, "the save");
			Assert.AreNotEqual (before, FlacFile.Read (bytes).File!.MetadataSize, "the edit moves the frames");
		}

		void Check (string entry, IMediaFile? file, string? error, bool titled)
		{
			Assert.IsNotNull (file, $"{entry}: {error}");
			var properties = file.AudioProperties!;
			Assert.AreEqual (TimeSpan.FromTicks (ticks), properties.Duration, entry);
			Assert.AreEqual (kbps, properties.Bitrate, entry);
			Assert.AreEqual (shape == "no-sample-rate" ? 0 : 44_100, properties.SampleRate, entry);
			Assert.AreEqual (16, properties.BitsPerSample, entry);
			Assert.AreEqual (2, properties.Channels, entry);
			Assert.AreEqual ("FLAC", properties.Codec, entry);
			if (titled)
				Assert.AreEqual (LongTitle, file.Tag?.Title, entry);
		}

		var files = new MockFileSystem ();
		files.AddFile ("/in.flac", bytes);
		foreach (var entry in ReadEntry.All) {
			var (file, error) = entry.Read (bytes, "/in.flac", files, typeof (FlacFile));
			Check (entry.Name, file, error, edited);
		}

		var span = FlacFile.Read (bytes);
		Check ("span", span.File, span.Error, edited);
		Assert.IsTrue (FlacFile.TryRead (new BinaryData (bytes), out var tried));
		Check ("try-read", tried, null, edited);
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
	// audio boundary. The save of what still reads does not throw either.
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

		if (whole.IsSuccess)
			whole.File!.Render (bytes);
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

	static byte[] File (ulong totalSamples, int frameBytes, params byte[][] blocks)
	{
		if (blocks.Length > 0)
			blocks[^1][0] |= TestConstants.Flac.LastBlockFlag;
		return [.. TestConstants.Magic.Flac, .. StreamInfo (totalSamples, last: blocks.Length == 0), .. blocks.SelectMany (block => block), .. TestBuilders.Flac.Frames (frameBytes)];
	}

	static byte[] Comment (string title) =>
		TestBuilders.Flac.CreateMetadataBlock (TestConstants.Flac.BlockTypeVorbisComment, new VorbisComment (TestConstants.Vendors.TagLibSharp2) { Title = title }.Render ().ToArray ());

	static byte[] Picture (int bytes) =>
		TestBuilders.Flac.CreateMetadataBlock (TestConstants.Flac.BlockTypePicture,
			new FlacPicture ("image/jpeg", PictureType.FrontCover, "", new BinaryData (new byte[bytes]), 100, 100, 24, 0).RenderContent ().ToArray ());

	static byte[] Padding (int bytes) =>
		TestBuilders.Flac.CreateMetadataBlock (TestConstants.Flac.BlockTypePadding, new byte[bytes]);
}
