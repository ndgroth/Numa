# Places, people and branches in a reading

The reader and Studio can develop a new encounter from a custom request. Enter the reviewed opening to accept its additions. An unplayed suggestion changes nothing. The edition, the other readings and the manuscript stay as they were.

## Exploring a discovery

The active viewpoint retains what it observed. An observation can have a recall action even when there is no evidence for a physical interaction. Look in the reader’s known details for available actions and journey times. A menu shows at most four choices. Typing an available action by name goes through the same checks.

- A route connects its point of discovery to a nearby place. A second route can start there. A journey advances the clock in either direction. A route can require a carried item or be blocked by current conditions. Follow the return route one connection at a time.
- A person can be seen at a distance before the viewpoint can address them. Arriving changes the contact list. The reader checks hearing, speaking and comprehension for each direction of an exchange. An observed gesture does not establish a translation. A reviewed exchange can leave a relationship detail with the observer. Other questions can receive a separately reviewed reply when generation is available.
- A portable object becomes available where it lies. Taking it creates one inventory identity. Leaving it in another place moves that same object. Using it can consume it. A consumed object stays gone on that route.

The journal preserves the choices and effects. Forking before a discovery removes that knowledge and those interactions from the new reading. Forking on a visit restores the location, custody and previous exchanges at that point.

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
