# Character initiatives, identity and conversation

Format 11 adds optional `world.social` rules on character scenes. Studio proposes them during world preparation and checks each proposal against the local manuscript excerpt. Review the quotation, the distinction between source and inference, and the proposed reaction. Published editions keep the rules. The draft keeps the citations.

## Give someone an objective

Each entry in the draft's `world.social.conversations` array has the same citation wrapper as other world rules. In this example the speaker can raise the subject even when the reader chooses an unrelated activity.

```json
{
  "basis": "inferred",
  "evidence": {
    "paragraphId": "p18",
    "quote": "In two minutes the clerk would ask for the ledger back."
  },
  "rule": {
    "key": "recover-ledger",
    "topic": "the ledger",
    "goal": "Recover the ledger before closing.",
    "delay": 2,
    "beats": [
      {
        "speakerId": "clerk",
        "toId": "visitor",
        "form": "say",
        "text": "May I have the ledger back?"
      }
    ]
  }
}
```

Choose one trigger per conversation.

- A **goal** belongs to the first speaker. It becomes active when its requirements hold. Its optional delay runs in story minutes. On the next eligible turn in this encounter the character can initiate the exchange. A blocked speaker can wait. Losing a prerequisite abandons the current objective.
- **whenAddressed** starts a prepared response when the reader speaks directly to this participant. The rule applies to contact in general. It does not interpret the reader's words.
- **actionId** binds to the exact label of a local choice in Studio and the resolved action ID at publication. It can supply a response to a specific decision.

Use `afterDevelopment` for one of this actor's local thresholds, `believes` for a received account, or `requires` for the actor's current attitude toward a subject. The highest eligible `priority` goes first, with edition order breaking ties. A single exchange can run per turn. Two separate rules can represent alternative objectives. A completed rule runs once unless `repeat` is true. Other locations and independent branches retain their own audiences.

For an off-screen decision, a [scheduled plan](character-development.md#give-another-actor-alternatives) can set `relationshipRequires` on an option. It checks the planning actor's own relationship. A conversation alone never transfers an object or spends a resource. Author those consequences separately.

## Change a character's identity or abilities

Use a [development track](character-development.md#define-a-change) to express a change caused by learning, equipment or a condition. A cited entry in `world.social.profiles` binds `actorId` and `track` to a short `detail` that this character can know about themselves. Set `below` to true for the earlier stage. An active profile can replace that actor's `communication` or the viewpoint's `capabilities`. Include the full replacement for any component that changes. Omitted components retain the scene's profile.

The current state governs spoken languages, comprehension, gestures, custody and storage rules. Changing a description alone does not grant abilities. Use track gates for additional book-specific choices. Bind a shift in every encounter where it applies, using the same stable actor and track key. A later change of language cannot translate a previously unheard or unintelligible line.

## Write the exchange

Use up to eight beats. Each names a present `speakerId`, a different `toId`, a `form` and `text`. Leave the reader's lines to the reader. Write spoken text without quotation marks. For `gesture` and `silence`, supply a complete observable sentence. Both need a sightline and neither can carry a spoken claim. Spoken forms include `say`, `indirect`, `interrupt`, `overlap`, `whisper`, `hesitate`, `strain` and `shout`. The text preserves its reading order. Interruptions and overlap carry delivery markers for playback.

A speaker and intended listener must share a language the viewpoint understands. Other characters remember only what they can perceive. An actor joining the exchange must have perceived the preceding beat. If a necessary beat cannot occur, the engine discards the entire proposed exchange and tries the next eligible one. A prepared reply takes precedence over a generated reply.

## Change an attitude

Each listener has a separate history for each subject. Trust and reputation range from −10 to 10. Suspicion and loyalty range from 0 to 10. All start at zero. A `requires` object such as `{"subjectId":"clerk","aspect":"trust","minimum":1}` checks the initiating actor's attitude. A cited entry in `world.social.requirements` uses that same object alongside a local `actionId` to check the reader's attitude. Keep an unguarded path forward.

A cited `world.social.experiences` entry links an existing reader choice to one observer's private reaction. Supply `actionId`, `observerId` and `association`. Each attitude can move by one in either direction. The observer must actually receive a memory of the action. New trust or suspicion can activate that person's next objective.

- **support** and **betray** change the recipient's trust, loyalty and suspicion. Witnesses can remember the exchange without acquiring that personal loyalty.
- **inform**, **deceive** and **correct** affect accounts. Accepted words remain attributed claims. A conflicting correction can raise suspicion toward the previous source. A correction cannot reveal an account the listener never received.
- **persuade** and **manipulate** compare the speaker's trust and reputation, reduced by suspicion, with the line's `resistance`. Loyalty to another person named by `aboutId` can create a conflict. Refused manipulation can cost trust.
- **vouch** and **accuse** can change the listener's view of the person named by `aboutId`. Each understanding witness assesses the claim separately.
- **misunderstoodAs** supplies the addressed listener's private interpretation. **association** records an emotional link to the speaker. Neither becomes another participant's memory.

A following beat can use `ifResponse` to branch on `heard`, `accepted`, `refused`, `conflicted`, `doubted`, `corrected` or `mistaken`. These are authored outcomes of the social rules. The engine does not infer a lie, allegiance or consent from arbitrary free text.

[Social dynamics checks](../tests/Numa.Checks/Core/Characters/SocialDynamicsChecks.cs) cover reviewed import, reader and Studio playback, new objectives, changing profiles, shared and private memories, a corrected deception, conflicting loyalties, retries and forks.
