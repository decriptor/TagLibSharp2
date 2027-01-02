// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Text;
using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Matroska;
using TagLibSharp2.Tests.Aac;
using TagLibSharp2.Tests.Asf;
using TagLibSharp2.Tests.Audible;
using TagLibSharp2.Tests.Core;
using TagLibSharp2.Tests.Image;
using TagLibSharp2.Tests.Kit.Builders;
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
		new ("opus", ".opus", () => WithOpusAudio (TestBuilders.Opus.CreateMinimalFile ())),
		new ("opus.empty", ".opus", () => WithAudio (TestBuilders.Opus.CreateMinimalFile (title: "", artist: ""))),
		// A chained file (RFC 3533 4): a second link, its own logical stream, after the first one's EOS page.
		new ("opus.chained", ".opus", () => [.. WithAudio (TestBuilders.Opus.CreateMinimalFile ()), .. TestBuilders.Ogg.WithSerial (WithAudio (TestBuilders.Opus.CreateMinimalFile (title: "Second", artist: "Link")), 0x5EC0)]),
		new ("oga", ".oga", () => WithFlacAudio (TestBuilders.OggFlac.CreateMinimal ())),
		// MPEG audio: more frames than the read's 32 KB audio probe, so a stream read takes the prefix and tail windows.
		new ("mp3.v24", ".mp3", () => [.. Id3v2Title (4), .. AacTestBuilder.Mp3Frames (100)]),
		new ("mp3.v23", ".mp3", () => [.. Id3v2Title (3), .. AacTestBuilder.Mp3Frames (100)]),
		new ("mp3.v24+v1", ".mp3", () => [.. Id3v2Title (4), .. AacTestBuilder.Mp3Frames (100), .. TestBuilders.Id3v1.CreateTag (title: "Title")]),
		new ("mp3.v1", ".mp3", () => [.. AacTestBuilder.Mp3Frames (100), .. TestBuilders.Id3v1.CreateTag (title: "Title")]),
		new ("mp3.bare", ".mp3", () => AacTestBuilder.Mp3Frames (100)),
		new ("aac", ".aac", () => [.. Id3v2Title (4), .. AacTestBuilder.Adts (8)]),
		new ("aac.bare", ".aac", () => AacTestBuilder.Adts (8)),
		new ("aac.ape", ".aac", () => [.. AacTestBuilder.Adts (8), .. TestBuilders.Ape.CreateTag ("Title")]),
		new ("mpg", ".mpg", () => [.. Id3v2Title (4), .. ProgramStream ()]),
		new ("mpg.bare", ".mpg", ProgramStream),
		// APEv2 carriers
		new ("ape", ".ape", () => TestBuilders.MonkeysAudio.CreateWithMetadata (title: "Title")),
		new ("ape.bare", ".ape", () => TestBuilders.MonkeysAudio.CreateMinimal ()),
		new ("mpc", ".mpc", () => TestBuilders.Musepack.CreateWithMetadata (title: "Title")),
		new ("mpc.bare", ".mpc", () => TestBuilders.Musepack.CreateMinimal ()),
		// SV7: "MP+", version 7, a 32-bit frame count, then the rest of the 16-byte header.
		new ("mpc.sv7", ".mpc", () => [.. TestBuilders.Musepack.CreateSv7 (frameCount: 10, tailBytes: 0), .. SpanSaveKit.Sound (512), .. TestBuilders.Ape.CreateTag ("Title")]),
		new ("wv", ".wv", () => TestBuilders.WavPack.CreateWithMetadata (title: "Title")),
		new ("wv.bare", ".wv", () => TestBuilders.WavPack.CreateMinimal ()),
		// A legacy WavPack stream inside RIFF/WAVE, read through the RIFF walk.
		new ("wv.riff", ".wv", () => [.. PlantChunk (TestBuilders.WavPack.CreateLegacyRiff (3, 44100, 4096), "data"), .. TestBuilders.Ape.CreateTag ("Title")]),
		// RIFF and IFF
		new ("wav", ".wav", () => PlantChunk (TestBuilders.Wav.CreateMinimal (soundBytes: 4096), "data")),
		new ("wav.info", ".wav", () => PlantChunk (TestBuilders.Riff.AppendChunk (TestBuilders.Wav.CreateMinimal (soundBytes: 4096), TestBuilders.Riff.Chunk ("LIST", TestBuilders.Riff.InfoData (("INAM", "Title")))), "data")),
		new ("wav.id3v23", ".wav", () => PlantChunk (TestBuilders.Riff.AppendChunk (TestBuilders.Wav.CreateMinimal (soundBytes: 4096), TestBuilders.Riff.Chunk ("id3 ", Id3v2Title (3))), "data")),
		new ("aif", ".aif", () => PlantChunk (TestBuilders.Aiff.CreateMinimal (soundBytes: 4096), "SSND", bigEndian: true)),
		new ("aif.id3", ".aif", () => PlantChunk (TestBuilders.Aiff.AppendChunk (TestBuilders.Aiff.CreateMinimal (soundBytes: 4096), TestBuilders.Aiff.Chunk ("ID3 ", Id3v2Title (4))), "SSND", bigEndian: true)),
		new ("avi", ".avi", () => PlantChunk (new AviTestBuilder ().Build (), "01wb")),
		// DSD
		new ("dsf", ".dsf", () => PlantFill (TestBuilders.Dsf.CreateWithMetadata (title: "Title", artist: "Artist"), 0x69)),
		new ("dsf.bare", ".dsf", () => PlantFill (TestBuilders.Dsf.CreateMinimal (), 0x69)),
		new ("dff", ".dff", () => PlantFill (Dff (), 0x69)),
		new ("dff.bare", ".dff", () => PlantFill (TestBuilders.Dff.CreateMinimal (), 0x69)),
		// Containers
		new ("m4a", ".m4a", () => GrowMdat (TestBuilders.Mp4.CreateWithMetadata (title: "Title", artist: "Artist"))),
		new ("m4a.bare", ".m4a", () => GrowMdat (TestBuilders.Mp4.CreateWithoutIlst ())),
		// A title and an item the library does not map (©url, UTF-8), which a whole-tag assignment keeps.
		new ("m4a.unmapped", ".m4a", () => GrowMdat (TestBuilders.Mp4.CreateWithIlstAtoms (
			TestBuilders.Mp4.CreateIlstChild ("©nam", 1, "Title"u8.ToArray ()),
			TestBuilders.Mp4.CreateIlstChild ("©url", 1, "http://example.com"u8.ToArray ())))),
		new ("mkv", ".mkv", MatroskaWithTitle),
		new ("mkv.bare", ".mkv", Matroska),
		new ("mkv.picture", ".mkv", MatroskaWithCover),
		// Every real WMA header holds a Header Extension Object, which ASF §3.4 makes mandatory; ffmpeg writes an empty
		// 46-byte one, so these do too (#308).
		new ("wma", ".wma", () => ExtendDataObject (AsfTestBuilder.CreateMinimalWma (title: "Title", headerExtension: true))),
		new ("wma.bare", ".wma", () => ExtendDataObject (AsfTestBuilder.CreateMinimalWma (headerExtension: true))),
		new ("aa", ".aa", () => AudibleTestBuilder.Create (audio: AudibleAudio ())),
		new ("aa.bare", ".aa", () => AudibleTestBuilder.Create ([], AudibleAudio ())),
		// Still images, each with bytes after the headers a save must keep.
		// The pixels (a first IDAT) are the payload; prVt is an unknown chunk a Clear removes.
		new ("png", ".png", () => ImageTestBuilder.Png (ImageTestBuilder.Text ("Comment", "Old"), ImageTestBuilder.PngChunk ("prVt", SpanSaveKit.Sound (128)), ImageTestBuilder.PngChunk ("IDAT", SpanSaveKit.Sound (256)))),
		new ("gif", ".gif", () => PlantFill (Nesting.Concat (ImageTestBuilder.GifScreen (1, 1, flags: 0), ImageTestBuilder.GifComment ("Old"), ImageTestBuilder.GifImage (512), [0x3B]), 0)),
		new ("jpg", ".jpg", Jpeg),
		new ("bmp", ".bmp", Bmp),
		new ("pcx", ".pcx", () => [.. ImageTestBuilder.Pcx (0, 0, 7, 7, planes: 1), .. SpanSaveKit.Sound (128)]),
		new ("pgm", ".pgm", () => [.. "P5\n8 8\n255\n"u8.ToArray (), .. SpanSaveKit.Sound (64), .. SpanSaveKit.Sound (96)]),
		new ("tif", ".tif", () => [.. ImageTestBuilder.TiffImage (2, 3), .. new byte[64], .. SpanSaveKit.Sound (96)]),
		new ("dng", ".dng", () => [.. ImageTestBuilder.TiffImage (2, 3, dng: true), .. new byte[64], .. SpanSaveKit.Sound (96)]),
		new ("svg", ".svg", () => [.. Encoding.UTF8.GetBytes (
			"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"2\" height=\"3\"><rect width=\"2\" height=\"3\" fill=\"#123456\"/>" +
			"<desc>a description long enough to run past the mutated span of the file</desc></svg>"), .. SpanSaveKit.Sound (SavedOutput.MinimumRun)]),
		// Header pages only, no audio page: the stream's last page is a header page, flagged EOS (RFC 3533 6). Last, so
		// the rows of the fixtures before them keep their places in each contract's rotation. #299.
		new ("ogg.headers", ".ogg", () => TestBuilders.Ogg.CreateMinimalFile ()),
		new ("oga.headers", ".oga", () => TestBuilders.OggFlac.CreateMinimal ()),
		// AIFF-C ima4, whose COMM counts packets (#332): the chunks ffmpeg's adpcm_ima_qt writes, in its order, with the
		// FVER chunk an AIFF-C form must have.
		new ("aifc.ima4", ".aif", () => PlantChunk (TestBuilders.Aiff.Form ("AIFC",
			TestBuilders.Aiff.FormatVersionChunk (),
			TestBuilders.Aiff.AifcCommChunk (2, 64, 4, 44100, "ima4", ""), TestBuilders.Aiff.SsndChunk (64 * 34 * 2)), "SSND", bigEndian: true)),
		// A compressed WAV timed by its fact chunk (#331): IMA ADPCM, then 20 MPEG frames of 417 bytes and 1152 samples,
		// with the byte rate of 0 and the block align of 1152 ffmpeg writes for MP3. The sound pattern lies in the unused
		// end of the last frame.
		new ("wav.fact", ".wav", () => PlantChunk (CompressedWav (TestBuilders.Wav.CompressedFmtPayload (0x11, 1, 44100, 22125, 1024, 4, 2041), 60417, new byte[30720]), "data")),
		new ("wav.fact.nobyterate", ".wav", () => PlantChunk (CompressedWav (TestBuilders.Wav.Mp3FmtPayload (2, 44100, 0, 1152, 417), 20 * 1152, AacTestBuilder.Mp3Frames (20)), "data")),
		// An ID3v2.3 tag as other taggers write it (#346): a title in UTF-16 with a byte order mark, and the date as
		// TYER and TDAT (ID3v2.3.0 §4.2.1).
		new ("mp3.v23.other", ".mp3", () => [.. Id3v2 (3,
			TestBuilders.Id3v2.CreateTextFrame ("TIT2", "Title", 3, TextEncodingType.Utf16WithBom),
			TestBuilders.Id3v2.CreateTextFrame ("TPE1", "Artist", 3),
			TestBuilders.Id3v2.CreateTextFrame ("TYER", "2019", 3),
			TestBuilders.Id3v2.CreateTextFrame ("TDAT", "0605", 3)), .. AacTestBuilder.Mp3Frames (100)]),
		// The layout ffmpeg's -movflags +faststart writes, the moov before the mdat, with sample tables that name the
		// media (#346): a save that changes the moov's length moves the mdat, and each stco entry with it (ISO/IEC
		// 14496-12 §8.7.5).
		new ("m4a.faststart", ".m4a", FastStartM4a),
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
	public static byte[] Edited (string extension, Func<byte[]> build, Action<IMediaFile> edit, List<string>? outputProblems = null)
	{
		var (result, bytes) = new ContractFixture ("edited", extension, build).SaveElsewhere (edit, outputProblems);
		if (!result.IsSuccess)
			Assert.Fail ($"building a {extension} fixture: {result.Error}");
		return bytes!;
	}

	static List<ContractFixture> FindCorpus () =>
		FilesUnder ((Environment.GetEnvironmentVariable (Corpus.Variable) ?? "").Split (Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries), CorpusSkipped);

	/// <summary>The corpus media files left out of <see cref="FromCorpus"/>, each with why: too large, or not read.</summary>
	public static List<string> CorpusSkipped { get; } = [];

	/// <summary>
	/// A fixture for every media file the library reads under <paramref name="roots"/> (files or directories), up to
	/// <paramref name="maxBytes"/> (<see cref="CorpusMaxBytes"/> when omitted; no size limit when null), named
	/// <c>corpus:</c> and its path under its root. Two roots that share a path each gain a prefix from the root, so the
	/// names stay distinct (<see cref="CorpusNames"/>).
	/// </summary>
	public static List<ContractFixture> FilesUnder (IEnumerable<string> roots, List<string>? skipped = null, long? maxBytes = CorpusMaxBytes)
	{
		var pending = new List<(string Root, string Path, string Extension)> ();
		foreach (var root in roots) {
			IEnumerable<string> paths = File.Exists (root) ? [root]
				: Directory.Exists (root) ? Directory.EnumerateFiles (root, "*", SearchOption.AllDirectories).Order (StringComparer.Ordinal)
				: [];
			foreach (var path in paths) {
				var extension = Path.GetExtension (path).ToLowerInvariant ();
				// Every extension MediaFile recognises (shared via tools/Shared/MediaExtensions.cs).
				if (!MediaExtensions.All.Contains (extension))
					continue;
				if (maxBytes is long limit && new FileInfo (path).Length > limit) {
					skipped?.Add (path + ": over " + limit + " bytes");
					continue;
				}

				pending.Add ((root, path, extension));
			}
		}

		var names = CorpusNames.Paths (pending.Select (item => (item.Root, item.Path)).ToList ());
		var found = new List<ContractFixture> ();
		var seen = new HashSet<string> (StringComparer.Ordinal);
		for (var i = 0; i < pending.Count; i++) {
			if (!seen.Add (names[i]))
				continue;
			var (_, path, extension) = pending[i];
			var fixture = new ContractFixture (ContractTestMethodAttribute.CorpusPrefix + names[i], extension, () => File.ReadAllBytes (path), fromCorpus: true);
			if (fixture.FileType is not null)
				found.Add (fixture);
			else
				skipped?.Add (path + ": does not read");
		}

		return found;
	}

	// An audio packet (its first byte even: not a Vorbis header packet) of sound, on a last page with a granule.
	static byte[] WithAudio (byte[] headerPages) =>
		TestBuilders.Ogg.AppendAudioPage (headerPages, [0, .. SpanSaveKit.Sound (255)], 4096);

	// An Opus packet whose TOC byte 0 is one 10 ms SILK frame, 480 samples (RFC 6716 §3.1), after the minimal file's
	// audio page at granule 480000: the page's granule is the samples decoded by its end (RFC 7845 §4).
	static byte[] WithOpusAudio (byte[] headerPages) =>
		TestBuilders.Ogg.AppendAudioPage (headerPages, [0, .. SpanSaveKit.Sound (255)], 480_000 + 480);

	// An Ogg FLAC audio packet opens with a FLAC frame's sync code (FLAC format, FRAME_HEADER), so the header walk ends.
	static byte[] WithFlacAudio (byte[] headerPages) =>
		TestBuilders.Ogg.AppendAudioPage (headerPages, [0xFF, 0xF8, .. SpanSaveKit.Sound (254)], 4096);

	// An ID3v2 tag of one Latin-1 TIT2 frame, laid out here and not by the library's writer.
	static byte[] Id3v2Title (byte version) => Id3v2 (version, TestBuilders.Id3v2.CreateTextFrame ("TIT2", "Title", version));

	// An ID3v2 tag of frames and 1,024 bytes of padding (ID3v2.4.0 structure §3.3), the padding a save by the library
	// leaves, so a no-edit save has nothing to lay out again.
	static byte[] Id3v2 (byte version, params byte[][] frames)
	{
		var body = Nesting.Concat (frames);
		return TestBuilders.Id3v2.CreateTagWithBody (version, body.Length + 1024, body, 0);
	}

	// A layout fixture: the sound is the Kit's byte pattern, filler that is not AAC, so only the boxes are to be
	// relied on. An ftyp, a moov of one AAC track and an iTunes title, then an mdat of 256 bytes: four samples of 1024
	// ticks at 44100 Hz (stts) and 64 bytes each (stsz), two to a chunk (stsc), the chunks at the mdat's first and
	// 129th byte (stco). The esds names AAC-LC at 44.1 kHz in stereo (ISO/IEC 14496-3 §1.6.2.1: object type 2,
	// frequency index 4, channel configuration 2, which is 0x1210) and the bitrate the tables give: 256 bytes in
	// 4096/44100 s is 22050 bit/s.
	static byte[] FastStartM4a ()
	{
		var ftyp = TestBuilders.Mp4.CreateFtyp ("M4A ", 0, "M4A ", "mp42", "isom");
		byte[] Moov (uint firstChunk) => TestBuilders.Mp4.CreateContainerBox ("moov",
			TestBuilders.Mp4.CreateMvhd (4096, 44100),
			Mp4LayoutBuilder.Track (1, "soun", 44100, 4096, 4096,
				TestBuilders.Mp4.CreateAudioSampleEntry ("mp4a", 44100, 2, TestBuilders.Mp4.CreateAacEsds (22050, 22050, 0x1210)),
				[
					TestBuilders.Mp4.CreateTimeToSampleBox ((4, 1024)),
					TestBuilders.Mp4.CreateSampleToChunkRunsBox ((1, 2, 1)),
					TestBuilders.Mp4.CreateSampleSizeBox (0, 64, 64, 64, 64),
					TestBuilders.Mp4.CreateChunkOffsetBox (firstChunk, firstChunk + 128),
				]),
			TestBuilders.Mp4.CreateUdtaBox (TestBuilders.Mp4.CreateBox ("ilst", TestBuilders.Mp4.CreateIlstChild ("©nam", 1, "Title"u8.ToArray ()))));

		// The first chunk starts after the ftyp, the moov and the mdat's 8-byte header.
		var first = (uint)(ftyp.Length + Moov (0).Length + 8);
		return [.. ftyp, .. Moov (first), .. TestBuilders.Mp4.CreateBox ("mdat", SpanSaveKit.Sound (256))];
	}

	static byte[] CompressedWav (byte[] fmt, uint samples, byte[] data) =>
		TestBuilders.Riff.Form ("WAVE",
			TestBuilders.Riff.Chunk ("fmt ", fmt),
			TestBuilders.Riff.Chunk ("fact", TestBuilders.Wav.FactPayload (samples)),
			TestBuilders.Riff.Chunk ("data", data));

	static byte[] ProgramStream () =>
		MpegPsTestBuilder.ProgramStream (new MpegPsTestBuilder.Options { VideoFrames = 1, AudioFrames = 0, AudioKind = MpegPsTestBuilder.Audio.None });

	// An EBML header and a Segment with an Info element and no Tags (RFC 9559 §5.1).
	static byte[] Matroska () => Nesting.Concat (
		TestBuilders.Matroska.EbmlHeader (sizeWidth: 8),
		Nesting.EbmlElement (MatroskaIds.Segment, Nesting.EbmlElement (MatroskaIds.Info, Nesting.EbmlElement (0x2AD7B1, [0x0F, 0x42, 0x40]))));

	// The same with a title and a Cluster holding a block of sound, so a save has a payload to carry. The title is a
	// Tags element between the Info and the Cluster: one Tag whose Targets name level 30, a track, and a SimpleTag of
	// the TagName TITLE and its TagString (RFC 9559 §5.1.8; the Matroska tag specification's TITLE), laid out here
	// and not by the library's writer.
	static byte[] MatroskaWithTitle () => Nesting.Concat (
		TestBuilders.Matroska.EbmlHeader (sizeWidth: 8),
		Nesting.EbmlElement (MatroskaIds.Segment, Nesting.Concat (
			Nesting.EbmlElement (MatroskaIds.Info, Nesting.EbmlElement (0x2AD7B1, [0x0F, 0x42, 0x40])),
			TestBuilders.Matroska.TagsElement (TestBuilders.Matroska.TagElement (30, TestBuilders.Matroska.SimpleTag ("TITLE", "Title"))),
			Nesting.EbmlElement (0x1F43B675, Nesting.EbmlElement (0xA3, SpanSaveKit.Sound (256))))));

	// The same with a JPEG cover attachment whose FileUID is fixed, so the fixture's bytes are the same on every run
	// (RFC 9559 §5.1.6: Attachments, AttachedFile, FileName, FileMediaType, FileData, FileUID).
	static byte[] MatroskaWithCover () => Nesting.Concat (
		TestBuilders.Matroska.EbmlHeader (sizeWidth: 8),
		Nesting.EbmlElement (MatroskaIds.Segment, Nesting.Concat (
			Nesting.EbmlElement (MatroskaIds.Info, Nesting.EbmlElement (0x2AD7B1, [0x0F, 0x42, 0x40])),
			Nesting.EbmlElement (0x1941A469, Nesting.EbmlElement (0x61A7, Nesting.Concat (
				Nesting.EbmlElement (0x466E, "cover.jpg"u8),
				Nesting.EbmlElement (0x4660, "image/jpeg"u8),
				Nesting.EbmlElement (0x465C, Edit.Jpeg),
				Nesting.EbmlElement (0x46AE, [0x80, 0, 0, 0, 0, 0, 0, 1])))),
			Nesting.EbmlElement (0x1F43B675, Nesting.EbmlElement (0xA3, SpanSaveKit.Sound (256))))));

	// A DFF file with an ID3v2.4 tag of one UTF-8 TIT2 frame in an "ID3 " chunk after the sound, the last chunk of the
	// FRM8 container (DSDIFF 1.5 §3.2: every chunk is an ID, a 64-bit size and its data), laid out here and not by the
	// library's writer.
	static byte[] Dff ()
	{
		var file = TestBuilders.Dff.CreateMinimal ();
		var tag = Id3v2 (4, TestBuilders.Id3v2.CreateTextFrame ("TIT2", "Title", 4, TextEncodingType.Utf8));
		return TestBuilders.Dff.Insert (file, file.Length, TestBuilders.Dff.Chunk ("ID3 ", tag));
	}

	static byte[] Jpeg () => Nesting.Concat (
		[0xFF, 0xD8],
		ImageTestBuilder.JpegSegment (0xFE, "Old"u8.ToArray ()),
		ImageTestBuilder.JpegSegment (0xC0, [0x08, 0x00, 0x01, 0x00, 0x01, 0x01, 0x01, 0x11, 0x00]),
		ImageTestBuilder.JpegSegment (0xDA, [0x01, 0x01, 0x00, 0x00, 0x3F, 0x00]),
		// Replace 0xFF so entropy-coded scan data contains no unstuffed JPEG markers.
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

	// The sound pattern, written over the last bytes of a chunk a save copies. The size field stays as it was.
	static byte[] PlantChunk (byte[] file, string id, bool bigEndian = false)
	{
		var mark = Encoding.Latin1.GetBytes (id);
		var sound = SpanSaveKit.Sound (SavedOutput.MinimumRun);
		for (var at = 0; at + 8 + sound.Length <= file.Length; at++) {
			if (!file.AsSpan (at, 4).SequenceEqual (mark))
				continue;
			var size = bigEndian
				? BinaryPrimitives.ReadInt32BigEndian (file.AsSpan (at + 4))
				: BinaryPrimitives.ReadInt32LittleEndian (file.AsSpan (at + 4));
			if (size < sound.Length || at + 8 + size > file.Length)
				continue;
			sound.CopyTo (file.AsSpan (at + 8 + size - sound.Length));
			return file;
		}

		throw new InvalidOperationException ($"no {id} chunk long enough to hold a payload");
	}

	// A run of one fill byte (DSD silence, a GIF image sub-block) is media, so the pattern replaces the first such run.
	static byte[] PlantFill (byte[] file, byte fill)
	{
		var sound = SpanSaveKit.Sound (SavedOutput.MinimumRun);
		var run = 0;
		for (var i = 0; i < file.Length; i++) {
			run = file[i] == fill ? run + 1 : 0;
			if (run < sound.Length)
				continue;
			sound.CopyTo (file.AsSpan (i + 1 - sound.Length));
			return file;
		}

		throw new InvalidOperationException ($"no run of {fill:X2} long enough to hold a payload");
	}

	// The sample bytes are the mdat payload. A four-byte mdat grows so the run fits, and its size field follows.
	static byte[] GrowMdat (byte[] file)
	{
		var sound = SpanSaveKit.Sound (SavedOutput.MinimumRun);
		var at = file.AsSpan ().LastIndexOf ("mdat"u8);
		if (at < 4)
			throw new InvalidOperationException ("no mdat");
		var size = BinaryPrimitives.ReadInt32BigEndian (file.AsSpan (at - 4));
		var payloadAt = at + 4;
		var payloadLength = size - 8;
		if (payloadLength < 0 || payloadAt + payloadLength > file.Length)
			throw new InvalidOperationException ("mdat does not fit");
		if (payloadLength >= sound.Length) {
			sound.CopyTo (file.AsSpan (payloadAt + payloadLength - sound.Length));
			return file;
		}

		var grown = new byte[file.Length - payloadLength + sound.Length];
		file.AsSpan (0, payloadAt).CopyTo (grown);
		sound.CopyTo (grown.AsSpan (payloadAt));
		file.AsSpan (payloadAt + payloadLength).CopyTo (grown.AsSpan (payloadAt + sound.Length));
		BinaryPrimitives.WriteInt32BigEndian (grown.AsSpan (at - 4), 8 + sound.Length);
		return grown;
	}

	// Every byte after the header is the data object. The pattern is more of it, and the object's size counts the extra.
	static byte[] ExtendDataObject (byte[] file)
	{
		var sound = SpanSaveKit.Sound (SavedOutput.MinimumRun);
		var headerSize = (int)BinaryPrimitives.ReadUInt64LittleEndian (file.AsSpan (16));
		var grown = new byte[file.Length + sound.Length];
		file.CopyTo (grown, 0);
		sound.CopyTo (grown.AsSpan (file.Length));
		var dataSize = BinaryPrimitives.ReadUInt64LittleEndian (grown.AsSpan (headerSize + 16));
		BinaryPrimitives.WriteUInt64LittleEndian (grown.AsSpan (headerSize + 16), dataSize + (ulong)sound.Length);
		return AsfTestBuilder.WithFileSize (grown);
	}

	static byte[] AudibleAudio ()
	{
		var audio = AudibleTestBuilder.Audio (8500);
		SpanSaveKit.Sound (SavedOutput.MinimumRun).CopyTo (audio.AsSpan (audio.Length - SavedOutput.MinimumRun));
		return audio;
	}
}
