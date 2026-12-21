# PostgreSQL storage by reading length

## Reproduce the measurement

Start the dedicated local Numa development database and run from the Numa directory. Choose a new JSON filename for each trial.

```powershell
dotnet run -c Release --project tests/Numa.Checks -- --storage-benchmark ../NumaData/local/playtests/storage-trial.json
```

[StorageBenchmark](../tests/Numa.Checks/Performance/StorageBenchmark.cs) resolves the local project marker and uses the development database only. It never uses a deployment connection string. A unique owner and reading IDs isolate the trial. Cleanup deletes each temporary reading in a `finally` block and checks that no readings remain for the test owner. An eight-minute limit and Ctrl+C stop further measurements after the current operation.

[Incremental saves](incremental-saves.md) now use this baseline for comparison. The updated command also records actual append costs and separates current snapshots from sealed history.

## 13 December 2026 measurements before incremental saves

The offline reader played the source paths of three books and a separate 2,048-turn reading that repeatedly waited one minute in the opening of Gold Rush. This produced 2,601 turns in total. The reader built complete journals using an in-memory store. Nine snapshots went to the normal PostgreSQL reading store for one warm-up insert and reload each, followed by 20 timed updates and reloads at each checkpoint. All 180 timed writes and 180 timed reads passed the revision, identity, journal length and final outcome checks. No provider calls were made.

| Reading | Turns | JSON bytes | Database column bytes | Write median / p95 (ms) | Read median / p95 (ms) |
| --- | ---: | ---: | ---: | ---: | ---: |
| Gold Rush 1.10.3 | 152 | 502,617 | 116,428 | 29.66 / 46.43 | 13.49 / 22.83 |
| Tom Sawyer 1.3.0 | 36 | 522,269 | 248,586 | 45.21 / 73.61 | 19.14 / 44.29 |
| War and Peace 1.3.0 | 365 | 4,279,084 | 1,985,338 | 139.49 / 168.03 | 37.44 / 52.71 |
| Repeated wait | 1 | 3,142 | 2,025 | 1.72 / 1.88 | 1.54 / 1.83 |
| Repeated wait | 16 | 18,161 | 2,958 | 2.37 / 3.05 | 1.93 / 2.54 |
| Repeated wait | 128 | 130,524 | 7,390 | 4.92 / 6.20 | 3.09 / 3.87 |
| Repeated wait | 512 | 516,736 | 22,386 | 14.92 / 17.76 | 7.41 / 9.91 |
| Repeated wait | 1,024 | 1,031,820 | 42,476 | 25.32 / 33.45 | 11.41 / 15.04 |
| Repeated wait | 2,048 | 2,062,983 | 81,932 | 55.41 / 84.06 | 22.55 / 44.61 |

The raw development report is under `../NumaData/local/playtests/2026-12-13/readiness/storage.json`. Serialized size comes from `numa.reading.save.size` and measures the UTF-8 bytes sent by the store. Database column size uses `pg_column_size(save_json)`, which can reflect compression. It excludes other columns, indexes, old row versions and write-ahead logs. Timings cover the store's connection, validation, serialization or deserialization and database work. The p95 is the 19th fastest of 20 measurements.

## What to watch

The 365-turn novel produces a larger snapshot than the 2,048 repeated short actions. Measure payload size alongside turn count, especially when passages or accumulated character memories are long. The measurements above used whole-journal writes. The updated store appends completed moments and rewrites only the current head in long readings.

These measurements cover warmed single-reader storage on a development machine. Production concurrency, cold starts, network latency, generation and browser rendering require separate measurement. The repeatable wait route compresses unusually well and provides a lower-detail comparison.
