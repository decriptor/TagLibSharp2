// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;

namespace TagLibSharp2.Tests.Kit.Builders;

/// <summary>
/// MP4 files in the shapes ffmpeg 9.1 writes: a movie that holds only its first samples and then movie fragments
/// with no mehd, an AAC edit list that skips encoder priming, and an 8-byte <c>disk</c> atom beside a 4-byte <c>tmpo</c>.
/// </summary>
public static class Mp4LayoutBuilder
{
	/// <summary>
	/// moov holds <paramref name="moovSamples"/> of <paramref name="sampleSize"/> bytes and
	/// <paramref name="sampleDuration"/> ticks; mvhd and mdhd name only that span. Then <paramref name="fragments"/>
	/// moof boxes, each with <paramref name="samplesPerFragment"/> samples, and one mdat of every sample.
	/// No mehd (ISO/IEC 14496-12 §8.8.2: the overall duration is found from the fragments). Each tfhd carries the sample
	/// duration and size, as ffmpeg's do; the trex carries them too. With <paramref name="video"/> the one track is an
	/// avc1 video track, as ffmpeg writes a fragmented file with no audio. <paramref name="mdatBytes"/> cuts the media
	/// data short of what the sample sizes claim, as a damaged file does.
	/// </summary>
	public static byte[] HybridFragmented (
		uint timescale,
		uint sampleDuration,
		uint moovSamples,
		uint sampleSize,
		uint fragments,
		uint samplesPerFragment,
		bool video = false,
		uint? mdatBytes = null)
	{
		var moovTicks = (ulong)sampleDuration * moovSamples;
		var totalSamples = moovSamples + fragments * samplesPerFragment;
		var stbl = TestBuilders.Mp4.CreateContainerBox (
			"stbl",
			TestBuilders.Mp4.CreateEntryListBox ("stsd", video
				? TestBuilders.Mp4.CreateVisualSampleEntry ("avc1", 160, 120, [])
				: TestBuilders.Mp4.CreateAudioSampleEntry ("mp4a", timescale, 2, [])),
			TestBuilders.Mp4.CreateTimeToSampleBox ((moovSamples, sampleDuration)),
			TestBuilders.Mp4.CreateFullBox ("stsc", 0, 0, Words (0)),
			TestBuilders.Mp4.CreateFullBox ("stsz", 0, 0, Words (sampleSize, moovSamples)),
			TestBuilders.Mp4.CreateFullBox ("stco", 0, 0, Words (0)));
		var mdia = TestBuilders.Mp4.CreateContainerBox (
			"mdia",
			TestBuilders.Mp4.CreateMdhd (timescale, moovTicks, version: moovTicks > uint.MaxValue ? (byte)1 : (byte)0),
			video ? TestBuilders.Mp4.CreateHdlr ("vide", "VideoHandler") : TestBuilders.Mp4.CreateHdlr ("soun", "SoundHandler"),
			TestBuilders.Mp4.CreateContainerBox ("minf", video ? TestBuilders.Mp4.CreateVmhd () : TestBuilders.Mp4.CreateSmhd (), TestBuilders.Mp4.CreateDinf (), stbl));
		var trak = TestBuilders.Mp4.CreateContainerBox (
			"trak",
			TestBuilders.Mp4.CreateTkhd (1, moovTicks, flags: 3, volume: video ? (short)0 : (short)0x0100),
			mdia);
		var trex = TestBuilders.Mp4.CreateFullBox ("trex", 0, 0, Words (1, 1, sampleDuration, sampleSize, 0));
		var moov = TestBuilders.Mp4.CreateContainerBox (
			"moov",
			TestBuilders.Mp4.CreateMvhd (moovTicks, timescale),
			trak,
			TestBuilders.Mp4.CreateContainerBox ("mvex", trex));
		var parts = new List<byte[]> {
			TestBuilders.Mp4.CreateFtyp ("iso5", 0, "iso5"),
			moov,
			TestBuilders.Mp4.CreateBox ("mdat", new byte[mdatBytes ?? sampleSize * totalSamples]),
		};
		for (var i = 0u; i < fragments; i++)
			parts.Add (Moof (i + 1, samplesPerFragment, sampleDuration, sampleSize));
		return Concat (parts);
	}

	/// <summary>
	/// A muxed fragmented file, as ffmpeg's <c>-movflags frag_keyframe</c> writes one with audio and video: an audio
	/// track (ID 1) and an avc1 video track (ID 2), each with <paramref name="moovSamples"/> samples of
	/// <paramref name="sampleDuration"/> ticks in moov, which mvhd and both mdhd name, then <paramref name="fragments"/>
	/// moof boxes, each with a traf per track: <paramref name="audioPerFragment"/> audio samples and
	/// <paramref name="videoPerFragment"/> video samples. No mehd (ISO/IEC 14496-12 §8.8.2).
	/// </summary>
	public static byte[] MuxedFragmented (
		uint timescale,
		uint sampleDuration,
		uint moovSamples,
		uint sampleSize,
		uint fragments,
		uint audioPerFragment,
		uint videoPerFragment)
	{
		var moovTicks = (ulong)sampleDuration * moovSamples;
		byte[] Trak (uint id, bool video)
		{
			var stbl = TestBuilders.Mp4.CreateContainerBox (
				"stbl",
				TestBuilders.Mp4.CreateEntryListBox ("stsd", video
					? TestBuilders.Mp4.CreateVisualSampleEntry ("avc1", 160, 120, [])
					: TestBuilders.Mp4.CreateAudioSampleEntry ("mp4a", timescale, 2, [])),
				TestBuilders.Mp4.CreateTimeToSampleBox ((moovSamples, sampleDuration)),
				TestBuilders.Mp4.CreateFullBox ("stsc", 0, 0, Words (0)),
				TestBuilders.Mp4.CreateFullBox ("stsz", 0, 0, Words (sampleSize, moovSamples)),
				TestBuilders.Mp4.CreateFullBox ("stco", 0, 0, Words (0)));
			var mdia = TestBuilders.Mp4.CreateContainerBox (
				"mdia",
				TestBuilders.Mp4.CreateMdhd (timescale, moovTicks),
				video ? TestBuilders.Mp4.CreateHdlr ("vide", "VideoHandler") : TestBuilders.Mp4.CreateHdlr ("soun", "SoundHandler"),
				TestBuilders.Mp4.CreateContainerBox ("minf", video ? TestBuilders.Mp4.CreateVmhd () : TestBuilders.Mp4.CreateSmhd (), TestBuilders.Mp4.CreateDinf (), stbl));
			return TestBuilders.Mp4.CreateContainerBox ("trak", TestBuilders.Mp4.CreateTkhd (id, moovTicks, flags: 3, volume: video ? (short)0 : (short)0x0100), mdia);
		}

		var moov = TestBuilders.Mp4.CreateContainerBox (
			"moov",
			TestBuilders.Mp4.CreateMvhd (moovTicks, timescale),
			Trak (1, video: false),
			Trak (2, video: true),
			TestBuilders.Mp4.CreateContainerBox ("mvex",
				TestBuilders.Mp4.CreateFullBox ("trex", 0, 0, Words (1, 1, sampleDuration, sampleSize, 0)),
				TestBuilders.Mp4.CreateFullBox ("trex", 0, 0, Words (2, 1, sampleDuration, sampleSize, 0))));
		var total = 2 * moovSamples + fragments * (audioPerFragment + videoPerFragment);
		var parts = new List<byte[]> {
			TestBuilders.Mp4.CreateFtyp ("iso5", 0, "iso5"),
			moov,
			TestBuilders.Mp4.CreateBox ("mdat", new byte[sampleSize * total]),
		};
		for (var i = 0u; i < fragments; i++) {
			parts.Add (TestBuilders.Mp4.CreateContainerBox (
				"moof",
				TestBuilders.Mp4.CreateFullBox ("mfhd", 0, 0, Words (i + 1)),
				Traf (1, audioPerFragment, sampleDuration, sampleSize),
				Traf (2, videoPerFragment, sampleDuration, sampleSize)));
		}

		return Concat (parts);
	}

	/// <summary>
	/// The ffmpeg AAC layout: mvhd and tkhd carry the presentation duration, mdhd the longer media duration, and
	/// one elst entry whose segment_duration is the presentation and whose media_time is the priming (ISO/IEC
	/// 14496-12 §8.3.2 and §8.6.6).
	/// </summary>
	public static byte[] PresentationEdit (
		uint movieTimescale,
		uint presentation,
		uint mediaTimescale,
		uint mediaDuration,
		uint mediaTime)
	{
		var samples = mediaDuration / 1024;
		var stbl = TestBuilders.Mp4.CreateContainerBox (
			"stbl",
			TestBuilders.Mp4.CreateEntryListBox ("stsd", TestBuilders.Mp4.CreateAudioSampleEntry ("mp4a", mediaTimescale, 2, [])),
			TestBuilders.Mp4.CreateTimeToSampleBox ((samples, 1024)),
			TestBuilders.Mp4.CreateFullBox ("stsc", 0, 0, Words (0)),
			TestBuilders.Mp4.CreateFullBox ("stsz", 0, 0, Words (1, samples)),
			TestBuilders.Mp4.CreateFullBox ("stco", 0, 0, Words (0)));
		var mdia = TestBuilders.Mp4.CreateContainerBox (
			"mdia",
			TestBuilders.Mp4.CreateMdhd (mediaTimescale, mediaDuration),
			TestBuilders.Mp4.CreateHdlr ("soun", "SoundHandler"),
			TestBuilders.Mp4.CreateContainerBox ("minf", TestBuilders.Mp4.CreateSmhd (), TestBuilders.Mp4.CreateDinf (), stbl));
		var trak = TestBuilders.Mp4.CreateContainerBox (
			"trak",
			TestBuilders.Mp4.CreateTkhd (1, presentation, flags: 3, volume: 0x0100),
			TestBuilders.Mp4.CreateContainerBox ("edts", TestBuilders.Mp4.CreateEditListBox ((presentation, mediaTime))),
			mdia);
		return Concat (new byte[][] {
			TestBuilders.Mp4.CreateFtyp ("M4A ", 0, "M4A "),
			TestBuilders.Mp4.CreateContainerBox ("moov", TestBuilders.Mp4.CreateMvhd (presentation, movieTimescale), trak),
			TestBuilders.Mp4.CreateBox ("mdat", new byte[samples]),
		});
	}

	/// <summary>
	/// A trak (ISO/IEC 14496-12 §8.3.1): a tkhd of <paramref name="presentation"/> movie units, <paramref name="edts"/>
	/// and <paramref name="tref"/> when given, and an mdia of an mdhd (<paramref name="timescale"/>,
	/// <paramref name="mediaDuration"/>), a hdlr of <paramref name="handler"/> and a minf whose stbl holds an stsd of
	/// <paramref name="sampleEntry"/> and then <paramref name="tables"/> (stts, ctts, stsc, stsz or stz2, stco) as given.
	/// </summary>
	public static byte[] Track (
		uint id,
		string handler,
		uint timescale,
		ulong mediaDuration,
		ulong presentation,
		byte[] sampleEntry,
		byte[][] tables,
		byte[]? edts = null,
		byte[]? tref = null)
	{
		var stbl = TestBuilders.Mp4.CreateContainerBox ("stbl", [TestBuilders.Mp4.CreateEntryListBox ("stsd", sampleEntry), .. tables]);
		var header = handler switch {
			"vide" => TestBuilders.Mp4.CreateVmhd (),
			"soun" => TestBuilders.Mp4.CreateSmhd (),
			_ => TestBuilders.Mp4.CreateFullBox ("nmhd", 0, 0, []),
		};
		var mdia = TestBuilders.Mp4.CreateContainerBox (
			"mdia",
			TestBuilders.Mp4.CreateMdhd (timescale, mediaDuration),
			TestBuilders.Mp4.CreateHdlr (handler),
			TestBuilders.Mp4.CreateContainerBox ("minf", header, TestBuilders.Mp4.CreateDinf (), stbl));
		return TestBuilders.Mp4.CreateContainerBox (
			"trak",
			TestBuilders.Mp4.CreateTkhd (id, presentation, flags: 3, volume: handler == "soun" ? (short)0x0100 : (short)0),
			tref ?? [],
			edts ?? [],
			mdia);
	}

	/// <summary>
	/// ftyp, a moov of an mvhd (<paramref name="timescale"/>, <paramref name="duration"/>), <paramref name="traks"/>
	/// and <paramref name="moovTail"/> (an mvex or a udta, say), an mdat of <paramref name="mdatBytes"/> zero bytes,
	/// then <paramref name="fragments"/> (moof boxes).
	/// </summary>
	public static byte[] Movie (uint timescale, ulong duration, byte[][] traks, int mdatBytes, byte[]? moovTail = null, byte[][]? fragments = null)
	{
		var parts = new List<byte[]> {
			TestBuilders.Mp4.CreateFtyp ("isom", 512, "isom", "mp41"),
			TestBuilders.Mp4.CreateContainerBox ("moov", [TestBuilders.Mp4.CreateMvhd (duration, timescale), .. traks, moovTail ?? []]),
			TestBuilders.Mp4.CreateBox ("mdat", new byte[mdatBytes]),
		};
		parts.AddRange (fragments ?? []);
		return Concat (parts);
	}

	/// <summary>An stsc of no rows and an stco of no chunks, for a track whose sample positions no test reads.</summary>
	public static byte[][] NoChunks () =>
		[TestBuilders.Mp4.CreateFullBox ("stsc", 0, 0, Words (0)), TestBuilders.Mp4.CreateFullBox ("stco", 0, 0, Words (0))];

	/// <summary>
	/// A moof (ISO/IEC 14496-12 §8.8.4) of an mfhd and one traf for <paramref name="trackId"/>: a tfhd with
	/// default-base-is-moof and the default sample duration and size, and a trun of <paramref name="samples"/> samples.
	/// </summary>
	public static byte[] Fragment (uint sequence, uint trackId, uint samples, uint sampleDuration, uint sampleSize) =>
		TestBuilders.Mp4.CreateContainerBox (
			"moof",
			TestBuilders.Mp4.CreateFullBox ("mfhd", 0, 0, Words (sequence)),
			Traf (trackId, samples, sampleDuration, sampleSize));

	/// <summary>
	/// A moof (ISO/IEC 14496-12 §8.8.4) of an mfhd and one traf for <paramref name="trackId"/> that leaves the sample
	/// duration and size to the trex: a tfhd with default-base-is-moof and no defaults, and a trun of
	/// <paramref name="samples"/> samples with only a data_offset, to the body of an mdat that follows the moof.
	/// </summary>
	public static byte[] Fragment (uint sequence, uint trackId, uint samples)
	{
		byte[] Moof (uint dataOffset) =>
			TestBuilders.Mp4.CreateContainerBox (
				"moof",
				TestBuilders.Mp4.CreateFullBox ("mfhd", 0, 0, Words (sequence)),
				TestBuilders.Mp4.CreateContainerBox (
					"traf",
					TestBuilders.Mp4.CreateFullBox ("tfhd", 0, 0x20000, Words (trackId)),
					TestBuilders.Mp4.CreateFullBox ("trun", 0, 0x1, Words (samples, dataOffset))));

		// data_offset is from the start of the moof (default-base-is-moof) to the first byte after the mdat header.
		return Moof ((uint)Moof (0).Length + 8);
	}

	/// <summary>
	/// A trex (ISO/IEC 14496-12 §8.8.3) for <paramref name="trackId"/>: sample description 1, the default sample
	/// duration and size, and default sample flags of 0.
	/// </summary>
	public static byte[] Trex (uint trackId, uint sampleDuration, uint sampleSize) =>
		TestBuilders.Mp4.CreateFullBox ("trex", 0, 0, Words (trackId, 1, sampleDuration, sampleSize, 0));

	/// <summary>An mvex (ISO/IEC 14496-12 §8.8.1) of one trex per track ID, each with no defaults.</summary>
	public static byte[] Mvex (params uint[] trackIds) =>
		TestBuilders.Mp4.CreateContainerBox ("mvex", [.. trackIds.Select (id => TestBuilders.Mp4.CreateFullBox ("trex", 0, 0, Words (id, 1, 0, 0, 0)))]);

	/// <summary>
	/// <c>disk</c> with 8 data bytes and <c>tmpo</c> with 4, the widths a no-op save has to keep.
	/// ffmpeg 9.1 <c>-metadata disc=1/2</c> writes disk as
	/// <c>00 00 00 20 64 69 73 6b 00 00 00 18 64 61 74 61 00 00 00 00 00 00 00 00 00 00 00 01 00 02 00 00</c>
	/// (type 0, then 8 bytes: reserved, disc, total, reserved). The same ffmpeg writes tmpo value 120 as 2 bytes;
	/// a 4-byte big-endian integer (type 0x15) is the form a save must not shorten.
	/// </summary>
	public static byte[] FfmpegDiscAndTempo (ushort disc, ushort total, uint beatsPerMinute)
	{
		var disk = TestBuilders.Mp4.CreateIlstChild ("disk", 0, [
			0, 0, (byte)(disc >> 8), (byte)disc, (byte)(total >> 8), (byte)total, 0, 0,
		]);
		var tempo = TestBuilders.Mp4.CreateIlstChild ("tmpo", 0x15, [
			(byte)(beatsPerMinute >> 24),
			(byte)(beatsPerMinute >> 16),
			(byte)(beatsPerMinute >> 8),
			(byte)beatsPerMinute,
		]);
		return TestBuilders.Mp4.CreateWithIlstAtoms (disk, tempo);
	}

	// tfhd flags 0x20000: default-base-is-moof, no defaults of its own, so trex supplies duration and size.
	// trun flags 0: a sample count and nothing else.
	// ffmpeg 9.1 writes each tfhd with its own default sample duration and size (flags 0x39: base data offset, default
	// duration, size and flags), so a fragment's samples don't depend on the trex; here default-base-is-moof (0x20000)
	// with the duration (0x08) and size (0x10).
	static byte[] Moof (uint sequence, uint samples, uint sampleDuration, uint sampleSize) =>
		TestBuilders.Mp4.CreateContainerBox (
			"moof",
			TestBuilders.Mp4.CreateFullBox ("mfhd", 0, 0, Words (sequence)),
			Traf (1, samples, sampleDuration, sampleSize));

	static byte[] Traf (uint trackId, uint samples, uint sampleDuration, uint sampleSize) =>
		TestBuilders.Mp4.CreateContainerBox (
			"traf",
			TestBuilders.Mp4.CreateFullBox ("tfhd", 0, 0x20018, Words (trackId, sampleDuration, sampleSize)),
			TestBuilders.Mp4.CreateFullBox ("trun", 0, 0, Words (samples)));

	/// <summary>Each value as an unsigned 32-bit integer, most significant byte first, as ISO/IEC 14496-12 writes its fields.</summary>
	public static byte[] Words (params uint[] values)
	{
		var bytes = new byte[values.Length * 4];
		for (var i = 0; i < values.Length; i++)
			BinaryPrimitives.WriteUInt32BigEndian (bytes.AsSpan (i * 4), values[i]);
		return bytes;
	}

	static byte[] Concat (List<byte[]> parts)
	{
		var length = 0;
		foreach (var part in parts)
			length += part.Length;
		var result = new byte[length];
		var at = 0;
		foreach (var part in parts) {
			part.CopyTo (result, at);
			at += part.Length;
		}

		return result;
	}

	static byte[] Concat (byte[][] parts) => Concat (new List<byte[]> (parts));
}
