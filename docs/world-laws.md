# World laws and action discovery

A law describes something the active character can know at this point in this edition. A law can constrain existing decisions, allow new methods for a supported effect, or supply context for interpreting an unfamiliar request. Studio asks for evidence alongside the other world rules. A separate review checks the source, the viewpoint, the setting and the consequences. Review the evidence in **Environments** before publishing.

## Define the possible effect

A Studio scene can contain the following entry in `world.laws`. This example assumes a visible prop with the local identity `clay` and an evidenced ability to produce a low note.

```json
{
  "rule": {
    "key": "resonance",
    "principle": "A low note hardens the clay.",
    "requiresSense": "hearing",
    "blockedBy": "storm",
    "operation": {
      "targets": ["clay"],
      "condition": "hard",
      "passage": "The {item} hardens.",
      "minutes": 1
    }
  },
  "basis": "source",
  "evidence": {
    "paragraphId": "work",
    "quote": "A low note hardens the clay."
  }
}
```

The published rule uses the resolved target IDs. Draft citations stay in Studio. Each scene supports up to eight laws, each with a distinct key. Use a short principle the character already understands. A public principle can cover physical, social, cultural or speculative rules.

A reader might type “I hum a low note over the clay.” In this example no choice or command previously mentioned humming. The model can propose a method by selecting a supplied operation, citing an exact visible phrase and naming the target. An independent check verifies the method, means and intent. The engine rechecks the proposal against current state. Only the edition defines the possible effects, time and result text. No proposal can set its own outcome, waive a requirement or directly mutate a reading.

For a ready offline action, add a `command` such as `"Sound a note over the {item}"`. The engine binds the label and result to a single visible, reachable object. One placeholder is required in each template. Omit `from` for an unchanged item or name its required previous condition. A continuing exposure that would undo the result blocks the operation. Two indistinguishable visible targets require clarification in the edition.

## Define access and consequences

- **Gates** use `governs` with exact local choice labels in the draft and resolved action IDs after publication. Requirements can include `requiresTool` for a held item outside storage, `requiresSense`, `requiresSkill` for a local development track and `blockedBy` for the environment. Hand-authored editions may also require a visible fact or a known situation. Keep an unguarded route available.
- **Quantities** use `adjustment` in place of `operation`. Supply `situationId`, `delta`, `minutes`, `passage` and an optional `command`. Studio uses a numeric situation key from the same scene. The published edition uses its stable ID. A decrement needs a lower bound, an increment an upper bound. The character must own the situation and have current knowledge of the value. Review the amount and its source.
- **Uncertain attempts** use an optional `trial` inside `operation`. The author supplies percentages `chance` and `partialChance`, a `partialCondition`, and the two result templates `partialPassage` and `failurePassage`. The remaining probability represents failure. For transfers, travel and other effects beyond a local condition, use their existing engine rules.
- **Modifiers** apply only where the trial names them. A learned `helpfulSkill` adds 20 percentage points. An active `adverseEnvironment` subtracts 20. Prior partial progress adds 15 and prevents a second identical partial result. The success chance stays between zero and 100. Without a trial the operation is deterministic. Review inferred rates as editorial decisions.
- **Replay** uses the edition, scene, revision, rule and target as a stable seed. An unchanged retry or fork has the same result. A new committed attempt advances the revision. The saved receipt includes the roll, chance and outcome. Failure and partial progress stop a queued sequence.

## Review and anticipation

The [continuity audit](../src/Numa.Core/Engine/StoryAudit.cs) compares a candidate turn with doing nothing over the same elapsed time. It checks immediate structural consistency, identity, consumption, missed deadlines and a way forward. For applicable changes on the main route it also simulates both timelines through up to four scheduled deadlines in the next four story hours. This is a bounded projection under inaction. A later choice may lead to another outcome. The hypothetical events remain private and never fire in the actual reading.

The turn's private audit records changes, the actor, causal revisions, known audiences and differences in available actions and consequences. The reader and Studio store these with the turn. No forecast goes into narration or a public report. When generated prose conflicts with the approved consequence, format 11 permits one new draft from the verified receipt and a new review. A failed repair uses prepared wording. Disclosure failures skip repair.

See [LawChecks](../tests/Numa.Checks/Core/Actions/LawChecks.cs) for a working import, unprepared methods, cumulative costs, a delayed reaction, independent review, replay, rejection and PostgreSQL persistence.
