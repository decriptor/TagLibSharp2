// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using TagLibSharp2.Ape;
using TagLibSharp2.Core;
using TagLibSharp2.Dsf;
using TagLibSharp2.Musepack;
using TagLibSharp2.Ogg;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// A duration is a count of samples over a rate, and the file supplies both. One past
/// <see cref="TimeSpan.MaxValue"/> is reported as <see cref="TimeSpan.MaxValue"/>, not thrown (#175), and every
/// entry point that reads the same bytes reports the same duration.
/// </summary>
[TestClass]
[TestCategory ("Unit")]
public sealed class DurationOverflowTests
{
	// #175: a malformed 315-byte Opus file. Its third page has the end-of-stream flag and a granule position of
	// about 2^63; the file ends with a second OpusHead page whose granule is 0.
	const string MalformedOpus =
		"T2dnUwACAAAAAAAAAAChC/sVAAAAAIDB4tgBE09wdXNIZWFkAAIAAAAAAAAAAABPZ2dTAAAAAAAA" +
		"AAAAAKEL+xUBAAAAJAu0mwEuT3B1c1RhZ3MeAAAARW5jb2RlZCB3aXRoIEdTdHJlYW1lciBPcHVz" +
		"ZW5jAAAAAE9nZ1MABNBcpMZiYiKloQv7FQIAAAAkH1KcAaaHhHLcTK2gTZklUstRBnnE+Lim/YMj" +
		"EOeuRyfRYr/M+KU16bIVragluoAyGzGfowI7CMxF9AiskYMCuWzppRw8xafL///CaTFPbkw72vVf" +
		"gArmiHwqDhE5EZAbuuZ65wO9xJkWprK55i9gRg/Ey1cBgMjbqpXcoPuGT2dnUwACAAAAAAAAAACl" +
		"320HAAAAACIdAiwBE09wdXNIZWFkAQF4AIC7AAAA";

	[TestMethod]
	public void MalformedOpus_ReadsTheSameOnEveryEntryPoint ()
	{
		var bytes = Convert.FromBase64String (MalformedOpus);

		var reads = ReadEveryWay (bytes, ".opus");

		Assert.AreEqual (reads["stream"], reads["data"]);
		Assert.AreEqual (reads["stream"], reads["path"]);
		Assert.AreEqual (reads["stream"], reads["span"]);
	}

	// The Vorbis twin of #175: an end-of-stream page with a huge granule position in the middle, and a last page.
	[TestMethod]
	[DataRow (".ogg")]
	[DataRow (".opus")]
	public void EndOfStreamPageBeforeTheLastPage_ReadsTheSameOnEveryEntryPoint (string extension)
	{
		var file = extension == ".ogg" ? TestBuilders.Ogg.CreateMinimalFile () : TestBuilders.Opus.CreateMinimalFile ();
		var audio = OggPageHelper.BuildOggPage ([[1, 2, 3, 4]], OggPageFlags.EndOfStream, 0xA5A4_2262_62C6_A45C, 1, 2);
		var last = OggPageHelper.BuildOggPage ([[5, 6, 7, 8]], OggPageFlags.None, 48_000, 1, 3);
		var bytes = file.Concat (audio).Concat (last).ToArray ();

		var reads = ReadEveryWay (bytes, extension);

		Assert.AreEqual (reads["stream"], reads["data"]);
		Assert.AreEqual (reads["stream"], reads["path"]);
		Assert.AreEqual (reads["stream"], reads["span"]);
	}

	[TestMethod]
	public void SampleCountPastTimeSpan_IsTheLongestDuration ()
	{
		Assert.AreEqual (TimeSpan.MaxValue, AudioProperties.FromOpus (ulong.MaxValue, 0, 48000, 2, 1000).Duration);
		Assert.AreEqual (TimeSpan.MaxValue, AudioProperties.FromVorbis (ulong.MaxValue, 1, 2, 0).Duration);
		Assert.AreEqual (TimeSpan.MaxValue, AudioProperties.FromFlac (ulong.MaxValue, 1, 16, 2).Duration);
	}

	// The three readers that divide a 64-bit sample count by a rate of their own (#175): each built file has a count
	// whose duration is past TimeSpan.MaxValue, and every entry point reports TimeSpan.MaxValue.
	[TestMethod]
	[DataRow (".ape")]
	[DataRow (".mpc")]
	[DataRow (".dsf")]
	public void SampleCountPastTimeSpan_IsTheLongestDurationOnEveryEntryPoint (string extension)
	{
		var bytes = WithSampleCountPastTimeSpan (extension);

		var reads = ReadEveryWay (bytes, extension);

		foreach (var (entry, read) in reads)
			Assert.AreEqual ($"True  {TimeSpan.MaxValue}", read, entry);
	}

	static byte[] WithSampleCountPastTimeSpan (string extension)
	{
		switch (extension) {
			case ".ape": {
					// New-format header after the 52-byte descriptor: blocks per frame at 60, total frames at 68.
					// (2^32 - 2) * (2^32 - 1) blocks at 44,100 Hz is about 4.2e14 seconds.
					var bytes = TestBuilders.MonkeysAudio.CreateMinimal ();
					BinaryPrimitives.WriteUInt32LittleEndian (bytes.AsSpan (60), uint.MaxValue);
					BinaryPrimitives.WriteUInt32LittleEndian (bytes.AsSpan (68), uint.MaxValue);
					return bytes;
				}
			case ".mpc":
				// SV8: a stream header packet whose sample count is the largest 9-byte count, 2^63 - 1 samples at
				// 44,100 Hz (about 2.1e14 seconds), then the stream end packet. A packet size counts its key and
				// size bytes.
				return [
					(byte)'M', (byte)'P', (byte)'C', (byte)'K',
					(byte)'S', (byte)'H', 20, 0, 0, 0, 0, 8,
					0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x7F,
					0, 0x00, 0x10,
					(byte)'S', (byte)'E', 3,
				];
			default: {
					// fmt chunk sample count at 64: 2^64 - 1 samples at 2,822,400 Hz is about 6.5e12 seconds.
					var bytes = TestBuilders.Dsf.CreateMinimal ();
					BinaryPrimitives.WriteUInt64LittleEndian (bytes.AsSpan (64), ulong.MaxValue);
					return bytes;
				}
		}
	}

	static Dictionary<string, string> ReadEveryWay (byte[] bytes, string extension)
	{
		var name = "/file" + extension;
		var files = new MockFileSystem ();
		files.AddFile (name, bytes);
		return new () {
			["stream"] = Describe (() => MediaFile.Read (new MemoryStream (bytes), name)),
			["path"] = Describe (() => MediaFile.Read (name, files)),
			["data"] = Describe (() => MediaFile.ReadFromData (bytes, name)),
			["span"] = Describe (() => ReadSpan (bytes, extension)),
		};
	}

	static (bool, string?, TimeSpan?) ReadSpan (byte[] bytes, string extension)
	{
		switch (extension) {
			case ".ogg": {
					var r = OggVorbisFile.Read (bytes);
					return (r.IsSuccess, r.Error, r.File?.Properties.Duration);
				}
			case ".opus": {
					var r = OggOpusFile.Read (bytes);
					return (r.IsSuccess, r.Error, r.File?.Properties.Duration);
				}
			case ".ape": {
					var r = MonkeysAudioFile.Read (bytes);
					return (r.IsSuccess, r.Error, r.File?.Properties.Duration);
				}
			case ".mpc": {
					var r = MusepackFile.Read (bytes);
					return (r.IsSuccess, r.Error, r.File?.Properties.Duration);
				}
			default: {
					// DsfFile.Duration is the fmt chunk's own duration, beside the one in Properties.
					var r = DsfFile.Read (bytes);
					Assert.AreEqual (r.File?.Properties?.Duration, r.File?.Duration);
					return (r.IsSuccess, r.Error, r.File?.Duration);
				}
		}
	}

	static string Describe (Func<MediaFileResult> read)
	{
		try {
			var result = read ();
			return $"{result.IsSuccess} {result.Error} {(result.File as IMediaFile)?.AudioProperties?.Duration}";
		} catch (OverflowException ex) {
			return "threw " + ex.GetType ().Name;
		}
	}

	static string Describe (Func<(bool Success, string? Error, TimeSpan? Duration)> read)
	{
		try {
			var (success, error, duration) = read ();
			return $"{success} {error} {duration}";
		} catch (OverflowException ex) {
			return "threw " + ex.GetType ().Name;
		}
	}
}
