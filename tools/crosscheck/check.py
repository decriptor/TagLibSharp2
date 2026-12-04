#!/usr/bin/env python3
# Copyright (c) 2025-2026 Stephen Shaw and contributors
# Licensed under the MIT License. See LICENSE file in the project root for full license information.
"""
The read half of the external cross-check: runs ffprobe, exiftool, mediainfo, ffmpeg and flac, as black boxes, over
the outputs tools/crosscheck/edits.cs wrote, and fails on a disagreement that allowlist.tsv does not list.

    python3 -I tools/crosscheck/check.py <out dir from edits.cs> [--allowlist FILE] [--jobs N]

Checks, on each saved output:
  field    ffprobe, exiftool and mediainfo each read the title, artist, album and track the edit set (or, after a
           clear, read none of them). A tool "agrees" when ANY copy it reports matches, so an ID3v1 copy beside an
           ID3v2 one does not hide a wrong ID3v2 value, and a stale copy after a clear is still a failure.
  warning  `exiftool -validate -warning` reports no warning (or error) the unedited input did not already have.
  audio    `ffmpeg -map 0:a -f hash` of the output equals the input's (an edit must not change the audio).
  flac     `flac -t` passes on an output that begins "fLaC", where it passed on the input.
  unread   a tool that read the input must still read the output.

A tool that reports none of the four fields of an input or of any edit of it (ffprobe on a DFF file) is "blind" to that
input: its fields are not judged there. Each blind (input, tool) pair is a finding, `<id>|-|<tool>|blind|-`, that fails
unless allowlist.tsv declares it with a reason, so a tool seeing nothing of a file the library wrote is never decided
silently. Likewise a save that throws or is refused is a finding, `<id>|<edit>|save|threw|-` or `...|save|refused|-`,
that fails unless allowlisted (a refusal that is by design). When every reader is blind to an input, `<id>|-|reader|none`
fails unless allowlisted, so an input that no tool can cross-check is never silent. A tool that reads some fields of an
input and not others is judged field by field.

A check that already fails on the unedited input is "inherited", reported but not a failure: the library did not
introduce it. A tool that is not installed is skipped with a note, except that the nightly job installs all of them.

Each finding has a key, `<input id>|<edit>|<check>|<field or message>`. allowlist.tsv holds one `fnmatch` pattern per
line, a tab, and the reason it is accepted (a library issue number, or why the tool cannot be expected to agree).
Only the standard library is used.
"""
import concurrent.futures
import fnmatch
import json
import os
import re
import shutil
import subprocess
import sys
import unicodedata

HERE = os.path.dirname(os.path.abspath(__file__))
IGNORED_GROUPS = {"ExifTool", "System", "File", "Composite"}
TAILS = {
    "title": {"Title"},
    "artist": {"Artist", "Author"},
    "album": {"Album", "AlbumTitle"},
    "track": {"Track", "TrackNumber", "PartNumber"},
}
FFPROBE_KEYS = {"title": {"title"}, "artist": {"artist", "author"}, "album": {"album"}, "track": {"track"}}
MEDIAINFO_KEYS = {"title": {"Title"}, "artist": {"Performer", "Album_Performer"}, "album": {"Album"}, "track": {"Track_Position"}}


def run(argv, timeout=120):
    try:
        done = subprocess.run(argv, stdin=subprocess.DEVNULL, capture_output=True, timeout=timeout)
        return done.returncode, done.stdout.decode("utf-8", "replace"), done.stderr.decode("utf-8", "replace")
    except subprocess.TimeoutExpired:
        return 124, "", "timeout"


def norm(value):
    return unicodedata.normalize("NFC", str(value)).strip()


def number(value):
    found = re.match(r"\s*0*(\d+)", str(value))
    return found.group(1) if found else None


def values_ffprobe(path):
    """{field: [values]} or None when ffprobe cannot read the file."""
    code, out, _ = run(["ffprobe", "-v", "error", "-show_entries", "format_tags:stream_tags", "-of", "json", path])
    if code != 0:
        return None
    try:
        data = json.loads(out)
    except ValueError:
        return None
    tags = dict(data.get("format", {}).get("tags", {}))
    for stream in data.get("streams", []):
        tags.update({k: v for k, v in stream.get("tags", {}).items() if any(k.lower() in names for names in FFPROBE_KEYS.values())})
    found = {field: [] for field in TAILS}
    for key, value in tags.items():
        for field, wanted in FFPROBE_KEYS.items():
            if key.lower() in wanted:
                found[field].append(str(value))
    return found


def exiftool_json(path):
    code, out, _ = run(["exiftool", "-j", "-a", "-G1", "-Warning", "-Error", "-Validate", "-all", path])
    try:
        return json.loads(out)[0]
    except (ValueError, IndexError):
        return None


def values_exiftool(info):
    if info is None or "ExifTool:Error" in info or "ExifTool:Warning" in info and "File:FileType" not in info and len(info) < 4:
        return None
    found = {field: [] for field in TAILS}
    for key, value in info.items():
        group, _, tail = key.rpartition(":")
        if group.split(":")[0] in IGNORED_GROUPS:
            continue
        for field, tails in TAILS.items():
            if tail in tails:
                found[field] += [str(v) for v in (value if isinstance(value, list) else [value])]
    return found


def values_mediainfo(path):
    code, out, _ = run(["mediainfo", "--Output=JSON", path])
    try:
        tracks = json.loads(out)["media"]["track"]
    except (ValueError, KeyError, TypeError):
        return None
    general = [t for t in tracks if t.get("@type") == "General"]
    if not general or "Format" not in general[0]:
        return None
    found = {field: [] for field in TAILS}
    for field, keys in MEDIAINFO_KEYS.items():
        for key in keys:
            if key in general[0]:
                found[field].append(str(general[0][key]))
    return found


def exiftool_problems(info):
    if info is None:
        return []
    problems = []
    for key, value in info.items():
        if key.rpartition(":")[2] in ("Warning", "Error"):
            problems += [f"{key.rpartition(':')[2]}: {v}" for v in (value if isinstance(value, list) else [value])]
    return problems


def audio_hash(path):
    code, out, err = run(["ffmpeg", "-nostdin", "-v", "error", "-i", path, "-map", "0:a", "-f", "hash", "-"])
    return out.strip() if code == 0 and out.strip().startswith("SHA256=") else None


def flac_ok(path):
    return run(["flac", "-t", "-s", path])[0] == 0


def is_flac(path):
    with open(path, "rb") as stream:
        return stream.read(4) == b"fLaC"


def field_findings(tool, field, expected, observed):
    """The kind and detail of a disagreement, or None."""
    values = [norm(v) for v in observed]
    if expected is None:
        stale = [v for v in values if v and (number(v) not in (None, "0") if field == "track" else True)]
        return ("stale", f"expected none, read {stale}") if stale else None
    if field == "track":
        match = any(number(v) == expected for v in values)
    else:
        match = any(v == norm(expected) for v in values)
    if match:
        return None
    return ("missing", "read nothing") if not values else ("wrong", f"expected {expected!r}, read {values}")


def observe(entry, tools):
    """What each tool reads from one entry's input and saved output."""
    inp, out = entry["input"], entry["output"]
    seen = {"entry": entry, "values": {}, "exif_problems": ([], []), "audio": (None, None), "flac": None}
    exif_in, exif_out = (exiftool_json(inp), exiftool_json(out)) if "exiftool" in tools else (None, None)
    if "exiftool" in tools:
        seen["values"]["exiftool"] = (values_exiftool(exif_in), values_exiftool(exif_out))
        seen["exif_problems"] = (exiftool_problems(exif_in), exiftool_problems(exif_out))
    if "ffprobe" in tools:
        seen["values"]["ffprobe"] = (values_ffprobe(inp), values_ffprobe(out))
    if "mediainfo" in tools:
        seen["values"]["mediainfo"] = (values_mediainfo(inp), values_mediainfo(out))
    if "ffmpeg" in tools:
        before = audio_hash(inp)
        seen["audio"] = (before, audio_hash(out) if before is not None else None)
    if "flac" in tools and is_flac(out) and is_flac(inp):
        seen["flac"] = (flac_ok(inp), flac_ok(out))
    return seen


def blind_tools(observed):
    """{(input id, tool)} of tools that read none of the four fields from the input or any saved output of that input."""
    sighted = set()
    every = set()
    for seen in observed:
        ident = seen["entry"]["id"]
        for tool, pair in seen["values"].items():
            every.add((ident, tool))
            if any(values and any(values[field] for field in values) for values in pair):
                sighted.add((ident, tool))
    return every - sighted


def judge(seen, blind):
    """The (key, detail) problems of one observed entry."""
    problems = []
    entry = seen["entry"]
    ident = f"{entry['id']}|{entry['edit']}"
    for tool, (before, after) in seen["values"].items():
        if before is None:
            continue  # the tool does not read this format at all
        if after is None:
            problems.append((f"{ident}|{tool}|unread|-", "the tool read the input but not the saved file"))
            continue
        if (entry["id"], tool) in blind:
            continue  # the tool reports none of these fields for any file of this extension
        for field, expected in entry["expect"].items():
            found = field_findings(tool, field, expected, after[field])
            if found:
                problems.append((f"{ident}|{tool}|{found[0]}|{field}", found[1]))

    inherited = set(seen["exif_problems"][0])
    for message in seen["exif_problems"][1]:
        if message not in inherited:
            problems.append((f"{ident}|exiftool|warning|{message}", message))

    before, after = seen["audio"]
    if before is not None:
        if after is None:
            problems.append((f"{ident}|ffmpeg|audio|unreadable", "ffmpeg decodes the input's audio but not the saved file's"))
        elif after != before:
            problems.append((f"{ident}|ffmpeg|audio|changed", f"audio hash {before} became {after}"))

    if seen["flac"] == (True, False):
        problems.append((f"{ident}|flac|test|failed", "flac -t passes on the input and fails on the saved file"))
    return problems, blind


def load_allowlist(path):
    entries = []
    with open(path, encoding="utf-8") as stream:
        for number_, line in enumerate(stream, 1):
            line = line.rstrip("\n")
            if not line.strip() or line.startswith("#"):
                continue
            pattern, _, reason = line.partition("\t")
            if not reason.strip():
                sys.exit(f"{path}:{number_}: an allowlist entry needs a tab and a reason")
            entries.append([pattern, reason.strip(), 0])
    return entries


def main(argv):
    args = argv[1:]
    allowlist = os.path.join(HERE, "allowlist.tsv")
    jobs = 4
    if "--allowlist" in args:
        at = args.index("--allowlist")
        allowlist = args[at + 1]
        del args[at:at + 2]
    if "--jobs" in args:
        at = args.index("--jobs")
        jobs = int(args[at + 1])
        del args[at:at + 2]
    if len(args) != 1:
        sys.exit(__doc__)
    manifest = json.load(open(os.path.join(args[0], "manifest.json"), encoding="utf-8"))

    tools = {t for t in ("ffprobe", "exiftool", "mediainfo", "ffmpeg", "flac") if shutil.which(t)}
    for tool in sorted({"ffprobe", "exiftool", "mediainfo", "ffmpeg", "flac"} - tools):
        print(f"# not installed, skipped: {tool}")
    for tool, args_ in (("ffmpeg", ["-version"]), ("exiftool", ["-ver"]), ("mediainfo", ["--Version"]), ("flac", ["--version"])):
        if tool in tools:
            print(f"# {tool}: {run([tool] + args_)[1].splitlines()[0]}")

    rows = [e for e in manifest if e.get("status") == "ok"]
    skipped = len(manifest) - len(rows)
    unsaved = []
    for e in manifest:
        status = e.get("status", "")
        for prefix, kind in (("save threw", "threw"), ("save refused", "refused")):
            if status.startswith(prefix):
                unsaved.append((f"{e['id']}|{e['edit']}|save|{kind}|-", status))
    entries = load_allowlist(allowlist)
    failures, allowed = [], []
    pending = list(unsaved)
    with concurrent.futures.ThreadPoolExecutor(max_workers=jobs) as pool:
        observed = list(pool.map(lambda e: observe(e, tools), rows))
    blind = blind_tools(observed)
    for ident, tool in sorted(blind):
        print(f"# {tool} reports none of the fields of {ident}, or of any edit of it: fields not judged")
        pending.append((f"{ident}|-|{tool}|blind|-", f"{tool} reports none of the fields of this file or of any edit of it"))
    # A fixture no installed reader can see a field of is not cross-checked at all: say so, so it cannot pass silently.
    readers = {tool for tool in ("ffprobe", "exiftool", "mediainfo") if tool in tools}
    for ident in sorted({seen["entry"]["id"] for seen in observed}):
        if readers and all((ident, tool) in blind for tool in readers):
            key = f"{ident}|-|reader|none"
            hit = next((e for e in entries if fnmatch.fnmatchcase(key, e[0])), None)
            if hit:
                hit[2] += 1
                allowed.append((key, "no reader reports a field", hit[1]))
            else:
                failures.append((key, "no installed reader reports any field of this file or of its edits"))
    for key, detail in pending:
        hit = next((e for e in entries if fnmatch.fnmatchcase(key, e[0])), None)
        if hit:
            hit[2] += 1
            allowed.append((key, detail, hit[1]))
        else:
            failures.append((key, detail))
    for seen in observed:
        for key, detail in judge(seen, blind)[0]:
            hit = next((e for e in entries if fnmatch.fnmatchcase(key, e[0])), None)
            if hit:
                hit[2] += 1
                allowed.append((key, detail, hit[1]))
            else:
                failures.append((key, detail))

    for key, detail, reason in allowed:
        print(f"ALLOWED\t{key}\t{detail}\t{reason}")
    for key, detail in failures:
        print(f"FAIL\t{key}\t{detail}")
    for pattern, reason, hits in entries:
        if not hits:
            print(f"# allowlist entry matched nothing: {pattern}")
    audio = sum(1 for seen in observed if seen["audio"][0] is not None)
    flacs = sum(1 for seen in observed if seen["flac"] is not None)
    print(f"# audio hashes compared: {audio}; flac -t run on {flacs} outputs")
    print(f"checked={len(rows)} not-saved={skipped} allowed={len(allowed)} failures={len(failures)}")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
