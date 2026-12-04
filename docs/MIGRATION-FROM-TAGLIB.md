# Migrating from TagLib# to TagLibSharp2

This guide helps developers transition from TagLib# (taglib-sharp) to TagLibSharp2.

## Why Migrate?

| Aspect | TagLib# | TagLibSharp2 |
|--------|---------|--------------|
| **License** | LGPL-2.1 | MIT |
| **Target** | .NET Framework, netstandard2.0 | netstandard2.0/2.1, net8.0, net10.0 |
| **Design** | Mutable objects, exceptions | Immutable data, result types |
| **Performance** | Allocations on every read | `Span<T>`, `ArrayPool<T>`, zero-copy parsing |
| **Async** | Not supported | Full async I/O support |
| **Nullability** | None | Full nullable reference types |

## Quick Comparison

### TagLib# (Before)
<!-- doc-test: fails -->
```csharp
using TagLib;

var file = TagLib.File.Create("song.mp3");
Console.WriteLine(file.Tag.Title);
Console.WriteLine(file.Tag.FirstPerformer);
file.Tag.Title = "New Title";
file.Save();
```

### TagLibSharp2 (After)
```csharp
using TagLibSharp2.Core;
using TagLibSharp2.Mpeg;

// Auto-detect format
var result = MediaFile.Read("song.mp3");
if (result.IsSuccess)
{
    Console.WriteLine(result.Tag?.Title);
    Console.WriteLine(result.Tag?.Artist);
}

// Or use format-specific for full access
var mp3Result = Mp3File.ReadFromFile("song.mp3");
if (mp3Result.IsSuccess)
{
    var mp3 = mp3Result.File!;
    mp3.Title = "New Title";
    mp3.SaveToFile();  // back to song.mp3
}
```

## Key Differences

### 1. Error Handling: Exceptions vs Result Types

**TagLib#** throws exceptions for invalid files:
<!-- doc-test: fails -->
```csharp
try
{
    var file = TagLib.File.Create("corrupted.mp3");
}
catch (CorruptFileException ex)
{
    Console.WriteLine($"Error: {ex.Message}");
}
```

**TagLibSharp2** returns result objects:
```csharp
using TagLibSharp2.Mpeg;

var result = Mp3File.ReadFromFile("corrupted.mp3");
if (!result.IsSuccess)
{
    Console.WriteLine($"Error: {result.Error}");
    return;
}
var mp3 = result.File!;
```

### 2. Property Access: Combined vs Specific

**TagLib#** uses a unified `Tag` property:
<!-- doc-test: fails -->
```csharp
var file = TagLib.File.Create("song.mp3");
string title = file.Tag.Title;           // Combined from all tags
string[] artists = file.Tag.Performers;  // Array property
```

**TagLibSharp2** provides direct access:
```csharp
using TagLibSharp2.Mpeg;

var result = Mp3File.ReadFromFile("song.mp3");
var mp3 = result.File!;
string? title = mp3.Title;              // From ID3v2 or ID3v1
string[] artists = mp3.Tag!.Performers; // Array property
```

### 3. File Operations: Saving

**TagLib#** modifies files in-place:
<!-- doc-test: fails -->
```csharp
var file = TagLib.File.Create("song.mp3");
file.Tag.Title = "New Title";
file.Save();  // Modifies original file
```

**TagLibSharp2** saves explicitly and returns a result:
```csharp
using TagLibSharp2.Mpeg;

var result = Mp3File.ReadFromFile("song.mp3");
var mp3 = result.File!;
mp3.Title = "New Title";

// Write back to the file it was read from
var saved = mp3.SaveToFile();
if (!saved.IsSuccess)
    Console.WriteLine(saved.Error);
```

A save from a path copies the audio from the source file in 64 KB pieces, so a large file is never held in memory. It writes a temporary file and renames it over the destination, so a failed save leaves the original file as it was. A save that cannot write the file whole (for example a FLAC metadata block whose length runs into the audio, an Ogg file with a broken header page, or an ASF header whose objects do not fill it) fails with the reason and writes nothing, rather than drop bytes. Unknown chunks and blocks (FLAC APPLICATION blocks, WAV chunks, MP4 boxes) are copied unchanged.

**Common patterns:**

<!-- doc-test: fragment -->
```csharp
// Pattern 1: Modify in place (like TagLib#)
var mp3 = Mp3File.ReadFromFile("song.mp3").File!;
mp3.Title = "New Title";
mp3.SaveToFile();

// Pattern 2: Copy with modifications (the source file is left unchanged)
var copy = Mp3File.ReadFromFile("source.mp3").File!;
copy.Title = "Modified Copy";
copy.SaveToFile("destination.mp3");

// Pattern 3: Bytes already in memory. Pass the bytes of the file as it is on disk.
var bytes = File.ReadAllBytes("song.mp3");
var inMemory = Mp3File.Read(bytes).File!;
inMemory.Title = "New Title";
inMemory.SaveToFile("song.mp3", bytes);

// Pattern 4: Async with cancellation
var asyncMp3 = (await Mp3File.ReadFromFileAsync("song.mp3", cancellationToken: cancellationToken)).File!;
asyncMp3.Title = "New Title";
await asyncMp3.SaveToFileAsync(cancellationToken: cancellationToken);
```

### 4. Async Support

**TagLib#** is synchronous only:
<!-- doc-test: fails -->
```csharp
var file = TagLib.File.Create("song.mp3");  // Blocking
```

**TagLibSharp2** supports async operations:
<!-- doc-test: fragment -->
```csharp
var result = await Mp3File.ReadFromFileAsync("song.mp3", cancellationToken: cancellationToken);
if (result.IsSuccess)
{
    var mp3 = result.File!;
    await mp3.SaveToFileAsync(cancellationToken: cancellationToken);
}
```

## Property Mapping

### Common Properties

| TagLib# | TagLibSharp2 | Notes |
|---------|--------------|-------|
| `Tag.Title` | `Title` | Same |
| `Tag.Performers` | `Performers` | Same (array) |
| `Tag.FirstPerformer` | `Performers[0]` | Use array indexer |
| `Tag.Album` | `Album` | Same |
| `Tag.AlbumArtists` | `AlbumArtists` | Same (array) |
| `Tag.FirstAlbumArtist` | `AlbumArtists[0]` | Use array indexer |
| `Tag.Composers` | `Composers` | Same (array) |
| `Tag.FirstComposer` | `Composers[0]` | Use array indexer |
| `Tag.Genres` | `Genres` | Same (array) |
| `Tag.FirstGenre` | `Genres[0]` | Use array indexer |
| `Tag.Year` | `Year` | `string?` here (`"2024"`); `uint` in TagLib# |
| `Tag.Track` | `Track` | `uint?` here; `uint` in TagLib# |
| `Tag.TrackCount` | `TotalTracks` | Renamed; `uint?` |
| `Tag.Disc` | `DiscNumber` | Renamed; `uint?` |
| `Tag.DiscCount` | `TotalDiscs` | Renamed; `uint?` |
| `Tag.Comment` | `Comment` | Same |
| `Tag.Lyrics` | `Lyrics` | Same |
| `Tag.Conductor` | `Conductor` | Same |
| `Tag.Copyright` | `Copyright` | Same |
| `Tag.BeatsPerMinute` | `BeatsPerMinute` | `uint?` here; `uint` in TagLib# |
| `Tag.Pictures` | `Pictures` | Returns `IPicture[]` |

### MusicBrainz Properties

| TagLib# | TagLibSharp2 |
|---------|--------------|
| `Tag.MusicBrainzTrackId` | `MusicBrainzTrackId` |
| `Tag.MusicBrainzReleaseId` | `MusicBrainzReleaseId` |
| `Tag.MusicBrainzArtistId` | `MusicBrainzArtistId` |
| `Tag.MusicBrainzReleaseGroupId` | `MusicBrainzReleaseGroupId` |
| `Tag.MusicBrainzReleaseArtistId` | `MusicBrainzReleaseArtistId` (an alias of `MusicBrainzAlbumArtistId`) |

### ReplayGain Properties

| TagLib# | TagLibSharp2 | Notes |
|---------|--------------|-------|
| `Tag.ReplayGainTrackGain` | `ReplayGainTrackGain` | `string?` as stored (`"-6.50 dB"`); `double` in TagLib# |
| `Tag.ReplayGainTrackPeak` | `ReplayGainTrackPeak` | `string?` as stored (`"0.988547"`); `double` in TagLib# |
| `Tag.ReplayGainAlbumGain` | `ReplayGainAlbumGain` | `string?`; `double` in TagLib# |
| `Tag.ReplayGainAlbumPeak` | `ReplayGainAlbumPeak` | `string?`; `double` in TagLib# |

## Type Changes

### Pictures

**TagLib#**:
<!-- doc-test: fails -->
```csharp
IPicture picture = file.Tag.Pictures[0];
byte[] data = picture.Data.Data;
string mime = picture.MimeType;
PictureType type = picture.Type;
```

**TagLibSharp2**:
<!-- doc-test: fragment -->
```csharp
IPicture picture = mp3.Tag!.Pictures[0];
BinaryData data = picture.PictureData;
byte[] bytes = data.ToArray();          // Or use Span<T>
string mime = picture.MimeType;
PictureType type = picture.PictureType; // Property renamed
```

### TagTypes

**TagLib#**:
<!-- doc-test: fails -->
```csharp
TagTypes types = file.TagTypes;
bool hasId3v2 = (types & TagTypes.Id3v2) != 0;
```

**TagLibSharp2**:
<!-- doc-test: fragment -->
```csharp
TagTypes types = mp3.Tag!.TagType;      // Every tag the combined view holds
bool hasId3v2Flag = (types & TagTypes.Id3v2) != 0;

// Or check available tags
bool hasId3v2 = mp3.Id3v2Tag is not null;
bool hasId3v1 = mp3.Id3v1Tag is not null;
```

## Format-Specific Access

### MP3 Files

**TagLib#**:
<!-- doc-test: fails -->
```csharp
var file = TagLib.File.Create("song.mp3") as TagLib.Mpeg.AudioFile;
var id3v2 = file?.GetTag(TagTypes.Id3v2) as TagLib.Id3v2.Tag;
var id3v1 = file?.GetTag(TagTypes.Id3v1) as TagLib.Id3v1.Tag;
```

**TagLibSharp2**:
```csharp
using TagLibSharp2.Mpeg;

var result = Mp3File.ReadFromFile("song.mp3");
var mp3 = result.File!;
var id3v2 = mp3.Id3v2Tag;  // Nullable, may be null
var id3v1 = mp3.Id3v1Tag;  // Nullable, may be null
```

### MPEG Program Stream and Video Files

**TagLib#**:
<!-- doc-test: fails -->
```csharp
var file = TagLib.File.Create("clip.mpg") as TagLib.Mpeg.File;
var id3v2 = file?.GetTag(TagTypes.Id3v2) as TagLib.Id3v2.Tag;
```

**TagLibSharp2**:
```csharp
using TagLibSharp2.Mpeg;

var result = MpegPsFile.ReadFromFile("clip.mpg");
var mpeg = result.File!;
var id3v2 = mpeg.EnsureId3v2Tag();   // The tag TagLib# wrote, or a new one
var video = mpeg.VideoProperties;     // Width, height, frame rate
var duration = mpeg.Duration;         // From the first and last PTS
```

TagLib# appends its ID3v2.4 tag after the stream, before ID3v1. `Id3v2Tag` is that tag, and saving writes it back in the same place, so TagLib# still reads the file. A new tag on a file without one goes in front of the stream, where exiftool and mutagen read it. An APEv2 tag after the stream is kept unchanged but not read.

### FLAC Files

**TagLib#**:
<!-- doc-test: fails -->
```csharp
var file = TagLib.File.Create("song.flac") as TagLib.Flac.File;
var xiph = file?.GetTag(TagTypes.Xiph) as TagLib.Ogg.XiphComment;
```

**TagLibSharp2**:
```csharp
using TagLibSharp2.Xiph;

var result = FlacFile.ReadFromFile("song.flac");
var flac = result.File!;
var vorbis = flac.VorbisComment;  // Direct access
```

### Ogg Vorbis Files

**TagLib#**:
<!-- doc-test: fails -->
```csharp
var file = TagLib.File.Create("song.ogg") as TagLib.Ogg.File;
var xiph = file?.Tag as TagLib.Ogg.XiphComment;
```

**TagLibSharp2**:
```csharp
using TagLibSharp2.Ogg;

var result = OggVorbisFile.ReadFromFile("song.ogg");
var ogg = result.File!;
var vorbis = ogg.VorbisComment;  // Direct access
```

## Low-Level Frame Access

### ID3v2 Frames

**TagLib#**:
<!-- doc-test: fails -->
```csharp
var id3v2 = file.GetTag(TagTypes.Id3v2) as TagLib.Id3v2.Tag;
var frame = id3v2?.GetFrames<TextInformationFrame>("TIT2").FirstOrDefault();
string? value = frame?.Text?.FirstOrDefault();
```

**TagLibSharp2**:
<!-- doc-test: fragment -->
```csharp
var id3v2 = mp3.Id3v2Tag;
string? value = id3v2?.GetTextFrame("TIT2");

// Or get all values for multi-value frames
IReadOnlyList<string> values = id3v2?.GetTextFrameValues("TPE1") ?? [];
```

### User-Defined Frames (TXXX)

**TagLib#**:
<!-- doc-test: fails -->
```csharp
var txxx = id3v2?.GetFrames<UserTextInformationFrame>()
    .FirstOrDefault(f => f.Description == "REPLAYGAIN_TRACK_GAIN");
string? gain = txxx?.Text?.FirstOrDefault();
```

**TagLibSharp2**:
<!-- doc-test: fragment -->
```csharp
string? gain = id3v2?.GetUserText("REPLAYGAIN_TRACK_GAIN");
id3v2?.SetUserText("REPLAYGAIN_TRACK_GAIN", "-6.5 dB");
```

### Custom Fields on Any Tag

TagLib# 2.3 reads and writes a named field on a concrete tag with `GetField`, `SetField`, and `RemoveField`.
TagLibSharp2 has the same operations on the base `Tag`, so the caller does not need the concrete type.
`RiffInfoTag.GetField` already means "read one FOURCC", so the new members are named for what they hold:

| TagLib# | TagLibSharp2 |
|---------|--------------|
| `GetField(name)` | `tag.GetCustomField(name)` (all values) |
| `SetField(name, values)` | `tag.SetCustomField(name, values)` (returns false if the format cannot store it) |
| `RemoveField(name)` | `tag.RemoveCustomField(name)` |
| — | `tag.SupportsCustomFields` (false for ID3v1) |

## Binary Data Handling

**TagLib#** uses `ByteVector`:
<!-- doc-test: fails -->
```csharp
ByteVector data = file.Tag.Pictures[0].Data;
byte[] bytes = data.Data;
```

**TagLibSharp2** uses `BinaryData` with `Span<T>` support:
<!-- doc-test: fragment -->
```csharp
BinaryData data = mp3.Tag!.Pictures[0].PictureData;

// Multiple access patterns
byte[] bytes = data.ToArray();              // Allocates new array
ReadOnlySpan<byte> span = data.Span;        // Zero-copy access
ReadOnlyMemory<byte> memory = data.Memory;  // For async operations
```

## Creating Pictures

**TagLib#**:
<!-- doc-test: fails -->
```csharp
var picture = new Picture(imageBytes)
{
    Type = PictureType.FrontCover,
    MimeType = "image/jpeg",
    Description = "Album Art"
};
file.Tag.Pictures = new IPicture[] { picture };
file.Save();
```

**TagLibSharp2** (ID3v2):
<!-- doc-test: fragment -->
```csharp
var picture = new PictureFrame(
    "image/jpeg",
    PictureType.FrontCover,
    "Album Art",
    new BinaryData(imageBytes));

var id3v2 = mp3.Id3v2Tag ??= new Id3v2Tag();
id3v2.AddPicture(picture);
mp3.SaveToFile();
```

**TagLibSharp2** (FLAC/Vorbis):
<!-- doc-test: fragment -->
```csharp
var picture = new FlacPicture(
    "image/jpeg",
    PictureType.FrontCover,
    "Album Art",
    new BinaryData(imageBytes),
    width: 500,
    height: 500,
    colorDepth: 24,
    colorCount: 0);

flac.AddPicture(picture);  // a FLAC PICTURE metadata block
flac.SaveToFile();
```

## Common Migration Patterns

### Pattern 1: Simple Tag Reading

**TagLib#**:
<!-- doc-test: fails -->
```csharp
string? GetTitle(string path)
{
    try
    {
        using var file = TagLib.File.Create(path);
        return file.Tag.Title;
    }
    catch { return null; }
}
```

**TagLibSharp2**:
```csharp
using TagLibSharp2.Mpeg;

string? GetTitle(string path)
{
    var result = Mp3File.ReadFromFile(path);
    return result.IsSuccess ? result.File!.Title : null;
}
```

### Pattern 2: Tag Writing

**TagLib#**:
<!-- doc-test: fails -->
```csharp
void SetTitle(string path, string title)
{
    using var file = TagLib.File.Create(path);
    file.Tag.Title = title;
    file.Save();
}
```

**TagLibSharp2**:
```csharp
using TagLibSharp2.Mpeg;

void SetTitle(string path, string title)
{
    var result = Mp3File.ReadFromFile(path);
    if (!result.IsSuccess) return;

    var mp3 = result.File!;
    mp3.Title = title;
    mp3.SaveToFile();
}
```

### Pattern 3: Async Processing
```csharp
using TagLibSharp2.Mpeg;

// TagLibSharp2 only - no TagLib# equivalent
async Task<string?> GetTitleAsync(string path, CancellationToken ct = default)
{
    var result = await Mp3File.ReadFromFileAsync(path, cancellationToken: ct);
    return result.IsSuccess ? result.File!.Title : null;
}
```

## What's Not Yet Supported

These TagLib# 2.3.0 features are not implemented yet:

- **AVI tags**: DivX (`IDVX`) and MovieID (`LIST MID `) tags are not read; they are kept unchanged on save
- **Image metadata**: Exif, IPTC and most XMP values are not read
- **Camera raw images**: TagLib# has file types for CR2, NEF, ARW, PEF and RW2, and opens KDC, ORF, SRF, CRW, MRW, RAF and X3F without metadata. There is no camera raw format here; a raw file with a TIFF header may open as TIFF, with its size only

Also not implemented yet: APEv2 tags in MP3 files; writing Matroska/WebM attachments other than pictures (tag values, chapters, and picture attachments are written; WebM has no attachments); and Speex, TrueAudio and the tracker formats (MOD/S3M/IT/XM), which TagLib# 2.3.0 does not open either. Planned work is tracked in [GitHub issues](https://github.com/decriptor/TagLibSharp2/issues) and on the [project board](https://github.com/users/decriptor/projects/7).

## Format-Specific Examples

### DSD Files (DSF/DFF)

DSD (Direct Stream Digital) is a high-resolution audio format. TagLibSharp2 supports both DSF and DFF container formats.

```csharp
using TagLibSharp2.Dff;
using TagLibSharp2.Dsf;

// DSF files store ID3v2 tags at the end of the file
var dsfResult = DsfFile.ReadFromFile("audio.dsf");
if (dsfResult.IsSuccess)
{
    var dsf = dsfResult.File!;

    // Access audio properties
    Console.WriteLine($"Duration: {dsf.Duration}");
    Console.WriteLine($"Sample Rate: {dsf.SampleRate} Hz");
    Console.WriteLine($"DSD Rate: {dsf.DsdRate}"); // DSD64, DSD128, etc.

    // Access/modify metadata via ID3v2
    Console.WriteLine($"Title: {dsf.Id3v2Tag?.Title}");
    dsf.EnsureId3v2Tag().Title = "New Title";
    dsf.SaveToFile("audio.dsf");
}

// DFF files also support ID3v2 tags (unofficial extension)
var dffResult = DffFile.ReadFromFile("audio.dff");
if (dffResult.IsSuccess)
{
    var dff = dffResult.File!;
    Console.WriteLine($"Format Version: {dff.FormatVersionMajor}.{dff.FormatVersionMinor}");
    Console.WriteLine($"Compressed: {dff.IsCompressed}"); // DST compression

    dff.EnsureId3v2Tag().Artist = "Artist Name";
    dff.SaveToFile("audio.dff");
}
```

### WavPack Files

WavPack is a lossless audio format that uses APE tags for metadata.

```csharp
using TagLibSharp2.WavPack;

var result = WavPackFile.ReadFromFile("audio.wv");
if (result.IsSuccess)
{
    var wv = result.File!;

    // Audio properties
    Console.WriteLine($"Duration: {wv.Properties.Duration}");
    Console.WriteLine($"Sample Rate: {wv.SampleRate}");
    Console.WriteLine($"Bits Per Sample: {wv.BitsPerSample}");

    // Access/modify metadata via APE tag
    Console.WriteLine($"Title: {wv.ApeTag?.Title}");
    wv.EnsureApeTag().Album = "Album Name";

    // APE tags support ReplayGain natively
    wv.ApeTag!.ReplayGainTrackGain = "-6.50 dB";

    wv.SaveToFile();
}
```

### Monkey's Audio Files

Monkey's Audio (.ape) is a lossless audio format that also uses APE tags.

```csharp
using TagLibSharp2.Ape;

var result = MonkeysAudioFile.ReadFromFile("audio.ape");
if (result.IsSuccess)
{
    var ape = result.File!;

    // Audio properties
    Console.WriteLine($"Duration: {ape.Properties.Duration}");
    Console.WriteLine($"Compression Level: {ape.CompressionLevel}");
    Console.WriteLine($"Version: {ape.Version}");

    // Metadata via APE tag
    ape.EnsureApeTag().Title = "Track Title";
    ape.EnsureApeTag().Artist = "Artist";

    ape.SaveToFile();
}
```

### Audible Files (.aa, .aax)

An `.aa` file has its own container with a key/value text dictionary. `.aax` is MPEG-4 and opens as `Mp4File`.

```csharp
using TagLibSharp2.Audible;
using TagLibSharp2.Mp4;

var result = AudibleFile.ReadFromFile("book.aa");
if (result.IsSuccess)
{
    var aa = result.File!;
    Console.WriteLine($"{aa.Tag.Title} by {aa.Tag.Author}, read by {aa.Tag.Narrator}");
    Console.WriteLine($"Duration: {aa.Properties.Duration}, codec: {aa.Tag.Codec}");

    // Any dictionary key by name. DRM keys (codec, HeaderSeed, HeaderKey, EncryptedBlocks) cannot be changed.
    Console.WriteLine(aa.Tag.GetValue("pub_date_start"));
    aa.Tag.Narrator = "New Narrator";
    aa.SaveToFile();   // rewrites the dictionary; the encrypted audio is copied unchanged
}

var aax = Mp4File.ReadFromFile("book.aax").File!;
Console.WriteLine($"{aax.Narrator} / {aax.ProductId} / {aax.ReleaseDate}");
```

Differences from TagLib# for `.aa` (observed by running TagLib# 2.3 on the same files):

- TagLib# reports the `provider` key as `Album` and `AlbumArtists`, and a duration of 0. TagLibSharp2 reports `Album` as null, `Artist` as the `author` key, the provider as `AudibleTag.Provider`, and the duration from the audio chunk size and codec.
- TagLib#'s save leaves an `.aa` file unchanged. TagLibSharp2 writes the dictionary. Edited files have been checked with ffprobe, ffmpeg, and ExifTool, not with Audible's own apps, which may check a digest the file stores. Keep a copy of the original, or save to a new path.

### Musepack Files

Musepack (.mpc) is a lossy audio format with excellent quality at low bitrates. It uses APE tags.

```csharp
using TagLibSharp2.Musepack;

var result = MusepackFile.ReadFromFile("audio.mpc");
if (result.IsSuccess)
{
    var mpc = result.File!;

    // Audio properties
    Console.WriteLine($"Duration: {mpc.Properties.Duration}");
    Console.WriteLine($"Stream Version: {mpc.StreamVersion}"); // 7 or 8
    Console.WriteLine($"Bitrate: {mpc.Properties.Bitrate} kbps");

    // Metadata via APE tag
    mpc.EnsureApeTag().Title = "Track Title";
    mpc.EnsureApeTag().MusicBrainzTrackId = "guid-here";

    mpc.SaveToFile();
}
```

### Raw AAC Files

A raw AAC file (.aac) is an ADTS or ADIF stream. It can carry an ID3v2 tag in front and APEv2 or ID3v1
tags at the end. A file that starts with `ID3` is AAC when an ADTS or ADIF stream follows the tag, and MP3 otherwise.
AAC inside MP4 is read by `Mp4File`.

```csharp
using TagLibSharp2.Aac;

var result = AacFile.ReadFromFile("audio.aac");
if (result.IsSuccess)
{
    var aac = result.File!;

    // From every ADTS frame header (or the ADIF header)
    Console.WriteLine($"Duration: {aac.Duration}");
    Console.WriteLine($"Codec: {aac.Properties!.Codec}"); // AAC-LC, AAC Main, ...
    Console.WriteLine($"Format: {aac.Properties.StreamFormat}"); // Adts or Adif

    // Writes go to every tag the file has. An untagged file gets ID3v2.
    aac.Tag!.Title = "Track Title";

    aac.SaveToFile(); // the AAC frames are copied unchanged
}
```

### Ogg FLAC Files

Ogg FLAC wraps FLAC audio in an Ogg container, using Vorbis Comments for metadata. Its `Tag` is the same `FlacTag`
view a FLAC file has: `Tag.Pictures` holds the PICTURE packets and the comment's `METADATA_BLOCK_PICTURE` fields, and a
set or `Clear` replaces or removes the PICTURE packets.

```csharp
using TagLibSharp2.Ogg;

var result = OggFlacFile.ReadFromFile("audio.oga");
if (result.IsSuccess)
{
    var oggFlac = result.File!;

    // FLAC audio properties
    Console.WriteLine($"Duration: {oggFlac.Properties.Duration}");
    Console.WriteLine($"Sample Rate: {oggFlac.SampleRate}");
    Console.WriteLine($"Bits Per Sample: {oggFlac.BitsPerSample}");

    // Metadata via Vorbis Comment
    oggFlac.EnsureVorbisComment().Title = "Track Title";
    oggFlac.VorbisComment!.ReplayGainTrackGain = "-6.50 dB";

    oggFlac.SaveToFile();
}
```

### ASF/WMA Files

ASF (Advanced Systems Format) is Microsoft's container format for Windows Media Audio.

```csharp
using TagLibSharp2.Asf;

var result = AsfFile.ReadFromFile("audio.wma");
if (result.IsSuccess)
{
    var wma = result.File!;

    // Audio properties
    Console.WriteLine($"Duration: {wma.Properties.Duration}");
    Console.WriteLine($"Sample Rate: {wma.Properties.SampleRate}");
    Console.WriteLine($"Bitrate: {wma.Properties.Bitrate} kbps");
    Console.WriteLine($"Channels: {wma.Properties.Channels}");

    // Content Description (Title, Artist, Copyright)
    Console.WriteLine($"Title: {wma.Title}");
    Console.WriteLine($"Artist: {wma.Artist}");

    // Extended Content Description (Album, Year, Genre, etc.)
    Console.WriteLine($"Album: {wma.Album}");
    Console.WriteLine($"Year: {wma.Tag.Year}");
    Console.WriteLine($"Genre: {wma.Tag.Genre}");
    Console.WriteLine($"Track: {wma.Tag.Track}");

    // Modify metadata
    wma.Title = "New Title";
    wma.Artist = "New Artist";
    wma.Album = "New Album";
    wma.Tag.Year = "2026";
    wma.Tag.Genre = "Rock";

    wma.SaveToFile("audio.wma");
}
```

A file whose File Properties Object has the Broadcast Flag set (a capture still being written) has no valid play duration, so `Duration` is 0. `wma.FileProperties?.IsBroadcast` reports the flag; `FileProperties` also gives the file ID, size, creation date, packet counts and bit rate.

## New Features Not in TagLib#

TagLibSharp2 includes several features not available in TagLib#:

- **Format detection from content**: `MediaFile.Read()` identifies the format from the file's bytes, where TagLib#'s `File.Create` goes by the extension or MIME type. It detects MP3, FLAC, Ogg Vorbis, Ogg Opus, Ogg FLAC, WAV, AIFF, MP4/M4A (including Audible .aax), ASF/WMA, DSF, DFF, WavPack, Monkey's Audio, Musepack, Matroska/WebM, MPEG program streams / video elementary streams, raw AAC (ADTS/ADIF), Audible .aa, AVI, and JPEG, PNG, GIF, BMP, PCX, Netpbm, TIFF, DNG and SVG images
- **DSDIFF**: DFF files, which TagLib# 2.3.0 does not open (it opens DSF, WavPack, Monkey's Audio and Musepack, as this library does)
- **Async I/O**: Full async support throughout the API with cancellation token support
- **Result-based error handling**: No exceptions for invalid files, predictable control flow

## Getting Help

- [GitHub Issues](https://github.com/decriptor/TagLibSharp2/issues)
- [Core types](CORE-TYPES.md)
- [Examples](../examples/)
