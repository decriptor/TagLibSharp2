// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;

namespace TagLibSharp2.Tests.Core;

[TestClass]
[TestCategory ("Unit")]
public class VideoPropertiesTests
{
	[TestMethod]
	[DataRow (0, "320x240, 01:05, H.264")]
	[DataRow (90, "320x240, 01:05, rotated 90°, H.264")]
	[DataRow (315, "320x240, 01:05, rotated 315°, H.264")]
	public void ToString_NamesTheRotation_WhenThereIsOne (int rotation, string expected)
	{
		var video = new VideoProperties (TimeSpan.FromSeconds (65), 320, 240, 0, 0, "H.264") { Rotation = rotation };

		Assert.AreEqual (expected, video.ToString ());
	}

	[TestMethod]
	public void Rotation_TakesPartInEquality ()
	{
		var upright = new VideoProperties (TimeSpan.Zero, 320, 240, 0, 0);

		Assert.AreNotEqual (upright, upright with { Rotation = 90 });
		Assert.AreEqual (upright with { Rotation = 90 }, upright with { Rotation = 90 });
	}
}
