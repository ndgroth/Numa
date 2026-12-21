"""Prepare the local Studio Foley catalogue. All source recordings are read-only.

Run with Python 3.11+, NumPy and FFmpeg. Book Studio synchronises eligible
recordings into the development database when it becomes available.
"""
import argparse
from datetime import datetime, timezone
from functools import partial
import hashlib
import io
import json
import os
from pathlib import Path
import re
import struct
import subprocess
import tempfile
import wave
import zipfile
import zlib

from foley_segments import split_candidates
from foley_ucs import CATALOGUE, DEFINITIONS, SOLUTION, VERSION, classify, load_config, load_rules

def data_root():
    configured = os.getenv("Numa__Data__Path", "").strip()
    if configured:
        root = ((SOLUTION or Path.cwd()) / configured).resolve()
        if SOLUTION and root.is_relative_to(SOLUTION):
            raise ValueError("The Numa data root must be outside the source tree")
        return root
    if SOLUTION:
        return SOLUTION.parent / "NumaData"
    local = os.getenv("LOCALAPPDATA", "").strip()
    if local:
        return Path(local) / "Numa"
    return Path(os.getenv("XDG_DATA_HOME") or Path.home() / ".local" / "share") / "Numa"


DATA = data_root()
CACHE = (SOLUTION or DATA) / "local" / "foley-cache"
MAX_CLIPS = 20_000
AUDIO_EXTENSIONS = (".wav", ".flac", ".mp3", ".ogg")


def text(value, limit):
    if (not isinstance(value, str) or not value.strip() or len(value.encode("utf-16-le")) > limit*2
            or not value.isprintable()):
        raise ValueError(f"Expected 1 to {limit} printable characters")
    return value


def fingerprint(value):
    if not isinstance(value, str) or not re.fullmatch("[a-f0-9]{64}", value):
        raise ValueError("Expected a lowercase SHA-256 digest")
    return value


def member_name(value):
    if (any(p in ("", ".", "..") for p in text(value, 400).split("/"))
            or ":" in value or "\\" in value):
        raise ValueError(f"Invalid ZIP entry: {value}")
    return value


def annotations(records, *, by_id):
    if not isinstance(records, dict) or len(records) > MAX_CLIPS:
        raise ValueError("Invalid annotation dictionary")
    for key, record in records.items():
        fingerprint(key) if by_id else member_name(key)
        if not isinstance(record, dict) or set(record) - {"title", "keywords", "catId"}:
            raise ValueError("Only title, keywords and catId can be annotated")
        if "title" in record:
            text(record["title"], 300 if by_id else 280)
        if "keywords" in record:
            text(record["keywords"], 200)
        if "catId" in record and text(record["catId"], 32) not in CATALOGUE:
            raise ValueError(f"Unknown UCS identifier for {key}")
    return records


def load_packs():
    """Only trusted, independently checked release digests may grant CC0 access."""
    blocked = load_config(DEFINITIONS / "local-only.json", {"sha256"}).get("sha256")
    if not isinstance(blocked, list) or not blocked:
        raise ValueError("Missing local-only release policy")
    restricted = {fingerprint(item) for item in blocked}
    archives = []
    overrides = {}
    seen_names, seen_hashes = set(), set()
    for path, trusted in ((DEFINITIONS / "packs.json", True),
                          (DATA / "SoundLibrary" / "foley-packs.v1.json", False)):
        if not trusted and not path.exists():
            continue
        config = load_config(path, {"packs", "clips"})
        overrides.update(annotations(config.get("clips", {}), by_id=True))
        packs = config.get("packs", [])
        if not isinstance(packs, list):
            raise ValueError("Expected an array of sound packs")
        for pack in packs:
            if not isinstance(pack, dict) or set(pack) - {"pack", "licence", "archives", "naming", "access", "optional"}:
                raise ValueError("Invalid pack declaration")
            if "optional" in pack and (not trusted or type(pack["optional"]) is not bool):
                raise ValueError("Only installation defaults may be optional")
            label = text(pack.get("pack"), 50)
            licence = text(pack.get("licence"), 120)
            access = pack.get("access", "local")
            naming = pack.get("naming", "plain")
            if access != "local" and not (trusted and access == "cc0" and licence == "CC0"):
                raise ValueError(f"Untrusted sharing grant for {label}")
            if (naming not in ("plain", "numbered", "ucs") or not isinstance(pack.get("archives"), list)
                    or not pack["archives"]):
                raise ValueError(f"Invalid file naming scheme or archives for {label}")
            for item in pack["archives"]:
                if not isinstance(item, dict) or set(item) - {
                        "archive", "sha256", "recordings", "members", "creditsFile", "creditsSha256"}:
                    raise ValueError(f"Invalid archive definition for {label}")
                name = member_name(text(item.get("archive"), 120))
                digest = fingerprint(item.get("sha256"))
                if (not name.lower().endswith((".zip", *AUDIO_EXTENSIONS))
                        or not (DATA / name).resolve().is_relative_to(DATA.resolve())):
                    raise ValueError("Use a ZIP or recording inside the data root")
                if name.lower().endswith(AUDIO_EXTENSIONS) and ("creditsFile" in item or item.get("recordings") != 1):
                    raise ValueError("A loose source must contain one recording and no embedded credits file")
                if name.casefold() in seen_names or digest in seen_hashes:
                    raise ValueError(f"Duplicate archive or fingerprint: {name}")
                seen_names.add(name.casefold())
                seen_hashes.add(digest)
                if access == "cc0" and digest in restricted:
                    raise ValueError("This release must stay local")
                if type(item.get("recordings")) is not int or not 1 <= item["recordings"] <= MAX_CLIPS:
                    raise ValueError(f"Expected audio file count for {name}")
                if "creditsFile" in item or "creditsSha256" in item:
                    member_name(item.get("creditsFile"))
                    fingerprint(item.get("creditsSha256"))
                annotations(item.get("members", {}), by_id=False)
                archives.append(dict(item, pack=label, licence=licence, access=access, naming=naming,
                                     optional=pack.get("optional", False)))
    if not archives or sum(a["recordings"] for a in archives) > MAX_CLIPS:
        raise ValueError("Missing archives or too many recordings")
    return archives, overrides


def available_archives(archives):
    selected = []
    for spec in archives:
        name = spec["archive"]
        if not (DATA / name).is_file():
            if (CACHE / (spec["sha256"] + ".json")).is_file():
                print("Offline source, checking previously converted clips:", name)
            elif spec["optional"]:
                print("Skipping uninstalled default:", name)
                continue
            else:
                raise ValueError(f"Missing registered ZIP and ledger: {name}")
        selected.append(spec)
    if not selected:
        raise ValueError("No sound packs available. Add a registered ZIP to the data root.")
    return selected


def describe(spec, name):
    group, _, filename = name.rpartition("/")
    stem = Path(filename).stem
    parts = stem.split("_")
    subject = " ".join(parts)
    if spec["naming"] == "numbered":
        label = re.sub(r"^\d+_", "", group.rsplit("/", 1)[-1]).replace("_", " ")
        action = re.split(r"_\d+kHz", stem, flags=re.I)[0].replace("_", " ")
        subject = f"{label} {action}"
    elif spec["naming"] == "ucs" and len(parts) > 2 and len(parts[1]) > 5:
        subject = parts[1]
    title = spec.get("members", {}).get(name, {}).get("title", subject.strip()[:280] or filename[:280])
    return title, bool(re.search(r"\bloop\b", " ".join(parts) + " " + title, re.I))


def wave_metadata(data):
    meta = {}
    pos = 12
    while pos + 8 <= len(data):
        tag, size = struct.unpack_from("<4sI", data, pos)
        pos += 8
        if tag in (b"bext", b"iXML"):
            text = data[pos:pos+min(size, 65536)].decode("utf8", "ignore")
            meta[tag.decode()] = text[:256].split("\0")[0].strip() if tag == b"bext" else text
            if tag == b"iXML":
                keywords = re.search(r"<(?:\w+:)?keywords>([^<>]+)</(?:\w+:)?keywords>", text, re.I)
                if keywords:
                    meta["keywords"] = keywords[1].strip()[:1000]
        elif tag == b"fmt ":
            meta["channels"] = struct.unpack_from("<H", data, pos + 2)[0]
        elif tag == b"cue ":
            meta["markers"] = struct.unpack_from("<I", data, pos)[0]
        pos += size + (size & 1)
    return meta


def ffmpeg(data, *args):
    result = subprocess.run(["ffmpeg", "-nostdin", "-v", "error", "-xerror", *args],
                            input=data, capture_output=True, timeout=120)
    if result.returncode:
        raise ValueError(result.stderr.decode(errors="replace")[:500])
    return result.stdout


def pcm_audio(data, channels):
    if data.startswith(b"RIFF") and data[8:12] == b"WAVE" and data[20:22] == b"\x01\x00":
        with wave.open(io.BytesIO(data)) as wav:
            if (wav.getframerate(), wav.getnchannels(), wav.getsampwidth()) == (48000, 2, 2):
                return wav.readframes(min(wav.getnframes(), 48000*901))
    # The 10-channel crowd source has no standard stereo downmix matrix.
    mix = ["-af", "pan=stereo|c0=c0|c1=c1"] if channels > 8 else []
    return ffmpeg(data, "-protocol_whitelist", "pipe", "-i", "pipe:0", "-t", "901", *mix, "-ar", "48000", "-ac", "2", "-f", "s16le", "pipe:1")


def encode(pcm, folder):
    # Seekable output writes gapless metadata so short steps retain their timing.
    with tempfile.TemporaryDirectory(dir=folder) as temp:
        path = Path(temp) / "clip.mp3"
        ffmpeg(pcm, "-f", "s16le", "-ar", "48000", "-ac", "2", "-i", "pipe:0",
               "-c:a", "libmp3lame", "-b:a", "192k", str(path))
        data = path.read_bytes()
        if not 12 <= len(data) <= 24*1024*1024 or not data.startswith(b"ID3"):
            raise ValueError("Invalid playback MP3")
        digest = hashlib.sha256(data).hexdigest()
        path.replace(folder / (digest + ".mp3"))
        return digest


def write_json(path, value):
    encoded = json.dumps(value, ensure_ascii=False, separators=(",", ":"))
    if path.exists() and path.read_text(encoding="utf8") == encoded:
        return
    with tempfile.NamedTemporaryFile("w", dir=path.parent, encoding="utf8", delete=False) as f:
        f.write(encoded)
    Path(f.name).replace(path)


def prepare_member(folder, spec, name, data):
    archive = spec["archive"]
    title, loop = describe(spec, name)
    meta = wave_metadata(data) if name.lower().endswith(".wav") else {}
    pcm = pcm_audio(data, meta.get("channels", 2))
    duration = (len(pcm)+191)//192
    if not 1 <= duration <= 900000 or not pcm.strip(b"\0"):
        raise ValueError(f"Empty or overlong recording: {name}")
    intervals = split_candidates(pcm, name, loop=loop)
    clips = []
    for take, (start, end) in enumerate([(0, duration), *intervals]):
        digest = encode(pcm[start*192:end*192], folder)
        key = f"numa.pack.v1/{archive}/{name}/{start}/{end}"
        clips.append(dict(id=hashlib.sha256(key.encode()).hexdigest(), hash=digest, title=title,
                          pack=spec["pack"], archive=archive, member=name, durationMs=end-start,
                          startMs=start, isTake=take>0, take=take, loop=loop and not take,
                          licence=spec["licence"]))
    return dict(clips=clips, meta=meta)


PROFILE = "mp3-192k-48k-stereo-v1"


def valid_mp3(folder, digest):
    if not re.fullmatch("[0-9a-f]{64}", digest):
        return False
    try:
        with (folder / (digest + ".mp3")).open("rb") as f:
            return hashlib.file_digest(f, "sha256").hexdigest() == digest
    except FileNotFoundError:
        return False


def saved_members(receipt):
    if not receipt.exists():
        return {}
    try:
        data = json.loads(receipt.read_text(encoding="utf8"))
        if data.get("profile") != PROFILE or data.get("sha256") != receipt.stem:
            return {}
        return {r["clips"][0]["member"]: r for r in data["rows"]}
    except (ValueError, KeyError, TypeError, IndexError, AttributeError):
        return {}


def convert_sources(spec, files, folder):
    archive, expected = spec["archive"], spec["sha256"]
    receipt = folder / (expected + ".json")
    saved = saved_members(receipt)
    rows = []
    converted = 0

    if (len(files) != spec["recordings"] or len({name for name, *_ in files}) != len(files)
            or any(size > 1024**3 for _, _, size, _ in files)):
        raise ValueError(f"Invalid source count, size or duplicate member in {archive}")
    for name, crc, size, read in files:
        member_name(name)
        row = saved.get(name)
        if (row and row.get("crc") == crc and row.get("sourceBytes") == size
                and all(c["archive"] == archive and c["member"] == name and valid_mp3(folder, c["hash"])
                        for c in row["clips"])):
            rows.append(row)
            continue
        try:
            row = prepare_member(folder, spec, name, read())
        except Exception:
            print("Failed:", archive, name, flush=True)
            raise
        row.update(crc=crc, sourceBytes=size, convertedUtc=datetime.now(timezone.utc).isoformat())
        rows.append(row)
        converted += 1
        if converted % 10 == 0:
            # Retain earlier valid entries even when repairing a partially damaged pack.
            saved.update((r["clips"][0]["member"], r) for r in rows)
            write_json(receipt, dict(version=1, archive=archive, sha256=expected, profile=PROFILE,
                                     rows=list(saved.values())))
    write_json(receipt, dict(version=1, archive=archive, sha256=expected, profile=PROFILE, rows=rows))
    print(archive, len(rows)-converted, "reused,", converted, "converted", flush=True)
    return converted


def prepare(archives):
    CACHE.mkdir(parents=True, exist_ok=True)
    for spec in archives:
        archive = spec["archive"]
        if not (DATA / archive).is_file() and (CACHE / (spec["sha256"] + ".json")).is_file():
            continue  # catalogue_rows verifies the ledger and all MP3s before committing.
        with (DATA / archive).open("rb") as stream:
            if hashlib.file_digest(stream, "sha256").hexdigest() != spec["sha256"]:
                raise ValueError(f"Unverified release: {archive}")
            if archive.lower().endswith(".zip"):
                with zipfile.ZipFile(stream) as z:
                    # The AppleDouble sidecars in Mac ZIPs are metadata, not media.
                    files = [(f.filename, f.CRC, f.file_size, partial(z.read, f)) for f in z.infolist()
                             if f.filename.lower().endswith(AUDIO_EXTENSIONS)
                             and not (f.filename.startswith("__MACOSX/") and Path(f.filename).name.startswith("._"))]
                    convert_sources(spec, files, CACHE)
            else:
                stream.seek(0)
                crc = 0
                while chunk := stream.read(1024**2):
                    crc = zlib.crc32(chunk, crc)
                size = stream.tell()
                stream.seek(0)
                convert_sources(spec, [(Path(archive).name, crc, size, stream.read)], CACHE)


def source_credits(spec):
    if "creditsFile" not in spec:
        return {}
    source = DATA / spec["archive"]
    cached = CACHE / (spec["creditsSha256"] + ".credits")
    if source.is_file():
        with zipfile.ZipFile(source) as z:
            info = z.getinfo(spec["creditsFile"])
            if info.file_size > 1024**2:
                raise ValueError("Oversized credit document")
            doc = z.read(info)
    elif cached.is_file() and cached.stat().st_size <= 1024**2:
        doc = cached.read_bytes()
    else:
        print("Original credits offline, retaining previous classification if needed:", spec["archive"])
        return {}
    if hashlib.sha256(doc).hexdigest() != spec["creditsSha256"]:
        raise ValueError(f"Credits changed in {spec['archive']}")
    if not cached.exists() and CACHE.is_dir():
        cached.write_bytes(doc)
    return dict(re.findall(r"^(s\d+): (.+)$", doc.decode("utf-8-sig"), re.M))


def add_tags(clip, meta, ucs, edits):
    if "catId" in edits:
        ident = edits["catId"]
        category, subcategory = CATALOGUE[ident]
        clip.update(catId=ident, category=category, subcategory=subcategory, review=False, method="manual")
    else:
        clip.update(catId=ucs["catid"], category=ucs["category"], subcategory=ucs["subcategory"],
                    review=ucs["review"], method=ucs["method"])
    if "title" in edits:
        clip["title"] = edits["title"]
    clip["customKeywords"] = edits.get("keywords", "")
    tags = [clip["catId"], clip["category"], clip["subcategory"], clip["pack"], clip["licence"],
            clip["title"], meta.get("bext", ""), meta.get("keywords", "")]
    # Only explicit editorial annotations can supply a source label. A filename
    # or untrusted BWF/ZIP field containing a colon remains plain search text.
    custom = re.findall(r"(?<![\w-])source:[a-z0-9]+(?:-[a-z0-9]+)*(?![\w-])|[^\W_]+",
                        clip["customKeywords"])
    terms = custom + re.findall(r"[^\W_]+", " ".join(tags))
    clip["keywords"] = " ".join(dict.fromkeys(terms))[:240]


def catalogue_rows(spec, overrides, rules):
    archive, digest = spec["archive"], spec["sha256"]
    credits = source_credits(spec)
    rows = saved_members(CACHE / (digest + ".json"))
    if len(rows) != spec["recordings"] or not set(spec.get("members", {})).issubset(rows):
        raise ValueError(f"Incomplete or missing recording ledger for {archive}")
    for name, row in rows.items():
        member_name(name)
        title, loop = describe(spec, name)
        meta = dict(row["meta"])
        source = re.search(r"_(s\d+)\.wav$", name, re.I)
        credit = credits.get(source[1], "") if source else ""
        meta["description"] = title + " " + credit
        # A collection with flat filenames can use the same rules as a folder.
        ucs = classify(name if "/" in name else f"{spec['pack']}/{name}", meta, rules=rules)
        for saved in row["clips"]:
            clip = saved.copy()
            path = CACHE / (fingerprint(clip["hash"]) + ".mp3")
            if not valid_mp3(CACHE, clip["hash"]):
                raise ValueError(f"Corrupt derivative: {path.name}")
            start, end = clip["startMs"], clip["startMs"] + clip["durationMs"]
            key = f"numa.pack.v1/{archive}/{name}/{start}/{end}"
            if (clip["archive"] != archive or clip["member"] != name
                    or clip["id"] != hashlib.sha256(key.encode()).hexdigest()):
                raise ValueError(f"Unexpected recording identity in {archive}")
            clip.update(pack=spec["pack"], licence=spec["licence"], sourceFingerprint=digest,
                        access=spec["access"], convertedUtc=row["convertedUtc"], audioBytes=path.stat().st_size,
                        sourceBytes=row["sourceBytes"] if not clip["isTake"] else 0, title=title,
                        loop=loop and not clip["isTake"])
            if clip["isTake"]:
                clip["title"] += f' (event {clip["take"]})'
            edits = spec.get("members", {}).get(name, {}).copy()
            edits.pop("title", None)  # member title already applies to the whole family
            edits.update(overrides.get(clip["id"], {}))
            add_tags(clip, meta, ucs, edits)
            yield clip


def classification_rules():
    folders, general = load_rules(DEFINITIONS / "ucs-rules.json")
    additions = DATA / "SoundLibrary" / "ucs-rules.v1.json"
    if additions.exists():
        extra_folders, extra_general = load_rules(additions)
        return extra_folders + folders, extra_general + general
    return folders, general


def index_packs(archives, overrides):
    from collections import Counter

    rules = classification_rules()
    manifest = CACHE / "catalogue.json"
    previous = {}
    if manifest.exists():
        prior = json.loads(manifest.read_text(encoding="utf-8"))
        if prior.get("version") != 1 or not isinstance(prior.get("clips"), list):
            raise ValueError("Invalid previous catalogue")
        previous = {clip["id"]: clip for clip in prior["clips"]}
    results = []
    sizes = Counter()
    for spec in archives:
        for clip in catalogue_rows(spec, overrides, rules):
            prior = previous.get(clip["id"])
            if (prior and prior["catId"] and not clip["catId"] and "creditsFile" in spec
                    and not (DATA / spec["archive"]).is_file() and prior["method"] != "manual"):
                for key in ("catId", "category", "subcategory", "review", "method"):
                    clip[key] = prior[key]
                restored = [clip["catId"], clip["category"], clip["subcategory"]]
                clip["keywords"] = " ".join(dict.fromkeys([*clip["keywords"].split(), *restored]))[:240]
            sizes[clip["pack"]] += clip["audioBytes"]
            results.append(clip)
            if len(results) > MAX_CLIPS:
                raise ValueError("Catalogue exceeds the Book Studio clip limit")
    ids = {c["id"] for c in results}
    missing = previous.keys() - ids
    if missing:
        names = sorted({previous[ident]["archive"] for ident in missing})
        raise ValueError(f"Retaining previous catalogue. Restore missing recordings from {names}")
    if not set(overrides).issubset(ids):
        raise ValueError("Annotation references an unknown recording")
    if len(ids) != len(results):
        raise ValueError("Duplicate recording identifiers")
    originals = [c for c in results if not c["isTake"]]
    print("Source classification:", Counter(c["method"] for c in originals))
    print("Review:", sum(c["review"] for c in originals), "Missing:", sum(not c["catId"] for c in originals))
    print("Sources:", len(originals), "including events:", len(results), "MP3 bytes:", sizes)
    value = dict(version=1, ucsVersion=VERSION, clips=results)
    if len(json.dumps(value, ensure_ascii=False, separators=(",", ":")).encode()) > 16 * 1024**2:
        raise ValueError("Catalogue exceeds the Book Studio manifest size limit")
    write_json(manifest, value)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--reindex", action="store_true", help="Refresh metadata from existing playback copies")
    options = parser.parse_args()
    archives, overrides = load_packs()
    archives = available_archives(archives)
    if not options.reindex:
        prepare(archives)
    index_packs(archives, overrides)
