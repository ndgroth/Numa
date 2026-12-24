# Agreements, social decisions and recurring changes

## Discovered conversations

In **Free** mode a character can get a suggested question or signal in an ordinary scene with an identifiable contact. You can choose the suggestion, type its label or continue without speaking. Other actions keep their places on a crowded menu. Only the chosen exchange enters the journal. **Faithful** and **Guided** modes leave these extra suggestions out.

The [local decision](../src/Numa.Core/Dialogue/SocialInteractions.Reactions.cs) considers each direction of a relationship separately. A person who trusts you might still hesitate in company or decline to answer. A previous conversation can become a reason to pick up the thread. A reported habit needs an observable source. The importer recognizes some explicit English and French statements about recurring conduct, such as a pause before answering. It keeps the original words with their citation. The reader can also recognize these cues in a current passage from an older edition.

**Listen** can appear when two other speakers and the viewpoint share a current situation and the viewpoint can understand both speakers. They may take the initiative, answer briefly, signal or leave the pause unfilled. Numa records speech for each listener according to hearing, attention and language. A signal conveys only what was observed. An exchange by itself grants no trust, property, agreement or new ability.

**AI → Fully dynamic → Discover extra actions automatically** lets the writer suggest a specific question for a qualifying arrival. The writer must cite the visible passage and pass a separate review. A selected question can request a separately checked reply. Each pair of requests uses that turn’s existing spending authorization. The addressee receives shared evidence, audible style and the outward manner of the response. Private scores, motives and the viewpoint’s internal narration stay out of the reply request. An authored response takes precedence. A local refusal or silence cannot be rewritten into cooperation.

Run `dotnet run --project tests/Numa.Checks -- --social-encounters` to check the conversation paths, speaker attribution, imports, reading permissions and current-edition relationship playtest without a live provider.

## Spoken offers

In a character scene, use **Speak to** or enter ordinary addressed dialogue. The two people must share the spoken language. A bystander can remember a line they understood. Only the two parties acquire an agreement. A gesture cannot stand for acceptance.

| Words spoken | Result |
| --- | --- |
| “I promise to ring the chime by minute 5.” | Offers a specific act and an absolute deadline in story time. |
| “I'll check the lamp within 6 minutes.” | Offers an act with a deadline relative to the moment of speech. |
| “Je promets de sonner la cloche demain.” | Uses one day from the edition's calendar, or 1,440 story minutes without a calendar. |
| “I might check the lamp.” | Leaves the conversation free of commitments. Questions, uncertain wording and conditional promises are also excluded. |
| “Only if you ring the chime by minute 8.” | Proposes revised terms. The other person can accept or decline. |
| “I accept.” or “J'accepte.” | Accepts a pending proposal from the other person. |
| “I decline.” or “Je refuse.” | Closes that offer. If this was a proposed amendment, the prior agreement still applies. |
| “I withdraw my offer.” | Withdraws one's own pending proposal. |
| “I release you.” | The beneficiary releases the other party. |
| “I have kept my promise.” | Records a claim. A prior admission of breach can contradict the statement and raise suspicion. |
| “I dispute that.” | Disputes a reported completion. |
| “I broke my promise.” | Acknowledges breach to the other party and can reduce their trust. |

[Negotiations](../src/Numa.Core/Characters/Cooperation/Negotiations.cs) recognises a bounded set of English and French constructions. It accepts short single-line action descriptions. Use the actual action label for reliable automatic fulfilment. The text of an agreement cannot confer access, alter an account, grant a capability or transfer a possession. A short ambiguous expression can remain unverified.

An offer requires a separate answer. A participant can answer after a viewpoint change. A prepared conversation can use `whenAddressed: true` together with `whenNegotiating: "offered"` to supply a response to an actual offer. If live dialogue is enabled and no prepared exchange intervenes, the [live respondent](../src/Numa.Application/Generation/StoryWriter.Negotiation.cs) may accept, decline, suggest the same act at another minute or stay silent. A changed target, new condition or missing independent approval cannot bind the listener. Live responses use the ordinary two-call reply allowance. A failed review leaves the offer pending.

There is room for 32 active proposals and commitments across a reading. Each pair can have one current undertaking and one pending proposal. A revision of accepted terms takes effect only after both parties agree. A wait pauses at the next known deadline. Completion at that exact minute is timely. An observed matching act can increase the beneficiary's trust once. An elapsed deadline can reduce trust when the beneficiary was present to see it missed. If a promise was fulfilled elsewhere, the beneficiary's information can remain incomplete. Switching perspectives, returning to a saved turn and taking an earlier fork preserve the corresponding knowledge. An explicit [linked-volume](linked-volumes.md) transfer can retain active agreements between two returning people and offset the remaining time.

## Activity outside the current viewpoint

The optional fields below extend [scheduled events](evolving-world.md). They require a format 12 character scene and an exact local evidence quote. Prepare the rule from the actual story. These examples use a synthetic office.

```json
{
  "id": "discussion",
  "actorId": "val",
  "siteSceneId": "office",
  "intention": "Discuss the work.",
  "onEntry": ["office"],
  "delay": 1,
  "evidence": "Ren and Val discuss their plans outside the office.",
  "topic": "signal",
  "exchange": [
    {"speakerId":"val","toId":"ren","form":"say","text":"I promise to check the lamp within 6 minutes."},
    {"speakerId":"ren","toId":"val","form":"say","text":"I accept."}
  ]
}
```

The scheduler rechecks the cast, sightlines and available languages at the time of the encounter. An exchange may use one to eight verbal beats, authored statements, competing loyalties and responses to earlier beats. An absent reader cannot hear the conversation. A local witness who cannot understand retains no words. A current viewpoint character cannot be made to take either speaking role by a scheduled conversation.

A separate event may use `"fulfils":{"creditor":"ren","action":"check the lamp"}` when Val actually performs the work. Name Ren among the witnesses and cite the act in the event evidence. The event requires accepted terms with the same parties, a matching action and a beneficiary able to witness it. A missed negotiation cannot cause the work to be marked complete.

### Competing plans

Add `"contest":{"resource":"berth","priority":5}` to one event and the same resource with priority 1 to another. At the same due minute, the higher-priority feasible claimant wins the opportunity. Equal priorities preserve the existing scheduling order. An actor lacking an item, knowledge or another prerequisite leaves the slot available for another claimant. The winning event still needs explicit effects. Use a lasting fact or situation guard if the resource should remain unavailable after that minute. Alternatives within a single plan must name the same contest. The event journal records cancellations separately from successful actions.

### Communities and institutions

An event can apply the book's own fact and situation changes periodically. For example, an event may add one unit to a harbour's capacity every two minutes.

```json
{
  "id":"open",
  "actorId":"ren",
  "siteSceneId":"office",
  "intention":"Release a berth.",
  "onEntry":["office"],
  "delay":2,
  "evidence":"The council opens a berth every two minutes.",
  "situationChanges":[{"situationId":"berths","delta":1}],
  "recurrence":{"subject":"local council","everyMinutes":2,"occurrences":4}
}
```

The example requires a defined `berths` scale with a starting value. The change occurs at minutes 2, 4, 6 and 8 after entry, including during a single long wait. An optional `whileEnvironment` can require a particular active condition such as rain. Each payment, capacity adjustment, service cycle or other change rechecks its actual prerequisites. Reaching a bound, losing the required condition or cancelling the process stops later cycles. A recurrence needs 2–16 occurrences and a strictly positive interval. Child events and linked thresholds share the existing bounds on causal depth and total work.

## Practice, confidence and habits

A [development track](character-development.md) may declare the following optional schedule, with an exact quote from the local scene.

```json
{
  "minimumSpacing":2,
  "relaxEvery":4,
  "retained":1,
  "evidence":"Rehearsals need a two-minute gap. Four idle minutes undo a step of practice but the first step always remains."
}
```

Place the object under `adaptation` on an independent track. Successful experiences need sufficient time between them. During inactivity each complete interval removes one step toward the baseline while keeping up to the specified number of earned steps. Tracks can affect physical effort, learned methods, self-confidence, habits, readiness to approach another character or a choice between feasible plans. The schedule follows each actor across scenes, and a save restores its timing. Independent actors use the event's actual due minute for practice. A missing schedule keeps the older track behaviour.

[Society checks](../tests/Numa.Checks/Core/Characters/SocietyChecks.cs) use original synthetic scenes through Core, Studio and the reader. They cover negotiation and claims, witnessed and unobserved timing, role changes, retries, forks, blocked speech, private scheduled exchanges, incompatible goals, recurring changes, long waits and retained physical and psychological adaptation. Live response validation uses a controlled provider.
