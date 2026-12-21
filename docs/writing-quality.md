# Reviewing live narration

The reader and Studio resolve an action before requesting new prose. The edition retains the action, its consequences and the next scene. Live narration may change the wording of that immediate result. If no candidate passes, the reader gets the prepared wording. Reloading a saved turn reuses its journal text.

## Choosing how a reading is written

Sign in and open **AI** in the reader toolbar. The [generation setting](../src/Numa.Application/Reading/ReadingGeneration.cs) belongs to this reading. New readings and earlier saves start in **Authored**. Changing the setting leaves the current page and earlier journal entries intact.

| Mode | When the reader asks for live writing |
| --- | --- |
| **Authored** | No automatic requests. You can still review and send a single paid prompt. |
| **Hybrid** | An original request can prompt a character reply or a side scene. A request that matches a prepared action keeps the edition's wording. |
| **Fully dynamic** | Includes Hybrid's interactions. Selecting an eligible suggestion or typing its equivalent can also request fresh wording for the resolved action, including in an edition with a voice profile. |

Enabling either automatic mode authorizes spending up to the limits you set for each turn and the reading. Writing and review both count. A rejected draft can still cost credits. If the limit prevents a review, the reader discards the draft and uses a local response when available. Choose **Authored** to stop automatic spending.

**Narrative freedom** controls which events may happen. **Faithful** keeps prepared routes and blocks automatic generation. **Guided** allows side scenes. **Free** also allows independent branches. Selecting Fully dynamic leaves those rules in place.

## What can change

| Passage | What the writer may supply | What stays fixed |
| --- | --- | --- |
| Manuscript, faithful reading or source intervention | No live rewrite | Published paragraphs and authored insertions |
| Eligible prepared action in Fully dynamic | A new phrasing of the resolved event | Actor, facts, timing, quantities, quotations, speakers and destination |
| Single paid prompt matching an action | A new phrasing when eligible in an edition without a voice profile | Reviewed wording in voice editions and every resolved consequence |
| An existing open dialogue turn | One audible reply from the eligible listener | Reader's words, addressee, shared knowledge and physical state |
| A local side scene | A short opening and bounded follow-ups | The main story, its objects and the point of return |
| Return to a linked passage | No live rewrite | The matching published excerpt, without replaying the preceding action |

The [eligibility check](../src/Numa.Application/Generation/StoryWriter.Composition.cs) also protects prepared reactions, timed changes, inspections, messages, documents and transfers. Chapter navigation, changing viewpoint and replaying saved choices in a side scene require no new prose. When a selected action leads to a [linked chapter](../src/Numa.Application/Passages/CharacterReading.cs), the reader places its original excerpt after the reviewed outcome and adjusts the offset for the new paragraph length.

A provider never decides whether its own passage is eligible. Opening a side scene from a character's linked passage uses the character's visible evidence. On return, [ReaderDetours](../src/Numa.Application/Actions/ReaderDetours.cs) verifies the linked scene and source offset before restoring the excerpt.

## What goes to the models

[StoryWriter](../src/Numa.Application/Generation/StoryWriter.Composition.cs) freezes the acting viewpoint's visible evidence once. It includes the current passage, the previous text the viewpoint can see, relevant conditions, the resolved result, public style guidance, local rhythm and eligible speakers. The raw prompt, another character's private reaction and the next scene's prose stay outside the composition request. The reviewer receives the identical resolution plus the proposed prose, local checks and any speech assignments.

The resolution distinguishes a local action from a departure and identifies the original quotations in order. A departure stops before arrival. The style fields describe technique and omit wording templates for other events. Dialogue uses the speaker's audible idiom, the words just spoken and shared evidence. The listener receives measurements of the prose without the viewpoint's private running narration. A side scene uses the current visible text, including on a later continuation.

The writer is asked for fresh sentence structure, the source language and voice, and a precise account of the same consequence. A brief action may need only one sentence. Copying a prepared result verbatim, adjusting only punctuation or case, or recycling earlier narration cannot earn a generated passage. An intentional recurring term or exact quotation can remain. A question or a quoted inscription can reach review without being treated as an actual transfer or a new conversation.

The engine checks disclosure, physical conditions, custody, placement, speaker assignment, quoted wording and repetition before requesting a separate review. The reviewer must explicitly approve the outcome, continuity and disclosure. Every format also requires separate positive judgments for voice, dialogue, emotion and specificity. An ordinary neutral action can satisfy the emotional criterion without a new reaction. The reviewer checks explicit negatives and the means of acting while allowing equivalent phrasing. A recurring objective or name alone cannot disqualify an otherwise different paragraph. A change of register is evidence for review. It can be deliberate.

| Edition | Maximum draft requests | Maximum reviews |
| --- | ---: | ---: |
| Any eligible edition | 2 | 2 |

These are per eligible action. A draft can request up to 1,800 output tokens and a verdict up to 350. A candidate may contain up to 2,400 UTF-16 units and 32 validated speech assignments. A local rejection needs no review call. An eligible repair uses only the original evidence and a short correction selected by the engine. A rejected candidate never becomes context for its replacement. A second draft must pass its own review. A disclosure failure, missing response or invalid verdict ends the writing attempt immediately. The provider's separately configured [bounded routing](adaptive-routing.md) and credit limits still apply.

The composition limits above apply to rewriting a resolved action. Dialogue and side scenes keep their own request limits. A provider timeout during writing or review counts as a missing response. Caller cancellation still propagates. The journal stores the exact accepted text or prepared fallback alongside the resolved turn. Restoring it requires no provider call or new charge.

Before review, [PassageSafety](../src/Numa.Core/Reading/Viewpoints/PassageSafety.cs) checks for undisclosed phrases from character profiles using an index built when the edition is validated. It compares normalized phrases of at least three words. The check allows an actor's own available traits and wording already established in the passage or outcome. The writer also compares each quoted span and its resolved speaker even when the draft omits speech metadata. After review, a changed sequence of numeric values, including clock readings, fails the outcome check even with a positive verdict. Paraphrases, implied knowledge, timing expressed in words and changes of tone still require independent judgment.

## Narrative context and selective repair

[The narration plan](../src/Numa.Application/Generation/NarrationPlan.cs) estimates the size of the event from the approved outcome, visible discoveries, route changes and local pace. Brief actions have smaller output allowances. Longer outcomes and attributed speech retain headroom. The reader prepares structural measurements for up to two likely choices locally. No speculative text request is sent.

New voice analyses can separate humour, suspense, intimacy, description and dialogue in the reviewed technique guidance. Existing books use available local evidence. Cues help choose a mode. The comparison uses the current visible sample and up to six distinct, uncut authored outcomes from that viewpoint's last 64 turns. Only aggregate measurements of the extra samples reach the model. A mode cannot establish a new event, mood or motive.

When a complete reviewed draft fails the outcome check and exactly one corresponding sentence differs in digits or an explicit negative, the repair can request just that sentence. This is limited to aligned passages of two to eight sentences without quoted speech. The writer receives a sentence number and reason with the original evidence. The application assembles the revision locally and repeats safety, wording and full literary review. An invalid replacement or unchanged rejected outcome immediately preserves the prepared result. A verbatim or cosmetic copy of a brief result of up to three words also ends the attempt without another call.

## Provider compatibility

[WritingContract.Schema](../src/Numa.Application/Generation/WritingContract.cs) supplies the JSON shape for each request. By default the OpenRouter client sends strict JSON Schema for these two operations. Other requests keep their existing formats. Schema-based generation constrains object fields, arrays and primitive types. The application enforces length and collection bounds independently. This avoids relying on grammar engines that cannot compile large length constraints.

Use the following server settings when a chosen model supports only JSON objects.

| Setting | Scope |
| --- | --- |
| `Numa:Ai:StructuredWriting` | Default for composition and review, enabled unless set to `false` |
| `Numa:Ai:Tasks:Prose:StructuredWriting` | Override for the writer |
| `Numa:Ai:Tasks:Reasoning:StructuredWriting` | Override for its reviewer |

Set the relevant option to `false` to request a JSON object and retain every local check. A rejected schema does not automatically resubmit a paid request. The [local playtest](live-playtests.md) can apply narrower grammar limits for its own model.

## Reading the diagnostics

The `Numa.Story` meter emits `numa.writing.decisions` with `attempt`, `stage`, `reason` and `final` tags. The same records can be collected through `new StoryWriter(provider, diagnostics: events.Add)`. They contain no prompts, excerpts, model output, actor IDs or user identifiers.

| Stage | Reasons |
| --- | --- |
| `eligibility` | `disabled`, `unavailable`, `prepared`, `scheduled-change`, `long-receipt` |
| `compose` | `no-response`, `invalid-shape`, `invalid-text`, `verbatim`, `cosmetic`, `invalid-replacement`, `unchanged-repair`, `repetition`, `speech`, `condition`, `placement`, `custody`, `disclosure` |
| `review` | `no-response`, `invalid-verdict`, `disclosure`, `outcome`, `continuity`, `voice`, `dialogue`, `emotion`, `specificity` |
| `accepted` | `approved` |

An ordinary completed invocation has one terminal record. A non-final record identifies the reason for a repair. An acceptance on attempt two counts as a recovery. Attempt zero means generation never started. Some reading paths bypass the writer entirely, including exact source interventions and faithful reading. They are outside the writer's denominator. A missing provider response can include an unavailable service or JSON that the adapter could not decode. Check provider request and retry metrics before assigning a cause.

Compare terminal acceptances and repair recoveries alongside actual requests, latency and independent samples of the prose. An increase in generated text alone cannot establish that it reads well. The [controlled checks](../tests/Numa.Checks/Application/Narration/WritingQualityChecks.cs) use synthetic passages and an in-memory HTTP handler. They test the production protocol without requiring credentials or contacting a model.

The [recovery checks](../tests/Numa.Checks/Application/Narration/NarrativeRecoveryChecks.cs) exercise two different speakers, an invented confession, a leaked motive, timeouts, an inappropriate register and a return to a linked chapter. A simulated balance and provider verify the request budget and replay behavior offline. These fixtures test enforcement. Assessing literary quality still requires reading the prose in context.

## Verifying generation modes

From the repository root, run the focused checks with the latest numbered *Gold Rush* package in the development library.

```powershell
dotnet run --project tests/Numa.Checks -- --generation
```

The [dynamic prose checks](../tests/Numa.Checks/Application/Narration/DynamicProseChecks.cs) use a controlled writer and reviewer. They compare selecting and typing a decision in a separate harbour story, reject a draft and verify the fallback. In *Gold Rush* they follow a choice by Max through a linked chapter and check that its later consequence remains available. Karla's fixed dialogue and ordinary chapter navigation exercise paths that leave the writer idle.

The [reading checks](../tests/Numa.Checks/Providers/ReadingGenerationChecks.cs) cover opt-in, stale tabs, switching off, forks, replay and a denied review. Append `--postgres` to `--generation` to exercise the credit ledger with a temporary account on a dedicated local Numa development or test database. The checks simulate payments and provider responses.

For browser coverage, run `python tests/browser/reading_tools.py http://127.0.0.1:16684 --generation` with a disposable offline reader at that address seeded with *Gold Rush*. This creates a fixture account and tests desktop and phone settings, limits, reload and draft retention.
