// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Tests.Kit;
using static TagLibSharp2.Tests.Core.SkipPicturesFixtures;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// The skip-read property over every covered format: a skip read is the full read with its pictures cleared, or it
/// fails with the full read's error. No picture is loaded, no cover byte is rendered, and every other item is kept.
/// </summary>
[TestClass]
public sealed class SkipPicturesPropertyTests
{
	public static IEnumerable<object[]> MutationRows ()
	{
		foreach (var (fixture, (_, bytes)) in All) {
			foreach (var (mutation, _) in Mutations (fixture, bytes)) {
				foreach (var entry in Entries)
					yield return [fixture, mutation, entry];
			}
		}
	}

	public static IEnumerable<object[]> FixtureRows () => All.Keys.Select (fixture => new object[] { fixture });

	[TestMethod]
	[DynamicData (nameof (MutationRows))]
	public void SkipRead_IsTheFullReadWithoutPictures (string fixture, string mutation, string entry)
	{
		var (ext, original) = All[fixture];
		var bytes = Mutations (fixture, original).Single (m => m.Name == mutation).Bytes;
		var failure = Check (bytes, fixture + ext, entry, hiddenCoverRead: mutation == "identity");
		Assert.IsNull (failure, $"{fixture}/{mutation}/{entry}: {failure}");
	}

	public static IEnumerable<object[]> LargeCutRows ()
	{
		foreach (var (fixture, (_, bytes)) in Large) {
			foreach (var (mutation, _) in Mutations (fixture, bytes)) {
				if (mutation.StartsWith ("truncated", StringComparison.Ordinal))
					yield return [fixture, mutation];
			}
		}
	}

	/// <summary>
	/// A cover large enough to span pages, boxes or chunks, cut short: an Ogg packet then runs on into the last page
	/// the reader appends, which only a full read of the pages reproduces.
	/// </summary>
	[TestMethod]
	[DynamicData (nameof (LargeCutRows))]
	public void SkipRead_OfALargeCoverCutShort_IsTheFullReadWithoutPictures (string fixture, string mutation)
	{
		var (ext, original) = Large[fixture];
		var bytes = Mutations (fixture, original).Single (m => m.Name == mutation).Bytes;
		var failure = Check (bytes, fixture + ext, "stream");
		Assert.IsNull (failure, $"{fixture}/{mutation}: {failure}");
	}

	[TestMethod]
	[DynamicData (nameof (FixtureRows))]
	public void SkipRead_OfEveryTruncation_IsTheFullReadWithoutPictures (string fixture)
	{
		var (ext, bytes) = All[fixture];
		Hostile.EveryTruncation (bytes, data => Throw (Check (data, fixture + ext, "stream")), step: Math.Max (1, bytes.Length / 400));
	}

	[TestMethod]
	[DynamicData (nameof (FixtureRows))]
	public void SkipRead_OfEveryByteFlip_IsTheFullReadWithoutPictures (string fixture)
	{
		var (ext, bytes) = All[fixture];
		Hostile.ByteFlips (bytes, data => Throw (Check (data, fixture + ext, "stream")), length: Math.Min (bytes.Length, 512));
	}

	public static IEnumerable<object[]> AllocationRows ()
	{
		foreach (var (fixture, (_, bytes)) in Large) {
			// Read in full by design: a dropped value that is not a picture, and a cut descriptor.
			if (fixture is "asf-cut-descriptor" or "flac-mbp-not-base64" or "vorbis-mbp-not-base64")
				continue;
			foreach (var (mutation, _) in Mutations (fixture, bytes)) {
				if (mutation is not ("identity" or "mbp-lowercase-name" or "id3-unsync-flag"))
					continue;
				yield return [fixture, mutation, "path"];
				yield return [fixture, mutation, "stream"];
			}
		}
	}

	/// <summary>
	/// A skip read of a file with a 60,000-byte cover allocates at least half the cover less than a full read: it never
	/// copies the cover, even when a later rule (the format's Forget) would drop it. A read of bytes already in memory
	/// (ReadFromData, a stream that cannot seek) is the full read with its pictures dropped, so it is not measured here.
	/// </summary>
	[TestMethod]
	[DynamicData (nameof (AllocationRows))]
	public void SkipRead_DoesNotCopyTheCover (string fixture, string mutation, string entry)
	{
		var (ext, original) = Large[fixture];
		var bytes = Mutations (fixture, original).Single (m => m.Name == mutation).Bytes;
		MediaFileResult? full = null;
		MediaFileResult? skip = null;
		Read (bytes, fixture + ext, entry, skip: true);
		var fullBytes = Bounds.AllocatedBytes (() => full = Read (bytes, fixture + ext, entry, skip: false));
		var skipBytes = Bounds.AllocatedBytes (() => skip = Read (bytes, fixture + ext, entry, skip: true));

		if (!full!.IsSuccess || (full.Tag?.Pictures.Length is null or 0 && !RenderKeepsHiddenCover (fixture))) {
			// The mutation took the cover out of the full read's reach (a tag the reader no longer finds), so
			// there is nothing for a skip read to save; it must still read the same way.
			Assert.AreEqual (full.Error, skip!.Error, fixture + "/" + mutation);
			return;
		}

		Assert.IsTrue (skip!.IsSuccess, fixture + " " + skip.Error);
		Assert.AreEqual (0, skip.Tag?.Pictures.Length ?? 0, fixture);
		Assert.IsTrue (skipBytes + (LargeJpeg.Length / 2) < fullBytes,
			$"{fixture}/{mutation}/{entry}: skip allocated {skipBytes} bytes, full {fullBytes}, cover {LargeJpeg.Length}");
	}

	public static IEnumerable<object[]> RetentionRows ()
	{
		foreach (var fixture in Large.Keys) {
			foreach (var entry in Entries)
				yield return [fixture, entry];
		}
	}

	/// <summary>
	/// A skip read keeps no copy of the cover: no field of the file, public or not, holds any 64 bytes of it. A full
	/// read of the same file does, which shows the search reaches where a cover is kept.
	/// </summary>
	[TestMethod]
	[DynamicData (nameof (RetentionRows))]
	public void SkipRead_KeepsNoCopyOfTheCover (string fixture, string entry)
	{
		var (ext, bytes) = Large[fixture];
		var needle = LargeJpeg.AsSpan (LargeJpeg.Length / 2, 64).ToArray ();
		var skip = Read (bytes, fixture + ext, entry, skip: true);

		Assert.IsTrue (skip.IsSuccess, fixture + " " + skip.Error);
		Assert.IsNull (Retention.Find (skip.File, needle), $"{fixture}/{entry}: the skip read keeps the cover");
		if (FullReadPictures (fixture) > 0)
			Assert.IsNotNull (Retention.Find (Read (bytes, fixture + ext, entry, skip: false).File, needle), fixture + ": the full read keeps no cover to find");
	}

	[TestMethod]
	[DynamicData (nameof (FixtureRows))]
	public void Fixture_HoldsItsCover (string fixture)
	{
		var (ext, bytes) = All[fixture];
		var full = Read (bytes, fixture + ext, "stream", skip: false);
		Assert.IsTrue (full.IsSuccess, fixture + " " + full.Error);
		Assert.AreEqual (FullReadPictures (fixture), full.Tag!.Pictures.Length, fixture);
		if (fixture != "mp3-unsync")
			Assert.IsTrue (bytes.AsSpan ().IndexOf (Jpeg) >= 0 || bytes.AsSpan ().IndexOf ("METADATA_BLOCK_PICTURE"u8) >= 0 || fixture == "asf-cut-descriptor", fixture + " holds no cover bytes");
	}

	static (MediaFileResult Result, string? Threw) ReadOrThrown (byte[] bytes, string name, string entry, bool skip)
	{
		try {
			return (Read (bytes, name, entry, skip), null);
		} catch (Exception ex) when (ex is OverflowException or ArgumentException or IndexOutOfRangeException or InvalidOperationException) {
			return (null!, ex.GetType ().Name);
		}
	}

	// A render that throws on both reads is not a skip difference: DSF and DFF read from a stream keep no source to
	// read the sound from (#176). The exception type is what the two reads must agree on.
	static (byte[]? Bytes, string? Error) RenderOrError (object file, byte[] bytes)
	{
		try {
			return (Render (file, bytes), null);
		} catch (Exception ex) when (ex is System.Reflection.TargetInvocationException or InvalidOperationException or NotSupportedException or ArgumentException) {
			return (null, (ex.InnerException ?? ex).GetType ().Name);
		}
	}

	static bool InMemory (string entry) => entry is "data" or "noseek";

	static void Throw (string? failure)
	{
		if (failure is not null)
			throw new AssertFailedException (failure);
	}

	// Null when the property holds, otherwise what broke it. hiddenCoverRead: the file is one whose hidden cover a
	// full read does reach, so the skip render must leave it out.
	static string? Check (byte[] bytes, string name, string entry, bool hiddenCoverRead = false)
	{
		// A skip read of bytes in memory (ReadFromData, a stream that cannot seek) walks them as a stream read does,
		// so a stream read is its full read.
		var (full, fullThrew) = ReadOrThrown (bytes, name, InMemory (entry) ? "stream" : entry, skip: false);
		var (skip, skipThrew) = ReadOrThrown (bytes, name, entry, skip: true);
		if (fullThrew is not null || skipThrew is not null) {
			// A full read that throws is a reader bug outside the skip (listed as pre-existing); the skip read must
			// then throw the same exception, and must never throw on its own.
			return fullThrew == skipThrew ? null : $"threw differently: full [{fullThrew}] skip [{skipThrew}]";
		}

		if (!full.IsSuccess) {
			if (skip.IsSuccess)
				return "the skip read succeeded where the full read failed: " + full.Error;
			return skip.Error == full.Error ? null : $"errors differ: full [{full.Error}] skip [{skip.Error}]";
		}

		if (!skip.IsSuccess)
			return "the skip read failed where the full read succeeded: " + skip.Error;
		if (skip.Tag?.Pictures.Length > 0)
			return $"the skip read kept {skip.Tag.Pictures.Length} pictures";
		if (((IMediaFile)skip.File!).PicturesLoaded)
			return "PicturesLoaded is true";

		// Facts first: a render can change a file (an Opus render with no comment creates one).
		ClearPictures (full.File!);
		var expected = Facts.Of (full.File, withoutPictures: true);
		var actual = Facts.Of (skip.File, withoutPictures: true);
		if (expected != actual)
			return "facts differ " + Facts.FirstDifference (expected, actual);

		var skipRender = RenderOrError (skip.File!, bytes);

		if (skipRender.Bytes is null)
			return skipRender.Error is null || RenderOrError (full.File!, bytes).Error == skipRender.Error
				? null
				: "the skip render threw where the full render did not: " + skipRender.Error;
		var cleared = RenderOrError (full.File!, bytes);
		var hidden = RenderKeepsHiddenCover (name[..name.LastIndexOf ('.')]);
		if (hidden && hiddenCoverRead && skipRender.Bytes.AsSpan ().IndexOf (Jpeg) >= 0)
			return "the skip render holds the hidden cover";
		if (hidden && skipRender.Bytes.AsSpan ().IndexOf (Jpeg) < 0) {
			// The skip read left out a cover the full read keeps as a raw block, so the cleared full render is not the
			// oracle; a full read of the skip render is, and it must hold what the skip read holds.
			var reread = Read (skipRender.Bytes, name, "stream", skip: false);
			if (!reread.IsSuccess) {
				// A render that a full read cannot read back is a render defect when the cleared full render fails
				// the same way; the skip read is not the cause.
				var fullReread = cleared.Bytes is null ? null : Read (cleared.Bytes, name, "stream", skip: false);
				return fullReread is { IsSuccess: false } && fullReread.Error == reread.Error
					? null
					: "the skip render does not read back: " + reread.Error;
			}
			return reread.Tag?.Title == skip.Tag?.Title && reread.Tag?.Artist == skip.Tag?.Artist
				? null
				: $"the skip render reads back as [{reread.Tag?.Title}/{reread.Tag?.Artist}], the skip read as [{skip.Tag?.Title}/{skip.Tag?.Artist}]";
		}

		// The cleared full read is the oracle. Where it still holds the cover bytes, this reader did not see a
		// picture there (an APE tag that MP3 does not read, a tag hidden by trailing bytes, the Audible cover chunk,
		// which its render keeps), so neither read clears it.
		if (cleared.Error != skipRender.Error)
			return $"render threw differently: full [{cleared.Error}] skip [{skipRender.Error}]";
		if (cleared.Bytes is not null && !cleared.Bytes.AsSpan ().SequenceEqual (skipRender.Bytes))
			return $"render differs from the cleared full read: {cleared.Bytes.Length} vs {skipRender.Bytes.Length} bytes";
		return null;
	}
}
