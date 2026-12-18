# Numa reassessment · 17 December 2026

## What readers can feel

The strongest part of Numa is the ability to preserve a decision, leave a scene and experience its consequence later. In five paired *Gold Rush* histories, changing one earlier choice unlocked a later opportunity for Karla, Eddie, Graham, Adriana or Nina. Reloads preserved the difference.

The biggest opportunity is giving more viewpoints that depth. In the local *Gold Rush* 3.0.7 package, 152 of 227 character routes have just one non-ending scene. Ninety-four have no scene-specific decision once navigation and memory controls are excluded. A cameo may need only one scene, and shared rules and custom actions can still add choices. Review the routes advertised as substantial reading experiences first.

| What the local packages contain | Gold Rush 3.0.7 | War and Peace 1.3.1 |
|---|---:|---:|
| Story scenes, excluding endings and the opening selector | 860 | 1,190 |
| Character viewpoints | 227 | 121 |
| Single-scene viewpoints | 152 | 55 |
| Viewpoints without scene-specific choices | 94 | 19 |
| Scenes using explicit character agency | 0 | 2 |
| Rules for autonomous initiatives | 0 | 0 |
| Characters with daily schedules | 0 | 0 |

These are measurements of the assembled development editions. They exclude private profiles, unpublished trials and engine test fixtures. Multiple routes can represent one person. In *Gold Rush*, 17 names appear twice in the opening selector. The existing book uses earlier forms of memory and consequences. Its two event rules and zero autonomous initiatives leave room for more independent action.

**Where to start next.** Use Karla's chapter 30 decision as the benchmark. In the departure lounge, send a joke about the house in one reading and ask for a picture in the other. Only the first reading offers “Read the message from the airport again” in chapter 30. Then pick one of the 94 routes without a scene-specific choice. Give the character a reason to act, a decision the reader can affect and an action the character can take while the reader is away. Play both histories through the same later encounter. The author should decide which additions fit the novel.

## Twenty improvements

### 1 · Character memory and consequences

| # | Improvement | How to tell it works |
|---|---|---|
| 1 | Respect disguise and mutual recognition at reunions. | A name, typed alias or private reaction cannot reveal a hidden identity. The pending reaction returns when recognition is restored. |
| 2 | Preserve practice and skill decay across volumes. | Opening the next volume neither restores lost practice nor resets the waiting period. |
| 3 | Record the options shown at the active passage. | A decision midway through a chapter leaves no record of unseen final-page choices. |
| 4 | Let the world continue during travel. | An event at the departure site can be discovered on return. A traveller cannot witness it from elsewhere. |
| 5 | Report behaviour rules in the actual edition. | Studio distinguishes authored reactions, development, schedules and initiatives from outcomes observed during tests. |

### 2 · English requests and narration

| # | Improvement | How to tell it works |
|---|---|---|
| 6 | Understand an unambiguous shortened request. | “Ring the bell” works when the scene identifies one local bell. A second possible target prevents automatic selection. |
| 7 | Clarify genuine alternatives. | "Should I follow Ada or Nina?" offers available choices without advancing time. "Give her the ribbon" asks for a recipient when two are available. Storage requests respect ownership and capacity. |
| 8 | Return from a side scene at the right sentence. | Leaving at a second decision keeps the earlier choice closed and the next passage unread. |
| 9 | Make recall consistent with generation on or off. | Faithful mode retrieves personal history locally. A rejected generated memory cannot invent supporting evidence. |
| 10 | Keep optional AI failures from breaking the reading. | Timeouts and malformed menus fall back safely. Explicit cancellation still stops the operation. |

The existing English harbour benchmark uses two fixed sets of 50 requests. The second set is now a regression suite because the examples were examined during development. A future generalization claim needs new examples.

| English requests | Before | After |
|---|---:|---:|
| Original set, executable on first attempt | 30/30 | 30/30 |
| Original set, ambiguous requests clarified | 6/10 | 10/10 |
| Second set, executable on first attempt | 28/30 | 30/30 |
| Second set, ambiguous requests clarified | 4/10 | 10/10 |
| Incorrect or unauthorized turns across both sets | 0 | 0 |

All 20 blocked requests left the story unchanged. Eighteen received a refusal. In the other two, the specified tool was unavailable and the reader offered a supported alternative for confirmation. This pass focused on English.

### 3 · Reading and navigation

| # | Improvement | How to tell it works |
|---|---|---|
| 11 | Distinguish same-name viewpoints at opening. | A reader can tell two routes apart before choosing, including with a screen reader. |
| 12 | Bind viewpoint switches to their passage. | A character offered at one decision cannot be selected through a stale shortcut later. |
| 13 | Remember the page within each passage. | Going back to an earlier passage, refreshing or using another tab preserves the correct reading position. |
| 14 | Connect a consequence to the earlier choice in the journal. | The reader can revisit the decision from a witnessed response. Navigation and memory controls do not count as alternate story decisions. |
| 15 | Identify routes worth an editorial review. | Studio highlights single-scene routes, routes without scene-specific choices and repeated menus. It leaves intentionally short routes available. |

### 4 · Book Studio and publication

| # | Improvement | How to tell it works |
|---|---|---|
| 16 | Retain edited choices and endings through re-import. | A profile-only edit preserves supported wording. Removing its evidence prevents stale material from returning. |
| 17 | Keep artwork checks through sound-only changes. | Changing a recording cannot turn a missing picture into a successful review. |
| 18 | Identify the intended scene of a missing illustration. | An unresolved alternate-viewpoint picture is clearly distinguished from a complete-book picture. |
| 19 | Show review findings beside the publication action. | Editors can see missing evidence, priority issues and unresolved artwork before publishing. |
| 20 | Bind publication to the reviewed edition. | Changed text, world data, catalogue or media invalidate the previous check. |

## What the checks established

All four batches were implemented in Numa. These changes do not add story decisions or make changes to a published book.

- **Current development edition.** The 228 opening options in *Gold Rush* 3.0.7 now have distinct labels, including the complete book and 227 character routes. The two Celia Marlow options still reach their original scenes. Five pairs of histories reached different later opportunities. For older editions, journal links require evidence of the earlier decision within 32 turns. The reader omits a link if it cannot establish one.
- **Fresh conversion.** The 93-chapter *Gold Rush* source produced 121 playable openings in a separate offline import. All 121 reached an ending. The clean, resumed and profile-revision runs matched. They placed 469 distinct files at 477 positions, including eight shared uses. The importer followed the artwork manifest's scene assignments and additional `alsoShow` placements. The 121 openings belong to this conversion and the 228 options above belong to the existing edition.
- **Studio review.** Re-import kept the edited choice, later response and ending when both passages still supported them. Replacing the later passage retired the old wording. Adding and removing audio preserved unresolved illustrations. The publication action refused changes to the report, story, world, catalogue and cover in a temporary project, before any database connection.
- **Editorial judgment.** Priority findings and unmatched artwork remain visible for an administrator to assess. An older build without a matching review can still be played. Rebuild the saved draft in Studio before approving it for publication. The separate strict readiness check requires zero priority findings and zero unresolved placements.

The two outstanding human evaluations in the [development plan](next-development-plan.md) are a blind comparison of continuation quality and observations of first-time readers.

## How to repeat the assessment

Build the x64 solution with warnings treated as errors. Run the existing checks in the normal Debug output. The book paths below refer to the external development catalogue. The gate lesson used by the legacy generation test is specific to *Gold Rush* 2.5.9. The current character histories and walkthrough use 3.0.7.

```powershell
dotnet build Numa.slnx -warnaserror
$checks = 'tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll'
$books = '../NumaData/books'
$gold = "$books/gold-rush/3.0.7"
dotnet $checks --story-baseline $books
dotnet $checks --character-responses $gold
dotnet $checks --autonomous-world
dotnet $checks --horizons
dotnet $checks --language-and-writing
dotnet $checks --unseen-intents
dotnet $checks --shelf-presentation
dotnet $checks --reading-context
dotnet $checks --journal-paths
node --test tests/browser/reader_pages.mjs
dotnet $checks --reading-architecture $gold
dotnet $checks --editorial-review
dotnet $checks --import-media
dotnet $checks --project-import '../../Prv/Gold Rush' $gold
dotnet $checks --import-rehearsal
```

These checks use development books and temporary workspaces. They do not measure independent readers' preferences, evaluate a paid model or publish to the live catalogue.
