# Optional wording for spoken refusals, questions and challenges

In [format 57](story-format.md#format-57), an author can review how a particular listener responds to a demand, request, proposition, threat, insult, confession, bargain or provocation. [Indirect commands](indirect-commands.md) let the reader describe what they tell someone to do. The listener must receive the words and have a way to reply. The words alone cannot perform the requested act.

Use [Spoken demands](themes.md#rehearsing-a-spoken-demand) to compare a private proposal with its alternatives. In **Edit scene → Replies to free-form speech**, review [mood, recognition and physical feasibility](exchange-appraisal.md) alongside the ordinary reply. Decide what can be said in company. An intimate approach, threat or insult receives a refusal. A visible gesture is separate from the spoken line.

## What can happen later

For a conversation that returns without a scheduled summons, see [Conversational periods](conversation-periods.md). For an approach that involves more than one place, see [Intermediate stops and alternative routes](confrontation-routes.md).

For alternative paths, intermediate stops and physical responses to a delayed call, see [Approaches across several places](confrontation-routes.md).

The reader can insist, apologise, withdraw the demand or explain. An apology or withdrawal closes that follow-up sequence. **Optional requirement for a later choice** links an existing ordinary decision in a later chapter to the most recent verified stage of the same exchange. Select **heard** for any stage or **unresolved** for an opening, insistence or explanation. To require a particular response, choose **insist**, **apology**, **withdraw** or **explain**. Keep an independent way forward.

Use **Optional approach or delayed summons** only when the story supports it.

1. Choose the opening or renewed pressure as the trigger. Identify a real item placed or held at the destination. An optional anger condition also requires the listener’s bad mood to be active at the trigger.
2. For an immediate attempt, select two different choices here, one for the route and one for resistance. The route must lead to the selected destination. The engine checks contact, travel, the character’s availability, access to the item and any required privacy. It checks the route again when the reader takes it. The attempt itself uses no item and moves nobody.
3. Leave both immediate choices off for a delayed summons only. A summons can also be pending if the immediate attempt was infeasible. Specify a later encounter with the same listener, an unquoted line and a distinct choice to answer it. Both times count from the triggering exchange. The summons can arrive at or after the delay and strictly before expiry, subject to presence, audibility, language and any privacy requirement.
4. Confirm the plan separately, approve the reply and save. Test a visit that misses the trigger, one that permits resistance and one that reaches the later scene outside the time window. A possible consequence earns no action until its own conditions hold.

## Optional wording selection

Core records the listener's decision, the delivery of the request and a complete local reply before any writing request. An edition can offer two phrasings for the same decision by enabling `AllowWording` on a reviewed exchange. Both lines must have the same meaning and force, without adding information, permission, promises or physical action. For an eligible private opening, the first line is the offline reply.

## Unscripted replies in Fully Dynamic

When there is no matching authored exchange, Numa can still decide how the listener responds locally. An authorized **Fully Dynamic** turn can request a newly written line for an opening refusal, challenge or request for clarification. This works from the dialogue box and from a typed command. It needs no new exchange rule. A single paid prompt or Hybrid reading cannot enable it. The Explicit setting grants no additional authority over dialogue.

For example, the reader might say “You must take the quorin.” Without a matching rule the listener might ask “Why are you asking me to do that?” A reviewed replacement could read “Why are you asking about the quorin?” The question can refer to an unfamiliar object in the request. Nobody acquires the object. If a reader instead tells a character to undress, the character's refusal remains a refusal. A line such as “No. I don't take orders from you.” can replace the local refusal. The reader's indirect instruction stays in their own words.

The local checks are conservative. English and French refusals must begin with a clear negative followed by a short refusal or boundary. A question must be one short question about the request, in a limited conversational vocabulary. It can finish with a short noun phrase taken from the listener's actual request. Other phrasings can fall back to the local answer even if they would make sense to a human reader.

An authored response always keeps its approved wording options. Turning off wording selection cannot open the response to generation. A protected voice, recognition rule, mood appraisal or pursuit for the listener excludes unscripted composition. A fallback caused by suppressing an unsafe authored answer cannot become a writing prompt. Follow-ups, insistence, apology, explanation, withdrawal, silence, acknowledged disclosures and deferred bargains stay local.

## What goes to the provider

Authored selection is limited to a private opening refusal or challenge. Both paths require recognition and actual two-way delivery. Numa checks the current turn, attributed quotation, languages, audibility, memory receipts and disclosure rules. Faithful reading, authored-only scenes, public answers and missing receipts keep the local reply. Composition additionally requires a private exchange with exactly the two sent and two received memories. A witness, overheard fragment or another event during delivery rules it out.

The prose task receives the request the listener heard, whether it was reported, the audible delivery and speech guidance when available, and a measure of dialogue length. Selection adds numbered alternatives. Composition adds just the local answer. For example, “I tell the porter to return the ticket” is an account of a request. It gives the model no words to invent for the speaker and establishes no transfer. The scene text, gesture, identities from character records, private reasoning, rule names, other memories and future responses stay local.

## Review and cost

The reader's existing prose authorization covers at most one writing request and one independent review for the reply. The writing request has a ceiling of 120 output tokens. The selector can return only an integer choice. Choosing the first line ends the process. The composer can return just the listener's words, up to 140 characters. Core rejects an invalid draft before review. A change requires a fresh reasoning request comparing just the original and candidate replies against the same limited context, with a ceiling of 100 output tokens. Only an unambiguous boolean approval accepts the change. OpenRouter cannot retry these requests through Numa's alternate model, fiction or payment retry paths. Normal credit reservations and settlement still apply to each request sent.

No model text enters the edition. Core verifies the final wording against the original exchange again, retains any gesture and replaces only the quotation and corresponding speech receipts. A newly composed line marks the saved social change with `GeneratedWording` and the displayed moment as AI. The listener's decision, relationship effects, reader's words and turn count stay the same. A malformed response, refusal, outage or failed review leaves the original dialogue available. Reopening a saved reading uses its recorded wording.

The `--speech-exchanges` checks exercise the Studio form, approval, local rebuild, reopening and withdrawal. The `--communication` checks exercise delivery, physical access, selection, independent review, authorization, failed requests and reload with an unrelated fixture and a simulated OpenRouter transport.
