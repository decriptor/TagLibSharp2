// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Riff;
using TagLibSharp2.Tests.Kit;
using TagLibSharp2.Tests.Kit.Contracts;

namespace TagLibSharp2.Tests.Riff;

/// <summary>
/// The sample count of a fact chunk is its first four bytes, whatever size the chunk declares and however much of it is
/// there: every read takes the same count, and a save writes the rest of the chunk as it was (#331). A chunk of 2 GiB is a
/// <see cref="SparseFile"/>, which costs no disk and no memory; its bytes past the count are a run a save copies.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class WavFactChunkSizeTests
{
	// MP3 at 8 kHz with no byte rate: a count of any size times it, and nothing else does. IMA ADPCM, one block of 2041
	// samples: a count of 80 stands and one of 5000 leaves it timed by the block.
	static byte[] Mp3Fmt => TestBuilders.Riff.Chunk ("fmt ", TestBuilders.Wav.CompressedFmtPayload (0x55, 1, 8000, 0, 1152, 0));

	static byte[] ImaFmt => TestBuilders.Riff.Chunk ("fmt ", TestBuilders.Wav.CompressedFmtPayload (0x11, 1, 8000, 4013, 1024, 4, 2041));

	static byte[] Data => TestBuilders.Riff.Chunk ("data", new byte[1024]);

	static long Ticks (string codec, uint count) => count switch {
		0 => codec == "mp3" ? 0 : 2_551_250, // 2041 / 8000 s
		5000 when codec == "ima" => 2_551_250,
		_ => count * 1250L,
	};

	static readonly string[] Codecs = ["mp3", "ima"];

	static readonly string[] Orders = ["one", "good-bad", "bad-good"];

	// The first bytes of a chunk's body: its count, then bytes no reader uses.
	static byte[] Body (uint count, int length)
	{
		var body = new byte[Math.Max (4, length)];
		body.AsSpan ().Fill (0xEE);
		BinaryPrimitives.WriteUInt32LittleEndian (body, count);
		return body[..length];
	}

	// The body bytes there and the size declared, where that is another. A chunk that declares more than is there takes
	// in whatever follows, to the end of the form.
	public static IEnumerable<object[]> SmallRows () =>
		from codec in Codecs
		from size in new (int Present, uint? Declared)[] {
			(0, null), (2, null), (3, null), (4, null), (5, null), (8, null), (4, 5), (4, 0x7FFFFFFF), (4, 0x80000000),
			(4, 0xFFFFFFFF), (9, 0x80000000),
		}
		from counts in new uint[][] { [80], [80, 5000], [5000, 80] }
		select new object[] { codec, size.Present, size.Declared ?? (uint)size.Present, counts };

	[TestMethod]
	[DynamicData (nameof (SmallRows))]
	public void Read_FactOfAnySize_EveryEntryTakesTheSameCount (string codec, int present, uint declared, uint[] counts)
	{
		// The chunk under test, then a plain one.
		var chunks = new List<byte[]> { codec == "mp3" ? Mp3Fmt : ImaFmt, Data,
			TestBuilders.Riff.Chunk ("fact", Body (counts[0], present), declared, declared == present ? (byte)0 : null) };
		if (counts.Length > 1)
			chunks.Add (TestBuilders.Riff.Chunk ("fact", TestBuilders.Wav.FactPayload (counts[1])));
		var fixture = new ContractFixture ("fact", ".wav", () => TestBuilders.Riff.Form ("WAVE", [.. chunks]));
		// Under four bytes state no count, and the next chunk's is taken.
		var expected = Ticks (codec, present >= 4 ? counts[0] : counts.Length > 1 ? counts[1] : 0);

		foreach (var entry in ReadEntry.All) {
			var (file, _) = fixture.Open (entry);
			using (file)
				Assert.AreEqual (expected, file.AudioProperties!.Duration.Ticks, entry.Name);
		}
	}

	// A fact chunk with all its bytes there: the count, a run, the pad of an odd size, and the chunks after it.
	static SparseFile Big (long size, uint count, byte[][] before, params byte[][] after)
	{
		byte[] head = [.. "RIFF\0\0\0\0WAVE"u8, .. before.SelectMany (chunk => chunk), .. "fact"u8, 0, 0, 0, 0, .. TestBuilders.Wav.FactPayload (count)];
		BinaryPrimitives.WriteUInt32LittleEndian (head.AsSpan (head.Length - 8), (uint)size);
		byte[] tail = [.. new byte[size & 1], .. after.SelectMany (chunk => chunk)];
		var form = head.Length + size - 4 + tail.Length - 8;
		BinaryPrimitives.WriteUInt32LittleEndian (head.AsSpan (4), (uint)Math.Min (form, uint.MaxValue));
		return new SparseFile (head, size - 4, tail);
	}

	static readonly byte[] Plain80 = TestBuilders.Riff.Chunk ("fact", TestBuilders.Wav.FactPayload (80));

	static readonly byte[] Plain5000 = TestBuilders.Riff.Chunk ("fact", TestBuilders.Wav.FactPayload (5000));

	public static IEnumerable<object[]> BigRows () =>
		from size in new long[] { 0x7FFFFFFF, 0x80000000, 0x80000001, 0xFFFFFFF0 }
		from codec in Codecs
		from order in Orders
		select new object[] { size, codec, order };

	[TestMethod]
	[DynamicData (nameof (BigRows))]
	public async Task Read_FactOfTwoGigabytes_TakesItsCountAndReadsNoMore (long size, string codec, string order)
	{
		var fmt = codec == "mp3" ? Mp3Fmt : ImaFmt;
		var file = order switch {
			"one" => Big (size, 80, [fmt], Data),
			"good-bad" => Big (size, 80, [fmt], Plain5000, Data),
			_ => Big (size, 5000, [fmt], Plain80, Data),
		};
		// The one order in which the big chunk is not the first.
		var second = Big (size, 5000, [fmt, Plain80], Data);
		var files = new SparseFileSystem ();
		files.Add ("/big.wav", file);
		files.Add ("/second.wav", second);
		var expected = Ticks (codec, order == "bad-good" ? 5000u : 80u);

		foreach (var skip in new[] { false, true }) {
			var options = new MediaReadOptions { SkipPictures = skip };
			using var stream = new CountingStream (files.OpenRead ("/big.wav"));
			AssertTicks (expected, MediaFile.Read (stream, options, "big.wav"), "stream");
			Assert.IsTrue (stream.BytesRead < 100_000, $"{stream.BytesRead} bytes read");
			AssertTicks (expected, MediaFile.Read ("/big.wav", options, files), "path");
			AssertTicks (expected, await MediaFile.ReadAsync ("/big.wav", options, files), "async path");
			AssertTicks (Ticks (codec, 80), MediaFile.Read ("/second.wav", options, files), "after another fact");
		}
	}

	static void AssertTicks (long expected, MediaFileResult result, string entry)
	{
		Assert.IsTrue (result.IsSuccess, $"{entry}: {result.Error}");
		Assert.AreEqual (expected, ((IMediaFile)result.File!).AudioProperties!.Duration.Ticks, entry);
	}

	// MP3 at 32 kHz and 16000 bytes a second with one of its declared bytes missing is timed by its bytes: 0.36 s. A count
	// of 11520 says the same and is kept; one of 9 would not, and is written as 0, in place: the 2 GiB after it are copied
	// from the source as they are. A second save copies from where the first wrote.
	[TestMethod]
	[DataRow (11520u, 11520u, 0x80000000, "/out.wav")]
	[DataRow (9u, 0u, 0x80000001, "/out.wav")]
	[DataRow (9u, 0u, 0x80000000, "/big.wav")]
	public async Task Save_FactOfTwoGigabytes_WritesOnlyItsCountAnew (uint count, uint expected, long size, string target)
	{
		var fmt = TestBuilders.Riff.Chunk ("fmt ", TestBuilders.Wav.CompressedFmtPayload (0x55, 1, 32000, 16000, 1, 0));
		var source = Big (size, count, [fmt], TestBuilders.Riff.Chunk ("data", new byte[5760], 5761, padByte: null));
		var files = new SparseFileSystem ();
		files.Add ("/big.wav", source);
		var file = (WavFile)MediaFile.Read ("/big.wav", files).File!;
		Assert.AreEqual (3_600_000, file.Properties.Duration.Ticks);

		foreach (var title in new[] { "A title", "A longer title" }) {
			(file.Id3v2Tag ??= new Id3v2Tag ()).Title = title;

			var result = title == "A title" ? file.SaveToFile (target, files) : await file.SaveToFileAsync (target, files);

			Assert.IsTrue (result.IsSuccess, result.Error);
			var written = files.Get (target);
			byte[] chunk = [.. source.Head[^12..^4], .. TestBuilders.Wav.FactPayload (expected)];
			CollectionAssert.AreEqual (chunk, written.Head[^12..], "the chunk's header and its count");
			Assert.AreEqual (size - 4, written.RunLength, "the bytes after the count");
			CollectionAssert.AreEqual (TestBuilders.Riff.Chunk ("data", new byte[5760]), written.Tail[(int)(size & 1)..][..5768], "the pad, then the data chunk");
			var reread = (WavFile)MediaFile.Read (target, files).File!;
			Assert.AreEqual (file.Properties, reread.Properties);
			Assert.AreEqual (3_600_000, reread.Properties.Duration.Ticks);
			Assert.AreEqual (title, reread.Title);
		}
	}
}
