// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Mp4;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.Tests.Kit;
using static TagLibSharp2.Tests.Mp4.Mp4TrackTestBuilder;

namespace TagLibSharp2.Tests.Mp4;

/// <summary>
/// Which track the video properties come from, and what they say.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
[TestCategory ("Mp4")]
public class Mp4VideoTrackTests
{
	const int Half = 46340; // 0.70709228515625 in 16.16, as ffmpeg writes cos 45°

	/// <summary>
	/// tkhd matrices and the clockwise rotation exiftool, mediainfo and AVFoundation's preferredTransform report
	/// for them (measured on ffmpeg files made with -display_rotation 90, -90, 180, 45 and -45). A mirror is not a
	/// rotation, so it reports 0 (the three tools say 180); so do a skew and an all-zero matrix.
	/// </summary>
	static readonly (string Name, Matrix Matrix, int Rotation)[] Rotations = [
		("identity", Matrix.Identity, 0),
		("90", new Matrix (0, 0x10000, -0x10000, 0), 90),
		("180", new Matrix (-0x10000, 0, 0, -0x10000), 180),
		("270", new Matrix (0, -0x10000, 0x10000, 0), 270),
		("45", new Matrix (Half, Half, -Half, Half), 45),
		("315", new Matrix (Half, -Half, Half, Half), 315),
		("mirror", new Matrix (-0x10000, 0, 0, 0x10000), 0),
		("skew", new Matrix (0x10000, 0x10000, 0, 0x10000), 0),
		("zero", new Matrix (0, 0, 0, 0), 0),
	];

	static readonly byte[] TkhdVersions = [0, 1];

	// "meta" stands for any handler other than "vide": the sample entry still decides.
	static readonly string[] VisualHandlers = ["vide", "meta"];

	public static IEnumerable<object[]> RotationCases () =>
		from rotation in Rotations
		from version in TkhdVersions
		from handler in VisualHandlers
		select new object[] { rotation.Name, version, handler };

	[TestMethod]
	[DynamicData (nameof (RotationCases))]
	public void VisualTrack_ReportsCodedSize_AndMatrixRotation (string rotation, byte tkhdVersion, string handler)
	{
		// ISO/IEC 14496-12 §12.1.3: width and height in the VisualSampleEntry are the coded size; §8.3.2.3: the tkhd
		// matrix is applied at presentation. ffprobe, mediainfo, exiftool and AVFoundation all report 320x240 for
		// every one of these files. A visual sample entry is video even when the handler is not "vide".
		var row = Rotations.Single (r => r.Name == rotation);
		var data = Movie (VideoTrak (1, "avc1", 320, 240, handler: handler, matrix: row.Matrix, tkhdVersion: tkhdVersion));

		var file = Mp4File.Read (data).File!;
		var video = file.VideoProperties!.Value;

		Assert.AreEqual (new VideoProperties (TimeSpan.FromSeconds (2), 320, 240, 0, 0, "H.264") { Rotation = row.Rotation }, video);
		Assert.AreEqual (video, ((IMediaFile)file).VideoProperties);
		Assert.AreEqual (MediaTypes.Video, ((IMediaFile)file).MediaTypes);
		Assert.AreEqual (0, file.Properties.SampleRate);
	}

	/// <summary>
	/// Track layouts, with the media types, video and audio sample rate every reader reports for them. A track another
	/// track names in a tref/chap (ISO/IEC 14496-12 §8.3.3; QTFF "Track reference types", chap) is chapter media, as
	/// Apple's chapter-image track in bgo_701689.m4a is: ffprobe marks it attached_pic and timed_thumbnails, and
	/// mediainfo lists it among the audio track's menus. It is neither the video nor the audio.
	/// </summary>
	static readonly (string Name, byte[][] Traks, MediaTypes Types, string? Video, int SampleRate)[] Layouts = [
		("audio only", [AudioTrak (1)], MediaTypes.Audio, null, 44100),
		("video only", [VideoTrak (1, "avc1", 320, 240)], MediaTypes.Video, "320x240 H.264", 0),
		("video then audio", [VideoTrak (1, "avc1", 320, 240), AudioTrak (2)], MediaTypes.Audio | MediaTypes.Video, "320x240 H.264", 44100),
		("audio then video", [AudioTrak (1), VideoTrak (2, "avc1", 320, 240)], MediaTypes.Audio | MediaTypes.Video, "320x240 H.264", 44100),
		("audio with chapter images", [AudioTrak (1, tref: ChapterReference (2)), VideoTrak (2, "jpeg", 2048, 1536)], MediaTypes.Audio, null, 44100),
		("chapter images before the video", [
			VideoTrak (3, "jpeg", 2048, 1536),
			VideoTrak (1, "avc1", 320, 240, tref: ChapterReference (3)),
			AudioTrak (2, tref: ChapterReference (3))], MediaTypes.Audio | MediaTypes.Video, "320x240 H.264", 44100),
		("chapter images with a visual sample and no vide handler", [AudioTrak (1, tref: ChapterReference (2)), VideoTrak (2, "avc1", 640, 480, handler: "meta")], MediaTypes.Audio, null, 44100),
	];

	public static IEnumerable<object[]> LayoutCases () => Layouts.Select (layout => new object[] { layout.Name });

	[TestMethod]
	[DynamicData (nameof (LayoutCases))]
	public void TrackLayout_PicksThePresentationTracks (string layout)
	{
		var row = Layouts.Single (l => l.Name == layout);

		IMediaFile file = Mp4File.Read (Movie (row.Traks)).File!;

		Assert.AreEqual (row.Types, file.MediaTypes);
		Assert.AreEqual (row.Video, file.VideoProperties is { } video ? $"{video.Width}x{video.Height} {video.Codec}" : null);
		Assert.AreEqual (row.SampleRate, file.AudioProperties!.SampleRate);
	}

	/// <summary>
	/// An mp4v sample entry names its codec in the esds DecoderConfigDescriptor's objectTypeIndication (ISO/IEC 14496-14
	/// §5.6; MP4RA object types). ffmpeg writes MPEG-1, MPEG-2, JPEG and PNG video this way; ffprobe reads them as
	/// mpeg1video, mpeg2video, mjpeg and png, and mediainfo as MPEG Video, MPEG Video, JPEG and PNG. The names follow
	/// the ones this library gives MPEG-PS video.
	/// </summary>
	[TestMethod]
	[DataRow (0x20, (byte)0, "MPEG-4")]
	[DataRow (0x21, (byte)0, "H.264")]
	[DataRow (0x23, (byte)0, "HEVC")]
	[DataRow (0x5F, (byte)0, "MPEG-4")]
	[DataRow (0x60, (byte)0, "MPEG-2 Video")]
	[DataRow (0x61, (byte)0, "MPEG-2 Video")]
	[DataRow (0x65, (byte)0, "MPEG-2 Video")]
	[DataRow (0x66, (byte)0, "MPEG-4")]
	[DataRow (0x6A, (byte)0, "MPEG-1 Video")]
	[DataRow (0x6C, (byte)0, "JPEG")]
	[DataRow (0x6D, (byte)0, "PNG")]
	[DataRow (0x6E, (byte)0, "JPEG 2000")]
	[DataRow (0x6C, (byte)0x80, "JPEG")]
	[DataRow (0x6C, (byte)0x40, "JPEG")]
	[DataRow (0x6C, (byte)0x20, "JPEG")]
	[DataRow (0x6C, (byte)0xE0, "JPEG")]
	public void Mp4vSample_NamesTheCodecFromItsEsds (int objectTypeIndication, byte esFlags, string codec)
	{
		var data = Movie (VideoTrak (1, "mp4v", 320, 240, sampleChildren: Esds ((byte)objectTypeIndication, esFlags)));

		var video = Mp4File.Read (data).File!.VideoProperties!.Value;

		Assert.AreEqual (new VideoProperties (TimeSpan.FromSeconds (2), 320, 240, 0, 0, codec), video);
	}

	[TestMethod]
	[DataRow ("mp4v", "MPEG-4")]
	[DataRow ("jpeg", "JPEG")]
	[DataRow ("avc1", "H.264")]
	[DataRow ("hvc1", "HEVC")]
	[DataRow ("vp09", "VP9")]
	[DataRow ("av01", "AV1")]
	[DataRow ("ap4h", "ProRes")]
	public void SampleWithoutEsds_NamesTheCodecFromItsType (string sampleType, string codec)
	{
		// QTFF "Video sample description": jpeg is Photo-JPEG, which AVFoundation and mediainfo report as JPEG.
		var data = Movie (VideoTrak (1, sampleType, 320, 240));

		Assert.AreEqual (codec, Mp4File.Read (data).File!.VideoProperties!.Value.Codec);
	}

	/// <summary>
	/// A movie that uses every rule at once: chapter images listed first and named by both presentation tracks, an
	/// MPEG-1 video in an mp4v entry with a tkhd version 1 matrix (rotated 270 clockwise), then the sound track.
	/// </summary>
	static byte[] Everything () => Movie (
		VideoTrak (3, "jpeg", 2048, 1536),
		VideoTrak (1, "mp4v", 320, 240, matrix: new Matrix (0, -0x10000, 0x10000, 0), tkhdVersion: 1, sampleChildren: Esds (0x6A), tref: ChapterReference (3)),
		AudioTrak (2, 48000, 2, tref: ChapterReference (3)));

	static readonly VideoProperties EverythingVideo = new (TimeSpan.FromSeconds (2), 320, 240, 0, 0, "MPEG-1 Video") { Rotation = 270 };

	static readonly string[] EntryPointNames = ["span", "data", "stream", "stream without pictures", "path", "path async", "stream async"];

	public static IEnumerable<object[]> EntryPoints () => EntryPointNames.Select (name => new object[] { name });

	[TestMethod]
	[DynamicData (nameof (EntryPoints))]
	public async Task EveryEntryPoint_ReportsTheSameTracks (string entry)
	{
		var data = Everything ();
		var fs = new MockFileSystem ();
		fs.AddFile ("/a.mp4", data);

		IMediaFile? file = entry switch {
			"span" => Mp4File.Read (data).File,
			"data" => (IMediaFile?)MediaFile.ReadFromData (data).File,
			"stream" => (IMediaFile?)MediaFile.Read (new MemoryStream (data)).File,
			"stream without pictures" => (IMediaFile?)MediaFile.Read (new MemoryStream (data), new MediaReadOptions { SkipPictures = true }).File,
			"path" => (IMediaFile?)MediaFile.Read ("/a.mp4", fs).File,
			"path async" => (IMediaFile?)(await MediaFile.ReadAsync ("/a.mp4", fs)).File,
			_ => (IMediaFile?)(await MediaFile.ReadAsync (new MemoryStream (data))).File,
		};

		Assert.IsNotNull (file);
		Assert.AreEqual (EverythingVideo, file.VideoProperties);
		Assert.AreEqual (MediaTypes.Audio | MediaTypes.Video, file.MediaTypes);
		Assert.AreEqual (48000, file.AudioProperties!.SampleRate);
		Assert.AreEqual (2, file.AudioProperties.Channels);
	}

	[TestMethod]
	public void HostileTracks_NeverThrow_OnSpanOrStream ()
	{
		var data = Everything ();
		static void Touch (object? read)
		{
			if (read is IMediaFile file)
				_ = (file.VideoProperties, file.MediaTypes, file.AudioProperties);
		}

		static void Read (byte[] input)
		{
			Touch (Mp4File.Read (input).File);
			Touch (MediaFile.Read (new MemoryStream (input)).File);
		}

		Assert.IsTrue (Hostile.EveryTruncation (data, Read) > data.Length);
		Assert.IsTrue (Hostile.ByteFlips (data, Read) > data.Length);
	}

	[TestMethod]
	public void ChapterReferences_CostLinearWork ()
	{
		// n chapter-image tracks, each named by the sound track's chap: the presentation-track choice walks each
		// reference once.
		static byte[] Build (int n) => Movie ([
			AudioTrak (1, tref: ChapterReference ([.. Enumerable.Range (2, n).Select (id => (uint)id)])),
			.. Enumerable.Range (2, n).Select (id => VideoTrak ((uint)id, "jpeg", 64, 64)),
		]);

		Bounds.AssertLinearAllocation (Build, data => Assert.IsNull (Mp4File.Read (data).File!.VideoProperties), 256);
	}

	/// <summary>
	/// The avgBitrate of an mp4a's esds is the bitrate (ISO/IEC 14496-1 §7.2.6.6). An esds box too short to hold even
	/// its FullBox header, or one whose descriptor is cut, gives no bitrate and does not stop the read.
	/// </summary>
	[TestMethod]
	[DataRow ("whole", 65)]
	[DataRow ("empty box", 0)]
	[DataRow ("header only", 0)]
	[DataRow ("cut descriptor", 0)]
	public void AudioEsds_GivesTheBitrate_OrNoneWhenItIsShort (string shape, int bitrate)
	{
		var esds = shape switch {
			"whole" => Esds (0x40),
			"empty box" => Mp4TestBuilder.CreateBox ("esds", []),
			"header only" => Mp4TestBuilder.CreateBox ("esds", [0, 0, 0]),
			_ => Mp4TestBuilder.CreateFullBox ("esds", 0, 0, [0x03, 0x19, 0x00, 0x01, 0x00, 0x04, 0x0D, 0x40]),
		};

		var audio = Mp4File.Read (Movie (AudioTrak (1, esds: esds))).File!.Properties;

		Assert.AreEqual (bitrate, audio.Bitrate);
		Assert.AreEqual (44100, audio.SampleRate);
		Assert.AreEqual (2, audio.Channels);
	}

	/// <summary>
	/// The matrix's a, b, c and d end 20 bytes after its start: payload offset 60 in a version 0 tkhd, 72 in version 1.
	/// A tkhd cut before that has no rotation; the size still comes from the sample entry.
	/// </summary>
	[TestMethod]
	[DataRow ((byte)0, 0, 0)]
	[DataRow ((byte)0, 3, 0)]
	[DataRow ((byte)0, 59, 0)]
	[DataRow ((byte)0, 60, 90)]
	[DataRow ((byte)1, 71, 0)]
	[DataRow ((byte)1, 72, 90)]
	public void ShortTkhd_HasNoRotation (byte version, int length, int rotation)
	{
		var data = Movie (VideoTrak (1, "avc1", 320, 240, matrix: new Matrix (0, 0x10000, -0x10000, 0), tkhdVersion: version, tkhdLength: length));

		var video = Mp4File.Read (data).File!.VideoProperties!.Value;

		Assert.AreEqual (new VideoProperties (TimeSpan.FromSeconds (2), 320, 240, 0, 0, "H.264") { Rotation = rotation }, video);
	}
}
