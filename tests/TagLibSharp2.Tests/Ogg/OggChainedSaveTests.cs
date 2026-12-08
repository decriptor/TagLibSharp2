// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Core;
using TagLibSharp2.Ogg;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.Tests.Kit;
using TagLibSharp2.Xiph;

namespace TagLibSharp2.Tests.Ogg;

/// <summary>
/// #298: a chained Ogg file is a run of logical streams, each with its own serial number, one beginning-of-stream page,
/// one end-of-stream page and its own page sequence (RFC 3533 section 4). A save rewrites the first link's comment
/// header and renumbers that link's pages only; every later link is written as it was, byte for byte. A save with no
/// edit writes the file as it was. A save merged every link into one logical stream: every page took the first link's
/// serial number, and the sequence numbers ran on across the links.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class OggChainedSaveTests
{
	static readonly string[] Codecs = ["opus", "vorbis", "flac"];

	// The read entries and, after each, the saves it can make: a read with no source saves from the bytes.
	static readonly string[] Reads = ["path", "stream", "noseek", "data"];
	static readonly string[] PathSaves = ["sync-path", "async-path", "span-sync", "span-async", "sync-in-place", "async-in-place"];
	static readonly string[] SpanSaves = ["span-sync", "span-async"];

	// A picture edit reaches the PICTURE packets of Ogg FLAC (#284) and the picture comments of Opus and Vorbis.
	static readonly string[] Edits = ["none", "title", "long-title", "picture"];

	static readonly FlacPicture Cover = new ("image/png", PictureType.FrontCover, "cover", new BinaryData ([0x89, 0x50, 0x4E, 0x47, 1, 2, 3]), 1, 1, 24, 0);

	public static IEnumerable<object[]> BuiltRows () =>
		from codec in Codecs
		from read in Reads
		from save in read == "path" ? PathSaves : SpanSaves
		from edit in Edits
		select new object[] { codec, read, save, edit };

	[TestMethod]
	[DynamicData (nameof (BuiltRows))]
	public async Task ABuiltChain_KeepsEveryLink (string codec, string read, string save, string edit)
	{
		var bytes = BuildChain (codec, links: 3);
		await AssertKeepsEveryLink (bytes, Extension (codec), read, save, edit);
	}

	public static IEnumerable<object[]> NoAudioRows () =>
		from codec in Codecs
		from save in PathSaves
		from edit in Edits
		select new object[] { codec, save, edit };

	// A first link of header pages alone, its last header page ending the stream: the first audio page is the next
	// link's beginning-of-stream page, and the header walk stops there. The rebuilt last header page ends the link.
	[TestMethod]
	[DynamicData (nameof (NoAudioRows))]
	public async Task AFirstLinkWithNoAudio_KeepsEveryLink (string codec, string save, string edit)
	{
		var bytes = BuildChain (codec, links: 2, firstLinkAudio: false);
		await AssertKeepsEveryLink (bytes, Extension (codec), "path", save, edit);
	}

	static readonly string[] SkipReads = ["path", "stream", "data", "skip-path", "skip-data"];

	public static IEnumerable<object[]> HeadOnlyRows () =>
		from read in SkipReads
		select new object[] { read };

	// A first link of its identification header alone, then the next link: the next link's headers are not the first
	// link's, on every read, a SkipPictures read included, so the file reads as one whose first link has no tags.
	[TestMethod]
	[DynamicData (nameof (HeadOnlyRows))]
	public void AFirstLinkCutBeforeItsTags_DoesNotTakeTheNextLinksTags (string read)
	{
		var chain = BuildChain ("opus", links: 2);
		var nextLink = SecondLink (chain, Pages (chain));
		byte[] bytes = [.. OggPageHelper.BuildOggPage ([TestBuilders.Opus.CreateOpusHeadPacket ()], OggPageFlags.BeginOfStream | OggPageFlags.EndOfStream, 0, 0x777, 0), .. chain.AsSpan (nextLink)];
		var files = new MockFileSystem ();
		files.AddFile ("/in.opus", bytes);
		var options = new MediaReadOptions { SkipPictures = read.StartsWith ("skip", StringComparison.Ordinal) };
		var result = read switch {
			"stream" => MediaFile.Read (new MemoryStream (bytes), options, "/in.opus"),
			"data" or "skip-data" => MediaFile.ReadFromData (bytes, options, "/in.opus"),
			_ => MediaFile.Read ("/in.opus", options, files),
		};

		Assert.IsTrue (result.IsSuccess, read + ": " + result.Error);
		Assert.IsNull (((IMediaFile)result.File!).Tag!.Title, read + ": the next link's title");
	}

	static readonly string[] Walks = ["packets", "pages", "skip-pages"];

	public static IEnumerable<object[]> WalkRows () =>
		from codec in Codecs
		from walk in Walks
		select new object[] { codec, walk };

	// A first link of its first header packet alone, then the next link: every header walk ends at the next link's
	// beginning-of-stream page, so a save copies that link from its first byte. The packet walk on bytes in memory, the
	// page walk a path save reads, and the page walk of a SkipPictures read each stop there.
	[TestMethod]
	[DynamicData (nameof (WalkRows))]
	public void EveryHeaderWalk_StopsAtTheNextLink (string codec, string walk)
	{
		var chain = BuildChain (codec, links: 2);
		var nextLink = SecondLink (chain, Pages (chain));
		var head = OggPageHelper.BuildOggPage ([HeaderPackets (codec, 0)[0]], OggPageFlags.BeginOfStream | OggPageFlags.EndOfStream, 0, 0x777, 0);
		byte[] bytes = [.. head, .. chain.AsSpan (nextLink)];

		long end;
		if (walk == "packets") {
			var scan = codec == "flac"
				? OggPageHelper.ExtractPacketsUntilAudio (bytes, maxPackets: 1000, maxPacketSize: OggFlacFile.MaxFlacMetadataPacketSize)
				: OggPageHelper.ExtractHeaderPackets (bytes, maxPackets: codec == "opus" ? 2 : 3);
			Assert.AreEqual (1, scan.Packets.Count, $"{codec}: {scan.Error}");
			end = scan.BytesConsumed;
		} else {
			var kind = codec switch {
				"opus" => OggHeaderKind.Opus,
				"vorbis" => OggHeaderKind.Vorbis,
				_ => OggHeaderKind.Flac,
			};
			using var stream = new MemoryStream (bytes);
			_ = OggWindow.ReadHeaders (stream, kind, skipPictures: walk == "skip-pages", out end);
		}

		Assert.AreEqual (head.Length, end, $"{codec} {walk}: where the header pages end");
	}

	// Into the first link's last page, at the next link, in its page header, at its segment table, and in its body.
	static readonly int[] Cuts = [-1, 0, 5, 6, 26, 27, 28, 40];

	static readonly bool[] Booleans = [true, false];

	// A page header's capture pattern, version and header type flags: where its beginning-of-stream flag can be read.
	const int HeaderTypeEnd = 6;

	public static IEnumerable<object[]> CutRows () =>
		from codec in Codecs
		from firstLinkAudio in Booleans
		from cut in Cuts
			// A first link of header pages alone cut in its last header page is refused (#199); cut where the next link
			// starts, it is a file of one link with no audio page. All three codecs (including Ogg FLAC, #310) agree on
			// every cut past the next link's header type byte.
		where firstLinkAudio || cut >= HeaderTypeEnd
		select new object[] { codec, firstLinkAudio, cut };

	// A chain cut short at or just past the start of its next link: the last page of the first link ends that link, and
	// the bytes from there are written as they were. A save with no edit writes the input, on every save entry.
	[TestMethod]
	[DynamicData (nameof (CutRows))]
	public async Task AChainCutAtTheNextLink_EverySaveWritesTheInput (string codec, bool firstLinkAudio, int cut)
	{
		var chain = BuildChain (codec, links: 2, firstLinkAudio);
		var bytes = chain.AsSpan (0, SecondLink (chain, Pages (chain)) + cut).ToArray ();
		foreach (var save in PathSaves) {
			var files = new MockFileSystem ();
			var file = Open (bytes, Extension (codec), "path", files);
			var result = await Save (file, save, bytes, files, Extension (codec));
			Assert.IsTrue (result.IsSuccess, $"{codec} {cut} {save}: {result.Error}");
			var written = files.ReadAllBytes (save.StartsWith ("span", StringComparison.Ordinal) || save.EndsWith ("in-place", StringComparison.Ordinal) ? "/in" + Extension (codec) : "/out" + Extension (codec));
			CollectionAssert.AreEqual (bytes, written, $"{codec} {cut} {save}");
		}
	}

	// #310: a single-link Ogg FLAC file whose first audio page is truncated at any byte offset must get the exact
	// same outcome (and byte-identical output when written) from every save entry (span, path, in-place, sync/async).
	[TestMethod]
	[DataRow (true)]
	[DataRow (false)]
	public async Task OggFlac_TruncatedFirstAudioPage_EverySaveEntryAgrees (bool declaredHeaderCount)
	{
		var full = BuildChain ("flac", links: 1, firstLinkAudio: true);
		if (!declaredHeaderCount) {
			// Clear the 16-bit header packet count (mapping header bytes 7..8 inside page 0) to 0 (unknown) and fix CRC.
			var page0Len = Pages (full)[0].Length;
			var segments = full[26];
			var packetOffset = 27 + segments;
			full[packetOffset + 7] = 0;
			full[packetOffset + 8] = 0;
			full[22] = full[23] = full[24] = full[25] = 0;
			var crc = OggCrc.Calculate (full.AsSpan (0, page0Len));
			BinaryPrimitives.WriteUInt32LittleEndian (full.AsSpan (22), crc);
		}

		var pages = Pages (full);
		// Page 0 = FLAC mapping header, Page 1 = VorbisComment, Page 2 = first audio page.
		var audioStart = pages[2].Offset;
		var audioLength = pages[2].Length;

		// Test every truncation point inside the first audio page: header, segment table, body start, mid-body.
		int[] cuts = [1, 4, 5, 6, 26, 27, 28, 29, audioLength - 1];
		foreach (var cut in cuts) {
			if (cut >= audioLength)
				continue;
			var bytes = full.AsSpan (0, audioStart + cut).ToArray ();
			bool? firstSucceeded = null;
			byte[]? firstWritten = null;
			foreach (var save in PathSaves) {
				var files = new MockFileSystem ();
				var file = Open (bytes, ".oga", "path", files);
				file.Tag!.Title = "Updated";
				var result = await Save (file, save, bytes, files, ".oga");
				if (firstSucceeded is null) {
					firstSucceeded = result.IsSuccess;
					if (result.IsSuccess)
						firstWritten = files.ReadAllBytes (save.StartsWith ("span", StringComparison.Ordinal) || save.EndsWith ("in-place", StringComparison.Ordinal) ? "/in.oga" : "/out.oga");
				} else {
					Assert.AreEqual (firstSucceeded.Value, result.IsSuccess, $"declared={declaredHeaderCount} cut={cut} {save}: outcome disagreed ({result.Error})");
					if (result.IsSuccess) {
						var written = files.ReadAllBytes (save.StartsWith ("span", StringComparison.Ordinal) || save.EndsWith ("in-place", StringComparison.Ordinal) ? "/in.oga" : "/out.oga");
						CollectionAssert.AreEqual (firstWritten!, written, $"declared={declaredHeaderCount} cut={cut} {save}: output disagreed");
					}
				}
			}

			// With declared header count (or once the 0xFF sync byte of the audio page is present), every save writes.
			var expectedSuccess = declaredHeaderCount || cut >= 29;
			Assert.AreEqual (expectedSuccess, firstSucceeded, $"declared={declaredHeaderCount} cut={cut}");
		}
	}

	// The first link's last page does not end its stream: every save marks it as the end, as a save of one link marks
	// its last page (RFC 3533 section 4: each logical stream has one EOS page), and writes the same bytes.
	[TestMethod]
	public async Task AFirstLinkWithNoEndOfStream_EverySaveEndsIt ()
	{
		foreach (var codec in Codecs) {
			var bytes = BuildChain (codec, links: 2, firstLinkEnds: false);
			var written = new List<byte[]> ();
			foreach (var save in PathSaves) {
				var files = new MockFileSystem ();
				var file = Open (bytes, Extension (codec), "path", files);
				file.Tag!.Title = "New";
				var result = await Save (file, save, bytes, files, Extension (codec));
				Assert.IsTrue (result.IsSuccess, $"{codec} {save}: {result.Error}");
				written.Add (files.ReadAllBytes (save.StartsWith ("span", StringComparison.Ordinal) || save.EndsWith ("in-place", StringComparison.Ordinal) ? "/in" + Extension (codec) : "/out" + Extension (codec)));
			}

			for (var i = 1; i < written.Count; i++)
				CollectionAssert.AreEqual (written[0], written[i], $"{codec}: {PathSaves[i]} against {PathSaves[0]}");
			var links = Links (written[0], Pages (written[0]));
			Assert.IsTrue (links.All (link => link.EndsWith ("bos=1 eos=1", StringComparison.Ordinal)), codec + ": " + string.Join ("; ", links));
		}
	}

	static readonly string[] CorpusChains = [
		"opus/chain_nooffset.opus", "opus/chain_offset.opus", "ybrid/opus/440Hz-v1.opus", "opus/test-multichannel.opus",
	];

	static readonly string[] CorpusSaves = ["sync-path", "span-sync"];

	public static IEnumerable<object[]> CorpusRows () =>
		from sample in CorpusChains
		from save in CorpusSaves
		from edit in Edits
		select new object[] { sample, save, edit };

	[TestMethod]
	[TestCategory ("Corpus")]
	[DynamicData (nameof (CorpusRows))]
	public async Task ACorpusChain_KeepsEveryLink (string sample, string save, string edit)
	{
		var bytes = File.ReadAllBytes (Corpus.Sample (sample));
		// 440Hz-v1.opus pads its first comment header, which every save of an Ogg file drops (RFC 7845 section 5.2
		// lets a writer discard it), so only the other files are written back as they were.
		await AssertKeepsEveryLink (bytes, ".opus", "path", save, edit, unchangedWhenNoEdit: !sample.Contains ("440Hz", StringComparison.Ordinal));
	}

	[TestMethod]
	public void ASkipPicturesRead_OfAChain_RendersEveryLink ()
	{
		foreach (var (codec, firstLinkAudio) in Codecs.SelectMany (codec => new[] { (codec, true), (codec, false) })) {
			var bytes = BuildChain (codec, links: 2, firstLinkAudio);
			var files = new MockFileSystem ();
			files.AddFile ("/in" + Extension (codec), bytes);
			var file = (IMediaFile)MediaFile.Read ("/in" + Extension (codec), new MediaReadOptions { SkipPictures = true }, files).File!;
			file.Tag!.Title = "Skip";
			byte[] rendered = file switch {
				OggOpusFile opus => opus.Render (bytes).ToArray (),
				OggVorbisFile vorbis => vorbis.Render (bytes).ToArray (),
				_ => ((OggFlacFile)file).Render (bytes),
			};
			AssertLinksAfterTheFirst (bytes, rendered, $"{codec} first link audio {firstLinkAudio}");
			Assert.AreEqual ("Skip", ((IMediaFile)MediaFile.ReadFromData (rendered, "/in" + Extension (codec)).File!).Tag!.Title, codec);
		}
	}

	[TestMethod]
	public void RenumberAudioPages_StopsAtTheNextLink ()
	{
		var chain = BuildChain ("opus", links: 2);
		var pages = Pages (chain);
		var audioStart = pages[2].Offset;

		var renumbered = OggPageHelper.RenumberAudioPages (chain.AsSpan (audioStart), 0x1234, 7);

		var nextLink = pages.First (page => page.Offset > 0 && (chain[page.Offset + 5] & 0x02) != 0).Offset;
		Assert.IsTrue (renumbered.AsSpan (nextLink - audioStart).SequenceEqual (chain.AsSpan (nextLink)), "the next link changed");
		Assert.AreEqual (0x1234u, BinaryPrimitives.ReadUInt32LittleEndian (renumbered.AsSpan (14)));
		Assert.AreEqual (7u, BinaryPrimitives.ReadUInt32LittleEndian (renumbered.AsSpan (18)));
	}

	public static IEnumerable<object[]> HostileRows () =>
		from codec in Codecs
		select new object[] { codec };

	// Every truncation and byte flip of a chain, read from data, a stream and a path, then saved through every entry,
	// returns a result and never throws.
	[TestMethod]
	[DynamicData (nameof (HostileRows))]
	public void HostileChains_ThroughEverySave_NeverThrow (string codec)
	{
		var chain = BuildChain (codec, links: 2);
		var extension = Extension (codec);
		Action<byte[]>[] reads = [
			bytes => SaveAll (MediaFile.ReadFromData (bytes, "/in" + extension).File, bytes, extension),
			bytes => SaveAll (MediaFile.Read (new MemoryStream (bytes), "/in" + extension).File, bytes, extension),
			bytes => SaveAll (ReadPath (bytes, extension), bytes, extension),
			bytes => SaveAll (MediaFile.ReadFromData (chain, "/in" + extension).File, bytes, extension),
		];
		foreach (var read in reads) {
			Assert.AreEqual (chain.Length + 1, Hostile.EveryTruncation (chain, read), codec);
			Assert.IsGreaterThan (0, Hostile.ByteFlips (chain, read), codec);
		}
	}

	static object? ReadPath (byte[] bytes, string extension)
	{
		var files = new MockFileSystem ();
		files.AddFile ("/in" + extension, bytes);
		return MediaFile.Read ("/in" + extension, files).File;
	}

	// Every save the file has, from the bytes and from its source path, sync and async, and a render.
	static void SaveAll (object? file, byte[] bytes, string extension)
	{
		if (file is not IMediaFile media)
			return;
		media.Tag!.Title = "T";
		var files = new MockFileSystem ();
		files.AddFile ("/in" + extension, bytes);
		_ = SpanSaveKit.SaveSpan (file, "/out" + extension, bytes, sync: true, files).GetAwaiter ().GetResult ();
		_ = SpanSaveKit.SaveSpan (file, "/out" + extension, bytes, sync: false, files).GetAwaiter ().GetResult ();
		_ = file switch {
			OggOpusFile opus => opus.Render (bytes).Length,
			OggVorbisFile vorbis => vorbis.Render (bytes).Length,
			OggFlacFile flac => flac.Render (bytes).Length,
			_ => 0,
		};
		var fromPath = ReadPath (bytes, extension) as IMediaFile;
		if (fromPath?.Tag is null)
			return;
		fromPath.Tag.Title = "T";
		_ = SpanSaveKit.SavePath (fromPath, "/out2" + extension, sync: true, files).GetAwaiter ().GetResult ();
		_ = SpanSaveKit.SavePath (fromPath, "/out3" + extension, sync: false, files).GetAwaiter ().GetResult ();
	}

	static async Task AssertKeepsEveryLink (byte[] bytes, string extension, string read, string save, string edit, bool unchangedWhenNoEdit = true)
	{
		var files = new MockFileSystem ();
		var file = Open (bytes, extension, read, files);
		if (edit == "title")
			file.Tag!.Title = "New title";
		else if (edit == "long-title")
			file.Tag!.Title = new string ('L', 70_000);
		else if (edit == "picture")
			file.Tag!.Pictures = [Cover];

		var result = await Save (file, save, bytes, files, extension);

		Assert.IsTrue (result.IsSuccess, $"{read} {save} {edit}: {result.Error}");
		var written = files.ReadAllBytes (save.StartsWith ("span", StringComparison.Ordinal) || save.EndsWith ("in-place", StringComparison.Ordinal) ? "/in" + extension : "/out" + extension);
		var what = $"{read} {save} {edit}";
		if (edit == "none" && unchangedWhenNoEdit)
			CollectionAssert.AreEqual (bytes, written, what + ": a save with no edit changed the file");
		AssertLinksAfterTheFirst (bytes, written, what);

		var back = (IMediaFile)MediaFile.ReadFromData (written, "/in" + extension).File!;
		if (edit is "title" or "long-title")
			Assert.AreEqual (file.Tag!.Title, back.Tag!.Title, what);
		if (edit == "picture")
			Assert.AreEqual ("cover", back.Tag!.Pictures.Single ().Description, what);
	}

	// The output has the input's links: the same serial numbers in the same order, one BOS and one EOS page each, each
	// link's sequence numbers from 0 with no gap, and every link after the first byte for byte as it was.
	static void AssertLinksAfterTheFirst (byte[] input, byte[] output, string what)
	{
		var before = Pages (input);
		var after = Pages (output);
		var linksBefore = Links (input, before);
		var linksAfter = Links (output, after);
		Assert.AreEqual (string.Join ("; ", linksBefore), string.Join ("; ", linksAfter), what + ": the links");

		var expectedSequence = new Dictionary<uint, uint> ();
		foreach (var (offset, _) in after) {
			var serial = BinaryPrimitives.ReadUInt32LittleEndian (output.AsSpan (offset + 14));
			var sequence = BinaryPrimitives.ReadUInt32LittleEndian (output.AsSpan (offset + 18));
			Assert.AreEqual (expectedSequence.GetValueOrDefault (serial), sequence, $"{what}: page at {offset} of serial {serial:X8}");
			expectedSequence[serial] = sequence + 1;
			var crc = BinaryPrimitives.ReadUInt32LittleEndian (output.AsSpan (offset + 22));
			var page = output.AsSpan (offset, after.First (p => p.Offset == offset).Length).ToArray ();
			page.AsSpan (22, 4).Clear ();
			Assert.AreEqual (OggCrc.Calculate (page), crc, $"{what}: CRC of the page at {offset}");
		}

		var inputSecond = SecondLink (input, before);
		var outputSecond = SecondLink (output, after);
		Assert.IsTrue (output.AsSpan (outputSecond).SequenceEqual (input.AsSpan (inputSecond)), what + ": a link after the first changed");
	}

	// Each link as its serial number, BOS count and EOS count.
	static List<string> Links (byte[] data, List<(int Offset, int Length)> pages)
	{
		var links = new List<string> ();
		var bos = new Dictionary<uint, int> ();
		var eos = new Dictionary<uint, int> ();
		foreach (var (offset, _) in pages) {
			var serial = BinaryPrimitives.ReadUInt32LittleEndian (data.AsSpan (offset + 14));
			if (!bos.ContainsKey (serial)) {
				links.Add (serial.ToString ("X8", System.Globalization.CultureInfo.InvariantCulture));
				bos[serial] = 0;
				eos[serial] = 0;
			}
			bos[serial] += (data[offset + 5] & 0x02) != 0 ? 1 : 0;
			eos[serial] += (data[offset + 5] & 0x04) != 0 ? 1 : 0;
		}

		return [.. links.Select (serial => $"{serial} bos={bos[uint.Parse (serial, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture)]} eos={eos[uint.Parse (serial, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture)]}")];
	}

	static int SecondLink (byte[] data, List<(int Offset, int Length)> pages) =>
		pages.Skip (1).First (page => (data[page.Offset + 5] & 0x02) != 0).Offset;

	static List<(int Offset, int Length)> Pages (byte[] data)
	{
		var pages = new List<(int, int)> ();
		var offset = 0;
		while (offset + 27 <= data.Length && data.AsSpan (offset, 4).SequenceEqual ("OggS"u8)) {
			var segments = data[offset + 26];
			var body = 0;
			for (var i = 0; i < segments; i++)
				body += data[offset + 27 + i];
			pages.Add ((offset, 27 + segments + body));
			offset += 27 + segments + body;
		}

		Assert.AreEqual (data.Length, offset, "the data is whole pages");
		return pages;
	}

	static IMediaFile Open (byte[] bytes, string extension, string read, MockFileSystem files)
	{
		if (read != "noseek")
			return SpanSaveKit.Open ("x" + extension, read, bytes, files);
		files.AddFile ("/in" + extension, bytes);
		var result = MediaFile.Read (new NonSeekableStream (bytes), "/in" + extension);
		Assert.IsTrue (result.IsSuccess, result.Error);
		return (IMediaFile)result.File!;
	}

	static Task<FileWriteResult> Save (object file, string save, byte[] bytes, MockFileSystem files, string extension) => save switch {
		"sync-path" => SpanSaveKit.SavePath (file, "/out" + extension, sync: true, files),
		"async-path" => SpanSaveKit.SavePath (file, "/out" + extension, sync: false, files),
		"span-sync" => SpanSaveKit.SaveSpan (file, "/in" + extension, bytes, sync: true, files),
		"span-async" => SpanSaveKit.SaveSpan (file, "/in" + extension, bytes, sync: false, files),
		"sync-in-place" => SpanSaveKit.SavePath (file, null, sync: true, files),
		_ => SpanSaveKit.SavePath (file, null, sync: false, files),
	};

	static string Extension (string codec) => codec switch {
		"opus" => ".opus",
		"vorbis" => ".ogg",
		_ => ".oga",
	};

	// links logical streams one after another, each with the codec's header packets and three audio pages, its own
	// serial number, its sequence from 0, BOS on its first page and EOS on its last.
	static byte[] BuildChain (string codec, int links, bool firstLinkAudio = true, bool firstLinkEnds = true)
	{
		var chain = new List<byte> ();
		for (var link = 0; link < links; link++) {
			var serial = 0x1000u + (uint)link * 0x111;
			var headers = HeaderPackets (codec, link);
			var audio = link > 0 || firstLinkAudio;
			chain.AddRange (OggPageHelper.BuildOggPage ([headers[0]], OggPageFlags.BeginOfStream, 0, serial, 0));
			chain.AddRange (OggPageHelper.BuildOggPage ([.. headers.Skip (1)], audio ? OggPageFlags.None : OggPageFlags.EndOfStream, 0, serial, 1));
			for (var page = 0; audio && page < 3; page++) {
				var flags = page == 2 && (link > 0 || firstLinkEnds) ? OggPageFlags.EndOfStream : OggPageFlags.None;
				chain.AddRange (OggPageHelper.BuildOggPage ([AudioPacket (codec, link * 10 + page)], flags, (ulong)(48_000 * (page + 1)), serial, (uint)(2 + page)));
			}
		}

		return [.. chain];
	}

	static byte[][] HeaderPackets (string codec, int link)
	{
		var comment = new VorbisComment ("TagLibSharp2") { Title = "Link " + link };
		return codec switch {
			"opus" => [TestBuilders.Opus.CreateOpusHeadPacket (), TestBuilders.Opus.CreateOpusTagsPacket (comment)],
			"vorbis" => [TestBuilders.Ogg.CreateIdentificationPacket (), TestBuilders.Ogg.CreateCommentPacket (comment), TestBuilders.Ogg.CreateSetupPacket ()],
			_ => [.. OggPageHelper.ExtractHeaderPackets (TestBuilders.OggFlac.CreateWithMetadata ("Link " + link), maxPackets: 2).Packets],
		};
	}

	// A packet of 200 bytes the codec reads as audio, marked with its number.
	static byte[] AudioPacket (string codec, int number)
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
			packet[i] = (byte)(number * 37 + i);
		return packet;
	}

	sealed class NonSeekableStream (byte[] data) : MemoryStream (data, writable: false)
	{
		public override bool CanSeek => false;
	}

	// Link 1 holds only its OpusHead page; the file then ends inside link 2's beginning-of-stream page. The cut page
	// starts the next link (RFC 3533 §4), so it is no header page of link 1 cut short: the stream read keeps it as the
	// bytes after link 1. The span save and the path save must agree on such a file, whichever way they decide.
	[TestMethod]
	[DataRow (10)]
	[DataRow (35)]
	public void CutNextLinkAfterAHeadOnlyLink_SpanAndPathSavesAgree (int cutAt)
	{
		var head = OggPageHelper.BuildOggPage ([TestBuilders.Opus.CreateOpusHeadPacket (channels: 2, preSkip: 0)], OggPageFlags.BeginOfStream, 0, 0x6001, 0);
		var next = OggPageHelper.BuildOggPage ([TestBuilders.Opus.CreateOpusHeadPacket (channels: 2, preSkip: 0)], OggPageFlags.BeginOfStream, 0, 0x6002, 0);
		byte[] original = [.. head, .. next.AsSpan (0, cutAt)];

		var spanFiles = new MockFileSystem ();
		var spanRead = OggOpusFile.Read (original);
		var span = spanRead.IsSuccess ? spanRead.File!.SaveToFile ("/span.opus", original, spanFiles) : default;

		var pathFiles = new MockFileSystem ();
		pathFiles.AddFile ("/in.opus", original);
		var pathRead = MediaFile.Read ("/in.opus", pathFiles);
		var path = pathRead.IsSuccess ? ((OggOpusFile)pathRead.File!).SaveToFile ("/path.opus", pathFiles) : default;

		Assert.AreEqual (spanRead.IsSuccess, pathRead.IsSuccess, "read");
		Assert.AreEqual (span.IsSuccess, path.IsSuccess, $"save: span {span.Error}, path {path.Error}");
		if (span.IsSuccess)
			CollectionAssert.AreEqual (spanFiles.ReadAllBytes ("/span.opus"), pathFiles.ReadAllBytes ("/path.opus"));
	}
}
