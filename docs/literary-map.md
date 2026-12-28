# Literary chapter map

Open **Book Review → Themes and relationships → Literary chapter map** in Book Studio. The map uses the current build of an imported draft or the configured published book. A stale build cannot supply evidence for a newer draft. Opening the map reads local edition and editorial records. It does not generate prose, save a reading or change a publication.

## Follow an idea through a book

1. Select a dimension, viewpoint or source of evidence. Select **Show passages**. The timeline groups the results by chapter. The map includes original narration, character openings and decisions that record participation. Route pickers and ending markers are excluded.
2. Select a chapter to inspect the passages. A single passage can have several dimensions and several different authored treatments. The controls link to the available manuscript or draft section, character profile, choice comparison and working scene. A published book has no working scene to edit.
3. Expand an observation and choose **Follow this detail**. A timeline includes chapters in which the detail returns. Follow the earlier or later links to inspect changes of viewpoint and circumstances. A recurring word, article name or material does not identify a particular object or prove a shared association.
4. Choose **Play and reload** to test up to eight character passages on the displayed page. The test starts from actual openings, confirms an available decision and restores its outcome. An untested passage, an unreachable route and a reached scene without a verified decision have different meanings. The comparison below the map shows what other choices changed later.

## What the evidence supports

The **Proposed outcome treatment** filter finds private alternatives supplied in a chapter register. Use **Rehearse the proposed wording** to inspect them after the cited decision is played and restored. A treatment lead on an opening and a proposed outcome paragraph are counted separately. The [comparison editor](literary-treatments.md) can approve optional wording on a working draft.

| Source | Interpretation |
|---|---|
| Edition | Approved cues, scene direction, content notices, participation, emotional consequences and wardrobe rules. A content notice describes the material without granting permission. |
| Directed profile | A rated relationship in a cited period with a matching encounter. A private trait is a question for the editor. It grants no knowledge to a viewpoint. |
| Editorial proposal | A verified chapter register or a cited material observation. A proposal remains private and may suggest which kind of treatment to consider. |
| Specialist comparison | The original phrase must appear in this chapter’s passage. A supported interpretation, counterevidence and an unresolved question stay distinguishable. |
| Words to inspect | One short example per dimension and passage from the existing literary search vocabulary. An isolated word establishes neither motive nor agreement. |

**Treatments to consider** requires an unambiguous insertion cue on a reviewable opening. For example, narration following two attributed speakers can suggest a conversation treatment. It cannot grant an intimate one. A word match or a relationship rating alone never creates a treatment proposal. The map does not show unpublished treatment paragraphs.

**Explicit approval** is a separate designation. Candidates and evidence gaps still require an editor. Authored-only, conditional and original narrator passages stay protected. A scene can hold an approval while the current reading blocks its use because of age, identity, pressure, withdrawal or continuity. The map tests the engine rules on the sampled path before and after reload. It never simulates personal opt-in, spends credits or claims that an expansion was generated. The reader also checks its actual page and settings.

## Verification

Run `dotnet run --project tests/Numa.Checks -- --literary-map`. The independent fixture exercises two authored treatments, a conflicting age, protected text, attribution, material recurrence, filters and a real Studio request. The publication check reads the latest configured playtest title and the matching private rehearsal in the Studio development settings, then checks the latest local *War and Peace* publication. It verifies citations and chapter coverage and samples four character passages per title. These samples do not establish exhaustive route coverage.
