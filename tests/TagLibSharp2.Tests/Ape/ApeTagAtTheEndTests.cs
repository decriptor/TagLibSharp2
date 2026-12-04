// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Ape;
using TagLibSharp2.Core;
using TagLibSharp2.Tests.Core;

using static TagLibSharp2.Tests.Ape.ApeCarrierFixtures;

namespace TagLibSharp2.Tests.Ape;

/// <summary>
/// An APEv2 tag in Monkey's Audio, WavPack and Musepack is the one that ends the file (or ends before Lyrics3 and
/// ID3v1). A path or stream read parses the header bytes it keeps joined to the tag it reads from the end; with no
/// tag at the end, those header bytes alone are parsed. A tag at their end is not the file's tag (#242).
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Ape")]
public sealed class ApeTagAtTheEndTests
{
	/// <summary>
	/// The header bytes end with a whole footer-only tag, then come 4,096 bytes of audio and no tag. A path or stream
	/// read finds an APE tag only where the span read does, and a no-edit save writes what the span read's save writes.
	/// </summary>
	[TestMethod]
	[DynamicData (nameof (Cases), typeof (ApeCarrierFixtures))]
	public async Task Read_HeaderBytesEndWithATag_FindsNoTagWhereTheSpanReadFindsNone (string ext, bool skip, Entry entry)
	{
		var phantom = new ApeTag { Title = "Phantom" }.RenderWithOptions (includeHeader: false).ToArray ();
		var data = Concat (HeaderBytesEndingWith (ext, phantom, phantom.Length), new byte[4096]);

		await AssertNoTagWhereTheSpanReadFindsNone (data, ext, skip, entry);
	}

	/// <summary>
	/// The RIFF-wrapped WavPack read keeps the RIFF chunks before data, the data chunk header and the block header.
	/// A "junk" chunk holds a footer-only tag, then "TAG" and 85 bytes, so the last 128 bytes of that window are an
	/// ID3v1 tag and the tag sits where a footer before ID3v1 does. There is no tag at the end of the file.
	/// </summary>
	[TestMethod]
	[DynamicData (nameof (RiffCases), typeof (ApeCarrierFixtures))]
	public async Task Read_RiffWindowEndsWithATagBeforeId3v1_FindsNoTagWhereTheSpanReadFindsNone (bool skip, Entry entry)
	{
		const int dataAndBlockHeaders = 8 + 32;
		var phantom = new ApeTag { Title = "Phantom!" }.RenderWithOptions (includeHeader: false).ToArray ();
		var id3 = Concat ("TAG"u8.ToArray (), new byte[128 - 3 - dataAndBlockHeaders]);
		var junk = Concat (phantom, id3);
		Assert.AreEqual (0, junk.Length % 2, "fixture: no pad byte after the junk chunk");

		await AssertNoTagWhereTheSpanReadFindsNone (RiffWavPack (junk, audio: 4096), ".wv", skip, entry);
	}

	static async Task AssertNoTagWhereTheSpanReadFindsNone (byte[] data, string ext, bool skip, Entry entry)
	{
		var span = MediaFile.ReadFromData (data, "x" + ext);
		Assert.IsTrue (span.IsSuccess, span.Error);
		Assert.IsNull (ApeOf (span.File!), "fixture: the span read finds no tag");

		var fs = new MockFileSystem ();
		var read = await ReadAsync (entry, data, ext, new MediaReadOptions { SkipPictures = skip }, fs);
		Assert.IsTrue (read.IsSuccess, read.Error);
		Assert.IsNull (ApeOf (read.File!)?.Title, "the tag the read holds");

		if (skip || entry == Entry.Stream)
			return;
		CollectionAssert.AreEqual (SpanSave (span.File!, data), PathSave (read.File!, ext, fs), "a save with no edit");
	}

	static byte[] Concat (params byte[][] parts)
	{
		var result = new byte[parts.Sum (p => p.Length)];
		var offset = 0;
		foreach (var part in parts) {
			part.CopyTo (result, offset);
			offset += part.Length;
		}
		return result;
	}
}
