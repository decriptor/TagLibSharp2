// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Mp4;

namespace TagLibSharp2.Tests.Mp4;

/// <summary>
/// ES_Descriptor (ISO/IEC 14496-1 §7.2.6.5): ES_ID, a flags byte, then the optional fields the flags name, then the
/// DecoderConfigDescriptor. A descriptor that ends inside those fields is not an esds the parser can read.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Mp4")]
public class EsdsParserTests
{
	[TestMethod]
	[DataRow (new byte[] { 0x03, 0x00, 0x00, 0x00 })]
	[DataRow (new byte[] { 0x03, 0x02, 0x00, 0x01 })]
	[DataRow (new byte[] { 0x03, 0x03, 0x00, 0x01, 0x40 })]
	[DataRow (new byte[] { 0x03, 0x05, 0x00, 0x01, 0xC0, 0x00, 0x07 })]
	public void DescriptorEndingInsideTheEsFields_IsNotRead (byte[] esds)
	{
		Assert.IsNull (EsdsParser.Parse (esds));
	}

	[TestMethod]
	[DataRow ((byte)0x00, (byte)0x40)]
	[DataRow ((byte)0x80, (byte)0x6C)]
	[DataRow ((byte)0x40, (byte)0x6C)]
	[DataRow ((byte)0x20, (byte)0x6C)]
	[DataRow ((byte)0xE0, (byte)0x6C)]
	public void DecoderConfig_FollowsTheOptionalFields (byte flags, byte objectType)
	{
		var box = Mp4TrackTestBuilder.Esds (objectType, flags);

		// The box's payload after its 8-byte header and the FullBox version and flags.
		var config = EsdsParser.Parse (box.AsSpan (12));

		Assert.IsNotNull (config);
		Assert.AreEqual (objectType, config.Value.ObjectTypeIndication);
		Assert.AreEqual (65536u, config.Value.MaxBitrate);
		Assert.AreEqual (65536u, config.Value.AvgBitrate);
	}
}
