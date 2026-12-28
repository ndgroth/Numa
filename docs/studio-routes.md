# Finding and testing decisions in Book Studio

To check a particular choice, open **Book Review → Character routes**, find the character, choose **Inspect scenes**, then **Compare this scene**. Studio runs two temporary previews from the same decision. Your current playtest stays in place.

## Batch 1 · Choose a viewpoint

Open **Play draft** or **Play edition** in a book that starts with character selection.

1. **Search characters** matches public role descriptions, names and aliases. For example, `equipe` matches `Chef d’équipe`.
2. **Playable chapter** requires actual coverage of the selected chapter. A route covering chapters 1 and 3 will be absent when you filter for chapter 2.
3. **Route length** distinguishes a single playable scene from several scenes.
4. **Order routes** keeps book order by default. Choose alphabetical order or put the viewpoints with the most chapter coverage first. Books without numbered chapters use scene counts.
5. **Duplicate names** show the opening chapter or coverage where these distinguish routes. When two routes still look alike, Studio numbers them in the book's original order. Filtering and paging keep the same numbers.

The results show six viewpoints per page. Changing filters leaves the current reading untouched. Use **Choose** to start a route.

## Batch 2 · Review character routes

A scene has alternatives when it has at least two distinct authored action labels after removing reader controls, navigation and memory actions. Conditional options count here. Shared rules and typed actions may provide additional possibilities during play.

6. **Choice pattern** finds routes with no scene choices, single options only, repeated menus or alternatives in some or all scenes. A repeated menu has the same nonempty set of labels across multiple scenes.
7. **Minimum gap in scenes** finds routes with a run of at least that many consecutive scenes without alternatives. The review uses chapter order, keeping the book's order within each chapter.
8. **Sort routes** starts with the longest gap. You can also rank by the share of scenes with alternatives, the number of chapters or the character’s name.
9. **Inspect scenes** shows chapter, scene title and choice count in groups of 12. It opens on the first longest gap when one exists. A chapter filter limits the scenes shown. The route metrics still describe the entire route.
10. **Compare this scene** targets that scene even when another decision occurs in the same chapter. **Compare again** keeps the target. Studio must reach the scene from a valid opening and find the options together in the reader’s menu.

The comparison uses a bounded search. An unsuccessful search leaves open the possibility that another path could reach the decision. A short cameo with a single scene can be intentional.

## Batch 3 · Compare the outcomes

11. **Story time since the choice** shows elapsed minutes for each reading and the difference. It includes the decision, any return from a detour and the shared continuation. It excludes the approach and separate verification attempts.
12. **Exclusive actions** counts eligible authored actions available on only one side at a matching scene. Studio separately tests a sample by playing the action on one path, checking that the other path rejects it and reloading the outcome.
13. **Menu changes** distinguish reordered labels from a different set of suggestions. The eligible action set can remain unchanged even when different suggestions appear.
14. **Visible differences** counts checkpoints with a difference, the longest consecutive run and how often differences return after a match. Multiple differences at a single step count once.
15. **Show differences only** hides unchanged steps when the comparison contains both kinds of checkpoint. Clear the checkbox to see the full sequence.

The comparison excludes the immediate wording of the chosen actions. A difference may appear later. The stop message explains where the comparison ended.

### Does an earned choice lead to another?

Studio can try one additional local choice in each reading. In two copies of that reading it takes the choice in one and skips it in the other. It then follows the same character through up to eight identical moves. For example, signing a register might let you stamp a receipt. Studio checks whether you can redeem the voucher later if you signed but skipped the stamp.

Studio shows the later action when the intermediate choice supplied a prerequisite or removed a blocker, the difference persisted and the action worked only in the copy that took the choice. The outcome must survive a reload. The check stops if the routes diverge. An absent result leaves other possible paths open.

These extra checks appear in the interactive review. The [comparison download](comparison-replay.md) covers the original two readings and their exclusive actions.

### Checking decisions automatically

The **Earned decisions** measure in Story intelligence samples up to 24 authored character decisions, with at most two per viewpoint. It counts only pairs available at the same visit. Both readings follow the same character for up to 16 moves. If one choice stays in place, the reader then takes the same departure as the path that skipped it. An earned action must work after reload, be rejected on the other path and retain its outcome after reopening. The report distinguishes actions displayed as suggestions from additional eligible actions.

An unvisited scene or a pair with a blocked option cannot establish an outcome. A change to the wording, the order of the four suggestions or a hidden state alone earns no credit. Paths that separate or reach the step limit are listed separately from comparisons that reached the same ending with no observed difference.

## Batch 4 · Review a playtest

Open **Playtest** after taking a turn. In a browser with JavaScript enabled, these filters run locally on the retained history.

16. **Search turns** matches action titles and other suggestions saved at the time. A matching alternative opens its list.
17. **Recorded chapter** selects the chapter where the action began. Character selection has its own entry.
18. **Action type** distinguishes typed actions from chosen options.
19. **With other suggestions only** shows decisions with recorded alternatives.
20. **Elapsed time** adds the minutes for matching turns. Unknown durations are reported separately. A zero-minute action counts as a known duration.

Studio keeps up to 47 complete transitions. **Download playtest log (.txt)** still includes all retained turns regardless of the visible filters. The download omits typed action titles and request text. See [the playtest guide](studio-review.md) for the full export rules.

## Verification

Run the focused checks from the repository root with restored dependencies.

```powershell
dotnet build Numa.slnx --no-restore -warnaserror
dotnet run --project tests/Numa.Checks --no-build -- --studio-routes
node --test tests/browser/studio_history.mjs
```

With the development editions installed, `--current-edition` checks Nika, including a late Max decision and Karla’s delayed callback. Run `--route-review <edition-folder>` for the independent ferry example and the selected book’s character routes. The `--reader-history` suite also checks the route counts against the scenes in War and Peace.
