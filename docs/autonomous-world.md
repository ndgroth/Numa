# Story time, independent actions and reader requests

See [Independent conversations](independent-conversations.md) for shared availability, decisions about whom to ask, and what a viewpoint can hear and remember.

## A reputation across the book

Two people can meet again after many chapters with different memories of what happened. When a third person reports another act of help, the listener can weigh it alongside the first one. Each act needs its own observation and report. The listener reconsiders whether the earlier account remains credible when making the new decision. Pressure, distrust and the current situation can still outweigh that evidence.

A visit to a different place no longer ends the search for a later trace. The importer looks up to 48 scenes ahead on the same viewpoint's route and stops at the first return to the site. It cannot skip an intervening return simply because a more convenient scene appears later.

Run `--whole-book-social` for repeated encounters, evidence expiry, intervening chapters, rival groups, review priorities, continuity after reload and the private social network view.

## How help can reach another person

Suppose one character gives a second person a turn at a machine. In a later encounter the second person can describe the favour to a third person who was elsewhere. The report needs the actual event, an eyewitness memory and accepted cooperation. The witness can withhold the account, and a private, expired, corrected or misattributed memory cannot start it.

Hearing the account and believing it are separate. A credible account can improve the listener's opinion of the helper. The listener reconsiders that account when deciding whether to help on a shared project. Distrust, a conflicting account, pressure or a new signal can change the decision. A new alliance still requires the other person to accept by acting. No one gains friends solely because two other people cooperated.

The characters can act while the reader is elsewhere. Only a present observer who actually heard the exchange can recall it as speech. A later sign of the work can open a different one-use action even for someone who missed the conversation. Taking control of either speaker cancels the independent exchange.

Run `--social-circle` for witnessed help, withholding, disbelief, authored misunderstanding, a different later winner, one-use evidence, control of the speakers, private review and save recovery.

## Character development across encounters

When two opportunities are linked by the edition, a character who succeeded may make room for the other person. Someone who missed out can try a new approach. A person who helped the other last time can seek their own turn. These plans form when the earlier encounter finishes, before either character needs to know what opportunity might come next.

In free play, a new signal, pressure, mistrust or an obligation can change how a person acts. If the former helper sees the other person return a favour, their trust may grow. If they see the beneficiary take both opportunities and withdraw from the later contest, their loyalty may fall. Choosing to help a second time preserves that distinction. Only the observer's own attitude changes through this reassessment. Mutual support still requires independent acceptance.

The reader can stay, leave or continue without encouragement. A character who misses the result has no plan based on it. The later trace still requires a genuine claim and discovery by the returning viewpoint. Saving midway through a decision or returning to an earlier branch preserves that reading's history.

Run `--character-development` for the two encounters, a reversal of priority, unobserved results, trust, loyalty, alternative outcomes, invalid editions, private review and recovery.

## Competing character ambitions

Two people can have different plans for one available turn at a fixed resource. The manuscript must establish who gets the first chance. Entering the scene starts the clock. In a free reading, the reader can encourage one person or wait. A gesture affects a character only if they witness it. Their own relationship with the reader, loyalty to the other person, pressure and live obligations can affect what they decide.

The person with the first chance can claim the opportunity, step aside in support of the other person or give up. The second person acts a minute later. A successful claim closes that use of the resource. Someone who saw an ally start can still help them. An offer alone cannot create a mutual alliance. If one person makes room and the other accepts by acting, both must witness the relevant behaviour and be willing to cooperate for their loyalty to increase.

**Wait until the next decision** advances the visible local clock. The reader can also leave. The actors continue on story time, and the absent viewpoint receives no eyewitness account. On a later visit to the same place the reader can discover the physical result. Only the matching follow-up becomes available, and it can be used once. Taking control of a competitor cancels their pending independent action.

Run `--character-ambitions` for competition, independent help, withdrawal, pressure, missed signals, disclosure, typed actions, save recovery and the private review page.

## Goals across chapters

A character can return to an earlier question in a later chapter. The later decision needs a real consultation by that character, the same topic and a separately supported opportunity to act. A source mention or a visit alone cannot establish that the question was asked. The time limit runs from the original consultation through the later decision, including the final minute. A saved reading preserves the earlier exchange, the new arrival time and any pending decision.

When the time comes, the character weighs the information they have then. With an open question, they can approach a local contact or inspect a visible clue. With a current answer, they can volunteer a permitted account to the contact or keep it private. In free readings, the character's own loyalties, caution and accepted obligations can change the decision. An expired promise, an offer or a private agreement they never witnessed cannot supply that motivation. A preference cannot make a secret report shareable. Passing on an observation does not certify its truth or settle a promise.

The actor can continue while the reader is elsewhere. The reader learns only what they can observe. Taking control of the actor cancels the autonomous decision. When the character appears again in a later encounter, unfinished work on this inquiry at the old location is cancelled. Unrelated characters' plans remain in effect. A separately supported question at the new location can still arise after a skipped conversation, without scheduling the same question twice.

Run `--living-goals` to exercise these rules, including a change during the wait, a second later encounter, off-screen action, a skipped question, confidentiality, the deadline and a reload.

## Reactions in a changed history

In [format 39](story-format.md#format-39) a character already present at the intervention can respond to a visible gesture. A direct encounter records what that character saw and how it affected them. Their revised aim is a private editorial interpretation. The engine schedules a reviewed independent action one story minute later. Seeing the result requires staying to observe it. Leaving allows the other character to act without giving the viewpoint a sighting. Skipping the encounter creates neither the memory nor the action. Both ways of resolving the original dilemma remain open.

## Character psychology

In [format 38](story-format.md#format-38), a voluntary response can draw on the speaker’s own experience of the person they are addressing. A character can feel loyal and suspicious at once. They may weigh the risk before responding, ask for evidence when motives conflict, or explore options after an emotional encounter. A present obligation, an unaccepted offer and an expired commitment have different effects.

The engine checks the specific witnessed action and its matching emotional record. A settled memory, a confidential account, a message from someone else or an unrecognized identity cannot supply that reaction. Recent conversational pressure has a short window. Relationships, commitments and emotional records are considered within the last 4,096 entries of their respective histories. A character’s private explanation is absent from the reader and the writing provider.

For already eligible competing plans, the actor can reconsider whom to help, whom to ask or when to inspect something personally. Support for two people can pull in opposite directions. The engine considers current evidence when the plan comes due. A preference cannot make a forbidden action available, fund an unaffordable plan or replace the reader’s decision. A reader who returns later can discover an observable result where the edition supports it.

Run `--character-decisions` to exercise these rules, including a change while a plan is pending, an alternative that skips the encounter, conversation by typing or menu, and a save resumed before the outcome.

## What the tests demonstrate

The [chapter 84 travel check](../tests/Numa.Checks/Application/Reading/GeographyChecks.cs) starts the clock when Max checks the rota. An immediate cab ride to the clinic and back takes 24 minutes. Reception closes at minute 25. Waiting at the clinic adds 15 minutes, putting the return at minute 39. The van leaves at minute 36. A handoff finishing at 35 succeeds. At 36 it is interrupted.

The [handoff trial](../tests/Numa.Checks/Playtests/GoldRush/GoldRushHandoffChecks.cs) loads the latest authored package on disk and changes a copy in memory. The proposed request, broken promise and Karla's action are test material. They have not been added to the published novel.

| Earlier choice | What happens while Max is away | Evidence on return |
| --- | --- | --- |
| Ask Karla while she trusts Max | At minute 30 she puts the bags out. The missed-collection event is cancelled. | Her initials on the rota and the note about three bags |
| Break a promise in her presence, then ask | The relationship requirement fails. The van leaves at 36. | A missed collection and the late work option |
| Say nothing | No request reaches Karla. The van leaves at 36. | The same late option, with no record of a request |

At the clinic Max still has the old rota in all three readings. On return an authored observation updates his knowledge, including when the arrival coincides with the deadline. The [independent handoff checks](../tests/Numa.Checks/Core/World/AutonomousHandoffChecks.cs) separately cover posted messages, assigned work, a contested van space, eyewitness evidence, a later report and inspection.

## Reports between characters

In [format 37](story-format.md#format-37), a character can decide to pass on a report while the reader is elsewhere. The edition specifies an opportunity. The reading supplies the actual information, who is present and who is willing to speak. A successful transfer requires a current, shareable account and an available listener. A confidential statement, a partial hearing or an encounter the reader took over cannot authorise the next link.

An account can pass through at most four senders. A speaker cannot send it back around its own route or use a question to bypass the limit. Copies retain their common origin. A corrected version can travel separately, but a pending report cannot silently substitute a new account for the one that prompted it.

When two options compete, the actor compares their own trust, loyalty, suspicion, resentment and reputation evidence for both people. The adjustment is bounded to ten points in either direction. A neutral alternative can win. An act of support can strengthen the recipient’s allegiance and a later betrayal can change which option wins. Other characters do not acquire that opinion by being present.

Returning to a scene reveals only independently observable consequences. The reader can ask about a report subject visible in the passage. The person answering can give their own version without revealing the identities of private intermediaries.

## Decisions after an initiative

In [format 36](story-format.md#format-36), an unanswered question can lead to another decision. A character could ask a second person, inspect a local record or request help with a task. They weigh the feasible methods again when the next decision is due. A helper can decline, and a reader who takes either role retains control. A question that was never delivered cannot recruit anyone.

Each delay begins at the preceding event’s actual time. A long wait can cover several attempts. Saving halfway through leaves later decisions pending. If an answer arrives independently in the meantime, the unanswered branch no longer runs. If an earlier answer expires, a pending action that depends on having that answer loses its basis. Returning to a place does not restart a completed permanent plan.

The reader can hear a conversation only if present and able to understand it. Returning later can reveal separately supported physical consequences. It does not replay private speech. The independent character’s account can still affect a later conversation.

Use `--agency-goals` in Numa.Checks for the import, Studio and play checks. The independent scenario compares a single long wait with a split wait, reload, skipped encounter, alternative tactic, accepted and refused help, a confidential source, a lost receipt and role changes.

## Authoring in format 25

A local action can trigger an initiative when the actor hears a request. Supply an audible action with attributed speech by the current viewpoint. Cite the exact words inside that span in `initiative.request.evidence`. The speaker and listener must be able to communicate. Presence, language, hearing and attention are checked when the request is made. A private thought cannot trigger it.

Use `relationshipRequires` for a minimum standing. The optional `initiative.request.declineAfterBreach` rejects a known broken or overdue obligation from the requester to the listener. When the decision comes due, the engine rechecks duties, prerequisites and the actor's willingness. A reader who has taken that role retains control. A message sent to another location follows the existing correspondence rules.

An event discovery may specify `sense` as `sight` or `hearing`. Set `interrupt` to true for evidence that should stop a wait or timed task when the viewpoint first perceives it. A traveller does not witness a remote change en route. A location can repeat an explicit `observe` change on return without repeating a material effect such as a payment.

## Order, saving and shared readings

Events run in story time. Opening a menu, turning a screen page, reopening a save and leaving the app closed do not move the clock. Earlier events resolve before a long action finishes. The queue orders entries by due minute, then descending priority, trigger revision and insertion order. A finishing job precedes ordinary contested actions, which precede independent initiatives and missed-arrival checks. An event records its resolution order separately from its position in the causal history.

Each internal batch processes at most 64 queue entries. The enumerator retains pending work, resource claims and observations between batches. A turn drains these batches before exposing a new reading. The store saves the completed turn, resolved outcomes and future events together. No partial turn is published. A retry from the preceding save can recompute uncommitted work. The [queue checks](../tests/Numa.Checks/Core/Planning/EventAdvanceChecks.cs) suspend twice across 131 entries, reload a pending child, compare retries and rewind to earlier revisions.

Read Together uses the shared route. An occupied seat must make its own decision. A vacant seat uses its authored default or the route's first choice. Seat and vote versions reject submissions from stale tabs, including after a withdrawal or switch. The [shared checks](../tests/Numa.Checks/Web/Shared/SharedAutonomyChecks.cs) use an in-memory store.

## Requests in English and French

[Request capture](../src/Numa.Core/Actions/Intentions/ReaderIntentions.Capture.cs) preserves the original words, actor, addressee or object, purpose, method, exclusions, condition, fallback, stopping point and an eligible earlier action where applicable.

- “If Karla is alone, ask her about the letter without showing it. Otherwise wait.”
- “Si Karla est seule, parle-lui de la lettre sans la lui montrer. Sinon, attends.”

Both preserve the condition and the restriction on showing the letter. Quoted dialogue remains speech. Ambiguous pronouns and concealed identities stay unresolved. The reader stops if it cannot establish a condition or honour the full request. It cannot silently execute the first clause or spend a turn on the fallback. The reader can now choose an offered interpretation, revise the request or cancel without spending a turn. See [the bilingual checks](agency-evaluation.md).

## Run offline

The checks select the newest numbered package in each external book directory. The local development package and the live catalogue may have different edition numbers.

```powershell
dotnet build Numa.slnx -warnaserror
$checks = 'tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll'
dotnet $checks --autonomous-world
dotnet $checks --current-edition
```
