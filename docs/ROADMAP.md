# TagLibSharp2 Roadmap

> Generated: January 2026
> Last Updated: November 2026
> Status: Production ready - audio and video formats read and write tags; still images open with dimensions, polish phase

## Executive Summary

TagLibSharp2 reads and writes tags for the audio and video formats below. JPEG, PNG, GIF, BMP, PCX, Netpbm, TIFF, DNG, and SVG open with width and height. PNG text keywords, the GIF comment, and the JPEG COM marker can be edited. A JPEG title is stored in XMP `dc:title` and read from IFD0 `XPTitle` (0x9C9B) when the XMP has none. A field edit also removes that field's Exif copies, a JPEG title's `XPTitle` included, when the Exif structure is plain, and updates the matching XMP property. An edit with a copy to remove from any other Exif structure is refused and nothing is written. GPS, IPTC, and other Exif values are not read into the tag. SVG metadata is not read or written yet. Remaining audio gaps are niche formats: Speex (obsolete), TrueAudio (niche), and tracker formats (demoscene). Matroska/WebM saves tag values, chapters, and picture attachments. A path save copies the audio in 64 KB pieces instead of loading the file. `Render` and a save from a span still build one buffer.

---

## Implementation Status Matrix

### Format Support

| Format | Required | Implemented | Read | Write | Priority | Notes |
|--------|----------|-------------|------|-------|----------|-------|
| MP3 | P0 | ✅ | ✅ | ✅ | - | Production ready |
| FLAC | P0 | ✅ | ✅ | ✅ | - | Production ready |
| MP4/M4A | P0 | ✅ | ✅ | ✅ | - | Production ready. A video track gives coded width, height, codec, and rotation; its sample entry is not read as audio |
| WAV | P0 | ✅ | ✅ | ✅ | - | Production ready |
| AIFF | P0 | ✅ | ✅ | ✅ | - | Production ready |
| DSF | P0 | ✅ | ✅ | ✅ | - | Recently added |
| Ogg Vorbis | P0 | ✅ | ✅ | ✅ | - | Production ready |
| Opus | P0 | ✅ | ✅ | ✅ | - | Production ready |
| WMA/ASF | P1 | ✅ | ✅ | ✅ | - | Production ready |
| DFF | P1 | ✅ | ✅ | ✅ | - | Recently added |
| WavPack | P1 | ✅ | ✅ | ✅ | - | Recently added |
| Musepack | P1 | ✅ | ✅ | ✅ | - | SV7 and SV8 support |
| Matroska/WebM | P2 | ✅ | ✅ | ✅ | - | Tag values, chapters, picture attachments, and track enabled flags are saved. Album is `TITLE` at target 50, or the `ALBUM` tag ffmpeg writes. Setting it updates a target-50 `TITLE` and any `ALBUM` beside it, keeping the shown title at target 30 when the track has none; any other file gets `ALBUM` at target 50, so no reader shows the album as the title. Other attachments are preserved, not rewritten |
| MPEG PS / video ES | P2 | ✅ | ✅ | ✅ | - | ID3v2 and ID3v1 around the stream; duration from PTS or GOP time codes |
| AVI (incl. OpenDML) | P2 | ✅ | ✅ | ✅ | - | RIFF INFO and ID32 tags; movi and every index kept valid. A path save copies movi in 64 KB pieces |
| JPEG, PNG, GIF, BMP, PCX, Netpbm, TIFF, DNG, SVG | P2 | ✅ | Dimensions | PNG text, GIF comment, JPEG COM and title (XMP `dc:title`, read from `XPTitle` too), plain Exif removal, matching XMP | - | A path save copies pixels in 64 KB pieces. Render still copies every other byte. A JPEG title is written to XMP `dc:title` (a new XMP segment when there is none) and every `XPTitle` is removed; clearing removes both. IPTC `ObjectName` is not changed. A field edit removes Exif copies only when the structure is plain, and refuses otherwise. GPS and IPTC are not read. TIFF, DNG, BMP, PCX, Netpbm, and SVG have no text tag |
| Ogg FLAC | P1 | ✅ | ✅ | ✅ | - | Recently added |
| AAC (ADTS/ADIF) | P1 | ✅ | ✅ | ✅ | - | ID3v2, APEv2, ID3v1 tags |
| Speex | P1 | ❌ | ❌ | ❌ | LOW | Uses Vorbis Comment |
| TrueAudio | P2 | ❌ | ❌ | ❌ | LOW | Uses ID3v2 |
| Monkey's Audio | P2 | ✅ | ✅ | ✅ | - | Recently added |
| MOD | P2 | ❌ | ❌ | ❌ | LOW | Tracker format |
| S3M | P2 | ❌ | ❌ | ❌ | LOW | Tracker format |
| IT | P2 | ❌ | ❌ | ❌ | LOW | Tracker format |
| XM | P2 | ❌ | ❌ | ❌ | LOW | Tracker format |

### Tag Format Support

| Tag Format | Required | Implemented | Notes |
|------------|----------|-------------|-------|
| ID3v1 | ✅ | ✅ | Complete |
| ID3v2.2 | ✅ | Read; saved as ID3v2.3 | 3-character IDs mapped to their ID3v2.3 names. A save writes an ID3v2.3 tag with every frame that was read; a frame with no ID3v2.3 name is skipped |
| ID3v2.3 | ✅ | ✅ | Big-endian frame sizes, `TYER`. Reads split on NUL only; writes join `TPE1`/`TCOM`/`TEXT`/`TOLY`/`TOPE` with `/` per §4.2, and `TPE2` (#286) |
| ID3v2.4 | ✅ | ✅ | Default for a new tag. Syncsafe sizes, UTF-8, `TDRC`. Text lists split on NUL only (frames §4.2) |
| Vorbis Comment | ✅ | ✅ | Full field mapping |
| MP4/iTunes | ✅ | ✅ | Apple atom support |
| APE Tag | ✅ | ✅ | v2 with binary items |
| ASF Attributes | ✅ | ✅ | Complete with WM/* mappings |
| RIFF INFO | ✅ | ✅ | For WAV and AVI files |

---

## Phase 1: Critical Gaps (HIGH Priority)

### 1.1 WMA/ASF Format Support ✅ COMPLETE
**Status: Implemented January 2026**

Full read support implemented with:
- ASF container parsing (GUID-based object structure)
- Content Description (Title, Author, Copyright, Description, Rating)
- Extended Content Description (WM/* attributes)
- File Properties (duration, bitrate, file size)
- Stream Properties (sample rate, channels, codec detection)
- Security hardening with bounds checking and overflow protection

**Files created:**
```
src/TagLibSharp2/Asf/
├── AsfFile.cs                      # Container parser
├── AsfTag.cs                       # Tag implementation
├── AsfGuid.cs                      # 128-bit GUID struct
├── AsfGuids.cs                     # Well-known GUID constants
├── AsfDescriptor.cs                # Typed attribute values
├── AsfContentDescription.cs        # 5 fixed fields
├── AsfExtendedContentDescription.cs # Key-value attributes
├── AsfFileProperties.cs            # Duration, bitrate
└── AsfStreamProperties.cs          # Audio codec info
```

---

### 1.2 Edge Case Handling ✅ COMPLETE
**Status: All edge cases implemented as of v0.5.0**

| Edge Case | Status | Implementation |
|-----------|--------|----------------|
| iTunes ID3v2.3 with syncsafe sizes | ✅ | Syncsafe fallback when big-endian fails |
| UTF-16 without BOM fallback | ✅ | Falls back to little-endian (Windows default) |
| Duplicate ID3v2 tags | ✅ | `HasDuplicateTag` detection, auto-removed on save |
| Apple/MusicBrainz v2.3 sort and podcast frames | ✅ | Reads both `TSOA`/`TSOT`/`TSOP` and `XSOA`/`XSOT`/`XSOP`; writes `TSOA`/`TSOT`/`TSOP` in v2.3, as readers show them (`#271`), alongside `WFED`, `MVNM`, `MVIN` |
| MP4 duplicate atoms | ✅ | Each `data` atom is one element of list properties; single-value getters return the first value |
| ID3v2 text list separator | ✅ | Reads split on NUL only in v2.2/v2.3/v2.4 (a slash stays inside the value); writes join on NUL in v2.4 and `/` in v2.3 for `TPE1`/`TCOM`/`TEXT`/`TOLY`/`TOPE` (§4.2) and `TPE2`. `"(17)"` is still an ID3v1 genre |

---

### 1.3 Cross-Tagger Compatibility Tests
**Status: Mostly Complete**

Cross-tagger compatibility tests exist in `CrossTaggerCompatibilityTests.cs` and `Mp4CompatibilityTests.cs`:
- [x] MusicBrainz Picard field names (TXXX descriptions)
- [x] ReplayGain format (foobar2000, Mp3tag compatible)
- [x] iTunes compilation flag ("1" value)
- [x] Classical music fields (WORK, MOVEMENT)
- [x] AcoustID fields
- [x] R128 gain normalization
- [x] Standard frame IDs and Vorbis Comment uppercase names

Integration tests with real files (requires env vars):
- [ ] foobar2000 (TEST_MP4_FOOBAR2000)
- [ ] Mp3tag
- [ ] iTunes
- [ ] VLC
- [ ] MediaMonkey
- [ ] Kid3

---

## Phase 2: Format Expansion (MEDIUM Priority)

### 2.1 Musepack Support ✅ COMPLETE
**Status: Implemented**

Musepack SV7 and SV8 read/write support with APEv2 tags, audio properties parsing, and `MediaFile` registration is implemented in `src/TagLibSharp2/Musepack/MusepackFile.cs`.

### 2.2 Speex Support
**Effort: Small | Business Value: Low**

Speex is an Ogg-encapsulated format using Vorbis Comments (already implemented).

**Requirements:**
- Speex header parsing for audio properties
- Registration in Ogg container detection

### 2.3 TrueAudio Support
**Effort: Small | Business Value: Low**

TrueAudio uses ID3v1/ID3v2 tags (already implemented).

**Requirements:**
- TTA header parsing for audio properties
- Magic byte detection

---

## Phase 3: Tracker Formats (LOW Priority)

Tracker formats (MOD, S3M, IT, XM) have limited tagging capabilities and are lower priority.

### Implementation Notes:
- MOD: Metadata at offset 1080, 31 sample names (20 chars each)
- S3M: Similar to MOD but with SCRM signature
- IT: IMPM signature, extended instrument names
- XM: Extended Module format with pattern data

**Recommendation:** Implement as read-only with minimal tag support initially.

---

## Phase 4: Quality & Polish

### 4.1 Performance Optimization
- [ ] Benchmark suite for regression testing
- [ ] Memory profiling for large file handling
- [ ] Parallel read safety verification

### 4.2 Documentation
- [ ] XML documentation coverage audit
- [ ] Migration guide from TagLib# (written; its code samples do not compile yet, #237)
- [ ] API reference generation

### 4.3 Missing Metadata Fields

Verify these extended fields are properly mapped:

| Field | ID3v2 | Vorbis | MP4 | Status |
|-------|-------|--------|-----|--------|
| UserTags | TTAG | TAGS | ©tag | Verify |
| Version | TVER | VERSION | ©ver | Verify |
| RecordingDate | - | PERFORMANCEDATE | - | Add |
| Section | TXXX:SECTION | SECTION | - | Verify |

---

## Backlog: Not Planned

These items from the requirements are explicitly not planned:

| Item | Reason |
|------|--------|
| XMP metadata | Out of scope for audio files |
| DVD/BD audio | Not standard audio files |

---

## Work Breakdown

### Sprint 1: ASF/WMA Foundation ✅ COMPLETE
1. ✅ Create ASF container parser with GUID detection
2. ✅ Implement ASF attribute reading
3. ✅ Add audio properties extraction
4. ✅ Create AsfTag implementing Tag interface
5. ✅ Add comprehensive test suite (12 security tests)
6. ✅ Register in MediaFile factory

### Sprint 2: Edge Cases & Compatibility ✅ COMPLETE
1. ✅ Fix UTF-16 BOM fallback in TextFrame and LyricsFrame
2. ✅ Add iTunes syncsafe fallback for v2.3 tags
3. ✅ Handle duplicate tags gracefully (detection + auto-removal)
4. ✅ Add cross-tagger compatibility tests
5. ✅ Add remaining Apple proprietary frames (TSOA, TSOT, TSOP, WFED, MVNM, MVIN)

### Sprint 3: Format Expansion (1-2 weeks effort)
1. ✅ Add Musepack support (SV7 and SV8)
2. Add Speex support
3. Add TrueAudio support
4. Verify all extended metadata fields

### Sprint 4: Tracker Formats (1 week effort)
1. MOD format (read-only)
2. S3M format (read-only)
3. IT format (read-only)
4. XM format (read-only)

---

## Success Metrics

| Metric | Current (v0.5.0) | Target |
|--------|------------------|--------|
| Format coverage | 17/23 (74%) | 23/23 (100%) |
| Test coverage | 90.1% ✅ | >90% |
| Round-trip tests | All 17 formats ✅ | All formats |
| Cross-tagger compat | Unit tests ✅ | 7 major taggers |
| Edge case handling | Complete ✅ | All documented cases |

---

## Appendix: Specification References

- **ASF:** [Microsoft ASF Specification](https://docs.microsoft.com/en-us/windows/win32/wmformat/overview-of-the-asf-format)
- **Musepack:** [Musepack SV8 Specification](https://wiki.hydrogenaud.io/index.php?title=Musepack)
- **Speex:** [Speex Manual](https://speex.org/docs/manual/speex-manual/)
- **TrueAudio:** [TTA Specification](http://tausoft.org/wiki/True_Audio_Codec_Format)
- **Tracker Formats:** [ModPlug Tracker Documentation](https://wiki.openmpt.org/Manual:_Module_formats)
