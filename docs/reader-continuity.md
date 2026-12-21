# Following people, promises and discoveries

## Batch 1 · Ask about deadlines

On **Read**, ask a question in English or French using **Write your own action** below the text. A question records a recall turn without advancing the story clock. The answer uses commitments known to the current viewpoint and preserves the wording of the original terms.

| # | English | Français |
|---|---|---|
| 1 | What’s due now? | Qu’est-ce qui est dû maintenant ? |
| 2 | What is due in the next 30 minutes? | Quels engagements arrivent à échéance dans les 30 prochaines minutes ? |
| 3 | Which commitments are due next? | Quels engagements arrivent à échéance en premier ? |
| 4 | Which promises have no deadline? | Quelles promesses n’ont pas d’échéance ? |
| 5 | Which outcomes are still unconfirmed after the deadline? | Quels résultats restent à confirmer après l’échéance ? |

The time window accepts 1 to 1,440 story minutes. At 10:00, a 30-minute window includes deadlines after 10:00 through 10:30. **Due now** covers 10:00 itself. **Due next** includes ties at the earliest deadline, including the current minute. Answers show up to eight distinct entries within the recall text limit. Open the calendar for the full list.

Undated promises exclude pending offers. When a deadline passes and the viewpoint has no evidence of what happened, the outcome can remain unconfirmed.

## Batch 2 · Review commitments in the calendar

Open **Explore → Calendar → Filter commitments**. The filters work together and the count shows how many entries match.

6. **Person** narrows the list to a named participant.
7. **Commitment type** separates your duties, promises to you, pending offers, overdue items and outcomes to confirm.
8. **Who needs to answer** separates offers waiting for you from those awaiting someone else. Filtering also brings eligible responses to matching offers into the limited action list.
9. **Deadline** shows past, current, upcoming or undated entries. An unconfirmed outcome can also be past its deadline.
10. **Review this agreement** opens the recorded steps beneath that commitment. You can compare the original proposal with later changes before choosing a response.

## Batch 3 · Find people and earlier encounters

Open **Explore → People**. Select a person to see the questions, commitments and encounters linked to them.

11. **Find a person** searches names and descriptions. Typing `andre` finds `André`.
12. **Open questions** distinguishes questions you need to answer from those you asked.
13. **Only people with open commitments** narrows the directory to people involved in outstanding duties or offers.
14. **Encounter chapter** and **Encounter place** must match the same encounter. A line spoken just before arriving belongs to the place you left.
15. **Older encounters** pages through a profile in groups of 12. **Check older dialogue** scans up to 12 more recorded visits for speakers. Letters stay in correspondence. **Show all encounters** clears the chapter and place filters.

## Batch 4 · Resume with Previously…

Open **Previously…** during a reading. Follow-up links appear when the relevant information is available to the viewpoint. Opening the notebook from the recap takes no turn.

16. **Open commitments** highlights the nearest deadline and counts commitments due together. **Open calendar** shows the details.
17. **Correspondence** shows when replies to sent messages are due without quoting the messages. **Open correspondence** takes you to the mailbox.
18. **Recent encounters** links back to a person's profile and identifies the earlier visit.
19. **Waiting for your answer** and **Questions still open** link to known participants so you can review the conversation.
20. **Recent discoveries** shows the earlier turn and its recorded chapter and place when available. Choose **Open discoveries** to investigate further.

## Checks

From the repository root with dependencies restored, run the focused offline checks.

```powershell
dotnet build Numa.slnx --no-restore -warnaserror
dotnet run --project tests/Numa.Checks --no-build -- --reader-continuity
```

With the development books installed, use `--current-edition` for Gold Rush, `--reader-history` for longer histories including War and Peace, `--reply-scenes` for conversational responses and `--reading-review` for commitment and correspondence visibility.
