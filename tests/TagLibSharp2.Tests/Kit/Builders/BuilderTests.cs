// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Tests.Mp4;

namespace TagLibSharp2.Tests;

/// <summary>The builders write a structure's fields as its specification lays them out.</summary>
[TestClass]
[TestCategory ("Kit")]
public sealed class BuilderTests
{
	// ISO/IEC 14496-12 §4.2: the type is four bytes; the copyright sign of an iTunes "©nam" atom is the byte 0xA9.
	[TestMethod]
	public void Mp4TestBuilder_CreateBox_WritesTheTypeAsItsFourBytes ()
	{
		var box = Mp4TestBuilder.CreateBox ("©nam", []);

		CollectionAssert.AreEqual (new byte[] { 0xA9, (byte)'n', (byte)'a', (byte)'m' }, box[4..8]);
	}

	// The ALAC magic cookie in an 'alac' box: version and flags, then frameLength (4), compatibleVersion (1),
	// bitDepth (1), pb, mb, kb (1 each), numChannels (1), maxRun (2), maxFrameBytes (4), avgBitRate (4) and
	// sampleRate (4), all big-endian.
	[TestMethod]
	public void AlacCookieBox_PutsEachFieldWhereTheMagicCookieHasIt ()
	{
		var box = TestBuilders.Mp4.CreateAlacCookieBox (48000, 6, 24);

		Assert.HasCount (36, box);
		Assert.AreEqual (4096u, BinaryPrimitives.ReadUInt32BigEndian (box.AsSpan (12)));
		Assert.AreEqual (24, box[17]);
		Assert.AreEqual (6, box[21]);
		Assert.AreEqual (48000u, BinaryPrimitives.ReadUInt32BigEndian (box.AsSpan (32)));
	}
}
