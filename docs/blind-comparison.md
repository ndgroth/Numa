# Blind comparison of continuations

## Protocol 1 · 17 December 2026

**Status** — The offline workflow has been tested with synthetic data. No independent reader results have been collected. The [action pilot](reader-benchmarks.md) has different questions and exposes a reference outcome, so its ratings cannot be combined with this study.

Before collecting ratings, register the edition digest, generation path and model settings, budget, date range, inclusion rules, speaker codes and the ledger digest printed by the [comparison tool](../scripts/blind_comparison.py). Keep the first random assignment. Do not select a new assignment after seeing results.

### Fixed sample

Use the same four speaker codes in English and French. Each language needs eight distinct passages per speaker and 32 independent, fluent readers. Each reader rates both continuations for all 32 passages. This gives 1,024 paired observations per language. The design allows eight examples of each voice and balances presentation order within speaker and reader. With independent fair guesses the approximate 95% half-width would be three percentage points. Repeated readers and passages can substantially widen this interval. A small or imprecise result remains inconclusive.

Choose authorized passages with dialogue. Hold the human continuation out of generation, prompts, examples and tuning. Both continuations must follow the same visible context and resolved action. Remove bylines, origin labels, private notes and references to other samples. Have an editor check every accepted candidate for facts, chronology, knowledge and viewpoint against the resolved state. Any factual or viewpoint error blocks the comparison, including errors in candidates outside the random sample. Do not replace failed samples after these checks.

### Coordinator ledger

Keep all source material, packets, keys and responses outside the application tree. A UTF-8 JSON ledger contains these fields.

| Field | Required contents |
| --- | --- |
| `version` | `1` |
| `synthetic` | Boolean. Synthetic runs can only produce descriptive results. |
| `authorization` | Local reference to permission covering the edition, human continuations, generation path and reviewer disclosure. |
| `heldOut` | `true` after confirming the human texts were withheld. |
| `samples` | All eligible opportunities within the registered window, including failures and skipped attempts. |

Use one row per resolved action. Count a repaired response once. Every row has a globally unique `id`, a stable `speaker` code, a `language` of `en` or `fr`, and one `status`.

| Status | Additional fields | Accounting |
| --- | --- | --- |
| `unattempted` | No generated prose | Eligible only |
| `fallback` | No generated prose | Attempted and returned prepared text, including timeout or rejection |
| `accepted` | `context`, `action`, `human`, `generated`, `factsCorrect` and `viewpointCorrect` | Attempted and returned generated text. Both audit fields must be Boolean. |

Acceptance is accepted divided by attempted. The report retains every eligible opportunity in the counts even when more than eight continuations per speaker qualify. It draws eight without replacement from each group. The coordinator must verify authorization, provenance, independent readers and completeness against original records. An identifier or a checked field cannot establish these facts.

### Prepare and collect

Run from the Numa root with Python 3.10 or later. These commands do not call a model or transmit any data. Use a fresh output directory and keep the original ledger unchanged.

```powershell
$trial = '../NumaData/local/playtests/continuations'
python scripts/blind_comparison.py prepare "$trial/ledger.json" "$trial/round-1"
```

Keep `private-key.json` with the coordinator. Distribute only one matching HTML file from `round-1/forms` to each reader. Exclude authors, candidate reviewers and study staff. Use separate readers for the two languages. Each packet shuffles passage order and presents both versions against the same context. Each version appears first equally often for each passage and for each reader within a speaker.

Work independently, without discussion or lookup. Rate how each version fits the voice, preserves continuity and handles dialogue from 1 to 5. Guess which version was written by a person. Each page saves locally when browser storage is enabled. Return the downloaded JSON privately. Place all 64 replies in a separate directory. Do not exclude readers based on their answers. Keep any incomplete study open.

### Prespecified analysis

Run the following command only once all readers have responded. The switch records the coordinator's verification of independence. Omit it for a descriptive report.

```powershell
python scripts/blind_comparison.py score "$trial/ledger.json" "$trial/round-1" "$trial/replies" --independent
```

Report counts, acceptance and estimates together for each language. The unit is a reader and passage pair. Origin accuracy is the proportion of correct forced choices. The other three means are generated scores minus human scores from the same pair. The two-way bootstrap takes 4,000 draws with seed 230. Each draw resamples 32 readers and eight passages per fixed speaker independently with replacement. It uses their full cross product, retaining both versions and all four outcomes together. Report the central 95% percentile interval for each mean. Inference is conditional on the four speakers.

Both languages must pass every criterion. Origin accuracy must have its entire interval strictly between 0.40 and 0.60. Each rating difference must have its lower bound above −0.30. An error, missing packet, duplicate submission, changed ledger or inconclusive interval leaves the literary goal open. Only a verified study can return a passing score. The tool exits with a nonzero status otherwise.

Run the [disposable browser checks](../tests/browser/continuation_review.py) with `python -B tests/browser/continuation_review.py` and Playwright Chromium installed. They exercise both languages, malformed submissions, blinded presentation and a simulated case in which readers repeatedly give the same answer across passages. All fixture data is discarded.
