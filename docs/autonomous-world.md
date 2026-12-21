# Story time, independent actions and reader requests

See [Independent conversations](independent-conversations.md) for shared availability, decisions about whom to ask, and what a viewpoint can hear and remember.

## What the tests demonstrate

The [chapter 84 travel check](../tests/Numa.Checks/Application/Reading/GeographyChecks.cs) starts the clock when Max checks the rota. An immediate cab ride to the clinic and back takes 24 minutes. Reception closes at minute 25. Waiting at the clinic adds 15 minutes, putting the return at minute 39. The van leaves at minute 36. A handoff finishing at 35 succeeds. At 36 it is interrupted.

The [handoff trial](../tests/Numa.Checks/Playtests/GoldRush/GoldRushHandoffChecks.cs) loads the latest authored package on disk and changes a copy in memory. The proposed request, broken promise and Karla's action are test material. They have not been added to the published novel.

| Earlier choice | What happens while Max is away | Evidence on return |
| --- | --- | --- |
| Ask Karla while she trusts Max | At minute 30 she puts the bags out. The missed-collection event is cancelled. | Her initials on the rota and the note about three bags |
| Break a promise in her presence, then ask | The relationship requirement fails. The van leaves at 36. | A missed collection and the late work option |
| Say nothing | No request reaches Karla. The van leaves at 36. | The same late option, with no record of a request |

At the clinic Max still has the old rota in all three readings. On return an authored observation updates his knowledge, including when the arrival coincides with the deadline. The [independent handoff checks](../tests/Numa.Checks/Core/World/AutonomousHandoffChecks.cs) separately cover posted messages, assigned work, a contested van space, eyewitness evidence, a later report and inspection.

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
