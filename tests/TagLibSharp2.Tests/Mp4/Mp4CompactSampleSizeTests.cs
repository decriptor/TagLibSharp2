// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Mp4;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.Tests.Kit;
using TagLibSharp2.Tests.Kit.Builders;
using TagLibSharp2.Tests.Kit.Contracts;

namespace TagLibSharp2.Tests.Mp4;

/// <summary>
/// A track may list its sample sizes in the compact stz2 box in place of stsz (ISO/IEC 14496-12 §8.7.3.3): entries of
/// 4, 8 or 16 bits. <see cref="Mp4File"/> reads both wherever it reads sample sizes: the measured bitrate, the "moov holds samples" test
/// of a hybrid fragmented file's duration, and the chapter track's samples (#342).
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Mp4")]
public class Mp4CompactSampleSizeTests
{
	static readonly string[] IntroMiddleOutro = ["Intro", "Middle", "Outro"];
	static readonly string[] OneTwo = ["One", "Two"];
	static readonly string[] AThenTwoThenOutro = ["A", "Two", "Outro"];

	// What the esds of every fixture declares: the answer when the sample sizes cannot be read.
	const int Declared = 128;

	// field size, the sizes, the mdhd duration in ms, and the bitrate by hand: the sum of the sizes in bits over the
	// duration.
	//  4 bits: 15 + 1 + 7 + 0 + 9 = 32 bytes = 256 bits over 0.016 s = 16,000 b/s. An odd count: the last nibble is padding.
	//          Read low nibble first the sizes would be 1, 15, 0, 7, 0 = 23 bytes: 11 kbps.
	//  8 bits: 200 + 100 + 255 + 45 + 150 = 750 bytes = 6,000 bits over 0.1 s = 60,000 b/s.
	// 16 bits: 1000 + 3000 + 500 + 65535 + 465 = 70,500 bytes = 564,000 bits over 2 s = 282,000 b/s.
	static readonly (byte Field, uint[] Sizes, uint Milliseconds, int Kbps)[] Tables = [
		(4, [15, 1, 7, 0, 9], 16, 16),
		(8, [200, 100, 255, 45, 150], 100, 60),
		(16, [1000, 3000, 500, 65535, 465], 2000, 282),
	];

	static byte[] Sound (byte[] sizeBox, uint milliseconds, int mdatBytes, byte[]? moovTail = null, byte[][]? fragments = null) =>
		Mp4LayoutBuilder.Movie (1000, milliseconds, [
			Mp4LayoutBuilder.Track (1, "soun", 1000, milliseconds, milliseconds,
				TestBuilders.Mp4.CreateAudioSampleEntry ("mp4a", 44100, 2, TestBuilders.Mp4.CreateAacEsds ()),
				[TestBuilders.Mp4.CreateTimeToSampleBox ((5, milliseconds / 5)), sizeBox, .. Mp4LayoutBuilder.NoChunks ()]),
		], mdatBytes, moovTail, fragments);

	static byte[] Compact (int table) =>
		Sound (TestBuilders.Mp4.CreateCompactSampleSizeBox (Tables[table].Field, Tables[table].Sizes), Tables[table].Milliseconds, (int)Tables[table].Sizes.Sum (size => size));

	// Every read of the kit, and Mp4File's own read of a span.
	static IEnumerable<string> Entries => ReadEntry.All.Select (entry => entry.Name).Append ("span");

	public static IEnumerable<object[]> TablesByEntry =>
		from table in Enumerable.Range (0, Tables.Length)
		from entry in Entries
		select new object[] { table, entry };

	static AudioProperties Read (byte[] bytes, string entry)
	{
		if (entry == "span") {
			var result = Mp4File.Read (bytes);
			Assert.IsTrue (result.IsSuccess, result.Error);
			return result.File!.Properties;
		}

		var files = new MockFileSystem ();
		files.AddFile ("a.m4a", bytes);
		var (file, error) = ReadEntry.Named (entry).Read (bytes, "a.m4a", files, typeof (Mp4File));
		Assert.IsNotNull (file, error);
		var properties = ((Mp4File)file).Properties;
		(file as IDisposable)?.Dispose ();
		return properties;
	}

	[TestMethod]
	[DynamicData (nameof (TablesByEntry))]
	public void Read_Stz2_BitrateIsTheSampleBytesOverTheDuration (int table, string entry)
	{
		var properties = Read (Compact (table), entry);

		Assert.AreEqual (Tables[table].Kbps, properties.Bitrate, $"field size {Tables[table].Field}, {entry}");
		Assert.AreEqual (TimeSpan.FromMilliseconds (Tables[table].Milliseconds), properties.Duration);
	}

	[TestMethod]
	[DataRow (0)]
	[DataRow (1)]
	[DataRow (2)]
	public void Read_Stz2AndStszOfTheSameSizes_GiveTheSameBitrate (int table)
	{
		var (_, sizes, milliseconds, kbps) = Tables[table];
		var wide = Sound (TestBuilders.Mp4.CreateSampleSizeBox (0, sizes), milliseconds, (int)sizes.Sum (size => size));

		Assert.AreEqual (kbps, Mp4File.Read (wide).File!.Properties.Bitrate);
		Assert.AreEqual (kbps, Mp4File.Read (Compact (table)).File!.Properties.Bitrate);
	}

	[TestMethod]
	[DataRow (false)]
	[DataRow (true)]
	public void Read_StszAndStz2InOneTrack_TheStszIsRead (bool compactFirst)
	{
		// A track has one or the other (§8.7.3); with both, stsz is the one read, wherever it stands: 750 bytes over
		// 0.1 s is 60 kbps, and the stz2's 70,500 bytes would be 5,640.
		var stsz = TestBuilders.Mp4.CreateSampleSizeBox (0, Tables[1].Sizes);
		var stz2 = TestBuilders.Mp4.CreateCompactSampleSizeBox (16, Tables[2].Sizes);
		byte[] both = compactFirst ? [.. stz2, .. stsz] : [.. stsz, .. stz2];

		Assert.AreEqual (60, Mp4File.Read (Sound (both, 100, 80000)).File!.Properties.Bitrate);
	}

	// A box the standard does not allow, or one cut short, measures nothing: the codec's declared bitrate is the answer.
	public static IEnumerable<object[]> Unreadable => [
		// The builder writes entries of the width the field size states (none for 0, a byte for 5, 2 for 12, 3 for
		// 24, 4 for 32), so only the field size itself is wrong. Were it taken at its word, field size 0 would read
		// past its empty table, and the others would read their bytes as 4-bit or 32-bit sizes that add up to 9 to
		// 45 bytes: 0 kbps, not the declared 128. The 24-bit entries are 0x999999, so their nibbles are sizes of 9;
		// entries of 9 would read as nibbles of 0, no bytes at all, and fall back to the declared bitrate.
		["field size 0", TestBuilders.Mp4.CreateCompactSampleSizeBox (0, 9, 9, 9, 9, 9), 1000],
		["field size 5", TestBuilders.Mp4.CreateCompactSampleSizeBox (5, 9, 9, 9, 9, 9), 1000],
		["field size 12", TestBuilders.Mp4.CreateCompactSampleSizeBox (12, 9, 9, 9, 9, 9), 1000],
		["field size 24", TestBuilders.Mp4.CreateCompactSampleSizeBox (24, 0x999999, 0x999999, 0x999999, 0x999999, 0x999999), 1000],
		["field size 32", TestBuilders.Mp4.CreateCompactSampleSizeBox (32, 9, 9, 9, 9, 9), 1000],
		// 5 entries declared: 3 bytes of 4-bit entries, 5 of 8-bit and 10 of 16-bit; each table is one byte short
		["4-bit table a byte short", TestBuilders.Mp4.CreateFullBox ("stz2", 0, 0, [0, 0, 0, 4, 0, 0, 0, 5, 0x99, 0x99]), 1000],
		["8-bit table a byte short", TestBuilders.Mp4.CreateFullBox ("stz2", 0, 0, [0, 0, 0, 8, 0, 0, 0, 5, 9, 9, 9, 9]), 1000],
		["16-bit table a byte short", TestBuilders.Mp4.CreateFullBox ("stz2", 0, 0, [0, 0, 0, 16, 0, 0, 0, 5, 0, 9, 0, 9, 0, 9, 0, 9, 0]), 1000],
		["a count of 2^32 - 1 and no table", TestBuilders.Mp4.CreateFullBox ("stz2", 0, 0, [0, 0, 0, 4, 0xFF, 0xFF, 0xFF, 0xFF]), 1000],
		// 5 samples of 65535 bytes in a file of under a kilobyte
		["sizes past the bytes present", TestBuilders.Mp4.CreateCompactSampleSizeBox (16, 65535, 65535, 65535, 65535, 65535), 16],
	];

	[TestMethod]
	[DynamicData (nameof (Unreadable))]
	public void Read_Stz2ThatDoesNotRead_KeepsTheDeclaredBitrate (string what, byte[] stz2, int mdatBytes)
	{
		var file = Sound (stz2, 1000, mdatBytes);

		Assert.AreEqual (Declared, Mp4File.Read (file).File!.Properties.Bitrate, what);
		using var stream = new MemoryStream (file);
		Assert.AreEqual (Declared, ((Mp4File)MediaFile.Read (stream, "a.m4a").File!).Properties.Bitrate, what + ", stream");
	}

	[TestMethod]
	public void Read_Stz2TablesOneByteShortOfTheirCount_ReadWhenTheByteIsThere ()
	{
		// The complete twins of the three short tables above: 45 bytes over 1 s is 360 b/s, which is 0 kbps, so the
		// declared 128 is gone.
		byte[][] complete = [
			TestBuilders.Mp4.CreateFullBox ("stz2", 0, 0, [0, 0, 0, 4, 0, 0, 0, 5, 0x99, 0x99, 0x90]),
			TestBuilders.Mp4.CreateFullBox ("stz2", 0, 0, [0, 0, 0, 8, 0, 0, 0, 5, 9, 9, 9, 9, 9]),
			TestBuilders.Mp4.CreateFullBox ("stz2", 0, 0, [0, 0, 0, 16, 0, 0, 0, 5, 0, 9, 0, 9, 0, 9, 0, 9, 0, 9]),
		];

		foreach (var stz2 in complete)
			Assert.AreEqual (0, Mp4File.Read (Sound (stz2, 1000, 1000)).File!.Properties.Bitrate);
	}

	[TestMethod]
	[DataRow (false)]
	[DataRow (true)]
	public void Read_HybridFragmented_MoovSamplesInStz2CountTowardsTheDuration (bool compact)
	{
		// moov holds 5 samples of 200 ms (1 s in all, which mdhd and mvhd name) and 250 bytes each; each of 2 fragments
		// adds 5 samples of the same: 3 s and 15 * 250 = 3750 bytes = 30,000 bits, 10 kbps. A reader that does not
		// see the moov samples takes mdhd, 1 s, for the whole duration, and 2500 bytes over it: 20 kbps.
		uint[] sizes = [250, 250, 250, 250, 250];
		var sizeBox = compact ? TestBuilders.Mp4.CreateCompactSampleSizeBox (8, sizes) : TestBuilders.Mp4.CreateSampleSizeBox (0, sizes);
		var file = Sound (sizeBox, 1000, 3750, Mp4LayoutBuilder.Mvex (1), [
			Mp4LayoutBuilder.Fragment (1, 1, 5, 200, 250),
			Mp4LayoutBuilder.Fragment (2, 1, 5, 200, 250),
		]);

		foreach (var entry in Entries) {
			var properties = Read (file, entry);
			Assert.AreEqual (TimeSpan.FromSeconds (3), properties.Duration, entry);
			Assert.AreEqual (10, properties.Bitrate, entry);
		}
	}

	[TestMethod]
	[DataRow (false)]
	[DataRow (true)]
	public void Read_FragmentedWithATableShorterThanItsCount_KeepsTheDeclaredBitrate (bool compact)
	{
		// The size box declares 5 samples and holds none, mdhd says 1 s and a fragment adds 1000 bytes. How many bytes
		// that 1 s holds is unknown, so the fragment's 1000 bytes (8 kbps) are no measure of it.
		var sizeBox = compact
			? TestBuilders.Mp4.CreateFullBox ("stz2", 0, 0, [0, 0, 0, 8, 0, 0, 0, 5])
			: TestBuilders.Mp4.CreateFullBox ("stsz", 0, 0, [0, 0, 0, 0, 0, 0, 0, 5]);
		var file = Sound (sizeBox, 1000, 1000, Mp4LayoutBuilder.Mvex (1), [Mp4LayoutBuilder.Fragment (1, 1, 5, 200, 200)]);

		foreach (var entry in Entries)
			Assert.AreEqual (Declared, Read (file, entry).Bitrate, entry);
	}

	[TestMethod]
	[DataRow (false)]
	[DataRow (true)]
	public void Read_FragmentedOfTimescaleZero_LastsTheMovie (bool compact)
	{
		// With an mdhd timescale of 0 the fragment's ticks and mdhd's are no time: mvhd's 1 s stands, samples in moov or
		// not. 5 * 250 bytes in moov and 5 * 200 in the fragment are 2250 bytes = 18,000 bits over it.
		uint[] sizes = [250, 250, 250, 250, 250];
		var sizeBox = compact ? TestBuilders.Mp4.CreateCompactSampleSizeBox (8, sizes) : TestBuilders.Mp4.CreateSampleSizeBox (0, sizes);
		var file = Mp4LayoutBuilder.Movie (1000, 1000, [
			Mp4LayoutBuilder.Track (1, "soun", 0, 3000, 1000,
				TestBuilders.Mp4.CreateAudioSampleEntry ("mp4a", 44100, 2, TestBuilders.Mp4.CreateAacEsds ()),
				[TestBuilders.Mp4.CreateTimeToSampleBox ((5, 200)), sizeBox, .. Mp4LayoutBuilder.NoChunks ()]),
		], 2250, Mp4LayoutBuilder.Mvex (1), [Mp4LayoutBuilder.Fragment (1, 1, 5, 200, 200)]);

		foreach (var entry in Entries) {
			var properties = Read (file, entry);
			Assert.AreEqual (TimeSpan.FromSeconds (1), properties.Duration, entry);
			Assert.AreEqual (18, properties.Bitrate, entry);
		}
	}

	// moov "holds samples" when its sample size box reads and lists one, not when the box merely declares a count.
	// mdhd is 0, mvhd says 1 s and one fragment adds 1 s: with samples in moov the file is a hybrid and lasts
	// 1 + 1 = 2 s; without, the fragment is the whole of it and mvhd's 1 s stands.
	public static IEnumerable<object[]> SizeBoxesBySeconds => [
		["stz2 of one 8-bit entry", TestBuilders.Mp4.CreateCompactSampleSizeBox (8, 10), 2],
		["stz2 that declares an entry and holds none", TestBuilders.Mp4.CreateFullBox ("stz2", 0, 0, [0, 0, 0, 8, 0, 0, 0, 1]), 1],
		["stz2 of a field size of 5", TestBuilders.Mp4.CreateCompactSampleSizeBox (5, 10), 1],
		["stz2 of no entries", TestBuilders.Mp4.CreateCompactSampleSizeBox (8), 1],
		["stsz of one entry", TestBuilders.Mp4.CreateSampleSizeBox (0, 10), 2],
		["stsz of a constant size and a count", TestBuilders.Mp4.CreateFullBox ("stsz", 0, 0, [0, 0, 0, 10, 0, 0, 0, 1]), 2],
		["stsz that declares an entry and holds none", TestBuilders.Mp4.CreateFullBox ("stsz", 0, 0, [0, 0, 0, 0, 0, 0, 0, 1]), 1],
		["stsz of no entries", TestBuilders.Mp4.CreateSampleSizeBox (0), 1],
	];

	[TestMethod]
	[DynamicData (nameof (SizeBoxesBySeconds))]
	public void Read_Fragmented_IsAHybridOnlyWhenTheSampleSizeBoxListsASample (string what, byte[] sizeBox, int seconds)
	{
		var file = Mp4LayoutBuilder.Movie (1000, 1000, [
			Mp4LayoutBuilder.Track (1, "soun", 1000, 0, 0,
				TestBuilders.Mp4.CreateAudioSampleEntry ("mp4a", 44100, 2, []),
				[TestBuilders.Mp4.CreateTimeToSampleBox (), sizeBox, .. Mp4LayoutBuilder.NoChunks ()]),
		], 64, Mp4LayoutBuilder.Mvex (1), [Mp4LayoutBuilder.Fragment (1, 1, 50, 20, 1)]);

		foreach (var entry in Entries)
			Assert.AreEqual (TimeSpan.FromSeconds (seconds), Read (file, entry).Duration, $"{what}, {entry}");
	}

	[TestMethod]
	[DataRow ((byte)8)]
	[DataRow ((byte)16)]
	public void Read_ChapterTrackWithStz2_ReadsItsSamples (byte fieldSize)
	{
		var options = new Mp4ChapterTestBuilder.Options {
			Track = [("Intro", 900), ("Middle", 1200), ("Outro", 3900)],
			TextCompactSizes = fieldSize,
		};
		var bytes = Mp4ChapterTestBuilder.Build (options);

		var file = Mp4ChapterTestBuilder.ReadFile (bytes);

		CollectionAssert.AreEqual (IntroMiddleOutro, file.Chapters.Select (chapter => chapter.Title).ToArray ());
		Assert.AreEqual (TimeSpan.FromSeconds (1.5), file.Chapters[1].StartTime);
		using var stream = new MemoryStream (bytes);
		var fromStream = (Mp4File)MediaFile.Read (stream, "a.m4a").File!;
		CollectionAssert.AreEqual (IntroMiddleOutro, fromStream.Chapters.Select (chapter => chapter.Title).ToArray ());
	}

	[TestMethod]
	public void Read_ChapterTrackWithStz2OfFourBits_ReadsItsSamples ()
	{
		// A text sample is a 16-bit length and the text: 3, 5 and 7 bytes. The odd count pads the last nibble.
		var bytes = Mp4ChapterTestBuilder.Build (new () {
			RawSamples = [[0, 1, .. "A"u8], [0, 3, .. "Two"u8], [0, 5, .. "Outro"u8]],
			TextCompactSizes = 4,
		});

		CollectionAssert.AreEqual (AThenTwoThenOutro, Mp4ChapterTestBuilder.ReadFile (bytes).Chapters.Select (chapter => chapter.Title).ToArray ());
		using var stream = new MemoryStream (bytes);
		CollectionAssert.AreEqual (AThenTwoThenOutro, ((Mp4File)MediaFile.Read (stream, "a.m4a").File!).Chapters.Select (chapter => chapter.Title).ToArray ());
	}

	[TestMethod]
	[DataRow ((byte)8)]
	[DataRow ((byte)16)]
	public void Save_ChapterTrackWithStz2_AnEditedListReadsBack (byte fieldSize)
	{
		var bytes = Mp4ChapterTestBuilder.Build (new () { Track = [("Intro", 900), ("Outro", 5100)], TextCompactSizes = fieldSize });
		var file = Mp4ChapterTestBuilder.ReadFile (bytes);

		file.Chapters = [new Mp4Chapter (TimeSpan.Zero, "One"), new Mp4Chapter (TimeSpan.FromSeconds (4), "Two")];
		var saved = file.Render (bytes);

		Assert.IsFalse (saved.IsEmpty);
		var reread = Mp4ChapterTestBuilder.ReadFile (saved.ToArray ());
		CollectionAssert.AreEqual (OneTwo, reread.Chapters.Select (chapter => chapter.Title).ToArray ());
		Assert.AreEqual (TimeSpan.FromSeconds (4), reread.Chapters[1].StartTime);
	}

	[TestMethod]
	public void Read_Stz2_EveryTruncationAndByteFlip_NeverThrows ()
	{
		var file = Compact (0);
		var chapters = Mp4ChapterTestBuilder.Build (new () { Track = [("Intro", 900), ("Outro", 5100)], TextCompactSizes = 8, MoovFirst = true });

		foreach (var valid in new[] { file, chapters }) {
			void ReadAll (byte[] data)
			{
				_ = Mp4File.Read (data);
				using var stream = new MemoryStream (data);
				_ = MediaFile.Read (stream, "a.m4a");
			}

			Hostile.EveryTruncation (valid, ReadAll);
			var stz2 = valid.AsSpan ().IndexOf ("stz2"u8);
			Hostile.ByteFlips (valid, ReadAll, start: stz2 - 4, length: 32);
		}
	}

	// The track, whether its mdhd names a timescale and whether movie fragments follow: every way a read asks a sample
	// size box something. A progressive track has no use for the hybrid question, nor has a timescale of 0, and video
	// has no measured bitrate.
	static readonly (string What, string Handler, uint Timescale, bool Fragmented)[] Layouts = [
		("progressive video", "vide", 1000, false),
		("hybrid video", "vide", 1000, true),
		("fragmented video of timescale 0", "vide", 0, true),
		("progressive audio", "soun", 1000, false),
		("hybrid audio", "soun", 1000, true),
		("fragmented audio of timescale 0", "soun", 0, true),
	];

	// 40,000 samples of 1 byte: an stsz table of 160,000 bytes, or an stz2 of 20,000, 40,000 or 80,000.
	const int ManySamples = 40_000;
	static readonly int[] FieldSizes = [32, 4, 8, 16];

	static byte[] ManySamplesFile (int layout, int bits)
	{
		var (_, handler, timescale, fragmented) = Layouts[layout];
		var sizes = new uint[ManySamples];
		Array.Fill (sizes, 1u);
		var sizeBox = bits == 32 ? TestBuilders.Mp4.CreateSampleSizeBox (0, sizes) : TestBuilders.Mp4.CreateCompactSampleSizeBox ((byte)bits, sizes);
		var entry = handler == "vide"
			? TestBuilders.Mp4.CreateVisualSampleEntry ("avc1", 160, 120, [])
			: TestBuilders.Mp4.CreateAudioSampleEntry ("mp4a", 44100, 2, TestBuilders.Mp4.CreateAacEsds ());
		return Mp4LayoutBuilder.Movie (1000, 10_000, [
			Mp4LayoutBuilder.Track (1, handler, timescale, 10_000, 10_000, entry,
				[TestBuilders.Mp4.CreateTimeToSampleBox (), sizeBox, .. Mp4LayoutBuilder.NoChunks ()]),
		], ManySamples, fragmented ? Mp4LayoutBuilder.Mvex (1) : null, fragmented ? [Mp4LayoutBuilder.Fragment (1, 1, 5, 200, 10)] : null);
	}

	public static IEnumerable<object[]> LayoutsByFieldSize =>
		from layout in Enumerable.Range (0, Layouts.Length)
		from bits in FieldSizes
		select new object[] { Layouts[layout].What, layout, bits };

	[TestMethod]
	[DoNotParallelize] // compares two allocations: see Bounds.LeastAllocated
	[DynamicData (nameof (LayoutsByFieldSize))]
	public void Read_LargeSampleSizeTable_IsNotCopied (string what, int layout, int bits)
	{
		// The same file with the box renamed to a type nobody reads costs what the read costs without its sizes. A copy
		// of the table is its whole length more; an eighth of the smallest table leaves room for noise.
		var file = ManySamplesFile (layout, bits);
		var unread = file.ToArray ();
		"zzzz"u8.CopyTo (unread.AsSpan (unread.AsSpan ().IndexOf (bits == 32 ? "stsz"u8 : "stz2"u8)));

		foreach (var entry in Entries) {
			var baseline = Bounds.LeastAllocated (() => _ = Read (unread, entry));
			var least = Bounds.LeastAllocated (() => _ = Read (file, entry));
			Assert.IsLessThanOrEqualTo (baseline + ManySamples / 16, least, $"{what}, {bits} bits, {entry}: {least} bytes against {baseline}");
		}
	}

	[TestMethod]
	[DoNotParallelize] // compares two allocations: see Bounds.LeastAllocated
	public void Read_Stz2OfManySamples_KeepsNoListOfSizes ()
	{
		// 1,000,000 8-bit entries: the sizes are summed in place. The read of a span copies the moov once, the 1 MB box in
		// it, so half a box more leaves no room for a second copy, nor for the 4 MB a list of sizes would take.
		var sizes = new uint[1_000_000];
		Array.Fill (sizes, 1u);
		var file = Sound (TestBuilders.Mp4.CreateCompactSampleSizeBox (8, sizes), 1000, sizes.Length);
		var small = Sound (TestBuilders.Mp4.CreateCompactSampleSizeBox (8, 1, 1, 1, 1, 1), 1000, sizes.Length);

		var large = Bounds.LeastAllocated (() => Mp4File.Read (file));
		var baseline = Bounds.LeastAllocated (() => Mp4File.Read (small));

		Assert.IsLessThan (sizes.Length * 3L / 2, large - baseline, $"{large} bytes against {baseline}");
		Assert.AreEqual (8000, Mp4File.Read (file).File!.Properties.Bitrate); // 1,000,000 bytes over 1 s
	}

	[TestMethod]
	[DoNotParallelize] // compares two allocations: see Bounds.LeastAllocated
	[DataRow (4)]
	[DataRow (32)]
	public void Read_ChapterTrackOfManySamples_CopiesNoTableAndKeepsNoSizePerSample (int bits)
	{
		// A chapter text track of 1,000,000 sizes, in an stz2 of 4 bits or an stsz of 32, against one of 65,536. A chapter
		// list holds at most 65,535 samples, so both reads keep as many sizes and samples, and the larger costs only
		// the one copy of the moov its longer table is in. Half that table more leaves no room for a second copy, nor
		// for a size per sample, 4 bytes each.
		byte[] Build (int samples) =>
			Mp4LayoutBuilder.Movie (1000, 1000, [
				Mp4LayoutBuilder.Track (1, "soun", 1000, 1000, 1000,
					TestBuilders.Mp4.CreateAudioSampleEntry ("mp4a", 44100, 2, TestBuilders.Mp4.CreateAacEsds ()),
					[TestBuilders.Mp4.CreateTimeToSampleBox (), TestBuilders.Mp4.CreateSampleSizeBox (0), .. Mp4LayoutBuilder.NoChunks ()],
					tref: TestBuilders.Mp4.CreateTrackReferenceBox ("chap", 2)),
				Mp4LayoutBuilder.Track (2, "text", 1000, 1000, 1000,
					TestBuilders.Mp4.CreateBareSampleEntry ("text", 1),
					[
						TestBuilders.Mp4.CreateTimeToSampleBox (((uint)samples, 1)),
						TestBuilders.Mp4.CreateSampleToChunkRunsBox ((1, (uint)samples, 1)),
						bits == 32 ? TestBuilders.Mp4.CreateSampleSizeBox (0, new uint[samples]) : TestBuilders.Mp4.CreateCompactSampleSizeBox ((byte)bits, new uint[samples]),
						TestBuilders.Mp4.CreateChunkOffsetBox (40),
					]),
			], 16);

		var large = Build (1_000_000);
		var small = Build (65_536);

		var most = Bounds.LeastAllocated (() => Mp4File.Read (large));
		var baseline = Bounds.LeastAllocated (() => Mp4File.Read (small));

		Assert.IsLessThan ((large.Length - small.Length) * 3L / 2, most - baseline, $"{most} bytes against {baseline}");
	}
}
