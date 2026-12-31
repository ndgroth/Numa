# Windows host supervision

The Windows reader launchers start a hidden PowerShell supervisor after verifying their own reader. It runs in the same Windows account, independently of the .NET process. No scheduled task or system service is installed. Logging out or rebooting ends supervision. Starting Numa again starts a new supervisor and the durable workers can reclaim eligible unfinished work.

## Reader hosts

Use the usual `Start-Local.ps1` or `Start-TV.ps1` launcher. To attach to an already running, verified launcher instance without interrupting it, use the matching command below.

```powershell
pwsh -NoProfile -File scripts/Watch-Numa.ps1 -HostKind reader
pwsh -NoProfile -File scripts/Watch-Numa.ps1 -HostKind home
```

The supervisor requires a managed runtime slot and the original launcher record. It verifies the process creation time, executable, user, command, application path and listener ownership before taking a process handle. Only a confirmed abnormal exit can trigger a restart. Closing the last local browser tab still allows the normal 30-second reconnect period and a clean exit. Manual stop or replacement changes the launcher record under its existing lock, cancelling pending recovery.

Every attempt requires the same project, account, runtime slot, entry assembly fingerprint, approved addresses, free reader port and running dedicated Numa PostgreSQL cluster. Home recovery checks the existing certificates and private network again. It preserves the pairing file and current restrictions. Recovery never recompiles source, rotates keys or starts a database. The supervisor never kills a reader on a failed health check.

## Managed llama.cpp router

Start the local model server with `pwsh -File scripts/Numa-Models.ps1 Start`. The [Model Manager](model-manager.md) attaches a supervisor to the verified router. The router and optional Numa inference gateway are separate processes. The router manages GGUF models. The gateway coordinates requests from multiple Numa processes.

Use `pwsh -File scripts/Numa-Models.ps1 Status` to check the router and its loaded models. Use `pwsh -File scripts/Numa-Models.ps1 Stop` for an intentional shutdown. Recovery verifies the pinned runtime and preset, then updates both copies of the ownership record. Numa rejects other executable paths and unverified listeners. Foreground, classifier and embedding workers can recover on demand without restarting a healthy neighbor. Restart attempts cover model allocation. An inference that may have reached a worker is never submitted again automatically.

## Standalone workers

The [model manager](model-manager.md) automatically attaches a separate `llama` monitor to its managed llama.cpp router. Use `scripts/Numa-Models.ps1 Stop` to stop it cleanly. The inference gateway remains a separate optional process for coordinating Numa workers.

The supervisor can explicitly launch a local chapter worker, review worker or inference gateway from the standard Debug output. Add `-Configuration Release` to select the standard Release output. Make sure the corresponding [worker settings](reading-service.md#worker-configuration) and local model route are configured in the launching environment. A standalone review worker still requires an authorised local model. The two database workers use the existing launcher-owned development database. The gateway requires a dedicated, unoccupied loopback port and the normal inference key in its environment.

```powershell
pwsh -NoProfile -File scripts/Watch-Numa.ps1 -HostKind chapter
pwsh -NoProfile -File scripts/Watch-Numa.ps1 -HostKind review
pwsh -NoProfile -File scripts/Watch-Numa.ps1 -HostKind inference
```

Run only the roles your deployment needs. Standalone workers exchange an anonymous heartbeat and a cooperative shutdown signal with their supervisor through per-launch Windows events. A missing supervisor causes its hidden worker to wind down. Independently started workers, separately managed model servers and PostgreSQL stay outside its control. In a production deployment use the deployment's own service manager for the executables.

## Diagnostics and stopping

```powershell
pwsh -NoProfile -File scripts/Watch-Numa.ps1 -HostKind home -Status
pwsh -NoProfile -File scripts/Watch-Numa.ps1 -HostKind review -Stop
```

Status is written atomically to the user-protected `local/supervision/<role>.json` file. It holds a heartbeat, state, restart count and the latest 24 events, including recovery duration. The heartbeat is normally refreshed every five seconds. A heartbeat older than one minute can indicate a stopped supervisor. A reader responds through its loopback liveness probe. A delayed Home readiness check is reported separately. Worker pulses verify process responsiveness, while completed jobs and downstream model health require their own checks. Three missed probes mark a live host unresponsive. A confirmed unexpected exit permits three restart attempts with delays of two, five and fifteen seconds. Five healthy minutes restore the retry budget. After exhaustion, correct the missing prerequisite and run the normal launcher again.

For a supervised worker, `-Stop` requests cooperative shutdown. For a reader it disarms supervision and leaves the reader running. Use `scripts/Stop-Local.ps1 -ReaderOnly` or `scripts/Start-TV.ps1 -Stop` for the reader itself. Stop workers before taking their database offline.

The supervisor restores a process. Only durable, eligible work can resume. It never submits a conversation, generates a second model request, authorises a payment or retries an uncertain charge.

## Rehearsals

```powershell
pwsh -NoProfile -File scripts/Test-LocalReader.ps1
pwsh -NoProfile -File scripts/Test-NumaSupervision.ps1
pwsh -NoProfile -File scripts/Test-SupervisedGateway.ps1
```

The first two use isolated launcher fixtures. The third uses the existing Debug gateway build in a temporary project and a free loopback port. It terminates only the verified disposable process, waits for its replacement and exercises intentional shutdown. No test needs the live reader, database, external provider or local model.
