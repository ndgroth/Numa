# Story intelligence

Complete imports in Book Studio and personal uploads use the shared analysis pipeline. A manuscript is enough. An author can still supply cast descriptions, artwork, world details and reviewed choices. Existing editions and readings keep their original rules.

## What to inspect

Open the manuscript in Book Studio. Under **Story intelligence**, each measure shows its numerator, denominator and the evidence it counts. Follow **Inspect cited evidence** for the two passages behind an inference or **Compare routes** to try a decision.

The assessment combines full counts, sampled trials and unavailable measurements. An unmeasured dimension has no percentage. A complete count means all relevant records were counted. Neither full coverage nor a model's approval guarantees a correct literary interpretation.

| Measure | Numerator | Denominator |
|---|---|---|
| Manuscript coverage | Windows checked | Input windows |
| Cast identification | Profiles with attributed observations | Non-narrator profiles |
| Character psychology | Profiles with retained findings | Non-narrator profiles |
| Relationships | Distinct relationship citations with directed findings | Distinct relationship observations |
| Knowledge and disclosure | Belief or revelation records with corresponding character evidence | Belief and revelation records |
| World preparation | Prepared scenes with no outstanding preparation note | Draft scenes |
| Consequences | Paths verified after pursuit, abstention and reload | Sampled thread trials |
| Alternative routes | Character scenes with at least two onward options | Character scenes in the draft |
| Alternative histories | Verified branches | Compiled alternative histories |
| Reconstruction coverage | Supported sections with an approved encounter on an extended route | All sections assessed across the longer plans |
| Meaningful decisions | Compared pairs differing in route, eligible actions, visible conditions or ending | Compared pairs excluding those with no common continuation |
| Narrative voice | Compared windows without a measured style shift | Prose windows compared |
| Sensory coverage | Narrative scenes with sound direction or an image | Narrative scenes |
| Replay integrity | Strategies without a detected violation or replay mismatch | Strategies that acted or encountered a failure |
| Route exploration | Distinct narrative scenes exercised in offline paths | Narrative scenes |

The playtest reports comparisons reaching the same ending or finding no downstream difference. A quiet moment may still matter to a reader. Review these examples before adding choices. A sample below five is labelled small, below 25 limited, and otherwise larger. These labels indicate sample size only.

## Editorial passes

[Full-text reading](import-quality.md#literary-review) identifies cited moments throughout the manuscript. Two additional readings focus on genre, themes, voice and foreshadowing, then subtext, testimony, possible shared history and contradictory accounts. An independent critic reviews the findings. A third pass addresses large casts of observations or contested accounts. Each pass considers up to 18 passages and up to six interpretations. The passes can abstain.

A possible shared past is always a hypothesis. A character's opinion remains attributed. Strong evidence can prioritise rereading, while a genre finding can select a predefined writing direction. Scene writers never receive these private explanations. Direct observations, inferred patterns, disputed claims and new interactive fiction remain distinct.

Read the detailed guides for [character decisions](character-intelligence.md), [routines and public walks](living-world.md#routines-and-travel-in-format-29) and [causal alternatives](alternative-histories.md).

Studio reports [partial and rejected findings](analysis-reliability.md) separately from groups that failed validation completely. A [comparison of original and alternative histories](compare-histories.md) lets the editor test how a change affects later encounters, timers and endings.

## Improving weak encounters

During a new import, the number of targeted scene reviews grows from one to three as the book grows. An encounter needs a source anchor. Repeated menus, existing editorial findings and pivotal moments with one choice receive priority. An explicit **Improve analysis** operation also considers comparisons with no observed downstream effect. The editor sees the proposed scenes and can select up to four from the ranked list.

Each selected scene can use one writing request and one independent review. The reviewer checks feasibility, voice, distinct commands, viewpoint safety and whether the second action depends on the first. Unsupported additions are withheld. Existing options and approved prose stay in place. A successful manual change recompiles the draft from local checkpoints and reruns the playtest. A changed project revision cannot accept a stale request. Only the ordinary publication workflow can replace a live edition.

The estimate uses the provider's cost calculation with up to 16 KiB of input and 1,100 output tokens per call, one prose call and one reasoning call. It is an estimate for this operation in USD. It excludes other import steps. Actual billing depends on provider usage. Personal import authorization and credit limits still apply. The model routes and checkpoints are described in [Reasoning models and cost](import-quality.md#reasoning-models-and-cost).

## Reader feedback

In **Feedback on Numa**, readers can optionally select one issue to prioritise. The default contributes nothing. Only a fixed topic is counted. Submitting the same feedback ID twice cannot add another vote. The import receives only a leading category once it reaches at least five submissions. Messages, email addresses, reading activity, account identities and book titles are not used in that count. The regular feedback form still saves the submitted feedback and handles contact requests separately.

The topic helps allocate a discretionary reading and break ties between weak scenes. It cannot change a story fact, override source evidence, grant permission to spend, or increase the call budget.

## Verification

Run the following switches with the built Numa.Checks DLL.

- `--simulation` exercises independent books, observer-specific knowledge, conflicting goals, local credit and service changes, alternatives, replay, the dashboard and the improvement workflow.
- `--simulation-benchmark <edition-folder>` runs seven bounded offline reading strategies. A curious reader prioritises investigation, a cautious reader avoids costly change, a rebellious reader favours alternatives, a manipulative reader looks for cover stories or discretion, a cooperative reader favours assistance, and an impatient reader favours quick progress. The seventh uses reproducible random choices. Each path gets 12 commands including attempts to repeat closed actions, followed by receipt replay. A scenario may offer no opportunity for a particular tactic.
- `--literary-coverage <source>` checks exact full-text coverage without inference. `--literary-local <source> <sections> <model>` runs selected local model analysis without prior editions or private registers. Add `--answer-key <file>` to score recovered relations. The key is opened only after model calls finish.
- `--import-feedback-postgres` checks feedback aggregation on the launcher-owned Numa development database and rolls back its sample submissions.

An external answer key uses the source fingerprint and the original source paragraph IDs. Use one entry per distinct ordered pair and relation. This example illustrates the shape.

```json
{
  "version": 1,
  "sourceHash": "replace-with-the-imported-source-fingerprint",
  "expectations": [
    { "earlier": "leaf", "later": "cover", "relation": "confirmation", "supported": true },
    { "earlier": "leaf", "later": "receipt", "relation": "disclosure", "supported": false }
  ]
}
```

The score separates expected links, labelled false positives and unlabelled results. It tests recovery of citations and relation categories. Read the underlying prose to assess whether the interpretation is sound.
