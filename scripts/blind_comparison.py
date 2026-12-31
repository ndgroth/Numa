"""Prepare and score the paired continuation study. See docs/blind-comparison.md."""

import argparse
import hashlib
import json
import random
import secrets
import sys
import uuid
from pathlib import Path

VERSION = 1
LANGUAGES = ("en", "fr")
SPEAKERS, PER_SPEAKER, READERS = 4, 8, 32
PAIRS = SPEAKERS * PER_SPEAKER
DRAWS = 4000
SCALES = ("voice", "continuity", "dialogue")
TEMPLATE = Path(__file__).resolve().parents[1] / "tests/Numa.Checks/Playtests/Pilot/Review.html"


def review_template():
    css = Path(__file__).resolve().parents[1] / "src/Numa.Web/wwwroot/numa.css"
    return TEMPLATE.read_text(encoding="utf-8").replace("/*numa*/", css.read_text(encoding="utf-8"))




def require(condition, message):
    if not condition:
        raise ValueError(message)


def unique_fields(fields):
    data = dict(fields)
    require(len(data) == len(fields), "Duplicate JSON property.")
    return data


def read(path, limit=256_000):
    require(path.stat().st_size <= limit, "Oversized input.")
    data = json.loads(path.read_bytes(), object_pairs_hook=unique_fields)
    require(isinstance(data, dict), "Expected a JSON object.")
    return data


def text(value):
    return isinstance(value, str) and 0 < len(value.strip()) <= 5000


def digest(source):
    return hashlib.sha256(json.dumps(source, sort_keys=True).encode()).hexdigest()


def inventory(source):
    require(source.get("version") == VERSION and source.get("heldOut") is True
            and text(source.get("authorization")) and type(source.get("synthetic")) is bool,
            "Specify version, held-out status, authorization reference and synthetic status.")
    rows = source.get("samples")
    require(isinstance(rows, list) and 0 < len(rows) <= 5000, "Missing or oversized sample ledger.")
    ids, contexts = set(), set()
    groups = {lang: {} for lang in LANGUAGES}
    counts = {lang: dict(eligible=0, attempted=0, accepted=0, fallback=0, errors=0) for lang in LANGUAGES}
    for row in rows:
        require(isinstance(row, dict) and all(text(row.get(k)) for k in ("id", "speaker", "language", "status"))
                and row["id"] not in ids, "Missing or repeated sample identifier or metadata.")
        ids.add(row["id"])
        lang, status = row["language"], row["status"]
        require(lang in LANGUAGES and status in ("unattempted", "fallback", "accepted"), "Unknown language or status.")
        n = counts[lang]
        n["eligible"] += 1
        n["attempted"] += status != "unattempted"
        n["fallback"] += status == "fallback"
        if status != "accepted":
            require("generated" not in row, "Only accepted samples can supply generated prose.")
            continue
        require(all(text(row.get(k)) for k in ("context", "action", "human", "generated"))
                and row["human"].strip() != row["generated"].strip(), "Missing or identical continuations.")
        context = (lang, " ".join(row["context"].split()).casefold())
        require(context not in contexts, "Repeated passage in the same language.")
        contexts.add(context)
        require(all(type(row.get(k)) is bool for k in ("factsCorrect", "viewpointCorrect")),
                "Each accepted sample needs a factual and viewpoint audit.")
        n["errors"] += not (row["factsCorrect"] and row["viewpointCorrect"])
        n["accepted"] += 1
        groups[lang].setdefault(row["speaker"], []).append(row)
    for n in counts.values():
        n["acceptanceRate"] = n["accepted"] / n["attempted"] if n["attempted"] else None
    ready = (groups["en"].keys() == groups["fr"].keys() and len(groups["en"]) == SPEAKERS
             and all(len(items) >= PER_SPEAKER for speakers in groups.values() for items in speakers.values())
             and not any(n["errors"] for n in counts.values()))
    return groups, counts, ready


def assignments(groups, seed):
    """Keep the secret randomization seed and answer keys out of participant files."""
    rng = random.Random(seed)
    for lang, speakers in groups.items():
        samples = [row for speaker in sorted(speakers) for row in rng.sample(speakers[speaker], PER_SPEAKER)]
        # Complementary allocations balance A/B within each speaker and each passage.
        allocations = []
        for _ in range(READERS // 2):
            sides = []
            for _ in range(SPEAKERS):
                block = [0, 1] * (PER_SPEAKER // 2)
                rng.shuffle(block)
                sides.extend(block)
            allocations.extend((sides, [1 - x for x in sides]))
        rng.shuffle(allocations)
        for sides in allocations:
            public = {"pack": rng.randbytes(16).hex(), "items": []}
            answers = {}
            for index in rng.sample(range(PAIRS), PAIRS):
                row = samples[index]
                code = rng.randbytes(16).hex()
                pair = [row["human"], row["generated"]]
                if sides[index]:
                    pair.reverse()
                public["items"].append(dict(id=code, language=lang, context=row["context"],
                                            action=row["action"], pair=pair))
                answers[code] = (index, sides[index])
            yield lang, public, answers


def prepare(source, groups, output):
    key = dict(version=VERSION, digest=digest(source), seed=secrets.token_hex(32))
    template = review_template()
    require(template.count("/*CARDS*/") == 1, "Missing rating template.")
    output.mkdir()
    (output / "private-key.json").write_text(json.dumps(key), encoding="utf-8")
    forms = output / "forms"
    forms.mkdir()
    for lang, public, _ in assignments(groups, key["seed"]):
        data = json.dumps(public).replace("<", "\\u003c")
        page = template.replace("/*CARDS*/", data)
        (forms / f'{lang}-{public["pack"]}.html').write_text(page, encoding="utf-8")


def decode(form, answers):
    rows = form.get("answers")
    require(isinstance(rows, list) and len(rows) == PAIRS, "Incomplete response.")
    result = [None] * PAIRS
    for row in rows:
        require(isinstance(row, dict) and row.get("id") in answers and row.get("origin") in ("A", "B"),
                "Unknown item or missing origin choice.")
        i, human = answers[row["id"]]
        ratings = row.get("ratings")
        require(result[i] is None and isinstance(ratings, list) and len(ratings) == 2 and
                all(isinstance(r, dict) and set(r) == set(SCALES) and
                    all(type(v) is int and 1 <= v <= 5 for v in r.values()) for r in ratings),
                "Repeated item or invalid scores.")
        result[i] = [int(row["origin"] == "AB"[human])] + [
            ratings[1 - human][k] - ratings[human][k] for k in SCALES]
    return result


def intervals(matrix):
    # Each cell holds one forced choice and three paired differences. In a draw
    # every sampled reader rates the same resampled set of passages.
    rng = random.Random(230)
    metrics = ("originAccuracy", *SCALES)
    draws = [[] for _ in metrics]
    size = READERS * PAIRS
    for _ in range(DRAWS):
        cols = [start + rng.randrange(PER_SPEAKER) for start in range(0, PAIRS, PER_SPEAKER)
                for _ in range(PER_SPEAKER)]
        rows = rng.choices(matrix, k=READERS)
        for distribution, values in zip(draws, zip(*(r[i] for r in rows for i in cols))):
            distribution.append(sum(values) / size)
    estimates = zip(*(cell for row in matrix for cell in row))
    result = {}
    for name, cells, distribution in zip(metrics, estimates, draws):
        distribution.sort()
        lo, hi = distribution[DRAWS // 40 - 1], distribution[-DRAWS // 40]
        result[name] = dict(mean=sum(cells) / size, ci95=[lo, hi],
                            passed=(lo > .4 and hi < .6) if name == "originAccuracy" else lo > -.3)
    return result


def score(source, groups, output, replies):
    key = read(output / "private-key.json")
    require(key.get("version") == VERSION and key.get("digest") == digest(source), "Study ledger changed.")
    packs = {public["pack"]: (lang, answers) for lang, public, answers in assignments(groups, key["seed"])}
    files = sorted(replies.glob("*.json"))
    require(len(files) == len(packs), f"Need all {len(packs)} independent responses.")
    raters = set()
    matrices = {lang: [] for lang in LANGUAGES}
    for file in files:
        form = read(file)
        who = uuid.UUID(form["rater"])
        require(who.int and who not in raters and form.get("pack") in packs, "Duplicate or unknown pack or rater.")
        raters.add(who)
        lang, answers = packs.pop(form["pack"])
        matrices[lang].append(decode(form, answers))
    return {lang: intervals(matrix) for lang, matrix in matrices.items()}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="command", required=True)
    for name in ("prepare", "score"):
        command = commands.add_parser(name)
        command.add_argument("ledger", type=Path)
        command.add_argument("output", type=Path)
    command.add_argument("replies", type=Path)
    command.add_argument("--independent", action="store_true", help="Confirm distinct, independent human readers")
    args = parser.parse_args()
    source = read(args.ledger, 16_000_000)
    groups, counts, ready = inventory(source)
    report = dict(version=VERSION, ledgerDigest=digest(source), synthetic=source["synthetic"], counts=counts,
                  readersPerLanguage=READERS, pairsPerLanguage=PAIRS, status="insufficient or failed audit")
    if ready and args.command == "prepare":
        prepare(source, groups, args.output)
        report["status"] = "awaiting readers"
    elif ready:
        results = score(source, groups, args.output, args.replies)
        report["results"] = results
        passed = all(test["passed"] for group in results.values() for test in group.values())
        report["status"] = ("descriptive only" if source["synthetic"] or not args.independent else
                            "passed" if passed else "not established")
    print(json.dumps(report, indent=2))
    return 0 if report["status"] in ("awaiting readers", "passed") else 1


if __name__ == "__main__":
    try:
        sys.exit(main())
    except (ValueError, KeyError, TypeError, AttributeError, OSError) as exc:
        sys.exit(f"Invalid study input: {exc}")
