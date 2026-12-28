# Running a blind literary evaluation

Use an independent, previously unseen manuscript. Keep test manuscripts, expectations and private results in the external Numa data folder. Test the current Nika publication through `--current-edition`. Do not reimport it for this trial.

For the repeatable corpus, versioned signal counts, frozen retrieval and held-out comparisons see [Independent literary evaluation](independent-evaluation.md). The [Phase 15 and 16 engineering record](phase-15-16.md) separates claims reviewed from effects verified in play.

## Before generation

Ask a different editor to freeze the expected evidence before anyone sees model output. Use the source file's SHA-256 and the paragraph IDs assigned by the importer. Include examples a reader ought to recover, plus plausible connections the book does not support. A version 1 key has this shape.

```json
{
  "version": 1,
  "sourceHash": "<file SHA-256>",
  "expectations": [
    {"category":"motif","earlier":"text-000001","later":"text-000006","supported":true},
    {"category":"conflict","earlier":"text-000002","later":"text-000005","supported":false}
  ]
}
```

Allowed categories are `theme`, `motif`, `foreshadowing`, `subtext`, `reliability`, `ambiguity`, `conflict` and `intent`. A claim about narrative intent is always tentative.

## Run and score separately

From the repository root, use a local Ollama model already installed on this machine. The runner connects to the loopback service. Use a fresh results directory for a new independent trial. Reusing the directory resumes validated checkpoints for the same source, model and trial protocol.

```powershell
dotnet build Numa.slnx -warnaserror
$checks = 'tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll'
$root = '../NumaData/tests/Numa.Checks/Fixtures/editorial-trial'
dotnet $checks --editorial-trial "$root/orbit.md" qwen3.5:9b '../NumaData/local/editorial-trial/measurements'
```

The runner imports the text, scans the cast and passages, performs the close and whole-book readings, reviews connections and character studies, builds a temporary edition and runs its playtests. It uses automatic viewpoint discovery. It does not publish an edition, generate artwork or audio, or run the separate commercial upload workflow. Model work is capped at 120 requests per invocation. The private report records the local model digest, source hash, readings, observations and playtest measurements. The temporary playable edition is removed after the run.

Use the generated report path printed when the test succeeds. Supply the key only to the scoring command.

```powershell
dotnet $checks --editorial-score "$root/orbit.md" '<path to result.json>' "$root/orbit.expected.json"
```

Count supported exact category and ordered paragraph matches separately from ambiguous matches. Check how often negative controls were endorsed or disputed. Review unlabelled pairs separately, since more than one pair of passages can support a good interpretation. An exact match does not establish that the explanation is sound. Compare each explanation to its citations and inspect whether the viewpoint could know it at that point.

Run `--whole-book` without a live model to check validation, malformed responses, revision limits, resuming, private Studio pages and scoring. Run `--literary-import` for the wider integration checks.

## Comparing reviewers on identical passages

The direct comparison accepts two to 36 short paragraphs of up to 360 characters each. It checks every input paragraph against the final evidence list. This isolates the literary task from differences in prior cast extraction. Use `--editorial-trial` separately to test the complete editorial workflow and temporary compilation. The local trial also supports `--scan` to stop after the cast pass and `--critic <second-installed-model>` to select an independent local reviewer.

```powershell
$root = '../NumaData/tests/Numa.Checks/Fixtures/editorial-trial-2'
$directory = '../NumaData/local/editorial-trial-2/paired'
dotnet $checks --editorial-compare "$root/archive.md" $directory --local qwen3.5:9b
```

An authorized hosted trial uses `--openrouter-usd <ceiling>` in place of the local option. For the hosted full trial the arguments are a manuscript path, the same trial directory and the same spending option. Keep both books and both commands in one directory so they share the cumulative allowance. The trial transport permits only the two configured text models, reserves a conservative amount before every request, caps prices and records reported usage. An unconfirmed charge blocks further requests. Never reset a trial by deleting or replacing its ledger.

The hosted test uses a separate writer and critic. It does not change the default models or billing for the reader or Studio. For normal import configuration see [the literary analysis model settings](import-quality.md).

## Planning both consequences

`--consequence-first` runs offline checks for the planner, both choices and the path that skips them. It includes a named witness, private memory, conflicting labels, invalid evidence, blocked returns, one-use actions and the Studio comparison.

For a focused live trial on an independent manuscript, supply the text alone, an external output folder and an installed local model.

```powershell
dotnet $checks --plan-trial '../NumaData/tests/Numa.Checks/Fixtures/consequence-first/reef.md' '../NumaData/local/consequence-first' qwen3.5:9b
```

The trial automatically discovers viewpoints. It then tests the planning step on the original character passages, compiles a temporary edition and runs the playtest. This isolates planning from a full import. No previous character study, answer key or hand-written decision is supplied. The trial accepts 2 to 36 short paragraphs. With `--exchange`, use the file procedure below with separate evaluators for planner, opening and jury requests. Only the planner and jury may see the later passage. Do not send an opening writer earlier replies, later actions or the rest of the manuscript.

## Rehearsing a decision

Use `--character-decisions` for the offline profile, planning, playtest, privacy and correction checks. To replay a completed import, supply the original manuscript, the matching import checkpoint directory containing its private report, a separate output directory and a local Ollama model.

```powershell
dotnet $checks --decision-rehearsal $manuscript $checkpoints $output $model
dotnet $checks --decision-exercise $exercise $output $model
```

The first command reconstructs the earlier trial from the validated checkpoints and checks that the original route, adaptation and development counts match. The local model only handles new decision proposals and their reviews. The second command uses a controlled JSON case containing `title`, `actor`, `opening`, `later` and two alternatives named `first` and `second`. Each alternative supplies a `label` and an `outcome`. Leave the later action for the writer to propose.

For an independent evaluator, use `--exchange` in the model position. The test writes private, content-addressed request files in the output directory. Return each writer's answer beside its request by replacing `.request.json` with `.reply.json`. Run the same command again to generate critic requests. Give these to a separate reviewer. Repeat until the report is complete. An unanswered request keeps the exercise pending. Responses go through the ordinary validation and replay checks. This file exchange is a development tool and never selects a model for a personal upload.
## Testing causal readings on unfamiliar manuscripts

Use a fresh output directory for each experiment. Run the independent assessment with the text alone, then supply a separately prepared key to the scoring command. The score counts each ordered paragraph pair once. It distinguishes omissions, disagreements, unsupported suggestions, conflicts, incomplete reviews and accepted false links.

```powershell
$root = '../NumaData/tests/Numa.Checks/Fixtures/independent-reading'
$out = '../NumaData/local/independent-reading/new-test'
dotnet $checks --causal-trial "$root/first-batch.md" $out 'qwen3.5:9b' --critic 'mistral:latest'
dotnet $checks --causal-score "$root/first-batch.md" '<result.json path>' "$root/first-batch.expected.json"
```

The version 1 key has arrays of `causes` and `unsupported` pairs. Each pair is a two-element array of earlier and later paragraph numbers, starting at 1 and excluding headings. The assessment never reads the key. It uses automatic cast discovery with an empty earlier literary review, and compiles the result in temporary storage. It does not publish an edition, supply hand-authored decisions, or run the entire commercial upload workflow.

For independent file-based readers, use `--exchange` in place of both model arguments. Give the forward and backward requests to different readers, each with only its own request. Run again for the independent challenge and any separate event or character review. Respond to each request in its matching `.reply.json` file. Repeat until the report is saved. To test approved pairs through the history writer, use `--causal-play <file> <output>` with the same exchange folder. A final `play.json` reports reached and verified interventions separately from the editorial findings. A missing intervention can be the right result when the actor lacks a credible way to prevent the later event.

## Comparing finished editions and model readings

Run `--edition-benchmark` for the six measures, missing denominators, actual reloads, missing choices, public catalogue selection, changed drafts and a source-grounded repair. Use external paths for reports and material.

```powershell
dotnet $checks --benchmark-trial $referenceEdition $otherEdition $resultsFolder
dotnet $checks --benchmark-trial $referenceEdition $manuscript $resultsFolder
dotnet $checks --novel-review $manuscript $resultsFolder --local $writerModel $criticModel
```

The first command compares two current edition directories. The second runs the deterministic compiler on a complete manuscript with no supplied cast. Treat its output as a source survey, before model enrichment. Neither writes or publishes another edition. The third runs two distinct installed local models. It scans the full text for roles and relationships, selects up to 36 passages for whole-book analysis and separately checks up to eight viewpoint comparisons. The literary pass begins with no previously supplied observations. It tests sampled interpretation and exact evidence, not the cost or completeness of a full production import. Each pairing and source has separate checkpoints.

## Testing editorial direction

Use the local file exchange to isolate the second reading from earlier literary analysis.

```powershell
dotnet $checks --direction-trial '../NumaData/tests/Numa.Checks/Fixtures/editorial-direction/bell.md' '../NumaData/local/editorial-direction'
```

Give each writer request to one reader and its subsequent critic request to an independent reader. Save each response in an adjacent `.reply.json` with the matching name. Repeat the command until no requests are pending. The private `direction.json` binds each finding to a one-based comparison number and both source citations. Inspect omissions, ambiguous readings and challenges as well as supported interpretations.

This short trial discovers role scenes without a supplied cast and begins with an empty literary review. It does not manufacture choices to make a repair possible. Run `--editorial-direction` for separate controlled checks of multi-choice comparisons, refused edits, exact replay in a finished edition, missing evidence, disclosure, cancellation, recovery and Book Studio.

## Testing whole-book relationships

Use the local file exchange to test the cast pass and a separate group interpretation on the same text.

```powershell
dotnet $checks --group-trial '../NumaData/tests/Numa.Checks/Fixtures/social-network/teams.md' '../NumaData/local/social-network'
```

Provide a response for each cast request, repeat the command to obtain the writer request and then repeat for an independent critic. Keep the matching replies beside the requests. The final `groups.json` contains the network counts, review priorities and approved evidence. A review of the groups can be declined while retaining the source and cast. This trial isolates the cast and group passes. An empty individual literary review leaves the personal coverage ratings incomplete.

Run `--whole-book-social` separately to test longer readings, changing reputation and time-bounded evidence, the treatment of ambiguous names, source integrity, directed links, filters and chapter-spanning consequences.

## Testing a social circle

Run the external manuscript comparison through the ambitions file exchange.

```powershell
$gate = '../NumaData/tests/Numa.Checks/Fixtures/social-circle'
$results = '../NumaData/local/social-circle'
dotnet $checks --ambition-trial "$gate/works.md" $results
dotnet $checks --ambition-trial "$gate/word.md" $results
```

In the first text the listener values generosity. In the second, a separate clause explains why she trusts this witness. Inspect the final critic's confidence quotation and the resulting `coverage.circle`. A declined link can still have a verified first encounter. An accepted link should show two readings, one report, one reputation change, one new alliance and two different later winners.

## Testing character development

Use the same file exchange as the ambitions trial, with a different results directory.

```powershell
$kitchen = '../NumaData/tests/Numa.Checks/Fixtures/character-development'
$results = '../NumaData/local/character-development'
dotnet $checks --ambition-trial "$kitchen/harbour.md" $results
dotnet $checks --ambition-trial "$kitchen/custom.md" $results
```

In the first text the cooks' custom appears after the focal sentence. In the revised text the same behaviour is visible at the time of the second encounter. Check the actual excerpts in the request. The critic must cite how the characters respond to both success and a setback. Reject a link if the visible material establishes only what they want to make.

On approval, inspect `coverage.development` in the result. Two readings begin with different gestures, skip the first optional investigation and wait at the second encounter. The ordinary engine decides, restores the reading and verifies the later evidence and action. Check the number of characters whose decisions changed and the distinct winners. A returned favour needs actual help in both directions. The four consequences across the two encounters count alternative readings.

## Testing character ambitions

Run `--character-ambitions` for controlled checks of import, play, reload and the private Studio review. For a manuscript trial, put the two workshop texts and private results outside the application tree.

```powershell
$workshop = '../NumaData/tests/Numa.Checks/Fixtures/practical-ambition'
$results = '../NumaData/local/practical-ambition'
dotnet $checks --ambition-trial "$workshop/studio.md" $results
dotnet $checks --ambition-trial "$workshop/priority.md" $results
```

Each run discovers the cast and participation from the text, starting with an empty literary review and no supplied aims or actions. Give the writer request to one reader and the subsequent critic request to a separate reader. Save each response as the adjacent `.reply.json` and repeat the command. Completed responses can be replayed offline. The trial compiles the book in a temporary directory, runs the edition playtest and writes a private `result.json` under the source hash. It publishes nothing.

Check whether the critic distinguishes considering a bid first from having first right to a machine. In the first story, declining the proposal preserves the existing reading. In the revised story, inspect `coverage` for both a verified contest and two distinct later consequences. Competition, alliance and withdrawal can each count the same encounter across different readings. This trial isolates the ambition stage. It cannot measure whole-book discovery rates or predict the decisions of a hosted model.

## Testing goals across chapters

Use a fresh external output directory with `--living-goal-trial`. The trial imports a manuscript, automatically identifies role scenes and speakers, and supplies the same bounded local excerpts to the initiative writer and critic that a new complete import would use. It starts with no hand-written actor list or goals. Its literary review starts empty so it isolates this stage. It never uses an external model service or publishes an edition.

```powershell
dotnet $checks --living-goal-trial '../NumaData/tests/Numa.Checks/Fixtures/living-goals/theatre.md' '../NumaData/local/living-goals'
```

Give each request to an independent editor with just the supplied instruction, input and schema. Save the matching `.reply.json` beside each request and repeat the command until no requests are pending. Read the resulting `result.json` separately from the original manuscript. The proposed questions and timings are editorial choices. The playtest counts describe actions actually reached by waiting and following the ordinary role route, including a save and reload. A plan that both asks and reports on separate playthroughs still counts as a single plan.

Use `--living-goals` for controlled checks of disclosure, competing commitments, deadlines, taking control, repeated encounters, invalid approval, receipt integrity, the private review page and retry behaviour.

## Finding causes the original readings missed

The discovery trial uses the same scoring format. For a new story use `--fresh`. Two independent readers start with the source excerpts. For a replay, supply the directory with the original local reading checkpoints. It must contain exactly one matching local model cache for that manuscript. The replay accepts a saved rejection and stops if either original reading is missing.

```powershell
$stories = '../NumaData/tests/Numa.Checks/Fixtures/independent-reading'
$earlier = '../NumaData/local/independent-reading/reviewed'
$out = '../NumaData/local/causal-discovery'
dotnet $checks --discovery-trial "$stories/weave.md" --fresh $out
dotnet $checks --discovery-play "$stories/weave.md" --fresh $out
dotnet $checks --discovery-play "$stories/first-batch.md" $earlier $out
dotnet $checks --discovery-assisted "$stories/first-batch.md" $earlier '../NumaData/local/assisted-reading' '../NumaData/local/causal-discovery-assisted'
```

All new assessments in these commands use file exchange. Give each assessor just its own request and keep the scoring key separate. Repeat the command after saving the matching replies. Use separate assessors for discovery, reverse tracing, rival explanations, viewpoint access, writing and approval. The assisted command also replays matching specialist replies without calling a hosted model. Previously saved replies can be reused when the entire request is identical.

Use `--causal-score` on the resulting `result.json` only after review. The optional `play.json` records how many interventions were proposed, reached and verified. Count verified endings separately from published endings and from editorial links. The temporary editions are removed. A new interpretation may explain a later event even when no action remains available to prevent it.

Run `--causal-discovery` for offline checks of independent confirmation, corrected attributions, missing character scenes, event-level intervention, protected material and replay. The full `--alternative-futures` group includes Studio rendering checks.

## Testing specialist review

Run `--adaptive-editorial` for offline checks. The provider test uses a simulated transport, including denied requests, a missing usage report and individual credit limits. The allowance tests exercise a concurrent first reservation, a restart, a tighter limit, cancellation and damaged state.

A mixed trial can replay the two local readings from a previous `--causal-trial` and ask an independent file-based reader for only the disputed work. The baseline directory must contain the same manuscript and installed model digests. The trial copies the original reading checkpoints into temporary storage. It never gives a reviewer the scoring key or previous scores. It may run follow-up checks with the local models.

```powershell
$root = '../NumaData/tests/Numa.Checks/Fixtures/independent-reading'
$baseline = '../NumaData/local/independent-reading/reviewed'
$assisted = '../NumaData/local/assisted-reading'
dotnet $checks --specialist-trial "$root/first-batch.md" $baseline $assisted 'qwen3.5:9b' 'mistral:latest'
dotnet $checks --specialist-future "$assisted/ending" 'mistral:latest'
```

Give each new request to an independent reader, save the matching `.reply.json` and repeat the same command until no requests are pending. A disputed pair can prompt a further check if a quotation cannot be found. The future trial uses the existing beacon fixture and redirects only an eligible revision to the file exchange. Its local critic must still approve the revision. The trials simulate USD 0.04 per specialist request and a USD 0.10 ceiling. Those numbers exercise accounting and are unrelated to any provider tariff.

Run `--causal-score` on the completed report and compare it with the original score on the same text. Count extra false links and lost valid links as well as recovered expectations. A supported editorial finding may still lack an eligible role scene or a credible opportunity for the character to act.

## Specialist readings

Run `--literary-specialists` and `--editorial-direction` for offline checks. They cover compact and eight-discipline reviews, first-person narration, attributed speech, requests for additional evidence, malformed replies, refusals, disagreement, restart, the Studio evidence display and changes to playable conversations and later choices. Separate the number of assignments from the number of reviewed findings. A private source comparison cannot be counted as an eligible conversation or a playable change.

```powershell
$source = '../NumaData/tests/Numa.Checks/Fixtures/specialist-readers/fresh.md'
dotnet $checks --reader-specialists $source '../NumaData/local/specialist-readers'
$novel = '../NumaData/Founding-Collection/06 - The War of the Worlds/manuscript.md'
dotnet $checks --specialist-novel $novel '../NumaData/local/novel-benchmark' --local 'mistral:latest' 'qwen3.5:9b' 'phi4-mini:latest'
```

In the file trial, give each group of requests to a separate reader. Start with `writer`, then `critic`, then `arbiter` if requested. Give the arbiter only the matching request files. Save each answer as the adjacent `.reply.json` and repeat the command until no requests remain. The resulting `readings.json` includes the private study, the number of response changes applied and measurements of both editions. A dispute can have an editorial resolution while the playable response stays the same.

The local novel trial requires three distinct installed model digests. It reuses matching whole-book and direction checkpoints and writes `specialists.json` separately. Both trials use automatic role discovery and isolate the specialist work from the other import stages. They simulate a USD 0.02 allowance at USD 0.01 per arbitration. Neither command requests a hosted model. The number of sampled passages and the number of eligible scene pairs are different coverage measures.

## Changed futures

Run `--alternative-futures` for offline checks of automatic preparation, character reactions, save recovery, event timing, protected returns, separate endings and the private Studio comparison.

The following trial isolates the writing and review of a future. It supplies a six-section story, a reviewed intervention and the evidence connecting an arrival to a later log entry. It does not measure whether an import can discover those connections unaided. Use an external directory for the private proposals and results.

```powershell
dotnet $checks --future-trial '../NumaData/local/future-trial' 'qwen3.5:9b'
dotnet $checks --future-trial '../NumaData/local/future-trial' --exchange
```

In exchange mode a writer answers the generated request in the adjacent `.reply.json`. Run the same command to obtain the critic request, have a separate reviewer answer, then run it once more. A completed trial writes `future.json`. Check `histories.futures` for verified outcomes. A missing future means the unchanged shorter history was kept. The top-level history count alone cannot show whether a proposed return worked.

