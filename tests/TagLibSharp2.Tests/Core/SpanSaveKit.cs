// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Aac;
using TagLibSharp2.Ape;
using TagLibSharp2.Asf;
using TagLibSharp2.Audible;
using TagLibSharp2.Core;
using TagLibSharp2.Dff;
using TagLibSharp2.Dsf;
using TagLibSharp2.Id3;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Mpeg;
using TagLibSharp2.Musepack;
using TagLibSharp2.Ogg;
using TagLibSharp2.Riff;
using TagLibSharp2.Tests.Aac;
using TagLibSharp2.Tests.Asf;
using TagLibSharp2.Tests.Audible;
using TagLibSharp2.Tests.Mpeg;
using TagLibSharp2.Tests.Riff;
using TagLibSharp2.WavPack;
using TagLibSharp2.Xiph;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// The files and calls the span-save tests share: one built file for every format whose
/// <c>SaveToFile (path, span)</c> takes the payload from the bytes passed in, and every read and save of it.
/// A fixture's key ends in the file's extension.
/// </summary>
internal static class SpanSaveKit
{
	/// <summary>Each fixture's format name, as the refusal message gives it, and the file built for it.</summary>
	public static readonly Dictionary<string, (string Name, Func<byte[]> Build)> Fixtures = new () {
		[".flac"] = ("FLAC", () => [.. TestBuilders.Flac.CreateWithVorbisComment (title: "Title"), .. Sound (4096)]),
		[".ogg"] = ("Ogg Vorbis", () => TestBuilders.Ogg.CreateMinimalFile ()),
		[".opus"] = ("Ogg Opus", () => TestBuilders.Opus.CreateMinimalFile ()),
		[".oga"] = ("Ogg FLAC", () => TestBuilders.OggFlac.CreateMinimal ()),
		// More frames than the read's 32 KB audio probe, so a stream read takes the prefix and tail windows.
		[".mp3"] = ("MP3", () => [.. new Id3v2Tag { Title = "Title" }.Render ().Span, .. Mp3Frames (100), .. TestBuilders.Id3v1.CreateTag (title: "Title")]),
		[".aac"] = ("AAC", () => [.. AacTestBuilder.Id3v2Bytes ("Title"), .. AacTestBuilder.Adts (8)]),
		[".ape"] = ("Monkey's Audio", () => TestBuilders.MonkeysAudio.CreateWithMetadata (title: "Title")),
		[".mpc"] = ("Musepack", () => TestBuilders.Musepack.CreateWithMetadata (title: "Title")),
		// SV7: "MP+", version 7, a 32-bit frame count, then the rest of the 16-byte header.
		[".sv7.mpc"] = ("Musepack", () => [(byte)'M', (byte)'P', (byte)'+', 7, 10, 0, 0, 0, .. new byte[8], .. Sound (512), .. TestBuilders.Ape.CreateTag ("Title")]),
		[".wv"] = ("WavPack", () => TestBuilders.WavPack.CreateWithMetadata (title: "Title")),
		// A legacy WavPack stream inside RIFF/WAVE, read through the RIFF walk.
		[".riff.wv"] = ("WavPack", () => [.. TagLibSharp2.Tests.WavPack.WavPackFileTests.CreateLegacyRiffWavPack (3, 44100, 4096), .. TestBuilders.Ape.CreateTag ("Title")]),
		[".avi"] = ("AVI", () => new AviTestBuilder ().Build ()),
		[".aa"] = ("Audible", () => AudibleTestBuilder.Create ()),
		[".wma"] = ("ASF", () => AsfTestBuilder.CreateMinimalWma (title: "Title")),
		[".mpg"] = ("MPEG-PS", () => [.. new Id3v2Tag { Title = "Title" }.Render ().Span, .. MpegPsTestBuilder.ProgramStream (new MpegPsTestBuilder.Options { VideoFrames = 1, AudioFrames = 0, AudioKind = MpegPsTestBuilder.Audio.None })]),
		[".dsf"] = ("DSF", () => TestBuilders.Dsf.CreateWithMetadata (title: "Title", artist: "Artist")),
		// No ID3 tag, so no metadata offset: the sound runs to the end of the file.
		[".untagged.dsf"] = ("DSF", () => TestBuilders.Dsf.CreateMinimal ()),
		[".dff"] = ("DFF", Dff),
	};

	/// <summary>The fixtures that are not DSF or DFF.</summary>
	public static IEnumerable<string> NotDsd => Fixtures.Keys.Where (key => Extension (key) is not (".dsf" or ".dff"));

	public static string Extension (string fixture) => Path.GetExtension (fixture);

	public static byte[] Sound (int length)
	{
		var sound = new byte[length];
		for (var i = 0; i < sound.Length; i++)
			sound[i] = (byte)(i * 31 + 7);
		return sound;
	}

	// MPEG-1 Layer III, 128 kbps, 44.1 kHz frames of 417 bytes.
	public static byte[] Mp3Frames (int count)
	{
		var frames = new byte[417 * count];
		for (var at = 0; at < frames.Length; at += 417) {
			frames[at] = 0xFF;
			frames[at + 1] = 0xFB;
			frames[at + 2] = 0x90;
		}

		return frames;
	}

	static byte[] Dff ()
	{
		var file = DffFile.Read (TestBuilders.Dff.CreateMinimal ()).File!;
		file.EnsureId3v2Tag ().Title = "Title";
		return file.Render ().ToArray ();
	}

	/// <summary>
	/// Reads <paramref name="bytes"/>, stored at <c>/in</c> plus the extension, by <paramref name="read"/>: stream,
	/// path, data, async-stream, async-path, or the format's own format-path and format-async-path.
	/// </summary>
	public static IMediaFile Open (string fixture, string read, byte[] bytes, MockFileSystem files)
	{
		var name = "/in" + Extension (fixture);
		files.AddFile (name, bytes);
		if (read == "format-path")
			return FormatPathRead (name, files);
		if (read == "format-async-path")
			return FormatAsyncPathRead (name, files).GetAwaiter ().GetResult ();
		var result = read switch {
			"stream" => MediaFile.Read (new MemoryStream (bytes, writable: false), name),
			"path" => MediaFile.Read (name, files),
			"async-stream" => MediaFile.ReadAsync (new MemoryStream (bytes, writable: false), name).GetAwaiter ().GetResult (),
			"async-path" => MediaFile.ReadAsync (name, files).GetAwaiter ().GetResult (),
			_ => MediaFile.ReadFromData (bytes, name),
		};
		Assert.IsTrue (result.IsSuccess, fixture + " " + read + ": " + result.Error);
		return (IMediaFile)result.File!;
	}

	static IMediaFile FormatPathRead (string name, MockFileSystem files)
	{
		(bool Ok, string? Error, IMediaFile? File) read = Path.GetExtension (name) switch {
			".flac" => Of (FlacFile.ReadFromFile (name, files)),
			".ogg" => Of (OggVorbisFile.ReadFromFile (name, files)),
			".opus" => Of (OggOpusFile.ReadFromFile (name, files)),
			".oga" => Of (OggFlacFile.ReadFromFile (name, files)),
			".mp3" => Of (Mp3File.ReadFromFile (name, files)),
			".aac" => Of (AacFile.ReadFromFile (name, files)),
			".ape" => Of (MonkeysAudioFile.ReadFromFile (name, files)),
			".mpc" => Of (MusepackFile.ReadFromFile (name, files)),
			".wv" => Of (WavPackFile.ReadFromFile (name, files)),
			".avi" => Of (AviFile.ReadFromFile (name, files)),
			".aa" => Of (AudibleFile.ReadFromFile (name, files)),
			".wma" => Of (AsfFile.ReadFromFile (name, files)),
			".mpg" => Of (MpegPsFile.ReadFromFile (name, files)),
			".dsf" => Of (DsfFile.ReadFromFile (name, files)),
			".dff" => Of (DffFile.ReadFromFile (name, files)),
			_ => throw new ArgumentException ("no format read for " + name, nameof (name)),
		};
		Assert.IsTrue (read.Ok, name + " format-path: " + read.Error);
		return read.File!;
	}

	static async Task<IMediaFile> FormatAsyncPathRead (string name, MockFileSystem files)
	{
		(bool Ok, string? Error, IMediaFile? File) read = Path.GetExtension (name) switch {
			".flac" => Of (await FlacFile.ReadFromFileAsync (name, files)),
			".ogg" => Of (await OggVorbisFile.ReadFromFileAsync (name, files)),
			".opus" => Of (await OggOpusFile.ReadFromFileAsync (name, files)),
			".oga" => Of (await OggFlacFile.ReadFromFileAsync (name, files)),
			".mp3" => Of (await Mp3File.ReadFromFileAsync (name, files)),
			".aac" => Of (await AacFile.ReadFromFileAsync (name, files)),
			".ape" => Of (await MonkeysAudioFile.ReadFromFileAsync (name, files)),
			".mpc" => Of (await MusepackFile.ReadFromFileAsync (name, files)),
			".wv" => Of (await WavPackFile.ReadFromFileAsync (name, files)),
			".avi" => Of (await AviFile.ReadFromFileAsync (name, files)),
			".aa" => Of (await AudibleFile.ReadFromFileAsync (name, files)),
			".wma" => Of (await AsfFile.ReadFromFileAsync (name, files)),
			".mpg" => Of (await MpegPsFile.ReadFromFileAsync (name, files)),
			".dsf" => Of (await DsfFile.ReadFromFileAsync (name, files)),
			".dff" => Of (await DffFile.ReadFromFileAsync (name, files)),
			_ => throw new ArgumentException ("no format read for " + name, nameof (name)),
		};
		Assert.IsTrue (read.Ok, name + " format-async-path: " + read.Error);
		return read.File!;
	}

	static (bool, string?, IMediaFile?) Of (FlacFileReadResult r) => (r.IsSuccess, r.Error, r.File);
	static (bool, string?, IMediaFile?) Of (OggVorbisFileReadResult r) => (r.IsSuccess, r.Error, r.File);
	static (bool, string?, IMediaFile?) Of (OggOpusFileReadResult r) => (r.IsSuccess, r.Error, r.File);
	static (bool, string?, IMediaFile?) Of (OggFlacFileReadResult r) => (r.IsSuccess, r.Error, r.File);
	static (bool, string?, IMediaFile?) Of (Mp3FileReadResult r) => (r.IsSuccess, r.Error, r.File);
	static (bool, string?, IMediaFile?) Of (AacFileReadResult r) => (r.IsSuccess, r.Error, r.File);
	static (bool, string?, IMediaFile?) Of (MonkeysAudioFileReadResult r) => (r.IsSuccess, r.Error, r.File);
	static (bool, string?, IMediaFile?) Of (MusepackFileReadResult r) => (r.IsSuccess, r.Error, r.File);
	static (bool, string?, IMediaFile?) Of (WavPackFileReadResult r) => (r.IsSuccess, r.Error, r.File);
	static (bool, string?, IMediaFile?) Of (AviFileReadResult r) => (r.IsSuccess, r.Error, r.File);
	static (bool, string?, IMediaFile?) Of (AudibleFileReadResult r) => (r.IsSuccess, r.Error, r.File);
	static (bool, string?, IMediaFile?) Of (AsfFileReadResult r) => (r.IsSuccess, r.Error, r.File);
	static (bool, string?, IMediaFile?) Of (MpegPsFileReadResult r) => (r.IsSuccess, r.Error, r.File);
	static (bool, string?, IMediaFile?) Of (DsfFileReadResult r) => (r.IsSuccess, r.Error, r.File);
	static (bool, string?, IMediaFile?) Of (DffFileReadResult r) => (r.IsSuccess, r.Error, r.File);

	/// <summary>Sets the title, giving a DSF, DFF or MP3 file an ID3 tag when it has none.</summary>
	public static void Retitle (IMediaFile file, string title)
	{
		if (file is Mp3File mp3) {
			mp3.Title = title;
			return;
		}
		if (file is DsfFile dsf)
			dsf.EnsureId3v2Tag ();
		if (file is DffFile dff)
			dff.EnsureId3v2Tag ();
		Assert.IsNotNull (file.Tag, file.GetType ().Name + " has no tag to edit");
		file.Tag.Title = title;
	}

	/// <summary><c>SaveToFile (path, span)</c> when <paramref name="sync"/>, else <c>SaveToFileAsync (path, memory)</c>.</summary>
	public static Task<FileWriteResult> SaveSpan (object file, string path, byte[] span, bool sync, MockFileSystem files) => file switch {
		FlacFile f => sync ? Task.FromResult (f.SaveToFile (path, span, files)) : f.SaveToFileAsync (path, span, files),
		OggVorbisFile f => sync ? Task.FromResult (f.SaveToFile (path, span, files)) : f.SaveToFileAsync (path, span, files),
		OggOpusFile f => sync ? Task.FromResult (f.SaveToFile (path, span, files)) : f.SaveToFileAsync (path, span, files),
		OggFlacFile f => sync ? Task.FromResult (f.SaveToFile (path, span, files)) : f.SaveToFileAsync (path, span, files),
		Mp3File f => sync ? Task.FromResult (f.SaveToFile (path, span, files)) : f.SaveToFileAsync (path, span, files),
		AacFile f => sync ? Task.FromResult (f.SaveToFile (path, span, files)) : f.SaveToFileAsync (path, span, files),
		MonkeysAudioFile f => sync ? Task.FromResult (f.SaveToFile (path, span, files)) : f.SaveToFileAsync (path, span, files),
		MusepackFile f => sync ? Task.FromResult (f.SaveToFile (path, span, files)) : f.SaveToFileAsync (path, span, files),
		WavPackFile f => sync ? Task.FromResult (f.SaveToFile (path, span, files)) : f.SaveToFileAsync (path, span, files),
		AviFile f => sync ? Task.FromResult (f.SaveToFile (path, span, files)) : f.SaveToFileAsync (path, span, files),
		AudibleFile f => sync ? Task.FromResult (f.SaveToFile (path, span, files)) : f.SaveToFileAsync (path, span, files),
		AsfFile f => sync ? Task.FromResult (f.SaveToFile (path, span, files)) : f.SaveToFileAsync (path, span, files),
		MpegPsFile f => sync ? Task.FromResult (f.SaveToFile (path, span, files)) : f.SaveToFileAsync (path, span, files),
		DsfFile f => sync ? Task.FromResult (f.SaveToFile (path, span, files)) : f.SaveToFileAsync (path, span, files),
		DffFile f => sync ? Task.FromResult (f.SaveToFile (path, span, files)) : f.SaveToFileAsync (path, span, files),
		_ => throw new ArgumentException ("no span save on " + file.GetType ().Name, nameof (file)),
	};

	/// <summary>Whether <see cref="SaveSpan"/> has an overload for <paramref name="file"/>'s type.</summary>
	public static bool HasSpanSave (object file) => file is FlacFile or OggVorbisFile or OggOpusFile or OggFlacFile or Mp3File
		or AacFile or MonkeysAudioFile or MusepackFile or WavPackFile or AviFile or AudibleFile or AsfFile or MpegPsFile
		or DsfFile or DffFile;

	/// <summary><c>SaveToFile (path)</c> or its async twin; with no path, the save over the source.</summary>
	/// <summary>Whether <paramref name="file"/> has the save over its own source, <c>SaveToFile (IFileSystem)</c> or its async twin.</summary>
	public static bool HasInPlaceSave (object file, bool sync) =>
		sync ? file.GetType ().GetMethod ("SaveToFile", [typeof (IFileSystem)]) is not null
			: file.GetType ().GetMethod ("SaveToFileAsync", [typeof (IFileSystem), typeof (CancellationToken)]) is not null;

	public static Task<FileWriteResult> SavePath (object file, string? path, bool sync, IFileSystem files)
	{
		dynamic target = file;
		if (path is null)
			return sync ? Task.FromResult ((FileWriteResult)target.SaveToFile (files)) : (Task<FileWriteResult>)target.SaveToFileAsync (files, CancellationToken.None);
		return sync ? Task.FromResult ((FileWriteResult)target.SaveToFile (path, files)) : (Task<FileWriteResult>)target.SaveToFileAsync (path, files, CancellationToken.None);
	}
}
