# Story memory retrieval benchmark

The benchmark runs the current recall ranker, dense vector search and a hybrid ranker against the same Gold Rush reading states. It plays authored turns through the reader service with generation disabled. The gate branches use saved dialogue, emotional and fixture memories. The late-chapter cases model a fuller journal from the chosen action outcomes in Max’s viewpoint and the authored recognition and disclosure facts. Those modeled records exist only in the benchmark.

Each ranker uses the engine’s existing checks for viewpoint, remembered knowledge, shared conversations and turn cutoffs. The tests also check that another viewpoint’s private recollection, a later conversation and an abandoned branch’s memories stay out of the eligible pool and the results. Only eligible memory text is passed to the local embedding model, and the benchmark keeps its vectors in process for the duration of the run.

The dense ranker scores eligible texts by cosine similarity. The hybrid combines the first eight results from each ranker with equal-weight reciprocal rank fusion and a rank constant of eight. Hit counts use retrieval rank before chronological display ordering and count a query when its expected memory appears within the stated cutoff. Query timings include local inference, the HTTP round trip and ranking. Candidate embedding time is reported separately. [Benchmark source](../tests/Numa.Checks/Performance/MemoryRetrievalBenchmark.cs)

## Reproduce

From the Numa workspace, with Ollama running locally, install the multilingual BGE-M3 model. The benchmark verifies that the model is installed for local inference before sending story text to the loopback API. Run the Release build in a separate output directory if the local reader is open. [Ollama embedding API](https://docs.ollama.com/api/embed) · [BGE-M3 model](https://ollama.com/library/bge-m3)

```powershell
ollama pull bge-m3
dotnet build Numa.slnx -c Release -warnaserror --artifacts-path local/memory-retrieval-build
dotnet local/memory-retrieval-build/bin/Numa.Checks/release/Numa.Checks.dll --memory-benchmark bge-m3
```

## Gold Rush 1.17.5 results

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
