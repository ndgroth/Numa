# Comparing story time

When a decision has a time estimate or a known deadline, open **Compare story time** above the choices. A single option uses **Check story time**. The comparison uses the current menu and the active character's knowledge. No story turn or model call is needed. The duration preference controls visibility.

Estimates use the book's clock. A later interruption can change the outcome. A time comparison cannot establish that two actions achieve the same goal.

## Batch 1. Estimating an action

1. Use the remaining work after an interruption, including after reloading.
2. Show time for eligible shared actions as well as local ones.
3. Use a route's travel time when it overrides the action duration.
4. Project the finish on the book's calendar, including changes of day, year and season.
5. Distinguish the next scheduled pause from the time needed to finish uninterrupted.

## Batch 2. Understanding what else might change

6. Show how much time would remain before your next accepted obligation, including an exact finish or an overrun.
7. Flag an assigned task that opens during that interval.
8. Warn about last call and expiry on another observed opportunity.
9. Count a reservation from successful booking and show how much of a current hold would remain.
10. Distinguish losing the present opportunity from a later scheduled opening.

## Batch 3. Asking in English

In interactive scenes that support reasoning questions (format 22 or later), a question creates a recall entry without advancing the clock. Use an eligible choice's wording or a recognized alias. The examples below use the dock test story.

11. **How long would it take to mend the sail?** checks a single action.
12. **Which is quicker, walk home or measure the tide?** compares two actions, including ties.
13. **What can I fit in two minutes?** includes a choice that takes exactly two minutes. Up to four matches are shown, giving timed actions priority over instant ones.
14. **What can I do before my next deadline?** requires finishing strictly earlier. Both searches exclude a known pause before completion.
15. **What would I miss if I walk home?** reviews the next personal deadline, the next task opening and up to three changes in known opportunities.

## Batch 4. Using the reader

16. Expand the comparison to review durations and consequences in the same order as the menu.
17. Identify the shortest option, ties and extra minutes compared with the shortest.
18. Enter an optional minute limit to see spare time, an exact fit, an overrun or a scheduled pause. The comparison resets with the next turn.
19. See a short warning alongside the affected choice without opening the comparison.
20. Get timing and warnings in the accessible description of each timed choice. Keyboard shortcuts and spoken choice wording stay intact.

## Verification

Run the checks executable with `--choice-timing` for the shared story fixture, normal question entry, rendered reader and reload checks. The `--gold-intelligence` checks exercise a journey in the 3.3.0 edition of Gold Rush. The implementation uses shared code and requires no edition conversion.
