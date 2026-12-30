// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Core;
using TagLibSharp2.Ogg;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// A bit rate worked out from a file's size over its duration, or from its sample rate, bits and channels, is a real
/// number cast to <c>int</c>; one too large to report read as 2,147,483,647 where the cast saturates (net9.0 and later)
/// and wrapped on older runtimes (#198). It is now 0, as #194's rule reads any rate too large to report. The tests
/// assert 0, which no cast gives, so they fail before the fix on every platform.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class BitRatePastIntTests
{
	// Six megabytes of bytes that are no Ogg page, between the header pages and the page the duration comes from.
	const int Filler = 6 * 1024 * 1024;

	// The review's opus-1sample-big.opus: its last granule is one sample past the pre-skip, so the duration is one
	// 48 kHz sample (20.8 µs) and six megabytes over it is 2.4e9 kbps.
	static byte[] OpusOneSample ()
	{
		var headers = TestBuilders.Opus.CreateMinimalFile ();
		var page = OggPageHelper.BuildOggPage ([[0xFC, 0xFF, 0xFE]], OggPageFlags.EndOfStream, 312 + 1, 1, 2);
		return [.. headers, .. new byte[Filler], .. page];
	}

	public static IEnumerable<object[]> EntryRows () => DurationUnknownTests.Entries.Select (entry => new object[] { entry });

	[TestMethod]
	[DynamicData (nameof (EntryRows))]
	public void OpusOneSampleInSixMegabytes_HasNoBitRate (string entry)
	{
		var file = (IMediaFile)DurationUnknownTests.Open (OpusOneSample (), ".opus", entry);

		Assert.AreEqual (TimeSpan.FromTicks (208), file.AudioProperties!.Duration, entry);
		Assert.AreEqual (0, file.AudioProperties.Bitrate, entry);
	}

	// The public factories' sites: a file size over a one-sample duration (Opus, FLAC), and a DSD rate times channels
	// past an int.
	[TestMethod]
	public void FromOpus_BitRatePastInt_IsZero () =>
		Assert.AreEqual (0, AudioProperties.FromOpus (312 + 1, 312, 48_000, 2, Filler).Bitrate);

	[TestMethod]
	public void FromFlac_BitRatePastInt_IsZero () =>
		Assert.AreEqual (0, AudioProperties.FromFlac (1, 44_100, 16, 2, Filler).Bitrate);

	[TestMethod]
	public void FromDsf_BitRatePastInt_IsZero () =>
		Assert.AreEqual (0, AudioProperties.FromDsf (TimeSpan.FromSeconds (1), int.MaxValue, int.MaxValue).Bitrate);

	[TestMethod]
	public void FromDff_BitRatePastInt_IsZero () =>
		Assert.AreEqual (0, AudioProperties.FromDff (TimeSpan.FromSeconds (1), int.MaxValue, int.MaxValue).Bitrate);

	// The same factories within range keep their bit rate.
	[TestMethod]
	public void InRange_BitRatesAreKept ()
	{
		// One second, a tenth of the 154,977 bytes ffprobe lists for 10 s of ffmpeg's 44.1 kHz 16-bit stereo FLAC (#321).
		Assert.AreEqual (123, AudioProperties.FromFlac (44_100, 44_100, 16, 2, 15_498).Bitrate);
		Assert.AreEqual (5644, AudioProperties.FromDsf (TimeSpan.FromSeconds (1), 2_822_400, 2).Bitrate);
		Assert.AreEqual (5644, AudioProperties.FromDff (TimeSpan.FromSeconds (1), 2_822_400, 2).Bitrate);
	}

	// The sweep's twin: Matroska's SamplingFrequency is a float and its Channels an unsigned integer, cast to int
	// unguarded. A frequency of 1e20 Hz and 2^40 channels read as 0, not as a saturated or wrapped int.
	[TestMethod]
	[DynamicData (nameof (EntryRows))]
	public void MatroskaRateAndChannelsPastInt_AreZero (string entry)
	{
		byte[] channels = [0, 0, 1, 0, 0, 0, 0, 0];
		var audio = TestBuilders.Matroska.Master (0xE1, [
			.. TestBuilders.Matroska.Element (0xB5, TestBuilders.Matroska.FloatData4 (1e20f)),
			.. TestBuilders.Matroska.Element (0x9F, channels)]);
		var entry1 = TestBuilders.Matroska.Master (0xAE, [
			.. TestBuilders.Matroska.Element (0xD7, new byte[] { 1 }),
			.. TestBuilders.Matroska.Element (0x83, new byte[] { 2 }),
			.. audio]);
		var mkv = TestBuilders.Matroska.Document (TestBuilders.Matroska.Master (0x18538067,
			TestBuilders.Matroska.Master (0x1549A966, TestBuilders.Matroska.Element (0x4489, TestBuilders.Matroska.FloatData4 (1000f))),
			TestBuilders.Matroska.Master (0x1654AE6B, entry1)));

		var file = (IMediaFile)DurationUnknownTests.Open (mkv, ".mkv", entry);

		Assert.AreEqual (0, file.AudioProperties!.SampleRate, entry);
		Assert.AreEqual (0, file.AudioProperties.Channels, entry);
	}

	// The rule's edges on a real number of bits per second.
	[TestMethod]
	[DataRow (128_000.0, 128)]
	[DataRow (2_147_483_647_999.0, int.MaxValue)]
	[DataRow (2_147_483_648_000.0, 0)]
	[DataRow (-1_000.0, 0)]
	[DataRow (double.NaN, 0)]
	[DataRow (double.PositiveInfinity, 0)]
	public void KbpsOfRealBitsPerSecond (double bits, int expected) => Assert.AreEqual (expected, Rates.Kbps (bits));
}
