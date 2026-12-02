// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Text;
using TagLibSharp2.Core;
using TagLibSharp2.Tests.Image;
using TagLibSharp2.Tests.Kit;
using TagLibSharp2.Tests.Matroska;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// A save never throws on malformed input (#196): it writes the file, or returns a failure and writes nothing. Every
/// format's built file is mutated byte by byte (0x00 and 0xFF at each of its first bytes, and the 0xFFFFFFFF of a
/// streamed writer stamped at each offset), and every mutant that reads is saved on every save entry point: over its
/// source and to a path, sync and async, and from the bytes in memory where the format has that overload. A save that
/// reports success must also have written the file it read: the written file reads as the source did (its audio or
/// image properties and title), and it holds the source's payload, the bytes where a save of the unmutated file keeps
/// its longest run, but for a few header bytes a save may rewrite (review 4: a save that wrote an AIFF file's SSND empty reported success and passed a
/// test that looked only for throws).
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class SaveNeverThrowsTests
{
	// How far into each file the bytes are mutated: past every header and chunk size of the built files.
	const int Span = 96;

	static readonly Dictionary<string, Func<byte[]>> Extra = new () {
		[".wav"] = () => TestBuilders.Wav.CreateMinimal (soundBytes: 1024),
		[".aif"] = Aiff,
		// The review's aif-comm-19.aif: a COMM size of 19 in place of 18, so it takes the first byte of SSND's header.
		[".comm19.aif"] = () => {
			var aiff = Aiff ();
			BinaryPrimitives.WriteUInt32BigEndian (aiff.AsSpan (aiff.AsSpan ().IndexOf ("COMM"u8) + 4), 19);
			return aiff;
		},
		[".m4a"] = () => TestBuilders.Mp4.CreateMinimalM4a (Mp4CodecType.Aac),
		[".png"] = () => ImageTestBuilder.Png (ImageTestBuilder.Text ("Comment", "Old"), ImageTestBuilder.PngChunk ("prVt", SpanSaveKit.Sound (256))),
		[".gif"] = () => ImageTestBuilder.Concat (ImageTestBuilder.GifScreen (1, 1, flags: 0), ImageTestBuilder.GifComment ("Old"), ImageTestBuilder.GifImage (512), [0x3B]),
		[".jpg"] = () => ImageTestBuilder.Concat (
			[0xFF, 0xD8],
			ImageTestBuilder.JpegSegment (0xFE, "Old"u8.ToArray ()),
			ImageTestBuilder.JpegSegment (0xC0, [0x08, 0x00, 0x01, 0x00, 0x01, 0x01, 0x01, 0x11, 0x00]),
			ImageTestBuilder.JpegSegment (0xDA, [0x01, 0x01, 0x00, 0x00, 0x3F, 0x00]),
			SpanSaveKit.Sound (512).Select (b => b == 0xFF ? (byte)0x11 : b).ToArray (),
			[0xFF, 0xD9]),
		[".mkv"] = () => MatroskaFileTests.Matroska (MatroskaFileTests.Master (0x18538067,
			MatroskaFileTests.Master (0x1549A966, MatroskaFileTests.Element (0x4489, MatroskaFileTests.Float32 (1000f))),
			MatroskaFileTests.Master (0x1F43B675, MatroskaFileTests.Element (0xA3, SpanSaveKit.Sound (256))))),
		// Review 4's six formats with no fixture here; each carries pixels, or bytes after the image, past the mutated span.
		[".bmp"] = () => {
			var bmp = ImageTestBuilder.Bmp (4, 2, length: 54 + 24);
			BinaryPrimitives.WriteInt32LittleEndian (bmp.AsSpan (2), bmp.Length);
			BinaryPrimitives.WriteInt32LittleEndian (bmp.AsSpan (10), 54);
			SpanSaveKit.Sound (24).CopyTo (bmp, 54);
			return [.. bmp, .. SpanSaveKit.Sound (96)];
		},
		[".pcx"] = () => [.. ImageTestBuilder.Pcx (0, 0, 7, 7, planes: 1), .. SpanSaveKit.Sound (128)],
		[".pgm"] = () => [.. "P5\n8 8\n255\n"u8.ToArray (), .. SpanSaveKit.Sound (64), .. SpanSaveKit.Sound (96)],
		[".tif"] = () => [.. ImageTestBuilder.TiffImage (2, 3), .. new byte[64], .. SpanSaveKit.Sound (96)],
		[".dng"] = () => [.. ImageTestBuilder.TiffImage (2, 3, dng: true), .. new byte[64], .. SpanSaveKit.Sound (96)],
		[".svg"] = () => Encoding.UTF8.GetBytes (
			"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"2\" height=\"3\"><rect width=\"2\" height=\"3\" fill=\"#123456\"/>" +
			"<desc>a description long enough to run past the mutated span of the file</desc></svg>"),
	};

	// What the property finds on main as well, each an issue of its own: the mutated bytes, and what the save does. A
	// listed byte that stops failing is reported, so the fix takes its entry out.
	static readonly Dictionary<string, (int[] Offsets, string Why)> Known = new () {
		// Page 2 (the OpusTags page, at 47) with a broken capture pattern or header: the read finds the duration on
		// the audio page, and the save writes the two header pages without the audio page (#199).
		[".opus"] = ([47, 48, 49, 50, 70, 71, 72, 73, 74], "the save drops the audio page"),
		// The header object's size (16) or count (24-27), or its first child's GUID or size (43-53), cut the header
		// short: the save writes the header without the objects it did not read (#200).
		[".wma"] = ([16, 24, 25, 26, 27, 43, 44, 45, 46, 47, 48, 49, 50, 51, 52, 53], "the save drops the header objects it did not read"),
	};

	// Not gaps: a size the mutant changed makes the read take payload bytes for something else, and the save writes the
	// file it read. A chunk size that grows into, or stops short of, the next chunk has the bytes after it read as
	// chunks, whose sizes the save writes as the bytes they hold. (A FORM or RIFF size made smaller than its chunks is no
	// longer here: the bytes after the form are written after it as they were, #192 and #197.)
	static readonly Dictionary<string, (int[] Offsets, string Why)> ReadOtherwise = new () {
		[".aif"] = ([19, 45], "COMM grown into SSND (19), SSND 8 bytes short (45)"),
		[".comm19.aif"] = ([19], "COMM grown further into SSND (19)"),
	};

	// The fixtures whose bytes past the mutated span hold no run a save keeps: the whole file is header and tag. Their
	// saves are held to the read-back alone. Monkey's Audio and WavPack left this list when a save began to keep the
	// APEv2 tag's header (#217): their saves now keep a run of 16 bytes or more past the span.
	static readonly HashSet<string> NoPayloadPastSpan = [".mpc"];

	// Stereo, 16 bits, 1,024 bytes of sound: COMM counts its 256 frames.
	static byte[] Aiff ()
	{
		var aiff = TestBuilders.Aiff.CreateMinimal (soundBytes: 1024);
		BinaryPrimitives.WriteUInt32BigEndian (aiff.AsSpan (aiff.AsSpan ().IndexOf ("COMM"u8) + 10), 256);
		return aiff;
	}

	public static IEnumerable<object[]> Fixtures () =>
		SpanSaveKit.Fixtures.Keys.Concat (Extra.Keys).Select (fixture => new object[] { fixture });

	static byte[] Build (string fixture) => Extra.TryGetValue (fixture, out var build) ? build () : SpanSaveKit.Fixtures[fixture].Build ();

	[TestMethod]
	[DynamicData (nameof (Fixtures))]
	public async Task EveryMutant_SavesOrFailsWithoutThrowing (string fixture)
	{
		var valid = Build (fixture);
		var extension = Path.GetExtension (fixture);
		var payload = await Payload (valid, extension, fixture);
		var report = new StringBuilder ();
		var thrown = 0;
		var saves = 0;
		var knownSeen = new HashSet<int> ();
		foreach (var (offset, label, bytes) in Mutants (valid)) {
			foreach (var read in Reads) {
				var files = new MockFileSystem ();
				var source = "/in" + extension;
				files.AddFile (source, bytes);
				object? file;
				try {
					file = Open (read, source, bytes, files);
				} catch (Exception ex) when (ex is not AssertFailedException) {
					continue; // reads are another test's business; only files that read are saved
				}
				if (file is null)
					continue;
				var expected = Describe ((IMediaFile)file);

				foreach (var save in Saves) {
					if (save.StartsWith ("span", StringComparison.Ordinal) && !SpanSaveKit.HasSpanSave (file))
						continue;
					if (save.EndsWith ("in-place", StringComparison.Ordinal) && !SpanSaveKit.HasInPlaceSave (file, save.StartsWith ("sync", StringComparison.Ordinal)))
						continue;
					// Only the path saves write somewhere else; the span and in-place saves write over the source.
					var target = save.EndsWith ("path", StringComparison.Ordinal) ? "/out" + extension : source;
					var before = files.FileExists (target) ? files.ReadAllBytes (target) : null;
					saves++;
					try {
						var result = await Save (file, save, source, bytes, files);
						var after = files.FileExists (target) ? files.ReadAllBytes (target) : null;
						if (!result.IsSuccess && !SameBytes (before, after))
							Note ($"{label} {read} {save}: failed with \"{result.Error}\" and wrote {after?.Length} bytes");
						if (result.IsSuccess && WrittenFileDiffers (after!, extension, expected, payload is { } range ? bytes.AsSpan (range) : []) is { } differs) {
							if (Listed (fixture).Contains (offset))
								knownSeen.Add (offset);
							else
								Note ($"{label} {read} {save}: succeeded, and {differs}");
						}
					} catch (Exception ex) when (ex is not AssertFailedException) {
						Note ($"{label} {read} {save}: {ex.GetType ().Name}: {ex.Message}");
					}
				}

				(file as IDisposable)?.Dispose ();
			}
		}

		foreach (var gap in Listed (fixture).Where (o => !knownSeen.Contains (o)))
			Note ($"the listed byte {gap} no longer fails: take it out of Known or ReadOtherwise");

		Assert.AreEqual (0, thrown, $"{fixture}: {thrown} of {saves} saves threw, wrote on failure, or wrote a file unlike the one read:{report}");

		void Note (string line)
		{
			if (++thrown <= 8)
				report.Append ("\n  ").Append (line);
		}
	}

	// A file object made with a public parameterless constructor, with nothing read into it, is saved to a path, sync
	// and async: the save fails or writes, and never throws. (A new AiffFile threw "Cannot render invalid AIFF file".)
	public static IEnumerable<object[]> Constructible () =>
		typeof (MediaFile).Assembly.GetTypes ()
			.Where (type => typeof (IMediaFile).IsAssignableFrom (type) && !type.IsAbstract && type.GetConstructor (Type.EmptyTypes) is { IsPublic: true })
			.Select (type => new object[] { type.Name });

	[TestMethod]
	[DynamicData (nameof (Constructible))]
	public async Task NewFileObject_SaveFailsOrWritesWithoutThrowing (string typeName)
	{
		var type = typeof (MediaFile).Assembly.GetTypes ().Single (t => t.Name == typeName);
		var files = new MockFileSystem ();
		object file = Activator.CreateInstance (type)!;

		var sync = await SpanSaveKit.SavePath (file, "/new.bin", sync: true, files);
		var async = await SpanSaveKit.SavePath (file, "/new-async.bin", sync: false, files);

		Assert.IsTrue (sync.IsSuccess || !files.FileExists ("/new.bin"), typeName + ": a failed save wrote");
		Assert.IsTrue (async.IsSuccess || !files.FileExists ("/new-async.bin"), typeName + ": a failed save wrote");
	}

	static readonly string[] Reads = ["path", "data"];

	static readonly string[] Saves = ["sync-path", "async-path", "sync-source", "async-source", "span-sync", "span-async", "sync-in-place", "async-in-place"];

	static object? Open (string read, string source, byte[] bytes, MockFileSystem files)
	{
		var result = read == "path" ? MediaFile.Read (source, files) : MediaFile.ReadFromData (bytes, source);
		return result.IsSuccess ? result.File : null;
	}

	static Task<FileWriteResult> Save (object file, string save, string source, byte[] bytes, MockFileSystem files) => save switch {
		"sync-path" => SpanSaveKit.SavePath (file, "/out" + Path.GetExtension (source), sync: true, files),
		"async-path" => SpanSaveKit.SavePath (file, "/out" + Path.GetExtension (source), sync: false, files),
		"sync-source" => SpanSaveKit.SavePath (file, source, sync: true, files),
		"async-source" => SpanSaveKit.SavePath (file, source, sync: false, files),
		"span-sync" => SpanSaveKit.SaveSpan (file, source, bytes, sync: true, files),
		"span-async" => SpanSaveKit.SaveSpan (file, source, bytes, sync: false, files),
		"sync-in-place" => SpanSaveKit.SavePath (file, null, sync: true, files),
		_ => SpanSaveKit.SavePath (file, null, sync: false, files),
	};

	static string Describe (IMediaFile file) => EntryAgreement.Describe (file) + "/" + file.ImageProperties;

	// Null when the written file reads as the source did and holds the payload, else what differs.
	static IEnumerable<int> Listed (string fixture) =>
		(Known.TryGetValue (fixture, out var known) ? known.Offsets : []).Concat (ReadOtherwise.TryGetValue (fixture, out var other) ? other.Offsets : []);

	static string? WrittenFileDiffers (byte[] written, string extension, string expected, ReadOnlySpan<byte> payload)
	{
		var back = MediaFile.ReadFromData (written, "/back" + extension);
		var actual = back.IsSuccess ? Describe ((IMediaFile)back.File!) : "FAIL " + back.Error;
		(back.File as IDisposable)?.Dispose ();
		if (actual != expected)
			return $"the written file reads {actual}, the source {expected}";
		if (payload.IsEmpty)
			return null;
		if (!RewritesPageHeaders (extension))
			return written.AsSpan ().IndexOf (payload) < 0 ? $"the written file ({written.Length} bytes) does not hold the payload's {payload.Length} bytes whole" : null;
		var kept = Kept (written, payload);
		return kept < 0.5 ? $"the written file ({written.Length} bytes) holds {kept:P0} of the payload's {payload.Length} bytes" : null;
	}

	// An Ogg save rewrites every page header it copies (the serial, the sequence and the CRC), and in these small pages
	// those are inside the payload's run; every other format's save copies the payload as it is, and must hold it whole.
	static bool RewritesPageHeaders (string extension) => extension is ".ogg" or ".opus" or ".oga";

	// The share of the payload's 8-byte windows the written file holds anywhere: a payload copied whole is 1 and one
	// written empty (review 4's B1) is 0. Half is the Ogg bar because a save rewrites header bytes inside the run (an
	// Ogg page's serial and CRC), which in these small pages break more than a quarter of the windows.
	static double Kept (byte[] written, ReadOnlySpan<byte> payload)
	{
		const int Window = 8;
		var windows = new HashSet<ulong> ();
		for (var at = 0; at + Window <= written.Length; at++)
			windows.Add (BinaryPrimitives.ReadUInt64LittleEndian (written.AsSpan (at)));
		var count = payload.Length - Window + 1;
		var found = 0;
		for (var at = 0; at < count; at++) {
			if (windows.Contains (BinaryPrimitives.ReadUInt64LittleEndian (payload[at..])))
				found++;
		}

		return count <= 0 ? 1 : (double)found / count;
	}

	// Where the payload is: the longest run of the file that a save of the unmutated file keeps both as it is and with a
	// new title. That is the sound or the pixels, not a tag a title rewrites. A mutant's payload is its own bytes there:
	// sound a mutant changes is still sound, and a save copies it as it is.
	static async Task<Range?> Payload (byte[] valid, string extension, string fixture)
	{
		var kept = new List<byte[]> ();
		foreach (var retitle in new[] { false, true }) {
			var files = new MockFileSystem ();
			files.AddFile ("/valid" + extension, valid);
			var read = MediaFile.Read ("/valid" + extension, files);
			Assert.IsTrue (read.IsSuccess, read.Error);
			var file = (IMediaFile)read.File!;
			if (retitle && file.Tag is null)
				continue;
			if (retitle)
				file.Tag!.Title = "A title that rewrites the tag";
			var saved = await SpanSaveKit.SavePath (file, "/saved" + extension, sync: true, files);
			Assert.IsTrue (saved.IsSuccess, saved.Error);
			kept.Add (files.ReadAllBytes ("/saved" + extension));
		}

		// Past the mutated bytes, where no mutant changes the payload and a save must copy it whole; an Ogg save rewrites
		// page headers, and its payload is the longest run anywhere, held by half.
		var (bestStart, bestLength) = (0, 0);
		for (var start = RewritesPageHeaders (extension) ? 0 : Math.Min (Span + 3, valid.Length); start + bestLength < valid.Length; start++) {
			// Grow the run at this start while every saved file still holds it.
			var length = bestLength + 1;
			while (start + length <= valid.Length && KeptByAll (kept, valid.AsSpan (start, length)))
				(bestStart, bestLength) = (start, length++);
		}

		var listed = NoPayloadPastSpan.Contains (fixture);
		Assert.AreEqual (listed, bestLength < 16, $"{fixture}: the longest run a save keeps is {bestLength} bytes; NoPayloadPastSpan should {(listed ? "not " : "")}list it");
		return listed ? null : bestStart..(bestStart + bestLength);
	}

	static bool KeptByAll (List<byte[]> kept, ReadOnlySpan<byte> run)
	{
		foreach (var file in kept) {
			if (file.AsSpan ().IndexOf (run) < 0)
				return false;
		}

		return true;
	}

	static bool SameBytes (byte[]? a, byte[]? b) => a is null ? b is null : b is not null && a.AsSpan ().SequenceEqual (b);

	// 0x00 and 0xFF at each of the first Span bytes, and 0xFFFFFFFF over each 4 bytes there.
	static IEnumerable<(int Offset, string Label, byte[] Bytes)> Mutants (byte[] valid)
	{
		var end = Math.Min (valid.Length, Span);
		for (var offset = 0; offset < end; offset++) {
			foreach (var value in new byte[] { 0x00, 0xFF }) {
				if (valid[offset] == value)
					continue;
				var bytes = (byte[])valid.Clone ();
				bytes[offset] = value;
				yield return (offset, $"[{offset}]=0x{value:X2}", bytes);
			}

			if (offset + 4 <= valid.Length) {
				var stamped = (byte[])valid.Clone ();
				BinaryPrimitives.WriteUInt32LittleEndian (stamped.AsSpan (offset), uint.MaxValue);
				yield return (offset, $"[{offset}..+4]=0xFFFFFFFF", stamped);
			}
		}
	}
}
