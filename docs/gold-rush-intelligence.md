# Nika 3.1.0 playtest

The live bookshelf showed 3.0.8. The local comparison package was 3.0.7. These results cover the English rehearsal of 3.1.0 built on 3.0.7. The local publisher reads the current 3.0.8 package from PostgreSQL, reapplies the interactive changes and repeats the checks before publishing. The rehearsal alone does not establish publication.

## Two readings to try

At breakfast in chapter 84, work out what fits around the laundry van. Take the cab directly to the clinic and return immediately. The round trip takes 24 minutes. Bringing the bags to the gate takes two more. Of the original 36 minutes, ten remain.

On a second reading, check the post with Eleanor and give her a sealed note for Karla. Go to the clinic, wait for another chance at the desk and head home. The map can tell Max how much time he has lost. He has to get back to the gate to discover whether anyone helped.

Try breaking the promise before asking, or arranging the earlier call. After the missed collection, go back to the linen after supper. Pressing tomorrow’s linen while Karla watches changes what happens when Max asks for the ferry page at breakfast.

## Measured changes

| The same Studio checks on both packages | 3.0.7 | 3.1.0 rehearsal |
|---|---:|---:|
| Character viewpoints | 227 | 227 |
| Viewpoints without a scene-specific decision | 94 | 28 |
| Longest stretch without two distinct options | 15 scenes | 8 scenes |
| Viewpoints with a pair of options in the package | 103 | 104 |
| First pairs played from the opening | 102 | 103 |
| Pairs with a visible difference | 34 | 45 |
| Pairs with an opportunity available on exactly one path | 6 | 21 |

At the chapter 24 counter, listening makes the reflection available and removes the listening action. Counting them as simultaneous alternatives would inflate the result. The opening comparison also misses some later forks. Separate tests follow 18 specific decisions through a save and reload, check 34 callbacks, and exercise 15 responses from six characters and four conditional choices across two complete Max readings.

The rehearsal retained the 93 chapter texts, titles and opening photographs. All 556 public asset hashes matched. The 376 approved insets appear at 377 placements. A separate fresh import matched 477 artwork placements across its own set of routes. The two counts refer to different packages.

## Twenty changes

All new conversations and consequences are interactive interpretations. The complete manuscript and approved artwork remain unchanged. The private evidence is in the edition’s authoring folder. The reader can only learn outcomes through the active viewpoint.

| # | Change | What to check |
|---|---|---|
| 1 | Richard’s airport choice | In chapter 31 the blue bag and the departure board lead to different questions about the first day. |
| 2 | Nina’s invitation | What Nina said to Karla in chapter 64 determines what she can ask in chapter 66. Waiting for an answer leaves her afternoon uncommitted. |
| 3 | Lexi’s first call | In chapter 15 she can follow up the make of the device or the private appointment she arranged in chapter 8. |
| 4 | Lydia’s registration check | Chapter 49 distinguishes copying the licence from checking the second door in chapter 8. |
| 5 | Mavis’s photograph | A request for a kitchen copy and recognition of the shelter lead to different questions the next day. |
| 6 | Trust repair | Keeping a replacement commitment in front of Karla changes the next breakfast. Repeating the request cannot erase the breach. |
| 7 | Competing responsibilities | Karla’s call can prevent her from helping with the van even when she is willing. |
| 8 | Distinct missed requests | Separate observations explain a refusal, a scheduling conflict and an unread note. |
| 9 | A messenger | Handing the note to Eleanor and leaving it in the rack have different effects. Help depends on delivery. |
| 10 | Conflicting evidence | The house compares the date on the note with the unfinished round. Max can independently show the date and check what the screen records in chapter 30. |
| 11 | Short viewpoint openings | 66 routes gained a specific first action. The 28 remaining observational roles have clearer titles and descriptions in the picker. |
| 12 | Longer playable stretches | New alternatives interrupt long sequences for Lexi, Karla and other viewpoints. The longest remaining gap is eight scenes. |
| 13 | Concrete memories | 125 action labels now name specific observations or responses. Their previous wording remains available as aliases. |
| 14 | Missed opportunities | The recap reports witnessed closures. A known destination can explain when the trip would arrive too late. |
| 15 | Travel and deadlines | The map counts both directions and the time needed at the destination. It withholds unseen deadlines and offsite outcomes. |
| 16 | Observation-dependent comparisons | Studio rechecks the available options after an observation and distinguishes a sequence from a genuine fork. |
| 17 | Travel comparisons | On Karla’s second route Studio can follow the chapter 48 detour through the return and into chapter 63. |
| 18 | Distant consequences | Selecting a chapter lets Studio follow a fact to a later decision, including Dr. Keane’s chapter 45 choice in chapters 49 and 82. The search is bounded to 16 preparation steps and 48 shared steps. |
| 19 | Cast identity review | Four of ten flagged profiles already had evidence-backed links. Six remain private. The review also separates Gwen from the woman hanging laundry and Sylvia from Beatrice. The archive has 83 linked and seven private-only profiles. |
| 20 | Shelf comparison | Book Studio compares the reviewed build with PostgreSQL, shows the manuscript, adaptation and edition hashes, and reports changed routes and decisions. A changed shelf stops the transaction. A fresh catalogue read checks the committed result. |

## Run the checks

Set `$edition` to the unpacked edition and run these commands from the solution root. They use no paid provider.

```powershell
$checks = 'tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll'
dotnet $checks --gold-intelligence $edition
dotnet $checks --geography $edition
dotnet $checks --gold-rush-walkthrough $edition
dotnet $checks --character-responses $edition
dotnet $checks --route-review $edition
dotnet $checks --editorial-review
dotnet $checks --project-import '../NumaData/Books/Book00Nika' $edition
```

