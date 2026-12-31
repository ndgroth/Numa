# Local models in the reader and Book Studio

## Start the local model server

Use the [Numa Model Manager](model-manager.md) to register and verify local GGUF files. Numa uses `../NumaData/local/Models` by default, or `local/Models` beneath the configured external data root. Each subfolder keeps one model's GGUF files, its `model.json` manifest and any companion files. A split model such as `qwen4-35b-a3b` has one alias for all shards.

Numa uses the Windows x64 runtime in `dependencies/llama.cpp/win-x64`. Keep the model library, generated presets, API key and process records in the external data root. From the Numa directory, verify the bundled runtime and the selected weights, then start the router.

```powershell
pwsh -File scripts/Numa-Models.ps1 VerifyRuntime
pwsh -File scripts/Numa-Models.ps1 List
pwsh -File scripts/Numa-Models.ps1 Verify -Alias qwen35-9b
pwsh -File scripts/Numa-Models.ps1 Start
pwsh -File scripts/Numa-Models.ps1 Status
```

One authenticated llama.cpp router listens on `127.0.0.1:18180`. It starts a worker process for each active model. The reader, Studio and tools share this router. A sleeping worker can still appear in the process list. Use `Status` to see the active preset, reader slot count, predictive alias and loaded models. The key stays on the server.

## Prepare choices while reading

After signing in and choosing a viewpoint, open **Settings → This reading → Live AI options**. Choose **Fully dynamic**, select **Local** under **Writing model**, and save with **Prepare choices while I read** checked. The setting applies to this reading. Selecting **Default** retains the older task-based routing. Authored mode and a new fork start without automatic generation.

The reader estimates which of up to four currently available suggestions to prepare first. This leaves the visible menu order unchanged. A short delay filters rapid page turns. The browser estimates remaining reading time from the visible word count and recent page turns. The scheduler starts with a 17-second estimate and learns each model’s measured drafting and review time, including variation. It allows for recent model use, a likely chapter transition, waiting work, battery and available CPU, RAM and GPU memory where measured. The residency hint expires after five minutes. It limits work on battery power and stops on a hidden tab, low battery or inactivity. Opening the journal or map can leave more time for already offered choices. Navigation and profile edits invalidate stale drafts.

Numa prepares one choice at a time for a given page. Different readings can share the reader model’s verified parallel slots. A selected turn takes priority over queued background requests. Authored choices that need no inference leave the budget available for other choices. Preparation never advances the story, edits the book, records a skipped choice or publishes a candidate to the browser. At submission the normal engine checks eligibility and replays only responses matching the exact writing or review request. A changed reading, model, viewpoint, profile context or page can require fresh work.

Selecting a choice immediately discards unrelated drafts, empties the queue and cancels any other generation for this reading. Numa uses the selected draft if it is ready, finishes it if it is running, or starts it directly if it was queued. A custom request clears the speculative work and follows the ordinary resolver. Cancelling a confirmation lets the reader prepare the visible choices again.

While a submitted turn is pending, the selected choice and the forward page button show progress. The forward indicator appears after 140 ms so a fast result can arrive without a flash. Ordinary pagination and background preparation leave the controls idle.

### Hosted models and consent

The model list uses the server’s configured text tasks and optional `Numa:Ai:ReadingModels` entries. Each entry has a fixed `Model` ID and an optional `ReasoningEffort`. The Development reader includes `openai/gpt-6.2-astra` as an additional choice. Hosted models require an enabled and configured OpenRouter service. Appearance in the list does not guarantee capacity or a price within the server’s limits. A saved selection cannot direct a request to an arbitrary model or endpoint.

Only the explicit local route can prepare alternatives. **Review earlier details in the background** can run on a selected local or hosted model after a new eligible turn has been saved. An opted-in review may use two requests against that same turn and reading budget. An approved connection is saved on the current passage without advancing the story. Reopening or replaying the reading cannot issue another review. The default route keeps its existing synchronous review behavior. Specialized expansion and alternative wording use their own approved model pairs and are unavailable under the explicit local route.

## Keep later passages consistent

In **Settings → This reading → Live AI options**, choose **Fully dynamic** and select a specific writing model. The optional permissions start off. Changing the mode or model clears them. Each hosted request, including a rejected proposal, counts toward the same applicable turn and reading limits.

With **Keep later passages consistent** enabled, the server prepares [later chapters](living-reading.md) after a save. It applies confirmed changes to this reading’s previous working version and updates references to earlier decisions. Preparation makes no model requests. Only an eligible passage the reader reaches can trigger a model correction.

**Keep later passages consistent** checks an eligible arrival after the reader selects an action and before the new passage appears. Numa searches up to 4,096 recorded turns on this path and ranks decisions that share details with the reached passage. It sends at most 32 relevant records in chronological order, within a 6,500-byte history budget. Earlier options can be identified only by labels the reader actually saw. A skipped option records what the reader passed over on that occasion. The reader might have taken that action later.

The selected model can propose corrections to at most three sentences from a bounded selection of the character’s current narration. It must cite relevant outcomes for each change. Numa validates the source, citations, physical continuity and disclosure, and asks the selected model to review the proposed edits in a separate call. A contradiction can be corrected in place. A missing consequence can add a sentence tied to earlier events. Uncertain or rejected output leaves the existing text intact.

The resulting words belong to this saved reading. The original book, recorded actions, clock, facts and menus remain unchanged. Reloading and ordinary pagination use the saved text without a new request. Linked chapters preserve anchored media and speech. Only the playable character’s excerpt can be sent for review. Dialogue, protected anchors, cut scenes, changed conditions, timed choice windows and detours remain under existing authored rules. Matching depends on available evidence and the model can miss an implication. This check can add time to a selected turn even when its immediate action is already prepared.

**Update character profiles while I read** assesses eligible exchanges and actions only after a successful save. With **Local** selected, Numa can assign a compact assessment to the [predictive worker](#local-workers). Numa checks the speaker, observer and quoted evidence. The result belongs to this reading and contributes to later character behaviour and writing through the existing profile timeline. It cannot change a choice already made or update the shared character baseline. A fork keeps only evidence established by its starting point. The same saved turn cannot trigger another paid review on reload.

### Verification

`--living-book` checks the reading queues, five-chapter updates, reversal and restart, sentence references, shared seats, the literary director, journal, character behaviour, detours and sensory cues. `--literary-director` runs the focused director and journal cases.

Run `dotnet tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll --passage-continuity` after a Debug build. This covers two readings reaching the same chapter after 54 decisions, a longer history with a crowded set of matches, rejection, reload, profile evidence and media alignment. Model replies in this regression are controlled.

`--prepare-benchmark` exercises 50 turns of the current development edition with simulated request times and projects 15, 30, 60 and 90 seconds of reading time. It uses an in-memory reading and no hosted service. Use `--prepare-benchmark --turns 2 --live` for a short run with the configured local model. Reading intervals remain simulated. The measured preparation time includes work the reader may discard.

### Local workers

On hosts with at least 24 GiB of RAM, automatic settings allow three workers. Smaller hosts start with a limit of two. Each model loads on demand.

- **Reader** handles writing, interpretation and narrative review. Studio can load a different foreground model when the active one is idle. Both the draft and its review stay on the selected reader model during choice preparation.
- **Predictive** uses a separate CPU slot for small, structured assessments of a delivered exchange, conduct or a possible memory connection after a turn is saved. This requires an eligible local review, room for three workers and a distinct installed model. The scheduler checks CPU and memory pressure and available [execution forecasts](prediction-training.md) before choosing the worker. If it stays with the reader, it makes the decision before sending the request.
- **Semantic recall** uses a CPU embedding worker with its own thread budget. Its vectors use the model’s registered pooling and weight identity.

When a likely draft is ready and there is enough spare reading time, Numa can warm the classifier for an enabled background review. The load sends no prompt or projected text. Selecting the draft cancels the optional warm-up. The normal review must still verify the saved turn before requesting inference.

To migrate from older local settings, clear the standalone `Numa__Ai__LocalModels__LlamaCpp__Enabled` switch and its model and port overrides. An enabled standalone route is rejected. Choose an installed reader alias through the [Model Manager](model-manager.md) and restart the affected hosts.

## Default task assignments

The Development settings in [the reader](../src/Numa.Web/appsettings.Development.json) and [Book Studio](../src/Numa.BookStudio/appsettings.Development.json) select local model aliases by task. Use the [manager](model-manager.md) to change assignments. Restart the affected host after changing its settings.

| Task | Default model | Setting under `Numa:Ai` or Model Manager task |
| --- | --- | --- |
| Live writing, dialogue and review in the reader, review in Studio | Qwen 3.5 9B (`qwen35-9b`) | `LocalModels:Reader` |
| Character and relationship evidence | Qwen 3.5 9B (`qwen35-9b`) | `LocalProfiles:Model` |
| Typed action suggestions | Qwen 3.5 9B (`qwen35-9b`) | `LocalInterpretation:Model` |
| Studio preview prose | Astrea R8 Chat 9B Q4_K_M (`astrea-r8-9b`) | `LocalModels:Draft` |
| Studio second opinion on two speakers | Astrea R8 Chat 9B Q4_K_M (`astrea-r8-9b`) | `LocalModels:SpeakerReview` |
| Studio alternative wording with a word limit | Gemma 4 12B IQ4_XS (`gemma4-12b`) | `LocalModels:ConstrainedDraft` |
| Eligible background classification | Phi-4 Mini (`phi4-mini`) | Model Manager task `Predictive` |
| Semantic recall when enabled | BGE-M3 (`bge-m3`) | `SemanticRecall:Model` |

The live reader keeps one writing model for the turn to avoid reloading weights between writing and checking. Ordinary Live AI still needs a signed-in reader and permission for that reading or prompt. Authored mode stays the default. Local writing uses no credits. The writing adapter checks that the requested alias is available locally before sending a passage. Missing models, oversized prompts, partial answers and invalid output leave the existing fallback in control. No failed local writing request is retried on a hosted provider.

Narration can use public forms of address, observed speech, time and physical constraints visible to the viewpoint. In a private exchange the other speaker can receive up to four additional facts visible to both participants. The author’s private character register stays outside these prompts.

Studio requests a separate model for review of a word-limited alternative. It checks both installed model digests, the word count and continuity. A suggestion needs the editor’s approval before it changes the book. A speaker opinion uses numbered clues and cannot overwrite a confirmed attribution.

Manuscript processing, media, reader treatment requests and explicit expansion retain their own hosted routes, permissions and costs. Setting `Numa__Ai__LocalModels__Enabled=false` restores the previous provider for writing and Studio opinions. Profile analysis, action matching and semantic recall have independent settings. Production and Home do not opt into these Development writing defaults.

After a Debug build, run the following from the solution root. Omit `--live` for offline checks. The live check sends an independent ferry scene and numbered speaker clues to the local llama.cpp router. It never uses an external account.

```powershell
dotnet tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll --local-model-routing --live
```

## Local action scoring

The [background prediction service](prediction-training.md) learns how to schedule work and rank evidence automatically. The typed-request scorer below is a separate experiment that can change the action suggested for a reader to confirm.

The reader can use a small linear model to score typed requests against eligible actions after the existing parser. The reader asks for confirmation before committing a suggested action. The scorer uses the request and supplied choice labels. Low scores and close results pass through to the usual local or configured provider fallback. Book Studio uses the same reader path in its preview.

## Evaluate typed requests

From the Numa directory, set `$books` to the external benchmark library containing the archived `gold-rush` gate route used by [ActionExamples](../tools/Numa.Training/ActionExamples.cs). Use a fresh results directory for each run. These experiments do not run against the current Nika edition.

```powershell
$books = Read-Host 'Path to the benchmark edition library'
dotnet run --project tools/Numa.Training -- --actions $books ../NumaData/local/ml/actions
dotnet run --project tools/Numa.Training -- --actions $books ../NumaData/local/ml/actions-with-llama --llama
dotnet run --project tools/Numa.Training -- --actions $books ../NumaData/local/ml/actions-with-automl --automl
```

The default action experiment compares the parser, character-bigram similarity and ML.NET. The `--llama` option uses Numa's loopback interpreter. The AutoML option runs a bounded search over the linear trainer's regularization on the validation examples.

[The labelled examples](../tools/Numa.Training/ActionExamples.cs) include English and French requests for a synthetic workshop and an authored route. Training, validation and evaluation use separate scenes. The benchmark checks each intended action against the engine. The run exercises the ordinary Book Studio preview resolver. Results list correct direct resolutions and suggestions, wrong results, abstentions, missed actions, planned sequences and elapsed time by language and book. Inspect whether a candidate adds correct suggestions and how many wrong results it adds before using it. The included examples are a development corpus with author-written prompts.

To try a candidate, set `Numa:Ai:LocalInterpretation:RankingModelPath` to the absolute path of its `*.candidate.json` in the reader or Studio configuration, then restart that host. The path is unset by default. An invalid file leaves the existing interpreter available. The file contains versioned coefficients and thresholds. The offline action scorer uses its own training command.

Use unfamiliar phrasing and unsupported requests when evaluating a candidate. Keep the scorer disabled until held-out results justify enabling it.

## Review speakers in Book Studio

Open **Book Review → Speaker review** on a compiled edition. The list shows quotations without a stored or locally resolved speaker. Open a finding to compare the quotation with the surrounding passage. Each entry gives the playable scene ID and UTF-16 passage offset. When Studio can link a source paragraph or chapter, it offers that link beside the excerpt. Review the quotation before changing the draft. The queue only orders findings.

The default ordering uses nearby speech verbs, punctuation and adjacent quotation lines. To test a learned ordering, export local examples from a compiled edition:

```powershell
dotnet run --project tools/Numa.Training -- --speech-sample ../NumaData/Books/Book00Nika/Publication ../NumaData/local/ml/speech-labels.json
dotnet run --project tools/Numa.Training -- --speech-train ../NumaData/local/ml/speech-labels.json ../NumaData/local/ml/speech-results
```

Before the second command, change `worthReview` to `true` for spoken lines with source evidence an editor could use to resolve the speaker, or `false` for quoted writing, mentions and lines with insufficient evidence. Leave unreviewed examples as `null`. Label both outcomes across several chapters. The tool holds out every third labelled chapter and compares average precision with the speech-cue ordering. The labels file contains passage excerpts and belongs in local project storage.

To test the result in Studio, set `Numa:Studio:SpeechReviewModelPath` to the absolute path of `speech.candidate.json` and restart Studio. Use the same review page to inspect the new ordering.

Studio defaults to the speech cues. Compare average precision on held-out chapters before changing that ordering.
