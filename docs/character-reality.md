# What each character knows and feels

Format 12 adds an optional `world.reality` entry to a character scene. Studio can propose a connected set of effects during world preparation when one quotation supports them. Open the world review and check the evidence, timing, audience and each consequence. Keep a separate citation for other world rules. A missing entry preserves the edition's previous assumptions.

## An investigation

This example uses Studio choice labels. Each choice stays in the scene. The compiler binds labels to the final action IDs, even if an editor moves a choice.

```json
{
  "basis": "inferred",
  "evidence": {
    "paragraphId": "p18",
    "quote": "A spiral cut into the wood matched the watermark he had noticed on the note."
  },
  "rule": {
    "impressions": [
      { "key": "cut", "observerId": "visitor", "kind": "clue", "sense": "sight",
        "actionId": "Examine the wood", "text": "A spiral has been cut into the wood." },
      { "key": "paper", "observerId": "visitor", "kind": "clue", "sense": "sight",
        "actionId": "Hold the note to the light", "text": "A spiral shows through the sheet." }
    ],
    "deductions": [
      { "key": "match", "actorId": "visitor", "clues": ["cut", "paper"],
        "hypothesis": "He wonders if he has seen this shape before.",
        "conclusion": "The carving matches the watermark." }
    ],
    "gates": [
      { "actionId": "Compare the spirals", "requires": { "key": "match", "state": "confirmed" } }
    ]
  }
}
```

A key belongs to one observer. An impression without an action starts on entry. A local action can supply a clue to another participant only if they actually receive a memory of the action. An optional `sense` must be available. A duration in `retentionMinutes` limits recall in story time. An earlier journal entry still records what the character saw.

- **Personal experience** can be a `clue`, `dream`, `illusion`, `impression` or `recollection`. Use `interpretation` to record a mistaken reading of a clue and `correctionKey` for direct evidence that corrects it. Private impressions leave objective story facts untouched.
- **Investigation** begins with a tentative hypothesis. Confirmation needs at least two distinct direct observations. A `contraryClue` and `refutation` can overturn it. Dreams and rumours can suggest a possibility without establishing it. Rules are evaluated for the current encounter. Reuse an observer and their stable keys when later encounters depend on earlier evidence.
- **Reasoning** entries give an actor a private `approach`, an audible `speech` style and optional `emotionalVocabulary`. `evidenceNeeded` can raise the threshold to eight. A `biasClue` can favour one `favouredHypothesis` while the evidence is inconclusive. `caution` controls how readily this person passes along a report.

## Recognition and changing roles

Each item in `identities` pairs an `observerId` and a `subjectId` with the `name`, optional `aliases` and `mode` appropriate to that observer. Give the pair one starting identity. Other entries use `when` with a key and state. The first matching condition wins. Available modes are `uncertain`, `mistaken`, `disguised`, `transformed` and `recognized`.

The same underlying person can be a stranger to one observer and recognizable to another. While an identity is masked, the reader uses the supplied name and suppresses identifying profile information, portraits and the original voice assignment. A change of appearance only changes recognition. Use [capability shifts](social-dynamics.md#change-a-characters-identity-or-abilities) for physical or language changes. Keep unconditional manuscript prose and action labels safe at every stage.

## Choices and emotional continuity

Use a `dispositions` entry for each actor's emotion, preference, fear, attachment, aversion, interest or boundary. An entry has a `key`, `actorId`, `kind`, wording for `quiet` and `strong`, and an optional `initial` level and `threshold`. Each `experiences` entry specifies an existing `actionId` and a signed `delta`. A `stimulus` can also name new personal evidence that adds a point. Levels stay between zero and ten. With `decayMinutes`, each elapsed interval moves one point back toward the initial level. Without a decay interval the change persists.

Reader gates check the viewpoint's own state. For an independent character, `subtext` can name a prepared social `conversation` and a `when` condition on its first speaker. Put the concealed purpose in `intention` and the perceptible gesture in `cue`. Only the cue can accompany the spoken line. Use a `sense` other than sight for an audible or otherwise perceptible cue.

### When a gesture changes a decision

Format 53 adds an optional `observation` key to a conversation’s subtext. In the cited world rules, first prepare a social conversation, for example a courier asking about the time when Mira asks about the ferry. Use its key in the character rules. Keep the courier’s purpose in the private field. Write the visible gesture and Mira’s possible reading separately.

```json
{
  "subtext": [
    {
      "conversation": "deflect",
      "intention": "The courier hopes to conceal a missed appointment.",
      "sense": "sight",
      "cue": "The courier smooths a cuff.",
      "observation": "gesture"
    }
  ],
  "impressions": [
    {
      "key": "gesture", "observerId": "mira", "kind": "clue",
      "text": "The courier smooths a cuff.",
      "interpretation": "Mira thinks the courier is asking her to hurry.",
      "correctionKey": "thread"
    },
    {
      "key": "thread", "observerId": "mira", "kind": "clue",
      "actionId": "Inspect the loose thread",
      "text": "The thread is frayed."
    }
  ],
  "gates": [
    { "actionId": "Hurry to the gangway", "requires": { "key": "gesture", "state": "interpreted" } },
    { "actionId": "Wait for the bell", "requires": { "key": "gesture", "state": "observed" } }
  ]
}
```

Give the linked clue exactly the same wording as the cue. Leave its `actionId` empty. The exchange must occur and the viewpoint must perceive the detail before the clue enters their history. Keep both the gesture and the guess out of the opening passage. A failed exchange leaves neither behind.

The first decision becomes available while Mira interprets the gesture as impatience. Once she inspects the thread, the gesture remains an observation and the earlier inference no longer governs her choices. The second decision becomes available. The thread gives Mira no knowledge of the courier’s appointment. Use `retentionMinutes` to limit how long either reading can influence the current encounter. A fork before the conversation starts without this impression.

Check sight and sound separately. Glass can leave the gesture visible while blocking the question. Through a door a listener may receive an authored fragment without seeing the cuff. A loud voice can carry farther than a separate click of a clasp. A bystander can see a gesture while the intended recipient alone understands the words. An unheard question creates no obligation to answer it.

Run `dotnet run --project tests/Numa.Checks -- --character-continuity` to exercise the editor, compiled choices, offline reader, saves, forks and provider requests using an in-memory provider. The provider context distinguishes observed wording from a current viewpoint interpretation and excludes the concealed purpose.

## Groups and reports

A `groups` entry specifies a shared `interest`, a list of `members`, a `supportKey` for each person's own disposition and a `quorum`. A meeting needs at least two present members, enough participants for the quorum and a common language. Each strong stance contributes one vote. Present members learn the `agreed` or `divided` outcome. Another member's vote does not reveal their private reasons.

A `reports` entry names a shareable clue by `key`, a `fromId`, a `toId`, a delay in minutes and the attributed `report`. Reports travel one link per committed turn through co-present people who can communicate. The reader's character never initiates one automatically. A repeated claim cannot circulate indefinitely. The engine allows up to four hops. An accepted report may shift `reputation` toward `aboutId` by one point. A doubtful listener will not relay it. Reported words remain distinct from direct evidence.

## Entrances, exits and interruptions

An `encounters` entry uses an `actorId`, a unique `key`, a public `description` and exactly one trigger, either `actionId` or `afterMinutes` from arrival. Its `kind` can be `enter`, `exit`, `background` or `interrupt`. A first entrance starts the participant outside the room. Movement updates the cast available for dialogue and observation. An interruption stops a pending sequence after the completed action. The clock moves only during story turns. Opening a journal page does not advance it.

[Character reality checks](../tests/Numa.Checks/Core/Characters/CharacterRealityChecks.cs) exercise a reviewed Studio import, a different viewpoint, a mistaken identity, clue expiry, investigation, a group vote, delayed reports, dialogue attribution, cast movement and a fork before recognition.
