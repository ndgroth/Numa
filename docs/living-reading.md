# How a reading changes

The [reader guide](reader-reflections.md) covers onboarding, private evidence, optional device sync and voluntary ratings. See [character agency and shared reading](character-agency-and-shared-reading.md) for expectations, exchanges, delegation and consent. The [manuscript atlas](manuscript-atlas.md) describes the Studio review path and bounded literary QA.

### Consequences before saving

When continuity reconciliation is on, a resolved decision with material state changes can trigger a private review before the save. The simulator compares consecutive states of the same reading. It checks up to 128 relevant scenes, 128 actions per scene and three rounds of contingent events. It retains up to 48 affected chapter numbers. The review counts changes, gates that closed, unchanged sites, author-equivalent routes and permanent effects. Conditional event counts describe possibilities.

These counts can change the order in which the director checks already supported dependencies. They never authorize a choice, advance fictional time or request alternative paragraphs. The working edition continues from its previous validated changes. **Ctrl+Shift+A → Inspect → Working edition** shows the last available assessment to a local developer.

### What a reader waited for

**Ctrl+Shift+A → Reader wait and reuse** shows observed p95 times alongside targets. The browser retains at most 64 interactions for the open reading. The long-request bucket uses a coarse threshold of 160 characters. The browser receives a flag with the committed response. No text is needed for timing. The two typed targets are five and fifteen seconds. Other targets are 100 ms for a screen turn, 250 ms for the journal, map or cancellation acknowledgement, 500 ms for a ready choice, three seconds for a choice that was still running and two seconds for recovery.

For a running inference, the executor subtracts the elapsed time from its duration estimate. A deployed duration model can supply that estimate. Otherwise it uses the upper quartile of at least three completed requests for the same task, specialist and model. The executor counts work reused before selection separately from discarded, rejected, cancelled or failed preparations. Job durations can overlap. Measuring time saved requires a comparison with the same request without preparation. GPU consumption needs independent device telemetry.

The evidence cache counts hits and misses per specialist within a reading and edition. The executor holds bounded metadata for up to 30 minutes. Model comparisons require at least four reviewed drafts on each of two routes. The suggestion uses acceptance followed by run time, leaves model selection to the reader and never opts anyone into hosted requests.

### Sound mix and pictures

Open **Ctrl+Shift+A → Sound mix and pictures** on a reached page. The [sound mixer](sound-estimator.md) plans the layers and checks the final playback mix. The [photo and inset estimator](photo-estimator.md) checks visible anchors and recommends where the composition needs attention. Word numbers in the panel start at one. They follow the saved passage through reflow and stay independent of the number of printed or displayed pages.

The reader waits 220 milliseconds after a page change before starting a local assessment. It skips alternate display text, unresolved branches, the viewpoint picker and passages still awaiting confirmation. Estimation can run with narration and choice preparation off. No media purchase, story revision or playback request follows from an estimate. A later mix for the same words takes precedence over the preview.

Estimates remain in process for up to 15 minutes. The service retains up to six page windows per reading and edition, with a total limit of 512. The key includes the owner, reading, edition digest, revision, source part and both word boundaries. Deleting a reading invalidates pending callbacks. A different host may need to recompute an estimate.

### Blind voice review

The local developer inspection can present earlier dialogue without voice names. It excludes the current passage, incomplete fragments, alternate wording, typed commands and unverified attribution. A review needs two speakers and includes at most 24 distinct lines. The reader chooses a speaker and source, optionally records a clue and rates the dimensions they can judge. Results group recognition and confusion by language, chapter and source. Skip any judgment that needs more context. The separate comparison lab is unavailable during the blind round. Scores remain in the open inspection.

### Service operations

Administrators can open **Profile → Service operations** at `/administration/operations`. The service checks the current account and session version for each refresh. Results include PostgreSQL table sizes, workload, charges and holds, media references and voluntary feedback. Worker counts and resource samples refer to the current process or host. The database query counts absent payloads separately from payloads with no matching book and content hash. Candidate sizes describe stored payloads. Reclamation requires a separate publication review.

The console cannot cancel another reader's work, expose prompts or delete data. A green snapshot alone cannot establish release readiness. Use the [independent reader trial](first-reader-trial.md) and the [production readiness checks](production-readiness.md) separately.

The optional server settings `Numa__Operations__Build` and `Numa__Operations__EvidenceJson` supply the build identifier and the same JSON content used by `--production-assessment`. The console checks the schema, seven-day time window and build match. The JSON must fit within 16 KiB. Missing or malformed evidence leaves the requirements open. Supply actual measurements and approval flags only.

Suppose a reader uses the last of the fuel in chapter one. A gauge in chapter six now needs to read low. The reader then takes a brass tag from the shelf. The working passage keeps the low gauge and removes the tag. Refilling the tank changes the gauge again. The shelf stays empty.

These edits belong to one reading. The next reader can still find the tag on the shelf. Turning a screen page, checking the map or leaving for lunch does not advance the story clock.

## Settings and cost

Sign in, select a viewpoint, and open **Settings → This reading → Live AI options**. Choose **Fully dynamic** and a specific writing model. The following switches are independent. Changing models clears the optional permissions. A fork has its own reading ID and starts with automatic generation off.

| Option | What the reader gets | When a model can run |
| --- | --- | --- |
| Prepare choices while I read | Shorter waits for offered actions. Picking one discards the others. A pending turn shows progress on the forward control. | Local model only, for up to four visible, eligible choices. A custom request waits for the reader. |
| Keep later passages consistent | Changes to objects, known conditions and arrivals carry forward. The reader can also see a missing consequence or a corrected sentence. | Advance preparation uses no model. An eligible reached passage can receive a proposal and separate review. |
| Update character profiles while I read | Evidence from confirmed interactions can affect later behaviour and phrasing. | After a successful save, against the saved evidence. |
| Review earlier details in the background | A link to an earlier experience that matters here. | After a successful save, for eligible connections. |
| AI literary director | Pacing, emphasis, subtext, occasional foreshadowing or a return to a specific earlier choice. | At eligible milestones on the chosen route. A new line receives a separate review. |
| Character journal | Short, first-person entries in **Journal → Reflections**, separate from personal notes. | After a confirmed decision. A separate review must accept the entry. |

Local writing uses no credits. Hosted requests, including rejected proposals, can cost credits within the selected turn and reading limits. Hosted models receive no speculative requests for unselected options or upcoming chapters. See [model routing and consent](local-models.md).

## Monitor the AI executor

After signing in and choosing a viewpoint, press **Ctrl+Shift+A** or use **Menu → More tools → AI activity**. Use the menu if your browser reserves the shortcut. The panel refreshes every two seconds while open. It lists the issuing agent, task, model or route, dependencies, priority, queue time, run time, reported tokens and settled cost. The reading total can include outstanding reservations. A dash means a figure was unavailable.

Expand **Agent communication** to see who asked a question, which specialist answered, and which exchanges are still waiting. An indented reference links a follow-up to the original question. Notifications show the subscriber that received the update. Each entry identifies the reading revision and, where relevant, a chapter number. A model job links back to the exchange that requested it. The panel never displays the payload, a character’s secrets or unreached prose.

**Model performance and cost** groups recent requests by route. Queue p95 uses jobs that actually started and run p95 uses completed timings. Token speed is reported output divided by measured run time. Draft decisions are recorded separately from successful HTTP calls. An approved speculative draft can later be discarded. The forecast explains how many choices fit, how long a draft is expected to take and whether recent model use, battery or queue pressure contributed.

On an authenticated local Development connection, **Inspect reading** loads a private snapshot on demand. This separate view includes the verified head, per-reading storage, character outlooks, story threads, causal links, affected chapters, prose comparisons and literary findings. It can contain spoilers. It uses the same local-only authorization as the chapter jump tool and rechecks ownership, digest and revision on the server. Ordinary users never receive this data. Storage includes the head, journal entries, current plan and personal note payloads, excluding shared assets, indexes, free space and PostgreSQL record overhead. An unavailable measurement displays a dash.

### Background predictions

The [prediction service](prediction-training.md) runs automatically in the reader and review worker. It collects bounded numeric observations, compares ML.NET and AutoML candidates with the current estimates and saves qualifying models in PostgreSQL. Agents use the built-in rules while evidence accumulates. Prediction does not enable paid requests or speculative drafting.

| Forecast | What it can change |
| --- | --- |
| Request duration | Time remaining for a running model request. |
| Draft duration | How many drafts and reviews fit into the reading window. The estimate stays between half and twice the usual forecast, within the existing time limits. |
| Resource pressure | A high predicted risk limits preparation to one choice. Battery, memory, queue and cancellation checks can reduce that to zero. |
| Choice and draft reuse | When local preparation is enabled, Numa compares the feasible orders of up to four visible alternatives. It weighs expected wait reduction, completion, approval, reuse and unused work. It can stop early. Standard and Quiet use current options. Adaptive can use earlier patterns after eight qualifying decisions. The visible menu stays in its original order. |
| Memory relevance | The confirmed memory review can reorder its existing candidates. It must still match a supplied citation and pass the independent review. |
| Draft rejection, continuity risk and character response | These three estimates are measured against review outcomes. They cannot accept a draft, trigger an edit, determine a reply or bypass a reviewer. |
| Literary and social forecasts | Compare dialogue and prose with compatible history, check voice, and estimate likely changes in emotional evidence, motives, relationships and narrative threads. The director can prioritise already eligible callbacks in the slots reserved for them. |
| Executor and routing | Forecast queue delay, token demand, startup, memory pressure, failure, revision and likely follow-up work. Task-level comparisons inform recommendations. Only eligible, automatic hosted prose can switch from Fast to Deep within the existing rates, deadline and authorisation. An explicit reader selection stays fixed. |

Use the `Numa.Story` meter to compare `numa.prediction.score` and `numa.prediction.squared_error` by task. Error measurements distinguish the model and the baseline. `numa.prediction.samples.dropped` counts observations lost to a full queue or storage failure. These measurements contain no story text. Use `--predictions` in Numa.Checks to exercise the runtime paths with controlled providers.

On a local developer session, open **AI activity → Developer inspection → Inspect reading → ML observatory**. Select a task to review its sample count, algorithm, feature importance, calibration, confidence and recent error. For personal tasks compare the shared estimate with the results after adding reader and reading evidence. The experiment history links training results, releases and rollbacks. The reading section reports readiness, server wait, unused preparation, device measurements and provider comparisons. Open **Character observatory** to review possible changes for a selected relationship. [Background learning](prediction-training.md) explains the training and release rules.

### Observatory

**Integration health** separates registered capability, edition support, author permission, reader selection, runtime availability and observed use. Use the filters to find blocked or degraded dependencies. An empty activity window cannot prove a feature has never run. Durable handoffs are reconstructed from saved decisions, corrections, reflections and changes that the current role actually knows. The panel omits private wording. See [operating the reading service](reading-service.md).

The activity panel shows the actual request path between specialists and which work is running, waiting or cancelled. Filter by agent to follow a consultation through its replies. The inference timeline places queue time and execution time on one scale. A selected in-flight local draft keeps its job identity and moves to foreground priority along with subsequent review work. Unselected alternatives are withdrawn. The next-page spinner remains active during a wait.

Turn timing begins with the reader’s click or submission and ends after the updated page has been laid out and painted. The current tab retains up to 64 samples for that reading. The median and 95th percentile separate prepared prose, other choices and custom requests. A screen page flip, reloaded receipt or stale response cannot add a sample.

In the authorized development inspection, select a turn in **Decision timeline and narrative rhythm**. Follow the backward links to inspect verified causes. Tension and emotional intensity are estimates from witnessed changes on the reached route. The relationship timeline shows changes in one direction at a time. The knowledge matrix counts eligible observations, beliefs and disputes. Information paths require a matching receipt at every step. An unknown speaker stays anonymous. None of these panels grants a character another person’s knowledge.

**Working edition** lists chapter numbers, revisions and adjustment counts. **Economics and model residency** shows memory and expert counts when reported by the selected provider. A dash indicates missing data. Cost per decision and chapter uses recorded spending and reservations. The book estimate extrapolates from chapters reached. The estimated hourly cost uses the elapsed span of recent fully measured jobs, including gaps.

### Blind evaluation

Open the development inspection from **AI activity** and expand **AI evaluation lab**. Choose a saved comparison or paste two or three outputs with distinct labels. The lab hides labels, randomizes order and keeps the original text out of the side-by-side change list during a vote. Rate all six measures and choose a passage or a tie. Use the same model label in later rounds to aggregate the results. Closing the inspection clears them. No provider is called. The performance panel reports measured requests separately. A pasted passage has no verified timing or cost.

The scheduler can skip preparation when too little time remains to make useful progress or loading another model would compete with active work. Only a recent observation of the exact route can override its warm-start estimate. The reader queries the [bundled llama.cpp router](model-manager.md) over loopback. Missing expert information or memory measurements are never inferred from model size.

The local scheduler uses the last 16 resolved drafts for the same owner, reading, edition and model retained by the executor. A reuse requires an exact replay of the prose request. Unclaimed approvals do not count as hits. After eight outcomes the limit drops to two choices if two drafts are discarded per reuse and to one at four per reuse. Device pressure and shorter reading windows can reduce it further. Recent results can raise it again. The executor discards old measurements after 30 minutes or earlier under load. Hosted providers cannot prepare speculative alternatives.

Run `--model-lab` alone to exercise offline ranking. For real measurements, use `llama/alias` for a registered model on the managed router. The trial rejects routes that include a port. The following examples load the selected local models. The trial never installs a model or changes saved preferences.

```powershell
dotnet tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll --model-lab --local llama/phi4-mini llama/qwen35-9b
dotnet tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll --model-lab --writing --local llama/phi4-mini llama/qwen35-9b
```

The first trial checks the choice between two answers for eight tasks, English and French, and two history lengths. A single incorrect or missing answer prevents that route from qualifying for the task. Four correct answers are a screening result. Repeat with representative material before selecting a default.

The writing trial generates short prose and journal entries in both languages for two or three routes. Paste one complete JSON line from its output into **Compare timed local drafts**. The labels and imported measurements are shown after voting. The six ratings stay grouped by task and language. The trial uses independent examples and console output only. Imported timings are supplied data and cannot change routing or authorize spending.

## Reader preferences

Open **Settings → This reading → Reading preferences**. Standard leaves personal adaptation off. Adaptive counts eligible decisions in the latest 64 turns for this viewpoint and history. Eight relevant decisions are needed before the learned pattern influences future suggestions and pacing. Forced decisions, navigation, interruptions, other viewpoints and abandoned portions of forks do not contribute to those journal counts.

Adaptive also saves a [private prediction model](prediction-training.md#how-the-three-estimates-combine) with this reading. For example, Numa can anticipate a preference for dialogue from your other Adaptive readings while preparing a new book. The current reading gains influence as you make more choices. Patterns in these decisions also help rank unread books on your Home shelf. Deleting a reading deletes its model and removes its contribution to future personal predictions and recommendations. Global learning continues across all modes.

Choose **Conversation**, **Investigation**, **Journey** or **Quiet** for an explicit focus. Quiet reduces guidance. Return to Standard to disable these adjustments. Changes apply to the individual reading and do not spend credits, rewrite saved choices or make an ineligible action possible.

### Long-term intentions

Open **Journal → My intentions**. Give a private objective and optionally a name in **Keep this from**. The journal highlights a possible connection to a delivered outcome and warns when the recognized person is present. If two overlapping objectives have different confidentiality instructions, review them together. These hints do not enforce secrecy on the reader’s behalf. Only the reader can mark an intention complete or abandoned. Editing, suspending or resuming one leaves the story clock unchanged.

Intentions remain private to the reading and viewpoint. Neither models nor the exported story receive the annotations. A fork keeps only revisions available at the fork point. The reading retains up to 12 objectives per viewpoint, 32 in total and 128 changes. When space is needed the oldest resolved objective is retired first.

## Narrative memory and quality

The memory specialist reuses verified journal links for earlier choices, observed events, conditions, interrupted actions, agreements and their consequences. Openings and choices remain distinct. The graph holds up to 2,048 verified links, drawn from a bounded journal window. It breaks ties among already eligible earlier experiences. A chain cannot authorize a private fact.

The narrative thread manager combines visible arc progress, personal intentions, agreements and confirmed narrative receipts. It distinguishes introduced, developing, dormant, resurfacing and resolved threads. The director and journal can ask about still-relevant threads. An expired deadline stays distinct from a fulfilled promise.

Character assessment weighs witnessed events, reports, suspicions, trust, motives and deadlines when choosing between eligible initiatives. The actual transition still requires an appropriate encounter in story time. Only fixed delivery guidance can reach the writer. Private scores and another person’s beliefs stay server-side.

The literary evaluator examines up to 24 consecutive eligible samples for the current role. It compares delivered wording against the approved source, looking for repeated gestures, phrases and openings, excessive explanation or suspense, changes in rhythm, similar speakers, callback frequency and dormant developments. These English and French heuristics are advisory. With the literary director enabled, selected guidance can influence the next draft and its review without an extra inference request.

During a return to a room, the reader can carry forward witnessed changes to lamps, windows and doors within the supported history. Authored cues and explicit changes take precedence. Saved pressure can affect a speaker’s delivery. A restraint cue can suppress optional embellishment while retaining the existing environment and approved effects.

**Cancel** withdraws an optional queued or running request. Work that has already reached a hosted model can still incur charges. A selected turn stays protected while the engine validates and saves it. Closing the panel leaves jobs running. A completed request may still need a separate narrative review before the reader sees any change.

The [executor](../src/Numa.Intelligence/Scheduling/AiExecutor.cs) returns one completion, cancellation or failure to the agent that submitted the job. A cancelled waiter releases its queue position. Agent callbacks run after model slots have been released, so a review can safely follow a draft. The monitor stores metadata in memory on the current server. It displays up to 64 recent requests per reading from the last 30 minutes, with a host limit of 4,096 finished requests. Deleting a reading clears its local activity. Prompts, results and failure details stay out of the dashboard.

### What the additional specialists can change

The opportunity agent asks memory, omission review and dramatic irony about the reached page. Two confirmed decisions can support a shared detail. A skipped suggestion is evidence only when the saved page menu and the actual offer agree. An unavailable or unseen option supplies no evidence. An explicit withdrawal, a reservation and a documented expiry have different meanings. A later completion retires earlier omissions. No agent can turn a missed option into an event.

The dramatic irony check compares a direct observation with a still-current conflicting report known to this viewpoint. It cannot settle the disagreement or read another person’s thoughts. The emotional development and personal planning specialists weigh elapsed story time, recovery, competing obligations, protective responses and individual priorities. The writer receives bounded delivery guidance. Real time spent away from the screen gives workers time to prepare, without advancing anyone’s fictional clock.

The divergence manager prioritizes explicit consequences over weaker thematic recurrences when selecting future chapters. The long-form editor samples delivered outcomes from the latest 64 turns and up to 64 earlier positions. It checks scene, chapter, cross-chapter and wider patterns against the corresponding authored wording. Repeating an authored refrain is allowed. Sustained drift can cause the next passage to retain its authored wording. A diagnostic contains counts and editorial guidance. It never gives a model access to an unread chapter.

The causal reasoning agent checks possession, observed situations and facts against action receipts, independently of shared words. An author can also identify an implicit connection in **Passage dependencies** using the origin scene ID, action ID, destination scene ID and a unique quotation separated by vertical bars. A link nominates a past decision for review. It cannot grant an action or override disclosure checks. **Why this mattered** in the journal links a combined callback to its supporting turns.

Personal projects are reconstructed from verified strategy steps, obligations and working routines. They can compete for an eligible initiative as story time changes. Being helped after a breach, withdrawing pressure and accepting a repair lead to different relationship histories. The payoff agent weighs elapsed turns, open narrative threads and recent callbacks. The director can decline an addition and preserve a quiet scene.

## Author permissions and endings

Open an editable manuscript in Book Studio, choose **Narrative intelligence**, and use **Find published IDs in a new tab** to search the matching compiled revision. Supply one ID per line for protected characters, scenes and facts. For a route purpose use one `movement ID = purpose` per line. Matching descriptions identify author-approved alternatives. Each movement ID must be unique across the edition. Only an eligible route can be offered. Matching a purpose cannot undo a past consequence or force a character back onto a path.

Select **Allow a conditional epilogue** and enter one `fact ID = paragraph` per line. At a compatible authored ending, **After the last page** can show up to three approved paragraphs for held, reader-visible facts in edition order. It also links up to five delivered decisions to the journal and can leave questions open. The receipt stores turn numbers. Reopening checks the original saved evidence and viewpoint. There is no model request, additional turn or change to the author’s ending. Existing saves without closing receipts stay readable.

**Save permissions and validate** checks the draft revision, validates the referenced material and rebuilds locally for review. Publishing remains a separate operation. Book format 60 carries the optional policy. Older books retain their existing permissions. A prohibition on generating material leaves published choices playable. An unstructured side story requires sufficient author permissions to protect locked people and events.

In **Conditional endings and correspondence**, create groups of alternatives and specify required or excluded visible facts and verified decisions. Only the highest eligible priority in a group can appear. An author can approve an epilogue, letter, message, character outcome or a question with its answer. The reader can open up to eight pieces of correspondence or follow-up material, and see an existing journal reflection. The system never improvises an answer beyond the approved choices. A verified typed decision can contribute its delivered outcome without exposing the original private request.

### Shared stories

Shared route version 3 adds `durationMinutes` to non-ending sections. A rule can specify `observations` with a seat, changed fact and approved text. Each resolved section records one time, applied rule, participating seats and actual fact changes. The chronology manager checks the next clock before the shared write. A vote, withdrawal, page turn or preparation cannot independently advance it. A retry resolves against the current roster.

Personal observations appear with the new passage and under **My journal**. They require the same reader and role when the event occurred. A vacant role can follow an authored default without receiving a personal decision. Changing roles does not transfer someone else’s observations. Private observations stay off the group display. Versions 1 and 2 retain their existing behavior. Adding shared observations to a book requires an authored version 3 route.

## What happens during a break

After a successful save or opening a reading, the first pass can inspect up to 48 eligible scenes in the same viewpoint and history. The current chapter and eight following chapter groups receive priority. When a distant dependency matters, up to 12 of a full first window’s slots can go to later chapters, including the ending. If nearby scenes use fewer slots, more distant work can fit. A server-side index checks dependencies throughout the book. Each saved plan retains at most 512 dependency references. Two distinctive words from a confirmed outcome can also flag a distant sentence for closer review. Such a match cannot prove an event or authorize disclosure.

* **Openings with continuity rules** use edition-approved alternatives tied to facts, possession or observed conditions. A new pass applies additions and reversals to the previous working text. When the selected opening changes, the engine locates the surviving clauses in that opening. Weather is applied separately.
* **Ordinary prose** gets a private list of sentence locations and links to confirmed decisions. Unaffected links survive later passes. The worker examines up to 128 recent journal entries and carries forward earlier references. It skips passages over 131,072 characters. On arrival, the reader checks the actual history again, including the decision that brought the reader there. A changed match triggers fresh ranking. The model sees only eligible reached text and approved evidence. Protected speech, altered openings, media anchors and timed choices keep their existing restrictions.
* **At arrival** the actual role, edition and current conditions win. If preparation is unfinished, unavailable or stale, the reader can still resolve the turn through the normal checks. Accepted prose, outcomes and choices are saved together. Rereading uses the saved words.

The [chapter worker](../src/Numa.Application/Reading/ChapterPlanning.cs) has two workers and at most 512 reading slots per host. A slot belongs to an owner, reading GUID and publication digest. A newer save replaces the pending input. Work already completed can feed the newer revision, even if publishing the older revision fails. A separate PostgreSQL row holds the latest compact set of edits and citations, capped at 512 KiB. It contains no copy of future prose. Writes compare both the reading revision and the prior plan version. If another server published a different base for the same head, the worker can reload it and retry once.

Each eligible reading save records the pending chapter revision atomically. [Recovery](../src/Numa.Application/Reading/ChapterRecovery.cs) can pick up interrupted work after 30 seconds, including after a server restart. It claims up to 16 readings per batch, checks current access and consent and reads a bounded journal window. An abandoned claim expires after two minutes. Completion clears only its matching revision. Opting out clears pending chapter work. Deleting a reading removes its pending work and its plan. Recovery never makes model calls, advances the reading or reorders the shelf.

Shared rooms prepare up to four possible first pages for each participating seat. They check the committed outcome before reuse. Preparation cannot cast a vote, expose a partner’s private information or call a model. Private single-reader chapter plans are separate.

During quiet periods, further passes of up to 48 scenes can extend the initial window to 192 scenes. Each pass considers current queue and device pressure, reuses prior edits and avoids rescanning the same places on an unchanged reading. A deferred pass remains eligible for redelivery. Two deferrals from unrelated traffic permit a bounded deterministic pass when there is sufficient device capacity. Superseding a revision, deleting a reading or stopping the host cancels obsolete work. The stored plan remains capped at 512 KiB. Any dependent proposal still has to pass arrival checks.

## Where decisions are made

[Numa.Core](../src/Numa.Core/) determines eligibility, story time, private knowledge, inventory, environmental effects and social consequences. For example, an offstage attempt to use a missing tool depends on whether it was still missing at the scheduled story time. A character can remember a report that conflicts with what they later witness. Anger, gratitude and trust can coexist and affect what they say or ask next.

An eligible detour can follow an interrupted goal for up to eight episodes. A possible way back must respect the current role, purpose, prerequisites and irreversible losses. The reader still chooses each action. Approved scene and portrait variants, lighting, room acoustics, footsteps and vocal delivery depend on the saved circumstances and the material available in the edition.

[Numa.Intelligence](../src/Numa.Intelligence/) coordinates model work, chapter edits, literary direction and narrative review. A direction can influence the next few turns in the same viewpoint. A callback needs evidence of something the reader actually did. The director can leave the passage quiet. Foreshadowing uses clues already visible to the character. It has no access to unreached chapters.

[Numa.Application](../src/Numa.Application/) supplies eligible reading evidence, applies validated results and coordinates storage. The reader host renders the controls and progress. Provider adapters and PostgreSQL stay outside the engine.

### How agents share work

The [agent network](agent-network.png) shows 45 agents, 84 tasks, 91 permitted routes and the AI Executor. Open the [vector version](agent-network.svg) to zoom in. A number beside an arrow counts tasks that share that direction. The [task map](agent-communication.svg) lists each request by activity. Both diagrams separate handoffs reconstructed from saved turns.

During edition preparation, the Orchestrator asks [Geography](../src/Numa.BookProcessing/World/Preparation/GeographyAgent.cs) to match places to cited passages and check map coverage. This task has no permission to call a language model. The reader limits visible markers to what the current viewpoint can know.

The [model routing and recovery diagram](ai-executor.svg) distinguishes the agent supervisor, Windows supervisor and saved review queue. The [internal learning diagram](internal-ml.png) groups all 36 prediction targets by the decisions they support and shows how the global model, reader history and current reading contribute evidence. Open the [learning diagram as a vector](internal-ml.svg) for a closer view. The registered agent count excludes the scheduler, training services and model workers.

The [AI model hierarchy](ai-model-hierarchy.png) shows how the global, reader and reading estimates combine in Adaptive mode, alongside the local and hosted models assigned to each task. The [vector diagram](ai-model-hierarchy.svg) records the development settings on 31 December 2026. Its example weights illustrate one choice forecast.

Teal diamonds mark the nine agents that can request inference. The [AI Executor detail](ai-executor.png) traces their requests through [ReadingWork](../src/Numa.Intelligence/Scheduling/ReadingWork.cs) and shows direct calls outside the agent bus, including possession checks recorded under World simulation. The [executor](../src/Numa.Intelligence/Scheduling/AiExecutor.cs) queues each job, runs the provider request and returns the result to the caller. The reading settings and task determine the [model route](local-models.md). The model names in the diagram are examples from the Development configuration.

The [communication bus](../src/Numa.Intelligence/Agents/AgentBus.cs) lets specialists ask each other typed questions, return answers and publish updates. Different stages register only the roles and evidence available at that point. Each conversation belongs to a verified owner, reading, edition, revision and operation. A handler can ask a follow-up in its own name while it holds the current request. It cannot change who is asking or retain that authority after it replies.

The [agent directory](../src/Numa.Intelligence/Agents/AgentDirectory.cs) defines the permitted senders, recipient, form of delivery, trigger and reason for each task. The operation registers a typed handler against that rule. The prose writer discovers which questions are connected before offering clarification to a model. The journal writer asks for earlier evidence only when the memory handler is connected. Each model call still requires a separate grant, a verified reading and any applicable spending authorization.

Open **Ctrl+Shift+A → Inspect reading → Integration health → Agent directory** in a local developer session. Select a role and filter by direction to see its contacts. A request returns a result to the issuing specialist. A notification informs a subscriber of a confirmed event. Counts and latest outcomes come from the exact sender, recipient and task in the retained reading history. A permitted route can remain unused when its trigger has not occurred or the book, viewpoint or settings exclude it.

An agent can have local duties while its model-driven feature is disabled. The continuity editor still checks sound masking and the director can guide chapter planning. The health panel reports passage correction and literary interventions separately. A manuscript page can use the media director even when the reader has no active character.

For example, the following exchange is possible while writing a passage. The second draft occurs only when a revision is permitted.

```mermaid
sequenceDiagram
    participant P as Prose writer
    participant M as Memory
    participant C as Continuity editor
    participant W as World simulation
    participant R as Narrative reviewer
    P->>M: What earlier encounter is relevant?
    M-->>P: Evidence available to this viewpoint
    P->>C: Check this draft against the outcome
    C->>W: Where are the objects and who holds them?
    W-->>C: Current physical constraints
    C-->>P: Result of the continuity check
    P->>R: Review the proposed wording
    opt A repair is possible
        R->>P: Request a targeted revision
        P-->>R: Return a bounded repair plan
        R-->>P: Return the revision criterion
        P->>R: Check the revised passage
    end
    R-->>P: Accept or use the authored fallback
```

The writer can also choose one clarification in place of its first draft on eligible narrative actions. The available questions depend on the enabled features and current evidence. Memory checks earlier experience, Continuity checks current conditions and possessions, Characters can ask Social about observable reactions, and the Director can clarify emphasis. Only a fixed question key is accepted. A question cannot supply arbitrary instructions or request a different character’s records. Answering it uses local rules and evidence. The final draft uses the remaining writing attempt and receives the same safety and review checks as usual. On a hosted route the clarification can use an additional billed request within the existing allowance. Speech, source cuts and protected passages retain their original contracts.

The interpreter can ask Memory for unambiguous wording in the eligible menu. The media director asks World about audible sources and Continuity about masking and weather. During a break the continuity editor can request chapter coverage, earlier decisions and physical consequences, then have the affected chapters checked before publishing the private update. Future chapter preparation has no model grant.

The bus caps one conversation at six levels of questions, 96 deliveries, 64 deliveries per sender and eight model requests across all participants. A repeated question type on the same active path is refused. Individual handlers have smaller grants and default to no model access. The ordinary two-draft limit, provider budgets and cancellation apply as well. A reader can inspect up to 96 recent exchanges per reading for 30 minutes. This metadata lives only in memory and is removed with the reading.

The [reading orchestrator](../src/Numa.Intelligence/Scheduling/ReadingOrchestrator.cs) checks the confirmed event against the permissions for this reading. After the foreground save releases its lock, the [server queue](../src/Numa.Intelligence/Scheduling/ReadingReviewQueue.cs) can start the review without a browser timer. For a passage with a content notice, an age check, a treatment or a source cut, the reader still checks that the relevant passage is open first.

1. The worker obtains a fresh provider scope and verifies the account version, owner, reading GUID, saved revision, edition, turn receipt and model permissions. Model calls use the original turn and reading allowance.
2. A confirmed turn notifies the eligible subscribers. Social reasoning can request a character assessment while the journal asks Memory about earlier experiences. Memory can also run independently when the journal is off.
3. When both memory and journal work qualify, the memory agent can pass a reviewed pair of witnessed excerpts to the journal. A refused, unavailable or disabled memory review contributes no excerpts. Private scores, speculative interpretations and discarded proposals stay out of the journal. Journal prose needs its own review.
4. Accepted results merge in a single guarded update. A new reading action or a settings change interrupts older work. A completed annotation can be recognized by the exact receipt without treating an unrelated change as safe.
5. The next eligible passage, profile assessment and chapter update use saved evidence. Reading in another tab can join a running review. Closing a tab only removes its observer. The local reader can still shut down when its last tab closes. A server shutdown cancels incomplete model work and cannot automatically repeat a potentially chargeable request.

Each host admits at most 512 confirmed review jobs. The local review queue takes its width from the verified reader preset, up to eight slots. Up to eight hosted reviews can run concurrently across different readings. A hosted review allows up to two concurrent calls. Selected turns have priority over waiting reviews and speculative work. Owners take turns within each priority, with each owner's requests served in order. Production throughput depends on available provider capacity.

## Running multiple workers

The default reader processes chapters locally. It needs no separate service. Only enable external work on deployments with an existing dedicated Numa PostgreSQL database and one or more matching worker hosts.

1. Use the same application build, catalogue and approved profile sources on the worker and reader. Configure the database through the normal server-side settings. Production uses the dedicated production database and its usual validation. In Development the worker accepts an existing Numa loopback cluster and never launches one.
2. From the reader’s normal content root, run `dotnet Numa.Web.dll --chapter-worker --check-configuration` with the correct path to the DLL. This checks configuration without connecting. Then start `dotnet Numa.Web.dll --chapter-worker` under the service manager. It loads the catalogue and processes chapter work without an HTTP listener or an AI provider.
3. Set `Numa__Ai__ChapterWorkers__External=true` on reader hosts and restart those hosts. Saves make eligible work due immediately. Each worker leases separate jobs with PostgreSQL row locks. A second worker may reclaim an abandoned lease after two minutes. Publication checks both the saved reading revision and the previous plan version.
4. The reader can fetch the latest private recipe on demand, recheck all dependencies, and use ordinary foreground resolution if no current result is available. If every worker stops, pending jobs wait for recovery. To return to embedded operation, remove the external setting and restart the reader.

Do not use the deterministic work queue to replay model requests. Live AI, the short-lived dashboard history and cancellation belong to the serving host. Keep a reading’s interactive connection on that host. Independent reader hosts share the PostgreSQL reading locks and credit ledger. A rolling deployment should drain in-flight reviews before stopping a host.

The [Model Manager](model-manager.md) starts one bundled llama.cpp router and creates a hardware preset. The AI Executor reads the verified reader slot count at startup and can reduce concurrency under load. A separate CPU worker handles eligible post-turn classifications and another handles embeddings. Multiple Numa processes on one machine can use the [authenticated inference gateway](reading-service.md) to coordinate requests across hosts. A failed generation never triggers an automatic resend to a second model.

### Optional durable local reviews

Local-model readers use cooperative recovery by default unless AI is disabled. `Numa__Ai__ReviewWorkers__Mode=Off` keeps the in-process coordinator. For distributed local reviews, select `Cooperative` on an eligible worker and `Submit` on a reader that only queues work. Use the same exact local model alias, edition, database and profile sources. Set `Numa__Ai__ReviewWorkers__Parallelism` from 1 to 8. Start a separate headless worker with `Numa.Web --review-worker`. The `--check-configuration` option performs static checks only.

The [recovery protocol](reading-service.md#resuming-a-conversation) persists eligible local review stages with stable message identifiers and renewable leases. An authorised replacement worker can reuse an accepted profile assessment or memory connection before completing a journal entry. Paid requests are excluded from automatic replay. Work that was never admitted to the ledger still depends on the originating host.

Open **AI activity → Agent health** to view current deliveries, progress, response times, dependencies and retry outcomes. In a local developer session, **Developer inspection → Inspect reading → Recovery history** shows worker restarts and the current reading’s durable receipts. The inspection excludes checkpoint contents. The Windows launchers supervise the reader independently of the agent bus. See [Windows host supervision](agent-host-supervision.md) for shutdown, recovery limits and standalone workers.

## Verification

Run `dotnet tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll --import-readiness` after building. This checks every declared sender route and a forbidden sender per task. It then imports an independent three-section manuscript into a disposable Studio workspace, validates the built edition and checks separate reader paths, including a skipped decision, a later reply, reload and journal causality. A scripted local writer and reviewer exercise rejection, authored fallback and an exact retry. No paid provider or database is used.

For a new title open **Import playtest → Opening choices and media** in Studio or the upload report. Review the number of openings that permit decisions, how many offer alternatives, and the media inventory. A quiet opening may be intentional. The inventory describes authored material and the reader evaluates actual media placement on the displayed words. Older reports without these counts still open normally.

`--media-estimates` checks both specialists, the actual mixer, cancellation, isolation and expiry. It opens the current Nika publication and an independent fixture in memory. `--reader-foundations` exercises the independent story, inventory, dialogue, notes, provider, memory and persistence checks. The current published routes remain covered by `--current-edition`.

`--literary-atlas` measures the current Nika edition and replays bounded pairs. `--reader-pair` starts two in-memory Nika readings from the same role, varies a real choice, checks up to 64 turns each and verifies removal. `--literary-lab` supports reproducible workloads and scripted failures. The `--self-check` option exercises the failure reducer. None of these commands records a human verdict.

Build with `dotnet build Numa.slnx -warnaserror`. Run the following checks with the Debug build.

```powershell
dotnet tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll --living-book
dotnet tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll --reading-evolution
dotnet tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll --reader-rehearsal
dotnet tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll --model-lab
dotnet tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll --narrative-trial
dotnet tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll --service-load 1000
dotnet tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll --prepare-benchmark --turns 10
dotnet tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll --studio-conversations
dotnet tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll --policy-display
dotnet tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll --language-and-writing
dotnet tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll --passage-continuity
dotnet tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll --current-edition
dotnet tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll --book-context
dotnet tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll --expansion-display
```

The concurrency fixtures use controlled providers and in-memory saves. They check isolation, cancellation, recovery, the reviewed handoff between agents and replay.

`--reader-rehearsal` tries eight strategies against the current development playtest and an independent fixture. It counts eligible, displayed and selected actions separately. Paired English and French histories vary one decision, preserve 52 intervening passages and check a different arrival and ending at chapter 40. Shared-role tests check privacy and conflicts. The long trial follows 2,400 decisions. Results contain counts and sampled sizes. No extra publication, database reading or saved report is required.

`--narrative-trial` compares 100- and 500-decision English and French routes against independent expectations. It times the reader engine and checks role changes, consequences and reloads. `--service-load` accepts 20 to 1,000 readers and defaults to 500. It measures the executor with four simulated workers and retries overflow after the first burst. It separately projects wait times at several reading speeds, using real cache lookups and explicitly assumed provider times. Only a hardware and provider trial can establish inference capacity. `--prepare-benchmark` also reports incomplete work on the current edition using simulated latency. These commands produce console results and need no paid provider or database write.

For an explicitly requested check of the running local development database, use `--check-local-reading <book-id>` with a published, guest-readable title. This opt-in command uses the normal reader schema initialization and creates one guest reading. It selects a viewpoint where available, bookmarks the reading, follows offered choices, reloads and deletes its own reading in a `finally` block. It verifies removal of the exact reading, journal, chapter plan and pending work. It prints the GUID for diagnosis if interrupted. It creates no accounts, backups, test tables or book copies and invokes no model. PostgreSQL may retain allocated space for reuse after deletion.

The separate `--chapter-storage <test-port>` check exercises concurrent database writers, conflicting updates and recovery leases. Use only a separately provisioned empty loopback `numa_reader_test` database with the dedicated `numa_reader_app` role. It requires no published edition.
