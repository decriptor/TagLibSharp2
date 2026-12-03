// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Text;
using TagLibSharp2.Core;

namespace TagLibSharp2.Tests.Mp4;

/// <summary>
/// Builds movies from audio and video tracks: tkhd (both versions, any matrix), hdlr, and one sample entry
/// (ISO/IEC 14496-12 §8.3.2, §8.4.3, §12.1.3 VisualSampleEntry, §12.2.3 AudioSampleEntry).
/// </summary>
internal static class Mp4TrackTestBuilder
{
	internal const uint MovieTimescale = 1000;
	internal const uint MovieDuration = 2000;

	/// <summary>The tkhd matrix's a, b, c and d terms in 16.16 (§8.3.2.3). x, y, u and v are 0; w is 1.0 in 2.30.</summary>
	internal readonly record struct Matrix (int A, int B, int C, int D)
	{
		public static Matrix Identity => new (0x10000, 0, 0, 0x10000);
	}

	/// <summary>ftyp and a moov holding mvhd and the tracks, in the order given.</summary>
	internal static byte[] Movie (params byte[][] traks) =>
		[
			.. Mp4TestBuilder.CreateFtypBox ("isom", 512, "isom", "mp41"),
			.. Mp4TestBuilder.CreateMoovBox ([Mp4TestBuilder.CreateMvhdBox (MovieDuration, MovieTimescale), .. traks]),
		];

	/// <summary>A track whose only sample entry is a VisualSampleEntry of <paramref name="sampleType"/>.</summary>
	internal static byte[] VideoTrak (
		uint trackId,
		string sampleType,
		ushort width,
		ushort height,
		string handler = "vide",
		Matrix? matrix = null,
		byte tkhdVersion = 0,
		byte[]? sampleChildren = null,
		byte[]? tref = null,
		int? tkhdLength = null) =>
		Trak (Tkhd (trackId, tkhdVersion, matrix ?? Matrix.Identity, width, height, tkhdLength), tref, handler, MovieTimescale,
			VisualSampleEntry (sampleType, width, height, sampleChildren ?? []));

	/// <summary>An AAC sound track: mp4a with <paramref name="esds"/>, by default an esds of object type 0x40.</summary>
	/// <paramref name="soundVersion"/> 1 or 2 writes a QuickTime sound description of that version, whose 16 or 36
	/// extra bytes come before the esds.
	/// <paramref name="sampleType"/> names another entry, such as QuickTime's <c>.mp3</c>, whose children are
	/// <paramref name="esds"/> when given. <paramref name="chunkOffset"/> adds an stco with one chunk at that file offset.
	internal static byte[] AudioTrak (uint trackId, uint sampleRate = 44100, ushort channels = 2, byte[]? tref = null, byte[]? esds = null,
		ushort soundVersion = 0, string sampleType = "mp4a", uint? chunkOffset = null, string handler = "soun", bool co64 = false) =>
		Trak (Tkhd (trackId, 0, Matrix.Identity, 0, 0), tref, handler, sampleRate,
			AudioSampleEntry (sampleType, sampleRate, channels, esds ?? (sampleType == "mp4a" ? Esds (0x40) : []), soundVersion),
			chunkOffset is not uint at ? [] : co64
				? Mp4TestBuilder.CreateFullBox ("co64", 0, 0, [0, 0, 0, 1, 0, 0, 0, 0, (byte)(at >> 24), (byte)(at >> 16), (byte)(at >> 8), (byte)at])
				: Mp4TestBuilder.CreateFullBox ("stco", 0, 0, [0, 0, 0, 1, (byte)(at >> 24), (byte)(at >> 16), (byte)(at >> 8), (byte)at]));

	/// <summary>A tref box with one chap reference naming <paramref name="trackIds"/> (§8.3.3).</summary>
	internal static byte[] ChapterReference (params uint[] trackIds)
	{
		using var ids = new BinaryDataBuilder ();
		foreach (var id in trackIds)
			ids.AddUInt32BE (id);
		return Mp4TestBuilder.CreateBox ("tref", Mp4TestBuilder.CreateBox ("chap", ids.ToArray ()));
	}

	/// <summary>
	/// An esds box: ES_Descriptor (tag 3) holding a DecoderConfigDescriptor (tag 4) with
	/// <paramref name="objectTypeIndication"/> (ISO/IEC 14496-1 §7.2.6.5, §7.2.6.6; ISO/IEC 14496-14 §5.6).
	/// </summary>
	/// <param name="objectTypeIndication">The object type, such as 0x20 (MPEG-4 Visual) or 0x6C (JPEG).</param>
	/// <param name="esFlags">The ES_Descriptor flags byte: 0x80 streamDependenceFlag, 0x40 URL_Flag, 0x20 OCRstreamFlag.</param>
	internal static byte[] Esds (byte objectTypeIndication, byte esFlags = 0)
	{
		byte[] decoderConfig = [0x04, 13, objectTypeIndication, 0x11, 0, 0, 0, 0, 0x01, 0, 0, 0, 0x01, 0, 0];
		using var optional = new BinaryDataBuilder ();
		if ((esFlags & 0x80) != 0)
			optional.AddUInt16BE (7);
		if ((esFlags & 0x40) != 0) {
			optional.Add ((byte)3);
			optional.Add ("u:x"u8.ToArray ());
		}
		if ((esFlags & 0x20) != 0)
			optional.AddUInt16BE (9);

		byte[] body = [0, 1, esFlags, .. optional.ToArray (), .. decoderConfig];
		return Mp4TestBuilder.CreateFullBox ("esds", 0, 0, [0x03, (byte)body.Length, .. body]);
	}

	static byte[] Trak (byte[] tkhd, byte[]? tref, string handler, uint mediaTimescale, byte[] sampleEntry, byte[]? stblTail = null)
	{
		var stsd = Mp4TestBuilder.CreateFullBox ("stsd", 0, 0, [0, 0, 0, 1, .. sampleEntry]);
		var minf = Mp4TestBuilder.CreateBox ("minf", Mp4TestBuilder.CreateBox ("stbl", [.. stsd, .. stblTail ?? []]));
		var mdia = Mp4TestBuilder.CreateBox ("mdia", [.. Mdhd (mediaTimescale), .. Hdlr (handler), .. minf]);
		return Mp4TestBuilder.CreateBox ("trak", [.. tkhd, .. tref ?? [], .. mdia]);
	}

	/// <summary>
	/// tkhd: the matrix is at payload offset 40 in version 0 and 52 in version 1, then width and height in 16.16.
	/// <paramref name="length"/> cuts the payload (version and flags included) to that many bytes.
	/// </summary>
	static byte[] Tkhd (uint trackId, byte version, Matrix matrix, ushort width, ushort height, int? length = null)
	{
		using var body = new BinaryDataBuilder ();
		var timeSize = version == 1 ? 8 : 4;
		body.AddZeros (timeSize * 2);
		body.AddUInt32BE (trackId);
		body.AddZeros (4);
		body.AddZeros (timeSize - 4);
		body.AddUInt32BE (MovieDuration);
		body.AddZeros (16);
		body.AddInt32BE (matrix.A);
		body.AddInt32BE (matrix.B);
		body.AddZeros (4);
		body.AddInt32BE (matrix.C);
		body.AddInt32BE (matrix.D);
		body.AddZeros (12);
		body.AddInt32BE (0x40000000);
		body.AddUInt32BE ((uint)width << 16);
		body.AddUInt32BE ((uint)height << 16);
		var full = Mp4TestBuilder.CreateFullBox ("tkhd", version, 3, body.ToArray ());
		return length is int cut ? Mp4TestBuilder.CreateBox ("tkhd", full[8..(8 + cut)]) : full;
	}

	static byte[] Mdhd (uint timescale)
	{
		using var body = new BinaryDataBuilder ();
		body.AddZeros (8);
		body.AddUInt32BE (timescale);
		body.AddUInt32BE (timescale * 2);
		body.AddUInt16BE (0x55C4);
		body.AddZeros (2);
		return Mp4TestBuilder.CreateFullBox ("mdhd", 0, 0, body.ToArray ());
	}

	static byte[] Hdlr (string handler) =>
		Mp4TestBuilder.CreateFullBox ("hdlr", 0, 0, [0, 0, 0, 0, .. Encoding.ASCII.GetBytes (handler), .. new byte[12], 0]);

	/// <summary>VisualSampleEntry: 8 bytes of SampleEntry, then 70 bytes with width and height at 24 and 26, then boxes.</summary>
	static byte[] VisualSampleEntry (string type, ushort width, ushort height, byte[] children)
	{
		using var body = new BinaryDataBuilder ();
		body.AddZeros (6);
		body.AddUInt16BE (1);
		body.AddZeros (16);
		body.AddUInt16BE (width);
		body.AddUInt16BE (height);
		body.AddUInt32BE (0x00480000);
		body.AddUInt32BE (0x00480000);
		body.AddZeros (4);
		body.AddUInt16BE (1);
		body.AddZeros (32);
		body.AddUInt16BE (0x0018);
		body.AddUInt16BE (0xFFFF);
		body.Add (children);
		return Mp4TestBuilder.CreateBox (type, body.ToArray ());
	}

	/// <summary>AudioSampleEntry: 8 bytes of SampleEntry, then channelcount, samplesize and samplerate (16.16), then boxes.</summary>
	static byte[] AudioSampleEntry (string type, uint sampleRate, ushort channels, byte[] children, ushort soundVersion = 0)
	{
		using var body = new BinaryDataBuilder ();
		body.AddZeros (6);
		body.AddUInt16BE (1);
		body.AddUInt16BE (soundVersion);
		body.AddZeros (6);
		body.AddUInt16BE (channels);
		body.AddUInt16BE (16);
		body.AddZeros (4);
		body.AddUInt32BE (sampleRate << 16);
		body.AddZeros (soundVersion switch { 1 => 16, 2 => 36, _ => 0 });
		body.Add (children);
		return Mp4TestBuilder.CreateBox (type, body.ToArray ());
	}
}
