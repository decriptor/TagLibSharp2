// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Text;
using TagLibSharp2.Core;
using TagLibSharp2.Mp4;

namespace TagLibSharp2.Tests.Mp4;

/// <summary>
/// Tests graceful handling of malformed MP4 input.
/// </summary>
[TestClass]
public class Mp4MalformedInputTests
{
	/// <summary>
	/// A version 1 mvhd holds a 64-bit duration. With timescale 1 it is past TimeSpan.MaxValue (ISO 14496-12 §8.2.2).
	/// </summary>
	internal static byte[] FileWithHugeMovieDuration () => FileWithHugeMovieDuration (1);

	/// <summary>A version 1 mvhd whose duration is all 1s at <paramref name="timescale"/>.</summary>
	internal static byte[] FileWithHugeMovieDuration (uint timescale)
	{
		var mvhd = new BinaryDataBuilder ();
		mvhd.AddUInt32BE (0x01000000);
		mvhd.AddUInt64BE (0);
		mvhd.AddUInt64BE (0);
		mvhd.AddUInt32BE (timescale);
		mvhd.AddUInt64BE (ulong.MaxValue);
		mvhd.AddUInt32BE (0x00010000);
		mvhd.AddUInt16BE (0x0100);
		mvhd.AddZeros (10 + 36 + 24);
		mvhd.AddUInt32BE (2);

		var data = Mp4ChapterTestBuilder.Build (new ());
		var moov = Mp4ChapterTestBuilder.Moov (data);
		var children = moov.Children
			.Select (c => c.Type == "mvhd" ? Mp4TestBuilder.CreateBox ("mvhd", mvhd.ToArray ()) : c.Render ().ToArray ())
			.ToArray ();
		return [.. Mp4TestBuilder.CreateFtypBox (), .. Mp4TestBuilder.CreateMoovBox (children)];
	}

	// A duration TimeSpan cannot hold is unknown, not TimeSpan.MaxValue (#181; #175 saturated).
	[TestMethod]
	public void Read_MovieDurationPastTimeSpan_TakesTheTrackDuration ()
	{
		// mdhd is preferred over mvhd (#307); the huge mvhd does not throw.
		var data = FileWithHugeMovieDuration ();
		var result = Mp4File.Read (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (TimeSpan.FromSeconds (10), result.File!.Duration);
	}

	[TestMethod]
	public void Read_MovieAndMediaDurationPastTimeSpan_IsUnknown ()
	{
		// When mdhd also has an unknown/unrepresentable duration, the duration is zero.
		var mdhd = new BinaryDataBuilder ();
		mdhd.Add ((byte)1);
		mdhd.AddZeros (3 + 16);
		mdhd.AddUInt32BE (1);
		mdhd.AddUInt64BE (ulong.MaxValue - 1);
		mdhd.AddZeros (4);

		var data = FileWithHugeMovieDuration ();
		var moov = Mp4ChapterTestBuilder.Moov (data);
		var children = moov.Children.Select (c => {
			if (c.Type != "trak")
				return c.Render ().ToArray ();
			var trakChildren = c.Children.Select (tc => {
				if (tc.Type != "mdia")
					return tc.Render ().ToArray ();
				var mdiaChildren = tc.Children.Select (mc =>
					mc.Type == "mdhd" ? Mp4TestBuilder.CreateBox ("mdhd", mdhd.ToArray ()) : mc.Render ().ToArray ()).ToArray ();
				return Mp4TestBuilder.CreateBox ("mdia", [.. mdiaChildren.SelectMany (b => b)]);
			}).ToArray ();
			return Mp4TestBuilder.CreateBox ("trak", [.. trakChildren.SelectMany (b => b)]);
		}).ToArray ();
		byte[] hugeBoth = [.. Mp4TestBuilder.CreateFtypBox (), .. Mp4TestBuilder.CreateMoovBox (children)];

		var result = Mp4File.Read (hugeBoth);
		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (TimeSpan.Zero, result.File!.Duration);
	}
}
