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

## Automatic literary memory

At the end of a passage, open **Connections to earlier passages** to see two passages together. The reader and Studio show up to three comparisons. A detail may first be disclosed, then take on a different meaning many chapters later. Reading the comparison changes no story facts, beliefs, actions or time. The comparison stays with its saved passage and uses no suggestion slots.

Complete imports can prepare comparisons during the original literary review. The compiler looks for important observations directly supported by the source and retained connections with two exact citations. The same role must be able to read both excerpts. A new review or a change to the endpoints can invalidate a proposed link. The published edition carries the words and relation category. Private explanations remain in the authoring workspace.

An eligible turn records that a complete, unchanged passage was shown. A visit, a chapter jump over the passage, a partial source decision or a different character’s route supplies no such evidence. Windowed decisions and altered openings are excluded. When a later citation comes into view, the reader checks the preceding 4,096 turn receipts. This works offline for prepared connections on the original text and on character routes. An earlier fork cannot inherit a future result.

On character routes in earlier editions, **Repeated wording** shows two sentences that share a distinctive pair of nearby words. They must occur together as a phrase in at least one of the sentences. The reader omits competing matches. This is a textual observation only. The reader leaves it to you to decide whether both passages describe the same thing. This fallback stays separate from reviewed links and cannot revive rejected interpretations in a format 31 edition.

### Why a character acted differently

An earlier refusal may look like a change of heart until a later passage explains that the road was blocked. Open **Connections to earlier passages** to compare the two quotations. Highlighted phrases identify what the explanation relies on. The reader shows the explanation only after reaching both passages on the same route.

**Explanation given later** identifies a reason the later passage presents. A character’s account can still be wrong. **Possible reading** comes with an **Alternative reading**. If the evidence cannot support both interpretations, the inference is withheld.

| Category | Evidence required |
| --- | --- |
| `recognition-disclosed` | Someone acknowledges a recognition that occurred earlier. The listener learns of it later. |
| `concealment` | The text gives explicit evidence of deliberate concealment. Continued silence alone is insufficient. |
| `purpose-revealed` | A later explanation gives the purpose of an earlier action. |
| `changed-mind` | The person revises a position or intention. |
| `changed-circumstances` | The situation changes what the person can or chooses to do. |
| `conflicting-accounts` | Two accounts differ. The discrepancy alone does not establish a lie. |

The first three categories require a stated basis. The last requires an inference and a credible alternative. Either basis can apply to a reversal or changed circumstances.

During import, the literary editor and critic can use the surrounding exchange for attribution. They assess the reader explanation separately, using the two cited quotations as its evidence. Only a retained link with explicit approval can carry the explanation. The private interpretation and critique stay in authoring. Earlier checkpoints without a separate verdict still supply their original connections.

For a live comparison the second review sees the selected evidence, the current passage and the draft explanation. It must independently identify the category and basis and quote supporting words from the later passage. If the two reviews disagree, no explanation is shown. These observations never become character knowledge or spoken dialogue.

Use `--behavior-local <model>` for a small local trial on independent pairs. The optional `--behavior-nika-local <model> <master-path>` check exercises editorial comparison on preselected chapter 33 and 84 citations. It tests interpretation given the evidence, not whole-book discovery.

### Optional live recognition

In the reader choose **Live AI options → Fully dynamic → Review earlier details automatically**. This option starts off and uses the selected spending limits. In **Free** narrative mode it can check a new character passage against earlier details even when you have never marked a phrase. Both selection and independent review can use credits. Neither opening the comparison nor replaying it requires a new call. Discovery for manually saved phrases, if enabled, takes priority over an unmarked review. Only one discovery runs for an arrival.

The reader considers at most 96 earlier scenes from the character’s history. It favors important source observations and words that distinguish a detail from other passages the character has seen. Older editions use their existing sentence index, including commitments and contradictions. The reviewer can receive up to eight eligible citations, at most one per earlier scene. A failed or unsupported match leaves the passage and menu intact. Only the exact earlier and current quotations and a tentative heading are shown. The complete-book narrator never supplies evidence to a character’s live review.

Run `--literary-import` for controlled tests. The offline `--automatic-memory` check verifies that retrieval includes the expected earlier chapter or displays its repeated wording. The optional `--automatic-memory-local <model>` trial also uses a locally installed model on selected arrivals in the published books. It starts at the character picker, follows available routes and supplies neither a marked phrase nor an earlier chapter to retrieval. A proposed connection is an interpretation and an abstention is a valid result.

## Connecting earlier decisions

The reader checks an active saved phrase against the current character’s passage. A literal recurrence takes priority. The offline resolver can also follow up to two unambiguous definitions the character encountered in the same history. It excludes withdrawn definitions, disputed meanings, unplayed choices and ambiguous matches.

For a conditional opening, the reader checks the actual turn that established its single disclosed prerequisite. That turn must be the character’s own decision at the marked scene and name the saved detail. Only the exact added text is shown. The same receipt check can explain why an eligible action is available without a saved phrase. A shared topic or a private editorial title is insufficient.

Live review considers up to eight pending intentions and a complete character passage of at most 4,000 characters. An explicit `connect:` prompt selects only the named intention. The first request receives numbered earlier citations and any witnessed decisions, with no private scene IDs. For short passages it must quote the present text exactly. In longer passages it selects from up to 48 numbered excerpts. The reader copies the selected words directly. A second request checks the proposed relationship against the selected evidence and the entire current passage. A broken promise additionally requires a missed deadline, refusal or admission.

Both requests share the existing spending authorization. On first arrival a review uses the existing discovery opportunity. A saved suggestion is valid for that arrival and the original actor. Another turn can leave the intention pending for a different scene. Only selecting the comparison closes it. A direct, explicitly requested comparison records the result on its own turn, so an earlier fork cannot inherit it.

Use `--connection-local <model>` to score a small independent set of positive and negative examples with a locally installed model. Use `--connection-editions-local <model>` to play current character routes and report accepted interpretations and abstentions. The second check measures behavior on actual text and has no editorial answer key. Neither check publishes a book or uses a hosted provider.

## Authoring and verification

Studio compilation, edition upgrades and [reanalysis](reanalysis.md) write a private `authoring/semantics.json` report. The [index](../src/Numa.BookProcessing/Analysis/SemanticIndex.cs) is an editorial aid. Each reference has a scene, chapter, relation kind, UTF-16 position, length and SHA-256 of the UTF-8 excerpt. A non-null `choiceIndex` uses that zero-based action's outcome. Other locators refer to the scene passage. The report retains up to 4,096 references and counts omissions. Conditional action text enters a character's graph only after the character actually performs that action. A private report can never supply model context.

Use a new report filename to inspect any existing package offline, including an older edition without the index.

```powershell
dotnet run -c Release --project src/Numa.Author -- review-graph ../NumaData/books/gold-rush/2.5.6 ../NumaData/local/playtests/graph-example.json
```

[SemanticGraphChecks](../tests/Numa.Checks/BookProcessing/Analysis/SemanticGraphChecks.cs) exercise a synthetic lexicon, hidden information, direct routes, conflicting accounts and correction, unplayed choices, earlier branches and language boundaries. The [goal evaluation](agency-evaluation.md) uses the same ordinary typed input. Static citations, projected link instances and completed reader goals are different measures.
