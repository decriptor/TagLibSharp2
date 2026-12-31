// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using TagLibSharp2.Core;

namespace TagLibSharp2.Tests;

public static partial class TestBuilders
{
	/// <summary>
	/// Builders for WavPack (.wv) file test data.
	/// </summary>
	/// <remarks>
	/// WavPack format: "wvpk" magic + 32-byte block header.
	/// Metadata stored in APEv2 tags at end of file.
	/// Spec: www.wavpack.com/file_format.txt
	/// </remarks>
	public static class WavPack
	{
		const int BlockHeaderSize = 32;

		// Flags bits 11 and 12: this block is the first and the last of its frame.
		const uint InitialAndFinalBlock = 0x800 | 0x1000;

		/// <summary>
		/// Creates a minimal valid WavPack file.
		/// </summary>
		public static byte[] CreateMinimal (
			int sampleRate = TestConstants.AudioProperties.SampleRate44100,
			int channels = TestConstants.AudioProperties.ChannelsStereo,
			int bitsPerSample = TestConstants.AudioProperties.BitsPerSample16) =>
			CreateBlock (
				blockSize: BlockHeaderSize - 8,
				sampleRateIndex: GetSampleRateIndex (sampleRate),
				bytesPerSample: bitsPerSample / 8,
				isMono: channels == 1,
				extraFlags: InitialAndFinalBlock);

		/// <summary>
		/// Builds one WavPack 4/5 block: the 32-byte block header (WavPack block format), then
		/// <paramref name="payload"/>, or zeros that fill the block out to <paramref name="blockSize"/> when it is null.
		/// <paramref name="blockSize"/> is the size field, which counts the bytes after the first 8, and it is
		/// written as given even when it disagrees with the bytes that follow.
		/// </summary>
		/// <param name="version">The stream version, such as 0x410.</param>
		/// <param name="blockSize">The block size field.</param>
		/// <param name="sampleRateIndex">The 4-bit sample rate index (bits 23-26 of the flags); 15 means a custom rate.</param>
		/// <param name="bytesPerSample">Bytes per sample, 1 to 4 (bits 0-1 of the flags hold one less).</param>
		/// <param name="isMono">Sets the mono flag (bit 2).</param>
		/// <param name="totalSamples">The total samples field and the block samples field.</param>
		/// <param name="dsd">Sets the DSD flag (bit 31).</param>
		/// <param name="extraFlags">More flag bits, OR-ed in.</param>
		/// <param name="payload">The bytes after the header, such as metadata sub-blocks.</param>
		public static byte[] CreateBlock (
			int version = 0x410,
			uint blockSize = 100,
			int sampleRateIndex = 9,
			int bytesPerSample = 2,
			bool isMono = false,
			uint totalSamples = 44100,
			bool dsd = false,
			uint extraFlags = 0,
			byte[]? payload = null)
		{
			using var builder = new BinaryDataBuilder ();

			// [0-3] Magic "wvpk", [4-7] block size (excluding the first 8 bytes)
			builder.Add (TestConstants.Magic.WavPack);
			builder.AddUInt32LE (blockSize);

			// [8-9] version, [10] track number, [11] index number
			builder.AddUInt16LE ((ushort)version);
			builder.Add ((byte)0);
			builder.Add ((byte)0);

			// [12-15] total samples, [16-19] block index, [20-23] block samples
			builder.AddUInt32LE (totalSamples);
			builder.AddUInt32LE (0);
			builder.AddUInt32LE (totalSamples);

			// [24-27] flags: bits 0-1 bytes per sample - 1, bit 2 mono, bits 23-26 sample rate index
			var flags = (uint)(bytesPerSample - 1) & 0x3;
			if (isMono)
				flags |= 0x4;
			flags |= (uint)(sampleRateIndex & 0xF) << 23;
			if (dsd)
				flags |= 0x80000000;
			builder.AddUInt32LE (flags | extraFlags);

			// [28-31] CRC
			builder.AddUInt32LE (0);

			builder.Add (payload ?? new byte[Math.Max (0, (int)blockSize - 24)]);
			return builder.ToArray ();
		}

		/// <summary>
		/// Builds one WavPack metadata sub-block (WavPack block format): the ID byte, the data size in 16-bit words,
		/// then the data. Data of an odd number of bytes sets ID_ODD_SIZE (0x40) in the ID and is followed by one
		/// padding byte, as the format says; data of an even number is written as it is, with the ID as given. At most
		/// 510 bytes, what a one-byte size counts.
		/// </summary>
		/// <param name="id">The function in the low 5 bits and ID_OPTIONAL_DATA (0x20); the two size flags above them are refused.</param>
		/// <param name="data">The sub-block data, at most 510 bytes.</param>
		public static byte[] CreateSubBlock (byte id, byte[] data)
		{
			// One size byte counts up to 255 words. A longer sub-block needs ID_LARGE and a 3-byte count, which this
			// builder does not write: it refuses, so a fixture never holds a count that wrapped.
			if (data.Length > 510)
				throw new ArgumentOutOfRangeException (nameof (data), data.Length, "A sub-block with a one-byte size holds at most 510 bytes.");
			// ID_LARGE (0x80) says the size is three bytes, which this builder does not write, and ID_ODD_SIZE (0x40) is
			// set here from the data: an ID that carries either would not describe the bytes that follow it.
			if ((id & 0xC0) != 0)
				throw new ArgumentOutOfRangeException (nameof (id), id, "The ID is the function and the optional bit; the size flags are set from the data.");

			return (data.Length & 1) == 0
				? [id, (byte)(data.Length / 2), .. data]
				: [(byte)(id | 0x40), (byte)((data.Length + 1) / 2), .. data, 0];
		}

		/// <summary>
		/// Builds one WavPack block whose metadata holds a custom sample rate: ID_SAMPLE_RATE, 0x27 (function 7 with
		/// ID_OPTIONAL_DATA 0x20), with the rate little-endian. The sample rate index is 15, stereo, 16-bit.
		/// </summary>
		/// <param name="sampleRate">The rate in Hz, at most 0xFFFFFF: the 3 bytes written hold no more.</param>
		/// <param name="oddSize">The 3 rate bytes as a writer stores them, so the sub-block has the odd-size flag (0x67)
		/// and a padding byte; otherwise the same 3 bytes and a zero byte counted as data, with no flag.</param>
		public static byte[] CreateWithCustomSampleRate (int sampleRate, bool oddSize = false)
		{
			// The rate is 3 bytes in either form: one it does not fit is refused, so no fixture holds another rate.
			if (sampleRate is < 0 or > 0xFFFFFF)
				throw new ArgumentOutOfRangeException (nameof (sampleRate), sampleRate, "The rate is three bytes.");

			byte[] rate = [(byte)sampleRate, (byte)(sampleRate >> 8), (byte)(sampleRate >> 16)];
			var subBlock = CreateSubBlock (0x27, oddSize ? rate : [.. rate, 0]);
			return CreateBlock (blockSize: (uint)(24 + subBlock.Length), sampleRateIndex: 15, payload: subBlock);
		}

		/// <summary>
		/// Builds one WavPack block whose metadata holds a channel info sub-block, ID_CHANNEL_INFO (0x0D), with
		/// <paramref name="channelCount"/> in the first byte and <paramref name="channelMask"/> in the second. The
		/// block header is 44100 Hz, stereo, 16-bit.
		/// </summary>
		/// <param name="channelCount">The channel count, 0 to 255: the one byte written holds no more.</param>
		/// <param name="channelMask">The speaker bits, at most one for each channel; 0 names no speaker.</param>
		public static byte[] CreateWithChannelInfo (int channelCount, byte channelMask = 0)
		{
			if (channelCount is < 0 or > 255)
				throw new ArgumentOutOfRangeException (nameof (channelCount), channelCount, "The count is one byte.");
			// A mask that names more speakers than there are channels would not describe the count beside it.
			if (System.Numerics.BitOperations.PopCount (channelMask) > channelCount)
				throw new ArgumentOutOfRangeException (nameof (channelMask), channelMask, "The mask names more speakers than the count has channels.");

			return CreateBlock (blockSize: 24 + 4, payload: CreateSubBlock (0x0D, [(byte)channelCount, channelMask]));
		}

		/// <summary>
		/// Builds a RIFF/WAVE file (44100 Hz, 16-bit, <paramref name="channels"/> channels) whose data chunk holds a
		/// pre-4.0 or 4.0 WavPack block. Version 1 is a 10-byte header, version 2 is 12 bytes, and version 3 stores the
		/// sample count at offset 16. Bytes past a short header are 0xA5 so offset 16 is not a sample count.
		/// </summary>
		/// <param name="version">The WavPack stream version, 1 to 3.</param>
		/// <param name="samplesAtOffset16">The sample count a version 3 header holds at offset 16.</param>
		/// <param name="payloadBytes">Bytes of audio after the header.</param>
		/// <param name="declaredDataSize">The data chunk size field; the block length when null.</param>
		/// <param name="chunkBeforeData">Bytes of a chunk placed between fmt and data, 0 for none.</param>
		/// <param name="chunkBeforeFmt">Bytes of a "bext" chunk placed before fmt, 0 for none.</param>
		/// <param name="channels">The fmt chunk's channel count.</param>
		/// <param name="chunkBeforeDataId">The ID of that chunk: "fact", or anything else for "JUNK".</param>
		/// <param name="secondChunkBeforeData">Bytes of a "JUNK" chunk placed after that one, 0 for none.</param>
		public static byte[] CreateLegacyRiff (
			ushort version,
			uint samplesAtOffset16,
			int payloadBytes,
			uint? declaredDataSize = null,
			int chunkBeforeData = 0,
			int chunkBeforeFmt = 0,
			int channels = 2,
			string chunkBeforeDataId = "JUNK",
			int secondChunkBeforeData = 0)
		{
			var headerLength = version switch {
				1 => 10,
				2 => 12,
				_ => 20
			};
			var audio = payloadBytes;
			if (version < 3 && payloadBytes > 0)
				audio = Math.Max (payloadBytes, 20 - headerLength);

			var block = new byte[headerLength + Math.Max (0, audio)];
			"wvpk"u8.CopyTo (block);
			BinaryPrimitives.WriteUInt16LittleEndian (block.AsSpan (8), version);
			if (version >= 3)
				BinaryPrimitives.WriteUInt32LittleEndian (block.AsSpan (16), samplesAtOffset16);
			else {
				for (var i = headerLength; i < block.Length; i++)
					block[i] = 0xA5;
			}

			var dataSize = declaredDataSize ?? (uint)block.Length;
			var channelCount = (ushort)channels;
			using var builder = new BinaryDataBuilder ();
			builder.Add ("RIFF"u8);
			builder.AddUInt32LE (0);
			builder.Add ("WAVE"u8);
			if (chunkBeforeFmt > 0)
				AddChunk (builder, "bext"u8, chunkBeforeFmt);

			builder.Add ("fmt "u8);
			builder.AddUInt32LE (16);
			builder.AddUInt16LE (1);
			builder.AddUInt16LE (channelCount);
			builder.AddUInt32LE (44100);
			builder.AddUInt32LE ((uint)(44100 * channelCount * 2));
			builder.AddUInt16LE ((ushort)(channelCount * 2));
			builder.AddUInt16LE (16);
			if (chunkBeforeData > 0)
				AddChunk (builder, chunkBeforeDataId == "fact" ? "fact"u8 : "JUNK"u8, chunkBeforeData);

			if (secondChunkBeforeData > 0)
				AddChunk (builder, "JUNK"u8, secondChunkBeforeData);

			builder.Add ("data"u8);
			builder.AddUInt32LE (dataSize);
			builder.Add (block);
			var bytes = builder.ToArray ();
			BinaryPrimitives.WriteUInt32LittleEndian (bytes.AsSpan (4), (uint)(bytes.Length - 8));
			return bytes;
		}

		// A RIFF chunk of zeros, padded to an even length.
		static void AddChunk (BinaryDataBuilder builder, ReadOnlySpan<byte> id, int length)
		{
			builder.Add (id);
			builder.AddUInt32LE ((uint)length);
			builder.AddZeros (length);
			if ((length & 1) == 1)
				builder.Add ((byte)0);
		}

		/// <summary>
		/// Creates a WavPack file with APE tag metadata.
		/// </summary>
		public static byte[] CreateWithMetadata (
			string? title = null,
			string? artist = null,
			string? album = null,
			int sampleRate = TestConstants.AudioProperties.SampleRate44100)
		{
			var audioData = CreateMinimal (sampleRate);
			var tagData = Ape.CreateTag (title, artist, album);

			var result = new byte[audioData.Length + tagData.Length];
			Array.Copy (audioData, result, audioData.Length);
			Array.Copy (tagData, 0, result, audioData.Length, tagData.Length);
			return result;
		}

		static int GetSampleRateIndex (int sampleRate) => sampleRate switch {
			6000 => 0,
			8000 => 1,
			9600 => 2,
			11025 => 3,
			12000 => 4,
			16000 => 5,
			22050 => 6,
			24000 => 7,
			32000 => 8,
			44100 => 9,
			48000 => 10,
			64000 => 11,
			88200 => 12,
			96000 => 13,
			192000 => 14,
			_ => 15 // Custom rate
		};
	}

	/// <summary>
	/// Builders for Monkey's Audio (.ape) file test data.
	/// </summary>
	/// <remarks>
	/// Monkey's Audio format: "MAC " magic + version + header.
	/// New format (>=3980) has descriptor + header, old format has different layout.
	/// Metadata stored in APEv2 tags at end of file.
	/// Spec: wiki.hydrogenaud.io/index.php?title=APE
	/// </remarks>
	public static class MonkeysAudio
	{
		const int NewFormatVersion = 3980;
		const int DescriptorSize = 52;
		const int HeaderSize = 24;

		/// <summary>The longest new-format file <see cref="CreateNewFormat"/> writes: 16 MiB, far more than a fixture needs.</summary>
		public const int MaxFileBytes = 1 << 24;

		/// <summary>
		/// Creates a minimal valid Monkey's Audio file (new format >=3980).
		/// </summary>
		public static byte[] CreateMinimal (
			int sampleRate = TestConstants.AudioProperties.SampleRate44100,
			int channels = TestConstants.AudioProperties.ChannelsStereo,
			int bitsPerSample = TestConstants.AudioProperties.BitsPerSample16,
			int version = 3990)
		{
			if (version < NewFormatVersion) {
				return CreateOldFormat (
					version, sampleRate, channels, bitsPerSample,
					totalFrames: 1, finalFrameBlocks: 44100, formatFlags: null, writeBitsPerSample: false, trailingBytes: 0);
			}

			return CreateNewFormat (
				version, sampleRate, channels, bitsPerSample,
				totalFrames: 1, finalFrameBlocks: 44100, descriptorBytes: 4 + DescriptorSize, trailingBytes: 0);
		}

		/// <summary>
		/// Builds a new-format (3.98 and later) Monkey's Audio file (Monkey's Audio header): "MAC ", the version, the
		/// 52-byte APE_DESCRIPTOR, then the 24-byte APE_HEADER and <paramref name="trailingBytes"/> zero bytes of
		/// audio. The defaults are the fixture the Monkey's Audio tests read: a descriptor that is 52 bytes from the
		/// start of the file, 100 frames, and a 4410-block final frame. That fixture declares 1000 bytes of frame data
		/// whatever <paramref name="trailingBytes"/> is; a file whose descriptor agrees with its bytes gives
		/// <paramref name="frameDataBytes"/> instead. Every section size given is both the descriptor's field and the
		/// number of zero bytes written, so a size the builder cannot write is refused.
		/// </summary>
		/// <param name="version">The file version, such as 3990.</param>
		/// <param name="sampleRate">The sample rate.</param>
		/// <param name="channels">The channel count.</param>
		/// <param name="bitsPerSample">Bits per sample.</param>
		/// <param name="totalFrames">Total frames.</param>
		/// <param name="compressionLevel">The compression type, such as 2000 for Normal.</param>
		/// <param name="blocksPerFrame">Blocks per frame.</param>
		/// <param name="finalFrameBlocks">Blocks in the final frame.</param>
		/// <param name="descriptorBytes">The descriptor bytes field, the offset of the header. Zeros pad the descriptor out to it.</param>
		/// <param name="trailingBytes">
		/// Zero bytes of audio after the header, under a frame data bytes field of 1000; null is 100 of them. Not to be
		/// given with <paramref name="frameDataBytes"/>.
		/// </param>
		/// <param name="seekTableBytes">The seek table bytes field, and the zero bytes written after the header for it.</param>
		/// <param name="waveHeaderBytes">The WAV header bytes field, and the zero bytes written after the seek table for it.</param>
		/// <param name="frameDataBytes">
		/// The frame data bytes field, and the zero bytes written for the frames in place of
		/// <paramref name="trailingBytes"/>; or null for a field of 1000 and <paramref name="trailingBytes"/> zero bytes.
		/// </param>
		/// <param name="terminatingBytes">The terminating data bytes field, and the zero bytes written after the frames for it.</param>
		/// <exception cref="ArgumentException">Both <paramref name="trailingBytes"/> and <paramref name="frameDataBytes"/> are given.</exception>
		/// <exception cref="ArgumentOutOfRangeException">
		/// <paramref name="trailingBytes"/> is negative, or the sections together make a file longer than
		/// <see cref="MaxFileBytes"/>.
		/// </exception>
		public static byte[] CreateNewFormat (
			int version = 3990,
			int sampleRate = 44100,
			int channels = 2,
			int bitsPerSample = 16,
			uint totalFrames = 100,
			int compressionLevel = 2000,
			uint blocksPerFrame = 73728,
			uint finalFrameBlocks = 4410,
			uint descriptorBytes = DescriptorSize,
			int? trailingBytes = null,
			uint seekTableBytes = 0,
			uint waveHeaderBytes = 0,
			uint? frameDataBytes = null,
			uint terminatingBytes = 0)
		{
			if (trailingBytes is not null && frameDataBytes is not null)
				throw new ArgumentException ("Give the frame data as trailingBytes or as frameDataBytes, not both.", nameof (trailingBytes));
			if (trailingBytes < 0)
				throw new ArgumentOutOfRangeException (nameof (trailingBytes), trailingBytes, "The audio cannot be fewer than no bytes.");

			// The bytes written for the frames, and the whole file, counted in 64 bits: five 32-bit sizes cannot overflow one.
			var frameBytes = frameDataBytes ?? (uint)(trailingBytes ?? 100);
			var fileBytes = Math.Max (descriptorBytes, (long)DescriptorSize) + HeaderSize + seekTableBytes + waveHeaderBytes + frameBytes + terminatingBytes;
			if (fileBytes > MaxFileBytes) {
				// The largest section is the one named, with its own size: the limit is on their sum.
				(string Name, long Bytes)[] sections = [
					(nameof (descriptorBytes), descriptorBytes),
					(nameof (seekTableBytes), seekTableBytes),
					(nameof (waveHeaderBytes), waveHeaderBytes),
					(frameDataBytes is null ? nameof (trailingBytes) : nameof (frameDataBytes), frameBytes),
					(nameof (terminatingBytes), terminatingBytes),
				];
				var largest = sections.MaxBy (section => section.Bytes);
				throw new ArgumentOutOfRangeException (largest.Name, largest.Bytes, $"The sections make a file of {fileBytes} bytes, and the builder writes no more than {MaxFileBytes}.");
			}

			using var builder = new BinaryDataBuilder ();

			// Magic "MAC ", version, padding
			builder.Add (TestConstants.Magic.MonkeysAudio);
			builder.AddUInt16LE ((ushort)version);
			builder.AddUInt16LE (0);

			// Descriptor bytes (offset where the header starts), header bytes, seek table bytes, wave header bytes
			builder.AddUInt32LE (descriptorBytes);
			builder.AddUInt32LE (HeaderSize);
			builder.AddUInt32LE (seekTableBytes);
			builder.AddUInt32LE (waveHeaderBytes);

			// Audio data bytes (low, high), terminating data bytes
			builder.AddUInt32LE (frameDataBytes ?? 1000);
			builder.AddUInt32LE (0);
			builder.AddUInt32LE (terminatingBytes);

			// MD5 (16 bytes), then padding to reach the descriptor size
			builder.AddZeros (16);
			while (builder.Length < descriptorBytes)
				builder.Add ((byte)0);

			// APE_HEADER: compression type, format flags, blocks per frame, final frame blocks, total frames,
			// bits per sample, channels, sample rate
			builder.AddUInt16LE ((ushort)compressionLevel);
			builder.AddUInt16LE (0);
			builder.AddUInt32LE (blocksPerFrame);
			builder.AddUInt32LE (finalFrameBlocks);
			builder.AddUInt32LE (totalFrames);
			builder.AddUInt16LE ((ushort)bitsPerSample);
			builder.AddUInt16LE ((ushort)channels);
			builder.AddUInt32LE ((uint)sampleRate);

			// The seek table, the WAV header, the frames and the terminating data, in the order the descriptor lists them.
			builder.AddZeros ((int)seekTableBytes);
			builder.AddZeros ((int)waveHeaderBytes);
			builder.AddZeros ((int)frameBytes);
			builder.AddZeros ((int)terminatingBytes);
			return builder.ToArray ();
		}

		/// <summary>
		/// Builds an old-format (3.97 and earlier) Monkey's Audio file (Monkey's Audio header): "MAC ", the version, then
		/// the APE_HEADER_OLD fields and <paramref name="trailingBytes"/> zero bytes of audio. The defaults are the
		/// fixture the Monkey's Audio tests read, which writes the bits per sample as a field of its own after the
		/// final frame blocks, followed by 2 bytes of padding, and sets no format flags.
		/// </summary>
		/// <param name="version">The file version, such as 3970.</param>
		/// <param name="sampleRate">The sample rate.</param>
		/// <param name="channels">The channel count.</param>
		/// <param name="bitsPerSample">Bits per sample.</param>
		/// <param name="compressionLevel">The compression type, such as 2000 for Normal.</param>
		/// <param name="totalFrames">Total frames.</param>
		/// <param name="finalFrameBlocks">Blocks in the final frame.</param>
		/// <param name="formatFlags">The format flags, or null to derive them from <paramref name="bitsPerSample"/> (8 bits sets 0x0001, 24 bits sets 0x0008).</param>
		/// <param name="writeBitsPerSample">Whether to write the bits per sample field and its padding.</param>
		/// <param name="trailingBytes">Zero bytes of audio after the header.</param>
		public static byte[] CreateOldFormat (
			int version = 3970,
			int sampleRate = 44100,
			int channels = 2,
			int bitsPerSample = 16,
			int compressionLevel = 2000,
			uint totalFrames = 100,
			uint finalFrameBlocks = 4410,
			ushort? formatFlags = 0,
			bool writeBitsPerSample = true,
			int trailingBytes = 100)
		{
			using var builder = new BinaryDataBuilder ();

			// Magic "MAC ", version, compression type
			builder.Add (TestConstants.Magic.MonkeysAudio);
			builder.AddUInt16LE ((ushort)version);
			builder.AddUInt16LE ((ushort)compressionLevel);

			// Format flags
			var flags = formatFlags ?? DerivedFormatFlags (bitsPerSample);
			builder.AddUInt16LE (flags);

			// Channels, sample rate, header bytes, terminating bytes, total frames, final frame blocks
			builder.AddUInt16LE ((ushort)channels);
			builder.AddUInt32LE ((uint)sampleRate);
			builder.AddUInt32LE (0);
			builder.AddUInt32LE (0);
			builder.AddUInt32LE (totalFrames);
			builder.AddUInt32LE (finalFrameBlocks);

			if (writeBitsPerSample) {
				builder.AddUInt16LE ((ushort)bitsPerSample);
				builder.AddUInt16LE (0);
			}

			builder.AddZeros (trailingBytes);
			return builder.ToArray ();
		}

		static ushort DerivedFormatFlags (int bitsPerSample) => bitsPerSample switch {
			8 => 0x0001,
			24 => 0x0008,
			_ => 0
		};

		/// <summary>
		/// Creates a Monkey's Audio file with APE tag metadata.
		/// </summary>
		public static byte[] CreateWithMetadata (
			string? title = null,
			string? artist = null,
			string? album = null,
			int sampleRate = TestConstants.AudioProperties.SampleRate44100)
		{
			var audioData = CreateMinimal (sampleRate);
			var tagData = Ape.CreateTag (title, artist, album);

			var result = new byte[audioData.Length + tagData.Length];
			Array.Copy (audioData, result, audioData.Length);
			Array.Copy (tagData, 0, result, audioData.Length, tagData.Length);
			return result;
		}
	}

	/// <summary>
	/// Builders for Musepack (.mpc) file test data.
	/// </summary>
	/// <remarks>
	/// Musepack SV8 format: "MPCK" magic + packet-based structure.
	/// Metadata stored in APEv2 tags at end of file.
	/// Spec: wiki.hydrogenaud.io/index.php?title=Musepack_SV8
	/// </remarks>
	public static class Musepack
	{

		/// <summary>
		/// Creates a minimal valid Musepack SV8 file.
		/// </summary>
		public static byte[] CreateMinimal (
			int sampleRate = TestConstants.AudioProperties.SampleRate44100,
			int channels = TestConstants.AudioProperties.ChannelsStereo)
		{
			using var builder = new BinaryDataBuilder ();
			builder.Add (TestConstants.Magic.MusepackSV8);
			// One second, so a later tag does not leave the duration so long that the bitrate stays 0.
			builder.Add (CreateSv8StreamHeaderPacket (sampleRate, channels, (ulong)sampleRate));
			builder.Add (CreateSv8Packet ("SE", []));
			return builder.ToArray ();
		}

		/// <summary>
		/// Builds a Musepack SV7 file (Musepack SV7 stream specification): "MP+", the stream version in the low nibble
		/// of byte 3, the frame count at bytes 4-7, a zero max level, the sample rate index in the low 2 bits of
		/// byte 10, a zero encoder field, then <paramref name="tailBytes"/> zero bytes of audio. SV7 has no channel
		/// count field, and a stream is stereo.
		/// </summary>
		/// <param name="streamVersion">The stream version. Only its low nibble is written; 0x10 in the high nibble would be the PNS flag.</param>
		/// <param name="sampleRateIndex">The sample rate index; only its low 2 bits are written.</param>
		/// <param name="frameCount">The frame count.</param>
		/// <param name="tailBytes">The zero bytes after the 16-byte header.</param>
		public static byte[] CreateSv7 (int streamVersion = 7, int sampleRateIndex = 0, uint frameCount = 100, int tailBytes = 64)
		{
			using var builder = new BinaryDataBuilder ();

			// [0-2] Magic "MP+", [3] stream version
			builder.Add (TestConstants.Magic.MusepackSV7);
			builder.Add ((byte)(streamVersion & 0x0F));

			// [4-7] frame count, [8-9] max level
			builder.AddUInt32LE (frameCount);
			builder.AddUInt16LE (0);

			// [10-13] flags: the sample rate index is the low 2 bits of byte 10, [14-15] encoder info
			builder.AddUInt32LE ((uint)(sampleRateIndex & 0x3));
			builder.AddUInt16LE (0);

			builder.AddZeros (tailBytes);
			return builder.ToArray ();
		}

		/// <summary>
		/// Builds a Musepack SV8 file (Musepack SV8 stream specification): "MPCK", a Stream Header (SH) packet and
		/// 64 zero bytes in place of the audio packets.
		/// </summary>
		/// <param name="sampleRate">The sample rate; 44100, 48000, 37800 or 32000, and anything else is written as 44100.</param>
		/// <param name="channels">The channel count.</param>
		/// <param name="totalSamples">The sample count the stream header holds.</param>
		public static byte[] CreateSv8 (int sampleRate = 44100, int channels = 2, ulong totalSamples = 441000)
		{
			using var builder = new BinaryDataBuilder ();
			builder.Add (TestConstants.Magic.MusepackSV8);
			builder.Add (CreateSv8StreamHeaderPacket (sampleRate, channels, totalSamples));
			builder.AddZeros (64);
			return builder.ToArray ();
		}

		/// <summary>
		/// Builds an SV8 Stream Header (SH) packet (Musepack SV8 stream specification) for a sample rate and a channel
		/// count, with no beginning silence.
		/// </summary>
		/// <param name="sampleRate">The sample rate; 44100, 48000, 37800 or 32000, and anything else is written as 44100.</param>
		/// <param name="channels">The channel count.</param>
		/// <param name="totalSamples">The sample count the stream header holds.</param>
		public static byte[] CreateSv8StreamHeaderPacket (int sampleRate, int channels, ulong totalSamples)
		{
			// The sample frequency is the top 3 bits of the first byte, then 5 bits of max band.
			// The next byte starts with the channel count minus 1 in its top 4 bits.
			var sampleRateIdx = GetSampleFrequencyIndex (sampleRate);
			return CreateSv8StreamHeaderPacketFromFields (totalSamples, (byte)(sampleRateIdx << 5), (byte)((channels - 1) << 4));
		}

		/// <summary>
		/// Builds an SV8 Stream Header (SH) packet (Musepack SV8 stream specification) from the two bytes that follow
		/// its sample counts: the CRC is zero, the stream version 8, and there is no beginning silence.
		/// </summary>
		/// <param name="totalSamples">The sample count the stream header holds.</param>
		/// <param name="frequencyByte">The byte with the sample frequency in its top 3 bits and 5 bits of max band.</param>
		/// <param name="channelByte">The byte with the channel count minus 1 in its top 4 bits.</param>
		public static byte[] CreateSv8StreamHeaderPacketFromFields (ulong totalSamples, byte frequencyByte, byte channelByte)
		{
			using var payload = new BinaryDataBuilder ();
			payload.AddUInt32LE (0);
			payload.Add ((byte)8);
			AddSv8Size (payload, totalSamples);
			AddSv8Size (payload, 0);
			payload.Add (frequencyByte);
			payload.Add (channelByte);
			return CreateSv8Packet ("SH", payload.ToArray ());
		}

		/// <summary>
		/// Builds "MPCK" and an SH packet from the two bytes that follow its sample counts, with nothing after it.
		/// </summary>
		/// <param name="first">The byte with the sample frequency and max band.</param>
		/// <param name="second">The byte with the channel count.</param>
		/// <param name="sampleCount">The sample count the stream header holds.</param>
		public static byte[] CreateSv8WithPackedBytes (byte first, byte second, ulong sampleCount) =>
			[.. TestConstants.Magic.MusepackSV8, .. CreateSv8StreamHeaderPacketFromFields (sampleCount, first, second)];

		/// <summary>
		/// Builds one SV8 packet (Musepack SV8 stream specification): the 2-byte key, a variable-length size that counts
		/// the key, the size field and the payload, then the payload.
		/// </summary>
		/// <param name="key">The 2-letter packet key, such as "SH".</param>
		/// <param name="payload">The packet payload.</param>
		public static byte[] CreateSv8Packet (string key, byte[] payload)
		{
			// The size counts the key, itself and the payload. Its own width depends on that total, so widen it until
			// the width used to compute the total is the width AddSv8Size writes.
			var width = 1;
			ulong total;
			while (true) {
				total = (ulong)(2 + width + payload.Length);
				var written = 1;
				var probe = total;
				while (probe > 0x7F) {
					probe >>= 7;
					written++;
				}
				if (written == width)
					break;
				width = written;
			}

			using var builder = new BinaryDataBuilder ();
			builder.Add (Encoding.ASCII.GetBytes (key));
			AddSv8Size (builder, total);
			builder.Add (payload);
			return builder.ToArray ();
		}

		/// <summary>
		/// Creates a Musepack file with APE tag metadata.
		/// </summary>
		public static byte[] CreateWithMetadata (
			string? title = null,
			string? artist = null,
			string? album = null,
			int sampleRate = TestConstants.AudioProperties.SampleRate44100)
		{
			var audioData = CreateMinimal (sampleRate);
			var tagData = Ape.CreateTag (title, artist, album);

			var result = new byte[audioData.Length + tagData.Length];
			Array.Copy (audioData, result, audioData.Length);
			Array.Copy (tagData, 0, result, audioData.Length, tagData.Length);
			return result;
		}

		// An SV8 size or sample count: 7 bits per byte, the most significant group first, and the top bit set on every byte but the last.
		static void AddSv8Size (BinaryDataBuilder builder, ulong value)
		{
			var groups = new List<byte> ();
			do {
				groups.Add ((byte)(value & 0x7F));
				value >>= 7;
			} while (value > 0);

			for (var i = groups.Count - 1; i >= 0; i--)
				builder.Add ((byte)(i > 0 ? groups[i] | 0x80 : groups[i]));
		}

		static int GetSampleFrequencyIndex (int sampleRate) => sampleRate switch {
			44100 => 0,
			48000 => 1,
			37800 => 2,
			32000 => 3,
			_ => 0
		};
	}

	/// <summary>
	/// Builders for Lyrics3 blocks, which sit between an APEv2 tag and an ID3v1 tag.
	/// </summary>
	/// <remarks>
	/// Lyrics3 v1 is "LYRICSBEGIN", the text and "LYRICSEND". Lyrics3 v2 is "LYRICSBEGIN", fields, a 6-digit size and
	/// "LYRICS200". Spec: id3.org/Lyrics3 and id3.org/Lyrics3v2
	/// </remarks>
	public static class Lyrics3
	{
		static readonly byte[] Begin = "LYRICSBEGIN"u8.ToArray ();

		/// <summary>
		/// Builds a Lyrics3 v1 block (Lyrics3 specification): LYRICSBEGIN, the text, and LYRICSEND. There is no size field.
		/// </summary>
		/// <param name="text">The lyrics text, written as Latin-1.</param>
		public static byte[] CreateV1 (string text) =>
			[.. Begin, .. Encoding.Latin1.GetBytes (text), .. "LYRICSEND"u8];

		/// <summary>
		/// Builds a Lyrics3 v2 block (Lyrics3 v2.00 specification): LYRICSBEGIN, the fields, a 6-digit size of that
		/// body, and LYRICS200. The size includes LYRICSBEGIN and excludes the size field and the end marker.
		/// </summary>
		/// <param name="fields">The encoded fields; none builds the smallest block.</param>
		public static byte[] CreateV2 (params byte[][] fields)
		{
			var body = new List<byte> (Begin);
			foreach (var field in fields)
				body.AddRange (field);

			var size = Encoding.ASCII.GetBytes (body.Count.ToString ("D6", CultureInfo.InvariantCulture));
			return [.. body, .. size, .. "LYRICS200"u8];
		}

		/// <summary>
		/// Builds a Lyrics3 v2 block (Lyrics3 v2.00 specification) of the two fields a lyrics block carries: <c>IND</c>
		/// with the indications "110" (lyrics present, timestamps in the lyrics, track selection not inhibited) and <c>LYR</c> with the text.
		/// </summary>
		/// <param name="lyrics">The lyrics text, written as ASCII.</param>
		public static byte[] CreateV2WithLyrics (string lyrics) => CreateV2 (CreateField ("IND", "110"), CreateField ("LYR", lyrics));

		/// <summary>
		/// Builds one Lyrics3 v2 field (Lyrics3 v2.00 specification): a 3-character ID, a 5-digit size, and the text.
		/// </summary>
		/// <param name="id">The 3-character field ID, such as "LYR".</param>
		/// <param name="text">The field text, written as ASCII.</param>
		public static byte[] CreateField (string id, string text)
		{
			var data = Encoding.ASCII.GetBytes (text);
			return [.. Encoding.ASCII.GetBytes (id), .. Encoding.ASCII.GetBytes (data.Length.ToString ("D5", CultureInfo.InvariantCulture)), .. data];
		}
	}

	/// <summary>
	/// Builders for APEv2 tag test data.
	/// </summary>
	/// <remarks>
	/// APEv2 is used by WavPack, Monkey's Audio, Musepack, and OptimFROG.
	/// Structure: Header (optional) + Items + Footer.
	/// Spec: wiki.hydrogenaud.io/index.php?title=APEv2_specification
	/// </remarks>
	public static class Ape
	{
		const int FooterSize = 32;
		const uint Version2 = 2000;

		// Tag header/footer flag bit 31: the tag has a header.
		const uint HasHeader = 0x80000000;

		// Tag header/footer flag bit 29: this block is the header, not the footer.
		const uint IsHeader = 0x20000000;

		// Item flags bits 1-2: 0 text, 1 binary, 2 external locator.
		const uint BinaryItem = 2;
		const uint ExternalLocatorItem = 4;

		/// <summary>
		/// Creates an APEv2 tag with basic metadata.
		/// </summary>
		public static byte[] CreateTag (
			string? title = null,
			string? artist = null,
			string? album = null)
		{
			var items = new List<byte[]> ();

			if (!string.IsNullOrEmpty (title))
				items.Add (CreateItem ("Title", title!));
			if (!string.IsNullOrEmpty (artist))
				items.Add (CreateItem ("Artist", artist!));
			if (!string.IsNullOrEmpty (album))
				items.Add (CreateItem ("Album", album!));

			return CreateTagFromItems ([.. items]);
		}

		/// <summary>
		/// Creates a single APE tag item.
		/// </summary>
		public static byte[] CreateItem (string key, string value) =>
			CreateItem (key, 0, Encoding.UTF8.GetBytes (value));

		/// <summary>
		/// Builds one APEv2 text item (APEv2 specification, item layout): the value size, the item flags, the
		/// ASCII key, a null, and the value bytes as given.
		/// </summary>
		/// <param name="key">The item key, written as ASCII.</param>
		/// <param name="flags">The item flags: 0 for text, 2 for binary, 4 for an external locator, bit 0 for read-only.</param>
		/// <param name="value">The value bytes.</param>
		public static byte[] CreateItem (string key, uint flags, byte[] value) =>
			CreateItem (Encoding.ASCII.GetBytes (key), flags, value);

		/// <summary>
		/// Builds one APEv2 item (APEv2 specification, item layout): the value size, the item flags, the key bytes as
		/// given, a null, and the value bytes as given.
		/// </summary>
		/// <param name="key">The key bytes, which need not be a valid key.</param>
		/// <param name="flags">The item flags.</param>
		/// <param name="value">The value bytes.</param>
		/// <param name="declaredValueSize">The value size field, when it is not to be the length of <paramref name="value"/>.</param>
		public static byte[] CreateItem (byte[] key, uint flags, byte[] value, uint? declaredValueSize = null)
		{
			using var builder = new BinaryDataBuilder ();
			builder.AddUInt32LE (declaredValueSize ?? (uint)value.Length);
			builder.AddUInt32LE (flags);
			builder.Add (key);
			builder.Add ((byte)0);
			builder.Add (value);
			return builder.ToArray ();
		}

		/// <summary>
		/// Builds one APEv2 binary item (APEv2 specification, binary item): the value is the file name, a null,
		/// then the binary data.
		/// </summary>
		/// <param name="key">The item key, such as "Cover Art (Front)".</param>
		/// <param name="filename">The file name, written as ASCII.</param>
		/// <param name="data">The binary data.</param>
		public static byte[] CreateBinaryItem (string key, string filename, byte[] data) =>
			CreateItem (key, BinaryItem, [.. Encoding.ASCII.GetBytes (filename), 0, .. data]);

		/// <summary>
		/// Builds one APEv2 external locator item (APEv2 specification, item flags): the value is a UTF-8 URL.
		/// </summary>
		/// <param name="key">The item key.</param>
		/// <param name="url">The locator, written as UTF-8.</param>
		public static byte[] CreateExternalLocatorItem (string key, string url) =>
			CreateItem (key, ExternalLocatorItem, Encoding.UTF8.GetBytes (url));

		/// <summary>
		/// Builds a 32-byte APEv2 tag header or footer (APEv2 specification, tag header and footer): "APETAGEX", the
		/// version, the tag size, the item count, the flags, and 8 reserved zero bytes. A header and a footer share
		/// this layout, and the flags tell them apart.
		/// </summary>
		/// <param name="version">The tag version, 1000 or 2000.</param>
		/// <param name="tagSize">The tag size, which counts the items and the footer.</param>
		/// <param name="itemCount">The item count.</param>
		/// <param name="flags">The tag flags: bit 31 has a header, bit 29 is the header.</param>
		public static byte[] CreateFooter (uint version, uint tagSize, uint itemCount, uint flags)
		{
			using var builder = new BinaryDataBuilder ();
			builder.Add ("APETAGEX"u8);
			builder.AddUInt32LE (version);
			builder.AddUInt32LE (tagSize);
			builder.AddUInt32LE (itemCount);
			builder.AddUInt32LE (flags);
			builder.AddZeros (8);
			return builder.ToArray ();
		}

		/// <summary>
		/// Builds an APE tag (APEv2 specification) from encoded items: an optional header, the items, and a footer
		/// whose size counts the items and the footer.
		/// </summary>
		/// <param name="items">The encoded items.</param>
		/// <param name="headerFlags">The header's flags, or null to write no header.</param>
		/// <param name="footerFlags">The footer's flags.</param>
		/// <param name="version">The version both blocks carry: 2000, or 1000 for an APEv1 tag, which has no header and no flags.</param>
		public static byte[] CreateFramedTag (byte[][] items, uint? headerFlags, uint footerFlags, uint version = Version2)
		{
			var itemsSize = 0;
			foreach (var item in items)
				itemsSize += item.Length;

			var tagSize = (uint)(itemsSize + FooterSize);
			using var builder = new BinaryDataBuilder ();
			if (headerFlags is { } flags)
				builder.Add (CreateFooter (version, tagSize, (uint)items.Length, flags));

			foreach (var item in items)
				builder.Add (item);

			builder.Add (CreateFooter (version, tagSize, (uint)items.Length, footerFlags));
			return builder.ToArray ();
		}

		/// <summary>
		/// Builds an APEv2 tag from a list of items, with a header whose flags have the has-header and is-header bits and
		/// a footer whose flags have the has-header bit (APEv2 specification, tag flags bits 31 and 29).
		/// </summary>
		public static byte[] CreateTagFromItems (byte[][] items) => CreateFramedTag (items, HasHeader | IsHeader, HasHeader);

		/// <summary>
		/// Builds an APEv2 tag that holds a Title item and an Artist item, each only when it is not null. The header
		/// has the has-header and is-header flags, and the footer the has-header flag.
		/// </summary>
		/// <param name="title">The title, or null for no Title item.</param>
		/// <param name="artist">The artist, or null for no Artist item.</param>
		public static byte[] CreateTitleArtistTag (string? title, string? artist)
		{
			var items = new List<byte[]> ();
			if (title is not null)
				items.Add (CreateItem ("Title", title));
			if (artist is not null)
				items.Add (CreateItem ("Artist", artist));

			return CreateFramedTag ([.. items], HasHeader | IsHeader, HasHeader);
		}

		/// <summary>
		/// Builds an APEv2 tag (APEv2 specification) of items in the order given: a header (when <paramref name="header"/>)
		/// whose flags have the has-header and is-header bits, the items, and a footer whose flags have the has-header bit
		/// when there is a header.
		/// </summary>
		/// <param name="header">Whether the tag has a header.</param>
		/// <param name="items">The items, as key (written as ASCII), item flags and value bytes.</param>
		public static byte[] CreateItemTag (bool header, (string Key, uint Flags, byte[] Value)[] items) =>
			CreateFramedTag (
				[.. items.Select (item => CreateItem (item.Key, item.Flags, item.Value))],
				header ? HasHeader | IsHeader : null,
				header ? HasHeader : 0);
	}
}
