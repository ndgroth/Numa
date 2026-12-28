# Relationship development

Format 48 gives an approved character response two possible consequences at a later encounter. The character chooses between them when the moment arrives. Each consequence can give the viewpoint a different personal choice in another chapter.

Format 49 adds optional [motives and sources of power](motive-development.md), a third response to mixed motives, real expenses, witnesses and gradual recovery. Existing two-path approvals retain their original format.

## Authoring a sequence

In Book Studio, open **Review relationships → Review story responses**. Select a character pair, a witnessed choice, a rated trait and a visible reply as described in [Character responses](character-responses.md). Expand **Develop two competing motives over later chapters**.

1. Select a second trait from the author’s register. Both ratings must apply unambiguously to this pair at the later encounter. The scale may change between periods. Use the actual profile and source evidence to decide how the first response changes the original tendency. Select a change from one to three steps in either direction.
2. Select a later chapter in which the same two characters meet. Quote a short passage and identify its topic using words from the quotation. To connect a participant’s withdrawal to that activity, use the same activity wording as in the [participation rule](participation-rules.md). Specify a delay of 1–1,440 story minutes.
3. Give the actor two visible, nonverbal alternatives. Write the second as a response that respects a standing boundary. Describe only what the viewpoint could observe. Assign a cost of 0–7 to each path. The actor can abandon both if neither is feasible.
4. Optionally adjust the viewpoint’s trust in the actor by one step. The actor’s own original tendency can change separately by up to two steps after acting. If both alternatives affect an existing development track for this actor, supply its key. Pursuit advances it by one step and reconsideration lowers it by one. Leave these fields neutral unless the book supports those changes.
5. Cite a further chapter and a recurring detail. Write a different personal decision and outcome for each history. Give each decision a duration of 0–60 story minutes. The responding actor can be absent here. Keep direct speech, private cast notes and future knowledge out of these choices.
6. Approve and rebuild. Compare an actual playthrough with the same route after skipping the initial decision, correcting the signal, leaving early or refusing. Check the original response, the actual initiative and the later choice in the personal journal.

## What changes during play

A potential chain starts only when the actor witnessed the triggering choice and their response actually won. The reply alters the corresponding tendency toward this one person. Repetition of the same approved signal counts once. Up to 16 distinct approved experiences can contribute to one tendency. The accumulated change is limited to three steps in either direction.

The later encounter uses the ordinary story clock. In Guided and Free readings the reader can wait for an observable decision or take another action. A departure before the decision, an identity change, an expired exchange, an obscured sightline or a witnessed repair can stop the sequence. A character controlled by the reader cannot make an independent choice on that reader’s behalf.

At the deadline each option starts with three points plus its current profile rating, less its cost. Nonpositive options are unavailable. The actor considers their own evidence, including conflicting reports, uncertainty about motives, pressure, social obligations, suspicion and resentment. The less demanding option wins a tie. A refusal or withdrawal for the activity blocks pursuit. No rating, preference, agreement about another activity or private thought supplies permission. Use the dedicated participation rules for consent and an explicitly authored history for imposed conduct.

Only the selected act changes the reading. The actor’s later conversational stance and competing reviewed responses can therefore differ between branches. The personal choice needs both the recorded act and the viewpoint’s direct memory. Its passage remains authored and the choice is spent once. The journal links the actual exchange, observed initiative and personal decision without disclosing competing options, private explanations or weights. Evidence lookups cover up to 4,096 recent entries.

## Offline check

Run `dotnet run --project tests/Numa.Checks -- --relationship-development`. An independent studio portrait fixture compares two directed motives across four visits. It exercises delayed action, cost, practice, refusal, conflicting testimony, expiry, repair, an absent actor at recall, a fork, reload, private wording and the reader’s decision trace.
