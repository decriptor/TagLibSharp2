// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Text;
using TagLibSharp2.Ape;
using TagLibSharp2.Core;
using TagLibSharp2.Matroska;
using TagLibSharp2.Mp4;
using TagLibSharp2.Tests.Kit.Contracts;

namespace TagLibSharp2.Tests.Kit.Issues;

/// <summary>
/// One row per filed bug a built input reaches that no contract row shows, each asserting what the issue says is right
/// and marked with its issue, so a fix fails its row until the entry is removed.
/// </summary>
[TestClass]
[TestCategory ("Kit")]
public sealed class FiledIssueTests
{
	// #291: Matroska's Tags list DATE_RELEASED and DATE (RFC 9559 5.1.8.1.2, the Matroska tag names); ffmpeg writes DATE.
	[ContractTestMethod]
	[DataRow ("DATE")]
	[KnownFailure (291, "DATE", Expect = "Year reads", Why = "Matroska Year reads DATE_RELEASED only, not the DATE ffmpeg writes")]
	public void Matroska_Year_ReadsADateTag (string name)
	{
		var bytes = Matroska (TestBuilders.Matroska.TagElement (50, TestBuilders.Matroska.SimpleTag (name, "1999")));

		var year = Read (bytes).Year;

		Assert.AreEqual ("1999", year, $"Year reads {year ?? "null"} from a {name} of 1999");
	}

	// #292: a SimpleTag with a TagLanguage other than the default (RFC 9559 5.1.8.1.2.2) is a translation of the value,
	// not another value.
	[ContractTestMethod]
	[DataRow ("fre")]
	[KnownFailure (292, "fre", Expect = "Performers reads", Why = "Matroska list getters return the values of every language")]
	public void Matroska_Performers_ReadTheDefaultLanguageOnly (string language)
	{
		var translated = TestBuilders.Matroska.Master (0x67C8,
			TestBuilders.Matroska.Element (0x45A3, "ARTIST"u8),
			TestBuilders.Matroska.Element (0x447A, Encoding.ASCII.GetBytes (language)),
			TestBuilders.Matroska.Element (0x4487, "Vieux"u8));
		var bytes = Matroska (TestBuilders.Matroska.TagElement (50, TestBuilders.Matroska.SimpleTag ("ARTIST", "Old"), translated));

		var performers = Read (bytes).Performers;

		Assert.AreEqual ("Old", string.Join ("|", performers), $"Performers reads [{string.Join (", ", performers)}]");
	}

	// #296: an MP4 audio track's bitrate is the rate its samples are stored at: the sample sizes (stsz) × 8 over the
	// duration (mdhd), as #285 set for every format; the esds bitrate is a codec's declared value.
	[ContractTestMethod]
	[DataRow ("aac")]
	[KnownFailure (296, "aac", Expect = "Bitrate is", Why = "MP4 bitrate is the esds nominal value or 0, not the measured rate")]
	public void Mp4_Bitrate_IsTheMeasuredRate (string codec)
	{
		// Ten 1,000-byte samples over one second: 80 kbps measured; the esds declares 128 kbps.
		var bytes = Mp4 (sampleCount: 10, sampleSize: 1000, timescale: 1000, duration: 1000, declaredBitrate: 128_000);

		var properties = (Mp4File.Read (bytes).File as IMediaFile)!.AudioProperties!;

		Assert.AreEqual (80, properties.Bitrate, $"{codec}: Bitrate is {properties.Bitrate} kbps; the samples hold 80 kbps");
	}

	// #297: a Monkey's Audio descriptor size past the data is a failed read (library rule 3), never an exception.
	[ContractTestMethod]
	[DataRow ("data")]
	[DataRow ("stream")]
	[DataRow ("noseek")]
	[KnownFailure (297, "data|stream|noseek", Expect = "the read threw", Why = "a descriptor size with its high bit set casts to a negative int and makes the slice throw")]
	public void MonkeysAudio_ADescriptorSizeWithItsHighBitSet_FailsTheRead (string read)
	{
		var bytes = TestBuilders.MonkeysAudio.CreateNewFormat ();
		// The descriptor's size (Monkey's Audio APE_DESCRIPTOR, after "MAC ", the version and two padding bytes) with its
		// high bit set: a size past any data.
		System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian (bytes.AsSpan (8), 0x8000_0034);

		MediaFileResult? result = null;
		var thrown = Record (() => result = read switch {
			"data" => MediaFile.ReadFromData (bytes, "/in.ape"),
			"stream" => MediaFile.Read (new MemoryStream (bytes, writable: false), "/in.ape"),
			_ => MediaFile.Read (new NonSeekableStream (bytes), "/in.ape"),
		});

		Assert.IsNull (thrown, $"the read threw {thrown?.GetType ().Name}: {thrown?.Message}");
		Assert.IsFalse (result!.IsSuccess, "a descriptor size past the data read as a file");
	}

	static Exception? Record (Action action)
	{
		try {
			action ();
			return null;
		} catch (Exception ex) when (ex is not UnitTestAssertException) {
			return ex;
		}
	}

	static byte[] Matroska (params byte[][] tags) =>
		TestBuilders.Matroska.DocumentWithSegment (TestBuilders.Matroska.Info (), TestBuilders.Matroska.TagsElement (tags));

	static MatroskaTag Read (byte[] bytes)
	{
		var read = MatroskaFile.Read (bytes);
		Assert.IsTrue (read.IsSuccess, read.Error);
		return read.File!.Tag;
	}

	// ftyp, a moov of an mvhd and one AAC trak whose sample table holds sampleCount samples of sampleSize bytes in one
	// chunk, and the mdat holding them (ISO/IEC 14496-12 8.6-8.7).
	static byte[] Mp4 (int sampleCount, uint sampleSize, uint timescale, uint duration, uint declaredBitrate)
	{
		byte[] Moov (uint chunkOffset)
		{
			var stbl = TestBuilders.Mp4.CreateContainerBox ("stbl",
				TestBuilders.Mp4.CreateEntryListBox ("stsd", TestBuilders.Mp4.CreateAudioSampleEntry ("mp4a", 44100, 2,
					TestBuilders.Mp4.CreateAacEsds (declaredBitrate, declaredBitrate))),
				TestBuilders.Mp4.CreateTimeToSampleBox (((uint)sampleCount, duration / (uint)sampleCount)),
				TestBuilders.Mp4.CreateSampleToChunkRunsBox ((1, (uint)sampleCount, 1)),
				TestBuilders.Mp4.CreateSampleSizeBox (0, [.. Enumerable.Repeat (sampleSize, sampleCount)]),
				TestBuilders.Mp4.CreateChunkOffsetBox (chunkOffset));
			var minf = TestBuilders.Mp4.CreateContainerBox ("minf", TestBuilders.Mp4.CreateSmhd (), TestBuilders.Mp4.CreateDinf (), stbl);
			var mdia = TestBuilders.Mp4.CreateContainerBox ("mdia", TestBuilders.Mp4.CreateMdhd (timescale, duration), TestBuilders.Mp4.CreateHdlr ("soun"), minf);
			return TestBuilders.Mp4.CreateContainerBox ("moov", TestBuilders.Mp4.CreateMvhd (duration, timescale), TestBuilders.Mp4.CreateContainerBox ("trak", mdia));
		}

		var ftyp = TestBuilders.Mp4.CreateFtyp ("M4A ");
		var offset = (uint)(ftyp.Length + Moov (0).Length + 8);
		var mdat = TestBuilders.Mp4.CreateBox ("mdat", new byte[sampleCount * sampleSize]);
		return [.. ftyp, .. Moov (offset), .. mdat];
	}
}
