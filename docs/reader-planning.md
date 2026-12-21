# Checking belongings, previewing waits and comparing journeys

## Batch 1 · Ask about belongings

In an interactive scene, use **Write your own action** below the text on **Read**. These questions use the same observation rules as checking your inventory. A successful check adds an observation to the reading, takes zero story minutes and leaves your belongings in place.

| # | English | Français |
|---|---|---|
| 1 | What am I holding? | Qu’ai-je en main ? |
| 2 | What have I stored? | Qu’ai-je rangé ? |
| 3 | Which containers am I using? | Quels rangements est-ce que j’utilise ? |
| 4 | Am I carrying the ribbon? | Ai-je le ruban sur moi ? |
| 5 | Where am I carrying the ribbon? | Où ai-je rangé le ruban ? |

Use the object's name as it appears in the book. The first question lists belongings carried outside storage. The second pairs stored objects with their containers. The third names each container in use once.

A precise name takes priority over a partial match. If several objects match, the answer can show up to four possibilities. An empty result only means the character can't find that object in their accessible personal inventory. Storage restrictions still apply. The questions are available where inventory checks are enabled, outside Faithful mode and prepared chapter interventions.

## Batch 2 · Browse possessions

Open **Explore → Possessions**. Browsing the notebook leaves the reading and the story clock in place.

6. **Search possessions** matches item descriptions, surfaces and recorded locations. Typing `emilie's` also finds `Émilie’s`.
7. **Show items** separates carried objects, objects visible here and recorded placements. A placement records where the character left the item. Someone may have moved it since then.
8. **Left at** narrows placements to one recorded location. Combine this with a search such as `ticket` to distinguish two similar items left in different places.
9. **Previous items** and **Next items** page through the results in groups of 12. Search covers all available pages.
10. **Read passage** opens the recorded visit for a placement. A long passage shows eight paragraphs at a time. The current passage stops at the last complete paragraph you have seen.

## Batch 3 · Preview a wait

Open **Explore → Wait and plan**. Enter a duration of 1 to 1,440 story minutes. Books with 24-hour days also offer **Wait until**.

11. **Requested finish** shows the duration and end time using the book’s calendar. Starting at 23:58 and choosing 00:04 means a six-minute wait ending the following day.
12. **Scheduled stop** shows when a known interruption could bring the wait to an earlier end. Other events can still interrupt the wait.
13. **Commitment warnings** count deadlines due now, during the requested wait and at its finish.
14. **Reply warnings** count pending replies to sent messages without quoting the correspondence.
15. **Set wait to next deadline** fills in the duration to the nearest future commitment or reply deadline within the waiting limit. Press **Wait** to confirm.

Warnings cover the full requested duration, even when there is an earlier scheduled stop. At that stop, you can decide whether to continue.

## Batch 4 · Compare direct journeys

Open **Map → More map filters** in a reading with available journeys. Place filters are also available on read-only maps.

16. **Visit status** separates visited places from known places you have yet to visit.
17. **Place kind** narrows the list when the book provides more than one type of place.
18. **Max distance (metres)** works alongside travel mode and maximum travel minutes. A route must meet all the selected limits, including their endpoints.
19. **Compare journeys → Sort journeys by** orders routes by travel time, distance or destination name.
20. **Fastest per destination** keeps the quickest matching route to each place. Equal travel times favour the shorter distance, then the book's original order.

Selecting a comparison row previews that route. Only the travel button starts a journey. A map with no available travel actions still lets you inspect known places.

## Checks

From the repository root with restored dependencies, run the focused checks.

```powershell
dotnet build Numa.slnx --no-restore -warnaserror
dotnet run --project tests/Numa.Checks --no-build -- --reader-planning
```

With the development books installed, use `--current-edition` for Gold Rush, `--reader-history` for longer histories including War and Peace, `--request-clarity` for ambiguous inputs, `--choice-timing` for time estimates and `--geography` for map integration.
