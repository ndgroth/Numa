# Live reader and story tests

These are explicit local tests. The ordinary import playtest and stress commands stay offline. Live commands contact the [managed llama.cpp router](model-manager.md) on loopback port 18180 by default. They check the named model against locally installed models and disable proxies and redirects. A run uses local CPU or GPU resources and sends no text to a paid provider.

From the Numa directory, choose a new JSON filename for each run. These examples assume `phi4-mini` is registered locally and use the current Nika publication and an independent fixture. Substitute an available edition directory when necessary.

```powershell
pwsh -File scripts/Numa-Models.ps1 Start
dotnet run -c Release --project src/Numa.Author -- live ../NumaData/Books/Book00Nika/Publication phi4-mini 100 ../NumaData/local/playtests/reader-example.json
dotnet run -c Release --project src/Numa.Author -- live-story ../NumaData/tests/playtest-editions/ile phi4-mini 24 ../NumaData/local/playtests/writer-example.json
```

## What each run measures

- **live** asks a real model to play the viewpoint, using the visible text and listed options. Most turns request a numbered selection. Every fifth response, and some single-choice turns, request a short free-form action. The ordinary offline resolver decides what can happen. Scripted transitions with only one legal choice are counted separately.
- **live-story** also supplies a local model for interpretation, composition and review. It uses the same writer and Studio navigation path as the application. Short, structured output is requested from the model. The same local model handles drafting and review in separate requests, so their errors may be correlated. The engine can keep a prepared outcome if the text is unsuitable.
- A rejection or request for clarification must leave the saved reading unchanged. The runner checks the turn counter, clock, parent snapshot and menu size. It periodically serializes and reloads the reading.
- A report records the edition and model digests, response counts, statuses, token totals, elapsed time and saved-result fingerprints. It excludes the manuscript, prompts, model output and private event notes. Use the existing offline replay command for deterministic stored paths. Model responses may vary on subsequent runs.

## Reading the counts

The `results` field groups responses by input type and status. For free requests, `requestOutcomes` distinguishes a resolved action, dialogue, observation, sequence step or new scene. A request needing confirmation leaves the current reading untouched. The test runner does not choose an answer on the reader's behalf.

| Outcome | Meaning |
| --- | --- |
| `needs-confirmation` | At least one choice needs an explicit decision. |
| `no-offline-match` | The offline path found no match. |
| `no-verified-outcome` | Live interpretation was enabled and no outcome could be verified. |
| `refused` | Another rule prevented the action. |

For `live-story`, `writing.final` counts the last decision for each invocation of the writer. `writing.repairs` counts reasons for requesting another draft and `writing.recovered` counts approved replacements. Some actions bypass the writer entirely. See [reviewing live narration](writing-quality.md) for individual reasons. The local grammar limits passage and quote fields to 900 characters to keep schema generation bounded. The application still checks the full writing contract.

The [bilingual fixture](../tests/Numa.Checks/Application/Intent/IntentCorpus.cs) and [resolution checks](../tests/Numa.Checks/Application/Intent/ResolutionChecks.cs) run offline with the normal checks. They separate clear actions from requests that cannot safely select a single outcome. [The December comparison](model-comparison.md) includes separately authorized OpenRouter calls on those synthetic scenes. Neither CLI command uses that service.

[Input diagnostics and the long autonomous trial](decision-planning.md) describe the aggregate `inputReview` findings and an independent, explicitly budgeted synthetic campaign. The local commands above remain on the loopback service.

## Limits

Choose 1 to 10,000 model decisions. The runner allows up to 384 turns per reading, a 90-minute session and a 60-second timeout per HTTP request. The input and output token budget is checked between decisions, using an allowance of 1,850 tokens per requested decision or 12,288 with story generation. Story generation allows up to four calls per requested decision across the run, capped at 1,200 calls. Exhausting the writer budget leaves the deterministic path available. A high malformed-response rate or repeated refusal ends the run or starts another reading.

The metric `generated` counts accepted turns whose displayed moment has an AI source. An accepted menu selection alone is not proof of good prose. A rejected free-form action can be genuinely impossible, ambiguous or outside the current resolver's vocabulary. The report cannot infer which explanation applies without further examination.
