# Numa development plan · Milestones 211–240

**17 December 2026 · Active plan**  
Continues [milestones 1–210](story-engine-development-plan.md). A checked item means the named deliverable was verified. The seven phases are still open. Numeric targets below are proposed acceptance criteria unless explicitly marked as measured.

**First release goal.** A reader can explain why a particular character acted differently this time, point to the earlier choice that mattered, and discover a consequence that happened while they were elsewhere. Prove this in one playable reading before expanding the number of characters or books.

| Priority | What the reader should notice | Milestones | Depends on |
| --- | --- | --- | --- |
| 1. Deep character psychology | The same request gets a different response from a different person, or from the same person later. | 211–214 | Current cast and source evidence |
| 2. Meaningful consequences | A past decision changes what someone says, what can be done, or how events end. | 215–218 | 214 |
| 3. Autonomous world simulation | Other people make plans and act while the reader is away. | 219–222 | 216–218 |
| 4. Natural-language freedom | Conditions, exceptions and corrections survive interpretation. | 223–226 | 214, 218, 222 |
| 5. Narrative quality | The transition into an interactive passage feels like part of the novel. | 227–230 | Stable outcomes and interpreted intent |
| 6. Reader experience | A first-time reader can read, act, switch viewpoint and resume without instruction. | 231–234 | The first five phases exercised together |
| 7. Automated book conversion | A fresh import produces the same kind of experience in a different novel. | 235–240 | All earlier acceptance tests |

**Delivery order.** Milestones 211–229, 231–233 and 235–240 have offline checks. The [chapter 84 trial](autonomous-world.md) connects a witnessed choice, an independent decision and evidence on return. The independent comparison in 230 and observation sessions in 234 need participants. Publication and editorial acceptance remain separate decisions.

## What we measured

The [offline baseline](../tests/Numa.Checks/Playtests/Scenarios/StoryBaseline.cs) loads each external edition with its world files through the normal catalogue. Counts exclude endings and the opening picker. Viewpoint IDs exclude the narrator and can include several routes for one person. These are development packages. Live publication was outside this review.

| Package | Story format | Scenes | Viewpoint IDs | Only one scene | Scenes with people | Scenes with explicit person agency | Event rules / initiatives |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Gold Rush 3.0.7 | 19 | 860 | 227 | 152 | 94 | 0 | 2 / 0 |
| War and Peace 1.3.1 | 2 | 1,190 | 121 | 55 | 93 | 2 | 0 / 0 |
| The Last Beacon 1.2.1 | 2 | 5 | 2 | 1 | 2 | 0 | 0 / 0 |

An authored branch can work without a person-agency field. A short viewpoint can be intentional. Use these counts to choose scenes for review. The [Max walkthrough](../tests/Numa.Checks/Playtests/GoldRush/EditionWalkthroughChecks.cs) found decisions in all 92 playable scenes and contextual additions in 53. It does not measure whether those decisions matter later.

**The first gap is between authoring and play.** The current *Gold Rush* master matches the manuscript SHA-256 in 3.0.7. Its seven current cast registers contain 98 relationship records across 90 profiles in `behaviourProfile.towardMax`. The package’s private `authoring/project-cast-index.json` contains none of those records. The package still has other characterization, including 27 of 163 draft cast entries with phases. Keep the two inventories separate until identities are reconciled.

[BookProjectImporter](../src/Numa.BookProcessing/Import/BookProjectImporter.cs) packages profile documents, aliases and portraits. [CastPackage.BindProfiles](../src/Numa.BookProcessing/Workspace/CastPackage.cs) retains a private summary of up to 1,800 characters and reads one motivation line. In 57 of the 90 current profiles the interaction section begins beyond that limit. The full document remains available. Increasing a summary limit alone would leave the behavior untested.

## 1. Deep character psychology

**First demonstration.** In chapter 1 Max remembers a party and the signal he and Karla use to leave. Keep that memory intact in the novel. In a proposed playable version of the party, let Max signal, ask directly or say nothing. Karla can notice the signal only if she can see it. She can take charge of the exit in her own way. Another guest can observe the gesture without understanding it.

- [x] **211. Measure the starting point.** Record the assembled edition digest, cast and scene coverage, explicit behavior rules and event counts. Compare the source and authoring snapshot separately. The table above is the first run.
- [x] **212. Import the whole relationship record.** [Project and ZIP checks](../tests/Numa.Checks/BookProcessing/Import/BookProjectImportChecks.cs) cover changes after the first 5,100 characters, stable identity, private evidence, conflicting entries and manuscript-only inputs. [Book Studio](import-quality.md#private-relationship-review) now shows the period, cited chapters, motive and limits, response, original trait ratings, source section and SHA-256 fingerprints. The fresh *Gold Rush* trial retained 98 records across 90 profiles with 980 trait values. All subjects matched the authoring cast, with no conflicts. This measures the new importer. It leaves edition 3.0.7 and the public routes unchanged.
- [x] **213. Resolve who knows what and when.** [Identity review](../src/Numa.BookProcessing/Workspace/CastIdentityReview.cs) compared 227 existing roles with 90 source profiles. It linked 80 profiles to at least one role and recorded the 10 without a match for editorial review. The two Max roles and the Karla routes keep their identifiers. “Whenever Karla” is quarantined and “Nika” remains ambiguous. The [checks](../tests/Numa.Checks/BookProcessing/Analysis/CastIdentityChecks.cs) cover all five Karla periods, private recognition in chapter 33, disclosure in chapter 78 and the card in chapter 79. Undated evidence applies only in cited chapters. These dates grant no reader knowledge.
- [x] **214. Turn approved motives into decisions.** [Review an observable response](character-responses.md) beside the private evidence. [Core](../src/Numa.Core/Dialogue/CharacterResponses.cs) verifies the witness, identity, senses and boundaries before ranking replies by the actor’s goals, obligations, development, attitude and approved strength. An unsupported reply leaves the authored outcome intact. An [offline rebuild](../tests/Numa.Checks/Playtests/GoldRush/ResponseApprovalChecks.cs) changes one rating and checks the new reply, the unchanged opening and replay of the original edition.

**Pass when** every source profile has a binding or an explicit review finding. Account for all 98 records in this snapshot. Verify the five Karla periods at both sides of chapters 32/33, 47/48, 61/62 and 77/78. In the baseline chronology she recognises Max in chapter 33. Max cannot infer that fact solely from switching viewpoint. Compare signal seen, signal missed and a different witness. A profile-only edit must change the appropriate response in a new build, leave unrelated scenes unchanged and preserve old readings.

**Current coverage.** The offline draft from the 93-chapter project produced 17 choices within a relationship period. None came with confirmed observation by the relevant actor. Review each sightline against the passage before adding an immediate reaction. The separately authored 3.0.7 edition already has evidence for the chapter 83 trial. A new compilation and publication would be required to put approved changes in the reader.

### How to check the rest of the cast

The following are proposed playtests drawn from the current private cast registers. Each test changes one fact the person cares about. The expected difference must follow from that person’s priorities, even when two people have similar trait ratings.

| Profile and source | What to vary | Observable result to test |
| --- | --- | --- |
| Dr. Adriana Keane · clinicians, chapters 12–44 | Demonstrate a lift alone, or also explain where Max sets down the basket on the stairs. | The lift stays on record in both readings. Only the second gives Max a qualification he can bring to a later review. |
| Eddie Fenwick · hotel | Join the group’s joke, or ask how much Max owes for the frame. | One response buys a moment of belonging. The other establishes a sum Max can question later. |
| Alice Ainsley · city | Reach for the door immediately, or take time to turn. | Alice adjusts when she passes the bag. Max can feel the effort without Alice acquiring knowledge of his pain. |
| Annie Hewitt and Eleanor Reich · history and main cast | Follow Annie’s name in the household book, or copy only the menu. | Max can find a precedent for time off. Annie remains a historical source. Eleanor makes the current decision. |

For each recurring character, review a goal they would pursue without the protagonist, a competing obligation, a relationship that changes their decision and a limit on what they know. Mark gaps explicitly. Preserve period-specific trait levels and their source wording as private evidence. An attitude toward Max never automatically becomes the same attitude toward another person. Include a profile-free character and a one-scene witness in every review sample.

## 2. Meaningful consequences

- [x] **215. Prove one delayed consequence.** The [Karla regression](../tests/Numa.Checks/Playtests/GoldRush/EditionWalkthroughChecks.cs) forks at departure. Send the joke in one reading and request a photograph in the other. Make identical choices in chapters 14 and 22. Only the joke branch offers the airport message in chapter 30. Reject the other branch’s attempt to use that action, continue to chapter 31 and reload.
- [x] **216. Define the consequence of each key choice.** A reviewed response links a cause, a witness, an effect and an optional later choice, correction and deadline. The turn records actual observers, the winning response and the revision that prompted it. Competing offers from the same observation cannot be collected by asking again.
- [x] **217. Let the reader discover the difference.** The reply appears in the passage. A witnessed correction can close an offer. The [chapter 83 trial](../tests/Numa.Checks/Playtests/GoldRush/ResponseApprovalChecks.cs) adds a proposed Karla reply in memory only when Max glances at the plate. The party example remains a proposal. No revised edition was published.
- [x] **218. Compare matched histories in Studio.** [History review](../src/Numa.BookProcessing/Editions/EditionReanalysis.Histories.cs) replays both routes, checks the first change in wording, knowledge, access or destination, tries the restricted action on both branches and reports when the readings meet again. The [offline checks](../tests/Numa.Checks/Core/Characters/CharacterResponseChecks.cs) cover six controlled pairs. [Five additional pairs](../tests/Numa.Checks/Playtests/GoldRush/GoldRushHistoryChecks.cs) use the existing *Gold Rush* routes for Eddie, Graham, Karla, Dr. Keane and Nina.

**Pass when** six reviewed pairs across early, middle and late chapters include at least two changed conversations, two changed opportunities and two changed outcomes. Include one repaired consequence and one case where a non-witness correctly behaves the same. A changed label, an internal score or a new journal entry alone cannot satisfy a pair. Reload both branches and repeat with generation disabled.

**Evidence so far.** The six controlled pairs cover two replies, two opportunities and two endings in a test story. The five *Gold Rush* pairs verify existing callbacks through chapter 88. The new response trial uses a copy of the playable edition in memory. Editorial acceptance of six new *Gold Rush* pairs remains open.

## 3. Autonomous world simulation

- [x] **219. Establish the clock.** Extend the [chapter 84 travel test](../tests/Numa.Checks/Application/Reading/GeographyChecks.cs). After checking the rota, reception closes after 25 story minutes and the laundry van leaves after 36. Compare an immediate return with a longer wait. Test before, at and after each deadline. Record the order of simultaneous events.
- [x] **220. Give a person a decision.** Use [initiative](../src/Numa.Core/Actions/Planning/Initiative.cs) and [story events](../src/Numa.Core/Engine/StoryEvents.cs) to let an eligible character pursue an objective without waiting for Max. For example, propose a household member who can arrange a handoff only if informed, available and willing. Compare a trusted request, a broken promise and no message.
- [x] **221. Separate occurrence from discovery.** Resolve travel, competing duties, shared resources and interruptions once. Track what witnesses saw, what they report and what can be discovered on return. A reader-controlled role keeps its decisions in Read Together. Apply only the route’s documented rules to an unclaimed role.
- [x] **222. Bound and replay the work.** Process due events in stable order as story time advances. Stop at a choice or interruption. Bound work per advance and resume without losing events. Save event progress and outcomes with the turn. Opening a menu, turning pages, reloading or leaving the app closed must not advance the clock.

**Verified offline.** The current disk package exercises the real deadlines. An in-memory proposal adds the request to Karla. Its three branches show how her decision changes the outcome without revealing it to Max at the clinic. The [clock and request checks](autonomous-world.md) also cover 131 queued entries, lost sight, work conflicts, shared submissions, replay and forks.

**Pass when** the on-time and missed-van branches remain distinct, an independent actor changes one of them for a demonstrated reason, and Max learns the result only through evidence. Compare equivalent short waits and a single long wait up to the same interruption. Retries, forks and simultaneous shared submissions produce no duplicate event or cross-reading change.

## 4. Natural-language freedom

Use a bilingual test scene with a letter, a second possible recipient and a changing audience. Try “If Karla is alone, ask her about the letter without showing it. Otherwise wait.” Then try “Si Karla est seule, parle-lui de la lettre sans la lui montrer. Sinon, attends.” Change one condition at a time. If the reader cannot tell who is in the room, the reply must preserve that uncertainty.

- [x] **223. Capture the full request.** Extend [reader intentions](../src/Numa.Core/Actions/Intentions/ReaderIntentions.cs) to preserve actor, target, purpose, method, exclusions, condition, fallback and stopping point. Test paraphrases, indirect speech, pronouns and references to earlier actions in English and French.

[Capture checks](../tests/Numa.Checks/Application/Intent/RequestCaptureChecks.cs) preserve both examples, including the fallback. The reader stops without spending a turn when it cannot verify a restriction. The [clarification checks](../tests/Numa.Checks/Core/Actions/ActionGuidanceChecks.cs) cover two letters, a question about a letter and an explicit handover. The [input checks](../tests/Numa.Checks/Application/Choices/InputModeChecks.cs) compare clicks, typing, voice read-back and confirmed model proposals. The [sequence checks](../tests/Numa.Checks/Core/Actions/StepRevalidationChecks.cs) cover interruptions, restrictions and changes in who is listening.

- [x] **224. Resolve uncertainty before acting.** Use [action guidance](../src/Numa.Core/Actions/Intentions/ActionGuidance.cs) to distinguish a question, a supported action and a near match. If two letters fit, ask which one. If the only available action hands over the letter, explain the difference. Allow revision and cancellation without spending time or changing custody.
- [x] **225. Recheck each step.** Route suggested, typed, spoken and provider-proposed actions through [ReaderActions](../src/Numa.Application/Actions/ReaderActions.cs) and the same Core eligibility checks. Revalidate [sequences](../src/Numa.Core/Actions/ActionSequence.cs) after interruptions, changed participants or a viewpoint switch. Stop when a condition cannot be established. Never omit a restriction to force a match.
- [x] **226. Test unseen wording.** Extend [intent checks](../tests/Numa.Checks/Application/Intent/ExtendedIntentChecks.cs) and the [agency evaluation](agency-evaluation.md). Freeze 50 previously unseen requests per language before tuning. Include 30 executable, 10 ambiguous and 10 blocked requests. Record the first proposal, clarification, final user-approved action and achieved goal separately. The [scripted pilot](reader-benchmarks.md) deliberately commits the intended answer, so completing it cannot prove interpretation accuracy.

**Pass when** at least 27 of 30 executable requests per language are correct on the first attempt, all ambiguous or blocked requests leave state untouched until resolved, and no wrong action commits. Compare identical intentions across input modes and include interrupted multi-step actions. Report unsupported requests separately.

**Measured on 17 December.** Both first trials found errors. After corrections the two frozen sets reached 30/30 and 28/30 in English, and 28/30 and 28/30 in French. All six remaining requests asked for clarification. No incorrect turn committed. See [first runs and regression results](agency-evaluation.md#independent-wording-and-regression-runs) for the limits of these measurements.

## 5. Narrative quality

[StoryWriter.CanNarrate](../src/Numa.Application/Generation/StoryWriter.Composition.cs) protects prepared actions in editions with an authored voice, including *Gold Rush* 3.0.7. Replaying a chapter tests preservation. Judging new prose requires a separate set of eligible interactive passages.

- [x] **227. Define what may be written.** Keep manuscript paragraphs, quoted lines, fixed outcomes and existing voice policies intact. Start with offline fixtures for new reactions, side scenes and returns to the novel. Require explicit edition approval for any new generation path. Include different speakers, emotional registers and passage lengths.
- [x] **228. Carry the voice across the transition.** Resolve facts and speakers in Core first. Give the writer the current visible passage, permitted evidence, approved outcome and local style cues. Keep private motives, future prose and raw authoring files out. Extend [voice evaluation](../src/Numa.BookProcessing/Playtesting/VoiceEvaluation.cs) to cover dialogue and short detours separately from its comparable narrative passages.
- [x] **229. Test failures and recovery.** Apply [writing checks](writing-quality.md) to identity, knowledge, chronology, physical facts, dialogue, repetition and changes in tone. Inject an invented confession, a leaked motive and a provider timeout. Enforce existing draft, review and spending limits. Fall back to the prepared text and save the exact accepted result. Reload without another call or charge.

**Verified offline.** The [transition samples](../tests/Numa.Checks/Application/Narration/TransitionVoiceChecks.cs) separate narration, dialogue and short detours. The [recovery checks](../tests/Numa.Checks/Application/Narration/NarrativeRecoveryChecks.cs) use simulated provider responses and balances. No new generation path was authorized.

- [ ] **230. Run a blind comparison.** Pair authorized, held-out human continuations and generated responses to the same resolved action. Randomize origin, show the same preceding context and balance speakers and languages. Have independent readers identify origin and rate voice, continuity and dialogue from 1 to 5. Track eligible, attempted, accepted and fallback counts. Exclude fallbacks from generated samples and publish the acceptance rate beside the scores.

**Study prepared.** The [comparison protocol](blind-comparison.md) fixes the design at 32 readers and 32 passage pairs per language, with four speakers. The [offline forms and analysis](../scripts/blind_comparison.py) passed a synthetic trial. No authorized sample ledger or independent ratings were available, so the literary criterion remains open.

**Pass when** no accepted sample introduces a factual or viewpoint error. For each language, require the 95% confidence interval for origin accuracy to lie inside 40–60% and the lower confidence bound on the generated minus human mean rating to exceed −0.3 on each scale. Account for repeated readers and passages. Set sample size and analysis before collecting ratings. An underpowered or inconclusive result leaves the literary goal open.

## 6. Reader experience

- [x] **231. Keep the page quiet.** In [Read](../src/Numa.Web/Components/Pages/Read.razor), keep chapter movement, recall and remembering accessible as labelled controls on every page. Keep them out of the story choices. Show at most four eligible suggestions, tied to evidence already reached on the page. Preserve a clear way forward and room for the reader’s own words.
- [x] **232. Make viewpoint changes predictable.** Keep the compact character selector consistent in solo reading and [Read Together](../src/Numa.Web/Components/Pages/Together.razor). Offer only available roles. If two readers choose the same role, honor one claim atomically and leave the other reader in their current role. Preserve shared progress, private knowledge, notes and readiness rules.
- [x] **233. Preserve the reading position.** Check [pagination](../src/Numa.Web/wwwroot/reader-pages.js), audio, focus and paragraph position after resize, text size change, opening a map, closing an overlay, resuming and reconnecting. Page movement spends no turn. A pending action cannot follow a reader into another role.
- [ ] **234. Watch new readers use it.** Extend [opening](../tests/browser/library_openings.py), [appearance](../tests/browser/reader_appearance.py), [notes](../tests/browser/personal_notes.py) and [shared reading](../tests/browser/read_together.py) checks at 390 × 844, 1366 × 855 and 2560 × 1600. Include touch, keyboard and screen-reader testing. Give five first-time readers tasks without naming the controls.

**Verified in the main solution.** [Rendered reader checks](../tests/Numa.Checks/Application/Reading/ReadingContextChecks.cs) cover the separate role picker and chapter control, interruption choices and draft isolation. [Source input checks](../tests/Numa.Checks/Application/Choices/MarkerInputChecks.cs) reject later choices at a mid-chapter prompt. [Shared reading checks](../tests/Numa.Checks/Web/Shared/SharedReadingChecks.cs) cover both reading modes, conflicting role claims and stale input. Offline walkthroughs exercised all 93 shared chapters in *Gold Rush* 3.0.7 and the two roles in *Tom Sawyer* 1.4.2. The database race check requires a separate PostgreSQL test instance.

**Trial prepared.** The [first reading protocol](first-reader-trial.md) defines six tasks and the scoring rules. Offline browser fixtures passed at all three viewport sizes. They cover keyboard and touch, accessible names, text size changes, overlays, two-page highlights, narration and simulated remounts. The four integrated suites need a disposable library. A real screen reader and first-time participants remain untested.

**Pass when** at least four of five readers independently complete each task — start, act, recall, find the map, switch to an available character and resume. Record where they hesitate. Require zero unintended turns, lost positions, duplicate claims or disclosures in automated checks and observed trials.

## 7. Automated book conversion

- [x] **235. Unblock import of the current project.** [Project import](../src/Numa.BookProcessing/Import/BookProjectImporter.cs) lists missing historical Markdown reports under `output/history/` in the exports and audits area. Required files and unsafe paths still fail validation. Directory and ZIP regressions cover the exception. The offline *Gold Rush* trial imported 93 chapters, 90 profiles and 235 world records. All 477 placements matched across 469 distinct images.
- [x] **236. Prioritize editorial review.** [Studio review](import-quality.md) puts ambiguous identities, unresolved references, knowledge leaks, structural dead ends and contradictory motives first. It shows the source or inference behind each finding. A runtime restriction still needs a playtest.
- [x] **237. Derive choices from each book.** [Encounter proposals](../src/Numa.BookProcessing/Cast/FullRoleEnrichment.Encounters.cs) connect a participant and a cited event to a decision. A later response needs its own evidence. Tests cover English and French, quiet scenes, removed citations, retaining edited supporting roles, taking an action and passing it by.
- [x] **238. Rehearse a second novel from scratch.** The [conversion trial](conversion-rehearsal.md) compared clean, interrupted and profile-only *Gold Rush* imports. The unprepared *Jekyll and Hyde* manuscript produced two later decisions that can change the ending. Both paths survived a separate wording revision and re-import. Wider narrative acceptance remains open.
- [x] **239. Check repeatability.** The `rehearse` command repeats a fresh conversion, checks every source chapter, compares draft and package hashes, and reports what still differs when reader controls are excluded.
- [x] **240. Check the package before publication.** The read-only `readiness` command verifies the exact edition folder, media, opening routes and catalogue fingerprint. Its optional strict mode requires matching playtest evidence without priority findings or unresolved placements. See the [package checks](conversion-rehearsal.md#package-checks).

**Artwork verification.** The 65 authored routes use 120 exclusive photos and share eight more with the complete book. [Studio](../src/Numa.BookProcessing/Workspace/ApprovedArtwork.Routes.cs) checks the illustrated passages against the current local authoring package and the manuscript digest. The [trial](conversion-rehearsal.md) checks each use of a picture against its file, chapter, scene, text anchor and reader placement. A missing or mismatched reference stays open for review.

**Pass when** clean and resumed imports agree on normalized identities, evidence and playable routes. A profile edit invalidates only dependent content. The unseen novel must offer a coherent opening, a distinct alternate perspective, a later conversation that reflects a choice and two reachable, meaningfully different outcomes before manual rewriting. Verify every published reference and replay the current candidate independently. Hold publication on unresolved critical findings.

## Verification and release

Run these offline checks from the repository root with .NET 11. Use the newest numbered Gold Rush package available locally and check the published edition separately in the reader.

```powershell
dotnet build Numa.slnx -warnaserror
$env:NUMA_CHECK_LOCAL_POSTGRES = '0'
$checks = 'tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll'
$gold = Get-ChildItem '../NumaData/books/gold-rush' -Directory |
    Where-Object { $_.Name -match '^\d+(\.\d+){1,3}$' } |
    Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1 -ExpandProperty FullName
dotnet $checks --story-baseline $gold
dotnet $checks --story-baseline ../NumaData/books/war-and-peace/1.3.1
dotnet $checks --story-baseline ../NumaData/books/the-last-beacon/1.2.1
dotnet $checks --character-responses $gold
dotnet $checks --autonomous-world
dotnet $checks --current-edition
dotnet $checks --language-and-writing
dotnet $checks --reading-architecture $gold
dotnet $checks --together $gold
python tests/browser/literary_reader.py
python tests/browser/read_aloud.py
python tests/browser/voice_commands.py
python tests/browser/listening_options.py
python tests/browser/cinematic_reading.py
python tests/browser/reading_status.py
python tests/browser/continuation_review.py
python tests/browser/first_reader.py
dotnet $checks --geography
dotnet $checks --reading-context
dotnet $checks --journal-paths
dotnet $checks --check-agency
dotnet $checks --editorial-review
dotnet $checks --import-rehearsal
dotnet $checks --cast-revision
dotnet $checks --import-media
dotnet $checks --project-import '../../Prv/Gold Rush' $gold
```

For each phase keep the edition digest, matched inputs, expected and actual visible changes, and reload result. Compare [turn measurements](turn-measurements.md) on the same hardware for prepared and typed actions. Record median and 95th-percentile latency, allocations, saved bytes, provider requests, retries, tokens and cost. Investigate a repeatable slowdown above 10% before expanding coverage. Offline checks and replay require zero paid calls.

Keep manuscripts, artwork, packages and book-specific fixtures outside the application tree. Use the newest available edition of each book for active development. Archived editions and their readings are outside the current acceptance criteria. Version new contracts. Before publication run the separate [release gate](release-gate.md) with the dedicated Numa PostgreSQL instance, including restoration and rollback. Browser trials, human ratings and live generation are separate evidence and cannot be inferred from offline checks.

**Next change to make.** For 230, register the authorized material and collect independent ratings. For 234, run the disposable-library checks and observe five first-time readers. For conversion, review the alternate endings for fit with the author's voice and test the same checks on a novel with different kinds of decisions.
