# Offline playtest review

Open **Book Review → Validation → Virtual readers** after a Studio build. Filter the recorded paths by result, mode or a path, scene or finding. Open a trace to see twelve commands at a time. Failed paths open near the first failure. The comparison filter works independently of the path filters.

The **source** path uses the same chapter navigation as the reader. **Type story actions** types decisions and uses chapter links where navigation requires a click. A run that exercised no typed decision appears as skipped. A completed probe can stop before the book’s ending. The report includes the last scene, story revision and command budget.

## Batch 1 · Follow the actual reading controls

1. Reuse the reader’s recognition of Continue and Rejoin links when planning commands.
2. Recognize chapter links and viewpoint choices when the suggestion menu is empty.
3. Use clicks for required navigation and restrict typed trials to commands the reader can type.
4. Record the position of a guarded action for refusal checks. Keep its private label out of the report.
5. Record a source path failure when the planner runs out of supported commands before an ending and below its budget.

## Batch 2 · Keep branch comparisons aligned

6. Find a shared eligible continuation even when the branches rank their options differently.
7. Compare the full command, including a recipient or intervention offset when present.
8. Capture the immediate result of the branch action before the shared continuation.
9. Start weather trials only where the current reading permits the change.
10. Check weather isolation on weather pairs and record each comparison’s stop reason and last scenes.

## Batch 3 · Verify saved traces

11. Record the final scene, revision, stop reason and command budget.
12. Check saved path identity, step types and bounds before replay.
13. Replay within the recorded budget and continue to accept older reports without completion fields.
14. Compare inputs, recorded receipts, first failure and completion, and locate the first mismatch.
15. Show the terminal scene and replay mismatch in the author CLI.

## Batch 4 · Triage results in Studio

16. Search paths by identifier, strategy, scenario, scene or failure code.
17. Filter path result and mode independently of passed or failed comparisons.
18. Open linked paths from a comparison and show where the comparison stopped.
19. Page through long traces and open near the first failure when the trace has one.
20. Offer PowerShell replay commands only when the report matches the built story package.

```powershell
dotnet run --project tests/Numa.Checks --no-build -- --virtual-readers
dotnet run --project src/Numa.Author -- playtest "C:/path/to/edition" "C:/path/to/report.json"
dotnet run --project src/Numa.Author -- replay "C:/path/to/edition" source "C:/path/to/report.json"
```

The focused checks reproduce six intentionally seeded faults and cover a fresh manuscript import, stale reports, filters and command paging. Replay accepts existing version 1 reports with optional stop details.
