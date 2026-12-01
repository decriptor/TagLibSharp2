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

	[TestMethod]
	public void OrNull_IsNullForUnknownOnly ()
	{
		Assert.IsNull (Durations.OrNull (TimeSpan.Zero));
		Assert.AreEqual (TimeSpan.FromTicks (1), Durations.OrNull (TimeSpan.FromTicks (1)));
	}
}
