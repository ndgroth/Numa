# What limited the reader and the writer

13 December 2026

The original 2,100-response run used a local model to play the reader. The offline engine accepted 70 of 471 free requests. A stronger interpreter could help a live reading, but the interpreter never saw those requests. To separate language coverage from model performance, the follow-up used three different tests.

## Can the model identify the intended action?

The [synthetic workshop](../tests/Numa.Checks/Application/Intent/IntentCorpus.cs) has two closed boxes, a map and an open door to a courtyard. In each language, six requests name a single action. Six require abstention because of ambiguity, negation, an unavailable action or multiple steps. An invalid reply earns no credit, even when abstention was expected. Each model saw all 24 cases, including those a normal reading could resolve offline.

| Interpretation and writing setup | Correct action | Correct abstention | Total | Approved passages |
| --- | ---: | ---: | ---: | ---: |
| Phi-4 Mini, local | 9/12 | 7/12 | 16/24 | 0/8 |
| Qwen 3.5 9B, local | 9/12 | 12/12 | 21/24 | 1/8 |
| GPT-5.5, OpenRouter | 12/12 | 12/12 | 24/24 | 8/8 |
| GPT-6.2 Astra for reasoning and Claude Opus 4.6 for prose, OpenRouter | 12/12 | 12/12 | 24/24 | 7/8 |

The first three rows used [StoryWriter](../src/Numa.Application/Generation/StoryWriter.cs) with matching first-request text and schema fingerprints. Each used a single model for interpretation, writing and separate review calls. The comparison limited interpretation to 96 output tokens and prose and review to 320. Local generation used a fixed seed schedule. GPT-5.5 used reasoning effort `none`.

The last row exercised [Numa's OpenRouter client](../src/Numa.Providers.OpenRouter/Client/OpenRouterClient.cs) with the saved model IDs and effort settings. It used the same scenes, requests and expected outcomes with application message formatting, JSON object interpretation, structured prose and review, and the application's usual output limits. A test handler enforced price ceilings, disabled provider fallback and recorded costs. The live path uses the reasoning role for free-form interpretation. The separate menu selection role was outside this test.

Phi selected the wrong box once and chose an action in five cases requiring abstention. Qwen's three errors were missed French actions. A model's suggested match now requires confirmation, and eligibility is checked again when the reader accepts.

## What passed review?

Eight independent writing requests covered all four outcomes in each language. An approved passage had to pass local checks and a separate model verdict within the [repair limit](writing-quality.md). GPT-5.5 passed seven first drafts and one replacement. Opus passed seven first drafts with Astra as reviewer. Both attempts to describe examining the map in French failed Astra's outcome check. The prepared passage remained available.

A cross-check asked GPT-5.5 to review eight Phi first drafts and Phi to review eight GPT-5.5 first drafts. Neither accepted any. Seven of the eight reconstructed Phi review inputs matched the original fingerprints. One changed on regeneration. All eight GPT-5.5 inputs matched. Some Phi drafts changed concrete details or language. Phi also rejected drafts accepted by GPT-5.5. Both writing and review merit separate evaluation.

In two local story runs with the updated criteria, Phi fell back to prepared wording on all 20 accepted turns in the French fixture and all 12 in the English fixture. Earlier runs had used generated text on 11 of 20 and 3 of 14 accepted turns respectively. The readings were generated afresh and their paths differed. The stricter checks reduced acceptance in these runs. Approval counts alone cannot establish literary quality or prove that every rejection was justified.

## What changed offline?

[Resolution checks](../tests/Numa.Checks/Application/Intent/ResolutionChecks.cs) use the ordinary Studio path. Previously 4 of the 12 clear requests ran directly, 4 prompted for clarification and 4 were missed. Now 7 run directly and 5 resolve after confirmation. The other 12 never silently become a single guessed choice. For a clear sequence, only the first step runs and the reader decides whether to continue.

The earlier 471 requests were not retained verbatim. A fresh sample used 70 locally generated requests per edition. Both builds received identical wording, scene and menu for each of the 350 cases.

| Edition | Earlier direct matches | Updated direct matches |
| --- | ---: | ---: |
| Gold Rush 1.10.3 | 3 | 4 |
| L’île des verres | 19 | 21 |
| The Adventures of Tom Sawyer 1.3.0 | 11 | 13 |
| War and Peace 1.3.0 | 8 | 11 |
| Station at Dawn | 15 | 19 |
| **Total** | **56/350** | **68/350** |

All 56 earlier direct matches retained their outcomes. Requests for clarification went from 74 to 4, while refusals rose from 220 to 278. The updated resolver avoids offering an unrelated target merely because two actions share a word. This is a measure of direct coverage. The requests were unlabelled, and some were genuinely unsupported. The small bilingual fixture was used during development. A larger independent sample with human judgments is needed to estimate how often readers can accomplish valid goals and how often the reviewer wrongly rejects good writing.

## Cost and scope

OpenRouter reported US$0.130845 for the 42 GPT-5.5 comparison calls, US$0.043500 for eight cross-reviews and US$0.209394 for the 42 configured-client calls. The total was **US$0.383739 for 92 calls** against a US$2 ceiling. All paid inputs came from the synthetic English and French fixture. The five-edition replay stayed local. No saved model selections changed. The ordinary [local playtest commands](live-playtests.md) do not repeat the paid comparison.
