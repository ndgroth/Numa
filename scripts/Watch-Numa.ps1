#requires -Version 5.1
[CmdletBinding(DefaultParameterSetName='Start')]
param(
    [Parameter(Mandatory)][ValidateSet('reader','home','chapter','review','inference','llama')][string]$HostKind,
    [ValidateSet('Debug','Release')][string]$Configuration='Debug',
    [Parameter(ParameterSetName='Status',Mandatory)][switch]$Status,
    [Parameter(ParameterSetName='Stop',Mandatory)][switch]$Stop,
    [Parameter(ParameterSetName='Monitor',Mandatory)][switch]$Observe,
    [Parameter(ParameterSetName='Monitor')][int]$ProcessId,
    [Parameter(ParameterSetName='Monitor')][string]$StartTicks
)
$inspect = $Status
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Start-Local.ps1')
$kind = $HostKind.ToLowerInvariant()
$directory = Get-NumaWatchDirectory
$watch = @{
    File = Join-Path $directory "$kind.json"
    Stop = Join-Path $directory "$kind.stop"
    Configuration = $Configuration
}
$lockFile = Join-Path $directory "$kind.lock"
Assert-NumaPath $lockFile
if ($inspect) { Read-NumaWatchJson $watch.File; return }
if ($Stop) {
    $record = Read-NumaWatchJson $watch.File
    if ($record.Session -match '^[a-f0-9]{32}$') {
        Write-NumaWatchJson $watch.Stop @{Session=$record.Session}
        Write-Host "Requested shutdown of the $kind supervisor."
    }
    return
}

$isReader = $kind -in 'reader','home','llama'
if ($kind -eq 'llama') { . (Join-Path $PSScriptRoot 'Numa-Llama.ps1') }
if ($kind -eq 'home') {
    . (Join-Path $PSScriptRoot 'Numa-Home.ps1')
    $numaHome = Join-Path $numaLocal 'home'
    $numaWebMarker = Join-Path $numaHome 'reader-process.json'
    $numaRuntime = Join-Path $numaHome 'reader-runtime'
    $pairingFile = Join-Path $numaHome 'tv-code.txt'
    $numaWebPort = 5443
}
function Get-WatchedReader {
    if ($kind -eq 'llama') { return Get-NumaLlamaProcess }
    if ($kind -eq 'home') { return Get-NumaHomeProcess }
    return Get-NumaWebProcess
}

if (!$Observe) {
    $reader = $null
    if ($isReader) {
        $reader = Get-WatchedReader
        if (!$reader) { throw 'Start the reader with its normal launcher first.' }
    }
    Start-NumaWatch -Kind $kind -Reader $reader -Configuration $Configuration
    Write-Host "Requested $kind supervision. Use -Status for the heartbeat and restart history."
    return
}

# One long-lived handle per host role. Allow a previous monitor to see
# a manual replacement before the new one acquires the role.
$timer = [Diagnostics.Stopwatch]::StartNew()
while ($true) {
    try { $exclusive = [IO.File]::Open($lockFile,'OpenOrCreate','ReadWrite','None'); break }
    catch [IO.IOException] {
        $prior = Read-NumaWatchJson $watch.File
        if (!$isReader -or $prior.Process -eq $ProcessId -or $timer.Elapsed.TotalSeconds -ge 60) { return }
        Start-Sleep -Milliseconds 500
    }
}
try {
    $lease = Enter-NumaLock -WaitSeconds 15
    try {
        $prior = Read-NumaWatchJson $watch.File
        $events = @()
        $count = 0
        if ($prior.Version -eq 1 -and $prior.Host -eq $kind) {
            $count = [int]$prior.Restarts
            $events = @($prior.Events | Select-Object -First 24)
        }
        $watch.Record = [ordered]@{
            Version=1; Host=$kind; Session=[Guid]::NewGuid().ToString('N'); Process=0
            HeartbeatUtc=$null; State='Recovering'; Restarts=$count; Events=$events
        }
        if ($isReader) {
            $child = Get-WatchedReader
            if (!$child -or $child.Id -ne $ProcessId -or
                $child.StartTime.ToUniversalTime().Ticks.ToString() -cne $StartTicks) { return }
            if ($kind -eq 'home') { $numaUrl = (Read-NumaWatchJson $numaWebMarker).url }
            if ($kind -eq 'llama') { $watch.Owner=Get-LlamaOwner }
            else {
                $watch.Owner = Get-NumaWebRecord
                if ($watch.Owner.slot -notin 'a','b') { throw 'Launch the reader from a managed runtime slot.' }
                $watch.Hash = Get-NumaWatchFingerprint (Get-NumaReaderDll $watch.Owner.slot) $numaRuntime
            }
        } else {
            $watch.Channel = [Guid]::NewGuid().ToString('N')
            $watch.Pulse = [Threading.EventWaitHandle]::new($false,'AutoReset',"Local\Numa-$($watch.Channel)-pulse")
            $watch.Shutdown = [Threading.EventWaitHandle]::new($false,'ManualReset',"Local\Numa-$($watch.Channel)-stop")
            $child = Start-NumaWatchedWorker $watch
        }
    } finally { $lease.Dispose() }
    Invoke-NumaWatchLoop $watch $child
} catch {
    if ($watch.Record) { Set-NumaWatchState $watch 'Unavailable' 'Launch or ownership verification failed' }
    throw 'Numa supervision stopped. Verify the managed executable, process ownership and launcher settings.'
} finally {
    if ($watch.Pulse) { $watch.Pulse.Dispose() }
    if ($watch.Shutdown) { $watch.Shutdown.Dispose() }
    $exclusive.Dispose()
}
