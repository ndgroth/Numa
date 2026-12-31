# Tests a supervised disposable loopback gateway from the standard Debug
# build. No reader, database, model, credentials or other ports are used.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$tempRoot = (Resolve-Path -LiteralPath ([IO.Path]::GetTempPath())).ProviderPath
$name = 'Numa-guard-check-' + [Guid]::NewGuid().ToString('N')
$root = Join-Path $tempRoot $name
$inputs = Join-Path (Split-Path -Parent $PSScriptRoot) 'src\Numa.Inference\bin\Debug\net11.0'
if (!(Test-Path -LiteralPath (Join-Path $inputs 'Numa.Inference.dll'))) { throw 'Build Numa.Inference in Debug first.' }
$files = Join-Path $root 'scripts'
$slot = Join-Path $root 'src\Numa.Inference\bin\Debug\net11.0'
$watcher = Join-Path $files 'Watch-Numa.ps1'
$dll = Join-Path $slot 'Numa.Inference.dll'
$changed = @{}
$fixture = $null
function Wait-GuardState([string]$State,[int]$Minimum) {
    $timer=[Diagnostics.Stopwatch]::StartNew()
    do {
        $current = & $watcher -HostKind inference -Status
        if ($current.State -eq $State -and $current.Restarts -ge $Minimum) { return $current }
        if ($current.State -eq 'Unavailable') { throw "Guard refused the fixture: $($current.Events[0].Kind)" }
        Start-Sleep -Milliseconds 400
    } while ($timer.Elapsed.TotalSeconds -lt 35)
    throw "Timeout waiting for $State, last state $($current.State)."
}
function Get-TestGateway([int]$ProcessId) {
    $test = Get-Process -Id $ProcessId -ErrorAction SilentlyContinue
    if (!$test) { return }
    [void]$test.Handle
    $live = Get-CimInstance Win32_Process -Filter "ProcessId=$ProcessId"
    if (!$live -or $live.ExecutablePath -ne (Get-Command dotnet.exe).Source -or
        $live.CommandLine -notmatch ('^\s*(?:"[^"]+"|\S+)\s+"?'+[regex]::Escape($dll)+'"?\s*$')) {
        throw 'Not our disposable gateway.'
    }
    return $test
}
try {
    [void][IO.Directory]::CreateDirectory($files)
    [void][IO.Directory]::CreateDirectory($slot)
    foreach ($file in 'Watch-Numa','Numa-Supervision','Numa-Home','Start-Local','Numa-DataPath','Numa-Reader') {
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot "$file.ps1") -Destination $files
    }
    foreach ($file in (Get-ChildItem -LiteralPath $inputs -File)) {
        if ($file.Extension -in '.dll','.json') { Copy-Item -LiteralPath $file.FullName -Destination $slot }
    }
    $probe = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,0)
    $probe.Start()
    $port = $probe.LocalEndpoint.Port
    $probe.Stop()
    $settings = @{
        Numa__Ai__Inference__Port="$port"; Numa__Ai__Inference__Key=[Guid]::NewGuid().ToString('N')
        Numa__Ai__LocalModels__Enabled='true'; Numa__Ai__LocalModels__Reader='fixture'
        Numa__Ai__LocalModels__LlamaCpp__Enabled='false'; Numa__Ai__Enabled='true'
    }
    foreach ($item in $settings.GetEnumerator()) {
        $changed[$item.Key] = [Environment]::GetEnvironmentVariable($item.Key)
        [Environment]::SetEnvironmentVariable($item.Key,$item.Value)
    }
    & $watcher -HostKind inference
    $first = Wait-GuardState 'Healthy' 0
    $fixture = Get-TestGateway $first.Process
    $fixture.Kill()
    $fixture.WaitForExit()
    $second = Wait-GuardState 'Healthy' 1
    $fixture = Get-TestGateway $second.Process
    if ($second.Restarts -ne 1 -or $second.Process -eq $first.Process -or $second.Events.Kind -notcontains 'Recovered') {
        throw 'Expected one new gateway after the synthetic crash.'
    }
    & $watcher -HostKind inference -Stop
    [void](Wait-GuardState 'Stopped' 1)
    if (!$fixture.WaitForExit(3000)) { throw 'Supervised stop did not reach the gateway.' }
    Write-Output 'Passed hidden supervisor, .NET worker heartbeat, replacement of a killed gateway, and intentional stop.'
} finally {
    foreach ($item in $changed.GetEnumerator()) { [Environment]::SetEnvironmentVariable($item.Key,$item.Value) }
    if (Test-Path (Join-Path $root 'local\supervision\inference.json')) {
        $state = & $watcher -HostKind inference -Status
        if ($state.State -notin 'Stopped','Unavailable') {
            & $watcher -HostKind inference -Stop
            Start-Sleep -Seconds 8
        }
        if ($state.Process) {
            $remaining = Get-TestGateway $state.Process
            if ($remaining -and !$remaining.HasExited) { $remaining.Kill(); $remaining.WaitForExit() }
        }
    }
    $resolved = (Resolve-Path -LiteralPath $root).ProviderPath
    if ($resolved -cne (Join-Path $tempRoot $name) -or ([IO.File]::GetAttributes($resolved) -band [IO.FileAttributes]::ReparsePoint) -or
        (Get-ChildItem -LiteralPath $resolved -Recurse -Attributes ReparsePoint | Select-Object -First 1)) {
        throw 'Unexpected supervisor test directory.'
    }
    Remove-Item -LiteralPath $resolved -Recurse -Force
}
