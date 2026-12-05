// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Id3;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Mpeg;
using TagLibSharp2.Riff;
using TagLibSharp2.Tests.Kit;

namespace TagLibSharp2.Tests.Core;

[TestClass]
[TestCategory ("Unit")]
public class MediaFileStreamTests
{
	[TestMethod]
	public void Read_NullStream_Throws ()
	{
		Assert.ThrowsExactly<ArgumentNullException> (() => MediaFile.Read ((Stream)null!));
	}

	[TestMethod]
	public void Read_Mp3Stream_SkipsTheAudioAndKeepsTheTags ()
	{
		var file = Mp3WithALargeGap ();
		var counted = new CountingStream (new MemoryStream (file));

		var streamed = MediaFile.Read (counted, "song.mp3");
		var loaded = MediaFile.ReadFromData (file, "song.mp3");

		Assert.IsTrue (streamed.IsSuccess, streamed.Error);
		Assert.AreEqual ("Window", streamed.Tag!.Title);
		Assert.AreEqual ("Tail", streamed.GetFileAs<Mp3File> ()!.Id3v1Tag!.Title);
		Assert.AreEqual (Duration (loaded), Duration (streamed));
		Assert.IsTrue (counted.BytesRead < file.Length - 500_000, $"read {counted.BytesRead} of {file.Length}");
	}

	[TestMethod]
	public async Task ReadAsync_Mp3Stream_SkipsTheAudioAndKeepsTheTags ()
	{
		var file = Mp3WithALargeGap ();
		var counted = new CountingStream (new MemoryStream (file));

		var streamed = await MediaFile.ReadAsync (counted, "song.mp3");

		Assert.IsTrue (streamed.IsSuccess, streamed.Error);
		Assert.AreEqual ("Window", streamed.Tag!.Title);
		Assert.IsTrue (counted.BytesRead < file.Length - 500_000, $"read {counted.BytesRead} of {file.Length}");
	}

	[TestMethod]
	public void Read_FlacStream_StopsBeforeTheAudioFrames ()
	{
		var metadata = TestBuilders.Flac.CreateMinimal ();
		var file = new byte[metadata.Length + (1024 * 1024)];
		metadata.CopyTo (file, 0);
		var counted = new CountingStream (new MemoryStream (file));

		var streamed = MediaFile.Read (counted, "song.flac");

		Assert.IsTrue (streamed.IsSuccess, streamed.Error);
		Assert.AreEqual (44100, ((IMediaFile)streamed.File!).AudioProperties!.SampleRate);
		Assert.IsTrue (counted.BytesRead < metadata.Length + 8192, $"read {counted.BytesRead} of {file.Length}");
	}

	[TestMethod]
	public void Read_WavStream_SkipsTheSampleData ()
	{
		var file = WavWithALargeDataChunk ();
		var counted = new CountingStream (new MemoryStream (file));

		var streamed = MediaFile.Read (counted, "song.wav");
		var loaded = MediaFile.ReadFromData (file, "song.wav");

		Assert.IsTrue (streamed.IsSuccess, streamed.Error);
		Assert.AreEqual ("Window", streamed.Tag!.Title);
		Assert.AreEqual (Duration (loaded), Duration (streamed));
		Assert.IsTrue (counted.BytesRead < file.Length - 500_000, $"read {counted.BytesRead} of {file.Length}");
	}

	[TestMethod]
	public void Read_MinimalWav_DoesNotRequireTheLongPeek ()
	{
		var file = WavWithALargeDataChunk ();
		var counted = new CountingStream (new MemoryStream (file));

		var result = MediaFile.Read (counted, "song.wav");

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (MediaFormat.Wav, result.Format);
		Assert.IsTrue (counted.MaxRequest <= 64, $"requested {counted.MaxRequest}");
	}

	[TestMethod]
	public void Read_RiffWavPackAtOffset44_IsWavPack ()
	{
		var file = RiffWavPackAt44 ();
		var counted = new CountingStream (new MemoryStream (file));

		var result = MediaFile.Read (counted, "luckynight.wv");

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual (MediaFormat.WavPack, result.Format);
		Assert.AreEqual (1.0, Duration (result).TotalSeconds, 0.01);
		Assert.IsTrue (counted.MaxRequest <= 64, $"requested {counted.MaxRequest}");
	}

	[TestMethod]
	public void Read_NonSeekableStream_StillReadsTheTitle ()
	{
		var file = Mp3WithALargeGap ();
		var stream = new NonSeekableStream (new MemoryStream (file));

		var result = MediaFile.Read (stream, "song.mp3");

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual ("Window", result.Tag!.Title);
	}

	[TestMethod]
	public void Read_Path_DoesNotLoadTheWholeMp3 ()
	{
		var file = Mp3WithALargeGap ();
		var files = new CountingFileSystem ();
		files.AddFile ("/song.mp3", file);

		var result = MediaFile.Read ("/song.mp3", files);

		Assert.IsTrue (result.IsSuccess, result.Error);
		Assert.AreEqual ("Window", result.Tag!.Title);
		Assert.AreEqual (0, files.ReadAllBytesCalls);
		Assert.IsTrue (files.BytesRead < file.Length - 500_000, $"read {files.BytesRead} of {file.Length}");
	}

	static TimeSpan Duration (MediaFileResult result) =>
		((IMediaFile)result.File!).AudioProperties!.Duration;

	static byte[] Mp3WithALargeGap () => [
		.. new Id3v2Tag { Title = "Window" }.Render ().Span,
		.. TestBuilders.Mpeg.CreateAudioFrame (),
		.. TestBuilders.Mpeg.CreateFrameHeader (),
		.. new byte[1024 * 1024],
		.. new Id3v1Tag { Title = "Tail" }.Render ().Span];

	static byte[] WavWithALargeDataChunk () => TestBuilders.Riff.Form ("WAVE",
		TestBuilders.Riff.Chunk ("fmt ", TestBuilders.Wav.FmtPayload (channels: 1)),
		TestBuilders.Riff.Chunk ("data", new byte[1024 * 1024]),
		TestBuilders.Riff.Chunk ("LIST", InfoList ("Window"), padByte: null));

	// fmt then wvpk at the data payload, the layout of a legacy RIFF WavPack file.
	static byte[] RiffWavPackAt44 () => TestBuilders.Riff.Form ("WAVE",
		TestBuilders.Riff.Chunk ("fmt ", TestBuilders.Wav.FmtPayload ()),
		TestBuilders.Riff.Chunk ("data", TestBuilders.WavPack.CreateMinimal (), padByte: null));

	static byte[] InfoList (string title) => TestBuilders.Riff.InfoData (null, ("INAM", title));
}
