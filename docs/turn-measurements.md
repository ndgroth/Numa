# Reader turn measurements

The offline benchmark exercises the reader service, menu generation and a store that serializes each save. It runs the first four decisions as prepared choices with an instrumented provider enabled, then as typed action IDs with that provider disabled. A prepared choice must produce zero calls even when the provider is available. It compares the resulting journal text for every pair. This isolates the work of resolving the same intent through different inputs. It does not measure free-form language interpretation, network delays, PostgreSQL latency or browser rendering.

## Reproduce the comparison

Run from the Numa directory after an x64 Release build. The tiered compilation setting applies to this benchmark process so that short runs spend less time switching compilation tiers.

```powershell
$env:DOTNET_TieredCompilation = '0'
dotnet tests/Numa.Checks/bin/Release/net11.0/Numa.Checks.dll --benchmark books
```

The [benchmark](../tests/Numa.Checks/Performance/TurnBudgetChecks.cs) prints median and 95th percentile durations for the whole turn, resolution, rendering, menu and saving. The save stage includes building the returned view. Each row uses 32 four-turn readings after a warm-up. The table shows the median of three runs on the same development machine on 13 December 2026. All times are milliseconds. The last column gives the largest serialized save after four turns.

| Edition | Input | Median before | Median after | 95th before | 95th after | Bytes |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| Gold Rush 1.10.0 | Prepared | 0.100 | 0.084 | 0.162 | 0.118 | 8,545 |
| Gold Rush 1.10.0 | Typed | 0.157 | 0.102 | 0.204 | 0.138 | 8,580 |
| Tom Sawyer 1.3.0 | Prepared | 0.720 | 0.606 | 1.211 | 0.808 | 76,291 |
| Tom Sawyer 1.3.0 | Typed | 0.901 | 0.655 | 1.399 | 0.859 | 76,378 |
| War and Peace 1.3.0 | Prepared | 0.830 | 0.609 | 1.362 | 0.800 | 56,182 |
| War and Peace 1.3.0 | Typed | 0.900 | 0.602 | 1.378 | 0.845 | 56,269 |

The change reused validated scene, chapter and cast indexes and the current eligible action list for typed matching. Commitment still checks the action against the actual reading. Offline requests, retries, tokens, cost and text mismatches were zero before and after. Serialized sizes were unchanged.

## Budgets and limits

- For these four-turn offline samples, investigate a sustained 95th percentile above 2 ms on this machine. Use repeated runs because compilation and system load affect short timings. The automated checks require identical outcomes, zero provider calls and saves under 1 MiB. Longer readings have separate histories.
- Reopening or retransmitting a committed turn must use zero additional generation calls. The [PostgreSQL replay checks](../tests/Numa.Checks/Application/Journal/TurnReplayChecks.cs) exercise simultaneous retries. The [import recovery checks](../tests/Numa.Checks/BookStudio/Review/StudioRecoveryChecks.cs) and [world import checks](../tests/Numa.Checks/BookProcessing/Import/WorldImportChecks.cs) cover recovery and checkpoint reuse.
- The `Numa.Story` meter counts requests, retries, reported input and output tokens, reported cost, stage timings and PostgreSQL save bytes. A controlled response checks accounting separately. Missing cost data from a provider is unknown. A live cost or latency target needs actual usage under a chosen provider and model.

## Local reading diagnostics

The local launcher records diagnostics in `../NumaData/local/reading-diagnostics/reader.jsonl`. When `Numa__Data__Path` is set, the path is relative to that data directory. At about 24 MiB the journal rolls over to `reader.previous.jsonl`. The report reads both files.

```powershell
python scripts/reading-diagnostics.py
python scripts/reading-diagnostics.py --visits
python scripts/reading-diagnostics.py --visit <visit-id>
```

The browser records controls, opened tools and panels, reading revisions, navigation timings, and faults it can observe. Entries include control names and codes for faults. Typed text, passages, account information, full URLs, and exception messages are excluded. Long routes are measured from successive actions with gaps of at most 25 seconds. They show where a reader reached a tool or panel and support investigation of repeated actions or backtracking.

Server records include turn stages, model attempts, retries, reported token counts and USD cost, settled reader credits, HTTP failures, server warnings, and process samples. Provider usage is counted when returned by the provider. Binary audio, interrupted requests, and responses without usage may leave part of the bill unknown. A host startup following an earlier run without a shutdown record is flagged for review. Browser events are sent in batches, so an abrupt close can lose the final events.
