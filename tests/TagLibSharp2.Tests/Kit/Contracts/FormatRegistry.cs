// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Text;
using TagLibSharp2.Core;
using TagLibSharp2.Dff;
using TagLibSharp2.Id3;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Matroska;
using TagLibSharp2.Riff;
using TagLibSharp2.Tests.Aac;
using TagLibSharp2.Tests.Asf;
using TagLibSharp2.Tests.Audible;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.Tests.Image;
using TagLibSharp2.Tests.Mpeg;
using TagLibSharp2.Tests.Riff;

namespace TagLibSharp2.Tests.Kit.Contracts;

/// <summary>
/// The inputs every format contract runs on: files built in code for every <see cref="MediaFormat"/>, one per tag
/// variant a format reads and writes, and, when <see cref="Corpus.Variable"/> is set, every media file under its roots.
/// </summary>
/// <remarks>
/// A new format, or a new tag variant of one, joins every contract by adding a fixture here.
/// <see cref="FormatRegistryTests"/> fails while a <see cref="MediaFormat"/> has none. The entry points are not
/// registered: <see cref="ReadEntry"/> and <see cref="SaveEntry"/> find them on the format's type.
/// </remarks>
public static class FormatRegistry
{
	/// <summary>The largest corpus file the contracts read; a larger one is left to the nightly tools.</summary>
	public const long CorpusMaxBytes = 8 << 20;

	static readonly string[] MediaExtensions = [
		".aa", ".aac", ".aif", ".aiff", ".ape", ".avi", ".bmp", ".dff", ".dng", ".dsf", ".flac", ".gif", ".jpeg", ".jpg",
		".m4a", ".m4b", ".m4v", ".mka", ".mkv", ".mov", ".mp3", ".mp4", ".mpc", ".mpg", ".mpeg", ".oga", ".ogg", ".opus",
		".pcx", ".pgm", ".png", ".ppm", ".svg", ".tif", ".tiff", ".wav", ".webm", ".wma", ".wmv", ".wv"];

	static readonly Lazy<List<ContractFixture>> CorpusFixtures = new (FindCorpus);
	static readonly Lazy<Dictionary<string, ContractFixture>> ByName = new (() => All.ToDictionary (fixture => fixture.Name, StringComparer.Ordinal));

	/// <summary>
	/// The fixtures built in code, by name. They are the only definition of each: the span-save, tagless and
	/// save-never-throws registries name fixtures here.
	/// </summary>
	public static IReadOnlyList<ContractFixture> Built { get; } = [
		// Xiph
		new ("flac", ".flac", () => [.. TestBuilders.Flac.CreateWithVorbisComment (title: "Title"), .. SpanSaveKit.Sound (4096)]),
		new ("flac.bare", ".flac", () => [.. TestBuilders.Flac.CreateMinimal (), .. SpanSaveKit.Sound (4096)]),
		new ("flac.picture", ".flac", () => [.. TestBuilders.Flac.CreateWithPicture (), .. SpanSaveKit.Sound (4096)]),
		// Each Ogg stream ends with an audio page, as a real file does, so a save has a payload to carry.
		new ("ogg", ".ogg", () => WithAudio (TestBuilders.Ogg.CreateMinimalFile ())),
		new ("ogg.empty", ".ogg", () => WithAudio (TestBuilders.Ogg.CreateMinimalFile (title: "", artist: ""))),
		new ("opus", ".opus", () => WithAudio (TestBuilders.Opus.CreateMinimalFile ())),
		new ("opus.empty", ".opus", () => WithAudio (TestBuilders.Opus.CreateMinimalFile (title: "", artist: ""))),
		// A chained file (RFC 3533 4): a second link, its own logical stream, after the first one's EOS page.
		new ("opus.chained", ".opus", () => [.. WithAudio (TestBuilders.Opus.CreateMinimalFile ()), .. TestBuilders.Ogg.WithSerial (WithAudio (TestBuilders.Opus.CreateMinimalFile (title: "Second", artist: "Link")), 0x5EC0)]),
		new ("oga", ".oga", () => WithFlacAudio (TestBuilders.OggFlac.CreateMinimal ())),
		// MPEG audio: more frames than the read's 32 KB audio probe, so a stream read takes the prefix and tail windows.
		new ("mp3.v24", ".mp3", () => [.. new Id3v2Tag (Id3v2Version.V24) { Title = "Title" }.Render ().Span, .. SpanSaveKit.Mp3Frames (100)]),
		new ("mp3.v23", ".mp3", () => [.. new Id3v2Tag (Id3v2Version.V23) { Title = "Title" }.Render ().Span, .. SpanSaveKit.Mp3Frames (100)]),
		new ("mp3.v24+v1", ".mp3", () => [.. new Id3v2Tag { Title = "Title" }.Render ().Span, .. SpanSaveKit.Mp3Frames (100), .. TestBuilders.Id3v1.CreateTag (title: "Title")]),
		new ("mp3.v1", ".mp3", () => [.. SpanSaveKit.Mp3Frames (100), .. TestBuilders.Id3v1.CreateTag (title: "Title")]),
		new ("mp3.bare", ".mp3", () => SpanSaveKit.Mp3Frames (100)),
		new ("aac", ".aac", () => [.. AacTestBuilder.Id3v2Bytes ("Title"), .. AacTestBuilder.Adts (8)]),
		new ("aac.bare", ".aac", () => AacTestBuilder.Adts (8)),
		new ("aac.ape", ".aac", () => [.. AacTestBuilder.Adts (8), .. TestBuilders.Ape.CreateTag ("Title")]),
		new ("mpg", ".mpg", () => [.. new Id3v2Tag { Title = "Title" }.Render ().Span, .. ProgramStream ()]),
		new ("mpg.bare", ".mpg", ProgramStream),
		// APEv2 carriers
		new ("ape", ".ape", () => TestBuilders.MonkeysAudio.CreateWithMetadata (title: "Title")),
		new ("ape.bare", ".ape", () => TestBuilders.MonkeysAudio.CreateMinimal ()),
		new ("mpc", ".mpc", () => TestBuilders.Musepack.CreateWithMetadata (title: "Title")),
		// SV7: "MP+", version 7, a 32-bit frame count, then the rest of the 16-byte header.
		new ("mpc.bare", ".mpc", () => TestBuilders.Musepack.CreateMinimal ()),
		new ("mpc.sv7", ".mpc", () => [(byte)'M', (byte)'P', (byte)'+', 7, 10, 0, 0, 0, .. new byte[8], .. SpanSaveKit.Sound (512), .. TestBuilders.Ape.CreateTag ("Title")]),
		new ("wv", ".wv", () => TestBuilders.WavPack.CreateWithMetadata (title: "Title")),
		new ("wv.bare", ".wv", () => TestBuilders.WavPack.CreateMinimal ()),
		// A legacy WavPack stream inside RIFF/WAVE, read through the RIFF walk.
		new ("wv.riff", ".wv", () => [.. TagLibSharp2.Tests.WavPack.WavPackFileTests.CreateLegacyRiffWavPack (3, 44100, 4096), .. TestBuilders.Ape.CreateTag ("Title")]),
		// RIFF and IFF
		new ("wav", ".wav", () => TestBuilders.Wav.CreateMinimal (soundBytes: 4096)),
		new ("wav.info", ".wav", () => Edited (".wav", () => TestBuilders.Wav.CreateMinimal (soundBytes: 4096), file => ((WavFile)file).InfoTag = new RiffInfoTag { Title = "Title" })),
		new ("wav.id3v23", ".wav", () => Edited (".wav", () => TestBuilders.Wav.CreateMinimal (soundBytes: 4096), file => ((WavFile)file).Id3v2Tag = new Id3v2Tag (Id3v2Version.V23) { Title = "Title" })),
		new ("aif", ".aif", () => WithFormSize (TestBuilders.Aiff.CreateMinimal (soundBytes: 4096))),
		new ("aif.id3", ".aif", () => Edited (".aif", () => WithFormSize (TestBuilders.Aiff.CreateMinimal (soundBytes: 4096)), file => file.Tag!.Title = "Title")),
		new ("avi", ".avi", () => new AviTestBuilder ().Build ()),
		// DSD
		new ("dsf", ".dsf", () => TestBuilders.Dsf.CreateWithMetadata (title: "Title", artist: "Artist")),
		new ("dsf.bare", ".dsf", () => TestBuilders.Dsf.CreateMinimal ()),
		new ("dff", ".dff", Dff),
		new ("dff.bare", ".dff", () => TestBuilders.Dff.CreateMinimal ()),
		// Containers
		new ("m4a", ".m4a", () => TestBuilders.Mp4.CreateWithMetadata (title: "Title", artist: "Artist")),
		new ("m4a.bare", ".m4a", () => TestBuilders.Mp4.CreateWithoutIlst ()),
		// A title and an item the library does not map (©url, UTF-8), which a whole-tag assignment keeps.
		new ("m4a.unmapped", ".m4a", () => TestBuilders.Mp4.CreateWithIlstAtoms (
			TestBuilders.Mp4.CreateIlstChild ("©nam", 1, "Title"u8.ToArray ()),
			TestBuilders.Mp4.CreateIlstChild ("©url", 1, "http://example.com"u8.ToArray ()))),
		new ("mkv", ".mkv", () => Edited (".mkv", MatroskaWithCluster, file => file.Tag!.Title = "Title")),
		new ("mkv.bare", ".mkv", Matroska),
		new ("mkv.picture", ".mkv", MatroskaWithCover),
		new ("wma", ".wma", () => AsfTestBuilder.CreateMinimalWma (title: "Title")),
		new ("wma.bare", ".wma", () => AsfTestBuilder.CreateMinimalWma ()),
		new ("aa", ".aa", () => AudibleTestBuilder.Create ()),
		new ("aa.bare", ".aa", () => AudibleTestBuilder.Create ([])),
		// Still images, each with bytes after the headers a save must keep.
		// The pixels (a first IDAT) are the payload; prVt is an unknown chunk a Clear removes.
		new ("png", ".png", () => ImageTestBuilder.Png (ImageTestBuilder.Text ("Comment", "Old"), ImageTestBuilder.PngChunk ("prVt", SpanSaveKit.Sound (128)), ImageTestBuilder.PngChunk ("IDAT", SpanSaveKit.Sound (256)))),
		new ("gif", ".gif", () => ImageTestBuilder.Concat (ImageTestBuilder.GifScreen (1, 1, flags: 0), ImageTestBuilder.GifComment ("Old"), ImageTestBuilder.GifImage (512), [0x3B])),
		new ("jpg", ".jpg", Jpeg),
		new ("bmp", ".bmp", Bmp),
		new ("pcx", ".pcx", () => [.. ImageTestBuilder.Pcx (0, 0, 7, 7, planes: 1), .. SpanSaveKit.Sound (128)]),
		new ("pgm", ".pgm", () => [.. "P5\n8 8\n255\n"u8.ToArray (), .. SpanSaveKit.Sound (64), .. SpanSaveKit.Sound (96)]),
		new ("tif", ".tif", () => [.. ImageTestBuilder.TiffImage (2, 3), .. new byte[64], .. SpanSaveKit.Sound (96)]),
		new ("dng", ".dng", () => [.. ImageTestBuilder.TiffImage (2, 3, dng: true), .. new byte[64], .. SpanSaveKit.Sound (96)]),
		new ("svg", ".svg", () => Encoding.UTF8.GetBytes (
			"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"2\" height=\"3\"><rect width=\"2\" height=\"3\" fill=\"#123456\"/>" +
			"<desc>a description long enough to run past the mutated span of the file</desc></svg>")),
		// Header pages only, no audio page: the stream's last page is a header page, flagged EOS (RFC 3533 6). Last, so
		// the rows of the fixtures before them keep their places in each contract's rotation. #299.
		new ("ogg.headers", ".ogg", () => TestBuilders.Ogg.CreateMinimalFile ()),
		new ("oga.headers", ".oga", () => TestBuilders.OggFlac.CreateMinimal ()),
	];

	/// <summary>The corpus files under <see cref="Corpus.Variable"/>'s roots that read, or none when it is not set.</summary>
	public static IReadOnlyList<ContractFixture> FromCorpus => CorpusFixtures.Value;

	/// <summary>Every fixture: <see cref="Built"/>, then <see cref="FromCorpus"/>.</summary>
	public static IEnumerable<ContractFixture> All => Built.Concat (FromCorpus);

	/// <summary>A builder of a fresh copy of the built fixture <paramref name="name"/>'s bytes, which a test may change.</summary>
	public static Func<byte[]> Copy (string name) => () => [.. Named (name).Bytes];

	/// <summary>The fixture named <paramref name="name"/>.</summary>
	public static ContractFixture Named (string name) => ByName.Value[name];

	/// <summary>
	/// The bytes a path save writes after <paramref name="edit"/>, of the file <paramref name="build"/> makes: a fixture
	/// for a variant the shared builders do not make, written by the library's own writer.
	/// </summary>
	public static byte[] Edited (string extension, Func<byte[]> build, Action<IMediaFile> edit)
	{
		var (result, bytes) = new ContractFixture ("edited", extension, build).SaveElsewhere (edit);
		Assert.IsTrue (result.IsSuccess, $"building a {extension} fixture: {result.Error}");
		return bytes!;
	}

	static List<ContractFixture> FindCorpus () =>
		FilesUnder ((Environment.GetEnvironmentVariable (Corpus.Variable) ?? "").Split (Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries), CorpusSkipped);

	/// <summary>The corpus media files left out of <see cref="FromCorpus"/>, each with why: too large, or not read.</summary>
	public static List<string> CorpusSkipped { get; } = [];

	/// <summary>
	/// A fixture for every media file the library reads under <paramref name="roots"/> (files or directories), up to
	/// <see cref="CorpusMaxBytes"/>, named <c>corpus:</c> and its path under its root.
	/// </summary>
	public static List<ContractFixture> FilesUnder (IEnumerable<string> roots, List<string>? skipped = null)
	{
		var found = new List<ContractFixture> ();
		foreach (var root in roots) {
			IEnumerable<string> paths = File.Exists (root) ? [root]
				: Directory.Exists (root) ? Directory.EnumerateFiles (root, "*", SearchOption.AllDirectories).Order (StringComparer.Ordinal)
				: [];
			foreach (var path in paths) {
				var extension = Path.GetExtension (path).ToLowerInvariant ();
				if (!MediaExtensions.Contains (extension))
					continue;
				if (new FileInfo (path).Length > CorpusMaxBytes) {
					skipped?.Add (path + ": over " + CorpusMaxBytes + " bytes");
					continue;
				}
				var name = File.Exists (root) ? Path.GetFileName (path) : Path.GetRelativePath (root, path).Replace ('\\', '/');
				var fixture = new ContractFixture (ContractTestMethodAttribute.CorpusPrefix + name, extension, () => File.ReadAllBytes (path), fromCorpus: true);
				if (fixture.FileType is not null)
					found.Add (fixture);
				else
					skipped?.Add (path + ": does not read");
			}
		}

		return found;
	}

	// An audio packet (its first byte even: not a Vorbis header packet) of sound, on a last page with a granule.
	static byte[] WithAudio (byte[] headerPages) =>
		TestBuilders.Ogg.AppendAudioPage (headerPages, [0, .. SpanSaveKit.Sound (255)], 4096);

	// An Ogg FLAC audio packet opens with a FLAC frame's sync code (FLAC format, FRAME_HEADER), so the header walk ends.
	static byte[] WithFlacAudio (byte[] headerPages) =>
		TestBuilders.Ogg.AppendAudioPage (headerPages, [0xFF, 0xF8, .. SpanSaveKit.Sound (254)], 4096);

	static byte[] ProgramStream () =>
		MpegPsTestBuilder.ProgramStream (new MpegPsTestBuilder.Options { VideoFrames = 1, AudioFrames = 0, AudioKind = MpegPsTestBuilder.Audio.None });

	// An EBML header and a Segment with an Info element and no Tags (RFC 9559 §5.1).
	static byte[] Matroska () => Nesting.Concat (
		Nesting.EbmlElement (0x1A45DFA3, Nesting.EbmlElement (0x4282, "matroska"u8)),
		Nesting.EbmlElement (MatroskaIds.Segment, Nesting.EbmlElement (MatroskaIds.Info, Nesting.EbmlElement (0x2AD7B1, [0x0F, 0x42, 0x40]))));

	// The same with a Cluster holding a block of sound after the Info, so a save has a payload to carry.
	static byte[] MatroskaWithCluster () => Nesting.Concat (
		Nesting.EbmlElement (0x1A45DFA3, Nesting.EbmlElement (0x4282, "matroska"u8)),
		Nesting.EbmlElement (MatroskaIds.Segment, Nesting.Concat (
			Nesting.EbmlElement (MatroskaIds.Info, Nesting.EbmlElement (0x2AD7B1, [0x0F, 0x42, 0x40])),
			Nesting.EbmlElement (0x1F43B675, Nesting.EbmlElement (0xA3, SpanSaveKit.Sound (256))))));

	// The same with a JPEG cover attachment whose FileUID is fixed, so the fixture's bytes are the same on every run
	// (RFC 9559 §5.1.6: Attachments, AttachedFile, FileName, FileMediaType, FileData, FileUID).
	static byte[] MatroskaWithCover () => Nesting.Concat (
		Nesting.EbmlElement (0x1A45DFA3, Nesting.EbmlElement (0x4282, "matroska"u8)),
		Nesting.EbmlElement (MatroskaIds.Segment, Nesting.Concat (
			Nesting.EbmlElement (MatroskaIds.Info, Nesting.EbmlElement (0x2AD7B1, [0x0F, 0x42, 0x40])),
			Nesting.EbmlElement (0x1941A469, Nesting.EbmlElement (0x61A7, Nesting.Concat (
				Nesting.EbmlElement (0x466E, "cover.jpg"u8),
				Nesting.EbmlElement (0x4660, "image/jpeg"u8),
				Nesting.EbmlElement (0x465C, Edit.Jpeg),
				Nesting.EbmlElement (0x46AE, [0x80, 0, 0, 0, 0, 0, 0, 1])))),
			Nesting.EbmlElement (0x1F43B675, Nesting.EbmlElement (0xA3, SpanSaveKit.Sound (256))))));

	// A DFF file given an ID3v2 title through the library's own render.
	static byte[] Dff ()
	{
		var file = DffFile.Read (TestBuilders.Dff.CreateMinimal ()).File!;
		file.EnsureId3v2Tag ().Title = "Title";
		return file.Render ().ToArray ();
	}

	// The shared AIFF builder's FORM size leaves out the SSND header; this one counts every chunk (AIFF 1.3 "FORM AIFF").
	static byte[] WithFormSize (byte[] aiff)
	{
		BinaryPrimitives.WriteUInt32BigEndian (aiff.AsSpan (4), (uint)(aiff.Length - 8));
		return aiff;
	}

	static byte[] Jpeg () => ImageTestBuilder.Concat (
		[0xFF, 0xD8],
		ImageTestBuilder.JpegSegment (0xFE, "Old"u8.ToArray ()),
		ImageTestBuilder.JpegSegment (0xC0, [0x08, 0x00, 0x01, 0x00, 0x01, 0x01, 0x01, 0x11, 0x00]),
		ImageTestBuilder.JpegSegment (0xDA, [0x01, 0x01, 0x00, 0x00, 0x3F, 0x00]),
		[.. SpanSaveKit.Sound (512).Select (b => b == 0xFF ? (byte)0x11 : b)],
		[0xFF, 0xD9]);

	static byte[] Bmp ()
	{
		var bmp = ImageTestBuilder.Bmp (4, 2, length: 54 + 24);
		BinaryPrimitives.WriteInt32LittleEndian (bmp.AsSpan (2), bmp.Length);
		BinaryPrimitives.WriteInt32LittleEndian (bmp.AsSpan (10), 54);
		SpanSaveKit.Sound (24).CopyTo (bmp, 54);
		return [.. bmp, .. SpanSaveKit.Sound (96)];
	}
}
