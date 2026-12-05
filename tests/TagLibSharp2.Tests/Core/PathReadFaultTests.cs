// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Asf;
using TagLibSharp2.Dff;
using TagLibSharp2.Mpeg;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// An async method reports what goes wrong through its task (the Task-based asynchronous pattern): a null path is a
/// faulted task, not an exception thrown before the caller has a task, as every other format's ReadFromFileAsync does.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class PathReadFaultTests
{
	[TestMethod]
	[DataRow ("asf")]
	[DataRow ("dff")]
	[DataRow ("mp3")]
	public async Task ReadFromFileAsync_NullPath_FaultsTheTask (string format)
	{
		Task task = null!;
		var call = () => {
			task = format switch {
				"asf" => AsfFile.ReadFromFileAsync (null!),
				"dff" => DffFile.ReadFromFileAsync (null!),
				_ => Mp3File.ReadFromFileAsync (null!),
			};
		};

		call ();

		await Assert.ThrowsExactlyAsync<ArgumentNullException> (() => task);
	}
}
