// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Core;
using TagLibSharp2.Ogg;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.Xiph;

namespace TagLibSharp2.Tests.Ogg;

/// <summary>
/// #199: a save of an Ogg file carries every audio page across, or fails and writes nothing. An Opus file whose tags
/// page is broken read 2.0 s, and its save, with no edit, reported success and wrote its two header pages without the
/// audio; Ogg FLAC did the same, and Ogg Vorbis refused. One rule now decides for all three, on every save entry point
/// (the path saves sync and async, the saves from the bytes, and the saves in place): the save fails when the page walk
/// stops at bytes that are no page with a readable page after them, or when the page the duration comes from lies
/// among the header pages (a header page whose declared body runs over the audio pages). A header packet cut off at
/// the end of the file, which Vorbis refused, is refused by every codec: the packet walk tells it. Bytes after the last
/// page that hold no page, and a last audio page cut short, are written after the pages as they were (#215), where a
/// save dropped them: a truncated file kept its duration.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class OggAudioCarriedSaveTests
{
	const int AudioPages = 4;

	static readonly string[] Codecs = ["opus", "vorbis", "flac"];

	// tags-capture: one byte of the page after the first breaks its capture pattern (review 5's opus-tagspage.opus).
	// header-runs-over: the audio pages are the body of a header page (the s072 fuzz files). junk-between: bytes that
	// are no page between two audio pages. header-cut: the file ends 10 bytes into the second header page, and
	// header-open: after a page whose last packet goes on (granule 0, as header pages carry); header-cut-head: 20
	// bytes into the second page's own header. A header packet is cut off at the end of the file (eight s072 files),
	// and a save would rebuild it without its lost bytes or leave it out.
	static readonly string[] Dropping = ["tags-capture", "header-runs-over", "junk-between", "header-cut", "header-open", "header-cut-head"];

	// junk-at-end: bytes that are no page after the last page. cut-last-page: the last page ends 10 bytes short.
	static readonly string[] Kept = ["junk-at-end", "cut-last-page"];

	static readonly string[] Saves = ["sync-path", "async-path", "span-sync", "span-async", "sync-in-place", "async-in-place"];

	public static IEnumerable<object[]> DroppingRows () =>
		from codec in Codecs
		from shape in Dropping
		from save in Saves
		select new object[] { codec, shape, save };

	[TestMethod]
	[DynamicData (nameof (DroppingRows))]
	public async Task AudioThatWouldBeDropped_SaveFailsAndWritesNothing (string codec, string shape, string save)
	{
		var bytes = Build (codec, shape);
		var (files, source, file) = Read (codec, bytes);

		var result = await Save (file, save, source, bytes, files);

		Assert.IsFalse (result.IsSuccess, $"{codec} {shape} {save}: the save dropped audio and reported success");
		Assert.AreEqual ("Failed to render " + Name (codec) + " file", result.Error);
		CollectionAssert.AreEqual (bytes, files.ReadAllBytes (source), "the source changed");
		Assert.IsFalse (files.FileExists (Target (codec)), "a failed save wrote");
	}

	public static IEnumerable<object[]> KeptRows () =>
		from codec in Codecs
		from shape in Kept
		from save in Saves
		select new object[] { codec, shape, save };

	[TestMethod]
	[DynamicData (nameof (KeptRows))]
	public async Task BytesAfterTheLastPage_SaveKeepsEveryAudioPage (string codec, string shape, string save)
	{
		var bytes = Build (codec, shape);
		var (files, source, file) = Read (codec, bytes);
		var duration = ((IMediaFile)file).AudioProperties?.Duration;

		var result = await Save (file, save, source, bytes, files);

		Assert.IsTrue (result.IsSuccess, $"{codec} {shape} {save}: {result.Error}");
		var written = files.ReadAllBytes (save.StartsWith ("span", StringComparison.Ordinal) || save.EndsWith ("in-place", StringComparison.Ordinal) ? source : Target (codec));
		// The whole audio pages before the cut or the bytes at the end.
		for (var page = 0; page < (shape == "cut-last-page" ? AudioPages - 1 : AudioPages); page++)
			Assert.IsGreaterThanOrEqualTo (0, written.AsSpan ().IndexOf (AudioPacket (codec, page)), $"{codec} {shape} {save}: audio page {page} was dropped");
		// Then the bytes after the last whole page, as they were (#215): the last page cut short carries the duration.
		var tail = bytes.AsSpan (shape == "cut-last-page" ? bytes.Length - (CutPageLength (codec) - 10) : bytes.Length - 100);
		Assert.IsTrue (written.AsSpan ().EndsWith (tail), $"{codec} {shape} {save}: the {tail.Length} bytes after the last whole page");
		// The last whole page ends the stream unless the page after it, cut short, does, as in the source.
		var lastWhole = AudioPacket (codec, shape == "cut-last-page" ? AudioPages - 2 : AudioPages - 1);
		var lastPage = written.AsSpan (0, written.AsSpan ().IndexOf (lastWhole)).LastIndexOf ("OggS"u8);
		Assert.AreEqual (shape != "cut-last-page", (written[lastPage + 5] & 0x04) != 0, $"{codec} {shape} {save}: end of stream on the last whole page");
		var back = MediaFile.ReadFromData (written, source);
		Assert.IsTrue (back.IsSuccess, back.Error);
		Assert.AreEqual (duration, ((IMediaFile)back.File!).AudioProperties?.Duration);
	}

	public static IEnumerable<object[]> CutInHeaderRows () =>
		from codec in Codecs
		from cut in Enumerable.Range (1, 27)
		select new object[] { codec, cut };

	// The file ends 1 to 27 bytes into the last page's header (27: the header whole, its segment table gone). Every save
	// writes the same bytes: the pages before it, the last whole one not marked as the end of the stream, since the cut
	// page holds that mark in the source, then the cut bytes as they were (review 7, N1).
	[TestMethod]
	[DynamicData (nameof (CutInHeaderRows))]
	public async Task LastPageCutInItsHeader_EverySaveWritesTheSameBytes (string codec, int cut)
	{
		var whole = Build (codec, "whole");
		var lastPage = whole.AsSpan ().LastIndexOf ("OggS"u8);
		byte[] bytes = [.. whole.AsSpan (0, lastPage + cut)];
		var written = new List<byte[]> ();
		foreach (var save in Saves) {
			var (files, source, file) = Read (codec, bytes);
			var result = await Save (file, save, source, bytes, files);
			Assert.IsTrue (result.IsSuccess, $"{codec} {cut} {save}: {result.Error}");
			written.Add (files.ReadAllBytes (save.StartsWith ("span", StringComparison.Ordinal) || save.EndsWith ("in-place", StringComparison.Ordinal) ? source : Target (codec)));
		}

		for (var i = 1; i < Saves.Length; i++)
			CollectionAssert.AreEqual (written[0], written[i], $"{codec} {cut}: {Saves[i]} against {Saves[0]}");
		Assert.IsTrue (written[0].AsSpan ().EndsWith (bytes.AsSpan (lastPage)), $"{codec} {cut}: the cut bytes, as they were");
		var lastWhole = written[0].AsSpan (0, written[0].Length - cut).LastIndexOf ("OggS"u8);
		Assert.AreEqual (0, written[0][lastWhole + 5] & 0x04, $"{codec} {cut}: the last whole page is not marked as the end of the stream");
	}

	static string Name (string codec) => codec switch {
		"opus" => "Ogg Opus",
		"vorbis" => "Ogg Vorbis",
		_ => "Ogg FLAC",
	};

	static string Extension (string codec) => codec switch {
		"opus" => ".opus",
		"vorbis" => ".ogg",
		_ => ".oga",
	};

	static string Target (string codec) => "/out" + Extension (codec);

	static (MockFileSystem Files, string Source, object File) Read (string codec, byte[] bytes)
	{
		var files = new MockFileSystem ();
		var source = "/in" + Extension (codec);
		files.AddFile (source, bytes);
		var read = MediaFile.Read (source, files);
		Assert.IsTrue (read.IsSuccess, codec + ": " + read.Error);
		return (files, source, read.File!);
	}

	static Task<FileWriteResult> Save (object file, string save, string source, byte[] bytes, MockFileSystem files) => save switch {
		"sync-path" => SpanSaveKit.SavePath (file, "/out" + Path.GetExtension (source), sync: true, files),
		"async-path" => SpanSaveKit.SavePath (file, "/out" + Path.GetExtension (source), sync: false, files),
		"span-sync" => SpanSaveKit.SaveSpan (file, source, bytes, sync: true, files),
		"span-async" => SpanSaveKit.SaveSpan (file, source, bytes, sync: false, files),
		"sync-in-place" => SpanSaveKit.SavePath (file, null, sync: true, files),
		_ => SpanSaveKit.SavePath (file, null, sync: false, files),
	};

	// The header packets of each codec, then AudioPages audio pages of one packet each, granules rising; the last page
	// ends the stream.
	static byte[] Build (string codec, string shape)
	{
		const uint Serial = 0x5EED;
		var headers = HeaderPackets (codec);
		var first = OggPageHelper.BuildOggPage ([headers[0]], OggPageFlags.BeginOfStream, 0, Serial, 0);
		var audio = new List<byte[]> ();
		for (var page = 0; page < AudioPages; page++) {
			var flags = page == AudioPages - 1 ? OggPageFlags.EndOfStream : OggPageFlags.None;
			audio.Add (OggPageHelper.BuildOggPage ([AudioPacket (codec, page)], flags, (ulong)(48_000 * (page + 1)), Serial, (uint)(2 + page)));
		}

		byte[] Concat (IEnumerable<byte[]> parts) => [.. parts.SelectMany (part => part)];

		// The audio pages are one more packet on the second header page.
		if (shape == "header-runs-over")
			return [.. first, .. OggPageHelper.BuildOggPage ([.. headers.Skip (1), Concat (audio)], OggPageFlags.None, 0, Serial, 1)];

		var second = OggPageHelper.BuildOggPage ([.. headers.Skip (1)], OggPageFlags.None, 0, Serial, 1);
		if (shape == "header-cut")
			return [.. first, .. second[..^10]];
		if (shape == "header-cut-head")
			return [.. first, .. second[..20]];
		if (shape == "header-open")
			return [.. first, .. WithGranuleZero (OggPageHelper.BuildMultiPagePacket ([.. headers[1], .. new byte[70_000]], OggPageFlags.None, 0, Serial, 1).Pages[0])];
		if (shape == "tags-capture")
			second[0] = 0;
		byte[] junk = [.. Enumerable.Repeat ((byte)0x55, 100)];
		byte[] file = shape switch {
			"junk-between" => [.. first, .. second, .. Concat (audio.Take (2)), .. junk, .. Concat (audio.Skip (2))],
			"junk-at-end" => [.. first, .. second, .. Concat (audio), .. junk],
			_ => [.. first, .. second, .. Concat (audio)],
		};
		return shape == "cut-last-page" ? file[..^10] : file;
	}

	// The page with granule position 0 and its CRC set again.
	static byte[] WithGranuleZero (byte[] page)
	{
		var copy = (byte[])page.Clone ();
		copy.AsSpan (6, 8).Clear ();
		copy.AsSpan (22, 4).Clear ();
		BinaryPrimitives.WriteUInt32LittleEndian (copy.AsSpan (22), OggCrc.Calculate (copy));
		return copy;
	}

	// An Opus file that ends after OpusHead with no more pages, or with bytes that are no page, cut no header packet:
	// the bytes after OpusHead are not audio, and a save writes OpusHead and the tags it holds, as a file with junk
	// after its last page saves.
	static readonly string[] OpusEndings = ["nothing", "junk"];

	public static IEnumerable<object[]> OpusHeadOnlyRows () =>
		from ending in OpusEndings
		from save in Saves
		select new object[] { ending, save };

	[TestMethod]
	[DynamicData (nameof (OpusHeadOnlyRows))]
	public async Task OpusHeadThenNoPage_Saves (string ending, string save)
	{
		var first = OggPageHelper.BuildOggPage ([TestBuilders.Opus.CreateOpusHeadPacket ()], OggPageFlags.BeginOfStream, 0, 0x5EED, 0);
		// Ten zero bytes: no capture pattern, though a version byte of 0 where a page would have it.
		byte[] bytes = ending == "junk" ? [.. first, .. new byte[10]] : first;
		var (files, source, file) = Read ("opus", bytes);

		var result = await Save (file, save, source, bytes, files);

		Assert.IsTrue (result.IsSuccess, $"{ending} {save}: {result.Error}");
	}

	// With every header packet read, a page the end of the file cuts inside its own header is the audio's, not a header
	// packet's: the file saves (with no whole audio page), as one whose last page is cut short does.
	static readonly string[] Rebuilt = ["opus", "vorbis"];

	public static IEnumerable<object[]> HeadersThenCutRows () =>
		from codec in Rebuilt
		from save in Saves
		select new object[] { codec, save };

	[TestMethod]
	[DynamicData (nameof (HeadersThenCutRows))]
	public async Task HeadersThenAPageCutInItsHeader_Saves (string codec, string save)
	{
		var whole = Build (codec, "junk-at-end");
		var audioStart = whole.AsSpan ().IndexOf (AudioPacket (codec, 0)) - 28;
		byte[] bytes = [.. whole.AsSpan (0, audioStart + 20)];
		var (files, source, file) = Read (codec, bytes);

		var result = await Save (file, save, source, bytes, files);

		Assert.IsTrue (result.IsSuccess, $"{codec} {save}: {result.Error}");
	}

	// The length of the last audio page, which cut-last-page cuts 10 bytes short.
	static int CutPageLength (string codec) =>
		OggPageHelper.BuildOggPage ([AudioPacket (codec, AudioPages - 1)], OggPageFlags.EndOfStream, 0, 0, 0).Length;

	static byte[][] HeaderPackets (string codec)
	{
		var comment = new VorbisComment ("TagLibSharp2") { Title = "Title" };
		return codec switch {
			"opus" => [TestBuilders.Opus.CreateOpusHeadPacket (), TestBuilders.Opus.CreateOpusTagsPacket (comment)],
			"vorbis" => [TestBuilders.Ogg.CreateIdentificationPacket (), TestBuilders.Ogg.CreateCommentPacket (comment), TestBuilders.Ogg.CreateSetupPacket ()],
			_ => [.. OggPageHelper.ExtractHeaderPackets (TestBuilders.OggFlac.CreateWithMetadata ("Title"), maxPackets: 2).Packets],
		};
	}

	// A packet of 200 bytes the codec reads as audio (Opus TOC, a Vorbis audio packet, a FLAC frame sync), marked with
	// its page so each can be found in a saved file.
	static byte[] AudioPacket (string codec, int page)
	{
		var packet = new byte[200];
		packet[0] = codec switch {
			"opus" => 0xFC,
			"vorbis" => 0x00,
			_ => 0xFF,
		};
		if (codec == "flac")
			packet[1] = 0xF8;
		for (var i = 2; i < packet.Length; i++)
			packet[i] = (byte)(page * 37 + i);
		return packet;
	}
}
