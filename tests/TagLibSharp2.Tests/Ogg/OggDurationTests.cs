// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Ogg;
using TagLibSharp2.Tests.Core;

namespace TagLibSharp2.Tests.Ogg;

/// <summary>
/// The duration of an Ogg stream is its last granule position (RFC 3533 §6) in the codec's units, read the same way
/// on every entry point.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Ogg")]
public sealed class OggDurationTests
{
	// Every entry point, with and without SkipPictures (DurationUnknownTests.Entries).
	public static IEnumerable<object[]> EntryRows () => DurationUnknownTests.EntryRows ();

	// ffmpeg writes STREAMINFO total samples = 0 into Ogg FLAC, which RFC 9639 §8.2 calls unknown; the granule
	// position carries the length. A 2-second ffmpeg file reads 2.0 s in ffprobe, MediaInfo and mutagen (#184).
	[TestMethod]
	[DynamicData (nameof (EntryRows))]
	public void OggFlacWithoutATotal_TakesTheDurationFromTheGranule (string entry)
	{
		var file = DurationUnknownTests.Open (OggFlacWithoutATotal (granule: 88_200), ".oga", entry);

		var flac = (OggFlacFile)file;
		Assert.AreEqual (TimeSpan.FromSeconds (2), flac.Properties.Duration, entry);
		Assert.AreEqual (44_100, flac.Properties.SampleRate, entry);
		Assert.AreEqual (2, flac.Properties.Channels, entry);
		Assert.AreEqual (16, flac.Properties.BitsPerSample, entry);
		Assert.AreEqual (0UL, flac.TotalSamples, entry);
	}

	// No total and no granule: the duration is unknown, the other properties are still STREAMINFO's (#184).
	[TestMethod]
	[DynamicData (nameof (EntryRows))]
	public void OggFlacWithoutATotalOrAGranule_KeepsItsOtherProperties (string entry)
	{
		var bytes = OggFlacWithoutATotal (granule: 0);

		var flac = (OggFlacFile)DurationUnknownTests.Open (bytes, ".oga", entry);

		Assert.AreEqual (TimeSpan.Zero, flac.Properties.Duration, entry);
		Assert.AreEqual (44_100, flac.Properties.SampleRate, entry);
		Assert.AreEqual (2, flac.Properties.Channels, entry);
		Assert.AreEqual (16, flac.Properties.BitsPerSample, entry);
	}

	// A STREAMINFO total wins over the granule.
	[TestMethod]
	[DynamicData (nameof (EntryRows))]
	public void OggFlacWithATotal_TakesTheDurationFromStreamInfo (string entry)
	{
		byte[] bytes = [.. TestBuilders.OggFlac.CreateMinimal (), .. DurationUnknownTests.LastPage (88_200)];

		var flac = (OggFlacFile)DurationUnknownTests.Open (bytes, ".oga", entry);

		Assert.AreEqual (TimeSpan.FromSeconds (1), flac.Properties.Duration, entry);
	}

	// The Ogg FLAC identification packet holds STREAMINFO after 0x7F "FLAC", the mapping version, the header count
	// and "fLaC" (13 bytes) and the block header (4): total samples' low 32 bits are 14 bytes into it. The page CRC
	// is not checked by these reads.
	internal static byte[] OggFlacWithoutATotal (ulong granule)
	{
		var bytes = TestBuilders.OggFlac.CreateMinimal ();
		var streamInfo = bytes.AsSpan ().IndexOf ("fLaC"u8) + 8;
		BinaryPrimitives.WriteUInt32BigEndian (bytes.AsSpan (streamInfo + 14), 0);
		return [.. bytes, .. DurationUnknownTests.LastPage (granule)];
	}
}
