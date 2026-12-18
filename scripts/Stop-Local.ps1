[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Start-Local.ps1')
$lock = Enter-NumaLock
try {
    Select-NumaPort -StopOnly
    $serverPid = $null
    if (Test-Path -LiteralPath $numaMarker) { $serverPid = Get-NumaPostmaster }
    $readerProcess = Get-NumaWebProcess
    if ($readerProcess) { Stop-NumaWeb $readerProcess }
    if ($serverPid) {
        if ((Get-NumaPostmaster) -ne $serverPid) { throw 'Postmaster changed during shutdown. Stopping here.' }
        [void](Invoke-PgTool 'pg_ctl' @('stop', '-D', $numaData, '-m', 'fast', '-w', '-t', '40'))
        Write-Host 'Stopped the Numa PostgreSQL cluster.'
    }
} finally { $lock.Dispose() }
