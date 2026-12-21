# Recruiting allies and following shared dialogue

Open **Explore → People**, choose a person, then select **Shared dialogue**. Choose a second speaker and open **Filter shared dialogue**. To find a passage where both people ask questions, set **Question by** to **Both speakers**. **Read in context** opens the recorded passage without advancing the story.

The first three batches depend on the edition's authored strategies, confidential messages and autonomous initiatives. The fourth works wherever the reading contains attributed speech. It uses only the current viewpoint's visible text.

## Batch 1 · Recruiting an ally

1. **Choose whom to ask.** A planner considers their own trust, loyalty, suspicion and resentment before recruiting a helper. The same willingness rule also governs cooperation on an ordinary team assignment.
2. **Let the helper decide.** The helper's private opinion can stop recruitment when the invitation runs. The planner cannot read that opinion while considering possible approaches. An eligible alternative, such as doing the job alone, can still proceed.
3. **Check recognition both ways.** A mistaken identity on either side can prevent recruitment. The engine considers recognition evidence up to the story minute when the invitation happens.
4. **Require a successful exchange.** A rejected, misunderstood or unheard request cannot trigger an automatic promise of help. If the exchange fails, provisional statements and reactions stay out of both characters' memories.
5. **Reconsider before starting work.** Betrayal or reconciliation between the invitation and the first task can change the helper's decision. Once the helper starts, their subsequent strategy belongs to them.

The [depot scenario](../tests/Numa.Checks/Core/Characters/LearningStrategyChecks.cs) exercises both characters' decisions, an alternative route and a later change of loyalty.

## Batch 2 · Keeping a confidence

6. **Decide whether to promise secrecy.** A recipient who distrusts the writer can withhold automatic acceptance. Authored refusals and choices made directly by the reader remain available.
7. **Choose a recipient for a relay.** A confidant can accept a promise and still decline to forward the information automatically to someone they distrust.
8. **Retire stale tips.** Expiration or a correction learned by the confidant stops a new local decision or anonymous relay based on the old tip. A writer can still inspect evidence of an earlier decision.
9. **Check the wording before forwarding.** An anonymous copy requires a remembered attribution and must omit the writer's known name. The check compares normalized words. It cannot infer every nickname or indirect clue to identity.
10. **Trace a breach through intermediaries.** When a signed copy returns through unchanged forwards, the writer can identify the original breach after understanding both the copy and the promise. A reply, changed wording or an anonymous link breaks the chain. The existing limit is 16 links.

The [mail scenarios](../tests/Numa.Checks/Core/Dialogue/StagedMailChecks.cs) and [confidentiality scenarios](../tests/Numa.Checks/Core/Dialogue/Dialogue23Checks.cs) cover distrust, expiry, forgotten attribution, corrections and evidence arriving before confirmation.

## Batch 3 · Competing goals

11. **Try again after losing a slot.** An autonomous initiative with a positive grace period can try again from the next story minute. Earlier committed work and authored priorities still determine who gets the resource first. Zero grace keeps the original cancellation behaviour.
12. **Find a time when people can meet.** The next opportunity accounts for the actor, a required source or the participants in unconditional dialogue. Conditional replies are checked when the story selects them.
13. **Reconsider the plan.** A postponed character weighs the alternatives again when the new opportunity arrives. A change of trust can shift the request to another source. A question answered in the meantime can end the search.
14. **Keep the original deadline.** Repeated losses do not extend the window. An initiative can postpone up to eight times and a missed opportunity grants no result.
15. **Preserve the wait.** Saving, reloading or branching keeps the postponements known at that point. A long wait and equivalent shorter waits can reach the same result.

The [contested resource scenarios](../tests/Numa.Checks/Core/World/AutonomousHandoffChecks.cs) and [initiative scenarios](../tests/Numa.Checks/Core/Characters/InitiativeChecks.cs) exercise repeated losses, different shifts, missed deadlines and changing evidence.

## Batch 4 · Following a pair of voices

16. **Find recurring speakers.** The list ranks voices by distinct shared visits, then by the number of shared passages. Each pair must follow one another at least once within a passage. **Include earlier visits** adds up to twelve visits while preserving the selected pair and filters.
17. **Separate pairs from groups.** Choose **Just these two voices** or **Three or more voices**. A new turn, an arrival, correspondence or three intervening blocks without speech end a passage. The count describes attributed voices and makes no assumption about silent witnesses.
18. **See who spoke first and who asked questions.** The header identifies the earlier of the two voices. Question counts cover spoken lines containing a question mark. Each line counts once. With a question filter, the preview shows the question unless a word search selects another line.
19. **Search both sides together.** Enter different terms for the two speakers. Both must occur in the same passage. The search tolerates variations in accents, quotes and dashes. Speech tags, narration and a third person's words cannot satisfy a speaker's search.
20. **Return to either line.** The preview puts the two selected lines in reading order. When they fall on separate pages, use the speaker buttons in **Read in context** to move between them. The book's reading position stays unchanged.

### Edition checks

The [shared dialogue checks](../tests/Numa.Checks/Web/Shared/SharedDialogueChecks.cs) compare the pairings in both directions against speaker changes in the conversation index. They also verify both source paragraphs for each sample. A pair counts once even if the speaking order changes. The last two columns can overlap.

| Source reading | Distinct speaker pairs | Pairs across multiple visits | Pairs heard in groups |
|---|---:|---:|---:|
| Gold Rush 3.0.7, first 12 chapters | 14 | 3 | 9 |
| War and Peace 1.3.1, first 35 chapters | 32 | 5 | 19 |

Run the focused checks from the repository root with restored dependencies. The final two commands also use the local development editions.

```powershell
dotnet build Numa.slnx --no-restore -warnaserror
dotnet run --project tests/Numa.Checks --no-build -- --character-alliances
dotnet run --project tests/Numa.Checks --no-build -- --current-edition
dotnet run --project tests/Numa.Checks --no-build -- --reader-history
```
