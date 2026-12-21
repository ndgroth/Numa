# Upgrading an existing edition

Run from the Numa directory. Choose a new numeric edition greater than the original. This command works offline and creates a separate reader package. It does not publish to the database.

```powershell
dotnet run -c Release --project src/Numa.Author -- upgrade ../NumaData/books/gold-rush/2.5.6 2.5.7
dotnet run -c Release --project src/Numa.Author -- validate ../NumaData/local/edition-upgrades/gold-rush/2.5.5
dotnet run -c Release --project src/Numa.Author -- replay ../NumaData/local/edition-upgrades/gold-rush/2.5.5 source ../NumaData/local/edition-upgrades/gold-rush/2.5.5/authoring/upgrade-playtest.json
```

Repeating an upgrade requires a fresh edition number. Registration and publication remain separate editorial decisions. Publishing or importing the new edition permanently removes earlier editions of that title and their personal and shared readings, including journals and notes. Reimporting the identical current package preserves current readings.

## What changes

The [upgrader](../src/Numa.BookProcessing/Editions/EditionUpgrade.cs) reads the original book, world guide and world modules through the package validator. It preserves the authored passages, action IDs, outcomes, routes, scenario choices and catalogue restrictions. Referenced public images get independent byte-for-byte copies with SHA-256 verification. Unreferenced artwork, drafts, manuscript files and private authoring folders stay at the source. Linked volumes require coordinated reciprocal edition references and cannot be upgraded in isolation.

The [local analysis](../src/Numa.BookProcessing/Editions/UpgradeAnalysis.cs) prepares format 12 data from the published text.

- Matching named speakers can acquire anchored dialogue spans. Existing assignments take precedence. A decision boundary interrupts attribution.
- Literal sound effects and background cues can be added where the edition has no prepared passage cues. Authored silence is preserved. The reader still checks that the original evidence is visible.
- Repeated locations can receive a consistent instrumental motif. These directions are proposals. The visible passage and conditions still shape delivery.
- Older books with no style declarations receive neutral directions to follow the local text. Legacy incidental-object permissions are recorded explicitly.

A format upgrade does not establish missing facts about physical limits, identities, motives, knowledge or later events. Those require specific evidence and review. A catalogue sample keeps the text it supplied.

## Reviewing the candidate

The `authoring/upgrade.json` report lists source and candidate digests, public image hashes and the file, scene and field for each addition. Speech and sound offsets count UTF-16 units from the beginning of that scene’s original passage. Use those anchors to review inferred assignments. The report contains identifiers and offsets without copying the prose.

The [rule review](../src/Numa.BookProcessing/Editions/EditionRuleReview.cs) saves `authoring/upgrade-rules.json` separately. It checks each scene for English and French expressions suggesting conditions, exceptions or thresholds, taking existing situation, location, transfer and rule citations into account. Each candidate points to the exact passage and UTF-16 range. A match can be figurative, hypothetical, already covered by a different passage, or part of dialogue. Review the surrounding text before proposing a rule. The report retains up to 32 references per scene and 4,096 per book, with an explicit omission count. To inspect an existing package independently, use `dotnet run -c Release --project src/Numa.Author -- review-rules ../NumaData/books/gold-rush/2.5.6 ../NumaData/local/playtests/rule-review.json` with a fresh report filename.

Both packages undergo the same offline Studio playtests. An altered route, receipt, status, comparison or failed test aborts staging. Skips are reported separately. The candidate's `authoring/upgrade-playtest.json` can be used with the normal replay command. An existing output directory is never overwritten.

## 13 December 2026 run

The latest eight local packages were processed as separate 2.0.0 candidates. Each passed validation and each matched path was replayed from the saved report.

| Source | New speaker spans | New sound cues | Scenes with a new motif | Matching paths | Commands replayed |
| --- | ---: | ---: | ---: | ---: | ---: |
| Gold Rush 1.10.3 | 0 | 0 | 138 | 17 | 345 |
| The Last Beacon 1.1.0 | 0 | 0 | 3 | 13 | 47 |
| Tom Sawyer 1.3.0 | 192 | 1 | 27 | 15 | 194 |
| War and Peace 1.3.0 | 2,025 | 24 | 109 | 13 | 545 |
| Four one-scene catalogue samples | 0 | 0 | 0 | 8 | 0 |
| **Total** | **2,217** | **25** | **277** | **66** | **1,131** |

The four samples opened immediately at their endings. The counts measure preparation and replay. No human voice or music review was performed. [Upgrade checks](../tests/Numa.Checks/BookProcessing/Publication/UpgradeChecks.cs) verify that a reading opened before a new edition still resolves to its original digest and can take the same next action after reload.

The editorial scan found 1,025 passage references for review, including 7 in Gold Rush, 2 in The Last Beacon, 148 in Tom Sawyer and 868 in War and Peace. No references were omitted. These are possible clues. They did not alter the actions available to readers.
