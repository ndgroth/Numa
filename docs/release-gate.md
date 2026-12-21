# Release compatibility

Run the gate from the Numa workspace with the dedicated local Numa development database running.

```powershell
& ./scripts/Test-Release.ps1
```

The script builds the solution in Release with warnings as errors and checks the latest Gold Rush and War and Peace editions in the development library. It opens an older saved edition after a newer edition is published, rehearses restoration of a disposable PostgreSQL reading and its complete journal, and verifies a single simulated provider charge and its replay. It also checks assembly dependencies, proxy trust, readiness, shared tickets, paid access, concurrent account lockout and settlement, credit reversals and competing upload workers. It profiles the reading queries and runs 16 independent readers with four turns each across two small database pools. See [production readiness](production-readiness.md) for the larger profile, host checks and remaining rollout decisions.

To check the assemblies from an existing Release build, pass its Numa.Checks assembly. Keep it with the dependency assemblies produced by that same build. Use `-Books` to select an external development catalogue and `-Offline` to build using cached packages.

```powershell
& ./scripts/Test-Release.ps1 -ChecksAssembly tests/Numa.Checks/bin/Release/net11.0/Numa.Checks.dll
```

## Deployment and rollback

1. Retain the previous application artifacts and a coordinated database backup before accepting writes from a release that changes storage compatibility. Include the edition tables, readings and sealed journal rows in the same backup.
2. Before deploying upload claims, drain the previous upload workers. Start the new worker after the earlier workers have stopped. If a reader instance should serve requests only, set `Numa__Uploads__WorkerEnabled=false`.
3. Before rolling back, pause uploads and writes. A previous reader that supports storage version 2 can read the existing head and journal. Rehearse its startup and a representative saved reading on a restored copy before switching traffic.
4. For a target that only reads inline saves, restore the coordinated pre-deployment database backup on the recovery instance. Restoring to that snapshot rolls back writes made since the backup. Verify the edition digest, current passage, choices, and journal before routing reader traffic.

The gate rehearses head and journal restoration with disposable rows using the candidate build. The previous binary and the deployment backup are specific to the release being rolled back. [Incremental saves](incremental-saves.md)

## Personal upload workers

The [recovery checks](reading-recovery.md) cover owner-visible progress, expired workers, outstanding AI requests and retrying an earlier failure from another tab. The account migration adds a nullable `worker_progress` field. Existing rows need no backfill.

Each worker claims one queued upload at a time in PostgreSQL. The claim lasts two minutes and renews while preparation is active. Text and artwork credit reservations verify the claim. A replacement waits for any outstanding reservation to settle or expire. Publication locks the upload row and commits the edition and shelf entitlement together. An expired or replaced claim cannot fail or publish an upload.

Configure every worker eligible to recover a project with the same external `Numa__Uploads__Path` when its checkpoints must survive a host change. PostgreSQL retains the source inputs. With only one worker enabled, the reader instances can share PostgreSQL while the designated worker retains its own checkpoint directory. [PostgreSQL setup](postgres.md)

## Profile a reading window

```powershell
& ./scripts/Test-Isolated.ps1 -CheckArguments @('--profile-reading-window')
```

The profile reports connection setup and checks, query and transfer, decoding, and media projection separately. Head bytes are UTF-8 JSON bytes and journal bytes are encoded entry bytes. The byte counts exclude protocol overhead. Use repeated samples on the same database and build to compare changes.

On 17 December 2026, the local Debug profile sampled each operation 24 times with a 208-turn reading. Separating the legacy full read from the bounded query preserved the same rows and payload sizes.

| Read | Journal entries | Journal bytes | Query and transfer before | Query and transfer after |
| --- | ---: | ---: | ---: | ---: |
| Two-moment media | 16 | 8,073 | 9.85 ms | 1.89 ms |
| Sound media | 144 | 63,116 | 8.68 ms | 1.64 ms |
| Full reading | 208 | 86,475 | 1.78 ms | 1.80 ms |

The two-moment read decodes the start of the associated delta block, so it transfers more entries than the two it returns.
