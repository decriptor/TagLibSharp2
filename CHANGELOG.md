# Changelog

All notable changes to TagLibSharp2 will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Breaking Changes

- **Changed**: `OggFlacFile.Tag` is a `FlacTag` view, as `FlacFile.Tag` is, not the `VorbisComment`. Its `TagType` is `Xiph | FlacMetadata`, and its `Render` throws `NotSupportedException`. Use `OggFlacFile.VorbisComment` for the comment itself (#284)
- **Changed**: `IMediaFile` has a new `PicturesLoaded` property. A type outside the library that implements `IMediaFile` must add it. Audio and video files return true unless they were read with `SkipPictures`. `StillImageFile` returns true even then, because the image is the picture (#157)
- **Changed**: `MediaFile.ReadAsync (path, default)` and `MediaFile.ReadAsync (stream, default)` no longer compile: `default` now matches both the old overload and the new one that takes `MediaReadOptions` (CS0121). Pass `null`, or name the parameter (#157)
- **Changed**: `AiffFile.Tag` is now a get-only `Tag?` view over the ID3 chunk and the native AIFF text chunks (it was a settable `Id3v2Tag?`). Assign or read the ID3 tag through the new `AiffFile.Id3v2Tag` property; code that assigned `AiffFile.Tag` or used ID3-only members on it no longer compiles. `AiffFile.Tag.Render()` throws `NotSupportedException`, as the other combined views do; render the `AiffFile` instead
- **Changed**: `Id3v2Tag.IsEmpty` is false when the tag holds any frame, including lyrics, ratings, pictures, comments, user text, URLs and private frames. It used to check only the basic fields, so WAV and AIFF saves dropped an ID3 chunk that held only, for example, a composer, a publisher or a BPM
- **Changed**: `Tag` is no longer null on a tagless `Mp3File`, `AacFile`, `DsfFile`, `DffFile`, `MpegPsFile`, `AiffFile`, `FlacFile`, `WavPackFile`, `MonkeysAudioFile` or `MusepackFile`, nor `IMediaFile.Tag` on a tagless `WavFile` or on an `Mp4File` with no `ilst`. It is an empty view whose `TagType` is `None`: test `Tag.IsEmpty` (no standard field and no picture), or the format's stored-tag properties, to find an untagged file. Reading the view does not change the file; the first value written creates the format's tag on save (ID3v2 for MP3, AAC, DSF, DFF and MPEG-PS, the ID3 chunk for AIFF and WAV, a Vorbis comment for FLAC, APEv2 for WavPack, Monkey's Audio and Musepack, an `ilst` for MP4; `Mp4File.Tag` itself stays null until then). On WAV that is an `id3 ` chunk rather than RIFF INFO, which holds one value per field; reading the view leaves `WavFile.InfoTag` null. A write that leaves the tag the view created empty (null, `Clear`, writing back an empty value, or a value set and later cleared) removes it again, so the save writes the file as a save with no edit does; a save also writes nothing for a created tag emptied through the stored-tag property (`Id3v2Tag`, `ApeTag`, `VorbisComment`, `Mp4File.Tag`), and a reference to a tag the view dropped no longer reaches the file. The view's `SupportsCustomFields` answers for the tag its first write creates. `Tag` is null after `Dispose`. On a tagless DSF, DFF, WavPack, Monkey's Audio or Musepack file it is a `CombinedTag`, not an `Id3v2Tag` or `ApeTag`, and so is `IMediaFile.Tag` on an MP4 with no `ilst`. Still images that have no text store (TIFF, DNG, BMP, PCX, Netpbm, SVG) still return null. `MediaFileResult.Tag` is the opened file's `Tag`, read each time it is read, so it is that view too (it was null for a tagless WAV, DSF or DFF file).
- **Changed**: ID3v2 text lists split on NUL only, in v2.2, v2.3 and v2.4. `Performers`, `AlbumArtists`, `Composers`, `Genres` and `GetTextFrameValues` no longer split on `/`, so a v2.3 `AC/DC` reads as one value, as ffprobe, exiftool and MediaInfo read it. Writes join on NUL in v2.4, and with `/` in v2.3 (and v2.2 written as v2.3) for the five frames ID3v2.3.0 §4.2 defines as slash-separated (`TPE1`, `TCOM`, `TEXT`, `TOLY`, `TOPE`) (#286). This applies to ID3v2 in MP3, WAV, AIFF, DSF, DFF, raw AAC, MPEG-PS and AVI; `n/m` numbers and `(17)` genres are unchanged
- **Changed**: `ApePicture.GetKeyForPictureType` and `GetKey` return `Cover Art (<PictureType name>)` for a role without its own key, instead of `Cover Art (Front)`; `LeadArtist` is `Cover Art (LeadArtist)`, no longer `Cover Art (Artist)`. `GetPictureTypeForKey` reads those names in any case and with a space between words (`Cover Art (Lead Artist)`), and returns `Other` for a null key and for a key that is not a role's name, such as `Cover Art (3)` or `Cover Art (Other, BackCover)`
- **Changed**: an `Mp4File` with a video track reports it: `IMediaFile.VideoProperties` is no longer always null, `MediaTypes` includes `Video` (and is `Video` alone for a file with no audio), and `Properties` describes the audio track only. A track that another track names as chapters (`tref`/`chap`), such as Apple's chapter images in an `.m4a`, is neither the video nor the audio, so such an `.m4a` still reports `Audio` alone
- **Changed**: `Mp4Picture.PictureType` returns the role this library stored in the `covr` data atom's locale (see Added) instead of always `FrontCover`. A picture whose locale is 0, or any real country or language, is still `FrontCover`

### Added

- `DsfChannelType.ThreePointOne` (5), `FivePointZero` (6) and `FivePointOne` (7), named after the Channel Type values of the DSF specification 1.01 (#260)
- `AsfFile.FileProperties` (`AsfFileProperties?`) exposes the File Properties Object the header holds, or null when it has none (#250). `AsfFileProperties.IsBroadcast` (#249), which tells why a file still being written reads a duration of 0, could only be reached by parsing the file again; the file ID, size, creation date, packet counts, durations, flags and bit rate can now be read too. Every read entry point fills it, `SkipPictures` reads included. A header with more than one (the specification allows one) gives the last
- `WavFile.SaveToFile ()` and `AiffFile.SaveToFile ()` save back to `SourcePath` through the file system the file was read with (or the one given), as every other format does, so `file.Tag.Title = x; file.SaveToFile ();` works on WAV and AIFF (#235). They refuse as `SaveToFileAsync ()` does: a file not read from a path, or read with `SkipPictures`. `WavFile.Tag` and `AviFile.Tag` are public; each was only the explicit `IMediaFile.Tag`, so `wav.Tag` and `avi.Tag` did not compile on a `WavFile` or `AviFile` variable. On a WAV file with both an ID3v2 tag and an INFO list, `Tag` is now a view over both, ID3v2 first, so a set or `Clear` reaches both and ffprobe, ExifTool and MediaInfo show no stale copy (it was the ID3v2 tag alone, and the INFO list kept the old values). `AviFile.Tag` is the INFO tag, combined with the ID3v2 tag when there is one, and is never null, after `Dispose` too; on an AVI with no ID3v2 tag a field INFO cannot hold, such as a MusicBrainz ID, is not stored. After a successful save over its source a WAV, AVI or AIFF file's view goes on without a tag the save emptied and did not write, as a fresh read of the saved file has none, so the next value set through `Tag` goes where that read's would; the emptied tag stays the file's, so a value set later through a reference to it is written; a kept ID3v2 tag becomes a new ID3v2.4 tag, as a view creates one, and the view's next write that needs an ID3v2 tag uses it. After a save to another path the object still describes its source
- `Mp4File.VideoProperties` (`VideoProperties?`) gives the width, height, codec, duration and rotation of the first video track, or null without one. Width and height are the sample entry's coded size, as ffprobe and MediaInfo report it: the track matrix is not applied and the pixel aspect ratio is ignored. An `mp4v` track's codec comes from its `esds` object type (MPEG-4, MPEG-1 Video, MPEG-2 Video, JPEG, PNG, JPEG 2000)
- `VideoProperties.Rotation`: the clockwise rotation, 0 to 359 degrees, that the file asks a player to apply. MP4 and QuickTime read it from the track header matrix (0 when the matrix mirrors or skews the picture); Matroska reads `ProjectionPoseRoll` for a rectangular projection with no yaw or pitch. Other formats report 0
- JPEG `Tag.Title` reads and writes the title. It is stored in XMP `dc:title` as one `x-default` item, in a new XMP segment after the JFIF and Exif segments when the file has none, and read from there or from IFD0 `XPTitle` (0x9C9B) when the XMP has none. A set or a clear removes every `XPTitle` through the plain-structure Exif edit, so ExifTool, Exiv2, macOS ImageIO, Spotlight and TagLib# show the new title. A title whose XMP would not fit in one 64 KB APP1 segment, or that XML cannot hold, is refused, as is an edit when extended XMP holds a title. IPTC `ObjectName` and Exif `ImageDescription` are not changed, so after a clear ImageIO can still show an IPTC `ObjectName` as the title
- MP4 `covr` pictures keep a role other than front cover by a private convention: the data atom's locale holds the role, one higher than the ID3 picture type, in its top byte, a country byte no real locale uses. AVFoundation, QuickLook, ffprobe, ExifTool and MediaInfo still show the image as a cover; a reader that matched the locale to the user's country would skip it. APE cover items keep every picture role
- Tagless MP3, AAC, DSF, DFF, MPEG-PS, AIFF, WAV, FLAC, WavPack, Monkey's Audio, Musepack and MP4 files accept `file.Tag.Title = …` and the other tag setters without a tag being created first
- `MediaReadOptions.SkipPictures` reads a file without its embedded pictures (#157). `MediaFile.Read`, `ReadAsync` and `ReadFromData` take the options; the existing overloads read every picture as before. A skip read returns what a full read returns once its pictures are cleared, `Tag.Pictures` is empty and `PicturesLoaded` is false; a file that a full read rejects is rejected with the same error. Three things differ from clearing a full read with `Tag.Pictures = []`: an APE text or locator item under a "Cover Art" key is kept, because only a binary one is a picture; `Tag.TagType` and `Tag.IsEmpty` describe what remains, so a tag that held only pictures reads as absent; and `AiffFile.AllChunks` holds the ID3 chunk without its picture frames. The pictures left out are FLAC PICTURE blocks, `METADATA_BLOCK_PICTURE` comments in FLAC, Ogg Vorbis, Opus and Ogg FLAC (a value that does not decode as a picture stays a text field, as in a full read), Ogg FLAC PICTURE blocks, ID3v2 APIC and PIC frames in MP3, WAV, AIFF, DSF, DFF, raw AAC, MPEG-PS and AVI, MP4 `covr` items and QuickTime artwork keys, ASF `WM/Picture` descriptors and Metadata and Metadata Library records, APE binary "Cover Art" items in Monkey's Audio, WavPack, Musepack and raw AAC, Matroska image attachments, and the Audible cover. Each walk takes its decisions from the full reader's own rules for that structure, and what it cannot walk it hands to that reader unchanged, so both reads parse the same items. A file path or seekable stream seeks past each picture payload; an ID3 tag unsynchronised as a whole (v2.2, v2.3) and a `METADATA_BLOCK_PICTURE` value are read through once to decode them, and are not kept. Where a walk cannot decide without the picture bytes (a comment value it dropped turns out not to be a picture, Ogg pages that the packet scan would stop on, or Ogg pages that leave a packet open at the end), that part is read as a full read reads it and its pictures are dropped. `ReadFromData` and a stream that cannot seek are walked the same way in memory, so they return what a stream read of the same bytes returns, and keep no copy of a picture. Saving a file read this way fails with "Cannot save because pictures were not loaded. Read the file again without SkipPictures." and writes nothing. `Render` stays available and writes what a full read with its pictures cleared writes, except that it also leaves out ASF Metadata Library `WM/Picture` records, which a full read keeps as raw records; the Audible cover chunk, which `Render` never changes, stays. A WAV, AIFF, DSF or DFF file read with `SkipPictures` by `ReadFromData` or from a stream keeps no copy of its sound, as a stream read keeps none, so its `Render` throws `InvalidOperationException` when it has sound to write; read it from a path to render it. A still image is the picture, so it keeps its bytes and saves. `ReadAsync` for MP3, FLAC, MPEG-PS, Audible and AVI calls the synchronous skip reader
- `Tag.GetCustomField`, `Tag.SetCustomField`, `Tag.RemoveCustomField`, and `Tag.SupportsCustomFields` read,
  write, and remove a named field with one or more values on any tag (#112). The field lives in the format's
  own storage: a Vorbis comment field, an APE text item, an ID3v2 `TXXX` frame, an MP4 `----:com.apple.iTunes`
  freeform atom, an ASF attribute, a file-level Matroska `SimpleTag`, or a RIFF INFO chunk (saved in WAV and
  AVI under the file's CSET rules, #300). ID3v1 reports no support. `CombinedTag` (MP3, raw AAC,
  AVI with an ID3v2 chunk, MPEG program streams), `FlacTag`, and the AIFF view (`AiffFile.Tag`) forward the
  members. A combined view writes the values into every tag that can store them and removes the name from a
  tag that cannot (RIFF INFO holds one value), so no tag keeps an older value. On ASF the first value goes to
  the Content Description or Extended Content Description and the others to the Metadata Library Object, as
  Windows writes them. `GetCustomField`, `Performers`, `AlbumArtists`, `Composers`, and `Genres` read every
  value; `SetCustomField` and those four properties write them back the same way; a remove, a mapped setter
  given a new value, and `Clear` drop the Metadata Library values too. ASF follows the write-back rule of
  ID3v2, APE, and Vorbis Comments (`Tag.IsWriteBack`): writing back the exact value a mapped property read
  changes nothing, `null` always clears, a stored value the getter cannot read included (the DWORD year
  mutagen writes, say), and `CopyTo` always replaces. A single-value ASF getter returns the first non-empty
  value of its attribute (a string, a number, or a BOOL), from the Content Description or Extended Content
  Description and then the Metadata and Metadata Library Objects, as the ID3v2, APE, and Vorbis Comment
  getters do, and `IsCompilation = false` clears a true stored in any of them.
- `MatroskaFile.Tracks` lists the first 4096 known-size `TrackEntry` elements as `MatroskaTrack` objects, and `MatroskaFile.IsTrackListTruncated` tells when a file had more. Each track has `TrackNumber`, `TrackUid`, `TrackType`, `CodecId`, `IsDefault`, and `IsEnabled` (RFC 9559 §5.1.4.1).
- `MatroskaTrack.IsEnabled` is written back on save. A stored `FlagEnabled` is rewritten in place. A missing one is added to the `TrackEntry`, taking the room from the `Void` right after `Tracks` when it has enough so no element moves; otherwise everything after `Tracks` moves once, with every SeekHead, Cues and Cluster `Position` value and CRC-32 updated, each widened when it no longer fits. Adding a FlagEnabled (minver 2) also makes the EBML header's `DocTypeVersion` at least 2: a stored lower value is raised, and an empty or missing one is written (RFC 9559 section 7); no Segment Position moves. A track the caller did not set keeps its bytes.
- `AiffFile.Id3v2Tag`, and `AiffFile.Title`, `Artist`, `Comment` and `Copyright`
- MPEG program streams and MPEG video elementary streams (`.mpg`, `.mpeg`, `.mpe`, `.vob`, `.mpv`, `.m1v`, `.m2v`): `MpegPsFile` and `MediaFormat.MpegPs`. Reads the systems version (ISO/IEC 11172-1 or 13818-1), MPEG-1/MPEG-2 video size, frame rate and bit rate, the first audio stream (MPEG audio, AC-3, LPCM; DTS identified), and the duration from the first and last time stamps, reading only the head and the tail of the stream. Elementary video takes its duration from GOP time codes. An ID3v2 tag in front of the stream, an ID3v2.4 tag appended after it with a `3DI` footer (the layout TagLib# writes; ID3v2.4 structure 3.4 and 5), and an ID3v1 tag are read and written where they are, leaving one ID3v2 tag; the stream bytes are copied unchanged and a save with no tag change is byte-identical. A file that starts with ID3v2 followed by a pack header opens as a program stream, not MP3 (#108)
- MP4 QuickTime metadata whose `meta` handler is `mdta` is read and written through its `keys` atom, in `moov/udta/meta` (where ffmpeg's `-movflags use_metadata_tags` writes it) and in `moov/meta` (where QuickTime and Apple devices write it). The handler and each key's namespace are checked first ([QTFF metadata handler atom](https://developer.apple.com/documentation/quicktime-file-format/metadata_handler_atom)). Apple's `com.apple.quicktime.*` keys that have a property (title, displayname, artist, album, comment, composer, copyright, description, encodedby, genre, publisher, year, software, keywords, artwork), ffmpeg's names (title, artist, album, album_artist, composer, date, comment, genre, copyright, description, grouping, lyrics, encoder, encoded_by, publisher, the five sort_* fields, category, keywords, track and disc as `n/m`, compilation, gapless_playback, podcast, rating) and every other name outside `com.apple.quicktime.*` as a freeform field (com.apple.iTunes, or org.musicbrainz for the MusicBrainz names; another mean is written as `mean:name`, which reads back only for a mean made of letters, digits, `.`, `-` and `_` with at least one dot, such as `org.example`; any other mean comes back as part of the name) map to their properties, and a `udta`-namespace key to its atom. Unmapped `com.apple.quicktime.*` keys (make, model, location, creationdate and the like) are kept as they are. A set replaces every item its field was read from (keyed items, an iTunes atom a lenient writer such as mutagen added beside them, and items the reader could not take, such as a vinyl track `A1`) with one item at the field's key index, where the first one was; a field with no key gets one named the way the file names its keys. No iTunes atom is written into an `mdta` meta; one found there is kept until its field is set. In `udta/meta` it wins over the keyed item, being the newer edit (mutagen adds one when it edits an ffmpeg file); in `moov/meta` the keyed item wins, as in AVFoundation, which ignores iTunes atoms there. An unedited save writes every item back as it was, in order. A `moov/meta` with an `mdta` handler beside `udta/meta` (an ffmpeg file that Apple software or ExifTool gave keys) is merged in and wins for the fields it declares, since QTFF gives metadata precedence over user data that declares the same information; AVFoundation reads it the same way. A set writes the new value to both metas, so every reader shows it. Assigning a tag or copying one in from another file replaces only the mapped fields, in every meta the file has: items the tag does not map (Apple's make, model, location and creation date, any other unmapped key, an unknown iTunes atom such as `orch`, an iTunes Store purchase's `apID`, `purd`, `cnID` and `stik`) are kept as they are. Copied into an iTunes ilst, an iTunes tag brings its own unknown atoms (replacing the target's atom of the same type); a keyed meta takes no iTunes atom, and a keyed tag's items mean nothing without its keys, so those stay behind. `Clear()` and `Tag = null` remove all metadata of every meta, mapped or not, including those unmapped items, their keys, and a damaged `keys` atom (which would otherwise keep ffmpeg from opening the file). They also remove the iTunes gapless info (`iTunSMPB`, `GaplessInfo`): in a file without an edit list, players that rely on it then play the encoder's priming and padding samples, as after an ExifTool or mutagen strip. A `moov/meta` with another handler (an iTunes ilst) is not QuickTime metadata and is not read; its copies of mapped fields (`©nam`, `covr`, `----` and the rest) are dropped by a set of that field and by an assigned tag, and its other atoms are kept until `Clear()` or `Tag = null`. A damaged `keys` atom maps nothing and is kept as it is until the tag is cleared. TagLib# and mutagen do not read keyed items.
- `AudibleFile` and `AudibleTag` read and write Audible `.aa` audiobooks: the text dictionary (title, author, narrator, provider, dates, descriptions, keywords, copyright, short and parent titles, product and title IDs, and any other key through `GetValue`/`SetValue`), the cover image, and the duration. A save rewrites the dictionary and moves every table-of-contents offset, the declared file size, and the cover position by the change in its size. The encrypted audio and the DRM keys are copied unchanged; `SetValue` refuses `codec`, `HeaderSeed`, `HeaderKey`, and `EncryptedBlocks`, and `Clear` keeps them. `MediaFormat.Audible` and `TagTypes.Audible` are new, and `.aa` is detected by its magic or extension. Edited `.aa` files have been checked with ffprobe, ffmpeg, and ExifTool, not with Audible's own apps, which may check a digest the file stores; keep a copy of the original or save to a new path.
- `.aax` opens as MP4 by extension as well as by content. `Mp4Tag` and `Mp4File` gain `Narrator` (`©nrt`), `ShortTitle` (`@sti`), `ParentTitle` (`@pti`), `ParentShortTitle` (`@PST`), `ParentProductId` (`@ppi`), `ProductId` (`prID`), `ReleaseDate` (`rldt`), and `ProductVersion` (`VERS`). An Audible `aavd` sample entry reports AAC.
- Matroska: setting `Pictures` writes image attachments (RFC 9559 sections 5.1.6 and 21.1). A new front cover is named `cover.` plus the extension of its media type (`cover.jpg`, `cover.png`; another image type such as GIF becomes `cover.gif`, although RFC 9559 recommends only JPEG and PNG for covers). It goes first unless the file keeps its normal cover (`cover.*`); that one keeps its place and the new one goes after the kept attachments. A kept `small_cover` or `cover_land` is not the normal cover. Other picture types get names such as `back.jpg` or `artist.png`, which read back as their type. The description goes in `FileDescription`. An attachment that matches a picture, compared with the media type as stored, keeps its `FileName`, `FileUID` and bytes. A new `FileUID` is random, nonzero and different from every `FileUID` in the file. Fonts and other non-image attachments are kept. Removing a picture removes only its attachment and any tag that targeted only that attachment.
- Matroska: a new or moved `Attachments` element goes after the last Cluster or in a Void, and gets an entry in the first SeekHead. The SeekHead can widen its size field to grow into the Void after it.
- Matroska/WebM chapters (#114): `MatroskaFile.Chapters` reads and writes editions (`MatroskaEdition`) and nested chapter atoms (`MatroskaChapter`) with UID, string UID, start and end time, display strings with languages and countries (`MatroskaChapterDisplay`), and the enabled and hidden flags (RFC 9559 section 5.1.7). New UIDs are random and nonzero. Chapter titles never become `Tag.Title`. WebM saves write only the chapter elements WebM supports, edited or not. A save fails when a chapter it adds or changes ends before it starts, starts outside its parent, or lacks an end in an ordered edition (RFC 9559 section 20.2); the error names the chapter by position and UID. A chapter that was not changed is not checked and, in a Matroska file, is written back byte for byte; one moved to another edition or parent, or in an edition whose own values changed, is checked with everything nested in it. An added edition without chapters is not an edit. Atom nesting (32 levels) and parsed children (65,536) are bounded; the rest is kept as one copy of its bytes, so memory stays linear. `Clear()`, `RemoveEdition`, and a removal through `Editions` remove a `Chapters` element even when it held no chapter atoms. An edited `Chapters` element goes in front of the first Cluster (RFC 9559 section 6.6), moving what follows, so a reader that goes front to back finds it; with an ordered edition it goes after the first Info and before the first Tracks, as section 6.6 asks, when the file has them in that order.
- **MP4 chapters** (#113): `Mp4File.Chapters` reads and replaces the chapter list, with the new `Mp4Chapter`
  type (start time, title, derived end time). Reading takes the QuickTime chapter track (the text track named
  by a `tref`/`chap` reference), then the Nero `chpl` box. Saving writes both: `chpl` (first 255 chapters) and
  the chapter track (an existing one keeps its track ID; otherwise a new disabled text track is added and
  referenced from every sound and video track). New chapter samples go in their own `mdat` after `moov`, and
  every other track's chunk offsets move with them. That `mdat` replaces the one an earlier chapter save wrote,
  so repeated edits do not grow the file. A save that leaves the list alone keeps the chapter bytes.
  Chapter samples in movie fragments are read; changing chapters whose track has, or may have, samples in movie
  fragments fails with an error instead of leaving a second list. A replaced track keeps its language, handler,
  and flags. New tracks use `nmhd` and `tx3g` in MP4 (Apple TN2174) and `gmhd` and the QTFF `text`
  description in QuickTime files (major brand `qt  `, or no `ftyp`). A chapter sample that is not valid
  UTF-8/UTF-16 text yields to `chpl`. Clearing also removes Apple chapter image and URL tracks.
  A set replaces every chapter title track with the one list: other title tracks (for example one per
  language) are removed, and a track whose chapter reference named one then names the rebuilt track. A
  chapter URL track (samples with an `href` modifier, 3GPP TS 26.245 §5.17.1.5) and chapter image tracks stay.
  Chapters and the tag are separate: `ClearAllMetadata()` and `Tag = null` keep the chapters, and
  `Chapters = []` keeps the tag.
- `AviFile` reads and writes AVI files (RIFF `AVI ` form, including OpenDML `odml`/`indx` and `AVIX` forms). `MediaFile.Read` detects them as `MediaFormat.Avi`; WAV stays the `WAVE` form.
  - Properties: duration (OpenDML `dmlh` total frames when present, timed by the video stream's rate and scale), video width, height, frame rate and BITMAPINFOHEADER FourCC, and the first audio stream's WAVEFORMATEX sample rate, channels, bits and bitrate.
  - Tags: every `LIST INFO` in the first RIFF form (`InfoTag`) and an ID3v2 tag in an `ID32` chunk (`Id3v2Tag`). The unified `Tag` puts INFO first.
  - Saving keeps the `movi` sample bytes. New tags reuse the tag and `JUNK` space between `hdrl` and `movi`, so nothing moves; when they do not fit, the data moves and the RIFF size, absolute `idx1` offsets, `indx` super index entries, and each standard index's base offset (or, when the base stays put, each entry whose data moved) are shifted. A save is refused, without writing, when an index cannot be verified first. A changed tag chunk cut off by the end of the file is turned into `JUNK`, so a removed value does not return. An unchanged save writes the original bytes.
  - A file whose RIFF size is still the streaming placeholder 0xFFFFFFFF reports no duration: its frame counts were never filled in.
  - AVI INFO text honours a `CSET` chunk (code page 65001, 1252, 0 or 28591); without one, valid UTF-8 (ffmpeg's and TagLib#'s encoding) is read as UTF-8 and other text as Windows-1252. On save, an unchanged value keeps its exact bytes and the file keeps its `CSET` (or its absence); changed values are written in the file's code page when they fit it (ASCII only when there is no `CSET`), otherwise the list becomes UTF-8 with a `CSET` of code page 65001 before it. When the list becomes UTF-8, untouched text in a declared code page decoded exactly (1252, 28591, 0) is rewritten as the same text in UTF-8, and untouched text whose code page is a guess because of a byte its declared code page leaves undefined (0x81, 0x8D, 0x8F, 0x90, 0x9D in 1252; 0x80-0x9F under code page 0) as the UTF-8 of the text read (#220). With no `CSET`, or a `CSET` of a code page not decoded here (for example Shift-JIS or cp1251), untouched text that is not UTF-8 keeps its bytes, the changes are written by the read rule, and such a `CSET` is dropped. A CSET rewritten to 65001 keeps the file's country, language and dialect codes. The five undefined 1252 code points are never written as 1252 bytes; a value holding one goes to UTF-8. WAV INFO follows the same CSET rules (#300).
  - A path save copies `movi` in 64 KB pieces and patches `idx1` and OpenDML indexes from the source, so it no longer loads the file. `Render` and `SaveToFile(path, span)` still build one buffer. `MediaFile.Read` and `AviFile.ReadFromFile` read only the header and tag chunks.
- Matroska `AlbumArtistSort` and `ComposerSort`: `SORT_WITH` nested in the album-level `ARTIST` (`TargetTypeValue` 50) and in `COMPOSER`, with flat `ALBUM_ARTIST_SORT` / `COMPOSER_SORT` as the fallback. Clearing removes both forms at every level the getter reads. When the track inherits the album's `ARTIST`, writing either `ArtistSort` or `AlbumArtistSort` first copies that `ARTIST` to the track level, so the other sort is kept (#116).
- Still images: `MediaFile.Read` and `StillImageFile.Read`/`ReadFromFile`/`ReadFromFileAsync` open JPEG, PNG, GIF, BMP, PCX, Netpbm (PBM, PGM, PPM, PNM), TIFF, DNG, and SVG and report width and height. A TIFF or DNG reports the size exiftool's ImageSize gives (measured case by case): the width and height of the first IFD whose NewSubfileType is 0, the full-resolution image, in the order exiftool reads them (IFD0, its SubIFDs depth first with their next IFDs, then IFD0's next IFD), or else IFD0's; unlike exiftool, a width and a height come from one IFD, and a size of 0, a negative one or one past 2^31 - 1 is none. DNG is TIFF with the DNG version tag in IFD0. A table of any size whose entries fit in the data is read, as exiftool reads one of 65,535 entries, and SubIFD offsets are decoded as exiftool decodes them, with the same rules as the Exif pointers below (in BigTIFF also LONG8, SLONG8 and IFD8, but not UNDEFINED); the walk reads at most 4,096 IFDs, 64 SubIFD levels deep, and stops once it has read more entries than tables that do not overlap could hold. A classic IFD is read when 0, 2 or 4 bytes of its next-IFD field are present and is not read when 1 or 3 are (exiftool 13.55 drops that directory). When that directory is IFD0 the file is not opened, and the error is "IFD0's next-IFD field has 1 of its 4 bytes, so IFD0 is not read and the image has no size" (or 3 of its 4 bytes). A wholly missing next field is still read, with no next IFD. A JPEG whose frame height is 0 takes it from the DNL segment after the first scan (ITU-T T.81 §B.2.5). PNG text keywords (Title, Author, Description, Copyright, Creation Time, Comment) are written before the pixel data, the GIF comment after the header, and the JPEG COM marker before the scan; exiftool's PNG `Artist` keyword is read as the artist when there is no `Author`. `Render` copies every other byte, including the pixels and anything after the PNG IEND, the GIF trailer, or the JPEG EOI; a no-op save is byte-identical. A path save (`SaveToFile(path)` and `SaveToFileAsync`) copies those pixels in 64 KB pieces and writes the same bytes as `Render`. When a field changes, its copies elsewhere in the file change too: the XMP property (`dc:title`, `dc:creator`, `dc:description`, `dc:rights`, `exif:UserComment`) is replaced in place, keeping its start and end tags, or removed for null, in PNG `XML:com.adobe.xmp` and ImageMagick's `Raw profile type xmp`, JPEG APP1 XMP, and the GIF XMP extension; the Exif copies (IFD0 `ImageDescription`, `Artist`, `Copyright`, the Windows XP title, author and comment tags, and `UserComment`) are removed from PNG `eXIf`, ImageMagick's raw EXIF, and JPEG APP1 Exif, from every table exiftool reads with its Exif tags (measured with exiftool 13.55): IFD0 and the IFDs chained after it (IFD1, IFD2, ...), and every Exif IFD (0x8769), SubIFD (0x014A) and interoperability IFD (0xA005) any of them points at, however deep (exiftool shows a copy from any of them; ImageIO and TagLib# read a subset), each table walked once. A pointer is followed as exiftool decodes it: a BYTE, SHORT, LONG, SBYTE, SSHORT, SLONG or IFD value, or UNDEFINED with count 1; an Exif IFD pointer only with count 1, a GPS or interoperability pointer by its first value, SubIFDs by every value; a negative value, or values that do not all lie in the data, name nothing; two pointer arrays at one offset are each read by their own type. IFD0's Exif IFD and GPS pointers are also followed as TagLib# reads them, their 4-byte field taken as a LONG whatever their type and count (measured), so the copy TagLib# shows from such a table is removed too, and its GPS table is protected. A GPS table is read with its GPS tags only: nothing in it is edited and no pointer in it is followed. A table is walked when its entries fit in the data. A pointer whose table's entries do not fit is skipped, as readers skip it. A field edit runs only when that structure is plain, and nothing is written otherwise. It is not plain when a strip, tile or thumbnail offset or length (TIFF 6.0 tags 0x0111/0x0117, 0x0144/0x0145 and 0x0201/0x0202) is typed other than SHORT or LONG; when one of those arrays is named more than once (two tables, both sides of one pair, or the same tag twice in one table); when a complete pair names more values than half the bytes; when a classic next-IFD field has only one, two or three of its four bytes (a wholly absent next field stays editable; exiftool itself still reads a table that has two); when removing an entry would change whether exiftool reads that table's first entry, including a change no tag shows; or when a removed value shares a protected byte, or compacting a table would rewrite any protected range other than that table. Two protected ranges may share a byte. Clear does not use this gate. An edit with nothing to remove still saves. A save is also refused when the tables hold more entries than the data could without overlapping and the block's bytes could hold an entry with one of the field's tags, of any type; edits with nothing to remove save. The `Artist` and ImageMagick `exif:*` text keywords are dropped. A packet no XMP reader reads because it is not well-formed, and does not name a changed field, an ImageMagick raw profile that is not hex, and PNG text that is not zlib data or whose iTXt header is cut short, which no reader decodes, are kept as they are; compressed text past the shared inflation budget is refused, since it cannot be checked. A JPEG stores the comment and the title, and a GIF the comment; only their copies change. An XMP packet followed by NULs or padding (as ImageIO writes it) is edited and the tail kept, and GIF XMP written as data sub-blocks (ImageIO) is edited as well as the raw form with its magic trailer. A save that cannot update a copy (XMP that is not well-formed or has a DTD and names a changed field's property, a value XML cannot hold, an Exif block that is not classic TIFF and whose bytes could hold an entry with one of the field's tags, in either byte order, a JPEG XMP packet that would outgrow its segment, extended XMP, or a GIF XMP block in neither the raw form with its magic trailer nor data sub-blocks, that holds a UserComment) is refused with its own reason, as is a container that cannot be spliced, or a multi-picture JPEG whose MPF index cannot be corrected or (for Clear) followed; the file is left unchanged. A length-changing edit moves bytes after the edited segment, as exiftool does; a maker-note pointer to data after the image (for example Sony's preview tag 0x2001) is not rewritten (#163). When a maker note is not fully located, a removed value outside the Exif tables keeps its bytes. Inflated PNG text is capped at 1 MiB for the whole file, on read and on save. `Clear` removes all tag metadata and keeps only what a decoder or colour management needs, or the file's structure: PNG critical chunks and tRNS, gAMA, cHRM, sRGB, iCCP, cICP, mDCV, cLLI, sBIT, bKGD, hIST, pHYs, sPLT, the APNG chunks, oFFs, pCAL, sCAL and sTER; JPEG APP0 JFIF/JFXX, APP2 ICC_PROFILE, MPF and the ISO 21496-1 gain map, APP14 Adobe, the XMP an HDR decoder needs to find and apply a gain map (Ultra HDR `hdrgm` and `Container`/`Item` directory, Apple `apdi` and `HDRGainMap` version and headroom, and the motion-photo `Camera:MotionPhoto`, `MotionPhotoVersion` and `MotionPhotoPresentationTimestampUs` so a motion photo stays one; Clear writes a new packet from those properties alone, each checked against the value the format defines (a version, a Boolean, a Real or three, an integer, a timestamp that may be -1, an item semantic of `Primary`, `GainMap` or `MotionPhoto`, a MIME type of `image/jpeg`, `image/heic`, `image/avif`, `video/mp4` or `video/quicktime`, a length or padding), so no other property, attribute, nested structure or text survives; an item value outside those lists is dropped and the item keeps its place and length, a directory item may be written as `rdf:li` > `rdf:Description`, and a directory with an entry that holds no item is dropped whole; the first occurrence of a property wins, and the gain map's `Item:Length` follows its new length while later items such as a motion-photo video keep theirs. An Apple gain map of version 65536 (iPhone 12-14) has no headroom in its XMP: ImageIO and libultrahdr take it from the primary image's Apple maker note, tags 33 and 48. For such a file Clear writes a new Exif in the primary holding only those two maker-note values, copied as stored, and nothing else of the Exif: no IFD0, GPS or other Exif tag and no other maker-note tag. The values kept are the ones ImageIO applies, measured with every level duplicated and broken (where libultrahdr reads a file differently, Clear follows ImageIO): the first Exif segment, whose TIFF magic must be 42; at each level (IFD0's Exif IFD pointers, each Exif IFD's MakerNote entries, the maker note's 0x0021 and 0x0030 entries) an occurrence ImageIO cannot use is skipped and a later usable one overrides an earlier one, two Exif IFDs merging value by value; a maker-note value is usable when it is SRATIONAL with every value inside the maker note, at any offset; the headroom is kept only when both winning entries have count 1 (otherwise ImageIO renders no HDR image), and a winning MakerNote that is not Apple's keeps nothing. ImageIO then renders exactly what it rendered before, HDR or SDR; without the values it renders the photo SDR and libultrahdr refuses it. The new Exif is a minimal carrier for the two decode parameters, not a conformant Exif: it deliberately omits the tags Exif marks mandatory (ExifVersion, ComponentsConfiguration, ColorSpace, the pixel dimensions, YCbCrPositioning, the resolution tags), consistent with Clear removing all other Exif, so `exiftool -validate` warns about them; ImageIO, libultrahdr, ffmpeg, exiftool and TagLib# all read it), and the APP11 JPEG XT decoding boxes (`ftyp`, `TONE`, `RTRF`, `LTRF`, `LCHK`, `SPEC`, `RESI`); GIF graphic control and plain text extensions, looping and ICC application extensions. Everything else goes, including PNG text, `eXIf`, `tIME` and `caBX`, JPEG Exif (but for the Apple headroom above), the rest of XMP and extended XMP, IPTC, maker segments and every other APP11 box (JUMBF/C2PA, `xml `, `uuid`, `json`, `Exif`, unknown), and GIF XMP and ImageMagick's IPTC. In a multi-picture JPEG (MPF), Clear cleans every image the MPF index lists with the same rules; the index's offsets and sizes are rewritten after Clear and after an edit. An MP index outside its APP2 segment, or listing an image before the first image's end (its EOI), outside the file or overlapping another, is not followed: Clear is refused, and so is an edit that would move the later images. Apple's PNG `iDOT` is dropped when a chunk between it and the first IDAT changes. A field the format does not store reads back as null. EXIF, IPTC, and XMP values are not read yet, and SVG metadata is not read or written yet.

#### Raw AAC (ADTS/ADIF) Support
- `AacFile` reads and writes raw AAC files (`.aac`): ADTS (ISO/IEC 13818-7 §6.2, MPEG-2 and MPEG-4) and ADIF (§6.1)
- `AacAudioProperties`: duration from every ADTS frame header (1024 samples per raw data block), average bitrate, sample rate, channels (including a program config element when channel_configuration is 0), profile, MPEG version, and frame count. ADIF duration comes from the header bitrate
- `AacProfile` and `AacStreamFormat` enums, and `MediaFormat.Aac`
- ID3v2 in front, APEv2 and ID3v1 at the end, unified through `AacFile.Tag`. Saving rewrites only the tags and copies the AAC frames unchanged. An APEv2 tag is written with a header and a footer, except that a footer-only tag that was read keeps its layout
- `MediaFile` detection and `AacFile.Read` share one start rule. Without a tag, offset 0 is checked; after a leading ID3v2 tag, the next 8 KB. The audio ends at the first trailing tag (APEv2, a Lyrics3 v1 or v2 block in front of ID3v1, or ID3v1) or at the end of the file, and both end a frame the same way, so a trailing tag never changes the answer or the frame count. "ADIF" counts only at the first byte and only when its header parses inside the audio. An ADTS header (layer '00') counts when the next frame header inside the audio names the same stream, and at the first byte also when its frame runs to or past the end of the audio. An MPEG audio frame header that is confirmed, or whose frame runs past the audio, ends the search as MP3, so ID3-tagged MP3, even truncated, stays MP3. A start header cut by a trailing tag is not a header. `.aac` is an extension fallback

### Changed

- A JPEG title or comment edit refuses extended XMP only where a changed field's property name follows a prefix or opens an element; a bare `UserComment` inside base64 data no longer refuses a comment edit
- Matroska `Title`, on a file with no track or segment title, reads ffmpeg's untargeted `TITLE` before an explicit target-50 album `TITLE`; the album `TITLE` it reads is the default-language one (#188)
- `Id3v2Tag.Render` writes a tag whose `Version` is 2 (read as ID3v2.2, or created with `Id3v2Version.V22`) as ID3v2.3 (#187). `Version` still reports 2 on that object; the saved file reads back as 3
- An Exif field edit (Comment, Description, Copyright and the other stored fields) runs only when the Exif structure is plain. Otherwise it is refused, with the reason, and nothing is written. Clear is unchanged. A removed value that shares a protected byte, or a compaction that would rewrite any protected range other than the table itself, is refused. A strip, tile or thumbnail offset or length that is not SHORT or LONG, an array of those that does not lie wholly in the data, an array of those named more than once, a pair tag given twice in one table, a complete pair that names more values than half the bytes, a classic next-IFD field with one, two or three of its four bytes, or a first entry whose format would change whether exiftool reads the table, each refuse on their own. A wholly absent next field stays editable. A first-entry change that shows nothing new is still refused.
- A path save copies still-image pixels in a rented 64 KB buffer and writes the same bytes as `Render`. `SaveToFile(path)` and `SaveToFileAsync` do this for JPEG, PNG, GIF, BMP, PCX, Netpbm, TIFF, DNG, and SVG. `Render` still copies every other byte.
- A path save copies the audio in a rented 64 KB buffer and writes the same bytes as `Render` (#20). `SaveToFile(path)` and `SaveToFileAsync` do this for Ogg Vorbis, Opus, and Ogg FLAC, MP3, native FLAC, ASF/WMA, raw AAC, MPEG program streams, Audible, Monkey's Audio, WavPack, Musepack, DSF (when the samples were left on disk), MP4 including a chapter edit, WAV, AIFF, AVI, Matroska, and DFF. `SaveToFile(path, span)`, `Render`, and `ReadFromFile` still build one buffer. The source is closed when the destination is never created. A render failure is returned before an already-cancelled token.
- Matroska: `TotalTracks` and `TotalDiscs` follow the tagging spec. `TOTAL_PARTS` counts the parts of the first lower level ([tagging](https://www.matroska.org/technical/tagging.html)), so at 50 it is the album's track count and at 60 the set's disc count ([audio examples](https://www.matroska.org/technical/tagging-audio-example.html), "Collection of CD sets"). `Track` is `PART_NUMBER` at 30 and `DiscNumber` is `PART_NUMBER` at 50. ffmpeg's untargeted `PART_NUMBER` (read as the track), its `4/12` and `DISC=2/3` slash forms and its `TRACKTOTAL`/`DISCTOTAL` names are read as fallbacks; setting a total writes `TOTAL_PARTS` and removes them. A `TOTAL_PARTS` at 30 is read as the track total only when nothing else gives one, and is never written.
- Matroska: TagLib writes the track total at 30 and the disc total at 50, against the spec. A TagLib-written file holding both totals now reads its disc total as `TotalTracks`, and TagLib reads a stored level 50 `TOTAL_PARTS` written here as its disc total, reads an untargeted one (what this library writes on ffmpeg files) as its track total, and does not read 60. This is a deliberate spec choice.
- Matroska: a new 60 or 50 tag goes before the file's narrower tags and before ffmpeg's untargeted tag, the order of the spec's examples, so readers that keep the last value they meet (MediaInfo) still show the track. New fields go into ffmpeg's untargeted tag, not into a disc-only tag. Setting `TotalDiscs` on a file with no 40 or 50 tag first moves a known disc number to 50.
- Matroska: a save fails when a picture is not an `image/` media type, has no data, would be added to a WebM file, or could not be referenced by the SeekHead. A save that does not set `Pictures` keeps the `Attachments` element byte for byte.
- Matroska: a save keeps the original `Tags` and `Chapters` bytes when those elements were not edited, and a save with no edits returns the file unchanged.
- Matroska: `Clear()` followed by a save now also removes the image attachments (cover art). Fonts and other non-image attachments are kept.
- Matroska: an attachment named `back.jpg`, `artist.png` and so on reads with that picture type instead of `Other`.
- Matroska: a new SeekHead entry is added only to the first SeekHead (RFC 9559 section 6.3).
- A file that starts with an ID3v2 tag followed by an ADTS or ADIF stream is now detected as `MediaFormat.Aac` instead of `MediaFormat.Mp3`, and `Mp3File.IsValidFormat` returns false for it
- APE: `ApeTagItem.Parse` and the item check that places an APEv2 tag (`ApeTagLocation`, used by WavPack, Musepack, Monkey's Audio and AAC) now share one set of item rules, and the check no longer copies each item value. The accepted tags are unchanged. The reserved-key error now names the reserved spelling ("ID3", "TAG", "OggS", "MP+"), not the key as written.
- Matroska `AlbumArtists` reads and writes a flat `ALBUM_ARTIST` (the name ffmpeg writes) when the file has one, so it pairs with that file's `ALBUM_ARTIST_SORT`; otherwise it is still the album-level `ARTIST`. Clearing it removes `ALBUM_ARTIST` and `ALBUM_ARTIST_SORT`.
- Matroska sort setters treat an empty string like null and remove the sort, the way the parent setters already do.
- Matroska fields written for the whole file (`Year`, `Comment`, `Genre`, `Genres`, `Composers` and the like) are written where their getter reads them. A value inherited from a broader target is replaced in place instead of shadowed by a copy at the track level, and a clear removes the name at every level the getter reads, so `Genre = null` no longer leaves an inherited genre showing. A new field goes beside the file's other fields, not into a Tag that holds only `ARTIST`.
- Matroska flat sorts (`ARTIST_SORT`, `ALBUM_ARTIST_SORT`, `COMPOSER_SORT`) belong to the value in their own Tag, as ffmpeg writes them. A Tag without that value passes its sort down to the value below it, and a broader Tag that repeats the same value is the same value (the tagging spec allows repeating it per track). Only a broader Tag with a different value keeps its own sort apart. A set leaves one copy, in the value's Tag; a clear removes every copy of that value's sort; a cleared value takes the sorts of its own Tag and of the value-less broader Tags above it, unless an equal value below still reads them, and a broader Tag that repeats it keeps its own; and a value placed between another value and its sort moves that sort down to the value it sorts. The track title, album title and album-level album artist pair their sorts over the run that starts at their level, so a value-less `ALBUM_ARTIST_SORT` at 60 or 70 is read, cleared and replaced too. A value written equal to the broader one it shadows repeats that SimpleTag with its `SORT_WITH`. Tags that target a chapter, attachment, track or edition are never read or changed by these rules.
- Matroska custom fields named `TITLE_SORT`, `ARTIST_SORT`, `ALBUM_SORT`, `ALBUM_ARTIST_SORT` or `COMPOSER_SORT` are read, written and removed through the matching sort property, so they pair with their value and see a nested `SORT_WITH`; a sort takes one value.
- Matroska setters treat writing back the value read as a no-op, so the file's bytes stay as they were; a null still clears, including a value a broader level holds behind an empty one. They follow `Tag.IsWriteBack`, checked before anything changes and against the list the getter reads: `""` or an empty list is a write-back only when no value holds text, and `CopyTo` makes the target hold exactly the source's value, so a copy equal to the target's first ISRC, catalog number, artist or genre replaces the rest of the list. `Publisher = null` also removes `LABEL`, and `ReplayGainTrackGain`/`ReplayGainTrackPeak` remove the older `REPLAYGAIN_GAIN`/`REPLAYGAIN_PEAK` copy on a set or clear, as their getters read those names.

### Fixed

- Collections keyed by untrusted file data (tag names, atom/freeform/QuickTime keys, TIFF/EXIF offsets and pointer arrays, Matroska target levels, Audible header splice offsets, APE/RIFF keys, ID3v2 stack keys, and FLAC/`CombinedTag` picture keys) use comparison-based `SortedSet`/`SortedDictionary` structures instead of hash-keyed collections, preventing colliding-key quadratic degradation on crafted files (#248)
- Chained Ogg files (Opus, Vorbis and Ogg FLAC) compute duration and bitrate across every link via a header-only page walk (taking the maximum across concurrent multiplexed streams in one segment and summing across sequential links), without reading audio payloads on seekable streams (#309)
- `Mp4File` and `Mp4AudioPropertiesParser` both prefer the audio track's media header (`mdhd`) duration over the movie header (`mvhd`), falling back to `mvhd` and then movie fragments divided by the media timescale (#307)
- Edits in ID3v2, `VorbisComment` and ASF keep existing fields and frames in place (including untouched frames of different types, picture slots, merged ID3v2.3 `IPLS`, and cross-version frame migrations) and place new fields at the end (#287)
- Ogg FLAC span and path saves agree when the first audio page is truncated: both succeed and preserve the truncated tail bytes when the declared header packet count is non-zero or the `0xFF` sync byte (or next link BOS) is present, and both refuse when the header count is unknown (`0`) and the page ends before the body's sync byte (#310)
- Saving an MP4 or ASF file whose edits empty its metadata container drops the emptied MP4 `udta`/`meta` boxes (keeping non-metadata siblings) and drops emptied ASF Metadata/Metadata Library objects and empty Header Extension containers (#308)
- Non-ASCII WAV RIFF INFO text is written as UTF-8 preceded by a `CSET` chunk naming code page 65001, matching AVI (#300). Existing country/language/dialect codes are kept when upgrading an active `CSET`, dropped when `CSET` is removed, and detached or cross-file `InfoTag` assignments render against the destination file's active `CSET`
- ID3v2.3 tags (and v2.2 tags written as v2.3) write v2.3-compatible frames (`XSOA`, `XSOP`, `XSOT`, and `TXXX` with `DISCSUBTITLE`, `MOOD`, `DATETAGGED`) instead of v2.4-only frames (`TSOA`, `TSOP`, `TSOT`, `TSST`, `TMOO`, `TDTG`), while reading both forms and converting across stacked tag merges (#271)
- ID3v2.3 involved people (`TIPL`/`TMCL`/`IPLS`) are written as one merged `IPLS` frame (preserving frame order, in the first frame's encoding) instead of v2.4-only frames or multiple `IPLS` frames (#263, #267)
- ID3v2.3 tags (and v2.2 tags written as v2.3) write multi-value text frames defined as slash-separated by ID3v2.3.0 §4.2 (`TPE1`, `TCOM`, `TEXT`, `TOLY`, `TOPE`) joined with `/` instead of NUL, while reads still split on NUL only (#286)
- Rendering an `Mp4Tag` or saving an `Mp4File` elsewhere clones QuickTime `keys` tables so the file's live key state is not mutated (#278)
- MP4 `disk` writes 6 data bytes (matching iTunes and FFmpeg) and `tmpo` writes 2 data bytes for 16-bit BPM values (keeping 4 bytes above `ushort.MaxValue`) (#288)
- Header-only Ogg streams keep the `EndOfStream` flag on their last header page on save (#299)
- A save of a chained Ogg file (Opus, Vorbis or Ogg FLAC) keeps each link its own logical stream, with its own serial number, beginning-of-stream page, end-of-stream page and page sequence (RFC 3533 section 4). It wrote every page with the first link's serial number and ran the page sequence on across the links, so `chain_nooffset.opus` went from 67 serial numbers to 1. A save now rewrites the first link's comment header and renumbers that link's pages only, ends that link on its last page (its last header page when it has no audio page), and copies every later link byte for byte; the path save copies them in chunks. A save with no edit writes the file as it was, unless the first comment header carries padding, which every Ogg save drops. The header walks stop at the next link, so a first link with no audio page or no comment header no longer takes the next link's pages as its own (#298)
- An MP4 audio track reports a measured bitrate, the sample bytes (from the sample table or the movie fragments) over the duration, as ffprobe does, instead of the esds nominal value or 0 (#296). AAC in M4A and MOV and Opus in MP4 read 0 or differed from ffprobe by 10 to 14 percent; the codec's declared bitrate is the fallback. A fragmented file with no duration in `mvhd` reports its duration from the fragments' sample durations, and `Mp4AudioPropertiesParser` reads movie fragments as `Mp4File` does
- Matroska getters read one language of a field (#292). A value in another language, such as the `ARTIST` that `ffmpeg -metadata artist-fre=` writes, was read as an extra list entry (`Performers == ["Old", "Vieux"]`). Each field now reads its default-flagged values (RFC 9559 `TagDefault`) in the language of the first one that holds text. A set replaces that language in place and keeps the others; a clear removes them all. `TagLanguage` and `TagLanguageBCP47` are compared as written, so `eng` and `en` are different languages
- Matroska `Year` reads ffmpeg's `DATE` when the file has no `DATE_RELEASED` (#291). A file written with `ffmpeg -metadata date=` read no year, and setting one added `DATE_RELEASED` beside the old `DATE`, which ffprobe, exiftool and MediaInfo still showed. A new year now replaces the value in place under whichever of the two names the file holds; a file with neither gets `DATE_RELEASED`, and a clear removes both
- A save writes no ID3v2 tag that holds no frame and no blank ID3v1 tag (ID3v2.3.0 section 3.3, ID3v2.4.0 section 4) (#269). `Clear` on an MP3, raw AAC, MPEG-PS, DSF or DFF file used to write a frameless ID3v2 tag with padding and a blank ID3v1 tag. Now it writes neither: a DSF writes metadata pointer 0, and a DFF has no ID3 chunk. A tag the file was read with empty is written back unchanged, so a save with no edit stays byte for byte. After a successful save over its source that wrote no tag because it was empty, the object goes on as a fresh read of the saved file would: `Id3v2Tag` keeps the same tag, cleared and made ID3v2.4, and `Id3v1Tag` is null, so a reference to that ID3v1 tag no longer reaches the file. A save elsewhere, or one that fails or is refused, changes nothing. A FLAC Vorbis comment created through `Tag` and written by a save over the file is kept when emptied later, as a fresh read keeps it
- A file read from a stream, a non-seekable stream or data, once saved over the file it describes, now saves again as one read from a path does (#280). The next span save was refused (MP3, AAC, FLAC, MPEG-PS, Audible), or the next save wrote other bytes than a fresh read of the saved file (Monkey's Audio, WavPack, Musepack, ASF, AVI, DFF, JPEG, PNG, WAV, AIFF). A save to another file still leaves the object describing the file it read
- An ALAC track in MP4 reports its bit depth, channel count and sample rate from its magic cookie (ALACSpecificConfig), and a measured bitrate: the sample bytes over the duration, as ffprobe and MediaInfo report it, with the cookie's `avgBitRate` as the fallback when the sample table is missing or the duration is 0 (#294). The cookie's fields were read one byte early, past its version and flags, so the cookie was rejected, and `Mp4File` never read the cookie, so an ALAC `Bitrate` was always 0. A crafted sample entry no longer makes an MP4 read throw: a box size of 0 to 7, above `int.MaxValue` or a 64-bit size was cast to `int` before a slice. A `trak` with a 64-bit size is found
- `AudioProperties.Bitrate` for Opus, Ogg FLAC, WavPack, Monkey's Audio and Musepack is the audio bytes over the duration, so tags and pictures no longer change it (#285). It was the file size over the duration: adding a cover to an Opus file took it from 142 to 264 kbps. The audio excludes the Ogg header packets (OpusHead, OpusTags, every Ogg FLAC metadata packet), the WavPack, Monkey's Audio and Musepack headers, and trailing APEv2 and ID3v1 tags. An untagged file changes only by its header bytes, for example 142 to 141 kbps
- A Monkey's Audio file whose descriptor size has its high bit set, or a Musepack SV8 file whose packet size does not fit an `int`, is a failed read, or ends the packet walk, on span, stream and forward-only reads (#297). The descriptor size was cast to `int` before the bounds check, so the span read threw `ArgumentOutOfRangeException` and the stream read named the wrong error; an SV8 packet size past `int` was truncated and the walk landed inside the data
- An Ogg FLAC file's PICTURE metadata packets are its pictures, as a FLAC file's PICTURE blocks are (#284). `Tag.Pictures` shows them with the comment's `METADATA_BLOCK_PICTURE` fields, a set replaces them with PICTURE packets, and `Clear` or an empty set removes them; they were not read, and a set or `Clear` left the old cover that exiftool and MediaInfo showed. The first packet's count of header packets is rewritten when a save writes a different number of metadata packets. Writing back the pictures read, on FLAC and Ogg FLAC, changes nothing: each stays in the store it was read from (a PICTURE block or a `METADATA_BLOCK_PICTURE` field), pictures that differ only in description, size or depth all read, and a new picture becomes a PICTURE block. An Ogg FLAC save writes a VORBIS_COMMENT as the first metadata packet, as the mapping requires, and a file whose first packet is not a whole Ogg FLAC mapping header fails to read and save instead of throwing. Setting `Pictures` to an empty list or null removes every picture, a PICTURE block or packet this library cannot parse too, as other readers show those
- A file with stacked tags reads them as one tag and saves one tag in their place (#195). This covers ID3v2 tags back to back at the start of an MP3, raw AAC or MPEG-PS file, and ID3v1 tags back to back at the end of one. A read merges them: the first ID3v2 tag (the last ID3v1 tag) wins a field they both hold, and each other frame or field of the stack is read too, by the identity the ID3v2.4 frames specification gives it, so a frame one tag repeats stays. A tag of another version is read as the outer tag's version: TYER, TDAT and TIME become one TDRC and back, TORY becomes TDOR and back, IPLS becomes TIPL, and TIPL and TMCL become one IPLS; a frame this library does not read keeps its content under the outer tag's header, and one the outer version does not define is not written. A save that changes the tag writes one merged tag in place of the whole stack, so ffprobe, exiftool and MediaInfo show the same values; a save that changes nothing writes the file as it is. A run of ID3v1 tags holds at most 16 tags; any earlier blocks stay audio. A read of a stack spends one inflation budget, and detection neither parses nor copies a run; a read that fell back to the whole file could inflate twice the per-read budget. A read used to take the outer tag alone and leave the others in the audio, and a save that removed the outer tag uncovered the inner one.
- An MP4 list field keeps every value (#283). `Performers`, `AlbumArtists`, `Composers` and `Genres` kept only their first value, and the rest were lost on save. Each value is now one `data` atom of its ilst item (`©ART`, `aART`, `©wrt`, `©gen`), and each `data` atom of an item reads as its own value, as ffprobe, ExifTool, MediaInfo and mutagen read them; a single-value getter such as `Artist` reads the first value, where it read the values joined with `"; "`. `PerformersSort`, `AlbumArtistsSort` and `ComposersSort` now read and write `soar`, `soaa` and `soco` the same way. A genre list removes the numeric `gnre`, and a composer list the QuickTime `©com`. Writing back the values read leaves the item as it was
- A read error on the source during a path save (`SaveToFile` or `SaveToFileAsync`, in place or to another path) returns a failure result, "Failed to re-read source file", and leaves every file as it was, in Monkey's Audio, WavPack, Musepack, ASF, MPEG-PS and raw AAC, as in every other format; it threw `IOException` or `UnauthorizedAccessException` (#270)
- An `Id3v1Tag` field with no text (all NUL or all spaces, or cleared to null or `""` and saved) reads as null on MP3, raw AAC and MPEG-PS, as an empty field does in the other tag types (#211); it read `""` (#268)
- A PNG `iTXt` keyword is written in ISO-8859-1, as PNG §11.3.3 defines the keyword of every text chunk, where it was written in ASCII and lost each Latin-1 character (#264). A keyword a text chunk cannot hold (empty, longer than 79 bytes, outside the printable Latin-1 ranges, or with a leading, trailing or doubled space) is refused instead of written with `?`
- `DsfChannelType` follows the Channel Type values of Sony's DSF File Format Specification 1.01 (#260). `Surround50` (5) and `Surround51` (6) named the specification's four-channel type with an LFE and its 5.0 type, and 5.1 (7) had no name. The new `ThreePointOne` (5), `FivePointZero` (6) and `FivePointOne` (7) name them; the two old names keep their values and are marked `[Obsolete]`. `DsfFmtChunk.Create` writes type 6 for 5 channels and type 7 for 6 channels, where it wrote 5 and 6
- A local `dotnet pack` of the library carries the `-dev` suffix, as `Directory.Build.props` intends, instead of the release version: the project set `Version`, which overrides the suffix, and now sets `VersionPrefix` (#256). The example projects and tools are no longer packable, so a root pack produces only the TagLibSharp2 package, and the release workflow uploads only that package as an artifact
- `AsfFile.ReadFromFile`, `DffFile.ReadFromFile` and their async versions make the same read as `MediaFile.Read`, leaving the payload on disk, so a save after a save over the source writes what a fresh read writes (#282). ASF no longer drops description objects, and DFF no longer writes back the first read's bytes and FRM8 size
- A refused save leaves the object as it was (#281). A view-created tag that the caller replaced or emptied through the stored-tag property no longer changes the `Tag` view or the stored tag when a save is refused: SkipPictures, no source path, original data of the wrong length, or the ID3v1 and size refusals. A tag the caller stores in place of one a view created is the file's `Tag` at once. Ogg Vorbis and Opus no longer store an empty comment while rendering
- A Matroska `ARTIST` in a Tag with an empty Targets, as `ffmpeg -metadata artist=` writes it, is the artist alone, as ffprobe, exiftool and MediaInfo show it (#245, #246). `AlbumArtists` and `AlbumArtistSort` no longer read it. On such a file album artists are read from and written to `ALBUM_ARTIST` in every case, and an explicit target-50 `ARTIST` beside it stays the album artist and is the only one an album-artist edit touches. Setting `Artist` or `Performers` used to add an `ARTIST` at target 30 and keep the old one, which exiftool still showed. The new artist now replaces the untargeted `ARTIST` in place, in the language read; an `ARTIST` in another language stays. Where an explicit album `ARTIST` could be the one ffprobe and MediaInfo show, the artist is also written at target 30, so every reader shows only the new artist
- A crafted ID3v2 tag of many small compressed frames that each declare a large decompressed size no longer makes a read or a save allocate without bound (#275). One read of a file now inflates at most 64 MiB in all, shared by every compressed frame of every ID3v2 tag it parses: top-level frames, those CHAP and CTOC embed, and every ID3 chunk of an AIFF and the tag chunks after a WAV or AIFF, which are recognised as tags without inflating anything; a save re-encodes embedded frames within 16 MiB. The per-frame limits stay 16 MiB and 1,100:1; there was no limit across the tag or the file, so 50 frames of 16 MiB allocated about 800 MB to read, 40 ID3 chunks in an AIFF about 1.9 GB, and a save of an 819 KB tag rendered 839 MB; that save now allocates about 165 MB. A frame past the budget is not decoded and is written back as stored, byte for byte. A save whose ID3v2 tag, or one of its frames, would be larger than an ID3v2 size can hold (0x0FFFFFFF) now fails with a result that says so and writes nothing, in MP3, raw AAC, MPEG-PS, WAV, AIFF, DSF, DFF and AVI, where it threw `ArgumentOutOfRangeException` from the size writer; the check renders the tag, with the padding the carrier writes it with, only when a bound on its size, taken from the frames without rendering them, could pass the limit. A save that renders the tag as it was read, to see whether the caller changed it (MPEG-PS, AVI, and WAV or AIFF with a tag chunk after the form), takes a tag as read that is too large to render as changed, so an edit that makes the tag smaller saves. `Id3v2Tag.Render` and a carrier's `Render` throw an `InvalidOperationException` with that message
- An ID3v2.3 frame that is both compressed and grouped reads (#272). ID3v2.3 §3.3.1 puts the extra bytes in the flags' order, the decompressed size before the group byte, and the group byte was read first, so the size was read from the wrong bytes and a frame that compresses well was rejected. ID3v2.4, which puts the group byte first, is unchanged. This reaches the frames CHAP and CTOC embed too
- An ID3v2 URL frame (W*** and the URL of WXXX) whose URL has characters outside ISO-8859-1 writes each of them percent-encoded as UTF-8, as an IRI maps to a URI (RFC 3987 §3.1), where each was written as `?` (#266). A URL that ISO-8859-1 holds is written as given, and a character from U+0080 to U+00FF stays one ISO-8859-1 byte; a read gives back the text written, in its encoded form. The frame's `Url` keeps what was set until the file is read again
- A save keeps every frame an ID3v2 CHAP or CTOC embeds, such as a chapter's subtitle (TIT3), link (WXXX) or image (APIC), and frames this library does not know (#265). Only the embedded title (TIT2) was kept, and every other embedded frame was dropped on any save. A save that does not change the chapter's title writes the CHAP or CTOC as it was read; a new title is written as a new TIT2 where the old one was, and the other frames as they were stored, with their flags. An embedded frame read from a v2.3 tag in a text encoding v2.3 does not define, such as a chapter title 0.6 and earlier wrote in UTF-8, is written again in ISO-8859-1 or UTF-16 with a BOM, as the tag's other frames are (#255), keeping its status flags and group byte but not its compression; deciding this inflates a compressed frame's first byte only, and a frame that cannot be re-encoded is kept as stored. A chapter moved to a tag of another version writes each embedded frame this library reads as that version writes it, and any other frame with its content as its format flags give it and no flags; an encrypted one is left out
- An ID3v2 frame in ISO-8859-1 given text that ISO-8859-1 cannot hold is written in an encoding that holds it, UTF-16 with a BOM in an ID3v2.3 tag and UTF-8 in an ID3v2.4 tag, where each such character was written as `?` (#262). This reaches a frame read from a file in ISO-8859-1 whose `Text`, `Description`, `Value`, `FileName` or pairs are then changed, and a frame built or set to `TextEncodingType.Latin1` with such text: text frames, `TXXX`, `COMM`, `USLT`, `WXXX` descriptions, `GEOB`, `SYLT`, the involved-people lists and `APIC` descriptions. A frame's own `RenderContent ()` writes such text in UTF-8, as a v2.4 tag does
- A chapter or table-of-contents title in an ID3v2.3 tag whose TIT2 is 128 bytes or longer reads back (#261). The TIT2 that CHAP and CTOC embed was written with a syncsafe size, which only ID3v2.4 uses, and read with a big-endian one in v2.3, so the title was lost. The embedded frames now take the tag's own frame header when written, and are read with the same frame-header and frame-flag rules as the tag's top-level frames, so an embedded TIT2 that is grouped, compressed, unsynchronised or has a data length indicator reads too. A v2.3 file an earlier version wrote reads, since a v2.3 size that does not fit is read as syncsafe, as for a top-level frame
- A frame written into an ID3v2.3 tag, or a v2.2 tag (which is written as v2.3), uses a text encoding ID3v2.3 defines: ISO-8859-1 when its text fits, otherwise UTF-16 with a BOM (#255). New frames start as UTF-8, which only ID3v2.4 defines, and were written with that encoding byte whatever the tag's version. So a picture added to an MP3 whose tag is ID3v2.3, as the QuickStart's "add album art" sample does, saved, but this library's own read of the file found no picture, because the v2.3 APIC reader rejects encoding 3. The text frames, `TXXX`, `COMM`, `USLT`, `WXXX`, `GEOB`, `SYLT`, the involved-people lists and the title inside `CHAP` and `CTOC` had the same encoding byte, which the other readers accepted. The tag's version now chooses the encoding when the tag is written, for every frame and every save path, in MP3, WAV, AIFF, DSF, DFF, raw AAC, MPEG-PS and AVI. A frame read from a v2.3 tag in UTF-8 or UTF-16BE is written back in ISO-8859-1 or UTF-16 too; one in ISO-8859-1 or UTF-16 keeps that encoding and is written as before. `SetCustomField` on a v2.3 tag now writes ISO-8859-1 when the values fit, where it always wrote UTF-16. An ID3v2.4 tag still writes UTF-8. A frame object keeps the encoding it was given, and its own `RenderContent ()` still writes that one. A v2.3 picture in UTF-8 or UTF-16BE, such as one an earlier version of this library wrote, is now read, as the other v2.3 frames are, and the next save rewrites it in an encoding v2.3 defines. The `Id3v2Tag` class example now compiles: its picture, custom-field and comment snippets used a wrong argument order and members that do not exist
- A save writes no APE tag that holds no item, in Monkey's Audio, WavPack, Musepack and raw AAC (#258). `Clear` on a tagged file wrote an empty 32-byte APE tag (with its header too, when it was read with one), so a fresh read of the saved file cleared again wrote that empty tag while the object that saved wrote none. Now `Clear` removes the tag, a file with no tag stays without one, and after such a save over its source the emptied tag the object keeps (a reference to it stays live) is no longer the tag read, so the next value set is written footer-only, as a fresh read's view writes it (raw AAC's view goes to its ID3v2 tag, as a fresh read's does); after a save to another path the object still describes its source and keeps the read layout
- An ASF save writes the header's objects in the order they were read (#257). The Content Description and Extended Content Description Objects were moved to the end of the header, so a save with no edit changed both WMA files in the TagLib# test set (`sample.wma` from offset 4,330). They are now rewritten where they were, and a save with no edit of those files is byte for byte; one the file did not have goes after the others, as before, and a second copy of either (the specification allows one) is still dropped
- An ASF save that changes the file's length keeps the File Properties Object's File Size, "the size, in bytes, of the entire file", true (#253). It was copied unchanged, so a 10,332-byte WMA given a long title read a File Size of 10,332 at 18,314 bytes. A save whose length differs from the file the object describes (the one it read, or the one it last saved over its source) now writes the length it writes, into the File Properties Object the read takes (the last, in a header holding more than the one the specification allows; any other stays as stored), on every save entry point, and after a save over the source `AsfFile.FileProperties` is the object the save wrote; a save to another path leaves the object describing its source. A save that keeps the length writes the object's File Size, so a save with no edit leaves the field as it was, even where another tagger left it stale (both WMA files in the TagLib# test set declare a size smaller than the file). A broadcast file's File Size, which the specification calls invalid, stays as it is
- An MP4 ilst keeps its items in the order they were read, and a save after a save over the source writes what a fresh read of the saved file writes (#252). Standard atoms, freeform (`----`) fields, cover art and atoms the tag does not map share one order: a set field stays in its item's place and a new field goes after the others, in the order added. A save grouped them by kind and wrote the standard atoms in the order of a dictionary that reused a removed atom's slot, so a save with no edit reordered `sample.m4a`, `bgo_676934.m4a`, `bgo_701689.m4a`, `sample_replaygain.m4a` and `01 Horrible Theme.m4a` (it is now byte-identical). After a save over the source the object's tag takes the state a fresh read of the saved file has (its items, places, keys and key indexes, slots and metas), so the next save writes what that read's save writes in an iTunes `ilst`, a QuickTime `keys` meta, and a `moov/meta` beside `udta/meta` alike; the tag the object holds keeps its identity, whether the file read it, the caller assigned it or a view created it, and takes a new tag's state when the save wrote no `ilst`, so a reference to it stays live and a later edit through it is written. A save over the source is recognised as #179 recognises it, by what the file at `SourcePath` holds, under any spelling of the path or file system. A read where a second meta overrides n fields is linear in n again; it walked every field for each one. Before a save, or after a save to another path, a field cleared and set again still goes back where it was read
- A WAV or AVI INFO list keeps its fields in the order they were read (#251). A field added after a removal took the removed field's place, so after a save over the source a save from the same object and a save from a fresh read of that file, given the same edit, wrote the fields in different orders. A changed value now stays in its field's place and a new field goes after the others, in the order added, as for APE items (#238)
- An AVI INFO list with a declared `CSET` saves a change its code page cannot hold next to a value whose code page is a guess (#220). The save was refused, naming the guessed field: a `CSET` of 932, 1251 or another code page this library does not decode, or a byte the declared code page leaves undefined (0x81 in 1252; 0x80-0x9F under code page 0). Copying a title read from such a field into another field failed. Under a code page this library does not decode, the save now drops the `CSET` and keeps every unchanged field's bytes, writing the change by the no-`CSET` read rule: this library already reads such a list by that rule, so every value reads back as it read, and the Shift-JIS or cp1251 bytes stay for a reader that decodes them. Under 1252 or code page 0 the list becomes UTF-8 under a `CSET` of 65001, as it already did next to text decoded exactly, and the guessed value is written as the UTF-8 of the text the reader returned. Both hold on every save entry point. Without the `CSET`, ExifTool reads a UTF-8 change as Latin-1
- An APE tag keeps its items in the order they were read (#238). A save sorted them by size, so a file that stores them in another order (`sample.ape`, `8bit.wv`, `sample.mpc`) changed on a save with no edit, and items of equal size were written in the order they were added, so after a removal a save from the object that saved before and a save from a fresh read of that save could order them differently. Now a save with no edit writes the items as they were; a changed value stays in its item's place, a value written under its key in place of its alias (`Album Artist` for `ALBUMARTIST`) takes the alias item's place, writing back the pictures or a custom field read moves nothing, and a new item goes after the others, in the order added. A key read twice keeps the first item's place and the last item's value, as before. This holds for Monkey's Audio, WavPack, Musepack and raw AAC. `sample_v8.mpc` declares 11 items and holds 8; its save with no edit now differs only in that count, which it writes as 8
- An Ogg Vorbis, Opus or FLAC file whose Vorbis comment was removed (`OggVorbisFile.VorbisComment = null`, `OggOpusFile.VorbisComment = null`, `OggFlacFile.RemoveVorbisComment ()`) keeps a `Tag` (#236). It was null; it is now an empty view, as on a FLAC file: reading it creates nothing, its first write creates the comment (vendor `TagLibSharp2` in Vorbis and Opus, empty in Ogg FLAC, as `EnsureVorbisComment` creates it), and a write that leaves that comment empty removes it again, so the save writes what a save with no edit writes. An Ogg Vorbis or Opus file that has its comment still returns that comment as its `Tag` (`OggFlacFile.Tag` is a `FlacTag` view, #284). `Tag` is null after `Dispose`
- `Picture.DetectMimeType` no longer types any RIFF data as WebP (#234). RIFF data is `image/webp` only when its form type at offset 8 is `WEBP` (RFC 9649 §2.4); WAV, AVI and other RIFF forms, and a RIFF header cut off before its form type, fall through to the file extension, or `application/octet-stream` without one. This reaches every picture typed from its bytes: `PictureFrame.FromBytes` and `FromFile`, `FlacPicture.FromBytes` and `FromFile`, `ApePicture`, the Audible cover, and a Matroska picture given no MIME type, whose save now fails with "is not an image/ media type" instead of writing WAV or AVI bytes as an `image/webp` attachment
- A Matroska save no longer grows quadratically with the pictures a file holds, and the Tags read is bounded (#247). Each picture now finds its own attachment by its content in an ordered index, the UIDs and names a save keeps are in ordered sets, and new pictures of one type are numbered in one pass, so no content a file holds, its attachments' data or UIDs included, can make a hash collide; setting the pictures back on a file with many image attachments took time quadratic in them. A read models at most 65,536 Tags and SimpleTags, as Chapters bounds its entries; the Tags past that are kept as their bytes and written back unread. A save that would write a Tag, a SimpleTag, a chapter or a chapter's value past what a read models (a new Tag or chapter in a file at the budget, or an edit that pushes the last one read, or only its title, language, times or flags, past it) now fails with a result saying so, and leaves the file and the object's edits as they were; it used to report success for a value no read could show. A chapter title edit at the budget counts too when the display was read without a language, as the save writes the default "eng". An edit that writes as many elements, such as a value replaced in place, is saved.
- A second save of a Matroska file from the same object writes a clear or an undone edit (#244). Read a file, set `Title`, save it over its source, then clear `Title` and save again: the file kept the title. A save left the `Tags` element as it was when the tags matched the ones the object first read, but after a save over the source the file holds the saved tags. The same held for every tag field, and for a chapter edit undone, or a chapter or edition added and then removed. A save now compares with the `Tags` and `Chapters` elements in the bytes it rewrites, on all six save entry points. A chapter read without a `ChapterUID`, or with 0, now reads `Uid` 0 and is written as it was (a read gave it a random UID, so no two reads of the file were the same); a save that writes the chapter changed gives it a new random UID, as RFC 9559 requires one that is not 0, and the chapter keeps it once a save over the source has written it. Setting `MatroskaChapter.Uid` to 0 now means the same, no UID yet, where it threw. After a save over its source the object holds the tags and chapters it wrote, as a read of the saved file would, so a later save writes what a fresh object would; a save that fails or goes elsewhere leaves it as it was. A UID the library draws for a new chapter, edition or picture attachment is now always 8 bytes wide, so the size of a save no longer depends on the draw. A save finds the empty Tags it keeps by their content in an ordered set, in O(log n) comparisons each whatever the Tags hold, with no hash a file could make collide.
- A Matroska file whose only title is a `TITLE` in a Tag with an empty Targets, such as the Matroska test suite's test1.mkv, no longer reads that title as its `Album` too (#221). A Tag with no `TargetTypeValue` is target 50 by default, but ffprobe, exiftool and MediaInfo show its `TITLE` as the title and no album, so `Album` now reads an explicit target-50 `TITLE`, then ffmpeg's `ALBUM`, and nothing else; clearing the album leaves that `TITLE`, and `AlbumSort` no longer reads the sort nested in it, which `TitleSort` now reads. Setting `Title` on such a file replaced nothing: it added a `TITLE` at target 30 and kept the old one, which exiftool, showing the first, still showed (and `Album` still read), with a segment title too, and when a save left out an Info/Title too long to rewrite in place. The new title now replaces the untargeted `TITLE` in place, in the language `Title` reads (a `TITLE` in another language stays), and the segment title with it; where a narrower `TITLE` or an explicit album `TITLE` could be the one a reader shows, the title is also written at target 30, with its languages and sort, so ffprobe, exiftool and MediaInfo show only the new title. An album edit keeps the title's sort.
- An Ogg Opus, Vorbis or FLAC file whose last pages have a granule position of −1 now reads with its duration (#185). RFC 3533 §6: "A special value of -1 (in two's complement) indicates that no packets finish on this page"; the −1 is that page's, not the stream's. The duration came from the header pages' granule, 0. It now comes from the last page whose granule is not −1 that starts within the last 130,614 bytes (two maximum pages), the same on every entry point, with the Opus pre-skip still applied; past that bound the duration is unknown, so a tail of junk or of −1 pages never makes a read scan the whole file. ffprobe and mutagen step back the same way (2.0 s and 0.998 s for the crafted Opus and Vorbis files). A stream or path read of Opus or Vorbis no longer appends the file's last page to the header pages it parses: in a damaged file whose comment packet is cut at the end of its header pages, that page ran into the packet and the read failed ("Invalid field 1 length") where `ReadFromData` read the file; every entry point now reads it as `ReadFromData` does.
- A save of an Ogg Opus, Vorbis or FLAC file writes the bytes after its last whole page as they were (#215): a last page the end of the file cuts short, as a truncated download leaves, and bytes that are no page. A save dropped them, so a truncated file lost its last page and its duration (2.0 s read 1.0 s after a save). When a page cut short follows, the last whole page is not marked as the end of the stream, as in the source. A readable page after such bytes still fails the save (#199).
- A save of an Ogg Opus, Vorbis or FLAC file carries every audio page across, or fails with "Failed to render Ogg Opus file" (or Vorbis, or FLAC) and writes nothing (#199). An Opus file whose tags page was broken read its duration, and a save with no edit reported success and wrote the two header pages without the audio; an Ogg FLAC file did the same, and an Ogg Vorbis file refused. One rule now decides for all three on every save entry point: the save fails when its page walk stops at bytes that are no page and a readable page follows them, or when the page the duration comes from lies among the header pages (a header page whose declared body runs over the audio pages). A header packet cut off at the end of the file, which Vorbis refused, is now refused by Opus and Ogg FLAC too: the header walk tells when it reaches the end of the file inside a page or with a packet open before its header packets are done, and the save fails. An Opus file of OpusHead and a tags packet cut at the end saved as OpusHead and a rebuilt tags page, dropping the cut bytes.
- An Ogg Opus or Vorbis file with the end-of-stream flag on a header page now reads the same duration on every entry point (#190). RFC 3533 §6 sets the flag on "the last page of a logical bitstream"; the scan that reads the granule preferred a page with the flag, and on a header page that made the duration the header's 0 on a full read, while a `SkipPictures` read, which rebuilds the header pages without the flag, read the audio page's granule (2.0 s for the crafted file, as ffprobe reads it). The flag no longer picks the granule.
- An ASF file whose Header Object count is short of the objects it holds now reads them all, and a save carries each of them across byte for byte (#200). The walk stopped at the count, so the read did not see the objects after it and a save dropped them (a file with a count of 1 saved 19,384 of its 19,744 bytes). The header's objects are now the ones that fill its declared size, whatever the count says, on every entry point; a read of the bytes no longer walks past the header's end. A save of a header whose objects do not fill it whole (its size cuts the last object short, or leaves bytes that are no object) fails with "Cannot save an ASF file whose header objects do not fill its header." and writes nothing, where it dropped those bytes or wrote them twice.
- An Ogg Opus, Vorbis or FLAC file whose last page has no segments now reads with its duration, and a save keeps that page (#189). RFC 3533 §6 lets a page hold no packets; an end-of-stream page that only carries the final granule is 27 bytes. The scan that reads the granule stopped one byte before a page of exactly that length at the end of the file, and the duration was 0 on every entry point (ffprobe reads 2.0 s for the crafted Opus, Vorbis and FLAC files); a save's page copy stopped at the same byte and dropped the page. In an Ogg FLAC file the header read also took such a page for a header page when it came right after the headers, so a save of a file with no audio page dropped it; a page with no packets after every header packet the first packet declares is now the stream's. A first packet that declares the count unknown (0) cannot tell, and such a page stays with the headers.
- The ASF header walk now reads an object of only its 24-byte header that ends the header data (#189). The walk (`AsfFile.MoreObjects`, which the read and the `SkipPictures` copy share, and which the render's own walk now uses) stopped one byte short of it, the 24-byte twin of the 27-byte Ogg page above.
- An Ogg FLAC file made by ffmpeg now reads with its duration (#184). ffmpeg writes STREAMINFO total samples = 0, which RFC 9639 §8.2 defines as unknown, and the file read with a duration of 0 and with its sample rate, channels and bits per sample all 0. The duration now comes from the last granule position when STREAMINFO has no total, as for Ogg Vorbis and Opus, on every entry point; the other properties are STREAMINFO's even when the duration is unknown. ffprobe, MediaInfo and mutagen read 2.0 s for a 2-second ffmpeg file.
- An ASF file whose preroll is so long that it wraps 64 bits in 100 ns units no longer reads with a duration (#193). The duration is the Play Duration (100 ns units) less the Preroll (ms); the preroll was scaled to 100 ns in unchecked 64-bit arithmetic, so a preroll of 1,844,674,407,370,956 ms became 8,384 ticks, and a file whose preroll is past its 51.42 s play duration read 51.42 s, not 0. A preroll at or past the play duration is now compared in ms first, and the duration is 0.
- A bit rate too large for an `int` now reads 0 (#198). A bit rate worked out from a file's size over its duration, or from a sample rate, bits and channels, was a real number cast to `int`: it read 2,147,483,647 where the cast saturates (.NET 9 and later) and wrapped before (a 6 MB Opus file whose duration is one sample read 2,147,483,647 kbps). `AudioProperties.FromFlac`, `FromOpus`, `FromDsf` and `FromDff`, Ogg FLAC, Opus, WavPack, Monkey's Audio, Musepack, AAC and MPEG audio now take #194's rule. Matroska's sampling frequency, channels and bit depth past an `int` read 0 too, and a stored value too large is no longer taken for an absent one. A Matroska `SamplingFrequency` (a float) is now rounded to the nearest hertz, as the other real-valued rates are: a stored 22,050.7 Hz reads 22,051, where it read 22,050.
- An AIFF or WAV file saved over its source, edited and saved again from the same object now writes what a fresh read of the file on disk writes (#212). A save copies the sound from the source at the offset the read found it; when a chunk ahead of the sound changed size on the first save (an edited AIFF NAME, a WAV LIST INFO before the data, each of which the edit writes after the sound), the sound moved, and the second save copied other bytes in its place (AIFF, reporting success) or failed (WAV). After a save over the source the file takes the offsets the save wrote the sound at, once a read of the source back confirms the source is the file it wrote. A save elsewhere keeps the offsets of the read. MP4, Matroska, AVI, ASF, Audible, DSF and DSDIFF were checked the same way and needed nothing; MP3, FLAC, AAC and MPEG-PS take their offsets after such a save since #179.
- A WAV save to a path copies a chunk of any size from the source, as an AIFF save copies its sound (#197), where it failed with "Cannot save a WAV file whose sample data does not fit in memory." for a chunk past 2 GB (#203). A WAV file of more than 2 GB, such as one whose data chunk holds 2 GB of samples or ends with the 0xFFFFFFFF size a streamed writer leaves, now saves from a path read, to a new path or over the source, sync and async, and the samples are streamed in 64 KB pieces, never held in memory. A save whose RIFF would pass its 32-bit size fails with "Cannot save a WAV file larger than its 32-bit RIFF size." and writes nothing. A save from memory still needs the samples to fit in memory.
- An AIFF save no longer throws, and refuses a file it cannot write whole (#196). A save of a new `AiffFile ()`, which has read nothing, threw `InvalidOperationException` ("Cannot render invalid AIFF file"); it now fails with "Cannot save an invalid AIFF file." A file with no valid `COMM` chunk, such as one whose FORM size of 0 ends the form before its chunks, saved "successfully" as its 12-byte FORM header; it now fails with "Cannot save an AIFF file that has no valid COMM chunk." A save from memory of chunks past 2 GB fails with "Cannot save an AIFF file larger than supported memory." where it threw. Each writes nothing. No save throws on malformed input.
- A sample rate past `int.MaxValue` no longer reads as a negative sample rate, and a WAV byte rate past it no longer gives a negative or zero bit rate (#194). WAV, DSF, DSDIFF, Monkey's Audio and ASF store the sample rate as an unsigned 32-bit field, MP4 as a 32-bit timescale, ALAC in its magic cookie, and AIFF as an 80-bit real; the readers cast it to `int`, so 2^31 Hz read as −2,147,483,648 (AIFF's real saturated at 2,147,483,647). It now reads as no sample rate (0), as WavPack's reader already ruled, and the WAV bit rate is the byte rate times 8 in 64 bits. DSF's 32-bit channel count, bits per sample and block size follow the same rule, and a DSF or DSDIFF bit rate (sample rate times channels) past an `int` is 0 where it used to wrap. A WAV file without a sample rate, which `Render` refuses with `InvalidOperationException`, now fails a save with a result and writes nothing; `SaveToFile` and `SaveToFileAsync` used to throw.
- An AIFF file now reads the same from memory as from a stream when its FORM size is smaller than the file or a chunk's size runs past its bytes (#197). A read of bytes in memory ignored the FORM size and dropped a chunk that ran past the data or past `int.MaxValue`: a FORM size of 0, 4 or 12 read 2.0 s from memory and no audio properties from a stream (ffprobe rejects such a file). Both reads now keep every chunk by the rule WAV uses (#192): its bytes present, up to its size and never past the FORM's end. `AiffChunk.TryParse` keeps a chunk whose size runs past the data, with its size and the bytes present, where it returned false. A save writes such a chunk with the size of the bytes it holds, as a WAV save does, and sizes the file by those bytes: a few hundred bytes that declared a chunk of 256 MB made a save allocate 512 MB, and a chunk header that kept the declared size swallowed the ID3 chunk written after it. A file with an SSND size of 0xFFFFFFFF, the placeholder a streamed writer leaves, or a COMM size that runs into the next chunk now saves from a path read, where `SaveToFile` and `SaveToFileAsync` threw `InvalidOperationException` ("Cannot render an AIFF file larger than supported memory."). A save copies an SSND of any size from the source: one of more than 2 GB, such as the sound of a 2.28 GB file, was left in the file without being recorded, so a save wrote it as an empty chunk and reported success, and a save over the source destroyed the file (main threw instead). A save whose FORM would pass its 32-bit size fails with "Cannot save an AIFF file larger than its 32-bit FORM size." and writes nothing. Bytes after the FORM are written after it by a save as they were, as a WAV save writes the bytes after its RIFF form (#192): a FORM size short of the sound lost the sound past it. An ID3v2.2, v2.3 or v2.4 chunk right after the FORM (`ID3 `, or `id3 `) is read as the file's tag when the FORM has none, on every entry point, as exiftool reads it, so a save writes the tag in the FORM and no stale copy stays after it; more such chunks are superseded and kept by the rule a WAV file's are (#192). taglib-samples' sample.aif, whose ID3 chunk follows the FORM's declared end, lost it on a save with no edit (177,704 bytes to 176,454); its ID3v2.2 tag is now read on every entry point and written in the FORM as ID3v2.3 (#187), with its title, artist, album and other fields.
- A WAV file whose data chunk has a size past `int.MaxValue`, such as the 0xFFFFFFFF ffmpeg writes to a pipe, now reads the same from memory as from a stream (#192). `MediaFile.ReadFromData`, `WavFile.Read` and `WavFile.ReadFromFile` stopped at the chunk and lost it, so the duration was 0 and a save was refused for having no data chunk; a stream or path read kept the samples present and read their duration (2.12 s for the crafted file, as ffprobe reads it). Both reads now keep every chunk by one rule: its bytes present, up to its size and never past the end of the RIFF form, so bytes after the form are not samples and a `LIST` or `fmt ` chunk whose size is past `int.MaxValue` is read from the bytes present on every entry point (a stream read used to keep it empty, so a `LIST INFO` title was lost; ffprobe reads it). A save from any read writes the samples with the size of the bytes present. Bytes after the RIFF form are written after the form by a save as they were: a save dropped them (bytes that are no chunk, or the samples past a RIFF size short of them). An `id3 ` chunk (or `ID3 `) with an ID3v2.2, v2.3 or v2.4 tag that a tagger appended right after the form, which exiftool and ffprobe read, is read as the file's tag when the form has none, on every entry point, so a save writes the tag in the form and no stale copy stays after it for another reader to show. More such chunks right after it, or right after a form that has its own tag, are superseded: a save that writes the tag other than as it was read (an edit, or removing it) drops them, so ffprobe shows no old title beside the new one, and a save that leaves the tag as read writes them as they were. Every other byte after the form is written as it was: a tag chunk cut short or declaring more than the file holds (ffprobe still shows its title beside a new one), one not right after the form or a tag, and one whose ID3v2 header is followed by no field, which a save dropped.
- A WavPack file whose first block declares a size too small to hold the 32-byte block header now reads with unknown properties on every entry point (#201). The size counts the block after its first 8 bytes, and the header takes 24 of them; a stream or path read took the 8 bytes a smaller size named, and the bytes after them (the APE tag) for the block header, and read 2 days 20 hours at 6,000 Hz, or failed when no tag followed, while a read of the bytes read the header as a block. Such a size is no block: its header fields are not read, and a save keeps the audio.
- A WavPack file whose header gives a total sample count of 0xFFFFFFFF now reads as having no count and an unknown duration (#191). The WavPack file format says of the version 4 block header's total_samples that it "is only valid if block_index == 0 and a value of -1 indicates unknown length". We read it as a count, a fake 27 hours at 44.1 kHz, and `TotalSamples` was 4,294,967,295; ffprobe reports N/A. `TotalSamples` is now 0 and the file reads as one whose header gives 0. The version 3 header inside RIFF/WAVE, which that document does not describe, reads 0xFFFFFFFF the same way for a reason of its own: the reader already takes a data size with bit 31 set as an unknown length in versions 1 and 2, and it reads the version 3 count by that rule rather than as 27 hours.
- The MP4 duration that means unknown, and an ASF file's Play Duration while the Broadcast Flag is set, now read as unknown (#183). ISO 14496-12 §8.2.2.3 and §8.4.2.3: "If the duration cannot be determined then duration is set to all 1s" in `mvhd` and `mdhd`; we read 2^32 − 1 (version 0) as a real duration, 49.7 days at a timescale of 1000, and 2^64 − 1 (version 1) as one too. The ASF Specification says the File Properties Object's Play Duration "is invalid if the Broadcast Flag bit in the Flags field is set to 1"; we read it regardless. ffprobe reports the MP4 marker as N/A and ignores the ASF header duration. The movie duration MP4 chapters take as their end follows the same rule. New: `AsfFileProperties.IsBroadcast`.
- A DSDIFF file whose `DSD ` chunk is 2^61 bytes or more no longer reads with a wrapped duration (#182). The sample count was the chunk size times 8 over the channels in unchecked 64-bit arithmetic: a chunk of 2^61 + 16 bytes read as 22.6 µs. It is now worked out without wrapping (`DffFile.SampleCount` is 2^63 + 64 there), and the duration, 3.3e12 s, is unknown as in #181. A count of samples past 64 bits is 0.
- A duration that a `TimeSpan` cannot hold now reads as unknown in every format (#181): `TimeSpan.Zero` on the `Duration` properties that are not nullable, and null on the nullable ones (`MatroskaFile.Duration`). MP4, DSDIFF, DSF, Opus, Ogg Vorbis, Monkey's Audio and Musepack reported `TimeSpan.MaxValue`, to which adding anything throws, and an ASF Play Duration of 2^63 ticks or more (100-ns units) read as a negative duration. No format spec sets a maximum, and ffprobe reports such a duration as N/A. Every reader but Audible's now takes its duration through one rule (Audible's sizes are 32-bit, so its duration fits a `TimeSpan` at any bit rate); AVI's bound moves from half of `TimeSpan.MaxValue` to `TimeSpan.MaxValue`.
- A FLAC save no longer drops bytes a metadata block holds (#204). A save writes the first STREAMINFO, SEEKTABLE, APPLICATION and the reserved block types (7 to 126) as they are, the comment, pictures and cue sheet from what it parsed of them, and fresh padding, then copies every byte after the last block it read. A block whose bytes that does not write back was lost: a VORBIS_COMMENT length grown from 35 to 255 took in the first 220 bytes of the audio, past its last comment, and a save dropped them. Such a save now fails with "Cannot save a FLAC file with a metadata block whose bytes the save would not write back." and writes nothing, from the bytes and from a path, and `Render` returns no bytes: a comment, picture or cue sheet with bytes past its contents or that does not parse, a second STREAMINFO, comment or cue sheet, or padding that holds a byte that is not zero and does not end where a block header, a frame or the end of the file begins, since its length grew into the block or the audio after it. Nothing else is refused: stray bytes in padding are replaced by fresh padding, and a file whose last block runs past its end, whose blocks are not flagged last, or whose audio does not start with a frame saves with every byte, and a block that runs past the end of the file keeps its header, which a save dropped. A block of a reserved type is now written back as it is, where a save dropped it.
- An ID3v2.4 tag whose footer flag is set with no footer after it no longer takes the 10 bytes after its body (#202). The reader counted the footer from the flag alone, so those bytes were not the audio's, and a save dropped them: an MP3, AAC or MPEG-PS file lost the first 10 bytes of its audio. ID3v2.4 §3.4 makes the footer a copy of the header whose identifier is "3DI"; a footer now counts only when that "3DI" is there, on every reader that finds where a tag ends: the tag read, the copy a `SkipPictures` read makes, AAC's audio start and detection, and MPEG-PS's tag length. A tag with a real footer reads as before.
- A path save after a save over the source now writes what a fresh read of the file on disk, given the same edit, writes (#179). Each save reads the file the save before it left on disk. MP3, FLAC, AAC and untagged DSF files applied the offsets of the first read to it and reported success: an MP3 lost audio and its duration changed, a FLAC file kept old metadata in front of its audio, an AAC file got a wrong stream extent and, from the third save on, no duration, and an untagged DSF file that was given a tag kept that tag as sound. PNG, JPEG and GIF files planned the edit against the bytes they read and copied from the file on disk: the second save wrote an unreadable JPEG, a GIF without its comment and a PNG whose chunks no longer reach IEND. MPEG-PS refused the second save in place. MP3, FLAC, AAC, MPEG-PS, PNG, JPEG and GIF files now take the layout of the file a save wrote over their source, by path or by span and under any spelling of the path; the source is read back after the save to tell. A span save from the bytes of that file works, and one from the bytes they read now fails with a message that names the file they last saved over their source (Audible's message, which said it was the file read, now says so too). A DSF file keeps its sound where the read found it, so it describes every file it saves; a path save from a source that ends before that sound fails with the message `Render` gives. A path save of an MP3, FLAC or AAC file whose source is no longer of a length the object describes now fails and writes nothing.
- `Mp3File.Id3v1Tag = null` followed by a save now removes the ID3v1 tag; its 128 bytes used to stay at the end of the file as audio, and a read of the saved file still found the tag. Giving a file without an ID3v1 tag one no longer drops the last 128 bytes of its audio. The audio ends at the ID3v1 tag of the file, not at the one the object holds.
- A save of a Monkey's Audio, WavPack or Musepack file no longer drops the APEv2 tag's 32-byte header and clears the footer's "has header" flag (#217). The tag read from the file is written back the way it was read: with a header when it had one, footer-only when it had none, so a save with no edit keeps the tag's layout and the file's size. Any other tag, a new one or one parsed elsewhere and assigned, gets the format's layout, as before: footer-only in these formats, a header in raw AAC. `ApeTag.Render ()` writes a parsed tag with the header it was read with, and a new one without; `RenderWithOptions` is unchanged. Items are still written in order of size, as before.
- An APEv2 footer that claims a header (bit 31) with no `APETAGEX` in front of its items reads the same from a path or stream as from bytes (#240). The stream tag read of Monkey's Audio, WavPack and Musepack and the MPEG-PS trailer search took the claim at its word: a small Musepack file read no tag from a path, a small Monkey's Audio file read a bitrate of 0, and an MPEG-PS file did not find an ID3v2 tag appended before such an APE tag. Every reader now counts a header only when those bytes are there, as the bytes read already did.
- A path save of a Monkey's Audio, WavPack or Musepack file whose APEv2 tag is followed by Lyrics3 v2 and ID3v1 no longer keeps the old tag in front of the new one (#241). When the first read from the end held LYRICSBEGIN but only part of the APE footer in front of it, the save did not read further, kept the old tag as audio and grew the file by its size. It now reads the footer, and writes what `Render` writes.
- A path or stream read of a Monkey's Audio, WavPack or Musepack file with no APEv2 tag at its end no longer returns a tag that sits at the end of the header bytes it reads (#242). Those reads parse the header bytes joined to the tag read from the end; with no tag there, a footer and items at the end of the header bytes became the file's tag, and a save wrote it at the end of the file. A tag now counts only when it starts in the part read from the end, so these reads find a tag only where a read from bytes does.
- A save no longer drops the ID3v2 frames this library does not read, such as `PCNT`, `MCDI`, `RVAD`, `ETCO`, `USER`, `COMR` and experimental frames (#207). Each is written back as it was stored, flags and any compressed, encrypted or unsynchronised body included, when the tag is saved in the version it was read in; a frame from an ID3v2.2 tag is written under its ID3v2.3 ID, except `LNK`, whose body differs. A frame of an ID this library reads that it cannot parse (a 1-byte `APIC`, a short `COMM` or `USLT`, a `POPM`, `UFID` or `PRIV` with no terminator, a truncated `CHAP` or `CTOC`, a `TALB` with an invalid encoding byte, a frame of size 0) is kept the same way, until a property sets or clears that ID, or a call removes every frame of it, as `Pictures = []` does; a rejected `COMM` or `USLT` goes with any write of `Comment` or `Lyrics`, and a rejected `TXXX` with a write or removal of the custom field its description names. A rejected ID3v2.2 `PIC` is not written as an `APIC`. Such frames make `IsEmpty` false, and `Clear` removes them
- A Matroska file with bytes that are not an element inside its Segment, such as the 0x0A filler a live recording puts after an unknown Segment size (the Matroska test suite's `test4.mkv`), read no tracks from a path or a seekable stream, while `ReadFromData` and a non-seekable stream read its audio and video (#208). The path and stream read now skip such bytes as the read from memory does, one window at a time. A save refused a file with such bytes anywhere after the Segment's first element ("Matroska segment cannot be bounded"); every save now keeps them where they are, as the reads skip them, and a save with no edit writes the file back unchanged
- MP3 audio in an MP4 `mp4a` sample entry (esds object type 0x6B or 0x69) is reported as `Mp4AudioCodec.Mp3` and codec "MP3", with its bit rate; it was reported as AAC (#206). The esds is found after a QuickTime sound description's version 1 or 2 fields too. Those object types hold MPEG audio of any layer, so the codec is named from the first frame's header, as MP3 files name it: Layer II in MP4 (`mp2.mp4`) is "MPEG-1 Layer II", where it read "MP3" and MediaInfo says Layer 2. QuickTime's `.mp3` sound entry (`mp3.mov`) had no codec; it is `Mp4AudioCodec.Mp3` and "MP3". Apple ProRes video (`apco`, `apcs`, `apcn`, `apch`, `ap4h`, `ap4x`) is named "ProRes" and H.263 (`s263`, `h263`) "H.263", where the fourcc was echoed
- A WAV file whose RIFF INFO text was written as UTF-8, as ffmpeg writes it, read as mojibake (`æ°æ é¢` for `新标题`) where ffprobe reads it correctly (#216). WAV INFO reads a list with no `CSET` as AVI does: a field of valid UTF-8 is UTF-8, and any other is Windows-1252, which fills the bytes 0x80 to 0x9F that Latin-1 leaves as controls; a field the caller does not change keeps its bytes on save. Non-ASCII WAV INFO writes now also emit a `CSET` chunk naming code page 65001 when upgrading the list to UTF-8, matching AVI (#300). An AVI INFO list with no `CSET` that holds a Windows-1252 field next to a change needing more than ASCII is written field by field with no `CSET`, where the save was refused
- A WAV file whose RIFF INFO tag holds text Latin-1 cannot hold (a character beyond U+00FF) is no longer saved with `?` in its place, reporting success (#209, #300). A changed value is written in the active code page when it fits, or as UTF-8 under `CSET` 65001 (or field by field under the no-`CSET` read rule without `CSET` when an unchanged Windows-1252 or unknown-code-page field is kept, matching AVI), so any text without a NUL is stored and reads back unchanged without failing for its text. `RiffInfoTag.SetCustomField` takes any text, where it refused text outside Latin-1. ID3v1, which is Latin-1 by its format, no longer writes `?` either: in MP3, AAC and MPEG-PS a value with a character beyond U+00FF that no other tag of the file holds, such as a title set on a file whose only tag is ID3v1, fails the save and names the field, where it was written as `?`; store it in the file's `Id3v2Tag`. A value written through `Tag` to a file that also has ID3v2 saves as before, with its Latin-1 copy in ID3v1. A value longer than an ID3v1 field (30 bytes) is still cut to fit, as the format holds no more
- Setting the Matroska `DiscNumber` on a file that does not already keep its disc as `PART_NUMBER` at target 50 writes ffmpeg's `DISC` ("n", or "n/m" with `TotalDiscs`), in the untargeted tag or a tag at target 50, which ffprobe, exiftool and MediaInfo show as the disc (#205). It used to write `PART_NUMBER` at target 50, which ffprobe shows as a second track number and MediaInfo as the track; a file that already keeps its disc that way is still updated there. The track total follows the same rule: `TotalTracks` on a file that does not already keep it as `TOTAL_PARTS` is written after the track number, ffmpeg's `PART_NUMBER` "n/m", which ffprobe shows as `track=n/m` and MediaInfo as the track position; ffprobe shows `TOTAL_PARTS` only as a raw tag, and writing back the track and total of an ffmpeg file turned its "5/12" into `5` and a `TOTAL_PARTS` of 12. Writing back the `DiscNumber`, `TotalTracks` or `TotalDiscs` read now changes nothing, where it rewrote a `DISCNUMBER`, `TRACKTOTAL` or `TOTALDISCS` that ffmpeg copied from FLAC
- Setting the Matroska `Title` also changes the segment title (`Info/Title`), which exiftool and MediaInfo show; it used to keep the old one, so exiftool showed the old title and MediaInfo `OldTitle / NewTitle` (#210). Info keeps its size, so nothing after it moves: the new title goes in Info when it fits there, and otherwise Info/Title is removed and the `TITLE` tag is the title every reader shows. `Title = null` and `Clear` remove the segment title too
- An empty string clears a field in every format, as null does; every text getter reads null for a field with no text. `Title = ""` used to store an empty `TITLE=` Vorbis comment in FLAC, Ogg Vorbis, Opus and Ogg FLAC, on a tagged file and through a tagless view; Vorbis `Movement` and `OriginalReleaseDate` left an empty `MOVEMENTNAME=` or `ORIGINALDATE=`; ID3v2 `PodcastFeedUrl` stored an empty `WFED` frame; ASF `Title`, `Artist`, `Album`, `Comment`, `Genre` and `Copyright` read `""` for a missing or cleared field; and in Matroska a clear left the `TITLE`, `ARTIST` or `COMPOSER` that ffmpeg writes in its untargeted tag. Matroska `Composer` and `AlbumArtist` read null and ignored every set; they now read and write the first name of `Composers` and `AlbumArtists` (#211). `Tag.IsEmpty` is false for a tag that holds a picture (FLAC PICTURE blocks, Vorbis `METADATA_BLOCK_PICTURE`, MP4 `covr`, APE cover items); it looked only at the standard text fields, so a FLAC holding only pictures read as empty (#211)
- An XMP packet whose JPEG signature has a space before the NUL is updated as a copy, and the title is written to a standard packet, which ImageIO and Exiv2 read
- An MP4 `esds` whose ES_Descriptor sets the stream-dependence, URL or OCR flag is read; the AAC bitrate of such a file was 0
- Setting the Matroska album no longer changes the title (#188). A file with no `TITLE` at target 50, such as one ffmpeg wrote, gets an `ALBUM` tag at target 50, which ffprobe, MediaInfo and ExifTool report as the album. It used to get a `TITLE` in ffmpeg's untargeted tag, which ffprobe and MediaInfo showed as the file title (ffprobe in place of the segment title) and this library read back as the title. A file with a `TITLE` at target 50 has it updated; when the track has no title of its own, the title it showed is first kept as `TITLE` at target 30, after the album's tag. On a file ffmpeg wrote, setting the album artists writes `ALBUM_ARTIST` instead of an untargeted `ARTIST` that every reader showed as the artist, and clearing them keeps the artist
- ID3v2.2 (#187): saving a file whose tag was read as ID3v2.2 wrote four-character frames under a v2.2 header, which no reader could parse, so a save with no edits lost every field. The tag is now written as ID3v2.3 in MP3, AAC, MPEG-PS, WAV, AIFF, DSF, DFF and AVI; MPEG-PS and AVI keep the original v2.2 bytes when the tag did not change. A v2.2 frame missing from the ID table (`TDA`, `TIM`, `TRD`, `TXT`, `TRC`, `TLE`, `POP`, `GEO`, `SLT`, `WAF`, Apple's `TCP`, `TST`, `TSA`, `TSP`, `TS2` and `TSC`, and others) ended the read, so every later frame was lost; every frame of the v2.2 list is now mapped, and a frame with no ID3v2.3 name (`CRM`, experimental IDs) is stepped over. A `PIC` frame's three-character image format was read as the start of a MIME type, so its picture came back wrong; `JPG` and `PNG` now read as `image/jpeg` and `image/png`. A frame this library does not read (such as `MCI` and `CNT`) is written back under its ID3v2.3 name (#207)
- An MP4 video sample entry was parsed as an audio one, so a 320-pixel-wide video reported a 320 Hz sample rate
- A single ID3v2 name that contains a slash, such as `AC/DC`, was split into two values
- Matroska `Album` reads the untargeted `ALBUM` tag that ffmpeg writes when there is no `TITLE` at target 50 (it was null). Setting the album updates that `ALBUM`, and a target-50 `TITLE` beside it, instead of adding a `TITLE`
- APE and MP4: a picture whose role is `Other`, or any role without its own key, came back as a front cover after a save
- `SaveToFile (path, span)` and `SaveToFileAsync (path, memory)` of DSF, DFF, FLAC, Ogg Vorbis, Opus, Ogg FLAC, MP3, AAC, Monkey's Audio, Musepack, WavPack, AVI, Audible, ASF and MPEG-PS files now fail and write nothing when the bytes passed in are not a file the object describes (#178). These saves take the payload from those bytes. Most of them used to report success and write whatever part of the payload the bytes held: an empty span wrote an empty ASF file, a DFF file with no sound, and an MP3, AAC, Monkey's Audio, Musepack or WavPack file of its tags alone. An object describes the file it was read from. Ogg Vorbis, Opus, Ogg FLAC, Monkey's Audio, Musepack, WavPack, AVI, ASF, DSF and DFF also describe each file they save, so a save from the bytes of an earlier save works as before. MP3, FLAC, AAC, MPEG-PS and Audible describe one file: the one they read, or the one they last saved over their source (#179). A save from the bytes of a file they saved elsewhere now fails: MP3, FLAC and AAC used to write a damaged file there (an MP3 lost audio), and MPEG-PS refused it with its own message, which is now this one. The check compares lengths, so another file of the same length passes. A DSF or DFF file read from memory holds its bytes and saves them, whatever bytes are passed. `Render (span)` is unchanged. MP4 and Matroska are unchanged too: their save parses the bytes it is given as a file of its own, and rejects bytes it cannot rewrite.
- `DsfFile.Render` and `DffFile.Render` work after a path read (#176). The read leaves the sound on disk, and `Render` used to throw: `ArgumentNullException` from inside the DSF render, `InvalidOperationException` ("no original data available") from the DFF one. `Render` now reads the source file, as a path save does, and returns the same bytes the save writes. After a stream read, which keeps no source, or when the source can no longer be read, `Render` throws `InvalidOperationException` and says why. The render holds the source once, beside its result. A DSF save from a span that ends before the sound the read found now returns a failure result and writes nothing, instead of throwing `ArgumentException` from `Array.Copy`.
- `MediaFile.ReadFromData` and `OggOpusFile.Read` no longer throw `OverflowException` on a malformed Opus file (#175). The read of bytes in memory took the granule position from any end-of-stream page in the file. A stream or path read takes it from the header pages and the last page. All entry points now take it from the header and last pages, for Opus and Ogg Vorbis, so they report the same duration. A sample count whose duration does not fit a `TimeSpan` no longer throws; it reads as unknown (#181). That covers `AudioProperties.FromOpus`, `FromVorbis` and `FromFlac`, Ogg FLAC, Monkey's Audio, Musepack and DSF.
- An MP4 file with container boxes nested thousands deep no longer ends the process with a stack overflow, or runs out of memory first (#174). The box parser, the chunk-offset walk of a save and its track-layout walk still recurse into each container, but now stop at 32 levels; a container nested deeper is kept as its bytes and saved as it was read. A parsed box no longer copies its payload: it is a view of the bytes the top box was copied into, copied only when `Mp4Box.Data` is read.
- `MediaFile.Read` of a DSDIFF (`.dff`) path or stream no longer hangs on a chunk whose 64-bit size does not fit the file (#177). A size of 2^64 − 12 or 2^64 − 13 used to wrap the chunk end back onto the chunk, and a `DSD ` or `DST ` chunk of that size also grew memory on every pass. The size is now compared with the bytes left before it is added, so such a chunk ends the walk at the end of the file. The stream read now also keeps each `DSD `/`DST ` chunk in its place, so it reads what `ReadFromData` and `DffFile.Read` read when a chunk after the sound runs past the file or a second sound chunk is present.
- A path save that is cancelled while it writes the temp file no longer leaves that temp file beside the destination; the save fails with "Operation was cancelled" and the destination is left as it was.
- MP4 `Genre` reads the legacy `gnre` atom (a 1-based ID3v1 code: 25 is Soundtrack, 99 Easy Listening, 74 Acid Punk) when `©gen` is empty (#123). Setting `Genre` writes `©gen` and removes `gnre`.
- MP4 setters remove every atom their getter reads, so readers that show all of them (ffprobe joins them with `;`) show only the new value. Aliases read as a fallback and removed on set: `gnre` (Genre), `©cpy` (Copyright), `©com` (Composer) and `©swr` (EncoderSettings) from QuickTime user data, `titl`, `albm` and `dscp` (Title, Album, Description) as ExifTool reads them inside `ilst`, and `©st3` (Subtitle). `©aut`, `©inf`, `©des` and `grup` are not aliases and are kept. 3GPP's own `titl`/`albm`/`dscp` FullBoxes directly under `udta` are not read.
- MP4 saves keep `ilst` children the library does not map (for example `orch`, `©ope`, `©url`, `stik`, `purd` and the iTunes Store ids), a malformed cover or freeform atom, and freeform names that contain `:` (such as the CDDB `UFID…` atom of iTunes rips). Before, a save dropped them, even with no edit. The meta's other children (`hdlr`, `keys`, `free` padding) are written back as their original bytes.
- MP4 reads stay linear in the number of `ilst` children of any kind, including thousands of distinct freeform atoms.
- MP4 values keep their locale indicator when written back; new and edited values use 0. A parsed cover keeps its type code; a new picture is typed from its bytes (JPEG 13, PNG 14, GIF 12, BMP 27), then from its MIME type, and 0 only when neither identifies it.
- MP4 `RemovePictures()` removes only the covers; it used to clear every field.
- An MP4 property reads its atom even when the box parser does not list that atom as a container.
- Matroska: deeply nested SimpleTags no longer crash the process with a stack overflow (#150). `MatroskaFile.Read` parses SimpleTags up to 64 levels deep and keeps any deeper SimpleTag as its stored bytes, which a save writes back unchanged; a file with SimpleTags nested 100,000 deep used to end the process on open. A save that moves Cues already walks only the RFC 9559 §5.1.5 paths.
- `MediaFile.Read` (path or stream) takes the long detection peek whenever the first 32 bytes match no magic, even when the file name has a known extension, so a mislabeled file (an MP3 named `.avi`, `.wav` or `.mkv`) is found by its content as `MediaFile.ReadFromData` already did.
- Ogg Vorbis comment packets that run across pages without the continuation flag keep their comments, and a stream whose last audio page is cut off keeps its duration (#126). `missing_flag.ogg` from that issue now opens with its title, artist, album, genre, cover and 10.189 s duration. Its framing byte is 0x01: the comments were lost in page reassembly, not at the framing bit.
- The Vorbis comment framing bit is read as the spec defines it: the low bit of the first byte after the declared comment list ([v-comment.html](https://xiph.org/vorbis/doc/v-comment.html) steps 7-8, Vorbis I spec 5.2.1, bit order per 2.1.4). 0x01, 0x03, 0x81 and 0xFF are accepted, and padding after that byte is ignored. A framing byte of 0x00, any other byte with the low bit clear, or a packet that ends at the comment list is rejected, as in libvorbis and mutagen. All 60 Ogg Vorbis files in the test corpora use 0x01.
- Ogg Opus: OpusTags split across pages without the continuation flag keeps its tags (they were empty). When the last audio page is cut off, `MediaFile.Read` on a stream reports the duration instead of 0, for example `psycho4.opus` (244 s).
- Matroska: a track with `FlagEnabled` 0 is no longer chosen as the main audio or video track while an enabled track of that type exists (#117).
- AIFF and AIFF-C files return their native `ANNO`, `COMT` (marker id 0), `NAME`, `AUTH` and `(c) ` text through `Tag` when the ID3 tag has no value for that field (#127). Text is read as Mac OS Roman, or as UTF-8 when the whole value is valid UTF-8 with a multibyte sequence
- Editing Title, Artist, Comment, Copyright or Performers on an AIFF file writes the value to the ID3 chunk and removes that field's native chunk on save, even when the new value equals the old one. `COMT` notes attached to other markers are kept byte for byte. An unchanged save leaves the native chunks as they are
- Matroska: when a save inserts tags before an unknown-size Cluster, each Cluster `Position` at or past the insertion point moves with the data and the Cluster CRC-32 is recomputed (#118). `CueCodecState`, a Segment Position (RFC 9559 section 5.1.5.1.2.6), moves the same way. When the new value does not fit, the Cues are written again with a wider value (an unsigned integer may use up to 8 octets, RFC 8794 section 7.2); it is not voided, because a missing CueCodecState reads as 0, "the codec state is in the TrackEntry", which is a different value. A live `0` stays `0`, and a `Position` that no longer fits is voided, since it is optional. The walk is linear in the number of top-level elements.
- Matroska: `DiscNumber` and `TotalDiscs` are read and written (#130). Setting or clearing a track or disc number or total leaves the other three as they were, including a total held in a `4/12` or `2/3` slash, and a clear removes every element the getter could still read.
- Matroska: every rendered Tag has a `Targets` element. An omitted `TargetTypeValue` is not written back as 50, and an empty one reads as the default 50. A Tag that a clear leaves with no SimpleTag is not written (RFC 9559 section 5.1.8.1.2); one that was already empty when read is kept.
- Matroska: an edited or added top-level element stays listed in the SeekHead (RFC 9559 section 6.1). When the SeekHead has no room for its Seek, or its Seek cannot hold the new offset, the element goes right after the first SeekHead. The SeekHead is written again with every Seek at the width it needs, and everything after it moves once. Without a SeekHead the element goes before the first Cluster. Before this, an artist edit or a no-op save on `test1.mkv` or `test6.mkv` dropped the Tags Seek, and ffprobe and mediainfo lost the tags.
- Matroska: when a save moves elements, the Segment Positions (RFC 9559 section 16) in each SeekPosition in every SeekHead, the Cues `CueClusterPosition`, `CueCodecState` and the historic `CueRefCluster` and `CueRefCodecState`, and Cluster `Position` follow them, with their CRC-32 values. A value that no longer fits its field is written wider, and its SeekHead or Cues element grows, moving what follows once more; however the widths cascade, the work stays linear in the size of the SeekHead and Cues elements. The deprecated `ReferenceVirtual` (Appendix A.4, inside a BlockGroup) is left as it is. Before this, a cover or Tags element over about 64 KB on a file whose CueClusterPosition had two bytes was refused or lost its Seek, a CueCodecState kept its old value, and growing an element could void another element's Seek. A zero CueCodecState still names the TrackEntry. An empty Cues position reads as 0 (RFC 8794 section 7.2) and is kept, or written wider when the offset 0 it names moves. A Cluster `Position` that cannot widen in place is voided, since it is optional. Cues values are read only on their RFC 9559 section 5.1.5 paths (Cues, CuePoint, CueTrackPositions, CueReference); any other nesting is copied as it is, so a file that nests CuePoints thousands deep cannot exhaust the stack. The widths are rewritten at most seven times; a crafted file whose widths keep growing is refused there (a move falls back to its first placement).
- Matroska: a save keeps one copy of the Segment body at a time; a move no longer holds a second one.
- **MP4**: A version 1 `mvhd` or `mdhd` whose 64-bit duration is past `TimeSpan.MaxValue` no longer throws
  out of `Mp4File.Read` or `Mp4AudioPropertiesParser.Parse`; the duration saturates.
- ID3v2 UTF-16 text with a byte order mark on each string (ID3v2.3 §3.3, mutagen's default) reads without a
  U+FEFF at the start of every value after the first, in text frames, `TXXX`, and `TIPL`/`TMCL`/`IPLS`. One
  decoder reads all of them on every target framework. A text or `TXXX` frame read from a file renders with the
  BOMs and the trailing terminators it was read with, so an empty last value survives an unchanged save. A
  `TXXX` that `SetCustomField` writes in an ID3v2.3 tag has a BOM before each value; a frame built in code keeps
  one BOM, as before.
- Writing back the gain `R128TrackGainDb` or `R128AlbumGainDb` read keeps the stored text, so `-0512` is not
  rewritten as `-512`. `null` still clears it, text the getter cannot parse included.
- An ASF title, artist, copyright, comment, or rating write replaces the same-named Extended Content Description
  descriptor that ffmpeg writes beside the Content Description field, so other tools no longer show the old value.
  An empty Content Description field reads that descriptor.

### Changed

- An APE artist, album artist, composer, or genre is the first name. It is not a comma-joined string. A Basic copy from APE into MP4, ASF, RIFF INFO, or ID3v1 keeps that first name. A copy with the Extended options into ASF keeps every name, the first in the Content Description and the rest in the Metadata Library. A copy into ID3v2 keeps the full list.
- A single-value ID3v2 or Vorbis Comment property, and an APE artist, album artist, composer, or genre, returns the first non-empty value, and an empty string only when every value is empty. Other APE text items still read every non-empty value joined with ", " (`A\0B` reads "A, B"). So do the public `Id3v2Tag.GetTextFrame`, `Id3v2Tag.GetUserText`, and `VorbisComment.GetValue`, and the ID3v2 comment and lyrics, which read the first non-empty frame without a description, then the first other one. ID3v2.4 §4.2 stores several strings as a NUL-separated list and Vorbis field names may repeat, so `"\0V2"` and `ARTIST=` + `ARTIST=V2` read `V2`. A value is kept as written: only an empty value is skipped, so `" \0B"` reads `" "`, as other readers show it. `Id3v2Tag.GetTextFrameValues` and the ID3v2 list properties no longer trim or drop blank NUL-separated values, so for NUL-separated values the single value and the first list entry agree. A value with `/` and no NUL is still split on `/` and trimmed, in any ID3v2 version, so `AC/DC` reads Artist `AC/DC` and Performers [`AC`, `DC`], as before. This replaces the earlier reading of a leading NUL as an empty first value, and it differs from mutagen and TagLib#, which return the empty first ID3v2 value; for a comment it matches what ffprobe and TagLib# show. Writing back the value read changes nothing, so a multi-value frame, item, or repeated field keeps every value. `= ""` clears: it removes the ID3v2 frame (for a comment or lyrics, every frame without a description) or the APE item, and leaves one empty Vorbis field. The comparison is ordinal, so a case-only edit still writes, and `null` clears like `= ""`. For an ID3v2 comment or lyrics, both remove only the frames without a description; a described comment or lyrics frame (such as `ID3v1 Comment`) is then still read, as before. This covers every ID3v2 string property (every text and TXXX frame, the year, the podcast feed URL, the MusicBrainz recording ID, the comment and the lyrics, and the movement number and total), every APE text property, and every Vorbis text field.
- `CopyTo` reads every source value before it writes any. It replaces the target's list with the source value, even when that equals the target's first value. A list (performers, album artists, composers, genres, and the sort and role lists) that the target already holds is left as it is, and with `Extended` the artist and genre travel in those lists, so a `Basic` copy alone is what writes a single name over a list. When the source and target read from a common tag (a tag copied into itself, or a file's combined `Tag` copied into one of its own tags or into another view over them, as two reads of `Mp3File.Tag` are), the copy only adds values the target does not show. An empty source value still clears the field, as `= ""` does, so through a view it also clears what the view showed from another tag (an ID3v1 title, an AIFF `NAME` chunk). So `mp3.Id3v2Tag.CopyTo (mp3.Tag)` no longer rewrites the ID3v1 tag with values the combined view already shows from ID3v2. A fallback field of its own beside a value equal to the copied one stays: Vorbis `ORIGINALYEAR`, APE `Date`, and the ID3v2.3 `TDOR` beside `TORY`. Pictures are outside these rules: a non-empty source picture list always replaces the target's, as before.
- A list copied into a tag that holds one name (MP4, ASF, RIFF INFO, ID3v1, or the base `Tag` list setters) stores its first non-empty entry, not an empty first entry. A copy of `ARTIST=` + `ARTIST=V2` into an MP4, WAV, or WMA file stores `V2`, as a `Basic` copy already did, instead of clearing the artist and genre.
- Vorbis and APE movements follow MusicBrainz Picard's tag mapping: the name is `MOVEMENTNAME` and the number is `MOVEMENT` (`MOVEMENTNUMBER` is still read first and kept in step). A new name is written to `MOVEMENTNAME` and a new number to `MOVEMENT`, where the name went to `MOVEMENT` and the number to `MOVEMENTNUMBER` before. A `MOVEMENT` that is not a number is still read as the name when there is no `MOVEMENTNAME`, and is kept in step with a new name; a numeric name then goes to `MOVEMENTNAME` only. Clearing one half never changes how the other half reads, and a copy from a Picard FLAC no longer writes the number "2" over an ID3v2 `MVNM`.
- Clearing an APE year also removes `Date`, and setting a new year also writes it to an existing `Date`. A locator reads as the same string a title locator reads. An empty text item reads as an empty string, and a binary item reads as null, for a name and for a title.
- Clearing a Vorbis original release date also removes `ORIGINALYEAR`, and setting a new date rewrites an existing `ORIGINALYEAR` to its four-digit year. Writing back the APE year, Vorbis original release date, or movement already read changes nothing, so a Picard or Mp3tag tag keeps every field. An empty `Year` or `ORIGINALDATE` no longer hides a filled `Date` or `ORIGINALYEAR`; the same holds for an empty ID3v2 `MVNM`, and for a `TDOR` or `TORY` that holds no date.
- An ID3v2 movement write now also stores the name in Apple's `MVNM` frame, and a movement number or total also updates `MVIN`, keeping the other half. Clearing removes those frames too.
- Setting a new ID3v2 original release date, or clearing it, removes both `TDOR` and `TORY`, then writes the frame for the tag's version, so the other version's frame cannot come back. Writing back the date already read changes nothing.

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

[0.6.0]: https://github.com/decriptor/TagLibSharp2/releases/tag/v0.6.0
[0.5.0]: https://github.com/decriptor/TagLibSharp2/releases/tag/v0.5.0
[0.4.0]: https://github.com/decriptor/TagLibSharp2/releases/tag/v0.4.0
[0.3.0]: https://github.com/decriptor/TagLibSharp2/releases/tag/v0.3.0
[0.2.1]: https://github.com/decriptor/TagLibSharp2/releases/tag/v0.2.1
[0.2.0]: https://github.com/decriptor/TagLibSharp2/releases/tag/v0.2.0
[0.1.0]: https://github.com/decriptor/TagLibSharp2/releases/tag/v0.1.0
