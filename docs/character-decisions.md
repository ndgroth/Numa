# Character decisions and consequences

The second assessment builds on the [first twenty improvements](reader-assessment.md). This batch covers how characters respond to the reader, what they do independently, and how an editor can test the result. New language support is in English.

## Try it in Numa

In **Book Studio → Book Review → Character routes**, search for Karla Reich. Choose **Compare choices** on the route that starts in the departure lounge. Compare sending a joke about the house with asking for a picture. The joke unlocks “Read the message from the airport again” in chapter 30. Reverse the two selections to check that the advantage moves with the decision. Studio uses independent previews and leaves the current reading untouched.

In the reader, open the recap after finishing a passage. **Recent decisions** links to earlier turns in the journal. **What changed** appears when the viewpoint has a new observation to report. Use the journal to look back without spending a turn.

## The twenty changes

| # | Improvement | How it works |
|---|---|---|
| 1 | Let an offer lapse when its conditions change | Recheck the character’s current knowledge and relationship before accepting an offer with those requirements. |
| 2 | Resolve competing answers once | A new question cannot collect the losing response from an earlier cue. A fresh witnessed cue can change the answer. |
| 3 | Keep earned opportunities visible | Reserve room in the four suggestions for an earned offer and an independent way forward when available. |
| 4 | Settle competing plans fairly | When independent plans compete at the same time, their authored resource priority matters. Committed work still goes first. |
| 5 | Remember missed appointments | A missed work window remains recorded after a reload and disappears when rewinding before the decision. |
| 6 | Check substitutes before forecasting work | A free schedule alone cannot make an absent helper available at a work site. |
| 7 | Ask who should hear a request | “Ask for help” can offer up to four people who are present and can understand the question. |
| 8 | Preview the exact words | “Ask Ada to check the door” offers “Could you check the door?” for confirmation. Speaking does not complete the task. |
| 9 | Understand natural waiting times | “Wait half an hour” and “Wait 1 hour and 15 minutes” use the same clock, interruptions and one-day limit as minute counts. |
| 10 | Protect private exchanges | When either speaker’s identity is uncertain, earlier private exchanges stay out of shared dialogue recall. |
| 11 | Avoid repetitive short replies | Repeating the previous generated reply to a different question triggers review. Brief yes or no answers and requests to repeat remain possible. |
| 12 | Focus the recap on decisions | Show up to four recent decisions from the active perspective. Exclude routine navigation, waits and memory controls. |
| 13 | Explain visible changes | Group newly witnessed changes by topic when the current passage is complete. |
| 14 | Return to a decision directly | Open the exact journal turn from the recap, including on earlier pages. |
| 15 | Explain independent behaviour in Studio | Book Review shows who can hear the request, what it costs, what can change willingness and how the outcome can be discovered. |
| 16 | Test independent responses after a reload | Studio tries eligible requests and reports how many decisions were scheduled, applied, cancelled or still pending. Untested requests stay separate. |
| 17 | Compare asking with staying silent | Compare what the character could observe and which actions changed when both readings reached the same place and time. |
| 18 | Make every character route searchable | Search by name, chapter or route ID. Filter for missing scene choices, single options or repeated menus. |
| 19 | Locate stretches with few decisions | Rank the longest stretches with fewer than two distinct authored actions. Open the corresponding draft scene and its evidence when linked. |
| 20 | Compare a decision on demand | Run two eligible choices from one starting point and compare destination, knowledge, access and later wording. A reported exclusive opportunity must work on one path and fail on the other. |

## Results from the development editions

| What Studio checked | Gold Rush 3.0.7 | War and Peace 1.3.1 |
|---|---:|---:|
| Character viewpoints | 227 | 121 |
| No scene-specific choices | 94 | 19 |
| Some choices, but at most one per scene | 30 | 2 |
| At least one scene with two distinct options in the book | 103 | 100 |
| Longest stretch of scenes with fewer than two options | 15 | 5 |
| Routes with a playable comparison from the opening | 101 | 100 |
| Comparisons with a visible difference | 34 | 100 |
| Comparisons that verified an exclusive opportunity | 6 | 10 |

Two *Gold Rush* routes had no simultaneous pair in the opening test. The counter scene in chapter 24 offers a follow-up only after the reader listens to the room. One of Karla's routes has alternatives in optional map scenes outside the main sequence.

**Editorial priority.** Start with the 67 *Gold Rush* comparisons where the test found no difference beyond the immediate choice wording. Keep intentional differences of tone. Where the decision is meant to change a later meeting, identify the witness, what they could learn and how the reader could discover the effect. Compare the same meeting again after the edit.

### Five decisions worth a closer look in Gold Rush

These five comparisons each followed eight common steps without detecting a change in later wording, knowledge, access or destination. The questions are editorial proposals. The reference for the choices is the local *Gold Rush* 3.0.7 edition.

| Route and chapter | Choices compared | Question for the author |
|---|---|---|
| Richard, 32 | Let Eleanor respond first or glance at her | Could Eleanor recognize the glance as a request to take over, and remember it afterwards? |
| Dr. Adriana Keane, 12 | Read the message through or look for the manufacturer’s answer | Would looking for the answer give her a specific fact she can use in the next consultation? |
| Eleanor Reich, 1 | Reconsider the first Thursday or check whether Karla has heard from him | Could a later conversation reveal which question Eleanor chose to pursue? |
| Dr. Helena Rook, 8 | Ask about the two ways of living or check the intake entry | Could a first-hand answer and a written entry lead her to ask different follow-up questions? |
| The house system, 3 | Greet Nika first or display the comparison | Which response would the system record as evidence, and where would Max see the effect of that record? |

## How to interpret the results

The inventory counts distinct scene-specific labels in chapter order. It excludes the narrator, ending screens, navigation, memory controls, shared rules and custom actions. Conditional actions count even when the particular reader cannot take them. An intentionally brief appearance may be complete as written.

The interactive comparison looks for the first eligible pair within 16 forward actions from the role’s opening. It offers up to four options shown by the reader and follows the first common onward action for up to eight further steps. It stops if the routes separate or there is no shared way forward. The immediate prose of the alternatives is excluded. No difference in this window leaves open the possibility of a later consequence. A difference in knowledge counts even if both routes reach the same ending.

The initiative playtest tries up to 16 different spoken requests, with up to 16 optional entrances and one simulated day per request. A missing comparison means the readings could not be aligned. The chapter 84 handoff is an [offline test proposal](autonomous-world.md), separate from the published novel. When Max asks while Karla trusts him, she acts at minute 30. A broken promise changes her decision. The trial compares both requests with silence and checks the observable evidence.

Approved character responses require the matching rules in a book. The local *Gold Rush* 3.0.7 package uses format 19. Its existing long-term consequences are playable. The newer response and initiative rules were exercised in test editions, including a temporary version of chapter 84. No approved text, artwork or published reading was changed.

## Repeat the checks

From the Numa project in PowerShell, use the normal Debug build. The route review compares up to 256 candidate routes in one edition. The remaining checks use temporary workspaces and offline providers.

```powershell
dotnet build Numa.slnx -c Debug -warnaserror
$checks = 'tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll'
$gold = '../NumaData/books/gold-rush/3.0.7'
dotnet $checks --route-review $gold
dotnet $checks --route-review '../NumaData/books/war-and-peace/1.3.1'
dotnet $checks --character-responses $gold
dotnet $checks --autonomous-world
dotnet $checks --language-and-writing
dotnet $checks --reading-context
dotnet $checks --journal-paths
dotnet $checks --reading-architecture $gold
dotnet $checks --editorial-review
dotnet $checks --import-media
dotnet $checks --project-import '../../Prv/Gold Rush' $gold
dotnet $checks --import-rehearsal
```

The separate dialogue and memory regression suites use the older gate lesson in *Gold Rush* 2.5.9. The English request benchmark retained all 60 first-attempt actions and all 20 clarifications. None of the 20 blocked requests advanced the story. These are fixed regression cases. Human readers and live models were outside this test.
