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

	// Whether the count times the file, stated here apart from the library. With a block layout: when it is past the
	// blocks before the last one there and within the blocks there (the part blocks of these rows, one stray byte,
	// hold nothing); the size field plays no part. With none: when it is not 0 and no declared byte is missing.
	static bool Stands (Codec codec, Sizes sizes, uint count)
	{
		var held = sizes.Held (codec);
		if (codec.BlockSamples == 0)
			return count > 0 && (sizes.Declared (codec) ?? held) <= held;

		long blocks = held / codec.BlockAlign;
		return count > (blocks - 1) * codec.BlockSamples && count <= blocks * codec.BlockSamples;
	}

	// The duration and bit rate: the count over the sample rate, and the header's byte rate, which every count that
	// stands in these rows is within a block of; with no byte rate (MP3), the bytes over the count's time. Without a
	// count, the bytes over the byte rate, or nothing.
	static string Timing (Codec codec, Sizes sizes, uint count)
	{
		var held = sizes.Held (codec);
		if (!Stands (codec, sizes, count))
			return Describe (codec.ByteRate == 0 ? TimeSpan.Zero : TimeSpan.FromSeconds ((double)held / codec.ByteRate), codec.HeaderKbps);

		var seconds = (double)count / Codec.Rate;
		return Describe (TimeSpan.FromSeconds (seconds), codec.ByteRate == 0 ? (int)Math.Truncate (held * 8 / seconds / 1000) : codec.HeaderKbps);
	}

	// To the microsecond: the library's duration is the same quotient, rounded by its own rule.
	static string Describe (TimeSpan duration, int kbps) => $"{duration.TotalSeconds:F6} s, {kbps} kbps";

	// The count the saved file states. A save writes the data chunk at the size held. Where the count did not time the
	// file read and would time the saved one, it is written as 0: only with no block layout, a count, and declared
	// bytes missing. Everywhere else the chunk keeps its bytes.
	static uint Saved (Codec codec, Sizes sizes, uint count) =>
		codec.BlockSamples == 0 && !Stands (codec, sizes, count) ? 0 : count;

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
	public void Save_CompressedWav_KeepsTheCountUnlessItWouldNewlyTimeTheFile (string codecName, string sizesName, string countName, string saveName, string readName)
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
}
