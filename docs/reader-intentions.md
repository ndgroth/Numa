# Plans, viewpoints and story time

In a playable character scene, open **Explore → Wait and plan**. In the Studio preview, use **Plans and time** for the same commands. A saved instruction belongs to the current character and reading. It does not give that character access to a tool, another person’s knowledge or an unavailable action.

[Planning and concurrent actions](decision-planning.md) explains prerequisite steps, numeric goals and doing two compatible things at once. [Agreements](society.md) covers offers, revisions and deadlines. The optional [reader-only panel](narrative-depth.md) keeps earlier viewpoints separate from the current character's knowledge.

## What to type

| Request | Behaviour |
|---|---|
| `goal: Find a way home` | Keeps a personal goal, even when the story has no matching action yet. |
| `always Listen for footsteps` | Keeps that instruction after use. It becomes ready again after another turn, provided the action is still possible. |
| `when minute 30 then Open the gate` | Offers the action once the clock reaches minute 30 and the action is eligible. A wait stops at this decision point. |
| `if The bell rings then Listen for footsteps` | Uses a disclosed observation as the condition. The wording must match a visible report. |
| `follow orders` | Performs one eligible order, favouring the least recently used. If none is ready, waits for the next scheduled decision or one minute. |
| `wait 20 minutes` | Advances the world for up to twenty minutes. A scheduled interruption can shorten the wait. |
| `stay silent` | Lets one minute pass without speaking. Observable events and other characters can still act. |
| `reply “What happened?”` | Continues the current conversation after checking the listener, language and communication abilities again. |
| `Ask Ren, Are we late?` | Addresses the named listener using the exact question, including punctuation. |
| `Je dis à Ren : Je ne pars pas.` | Speaks the words after the colon without interpreting them as actions. |
| `Ask Ren about the crossing` | Offers a possible question. Only confirming the displayed line starts the conversation. |
| `ask again` | Repeats this character’s last question to the same available listener. |
| `do that again` | Repeats the last matching local action if its original identity and label are still available. |
| `direct: A distant chime` | Introduces an external event through a prepared cue or a new proposal supported by the passage. |
| `study: forward window` | Retrieves a disclosed edition detail or a passage excerpt. [On-demand study](on-demand-study.md) can add a separately reviewed interpretation. |

Use the wording of an action for an actionable goal or order. The condition can name a location, active environment, carried item, disclosed fact, visible situation or observed event. A private event record cannot trigger a reader’s order. The panel holds up to eight concurrent intentions per viewpoint. Use **Carry out** for a particular action or **Cancel** to withdraw it. A successful matching action clears a one-time intention. The reader still decides when to proceed. No instruction starts a background task.

The reader recognizes ordinary first-person phrasing in English and French. “I shut the oak cabinet” can match “Close the oak cabinet”, and “J’ouvre l’armoire” can match “Ouvrir l’armoire”. A pronoun can refer to the specific item just handled or a participant in the current conversation. Keep the intended target, recipient and direction explicit when more than one interpretation is possible.

An incomplete target or a change in manner can produce a question even when only one action looks similar. Up to four eligible completions are shown. No turn is saved until the reader confirms an action or submits a clearer request. If an event or another participant interrupts a sequence, completed effects remain in the reading. Later steps require a fresh decision.

If a model alone suggests a prepared action, the reader must confirm its wording. Each confirmation checks the current scene and permissions again. For example, “Open the box then examine the map” can prompt a choice of boxes. Confirming “Open the red box” keeps the map step available for the next decision. At a chapter marker, choices for later text stay unavailable until that text is visible.

Use the visible label or a phrase approved for that edition. An internal identifier cannot fill in an omitted destination in “I walk”. Scripts can still submit literal compound IDs such as `open-red`. A menu selection retains its explicit action ID. During new imports, Studio can propose up to two alternative phrasings per action for separate approval. Older editions continue to work with their existing labels and aliases.

[Action guidance](agency-evaluation.md) covers corrections, numbered options, alternate methods and returning to an earlier question with a named listener.

## Freedom and director mode

**Faithful** retains prepared routes and controls, including reviewed cues. It blocks spontaneous events and new side scenes. **Guided** permits locally reviewed diversions that can rejoin the book. **Free** also permits an explicit decision to start an independent branch. Free is the compatible default for older readings. Each mode respects established eligibility, knowledge, language and object custody. A mode change is recorded for that reading and restored by a fork.

Director mode proposes an occurrence outside the active character’s control. Prepared cues can be played offline. For a new event, select **Draft an external event** and complete the prompt. The model must cite visible evidence and supply a plausible response. A separate review checks the event and proposed response before either enters the reading. In the credit-based reader, use the existing Live AI checkbox to authorize model work. Freedom settings never authorize a payment.

## Authoring a calendar

An optional `calendar` in a Studio draft compiles to a format 12 edition. Use the final playable scene and actor IDs. Omit unknown information. The clock counts elapsed story minutes. Authors can set the year at minute zero, day length, days per year and ordered season boundaries. This supports invented calendars with fixed-length years. There is no assumed season, birthday or daily schedule for an unannotated book.

The following example assumes a playable scene called `quay` containing the quoted words. Its viewpoint is `reed`. The simultaneous `booth` scene uses another viewpoint, the same chapter and the same explicit place ID.

```json
{
  "calendar": {
    "firstYear": 12,
    "daysPerYear": 4,
    "minutesPerDay": 10,
    "seasons": [
      { "firstDay": 1, "name": "Flood" },
      { "firstDay": 2, "name": "Ebb" }
    ],
    "ages": [
      { "actorId": "reed", "birthYear": 10, "birthDay": 1, "sceneId": "quay", "evidence": "I am two years old." }
    ],
    "routines": [
      { "id": "bell", "sceneId": "quay", "firstMinute": 3, "interval": 10,
        "text": "The bell rings.", "sense": "hearing", "interrupt": true, "evidence": "A bell hangs" }
    ],
    "moments": [
      { "scenes": ["quay", "booth"] }
    ],
    "passages": [
      { "sceneId": "quay", "label": "Cross the short year", "minutes": 40,
        "passage": "Another short year slips by.", "evidence": "short year" },
      { "sceneId": "quay", "label": "Remember the bell", "minutes": 0, "recallSceneId": "quay",
        "passage": "I remember the bell at the door.", "evidence": "A bell hangs" }
    ],
    "cues": [
      { "sceneId": "quay", "label": "A gust stirs the bell", "evidence": "A bell hangs",
        "passage": "A gust rocks the bell.", "response": "Listen to the bell", "outcome": "The echo dies away." }
    ]
  }
}
```

Give each viewpoint its own perception of a simultaneous occurrence. Switching perspectives preserves the minute and uses the new character’s evidence, language, sensory access, age and personal instructions. A zero interval schedules a routine once. A positive interval repeats it. A long jump records the most recent occurrence and the repetition count without iterating over every minute. A flashback needs a previously visited scene for this viewpoint and leaves the physical clock unchanged.

[ReaderIntentionChecks](../tests/Numa.Checks/Application/Choices/ReaderIntentionChecks.cs) exercises both application paths, private plans, clarification, deadlines, age progression, same-event role changes, director review and forks using a fictional calendar and controlled provider responses.
