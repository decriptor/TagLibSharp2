// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Ogg;
using TagLibSharp2.Tests.Aac;

using MpegPsTestBuilder = TagLibSharp2.Tests.Mpeg.MpegPsTestBuilder;

namespace TagLibSharp2.Tests.Kit;

/// <summary>
/// A stream read that resyncs (scans forward for the next frame, page, pack or element after bytes that are not one)
/// reads a bounded multiple of the file, however often a hostile file makes it resync: a junk byte before every unit,
/// or a run of near-miss start codes. The Matroska case is in MatroskaFillerTests.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public class StreamResyncReadTests
{
	// Each hostile body, built to about `size` bytes, with the extension it is read under.
	static readonly Dictionary<string, (string Extension, Func<int, byte[]> Build)> Bodies = new () {
		// An ADTS frame, then one junk byte, repeated: every frame after the first is found by a resync.
		["aac junk between frames"] = (".aac", size => Repeat ([.. AacTestBuilder.Adts (1), 0x00], size)),
		// MPEG audio frames with a junk byte after each.
		["mp3 junk between frames"] = (".mp3", size => Repeat ([.. AacTestBuilder.Mp3Frames (1), 0x00], size)),
		// A program stream, then start codes with an ID that begins no pack.
		["mpeg-ps near-miss start codes"] = (".mpg", size => [.. MpegPsTestBuilder.ProgramStream (new MpegPsTestBuilder.Options { VideoFrames = 1, AudioFrames = 0, AudioKind = MpegPsTestBuilder.Audio.None }), .. Repeat ([0x00, 0x00, 0x01, 0x00], size)]),
		// An Ogg Vorbis file, then a junk byte and an audio page, repeated.
		["ogg junk between pages"] = (".ogg", size => [.. TestBuilders.Ogg.CreateMinimalFile (), .. Repeat ([0x00, .. TestBuilders.Ogg.CreatePage (new byte[4], 9, OggPageFlags.None, granulePosition: 1)], size)]),
	};

	static byte[] Repeat (byte[] unit, int size) =>
		Enumerable.Range (0, Math.Max (1, size / unit.Length)).SelectMany (_ => unit).ToArray ();

	static readonly int[] Sizes = [10_000, 100_000, 1_000_000];
	static readonly bool[] Skips = [false, true];

	public static IEnumerable<object[]> Cases =>
		from body in Bodies.Keys
		from size in Sizes
		from skip in Skips
		select new object[] { body, size, skip };

	[TestMethod]
	[DynamicData (nameof (Cases))]
	public void StreamRead_ReadsABoundedMultipleOfTheFile (string body, int size, bool skipPictures)
	{
		var (extension, build) = Bodies[body];
		var file = build (size);
		using var counting = new CountingStream (new MemoryStream (file, writable: false));

		_ = MediaFile.Read (counting, new MediaReadOptions { SkipPictures = skipPictures }, "a" + extension);

		Console.WriteLine ($"{body} {file.Length}: {(double)counting.BytesRead / file.Length:F1}x");
		Assert.IsLessThanOrEqualTo (16L * file.Length, counting.BytesRead, $"{counting.BytesRead} bytes read for {file.Length}");
	}
}
