// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Mp4;
using TagLibSharp2.Tests.Kit.Builders;

namespace TagLibSharp2.Tests.Mp4;

/// <summary>
/// A save that writes back the values it read leaves the file byte for byte (docs/IMPLEMENTATION-GUIDE.md rule 5).
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Mp4")]
public sealed class Mp4NoOpAtomTests
{
	[TestMethod]
	public void DiscAndTempo_AssignedToThemselves_LeaveTheFileUnchanged ()
	{
		var original = Mp4LayoutBuilder.FfmpegDiscAndTempo (1, 2, 120);
		using var file = Mp4File.Read (original).File!;
		Assert.AreEqual (1u, file.DiscNumber);
		Assert.AreEqual (2u, file.TotalDiscs);
		Assert.AreEqual (120u, file.Tag!.BeatsPerMinute);

		file.DiscNumber = file.DiscNumber;
		file.TotalDiscs = file.TotalDiscs;
		file.Tag.BeatsPerMinute = file.Tag!.BeatsPerMinute;
		var written = file.Render (original).ToArray ();

		CollectionAssert.AreEqual (original, written);
	}
}
