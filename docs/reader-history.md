# Revisiting a reading

Use the journal, notebook, map and gallery to revisit what you have read. Looking up a passage or following a recorded route leaves the current story turn unchanged.

## Batch 1 · Personal notes

1. **Find the source.** Saved notes show the chapter, turn and viewpoint of the marked words. When a turn spans two chapters, the label follows the beginning of the selection.
2. **See the exact words.** Choose **Read passage** on a saved note to highlight the marked words in context, including selections that cross a paragraph break.
3. **Keep the results page.** Editing or deleting a filtered note preserves the search and page. Removing the last result on a page takes you back one page.
4. **Protect a draft.** You can edit a saved note while a page draft is open. Return to **Add note** to finish the draft. Closing the dialog discards unsaved text.
5. **Annotate a match.** In **Search reading**, choose **Annotate match** to attach a note to that occurrence. Saving or cancelling returns you to the search.

## Batch 2 · Conversations

6. **Filter by chapter.** Choose a chapter from the loaded dialogue. A line spoken before a scene transition stays with its original chapter.
7. **Filter by location.** Combine a place with a speaker, chapter or phrase. **Include older passages** loads up to 12 more visits for that viewpoint.
8. **Spot repeated words.** Matching phrases are highlighted in the original dialogue, preserving punctuation and spacing.
9. **Follow an exchange.** Choose **Read in context**, then **Previous line** or **Next line** to move through loaded dialogue in reading order. **Return to result** restores the match.
10. **Reset the search.** **Clear filters** restores all loaded speakers, places and chapters on the first page.

## Batch 3 · Visited places

11. **Find places by chapter.** On the map, open **Visited places and observations** when present. Expand the place count and use **Visited in** to find places visited during a chapter.
12. **Sort the index.** Choose **Most recent**, **Name** or **Most visits**.
13. **Count separate visits.** Consecutive turns at one place count as one stay. Leaving and returning adds a visit. Totals cover the whole reading for the selected viewpoint.
14. **Trace a route.** Select another place to see the shortest chain of recorded connections from the current place. Gaps in the viewpoint history break the chain. This view cannot initiate travel.
15. **Go back.** **Back** returns to the previous place you inspected. **Current place** returns directly to your character’s location.

## Batch 4 · Illustration gallery

16. **Filter illustrations by chapter.** Both **Scenes** and **Character appearances** offer a chapter selector.
17. **Search scenes and people.** A search can combine words from the scene title and the character’s name. Filters apply to loaded pictures. Use **Load earlier** to extend the search.
18. **Change the order.** Switch between newest first and reading order.
19. **Browse without duplicates.** Each page shows up to 12 pictures. Repeated references to the same portrait on one turn appear once. Later appearances remain visible.
20. **Retry a failed load.** Retry a thumbnail, enlarged image or interrupted batch without restarting the reading. Retrying an earlier batch keeps the existing results and filters.

## Verification

Run from the solution directory with the development editions available in the external Numa data folder. The combined check uses independent fixtures, Gold Rush and War and Peace. The browser scripts below use local fixtures and require Playwright Chromium.

```powershell
dotnet build Numa.slnx --disable-build-servers --no-restore -warnaserror -m:1
$env:NUMA_CHECK_LOCAL_POSTGRES = '0'
$checks = 'tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll'
dotnet $checks --reader-history
dotnet $checks --current-edition
python tests/browser/reader_map.py
python tests/browser/literary_reader.py
python tests/browser/first_reader.py
```
