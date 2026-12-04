# TagLibSharp2

A modern .NET library for reading and writing metadata in media files.

[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](https://opensource.org/licenses/MIT)
[![NuGet](https://img.shields.io/nuget/v/TagLibSharp2.svg)](https://www.nuget.org/packages/TagLibSharp2/)

## Features

- **MIT License** - Permissive licensing for all use cases
- **Modern .NET** - Nullable types, `Span<T>`, and async I/O
- **Performance-First** - Zero-allocation parsing with `ArrayPool<T>`
- **Multi-Target** - .NET Standard 2.0/2.1, .NET 8.0, .NET 10.0

### Supported Formats

| Format | Read | Write | Audio Properties |
|--------|:----:|:-----:|:----------------:|
| MP3 (ID3v1, ID3v1.1, ID3v2.2 read and saved as ID3v2.3, ID3v2.3, ID3v2.4) | ✅ | ✅ | ✅ |
| FLAC | ✅ | ✅ | ✅ |
| Ogg Vorbis | ✅ | ✅ | ✅ |
| Ogg Opus | ✅ | ✅ | ✅ |
| Ogg FLAC | ✅ | ✅ | ✅ |
| MP4/M4A (AAC/ALAC) | ✅ | ✅ | ✅ |
| AAC (ADTS/ADIF) | ✅ | ✅ | ✅ |
| WAV (RIFF INFO/ID3v2) | ✅ | ✅ | ✅ |
| AIFF/AIFC | ✅ | ✅ | ✅ |
| DSF (DSD) | ✅ | ✅ | ✅ |
| DFF (DSDIFF) | ✅ | ✅ | ✅ |
| WavPack | ✅ | ✅ | ✅ |
| Monkey's Audio (APE) | ✅ | ✅ | ✅ |
| Musepack | ✅ | ✅ | ✅ |
| ASF/WMA | ✅ | ✅ | ✅ |
| Matroska/WebM | ✅ | ✅ | ✅ |
| MPEG program stream / video elementary stream | ✅ | ✅ | ✅ |
| AVI (including OpenDML) | ✅ | ✅ | ✅ |
| Audible .aa | ✅ | ✅¹ | ✅ |
| Audible .aax (as MP4) | ✅ | ✅ | ✅ |
| APE Tags (standalone) | ✅ | ✅ | — |
| JPEG, PNG, GIF, BMP, PCX, Netpbm, TIFF, DNG, SVG | Dimensions; PNG text; GIF comment; JPEG COM and title (XMP `dc:title`, read from `XPTitle` when XMP has none) | Those fields. TIFF, DNG, BMP, PCX, Netpbm, and SVG have no text tag | — |

¹ The text dictionary is written; the encrypted audio is copied unchanged. Edited `.aa` files have been checked with ffprobe, ffmpeg, and ExifTool, not with Audible's own apps, which may check a digest stored in the file. Keep a copy of the original, or save to a new path.

## Quick Start

```csharp
using TagLibSharp2.Mpeg;
using TagLibSharp2.Xiph;

// Read MP3 tags
var result = Mp3File.ReadFromFile("song.mp3");
if (result.IsSuccess)
{
    var mp3 = result.File!;
    Console.WriteLine($"{mp3.Title} by {mp3.Artist}");
    Console.WriteLine($"Duration: {mp3.Duration}");

    // Modify tags and save back to song.mp3
    mp3.Title = "New Title";
    mp3.Artist = "New Artist";
    mp3.SaveToFile();
}

// Read FLAC tags
var flacResult = FlacFile.ReadFromFile("song.flac");
if (flacResult.IsSuccess)
{
    var flac = flacResult.File!;
    Console.WriteLine($"{flac.Title} - {flac.Properties.Duration}");
}

// Async support
var asyncResult = await Mp3File.ReadFromFileAsync("song.mp3");
```

## Supported Metadata

- **Basic**: Title, Artist, Album, Year, Genre, Track, Comment
- **Extended**: AlbumArtist, Composer, DiscNumber, BPM, Conductor, Copyright
- **ID3**: ID3v1 and ID3v1.1 read and write. ID3v2.2 is read (3-character IDs mapped to their ID3v2.3 names) and saved as ID3v2.3. ID3v2.3 and ID3v2.4 read and write; a new tag is v2.4. Text lists are read split on NUL only, so `AC/DC` is one performer; ID3v2.3 writes `TPE1`, `TCOM`, `TEXT`, `TOLY` and `TOPE` lists joined with `/`, as ID3v2.3 §4.2 defines, and `TPE2` the same way
- **Pictures**: Album art with multiple picture types (front, back, and the rest). An MP4 `covr` role, including Other, is kept by a private convention in the top byte of the data atom's locale; other tools still show the image as a cover
- **ReplayGain**: Track and album gain/peak values
- **MusicBrainz**: Track ID, Release ID, Artist ID, and more
- **Lyrics**: Multi-language synchronized and unsynchronized lyrics

## Error Handling

TagLibSharp2 uses result types instead of exceptions:

```csharp
using TagLibSharp2.Mpeg;

var result = Mp3File.ReadFromFile("song.mp3");
if (result.IsSuccess)
{
    // Use result.File
}
else
{
    Console.WriteLine($"Error: {result.Error}");
}
```

## Documentation

- [GitHub Repository](https://github.com/decriptor/TagLibSharp2)
- [Quick Start Guide](https://github.com/decriptor/TagLibSharp2/blob/main/docs/QuickStart.md)
- [Cookbook](https://github.com/decriptor/TagLibSharp2/blob/main/docs/Cookbook.md)
- [Migration Guide](https://github.com/decriptor/TagLibSharp2/blob/main/docs/MIGRATION-FROM-TAGLIB.md)
- [Core Types](https://github.com/decriptor/TagLibSharp2/blob/main/docs/CORE-TYPES.md)
- [Examples](https://github.com/decriptor/TagLibSharp2/tree/main/examples)

## License

MIT License - see [LICENSE](https://github.com/decriptor/TagLibSharp2/blob/main/LICENSE) for details.
