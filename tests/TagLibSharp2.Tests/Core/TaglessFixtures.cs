// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using TagLibSharp2.Aac;
using TagLibSharp2.Aiff;
using TagLibSharp2.Ape;
using TagLibSharp2.Asf;
using TagLibSharp2.Audible;
using TagLibSharp2.Core;
using TagLibSharp2.Dff;
using TagLibSharp2.Dsf;
using TagLibSharp2.Matroska;
using TagLibSharp2.Mp4;
using TagLibSharp2.Mpeg;
using TagLibSharp2.Musepack;
using TagLibSharp2.Ogg;
using TagLibSharp2.Riff;
using TagLibSharp2.Tests.Aac;
using TagLibSharp2.Tests.Asf;
using TagLibSharp2.Tests.Audible;
using TagLibSharp2.Tests.Kit;
using TagLibSharp2.Tests.Riff;
using TagLibSharp2.WavPack;
using TagLibSharp2.Xiph;
using MpegPsTestBuilder = TagLibSharp2.Tests.Mpeg.MpegPsTestBuilder;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// One file with no tag value for every format that can store text, with the format's own read. Where the format's
/// files can have no tag at all, the file has none; where they always carry a tag structure (the Ogg comment header,
/// the ASF header, the Audible dictionary), that structure holds no field. The key names the format.
/// </summary>
internal static class TaglessFixtures
{
	public sealed record Fixture (string Extension, Func<byte[]> Build, Func<byte[], object?> ReadOwn);

	public static readonly Dictionary<string, Fixture> All = new () {
		// More frames than the read's 32 KB audio probe, so a stream read takes the prefix and tail windows.
		["mp3"] = new (".mp3", () => AacTestBuilder.Mp3Frames (100), b => Mp3File.Read (b).File),
		["aac"] = new (".aac", () => AacTestBuilder.Adts (8), b => AacFile.Read (b).File),
		["mpg"] = new (".mpg", () => MpegPsTestBuilder.ProgramStream (new MpegPsTestBuilder.Options { VideoFrames = 1, AudioFrames = 0, AudioKind = MpegPsTestBuilder.Audio.None }), b => MpegPsFile.Read (b).File),
		["wav"] = new (".wav", () => TestBuilders.Wav.CreateMinimal (soundBytes: 4096), b => WavFile.Read (b).File),
		["aiff"] = new (".aif", () => WithFormSize (TestBuilders.Aiff.CreateMinimal (soundBytes: 4096)), b => AiffFile.TryRead (b, out var file) ? file : null),
		["flac"] = new (".flac", () => [.. TestBuilders.Flac.CreateMinimal (), .. SpanSaveKit.Sound (4096)], b => FlacFile.Read (b).File),
		["dsf"] = new (".dsf", () => TestBuilders.Dsf.CreateMinimal (), b => DsfFile.Read (b).File),
		["dff"] = new (".dff", () => TestBuilders.Dff.CreateMinimal (), b => DffFile.Read (b).File),
		["wv"] = new (".wv", () => TestBuilders.WavPack.CreateMinimal (), b => WavPackFile.Read (b).File),
		["ape"] = new (".ape", () => TestBuilders.MonkeysAudio.CreateMinimal (), b => MonkeysAudioFile.Read (b).File),
		["mpc"] = new (".mpc", () => TestBuilders.Musepack.CreateMinimal (), b => MusepackFile.Read (b).File),
		["m4a"] = new (".m4a", () => TestBuilders.Mp4.CreateWithoutIlst (), b => Mp4File.Read (b).File),
		["ogg"] = new (".ogg", () => TestBuilders.Ogg.CreateMinimalFile (title: "", artist: ""), b => OggVorbisFile.Read (b).File),
		["opus"] = new (".opus", () => TestBuilders.Opus.CreateMinimalFile (title: "", artist: ""), b => OggOpusFile.Read (b).File),
		["oga"] = new (".oga", () => TestBuilders.OggFlac.CreateMinimal (), b => OggFlacFile.Read (b).File),
		["wma"] = new (".wma", () => AsfTestBuilder.CreateMinimalWma (), b => AsfFile.Read (b).File),
		["avi"] = new (".avi", () => new AviTestBuilder ().Build (), b => AviFile.Read (b).File),
		["mkv"] = new (".mkv", Matroska, b => MatroskaFile.Read (b).File),
		["aa"] = new (".aa", () => AudibleTestBuilder.Create ([]), b => AudibleFile.Read (b).File),
	};

	// An EBML header and a Segment with an Info element and no Tags (RFC 9559 §5.1).
	static byte[] Matroska () => Nesting.Concat (
		Nesting.EbmlElement (0x1A45DFA3, Nesting.EbmlElement (0x4282, "matroska"u8)),
		Nesting.EbmlElement (MatroskaIds.Segment, Nesting.EbmlElement (MatroskaIds.Info, Nesting.EbmlElement (0x2AD7B1, [0x0F, 0x42, 0x40]))));

	/// <summary>
	/// Asserts that <paramref name="file"/> stores no tag: its view is empty and of no tag type, and every stored-tag
	/// property (each public property of a <see cref="Tag"/> type but <c>Tag</c> itself) is null.
	/// </summary>
	public static void AssertStoresNoTag (IMediaFile file)
	{
		var tag = file.Tag!;
		Assert.IsTrue (tag.IsEmpty, "the view is not empty");
		Assert.AreEqual (TagTypes.None, tag.TagType);
		foreach (var property in StoredTagProperties (file))
			Assert.IsNull (property.GetValue (file), property.Name);
	}

	/// <summary>
	/// The public properties that hold a tag the file stores: each property of a <see cref="Tag"/> subtype, which
	/// includes <c>Mp4File.Tag</c> (an <c>Mp4Tag</c>), but not a property typed <see cref="Tag"/> itself, the view.
	/// </summary>
	public static IEnumerable<System.Reflection.PropertyInfo> StoredTagProperties (IMediaFile file) =>
		file.GetType ().GetProperties ().Where (p =>
			p.PropertyType != typeof (Tag) && typeof (Tag).IsAssignableFrom (p.PropertyType) && p.GetIndexParameters ().Length == 0);

	// The shared AIFF builder's FORM size leaves out the SSND header, so a path read stops 16 bytes into the sound.
	// The FORM size here counts every chunk (AIFF 1.3 §"FORM AIFF": ckSize is the size of the data portion).
	static byte[] WithFormSize (byte[] aiff)
	{
		System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian (aiff.AsSpan (4), (uint)(aiff.Length - 8));
		return aiff;
	}
}
