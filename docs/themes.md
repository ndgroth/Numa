# Themes and relationships

Open **Book Review → Themes and relationships** in Studio. The page works with a private project and with a published title that includes its matching editorial records. Publication and editorial review remain separate operations.

Use the [literary chapter map](literary-map.md) to follow a recurring detail across viewpoints. Compare [literary treatments](literary-treatments.md) for a presentation change or author [private decisions and independent responses](private-decisions.md) for a change that affects play.

In **Chapter coverage**, compare [changing expectations](changing-expectations.md) after omitting a decision. For an observer who can change their mind about the viewpoint, see [What another character expects](npc-expectations.md).

Use **Concealed motives** to compare [a private purpose and a public action](private-purpose.md) on two histories. To change an independent character's approach after a visible challenge, see [Concealed motives and adaptive responses](concealed-motives.md).

Under **Audience coverage**, review [watching and listening](social-perception.md), [delivery of speech](hearing-actions.md) and [audience-dependent decisions](audience-behaviour.md). The chapter comparison distinguishes the cited interpretation, the published participant settings, the actual replay and any private listener trial.

Use **Selective attention** to compare [the personal meaning of a detail](selective-attention.md) before and after an earlier choice. See [What draws another character’s attention](character-attention.md) for a separate character's decisions.

Under **Routine and self-perception**, compare [changing personal interpretations](routine-reflections.md) across two restored histories. Test a separate character's [practised methods and coping strategies](character-adaptation.md) in the reviewed response editor.

Use **Chapter coverage → Spoken demands** to [rehearse a listener’s reply](#rehearsing-a-spoken-demand). To author a playable exchange, open [Replies to free-form speech](exchange-appraisal.md) in the scene editor.

See [Motives and power](motive-development.md), [Narrative returns and chapter review](narrative-returns.md) and [Optional semantic retrieval](theme-retrieval.md) for the later format 49 authoring and evaluation tools.

## From a character profile to an observed reply

1. Import a project with a cast register. The `psychology` object in `behaviourProfile` or `behaviorProfile` may contain short fields and one level of directed entries such as attitudes toward individual cast members. Studio keeps up to 64 notes of 4,096 characters per person. The names of these fields belong to the author. Private assessments stay out of reader prompts.
2. Select a character to inspect their profile. The matrix shows the longest matching sequence of periods, preferring the selected character as actor. The records below it cover both directions and can be filtered by text and cited chapter. The table shows up to 16 periods and 32 traits at a time. A rating of **Unknown** keeps uncertainty distinct from **None shown** and **Inapplicable**.
3. Check evidence before interpreting a change. A numbered manuscript anchor can establish a chapter even if the link displays its title. A scope like `Ch. 2 and 5–7` excludes chapters 3 and 4. A period controls when a trait can be used. Citations show which chapters support it. An overlapping period or conflicting register entry cannot supply an automatic match.
4. **Test choices** opens the existing comparison on a matching route. Studio checks role identity by chapter. Being present together is a lead. The reader may still lack an opportunity to act. A missing comparison can mean the search reached its limit.
5. On a working draft use **Review story responses** to write an observable consequence of a witnessed choice. For a response specific to an audience, select an additional witness at the triggering choice. The actor must be able to see that witness and both must see the choice. Someone arriving later cannot supply the observation. Use an ordinary competing response for other circumstances. See [Character responses](character-responses.md).
6. Rebuild and compare the paths. The saved playtest probes up to 16 compiled rules from real openings, up to two visits each, and 16 intervening steps per follow-up. It checks the responding actor, original revision, saved words and reload. An offered action counts as played only when the engine actually applies it. Unsampled rules stay untested. The dashboard uses the matching build and playtest digests.

### Compare two traits

Choose any two dimensions in the imported profiles, then select **Compare ratings**. The cells count relationship periods for which the author supplied both assessments. Selecting a cell opens the evidence and any matching encounters. The counts exclude self-assessments, unresolved counterparts, conflicting values and periods without a chapter citation. A person may have multiple periods. The scale comes from the author, and each trait keeps its own meaning. A person can be deliberately cruel while showing no pleasure in suffering.

### Later recollections in format 47

Under **Review story responses**, choose **Let this reply return in a later decision**. Select a subsequent chapter on the same character route. Supply the exact cue, a short choice label, a private outcome without dialogue, and zero to sixty story minutes. Studio binds the selected order to the final scene. A recall cannot expose a private editorial explanation. Write only details the character could know at that time.

When the cue recurs, the engine verifies the earlier witnessed choice, the actual winning reply and its words, expiry, any correction and the current passage. Only a matching reading within the last 4,096 decisions can earn the choice. The response can matter when the other person is absent. Taking the choice records a personal memory and consumes the offer. The journal links back to the exact response. The reader retains the authored wording and rechecks typed and suggested choices through the same engine.

### Rehearsing a proposal on a published book

Development Studio can read an author-owned `Numa:Studio:ResponseRehearsal` file for the configured playtest book. Relative paths start at the Studio content root. Its private version 1 contract binds the book ID, edition and manuscript SHA-256. It accepts up to 48 proposals and 256 cited article appearances within 256 KiB. No path is taken from a request or a book. Production ignores the setting.

Open **Rehearse a later choice**. Each proposal identifies one pair of characters, a rated trait, an exact earlier choice and observed action, an observable reply, a later cue, an optional personal decision and an alternative explanation. The trial starts from the published opening. It may try an earlier action that earns a missing prerequisite. It checks the response and another path through the same encounter, verifies whether the new label appears and tries it once, then restores the result. The preview shares the current book’s validated data and uses a temporary response index. It cannot grant approval, write a reading or publish a book. Add approved wording through ordinary response review in an editable draft.

**Wardrobe evidence** groups repeated appearances by article and validates their citations, materials, dimensions and finishes. A stored, heard, removed or remembered object does not establish present wear. Edit physical constraints separately when the source establishes them.

## Reading a theme

For a complete import, select one or more additional disciplines in Edition settings. They are off by default. Each discipline can compare up to three pairs across the manuscript. Cited observations can nominate unfamiliar vocabulary. The search terms only select passages. The first reader offers an alternative explanation. The second receives the same question and passages without the first reader’s conclusions. A lack of evidence, unavailable model or unresolved disagreement supplies no playable rule. All ten disciplines together permit up to 30 comparisons, normally up to 60 initial proposal and review calls, with bounded supplemental work and retries. The existing model budget still applies. [Import review](import-quality.md) describes the separate general specialists.

In **Editorial review**, inspect evidence and counterevidence. Compare the private interpretation against what the viewpoint could perceive and check the history where the earlier decision was skipped. For example, an order and an adverse outcome can demonstrate authority and harm. Evidence of enjoyment is a separate question. A repeated material may indicate a practical uniform, a personal memory or a preference. An object's significance to one observer cannot establish the wearer's motive.

### Testing contrary explanations

The private specialist review asks a question about a particular person. For example, did the person who caused distress enjoy it? Direct pleasure can support that reading. A stated practical aim together with a denial of enjoyment can weigh against it. A smile as a parcel arrives can leave the question open. A different actor's feelings cannot settle it.

The **Question tested**, **First assessment** and **Independent assessment** fields show what each reader inferred and the exact words they chose from both passages. A decisive assessment requires the same named subject in both cited passages and agreement on the answer. A dispute, a shared judgement of insufficient evidence and an unrelated comparison remain distinguishable. Even agreement on an interpretation supplies no consent or permission to act.

The readers distinguish direct statements, implications from contrasting circumstances, later corrections and unresolved evidence. For instance, a change in behaviour after a practical incentive disappears can challenge an instrumental explanation. When an intervening or subsequent encounter concerns the same person, Studio can include it as a third, linked source. Both readers use it to test the account of the original two encounters. A later revelation cannot give a character earlier knowledge. A difference in the readers’ grounds stays visible even when their answers agree.

Run `dotnet run --project tests/Numa.Checks -- --theme-evidence $writer $reviewer` with two distinct chat aliases registered with the [Numa Model Manager](model-manager.md), such as `qwen35-9b` and `phi4-mini`. Append discipline IDs to narrow the trial, for example `cruelty dominance boundaries`. The external file `tests/Numa.Checks/Fixtures/specialist-readers/theme-contrasts.json` in the Numa data folder contains 30 synthetic pairs. The proposed reference answers are engineering test cases and have no author approval. Each question has a supporting case, an explicit counterexample and an unresolved case. Rows contain the discipline, expected direction, subject and two passages. The models receive the passages and the discipline alone.

Count correct answers on clear cases separately from deliberate abstention on unresolved cases. A missing, disputed or withheld result earns no credit for abstention. Each triplet shares its opening. The report separately counts how often both citations come from the changed second passage. Check the individual votes for attribution errors, false positive claims and mistaken reversals. These are development cases used to refine the questions. Their scores cannot establish accuracy on a novel, or whether the proposed alternative is persuasive.

#### Local development trial on 26 December 2026

In a historical trial, `qwen3.5:9b` proposed answers and `phi4-mini:latest` reviewed them. An early prompt asked whether the evidence supported a claim. Both models sometimes chose support while correctly quoting a denial. The revised prompt asks the question directly and gives the models separate answers for yes, no and unknown. Both runs used the same 30 examples. An earlier format experiment yielded no usable proposals and prompted a simpler response contract.

| Measure | Initial question | Direct question |
|---|---:|---:|
| Correct on affirmative cases | 7/10 | 9/10 |
| Correct on explicit counterexamples | 2/10 | 9/10 |
| Both readers left an unresolved case open | 3/10 | 9/10 |
| Unsupported affirmative results | 4 | 0 |

In the first direct-question run the models agreed on 18 decisive results, all matching the proposed reference. They disputed the two clear symbolism cases and the ambiguous effect of footwear on gait. Both selected cues specific to the changed passage in 24 of 30 cases.

The next version constrained the local decoder to exact candidate excerpts and repeated name spellings where available. It answered all 20 clear examples correctly but inferred a physical restriction in one uncertain example. The current movement question requires evidence separating the garment’s effect from the surroundings. The last 30-pair run returned 19 correct decisive results, 10 correctly open cases and one disagreement on a counterexample. The two readers both cited the changed passage in 26 cases. The smaller movement-only trial and complete run differed on one answer. Results can vary even with the same models.

### Independent synthetic evaluation

The external `specialist-readers/theme-blind-a.txt` and `theme-blind-b.txt` fixtures contain 500 separate examples. The proposed labels and evidence marks have no author approval. The passages are distinct from the original 30 development examples. There are 60 cases each for authority, cruelty and boundaries, 50 each for dominance, intimacy, fetishism and physical embodiment, and 40 each for vice, adaptation and symbolism.

Each row gives the discipline, expected direction, subject and two passages. Square brackets around a later cue mark the proposed distinguishing detail. The check removes these brackets and withholds the answer, expected subject, filename and case number before asking either model. Both readers see the same passage pair and question. A model receives neither the other reader’s interpretation nor its verdict.

| Command after `dotnet run --project tests/Numa.Checks --` | What it checks |
|---|---|
| `--theme-blind` | Checks the complete set for duplicate passages, named subjects, marked evidence and balanced groups. Runs all comparisons with deliberately uncertain test responses and verifies reload. Measures text-only nomination separately. |
| `--theme-blind $writer $reviewer` | Runs the first stratified sample using two distinct registered local chat models. |
| `--theme-blind $writer $reviewer 2` | Runs the second disjoint sample. Samples 1 through 20 cover the entire set, with smaller groups at the end. |
| `--theme-blind $writer $reviewer 2 boundaries` | Limits a rerun to the boundaries examples in that sample. Additional discipline IDs are optional. |

Each sample takes one example per available discipline and direction, in deterministic order by passage digest. The first 30-case sample had digest `5149142af8b61dfbf1277b64c6351d1d5dac594abd7304baec2795d9a978e296`. The offline check verified all 500 pairs.

On 26 December 2026, `qwen3.5:9b` proposed readings for the first sample and `phi4-mini:latest` reviewed them independently. The 30 selected pairs were supplied directly to isolate interpretation from retrieval. One proposal failed the evidence check and seven comparisons remained disputed. The models agreed correctly on nine of ten affirmative cases, six of ten counterexamples and seven of ten open cases. All 15 decisive answers matched the proposed direction and subject. Both citations contained the entire marked later cue in 12 of 30 cases. Ten of those 12 also had the expected answer. A different valid cue may exist, so inspect the reasons and passages before treating a missed reference as an error. This sample leaves 470 pairs without model scores.

The second 30-case sample produced 17 correct decisive readings on 20 clear cases and six correct open readings on ten ambiguous cases. Four were disputed. Both readers initially treated an unanswered request as evidence against agreement. The revised boundaries review asks for the person's actual response and treats inability to contact them as unknown. In a targeted check of the first three boundary samples, seven of nine matched the proposed labels and two were disputed, including the earlier error. No assessment can set consent in the engine. With this additional testing, 63 distinct pairs have had model runs and 437 have offline checks only. Keep future blind samples separate from material used for development.

Three further disjoint samples (8, 9 and 10) were tested in the [retrieval evaluation](theme-retrieval.md). Including those runs, 153 of the original 500 pairs have been interpreted by two local models. The additional 1,500 pairs have retrieval and structural tests.

#### Passage discovery

The same examples later served to develop and measure retrieval. Without literary observations, the initial search found the labelled discipline in 120 of 500 cases. Using distinctive terms from the existing question when a discipline had no leads added 80 cases. The revised search found 200 of 500. Both whole-book scans already had leads for every discipline, so this extra search contributed none of the 30 pairs in either scan.

Each case has only one reference discipline. The remaining 4,500 possible assignments produced 255 other nominations, including 114 from the extra search. Those assignments have no reference labels. More than one question can be relevant. Of 300 missed reference assignments, two lacked a recognised recurring name and 122 attracted nominations only for other disciplines. A returning name by itself says little about what changed. A complete import can also use its earlier literary observations, which the text-only check deliberately omits.

## Chapter coverage and replay

Open **Chapter coverage** on a matching build to find gaps by chapter. Counts exclude the source narrator, viewpoint picker and endings. A scene choice excludes navigation, generic memory controls and incidental actions. Each count refers to a particular scene and viewpoint. One person can have several viewpoint roles. Setting a prerequisite only shows that some rule or action refers to that fact.

Select a chapter to compare up to eight decisions. Each trace starts from an actual opening. The comparison uses a continuation as a control when one exists. Otherwise it compares two available decisions. A verified later action must survive a reload, resolve by its label and fail on the other path. The shared walk has a sixteen-step horizon. A limited or separated comparison leaves the later effect unknown. Separate indicators show differences in visible knowledge, possessions, social behaviour or endings after reload.

The offline `--theme-coverage` check extends the same comparison to at most 256 routes, 4,096 visits and 1,024 pairs. It follows one onward path per route and samples at most four pairs per scene. A hidden completion marker in an older book can have the same wording as a choice. When the general disclosure check rejects such a label, the evaluator requires the engine to offer that exact suggestion. It never gives that wording to a provider. The walk evaluates playable consequences of all kinds. It cannot infer an adult theme from a branch count.

The private rehearsal input can include up to 256 `comparisons`. Each has a title, question, proposed interpretation, alternative and two sites named `first` and `second`. Each site binds a scene ID, exact quote and action ID to the matching edition. **Read two decisions together** checks the two paths independently, including any earlier choice needed to make an action available. A replay verifies the words and choice, leaving the proposed interpretation open for an editor.

### Conversations over time

Open [Conversations over time](conversation-periods.md) to test a listener's response across a period. The comparison follows the earlier request, an apology and the path that skipped it. It reports separately which later visits were reached and where the listener spoke first. The private form can try different wording against the same contacts. It creates no permanent reading or editorial approval.

### Rehearsing a spoken demand

When a linked chapter reading includes an exchange proposal, select its chapter under **Spoken demands**. Open **Review the request and its possible consequences**. Compare the exact cue, proposed interpretation and competing explanation before reading the reply.

Open **Try different words on this visit** to submit an instruction or the words of a direct demand. When the proposal includes mood variations you can test those too. The form posts the line to Studio and starts from a fresh visit. The audience and the listener’s knowledge stay fixed. A different listener or a line outside the proposed exchange produces no verified response. A changed publication requires reopening the chapter. The trial uses no writing service and changes neither the proposal nor a reader save.

For a cited earlier restriction, **Separate physical limits** lists checks on restored visits. The earlier restriction counts only in the full chapters between its onset and release. A separate limit starts at the specified chapter, with evidence available by then. The review omits visits it cannot verify. An absent entry supplies no evidence of ability or agreement.

Studio looks for a reachable visit on the cited viewpoint’s route and tries the reported demand there. It restores the same opening refusal separately for insistence, apology, retraction and clarification. The four results are alternatives. A successful comparison verifies delivery and the response on each path. It records no agreement or physical act. If Studio cannot verify the complete comparison, leave the outcome open.

- **Address and disclosure** distinguishes the evidence for private recognition from the later point when the other person is told. Check the address against who could hear it at this encounter.
- **Feasibility of the claimed act** separates a blocked means from what the listener knows. Compare the hypothetical moods and the reply in company. Where a disclosure is supplied, Studio also tests what changes if the listener actually hears it. An unconfirmed result leaves the question open.
- **Later possibility** can include evidence for a destination, a proposed attempt, a delayed summons and a way to resist. These are editorial possibilities. Check the [route and timing requirements](demand-replies.md#what-can-happen-later) before approving anything for play.

The comparison leaves the edition and saved readings unchanged. To make a response available in a new [format 57 edition](story-format.md#format-57), review the listener, wording, gesture and any linked choices in **Edit scene**. The private interpretation stays in the authoring project.

## Scene direction

Use **Edit scene → Scene direction** to cite source evidence and a visible cue. Select as many techniques as needed. The twelve fields cover tradition, phase, distance, psychology, pace, sensory emphasis, material emphasis, intensity, dialogue, subtext, detail and consequence. The optional private notes cover motives, ambivalence, people present, earlier experience, limits and competing explanations. Only the controlled techniques can inform generation. They cannot establish an intention, agreement, emotion or event.

A matching cue must be visible now. A branch, interrupted source passage, missing cue or different viewpoint cannot import a brief. A compressed pace preserves the length needed to convey the outcome. **Authored only** prevents generated narrative additions at this scene. The engine can still resolve reader input to existing actions. Ordinary authorship and review rules apply before publication.

## Reader and authoring controls

- [Participation and boundaries](participation-rules.md) covers a specific two-person decision and later consequences. In **Edit scene**, expand **Participation and boundaries** under a choice. Select a source, verify the existing speaker attributions and confirm each change. Historical requirements use `participationRequires` in the draft. A changed desire can lead to a clarifying question after repeated observations. It never grants permission. The personal journal can trace a withdrawal back to the exchange and forward to an earned decision.
- [Wearables](wardrobe.md) explains the physical rule and sensory evidence. Scenes with a cited physical profile expose **Wardrobe and movement** in the editor. Add or revise one article at a time. Enter an explicit zero for a known flat forefoot. Leave an unknown measure blank. Use the draft for conditional cues, named traits, alternative garments and movement requirements. Media selection can depend on the approved appearance.
- **Edit scene → Content notice** allows a public message and five independent levels from 0 to 3 for thematic intensity, language, explicit detail, violence and sexual content. Use a short, spoiler-free description. Marking an adult edition or using sexual content level 3 sets an audience minimum of 18. The personal reading, invitation, participant and group display screens ask for confirmation before displaying material for ages 18 and up. This is a self-declaration for the current view. It collects no birth date and provides no identity verification.
- **Reading appearance → Content notices** sets the pause threshold for each dimension in a personal reading. A transition can combine the prior outcome and the new opening. The pause applies to both. Readers may also hide passage art, disable read-aloud or mute scene sound for marked passages and adult editions. Changes apply at the next arrival. These explicit choices stay in the browser independently of fictional decisions.
- A short version is optional public text of up to 600 characters. It must preserve every literary and perspective cue that earns credit. Studio authors should check the wording for spoilers and ensure the same choices make sense. The reader offers it only for an intact authored scene without cuts, a conditional arrival, a viewpoint picker, generated text, a mixed outcome, page-specific choices or a conflicting disclosure. The reader can switch back without taking a turn. In brief mode passage art, read-aloud and scene audio are suppressed. Journals and shared readings retain the original text.
- Earlier packages retain their earlier format. New fields are optional and absent from older saves. Only editions using these features need the newer reader.

## Verification

Run the following groups with the existing checks executable. The audit and rehearsal take paths to the author's project and its deployment. The local trial requires two distinct registered local chat models and sends bounded excerpts to those loopback models. Its temporary review cache is removed at completion.

```powershell
pwsh -File scripts/Test-Isolated.ps1 -CheckGroup '--participation-rules,--wearables,--theme-study,--character-responses,--studio-review,--book-context,--current-edition'
node --test tests/browser/content_notices.mjs
dotnet run --project tests/Numa.Checks -- --relationship-audit $project $edition
dotnet run --project tests/Numa.Checks -- --theme-rehearsal $project $edition $proposals
dotnet run --project tests/Numa.Checks -- --theme-coverage $edition
dotnet run --project tests/Numa.Checks -- --speech-exchanges
dotnet run --project tests/Numa.Checks -- --communication
dotnet run --project tests/Numa.Checks -- --scene-direction
dotnet run --project tests/Numa.Checks -- --relationship-development
dotnet run --project tests/Numa.Checks -- --material-continuity
dotnet run --project tests/Numa.Checks -- --theme-study $manuscript
dotnet run --project tests/Numa.Checks -- --theme-trial $manuscript $writer $reviewer cruelty intimacy fetishism
```

The relationship audit rebuilds the private profile index in memory, compares it with the deployed report, and exercises up to 24 candidate scenes from real openings. It never creates a second book. The standalone theme scan checks candidate selection and evidence locations. A successful model trial measures reviewed interpretations, including ambiguous and withheld readings. It cannot certify literary accuracy.
