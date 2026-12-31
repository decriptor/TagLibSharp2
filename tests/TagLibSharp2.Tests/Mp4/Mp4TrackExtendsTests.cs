// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Mp4;
using TagLibSharp2.Tests.Kit;
using TagLibSharp2.Tests.Kit.Builders;

namespace TagLibSharp2.Tests.Mp4;

/// <summary>
/// A track has exactly one trex in the mvex (ISO/IEC 14496-12 §8.8.3). In a file that holds two for one track, the
/// first gives the default sample duration and size, as ffprobe 9.1 reads it (#402). The durations here are the ones
/// ffprobe 9.1 reports for these bytes (<c>-show_entries format=duration</c>): 1.000000 for the rows whose first
/// trex of track 1 says 960 ticks, and 2.500000 for the rows whose first says 2,400. MediaInfo 26.12 reads the last
/// trex, and ExifTool 13.71 reads no fragments (0 s).
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Mp4")]
public class Mp4TrackExtendsTests
{
	/// <summary>
	/// A fragmented file of one audio track (ID 1) at 48,000 Hz with no samples and no duration in moov, an mvex of
	/// <paramref name="trex"/> in that order, and one fragment of 50 samples whose duration and size only a trex gives.
	/// </summary>
	internal static byte[] Audio (params (uint TrackId, uint Duration, uint Size)[] trex) =>
		Mp4LayoutBuilder.Movie (48000, 0, [
			Mp4LayoutBuilder.Track (1, "soun", 48000, 0, 0,
				TestBuilders.Mp4.CreateAudioSampleEntry ("mp4a", 48000, 2, []),
				[TestBuilders.Mp4.CreateTimeToSampleBox (), TestBuilders.Mp4.CreateSampleSizeBox (0), .. Mp4LayoutBuilder.NoChunks ()]),
		], 0, TestBuilders.Mp4.CreateContainerBox ("mvex", [.. trex.Select (t => Mp4LayoutBuilder.Trex (t.TrackId, t.Duration, t.Size))]),
		[Mp4LayoutBuilder.Fragment (1, 1, 50), TestBuilders.Mp4.CreateBox ("mdat", new byte[15000])]);

	// 50 samples of 960 ticks and 100 bytes: 1 s and 5,000 bytes, 40 kbps.
	// 50 samples of 2,400 ticks and 300 bytes: 2.5 s and 15,000 bytes, 48 kbps.
	public static IEnumerable<object[]> TrexOrders => [
		[new (uint, uint, uint)[] { (1, 960, 100), (1, 2400, 300) }, 1.0, 40],
		[new (uint, uint, uint)[] { (1, 2400, 300), (1, 960, 100) }, 2.5, 48],
		// A trex for another track between the two, and in front of them, changes nothing.
		[new (uint, uint, uint)[] { (1, 960, 100), (2, 4800, 150), (1, 2400, 300) }, 1.0, 40],
		[new (uint, uint, uint)[] { (2, 4800, 150), (1, 2400, 300), (2, 480, 50), (1, 960, 100) }, 2.5, 48],
		// One trex, as the standard has it.
		[new (uint, uint, uint)[] { (1, 960, 100) }, 1.0, 40],
		[new (uint, uint, uint)[] { (1, 2400, 300) }, 2.5, 48],
	];

	[TestMethod]
	[DynamicData (nameof (TrexOrders))]
	public void Read_TwoTrexForTheAudioTrack_TheFirstGivesTheDefaults ((uint, uint, uint)[] trex, double seconds, int kbps)
	{
		var data = Audio (trex);
		var path = Path.Combine (Path.GetTempPath (), $"{Guid.NewGuid ():N}.mp4");
		File.WriteAllBytes (path, data);
		try {
			using var stream = new MemoryStream (data);
			var fromStream = MediaFile.Read (stream, "x.mp4");
			var fromPath = MediaFile.Read (path);
			try {
				AudioProperties[] read = [
					Mp4File.Read (data).File!.Properties,
					((Mp4File)fromStream.File!).Properties,
					((Mp4File)fromPath.File!).Properties,
				];
				foreach (var properties in read) {
					Assert.AreEqual (TimeSpan.FromSeconds (seconds), properties.Duration);
					Assert.AreEqual (kbps, properties.Bitrate);
				}
			} finally {
				(fromStream.File as IDisposable)?.Dispose ();
				(fromPath.File as IDisposable)?.Dispose ();
			}
		} finally {
			File.Delete (path);
		}
	}
}
