[CmdletBinding()]
param([switch]$DatabaseOnly, [switch]$Background, [int]$DatabasePort = 0, [switch]$RestartReader,
    [switch]$Status)

$ErrorActionPreference = 'Stop'
$numaRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
. (Join-Path $PSScriptRoot 'Numa-DataPath.ps1')
$numaExternal = Get-NumaDataRoot $numaRoot
$numaLocal = Join-Path $numaRoot 'local'
$numaData = Join-Path $numaLocal 'postgres'
$numaMarker = Join-Path $numaLocal 'postgres-owner.json'
$numaWebMarker = Join-Path $numaLocal 'reader-process.json'
$numaWebProject = Join-Path $numaRoot 'src\Numa.Web'
$numaRuntime = Join-Path $numaLocal 'reader-runtime'
$numaDiagnostics = Join-Path $numaExternal 'local\reading-diagnostics'
$numaSecrets = Join-Path $numaLocal 'credentials'
# A 32-bit Windows PowerShell host redirects ProgramFiles to Program Files (x86).
# The cluster and its ownership checks must use the same native PostgreSQL tools.
$numaProgramFiles = if ($env:ProgramW6432) { $env:ProgramW6432 } else { $env:ProgramFiles }
$numaBin = Join-Path $numaProgramFiles 'PostgreSQL\18\bin'
$numaPort = 55432
$numaWebPort = 5088
$numaUrl = "http://127.0.0.1:$numaWebPort"
$numaAdmin = 'numa_bootstrap'
$numaApp = 'numa_reader_app'
$numaDb = 'numa_reader_dev'
$numaSid = [Security.Principal.WindowsIdentity]::GetCurrent().User
$numaUtf8 = [Text.UTF8Encoding]::new($false)

function Assert-NumaPath([string]$Path, [string]$Boundary = $numaLocal) {
    $full = [IO.Path]::GetFullPath($Path)
    if (!$full.StartsWith($Boundary + '\', [StringComparison]::OrdinalIgnoreCase) -and $full -ne $Boundary) {
        throw "Expected a path under the Numa local directory."
    }
    for ($check = $full; $check -and $check -ne $numaRoot; $check = [IO.Path]::GetDirectoryName($check)) {
        if (Test-Path -LiteralPath $check) {
            $item = Get-Item -LiteralPath $check -Force
            if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -or $item.FullName -ne $check) {
                throw "A local path points outside its expected physical location: $check"
            }
        }
    }
}

function Enter-NumaLock([int]$WaitSeconds = 0) {
    Assert-NumaPath $numaLocal
    [void][IO.Directory]::CreateDirectory($numaLocal)
    $lock = Join-Path $numaLocal 'launcher.lock'
    Assert-NumaPath $lock
    $timer = [Diagnostics.Stopwatch]::StartNew()
    while ($true) {
        try { return [IO.File]::Open($lock, 'OpenOrCreate', 'ReadWrite', 'None') }
        catch [IO.IOException] {
            if (($_.Exception.GetBaseException().HResult -band 0xffff) -ne 32) { throw }
            if ($timer.Elapsed.TotalSeconds -ge $WaitSeconds) { throw 'Another Numa launcher holds the startup lock. A leftover lock file alone is harmless.' }
            Start-Sleep -Milliseconds 100
        }
    }
}

function New-NumaProcess([string]$Exe, [string[]]$Arguments, [hashtable]$Variables = @{}) {
    $info = [Diagnostics.ProcessStartInfo]::new()
    $info.FileName = $Exe
    $info.WorkingDirectory = $numaRoot
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.WindowStyle = 'Hidden'
    # All arguments here are fixed switches, ports and Windows paths. SQL and passwords use a private pipe or environment.
    if ($info.PSObject.Properties['ArgumentList']) {
        foreach ($arg in $Arguments) { [void]$info.ArgumentList.Add($arg) }
    } else {
        $quoted = foreach ($arg in $Arguments) {
            if ($arg.Contains('"') -or $arg.EndsWith('\')) { throw 'Unsupported native argument.' }
            '"' + $arg + '"'
        }
        $info.Arguments = $quoted -join ' '
    }
    foreach ($key in @($info.EnvironmentVariables.Keys)) {
        if ($key -like 'PG*' -or $key -like 'NUMA__DATABASE__*') { $info.EnvironmentVariables.Remove($key) }
    }
    foreach ($key in $Variables.Keys) { $info.EnvironmentVariables[$key] = $Variables[$key] }
    return $info
}

function Start-NumaProcess([Diagnostics.ProcessStartInfo]$Info) {
    try { return [Diagnostics.Process]::Start($Info) }
    catch {
        # Arguments and environment can contain private database configuration.
        throw "Cannot start '$($Info.FileName)' in '$($Info.WorkingDirectory)'. $($_.Exception.GetBaseException().Message)"
    }
}

function Invoke-PgTool([string]$Name, [string[]]$Arguments, [hashtable]$Variables = @{}, [string]$InputText = '') {
    $Variables['LC_ALL'] = 'C'
    $info = New-NumaProcess (Join-Path $numaBin ($Name + '.exe')) $Arguments $Variables
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    $info.RedirectStandardInput = $true
    $proc = Start-NumaProcess $info
    try {
        $stdout = $proc.StandardOutput.ReadToEndAsync()
        $stderr = $proc.StandardError.ReadToEndAsync()
        if ($InputText) { $proc.StandardInput.WriteLine($InputText) }
        $proc.StandardInput.Close()
        $proc.WaitForExit()
        $message = $stderr.GetAwaiter().GetResult()
        $result = $stdout.GetAwaiter().GetResult()
        if ($proc.ExitCode -ne 0) {
            if ($Name -eq 'psql') { throw "Numa SQL provisioning failed (psql exit $($proc.ExitCode))." }
            throw "$Name failed: $message $result"
        }
        return $result.Trim()
    } finally { $proc.Dispose() }
}

function Get-NumaListeners([int]$Port) {
    try {
        $active = [Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners()
        if ($active | Where-Object Port -eq $Port) {
            return @(Get-NetTCPConnection -State Listen -LocalPort $Port -ErrorAction Stop)
        }
    } catch {
        throw "Cannot inspect Windows TCP listeners on port $Port in this session. Port ownership is unknown. $($_.Exception.GetBaseException().Message)"
    }
}

function Start-NumaPostmaster {
    $log = Join-Path $numaLocal 'postgres.log'
    $outLog = Join-Path $numaLocal 'pgctl-start.out'
    $errLog = Join-Path $numaLocal 'pgctl-start.err'
    foreach ($path in @($log, $outLog, $errLog)) { Assert-NumaPath $path }
    # A detached Windows postmaster can retain an inherited pipe. Redirect to files and wait for
    # the pg_ctl process itself, never for the server process it intentionally leaves running.
    $argsText = 'start -D "{0}" -l "{1}" -w -t 40 -o "-h 127.0.0.1 -p {2}"' -f $numaData,$log,$numaPort
    $control = Start-Process -FilePath (Join-Path $numaBin 'pg_ctl.exe') -ArgumentList $argsText -WorkingDirectory $numaRoot -WindowStyle Hidden -PassThru -RedirectStandardOutput $outLog -RedirectStandardError $errLog
    try {
        # Windows PowerShell can lose the exit code unless it opens the process handle before waiting.
        [void]$control.Handle
        if (!$control.WaitForExit(45000) -or $control.ExitCode -ne 0) { throw "Numa PostgreSQL did not start. See $log." }
    } finally { $control.Dispose() }
}

function Get-NumaSystemId {
    $details = Invoke-PgTool 'pg_controldata' @('-D', $numaData)
    if ($details -notmatch '(?im)^Database system identifier:\s*(\d+)\s*$') { throw 'Could not verify the PostgreSQL system identifier.' }
    return $Matches[1]
}

function Test-NumaBind([int]$Port) {
    $probe = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, $Port)
    try { $probe.Start(); return $true }
    catch {
        if ($_.Exception.GetBaseException().SocketErrorCode -eq [Net.Sockets.SocketError]::AccessDenied) { return $false }
        throw
    } finally { $probe.Stop() }
}

function Select-NumaPort([int]$Requested = 0, [switch]$StopOnly) {
    Assert-NumaPath $numaMarker
    $record = $null
    if (Test-Path -LiteralPath $numaMarker -PathType Leaf) {
        $record = Get-Content -Raw -LiteralPath $numaMarker | ConvertFrom-Json
        $script:numaPort = [int]$record.port
    }
    if ($numaPort -lt 1024 -or $numaPort -gt 65535 -or $numaPort -in 5432,$numaWebPort) { throw 'Invalid stored Numa database port.' }
    if ($record) { [void](Get-NumaOwnership) }
    if ($StopOnly) { return }
    if ($Requested -and ($Requested -lt 1024 -or $Requested -gt 65535 -or $Requested -in 5432,$numaWebPort)) {
        throw 'Choose a dedicated nonprivileged database port distinct from 5432 and the reader port.'
    }
    if (@(Get-NumaListeners $numaPort).Count) {
        if (!$record) { throw "Database port $numaPort already belongs to another process." }
        [void](Get-NumaPostmaster)
        if ($Requested -and $Requested -ne $numaPort) { throw 'Stop the verified Numa cluster before changing its port.' }
        return
    }
    $selected = if ($Requested) { $Requested } else { $numaPort }
    if (@(Get-NumaListeners $selected).Count) { throw "Port $selected already belongs to another process." }
    if (!(Test-NumaBind $selected)) {
        if ($selected -ne 55432 -or $Requested) { throw "Windows reserves TCP port $selected. Choose another dedicated -DatabasePort." }
        $selected = 15432
        if (@(Get-NumaListeners $selected).Count -or !(Test-NumaBind $selected)) { throw 'Default port is reserved and fallback port 15432 is unavailable.' }
        Write-Host 'Windows reserves port 55432. Using dedicated Numa port 15432.'
    }
    if ($record -and $selected -ne $numaPort) {
        if (Test-Path -LiteralPath (Join-Path $numaData 'postmaster.pid')) { throw 'A postmaster PID file remains. Refusing to change the database port.' }
        $record.port = $selected
        [IO.File]::WriteAllText($numaMarker, ($record | ConvertTo-Json), $numaUtf8)
    }
    $script:numaPort = $selected
}

function Get-NumaOwnership {
    Assert-NumaPath $numaMarker
    Assert-NumaPath $numaData
    if (!(Test-Path -LiteralPath $numaMarker -PathType Leaf)) { throw 'The cluster has no Numa ownership marker.' }
    $marker = Get-Content -Raw -LiteralPath $numaMarker | ConvertFrom-Json
    if ($marker.project -ne $numaRoot -or $marker.data -ne $numaData -or $marker.sid -ne $numaSid.Value -or
        $marker.port -ne $numaPort -or $marker.systemId -ne (Get-NumaSystemId)) {
        throw 'Numa cluster ownership does not match the project, account, port and PGDATA.'
    }
    return $marker
}

function Get-NumaPostmaster {
    [void](Get-NumaOwnership)
    $portRows = @(Get-NumaListeners $numaPort)
    if ($portRows.Count -eq 0) { return $null }
    $pidPath = Join-Path $numaData 'postmaster.pid'
    Assert-NumaPath $pidPath
    if (!(Test-Path -LiteralPath $pidPath -PathType Leaf)) { throw "Port $numaPort belongs to another process." }
    $lines = [IO.File]::ReadAllLines($pidPath)
    if ($lines.Count -lt 6 -or $lines[0] -notmatch '^\d+$' -or [IO.Path]::GetFullPath($lines[1]) -ne $numaData -or
        $lines[3] -ne "$numaPort" -or $lines[5] -ne '127.0.0.1') { throw 'The live cluster PID file does not describe the Numa loopback instance.' }
    $pgPid = [int]$lines[0]
    foreach ($row in $portRows) {
        if ($row.LocalAddress -ne '127.0.0.1' -or $row.OwningProcess -ne $pgPid) { throw "A foreign process is using port $numaPort." }
    }
    $live = Get-CimInstance Win32_Process -Filter "ProcessId = $pgPid"
    if (!$live -or $live.ExecutablePath -ne (Join-Path $numaBin 'postgres.exe') -or
        (Invoke-CimMethod -InputObject $live -MethodName GetOwnerSid).Sid -ne $numaSid.Value) {
        throw 'Postmaster executable or process owner does not match.'
    }
    if ($live.CommandLine -notmatch '(?i)(?:^|\s)-D\s+(?:"([^"]+)"|(\S+))') { throw 'Cannot identify live postmaster PGDATA.' }
    $observedData = if ($Matches[1]) { $Matches[1] } else { $Matches[2] }
    if ([IO.Path]::GetFullPath($observedData) -ne $numaData) { throw 'Live postmaster uses different PGDATA.' }
    return $pgPid
}

function Set-NumaPrivateAccess([string]$Path, [switch]$Directory) {
    $current = Get-Acl -LiteralPath $Path
    $rules = @($current.GetAccessRules($true, $true, [Security.Principal.SecurityIdentifier]))
    if ($current.AreAccessRulesProtected -and $current.GetOwner([Security.Principal.SecurityIdentifier]) -eq $numaSid -and
        $rules.Count -eq 1 -and $rules[0].IdentityReference -eq $numaSid -and
        $rules[0].FileSystemRights -eq [Security.AccessControl.FileSystemRights]::FullControl -and $rules[0].AccessControlType -eq 'Allow') { return }
    if ($Directory) {
        $acl = [Security.AccessControl.DirectorySecurity]::new()
        $inheritance = [Security.AccessControl.InheritanceFlags]'ContainerInherit, ObjectInherit'
    } else {
        $acl = [Security.AccessControl.FileSecurity]::new()
        $inheritance = [Security.AccessControl.InheritanceFlags]::None
    }
    $acl.SetOwner($numaSid)
    $acl.SetAccessRuleProtection($true, $false)
    $rule = [Security.AccessControl.FileSystemAccessRule]::new($numaSid, 'FullControl', $inheritance, 'None', 'Allow')
    $acl.AddAccessRule($rule)
    $item = Get-Item -LiteralPath $Path -Force
    if ($PSVersionTable.PSVersion.Major -ge 6) { [IO.FileSystemAclExtensions]::SetAccessControl($item, $acl) }
    else { $item.SetAccessControl($acl) }
}

function Get-NumaPassword([string]$FileName, [switch]$Create) {
    $path = Join-Path $numaSecrets $FileName
    Assert-NumaPath $path
    if (!(Test-Path -LiteralPath $path -PathType Leaf)) {
        if (!$Create) { throw "Missing Numa credential file $FileName." }
        $bytes = [byte[]]::new(32)
        $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
        try { $rng.GetBytes($bytes) } finally { $rng.Dispose() }
        $secret = [BitConverter]::ToString($bytes).Replace('-', '').ToLowerInvariant()
        [IO.File]::WriteAllText($path, $secret, $numaUtf8)
    }
    Set-NumaPrivateAccess $path
    $value = [IO.File]::ReadAllText($path).Trim()
    if ($value -notmatch '^[a-f0-9]{64}$') { throw "Invalid Numa credential file $FileName." }
    return $value
}

function Invoke-NumaSql([string]$Database, [string]$Sql, [string]$AdminPassword, [string]$AppPassword) {
    if (!(Get-NumaPostmaster)) { throw 'The verified Numa server is not listening.' }
    $vars = @{ PGPASSWORD = $AdminPassword; NUMA_TEMP_APP_PASSWORD = $AppPassword; PGCONNECT_TIMEOUT = '4'; PGSSLMODE = 'disable' }
    return Invoke-PgTool 'psql' @('-X', '-w', '-qAt', '-v', 'ON_ERROR_STOP=1', '-h', '127.0.0.1', '-p', "$numaPort",
        '-U', $numaAdmin, '-d', $Database, '-f', '-') $vars $Sql
}

function Start-NumaDatabase {
    if (!(Test-Path -LiteralPath (Join-Path $numaBin 'pg_ctl.exe'))) { throw 'Install PostgreSQL 18 Windows binaries under Program Files.' }
    Assert-NumaPath $numaMarker
    Assert-NumaPath $numaData
    $fresh = !(Test-Path -LiteralPath $numaMarker)
    if ($fresh -and ((Test-Path -LiteralPath $numaData) -or @(Get-NumaListeners $numaPort).Count)) {
        throw "Numa cannot initialize: PGDATA already exists without its marker or port $numaPort is in use."
    }
    if (!$fresh) { [void](Get-NumaOwnership) }
    Assert-NumaPath $numaSecrets
    [void][IO.Directory]::CreateDirectory($numaSecrets)
    Set-NumaPrivateAccess $numaSecrets -Directory
    $adminPassword = Get-NumaPassword 'pg-bootstrap.txt' -Create:$fresh
    $appPassword = Get-NumaPassword 'pg-app.txt' -Create:$fresh
    if ($fresh) {
        $pwFile = Join-Path $numaSecrets 'pg-bootstrap.txt'
        [void](Invoke-PgTool 'initdb' @('-D', $numaData, '-U', $numaAdmin, "--pwfile=$pwFile", '--encoding=UTF8', '--locale=C',
            '--auth-host=scram-sha-256', '--auth-local=scram-sha-256', '-c', 'listen_addresses=127.0.0.1', '-c', "port=$numaPort"))
        $marker = @{ project = $numaRoot; data = $numaData; port = $numaPort; sid = $numaSid.Value; systemId = Get-NumaSystemId }
        [IO.File]::WriteAllText($numaMarker, ($marker | ConvertTo-Json), $numaUtf8)
    }
    if ($DatabaseOnly) { [Console]::WriteLine("numa:connect") }
    Set-NumaPrivateAccess $numaData -Directory
    if (!(Get-NumaPostmaster)) {
        Start-NumaPostmaster
    }

    if ($DatabaseOnly) { [Console]::WriteLine("numa:access") }
    $provision = @'
SET log_statement = 'none';
SET log_min_error_statement = 'panic';
\getenv app_password NUMA_TEMP_APP_PASSWORD
SELECT 'CREATE ROLE numa_reader_app LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS'
 WHERE NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname='numa_reader_app') \gexec
ALTER ROLE numa_reader_app NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS LOGIN PASSWORD :'app_password';
SELECT 'CREATE DATABASE numa_reader_dev OWNER numa_bootstrap'
 WHERE NOT EXISTS (SELECT 1 FROM pg_database WHERE datname='numa_reader_dev') \gexec
REVOKE ALL ON DATABASE numa_reader_dev FROM PUBLIC, numa_reader_app;
GRANT CONNECT ON DATABASE numa_reader_dev TO numa_reader_app;
'@
    [void](Invoke-NumaSql 'postgres' $provision $adminPassword $appPassword)
    $schema = @'
REVOKE ALL ON SCHEMA public FROM PUBLIC, numa_reader_app;
CREATE SCHEMA IF NOT EXISTS numa_reader AUTHORIZATION numa_reader_app;
ALTER ROLE numa_reader_app IN DATABASE numa_reader_dev SET search_path = numa_reader,pg_catalog;
SELECT CASE WHEN
 (SELECT pg_get_userbyid(datdba)='numa_bootstrap' FROM pg_database WHERE datname=current_database())
 AND (SELECT pg_get_userbyid(nspowner)='numa_reader_app' FROM pg_namespace WHERE nspname='numa_reader')
 AND NOT EXISTS (SELECT 1 FROM pg_auth_members m JOIN pg_roles r ON r.oid=m.member WHERE r.rolname='numa_reader_app')
 AND NOT has_database_privilege('numa_reader_app',current_database(),'CREATE')
 AND NOT has_database_privilege('numa_reader_app',current_database(),'TEMP')
 THEN 'numa-permissions-ok' ELSE 'unexpected-permissions' END;
'@
    $result = Invoke-NumaSql $numaDb $schema $adminPassword $appPassword
    if ($result -ne 'numa-permissions-ok') { throw 'The application role or schema does not match the Numa privilege boundary.' }
    if ($DatabaseOnly) { [Console]::WriteLine("numa:memory") }
    $vectors = [IO.File]::ReadAllText((Join-Path $numaRoot 'infra\postgres\memory-vectors.sql'))
    [void](Invoke-NumaSql $numaDb $vectors $adminPassword $appPassword)
    Write-Host "Numa PostgreSQL is ready on 127.0.0.1:$numaPort."
    return $appPassword
}

. (Join-Path $PSScriptRoot 'Numa-Reader.ps1')
. (Join-Path $PSScriptRoot 'Numa-Supervision.ps1')

function Get-NumaWebProcess([string]$HomeAddress) {
    $rows = @(Get-NumaListeners $numaWebPort)
    $record = Get-NumaWebRecord
    if (!$record) {
        if ($rows.Count) { throw "A foreign process is using reader port $numaWebPort." }
        return $null
    }
    $webPid = [int]$record.process
    $proc = Get-Process -Id $webPid -ErrorAction SilentlyContinue
    if (!$proc -or $proc.StartTime.ToUniversalTime().Ticks.ToString() -ne $record.started) {
        if ($rows.Count) { throw "Reader port $numaWebPort is owned by a different process." }
        return $null
    }
    $live = Get-CimInstance Win32_Process -Filter "ProcessId = $webPid"
    $expectedDll = Get-NumaReaderDll $record.slot
    $command = '^\s*(?:"[^"]+"|\S+)\s+"?' + [regex]::Escape($expectedDll) + '"?(?:\s|$)'
    if (!$live -or $live.ExecutablePath -ne (Get-Command dotnet.exe).Source -or
        $live.CommandLine -notmatch $command -or
        (Invoke-CimMethod -InputObject $live -MethodName GetOwnerSid).Sid -ne $numaSid.Value) { throw 'Reader PID does not match the Numa application.' }
    foreach ($row in $rows) {
        if ($row.OwningProcess -ne $webPid -or ($row.LocalAddress -ne '127.0.0.1' -and
            (!$HomeAddress -or $row.LocalAddress -ne $HomeAddress))) { throw "A foreign process is using reader port $numaWebPort." }
    }
    return $proc
}

function Stop-NumaWeb($Reader) {
    if (!$Reader.HasExited) { $Reader.Kill() }
    $Reader.WaitForExit()
    Remove-NumaWebRecord $Reader.Id
    $journal = Join-Path $numaDiagnostics 'reader.jsonl'
    Assert-NumaPath $journal $numaExternal
    if (Test-Path -LiteralPath $journal -PathType Leaf) {
        $event = @{ schema = 1; utc = [DateTimeOffset]::UtcNow.ToString('O'); pid = $Reader.Id; kind = 'host-launcher-stop'; data = @{} }
        [IO.File]::AppendAllText($journal, (($event | ConvertTo-Json -Compress) + [Environment]::NewLine), $numaUtf8)
    }
    Write-Host 'Stopped the Numa reader.'
}

function New-NumaReaderLaunch([string]$Dll, [string]$Password) {
    $vars = @{
        'Numa__Database__ConnectionString' = "Host=127.0.0.1;Port=$numaPort;Database=$numaDb;Username=$numaApp;Password=$Password;SSL Mode=Disable"
        'ASPNETCORE_ENVIRONMENT' = 'Development'
        'Numa__StopAfterLastTab' = 'true'
        'Numa__DeviceProfiles' = 'true'
        'Numa__Data__Path' = $numaExternal
        'Numa__Diagnostics__Directory' = $numaDiagnostics
    }
    foreach ($path in @($numaDiagnostics, (Join-Path $numaDiagnostics 'reader.jsonl'), (Join-Path $numaDiagnostics 'reader.previous.jsonl'))) {
        Assert-NumaPath $path $numaExternal
    }
    $info = New-NumaProcess (Get-Command dotnet.exe).Source @($dll, '--urls', $numaUrl, '--contentRoot', $numaWebProject) $vars
    $info.WorkingDirectory = $numaWebProject
    return $info
}

function Start-NumaWeb([string]$Password) {
    $already = Get-NumaWebProcess
    if ($already -and !$RestartReader) { Write-Host "Numa reader is running at $numaUrl (dotnet PID $($already.Id))"; return $already }
    $prior = Get-NumaWebRecord
    $slot = if ($prior.slot -eq 'a') { 'b' } else { 'a' }
    # The original launcher ran directly from Debug. Migrate it using the
    # existing x64 solution output so a build failure leaves it running.
    $legacy = $already -and !$prior.slot
    Build-NumaReader -UseX64:$legacy
    $dll = Copy-NumaReaderRuntime -Slot $slot -UseX64:$legacy
    $info = New-NumaReaderLaunch $dll $Password
    $current = Get-NumaWebProcess
    if ($current) {
        if (!$already -or $current.Id -ne $already.Id -or $current.StartTime -ne $already.StartTime) { throw 'The reader changed during the build.' }
        Stop-NumaWeb $current
    }
    $reader = Start-NumaProcess $info
    $ready = $false
    try {
        Write-NumaWebRecord @{ project=$numaRoot; process=$reader.Id; started=$reader.StartTime.ToUniversalTime().Ticks.ToString(); sid=$numaSid.Value; url=$numaUrl; slot=$slot }
        Wait-NumaReaderReady $reader
        $ready = $true
        Write-Host "Numa reader is ready at $numaUrl (dotnet PID $($reader.Id))"
        return $reader
    } finally {
        if (!$ready) {
            # Only the child created above can be cleaned up on failed startup.
            if (!$reader.HasExited) { $reader.Kill(); $reader.WaitForExit() }
            Remove-NumaWebRecord $reader.Id
        }
    }
}

function Wait-NumaReaderReady($Reader) {
    $timeout = [Diagnostics.Stopwatch]::StartNew()
    do {
        if ($reader.HasExited) { throw "Numa reader exited during startup (exit $($reader.ExitCode))." }
        if (@(Get-NumaListeners $numaWebPort).Count) {
            if ((Get-NumaWebProcess).Id -ne $reader.Id) { throw 'Reader ownership changed during startup.' }
            $state = Invoke-RestMethod -Uri "$numaUrl/_numa/startup" -TimeoutSec 12
            if ($state.failed) { throw "Numa reader startup failed at: $($state.message)" }
            # A profile-enabled reader loads the catalogue after sign-in.
            if ($state.ready -or $state.accountsReady) {
                $response = Invoke-WebRequest -UseBasicParsing -Uri "$numaUrl/bookshelf" -TimeoutSec 12
                if ($response.StatusCode -eq 200) { return }
            }
        }
        Start-Sleep -Milliseconds 250
    } while ($timeout.Elapsed.TotalSeconds -lt 90)
    throw 'Numa reader did not become ready in time.'
}

if ($MyInvocation.InvocationName -ne '.') {
    if ($Status) { Show-NumaReaderStatus; return }
    # The manager provisions a private key and preset on first use.
    if (!$DatabaseOnly -and $env:Numa__Ai__Enabled -ne 'false' -and
        $env:Numa__Ai__LocalModels__Enabled -ne 'false' -and
        (Test-Path -LiteralPath (Join-Path $numaRoot 'dependencies\llama.cpp\win-x64\llama-server.exe') -PathType Leaf) -and
        (Test-Path -Path (Join-Path $numaExternal 'local\Models\*\model.json') -PathType Leaf)) {
        try { & (Join-Path $PSScriptRoot 'Numa-Models.ps1') Start | Out-Host }
        catch { Write-Warning 'The local model router could not start. Check scripts/Numa-Models.ps1 Status. Authored reading is available.' }
    }
    $lock = Enter-NumaLock -WaitSeconds 5
    try {
        Select-NumaPort -Requested $DatabasePort
        $connectionPassword = Start-NumaDatabase
        if (!$DatabaseOnly) {
            $readerProcess = Start-NumaWeb $connectionPassword
            Start-NumaWatch -Kind reader -Reader $readerProcess
        }
    } finally { $lock.Dispose() }
    if (!$DatabaseOnly -and !$Background) { $readerProcess.WaitForExit() }
}
