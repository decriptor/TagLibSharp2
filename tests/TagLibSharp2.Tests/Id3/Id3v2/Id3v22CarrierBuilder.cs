// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Id3.Id3v2.Frames;
using TagLibSharp2.Tests.Aac;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.Tests.Riff;

using MpegPsTestBuilder = TagLibSharp2.Tests.Mpeg.MpegPsTestBuilder;

namespace TagLibSharp2.Tests.Id3.Id3v2;

/// <summary>
/// Files of every format that carries an ID3v2 tag, holding a given ID3v2.2 tag. Each format's own writer places a
/// v2.4 tag with a large private frame; the v2.2 tag, padded with zeros, is then written over that tag's bytes, so
/// every chunk size and offset the writer set still holds.
/// </summary>
internal static class Id3v22CarrierBuilder
{
	/// <summary>Each carrier format with the file extension it is read under.</summary>
	public static readonly (string Format, string Extension)[] Formats = [
		("mp3", ".mp3"), ("aac", ".aac"), ("mpg", ".mpg"), ("wav", ".wav"),
		("aiff", ".aif"), ("dsf", ".dsf"), ("dff", ".dff"), ("avi", ".avi")
	];

	const int Slot = 4096;

	/// <summary>A <paramref name="format"/> file whose ID3v2 tag is <paramref name="v22Tag"/>.</summary>
	public static byte[] Build (string format, byte[] v22Tag)
	{
		var file = WithPlaceholder (format);
		var at = file.AsSpan ().IndexOf ("ID3\u0004\0"u8);
		Assert.IsGreaterThanOrEqualTo (0, at, format + ": no placeholder tag");
		var length = Id3v2Header.Read (file.AsSpan (at)).Header.TotalSize;
		Assert.IsLessThanOrEqualTo (length, (uint)v22Tag.Length, format + ": the v2.2 tag does not fit");

		var slot = file.AsSpan (at, (int)length);
		slot.Clear ();
		v22Tag.CopyTo (slot);
		var body = (uint)length - 10;
		slot[6] = (byte)((body >> 21) & 0x7F);
		slot[7] = (byte)((body >> 14) & 0x7F);
		slot[8] = (byte)((body >> 7) & 0x7F);
		slot[9] = (byte)(body & 0x7F);
		return file;
	}

	static byte[] WithPlaceholder (string format)
	{
		var tag = new Id3v2Tag (Id3v2Version.V24);
		tag.AddPrivateFrame (new PrivateFrame ("placeholder", new BinaryData (new byte[Slot])));
		var rendered = tag.Render ().ToArray ();
		return format switch {
			"mp3" => [.. rendered, .. AacTestBuilder.Mp3Frames (2)],
			"aac" => [.. rendered, .. AacTestBuilder.Adts (1)],
			"mpg" => [.. rendered, .. MpegPsTestBuilder.ProgramStream (new MpegPsTestBuilder.Options { VideoFrames = 1, AudioFrames = 0, AudioKind = MpegPsTestBuilder.Audio.None })],
			"avi" => new AviTestBuilder { ChunkBeforeJunk = ("id3 ", rendered) }.Build (),
			"wav" => Carry (TestBuilders.Wav.CreateMinimal (), ".wav", tag),
			"aiff" => Carry (TestBuilders.Aiff.CreateMinimal (), ".aif", tag),
			"dsf" => Carry (TestBuilders.Dsf.CreateMinimal (), ".dsf", tag),
			"dff" => Carry (TestBuilders.Dff.CreateMinimal (), ".dff", tag),
			_ => throw new ArgumentOutOfRangeException (nameof (format), format, "not an ID3v2 carrier")
		};
	}

	static byte[] Carry (byte[] seed, string extension, Id3v2Tag tag)
	{
		var read = MediaFile.ReadFromData (seed, "seed" + extension);
		Assert.IsTrue (read.IsSuccess, extension + " " + read.Error);
		read.File!.GetType ().GetProperty ("Id3v2Tag")!.SetValue (read.File, tag);
		return SkipPicturesFixtures.Render (read.File, seed)!;
	}

	/// <summary>The ID3v2 tag a read of a carrier holds, or null.</summary>
	public static Id3v2Tag? Id3 (object file) => file.GetType ().GetProperty ("Id3v2Tag")!.GetValue (file) as Id3v2Tag;
}
