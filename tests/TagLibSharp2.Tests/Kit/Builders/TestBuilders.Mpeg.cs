// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Id3.Id3v2;

namespace TagLibSharp2.Tests;

public static partial class TestBuilders
{
	/// <summary>
	/// Builders for MPEG audio test data (ISO/IEC 11172-3 and ISO/IEC 13818-3).
	/// </summary>
	public static class Mpeg
	{
		// Bitrates in kbps for bitrate index 1 to 14, index 0 being free format and 15 being invalid
		// (ISO/IEC 11172-3 2.4.2.3, ISO/IEC 13818-3 2.4.2.3).
		static readonly int[] V1Layer1 = [32, 64, 96, 128, 160, 192, 224, 256, 288, 320, 352, 384, 416, 448];
		static readonly int[] V1Layer2 = [32, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 384];
		static readonly int[] V1Layer3 = [32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320];
		static readonly int[] V2Layer1 = [32, 48, 56, 64, 80, 96, 112, 128, 144, 160, 176, 192, 224, 256];
		static readonly int[] V2Layer23 = [8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160];

		/// <summary>
		/// Creates the 4-byte MPEG audio frame header of ISO/IEC 11172-3 2.4.1.3: the 11-bit sync word, the version,
		/// layer and protection bits, the bitrate index, the sampling frequency index, the padding bit, then the
		/// channel mode. The frame is MPEG-1 or MPEG-2 (low sampling frequencies, ISO/IEC 13818-3), and has no
		/// private bit, copyright, original or emphasis set.
		/// </summary>
		/// <param name="mpeg2">True for MPEG-2 (sample rates 22050, 24000, 16000 Hz), false for MPEG-1 (44100, 48000, 32000 Hz).</param>
		/// <param name="layer">Layer 1, 2 or 3.</param>
		/// <param name="bitrateKbps">The bitrate in kbps; 0 writes bitrate index 0, free format.</param>
		/// <param name="sampleRate">The sampling frequency in Hz; one the version does not define writes index 0.</param>
		/// <param name="padding">True to set the padding bit.</param>
		/// <param name="channelMode">The 2-bit channel mode: 0 stereo, 1 joint stereo, 2 dual channel, 3 single channel.</param>
		/// <param name="crc">True to clear the protection bit, which says a 16-bit CRC follows the header.</param>
		public static byte[] CreateFrameHeader (bool mpeg2 = false, int layer = 3, int bitrateKbps = 128, int sampleRate = 44100, bool padding = false, int channelMode = 0, bool crc = false)
		{
			var bitrateIndex = bitrateKbps == 0 ? 0 : Array.IndexOf (BitrateTable (mpeg2, layer), bitrateKbps) + 1;
			if (bitrateIndex == 0 && bitrateKbps != 0)
				throw new ArgumentException ($"{bitrateKbps} kbps is not a bitrate of MPEG-{(mpeg2 ? 2 : 1)} layer {layer}", nameof (bitrateKbps));

			var sampleRateIndex = sampleRate == (mpeg2 ? 24000 : 48000) ? 1 : sampleRate == (mpeg2 ? 16000 : 32000) ? 2 : 0;
			var versionBits = mpeg2 ? 2 : 3;
			var layerBits = 4 - layer;
			return [
				0xFF,
				(byte)(0xE0 | (versionBits << 3) | (layerBits << 1) | (crc ? 0 : 1)),
				(byte)((bitrateIndex << 4) | (sampleRateIndex << 2) | (padding ? 0x02 : 0)),
				(byte)(channelMode << 6)
			];
		}

		/// <summary>
		/// Creates one MPEG audio frame: the header of <see cref="CreateFrameHeader"/> and zeros to the frame's
		/// length, which ISO/IEC 11172-3 2.4.3.1 gives as 144 × bitrate / sampling frequency + padding bytes for layer 2
		/// and for MPEG-1 layer 3 (72 for MPEG-2 layer 3, and 12 × bitrate / sampling frequency + padding slots of 4 bytes for layer 1).
		/// </summary>
		/// <inheritdoc cref="CreateFrameHeader" path="/param"/>
		public static byte[] CreateAudioFrame (bool mpeg2 = false, int layer = 3, int bitrateKbps = 128, int sampleRate = 44100, bool padding = false, int channelMode = 0, bool crc = false)
		{
			var header = CreateFrameHeader (mpeg2, layer, bitrateKbps, sampleRate, padding, channelMode, crc);
			// Free format (bitrate index 0) has no length the header implies.
			if (bitrateKbps == 0)
				return header;
			var rate = sampleRate == (mpeg2 ? 24000 : 48000) || sampleRate == (mpeg2 ? 16000 : 32000) ? sampleRate : mpeg2 ? 22050 : 44100;
			var bitrate = bitrateKbps * 1000;
			var pad = padding ? 1 : 0;
			var length = layer == 1
				? ((12 * bitrate / rate) + pad) * 4
				: (layer == 3 && mpeg2 ? 72 : 144) * bitrate / rate + pad;
			var frame = new byte[length];
			header.CopyTo (frame, 0);
			return frame;
		}

		/// <summary>
		/// Creates the Xing or Info header of a VBR or CBR MP3 (the Xing/LAME tag): the 4-character ID, the flags
		/// word (bit 0 frame count present, bit 1 byte count present), then the present fields, each a big-endian 32-bit integer.
		/// </summary>
		/// <param name="frameCount">Total number of frames.</param>
		/// <param name="byteCount">Total number of bytes, or null to leave the field out.</param>
		/// <param name="info">True for the "Info" ID a CBR encoder writes, false for "Xing".</param>
		public static byte[] CreateXingHeader (uint frameCount, uint? byteCount = null, bool info = false)
		{
			var flags = byteCount.HasValue ? 0x03u : 0x01u;
			return [.. info ? "Info"u8.ToArray () : "Xing"u8.ToArray (), .. BigEndian (flags), .. BigEndian (frameCount), .. byteCount.HasValue ? BigEndian (byteCount.Value) : []];
		}

		/// <summary>
		/// Creates <paramref name="count"/> Layer III frames of one bitrate. A frame is padded where ISO/IEC 11172-3
		/// 2.4.3.1 pads one, so that the frames together come to the bitrate: 128 kbps at 44100 Hz is 417.96 bytes a frame,
		/// and all but 1 frame in 25 is 418 bytes long.
		/// </summary>
		/// <param name="count">The number of frames.</param>
		/// <inheritdoc cref="CreateFrameHeader" path="/param"/>
		public static byte[] CreateCbrFrames (int count, bool mpeg2 = false, int bitrateKbps = 128, int sampleRate = 44100, int channelMode = 0)
		{
			var stream = new List<byte> ();
			var slots = (mpeg2 ? 72L : 144L) * bitrateKbps * 1000;
			// The rate the header encodes, as in CreateAudioFrame.
			var rate = sampleRate == (mpeg2 ? 24000 : 48000) || sampleRate == (mpeg2 ? 16000 : 32000) ? sampleRate : mpeg2 ? 22050 : 44100;
			for (var n = 0L; n < count; n++) {
				var padding = ((n + 1) * slots / rate) - (n * slots / rate) > slots / rate;
				stream.AddRange (CreateAudioFrame (mpeg2, 3, bitrateKbps, sampleRate, padding, channelMode));
			}

			return [.. stream];
		}

		/// <summary>
		/// Creates the Layer III frame that holds a Xing or Info header in front of the audio, with zeros around the header.
		/// The header follows the side information: 32 bytes, 17 for MPEG-1 mono and MPEG-2 stereo, 9 for MPEG-2 mono
		/// (ISO/IEC 11172-3 2.4.1.7, ISO/IEC 13818-3 2.4.1.7).
		/// </summary>
		/// <param name="header">The header, as <see cref="CreateXingHeader"/> makes it.</param>
		/// <inheritdoc cref="CreateFrameHeader" path="/param"/>
		public static byte[] CreateXingFrame (byte[] header, bool mpeg2 = false, int bitrateKbps = 128, int sampleRate = 44100, int channelMode = 0)
		{
			var frame = CreateAudioFrame (mpeg2, 3, bitrateKbps, sampleRate, channelMode: channelMode);
			var mono = channelMode == 3;
			header.CopyTo (frame, 4 + (mpeg2 ? (mono ? 9 : 17) : (mono ? 17 : 32)));
			return frame;
		}

		/// <summary>
		/// Creates the VBRI header a Fraunhofer encoder writes 32 bytes into a frame: "VBRI", the version, delay and
		/// quality (16-bit big-endian), the byte and frame counts (32-bit big-endian), then a table of contents
		/// with 0 entries (scale 1, 2 bytes per entry, 100 frames per entry).
		/// </summary>
		/// <param name="frameCount">Total number of frames.</param>
		/// <param name="byteCount">Total number of bytes.</param>
		public static byte[] CreateVbriHeader (uint frameCount, uint byteCount) =>
			[.. "VBRI"u8, .. BigEndian16 (1), .. BigEndian16 (0), .. BigEndian16 (75), .. BigEndian (byteCount), .. BigEndian (frameCount), .. BigEndian16 (0), .. BigEndian16 (1), .. BigEndian16 (2), .. BigEndian16 (100)];

		/// <summary>
		/// Creates an MP3 file: an ID3v2 tag as the library renders it holding <paramref name="title"/> and
		/// <paramref name="artist"/>, then four MPEG-1 Layer III frames (ISO/IEC 11172-3 §2.4.1).
		/// </summary>
		public static byte[] CreateMp3WithId3v2 (string title, string? artist = null)
		{
			var tag = new Id3v2Tag { Title = title };
			if (!string.IsNullOrEmpty (artist))
				tag.Artist = artist;

			return [.. tag.Render ().Span, .. Aac.AacTestBuilder.Mp3Frames (4)];
		}

		static int[] BitrateTable (bool mpeg2, int layer) => (mpeg2, layer) switch {
			(false, 1) => V1Layer1,
			(false, 2) => V1Layer2,
			(false, 3) => V1Layer3,
			(true, 1) => V2Layer1,
			(true, 2 or 3) => V2Layer23,
			_ => throw new ArgumentOutOfRangeException (nameof (layer), layer, "Layer is 1, 2 or 3")
		};

		static byte[] BigEndian (uint value) => [(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value];

		static byte[] BigEndian16 (ushort value) => [(byte)(value >> 8), (byte)value];
	}
}
