// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

namespace TagLibSharp2.Core;

/// <summary>
/// Durations from counts a file supplies, the one rule every reader goes through (#181). A duration that is not a
/// positive finite value <see cref="TimeSpan"/> can hold is unknown: <see cref="TimeSpan.Zero"/>, or null through
/// <see cref="OrNull"/> on a nullable property. No format spec sets a maximum or a clamp rule; ffprobe reports N/A
/// where a duration stops fitting its 64-bit time field. #175 saturated at <see cref="TimeSpan.MaxValue"/> instead,
/// and adding anything to that throws.
/// </summary>
internal static class Durations
{
	// Just under TimeSpan.MaxValue.TotalSeconds, so no conversion can round past it.
	const double MaxSeconds = 922_337_203_685d;
	const double MaxTicks = MaxSeconds * TimeSpan.TicksPerSecond;

	/// <summary>Seconds as <see cref="TimeSpan.FromSeconds(double)"/> gives them, or unknown.</summary>
	public static TimeSpan FromSeconds (double seconds) =>
		IsKnown (seconds) ? TimeSpan.FromSeconds (seconds) : TimeSpan.Zero;

	/// <summary>
	/// Seconds rounded to the nearest tick, or unknown. <see cref="TimeSpan.FromSeconds(double)"/> rounds to whole
	/// milliseconds before .NET Core 3.0.
	/// </summary>
	public static TimeSpan FromSecondsToTicks (double seconds) =>
		IsKnown (seconds) ? TimeSpan.FromTicks ((long)Math.Round (seconds * TimeSpan.TicksPerSecond)) : TimeSpan.Zero;

	/// <summary>Ticks (100 ns units) rounded to the nearest tick, or unknown.</summary>
	public static TimeSpan FromTicks (double ticks) =>
		ticks > 0 && ticks < MaxTicks ? TimeSpan.FromTicks ((long)Math.Round (ticks)) : TimeSpan.Zero;

	/// <summary>A count of ticks (100 ns units) a file states, or unknown when <see cref="TimeSpan"/> cannot hold it.</summary>
	public static TimeSpan FromTickCount (ulong ticks) =>
		ticks is > 0 and < (ulong)MaxTicks ? TimeSpan.FromTicks ((long)ticks) : TimeSpan.Zero;

	/// <summary>A known duration, or null for unknown.</summary>
	public static TimeSpan? OrNull (TimeSpan duration) => duration > TimeSpan.Zero ? duration : null;

	// NaN fails both comparisons.
	static bool IsKnown (double seconds) => seconds > 0 && seconds < MaxSeconds;
}
