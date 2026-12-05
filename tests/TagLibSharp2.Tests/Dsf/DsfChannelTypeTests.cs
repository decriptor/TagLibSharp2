// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TagLibSharp2.Dsf;

namespace TagLibSharp2.Tests.Dsf;

/// <summary>
/// Pins DsfChannelType to the Channel Type values of the Sony DSF File Format Specification v1.01
/// (fmt chunk, Annotation 1).
/// </summary>
[TestClass]
public class DsfChannelTypeTests
{
	// value, channel count, expected name
	public static IEnumerable<object[]> SpecValues => [
		[1u, 1u, "Mono"],
		[2u, 2u, "Stereo"],
		[3u, 3u, "ThreeChannels"],
		[4u, 4u, "Quad"],
		[5u, 4u, "ThreePointOne"],
		[6u, 5u, "FivePointZero"],
		[7u, 6u, "FivePointOne"]
	];

	// channel count, value the writer picks, expected name (type 5 shares count 4 with quad, so Create picks quad)
	public static IEnumerable<object[]> CreateValues => [
		[1u, 1, "Mono"],
		[2u, 2, "Stereo"],
		[3u, 3, "ThreeChannels"],
		[4u, 4, "Quad"],
		[5u, 6, "FivePointZero"],
		[6u, 7, "FivePointOne"]
	];

	static byte[] FmtChunk (uint channelType, uint channelCount)
	{
		var data = new byte[52];
		"fmt "u8.CopyTo (data);
		BinaryPrimitives.WriteUInt64LittleEndian (data.AsSpan (4), 52UL);
		BinaryPrimitives.WriteUInt32LittleEndian (data.AsSpan (12), 1);
		BinaryPrimitives.WriteUInt32LittleEndian (data.AsSpan (20), channelType);
		BinaryPrimitives.WriteUInt32LittleEndian (data.AsSpan (24), channelCount);
		BinaryPrimitives.WriteUInt32LittleEndian (data.AsSpan (28), 2822400);
		BinaryPrimitives.WriteUInt32LittleEndian (data.AsSpan (32), 1);
		BinaryPrimitives.WriteUInt64LittleEndian (data.AsSpan (36), 1000000);
		BinaryPrimitives.WriteUInt32LittleEndian (data.AsSpan (44), 4096);
		return data;
	}

	[TestMethod]
	[DynamicData (nameof (SpecValues))]
	public void Parse_SpecValue_HasSpecName (uint value, uint count, string expected)
	{
		var result = DsfFmtChunk.Parse (FmtChunk (value, count));

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual ((int)value, (int)result.Chunk!.ChannelType);
		Assert.AreEqual (expected, result.Chunk.ChannelType.ToString ());
	}

	[TestMethod]
	[DynamicData (nameof (SpecValues))]
	public void Render_SpecValue_RoundTrips (uint value, uint count, string expected)
	{
		var parsed = DsfFmtChunk.Parse (FmtChunk (value, count)).Chunk!;

		var again = DsfFmtChunk.Parse (parsed.Render ()).Chunk!;

		Assert.AreEqual ((int)value, (int)again.ChannelType);
		Assert.AreEqual (expected, again.ChannelType.ToString ());
	}

	[TestMethod]
	[DynamicData (nameof (CreateValues))]
	public void Create_ChannelCount_PicksSpecType (uint count, int value, string expected)
	{
		var chunk = DsfFmtChunk.Create (count, 2822400, 1000000);

		Assert.AreEqual (value, (int)chunk.ChannelType);
		Assert.AreEqual (expected, chunk.ChannelType.ToString ());
	}
}
