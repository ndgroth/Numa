# Windows PowerShell 5.1 and PowerShell 7. Uses only synthetic host processes,
# an isolated marker directory and the launcher's real recovery loop.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Start-Local.ps1')
$tempRoot = (Resolve-Path -LiteralPath ([IO.Path]::GetTempPath())).ProviderPath
$name = 'Numa-supervisor-' + [Guid]::NewGuid().ToString('N')
$numaRoot = Join-Path $tempRoot $name
$numaLocal = Join-Path $numaRoot 'local'
$numaRuntime = Join-Path $numaLocal 'reader-runtime'
$numaWebMarker = Join-Path $numaLocal 'reader-process.json'
$shellName = if ($PSVersionTable.PSVersion.Major -ge 6) { 'pwsh.exe' } else { 'powershell.exe' }
$fixture = @{Foreign=$false; Exit=0; Launches=0; Responsive=$true}

function Assert-Guard($Result,[string]$Label) { if (!$Result) { throw $Label } }
function Get-NumaWatchDatabase { return 'fixture' }
function Get-NumaListeners([int]$Port) { if ($fixture.Foreign) { @{OwningProcess=1;LocalAddress='127.0.0.1'} } }
function Test-NumaWatchHealth($Watch) { return $fixture.Responsive }
function New-TestChild([int]$Code,[int]$Duration) {
    $cmd = "Start-Sleep -Milliseconds $Duration; exit $Code"
    return New-NumaProcess (Join-Path $PSHOME $shellName) @('-NoProfile','-NonInteractive','-Command',$cmd)
}
function New-NumaReaderLaunch($Dll,$Password) {
    Assert-Guard ($Dll -eq (Get-NumaReaderDll 'a') -and $Password -eq 'fixture') 'Launch escaped its verified slot.'
    $fixture.Launches++
    return New-TestChild $fixture.Exit 100
}

function Invoke-GuardFixture([switch]$Killed, [switch]$Withdrawn) {
    $fixture.Launches=0
    $duration = if ($Killed) { 10000 } else { 350 }
    $owned = Start-NumaProcess (New-TestChild 0 $duration)
    [void]$owned.Handle
    try {
        # Attach by PID to exercise the exact non-parent reader path.
        $attached = Get-Process -Id $owned.Id
        [void]$attached.Handle
        Write-NumaWebRecord @{
            project=$numaRoot; process=$owned.Id; started=$owned.StartTime.ToUniversalTime().Ticks.ToString()
            sid=$numaSid.Value; url=$numaUrl; slot='a'
        }
        $watch = @{
            Owner=Get-NumaWebRecord
            Hash=Get-NumaWatchFingerprint (Get-NumaReaderDll 'a') $numaRuntime
            File=Join-Path $directory 'reader.json'
            Stop=Join-Path $directory 'reader.stop'
            Record=@{ Version=1; Host='reader'; Events=@(); Restarts=0; Session=[Guid]::NewGuid().ToString('N') }
        }
        if ($Killed) {
            # Kill only the test process started above and still held by handle.
            $owned.Kill()
            $owned.WaitForExit()
        }
        if ($Withdrawn) { Stop-NumaPendingReader }
        Invoke-NumaWatchLoop $watch $attached -PollMs 30
        return Read-NumaWatchJson $watch.File
    } finally {
        if (!$owned.HasExited) { $owned.Kill(); $owned.WaitForExit() }
        $owned.Dispose()
    }
}

[void][IO.Directory]::CreateDirectory($numaRoot)
try {
    [void][IO.Directory]::CreateDirectory($numaLocal)
    $directory = Get-NumaWatchDirectory
    [void][IO.Directory]::CreateDirectory((Join-Path $numaRuntime 'a'))
    [IO.File]::WriteAllText((Get-NumaReaderDll 'a'),'Synthetic runtime')
    $result = Invoke-GuardFixture
    Assert-Guard ($result.State -eq 'Stopped' -and !$fixture.Launches) 'Clean exit was restarted.'
    $fixture.Responsive=$false
    $result = Invoke-GuardFixture
    Assert-Guard ($result.Events.Kind -contains 'Heartbeat missed' -and !$fixture.Launches) 'Unresponsive live process was restarted.'
    $fixture.Responsive=$true
    $result = Invoke-GuardFixture -Killed
    Assert-Guard ($result.Restarts -eq 1 -and $fixture.Launches -eq 1 -and
        $result.Events.Kind -contains 'Recovered' -and $result.State -eq 'Stopped') 'Crash was not recovered exactly once.'
    $result = Invoke-GuardFixture -Killed -Withdrawn
    Assert-Guard (!$fixture.Launches -and $result.State -eq 'Stopped') 'Explicit stop did not cancel pending recovery.'
    $fixture.Foreign=$true
    $result = Invoke-GuardFixture -Killed
    Assert-Guard (!$fixture.Launches -and $result.State -eq 'Unavailable') 'A competing listener was ignored.'
    $fixture.Foreign=$false
    $fixture.Exit=1
    $result = Invoke-GuardFixture -Killed
    Assert-Guard ($fixture.Launches -eq 3 -and $result.Restarts -eq 3 -and
        $result.State -eq 'Unavailable' -and $result.Events.Count -le 24) 'Restart circuit failed.'
    Write-Output 'Passed real process exit and recovery, heartbeat loss, manual stop, busy port and bounded retries.'
} finally {
    $resolved = (Resolve-Path -LiteralPath $numaRoot).ProviderPath
    if ($resolved -cne (Join-Path $tempRoot $name) -or ([IO.File]::GetAttributes($resolved) -band [IO.FileAttributes]::ReparsePoint) -or
        (Get-ChildItem -LiteralPath $resolved -Recurse -Attributes ReparsePoint | Select-Object -First 1)) {
        throw 'Unexpected supervisor test directory.'
    }
    Remove-Item -LiteralPath $resolved -Recurse -Force
}
