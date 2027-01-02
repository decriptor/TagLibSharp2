// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Aiff;
using TagLibSharp2.Core;
using TagLibSharp2.Tests.Kit;

namespace TagLibSharp2.Tests.Aiff;

/// <summary>
/// A real AIFF file read against what other readers report for it. The file is a TagLib# test sample
/// (<see cref="Corpus"/>), used as an input only; without it the test is inconclusive.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Aiff")]
public sealed class AiffRealFileTests
{
	// sample.aif: 88,204 sample frames at 44,100 Hz, which is 2.0000907 s, 20,000,907 whole ticks of 100 ns.
	// ExifTool 13.71: NumChannels 1, NumSampleFrames 88204, SampleSize 16, SampleRate 44100. ffprobe 9.1: pcm_s16be,
	// duration 2.000091, bit_rate 705600, which the whole-number property holds as 705 or 706.
	[TestMethod]
	[DataRow (false)]
	[DataRow (true)]
	public void Read_SampleAif_ReportsWhatTheReadersReport (bool fromPath)
	{
		var path = Corpus.Sample ("taglib-samples/sample.aif");
		var file = fromPath ? MediaFile.Read (path).GetFileAs<AiffFile> ()! : AiffFile.Read (File.ReadAllBytes (path)).File!;

		var audio = file.Properties!;
		Assert.AreEqual (88204u, audio.SampleFrames);
		Assert.AreEqual (TimeSpan.FromTicks (20_000_907), audio.Duration);
		Assert.AreEqual (44100, audio.SampleRate);
		Assert.AreEqual (1, audio.Channels);
		Assert.AreEqual (16, audio.BitsPerSample);
		Assert.IsTrue (audio.Bitrate is 705 or 706, $"{audio.Bitrate} kb/s");
	}
}
