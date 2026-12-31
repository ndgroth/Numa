# Windows launcher support. Only Start-Local, Start-TV and Watch-Numa invoke it.
function Stop-NumaPendingReader {
    # Under launcher.lock a removed marker also cancels a pending backoff.
    # A missing process can leave its record behind after an abrupt exit.
    $last = Get-NumaWebRecord
    if ($last) { Remove-NumaWebRecord $last.process }
}

function Get-NumaWatchDirectory {
    $directory = Join-Path $numaLocal 'supervision'
    Assert-NumaPath $directory
    [void][IO.Directory]::CreateDirectory($directory)
    Set-NumaPrivateAccess $directory -Directory
    return $directory
}

function Read-NumaWatchJson([string]$Path) {
    Assert-NumaPath $Path
    if (![IO.File]::Exists($Path)) { return }
    if ((Get-Item -LiteralPath $Path).Length -gt 16384) { throw 'Oversize supervisor record.' }
    return [IO.File]::ReadAllText($Path) | ConvertFrom-Json
}

function Write-NumaWatchJson([string]$Path,$Record) {
    Assert-NumaPath $Path
    $temp = "$Path.$([Guid]::NewGuid().ToString('N')).tmp"
    Assert-NumaPath $temp
    try {
        [IO.File]::WriteAllText($temp,($Record | ConvertTo-Json -Depth 5 -Compress),$numaUtf8)
        for ($i=0; ; $i++) {
            try {
                if ([IO.File]::Exists($Path)) { [IO.File]::Replace($temp,$Path,[NullString]::Value) }
                else { [IO.File]::Move($temp,$Path) }
                break
            } catch [IO.IOException] {
                if ($i -ge 3 -or ($_.Exception.GetBaseException().HResult -band 0xffff) -ne 32) { throw }
                Start-Sleep -Milliseconds 50
            }
        }
    } finally { [IO.File]::Delete($temp) }
}

function Start-NumaWatch([ValidateSet('reader','home','chapter','review','inference','llama')]$Kind,
    $Reader,[ValidateSet('Debug','Release')]$Configuration='Debug') {
    [void](Get-NumaWatchDirectory)
    $scriptFile = Join-Path $PSScriptRoot 'Watch-Numa.ps1'
    $shellName = if ($PSVersionTable.PSVersion.Major -ge 6) { 'pwsh.exe' } else { 'powershell.exe' }
    $arguments = @('-NoProfile','-NonInteractive','-File',$scriptFile,'-HostKind',$Kind,'-Configuration',$Configuration,'-Observe')
    if ($Reader) {
        $arguments += @('-ProcessId',"$($Reader.Id)",'-StartTicks',$Reader.StartTime.ToUniversalTime().Ticks.ToString())
    }
    $info = New-NumaProcess (Join-Path $PSHOME $shellName) $arguments
    # Neither a monitor nor its children may share the invoking console's
    # input/output handles. No database or gateway key appears in argv.
    $info.RedirectStandardInput = $true
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    $monitor = Start-NumaProcess $info
    $monitor.Dispose()
}

function Set-NumaWatchState($Watch,[string]$State,[string]$Kind,[Nullable[int]]$RecoveryMs=$null) {
    $now = [DateTimeOffset]::UtcNow.ToString('O')
    $record = $Watch.Record
    if ($Kind) {
        $event = [ordered]@{At=$now;Kind=$Kind;RecoveryMs=$RecoveryMs}
        $record.Events = @($event)+@($record.Events | Select-Object -First 23)
    }
    $record.State = $State
    $record.HeartbeatUtc = $now
    Write-NumaWatchJson $Watch.File $record
}

function Test-NumaWatchStop($Watch) {
    $request = Read-NumaWatchJson $Watch.Stop
    return ($request -and $request.Session -ceq $Watch.Record.Session)
}

function Test-NumaSameGeneration($Expected,$Actual) {
    return ($Actual -and $Actual.process -eq $Expected.process -and
        $Actual.started -eq $Expected.started -and $Actual.slot -eq $Expected.slot -and
        $Actual.address -eq $Expected.address -and $Actual.hostname -eq $Expected.hostname -and
        $Actual.certificate -eq $Expected.certificate -and $Actual.trustedCertificate -eq $Expected.trustedCertificate)
}

function Get-NumaWatchFingerprint([string]$Dll,[string]$Root) {
    Assert-NumaPath $Dll $Root
    if (![IO.File]::Exists($Dll)) { throw 'Build the selected Numa executable before supervision.' }
    return (Get-FileHash -LiteralPath $Dll -Algorithm SHA256).Hash
}

function Get-NumaWatchDatabase {
    # Recovery never provisions, changes ports or starts/stops a database.
    Select-NumaPort -StopOnly
    if (!(Get-NumaPostmaster)) { throw 'The verified Numa server is unavailable.' }
    Get-NumaPassword 'pg-app.txt'
}

function Restart-NumaWatchedReader($Watch) {
    # The caller holds launcher.lock. Do not adopt a newer manual launch.
    $expected = $Watch.Owner
    $current = Get-NumaWebRecord
    if (!(Test-NumaSameGeneration $expected $current)) { return }
    if ((Get-Process -Id $expected.process -ErrorAction SilentlyContinue) -or
        @(Get-NumaListeners $numaWebPort).Count) { throw 'Reader ownership changed.' }
    $dll = Get-NumaReaderDll $expected.slot
    if ((Get-NumaWatchFingerprint $dll $numaRuntime) -ne $Watch.Hash) { throw 'Reader runtime changed.' }
    $password = Get-NumaWatchDatabase
    if ($Watch.Record.Host -eq 'home') {
        $network = Get-NumaHomeNetwork $expected.address
        if ($network.Address -ne $expected.address) { throw 'Home address changed.' }
        $plan = New-NumaHomeLaunch $dll $expected.address $password -Recovery
        if ($plan.Thumbprint -ne $expected.certificate -or
            $plan.Trusted.Hostname -ne $expected.hostname -or $plan.Trusted.Thumbprint -ne $expected.trustedCertificate) {
            throw 'The TV identity has changed.'
        }
        $info = $plan.Info
    } else { $info = New-NumaReaderLaunch $dll $password }
    if (@(Get-NumaListeners $numaWebPort).Count -or (Test-NumaWatchStop $Watch)) { return }
    $child = Start-NumaProcess $info
    [void]$child.Handle
    $current.process = $child.Id
    $current.started = $child.StartTime.ToUniversalTime().Ticks.ToString()
    Write-NumaWebRecord $current
    $Watch.Owner = $current
    return $child
}

function Start-NumaWatchedWorker($Watch) {
    $kind = $Watch.Record.Host
    $app = if ($kind -eq 'inference') { 'Numa.Inference' } else { 'Numa.Worker' }
    $project = Join-Path $numaRoot "src\$app"
    $dll = Join-Path $project "bin\$($Watch.Configuration)\net11.0\$app.dll"
    $hash = Get-NumaWatchFingerprint $dll $project
    if ($Watch.Hash -and $Watch.Hash -ne $hash) { throw 'Worker build changed.' }
    $Watch.Hash = $hash
    # This launcher starts standalone workers only. A matching manual
    # process, even from a different output slot, cannot be adopted.
    $peers = Get-CimInstance Win32_Process -Filter "Name='dotnet.exe' OR Name='$app.exe' OR Name='Numa.Web.exe'"
    foreach ($peer in $peers) {
        if (!$peer.CommandLine -or ($peer.CommandLine.IndexOf($numaRoot,[StringComparison]::OrdinalIgnoreCase) -lt 0 -and
            $peer.CommandLine -notmatch '(?i)\s+"?(?:\.\\)?Numa\.(?:Worker|Inference|Web)\.dll"?(?:\s|$)')) { continue }
        if (($kind -eq 'inference' -and $peer.CommandLine -match '(?i)Numa\.Inference\.(exe|dll)') -or
            ($kind -ne 'inference' -and $peer.CommandLine -match "(?i)--$kind-worker(?:\s|`"|$)") -or
            ($kind -eq 'chapter' -and $peer.CommandLine -match '(?i)Numa\.Worker\.(exe|dll)' -and
             $peer.CommandLine -notmatch '--review-worker')) { throw 'A matching worker already exists.' }
    }
    $arguments = @($dll)
    $vars = @{NUMA_WORKER_CHANNEL=$Watch.Channel}
    if ($kind -eq 'inference') {
        $port = [int]$env:Numa__Ai__Inference__Port
        if ($port -lt 1024 -or $port -gt 65535 -or $port -in 5432,5088,5443 -or @(Get-NumaListeners $port).Count) {
            throw 'The configured inference port is unavailable.'
        }
    } else {
        $password = Get-NumaWatchDatabase
        $vars.DOTNET_ENVIRONMENT = 'Development'
        $vars.DOTNET_CONTENTROOT = $numaWebProject
        $vars.Numa__Data__Path = $numaExternal
        $vars.Numa__Database__ConnectionString = "Host=127.0.0.1;Port=$numaPort;Database=$numaDb;Username=$numaApp;Password=$password;SSL Mode=Disable"
        $arguments += "--$kind-worker"
    }
    $info = New-NumaProcess (Get-Command dotnet.exe).Source $arguments $vars
    foreach ($key in @($info.EnvironmentVariables.Keys)) {
        if ($key -match '^(OPENROUTER_|ELEVENLABS_|STRIPE_|NUMA__(STRIPE__|AI__APIKEY))') { $info.EnvironmentVariables.Remove($key) }
    }
    [void]$Watch.Pulse.Reset()
    $proc = Start-NumaProcess $info
    [void]$proc.Handle
    return $proc
}

function Test-NumaWatchHealth($Watch) {
    if ($Watch.Record.Host -eq 'llama') { return Test-NumaLlamaHealth }
    if ($Watch.Pulse) { return $Watch.Pulse.WaitOne(0) }
    # An HTTP timeout signals degraded health only. Never kill a live host.
    $alive = Test-NumaHeartbeatEndpoint 'live'
    # A Development reader can still be waiting for profile selection.
    $Watch.DependencyFailed = $alive -and $Watch.Record.Host -eq 'home' -and !(Test-NumaHeartbeatEndpoint 'ready')
    return $alive
}

function Test-NumaHeartbeatEndpoint([ValidateSet('live','ready')]$Probe) {
    $request = [Net.HttpWebRequest]::Create("http://127.0.0.1:$numaWebPort/health/$Probe")
    $request.AllowAutoRedirect = $false
    $request.Proxy = $null
    $request.Method = 'HEAD'
    $request.Timeout = 2000
    try {
        $response = $request.GetResponse()
        try { return $response.StatusCode -eq 200 }
        finally { $response.Dispose() }
    } catch [Net.WebException] {
        if ($_.Exception.Response) { $_.Exception.Response.Dispose() }
        return $false
    }
}

function Invoke-NumaWatchLoop($Watch,$Process,[int]$PollMs=5000) {
    # Keep the original process handle open. Waiting on a PID alone would
    # confuse a recycled identifier with the host this launcher verified.
    [void]$Process.Handle
    $attempts = 0
    $misses = 0
    $outage = $null
    $stable = [Diagnostics.Stopwatch]::StartNew()
    $Watch.Record.Process = $Process.Id
    Set-NumaWatchState $Watch 'Recovering' 'Attached'
    try {
        while ($true) {
            if (Test-NumaWatchStop $Watch) {
                if ($Watch.Shutdown -and !$Process.HasExited) {
                    [void]$Watch.Shutdown.Set()
                    if (!$Process.WaitForExit(30000)) {
                        Set-NumaWatchState $Watch 'Unresponsive' 'Shutdown delayed'
                        return
                    }
                }
                Set-NumaWatchState $Watch 'Stopped' 'Monitor stopped'
                return
            }
            if (!$Process.WaitForExit($PollMs)) {
                $good = Test-NumaWatchHealth $Watch
                if ($good -and $Watch.DependencyFailed) {
                    $misses = 0
                    $event = if ($Watch.Record.State -ne 'Degraded') { 'Readiness delayed' }
                    Set-NumaWatchState $Watch 'Degraded' $event
                    continue
                }
                if ($good) {
                    if ($misses) { $stable.Restart() }
                    $misses = 0
                    if ($stable.Elapsed.TotalMinutes -ge 5) { $attempts = 0 }
                    if ($outage) {
                        $ms = [int][Math]::Min([int]::MaxValue, $outage.ElapsedMilliseconds)
                        Set-NumaWatchState $Watch 'Healthy' 'Recovered' $ms
                        $outage = $null
                    } else { Set-NumaWatchState $Watch 'Healthy' }
                } else {
                    $misses++
                    $state = if ($misses -ge 3) { 'Unresponsive' } else { 'Degraded' }
                    $event = if ($state -ne $Watch.Record.State) { 'Heartbeat missed' }
                    Set-NumaWatchState $Watch $state $event
                }
                continue
            }
            # Normal .NET shutdown includes closing the last local browser
            # tab after its reconnect grace. Do not resurrect that session.
            if ($Process.ExitCode -eq 0) {
                Set-NumaWatchState $Watch 'Stopped' 'Clean exit'
                return
            }
            $llama = $Watch.Record.Host -eq 'llama'
            if (($llama -and !(Test-LlamaGeneration $Watch)) -or
                (!$llama -and !$Watch.Pulse -and !(Test-NumaSameGeneration $Watch.Owner (Get-NumaWebRecord)))) {
                Set-NumaWatchState $Watch 'Stopped' 'Launcher replaced or stopped host'
                return
            }
            if (!$outage) { $outage = [Diagnostics.Stopwatch]::StartNew() }
            Set-NumaWatchState $Watch 'Recovering' 'Unexpected exit'
            $next = $null
            while (!$next -and $attempts -lt 3) {
                $delay = @(2,5,15)[$attempts++]
                Start-Sleep -Milliseconds ([Math]::Min($PollMs,1000)*$delay)
                try {
                    $lease = Enter-NumaLock -WaitSeconds 10
                    try {
                        if (Test-NumaWatchStop $Watch) {
                            Set-NumaWatchState $Watch 'Stopped' 'Monitor stopped'
                            return
                        }
                        if ($Watch.Pulse) { $next = Start-NumaWatchedWorker $Watch }
                        else {
                            $next = if ($llama) { Restart-NumaWatchedLlama $Watch } else { Restart-NumaWatchedReader $Watch }
                            if (!$next) {
                                Set-NumaWatchState $Watch 'Stopped' 'Launcher replaced or stopped host'
                                return
                            }
                        }
                    } finally { $lease.Dispose() }
                } catch {
                    Set-NumaWatchState $Watch 'Recovering' 'Restart deferred'
                }
            }
            if (!$next) {
                Set-NumaWatchState $Watch 'Unavailable' 'Restart limit reached'
                return
            }
            $Process.Dispose()
            $Process = $next
            $Watch.Record.Process = $Process.Id
            $Watch.Record.Restarts++
            $misses = 0
            $stable.Restart()
            Set-NumaWatchState $Watch 'Recovering' 'Restarted'
        }
    } finally { $Process.Dispose() }
}
