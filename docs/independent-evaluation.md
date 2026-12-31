# Independent literary evaluation

This suite measures three different things. The survey inspects the actual imported source and initial automatic routes. A local study asks two readers to classify a bounded selection of connections independently. A score compares the completed work with a separate answer file. The specialist and full import tests exercise additional stages. These results cannot be combined into an estimate of human literary ability.

## Reproduce a run

Build the solution with the .NET 11 SDK. Run the following from the Numa workspace. The default executable is the standard Debug build. The optional `-ChecksAssembly` selects an existing build.

```powershell
pwsh -File scripts/Test-LiteraryEvaluation.ps1 -Stage Survey
pwsh -File scripts/Test-LiteraryEvaluation.ps1 -Stage Local -Writer mistral -Reviewer qwen35-9b
pwsh -File scripts/Test-LiteraryEvaluation.ps1 -Stage Score
```

Local generation requires two different installed model digests. Start the [local llama.cpp router](model-manager.md) before running the local stage. There is no hosted fallback. Run scoring separately, after the reports have been recorded. Scoring processes saved version 3 reports, including offline baselines and different model pairs, as independent evaluations. Do not pool repeated scores for the same story. A model run with existing matching responses can show zero new requests. The report retains the reviewer identities and number of checkpoint hits. Evaluation outputs and model checkpoints are private. The models never receive the expected labels or earlier scores.

The external directory defaults to `NumaData/local/independent-literature` and follows the configured data root. A different external directory can be passed with `-Directory`. Its layout is as follows.

| Path | Contents |
| --- | --- |
| `stories/*.md` | Development manuscripts |
| `keys/*.json` | One reviewed answer file per manuscript, with the same base name |
| `novels.txt` | One relative or absolute public manuscript path per line. Generation only |
| `holdout/*.md` and `holdout-keys/*.json` | Independent release material excluded from every ordinary run |
| `results/<source hash>` | Checkpoints by model identity, survey reports and separately scored results |

For a release, freeze the code and keys before adding `-Holdout` to the Local and Score invocations. Retire a used holdout from future tuning comparisons. The supplied development stories are *Ten Inches of Water* and *Inventory of a Sound*. The reserved story was evaluated once after code freeze. It remains excluded from the ordinary commands and should be replaced before another unseen evaluation. The four available founding manuscripts were used in place. Additional inputs use [Alice’s Adventures in Wonderland](https://www.gutenberg.org/ebooks/11) and [Constance Garnett’s translation of Crime and Punishment](https://www.gutenberg.org/ebooks/2554). Original downloads remain under the external novels directory. The import copies remove the catalogue and licence wrappers, promote chapter headings and retain the epilogue.

## Construct an independent key

Write the labels before looking at predictions. Use an object with `version` 1, the original manuscript's SHA-256 as `sourceHash`, and three arrays. Each entry has a Boolean `supported` field. Include positive and negative controls. The scorer rejects repeated labels, different sources, invalid ordering and non-unique fragments.

* `cast` contains `name`.
* `relationships` contains `from` and `to` for direct, directed exchanges. A nomination in the co-mention index is insufficient.
* `connections` contains `earlier`, `later`, `category` and optionally a private `reason`. Use short verbatim anchors that each identify one paragraph. Earlier and later denote manuscript order. The categories are retrieval, chronology (a later passage revisits an earlier event), causality, belief (a mistaken belief), ambiguity and consequence.

Scoring uses frozen excerpts and results. Top-four retrieval requires that the returned excerpt contain the label. An unreviewed pair, a failed analysis or a dispute cannot earn a correct negative. Precision and false positive rates use measured cases, with null for an empty denominator. End-to-end recall includes missed positive examples. The positive labels are a finite sample. An unlabelled output is outside the calculation. A reversed interaction does not satisfy the requested one.

A consequence requires a live paired probe of an earlier action, its control, and a later exclusive action restored from saved state. A causal opinion alone does not count. A probe that stops early cannot prove the absence of a particular payoff. The opening benchmark plays up to eight sampled routes and the survey separately probes up to 24 authored character scenes. Both can miss decisions. Eligible actions depend on the exact reading.

## Additional comparisons

Use `--verify-reference <deployment> <master>` for a read-only comparison of one current public deployment with its PostgreSQL reading digest, source manifest, manuscript hash and complete-text passages. Use `--benchmark-trial <reference deployment> <other deployment or source> <external output>` for a counts-only comparison without publication. Never submit the reference manuscript to generation.

For a deeper local comparison on a development story, run the established editorial trial and the extended adaptation trial with the same model digests and cache. The second command reuses validated results and adds the independent connection study, benchmark repairs, directed review, specialist readings and replay of the original choices. It writes `reviewed.json` beside `result.json`. Both build a temporary playable edition, run the playtester and discard the temporary package. Neither invokes artwork, publication, a production account or the complete world-preparation job.

```powershell
$checks = 'tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll'
$root = '../NumaData/local/independent-literature'
dotnet $checks --editorial-trial "$root/stories/porcelain.md" qwen35-9b "$root/adaptation" --critic phi4-mini
dotnet $checks --editorial-adaptation "$root/stories/porcelain.md" qwen35-9b phi4-mini "$root/adaptation"
```

For the whole-book and specialist model comparison see [the editorial trial](editorial-trial.md). For deterministic verification, use the following group command. It builds once, runs each group independently and clears isolated output. A no-argument isolated run exercises the general suite as well.

```powershell
pwsh -File scripts/Test-Isolated.ps1 -Offline -CheckGroup '--whole-book,--edition-benchmark,--book-context,--current-edition,--import-media,--literary-import,--adaptive-editorial,--literary-specialists,--editorial-direction,--outlook,--import-rehearsal,--studio-review,--reading-recovery'
```

The general and targeted checks use provider doubles for malformed responses, accounting, recovery and authoring. A double verifies orchestration and deterministic play. It cannot establish the interpretive ability of an installed model.
