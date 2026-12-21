# Windows PowerShell 5.1 and PowerShell 7. No database, compiler or live reader.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Start-Local.ps1') -Background -RestartReader

$tempRoot = (Resolve-Path -LiteralPath ([IO.Path]::GetTempPath())).ProviderPath
$name = 'Numa reader check ' + [Guid]::NewGuid().ToString('N')
$numaRoot = Join-Path $tempRoot $name
$numaLocal = Join-Path $numaRoot 'local'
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
    }
}
function Get-CimInstance {
    @{ ExecutablePath=$dotnetPath; CommandLine=('"{0}" "{1}" --urls {2}' -f $dotnetPath,$fixture.live.Dll,$numaUrl) }
}
function Invoke-CimMethod { @{ Sid=$numaSid.Value } }
function Set-NumaPrivateAccess { }
function Invoke-RestMethod { @{ ready=(!$fixture.failStartup); failed=$fixture.failStartup; message='fixture' } }
function Invoke-WebRequest { @{ StatusCode=200 } }
function New-NumaProcess($Exe, $Arguments, $Variables) {
    Assert-ReaderCheck ($Variables.Numa__StopAfterLastTab -eq 'true') 'Reader tab lifetime was not enabled.'
    return @{ Dll=$Arguments[0]; WorkingDirectory='' }
}
function Start-NumaProcess($Info) {
    Assert-ReaderCheck $fixture.live.HasExited 'Started a duplicate reader.'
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
    $second = Start-NumaWeb 'fixture' 6>$null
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
    Write-Host 'Local reader launcher checks passed.'
} finally {
    $resolved = (Resolve-Path -LiteralPath $numaRoot).ProviderPath
    if ($resolved -ne (Join-Path $tempRoot $name) -or ([IO.File]::GetAttributes($resolved) -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'Unexpected reader test directory.'
    }
    Remove-Item -LiteralPath $resolved -Recurse -Force
}
