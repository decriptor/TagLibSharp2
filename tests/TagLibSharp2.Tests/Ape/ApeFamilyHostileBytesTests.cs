// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Core;
using TagLibSharp2.Tests.Kit;

namespace TagLibSharp2.Tests.Ape;

/// <summary>
/// #297: a size or offset read from an APE-family header (Monkey's Audio descriptor, WavPack block and RIFF wrapper,
/// Musepack packets, the APEv2 tag) is bounds-checked as an unsigned number, so a value with its high bit set is a failed
/// read and never a negative index that throws. Every truncation and every one-byte change of each carrier reads, on span,
/// seekable stream and forward-only stream, without an exception.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class ApeFamilyHostileBytesTests
{
	static readonly string[] Carriers = ["ape", "ape-old", "wavpack", "wavpack-riff", "mpc-sv7", "mpc-sv8"];

	static readonly string[] Entries = ["span", "stream", "forward-only-stream"];

	public static IEnumerable<object[]> Rows () =>
		from carrier in Carriers
		from entry in Entries
		select new object[] { carrier, entry };

	[TestMethod]
	[DynamicData (nameof (Rows))]
	[Timeout (120_000)]
	public void Read_OfCutOrChangedBytes_DoesNotThrow (string carrier, string entry)
	{
		var (file, extension) = Build (carrier);

		void Read (byte[] bytes) => ReadAs (bytes, extension, entry);

		Hostile.EveryTruncation (file, Read);
		Hostile.ByteFlips (file, Read);
	}

	// The descriptor size at bytes 8-11 of a Monkey's Audio file: past the data, or with the high bit set.
	static readonly uint[] DescriptorSizes = [0x80000000, 0x80000038, 0xFFFFFFFF, 0xFFFFFFE8, 0x7FFFFFF0, 0x7FFFFFFF, 0x00100000];

	public static IEnumerable<object[]> DescriptorRows () =>
		from size in DescriptorSizes
		from entry in Entries
		select new object[] { size, entry };

	[TestMethod]
	[DynamicData (nameof (DescriptorRows))]
	public void MonkeysAudio_DescriptorSizePastTheData_IsAFailedRead (uint size, string entry)
	{
		var file = TestBuilders.MonkeysAudio.CreateWithMetadata ("Title");
		BinaryPrimitives.WriteUInt32LittleEndian (file.AsSpan (8), size);

		var result = ReadAs (file, "ape", entry);

		Assert.IsFalse (result.IsSuccess, $"{size:X8} {entry}");
		Assert.IsNotNull (result.Error);
	}

	// The stream read names a descriptor past its 1 MB header limit as too large; a size that wrapped negative in a cast was
	// read as a small header and failed later, with another error.
	[TestMethod]
	[DataRow (0x80000000u)]
	[DataRow (0xFFFFFFFFu)]
	[DataRow (0x7FFFFFF0u)]
	[DataRow (0x00100000u)]
	public void MonkeysAudio_StreamRead_NamesADescriptorPastTheLimitAsTooLarge (uint size)
	{
		var file = TestBuilders.MonkeysAudio.CreateWithMetadata ("Title");
		BinaryPrimitives.WriteUInt32LittleEndian (file.AsSpan (8), size);

		var result = ReadAs (file, "ape", "stream");

		Assert.IsFalse (result.IsSuccess);
		Assert.Contains ("too large", result.Error!, $"{size:X8}: {result.Error}");
	}

	// A packet size that is a varint of 2^32 + 10, truncated to 10 as an int and walked the packets from a wrong place:
	// the stream header after it was read at 48000 Hz. The size is past the data, so the walk ends and the defaults stand.
	[TestMethod]
	public void MusepackSv8_PacketSizePastTheDataAndPastInt_IsNotTruncated ()
	{
		byte[] hugeSize = [0x90, 0x80, 0x80, 0x80, 0x0A];
		byte[] streamHeader = [0, 0, 0, 0, 8, 0x82, 0x58, 0x00, 0x20, 0x10];
		byte[] file = [.. "MPCK"u8, .. "RG"u8, .. hugeSize, .. new byte[7], .. "SH"u8, (byte)(3 + streamHeader.Length), .. streamHeader];

		var result = TagLibSharp2.Musepack.MusepackFile.Read (file);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (44100, result.File!.SampleRate);
	}

	static MediaFileResult ReadAs (byte[] bytes, string extension, string entry)
	{
		var name = "song." + extension;
		return entry switch {
			"span" => MediaFile.ReadFromData (bytes, name),
			"stream" => MediaFile.Read (new MemoryStream (bytes, writable: false), name),
			_ => MediaFile.Read (new ForwardOnly (bytes), name),
		};
	}

	static (byte[] File, string Extension) Build (string carrier)
	{
		var audio = new byte[300];
		for (var i = 0; i < audio.Length; i++)
			audio[i] = (byte)(i * 31 + 7);
		var tag = TestBuilders.Ape.CreateTagFromItems ([TestBuilders.Ape.CreateItem ("Title", "Title"), TestBuilders.Ape.CreateItem ("Artist", "Artist")]);
		var id3v1 = new byte[128];
		"TAG"u8.CopyTo (id3v1);
		byte[] Join (byte[] header) => [.. header, .. audio, .. tag, .. id3v1];
		return carrier switch {
			"ape" => (Join (TestBuilders.MonkeysAudio.CreateMinimal ()), "ape"),
			"ape-old" => (Join (TestBuilders.MonkeysAudio.CreateMinimal (version: 3950)), "ape"),
			"wavpack" => (Join (TestBuilders.WavPack.CreateMinimal ()), "wv"),
			"wavpack-riff" => ([.. ApeCarrierFixtures.RiffWavPack ([1, 2, 3], audio.Length), .. tag, .. id3v1], "wv"),
			"mpc-sv7" => (Join (Sv7Header ()), "mpc"),
			_ => (Join (TestBuilders.Musepack.CreateMinimal ()), "mpc"),
		};
	}

	static byte[] Sv7Header ()
	{
		var header = new byte[24];
		"MP+"u8.CopyTo (header);
		header[3] = 0x17;
		BinaryPrimitives.WriteUInt32LittleEndian (header.AsSpan (4), 38);
		return header;
	}

	sealed class ForwardOnly (byte[] data) : Stream
	{
		readonly MemoryStream _inner = new (data, writable: false);

		public override bool CanRead => true;

		public override bool CanSeek => false;

		public override bool CanWrite => false;

		public override long Length => throw new NotSupportedException ();

		public override long Position {
			get => throw new NotSupportedException ();
			set => throw new NotSupportedException ();
		}

		public override void Flush ()
		{
		}

		public override int Read (byte[] buffer, int offset, int count) => _inner.Read (buffer, offset, count);

		public override long Seek (long offset, SeekOrigin origin) => throw new NotSupportedException ();

		public override void SetLength (long value) => throw new NotSupportedException ();

		public override void Write (byte[] buffer, int offset, int count) => throw new NotSupportedException ();
	}
}
