# Consequences, adaptation and earned routes

The reader and Studio use the same validated choices. An action can change a quantity, an event can carry that change forward to another quantity, and a later chapter can offer a different response. New rule fields below are optional in format 12. Each field describes a particular book. Existing editions keep their prepared outcomes and saves, including earlier decisions and facts.

## When a condition becomes true

In `eventRules`, a `crossing` can replace an action trigger. The example uses scale IDs defined by the edition. The actor and quotation must be present at the site.

```json
{
  "id": "shine",
  "actorId": "kei",
  "siteSceneId": "loft",
  "intention": "Light the lamp.",
  "crossing": { "situationId": "force", "atLeast": 1 },
  "evidence": "At the second pull the stored force lights the lamp after one minute.",
  "delay": 1,
  "situationChanges": [{ "situationId": "light", "set": 1 }],
  "discoveries": [{ "sceneId": "loft", "text": "The lamp comes on." }]
}
```

A crossing requires a recorded before-value outside the range and a new value inside. It accepts a minimum, maximum, both or a change in active status. The initial reading, an observation, an editorial correction and a further change within the same range cannot independently trigger it. Leaving the range invalidates a pending consequence. Re-entry can trigger it again unless the outcome is permanent.

A change made by another event can trigger the next crossing. The event journal stores the causal parent and due minute. The shared scheduler applies each group of changes atomically within the target scales. The combined graph of thresholds and `afterEvent` links cannot contain cycles, exceed sixteen links or expand one root into more than 512 events. A threshold has a single trigger with a relative delay. Use a separate intervention or route for an actual reader decision.

## Character adaptation

An action's physical demand can include a practised effort. The cited wording comes from the current character scene.

```json
{
  "actionId": "pull",
  "effort": 2,
  "practice": { "track": "grip", "effort": 1, "evidence": "Practice eases the pull." }
}
```

The `grip` track is a learned ability of this viewpoint. The action that reaches its threshold still uses the original effort. Future attempts use the reduced cost for as long as mastery holds. The profile continues to enforce fatigue, occupied grips, clearance, posture and clothing. A confidence, expectation or habit track can independently change how the character responds to the same experience. See [character development](character-development.md).

## Decisions off screen

An event actor can develop through an activity and later reconsider a plan. The optional `practice` field here is on a **story event**, separate from a physical demand. A completed event can move a personal development track by one step, up or down. Tentative decisions never grant experience.

```json
{
  "id": "listen",
  "trigger": { "sceneId": "loft", "actionId": "pull" },
  "actorId": "miri",
  "siteSceneId": "loft",
  "intention": "Keep time.",
  "practice": { "track": "beat", "delta": 1 },
  "evidence": "Miri learns the rhythm."
}
```

On an option within an existing plan, `"preference": { "track": "beat", "weight": 1 }` favours that option once the actor reaches the threshold. Weight −1 favours the option below threshold. Only this actor's learned tracks may influence the order. The score grows with distance from the threshold. A neutral alternative has zero weight. Equal scores retain authored order. Reconsideration checks all feasibility gates at execution. A mistaken but recorded account can still influence a plan through `actorBelieves`. The chosen intention and alternative decisions stay private.

An event can also carry `"witnesses": ["nell"]` and `"reactions": [{ "observerId": "nell", "association": "Nell has begun to trust Miri.", "trust": 1 }]`. This event needs an exact site citation and a visually aware witness present for the action. Trust, suspicion, loyalty and reputation may each change by at most one step. The observer's attitude towards the event actor can affect a separate actor's later plan through `relationshipRequires`. A viewpoint elsewhere does not acquire the private reaction.

## Threads that emerge during play

[EmergentThreads](../src/Numa.Core/Engine/EmergentThreads.cs) follows distinct actions by one character that share a topic, changed situation, learned mechanism, specific object or practice. It shows up to four recent threads using only visible, checked wording. Repeating one action does not advance a thread. The immediate window uses 128 turns and up to 128 recent records of each relevant kind. A later interaction can [revive an older topic, object, practice, changing situation or discovered mechanism](narrative-depth.md#remembering-a-thread). There is no unbounded copy of the reading. The composer can use these observations to offer a separately reviewed consequence. The reader chooses whether to commit to an independent branch. An accepted branch and its prepared ending can be replayed offline.

An edition can bind an authored outcome to sustained involvement, even without a live model. Mark contributing actions with an internal `topic`. Give the optional outward action a requirement such as the following.

```json
{
  "id": "admit",
  "label": "Join the bell makers",
  "to": "guild",
  "passage": "I take the empty place by the fire.",
  "pursuit": { "topic": "rhythm", "distinctActions": 3, "distinctScenes": 2 },
  "situationRequires": [{ "situationId": "light", "atLeast": 1 }]
}
```

The threshold covers two to sixteen distinct local actions. Each act is identified by the original scene and action. The reader must have played that character for every contributing action. An optional outcome can lead through several chapters or directly into another authored ending. The ordinary route must stay available. Earning persists beyond the shorter writing window, even after a reload. A fork counts only its own prior turns.

[Regression checks](../tests/Numa.Checks/Core/World/EvolvingWorldChecks.cs) exercise a threshold chain, interrupted feedback, two changing plans, a witness without sight, a learned physical technique, confidence, a route still open after 130 more turns, and separate endings. The branch composition test uses a controlled provider. Citations prove the words are present. An editor decides whether the proposed rules correctly represent those words.
