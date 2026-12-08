// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Tests.Kit;

namespace TagLibSharp2.Tests.Ogg;

/// <summary>
/// A path read of a chained Opus file goes through the buffer <c>File.OpenRead</c> uses. The duration is in the
/// page headers (RFC 3533 §6: 27 bytes plus the segment table), so the underlying stream owes the header pages of
/// each link and those header bytes of every page, not the audio packets.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Ogg")]
public sealed class OggChainedReadBudgetTests
{
	[TestMethod]
	public void TwoLinkChain_PathRead_PullsPageHeadersNotThePackets ()
	{
		// 2 links * (OpusHead page + OpusTags page + 600 audio pages). Each audio packet is 4000 bytes.
		// A page header is 27 bytes plus one lacing byte per 255 bytes of packet (4000/255 = 16, so 17) = 44 bytes.
		// 1200 audio pages * 44, plus two identification pages and two comment pages (each under 1 KB) is under 80 KB.
		// Each link's bisection also probes the link at 7 points for a restart of its serial, each pulling up to two of
		// the 4096-byte buffer's fills: 2 links * 7 * 8 KB = 112 KB. 384 KB leaves room for the buffer's last fills and
		// is still under a tenth of a file this size.
		const int pages = 600;
		const int packet = 4000;
		var chain = TestBuilders.Opus.TwoLinkPaged (pages, packet);
		var files = new CountingFileSystem (readBufferSize: 4096);
		files.AddFile ("/chain.opus", chain);

		var result = MediaFile.Read ("/chain.opus", files);
		Assert.IsTrue (result.IsSuccess, result.Error);
		var seconds = ((IMediaFile)result.File!).AudioProperties!.Duration.TotalSeconds;
		(result.File as IDisposable)?.Dispose ();

		// Reading less must not read wrong: 1200 pages of one 960-sample packet at 48 kHz is 24 s.
		Assert.AreEqual (24.0, seconds, 0.001);
		Assert.IsLessThan (384L * 1024, files.BytesRead,
			$"pulled {files.BytesRead} of {chain.Length}");
	}

	[TestMethod]
	public void CapturePatternInsidePackets_PathRead_StaysWithinTheBisectionsProbes ()
	{
		// 2 links * 100 audio pages of one 40,000-byte packet whose data repeats "OggS", so every 4 bytes of a
		// bisection's window holds a capture pattern that is not a page (RFC 3533 §6: a page is found by the pattern
		// and a header that parses). The file is about 8 MB. The bisection's probes each search at most one page's
		// worth of bytes (65,307) for a page, and there are about log2(4 MB / 16 KB) = 8 of them per link, so the read
		// owes well under 2 MB; a search that re-reads its window for every rejected pattern reads the file many times.
		var chain = TestBuilders.Opus.LinksPaged (2, 100, 40_000, fill: "OggS");
		var files = new CountingFileSystem (readBufferSize: 4096);
		files.AddFile ("/chain.opus", chain);

		var result = MediaFile.Read ("/chain.opus", files);
		Assert.IsTrue (result.IsSuccess, result.Error);
		var seconds = ((IMediaFile)result.File!).AudioProperties!.Duration.TotalSeconds;
		(result.File as IDisposable)?.Dispose ();

		Assert.AreEqual (4.0, seconds, 0.001, "2 links * 100 pages * 960 samples / 48000");
		Assert.IsLessThan (2L * 1024 * 1024, files.BytesRead, $"pulled {files.BytesRead} of {chain.Length}");
	}
}
