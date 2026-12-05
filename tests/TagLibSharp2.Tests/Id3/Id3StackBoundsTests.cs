// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.IO.Compression;
using System.Text;
using TagLibSharp2.Aac;
using TagLibSharp2.Core;
using TagLibSharp2.Id3;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Mpeg;
using TagLibSharp2.Tests.Aac;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.Tests.Kit;

namespace TagLibSharp2.Tests.Id3;

/// <summary>
/// Stacked ID3 tags (#195), review round: a stack of tags of different versions merges as the outer tag's version, a
/// frame one tag repeats stays, and every read of a stack or a run of ID3v1 tags stays within the bounds a single tag
/// has: one inflation budget per read, no copy of the audio or the pictures it skips, no parse in detection, and an
/// ID3v1 run of at most 16 tags.
/// </summary>
[TestClass]
[DoNotParallelize]
[TestCategory ("Unit")]
[TestCategory ("Id3")]
public sealed class Id3StackBoundsTests
{
	const int MiB = 1024 * 1024;

	public static IEnumerable<object[]> CarrierNames () => Id3StackTests.Carriers.Select (carrier => new object[] { carrier });

	static string Path (string carrier) => "/in." + carrier;

	static byte[] Payload (string carrier) => carrier switch {
		"mp3" => AacTestBuilder.Mp3Frames (40),
		"aac" => AacTestBuilder.Adts (80),
		_ => Mpeg.MpegPsTestBuilder.ProgramStream (),
	};

	static byte[] Text (string text) => [0, .. Encoding.Latin1.GetBytes (text)];

	static byte[] Frame (string id, byte[] body, byte version) => TestBuilders.Id3v2.CreateFrame (id, body, version);

	static byte[] Tag (byte version, params byte[][] frames)
	{
		var body = Nesting.Concat (frames);
		return Nesting.Concat (TestBuilders.Id3v2.CreateHeader (version, (uint)body.Length), body);
	}

	static IMediaFile ReadData (byte[] bytes, string carrier) => (IMediaFile)MediaFile.ReadFromData (bytes, Path (carrier)).File!;

	static Id3v2Tag Id3v2 (IMediaFile file) => file switch {
		Mp3File m => m.Id3v2Tag!,
		AacFile a => a.Id3v2Tag!,
		MpegPsFile p => p.Id3v2Tag!,
		_ => throw new InvalidOperationException (file.GetType ().Name),
	};

	// The file a save of the file read from bytes writes after Title is set.
	static byte[] EditSave (byte[] bytes, string carrier)
	{
		var file = ReadData (bytes, carrier);
		using var owner = file as IDisposable;
		Id3v2 (file).Title = "Edited";
		return file switch {
			Mp3File m => m.Render (bytes).ToArray (),
			AacFile a => a.Render (bytes).ToArray (),
			MpegPsFile p => p.Render (bytes).ToArray (),
			_ => throw new InvalidOperationException (),
		};
	}

	static int Count (byte[] data, string id) => Bytes.Count (data, Encoding.ASCII.GetBytes (id));

	// --- Finding 1: a stack of tags of different versions merges as the outer tag's version.

	[TestMethod]
	[DynamicData (nameof (CarrierNames))]
	public void MixedVersions_V23DateUnderAV24Tag_IsItsTdrc (string carrier)
	{
		var bytes = Nesting.Concat (
			Tag (4, Frame ("TIT2", Text ("Outer"), 4)),
			Tag (3, Frame ("TIT2", Text ("Inner"), 3), Frame ("TALB", Text ("InnerAlbum"), 3), Frame ("TYER", Text ("1999"), 3),
				Frame ("TDAT", Text ("0102"), 3), Frame ("TIME", Text ("1234"), 3), Frame ("TORY", Text ("1985"), 3)),
			Payload (carrier));

		var file = ReadData (bytes, carrier);
		using var owner = file as IDisposable;
		Assert.AreEqual ("1999", Id3v2 (file).Year);
		Assert.AreEqual ("1999-02-01T12:34", Id3v2 (file).GetTextFrame ("TDRC"));

		var saved = Id3v2Tag.Read (EditSave (bytes, carrier)).Tag!;
		Assert.AreEqual (4, saved.Version);
		Assert.AreEqual ("1999-02-01T12:34", saved.GetTextFrame ("TDRC"));
		Assert.AreEqual ("1985", saved.GetTextFrame ("TDOR"));
		Assert.AreEqual ("InnerAlbum", saved.Album);
		foreach (var v23 in new[] { "TYER", "TDAT", "TIME", "TORY" })
			Assert.IsNull (saved.GetTextFrame (v23), $"{v23} written into a v2.4 tag");
	}

	[TestMethod]
	[DynamicData (nameof (CarrierNames))]
	public void MixedVersions_V24DateUnderAV23Tag_IsItsTyerTdatTime (string carrier)
	{
		var bytes = Nesting.Concat (
			Tag (3, Frame ("TIT2", Text ("Outer"), 3)),
			Tag (4, Frame ("TIT2", Text ("Inner"), 4), Frame ("TDRC", Text ("2001-02-03T04:05"), 4), Frame ("TDOR", Text ("1990-06"), 4)),
			Payload (carrier));

		var file = ReadData (bytes, carrier);
		using var owner = file as IDisposable;
		Assert.AreEqual ("2001", Id3v2 (file).Year);

		var saved = Id3v2Tag.Read (EditSave (bytes, carrier)).Tag!;
		Assert.AreEqual (3, saved.Version);
		Assert.AreEqual ("2001", saved.GetTextFrame ("TYER"));
		Assert.AreEqual ("0302", saved.GetTextFrame ("TDAT"));
		Assert.AreEqual ("0405", saved.GetTextFrame ("TIME"));
		Assert.AreEqual ("1990", saved.GetTextFrame ("TORY"));
		Assert.IsNull (saved.GetTextFrame ("TDRC"), "TDRC written into a v2.3 tag");
		Assert.IsNull (saved.GetTextFrame ("TDOR"), "TDOR written into a v2.3 tag");
	}

	[TestMethod]
	[DynamicData (nameof (CarrierNames))]
	public void MixedVersions_InvolvedPeople_AreTheOuterVersionsFrames (string carrier)
	{
		var pairs = Encoding.Latin1.GetBytes ("producer\0P\0engineer\0E");
		var musicians = Encoding.Latin1.GetBytes ("guitar\0G");
		var into24 = Nesting.Concat (
			Tag (4, Frame ("TIT2", Text ("Outer"), 4)),
			Tag (3, Frame ("IPLS", [0, .. pairs], 3)),
			Payload (carrier));
		var into23 = Nesting.Concat (
			Tag (3, Frame ("TIT2", Text ("Outer"), 3)),
			Tag (4, Frame ("TIPL", [0, .. pairs], 4), Frame ("TMCL", [0, .. musicians], 4)),
			Payload (carrier));

		var v24 = Id3v2Tag.Read (EditSave (into24, carrier)).Tag!;
		Assert.AreEqual ("TIPL", v24.InvolvedPeopleFrames.Single ().Id);
		Assert.AreEqual (2, v24.InvolvedPeopleFrames.Single ().Count);

		var v23 = Id3v2Tag.Read (EditSave (into23, carrier)).Tag!;
		Assert.AreEqual ("IPLS", v23.InvolvedPeopleFrames.Single ().Id);
		Assert.AreEqual (3, v23.InvolvedPeopleFrames.Single ().Count);
	}

	[TestMethod]
	[DynamicData (nameof (CarrierNames))]
	public void MixedVersions_AFrameThisLibraryDoesNotRead_IsKeptInTheOuterVersion (string carrier)
	{
		var mcdi = Enumerable.Range (0, 100).Select (i => (byte)i).ToArray ();
		var bytes = Nesting.Concat (
			Tag (4, Frame ("TIT2", Text ("Outer"), 4)),
			Tag (3, Frame ("TALB", Text ("Inner"), 3), Frame ("MCDI", mcdi, 3), Frame ("RVAD", [0, 16, 1, 2, 3, 4], 3)),
			Payload (carrier));

		var saved = EditSave (bytes, carrier);

		// As a single v2.3 tag keeps it: its body, under a v2.4 header. RVAD has no v2.4 form, so it is not written.
		Assert.AreEqual (1, Count (saved, "MCDI"));
		Assert.IsGreaterThanOrEqualTo (0, saved.AsSpan ().IndexOf (mcdi));
		Assert.AreEqual (0, Count (saved, "RVAD"), "a v2.3-only frame written into a v2.4 tag");
	}

	// --- Finding 2: a frame one tag repeats stays; the tags before it decide.

	[TestMethod]
	[DynamicData (nameof (CarrierNames))]
	public void RepeatsInOneInnerTag_AllStay (string carrier)
	{
		var date = Nesting.Concat (
			Tag (3, Frame ("TIT2", Text ("Outer"), 3)),
			Tag (3, Frame ("TYER", Text ("1999"), 3), Frame ("TDAT", Text ("0102"), 3), Frame ("TIME", Text ("1234"), 3)),
			Payload (carrier));
		var saved = Id3v2Tag.Read (EditSave (date, carrier)).Tag!;
		Assert.AreEqual ("1999", saved.GetTextFrame ("TYER"));
		Assert.AreEqual ("0102", saved.GetTextFrame ("TDAT"));
		Assert.AreEqual ("1234", saved.GetTextFrame ("TIME"));

		// Every repeatable frame this library does not read, twice with different identities in one tag, and once more
		// in the outer tag with the first identity, which wins.
		(string Id, byte[] First, byte[] Second)[] repeatable = [
			("RVA2", [.. "track\0"u8, 1, 0xFE, 0, 0], [.. "album\0"u8, 1, 0xFE, 0, 0]),
			("EQU2", [0, .. "a\0"u8, 0, 1, 0, 2], [0, .. "b\0"u8, 0, 1, 0, 2]),
			("LINK", [.. "TIT2http://a\0"u8], [.. "TIT2http://b\0"u8]),
			("SIGN", [1, 1, 2, 3], [1, 4, 5, 6]),
			("COMR", [0, .. "1\0"u8, 1], [0, .. "2\0"u8, 1]),
			("ENCR", [.. "o1\0"u8, 0x81], [.. "o2\0"u8, 0x82]),
			("GRID", [.. "g1\0"u8, 0x91], [.. "g2\0"u8, 0x92]),
			("AENC", [.. "a1\0"u8, 0, 0, 0, 0], [.. "a2\0"u8, 0, 0, 0, 0]),
			("USER", [0, .. "engone"u8], [0, .. "fretwo"u8]),
		];
		var inner = repeatable.SelectMany (r => new[] { Frame (r.Id, r.First, 4), Frame (r.Id, r.Second, 4) }).ToArray ();
		var outer = repeatable.Select (r => Frame (r.Id, r.First, 4)).Prepend (Frame ("TIT2", Text ("Outer"), 4)).ToArray ();
		var bytes = Nesting.Concat (Tag (4, outer), Tag (4, inner), Payload (carrier));

		var written = EditSave (bytes, carrier);
		foreach (var (id, first, second) in repeatable) {
			Assert.AreEqual (2, Count (written, id), $"{id}: the inner tag's second {id} is its own, the first repeats the outer one");
			Assert.IsGreaterThanOrEqualTo (0, written.AsSpan ().IndexOf (second), $"{id}: the inner tag's second {id} was dropped");
		}
	}

	// --- Finding 3: a windowed MP3 read of a stack or a run reads neither the audio nor a picture it skips.

	[TestMethod]
	public void Mp3StreamReads_OfAStack_ReadNeitherTheAudioNorASkippedPicture ()
	{
		var big = new Id3v2Tag (Id3v2Version.V23) { Album = "A" };
		big.AddPicture (new TagLibSharp2.Id3.Id3v2.Frames.PictureFrame ("image/jpeg", PictureType.FrontCover, "", new byte[4 * MiB]));
		var outer = new Id3v2Tag (Id3v2Version.V24) { Title = "Outer" }.Render (0).ToArray ();
		var withPicture = Nesting.Concat (outer, big.Render (0).ToArray (), AacTestBuilder.Mp3Frames (100));
		var withAudio = Nesting.Concat (outer, new Id3v2Tag (Id3v2Version.V23) { Album = "A" }.Render (0).ToArray (), AacTestBuilder.Mp3Frames (10_000));
		var bigInner = new Id3v2Tag (Id3v2Version.V23) { Album = "Big" };
		bigInner.AddPicture (new TagLibSharp2.Id3.Id3v2.Frames.PictureFrame ("image/jpeg", PictureType.FrontCover, "", new byte[64 * 1024]));
		var pastTheProbe = Nesting.Concat (outer, bigInner.Render (0).ToArray (), AacTestBuilder.Mp3Frames (10_000));
		var withRun = Nesting.Concat (outer, AacTestBuilder.Mp3Frames (10_000),
			new Id3v1Tag { Album = "V1Album" }.Render ().ToArray (), new Id3v1Tag { Title = "V1" }.Render ().ToArray (),
			new Id3v1Tag { Title = "V1Last" }.Render ().ToArray ());

		IMediaFile? read = null;
		var skip = Bounds.AllocatedBytes (() => read = (IMediaFile)MediaFile.Read (new MemoryStream (withPicture, writable: false), new MediaReadOptions { SkipPictures = true }, "x.mp3").File!);
		Assert.AreEqual ("A", read!.Tag!.Album);
		Assert.IsLessThan (MiB, skip, $"a SkipPictures read of a stack allocated {skip} bytes for a 4 MiB picture");

		var stack = Bounds.AllocatedBytes (() => read = (IMediaFile)MediaFile.Read (new MemoryStream (withAudio, writable: false), "x.mp3").File!);
		Assert.AreEqual ("A", read!.Tag!.Album);
		Assert.IsLessThan (MiB, stack, $"a read of a stack allocated {stack} bytes for 4 MiB of audio");

		// A stack longer than the window's 32 KB audio probe is read again with the window over all of it.
		var past = Bounds.AllocatedBytes (() => read = (IMediaFile)MediaFile.Read (new MemoryStream (pastTheProbe, writable: false), "x.mp3").File!);
		Assert.AreEqual ("Big", read!.Tag!.Album);
		Assert.HasCount (1, read!.Tag!.Pictures);
		Assert.AreEqual (ReadData (pastTheProbe, "mp3").AudioProperties!.Duration, read!.AudioProperties!.Duration);
		Assert.IsLessThan (MiB, past, $"a read of a stack past the probe allocated {past} bytes for 4 MiB of audio");

		var run = Bounds.AllocatedBytes (() => read = (IMediaFile)MediaFile.Read (new MemoryStream (withRun, writable: false), "x.mp3").File!);
		Assert.AreEqual ("V1Last", ((Mp3File)read!).Id3v1Tag!.Title);
		Assert.AreEqual ("V1Album", ((Mp3File)read!).Id3v1Tag!.Album);
		Assert.IsLessThan (MiB, run, $"a read of an ID3v1 run allocated {run} bytes for 4 MiB of audio");
	}

	[TestMethod]
	public void Mp3StreamRead_OfAStack_ReadsEachTagOnce ()
	{
		// The window that finds a stack goes on from the bytes it read, so a stack costs what one tag of its size costs,
		// plus its headers, which detection's two probes and the window's walk each read (about 13 bytes a tag each), and
		// the 256-byte tail read again. Reading the first 4 KB tag twice costs far more.
		foreach (var tags in new[] { 4, 16 }) {
			var stack = Nesting.Concat ([.. Enumerable.Range (0, tags).Select (i => {
				var tag = new Id3v2Tag (Id3v2Version.V24);
				tag.SetUserText ("T" + i.ToString (System.Globalization.CultureInfo.InvariantCulture), new string ('x', 4000));
				return tag.Render (0).ToArray ();
			})]);
			var one = new Id3v2Tag (Id3v2Version.V24);
			one.SetUserText ("T", new string ('x', stack.Length - 32));
			var single = one.Render (stack.Length - 10 - one.Render (0).Length + 10).ToArray ();
			var audio = AacTestBuilder.Mp3Frames (2_500);
			var bytes = Nesting.Concat (stack, audio);
			var alone = Nesting.Concat (single, audio);
			foreach (var async in new[] { false, true }) {
				long Read (byte[] data, int size)
				{
					using var inner = new MemoryStream (data);
					using var stream = new CountingStream (inner);
					var read = async
						? MediaFile.ReadAsync (stream, "x.mp3").GetAwaiter ().GetResult ()
						: MediaFile.Read (stream, "x.mp3");
					Assert.IsTrue (read.IsSuccess, read.Error);
					Assert.AreEqual (size, ((Mp3File)read.File!).Id3v2Size);
					return stream.BytesRead;
				}

				var stacked = Read (bytes, stack.Length);
				var oneTag = Read (alone, single.Length);
				Assert.AreEqual (stack.Length, single.Length);
				Assert.IsLessThanOrEqualTo (oneTag + tags * 48 + 256, stacked, $"{tags} tags, async {async}: a stack read {stacked} bytes, one tag of its size {oneTag}");
			}
		}
	}

	// --- Finding 4 and the run cap: an ID3v1 run is at most 16 tags; detection neither parses nor copies it.

	// A file whose last blocks are ID3v1 tags, the last of them titled B0..B(n-1); asRun false gives each block but the
	// last 16 the magic "XAG", so the file is as long and the reader reads the same bytes, but only 16 tags end it.
	static byte[] WithRun (string carrier, int blocks, bool asRun = true)
	{
		var tags = Enumerable.Range (0, blocks).Select (i => {
			var tag = new Id3v1Tag { Title = "B" + i.ToString (System.Globalization.CultureInfo.InvariantCulture), Album = i == blocks - 17 ? "Old" : null }.Render ().ToArray ();
			if (!asRun && i < blocks - 16)
				tag[0] = (byte)'X';
			return tag;
		});
		return Nesting.Concat ([new Id3v2Tag { Title = "T" }.Render (0).ToArray (), Payload (carrier), .. tags]);
	}

	[TestMethod]
	[DynamicData (nameof (CarrierNames))]
	public void LongId3v1Run_ReadsItsLast16Tags_InBoundedAllocation (string carrier)
	{
		foreach (var entry in new[] { "data", "stream", "skip" }) {
			IMediaFile Read (byte[] bytes) => entry switch {
				"data" => ReadData (bytes, carrier),
				"stream" => (IMediaFile)MediaFile.Read (new MemoryStream (bytes, writable: false), Path (carrier)).File!,
				_ => (IMediaFile)MediaFile.Read (new MemoryStream (bytes, writable: false), new MediaReadOptions { SkipPictures = true }, Path (carrier)).File!,
			};

			var file = Read (WithRun (carrier, 1024));
			var v1 = file switch { Mp3File m => m.Id3v1Tag, AacFile a => a.Id3v1Tag, MpegPsFile p => p.Id3v1Tag, _ => null };
			Assert.AreEqual ("B1023", v1!.Title, entry);
			Assert.IsNull (v1.Album, $"{entry}: a tag 17 back from the end is not the run's");
			(file as IDisposable)?.Dispose ();

			// What the run costs over a file as long that ends in 16 tags, at N and at 4N blocks: the same small amount,
			// however long the run (a reader's own windows over the file, the same for both, cancel out).
			long RunCost (int blocks)
			{
				var run = WithRun (carrier, blocks);
				var sixteen = WithRun (carrier, blocks, asRun: false);
				return Bounds.LeastAllocated (() => (Read (run) as IDisposable)?.Dispose ())
					- Bounds.LeastAllocated (() => (Read (sixteen) as IDisposable)?.Dispose ());
			}

			var n = RunCost (256);
			var fourN = RunCost (1024);
			Assert.IsLessThan (4096, n, $"{entry}: a run of 256 cost {n} bytes over 16 tags");
			Assert.IsLessThan (4096, fourN, $"{entry}: a run of 1024 cost {fourN} bytes over 16 tags");
		}
	}

	[TestMethod]
	public void Detection_OfALongId3v1Run_NeitherParsesNorCopiesIt ()
	{
		var n = WithRun ("aac", 2048);
		var fourN = WithRun ("aac", 8192);
		var mp3 = WithRun ("mp3", 8192);
		Assert.IsTrue (AacFile.IsValidFormat (fourN));

		var one = WithRun ("aac", 1);
		var span = Bounds.LeastAllocated (() => AacFile.IsValidFormat (fourN)) - Bounds.LeastAllocated (() => AacFile.IsValidFormat (n));
		// What a run costs detection over one ID3v1 tag: nothing parsed, so nothing more than the walk.
		var overOne = Bounds.LeastAllocated (() => AacFile.IsValidFormat (fourN)) - Bounds.LeastAllocated (() => AacFile.IsValidFormat (one));
		var mp3Span = Bounds.LeastAllocated (() => Mp3File.IsValidFormat (mp3));
		var detect = Bounds.LeastAllocated (() => MediaFile.DetectFormat (fourN)) - Bounds.LeastAllocated (() => MediaFile.DetectFormat (n));

		Assert.IsLessThan (1024, span, $"AacFile.IsValidFormat grew by {span} bytes from N to 4N");
		Assert.IsLessThan (256, overOne, $"AacFile.IsValidFormat of a run allocated {overOne} bytes more than of one tag");
		Assert.IsLessThan (4096, mp3Span, $"Mp3File.IsValidFormat allocated {mp3Span} bytes");
		Assert.IsLessThan (1024, detect, $"MediaFile.DetectFormat grew by {detect} bytes from N to 4N");
	}

	// --- Finding 5: a stack of many small tags costs a small multiple of its bytes.

	[TestMethod]
	[DynamicData (nameof (CarrierNames))]
	public void ManyEmptyOrTinyTags_AllocateASmallMultipleOfTheInput (string carrier)
	{
		byte[] empty = [(byte)'I', (byte)'D', (byte)'3', 3, 0, 0, 0, 0, 0, 0];
		var empties = Nesting.Concat ([.. Enumerable.Repeat (empty, 100_000), Payload (carrier)]);
		var tiny = Nesting.Concat ([.. Enumerable.Range (0, 20_000).Select (i =>
			TestBuilders.Id3v2.CreateTagWithFrames (4, ("TIT2", "t"))), Payload (carrier)]);

		Bounds.AssertAllocatesAtMost (4L * empties.Length, () => (ReadData (empties, carrier) as IDisposable)?.Dispose (), "100,000 empty tags");
		// Each one-frame tag reads its frame and text, about 20 times its 18 bytes; nothing grows faster than the tags.
		Bounds.AssertAllocatesAtMost (32L * tiny.Length, () => (ReadData (tiny, carrier) as IDisposable)?.Dispose (), "20,000 one-frame tags");
	}

	// --- Security 1: one inflation budget per read, across the whole stack (#275).

	static byte[] Deflate (byte[] data)
	{
		using var output = new MemoryStream ();
		using (var zlib = new ZLibStream (output, CompressionLevel.Optimal))
			zlib.Write (data);
		return output.ToArray ();
	}

	// count v2.3 tags, each one compressed TXXX of its own description that inflates to 15 MiB.
	static byte[] CompressedStack (string carrier, int count)
	{
		var tags = new List<byte[]> ();
		for (var i = 0; i < count; i++) {
			byte[] content = [0, .. Encoding.ASCII.GetBytes ("d" + i.ToString (System.Globalization.CultureInfo.InvariantCulture)), 0, .. Enumerable.Repeat ((byte)'a', 15 * MiB)];
			byte[] body = [(byte)(content.Length >> 24), (byte)(content.Length >> 16), (byte)(content.Length >> 8), (byte)content.Length, .. Deflate (content)];
			var frame = Frame ("TXXX", body, 3);
			frame[9] = 0x80;
			tags.Add (Tag (3, frame));
		}

		tags.Add (Payload (carrier));
		return Nesting.Concat ([.. tags]);
	}

	[TestMethod]
	[DynamicData (nameof (CarrierNames))]
	public void CompressedFramesAcrossAStack_InflateWithinOneBudgetPerRead (string carrier)
	{
		var n = CompressedStack (carrier, 4);
		var fourN = CompressedStack (carrier, 16);
		foreach (var skip in new[] { false, true }) {
			var options = new MediaReadOptions { SkipPictures = skip };
			long Read (byte[] bytes) => Bounds.AllocatedBytes (() =>
				(MediaFile.Read (new MemoryStream (bytes, writable: false), options, Path (carrier)).File as IDisposable)?.Dispose ());
			Read (n);
			var nBytes = Read (n);
			var fourNBytes = Read (fourN);
			Assert.IsLessThan ((long)InflateBudget.PerTag, fourNBytes - nBytes, $"skip {skip}: N {nBytes} bytes, 4N {fourNBytes} bytes");
		}
	}

	// A v2.3 tag under a v2.4 one, holding three compressed frames no branch reads, each inflating to 15 MiB: 45 MiB,
	// within the 64 MiB one read may inflate. Merged into the v2.4 tag, each is still compressed, so it is written as a
	// v2.4 compressed frame (ID3v2.4.0 §4.1.2: compression with a data length indicator) without inflating it again.
	static readonly string[] MergedIds = ["TIT2", "X001", "X002", "X003"];
	static readonly byte[] FifteenMiBSyncsafe = [0x07, 0x40, 0x00, 0x00];

	[TestMethod]
	public void CompressedUnknownFramesFromAV23Inner_SurviveTheMergeIntoV24 ()
	{
		var frames = new List<byte[]> ();
		foreach (var id in MergedIds[1..]) {
			var content = Enumerable.Repeat ((byte)'a', 15 * MiB).ToArray ();
			byte[] body = [(byte)(content.Length >> 24), (byte)(content.Length >> 16), (byte)(content.Length >> 8), (byte)content.Length, .. Deflate (content)];
			var frame = Frame (id, body, 3);
			frame[9] = 0x80;
			frames.Add (frame);
		}
		var outer = Tag (4, Frame ("TIT2", [3, (byte)'O', (byte)'u', (byte)'t'], 4));
		byte[] stack = [.. outer, .. Tag (3, [.. frames])];

		var merged = Id3v2Tag.ReadStack (stack, new InflateBudget (), out var tags).Tag!;
		var written = TagLibSharp2.Tests.Id3.Id3v2.Id3v2WrittenEncodingTests.WrittenFrames (merged.Render ().ToArray ());

		Assert.AreEqual (2, tags);
		var ids = written.Select (f => f.Id).ToArray ();
		CollectionAssert.AreEqual (MergedIds, ids);
		// The v2.4 data length indicator for 15 MiB (15,728,640) as a syncsafe integer: 07 40 00 00.
		CollectionAssert.AreEqual (FifteenMiBSyncsafe, written[1].Body.AsSpan (0, 4).ToArray ());
	}

	public static IEnumerable<object[]> CarriersOverAndUnder () =>
		Id3StackTests.Carriers.SelectMany (carrier => new[] { new object[] { carrier, true }, [carrier, false] });

	// A stack of tags, each one compressed TXXX "d<i>" that inflates to 15 MiB, in front of the payload and a run of three
	// ID3v1 tags, which fills the MP3 window's tail, so the MP3 read takes its whole-run pass.
	static byte[] CompressedStackWithRun (string carrier, int tags)
	{
		// MP3 audio past the window's 32 KB probe, so the window reads a tail of its own rather than the whole file.
		var stack = CompressedStack (carrier, tags);
		return Nesting.Concat (stack, carrier == "mp3" ? AacTestBuilder.Mp3Frames (200) : [],
			new Id3v1Tag { Title = "R0" }.Render ().ToArray (), new Id3v1Tag { Title = "R1" }.Render ().ToArray (), new Id3v1Tag { Title = "R2" }.Render ().ToArray ());
	}

	[TestMethod]
	[DynamicData (nameof (CarriersOverAndUnder))]
	public void StackedFramesPastOrWithinTheBudget_AreReadOnceWithinOneBudget (string carrier, bool over)
	{
		// Five frames of 15 MiB pass the 64 MiB a read inflates, four do not. Every stream read, whatever passes its window
		// takes, parses the tags once: it allocates what the one parse of the data read allocates, not that twice.
		var bytes = CompressedStackWithRun (carrier, over ? 5 : 4);
		var data = Bounds.AllocatedBytes (() => (ReadData (bytes, carrier) as IDisposable)?.Dispose ());
		foreach (var entry in new[] { "stream", "async-stream", "skip-stream" }) {
			IMediaFile? file = null;
			var allocated = Bounds.AllocatedBytes (() => file = entry switch {
				"stream" => (IMediaFile)MediaFile.Read (new MemoryStream (bytes, writable: false), Path (carrier)).File!,
				"async-stream" => (IMediaFile)MediaFile.ReadAsync (new MemoryStream (bytes, writable: false), Path (carrier)).GetAwaiter ().GetResult ().File!,
				_ => (IMediaFile)MediaFile.Read (new MemoryStream (bytes, writable: false), new MediaReadOptions { SkipPictures = true }, Path (carrier)).File!,
			});
			using var owner = file as IDisposable;
			var tag = Id3v2 (file!);
			for (var i = 0; i < 4; i++)
				Assert.IsNotNull (tag.GetUserText ("d" + i.ToString (System.Globalization.CultureInfo.InvariantCulture)), $"{entry}: frame {i} within the budget was not inflated");
			if (over)
				Assert.IsNull (tag.GetUserText ("d4"), $"{entry}: the frame past the budget was inflated");
			var v1 = file switch { Mp3File m => m.Id3v1Tag, AacFile a => a.Id3v1Tag, MpegPsFile p => p.Id3v1Tag, _ => null };
			Assert.AreEqual ("R2", v1?.Title, $"{entry}: the ID3v1 run");
			Assert.IsLessThan (data + 16L * MiB, allocated, $"{entry}: a stream read allocated {allocated} bytes, the data read {data}");
		}
	}

	public static IEnumerable<object[]> FallbackRows ()
	{
		foreach (var stacked in Both)
			foreach (var over in Both)
				yield return [stacked, over];
	}

	static readonly bool[] Both = [false, true];

	// count compressed TXXX frames "d<i>", each 15 MiB inflated, in one tag or one to a tag.
	static byte[] CompressedTags (int count, bool stacked)
	{
		var frames = new List<byte[]> ();
		for (var i = 0; i < count; i++) {
			byte[] content = [0, .. Encoding.ASCII.GetBytes ("d" + i.ToString (System.Globalization.CultureInfo.InvariantCulture)), 0, .. Enumerable.Repeat ((byte)'a', 15 * MiB)];
			byte[] body = [(byte)(content.Length >> 24), (byte)(content.Length >> 16), (byte)(content.Length >> 8), (byte)content.Length, .. Deflate (content)];
			var frame = Frame ("TXXX", body, 3);
			frame[9] = 0x80;
			frames.Add (frame);
		}

		return stacked ? Nesting.Concat ([.. frames.Select (frame => Tag (3, frame))]) : Tag (3, [.. frames]);
	}

	// MPEG-1 Layer III frames whose first holds a Xing header (frames and bytes flags) whose byte count runs past the
	// file, so the window's frame count cannot be trusted and the read falls back to the whole file.
	static byte[] AudioPastItsXingCount ()
	{
		var audio = AacTestBuilder.Mp3Frames (200);
		"Xing"u8.CopyTo (audio.AsSpan (36));
		audio[43] = 0x03;
		audio[47] = 200;
		audio[48] = 0x7F;
		audio[49] = 0xFF;
		audio[50] = 0xFF;
		audio[51] = 0xFF;
		return audio;
	}

	[TestMethod]
	[DynamicData (nameof (FallbackRows))]
	public void Mp3WholeFileFallback_ParsesTheTagsOnceWithinOneBudget (bool stacked, bool over)
	{
		// The window cannot trust the Xing frame count and reads the whole file: the tags it would have parsed first are
		// parsed once, there, within the read's one budget. Main parsed them in the window too, under a second budget.
		var bytes = Nesting.Concat (CompressedTags (over ? 5 : 4, stacked), AudioPastItsXingCount ());
		var data = Bounds.AllocatedBytes (() => (ReadData (bytes, "mp3") as IDisposable)?.Dispose ());
		foreach (var entry in new[] { "stream", "async-stream", "skip-stream" }) {
			IMediaFile? file = null;
			var allocated = Bounds.AllocatedBytes (() => file = entry switch {
				"stream" => (IMediaFile)MediaFile.Read (new MemoryStream (bytes, writable: false), "x.mp3").File!,
				"async-stream" => (IMediaFile)MediaFile.ReadAsync (new MemoryStream (bytes, writable: false), "x.mp3").GetAwaiter ().GetResult ().File!,
				_ => (IMediaFile)MediaFile.Read (new MemoryStream (bytes, writable: false), new MediaReadOptions { SkipPictures = true }, "x.mp3").File!,
			});
			using var owner = file as IDisposable;
			var tag = Id3v2 (file!);
			for (var i = 0; i < 4; i++)
				Assert.IsNotNull (tag.GetUserText ("d" + i.ToString (System.Globalization.CultureInfo.InvariantCulture)), $"{entry}: frame {i} within the budget was not inflated");
			if (over)
				Assert.IsNull (tag.GetUserText ("d4"), $"{entry}: the frame past the budget was inflated");
			Assert.IsNotNull (file!.AudioProperties, entry);
			Assert.IsLessThan (data + 16L * MiB, allocated, $"{entry}: a stream read allocated {allocated} bytes, the data read {data}");
		}
	}

	// --- Hostile rows: span saves of a stacked file, and a file that is only a run of ID3v1 tags.

	[TestMethod]
	[DynamicData (nameof (CarrierNames))]
	public void Hostile_SpanSavesOfAStackedFile_NeverThrow (string carrier)
	{
		var valid = Id3StackTests.Stacked (carrier);
		var files = new MockFileSystem ();
		files.AddFile (Path (carrier), valid);
		const int head = 400;

		void Save (byte[] data)
		{
			var file = (IMediaFile)MediaFile.Read (Path (carrier), files).File!;
			using var owner = file as IDisposable;
			file.Tag!.Title = "Edited";
			_ = file switch {
				Mp3File m => m.SaveToFile ("/out", data, files),
				AacFile a => a.SaveToFile ("/out", data, files),
				MpegPsFile p => p.SaveToFile ("/out", data, files),
				_ => throw new InvalidOperationException (),
			};
		}

		Hostile.ByteFlips (valid, Save, start: 0, length: head);
		Hostile.ByteFlips (valid, Save, start: valid.Length - 400, length: 400);
	}

	[TestMethod]
	public void Hostile_AFileThatIsOnlyARunOfId3v1Tags_NeverThrows ()
	{
		var valid = Nesting.Concat ([.. Enumerable.Range (0, 5).Select (i => new Id3v1Tag { Title = "R" + i.ToString (System.Globalization.CultureInfo.InvariantCulture) }.Render ().ToArray ())]);

		void ReadAll (byte[] data)
		{
			using var a = Mp3File.Read (data).File;
			using var b = MediaFile.Read (new MemoryStream (data, writable: false), "x.mp3").File as IDisposable;
			using var c = MediaFile.Read (new MemoryStream (data, writable: false), new MediaReadOptions { SkipPictures = true }, "x.mp3").File as IDisposable;
		}

		Hostile.EveryTruncation (valid, ReadAll);
		Assert.AreEqual ("R4", Mp3File.Read (valid).File!.Id3v1Tag!.Title);
	}
}
