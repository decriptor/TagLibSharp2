// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Core;

namespace TagLibSharp2.Tests.Ape;

/// <summary>
/// A trailing APE footer whose items do not parse (APEv2: each item is a 4-byte value size, 4-byte flags, a key and its
/// value; here the one item claims 0xFFFFFFFF bytes) is not a tag. Every read entry decides that the same way, so the
/// bitrate, audio bytes over the duration, is the same from the bytes and from a stream (#285).
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class ApeTailParityTests
{
	[TestMethod]
	[DataRow ("ape")]
	[DataRow ("wv")]
	[DataRow ("mpc")]
	public void CorruptTrailingApeTag_DataAndStreamReadsAgree (string format)
	{
		byte[] audio = format switch {
			"ape" => TestBuilders.MonkeysAudio.CreateNewFormat (),
			"wv" => TestBuilders.WavPack.CreateMinimal (),
			_ => TestBuilders.Musepack.CreateSv7 (),
		};
		byte[] file = [.. audio, .. new byte[100_000], .. CorruptTag ()];
		var name = "x." + format;

		var fromData = (IMediaFile)MediaFile.ReadFromData (file, name).File!;
		var fromStream = (IMediaFile)MediaFile.Read (new MemoryStream (file), name).File!;

		Assert.AreEqual (fromData.AudioProperties!.Bitrate, fromStream.AudioProperties!.Bitrate);
		Assert.AreEqual (fromData.AudioProperties.Duration, fromStream.AudioProperties.Duration);
	}

	// A rejected tag leaves no trace in the stream read: a footer whose tag size reaches back into the unknown packet
	// is no tag, so the walk still steps over the whole packet, and the audio is the AP and SE packets and the 110
	// rejected bytes, as from the bytes: 50,117 bytes over 10 s, 40 kbps truncated.
	[TestMethod]
	public void Sv8CorruptTagReachingIntoAnUnknownPacket_DataAndStreamReadsAgree ()
	{
		byte[] file = [
			.. TestConstants.Magic.MusepackSV8,
			.. TestBuilders.Musepack.CreateSv8StreamHeaderPacket (44100, 2, 441000),
			.. TestBuilders.Musepack.CreateSv8Packet ("XX", new byte[50_000]),
			.. TestBuilders.Musepack.CreateSv8Packet ("AP", new byte[50_000]),
			.. TestBuilders.Musepack.CreateSv8Packet ("SE", []),
			.. CorruptTag (declaredSize: 70_000),
		];

		var fromData = (IMediaFile)MediaFile.ReadFromData (file, "x.mpc").File!;
		var fromStream = (IMediaFile)MediaFile.Read (new MemoryStream (file), "x.mpc").File!;

		Assert.AreEqual (40, fromData.AudioProperties!.Bitrate, "data");
		Assert.AreEqual (40, fromStream.AudioProperties!.Bitrate, "stream");
	}

	// One item claiming 0xFFFFFFFF value bytes, then a valid 32-byte footer (APEv2: "APETAGEX", version 2000, the tag
	// size counting items and footer, the item count, flags with no header, 8 reserved bytes). declaredSize, when
	// given, is the tag size the footer claims in place of the bytes the tag holds.
	static byte[] CorruptTag (uint? declaredSize = null)
	{
		byte[] item = [0xFF, 0xFF, 0xFF, 0xFF, 0, 0, 0, 0, .. "Title"u8, 0, .. new byte[64]];
		var footer = new byte[32];
		"APETAGEX"u8.CopyTo (footer);
		BinaryPrimitives.WriteUInt32LittleEndian (footer.AsSpan (8), 2000);
		BinaryPrimitives.WriteUInt32LittleEndian (footer.AsSpan (12), declaredSize ?? (uint)(item.Length + 32));
		BinaryPrimitives.WriteUInt32LittleEndian (footer.AsSpan (16), 1);
		return [.. item, .. footer];
	}

	// Musepack SV8: a decoder skips a packet whose key it does not know (Musepack SV8 stream specification, "packet
	// keys"). An unknown XX packet between the stream header and the audio is stepped over by every read entry, so
	// the audio, AP to the end, is the same 50,000-byte packet and SE from the bytes and from a stream.
	[TestMethod]
	public void Sv8UnknownPacketBeforeTheAudio_IsSkippedByEveryEntry ()
	{
		var audio = TestBuilders.Musepack.CreateSv8Packet ("AP", new byte[50_000]);
		byte[] file = [
			.. TestConstants.Magic.MusepackSV8,
			.. TestBuilders.Musepack.CreateSv8StreamHeaderPacket (44100, 2, 441000),
			.. TestBuilders.Musepack.CreateSv8Packet ("XX", new byte[50_000]),
			.. audio,
			.. TestBuilders.Musepack.CreateSv8Packet ("SE", []),
		];

		var fromData = (IMediaFile)MediaFile.ReadFromData (file, "x.mpc").File!;
		var fromStream = (IMediaFile)MediaFile.Read (new MemoryStream (file), "x.mpc").File!;

		// 441000 samples at 44.1 kHz is 10 s; AP and SE are 50,004 + 3 bytes: 40 kbps, truncated.
		Assert.AreEqual (40, fromData.AudioProperties!.Bitrate, "data");
		Assert.AreEqual (40, fromStream.AudioProperties!.Bitrate, "stream");
	}
}
