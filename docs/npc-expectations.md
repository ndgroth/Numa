# What another character expects

An observer can leave several encounters unsettled. Two signs can encourage an approach. A third can make the same person hesitate, even while the earlier signs still matter. A later correction can change the next reply while the earlier decision stays in the journal.

## Authoring in Book Studio

For a character who adjusts their behaviour after a third person appears to notice their private aim, see [Concealed motives and adaptive responses](concealed-motives.md).

Open the directed relationship in **Character responses**, select a decision and enable the independent action after the exchange. Choose the actor’s two rated traits, the later encounter, its subject, the delay, and different visible actions and consequences. Then open the panel asking what the actor might come to expect.

1. Write a private hope and a different concern. Explain what this particular person expects from this particular viewpoint. These explanations stay in Studio. Keep them out of action text, dialogue and the later personal choices.
2. Select two to eight actions in chronological order, one per later scene. Include at least two independent observations. Use the available outcomes to quote the visible gesture exactly, in 6–240 characters. The same actor must be a cited observer. A private thought, spoken claim or participation decision cannot supply this signal.
3. Give each observation a weight from 1 to 3. Set the number of story minutes it takes to lose one point. Each observation ages from the time the actor saw it. The original response can have its own, earlier expiry.
4. Choose how each gesture matters using the effects below. Use an earlier **row number** when correcting or repairing one specific interpretation. For a repair, leave weight at 1. It adds no new evidence.
5. To give uncertainty its own outcome, author a third visible response and a distinct later choice. It needs conflicting expectations before the decision or a separately supported desire and inhibition. Leave time to witness the evidence before the actor chooses. The reader can leave, skip evidence or act differently.

| Effect | What happens when witnessed |
|---|---|
| Supports the hope | Adds an independent reason to pursue the aim. |
| Supports the concern | Adds an independent reason to hold back. |
| Counterevidence | Retires the named reading and starts a fresh, opposite one at the new weight. |
| Repair | Settles the named reading while leaving the others intact. |

If the earlier reading was never formed, has faded or has already changed, a targeted correction has no effect. To settle a reversal, point to the reversal itself. A repair of the **original triggering exchange** still cancels that development as a whole.

## How play changes

The linked response must have actually occurred. Each later cue counts once and requires the actor’s recorded line of sight. A different identity, a blocked view, an unplayed choice and another person’s recollection provide no evidence. Changes to the cited action, observer or approval require review.

At decision time the actor weighs hope and concern separately, up to four points each. Their difference affects pursuit and restraint in opposite directions. When both survive, a mixed response can compete. A refusal, pressure limit, missing authority, absence or insufficient funds can still prevent an approach. Expectations never confer permission or change what either participant agreed to.

Further evidence can change a later competing response on the same directed tendency. In conversation about the same activity, an unresolved conflict can lead to asking for evidence. Concern can lead to weighing risk. Hope can lead to clarification. The ordinary conversation rules and boundaries still apply.

The actor’s interpretation is reconstructed from up to 4,096 saved turns on this route. Forking before a cue removes its influence. The edition carries the action references and rules. Private predictions and trait wording stay outside reader history and provider requests.

## Verification

This feature requires edition format 52. Existing development plans without expectations retain their earlier format. After a normal Debug build run `dotnet run --no-build --project tests/Numa.Checks -- --motive-development`. The independent studio fixture covers different decisions from the same opening, unseen gestures, counterevidence, partial repair, identity, fading, response expiry, refusal, forks and later consequences.
