// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

namespace TagLibSharp2.Core;

/// <summary>
/// Durations from counts a file supplies. A sample count over a rate can be past <see cref="TimeSpan.MaxValue"/>,
/// and <see cref="TimeSpan.FromSeconds(double)"/> then throws (#175).
/// </summary>
internal static class Durations
{
	// Just under TimeSpan.MaxValue.TotalSeconds, so the conversion cannot round past it.
	const double MaxSeconds = 922_337_203_685d;

	/// <summary><see cref="TimeSpan.FromSeconds(double)"/> that saturates at <see cref="TimeSpan.MaxValue"/> instead of throwing.</summary>
	public static TimeSpan FromSeconds (double seconds) =>
		seconds >= MaxSeconds ? TimeSpan.MaxValue : TimeSpan.FromSeconds (seconds);
}
