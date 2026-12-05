// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Matroska;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.Tests.Kit;
using static TagLibSharp2.Tests.TestBuilders.Matroska;

namespace TagLibSharp2.Tests.Matroska;

/// <summary>
/// A track-flag save that moves later elements. Invariant: every Seek that named an element before
/// still names it, every Cues position follows its element at the width it needs, and a FlagEnabled
/// that is added leaves a DocTypeVersion of at least 2 (RFC 9559 sections 5.1.4.1.4, 6.3, 7, 16).
/// </summary>
public partial class MatroskaFileTests
{
	[TestMethod]
	public void Save_InsertWithoutAVoid_SeekThatCrossesAWidthBoundary_KeepsIt ()
	{
		// The Cues Seek holds 65534 in two bytes; three more octets need a third.
		var original = GrowLayout (cuesAt: 0xFFFE, secondClusterAt: -1, out _);
		var parsed = MatroskaFile.Read (original).File!;
		parsed.Tracks[0].IsEnabled = false;

		var saved = Save (parsed, original);

		AssertMovedCorrectly (original, saved);
		Assert.IsTrue (ReadSeeks (saved).Exists (entry => entry.Id == MatroskaIds.Cues && entry.Position == 0x10001));
	}

	[TestMethod]
	public void Save_InsertWithoutAVoid_CueThatCrossesAWidthBoundary_Widens ()
	{
		// The second Cluster is at 65533 with a two-byte CueClusterPosition.
		var original = GrowLayout (cuesAt: -1, secondClusterAt: 0xFFFD, out var markers);
		var parsed = MatroskaFile.Read (original).File!;
		parsed.Tracks[0].IsEnabled = false;

		var saved = Save (parsed, original);

		AssertSeeksLand (original, saved);
		var cues = CueValues (saved)[0xF1];
		Assert.AreEqual (0x10000ul, cues[1]);
		Assert.IsTrue (IsElementAt (saved, cues[1], MatroskaIds.Cluster));
		foreach (var marker in markers)
			Assert.AreEqual (1, CountOf (saved, marker));
		Assert.IsFalse (MatroskaFile.Read (saved).File!.Tracks[0].IsEnabled);
	}

	[TestMethod]
	public void Save_InsertWithoutAVoid_MovesCueCodecStateAndCueRefCluster ()
	{
		// CueCodecState (RFC 9559 §5.1.5.1.2.6) and CueRefCluster (§A.37) are Segment Positions.
		var info = SegmentInfo ("Codec");
		var tracks = TracksElement (AudioTrackEntry (1, 22050));
		var headLength = Master (MatroskaIds.SeekHead, Nesting.Concat (SeekEntry (MatroskaIds.Info, 0, 2), SeekEntry (MatroskaIds.Tracks, 0, 2), SeekEntry (MatroskaIds.Cues, 0, 2))).Length;
		var first = Master (MatroskaIds.Cluster, Nesting.Concat (Element (0xE7, new byte[] { 0 }), Element (0xA3, new byte[] { 0x81, 0, 0, 0x80, 0x01 })));
		var second = Master (MatroskaIds.Cluster, Nesting.Concat (Element (0xE7, new byte[] { 1 }), Element (0xA3, new byte[] { 0x81, 0, 0, 0x80, 0x02 })));
		var firstAt = headLength + info.Length + tracks.Length;
		var secondAt = firstAt + first.Length;
		var cuesAt = secondAt + second.Length;
		var cues = Cues (CuePoint (1, FixedWidth ((ulong)(secondAt), 2), Element (0xEA, FixedWidth ((ulong)(secondAt), 2)), Master (0xDB, Nesting.Concat (Element (0x96, new byte[] { 0 }), Element (0x97, FixedWidth ((ulong)(firstAt), 2))))));
		var head = Master (MatroskaIds.SeekHead, Nesting.Concat (SeekEntry (MatroskaIds.Info, (ulong)headLength, 2), SeekEntry (MatroskaIds.Tracks, (ulong)(headLength + info.Length), 2), SeekEntry (MatroskaIds.Cues, (ulong)cuesAt, 2)));
		var original = TrackFile (head, info, tracks, first, second, cues);
		var parsed = MatroskaFile.Read (original).File!;
		parsed.Tracks[0].IsEnabled = false;

		var saved = Save (parsed, original);

		AssertMovedCorrectly (original, saved);
		var values = CueValues (saved);
		Assert.AreEqual ((ulong)secondAt + 3, values[0xF1][0]);
		Assert.AreEqual ((ulong)secondAt + 3, values[0xEA][0]);
		Assert.AreEqual ((ulong)firstAt + 3, values[0x97][0]);
		Assert.IsTrue (IsElementAt (saved, values[0x97][0], MatroskaIds.Cluster));
	}

	[TestMethod]
	public void Save_UnknownSizeTracksWithoutRoom_SaysWhy ()
	{
		// The only Tracks has an unknown size, so it cannot be grown.
		var info = SegmentInfo ("U");
		var original = TrackFile (info, ElementOfUnknownSize (0x1654AE6B, AudioTrackEntry (1, 22050)), Master (0x1F43B675, ClusterMarker));
		var parsed = MatroskaFile.Read (original).File!;
		Assert.AreEqual (1, parsed.Tracks.Count);
		parsed.Tracks[0].IsEnabled = false;

		AssertFailure (parsed, new MockFileSystem (), "/unknown.mkv", original, "unknown size");
	}

	[TestMethod]
	public void Save_InsertedFlag_AddsAMissingDocTypeVersion ()
	{
		// An omitted DocTypeVersion is 1 (RFC 8794 §11.2.7). FlagEnabled has minver 2, and RFC 9559
		// section 7 requires DocTypeVersion to be at least the highest version of any element present.
		// The EBML header is outside the Segment, so growing it moves no Segment Position.
		var header = WithCrc (0x1A45DFA3, Nesting.Concat (Element (0x4282, "matroska"u8), Element (0x4285, new byte[] { 1 })));
		var original = Nesting.Concat (header, Master (0x18538067, TracksElement (AudioTrackEntry (1, 22050)), Void (3), Master (0x1F43B675, ClusterMarker)));
		var parsed = MatroskaFile.Read (original).File!;
		parsed.Tracks[0].IsEnabled = false;

		var saved = Save (parsed, original);

		Assert.AreEqual (original.Length + 4, saved.Length);
		AssertDocTypeVersion (saved, 2);
		Assert.IsFalse (MatroskaFile.Read (saved).File!.Tracks[0].IsEnabled);
		Assert.AreEqual (IndexOf (original, ClusterMarker) - SegmentBodyAt (original), IndexOf (saved, ClusterMarker) - SegmentBodyAt (saved), "no Segment Position moved");
	}

	[TestMethod]
	public void Save_InsertedFlag_ReplacesAnEmptyDocTypeVersion ()
	{
		// An empty DocTypeVersion takes its default of 1 (RFC 8794 §6.1).
		var header = Master (0x1A45DFA3, Nesting.Concat (Element (0x4282, "matroska"u8), Element (0x4287, Array.Empty<byte> ())));
		var original = Nesting.Concat (header, Master (0x18538067, TracksElement (AudioTrackEntry (1, 22050)), Void (3), Master (0x1F43B675, ClusterMarker)));
		var parsed = MatroskaFile.Read (original).File!;
		parsed.Tracks[0].IsEnabled = false;

		var saved = Save (parsed, original);

		Assert.AreEqual (original.Length + 1, saved.Length);
		AssertDocTypeVersion (saved, 2);
		Assert.IsFalse (MatroskaFile.Read (saved).File!.Tracks[0].IsEnabled);
	}

	[TestMethod]
	public void Save_InsertedFlag_WidensTheEbmlHeaderSize ()
	{
		// 123 header octets fit a one-octet size; the 4-octet DocTypeVersion makes 127, which needs two
		// (RFC 8794 section 6.1: all ones is reserved). The file grows by 5 and the size reads 40 7F.
		var docType = Element (0x4282, "matroska"u8);
		var filler = Element (0xEC, new byte[123 - docType.Length - 2]);
		var header = Master (0x1A45DFA3, Nesting.Concat (docType, filler));
		Assert.AreEqual (4 + 1 + 123, header.Length);
		var original = Nesting.Concat (header, Master (0x18538067, TracksElement (AudioTrackEntry (1, 22050)), Void (3), Master (0x1F43B675, ClusterMarker)));
		var parsed = MatroskaFile.Read (original).File!;
		parsed.Tracks[0].IsEnabled = false;

		var saved = Save (parsed, original);

		Assert.AreEqual (original.Length + 5, saved.Length);
		CollectionAssert.AreEqual (new byte[] { 0x1A, 0x45, 0xDF, 0xA3, 0x40, 0x7F }, saved.AsSpan (0, 6).ToArray ());
		AssertDocTypeVersion (saved, 2);
		Assert.IsFalse (MatroskaFile.Read (saved).File!.Tracks[0].IsEnabled);
	}

	[TestMethod]
	public void Save_InsertedFlag_ReplacesAWideEmptyDocTypeVersion ()
	{
		// An empty DocTypeVersion with an eight-octet size (10 octets) becomes 42 87 81 02, so the
		// header shrinks by 6.
		var wideEmpty = new byte[] { 0x42, 0x87, 0x01, 0, 0, 0, 0, 0, 0, 0 };
		var header = Master (0x1A45DFA3, Nesting.Concat (Element (0x4282, "matroska"u8), wideEmpty));
		var original = Nesting.Concat (header, Master (0x18538067, TracksElement (AudioTrackEntry (1, 22050)), Void (3), Master (0x1F43B675, ClusterMarker)));
		var parsed = MatroskaFile.Read (original).File!;
		parsed.Tracks[0].IsEnabled = false;

		var saved = Save (parsed, original);

		Assert.AreEqual (original.Length - 6, saved.Length);
		AssertDocTypeVersion (saved, 2);
		Assert.IsFalse (MatroskaFile.Read (saved).File!.Tracks[0].IsEnabled);
	}

	[TestMethod]
	public void Save_InPlaceFlag_LeavesAMissingDocTypeVersion ()
	{
		// The flag was already stored, so the file already declared what it needed.
		var header = Master (0x1A45DFA3, Element (0x4282, "matroska"u8));
		var original = Nesting.Concat (header, Master (0x18538067, TracksElement (AudioTrackEntry (1, 22050, TrackFlagEnabled (1)))));
		var parsed = MatroskaFile.Read (original).File!;
		parsed.Tracks[0].IsEnabled = false;

		var saved = Save (parsed, original);

		Assert.AreEqual (1, DifferingBytes (original, saved));
	}

	[TestMethod]
	public void Save_InsertedFlag_RaisesEveryDocTypeVersionCopy ()
	{
		// DocTypeVersion has maxOccurs 1 (RFC 8794 §11.2.7), so two copies are invalid. Every copy below 2
		// is raised, as every FlagEnabled copy is written, so no reader is left with an old value.
		// Rows: first copy, second copy, the two values expected after the insert. An empty copy means 1.
		var one = new byte[] { 0x42, 0x87, 0x81, 0x01 };
		var four = new byte[] { 0x42, 0x87, 0x81, 0x04 };
		var empty = new byte[] { 0x42, 0x87, 0x80 };
		foreach (var (first, second, expectFirst, expectSecond) in new[] {
			(one, four, 2ul, 4ul),
			(one, empty, 2ul, 2ul),
			(empty, empty, 2ul, 2ul) }) {
			var header = Master (0x1A45DFA3, Nesting.Concat (Element (0x4282, "matroska"u8), first, second));
			var original = Nesting.Concat (header, Master (0x18538067, TracksElement (AudioTrackEntry (1, 22050)), Void (3), Master (0x1F43B675, ClusterMarker)));
			var parsed = MatroskaFile.Read (original).File!;
			parsed.Tracks[0].IsEnabled = false;

			var saved = Save (parsed, original);

			var copies = DocTypeVersions (saved);
			Assert.AreEqual (2, copies.Count);
			Assert.AreEqual (expectFirst, copies[0]);
			Assert.AreEqual (expectSecond, copies[1]);
			Assert.IsFalse (MatroskaFile.Read (saved).File!.Tracks[0].IsEnabled);
		}
	}

	[TestMethod]
	public void Save_InsertWithoutAVoid_EveryClusterPositionFollowsItsCluster ()
	{
		// Three Clusters each store their own Segment Position (RFC 9559 section 5.1.3.2); the second
		// has a CRC-32. A missing FlagEnabled with no Void after Tracks moves all three. Each Position
		// must equal the Cluster's new offset, the blocks stay as they were, and the Cues follow.
		var info = SegmentInfo ("Clusters");
		var tracks = TracksElement (AudioTrackEntry (1, 22050));
		byte[][] Clusters (ulong[] at) => [
			Master (MatroskaIds.Cluster, Nesting.Concat (Element (0xE7, new byte[] { 0 }), Element (MatroskaIds.Position, FixedWidth ((ulong)((int)at[0]), 2)), Element (0xA3, new byte[] { 0x81, 0, 0, 0x80, 0x01 }))),
			WithCrc (MatroskaIds.Cluster, Nesting.Concat (Element (0xE7, new byte[] { 1 }), Element (MatroskaIds.Position, FixedWidth ((ulong)((int)at[1]), 2)), Element (0xA3, new byte[] { 0x81, 0, 1, 0x80, 0x02 }))),
			Master (MatroskaIds.Cluster, Nesting.Concat (Element (0xE7, new byte[] { 2 }), Element (MatroskaIds.Position, FixedWidth ((ulong)((int)at[2]), 2)), Element (0xA3, new byte[] { 0x81, 0, 2, 0x80, 0x03 }))),
		];
		byte[] Cues (ulong[] at) => Master (MatroskaIds.Cues, Nesting.Concat (CuePoint (0, FixedWidth ((ulong)((int)at[0]), 2)), CuePoint (1, FixedWidth ((ulong)((int)at[1]), 2)), CuePoint (2, FixedWidth ((ulong)((int)at[2]), 2))));
		var zero = new ulong[3];
		var at = new ulong[3];
		var offset = (ulong)(info.Length + tracks.Length + Cues (zero).Length);
		var probe = Clusters (zero);
		for (var i = 0; i < 3; i++) {
			at[i] = offset;
			offset += (ulong)probe[i].Length;
		}

		var original = TrackFile (Nesting.Concat (info, tracks, Cues (at)), Nesting.Concat (Clusters (at)));
		var before = ClusterStates (original);
		CollectionAssert.AreEqual (at, before.Select (c => c.At).ToArray ());
		CollectionAssert.AreEqual (at, before.Select (c => c.Stored).ToArray ());
		var parsed = MatroskaFile.Read (original).File!;
		parsed.Tracks[0].IsEnabled = false;

		var saved = Save (parsed, original);

		var after = ClusterStates (saved);
		Assert.AreEqual (3, after.Count);
		for (var i = 0; i < 3; i++) {
			Assert.IsTrue (after[i].At > at[i], FormattableString.Invariant ($"Cluster {i} moved"));
			Assert.AreEqual (after[i].At, after[i].Stored, FormattableString.Invariant ($"Cluster {i} Position"));
			CollectionAssert.AreEqual (before[i].Blocks, after[i].Blocks, FormattableString.Invariant ($"Cluster {i} blocks"));
		}

		CollectionAssert.AreEqual (after.Select (c => c.At).ToList (), CueValues (saved)[0xF1]);
		Assert.IsTrue (EveryCrcMatches (saved), "every CRC-32, including the second Cluster's, matches");
		Assert.IsFalse (MatroskaFile.Read (saved).File!.Tracks[0].IsEnabled);
	}

	[TestMethod]
	public void Save_InsertedFlagWhoseLaterElementsCannotMove_FailsAndWritesNothing ()
	{
		// No Void after Tracks, so adding FlagEnabled grows Tracks and moves everything after it. The
		// Cues hold a nine-octet CueClusterPosition, which cannot be moved, so the save must fail
		// rather than drop the flag, and the file must stay as it was.
		var info = SegmentInfo ("Flag");
		var tracks = TracksElement (AudioTrackEntry (1, 22050));
		var cues = Cues (CuePoint (0, new byte[9]));
		var cluster = Master (MatroskaIds.Cluster, Nesting.Concat (Element (0xE7, new byte[] { 0 }), Element (0xA3, new byte[] { 0x81, 0, 0, 0x80, 0x88 })));
		var original = TrackFile (info, tracks, cues, cluster);
		var parsed = MatroskaFile.Read (original).File!;
		Assert.IsTrue (parsed.Tracks[0].IsEnabled);
		parsed.Tracks[0].IsEnabled = false;
		var fs = new MockFileSystem ();
		fs.AddFile ("/flag.mkv", original);

		var saved = parsed.SaveToFile ("/flag.mkv", original, fs);

		Assert.IsFalse (saved.IsSuccess, "the flag cannot be added, so the save fails");
		StringAssert.Contains (saved.Error, "Cues");
		CollectionAssert.AreEqual (original, fs.ReadAllBytes ("/flag.mkv"));
		Assert.AreEqual (0, parsed.Render (original).Length);
	}

	/// <summary>Each top-level Cluster's Segment Position, its stored Position, and its other children.</summary>
	static List<(ulong At, ulong Stored, byte[] Blocks)> ClusterStates (byte[] file)
	{
		Assert.IsTrue (TrySegmentBody (file, out var body, out _));
		var found = new List<(ulong, ulong, byte[])> ();
		var offset = 0;
		while (offset < body.Length && EbmlReader.TryRead (body, offset, body.Length, out var element) && !element.UnknownSize) {
			if (element.Id == MatroskaIds.Cluster) {
				var stored = ulong.MaxValue;
				using var blocks = new MemoryStream ();
				var child = element.DataOffset;
				while (child < element.End && EbmlReader.TryRead (body, child, element.End, out var inner) && !inner.UnknownSize) {
					if (inner.Id == MatroskaIds.Position)
						stored = EbmlReader.ReadUInt (body.AsSpan (inner.DataOffset, (int)inner.DataLength));
					else if (inner.Id != MatroskaIds.Crc32)
						blocks.Write (body, inner.Position, inner.End - inner.Position);
					child = inner.End;
				}

				found.Add (((ulong)offset, stored, blocks.ToArray ()));
			}

			offset = element.End;
		}

		return found;
	}

	static List<ulong> DocTypeVersions (byte[] file)
	{
		Assert.IsTrue (EbmlReader.TryRead (file, 0, file.Length, out var header));
		var found = new List<ulong> ();
		var offset = header.DataOffset;
		while (offset < header.End && EbmlReader.TryRead (file, offset, header.End, out var child)) {
			if (child.Id == MatroskaIds.DocTypeVersion)
				found.Add (child.DataLength == 0 ? 1 : EbmlReader.ReadUInt (file.AsSpan (child.DataOffset, (int)child.DataLength)));
			offset = child.End;
		}

		return found;
	}

	static void AssertDocTypeVersion (byte[] file, ulong expected)
	{
		Assert.IsTrue (EbmlReader.TryRead (file, 0, file.Length, out var header));
		ulong? found = null;
		var offset = header.DataOffset;
		while (offset < header.End && EbmlReader.TryRead (file, offset, header.End, out var child)) {
			if (child.Id == MatroskaIds.DocTypeVersion)
				found = EbmlReader.ReadUInt (file.AsSpan (child.DataOffset, (int)child.DataLength));
			offset = child.End;
		}

		Assert.AreEqual (expected, found);
		if (EbmlReader.TryRead (file, header.DataOffset, header.End, out var first) && first.Id == MatroskaIds.Crc32)
			Assert.IsTrue (CrcMatches (file.AsSpan (header.DataOffset, (int)header.DataLength)), "EBML header CRC-32");
	}
}
