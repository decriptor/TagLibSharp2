// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Tests.Kit;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// <see cref="PictureSkip.Discard"/>: the one way a skip walk drops a payload.
/// </summary>
[TestClass]
public sealed class PictureSkipTests
{
	[TestMethod]
	[DataRow (0L, 0L)]
	[DataRow (40L, 40L)]
	[DataRow (100L, 100L)]
	[DataRow (101L, 100L)]
	[DataRow (long.MaxValue, 100L)]
	public void Discard_SeekableStream_StopsAtTheEnd (long count, long expected)
	{
		using var stream = new MemoryStream (new byte[100], writable: false);

		PictureSkip.Discard (stream, count);

		Assert.AreEqual (expected, stream.Position);
	}

	[TestMethod]
	public void Discard_SeekableStream_ReadsNothing ()
	{
		using var counted = new CountingStream (new MemoryStream (new byte[100_000], writable: false));

		PictureSkip.Discard (counted, 90_000);

		Assert.AreEqual (0L, counted.BytesRead);
		Assert.AreEqual (90_000L, counted.Position);
	}

	[TestMethod]
	public void Discard_StreamThatCannotSeek_ReadsTheBytesIntoARentedBuffer ()
	{
		var stream = new SkipPicturesFixtures.OneShot (new byte[100_000]);
		var allocated = Bounds.AllocatedBytes (() => PictureSkip.Discard (stream, 90_000));

		Assert.AreEqual (10_000, stream.Read (new byte[20_000], 0, 20_000));
		Assert.IsTrue (allocated < 16_384, $"discarding 90,000 bytes allocated {allocated}: one rented buffer, not the payload");
	}
}
