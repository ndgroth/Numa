# Story memory retrieval benchmark

The benchmark compares the current recall ranker, dense vector search and a hybrid ranker against the same independent reading states. It keeps generated test records and embeddings in memory.

Each ranker uses the engine’s existing checks for viewpoint, remembered knowledge, shared conversations and turn cutoffs. The tests also check that another viewpoint’s private recollection, a later conversation and an abandoned branch’s memories stay out of the eligible pool and the results. Only eligible memory text is passed to the local embedding model, and the benchmark keeps its vectors in process for the duration of the run.

The dense ranker scores eligible texts by cosine similarity. The hybrid combines the first eight results from each ranker with equal-weight reciprocal rank fusion and a rank constant of eight. Hit counts use retrieval rank before chronological display ordering and count a query when its expected memory appears within the stated cutoff. Query timings include local inference, the HTTP round trip and ranking. Candidate embedding time is reported separately. [Benchmark source](../tests/Numa.Checks/Performance/MemoryRetrievalBenchmark.cs)

## Reproduce

Register BGE-M3 as an embedding model with the alias `bge-m3` using the [Model Manager](model-manager.md). Run the following in the Numa workspace. The benchmark checks the model before sending text over loopback. Verify the edition-independent vector store separately with `--memory-experience --postgres` if the dedicated test database is available.

```powershell
pwsh -File scripts/Numa-Models.ps1 Start
dotnet build Numa.slnx -warnaserror --disable-build-servers -m:1
dotnet tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll --memory-benchmark bge-m3
```

## Historical Nika 1.17.5 results

These measurements describe an earlier corpus and inference runtime. Compare new runs only when they use identical cases and model settings.

The Release run used Ollama 0.31.1 and BGE-M3 model digest `790764642607` on an RTX 4070 Laptop GPU. There were 23 English and French queries, including 19 with a labeled target. The largest eligible pool held 71 records. There were zero disclosure failures across the 21 queries with explicit forbidden memories.

| Ranker | First result | Top four | Top eight |
| --- | ---: | ---: | ---: |
| Current | 8/19 | 12/19 | 12/19 |
| Dense | 12/19 | 15/19 | 16/19 |
| Hybrid | 10/19 | 14/19 | 16/19 |

Dense search recovered the old letter and ledger entries on the French queries. All three rankers missed the French gate lesson and both queries about the concealed entrance in the long journal. This is a small, single-edition sample. It measures the position of a labeled memory and does not measure whether the system should abstain when no relevant memory exists.

| Warm query stage | Median | 95th percentile |
| --- | ---: | ---: |
| Current ranker | 0.31 ms | 0.89 ms |
| Query embedding | 683.79 ms | 746.35 ms |
| Exact vector ranking and fusion | 0.12 ms | 1.82 ms |
| Hybrid total | 683.92 ms | 746.82 ms |

The first run embedded 76 unique candidate texts in 11.22 seconds before their respective queries. A repeat produced identical hit counts and disclosure results, with a hybrid median of 675.76 ms and a 95th percentile of 731.27 ms.

Keep the current ranker in the live reader. The measured cost comes from embedding each query, and a vector database would address the ranking stage. The benchmark provides a baseline for evaluating faster embeddings or selective use on difficult recalls.
