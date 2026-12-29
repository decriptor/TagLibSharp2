# Core Types Reference

This document covers the foundational types in `TagLibSharp2.Core`.

## BinaryData

Immutable wrapper for binary data with parsing utilities.

### Creation

<!-- doc-test: fragment -->
```csharp
// From byte array (copies the array)
var data = new BinaryData(new byte[] { 0x49, 0x44, 0x33 });

// From span (copies data)
Span<byte> span = stackalloc byte[] { 0x49, 0x44, 0x33 };
var data = new BinaryData(span);

// With fill value
var zeros = new BinaryData(10);           // 10 zero bytes
var filled = new BinaryData(10, 0xFF);    // 10 bytes of 0xFF

// Empty instance
var empty = BinaryData.Empty;
```

### Properties

| Property | Type | Description |
|----------|------|-------------|
| `Length` | `int` | Number of bytes |
| `Count` | `int` | Alias for Length (IReadOnlyCollection) |
| `IsEmpty` | `bool` | True if length is zero |
| `Span` | `ReadOnlySpan<byte>` | Zero-copy span view |
| `Memory` | `ReadOnlyMemory<byte>` | Memory view |
| `this[int]` | `byte` | Indexer for byte access |
| `this[Range]` | `BinaryData` | Range indexer (allocates) |

### Slicing

> **Note**: `Slice()` allocates a new `BinaryData`. For zero-copy views, use `.Span` directly.

```csharp
using TagLibSharp2.Core;

var data = new BinaryData(new byte[] { 0, 1, 2, 3, 4, 5 });

// Slice from offset (allocates new BinaryData)
var tail = data.Slice(2);           // [2, 3, 4, 5]

// Slice with length (allocates)
var mid = data.Slice(1, 3);         // [1, 2, 3]

// Via Span (zero-copy, preferred for parsing)
ReadOnlySpan<byte> view = data.Span.Slice(2, 2);  // [2, 3]

// Range syntax (allocates)
var range = data[1..4];             // [1, 2, 3]
```

### Search

<!-- doc-test: fragment -->
```csharp
var data = new BinaryData(new byte[] { 0, 1, 2, 1, 2, 3 });

// Find first occurrence
int pos = data.IndexOf(new byte[] { 1, 2 });       // 1

// Find with start offset
int pos = data.IndexOf(new byte[] { 1, 2 }, 2);    // 3

// Find last occurrence
int pos = data.LastIndexOf(new byte[] { 1, 2 });   // 3

// Contains check
bool found = data.Contains(new byte[] { 2, 3 });   // true
bool hasByte = data.Contains((byte)0x02);          // true

// Prefix/suffix checks
bool starts = data.StartsWith(new byte[] { 0, 1 }); // true
bool ends = data.EndsWith(new byte[] { 2, 3 });     // true
```

### Integer Conversions

All methods support an optional `offset` parameter (default 0).

| Method | Returns | Description |
|--------|---------|-------------|
| `ToUInt16BE(offset)` | `ushort` | Big-endian 16-bit unsigned |
| `ToUInt16LE(offset)` | `ushort` | Little-endian 16-bit unsigned |
| `ToUInt32BE(offset)` | `uint` | Big-endian 32-bit unsigned |
| `ToUInt32LE(offset)` | `uint` | Little-endian 32-bit unsigned |
| `ToUInt64BE(offset)` | `ulong` | Big-endian 64-bit unsigned |
| `ToUInt64LE(offset)` | `ulong` | Little-endian 64-bit unsigned |
| `ToInt16BE(offset)` | `short` | Big-endian 16-bit signed |
| `ToInt16LE(offset)` | `short` | Little-endian 16-bit signed |
| `ToInt32BE(offset)` | `int` | Big-endian 32-bit signed |
| `ToInt32LE(offset)` | `int` | Little-endian 32-bit signed |
| `ToInt64BE(offset)` | `long` | Big-endian 64-bit signed |
| `ToInt64LE(offset)` | `long` | Little-endian 64-bit signed |
| `ToUInt24BE(offset)` | `uint` | Big-endian 24-bit unsigned |
| `ToSyncSafeUInt32(offset)` | `uint` | ID3v2 syncsafe integer |

```csharp
using TagLibSharp2.Core;

var data = new BinaryData(new byte[] { 0x00, 0x00, 0x01, 0x00 });

uint valueBE = data.ToUInt32BE();   // 256 (0x00000100)
uint valueLE = data.ToUInt32LE();   // 65536 (0x00010000)
```

### String Conversions

<!-- doc-test: fragment -->
```csharp
using System.Text;

// Convenience methods
string latin1 = data.ToStringLatin1();
string utf8 = data.ToStringUtf8();
string utf16 = data.ToStringUtf16();

// With encoding
string text = data.ToString(Encoding.UTF8);

// Null-terminated (stops at first null)
string terminated = data.ToStringLatin1NullTerminated();
string terminated = data.ToStringUtf8NullTerminated();
string terminated = data.ToStringUtf16NullTerminated();

// For offset/length, use Slice first
string partial = data.Slice(4, 10).ToStringUtf8();
```

### Manipulation (Returns New BinaryData)

<!-- doc-test: fragment -->
```csharp
// Padding
var padded = data.PadRight(10, 0x00);    // Pad to 10 bytes on right
var padded = data.PadLeft(10, 0x00);     // Pad to 10 bytes on left

// Trimming
var trimmed = data.TrimEnd(0x00);        // Remove trailing zeros
var trimmed = data.TrimStart(0x00);      // Remove leading zeros
var trimmed = data.Trim(0x00);           // Remove both ends

// Resize
var resized = data.Resize(20, 0x00);     // Resize to 20 bytes, pad with zeros

// Concatenation
var combined = data1.Add(data2);
var combined = BinaryData.Concat(data1, data2, data3);
var combined = data1 + data2;            // Operator overload
```

### Hex Conversion

<!-- doc-test: fragment -->
```csharp
// To hex string
string hex = data.ToHexString();         // "0102030405"; bytes AB CD give "abcd"
string hex = data.ToHexStringUpper();    // "0102030405"; bytes AB CD give "ABCD"

// From hex string
var data = BinaryData.FromHexString("0102030405");
```

### CRC Computation

<!-- doc-test: fragment -->
```csharp
uint crc32 = data.ComputeCrc32();
byte crc8 = data.ComputeCrc8();
ushort crc16 = data.ComputeCrc16Ccitt();
```

### Static Factories

| Method | Bytes | Description |
|--------|-------|-------------|
| `FromUInt16BE(value)` | 2 | Big-endian unsigned 16-bit |
| `FromUInt16LE(value)` | 2 | Little-endian unsigned 16-bit |
| `FromUInt32BE(value)` | 4 | Big-endian unsigned 32-bit |
| `FromUInt32LE(value)` | 4 | Little-endian unsigned 32-bit |
| `FromUInt64BE(value)` | 8 | Big-endian unsigned 64-bit |
| `FromUInt64LE(value)` | 8 | Little-endian unsigned 64-bit |
| `FromInt16BE(value)` | 2 | Big-endian signed 16-bit |
| `FromInt16LE(value)` | 2 | Little-endian signed 16-bit |
| `FromInt32BE(value)` | 4 | Big-endian signed 32-bit |
| `FromInt32LE(value)` | 4 | Little-endian signed 32-bit |
| `FromInt64BE(value)` | 8 | Big-endian signed 64-bit |
| `FromInt64LE(value)` | 8 | Little-endian signed 64-bit |
| `FromUInt24BE(value)` | 3 | Big-endian 24-bit |
| `FromSyncSafeUInt32(value)` | 4 | ID3v2 syncsafe |
| `FromStringLatin1(value)` | varies | Latin-1 encoded |
| `FromStringUtf8(value)` | varies | UTF-8 encoded |
| `FromStringUtf16(value, bom)` | varies | UTF-16 with optional BOM |
| `FromHexString(hex)` | varies | From hex string |

### Exceptions

| Exception | Condition |
|-----------|-----------|
| `ArgumentOutOfRangeException` | Negative length in constructor |
| `IndexOutOfRangeException` | Indexer (`data[i]`) out of bounds |
| `ArgumentOutOfRangeException` | Offset or length out of bounds in `Slice` and the `To*` readers |
| `ArgumentOutOfRangeException` | Syncsafe value > 0x0FFFFFFF |
| `ArgumentOutOfRangeException` | 24-bit value > 0xFFFFFF |
| `FormatException` | Invalid hex string |

---

## BinaryDataBuilder

Mutable builder for constructing `BinaryData` instances.

`BinaryDataBuilder` is `IDisposable`. A buffer of 1 KB or more is rented from `ArrayPool<byte>.Shared`, both at construction and when the builder grows, and `Dispose` (or `Reset`) returns it to the pool. Dispose a builder when you are done with it, with `using`. A disposed builder can still be used; it allocates a new buffer.

### Creation

```csharp
using TagLibSharp2.Core;

// Default capacity (256 bytes)
using var builder = new BinaryDataBuilder();

// Custom initial capacity (recommended when size is known). 1 KB or more is rented from ArrayPool.
using var pooled = new BinaryDataBuilder(1024);
```

### Properties

| Property | Type | Description |
|----------|------|-------------|
| `Length` | `int` | Current data length |
| `Capacity` | `int` | Buffer capacity |
| `Span` | `ReadOnlySpan<byte>` | View of current data |
| `Memory` | `ReadOnlyMemory<byte>` | Memory view |
| `this[int]` | `byte` | Get/set byte at index |

### Adding Data

All `Add*` methods return `this` for fluent chaining.

<!-- doc-test: fragment -->
```csharp
using var builder = new BinaryDataBuilder();
builder
    .Add(0x49)                          // Single byte
    .Add(0x44, 0x33)                    // Multiple bytes (params)
    .Add(existingData.Span)             // From span
    .Add(otherBinaryData);              // From BinaryData
```

### Adding Integers

| Method | Bytes | Description |
|--------|-------|-------------|
| `AddUInt16BE(value)` | 2 | Big-endian unsigned 16-bit |
| `AddUInt16LE(value)` | 2 | Little-endian unsigned 16-bit |
| `AddUInt32BE(value)` | 4 | Big-endian unsigned 32-bit |
| `AddUInt32LE(value)` | 4 | Little-endian unsigned 32-bit |
| `AddUInt64BE(value)` | 8 | Big-endian unsigned 64-bit |
| `AddUInt64LE(value)` | 8 | Little-endian unsigned 64-bit |
| `AddInt16BE(value)` | 2 | Big-endian signed 16-bit |
| `AddInt16LE(value)` | 2 | Little-endian signed 16-bit |
| `AddInt32BE(value)` | 4 | Big-endian signed 32-bit |
| `AddInt32LE(value)` | 4 | Little-endian signed 32-bit |
| `AddInt64BE(value)` | 8 | Big-endian signed 64-bit |
| `AddInt64LE(value)` | 8 | Little-endian signed 64-bit |
| `AddUInt24BE(value)` | 3 | Big-endian 24-bit (max 0xFFFFFF) |
| `AddUInt24LE(value)` | 3 | Little-endian 24-bit (max 0xFFFFFF) |
| `AddSyncSafeUInt32(value)` | 4 | ID3v2 syncsafe (max 0x0FFFFFFF) |

### Adding Strings

<!-- doc-test: fragment -->
```csharp
builder
    .AddStringLatin1("ISO-8859-1 text")
    .AddStringUtf8("UTF-8 text")
    .AddStringUtf16("UTF-16 text", includeBom: true);

// Null-terminated variants
builder
    .AddStringLatin1NullTerminated("text")   // + 0x00
    .AddStringUtf8NullTerminated("text")     // + 0x00
    .AddStringUtf16NullTerminated("text");   // + 0x00 0x00
```

### Fill Operations

<!-- doc-test: fragment -->
```csharp
builder
    .AddZeros(10)           // 10 zero bytes
    .AddFill(0xFF, 16);     // 16 bytes of 0xFF
```

### Insert and Remove

<!-- doc-test: fragment -->
```csharp
// Insert at position (shifts existing data)
builder.Insert(0, new BinaryData(header));

// Remove range
builder.RemoveRange(index: 4, count: 2);
```

### Buffer Management

<!-- doc-test: fragment -->
```csharp
// Pre-allocate capacity
builder.EnsureCapacity(1024);

// Clear data, keep buffer
builder.Clear();

// Clear data, release buffer (resets to zero capacity)
builder.Reset();
```

### Output

<!-- doc-test: fragment -->
```csharp
// Get immutable BinaryData (copies current contents)
BinaryData result = builder.ToBinaryData();

// Get byte array copy
byte[] array = builder.ToArray();
```

### Exceptions

| Exception | Condition |
|-----------|-----------|
| `ArgumentOutOfRangeException` | Negative capacity in constructor |
| `ArgumentOutOfRangeException` | Index out of bounds |
| `ArgumentOutOfRangeException` | Syncsafe value > 0x0FFFFFFF |
| `ArgumentOutOfRangeException` | 24-bit value > 0xFFFFFF |
| `ArgumentNullException` | Null encoding in AddString |
| `InvalidOperationException` | Size would exceed max array length |

---

## Performance Characteristics

### Allocation Behavior

| Operation | Allocates? | Notes |
|-----------|-----------|-------|
| `new BinaryData(byte[])` | **Yes** | Copies the array |
| `new BinaryData(ReadOnlySpan<byte>)` | **Yes** | Copies to new array |
| `data.Span` | No | Zero-copy view |
| `data.Slice(...)` | **Yes** | Creates new BinaryData with copied data |
| `data.ToString(...)` | **Yes** | Always allocates string |
| `builder.Add(...)` | Maybe | May trigger buffer growth |
| `builder.ToBinaryData()` | **Yes** | Copies current contents |

### Zero-Allocation Parsing Pattern

<!-- doc-test: fragment -->
```csharp
// Wrap the file bytes - the constructor copies the array once
var data = new BinaryData(fileBytes);

// Parse using Span (zero allocations)
var span = data.Span;
bool isId3 = span[..3].SequenceEqual("ID3"u8);
byte majorVersion = span[3];
byte minorVersion = span[4];
byte flags = span[5];
uint size = data.ToSyncSafeUInt32(6);

// Only allocate when storing final results
var tagData = data.Slice(10, (int)size);
```

---

## Real-World Examples

### ID3v2 Header

```csharp
using TagLibSharp2.Core;

BinaryData CreateId3v2Header(uint tagSize)
{
    using var builder = new BinaryDataBuilder();
    return builder
        .Add(0x49, 0x44, 0x33)      // "ID3" magic
        .Add(0x04, 0x00)            // Version 2.4.0
        .Add(0x00)                  // Flags
        .AddSyncSafeUInt32(tagSize) // Tag size (syncsafe)
        .ToBinaryData();
}
```

### Vorbis Comment

```csharp
using System.Text;
using TagLibSharp2.Core;

BinaryData CreateVorbisComment(string vendor, string[] comments)
{
    var vendorBytes = Encoding.UTF8.GetByteCount(vendor);
    using var builder = new BinaryDataBuilder();
    builder
        .AddUInt32LE((uint)vendorBytes)  // Vendor string length
        .AddStringUtf8(vendor)
        .AddUInt32LE((uint)comments.Length);  // Number of comments

    foreach (var comment in comments)
    {
        var commentBytes = Encoding.UTF8.GetByteCount(comment);
        builder
            .AddUInt32LE((uint)commentBytes)
            .AddStringUtf8(comment);
    }

    return builder.ToBinaryData();
}
```

### FLAC StreamInfo

```csharp
using TagLibSharp2.Core;

BinaryData CreateStreamInfoBlock(
    ushort minBlockSize,
    ushort maxBlockSize,
    uint minFrameSize,
    uint maxFrameSize)
{
    using var builder = new BinaryDataBuilder();
    return builder
        .AddUInt16BE(minBlockSize)
        .AddUInt16BE(maxBlockSize)
        .AddUInt24BE(minFrameSize)
        .AddUInt24BE(maxFrameSize)
        // ... additional fields
        .ToBinaryData();
}
```

### Parsing Binary Data (Zero-Allocation)

```csharp
using TagLibSharp2.Core;

(int Major, int Minor, uint Size) ParseId3v2Header(BinaryData header)
{
    // Validate magic using Span (zero-allocation)
    if (!header.Span[..3].SequenceEqual("ID3"u8))
        throw new FormatException("Not an ID3v2 header");

    byte majorVersion = header[3];
    byte minorVersion = header[4];
    byte flags = header[5];
    uint size = header.ToSyncSafeUInt32(6);

    return (majorVersion, minorVersion, size);
}
```

---

## IPicture Interface

Interface for picture/image data in media files. Implemented by format-specific classes like `PictureFrame` (ID3v2) and `FlacPicture` (FLAC).

### Properties

| Property | Type | Description |
|----------|------|-------------|
| `MimeType` | `string` | MIME type (e.g., "image/jpeg", "image/png") |
| `PictureType` | `PictureType` | Purpose of the image (FrontCover, BackCover, etc.) |
| `Description` | `string` | Picture description text |
| `PictureData` | `BinaryData` | Raw image bytes |

### Usage

<!-- doc-test: fragment -->
```csharp
// Access pictures from any tag type
IPicture[] pictures = tag.Pictures;

foreach (var pic in pictures)
{
    Console.WriteLine($"Type: {pic.PictureType}");
    Console.WriteLine($"MIME: {pic.MimeType}");
    Console.WriteLine($"Size: {pic.PictureData.Length} bytes");
}

// Set pictures (accepts any IPicture implementation)
tag.Pictures = new IPicture[] { myPicture };
```

---

## Picture Abstract Class

Base class implementing `IPicture` with shared helper methods.

### Static Methods

| Method | Description |
|--------|-------------|
| `DetectMimeType(data, filePath?)` | Detects MIME type from magic bytes or file extension |

### Instance Methods

| Method | Description |
|--------|-------------|
| `SaveToFile(path)` | Saves picture data to a file |
| `ToStream()` | Returns picture data as a MemoryStream |

### MIME Type Detection

<!-- doc-test: fragment -->
```csharp
// Detect from data
byte[] imageData = File.ReadAllBytes("cover.jpg");
string mime = Picture.DetectMimeType(imageData);  // "image/jpeg"

// With file path fallback
string mime = Picture.DetectMimeType(data, "cover.unknown");
```

Magic bytes identify JPEG, PNG, GIF, BMP and WebP (RIFF data whose form type at offset 8 is `WEBP`; WAV, AVI and other RIFF forms are not WebP). When they match none, the file extension is used: `.jpg`, `.jpeg`, `.png`, `.gif`, `.bmp`, `.webp`, `.tif` or `.tiff`. Anything else is `application/octet-stream`.

---

## PictureType Enum

Standard picture types from ID3v2 and FLAC specifications.

| Value | Name | Description |
|-------|------|-------------|
| 0x00 | Other | Other picture type |
| 0x01 | FileIcon | 32x32 file icon (PNG only) |
| 0x02 | OtherFileIcon | Other file icon |
| 0x03 | FrontCover | Album front cover |
| 0x04 | BackCover | Album back cover |
| 0x05 | LeafletPage | Leaflet page |
| 0x06 | Media | Media (e.g., CD label) |
| 0x07 | LeadArtist | Lead artist/performer |
| 0x08 | Artist | Artist/performer |
| 0x09 | Conductor | Conductor |
| 0x0A | Band | Band/Orchestra |
| 0x0B | Composer | Composer |
| 0x0C | Lyricist | Lyricist/text writer |
| 0x0D | RecordingLocation | Recording location |
| 0x0E | DuringRecording | During recording |
| 0x0F | DuringPerformance | During performance |
| 0x10 | MovieScreenCapture | Movie/video screen capture |
| 0x11 | ColouredFish | A bright coloured fish |
| 0x12 | Illustration | Illustration |
| 0x13 | BandLogo | Band/artist logotype |
| 0x14 | PublisherLogo | Publisher/studio logotype |

---

## IMediaProperties Interface

Interface for audio/video stream properties. Implemented by `AudioProperties` struct and format-specific classes.

### Properties

| Property | Type | Description |
|----------|------|-------------|
| `Duration` | `TimeSpan` | Duration of the media (`TimeSpan.Zero` if unknown, including a duration a `TimeSpan` cannot hold) |
| `Bitrate` | `int` | Bitrate in kbps (0 if unknown or too large for an `int`) |
| `SampleRate` | `int` | Sample rate in Hz (0 if unknown or past `int.MaxValue`) |
| `BitsPerSample` | `int` | Bit depth (0 for lossy formats) |
| `Channels` | `int` | Number of audio channels |
| `Codec` | `string?` | Codec name (e.g., "FLAC", "MP3") |

### Usage

```csharp
using TagLibSharp2.Core;

// Access through IMediaFile interface
using var file = MediaFile.Read("song.flac").GetFileAs<IMediaFile>();
IMediaProperties? props = file?.AudioProperties;

if (props is not null)
{
    Console.WriteLine($"Duration: {props.Duration}");
    Console.WriteLine($"Sample Rate: {props.SampleRate} Hz");
    Console.WriteLine($"Bitrate: {props.Bitrate} kbps");
    Console.WriteLine($"Codec: {props.Codec}");
}
```

---

## AudioProperties Struct

Immutable value type representing audio stream properties. Implements `IMediaProperties`.

### Definition

<!-- doc-test: skip the library's own declaration -->
```csharp
public readonly record struct AudioProperties(
    TimeSpan Duration,
    int Bitrate,
    int SampleRate,
    int BitsPerSample,
    int Channels,
    string? Codec = null) : IMediaProperties
```

### Properties

| Property | Type | Description |
|----------|------|-------------|
| `Duration` | `TimeSpan` | Audio duration (`TimeSpan.Zero` if unknown) |
| `Bitrate` | `int` | Bitrate in kbps (0 if unknown or too large for an `int`) |
| `SampleRate` | `int` | Sample rate in Hz (0 if unknown or past `int.MaxValue`) |
| `BitsPerSample` | `int` | Bit depth |
| `Channels` | `int` | Channel count |
| `Codec` | `string?` | Codec name |
| `IsValid` | `bool` | True if Duration > 0 and SampleRate > 0 |

### Static Members

| Member | Description |
|--------|-------------|
| `Empty` | Returns a default (empty) instance |
| `FromFlac(...)` | Creates from FLAC stream info and, for the bitrate, the length of the frames |
| `FromVorbis(...)` | Creates from Vorbis identification header |
| `FromOpus(...)` | Creates from Opus identification header |
| `FromDsf(...)` | Creates from DSF (DSD) file info |
| `FromDff(...)` | Creates from DFF (DSDIFF) file info |

### Usage

```csharp
using TagLibSharp2.Core;

// Create directly
var props = new AudioProperties(
    Duration: TimeSpan.FromMinutes(3.5),
    Bitrate: 320,
    SampleRate: 44100,
    BitsPerSample: 16,
    Channels: 2,
    Codec: "MP3");

// Check validity
if (props.IsValid)
    Console.WriteLine($"Duration: {props.Duration:mm\\:ss}");

// Create for FLAC; the bitrate is the bytes of the frames over the duration
var flacProps = AudioProperties.FromFlac(
    totalSamples: 10584000,
    sampleRate: 44100,
    bitsPerSample: 16,
    channels: 2,
    audioBytes: 26_000_000);
```

### Performance Note

`AudioProperties` is a `readonly record struct`, meaning:
- Zero heap allocations when stored as a field or local variable
- Value semantics (copied on assignment)
- Equality based on all property values

---

## VideoProperties Struct

Immutable value type representing video stream properties.

### Definition

<!-- doc-test: skip the library's own declaration -->
```csharp
public readonly record struct VideoProperties(
    TimeSpan Duration,
    int Width,
    int Height,
    int Bitrate,
    double FrameRate,
    string? Codec = null)
```

### Properties

| Property | Type | Description |
|----------|------|-------------|
| `Duration` | `TimeSpan` | Video duration |
| `Width` | `int` | Frame width in pixels |
| `Height` | `int` | Frame height in pixels |
| `Bitrate` | `int` | Bitrate in kbps |
| `FrameRate` | `double` | Frames per second |
| `Codec` | `string?` | Codec name (e.g., "H.264", "VP9") |
| `Rotation` | `int` | Clockwise rotation in degrees (0-359) a player should apply; init-only, not in the constructor. Read from the MP4/QuickTime track matrix and Matroska `ProjectionPoseRoll`; 0 for other formats |
| `IsValid` | `bool` | True if Width > 0 and Height > 0 |

### Static Members

| Member | Description |
|--------|-------------|
| `Empty` | Returns a default (empty) instance |

### Usage

```csharp
using TagLibSharp2.Core;

var video = new VideoProperties(
    Duration: TimeSpan.FromMinutes(90),
    Width: 1920,
    Height: 1080,
    Bitrate: 5000,
    FrameRate: 23.976,
    Codec: "H.264");

Console.WriteLine($"Resolution: {video.Width}x{video.Height}");
Console.WriteLine($"Frame rate: {video.FrameRate:F2} fps");
```

---

## ImageProperties Struct

Immutable value type representing image properties.

### Definition

<!-- doc-test: skip the library's own declaration -->
```csharp
public readonly record struct ImageProperties(
    int Width,
    int Height,
    int ColorDepth = 0,
    string? Format = null)
```

### Properties

| Property | Type | Description |
|----------|------|-------------|
| `Width` | `int` | Image width in pixels |
| `Height` | `int` | Image height in pixels |
| `ColorDepth` | `int` | Bits per pixel (24 for RGB, 32 for RGBA) |
| `Format` | `string?` | Image format (e.g., "JPEG", "PNG") |
| `IsValid` | `bool` | True if Width > 0 and Height > 0 |

### Static Members

| Member | Description |
|--------|-------------|
| `Empty` | Returns a default (empty) instance |

### Usage

```csharp
using TagLibSharp2.Core;

var image = new ImageProperties(
    Width: 3000,
    Height: 3000,
    ColorDepth: 24,
    Format: "JPEG");

Console.WriteLine($"Size: {image.Width}x{image.Height}");
Console.WriteLine($"Color depth: {image.ColorDepth} bpp");
```

---

## MediaTypes Enum

Flags enum indicating types of media content in a file.

### Definition

<!-- doc-test: skip the library's own declaration -->
```csharp
[Flags]
public enum MediaTypes
{
    None = 0,
    Audio = 1 << 0,   // 1
    Video = 1 << 1,   // 2
    Image = 1 << 2    // 4
}
```

### Values

| Value | Description |
|-------|-------------|
| `None` | No media content |
| `Audio` | Contains audio stream(s) |
| `Video` | Contains video stream(s) |
| `Image` | Contains image content |

### Usage

<!-- doc-test: fragment -->
```csharp
MediaTypes types = file.MediaTypes;

if (types.HasFlag(MediaTypes.Audio))
    Console.WriteLine("Has audio");

if (types.HasFlag(MediaTypes.Video))
    Console.WriteLine("Has video");

// Check for multiple types
if (types == (MediaTypes.Audio | MediaTypes.Video))
    Console.WriteLine("Audio+Video container");
```

---

## IMediaFile Interface

Interface for media file containers with tags and properties.

### Properties

| Property | Type | Description |
|----------|------|-------------|
| `Tag` | `Tag?` | Primary metadata tag. On a tagless audio or video file this is an empty view, not null; the first value written creates the format's tag. Null after `Dispose`, and for still images with no text store |
| `AudioProperties` | `IMediaProperties?` | Audio stream properties |
| `VideoProperties` | `VideoProperties?` | Video stream properties |
| `ImageProperties` | `ImageProperties?` | Image properties |
| `MediaTypes` | `MediaTypes` | Types of media in the file |
| `SourcePath` | `string?` | File path if read from disk |
| `Format` | `MediaFormat` | Detected file format |
| `PicturesLoaded` | `bool` | False when the file was read with `MediaReadOptions.SkipPictures` (a still image returns true) |

### Usage

```csharp
using TagLibSharp2.Core;

using var file = MediaFile.Read("song.flac").GetFileAs<IMediaFile>();
if (file is null)
    return;

// Access tag metadata (an empty view when the file has no tag)
if (file.Tag is not null)
{
    Console.WriteLine($"Title: {file.Tag.Title}");
    Console.WriteLine($"Artist: {file.Tag.Artist}");
}

// Check media types
if (file.MediaTypes.HasFlag(MediaTypes.Audio))
{
    var props = file.AudioProperties;
    if (props is not null)
        Console.WriteLine($"Duration: {props.Duration:mm\\:ss}");
}

// Format detection
Console.WriteLine($"Format: {file.Format}");
```

### Supported Formats

| Format | Audio | Video | Image |
|--------|:-----:|:-----:|:-----:|
| FLAC | ✓ | | |
| MP3 | ✓ | | |
| Raw AAC (ADTS/ADIF) | ✓ | | |
| Ogg Vorbis | ✓ | | |
| Ogg Opus | ✓ | | |
| Ogg FLAC | ✓ | | |
| WAV | ✓ | | |
| AIFF | ✓ | | |
| MP4/M4A (including Audible .aax) | ✓ | ✓ | |
| ASF/WMA | ✓ | | |
| DSF (DSD) | ✓ | | |
| DFF (DSDIFF) | ✓ | | |
| Monkey's Audio | ✓ | | |
| WavPack | ✓ | | |
| Musepack | ✓ | | |
| Audible .aa | ✓ | | |
| Matroska/WebM | ✓ | ✓ | |
| MPEG program stream / video elementary stream | ✓ | ✓ | |
| AVI | ✓ | ✓ | |
| JPEG, PNG, GIF, BMP, PCX, Netpbm, TIFF, DNG, SVG | | | ✓ |
