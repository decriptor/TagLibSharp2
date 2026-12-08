// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Riff;
using TagLibSharp2.Tests.Core;

namespace TagLibSharp2.Tests.Riff;

/// <summary>
/// A WAV file written to a pipe has a data chunk of size 0xFFFFFFFF, its sound running to the end of the file:
/// ffmpeg writes it so, and ffprobe reads the duration of the samples present (#192). Every entry point reads that
/// duration and keeps those samples. On 28960fe7 a read of bytes in memory stopped at a chunk size past
/// <see cref="int.MaxValue"/> and lost the data chunk, while a stream read kept it.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Riff")]
public sealed class WavUnknownDataSizeTests
{
	// 8 kHz mono 8-bit: 8,000 bytes a second.
	const int SampleBytes = 16_000;

	// RIFF size, data size and the samples as a pipe writes them: 8 kHz mono 8-bit with no pad after the samples.
	internal static byte[] Piped (uint dataSize = uint.MaxValue, int sampleBytes = SampleBytes)
	{
		var samples = new byte[sampleBytes];
		for (var i = 0; i < sampleBytes; i++)
			samples[i] = (byte)(i * 7);

		return TestBuilders.Riff.FormDeclaring ("WAVE", uint.MaxValue,
			TestBuilders.Riff.Chunk ("fmt ", TestBuilders.Wav.FmtPayload (1, 1, 8000, 8)),
			TestBuilders.Riff.Chunk ("data", samples, dataSize, padByte: null));
	}

	public static IEnumerable<object[]> Rows () =>
		from size in new[] { uint.MaxValue, 0x8000_0000u }
		from entry in DurationUnknownTests.Entries
		select new object[] { size, entry };

	[TestMethod]
	[DynamicData (nameof (Rows))]
	public void Duration_IsTheSamplesPresent (uint dataSize, string entry)
	{
		var file = (WavFile)DurationUnknownTests.Open (Piped (dataSize), ".wav", entry);

		Assert.AreEqual (TimeSpan.FromSeconds (2), file.Properties.Duration, entry);
	}

	// A save keeps the samples, whichever read: the data chunk is written with the size of the samples present.
	[TestMethod]
	[DataRow ("format-path")]
	[DataRow ("path")]
	[DataRow ("async-path")]
	public void Save_KeepsTheSamples (string read)
	{
		var files = new MockFileSystem ();
		var original = Piped ();
		files.AddFile ("/in.wav", original);
		var file = read switch {
			"format-path" => WavFile.ReadFromFile ("/in.wav", files).File!,
			"path" => (WavFile)MediaFile.Read ("/in.wav", files).File!,
			_ => (WavFile)MediaFile.ReadAsync ("/in.wav", files).GetAwaiter ().GetResult ().File!,
		};
		file.InfoTag = new RiffInfoTag { Title = "Retitled" };

		var saved = file.SaveToFile ("/in.wav", files);

		Assert.IsTrue (saved.IsSuccess, saved.Error);
		Assert.IsTrue (RiffFile.TryParse (new BinaryData (files.ReadAllBytes ("/in.wav")), out var riff));
		var data = riff.GetChunk (WavFile.DataChunkId)!.Value;
		Assert.AreEqual ((uint)SampleBytes, data.DataSize);
		CollectionAssert.AreEqual (original.AsSpan (44).ToArray (), data.Data.ToArray ());
		Assert.AreEqual ("Retitled", WavFile.Read (files.ReadAllBytes ("/in.wav")).File!.InfoTag!.Title);
	}
}
