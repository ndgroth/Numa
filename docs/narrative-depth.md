# Unfinished threads, payoffs and chronology

These features run in the shared story engine. They require no paid calls. The ordinary action, passage, audience and possession checks still apply to every newly available ending. A reader who returns to an old journal entry sees what that branch displayed.

## Remembering a thread

A character's distinct actions with the same authored `topic` can now resume a thread after the 128-turn suggestion window has passed. The reading remembers the first label and the latest distinct label. A later interaction with the same object, changing quantity, practice track or reviewed concept can also revive an earlier connection. A choice made by someone else, a correction or an unplayed outcome supplies no experience. A discovered mechanism uses its reviewed label and current state. Its raw originating prompt stays out of the thread.

For a specific callback, add `narrative` to a format 12 character scene's `world`. Each entry names a local action ID, a thread key, an exact source excerpt from this scene and a short line to display after the action. The key belongs to the acting viewpoint. Another character using the same key has a different history. Use the same key on later scenes to recall, fulfil or abandon the same undertaking.

```json
{
  "narrative": [
    {
      "key": "visit",
      "actionId": "pledge",
      "kind": "seed",
      "evidence": "The workshop will close at dusk.",
      "text": "I owe the bell maker one more visit.",
      "withinMinutes": 45,
      "onExpiry": "The workshop has closed."
    },
    {
      "key": "visit",
      "actionId": "deposit",
      "kind": "cost",
      "evidence": "There is a place for a coin in the brass bell.",
      "text": "My only coin has gone."
    },
    {
      "key": "visit",
      "actionId": "return",
      "kind": "resolve",
      "evidence": "The workshop will close at dusk.",
      "text": "I have kept my word."
    },
    {
      "key": "visit",
      "actionId": "keep-bell",
      "kind": "ending",
      "requiresStatus": "resolved",
      "minimumCosts": 1,
      "evidence": "There is a place for a coin in the brass bell.",
      "text": "The empty slot reminds me of the coin I gave up."
    }
  ]
}
```

| Kind | Result |
| --- | --- |
| `seed` | Opens a thread once. An optional positive time allowance and expiry line must be supplied together. |
| `remind` | Revives an open thread and displays a relevant line. |
| `cost` | Counts a distinct outgoing handoff, exchange or decrease in a quantity owned by this character. The underlying action owns the transfer. |
| `resolve` or `abandon` | Closes the open thread in this branch and removes its outstanding deadline. |
| `ending` | Requires an actual ending destination. Selects on `open`, `resolved`, `abandoned` or `expired`. The default is `open`. |

A cost cannot be replayed for extra credit. An ending can combine multiple requirements, the character's earlier choices, a relationship condition and a supported cost. An unconditional alternative must remain. The optional `sense` field requires the viewpoint's corresponding ability. A rule cannot move an object, grant a sense or invent a balance.

## What the reader can know

A reader-only recollection panel can recall explicit callbacks encountered through another role, plus the labels of recent committed actions by another viewpoint at the same place. It omits unplayed choices, hidden outcomes, unobserved events and private character intentions. Returning to a different viewpoint does not teach that character what the reader saw. The panel is separate from known facts, action eligibility and model input.

A `world.perceptions` entry can depend on the current viewpoint's own impression, disposition, report, deduction or group experience. The cue still needs the required sense and is blocked by its normal environmental conditions. A cue requiring an experience must supply an exact excerpt. The actor and state must be defined in the book's experience rules.

```json
{
  "sense": "sight",
  "text": "I notice a small weld.",
  "when": { "key": "skill", "state": "observed" },
  "evidence": "There is a place for a coin in the brass bell."
}
```

## Choosing when to skip ahead

A known deadline from an agreement or an authored thread can offer **Wait until the next decision**. A sooner standing instruction or visible interruption shortens the wait. Ordinary waits stop there too. An authored time passage cannot jump across that decision. An expiry belongs to its owner. A viewpoint elsewhere does not receive someone else's deadline.

The pacing profile compresses quiet routine before a later known commitment, becomes urgent near the decision, and allows room for a recent, witnessed resolution. The clock moves only when an action is committed. A change to pacing cannot resolve the commitment itself.

## Reading books out of story order

Keep the reciprocal book and edition references in [linked volumes](linked-volumes.md). Format 12 can add the following fields to `volumes` on both sides.

| Field | Meaning |
| --- | --- |
| `storyOrder` | Relative integer position. Both sides must set it, or both omit it for the older forward-only behaviour. Equal values support related stories. |
| `stableFacts` | Subset of explicitly shared fact IDs established even in an earlier period. Both books must name each one. |
| `narrativeKeys` | Named authored threads that can cross this link for returning actors. |
| `agreements` | Bilateral permission to retain open agreements whose two participants return. |

Earlier-time stories start with their own possessions, conditions, progression, skills, memories and situations. A prequel can receive mutually declared stable facts. Other linked future facts, opted-in threads and agreements stay sealed until the chronology catches up. Each intervening book must retain the link, returning actors and relevant keys. Deadlines preserve the remaining interval across these transfers. A later authoritative agreement snapshot supersedes an older one. The engine rejects excessive deferred histories instead of silently truncating them. Forward transfers retain the original inventory, relationship and situation compatibility checks.

Automatic threads never match another book by title, name or vocabulary. The editor must choose stable identifiers, provide evidence for specific payoffs and decide story chronology. A standalone reading never inherits another person's save.

## Verification

[NarrativeDepthChecks](../tests/Numa.Checks/Core/Stories/NarrativeDepthChecks.cs) returns to a thread and a dynamically discovered mechanism after 205 intervening turns. It exercises a recalled observation, another viewpoint's inability to use it, deadlines, a witnessed interruption, the cost of a different ending, a journal fork and the live writer boundary with an in-memory provider. A synthetic linked narrative visits a prequel and a later book, proving that future knowledge, the agreement and a pending payoff stay inaccessible in the earlier period.
