// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Ogg;

namespace TagLibSharp2.Tests.Ogg;

/// <summary>
/// <see cref="OggWindow.DurationGranule"/> scans the header pages and the last page as one run of pages (#175),
/// without joining them into a new buffer: on an in-memory read the header pages can hold a cover.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Ogg")]
public sealed class OggDurationGranuleTests
{
	[TestMethod]
	public void DurationGranule_DoesNotCopyTheHeaderPages ()
	{
		// 2,000 header pages of 4,000 bytes (about 8 MB, as a large cover makes them), then the last page.
		var headers = Enumerable.Range (0, 2_000)
			.SelectMany (i => OggPageHelper.BuildOggPage ([new byte[4_000]], OggPageFlags.None, ulong.MaxValue, 1, (uint)i))
			.ToArray ();
		var last = OggPageHelper.BuildOggPage ([[1, 2, 3]], OggPageFlags.EndOfStream, 96_000, 1, 2_000);
		var data = headers.Concat (last).ToArray ();
		OggWindow.DurationGranule (data, headers.Length);

		var before = GC.GetAllocatedBytesForCurrentThread ();
		var granule = OggWindow.DurationGranule (data, headers.Length);
		var allocated = GC.GetAllocatedBytesForCurrentThread () - before;

		Assert.AreEqual (96_000UL, granule);
		Assert.IsLessThan (1_024L, allocated, $"allocated {allocated} bytes for {headers.Length} header bytes");
	}

	// The last page carries no granule (-1), so the duration comes from the last granule on a header page: the
	// header pages count as much as the last page does.
	[TestMethod]
	public void LastPageWithoutAGranule_TakesTheHeaderPagesGranule ()
	{
		var headers = OggPageHelper.BuildOggPage ([new byte[40]], OggPageFlags.BeginOfStream, 4_800, 1, 0);
		var last = OggPageHelper.BuildOggPage ([[1, 2, 3]], OggPageFlags.None, ulong.MaxValue, 1, 1);
		byte[] data = [.. headers, .. new byte[100], .. last];

		Assert.AreEqual (4_800UL, OggWindow.DurationGranule (data, headers.Length));
	}

	/// <summary>
	/// The scan over two parts reads what the scan over their concatenation reads, for every cut point of runs of
	/// whole, cut and garbled pages.
	/// </summary>
	[TestMethod]
	public void TwoPartScan_IsTheScanOfTheConcatenation ()
	{
		var random = new Random (175);
		for (var run = 0; run < 400; run++) {
			var bytes = RandomPages (random);
			for (var cut = 0; cut <= bytes.Length; cut++) {
				var joined = OggPageHelper.FindLastGranulePosition (bytes, []);
				var parts = OggPageHelper.FindLastGranulePosition (bytes.AsSpan (0, cut), bytes.AsSpan (cut));
				Assert.AreEqual (joined, parts, $"run {run}, cut {cut} of {bytes.Length}");
			}
		}
	}

	// One to four pages with random granules and flags, some cut short, some with a garbled byte, with junk
	// between them.
	static byte[] RandomPages (Random random)
	{
		var bytes = new List<byte> ();
		var pages = random.Next (1, 5);
		for (var i = 0; i < pages; i++) {
			if (random.Next (3) == 0)
				bytes.AddRange (Enumerable.Range (0, random.Next (1, 30)).Select (_ => (byte)random.Next (256)));
			var flags = random.Next (3) == 0 ? OggPageFlags.EndOfStream : OggPageFlags.None;
			var granule = random.Next (4) == 0 ? ulong.MaxValue : (ulong)random.NextInt64 ();
			var page = OggPageHelper.BuildOggPage ([new byte[random.Next (0, 40)]], flags, granule, 1, (uint)i);
			if (random.Next (4) == 0)
				page = page[..random.Next (page.Length)];
			if (random.Next (4) == 0 && page.Length > 0)
				page[random.Next (page.Length)] ^= (byte)random.Next (1, 256);
			bytes.AddRange (page);
		}

		return [.. bytes];
	}
}
