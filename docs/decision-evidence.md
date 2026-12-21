# Decision evidence in the reader and Book Studio

These four batches help a reader trace a consequence to an earlier choice and help an editor replay the same comparison on the same edition. In *Gold Rush* 3.0.7, follow Karla's departure and compare the joke with the photograph request. The joke leads to an extra action in chapter 30. In Book Studio, the chapter 91 Max comparison also reaches chapter 93.

## Batch 1 · Decision journal

1. Use the same saved-turn validation in the recap, decision journal and Studio history. Check that the recorded action connects the two saved scenes at the expected revision.
2. Leave reading controls out of saved alternatives, including controls supplied by an edition's shared action rules.
3. Show the earlier choice's title on a linked consequence. Search for that title or reopen the exact turn from the decision.
4. Accept unaccented keyboard input, straight punctuation and different spacing when searching saved labels.
5. Filter decisions by chosen option or typed action. An authored choice submitted as text counts as typed.

## Batch 2 · Saved paths

6. Step through the other path independently within its saved history.
7. Match the nearest turn with the same chapter and viewpoint. After a fork, the search starts with post-fork turns and resolves a tie in favor of the earlier turn.
8. Continue a bounded search from where it stopped. A manual move or a filter change clears the pending search.
9. Find differences in decisions, passages, story time, earlier choices or path progress. Passage search compares completed passages.
10. See which kinds of evidence differ at the selected turns. The other reading's latest passage stays behind its own reading position.

## Batch 3 · Studio route comparisons

11. Record the opening scenario and the actions that reached the decision, including actions outside the retained preview history.
12. Record each reading's return actions when the comparison resumes after a trip.
13. Record the shared action at each continuation checkpoint and the destination reached on each side.
14. Show the approach and return actions in the comparison. When readings diverge, show both destinations.
15. Download version 1 comparison evidence for the selected edition. To replay a side, start the recorded scenario and apply the approach, decision, return and shared actions in order. The JSON includes checkpoint destinations and separately verified exclusive choices.

## Batch 4 · Studio playtest history

16. See the scene where an action began and where it led, including a change of viewpoint or chapter.
17. Filter by a viewpoint at either end of the action.
18. Search by an action, suggestion, scene, viewpoint or exact turn reference such as `turn 12`.
19. Switch between newest-first and chronological review while keeping the current filters.
20. Identify the edition and the scene transitions in the downloaded log. Typed actions are labeled **Typed action**. The download includes every retained turn, even during filtered review.

## Verification

```powershell
dotnet build Numa.slnx --no-restore -warnaserror
dotnet run --project tests/Numa.Checks --no-build -- --reader-decisions
dotnet run --project tests/Numa.Checks --no-build -- --studio-routes
dotnet run --project tests/Numa.Checks --no-build -- --current-edition
dotnet run --project tests/Numa.Checks --no-build -- --reader-history
node --test tests/browser/studio_history.mjs
```

The current-edition suite uses the latest local *Gold Rush* package. Independent fixtures cover accented search, a delayed chapter match, a choice that unlocks an upgrade and replay of downloaded commands. The reader-history suite also exercises *War and Peace*.
