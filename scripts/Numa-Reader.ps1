# Local Windows reader support, dot-sourced by Start-Local.ps1.
function Get-NumaWebRecord {
    Assert-NumaPath $numaWebMarker
    if (![IO.File]::Exists($numaWebMarker)) { return $null }
    $record = [IO.File]::ReadAllText($numaWebMarker) | ConvertFrom-Json
    if ($record.project -ne $numaRoot -or $record.sid -ne $numaSid.Value -or $record.url -ne $numaUrl -or
        $record.process -notmatch '^[1-9]\d*$' -or $record.started -notmatch '^\d+$' -or
        ($record.slot -and $record.slot -notin 'a','b')) {
        throw 'Reader ownership marker does not match.'
    }
    return $record
}

function Write-NumaWebRecord($Record) {
    $temp = "$numaWebMarker.$([Guid]::NewGuid().ToString('N')).tmp"
    Assert-NumaPath $numaWebMarker
    Assert-NumaPath $temp
    try {
        [IO.File]::WriteAllText($temp, ($Record | ConvertTo-Json), $numaUtf8)
        if ([IO.File]::Exists($numaWebMarker)) { [IO.File]::Replace($temp, $numaWebMarker, [NullString]::Value) }
        else { [IO.File]::Move($temp, $numaWebMarker) }
    } finally { [IO.File]::Delete($temp) }
}

function Remove-NumaWebRecord([int]$ProcessId) {
    # Called only by the launcher holding launcher.lock.
    if ((Get-NumaWebRecord).process -eq $ProcessId) { [IO.File]::Delete($numaWebMarker) }
}

function Get-NumaReaderDll([string]$Slot) {
    if (!$Slot) { return Join-Path $numaWebProject 'bin\Debug\net11.0\Numa.Web.dll' }
    if ($Slot -notin 'a','b') { throw 'Invalid local reader slot.' }
    return Join-Path $numaRuntime "$Slot\Numa.Web.dll"
}

function Build-NumaReader([switch]$UseX64) {
    $options = @()
    if ($UseX64) { $options += '-p:Platform=x64' }
    & dotnet build (Join-Path $numaWebProject 'Numa.Web.csproj') --nologo -c Debug -warnaserror --disable-build-servers -m:1 @options | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'Reader build failed. The running reader was left alone.' }
}

function Copy-NumaReaderRuntime([string]$Slot, [switch]$UseX64) {
    # Keep both the project and Visual Studio outputs writable. Only the inactive
    # copy is refreshed, and only from files listed by this Windows x64 build.
    $config = if ($UseX64) { 'x64\Debug\net11.0' } else { 'Debug\net11.0' }
    $source = Join-Path $numaWebProject "bin\$config"
    $manifest = Join-Path $numaWebProject "obj\$config\Numa.Web.csproj.FileListAbsolute.txt"
    $dll = Get-NumaReaderDll $Slot
    $target = [IO.Path]::GetDirectoryName($dll)
    Assert-NumaPath $target
    Assert-NumaPath $manifest $numaWebProject
    Assert-NumaPath $source $numaWebProject
    [void][IO.Directory]::CreateDirectory($numaRuntime)
    Set-NumaPrivateAccess $numaRuntime -Directory
    $files = foreach ($line in [IO.File]::ReadAllLines($manifest)) {
        if (!$line.StartsWith("$source\", [StringComparison]::OrdinalIgnoreCase)) { continue }
        $name = $line.Substring($source.Length + 1)
        if ($name -match '^runtimes\\(?!win(?:-x64)?\\)' -or $name.EndsWith('.lib')) { continue }
        $name
    }
    foreach ($required in 'Numa.Web.dll','Numa.Web.runtimeconfig.json','Numa.Web.deps.json','Numa.Web.staticwebassets.runtime.json') {
        if ($required -notin $files) { throw "Missing $required in the reader build." }
    }
    foreach ($name in $files) {
        $from = Join-Path $source $name
        $to = Join-Path $target $name
        Assert-NumaPath $from $source
        Assert-NumaPath $to $target
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($to))
        [IO.File]::Copy($from, $to, $true)
    }
    return $dll
}

function Show-NumaReaderStatus {
    $record = Get-NumaWebRecord
    if ($record) {
        Write-Host "Last recorded reader: dotnet.exe PID $($record.process) at $numaUrl"
        Write-Host "Assembly: $(Get-NumaReaderDll $record.slot)"
    } else { Write-Host 'No launcher reader is recorded.' }
    try {
        $reader = Get-NumaWebProcess
        if ($reader) { Write-Host "Verified reader PID $($reader.Id)." }
        else { Write-Host 'No launcher reader is running.' }
    } catch {
        Write-Warning $_.Exception.Message
        # A journal entry can explain a hidden process. It never grants authority to stop one.
        $journal = Join-Path $numaDiagnostics 'reader.jsonl'
        Assert-NumaPath $journal $numaExternal
        if ($record -and [IO.File]::Exists($journal)) {
            $last = Get-Content -LiteralPath $journal -Tail 30 | ForEach-Object {
                try { $_ | ConvertFrom-Json } catch { }
            } | Where-Object { $_.pid -eq $record.process } | Select-Object -Last 1
            if ($last) { Write-Host "Last journal event for that PID: $($last.utc) ($($last.kind))." }
        }
    }
}
