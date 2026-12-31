# Literary treatments

A treatment is an optional paragraph for a particular character and moment. It changes what the reader attends to. Decisions, clocks, dialogue, objects, permissions and character knowledge stay the same. A decision about what to do belongs in the scene editor or in [Private decisions and independent responses](private-decisions.md).

## Compare and approve

1. Open **Book Review → Themes and relationships → Literary chapter map**. Select a chapter and inspect the evidence, then follow **Compare treatments** on a working character scene. The scene editor also links to the comparison. Save the scene first. The comparison uses the saved revision.
2. Select an emphasis, a level and an exact source citation. The choices cover psychology, emotion, affection, intimacy, embodiment, materials, sensory detail, personal associations, inner voice, conversation, anticipation, aftermath, memory, atmosphere and symbolism. Use the existing dialogue controls to change actual speech. A conversation treatment can bring out the pause or a character’s interpretation.
3. Choose the opening or one of its ordinary, fixed decisions. Copy a unique 6–240 character phrase from the intended paragraph of the opening or outcome. The treatment follows the complete paragraph, preserving the original words. Do not select text across a speech boundary or a paragraph break.
4. An opening may require a decision from a previous chapter on the same route. A later reflection cannot borrow the experience from a different branch. To add a paragraph directly to a specific choice outcome, use the choice as the condition and leave the earlier requirement blank. No mixed outcome is used if a later intervention has changed the words.
5. Write one paragraph of indirect prose, up to 1,200 characters. Select a ceiling of 10–180 words. Optionally require an exact phrase to survive rewording. Use the private intention field for questions the reader must never see. **Compare with original** displays the proposed wording in context alongside the saved alternatives without committing the draft.
6. Confirm the wording and select **Approve working paragraph**. This rebuilds and validates the draft locally. Selecting the same emphasis and level replaces that entry. Other versions remain separate. Use **Edit or withdraw** to review one. A source change, altered decision, participant change or stale revision can block reuse.
7. Test the actual route, including the path that skipped any prerequisite. Use the [chapter map](literary-map.md) to compare authored availability with what a bounded playtest could confirm.

Up to 12 versions per character scene and 4,096 per book are supported. A treatment cannot attach to a role picker, ending, source narrator, interrupted scene, alternate history, authored-only scene or variable arrival. An intimacy treatment requires a separately approved adult opening and its live participant checks. Increasing the level never enables Explicit. Use the independent [adult expansion review](expansion-review.md) for that capability.

## Read and explore

**Explore this moment** appears only on a complete, eligible passage in the personal reader. It offers the approved readings that are actually available here. The original is the default. Choose a version once, or expand **Reading preferences** to set a default level and independent preferences by emphasis. The four settings are Original, Subtle, Developed and Extensive. The reader chooses the closest available level at or below the preference, favouring stronger individual preferences and then edition order for ties. One version appears at a time.

Choosing another version takes no story turn and spends no credits. One-off selections are not learned. The preferences form saves only the chosen levels in this browser. **Original on every passage** resets them. Brief mode, explicit expansions and other wordings use separate displays. Use the original for artwork, spoken reading, annotations and original page offsets.

## Optional non-explicit wording

An author can permit another rendering of a reviewed paragraph while protecting its meaning, phrase and word ceiling. Dialogue, personal associations, intimate treatments and fixed action outcomes retain their authored words. The editor can explicitly request an alternative for an unconditional opening. A returned suggestion is a comparison only. To adopt a change, edit the working text and approve that specific version.

In Fully dynamic mode a signed-in reader can request one rewording of a permitted treatment for this visit. A separate confirmation displays the turn ceiling. The request uses the reading and turn budget. A failed review can still incur the cost of the calls made. The text that passed review or the declined attempt is linked to the moment. No rejected draft is retained. The saved version can be displayed again without paying. New forks receive neither paid wording nor generation settings. Ordinary decisions, recaps and exports use the original.

The writer sees a short local excerpt, the permitted wording, its limits and protected phrase. It receives style instructions for the chosen emphasis. In the reader, measurements of sentence length, rhythm, paragraph length and speech balance draw on the local passage and up to six recent same-viewpoint outcomes. The approved voice profile can guide diction, imagery and distance. No raw history, private motive, other proposed text or future chapter is sent. Clipped context, missing required words, changed numbers, copied prose, register shifts, disclosure failures or any negative reviewer result retain the author’s version.

### Server settings

The independent non-explicit OpenRouter route is off by default. It requires the existing server API key, enabled AI, a fixed HTTPS endpoint and structured text support. It does not activate the Explicit switch or use the adult model fallback. A request requires two distinct fixed text models. The same strict routing and accounting checks used for [reviewed prose](adaptive-routing.md#optional-prose-expansion) apply.

| Configuration key | Meaning |
|---|---|
| `Numa:Ai:Treatments:Enabled` | Enables the route for explicit requests by editors and opted-in readers |
| `Numa:Ai:Treatments:Prose` | Optional writer ID, otherwise the ordinary Prose task model |
| `Numa:Ai:Treatments:Reasoning` | Optional reviewer ID, otherwise the ordinary Reasoning task model |
| `Numa:Ai:Treatments:Temperature` | Optional writer temperature from 0 to 1 |
| `Numa:Ai:Treatments:DeadlineMs` | Optional tighter positive time limit per call |
| `Numa:Ai:Treatments:MaximumUsd` | Optional tighter positive cost ceiling per call |

A draft uses at most 480 output tokens. A separate review uses up to 220. Together they have a 75-second deadline. There is no model substitution on rejection. Server configuration and human review remain distinct. No measurement of a paragraph's cadence can establish whether an interpretation is true.

## Checks

Use `--literary-treatments` to exercise the editor, validation, compilation, private notes, optional wording, simulated spending, conditional access, forks and reloads. Use `--expansion-display` for the real personal reader in Chromium with in-memory services and `--expansion-routing` for the two independent routes with mock HTTP. Use `--treatment-trial $writer $reviewer` with two distinct [registered local chat models](model-manager.md). All live services are optional for authored playback.

