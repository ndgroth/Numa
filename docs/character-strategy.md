# Teamwork, reputation and relationship history

Open **Explore → People**, choose a person, then select **Relationship history**. For example, filter for **Open questions** to find what someone is waiting for you to answer. Use **Read this turn** to review the circumstances. **Back to profile** returns to the person's other details. Browsing leaves your place in the book unchanged.

The first three batches apply to editions with the corresponding authored roles, conversations, predictions or strategies. The fourth also works in a source reading with attributed dialogue.

## Batch 1 · Working together

1. **Recognize each other.** A character who mistakes the other participant for someone else cannot negotiate a team role with them. A worker can still act alone on an existing assignment.
2. **Check a handoff.** The worker, substitute and partner must be able to communicate directly. The substitute and partner must be willing to cooperate with the requester and each other.
3. **End the job when releasing the promise.** Saying “I release you from the promise” or “Je te libère de ta promesse” also closes open roles tied to that agreement.
4. **End the promise when calling off the job.** If the person expecting the work withdraws through a team action, the linked commitment leaves the active agenda.
5. **Keep the worker's own account.** A partner can call off a job they believe is pending. Work the worker already completed or sabotaged in private stays in their account. The withdrawal reveals no hidden result.

## Batch 2 · Whose word counts

6. **Let an ally hear praise.** Loyalty can make an accusation harder to accept. It no longer makes a recommendation harder to accept.
7. **Count a source once.** Repeating the same accepted claim about the same person and topic adds no further points for that listener, even within one exchange or after a reload.
8. **Trace a relay.** A character passing on the same evidence carries the original source. Two independent endorsements can still change a decision that requires more support.
9. **Replace a changed opinion.** If one source reverses position, the listener replaces that source's contribution. The record tracks the amount that actually changed within the score limits.
10. **Undo a disproved claim.** When a listener recognizes a correction contradicting the earlier report, the matching contribution is withdrawn. People out of earshot keep their own accounts. Older saves retain scores whose source was never recorded.

## Batch 3 · Learning from results

11. **Use evidence available at the time.** Future predictions, reminders and results cannot revise a current estimate. Scheduled decisions record the odds available when they run, even during a long wait.
12. **Recognize help.** If another person already fixed the problem, subsequent personal success receives the existing assisted credit of 55%. An independent recovery after failure earns 90%. These weights adjust the observer's prediction.
13. **Keep earned credit.** Someone else repeating work already done cannot downgrade an observed personal success. Another failure can reopen the question within the original observation window.
14. **Make evidence distinguishable.** Edition validation flags different outcomes that look identical to the observer in the same scene. Give a reminder and an intervention distinct witness descriptions. When the observer performs the action, its choice label supplies the distinction.
15. **Check the strategy clock.** A later step, cost or invitation cannot advance an earlier tactic, consume its budget or rule out an otherwise available delegate.

## Batch 4 · Following one person

16. **Review one timeline.** Speech, relationship notes, outstanding questions, agreements and correspondence appear together in story time. Only records attributed to the selected name and available to the current viewpoint qualify.
17. **See how far back the dialogue goes.** The summary counts visits and chapters in which you heard the person speak. It labels the earliest loaded visit while more dialogue is available. Select **Oldest first** to reverse the order.
18. **Narrow the history.** **Type of interaction** offers the categories present for this person. **Open questions** distinguishes what you asked from what you still need to answer.
19. **Search earlier visits.** Search by words, label or place. Accents, straight or curly quotes and dash styles can vary. Each page shows up to six records. **Include earlier visits** checks twelve more visits for dialogue and keeps the filters. Other records use the existing notebook's retention limits.
20. **Read the source.** **Read in context** opens the page containing the selected spoken line, even when it came before an arrival. For other records, **Read this turn** opens the recorded turn. An inferred deadline without a recorded scene has no passage link.

## Verification

The local edition checks compare every attributed line in the sample with the conversation index and reopen a source passage for each speaker. A returning speaker is heard on at least two visits.

| Source reading | Lines | Speakers | Returning speakers |
|---|---:|---:|---:|
| Gold Rush 3.0.7, first 12 chapters | 150 | 17 | 4 |
| War and Peace 1.3.1, first 35 chapters | 331 | 29 | 17 |

Run the focused checks from the repository root with restored dependencies. The last two commands also use the local development editions.

```powershell
dotnet build Numa.slnx --no-restore -warnaserror
dotnet run --project tests/Numa.Checks --no-build -- --character-strategy
dotnet run --project tests/Numa.Checks --no-build -- --current-edition
dotnet run --project tests/Numa.Checks --no-build -- --reader-history
```
