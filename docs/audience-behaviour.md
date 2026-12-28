# How an audience changes a character’s decision

Format 54 lets a character adapt a later initiative to the particular people they can recognise at the moment of decision. Someone can see the actor without the actor noticing. Someone else can hear an ordinary voice through a gap while missing a gesture. A listener’s own memories stay private.

## Author the decision

In Book Studio open **Character responses**, choose the directed relationship and approve a response with an independent action. In the later encounter open **Who can change this person’s decision?** Select up to four conditions. Each needs a third person cited in that encounter and an exact phrase of 6–240 characters naming them. Each person can have different conditions. Use each pairing of person and condition once.

| Condition | Evidence available to the actor |
|---|---|
| Present | The actor sees and recognises the person, who is currently present. |
| Watching | The person can see the actor, the actor can see them looking, and their attention is open or ordinary. A concealed gaze can still witness an action. |
| Earshot | The actor sees and recognises a person within reach of ordinary speech. Glass, distance, distraction, barriers and noise can change the result. This check grants no understanding of words. |
| Familiar with the subject | The actor recognises a person with whom there is evidence of a complete exchange on this activity. This can be a directly received account, a complete statement the actor overheard, or the actor’s own evidence of addressing that listener. A fragment or someone else’s private receipt is insufficient. |

Select **Hold back** to limit the actor to the existing restraint path. **Reveal** and **Divert** each use a separate visible action and a later personal choice, entered below the audience rules. Give each path distinct wording. The actor can still reconsider, and a disclosure can still be unaffordable. The action describes only what a witness could observe. It cannot confer permission or give a character an unspoken fact.

When several conditions match, holding back takes precedence. An active alarm from a [concealed motive](concealed-motives.md) comes next, then diversion, then disclosure. With no match, the ordinary paths remain available unless **Hold back unless a condition matches** was selected. A refusal, excessive pressure, missing authority or insufficient resources can rule out the proposed approach.

## Follow the consequences

The actor evaluates the live cast and conditions when their initiative is due. A departure before that minute can change the result. The viewpoint’s identification of a bystander and the actor’s identification of that person are separate. A person watching secretly can witness the actual outcome and experience its authored effects. A bystander’s ability to see the actor is independent of their sightline to the viewpoint.

Only the selected action spends resources or changes trust and later behaviour. Only a witnessed result unlocks its corresponding personal choice. The decision journal uses the existing relationship receipts. Forking restores the earlier evidence and balance. Changes to the relevant sightlines, participants, senses or approved choices require review.

## Verification

After a normal Debug build run `dotnet run --no-build --project tests/Numa.Checks -- --motive-development`. The independent portrait-studio fixture varies individual sightlines, concealed attention, a glass partition, a named person’s departure, direct and incidental hearing, actor-specific recognition, refusal, cost, forks and later choices.
