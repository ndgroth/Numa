# Goals, concurrent actions and choice evaluation

See [Decisions and consequences](decisions-and-consequences.md) for timed choices, task deadlines, conversation priorities and Book Studio comparisons.

## Using the new controls

In a playable character scene, open **Explore → Wait and plan**. Look for evidence in **Explore**. The Studio preview puts the evidence under **Plans and time**. The controls respect the current scene, actor, active reading and available choices.

- **Connections and evidence** shows [links between terms, people and observations](semantic-world.md), including the basis and confidence of each one.
- **What changed and why** links recent disclosed changes to the actions that caused them. A balance can show its earlier and later values when both are known. A hidden event, an actor in another viewpoint or an unexplained coincidence cannot supply an explanation.
- **From other viewpoints** is a collapsed reader-only panel. It separates another perspective's earlier observations from the current character's knowledge. It is excluded from graph and model inputs.
- **Personal intentions** can show a proposed next step when a goal is blocked. Choosing that step rechecks its eligibility. The player remains in control of each later decision.

For example, suppose the character has read instructions for charging a cell, adjusting a lens and lighting a beacon. The request “Why can’t I light the beacon?” can suggest charging the cell. Save “Light the beacon” as a goal to keep it active. If the character charges the cell, the next suggestion can change to “Adjust the lens”. The reader checks the actual history again before offering the final action.

A goal can also name an observable measure with a lower or upper limit. In a book with a tracked measure called Reserve, enter `goal: Reserve >= 4`. Other forms include `Reserve at least 4`, `Réserve au moins 4`, `Réserve au plus 6` and `Reserve <= 6`. The amount must be shown to this character and the name must be unambiguous. Reaching the threshold with current knowledge closes that goal. The engine does not presume success from a promise or private report.

[GoalPlanning](../src/Numa.Core/Actions/Planning/GoalPlanning.cs) works backwards through explicit local prerequisites, using current actions, named instructions and the acting character's prior offers. It checks possible steps forward through the engine in a private copy. It can consider up to five steps, 48 simulated transitions, 64 familiar choices, and the last 128 turns for recent evidence. The first supported label is the only one it offers. The search stays in the current scene and is skipped for journals beyond 4,096 turns. A route is a proposal. Another character or a change in conditions can invalidate it.

## Doing two things at once

In a suitable scene, “I leave the room quietly, taking the letter without attracting attention” can take a reachable letter and leave in one turn. “Je sors en prenant la lettre” uses the same item and movement checks. A compatible glance, observation or carried item can also accompany a move. An ordered sequence with “then” still asks for a decision between steps.

[JointIntention](../src/Numa.Core/Actions/Intentions/JointIntention.cs) requires a unique eligible movement within the same viewpoint. It rechecks available grips, reachability, custody, restrictions and the departure with the additional item. A silence requirement needs support from the choice. A request to stay unnoticed cannot override an observer. The companion must be available at the origin and use no extra story time. Unsupported combinations, transfers and conflicting actions can be refused, with no partial pickup or departure. A failed request grants no facts or possessions.

## Understanding the reports

The [input review](../src/Numa.Application/Diagnostics/RequestReview.cs) counts recurring problems in the local live playtest report under `inputReview`. The same finite operation and outcome labels are emitted as `numa.reader.intents`. They contain no requests, user identifiers, manuscript excerpts or model replies. The categories suggest whether an editor should investigate a missing term, a rule, an action, a visible passage boundary or an access check. A high count is a reason to review examples. It does not justify adding an unverified capability.

[DecisionAnalysis](../src/Numa.Core/Reading/DecisionAnalysis.cs) privately compares a consequential prepared choice with up to three other eligible choices before returning the selected outcome. It projects pending events up to fifteen minutes beyond the later candidate. The selected action runs once. Alternative simulations use no generation requests, perform no save and cannot overrule the choice. Only aggregate comparisons enter the journal. Marker decisions, detached branches, unsupported or incidental alternatives, single-option steps and journals beyond 4,096 turns are outside this comparison.

The playtest reports also compare the two paths after 5, 20 and 100 turns. [ChoiceImpact](../src/Numa.BookProcessing/Playtesting/Routes/ChoiceImpact.cs) counts at most one aligned comparison at each horizon. A different legal option takes precedence over a different visible consequence. Other differences can be latent state, presentation or timing. Unreached and unaligned checks stay separate. A later matching state can identify reconvergence. A difference between two endings is reported separately. See [branch alignment](agency-evaluation.md#comparing-branches) for the sampling window.

## Long autonomous trials

[VoyageTrial](../tests/Numa.Checks/Playtests/Scenarios/VoyageTrial.cs) runs an original synthetic river-relief campaign in English and French. Each reading covers 104 shifts and one final decision. The model sees the current objective, scene, known quantities and the actual menu. It chooses one displayed position. The engine applies that choice and preserves its consequences. There are changes in priorities, supply losses, different costs, closures, three deadlines and three possible endings. The test restores the journal after each thirteen shifts. All passages are prepared. The [separate free-text trial](agency-evaluation.md) covers autonomous text input.

From the Numa directory after an x64 Release build, use these offline commands. The first tests the new systems with controlled fixtures. The second runs a deterministic comparison policy. The third reproduces the saved frontier choices without contacting the provider.

```powershell
$checks = "tests/Numa.Checks/bin/Release/net11.0/Numa.Checks.dll"
dotnet $checks --horizons
dotnet $checks --voyage ../NumaData/local/playtests/voyage-example --offline
dotnet $checks --voyage ../NumaData/local/playtests/2026-12-14/horizons/frontier --replay
```

The following separate command spends money on OpenRouter and requires explicit authorization for that run. Use a fresh directory. It accepts no book, custom endpoint or external text. The adapter limits the trial to the fixed reasoning model, at most 230 calls and a maximum total budget of US$0.79. It checks the remaining allowance before dispatch. It stops if usage cannot be verified. An invalid reply cannot advance the story.

```powershell
dotnet $checks --voyage ../NumaData/local/playtests/authorized-voyage --openrouter-usd 0.79
```

On 14 December 2026 both live readings reached the intended ending with all three milestones met. GPT-6.2 Astra made 210 decisions for a reported US$0.576624. These were two language variants of a single scenario. The result measures sustained goal pursuit among available options, with no direct assessment of generated prose or general free-form understanding.
