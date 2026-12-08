// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using TagLibSharp2.Core;
using TagLibSharp2.Mp4;
using TagLibSharp2.Tests.Kit;

namespace TagLibSharp2.Tests.Mp4;

/// <summary>
/// An MP4 audio track's bitrate is its sample bytes over its duration (sample table or movie fragments), as ffprobe
/// reports it; what the codec declares (esds, the ALAC cookie) is the fallback (#296).
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Mp4")]
public class Mp4MeasuredBitrateTests
{
	sealed class Builder
	{
		readonly List<byte> _bytes = [];

		public byte[] ToArray () => _bytes.ToArray ();

		public void Box (string type, Action<Builder>? children = null, byte[]? payload = null)
		{
			var start = _bytes.Count;
			_bytes.AddRange (new byte[4]);
			_bytes.AddRange (Encoding.Latin1.GetBytes (type));
			if (payload is not null)
				_bytes.AddRange (payload);
			children?.Invoke (this);
			BinaryPrimitives.WriteUInt32BigEndian (CollectionsMarshal.AsSpan (_bytes).Slice (start), (uint)(_bytes.Count - start));
		}
	}

	static byte[] U32 (params uint[] values)
	{
		var bytes = new byte[values.Length * 4];
		for (var i = 0; i < values.Length; i++)
			BinaryPrimitives.WriteUInt32BigEndian (bytes.AsSpan (i * 4), values[i]);
		return bytes;
	}

	static byte[] Concat (params byte[][] parts) => [.. parts.SelectMany (part => part)];

	// An audio track with an "Opus" sample entry (no codec bitrate field), a 48000 Hz timescale, an empty sample
	// table, and no duration in mvhd or mdhd, like a fragmented file.
	static byte[] Fragmented (byte[] tfhd, byte[][] truns, int mdatBytes, uint trackId = 1, uint trexSize = 0, uint trexDuration = 0)
	{
		var b = new Builder ();
		b.Box ("ftyp", payload: Concat ("iso5"u8.ToArray (), U32 (0), "iso5"u8.ToArray ()));
		b.Box ("moov", moov => {
			moov.Box ("mvhd", payload: Concat (U32 (0, 0, 0, 48000, 0), new byte[80]));
			moov.Box ("trak", trak => {
				trak.Box ("tkhd", payload: Concat (U32 (3, 0, 0, trackId), new byte[68]));
				trak.Box ("mdia", mdia => {
					mdia.Box ("mdhd", payload: Concat (U32 (0, 0, 0, 48000, 0), [0x55, 0xC4, 0, 0]));
					mdia.Box ("hdlr", payload: Concat (U32 (0, 0), "soun"u8.ToArray (), new byte[13]));
					mdia.Box ("minf", minf => minf.Box ("stbl", stbl => {
						stbl.Box ("stsd", stsd => stsd.Box ("Opus", payload:
							Concat (new byte[6], [0, 1], new byte[8], [0, 2, 0, 16, 0, 0, 0, 0, 0xBB, 0x80, 0, 0])),
							payload: U32 (0, 1));
						stbl.Box ("stsz", payload: U32 (0, 0, 0));
					}));
				});
			});
			moov.Box ("mvex", mvex => mvex.Box ("trex", payload: U32 (0, trackId, 1, trexDuration, trexSize, 0)));
		});
		foreach (var trun in truns) {
			b.Box ("moof", moof => {
				moof.Box ("mfhd", payload: U32 (0, 1));
				moof.Box ("traf", traf => {
					traf.Box ("tfhd", payload: tfhd);
					traf.Box ("trun", payload: trun);
				});
			});
		}

		b.Box ("mdat", payload: new byte[mdatBytes]);
		return b.ToArray ();
	}

	// tfhd with default-base-is-moof (0x20000) and no defaults, for track 1.
	static byte[] Tfhd (uint trackId = 1) => U32 (0x20000, trackId);

	// trun with data_offset, sample_duration and sample_size: flags 0x301.
	static byte[] Trun (uint duration, uint size, int count)
	{
		var body = new List<byte> ();
		body.AddRange (U32 (0x301, (uint)count, 0));
		for (var i = 0; i < count; i++)
			body.AddRange (U32 (duration, size));
		return [.. body];
	}

	// 2 fragments of 50 Opus frames of 960 ticks (20 ms) and 100 bytes: 10000 bytes over 2 s is 40 kbps.
	static readonly byte[][] TwoRuns = [Trun (960, 100, 50), Trun (960, 100, 50)];

	[TestMethod]
	public void Fragmented_Bitrate_IsTheFragmentBytesOverTheirDuration ()
	{
		var file = Fragmented (Tfhd (), TwoRuns, mdatBytes: 10000);

		var result = Mp4File.Read (file);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual ("Opus", result.File!.Properties.Codec);
		Assert.AreEqual (40, result.File.Properties.Bitrate);
		Assert.AreEqual (2.0, result.File.Properties.Duration.TotalSeconds, 0.02); // from the fragments: mvhd and mdhd say 0
	}

	[TestMethod]
	public void Fragmented_ParserAndFileAgree_OnBitrateDurationAndFormat ()
	{
		var file = Fragmented (Tfhd (), TwoRuns, mdatBytes: 10000);

		var parsed = Mp4AudioPropertiesParser.Parse (file);
		var read = Mp4File.Read (file).File!.Properties;

		Assert.AreEqual (40, parsed.Bitrate);
		Assert.AreEqual (read.Bitrate, parsed.Bitrate);
		Assert.AreEqual (read.Duration, parsed.Duration);
		Assert.AreEqual (read.SampleRate, parsed.SampleRate);
		Assert.AreEqual (read.Channels, parsed.Channels);
		Assert.AreEqual (read.Codec, parsed.Codec);
	}

	[TestMethod]
	public void Fragmented_DefaultsFromTfhdAndTrex_ParserReadsThemToo ()
	{
		var trun = U32 (0, 50);
		var fromTfhd = Fragmented (Concat (U32 (0x20000 | 0x8 | 0x10, 1), U32 (960, 100)), [trun, trun], mdatBytes: 10000);
		var fromTrex = Fragmented (Tfhd (), [trun, trun], mdatBytes: 10000, trexSize: 100, trexDuration: 960);

		Assert.AreEqual (40, Mp4AudioPropertiesParser.Parse (fromTfhd).Bitrate);
		Assert.AreEqual (40, Mp4AudioPropertiesParser.Parse (fromTrex).Bitrate);
	}

	[TestMethod]
	public void Fragmented_DefaultsFromTfhdAndTrex_StandForMissingEntries ()
	{
		// tfhd default_sample_duration (0x8) and default_sample_size (0x10); trun with only a sample count
		var tfhd = Concat (U32 (0x20000 | 0x8 | 0x10, 1), U32 (960, 100));
		var trun = U32 (0, 50);
		var fromTfhd = Fragmented (tfhd, [trun, trun], mdatBytes: 10000);
		var fromTrex = Fragmented (Tfhd (), [trun, trun], mdatBytes: 10000, trexSize: 100, trexDuration: 960);

		Assert.AreEqual (40, Mp4File.Read (fromTfhd).File!.Properties.Bitrate);
		Assert.AreEqual (40, Mp4File.Read (fromTrex).File!.Properties.Bitrate);
	}

	[TestMethod]
	public void Fragmented_OtherTrackId_IsNotCounted ()
	{
		var file = Fragmented (Tfhd (trackId: 2), TwoRuns, mdatBytes: 10000);

		Assert.AreEqual (0, Mp4File.Read (file).File!.Properties.Bitrate);
	}

	[TestMethod]
	public void Fragmented_SpanStreamAndPathReads_Agree ()
	{
		var file = Fragmented (Tfhd (), TwoRuns, mdatBytes: 10000);
		var path = Path.Combine (Path.GetTempPath (), $"{Guid.NewGuid ():N}.mp4");
		File.WriteAllBytes (path, file);
		try {
			using var stream = new MemoryStream (file);
			var fromStream = MediaFile.Read (stream, "x.mp4");
			var fromPath = MediaFile.Read (path);

			Assert.AreEqual (40, Mp4File.Read (file).File!.Properties.Bitrate);
			Assert.AreEqual (40, ((Mp4File)fromStream.File!).Properties.Bitrate);
			Assert.AreEqual (40, ((Mp4File)fromPath.File!).Properties.Bitrate);
			(fromStream.File as IDisposable)?.Dispose ();
			(fromPath.File as IDisposable)?.Dispose ();
		} finally {
			File.Delete (path);
		}
	}

	public static IEnumerable<object[]> HostileRuns => [
		[U32 (0x301, uint.MaxValue, 0)], // a count with no entries
		[U32 (0x301, 50, 0, 960, 100)], // a truncated table
		[U32 (0x1, uint.MaxValue, 0)], // a count with no per-sample fields and no default
		[U32 (0xFFFFFF, 10, 0)], // every flag set, nothing after the header
		[U32 (0x301, 2, 0, 0xFFFFFFFF, 0xFFFFFFFF, 0xFFFFFFFF, 0xFFFFFFFF)], // sizes past the bytes present
		[U32 (0x301, 2, 0, 0xFFFFFFFF, 0, 0xFFFFFFFF, 0)], // durations past 2^32, sizes of 0
		[new byte[] { 0, 3, 1 }], // shorter than its header
		[Array.Empty<byte> ()]
	];

	[TestMethod]
	[DynamicData (nameof (HostileRuns))]
	public void Hostile_Trun_ReadsWithoutThrowingAndKeepsNoBitrate (byte[] trun)
	{
		var file = Fragmented (Tfhd (), [trun], mdatBytes: 1000);

		Assert.AreEqual (0, Mp4File.Read (file).File!.Properties.Bitrate);
		Assert.AreEqual (0, Mp4AudioPropertiesParser.Parse (file).Bitrate);
	}

	[TestMethod]
	public void Hostile_DefaultsTimesCount_PastWhatFits_KeepsNoBitrate ()
	{
		// 2^32 - 1 samples of 2^32 - 1 bytes and ticks from tfhd: the products pass 2^63
		var tfhd = Concat (U32 (0x20000 | 0x8 | 0x10, 1), U32 (uint.MaxValue, uint.MaxValue));
		var file = Fragmented (tfhd, [U32 (0, uint.MaxValue)], mdatBytes: 1000);

		Assert.AreEqual (0, Mp4File.Read (file).File!.Properties.Bitrate);
	}

	public static IEnumerable<object[]> HostileTfhds => [
		[U32 (0x20000 | 0x8 | 0x10, 1)], // flags name defaults the box does not hold
		[U32 (0x20000 | 0x1, 1)], // a base_data_offset that is not there
		[new byte[] { 0, 0, 0 }],
		[U32 (0x20000 | 0x1 | 0x2 | 0x8 | 0x10, 1, 0, 0, 0, 0, 0)]
	];

	[TestMethod]
	[DynamicData (nameof (HostileTfhds))]
	public void Hostile_Tfhd_ReadsWithoutThrowing (byte[] tfhd)
	{
		var file = Fragmented (tfhd, TwoRuns, mdatBytes: 10000);

		_ = Mp4File.Read (file).File!.Properties.Bitrate;
		_ = Mp4AudioPropertiesParser.Parse (file);
	}

	[TestMethod]
	public void Hostile_ByteFlipsInTheFragments_NeverThrow ()
	{
		var file = Fragmented (Tfhd (), [Trun (960, 100, 3), Trun (960, 100, 3)], mdatBytes: 600);
		var start = file.AsSpan ().IndexOf ("moof"u8) - 4;

		Hostile.ByteFlips (file, data => {
			_ = Mp4File.Read (data);
			_ = Mp4AudioPropertiesParser.Parse (data);
			using var stream = new MemoryStream (data);
			_ = MediaFile.Read (stream, "x.mp4");
		}, values: [0, 1, 0x7f, 0x80, 0xff], start: start, length: file.Length - start - 600);
	}

	// ffprobe's stream bit_rate (kbps) and duration (s) for each file; the library is within 4%.
	[TestMethod]
	[DataRow ("taglib-samples/sample.m4a", 63.7, 5.255)]
	[DataRow ("taglib-samples/sample_replaygain.m4a", 63.7, 5.255)]
	[DataRow ("taglib-samples/apple_tags.m4a", 21.7, 36.19)]
	[DataRow ("taglib-samples/bgo_701689.m4a", 21.7, 36.19)]
	[DataRow ("generated-covers/qt-artwork.mov", 63.7, 5.23)]
	[DataRow ("opus/correctness_trimming_nobeeps.mp4", 38.9, 12.84)]
	[DataRow ("opus/correctness_trimming_nobeeps-0duration.mp4", 39.5, 12.72)]
	[DataRow ("opus/correctness_trimming_nobeeps-non-0duration.mp4", 39.5, 12.72)]
	public void Read_CorpusFile_IsWithinAFewPercentOfFfprobe (string sample, double bitrate, double seconds)
	{
		var path = Corpus.Sample (sample);
		var bytes = File.ReadAllBytes (path);
		using var stream = new MemoryStream (bytes);
		var fromStream = MediaFile.Read (stream, path);
		var fromPath = MediaFile.Read (path);
		var read = Mp4File.Read (bytes).File!.Properties;

		Assert.AreEqual (bitrate, read.Bitrate, bitrate * 0.04);
		Assert.AreEqual (seconds, read.Duration.TotalSeconds, seconds * 0.04);
		Assert.AreEqual (read.Bitrate, ((Mp4File)fromStream.File!).Properties.Bitrate);
		Assert.AreEqual (read.Bitrate, ((Mp4File)fromPath.File!).Properties.Bitrate);
		Assert.AreEqual (read.Duration, ((Mp4File)fromStream.File!).Properties.Duration);
		Assert.AreEqual (read.Duration, ((Mp4File)fromPath.File!).Properties.Duration);
		(fromStream.File as IDisposable)?.Dispose ();
		(fromPath.File as IDisposable)?.Dispose ();
	}

	static byte[] Progressive (uint mvhdTimescale, uint mvhdDuration, uint mdhdTimescale, uint mdhdDuration, uint sampleSize, uint sampleCount)
	{
		var b = new Builder ();
		b.Box ("ftyp", payload: Concat ("M4A "u8.ToArray (), U32 (0), "M4A "u8.ToArray ()));
		b.Box ("moov", moov => {
			moov.Box ("mvhd", payload: Concat (U32 (0, 0, 0, mvhdTimescale, mvhdDuration), new byte[80]));
			moov.Box ("trak", trak => {
				trak.Box ("tkhd", payload: Concat (U32 (3, 0, 0, 1), new byte[68]));
				trak.Box ("mdia", mdia => {
					mdia.Box ("mdhd", payload: Concat (U32 (0, 0, 0, mdhdTimescale, mdhdDuration), [0x55, 0xC4, 0, 0]));
					mdia.Box ("hdlr", payload: Concat (U32 (0, 0), "soun"u8.ToArray (), new byte[13]));
					mdia.Box ("minf", minf => minf.Box ("stbl", stbl => {
						stbl.Box ("stsd", stsd => stsd.Box ("Opus", payload:
							Concat (new byte[6], [0, 1], new byte[8], [0, 2, 0, 16, 0, 0, 0, 0, 0xBB, 0x80, 0, 0])),
							payload: U32 (0, 1));
						stbl.Box ("stsz", payload: U32 (0, sampleSize, sampleCount));
					}));
				});
			});
		});
		b.Box ("mdat", payload: new byte[sampleSize * sampleCount]);
		return b.ToArray ();
	}

	[TestMethod]
	public void Progressive_DifferingMvhdAndMdhd_ParserAndFileBothUseMdhd ()
	{
		// mvhd says 10 s, mdhd says 5 s; 40000 sample bytes over 5 s = 64 kbps (over 10 s would be 32 kbps) (#307).
		var file = Progressive (mvhdTimescale: 1000, mvhdDuration: 10000, mdhdTimescale: 48000, mdhdDuration: 240000, sampleSize: 400, sampleCount: 100);

		var parsed = Mp4AudioPropertiesParser.Parse (file);
		var read = Mp4File.Read (file).File!.Properties;

		Assert.AreEqual (TimeSpan.FromSeconds (5), read.Duration);
		Assert.AreEqual (read.Duration, parsed.Duration);
		Assert.AreEqual (64, read.Bitrate);
		Assert.AreEqual (read.Bitrate, parsed.Bitrate);
	}

	[TestMethod]
	public void Progressive_ZeroMdhd_ParserAndFileBothFallBackToMvhd ()
	{
		// mdhd duration is 0, mvhd says 5 s; 40000 sample bytes over 5 s = 64 kbps (#307).
		var file = Progressive (mvhdTimescale: 1000, mvhdDuration: 5000, mdhdTimescale: 48000, mdhdDuration: 0, sampleSize: 400, sampleCount: 100);

		var parsed = Mp4AudioPropertiesParser.Parse (file);
		var read = Mp4File.Read (file).File!.Properties;

		Assert.AreEqual (TimeSpan.FromSeconds (5), read.Duration);
		Assert.AreEqual (read.Duration, parsed.Duration);
		Assert.AreEqual (64, read.Bitrate);
		Assert.AreEqual (read.Bitrate, parsed.Bitrate);
	}

	[TestMethod]
	[DataRow ("generated-covers/qt-artwork.mov")]
	[DataRow ("opus/correctness_trimming_nobeeps.mp4")]
	[DataRow ("opus/correctness_trimming_nobeeps-0duration.mp4")]
	[DataRow ("opus/correctness_trimming_nobeeps-non-0duration.mp4")]
	public void Parse_CorpusFile_AgreesWithMp4File (string sample)
	{
		var bytes = File.ReadAllBytes (Corpus.Sample (sample));

		var parsed = Mp4AudioPropertiesParser.Parse (bytes);
		var read = Mp4File.Read (bytes).File!.Properties;

		Assert.AreEqual (read.Bitrate, parsed.Bitrate);
		Assert.AreEqual (read.Duration.TotalSeconds, parsed.Duration.TotalSeconds, 0.01);
	}
}
