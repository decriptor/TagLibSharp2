// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Aiff;
using TagLibSharp2.Asf;
using TagLibSharp2.Core;
using TagLibSharp2.Dff;
using TagLibSharp2.Dsf;
using TagLibSharp2.Mpeg;
using TagLibSharp2.Musepack;
using TagLibSharp2.Ogg;
using TagLibSharp2.Riff;
using TagLibSharp2.Tests.Asf;
using TagLibSharp2.Xiph;

namespace TagLibSharp2.Tests.Core;

[TestClass]
[TestCategory ("Unit")]
public class MediaFileTests
{
	[TestMethod]
	public void DetectFormat_FlacMagic_ReturnsFlac ()
	{
		var data = new byte[8];
		TestConstants.Magic.Flac.CopyTo (data, 0);
		data[4] = 0x00; data[5] = 0x00; data[6] = 0x00; data[7] = TestConstants.Flac.StreamInfoSize;

		var format = MediaFile.DetectFormat (data);

		Assert.AreEqual (MediaFormat.Flac, format);
	}

	[TestMethod]
	public void DetectFormat_OggMagic_ReturnsOggVorbis ()
	{
		var data = new byte[8];
		TestConstants.Magic.Ogg.CopyTo (data, 0);
		data[4] = 0x00;
		data[5] = TestConstants.Ogg.FlagBos;

		var format = MediaFile.DetectFormat (data);

		Assert.AreEqual (MediaFormat.OggVorbis, format);
	}

	[TestMethod]
	public void DetectFormat_Id3v2Magic_ReturnsMp3 ()
	{
		var data = new byte[8];
		TestConstants.Magic.Id3.CopyTo (data, 0);
		data[3] = TestConstants.Id3v2.Version4;

		var format = MediaFile.DetectFormat (data);

		Assert.AreEqual (MediaFormat.Mp3, format);
	}

	[TestMethod]
	public void DetectFormat_Mp3FrameSync_ReturnsMp3 ()
	{
		// MPEG-1 Layer III, 128 kbps, 44100 Hz. The header is 0xFF 0xFB 0x90 0x00.
		var header = new byte[] { 0xFF, 0xFB, 0x90, 0x00 };
		Assert.IsTrue (MpegFrame.TryParse (new BinaryData (header), 0, out var frame));
		var data = new byte[frame!.FrameSize];
		header.CopyTo (data, 0);

		var format = MediaFile.DetectFormat (data);

		Assert.AreEqual (MediaFormat.Mp3, format);
	}

	[TestMethod]
	public void DetectFormat_Mpeg2Layer3Frame_ReturnsMp3 ()
	{
		// MPEG-2 Layer III. Frame length uses 72, not the MPEG-1 coefficient.
		var header = new byte[] { 0xFF, 0xF2, 0x90, 0x00 };
		Assert.IsTrue (MpegFrame.TryParse (new BinaryData (header), 0, out var frame));
		Assert.AreEqual (MpegVersion.Version2, frame!.Version);
		var data = new byte[frame.FrameSize];
		header.CopyTo (data, 0);

		var format = MediaFile.DetectFormat (data);

		Assert.AreEqual (MediaFormat.Mp3, format);
	}

	[TestMethod]
	public void DetectFormat_Utf16LeBom_ReturnsUnknown ()
	{
		// desktop.ini and other UTF-16 LE text start with FF FE.
		// FE has the top 3 bits set, so a sync check of only those bits says MP3.
		var data = new byte[] { 0xFF, 0xFE, 0x5B, 0x00, 0x2E, 0x00, 0x53, 0x00 };

		var format = MediaFile.DetectFormat (data, "desktop.ini");

		Assert.AreEqual (MediaFormat.Unknown, format);
	}

	[TestMethod]
	public void DetectFormat_Utf16LeTextWithHeaderShapedPrefix_ReturnsUnknown ()
	{
		// FF FE 5B 00 can parse as a Layer I header. The bytes that follow are
		// UTF-16 text, not the next MPEG frame.
		var data = new byte[400];
		data[0] = 0xFF;
		data[1] = 0xFE;
		data[2] = 0x5B;
		data[3] = 0x00;
		for (var i = 4; i < data.Length; i += 2) {
			data[i] = 0x20;
			data[i + 1] = 0x00;
		}

		var format = MediaFile.DetectFormat (data);

		Assert.AreEqual (MediaFormat.Unknown, format);
	}

	[TestMethod]
	public void DetectFormat_RiffWaveMagic_ReturnsWav ()
	{
		var data = new byte[12];
		TestConstants.Magic.Riff.CopyTo (data, 0);
		// bytes 4-7: size placeholder (zeros)
		TestConstants.Magic.Wave.CopyTo (data, 8);

		var format = MediaFile.DetectFormat (data);

		Assert.AreEqual (MediaFormat.Wav, format);
	}

	[TestMethod]
	public void DetectFormat_FormAiffMagic_ReturnsAiff ()
	{
		var data = new byte[12];
		TestConstants.Magic.Form.CopyTo (data, 0);
		// bytes 4-7: size placeholder (zeros)
		TestConstants.Magic.Aiff.CopyTo (data, 8);

		var format = MediaFile.DetectFormat (data);

		Assert.AreEqual (MediaFormat.Aiff, format);
	}

	[TestMethod]
	public void DetectFormat_FormAifcMagic_ReturnsAiff ()
	{
		var data = new byte[12];
		TestConstants.Magic.Form.CopyTo (data, 0);
		// bytes 4-7: size placeholder (zeros). The form header alone, which is all detection reads: not an AIFF-C file
		// by design, with no FVER or COMM chunk.
		TestConstants.Magic.Aifc.CopyTo (data, 8);

		var format = MediaFile.DetectFormat (data);

		Assert.AreEqual (MediaFormat.Aiff, format);
	}

	[TestMethod]
	public void DetectFormat_DsfMagic_ReturnsDsf ()
	{
		// DSF: starts with "DSD "
		var data = new byte[28]; // DSF DSD chunk minimum
		TestConstants.Magic.Dsf.CopyTo (data, 0);

		var format = MediaFile.DetectFormat (data);

		Assert.AreEqual (MediaFormat.Dsf, format);
	}

	[TestMethod]
	public void DetectFormat_DffMagic_ReturnsDff ()
	{
		// DFF: starts with "FRM8" + 8 bytes size + "DSD "
		var data = new byte[16];
		TestConstants.Magic.Frm8.CopyTo (data, 0);
		// bytes 4-11: 64-bit size (zeros ok)
		TestConstants.Magic.DsdType.CopyTo (data, 12);

		var format = MediaFile.DetectFormat (data);

		Assert.AreEqual (MediaFormat.Dff, format);
	}

	[TestMethod]
	public void DetectFormat_AsfMagic_ReturnsAsf ()
	{
		// ASF: starts with 16-byte Header Object GUID
		var data = new byte[30]; // Minimum ASF header size
		TestConstants.Magic.Asf.CopyTo (data, 0);

		var format = MediaFile.DetectFormat (data);

		Assert.AreEqual (MediaFormat.Asf, format);
	}

	[TestMethod]
	public void DetectFormat_UnknownMagic_UsesExtension ()
	{
		var data = new byte[] { 0x00, 0x00, 0x00, 0x00 };

		Assert.AreEqual (MediaFormat.Flac, MediaFile.DetectFormat (data, "song.flac"));
		Assert.AreEqual (MediaFormat.Mp3, MediaFile.DetectFormat (data, "song.mp3"));
		Assert.AreEqual (MediaFormat.OggVorbis, MediaFile.DetectFormat (data, "song.ogg"));
		Assert.AreEqual (MediaFormat.Wav, MediaFile.DetectFormat (data, "song.wav"));
		Assert.AreEqual (MediaFormat.Aiff, MediaFile.DetectFormat (data, "song.aiff"));
		Assert.AreEqual (MediaFormat.Aiff, MediaFile.DetectFormat (data, "song.aif"));
		Assert.AreEqual (MediaFormat.Dsf, MediaFile.DetectFormat (data, "song.dsf"));
		Assert.AreEqual (MediaFormat.Dff, MediaFile.DetectFormat (data, "song.dff"));
		Assert.AreEqual (MediaFormat.Asf, MediaFile.DetectFormat (data, "song.wma"));
		Assert.AreEqual (MediaFormat.Asf, MediaFile.DetectFormat (data, "video.asf"));
	}

	[TestMethod]
	public void DetectFormat_UnknownWithNoHint_ReturnsUnknown ()
	{
		var data = new byte[] { 0x00, 0x00, 0x00, 0x00 };

		var format = MediaFile.DetectFormat (data);

		Assert.AreEqual (MediaFormat.Unknown, format);
	}

	[TestMethod]
	public void OpenFromData_ValidFlac_ReturnsFlacFile ()
	{
		// Build a minimal valid FLAC file
		var data = CreateMinimalFlac ();

		var result = MediaFile.ReadFromData (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (MediaFormat.Flac, result.Format);
		Assert.IsNotNull (result.File);
		Assert.IsInstanceOfType<FlacFile> (result.File);
	}

	[TestMethod]
	public void OpenFromData_ValidMp3WithId3v2_ReturnsMp3File ()
	{
		// Build a minimal valid MP3 with ID3v2 tag
		var data = TestBuilders.Id3v2.CreateHeader (TestConstants.Id3v2.Version4, 0);

		var result = MediaFile.ReadFromData (data);

		Assert.IsTrue (result.IsSuccess);
		Assert.AreEqual (MediaFormat.Mp3, result.Format);
		Assert.IsNotNull (result.File);
		Assert.IsInstanceOfType<Mp3File> (result.File);
	}

	[TestMethod]
	public void OpenFromData_UnknownFormat_ReturnsFailure ()
	{
		var data = new byte[] { 0x00, 0x00, 0x00, 0x00 };

		var result = MediaFile.ReadFromData (data);

		Assert.IsFalse (result.IsSuccess);
		Assert.AreEqual (MediaFormat.Unknown, result.Format);
		Assert.IsNull (result.File);
		Assert.IsNotNull (result.Error);
	}

	[TestMethod]
	public void GetFileAs_CorrectType_ReturnsFile ()
	{
		var data = CreateMinimalFlac ();
		var result = MediaFile.ReadFromData (data);

		var flacFile = result.GetFileAs<FlacFile> ();

		Assert.IsNotNull (flacFile);
	}

	[TestMethod]
	public void GetFileAs_WrongType_ReturnsNull ()
	{
		var data = CreateMinimalFlac ();
		var result = MediaFile.ReadFromData (data);

		var mp3File = result.GetFileAs<Mp3File> ();

		Assert.IsNull (mp3File);
	}

	[TestMethod]
	public void MediaFileResult_FailedResult_HasCorrectProperties ()
	{
		var data = new byte[] { 0x00, 0x00, 0x00, 0x00 };

		var result = MediaFile.ReadFromData (data);

		Assert.IsFalse (result.IsSuccess);
		Assert.IsNull (result.File);
		Assert.IsNull (result.Tag);
		Assert.AreEqual (MediaFormat.Unknown, result.Format);
		StringAssert.Contains (result.Error!, "Unknown");
	}

	// STREAMINFO with block sizes 16 and 65535 and everything else zero.
	static byte[] CreateMinimalFlac () => TestBuilders.Flac.CreateWithStreamInfo (0, 1, 1, 0, minBlockSize: 16, maxBlockSize: 0xFFFF);

	[TestMethod]
	public void OpenFromData_ValidDsf_ReturnsDsfFile ()
	{
		var data = CreateMinimalDsf ();

		var result = MediaFile.ReadFromData (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (MediaFormat.Dsf, result.Format);
		Assert.IsNotNull (result.File);
		Assert.IsInstanceOfType<DsfFile> (result.File);
	}

	[TestMethod]
	public void OpenFromData_ValidDff_ReturnsDffFile ()
	{
		var data = CreateMinimalDff ();

		var result = MediaFile.ReadFromData (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (MediaFormat.Dff, result.Format);
		Assert.IsNotNull (result.File);
		Assert.IsInstanceOfType<DffFile> (result.File);
	}

	[TestMethod]
	public void GetFileAs_DsfFile_ReturnsCorrectType ()
	{
		var data = CreateMinimalDsf ();
		var result = MediaFile.ReadFromData (data);

		var dsfFile = result.GetFileAs<DsfFile> ();

		Assert.IsNotNull (dsfFile);
	}

	[TestMethod]
	public void GetFileAs_DffFile_ReturnsCorrectType ()
	{
		var data = CreateMinimalDff ();
		var result = MediaFile.ReadFromData (data);

		var dffFile = result.GetFileAs<DffFile> ();

		Assert.IsNotNull (dffFile);
	}

	[TestMethod]
	public void OpenFromData_ValidAsf_ReturnsAsfFile ()
	{
		var data = AsfTestBuilder.CreateMinimalWma (title: "MediaFile Test");

		var result = MediaFile.ReadFromData (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (MediaFormat.Asf, result.Format);
		Assert.IsNotNull (result.File);
		Assert.IsInstanceOfType<AsfFile> (result.File);
		Assert.AreEqual ("MediaFile Test", result.Tag?.Title);
	}

	[TestMethod]
	public void GetFileAs_AsfFile_ReturnsCorrectType ()
	{
		var data = AsfTestBuilder.CreateMinimalWma ();
		var result = MediaFile.ReadFromData (data);

		var asfFile = result.GetFileAs<AsfFile> ();

		Assert.IsNotNull (asfFile);
	}

	[TestMethod]
	public void DetectFormat_MusepackSV7Magic_ReturnsMusepack ()
	{
		// Musepack SV7: starts with "MP+"
		var data = new byte[20];
		TestConstants.Magic.MusepackSV7.CopyTo (data, 0);
		data[3] = 0x70; // Version 7 in upper nibble

		var format = MediaFile.DetectFormat (data);

		Assert.AreEqual (MediaFormat.Musepack, format);
	}

	[TestMethod]
	public void DetectFormat_MusepackSV8Magic_ReturnsMusepack ()
	{
		// Musepack SV8: starts with "MPCK"
		var data = new byte[20];
		TestConstants.Magic.MusepackSV8.CopyTo (data, 0);

		var format = MediaFile.DetectFormat (data);

		Assert.AreEqual (MediaFormat.Musepack, format);
	}

	[TestMethod]
	public void DetectFormat_UnknownMagic_MusepackExtensions ()
	{
		var data = new byte[] { 0x00, 0x00, 0x00, 0x00 };

		Assert.AreEqual (MediaFormat.Musepack, MediaFile.DetectFormat (data, "song.mpc"));
		Assert.AreEqual (MediaFormat.Musepack, MediaFile.DetectFormat (data, "song.mp+"));
		Assert.AreEqual (MediaFormat.Musepack, MediaFile.DetectFormat (data, "song.mpp"));
	}

	[TestMethod]
	public void OpenFromData_ValidMusepack_ReturnsMusepackFile ()
	{
		var data = TestBuilders.Musepack.CreateSv7 ();

		var result = MediaFile.ReadFromData (data);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (MediaFormat.Musepack, result.Format);
		Assert.IsNotNull (result.File);
		Assert.IsInstanceOfType<MusepackFile> (result.File);
	}

	[TestMethod]
	public void GetFileAs_MusepackFile_ReturnsCorrectType ()
	{
		var data = TestBuilders.Musepack.CreateSv7 ();
		var result = MediaFile.ReadFromData (data);

		var mpcFile = result.GetFileAs<MusepackFile> ();

		Assert.IsNotNull (mpcFile);
	}

	// DSD chunk (28) + fmt chunk (52) + data chunk (12 header + 88 audio): 180 bytes.
	static byte[] CreateMinimalDsf () => TestBuilders.Dsf.File (
		TestBuilders.Dsf.FmtChunk (1, 0, 2, 2, 2822400, 1, 2822400, 4096),
		TestBuilders.Dsf.DataChunk (new byte[88]));

	// FRM8 + FVER + PROP (FS, CHNL, CMPR) + a 100-byte DSD chunk.
	static byte[] CreateMinimalDff () => TestBuilders.Dff.Frm8 (
		TestBuilders.Dff.VersionChunk (),
		TestBuilders.Dff.Prop (
			TestBuilders.Dff.SampleRateChunk (2822400),
			TestBuilders.Dff.ChannelsChunk (2, "SLFT", "SRGT"),
			TestBuilders.Dff.CompressionChunk ("DSD ", "not compr")),
		TestBuilders.Dff.Chunk ("DSD ", new byte[100], padByte: null));

	[TestMethod]
	[DataRow ("clip.aac")]
	[DataRow ("clip.avi")]
	public void Detect_AviAndAac_FollowTheirMagicNotTheirName (string name)
	{
		var avi = new TagLibSharp2.Tests.Riff.AviTestBuilder ().Build ();
		var aac = TagLibSharp2.Tests.Aac.AacTestBuilder.Adts (20);
		var fs = new MockFileSystem ();
		fs.AddFile ("/v" + name, avi);
		fs.AddFile ("/a" + name, aac);

		Assert.AreEqual (MediaFormat.Avi, MediaFile.Read ("/v" + name, fs).Format);
		Assert.AreEqual (MediaFormat.Avi, MediaFile.ReadFromData (avi, name).Format);
		Assert.AreEqual (MediaFormat.Aac, MediaFile.Read ("/a" + name, fs).Format);
		Assert.AreEqual (MediaFormat.Aac, MediaFile.ReadFromData (aac, name).Format);
	}

	[TestMethod]
	[DataRow ("clip.mpg")]
	[DataRow ("clip.vob")]
	[DataRow ("clip.avi")]
	public void Detect_AviAndProgramStream_FollowTheirMagicNotTheirName (string name)
	{
		// A RIFF 'AVI ' file is AVI under an MPEG name, and a pack header is MPEG-PS under an AVI name.
		var avi = new TagLibSharp2.Tests.Riff.AviTestBuilder ().Build ();
		var ps = TagLibSharp2.Tests.Mpeg.MpegPsTestBuilder.ProgramStream ();
		var fs = new MockFileSystem ();
		fs.AddFile ("/a" + name, avi);
		fs.AddFile ("/p" + name, ps);

		Assert.AreEqual (MediaFormat.Avi, MediaFile.DetectFormat (avi, name));
		Assert.AreEqual (MediaFormat.Avi, MediaFile.Read ("/a" + name, fs).Format);
		Assert.AreEqual (MediaFormat.Avi, MediaFile.ReadFromData (avi, name).Format);
		Assert.AreEqual (MediaFormat.MpegPs, MediaFile.DetectFormat (ps, name));
		Assert.AreEqual (MediaFormat.MpegPs, MediaFile.Read ("/p" + name, fs).Format);
		Assert.AreEqual (MediaFormat.MpegPs, MediaFile.ReadFromData (ps, name).Format);
	}

	[TestMethod]
	[DataRow ("clip.avi")]
	[DataRow ("clip.wav")]
	[DataRow ("clip.mkv")]
	[DataRow ("clip.mpg")]
	[DataRow ("clip.aac")]
	public void Read_MislabeledMp3_IsFoundByItsContent (string name)
	{
		// Two bare MPEG frames: the sync is past the 32-byte peek, so only the longer peek finds it.
		var bytes = BareMp3 ();
		var fs = new MockFileSystem ();
		fs.AddFile ("/" + name, bytes);

		var fromBytes = MediaFile.ReadFromData (bytes, name);
		var fromStream = MediaFile.Read (new MemoryStream (bytes), name);
		var fromPath = MediaFile.Read ("/" + name, fs);

		Assert.AreEqual (MediaFormat.Mp3, fromBytes.Format, fromBytes.Error);
		Assert.AreEqual (MediaFormat.Mp3, fromStream.Format, fromStream.Error);
		Assert.AreEqual (MediaFormat.Mp3, fromPath.Format, fromPath.Error);
		Assert.AreEqual ("Tail", fromPath.Tag!.Title);
	}

	// Two MPEG-1 Layer III frames, then an ID3v1 tag titled "Tail".
	static byte[] BareMp3 () => [
		.. TestBuilders.Mpeg.CreateAudioFrame (),
		.. TestBuilders.Mpeg.CreateAudioFrame (),
		.. new TagLibSharp2.Id3.Id3v1Tag { Title = "Tail" }.Render ().Span];
}
