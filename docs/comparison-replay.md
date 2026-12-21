# Replaying Studio comparison evidence

Open **Book Review → Character routes**, compare two choices, and choose **Download comparison evidence (.json)**. On the same routes page, open **Replay comparison evidence**, select the file and choose **Replay offline**. The result gives the number of checkpoints and exclusive choices reproduced, or shows the first mismatch. Replaying a comparison leaves the current playtest session in place.

The CLI uses the published package folder for the same edition. For a Studio draft, use its compiled edition folder. Supply a new report filename only when you want a JSON result for a script or review record.

```powershell
dotnet run --project src/Numa.Author -- replay-comparison "C:/path/to/edition" "C:/path/to/numa-route-comparison.json"
dotnet run --project src/Numa.Author -- replay-comparison "C:/path/to/edition" "C:/path/to/numa-route-comparison.json" "C:/path/to/replay-result.json"
```

The CLI exits with 0 for a reproduced comparison and 1 for a mismatch or invalid file. Replay uses the recorded story actions rather than a provider or typed instructions.

## Batch 1 · Custody and narration checks

1. Check conflicting objects, recipients and destinations directly against the custody frame.
2. Verify that quoted and unquoted questions make no physical claim.
3. Check that the narrator falls back to the authored passage when a silent turn acquires an unsupported spoken question.
4. Verify that a valid restatement of a transfer passes custody validation and that the actual transfer keeps its exact authored receipt without a provider request.
5. Add a focused custody check and pin historical Gold Rush fixtures that refer to the wording or opening routes of 2.5.9.

## Batch 2 · Read and replay the comparison

6. Use one version 1 contract to write and read existing Studio comparisons.
7. Limit file size and reject unknown versions, malformed structures, duplicate fields and inconsistent step sequences.
8. Bind replay to the book, edition and digest recorded at download.
9. Play the exact recorded ID from the available menu and check the label on the resulting turn.
10. Play the common approach once, then take each fork and apply that reading's return and continuation actions.

## Batch 3 · Verify the evidence

11. Check both destinations at each checkpoint.
12. Recompute the visible differences using Studio's comparison engine.
13. Retest each recorded exclusive action by applying it on the allowed path, checking that the other path rejects it and restoring the successful result.
14. Check elapsed story time for each reading and reload both results.
15. Report the first failing phase, with the reading and step when known. The CLI can save the result to a new JSON file.

## Batch 4 · Studio and verification

16. Share the replay reader between the CLI and Studio's bounded JSON upload.
17. Replay an uploaded file against the open draft or published edition without writing to a playtest.
18. Show the replay result and input errors on the Character routes page.
19. Reject downloads for a changed edition before searching its routes again.
20. Exercise replay with the independent railway and detour fixtures and the current Gold Rush edition. The Gold Rush checks include Max's late decision and Karla's chapter 30 callback.

```powershell
dotnet build Numa.slnx --no-restore -warnaserror
dotnet run --project tests/Numa.Checks --no-build -- --custody-continuity
dotnet run --project tests/Numa.Checks --no-build -- --studio-routes
dotnet run --project tests/Numa.Checks --no-build -- --current-edition
```
