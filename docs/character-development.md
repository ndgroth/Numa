# Character development and independent plans

Format 10 lets a book give the same person different choices after instruction, practice, a changed condition or repeated experiences. Existing editions keep their original rules. Import can suggest changes during world preparation when it finds local evidence. Review the quotation, the inference and every affected choice in Studio before publishing.

## Define a change

Each entry in a draft scene's `world.development` pairs a rule with its evidence. This example assumes the scene offers all three labels and a separate, unguarded way forward.

```json
{
  "basis": "inferred",
  "evidence": {
    "paragraphId": "p12",
    "quote": "She still waited for a cue. Two clean runs would settle her."
  },
  "rule": {
    "key": "entrance",
    "kind": "confidence",
    "initial": 0,
    "threshold": 2,
    "experiences": [{ "actionId": "Rehearse", "delta": 1 }],
    "before": ["Ask for a cue"],
    "after": ["Give the downbeat"],
    "below": "She waits for a cue.",
    "atOrAbove": "She trusts her own count."
  }
}
```

Studio binds each exact label to its published action ID. A later scene can use the same actor, key and scale with new wording and different choices. Changes survive viewpoint switches. A fork keeps only changes through its selected turn.

- **Learning and loss** use `ability`. Positive and negative deltas move an internal level between 0 and 10. Several tracks can constrain one action. All must allow it at the next attempt.
- **Gradual responses** use `confidence`, `expectation` or `habit`. Each experience changes the level by one. Set the initial level far enough from the threshold to require at least two experiences to cross it. An observer's `actorId` can receive experience only when the action creates a memory for that actor. Only the viewpoint's own tracks can gate reader choices.
- **Equipment or condition** can replace the experience list on an ability. Use `equipmentId` for an item held outside storage and optionally `blockedCondition` for a disabling exposure. Alternatively, an author can bind `condition` to an existing situation requirement. The actor needs current knowledge of that situation. Use an initial level of zero for these live dependencies.

The reader sees the current wording for their character. The engine checks prepared actions and their aliases, including typed requests. A track does not teach a model a new interaction or rewrite a character's anatomy, speech channels or existing capability profile. Author the feasible actions and their consequences in the edition.

## Spacing, retention and distinct encounters

Format 12 adds an optional `adaptation` schedule to the rule above. Supply a local quotation in `evidence`. The time between exercises is measured in story minutes. Reopening the menu, rereading a page and reloading a save consume none of that time. A successful repetition can count again under a time-only schedule once its minimum interval has passed.

Use format 56 when a single occasion should count only once, even if it runs across scenes. For example, a conductor can repeat a call during a rehearsal without giving the orchestra experience of another rehearsal. Add the following object as the track’s `adaptation` value.

```json
{
  "minimumSpacing": 0,
  "relaxEvery": 5,
  "retained": 1,
  "evidence": "The exercise counts once per rehearsal. After five idle minutes a step is lost, but one remains.",
  "encounter": "market",
  "sense": "hearing",
  "cue": "The velin rises."
}
```

In this example, Pell is listening to Ira. Set `actorId` to Pell’s local ID and use an `expectation` track. On the [spoken choice](hearing-actions.md), identify Ira as speaker and Pell as an intended listener or a supported overhearer. Put the exact cue in the outcome. Seeing Ira raise a baton or hearing only “velin” leaves Pell’s expectation unchanged. If Pell hears the full call on a later attempt, this rehearsal can then count for Pell. A separate sight track can record the gesture independently.

- Keep the same encounter name while the characters are still in the same rehearsal. Supply a different name at the next rehearsal. A qualifying experience counts once per actor, track, encounter and history. Repetition during that occasion cannot keep refreshing a benefit that would otherwise fade.
- Keep the same scale, spacing and retention across appearances of the track. The local quotation, cue, wording and encounter can change. If a later scene only checks a track, keep the same kind of schedule and omit the cue and sense when it has no local experiences.
- Cite a cue in every outcome that can provide experience. For the viewpoint’s own practice, the completed action can suffice. For an observer specify `sight` or `hearing`. The exact detail must appear in that person’s own receipt. A skipped decision, an interrupted turn or a fragment cannot establish the experience.
- `minimumSpacing` is the minimum time between qualifying experiences, even across different encounters. Each complete `relaxEvery` interval of inactivity moves the current level one step toward its initial value. Up to `retained` earned steps survive. If a fresh rehearsal follows a lapse, the journal uses the effective level just before the rehearsal. Earlier entries retain their original values.

An observer may later act on their expectation, including on a different viewpoint’s route in the same history. A separate history with a matching key requires its own evidence. The encounter name and level remain private. A habit can make a movement familiar without establishing willingness, a change in identity or permission to continue. Keep participation decisions and recognition evidence separate.

Run `dotnet run --project tests/Numa.Checks -- --character-development` to exercise the authoring rules, played repetitions, a missed spoken cue, an observer’s later reply, expiry, retraining, separate histories and an offline reader fork.

## Give another actor alternatives

Studio can propose a cited `world.plans` entry for another participant at this site. Its rule contains `actorId`, a delay in story minutes and two to four ordered `options`. Each option has a private `intention` and an outward `observation`. Use `whenEnvironment` or `afterDevelopment` for conditional options. End with a fallback. The plan begins on scene entry. Keep the observation limited to what someone arriving here could discover.

For richer effects, group two to eight authored `eventRules` under the same `planId`. Match their actor, site, trigger, timing, reset and permanence settings. Set repetitions to one. Existing event requirements, actor knowledge, situation changes and discoveries still apply. The optional `actorBelieves` checks the latest account on a particular topic received by that actor. It matches the account text exactly. `afterDevelopment` checks the actor's threshold on a track defined at the site.

The engine selects the first feasible alternative in edition order and checks again on every committed turn through the deadline. It records a private reason each time the choice changes. Only the final option has effects. If the reader now controls that actor or no option is feasible at the deadline, the plan expires. Plans cannot invent extra actions. Older drafts and cached reviews can be reused without new proposals.

[Development checks](../tests/Numa.Checks/Core/Characters/DevelopmentChecks.cs) cover the normal Studio and reader paths, including separate outcomes after a fork.
