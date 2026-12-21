# Finding and managing saved passages

Use **Journal** to revisit turns on your current path. **Remember this page** in a solo reading saves a paragraph or selection in Personal notes. Journal bookmarks cover an entire turn. In a shared reading, each reader keeps a private collection of pages.

## Batch 1 · Solo bookmarks

1. Expand an earlier timeline entry and choose **Bookmark this turn**. The list keeps bookmarks in story order even when you add them out of sequence.
2. Choose **Remove bookmark** from an expanded entry, or use the pin in the toolbar to remove the current turn’s bookmark.
3. Repeated requests confirm the requested state. A stale request cannot mark a later turn. A fork inherits only the bookmarks through its starting point.
4. Choose **Show in timeline** to open a bookmarked passage among the surrounding turns.
5. After removal, focus moves to a remaining entry or the Bookmarks tab. Removing the last item on a page also adjusts the page number.

## Batch 2 · Journal navigation

6. Enter a visited turn number and choose **Go to turn**. Turn zero is the opening. **Opening** and **Latest turn** provide shortcuts.
7. Change **Journal order** between newest first and reading order while keeping the open entry visible.
8. Use **Earlier turn** and **Later turn** across pages. In Bookmarks these controls step between saved turns.
9. Follow an earlier choice or a link into the timeline, then choose **Back to previous entry** to restore the previous list, order and entry. The journal remembers one return point.
10. Changing pages or leaving the timeline cancels superseded reads. The journal loads up to twelve entries per page.

## Batch 3 · Search reading

11. Choose **Journal bookmarks only** to restrict passage search to bookmarked turns. Combine it with a visited chapter or viewpoint.
12. Choose **Reading order** to begin at the opening. The search applies the order and filters before selecting up to 32 turns at a time.
13. Choose **Whole words** to exclude partial words. Quotation marks, dashes and repeated spaces retain their printed form in the highlighted result.
14. Open **Read passage** and step between occurrences using **Previous match** and **Next match**. These cross twelve-result pages within the selected batch. Use **Earlier turns** or **Later turns** for another batch.
15. **Clear search** closes the preview and resets the search settings. A separate note draft remains available while the dialog is open.

## Batch 4 · Read together

16. Open **My journal** to save an earlier page of the current scene or a page from a completed scene. The saved page records the role you held there.
17. In **Recall saved passages**, expand a page and choose **Remove saved page**. This works after a role change and affects only your own collection.
18. On the active page, the pin switches between **Remember this page** and **Forget this page**, including at an ending. Editing pins leaves group progress and decisions unchanged.
19. The panel shows how many of your 200 slots are in use. At capacity, **Manage saved pages** lets you free a slot.
20. Per-reader versions protect a restored pin from a delayed removal. A refresh also detects replacements when the number of saved pages stays the same. Older shared saves start at version zero.

## Verification

Run the checks sequentially from the solution root. The browser check uses Python Playwright, Chromium and a temporary loopback host with in-memory readings. The release gate uses disposable rows in the launcher’s dedicated Numa development database.

```powershell
& ./scripts/Test-Isolated.ps1 -Configuration Release -CheckArguments @('--saved-passages')
dotnet build Numa.slnx -c Debug -warnaserror
dotnet tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll --journal-browser
& ./scripts/Test-Release.ps1
```
