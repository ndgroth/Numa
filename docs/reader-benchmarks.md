# Live stories, narration and independent ratings

The [pilot](../tests/Numa.Checks/Playtests/Pilot/StoryPilot.cs) contains two original short stories, one in English and one in French. It never accepts a manuscript, library entry, user prompt or custom service address. Each reading takes twelve decisions and reloads at turns 4, 8 and 12. The intended menu position alternates. The pilot measures interpretation separately and commits the scripted intention, simulating a reader confirming it. A missed prediction cannot reroute the remaining test.

## Run locally

Use a fresh output directory for each run. Build Release x64 first. The default checks never dispatch a paid request. The offline pilot uses the reader's deterministic handling for the proposed command and stores the prepared outcome after each scripted selection.

```powershell
$checks = "tests/Numa.Checks/bin/Release/net11.0/Numa.Checks.dll"
dotnet $checks --story-pilot ../NumaData/local/playtests/offline-example --offline
```

## Explicit paid test

The following command spends money using the local development key. The amount is the ceiling in US dollars for this new run. Only use it when the run is authorized. It checks the three task preferences against the measured models. It uses GPT-6.2 Astra at medium effort for free-form interpretation and review, Claude Opus 4.6 at low effort for prose and Gemini 2.5 Flash TTS for speech.

```powershell
dotnet $checks --story-pilot ../NumaData/local/playtests/live-example --openrouter-usd 1.61
```

[The transport](../tests/Numa.Checks/Playtests/Pilot/PilotTransport.cs) permits only the fixed routes and models. For text it reserves conservatively using payload bytes, framing and the full output allowance. It limits provider routing prices and requires reported cost. Each voice line reserves US$0.35 against the tested model's maximum output before dispatch. Recheck the [speech model price](https://openrouter.ai/google/gemini-2.5-flash-tts) and output limit before reusing this test after a provider change. A reservation is an internal spending guard. Some speech charges are available only later via [generation metadata](https://openrouter.ai/docs/api/api-reference/generations/get-generation). Unknown charges stay reserved. Receipts stay local.

If both routes finished and a voice charge is pending, the first command below rechecks prior generation IDs and can synthesize any of the four lines that were never dispatched. Give it the same report directory and original ceiling. It does not replay the stories or previously dispatched audio. The second command reads local receipts only.

```powershell
dotnet $checks --finish-pilot-voices ../NumaData/local/playtests/live-example --openrouter-usd 1.61
dotnet $checks --pilot-budget ../NumaData/local/playtests/live-example
```

### 13 December development baseline

The two routes reached both intended endings. Interpretation matched all 24 clear requests. The first draft passed for 17 actions. One replacement passed and six actions retained prepared wording. Three terminal failures were outcome mismatches, two copied the prepared passage and one failed the voice check. The English route retained ten generated passages and the French route eight. Neither supplied enough comparable text for a sustained style window. [Long reading checks](long-run-evaluation.md) exercise drift on deliberately varied samples.

| Metric | Observed | Investigate above |
| --- | ---: | ---: |
| Mean US$ per confirmed text turn | 0.0208735 | 0.03 |
| 95th percentile US$ per text turn | 0.039211 | 0.05 |
| 50th percentile elapsed time | 6.183 s | 8 s |
| 95th percentile elapsed time | 16.733 s | 20 s |
| Projected US$ for 100 similar text turns | 2.08735 | 3.00 |
| Slowest of four cloud speech lines | 2.777 s | 5 s |
| Highest US$ for a sample voice line | 0.0008345 | 0.002 |

These initial regression thresholds allow headroom above the observed values. They use nearest-rank percentiles. Text measurements cover interpretation, committing the selected action, composition, checks and any repair. Speech timing measures dispatch to receipt of the audio bytes. Text calls cost US$0.500964 and four voice calls cost US$0.0028665. Total reported usage was US$0.5038305. Production settings, reader credit prices and routing were unchanged. Longer scenes, dialogue, menu generation, model outages, network and database contention can all change these results. See [storage measurements](storage-benchmark.md).

## Independent review

Prepare a review pack from a completed synthetic run. Keep the key and generation records with the coordinator. Distribute only the HTML corresponding to each reviewer's language. The forms work locally, save progress when browser storage is available and send no data to a service. A reviewer first commits their action interpretation and then rates the passage against the context and required event.

```powershell
dotnet $checks --rating-pack ../NumaData/local/playtests/live-example ../NumaData/local/playtests/review-example
dotnet $checks --score-ratings ../NumaData/local/playtests/review-example response-a.json response-b.json
```

Each language contains twelve story decisions, six abstention controls and two intentionally contradictory passages. Both the item order and option positions are shuffled. The form hides the proposed choice and origin. Ratings run from one to five for factual fidelity, voice and naturalness. The coordinator should recruit at least two people per language to work independently, with separate browser profiles. A browser identifier prevents duplicate submissions in a pack. It cannot establish that two people are independent.

The scorer validates language, pack, identifiers, item coverage and scales. It reports agreement with the intended choice, agreement with model proposals, unanimity and mean ratings by source. Controls help spot misunderstood instructions and remain separate from model outcomes. Inspect disagreements and poor ratings before changing the resolver or reviewer. The [browser checks](../tests/browser/independent_ratings.py) use disposable automated submissions. No human ratings were collected in the development run.
