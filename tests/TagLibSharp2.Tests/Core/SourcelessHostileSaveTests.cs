// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Tests.Kit;
using static TagLibSharp2.Tests.Core.SpanSaveKit;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// A span save of an object read with no source decides whether it writes over the file the object describes by
/// comparing the bytes it is given with the file at the path (#280). Given every cut and many byte flips of the file
/// it last wrote, the save returns a result and never throws, and a cut of the file is never taken for the file: only
/// bytes as long as it, and equal to it, are.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class SourcelessHostileSaveTests
{
	public static IEnumerable<object[]> Rows () => Fixtures.Keys.Select (key => new object[] { key });

	[TestMethod]
	[DynamicData (nameof (Rows))]
	public void SpanSave_OfEveryCutOfTheWrittenFile_ReturnsAResult (string fixture)
	{
		var (file, files, source, written) = SavedOnce (fixture);
		using (file) {
			Hostile.EveryTruncation (written, data => {
				SaveSpan (file, "/out" + Extension (fixture), data, sync: true, files).GetAwaiter ().GetResult ();
				if (data.Length < written.Length && SavedOverSource.FileHolds (source, files, data))
					throw new InvalidOperationException ($"a {data.Length}-byte cut of the {written.Length}-byte file was taken for the file");
			}, step: Math.Max (1, written.Length / 300));
		}
	}

	[TestMethod]
	[DynamicData (nameof (Rows))]
	public void SpanSave_OfByteFlipsOfTheWrittenFile_ReturnsAResult (string fixture)
	{
		var (file, files, _, written) = SavedOnce (fixture);
		using (file)
			Hostile.ByteFlips (written, data => SaveSpan (file, "/out" + Extension (fixture), data, sync: true, files).GetAwaiter ().GetResult (),
				length: Math.Min (written.Length, 512));
	}

	// An object read from data, edited and saved over its file, so its next save takes the file it wrote.
	static (IMediaFile File, MockFileSystem Files, string Source, byte[] Written) SavedOnce (string fixture)
	{
		var bytes = Fixtures[fixture].Build ();
		var source = "/in" + Extension (fixture);
		var files = new MockFileSystem ();
		files.AddFile (source, bytes);
		var file = (IMediaFile)MediaFile.ReadFromData (bytes, source).File!;
		Retitle (file, new string ('H', 600));
		Assert.IsTrue (SaveSpan (file, source, bytes, sync: true, files).GetAwaiter ().GetResult ().IsSuccess, fixture);
		return (file, files, source, files.ReadAllBytes (source));
	}
}
