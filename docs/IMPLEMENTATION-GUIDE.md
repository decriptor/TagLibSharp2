# Implementation Guide

How to take a change from issue to a pull request that passes review in the first or second round.

Reviews here keep finding the same kinds of problem late: a field another reader still shows with the old
value, a sibling entry point the fix did not reach, a crafted file that crashes the process, a guard no test
pins. Reviewers find them with a small set of tools. This guide gives you those tools and tells you when to
run them, so you find these problems before a reviewer does.

The steps are in order. Do not skip one because the change looks small. Small changes are where twins hide.

- [(a) Behaviour survey before code](#a-behaviour-survey-before-code)
- [(b) Reach and twin table](#b-reach-and-twin-table)
- [(c) Library rules](#c-library-rules)
- [(d) Run the kit](#d-run-the-kit)
- [(e) Pre-review](#e-pre-review)
- [(f) Fix rounds](#f-fix-rounds)
- [(g) Sequencing](#g-sequencing)
- [Kit reference](#kit-reference)

The clean-room rules in [CLAUDE.md](../CLAUDE.md) apply throughout. Run other implementations only as black
boxes and compare their output. Never read their source. That includes TagLib#, ffmpeg, mutagen, TagLib,
mkvtoolnix and MP4v2.

## (a) Behaviour survey before code

Find out what real files hold and what real readers show before you decide what the library should do.

1. **Make sample files with each common writer** for the fields you touch. Name every writer you used.
   - All formats: ffmpeg (`-metadata`, `-f lavfi -i sine=...`), mutagen, exiftool.
   - MP4/M4A/MOV: also Apple tools (Music, `afconvert`, AVFoundation exports) and MP4Box.
   - Matroska: also mkvmerge/mkvpropedit.
   - MP3/ID3: also eyeD3, Mp3tag or Picard, and iTunes for iTunes-specific frames.
   - FLAC/Vorbis/Opus: also `metaflac`, `vorbiscomment` and `opustags`.
   - ASF/WMA: also Windows Media Player and Windows Explorer.

   Keep generated files in your scratch directory. Never commit media.
2. **Record what each reader shows** for every field you touch, before and after an edit. Use ffprobe,
   exiftool, mutagen, mediainfo, TagLib# (run as a black box) and AVFoundation on macOS.
   `tools/compare/readers.sh` prints the first four side by side.
3. **Decide each cell from the specification, with a citation.** The other readers can be wrong. When they
   disagree with the specification, follow the specification and say so. When the specification is silent,
   follow the majority of readers and say that too.
4. **Put the table in the PR as a design note:**

   | field | writer | on disk | ffprobe | exiftool | mutagen | mediainfo | TagLib# | we read | we write | spec |
   |-------|--------|---------|---------|----------|---------|-----------|---------|---------|----------|------|
   | title | ffmpeg 8 | `©nam` + keys `com.apple.quicktime.title` | new | new | new | new | new | keys item | both | QTFF "Metadata" |

## (b) Reach and twin table

Most late findings are the untested twin of something already fixed. Before you write code, list every
place the changed rule reaches. Fill in the last two columns as you go.

| site | how it is reached | fixed / not applicable (why) | pinning test |
|------|-------------------|------------------------------|--------------|
| `Mp4File.Read (ReadOnlySpan<byte>)` | span, sync | fixed | `Read_X_Y` |
| `Mp4File.Read (Stream, ...)` (windowed) | stream, sync | fixed | `ReadStream_X_Y` |
| `MediaFile.ReadAsync (path)` | path, async | fixed | ... |

Every table must cover:

- **Entry points.** Span, stream and path. Sync and async. `ReadFromFile`/`ReadFromFileAsync`. The windowed
  stream reader, which is a separate code path from the span reader. `MediaFile` detection, the extension
  fallback in `DetectFormat`, and the `OpenDetected` and `ReadFromData` dispatch. A detection change must not
  take another format's files. Run the whole suite and the grid over the corpus to check this.
- **Sibling formats.** Every format that stores the same structure or field. ID3v2 lives in MP3, WAV, AIFF,
  DSF, DFF, MPEG-PS, raw AAC and AVI. APEv2 lives in raw AAC, Monkey's Audio, WavPack and Musepack (MP3 does
  not read it, and MPEG-PS keeps one unread). Vorbis comments live in FLAC, Ogg Vorbis, Opus and Ogg
  FLAC. EBML and ISO boxes nest the same way everywhere.
- **Every write path, each with its expected outcome** (rule 7 below):
  - A setter or `""` changes only that mapped field. Null clears that field.
  - `Clear()` and assigning null (`file.Id3v2Tag = null`, `file.Tag = null`) remove all tag metadata,
    mapped and unmapped, from every tag block the view covers, except the reasoned exceptions in rule 7.
  - `CopyTo` (into itself, through a view, and into every other tag type) and assigning a whole tag
    (`file.Tag = ...`) replace the mapped fields and keep the target's unmapped items. An assigned tag can
    also bring its own unmapped items, which replace the target's items of the same type.
- **Views.** `CombinedTag` and the per-format unified views (FLAC, MP3, AIFF and others) that forward tag
  members. A member added to `Tag` must be forwarded by every view.
- **Render and parse.** Whatever parse accepts, render must write back. Whatever render writes, parse must
  read back. Check both directions for every value shape: empty, absent, multi-value, longest, widest
  encoding.

**Tests are matrix or property tests over the table**, not one more ordering per review round. Use
`[DynamicData]` over {entry point} × {format} × {edit}, or over {message} × {arrival order}, so the next
row you add is tested without a new test method. See `NestingDepthTests` and `DepthCaseTests` for the
pattern.

## (c) Library rules

Every change keeps all of these rules. Reviewers check each one. Each rule below comes with an example of
how it was broken before.

1. **No recursion on depth the file controls.** Walk only the element or box paths the specification
   defines, and bound any nesting.
   *Past example:* a Matroska save walked the Cues recursively. A crafted 90 KB file crashed the process
   with a stack overflow on a title edit. Later, a cover save reached the same walker by a new path. The
   depth row in `DepthCases` exists so the next path is caught by a test, not a review.
2. **Every parse has a memory and work bound proportional to the bytes present.** Detection and
   `IsValidFormat` never copy the input. Pin bounds with an allocation or operation count
   (`Bounds`, `CountingStream`), never with wall-clock time.
   *Past examples:* a 43 KB MP4 made a chapter save allocate 1.9 GB, because one range was stored for each
   zero-length extent. Span detection copied the whole input when an AAC start and a trailing tag were both
   present. A 2-second time limit sat just under a quadratic cost and passed on fast machines.
3. **Malformed input returns a failure result.** It never throws or crashes out of Read, Parse, Detect or
   Save.
   *Past example:* a check lost its lower bound, and an MPEG stream shorter than 128 bytes made the span
   read throw. Both `Hostile.EveryTruncation` and `tools/fuzz` find this kind of bug in seconds.
4. **After a set or a clear, every reader shows the new value.** No stale duplicate copy survives anywhere
   in the file. Check ffprobe, exiftool, mutagen, TagLib#, mediainfo, and AVFoundation where it applies.
   *Past example:* an MP4 set wrote the iTunes atom but left the QuickTime `keys` item that ffmpeg had
   written for the same field. mutagen showed the new title and ffprobe showed the old one.
5. **Writing back the value read changes nothing, and null clears.** Where a no-op save was byte-identical
   before the change, it stays byte-identical.
   *Past example:* writing `Artist` back unchanged to an ID3v2 tag dropped every name after the first. An
   unchanged write-back of an ASF property deleted the copy that Windows reads from the Metadata Library.
6. **On an edit other than a clear, a value the caller did not change keeps its bytes and its meaning.**
   A clear or a null assignment is not "unchanged": rule 7 governs it.
   *Past example:* an AVI INFO save rewrote untouched non-UTF-8 text as UTF-8 of its Latin-1 misreading, and
   dropped the file's `CSET`.
7. **`Clear()` and assigning null remove all tag metadata, mapped and unmapped.** That includes unknown
   atoms and frames, QuickTime keys, store and account IDs, GPS, make and model, and gapless and encoder
   info. Gapless info goes even though playback then includes the priming and padding. Assigning a whole tag
   and `CopyTo` are different: they replace the mapped fields and keep the target's unmapped items.
   This is the documented contract: `Tag.Clear` "Clears all tag data, resetting to an empty state"
   (`src/TagLibSharp2/Core/Tag.cs`), `CombinedTag` clears every underlying tag, and
   [NEW-FORMAT-CHECKLIST.md](NEW-FORMAT-CHECKLIST.md) says "Test Clear() removes all metadata".
   Only these exceptions have a reason, and a new exception needs one too:
   - **Audible `.aa`:** `AudibleTag.Clear` keeps the identifiers (`product_id`, `title_id`), the licensing
     and DRM keys, and unknown keys: "Identifiers, licensing and DRM keys, and unknown keys stay, so the
     audio can still be decrypted" (the `AudibleTag.Clear` remarks).
   - **Matroska attachments that are not images** (fonts, booklets and any other file) are kept, all of
     them. They are content that travels with the file, not tag metadata. Image attachments (cover art) are
     removed.
   - **Fields the format requires** are kept: the Vorbis comment vendor string, which the header must
     carry (Xiph Vorbis comment, "vendor_length / vendor_string"), and Matroska's mandatory `MuxingApp`
     and `WritingApp` (RFC 9559).
   - **Segments a decoder or colour management needs, or that carry the file's structure**, are kept: in
     still images, JPEG APP0 JFIF/JFXX, APP2 ICC_PROFILE, APP2 MPF (the multi-picture index; its offsets and
     sizes are rewritten, and Clear cleans every image it lists), APP2 ISO 21496-1 (gain map), APP14 Adobe
     (colour transform), the gain-map XMP properties an HDR decoder needs (Ultra HDR `hdrgm` and the
     `Container`/`Item` directory with only the item values the formats enumerate, Apple `apdi` and `HDRGainMap` version and headroom, motion-photo `Camera` flags, each with the value shape its format defines, written into a new packet; nothing of the original packet is copied.) and, for a version-65536 Apple gain map, a new Exif holding only Apple maker-note tags 33 and 48 (the headroom ImageIO and libultrahdr compute from them; decode parameters, no personal data; when an Exif repeats a pointer, a MakerNote or a tag, the values kept are the ones ImageIO applies (`AppleHeadroom.Keep`); nothing else of the Exif is kept, so it is a minimal carrier that omits Exif's mandatory format tags and `exiftool -validate` warns, while every tested reader reads it), and the APP11 JPEG
     XT decoding boxes named in public sources (`ftyp`, `TONE`, `RTRF`, `LTRF`, `LCHK`, `SPEC`, `RESI`); PNG critical chunks and the decode/colour chunks (tRNS, gAMA, cHRM, sRGB, iCCP, cICP, mDCV, cLLI,
     sBIT, bKGD, hIST, pHYs, sPLT, the APNG chunks, oFFs, pCAL, sCAL, sTER); GIF graphic control and plain text
     extensions, NETSCAPE2.0/ANIMEXTS1.0 looping and ICCRGBG1012. Everything else goes, including C2PA
     manifests (PNG caBX, JPEG APP11 JUMBF), which any edit invalidates, every other APP11 box (`xml `,
     `uuid`, `json`, `Exif` and unknown ones carry metadata), and unknown APPn, chunks and extensions.
   - **Chapters** are file structure, not tag metadata. A tag `Clear()` keeps them in Matroska and in MP4
     (checked on main: ffprobe lists the same chapters after a Clear and a save). Use the chapter API to
     remove them.

   Known gaps on main are follow-up bugs, not precedent. Do not copy them:
   - Audible `Clear()` keeps `user_alias`, an account name.

   *Past example:* an MP4 `Clear()` kept the unmapped `apID` atom, so a "cleaned" file still carried the
   buyer's e-mail address.
8. **An empty EBML element means its default value** (RFC 8794 §6.1: "If an Empty Element has a default
   value declared, then the EBML Reader MUST interpret the value of the Empty Element as the default
   value"). It does not mean the file is malformed. ISO BMFF has no such rule: a box shorter than its syntax
   is malformed.
   *Past example:* an empty `CueRefCluster` made every save that moved the Cues fail.
9. **Every refusal returns its own error message.** A later generic error must not mask it.
   *Past example:* a save refused an unknown-size Tracks with the message for a duplicate Tracks, so the
   caller looked for the wrong cause.

Four further rules come up in nearly every review:

- **Every format and every fix joins the contract suite.** The format contracts in
  `tests/TagLibSharp2.Tests/Kit/Contracts/` hold each property once and run it on every format: a no-edit
  save writes the same bytes on every entry point; a save after a save writes what a fresh read writes; every
  value set reads back through this library, through every tag a format writes; each tag holds the members its
  line in `MemberCapabilityContract` says; `Clear()` leaves nothing to read back; a failed save leaves the files
  and the object as they were; and a read or save is not quadratic in a count the file controls. A new format
  adds its fixtures to `FormatRegistry` (one for each tag variant it reads and writes), declares its capabilities
  in `MemberCapabilityContract`, and registers each built fixture in `tools/crosscheck/fixtures.txt` after a
  local cross-check run: the entry points and stored tags are found on its type. A fix adds the fixture, or the `Edit`, that reaches
  the bug, so the contract would have caught it, and removes the `[KnownFailure]` entry its issue had. When a
  contract finds a bug outside your change, file it and mark the rows `[KnownFailure (issue, ...) { Expect = ... }]`,
  where `Expect` is what the failure says, so the entry cannot hide a second bug in the same rows; never narrow the
  contract to make it pass. Every save of a built fixture must succeed.
  On a built fixture the read-back contract's cleared step asks more than the object's own report: every cleared
  member reports nothing, and no sample text is in the saved bytes. A corpus file may already hold any text, so
  its rows make neither check.
  *Past example:* a picture set on an ID3v2.3 tag did not read back through this library (#255) for a year,
  because no test wrote every value through every tag version and read it back. The read-back contract finds
  it in every carrier at once.
- **Harnesses live in the repository.** A check run more than once, such as a random sequence, a parity or
  chain comparison, or a fuzz loop, goes in the Kit or `tools/` with a fixed seed, so it can run in PR CI or
  locally over a corpus. A harness left in a scratch directory is lost with it.
  *Past example:* the random same-object-versus-fresh-read harness that found #238, #251, #252, #257 and #259
  ran only from reviewers' scratch directories; a 4,500-file fuzz set was lost the same way. It is now
  `SaveSequence`.
- **Every guard you add turns a test red when you revert it.** Revert each guard by itself and run its
  tests. `tools/mutation.sh` (`dotnet stryker` on the changed files) does this mechanically.
- **The PR body is true at the head.** Test counts, commands, pinning-test names and claims such as "every
  reader shows" or "byte-identical" must match the code you push.

## (d) Run the kit

Run all seven of these before you open the PR, and again before you push any fix. Paste the short results
into the PR body. Commands are in [Kit reference](#kit-reference).

0. **Contracts.** `dotnet test --filter TestCategory=Contract`, then again with `TAGLIBSHARP2_TEST_CORPUS` set.
   A failure names the fixture, the entry point and the edits. `kit-seq` runs the random save sequences on
   any files you have (see [Kit reference](#kit-reference)).

1. **Before/after grid.** Run `tools/compare/grid.cs` over the corpus at the base and at the head, then diff
   the outputs. Every changed line must be one the PR intends. A line that should change but does not means
   the fix is incomplete.
2. **Fuzz.** Run `Hostile.EveryTruncation` and `Hostile.ByteFlips` in tests over every new or changed parse
   path, on both span and stream entry points. Run `tools/fuzz/fuzz.cs` over real files as well.
3. **Depth.** Run `NestingDepthTests`. If the change adds or touches a structure that nests, add a
   `DepthCase` first.
4. **Allocation bounds.** Use `Bounds.AssertAllocatesAtMost` or `Bounds.AssertLinearAllocation` on a large
   synthetic input for each new loop over file-controlled counts. Use `CountingStream` to pin how much a
   stream path reads.
5. **Reader comparison.** After every save path you changed, run `tools/compare/readers.sh` on the saved
   file. Also run `ffmpeg -v error -i out -f null -` where the file is decodable. Check that payload bytes are
   unchanged.
6. **Mutation testing.** Run `tools/mutation.sh`, which is Stryker.NET in diff mode, the equivalent of
   `dotnet stryker --since:origin/main` (see [tools/README.md](../tools/README.md#mutation-testing)).
   Every surviving mutant in your diff needs a test, or a sentence in the PR explaining why it is
   equivalent.

Then run the gates that CI runs:

- `dotnet build -c Release`, with 0 warnings on all four target frameworks.
- `dotnet test -c Release`, on net8.0 and net10.0.
- `dotnet format --verify-no-changes`.
- `dotnet pack -c Release`.
- `dotnet list package --vulnerable --include-transitive`.
- The env-gated integration tests, with their `TAGLIBSHARP2_TEST_*` variables set to real files.

## (e) Pre-review

Before you open the PR, have your diff reviewed independently at the checklist level a reviewer works at.
Use a colleague, or an agent given the diff and this guide but not your conclusions. The reviewer:

- checks each field the change reads or writes against the specification text, with citations;
- runs the change on real samples and compares the output with the black-box readers;
- runs the before/after grid on base and head, and over the whole corpus for detection;
- fuzzes the new parse paths and checks every length, count and offset against the bytes present;
- sweeps for twins using your twin table, and looks for rows that are missing from it;
- reverts a handful of your guards one at a time, where a revert that stays green is a finding;
- runs the gates, and checks every claim in the PR body against the head.

Fix what the review finds before you open the PR. A finding you decline needs evidence in the PR: a
specification quote or a command and its output.

## (f) Fix rounds

A fix is new code, so steps (b) to (e) apply to it in full.

- Write a twin table for the fix, covering every caller of the rule you changed and not just the line the
  finding cites.
- For each finding, name the pinning test. It must fail at the old head and pass at the new one. Run it both
  ways before you push.
- Re-run the kit on the new code. Many round-3+ findings were introduced by the round-2 fix.
- Re-run the previous round's grid at base, old head and new head. Every changed answer is either one a
  finding asked for or a regression.
- Update the PR body so it is true again.

## (g) Sequencing

- **Shared contracts land first.** A change to a contract other PRs build on goes in its own PR, ahead of
  them. Examples are a `Tag` member, a view's forwarding rule, a detection precedence or a shared parser.
- **PRs stay independent.** Do not fold one PR into another to get it reviewed. Stack only when the
  dependency is real, and say so in both PR bodies.
- **Re-run the kit whenever main moves.** Rebase, then run the gates, the grid and the depth tests again. A
  merge to main can turn a sibling's twin into your bug. One example was a new view type that did not
  forward a member your PR added.

## Kit reference

### Test helpers (`tests/TagLibSharp2.Tests/Kit/`)

| helper | use |
|--------|-----|
| `Bounds.AllocatedBytes (action)` | Bytes allocated on this thread while `action` runs. Synchronous code only. |
| `Bounds.AssertAllocatesAtMost (limit, action)` | Fails with the count when a parse allocates past a bound. |
| `Bounds.AssertLinearAllocation (build, run, n)` | Measures n, 2n and 4n, and fails when the second increment is more than 3× the first (linear work is 2×). This catches quadratic copies even behind a fixed cost. |
| `Bounds.LeastAllocated (action)` | The least bytes `action` allocates after one warm-up, so a single noisy run does not set the bound. |
| `Bounds.LeastAllocatedOutsidePools (action)` | `LeastAllocated` less the arrays the shared byte and char array pools allocate for the action's rents, so the count does not depend on what those pools hold. It does not see a rented buffer, so bound `Bounds.RentedBytes` beside it. For code that rents large buffers, in a test marked `[DoNotParallelize]`. |
| `Bounds.RentedBytes (action)` | The bytes of every array the action rents from the shared byte and char array pools, whether the pool held it or not. A save that rents a buffer the size of its payload fails a bound on this. In a test marked `[DoNotParallelize]`. |
| `Bytes.Count (data, needle)` | How many times a byte sequence occurs in `data`, including overlaps. |
| `CountingStream` | Counts bytes read, reads and seeks, to pin that a stream path reads only what it needs. |
| `Hostile.EveryTruncation (valid, read)` | Runs every prefix through `read`, then reports how many threw and the first lengths. |
| `Hostile.ByteFlips (valid, read)` | Changes each byte to 0x00 and 0xFF and XORs it with 0x01 and 0x80, reporting the offset and value of each throw. `values:` sets the replacement values. |
| `Nesting.EbmlChain`, `IsoBoxChain`, `RiffListChain`, `Id3v2ChapterChain`, `Id3v2TocChain` | Builds a 100,000-level structure in one pass, using the widest size field each format allows. |
| `FormatRegistry` | The contracts' inputs: a fixture built in code for every `MediaFormat` and tag variant (`mp3.v23`, `wav.info`, `flac.bare`), and every corpus file. `FormatRegistry.Copy (name)` gives other tests the same bytes. |
| `ReadEntry`, `SaveEntry` | Every read (path, async path, stream, async stream, non-seekable stream, data, and the format's own path and async path) and every save (over the source, to its path, to another path, from the bytes), found on a format's type by signature. Four of the reads have a SkipPictures variant: path, async path, stream and data. The non-seekable stream, the async stream and the format's own reads have none. Every save has a sync and an async entry except the save to another path, which is sync only. |
| `TagVariant`, `Edit` | Every tag a file can be written through (the view, each stored tag, a new one, ID3v2 at v2.3 and v2.4), and every edit a caller makes, including a stored tag removed or replaced. `Edit.RandomMember` draws a member and value from a seed. |
| `SaveAgreementContract`, `SaveAfterSaveContract`, `ReadBackContract` (with `Clear_LeavesNothingToReadBack`), `MemberCapabilityContract`, `AudioPropertiesContract`, `FieldOrderContract`, `FailedSaveContract`, `ScalingContract` | The contracts, each data-driven over the registry. `FormatRegistryTests` pins which save entries each format has. |
| `[ContractTestMethod]` + `[KnownFailure (issue, patterns) { Expect = ... }]` | A row that fails for a filed issue, as `Expect` says, is inconclusive and names it; a row that fails otherwise stays failed; once it passes it fails, so the fix removes the entry. Patterns take `*` and `\|`. Every built row an entry matches must fail: where patterns would also match passing rows, the entry names its rows in a list in `KnownFailureRows` (`Listed = ...`). A corpus row may pass. Kit tests check that every entry names an issue and an `Expect`, matches a built row, and lists only rows its method runs. |
| `SaveSequence` / `SaveSequenceTests` | The random-sequence harness: one object edited and saved again and again on random entries, each save compared with a fresh read. A seed repeats a sequence. `TAGLIBSHARP2_SEQUENCE_SEEDS` sets the seeds per corpus file. |
| `FaultInjectingFileSystem` | Fails the nth file operation (open, read, write, move, delete, stream read or write) with an `IOException`, and counts them. |
| `RandomIdentifiers.MaskNew` | Masks identifiers a save draws at random (a Matroska `FileUID`) that no input held, so two saves of one edit compare. |
| `NonSeekableStream` | A stream that reads once and cannot seek. |
| `ContainerSizes` | Checks a file against its own container and tag framing fields (RIFF and RF64, FORM, FRM8, DSF, FLAC metadata blocks, ASF objects, Ogg page CRCs and lacing, MP4 boxes, EBML elements, ID3v2, APEv2, ID3v1), read from the specifications. Every built fixture, and every Kit builder called with its defaults, must pass, so a builder cannot hand the contracts a broken input; a builder malformed by design is listed with its reason. |
| `Builders/` (`TestBuilders.*`, `Mp4TestBuilder`, `AsfTestBuilder`, `ImageTestBuilder`, ...) | One builder for each format structure (an ID3v2 frame, an Ogg page, a RIFF chunk, an MP4 box, an APE item, ...), on the primitives in `Nesting` and `Syncsafe`. A test composes them into its fixture and never encodes a structure itself: a missing variant is a parameter on the builder. |
| `Docs/DocSamples` (in `tests/TagLibSharp2.Tests/Docs/`) | Compiles every C# block in `README.md` and `docs/*.md`; a `<!-- doc-test: compile\|run\|fragment\|fails\|skip reason -->` comment before a block sets how it is tested. |
| `DepthCases` / `NestingDepthTests` | Every structure a file can nest, read and edited and saved in a child process on a 1 MiB stack with a 1 GiB heap. A stack overflow fails one test and does not abort the run. A case passes when nothing crashes or throws, and a save that succeeds reads back with the edit. A bounded refusal (a failure result) also passes. |

Run the random save sequences on real files, printing each failing sequence with its seed and steps:

```bash
dotnet build -c Release tests/TagLibSharp2.Tests
dotnet exec tests/TagLibSharp2.Tests/bin/Release/net10.0/TagLibSharp2.Tests.dll kit-seq 20 16 ~/samples
```

Add a nesting structure in three steps:

1. Add a `DepthCase` with a builder.
2. Check that `DepthCaseTests` reads a shallow copy of it.
3. Run `NestingDepthTests`.

If the case fails on main, add its name and the reason to `KnownOverflows`. That entry skips the row until
the fix lands. When the fix lands, delete the entry.

### Tools (`tools/`)

See [tools/README.md](../tools/README.md) for options and example output.

```bash
# Before/after: build the grid at the base and at the head, then diff.
git worktree add --detach ../base origin/main
dotnet run tools/compare/grid.cs -- --lib ../base > base.tsv   # files from TAGLIBSHARP2_TEST_CORPUS
dotnet run tools/compare/grid.cs --              > head.tsv
diff -a base.tsv head.tsv

# What other readers see after a save.
tools/compare/readers.sh saved.m4a

# Truncation and byte-flip fuzz over real files: span, stream and a no-op save.
dotnet run tools/fuzz/fuzz.cs -- --cuts 400 --flips 400 path/to/samples

# External cross-check: save edits and verify with ffprobe, exiftool, mediainfo, ffmpeg and flac.
dotnet build -c Release tests/TagLibSharp2.Tests
dotnet run tools/crosscheck/edits.cs -- --out /tmp/cc --fixtures tests/TagLibSharp2.Tests/bin/Release/net10.0/TagLibSharp2.Tests.dll
dotnet run tools/crosscheck/check.cs -- /tmp/cc

# Mutation testing of the library files changed since main (Stryker.NET diff mode).
# Stryker's own --since sees no changes in a git worktree; the script takes them from git diff.
tools/mutation.sh origin/main
```

A full mutation run of the library is too slow for CI, and the diff-mode run takes tens of minutes even for a
one-file diff (see [tools/README.md](../tools/README.md#mutation-testing)). Run `tools/mutation.sh` locally on
changed files or targeted areas with `--test-case-filter`.
