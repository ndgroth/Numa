# Operating the reading service

The desktop reader can continue using its embedded scheduler. The standalone executables allow chapter work, authorized reviews and local model scheduling to run independently. Installing the binaries does not change a publication, enable a paid provider or start a service.

## Inspect one reading

On an authenticated local developer connection, press **Ctrl+Shift+A**, open **Inspect reading**, then expand **Integration health**. Each row describes an application capability, edition support, author permission, reader selection, prerequisites and runtime evidence. A failed prerequisite can leave dependants waiting. The observed count covers retained activity on this host. Zero observations can mean that the reader did not yet encounter a suitable scene or that older activity expired.

- **Chapter readiness** separates waiting, deferred and partial work from complete coverage and limits. A checkpoint survives restarts with a compact map of previously checked locations, approved links and active causes. Only the exact reading, edition, viewpoint, history and revision can resume an unchanged scan. A newer decision revalidates the working edition. Recovery can reconstruct older causes from an available full head. If that and the stored map are both unavailable, missing history remains unknown until normal arrival validation.
- **Handoffs** are reconstructed from confirmed story and journal receipts. They can influence priority and help avoid a repeated callback. They cannot grant new knowledge, actions, spending authority or access to a later passage.
- **Alerts** identify stalled jobs, recent failures, storage pressure, expired holds, low preparation reuse and unavailable dependencies. Reading-specific totals exclude one-shot authorizations without a reading ID. A settled ledger row can be a zero-cent release. Its existence does not prove what the external provider did. Reconcile uncertain usage separately with the provider.
- The **Numa.Story** meter exposes `numa.review.events`, `numa.inference.jobs`, `numa.inference.wait`, `numa.inference.receipts` and `numa.retention.expired`. Export them through the deployment’s metrics collector. Use role, status and priority for aggregation. Do not tag measurements with account names, requests, secrets or prose. Test the alert delivery path before launch.

## Review a manuscript

In Book Studio, open the editable manuscript and select **Narrative intelligence → Manuscript coverage**. The report counts evidence in the compiled edition, including the number of decisions with effects and scenes with explicit physical conditions. A low count can be appropriate for a particular genre. It is not a literary grade.

Under **Passage dependencies**, review each suggestion against the source action, outcome and later quotation. A shared fact, condition or handoff must connect the passages. Exact claim positions are the strongest signal. A lower-confidence candidate can use a common condition plus two distinctive terms. Confirm only the links you want to keep. The form checks the active draft and candidate fingerprint before saving. Normal validation and publication review still apply.

## Worker configuration

Use the same application release, authorized edition source, profile settings and dedicated Numa database for all processes. Run the workers from their configured content root. Development can use `DOTNET_CONTENTROOT` pointing to the reader project and `DOTNET_ENVIRONMENT=Development` for local checks. Production uses the existing Numa production database validation and secret settings.

| Setting | Meaning |
|---|---|
| `Numa__Ai__ChapterWorkers__External` | On reader hosts, true delegates deterministic chapter planning to a separate worker. |
| `Numa__Ai__ReviewWorkers__Mode` | Off keeps in-memory reviews. Submit records authorized local work. Cooperative can also claim work. A reader with local models enabled defaults to Cooperative unless AI is explicitly disabled. Set Cooperative explicitly for a standalone review worker. |
| `Numa__Ai__ReviewWorkers__Parallelism` | One to eight concurrent recovery loops. Start with one per available model slot. |
| `Numa__Ai__LocalModels__Enabled` | Enable the configured local reader route explicitly for review or gateway hosts. |
| `Numa__Ai__LocalModels__Reader` | Exact model alias registered in the [Model Manager](model-manager.md). |
| `Numa__Ai__Inference__Port` | Optional numeric port for the authenticated loopback inference service. Omit to use the bundled router from the current host. |
| `Numa__Ai__Inference__Key` | Inject the same randomly generated secret into the gateway and each trusted client through the process environment. Use 32–256 printable non-space ASCII characters. |
| `Numa__Ai__Inference__Slots` | Optional upper limit for reader slots on the client and gateway. It cannot exceed the active managed preset. |

Run these commands from the corresponding build or publish directories.

```powershell
dotnet Numa.Worker.dll --chapter-worker --check-configuration
dotnet Numa.Worker.dll --review-worker --check-configuration
dotnet Numa.Inference.dll --check-configuration
```

Use the [Model Manager](model-manager.md) to verify and start the bundled llama.cpp router before launching local model hosts. It listens on `127.0.0.1:18180`. The client checks the running process, bundle path, port and local model files. Keep the same external data root and reader alias across processes. Remove legacy standalone llama.cpp settings. Hosts reject an enabled direct server override.

Omit `--check-configuration` to run a host. Existing `Numa.Web --chapter-worker` and `--review-worker` commands remain available. Standalone validation performs no inference. The optional Numa gateway reads settings from environment variables, listens only on 127.0.0.1 and authenticates each request. Give the gateway its own port and secret, separate from the router. Never publish its port or put the key on a command line.

The gateway shares admission and per-owner limits across a reader queue and a single-slot classifier queue. Only the verified predictive alias and supported review contracts can use the classifier. An authenticated preparation request can warm that classifier without sending a passage. The reader and gateway use the running preset for capacity at startup. Restart them after changing the preset. The gateway has no hosted fallback.

One gateway coordinates processes on the same machine. Separate machines claim local review work using PostgreSQL. Do not assume a process-local priority queue coordinates machines accessing a shared remote GPU. The local gateway is intentionally not an Internet-facing inference API.

## Delivery, retries and cleanup

The [Windows supervisor](agent-host-supervision.md) watches launcher-owned processes. The [agent supervisor](../src/Numa.Intelligence/Agents/AgentSupervisor.cs) watches individual deliveries within each process. A failed communication is a reason to check the recipient and its dependencies. It cannot authorize terminating a process. A live but unresponsive host is reported separately from an unexpected process exit.

1. An authorized, immediately presentable local review is offered in the transaction that saves the reading. A notice or alternate presentation requires its own presentation check. Its work is offered only after that check. If admission is full, the story turn remains committed and a notice explains that the optional review was skipped.
2. Eligible jobs are claimed with a time-limited lease. Workers recheck ownership, account version, edition, revision, receipt, selected model and the permitted tasks. An observer does not occupy a model slot. A newer action can withdraw a lease before a remote worker finishes inference. A stale worker cannot commit its result.
3. Terminal review records are excluded from active admission. Markers expire within 30 minutes and are pruned on admissions or active polling. Deleting a reading cascades to its own queue, delivery and preparation records. A successful offer creates the queue and delivery tables if needed. The first claim is compatible with a 150-second lease. After the worker verifies authority, it maintains a 30-second renewable lease while it runs, subject to the existing two-minute execution limit and three-attempt maximum.
4. A metered hosted request receives an identity derived from the exact operation, reading, edition, evidence, contract and route. The existing credit ledger fences repeat dispatches. A verified transport response can be reused in process for five minutes, with a bound of 128 responses. It goes through normal narrative checks again. A restart, expired cache or uncertain settlement blocks automatic duplicate dispatch. Deliberately changing the request or starting a new operation can incur another charge.
5. The reader retains the current story and durable evidence. The retention service expires old in-memory activity and private response caches even on a quiet host. The five-minute replay window is enforced on access. The cleanup sweep runs each minute.

## Resuming a conversation

The operation GUID identifies one confirmed review conversation. The reading GUID, edition digest, revision, operation and fixed stage name produce a stable message GUID. A retry gets a new lease and a fresh execution context. Durable stages cover a profile assessment, memory connection and journal reflection. A negative verdict is also a result. The orchestrator revalidates the checkpoint against the authorised reading before merging it. A dependent journal waits while the memory stage is retryable. If the last attempt still cannot recall a connection, it can use verified material alone.

The dedicated `numa_reader.reading_agent_deliveries` ledger holds the route, parent message, attempt, times, status and result reference. A private checkpoint of up to 256 KiB may contain a validated observation or approved passage excerpts. No entire journal, prompt, payment token or provider authorisation is stored there. A completed checkpoint can be returned only under a matching, active lease. Terminal work clears checkpoint payloads. Up to 96 recent receipts remain per reading. Only metadata goes to the authorised inspection.

A process that exits before recording a result may leave unfinished local computation to run again. The database guard admits a single final merge. Local deterministic chapter preparation continues to use its own revisioned checkpoints. Foreground submissions preserve their existing receipt and credit fences. They are never recreated from diagnostic logs. Ordinary in-process agent questions use the [route directory](../src/Numa.Intelligence/Agents/AgentDirectory.cs). Explicitly read-only leaf questions with no model grant can retry once after a transient fault, within the original time and request budgets. A still-running late attempt cannot start another one. Cancellation, access denial and credit refusal never authorize a retry.

## Rehearsals

From the repository root, build the standard solution and use its normal checks executable.

```powershell
dotnet build Numa.slnx -warnaserror
$checks = 'tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll'
dotnet $checks --integration-audit
dotnet $checks --living-book
dotnet $checks --reader-rehearsal
dotnet $checks --inference-endurance 96 10
dotnet $checks --service-load 1000
```

The audit checks layer boundaries, prerequisite graph completeness and the current development playtest edition. It does not activate a reader setting. The endurance run accepts 8–128 clients and 1–25 rounds. It uses two client pools and the production Kestrel pipeline with a simulated downstream model. It includes pressure, duplicate identifiers, authentication, cancellation, timeout, unavailability, service shutdown and restart. Measurements of this fixture cannot be substituted for browser or GPU capacity.

The optional `--review-failover <port>` command requires an existing empty disposable loopback `numa_reader_test` database, its dedicated role and an explicit non-default test port. It exercises two independent pools, real transactions, competing leases, expiry, cancellation, stale writes and billing identity. It uses normal application initialization and removes its own fixture records. It must never target development readings or production. The regular regression suite does not run it.

## Release assessment

Run `dotnet $checks --production-assessment` to list outstanding requirements. To evaluate an operator-provided report use `dotnet $checks --production-assessment <build-id> <evidence.json>`. Supply a short immutable release identifier and a single UTF-8 JSON object at most 16 KiB. No report is created automatically. Evidence must be for that exact build, from the last seven days. The report records operational measurements only.

| Required version 1 fields | Proposed paid-service acceptance target |
|---|---|
| `version`, `build`, `observedAt` | 1, matching release ID and ISO 8601 timestamp |
| `releaseChecks`, `deploymentChecks` | Successful Release tests and replicated deployment preflight |
| `realProvider`, `browserClients`, `readerHosts`, `workerHosts` | Both true with at least two reader hosts and two workers |
| `peakReaders`, `minutes`, `turns`, `failures` | At least 500 concurrent readers, 60 minutes and 10,000 attempts with at most 0.1% failed turns |
| `p95ReadyMs`, `p95ModelMs` | Prepared click-to-readable within 2 seconds and on-demand within 30 seconds |
| `postgresFailover`, `restoreVerified`, `recoverySeconds`, `lostConfirmedTurns` | Successful failover and restore within 180 seconds, zero lost confirmed turns |
| `staleWrites`, `crossReaderDisclosures`, `duplicateCharges` | All zero |
| `queueDrained`, `storageClean`, `billingReconciled`, `paymentRehearsal`, `alertDelivery`, `editorialSignoff` | All confirmed by the responsible operator |

Exit 0 means the supplied measurements meet the thresholds. Exit 2 indicates invalid arguments or evidence. Exit 3 means the assessment is blocked. The tool does not authenticate the evidence or authorize deployment. Keep original test records with the release operator and follow the [production readiness plan](production-readiness.md).
