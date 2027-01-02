# Changelog

All notable changes to TagLibSharp2 will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Breaking changes

#### Code that no longer compiles or changes type

| Change | What to do |
|---|---|
| `Mp4AudioPropertiesParser.Parse` is `[Obsolete]` (a warning, CS0618): nothing in the library called it, and it reads HE-AAC as its core coder, 22,050 Hz and 1 channel where the file plays 44,100 Hz and 2. What it returns is unchanged (#334) | Use `Mp4File.Read (data).File?.Properties ?? AudioProperties.Empty`: `File` is null when the data does not read, where `Parse` returned `AudioProperties.Empty` |

#### Behaviour that changes what you read or write

- **MusicBrainz and AcoustID IDs use the names MusicBrainz Picard uses** ([Picard tag mapping](https://picard-docs.musicbrainz.org/en/v3.0/appendices/tag_mapping.html)), so the IDs in files Picard tagged no longer read null, and Picard reads the IDs the library writes (#324, #364):
  - ID3v2: TXXX `MusicBrainz Album Id`, `MusicBrainz Artist Id`, `MusicBrainz Album Artist Id`, `MusicBrainz Release Group Id`, `Acoustid Id` and `Acoustid Fingerprint`, where 0.7.0 wrote `MUSICBRAINZ_ALBUMID` and so on.
  - MP4: every MusicBrainz ID in a `----` item under the `com.apple.iTunes` mean, where 0.7.0 wrote `org.musicbrainz`.
  - `MusicBrainzTrackId` and `MusicBrainzRecordingId` are one field, the recording ID, in every format that has either: the UFID frame owned by `http://musicbrainz.org` in ID3v2, `MusicBrainz Track Id` in MP4, `MusicBrainz/Track Id` in ASF, and `MUSICBRAINZ_TRACKID` in APEv2, Vorbis comments and Matroska. 0.7.0 kept them apart: ID3v2 `MusicBrainzTrackId` was TXXX `MUSICBRAINZ_TRACKID`, and `MusicBrainzRecordingId` was `MusicBrainz Recording Id`, `MusicBrainz/Recording Id` or `MUSICBRAINZ_RECORDINGID`, and null in Matroska.

  The names 0.7.0 wrote are still read when Picard's is absent, and a set writes Picard's item in their place and removes them. When a file holds both, Picard's item is read: a 0.7.0 ID3v2 `MusicBrainzTrackId` in TXXX `MUSICBRAINZ_TRACKID` is no longer read when the file has a UFID, and the next set of the field removes it. 0.7.0 reads null for these IDs in a file 0.8.0 writes.
- **`ValidationResult.IsValid` counts errors and warnings only** (#333): a result whose only issues are informational is valid. 0.7.0 returned false after an Info message.
- **A FLAC file's bitrate is the rate of its compressed audio**: the bytes after its metadata blocks, which are its frames, over its playing time (#321). 0.7.0 gave the rate of the uncompressed PCM, sample rate × bits per sample × channels: 1,411 kbps for every 44.1 kHz 16-bit stereo file, where the FLAC ffmpeg writes of a 10 s sine holds 154,977 bytes of frames and now reads 123 kbps.
  - Every byte after the metadata blocks is counted, so a tag appended after the frames (ID3v1, APEv2) is too.
  - The bitrate is 0, unknown, when STREAMINFO gives no total sample count or no sample rate, when nothing follows the metadata blocks, and when the metadata does not end with a block flagged last: a block runs past the end of the file, frames follow a block not flagged last, or the file ends first. What follows is then not known to be frames.
  - A save of such a file still flags its padding as the last block, as 0.7.0 did, and copies the bytes after the blocks it read. The saved file's metadata ends with a block flagged last, so those bytes now count towards its bitrate. An object that saved over its source reports the saved file's bitrate.
  - A header of block type 127, which RFC 9639 §8.1 forbids, ends the metadata: it is how a frame begins after a block not flagged last. 0.7.0 read it as a preserved block when the file held the bytes it seemed to declare, which for frames in a file of more than 16 MB put the save's padding in the middle of them. A save now copies that header and every byte after it unchanged, after its padding.
  - `AudioProperties.FromFlac (totalSamples, sampleRate, bitsPerSample, channels)` is `[Obsolete]` and returns a bitrate of 0, since it is not told the length of the audio. Pass that length to the new overload with `audioBytes`.
- **A CBR MP3 with an `Info` header reports the bitrate its audio frames state**, 128, 64 or 192 kbps, where 0.7.0 reported 129, 65 or 193. The header counts the bytes of its own frame and not the frame itself, so the average came out high. When the header has no byte count, or its counts are not the size that many frames of that bitrate take, the average is reported as before. Durations, Layer I and II audio, files with a Xing or VBRI header, and files whose byte count is larger than the file are unchanged (#325).
- **The bitrate and duration of an MS ADPCM, IMA ADPCM or GSM 6.10 WAV come from its block layout** (#331): the bitrate is a block's bytes over its samples, and the duration is the `fact` count's or, without one that fits, the samples the blocks hold. 0.7.0 took both from the header's byte rate, which reads a GSM 6.10 file at 44.1 kHz as ffmpeg writes it at 13 kbps and 5.5 times too long; it now reads 71 kbps and the right length.
- **With two `LIST-INFO` chunks in a WAV file, the later list wins** (#330), as ffprobe 9.1 and ExifTool 13.71 show it (MediaInfo 26.12 shows both titles). The lists read as one list holding the fields of both: a field the later list holds, an empty one too, replaces the earlier value, and a field only one list holds is read from it. 0.7.0 kept the first list's value and took from a later list only the fields the first lacked or left empty. A save writes one list, as before, now of these values. In AVI the first list still wins.

### Fixed

- **`Tag.Validate` counts an ISRC's characters without its hyphens in the error** (#430): `US-RC1-76-0783`, one character short, was reported as "ISRC must be 12 characters (found 14)" and is now "(found 11)", the count the rule is applied to. Which values are accepted is unchanged.
- **SVG `viewBox` sizes with a fraction or an exponent** (#386): a `viewBox` width or height is read as an SVG number (SVG 1.1 §4.2: an optional sign, digits with an optional fraction, an optional exponent) and rounded to the nearest whole number, a half rounding up, as ImageMagick 7.1.2 reports it. `viewBox="0 0 30.5 10"` reads 31x10 and `0 0 30.4 10.6` reads 30x11, where 0.7.0 cut the fraction off (30x10 for both); `0 0 1e2 50` reads 100x50 and `0 0 .5 10` reads 1x10, where 0.7.0 gave no size, and `0 0 1.5e1 50` reads 15x50, not 1x50. Text after the number makes it no size: `30.5px` and `1.5.5`, which read 30 and 1, now give none, as `30px` already did. The `width` and `height` attributes are read as before.
- **WAV `bext` text above 0x7F is written back** (#386): the text fields of a `bext` chunk (`Description`, `Originator`, `OriginatorReference`, `OriginationDate`, `OriginationTime`, `CodingHistory`) were read as Latin-1 and written as ASCII, so once any field of the tag was changed, a byte above 0x7F in every other field was saved as `?`: `Café` became `Caf?`. They are now written as Latin-1, as they are read, so a field that was not changed keeps its bytes and a field that is set is written one byte a character. EBU Tech 3285 calls the fields ASCII, which Latin-1 leaves as it is. A character beyond U+00FF has no byte: a WAV save now fails and names the field, and `WavFile.Render` throws `InvalidOperationException`, as for an ID3v1 field, where 0.7.0 wrote `?`. `BextTag.Render` still writes `?` for such a character.
- **ID3v1 genres 67 and 123 are named `Psychedelic` and `A Cappella`** (#385), as ffprobe 9.1, ExifTool 13.71 and MediaInfo 26.12 name them, where they were `Psychadelic` and `A capella`. It is what `Id3v1Genre.GetName` returns, and so what `Genre` reads for an ID3v1 tag with that genre byte, for an ID3v2 `TCON` that refers to the genre by number (`(67)` in ID3v2.3, `67` in ID3v2.4) and for an MP4 `gnre` atom of 68 or 124. `Id3v1Genre.GetIndex` finds both spellings of each, without case, so a genre of `Psychadelic` is still stored as byte 67 in an ID3v1 tag, and then reads `Psychedelic`. Genre text stored as text (an ID3v2 `TCON` of `Psychadelic`, a Vorbis comment, an MP4 `©gen`) reads as it is stored. No other index changes.
- **APEv2 `Barcode` and `CatalogNumber` read the APE key table's names** (#383): an `EAN/UPC` or `Catalog` item, the keys the [APE key page](https://wiki.hydrogenaudio.org/index.php?title=APE_key) lists for a bar code and a catalog number, no longer reads null. Each is read when the `Barcode` or `CatalogNumber` item, the names MusicBrainz Picard writes and this library still writes, is absent or empty. A set writes Picard's name in the key table item's place and removes that item, null removes both, and writing back the value read changes nothing. It holds wherever an APEv2 tag is read: Monkey's Audio, WavPack, Musepack and raw AAC.
- **MP4 ReplayGain items in upper case are read** (#393): a `----:com.apple.iTunes:REPLAYGAIN_TRACK_GAIN` item, as MusicBrainz Picard writes it, no longer reads null. For each of the four ReplayGain names the lower-case item is read, else the upper-case one; a set writes the lower-case name in the upper-case item's place and removes the upper-case item. Another casing stays a custom field.
- **MP4 freeform items that are not text read null** (#405): a string property stored as a `----` item (ReplayGain, the MusicBrainz ids, `Mood`, `Isrc` and the others) and `Mp4File.GetFreeformTag` read only `data` atoms of type 1 (UTF-8) or 0 (no type stated), as `GetCustomField` already did. A `data` atom of another type (Apple, QuickTime File Format, "Well-known types": 21 is an integer, 13 a JPEG) was decoded as UTF-8, so the integer 6 read as the one-character string U+0006 and `CopyTo` copied that into another tag. Such an item is kept byte for byte by a save; setting the property replaces it with a UTF-8 item, and null removes it.
- **An MP4 freeform field set under its new name keeps its place and its second copy** (#404): a ReplayGain field read from the upper-case name, or a MusicBrainz field read from the `org.musicbrainz` mean or from `MusicBrainz Recording Id`, is written under the current name when it is set. In a file with a keyed `moov/meta` beside `moov/udta/meta` the new value was written to `udta/meta` only and the `moov/meta` item was removed; it is now written to both, as a field that keeps its name is. In a keyed (`mdta`) list the new item was appended after the others; it now stands where the old item stood. It is typed by a key of the new name, added when the list has none; the old key stays in the `keys` box without an item, like the key of any field a set removes.
- **MP4 `Track = null` and `DiscNumber = null` clear the number when a total is set** (#384): `DiscNumber = null` on `disk` 1/2 did nothing, and `TotalDiscs = null` after it left `disk` 1, so a tag with every member set to null still held a disc number; `Track` and `TotalTracks` had the same fault. Null now clears the number and the total stays, written as 0/2 in the `disk` item (0/12 in `trkn`), the form iTunes writes for a total with no number; with neither left, the item is removed. A stored number of 0 reads as null, where 0.7.0 read 0: `trkn` 0/12 is no track and a total of 12, as MediaInfo 26.12 shows it (ffprobe 9.1 shows `0/12` and ExifTool 13.71 `0 of 12`). Under a QuickTime `track` or `disc` key the text is `0/12`.
- **AIFF-C `ima4` duration and bitrate** (#332): the COMM frame count of `ima4` counts packets of 64 sample frames, so the duration was 64 times too short (0.047 s for a 3 s file), and the bitrate counted 4 bits a sample without the packet headers (352 kbps for 374). ffprobe 9.1 and MediaInfo 26.12 read 3.001 s for that file; ExifTool 13.71 reads 0.047 s. A plain `AIFF` form has no compression type, whatever follows its `COMM` fields.
- **APEv2 track and disc totals** (#301):
  - `TotalTracks` and `TotalDiscs` set without a number are kept, as `/12` in the `Track` or `Disc` item, where they were not written and read back null. The number and the total are each read by itself, so `/12` and `A1/12` have a total of 12 and no number, where 0.7.0 read neither. They are read from the first value of the item that is not empty: `3/12` followed by a zero byte and a second value reads as 3 and 12, where 0.7.0 read the values as one text and found no total.
  - Setting a number or a total writes only the bytes of that part. The bytes of the other part stay, text that is no number or not UTF-8 too, and so do the item's other values: a track of 7 set on `03/012` leaves `7/012`, where 0.7.0 wrote `7/12`. Setting a part to the number it reads changes nothing; a `CopyTo` writes the number as its digits (`3/012` over `03/012`). The item written is a text item under the key `Track` or `Disc`, with no read-only flag.
  - Null removes the text of its part, a number or not, and leaves the other part: `Track = null` leaves `/12` of `5/12`, where 0.7.0 removed the item and its total, and `/12` of `A1/12`; `TotalTracks = null` leaves `5` of `5/x`. Null for a part with no text changes nothing. When neither part of the value is left with text, the item is removed. So a part that reads as null because its text is not a number is removed when that null is written back, as it is by any null: null always clears, as it does for `TRACKNUMBER=A1` in a Vorbis comment and `TRCK` `A1` in ID3v2.
  - An external locator `Track` or `Disc` item is read as a text item is. A number, a total or a null that changes it replaces it with a text item that holds, of the locator, only the other part and only when that part is a number; with no part left, the item is removed. A binary item reads as no number and no total; null for either part removes it, and a number or total set replaces it.
  - `/12` is outside the "Integer" and "Integer/Integer" forms the [APE key page](https://wiki.hydrogenaudio.org/index.php?title=APE_key) recommends for `Track`. It is deliberate: `0/12` would say number 0, and this says there is none. In a WavPack file, ffprobe and ExifTool show `/12` as it is, MediaInfo reads a total of 12 and no position, and ffmpeg copies it unchanged.
- **ID3v2 track and disc totals set without a number** (#370): `TotalTracks = 12` on a tag with no track writes `TRCK` `/12`, where 0.7.0 wrote `1/12` and read a track of 1 nobody set; `TotalDiscs` and `TPOS` likewise. `/12` reads as no number and a total of 12, where 0.7.0 read neither, in ID3v2.2, v2.3 and v2.4. Setting the number or the total writes only that part's text, as in APEv2 (#301): the text of the other part stays, a number or not, so a total of 12 set on `A1/9` leaves `A1/12` and a track of 7 set on `03/012` leaves `7/012`, where 0.7.0 wrote `1/12` and `7/12`. Setting a part to the number it reads changes nothing; a `CopyTo` writes the number as its digits. Null removes the text of its part, a number or not, and leaves the other part: `Track = null` leaves `/12` of `3/12`, where 0.7.0 removed the frame and its total, and `TotalTracks = null` leaves `3`. Null for a part with no text changes nothing, where `TotalTracks = null` wrote `1` in 0.7.0, on a tag with no `TRCK` too; when neither part is left with text, the frame is removed. A change leaves one frame holding one value: further strings in the frame, a second frame of the ID and one that could not be read are removed, by a null on an empty part too. So a lone total copied with `CopyTo` from a Vorbis comment, an APEv2 tag or an MP4 tag (#384) arrives as a lone total. The ID3v2 frames documents define the total only as an extension of the number, so `/12` is outside them, as it is in APEv2 (#301): ffprobe 9.1 and ExifTool 13.71 show `/12` as it is, and MediaInfo 26.12 reads a total of 12 and no position.
- **A new APE tag has a header** (#239): Monkey's Audio, WavPack and Musepack write a tag the library creates, one made after `RemoveApeTag` included, with a header and a footer, as raw AAC already did. A tag read without a header is still written without one. `ApeTag.Render` is unchanged.
- **Compressed WAV duration comes from the `fact` chunk** (#331): for any format tag but PCM, IEEE float, A-law and µ-law, the duration is the `fact` sample count over the sample rate, not the data size over the average byte rate. The same holds for WAVE_FORMAT_EXTENSIBLE sub-formats; an extensible `fmt ` whose declared extension is not all there, or whose SubFormat is not a wave format tag's GUID, is timed by its bytes.
  - MS ADPCM, IMA ADPCM of 3 or 4 bits, and GSM 6.10: the count is used when the bytes there hold every sample it counts and fewer than one block's samples more, which is what padding the last block leaves. Otherwise the samples the bytes hold time the file. A block holds what its least-filled channel holds, and one cut short holds the samples whose codes are there for every channel. Neither the byte rate nor the size the `data` chunk declares plays a part. A file whose block align gives no samples per block, or whose data holds no whole sample, is timed by the byte rate as before.
  - Every other compressed format: nothing in the header bounds the count, so it is used even against the byte rate, but only when every byte the `data` chunk declares is there (a size of 0xFFFFFFFF declares none). The bitrate stays the header's byte rate wherever the header states one. Where it states 0, as ffmpeg writes for MP3, which 0.7.0 gave no duration, the bitrate is the bytes over the count's time.
  - A `fact` of 0 or under 4 bytes is passed over, and the size of a longer one does not matter.
  - A save keeps the `fact` chunk byte for byte where the saved file then reads with the duration and bitrate the file had. Where it would not (a format with no block layout, declared bytes missing, and a count that disagrees with the byte rate), the save writes the count as 0.
  - `WavAudioPropertiesParser.ParseExtended` reports `SubFormat` `Unknown` unless the extension is whole and its GUID is a wave format tag's, and the codec of an AVI audio stream with such a format is `Extensible`, not the name of the tag its first two bytes would spell.
- **WAV durations under a millisecond on .NET Framework** (#331): they were rounded to whole milliseconds there, so a very short file read as no audio. They now have the 100 ns ticks they have on .NET.
- **A RIFF INFO field with no text keeps its bytes** when a WAV or AVI save rewrites the list for another edit: a field of no data, or of several NUL bytes, is written back as it was, like any other value that was not changed. 0.7.0 wrote it as one NUL byte and a pad byte. So in AVI, a list that holds such a field keeps that field's size where 0.7.0 changed it; a field of exactly one NUL was and is written the same, and every other AVI save writes what it wrote. Setting the field to null or `""` removes it and a value replaces it, as before (#330).
- **`BatchProcessor.ProcessAsync` reports every path after a cancellation** (#390): a path whose operation never ran, because the token was cancelled before its turn or before the call, came back as an empty result with a null `Path` that was neither a success, a failure nor cancelled. It is now `BatchResult<T>.Cancelled` with its path, at its place in the input order, as a path whose operation was cancelled already was. `TransformTagsAsync` runs on it and reports the same. The method still returns and does not throw, and no progress is reported for an operation that never ran.
- **`Tag.CopyTo` copies `PodcastFeedUrl`** (#390): it was the one settable `Tag` member `CopyTo` had no line for, so a copy between any two tags left the feed URL behind (ID3v2 `WFED`, Vorbis and APE `PODCASTFEEDURL`, ASF `WM/PodcastFeedUrl`, MP4 `purl`). It is copied with `TagCopyOptions.Extended`, under the rules of every other text member: a source with no feed URL leaves the target's. In ID3v2, setting or clearing `PodcastFeedUrl` on a tag that holds two `WFED` frames now leaves one frame or none: it changed the first and left the second, which showed again after a clear. An empty `WFED` frame ahead of one that holds a URL no longer hides it: `PodcastFeedUrl` reads the first frame that holds a URL.

#### MP4

- A track whose sample sizes are in the compact `stz2` box (ISO/IEC 14496-12 §8.7.3.3), with 4-, 8- or 16-bit entries, reports its measured bitrate; it reported the bitrate the codec declares. A hybrid fragmented file counts such a track's `moov` samples in its duration, and a chapter track with `stz2` sizes is read (#342)
- A fragmented file whose `stsz` table declares samples the box does not hold is not taken for a hybrid: its duration is the header's, or the fragments' when the header has none, where it was the two added up (#342)
- A fragmented file that holds two `trex` boxes for one track, where ISO/IEC 14496-12 §8.8.3 has exactly one, takes the track's default sample duration and size from the first, as ffprobe 9.1 does (MediaInfo 26.12 reads the last). The audio duration and bitrate read the last one and the chapter track the first; both now read the first. The obsolete `Mp4AudioPropertiesParser.Parse` still reads the last, as in 0.7.0 (#402)

#### Matroska

- A `TITLE` at the collection level (`TargetTypeValue` 70) or above is read as `Title` when no nearer level and no segment title holds one, as a `TITLE` at 40, 50 or 60 already was and as ffprobe, MediaInfo and ExifTool show it; it read null. Writing is unchanged: a title set over it is written at 30 and the collection's `TITLE` stays, and null removes the track's own `TITLE`, so `Title` then reads the collection's again (#329)
- Clearing `Album` leaves an untargeted `TITLE` that holds no text where it is what keeps the file untitled (a default one beside an explicit target-50 `TITLE` with `TagDefault` 0): removed with the album, it let a volume's or a collection's `TITLE` become the title (#329)

## [0.7.0] - 2026-12-15

> [!IMPORTANT]
> **This release has breaking changes.** Read [Breaking changes](#breaking-changes-1) before upgrading: some code no longer compiles, `Tag` is no longer null on untagged files, and ID3v2 lists, durations and bitrates read differently.

### Breaking changes

#### Code that no longer compiles or changes type

| Change | What to do |
|---|---|
| `IMediaFile` has a new `PicturesLoaded` property (#157) | Add it to any type outside the library that implements `IMediaFile` |
| `Mp3File.Tag` is a `CombinedTag` over the ID3v2 and ID3v1 tags and `FlacFile.Tag` a `FlacTag` view over the Vorbis comment and the pictures; on a WAV that holds both an ID3 tag and INFO, `IMediaFile.Tag` (and the new `WavFile.Tag`) is a `CombinedTag`. In 0.6.0 each returned the stored tag (#6). `as Id3v2Tag` and `as VorbisComment` give null and a cast throws `InvalidCastException`, `TagType` names every tag the view covers, and the view's `Render` throws `NotSupportedException` | Use `Mp3File.Id3v2Tag` and `Id3v1Tag`, `FlacFile.VorbisComment`, or `WavFile.Id3v2Tag` and `InfoTag` for the stored tag |
| `MediaFile.ReadAsync (path, default)` is ambiguous (CS0121) now that an overload takes `MediaReadOptions` (#157); so is the new `ReadAsync (stream, default)` (#54) | Pass `null`, or name the argument |
| `AiffFile.Tag` is a get-only `Tag?` view over the ID3 chunk and the native AIFF text chunks; it was a settable `Id3v2Tag?` | Use the new `AiffFile.Id3v2Tag` for the ID3 tag. `AiffFile.Tag.Render ()` throws; render the `AiffFile` |
| `OggFlacFile.Tag` is a `FlacTag` view (`TagType` `Xiph \| FlacMetadata`), not the `VorbisComment`; its `Render` throws (#284) | Use `OggFlacFile.VorbisComment` for the comment itself |
| `DsfChannelType.Surround50` and `Surround51` are `[Obsolete]`: they named the wrong DSF channel types (#260) | Use `ThreePointOne` (5), `FivePointZero` (6) and `FivePointOne` (7) |
| `RiffChunk.TotalSize` and `AiffChunk.TotalSize` are `long`; they were `int`, which overflowed near `int.MaxValue` | Cast where you assign either to an `int`, and rebuild code compiled against 0.6.0 |

#### Behaviour that changes what you read or write

- **`Tag` is not null on an untagged file.** MP3, AAC, DSF, DFF, MPEG-PS, AIFF, FLAC, WavPack, Monkey's Audio and Musepack return an empty view (`TagType.None`), and so does `IMediaFile.Tag` on WAV and on an MP4 with no `ilst` (`Mp4File.Tag` itself stays null until a value is written). Test `Tag.IsEmpty`, or the format's stored-tag property (`Id3v2Tag`, `ApeTag`, `VorbisComment`, `Mp4File.Tag`), instead of `Tag == null`. The first value written creates the format's usual tag; still images with no text store still return null.
- **ID3v2 text lists split on NUL only**, in every version, so a v2.3 `AC/DC` is one value, as ffprobe, exiftool and MediaInfo read it. ID3v2.3 writes `TPE1`, `TCOM`, `TEXT`, `TOLY` and `TOPE` lists joined with `/`, as ID3v2.3.0 §4.2 defines them, and `TPE2` too, whose NUL list ffprobe and MediaInfo show only the first name of; v2.4 joins with NUL (#286).
- **ID3v2.2 tags are written as ID3v2.3** (#187). ID3v2.3 tags write `TXXX` for the v2.4-only `TSST`, `TMOO` and `TDTG`, one `IPLS` for involved people, and ISO-8859-1 or UTF-16 text; the sort frames `TSOA`, `TSOP` and `TSOT`, which ID3v2.3 does not define, are written in v2.3 too, as iTunes, Mp3tag and Picard write them and ffprobe, exiftool and MediaInfo show them (#255, #263, #267, #271).
- **`Id3v2Tag.IsEmpty` is false when the tag holds any frame**, not just a basic field. **`Id3v1Tag.IsEmpty` is false when the tag holds a genre byte**, named or not (#269).
- **An empty string clears a field in every format**, as null does, and every text getter reads null for a field with no text, ID3v1 included (#211, #268).
- **A save writes no empty tag**: `Clear` removes the ID3v2 and ID3v1 tags of MP3, AAC, MPEG-PS, DSF and DFF and the APE tag of Monkey's Audio, WavPack, Musepack and AAC instead of writing empty ones (#258, #269).
- **Durations change**: chained Ogg files sum their links (#309); MP4 reads the `tkhd` presentation when the track has edits, else `mdhd`, and counts movie fragments (#307); a duration a `TimeSpan` cannot hold, or a format's "unknown" marker, reads as unknown (0, or null where nullable) instead of `TimeSpan.MaxValue` (#181, #183).
- **Bitrates change**: Opus, Ogg FLAC, WavPack, Monkey's Audio and Musepack report the audio bytes over the duration, so tags and pictures no longer count (#285); MP4 reports the measured sample bytes over the duration, as ffprobe does (#294, #296).
- **Single-value getters read the first non-empty value**: an APE or MP4 artist, album artist, composer or genre is the first name, not a joined string (#283).
- **Detection**: a file that starts with an ID3v2 tag followed by ADTS or ADIF is `MediaFormat.Aac`, not `Mp3`.
- **MP4 with video**: `VideoProperties` is filled, `MediaTypes` includes `Video`, and `Properties` describes the audio track only. `Mp4Picture.PictureType` returns the stored role instead of always `FrontCover`.
- **`ApePicture` keys**: a role without its own key is `Cover Art (<PictureType>)`, no longer `Cover Art (Front)`, and `LeadArtist` is `Cover Art (LeadArtist)`.
- **Matroska totals follow the tagging spec**: `TOTAL_PARTS` at 50 is the track total and at 60 the disc total. A TagLib-written file that holds both totals reads its disc total as `TotalTracks`.
- **Movements follow Picard's mapping** in Vorbis and APE: the name is `MOVEMENTNAME` and the number `MOVEMENT`.
- **WAV INFO text**: non-ASCII text is written as UTF-8 under a `CSET` chunk naming code page 65001, as AVI writes it (#300).
- **An MPEG-2 or MPEG-2.5 Layer I or II stream's codec names its version**, `MPEG-2 Layer II` and so on, where 0.6.0 named every Layer I and II stream `MPEG-1 Layer I` or `MPEG-1 Layer II`. Layer III is still `MP3`.

### Security

Hardening against crafted files:

- Collections keyed by file data whose hashes a file can steer use comparison-based sets and dictionaries, so colliding keys cannot make a read or save quadratic (#248).
- One read inflates at most 64 MiB of compressed ID3v2 frames in all (#275). PNG text inflates at most 1 MiB per file.
- Nesting is bounded: MP4 boxes at 32 levels (#174), Matroska SimpleTags at 64 (#150), Matroska Tags, SimpleTags and chapters at 65,536 (#247). Deeper content is kept as bytes.
- A DSDIFF chunk whose 64-bit size wraps no longer hangs a read (#177).
- These no longer throw: a malformed Opus file (#175), a crafted MP4 sample entry (#294), an MP4 fragment duration past `TimeSpan` (#307), a Monkey's Audio descriptor size past the data (#297), and an ID3v2 tag too large for its size field, whose save now fails (#275).

### Added

- Matroska and WebM (`.mkv`, `.mka`, `.mks`, `.mk3d`, `.webm`): `MatroskaFile` and `MediaFormat.Matroska` (#53). The `Tags` values are read and written, `SORT_WITH` sort names included, with the duration and the audio and video properties of the main tracks
- `MediaFile.Read (Stream)` and `ReadAsync (Stream)` (#54). A seekable stream is read by the ranges the format needs; one that cannot seek is copied once
- `MediaReadOptions.SkipPictures` reads a file without its embedded pictures, in every format (#157)
- `Tag.GetCustomField`, `SetCustomField`, `RemoveCustomField` and `SupportsCustomFields` on every tag (#112)
- MP4 chapters (`Mp4File.Chapters`): the QuickTime chapter track and Nero `chpl` (#113)
- Matroska chapters (`MatroskaFile.Chapters`) (#114), tracks (`MatroskaFile.Tracks`, with `IsEnabled` saved), and picture attachments
- Matroska `AlbumArtistSort` and `ComposerSort` (#116)
- `Mp4File.VideoProperties` and `VideoProperties.Rotation`
- MP4 QuickTime metadata (`mdta` handler and `keys`) in `moov/udta/meta` and `moov/meta`, as ffmpeg and Apple devices write it
- MP4 Audible atoms (`Narrator`, `ShortTitle`, `ParentTitle` and others), and `.aax` opens as MP4
- New formats: AVI, including OpenDML (`AviFile`); raw AAC, ADTS and ADIF (`AacFile`); MPEG program streams and MPEG video elementary streams (`MpegPsFile`, #108); Audible `.aa` (`AudibleFile`)
- Still images (JPEG, PNG, GIF, BMP, PCX, Netpbm, TIFF, DNG, SVG) open with their width and height. PNG, GIF and JPEG text fields are read and written, JPEG `Title` included (read from XMP `dc:title`, or Exif `XPTitle` when the XMP has none), and `Clear` keeps only what a decoder needs. Other EXIF, IPTC and XMP values are not read yet
- `AsfFile.FileProperties` and `AsfFileProperties.IsBroadcast` (#250)
- `WavFile.SaveToFile ()` and `AiffFile.SaveToFile ()` save back to the source (#235). `WavFile.Tag` and `AviFile.Tag` are public
- `AiffFile.Id3v2Tag`, and `AiffFile.Title`, `Artist`, `Comment` and `Copyright`; native AIFF text chunks are read through `Tag` (#127)
- MP4 `covr` pictures keep a role other than front cover
- `DsfChannelType.ThreePointOne`, `FivePointZero` and `FivePointOne` (#260)

### Changed

- Path reads and reads of a seekable stream no longer keep the audio in memory, so scanning a library holds only each file's metadata (#20)
- A save replaces an existing file with `File.Replace`, writes through a symlink to the file it points at (on Unix, with .NET 8 and later), and deletes `.taglib_*.tmp` files more than a day old that an interrupted save left in the destination folder
- Path saves copy the audio, or the image pixels, in 64 KB pieces instead of loading the file (#20)
- Edits keep fields in the order they were read, and new fields go at the end: ID3v2, Vorbis comments, ASF, APE, MP4 `ilst` and RIFF INFO (#238, #251, #252, #257, #287)
- Writing back the value a getter read changes nothing, so the file's bytes stay as they were. `null` and `""` clear. `CopyTo` reads every source value before writing any
- A Matroska field is written where its getter reads it, a set replaces an inherited value in place, and a clear removes it at every level the getter reads. Flat sorts belong to the value in their own Tag
- A new Matroska tag goes in the order of the spec's examples, and fields go into ffmpeg's untargeted tag. A save with no edit returns the file unchanged. `Clear` also removes image attachments; fonts and other attachments stay
- Related fields are kept in step: APE `Date` with the year, Vorbis `ORIGINALYEAR` with the original date, ID3v2 `MVNM`/`MVIN` with the movement, and `TDOR`/`TORY` with each other
- An Exif field edit runs only on a plain Exif structure; otherwise it is refused with the reason and nothing is written
- APE tags are placed and parsed by one set of item rules
- A local `dotnet pack` carries the `-dev` suffix, and a root pack produces only the TagLibSharp2 package (#256)

### Fixed

#### All formats

- A save after a save over the source writes what a fresh read of the saved file writes (#179, #212, #280)
- A file read from a stream or from data, once saved over its file, saves again as one read from a path does (#280)
- A refused save leaves the object as it was (#281)
- A read error during a path save returns a failure instead of throwing (#270)
- `SaveToFile (path, span)` fails and writes nothing when the bytes are not the file the object describes (#178)
- A cancelled path save leaves no temp file behind
- A bit rate or sample rate too large for an `int` reads 0, not a wrapped or negative value (#194, #198)
- `MediaFile.Read` finds a mislabelled file by its content, as `ReadFromData` does
- `Picture.DetectMimeType` types RIFF data as WebP only when its form type is `WEBP` (#234)
- APE and MP4 pictures keep a role without its own key through a save, instead of coming back as a front cover

#### ID3

- Stacked ID3v2 tags at the start of a file, and ID3v1 tags at its end, read as one tag and save as one (#195). The first ID3v2 tag, or the last ID3v1 tag, wins a field both hold. A tag of another version is converted, and a tag holding both date forms keeps the one its version reads. In an ID3v1 run, a track and a comment longer than 28 characters, which ID3v1.1 cannot hold together, come from the nearer tag: the last tag's own, else the one nearest it.
- A save keeps ID3v2 frames this library does not read (#207) and every frame a `CHAP` or `CTOC` embeds (#265). An embedded v2.3 title of 128 bytes or more reads (#261)
- Text an encoding cannot hold is written in one that holds it, instead of `?` (#255, #262). A URL frame percent-encodes characters outside ISO-8859-1 (#266)
- An ID3v2.3 frame that is both compressed and grouped reads (#272). An ID3v2.4 footer counts only when its `3DI` is there (#202)
- A compressed ID3v2 frame a save leaves alone is written as stored, with its flags and its compressed bytes, instead of inflated (#277)
- UTF-16 text with a BOM on each string reads without stray U+FEFF characters
- ID3v2.2 frames missing from the ID table no longer end the read, and `PIC` image formats read (#187)
- `Mp3File.Id3v1Tag = null` and a save removes the ID3v1 tag
- An ID3v1 value with a character outside Latin-1 that no other tag of the file holds fails the save, instead of being written as `?` (#209). A value another tag holds is not lost, so the save goes ahead: the same value in the same field, or for the artist one of its performers (in ID3v2.3, which joins them with `/`, also a run of them). Only the characters a field writes count, so a year of `2024年` writes `2024`
- `AlbumArtists` drops empty entries; writing back `PerformersSort` keeps a v2.3 `XSOP` (#271, #286)

#### MP4

- A track with edits takes its duration from the `tkhd` presentation; an empty edit list is no edit. A hybrid fragmented file lasts its `moov` samples plus its fragments, a video-only fragmented file counts its fragments, and a file with no audio takes the video's duration (#307)
- Chapters end at the latest of the movie header (`mvhd`), the audio and the video, so neither a shorter audio track nor the samples `mvhd` names alone cut them short when a longer video or fragments run on (#307)
- An audio track reports its measured bitrate; sample sizes larger than the file fall back to the declared bitrate (#296). ALAC reads its properties from its magic cookie (#294)
- MP3 in MP4 is reported as MP3 (or MPEG Layer II), not AAC, and ProRes and H.263 are named (#206)
- A list field keeps every value, one `data` atom each (#283). `Genres = []` removes a `gnre` atom
- `disk` writes 6 data bytes and `tmpo`, `©mvi` and `©mvc` 2, `rtng` 1, when the value fits the signed range of QTFF type 21: a BPM above 32,767 takes 4 bytes. An unchanged track or disc number keeps its atom (#288)
- An emptied `udta`/`meta`, a QuickTime `mdta` meta included, is dropped on save (#308)
- Saves keep `ilst` children the library does not map, and setters remove every alias their getter reads (`gnre`, `©cpy`, `©com`, `©swr`, `titl`, `albm`, `dscp`, `©st3`)
- Rendering or saving elsewhere no longer changes the file's QuickTime `keys` (#278)
- `Genre` reads the legacy `gnre` atom (#123), and `RemovePictures ()` removes only the covers
- A video sample entry is no longer parsed as audio

#### Ogg (Opus, Vorbis, FLAC)

- Chained files read their duration and bitrate across every link (#309): sequential links sum and multiplexed streams take the longest. An Opus link starts where RFC 7845 §4.5 says. A link is read by its headers, its first audio page and a bisection for its last page, so a read of a 36 MB two-link Opus chain takes 1.2 MB of it
- Links that share a serial number, as `cat a.opus b.opus` makes them, are found by seven probes over the audio and a walk of its first 64 audio pages (#309)
- A chained save keeps each link its own logical stream (#298). Span and path saves agree on a truncated first audio page (#310)
- A save keeps the data after the OpusTags comment list that RFC 7845 §5.2 asks editors to keep, with or without an edit (#362)
- A save keeps the bytes after the last whole page (#215), carries every audio page across or fails (#199), and keeps a header-only stream's end-of-stream flag (#299)
- The duration comes from the last page with a granule, not from a `-1` page (#185), an end-of-stream header page (#190) or a missing 27-byte last page (#189). ffmpeg's Ogg FLAC with no total samples reads its duration (#184)
- Comment packets split across pages without the continuation flag keep their tags (#126). The Vorbis framing bit is read as the spec defines it
- An Ogg FLAC file's PICTURE packets are its pictures (#284). A VORBIS_COMMENT an Ogg FLAC save adds after STREAMINFO clears STREAMINFO's last-block flag, and a save that writes another number of header packets writes that number; after a save over the source the object counts against the file it wrote
- A file whose comment was removed keeps an empty `Tag` view (#236)

#### FLAC, APE, WavPack, Monkey's Audio, Musepack

- A FLAC save fails, writing nothing, instead of dropping bytes a metadata block holds (#204)
- Writing back the pictures read changes nothing on FLAC; reordering pictures across PICTURE blocks and comment pictures writes them all as PICTURE blocks in the order given (#284)
- An APE tag keeps its item order (#238) and its header (#217). A footer's header claim, a tag in the header bytes and a damaged tag are read alike on every entry point (#240, #242, #285). A path save after Lyrics3 no longer keeps the old tag (#241)
- A WavPack block size too small for its header, and a total sample count of `0xFFFFFFFF`, read as unknown (#191, #201)
- A Musepack SV8 file counts a packet size of two bytes or more, and skips unknown packets on every entry point (#285, #297)

#### WAV, AIFF, AVI, RIFF INFO

- WAV INFO written as UTF-8 by ffmpeg reads as UTF-8 (#216). Text Latin-1 cannot hold is saved, not written as `?` (#209)
- INFO lists keep their field order (#251). A `CSET` this library does not decode is dropped while untouched text keeps its guessed bytes; once none is left, the list becomes UTF-8 under `CSET` 65001 (#220, #300)
- After a save over the source, a WAV or AVI object holds its INFO text as a fresh read of the saved file does (the character set, and each field's bytes as written), so its next save writes what that read's save writes, under any `CSET` (#300)
- A field read from a list keeps its place in it whatever four bytes its ID has; a field set with an ID that is not four one-byte characters is not written, and writes no `CSET` and no empty list (#300)
- A WAV or AIFF data chunk larger than 2 GB, or sized `0xFFFFFFFF`, reads and saves from a path, streamed (#192, #197, #203)
- An AIFF save no longer throws, and refuses a file it cannot write whole (#196)
- AIFF and WAV keep the bytes after their form and read an ID3 chunk a tagger appended after it (#192, #197)

#### ASF

- `AsfFile.ReadFromFile` reads as `MediaFile.Read` does, and its async version faults the task on a null path (#282)
- A save keeps the header's object order (#257) and a true File Size (#253). A short Header Object count no longer drops objects (#200)
- A long preroll no longer wraps the duration (#193)
- Title, artist, copyright, comment and rating writes replace the descriptor ffmpeg writes beside the Content Description

#### Matroska

- An untargeted `ARTIST` is the artist alone (#245, #246), and an untargeted `TITLE` is the title, not the album (#221)
- Getters read one language of a field, the undetermined one first; languages compare without case, and an empty language reads as `und`. A set replaces that language and keeps the others (#292)
- `Year` reads ffmpeg's `DATE` and a set replaces every `DATE` value (#291)
- `DiscNumber` and the totals are written as ffmpeg writes them (#130, #205). Setting the album no longer changes the title (#188)
- Setting `Title` also changes the segment title (#210)
- A second save from the same object writes a clear or an undone edit (#244)
- Saves keep SeekHead, Cues and Cluster positions valid when elements move (#118). Bytes that are not elements inside the Segment are kept (#208)
- A disabled track is not chosen as the main track (#117)

#### DSF, DSDIFF, MPEG-PS, PNG

- `DsfFile.Render` and `DffFile.Render` work after a path read (#176). A DSDIFF chunk of 2^61 bytes or more no longer wraps the duration (#182)
- `DffFile.ReadFromFile` reads as `MediaFile.Read` does, and its async version faults the task on a null path (#282)
- MPEG-PS drops an emptied tag in front of an appended update tag, and keeps the tag in front when an edit empties the update tag (#269)
- A PNG `iTXt` keyword is written in ISO-8859-1 (#264)

### Known limitations

- Links of a chained Ogg file that share a serial number (RFC 3533 §4 asks for a unique serial per stream) are found by sampling. A restart the probes miss reads as one link.
- A stacked ID3v2.3 `TIME` frame without a `TDAT` is lost in a merge into ID3v2.4, which has no frame for a time alone.
- Edited Audible `.aa` files are checked with ffprobe, ffmpeg and ExifTool, not with Audible's apps. Keep a copy of the original.
- `Clear` on an MP4 also removes the iTunes gapless info (`iTunSMPB`).
- An MP4 chapter end counts the first audio and the first video track, without their start or composition offsets: a later track that runs longer, or a video composed late, ends the presentation after the last chapter.
- An image edit that changes length moves the bytes after the edited segment, as exiftool does, but does not rewrite a maker-note pointer to data after the image (Sony's preview tag 0x2001, for one) (#163).

## [0.6.0] - 2026-01-05

### Breaking Changes

- **Removed**: `MusicIpId` property from `Tag` base class (MusicIP service discontinued, use AcoustID instead)
- **Removed**: `AiffFile.TryParse` method (use `AiffFile.Read` which returns `AiffFileReadResult` with error context)
- **Removed**: `WavFile.ReadFromData` method (use `WavFile.Read` for span-based parsing)
- **Changed**: `AudioProperties` converted from class to readonly record struct for better performance and immutability
- **Renamed**: `AsfFile.AudioProperties` property renamed to `Properties` for consistency with other file types

### Added

- Comprehensive test suite expanded to 3,780 tests (from 3,175)
- Test coverage increased to 90.1% line coverage, 77.6% branch coverage
- Additional MP3 APE tag test coverage for edge cases

### Changed

- Performance improvements from AudioProperties struct conversion
- Improved API consistency across file format implementations
- Enhanced documentation and code examples

## [0.5.0] - 2026-01-03

### Added

#### ASF/WMA Format Support
- `AsfFile` class for reading and writing ASF/WMA audio files
- Header Object parsing with GUID-based child object navigation
- Content Description object for Title, Artist, Copyright, Description, Rating
- Extended Content Description for Album, Year, Genre, Track, and custom fields
- Stream Properties for audio properties (bitrate, sample rate, channels, bits per sample)
- File Properties for duration extraction
- Full read/write round-trip support with atomic file saves
- Async file I/O with cancellation support
- Result types: `AsfFileReadResult`, `AsfGuidParseResult`

#### Musepack Format Support
- `MusepackFile` class for reading Musepack audio files
- SV7 and SV8 stream version detection
- Audio properties (sample rate, channels, duration, bitrate)
- APE tag support for metadata with full read/write
- Result type: `MusepackFileParseResult`

#### WavPack Format Support
- `WavPackFile` class for reading WavPack audio files
- Block header parsing with format flags
- Sample rate table lookup (15 standard rates)
- Duration calculation from total samples and sample rate
- APE tag support for metadata with full read/write
- Result type: `WavPackFileParseResult`

#### Monkey's Audio Format Support
- `MonkeysAudioFile` class for reading Monkey's Audio files
- Both old format (≤3.97) and new format (≥3.98) header parsing
- STREAMINFO extraction (sample rate, channels, bits per sample)
- Compression level detection (Fast, Normal, High, Extra High, Insane)
- APE tag support for metadata with full read/write
- Result type: `MonkeysAudioFileParseResult`

#### Ogg FLAC Format Support
- `OggFlacFile` class for reading Ogg FLAC audio files
- Ogg container with embedded FLAC stream parsing
- STREAMINFO extraction (sample rate, channels, bits per sample)
- Vorbis Comment support with full read/write
- Duration calculation from total samples
- Result type: `OggFlacFileParseResult`

#### DFF (DSDIFF) Format Support
- `DffFile` class for reading DFF audio files (Philips DSDIFF format)
- IFF-based FRM8 container with big-endian byte order
- FVER chunk parsing for format version detection (DSDIFF 1.5)
- PROP chunk parsing with SND properties: FS (sample rate), CHNL (channels), CMPR (compression)
- DSD and DST compression type detection
- `DffAudioProperties` with DSD-specific information
- ID3v2 tag support as unofficial extension
- Result type: `DffFileParseResult`
- Full read/write round-trip support for metadata

#### DSF/DFF Write Support
- `DsfFile.SaveToFile` and `SaveToFileAsync` for writing DSF files
- `DffFile.SaveToFile` and `SaveToFileAsync` for writing DFF files
- ID3v2 metadata modifications preserved through round-trip

#### APE Tag v2 Support
- `ApeTag` class for reading and writing APE v2 tags
- APE item types: Text (UTF-8), Binary, External (locators)
- Read-only flag support per APE specification
- `ApeTagFooter` and `ApeTagHeader` parsing with version detection
- `ApeTagItem` for individual tag items with flags
- Result types: `ApeTagFooterParseResult`, `ApeTagHeaderParseResult`, `ApeTagItemParseResult`, `ApeTagParseResult`
- Full read/write round-trip support
- Standard metadata mappings: Title, Artist, Album, Track, Genre, Date, Comment
- Extended metadata: ReplayGain, MusicBrainz IDs, Performer roles

#### DSF (DSD Stream File) Format Support
- `DsfFile` class for reading DSF audio files (Sony DSD format)
- DSD64 (2.8MHz), DSD128 (5.6MHz), DSD256 (11.2MHz), DSD512 (22.4MHz) sample rate detection
- `DsfDsdChunk` for DSD header with total file size and metadata pointer
- `DsfFmtChunk` for format specification (channels, sample rate, bits per sample)
- `DsfDataChunk` for audio data boundaries
- `DsfAudioProperties` with DSD-specific information
- ID3v2 tag support at end of file (per DSF specification)
- Result types: `DsfDsdChunkParseResult`, `DsfFmtChunkParseResult`, `DsfDataChunkParseResult`, `DsfFileParseResult`
- Channel type detection: Mono, Stereo, 3-channel, Quad, 4-channel, 5-channel, 5.1 surround

#### IDisposable Pattern
- `BinaryDataBuilder` now implements `IDisposable` for proper resource cleanup
- Automatic return of ArrayPool buffers on dispose
- `using` statement support for deterministic cleanup

#### Large File Support
- Validated file operations with files >4GB
- Comprehensive test coverage for large file scenarios

#### MediaFile Factory Updates
- `MediaFormat.Asf` enum value for ASF/WMA detection
- `MediaFormat.Musepack` enum value for Musepack detection
- `MediaFormat.WavPack` enum value for WavPack detection
- `MediaFormat.MonkeysAudio` enum value for Monkey's Audio detection
- `MediaFormat.OggFlac` enum value for Ogg FLAC detection
- Automatic format detection for all new formats

### Changed
- Test count increased from 2272 to 3175 (+903 tests)
- Code coverage: 90.1% line coverage, 77.6% branch coverage
- 15 audio formats now supported with full read/write

## [0.4.0] - 2025-12-31

### Added

#### MP4/M4A Format Support
- `Mp4File` class for reading and writing MP4/M4A audio files
- ISO 14496-12 (ISOBMFF) and ISO 14496-14 compliant box parsing
- iTunes-style metadata (moov → udta → meta → ilst atoms)
- Full read/write round-trip support with atomic file saves
- 197 comprehensive tests covering parsing, rendering, and edge cases

#### MP4 Box Infrastructure
- `Mp4Box` class for hierarchical box (atom) parsing
- `Mp4BoxParser` for recursive child box parsing
- `Mp4FullBox` support for version and flags fields
- `Mp4DataAtom` for typed data atoms (text, integer, binary)
- `Mp4BoxReadResult` result type with error context
- Extended box size support (size=1 with 64-bit size field)

#### MP4 Audio Properties
- `Mp4AudioPropertiesParser` for extracting audio information
- Duration from mvhd (movie header) with timescale conversion
- Sample rate from stsd (sample description) or mdhd fallback
- High sample rate support (>65535 Hz via mdhd timescale)
- Channel count, bits per sample (for lossless codecs)
- Bitrate extraction from esds (Elementary Stream Descriptor)

#### MP4 Audio Codec Detection
- `Mp4AudioCodec` enum: AAC, ALAC, FLAC, Opus, AC-3, E-AC-3, Unknown
- Codec-specific parsing for accurate properties
- `EsdsParser` for AAC decoder configuration
- `AlacMagicCookie` parsing for ALAC parameters

#### Standard iTunes Metadata Atoms
- Text atoms: Title (©nam), Artist (©ART), Album (©alb), Genre (©gen)
- Date atoms: Year (©day)
- Comment atom: ©cmt
- Composer atom: ©wrt
- Album artist atom: aART
- Track/disc numbers: trkn and disk (8-byte binary format)
- BPM: tmpo (16-bit integer)
- Gapless playback: pgap (boolean)
- Compilation flag: cpil (boolean)
- Encoder: ©too
- Copyright: cprt

#### Sort Order Atoms
- AlbumSort (soal), ArtistSort (soar), TitleSort (sonm)
- AlbumArtistSort (soaa), ComposerSort (soco)

#### Classical Music Metadata
- Work name: ©wrk
- Movement name: ©mvn
- Movement number: ©mvi (integer)
- Movement count: ©mvc (integer)
- Show movement flag: shwm (boolean)

#### Cover Art Support
- `Mp4Picture` class implementing `IPicture` interface
- JPEG (type code 13) and PNG (type code 14) support
- Multiple pictures per file via covr atom
- AddPicture/RemovePictures API on Mp4File

#### Freeform Metadata (---- atoms)
- Full support for mean/name/data structure
- GetFreeformTag/SetFreeformTag API for arbitrary metadata

##### MusicBrainz Identifiers (org.musicbrainz namespace)
- Track ID, Album ID, Artist ID, Album Artist ID
- Release Group ID, Work ID, Recording ID, Disc ID
- Release Status, Release Type, Release Country

##### AcoustID (com.apple.iTunes namespace)
- AcoustId Id
- AcoustId Fingerprint

##### ReplayGain (com.apple.iTunes namespace)
- Track gain and peak (replaygain_track_gain/peak)
- Album gain and peak (replaygain_album_gain/peak)

##### R128 Loudness (com.apple.iTunes namespace)
- Track gain (R128_TRACK_GAIN) - Q7.8 fixed-point
- Album gain (R128_ALBUM_GAIN) - Q7.8 fixed-point
- Convenience properties: R128TrackGainDb, R128AlbumGainDb (decibels)

##### DJ and Remix Metadata
- Initial key (initialkey)
- Remixer (REMIXER)
- Mood (MOOD)
- Subtitle (SUBTITLE)

##### Collector Metadata
- Barcode (BARCODE)
- Catalog number (CATALOGNUMBER)
- Amazon ID (ASIN)

##### Library Management
- Date tagged (date_tagged)
- Language (LANGUAGE)
- Media type (MEDIA)

##### Additional Identifiers
- ISRC (ISRC)
- Conductor (CONDUCTOR)
- Original year (ORIGINAL YEAR)

#### MediaFile Factory Updates
- `MediaFormat.Mp4` enum value
- Automatic MP4 detection by ftyp box
- `.m4a`, `.mp4`, `.m4b`, `.m4p`, `.m4v` file extension support

### Changed
- Test count increased from 2077 to 2272 (+195 tests)

## [0.3.0] - 2025-12-30

### Added

#### Ogg Opus Format Support
- `OggOpusFile` class for reading and writing Opus audio files
- OpusHead identification header parsing (RFC 7845)
  - Version, channels, pre-skip, input sample rate, output gain
  - Channel mapping family support
- OpusTags (Vorbis Comment) metadata support (no framing bit, per RFC 7845)
- `OggOpusFileReadResult` result type with error context
- Full read/write round-trip support with atomic file saves

#### Audio Properties for Opus
- `AudioProperties.FromOpus()` factory method
- Duration calculation from granule position (always 48kHz output)
- Pre-skip compensation for accurate duration
- Bitrate calculation from file size

#### MediaFile Factory Updates
- `MediaFormat.Opus` enum value
- Automatic Opus vs Vorbis detection by inspecting first Ogg packet
- `.opus` file extension support

#### R128 Loudness Convenience Properties
- `R128TrackGainDb` and `R128AlbumGainDb` properties on `Tag` base class
- Convert Q7.8 fixed-point integers to/from decibels as doubles
- Uses `CultureInfo.InvariantCulture` for locale-independent parsing

### Fixed

#### RFC 3533 Compliance (Ogg Container)
- Add segment table overflow validation in `OggPageHelper.BuildOggPage`
  - Throws `ArgumentException` when packets require >255 segments
  - Prevents corrupt Ogg files with large embedded artwork
- Add bounds check in `FindLastGranulePosition` for truncated pages
- Add `BuildMultiPagePacket` helper for large metadata spanning multiple pages

#### RFC 7845 Compliance (Opus Codec)
- Add channel mapping family 1 validation (1-8 channels per §5.1.1.2)
- Existing OpusHead minimum size validation (19 bytes) now tested

#### netstandard2.0 Compatibility
- Replace C# 12 collection expressions `[]` with explicit `new List<T>()`
- Fix `#if NET8_0_OR_GREATER` to `#if NET5_0_OR_GREATER` for CollectionsMarshal

#### R128 Gain Handling
- Fix integer overflow in `R128TrackGainDb` and `R128AlbumGainDb` setters for extreme values
- Add `ClampToQ78` helper to safely clamp dB values to Q7.8 format range (-128 to +127.99 dB)

#### Vorbis Validation
- Add validation for invalid `vorbis_version` in identification header (must be 0 per spec)
- Return explicit error for Vorbis files with zero sample rate or channel count

#### Security Hardening
- Add 16 MB max packet size limit in `OggPageHelper.ExtractHeaderPackets` to prevent DoS
- Add stream/coupled count validation for Opus mapping families 1 & 255 per RFC 7845 §5.1.1.2

### Changed
- **Refactor**: `OggVorbisFile` now uses shared `OggPageHelper` code
  - Eliminates ~160 lines of duplicate code
  - `BuildOggPage` now includes segment overflow validation
  - `FindLastGranulePosition` properly uses EOS flag per RFC 3533
- Add `SaveToFileAsync` convenience overloads to `OggVorbisFile`
- Change `OggPageWithSegmentsResult.Segments` to `IReadOnlyList<T>` for encapsulation
- Standardize magic bytes to char cast syntax for readability
- Test count increased from 1939 to 2077 (+138 tests)

## [0.2.1] - 2025-12-29

### Added

#### Error Context for File Parsing
- `WavFileReadResult` struct with `IsSuccess`, `File`, and `Error` properties
- `AiffFileReadResult` struct with `IsSuccess`, `File`, and `Error` properties
- `WavFile.Read(ReadOnlySpan<byte>)` returns result type with error context
- `AiffFile.Read(ReadOnlySpan<byte>)` returns result type with error context
- `AiffFile.ReadFromFile` and `ReadFromFileAsync` methods for direct file loading

#### Test Coverage
- `PolyfillsTests.cs` - Hex conversion and Latin1 encoding tests
- `OggCrcTests.cs` - CRC-32 calculation and validation tests
- `Id3v1GenreTests.cs` - Genre lookup for all 192 genres
- `DocExamplesCompileTests.cs` - Verify documentation code examples compile
- `ResultTypeEqualityTests.cs` - IEquatable tests for 27 result types
- `StructEqualityTests.cs` - Equality tests for SyncLyricsItem, FlacPreservedBlock, etc.

#### Documentation
- Fix Cookbook.md: Correct SyncLyricsFrame API (SyncLyricsItem, SyncLyricsType)
- Fix Cookbook.md: Correct ChapterFrame API (StartTimeMs, EndTimeMs)
- Update MILESTONES.md and ROADMAP.md with current status

### Changed
- `WavFile.ReadFromFile` and `ReadFromFileAsync` now return `WavFileReadResult`
- `AiffFile.ReadFromFile` and `ReadFromFileAsync` now return `AiffFileReadResult`
- Improved documentation for `Polyfills.Replace` StringComparison limitation
- Test count increased from 1756 to 1939 (+183 tests)

## [0.2.0] - 2025-12-29

### Added

#### ID3v2.2 Legacy Support
- Full ID3v2.2 (3-character frame ID) parsing support
- Complete v2.2 → v2.3/v2.4 frame ID mapping (66 mappings)
- Proper 3-byte big-endian size handling for v2.2 frames

#### ID3v2 Unsynchronization
- Global unsynchronization support (tag-level, v2.3/v2.4)
- Per-frame unsynchronization support (v2.4 frame flag)
- Proper 0xFF 0x00 byte sequence removal during parsing
- Two-pass algorithm for efficient memory usage

#### ID3v2 Frame Flags Processing
- Compression support with zlib decompression (v2.3 and v2.4)
- Grouping identity flag handling (skips group ID byte)
- Data length indicator parsing (v2.4 syncsafe 4-byte prefix)
- Encryption flag detection (content preserved as-is)

#### FLAC MD5 Audio Signature
- `FlacFile.AudioMd5Signature` property for 128-bit MD5 hash of unencoded audio
- `FlacFile.AudioMd5SignatureHex` for hex string representation
- `FlacFile.HasAudioMd5Signature` to detect if encoder computed the hash
- Essential for bit-perfect archive verification

#### Picture Support for WAV and AIFF
- `WavFile.Pictures` and `WavFile.HasPictures` via embedded ID3v2 tag
- `AiffFile.Pictures` and `AiffFile.HasPictures` via embedded ID3v2 tag
- `CoverArt` convenience property for primary album art
- Full PictureType support (FrontCover, BackCover, etc.)

#### SaveToFile Convenience Overloads
- `Mp3File.SaveToFile(path)` - saves to specified path
- `FlacFile.SaveToFile(path)` - saves to specified path
- `OggVorbisFile.SaveToFile(path)` - saves to specified path
- `WavFile.SaveToFile(path)` - saves to specified path
- `AiffFile.SaveToFile(path)` - saves to specified path
- All with async variants accepting CancellationToken

#### AIFF Write Support
- `AiffFile.Render` for serializing AIFF files to binary data
- `AiffFile.SaveToFile` and `SaveToFileAsync` for atomic file saves
- `AiffChunk.Render` for chunk serialization with proper padding
- Settable `Tag` property on `AiffFile` for modifying ID3v2 metadata
- All existing chunks preserved during render (COMM, SSND, ANNO, etc.)

#### Metadata Preservation
- FLAC: Preserve SEEKTABLE and APPLICATION blocks during render
  - `FlacPreservedBlock` struct for block storage
  - `PreservedBlocks` property on `FlacFile`
- WAV: Preserve all unknown chunks (fact, cue, smpl, etc.) during render
  - Only LIST INFO and id3 chunks are replaced; all others preserved

#### AIFC Compression Support
- `AiffAudioProperties.CompressionType` for AIFC compression type (e.g., "NONE", "sowt")
- `AiffAudioProperties.CompressionName` for human-readable compression description
- Standard AIFF files return null for compression properties

#### Documentation
- Format support matrix in README showing feature coverage per format
- Dedicated NuGet README with quick start guide

#### BWF (Broadcast Wave Format) Support
- `BextTag` class for parsing and writing bext chunks
  - Description, Originator, OriginatorReference fields
  - OriginationDate and OriginationTime for timestamps
  - TimeReference for sample-accurate synchronization
  - UMID (Unique Material Identifier) for Version 1+
  - CodingHistory for production chain tracking
- `WavFile.BextTag` property for accessing bext metadata

#### WAVEFORMATEXTENSIBLE Support
- `WavAudioPropertiesParser.ParseExtended` for parsing extensible fmt chunks
- `WavExtendedProperties` struct with:
  - ValidBitsPerSample for actual signal precision
  - ChannelMask for surround sound speaker positions
  - SubFormat for actual audio format (PCM, IEEE Float, A-Law, mu-Law)
- `WavChannelMask` constants for speaker positions (5.1, 7.1, etc.)
- `WavSubFormat` enum for format identification
- `WavFile.ExtendedProperties` property for accessing extended audio info

#### Ogg CRC Validation
- Optional `validateCrc` parameter on `OggVorbisFile.Read`, `ReadFromFile`, `ReadFromFileAsync`
- When enabled, validates CRC-32 checksums on each Ogg page
- Disabled by default for performance (existing behavior)
- Useful for detecting file corruption in critical applications

#### Security
- Integer overflow protection for malformed chunk sizes
  - AIFF/AIFC: Reject chunks claiming sizes > int.MaxValue
  - RIFF/WAV: Reject chunks and INFO fields claiming sizes > int.MaxValue
  - Defense-in-depth checks added to AiffChunk, RiffChunk, and RiffInfoTag

### Changed
- Test count increased from 1528 to 1658 (+130 tests)

## [0.1.0] - 2025-12-26

### Added

#### Core Infrastructure
- `BinaryData` immutable binary wrapper with Span<T> support
- `BinaryDataBuilder` mutable builder with ArrayPool integration for reduced GC pressure
- Big-endian and little-endian integer parsing (16, 24, 32, 64-bit)
- Syncsafe integer support for ID3v2 format
- String encoding/decoding (Latin-1, UTF-8, UTF-16 with BOM detection)
- CRC computation (CRC-8, CRC-16-CCITT, CRC-32)
- Pattern matching operations (IndexOf, Contains, StartsWith, EndsWith)
- Hex string conversion
- Abstract `Tag` base class with standard metadata properties
- Abstract `Picture` base class with picture type support
- `TagReadResult<T>` for safe parsing without exceptions
- Multi-target framework support (netstandard2.0, netstandard2.1, net8.0, net10.0)

#### ID3 Support
- ID3v1 tag reading and writing
  - ID3v1.0 and v1.1 detection
  - Genre lookup table (129 standard genres)
  - Track number support (v1.1)
- ID3v2 tag support (versions 2.3 and 2.4)
  - Header parsing with flags and syncsafe sizes
  - Text frames (TIT2, TPE1, TALB, TYER, TDRC, TCON, TRCK, TPE2, TPOS, TCOM, TBPM, TENC, TSSE, TIT1, TIT3, TPE4, TKEY, TMOO, TMED, TLAN)
  - Picture frames (APIC) with description and multiple picture types
  - Multiple text encodings (Latin-1, UTF-8, UTF-16 BE/LE)
  - Tag rendering with proper padding management
  - Extended header support (v2.3 and v2.4)
  - AlbumArtist, DiscNumber, Composer, and BeatsPerMinute properties

#### Xiph Format Support
- FLAC file container
  - Magic number validation ("fLaC")
  - Metadata block parsing (STREAMINFO, VORBIS_COMMENT, PICTURE)
  - CRC validation
- Vorbis Comment support
  - Case-insensitive field handling
  - UTF-8 encoding throughout
  - Multiple values per field
  - Standard field mappings (TITLE, ARTIST, ALBUM, DATE, GENRE, TRACKNUMBER)
  - Extended fields (ALBUMARTIST, DISCNUMBER, COMPOSER)
  - Picture embedding (base64-encoded METADATA_BLOCK_PICTURE)
- Ogg Vorbis file support
  - Ogg page parsing with segment tables
  - CRC-32 validation
  - Vorbis comment extraction from packets

#### File I/O
- `IFileSystem` abstraction for testability
- `DefaultFileSystem` singleton for real file operations
- `FileHelper.SafeReadAllBytes` with consistent error handling
- `FileHelper.SafeReadAllBytesAsync` with cancellation support
- `FlacFile.ReadFromFileAsync` and `OggVorbisFile.ReadFromFileAsync`
- `AtomicFileWriter` for safe file writes (temp file + rename pattern)
- `FlacFile.SaveToFile` and `FlacFile.SaveToFileAsync` for FLAC writing

#### Media Properties
- `IMediaProperties` interface for audio duration and quality information
- `AudioProperties` struct with Duration, Bitrate, SampleRate, Channels, BitsPerSample
- FLAC media properties from STREAMINFO block
- Ogg Vorbis media properties from identification header

#### ID3v2 Comment Frame
- COMM frame support for ID3v2 comments
- Language code (ISO 639-2) and description support
- Multiple encodings (Latin-1, UTF-8, UTF-16)

#### ID3v2 User-Defined Text Frames
- TXXX frame support for custom metadata fields
- Multiple text encodings (Latin-1, UTF-8, UTF-16)
- GetUserText/SetUserText API for named fields

#### Extended Metadata Support
- ReplayGain tag support for ID3v2 (via TXXX frames)
  - Track gain/peak and album gain/peak
- ReplayGain tag support for Vorbis Comments
  - REPLAYGAIN_TRACK_GAIN, REPLAYGAIN_TRACK_PEAK, REPLAYGAIN_ALBUM_GAIN, REPLAYGAIN_ALBUM_PEAK
- MusicBrainz ID support for ID3v2 (via TXXX frames)
  - Track ID, Release ID, Artist ID, Release Group ID, Album Artist ID
- MusicBrainz ID support for Vorbis Comments
  - MUSICBRAINZ_TRACKID, MUSICBRAINZ_ALBUMID, MUSICBRAINZ_ARTISTID, MUSICBRAINZ_RELEASEGROUPID, MUSICBRAINZ_ALBUMARTISTID

#### Lyrics & Additional Metadata
- USLT (Unsynchronized Lyrics) frame support for ID3v2
  - Multi-language support with ISO 639-2 language codes
  - Description field for multiple lyrics per file
  - Full encoding support (Latin-1, UTF-8, UTF-16)
- UFID (Unique File Identifier) frame support for ID3v2
  - MusicBrainz Recording ID via canonical UFID frame
  - Binary and string identifier formats
- Extended tag properties (ID3v2 and Vorbis Comments)
  - Conductor (TPE3 frame)
  - Copyright (TCOP frame)
  - Compilation flag (TCMP frame)
  - TotalTracks and TotalDiscs properties
  - EncodedBy (TENC / ENCODED-BY) and EncoderSettings (TSSE / ENCODER)
  - Grouping (TIT1 / GROUPING), Subtitle (TIT3 / SUBTITLE), Remixer (TPE4 / REMIXER)
  - InitialKey (TKEY / KEY), Mood (TMOO / MOOD), Language (TLAN / LANGUAGE)
  - MediaType (TMED / MEDIA), Barcode (TXXX:BARCODE / BARCODE), CatalogNumber (TXXX:CATALOGNUMBER / CATALOGNUMBER)

#### Performer Role Support
- PerformersRole property for musician credits
  - ID3v2 TMCL (Musician Credits List) frame support
  - ID3v2 TIPL (Involved People List) frame support
  - ID3v2 IPLS (v2.3 Involved People) frame support
  - Vorbis Comment PERFORMER_ROLE field support
  - InvolvedPeopleFrame class for parsing/rendering role-person pairs

#### TagTypes Enum & Array Properties
- `TagTypes` flags enum for identifying tag format types (Id3v1, Id3v2, Xiph, Apple, Asf, etc.)
- `TagType` abstract property on base `Tag` class
- Array properties for multi-value metadata:
  - `Performers[]` - Multiple artists/performers with null-separator support (ID3v2) and multi-field support (Vorbis)
  - `AlbumArtists[]` - Multiple album artists
  - `Composers[]` - Multiple composers
  - `Genres[]` - Multiple genres
- `IPicture` interface for picture abstraction (TagLib# API compatibility)
- `Pictures` property returns `IPicture[]` for format-agnostic picture access
- Format-specific properties renamed: `PictureFrames` (ID3v2) and `PictureBlocks` (Vorbis)

#### Sort Fields & TagLib# Parity
- ComposerSort (TSOC / COMPOSERSORT) - Sort order for composer names
- DateTagged (TDTG / DATETAGGED) - ISO 8601 tagging timestamp (ID3v2.4 only)
- Description (TXXX:DESCRIPTION / DESCRIPTION) - Content synopsis
- AmazonId (TXXX:ASIN / ASIN) - Amazon Standard Identification Number
- ~~MusicIpId~~ - Removed (MusicIP service discontinued, use AcoustID instead)
- Extended MusicBrainz identifiers (ID3v2 and Vorbis Comments):
  - WorkId - Musical work/composition identifier
  - DiscId - CD table of contents hash
  - ReleaseStatus - official, promotional, bootleg, pseudo-release
  - ReleaseType - album, single, ep, compilation, etc.
  - ReleaseCountry - ISO 3166-1 alpha-2 country code

#### High-Level MP3 API
- `Mp3File` class for unified ID3v1/ID3v2 access
- Automatic ID3v2 preference with ID3v1 fallback
- Read/write support with atomic file saves
- Async file operations with cancellation support

#### Ogg Vorbis Write Support
- `OggVorbisFile.Render` for rebuilding files with updated metadata
- `SaveToFile` and `SaveToFileAsync` for atomic file saves
- Proper Ogg page segment table handling for multi-packet pages

#### Examples
- BasicUsage example demonstrating BinaryData operations
- TagOperations example showing all tag reading/writing features

#### Project Infrastructure
- GitHub Actions CI workflow for cross-platform builds (Ubuntu, Windows, macOS)
- Dependabot configuration for automated dependency updates
- Comprehensive test suite (1015 tests)
- Malformed input test suite for security and robustness
- Clean-room implementation (no TagLib# code)

### Changed
- `BinaryData(byte[])` constructor now copies the array to ensure true immutability

[Unreleased]: https://github.com/decriptor/TagLibSharp2/compare/v0.7.0...HEAD
[0.7.0]: https://github.com/decriptor/TagLibSharp2/releases/tag/v0.7.0
[0.6.0]: https://github.com/decriptor/TagLibSharp2/releases/tag/v0.6.0
[0.5.0]: https://github.com/decriptor/TagLibSharp2/releases/tag/v0.5.0
[0.4.0]: https://github.com/decriptor/TagLibSharp2/releases/tag/v0.4.0
[0.3.0]: https://github.com/decriptor/TagLibSharp2/releases/tag/v0.3.0
[0.2.1]: https://github.com/decriptor/TagLibSharp2/releases/tag/v0.2.1
[0.2.0]: https://github.com/decriptor/TagLibSharp2/releases/tag/v0.2.0
[0.1.0]: https://github.com/decriptor/TagLibSharp2/releases/tag/v0.1.0
