# Test Suite & Cross-Check Follow-Ups

Follow-up work identified while reviewing `test/suite-improvements`. These items are intentionally deferred from the initial branch so the contract suite, container validator, doc-sample compiler, and C# cross-check can land cleanly first, then be hardened in focused PRs.

---

## 1. Fixture Realism (Close Stub-Fixture Blind Spots)

Several built fixtures in `tests/TagLibSharp2.Tests/Kit/Contracts/FormatRegistry.cs` and `tests/TagLibSharp2.Tests/Kit/Builders/` are minimal stubs that bypass structural and external-reader validation:

- **MP4 (`m4a`, `m4a.bare`, `m4a.unmapped`):** `TestBuilders.Mp4.CreateAudioTrak` currently writes empty `stts`, `stsc`, `stsz`, and `stco` tables (`[0]`). Give the built fixtures at least one real chunk entry pointing into `mdat` so every contract save and external cross-check actually exercises `stco`/`co64` offset shifting.
- **Matroska (`mkv`, `mkv.bare`, `mkv.picture`):** `FormatRegistry.Matroska*` currently omits `SeekHead`, `Tracks`, and `Cues`, so `ContainerSizes.EbmlContext.CheckSeeks` checks 0 seeks on built fixtures. Add real `SeekHead`, `Tracks`, and `Cues` elements.
- **FLAC (`flac`, `flac.bare`, `flac.picture`):** The built FLAC fixtures append raw `+31` payload bytes with `totalSamples = 0`, so `flac -t` rejects every built input (`flac -t run on 0 outputs` in the external cross-check). Replace the stub payload with a minimal valid FLAC frame (e.g., short constant-subframe silence with valid CRC-8/CRC-16 and STREAMINFO MD5) so `flac -t` validates every built FLAC save.
- **Other stub fixtures blinded in `tools/crosscheck/allowlist.tsv`:** `mpc`, `mpc.bare`, `wv.riff`, and `gif` currently have `reader|none|-` allowlist entries, and `ogg*`, `ape*`, `wv*`, `aa.bare`, `oga.headers` blind one or more external readers (`ffprobe`, `mediainfo`, `ffmpeg` audio hashing). Upgrade stub streams where small spec-valid frames are practical.

---

## 2. Structural & Payload Oracle Depth (`ContainerSizes` & `SavedOutput`)

- **Split `ContainerSizes.cs` (~1,370 lines) into partial files per format family:** Split `tests/TagLibSharp2.Tests/Kit/Contracts/ContainerSizes.cs` into `partial class ContainerSizes` files (`Riff`, `Ogg`, `Mp4`, `Ebml`, `Flac`, `Asf`, `Id3`, `Ape`, `Dsf`) keeping `ContainerSizes.cs` as the dispatcher and `Checks` registry.
- **Real corpus payload preservation in `SavedOutput.Check`:** `SavedOutput.Payload` currently returns `null` for all real corpus containers (`if (body is not null) return null`) and checks only the first 4,096 bytes of container-less streams. Add media-range hashing for containers (`mdat`, `data`/`SSND`/`movi`, Ogg audio packets, FLAC audio frames, ASF Data Object packets) and full-body hashing (outside leading/trailing tags) for container-less streams (MP3, AAC, MPEG-PS, APE, MPC, WV).
- **Add structural validation for the 10 currently unchecked container/image formats:**
  - Still images: PNG (chunk lengths/CRCs/order), JPEG (markers/Exif IFDs), GIF (blocks/trailer), TIFF/DNG (IFD offsets/types), BMP, PCX, Netpbm, SVG.
  - Audible `.aa` (header, 12-entry TOC offsets/sizes, cover chunk).
  - WavPack in RIFF (`wv.riff` currently skips RIFF checks in `ContainerSizes.cs`).
- **Deepen checks on already-validated containers:**
  - **MP4:** Verify exact `stco`/`co64` offset delta (not only `mdat.From <= offset < mdat.To`), reject ISO MP4 accidentally writing QuickTime headerless `meta`, and validate `ilst`/`data` payload widths.
  - **Matroska:** Verify EBML `CRC-32` (`0xBF`) values and `Cues` (`CueClusterPosition` / `CueRelativePosition`) after cluster shifts.
  - **ASF:** Walk sub-objects inside `Header Extension` (`Metadata Object`, `Metadata Library Object`) and add their GUIDs to `TagSignatures.cs`.
  - **Ogg:** Validate Vorbis/Opus/Ogg-FLAC comment packets with `ContainerSizes.VorbisComment(...)` and check granule positions.
  - **AVI / AIFF:** Validate AVI `idx1`/`indx` offsets after `movi` shifts and reject trailing junk after an ID3v2 tag inside an `id3 ` chunk.
  - **ID3v2:** Validate `APIC`/`COMM`/`USLT`/`TXXX`/`WXXX`/`CHAP`/`PRIV` internal layouts and UTF-16 BOMs across non-`T*` text frames.

---

## 3. Tighten Known-Failure Masking & Expand Cross-Check Coverage

- **Tighten broad `Expect` patterns once or before fixing their issues:**
  - `#280.missaved` and `#282` (`SaveAfterSaveContract.cs`): `"the second save, a fresh read"` matches any byte divergence.
  - `#285` (`AudioPropertiesContract.cs`): `"Bitrate: "` matches bitrate collapsing to 0.
  - `#287` (`FieldOrderContract.cs`): masks 27/46 built fixtures (58.7%).
  - `#308` (`ReadBackContract.cs`): masks arbitrary leftover bytes after `Clear` on `m4a.bare`/`wma.bare`.
  - `#269` (`SaveAfterSaveContract.cs`, `SaveSequenceTests.cs`): FLAC `"a fresh read is longer"` has no co-occurring structural signal.
  - `Kit/Golden/*` (`ApeNewTagLayoutTests`, `Mp4ItunesLayoutTests`, `OggFlacPictureLayoutTests`, `WavInfoCharsetTests`): single fixed failure string masks any layout regression on those rows.
- **Fix short-circuiting issues first (`#269`, `#270`, `#280`, `#298`, `#299`):** Clearing these unblocks multi-step `SaveSequence` execution, `FailedSaveContract` post-fault retry verification, and `ReadBackContract` post-`Clear` checks across ~2,230 currently inconclusive rows.
- **Expand `tools/crosscheck/` (`edits.cs` + `CrossCheck.cs`):**
  - Add the dedicated corpus repository and scheduled nightly workflow (running corpus contracts, multi-seed save sequences, fuzzing, external cross-checks, and Stryker mutation areas) in a follow-up PR; enable corpus cross-checking once corpus findings are triaged.
  - Add edits for **pictures/cover art**, **multi-value fields** (`Performers`, `Genres`), **custom fields**, **streamed/in-place path saves**, and **second saves**.
  - Consider rejecting stale duplicate copies alongside updated values (e.g., stale ID3v1 title beside updated ID3v2 title) rather than accepting `values.Any(...)`.
  - Add a `--fail-unused-allowlist` mode (or enforce on built-fixture runs with pinned CI tool versions) so obsolete `allowlist.tsv` entries cannot linger.

---

## 4. Test Suite Structure, SOLID & DRY Cleanups

- **Eliminate `FormatRegistry.Built` order coupling in `KnownFailureRows.cs`:** Replace sequential `place++` rotation in contracts (`AudioPropertiesContract`, `ReadBackContract`, `FailedSaveContract`, `SaveAfterSaveContract`) with a deterministic hash of `(fixture.Name, edit, save)` so inserting or reordering fixtures never forces `KnownFailureRows.cs` (1,142 lines) to be regenerated.
- **De-hardcode `#269` from `KnownFailureAttribute.ExplainsIn`:** Replace the issue-#269-specific `"a fresh read is longer"` / `KnownIssues.Frameless` branch in `KnownFailureAttribute.cs` with a generic `Requires` property (and extract a static `FailureMatcher` so `KnownSequenceFailure` doesn't allocate throwaway `KnownFailureAttribute` instances).
- **Consolidate `Kit/Builders/` conventions:** Unify the mix of `TestBuilders.*.cs` (`TagLibSharp2.Tests`) and standalone `*TestBuilder.cs` across 8 format namespaces, and merge `Mp4TestBuilder.cs` (which duplicates `CreateIlstBox`) into `TestBuilders.Mp4.cs`.
- **Cache compiled patterns in `KnownFailureAttribute.Matches`:** Avoid rebuilding regex strings on every row match across thousands of contract rows.
- **Minor DRY & isolation cleanups:**
  - Unify `TagKey` formatting duplicated between `MemberCapabilityContract.cs` and `ScalingContract.cs`.
  - Consolidate `Kit/EntryAgreement.cs` onto `ReadEntry` (and dispose the returned `IMediaFile` at L57).
  - Move `SaveAgreementContract.Reference` onto `ContractFixture`/`ContractRows`, and make `FormatRegistry.CorpusSkipped` an `IReadOnlyList<string>` backed by the same `Lazy` as `FromCorpus`.
  - Isolate `DocSamples.Run` from mutating process-global `Environment.CurrentDirectory` (e.g., via `KitChild`) so parallel test classes cannot observe a changed working directory.
  - Extract `ToolSupport.CorpusRoots` and `ToolSupport.StringOption` so `edits.cs` doesn't duplicate env-var discovery and CLI parsing; add `try/finally` temp cleanup in `tools/exif/golden.cs`.
  - Consider replacing the wall-clock/CPU complexity tests in `Mp4PreservationTests`, `Mp4SaveLayoutTests`, and `MalformedInputTests` with deterministic step-count assertions (gated behind a dedicated build constant or separate `src/` PR).
  - Optionally split `tools/crosscheck/CrossCheck.cs` (~900 lines) into partial files (`Probes`, `Judge`, `Cli`) if it grows further.
