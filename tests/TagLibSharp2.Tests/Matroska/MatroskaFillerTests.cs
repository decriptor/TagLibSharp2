// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Matroska;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.Tests.Kit;

namespace TagLibSharp2.Tests.Matroska;

/// <summary>
/// Bytes that are not an element inside a Segment (a live recording puts 0x0A filler after the unknown Segment size,
/// as the Matroska test suite's test4.mkv does) are skipped on every entry point, so a path or stream read reports the
/// tracks a read from memory reports (#208).
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Matroska")]
public class MatroskaFillerTests
{
	static byte[] Float (double value)
	{
		var bytes = BitConverter.GetBytes (value);
		if (BitConverter.IsLittleEndian)
			Array.Reverse (bytes);
		return bytes;
	}

	static byte[] Tracks () => Nesting.EbmlElement (MatroskaIds.Tracks, Nesting.Concat (
		Nesting.EbmlElement (0xAE, Nesting.Concat (
			Nesting.EbmlElement (0xD7, [1]), Nesting.EbmlElement (0x83, [1]), Nesting.EbmlElement (0x86, "V_THEORA"u8),
			Nesting.EbmlElement (0xE0, Nesting.Concat (Nesting.EbmlElement (0xB0, [0x05, 0x00]), Nesting.EbmlElement (0xBA, [0x02, 0xD0]))))),
		Nesting.EbmlElement (0xAE, Nesting.Concat (
			Nesting.EbmlElement (0xD7, [2]), Nesting.EbmlElement (0x83, [2]), Nesting.EbmlElement (0x86, "A_VORBIS"u8),
			Nesting.EbmlElement (0xE1, Nesting.Concat (Nesting.EbmlElement (0xB5, Float (44100)), Nesting.EbmlElement (0x9F, [2])))))));

	// An unknown-size Segment, `filler` bytes of `pattern` (0x0A by default), then Info, Tracks and a Cluster.
	static byte[] File (int filler, byte[]? pattern = null) => Nesting.Concat (
		Nesting.EbmlElement (0x1A45DFA3, Nesting.EbmlElement (MatroskaIds.DocType, "matroska"u8)),
		[0x18, 0x53, 0x80, 0x67, 0xFF],
		Enumerable.Range (0, filler).Select (i => (pattern ?? [0x0A])[i % (pattern ?? [0x0A]).Length]).ToArray (),
		Nesting.EbmlElement (MatroskaIds.Info, Nesting.EbmlElement (MatroskaIds.TimestampScale, [0x0F, 0x42, 0x40])),
		Tracks (),
		Nesting.EbmlElement (MatroskaIds.Cluster, Nesting.EbmlElement (0xE7, [0x00])));

	static readonly int[] Fillers = [0, 134, 70_000];

	public static IEnumerable<object[]> Cases =>
		from filler in Fillers
		from entry in SkipPicturesFixtures.Entries
		select new object[] { filler, entry };

	[TestMethod]
	[DynamicData (nameof (Cases))]
	public void FillerInTheSegment_IsSkippedOnEveryEntryPoint (int filler, string entry)
	{
		var read = SkipPicturesFixtures.Read (File (filler), "a.mkv", entry, skip: false);

		Assert.IsTrue (read.IsSuccess, read.Error);
		var file = (IMediaFile)read.File!;
		Assert.AreEqual (MediaTypes.Audio | MediaTypes.Video, file.MediaTypes);
		Assert.AreEqual ("Vorbis", file.AudioProperties!.Codec);
		Assert.AreEqual ("Theora 1280x720", $"{file.VideoProperties!.Value.Codec} {file.VideoProperties.Value.Width}x{file.VideoProperties.Value.Height}");
	}

	// Filler after the first element: where review 3 put it in at.mka (after the first element, before the Cluster,
	// after the last Cluster, and both), as 0x0A and as 0x00, in a known-size and an unknown-size Segment.
	static byte[] Placed (string place, byte fill, bool knownSize)
	{
		var filler = Enumerable.Repeat (fill, 40).ToArray ();
		var info = Nesting.EbmlElement (MatroskaIds.Info, Nesting.EbmlElement (MatroskaIds.TimestampScale, [0x0F, 0x42, 0x40]));
		var cluster = Nesting.EbmlElement (MatroskaIds.Cluster, Nesting.EbmlElement (0xE7, [0x00]));
		var body = place switch {
			"after the first element" => Nesting.Concat (info, filler, Tracks (), cluster),
			"before the Cluster" => Nesting.Concat (info, Tracks (), filler, cluster),
			"after the last Cluster" => Nesting.Concat (info, Tracks (), cluster, filler),
			_ => Nesting.Concat (info, filler, Tracks (), cluster, filler),
		};
		return Nesting.Concat (
			Nesting.EbmlElement (0x1A45DFA3, Nesting.EbmlElement (MatroskaIds.DocType, "matroska"u8)),
			knownSize ? Nesting.EbmlElement (MatroskaIds.Segment, body) : Nesting.Concat ([0x18, 0x53, 0x80, 0x67, 0xFF], body));
	}

	static readonly string[] Placements = ["after the first element", "before the Cluster", "after the last Cluster", "both"];
	static readonly string[] SaveEntries = ["data", "path"];
	static readonly byte[] Fills = [0x0A, 0x00];
	static readonly bool[] KnownSizes = [true, false];

	public static IEnumerable<object[]> PlacedCases =>
		from place in Placements
		from fill in Fills
		from known in KnownSizes
		from entry in SaveEntries
		select new object[] { place, fill, known, entry };

	// The save walks the Segment with the read's rule, so filler anywhere is kept as it is, where the save used to be
	// refused once an element had been seen: a save with no edit writes the file back, and a title edit reads back
	// with the tracks and every filler byte (review 3, #208).
	[TestMethod]
	[DynamicData (nameof (PlacedCases))]
	public async Task FillerAfterAnElement_IsKeptBySaves (string place, byte fill, bool knownSize, string entry)
	{
		var original = Placed (place, fill, knownSize);
		foreach (var title in new[] { null, "New title" }) {
			var files = new MockFileSystem ();
			files.AddFile ("/a.mkv", original);
			var file = (MatroskaFile)SkipPicturesFixtures.Read (original, "a.mkv", entry, skip: false, files).File!;
			if (title is not null)
				file.Tag.Title = title;

			var saved = entry == "path" ? await file.SaveToFileAsync ("/a.mkv", files) : file.SaveToFile ("/a.mkv", original, files);

			Assert.IsTrue (saved.IsSuccess, saved.Error);
			var bytes = files.ReadAllBytes ("/a.mkv");
			if (title is null) {
				CollectionAssert.AreEqual (original, bytes, "a save with no edit changed the file");
				continue;
			}

			var again = MatroskaFile.Read (bytes).File!;
			Assert.AreEqual (title, again.Tag.Title);
			Assert.AreEqual ("Vorbis", ((IMediaFile)again).AudioProperties!.Codec);
			Assert.AreEqual (place == "both" ? 2 : 1, Runs (original, fill), "filler runs in the file");
			Assert.AreEqual (Runs (original, fill), Runs (bytes, fill), "filler runs kept");
		}
	}

	// Runs of at least 40 fill bytes: each filler run, with any fill byte an element ends with beside it.
	static int Runs (byte[] bytes, byte fill)
	{
		var runs = 0;
		var length = 0;
		foreach (var b in bytes) {
			length = b == fill ? length + 1 : 0;
			if (length == 40)
				runs++;
		}

		return runs;
	}

	// The save's walk peeks at most 12 bytes at each filler offset and copies each piece once, so a hostile Segment of
	// alternating junk and Voids after its first element saves in reads that grow with the file.
	[TestMethod]
	[DataRow (10_000)]
	[DataRow (100_000)]
	public void AlternatingJunkAndElements_SaveLinearly (int size)
	{
		var info = Nesting.EbmlElement (MatroskaIds.Info, Nesting.EbmlElement (MatroskaIds.TimestampScale, [0x0F, 0x42, 0x40]));
		var file = Nesting.Concat (
			Nesting.EbmlElement (0x1A45DFA3, Nesting.EbmlElement (MatroskaIds.DocType, "matroska"u8)),
			[0x18, 0x53, 0x80, 0x67, 0xFF], info, Enumerable.Range (0, size).Select (i => JunkThenVoid[i % 3]).ToArray ());
		var files = new CountingFileSystem ();
		files.AddFile ("/a.mkv", file);
		var read = MatroskaFile.ReadFromFile ("/a.mkv", files).File!;
		read.Tag.Title = "T";
		var before = files.BytesRead;

		var saved = read.SaveToFile ("/a.mkv", files);

		Assert.IsTrue (saved.IsSuccess, saved.Error);
		Assert.IsLessThanOrEqualTo (20L * file.Length, files.BytesRead - before, $"{files.BytesRead - before} bytes read to save a {file.Length}-byte file");
	}

	// The skip reads the filler a window at a time: the bytes a stream read reads grow with the filler, not faster.
	// 81 01 02 repeated: every third offset is an element header whose 8-byte size runs past the Segment, so the skip
	// passes it over without reading the window again.
	static readonly byte[] OversizeHeaders = [0x81, 0x01, 0x02];

	[TestMethod]
	[DataRow (false)]
	[DataRow (true)]
	public void FillerSkip_ReadsLinearly (bool oversizeHeaders)
	{
		var pattern = oversizeHeaders ? OversizeHeaders : null;
		long BytesRead (int filler)
		{
			using var counting = new CountingStream (new MemoryStream (File (filler, pattern), writable: false));
			Assert.IsTrue (MediaFile.Read (counting, "a.mkv").IsSuccess);
			return counting.BytesRead;
		}

		var one = BytesRead (100_000);
		var four = BytesRead (400_000);

		Assert.IsLessThan (5 * one, four, $"{one} bytes read for 100,000 filler bytes, {four} for 400,000");
		// About one pass over the file: a 12-byte peek at every offset would read twelve times the filler.
		Assert.IsLessThan (2L * File (400_000, pattern).Length, four);
	}

	// One junk byte, then a 2-byte Void (0xEC, size 0), over and over: every junk byte starts a resync whose element is
	// one byte on. Each resync must read about as far as it scans, not a fixed window, or a hostile file of n bytes
	// makes a read of n / 3 windows.
	static readonly byte[] JunkThenVoid = [0x0A, 0xEC, 0x80];

	static readonly int[] AlternatingSizes = [10_000, 100_000, 1_000_000];
	static readonly string[] AlternatingEntries = ["path", "stream", "skip-pictures stream"];

	public static IEnumerable<object[]> AlternatingCases =>
		from size in AlternatingSizes
		from entry in AlternatingEntries
		select new object[] { size, entry };

	[TestMethod]
	[DynamicData (nameof (AlternatingCases))]
	public void AlternatingJunkAndElements_ReadLinearly (int size, string entry)
	{
		var file = File (size, JunkThenVoid);
		long bytesRead;
		if (entry == "path") {
			var files = new CountingFileSystem ();
			files.AddFile ("/a.mkv", file);
			Assert.IsTrue (MediaFile.Read ("/a.mkv", files).IsSuccess);
			bytesRead = files.BytesRead;
		} else {
			using var counting = new CountingStream (new MemoryStream (file, writable: false));
			var options = new MediaReadOptions { SkipPictures = entry == "skip-pictures stream" };
			Assert.IsTrue (MediaFile.Read (counting, options, "a.mkv").IsSuccess);
			bytesRead = counting.BytesRead;
		}

		// Every 3 bytes: a 12-byte peek at the junk byte, a short resync read, a 12-byte peek at the Void and its copy.
		Assert.IsLessThanOrEqualTo (16L * file.Length, bytesRead, $"{bytesRead} bytes read for a {file.Length}-byte file");
	}
}
