# Background learning in Numa

The reader and review worker start [prediction refinement](../src/Numa.Application/Reading/PredictionRefinement.cs) automatically. There is no setup switch, initial model download or separate training command. Each reading operation takes a snapshot of the current predictions. Agents use existing rules for any task without a qualified model. Training runs locally on the host. It cannot issue language model requests, alter consent, select an action, grant access to evidence or save a story outcome.

## What runs in the background

1. The executor, prefetch planner and narrative handlers submit numeric inputs and verified outcomes to bounded queues. The recorder drains batches every two seconds and attempts a final flush on shutdown. Training and model writes run in the background. Adaptive readings also make a bounded lookup for personal estimates.
2. Hosts read the active model from the dedicated Numa database at startup and once per minute. After 20 new batches a host can evaluate recent performance. Fitting requires at least 100 complete batches for that task and 64 new batches since its previous training or shadow decision. The host defers the cycle while its executor is busy or recent device measurements indicate pressure.
3. One host claims the window with a five-minute lease. It releases the database connection before [ML.NET and AutoML](../src/Numa.Learning/PredictionTrainer.cs) fit up to four tasks, starting with those waiting longest. The normal AutoML search uses at most six trials and two seconds per task, plus separate fitting and evaluation time for the other algorithms.
4. An offline winner enters a shadow test. The [evaluation service](../src/Numa.Application/Reading/PredictionEvaluation.cs) compares it with the current model and built-in rules on later outcomes. The shadow model has no authority over live decisions. A qualifying release preserves unaffected tasks. PostgreSQL verifies the lease, the window and the previous active version before saving the package and switching the active pointer atomically. Other hosts load it at their next refresh. In-flight requests finish on their original snapshot.
5. A completed evaluation without a winner advances the evaluation position and leaves the active models unchanged. If a worker exits early its lease expires. During a storage outage, agents keep the last working snapshot or use built-in rules. A failed batch is retried and a full queue drops new observations. The `Numa.Story` meter counts drops in `numa.prediction.samples.dropped`.

## Data and persistence

[PostgreSQL](../src/Numa.Infrastructure/Postgres/Readings/PostgresReadingStore.Predictions.cs) holds the shared ML.NET release for all hosts using the same Numa database. Global observations contain a schema version, task, numerical inputs, outcome and baseline. They contain no owner, session, reading or book identifiers, passages, typed commands, prompts or provider replies. Personal models are stored separately and linked to a reading. Treat both kinds of records as behavioural data and restrict database access accordingly.

| Table in `numa_reader` | Contents |
|---|---|
| `prediction_batches` | Up to 8,192 numeric batches of at most 16 KiB. Each task can retain its latest 192 batches. The newest observations fill the remaining slots. Alternatives for the same decision stay together. |
| `prediction_models` | Up to eight versioned packages of coefficients, biases, test counts and comparison errors. Each package is at most 64 KiB. |
| `prediction_state` | The active release, generation, latest and evaluated batch positions, the training lease, per-task shadow models, recent errors, drift counters, up to 16 release events and 64 experiment results. |
| `reading_prediction_models` | One [private model](../src/Numa.Infrastructure/Postgres/Readings/PostgresReadingStore.PersonalPredictions.cs) of up to 32 KiB per contributing reading GUID, with the last incorporated storage revision. Ownership and access follow the parent reading. |

The choice predictor learns from confirmed visible menus even in authored mode, without generating a speculative paragraph. A typed request, a skipped or forced decision and a failed or stale write supply no choice label. Standard and Quiet readings use general features of the current alternatives. Adaptive readings can contribute past preferences after eight qualifying decisions in the same viewpoint and history. Reuse compares already approved drafts at selection time and excludes a selected draft that failed exact replay. Only a reader who enabled local preparation receives speculative drafts.

## How the three estimates combine

The shared model learns in every mode. With **Adaptive** selected, Numa also learns a [small incremental classifier](../src/Numa.Intelligence/Predictions/PersonalModel.cs) from committed observations. It keeps counts and feature sums for positive and negative outcomes. A displayed menu counts as one choice observation. Speculative work can consult the private model but cannot update it. Confirmed turns and saved reviews contribute through a separate background queue. Retries check the saved revision before applying an update.

1. **Global** starts with the active model for the task, or the built-in estimate when a qualified model is unavailable.
2. **Reader** combines the saved statistics from up to 16 other recently updated, accessible readings under the same owner. Choice, contextual choice, draft reuse, thread interest and pacing can transfer. The current reading is excluded. No duplicate profile needs to be kept in sync.
3. **Reading** applies the evidence stored under this reading's GUID. Character motivation, emotional response, relationship change and thread importance stay at this level. Device capacity, provider quality, safety checks and spending limits stay independent of personal preferences.

Each personal estimate has zero weight until it has eight batches for that task. With `n` batches, the reader estimate receives `0.5 × n / (n + 16)` of the first blend. The reading estimate then receives `0.8 × n / (n + 16)` of the final result. For 16 batches from other readings and eight in this one, the final weights are 55% general, 18.3% reader and 26.7% reading. This is a blend of forecasts. Only prefetch ordering consumes the personalised choice and reuse estimates. Narrative forecasts do not change authored outcomes.

Switching away from Adaptive pauses personal learning and use in that reading. Previously saved evidence remains available to other Adaptive readings under the same owner. Deleting a reading cascades to its private model and removes its contribution from subsequent reader estimates. A snapshot already in use finishes unchanged. The shared model has no per-reading link for reversing historical contributions. A failed or slow private lookup falls back to global estimates.

### Measuring personal predictions

The worker compares three estimates of the same eligible decision before incorporating its outcome. The observatory shows mean squared error for the shared estimate, the estimate with other readings, and the final blend. After 128 comparisons, each new result receives 1/128 of the running estimate. An alternative on the same menu is never counted as a separate decision. These observational comparisons help identify harmful personalisation. They cannot establish that the schedule caused a change in behaviour.

The [interest profile](../src/Numa.Application/Reading/ReadingInterests.cs) contrasts a selected action with the options actually displayed. It measures exploration, dialogue, movement, label detail, uncertain outcomes, investigation and emotional exchanges. Detail and uncertainty are proxies for complexity and suspense. Two moving averages track changes over approximately eight and 96 choices. The [clustering step](../src/Numa.Intelligence/Predictions/ReaderTaste.cs) uses at most three clusters of this owner's readings. After eight decisions it gives the nearest group more influence when ranking unread books on the Home shelf. It uses broad genre tags. It cannot grant access, alter Resume or change an authored choice. Frequent contacts come from confirmed interactions with characters who are still visible. No character names enter the model.

## Inspect a running reader

Open **AI activity → Developer inspection → Inspect reading → ML observatory** in an authorised local developer session. Reopen the inspection to refresh the snapshot. Select **Choice** in an Adaptive reading to see the effective weights, evidence counts and short reading ID. The release and evaluation metrics describe the global model. Reading performance and provider comparisons cover only the current private reading. A blank measure means there was insufficient evidence. The panel is hidden during blind evaluation.

The task picker shows training progress, active or shadow algorithms, accuracy, calibration, confidence and recent error. Confidence is a one-sided 95% Wilson lower bound on success across the held-out decisions. Continuous predictions count as accurate within the larger of 0.03 normalised units or 20% of the target. Rankings use the first pick. Other tasks classify scores at 0.5. Calibration compares ten score bands with their observed frequencies.

The preparation section separates ready, partial, unattempted, abandoned, failed and rejected work. P95 measures the server interval through save for observed decisions. Estimated wait avoided sums elapsed preparation time for finished drafts that passed exact replay. CPU, GPU and memory statistics show what the host could measure. GPU utilisation requires a supported local NVIDIA query. A reduction in free VRAM is a pressure signal and cannot establish peak allocation by one job.

The [health monitor](../src/Numa.Application/Reading/LearningMonitor.cs) tracks recorder and training heartbeats independently. An empty queue is normal. A blocked recorder for 30 seconds, no refresh for six minutes or a training backlog with no progress for ten minutes raises a warning. A model is considered inactive after 8,192 evaluated batches without a new observation for its task. Local development and Home readers report the worker state in the `X-Numa-Learning` header of the loopback readiness probe. The reader can remain available on built-in rules if training is unavailable.

On startup the reader compares two fresh machine measurements about twelve seconds apart to observe resource pressure. A reading, AI call and payment are unnecessary. This is separate from the [synthetic cold-start prior](../src/Numa.Intelligence/Predictions/ColdStartPressure.cs), which tests device limits over simulated demand, checks monotonicity and can only reduce optional work. Synthetic outcomes never enter the database, holdout or shadow comparison.

## Check the live release

Run the following command in the same environment as the reader. It reports the active and previous model IDs and the evaluation position. A new database starts with the built-in rules.

```powershell
dotnet run --project src/Numa.Web -- --prediction-status
```

To roll back, supply the current ID reported by the status command. Rollback checks that ID, revokes any open training lease and preserves the evaluation position. If the previous release has aged out, the reader resumes using the built-in rules. Background learning continues as new observations arrive.

```powershell
dotnet run --project src/Numa.Web -- --prediction-rollback <active-model-id>
```

## Validation and release criteria

The [version 2 schema](../src/Numa.Intelligence/Predictions/PredictionEngine.cs) checks feature width, numeric ranges and grouping. Features, baselines, outputs and labels range from zero to one. Duration targets use a 180-second scale. The models learn observed outcomes, including the reviewer's decisions, which can differ from a human editor's judgement.

| Task | Inputs in order | Observation and comparison |
|---|---|---|
| RequestDuration | Previous run estimate, occupied slots, local route, local writer, priority, prose writer, reviewer, output token limit | Completed job run time, excluding queue delay. Compare with the moving average for the agent, task and route. The initial prior is 8.5 seconds locally or 4 seconds hosted. The ordinary display without a model uses the upper quartile after three samples. |
| DraftDuration | Existing forecast, deviation, warm model, queue depth, battery, likely chapter change | Elapsed time of completed preparation that needed a model. Compare with the original scheduler estimate. |
| ResourcePressure | CPU, free RAM, free VRAM, VRAM availability, model warmth, queue depth, battery | Capacity constraint at the next distinct device sample within two minutes. Compare with the current constraint. |
| Choice | Position, inverse choice count, topic frequency, smoothed topic share, exploration, dialogue, travel, three current action flags for exploration, dialogue and travel | Confirmed selection. Compare with the existing topic order using smoothed shares. |
| DraftReuse | Topic share, position, recent reuse fraction, recent outcome count, reading window, draft limit, the same three current action flags | Exact reuse of a ready draft. Compare with recent reuse or the topic share when history is empty. |
| MemoryRelevance | Cue overlap, evidence overlap, passage coverage, evidence length, relative recency, original position | Candidate supported by the second review. Compare with the first candidate in the original order. |
| DraftRejection | Draft length, outcome length, relative length change, source word coverage, speech, retry | Rejection after local checks and a valid verdict. Compare with expecting approval. |
| ContinuityRisk | Focused lines, prior events, causal fraction, visible conditions, skipped fraction, linked conditions | Accepted correction or explicit no-edit. Compare with the presence of linked conditions. |
| CharacterResponse | Utterance length, shared recall, reactions, visible conditions, line of sight, signal available | Approved speech versus approved silence or a signal. Compare with expecting speech. |

### Extended predictors

| Area | Tasks and evidence |
|---|---|
| Executor | QueueWait, TokenDemand, StartupOverhead, VramPressure, AgentWorkload, ProviderFailure, DraftRevision and ModelQuality use short and long moving estimates, observation counts, task context, queue occupancy, dependency and token limits. The executor labels measured queue wait separately from provider time. Missing measurements and cancellations do not provide false successes. |
| Scheduling | ChoiceDuration and ChoiceApproval estimate per-option work using the page forecast, model warmth, bounded length measurements and action properties. ContextChoice adds language and broad genre flags to the choice vector. The shared model learns across titles without identifying a book or reader. |
| Characters | CharacterMotivation, EmotionalResponse and RelationshipChange estimate the occurrence of plan, emotion and relationship evidence. The labels come from committed same-viewpoint events. |
| Narrative | ThreadImportance measures development of an existing thread. ThreadInterest measures voluntary choice of an option with related wording when contrasting options were visible. That is a proxy for interest. CallbackTiming ranks already eligible callbacks in reserved slots. Pacing observes literary direction without overriding an urgent scene. |
| Writing | ProseRepetition and DialogueRepetition compare bounded, compatible prior language. VoiceConsistency uses style differences and the independent review. These estimates do not waive a review or authorize new content. |
| Agent supervision | AgentFailure, AgentLatency, AgentMemoryPressure, AgentRetrySuccess, AgentRecoveryTime and AgentTransferRisk estimate initial delivery faults, elapsed time, memory pressure, retry success, recovery time and the risk of another failure after a previous fault. |

The [agent supervisor](../src/Numa.Intelligence/Agents/AgentSupervisor.cs) uses bounded per-reading timing and outcome summaries. High-frequency observations are limited to the first 16 deliveries of each conversation. Cancellation and refusal do not count as transport failure. A repeated failure is a proxy for the possible benefit of reassignment. The model can adjust deadlines and backoff only on repeatable, read-only work. It has no authority to transfer a reading, bypass a lease or restart a process. Deterministic limits work without trained models.

### Selecting and monitoring models

Each task uses chronological 60/20/20 training, validation and evaluation splits, with at least 20 complete batches and varied labels in each. Fitting is capped at 16,384 rows. The [training code](../src/Numa.Learning/PredictionPortfolioLearners.cs) compares fixed and AutoML-tuned SDCA, FastTree, LightGBM, logistic regression for classification, and LambdaMART for grouped ranking. Unavailable optional native trainers can be skipped. Each export must reproduce the trainer’s raw scores. Classification and ranking also test a sigmoid calibration fitted on a separate training slice. The reader scores bounded coefficients and small trees directly.

A candidate must lower mean squared error against the baseline and any incumbent on the same held-out rows, preserve first-choice accuracy for rankings and meet a 35% lower confidence bound. The live service then requires at least 20 **new** batches with varied outcomes. Mean paired loss improvement must exceed both 0.000001 and 1.645 estimated standard errors. Rankings must preserve first-choice performance. ContextChoice also checks each language and genre group with at least 20 shadow decisions. This is a conservative release rule. Observations from a reading can be correlated.

A drift warning requires a fresh window where mean squared error exceeds both 1.5 times the model’s held-out error and 1.1 times the live baseline error plus 0.001. Two consecutive bad windows for the same task automatically revert the active release to its predecessor or built-in rules. A healthy window clears the warning. A rollback clears outstanding challengers and requires fresh observations before fitting again.

See [runtime use and diagnostics](living-reading.md#background-predictions). Use the [preparation benchmark](living-reading.md) for controlled timing and replay tests. Scripted choices and simulated delays cannot establish a real-world speedup. Compare actual ready-on-selection rates, 95th-percentile foreground waits and unused draft time under equivalent workloads.

The [experiment planner](../src/Numa.Learning/PredictionExperiments.cs) selects informative columns, proposes a pair of features that explains residual error, and considers a recent-only fit during drift. AutoML splits the normal search between SDCA and either FastTree or LightGBM. The best single model competes with two-model ensembles at three blend ratios. Every candidate must fit the serving budget. Feature importance reports up to three increases in validation error after shuffling individual columns. A high score indicates a useful association, without establishing causality. Recent experiments link candidate and parent IDs to test errors, rejection or promotion, and the resulting release.

## How predictions affect scheduling

[The planner](../src/Numa.Intelligence/Scheduling/PrefetchPolicy.cs) compares up to 64 ordered prefixes of eligible choices. It rewards expected time saved and readiness, penalises wasted work, and estimates the 95th percentile of residual waits across approved and rejected outcomes. It can stop early. A local projection of a second decision supplies a tie-breaker only after the actual scene, revision and visible choices match. The menu, story clock and permission to prepare proposals remain unchanged.

[ML.NET time series](../src/Numa.Learning/ReadingSeries.cs) fits a one-step SSA forecast with 24–64 duration observations and checks for spikes. The scheduler falls back to measured timings when the native trainer is unavailable. Reading and narration rates, decision delay, upcoming images and visible session lengths help bound the useful preparation window. A pause estimate needs three comparable prior intervals. It is a proxy for likely stopping, never a diagnosis of fatigue. Browser intervals stay in the tab. Model and decision timing series are transient. Media preparation respects the current passage, battery, visibility, playback and data-saving settings.

The [executor](../src/Numa.Intelligence/Predictions/ExecutionForecast.cs) estimates separate short and long trends by work type and resolved model. It uses task-specific evidence for recommendations. Prose quality uses independent draft verdicts. For memory it uses reviewed anchored proposals. A valid reviewer verdict counts even when it rejects the prose. An interpreter gets credit only when its specific suggestion is confirmed and saved. Dismissing an offer is not evidence that the suggested action was wrong.

The [contextual bandit](../src/Numa.Intelligence/Predictions/RouteBandit.cs) compares eligible Fast and Deep models for the same agent, task, priority, dependency and size class. Each route needs eight judged and eight completed requests. The upper confidence bonus favours under-sampled competitive routes. Deep needs a five-point predicted gain. A cheaper or faster Fast route can tie on quality for eligible work. [Provider guards](../src/Numa.Providers.OpenRouter/Client/AdaptiveRouting.cs) preserve reader pins, sensitivity rules, timeouts, spending limits and fallbacks. There are no additional paid probes. The observatory separates the reduction in credit reservations from the difference in configured rates applied to the same measured token counts. Neither is a billing adjustment.

[Local capacity](../src/Numa.Intelligence/Scheduling/LocalCapacity.cs) adapts writer concurrency within the slot count of the verified [bundled llama.cpp router](model-manager.md). Recent throughput, failures, CPU load and free memory can lower the limit. The executor reserves VRAM headroom and estimates how long a recently used model should remain loaded. These short-lived measurements and the route bandit stay on each host.

For an eligible background assessment, [the executor](../src/Numa.Intelligence/Predictions/ExecutionForecast.cs) compares the CPU classifier and the reader before sending any text. A recent sample with at least 85% CPU usage or under 4 GB of free RAM keeps the assessment on the reader. Predicted failure risk of 50% or higher, low predicted quality or a quality gap above ten percentage points can also rule out the classifier. When both duration forecasts are available and the writer is free, the scheduler compares predicted run time plus queue delay. It normally keeps the classifier within 25% of the reader estimate. Competing reader work or high predicted GPU pressure favours the CPU route.

Only the dispatched job contributes its timing and outcome. Cancellations and replays contribute no execution labels. Existing quality checks still apply to the model's answer. The scheduler never submits a duplicate prompt to measure the alternative.

The [narrative forecast](../src/Numa.Application/Reading/NarrativeForecast.cs) estimates tension and structural surprise from consecutive verified beats. It checks for repeating patterns across one to four beats. The literary director can use these cues and prioritise already disclosed threads when permissions allow. Urgent scenes retain their precedence. The character observatory flags potential emotional discontinuities and relationship consequences with their evidence. Contradiction checks protect established character behaviour while preserving approved text. Forecasts cannot determine story outcomes.

The [language and genre projection](../src/Numa.Application/Reading/PredictionDomain.cs) uses a fixed set of broad groups and an unknown category. ContextChoice is trained across titles with those features, with separate vetoes for sufficiently represented groups. It does not infer a reader identity. Verify unfamiliar editions and readers independently because adjacent observations can be correlated.

## Verification and offline experiments

The normal reader needs none of these commands. The first checks below exercise controlled providers and synthetic training data. The storage check requires an empty, disposable `numa_reader_test` database on its own loopback port with the dedicated login and schema from [PostgreSQL setup](postgres.md). It checks training, restart, competing hosts, rollback and retention. Never use a development or production port for it.

```powershell
dotnet run --project tests/Numa.Checks -- --predictions
dotnet run -c Release --project tools/Numa.Training -- --predict-check
dotnet run --project tests/Numa.Checks -- --prediction-storage <test-port>
```

The [offline CLI](../tools/Numa.Training/PredictionTraining.cs) also accepts separate versioned `observations.jsonl` fixtures outside the project. Its model directory is independent of the live database. Use `--holdout` for a disjoint test log. In that case training and validation use an 80/20 split. Numeric data alone cannot establish independence across books or readers. Use independently assembled fixtures to test generalization. The optional `--automl` flag extends the offline tuning budget to 24 trials and eight seconds per task.

```powershell
dotnet run -c Release --project tools/Numa.Training -- --predict-cycle $samples $models --holdout $test
dotnet run -c Release --project tools/Numa.Training -- --predict-deploy $models $candidate
dotnet run -c Release --project tools/Numa.Training -- --predict-rollback $models
```

A cycle saves a candidate when one qualifies. Add `--deploy` to activate it in the offline directory. The offline `--predict-watch $samples $models 60` command polls file growth every 60 minutes until interrupted. It is independent of the automatic PostgreSQL service.
