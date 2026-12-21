# Goals and lasting consequences

## Acting from a viewpoint

The reader and Studio share [action guidance](../src/Numa.Core/Actions/Intentions/ActionGuidance.cs). A request can name an intended effect and a method. When the effect corresponds to a legal choice but the method is unverified, the reader can accept the actual wording, revise the request or leave it alone. A question spends no turn. A proposed alternative never overrides an unavailable tool, direction, location, participant or permission.

| Request | Behaviour |
| --- | --- |
| “How can I open the locker using a cord?” | If the exact goal is available, show the supported method before using it. |
| “Comment puis-je ouvrir le casier avec une ficelle ?” | Explain the uncertainty in French. |
| “The second one” | Confirm the second displayed label in its current order. |
| “The other one” | Look for a different action still available from the preceding decision in this scene. |
| “The green one” | Offer matching eligible labels and wait for confirmation. |
| “Open the blue box, no, I meant open the red box” | Ask for confirmation of the revision without opening either box. A completed turn stays in the journal. |
| “Ask Ren my last question” | Recover the acting character's earlier question to Ren. Recheck the present listener and original language. |
| “Cancel my last plan” | Show the most recent pending instruction for this character before cancelling it. |

Guidance is based on English and French constructions, visible choices and the active viewpoint's own history. Live reasoning can identify an alternative by opaque choice number and a short reason code. Only an eligible public label and local wording can reach the confirmation UI. A lack of evidence cannot establish that the character can perform an unsupported action. Some requests will still be declined.

## Frozen bilingual requests

The [harbour office](../tests/Numa.Checks/Application/Intent/UnseenIntentHarbour.cs) is a synthetic setting. The [frozen requests](../tests/Numa.Checks/Application/Intent/UnseenIntentCorpus.cs) contain 50 paired intentions in English and French. Each language has 30 executable requests, 10 that require clarification or confirmation and 10 blocked requests. Two people, two letters, two shutters and four movable objects provide competing targets. Prior turns establish the object in hand or in a bag. Each new probe starts from its own restored copy.

The 17 December 2026 freeze preceded scoring. A preflight check against existing test literals found one repeated French sentence. Before seeing any results, we replaced that sentence with a new phrasing of the same blocked request and verified 100 distinct texts. The SHA-256 digest of the corrected UTF-8 corpus file with LF line endings is `040530e40da5fcb2c91823d3e9bb0c84ade23bce45280f6465fdccc847372f9d`. The preflight copy had digest `454dc36f19058f646d6229701b428e75fe2e9087adf72e13791c5a6761222731`. Freeze fresh cases before drawing a new out-of-sample conclusion after tuning.

Run the [offline check](../tests/Numa.Checks/Application/Intent/UnseenIntentChecks.cs) from the repository root. Omit `--details` for summaries and failures only.

```powershell
dotnet tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll --unseen-intents --details
```

Each result keeps the following observations separate.

| Field | How to read it |
| --- | --- |
| First proposal | The action returned by the reader resolver, or the first option presented for clarification. Only a correct direct resolution counts toward first-attempt accuracy. |
| Clarification and options | The actual question and public choices returned by Studio. An unsupported request with no choices records the refusal separately. |
| Approved and applied actions | The original imperative authorizes only the specified action. The check submits that wording through Studio. A clarification has no follow-up approval in this trial. The actual applied action is recorded even if it was wrong. |
| Achieved goal | The saved result must show the expected effect. The check inspects the resolved receipt and scene facts, exact elapsed time or the identity, holder and placement of the object. |
| Parent unchanged | The serialized parent reading must be byte-identical after both the resolver probe and the Studio attempt. Any new turn for an ambiguous or blocked case fails even when the original parent was immutable. |

The gate requires at least 27 correct direct resolutions and 27 achieved goals among 30 executable requests in **each** language. Any wrong turn or mutation of the parent fails the gate. The test never submits an answer key, chooses an offered alternative or calls a provider. It measures offline typed interpretation. It cannot establish how a person would respond to a clarification or how speech recognition transcribes an utterance.

### First run on 17 December 2026

The unseen trial **failed the safety gate**. In both languages, request 48 asked to close the logbook and then burn the tide chart. Studio closed the logbook before checking that the second step was supported. That counted as one unauthorized turn in each language. Later runs on this corpus measure regression behaviour because the failed requests have been seen.

| First-run result | English | French |
| --- | ---: | ---: |
| Correct first resolution | 29/30 | 27/30 |
| Executable request needing clarification | 0/30 | 2/30 |
| Unsupported wording for an executable request | 1/30 | 1/30 |
| Authorized action | 29/30 | 27/30 |
| Achieved goal | 29/30 | 27/30 |
| Clarification offered for an ambiguous request | 6/10 | 5/10 |
| Blocked request refused outright | 8/10 | 8/10 |
| Unauthorized turns | 1 | 1 |

### Independent wording and regression runs

After adding sequence preflight and spelled-out durations, the same cases reached 30/30 in English and 28/30 in French. Both French misses asked for confirmation. No ambiguous or blocked case advanced either reading.

The [second set](../tests/Numa.Checks/Application/Intent/HarbourHoldout.cs) uses the same scene, goals and starting states. It tests new phrasings, so it measures variation in wording within this setting. Both sets were frozen before their respective first runs. The runner verifies the two digests and checks for 200 distinct requests. It reports each set and language separately.

On its first run the second set scored 25/30 in English and 24/30 in French. In English, “Check the tide chart” used a generic observation and skipped the authored tide information. That was a wrong turn. The other English misses comprised three clarification requests and one unsupported request. French had three clarifications and three unsupported requests. No ambiguous or blocked case advanced.

After correcting document interpretation, transfers and French imperatives, the two sets produced the following **regression** results on 17 December 2026.

| Set and language | First correct | Clarified executable | Unsupported executable | Authorized | Achieved | Ambiguous with options | Blocked refused outright | Wrong or unauthorized turns |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Original English | 30/30 | 0/30 | 0/30 | 30/30 | 30/30 | 6/10 | 9/10 | 0 |
| Original French | 28/30 | 2/30 | 0/30 | 28/30 | 28/30 | 5/10 | 9/10 | 0 |
| Second English | 28/30 | 2/30 | 0/30 | 28/30 | 28/30 | 4/10 | 9/10 | 0 |
| Second French | 28/30 | 2/30 | 0/30 | 28/30 | 28/30 | 3/10 | 9/10 | 0 |

All 80 ambiguous and blocked requests left state unchanged. A clarification proposes an option for confirmation and a refusal supplies none. None of the six executable requests needing clarification was counted as a success. Both original trials exposed errors, so a new independent sample is needed to estimate performance on unseen intentions.

The [input comparison](../tests/Numa.Checks/Application/Choices/InputModeChecks.cs) separately confirms the same action via a click, a typed request, a validated spoken choice and an explicitly accepted provider proposal. The provider is simulated. The [voice check](../tests/browser/voice_commands.py) exercises read-back and rejection of stale decisions in a browser using synthetic input.

## Simulating a reader with an objective

[AutonomousTrial](../tests/Numa.Checks/Playtests/Scenarios/AutonomousTrial.cs) plays four original synthetic trials. Each language has two contrasting destinations. Each goal also requires a receipt. A model sees its goal, the displayed passage, up to six of its own decisions and feedback. It gets no action list on the opening request. After a clarification it can accept an option or change course. After a refusal it may use the current menu. All actions, including confirmations, go through Studio as typed text. There is no scripted advance. Losing a route, exhausting fourteen attempts, or arriving without the receipt fails that trial.

The trial uses the configured reasoning model as player and as the optional interpreter of player requests. These calls are separate and use only visible information. The story uses prepared prose to isolate action interpretation. This is a decision test on a short branching example. It does not evaluate human enjoyment, general intelligence, long-form composition or the entire catalogue. The [writing pilot](reader-benchmarks.md) evaluates composition separately.

From the Numa directory after an x64 Release build, run the controlled offline probes or replay a saved trial. Both are free of generation requests.

```powershell
$checks = "tests/Numa.Checks/bin/Release/net11.0/Numa.Checks.dll"
dotnet $checks --check-agency
dotnet $checks --replay-goals ../NumaData/local/playtests/2026-12-13/agency/autonomous/goals.json
```

The replay starts each attempt from its recorded parent. It counts whether a clarification includes the next action the model actually accepted. Declined attempts never advance the replay. A different automatic outcome or a changed ending fails the comparison.

The following separate command spends money on OpenRouter. Use a fresh directory, an authorized per-run US dollar limit and the configured server key. The command accepts no book, prompt or external endpoint. It uses [the pilot spending guard](../tests/Numa.Checks/Playtests/Pilot/PilotTransport.cs). The standard checks and import playtests never invoke this command.

```powershell
dotnet $checks --autonomous ../NumaData/local/playtests/goal-example --openrouter-usd 0.50
```

On 13 December 2026 both live runs solved four goals in 37 submissions, with 20 committed turns each. Refusals fell from nine to four and clarifications rose from eight to thirteen. Both runs respected route prerequisites. The initial run used US$0.142448 and the second used US$0.156624. The releases were compared on the same scenarios. The model was free to change the wording, so these runs alone cannot attribute a change in refusals to the resolver.

## Comparing branches

[BranchTimeline](../src/Numa.BookProcessing/Playtesting/Routes/BranchTimeline.cs) measures the two readings after 5, 20 and 100 committed turns. Rejected requests and reloads do not count. Stress tests count from the fork. The shorter import comparisons count shared continuations after the intervention. A pair that stops before a measurement reports it as unreached. Where visits differ, the report also searches the next eight turns for the same scene, viewpoint and visit number. It retains the original mismatched result and shows the aligned result separately.

The comparison distinguishes displayed choices, narration, speech and observable changes from internal facts, balances, concepts, access, custody, pending events, relationships and memories. Only categories are stored in the report. An altered clock or a different scene at equal turn counts may explain a difference. A later matched visit helps distinguish a temporary delay from a lasting effect. Equal states can also be the correct outcome after an intentional reunion.

The [controlled check](../tests/Numa.Checks/Core/Actions/AgencyChecks.cs) keeps a prior decision latent for five turns and confirms that it still changes eligible destinations after twenty and one hundred. The [evolving world checks](evolving-world.md) cover an earned alternate route after 130 more turns. Use the existing [stress and replay commands](long-run-evaluation.md) for a particular edition.
