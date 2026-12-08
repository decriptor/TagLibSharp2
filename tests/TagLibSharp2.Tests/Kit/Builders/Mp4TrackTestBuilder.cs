// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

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
			TestBuilders.Mp4.CreateVisualSampleEntry (sampleType, width, height, sampleChildren ?? []));

	/// <summary>An AAC sound track: mp4a with <paramref name="esds"/>, by default an esds of object type 0x40.</summary>
	/// <remarks>
	/// <paramref name="soundVersion"/> 1 or 2 writes a QuickTime sound description of that version, whose 16 or 36
	/// extra bytes come before the esds.
	/// <paramref name="sampleType"/> names another entry, such as QuickTime's <c>.mp3</c>, whose children are
	/// <paramref name="esds"/> when given. <paramref name="chunkOffset"/> adds an stco (or a co64 when
	/// <paramref name="co64"/> is true) with one chunk at that file offset.
	/// </remarks>
	internal static byte[] AudioTrak (uint trackId, uint sampleRate = 44100, ushort channels = 2, byte[]? tref = null, byte[]? esds = null,
		ushort soundVersion = 0, string sampleType = "mp4a", uint? chunkOffset = null, string handler = "soun", bool co64 = false) =>
		Trak (Tkhd (trackId, 0, Matrix.Identity, 0, 0), tref, handler, sampleRate,
			TestBuilders.Mp4.CreateAudioSampleEntry (sampleType, sampleRate, channels, esds ?? (sampleType == "mp4a" ? Esds (0x40) : []), soundVersion: soundVersion),
			chunkOffset is not uint at ? [] : co64
				? TestBuilders.Mp4.CreateChunkOffset64Box (at)
				: TestBuilders.Mp4.CreateChunkOffsetBox (at));

	/// <summary>A tref box with one chap reference naming <paramref name="trackIds"/> (§8.3.3).</summary>
	internal static byte[] ChapterReference (params uint[] trackIds) =>
		TestBuilders.Mp4.CreateTrackReferenceBox ("chap", trackIds);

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
		var stsd = TestBuilders.Mp4.CreateEntryListBox ("stsd", sampleEntry);
		var minf = TestBuilders.Mp4.CreateContainerBox ("minf", TestBuilders.Mp4.CreateContainerBox ("stbl", stsd, stblTail ?? []));
		var mdia = TestBuilders.Mp4.CreateContainerBox ("mdia", TestBuilders.Mp4.CreateMdhd (mediaTimescale, mediaTimescale * 2), TestBuilders.Mp4.CreateHdlr (handler), minf);
		return TestBuilders.Mp4.CreateContainerBox ("trak", tkhd, tref ?? [], mdia);
	}

	/// <summary>
	/// tkhd: the matrix is at payload offset 40 in version 0 and 52 in version 1, then width and height in 16.16.
	/// <paramref name="length"/> cuts the payload (version and flags included) to that many bytes.
	/// </summary>
	static byte[] Tkhd (uint trackId, byte version, Matrix matrix, ushort width, ushort height, int? length = null)
	{
		var full = TestBuilders.Mp4.CreateTkhd (trackId, MovieDuration, version, 3, 0, width, height, (matrix.A, matrix.B, matrix.C, matrix.D));
		return length is int cut ? TestBuilders.Mp4.CreateBox ("tkhd", full[8..(8 + cut)]) : full;
	}
}
