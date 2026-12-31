# Shared interactive story format

Numa uses the same edition model for different books. A story supplies its own
world, characters, choices, style and ordinary-object policy; the engine does
not need a new implementation for each genre.

Publishing imports the edition into PostgreSQL. At startup the reader loads
the published edition. Each saved reading records the edition and its digest.

## Format 58

The optional `conversationVoices` collection gives a listener a [reusable way of speaking](conversation-periods.md) to one viewpoint character during a cited period. Each entry identifies a real conversation in its first chapter, a last chapter, a purpose and public wording. Studio verifies the affected encounters on approval and compiles the source reference. The engine indexes the pairs on load. A more specific approved scene reply takes priority.

An exchange can record a pending intention on its receipt. A delivered reminder points back to the originating turn through `reminderFor`. A separately reviewed physical plan can have [intermediate stops and alternate routes](confrontation-routes.md). Only actual choices spend resources or advance a route. Existing editions keep their original format. New fields on saved exchanges are optional. Older receipts have no pending intention by default.

## Format 57

Studio compiles approved exchanges into a character scene’s `exchanges` list. Each of up to 16 rules names a conversation partner, an exact cue in the current passage, the speech act, the topic and the listener’s decision. A book can supply its own opening expression. The same listener cannot have two rules for the same normalised expression. [Reported instructions](indirect-commands.md) preserve what the reader said. The exchange records the delivered words, reply and any visible gesture. It grants no [participation or permission](participation-rules.md).

An optional [appraisal](exchange-appraisal.md) can vary a refusal by the listener’s current mood and evidence. A claim concerns a particular act. A local physical choice can reference its rule by the one-based `capabilityRule` index. An active limit can block that choice even when the listener has no idea why. A separate `address` rule keeps recognition, shared disclosure and the form of address used in company distinct.

A later choice can use `exchangeRequires` to identify the originating scene, one-based rule and required stage on the same viewpoint and history scope. A [conditional approach or summons](demand-replies.md#what-can-happen-later) also needs its own authored choices. The history records which exchange earned them. Neither a proposed destination nor a spoken demand moves the characters.

Earlier editions remain readable without these fields. An [unpublished comparison](themes.md#rehearsing-a-spoken-demand) can test a reply against an existing edition without adding a rule to the package. Studio selects format 57 when it compiles a draft with reviewed exchanges.

## Format 56

[Private routine reflections](routine-reflections.md) follow practice and strain independently. An earlier position can be reconsidered without changing the prior journal. [Independent characters](character-adaptation.md) can adopt a practised method or a protective strategy. [Development tracks](character-development.md) can require distinct occasions and specific witnessed evidence. Practice cannot establish a preference, identity, increased willingness or an agreement. Older editions keep the original repetition rules.

## Format 55

[Selective attention](selective-attention.md) links a private first impression to a current sensory cue and optionally to an earlier decision. Staying with the detail, turning away and concealing interest can each open different choices. [Wardrobe associations](wardrobe.md) can compete for attention and respond to deliberate focus or avoidance. [Independent characters](character-attention.md) can anticipate a familiar signal, adapt to repetition and redirect their attention around a witness. Earlier editions retain their existing fields and behavior.

## Format 54

[Social perception](social-perception.md) separates open scrutiny from concealed attention and a viewpoint's interpretation of a gesture. A visible act and [spoken lines](hearing-actions.md) can have different audiences. Listeners can receive a fragment, a full statement or no words. [Audience-dependent decisions](audience-behaviour.md) let characters hold back, reveal or divert based on who they recognise and what they have grounds to believe. Older editions retain their original response and action rules.

## Format 53

A [private purpose](private-purpose.md) can give the same visible action two meanings. A later sign can prompt a change of approach without revealing another person's thoughts. [Concealed motives](concealed-motives.md) let an independent character respond to a third person's apparent suspicion, including a false alarm or an unseen correction. [Conversation cues](character-reality.md) can lead to observer-specific impressions that change with further evidence. Private notes stay out of public prose and provider context. Older saves and packages keep their original fields.

## Format 52

[Changing expectations](changing-expectations.md) connect private reflections and later choices to several earlier decisions. The same earlier event can be understood differently after a correction. The receipt records the interpretation and contributing turns at the moment of reflection. [Other characters](npc-expectations.md) can accumulate their own witnessed evidence, act on conflicting expectations and respond differently after an observed repair. Both paths use the existing story history and work offline. Earlier editions retain their original format.

## Format 51

[Literary treatments](literary-treatments.md) offer optional, reviewed paragraphs at a scene opening or after an exact outcome. An opening may require a particular earlier decision. The reading retains its original passage, history and choices. Optional non-explicit rewording is separately authorised, metered and checked against the approved voice and meaning.

[Private decisions and independent responses](private-decisions.md) separate possibilities and rehearsals from witnessed events. A private moment can make a later decision available. An observer can act after a witnessed gesture, draw on their own resources and leave a discoverable trace. [Sensory associations](wardrobe.md) can depend on an article, class, material, wearer, place or depiction and be revised by perception. The [literary chapter map](literary-map.md) distinguishes these authored rules from proposals and verified play. Earlier formats and saves remain readable.

## Format 50

[Optional adult prose expansion](expansion-review.md) binds an editor-approved narrative cue to two specific adults and their attributed statements. A scene opening or voluntary stage can carry `expansion`. The compiler verifies the draft, its source and the participants. The runtime verifies the actual reading before requesting an additional paragraph. The separately configured [OpenRouter text route](adaptive-routing.md#optional-prose-expansion) requires a personal opt-in and budget. All other editions retain their existing contract.

The optional `generation.explicit` switch defaults to false. A versioned personal receipt on a moment records the new paragraph or a declined attempt, the reading and turn, the originating action if applicable and the insertion position. The original moment and resolved action remain authoritative for forks, dialogue, later decisions, illustrations, sound, annotations and exports. A new reading or fork requires a fresh opt-in.

## Format 49

[Motives and power](motive-development.md) adds evidence of competing wishes, inhibition, authority, an optional third action, social consequences, cost and recovery to the existing initiative system. [Agreed roles](participation-rules.md) apply only within their negotiated limits. [Personal associations](wardrobe.md) allow an earlier encounter, an absence or an anticipated return to affect the meaning of an article. A change in the wearer's gait can end an acquired benefit.

A scene direction can include a [narrative return](narrative-returns.md). It binds one earlier choice on the same route to an author-written reflection following a later decision. When the character missed the earlier choice the ordinary outcome stands. A return can adjust emphasis but cannot increase the scene's approved level of detail. Earlier editions and saves need no conversion.

## Format 48

[Relationship development](relationship-development.md) adds two competing motives to an approved reply. The initiative uses observed experience, costs, authority and boundaries at a later encounter. Only its actual outcome can open the corresponding follow-up decision. [Wardrobe and movement](wardrobe.md) adds cited posture, gait, fatigue, footwear clearances and audible contact. A sound alone does not grant sight.

An optional scene `direction` contains a local `cue` and controlled `techniques`. The words of the cue must occur in the published passage. The source citation and private motivations stay in the editorial draft. A `contentNotice` can include `violence`, `sexualContent`, `adultsOnly` and an author-written `summary`. An adult flag or sexual content level 3 sets a minimum audience age of 18. The [theme guide](themes.md) describes the reader controls and circumstances in which a short version can be displayed. No reader preferences enter story state.

## Format 47

The [theme workspace](themes.md) can test a reply that unlocks a private choice in a later chapter. Its optional `recall` names a later scene on the same route, a cue present there, a label, a short passage and story minutes. A missing cue or a reply that never happened leaves the later menu unchanged. The saved turn points to the exact earlier reply.

An edition can also use [agreements in stages](participation-rules.md) with a defined audience, a pause and renewed agreement, a time limit and a separate recorded response to refusal. [Wardrobe encounters](wardrobe.md) can change a later association with an article, with additional physical requirements for particular conditions. Earlier formats retain their original contract.

## Format 46

[Themes and relationships](themes.md) separates private character assessments, source comparisons and verified consequences. Directed `desire-rises` and `desire-falls` use the same observer and counterpart rules as the other directed changes. Neither can grant permission.

An approved response can require an additional `witnessId` when the triggering choice is made. [Participation rules](participation-rules.md) record agreement, withdrawal, pressure and refusal for a specific pair, activity and circumstances. [Wearable objects](wardrobe.md) connect cited clothing, movement requirements, custody, sensory cues and approved images. A scene may supply a public `contentNotice` with `text`, `intensity`, `language` and `detail`. The three levels run from 0 to 3 and affect presentation only.

## Format 45

A character can now develop a different outlook toward a specific person. A directed change requires a distinct, present, recognizable counterpart. The additional dimensions are affection, respect, dependence, suspicion, resentment, obligation, influence, rivalry, admiration, authority, cooperation and opposition. Vulnerability, resolve and internal conflict can also be personal. Each uses the existing `-rises` or `-falls` evidence form. An eligible quote belongs to the current passage and subject. An earlier request or claim does not prove that another person accepted or believed it.

The reading keeps its existing observations and turn receipts. A recurring trend needs at least two distinct, observed passages across chapters. A recent reversal suspends the new conversational effect. A change toward one person grants nothing to a different person. The response is still subject to character policy, the topic, disclosure and identity checks. Confidence, fear, loyalty, boundaries, risk and assertiveness remain readable in their original formats. Older packages do not acquire any new outlook evidence.

## Format 44

Several separately approved encounters can share the same reading history. The private ambition study uses version 4, with up to three segments of one or two encounters each. The combined study binds the order, evidence, identities, source revision and fingerprints of its segments. Earlier studies retain their existing formats. Each segment compiles to ordinary local plans and, when supported, a report or personal change.

The history still records each decision, its observation and the listener's own judgement. In a linked decision a second credited report about a different act can help overcome caution. It needs a distinct earlier event, the same observer and subject, current testimony, a prior decision and positive standing with that observer. A repeated account of the same act cannot earn another point. An expired or corrected account cannot supply the additional influence. No cast network, group interpretation or future chapter summary goes into the reading.

## Format 43

The optional `initiative.relay.circle` links two reviewed competitions by `earlierCompetition` and `laterCompetition`. The person with first priority can make room for a second person. In the later encounter that second person can tell a third, previously absent participant about the help. The third person has first priority at the new opportunity, and the original helper is their rival. The viewpoint stays the same across the four scenes.

The one-time report is due one story minute after entry, before the next decision. Its source is the beneficiary's own observation of the original help. An authored misunderstanding must name the exact expected observation. The report uses the ordinary language, attention, origin and confidentiality checks. It cannot grant an event discovery, change the world directly or stand in for the listener's own decision.

Version 3 of the private ambition study binds both competitions and the evidence for the conversation, credibility, shared aim and response. Earlier study versions retain their existing formats. Reading saves use ordinary event, account, reputation and relationship records.

## Format 42

The optional `initiative.ambition.previousCompetition` connects the current opportunity to a different earlier one. The two encounters have the same viewpoint and the same two competitors in either order. The earlier discovery must precede the next competition by chapter. Every method on both sides must agree on the reference. An encounter can have at most one successor. These checks reject cycles, branching references, unrelated actors and reuse of the same resource.

After both decisions resolve, each actor who observed the successful use can form a private plan. The earlier event stores `preparation.approach` and `preparation.observationIndex` in the reading. The next decision checks this observation against the actual claim, observer, rule, place, time and revision. Missing, cancelled or incomplete events cannot supply that experience. Relationship changes use the ordinary directional social history. No future resource, location or private interpretation is needed to form the plan.

The corresponding version 2 private study contains the two competing aims at each encounter, the approved link and citations for responses to both outcomes. Unlinked studies retain version 1. Earlier editions and readings omit these optional fields.

## Format 41

An edition with [competing character ambitions](autonomous-world.md#competing-character-ambitions) uses two permanent local plans. Each option identifies its competition, rival, method and encouragement action through `initiative.ambition`. Each plan has three methods, `claim`, `help` and `withdraw`. The two claims are mutually exclusive. Both competitors have the same site, subject and later observation scene. The second decision follows the first by one story minute.

The claim links to a one-use action at the later site. Its availability requires the actual claim in this reading and a matching observation by the returning viewpoint. An observation in the opening scene cannot replace that later evidence. The two signals share a private use marker, and the two later actions share a separate marker. Neither marker identifies the winner. The event receipts and observations are part of the ordinary save.

The version 1 private study binds the source, participants, both scenes and approved actions. Its interpreted aims remain in Studio. Earlier editions omit the feature and retain their original format and save rules.

## Format 40

A [goal that continues into a later encounter](autonomous-world.md#goals-across-chapters) uses a four-option initiative plan. Each option has the same `resumption` with `earlierRuleId` and `maxAgeMinutes`. The reference identifies a permanent local question by the same actor on the same subject in an earlier chapter of the same viewpoint. The optional `localInquiryId` identifies an independently approved question at the new site. It remains available when the earlier encounter did not establish the continuing goal.

The original question records its actual consultation. The later occurrence links to the earlier occurrence and its consultation index. Its own time starts on arrival. The engine verifies both saved records at execution and applies only one eligible option. No option can supply an invented answer, force the reader to cooperate, or add facts as a side effect of silence.

The importer writes this format only for editions with these plans. Older editions and their saved readings retain their original semantics. The private goal study uses version 3 and binds the earlier and later source evidence, participants, timing and wording. Versions 1 and 2 retain their previous approval checks.

## Format 39

An edition with a reviewed alternative future uses format 39. An optional local action can carry `historyReturn` with the exact `commit` trigger and its private `commitmentFact`. The intervention establishes this fact once. Returning retains it, along with everything else the reader actually experienced. Earlier formats keep their existing rules.

The compiler can use the viewpoint's own visible action as the condition for two different openings at a replaced encounter. An independent passage keeps its reviewed wording. Each future offers a separate ending inside its history. A [return to the original route](history-scope.md#returning-to-the-original-route) needs an independently reviewed destination and a successful rehearsal. The justification and evidence remain in Studio.

## Format 38

Format 38 enables [character psychology and planning](autonomous-world.md#character-psychology) in free readings. New complete imports with a version 2 whole-book review use this format. Earlier editions retain their previous dialogue and initiative rules. Existing saves require no conversion.

The engine combines the speaker's own witnessed encounters, directed relationships, current obligations, applicable response policy and perspective history. It recomputes these from saved evidence. The edition contains no additional free-text psychological profile. A feeling cannot supply access, knowledge, an accepted agreement or a new inventory item.

Use the existing response policies, emotional effects, character perspectives and competing initiative rules to supply evidence. An optional later action can still depend on a specific earlier decision. The importer tests that dependency in two separate readings before accepting an automatic correction. See [the decision review](import-quality.md#decision-review).

## Format 37

Format 37 extends [independent decisions](#format-36) with voluntary reports and competing loyalties. Add `relay` to an initiative to let the actor tell another named local speaker what they currently know about the event’s `topic`. For example, this initiative could follow a successful inspection.

```json
{
  "value": 10,
  "afterResult": "completed",
  "relay": { "toId": "porter" }
}
```

The recipient must actually hear and understand the account. To let that person decide what to do next, use the preceding event’s ID in `afterEvent`, the same site and topic, the recipient as actor, and `initiative.afterResult` set to `received`. A later correction, loss of the original evidence or expired information can stop the pending action. Receiving a report cannot recruit anyone or transfer another person’s strategy.

An edition can supply an exact `relay.expected` statement and an optional `relay.misunderstoodAs` reading. The speaker must have the expected account at delivery. Only the addressed listener acquires the interpretation. An overhearing witness receives the words they actually heard. An onward report can transmit the changed version while retaining its original source, version and observation time. No automatic import invents a misunderstanding.

For a decision that benefits one person at another’s expense, add `initiative.alignment` with `backId` and `rivalId`. Both must be distinct local people other than the actor and viewpoint. The actor weighs their own current relationships and reputation evidence. Competing options share a plan ID. If an option offers concrete aid by passing information, `relay.support` can be true only for the named beneficiary without a scripted misunderstanding. The recipient’s response does not imply a reciprocal commitment.

See [reports between characters](autonomous-world.md#reports-between-characters) for timing, privacy and limits.

## Format 36

An independent character can start a new decision in response to a previous initiative. Set the child’s `afterEvent` to the exact parent rule ID and set `initiative.afterResult` on the child. Use the same site and a positive `delay` in story minutes. Omit other triggers. The parent must also have an initiative.

| Parent outcome | When a child can start |
|---|---|
| `answered` | A source inquiry produced a complete answer received by the investigator. |
| `unanswered` | The investigator asked a source but received no complete answer. A cancelled encounter never qualifies. |
| `completed` | An initiative other than a source inquiry succeeded, including an inspection or agreed request for help. |

Use one decision per actor and outcome. To offer competing methods, give two to eight child rules the same `planId`, parent, outcome, actor, site and timing. They enter the queue once and compete when due. The winning alternative determines which rule ID can trigger the next stage. A strategy continues only from the parent’s resulting stage. A different actor can act only after a supported invitation names them in `strategy.delegateTo` and they agree. Their first stage is `recruited` under the same strategy key.

The reading retains the parent occurrence and, for a question, a reference to the exact consultation. A stale or missing receipt cannot justify another action. See [autonomous decisions](autonomous-world.md#decisions-after-an-initiative) for timing, replay and privacy.

## Format 35

Format 35 adds changes in outlook to a character’s existing `perspectives`. A row describes a change at the time of the quoted passage. Each row has a literal `topic`, `quote` and `kind`. Set `towardId` for a change concerning a particular person. That person must be present and identifiable. Omit both earlier reference fields.

| Dimension | Strengthening | Weakening |
|---|---|---|
| Belief in one’s own ability | `confidence-rises` | `confidence-falls` |
| Fear | `fear-rises` | `fear-falls` |
| Allegiance | `loyalty-rises` | `loyalty-falls` |
| Personal or moral limit | `boundary-rises` | `boundary-falls` |
| Willingness to take risks | `risk-rises` | `risk-falls` |
| Readiness to speak up | `assertiveness-rises` | `assertiveness-falls` |

An optional `experienceKey` makes personal evidence conditional on an actual local action. It identifies a confidence development track without adaptation, or a fear or boundary disposition without a stimulus or decay. The rule must belong to this viewpoint, have a compatible action and change in the stated direction. A disposition requires an action that stays in the scene. The reading must contain the witnessed passage, the action and the resulting change. A visit alone cannot qualify.

An action can also change the outlook of a companion. Set `participantId` to an identifiable person named in the quotation and present in the scene. The companion must have their own matching `experienceKey` and actually experience the action. Omit `towardId`. This change can inform a later reply. The viewpoint character cannot use it as their own evidence or decision prerequisite.

The reader recomputes patterns from witnessed turns in this history, using the most recent eight distinct chapter observations per subject, dimension and counterpart. An observation in the opposite direction offsets a previous one. Two net observations in one direction establish a pattern. In free play it can affect an improvised reply about that subject. Authored dialogue, response policies, pressure limits and refusals still apply. No change grants knowledge, ability or consent. Earlier formats retain their behavior.

## Format 34

Format 34 extends the [format 33](#format-33) rules for `perspectives`. Studio selects this format when a playable passage carries a reviewed attempt at concealment from the [social influence study](import-quality.md#social-influence) or any of the four new kinds. Earlier editions retain their existing dialogue rules.

| Observer’s experience | Kinds | Required evidence |
|---|---|---|
| The speaker suspects or knows the listener found out | `suspects-exposure`, `knows-exposure` | `towardId` names the listener. Both `earlierSceneId` and zero-based `earlierIndex` must identify a `pretends` or `withholds` entry with exactly the same topic and listener. |
| The listener’s trust in the speaker changed | `trust-rises`, `trust-falls` | `towardId` names the speaker. The listener’s own passage supplies the evidence. Omit both earlier reference fields. |

Both people must be identifiable in the relevant passage. The earlier concealment must belong to the same viewpoint and history in a previous chapter. A reading must witness that specific concealment and the later clue. A new statement or concealment on the same subject to the same listener retires the earlier assessment of discovery. A supported admission can appear as `tells`. Trust has its own history for each subject and person.

In free narration, a character can also respond to feedback they actually received about the same claim from that listener. For example, a speaker who suspects discovery might ask for evidence. A listener’s private change of mind cannot trigger that response. Authored response policies, refusals and pressure limits take priority. Private editorial conclusions about the speaker’s goal, the listener’s reaction or who benefited stay out of the package.

## Format 33

A playable character scene can contain up to 12 `perspectives`. The scene determines the observer. Each entry has a `kind`, an exact 8–240 character `quote` unique in that passage and a `topic` of 3–80 characters taken from complete words in the quote.

| What the character experienced | Kinds | Direction |
|---|---|---|
| Their own conviction or its withdrawal | `knows`, `suspects`, `believes`, `retracts` | None |
| A plan | `intends` | None |
| What they showed, withheld or said | `pretends`, `withholds`, `tells` | `towardId` identifies the other person |
| A report they heard | `heard` | `towardId` identifies the speaker |
| Their estimate of another person's knowledge | `estimates` | `towardId` identifies that person |

Directed entries require an identified participant in the scene. The reader keeps separate histories for each row above, topic and other person. A disclosure can end concealment toward one listener while leaving the speaker’s private knowledge intact. The listener needs separate evidence. Overlapping quotes cannot assert competing states within the same row for the same topic and person.

When the words for a subject change, supply both `earlierSceneId` and zero-based `earlierIndex` for the same viewpoint and history in an earlier chapter. The link applies only when the reading has witnessed both entries. A skipped passage leaves no evidence behind. Earlier saves without `observedPerspectives` acquire confirmations as play continues.

An optional local action requirement such as `"perspectiveRequires":{"sceneId":"pier","index":0}` requires the specified earlier observation to remain current. Provide a way forward when it is unavailable. The engine considers the last 4,096 turns for these passage confirmations. In free narration, a character who already concealed a subject can defer a question from the relevant person without revealing the reason.

## Format 32

Studio uses version 32 when a retained literary link carries a separately approved [reading of a character’s behavior](semantic-world.md#why-a-character-acted-differently). This optional `behavior` field belongs to the later scene. It contains a category, the basis for the reading, two exact phrases and a short explanation. Only inferred readings have an alternative explanation.

Each `earlierAnchor` and `laterAnchor` must identify a unique 5–120 character phrase within its respective citation. The `explanation` is 12–240 characters. A reading with `basis` set to `inferred` must supply a distinct `alternative` of 8–180 characters. The reader rejects an invalid package and withholds stale commentary in an older save if the anchors no longer fit.

An unapproved explanation cannot replace an accepted comparison. When no explanation is bound, the compiler uses the previous applicable version. No migration of older packages or readings is required.

## Format 31

Studio uses version 31 when it can bind [literary evidence](semantic-world.md#automatic-literary-memory) to the playable text. A scene can hold up to eight `literaryCues`. Each has a verbatim, unambiguous `quote` of 8–240 characters, a `kind` and an `importance` from 1 to 3. Level 1 is reserved for endpoints of retained connections. The compiler omits personal interpretations, summaries and review explanations.

A later scene can have up to eight `literaryLinks`, with at most 512 across an edition. A link contains `earlierSceneId`, the zero-based `earlierCue` and `currentCue` positions and one relation. Supported relations are `confirmation`, `reinterpretation`, `disclosure`, `contradiction`, `consequence` and `change`. Both ends must belong to the same viewpoint and history. The earlier chapter must precede the current chapter. An opening contains no reference to a later scene.

The reader still accepts earlier package formats. Old saves have no observation receipts for their earlier visits. They can accrue receipts as the reader proceeds.

## Format 30

Newly compiled alternative histories use an opaque [history scope](history-scope.md) to keep their encounters, presentation and available rules isolated from the original route. One commitment enters a history. Subsequent choices stay within the same viewpoint and history. Earlier packages remain readable. The private [reconstruction plan](reconstruction-evidence.md) records the source support separately from the reader's actions.

## Format 29

Complete literary imports without bound citations or a scoped history use version 29. It adds [local response policies](character-intelligence.md) and [recurring site services](living-world.md#routines-and-travel-in-format-29). The compiler can also express [alternative histories](alternative-histories.md) through ordinary guarded choices, scenes, objectives and facts. The source route stays available. Older packages and existing saves retain their versioned behaviour.

The [intelligence assessment](story-intelligence.md) and playtest are private editorial records. They do not grant story knowledge. Opening the dashboard does not contact a model.

## Published edition

An edition directory has:

| Input | Purpose |
| --- | --- |
| book.json | Format version, stable book and edition IDs, title, author, writing style, ordinary-object policy, entry points, facts, scenes and reusable action rules. |
| catalog.json | Reader-facing metadata such as genres, price, age guidance, cover credit and tagline. |
| world.json | Source-linked world entries, including places, objects and knowledge. |
| world/*.json | Optional modules with further world entries, characters, arcs, facts, scenes, scenarios and rules. |
| assets/ | The cover and any approved scene images. |
| Authoring files | Source references, arc, unreviewed research and proposals. These are not reader data. |

Studio uses [format 32](#format-32) for reviewed behavior explanations, [format 31](#format-31) for bound literary citations, [format 30](#format-30) for scoped histories, [format 29](#format-29) for other complete literary imports and recurring site services, 28 for [unresolved item methods](#consequences-for-unfamiliar-methods-in-format-28), 27 for [reply consequences](independent-conversations.md), 26 for reviewed source replies, 25 for [spoken requests and interrupting discoveries](autonomous-world.md#authoring-in-format-25), 24 for [reviewed character responses](character-responses.md#what-becomes-playable), 23 for [decisions under uncertainty](#decisions-under-uncertainty-in-format-23), 22 for [reasoning across chapters](#reasoning-across-chapters-in-format-22), 21 for [connected reasoning](#connected-reasoning-in-format-21), 20 for [inspections, resumable activities, purpose-specific replies, accountability and chained deductions](#practical-reasoning-in-format-20), 19 for [decision-dependent inquiries and named activities](#conversational-reasoning-and-conditional-waits-in-format-19), 18 for [answers, initiatives, carriers and shared work](#answers-initiatives-carriers-and-shared-work-in-format-18), 17 for [perception, schedules, correspondence and motives](#reasoning-and-communication-in-format-17), 16 for [episodes, learning, strategies, claims, documents and opportunities](#character-experience-in-format-16), 15 for the [decision and interaction rules](#decisions-conversations-and-physical-actions-in-format-15), 14 for described sounds, 12 for physical profiles, character perspectives, calendar data, event links, hints or music, 11 for world laws, social rules or adaptive media, 10 for development, plans or volume links, 9 for passage sound cues, 8 for scene world evidence, 7 for viewpoint capabilities or contextual item uses, 6 for character observations or communication, 5 for voice casting alone and 4 otherwise. The narrative style supplies perspective,
tense, tone and short guidelines. The incidental policy supplies protected terms,
common movable objects and named environments with objects that plausibly
belong there. A scene opts into an environment by its ID; an ordinary object
can also be specified directly on a scene. Containers are named by the scene,
so a setting can use a pocket, tool belt or something else.

A style can also supply short templates for picking up, storing and giving an
incidental object. The engine fills in the item, container and recipient so
the response can match a first-person or other voice without changing the
resolved result.

Protected terms identify story-critical objects whose existing actions and
rules must govern them. A phrase may resolve to an authored action before
incidental handling is considered. Version 1 books retain their original
compatibility defaults.

### Automatic action discovery

The reader looks for grounded actions when it validates a book. It can derive a local check from an actor handling a specific object, including testing how an object rests on its supports. Existing commands take priority. Changes in custody, reach, perception or visible evidence can remove a candidate before selection. An observation can become a memory in the current reading. The engine never assigns an inventory object just because a sentence mentions one. These checks also work in older editions without rewriting their packages.

During world preparation, Book Studio may propose up to two item methods for a character scene. The method must identify an accessible target and quote its local evidence. An independent, per-method verdict is required. Only approved proposals become format 28 uses. The provider cannot set the inference marker directly.

In Fully dynamic mode the separate discovery preference is off by default. When enabled with Free narrative freedom, a qualifying transition into a new character scene can propose one method, then verify its local state and consequences. The menu must have a free slot. The two requests share the current operation's authorization. A rejected proposal leaves the normal choices intact. This path can also propose a technique that uses only the character's own demonstrated abilities. No proposal is performed on arrival. The choice, its initial state and its evidence belong to the reading, and a fork before that turn drops them.

Run `dotnet run --project tests/Numa.Checks -- --action-discovery` to check the unconfigured Nika passage, independent uploads, simulated Live AI, access changes, replay and consent. The wider `--book-context` checks also exercise world preparation.

### Consequences for unfamiliar methods in format 28

An item use can carry an optional `inferenceEvidence` string. Its six to 240 characters must occur exactly once in the current scene and include the actual item name. The action label must name the same item and appear in that viewpoint’s abilities. `consumedOnUse` must be false. The action keeps a complete fallback passage. Existing editions and ordinary uses keep their fixed outcomes.

```json
{
  "itemId": "wheel",
  "label": "Turn the signal wheel",
  "passage": "Ren tries to turn the signal wheel.",
  "consumedOnUse": false,
  "inferenceEvidence": "Ren can turn the signal wheel."
}
```

A statement of ability alone supplies no outcome. The current text, visible world entries, acquired knowledge and present conditions can support a specific consequence. Studio preserves directly cited changes as world laws with explicit target IDs, starting conditions and resulting conditions. Those transitions work offline. Inferred methods require a unique accessible object and cannot override an existing operation.

An approved Live AI turn can request a local rule and a second assessment. Both run under the same spending authorization. The rule must bind the exact first method, target, time cost and a local citation. Up to four states and four transitions are allowed for that item. Each additional step must name the same item. The rule cannot grant custody, transfer a memory, change edition facts or suppress unrelated actions. Failures leave the local attempt intact.

The engine stores an accepted rule and its state changes in the reading’s existing concept history. Only the actor sees the current outcome. A repeat or follow-up must satisfy the current state, tool requirements, reach, visible evidence and circumstances. A reversal can make the original method available again without another model call. Forks keep only changes through the selected turn. Run `dotnet run --project tests/Numa.Checks -- --item-consequences` for offline import, simulated review, authorization, replay and fork checks.

### Lighting in a scene

An edition may describe the opening light for a playable scene in
`catalog.json`. Use the scene ID and supply either or both fields.

```json
{
  "lightingByScene": {
    "quay": { "phase": "evening", "light": "moon" },
    "cabin": { "light": "candle" }
  }
}
```

The available phases are `predawn`, `dawn`, `morning`, `afternoon`, `golden` (late afternoon),
`evening`, `night`, `midnight` and `overnight` (the hours after midnight). Light codes are `warm`, `candle`, `cool`, `dark`,
`moon`, `daylight` and `neutral`. Use `neutral` to clear a local light cue.
Leave uncertain values out. Entries accept only these public codes and cannot
refer to a viewpoint picker.

Book Studio checks the first sentence locally for English and French cues.
Review the proposed opening light before publishing. The reader also looks
for later cues in the displayed passage, including in older editions without
this metadata. It skips attributed dialogue and correspondence. Each cue
applies when its words reach the current page. The next room's lighting
starts with its arrival text. These cues affect display only.

### Weather in a scene

When Book Studio builds an edition it looks for English and French weather
descriptions locally. It examines the opening passage of each scene, up to the
first intervention or 24,000 characters. A character who opens on the same
source text can share that outlook. Chapter numbers alone do not link two
viewpoints. The scan does not call a provider.

Review `weatherByScene` in the candidate's `catalog.json` before publishing,
especially for flashbacks, journeys and chapters spanning several days.
The keys are scene IDs. Each entry describes conditions at that scene's opening
and optionally the following story day. The scan looks for explicit forecasts
or time cues in the passage. It does not consult the next chapter.

To check an existing package, use a fresh filename for the report.

```powershell
dotnet run --project src/Numa.Author -- review-weather <editionDirectory> <report.json>
```

The report keeps authored entries, suggests conditions for uncovered scenes
and lists disagreements under `differences`. The `sound` section lists
weather ambience and cue positions in each passage. Cue offsets count UTF-16
code units. Check the surrounding words to distinguish nearby weather from
memories and distant events. Copy reviewed entries into the catalogue of a
new edition. The command leaves the input edition unchanged.

```json
{
  "weatherByScene": {
    "jetty": { "today": "windy-clouds", "tomorrow": "storm" },
    "mountain-pass": { "today": "snow" }
  }
}
```

Omit uncertain days. Omit the scene when neither day is known. The character
picker cannot have a forecast. Only the [supported icon codes](../src/Numa.Application/Environment/WeatherOutlook.cs)
belong here. Keep quotations and editorial notes in the private workspace.
The reader promotes the forecast at the next story midnight. A reader's
weather change overrides the current condition and leaves tomorrow intact.

For a change of place or time the automatic sound review may miss, an
edition can set `weatherSoundBreaks` in `catalog.json`. These optional entries
stop ongoing weather audio on pages starting at or beyond the break.
They leave the daily icons and story state alone. A later cue can restart
the sound. Give each scene a strictly increasing list of up to 256 word
starts, measured in UTF-16 code units from the beginning of its passage.
For example, the second sentence of `Rain fell. The cabin was sealed.`
starts at offset 11.

```json
{
  "weatherSoundBreaks": { "cabin": [11] }
}
```

### Decisions under uncertainty in format 23

The [Nika proposal](../../NumaData/books/gold-rush/adaptations/2.5.4-format23.json) covers the weekly budget, the library copy and a gardener working against a deadline.

**Estimates.** Set `range` to true on a calculation operand to read a bounded interval or an approximate amount. Arithmetic propagates the bounds. A comparison is settled only when every possible value gives the same answer. A rough “about” estimate alone cannot settle a threshold. A later exact clue can use `supersedesKey` to replace the earlier estimate. An exact observation made first also takes precedence. An estimated finding has no exact `Number` and cannot satisfy an action requiring confirmation. Division across zero and open-ended intervals are unsupported.

**Investigations.** Each `world.reality.investigations` entry supplies a key, actor ID, topic, trigger clue and two to six alternatives. Give each alternative a key, text, lists of supporting and contrary clue keys in `supports` and `against`, a `test` clue linked to a local action, and a `counterexample`. The trigger must be observed. Support is relative to the competing explanations and counts independent origins. The result is a ranking, with ties allowed. “What else could explain this?”, “Which explanation is most likely?” and “What would prove me wrong?” examine the same evidence. “Which test would tell me the most?” checks current eligibility before naming an action. A deduction can add `alternativeContraryClues` alongside its original contrary clue.

**Searches.** An `inspection.search` requires `minutes` and a distinct `incomplete` passage. Give the inspection a topic. Optional `lightFact`, `accessFact`, `distractionFact`, `ability`, `validForMinutes` and `accessActions` constrain the check. Readers can make a short attempt without learning a hidden outcome. Confirmed absence applies to the place and time examined. Only known access or expiry invalidates the remembered check.

**Confidentiality.** Send an informational message with `confidence` set to `anonymous` or `private`. An answer referring to the original message can accept or decline. After acceptance an authorised anonymous relay keeps the writer's identity out of the copy. A named breach can be discovered from a returned copy. For a local decision, `discretion` names a `messageId`, a `kind` of `decide` or `inspect`, and the three possible observations in `honour`, `exploit` and `betray`. A decision weighs `temptation`, experience and standing. Keep inspection wording neutral when there is no evidence of a breach. A sender cannot infer compliance from silence.

**Routes to a goal.** An action's `method` names a public `outcome`, exact `evidence` from its scene, `risk` and `social` implications. Optional `aliases` name the same goal. `resources` describe visible needs. Use normal action requirements for enforceable constraints. An `expense` must reference a visible balance actually debited by the action. The adviser searches declared local methods backwards through their fact prerequisites. It checks up to 48 expansions, five steps and three distinct first choices, including the total time and recorded cost for each. It never performs a proposed action. “How else can I save the clue?” compares taking a picture with making and checking a written copy.

**Agendas.** Ask “What is my schedule?” or “Can I finish cleaning the steps and keep all my commitments?” The search compares up to six known timed commitments. Use `availableAfterMinutes`, `validForMinutes` and `priority` on a team offer to establish an appointment window. An `extend` response can accept or decline extra time. An extension, delegation or withdrawal requires an eligible action and a reader decision.

**Interrupted work.** Add `rework` to a forecast's `schedule.execution`. Each entry specifies an `actionId` or `eventId` and the number of minutes to repeat. An optional `inspectActionId` provides a way to discover an unseen change. The optional `visible` wording describes the observed response. The worker keeps unaffected progress. Recheck later commitments before extending the booking.

### Reasoning across chapters in format 22

The [Nika proposal](../../NumaData/books/gold-rush/adaptations/2.5.4-format22.json) follows a letter from the library to a failed attempt with a key. [Automatic chapter review](reanalysis.md#automatic-chapter-review-in-format-22) supplies additional questions for the edition.

**Evidence.** Put a stable `originId` on an original `clue` impression. Reuse it for transcriptions and reports from the same observation. Independent observers can have different origins even when the words match. Use `originLabel` for the public attribution. If a separate observation is required to identify the source, set `originKey` to that clue. The internal ID stays private.

In another scene, add an impression with the same `observerId`, `key`, `kind` and exact `text`, plus `carryFrom` naming the original scene. Leave the action, sense and retention period on the original. A link can reference an earlier observation only if this character acquired it on this route. A new directly observed clue can set `supersedesKey` to retire an older one. Compatible calculations use the replacement value. Validation limits a correction chain to eight links and a clue to 32 dependent scenes. [Evidence tests](../tests/Numa.Checks/Core/Reasoning/Cross22Checks.cs)

**Questions.** Ask “When did the ferry really depart?” followed by “How did you work that out?” or “Could both statements be true?” Try “Who originally reported the landing was empty?” or “Are these independent sources?” An explicit subject can shift the conversation back to an older calculation. “What would happen if I waited until tomorrow?” treats tomorrow as the same time on the next story day and checks known commitments, evidence expiry and offers. A forecast spends no story time. Subject matching and follow-ups are bounded to supported English question forms and recent personal evidence. Uncertain references can require clarification.

**Persuasion.** Add `persuasion` to a deduction's `discussion`. Provide `request`, `refusal`, optional `dispute`, `caution` and `interest` from 0 to 5, and up to eight `points`. A point has a unique key, label and topic, one to eight evidence keys, a conclusion and a reply. To quote a calculation, provide its `findingKey` and use `{value}` in the conclusion or reply. The first clue allows a partial presentation. A request for further evidence does not establish agreement. A listener can accept something privately and refuse to confirm it aloud. Use `beliefRequires` for choices the listener can make later.

**Read-back.** Set `misunderstoodAs` on an informational send to model a different interpretation. A reply with `acknowledgement` set to `repeat` and `text` set to `{statement}` repeats the recipient's reading. A reply to a mistaken read-back can use `clarify` with that same placeholder to restate the originally transmitted text. Include the placeholder once in the passage and preserve the topic and message parent. An `accept`, `dispute` or `acted` reply needs corresponding evidence. Gate the sender's next choice with `messageRequires.acknowledgement` when needed. A private correction alone cannot assure the sender. [Dialogue tests](../tests/Numa.Checks/Core/Dialogue/Dialogue22Checks.cs)

**Autonomous work.** Opt a local character's event forecast into actual work by adding `execution` to `forecast.schedule`. A worker can start after a bounded `graceMinutes`, hand suitable impersonal work to a local `delegateId` or allow an urgent appointment to interrupt with `interruptible`. Use `visibleStart` and `visibleProgress` only for observable actions. Keep the final effect on the event. Without execution the schedule remains a forecast.

**Reader plans.** Join up to six steps with “then”. For example, after accepting the gate duty, returning to the steps and sending the question, try “Keep working until Graham replies then return to the gate then hold the gate”. Opening and considering the reply can consume time while preserving the pending steps. Review the revised work interval and confirm the next step. Use “cancel plan” to clear the sequence. A viewpoint change never transfers the order. [Planning tests](../tests/Numa.Checks/Core/Planning/Planning22Checks.cs)

### Connected reasoning in format 21

The [Nika proposal](../../NumaData/books/gold-rush/adaptations/2.5.4-format21.json) connects observations, work and commitments. The example runs with generation disabled.

**Calculations.** A scene's `world.reality.calculations` accepts up to 12 entries. Each operand names an observed `clue` impression or an earlier calculation by the same actor. Add an exact `quote` to isolate one value in a clue. Optional `requires` lists up to eight further observations or confirmed deductions. In this example the stamp reads 08:12 and the clock runs six minutes fast. Only after checking when fares are stamped can the reader establish 08:06.

```json
{
  "key": "departure",
  "actorId": "protagonist",
  "operation": "subtract",
  "left": { "clue": "read-fare-time", "unit": "clock" },
  "right": { "clue": "check-clock", "unit": "minutes" },
  "requires": ["check-fare-rule"],
  "result": "The ferry departed at {value}.",
  "queries": ["What time did the ferry actually leave?"]
}
```

Use `add`, `subtract`, `multiply` or `divide` with compatible units. Time uses `clock`, `minutes`, `hours` and `days`. Other units are `quantity`, `cents`, `dollars`, `euros`, `centimetres`, `metres`, `kilometres` and `miles`. Rates include `dollars/hour`, `dollars/day`, `euros/hour`, `dollars/unit`, `euros/unit`, `metres/hour`, `metres/minute`, `kilometres/hour`, `miles/hour` and `units/hour`. Chain results in their output units, including minutes for durations, metres for metric distances and dollars for cents. Ambiguous values and division by zero cannot produce a finding. Include `{value}` once in `result`. Findings update as evidence changes. A local gate can require `{ "key": "departure", "state": "confirmed" }`.

**Checking a statement.** Each of up to six `world.reality.claims` names a `key`, `actorId`, observed `source` and two to six `assertions`. Give each assertion a distinct `key` and quote its `text` from the source. All keys in a `supportedBy` or `contradictedBy` list must be available to count that side. To test a number, supply `calculation` and `comparison` (`by`, `at`, `before`, `after`, `at-most`, `at-least`, `equal`, `less-than` or `more-than`). Use `threshold` to isolate the relevant excerpt. The ferry could have left by 08:10 even if a photograph disproves the claim that the landing was empty.

An assertion can be `supported`, `contradicted`, `unverified` or `disputed`. A statement can also be `partial`, `mixed` or `selective`. Set `omittedBy` to a separate abbreviated source retaining another assertion. Observing the omission leaves the truth of each clause open to independent checks. Calculations and claims each accept up to 12 authored `queries` per entry. Matching a question after normalisation takes no story time. [Calculation and claim checks](../tests/Numa.Checks/Core/Reasoning/Claim21Checks.cs)

**Observed changes.** Book-level `observations` accepts up to 256 rules with distinct `factId`, `topic` and `text`. Use a reader-visible fact or local fixture. Supply `absent` text for removal of a non-fixture fact. Give each fixture state its own rule. Optional `sense` defaults to sight and also accepts hearing, touch or smell. Optional `validForMinutes` runs from 1 to 5,256,000. Reuse an inspection topic to let a later observation revise it. The observer needs access and the required sense. For an action, a witness must actually see or hear it through the specified sense. On entry, the scene arrival’s `requires` can identify a fixture state the viewpoint discovers. The engine distinguishes `caused`, `witnessed` and `discovered` changes.

Visible balances, item transfers, appointments and agreements also generate records for the people who know about them. Try “Why did I change my mind about the catch?” or “What has Graham promised to do?”

**Discussing a conclusion.** Add `discussion` with `topic`, `listenerId`, `question` and `reply` to a viewpoint character's `world.reality.deductions` entry. “Why did I doubt the harbour log?” uses the evidence held then. “Ask Ivy to explain the discrepancy” and “Show Ivy the evidence” require a currently supported conclusion and an available listener. Sharing follows the actual proof, up to 12 direct clues and 600 characters, subject to language, perception and who can overhear. “Keep the conclusion to myself” withholds it until “Reconsider the conclusion”.

**Corrections and receipts.** Set `message.corrects` on a fresh `send` to the ID of an earlier transmission with the same sender, recipient and topic. Both statements use `intent: "information"`. Correction, reply and forwarding links must be acyclic and at most 16 links deep. For a calculated statement set `findingKey` to the sender's current local calculation and put a single `{value}` in the message text and matching passage. The engine fills it at transmission. Keep this send free of speech spans, commitments and reply variants.

Understanding a correction revises that recipient's account. A late older copy cannot reverse it. Forwarded copies retain the version sent and each further recipient needs their own update. Reminders use up to 128 recent receipts and 64 eligible earlier decisions to identify people the actor informed and actions based on superseded knowledge. A completed action with `beliefRequires` or a non-stale `knowledgeRequires` can leave a record of the version used. Correcting it leaves the action in the journal. [Dialogue and receipt checks](../tests/Numa.Checks/Core/Dialogue/Dialogue21Checks.cs)

**Future instructions.** Try “When Graham replies, open his message”, “When the delivery arrives, inspect the package”, “When I have enough money, pay the outstanding bill” or “If she mentions the letter again, ask where she found it”. Use one follow-up per condition, up to 200 characters and eight active instructions. A new reply, observed delivery, known funds sufficient for the cost or a heard mention can trigger a reminder. A reminder can precede the opportunity to act. Use `carry out N` to confirm one matching local step or `cancel intention N`. The engine rechecks availability at confirmation.

**Time and commitments.** Ask “Can I finish cleaning the steps and still get back in time to hold the gate?” Estimates combine remaining work, known travel, interruptions and deadlines. A round trip can include one or two inspections at one site. Route search uses the last 128 turns, up to five edges and 48 expansions. Advice is available through 4,096 turns. Explicit time budgets span 1 to 1,440 minutes. Advice leaves the choice of working, returning or renegotiating to the reader.

For a character's planned action or event, `forecast.schedule` requires positive `workMinutes`. Add nonnegative `travelMinutes`, `returnMinutes`, `preparationMinutes` and `reserveMinutes` as needed. The total and optional `withinMinutes` are bounded by 525,600 minutes. Optional `priority` ranges from 1 to 10 and defaults to 1. Omit `waitMinutes`. The character checks the full interval against commitments and the calendar. The estimate itself spends no time. [Planning checks](../tests/Numa.Checks/Core/Planning/Planning21Checks.cs)

**Verification.** [Virtual reader discovery](reanalysis.md) checks measurements, assertions, observations, conclusions, corrections, intentions and deadlines on reachable paths. For format 21, `discover` records at most one verification path per category, up to 18 in total. Use `replay` to reproduce a recorded example. A bounded search can miss an opportunity, so review coverage alongside the [connected reasoning checks](../tests/Numa.Checks/Core/Reasoning/Connected21Checks.cs).

### Practical reasoning in format 20

The [Nika proposal](../../NumaData/books/gold-rush/adaptations/1.17.17-format20.json) extends the gate and kitchen steps. The example works with generation disabled.

**Inspection.** An action's `inspection` names a hidden `fact`, a `found` passage and an `absent` passage. Keep the action label and introductory passage neutral. Use `itemId` for a physical item, `sense` for the required perception, `topic` for a dated observation and `foundTo` for a destination on success. A private outcome fact cannot also guard the action. The reader can attempt the check when the object and required sense are available. The first turn of a return journey cannot disclose the answer. [Inspection and fork checks](../tests/Numa.Checks/Core/World/Inspection20Checks.cs)

**Interrupted work.** Format 20 named activities preserve the worker, location, elapsed minutes and next uncommitted phase. Optional `timing.work` fields are `resume` for alternate commands, `tools` and `materials` for stable item IDs, `resetBy` for local actions and `resetEvents` for witnessed setbacks. Use ordinary phase and completion effects for consumed resources. Inventory controls access to the actual tool. Reaching a phase exactly as work stops defers its effect until the next committed continuation. Completed work stays closed unless a specified setback undoes it.

**Conditions.** Try “Keep working until Graham replies or someone arrives, whichever happens first.” Reading a reply consumes its own time. “Resume what I was doing” then spends just the remaining work time. “Wait ten minutes, unless the weather gets worse” combines an observation with a deadline. An instruction such as “If he refuses, ask when he’ll return” requires a recognised contact. An observed refusal prepares the follow-up for confirmation. The reader retains the decision to speak. [Activity checks](../tests/Numa.Checks/Core/World/Activity20Checks.cs)

**Messages and commitments.** A draft or revision can give an `intent` and topic. A reply can provide `replies` containing distinct intent and text pairs. An unrecognised purpose uses the original text. A `messageRequires.intent` guard applies when the recipient has understood the message. An optional `commitment` quotes the common `terms` and names a `resultFact` and `withinMinutes`. The sender incurs the commitment on transmission. The recipient learns the terms on understanding. Seeing the resulting condition alone does not establish who caused it.

**Responsibility.** A team offer may set `validForMinutes`, a mutually visible `untilFact` or a `resultFact` that another method can achieve. Use `prevented`, `forgot`, `refuse`, `delegate` with `delegateId`, or `renew` with a fresh duration. The participants judge the evidence available to them, including disputed credit and false claims. Trust, suspicion, resentment and willingness to renegotiate can change. [Mail and accountability checks](../tests/Numa.Checks/Core/World/Mail20Checks.cs)

**Deduction.** A `world.reality.deductions` entry can use another conclusion by the same actor as a clue. Each `alternativeClues` array supplies an independent route. A `contraryClue` and `refutation` can overturn an inference. Cycles are rejected. The engine considers at most 64 proofs per conclusion and prevents two routes drawn from the same observation from counting as two witnesses. New findings, corrections and withdrawals of certainty appear only for the relevant viewpoint.

**Source reliability.** Each observer learns from later verifications of a particular speaker's claims on a topic, separately for private and public exchanges. Up to eight independent checks from 128 relevant receipts affect that assessment. Evidence lost to the observer and private checks by someone else cannot supply confirmation. [Reasoning checks](../tests/Numa.Checks/Core/Reasoning/Reasoning20Checks.cs)

### Conversational reasoning and conditional waits in format 19

The [Nika proposal](../../NumaData/books/gold-rush/adaptations/1.17.15-format19.json) links the gate conversation, the gardener's assessment and work on the kitchen steps. Earlier packages continue to load. The reader can use the new language and planning features on supported earlier data.

**Dialogue.** Give an authored binary question two distinct spoken answers and explanations. The listener can use the order in the question, synonyms, negation, corrections and qualifications. An uncertain reply carries less weight. A short ambiguous reply prompts clarification when the alternatives are recognisable. A sentence can also open a second question. Use an addressed conversation with a matching topic and reply form for its answer. Unanswered parts persist across saves. [Dialogue tests](../tests/Numa.Checks/Core/Dialogue/Dialogue19Checks.cs)

**Evidence.** A delayed report keeps both its observation and receipt dates. A decision weighs the observer's direct evidence, independent origins, assessed credibility and perceived interests. An unresolved tie leaves the belief requirement unmet. A challenge such as “How do you know?” concerns the most recent attributed testimony in the encounter. A speaker may explain, correct, defend or withhold it. A named source needs shared evidence that both participants could identify. [Evidence tests](../tests/Numa.Checks/Core/Reasoning/Belief19Checks.cs)

**Investigation.** An initiative's `inquiry.decision` contains a later `planId` and 2–8 possible `findings`. Each has a distinct `text` and a positive integer `likelihood`. Percentages sum to 100. The later alternatives share the same actor, site and trigger. Their forecasts can depend on the finding. The actor estimates the advantage of selecting a response after learning the answer over choosing a fixed response now. A test with no decision value is skipped. Actual knowledge still needs an accessible observation or source. Hypothetical findings stay private.

**Route advice.** A question such as “How can I inspect the board?” can lead to advice about a return journey. The search uses up to 128 recent turns, five steps and 48 expansions. It preserves the reader's control over each step and rechecks local conditions on arrival. Hidden contents cannot change the route advice. [Planning tests](../tests/Numa.Checks/Core/Planning/Planning19Checks.cs)

**Conditional time.** Use “Wait for Graham’s reply” or “Wait until Graham replies, but no longer than ten minutes.” A wait without an explicit limit covers up to 60 story minutes. An explicit limit covers 1–1,440 minutes. An earlier observable interruption or deadline takes priority. Delivery leaves the reply unread. A second request while it is waiting offers the eligible opening action.

“Tell me when the gate opens” sets a one-shot reminder. “If nobody calls by noon, remind me to leave” records a deadline and an absence condition. The reminder cannot make the reader leave. Use `cancel intention N` to withdraw a saved reminder. The reader can also use `Keep working until somebody arrives` where a local timed action has `timing.activity` set to `working`. Normal eligibility, phases and interruption text apply. Only completed phases earn their effects. [Watch tests](../tests/Numa.Checks/Core/Planning/WatchChecks.cs)

### Answers, initiatives, carriers and shared work in format 18

The [Nika proposal](../../NumaData/books/gold-rush/adaptations/1.17.15-interactions.json) gives a complete example at the gate. The example works with generation disabled.

**Answers.** A conversation can specify up to 16 `answers` to an audible question. Each entry supplies `phrases` and an `outcome` of `answered`, `partial`, `refused`, `evaded` or `misleading`. A `signal` requires sight. An optional `explanation` identifies an existing competing motive. A `reply` names a local exchange on the same topic. Only that exchange runs. The reader retains control over the physical action that would ordinarily prompt it. A bare answer needs a unique live question and addressee. A later witnessed action can contradict an earlier answer. Older motive probes support conservative matches against the question and its explanations. [Answer checks](../tests/Numa.Checks/Core/Reasoning/AnswerEvidenceChecks.cs)

**Independent evidence.** Name an observation or account's `source` when several cues share an origin. Reports and forwards preserve the original source. A motive cue may give a visible `contextFact` whose change justifies reassessment. For an account requirement, `minimumSources` accepts 1–32 independent current sources. Repeating an observation during one visit, quoting a single report through several people or rereading a message cannot supply independent confirmation.

**Knowledge over time.** Set `validForMinutes` on an account, send or answer. Time runs from observation or transmission, including time spent waiting for delivery. A local `knowledgeRequires` names a `topic`, an optional `text` and a `status` of `current`, `stale` or `changed`. A change requires a later conflicting observation or correction known to that character. Expiry alone says nothing about what replaced a condition. The reader can ask for an earlier observation with a request such as `recall catch position yesterday`. [Time and replay checks](../tests/Numa.Checks/Core/Memory/HistoryDiscoveryChecks.cs)

**Initiatives.** A delayed event can specify `initiative` with `value`, `cost`, `disclosureCost` and `graceMinutes`. Group alternatives under one `planId`. At the due minute, the actor weighs the feasible alternatives using forecast, relationship, evidence, availability and disclosure cost. A direct response needs the sending action as its trigger, a `messageId` and a local recipient `responseId`. Budget time for delivery and any required reading, understanding and answering. A missed call can prompt a separately authored call. Taking control of the actor at decision time leaves that choice with the reader.

An `inquiry` names a `topic`, `question` and optional `maxAge`. An actor can check a cited `observation` through a specified `sense` or ask an available `sourceId`. The current scene must still support the observation. The actor can seek a missing, old, uncertain or disputed answer. A report remains subject to the source's knowledge, willingness to disclose, language and the listener's actual access. [Initiative checks](../tests/Numa.Checks/Core/Characters/InitiativeChecks.cs)

**Objects and enclosures.** Use `carrierId` to place a document or physical letter in an existing item. An electronic `attachmentId` names an accessible document to copy at transmission. A `carrier` action names the carrier, an `itemId` or `messageId`, an evidence excerpt and the operation `attach`, `inspect` or `detach`. An inspection has a neutral passage and a separate `found` line. The recipient discovers a hidden letter only on inspection. Physical item types can have a `capacity`. Each enclosing object needs access, and an item cannot contain an ancestor.

**Cooperation.** Each `team` operation names a project, role, kind and evidence. An `offer` assigns the viewpoint's contribution with a `partnerId` and `task`. It can include a private `motive`, an immediate `response`, a `counterTask`, a `misunderstoodAs` interpretation or an existing accepted agreement via `fromAgreement`. Other operations include `counter`, `accept`, `decline`, `clarify`, `withdraw`, `contribute`, `shirk`, `sabotage`, `claim` and `inspect`. Each participant keeps a separate record. Gate a consequence with `teamRequires` using the project, role, observed status and optional `alsoCompleted` roles or `creditId`. [Carrier and cooperation checks](../tests/Numa.Checks/Core/World/CarrierTeamChecks.cs)

### Reasoning and communication in format 17

The reader and Studio use the same local rules. Earlier editions also benefit from revised prediction feedback, elapsed-time recall and the comparison of previously recorded claims.

**Statements and observation.** The claim comparator checks supported times, amounts, units, negations, intervals, qualifications and changes of period. Use mutually exclusive propositions on one topic. A partial answer can be compatible with an earlier one. A daily rate converts to weekly pay only with an evidenced `world.social.payPeriod` containing `paidDaysPerWeek` and an exact local `evidence` quote.

An `attention` entry in `world.social` identifies an `observerId`, local `evidence` and optionally a `speakerId`. Set `distance` to `close`, `near` or `far`, and optionally add a `barrier` of `door`, `glass` or `wall`, a `distracted` flag and a `noise` array of weather conditions. In `fragments`, pair an exact `line` with the shorter `words` the observer can catch. A fragment supports partial recollection. Seeing people speak supplies only the visible interaction. Typed whispers and shouts use these same checks. [Statement and attention examples](../tests/Numa.Checks/Core/Memory/MeaningAttentionChecks.cs)

**Learning and interpretation.** Further witnessed actions within the original forecast window revise the same prediction. A `learning` test can also name `reminder`, `deliberateFailure` and `thirdPartyCorrection` triggers. The narrative scores for independent success, independent correction, prompted correction, another person's intervention and failure are 100, 90, 55, 20 and 0. Deliberate failure doubles the usual adjustment. A new interpretation always uses the original odds.

For competing explanations, add `motives` to a witnessed choice. Each cue supplies `observerId`, `topic`, `evidence` and `weights` with an `explanation` and signed `delta` for each alternative. A conversation or forecast outcome can check a `motive` with `subjectId`, `topic`, `explanation`, `minimum` and `margin`. Use `probe: true` for a diagnostic question when multiple explanations still have similar support. Each observer learns only from the evidence that reached them. [Behaviour and motive examples](../tests/Numa.Checks/Core/Characters/BehaviourMotiveChecks.cs)

**Daily activities.** A `calendar.schedules` entry specifies an `actorId` and up to 48 non-overlapping `activities` in the book's day. Each has a `start` minute, `duration`, `sceneId`, `kind` and local `evidence`. Kinds are `work`, `sleep`, `free` and `travel`. Travel requires `to`. Adjacent activities must meet at the same place. Gaps are free time at the previous location. For an event `appointment`, specify `duration` and a `conflict` policy. Use `miss`, `postpone` with `graceMinutes`, `delegate` with an eligible `delegateId`, or `interrupt` for work marked `interruptible`. [Schedule examples](../tests/Numa.Checks/Core/Planning/ScheduleChecks.cs)

**Messages.** A choice's `message` contains an `id`, a `kind` and exact local `evidence`. A `draft` or direct `send` defines a `recipientId`, `channel` (text, email, letter or phone), `topic`, `text` and optional `language`. Cite the words exactly in the outcome. A draft can be revised with `revise`, abandoned with `abandon` or transmitted with `send` using its saved words. Outgoing operations accept `delay`, `readReceipt` and `replyWithin`. Times use story minutes.

The recipient can `read`, `understand` or `ignore` a delivery. Opening a message can send a receipt. Understanding it requires the language and grants the content. Replies and forwards use `answer` or `forward`, a fresh ID, channel, recipient and `sourceId`. A forward preserves the original words. A reply closes the sender's request once its answer is understood. A `messageRequires` guard uses an ID and a `status` observable to the actor. A missed call and an unanswered request reveal only their outcomes. [Message and replay examples](../tests/Numa.Checks/Core/Memory/ExperienceChecks.cs)

### Character experience in format 16

The following fields are optional. Older packages and saved readings load with their original edition. All effects use the same local checks in the reader and Studio.

**Personal episodes.** Use **Explore → Wait and plan → Recall a detail** or type `recall: photograph of the letter`. The current character can recall their own committed choices across the journal, including older saves. Elapsed story days, emotional significance, similar later experiences and spaced rehearsal affect retrieval. A routine episode can fade to a partial recollection. Format 17 also accepts `episode.importance` from 0 (routine) to 3 (defining). The reader can link up to four related events through an acquired item or a chain of copies. It checks which details the character can disclose, including the location, story minutes, known participants, outcome and consequences. A local action can supply `episode` with `purpose`, an optional `expectation` and an exact `evidence` excerpt. Expectations describe the actor's earlier understanding. A subsequent change of mind or loss of the object leaves the historical action in the journal. [Episode checks](../tests/Numa.Checks/Core/Memory/EpisodeChecks.cs)

**Learning and strategies.** Put a `learning` test on a forecast outcome. Supply `subjectId`, `task`, `context`, `withinMinutes`, and `success` and `failure` triggers with a scene ID and action ID. The two signals need distinguishable witness descriptions. A witnessed result adjusts later predictions by one quarter of the prediction error for that observer, subject, task and context. An unseen event or a result after the deadline contributes no feedback. A strategy on an independent event uses a stable `key`, stages `from` and `to`, a shared `budget` and optional `cost` and `minimumSpent`. Start at `start`. A successful last step reaches `finished`. Other steps reaching the budget lead to `abandoned`. A `delegateTo` step needs a scheduled request and an understood expression of support, followed by a step from `recruited` for the delegate. [Learning and strategy examples](../tests/Numa.Checks/Core/Characters/LearningStrategyChecks.cs)

**Claims and evidence.** Use a single proposition per topic. A spoken `account` with `basis` set to `cover` identifies the speaker, audience, exact claim and the speaker's known `truthFact`. A `disclosureRequires` condition checks the actor's own `asserted`, `heard`, `maintaining`, `verified` or `disputed` history. Optional fields are `subjectId`, `text` and `minimumCost`. Each distinct incompatible version still maintained with other listeners adds one to the base cost of one. Comparisons normalize case and punctuation. A witnessed correction updates its audience.

A local action's `document` needs a `kind`, stable `id` and verbatim `evidence`. An `original` defines a name, topic and the words available on that route. A `copy` or `send` needs a fresh ID, name and `sourceId`. A transcription can specify a shorter exact excerpt. Sending creates a copy for `recipientId`. Moving transfers the existing item. A `hide` and `find` share a named surface, with a neutral search and a `found` line on discovery. A `verify` operation checks access, vision and comprehension before adding evidence. A `delete` removes only that copy. Pair these operations with existing item facts when those facts also govern choices. [Evidence examples](../tests/Numa.Checks/Core/Reasoning/EvidenceChecks.cs)

**Time and practical constraints.** Add `world.opportunities` and `world.contexts` entries with an `actionId`, an exact local `evidence` excerpt and up to four `alternatives`. Time windows have a `label` and use story minutes for `expiresAfter`, `deterioratesAfter`, `holdMinutes` and `reopensAfter`. The optional local controls are `reserveAction`, `withdrawAction` and `reopenAction`. With `untilWait`, an explicit wait withdraws the offer until it can be checked again. A context can require `needsSpeech`, a `listenerId`, or `secureFragile` for items marked `fragile`. The reader considers existing grip, tool, capacity and storage rules when suggesting an alternative. [Opportunity and context examples](../tests/Numa.Checks/Core/Actions/OpportunityChecks.cs)

### Decisions, conversations and physical actions in format 15

The compiler selects format 15 for the fields below. The reader also accepts formats 1–14. All of these rules work with generation disabled. A Studio draft uses choice labels for local action references in cited world rules. A published edition uses stable action IDs.

**Estimates and questions.** A spoken conversation beat can give its direct listener a private `inference` about the speaker. Each estimate has `subjectId`, `topic`, `text` and an optional `aspect` of `belief` (default), `knowledge`, `suspicion`, `desire`, `intention`, `heard` or `claim`. Set `aboutId` for what the subject believes about another participant. An actor can require these estimates in a conversation's `estimates` list or a forecast outcome's `estimate`. New evidence updates that observer's understanding. Hearing a claim and believing it are separate records.

An ordinary `whenAddressed` rule matches the speaker and the subject of the question. Use an optional `reply` to specify `aliases`, a question `form` and an `outcome` of `answered`, `partial`, `deferred`, `evaded` or `refused`. Forms are `who`, `when`, `where`, `why`, `how`, `what`, `whether` and `request`. A follow-up can require `after` to be `pending`, `partial`, `deferred` or `evaded`. Questions left open can resume when the listener is available. The response is resolved when the reader asks. [Conversation examples](../tests/Numa.Checks/Core/Dialogue/MindDialogueChecks.cs)

**Competing priorities.** Add a `forecast` to a choice or to every alternative in an event plan. Cite the passage verbatim in `forecast.evidence` for a choice or in the event's `evidence` for a plan. The actor evaluates each supported outcome as weight × value × likelihood / 100. Costs have negative values. A priority has one weight across the alternatives. Optional `belief`, `estimate` and `situation` conditions use evidence available to that actor. A predicted `reaction` can adjust likelihood through the actor's current opinion of the other participant. An independent plan can have one effect-free option with `waitMinutes` for a single reconsideration. Predictions stay private. The reader retains control over the viewpoint's legal choices.

```json
{
  "forecast": {
    "evidence": "The last ferry leaves at noon.",
    "outcomes": [
      { "priority": "time", "weight": 4, "value": 5, "likelihood": 80 },
      { "priority": "fare", "weight": 2, "value": -3 }
    ]
  }
}
```

**Missed events.** Give an event a local trigger or entry, positive delay, exact local `evidence` and an `expectation` such as `{"sense":"hearing","words":"All aboard.","text":"The usual call never came."}`. Supply exactly one of `words`, `topic`, `eventId` or `itemId`. Use `speakerId` to specify whose words or report the observer expects. A watched event needs an unconditional local discovery and an eligible observer. An item check refers to its original surface. For other cues, `priorObservations` can require repetitions before the actor expects a routine. A missed cue can create an observer's memory or change their private facts. A subsequent choice can check the memory with `beliefRequires`. [Plan and expectation examples](../tests/Numa.Checks/Core/Actions/StrategyChecks.cs)

**Interruptions.** Give a timed choice a `timing` object with an authored `interrupted` outcome. Each optional phase has a `minute` offset and fact changes in `add` or `remove`. Offset zero starts the activity. Later phases occur strictly before its duration. Scheduled events resolve before a simultaneous checkpoint. When an interruption stops the choice, elapsed time and completed phases survive. Arrival, the success passage and completion effects require finishing the choice. [Timing examples](../tests/Numa.Checks/Core/Actions/InterruptibleChecks.cs)

**Interchangeable tools.** A physical item type can declare up to twelve `functions`. A function is usable while held outside storage. Set `inPlace` for a visible, reachable item on a local surface, `freeGrips` for extra support, and `disabledBy` for conditions that disable this use. A world law can gate a choice through `requiresFunction`. For an operation or adjustment, put `{tool}` in its prepared command. The reader offers distinct usable methods and remembers the chosen implement. Use `requiresTool` for a unique object.

```json
{
  "physicalItems": [
    { "name": "pencil", "functions": [{ "key": "mark", "disabledBy": ["broken"] }, { "key": "point" }] },
    { "name": "pen", "functions": [{ "key": "mark", "disabledBy": ["dry"] }] }
  ]
}
```

**Recall across editions.** In a character scene, use **Explore → Wait and plan → Recall a detail**, or enter `recall: the office`. The reader checks the active character's eligible memories and acquired knowledge, marks partial or conflicting evidence and acknowledges missing evidence. The answer is recorded in the journal at the same story minute. Earlier branches keep the accounts available at that point. [Tool and recall examples](../tests/Numa.Checks/Core/Memory/FunctionRecallChecks.cs)

### Personal perspectives, physical limits, time and music in format 12

The optional [narrative rules and volume fields](narrative-depth.md) bind setups, costs, perception and payoff to eligible actions. [Social events](society.md) can include understood exchanges, contests and bounded recurrence. Both use format 12. Earlier packages remain readable. The [semantic index](semantic-world.md) is a private authoring report.

- [Character perspectives](character-reality.md) cover observer-specific recognition, impressions, hypotheses, personal boundaries, groups and reports.
- [Evolving concepts](evolving-concepts.md) describes the optional physical profile on a scene and chained events or sensory hints on an event rule.
- [Plans and story time](reader-intentions.md) describes the optional calendar, shared encounters, routines, director events and time passages.
- [Cinematic reading](cinematic-reading.md) covers an optional score and the Studio illustration register.

Reading-specific concepts, instructions, historical corrections and study receipts are saved with the reading. No new fields are required for an earlier edition. [Import review](import-quality.md) keeps manuscript evidence separate from changes in an individual preview.

### Rules, character interaction and media in format 11

- [World laws](world-laws.md) bind local principles to grounded actions and consequences, including partial success and bounded quantities.
- [Social dynamics](social-dynamics.md) link current capabilities, accounts, directed relationships, objectives and multi-person exchanges.
- [Adaptive media](adaptive-media.md) supports expressive voices, moving sound sources and reviewed alternatives for different visual states.

Each is optional. The shared reading format also retains [new locations, people, items and chapter commitments](living-world.md). An earlier edition keeps its original prepared content and can use those reading-specific additions. New citations belong to the Studio draft. Publish a new edition to use the reviewed rules.

### Character development and linked volumes in format 10

The [character development guide](character-development.md) describes the evidence, action labels and validation used by Studio. A published scene can declare `world.development` and an edition can group alternative `eventRules` by `planId`. Each reading keeps its own experience history and the reasons for any changes of plan. Provider input excludes private decisions and internal ratings.

The [linked volumes guide](linked-volumes.md) describes reciprocal `volumes` declarations, shared identities and the separate information available to each character.

### Reading-specific state

An action sequence saves the pending requests with the current moment. An exact label such as "Wait and then listen" remains one action. Each submitted step must pass the same checks as a single request. A new passage with intervention points, a change of viewpoint, an ending or entry into a diversion stops the queue.

Reviewed additions are limited to three per opening. The active viewpoint can recall up to twelve recent additions. An observation gives no automatic right to talk, take an object or travel. Only an explicit commitment leaves the original route. Each reviewed continuation supports up to eight choices across four levels, with an ending on every path. Readers can ask for further reviewed actions while a branch is active. Saved choices, including alternate endings, replay without a provider.

### Passage sound cues in format 9

A scene can carry `passageSounds` with `start`, `length` and `cue` for each entry.
The positions count UTF-16 code units in the scene's passage. Each entry names a
bundled ambience or effect and points to the words that establish it. The reader
uses the cues as those words come into view. A scene can still supply an opening
`ambience` and the sound director can respond to the reader's actions.

### Described sounds in format 14

A passage cue can carry a `design` with a physical `description`, a `mode`
of `once`, `intermittent` or `continuous`, and optional `search` and `seconds`.
Use the ordinary cue identifier when a bundled recording is suitable. The
`custom` identifier accepts a design for a distinct sound outside the bundled
collection. The offset and length still identify the exact audible evidence.
Recording searches use generic physical terms. The listener’s visible passage
determines when the cue can enter the mix.

### Scene world rules in format 8

A character scene can have a `world` object. The following example assumes the scene already contains the listed objects, participants and choices. Rules bind to existing entities. They create no new destinations.

```json
{
  "senses": ["sight", "hearing", "echo"],
  "witnessSenses": { "guide": ["sight"] },
  "perceptions": [
    { "sense": "echo", "text": "Two taps bounce back from the arch.", "blockedBy": ["storm"] }
  ],
  "outOfReach": ["bell"],
  "exposures": [
    { "itemId": "ledger", "environment": "rain", "condition": "wet", "observation": "The ink runs." }
  ],
  "routes": [
    { "actionId": "cross", "minutes": 7, "distance": "fifty yards", "requiresFact": "gate-open", "blockedBy": ["fog"] }
  ],
  "requirements": [
    { "actionId": "read", "itemId": "ledger", "sense": "sight", "blockedCondition": "wet" },
    { "actionId": "dry", "restoreItemId": "ledger" }
  ]
}
```

A declared set of senses is exhaustive for that participant in this scene. Absence of a profile preserves ordinary perception. An empty set permits no sensory channel. The book may name additional channels. Witness access also requires the appropriate opportunity to observe or hear. A storm with rain activates rain exposure. An item carried away before the exposure retains its earlier condition. A saved change follows the item's stable identity until a subsequent change or restoration.

A route is one directed journey between different places for the same actor. Its minutes specify the total duration, including any time already assigned to the action. An optional distance preserves the manuscript's words and units. A change of viewpoint never creates an inferred journey. A scene must retain an unguarded way forward when a conditional route or action becomes unavailable.

In a Studio draft wrap each rule in `{ "rule": ..., "basis": "source", "evidence": { "paragraphId": "...", "quote": "..." } }`. A reviewed inference uses `"basis": "inferred"`. Bind each draft action to the exact choice label in `actionId`. The compiler resolves that label to the action ID after choices are ordered. Only a source-backed distance may be copied into an eligible route. Studio keeps the citations and excludes later observations from the current proposal. Older packages and cached world plans remain usable without adding rules.

### Viewpoint capabilities and item uses in format 7

A character scene can declare what the acting character can do at that point. The same role may have different capabilities later. The book supplies the vocabulary of abilities and limits. Three optional flags also constrain the engine's automatic carrying, storage and exchange actions. Unknown flags may be omitted. An example of scene fields follows.

```json
{
  "capabilities": {
    "abilities": ["Detects motion through the stone", "Absorbs moisture at the roots"],
    "limits": ["Rooted to one stone"],
    "canCarry": false,
    "canUseStorage": false,
    "canExchange": false
  },
  "surfaces": ["stone"],
  "initialPlacements": [{"id":"dew","name":"morning dew","surface":"stone"}],
  "itemUses": [{
    "itemId": "dew",
    "label": "Absorb the morning dew",
    "aliases": ["Draw in the dew"],
    "passage": "The last droplets vanish into the roots.",
    "consumedOnUse": true
  }]
}
```

Studio records a citation and evidence basis for each proposal. A scene can have up to 16 uses. Each references a local placement or a particular possession by ID. The engine rechecks custody and access when resolving the action. An item belonging to someone else, on loan or missing from its location cannot be used through its old placement. Reusable objects stay available. A consumed object keeps its identity so revisiting the scene cannot restore it. A location claim can supply replacement wording when the object is absent.

Matching accepts first-person English requests such as "I absorb the morning dew" and the book's own labels and aliases. The live reasoning check can match a paraphrase to an eligible choice. It cannot grant an unlisted effect. Novel local moments need visible support and an independent review of the proposed text and follow-ups.

### Character observations and communication in format 6

Studio stores each character detail as a label, a verbatim value and a source citation. The label can come from the story's own vocabulary. A later observation may change or contradict an earlier one. Private labels and source extracts remain in Studio. In a character scene, `characterDetails` can link a character ID to the start and length of a disclosed phrase in the passage. Offsets count UTF-16 code units. An alternate opening that omits the description does not create that memory.

A cast profile can have a `communication` object. A scene may supply a complete override in its own `communication` dictionary keyed by a present character's ID. Studio applies observations in source order. A response specific to one encounter is limited to that encounter. Two example overrides follow.

```json
{
  "communication": {
    "guide": { "speaks": ["Harbor", "Echo"], "understands": ["Harbor"], "doesNotUnderstand": ["Echo"] },
    "companion": { "speaks": [], "understands": ["Harbor"], "signal": "taps the glass twice." }
  }
}
```

- Language names are manuscript terms. Each list has a limit of 12 distinct names. A spoken language is presumed understood unless the profile supplies different receptive abilities. An explicit `doesNotUnderstand` entry excludes that language. Empty `speaks` or `understands` lists mean none.
- A signal is a short observable verb phrase. A signal without any spoken language specification supports a nonverbal response. Unannotated participants keep the edition's ordinary dialogue behavior. Language and signal rules are independent of identity and reading voice.
- Each spoken line requires a language understood by the speaker and the intended listener. A quoted command without a language uses the first compatible option. An unavailable language is rejected before a turn is committed. A participant who understands but cannot answer in words may give a signal. Signals are available as a separate interaction even without shared speech. A witness who cannot understand retains no words or topic.
- An authored account may specify `language`. If omitted, the speaker uses the first declared language or the edition default. Reports and verbal requests select an available common language. Witnesses are checked against the actual language used.
- A signal records an observation. It grants no automatic translation, agreement, ownership or story fact. Read-aloud playback treats it as narration.

### Reading voices in format 5

A character may have a `readingVoice` alongside its public description. The profile describes a performance. Each speech engine chooses its own voices for that performance.

```json
{
  "range": "neutral",
  "age": "teen",
  "locale": "fr-CA",
  "delivery": "measured"
}
```

| Field | Accepted values | Default |
| --- | --- | --- |
| `range` | `neutral`, `masculine`, `feminine`, `unknown` | `unknown` |
| `age` | `child`, `teen`, `adult`, `older`, `unknown` | `unknown` |
| `delivery` | `neutral`, `calm`, `gentle`, `brisk`, `lively`, `measured`, `firm` | `neutral` |
| `locale` | Language tag with optional script and region, such as `fr-CA` | Manuscript language |

Studio keeps source quotations in the editorial draft. A regional accent needs evidence of how the character speaks. The reader ignores an accent that would change the language. Published characters have no provider-specific voice IDs. The reader derives an opaque key from the book and character IDs to keep dialogue consistent across perspectives, forks and rereads.

Existing attributed speech spans mark the voiced words. A short attribution can share a displayed paragraph with a quotation. Only the quotation uses the speaker's voice. Pagination and source stops preserve the split without changing saved text, sound offsets or reading state.

## Places, possessions and encounters

A scene can declare a stable `placeId` and name the reachable shelves, tables or drawers in `surfaces`. Reuse the ID where two viewpoints can reach the same physical site. Different houses or rooms with similar names have distinct IDs. A saved item keeps its individual ID, its holder or physical placement, and any outstanding loan. Objects in drawers become visible when the reader searches the drawer.

A particular possession has an `id`, a `name` and its initial `holderId`. In a Studio draft, include a source citation in `evidence`. A later scene may declare the same possession for another entry point. The first encounter establishes custody for that reading. For a two-way exchange, give the choice an `exchange` with `personId`, `giveId` and `receiveId`. Optional `lendGiven` or `borrowReceived` records that the named object is due back. Supply a choice readers can still take if either item has moved.

Studio scenes can share an `encounterId` so a reader can change perspective during the same encounter. Identify the same physical place, put the characters in one another's presence and cite a common source paragraph. A participant can have evidence for seeing actions, hearing speech, accepting or declining an offer, or lending an item. A recollection can point to a later episode on the same character's route with `callbackTarget.order` and `callbackTarget.evidence`. The reader must have made the choice that earned the recollection.

## Optional story developments

The edition's `arcs` list can be empty. An arc can carry a free-form `kind` in the manuscript's terms. A beat identifies the scenes where it matters and can supply `requires` and `forbids` fact IDs. Multiple arcs can be active independently. Only stages marked for reader disclosure with viewpoint-visible conditions can enter a reader prompt.

On upload, Studio samples passages throughout the book and keeps exact citations for the stages it identifies. Two ordered changes can occur in a single paragraph. The author sees their descriptions and sources under **Story threads**. A thread may connect an earlier action with a later opportunity. The compiler records whether that viewpoint took the earlier action. Different readings can therefore reach the same chapter with different options.

An editorial thread connection can also carry an optional `alternative` with its own `opening` and `followup`. Each turn supplies a label, one to three aliases and a passage. Both paths use the same cited moments and participant. Choosing one opening closes both openings and earns just its own one-time follow-up. Skipping the decision earns neither. Studio checks for conflicting commands and duplicate outcomes. English analysis can propose this pattern when both options fit the source. Existing analyses and published editions keep their original choices until revised.

A choice can carry an `emotionalEffect` when a present character experiences the act. The effect supplies a private memory and feeling for the recipient, a visible response at a later encounter and a one-time follow-up. Generated choices cite the source passage that supports the interaction in the editorial draft. Motives, trait changes, emotional effects and wider threads are all optional.

Set a scene participant's `canConverse` when the viewpoint can address them, including through signals. Use `hearsSpeech` for nearby listeners and `observesActions` for witnesses of gestures. Only mutually experienced exchanges are eligible for shared dialogue recall.

## Story logic

- **Arcs and beats** organise scenes into named threads. An arc can be marked
  reader-visible; only its current beat is supplied to the prose or menu model.
  Arc labels describe structure and do not force a particular sequence of actions.
- **Scenes** locate an event in time and place, identify the current viewpoint,
  describe what is observable and list the people present.
- **Facts** describe story state, including possessions, knowledge and events.
  Their viewpoint scope prevents one character's private knowledge from
  becoming another character's knowledge.
- **Relationships** use facts of kind `relationship` with a `relationship`
  object containing `from`, `to` and `aspect`. Both ends refer to character
  profiles. For example, an action can add `chen-trusts-handover` with
  `from: engineer-chen`, `to: protagonist` and `aspect: handover`. Adding
  another state for the same three values replaces the old state. A later
  action can require either state. A reader-visible relationship label voices
  the holder's own judgment and is visible in that viewpoint. Describe its
  outward consequences in the later action's passage. The reading and its
  bookmarks preserve the relationship that held at each turn.
- **Actions and rules** define eligible choices and their consequences. The
  same rules apply to suggested and typed actions. World modules can add
  reusable observations, scenes, facts and rules.
- **Characters** can be defined once with an ID, name, aliases, a public
  description and viewpoint traits. Scenes refer to those IDs and add
  situation-specific information: who is present, what they call the viewpoint
  character, what they observe and how they respond to a guarded object. The
  prose model receives a character's private traits only in that character's
  viewpoint. A response can supply its own belief and trait identifiers and
  descriptions; these are not tied to a particular genre.
- **Narrative style** describes how the prose model should write. It does not
  grant access to private continuity or override an action's outcome. Style
  guidelines and a character's public description must be safe to send with
  any scene where they are used; keep undisclosed facts in scoped story data.

Picking up, storing and placing incidental objects leaves the plot and clock alone. The engine records
their holder and can suggest a handover to a person present. Characters can
remember what they actually witness; authored responses can change their
beliefs, traits and later observable behaviour. The [English and French
action guide](extended-intents.md) covers pickup, placement, personal storage,
inventory questions and confirmation. When AI is disabled, an
object must match the edition's local data; when enabled, the configured
reasoning model can also assess an unlisted object's plausibility.

The state of a reading—facts, owned incidental objects, character memories,
beliefs, traits, history and bookmarks—is separate from the shared edition.
Each turn is saved with the reading. Forking restores the state at the chosen
point, and an older save keeps its original edition.

Readers can type �look around� to survey up to three observable details. A further look cycles through additional details. �Examine� followed by the name of a visible object can recall its public description. Authored inspections retain their own consequences. A discovery belongs to the character who makes it. For an inspection shared across viewpoints, the generated fact uses the usual `examined-<entry>` ID for the protagonist and `examined-<entry>-as-<viewpoint>` for another viewpoint. An object carried earlier can be put in a scene�s named container while keeping its identity.

## Manuscript-derived situations

Studio asks which circumstances can change a later observation or decision. Each situation has a stable key within the observer's route, a source-language label, a free-form kind and an exact paragraph citation. The engine treats the kind as descriptive information. Authors can use any vocabulary. Track independently changing dimensions separately, even when they belong to the same process.

Analysis uses the character's local source excerpt and selected samples from the complete section for broader changes in the world. The preparation step proposes up to three observations per encounter. A separate review verifies the evidence, observer, units, bounds and links to outcomes. A quiet scene can yield none. Studio reuses verified checkpoints and can inspect previously prepared drafts for missing situation evidence when processing them again.

Each observation can hold a signed decimal quantity or a named stage from the manuscript. A numeric value needs explicit evidence. When a number is spelled out, the reviewer independently reads the cited words with the proposed number withheld. The two readings must agree. Named stages use internal values for comparisons and display only their wording. An unknown value has no entry. Zero is a known value. A closed situation retains its history.

Changes require evidence from the chosen outcome. A prerequisite can make a choice available only at the cited state. Numeric adjustments are checked together before any is applied. An independent time-based change can be authored with the existing story event rules. Elapsed time alone implies no particular progression. Each record belongs to a reading and carries its revision, story minute, source and observers. A fork recovers only the records through the selected revision.

On a complete-text route, observations take effect through the selected source marker or chapter end. On a character route, an initial observation establishes a value once. A later source transition follows its previous state only while the reading agrees with it. When a branch diverges, a reviewed replacement can change the affected words while preserving the original text, speech, surrounding paragraphs and intervention positions.

### Format 4 fields

- `situations` defines each ID, subject, label, optional counterpart, unit, bounds, initial value and named levels. A level applies from its inclusive `from` threshold. Set `showValue` to false for descriptive stages. The subject can be the observer of a process in the surrounding world.
- `knownTo` defaults to the subject. An empty list keeps a record private from every viewpoint. A new observation can tell particular characters. Other viewers retain their previous reports. A dialogue can use values known to both speakers.
- `situationChanges` supports one operation per ID. `initialize` seeds an unseen situation, `set` assigns a state, `delta` adjusts a quantity, `observe` shares a reading and `close` retires it. Use `follows` on an entry assignment to state the earlier source value it expects. Scenario presets and first entries can establish values. Relative changes belong to actions or scheduled events.
- `situationRequires` tests an active or closed situation and optional inclusive `atLeast` or `atMost` bounds. A reader-facing requirement must be known to the viewpoint. Supply a way onward when the requirement fails.
- An event with `locationIndependent` can update situations when its delay or appointment comes due, even after the character moves. The engine checks its prerequisites again and cancels an unavailable group of effects.
- `sourceSituations` stores ordered source observations with exact offsets. `situationClaims` associates source words with an expected state and reviewed alternative. The authoring draft retains the supporting quotations.

## Continuity and story time

A scene's `locationClaims` bind an exact source span to an object, a shared place and a surface. Each claim carries its paragraph ID and alternate wording. Studio can prepare `whenAbsent` during world preparation and check the wording during independent source review. It uses the cited object identity even if a later description or the complete chapter's broader setting has a different name. The substitution preserves the manuscript's language. An older draft can also supply a cited claim directly or use a conservative English continuity pattern. Ambiguous references, dialogue and spans crossing a source marker are excluded. Saved wording and offsets keep dialogue and intervention positions aligned on replay.

A fact may have up to 12 alternative `assertions` describing the same state. Studio binds the reviewed observations from both encounters to their shared fixture state. Those extra phrases are comparison evidence for the local checker. Only the current visible state is supplied to the model. The same item rules work with the edition's pickup, placement, storage, retrieval and transfer templates. Free paraphrases use the independent language review. A few language-specific patterns also support older, unannotated prose.

Choices can require an object to be visible or carried. A complementary condition can lead to another authored scene when the object is absent. A Studio choice with `targetOrder` goes to a later scene on the same viewpoint's route. A `local` choice resolves in place. Fact and visit prerequisites remain available for other routes.

`eventRules` can start from a scene entry or a committed action. Give each rule a local actor, work site and intention. Use `delay` for relative timing or `atMinute` for an appointment on the story clock. Specify `repetitions` and `resetBy` for accumulated actions. A rule checks `maintain` while pending and checks `requires`, `forbids` and `actorKnows` before applying its effects. By default a committed choice changes its own state before the engine evaluates due work. Format 15 choices with `timing` resolve events during the choice. Paging and replay leave the clock alone. Use `permanent` for a one-time event whose added facts persist.

`discoveries` name the scenes where someone can observe an effect. Each can check that the effect is still apparent. An explicit public `topic` lets a participant pass along an account in dialogue. Internal event IDs identify observations on replay. A heard account records the speaker and stays distinct from a firsthand observation. A later correction reaches its listeners. Use `refuseWhen` on a participant's agency for a refusal based on a fact that participant knows.

`physicalItems` can specify portability, stock, size, value, freshness and a prepared use. A scene's `storageLimits` sets capacity for named containers or surfaces with contents. A used item keeps its identity in the reading's records, and a limited supply does not replenish itself. The typed prompt `wait 3 minutes` is a local action that lets time pass.

`arcChanges` record progress, setback, resolution or abandonment. Changes may cite source evidence or derive from a turn in the reading. Dependencies name another arc and stage. `knownTo` scopes what characters can use, and a reader-visible arc can supply `readerLabel` for an observed stage. `topic` helps a choice follow the reader's recent interests, and `quiet` marks an action suited to exploration. Menus use eligible actions and reserve room for a way onward when one exists.

## Examples

The [starter book](../../NumaData/templates/starter-book/book.json) illustrates format 2
in a contemporary setting. [Station at Dawn](../../NumaData/tests/Numa.Checks/Fixtures/station/book.json)
is a small science-fiction fixture with a first-person voice, a flight-deck
environment, a tool belt and its own character reaction. The shipped
[Nika](../../NumaData/books/gold-rush/2.5.6/AUTHORING.md) offers the complete 93-chapter manuscript and a separate interactive route.
## Geographic maps for an edition

An edition can supply `geography` in `world.json` or a world module. This contributes to the edition digest. Versions 1 and 2 remain supported. Studio prepares version 3 in the `readingMap` field of `catalog.json`. This lets an existing edition gain reviewed positions without changing the manuscript, story digest or saved reading. `PublishedBook.Geography` resolves the prepared map first and falls back to the world module. Books without geographic data retain a schematic map of visited places.

- `places` gives stable IDs, reader-facing names, categories and WGS 84 `point` objects with `latitude` and `longitude`. Set `showWhenUnknown` to `true` when the point itself can be public before its identity is revealed. The reader receives only its coordinates and displays a question mark labelled **Unknown**. Use this flag for locations whose coordinates are safe to reveal. A named marker at the same coordinates takes precedence.
- `scenes` binds a `sceneId` to a `placeId`. Optional `knownPlaces` lists public places the viewpoint can know from that passage.
- `journeys` identifies an existing authored action by `sceneId` and `actionId`. The action travels to another mapped scene in the same viewpoint. The journey supplies `mode`, `metres` and an optional `path` of geographic points. Travel time comes from the action's effective duration.
- Version 3 adds `connections` for reference routes. Each has `from`, `to`, `mode`, `metres`, `minutes` and an optional `path`. An estimate alone cannot enable travel. A scene can explicitly allow a return walk using `walkDestinations` along a reviewed footpath to a known public place.

The Map tab distinguishes the current place, reachable places, places with a currently blocked journey and known places without a direct connection. A dashed marker marks a place this viewpoint has yet to visit. Add a destination to `knownPlaces` when the character should know its identity before the journey becomes eligible or after it closes. An otherwise undisclosed destination gets its name and any travel options when its authored journey becomes eligible. Give nearby rooms the same coordinates if they share an entrance. Their marker offers a choice of known places.

Marker inspection leaves the reading unchanged. Travel commits a normal turn and advances time, using the same validation, receipts and saved outcomes as a choice in the passage. Use world opportunity windows for timed departures, regular action prerequisites for other restrictions, and timed events for obligations that can change while the character is away. Authors can attach return actions and scene-specific encounters to the destination. Published packages keep route snapshots for stable replays. OpenStreetMap supplies the basemap with attribution. A destination picker remains usable when tiles fail.

During manuscript generation, Studio can match cited scene locations against a local [GeoNames city archive](https://www.geonames.org/export/). Place the [cities15000.zip download](https://download.geonames.org/export/dump/cities15000.zip) in `geography/cities15000.zip` under the external Numa data root. The analysis chooses among cities mentioned in the source and classifies supported venues. It records the source citation in the editorial draft and publishes approximate city-centre pins. Ambiguous or fictional places without a supported real-world anchor remain in Places. Authors can supply more precise points and playable journeys in an authored geography module.

A Read Together role passage can supply `map` with a `placeId` and optional `knownPlaces` from the same edition. Its Map shows the reader’s own position, the other occupied roles they can hear at the same place, and occupied roles at separate places listed in their `knownPlaces`. Hover labels pair the character with the reader’s registration name. Guest seats use a numbered guest label. A shared-only map can leave the solo `scenes` array empty.

### Prepare and review a story map

Follow section 16 of the [Master Artwork Prompt](../../NumaData/Books/Master%20Artwork%20Prompt.txt). Register `WorldDetails/reading-map.json` in the project index under `registers.readingMap`. The private source file uses version 1 and contains a `credit`, `places`, `anchors` and `connections`. When `atlas` is `locations-map.json`, review every place from that adjacent register by ID. The Geography agent combines the two sources with any existing world geography.

1. For each place record the source and a broad-to-local `hierarchy`. Set `precision` to `verified`, `approximate` or `fictional`. An estimate may use `relativeTo`, `offsetMetres` and `bearingDegrees` from an earlier place in place of a direct point. Rooms can share a position.
2. Bind a scene with `sceneId`, `chapter`, `placeId` and a short, unique verbatim `quote` from its passage. Check `knownPlaces` and `walkDestinations` from that viewpoint. The agent checks the passage, stores its hash and the evidence boundary, and omits the private quote. Every chapter on the complete-book route needs a setting. Leave unsupported character scenes open for review.
3. Give each connection a source and travel mode. Supply distances, times and paths where known. Review estimates against the period, terrain and available transport. Inspecting a marker never starts travel. The reader reveals a position only after the supporting text. Previously witnessed characters are distinguished from characters present now.
4. Review automatic matches and `authoring/geography-review.json` when present. A local nearest-centroid classifier learns from this book’s reviewed anchors each time it runs. Its suggestions stay private. Correct the register and repeat the review to change a binding.

From the repository root, review an existing publication with `dotnet run --project src/Numa.Author -- review-maps <bookId> [...]`. Compare places, distinct positions, complete chapters, unresolved scenes, connections, journeys and walks. Only for an authorized live map update, use `apply-maps` with the same IDs. It updates the catalogue in PostgreSQL and synchronizes the active catalogue files. A repeat with identical input should make no changes. Do not republish a story for a map update.

Run `dotnet run --project tests/Numa.Checks -- --map-audit <bookId> [...]` against the active editions. Use `pwsh -File scripts/Test-Isolated.ps1 -Offline -CheckGroup '--geography,--reader-discovery'` for independent fixtures and `python tests/browser/reader_map.py` for offline map interaction.
