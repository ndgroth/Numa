# Reviewing an import

## Literary review

Personal uploads and complete Studio builds run this analysis automatically. Starting a new complete build can use more credits than an older import. A cast archive is optional. **Import for review** reads the file locally and leaves generation to the editor. Existing editions, saved readings and prepared drafts keep their original analyses.

Open **Manuscript evidence → Review evidence** on the project page. In **Book Review → AI analysis**, search for a character, a word in a quotation, a section, or one of these categories.

- **Observation** links an event, clue, promise, belief, physical object, routine, institution or constraint to its original wording. A source may establish that someone made a claim while leaving its truth in doubt.
- **Character study** shows a character’s goals, fears, loyalties, limits, intentions and possible changes. A judgment about how one person treats another is directional. A later discovery can explain an earlier action without giving every character that knowledge. When evidence is sparse, the study can be empty.
- **Editorial decision** pairs an earlier event with a later one. Open both citations. The reviewer can accept the choice, keep just the development, request a revision or withhold the link. A second review checks corrected proposals. The earlier point of view must still make sense without knowing the ending.

The private draft carries version 1 of the literary reading. Character studies retain their existing versions unless they include new evidence for a reader, which uses version 3. Source observations, inferences, uncertain hypotheses and proposed additions remain distinct. The web reader receives the compiled interactions and a summary of the checks. The summary distinguishes proposed follow-ups, compiled paths and paths verified in play.

### Character perspectives

The character study can propose a category for a directly witnessed passage. It must quote both the subject and words showing the act or thought from that same passage. A second review must approve that specific interpretation for the reader. Accepting an editorial finding alone leaves it private. **Approved perspective** identifies the reviewed category and wording in Studio. The compiler checks that the citation belongs to one playable scene for this character and that any named counterpart is present and identifiable. See [format 33](story-format.md#format-33).

On a new full import, the study can revisit omissions for one character at a time. It looks for at least three important, directly observed passages. A pair also qualifies when both passages share a distinctive phrase and at least one involves another person. The reread can consider up to eight missed passages for each of six characters, prioritising the strongest evidence. A recurring phrase suggests a possible subject. The reviewer must still verify the act, who experienced it and who else was involved. A withdrawal needs a confirmed earlier position on that subject. A previous refusal or uncertain judgment cannot be reversed by this pass.

The reread adds at most twelve model requests per book, within the authorised import budget. It uses one request per selected character and, when there are valid proposals, one independent check. Both steps reuse checkpoints, including refusals. An interrupted review resumes from the completed proposal. Earlier approved studies stay readable.

The import report shows two distinct counts.

- **Viewpoint evidence** counts important, unambiguously attributed source passages with an approved perspective. It counts each passage once. Some attributed events may not express any mental state or disclosure.
- **Character perspectives** counts approved observations that reached playable scenes. An unmeasured result means there were no approved observations. A low count can signal that adaptation changed the wording or that the scene did not establish who was present.

A retained observation appears in the [notebook](reader-discovery.md#character-perspectives) only along a reading that reaches its evidence. For an accuracy check against known passages, use the [editor’s answer-key comparison](perspective-evaluation.md).

### Coverage and limits

The cast pass reads every source paragraph in order in windows of up to 8,000 characters and 80 slices. A long paragraph can span requests. The same request selects up to 12 observations. Exact quotations are checked against the supplied passage. The summary reports excluded observations and passages without findings. These measures describe coverage and citation validity. An editor still needs to judge whether an interpretation follows from its evidence.

Every retained observation is considered for comparison. Each batch brings back older clues using shared language, people, importance and recent events. A separate critique checks the evidence and can request a missed link. A character study considers up to 24 passages, prioritising the endpoints of reviewed developments. Only directly cited moments can support a new playable connection. An uncertain comparison stays private. The edition retains up to 64 developments, ranked across the book. The review retains up to 512 decisions.

A separate local search compares uncommon wording and nearby details across sections. It can recover a short reply even when the initial reading missed it. Up to 16 pairs are reread, one exchange at a time. An independent reviewer checks proposed interpretations. These results remain private under **Editorial decision**. Repeated wording alone never grants knowledge or creates an action. Invalid comparison groups are counted and their unverified choices withheld.

The import playtest checks up to 12 paths with at most 384 intervening actions each and 768 in total. It follows the original route with a choice taken, skipped or replaced by an alternative. It checks access after reload and looks for ambiguous commands and repeatable outcomes. A generated command can use an alternative phrase already approved for that same action. Skipped, inaccessible and untested paths are reported separately.

### Reasoning models and cost

The configured reasoning model is the default. Operators can enable `Numa:Ai:Adaptive:LiteraryAnalysis` alongside `Numa:Ai:Adaptive:Enabled` and a positive `TargetUsd` to use the configured `Reasoning:Fast` tier for extraction and `Reasoning:Deep` for independent critique. Provide the model, per-million input and output prices, and expected latency under each tier. A tier must fit its latency and request budget and stay within the ordinary reasoning price ceilings. Otherwise the default model remains in use. The upload’s approved credit limit still applies. No manuscript or model reply can select a provider.

Unchanged passages reuse checkpoints keyed by their text, prompt and task. Citations are rebound to the current source. Changed evidence triggers new comparisons and downstream checks when their inputs change. Credit and service interruptions leave completed work available for retry.

### Reproducing the checks

Run `dotnet tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll --literary-import` after building. Independent fixtures exercise distant clues, uncertainty, missed links, edited evidence, private character knowledge, long paragraphs, alternate choices and reload.

Use `--perspective-local <installed-model>` to check the character study and its independent review with a local Ollama model. This small benchmark supplies ten attributed passages from a test story and reports the expected categories and directions recovered in the resulting edition. It tests interpretation given the speaker and passage. It does not measure cast discovery, whole-book coverage or the accuracy of other models.

Use `--literary-coverage <manuscript-or-source.json>` to verify exact reconstruction of every paragraph without requesting a model. Use `--literary-local <manuscript-or-source.json> <sections> <installed-model>` for a local model check with section numbers such as `2,19`. This reads only the selected source text, withholds existing cast and world references, and prints private findings in the terminal. It uses a locally installed Ollama model on loopback. It never publishes or calls OpenRouter. A selected-section check tests discovery on those passages only.

Append `--comparisons-only` to the local check to isolate recurring wording and its independent review. This diagnostic skips the initial model read and the generation of playable connections.

## Private relationship review

Choose **Import for review** with a structured project or a manuscript and cast ZIP. On the manuscript page, open **Review relationships**. Search by either character’s name. **Check conflicts and warnings** lists ambiguous subjects, missing evidence, incompatible periods and differences between the register and the profile. The profile and a conflicting register entry can be compared on the same record.

The importer reads the full UTF-8 profile independently of the short editorial summary. This example belongs in a character’s `profile.md` under the main name heading.

```markdown
## Interaction with Ivo

| Trait | Level in the cited scenes |
| --- | --- |
| Trust | Unknown |
| Resentment | None shown |

**Motive and limits**  Mara needs the boat back by dark. She cannot read the tide from the quay.

**Reader choices**  Show the tide table and she can propose an earlier crossing.

## Motivation and behaviour

[Chapter 2](manuscript.md#crossing)
```

For several periods, replace the second column with one column per range, such as `Ch. 1-3` and `Ch. 4-8`. Repeat the two bold fields under matching `### Ch. 1-3` and `### Ch. 4-8` headings. Each field takes one line. The chapter links in the motivation section supply evidence. A rating in the cited scenes applies only to those scenes. Keep unknown, unobserved and inapplicable values distinct.

Structured projects can supply `behaviourProfile.chapters` and a list such as `behaviourProfile.towardIvo`. Each entry has `period`, `levels`, `motive` and `response`. The internal cast ZIP uses a version 2 manifest to carry original profile and register references. Version 1 archives and folders without a manifest remain supported. A replacement profile ZIP supersedes the earlier register for that person. Use a full project import to compare both sources again.

The version 1 review is stored in the workspace and the private edition file `authoring/cast-relationships.json`. These interpretations do not grant story knowledge, change a reader’s available actions or create playable characters. A manuscript with no supplied cast produces no relationship report.

After preparing a draft, [review role identities and story responses](character-responses.md#review-a-response-in-book-studio). For an immediate response, an editor can cite a passage supporting that particular observation. A missing sightline or ambiguous period keeps the response out of play.

## Import playtest

Open **Import playtest** on the manuscript page and select **Check evidence and follow up in the manuscript**. You can also open **Book Review → Import quality**. The report is editorial. It neither edits the source nor publishes proposed changes.

## What to check

Start with **Priority review** in the Import quality tab. This filter shows shared names, unresolved participants, knowledge or beliefs whose evidence is unavailable at the encounter, and routes with no advancing choice or an invalid destination. The route check covers explicit destinations and local actions. Use the playtest for paths that depend on inventory, knowledge or other conditions.

Studio also checks the current private relationship report for unresolved subjects and discrepancies between the profile and register's motives or limits. Compare both texts in **Review relationships**. A difference in wording can be harmless. The queue names the source and section and leaves the decision to the editor. It never grants a character knowledge or invents a relationship.

When reimporting with a reference draft, use an unambiguous cast name. An exact profile name takes precedence over an alias. Shared aliases alone cannot select a previous profile. Reviewed phases and social notes follow their unique verbatim quotations to the new paragraph numbers. A scene note must still belong to its encounter's section.

- **Possible missing people** lists unmatched names from speech and action patterns. Check the first occurrence and the count. The importer's pattern coverage varies by language. A place or honorific can look like a person, and an unnamed participant can be missed. Source-matched cast exclusions and section-specific aliases are respected.
- **Identity** flags ambiguous aliases, profiles without a citation that names the person, and observer-specific identities without clear local support. Check the point in the story where each observer can use the name.
- **Relationships** checks the direction of a choice, its counterpart and the local citations. When the evidence only places two people together, the proposed reaction remains an interpretation.
- **Setting** highlights general placeholders, sparse locations and proposed additions. An intentionally sparse encounter can stay sparse. A preparation note can explain why.
- **Scene review** carries forward unresolved editorial findings. A review finding is a prompt to inspect the manuscript. A repeated name or a lack of scenery alone does not establish an error.

Select an evidence category, search for a subject, or narrow results by section. Open **Details and source evidence** for the suggested follow-up. **Check source** opens the paragraph in the imported manuscript. When a matching editor is available, **Edit in manuscript** opens the relevant draft record.

## Evidence and confidence

| Category | Meaning |
| --- | --- |
| Manuscript | The record has an exact source citation and is marked as a source observation, or a profile is named in its evidence. |
| Inference | The source anchor resolves and the interpretation still needs editorial judgment. |
| Uncertain proposal | The evidence needs checking, a possible omission was detected, or the detail was proposed during adaptation. |
| Reader change | A turn in the current Studio preview has a recorded effect visible to the acting viewpoint. |

These are evidence categories. A matching quotation verifies the anchor, and the editor still decides whether it supports the claim. Counts refer to checked records, so several records can refer to one paragraph. Reader changes count turns separately. They do not update the source counts or enter the published report.

**Possible missing rules** points to sentences with conditional wording, thresholds or timing that lack a matching world or situation citation. The offline scanner uses common English and French expressions and retains paragraph positions. The world preparation model also considers dependencies in the source language. These findings need editorial judgment, since a conditional sentence may express a belief or a metaphor. They grant no ability and do not change story state. [Edition upgrades](edition-upgrades.md) can generate a separate report for an existing book.

The automatic import playtest records a source hash and paragraph references in the optional `quality` section of `authoring/playtest.json`. Version 2 counts all findings and retains up to 48 per topic and priority level, plus four examples per topic and evidence category. The review page reads the source to display short excerpts. It can show up to 12 recent preview examples from the matching browser session, without storing reader text or private forecasts in the report. Studio adds relationship comparisons when the page opens, leaving the saved playtest unchanged.

Older reports stay readable. If a matching saved quality section is unavailable, the quality page can check the current draft locally without replacing the old report or requesting a model.

[Import quality checks](../tests/Numa.Checks/BookProcessing/Import/ImportQualityChecks.cs) cover evidence classifications, cast exclusions, directed links, setting coverage, manuscript navigation, preview isolation and compatibility.
