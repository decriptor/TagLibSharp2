// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

namespace TagLibSharp2.Tests.Kit;

[TestClass]
[TestCategory ("Kit")]
public sealed class SyncsafeTests
{
	[TestMethod]
	[DataRow (0L, new byte[] { 0, 0, 0, 0 })]
	[DataRow (257L, new byte[] { 0, 0, 2, 1 })]
	[DataRow (0x0FFF_FFFFL, new byte[] { 0x7F, 0x7F, 0x7F, 0x7F })]
	// A builder of a malformed size drops the bits past the 28th.
	[DataRow (0x1000_0000L, new byte[] { 0, 0, 0, 0 })]
	public void Encode_SpreadsSevenBitsToAByte (long value, byte[] expected) =>
		CollectionAssert.AreEqual (expected, Syncsafe.Encode (value));

	[TestMethod]
	public void Write_FillsTheFirstFourBytesOnly ()
	{
		var bytes = new byte[] { 9, 9, 9, 9, 9 };

		Syncsafe.Write (bytes, 128);

		CollectionAssert.AreEqual (new byte[] { 0, 0, 1, 0, 9 }, bytes);
	}

	[TestMethod]
	[DataRow (new byte[] { 0, 0, 0, 0 }, 0)]
	[DataRow (new byte[] { 0, 0, 2, 1 }, 257)]
	[DataRow (new byte[] { 0x7F, 0x7F, 0x7F, 0x7F }, 0x0FFF_FFFF)]
	// A byte with its top bit set is not syncsafe; it is not masked away.
	[DataRow (new byte[] { 0, 0, 0, 0x80 }, 0x80)]
	public void Read_GathersSevenBitsFromEachByte (byte[] bytes, int expected) =>
		Assert.AreEqual (expected, Syncsafe.Read (bytes));

	[TestMethod]
	public void Read_TakesTheFirstFourBytesOnly () =>
		Assert.AreEqual (128, Syncsafe.Read (new byte[] { 0, 0, 1, 0, 0x7F, 0x7F }));

	[TestMethod]
	[DataRow (0)]
	[DataRow (1)]
	[DataRow (127)]
	[DataRow (128)]
	[DataRow (0x0FFF_FFFF)]
	public void Read_UndoesEncode (int value) =>
		Assert.AreEqual (value, Syncsafe.Read (Syncsafe.Encode (value)));
}
