// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Ogg;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.Xiph;

namespace TagLibSharp2.Tests.Ogg;

/// <summary>
/// #299: a save of a header-only Ogg stream (no audio pages after the headers) must keep the EOS flag
/// (RFC 3533 §4) on its last header page across Vorbis, Opus and Ogg FLAC, on every save entry and
/// whether the comment header fits on one page or spans several pages.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class OggHeaderOnlyEosTests
{
	static readonly string[] Codecs = ["vorbis", "opus", "flac"];
	static readonly string[] Edits = ["none", "title", "long-title"];
	static readonly string[] Saves = ["span-sync", "span-async", "path-sync", "path-async", "inplace-sync", "inplace-async"];

	public static IEnumerable<object[]> HeaderOnlyRows () =>
		from codec in Codecs
		from edit in Edits
		from save in Saves
		select new object[] { codec, edit, save };

	[TestMethod]
	[DynamicData (nameof (HeaderOnlyRows))]
	public async Task HeaderOnlyStream_KeepsEosOnLastPage (string codec, string edit, string save)
	{
		var original = CreateHeaderOnly (codec);
		var saved = await SaveAsync (original, Extension (codec), edit, save);

		var pages = ReadPages (saved);
		Assert.IsNotEmpty (pages, $"{codec}/{edit}/{save}: expected pages");
		Assert.IsTrue (pages[0].IsBeginOfStream, $"{codec}/{edit}/{save}: first page must be BOS");
		for (var i = 0; i < pages.Count - 1; i++)
			Assert.IsFalse (pages[i].IsEndOfStream, $"{codec}/{edit}/{save}: page {i} must not be EOS");
		Assert.IsTrue (pages[^1].IsEndOfStream, $"{codec}/{edit}/{save}: last page must be EOS");
		if (edit == "long-title")
			Assert.IsGreaterThan (2, pages.Count, $"{codec}/{edit}/{save}: long title must span multiple pages");

		// Span render and path save must produce identical bytes.
		if (save != "span-sync") {
			var spanSaved = await SaveAsync (original, Extension (codec), edit, "span-sync");
			CollectionAssert.AreEqual (spanSaved, saved, $"{codec}/{edit}/{save}: must match span save");
		}
	}

	[TestMethod]
	[DataRow ("vorbis")]
	[DataRow ("opus")]
	[DataRow ("flac")]
	public async Task StreamWithAudio_DoesNotSetEosOnHeaderPage (string codec)
	{
		var original = CreateWithAudio (codec);
		var pathSaved = await SaveAsync (original, Extension (codec), "title", "path-sync");
		var spanSaved = await SaveAsync (original, Extension (codec), "title", "span-sync");

		CollectionAssert.AreEqual (spanSaved, pathSaved, $"{codec}: path save must match span save");

		var pages = ReadPages (pathSaved);
		Assert.IsTrue (pages.Count >= 3, $"{codec}: expected header and audio pages");
		for (var i = 0; i < pages.Count - 1; i++)
			Assert.IsFalse (pages[i].IsEndOfStream, $"{codec}: non-final page {i} must not have EOS");
		Assert.IsTrue (pages[^1].IsEndOfStream, $"{codec}: final audio page must have EOS");
	}

	[TestMethod]
	[DataRow ("vorbis")]
	[DataRow ("opus")]
	[DataRow ("flac")]
	public async Task HeaderOnlyWithTrailingNonOggBytes_StillSetsEosOnLastHeaderPage (string codec)
	{
		// >= 27 zero bytes after the header pages have header[4] == 0 and segmentCount == 0,
		// so IsPageAt must check the "OggS" capture pattern and not mistake them for an audio page (#299).
		byte[] original = [.. CreateHeaderOnly (codec), .. new byte[32]];
		var spanSaved = await SaveAsync (original, Extension (codec), "title", "span-sync");
		var pathSaved = await SaveAsync (original, Extension (codec), "title", "path-sync");

		CollectionAssert.AreEqual (spanSaved, pathSaved, $"{codec}: path save must match span save");
		var headerOnlyBytes = spanSaved.AsSpan (0, spanSaved.Length - 32);
		var pages = ReadPages (headerOnlyBytes.ToArray ());
		Assert.IsNotEmpty (pages);
		Assert.IsTrue (pages[^1].IsEndOfStream, $"{codec}: last header page must carry EOS before non-OggS trailing bytes");
	}

	static byte[] CreateHeaderOnly (string codec) => codec switch {
		"vorbis" => TestBuilders.Ogg.CreateMinimalFile (),
		"opus" => CreateHeaderOnlyOpus (),
		"flac" => TestBuilders.OggFlac.CreateMinimal (),
		_ => throw new ArgumentOutOfRangeException (nameof (codec)),
	};

	static byte[] CreateHeaderOnlyOpus ()
	{
		var head = OggPageHelper.BuildOggPage (
			[TestBuilders.Opus.CreateOpusHeadPacket ()],
			OggPageFlags.BeginOfStream,
			0,
			0x12345678,
			0);
		var comment = new VorbisComment ("TagLibSharp2") { Title = "Header Only" }.Render ();
		var tagsPacket = new byte[8 + comment.Length];
		"OpusTags"u8.CopyTo (tagsPacket);
		comment.Span.CopyTo (tagsPacket.AsSpan (8));
		var tags = OggPageHelper.BuildOggPage (
			[tagsPacket],
			OggPageFlags.EndOfStream,
			0,
			0x12345678,
			1);
		return [.. head, .. tags];
	}

	static byte[] CreateWithAudio (string codec)
	{
		var headerOnly = CreateHeaderOnly (codec);
		var pages = ReadPages (headerOnly);
		var serial = pages[0].SerialNumber;
		// Clear EOS from last header page and append one audio page flagged EOS.
		var offset = 0;
		var lastOffset = 0;
		while (offset < headerOnly.Length) {
			var pageResult = OggPage.Read (headerOnly.AsSpan (offset));
			Assert.IsTrue (pageResult.IsSuccess);
			lastOffset = offset;
			offset += pageResult.BytesConsumed;
		}
		headerOnly[lastOffset + 5] &= unchecked((byte)~(byte)OggPageFlags.EndOfStream);
		headerOnly[lastOffset + 22] = 0;
		headerOnly[lastOffset + 23] = 0;
		headerOnly[lastOffset + 24] = 0;
		headerOnly[lastOffset + 25] = 0;
		var crc = OggCrc.Calculate (headerOnly.AsSpan (lastOffset));
		headerOnly[lastOffset + 22] = (byte)crc;
		headerOnly[lastOffset + 23] = (byte)(crc >> 8);
		headerOnly[lastOffset + 24] = (byte)(crc >> 16);
		headerOnly[lastOffset + 25] = (byte)(crc >> 24);

		var audioPacket = codec == "flac" ? new byte[] { 0xFF, 0xF8, 0x00, 0x00 } : new byte[] { 0x01, 0x02, 0x03, 0x04 };
		var audioPage = OggPageHelper.BuildOggPage (
			[audioPacket],
			OggPageFlags.EndOfStream,
			1024,
			serial,
			(uint)pages.Count);
		return [.. headerOnly, .. audioPage];
	}

	static string Extension (string codec) => codec switch {
		"vorbis" => ".ogg",
		"opus" => ".opus",
		"flac" => ".oga",
		_ => throw new ArgumentOutOfRangeException (nameof (codec)),
	};

	static async Task<byte[]> SaveAsync (byte[] original, string ext, string edit, string save)
	{
		var fs = new MockFileSystem ();
		var src = "/in" + ext;
		var dst = "/out" + ext;
		fs.AddFile (src, original);

		var result = MediaFile.Read (src, fs);
		Assert.IsTrue (result.IsSuccess, result.Error);
		using var media = (IMediaFile)result.File!;

		switch (edit) {
			case "none":
				break;
			case "title":
				media.Tag!.Title = "Updated";
				break;
			case "long-title":
				media.Tag!.Title = new string ('x', 70_000);
				break;
			default:
				throw new ArgumentOutOfRangeException (nameof (edit));
		}

		FileWriteResult writeResult;
		string target;
		switch (save) {
			case "span-sync":
				target = dst;
				writeResult = media switch {
					OggVorbisFile f => f.SaveToFile (dst, original, fs),
					OggOpusFile f => f.SaveToFile (dst, original, fs),
					OggFlacFile f => f.SaveToFile (dst, original, fs),
					_ => throw new InvalidOperationException (),
				};
				break;
			case "span-async":
				target = dst;
				writeResult = media switch {
					OggVorbisFile f => await f.SaveToFileAsync (dst, original, fs),
					OggOpusFile f => await f.SaveToFileAsync (dst, original, fs),
					OggFlacFile f => await f.SaveToFileAsync (dst, original, fs),
					_ => throw new InvalidOperationException (),
				};
				break;
			case "path-sync":
				target = dst;
				writeResult = media switch {
					OggVorbisFile f => f.SaveToFile (dst, fs),
					OggOpusFile f => f.SaveToFile (dst, fs),
					OggFlacFile f => f.SaveToFile (dst, fs),
					_ => throw new InvalidOperationException (),
				};
				break;
			case "path-async":
				target = dst;
				writeResult = media switch {
					OggVorbisFile f => await f.SaveToFileAsync (dst, fs),
					OggOpusFile f => await f.SaveToFileAsync (dst, fs),
					OggFlacFile f => await f.SaveToFileAsync (dst, fs),
					_ => throw new InvalidOperationException (),
				};
				break;
			case "inplace-sync":
				target = src;
				writeResult = media switch {
					OggVorbisFile f => f.SaveToFile (fs),
					OggOpusFile f => f.SaveToFile (fs),
					OggFlacFile f => f.SaveToFile (fs),
					_ => throw new InvalidOperationException (),
				};
				break;
			case "inplace-async":
				target = src;
				writeResult = media switch {
					OggVorbisFile f => await f.SaveToFileAsync (fs),
					OggOpusFile f => await f.SaveToFileAsync (fs),
					OggFlacFile f => await f.SaveToFileAsync (fs),
					_ => throw new InvalidOperationException (),
				};
				break;
			default:
				throw new ArgumentOutOfRangeException (nameof (save));
		}

		Assert.IsTrue (writeResult.IsSuccess, $"{ext}/{edit}/{save}: {writeResult.Error}");
		return fs.ReadAllBytes (target);
	}

	static List<OggPage> ReadPages (byte[] data)
	{
		var pages = new List<OggPage> ();
		var offset = 0;
		while (offset < data.Length) {
			var res = OggPage.Read (data.AsSpan (offset), validateCrc: true);
			Assert.IsTrue (res.IsSuccess, $"Invalid Ogg page at {offset}: {res.Error}");
			pages.Add (res.Page);
			offset += res.BytesConsumed;
		}
		return pages;
	}
}
