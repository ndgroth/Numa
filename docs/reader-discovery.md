# Finding books, journeys and shared conversations

## Batch 1 · Catalogue

1. **Search descriptions.** Search books now checks taglines and descriptions alongside the title, author and genres. Plain letters and straight apostrophes also find accented names and typographic apostrophes.
2. **Choose a genre.** Pick one of the genres in the catalogue. Choosing Mystery excludes titles tagged only as Historical mystery.
3. **Choose how to access a book.** Show titles on your bookshelf, titles you can start for free or titles available to purchase. A free title on your shelf appears in both relevant views.
4. **Show favourites.** The list updates when you change a heart.
5. **Sort by reader rating.** Highest rated first uses the average rating, preserves catalogue order for ties and places unrated titles last.

Use **Clear filters** to restore the full list and its original order. A link to a shared book opens its public catalogue card independently of these filters.

## Batch 2 · Story map

6. **Find a place.** Search known place names on individual and shared maps.
7. **Show reachable destinations.** Reachable only lists places with an available direct journey from the current location.
8. **Choose a travel mode.** The menu offers the modes available on those journeys.
9. **Set a travel time limit.** Enter the maximum number of minutes for a single journey. A journey that takes exactly that long is included.
10. **Compare journeys.** Review up to four at a time, fastest first. Select a row to preview its path, even when several routes lead to the same place.

Only the travel button moves your character. Selecting a known marker outside the results clears the filters. Shared maps let you look around without starting a journey.

## Batch 3 · Discoveries

Open **Filter by source and order** in Discoveries. The options come from what the current viewpoint has already learned.

11. **Choose a chapter** where an entry was recorded.
12. **Choose a place** to see discoveries made there, including return visits.
13. **Choose a topic** to follow related reports or compare conflicting accounts.
14. **Find entries with readable passages.** This checks for text you can actually reopen. On a long reading, **Check more passages** checks another group of up to 64 previously unchecked visits.
15. **Show oldest first.** Follow the sequence of visits, including trips back to earlier chapters. Undated entries come last in this order.

These settings work alongside the existing text, entry type, conflict and out-of-date filters. **Read passage** opens the available text without advancing the story.

### Character perspectives

After finishing a passage, open **Notebook → Discoveries → What I know and believe**. Each entry names the subject and, where relevant, the person involved. It shows the supporting words, chapter and turn. **Earlier** marks a position that has changed or expired. Someone can tell two people different stories. Hearing one is separate from believing it or checking it against a document.

The list shows up to 64 recent entries, six at a time. When there is more than one page, search by topic, person or words, or filter by **Current** or **Earlier**. Switching characters changes whose evidence you see. Older editions can show recorded observations, claims and choices. New imports can also include reviewed passages about suspicion, private plans and what a character thinks another person knows.

## Batch 4 · Read Together conversations

Open **Search messages** in Friends’ chat or **Search dialogue** in Character dialogue. Each search stays in its own channel.

16. **Find a phrase** and see matches highlighted in the original text.
17. **Filter by role when sent.** Follow the character who spoke at the time.
18. **Show only your messages.** Only mine follows you across character changes.
19. **Limit results to the current scene.** This follows the group as it progresses.
20. **Browse older messages.** Move through 20 at a time. When someone sends a new message, an older page stays anchored to its last visible line while that line is retained. Use **Latest** to catch up.

The group retains its most recent 100 messages across both channels combined. Dialogue search includes only lines the reader could hear. The search cannot recover expired messages.

## Starting and revisiting a reading

- On the **Bookshelf**, use **Not started** or **Read together** to narrow the list. Search a saved viewpoint, scene or path by name. Resume opens the most recent matching active solo path.
- **Story impact** puts characters with recurring scenes and consequential decisions first. A single encounter stays in the opening list if it can change an outcome or affect a later choice. Stories made up entirely of short encounters keep their cast. Book Studio retains every authored route.
- Search the opening list by name, alias or public role. Select an exact chapter or switch to book order, earliest start or coverage. **Compare routes** shows the chapters two viewpoints share. They can cover the same chapters without meeting.
- In **Read together**, search for your character, choose a preferred partner character and set the group size. Interactive stories require the exact cast size. Chapter readings allow groups from two up to the number of characters. Where offered, **Most joint decisions** narrows the compatible stories. Review the invitation before creating it. A partner preference leaves that seat open.
- **My journal** searches completed scenes, earlier pages in the current scene and your confirmed choices. Browse six entries at a time, narrow to scenes where you made a choice, or jump between matching pages. Switch to **Search saved pages** to reuse the phrase against your own bookmarks.

## Offline verification

From the repository root with restored dependencies, run the focused checks for all eight groups. These use local fixtures without a live reading database.

```powershell
dotnet build Numa.slnx --no-restore -warnaserror
dotnet run --project tests/Numa.Checks --no-build -- --reader-discovery
```

With the development books installed, use the same test command with `--current-edition`, `--together`, `--geography` or `--reader-history` to exercise the reader and story engine against longer readings.
