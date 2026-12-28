# Character responses and consequences

An editor can give one character a reason to answer another differently after a particular choice. The original passage remains the fallback if the character misses the action or cannot respond. A later invitation can depend on the response that actually occurred.

For two competing motives, an independent act at a later encounter and a subsequent personal decision, see [Relationship development](relationship-development.md). The editor can track what the actor learns separately from the viewpoint’s change in trust.

## Review a response in Book Studio

1. Import a project with a cast register or a manuscript and a cast ZIP. Prepare a draft. Open **Review relationships** on its project page. For an older project, preparing the draft with a verified cast also creates a missing relationship report.
2. Open **Role identities** on a built project. Check the names and route identifiers before choosing a relationship. A bound role has one authoring identity. A scoped role can have a different match by chapter. Ambiguous, quarantined and unmatched roles stay unresolved. Review the source register before changing those assignments.
3. On the relationship record choose **Review story responses**. Select the moment for the reply, then **Review choice**. The excerpt, outcome, motive, limits, original trait ratings and source links let you check the line against the novel. The response has to fall inside a single supported period.
4. Choose the observed action. An earlier observation must have a witness on that route. For an immediate reaction where no participant record exists, select a passage establishing that the character can see this particular action. A mention, a thought or merely sharing a location is insufficient. Leave the field blank when selecting an earlier witnessed action.
5. Write up to 500 characters of observable prose on one line. Mark speech for a character who can converse. In a spoken response, all quoted words belong to that character. Use the trust option if this response should depend on trust and promises owed to the viewpoint character.
6. Optionally select an existing action that will become available after this reply, a witnessed correction and a time limit in story minutes. Leave another independent way forward. If an action advances the route, pick a later scene for the next step. Memory and navigation controls are excluded.
7. Select **Approve and rebuild draft**. Preview both routes. **Withdraw and rebuild draft** removes an approval. A rebuild can use the project's configured generation services. Publication is a separate operation.

For example, one guest taps a glass. A host who saw the signal brings the guest a coat the next time he looks toward the door. Only then can he take the coat. If he explains he was pointing out a crack in the glass, the invitation disappears. An editor can instead give a cautious host a competing response that waits for a nod.

## What becomes playable

The private draft retains the original source references, selected trait and evidence fingerprints. The version 1 reports are `authoring/cast-identity-review.json` and `authoring/cast-relationships.json`. A chapter of private recognition, a disclosure to a particular person and a written name are different pieces of evidence. Reviewing them grants no character knowledge.

Studio checks the cast, source period, cited observation and choice again when rebuilding. A changed approval cannot be imported by editing the draft JSON. Remove outdated approvals and review the new evidence in Studio. The project keeps its previous build selected if a response edit fails validation.

Story format 24 adds the optional `responses` collection. Each entry has an `id`, `actorId`, `subjectId`, `cause`, `effect`, `passage` and `strength`. Each trigger identifies a scene and action on the subject's route. The strength scale runs from 1 through 4 for low, moderate, high and extreme. Unknown and unobserved values cannot supply a strength. The package can hold up to 1,024 entries and a choice can have up to 32 competing responses, offers or witnesses.

At the cause, the engine records who could observe it. A specific observation still requires presence, identification, sight and a clear line of sight. At the effect, the actor must still be able to act and the viewpoint must be able to see or understand the reply. A spoken reply requires a shared language and adequate hearing. Authored Core rules can also require the actor's current knowledge or a social boundary. Active goals, character development, directed attitudes and accepted obligations can affect ranking. The response ID breaks ties in ordinal order.

The winning line follows the authored outcome and keeps its speaker when saved. Live prose generation leaves that turn intact. Each observation can produce only one winner for a given effect. An opportunity closes on use, a fresh witnessed signal, a witnessed repair or the exact expiry minute measured from the cue. Existing eligibility checks still apply. The private evidence and competing replies stay out of reader summaries and provider prompts.

## Compare readings

Open `historyReview.matchedHistories` in the private `authoring/reanalysis.json` report. The automatic review reserves up to 320 additional preview calls and at most 12 pairs. It records both paths and their common continuation. It checks differences in visible wording, knowledge, access and destination, and tries a changed action on both branches. An opportunity is demonstrated when both `applied` and `rejected` are true. The report explains when visible differences stop and checks the restored scene, revision, text and menu. Identical destinations alone do not prove identical experiences.

## Offline evidence

Run [the verification commands](next-development-plan.md#verification-and-release). The [controlled comparisons](../tests/Numa.Checks/Core/Characters/CharacterResponseChecks.cs) cover six pairs, including two different endings. The [approval check](../tests/Numa.Checks/Playtests/GoldRush/ResponseApprovalChecks.cs) rebuilds a small edition after one profile change. It also tests a proposed chapter 83 reply against an in-memory copy of *Nika* 3.0.7 using the current profiles. [Five additional comparisons](../tests/Numa.Checks/Playtests/GoldRush/GoldRushHistoryChecks.cs) exercise that edition's existing delayed choices. No test publishes a book or rewrites a manuscript.
