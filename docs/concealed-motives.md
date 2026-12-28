# Concealed motives and adaptive responses

Format 53 adds an optional plan to an approved character response. A character can have a private purpose and try to give a different impression. One named observer can suspect a discrepancy. The actor has to see something that gives them reason to think the observer noticed.

## Author the exchange

In Book Studio, open the directed relationship under **Character responses**, choose the initial response and enable the independent action after it. Set the later encounter, its subject, the delay and the two ordinary paths. Open **Concealed motive and a possible challenge**.

1. Write a private aim and a different intended impression. Keep both out of visible actions. Select a third person who can watch the initial response and both later exchanges.
2. Quote a visible gesture in the initial response. Use a response without dialogue. The observer has to see the actor make that gesture. Watching the viewpoint’s preceding choice alone gives the observer no such evidence.
3. Choose a later action by the viewpoint and quote the visible phrase in its outcome. This action prompts a reaction from the observer. It must occur before the actor decides what to do. If it happens in the decision scene, choose a local action that finishes before the deadline.
4. Write two distinct reactions without dialogue. The observer challenges the impression if they noticed the earlier gesture. Otherwise they make an ordinary gesture. Write something the viewpoint can actually see in either case. Enable the possible false alarm only if the ordinary gesture could plausibly look like a challenge.
5. Choose a corrective action after the first exchange. Cite its outcome and write a distinct visible acknowledgment by the observer. Set the number of story minutes for which the actor remains guarded after seeing a challenge.
6. Fill in the **Guarded action** path and its own later personal decision. It can cost time, resources, trust or reputation. It competes with stepping back. The ordinary pursuit and any mixed response remain available only when the actor has no active alarm.

Use exact cues of 6–240 characters. The two later actions must be observable decisions on the same route. A private thought, message, participation decision or conflicting scripted reply cannot serve as one of these actions. The actor and observer must both be listed as able to watch them. Actual presence, recognition and sightlines are checked again during play. Changes to the cited choices, participant evidence or relevant sightlines require review.

## What each person can know

| What happened | Observer’s response | Actor’s later options |
|---|---|---|
| Both saw the relevant gestures | Challenges the impression | Guarded action or restraint |
| The observer missed the initial gesture | Ordinary reaction | Ordinary decision |
| The actor misread that ordinary reaction | Ordinary reaction | Guarded action or restraint |
| The actor missed the challenge | Remains suspicious | Ordinary decision |
| Both saw the corrective exchange | Acknowledges the correction | Ordinary decision if still pending |
| The actor missed the acknowledgment | The observer’s concern is settled | Guarded until the alarm expires |
| The reader skipped the action prompting a reaction | No challenge or acknowledgment | Ordinary decision |

The observer’s own conversational response can seek evidence while suspicious or clarify after a correction. The actor’s alarm can make them weigh risk and change which later approved reply wins. A false alarm changes the actor’s behaviour without giving the observer suspicions they never formed.

An alarm never grants authority or consent. Refusal, withdrawal, pressure, location, practical costs and the original response’s expiry still constrain the decision. A correction after the initiative can affect future responses while leaving earlier conduct and expense in history. The reader can earn the later personal choice only from observing the actual outcome.

## Privacy and verification

The private aim and intended impression stay in Studio. The edition contains the reviewed public gestures and their conditions. Saved turns record who saw the viewpoint’s action separately from who saw the reply. The engine reconstructs the two interpretations from the same route’s evidence within the existing 4,096-turn history limit. The reader journal shows visible outcomes and earned choices. The provider cannot replace the cited gestures.

After a normal Debug build, run `dotnet run --no-build --project tests/Numa.Checks -- --motive-development`. The independent portrait-studio fixture varies individual sightlines, the false alarm setting, timing, funds, refusal, repair, skipping and replay. It checks the resulting initiative, later dialogue, menu and typed choices, private data boundaries and reader journal.
