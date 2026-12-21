# Choosing actions and managing story time

On **Read**, choose an action or enter a custom request below the passage. Open **Explore → Wait and plan** to manage plans. Open **Journal → Decisions** to see how a choice on this path turned out. Browsing, sorting and editing an unsaved plan leave the current turn untouched.

## Batch 1 · Finding an action

Use **Browse actions** when the current viewpoint has more actions available. These controls work together with the person and time budget filters. Numbered choices follow the displayed order, with up to four actions per page.

1. **Search actions** accepts unaccented words, straight or curly quotes and different dash forms. For example, `etudier l'avant-port` finds “Étudier l’avant‑port”.
2. **Shortest first** orders known durations from shortest to longest. Ties keep their original order. Actions without an estimate come last.
3. **No story time passes** shows only actions with a confirmed duration of zero minutes. Taking one can still change the story.
4. **Exclude scheduled pauses** hides actions expected to stop before completion.
5. **Exclude timing warnings** hides actions flagged for a deadline or opportunity at risk. An informational notice alone leaves the action visible.

The time filters require a known estimate. An unexpected event can still interrupt an action. **Clear filters** restores the original order and **Back to choices** restores the suggestions saved for the passage.

## Batch 2 · Waiting

Enter these requests in the reader or the Book Studio preview. They use the story clock. One request can advance at most 1,440 minutes. A decision point, reminder or witnessed interruption can bring the wait to an earlier end.

6. **French fractions of an hour** include `J’attends un quart d’heure`, `Attendre une demi-heure` and `Attends trois quarts d’heure`.
7. **Combined hours and minutes** accept `Attendre une heure et vingt et une minutes` for 81 minutes or `J’attends deux heures et demie` for 150.
8. **Compact durations** accept `Wait 1h30`, `Attendre 1 h 05 min` and `Wait 90min`.
9. **French compound numbers** work in requests such as `Attends quarante-cinq minutes` and `Attendre soixante-quinze minutes`.
10. **Wait until** targets a clock time. At 14:00, `Wait until 15:30` takes up to 90 minutes. `J’attends jusqu’à minuit` targets the next midnight. An earlier time means the next story day. The current time adds no turn.

On a 24-hour story day, open **Explore → Wait and plan → Wait until** to use the clock picker. For other calendars, type the time using the book’s own hours and minutes. Noon falls halfway through that book’s day.

## Batch 3 · Managing plans

Open **Explore → Wait and plan → Personal intentions**. Choose **Goal**, **Whenever possible** or **Conditional order**. Saving or withdrawing an intention records an instruction in the current reading.

11. **Separate condition and action.** For a conditional order, put a location your character can observe in **Condition** and an action label in **Action**. The engine checks both before the order can run.
12. **Check a draft.** Save becomes available when the fields pass validation. A condition can use up to 140 characters and an action or goal up to 200.
13. **Check capacity.** The panel shows how many of the eight slots remain for this viewpoint, including active reminders.
14. **Preview an order.** The panel marks the next ready order and shows its action label when public. **Follow orders** carries out one ready order. If none is ready, it advances the clock toward a decision.
15. **Review a cancellation.** Choose **Cancel**, then **Keep intention** or **Confirm cancellation**. Keeping the intention leaves the reading unchanged.

## Batch 4 · Reviewing decisions

In **Journal → Decisions**, the first review covers up to 64 turns. **Include earlier turns** extends the review in batches. The chapter and viewpoint selectors appear when more than one value is available.

16. **Chapter** uses the chapter where the decision was made, even when it led to a new chapter.
17. **Viewpoint** shows the person who made the decision.
18. **With saved alternatives** finds decisions where other suggestions were recorded at the time. These labels describe what was offered then.
19. **Most consequences first** ranks decisions by their recorded later links, with the newest first on a tie. Including earlier turns can bring an older cause to the top.
20. **Revisit the choice that led here** opens the earlier decision in the timeline when that link is available to this viewpoint. Rereading leaves the current path intact.

## Offline verification

Run from the solution directory with the development editions installed. The suites use in-memory readings, local fixtures and simulated provider responses.

```powershell
dotnet build Numa.slnx --disable-build-servers --no-restore -warnaserror -m:1
$env:NUMA_CHECK_LOCAL_POSTGRES = '0'
$checks = 'tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll'
dotnet $checks --reader-decisions
dotnet $checks --choice-timing
dotnet $checks --reader-intentions
dotnet $checks --request-clarity
dotnet $checks --current-edition
dotnet $checks --reader-history
```
