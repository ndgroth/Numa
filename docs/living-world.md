# Places, people and branches in a reading

The reader and Studio can develop a new encounter from a custom request. Enter the reviewed opening to accept its additions. An unplayed suggestion changes nothing. The edition, the other readings and the manuscript stay as they were.

## Exploring a discovery

The active viewpoint retains what it observed. An observation can have a recall action even when there is no evidence for a physical interaction. Look in the reader’s known details for available actions and journey times. A menu shows at most four choices. Typing an available action by name goes through the same checks.

- A route connects its point of discovery to a nearby place. A second route can start there. A journey advances the clock in either direction. A route can require a carried item or be blocked by current conditions. Follow the return route one connection at a time.
- A person can be seen at a distance before the viewpoint can address them. Arriving changes the contact list. The reader checks hearing, speaking and comprehension for each direction of an exchange. An observed gesture does not establish a translation. A reviewed exchange can leave a relationship detail with the observer. Other questions can receive a separately reviewed reply when generation is available.
- A portable object becomes available where it lies. Taking it creates one inventory identity. Leaving it in another place moves that same object. Using it can consume it. A consumed object stays gone on that route.

The journal preserves the choices and effects. Forking before a discovery removes that knowledge and those interactions from the new reading. Forking on a visit restores the location, custody and previous exchanges at that point.

## Following a detail through a book

In **Free** mode, open **Explore → Wait and plan**, choose **Recurring phrase** and copy a few words from your character’s current passage. In Studio or the reader you can also type `notice: aurelin braid` if those words appear in the passage. Use the same spelling and capitalization. Choose 4–64 characters. This works offline.

You can ask in English or French to remember something for later. For example, “Remember the shape of the aurelin braid for next time” can offer “aurelin braid” for confirmation. Only the words you confirm are saved. Use `recall:` to ask about a past memory.

If the words appear again in a different scene for this character on this route, you can compare the earlier and current excerpts. The comparison costs no story time. It leaves the original way forward available. You can also keep reading, wait for another occurrence or cancel the intention. A comparison uses one of your eight saved intentions until you use it or cancel it.

The wording can change. If the character learned that a local name means something else, the later name may be enough. An actual decision can also establish the condition that changed a later opening. These connections work offline. For decisions in an imported story thread, the reader can show which earlier choice earned the option you see now, even when you never marked a phrase.

For a less direct connection, use **Draft a connection check** beside the saved phrase in a later scene. This prepares a prompt such as `connect: lighthouse beacon`. You can edit or discard it before sending. In **Authored** mode, enable **Live AI for this prompt** to request a new interpretation. When the character previously heard a promise to repair a beacon and later sees the tower lit after the lamp was repaired, a possible link can show both excerpts together. The character gains no new facts or permissions from the interpretation.

New live reviews can use credits. A rejected comparison leaves the intention open. In **Fully dynamic** mode, **Discover extra actions automatically** also lets the reader propose an optional comparison on first entering a new scene with an empty suggestion slot. Choosing an already reviewed comparison and rereading it need no additional generation.

Live writing can also offer a choice marked **Saves an intention** during a side scene. The choice gives the character a reason to remember something specific. For example, a weaver might decide to remember which loop in a braid was shorter. If the braid is mentioned again, a new choice can recall why the weaver cared. You decide whether to make that comparison. Seeing the words again establishes no connection between the two objects.

The writer and continuity reviewer work from what the character already knows. For a new reflection the writer must quote a visible detail and preserve the phrase in the decision, later action and reflection. The reviewer must approve the reflection separately. A rejected reflection can leave an ordinary choice playable. If the writer proposes no later prose, the reviewer can identify a decision to remember a phrase shared by the request and the passage. That choice uses the same literal excerpts as an offline comparison. The review runs within the existing request. Choosing the saved response later needs no further generation.

Literal comparisons use whole words in the current character passage, including any applicable changes to its wording. Text belonging only to a linked narrator cannot trigger a comparison. A different viewpoint, a different history or a partial passage cannot supply the evidence. In a linked chapter a reader can mark words from the character’s own encounter. A side-scene writer can propose a new intention only from a complete, unlinked character passage.

The journal stores the decision and the later response separately. Fork before the decision to remove it or immediately before the comparison to try another response. Correcting the original remembered decision retires its reflection. Neither excerpts nor reflections supply evidence of a new fact, possession, action or change in the world.

The `--simulation` checks use controlled provider replies and an independent book. The `--current-edition` checks follow playable routes in two published books. For an optional trial with an installed local model, run `--intention-local <model>`. It counts reviewed decisions and confirmed literal comparisons separately. Each trial starts from the same scene without the later passage in the prompt. The [semantic memory checks](semantic-world.md) test what happens after reaching the later passage.

## Continuing a branch

A choice marked **new branch** commits to a consequence that would contradict returning to the manuscript. A longer branch can begin with a new objective. The reader shows the objective with the character’s known details and advances the chapter number independently.

**Continue into the next chapter** asks for a new passage, progress on the existing objective, a next objective and reviewed choices leading to a possible ending. The next chapter can offer the same opportunity again. The earlier commitment stays in force. A failed review leaves the current chapter and choices intact. A choice marked **ending** concludes this reading. Fork before the commitment to recover the original route.

In the credit-based web reader, choose **Insert next chapter prompt**. This fills the custom action field. In **Authored**, enable **Live AI for this prompt** and review the spending limit before sending. In **Hybrid** or **Fully dynamic**, submitting the prompt uses the automatic limits for this reading. Only an explicit chapter request can incur a chapter charge. Studio has a direct continuation button when a longer branch is open.

Opening a new generated encounter, requesting a fresh chapter or obtaining a spontaneous reply requires a configured provider. Already reviewed choices, travel, item actions, prepared exchanges, recall and endings work offline.

## Implementation and checks

Each addition records its originating scene, viewpoint, turn, exact visible evidence, exact opening observation and reviewed recall. Optional interactions have their own evidence. The continuity reviewer sees their proposed outcomes and checks them together with the opening. The application rejects incomplete reviews, undeclared properties, reserved actions and unsupported locations or abilities. A proposed name never acts as an inventory ID or a permission.

Core records movement and interactions in the reading’s world history. Links are reversible and anchored to the discovering viewpoint and scene. Residents and loose items can be assigned to an earlier new place in the same proposal. New interaction terms apply only to their declared object, route or participant. Authored actions stay unavailable while visiting a side location. Only current residents can participate in its conversation.

An opening can introduce up to three additions. Each reviewed batch allows up to eight choices over four levels. A chapter request carries the original commitment, the most recent eight chapter records and a bounded set of current observations. It excludes the text of unread fallback endings. The full history stays in the save. The knowledge projection uses the twelve most recent additions for that viewpoint.

[LivingWorldChecks](../tests/Numa.Checks/Core/World/LivingWorldChecks.cs) exercises nested journeys, access restrictions, custody, consumption, language barriers, shared memories and ten successive chapter continuations with repeated submission receipts. [DivergenceChecks](../tests/Numa.Checks/Core/Stories/DivergenceChecks.cs) covers pending offers, rejected descendants, independent endings and earlier forks. Both use controlled provider responses.

## Routines and travel in format 29

### Try a changing service

A custodian posts the balance at a market. The counter shows seven veks and the custodian debits two every five minutes. The reader can pay a further two or walk away. After an eleven-minute walk two debits have fallen due. The keeper knows the balance is three. A traveller without a receiver still has the last reading of seven until they see the board again.

These are the independent test conditions. A different book supplies its own quantities, words, people, institutions and times.

### What imports can establish

A complete import can propose a `routine` with a numeric situation on a character route. The world reviewer gets the current passage and local evidence. It checks the operator, sign, timing, physical limits, public report and any equipment or exception. The original source route remains intact. A remembered claim, an attributed saying or a possible future job is insufficient.

An author can attach the same rule to the first cited observation of a quantity. This example assumes that the operator ID already appears in the scene. The quoted sentence must occur at that character’s current focus.

```json
{
  "key": "levy",
  "label": "Market dues",
  "kind": "local credit",
  "counterpartyId": "keeper",
  "value": 7,
  "unit": "veks",
  "minimum": 0,
  "evidence": {
    "paragraphId": "opening",
    "quote": "The board showed 7 veks. Each keeper debited 2 veks every 5 minutes for 3 rounds except in fog and posted the balance."
  },
  "wording": {
    "quote": "The board showed 7 veks.",
    "alternative": "The board showed the remaining credit."
  },
  "routine": {
    "schedule": "every 5 minutes",
    "everyMinutes": 5,
    "delta": -2,
    "occurrences": 3,
    "sense": "sight",
    "closedBy": "fog"
  }
}
```

- A clock starts on first entry. Its first slot falls one interval later. An explicit daily cadence uses `daily: true` without `everyMinutes` and follows the edition’s day length. No wall-clock time elapses while a reader is away from the application.
- Each clock has two to sixteen scheduled slots. An ongoing routine without a printed end uses the sixteen-slot simulation limit. A missed slot is recorded and consumes its place in the schedule. Returning to the scene does not restart a clock.
- The worker’s existing schedule, presence, custody, equipment condition and the current environment can prevent work. A `toolId` must identify the worker’s equipment or an object at its original station. Removing or consuming it can change later outcomes.
- Amounts stay within the cited bounds. A competing transaction that would overdraw a known balance before completion becomes unavailable. Ordinary menu and typed choices use the same eligibility check. Existing timed actions retain their interruption checks.
- A visible posting can be read on return. A spoken update can be missed. A cited `receiverId` and `receiverSense` allow a simultaneous remote report only when the viewpoint actually holds the working receiver outside a container and can perceive it. A missed transmission does not catch up automatically.
- The event history records actual outcomes. Situation receipts keep each observer’s knowledge distinct. Existing character communication and appointment rules govern other exchanges. The routine alone cannot spread an unrelated secret, manufacture a possession or invent a transaction.

### Public walks

The map can extend a public walk through one known junction. Both mapped legs must be unconditional, have a verified return and meet at the same scene and coordinates. Both places must already be known from the departure site. Private destinations, unknown paths and paths with deadlines or access conditions are excluded. The map adds the two distances and durations, then uses the existing visit and return mechanism. A reader can walk while a service is running. Offsite changes continue during both legs.

### Verification

Run `dotnet tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll --simulation` after building. The independent market fixture exercises the world proposal, review, offline checkpoint reuse, publication into a temporary test package, travel, missed announcements, receiver custody, interrupted service, competition for credit, reload and return. It uses no paid provider or database.
