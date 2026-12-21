# Recovering from interruptions

These four batches cover what happens when the connection drops, another tab changes a reading, a worker stops, or a reader host loses its catalogue connection. They preserve the existing save and edition formats.

## Batch 1 · Shared readings

1. Check a repeated message ID against the original reader, role, scene, channel and trimmed text. Reject conflicting content without revealing the prior line.
2. Reuse the same message ID for an unchanged retry. Clear the draft when the send succeeds or its receipt appears during a refresh.
3. Keep dialogue on the page where the character could speak. Keep group chat across page turns and clear both drafts when the reader or role changes.
4. Offer **Try again** when opening a room fails. For an open invitation or reading, pause commands and fetch the current room again after a connection failure.
5. Cancel a room’s outstanding requests on departure. Ignore older revisions and delayed actions for a different room, reader, seat, seat version, page or phase.

Drafts live in the current visit. Closing the page discards them. Retry matching uses the existing history of the latest 100 lines across both channels. A message that has left that history can no longer be confirmed automatically.

## Batch 2 · Solo saves

6. Recognize an exact retry of the latest committed turn even after bookmarking. A new turn replaces the receipt.
7. Tie a bookmark to the displayed passage. Repeated saves of the same bookmark share a result, and a delayed request cannot mark a later passage.
8. Record a turn recovered by reading back a timed-out write as a replay. The recovery path makes no second provider request.
9. Offer **Check saved passage** when a save is uncertain. This reads the latest state without repeating the action. **Try again** reopens a reading after an initial load failure.
10. Return to the passage when another tab changes the story. Clear obsolete choices and prompts when the viewpoint or turn changes. A bookmark alone preserves the draft.

If a request was meant to create a separate reading, check the bookshelf for that reading before repeating the request.

## Batch 3 · Personal uploads

11. Claim the oldest eligible unlocked upload in one PostgreSQL statement. Workers skip locked rows, active claims and outstanding paid requests.
12. Show when a book is queued, active, waiting for a worker to resume or waiting for an earlier AI request to settle.
13. Report the preparation stage and counters on the existing ten-second worker heartbeat. Only the current claim can update progress. A new claim starts with a clean report.
14. Check the displayed failure revision before a retry can authorize a spending limit. An old tab cannot restart a later failure.
15. Retry a failed list refresh even when the initial list was empty. Keep action errors separate, discard superseded responses and cancel reads when leaving the page.

The existing account migration adds a nullable `worker_progress` column to `numa_reader.personal_uploads`. The stage and counts fit in 120 characters. The reader no longer needs the worker’s local status file to display progress. Shared generation checkpoints still need the [worker storage setup](release-gate.md#personal-upload-workers).

## Batch 4 · Catalogue and session availability

16. Use the same readiness decision for new reader pages, session cookies and the readiness probe. A stale or draining host serves a waiting page with HTTP 503 and a two-second retry interval. Existing circuit transport, media requests and payment callbacks retain their handlers after initialization.
17. Resume startup polling if the host becomes unavailable between the ready response and session creation. Stop pending requests and waits on page exit.
18. Honor cancellation between package checks, during asset validation and before publishing the replacement catalogue. An in-progress synchronous package load finishes before the next cancellation check.
19. Keep a committed submission, review or publication successful if the local refresh fails. The normal poll retries the pending revision. Startup and preview still require a successful refresh.
20. Measure each refresh with `numa.catalog.refreshes` and `numa.catalog.refresh.duration` in milliseconds on the `Numa.Story` meter. The only tag is `outcome`, with values `reloaded`, `unchanged`, `failed` and `cancelled`.

## Verification

Run the checks sequentially from the solution root. The release gate uses the launcher’s dedicated local Numa development database and disposable test records. The browser scripts run in Node with simulated responses.

```powershell
& ./scripts/Test-Isolated.ps1 -Configuration Release -CheckArguments @('--reading-recovery')
node --test tests/browser/reader_pages.mjs tests/browser/reader_startup.mjs
& ./scripts/Test-Release.ps1
```

The focused checks cover interrupted reads, uncertain writes, concurrent tabs, shared decisions and message retries. The [release gate](release-gate.md) adds two-worker upload recovery, catalogue cancellation and replacement, health and startup behavior, and the long reading walkthroughs.
