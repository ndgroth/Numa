# Reviewing consequences in Book Studio

Open an editable manuscript, choose **Narrative intelligence** and select **Explore consequences**. The map opens in a separate tab so the draft editor keeps unsaved changes. It uses the compiled build that matches the draft revision. Reopen the current draft if another editor has rebuilt it.

## Reading the evidence

Expand **Evidence across ten dimensions** in the permissions editor. Each percentage is a count of relevant sites that have an authored signal. A missing denominator appears as **Not applicable**. These measures describe coverage. A low score can be appropriate for a quiet scene or a deliberately minor role.

| Dimension | What the compiler checks |
|---|---|
| Story | Decision scenes with at least two authored choices |
| Character | Encounters, interior moments and viewpoint traits |
| Relationship | Encounters where a decision changes a relationship or establishes an emotional response |
| Knowledge | Witnessed accounts, known facts and conditions on what a role knows or believes |
| Physical | Handovers, custody checks, object locations and changing quantities |
| Chronological | The time consumed by choices, timing rules and triggered events |
| Emotional | Interior consequences, directed psychology and emotional reactions |
| Narrative | Manuscript arcs with a later beat, plus explicit setups with a resolution, abandonment or ending in a later chapter of the same role and history |
| Causal | Decision scenes linked by a structured condition, event, claim, narrative return or approved reference to a later chapter |
| Literary voice | An edition voice profile, attributed speech or explicit literary direction |

Use the **Evidence dimension**, **Role depth** and search controls to narrow the results. The role categories use the same chapter, scene and decision counts as the reader. A role with at most one playable scene is a cameo. A principal spans at least five chapters and five decisions, or eight scenes and eight decisions. Other roles are supporting. The categories describe the extent of the route. They do not measure a character’s importance to the story.

**Routes to review** presents an example for a role and dimension alongside the role’s coverage percentage. The editor avoids asking a cameo to support a major branch. **Connections** shows the earlier decision, its authored outcome, a later quotation when one can be located, and why the compiler linked the two. A link can follow a shared condition, an item, a belief, an event, a story thread, an explicit author reference or a recurring encounter. A score of 100 identifies a link already approved by the author. Other scores are rule-based evidence weights. They are not calibrated probabilities.

The map separates **manuscript arcs** from **explicit setups**. An arc contributes once if a different, later beat occurs in a later chapter of the same role, history and profile. Alternate scenes for one beat do not establish progression. Private and narrator-only arcs contribute to these aggregate counts. Their text stays out of the map and its proposals. Arc progression alone makes no claim that a reader could reach a particular outcome.

The **causal** count includes a later condition even when its wording shares no words with the earlier choice. The map also reports how many of those decision scenes have a unique quotation directly supporting a structured link. A suggested sentence inferred from similar vocabulary can still be reviewed. It contributes no direct citation until approved. For example, a distant door might unlock only after the reader collected a key, while the passage itself never mentions the key. Studio can rehearse the newly available action. A missing quotation leaves the link advisory. Simple navigation and speculative reunions cannot raise this measure.

The map uses the same viewpoint identity and history on both sides. It does not disclose the private state of a different reader. The compiler holds the index in memory with the validated edition. Only aggregate coverage and proposal counts enter the ordinary authoring report. The editable source and approved dependency quotes remain in the draft.

## Rehearse a connection

Expand a connection and select **Rehearse both paths**. Studio looks for a legal way to reach the original decision, then tries the selected action and an alternative from the same starting state. Both paths go through ordinary Studio preview navigation. No model is asked to invent a bridge. Open **Playthrough steps** to distinguish menu choices, typed labels, paragraph choices, viewpoint selections and navigation. The first different turn is marked on each path.

For example, one path can lower a gate and another leave it up. Both may then take the same towpath. If the later opening describes a closed gate on one path and an open gate on the other, the comparison verifies the difference. If the two trips also required different later actions, the original choice may be only one of several explanations.

| Finding | How to interpret it |
|---|---|
| Verified | Both paths reached the same site with the same intervening actions and a different delivered opening or applicable later command |
| Probable | A structured authoring rule links the sites, or the paths differ in more than the original decision |
| Inferred | The connection warrants a closer reading, for instance a shared subject or a later encounter |
| Contradictory | A delivered quotation conflicts with a fact available to this viewpoint. Check for intentional disagreement or unreliable testimony |
| Intentionally unresolved | The rehearsal actually performed the authored abandonment and found its recorded result |
| Unreachable | No authored movement path from the tested starting point reaches the site. This verdict is withheld when an open-ended movement rule might supply one |
| Needs review | A citation is missing, no usable comparison was found, or both journeys delivered the same observable result |
| Untested | The bounded search did not establish reachability |

**Impact at the decision** summarizes changes on the confirmed turn and the chapters worth checking. These downstream references are planning evidence. They do not certify a later visit. The display shows a bounded excerpt from a reached opening. It does not include unfinished role text, hidden conditions or model prompts.

### Approving a link

Under **Passage dependencies** in the original editor, compare the excerpts and run the rehearsal if needed. Tick **Approve this connection** only for the links you want. Choose **Save permissions and validate** to rebuild the draft. The reviewer resolves the selected keys against the current revision, checks the references again and leaves unchecked proposals out. Publication remains a separate operation. Rehearsal by itself makes no edits.

The map holds up to 4,096 connections across all dimensions. It adds decision dependencies first and fills remaining space with direct route links, interleaving viewpoints. The source lookup retains up to 128 candidates per relation and tests up to 16 qualifying sources per target key, with a total probe budget of 160,000. Sentence discovery examines up to 256 sentences of passages no longer than 128 KiB. An absent connection may fall outside these limits.

Review examples have an independent limit of 256. The editor offers up to 128 suggestions at once, subject to the edition’s remaining capacity for 256 approved dependencies. The map explains which limit was reached. The command-line truncation flag refers to the connection search and map. A shorter list of examples or suggestions leaves the graph’s coverage intact.

Each rehearsal can try the regular opening and up to four matching scenarios. Search is bounded to 256 attempted moves, 96 steps per path, 32 queued states, eight candidates per expansion and four alternative decisions. The search tries to advance toward the target before spending attempts on alternatives at the same fork. The first 96 attempts are available for reaching the decision. If no starting route is confirmed in time, both step counts are zero and the result is **Untested**. A path does not repeat the same authored action in the same scene during the search. Up to 800 characters of an opening are displayed. The comparison uses the full isolated openings.

## Offline verification

From the solution root, use a standard Debug build with .NET 11.

```powershell
dotnet build Numa.slnx -warnaserror
$checks = "tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll"
dotnet $checks --literary-atlas
dotnet $checks --reading-evolution
dotnet $checks --studio-conversations
dotnet $checks --policy-display
```

The atlas command reads the current Nika publication folder. It prints aggregate dimensions and rehearses selected links. The independent reading checks cover a physical change, explicit abandonment, an unreachable route, selective approval and a condition without a quotation in a 322-scene edition. The Studio checks use disposable projects. The browser check requires local Python and Playwright with Chromium.

## Literary lab

The lab exercises the actual personal reader against independent English and French fixtures. It uses a scripted local provider and an in-memory reading store. It checks clock progression, persistent consequences, choice eligibility, private information, model authorization, exact retries, stale submissions, reloads and deletion. The profiles are direct, cautious, reversing, custom, quiet and exploratory. Custom journeys submit visible labels through the custom-action path. This tests matching and persistence without claiming coverage of arbitrary model interpretation.

Normal runs also exercise one to 64 paired sessions with the shared reader’s submission, private observations and story clock. The lab tests reproducible behavior. Use the service load trial for concurrency and a separate model trial for hardware throughput.

```powershell
dotnet $checks --literary-lab
dotnet $checks --literary-lab --readers 24 --turns 30 --seed 41 --budget 240 --faults mixed
dotnet $checks --literary-lab --readers 8 --turns 10 --budget 0
dotnet $checks --literary-lab --self-check
```

| Option | Default | Range or meaning |
|---|---|---|
| `--readers` | 12 | 1–1,000 independent personal readers |
| `--turns` | 12 | 2–500 turns per journey, up to 8,000 solo turns overall |
| `--seed` | 173 | An integer from 0 to 2,147,483,647 |
| `--budget` | 512 | 0–32,768 simulated provider calls. Zero uses authored reading |
| `--faults` | mixed | `none`, `timeout`, `invalid` or `mixed`. Mixed also tests a rejected review |
| `--case` | all | Run one numbered reader from 1 to 1,000 in place of `--readers`. Shared sessions are skipped |
| `--trace` | generated | Supply two characters per action with `--case`, up to the configured journey length |

There is a three-minute cancellation budget. On a failed solo invariant the lab tries up to 32 shorter sequences, retaining only reductions that reproduce the same check. Diagnostic retries stay within the remaining simulated budget. The emitted replay arguments identify the case, original journey length, remaining budget, seed and reduced trace. They contain no reader text. The result is a bounded reduction and may still include redundant steps.

Each trace action starts with `C` for close, `O` for open or `P` for pause. Lowercase uses the typed label. The second character selects the scripted outcome with `n` for normal, `t` for timeout, `i` for invalid shape or `r` for reviewer rejection. The self-check deliberately assumes that a later opening cannot reverse a closure. It verifies that the five-step example reduces to `CnOn` and that the test readings are removed. A normal replay of that sequence should succeed.

```powershell
dotnet $checks --literary-lab --case 1 --turns 5 --budget 0 --trace CnOn
```

The lab prints its results to the console. Reported save bytes are sampled JSON sizes. No real model, payment, live database, persistent reading or report directory is required.
