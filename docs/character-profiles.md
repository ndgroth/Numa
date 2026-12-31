# Character profiles and time

Open a solo reading in the local development reader. Press **Ctrl+Shift+P** or choose **Menu → More tools → Character profile**. **Ctrl+Shift+J** still opens the chapter jumper. Both shortcuts leave typing fields and open dialogs alone.

The profile is a local development tool. It can show evidence from later chapters. Opening it does not consume a turn. In the character picker the tool looks for a profile with evidence in the opening chapter. Once play starts it prefers the current viewpoint.

## Explore a character

| View | What it shows |
| --- | --- |
| Personal | Temperament, judgment, motives, physical condition and appearance. |
| Relationships | Directed attitudes and interactions. Swap the two people to inspect the opposite direction. |
| Emotions | The character's current feelings, with the same chapter and minute controls as the personal editor. |
| Perceptions | How the selected observer read a delivered cue, their earlier expectation when available, and the supporting words or gesture. |
| Motivations | The current situation, competing aims and the active scores behind them. Priorities describe the relative strength of an aim. |
| History | Turning points on this path and a selection of recent cited behavior. Select a turning point to inspect the relevant trait and time. |
| Reasoning | The saved answer, its contributors, the private changes and the weights for currently available suggestions. |
| Comparison | Five series for the manuscript, author baseline, private reading, expressed behavior and the observer's impression. |
| Graph | Relationships entering and leaving the selected person. Select a name to change focus or a percentage to inspect that direction. |
| Knowledge | What the selected character heard, observed, inferred or believes. Includes the source, assessment of support, disclosure and verified transfers. |
| Causes | A breakdown of the current score and links between earlier events, changes and recorded responses. |
| Simulation | Compare two paths, beginning with the same proposed action or spoken line and up to six temporary changes. |
| Review | Inspect the published evidence, conflicting claims, continuity questions and rating ranges across the cast. |

On **Comparison**, toggle a legend entry to show or hide its curve. Use the chapter zoom to inspect a sudden change within one chapter. Markers group events that are close together on the screen. **Previous event** and **Next event** move through their exact times. The chart plots the latest cue when several decisions share a minute. The list preserves each turn. The two observed series leave gaps where there is no supporting evidence. The editor can preview a future chapter, but the history, current motives and observer outlook always belong to the saved turn.

### Comparing traits and directions

Open **Comparison** and choose **Several traits** for up to four series. Select **Both directions** for a pair of characters and up to two traits. For personal characteristics, the same control compares the two individuals. Each direction has its own evidence. The table keeps missing values visible. Use **Overlay baselines** to compare the manuscript, author and private reading. Switch between chapters and minutes to inspect a jump within a chapter. Select an event to see its chapter, minute and recorded turn when available.

### Trying a change safely

Open **Simulation** at a playable moment. Choose the viewpoint character or a conversation partner, set one or more trial percentages, and select a current action or enter a line for an available listener. **Compare responses** runs the local engine twice and shows the outcome, wording, competing motivations, choice weights, next suggestions and immediate effects. The trial uses the current chapter and minute and retains the normal rules for hearing, refusals and action eligibility. A missing reply or blocked action is a possible result. Neither side calls a writer or stores a turn.

Choose a horizon of one to ten chapters. The first step tests the input. Later steps are conditional on the strategy. Keep the two strategies identical to isolate a score change, or compare the first and second eligible suggestions, ordinary chapter links or a pause at competing choices. Each path stops at the chosen horizon, a new viewpoint, a required decision, an ending or a bound of twice the chapter count plus two turns. A jump past the horizon can stop the preview early.

Temporary scores end with the chapter unless you check **Keep trial adjustments in later chapters**. Each step reports the selected scores and outstanding intentions when the character identities still apply. The branch can carry forward actual consequences even after a temporary score expires. Use **Review** on an individual adjustment to open a draft in the author editor. Check the character, relationship direction, timing and duration. Only **Save author point** commits that draft.

### Tracing a score

Choose **Causes**, a character and a characteristic. For a directed score, select the other person. The first three rows compare the manuscript, shared edits, and private edits. Only the resulting starting value enters the sum. When the evidence does not establish a baseline, the first observed change can supply an estimated starting point. The breakdown identifies retained, lasting, temporary and measured contributions. Limits and rounding reconcile the display with the same calculation used by the engine.

Choose an event to see an earlier cause or a related response. The chart opens at the saved chapter and minute. Several events can share a minute. Their separate turn records preserve the order. The inspector shows at most 48 changes and 12 linked responses in the selected history. A link needs a recorded contribution, an explicit repair, or a remembered incident. Proximity in time alone cannot establish causation.

### Knowledge and disclosure

The **Knowledge** tab defaults to the character's own accounts. Check **Only exchanges with** to narrow the results to the selected pair. A direct receipt establishes that a message was heard. A claim can still be disputed, contradicted or of unknown truth. Reports with a shared origin are distinguished from independent sources. A confidence label describes the available evidence. Confidential accounts keep their contents and holders private.

**Known recipients** describes deliveries the speaker can establish. The separate author view can also show independent holders. Access to this inspection does not give the character that information. In Free mode, an actor can use trust to choose between equally eligible published inquiries or relays. A difference of at least 15 trust points and a score of at least 65 for the preferred contact are required. The story still checks restrictions, prior attempts, access, cost, timing and disclosure. An unanswered inquiry cannot supply an answer.

### Reviewing the publication

Use **Review** in the header to inspect the shared publication, filtered by person, direction, characteristic or chapter. If a reviewed encounter or departure register fails validation, this view reports the reason. The reader keeps the published roster until the supporting evidence is valid again. Reading-specific edits and events are excluded. **Checks** flags source problems, discrepancies of 20 points at the same moment, large changes across nearby records, possible knowledge chronology problems and authored speech conflicts. A finding is a question for the author. Dismissals last while this view stays open. **Review author point** stages an editable draft for a supported record. The original source remains intact.

**Evidence** separates stated values, interpretations, local model estimates and author decisions. Matching excerpts count once when repeated or nested. Two distinct matching citations can support a strong inference. A spread of at least 20 points at the same moment is contradictory. Differences over time can be context-dependent. **Ranges** gives observed minimum and maximum values under the current filters. A range across several people or chapters can describe real differences. These spreads are not statistical confidence intervals. Unknown, unsupported and inapplicable measurements remain distinct from zero.

In **Evidence**, turn on **Show editorial uncertainty ranges** to apply a working margin of zero to 25 points. The default is ten. The margin expands the range of ratings for the same person, direction, route and instant. Strong inferences use half that margin. Explicit and operational readings show the recorded spread. The tool leaves unsupported citations and author decisions without a calculated band. Adjusting the margin never changes an actual score.

### Discovering characteristics

**Review → Discoveries** searches the published main text for recurring attributed behavior. Pick one character and select **Find traits**. The scan limits work to 4,096 distinct named events and 12 million passage characters. Unplayed alternatives, hearsay, isolated descriptions and uncertain attribution cannot establish a trait. English and French recognition covers selected constructions. Other wording can require the optional local model.

The optional local model review receives at most 18 published excerpts on the loopback connection. The sample includes events spread through the book and pairs of recurring actions across chapters. Each suggestion must refer back to distinct supplied events. A model can return no proposals. The author can exclude evidence, rename the proposal, assign a percentage, approve it as a new trait or merge it into a compatible characteristic. At least two citations are required. A proposed label is an interpretation.

The approved register belongs to the current edition. **Rename**, **Merge** and **Remove** operate on discoveries. Removing an approved discovery leaves manual author adjustments intact. Citations retain their personal or relationship scope. A situational occurrence only applies in its own scene. A newly named dimension can be inspected and edited without assigning an invented behavioral meaning to its label. Merge with a known characteristic when the evidence supports that interpretation.

### Domination and its source

**Domination** measures the extent to which one character seeks to control another person's choices or conduct. It is directional. An office can give someone authority without establishing that desire. A high score can affect the priority of directing the other person or steering a voluntary conversation. It cannot confer authority, unlock an action or establish coercion, attraction or consent.

New books and the general analysis catalogue use `domination`. The specific `femdom` interpretation remains on the original cast records, author points and old reading adjustments that carry it. The editor, graph, review and simulation resolve these names to a single characteristic. An adjustment to an existing specialised source retains its key within that relationship and covered period. A general rating cannot create the specialised interest. Even an existing specialised rating can influence descriptive emphasis only where the approved passage explicitly attributes the corresponding interest to the correct pair.

### Reading the graph

Select a relationship trait, source, direction, chapter and minute. Search by name or set a minimum score to narrow the results. A missing link means that the selected source has no score under those filters. An explicit zero remains a measurement. The inspector compares the score with the same minute of the preceding chapter when the identities match. Choose **Compare over time** to inspect the full curves. Reviewed names for the same person share a node for the relevant chapters. Separate role histories remain selectable.

The twelve relationship measures below use information available to that character in this reading. An estimate is marked ≈ and carries an explanation. The editor accepts an explicit score for any of them, including when the evidence is missing. A direct score takes precedence while it applies. The single-chapter analyser leaves these contextual measures to the timeline.

| Measure | Evidence used for an estimate |
| --- | --- |
| Emotional dependence and emotional investment | Reliance with attachment for dependence. At least two of affection, loyalty and protectiveness for investment. |
| Power imbalance and perceived authority | The first weighs the character's authority against their deference, with 50% indicating balance. The second weighs the other person's observed authority against respect or trust. |
| Leverage and vulnerability | Authority backed by the other person's visible reliance for leverage. The character's own reliance and limited trust for vulnerability. |
| Familiarity and predictability | Recorded encounters across chapters for familiarity. Agreement with at least two earlier predictions for predictability. |
| Intimidation and emotional safety | Repeated unresolved pressure with deference for intimidation. Trust, respect and recent experiences of pressure, breach, support or repair for safety. |
| Idealization and dependency awareness | Repeated discounting of adverse signals for idealization. A complete delivered line assessed as expressing reliance with sufficient confidence for awareness. |

## What counts as usual behavior

The first profile load indexes cited assessments, attributed lines, gestures and authored actions across the edition. That index is private. A reading can use a passage once the full text has been presented and a corresponding turn has been recorded. It can use an action after the character completed it. A skipped decision, a later chapter and a sentence heard only by someone else give no evidence of what this observer knows.

The typical value is the median of applicable earlier measurements. Two observations of the same trait are required before a departure from that norm can change its priority. The effective priority can rise or fall without overwriting the actual percentage. For example, an increase in anger from repeated low ratings can matter even before anger reaches the usual high range. Cadence can also reflect a median speech length after three complete lines. Short model citations never establish sentence length. The history separates complete direct exchanges from exchanges with a verified third listener. A published line with unspecified company stays unclassified.

Four score layers describe personality, physical condition, emotion and the relationship. A fifth layer comes from the current scene. Presence, company, pressure and interruptions are checked again for each decision. A short-lived emotional response does not itself rewrite temperament. Compatible motives reinforce one another, while competing motives can slow a reply, prompt a question or change how a refusal is worded. The engine considers prior choices and current constraints before ranking voluntary responses.

Trust, affection and dependence can soften an ambiguous slight. Suspicion, resentment and fear can make the same cue seem more hostile. Clarity, attention and repeated agreement limit the effect. Each new delivery saves the observer's outlook separately for this reading. Older observations without this record use neutral assumptions for past turns. The observer never receives the speaker's hidden rating.

### Voice and expectations

**History → Voice and manner** separates the speaker’s earlier published dialogue from **This reading**. The first section describes the sentence forms that can guide a local reply when the two people have little shared experience. The second section describes events and speech in the individual reading. The speaker can have a recognizable rhythm without the listener knowing who they are or remembering an encounter that never took place.

For a book with attributed main narration, Numa counts grammatical features of distinct, verified quotations from chapters before the current one. It excludes action outcomes, alternate viewpoints, scene-specific addresses, ambiguous speakers and unassigned role periods. The server-side index retains measurements only. It samples up to 160 earlier lines per speaker and requires three distinct lines to supply a pattern. Earlier material does not supply facts, dialogue fragments, names or unfinished business. The public profile package and saved game do not receive a phrase collection.

A speaker's combinations of sentence length, first- or second-person address, courtesy, contractions, questions, conditional forms, reasons, pauses and clause breaks can change how a voluntary line is delivered. A repeated exchange can use a second construction. A response learned in this audience takes precedence. Speaker style does not select the outcome, make somebody available, replace a scripted reply or weaken a refusal. Disable the profile's influence or choose faithful reading to keep the corresponding adjustments out of play.

Optional generated dialogue and suggested questions receive short directions about the speaker’s sentence structure and phrasing. These come from earlier, complete speech in the reading, filtered by audience. The directions omit samples, percentages, speaker labels and unpublished text. The local review rejects substantial copying. An explicit request for repetition can refer to words delivered to the same person in the same kind of setting.

In **History**, expand **Voice and manner** to inspect speech, gestures, interruptions and recurring habits. Delivery can reflect formal address, contractions, sentence openings, pauses, question patterns and ways of declining. Dry humour, teasing and sarcasm need repeated attributed examples. Repeating an identical stock line provides one example of a construction. The engine tracks private and public delivery separately. It can change the wording of a reply while keeping a refusal intact. A remembered gesture can guide the emphasis of an already supported action. Voice instructions omit names and private quotes.

In **Perceptions**, expand **Six perspectives** to compare the actual profile with the speaker's self-assessment, intended expression, delivered expression, the listener's perception and the speaker's expectation of that perception. Each statement is dated. A speaker's claim about a listener supplies no evidence of what the listener actually thinks. Clear self-assessments, intended displays and predicted impressions require a complete delivered line and at least 60% estimated confidence. Earlier saves without these statements leave those fields unknown. A speaker can try to soften a refusal or manage a misunderstanding without disclosing their motive.

For repeated speech, the engine compares distinct, attributed examples from the same pair. It needs two examples on each side and at least a 15-point difference in the medians to identify a pattern associated with company or place. The pattern can adjust the importance of an existing motivation by at most ten points. **Motivations** shows the competing priorities and the response they favour. These estimates leave the underlying character percentages intact.

Compare **Earlier predictions and outcomes** with the next forecast. Two earlier examples and a weighted majority are needed. Repeated openings can establish a habit. Only replies to comparable prompts or comparable witnessed conduct can test a prediction. A switch from thanking to refusing alone supplies no surprise. The comparison considers company, place, channel and the prompt or verified topic. Free-form paraphrases without a shared topic can remain unmatched. Up to sixteen earlier examples per context count. Older chapters weigh less. Surprise measures how unexpected an outcome was, while significance also reflects its strength.

An active forecast can lead to anticipation in the same setting. This fades over thirty minutes or a change of scene context. Predictability can strengthen the case for confiding in a consistently supportive listener. A consistent hostile response discourages disclosure. A prediction with no evidence about the likely response leaves the choice alone.

### Character portrait and emotional memory

**Motivations → Character portrait** shows important values, sources of pride, vulnerabilities, competing motives and self-reports when supported. Select a counterpart to see how this relationship shapes the portrait. **Relationship trajectory** compares comparable earlier and current observations in one direction. Proximity, distance and cooperation require at least two inputs. The replaceability estimate additionally requires evidence of reliance. An author rating and a dynamically inferred measurement cannot by themselves establish a trend.

**Interpretations and emotional memory** records the receiving character's interpretation of a delivered event. For example, an apology can suggest reconciliation to one person and a tactical concession to another. The assessment uses earlier ratings, audience and experience. A validated local observation can supply an outward cue in unfamiliar wording. The interpretation stays with the listener. It cannot change a factual account, settle an incident, authorize an action or indicate consent.

A reaction is most immediate during its first story hour. A mood can remain over twelve hours. Repeated similar experiences may contribute to a condition for three days or an attitude for three weeks. These are estimates of lingering influence. The short-term emotion score, longer-term relationship and physical recovery still follow their own evidence. The clock uses story time. Pauses between reading sessions have no effect.

**Resistance to change and lasting effects** compares up to ten earlier ratings. Three comparable anchors are required to estimate resistance. Stable ratings temper new changes and variable ones allow more movement. A repeated same-direction pattern lasting fourteen story days or longer can retain up to twelve points of change. Opposite conduct and explicit edits can revise it. An abrupt authored physical change keeps its exact timing and value.

In **Perceptions**, a possible display is a projection. The actual delivered expression and the listener’s perception require their own evidence. A gap of 25 points or more prompts a check of earlier stated intentions, patterns and timing. A discrepancy with no corroboration remains visible for the author. A visible rival or respected authority, a known resource dependency, exhaustion or recent confrontation can all influence the projected setting.

### Conversation subjects and changing tactics

Open **Motivations → Conversation subjects** to see how long an issue has been active, who was involved, how often it came up and whether someone declined or asked for clarification. An unrelated conversation can leave several questions open. The direction matters. A request to be paid and an offer to pay someone else are separate subjects. Turn references identify private questions without repeating the words.

Numa checks the edition's matching dialogue cues and published topics first. It also recognizes a limited set of English and French question frames and expressions about payment. Unfamiliar nouns survive the removal of a question frame. Ambiguous phrases stay separate. A statement about a debt can continue the subject without providing a comparable question for a forecast. A commitment needs a verified agreement. A contradiction needs independent evidence.

The listener can change tactics after unsuccessful clarification attempts. Two unresolved attempts favour checking what the speaker understood. A third favours postponement. A prior refusal of a request can block another approach to the same request. Recent pressure or a directly heard apology can change how a listener declines in private. This never grants consent, fulfills an obligation or opens an unavailable action.

**Motivations → Principles and boundaries** shows conduct supported by distinct actions, later exceptions and specific refusals. An active pattern such as keeping promises can shift the rank of an existing eligible choice by one point. A contrary choice remains available. A later exception suspends that preference until there is sufficient renewed support.

**Stress and recovery** estimates the effects of up to 32 recorded experiences. Short-term stress fades over two story days. Reserve recovers over six. Linked resolutions reduce the contribution of the resolved incident. Physical fatigue needs a recorded change in effort against endurance. These time windows and decision weights are simulation settings. Missing evidence stays unknown.

### Reminders, adaptation and intentions

**History** shows when a return to a place, the same object, a repeated phrase, a witnessed event or a repeated action recalls an earlier encounter. Different actions can evoke the same memory if the observer received the same authored sight or sound both times. Reminders normally draw on the last 128 turns. Serious unsettled incidents and broken commitments can remain eligible beyond that interval. Resolved incidents stay distinguishable.

A repeated trigger can intensify a recorded reaction. Relief linked to the earlier incident can dampen the next one. Repeated pressure can lead to avoidance. Practice and recovery require supporting events or a development record. An adaptation shown here has already affected the reading. Compliance alone supplies no evidence of consent or affection.

In **Motivations**, expand **Intentions and follow-ups** to see a character's reason, priority, prerequisites, deadline and status. Follow-up history separates the current decision from verified delivery and a later response to a reopened subject. A delivery needs matching speaker and listener evidence, in the same language, for the same turn and words. Dates and blockers are reconstructed from the current reading. The author panel does not add a turn.

In Free mode, an existing intention can surface at a suitable private pause or when entering a standalone chapter in the same viewpoint. The authored opening remains in place and the line follows it. A linked excerpt, viewpoint switch, interruption or existing response prevents that extra dialogue. Reading another page or reopening the journal never triggers a conversation.

If both people previously exchanged a question and a request for clarification, the reader may also see **Let [name] speak** on a later visit to a different scene. An existing authored pause takes precedence, including one whose passage window has closed. The new choice uses the same eligibility checks as typed input. A refusal, resolution, end of the story or completed delivery can close a plan. The character can also recognise a private question when the reader raises it again after separation.

The engine reconstructs the ordinary profile from the most recent 4,096 turns. For an older unanswered clarification, it can also examine up to 32 earlier clarification exchanges within the latest 16,384 turns. Several different questions can survive the same separation. The route and both delivery records must remain intact. An intervening gap in the exchange history, a refusal or an unresolved identity change prevents recovery across it. This extra lookup does not restore expired emotion scores. Other memories retain their existing bounds.

**History → Sensitivity and recovery** shows how prior evidence and repeated experiences affect intensity. A witnessed public incident can have a different impact from a private one. These are private simulation estimates. No exposure alone proves an emotion, agreement or change in affection.

**Voice and manner** reports how often speakers qualify statements, give reasons or use formal address. Estimates need at least three distinct complete lines. Median word length requires at least twenty alphabetic tokens. A recorded silence counts separately from undelivered speech. The writer receives short instructions about phrasing and never a bank of private lines.

## Lasting consequences

Repeated unresolved pressure, a reversal after support, or a confirmed breach by someone trusted can leave a loss of respect after ordinary feelings fade. An independent check that contradicts a trusted source can change the listener's judgment without establishing deceit. A later act of support can soften that loss. An acknowledged repair or explicit withdrawal can reverse the corresponding incident. A manual reset prevents a later correction from turning the old loss into a bonus. Lasting losses are capped at 16 points, within the combined 20-point adjustment limit.

The history also marks verified exhaustion, recovery and abrupt scene-specific changes of at least 30 points in physical condition or emotion. A measured change already on the curve is shown once. A procedure alone does not establish a physical effect. A turning point needs a supported event and cannot be inferred merely from a chapter title or an unchosen route.

## What the numbers mean

**Personal** describes one character. **Relationships** adds a **Toward** selector. Swapping the two people selects a different history. Existing custom traits and earlier edits remain in their original scope.

Select a trait to see its English definition above the chart. Expand **Unrated** to browse the remaining traits by category. The same categories appear in the phone selector.

The private editor includes registered people who have no playable viewpoint. A role shared by several people uses the register's chapter binding. This does not add a speaker, reveal an identity in the story, or make an encounter possible. For an installation, the personal view measures attributed dialogue, questions, instructions, monitoring, record keeping and access control. These are shares of observed activity in the passage.

| What the passage shows | What to track |
| --- | --- |
| A witness notices the mud on a cuff and works out where it came from. | **Attention** covers the detail. **Deduction** covers the inference. |
| A frightened sailor goes back for a crewmate. | **Fear** and **Courage** can both be high. **Protectiveness** needs evidence about a particular person. |
| A climber checks every rope and sets out despite an avalanche warning. | **Recklessness** concerns a danger the character recognises. **Carelessness** concerns precautions they overlook. |
| A merchant turns down a promotion to pocket more of the proceeds. | **Greed** concerns material gain. **Ambition** concerns advancement. Look for independent evidence of each. |
| Someone values their accomplishments and wants public recognition. | **Pride** describes self-regard. **Vanity** describes the wish to be admired. |
| A character withholds a plan, then gives a rival a false account. | **Secrecy** belongs to the character. **Deception** is directed toward the rival. |
| Someone feels wronged and later considers retaliation. | Track **Resentment** separately from **Desire for revenge**. **Forgiveness** can coexist with low **Trust**. |
| A passage describes a person's appearance or manner. | **Beauty** concerns perceived aesthetic appeal. **Femininity** concerns expression. **Attraction** needs evidence of how one person feels toward another. |

These are separate editorial judgments. A high score on one track leaves the others open. New profile traits can be inspected and edited without changing dialogue rules.

The offline analysis reads the current edition's passage text and its matching private cast assessments. Where a cast record supplies a level, the editor uses the following initial scale.

| Source assessment | Editor value |
| --- | ---: |
| None shown | 0% |
| Low | 25% |
| Moderate | 50% |
| High | 75% |
| Extreme | 100% |

These are editorial estimates of intensity. A high score is not a probability that the character will do something. **Unknown** means there is no supported value at this moment. The tool leaves conflicting, ambiguous and inapplicable assessments open. It preserves the period covered by a dated rating and distinguishes a percentage explicitly stated in the text from a proposed estimate.

The offline reader recognises a limited set of direct English descriptions, named relationships, movements, measurements, attributed self-reports and character introductions. A procedure by itself supplies no score. Changes in mobility, pain or strength require evidence of that consequence. Appearance and treatment do not establish someone's motives or willingness.

## Local analysis

Opening a profile or choosing a different person starts a local analysis of the selected chapter when the local model is available. After changing chapters, choose **Analyse chapter**. The editor remains usable while the model works. **Cancel analysis** stops the request. The **Unrated** list keeps the remaining gaps available for manual entry.

The analyser selects up to twelve events in the selected published chapter. It supplies nearby text to clarify attribution, the focal line and the requested definitions. The local model identifies the performer, recipient where applicable, type of event, exact evidence, earlier supporting event if available, estimated intensity and confidence. The reader checks those claims against the source. Conflicts, indirect reports, ambiguous attributions and estimates below 70% confidence are held out of automatic scoring. Differences of at least 35 points against neighbouring chapters can be flagged for review after analysis. Neighbouring scores do not enter the model prompt. Existing approved and manual points keep their values.

Validated estimates automatically become part of the shared baseline for that chapter. A model can still misinterpret a passage. Use **Author baseline** to override its interpretation, or **This reading** to try an alternative privately. Reopening the same profile reuses saved estimates. A personal reaction never becomes a shared estimate.

An edition-wide review can replace a mistaken model attribution. Its comparisons include the actor, counterpart, chapter, trait, value and supporting words. A changed source invalidates the withdrawal. A reviewed scope with no defensible measurement stays unrated. Manual adjustments remain separate.

The reader requests `qwen35-9b` from the [managed llama.cpp router](model-manager.md) at `127.0.0.1:18180` by default. Set `Numa__Ai__LocalProfiles__Model` to another registered chat alias or `Numa__Ai__LocalProfiles__Enabled=false` to disable new model requests. There is no automatic cloud fallback. The prompt excludes reading histories, manual scores, private cast notes and unpublished material. Existing scores and manual controls still work if the model is unavailable.

## Try an abrupt change and a recovery

In a playtest, choose **Personal → Mobility**. Use **Zoom into chapter** and add three points in the same chapter. These are illustrative values for a fictional character.

| Minute | Value | Sudden change | Intended effect |
| ---: | ---: | --- | --- |
| 0 | 80% | Yes | Opening condition |
| 15 | 20% | Yes | A sudden limitation begins |
| 45 | 80% | No | The character gradually recovers |

At minute 14 the value is still 80%. It drops to 20% at minute 15 and reaches 50% at minute 30. A shape-preserving cubic spline joins gradual points without overshooting either endpoint. Unknown intervals stay blank. Where a passage establishes event order without a precise interval, an estimated minute is labelled in the evidence.

Chapters occupy equal widths in the overview. **Minute in chapter** is the offset from chapter entry on the story clock, from 0 to 10,079. This one-week plotting interval is a scale for the graph. It does not set the fictional length of a chapter. Longer visits stay at the last supported offset. Reading another screen of text does not advance time. **Current moment** returns the editor to the reading position.

## Save an adjustment

Select a trait, including any item in **Unrated**. Choose the chapter and minute, then choose a destination under **Edit** before entering the percentage. Zero is a valid score.

* **This reading · private** is the default. **Save point** affects only the selected reading. **Remove edit** restores the underlying calculation.
* **Author baseline · this edition** shows the shared timeline without private adjustments or interaction history. **Save author point** sets the shared starting value for that moment. **Remove author point** clears it. An individual override still takes precedence in its own reading.

Choose how long the adjustment applies.

* **Until next point** keeps later anchors. A gradual point can change the curve leading up to it.
* **This chapter only** limits the change to the selected chapter. The underlying timeline resumes in the next chapter.
* **From here onward** replaces later baseline values until another lasting adjustment. Experiences during play still matter.

Private changes are saved with the personal reading in PostgreSQL. They survive a reload and follow a fork of that reading. Editing an earlier score never regenerates the journal. Use a separate debug reading to rehearse a different outcome.

For linked projects, `Numa:Studio:ProfileSources` maps each book ID to its single production file in the project's `world-details/continuity` directory. Version 2 stores author adjustments and approved assessments separately. Version 1 manual settings remain readable. The editor checks the edition and digest, rejects stale saves and leaves unavailable sources read-only. Other catalogue titles use PostgreSQL for that edition. Personal uploads have no shared author controls. No action in this editor republishes the book or changes the manuscript.

When linking a previously analysed title, run `dotnet run --project src/Numa.Web -- --save-profile-estimates <book-id>` with the Development environment. This imports previously validated estimates for the current edition into the linked project. It keeps existing approvals and manual points and can fill missing assessments using the installed local model.

## How profiles affect a reading

The solo reader uses approved scores by default, including in an existing reading. A new turn looks up the current chapter, story minute and route. An exact relationship score takes priority over a personal score, including when the directed score is zero. Unknown values stay neutral. Past passages, exchanges and saved suggestions keep their original wording and order.

* **Dialogue and dismissals.** In an open exchange, strong contempt can lead to a short refusal. If the listener also trusts the speaker, they may ask a cautious question. Self-control can moderate anger. A quick temper matters under pressure. A pronounced signal, a departure from a personal norm or several reinforcing signals can affect a reply. Trust at or below 25% favours a challenge. Recognition, actual delivery, scripted replies, refusals, knowledge and agreements still take priority.
* **Writing.** The local reader can vary the wording of an improvised reply. Generated narration, dialogue and optional passage variants can combine a pace with an emphasis. An impulsive character might favour brisk sentences while a meticulous one puts the emphasis on an exact detail. The writer receives a short instruction such as “Put the action first.” The matrix, evidence and private interpretations stay on the server. A description of personal appearance or intimate history can receive extra emphasis only if the approved event already attributes it to the correct person or pair. These scores do not establish an attitude or willingness.
* **Suggestions.** The viewpoint character's scores help order eligible actions. Curiosity can bring a question forward. Greed can affect the appeal of an outsized gain. Recklessness can favour ignoring an explicit warning. For a known contact, trust can favour confiding in them. A skipped suggestion loses its boost. Scores cannot grant an action, create a contact, reveal a consequence or expand the four-choice limit.

The engine uses traits with a relevant rule for the current situation. Appearance and custom measurements do not imply willingness, ability, trust or permission. Faithful mode leaves profile-based wording and ranking off. In the local editor, clear **Use this profile for writing, replies and suggestions** to isolate private edits for the selected personal or relationship scope. This setting belongs to the reading. The local Home launcher uses the same linked scores read-only.

## Writing a new turn

The writing pass can select attention, reasoning and vocabulary from the current viewpoint. The generation request uses constrained style directions. Raw ratings, labels, private history and sample lines stay out of the prompt. A local consistency check looks for new knowledge, unearned commitments, unsupported changes of attitude, private explanations and unusually repetitive voices. An approved statement may still be a deliberate lie. English and French checks cover specific constructions. Independent literary review remains important for indirect meaning. A rejected narration can be repaired within the existing two-attempt limit. Otherwise the authored passage or validated local answer remains available.

When the viewpoint character privately helps or addresses a recognized person, narration can reflect the viewpoint's attitude toward that person. A name mentioned in passing, a masked contact or a public encounter does not supply that relationship cue. A listener's own outlook applies to their response. An explicit pace set by the author takes priority over an inferred pace.

Short, self-contained local actions can use the approved event and style measurements without sending the opening again. For an action with more context, identical preceding and published text is sent once. A draft can be repaired once, using the same evidence. Excessive length, copied setup, changed quantities and missing protected details can all trigger a repair or the original passage. The reviewer still evaluates the outcome, continuity, disclosure and writing quality.

A free dialogue reply is based on the words the listener actually heard. Numa checks the language channel inside the story before asking for a reply in the manuscript language. Orders, refusals and questions have separate wording constraints. If review fails, the original decision and eligible local wording remain available.

## What changes with a decision

The journal supplies evidence for the private curve. A completed check can increase attention, a precaution can reduce recklessness, and a delivered question can increase curiosity. Pressure can reduce the listener's respect. Apologising and having an apology accepted are different events. A merely displayed choice, a hypothetical action or an unheard remark cannot supply those changes.

Private changes are reconstructed from up to 4,096 recent turns and associated records. The following defaults govern how long a change lasts.

| Evidence | Effect over story time |
| --- | --- |
| A recorded reaction of anger, fear, anxiety or remorse | The default is 30 story minutes. Earlier resilience, temperament and repeated triggers can change its intensity and duration. The clock keeps running across chapters. |
| Personal practice or conduct | The temporary part eases by one point per chapter and expires after six chapters. |
| Directed conduct, such as a loss of respect | The temporary part usually eases by one point per two story days. Loss of regard and increased hostility can take four days per point. After six such periods only the retained component remains. |
| Trust, loyalty, suspicion or resentment | Recorded relationship changes carry over to later chapters within the available history. |
| Energy | The recorded physical state determines the value. Appearance has no effect on action eligibility. |

Repeated practice or conduct across distinct moments can leave a longer-lasting adjustment of up to six points. The total adjustment on a known baseline stays within twenty points, except for physical measurements. These are simulation settings. The manuscript supplies the underlying observations.

A private edit records the turn when you made it. If a conversation follows that edit during the same minute, its effects apply on top. Older saves without a turn on the edit preserve the original priority for that entire minute.

Reloading reconstructs the same history. A fork inherits only events up to the branching point. Later decisions affect that path alone. No reader turn writes estimates back to the author baseline.

### Decisions and observations

The development reader can assess a completed authored action, including one selected by typing its label. It checks the stored outcome, role and history before sending any text to the local model. A speech exchange takes priority. Each eligible submission gets at most one observation request. Faithful mode, navigation, previews, interrupted actions, unsuccessful attempts and alternate paths that were never chosen supply no new model observations.

For private actions, the model can select up to three traits and cite numbered sentences from the actual outcome. Numa retrieves the original words. The next chapter, alternative actions and the character's scores stay out of the request. A successful assessment replaces guesses made from the button label. Explicit story mechanics still apply. If the reader is offline the existing local interpretation remains available.

A supported decision with at least 60% estimated confidence can adjust a private curve. For an existing score, the adjustment moves toward the estimate by 12% of the difference for conduct or 50% for a passing feeling, scaled by confidence and rounded to whole points. For example, 75% attention and an 80% cue with 90% confidence produce 76% attention. An unknown track can acquire a provisional estimate. Body, appearance and intimate attributes remain separate from this adjustment, as do trust, loyalty, suspicion and resentment recorded by the story.

For a witnessed act the request contains only the approved sight or sound. The engine verifies the exact delivery, the observer's identity and the scene again on reload. Only the intended recipient can acquire a directed impression. A third party can form an impression of a personal quality. If someone stays silent, only a delivered signal can contribute evidence.

The local conduct reader shares a single non-queued slot with dialogue analysis and has a 3.6-second request budget. Set `Numa__Ai__LocalProfiles__ConductAnalysis=false` to skip conduct requests. Disabling exchange analysis also disables conduct requests. A busy or slow model leaves the story playable.

## Study a character through the book

In developer **Review**, choose **Facets** or **Development**, a character and optionally a relationship, trait and last chapter. These views reuse the published evidence and dated cast assessments. They leave author overrides and private reading history alone. A cited statement and an attributed thought can contribute to different parts of a trait. Related ratings keep their original names, sources, direction and values.

When a trait is selected, Facets can also find other ratings moving together or in opposite directions within that book. It matches the same character, counterpart, route, kind of evidence, chapter and minute. It needs at least three unambiguous shared moments and two comparable changes of at least ten points in both ratings. Conflicting directions prevent that comparison. Up to three such comparisons appear. A common trend cannot establish causation.

Development compares earlier and later readings of a trait, turning points, possible tensions, motives and explicit evidence of different audiences. Expand a finding to check its sources. A chapter cutoff limits the evidence considered. Alternative scenes, conflicting scores and uncertain evidence are set aside. The review runs locally without sending the manuscript to a model.

## Inspect a reaction

**What this character expects** in Motivations learns from recent conversations in the same setting and audience. Repeated observations can support a forecast of the next response, a possible follow-up and a subsequent response. The inspector compares predictions with later observed conduct. A new pattern can weaken or displace an old one.

**Why this response?** also shows fit, goal alignment, social risk and, when supported, the likely sequence of reactions. Higher-ranked voluntary candidates may change when the likely consequences differ. The lookahead uses only the character's own earlier observations. It never advances the reading to inspect an unchosen outcome or opens a blocked option. It records estimates, not probabilities of success.

Expand **Why this response?** under **Reasoning** or a **Simulation** result. The record shows the character's goal, selected tactic, relevant earlier turn and the alternatives evaluated for that decision. Higher numbers indicate higher priority. Blocked alternatives stay out of the selection. Only recorded decisions have this breakdown. Earlier saves and responses governed entirely by the edition can lack it. To compare a different score, run the temporary trial and inspect both branches.

Open **Ctrl+Shift+P → Reasoning** in the local development reader. The panel covers the current reading across all characters.

* **Recent evidence** shows up to eight saved assessments, their source and any cited estimates. **Insufficient evidence** means the analysis supplied no supported score. **Analysis unavailable** means the reader did not obtain a usable result. Historical readings without an assessment remain unscored.

* **Recent exchanges** shows up to five delivered responses. When a profile rule determined the response, its decisive scores and direction are saved with the turn. Changing a score later leaves the recorded explanation intact. An older or scripted response may have no recorded factors. The separate **Reply preview** on a profile describes today's inclination.
* **Private changes** compares current scores to the same moment without reading events. Both sides include edits. Only differences that are still active appear, with the most recent contributing event for each trait.
* **Suggestion weights** shows how today's profile would affect up to four saved options that are still eligible. Expand an option to see its contributing traits. The combined weight is limited to −3 through +3. A recently skipped option loses its positive boost. The panel never changes the menu.

The inspector is local to the reading owner in development. It displays deterministic rules and saved results. It makes no language model requests and never reconstructs an explanation for a historical answer without a record.

## What each person knows

**Knowledge** separates what someone thinks another character believes from the evidence that supports it. A later correction can revise that impression. An outstanding loan, a current commitment or a reported source can give a character reason to rely on someone. Private use of a borrowed item can strengthen the borrower's assessment without informing the lender. Returning the item removes that reason. Reputations are local to the observer and depend on witnessed actions and received reports. Repeating one report does not supply independent confirmation. These assessments can affect the decision to seek evidence, weigh risk, ask for support or approach one eligible speaker before another.

Open **Ctrl+Shift+P → Relationships**, choose the two people and expand **Objectives, emotional memory and perception**. **Swap direction** changes whose goals and memories you see. The panel follows the current turn even when the editor is previewing another chapter.

* **Actual now** is the active personal or directed value at the saved turn. Its source distinguishes manuscript, author and private adjustments. The value can be unknown.
* **Expressed** is the latest supported estimate of what the speaker showed to this listener. Each score cites the original words. A refusal by itself supplies no percentage.
* **Perceived** combines this speaker's recent signals to that listener. Clear observations have more weight. Earlier observations matter more to an attentive listener. Contradictions and time reduce confidence. The estimates can coincide when the evidence is clear or the listener has no reason to interpret it differently.

All 43 personal and 45 directed traits share one catalog. The two standard scores stay visible when no cue supports an estimate. Other expressions appear when there is evidence. Each observer has a separate history, even for personal traits. Reports of physical characteristics, intimate preferences and motives need explicit evidence. A quoted self-report can still be mistaken.

In the development reader a new direct exchange in Guided or Free mode can trigger a single local model request. The input contains the words delivered between the two identified participants. A one-way delivery has no reply to assess. The model can return up to four observations in total. Numa validates speaker, trait, range and quotation, then saves them in the private turn before ranking the next choices. An observation changes what a listener can infer. It does not replace the speaker's underlying score or grant an action. Reloading, forking, editing a private score and previewing chapters never rescore past dialogue.

The listener uses up to twelve recent observations per trait. The impression of a fleeting emotion expires after thirty story minutes or a change of chapter. The character’s own emotional reaction has a separate recovery time. The confidence estimate reflects model judgment, agreement and recency. It has no empirical calibration. Set `Numa__Ai__LocalProfiles__ExchangeAnalysis=false` to skip this step. Empty results, unavailable or busy models and unsupported old turns leave the previous supported evidence intact. The reader can still remember that a conversation happened.

The memory list includes observed incidents, pressure, support and repair, with a strength and an audience. Hearing someone else receive a threat does not give the witness the recipient's personal grievance. Acknowledgement can resolve an earlier incident while leaving its history visible. A role held by different people has separate private curves and histories for each confirmed identity. Unassigned chapters stay isolated. The undated on/off preference still applies to the selected role.

In Free mode a character can weigh several objectives, including protecting a boundary, preserving privacy or standing, keeping authority, pursuing a benefit and obtaining cooperation. Only the leading three appear. They are relative priorities out of 100. After a meaningful witnessed decision, during a pause, or on a later encounter, a character may speak first if the channel is available. The engine allows at most one such interjection on a turn, respects private settings and prior refusals, and checks for existing authored responses first. It never schedules a physical act or commits an agreement on the reader's behalf.

## Reviewed encounters

The linked author's continuity folder can supply five version 1 registers alongside the author scores. They are checked when the edition is first opened. A replacement publication needs fresh validation against the new edition.

* `numa-cast-identities.json` binds a role to a registered person for cited chapters only. Each link must agree with the edition, profile path, role and original narration.
* `numa-encounters.json` supplies conversation partners and hearing-only participants. Citations are checked against the scene and any relevant linked passage. A line in a possible future action is insufficient evidence of present company.
* `numa-contact-limits.json` records outcomes that end a contact during a visit. Only a matching completed action removes the person. A new visit starts with its own roster.
* `numa-visible-actions.json` identifies gestures by scene, action, UTF-16 offsets and a SHA-256 digest of the cited text. The optional target identifies a recipient. The excerpt must come from the selected outcome outside quoted speech. Only an eligible witness with a sightline at the time can receive it. A citation never assigns a percentage.
* `numa-continuations.json` grants an optional late decision after one to four ordered, completed actions in the same viewpoint. The origin, action, resulting scene and passage must match the saved turns. Conditions may require facts that still hold. The choice appears at the end of the relevant passage. An optional `finish` references a currently available published closing link. The additional resolution uses its terminal scene and preserves the original route. Faithful mode keeps the published route.

Encounter files must match the publication digest. A local form of address can be used without opening the real identity, portrait or private relationship history. Adding a local contact preserves an existing reveal written into a published choice. An explicit disguise in the reading still applies, and copying a choice ID into an improvised action grants no such disclosure. Reading projections leave the catalog and stored publication unchanged.

## Verification

The optional strategy reports include **coverage** and **evaluation**. They separate matched decisions, wording changes and changes of tactic. A cited factor is checked against the exact character, direction and decision time. A same-scene change of at least 20 percentage points needs a timed explanation or a recorded cause. Missing evidence yields an unmeasured result. Voice identification uses a separate scene as the test and counts ties as misses. This lexical comparison and the independent local model exercise on invented speech measure different things. Neither represents a human assessment of literary quality.

Set `NUMA_STRATEGY_TRIALS=1` when running `--profile-journeys <title-id> <external-report.json>` for six controlled histories at up to twelve verified dialogue opportunities. Each trial forks the same saved moment, goes through the normal reader and checks the result after reload. The same setting with `--profile-encounters` checks up to 64 opportunities across alternate viewpoints and excludes masked or local-only addresses from the private history trials. The adjacent `.strategies.json` report records delivered lines, replies, declined alternatives, comparable forecasts and changes to the final response. A different way of declining counts as a change of tactic. These trials contribute no chapters or actions to ordinary route coverage.

For a voice audit, set `NUMA_VOICE_AUDIT=1` and `NUMA_STRATEGY_TRIALS=1` and run `--profile-encounters <book-id> <external-report.json>`. The adjacent evidence file reports coverage by anonymous speaker slot. The strategy report compares responses to the same prompt with another scene held out. The supplementary test also holds out the prompt and reader strategy and compares structural features only. A speaker with no valid comparison is reported separately. Ties count as errors. Short recurring lines can be genuinely indistinguishable and a small set of possible speakers can inflate apparent recognition. The same words can also be appropriate for several people.

Run `dotnet run --project tests/Numa.Checks -- --profile-blind-voices <external-report.json>` for a local anonymous voice comparison. The judge is the registered model `qwen35-9b`. Six invented speech histories are shuffled for each classification. Compare the same two kinds of reply with and without observed history. This small controlled test cannot establish recognition across an entire novel.

Run `python tests/browser/profile_continuity.py` and `python tests/browser/profile_simulation.py` with the local reader running to verify the private panels, the causal chart, review and discard, and multi-turn simulations. The full journey report also checks whether an earlier intention survives a later meeting and a reload.

Use `dotnet run --project tests/Numa.Checks -- --profile-influence <external-report.json>` to compare each catalogued trait at 10% and 90% under controlled conditions. The report distinguishes changes to response decisions, spoken wording, prose emphasis, motivations, interpretation, ranking weights and the suggested menu. The tests hold the counterpart and any necessary interacting factor constant. These results cover the selected fixtures only.

Run `dotnet run --project tests/Numa.Checks -- --psychology` for the focused behavioral, memory and observer tests. The controlled sweep repeats the same question across 600 combinations of anger, self-control, contempt, affection and company. It checks the answer against a reload, including any decision to stay silent. These controlled checks do not measure a model's accuracy.

With `NUMA_CONDUCT_TRIALS=1`, the journey check separately tries registered gestures with the local model before the offline policy runs. To include private outcomes, set `NUMA_CONDUCT_ACTIONS` to a JSON array of up to twelve objects with `sceneId` and `actionId`. For a reference title outside the database shelf, `dotnet run --project tests/Numa.Checks -- --profile-conduct <book-id>` tests these actions against the latest development package without linked supplements. The console reports the source, trait keys, time and availability for each trial. The trial uses isolated in-memory readings.

From the repository root, `dotnet run --project tests/Numa.Checks -- --profile-encounters <book-id> <report.json>` attempts each exact scene and a delivered question through the local reader services. `--profile-journeys <book-id> <report.json>` compares seven decision styles across the published book. Both load the current local database edition and linked profile data. They keep readings in memory, use no model calls and write only the requested report. Set `NUMA_JOURNEY_ROUTES=1` to add a transition comparison and targeted continuation checks to the journey report. Distinct resolutions can share a terminal scene. Save reports outside the application tree. A missing replay route is a coverage limitation, not proof that no route exists.

Set `NUMA_PROFILE_CALIBRATION=1` for a separate local comparison before the offline journeys. Run `dotnet run --project tests/Numa.Checks -- --profile-journeys <book-id> <external-report.json>` with `qwen35-9b` and `phi4-mini` registered as distinct local models. The extra `.calibration.json` report compares eleven fictional controls and up to eight approved visible actions. It distinguishes validated empty responses from unavailable results, which include timeouts and rejected output. Only the fictional controls have expected outcomes. Agreement on a published excerpt does not prove correctness. The comparison stores no scores in a reading or edition.

For a linked edition, `scripts/analyse_profiles.py` scans the complete published narration by character and direction. `scripts/profile_decisions.py` separately searches every chapter for greed and recklessness, including contrary evidence. Pass an edition directory and a different external JSONL journal path to each command. Use `--plan` for counts without inference. Both scripts run an installed local model. They keep scene coordinates instead of a copy of the book, and can resume after interruption.

Treat the raw journals as leads. In particular, check for words that double as names, the direction of each action, reported events and financial pressure. The development command `--profile-survey <book-id> <new-coverage.json> [review.json]` accepts a versioned review file, never raw model output. With no review it only exports coverage. The review identifies the edition by digest and each observation by cast register IDs, chapter, scene, UTF-16 offset and length, and the SHA-256 of the UTF-8 excerpt. The reader retrieves the text from the current database edition, validates all entries and commits the linked changes in one replacement. Coverage includes the complete cast and distinguishes an observation on an alternate route from an entry in the original narration.

Run `dotnet run --project tests/Numa.Checks -- --character-profiles` for the offline profile checks. For the browser playtest, start the local reader and run `python tests/browser/character_timeline.py Nika`. Run `python tests/browser/profile_reasoning.py` to verify a private adjustment and a conversation in the same story minute, including a reload and mobile inspection. Run `python tests/browser/profile_simulation.py` to check two temporary changes, author review, the phone layout, reload and isolation. The tests use disposable local readings.

Run `dotnet run --project tests/Numa.Checks -- --profile-prose-trial qwen35-9b` to compare four profiles on one fictional event, two attitudes toward the same person in a second scene and two listeners' styles on each of two questions. This optional test uses a registered local model. It reports accepted wording, fallback and possible repetition separately. Check the actual wording for omissions and differences in voice even when a reviewer approves it.
