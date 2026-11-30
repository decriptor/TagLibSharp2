// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Aiff;
using TagLibSharp2.Core;
using TagLibSharp2.Dff;
using TagLibSharp2.Dsf;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Id3.Id3v2.Frames;
using TagLibSharp2.Mpeg;
using TagLibSharp2.Riff;
using TagLibSharp2.Xiph;
using MpegPsTestBuilder = TagLibSharp2.Tests.Mpeg.MpegPsTestBuilder;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// Render after a skip read matches a full read whose pictures were cleared.
/// The audio bytes stay where they were.
/// </summary>
[TestClass]
public sealed class SkipPicturesRenderTests
{
	[TestMethod]
	[DataRow ("song.flac")]
	[DataRow ("clip.mpg")]
	public void SkipRead_Render_MatchesAClearedFullRead (string name)
	{
		var data = WithCover (name);
		using var fullStream = new MemoryStream (data, writable: false);
		using var skipStream = new MemoryStream (data, writable: false);
		var full = MediaFile.Read (fullStream, name);
		var skip = MediaFile.Read (skipStream, new MediaReadOptions { SkipPictures = true }, name);
		Assert.IsTrue (full.IsSuccess, full.Error);
		Assert.IsTrue (skip.IsSuccess, skip.Error);
		Assert.AreEqual (full.Tag!.Title, skip.Tag?.Title);
		Assert.IsNotEmpty (full.Tag.Pictures);
		full.Tag.Pictures = [];

		var cleared = Render (full.File!, data);
		var skipped = Render (skip.File!, data);

		Assert.IsFalse (cleared.IsEmpty);
		Assert.IsTrue (cleared.Span.SequenceEqual (skipped.Span),
			$"cleared {cleared.Length} bytes, skip {skipped.Length} bytes");
	}

	/// <summary>
	/// A skip read from memory reads the bytes as a stream read does, so WAV, AIFF, DSF and DFF keep no copy of
	/// their sound and cannot render; each says so, and the DSD formats name the read that renders.
	/// </summary>
	[TestMethod]
	[DataRow (".wav", "Cannot save a WAV file whose sample data was not loaded.")]
	[DataRow (".aif", "Cannot save an AIFF file whose sound data was not loaded.")]
	[DataRow (".dsf", "Cannot render this DSF file: its sound stayed in the stream it was read from, and a render needs a source path to read it from. Read the file from a path, or with ReadFromData without SkipPictures.")]
	[DataRow (".dff", "Cannot render this DFF file: its sound stayed in the stream it was read from, and a render needs a source path to read it from. Read the file from a path, or with ReadFromData without SkipPictures.")]
	public void SkipReadFromData_OfAFileWhoseSoundStaysInTheSource_DoesNotRender (string ext, string message)
	{
		var bytes = WithTaggedCover (WithSound (ext), ext);
		var skip = MediaFile.ReadFromData (bytes, new MediaReadOptions { SkipPictures = true }, "song" + ext);
		var full = MediaFile.ReadFromData (bytes, "song" + ext);
		Assert.IsTrue (skip.IsSuccess, skip.Error);
		Assert.IsNotEmpty (full.Tag!.Pictures);
		Assert.IsNotEmpty (RenderHeld (full.File!));

		var thrown = Assert.ThrowsExactly<InvalidOperationException> (() => RenderHeld (skip.File!));

		Assert.AreEqual (message, thrown.Message);
	}

	static byte[] WithSound (string ext) => ext switch {
		".wav" => TestBuilders.Wav.CreateMinimal (soundBytes: 64),
		".aif" => TestBuilders.Aiff.CreateMinimal (soundBytes: 64),
		".dsf" => TestBuilders.Dsf.CreateMinimal (),
		_ => TestBuilders.Dff.CreateMinimal (),
	};

	// The seed read from memory, which holds its sound, given an ID3 tag with a title and a cover.
	static byte[] WithTaggedCover (byte[] seed, string ext)
	{
		var read = MediaFile.ReadFromData (seed, "seed" + ext);
		Assert.IsTrue (read.IsSuccess, read.Error);
		var tag = new Id3v2Tag (Id3v2Version.V24) { Title = "Title" };
		tag.Pictures = [new PictureFrame ("image/jpeg", PictureType.FrontCover, "", new BinaryData (SkipPicturesFixtures.Jpeg))];
		switch (read.File) {
			case WavFile wav:
				wav.Id3v2Tag = tag;
				break;
			case AiffFile aiff:
				aiff.Id3v2Tag = tag;
				break;
			case DsfFile dsf:
				dsf.Id3v2Tag = tag;
				break;
			case DffFile dff:
				dff.Id3v2Tag = tag;
				break;
		}

		return RenderHeld (read.File!);
	}

	static byte[] RenderHeld (object file) => file switch {
		WavFile wav => wav.Render ().ToArray (),
		AiffFile aiff => aiff.Render ().ToArray (),
		DsfFile dsf => dsf.Render ().ToArray (),
		DffFile dff => dff.Render ().ToArray (),
		_ => throw new ArgumentException ("not a WAV, AIFF, DSF or DFF file", nameof (file)),
	};

	static byte[] WithCover (string name)
	{
		if (name.EndsWith (".flac", StringComparison.Ordinal))
			return TestBuilders.Flac.CreateWithPicture (PictureType.FrontCover);

		var stream = MpegPsTestBuilder.ProgramStream (new MpegPsTestBuilder.Options {
			VideoFrames = 1,
			AudioFrames = 0,
			AudioKind = MpegPsTestBuilder.Audio.None
		});
		var tag = new Id3v2Tag (Id3v2Version.V24) { Title = "Hostile" };
		tag.Pictures = [new PictureFrame ("image/jpeg", PictureType.FrontCover, "", new BinaryData (new byte[4096]))];
		return [.. stream, .. tag.Render (0, withFooter: true).Span];
	}

	static BinaryData Render (object file, byte[] data) => file switch {
		FlacFile flac => flac.Render (data),
		MpegPsFile mpegPs => mpegPs.Render (data),
		_ => throw new ArgumentException ("not a FLAC or MPEG-PS file", nameof (file)),
	};
}
