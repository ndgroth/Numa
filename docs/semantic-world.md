# The viewpoint's web of connections

The reader builds a [semantic graph](../src/Numa.Core/Evidence/SemanticWorld.cs) for the active character from the current edition and the exact reading. It can connect a local name, a role, a sign, an instrument and a destination. Each link carries its origin, the turn at which it was observed or projected and a confidence category. The graph lives in memory. Loading a save or opening an earlier fork constructs the appropriate view again. No separate database or paid model is needed.

## Reading a local convention

Suppose an edition says “In Lume, vaska means the ivory token. The ivory token is called a moon disc.” The character can type “Examine the vaska” when the current menu allows examining the moon disc. A question shows the available wording. The action still needs a separate confirmation. Learning this word grants no ability to speak or understand Lume in conversation.

Another passage could say “The silver badge sends a crate by canal to the orchard.” A reader who names the silver badge and crate at a later encounter can be offered the corresponding canal action. The graph checks that the original viewpoint saw the link and still has an eligible action for that cargo and route. An inconsistent destination, a different object or a missing option cannot create a route.

Only [matching actions](../src/Numa.Core/Evidence/SemanticGraph.cs) from the current eligible pool are candidates. A two-hop vocabulary expansion preserves the requested verb. An explicit tool relation can point to an existing opening or unlocking action. A route requires a consistent sign, load, method and destination. The reader offers at most four labels. Selecting a label rechecks the ordinary rules, ownership, permissions and story time.

## Confidence and access

| Category | Meaning |
| --- | --- |
| Established | An active disclosed fact, inventory identity or visible world law |
| Observed | A viewpoint-specific encounter, perception, situation reading or other current observation |
| Inferred | An interpretation of explicit passage wording, a reviewed inference or a deduction |
| Reported | An understood report or account |
| Believed | A local belief, interpretation or tentative hypothesis |
| Disputed | Conflicting senses of a term, contradictory accounts or a refuted conclusion |
| Unknown | No qualifying evidence is present in the projection |

A newer explicit withdrawal can retire an old definition. Reports of the same subject can disagree without making either account true. An explicit correction supersedes the older accounts on that topic. The speaker's private motives, participants' internal keys, forgotten memories, uncomprehended dialogue and unseen outcomes are excluded. Reader-only recollections never enter the graph. The view omits chapter decision markers, source-narrator passages, viewpoint pickers and detached branches. A role is linked only to a currently identified person in the encounter.

The [text extractor](../src/Numa.Core/Evidence/SemanticText.cs) recognises selected English and French constructions, including explicit fictional-language definitions. It skips common uncertain formulations, questions and quoted utterances. Human judgment remains necessary for metaphor, irony, ambiguous names and unusual syntax. A graph inference only informs a proposal. It cannot change an active fact, enable a forbidden choice or transfer ownership.

For bounded work, extraction examines up to 12,000 characters and at most 31 relation candidates per passage. Stable parses can be reused. Scanning prior turns is limited to the last 256, with up to 24 relevant source contexts. Conditional openings, mutable claims, direct speech and user-written text are excluded from that historical pass. Current projections cap at 96 links, and a context query returns at most 12. This is a working vocabulary. A fact beyond the window may have no inferred link even when the journal still has the original sentence.

## Authoring and verification

Studio compilation, edition upgrades and [reanalysis](reanalysis.md) write a private `authoring/semantics.json` report. The [index](../src/Numa.BookProcessing/Analysis/SemanticIndex.cs) is an editorial aid. Each reference has a scene, chapter, relation kind, UTF-16 position, length and SHA-256 of the UTF-8 excerpt. A non-null `choiceIndex` uses that zero-based action's outcome. Other locators refer to the scene passage. The report retains up to 4,096 references and counts omissions. Conditional action text enters a character's graph only after the character actually performs that action. A private report can never supply model context.

Use a new report filename to inspect any existing package offline, including an older edition without the index.

```powershell
dotnet run -c Release --project src/Numa.Author -- review-graph ../NumaData/books/gold-rush/2.5.6 ../NumaData/local/playtests/graph-example.json
```

[SemanticGraphChecks](../tests/Numa.Checks/BookProcessing/Analysis/SemanticGraphChecks.cs) exercise a synthetic lexicon, hidden information, direct routes, conflicting accounts and correction, unplayed choices, earlier branches and language boundaries. The [goal evaluation](agency-evaluation.md) uses the same ordinary typed input. Static citations, projected link instances and completed reader goals are different measures.
