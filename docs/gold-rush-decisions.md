# Gold Rush 3.2.0 · Published English edition

Published to the local Numa database on 18 December 2026. A fresh database read verified the manuscript, 93 chapters, reader media hashes, private profiles and edition fingerprint. The [local reader](http://127.0.0.1:5088/bookshelf) served the 3.2.0 cover with the expected SHA-256. Start a new reading to use this edition. Existing saves stay with their original edition.

The running application supports story format 23. The published edition uses authored actions for the 15 replies and explicit choices for requests, broken promises and repair. The chapter 84 rota shows the deadlines. Live map countdowns and free-form interpretation of spoken requests need the newer reader and story format. The existing application can match the specific English examples in items 13–15 by alias. General English phrasing, numbered menu confirmation and the Book Studio tools are in the new application build. The running applications were not restarted.

The [previous batch](gold-rush-intelligence.md) is included. This batch adds 12 decisions, four ways to phrase an English request and four improvements to Book Studio. The choices and their consequences are interactive interpretations. The complete novel and approved artwork are unchanged.

## What to try

As Max in chapter 6, set a card alert. In chapter 9, check when the house ordered the coat. Play again and ask what the house means by a gift. This time Max can ask to hear the request again. In one reading he can check what he paid for. In the other he can check what he actually said.

For a longer test, start as Max in chapter 1. Save a Sunday bus timetable or date a photograph. Return to the same decision in chapter 22. Only the timetable lets him check whether the bus stops at Karla’s hotel on Sunday.

## Twenty improvements

| # | Viewpoint | Chapters | What changes |
|---|---|---|---|
| 1 | Max | 1 → 22 | A saved timetable lets Max check the hotel stop. A dated photograph gives him a way to begin a message to Karla. |
| 2 | Max | 6 → 9 | A card alert fixes the time of the coat order. Questioning the gift gives Max a recording to check instead. |
| 3 | Max | 7 → 28 | Max can test his sketch of the gate with Graham or use what he learned about Graham’s arrival to arrange a call. |
| 4 | Max | 14 → 18 | Counting workdays lets Max check the calendar. Marking the last instalment lets him ask Dr. Bell to put the date on her estimate. |
| 5 | Max | 70 → 72 | Saving the charge lets him ask about the next call. Recording the wait gives him a separate account of lost time. |
| 6 | Max | 90 → 93 | Copying the name and order number lets Max sign a witness statement. Comparing the ledger dates lets him establish what happened before he arrived. |
| 7 | Karla | 64 → 83 | The copy Karla checks determines whether she can claim the quarter hour or ask Nina to count repeated requests. |
| 8 | Karla | 87 → 93 | An earlier confidence changes how she handles the post and what she asks Max to do beside her. |
| 9 | Celia | 1 → 31 | Her delivery instructions and Graham’s promise about the bucket lead to different ways of settling the delivery. |
| 10 | Matthew Kross | 2 → 90 | The wording of the condition leads back to the wage book. A mark on the blotter lets him reconstruct a fold in the letter. |
| 11 | Eddie | 6 → 56 | A private invitation leaves a way to offer Max a lift. A shared joke gives Eddie a reason to post the old photograph. |
| 12 | Dr. Voss | 16 → 43 | Recording the request for a clean estimate changes which copies she gives Nika. Recording the question about her jaw changes what Voss can show her later. |
| 13 | English requests | Cora | “Ask if the wife knew” can match “Ask whether the wife knew”. Conditions later in the sentence still matter. |
| 14 | English requests | Nina | “Show the claim to Karla” can match “Show Karla the claim”. Showing an item leaves ownership unchanged. |
| 15 | English requests | Karla and Norman | “Reread the message from the airport” and “Recheck the date” require the corresponding repeat action. A first inspection remains separate. |
| 16 | English requests | Current menu | “Choose option 2” asks for confirmation using the visible order. A bare number remains available as a spoken answer. |
| 17 | Book Studio | Chapter filter | Studio can follow up to 112 actions from the opening to reach a selected chapter. The ordinary opening search keeps its 16-step limit. |
| 18 | Book Studio | Later passages | Studio follows an earlier decision to a changed arrival passage, even when both readings still offer the same choices. |
| 19 | Book Studio | Two-sided decisions | At a comparison point, Studio can play an exclusive action on each side and verify that the other reading rejects it. |
| 20 | Book Studio | Action visibility | A verified action is identified as a displayed suggestion or a command that worked when typed. |

The historical signature passages now use Nika Vaughn. Kross’s full name is Matthew Kross in the picker and headings. His signature stays “M. Kross”. Existing scene identifiers and the previous picker wording remain available for compatibility.

## What the tests showed

The same Studio review ran on the 3.0.8 snapshot retrieved from PostgreSQL and on the verified 3.2.0 release. Nine overlapping choices keep the published wording and dialogue timing.

| Measure | 3.0.8 | 3.2.0 |
|---|---:|---:|
| Character viewpoints | 227 | 227 |
| Viewpoints without a scene-specific choice | 91 | 28 |
| First pairs played / viewpoints with potential pairs | 103 / 105 | 108 / 109 |
| First pairs with a visible difference | 35 | 50 |
| First pairs with a verified exclusive opportunity | 8 | 26 |

The counter in chapter 24 has two sequential actions. Listening opens the next action and closes the first, so the two never appear together. The 28 observational roles remain labelled in the picker.

The first-pair review samples the opening of each route. A separate set of 42 scripted comparisons covers 24 decisions, including both sides of all 12 new ones. The tests check access, the later action, the saved outcome, and the facts the viewpoint can recall. In the chapter 90 test, Studio plays through to chapter 93 and checks that each of Max’s two follow-ups is on the correct menu.

The new batch adds 42 actions and 48 viewpoint-specific facts to the previous rehearsal. With both batches and two chapter 89 alternatives for the running reader, the published package retains all 3,970 original actions and adds 104. The longest stretch without two distinct options is seven scenes. All 93 chapter texts, titles and opening photographs matched the master. All 555 public asset hashes from 3.0.8 matched, including 376 inset images at 377 placements. A separate import from the source project matched all 477 placements in that import’s own set of 121 routes.

The two English command suites resolved 60 of 60 executable requests and clarified 20 of 20 ambiguous requests. Neither recorded an unauthorized turn. The cross-book check played 100 of 100 opening pairs in *War and Peace* 1.3.1.

## Publication check

The running bookshelf displayed Gold Rush with the label **EDITION 3.2.0** and the **Start a new reading of Gold Rush** button.

Both the deployed and updated reader libraries loaded the same 1,092 scenes, verified every public asset and played all 42 comparisons with the initiating and follow-up choices visible. Numa checked the previous edition and digest under its publication lock. The 3.2.0 digest read back from PostgreSQL was `B405ED9BA6B0B3A8ACDCC0D28B36D50C70ECCB5B03D2FF6A5C5B4F35C8D41EFC`.
