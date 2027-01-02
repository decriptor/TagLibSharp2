// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

namespace TagLibSharp2.Tests.Kit;

[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Kit")]
public class BoundsTests
{
	[TestMethod]
	public void AllocatedBytes_CountsWhatTheActionAllocates ()
	{
		byte[]? kept = null;

		var allocated = Bounds.AllocatedBytes (() => kept = new byte[100_000]);

		Assert.IsNotNull (kept);
		Assert.IsTrue (allocated >= 100_000, $"allocated {allocated}");
		Assert.IsTrue (allocated < 200_000, $"allocated {allocated}");
	}

	[TestMethod]
	public void AllocatedBytes_ActionThatAllocatesNothing_IsNearZero ()
	{
		var total = 0;

		var allocated = Bounds.AllocatedBytes (() => total += 1);

		Assert.AreEqual (1, total);
		Assert.IsTrue (allocated < 1_000, $"allocated {allocated}");
	}

	[TestMethod]
	public void AssertAllocatesAtMost_UnderTheLimit_Passes ()
	{
		var allocated = Bounds.AssertAllocatesAtMost (10_000, () => GC.KeepAlive (new byte[1_000]));

		Assert.IsTrue (allocated >= 1_000);
	}

	[TestMethod]
	public void AssertAllocatesAtMost_OverTheLimit_FailsWithTheCount ()
	{
		var error = Assert.ThrowsExactly<AssertFailedException> (
			() => Bounds.AssertAllocatesAtMost (1_000, () => GC.KeepAlive (new byte[50_000]), "parse"));

		Assert.Contains ("parse", error.Message);
		Assert.Contains ("1000", error.Message);
	}

	[TestMethod]
	public void AssertLinearAllocation_LinearWork_Passes ()
	{
		Bounds.AssertLinearAllocation (n => new byte[n], data => _ = (byte[])data.Clone (), 10_000);
	}

	[TestMethod]
	public void AssertCallsGrowLinearly_ACallCountJustOverTheBound_Fails () =>
		Assert.ThrowsExactly<AssertFailedException> (() => Bounds.AssertCallsGrowLinearly (1_000, 1_003, 1_015));

	[TestMethod]
	public void AssertCallsGrowLinearly_OneMoreCallAfterAFlatPair_Passes () =>
		Bounds.AssertCallsGrowLinearly (10, 10, 11);

	[TestMethod]
	public void AssertCallsGrowLinearly_AHandfulOfReadsAfterAFlatPair_Passes () =>
		Bounds.AssertCallsGrowLinearly (19, 19, 28);

	[TestMethod]
	public void AssertCallsGrowLinearly_AQuadraticCallCountUnderTheByteFloor_Fails ()
	{
		var error = Assert.ThrowsExactly<AssertFailedException> (() => Bounds.AssertCallsGrowLinearly (250, 1_000, 4_000));

		Assert.Contains ("grew", error.Message);
		Assert.Contains ("calls", error.Message);
	}

	[TestMethod]
	public void AssertLinearAllocation_QuadraticWork_Fails ()
	{
		// One copy per remaining suffix: the shape of a parser that copies each nested payload.
		static void Quadratic (byte[] data)
		{
			for (var i = 0; i < data.Length; i += 16)
				_ = data.AsSpan (i).ToArray ();
		}

		var error = Assert.ThrowsExactly<AssertFailedException> (
			() => Bounds.AssertLinearAllocation (n => new byte[n], Quadratic, 4_096));

		Assert.Contains ("grew", error.Message);
	}

	[TestMethod]
	public void AssertLinearAllocation_QuadraticWorkBehindAFixedCost_Fails ()
	{
		// A 64 KB fixed cost plus about n squared / 32: a single n-to-4n ratio stays under 6x and passes.
		static void FixedThenQuadratic (byte[] data)
		{
			GC.KeepAlive (new byte[64 * 1024]);
			for (var i = 0; i < data.Length; i += 32)
				_ = data.AsSpan (i).ToArray ();
		}

		var error = Assert.ThrowsExactly<AssertFailedException> (
			() => Bounds.AssertLinearAllocation (n => new byte[n], FixedThenQuadratic, 1_000));

		Assert.Contains ("grew", error.Message);
	}

	[TestMethod]
	public void AssertLinearAllocation_OneTimeSetup_IsNotCounted ()
	{
		// The first call allocates a 1 MB cache, as JIT or static initialisation would. Without the
		// warm-up run the n measurement holds it, the n-to-2n increment goes negative, and this fails.
		byte[]? cache = null;
		Bounds.AssertLinearAllocation (n => new byte[n], data => {
			cache ??= new byte[1024 * 1024];
			GC.KeepAlive ((byte[])data.Clone ());
		}, 10_000);

		Assert.IsNotNull (cache);
	}

	[TestMethod]
	public void AssertLinearAllocation_QuadraticWork_FailsWithSeveralRuns ()
	{
		// Keeping the least of three runs does not hide work that is quadratic on every run.
		static void Quadratic (byte[] data)
		{
			for (var i = 0; i < data.Length; i += 16)
				_ = data.AsSpan (i).ToArray ();
		}

		var error = Assert.ThrowsExactly<AssertFailedException> (
			() => Bounds.AssertLinearAllocation (n => new byte[n], Quadratic, 4_096, runs: 3));

		Assert.Contains ("grew", error.Message);
	}

	// Linear work whose first measured run at 4n also allocates 4 MB, as when another thread emptied a shared
	// pool: one run sees the noise and fails, the least of three does not.
	static Action<byte[]> LinearWithOneNoisyRun (int n)
	{
		var calls = new Dictionary<int, int> ();
		return data => {
			calls[data.Length] = calls.GetValueOrDefault (data.Length) + 1;
			if (data.Length == 4 * n && calls[data.Length] == 2)
				GC.KeepAlive (new byte[4 * 1024 * 1024]);
			GC.KeepAlive ((byte[])data.Clone ());
		};
	}

	[TestMethod]
	public void AssertLinearAllocation_OneNoisyRun_FailsWithOneRun_AndPassesWithSeveral ()
	{
		Assert.ThrowsExactly<AssertFailedException> (
			() => Bounds.AssertLinearAllocation (n => new byte[n], LinearWithOneNoisyRun (10_000), 10_000));

		Bounds.AssertLinearAllocation (n => new byte[n], LinearWithOneNoisyRun (10_000), 10_000, runs: 3);
	}

	// Steps of 100,000 bytes, so a few kilobytes counted from elsewhere cannot make one step three times the other.
	// With steps of 10,000 a CI run on macOS counted 8,040 bytes more than the work allocates in the first measurement
	// (280232 -> 282192 -> 302192, where the work allocates 272192, 282192 and 302192), which left 1,960 of the first
	// step against 20,000 of the second (#382). Where the 8,040 bytes came from is not known: on Windows the count of
	// one array is its size to the byte, beside threads that allocate too.
	[TestMethod]
	public void AssertLinearAllocation_LinearWorkBehindAFixedCost_Passes ()
	{
		Bounds.AssertLinearAllocation (n => new byte[n], data => {
			GC.KeepAlive (new byte[256 * 1024]);
			_ = (byte[])data.Clone ();
		}, 100_000);
	}

	// What an array of 100,000 bytes allocates, measured and not assumed: the header differs with the runtime.
	static long OwnArray () => Bounds.LeastAllocated (() => GC.KeepAlive (new byte[100_000]));

	// The arrays the shared byte pool allocates on this thread, from the pool's own events (event 2, BufferAllocated,
	// whose third value is the pool's hash code): how the tests below know that a rent found its bucket empty.
	sealed class PoolMisses : System.Diagnostics.Tracing.EventListener
	{
		readonly int _thread = Environment.CurrentManagedThreadId;
		readonly int _pool = System.Buffers.ArrayPool<byte>.Shared.GetHashCode ();

		public int Count { get; private set; }

		protected override void OnEventSourceCreated (System.Diagnostics.Tracing.EventSource eventSource)
		{
			if (eventSource.Name == "System.Buffers.ArrayPoolEventSource")
				EnableEvents (eventSource, System.Diagnostics.Tracing.EventLevel.Informational);
		}

		protected override void OnEventWritten (System.Diagnostics.Tracing.EventWrittenEventArgs eventData)
		{
			if (eventData.EventId == 2 && Environment.CurrentManagedThreadId == _thread
				&& eventData.Payload is { Count: >= 3 } payload && payload[2] is int pool && pool == _pool)
				Count++;
		}
	}

	const int Tries = 20;

	// Runs a sample until one was the case wanted, which the pool decides and the test can only ask for: another
	// thread can return a buffer to the bucket, and the pool can drop the buffers it holds after a collection.
	static T SampleOfTheCaseWanted<T> (string wanted, Func<(T Sample, bool Wanted)> take)
	{
		for (var i = 0; i < Tries; i++) {
			var (sample, was) = take ();
			if (was)
				return sample;
		}

		Assert.Fail ($"could not produce {wanted} in {Tries} tries");
		return default!;
	}

	// The least of three samples of the case wanted, each found as above. One sample can count a few kilobytes that
	// are neither the action's nor the pool's (104,104 bytes for 100,024, three times in 2,000), as any single
	// allocation count can; the least of three is what the Kit's other bounds compare.
	static long LeastOfTheCaseWanted (string wanted, Func<(long Sample, bool Wanted)> take)
	{
		var least = long.MaxValue;
		for (var i = 0; i < 3; i++)
			least = Math.Min (least, SampleOfTheCaseWanted (wanted, take));
		return least;
	}

	// Rents 64 bytes from the shared pool, keeping each array, until the pool's events show it allocated one: the
	// bucket was empty for that rent. Returns how many arrays it rented, the last of them the allocated one, or 0 when
	// the pool served every rent from what it held (another thread can keep returning buffers to it).
	static int RentUntilThePoolAllocates (PoolMisses misses, byte[][] rented)
	{
		var before = misses.Count;
		for (var i = 0; i < rented.Length; i++) {
			rented[i] = System.Buffers.ArrayPool<byte>.Shared.Rent (64);
			if (misses.Count > before)
				return i + 1;
		}

		return 0;
	}

	// Each call rents until the pool allocates an array, and allocates 100,000 bytes of its own. A sample counts only
	// when the pool's events show that allocation in the measured call.
	[TestMethod]
	[DoNotParallelize]
	public void LeastAllocatedOutsidePools_AnArrayTheSharedPoolAllocates_IsNotCounted ()
	{
		var rented = new byte[100_000][];
		using var misses = new PoolMisses ();
		var missed = false;
		void RentAndAllocate ()
		{
			missed = RentUntilThePoolAllocates (misses, rented) > 0;
			GC.KeepAlive (new byte[100_000]);
		}

		var own = OwnArray ();
		var all = LeastOfTheCaseWanted ("a rent the pool allocates", () => (Bounds.LeastAllocated (RentAndAllocate, runs: 1), missed));
		var outside = LeastOfTheCaseWanted ("a rent the pool allocates", () => (Bounds.LeastAllocatedOutsidePools (RentAndAllocate, runs: 1), missed));

		Assert.AreEqual (own, outside, "the action's own array and nothing else");
		Assert.IsGreaterThanOrEqualTo (own + 64, all, "the pool's array is in the plain count");
	}

	// With the pool holding the buffer, neither count includes it. The rent is one the pool holds once the call
	// before has returned it; a sample counts only when the pool's events show no allocation in the measured call.
	[TestMethod]
	[DoNotParallelize]
	public void LeastAllocatedOutsidePools_ARentThePoolHolds_CountsAsLeastAllocatedDoes ()
	{
		using var misses = new PoolMisses ();
		var held = false;
		void RentReturnAndAllocate ()
		{
			var before = misses.Count;
			System.Buffers.ArrayPool<byte>.Shared.Return (System.Buffers.ArrayPool<byte>.Shared.Rent (100_000));
			held = misses.Count == before;
			GC.KeepAlive (new byte[100_000]);
		}

		var own = OwnArray ();
		var all = LeastOfTheCaseWanted ("a rent the pool holds", () => (Bounds.LeastAllocated (RentReturnAndAllocate, runs: 1), held));
		var outside = LeastOfTheCaseWanted ("a rent the pool holds", () => (Bounds.LeastAllocatedOutsidePools (RentReturnAndAllocate, runs: 1), held));

		Assert.AreEqual (own, all);
		Assert.AreEqual (own, outside);
	}

	// Only the shared pools' arrays are taken off. A pool made with Create allocates an array of at least 100,000
	// bytes for each rent of 100,000 it cannot serve, and that array is the code's own allocation.
	[TestMethod]
	[DoNotParallelize]
	public void LeastAllocatedOutsidePools_AnArrayAPrivatePoolAllocates_IsCounted ()
	{
		var pool = System.Buffers.ArrayPool<byte>.Create ();
		var held = new List<byte[]> (16);

		var outside = Bounds.LeastAllocatedOutsidePools (() => held.Add (pool.Rent (100_000)));

		Assert.IsGreaterThanOrEqualTo (100_000, outside);
	}

	// Every rent from the shared pools counts at the length of the array handed out, whether the pool allocated the
	// array or held it. The action rents until the pool allocates an array, returns that one, and rents once more. A
	// sample counts only when the pool's events show no allocation for the last rent: the pool held an array for it.
	[TestMethod]
	[DoNotParallelize]
	public void RentedBytes_CountsARentThePoolAllocates_AndARentItHolds ()
	{
		var bytes = System.Buffers.ArrayPool<byte>.Shared;
		var rented = new byte[100_000][];
		using var misses = new PoolMisses ();

		var (counted, handedOut) = SampleOfTheCaseWanted ("a rent the pool allocates and then a rent it holds", () => {
			var allocatedThenHeld = false;
			long lengths = 0;
			var counted = Bounds.RentedBytes (() => {
				var rents = RentUntilThePoolAllocates (misses, rented);
				if (rents == 0)
					return;
				var afterTheAllocation = misses.Count;
				bytes.Return (rented[rents - 1]);
				var again = bytes.Rent (64);
				allocatedThenHeld = misses.Count == afterTheAllocation;
				lengths = again.Length;
				for (var i = 0; i < rents; i++)
					lengths += rented[i].Length;
				rented[rents - 1] = again;
			});
			return ((counted, lengths), allocatedThenHeld);
		});

		Assert.AreEqual (handedOut, counted);
	}

	[TestMethod]
	[DoNotParallelize]
	public void RentedBytes_CountsCharsAsTwoBytes_AndNoPrivatePool ()
	{
		var chars = System.Buffers.ArrayPool<char>.Shared;
		var other = System.Buffers.ArrayPool<byte>.Create ();
		long handedOut = 0;

		var rented = Bounds.RentedBytes (() => {
			var rentedChars = chars.Rent (1_000);
			handedOut = (long)sizeof (char) * rentedChars.Length;
			chars.Return (rentedChars);
			other.Return (other.Rent (100_000));
		});

		Assert.AreEqual (handedOut, rented);
		Assert.IsGreaterThanOrEqualTo (2_000, handedOut);
		Assert.AreEqual (0, Bounds.RentedBytes (() => GC.KeepAlive (new byte[100_000])));
	}

	// Ubuntu CI measured these on EveryIfdWalk_IsLinearInTheEntries: the n-to-2n step is zero or negative, and
	// treating that step as 1 made an 80-byte bump at 4n look like 80x growth.
	[TestMethod]
	public void AssertGrowsLinearly_FlatSeries_Passes ()
	{
		Bounds.AssertGrowsLinearly (24936, 24856, 24936);
		Bounds.AssertGrowsLinearly (24968, 24968, 25048);
		Bounds.AssertGrowsLinearly (1584, 1584, 1584);
	}

	[TestMethod]
	public void AssertGrowsLinearly_SuperlinearSeries_Fails ()
	{
		var error = Assert.ThrowsExactly<AssertFailedException> (
			() => Bounds.AssertGrowsLinearly (1_000_000, 2_000_000, 8_000_000));

		Assert.Contains ("grew", error.Message);
	}

	// A first increment inside the noise floor must not excuse a jump at 4n.
	[TestMethod]
	public void AssertGrowsLinearly_FlatThenASpike_Fails ()
	{
		var error = Assert.ThrowsExactly<AssertFailedException> (
			() => Bounds.AssertGrowsLinearly (24936, 24856, 1_000_000));

		Assert.Contains ("grew", error.Message);
	}

	// The 1% floor must not hide a doubling that is still above the absolute 1 KB floor, and it must not
	// turn a genuinely linear step that sits under that floor into a failure against a baseline of 1.
	[TestMethod]
	[DataRow (10_000L, 11_000L, 13_000L, false)]
	[DataRow (1_000_000L, 1_008_000L, 1_024_000L, false)]
	[DataRow (10_000_000L, 10_030_000L, 10_090_000L, false)]
	[DataRow (10_000_000L, 10_030_000L, 10_120_000L, true)]
	[DataRow (10_000_000L, 10_030_000L, 10_150_000L, true)]
	public void AssertGrowsLinearly_NoiseFloorEdges_MatchTheSeries (long one, long two, long four, bool superlinear)
	{
		if (!superlinear) {
			Bounds.AssertGrowsLinearly (one, two, four);
			return;
		}

		var error = Assert.ThrowsExactly<AssertFailedException> (() => Bounds.AssertGrowsLinearly (one, two, four));
		Assert.Contains ("grew", error.Message);
	}

	[TestMethod]
	public void CountingStream_CountsReadsSeeksAndBytes ()
	{
		using var stream = new CountingStream (new MemoryStream (new byte[1_000]));
		var buffer = new byte[100];

		_ = stream.Read (buffer, 0, buffer.Length);
		stream.Seek (500, SeekOrigin.Begin);
		_ = stream.Read (buffer.AsSpan (0, 50));
		stream.Position = 990;
		_ = stream.Read (buffer, 0, buffer.Length);

		Assert.AreEqual (160, stream.BytesRead);
		Assert.AreEqual (3, stream.ReadCalls);
		Assert.AreEqual (2, stream.Seeks);
		Assert.AreEqual (1_000, stream.Length);
	}

	[TestMethod]
	public async Task CountingStream_CountsAsyncReads ()
	{
		using var stream = new CountingStream (new MemoryStream (new byte[64]));
		var buffer = new byte[64];

		_ = await stream.ReadAsync (buffer.AsMemory (0, 10));
#pragma warning disable CA1835 // The array overload is the one under test.
		_ = await stream.ReadAsync (buffer, 0, 20);
#pragma warning restore CA1835

		Assert.AreEqual (30, stream.BytesRead);
		Assert.AreEqual (2, stream.ReadCalls);
	}

	[TestMethod]
	public void CountingStream_DoesNotWrite ()
	{
		using var stream = new CountingStream (new MemoryStream (new byte[8]));

		Assert.IsFalse (stream.CanWrite);
		Assert.ThrowsExactly<NotSupportedException> (() => stream.Write ([1], 0, 1));
	}

	[TestMethod]
	public void CountingStream_RecordsTheLargestRequest ()
	{
		using var stream = new CountingStream (new MemoryStream (new byte[1_000]));
		var buffer = new byte[300];

		_ = stream.Read (buffer, 0, 64);
		_ = stream.Read (buffer.AsSpan (0, 300));
		_ = stream.Read (buffer, 0, 10);

		Assert.AreEqual (300, stream.MaxRequest);
	}

	[TestMethod]
	public void CountingStream_ResetZeroesTheCountersAndRewinds ()
	{
		var bytes = new byte[100];
		bytes[0] = 7;
		using var stream = new CountingStream (new MemoryStream (bytes));
		var buffer = new byte[40];
		_ = stream.Read (buffer, 0, buffer.Length);
		stream.Position = 10;

		stream.Reset ();

		Assert.AreEqual (0, stream.BytesRead);
		Assert.AreEqual (0, stream.ReadCalls);
		Assert.AreEqual (0, stream.Seeks);
		Assert.AreEqual (0, stream.MaxRequest);
		Assert.AreEqual (7, stream.ReadByte ());
	}
}
