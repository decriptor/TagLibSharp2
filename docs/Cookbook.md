# TagLibSharp2 Cookbook

Practical recipes for common audio tagging tasks.

Each recipe names the namespaces it uses: `TagLibSharp2.Core` (`MediaFile`, `Tag`, `PictureType`, `BinaryData`, `BatchProcessor`) and the namespace of its format: `TagLibSharp2.Mpeg` (`Mp3File`), `TagLibSharp2.Id3.Id3v2` and `TagLibSharp2.Id3.Id3v2.Frames` (ID3v2 tags and frames), `TagLibSharp2.Xiph` (FLAC and Vorbis comments), `TagLibSharp2.Ogg` (Ogg Vorbis, Opus, Ogg FLAC), `TagLibSharp2.Mp4`, `TagLibSharp2.Dsf`, `TagLibSharp2.Ape` or `TagLibSharp2.Matroska`. Some continue from the recipe before them (`result`, `mp3`, `file`).

## Table of Contents

1. [Reading Tags](#reading-tags)
2. [Writing Tags](#writing-tags)
3. [Album Art](#album-art)
4. [MP4/M4A Files](#mp4m4a-files)
5. [Ogg Opus Files](#ogg-opus-files)
6. [DSF Files (DSD Audio)](#dsf-files-dsd-audio)
7. [APE Tags](#ape-tags)
8. [Batch Operations](#batch-operations)
9. [Format Conversion](#format-conversion)
10. [Advanced Patterns](#advanced-patterns)

---

## Reading Tags

### Read Any File (Auto-Detect Format)

```csharp
using TagLibSharp2.Core;

var result = MediaFile.Read("music.mp3");
if (result.IsSuccess)
{
    var tag = result.Tag!;
    Console.WriteLine($"Title: {tag.Title}");
    Console.WriteLine($"Artist: {tag.Artist}");
    Console.WriteLine($"Album: {tag.Album}");
    Console.WriteLine($"Track: {tag.Track}/{tag.TotalTracks}");
    Console.WriteLine($"Year: {tag.Year}");
    Console.WriteLine($"Format: {result.Format}");
}
```

### Read MP3 with Full Access

```csharp
using TagLibSharp2.Mpeg;

var result = Mp3File.ReadFromFile("song.mp3");
if (result.IsSuccess)
{
    var mp3 = result.File!;

    // Access ID3v2 tag (preferred)
    if (mp3.Id3v2Tag is { } id3v2)
    {
        Console.WriteLine($"Title: {id3v2.Title}");
        Console.WriteLine($"BPM: {id3v2.BeatsPerMinute}");
        Console.WriteLine($"ISRC: {id3v2.Isrc}");

        // Get custom TXXX frames
        var customValue = id3v2.GetUserText("MY_CUSTOM_FIELD");
    }

    // Fallback to ID3v1 for legacy files
    if (mp3.Id3v1Tag is { } id3v1)
    {
        Console.WriteLine($"Title: {id3v1.Title}");
    }
}
```

### Read FLAC Metadata

```csharp
using TagLibSharp2.Xiph;

var result = FlacFile.ReadFromFile("album.flac");
if (result.IsSuccess)
{
    var flac = result.File!;
    var vorbis = flac.VorbisComment;

    Console.WriteLine($"Title: {vorbis?.Title}");
    Console.WriteLine($"ReplayGain: {vorbis?.ReplayGainTrackGain}");

    // Access stream info
    var streamInfo = flac.Properties;
    Console.WriteLine($"Sample Rate: {streamInfo.SampleRate} Hz");
    Console.WriteLine($"Channels: {streamInfo.Channels}");
    Console.WriteLine($"Bits: {streamInfo.BitsPerSample}");
}
```

### Read Custom Fields

Any tag, whatever the format, through the base `Tag`:

```csharp
using TagLibSharp2.Core;

var tag = MediaFile.Read ("song.flac").Tag!;
if (tag.SupportsCustomFields) {
    IReadOnlyList<string> values = tag.GetCustomField ("MY_APP_DATA");
}
```

Or through the format's own API:

<!-- doc-test: fragment -->
```csharp
// ID3v2 - User-defined text (TXXX frames)
var id3v2 = mp3.Id3v2Tag!;
var acoustId = id3v2.GetUserText("Acoustid Id"); // Picard's TXXX name; id3v2.AcoustIdId reads it too
var customField = id3v2.GetUserText("MY_APP_DATA");

// Vorbis Comment - Any field
var vorbis = flac.VorbisComment!;
var vorbisAcoustId = vorbis.GetValue("ACOUSTID_ID");
var vorbisCustomField = vorbis.GetValue("MY_APP_DATA");
```

---

## Writing Tags

### Basic Tag Writing

```csharp
using TagLibSharp2.Mpeg;

var result = Mp3File.ReadFromFile("song.mp3");
if (result.IsSuccess)
{
    var mp3 = result.File!;

    mp3.Title = "New Title";
    mp3.Artist = "New Artist";
    mp3.Album = "New Album";
    mp3.Year = "2024";
    mp3.Track = 1;
    mp3.Tag!.TotalTracks = 12;
    mp3.Genre = "Rock";

    mp3.SaveToFile(); // writes back to song.mp3, copying the audio in 64 KB pieces
}
```

### Write Extended Metadata

<!-- doc-test: fragment -->
```csharp
// Writes go to every tag the file has; a tagless MP3 gets an ID3v2 tag
var tag = result.File!.Tag!;

// Disc information
tag.DiscNumber = 1;
tag.TotalDiscs = 2;

// Credits
tag.Composer = "Composer Name";
tag.Conductor = "Conductor Name";
tag.AlbumArtist = "Various Artists";

// Production
tag.Copyright = "2024 Record Label";
tag.Publisher = "Record Label";
tag.Isrc = "USRC12345678";
tag.BeatsPerMinute = 120;

// Classification
tag.Grouping = "Holiday";
tag.Subtitle = "Radio Edit";
tag.InitialKey = "Am";

// Compilation flag
tag.IsCompilation = true;
```

### Write MusicBrainz IDs

<!-- doc-test: fragment -->
```csharp
var tag = mp3.Id3v2Tag!;

tag.MusicBrainzTrackId = "f4e7c9d8-1234-5678-9abc-def012345678";
tag.MusicBrainzReleaseId = "a1b2c3d4-5678-90ab-cdef-1234567890ab";
tag.MusicBrainzArtistId = "12345678-90ab-cdef-1234-567890abcdef";
tag.MusicBrainzReleaseGroupId = "abcdef12-3456-7890-abcd-ef1234567890";
tag.MusicBrainzAlbumArtistId = "fedcba98-7654-3210-fedc-ba9876543210";
tag.MusicBrainzReleaseStatus = "official";
tag.MusicBrainzReleaseType = "album";
```

### Write AcoustID Fingerprint

<!-- doc-test: fragment -->
```csharp
var tag = mp3.Id3v2Tag!;

// After running fpcalc/chromaprint
tag.AcoustIdId = "f4e7c9d8-1234-5678-9abc-def012345678";
tag.AcoustIdFingerprint = "AQADtNQyRUkSRZEGAAAAAA...";
```

### Write ReplayGain and R128

<!-- doc-test: fragment -->
```csharp
var tag = mp3.Id3v2Tag!;

// ReplayGain (decibel strings)
tag.ReplayGainTrackGain = "-6.50 dB";
tag.ReplayGainTrackPeak = "0.988547";
tag.ReplayGainAlbumGain = "-5.20 dB";
tag.ReplayGainAlbumPeak = "1.000000";

// R128 (Q7.8 format integers)
tag.R128TrackGain = "-512";  // -2 dB
tag.R128AlbumGain = "256";   // +1 dB
```

### Write Custom Fields

Any tag, whatever the format. The field is stored where the format keeps named fields: a Vorbis comment, an
APE item, an ID3v2 `TXXX` frame, an MP4 `----:com.apple.iTunes:` atom, an ASF attribute, a Matroska
`SimpleTag`, or a RIFF INFO chunk (four-character names, one value). `SetCustomField` returns false and changes
nothing when the format cannot store the name or the values; ID3v1 stores none.

<!-- doc-test: fragment -->
```csharp
var tag = file.Tag!;
tag.SetCustomField ("MY_APP_DATA", "first", "second"); // several values
tag.SetCustomField ("CATALOG_ID", "ABC-12345");
tag.RemoveCustomField ("OLD_FIELD");
```

Or through the format's own API:

<!-- doc-test: fragment -->
```csharp
// ID3v2 - User-defined text (TXXX frames)
var id3v2 = mp3.Id3v2Tag!;
id3v2.SetUserText("MY_APP_DATA", "custom value");
id3v2.SetUserText("CATALOG_ID", "ABC-12345");

// Vorbis Comment - Any field
var vorbis = flac.VorbisComment!;
vorbis.SetValue("MY_APP_DATA", "custom value");
vorbis.SetValue("CATALOG_ID", "ABC-12345");
```

---

## Album Art

### Read Album Art

```csharp
using TagLibSharp2.Mpeg;

var result = Mp3File.ReadFromFile("song.mp3");
if (result.IsSuccess && result.File!.Tag!.Pictures.Length > 0)
{
    var index = 0;
    foreach (var picture in result.File.Tag.Pictures)
    {
        Console.WriteLine($"Type: {picture.PictureType}");
        Console.WriteLine($"MIME: {picture.MimeType}");
        Console.WriteLine($"Size: {picture.PictureData.Length} bytes");

        // Save to file
        var extension = picture.MimeType switch {
            "image/jpeg" => ".jpg",
            "image/png" => ".png",
            _ => ".bin"
        };
        // One file per picture, so a front and a back cover do not overwrite each other
        File.WriteAllBytes($"cover-{index++}-{picture.PictureType}{extension}", picture.PictureData.ToArray());
    }
}
```

### Add Album Art to MP3

<!-- doc-test: fragment -->
```csharp
using TagLibSharp2.Core;
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Id3.Id3v2.Frames;

var mp3 = result.File!;
var id3v2 = mp3.Id3v2Tag ??= new Id3v2Tag();
var imageBytes = File.ReadAllBytes("cover.jpg");

var picture = new PictureFrame(
    "image/jpeg",
    PictureType.FrontCover,
    "Album Cover",
    imageBytes);

id3v2.AddPicture(picture);

// Add back cover
var backCover = new PictureFrame(
    "image/jpeg",
    PictureType.BackCover,
    "Back Cover",
    File.ReadAllBytes("back.jpg"));
id3v2.AddPicture(backCover);
```

### Add Album Art to FLAC

```csharp
using TagLibSharp2.Core;
using TagLibSharp2.Xiph;

var flac = FlacFile.ReadFromFile("song.flac").File!;
var imageBytes = File.ReadAllBytes("cover.jpg");

// Get image dimensions (simplified - use actual image library)
var picture = new FlacPicture(
    "image/jpeg",
    PictureType.FrontCover,
    "Album Cover",
    new BinaryData(imageBytes),
    width: 500,
    height: 500,
    colorDepth: 24,
    colorCount: 0);

flac.AddPicture(picture); // a FLAC PICTURE metadata block
flac.SaveToFile();
```

### Remove Album Art

<!-- doc-test: fragment -->
```csharp
using TagLibSharp2.Core;

// Clear all pictures
mp3.Id3v2Tag!.Pictures = [];

// Or remove specific type
var pictures = mp3.Id3v2Tag!.Pictures.ToList();
pictures.RemoveAll(p => p.PictureType == PictureType.BackCover);
mp3.Id3v2Tag!.Pictures = pictures.ToArray();
```

---

## MP4/M4A Files

### Read MP4/M4A Metadata

```csharp
using TagLibSharp2.Mp4;

var result = Mp4File.ReadFromFile("song.m4a");
if (result.IsSuccess)
{
    var mp4 = result.File!;

    // Basic metadata
    Console.WriteLine($"Title: {mp4.Title}");
    Console.WriteLine($"Artist: {mp4.Artist}");
    Console.WriteLine($"Album: {mp4.Album}");
    Console.WriteLine($"Year: {mp4.Year}");
    Console.WriteLine($"Track: {mp4.Track}/{mp4.TotalTracks}");

    // Audio properties
    Console.WriteLine($"Duration: {mp4.Duration}");
    Console.WriteLine($"Codec: {mp4.AudioCodec}");  // Aac, Alac, Mp3, Opus, Flac, Ac3, Eac3, or Unknown
    Console.WriteLine($"Sample Rate: {mp4.Properties.SampleRate} Hz");
    Console.WriteLine($"Bitrate: {mp4.Properties.Bitrate} kbps");
    Console.WriteLine($"Channels: {mp4.Properties.Channels}");

    // Album art
    if (mp4.Pictures is [var cover, ..])
    {
        Console.WriteLine($"Cover: {cover.MimeType}, {cover.PictureData.Length} bytes");
        File.WriteAllBytes("cover.jpg", cover.PictureData.ToArray());
    }
}
```

### Write MP4/M4A Metadata

```csharp
using TagLibSharp2.Mp4;

var result = Mp4File.ReadFromFile("song.m4a");
if (result.IsSuccess)
{
    var mp4 = result.File!;

    // Basic tags
    mp4.Title = "My Song";
    mp4.Artist = "My Artist";
    mp4.Album = "My Album";
    mp4.Year = "2024";
    mp4.Track = 1;
    mp4.TotalTracks = 12;
    mp4.DiscNumber = 1;
    mp4.TotalDiscs = 2;
    mp4.Genre = "Rock";

    // Extended metadata
    mp4.Composer = "Composer Name";
    mp4.AlbumArtist = "Album Artist";
    var tag = mp4.Tag!; // the ilst tag, created by the setters above when the file had none
    tag.Grouping = "Holiday";
    tag.Description = "Song description";
    tag.Copyright = "2024 Record Label";

    // Compilation flag
    tag.IsCompilation = true;

    // MusicBrainz IDs
    tag.MusicBrainzTrackId = "f4e7c9d8-1234-5678-9abc-def012345678";
    tag.MusicBrainzReleaseId = "a1b2c3d4-5678-90ab-cdef-1234567890ab";

    // Save (uses SourcePath)
    mp4.SaveToFile();

    // Or save to different location
    mp4.SaveToFile("output.m4a");
}
```

### Add Album Art to MP4

```csharp
using TagLibSharp2.Core;
using TagLibSharp2.Mp4;

var result = Mp4File.ReadFromFile("song.m4a");
if (result.IsSuccess)
{
    var mp4 = result.File!;

    // Add cover art (the covr data type is taken from the image bytes: JPEG, PNG, GIF or BMP)
    var imageBytes = File.ReadAllBytes("cover.jpg");
    mp4.AddPicture(new Mp4Picture("image/jpeg", PictureType.FrontCover, "", new BinaryData(imageBytes)));

    mp4.SaveToFile();
}
```

### Async MP4 Operations

```csharp
using TagLibSharp2.Mp4;

var result = await Mp4File.ReadFromFileAsync("song.m4a");
if (result.IsSuccess)
{
    var mp4 = result.File!;
    mp4.Title = "Updated Title";

    await mp4.SaveToFileAsync();
}
```

---

## Ogg Opus Files

### Read Opus with R128 Gain

```csharp
using TagLibSharp2.Ogg;

var result = OggOpusFile.ReadFromFile("song.opus");
if (result.IsSuccess)
{
    var opus = result.File!;

    // Basic metadata (via Vorbis Comment)
    Console.WriteLine($"Title: {opus.VorbisComment?.Title}");
    Console.WriteLine($"Artist: {opus.VorbisComment?.Artist}");

    // Audio properties
    var props = opus.Properties;
    Console.WriteLine($"Duration: {props.Duration}");
    Console.WriteLine($"Sample Rate: {props.SampleRate} Hz");  // always 48000 (Opus output rate)
    Console.WriteLine($"Channels: {props.Channels}");
    Console.WriteLine($"Input Sample Rate: {opus.InputSampleRate} Hz");

    // Gain (per RFC 7845): header output gain, then the R128 tags
    Console.WriteLine($"Output Gain: {opus.OutputGainDb} dB");  // OutputGain is the raw Q7.8 value
    Console.WriteLine($"R128 Track Gain: {opus.VorbisComment?.R128TrackGain}");
    Console.WriteLine($"R128 Album Gain: {opus.VorbisComment?.R128AlbumGain}");
}
```

### Write Opus Metadata

```csharp
using TagLibSharp2.Ogg;

var result = OggOpusFile.ReadFromFile("song.opus");
if (result.IsSuccess)
{
    var opus = result.File!;
    var vorbis = opus.VorbisComment!; // read from the OpusTags header every Opus stream has

    vorbis.Title = "My Song";
    vorbis.Artist = "My Artist";

    // Set R128 gain tags
    vorbis.SetValue("R128_TRACK_GAIN", "-512");  // -2 dB in Q7.8
    vorbis.SetValue("R128_ALBUM_GAIN", "256");   // +1 dB in Q7.8

    opus.SaveToFile();
}
```

---

## DSF Files (DSD Audio)

### Read DSF Metadata

```csharp
using TagLibSharp2.Dsf;

var result = DsfFile.ReadFromFile("song.dsf");
if (result.IsSuccess)
{
    var dsf = result.File!;

    // Metadata (via embedded ID3v2 tag)
    Console.WriteLine($"Title: {dsf.Id3v2Tag?.Title}");
    Console.WriteLine($"Artist: {dsf.Id3v2Tag?.Artist}");
    Console.WriteLine($"Album: {dsf.Id3v2Tag?.Album}");

    // DSD-specific audio properties
    var props = dsf.Properties;
    Console.WriteLine($"Sample Rate: {props?.SampleRate} Hz");
    Console.WriteLine($"DSD Format: {GetDsdFormat(props?.SampleRate)}");
    Console.WriteLine($"Channels: {props?.Channels}");
    Console.WriteLine($"Channel Type: {props?.ChannelType}");  // Mono, Stereo, FivePointOne, ...
    Console.WriteLine($"Duration: {props?.Duration}");
    Console.WriteLine($"Bits Per Sample: {props?.BitsPerSample}");
}

string GetDsdFormat(int? sampleRate) => sampleRate switch
{
    2822400 => "DSD64 (2.8 MHz)",
    5644800 => "DSD128 (5.6 MHz)",
    11289600 => "DSD256 (11.2 MHz)",
    22579200 => "DSD512 (22.5 MHz)",
    45158400 => "DSD1024 (45.1 MHz)",
    _ => "Unknown"
};
```

### Read Album Art from DSF

```csharp
using TagLibSharp2.Dsf;

var result = DsfFile.ReadFromFile("song.dsf");
if (result.IsSuccess)
{
    var dsf = result.File!;
    var pictures = dsf.Id3v2Tag?.Pictures;

    if (pictures?.Length > 0)
    {
        var cover = pictures[0];
        Console.WriteLine($"Cover: {cover.MimeType}, {cover.PictureData.Length} bytes");
        File.WriteAllBytes("cover.jpg", cover.PictureData.ToArray());
    }
}
```

### Write DSF Metadata

```csharp
using TagLibSharp2.Dsf;

var result = DsfFile.ReadFromFile("song.dsf");
if (result.IsSuccess)
{
    var dsf = result.File!;

    // Modify the tag (the first write creates an ID3v2 tag if the file has none)
    var tag = dsf.Tag!;
    tag.Title = "My DSD Song";
    tag.Artist = "My Artist";
    tag.Album = "My Album";

    // Save changes back to file
    dsf.SaveToFile();

    // Or save to a different location
    dsf.SaveToFile("output.dsf");
}
```

### Async DSF Operations

```csharp
using TagLibSharp2.Dsf;

// Async read
var result = await DsfFile.ReadFromFileAsync("song.dsf");
if (result.IsSuccess)
{
    var dsf = result.File!;
    Console.WriteLine($"Title: {dsf.Id3v2Tag?.Title}");
    Console.WriteLine($"Duration: {dsf.Properties?.Duration}");

    // Async write
    dsf.Tag!.Title = "Updated Title";
    await dsf.SaveToFileAsync();
}
```

---

## APE Tags

APE (APE v2) tags are a flexible metadata format commonly used for ReplayGain data
and with lossless audio formats. TagLibSharp2 provides standalone APE tag support.

### Parse APE Tag from File Data

```csharp
using TagLibSharp2.Ape;

// APE tags are typically located at the end of audio files
var fileData = File.ReadAllBytes("song.ape");
var result = ApeTag.Parse(fileData);

if (result.IsSuccess)
{
    var ape = result.Tag!;

    Console.WriteLine($"Title: {ape.Title}");
    Console.WriteLine($"Artist: {ape.Artist}");
    Console.WriteLine($"Album: {ape.Album}");

    // ReplayGain (commonly stored in APE tags)
    Console.WriteLine($"Track Gain: {ape.ReplayGainTrackGain}");
    Console.WriteLine($"Track Peak: {ape.ReplayGainTrackPeak}");
    Console.WriteLine($"Album Gain: {ape.ReplayGainAlbumGain}");
    Console.WriteLine($"Album Peak: {ape.ReplayGainAlbumPeak}");
}
```

### Read Custom APE Fields

```csharp
using TagLibSharp2.Ape;

var fileData = File.ReadAllBytes("song.ape");
var result = ApeTag.Parse(fileData);

if (result.IsSuccess)
{
    var ape = result.Tag!;

    // APE tags support arbitrary field names (case-insensitive)
    var customValue = ape.GetValue("MY_CUSTOM_FIELD");
    var catalogId = ape.GetValue("CATALOG");

    // MusicBrainz IDs
    Console.WriteLine($"MB Track ID: {ape.MusicBrainzTrackId}");
    Console.WriteLine($"MB Release ID: {ape.MusicBrainzReleaseId}");
}
```

### Create and Write APE Tags

```csharp
using TagLibSharp2.Ape;

// Create a new APE tag
var ape = new ApeTag();

// Set standard fields
ape.Title = "My Song";
ape.Artist = "My Artist";
ape.Album = "My Album";
ape.Year = "2024";
ape.Track = 1;
ape.Genre = "Rock";

// Set ReplayGain values
ape.ReplayGainTrackGain = "-6.50 dB";
ape.ReplayGainTrackPeak = "0.988547";
ape.ReplayGainAlbumGain = "-5.20 dB";
ape.ReplayGainAlbumPeak = "0.995123";

// Set custom fields
ape.SetValue("CATALOG", "ABC-12345");
ape.SetValue("ENCODER", "My Encoder v1.0");

// Render to binary (with optional header)
var tagData = ape.RenderWithOptions(includeHeader: true);

// Render() writes a tag read from a file with the header it was read with, and a new tag footer-only.
// Saving a Monkey's Audio, WavPack or Musepack file keeps the layout of the tag it read, and writes a new tag
// with a header.
```

### APE Tag with Binary Data (Cover Art)

```csharp
using TagLibSharp2.Ape;

var ape = new ApeTag();

// Add cover art as binary item
// APE spec requires filename prefix for binary items
var imageBytes = File.ReadAllBytes("cover.jpg");
ape.SetBinaryItem("Cover Art (Front)", "cover.jpg", imageBytes);

// Read binary item
var coverData = ape.GetBinaryItem("Cover Art (Front)");
if (coverData is not null)
{
    Console.WriteLine($"Cover filename: {coverData.Filename}");
    File.WriteAllBytes("extracted_cover.jpg", coverData.Data);
}
```

### APE Tag Properties

```csharp
using TagLibSharp2.Ape;

var ape = new ApeTag();

// Track and disc numbers support "N/M" format
ape.Track = 5;
ape.TotalTracks = 12;
ape.Disc = 1;
ape.TotalDiscs = 2;

// MusicBrainz identifiers
ape.MusicBrainzTrackId = "12345678-1234-1234-1234-123456789012";
ape.MusicBrainzReleaseId = "a1b2c3d4-5678-90ab-cdef-1234567890ab";
ape.MusicBrainzArtistId = "11111111-2222-3333-4444-555555555555";

// Item count
Console.WriteLine($"Tag contains {ape.ItemCount} items");
```

---

## Batch Operations

### Process Multiple Files

```csharp
using TagLibSharp2.Core;

var files = Directory.GetFiles("music/", "*.mp3", SearchOption.AllDirectories);

var results = await BatchProcessor.ProcessAsync(
    files,
    async (path, ct) =>
    {
        // SkipPictures reads the tags without loading embedded cover art
        var options = new MediaReadOptions { SkipPictures = true };
        var result = await MediaFile.ReadAsync(path, options, cancellationToken: ct);
        if (!result.IsSuccess) throw new InvalidDataException(result.Error); // reported as a failure

        return (Title: result.Tag?.Title, Artist: result.Tag?.Artist);
    },
    maxDegreeOfParallelism: 4,
    progress: new Progress<BatchProgress>(p =>
        Console.WriteLine($"Processing: {p.PercentComplete:F1}%"))
);

// Analyze results
var successful = results.WhereSucceeded().ToList();
var failed = results.WhereFailed().ToList();

Console.WriteLine($"Processed: {successful.Count}, Failed: {failed.Count}");
```

### Bulk Update Tags

```csharp
using TagLibSharp2.Core;
using TagLibSharp2.Mpeg;

var files = Directory.GetFiles("album/", "*.mp3");

var results = await BatchProcessor.ProcessAsync(
    files,
    async (path, ct) =>
    {
        var result = await Mp3File.ReadFromFileAsync(path, cancellationToken: ct);
        if (!result.IsSuccess) return false;

        var mp3 = result.File!;
        mp3.Album = "Corrected Album Name";
        mp3.AlbumArtist = "Various Artists";

        var save = await mp3.SaveToFileAsync(path, cancellationToken: ct);
        return save.IsSuccess;
    });

// SuccessCount() counts every file whose delegate did not throw, including the ones that returned false
Console.WriteLine($"Updated {results.Count(r => r.IsSuccess && r.Value)} files");
```

### Find Files Missing Metadata

```csharp
using TagLibSharp2.Core;
using TagLibSharp2.Mpeg;

var files = Directory.GetFiles("music/", "*.mp3", SearchOption.AllDirectories);

var missingData = await BatchProcessor.ProcessAsync(
    files,
    async (path, ct) =>
    {
        var result = await Mp3File.ReadFromFileAsync(path, cancellationToken: ct);
        var issues = new List<string>();
        if (!result.IsSuccess) { issues.Add(result.Error!); return issues; }

        var mp3 = result.File!;

        if (string.IsNullOrEmpty(mp3.Title)) issues.Add("Missing title");
        if (string.IsNullOrEmpty(mp3.Artist)) issues.Add("Missing artist");
        if (mp3.Tag!.Pictures.Length == 0) issues.Add("Missing album art");

        return issues;
    });

foreach (var item in missingData.WhereSucceeded().Where(r => r.Value!.Count > 0))
{
    Console.WriteLine($"{item.Path}:");
    foreach (var issue in item.Value!)
        Console.WriteLine($"  - {issue}");
}
```

---

## Format Conversion

### Copy Tags from MP3 to FLAC

```csharp
using TagLibSharp2.Core;
using TagLibSharp2.Mpeg;
using TagLibSharp2.Xiph;

var mp3Result = Mp3File.ReadFromFile("song.mp3");
var flacResult = FlacFile.ReadFromFile("song.flac");

if (mp3Result.IsSuccess && flacResult.IsSuccess)
{
    var sourceTag = mp3Result.File!.Id3v2Tag;
    var targetTag = flacResult.File!.Tag!; // the FLAC view: Vorbis comment and PICTURE blocks

    if (sourceTag is not null)
    {
        // Copy all metadata
        sourceTag.CopyTo(targetTag);

        // Or copy selectively
        sourceTag.CopyTo(targetTag,
            TagCopyOptions.Basic |
            TagCopyOptions.Extended |
            TagCopyOptions.Pictures);
    }

    flacResult.File.SaveToFile();
}
```

### Copy Tags Preserving Existing Values

```csharp
using TagLibSharp2.Id3.Id3v2;

// CopyTo only overwrites non-null source values
var sourceTag = new Id3v2Tag { Title = "New Title" };
var targetTag = new Id3v2Tag {
    Title = "Old Title",
    Artist = "Existing Artist"  // Will be preserved
};

sourceTag.CopyTo(targetTag);

Console.WriteLine(targetTag.Title);   // "New Title"
Console.WriteLine(targetTag.Artist);  // "Existing Artist"
```

---

## Advanced Patterns

### Validate Tags Before Saving

<!-- doc-test: fragment -->
```csharp
using TagLibSharp2.Core;

var tag = mp3.Id3v2Tag!;
var validation = tag.Validate();

if (!validation.IsValid)
{
    Console.WriteLine("Validation issues found:");
    foreach (var issue in validation.AllIssues)
    {
        var icon = issue.Severity switch {
            ValidationSeverity.Error => "[ERROR]",
            ValidationSeverity.Warning => "[WARN]",
            _ => "[INFO]"
        };
        Console.WriteLine($"{icon} {issue.Field}: {issue.Message}");
    }

    if (validation.HasErrors)
    {
        Console.WriteLine("Cannot save - fix errors first");
        return;
    }
}

// Safe to save
mp3.SaveToFile();
```

### Work with Chapters (Podcasts/Audiobooks)

<!-- doc-test: fragment -->
```csharp
using TagLibSharp2.Id3.Id3v2.Frames;

var tag = mp3.Id3v2Tag!;

// Read chapters (CHAP frames)
var chapters = tag.ChapterFrames;
foreach (var chapter in chapters)
{
    Console.WriteLine($"Chapter: {chapter.ElementId}");
    Console.WriteLine($"  Start: {chapter.StartTimeMs}ms");
    Console.WriteLine($"  End: {chapter.EndTimeMs}ms");
    if (chapter.Title is not null)
        Console.WriteLine($"  Title: {chapter.Title}");
}

// Add a chapter
var newChapter = new ChapterFrame(
    elementId: "chp01",
    startTimeMs: 0,
    endTimeMs: 300000)  // 5 minutes
{
    Title = "Introduction"  // stored as a TIT2 sub-frame
};
tag.AddChapter(newChapter);

// A save keeps every sub-frame a chapter was read with (subtitle, link, image, unknown frames), not only its title
```

MP4, M4A and M4B files (audiobooks) keep chapters in a QuickTime chapter track and a Nero `chpl` box.
`Mp4File.Chapters` reads them and replaces both on save:

```csharp
using TagLibSharp2.Mp4;

var result = Mp4File.ReadFromFile("book.m4b");
if (!result.IsSuccess)
    return;

var m4b = result.File!;

// Read chapters: start time, title, and the derived end time
foreach (var chapter in m4b.Chapters)
    Console.WriteLine($"{chapter.StartTime} - {chapter.EndTime}: {chapter.Title}");

// Replace the whole list (it is sorted by start time on assignment)
m4b.Chapters = [
    new Mp4Chapter(TimeSpan.Zero, "Opening Credits"),
    new Mp4Chapter(TimeSpan.FromMinutes(1), "Chapter 1"),
    new Mp4Chapter(TimeSpan.FromMinutes(42.5), "Chapter 2"),
];

// Or remove every chapter
// m4b.Chapters = [];

var save = m4b.SaveToFile();
if (!save.IsSuccess)
    Console.WriteLine(save.Error); // e.g. a chapter track whose samples sit in movie fragments
```

### Work with Matroska/WebM Chapters

```csharp
using TagLibSharp2.Matroska;

var mkv = MatroskaFile.ReadFromFile("movie.mkv").File!;

// Editions hold chapter atoms, which can nest. Times are nanoseconds, not scaled by TimestampScale.
foreach (var edition in mkv.Chapters.Editions)
    foreach (var chapter in edition.Chapters)
        Console.WriteLine($"{chapter.Start} {chapter.Title} ({chapter.Displays.Count} displays)");

// Add and edit (RemoveChapter on an edition or chapter, and RemoveEdition, remove).
// New chapters and editions get random nonzero UIDs. A chapter read without a ChapterUID reads Uid 0,
// and setting Uid to 0 means "no UID yet": a save that writes the chapter gives it one.
var intro = mkv.Chapters.AddChapter(TimeSpan.Zero, TimeSpan.FromMinutes(2), "Introduction");
intro.AddChapter(TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(60), "Opening titles");
mkv.Chapters.DefaultEdition!.Chapters[0].Title = "Cold open";

// Chapter titles never become mkv.Tag.Title. A save that does not change the
// chapters keeps the original Chapters bytes. A WebM save writes only the chapter elements WebM
// supports, so hidden and disabled flags are dropped there. A chapter that ends before it starts,
// or a lowest-level chapter without an end in an ordered edition, fails the save (RFC 9559 section 20.2),
// as does one past the 65,536 elements a read models inside Chapters (about 9,300 titled chapters).
mkv.SaveToFile();
```

### Work with Synchronized Lyrics

<!-- doc-test: fragment -->
```csharp
using TagLibSharp2.Id3.Id3v2;
using TagLibSharp2.Id3.Id3v2.Frames;

var tag = mp3.Id3v2Tag!;

// Read synchronized lyrics
var syncLyrics = tag.GetSyncLyrics();
if (syncLyrics is not null)
{
    foreach (var item in syncLyrics.SyncItems)
    {
        Console.WriteLine($"[{item.Timestamp}ms] {item.Text}");
    }
}

// Add synchronized lyrics
var newLyrics = new SyncLyricsFrame
{
    Encoding = TextEncodingType.Utf8,  // ID3v2.4; in an ID3v2.3 tag it is written as ISO-8859-1 or UTF-16
    Language = "eng",
    ContentType = SyncLyricsType.Lyrics,
    Description = "Lyrics"
};

newLyrics.AddSyncItem("First line", 0);
newLyrics.AddSyncItem("Second line", 3000);
tag.AddSyncLyrics(newLyrics);
```

### Access Popularimeter (Ratings/Play Counts)

<!-- doc-test: fragment -->
```csharp
using TagLibSharp2.Id3.Id3v2.Frames;

var tag = mp3.Id3v2Tag!;

// Read ratings
var popm = tag.GetPopularimeter("my-email@example.com");
if (popm is not null)
{
    Console.WriteLine($"Rating: {popm.Rating}/255");
    Console.WriteLine($"Play Count: {popm.PlayCount}");
}

// Simple rating access (the first POPM frame, whatever its email)
Console.WriteLine($"Rating: {tag.Rating}");

// Add/update rating (creates a POPM frame with a default email when there is none)
tag.Rating = 200;  // ~4 stars
tag.SetPopularimeter("my-email@example.com", rating: 255, playCount: 12);
```

### Safe Async Pattern

```csharp
using TagLibSharp2.Mpeg;

async Task ProcessFileAsync(string path, CancellationToken ct)
{
    try
    {
        var result = await Mp3File.ReadFromFileAsync(path, cancellationToken: ct);
        if (!result.IsSuccess)
        {
            Console.WriteLine($"Failed to read: {result.Error}");
            return;
        }

        var mp3 = result.File!;
        mp3.Title = "Updated";

        var save = await mp3.SaveToFileAsync(path, cancellationToken: ct);
        if (!save.IsSuccess)
            Console.WriteLine($"Failed to save: {save.Error}");
    }
    catch (OperationCanceledException)
    {
        Console.WriteLine("Operation cancelled");
    }
}

// Usage with timeout
using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
await ProcessFileAsync("song.mp3", cts.Token);
```

### Testable Code with IFileSystem

<!-- doc-test: skip MSTest test code, shown outside a test project -->
```csharp
// Production code uses default file system
public class TagService
{
    readonly IFileSystem _fileSystem;

    public TagService(IFileSystem? fileSystem = null)
    {
        _fileSystem = fileSystem ?? DefaultFileSystem.Instance;
    }

    public async Task<string?> GetTitleAsync(string path)
    {
        var result = await Mp3File.ReadFromFileAsync(path, _fileSystem);
        return result.IsSuccess ? result.File!.Title : null;
    }
}

// Test code passes a fake IFileSystem (MockFileSystem and CreateTestMp3 are your own test helpers)
[TestMethod]
public async Task GetTitle_ValidFile_ReturnsTitle()
{
    var mockFs = new MockFileSystem();
    mockFs.AddFile("test.mp3", CreateTestMp3("Test Title"));

    var service = new TagService(mockFs);

    var title = await service.GetTitleAsync("test.mp3");

    Assert.AreEqual("Test Title", title);
}
```
