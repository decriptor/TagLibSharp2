// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// The bounds of the one duration rule (#181): a positive finite value below 922,337,203,685 s (just under
/// <see cref="TimeSpan.MaxValue"/>, 922,337,203,685.4775807 s) is known; anything else is unknown.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class DurationsTests
{
	[TestMethod]
	[DataRow (922_337_203_685d)]
	[DataRow (1e14)]
	[DataRow (double.PositiveInfinity)]
	[DataRow (double.NaN)]
	[DataRow (0d)]
	[DataRow (-1d)]
	public void Seconds_OutsideTheRange_AreUnknown (double seconds)
	{
		Assert.AreEqual (TimeSpan.Zero, Durations.FromSeconds (seconds));
		Assert.AreEqual (TimeSpan.Zero, Durations.FromSecondsToTicks (seconds));
		Assert.AreEqual (TimeSpan.Zero, Durations.FromTicks (seconds * TimeSpan.TicksPerSecond));
	}

	[TestMethod]
	public void Seconds_InsideTheRange_AreKnown ()
	{
		Assert.AreEqual (TimeSpan.FromSeconds (922_337_203_000d), Durations.FromSeconds (922_337_203_000d));
		Assert.AreEqual (TimeSpan.FromTicks (9_223_372_030_000_000_000), Durations.FromSecondsToTicks (922_337_203_000d));
		Assert.AreEqual (TimeSpan.FromTicks (9_223_372_030_000_000_000), Durations.FromTicks (9_223_372_030_000_000_000d));
		Assert.AreEqual (TimeSpan.FromTicks (1), Durations.FromTicks (0.6));
	}

	[TestMethod]
	public void TickCounts_PastTheBound_AreUnknown ()
	{
		Assert.AreEqual (TimeSpan.FromTicks (9_223_372_030_000_000_000), Durations.FromTickCount (9_223_372_030_000_000_000));
		Assert.AreEqual (TimeSpan.Zero, Durations.FromTickCount (9_223_372_036_860_000_000));
		Assert.AreEqual (TimeSpan.Zero, Durations.FromTickCount (0));
		Assert.AreEqual (TimeSpan.Zero, Durations.FromTickCount (ulong.MaxValue));
	}

	// Ticks worked by hand: count x 10,000,000 / rate, cut. .NET Framework, which takes the netstandard2.0 build, rounds
	// TimeSpan.FromSeconds (double) to whole milliseconds; the tests run on .NET 8 and 10 only, so these pin the integer
	// arithmetic, which has nothing for a runtime to round. The netstandard2.0 build was run on .NET Framework 4.8 with
	// WAV files of these counts, from 1 sample up, and gave the ticks .NET 10 gives (#331).
	[TestMethod]
	[DataRow (1L, 8000L, 1250L)]
	[DataRow (1L, 44100L, 226L)] // 226.76
	[DataRow (3L, 8000L, 3750L)]
	[DataRow (4L, 8000L, 5000L)]
	[DataRow (2L, 47999L, 416L)] // 416.68
	[DataRow (320L, 8000L, 400_000L)]
	[DataRow (60417L, 44100L, 13_700_000L)]
	[DataRow (11520L, 32000L, 3_600_000L)]
	[DataRow (4_294_967_295L, 44100L, 973_915_486_394L)] // the largest fact: 973915486394.56
	[DataRow (4_294_967_295L, 1L, 42_949_672_950_000_000L)]
	[DataRow (1L, 10_000_000L, 1L)]
	[DataRow (1L, 10_000_001L, 0L)]
	[DataRow (4_294_967_294L, 4_294_967_295L, 9_999_999L)] // 9999999.998
	[DataRow (922_337_203_684L, 1L, 9_223_372_036_840_000_000L)]
	[DataRow (922_337_203_685L, 1L, 0L)] // unknown, as in seconds
	[DataRow (long.MaxValue, 4_294_967_295L, 21_474_836_484_999_999L)] // 2147483648.4999999998 s
	[DataRow (long.MaxValue, 1L, 0L)]
	[DataRow (0L, 8000L, 0L)]
	[DataRow (-1L, 8000L, 0L)]
	[DataRow (8000L, 0L, 0L)]
	public void Counts_AreCutToTheTick (long count, long perSecond, long ticks) =>
		Assert.AreEqual (ticks, Durations.FromCount (count, perSecond).Ticks);

	[TestMethod]
	public void OrNull_IsNullForUnknownOnly ()
	{
		Assert.IsNull (Durations.OrNull (TimeSpan.Zero));
		Assert.AreEqual (TimeSpan.FromTicks (1), Durations.OrNull (TimeSpan.FromTicks (1)));
	}
}
