# Reanalyse a published interactive edition

The historical Gold Rush proposals below require the exact 2.5.4 source digests. The commands use the pre-audio source snapshot under ../NumaData/local/gold-audio. If restoring it elsewhere, substitute its path. New proposals should target the [current edition](../../NumaData/books/gold-rush/2.5.6/AUTHORING.md) and its digests.

```powershell
dotnet run -c Release --project src/Numa.Author -- reanalyse ../NumaData/local/gold-audio/2.5.4 2.8.1 ../NumaData/books/gold-rush/adaptations/2.5.4-format22.json
dotnet run -c Release --project src/Numa.Author -- validate ../NumaData/local/edition-upgrades/gold-rush/2.8.1
dotnet run -c Release --project tests/Numa.Checks -- --check-candidate ../NumaData/local/edition-upgrades/gold-rush/2.8.1
```

The [reanalysis pass](../src/Numa.BookProcessing/Editions/EditionReanalysis.cs) reads the published passages, the public world guide, choice outcomes, prerequisites and witness settings. It works offline and stages an independent candidate in the format selected by the source and proposals. The full Studio manuscript import remains the way to analyse a source PDF or review richer model proposals. An abridged interactive edition provides only the evidence retained in that version.

From the Numa directory, select a fresh edition number greater than the original.

[Edition upgrades](edition-upgrades.md) describe staging, artwork, previous saves and catalogue restrictions. The additional pass is opt-in. The Book Studio processing API is `EditionUpgrade.CreateAsync(sourceDirectory, outputRoot, edition, token, reanalyse:true)`. Existing saves remain tied to their original edition. This command makes no requests to a model and does not publish to the database.

## Interactions and comparison

The [interaction pass](../src/Numa.BookProcessing/Editions/EditionReanalysis.Interactions.cs) examines the actual choice graph. It can connect two entrances to the same letter, an exact transcription, a private photograph and a later delivery to an identified recipient. It also checks for explicit purposes, verbal responses and time-limited offers. When a label says a resource is available for now, the candidate can require confirmation after a wait. The report marks inferred bindings and lists potential witness observations for review.

An optional fourth argument supplies an [authored proposal file](../../NumaData/books/gold-rush/adaptations/2.5.4-format22.json). The book ID, edition and both source digests must match. These proposals can add local choices, reasons for a choice and private plans. They are separate from automatic interpretation. The following commands use an unused candidate edition number.

```powershell
dotnet run -c Release --project src/Numa.Author -- reanalyse ../NumaData/books/the-last-beacon/1.2.1 2.2.1
```

In the Gold Rush candidate, revisit the gate after working the latch in Graham's sight. Try the optional wage account after the lesson, then switch to Graham. At the library table, photograph the letter and recall it. At the globe, send the photograph and delete the local copy. In the alternate motel opening, wait and check for a ride again.

Inspect `comparisons` in `authoring/reanalysis.json` for paired probes from real starts. Each reached case records the scenario and steps leading to the action. The search covers up to 64 bindings, 24 steps per route and 768 transitions. Unreached cases are listed separately. The verifier still checks original actions, destinations and passages, exercises the source commands on the new edition, and checks the candidate's own replay receipts. Changes in unchosen alternatives appear in `alternativeChanges`.

## Comparing equivalent readings

The [paired virtual reader](../src/Numa.BookProcessing/Playtesting/VirtualReaders/VirtualReaders.Equivalence.cs) runs the common opening once and reloads a separate copy for each branch. The `compare` command accepts a JSON array with up to 32 cases and 4,096 commands in total. Give each case a `name`, a `common` opening, `left` and `right` action lists, and the outcome categories expected to be `same` or `different`. Optional fields are a starting `scenario`, shared `continue` steps and a `recall` subject. Use an action ID or a typed command for each step. An unavailable step fails the case and identifies the branch and position.

Supported measures include `place`, `time`, `facts`, `choices`, `menu`, `passage`, `inventory`, `knowledge`, `attitudes`, `claims`, `recall`, `messages`, `predictions` and `motives`. The output gives categories and outcomes. Add a new JSON filename as the last argument to save a report.

Version 2 proposal files select format 17 and can attach `replies` to an added local choice. Each reply needs the added choice's ID as its trigger. The following examples use the staged source versions above and fresh destination numbers.

```powershell
dotnet run -c Release --project src/Numa.Author -- reanalyse ../NumaData/local/edition-upgrades/the-last-beacon/2.2.1 2.3.0 ../NumaData/books/the-last-beacon/adaptations/2.2.1-interactions.json
dotnet run -c Release --project src/Numa.Author -- compare ../NumaData/local/edition-upgrades/the-last-beacon/2.3.0 ../NumaData/books/the-last-beacon/adaptations/2.3.0-comparisons.json
```

In Gold Rush, work the latch yourself. Try the rail with one hand and then indicate the rubbed paint or change your grip. On the kitchen steps, draft and send a question. Return to the gate and follow Graham on the drive. He can read the message, ignore it or answer after understanding it. After his reply, return to Max and wait one minute for delivery. In The Last Beacon, help Bea, write a note at the counter, leave it and follow Bea. Wait one minute and open the note.

## Finding contradictions

The [interaction search](../src/Numa.BookProcessing/Playtesting/VirtualReaders/VirtualReaders.Discovery.cs) takes an edition without a script. It explores accessible choices, earlier prerequisites, changes of viewpoint, questions, repeated actions and waits around specific deadlines. Each branch crosses a save and reload boundary. A full search tries up to 768 commands and limits each path to 24 moves. The ordinary format 18 playtest includes a smaller 96-command pass when the report has space.

The report contains the first failure or a representative long path, with stable inputs and receipts. Replay checks the edition digest. Checks include conflicting commitments, abandoned drafts, inaccessible carriers, stale knowledge, duplicate evidence and partial speech. For older packages that describe access only in prose, a limited English label check can also flag simultaneous return and inspection choices for the same object. Passing this bounded search does not establish that every branch is consistent.

```powershell
dotnet run -c Release --project src/Numa.Author -- discover ../NumaData/local/edition-upgrades/the-last-beacon/2.3.0 local/old-tin.json
dotnet run -c Release --project src/Numa.Author -- replay ../NumaData/local/edition-upgrades/the-last-beacon/2.3.0 interactions local/old-tin.json
```

In the older edition the first command reports a contradiction at the landing. The second reproduces it. The [regression](../tests/Numa.Checks/Core/Memory/HistoryDiscoveryChecks.cs) also reconstructs this failure from source files on a clean checkout.

### Staging the format 18 editions

Version 3 proposals preserve exact source digests and can add a timed route between playable scenes with the same viewpoint. A `placements` entry cites a local scene and names its place and initial item. A `bindings` entry cites an existing action outcome. It can bind a document to a carrier or use `once` to prevent a return journey from resetting a decision. A comparison can now check `answers` and `team` as well as the earlier measures.

Use fresh destination versions when these candidates already exist. The offline checks work directly on the staged folders.

```powershell
dotnet run -c Release --project src/Numa.Author -- reanalyse ../NumaData/books/the-last-beacon/1.2.1 2.4.0 ../NumaData/books/the-last-beacon/adaptations/1.2.1-interactions.json
dotnet run -c Release --project src/Numa.Author -- compare ../NumaData/local/edition-upgrades/the-last-beacon/2.4.0 ../NumaData/books/the-last-beacon/adaptations/2.4.0-comparisons.json
```

In Gold Rush, work the latch yourself and test the weight. Answer the question aloud or demonstrate the problem. Offer to hold the gate and decide whether to follow through. Back on the steps, send the question and wait six minutes. The recipient can answer while the reader stays with Max.

In The Last Beacon, have Bea put her answer inside the tin. Either decision about the separate envelope lets Kit return to the ticket counter. Check the tin before unfolding the reply. The original route to the envelope ending still requires Bea to leave it.

## Testing variations in format 19

The [variation runner](../src/Numa.BookProcessing/Playtesting/VirtualReaders/VirtualReaders.Variations.cs) follows reachable commands and saves opportunities for paired tests. The standard offline playtest runs a short pass. The `discover` command saves each separate comparison for replay, up to three examples per category and 18 comparisons per edition. Coverage depends on the scenes and states reached.

| What the runner varies | What it checks |
| --- | --- |
| Two spoken alternatives, an authored phrase, another wording and a self-correction | The same meaning leads to the same interpretation and motive change. |
| Negating the first or second alternative | A clear negation of one binary answer selects its opposite. |
| “Yes” and “That one” after a binary question | The reader gets a clarification without committing a choice. |
| Another character's private observation | The viewpoint keeps the same visible choices, passage and recollection. |
| Receipt order of an old report and a newer inspection | The newer observation still guides the decision. |
| Removal of the message needed for a planned response | The unavailable response never occurs. |

Each variation starts from a separate saved copy. Private test inputs are reconstructed by the runner. Reports store a check name and a receipt. On a failure, the runner repeatedly removes one command and replays the route. It keeps a removal only when the same error still occurs in the same scene. This yields a route with no individually removable command. A different route could be shorter.

Version 4 proposals select format 19. They can add an addressed follow-up conversation alongside an action's replies. The following commands build fresh candidates from the original packages. Use new version numbers and report paths if those destinations already exist.

```powershell
dotnet run -c Release --project src/Numa.Author -- reanalyse ../NumaData/books/the-last-beacon/1.2.1 2.5.0 ../NumaData/books/the-last-beacon/adaptations/1.2.1-format19.json
dotnet run -c Release --project src/Numa.Author -- compare ../NumaData/local/edition-upgrades/the-last-beacon/2.5.0 ../NumaData/books/the-last-beacon/adaptations/2.5.0-comparisons.json
```

In Gold Rush, try the latch yourself, then test the rail with one hand. Answer “The second one” or combine an answer with “When will you fix it?” In a separate branch, ask about the mark on the post, then ask “How do you know?” On the kitchen steps, send the gate question and try “Keep working until Graham replies.” In The Last Beacon, visit the landing and ask “How can I inspect the lunch tin?” Confirm the return journey before checking what is inside.

## Checking consequences in format 20

The [consequence checks](../src/Numa.BookProcessing/Playtesting/VirtualReaders/VirtualReaders.Consequences.cs) use the ordinary offline reader and private copies of reachable states. Format 20 includes a short search during staging. Explicit `discover` also tests format 19 packages to identify earlier behaviour worth revising.

| Check | What to investigate |
| --- | --- |
| `hidden-outcomes` | Changing a private condition changes the menu, elapsed cost or current passage before an observation. |
| `elapsed-work` | A timed interruption loses progress, or continuing charges twice for completed work. |
| `repeat-work` | A completed job remains immediately available without an intervening setback. |
| `reply-meaning` | Different questions in the same message thread select identical automatic wording. |
| `role-expiry` | Work remains available after its deadline or the event ending its purpose. A temporary holding task still available a day later also merits review. |
| `inferences` | A stored conclusion disagrees with the actor's current evidence after observations or corrections. |
| `instructions` | An understood instruction to inspect something has no usable action or known route. |

These are bounded editorial checks. Identical replies can be intentional and a long-standing assignment can be legitimate. The report explains each finding and saves a reduced path that can be replayed against the same edition. A missing opportunity in the search provides no evidence about the unvisited scenes. Paired comparisons also accept `work`, `deductions` and `agreements`.

Version 5 proposals add `reasoning` with local evidence, impressions and deductions. An `approaches` entry can separate a previously guarded trip into a neutral journey and a local inspection. The verifier checks that the original ID and label still identify the trip and that the inspection retains the exact original guard, successful passage and destination. In The Last Beacon, either decision by Bea lets Kit return. “Look under the tin” reveals the envelope when it is present. Opening the lid checks a separate ticket.

Use fresh destination versions and report filenames when rerunning these commands.

```powershell
dotnet run -c Release --project src/Numa.Author -- reanalyse ../NumaData/books/the-last-beacon/1.2.1 2.6.0 ../NumaData/books/the-last-beacon/adaptations/1.2.1-format20.json
dotnet run -c Release --project src/Numa.Author -- compare ../NumaData/local/edition-upgrades/the-last-beacon/2.6.0 ../NumaData/books/the-last-beacon/adaptations/2.6.0-comparisons.json
dotnet run -c Release --project src/Numa.Author -- discover ../NumaData/local/edition-upgrades/the-last-beacon/2.6.0 local/tin-search.json
dotnet run -c Release --project src/Numa.Author -- replay ../NumaData/local/edition-upgrades/the-last-beacon/2.6.0 interactions local/tin-search.json
```

In Gold Rush, ask about the mark on the post, then compare it with the catch to verify the gardener's statement. On the steps, draft the question and fork before revising it. Compare the two replies and the shared commitment. In The Last Beacon, ask about the tin, read the fare time and stamping instructions, and check the harbour log. Compare the till clock with the radio, then examine the landing print and check the camera clock.

## Checking connected decisions in format 21

Use version 6 proposals for [connected reasoning](story-format.md#connected-reasoning-in-format-21). The proposals still require the exact source edition and book and world digests. A local `reasoning` entry can add calculations, compound claims and evidence gates alongside its impressions and deductions. Use `observations` to connect a visible change to a topic, `contacts` to identify a listener in a cited scene and `schedules` to add travel and work to an existing forecast. A proposed choice can have its own `once` fact ID. Studio creates a private completion flag so the reader cannot enter the same time on a form twice.

The [offline checks](../src/Numa.BookProcessing/Playtesting/VirtualReaders/VirtualReaders.Reasoning.cs) run on copies of reachable readings. They look for these conflicts.

| Check | What the reader tests |
|---|---|
| `measurements` | Saved calculations agree with the available evidence and the units of the result. |
| `assertions` | A statement with one supported part and one contradicted part keeps both verdicts. |
| `observations` | Performing a visible change updates the observer's active account. |
| `conclusions` | A supported conclusion has a traceable basis and its permitted discussion actions remain available. |
| `corrections` | Understanding both messages in opposite orders leaves the same current account. |
| `intentions` | A request survives reload. An unambiguous delivery offers the expected action and leaves the message unopened. |
| `deadlines` | Work, travel, preparation, reserves and commitments fit the available time, including after a delay. |

Use `findings`, `intentions` and `impacts` in paired comparisons for current conclusions, pending actions and decisions affected by a correction. For example, the last pair can compare an earlier decision followed by a correction with receiving the correction before acting. A bounded search reports a skipped probe when it cannot reach the necessary conditions. Review failures using the saved route, which includes the final verification step. A passing search covers only the paths it exercised.

The following examples use the original source editions. Choose new version numbers and fresh report filenames when repeating a build. Staging and replay leave published editions alone.

```powershell
dotnet run -c Release --project src/Numa.Author -- reanalyse ../NumaData/local/gold-audio/2.5.4 2.7.1 ../NumaData/books/gold-rush/adaptations/2.5.4-format21.json
dotnet run -c Release --project src/Numa.Author -- reanalyse ../NumaData/books/the-last-beacon/1.2.1 2.7.0 ../NumaData/books/the-last-beacon/adaptations/1.2.1-format21.json
dotnet run -c Release --project src/Numa.Author -- compare ../NumaData/local/edition-upgrades/the-last-beacon/2.7.0 ../NumaData/books/the-last-beacon/adaptations/2.7.0-comparisons.json
dotnet run -c Release --project src/Numa.Author -- discover ../NumaData/local/edition-upgrades/the-last-beacon/2.7.0 local/harbour-search.json
dotnet run -c Release --project src/Numa.Author -- replay ../NumaData/local/edition-upgrades/the-last-beacon/2.7.0 interactions local/harbour-search.json
dotnet run -c Release --project tests/Numa.Checks -- --check-connected ../NumaData/local/edition-upgrades
```

In Gold Rush, count the paid days in the hall. At the gate, inspect the catch, leave it ajar, then ask why the answer changed. Try promising to hold the gate before returning to the steps and compare the time available before and after a delay. In The Last Beacon, check when the ticket was stamped, send the original time, check the clock and send a correction. Follow Bea and read the slips in both orders. The decision to copy an earlier time stays in the journal even when the form can be amended.

## Comparing the consequences of matched choices

[Compare readings](character-responses.md#compare-readings) in `historyReview.matchedHistories`. The same check works on earlier formats. The report follows shared commands after the fork, tests whether an opportunity can be taken on exactly one path and distinguishes a return to the same scene from a return to the same visible experience.

## Reviewing alternative histories in format 23

The `enrich` command now targets format 23. The optional version 8 proposals add `methods` bound to existing actions, investigations inside `reasoning`, and the [new interaction rules](story-format.md#decisions-under-uncertainty-in-format-23) on proposed choices and events. A fresh destination version is required for each staging run.

[Book Studio](../src/Numa.BookProcessing/Editions/EditionReanalysis.Histories.cs) gives the first pass its own command budget so that following alternative histories cannot crowd out later chapters. A second search takes different routes into the same scene. It compares eligible actions, the observer's evidence, possessions, relationships, conditions, obligations and time. The review can revisit a scene even if the latest turn ended in the same place. It prioritises interactions involving evidence, appointments and messages. Duplicate observations are discarded.

Open the private `authoring/reanalysis.json` and inspect `historyReview`. Each proposal records an excerpt locator and digest in `source`, a `control` path and an `alternative` path. Start each path with its own scenario and follow the recorded commands independently. Try `followUp` on the alternative branch. The resulting visible passage should match `resultSha256`. The proposals invite an author to extend a decision or response where the engine demonstrated a difference. They never add an unreviewed consequence to the manuscript.

| Kind | What to examine |
|---|---|
| `evidence` | A choice dependent on newly acquired information |
| `reaction` | An exchange, promise or response in a changed social situation |
| `discovery` | A new inspection or a question that separates possible explanations |
| `delay` | A visible change after a quarter-hour wait |
| `resolution` | A different way to leave or close a scene |
| `opportunity` | An earlier decision that opens a new option |

The second search is bounded to 2,048 preview commands, 320 steps per route and 144 proposals. The report lists distinct histories, revisited scenes and limited or unavailable attempts. A successful replay proves the recorded case only. Review the other paths separately if a decision has many preconditions.

```powershell
dotnet run -c Release --project src/Numa.Author -- enrich ../NumaData/local/gold-audio/2.5.4 2.9.0 ../NumaData/books/gold-rush/adaptations/2.5.4-format23.json
dotnet run -c Release --project src/Numa.Author -- enrich ../NumaData/books/the-last-beacon/1.2.1 2.9.0 ../NumaData/books/the-last-beacon/adaptations/1.2.1-format23.json
dotnet run -c Release --project tests/Numa.Checks -- --format23
dotnet run -c Release --project tests/Numa.Checks -- --check-histories ../NumaData/local/edition-upgrades
dotnet run -c Release --project tests/Numa.Checks -- --check-candidate ../NumaData/local/edition-upgrades/gold-rush/2.9.0
dotnet run -c Release --project src/Numa.Author -- compare ../NumaData/local/edition-upgrades/gold-rush/2.9.0 ../NumaData/books/gold-rush/adaptations/2.9.0-comparisons.json
dotnet run -c Release --project src/Numa.Author -- compare ../NumaData/local/edition-upgrades/the-last-beacon/2.9.0 ../NumaData/books/the-last-beacon/adaptations/2.9.0-comparisons.json
```

In Gold Rush, read the schedule before budgeting for five to seven paid days. Ask Graham to measure the gate, wait six minutes, then try the rail again. Compare the revised finish with a reading where the rail stayed still. In The Last Beacon, check when a fare is stamped, read the service strip on the till, and ask “Did the ferry leave before 08:10?” Compare the answer after checking the radio. In a separate reading ask Bea to omit Kit's name, agree to the request as Bea and decide how to file the report. Check which evidence changes Kit's trust.

## Automatic chapter review in format 22

Use `Numa.Author enrich` on an authored edition. The command runs [Book Studio's reanalysis](../src/Numa.BookProcessing/Editions/EditionReanalysis.Questions.cs) without a provider. The optional version 7 proposal file can add reviewed [cross-chapter evidence, discussions, correspondence and timed work](story-format.md#reasoning-across-chapters-in-format-22). Existing proposal versions keep their previous minimum formats under `reanalyse`. Version 7 also allows standalone clues for later scenes and additional phrases tied to the exact original action ID and label.

The private `authoring/reanalysis.json` report contains `reasoningReview`. Read `scannedChapters`, `reachedScenes`, `proposedChapters` and `chaptersWithoutProposals` separately. The review indexes the edition, follows available routes and tries conditional questions, opportunities, possible discrepancies, commitments and consequences in the current viewpoint. The recommendations are editorial leads. A phrase suggesting disagreement cannot by itself prove a contradiction, create a debt or change a fact.

Each route records the starting scenario, ordered action IDs, scene and viewpoint. Fork at the end of those actions and ask each question separately. The source gives the file, passage offset and length in UTF-16 code units, plus the SHA-256 digest of the quoted text encoded as UTF-8. The answer has its own digest. [The offline preview checks](../tests/Numa.Checks/Core/Reasoning/Reasoning22Checks.cs) replay each path and verify both digests. The search uses up to 4,096 commands and 512 steps per route, visits each scene at most once and considers up to 256 additional starting scenarios. A second route through the same scene may reveal other choices. Source narration, segmented scenes and endings receive no new questions.

Use fresh destination versions and report paths on subsequent runs.

```powershell
dotnet run -c Release --project src/Numa.Author -- enrich ../NumaData/local/gold-audio/2.5.4 2.8.1 ../NumaData/books/gold-rush/adaptations/2.5.4-format22.json
dotnet run -c Release --project src/Numa.Author -- enrich ../NumaData/books/the-last-beacon/1.2.1 2.8.0 ../NumaData/books/the-last-beacon/adaptations/1.2.1-format22.json
dotnet run -c Release --project tests/Numa.Checks -- --format22
dotnet run -c Release --project tests/Numa.Checks -- --check-extended ../NumaData/local/edition-upgrades
dotnet run -c Release --project src/Numa.Author -- compare ../NumaData/local/edition-upgrades/the-last-beacon/2.8.0 ../NumaData/books/the-last-beacon/adaptations/2.8.0-comparisons.json
```

In Gold Rush, work out a week's wages in the hall. Copy the sentence in the library and ask whether the two copies are independent. Check the notebook at the cabinet and ask about weekly pay again. In another reading, try the latch, ask Graham to measure the gate, wait two minutes for him to start, then compare four minutes of progress with the finished measurement six minutes later.

In The Last Beacon, check the ticket and the clock. Show Bea only the clock evidence, then try the photograph before and after verifying the camera clock. In a separate fork send a carbon copy, follow Bea and return her reading of the figures. Keep the letter, go back for the tin and open the reply. Clarify the number, then follow Bea again. Confirm her understanding by sending and reading a clean copy. Compare two runs in which she does or does not enter the mistaken time before the clarification.

## What becomes playable

| Evidence | Treatment |
| --- | --- |
| An explicit sensory action or requirement for a particular held item | Attach the matching sense or reachable item to that exact choice. The actor and destination must retain the same viewpoint. |
| A movement action with a named destination and an authored duration | Retain the time on its existing connection. No route, distance or travel speed is invented. |
| A passage explicitly requiring a named tool for a matching choice | Require that item when the operation runs. The tool must resolve to one existing local object. Keep an unrestricted alternative. |
| A public guide statement linking a target to the exact required possession | Confirm the binding using the authored action, object and viewpoint-visible fact. Existing action guards remain authoritative. If the scene has no independent way forward, the principle supplies context only. |
| A memory, perception, private thought or stated past promise | Record a viewpoint-specific impression. A choice-based recollection occurs only after the choice. A remembered promise cannot establish that the promised event occurred. |
| A local authored witness summary and an eligible observer | A social association requires an actual memory of the event on that turn. Attitude scores stay unchanged unless the author supplies evidence for the change. |
| A named inaccessible placement or stated physical limit | Bind the item or retain the limit for the actor. Being unable to see a single detail never removes sight. A direct, unqualified inability to carry anything can prevent carrying. |
| A directly stated posture, grip count and endurance scale | A physical profile can track the posture after a corresponding local action. The pass never derives numerical capabilities from species, age, ethnicity, name or appearance. |

This conservative pass recognises selected English and French constructions, plus existing structured fields. It skips source-narrator passages, decision markers, endings and scenes with existing world rules. Text-based inferences skip unstable openings, such as a passage subject to an arrival or object-location rewrite. Quoted and conditional statements are excluded from direct extraction. Role evidence stays with the acting observer, and physical or social interpretation never grants a new character, device or private fact.

## Verification and coverage

The [upgrade verifier](../src/Numa.BookProcessing/Editions/EditionUpgrade.cs) preserves the authored passages and route identities. It repeats every passing original command sequence from its original start against the new package. It then verifies the candidate's own reports including the new receipts. New world data can cause an automatic probe to prefer a different starting scenario. The two sets of commands need not have identical lengths. Failed paths block staging.

The private `authoring/reanalysis.json` report lists source and candidate digests, the scene and field for each binding, its target, the basis for the change, and the SHA-256 of the UTF-8 evidence. Character positions are zero-based UTF-16 offsets in the source field. For a guide citation use the entry ID in `entries/<id>/description` across the combined guide and its modules. No copied source excerpts are needed in this report. `authoring/upgrade-rules.json` continues to list uncertain conditions for editorial review. A possible rule there cannot authorize a turn.

On 13 December 2026 the following independent 2.1.0 editions were staged. The full [source-backed tests](../tests/Numa.Checks/BookProcessing/Import/ReanalysisChecks.cs) use an original short fixture to exercise a bound tool, capacity, posture, explicit inability, witness isolation and quotation exclusion.

| Source | Enriched scenes | Citations | Candidate paths | Commands |
| --- | ---: | ---: | ---: | ---: |
| Gold Rush 1.10.3 | 10 | 11 | 17 | 345 |
| The Last Beacon 1.1.0 | 1 | 1 | 13 | 47 |
| Tom Sawyer 1.3.0 | 51 | 62 | 15 | 189 |
| War and Peace 1.3.0 | 152 | 173 | 13 | 512 |
| Four single-scene catalogue samples | 0 | 0 | 8 | 0 |
| **Total** | **214** | **247** | **66** | **1,093** |

All 247 evidence spans and 259 image digests were verified against the source editions. The 1,715 existing scenes retained their passages and authored actions. Results include three witnessed associations, six timed routes, one contextual item principle, 145 recollections, 21 impressions, ten perceptions, 56 sensory requirements, four existing-item prerequisites and one local physical limitation. None of these editions supplied all the numeric fields for an automatic body profile. No numeric profiles or attitude changes were guessed. Coverage is a count of the bindings supported by this pass. It does not establish that every meaningful passage has been understood.
