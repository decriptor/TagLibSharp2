// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// <see cref="MediaFileResult.Tag"/> is the tag of the file the result holds, on every <see cref="MediaFile"/> entry
/// point, for tagged and tagless files of every format: the same null or the same view, so a write through either
/// reaches the file.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public class MediaFileResultTagTests
{
	public static IEnumerable<object[]> Cases =>
		from fixture in TaglessFixtures.All.Keys.Select (key => "tagless." + key).Concat (SpanSaveKit.Fixtures.Keys.Select (key => "tagged" + key))
		from entry in SkipPicturesFixtures.Entries
		select new object[] { fixture, entry };

	[TestMethod]
	[DynamicData (nameof (Cases))]
	public void ResultTag_IsTheFilesTag (string fixture, string entry)
	{
		var (bytes, extension) = Build (fixture);
		var result = SkipPicturesFixtures.Read (bytes, "file" + extension, entry, skip: false);
		Assert.IsTrue (result.IsSuccess, result.Error);
		var file = (IMediaFile)result.File!;

		Assert.AreEqual (file.Tag is null, result.Tag is null, "one of the two is null");
		if (result.Tag is null)
			return;
		Assert.AreEqual (file.Tag!.GetType (), result.Tag.GetType ());
		result.Tag.Title = "Through the result";
		Assert.AreEqual ("Through the result", file.Tag!.Title);
	}

	static (byte[] Bytes, string Extension) Build (string fixture)
	{
		if (fixture.StartsWith ("tagless.", StringComparison.Ordinal)) {
			var tagless = TaglessFixtures.All[fixture.Substring ("tagless.".Length)];
			return (tagless.Build (), tagless.Extension);
		}

		var key = fixture.Substring ("tagged".Length);
		return (SpanSaveKit.Fixtures[key].Build (), SpanSaveKit.Extension (key));
	}
}
