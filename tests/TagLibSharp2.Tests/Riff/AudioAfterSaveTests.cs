// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Aiff;
using TagLibSharp2.Core;
using TagLibSharp2.Tests.Kit;
using TagLibSharp2.Tests.Kit.Contracts;

namespace TagLibSharp2.Tests.Riff;

/// <summary>
/// The file the library saves says what the file it read said about its audio, on every save entry, for every WAV and
/// AIFF fixture and for files whose sizes, padding and fact chunk are wrong (#331, #332).
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class AudioAfterSaveTests
{
	static byte[] Fmt (int tag, int channels, uint rate, uint byteRate, int blockAlign, int bits, int samplesPerBlock = 0, int? sub = null) =>
		TestBuilders.Riff.Chunk ("fmt ", TestBuilders.Wav.CompressedFmtPayload (tag, channels, rate, byteRate, blockAlign, bits, samplesPerBlock, sub));

	static byte[] Fact (uint samples) => TestBuilders.Riff.Chunk ("fact", TestBuilders.Wav.FactPayload (samples));

	static byte[] Data (int present, uint? declared = null, byte? pad = 0) =>
		TestBuilders.Riff.Chunk ("data", new byte[present], declared, pad);

	static byte[] Wave (params byte[][] chunks) => TestBuilders.Riff.Form ("WAVE", chunks);

	static byte[] Mp3 => Fmt (0x55, 1, 8000, 16000, 1, 0);

	static byte[] Ima => Fmt (0x11, 1, 44100, 22125, 1024, 4, 2041);

	static byte[] Aifc (string compression, uint frames, int present, uint? declared = null) => TestBuilders.Aiff.Form ("AIFC",
		TestBuilders.Aiff.FormatVersionChunk (),
		TestBuilders.Aiff.AifcCommChunk (2, frames, compression == "ima4" ? 4 : 16, 44100, compression, ""),
		TestBuilders.Aiff.Chunk ("SSND", new byte[present], declared, padByte: null));

	static readonly (string Name, string Extension, Func<byte[]> Build)[] Shapes = [
		("mp3, data cut short", ".wav", () => Wave (Mp3, Fact (16000), Data (16000, 32000))),
		("mp3, data cut short, two facts", ".wav", () => Wave (Mp3, Fact (16000), Fact (12000), Data (16000, 32000))),
		("mp3, data cut short, fact of 0", ".wav", () => Wave (Mp3, Fact (0), Data (16000, 32000))),
		("mp3, data cut short, no fact", ".wav", () => Wave (Mp3, Data (16000, 32000))),
		("mp3, data cut short, fact of 2 bytes", ".wav", () => Wave (Mp3, TestBuilders.Riff.Chunk ("fact", [1, 2]), Data (16000, 32000))),
		("mp3, data cut short and odd", ".wav", () => Wave (Mp3, Fact (16000), Data (15999, 32000, pad: null))),
		("mp3, data cut short, long fact chunk", ".wav", () => Wave (Mp3, TestBuilders.Riff.Chunk ("fact", [0x80, 0x3E, 0, 0, 9, 9]), Data (16000, 32000))),
		("ima, data cut short", ".wav", () => Wave (Ima, Fact (60417), Data (20480, 30720))),
		("ima, data cut to whole blocks of the fact", ".wav", () => Wave (Ima, Fact (40000), Data (20480, 30720))),
		("pcm, data cut short", ".wav", () => Wave (Fmt (1, 2, 44100, 176400, 4, 16), Fact (44100), Data (8000, 16000))),
		("mp3, data size 0xFFFFFFFF", ".wav", () => Wave (Mp3, Fact (16000), Data (16000, uint.MaxValue))),
		("mp3, data size 0xFFFFFFFF, no fact", ".wav", () => Wave (Mp3, Data (16000, uint.MaxValue))),
		("ima, data size 0xFFFFFFFF, a third present", ".wav", () => Wave (Ima, Fact (60417), Data (10240, uint.MaxValue))),
		("mp3, odd data with no pad", ".wav", () => Wave (Mp3, Fact (16000), Data (15999, pad: null))),
		("mp3, odd data", ".wav", () => Wave (Mp3, Fact (16000), Data (15999))),
		("mp3, fact after data", ".wav", () => Wave (Mp3, Data (32000), Fact (15999))),
		("mp3, odd fact chunk", ".wav", () => Wave (Mp3, TestBuilders.Riff.Chunk ("fact", [0x80, 0x3E, 0, 0, 7]), Data (32000))),
		("mp3, form ends inside the data", ".wav", () => TestBuilders.Riff.FormDeclaring ("WAVE", 4 + 28 + 12 + 8 + 16000, Mp3, Fact (16000), Data (32000))),
		("mp3, form size 0xFFFFFFFF, data cut short", ".wav", () => TestBuilders.Riff.FormDeclaring ("WAVE", uint.MaxValue, Mp3, Fact (16000), Data (16000, 32000))),
		("extensible ima, data cut short", ".wav", () => Wave (Fmt (0xFFFE, 1, 44100, 22125, 1024, 4, 4, 0x11), Fact (60417), Data (20480, 30720))),
		("ima4, sound cut short", ".aif", () => Aifc ("ima4", 64, 2000, 4352)),
		("ima4, odd sound with no pad", ".aif", () => Aifc ("ima4", 64, 4351)),
		("pcm aifc, sound cut short", ".aif", () => Aifc ("NONE", 1000, 2000, 4000)),
	];

	// Both kinds of object a save takes: the sound left on disk, which a WAV or AIFF save plans in pieces and copies,
	// and the whole file loaded, which it renders.
	static readonly string[] Reads = [ReadEntry.PathRead.Name, ReadEntry.FormatPath.Name];

	static ContractFixture Fixture (string name)
	{
		var shape = Array.Find (Shapes, shape => shape.Name == name);
		return shape.Name is null
			? FormatRegistry.Named (name)
			: new ContractFixture (name, shape.Extension, shape.Build);
	}

	public static IEnumerable<object[]> Rows () =>
		from name in Shapes.Select (shape => shape.Name)
			.Concat (FormatRegistry.Built.Where (fixture => fixture.Extension is ".wav" or ".aif").Select (fixture => fixture.Name))
		from save in SaveEntry.All.Where (save => save.IsOn (Fixture (name).FileType!))
		from read in Reads
		select new object[] { name, save.Name, read };

	static string Describe (IMediaProperties? properties) => properties is AudioProperties audio
		? $"{audio.Duration} {audio.Bitrate} {audio.SampleRate} {audio.BitsPerSample} {audio.Channels} {audio.Codec}"
		: properties is AiffAudioProperties aiff
			? $"{aiff.Duration} {aiff.Bitrate} {aiff.SampleRate} {aiff.BitsPerSample} {aiff.Channels} {aiff.Codec} {aiff.SampleFrames}"
			: "none";

	[TestMethod]
	[DynamicData (nameof (Rows))]
	public void Save_LeavesTheAudioPropertiesAsTheyWere (string name, string saveName, string readName)
	{
		var fixture = Fixture (name);
		var save = SaveEntry.Named (saveName);
		var (file, files) = fixture.Open (ReadEntry.Named (readName));
		string before;
		using (file) {
			before = Describe (file.AudioProperties);
			file.Tag!.Title = "A title";

			var result = save.Save (file, fixture.SourcePath, files);

			Assert.IsTrue (result is { IsSuccess: true }, result?.Error);
			Assert.AreEqual (before, Describe (file.AudioProperties), "the object after the save");
		}

		var saved = files.ReadAllBytes (save.Destination (fixture.SourcePath));
		// Only the count is written as 0: what else a long fact chunk holds is kept.
		if (name == "mp3, data cut short, long fact chunk")
			Assert.AreEqual (1, Bytes.Count (saved, [(byte)'f', (byte)'a', (byte)'c', (byte)'t', 6, 0, 0, 0, 0, 0, 0, 0, 9, 9]));
		var (reread, _) = new ContractFixture ("saved", fixture.Extension, () => saved).Open (ReadEntry.PathRead);
		using (reread)
			Assert.AreEqual (before, Describe (reread.AudioProperties), "a read of the saved file");
	}

	// A compressed format: its fmt fields, the samples every channel has in one block (0 where no layout gives it),
	// and the bit rate its header states. The block capacities are the layouts' (WavFactDurationTests works them by
	// hand): MS ADPCM (1024 - 7) x 2 + 2, IMA (1024 - 4) x 2 + 1 and, in stereo, (1024 - 8) / 2 x 2 + 1, GSM 320 in 65.
	public sealed record Codec (string Name, int Tag, int Channels, int ByteRate, int BlockAlign, int Bits, int BlockSamples, int HeaderKbps)
	{
		public const int Rate = 8000;

		public byte[] Fmt => AudioAfterSaveTests.Fmt (Tag, Channels, Rate, (uint)ByteRate, BlockAlign, Bits);
	}

	static readonly Codec[] Codecs = [
		new ("ms adpcm", 2, 1, 4023, 1024, 4, 2036, 32),
		new ("ima", 0x11, 1, 4013, 1024, 4, 2041, 32),
		new ("ima stereo", 0x11, 2, 8055, 1024, 4, 1017, 64),
		new ("gsm", 0x31, 1, 1625, 65, 0, 320, 13),
		// As ffmpeg writes MP3: no byte rate, and a frame's samples for the block align. No layout bounds its count.
		new ("mp3", 0x55, 1, 0, 1152, 0, 0, 0),
	];

	// How the data chunk's size field and the bytes there differ, and where the fact chunk is. Held is the bytes of the
	// chunk a reader has: the size field's, or what is left of the file when that is less. Declared is the size field,
	// or null where it is 0xFFFFFFFF and states no length.
	public sealed record Sizes (string Name, Func<Codec, int> Held, Func<Codec, long?> Declared, Func<Codec, byte[], byte[]> Build);

	static int Three (Codec codec) => 3 * codec.BlockAlign;

	static readonly byte[] Note = TestBuilders.Riff.Chunk ("note", [1, 2, 3, 4]);

	static readonly Sizes[] EverySizes = [
		new ("sizes agree", Three, codec => Three (codec), (codec, fact) => Wave (codec.Fmt, fact, Data (Three (codec)))),
		new ("declared one byte more", Three, codec => Three (codec) + 1,
			(codec, fact) => Wave (codec.Fmt, fact, Data (Three (codec), (uint)Three (codec) + 1, pad: null))),
		new ("declared a block more", Three, codec => Three (codec) + codec.BlockAlign,
			(codec, fact) => Wave (codec.Fmt, fact, Data (Three (codec), (uint)(Three (codec) + codec.BlockAlign), pad: null))),
		new ("declared a block less than is there", codec => 2 * codec.BlockAlign, codec => 2 * codec.BlockAlign,
			(codec, fact) => Wave (codec.Fmt, fact, Data (Three (codec), (uint)(2 * codec.BlockAlign)))),
		new ("a stray byte", codec => Three (codec) + 1, codec => Three (codec) + 1,
			(codec, fact) => Wave (codec.Fmt, fact, Data (Three (codec) + 1))),
		new ("a stray byte and no pad", codec => Three (codec) + 1, codec => Three (codec) + 1,
			(codec, fact) => Wave (codec.Fmt, fact, Data (Three (codec) + 1, pad: null))),
		new ("size 0xFFFFFFFF, all there", Three, _ => null,
			(codec, fact) => Wave (codec.Fmt, fact, Data (Three (codec), uint.MaxValue, pad: null))),
		new ("size 0xFFFFFFFF, a third there", codec => codec.BlockAlign, _ => null,
			(codec, fact) => Wave (codec.Fmt, fact, Data (codec.BlockAlign, uint.MaxValue, pad: null))),
		new ("a chunk after data", Three, codec => Three (codec), (codec, fact) => Wave (codec.Fmt, fact, Data (Three (codec)), Note)),
		new ("fact after data", Three, codec => Three (codec), (codec, fact) => Wave (codec.Fmt, Data (Three (codec)), fact)),
		new ("fact after data, then a chunk", Three, codec => Three (codec), (codec, fact) => Wave (codec.Fmt, Data (Three (codec)), fact, Note)),
	];

	// The counts a fact chunk can state against those sizes.
	static readonly string[] Counts = ["in the last block there", "in the last block declared", "past every block", "zero"];

	// The count, or null where the sizes give no such count: a declared size that adds no block has no last block of
	// its own, and with no layout (MP3) one count stands for all.
	static uint? Count (Codec codec, Sizes sizes, string count)
	{
		var blocksThere = sizes.Held (codec) / codec.BlockAlign;
		// 0xFFFFFFFF with a third there: the count of the three blocks a whole file would hold.
		var blocksDeclared = (int)((sizes.Declared (codec) ?? Three (codec)) / codec.BlockAlign);
		return count switch {
			"zero" => 0,
			"past every block" => 0x7FFFFFF0,
			"in the last block there" => codec.BlockSamples == 0 ? 16000 : (uint)((blocksThere - 1) * codec.BlockSamples + 80),
			_ => codec.BlockSamples == 0 || blocksDeclared <= blocksThere ? null : (uint)((blocksDeclared - 1) * codec.BlockSamples + 80),
		};
	}

	// Whether the count times that many bytes under that size field (null where it states no length), stated here apart
	// from the library. With a block layout: when the blocks there hold it and less than a block's samples more (the part
	// blocks of these rows, one stray byte, hold nothing); the size field plays no part. With none: when it is not 0
	// and no declared byte is missing.
	static bool Stands (Codec codec, long held, long? declared, uint count)
	{
		if (codec.BlockSamples == 0)
			return count > 0 && (declared ?? held) <= held;

		var spare = held / codec.BlockAlign * codec.BlockSamples - count;
		return spare >= 0 && spare < codec.BlockSamples;
	}

	// The duration and bit rate: the count over the sample rate, and the blocks' own rate, which is the header's in these
	// rows; for MP3, which has no byte rate here, the bytes over the count's time. Without a count, the samples of the
	// blocks there, or nothing for MP3.
	static string Timing (Codec codec, long held, long? declared, uint count)
	{
		if (!Stands (codec, held, declared, count))
			return Describe (TimeSpan.FromSeconds ((double)(held / codec.BlockAlign * codec.BlockSamples) / Codec.Rate), codec.HeaderKbps);

		var seconds = (double)count / Codec.Rate;
		return Describe (TimeSpan.FromSeconds (seconds), codec.ByteRate == 0 ? (int)Math.Truncate (held * 8 / seconds / 1000) : codec.HeaderKbps);
	}

	static string Timing (Codec codec, Sizes sizes, uint count) =>
		Timing (codec, sizes.Held (codec), sizes.Declared (codec), count);

	// To the microsecond: the library's duration is the same quotient, rounded by its own rule.
	static string Describe (TimeSpan duration, int kbps) => $"{duration.TotalSeconds:F6} s, {kbps} kbps";

	// The count the saved file states. A save writes the data chunk at the size held. The count keeps its bytes where the
	// file then has the duration and bit rate the file read had, and is written as 0 where it would not.
	static uint Saved (Codec codec, Sizes sizes, uint count) =>
		Timing (codec, sizes.Held (codec), sizes.Held (codec), count) == Timing (codec, sizes, count) ? count : 0;

	static (Codec Codec, Sizes Sizes, uint Count) Case (string codecName, string sizesName, string countName)
	{
		var codec = Codecs.Single (candidate => candidate.Name == codecName);
		var sizes = EverySizes.Single (candidate => candidate.Name == sizesName);
		return (codec, sizes, Count (codec, sizes, countName)!.Value);
	}

	static IEnumerable<(string Codec, string Sizes, string Count)> Cases () =>
		from codec in Codecs
		from sizes in EverySizes
		from count in Counts
		where Count (codec, sizes, count) is not null
		select (codec.Name, sizes.Name, count);

	public static IEnumerable<object[]> FactReadRows () =>
		from row in Cases ()
		from read in ReadEntry.All
		select new object[] { row.Codec, row.Sizes, row.Count, read.Name };

	public static IEnumerable<object[]> FactSaveRows () =>
		from row in Cases ()
		from save in SaveEntry.All.Where (save => save.IsOn (typeof (TagLibSharp2.Riff.WavFile)))
		from read in Reads
		select new object[] { row.Codec, row.Sizes, row.Count, save.Name, read };

	static string Timing (IMediaFile file) =>
		Describe (file.AudioProperties!.Duration, file.AudioProperties.Bitrate);

	[TestMethod]
	[DynamicData (nameof (FactReadRows))]
	public void Read_CompressedWav_TakesTheCountTheBytesThereHold (string codecName, string sizesName, string countName, string readName)
	{
		var (codec, sizes, count) = Case (codecName, sizesName, countName);
		var fixture = new ContractFixture ("fact", ".wav", () => sizes.Build (codec, Fact (count)));

		var (file, _) = fixture.Open (ReadEntry.Named (readName));

		using (file)
			Assert.AreEqual (Timing (codec, sizes, count), Timing (file));
	}

	[TestMethod]
	[DynamicData (nameof (FactSaveRows))]
	public void Save_CompressedWav_KeepsTheCountUnlessThatWouldChangeTheTiming (string codecName, string sizesName, string countName, string saveName, string readName)
	{
		var (codec, sizes, count) = Case (codecName, sizesName, countName);
		var fixture = new ContractFixture ("fact", ".wav", () => sizes.Build (codec, Fact (count)));
		var save = SaveEntry.Named (saveName);
		var expected = Timing (codec, sizes, count);
		var (file, files) = fixture.Open (ReadEntry.Named (readName));
		using (file) {
			file.Tag!.Title = "A title";

			var result = save.Save (file, fixture.SourcePath, files);

			Assert.IsTrue (result is { IsSuccess: true }, result?.Error);
			Assert.AreEqual (expected, Timing (file), "the object after the save");
		}

		var saved = files.ReadAllBytes (save.Destination (fixture.SourcePath));
		Assert.AreEqual (1, Bytes.Count (saved, Fact (Saved (codec, sizes, count))), "the fact chunk, byte for byte");
		Assert.AreEqual (1, Bytes.Count (saved, "fact"u8.ToArray ()), "one fact chunk");
		var reread = new ContractFixture ("saved", ".wav", () => saved);
		foreach (var entry in ReadEntry.All) {
			var (again, _) = reread.Open (entry);
			using (again)
				Assert.AreEqual (expected, Timing (again), $"a {entry.Name} read of the saved file");
		}
	}

	// One GSM packet of 65 bytes under a size field of 66, and a count of 80: the 66th byte could hold no sample, so
	// the count is the stream's, 0.01 s and not the packet's 320 samples, and a title edit leaves it there.
	[TestMethod]
	[DataRow ("path")]
	[DataRow ("format-path")]
	public void Save_GsmPacketUnderASizeOfOneByteMore_KeepsItsCountOf80 (string readName)
	{
		var fixture = new ContractFixture ("fact", ".wav", () => Wave (Fmt (0x31, 1, 8000, 1625, 65, 0, 320), Fact (80), Data (65, 66, pad: null)));
		var (file, files) = fixture.Open (ReadEntry.Named (readName));
		using (file) {
			Assert.AreEqual (0.01, file.AudioProperties!.Duration.TotalSeconds, 0.0000001);
			file.Tag!.Title = "A title";

			var result = SaveEntry.PathOther.Save (file, fixture.SourcePath, files);

			Assert.IsTrue (result is { IsSuccess: true }, result?.Error);
		}

		var saved = files.ReadAllBytes (SaveEntry.PathOther.Destination (fixture.SourcePath));
		Assert.AreEqual (1, Bytes.Count (saved, Fact (80)));
		var (reread, _) = new ContractFixture ("saved", ".wav", () => saved).Open (ReadEntry.PathRead);
		using (reread)
			Assert.AreEqual (0.01, reread.AudioProperties!.Duration.TotalSeconds, 0.0000001);
	}

	// The formats of the space below: small blocks with a layout, and MP3 and G.722, which have none. The samples to a
	// block are the layouts': IMA (16 - 4) x 2 + 1 and, in stereo, one word each, 8 + 1; MS ADPCM (12 - 7) x 2 + 2. The
	// byte rates are the true ones, except MP3's of 0, as ffmpeg writes it, and a G.722 one of four times the true one.
	static readonly Codec[] SmallCodecs = [
		new ("ima", 0x11, 1, 5120, 16, 4, 25, 40),
		new ("ima stereo", 0x11, 2, 14222, 16, 4, 9, 113),
		new ("ms adpcm", 2, 1, 8000, 12, 4, 12, 64),
		new ("gsm", 0x31, 1, 1625, 65, 0, 320, 13),
		new ("mp3", 0x55, 1, 16000, 8, 0, 0, 128),
		new ("mp3, no byte rate", 0x55, 1, 0, 8, 0, 0, 0),
		new ("g722", 0x28F, 1, 4000, 1, 4, 0, 32),
		new ("g722, byte rate of four times", 0x28F, 1, 16000, 1, 4, 0, 128),
	];

	public static IEnumerable<object[]> SmallCodecRows () => SmallCodecs.Select (codec => new object[] { codec.Name });

	static string Exact (IMediaFile file) => $"{file.AudioProperties!.Duration.Ticks} ticks, {file.AudioProperties.Bitrate} kbps";

	static string ExactRead (byte[] bytes, ReadEntry entry)
	{
		var (file, _) = new ContractFixture ("small", ".wav", () => bytes).Open (entry);
		using (file)
			return Exact (file);
	}

	static readonly uint[] SmallCounts = [
		0, 1, 8, 9, 12, 24, 25, 26, 36, 50, 51, 75, 80, 319, 320, 321, 640, 641, 0x7FFFFFF0, uint.MaxValue];

	// Every small file: the bytes there around one and two blocks, size fields that agree, are 1, 2 or a block too large
	// or state no length, and counts around the blocks' and around the byte rate's time. For each, on both kinds of
	// object and every save entry: a read of the saved file on any entry reports the duration and bit rate the object
	// reported, to the tick; and the fact chunk keeps its bytes wherever the file with that count and a true size field
	// reports the same, which a read of just such a file says, not the save's own code.
	[TestMethod]
	[DynamicData (nameof (SmallCodecRows))]
	public void Save_SmallCompressedWavs_TimingIsKeptAndTheCountWhereverItCanBe (string codecName)
	{
		var codec = SmallCodecs.Single (candidate => candidate.Name == codecName);
		var align = codec.BlockAlign;
		int kept = 0, cleared = 0;
		var lengths = new[] { align / 2, align - 1, align, align + 1, align + 6, 2 * align - 1, 2 * align, 2 * align + 1 };
		foreach (var held in lengths.Where (length => length > 0).Distinct ()) {
			var byRate = codec.ByteRate == 0 ? 0 : (uint)((long)held * Codec.Rate / codec.ByteRate);
			foreach (var count in SmallCounts.Concat ([byRate, byRate + 1]).Distinct ()) {
				byte[] File (uint? declared, byte? pad) => Wave (codec.Fmt, Fact (count), Data (held, declared, pad));

				var trueSize = ExactRead (File (null, 0), ReadEntry.PathRead);
				foreach (var declared in new[] { (uint)held, (uint)held + 1, (uint)held + 2, (uint)(held + align), uint.MaxValue }.Distinct ()) {
					var bytes = File (declared, null);
					var name = $"{held} bytes, declared {declared}, count {count}";
					var before = ExactRead (bytes, ReadEntry.PathRead);
					var expectedFact = trueSize == before ? count : 0;
					_ = expectedFact == count ? kept++ : cleared++;
					var read = new HashSet<string> ();
					foreach (var readName in Reads) {
						foreach (var save in SaveEntry.All.Where (save => save.IsOn (typeof (TagLibSharp2.Riff.WavFile)))) {
							var fixture = new ContractFixture ("small", ".wav", () => bytes);
							var (file, files) = fixture.Open (ReadEntry.Named (readName));
							using (file) {
								Assert.AreEqual (before, Exact (file), $"{name}, {readName}");
								file.Tag!.Title = "A title";
								var result = save.Save (file, fixture.SourcePath, files);
								Assert.IsTrue (result is { IsSuccess: true }, $"{name}, {readName}, {save.Name}: {result?.Error}");
								Assert.AreEqual (before, Exact (file), $"{name}, {readName}, {save.Name}: the object after the save");
							}

							var saved = files.ReadAllBytes (save.Destination (fixture.SourcePath));
							// The entries mostly write the same bytes: read each file once.
							if (!read.Add (Convert.ToBase64String (saved)))
								continue;
							Assert.AreEqual (1, Bytes.Count (saved, Fact (expectedFact)), $"{name}, {readName}, {save.Name}: a fact of {expectedFact}");
							foreach (var entry in ReadEntry.All)
								Assert.AreEqual (before, ExactRead (saved, entry), $"{name}, {readName}, {save.Name}: a {entry.Name} read of the saved file");
						}
					}
				}
			}
		}

		Assert.IsTrue (kept > 0, "counts kept");
		// The size field changes no timing where the blocks give it, so there no count is ever cleared.
		Assert.AreEqual (codec.BlockSamples == 0, cleared > 0, $"{cleared} counts cleared");
	}

	static byte[] Mp3At32k (byte[][] facts) => Wave (
		[Fmt (0x55, 1, 32000, 16000, 1, 0), .. facts, Data (5760, 5761, pad: null)]);

	// MP3 at 32 kHz and 16000 bytes a second, 5760 bytes there of 5761 declared. The byte rate gives 5760 / 16000 =
	// 0.36 s at 128 kbps, and a count of 11520 gives 11520 / 32000 = 0.36 s, which 5760 bytes are 128 kbps of: the
	// count agrees with the timing, so a save leaves it. A count that does not is written as 0. A read takes the first
	// count that is not 0, so counts are cleared up to one that agrees, and no further. -1 is a chunk of 2 bytes.
	[TestMethod]
	[DataRow (new[] { 11520 }, new[] { 11520 })]
	[DataRow (new[] { 11521 }, new[] { 0 })]
	[DataRow (new[] { 11520, 9 }, new[] { 11520, 9 })]
	[DataRow (new[] { 9, 11520 }, new[] { 0, 11520 })]
	[DataRow (new[] { 9, 11520, 9 }, new[] { 0, 11520, 9 })]
	[DataRow (new[] { 0, 9, -1, 10 }, new[] { 0, 0, -1, 0 })]
	[DataRow (new[] { -1, 11520 }, new[] { -1, 11520 })]
	public void Save_Mp3WithADeclaredByteMissing_ClearsOnlyCountsThatWouldChangeTheTiming (int[] counts, int[] expected)
	{
		static byte[][] Facts (int[] counts) =>
			[.. counts.Select (count => count < 0 ? TestBuilders.Riff.Chunk ("fact", [1, 2]) : Fact ((uint)count))];

		foreach (var readName in Reads) {
			foreach (var save in SaveEntry.All.Where (save => save.IsOn (typeof (TagLibSharp2.Riff.WavFile)))) {
				var fixture = new ContractFixture ("mp3", ".wav", () => Mp3At32k (Facts (counts)));
				var (file, files) = fixture.Open (ReadEntry.Named (readName));
				using (file) {
					Assert.AreEqual ("3600000 ticks, 128 kbps", Exact (file));
					file.Tag!.Title = "A title";
					var result = save.Save (file, fixture.SourcePath, files);
					Assert.IsTrue (result is { IsSuccess: true }, result?.Error);
				}

				var saved = files.ReadAllBytes (save.Destination (fixture.SourcePath));
				Assert.AreEqual (1, Bytes.Count (saved, Facts (expected).SelectMany (chunk => chunk).ToArray ()), $"{readName}, {save.Name}");
				Assert.AreEqual (counts.Length, Bytes.Count (saved, "fact"u8.ToArray ()));
				foreach (var entry in ReadEntry.All)
					Assert.AreEqual ("3600000 ticks, 128 kbps", ExactRead (saved, entry), $"{readName}, {save.Name}, {entry.Name}");
			}
		}
	}

	// An AIFF-C form must hold one FVER chunk (AIFF-C draft 08/26/91). The shapes above are wrong in their sound's size
	// or padding and in nothing else, so each AIFF-C one opens with that chunk.
	[TestMethod]
	public void Shapes_EveryAifcForm_OpensWithItsFormatVersion ()
	{
		var forms = Shapes.Select (shape => (shape.Name, Bytes: shape.Build ()))
			.Where (shape => shape.Bytes.AsSpan (8, 4).SequenceEqual ("AIFC"u8)).ToList ();

		Assert.IsNotEmpty (forms);
		foreach (var (name, bytes) in forms)
			CollectionAssert.AreEqual (TestBuilders.Aiff.FormatVersionChunk (), bytes[12..24], name);
	}

	// Clearing the count of a long fact chunk costs one copy of the chunk, on the save that copies in pieces and on the
	// one that renders: what a save that clears allocates over the same save that keeps the count. The copy is the
	// save's own, so a second save of the object writes the same bytes.
	[TestMethod]
	[DataRow ("path")]
	[DataRow ("format-path")]
	public void Save_ClearingTheCountOfALongFactChunk_CopiesItOnce (string readName)
	{
		const int Length = 1 << 20;
		byte[] Body (uint count)
		{
			var body = new byte[Length];
			body.AsSpan ().Fill (0x5A);
			TestBuilders.Wav.FactPayload (count).CopyTo (body, 0);
			return TestBuilders.Riff.Chunk ("fact", body);
		}

		long Allocated (uint count, uint expected)
		{
			var bytes = Mp3At32k ([Body (count)]);
			var fixture = new ContractFixture ("mp3", ".wav", () => bytes);
			var (file, files) = fixture.Open (ReadEntry.Named (readName));
			using (file) {
				var wav = (TagLibSharp2.Riff.WavFile)file;
				var allocated = Bounds.LeastAllocated (() => Assert.IsTrue (wav.SaveToFile ("/out.wav", files).IsSuccess));
				Assert.AreEqual (1, Bytes.Count (files.ReadAllBytes ("/out.wav"), Body (expected)));
				return allocated;
			}
		}

		var extra = Allocated (9, 0) - Allocated (11520, 11520);

		Assert.IsTrue (extra < Length * 3 / 2, $"clearing the count allocated {extra} bytes more for a chunk of {Length}");
	}

	// One byte of two declared, at 24000 bytes a second and 47999 Hz with no block align, and a count of 2. The byte
	// gives 1 / 24000 s, 416.67 ticks, and the count 2 / 47999 s, 416.68: the same duration. The count's bit rate would
	// be 8 x 47999 / 2 = 191996 bits a second, 191 kbps where the header says 192, so the count is cleared.
	[TestMethod]
	public void Save_CountOfTheSameDurationAndAnotherBitrate_IsCleared ()
	{
		var fixture = new ContractFixture ("mp3", ".wav", () => Wave (Fmt (0x55, 1, 47999, 24000, 0, 0), Fact (2), Data (1, 2, pad: null)));
		Assert.AreEqual ("416 ticks, 191 kbps", ExactRead (Wave (Fmt (0x55, 1, 47999, 24000, 0, 0), Fact (2), Data (1)), ReadEntry.PathRead));

		foreach (var readName in Reads) {
			var (file, files) = fixture.Open (ReadEntry.Named (readName));
			using (file) {
				Assert.AreEqual ("416 ticks, 192 kbps", Exact (file));
				file.Tag!.Title = "A title";
				var result = SaveEntry.PathOther.Save (file, fixture.SourcePath, files);
				Assert.IsTrue (result is { IsSuccess: true }, result?.Error);
			}

			var saved = files.ReadAllBytes (SaveEntry.PathOther.Destination (fixture.SourcePath));
			Assert.AreEqual (1, Bytes.Count (saved, Fact (0)), readName);
			Assert.AreEqual ("416 ticks, 192 kbps", ExactRead (saved, ReadEntry.PathRead), readName);
		}
	}
}
