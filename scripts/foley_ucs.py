"""Offline Universal Category System lookup and reviewable sound classification.

ucs-v8.2.1.csv contains just the public-domain Category, SubCategory and CatID
columns of the UCS English list (https://universalcategorysystem.com/), from
https://github.com/jmrsound/ucs-tools/blob/main/src/ucs_tools/data/ucs_v8.2.1.csv
Git blob a47fdb858f8906fcbe2c599cf68cf78dd4d3a758.
"""
import csv
import json
from pathlib import Path
import re


VERSION = "8.2.1"
with Path(__file__).with_name(f"ucs-v{VERSION}.csv").open(encoding="utf-8", newline="") as stream:
    CATALOGUE = {row["CatID"]: (row["Category"], row["SubCategory"])
                 for row in csv.DictReader(stream)}
_CANONICAL = {catid.casefold(): catid for catid in CATALOGUE}


APPLICATION = Path(__file__).resolve().parents[1]
SOLUTION = next((p for p in (APPLICATION, *APPLICATION.parents) if (p / "Numa.slnx").is_file()), None)
DEFINITIONS = SOLUTION / "src" / "Numa.Foley" / "Data" if SOLUTION else APPLICATION / "SoundData"


def _unique_pairs(pairs):
    data = {}
    for key, value in pairs:
        if key in data:
            raise ValueError(f"Duplicate key {key!r}")
        data[key] = value
    return data


def load_config(path, allowed):
    if path.stat().st_size > 8 * 1024 * 1024:
        raise ValueError(f"Configuration too large: {path}")
    data = json.loads(path.read_text(encoding="utf-8-sig"), object_pairs_hook=_unique_pairs)
    if (not isinstance(data, dict) or type(data.get("version")) is not int or data["version"] != 1
            or set(data) - {"version", *allowed}):
        raise ValueError(f"Invalid or unsupported configuration: {path}")
    return data


def _match(terms):
    # Literal phrases or a single trailing prefix wildcard. Never evaluate
    # external expressions as regex syntax.
    if not isinstance(terms, list) or not 1 <= len(terms) <= 64:
        raise ValueError("Expected a list of UCS search phrases")
    choices = []
    for phrase in terms:
        if not isinstance(phrase, str) or not re.fullmatch(r"[a-z][a-z ]{0,79}\*?", phrase):
            raise ValueError(f"Invalid UCS phrase: {phrase!r}")
        choices.append(re.escape(phrase.rstrip("*")) + ("[a-z]*" if phrase.endswith("*") else ""))
    return re.compile(r"\b(?:" + "|".join(choices) + r")\b")


def _rules(entries, *, folder=False):
    if not isinstance(entries, list) or len(entries) > 1024:
        raise ValueError("Invalid UCS mapping")
    for index, rule in enumerate(entries):
        if (not isinstance(rule, dict) or set(rule) != {"catId", "keywords"}
                or not isinstance(rule["catId"], str) or rule["catId"] not in CATALOGUE):
            raise ValueError(f"Invalid UCS {VERSION} rule {rule!r}")
        default = folder and index == len(entries)-1 and rule["keywords"] == []
        yield rule["catId"], None if default else _match(rule["keywords"])


def load_rules(path):
    data = load_config(path, {"ucsVersion", "folders", "general"})
    if (data.get("ucsVersion") != VERSION or not isinstance(data.get("folders"), list)
            or len(data["folders"]) > 256):
        raise ValueError(f"Expected UCS {VERSION} folder rules")
    folders = []
    for entry in data["folders"]:
        if not isinstance(entry, dict) or set(entry) != {"match", "rules"}:
            raise ValueError("Expected folder match and rules")
        folders.append((_match(entry["match"]), list(_rules(entry["rules"], folder=True))))
    return folders, list(_rules(data.get("general")))


_DEFAULT_RULES = load_rules(DEFINITIONS / "ucs-rules.json")


def _words(text):
    return re.sub(r"[^a-z]+", " ", text.casefold()).strip()


def _result(catid, method, review):
    category, subcategory = CATALOGUE.get(catid, ("", ""))
    return dict(catid=catid, category=category, subcategory=subcategory,
                method=method, review=review, version=VERSION)


def classify(name: str, metadata: dict | None = None, *, rules=_DEFAULT_RULES) -> dict:
    """Prefer explicit metadata, then a UCS prefix, then flag proposals for review."""
    folder, _, filename = name.replace("\\", "/").rpartition("/")
    fields = {k.casefold(): v for k, v in (metadata or {}).items() if isinstance(v, str)}
    raw = fields.get("catid", "").strip()
    if not raw:
        match = re.search(r"<(?:\w+:)?catid>\s*([^<>]+?)\s*</(?:\w+:)?catid>",
                          fields.get("ixml", "")[:100_000], re.I)
        raw = match.group(1).strip() if match else ""
    embedded = _CANONICAL.get(raw.casefold())
    prefix, separator, _ = filename.partition("_")
    filename_id = _CANONICAL.get(prefix.partition("-")[0].casefold()) if separator else None
    # Lowercase words such as "rain_loop" or "test_file" are not UCS declarations.
    if prefix.islower():
        filename_id = None
    if embedded:
        return _result(embedded, "metadata", bool(filename_id and embedded != filename_id))
    if filename_id:
        return _result(filename_id, "filename", bool(raw))

    group = _words(folder.rsplit("/", 1)[-1])
    label = _words(filename.rsplit(".", 1)[0].split("_48kHz")[0])
    description = _words(" ".join(fields.get(k, "").split("\0")[0][:1000]
                                  for k in ("description", "bext", "keywords")))
    folders, general = rules
    for pattern, rules in folders:
        if pattern.search(group):
            for text in (label, description):
                for catid, expression in rules:
                    if expression and expression.search(text):
                        return _result(catid, "collection", True)
            for catid, expression in rules:
                if expression is None:
                    return _result(catid, "collection", True)
    for text in (label, description, group):
        for catid, expression in general:
            if expression.search(text):
                return _result(catid, "keyword", True)
    return _result("", "unclassified", True)
