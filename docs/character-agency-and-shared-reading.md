# Character agency and shared reading

## What a character can infer

### 5. Personal interpretations

A decision can reassure one witness and worry another. Each character uses their own record of what reached them, along with the edition’s relationship and profile evidence. A contradictory encounter can weaken an impression. Only a verified repair settles the incident it addresses.

The character inspector shows the turn, story minute, signal, tentative interpretation, impulse, confidence and later reconsideration. It leaves out the original words. The interpretation cannot establish the speaker’s motives or give anyone a fact, possession, permission or agreement.

### 6. Expectations of the reader

Two comparable observations can establish a tentative expectation. The latest eight comparable encounters contribute. The first contradictory example lowers confidence immediately. Two consecutive examples of a different pattern can revise the expectation. Reader conduct belongs to the current viewpoint and the observing character. A different reader’s history has no part in it.

An established pattern can affect the order of already eligible initiatives. For example, repeated pressure can make checking a claim more urgent than offering help. A new pattern can prompt reconsideration. Existing refusal, access and disclosure checks still decide which responses are possible.

### 7. Conversations between characters

Scheduled exchanges use the participants and lines supplied by the edition. An exchange may contain up to eight speaking turns. The engine checks the channel, language, participants and actual delivery of each turn. An unavailable exchange cannot leave behind a partial agreement.

In Free mode, a character who already refused the same speaker on the same subject can resist a repeated appeal more strongly within one story day. This adjustment requires a confirmed exchange, direct delivery of the request and its refusal, and a refusal branch provided by the author. A reader elsewhere receives no transcript. Later dialogue can sound more guarded without revealing the earlier conversation.

### 8. Parallel activity in story time

Time passes through decisions, travel and waiting. A long wait can include several independent activities. Each resolves at its own due minute, so a second invitation can take account of an answer delivered earlier in that same wait. A scheduled participant must be available. A person already speaking elsewhere at the same minute cannot simultaneously join another scene.

The timeline keeps up to sixteen recent entries per actor, including the turn and any related earlier turn. The inspector shows the latest eight with their activity, result, minute and exchange count. The timeline derives from committed events and matched receipts. Leaving the browser open does not advance the story clock.

### 9. Requests and resistance

The listener first needs a direct, intelligible request. The engine respects explicit refusals, author restrictions, physical limitations supported by the edition, the current audience, obligations and previous conduct. Dated voice and address rules apply in their authored periods and relationships. Historical or cultural constraints need evidence from the edition. The system does not guess customs from a name, language or place.

A character can ask for more detail, weigh a risk, defer, decline, remain silent or use a permitted signal. A gesture or silence cannot create consent. An inaccessible or private reason stays with its holder.

### 10. Continuing a conversation

After an invitation or request for clarification, the reader may see a follow-up addressed to the same person. It uses the current communication channel and goes through the ordinary eligibility checks. The option disappears after use and cannot immediately repeat. A changed identity, lost contact or withdrawal can close this path. Authored responses and their specific follow-ups retain priority.

The dialogue writer consults character, social, interpretation, expectation, conversation, chronology and request specialists locally. They can provide brief guidance about outward delivery. These consultations add no model calls. The provider receives neither the character’s hidden assessment nor the private words of a peer exchange.

The [character reasoning checks](../tests/Numa.Checks/Providers/CharacterReasoningChecks.cs) use independent harbour and cabin scenes, English and French dialogue, two differing witnesses, a change in conduct, a split wait, a missing delivery, reload and a branch. The linked [character agency notes](character-agency.md) cover the underlying initiative and scheduling rules.

## 16. Reading together

Each reader occupies a separate role. Open **Private goal and permissions** beneath **Cast & sharing** to manage your role. These settings are stored with that shared reading. They require no account-wide preference or change to the published book.

### Private goals

Save up to 200 characters for your current role. Only the same reader in the same role can view or clear this goal. Switching roles leaves the original goal behind. The reader who takes your old role cannot inherit it. The shared screen and group review omit private goals.

### One move while away

Choose another reader and the exact move you want them to confirm. If there is no decision on the page, the permission covers one ordinary page turn where available. Select **Allow this move once** or **Allow one page turn**. Until the move is used, **Revoke permission** cancels the grant.

The nominated reader can confirm that move once your session has been inactive for 35 seconds. They cannot see the selected alternative or substitute their own. The server checks occupancy, both roles, role versions, the current section and page, the permission reference and absence at the write. A changed role, a revoked grant or a competing turn invalidates a stale confirmation. The delegate cannot use this permission to speak for you, read your private pages or consent to a group review.

### At your pace

In synchronized mode, readers signal readiness before turning a page. In **At your pace**, each reader can turn their own pages. Where the route has a single unconditional continuation, no decisions, no fact changes and no observations, **Read ahead one section** can move the group forward while preserving everyone else’s page. The next section must give everyone a choice or give nobody a choice.

The lead is limited to one section. A slower reader sees their own earlier passage, journal and clock until they catch up. The shared display follows the slowest reader and shows only common text. Catching up does not charge story time twice. Role changes and in-character dialogue wait until readers share the same section again. Group decisions still require the appropriate readers’ choices.

### After the ending

Open **Review this reading together** and choose **Join group review**. The summary appears only when every occupied role agrees and everyone has caught up. It includes shared section counts, decision counts, up to twelve recent shared milestones and elapsed story minutes where the route records them. Only sections attended by the whole final group count. Individual choices, private observations, messages, goals and saved notes stay out of the summary.

**Withdraw my agreement** closes the summary for the group on refresh. As with other information already displayed, withdrawing cannot erase what someone has already seen.

### Compatibility and checks

Original paired routes, ordered group rules and version 3 shared clocks use the same permission checks. Older readings with no permission record start with no grants, private goals or review consents. The optional record is versioned and bound to the story fingerprint.

Run `dotnet tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll --reading-evolution` after a Debug build. [Shared coordination checks](../tests/Numa.Checks/Web/Shared/SharedCoordinationChecks.cs) exercise all three versions through the shared library, including a simulated competing revocation, stale role versions, single use, catch-up and disclosure. The Development gallery at `/_design` has synthetic controls under **Reading with a friend**. The browser check covers keyboard and touch interactions.

The in-memory checks simulate presence. To verify the PostgreSQL presence check and reconnect timing, use two independent browser profiles in a disposable test environment. Confirm that a connected reader blocks delegated use, then disconnect, wait for **Away**, and confirm exactly one authorized move. Repeat with revocation before confirmation. At the ending, verify that the summary appears only after both readers agree and closes when either withdraws.
