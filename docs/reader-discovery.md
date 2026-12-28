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

In editions with [social influence evidence](story-format.md#format-34), **I trust them more** and **I trust them less** describe the listener’s experience. **I suspect they found out** and **I know they found out** describe the speaker’s experience. The speaker needs both the original concealment and the later clue on your route. A listener can privately discover a lie while the speaker still thinks the story holds.

The list shows up to 64 recent entries, six at a time. When there is more than one page, search by topic, person or words, or filter by **Current** or **Earlier**. Switching characters changes whose evidence you see. Older editions can show recorded observations, claims and choices. New imports can also include reviewed passages about suspicion, private plans and what a character thinks another person knows.

### How I’m changing

In a supporting edition, open **Notebook → Discoveries → How I’m changing**. Open a subject to compare the character’s earlier and later experiences, including setbacks. Each quotation identifies the chapter and turn. The first observation is a first sign. A recurring pattern needs more than one experience in the same direction. If a change depends on a particular decision, taking a different route or skipping the action leaves it out. A change in personal boundaries never establishes consent.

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

## Following a decision across chapters

Open **My journal → Decisions**, choose a decision and select **Review**. Under **Reread linked turns**, each entry points to the saved turn and explains what connected it to an earlier one. A reply can open an opportunity. Accepting it can supply knowledge needed many chapters later. Select the final decision to see independent requirements that came together there.

The list uses evidence from this reading and viewpoint. It can include a witnessed event or a changed arrival once its passage is complete. A link can be missing if an older save did not record the evidence. The view looks at up to 4,096 turns around your selection and shows up to 24 linked turns. The counts in the decision list refer to direct consequences.

Under **What if you had chosen differently?**, select another suggestion from the saved menu. The reader checks the original result, then tries to repeat the later choices with that one change. It reports when a visible change first appears, a choice becomes unavailable or the paths separate. The preview excludes the current passage and stops at 128 turns or when it cannot verify a step. It runs locally and leaves your saved paths unchanged.

Use **Choose differently** to start a separate reading just before the decision.

## Offline verification

From the repository root with restored dependencies, run the focused checks for all eight groups. These use local fixtures without a live reading database.

```powershell
dotnet build Numa.slnx --no-restore -warnaserror
dotnet run --project tests/Numa.Checks --no-build -- --reader-discovery
dotnet run --project tests/Numa.Checks --no-build -- --consequence-chains
```

With the development books installed, use the same test command with `--current-edition`, `--together`, `--geography` or `--reader-history` to exercise the reader and story engine against longer readings. With Python Playwright and Chromium installed, `--journal-browser` also exercises touch and keyboard previews in an in-memory reading of the current Nika edition.
