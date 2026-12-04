// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Matroska;

namespace TagLibSharp2.Tests.Matroska;

/// <summary>
/// A file sets how many Tags it holds, so a save is not quadratic in them but O(n log n) comparisons (#244): a save keeps
/// an emptied Tag only where the bytes it rewrites hold the same empty Tag, which it finds in a multiset by content, each
/// Tag rendered once.
/// </summary>
public partial class MatroskaFileTests
{
	static readonly byte[] EmptyTag = Master (0x7373, Master (0x63C0, Array.Empty<byte> ()));

	// 2^doublings different suffixes of 4 * doublings printable bytes that leave FNV-1a (32-bit) in the same state from
	// state, found by chaining colliding 4-byte blocks (Joux's multicollision): what a file can do to an unkeyed hash. A
	// lookup must not depend on a hash an input can choose.
	static List<byte[]> FnvMulticollision (uint state, int doublings)
	{
		static uint Step (uint hash, ReadOnlySpan<byte> bytes)
		{
			foreach (var value in bytes)
				hash = (hash ^ value) * 16777619u;
			return hash;
		}

		var random = new Random (244);
		var pairs = new List<(byte[] A, byte[] B)> ();
		for (var d = 0; d < doublings; d++) {
			var seen = new Dictionary<uint, byte[]> ();
			while (true) {
				var block = new byte[4];
				for (var i = 0; i < 4; i++)
					block[i] = (byte)random.Next (0x21, 0x7F);
				var next = Step (state, block);
				if (seen.TryGetValue (next, out var other) && !other.AsSpan ().SequenceEqual (block)) {
					pairs.Add ((other, block));
					state = next;
					break;
				}

				seen[next] = block;
			}
		}

		var suffixes = new List<byte[]> { Array.Empty<byte> () };
		foreach (var (a, b) in pairs)
			suffixes = [.. suffixes.SelectMany (s => new[] { (byte[])[.. s, .. a], [.. s, .. b] })];
		return suffixes;
	}

	static uint Fnv (ReadOnlySpan<byte> bytes)
	{
		var hash = 2166136261u;
		foreach (var value in bytes)
			hash = (hash ^ value) * 16777619u;
		return hash;
	}

	// Empty Tags whose bytes differ only in a TargetType that collides under FNV-1a: every one renders differently, and
	// all hash alike under the old comparer.
	static (byte[] File, byte[] TagPrefix) CollidingEmptyTags (int doublings)
	{
		var prefix = Master (0x7373, Master (0x63C0, Element (0x63CA, new byte[4 * doublings])));
		prefix = prefix[..^(4 * doublings)];
		var tags = FnvMulticollision (Fnv (prefix), doublings).Select (suffix => (byte[])[.. prefix, .. suffix]).ToArray ();
		Assert.AreEqual (1, tags.Select (tag => Fnv (tag)).Distinct ().Count (), "the empty Tags collide under FNV-1a");
		Assert.AreEqual (tags.Length, tags.Select (Convert.ToHexString).Distinct ().Count (), "and differ");
		return (Matroska (WideElement (0x18538067, Concat (WideElement (0x1254C367, Concat (tags)), Master (0x1F43B675, new byte[] { 1 })))), prefix);
	}

	[TestMethod]
	[Timeout (60_000)]
	public void Save_EmptyTagsThatCollideUnderFnv_IsNLogN ()
	{
		static long Steps (int doublings)
		{
			var (bytes, prefix) = CollidingEmptyTags (doublings);
			var file = MatroskaFile.Read (bytes).File!;
			MatroskaTag.LevelSteps = 0;
			// Every save matches each empty Tag the object holds against the ones in the bytes.
			var saved = file.Render (bytes).ToArray ();
			var steps = MatroskaTag.LevelSteps;
			Assert.AreEqual (1 << doublings, CountOf (saved, prefix), "every empty Tag is kept");
			CollectionAssert.AreEqual (bytes, saved, "a save with no edit");
			return steps;
		}

		var one = Steps (12);
		var four = Steps (14);
		Assert.IsTrue (one >= 4_096, $"{one} steps for 4,096 empty Tags: the counter is not counting");
		Assert.IsTrue (four <= 6 * one, $"{one} steps for 4,096 empty Tags that collide under FNV-1a, {four} for 16,384: not n log n");
	}

	// Track Tags whose COMMENT a clear takes, then as many empty Tags: each emptied track Tag matches none of the empty
	// Tags the bytes hold, the worst case for a search through them.
	static byte[] EmptyAndTrackTags (int count)
	{
		var tags = new byte[2 * count][];
		Array.Fill (tags, Tag (30, Simple ("COMMENT", "c")), 0, count);
		Array.Fill (tags, EmptyTag, count, count);
		return Matroska (WideElement (0x18538067, Concat (WideElement (0x1254C367, Concat (tags)), Master (0x1F43B675, new byte[] { 1 }))));
	}

	[TestMethod]
	[Timeout (60_000)]
	public void Save_ManyEmptyTags_IsNotQuadraticInThem ()
	{
		static long Steps (int count)
		{
			var bytes = EmptyAndTrackTags (count);
			var file = MatroskaFile.Read (bytes).File!;
			file.Tag.Comment = null;
			MatroskaTag.LevelSteps = 0;
			var saved = file.Render (bytes).ToArray ();
			var steps = MatroskaTag.LevelSteps;
			Assert.AreEqual (count, CountOf (saved, EmptyTag), "every empty Tag the file holds is kept");
			Assert.AreEqual (0, CountOf (saved, Tag (30, Array.Empty<byte> ())), "every emptied track Tag goes");
			Assert.IsNull (MatroskaFile.Read (saved).File!.Tag.Comment);
			return steps;
		}

		// The quadratic search took 29 s for 8,000 of each on this machine, and would take hours at 30,000.
		var one = Steps (7_500);
		var four = Steps (30_000);
		Assert.IsTrue (one >= 15_000, $"{one} steps for 15,000 Tags: the counter is not counting");
		Assert.IsTrue (four <= 5 * one, $"{one} steps for 15,000 Tags, {four} for 60,000: quadratic");
	}
}
