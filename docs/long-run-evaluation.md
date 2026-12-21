# Evaluating a long reading

The principal path of `playtest` and both sides of each `stress` pair include an optional `evaluation` in the path report. Run the tests on an existing package from the Numa directory. Use fresh filenames for new runs.

```powershell
$gold = Get-ChildItem '../NumaData/books/gold-rush' -Directory |
    Where-Object { $_.Name -match '^\d+(\.\d+){1,3}$' } |
    Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1 -ExpandProperty FullName
dotnet run -c Release --project src/Numa.Author -- playtest $gold ../NumaData/local/playtests/chapters.json
dotnet run -c Release --project src/Numa.Author -- stress $gold ../NumaData/local/playtests/branches.json
dotnet run -c Release --project src/Numa.Author -- replay $gold source-stress ../NumaData/local/playtests/branches.json
```

These three commands work offline. The reports distinguish accepted turns from the number of submitted commands, which can include deliberate refusals. Each side of a stress test uses an independent copy of the same serialized opening. After each side finishes, the runner verifies that its sibling and the starting save were untouched. Replay checks the recorded actions, receipts and the long-run evaluation when present. Earlier reports retain their original replay checks.

[Branch checkpoints](agency-evaluation.md) compare consequences after 5, 20 and 100 accepted turns. The report also identifies when the readers reached the same place at different times.

## Continuity and character history

[LongRunEvaluation](../src/Numa.BookProcessing/Playtesting/LongRunEvaluation.cs) observes each accepted turn before Studio discards older displayed text. `turns`, `chapters` and `viewpoints` describe the actual coverage. A chapter count includes distinct positive chapter numbers. The `characters` section counts recorded memories, emotional encounters, changed judgments, reports, social changes, development and perspective records. A changed judgment is a replacement of a directed relationship or a different statement for the same holder and topic. A cross-chapter revisit counts a change of chapter for a viewpoint with a recorded personal history.

| Result | Interpretation |
| --- | --- |
| `conflict` | First disagreement with prior records. A missing fact transition, a lost history, an impossible source or timestamp, and a discontinuity in a development track are failures. |
| `reviewCount` | Total prompts for editorial inspection. |
| `review` | Up to 16 examples identified by kind and revision, with the earlier revision where applicable. |

The observer follows fact changes from the opening, including reversals. It checks the source, age, chain length and sharing permission of reported information against the informant's own observations. One character can believe something different from another. An exact older relationship or fixture assertion appearing again after replacement merits a look when the existing passage checker also identifies a conflicting condition. It could be a recollection. This wording check samples up to 128 cleared facts and the first 8,000 characters of an uncut destination opening. The evaluation records no quotations, subject names, hidden labels or private forecasts.

## Narrative voice

[VoiceEvaluation](../src/Numa.BookProcessing/Playtesting/VoiceEvaluation.cs) counts each accepted AI moment once in `voice.generatedMoments`. It keeps three independent comparisons.

| Report | Sample | Local reference |
| --- | --- | --- |
| `voice.comparedPassages` | Generated action prose with the exact fixed transition and arrival removed | The edition opening before the action |
| `voice.dialogue` | An attributed character reply or the attributed lines of one character in generated action prose | That speaker's own quoted lines in the same resolved opening |
| `voice.detours` | A displayed side scene or its selected outcome of 8 to 1,000 characters | The edition opening where the reader left the main route |

The dialogue and detour reports include both `generatedMoments` and `comparedPassages`. A reply without a speaker reference contributes only to the first count. A generated passage with multiple speakers can supply one comparison per eligible speaker. Reader questions, masked speakers, unattributed speech, independent chapters, recollections, unchosen side scenes and authored returns cannot supply a dialogue or detour comparison. A passage cut by an intervention supplies no reference.

Each comparison keeps its own windows by viewpoint and, for dialogue, by speaker. A window uses four to eight comparable passages and up to 1,000 characters of each sample. The observer retains up to 32 groups per comparison and 4,096 fingerprints across all three. No words or speaker identifiers are written to the report. The [local model runner](live-playtests.md) also reports separate `longRun.dialogue` and `longRun.detours` totals. Review signals from these groups carry the prefix `dialogue-` or `detour-`.

[Offline transition checks](../tests/Numa.Checks/Application/Narration/TransitionVoiceChecks.cs) interleave two speakers, a third speaker without a reference, short side scenes and exact returns. They compare the measurements with the intended quotes, reject a speech span extending into a fixed arrival and verify that replaying serialized turns gives the same report. These fixtures exercise the observer without asking a model to write a passage.

The last complete window records sentence length, clause punctuation, quoted speech and vocabulary using [the existing prose measurements](../src/Numa.Application/Generation/LiteraryReview.cs). Two consecutive windows moving in the same direction can trigger editorial review when typical sentence length more than doubles or falls below half, clause breaks differ by at least eight per hundred words, or vocabulary variety differs by 25 percentage points with comparable 256-term samples. Different amounts of dialogue can explain changes, so a gap over 25 percentage points in speech breaks the comparison. A repeated generated passage of at least 64 characters can also trigger a review after more than twelve turns.

These are editorial heuristics. A character can deliberately change register. A zero count of comparable passages means there was no evidence to evaluate generated prose. The [local model runner](live-playtests.md) records an optional `longRun` section with totals and at most eight reading examples, prioritising conflicts and signals. Automatic choices also count as turns. To instrument another runner, create one `LongRunEvaluation` per branch, call `Observe` on its opening and after each accepted turn, and call `Report` at the end.

## Coverage when an opportunity is missing

The positive probe stays visibly skipped when no matching opportunity was found. The runner can also verify the corresponding boundary in a playable character scene and submit a subsequent action where available.

| Replay ID | What it exercises |
| --- | --- |
| `unmarked-passage` | An otherwise valid choice cannot be taken as an intervention at a nonexistent marker. |
| `idle-clock` | In a book without scheduled events, one minute passes without introducing an event or changing location. |
| `missing-object` | An explicit retrieval cannot create an absent object. |

[Extended continuity checks](../tests/Numa.Checks/Core/Continuity/ExtendedContinuityChecks.cs) exercise both the positive and absent cases on synthetic editions. Two 221-turn branches test a change of trust, a later decision, the decay of a disposition, repeated practice, a delayed report and its source. Deliberately altered receipts and simulated generated passages exercise the respective diagnostics.

## Adaptive media

[Extended media checks](../tests/Numa.Checks/Media/Presentation/ExtendedMediaChecks.cs) drive the reader through 240 seeded free-form turns on three branches. The runner chooses movements, observations, waits and environmental directions from the current state. It reopens persisted readings, compares sound plans across journal forks and reads the selected clips from the bundled library. It checks storm onset, indoor attenuation, silence, recovery, score continuity and the ten-layer limit. A reset discards prior environmental observations, so a temporary description of birds falling silent cannot suppress a later clear garden. Independent actions can continue to affect the mix across a weather change when the exact prepared scene outcome appeared in the reading. A separate check starts a motor before the rain and stops it before the weather clears.

The package uses the existing test PNG in reviewed illustration and portrait slots. Each turn checks the selected filenames, permitted assets, content digests and suppression of stale images when no matching review exists. This verifies asset selection and access. Likeness, composition, voice performance and the listening experience require separate review.
