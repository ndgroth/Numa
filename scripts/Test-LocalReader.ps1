# Windows PowerShell 5.1 and PowerShell 7. No database, compiler or live reader.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Start-Local.ps1') -Background -RestartReader
. (Join-Path $PSScriptRoot 'Numa-Home.ps1')

$tempRoot = (Resolve-Path -LiteralPath ([IO.Path]::GetTempPath())).ProviderPath
$name = 'Numa reader check ' + [Guid]::NewGuid().ToString('N')
$numaRoot = Join-Path $tempRoot $name
$numaLocal = Join-Path $numaRoot 'local'
$numaSecrets = Join-Path $numaLocal 'credentials'
$numaWebMarker = Join-Path $numaLocal 'reader-process.json'
$numaWebProject = Join-Path $numaRoot 'src\Numa.Web'
$numaRuntime = Join-Path $numaLocal 'reader-runtime'
$numaExternal = Join-Path $numaRoot 'data'
$numaDiagnostics = Join-Path $numaExternal 'diagnostics'
$dotnetPath = (Get-Command dotnet.exe).Source

function Assert-ReaderCheck($Condition, [string]$Message) {
    if (!$Condition) { throw $Message }
}

function Assert-ReaderRefusal([string]$Message) {
    $before = $fixture.live
    try { [void](Start-NumaWeb 'fixture' 6>$null) }
    catch {
        if ($_.Exception.Message -notlike $Message) { throw }
        Assert-ReaderCheck (!$before.HasExited -and $fixture.live -eq $before) 'The existing process was touched.'
        return
    }
    throw "Expected a refusal matching $Message"
}

function New-FixtureReader([string]$Dll) {
    $fixture.sequence++
    $proc = [pscustomobject]@{ Id=$fixture.sequence; StartTime=[DateTime]::UtcNow; HasExited=$false; Dll=$Dll }
    $proc | Add-Member ScriptMethod Kill { $this.HasExited = $true }
    $proc | Add-Member ScriptMethod WaitForExit { if (!$this.HasExited) { throw 'Unexpected process wait.' } }
    return $proc
}

# Keep ownership validation, marker I/O, runtime copying and readiness polling real.
function Get-Process($Id) { if ($fixture.live.Id -eq $Id -and !$fixture.live.HasExited) { $fixture.live } }
function Get-NumaListeners($Port) {
    if (!$fixture.live.HasExited) {
        @{ LocalAddress='127.0.0.1'; OwningProcess=($fixture.live.Id + [int]$fixture.foreign) }
        if ($fixture.lan) { @{ LocalAddress=$fixture.lan; OwningProcess=$fixture.live.Id } }
    }
}
function Get-CimInstance {
    @{ ExecutablePath=$dotnetPath; CommandLine=('"{0}" "{1}" --urls {2}' -f $dotnetPath,$fixture.live.Dll,$numaUrl) }
}
function Invoke-CimMethod { @{ Sid=$numaSid.Value } }
function Set-NumaPrivateAccess { }
function Invoke-RestMethod {
    @{ ready=(!$fixture.failStartup -and !$fixture.profiles); accountsReady=$fixture.profiles
       failed=$fixture.failStartup; message='fixture' }
}
function Invoke-WebRequest { @{ StatusCode=200 } }
function New-NumaProcess($Exe, $Arguments, $Variables) {
    if ($fixture.home) {
        return @{ Dll=$Arguments[0]; WorkingDirectory=''; EnvironmentVariables=@{} }
    }
    Assert-ReaderCheck ($Variables.Numa__StopAfterLastTab -eq 'true') 'Reader tab lifetime was not enabled.'
    return @{ Dll=$Arguments[0]; WorkingDirectory='' }
}
function Start-NumaProcess($Info) {
    Assert-ReaderCheck $fixture.live.HasExited 'Started a duplicate reader.'
    if ($fixture.home) { $fixture.settings = $Info.EnvironmentVariables }
    $fixture.live = New-FixtureReader $Info.Dll
    return $fixture.live
}
function Build-NumaReader([switch]$UseX64) {
    if ($fixture.failBuild) { throw 'Simulated build failure.' }
    $config = if ($UseX64) { 'x64\Debug\net11.0' } else { 'Debug\net11.0' }
    $source = Join-Path $numaWebProject "bin\$config"
    $obj = Join-Path $numaWebProject "obj\$config"
    [void][IO.Directory]::CreateDirectory($obj)
    $files = foreach ($file in 'Numa.Web.dll','Numa.Web.runtimeconfig.json','Numa.Web.deps.json',
        'Numa.Web.staticwebassets.runtime.json','SoundData\test.json','runtimes\win-x64\native\test.dll',
        'runtimes\linux-x64\native\test.so','runtimes\win-x64\native\test.lib') {
        $path = Join-Path $source $file
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path))
        [IO.File]::WriteAllText($path, $config)
        $path
    }
    [IO.File]::WriteAllText((Join-Path $source 'unlisted.dll'), 'unlisted')
    [IO.File]::WriteAllLines((Join-Path $obj 'Numa.Web.csproj.FileListAbsolute.txt'), [string[]]$files)
}

function Write-FixtureCertificate([string]$Name, [switch]$Expired, [switch]$PublicOnly) {
    $key = [Security.Cryptography.RSACng]::new(2048)
    try {
        $request = [Security.Cryptography.X509Certificates.CertificateRequest]::new(
            'CN=tv.example.com', $key, [Security.Cryptography.HashAlgorithmName]::SHA256, [Security.Cryptography.RSASignaturePadding]::Pkcs1)
        $names = [Security.Cryptography.X509Certificates.SubjectAlternativeNameBuilder]::new()
        $names.AddDnsName($Name)
        $request.CertificateExtensions.Add($names.Build())
        $usage = [Security.Cryptography.OidCollection]::new()
        [void]$usage.Add([Security.Cryptography.Oid]::new('1.3.6.1.5.5.7.3.1'))
        $request.CertificateExtensions.Add([Security.Cryptography.X509Certificates.X509EnhancedKeyUsageExtension]::new($usage,$false))
        $now = [DateTimeOffset]::UtcNow
        $end = if ($Expired) { $now.AddDays(-1) } else { $now.AddDays(10) }
        $cert = $request.CreateSelfSigned($now.AddDays(-2), $end)
        try {
            $type = if ($PublicOnly) { 'Cert' } else { 'Pfx' }
            [IO.File]::WriteAllBytes($trustedPfx, $cert.Export($type, $trustedPassword))
        } finally { $cert.Dispose() }
    } finally { $key.Dispose() }
}

function Assert-TrustedRefusal([string]$Message) {
    $prior = $fixture.live
    try { [void](Start-NumaHomeReader $fixture.lan 'fixture' $prior 6>$null) }
    catch {
        if ($_.Exception.Message -notlike $Message) { throw }
        Assert-ReaderCheck (!$prior.HasExited -and $fixture.live -eq $prior) 'Invalid configuration interrupted an active reading.'
        return
    }
    throw "Invalid trusted certificate setup was accepted. Expected $Message"
}

function Test-NumaHomeLaunch {
    $fixture.home = $true
    $fixture.lan = '192.168.3.8'
    $numaWebPort = 5443
    $numaUrl = "https://$($fixture.lan):$numaWebPort"
    $numaHome = Join-Path $numaLocal 'home'
    $numaWebMarker = Join-Path $numaHome 'reader-process.json'
    $numaRuntime = Join-Path $numaHome 'reader-runtime'
    $pairingFile = Join-Path $numaHome 'tv-code.txt'
    [void][IO.Directory]::CreateDirectory($numaSecrets)
    $current = Start-NumaHomeReader $fixture.lan 'fixture' $null
    $app = $fixture.settings.Numa__ReaderCookieApplication
    Assert-ReaderCheck ($app -eq "Numa.Home.$((Get-NumaWebRecord).certificate)" -and
        $fixture.settings.AllowedHosts -eq '127.0.0.1;192.168.3.8') 'The IP-only launcher changed its profile identity.'

    $config = Join-Path $numaHome 'trusted.json'
    $trustedPfx = Join-Path $numaHome 'trusted.pfx'
    $trustedPassword = Get-NumaPassword 'tv-trusted-pfx.txt' -Create
    foreach ($invalid in '{"version":1,"hostname":"192.168.3.8"}','{"version":1,"hostname":"*"}',
        '{"version":1,"hostname":"tv.example.com;bad"}','{"version":2,"hostname":"tv.example.com"}',
        '{"version":1,"hostname":"tv.example.com","other":1}', '{"version":1,"hostname":"a.com","hostname":"b.com"}') {
        [IO.File]::WriteAllText($config,$invalid)
        Assert-TrustedRefusal 'Invalid TV hostname*'
    }
    [IO.File]::WriteAllText($config,'{"version":1,"hostname":"tv.example.com"}')
    Assert-TrustedRefusal '*trusted.pfx*'
    Write-FixtureCertificate 'wrong.example.com'
    Assert-TrustedRefusal 'A current server certificate*'
    Write-FixtureCertificate 'tv.example.com' -Expired
    Assert-TrustedRefusal 'A current server certificate*'
    Write-FixtureCertificate 'tv.example.com' -PublicOnly
    Assert-TrustedRefusal 'A current server certificate*'
    Write-FixtureCertificate 'tv.example.com'
    $current = Start-NumaHomeReader $fixture.lan 'fixture' $current 6>$null
    $first = Get-NumaWebRecord
    $envs = $fixture.settings
    Assert-ReaderCheck ($first.url -eq $numaUrl -and $first.hostname -eq 'tv.example.com' -and
        $envs.AllowedHosts -eq '127.0.0.1;192.168.3.8;tv.example.com' -and
        $envs.Kestrel__Endpoints__Reader__Url -eq $numaUrl -and
        $envs.Kestrel__Endpoints__Probes__Url -eq 'http://127.0.0.1:5443' -and
        $envs['Kestrel__Endpoints__Reader__Sni__tv.example.com__Certificate__Path'] -eq $trustedPfx -and
        $envs['Kestrel__Endpoints__Reader__Sni__*__Protocols'] -and
        $envs.Kestrel__Certificates__Default__Path -eq (Join-Path $numaHome 'tv.pfx') -and
        $envs.Numa__ReaderCookieApplication -eq $app) 'Unexpected SNI binding, hostname or cookie settings.'
    [IO.File]::WriteAllText($config,'{ "hostname": "tv.example.com", "version": 1 }')
    Write-FixtureCertificate 'tv.example.com'
    [IO.File]::WriteAllText($pairingFile,'12345678')
    $viewer = [IO.File]::Open($pairingFile,'Open','Read','Read')
    try { $current = Start-NumaHomeReader $fixture.lan 'fixture' $current 6>$null }
    finally { $viewer.Dispose() }
    Assert-ReaderCheck ([IO.File]::ReadAllText($pairingFile) -eq '12345678') 'A restart invalidated a pending TV code.'
    Assert-ReaderCheck ($first.trustedCertificate -and $first.trustedCertificate -ne (Get-NumaWebRecord).trustedCertificate -and
        $fixture.settings.Numa__ReaderCookieApplication -eq $app) 'Certificate renewal must preserve guest profiles.'
    Stop-NumaHomeReader $current 6>$null
    Assert-ReaderCheck (![IO.File]::Exists($pairingFile)) 'Stopping the reader left a pairing code behind.'
}

$fixture = @{ sequence=100; foreign=$false; failStartup=$false; failBuild=$false }
[void](New-Item -ItemType Directory -Path $numaRoot)
try {
    [void][IO.Directory]::CreateDirectory($numaLocal)
    $legacy = $fixture.live = New-FixtureReader (Get-NumaReaderDll '')
    $record = @{ project=$numaRoot; process=$legacy.Id; started=$legacy.StartTime.Ticks.ToString(); sid=$numaSid.Value; url=$numaUrl }
    Write-NumaWebRecord $record
    $fixture.foreign = $true
    Assert-ReaderRefusal '*foreign process*'
    $fixture.foreign = $false
    $fixture.lan = '192.168.3.8'
    Assert-ReaderRefusal '*foreign process*'
    Assert-ReaderCheck ((Get-NumaWebProcess -HomeAddress $fixture.lan).Id -eq $legacy.Id) 'Home listener not recognized.'
    $fixture.lan = $null
    $record.process = $legacy.Id + 1
    Write-NumaWebRecord $record
    Assert-ReaderRefusal '*different process*'
    $record.process = $legacy.Id
    $record.started = '1'
    Write-NumaWebRecord $record
    Assert-ReaderRefusal '*different process*'
    $record.started = $legacy.StartTime.Ticks.ToString()
    Write-NumaWebRecord $record
    $fixture.failBuild = $true
    Assert-ReaderRefusal 'Simulated build failure.'
    $fixture.failBuild = $false

    $first = Start-NumaWeb 'fixture' 6>$null
    Assert-ReaderCheck ($legacy.HasExited -and $first.Dll -eq (Get-NumaReaderDll 'a')) 'Legacy migration failed.'
    # A profile-enabled host accepts sign-in before it can serve the library.
    $fixture.profiles = $true
    $second = Start-NumaWeb 'fixture' 6>$null
    $fixture.profiles = $false
    Assert-ReaderCheck ($first.HasExited -and $second.Dll -eq (Get-NumaReaderDll 'b')) 'Inactive runtime was not selected.'
    Assert-ReaderCheck ([IO.File]::ReadAllText($first.Dll) -eq 'x64\Debug\net11.0') 'Legacy migration must use x64 and preserve slot a.'
    Assert-ReaderCheck ([IO.File]::ReadAllText($second.Dll) -eq 'Debug\net11.0') 'Expected standard Debug output on restart.'
    foreach ($file in 'SoundData\test.json','runtimes\win-x64\native\test.dll') {
        Assert-ReaderCheck ([IO.File]::Exists((Join-Path $numaRuntime "b\$file"))) "Missing runtime file $file"
    }
    foreach ($file in 'unlisted.dll','runtimes\linux-x64\native\test.so','runtimes\win-x64\native\test.lib') {
        Assert-ReaderCheck (![IO.File]::Exists((Join-Path $numaRuntime "b\$file"))) "Unexpected runtime file $file"
    }
    $fixture.failStartup = $true
    try { [void](Start-NumaWeb 'fixture' 6>$null); throw 'Readiness failure was ignored.' }
    catch { if ($_.Exception.Message -notlike '*startup failed at*fixture*') { throw } }
    Assert-ReaderCheck ($fixture.live.Id -ne $second.Id -and $fixture.live.HasExited -and !(Get-NumaWebRecord)) 'Failed child or marker was left behind.'
    foreach ($address in '10.0.1.40','172.16.0.1','172.31.0.1','192.168.3.8') {
        Assert-ReaderCheck (Test-NumaPrivateAddress $address) "Rejected private address $address"
    }
    foreach ($address in '0.0.0.0','::','127.0.0.1','10.1','172.32.0.1','192.168.4.257','203.0.113.1') {
        Assert-ReaderCheck (!(Test-NumaPrivateAddress $address)) "Accepted invalid home address $address"
    }
    $path = Join-Path $numaLocal 'tv-code.txt'
    New-NumaPairingCode $path 6>$null
    New-NumaPairingCode $path 6>$null
    Assert-ReaderCheck ([IO.File]::ReadAllText($path) -cmatch '^[0-9]{8}$') 'Pairing code format failed.'
    $pfx = Join-Path $numaLocal 'tv.pfx'
    $firstId = Get-NumaHomeCertificate '192.168.3.8' $pfx 'fixture'
    Assert-ReaderCheck ($firstId -and (Get-NumaHomeCertificate '192.168.3.8' $pfx 'fixture') -eq $firstId) 'TV certificate changed after restart.'
    Assert-ReaderCheck ((Get-NumaHomeCertificate '192.168.3.9' $pfx 'fixture') -ne $firstId) 'TV certificate was reused for another address.'
    Test-NumaHomeLaunch
    Write-Host 'Local reader launcher, TV hostname and certificate renewal checks passed.'
} finally {
    $resolved = (Resolve-Path -LiteralPath $numaRoot).ProviderPath
    if ($resolved -ne (Join-Path $tempRoot $name) -or ([IO.File]::GetAttributes($resolved) -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'Unexpected reader test directory.'
    }
    Remove-Item -LiteralPath $resolved -Recurse -Force
}
