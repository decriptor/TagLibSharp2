// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using static TagLibSharp2.Tests.Core.SpanSaveKit;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// MP3, FLAC, AAC and MPEG-PS copy the payload of a path save from their source at the offsets of the file they
/// describe (#179). When the file on disk is no longer one of a length they describe (another program rewrote it, or
/// the read-back after a save over it failed), those offsets do not fit it: the save fails, names the lengths, and
/// writes nothing. On 01b8d6cc MP3, FLAC and AAC wrote a damaged file.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class PathSaveSourceTests
{
	public static IEnumerable<object[]> Rows ()
	{
		foreach (var fixture in new[] { ".mp3", ".flac", ".aac" })
			foreach (var change in new[] { "longer", "shorter" })
				foreach (var save in new[] { "in-place", "in-place-async", "elsewhere", "elsewhere-async" })
					yield return [fixture, change, save];
	}

	[TestMethod]
	[DynamicData (nameof (Rows))]
	public async Task SourceOfAnotherLength_FailsAndWritesNothing (string fixture, string change, string save)
	{
		var original = Fixtures[fixture].Build ();
		var files = new MockFileSystem ();
		var file = Open (fixture, "path", original, files);
		byte[] changed = change == "longer" ? [.. new byte[1000], .. original] : original[100..];
		files.AddFile ("/in" + fixture, changed);
		Retitle (file, "Changed");

		var target = save.StartsWith ("in-place", StringComparison.Ordinal) ? null : "/out" + fixture;
		var saved = await SavePath (file, target, !save.EndsWith ("-async", StringComparison.Ordinal), files);

		Assert.IsFalse (saved.IsSuccess, "the save reported success");
		Assert.AreEqual (
			$"Cannot save this {Fixtures[fixture].Name} file: the source file is {changed.Length} bytes, but the file it was read from was {original.Length} bytes.",
			saved.Error);
		CollectionAssert.AreEqual (changed, files.ReadAllBytes ("/in" + fixture));
		Assert.IsFalse (files.FileExists ("/out" + fixture), "the save wrote a file");
	}
}
