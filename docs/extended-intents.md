# Finding and acting on details in a scene

The reader and Studio accept English and French requests. Start with a question if you are unsure which actions are available.

| Request | Behaviour |
| --- | --- |
| “What can I do here?” | Lists up to four eligible actions for the current decision. |
| “Que puis-je faire avec le ruban ?” | Lists eligible labels mentioning the ribbon. A question leaves the turn unchanged. |
| “Inspect the fluttering banner.” | Can quote “One striped banner flutters over the quay.” The action must belong to the named object in the visible text. |
| “Je prends le pion.” | If different visible pieces are within reach, the reader can choose a specific one. |
| “Je le range dans ma poche.” | Uses the recent object when its identity is clear. The pocket must be usable and have space. |
| “Qu’y a-t-il dans ma poche ?” | Lists recorded contents belonging to the current viewpoint. |
| “I pull the token out of my pocket.” | Moves the same item from personal storage into an available hand. |
| “Je pose le pion sur la table.” | Places the carried object on a reachable surface. |
| “Je dépose le pion dans le tiroir.” | Places it inside the drawer. An ordinary survey does not show the contents. |
| “Regarder dans le tiroir.” | Inspects that particular drawer, subject to the viewpoint’s senses. |
| “Je récupère le pion dans le tiroir.” | Retrieves the existing item from the named location. |
| “Je donne le pion à Ana.” | Uses an eligible handover for the exact item and recipient. The recipient can still decline. |
| “J’attends une heure.” | Advances the existing story clock for up to 60 minutes. A scheduled interruption can shorten the wait. |

Use the names established by the edition. For common operations the verb may be in either language, provided the target names still match. An unfamiliar name, different direction or change in owner cannot establish a new identity. A title or ownership claim absent from an available label can prompt a question. Confirmation submits the visible wording as a fresh request and checks the current state again.

A character can inspect what they carry with “What am I carrying?” or “Qu’ai-je sur moi ?”. The result includes accessible recorded items carried by that character. An inspection cannot create inventory, grant a new ability, read a hidden report or substitute an unmarked action at a source decision. A designated article of clothing, grip limit, required permission or special object use still comes from the edition. Generic interactions remain subject to the reading’s rules and the [selected freedom mode](reader-intentions.md).

## Verification

[ExtendedIntentChecks](../tests/Numa.Checks/Application/Intent/ExtendedIntentChecks.cs) exercises Studio with no provider. It covers bilingual handling of the same item across saves and earlier snapshots, personal storage, access restrictions, elapsed time, ordinary inventory questions and exact evidence. The [existing reader checks](../tests/Numa.Checks/Application/Intent/IntentMatchChecks.cs) cover eligibility, command completion and refusal.

The December follow-up replayed the same 350 unlabelled local requests and menus as the [model comparison](model-comparison.md). Direct matches rose from 68 to 70. All 68 previous direct outcomes were unchanged. The two additional successes were repetitions of one visual request. Three more requests prompted for confirmation, bringing the totals to 70 direct outcomes, seven questions and 273 refusals. Some requests were genuinely unsupported and no human ground truth was available. These counts measure coverage on that sample.
