# Numa story engine development plan

**Active plan** · See [milestones 211–238](next-development-plan.md) for the next seven priorities and their acceptance tests. The status and delivery order below cover the earlier implementation.

**Status · 15 December 2026.** All 210 milestones have implementations. Points 203–210 cover [decisions under uncertainty](story-format.md#decisions-under-uncertainty-in-format-23) and [review of alternative histories](reanalysis.md#reviewing-alternative-histories-in-format-23). Points 195–202 cover [automatic chapter review](reanalysis.md#automatic-chapter-review-in-format-22) and [reasoning across chapters](story-format.md#reasoning-across-chapters-in-format-22). Points 187–194 cover [connected decisions](story-format.md#connected-reasoning-in-format-21) and [checks across systems](reanalysis.md#checking-connected-decisions-in-format-21). Points 179–186 cover [practical reasoning](story-format.md#practical-reasoning-in-format-20) and [tests of consequences](reanalysis.md#checking-consequences-in-format-20). Points 171–178 cover [conversational reasoning, planning and conditional waits](story-format.md#conversational-reasoning-and-conditional-waits-in-format-19) and [automatic comparisons](reanalysis.md#testing-variations-in-format-19). Points 163–170 cover [character decisions and shared work](story-format.md#answers-initiatives-carriers-and-shared-work-in-format-18) and [automatic contradiction searches](reanalysis.md#finding-contradictions). Points 155–162 cover [reasoning and communication](story-format.md#reasoning-and-communication-in-format-17) and [paired playtests](reanalysis.md#comparing-equivalent-readings). Points 147–154 cover [experience and strategic behaviour](story-format.md#character-experience-in-format-16) and [edition enrichment](reanalysis.md#interactions-and-comparison). Points 139–146 cover [character reasoning, conversations, action timing, object functions and recall](story-format.md#decisions-conversations-and-physical-actions-in-format-15). Points 117–138 add [semantic connections](semantic-world.md), [planning and evaluation](decision-planning.md), [agreements and shared changes](society.md), and [persistent narrative threads and chronology](narrative-depth.md). The 2.9.0 format 23 candidates remain staged for review. Free-form coverage, independent literary ratings and broader language and production testing remain open.

The goal is for a reader to change a story in ways the author never anticipated and still recognise the book, its voice and its people. Every feature must work through the shared importer and engine. The author’s manuscript stays authoritative. Each reading owns its changes.

**Delivery order.** Begin with continuity (1). Build the consequence rules (4) before simulating off-screen events (3), then expand character behaviour (2), physical interactions (5), arcs (6) and pacing (7). Apply the reasoning and writing boundaries (8) and paired playtests (9) from the first milestone. Track latency and cost throughout.

**Codex usage.** For a tight allowance, try GPT-6 Luna at Low effort for a narrowly defined check such as 1A. Use GPT-6.2 Sol at Low for everyday implementation and Medium for changes spanning the engine, importer and saved readings. Reserve GPT-6.3 Astra at Medium for a difficult design review or a failure that persists across layers. These are suggested starting points for development. [Model guide](https://learn.chatgpt.com/docs/models) · [Usage guide](https://learn.chatgpt.com/docs/pricing)

## 1. Adapt later passages to the reading

**Observed problem.** In *The Second Key*, Ruth can pocket the red button on Saturday. Rejoining the complete book on Monday still gives the reader “the red button still lay on the worktable.” The engine already tracks the item. The displayed sentence contradicts its location.

- [x] **1A · Reproduce it offline.** Add a paired regression to [Numa.Checks](../tests/Numa.Checks/) using a small imported fixture with two visits to one place. Fork before the pickup. Take the item in one branch, leave it in the other, reload both and rejoin the complete book. Capture the conflicting sentence and the actual holder. Use existing test fixtures and a controlled provider. This task ends with a reproducible failing assertion.
- [x] **1B · Identify the affected words.** At import, link state-dependent claims to stable item, person and place IDs, source spans and the conditions they assume. Start with object location. Validate each citation and prepare a neutral alternative in the book’s voice. Keep original text available for source reading.
- [x] **1C · Resolve the passage.** Extend [SceneContinuity](../src/Numa.Core/Reading/Viewpoints/SceneContinuity.cs) and [ReaderActions](../src/Numa.Application/Actions/ReaderActions.cs) so each branch gets the correct passage. Preserve unaffected wording, dialogue attribution, intervention positions, journal entries and page boundaries. Save the resolved text for replay.
- [x] **1D · Handle larger divergences.** If the next event requires an unavailable person, object or fact, find a credible route back to the main story. When the original outcome becomes impossible, let the branch continue independently. Keep the original route accessible from the earlier fork.

**Done when** Monday mentions the button on the table only in the untouched branch. A character who missed the pickup can notice its absence without learning who took it. Verify the same behavior in the reader and Studio, after reload and with generation disabled. Repeat with a different object in another genre.

## 2. Give characters independent motives and memory

- [x] Generate time-specific objectives, intentions, habits, boundaries, secrets and commitments. Track directed relationships and distinguish observation, hearsay, mistaken belief and correction.
- [x] Let conversations and witnessed actions alter later decisions. Give characters plausible opportunities to initiate, help, refuse, investigate or tell someone else. Limit each decision to what that person knows.

**Done when** a promise made, kept or broken leads to distinct later behaviour. A witness can pass on an inaccurate account. Switching viewpoints and reloading preserve who believes what.

## 3. Let the world continue off screen

- [x] Schedule work, appointments and independent actions using story time, the actor’s location, knowledge and intentions. Record who could witness each event and how someone else might discover it.
- [x] Resolve due events when story time advances. Recheck their prerequisites, cancel obsolete events and apply each effect once. Persist pending events with the reading and isolate forks.

**Done when** a gate left ajar in *Gold Rush* can be noticed and closed off screen. Closing it first cancels that opportunity. Reloading, paging and revisiting a journal entry cause no duplicate event. Max learns about it only through a credible observation or report.

## 4. Track consequences across turns

- [x] Record each consequential action’s cause, participants, witnesses, story time, prerequisites and effects. Support immediate, delayed, cumulative, conditional, indirect and permanent effects.
- [x] Define how later actions can fulfil, cancel or compound an earlier consequence. Allow a purely local action to end without advancing a story arc.

**Done when** repeated broken promises can trigger a later refusal, a kept promise can avert it, and replaying the same turn never counts twice. The playtest can trace the refusal to the choices that caused it.

## 5. Extend physical interactions

- [x] Build on existing ownership, loans, placements and storage. Add condition, contents, capacity, visibility, accessibility, value, scarcity, deterioration and available uses where the setting supports them.
- [x] Let a custom prompt introduce a plausible everyday object. Track its identity across descriptions, transfers, consumption and return visits. Apply the same rules to suggested and typed actions.

**Done when** pocketed toast can go stale, a borrowed book can be returned once, and a missing brush changes the bargain in *Tom Sawyer*. The reader can spend time on a trivial action without advancing a plot milestone.

## 6. Track multiple independent story arcs

- [x] Give each supported arc its own progress, setbacks, dependencies, resolution and possible abandonment. Allow any mix of emotional, cultural, political, technological, investigative, physical or other developments, including none.
- [x] Link each change to evidence in the manuscript or to an event in this reading. Track what each viewpoint can observe at the current stage.

**Done when** a change to one arc affects another only through a recorded dependency. Verify a multi-viewpoint chapter in *War and Peace* and a quiet manuscript with no emotional arc.

## 7. Direct pacing and discovery

- [x] Rank eligible choices using unresolved consequences, character initiative, recent repetition, pacing and demonstrated reader interests. Offer at most four, with a useful way forward where available.
- [x] Recognise quiet exploration, avoid repeating declined suggestions and surface a pending event when its timing and the viewpoint make it relevant.

**Done when** a reader can linger in a room without triggering an unrelated crisis. A reader who follows the same clue across scenes gets a relevant opportunity when it becomes available, with private knowledge protected.

## Verification for milestones 1–7

- The initial paired check failed with Ruth holding the red button while Monday still put it on the worktable. It now passes after reload in both the reader and Studio. A second fixture tracks an amber seal. The checks cover preserved dialogue attribution, source markers, journal cuts and an alternate route when a prerequisite is unavailable.
- The timed gate event in Gold Rush 1.10.0 applies once. Latching first cancels it in the fork. Max observes the seated catch without learning who closed it. The continuous route through all 74 chapters also passed.
- The imported Workroom fixture covers a private appointment, the refusal after two missed errands, the alternate branch where a kept promise averts it, hearsay and correction, a returned loan, stale toast, an explicit arc dependency and a menu that follows an explored clue. The shipped editions cover the missing brush in Tom Sawyer and two viewpoints in one chapter of War and Peace. The quiet import checks still allow a manuscript with no emotional thread.
- The warning-as-error Release build and the complete Numa.Checks suite passed. The local sample measured 0.13 ms for one prepared turn and 0.65 ms for one typed turn, with zero generation calls and a 6,127-byte serialized fixture after four turns. These are sample measurements. The `Numa.Story` meter exposes stage timing, provider attempts, retries, token use, reported cost and serialized save sizes. Points 95 and 96 add live pilot and PostgreSQL measurements.

## 8. Separate reasoning from literary composition

- [x] Resolve the intention, retrieve visible context and evaluate character reactions. Validate proposed effects in Core and check the next passage against the resulting state before requesting prose.
- [x] Compose only the affected prose in the manuscript’s voice. Independently check it against the approved outcome and disclosure rules. Use a prepared alternative if generation fails. Several steps can share one call.
- [x] Save the resolved turn, menu and pending consequences together in PostgreSQL. Use the resulting passage for dialogue attribution, images and sound.

**Done when** a generated passage that opens a still-locked door is rejected before display. A retry or reload preserves one consistent outcome, its exact wording and the same eligible choices.

**Verified 2026-12-13.** The original reader accepted a generated opening of a locked door. [Composition checks](../tests/Numa.Checks/Application/Narration/CompositionChecks.cs) now reject that draft before review, exercise the prepared fallback and verify the separate branch where using a key does open the door. A conditional arrival and a moved object can both change the same passage. [Dialogue and detour checks](../tests/Numa.Checks/Application/Narration/SideSceneSafetyChecks.cs) cover speaker evidence, rejected disclosures and saved options. [Media checks](../tests/Numa.Checks/Media/Presentation/PassageMediaChecks.cs) cover the visible page, adapted art and saved speech.

The Release build with warnings as errors and all Numa checks passed, including the 74-chapter reading. [Retry checks](../tests/Numa.Checks/Application/Journal/TurnReplayChecks.cs) ran against the dedicated local PostgreSQL database with `NUMA_CHECK_LOCAL_POSTGRES=1`. Two concurrent submissions shared a single composition. Retrying and reopening the saved turn made zero further provider calls, and the gate event fired once. Model responses were controlled. Point 95 adds provisional live model cost and latency budgets.

**Cross-book regressions.** [Condition checks](../tests/Numa.Checks/Core/Actions/ConditionLanguageChecks.cs) exercise simultaneous restrictions on distinct objects, including two with the same noun, and a French description that becomes true only after a state change. [Custody checks](../tests/Numa.Checks/Core/Continuity/CustodyContinuityChecks.cs) exercise changes of recipient and edition-supplied German and Japanese phrasing. [Disclosure checks](../tests/Numa.Checks/BookProcessing/Analysis/GenericDisclosureChecks.cs) cover unsegmented text, multiple source markers and old event memories. [Location checks](../tests/Numa.Checks/BookProcessing/Analysis/PassageClaimChecks.cs) cover a reviewed French alternative, changed object names, multiple locations in one chapter and ambiguous references. The full suite passed with the local PostgreSQL checks enabled.

## Manuscript-derived situations

The [shared story format](story-format.md#manuscript-derived-situations) now lets Studio discover persistent circumstances from each manuscript. Their names, units and states come from evidence. Each reading keeps its own history, and the same checks govern a typed choice, a suggestion and a scheduled update.

The [import checks](../tests/Numa.Checks/BookProcessing/Import/SituationImportChecks.cs) use controlled responses to exercise an unfamiliar mechanism, signed measurements, written quantities, changing conditions and linked payments. The [source timeline](../tests/Numa.Checks/Core/Continuity/SituationTimelineChecks.cs) checks what becomes known before and after a marker. The [engine checks](../tests/Numa.Checks/Core/Continuity/SituationChecks.cs) cover eligibility, limits and events that become obsolete. The [reader checks](../tests/Numa.Checks/Application/Choices/SituationViewChecks.cs) verify visibility, dialogue, exact replay and isolated forks through both storage implementations.

## 9. Playtest with automated virtual readers

- [x] Extend the [import playtest](../src/Numa.BookProcessing/Playtesting/EditionPlaytest.cs) with readers who follow the source, explore, contradict events, pursue relationships, move objects, switch viewpoints or use only custom prompts.
- [x] Compare paired branches. Report contradictions, forgotten events, impossible actions, private knowledge leaks, repetition and dead ends. Include the edition, starting point, action sequence and first failing turn for replay.

**Done when** the report catches deliberately seeded failures and reproduces them offline. Show which paths ran, which used live models and which were skipped. Include *Gold Rush*, the imported classics and a previously unseen manuscript.

**Verified.** [The runner](../src/Numa.BookProcessing/Playtesting/VirtualReaders/VirtualReaders.cs) uses the same navigation as Studio. [Seeded checks](../tests/Numa.Checks/BookStudio/Playtesting/SeededVirtualReaderChecks.cs) reproduce all six fault classes on fresh loads and also compile an unfamiliar manuscript. [Catalogue checks](../tests/Numa.Checks/BookStudio/Playtesting/VirtualReaderChecks.cs) cover the full authored route, the delayed event, both imported classics, edition mismatch, command replay and cancellation. The report distinguishes skipped opportunities, bounded probes and endings. Offline checks cannot establish the quality of live model responses.

## 10. Let each viewpoint perceive the scene differently

- [x] Apply an evidenced set of sensory channels to observations, dialogue, witnesses, available actions and media. Support senses named by the book.
- [x] Expose only available cues and withhold masked details from generated continuations. Test the same place from two viewpoints.

**Verified.** A character can detect an echo while another perceives a smell. A visual witness can miss an audible exchange. Changing the environment can mask a cue and remove the action it supports. See [world rule checks](../tests/Numa.Checks/Core/World/WorldRuleChecks.cs).

## 11. Persist physical consequences of the environment

- [x] Apply declared effects to exposed objects by stable ID. A sheltered or carried object can avoid exposure. Preserve the resulting condition through movement, reload and journal forks.
- [x] Restrict actions while an object has a blocking condition. Let a supported restoration remove it.

**Verified.** An exposed sheet remains wet after the weather clears. Restoring it in one branch leaves the other branch unchanged. The importer validates rule citations and keeps them in the [editorial draft](../src/Numa.BookProcessing/World/Rules/CitedSceneWorld.cs).

## 12. Respect spatial access and travel time

- [x] Distinguish an object being visible from the character being able to reach it. Apply the same restrictions to suggestions and typed actions.
- [x] Bind a journey to an existing link between places. Support a prerequisite, temporary environmental barriers, an optional cited distance and the total duration. Resolve due events during the crossing.

**Verified.** The [import check](../tests/Numa.Checks/BookProcessing/Import/WorldImportChecks.cs) preserves the intended route when choices are reordered and leaves an alternative when fog prevents crossing. The runtime checks include a seven-minute journey with an event due four minutes into it. Unconnected locations have no inferred route.

## 13. Let abilities change during a reading

- [x] Record when practice, instruction, equipment or a change in condition grants or removes an ability. Revalidate it at the next attempt. Demonstrate different outcomes after a fork.

The [development checks](../tests/Numa.Checks/Core/Characters/DevelopmentChecks.cs) compile cited rules, cross a threshold, fork before the change and recheck availability. Equipment and condition requirements use current custody and current knowledge.

## 14. Let characters revise their own plans

- [x] Give off-screen actors a choice between feasible actions. Replan when a prerequisite fails or new information reaches that actor. Preserve a reason for each decision.

[Scheduled decisions](../src/Numa.Core/Engine/StoryEvents.cs) check ordered alternatives again when due. Weather, an observed report and a missed report can produce different results. A journal fork drops later decisions. Reasons stay private.

## 15. Develop character responses over time

- [x] Derive gradual changes in expectations, confidence and habits from repeated experiences. Verify that an isolated incident and a sustained pattern can lead to different responses.

The manuscript defines each [track](../src/Numa.Core/Characters/CharacterGrowth.cs), the experiences that change it and the responses it can unlock. The tests compare one encounter with repeated practice and check whether an observer learned of the action.

## 16. Resolve complex intentions in steps

- [x] Break a longer request into feasible actions with explicit stopping points. Keep completed effects when an interruption makes the remaining steps impossible.

[Reader and Studio checks](../tests/Numa.Checks/Core/Continuity/SequenceAndVolumeChecks.cs) spend a limited resource and stop before spending it again. The reader chooses each next step. A switch of viewpoint clears the queue. The [mobile browser check](../tests/browser/virtual_readers.py) reloads before completing a second action.

## 17. Extend the world beyond prepared routes

- [x] Review proposed people, places and objects against the setting. Preserve accepted additions, their origin and their effects in that reading.

The [review checks](../tests/Numa.Checks/Core/Stories/DivergenceChecks.cs) reject missing evidence and incomplete reviews. Accepting a proposal records its origin and gives the observing character a recall action. Other characters do not inherit that memory.

## 18. Support lasting narrative divergence

- [x] Sustain a new branch and its own ending when returning to the manuscript would contradict a committed change. Keep the original route accessible by forking earlier.

The reader marks the commitment before selection. The tests play two distinct endings offline, check the PostgreSQL shelf on reload, extend an active branch with a controlled provider and use an earlier fork to reach the original ending.

## 19. Coordinate sound, speech and illustration

- [x] Check that all media reflect the same moment, viewpoint and disclosure limits. Test transitions after a changed location, audience or physical condition.

[Media checks](../tests/Numa.Checks/Media/Presentation/PassageMediaChecks.cs) exercise sound and dialogue offsets after environmental edits, page boundaries, changed audiences, inaccessible portraits and incompatible illustrations. The browser checks follow the room change forward and back.

## 20. Maintain continuity over longer works

- [x] Test histories spanning hundreds of chapters and explicitly linked volumes. Restore established entities and commitments without exposing future information.

A [300-chapter fixture](../tests/Numa.Checks/Core/Continuity/SequenceAndVolumeChecks.cs) crosses a volume boundary after six reloads. Additional cases test a changed custodian, a cleared promise, a stale report, a widened audience and an unrelated room with a reused scene ID. The three principal routes reproduced in 152, 36 and 365 commands for *Gold Rush*, *Tom Sawyer* and *War and Peace* respectively. A separate offline sample of 1,000 readers per edition flagged no failures in 44,208 commands. The sample covers up to 24 commands per reader.

## 21. Discover actions during play

- [x] Bind a previously unwritten method to one evidenced principle, a uniquely identifiable target and a permitted effect. Recheck access, capabilities and consequences before committing. A second review checks the method against the reader's whole request. An edition can also offer reusable command templates offline.

## 22. Make discoveries interactive

- [x] Let a reviewed addition support physical interaction, conversation or travel when evidence permits it. Preserve identity, origin, custody, consumption and relationship changes. A passing observation alone still grants no permission.

## 23. Let characters initiate encounters

- [x] Activate, prioritise, defer or abandon objectives as characters acquire information and relationships change. An actor can initiate an exchange during an unrelated reader action. Off-screen plans can depend on that actor's attitude.

## 24. Evolve identities and capabilities

- [x] Project the character's current description, physical capabilities and communication profile from learned or lost skills, equipment and conditions. Check the same profile when offering and executing actions and when composing dialogue.

## 25. Resolve social influence

- [x] Represent attempted persuasion, deception, misunderstandings, suspicion, trust, reputation and conflicting loyalties. A witnessed action can alter an observer's response. Private interpretations remain separate from established facts.

## 26. Support uncertainty and partial success

- [x] Resolve attempts against declared chances, skill, environmental difficulty and prior partial progress. Save each result. A failed or partial attempt interrupts pending steps. Replaying a choice at the same instant produces the same result.

## 27. Keep track of connected places

- [x] Enter and leave newly discovered places one connection at a time. Track elapsed time, occupants, object placement, restrictions and a way back. A person seen at a distance need not be available for conversation.

## 28. Continue an independent story across chapters

- [x] Carry an irreversible decision, chapter objectives and progress through additional reviewed chapters. Retain playable endings and require explicit approval for a metered continuation. [Branch checks](../tests/Numa.Checks/Core/World/LivingWorldChecks.cs) cover ten successive generated chapters using controlled responses.

## 29. Develop shared and private memories

- [x] Remember participants' direct experiences, witnessed behaviour and personal associations. Keep attitudes directional. Give a returned viewpoint its own version of the encounter and restore the appropriate history after a fork.

## 30. Repair continuity problems

- [x] Reject a contradiction before display. In format 11 a material composition error can trigger one fresh draft from the verified outcome and a new review. A failed repair or disclosure check falls back to the prepared text. A rejected draft stays out of the next prompt.

## 31. Adapt spoken delivery

- [x] Use the existing casting key with reviewed line directions, applicable character state or a local attribution. Support whispering, hesitation, strain, raised voices and interruptions. Preserve narrator neutrality.

## 32. Place sounds in the scene

- [x] Update direction, movement, distance and material filtering without restarting compatible layers. Enforce hearing limits and the ten-source ceiling. Browser checks measure the rendered signal.

## 33. Select illustrations for the current reading

- [x] Select reviewed plates and portraits using disclosed conditions, identity, surroundings and arrival state. Check the actual served bytes against approved hashes and withhold incompatible images. Alternative art requires preparation and review.

## 34. Support group conversations

- [x] Coordinate several speakers with language checks, gestures, silence, indirect answers, interruptions and marked overlap. The audio player keeps the lines sequential for intelligibility. [Social checks](../tests/Numa.Checks/Core/Characters/SocialDynamicsChecks.cs) cover perspective and hearing differences.

## 35. Adapt narrative rhythm

- [x] Derive pacing, sensory detail and target response lengths from the manuscript and recent play by this viewpoint. Use the resulting direction for generated prose, dialogue and independent continuations. Preserve authored passages.

## 36. Discover the rules of the setting

- [x] Analyse cited manuscript evidence for physical, social, cultural and speculative constraints. Independently review proposed rules. Bind exact action labels, objects, tools, senses, skills and quantities to stable identities and preserve an unguarded path.

## 37. Compare possible consequences

- [x] Compare the proposed change to waiting for the same elapsed time. Project up to four pending deadlines over the following four hours. Compare effects and available actions without executing hypothetical events in the reading. Reject an inconsistent immediate state.

## 38. Audit changes

- [x] Store a private [continuity record](../src/Numa.Core/Engine/StoryAudit.cs) on consequential turns, with subjects, changes, causal revisions, known audiences and projected differences. Reader views and model prompts exclude the private audit.

## 39. Adapt model selection

- [x] Optionally select a fast or deeper model and reasoning effort within each text task according to complexity, configured time targets and estimated cost. Keep preferred models, credit limits and other roles independent. [Controlled checks](../tests/Numa.Checks/Core/Actions/LawChecks.cs) cover alternate routing, cost and latency thresholds.

## 40. Adversarial playtests

- [x] Probe impossible commands, missing contacts, premature actions, forged intervention offsets and oversized sequences. Check that rejection leaves state untouched and that the next command succeeds after a fresh load. Follow longer alternative paths, compare untouched forks and replay the recorded commands.

**Verification.** Four paired stress readings per book reached endings on both sides in Gold Rush 1.10.3, Tom Sawyer 1.3.0 and War and Peace 1.3.0. The principal stress routes used 293, 62 and 626 commands respectively. Separate runs of 1,000 seeded readers per edition flagged no failures in 44,208 commands. The import checks, media fixtures and controlled reviews supply coverage for rules and artwork absent from those published editions.

## 41. Discover new concepts while reading

- [x] Propose and independently review a mechanism absent from the edition. Give it named states, transitions, prerequisites and optional holders. Commit the first action once and make supported follow-ups playable offline. A [three-person transfer](../tests/Numa.Checks/Core/Stories/EmergentChecks.cs) checks ownership of a specific recollection.

## 42. Trace indirect consequences

- [x] Schedule an effect from another resolved event. Check its own prerequisites, time and actor. Preserve parent links through long waits, changes of scene and journal forks. Reject unknown causes and cycles.

## 43. Model identity and recognition

- [x] Maintain a separate identification for each observer. Apply aliases, mistaken identities, disguises and later recognition to names, contacts and portraits. Suppress descriptions that would reveal a concealed identity.

## 44. Keep perceptions subjective

- [x] Keep impressions, dreams, illusions, misunderstandings, expiry and corrections in the observer's history. Protect other viewpoints from the private interpretation.

## 45. Let characters deduce and investigate

- [x] Combine acquired clues, form a tentative hypothesis and test it against support or contrary evidence. Let an interpretation change which questions and decisions are available.

## 46. Let personal boundaries change

- [x] Record repeated experiences and evidence-driven changes in attachment, aversion, fear and preference. Respect the current character's boundaries on the next attempt.

## 47. Account for physical embodiment

- [x] Combine posture, occupied grips, stored and held objects, garments, energy, recovery and clearance. Validate cited physical profiles in Studio. The [body checks](../tests/Numa.Checks/Core/Stories/EmergentChecks.cs) independently change each constraint.

## 48. Run a continuous story clock

- [x] Use a configurable calendar, seasons, birthdays, recurring routines, time jumps and same-event viewpoints. A flashback requires a previous visit and preserves present time.

## 49. Model groups

- [x] Give groups members, interests, individual positions and a quorum. Update shared decisions as members gain evidence.

## 50. Spread reports through the world

- [x] Pass attributed reports through supported contacts, respecting presence, language and hearing. Keep the report's source and distinguish it from firsthand evidence. See [character perspectives](character-reality.md).

## 51. Interpret contextual requests

- [x] Resolve incomplete labels, references to previously handled items, pronouns and conversational follow-ups against currently eligible actions. Preserve the possibility of refusal or clarification.

## 52. Remember recurring instructions

- [x] Keep standing instructions in the current character's reading. Recheck eligibility on each use. A fulfilled recurring instruction can become ready again.

## 53. Apply conditional instructions

- [x] Check time, location, possessions, observations or current knowledge before carrying out an order. Private event IDs cannot satisfy a visible condition.

## 54. Allow interruption

- [x] Stop waits at an eligible scheduled interruption. Preserve completed effects and pause a longer request after an interrupting encounter, partial success or failure.

## 55. Pursue several intentions

- [x] Maintain up to eight outstanding goals or orders per viewpoint and support individual completion, cancellation and fair selection of ready work.

## 56. Change viewpoint during an event

- [x] Preserve the current minute and shared consequences across a declared simultaneous moment. Rebuild the scene with the new character's senses, language and knowledge.

## 57. Direct external developments

- [x] Introduce an external occurrence with a prepared cue or a reviewed proposal. Ground the event in the setting and verify any response it creates.

## 58. Set narrative freedom

- [x] Support Faithful, Guided and Free modes with different permissions for new developments, reversible diversions and independent routes.

## 59. Give inactivity consequences

- [x] Wait, remain silent or wait until a decision is due. Advance the clock and resolve other participants' actions while the viewpoint does nothing.

## 60. Ask for clarification

- [x] Present plausible eligible completions when a request is ambiguous. A weak similarity can prompt a question. Only a clear selection changes state. The [reader controls](reader-intentions.md) are shared with Studio.

## 61. Differentiate how characters reason

- [x] Give individuals evidence thresholds, caution, biases, reasoning approaches and an emotional vocabulary. Share only the appropriate performance cues with the dialogue writer.

## 62. Preserve subtext

- [x] Separate the words spoken, the speaker's objective, the listener's interpretation and the established facts. Let competing commitments change a response.

## 63. Preserve literary technique

- [x] Extend cited voice analysis to syntax, vocabulary, shifts of narrative distance, comic timing and rhetorical devices. Supply local measurements of sentence length, clauses, speech and vocabulary during composition.

## 64. Foreshadow emerging events

- [x] Permit a grounded sensory cue before a pending event when its site, timing and audience match. Keep the private intention and future outcome out of the cue.

## 65. Detect repetition

- [x] Check recurring phrases and repeated sentences against recent narration by the same viewpoint. Reject or repair repetitive generated passages and dialogue while preserving authorised text.

## 66. Sustain emotional continuity

- [x] Let reactions accumulate or diminish over story time. Use the resulting disposition and remembered encounters in later decisions and exchanges.

## 67. Compose active encounters

- [x] Support arrivals, departures, interruptions and observable background activity. Update the active cast and dialogue eligibility when someone enters or leaves.

## 68. Adapt the score

- [x] Offer an optional instrumental score with a recurring motif, changing pulse and harmony, transitions and independent volume.

## 69. Preserve visual identity

- [x] Bind dated character, appearance, clothing, prop and setting stages to the art plan. Verify trusted reference bytes and separate incompatible appearances. New images still require human review.

## 70. Coordinate cinematic playback

- [x] Synchronise narration, cast delivery, atmosphere, music, images and page progression. Pause at a decision. See [cinematic reading](cinematic-reading.md).

## 71. Assess imports

- [x] Flag potential missing participants, uncertain names, weak relationship evidence and incomplete setting coverage. Link the [editorial findings](import-quality.md) back to their source.

## 72. Track evidence and confidence

- [x] Distinguish source evidence, supported inference, proposals and reader changes in the editorial report. Keep runtime origins, exact supporting phrases and reader corrections with each reading.

## 73. Prepare optional details on demand

- [x] Allow fresh imports to defer optional decorative detail. [Study](on-demand-study.md) retrieves a visible passage or approved entry, optionally reviews a new interpretation and reuses it only under compatible conditions.

## 74. Retrieve indirectly related memories

- [x] Combine rare-word ranking with links through topics, fixtures, objects and events. Check each record against the audience before expanding links. Test recall across 3,000 intervening memories.

## 75. Learn reading preferences

- [x] Adapt menu ranking, pace, exploratory detail, conversational emphasis and guidance to recent choices in the reader's branch. No cross-book profile is required.

## 76. Prepare likely next material

- [x] Prepare local setting indexes and style summaries for the current scene and up to two likely destinations. Opt-in media preparation is bounded and keeps cloud synthesis tied to playback.

## 77. Recover from model failures

- [x] Offer a [same-task fallback](adaptive-routing.md) with a shared deadline, price checks, cumulative credit reservations and cancellation. Preserve prepared outcomes if both attempts fail.

## 78. Evaluate generated passages

- [x] Check narrative coherence, voice, natural dialogue, emotional credibility and specificity. Require the format 12 reviewer to approve each dimension before display. Keep the prepared passage if a fresh draft fails.

## 79. Run live model playtests

- [x] Run a bounded [local model reader](live-playtests.md) across books, viewpoints, languages and a nonhuman character. Separate free requests, model selections, forced transitions, accepted generated passages and fallbacks. The initial benchmark sampled 2,100 local reader responses. The offline resolver accepted 70 of 471 unstructured requests. Separate live composition tests checked the writing and review path.

The follow-up separates requests needing confirmation from refusals. It checks the choice of target, preserves later steps and records why a draft failed or recovered. The [comparison](model-comparison.md) reports paired offline requests separately from model-only interpretation and writing.

## 80. Let readers correct a detail

- [x] Record a correction to a known quantity, supported same-holder concept state or eligible private recollection. Apply it to later decisions and preserve the original journal and manuscript. See [evolving concepts](evolving-concepts.md) for scope and examples.

## 81. Upgrade existing editions

- [x] [Create independent format 12 candidates](edition-upgrades.md) and compare the prior routes, assets and save identities. All eight directory packages have candidates. Four were single-scene catalogue samples and remain samples.

## 82. Understand more free-form requests

- [x] [Offer relevant actions](extended-intents.md) for a subject, clarify partial targets and support inventory questions. The 350-request replay gained two direct matches and three clarifications. Coverage remains limited.

## 83. Apply compatible improvements to older books

- [x] All supported formats now share the same [literary checks and bounded repairs](writing-quality.md) for eligible live narration. Existing journal text is replayed unchanged. Book-specific rules still require evidence.

## 84. Extend multilingual physical actions

- [x] [English and French requests](extended-intents.md) share item identity, access, capacity, handling, placement, transfer, clock and confirmation checks.

## 85. Discover concepts from ordinary requests

- [x] A [free-form request](evolving-concepts.md) in a legacy scene can propose an unmodelled mechanism during the existing live call. Require exact first-step binding, visible evidence and a second independent review.

## 86. Run complete stories through configured models

- [x] [Two synthetic routes](reader-benchmarks.md) reached their endings after twelve decisions each and three reloads per reading. Only original synthetic data was used.

## 87. Calibrate prose review

- [x] [Compare material changes](writing-quality.md) with equivalent paraphrases, respect negative facts and permit a recurring objective in otherwise distinct prose. Keep disclosure and quotation checks. The independent rating workflow can measure remaining errors.

## 88. Identify possible missing world rules

- [x] [Import quality](import-quality.md) flags source sentences for review. Existing packages can be checked using the [edition audit](edition-upgrades.md). Candidate rules cannot automatically authorize actions.

## 89. Evaluate character consistency over long readings

- [x] [Track changes](long-run-evaluation.md) in relationships, personal development, memories and reports across turns and reloads. Two synthetic 221-turn branches test distinct outcomes and deliberately corrupted histories.

## 90. Catch contradictions across chapters and branches

- [x] [Monitor the event history](long-run-evaluation.md) for resurrected facts, stale statements and incompatible reports. Paired stress runs check branch isolation.

## 91. Respond to unexpected actions

- [x] [Ground previously unprepared observations](extended-intents.md) in the specific visible subject. Offer reachable alternatives and use a reviewed mechanism when a new persistent effect has support.

## 92. Evaluate sustained literary voice

- [x] [Compare windows of generated and authored narration](long-run-evaluation.md) for the same viewpoint. Report changes in rhythm, syntax, vocabulary and distant repetition. Synthetic drift tests passed. The two live routes were too short for sustained comparisons.

## 93. Exercise cloud narration

- [x] [Test synthetic lines](reader-benchmarks.md) for a narrator and two speakers with English and French pronunciation and changes in delivery. Check named voice stability and playable audio. Accent and performance quality remain subjective.

## 94. Check adaptive sound and illustration continuity

- [x] [Exercise media changes](long-run-evaluation.md) over 240 seeded free-form turns on three branches. Retire obsolete weather observations while preserving unrelated sound sources. Verify reviewed artwork selection and withheld variants.

## 95. Measure live costs and latency

- [x] [Compare observed usage](reader-benchmarks.md) with explicit development targets for interpretation, writing, review, speech and a projected 100-turn reading. No production caps or account settings were changed.

## 96. Measure database growth

- [x] [Measure PostgreSQL storage](storage-benchmark.md) at nine checkpoints across 2,601 turns. Compare uncompressed save bytes, column size and read and write latency. Verify cleanup.

## 97. Cover skipped scenarios

- [x] [Add replayable controls](long-run-evaluation.md) for unmarked text, a clock with no due events and a missing object. Exercise positive opportunities in controlled editions. Keep unavailable opportunities and live requests marked as skipped in offline reports.

## 98. Introduce independent human ratings

- [x] [Prepare blind English and French forms](reader-benchmarks.md) and score independently submitted assessments with positive and negative controls. The collection and scoring workflow passed browser tests. No human ratings have been collected.

## 99. Interpret intended actions

- [x] [Resolve semantic requests](agency-evaluation.md) using the current action pool, target, visible conditions and intended effect. An uncertain method remains a question. Live alternatives must reference a current opaque ID.

## 100. Explain what prevents an action

- [x] Give context-specific English or French feedback for unsupported access, observation, route, tool, transfer, missing target and passage scope. Preserve the journal and avoid disclosing hidden conditions.

## 101. Suggest other methods

- [x] Offer reachable in-place actions and alternative methods for the same goal. Explain uncertainty and require confirmation. Validate the selected label again.

## 102. Keep conversational context

- [x] [Handle corrections and references](agency-evaluation.md) to displayed options, the previous choice, a named listener's earlier question or an outstanding plan. Check the original speaker, language, memory and current access.

## 103. Reanalyse existing editions

- [x] [Reanalyse published evidence](reanalysis.md) and write separate, source-linked candidates. Eight packages were staged at 2.1.0, with 247 verified evidence spans across 214 scenes. Four catalogue entries remain short samples.

## 104. Discover world rules during ordinary play

- [x] During an eligible live continuation, [independently review a missing rule](evolving-concepts.md) and record its current state. Offer its first action separately. An unsolicited observation cannot transfer memory, suppress an option or act for the player.

## 105. Link changing situations

- [x] [Trigger consequences](evolving-world.md) when a tracked value enters a range. Recheck delayed effects when due, record their cause and reject unbounded or cyclic chains.

## 106. Let earlier choices change later routes

- [x] Gate an optional action or independent ending on distinct earlier acts by that character. Support reloads and divergent forks, and preserve a route onward.

## 107. Give characters independent responses

- [x] Let off-screen actors re-evaluate feasible actions using their experiences and preferences. Apply witnessed social effects only to supported observers.

## 108. Adapt physical and psychological demands

- [x] [Connect demonstrated practice](evolving-world.md) to effort and later choices. Respect personal limits, evidence and differences between an isolated event and sustained practice.

## 109. Learn voice by circumstance

- [x] [Prepare context-specific guidance](writing-quality.md) for dialogue, description, tension, humour and intimacy. Compare against patterns from the same viewpoint's known passages. Conditions remain interpretive hints.

## 110. Repair only the affected prose

- [x] Target one unambiguous sentence when quantities or a negative change and the outcome is rejected. Recheck the assembled text. Never send rejected prose as an instruction or approve a duplicate rejected outcome.

## 111. Allocate space according to significance

- [x] Distinguish a brief action from a transition or new visible consequence. Use the actual receipt and prior rhythm to size narration while preserving supported events and quotations.

## 112. Develop emergent narrative arcs

- [x] [Derive threads](evolving-world.md) from repeated personal actions, practice, objects or known changes. Ground optional continuations and endings in those threads. The reader chooses whether to commit.

## 113. Reduce sequential generation work

- [x] Answer explicit method questions locally where possible, skip redundant review calls, size output allowances and prepare the shape of likely continuations without dispatching speculative provider traffic. Tests measure saved calls. End-to-end speed still depends on the provider.

## 114. Save only the new journal material

- [x] [Append sealed PostgreSQL history](incremental-saves.md) with a versioned active snapshot. Verify existing readings, ownership, stale submission protection, replay, independent forks and deletion.

## 115. Give virtual readers independent goals

- [x] [Run autonomous English and French trials](agency-evaluation.md) through ordinary typed input. Follow the actual route even on failure. Two live runs completed all four objectives each, using US$0.299072 in total.

## 116. Measure lasting consequences

- [x] [Compare branches](agency-evaluation.md) after 5, 20 and 100 committed turns, distinguish visible and internal differences and align nearby visits separately. Explicitly mark missing coverage. A controlled test verifies a choice that appears later and remains available at turn 100.

## 117. Build a semantic world model

- [x] [Connect names, signs, roles and routes](semantic-world.md) to their sources and the active character's history. A graph inference can suggest a current choice with confirmation. It cannot grant an unavailable action.

## 118. Explain causes to the reader

- [x] [Show the reason for a change](decision-planning.md) when the viewpoint knows both the effect and the causal act. Suppress unsupported associations and other characters’ private causes.

## 119. Work backwards from a goal

- [x] Search a bounded set of known prerequisites, test the route on private copies and offer a first legal step. Replan after the next turn. Support known amounts and lower or upper bounds.

## 120. Learn contextual vocabulary

- [x] Use explicit definitions and language-specific conventions encountered in this edition or reading. Resolve up to two steps of vocabulary substitution. Learning a term never grants fluency.

## 121. Combine simultaneous intentions

- [x] [Resolve compatible actions together](decision-planning.md) in one move, keeping custody, reach, hands, silence and witnesses consistent. Reject unsupported restrictions without partial movement.

## 122. Handle uncertainty

- [x] Tag supported connections as established, observed, inferred, reported, believed, disputed or unknown. Respect corrections and distinguish a report from its truth.

## 123. Remember unfinished business

- [x] [Keep unresolved threads](narrative-depth.md) and allow a related choice to revive them after the ordinary suggestion window. Respect viewpoint changes, obligations, deadlines and earlier forks.

## 124. Negotiate commitments in dialogue

- [x] [Track definite offers](society.md), revised terms, assent, refusal, release, deadline, fulfilment and disputed claims. Recheck shared language and the exact terms of a reviewed reply.

## 125. Let characters interact independently

- [x] Support evidence-backed scheduled exchanges between characters. Separate the participants’ commitments and the reports available to a witness.

## 126. Resolve competing objectives

- [x] Arbitrate eligible plans competing for the same resource, retain their outcomes and allow later decisions to depend on who succeeded.

## 127. Model long-term adaptation

- [x] Connect spaced practice, changing conditions, personal experience and study to later decisions and capabilities. Verify the effect on independent reading histories.

## 128. Let environments and communities evolve

- [x] Schedule [bounded recurring changes](society.md) to conditions named by the book. Recheck the relevant environment and preserve a separate history for each branch.

## 129. Set up narrative payoffs

- [x] Use a cited seed, reminder, cost and eventual resolution or abandonment. An unavailable or unearned outcome remains unavailable.

## 130. Preserve dramatic irony

- [x] Keep reader-only recollections in a separate collapsed panel. The current character, model requests and semantic graph do not inherit another viewpoint's knowledge.

## 131. Adjust pacing around decisions

- [x] Allow time compression up to the next known interruption and adapt narration to urgency, quiet routines and recent resolutions.

## 132. Personalise perception

- [x] Use the acting observer’s experience, senses and current circumstances when deciding which narrative details the character perceives.

## 133. Earn different endings

- [x] Allow [outcomes based on costs and resolved threads](narrative-depth.md) in addition to earlier route and relationship requirements. Compare sacrifices and abandonment across forks.

## 134. Connect books across story time

- [x] Support reciprocal links to a later, earlier or parallel volume. Shared stable facts, agreements and narrative threads require explicit mappings. Keep later knowledge out of earlier events.

## 135. Find recurring interpretation weaknesses

- [x] [Group failed and ambiguous requests](decision-planning.md) by operation and outcome, with editorial follow-ups. Meter categories without retaining input text in diagnostics.

## 136. Simulate counterfactuals privately

- [x] Compare up to three available alternatives before committing a consequential prepared action. Bound delayed projections and retain only aggregate comparisons. Never commit the alternative.

## 137. Evaluate meaningful choices

- [x] Report changed eligibility, other visible effects, latent changes, presentation or timing, reconvergence, different endings and missing coverage separately in Studio and command-line reports.

## 138. Test long autonomous play

- [x] [Run an original English and French campaign](decision-planning.md#long-autonomous-trials) through the ordinary menu and commit path. Each frontier run made 105 choices and met three changing objectives. The recorded decisions replayed offline.

### Follow-up on offline requests and later choices

The [offline phrasing](offline-phrasing.md) and [observation](offline-observations.md) changes preserved all 70 earlier direct results on 350 saved requests. They brought the totals to 79 direct outcomes and 21 clarifications with usable options. The remaining 250 requests were declined. The sample contains repeats and unsupported requests. It has no independent feasibility labels.

[Follow-up actions](consequence-actions.md) changed the eligible sets at 12 of 17 comparable visits, up from one on the same saved states. Five differed after removing the new weather responses. The comparison measures available decisions. Ending diversity remains a separate question.

## 139–146. Character decisions and their consequences

- [x] **139. Model what others believe.** A character can infer another person's beliefs and intentions from an exchange. Varying a listener's private memory alone leaves the acting character's questions and menu order identical.
- [x] **140. Answer the question asked.** Choose a prepared answer by subject and question form. A greeting leaves it available. Resume a deferred, partial or evaded answer after a pause and reload.
- [x] **141. Anticipate outcomes.** Evaluate feasible plans from the actor's evidence. A prediction can be mistaken. Allow one decision to wait and reconsider in light of a new report.
- [x] **142. Interrupt actions.** Resolve scheduled work and encounters before a timed action finishes. Retain the cost and progress the actor has already incurred.
- [x] **143. Substitute tools.** Match a usable implement by function and save the chosen implement. Damage can disable a single use. An exact tool requirement still binds to that item.
- [x] **144. Notice missing events.** Check a cue, speaker, object or event through an observer's senses and history. Let the absence motivate an action once the deadline arrives.
- [x] **145. Qualify recollections.** Use the acting character's evidence, distinguish testimony, uncertainty, disagreement and correction, and abstain when there is no match.
- [x] **146. Weigh competing priorities.** Compare an actor's likely gains and costs under the current circumstances. A change in known resources can alter a suggestion while leaving the decision to the reader.

Run `dotnet run -c Release --project tests/Numa.Checks -- --intelligence` for the focused checks, including the Gold Rush opening and alternative routes. The full suite also checks recall in Chapters 33, 72 and 74 during the 89-chapter reading.

## 147–154. Learning from a reading

- [x] **147. Recall episodes.** Connect an actor's committed actions to their reasons, expectations, witnesses, outcomes and later use of the same evidence.
- [x] **148. Learn from predictions.** Adjust a later expectation when the actor witnesses success or failure within the expected interval.
- [x] **149. Let opportunities lapse.** Model reservation, deterioration, withdrawal, expiry and reopening on the story clock.
- [x] **150. Sustain different accounts.** Keep audience histories separate and let a contradiction or an exposed claim affect the relevant relationship.
- [x] **151. Follow evidence.** Preserve document custody and provenance through copying, sending, hiding, finding, verification and deletion.
- [x] **152. Sustain strategies.** Carry private objectives, tactics, recruitment, costs and abandonment across encounters.
- [x] **153. Reason about constraints.** Combine available speech, tools, free grips, fragile possessions and storage to explain a blocked choice and offer a feasible step.
- [x] **154. Enrich existing editions.** Stage cited changes and replay both editions. Report changed alternatives and the coverage of direct comparisons.

Each new capability needs an offline playable example in Gold Rush and a second genre. The focused `--intelligence` checks exercise Gold Rush and The Last Beacon. See [candidate checks](reanalysis.md#interactions-and-comparison) for the separate staged edition.

## 155–162. Reasoning about changing circumstances

- [x] **155. Compare statements.** Distinguish equivalent, compatible, contradictory and unresolved accounts. Interpret times, amounts, units, explicit pay periods and qualifications.
- [x] **156. Evaluate sequences.** Let the last witnessed outcome revise a forecast. Distinguish independent, prompted and third-party correction, deliberate failure and unresolved mistakes.
- [x] **157. Age recollections by story time.** Use importance, emotional significance, rehearsal and later reminders. Compare one 512-minute wait with 512 one-minute waits.
- [x] **158. Limit perception.** Apply speech volume, proximity, distraction, barriers and ambient noise per observer. A fragment cannot establish the complete claim.
- [x] **159. Schedule people.** Account for travel, work, sleep, free intervals and competing commitments, with private decisions about missed, delegated, postponed or interrupted work.
- [x] **160. Track messages.** Preserve drafts, revisions, transmission, delivery, opening, understanding, forwarding, replies and ignored messages independently in each reading.
- [x] **161. Interpret motives.** Let private, competing explanations prompt a question and revise the next decision after a new observation.
- [x] **162. Compare equivalent readings.** Fork from a common saved state. Check which outcomes should agree and where the order or audience should make a difference.

## 163–170. Acting on evidence

- [x] **163. Interpret answers.** Link speech and gestures to a question the reader actually heard. Allow incomplete, indirect, evasive, misleading and contradictory responses.
- [x] **164. Count independent sources.** Preserve origins through reports and forwarding. Deduplicate observations and repeated readings.
- [x] **165. Act off-screen.** Reassess competing plans when due, including replying, ignoring a request, calling back, seeking information and postponing work.
- [x] **166. Track carriers.** Require custody, reach and discovery through containers. Keep digital copies independent.
- [x] **167. Date knowledge.** Distinguish an old report from a current observation. Require fresh evidence to notice a change.
- [x] **168. Share work.** Negotiate roles, record private motives and differing expectations, and let witnesses judge contributions, credit and sabotage.
- [x] **169. Investigate gaps.** Weigh the value and cost of checking or asking a source before disclosing an interest.
- [x] **170. Find contradictions.** Search combinations of live actions, waits and viewpoint changes. Save commands and receipts for deterministic offline replay.

## 171–178. Reasoning in conversation and across scenes

- [x] **171. Interpret alternative answers.** Follow the order of the spoken alternatives, preserve uncertainty and clarify ambiguous replies before committing.
- [x] **172. Handle several intentions in a line.** Accept an answer and a follow-up question together. Keep separate unanswered parts across reload.
- [x] **173. Reconcile testimony.** Distinguish observation time from receipt time. Weigh direct experience, corroboration, the observer's trust and perceived interests.
- [x] **174. Evaluate investigations.** Compare expected decisions across possible findings and skip checks with no decision value.
- [x] **175. Plan across familiar places.** Derive a route from the viewpoint's experience and offer one available first step.
- [x] **176. Watch for conditions.** Support deadlines, arrivals, calls, replies, local changes and interruptible activities. Reminders belong to one viewpoint and can be cancelled.
- [x] **177. Challenge evidence.** Explain, defend or revise a statement using evidence its speaker can cite. Protect confidential sources.
- [x] **178. Test variations automatically.** Compare alternative language, hidden observations, chronology and a lost opportunity on independent copies. Reduce and replay failures.

## 179–186. Practical reasoning

- [x] **179. Separate attempts from results.** Allow the same physical inspection across hidden branches and reveal only its observed outcome.
- [x] **180. Resume interrupted work.** Save elapsed work and phase effects. Recheck resources and setbacks and prevent duplicate completion.
- [x] **181. Respond to meaning.** Reassess the question after a draft changes, apply the understood purpose in both manual and autonomous play, and record promises separately.
- [x] **182. Attribute responsibility.** Credit an achieved result, judge witnessed conduct, track delegation and require fresh agreement after a role expires.
- [x] **183. Revise dependent deductions.** Recalculate conclusions after a correction or expiry. Keep a conclusion that still has independent support.
- [x] **184. Learn source reliability.** Keep a topic-specific history for each listener in company and in private. Use it when assessing accounts and deciding whom to consult.
- [x] **185. Compete for attention.** Stop at the first observable condition or deadline and require confirmation for a contingent follow-up.
- [x] **186. Find practical inconsistencies.** Check private conditions, elapsed work, repetition, message intent, expired roles, retractions and actionable instructions across fresh branches.

## 187–194. Connected decisions

- [x] **187. Calculate from observed evidence.** Test clock offsets, wages, durations, quantities and distances. Changing the measured offset from six minutes to one must change the answer and the verdict against the deadline.
- [x] **188. Check each part of a statement.** Evaluate the time and the landing separately. Compare the full entry with a shortened retelling and mark what was omitted.
- [x] **189. Revise beliefs when people observe changes.** Separate action, witness, discovery and inference. Check same-minute changes, missed events, custody, balances, appointments, relationships and agreements.
- [x] **190. Explain and use deductions.** Reconstruct earlier grounds, withhold evidence, reconsider it, ask a listener or show the proof. A retracted conclusion requires fresh support before a challenge.
- [x] **191. Follow a correction.** Preserve source and version through speech and forwarded messages. Identify decisions and recipients affected by the earlier report. Replay both receipt orders.
- [x] **192. Remember future actions.** Wait for an observable reply, delivery, balance change or spoken mention. Recheck availability and ask for confirmation before acting.
- [x] **193. Weigh competing commitments.** Include travel, preparation, remaining work, reserves and deadlines. Recalculate after interruptions and give people alternatives when time runs short.
- [x] **194. Test consequences across systems.** Explore reachable states, look for incompatible conclusions and actions, report skipped checks and reduce failures to replayable paths.

## 195–202. Reasoning across chapters

- [x] **195. Propose additional interactions.** Inspect every chapter and record exact source citations with offline commands. Distinguish passages considered, scenes reached and questions verified. Keep proposals separate from the manuscript.
- [x] **196. Connect earlier observations.** Join one viewpoint's evidence across chapters. Recalculate dependent claims after a correction. Reloading and revisiting preserve the age of an observation.
- [x] **197. Identify original sources.** Count paraphrases and copies once. Independent witnesses can use identical wording. Reveal attribution only when the observer can establish it.
- [x] **198. Answer follow-up questions.** Resolve paraphrases, refer back to the last answer, qualify uncertainty and forecast a delay using visible deadlines. Offer an eligible alternative without advancing the clock.
- [x] **199. Respond to specific evidence.** Weigh each disclosed point separately. The same proof can prompt a request, dispute, concession or privately concealed agreement depending on the listener and prior exchanges.
- [x] **200. Repair misunderstandings.** Separate private interpretation, belief, action and the sender's evidence of understanding. Compare early and late corrections. Preserve previous decisions on the late route.
- [x] **201. Carry out autonomous work.** Reserve time, track progress, interrupt, postpone or delegate eligible work and apply completion once. Require an observable result before informing an absent reader.
- [x] **202. Preserve and revise plans.** Keep unfinished steps across interruptions, side actions and reload. Recalculate a feasible amount of work, reserve time for commitments and return for the balance. Require confirmation at every step.

## 203–210. Decisions under uncertainty

- [x] **203. Calculate with uncertainty.** A stamp of 08:12 with an error of one to six minutes gives 08:06–08:11. The evidence cannot establish departure before 08:10. Check a precise reading in both observation orders.
- [x] **204. Compare explanations.** Assess each alternative against known evidence, count each origin once and suggest an available test that could distinguish the leading explanations.
- [x] **205. Qualify searches.** Distinguish an obstructed or hurried attempt from a complete inspection. Reconsider after witnessed access or expiry.
- [x] **206. Negotiate confidentiality.** Allow private or anonymous information sharing. Separate acceptance, discretion and discovery. Check the original speaker’s trust before and after seeing evidence of a breach.
- [x] **207. Compare ways to achieve an outcome.** Work backwards from the goal and verify possible first steps. Include costs, time, dependencies and social or practical risks. Recheck after each choice.
- [x] **208. Schedule several duties together.** Account for travel, breaks, priorities and appointment windows. When the schedule conflicts, offer feasible changes to the terms.
- [x] **209. Reassess active work.** If the rail moves during measurement, a witness can repeat the affected work. Preserve progress and allow discovery later for someone who missed the disturbance.
- [x] **210. Compare histories at the same decision.** Save both playable routes, the observed differences, a citation and a verified follow-up. Check evidence, reactions, investigations, delays, resolutions and newly available choices.

## Latency and cost checks for every milestone

- [x] Measure stage latency, requests, retries, token use, reported cost and save size. Compare prepared choices and typed equivalents separately against offline budgets.
- [x] Reuse verified import work, retrieve relevant visible context and combine compatible model calls. Compare median and slow-turn latency, cost per turn and continuity failures on the same offline paths.

See the [turn measurements and limits](turn-measurements.md). The benchmark uses a serializing in-memory store. A separate controlled response verifies token and cost accounting. [Live pilot budgets](reader-benchmarks.md) and [local storage measurements](storage-benchmark.md) provide development baselines. Production targets still need representative operating data.

**Acceptance criteria.** Replaying a saved turn makes zero generation calls, interrupted imports reuse verified work, and the same playtests show measurable improvement without new continuity failures.

## Engineering approach

Follow the [engineering rules](../AGENTS.md) and [story format](story-format.md). During import, record citations and distinguish source material, supported inference and invented enrichment. Keep story-specific examples in editions and tests.

Keep the package and save readers compatible with prior editions. Run the relevant regression first, then verify the milestone from the Numa directory.

```powershell
dotnet build Numa.slnx -c Release -p:Platform=x64 -warnaserror
dotnet run --no-build -c Release --project tests/Numa.Checks -- books
```
