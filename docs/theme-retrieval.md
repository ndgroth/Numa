# Finding thematic evidence across genres

Studio can search for returning characters when vocabulary changes. The ordinary text search runs first. An optional local embedding model compares encounters with example passages. This supplies candidate passage pairs for private review. It cannot assign a motive, mark a relationship as consensual, grant knowledge or change a reader action.

## Configuration

Set `Numa:Studio:ThemeReference` to an absolute path to a private JSON file outside the application. Leave it unset for text search alone. Use a version 1 object with `version`, `model` and `examples`. Set `model` to an embedding alias registered with the [Numa Model Manager](model-manager.md), such as `bge-m3`. Each example contains an `area` and `passage`. Supply 20–640 distinct excerpts, at most 500 characters each, including at least two per discipline. Keep the entire file below 1 MiB. The area identifiers are `authority`, `cruelty`, `intimacy`, `dominance`, `fetishism`, `embodiment`, `vice`, `adaptation`, `symbolism` and `boundaries`.

Use independent examples of the question being relevant, including counterexamples and uncertain situations. The index receives no answer labels. A comparison can be relevant because a character rejects a role. Keep private dossiers, author instructions and future knowledge out of examples. No test corpus is automatically installed as a reference.

Select the desired theme specialists for a complete Studio import. The local search considers up to 256 pairs of adjacent or distant appearances of a recurring name, with both excerpts bound to the manuscript. Studio sends batches of up to 32 passages to the local llama.cpp router with redirects and proxies disabled. The two-minute search limit, a missing service or an unusable file leaves text search available. Personal uploads skip this feature.

The ranker subtracts the overall mean from reference and query vectors, then compares unit vectors. A topic score weights similarity to its centre at 65% and the mean of the three closest available examples at 35%. It returns up to three disciplines scoring above 0.04. This score measures resemblance and has no interpretation as a probability. Studio preserves up to two existing candidates per discipline before considering the ranked results and retains the three-pair limit. **Why these passages** identifies semantic leads in the editorial review.

The reviewers test rival motives against the text. For example, would control still be sought outside a professional duty? Does the person enjoy distress after an external goal has been secured? Is a narrator describing another person’s desire or their own wish to be wanted? The vice and adaptation reviews distinguish temptation from a choice, retrospective justification, restitution and later conduct. The prompts also address unreliable testimony, staged roles, satire and dreams. Hypothetical events remain private interpretations.

## Measurements on 26 December 2026

The external `specialist-readers` fixture folder holds 500 earlier cases and 1,500 additional cases in `theme-wide-a.txt` and `theme-wide-b.txt`. The additional set has 150 cases per discipline, equally split across affirmative, contrary and open readings. These are short constructed situations with proposed engineering labels. They include speculative, historical, dramatic and everyday situations. They are not independently approved literary judgements. The structural check verifies distinct passages even after normalising names, punctuation, accents and case.

Run `dotnet run --project tests/Numa.Checks -- --theme-ranking` to check the fixtures and basic ranking behaviour offline. Append `bge-m3 --wide` to run the local embedding evaluation. Without `--wide` the model checks only the first 500 cases. Every pair is a separate miniature manuscript with two sections. All ten disciplines compete for each candidate. The expected topic, answer and marked evidence are withheld from the embedding request. Missing source pairs count as misses.

| Evaluation | Text alone | First rank | First two | First three | Text or first three |
|---|---:|---:|---:|---:|---:|
| Earlier 500, five disjoint folds | 200 | 411 | 464 | 482 | 485 |
| Additional 1,500, references drawn only from the earlier 500 | 395 | 1,116 | 1,314 | 1,409 | 1,420 |

The model proposed 4,480 topic matches across the additional set. The expected topic ranked first in 74.4%, within the first two in 87.6% and within the first three in 93.9%. The lowest top-three coverage was intimacy at 127 of 150. Additional topics are unlabelled. These figures measure discovery on short pairs and cannot predict accuracy of motives or coverage after sampling a long novel. After correcting two duplicated names, the full run used 63 local embedding batches in 67.7 seconds and finished in 69.9 seconds.

For private evaluation, the external fixture directory includes `theme-example-index.json` with 120 topic examples, drawn from the initial 500 pairs. It contains no answer labels. To repeat a book trial use `--theme-ranked-trial $manuscript $reference $writer $reviewer $discipline` with the reference file path and one or more discipline IDs. The evaluator selects both readers' evidence once. A changed reference invalidates the previous selection in Studio. The study keeps the digest of the examples, excluding the passages themselves. Keep test examples separate from editorial calibration for production books.

## Independent readings

Three disjoint samples of 30 earlier cases were reviewed with the historical model tags `qwen3.5:9b` and `phi4-mini:latest`. To run equivalent cases on llama.cpp, use `dotnet run --project tests/Numa.Checks -- --theme-blind qwen35-9b phi4-mini 8` and repeat with 9 and 10. Each pair went directly to the interpretation stage, independent of discovery. The two passes reused local checkpoints to avoid switching models after every passage. They took 417.6 seconds combined, including 90 review requests. No cloud requests were used.

The system returned 89 reviews for 90 pairs. It correctly decided 47 of 60 clear cases and both readers correctly abstained on 22 of 30 open cases. Of 48 decisive results, 47 matched the proposed direction and subject. One unresolved case received a negative answer. Both citations contained the entire marked later detail in 38 cases, including 28 with the expected judgement. The additional 1,500 cases were scored separately for retrieval. A subset was also used for the shorter diagnostic below.

## Additional two-model check on 510 held-out pairs

The two local models also classified 510 distinct short cases from the new genres. Each discipline contributed 17 affirmative, 17 contrary and 17 open cases. Each model saw 30 batches of 17 independent pairs, in different orders, without the reference labels. Both returned all 510 answers in 191.2 seconds combined. This faster diagnostic asks only which position the text supports. It omits free-form interpretations, source citations and the full independent review contract. It cannot change a manuscript, permission, character or reading.

| Proposed reference | Both affirmative | Both contrary | Both open | Models disagreed |
|---|---:|---:|---:|---:|
| Affirmative | 92 | 5 | 0 | 73 |
| Contrary | 0 | 116 | 2 | 52 |
| Open | 4 | 13 | 80 | 73 |
| Total | 96 | 134 | 82 | 198 |

The models agreed with the proposed answer in 288 of 510 cases. They agreed on a different answer in 24 and disagreed with one another in 198. Four unsupported positive answers concerned adaptation and vice. Intimacy had the most exact agreements at 43 of 51. Symbolism had the fewest at 20 of 51. The boundaries sample had 31 exact agreements and zero unsupported positive answers. This small, synthetic sample cannot prove an absence of errors. The contrast with the retrieval scores shows why candidate discovery and literary judgment require separate measurements.

In total, the 153 earlier dual-model interpretation cases and these 510 distinct short comparisons cover 663 pairs at different depths. The 510 abbreviated classifications do not count as evidence-reviewed studies. Run `--theme-positions qwen35-9b phi4-mini` with the checks executable to reproduce the diagnostic.
