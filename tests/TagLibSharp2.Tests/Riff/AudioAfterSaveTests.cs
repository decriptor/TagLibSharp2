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
}
