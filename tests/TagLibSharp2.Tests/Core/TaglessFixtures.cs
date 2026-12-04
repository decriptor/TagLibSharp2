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
using TagLibSharp2.Tests.Kit.Contracts;
using TagLibSharp2.Tests.Riff;
using TagLibSharp2.WavPack;
using TagLibSharp2.Xiph;
using MpegPsTestBuilder = TagLibSharp2.Tests.Mpeg.MpegPsTestBuilder;

namespace TagLibSharp2.Tests.Core;

/// <summary>
/// One file with no tag value for every format that can store text, with the format's own read. Where the format's
/// files can have no tag at all, the file has none; where they always carry a tag structure (the Ogg comment header,
/// the ASF header, the Audible dictionary), that structure holds no field. The key names the format; the bytes are a
/// <see cref="FormatRegistry"/> fixture's.
/// </summary>
internal static class TaglessFixtures
{
	public sealed record Fixture (string Extension, Func<byte[]> Build, Func<byte[], object?> ReadOwn);

	public static readonly Dictionary<string, Fixture> All = new () {
		["mp3"] = new (".mp3", FormatRegistry.Copy ("mp3.bare"), b => Mp3File.Read (b).File),
		["aac"] = new (".aac", FormatRegistry.Copy ("aac.bare"), b => AacFile.Read (b).File),
		["mpg"] = new (".mpg", FormatRegistry.Copy ("mpg.bare"), b => MpegPsFile.Read (b).File),
		["wav"] = new (".wav", FormatRegistry.Copy ("wav"), b => WavFile.Read (b).File),
		["aiff"] = new (".aif", FormatRegistry.Copy ("aif"), b => AiffFile.TryRead (b, out var file) ? file : null),
		["flac"] = new (".flac", FormatRegistry.Copy ("flac.bare"), b => FlacFile.Read (b).File),
		["dsf"] = new (".dsf", FormatRegistry.Copy ("dsf.bare"), b => DsfFile.Read (b).File),
		["dff"] = new (".dff", FormatRegistry.Copy ("dff.bare"), b => DffFile.Read (b).File),
		["wv"] = new (".wv", FormatRegistry.Copy ("wv.bare"), b => WavPackFile.Read (b).File),
		["ape"] = new (".ape", FormatRegistry.Copy ("ape.bare"), b => MonkeysAudioFile.Read (b).File),
		["mpc"] = new (".mpc", FormatRegistry.Copy ("mpc.bare"), b => MusepackFile.Read (b).File),
		["m4a"] = new (".m4a", FormatRegistry.Copy ("m4a.bare"), b => Mp4File.Read (b).File),
		["ogg"] = new (".ogg", FormatRegistry.Copy ("ogg.empty"), b => OggVorbisFile.Read (b).File),
		["opus"] = new (".opus", FormatRegistry.Copy ("opus.empty"), b => OggOpusFile.Read (b).File),
		["oga"] = new (".oga", FormatRegistry.Copy ("oga"), b => OggFlacFile.Read (b).File),
		["wma"] = new (".wma", FormatRegistry.Copy ("wma.bare"), b => AsfFile.Read (b).File),
		["avi"] = new (".avi", FormatRegistry.Copy ("avi"), b => AviFile.Read (b).File),
		["mkv"] = new (".mkv", FormatRegistry.Copy ("mkv.bare"), b => MatroskaFile.Read (b).File),
		["aa"] = new (".aa", FormatRegistry.Copy ("aa.bare"), b => AudibleFile.Read (b).File),
	};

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
	public static IEnumerable<System.Reflection.PropertyInfo> StoredTagProperties (IMediaFile file) => TagVariant.StoredTags (file.GetType ());

}
