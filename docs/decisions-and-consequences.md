# Decisions and consequences in Numa

See [Picking up a reading](reading-review.md) for questions about commitments, correspondence and conversations, and where to find them in the reader.

See [Comparing story time](choice-timing.md) to check timing, interruptions and deadlines before choosing.

These changes use the active edition's characters, actions, time limits and observed history. Books can use any combination of these features. A book without timed offers keeps its ordinary menu. Nothing in this pass requires an edition conversion or a new reading.

## Batch 1. Decisions that could disappear

1. Give the earliest closing eligible offer a place on a crowded menu. Keep a way forward and the limit of four choices.
2. Use the end of an active reservation when comparing deadlines. A held place can free the reader to handle another offer first.
3. Give an offer that may disappear on the next wait priority over a later timed offer.
4. After an offer closes, suggest checking again or an eligible alternative supplied by the author.
5. Explain when a reservation would finish too late. Offer the direct action if it is still possible.

## Batch 2. Waiting and commitments

6. Stop a long wait when an accepted task opens for the viewpoint character.
7. Stop again at the task deadline. The next decision names the task when it is safe to show it. A completed, cancelled or superseded assignment cannot create a stale stop.
8. Answer “What's due next?” and sort outstanding duties by deadline. Keep the whole task name, including punctuation.
9. In “What if I wait 15 minutes?”, separate the first known stop from the consequences of continuing for all 15 minutes. A new interruption can still occur.
10. Explain how long a reservation would survive and whether a later opening would come after the current offer has expired.

## Batch 3. Dialogue and memory

11. Let a direct question get a reply or silence before an unrelated character pursues a goal. Reassess the goal on the next turn, including after a reload.
12. When a reader asks several questions, answer the first one with an eligible reply. Preserve the unanswered questions.
13. Prefer a reply written for the previous response or the exact question form. Use the author's priority to choose between equally specific replies.
14. Preserve the current spoken exchange and speaker positions when later records arrive in the same turn. Keep earlier turns and other scenes out of the transcript.
15. Favor impressions of people present in the scene within the last 256 social records. Keep masked identities and other characters' private reactions out of the display.

## Batch 4. Book Studio route comparisons

Studio compares what the same viewpoint can observe after two different decisions. These categories can differ even when the passage and menu are identical.

16. **Social context** covers disclosed reactions, relationships, correspondence and agreements.
17. **Development** covers changes to the character's known skills and other development tracks.
18. **Time** covers visible clocks, reservations, warnings and decision times.
19. **Conditions** covers observed situations, local fixtures and physical constraints.
20. **Possessions** covers known item facts and accessible inventory. Identical items count individually. Internal item IDs and acquisition order do not affect the result.

The comparison records category names only. When the observable differences disappear, Studio reports where the paths meet again.

## Repeating the checks

Build the solution with warnings treated as errors and run the checks executable with `--decision-awareness`. It exercises a ferry timetable, a council conversation, private information and matched reading histories. The `--format23`, `--autonomous-world` and `--reader-intentions` groups cover related planning, handoffs, interruptions and typed requests. Use `--route-review` with an edition directory to check a particular book.
