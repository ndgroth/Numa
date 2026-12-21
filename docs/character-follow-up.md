# How characters follow up on messages, questions and promises

Open **Explore → Conversations → Follow an exchange** to review dialogue you have already reached. Select **Only lines with a question** and choose a speaker. Under **Next speaker**, choose another character or **No other speaker nearby**. You can try this in *Gold Rush* 3.0.7 and *War and Peace* 1.3.1.

The first three batches concern interactive story rules supplied by an edition. The fourth works with attributed dialogue in existing readings. All four use local story data.

## Batch 1 · Letters and calls

1. **Resume an opened letter.** A character can come back to a letter later to understand it. The original read receipt stays in place.
2. **Answer later.** A character can respond to a message they already understood. This leaves the sender’s knowledge unchanged until evidence reaches them.
3. **Check permission before forwarding.** An accepted agreement to protect the writer’s identity can allow an anonymous copy. A refusal or a promise to keep the contents private prevents automatic disclosure. An authored choice to betray a confidence remains a separate decision for the reader.
4. **Reply after forwarding.** An ordinary letter can be forwarded and answered at different times. Repeating the same scheduled action cannot send a second copy. Ignored letters stay closed to later automatic handling.
5. **Observe the clock.** A missed call, access to a physical carrier or an understood message can affect the story only when that information becomes available, even within a single long wait.

The [mail test](../tests/Numa.Checks/Core/Dialogue/StagedMailChecks.cs) opens a letter at minute 1, interprets it at minute 2, forwards it at minute 3 and answers at minute 4. Withdrawing the request after minute 2 stops both later steps. Each step needs an authored initiative and a currently eligible action.

## Batch 2 · Unanswered questions

6. **Allow silence.** A repeatable conversation goal can ask a question once during a visit. More turns in the same scene do not cause repeated prompts.
7. **Keep partial answers.** Giving part of an explanation and then changing the subject preserves the original question. Completing the answer revises the existing evidence once.
8. **Ask for time.** Try “Ask me later.” or “On en reparle plus tard.” The question stays open and the notebook distinguishes a delay from evasion.
9. **Return to the subject.** On a later visit, a character can raise an unresolved question when eligible, after the authored delay. This can happen even if they were unavailable on arrival. A completed answer or refusal closes the question.
10. **Protect a direct reply.** Another character’s independent goal waits while you respond. An authored acknowledgment can still follow your answer.

The [return visit test](../tests/Numa.Checks/Core/Dialogue/OpenQuestionChecks.cs) includes twenty turns of silence, a change in trust, a saved reading and a reminder that retains the original evidence.

## Batch 3 · Promises and accountability

11. **Distinguish a late outcome from a known breach.** When a character can refuse a request because of a broken promise, an unverified deadline alone is insufficient. A directly heard request can reach its listener through the attributed speech itself. Inaudible words and another speaker’s line do not qualify.
12. **Remember admissions.** A character can take account of an admission that the requester forgot, refused or broke a promise to them.
13. **Separate inability from dishonesty.** Being prevented from doing the work carries no automatic blame. A later provably false claim of completion is a separate decision.
14. **Challenge a claim.** When the two people meet again, the person owed a spoken promise can dispute a direct claim that it was fulfilled.
15. **Release the other person.** That person can also release the speaker from the obligation, including after a dispute while the obligation is still active.

The refusal rule is opt-in through `initiative.request.declineAfterBreach` in format 25 and later. [Accountability checks](../tests/Numa.Checks/Core/Characters/AccountabilityChecks.cs) cover the listener’s own evidence. The [spoken follow-up checks](../tests/Numa.Checks/Core/Replies/ReplyConsequenceChecks.Reunions.cs) cover shared memory, recognition, absence, release and branching. A private disagreement cannot create a follow-up for an unrelated observer.

## Batch 4 · Follow a conversation

16. **Find questions.** The filter checks question marks in attributed words, excluding attached speech tags and letters.
17. **See the next voice.** Review the first different speaker within the next three visible passage blocks. Lines by the same speaker and brief narration can intervene.
18. **Choose two speakers.** Set **Speaker** and **Next speaker**. Their order matters. A third voice in between ends the match.
19. **Find a gap.** Choose **No other speaker nearby** to find questions without a nearby change of voice. A letter, arrival, new turn or the last revealed paragraph limits the search.
20. **Search both sides.** Combine **Search conversations** with **Next speaker’s words**. The second field checks the spoken words, excluding the name and speech tag. Matches preserve the original typography.

A change of speaker describes the sequence on the page. It cannot establish that the second person understood or answered the first. **Read in context** lets you check the surrounding passage. **Include older passages** adds up to twelve earlier visits at a time without advancing the story.

### Development edition checks

| Source reading | Question lines | Different voice nearby | No different voice nearby |
|---|---:|---:|---:|
| Gold Rush 3.0.7, first 12 chapters | 42 | 23 | 19 |
| War and Peace 1.3.1, first 35 chapters | 74 | 27 | 47 |

These counts describe the sampled passages. Each line with at least one question mark counts once.

From the repository root with restored dependencies, run the focused checks. The final two commands also need the local development editions.

```powershell
dotnet build Numa.slnx --no-restore -warnaserror
dotnet run --project tests/Numa.Checks --no-build -- --character-follow-up
dotnet run --project tests/Numa.Checks --no-build -- --current-edition
dotnet run --project tests/Numa.Checks --no-build -- --reader-history
```
