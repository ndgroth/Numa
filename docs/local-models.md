# Local models in the reader and Book Studio

The Development settings in [the reader](../src/Numa.Web/appsettings.Development.json) and [Book Studio](../src/Numa.BookStudio/appsettings.Development.json) select installed Ollama models by task. The two hosts use the same local server at `127.0.0.1:11434`. Restart each host after changing its settings.

| Task | Default model | Setting under `Numa:Ai` |
| --- | --- | --- |
| Live writing, dialogue and review in the reader, review in Studio | Qwen 3.5 9B | `LocalModels:Reader` |
| Character and relationship evidence | Qwen 3.5 9B | `LocalProfiles:Model` |
| Typed action suggestions | Qwen 3.5 9B | `LocalInterpretation:Model` |
| Studio preview prose | Astrea R8 Chat 9B Q4_K_M | `LocalModels:Draft` |
| Studio second opinion on two speakers | Astrea R8 Chat 9B Q4_K_M | `LocalModels:SpeakerReview` |
| Studio alternative wording with a word limit | Gemma 4 12B IQ4_XS | `LocalModels:ConstrainedDraft` |
| Semantic recall when enabled | BGE-M3 | `SemanticRecall:Model` |

The live reader keeps one writing model for the turn to avoid reloading weights between writing and checking. Ordinary Live AI still needs a signed-in reader and permission for that reading or prompt. Authored mode stays the default. Local writing uses no credits. The writing adapter checks that the installed tag is local before sending a passage. Missing models, oversized prompts, partial answers and invalid output leave the existing fallback in control. No failed local writing request is retried on a hosted provider.

Narration can use public forms of address, observed speech, time and physical constraints visible to the viewpoint. In a private exchange the other speaker can receive up to four additional facts visible to both participants. The author’s private character register stays outside these prompts.

Studio requests a separate model for review of a word-limited alternative. It checks both installed model digests, the word count and continuity. A suggestion needs the editor’s approval before it changes the book. A speaker opinion uses numbered clues and cannot overwrite a confirmed attribution.

Manuscript processing, media, reader treatment requests and explicit expansion retain their own hosted routes, permissions and costs. Setting `Numa__Ai__LocalModels__Enabled=false` restores the previous provider for writing and Studio opinions. Profile analysis, action matching and semantic recall have independent settings. Production and Home do not opt into these Development writing defaults.

After a Debug build, run the following from the solution root. Omit `--live` for offline checks. The live check sends an independent ferry scene and numbered speaker clues to Ollama. It never uses an external account.

```powershell
dotnet tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll --local-model-routing --live
```

## Local action scoring

The reader can use a small linear model to score typed requests against eligible actions after the existing parser. The reader asks for confirmation before committing a suggested action. The scorer uses the request and supplied choice labels. Low scores and close results pass through to the usual local or configured provider fallback. Book Studio uses the same reader path in its preview.

## Evaluate typed requests

From the Numa directory, run the development tool against the edition library. Use a fresh results directory for each run.

```powershell
dotnet run --project tools/Numa.Training -- --actions books local/ml/actions
dotnet run --project tools/Numa.Training -- --actions books local/ml/actions-with-ollama --ollama
dotnet run --project tools/Numa.Training -p:EnableNumaAutoML=true -- --actions books local/ml/actions-with-automl --automl
```

The default run compares the parser, character-bigram similarity and ML.NET. The Ollama option uses Numa's usual loopback interpreter. The AutoML option runs a bounded search over the linear trainer's regularization on the validation examples. AutoML's package is restored only for the optional build of this tool.

[The labelled examples](../tools/Numa.Training/ActionExamples.cs) include English and French requests for published *Nika* and *War and Peace*, alongside the existing synthetic workshop. Training and validation use separate scenes. The *Nika* alternate viewpoints and late route and the *War and Peace* scenes are held out of both. The benchmark labels refer to the current editions and validate the expected actions against the engine. The run exercises the ordinary Book Studio preview resolver. Results list correct direct resolutions and suggestions, wrong results, abstentions, missed actions, planned sequences and elapsed time by language and book. Inspect whether a candidate adds correct suggestions and how many wrong results it adds before using it. The included examples are a development corpus with author-written prompts.

To try a candidate, set `Numa:Ai:LocalInterpretation:RankingModelPath` to the absolute path of its `*.candidate.json` in the reader or Studio configuration, then restart that host. The path is unset by default. An invalid file leaves the existing interpreter available. The file contains versioned coefficients and thresholds. Training libraries are confined to the separate development tool.

The 14 December development run used *Nika* 1.11.0 and *War and Peace* 1.3.1. Of the 21 held-out prompts, 11 had an intended action. The prompts were written to challenge the parser with unfamiliar phrasing and unsupported requests.

| Resolver | Correct actions | Wrong suggestions |
| --- | ---: | ---: |
| Parser | 0 | 0 |
| Parser with text similarity | 2 | 1 |
| Parser with ML.NET | 2 | 1 |
| Parser with AutoML-tuned ML.NET | 2 | 1 |
| Parser with Ollama | 2 | 0 |

These results support leaving the reader's model path unset.

## Review speakers in Book Studio

Open **Book Review → Speaker review** on a compiled edition. The list shows quotations without a stored or locally resolved speaker. Open a finding to compare the quotation with the surrounding passage. Each entry gives the playable scene ID and UTF-16 passage offset. When Studio can link a source paragraph or chapter, it offers that link beside the excerpt. Review the quotation before changing the draft. The queue only orders findings.

The default ordering uses nearby speech verbs, punctuation and adjacent quotation lines. To test a learned ordering, export local examples from a compiled edition:

```powershell
dotnet run --project tools/Numa.Training -- --speech-sample ../NumaData/books/gold-rush/2.5.6 local/ml/speech-labels.json
dotnet run --project tools/Numa.Training -- --speech-train local/ml/speech-labels.json local/ml/speech-results
```

Before the second command, change `worthReview` to `true` for spoken lines with source evidence an editor could use to resolve the speaker, or `false` for quoted writing, mentions and lines with insufficient evidence. Leave unreviewed examples as `null`. Label both outcomes across several chapters. The tool holds out every third labelled chapter and compares average precision with the speech-cue ordering. The labels file contains passage excerpts and belongs in local project storage.

To test the result in Studio, set `Numa:Studio:SpeechReviewModelPath` to the absolute path of `speech.candidate.json` and restart Studio. Use the same review page to inspect the new ordering.

An initial development sample used 45 labels from *Nika* and *War and Peace*, with 13 held out by chapter. The speech-cue ordering reached 46.9% average precision and the learned ordering reached 45.9%. Studio defaults to the speech cues.
