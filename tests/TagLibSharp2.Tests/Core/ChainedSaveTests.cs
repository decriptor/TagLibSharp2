// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Aiff;
using TagLibSharp2.Core;
using TagLibSharp2.Mp4;
using TagLibSharp2.Riff;
using TagLibSharp2.Tests.Matroska;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// #212: a file read from a path is edited and saved, and edited and saved again, from the same object, every save
/// after the first over the source, with each title long enough that the structure holding it, ahead of the payload in
/// most formats, outgrows any padding. Each save writes what a fresh read of the file on disk, given the same edit,
/// writes. An AIFF whose NAME chunk, or a WAV whose LIST INFO, sat ahead of the sound moved the sound on the first save
/// over the source (the edit writes the text after it), and the second save copied the sound from where the read had
/// found it: AIFF wrote other bytes in its place, WAV failed. On main as well. Every format with a path save is here:
/// the span-save fixtures (#179's chain tests cover them with shorter titles), AIFF and WAV with and without a chunk
/// ahead of the sound, MP4 and Matroska.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class ChainedSaveTests
{
	static readonly string[] Titles = ["One " + new string ('x', 8000), "Two", "Three " + new string ('y', 3000)];

	// How the first save is made: over the source by its path, or to another file. Every later save is over the source.
	static readonly string[] FirstSaves = ["source", "elsewhere"];

	static readonly bool[] Syncs = [true, false];

	static readonly Dictionary<string, Func<byte[]>> Shapes = new () {
		// A NAME chunk ahead of SSND, and a LIST INFO ahead of data: the edit drops each from there.
		[".name.aif"] = () => WithChunkAhead (TestBuilders.Aiff.CreateMinimal (soundBytes: 1024), "SSND"u8, [.. "NAME"u8, 0, 0, 0, 100, .. Enumerable.Repeat ((byte)'n', 100)], bigEndian: true),
		[".info.wav"] = () => WithChunkAhead (TestBuilders.Wav.CreateMinimal (soundBytes: 1024), "data"u8,
			[.. "LIST"u8, 112, 0, 0, 0, .. "INFO"u8, .. "INAM"u8, 100, 0, 0, 0, .. Enumerable.Repeat ((byte)'n', 100)], bigEndian: false),
		// The same, with 37 bytes after the form, which every save writes at the end (#192, #197).
		[".name-trail.aif"] = () => [.. Shapes![".name.aif"] (), .. Enumerable.Repeat ((byte)0xA5, 37)],
		[".info-trail.wav"] = () => [.. Shapes![".info.wav"] (), .. Enumerable.Repeat ((byte)0xA5, 37)],
		[".aif"] = () => TestBuilders.Aiff.CreateMinimal (soundBytes: 1024),
		[".wav"] = () => TestBuilders.Wav.CreateMinimal (soundBytes: 1024),
		[".m4a"] = () => TestBuilders.Mp4.CreateMinimalM4a (Mp4CodecType.Aac),
		[".mkv"] = () => MatroskaFileTests.Matroska (MatroskaFileTests.Master (0x18538067,
			MatroskaFileTests.Master (0x1549A966, MatroskaFileTests.Element (0x4489, MatroskaFileTests.Float32 (1000f))),
			MatroskaFileTests.Master (0x1F43B675, MatroskaFileTests.Element (0xA3, SpanSaveKit.Sound (256))))),
	};

	static byte[] Build (string fixture) => Shapes.TryGetValue (fixture, out var build) ? build () : SpanSaveKit.Fixtures[fixture].Build ();

	public static IEnumerable<object[]> Rows () =>
		from fixture in SpanSaveKit.Fixtures.Keys.Concat (Shapes.Keys)
		from first in FirstSaves
		from sync in Syncs
		select new object[] { fixture, first, sync };

	[TestMethod]
	[DynamicData (nameof (Rows))]
	public async Task EachSave_WritesWhatAFreshReadOfTheFileOnDiskWrites (string fixture, string first, bool sync)
	{
		var extension = Path.GetExtension (fixture);
		var source = "/in" + extension;
		var files = new MockFileSystem ();
		files.AddFile (source, Build (fixture));
		var read = MediaFile.Read (source, files);
		Assert.IsTrue (read.IsSuccess, read.Error);
		var file = (IMediaFile)read.File!;

		for (var i = 0; i < Titles.Length; i++) {
			var target = i == 0 && first == "elsewhere" ? "/else" + extension : source;
			var before = files.ReadAllBytes (source);
			Retitle (file, Titles[i]);

			var saved = await SpanSaveKit.SavePath (file, target, sync, files);

			Assert.IsTrue (saved.IsSuccess, $"save {i + 1}: {saved.Error}");
			CollectionAssert.AreEqual (await FreshSave (extension, before, Titles[i], sync), files.ReadAllBytes (target), $"save {i + 1}");
			var back = (IMediaFile)MediaFile.ReadFromData (files.ReadAllBytes (target), "/back" + extension).File!;
			Assert.AreEqual (Titles[i], back.Tag?.Title, $"save {i + 1}");
		}
	}

	// What a read of bytes, from a path, given the edit and saved over that path, writes.
	static async Task<byte[]> FreshSave (string extension, byte[] bytes, string title, bool sync)
	{
		var files = new MockFileSystem ();
		var path = "/fresh" + extension;
		files.AddFile (path, bytes);
		var file = (IMediaFile)MediaFile.Read (path, files).File!;
		Retitle (file, title);
		var saved = await SpanSaveKit.SavePath (file, path, sync, files);
		Assert.IsTrue (saved.IsSuccess, "fresh save: " + saved.Error);
		return files.ReadAllBytes (path);
	}

	// AIFF and WAV keep the text the edit sets in a chunk of their own (NAME or LIST INFO), MP4 in its tag.
	static void Retitle (IMediaFile file, string title)
	{
		switch (file) {
			case AiffFile aiff:
				aiff.Title = title;
				break;
			case WavFile wav:
				(wav.InfoTag ??= new RiffInfoTag ()).Title = title;
				break;
			case Mp4File mp4:
				mp4.Title = title;
				break;
			default:
				SpanSaveKit.Retitle (file, title);
				break;
		}
	}

	// The form with <paramref name="chunk"/> put ahead of the chunk named <paramref name="before"/>, and its size grown.
	static byte[] WithChunkAhead (byte[] form, ReadOnlySpan<byte> before, byte[] chunk, bool bigEndian)
	{
		var at = form.AsSpan ().IndexOf (before);
		byte[] grown = [.. form.AsSpan (0, at), .. chunk, .. form.AsSpan (at)];
		if (bigEndian)
			BinaryPrimitives.WriteUInt32BigEndian (grown.AsSpan (4), (uint)(grown.Length - 8));
		else
			BinaryPrimitives.WriteUInt32LittleEndian (grown.AsSpan (4), (uint)(grown.Length - 8));
		return grown;
	}
}
