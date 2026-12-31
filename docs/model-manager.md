# Numa Model Manager

Run `scripts/Numa-Models.ps1` from the Numa checkout on Windows. The manager uses the same external data root as the reader and Book Studio. By default that is the neighbouring `NumaData` folder. Set `Numa__Data__Path` consistently across hosts to use another external root.

## Start and inspect

The Windows local reader launcher provisions the preset and starts the bundled router when a registered library is present and local AI is enabled. A database-only launch skips this step. For Book Studio on its own, start the manager once per Windows session. The router supervises model instances and the Windows supervisor monitors the router. No login startup program is required.

```powershell
pwsh -NoProfile -File scripts/Numa-Models.ps1 VerifyRuntime
pwsh -NoProfile -File scripts/Numa-Models.ps1 List
pwsh -NoProfile -File scripts/Numa-Models.ps1 Verify -Alias qwen35-9b
pwsh -NoProfile -File scripts/Numa-Models.ps1 Start
pwsh -NoProfile -File scripts/Numa-Models.ps1 Status
```

Numa runs only `dependencies/llama.cpp/win-x64/llama-server.exe` under the project or deployment root. The [distribution notice](../dependencies/llama.cpp/NOTICE.md) records the release, archives and licenses. The launcher checks the pinned manifest, all binaries and all backends. Ownership is verified again before recovery. The manager rejects alternate executable paths. The old direct server and port settings are retired.

### Deployment

Install Git LFS and run `git lfs pull` before publishing from a fresh clone. A Windows x64 publish of **Numa.Inference** owns the bundled runtime and management scripts. The Windows build uses PowerShell 7 to validate the payload. Reader, Studio and worker updates share that instance, so they do not produce new server copies. For a single standalone host without Numa.Inference, publish that host with `-p:NumaBundleLlama=true` to make it the owner instead.

Point all hosts at the same absolute external `Numa__Data__Path`. A standalone Windows deployment otherwise defaults to `%LOCALAPPDATA%/Numa`. Grant the service account write access to the owner's `local` state directory and external runtime settings. Keep the executable directory read-only to ordinary clients.

Start `scripts/Numa-Models.ps1 Start` from the owner deployment before starting applications. Only one router can own port 18180. Deploy GGUF manifests and weights separately under the external `local/Models` library. Neither prompts, credentials, worker metadata nor model weights ship with the binaries. Stop the previous owner with its manager before upgrading. The application reads `local/llama.cpp/numa-router.json` in the external data directory and verifies process identity, start time, executable hash and the loopback listener before sending the key.

The manager binds to `127.0.0.1:18180`. It keeps its API key in the user-protected `local/llama.cpp/numa-api.key` file and passes the path to the executable. Do not copy the key into appsettings, logs or command lines. The router runs offline with the web UI, built-in tools and automatic loading disabled. A probe checks the server without starting generation. Authorised work selects and loads its model.

`Start` attaches a hidden [Windows supervisor](agent-host-supervision.md) to the verified process. A confirmed unexpected exit can restart the same executable and preset. The supervisor leaves slow processes and independently launched servers alone. Check it with `pwsh -File scripts/Watch-Numa.ps1 -HostKind llama -Status`. Closing the reader does not stop a shared router.

## Model library

Each subfolder in `local/Models` owns one registered alias. A split model keeps all its shards in the same folder. The first shard is the model path. Each version 1 `model.json` records the alias, kind, entry filename, context limit, optional pooling, MoE flag and each file's byte count and SHA-256 digest. The manager checks the GGUF header, expected shard names and sizes during discovery. `Verify` recomputes every digest. A successful integrity check still requires a generation or embedding trial to establish compatibility.

```powershell
pwsh -File scripts/Numa-Models.ps1 Discover
pwsh -File scripts/Numa-Models.ps1 Install -Alias example-chat -Source 'C:\Downloads\example.gguf' -ContextSize 8192 -Move
pwsh -File scripts/Numa-Models.ps1 Install -Alias example-moe -Source 'D:\Downloads\model-00001-of-00002.gguf' -Moe
pwsh -File scripts/Numa-Models.ps1 Install -Alias example-vector -Kind embedding -Pooling cls -Source 'D:\Downloads\encoder.gguf'
pwsh -File scripts/Numa-Models.ps1 Restart
```

`Discover` lists unregistered GGUF files in the library and its immediate subfolders. `Install` copies local files into a new alias folder, verifies every copy and publishes the manifest last. For a split GGUF, point to the first shard. Optionally supply `-ExpectedSha256` for the first file. To register an existing model in its own library subfolder without copying, add `-Adopt`. Adopted files become managed model files. Keep licences and required attribution beside the model.

Use `-Move` to relocate an unregistered GGUF and its shards on the same volume, leaving one set of files. The manager checks the hashes before and after the move. The server reads the generated `local/llama.cpp/numa-models.ini`. Run `Prepare` while stopped to generate the preset and key without starting inference. Use `Restart` after changing the inventory or hardware settings.

## Task assignments and hardware

The default reader, action interpreter and character profiles use `qwen35-9b`. Studio drafts and speaker review use `astrea-r8-9b`, constrained drafting uses `gemma4-12b`, and semantic recall uses `bge-m3`. Qwen 4 is registered separately as `qwen4-35b-a3b`. A single router can serve these aliases through different workers. A selected local task stays local when loading or generation fails.

The [shared client](../src/Numa.Infrastructure/Memory/LlamaServer.cs) checks the loopback route, registered alias, local GGUF, file sizes and manifest before sending a prompt. It checks the responding alias and completion status. The `reasoningFormat` field may be set to `none` in a chat manifest for models that otherwise suppress structured responses. Leave it absent for models whose template requires the default parser. Vector cache keys include the runtime, weight digest, pooling method and alias. The first request for each new key rebuilds missing vectors without mixing old and new representations.

```powershell
pwsh -File scripts/Numa-Models.ps1 Configure -Task Reader -Alias qwen35-9b
pwsh -File scripts/Numa-Models.ps1 Configure -Task SemanticRecall -Alias bge-m3
pwsh -File scripts/Numa-Models.ps1 Configure -Task Reader -UseDefault
pwsh -File scripts/Numa-Models.ps1 Configure -Threads 8 -MarginMiB 1024 -MaxModels 2 -IdleSeconds 180
pwsh -File scripts/Numa-Models.ps1 Configure -Auto
```

The manager writes `local/llama.cpp/numa-models.json`. Its `tasks` object accepts `Reader`, `Predictive`, `LocalInterpretation`, `LocalProfiles`, `Draft`, `SpeakerReview`, `ConstrainedDraft` and `SemanticRecall`. Only the last task accepts an embedding model. Restart the affected reader or Studio host to refresh cached settings. The normal [reader permissions](local-models.md) still apply. `-Settings` selects a separate JSON file under the same runtime directory for preparing or testing hardware profiles. Application hosts read task overrides from the default filename.

### Worker pool

| Worker | Assignment | Capacity |
|---|---|---|
| Foreground | Reader and interactive work on Qwen 3.5, or a requested Studio model | One chat model with GPU fitting and a VRAM margin |
| Predictive | Phi-4 Mini for eligible background classification | CPU, up to 6 threads and one slot |
| Embeddings | BGE-M3 for semantic recall | CPU, up to 4 threads and one slot |

Automatic settings allow three workers at 24 GiB of RAM or more. Smaller machines default to two, sharing the foreground worker for text. The dedicated predictive assignment requires a registered chat model distinct from the reader. Workers start on demand and sleep after 180 idle seconds by default. Local writing stays on the selected reader model. The AI Executor prioritizes selected turns, uses ML.NET forecasts and recent resource measurements to throttle background activity, and can prepare a likely classifier in advance. Speculative preparation cannot evict an active worker. The manager controls admission and GPU fitting without launching a separate memory probe for every installed model during startup.

The reader starts with one slot. Only its preset uses additional slots, each with a separate context budget capped by the model manifest. On GPUs below 12 GiB the automatic chat context ceiling is 8,192 per slot. The default predictive cap is 4,096. MoE models keep one slot with CPU expert weights and automatic GPU cache fitting. Override hardware with `-GpuLayers`, `-Threads`, `-Parallel`, `-ContextSize`, `-MarginMiB`, `-MaxModels` and `-IdleSeconds`. Use `-GpuLayers 0` for CPU only. `-Auto` clears the hardware overrides and preserves task assignments. Restart the router and affected applications after changing capacity.

### Calibration

Run `pwsh -NoProfile -File scripts/Measure-NumaWorkers.ps1` during an idle maintenance window. It restarts the single router with one and two reader slots, measures warm single requests and overlapping pairs, and saves timings, throughput and GPU headroom to the external `local/llama.cpp/numa-benchmark.json`. All prompts are synthetic. Add `-Apply` to configure the recommendation. Two slots require at least 8% more median throughput, no more than 25% slower single-request latency, no more than 10% slower worst paired completion and at least 512 MiB free on a detected GPU. The executor can reduce concurrency under load. A failed trial leaves the configured slot count unchanged.

## Operator controls

```powershell
pwsh -File scripts/Numa-Models.ps1 Load -Alias qwen35-9b
pwsh -File scripts/Numa-Models.ps1 Unload -Alias qwen35-9b
pwsh -File scripts/Numa-Models.ps1 Stop
pwsh -File scripts/Numa-Models.ps1 Remove -Alias example-chat -WhatIf
```

The CLI takes the same model-switch lock as the application. An active request holds a shared model lease, so its worker cannot be evicted during inference. The manager checks for idle slots before releasing a worker, waits for unloading to finish and bounds retries for transient capacity failures. These retries send no prompt. Model transitions have a three-minute polling deadline. A sleeping model remains registered and can wake on demand.

`Stop` checks the launcher record, process identity, owner and port before an intentional shutdown. Stop the router and reassign explicit task overrides before deleting a model. Review the removal preview, then omit `-WhatIf` to remove that alias's manifest and verified GGUF files. Other material, including notes, stays in place. Removing a hard-linked GGUF entry leaves other links to the same content intact.

`Status` distinguishes a failed health check from a router whose threads Windows has suspended. A suspended process still owns its port. Check the reported executable path and any operating-system alerts. The supervisor never forces a suspended process to resume. After the cause is resolved, `Restart` can replace a suspended router when it has no children.

## Verification

After a Debug build, run `dotnet tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll --worker-pool --live` with the three-worker profile active. The check submits two synthetic chat requests and an embedding request together and checks all three models remain resident. Use `--local-model-routing --live` for the reader, review and Studio task contracts. The offline calibration fixture uses `pwsh -File scripts/Test-NumaBenchmark.ps1`.

Run `pwsh -NoProfile -File scripts/Test-NumaModels.ps1` for synthetic tests of split files, task configuration, integrity checking, key isolation, hardware presets, busy slots, capacity retries and scoped deletion. The test uses an isolated folder and simulated model requests. Run `scripts/Test-NumaSupervision.ps1` separately to test recovery with disposable processes.
