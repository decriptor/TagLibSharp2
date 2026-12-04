# TagLibSharp2

A modern .NET library for reading and writing metadata in media files.

[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](https://opensource.org/licenses/MIT)

## When to Use TagLibSharp2

**Choose TagLibSharp2 if you need:**
- MIT license (TagLib# is LGPL)
- Async I/O for high-throughput scenarios
- Modern .NET features (nullable types, `Span<T>`)
- Result-based error handling (no exceptions)

**Choose TagLib# if you need:**
- A battle-tested library used in production for years

See the [Migration Guide](docs/MIGRATION-FROM-TAGLIB.md) for detailed comparison.

## Features

- **Modern .NET**: Built for .NET 8+ with nullable reference types, `Span<T>`, and async support
- **MIT License**: Permissive licensing for all use cases
- **Performance-First**: Zero-allocation parsing with `Span<T>` and `ArrayPool<T>`
- **Multi-Target**: Supports .NET Standard 2.0/2.1, .NET 8.0, and .NET 10.0
- **Format Support**:
  - Audio: MP3 (ID3v1, ID3v1.1, ID3v2.2 read and saved as ID3v2.3, ID3v2.3, ID3v2.4), FLAC, Ogg Vorbis, Ogg Opus, Ogg FLAC, WAV (RIFF INFO/ID3v2), AIFF (ID3v2), MP4/M4A (AAC/ALAC, including a video track's coded width and height, codec, and rotation), raw AAC (ADTS/ADIF, ID3v2/APEv2/ID3v1), ASF/WMA, DSF (DSD), DFF (DSDIFF), WavPack, Monkey's Audio (.ape), Musepack. A tagless MP3, raw AAC, DSF, DFF, WAV, AIFF, FLAC, WavPack, Monkey's Audio, Musepack, or MP4 file still has a tag view (`IMediaFile.Tag`): reading it does not write a tag, the first assignment creates the format's tag (ID3v2 in MP3, AAC, DSF, DFF, WAV and AIFF; a Vorbis comment in FLAC; APEv2; an MP4 `ilst`), and an assignment that leaves that tag empty removes it again, so a save then writes no empty tag
  - Matroska/WebM (`.mkv`, `.mka`, `.mks`, `.mk3d`, `.webm`): tags (including `SORT_WITH` sort names for title, artist, album, album artist, and composer), chapters (editions and nested chapter atoms), duration, audio and video properties, tracks, and pictures. The album is read from a `TITLE` whose target type is set to 50, else from the `ALBUM` tag ffmpeg writes; a `TITLE` in a Tag with no target type is the title, as ffprobe, exiftool and MediaInfo show it, not the album. Setting the album never changes the title this library reads, and never makes ffprobe or MediaInfo show the album as the title. A file with a `TITLE` at target 50 has it updated, with any `ALBUM` beside it; when the track has no title of its own, the title it showed is first kept as `TITLE` at target 30. Any other file gets an `ALBUM` tag at target 50, which ffprobe, MediaInfo and ExifTool report as the album, and no `TITLE`. On a file ffmpeg wrote, album artists that would otherwise replace the track's artist are written as `ALBUM_ARTIST`. Tag values, chapters, pictures, and each track's enabled flag can be saved. A disabled track is not picked as the main audio or video track. Pictures are image attachments: a new front cover is written as `cover.jpg` or `cover.png` (another image type keeps its own extension, such as `cover.gif`), and fonts and other attachments are kept. WebM has no attachments, so a save that would add a picture to a WebM file fails. A read models at most 65,536 Tags and SimpleTags, and 65,536 elements inside `Chapters` (about 9,300 chapters with a title, since each chapter's UID, times and display are elements too), and keeps the rest as their bytes; a save that would write one past those limits fails and leaves the file as it was.
  - MPEG program streams (`.mpg`, `.mpeg`, `.mpe`, `.vob`) and MPEG video elementary streams (`.mpv`, `.m1v`, `.m2v`): duration, MPEG-1/MPEG-2 video properties, and the first audio stream (MPEG audio, AC-3, LPCM). ID3v2 in front of the stream, an ID3v2.4 tag appended after it (the layout TagLib# writes), and ID3v1 are read and written in place; the stream bytes are not changed. A tagless stream still has a tag view: reading it does not write a tag, the first assignment creates an ID3v2 tag, and an assignment that leaves that tag empty removes it again.
  - Audible `.aa`: the text dictionary (title, author, narrator, dates, descriptions, and every other key by name), the cover image, and the duration. Dictionary edits can be saved; the encrypted audio, its DRM keys, and the cover are copied unchanged. Edited files have been checked with ffprobe, ffmpeg, and ExifTool, not with Audible's own apps, which may check a digest the file stores (the purpose of the `68ec733412b9` key is unknown). Keep a copy of the original, or save to a new path. Audible `.aax` is MPEG-4 and opens as MP4/M4A, with its audiobook atoms (narrator, short and parent titles, product IDs, release date) as named properties. Decryption is out of scope.
  - AVI (`.avi`, including OpenDML): RIFF INFO and `ID32` (ID3v2) tags, duration, video size, frame rate and FourCC, and the first audio stream. Tags are saved without changing the `movi` sample data; every `idx1` and OpenDML index stays valid. INFO text follows the RIFF `CSET` chunk: code pages 65001, 1252, 0 and 28591 are decoded, and with no `CSET` valid UTF-8 (what ffmpeg and TagLib# write) is read as UTF-8 and other text as Windows-1252. On save, a value you did not change keeps its exact bytes and the file keeps its `CSET`; changed values are written in the file's code page when they fit it (with no `CSET`, ASCII only), otherwise the list becomes UTF-8 with a `CSET` of code page 65001 before it, which ffprobe, TagLib# and exiftool read (mediainfo ignores `CSET`). When the list becomes UTF-8, untouched text in a declared code page that is decoded exactly (1252, 28591, 0) is rewritten as the same text in UTF-8, and untouched text holding a byte its declared code page leaves undefined (0x81, 0x8D, 0x8F, 0x90, 0x9D in 1252; 0x80-0x9F under code page 0) as the UTF-8 of the text read. With no `CSET` and Windows-1252 text in the list, or a `CSET` of a code page not decoded here (Shift-JIS, cp1251, ...), the list is written field by field instead, as WAV INFO is: untouched values keep their bytes, changed values are written as Windows-1252 when that reads back as the value and otherwise as UTF-8, and such a `CSET` is dropped. No value this library reads makes a save fail (#220). The new `CSET` keeps the old one's country, language and dialect codes. The five undefined 1252 code points are written as UTF-8, never as 1252 bytes. A path save copies the `movi` data in 64 KB pieces. When the new tags do not fit the space before `movi`, the data moves, and a file that would grow past 2 GiB is refused. `Render` and a save from a span build the file in one buffer.
  - Still images: JPEG, PNG, GIF, BMP, PCX, Netpbm (`.pbm`, `.pgm`, `.ppm`, `.pnm`), TIFF, DNG, and SVG open through `MediaFile.Read` or `StillImageFile.ReadFromFile` with width and height. PNG text, the GIF comment, and the JPEG COM marker and title can be edited. A JPEG title is stored in XMP `dc:title`, in a new XMP segment when the file has none, and is read from there, or from IFD0 `XPTitle` (0x9C9B) when the XMP has none. A set or a clear also removes every `XPTitle`, through the same plain-structure Exif edit as any other copy, so ExifTool, Exiv2, macOS ImageIO and TagLib# show the new title (measured), and Windows reads `dc:title` when no `XPTitle` is there (System.Title photo metadata policy). A set writes one `x-default` title and drops the other languages. A title whose XMP would not fit in one 64 KB segment is refused. IPTC `ObjectName` and Exif `ImageDescription` are not changed: after a clear, ImageIO shows an IPTC `ObjectName` as the title, and Windows falls back to `UserComment` or `ImageDescription`. A PNG edit also updates the XMP and Exif copies of the field. GPS, IPTC, and other Exif values are not read. TIFF, DNG, BMP, PCX, Netpbm, and SVG have dimensions and no text tag.

## Format Support Matrix

| Feature | MP3 | FLAC | Ogg Vorbis | Ogg Opus | Ogg FLAC | WAV | AIFF | MP4/M4A | ASF/WMA | DSF | DFF | WavPack | APE | MPC | AAC |
|---------|:---:|:----:|:----------:|:--------:|:--------:|:---:|:----:|:-------:|:-------:|:---:|:---:|:-------:|:---:|:---:|:---:|
| **Read metadata** | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ |
| **Write metadata** | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅⁸ | ✅ |
| **Audio properties** | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅¹⁰ |
| **Async I/O** | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ |
| **Album art** | ✅ | ✅ | ✅ | ✅ | ✅² | ✅¹ | ✅¹ | ✅ | ✅⁹ | ✅¹ | ✅¹ | ✅⁸ | ✅⁸ | ✅⁸ | ✅¹ |
| **ReplayGain** | ✅ | ✅ | ✅ | ✅⁴ | ✅² | ✅¹ | ✅¹ | ✅⁵ | ✅⁹ | ✅¹ | ✅¹ | ✅⁸ | ✅⁸ | ✅⁸ | ✅¹ |
| **MusicBrainz IDs** | ✅ | ✅ | ✅ | ✅ | ✅² | ✅¹ | ✅¹ | ✅ | ✅⁹ | ✅¹ | ✅¹ | ✅⁸ | ✅⁸ | ✅⁸ | ✅¹ |
| **Lyrics** | ✅ | ✅² | ✅² | ✅² | ✅² | ✅¹ | ✅¹ | ✅ | ✅⁹ | ✅¹ | ✅¹ | ✅⁸ | ✅⁸ | ✅⁸ | ✅¹ |
| **Chapters** | ✅ | — | — | — | — | — | — | ✅¹¹ | — | — | — | — | — | — | — |
| **Custom fields** | ✅ | ✅ | ✅ | ✅ | ✅² | ✅¹² | ✅¹ | ✅¹³ | ✅⁹ | ✅¹ | ✅¹ | ✅⁸ | ✅⁸ | ✅⁸ | ✅¹ |
| **Performer roles** | ✅ | ✅ | ✅ | ✅ | ✅² | ✅¹ | ✅¹ | — | ✅⁹ | ✅¹ | ✅¹ | ✅⁸ | ✅⁸ | ✅⁸ | ✅¹ |
| **BWF broadcast metadata** | — | — | — | — | — | ✅ | — | — | — | — | — | — | — | — | — |
| **Surround sound info** | — | — | — | — | — | ✅³ | — | ✅⁶ | — | ✅⁷ | ✅¹⁷ | — | — | — | — |
| **DSD sample rates** | — | — | — | — | — | — | — | — | — | ✅ | ✅ | — | — | — | — |

¹ Via embedded ID3v2 tag
² Via Vorbis Comment
³ Via WAVEFORMATEXTENSIBLE (channel mask, valid bits per sample)
⁴ Via R128 gain tags (RFC 7845)
⁵ Via iTunes ----:com.apple.iTunes:replaygain_* atoms
⁶ Via channel layout in stsd/esds
⁷ Via the channel type in the DSF fmt chunk (`DsfChannelType`). The enum misnames values 5 and 6 and has no name for 7 (5.1); see #260
⁸ Via APE tag
⁹ Via ASF Extended Content Description
¹⁰ From the ADTS frame headers or the ADIF header. HE-AAC reports the AAC core sample rate.
¹¹ Nero `chpl` box and QuickTime chapter track, read and write (`Mp4File.Chapters`)
¹² Via ID3v2 `TXXX`, and a RIFF INFO chunk for a four-character name. A file with both tags gets such a field in both (INFO holds one value); a file with only INFO stores only four-character names
¹³ Via ----:com.apple.iTunes freeform atoms

| Feature | Matroska/WebM | MPEG-PS | AVI | Audible .aa |
|---------|:-------------:|:-------:|:---:|:-----------:|
| **Read metadata** | ✅ | ✅ | ✅ | ✅ |
| **Write metadata** | ✅ | ✅¹ | ✅ | ✅ |
| **Audio properties** | ✅ | ✅ | ✅ | ✅ |
| **Video properties** | ✅ | ✅ | ✅ | — |
| **Async I/O** | ✅ | ✅ | ✅ | ✅ |
| **Album art** | ✅ | ✅¹ | ✅¹⁴ | Read |
| **ReplayGain** | ✅ | ✅¹ | ✅¹⁴ | — |
| **MusicBrainz IDs** | ✅ | ✅¹ | ✅¹⁴ | — |
| **Lyrics** | ✅ | ✅¹ | ✅¹⁴ | — |
| **Chapters** | ✅ | — | — | — |
| **Custom fields** | ✅ | ✅¹ | ✅¹⁵ | —¹⁶ |

¹⁴ Via the ID3v2 tag in an `ID32` chunk; RIFF INFO has no field for it
¹⁵ Via a four-character RIFF INFO chunk, and `TXXX` when the file has an `ID32` chunk
¹⁶ `AudibleTag.GetValue` and `SetValue` read and write any dictionary key
¹⁷ The channel count from the DSDIFF `CHNL` chunk; its channel IDs (the speaker layout) are not read

### Tag Format by Container

| Container | Native Tag | Alternative Tags | Priority |
|-----------|------------|------------------|----------|
| MP3 | ID3v2 | ID3v1 | ID3v2 preferred. An APEv2 tag is not read |
| FLAC | Vorbis Comment | — | Native only |
| Ogg Vorbis | Vorbis Comment | — | Native only |
| Ogg Opus | Vorbis Comment | — | Native only |
| Ogg FLAC | Vorbis Comment | — | Native only |
| WAV | RIFF INFO | ID3v2, bext (BWF) | ID3v2 preferred |
| AIFF | ID3 chunk | ANNO, COMT, NAME, AUTH, (c) (read) | ID3 preferred; edits write ID3 |
| MP4/M4A | iTunes atoms (ilst) | — | Native only. A `vide` track is video (ISO/IEC 14496-12); its sample entry is not read as audio |
| ASF/WMA | ASF Content Description | Extended Content Description | Native only |
| DSF | ID3v2 | — | Native only |
| DFF | ID3v2 | — | Native only |
| WavPack | APE tag | — | Native only |
| Monkey's Audio | APE tag | — | Native only |
| Musepack | APE tag | — | Native only |
| MPEG program stream / video elementary stream | — (ISO/IEC 11172-1 and 13818-1 define none) | ID3v2 (in front, or ID3v2.4 appended after the stream), ID3v1 (at the end) | ID3v2 preferred (an appended tag replaces a prepended one, ID3v2.4 §5) |
| AAC (ADTS/ADIF) | ID3v2 | APEv2, ID3v1 | ID3v2, then APEv2, then ID3v1 |
| Audible .aa | Audible dictionary (chunk 2) | — | Native only |
| Audible .aax | iTunes atoms (ilst) | — | Native only |
| AVI | RIFF INFO | ID3v2 (`ID32` chunk) | RIFF INFO preferred |

## Installation

```bash
dotnet add package TagLibSharp2
```

Or build from source:

```bash
git clone https://github.com/decriptor/TagLibSharp2.git
cd TagLibSharp2
dotnet build
```

## Quick Start

```csharp
using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Mpeg;
using TagLibSharp2.Xiph;
using TagLibSharp2.Ogg;
using TagLibSharp2.Riff;
using TagLibSharp2.Aiff;
using TagLibSharp2.Mp4;

// Auto-detect format using MediaFile factory
var result = MediaFile.Read("song.m4a");
if (result.IsSuccess)
{
    Console.WriteLine($"Format: {result.Format}");
    Console.WriteLine($"{result.Tag?.Title} by {result.Tag?.Artist}");
}

// Read MP3 tags (prefers ID3v2, falls back to ID3v1)
var mp3Result = Mp3File.ReadFromFile("song.mp3");
if (mp3Result.IsSuccess)
{
    var mp3 = mp3Result.File!;
    Console.WriteLine($"{mp3.Title} by {mp3.Artist}");

    // Modify and save back to song.mp3. A path save copies the audio in 64 KB pieces.
    mp3.Title = "New Title";
    mp3.SaveToFile();
}

// MP4/M4A files with iTunes metadata
var mp4Result = Mp4File.ReadFromFile("song.m4a");
if (mp4Result.IsSuccess)
{
    var mp4 = mp4Result.File!;
    Console.WriteLine($"{mp4.Title} - {mp4.Duration}");
    Console.WriteLine($"Codec: {mp4.AudioCodec}, {mp4.Properties.SampleRate}Hz");
}

// FLAC and Ogg Vorbis work the same way
var flac = FlacFile.ReadFromFile("song.flac").File;
var ogg = OggVorbisFile.ReadFromFile("song.ogg").File;

// Ogg Opus (RFC 7845) with R128 gain
var opusResult = OggOpusFile.ReadFromFile("song.opus");
var opus = opusResult.File;
Console.WriteLine($"Opus: {opus?.Properties.Duration}, output gain: {opus?.OutputGainDb} dB");

// WAV files support both RIFF INFO and ID3v2 tags
var wav = WavFile.ReadFromFile("song.wav").File!;
Console.WriteLine($"WAV: {wav.Title} - {wav.Properties.Duration}");

// AIFF files (read and write, includes audio properties)
var aiff = AiffFile.ReadFromFile("song.aiff").File!;
Console.WriteLine($"AIFF: {aiff.Properties?.SampleRate}Hz");
aiff.Id3v2Tag = new Id3v2Tag { Title = "Updated Title" };
aiff.SaveToFile("song.aiff");

// Custom fields on any tag (Vorbis field, APE item, TXXX, MP4 freeform, ASF attribute, Matroska SimpleTag)
var tagged = MediaFile.Read("song.flac").Tag!;
tagged.SetCustomField("MY_APP_DATA", "first", "second");
IReadOnlyList<string> custom = tagged.GetCustomField("MY_APP_DATA");

// Skip embedded pictures when scanning a library (a file read this way cannot be saved)
var scan = MediaFile.Read("song.flac", new MediaReadOptions { SkipPictures = true });

// Async support for high-throughput scenarios
var asyncResult = await Mp4File.ReadFromFileAsync("song.m4a");
```

See the [examples](examples/) directory for more comprehensive usage patterns.

## Building

```bash
git clone https://github.com/decriptor/TagLibSharp2.git
cd TagLibSharp2
dotnet build
dotnet test
```

## Project Status

This is a clean-room rewrite of media tagging functionality, designed from specifications rather than existing implementations.

### Phase 1: Core Infrastructure ✅
- [x] BinaryData (immutable binary data with Span<T> support)
- [x] BinaryDataBuilder (mutable builder with ArrayPool integration)
- [x] Multi-framework polyfills (netstandard2.0 through net10.0)
- [x] Tag and Picture abstract base classes
- [x] TagReadResult for error handling

### Phase 2: ID3 Support ✅
- [x] ID3v1 and ID3v1.1 reading and writing (id3.org). ID3v1.1 is the track number in the last two comment bytes when byte 28 is 0
- [x] ID3v2.2 reading (id3.org). Three-character frame IDs are mapped onto their ID3v2.3 names (`TT2` to `TIT2`, `TYE` to `TYER`, `PIC` to `APIC` with its image format turned into a MIME type). A save writes the tag as ID3v2.3 with every frame that was read. A frame with no ID3v2.3 name (`CRM`, experimental IDs) and `LNK`, whose body differs in v2.3, are skipped; a frame this library does not read (such as `MCI` and `CNT`) is written back under its ID3v2.3 name. In every version, a frame this library does not read, or cannot parse, is written back as it was stored, flags included, when the tag is saved in the version it was read in. `Version` reports 2 until the saved file is read again
- [x] ID3v2.3 and ID3v2.4 reading and writing (id3.org). A new tag is v2.4 unless `Id3v2Version.V23` is passed. v2.3 frame sizes are big-endian and the year is `TYER`; v2.4 sizes are syncsafe, text may be UTF-8, and the year is `TDRC`. A header whose major version is not 2, 3, or 4 is rejected
- [x] Text lists split on NUL only (ID3v2.4 frames §4.2), in every version. A slash is part of the value, so `AC/DC` stays one performer. ID3v2.3's TPE1 text says `/` separates artists; that rule is not applied. `"(17)"` is still the ID3v1 genre Rock. Track and disc numbers still use `n/m`
- [x] Text frames (TIT2, TPE1, TALB, TYER, TDRC, TCON, TRCK, TPE2, TPOS, TCOM, TBPM, TENC, TSSE, TIT1, TIT3, TPE4, TKEY, TMOO, TMED, TLAN)
- [x] Involved people frames (TIPL, TMCL, IPLS) for musician credits
- [x] Picture frames (APIC) with multiple picture types
- [x] Syncsafe integer handling, multiple text encodings
- [x] Extended header support

### Phase 3: Xiph Formats ✅
- [x] Vorbis Comments (xiph.org specification)
- [x] FLAC metadata blocks (xiph.org specification)
  - [x] StreamInfo, VorbisComment, Picture block support
- [x] Ogg container support with CRC validation

### Phase 4: I/O Abstraction ✅
- [x] File system abstraction for testability
- [x] Async file I/O support with cancellation
- [x] Extended metadata: Composer, BPM, AlbumArtist, DiscNumber

### Phase 5: File Writing & Media Properties ✅
- [x] FLAC file write operations with atomic saves
- [x] Media properties (duration, bitrate, sample rate, channels)
- [x] ID3v2 Comment (COMM) frame support

### Phase 6: Extended Metadata & High-Level APIs ✅
- [x] ID3v2 TXXX (user-defined text) frames for custom metadata
- [x] ReplayGain tag support (ID3v2 and Vorbis Comments)
- [x] MusicBrainz ID support (ID3v2 and Vorbis Comments)
- [x] Mp3File high-level API for unified ID3v1/ID3v2 access
- [x] Ogg Vorbis file write operations
- [x] Lyrics (USLT frame) with multi-language support
- [x] UFID (Unique File Identifier) for MusicBrainz Recording IDs
- [x] Extended properties: Conductor, Copyright, Compilation, TotalTracks/TotalDiscs, PerformersRole
- [x] Encoding metadata: EncodedBy, EncoderSettings
- [x] Track info: Grouping, Subtitle, Remixer, InitialKey, Mood, Language
- [x] Release data: MediaType, Barcode, CatalogNumber
- [x] Sort fields: ComposerSort
- [x] Tagging metadata: DateTagged, Description, AmazonId
- [x] Extended MusicBrainz: WorkId, DiscId, ReleaseStatus, ReleaseType, ReleaseCountry
- [x] TagTypes flags enum for tag format identification
- [x] Array properties: Performers[], AlbumArtists[], Composers[], Genres[]
- [x] IPicture interface and Pictures[] property on base Tag class

### Phase 7: RIFF/WAV Support ✅
- [x] RIFF container parsing with chunk navigation
- [x] WAV format chunk (fmt) for audio properties
- [x] RIFF INFO tags (INAM, IART, IPRD, etc.)
- [x] ID3v2 chunk support in WAV files
- [x] WAV file write operations

### Phase 8: AIFF Support ✅
- [x] FORM container parsing (IFF-style, big-endian)
- [x] COMM chunk with 80-bit extended float sample rate
- [x] SSND chunk detection
- [x] ID3 chunk support for metadata
- [x] AIFC (compressed) format detection
- [x] ExtendedFloat utility for 80-bit IEEE 754
- [x] AIFF file write operations with ID3v2 support

### Phase 9: Stability & Preservation ✅
- [x] FLAC metadata block preservation (SEEKTABLE, APPLICATION blocks)
- [x] WAV chunk preservation (fact, cue, smpl and other chunks)
- [x] All formats preserve unknown/unrecognized data during round-trip

### Phase 10: Ogg Opus ✅
- [x] OpusHead packet parsing (RFC 7845)
- [x] R128 gain tags (output gain, album gain, track gain)
- [x] Multi-stream support (mapping families 0, 1, 255)
- [x] Stream/coupled count validation per RFC 7845

### Phase 11: MP4/M4A ✅
- [x] ISO 14496-12 box parsing (ftyp, moov, mdat, etc.)
- [x] iTunes-style metadata atoms (ilst with ©nam, ©ART, etc.)
- [x] AAC audio properties via esds parsing
- [x] Video track width, height, and codec from a visual sample entry (ISO/IEC 14496-12), including when the handler is not `vide`. Width and height are the coded size, as ffprobe and mediainfo report it: the track matrix is not applied but returned as `VideoProperties.Rotation` (clockwise degrees; 0 for a matrix that mirrors or skews), and the pixel aspect ratio is not applied. An `mp4v` entry's codec is named from its `esds` object type (MPEG-4, MPEG-1 and MPEG-2 video, JPEG, PNG). A track another track names as chapters (`tref`/`chap`), such as Apple's chapter images, is not the video. That entry is not parsed as audio
- [x] ALAC audio properties via alac magic cookie
- [x] Album art (`covr`) with JPEG/PNG detection. The data type is the image format. QuickTime has no field for a picture role, so a role other than front cover is kept by a private convention: the data atom's locale holds the role one higher than the ID3 picture type in its top byte, a country byte no real locale uses. `Other` round-trips, and a locale of zero (or any real one) reads as front cover. AVFoundation, QuickLook, ffprobe, ExifTool and MediaInfo still show the image as a normal cover
- [x] MusicBrainz IDs and ReplayGain via freeform atoms
- [x] Atomic file writing with mdat relocation
- [x] Chapters: Nero `chpl` and QuickTime chapter text track (`tref`/`chap`), read and write
- [x] MediaFile factory integration for format auto-detection

### Phase 12: DSF & APE Tags ✅
- [x] DSF (DSD Stream File) format for high-resolution DSD audio
  - [x] DSD64/128/256/512 sample rate detection
  - [x] DSD/fmt/data chunk parsing
  - [x] ID3v2 metadata support at end of file
  - [x] Channel type detection (Mono, Stereo, 5.1 surround)
- [x] APE Tag v2 support for tagging flexibility
  - [x] Text, Binary, and External item types
  - [x] Full read/write round-trip support
  - [x] Standard and extended metadata mappings

### Phase 13: Extended Format Support ✅
- [x] DFF (DSDIFF) format for high-resolution DSD audio
  - [x] FRM8/DSD chunk parsing
  - [x] DSD64/128/256/512/1024 sample rate detection
  - [x] ID3v2 metadata at end of file
  - [x] Channel type detection
- [x] Ogg FLAC format
  - [x] Ogg container with FLAC stream parsing
  - [x] STREAMINFO extraction (sample rate, channels, bits per sample)
  - [x] Vorbis Comment support with full read/write
- [x] WavPack (.wv) format
  - [x] Block header parsing with flags
  - [x] Sample rate table lookup (15 standard rates)
  - [x] APE tag support for metadata
- [x] Monkey's Audio (.ape) format
  - [x] Both old (≤3.97) and new (≥3.98) format versions
  - [x] STREAMINFO extraction
  - [x] APE tag support for metadata
- [x] ASF/WMA format
  - [x] Header Object parsing with child objects
  - [x] Content Description (Title, Artist, Copyright)
  - [x] Extended Content Description (Album, Year, Genre, Track, etc.)
  - [x] Stream Properties for audio properties (bitrate, sample rate, channels)
  - [x] File Properties for duration
  - [x] Full read/write support with atomic saves
- [x] Musepack format
  - [x] SV7 and SV8 stream version detection
  - [x] Audio properties (sample rate, channels, duration)
  - [x] APE tag support for metadata
- [x] Raw AAC (.aac) format
  - [x] ADTS (MPEG-2 and MPEG-4) and ADIF streams
  - [x] Duration from every ADTS frame header, profile, sample rate, channels
  - [x] ID3v2, APEv2, and ID3v1 tags; saves keep the frame bytes

### Roadmap

Planned work is tracked in [GitHub issues](https://github.com/decriptor/TagLibSharp2/issues), grouped by milestone, and on the [TagLibSharp2 project board](https://github.com/users/decriptor/projects/7).

### Not planned

- DVD-Audio and Blu-ray audio: these are disc formats, not audio files.
- XMP metadata in audio files. Still images update the XMP copies of the fields they edit.
- Decrypting Audible audio.

## Documentation

- [Quick Start Guide](docs/QuickStart.md) - Read and write tags in a few lines
- [Cookbook](docs/Cookbook.md) - Recipes for common tasks, by format
- [Migration Guide](docs/MIGRATION-FROM-TAGLIB.md) - Migrating from TagLib#
- [Architecture Overview](docs/ARCHITECTURE.md) - Design principles and allocation behavior
- [Core Types](docs/CORE-TYPES.md) - `BinaryData`, pictures, properties and `IMediaFile`
- [Building Guide](docs/BUILDING.md) - Build instructions and requirements
- [Examples](examples/) - Working code samples

## Contributing

Contributions are welcome! Please read the [contributing guidelines](CONTRIBUTING.md) before submitting PRs.

## License

This project is licensed under the MIT License - see the [LICENSE](LICENSE) file for details.
