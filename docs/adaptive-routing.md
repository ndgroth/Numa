# Routing text requests

OpenRouter uses the preferred model and reasoning effort for each existing task. Optional routing can select configured variants of that same task. Speech, images and manuscript preparation keep their own settings. The reader never treats a model name in a manuscript or a prompt as a configuration value.

Set `Numa:Ai:Adaptive:Enabled` to `true` in the server configuration to use variants. Under `Numa:Ai:Adaptive:<Task>:<Tier>`, configure only the roles you want to vary. Tasks include `Reasoning`, `ActionSelection` and `Prose`. The tiers are `Fast` for small requests and `Deep` for complex requests. The task preference remains the default at intermediate complexity.

| Variant field | Meaning |
| --- | --- |
| `Model` | Provider model ID. Omit to use the preferred model. |
| `ReasoningEffort` | A setting the chosen model accepts. Omit to use the task preference. |
| `ExpectedMs` | Operator estimate of latency in milliseconds. |
| `InputPerMillion` | Input price in USD per million tokens. |
| `OutputPerMillion` | Output price in USD per million tokens. |

Optional `TargetMs` and `TargetUsd` belong directly under `Numa:Ai:Adaptive`. A variant must have estimates for each configured target and fit those targets. The input estimate uses request bytes with room for message framing. The output estimate uses the maximum requested tokens. These settings guide selection. Actual billing still uses the existing reservation limits and reported cost. If the variant is missing or fails a target, the preferred task setting stays in force.

A review of a draft, a new operation, a continuing commitment or a large context can use the deeper variant. A compact selection among six or fewer choices can use the fast variant. `numa.provider.routes` records task and tier. Keep model-specific estimates current using measured performance and reported cost. The [controlled router checks](../tests/Numa.Checks/Core/Actions/LawChecks.cs) use synthetic prices and make no external requests.

## Adult fiction

[Alternate model settings](../README.md#alternate-models-for-adult-fiction) are independent for prose, reasoning and action selection. The database columns default to null. Ordinary interactive writing tries the normal model first. Live sound direction also uses the action selection alternate when the primary declines a passage. Speech, sound effects and illustrations each have a separate alternate. Voice analysis and manuscript imports retain their own paths. Prepared menu selections and saved turns still work locally.

If a model declines a writing request, Numa can retry once with the configured alternate for that task. It recognises model-level `content_filter` and `refusal` completion reasons, explicit refusal fields and a limited set of English and French messages declining adult writing. A provider can also decline in unrecognised language. The [OpenRouter guide](https://openrouter.ai/blog/tutorials/llm-refusal-fallback/) describes the different response formats. A character declining an in-world request or a reviewer finding that an action is impossible does not cause a model switch. Explicit safety stops, service access restrictions and HTTP 403 responses stay terminal.

The second model receives the same instructions, visible context, response contract and token ceiling. Both attempts use the task price caps. Each attempt with a metered provider requires its own reservation under the same spending limit. The regular timeout and any active routing budget still apply. The model switch shares a single retry with the technical fallback described below. An alternate can refuse or be unavailable. No provider can guarantee acceptance.

The independent reviewer still evaluates generated prose. A refusal from the reviewer can use the separate reasoning alternate. A negative verdict remains a negative verdict. Failed composition falls back to the prepared text when available. An unresolved custom action can be declined without changing the saved reading. The model switch itself never creates a second story turn. A later prompt starts with the normal model again.

The route metric records `AdultFiction` and `model-refusal` without recording the submitted text. [Controlled tests](../tests/Numa.Checks/Providers/FictionRoutingChecks.cs) cover primary success, explicit refusals, French and English messages, credit settlement, a rejected alternate and a full preview decision with independent review.

## Optional prose expansion

Expansion is disabled by default. It requires an eligible passage, the reader’s explicit choice, a spending authorization and a separately enabled server route. Book Studio, manuscript analysis, personal imports, action selection and media generation cannot use the expansion route.

| Server setting | Required value |
|---|---|
| `Numa:Ai:Enabled` and `Numa:Ai:Expansion:Enabled` | Both true. Keep the OpenRouter API key in server secrets. |
| `Numa:Ai:Endpoint` | Unset or exactly `https://openrouter.ai/api/v1/chat/completions`. The reader text client disables redirects and cookies. |
| `Numa:Ai:StructuredWriting` | Enabled for both Prose and Reasoning. Each task can override the default via `Numa:Ai:Tasks:<Task>:StructuredWriting`. |
| Prose and Reasoning adult model settings | Two different concrete `publisher/model` IDs in the existing task rows. Each must differ from its own primary. Routing aliases, variant suffixes and image settings are ineligible. Only the adult reasoning effort applies. |

Use `pwsh -File scripts/Set-ModelTask.ps1 -List` to inspect the local task rows. `IStoryProvider.ExpansionReadyAsync` checks the server configuration and both task settings without sending a passage, querying a model or holding credits. It cannot confirm live model capabilities, availability, pricing or the reader’s remaining balance. A provider without explicit support declines this operation.

The Reasoning model first checks the approved passage. A positive assessment permits one Prose request. The Reasoning model then checks the proposed insertion. Numa pins the pair for the metered operation. Each stage permits a single dispatch, uses a strict JSON schema and requests the [OpenRouter routing controls](https://openrouter.ai/docs/guides/routing/provider-selection) `allow_fallbacks=false`, `require_parameters=true`, `data_collection="deny"` and `zdr=true`. These requests still send the approved visible excerpt to an external service. No ordinary writing model, automatic fallback or payment retry takes over.

Each dispatch uses the existing gate, timeout, active adaptive limits and reading and turn credit limits. The price ceilings in USD per million tokens are 5 for input and 25 for output on Prose, and 8 for input and 40 for output on Reasoning. The request fee ceiling is zero. Verified usage can incur a charge even if the answer is refused or rejected. Missing or excessive usage releases the hold without charging the reader. A change of model, incomplete completion, refusal, invalid payload or negative review leaves the original passage in place.

Run `dotnet run --project tests/Numa.Checks -- --expansion-routing` for [in-memory HTTP checks](../tests/Numa.Checks/Providers/ExpansionRoutingChecks.cs), including all three application stages, billing, privacy controls, cancellation and terminal failures. Run `--expansion-reader` to check the saved reading and replay. Neither group sends traffic to OpenRouter.

## Audio

The [audio model settings](../README.md#alternate-models-for-adult-fiction) take a model ID only. They leave the primary choices and enablement flags intact. They offer another rendering option for mature fiction. Provider policies still apply and any particular passage can be declined.

**Read aloud.** On a recognized model refusal, opt-in OpenRouter speech can retry the same spoken words once using the configured alternate and its own voice catalogue. Both attempts share the 25-second deadline. A successful alternate sticks to that speaker and language during playback. Stop and start again to use the preferred model. The short-lived selection contains no passage text. Youth voice profiles skip the adult alternate. A service error or second refusal leaves local Kokoro and installed voices available. Cloud speech can incur charges on replay. The browser never prefetches paid speech.

**Sound direction.** When live direction is available, a declined cue or texture request can use the action selection alternate. The same evidence checks, sound limits and local playback rules still apply. The model that identifies an audible event is separate from the model rendering the clip.

**Sound effects.** An enabled generator tries one primary and at most one alternate, sharing the 15-second deadline. In unmetered Studio, [Seed Audio 1.5](https://openrouter.ai/bytedance-seed/seed-audio-1-5/) can use the same OpenRouter API key even when there is no ElevenLabs key. The application requests a short isolated MP3 with a target duration and, where needed, a seamless loop. Duration and looping are instructions for this provider. The provider receives no speaker profile, scene text or cast list. An uploaded recording has priority. Generated clips retain their model and are reused by sound context and prompt revision. Cached or bundled clips remain available if generation fails.

Billing, permissions, service-wide safety stops and rate limits cannot trigger another paid request. An OpenRouter sound request requires unmetered service access and enabled effects. It cannot borrow a live text authorization. Studio can use local audio without enabling either service. The [speech checks](../tests/Numa.Checks/Media/Speech/OpenRouterSpeechChecks.cs), [effects checks](../tests/Numa.Checks/Media/Sound/SoundDiscoveryChecks.cs) and [browser checks](../tests/browser/reading_voices.mjs) use simulated cloud responses.

## Reader illustrations

The [reader image service](../src/Numa.Web/Services/Media/ReaderImages.cs) uses its existing OpenRouter connection and checks the saved illustration first. During generation, a model-level content refusal can request one illustrated alternative. The [image route](../src/Numa.Providers.OpenRouter/Images/OpenRouterImages.Reader.cs) recognizes explicit content-filter and refusal fields, including structured provider errors inside HTTP 400 or 422 responses. Authentication, billing, HTTP 403, rate limits, timeouts, missing data and corrupt downloads leave the current image in place. The authoring tools, covers and Studio imports do not use this route.

Both attempts share the reader's deadline. The alternate receives the same approved reference bytes, the same visible scene details and the same 2:3 aspect ratio, with an ink and color illustration style. The brief excludes minors and people of uncertain age. The reader skips the alternate for a child or teen viewpoint identified by the edition and for books rated below 18. The setting does not guarantee that any provider will accept a particular request.

The [local settings](../README.md#alternate-models-for-adult-fiction) select [Seedream 5.5](https://openrouter.ai/bytedance-seed/seedream-5-5) with provider-default quality. It supports PNG and image references. The alternate has an independent quality setting and never inherits the primary model's quality. A retry may incur a separate image charge. A successful replacement is saved under the original reading's image key so that revisiting it does not trigger a new attempt.

To disable this image retry alone, run `pwsh -File scripts/Set-ModelTask.ps1 -Task Image -Adult -Clear`. The [provider tests](../tests/Numa.Checks/Providers/ImageAlternateChecks.cs) use a synthetic scene and local HTTP responses. The [browser checks](../tests/browser/reading_image.py) cover failures, stale responses, decoding and object URL cleanup.

## Optional recovery on a second model

Each eligible task can name one `Fallback` model independently. It uses the same server endpoint, API key, visible input and token limit. No alternate is enabled by default. The following example illustrates the configuration shape with a placeholder model and synthetic values. Supply the actual model ID and its limits before enabling recovery.

```json
{
  "Numa": {
    "Ai": {
      "Adaptive": {
        "Enabled": true,
        "TargetMs": 8000,
        "TargetUsd": 0.04,
        "Prose": {
          "Fallback": {
            "Model": "example/alternate",
            "ReasoningEffort": "low",
            "PrimaryMs": 4500,
            "ExpectedMs": 2000,
            "InputPerMillion": 1,
            "OutputPerMillion": 5
          }
        }
      }
    }
  }
}
```

Recovery requires both overall targets, an explicit alternate model distinct from the chosen first model, both price ceilings and a positive expected latency. The combined worst-case cost must fit `TargetUsd`. Each estimate uses the UTF-8 input including instructions, 1,024 units of framing allowance and the maximum output length. The first request uses the existing task price ceilings. When a recovery route is active both attempts send maximum price limits with zero fixed request fee. An alternate cannot exceed the task's normal price ceilings. Ineligible routes leave the ordinary single-model path in place.

Time spent selecting models counts against the overall deadline, which cannot exceed the existing provider timeout. The first model receives up to `PrimaryMs`, or up to half the overall deadline while reserving the expected time for the alternate. The alternate can start only after the first attempt finishes and enough time remains. A timeout, connection failure, HTTP 408, 429 or server error can trigger it. A missing choice, malformed JSON, duplicate property or non-object message can also trigger it. Domain-specific content checks still run in the calling story service.

The technical fallback does not handle model refusals. Caller cancellation, authentication or payment errors, denied authorization and unverifiable credit usage never trigger another model. The existing provider gate retains its bounded handling of temporary payment reservations. With reader credits, each attempt must obtain a separate reservation under the same owner, operation ID and cumulative spending limit. Verified usage is settled even if a model returned unusable prose. A second reservation can be refused, and unknown usage never becomes a charge. An interrupted HTTP exchange cannot prove that the external provider stopped processing the first request.

The route counter records `Fallback` with a reason of `provider`, `latency` or `invalid`. Request, retry, token and reported-cost counters include both attempts. The [offline fallback checks](../tests/Numa.Checks/Providers/AdaptiveRoutingChecks.cs) exercise these cases with a controlled HTTP handler and credit ledger.
