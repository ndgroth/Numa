# Emotional continuity and comparing moments

Open **Explore → People**, choose someone, then open **Relationship history**. Select **Compare first and last matches** or use **Select to compare** on one entry and **Compare with selection** on another. You can change the search or load earlier dialogue between selections.

For an example in the source reading of *Gold Rush* 3.0.7, reach chapter 10, choose **Lexi StClaire** and select **Repeated on different visits**. If chapter 8 is outside the loaded dialogue, select **Include earlier visits** first. **Compare repeats** opens the two occurrences from chapters 8 and 10 without advancing the story.

The first three batches use rules supplied by an edition. The fourth works with existing reading histories, including books that have only attributed speech. It leaves the interpretation of a character's feelings to the reader.

## Batch 1 · Emotional memory

1. **Use retained experiences.** A character can react to an emotional encounter only once they have learned it and while they remember it. An entry from a later minute or revision cannot replace their current response.
2. **Settle the feeling.** Completing the authored follow-up retires the active feeling and preserves the memory. An older response to the same person stays in the past.
3. **Check the speakers.** Someone whose voice appears in the follow-up must still be able to take part. An absent, unrecognized or unintelligible speaker can prevent the exchange while a separate visible gesture remains possible.
4. **Protect private information.** The outward cue, choice label, alternate wording and passage are checked against the private memory and feeling, including when many other memories have accumulated since.
5. **Recognize a reunion.** Someone leaving and returning to the same room can trigger a later response. Switching perspective on one uninterrupted encounter, visiting an unrelated scene or consulting future movements cannot.

The [emotional continuity checks](../tests/Numa.Checks/Core/Characters/EmotionalContinuityChecks.cs) cover timing, returning to a room, settlement, recognition and private text.

## Batch 2 · Apologies and trust

6. **Require a specific incident.** Apologies for trying to take guarded belongings are available to the owner or a direct witness who remembers an unresolved attempt. A separate story rule that makes someone refuse an exchange creates no incident by itself.
7. **Repair one incident at a time.** An acknowledgment concerns the most recent unresolved attempt for that person. It reduces the owner's associated caution by one step. Other witnesses retain their own accounts. A saved apology from an earlier version still settles the older incidents it covered.
8. **Separate loans and grievances.** Returning something borrowed ends that loan. The owner can still remember a different incident involving their belongings.
9. **Let trust affect voluntary exchanges.** Distrust or resentment can make an otherwise willing character decline a loan or a gift. A borrower can still return the owner's property.
10. **Check who heard the apology.** Recognition, a shared language and hearing matter. In the independent quay example, try “Say sorry to Liv” or “Je m’excuse auprès de Liv.” The acknowledgment uses the book's language.

The [quay checks](../tests/Numa.Checks/Core/Characters/CharacterAgencyChecks.cs) include a wall between speakers, two incidents, a separate witness, an older save and a refusal that survives the apology.

## Batch 3 · Conflicting loyalties

11. **Allow a common-language quorum.** Members who share a language can reach the required attendance threshold even if someone else present speaks a different language.
12. **Require reciprocal hearing.** A wall, noise or another barrier can separate discussions. Everyone counted in a meeting must be able to hear the other participants.
13. **Respect distrust between supporters.** Two people can favour the same proposal while being unwilling to back it together. Both directions of willingness matter.
14. **Count compatible supporters.** The strongest mutually willing group determines support within a meeting. Bilingual members cannot combine votes across separate discussions. The authoring limit of twelve seats bounds the calculation.
15. **Keep individual accounts.** Each member learns the strongest outcome from meetings they could join. Anyone excluded retains the last outcome they heard, including after saving and reloading.

The [council checks](../tests/Numa.Checks/Core/Characters/CharacterRealityChecks.cs) cover competing languages, resentment, restored loyalty, exclusion and the same twelve seats in two orders.

## Batch 4 · Comparing moments

16. **Compare the first and last results.** Filter a person's history by words, place or interaction type. The comparison puts the endpoints in history order even when the list is newest first.
17. **Choose two specific moments.** The selection follows the exact entry across pages, searches and loading earlier visits. It lasts within that person's open history. **Clear selection** removes it.
18. **Review the interval.** See the elapsed story minutes, then browse the available records between the endpoints in pages of four. The type filter shows counts. The original search does not hide intervening records. Equal timestamps use history order.
19. **Find a repeated line.** The filter appears when the same speaker repeats a complete spoken line on distinct loaded visits. It tolerates capitalization, quote style, dash style and whitespace changes. Multiple uses during one visit, speech tags, letters and another speaker's words do not count as separate visits.
20. **Reopen the text.** Use **Read in context** for either line or **Read this turn** for a dated record with a source. The passage opens on the corresponding page. A deadline inferred without a recorded scene has no passage link. **Back to history** keeps the previous filters and page.

### Edition checks

The [comparison checks](../tests/Numa.Checks/Web/Reader/RelationshipReviewChecks.cs) verify that both endpoints lead back to the correct speaker and text and that all intervening lines remain available. Counts describe the sampled chapters only.

| Source reading | Speakers with at least two lines | Speakers on multiple visits | Speakers repeating a full line on different visits |
|---|---:|---:|---:|
| Gold Rush 3.0.7, first 12 chapters | 16 | 4 | 1 |
| War and Peace 1.3.1, first 35 chapters | 25 | 17 | 0 |

Run the focused checks from the repository root with restored dependencies. The last two commands also use the local development editions.

```powershell
dotnet build Numa.slnx --no-restore -warnaserror
dotnet run --project tests/Numa.Checks --no-build -- --character-continuity
dotnet run --project tests/Numa.Checks --no-build -- --current-edition
dotnet run --project tests/Numa.Checks --no-build -- --reader-history
```
