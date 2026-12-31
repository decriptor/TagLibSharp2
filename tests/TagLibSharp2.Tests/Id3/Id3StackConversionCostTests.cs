// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Tests.Aac;
using TagLibSharp2.Tests.Kit;

namespace TagLibSharp2.Tests.Id3;

/// <summary>
/// A v2.4 tag in front of a v2.3 tag whose frames alternate RVAD (defined only in v2.3, id3v2.4.0-changes, so it
/// is dropped on the way into v2.4) and an unknown frame (kept). Dropping every other frame of a list by removing
/// it in place is quadratic. The list shift neither allocates nor has a count to observe, so this compares times
/// (<see cref="Bounds.AssertTimeGrowsSubquadratically"/>).
/// </summary>
[TestClass]
[DoNotParallelize]
[TestCategory ("Unit")]
[TestCategory ("Id3")]
public sealed class Id3StackConversionCostTests
{
	[TestMethod]
	public void MixedStack_DroppedAndKeptFrames_ReadTimeGrowsLinearly ()
	{
		var audio = AacTestBuilder.Mp3Frames (1);
		var outer = new Id3v2Tag (Id3v2Version.V24) { Title = "Outer" }.Render ().ToArray ();

		Bounds.AssertTimeGrowsSubquadratically (frames => Stack (outer, audio, frames), Read, 20_000);
	}

	// What the read allocates grows with the frames, in bytes allocated (Bounds.AssertLinearAllocation): a drop that
	// copies the frames kept so far for each frame it drops allocates four times as much for twice the frames. A drop
	// that shifts the list in place allocates nothing, so the time test above is the one that shows that.
	[TestMethod]
	public void MixedStack_DroppedAndKeptFrames_ReadAllocationGrowsLinearly ()
	{
		var audio = AacTestBuilder.Mp3Frames (1);
		var outer = new Id3v2Tag (Id3v2Version.V24) { Title = "Outer" }.Render ().ToArray ();

		Bounds.AssertLinearAllocation (frames => Stack (outer, audio, frames), Read, 20_000, runs: 3);
	}

	// The read keeps every other frame, in order. Each frame's content is its position in the v2.3 tag as a 16-bit
	// big-endian integer, so every kept frame differs from every other: frames out of order, one written twice or one
	// missing all show. The merged tag is v2.4 (id3v2.4.0-structure §4): a frame is its ID, a syncsafe size (2 is
	// 00 00 00 02), two flag bytes and the content.
	[TestMethod]
	public void MixedStack_DroppedAndKeptFrames_KeepsEveryOtherFrameInOrder ()
	{
		var outer = new Id3v2Tag (Id3v2Version.V24) { Title = "Outer" }.Render ().ToArray ();

		var result = MediaFile.ReadFromData (NumberedStack (outer, AacTestBuilder.Mp3Frames (1), 2000), "x.mp3");

		Assert.IsTrue (result.IsSuccess, result.Error);
		var saved = ((TagLibSharp2.Mpeg.Mp3File)result.File!).Id3v2Tag!.Render ().ToArray ();
		Assert.AreEqual (4, saved[3], "the merged tag has the first tag's version");
		var frames = Id3v2.Id3v2WrittenEncodingTests.WrittenFrames (saved);
		// The odd positions, 1 to 1999, are the unknown frames: 1000 of them, each with its own position.
		var others = frames.Where (f => f.Id != "TIT2").ToList ();
		Assert.IsTrue (others.All (f => f.Id == "XXXX" && f.Body.Length == 2), string.Join (" ", others.Select (f => f.Id).Distinct ()));
		CollectionAssert.AreEqual (
			Enumerable.Range (0, 1000).Select (k => 2 * k + 1).ToList (),
			others.Select (f => (f.Body[0] << 8) | f.Body[1]).ToList ());
		// The outer tag's title is the one other frame: no RVAD (it is not a v2.4 frame, id3v2.4.0-changes).
		var title = frames.Single (f => f.Id == "TIT2").Body;
		// ASCII text is the same bytes in ISO-8859-1 (encoding 0) and UTF-8 (encoding 3), the two a v2.4 tag may use.
		Assert.IsTrue (title[0] is 0 or 3, $"TIT2 encoding {title[0]}");
		Assert.AreEqual ("Outer", System.Text.Encoding.ASCII.GetString (title, 1, title.Length - 1));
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

	// v2.3 frames (ID3v2.3.0 §3.3): a 4-byte ID, a 4-byte big-endian size, 2 flag bytes and the content. Even positions
	// are RVAD (§4.12): 03 (both channels are increments), 10 (16 bits a field), then the right and left volume changes
	// and the two peaks, 10 bytes. Odd positions are XXXX, an experimental ID (§4), with 2 bytes. Each frame holds its
	// position as a 16-bit big-endian integer, in the RVAD's right change or as the XXXX's content.
	static byte[] NumberedStack (byte[] outer, byte[] audio, int frames)
	{
		var body = new List<byte> (frames * 16);
		for (var i = 0; i < frames; i++) {
			if ((i & 1) == 0)
				body.AddRange ([.. "RVAD"u8, 0, 0, 0, 10, 0, 0, 0x03, 0x10, (byte)(i >> 8), (byte)i, 0, 0, 0, 0, 0, 0]);
			else
				body.AddRange ([.. "XXXX"u8, 0, 0, 0, 2, 0, 0, (byte)(i >> 8), (byte)i]);
		}

		return [.. outer, .. TestBuilders.Id3v2.CreateHeader (3, (uint)body.Count), .. body, .. audio];
	}
}
