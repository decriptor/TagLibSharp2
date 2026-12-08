// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Asf;

namespace TagLibSharp2.Tests.Asf;

/// <summary>
/// ASF spec rev. 01.20.03 §3.4: the Header Extension Object is mandatory and there is exactly one.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Asf")]
public sealed class AsfHeaderExtensionTests
{
	// The Header Extension Object GUID ffmpeg 9.1 wrote, and the spec's GUID (5FBF03B5-A92E-11CF-8EE3-00C00C205365).
	static readonly byte[] HeaderExtensionGuid = [
		0xB5, 0x03, 0xBF, 0x5F, 0x2E, 0xA9, 0xCF, 0x11,
		0x8E, 0xE3, 0x00, 0xC0, 0x0C, 0x20, 0x53, 0x65,
	];

	[TestMethod]
	public void Genres_SetTwice_LeavesOneHeaderExtension ()
	{
		var original = AsfTestBuilder.CreateMinimalWma (headerExtension: true);
		Assert.AreEqual (1, Extensions (original));
		using var file = AsfFile.Read (original).File!;

		file.Tag.Genres = ["G1", "G2"];
		var once = file.Render (original);
		file.Tag.Genres = ["G3"];
		var twice = file.Render (once);

		Assert.AreEqual (1, Extensions (twice));
	}

	// Header Object: GUID 16, size 8, object count 4, reserved 2, then children of GUID 16 + size 8 + body.
	static int Extensions (byte[] file)
	{
		var headerSize = checked((int)BinaryPrimitives.ReadUInt64LittleEndian (file.AsSpan (16)));
		var found = 0;
		var pos = 30;
		while (pos + 24 <= headerSize) {
			var size = checked((int)BinaryPrimitives.ReadUInt64LittleEndian (file.AsSpan (pos + 16)));
			if (size < 24 || pos + size > headerSize)
				break;
			if (file.AsSpan (pos, 16).SequenceEqual (HeaderExtensionGuid))
				found++;
			pos += size;
		}

		return found;
	}
}
