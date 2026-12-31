// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Tests.Aac;
using TagLibSharp2.Tests.Kit;

namespace TagLibSharp2.Tests.Id3;

/// <summary>
/// A v2.4 tag in front of a v2.3 tag whose frames alternate RVAD (defined only in v2.3, id3v2.4.0-changes, so it
/// is dropped on the way into v2.4) and an unknown frame (kept). The read keeps every other frame, in order, and
/// what it allocates grows with the frames, measured in bytes allocated and never by a clock
/// (<see cref="Bounds.AssertLinearAllocation"/>): a drop that copies the frames kept so far for each frame it drops
/// allocates four times as much for twice the frames.
/// </summary>
/// <remarks>
/// A drop that shifts the list in place (<c>RemoveAt</c> for each dropped frame) is quadratic too, but it allocates
/// nothing and calls nothing a test can count, so only a clock shows it, and this suite does not assert on time (#382).
/// </remarks>
[TestClass]
[DoNotParallelize]
[TestCategory ("Unit")]
[TestCategory ("Id3")]
public sealed class Id3StackConversionCostTests
{
	[TestMethod]
	public void MixedStack_DroppedAndKeptFrames_KeepsEveryOtherFrameInOrder ()
	{
		var outer = new Id3v2Tag (Id3v2Version.V24) { Title = "Outer" }.Render ().ToArray ();

		var result = MediaFile.ReadFromData (Stack (outer, AacTestBuilder.Mp3Frames (1), 2000), "x.mp3");

		Assert.IsTrue (result.IsSuccess, result.Error);
		var saved = ((TagLibSharp2.Mpeg.Mp3File)result.File!).Id3v2Tag!.Render ().ToArray ();
		Assert.AreEqual (0, Bytes.Count (saved, "RVAD"u8), "RVAD is not a v2.4 frame (id3v2.4.0-changes)");
		// 1000 unknown frames of one content byte, each 10 header bytes and the byte, back to back in the order read.
		var kept = new byte[1000 * 11];
		for (var i = 0; i < 1000; i++) {
			"XXXX"u8.CopyTo (kept.AsSpan (i * 11));
			kept[i * 11 + 7] = 1;
		}
		Assert.AreEqual (1, Bytes.Count (saved, kept), "the 1000 unknown frames, in order, with nothing between them");
	}

	[TestMethod]
	public void MixedStack_DroppedAndKeptFrames_ReadAllocationGrowsLinearly ()
	{
		var audio = AacTestBuilder.Mp3Frames (1);
		var outer = new Id3v2Tag (Id3v2Version.V24) { Title = "Outer" }.Render ().ToArray ();

		Bounds.AssertLinearAllocation (frames => Stack (outer, audio, frames), Read, 20_000, runs: 3);
	}

	static void Read (byte[] bytes)
	{
		var result = MediaFile.ReadFromData (bytes, "x.mp3");
		Assert.IsTrue (result.IsSuccess, result.Error);
		(result.File as IDisposable)?.Dispose ();
	}

	// v2.3 frame: 4-byte id, 4-byte size, 2 flag bytes, 1 content byte. Even slots are RVAD, odd slots are XXXX.
	static byte[] Stack (byte[] outer, byte[] audio, int frames)
	{
		var body = new byte[frames * 11];
		for (var i = 0; i < frames; i++) {
			var id = (i & 1) == 0 ? "RVAD" : "XXXX";
			var at = i * 11;
			body[at] = (byte)id[0];
			body[at + 1] = (byte)id[1];
			body[at + 2] = (byte)id[2];
			body[at + 3] = (byte)id[3];
			body[at + 7] = 1;
		}

		var header = TestBuilders.Id3v2.CreateHeader (3, (uint)body.Length);
		var file = new byte[outer.Length + header.Length + body.Length + audio.Length];
		outer.CopyTo (file, 0);
		header.CopyTo (file, outer.Length);
		body.CopyTo (file, outer.Length + header.Length);
		audio.CopyTo (file, file.Length - audio.Length);
		return file;
	}
}
