# Trying another choice

The reader can explore available actions, ask about them, revisit a decision and compare two saved paths. Browsing, asking for clarification and comparing paths leave the story clock and reading position unchanged. Selecting an action commits a turn. Creating a path gives it a separate save.

## Batch 1 · Browse actions

Open **Browse actions** beside the suggested choices when the scene has additional public actions. In *Gold Rush* 3.0.7, try searching for “lapel” at Max's opening. **Back to choices** restores the original menu.

1. Page through extra actions, up to four at a time.
2. Search by one or more words in the label, in any order.
3. Filter by a person when the reading can identify that person unambiguously.
4. Enter **Minutes available** to keep actions whose estimated duration fits. **Compare story time** uses the same budget.
5. Use number keys or spoken choice numbers for the page on screen. Numbers typed into a filter stay in that field.

The browser uses the reader's existing pool of up to 24 extra actions. It stays closed at endings, viewpoint selection, source passages with intervention markers and in faithful mode. Submitting a choice rechecks its identity, wording and eligibility. The original suggestions stay in the reading.

## Batch 2 · Ask before acting

The following forms work in English and French. The reader offers eligible choices for confirmation. Exact authored commands still take precedence.

6. Ask a tentative question such as “Would it be possible to study the photograph?”
7. Suggest an action with “How about looking at the photo?” or “Que diriez-vous de lire la table des marées ?”
8. Ask “Should I fix the eyeliner first or examine Nika's picture?” to see both options in the order you named them.
9. State a preference with “Fix the eyeliner first instead of looking at the photo.” The order can also be reversed using “Instead of …, …” or “Au lieu de …, …”.
10. Recover a mistyped verb such as “Stduy the photograph”. A single substitution or adjacent letter swap needs a unique match and an exact target.

Both named actions must be available. The reader asks for more detail when a qualification or a missing option would change the request. A newly proposed label must also pass the viewpoint's disclosure checks.

## Batch 3 · Reading journal → Decisions

11. Search saved decisions by label, chapter, viewpoint, alternative or linked consequence. The first window covers 64 turns. **Include earlier turns** extends it. Each page shows up to ten decisions.
12. Expand a decision to see other suggestions recorded at the time. The reader omits alternatives when the save cannot establish which labels were offered, including at source interventions.
13. See elapsed story minutes, including the actual time before an interruption.
14. Filter by **With a later consequence**. Open a linked turn to reread it in the timeline. Only verified links from the journal qualify.
15. Select **Choose differently** to start a separate reading immediately before that decision. The original path remains available.

The journal keeps choices made within a viewpoint. A viewpoint switch, passive wait or page turn does not add a decision. A missing link means the journal has no verified connection to show. The choice may still matter.

## Batch 4 · Reading journal → Paths

Select **Compare** on another saved reading of the same edition. For a playtest, take different departure actions as Karla and return to chapter 30 in both readings.

16. **First difference** finds the first difference in recorded choices, timing, chapter, viewpoint, links or completed passages after the split.
17. Move to the previous or next difference. **Continue search** checks another 24 turns in long readings.
18. **Match chapter and viewpoint** aligns paths when extra actions changed the turn numbers. **Compare same turn** returns to the numbered comparison.
19. Compare elapsed time since the shared split. Separate starts show each story clock independently.
20. **Revisit the choice that led here** opens the earlier decision on the relevant path. Karla's chapter 30 message links back only on the path where she sent it.

Only complete paragraphs already seen can appear from the active passage. Open the other path to read its latest passage.

## Offline checks

Run these commands from the solution directory with the development editions and fixtures available.

```powershell
dotnet build Numa.slnx --disable-build-servers --no-restore -warnaserror -m:1
$env:NUMA_CHECK_LOCAL_POSTGRES = '0'
$checks = 'tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll'
dotnet $checks --reader-decisions
dotnet $checks --current-edition
dotnet $checks --reader-recall ../NumaData/books/war-and-peace/1.3.1
dotnet $checks --reader-intentions
dotnet $checks --choice-timing
dotnet $checks --journal-paths
python tests/browser/first_reader.py
python tests/browser/voice_commands.py
```
