// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Aiff;
using TagLibSharp2.Core;
using TagLibSharp2.Riff;
using TagLibSharp2.Tests.Kit;

namespace TagLibSharp2.Tests.Riff;

/// <summary>
/// A path save of a file read from bytes already holds the samples. Identifying the target takes the chunk headers,
/// not the sample payload.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Riff")]
public sealed class WavAiffSaveReadBudgetTests
{
	[TestMethod]
	[DataRow ("wav")]
	[DataRow ("aiff")]
	public void PathSave_FullyLoadedFile_ReadsChunkHeadersNotTheSamples (string kind)
	{
		// 256 KiB of samples. A fmt/COMM chunk is under 64 bytes and a data/SSND header is 8, so 8 KiB covers
		// every header the save has to look at, including one 4096-byte buffer fill, and not the samples.
		const int sound = 256 * 1024;
		var original = kind == "wav"
			? TestBuilders.Wav.CreateMinimal (soundBytes: sound)
			: TestBuilders.Aiff.CreateMinimal (soundBytes: sound);
		var extension = kind == "wav" ? ".wav" : ".aif";
		var read = MediaFile.ReadFromData (original, "song" + extension);
		Assert.IsTrue (read.IsSuccess, read.Error);
		var file = (IMediaFile)read.File!;
		using var owner = (IDisposable)file;
		file.Tag!.Title = "Edited";
		var files = new CountingFileSystem ();
		files.AddFile ("/out" + extension, original);

		var saved = kind == "wav"
			? ((WavFile)file).SaveToFile ("/out" + extension, files)
			: ((AiffFile)file).SaveToFile ("/out" + extension, files);

		Assert.IsTrue (saved.IsSuccess, saved.Error);
		Assert.IsLessThan (8L * 1024, files.BytesRead, $"{kind} read {files.BytesRead} of {original.Length}");
	}
}
