# New mechanisms and reading corrections

## During a reading

From a playable character scene, open **Explore → Wait and plan**, switch **Narrative freedom** to **Free** and select **Insert tracking prompt**. Describe a single action grounded in the visible passage. For example, a story might establish that two hums bind an echo. The reader can enter `Track: Hum twice` even if there was never an authored choice for this custom.

Live review is required for discovery. A normal free-form request can also lead to discovery. Scenes with explicit capabilities use feasibility review. In legacy scenes without those rules the existing side-scene request can instead propose a persistent mechanism. Both routes require independent review and the same local checks. The first proposed step must reproduce the complete action submitted, including qualifiers. The first call proposes the source phrase, the new concept, its states and possible transitions. A separate review checks the evidence and the whole request. The first approved action applies immediately. An unsupported proposal leaves the current reading untouched.

The concept's name and meanings come from this encounter. Each rule has two to eight states and up to twelve transitions. Each reading can acquire up to 64 rules. A transition can take time, require an available tool or another concept's current state, change the holder and affect which local actions remain possible. A transferable memory must identify one existing personal recollection. Its binding follows the memory between holders. An earlier fork preserves the original state.

The eligible follow-ups appear with other choices and also work by typing the label. New rules can restrict a local action. They cannot authorize a forbidden action, create a person, grant physical inventory or alter a separate account. Real custody, travel, money and obligations retain their existing checks. A proposal may use up to 140 characters for its first action. For longer intentions, try shorter steps. The explicit tracking prompt remains available.

## A discovery during another action

When a live continuation is already being considered in Free mode, the writer can propose a rule from the displayed published passage. This can follow two custom actions or an [emerging thread](evolving-world.md). The independent reviewer must establish that the initial state already holds. The reader saves that inference with the current turn and may offer the first action. Choosing it is a separate decision and rechecks eligibility. The rule cannot block existing actions, transfer a memory or assign another holder. A failed review discards the proposal. Prepared voice editions keep bundled choices free of automatic generation. Explicit tracking and ordinary live discovery still work in supported character scenes.

## Evidence and correction

Open **Explore** to see a discovered rule and the source phrase available to its original observer. The reading distinguishes a reviewed inference, an experienced transition and a reader correction. The Studio preview presents these under **Current situation**. See [import quality](import-quality.md) for editorial evidence and [on-demand study](on-demand-study.md) for inspecting an individual detail.

Choose **Correct a detail in this reading** to revise an eligible personal amount, a supported same-holder state or an unbound personal observation or interpretation. The amount must be known, within its scale and belong to this character. A recorded correction affects subsequent decisions. It does not rewrite previous journal text or the book. A journal fork from before the correction restores the old value. Use the existing authoring review for changes to source canon.

## Embodiment in format 12

A Studio scene can supply `world.body` with a `rule`, a `basis` of `source` or `inferred`, and exact local `evidence`. Studio can propose this rule during world preparation. Use the same key and scale for the same body across encounters, changing the key if a different physical form requires a new baseline. The example below is the rule body. Studio uses exact local choice labels for `actionId`, while a published book uses the resolved action IDs.

```json
{
  "key": "traveller",
  "posture": "Standing",
  "grips": 1,
  "endurance": 4,
  "clothing": "Cape",
  "width": 42,
  "unit": "cm",
  "restMinutes": 3,
  "demands": [
    { "actionId": "Kneel", "endPosture": "Kneeling" },
    { "actionId": "Stand", "endPosture": "Standing" },
    { "actionId": "Reach the shelf", "posture": "Standing", "freeGrips": 1, "effort": 2 },
    { "actionId": "Enter the passage", "clearance": 50 }
  ]
}
```

A grip is a channel for holding an object. Nothing assumes the character has hands. The profile supplies the capacity. An item held outside storage uses one grip. Use `endOccupancy` for additional obligations such as holding onto a surface. A demand may require a garment, change it with `endClothing`, impose a width limit or consume effort. Waiting can restore one point per `restMinutes` within the configured maximum. Keep at least one route available across physical states.

## Causes and anticipation

A format 12 event rule may use `afterEvent` with a parent rule ID and a relative delay. The delay runs from the parent's actual due time. A cancelled parent never starts its child. Each child rechecks its own prerequisites. Chains must be acyclic and have at most 16 links. A long wait can resolve several events in chronological order. Each occurrence points back to its direct cause.

A pending event may have a `hint` carrying `withinMinutes`, `sense`, `text` and an exact local `evidence` quote. A cue appears only in its own scene when the viewpoint can register it, before the event falls due. It cannot simply repeat the outcome or the actor's private intention. The tested implementation uses reviewed cues and excludes them from segmented source passages.

## Literary feedback and memory

Studio analyses recurring techniques as part of manuscript voice preparation. The runtime measures sentence lengths, breaks, vocabulary and spoken proportions locally. It checks generated wording for repeated phrases and prior sentences. The format 12 prose reviewer also checks character voice, natural speech, emotional credibility and specificity. Unsuccessful repairs retain prepared wording.

Recall uses rare words and relationships between remembered topics, objects, fixtures and events. It restricts the search to this observer or shared audience before following those links. It can recover an indirectly related record thousands of turns earlier. This uses a local association graph. It needs no external embedding service.

The [offline memory retrieval benchmark](memory-retrieval-benchmark.md) compares that ranker with embeddings on Gold Rush callbacks and viewpoint changes.

With semantic recall enabled, a typed request for a side scene can retrieve the current viewpoint's remembered experiences and knowledge earned along the played branch. The prose request and its continuity review receive the same recollections. A direct request such as “Think back to how Graham helped me at the side gate” can open a brief recollection tied to one reviewed memory, with a choice to return to the same scene. A reply can draw on earlier shared words and signals, using the original speaker and audience. These callbacks can affect what the reader notices or hears while the engine continues to resolve actions and consequences.

The reader and Book Studio use local Ollama embeddings when `Numa:Ai:SemanticRecall:Enabled` is true. In Development this follows `Numa:Ai:Enabled` by default. The default local model is `bge-m3`, with `Numa:Ai:SemanticRecall:Model` available for another locally installed model. PostgreSQL reuses candidate embeddings across requests and ranks only the candidates the story engine has cleared for the current viewpoint, branch and audience. The authored path and existing recall serve readers when semantic ranking is unavailable. [pgvector provisioning](postgres.md#story-memory-vectors)

The [Gold Rush experience check](../tests/Numa.Checks/Application/Reading/StoryMemoryExperienceChecks.cs) exercises an earned callback, a fork where the memory was never learned and a dialogue paraphrase. Run the [checks executable](memory-retrieval-benchmark.md#reproduce) with `--memory-experience --postgres` to exercise the main path with local embeddings and pgvector.

The reader learns pace, exploration, dialogue and guidance from up to 64 recent turns in this reading. After eight decisions between alternatives, it can adjust suggestion ranking and prose direction. This preference history follows a fork. The reader can still select any available action. Background work prepares only reusable local indexes and style summaries for the current scene and up to two likely destinations. No future content enters the current model request. See [cinematic reading](cinematic-reading.md) for audio preparation.

The [emergent behaviour checks](../tests/Numa.Checks/Core/Stories/EmergentChecks.cs) cover discovery, disclosure, transfer, correction, several event deadlines, body constraints, memory retrieval, literary checks, and save isolation.
