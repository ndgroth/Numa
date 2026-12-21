# Reviewing an import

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
