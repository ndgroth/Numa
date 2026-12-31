[CmdletBinding()]
param([switch]$ReaderOnly)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Start-Local.ps1')
$lock = Enter-NumaLock -WaitSeconds 5
try {
    $serverPid = $null
    if (!$ReaderOnly) {
        Select-NumaPort -StopOnly
        if (Test-Path -LiteralPath $numaMarker) { $serverPid = Get-NumaPostmaster }
        if ($serverPid) {
            . (Join-Path $PSScriptRoot 'Numa-Home.ps1')
            if (Get-NumaHomeProcess) {
                throw 'Numa TV is using PostgreSQL. Use -ReaderOnly, or first stop the home reader with scripts\Start-TV.ps1 -Stop.'
            }
        }
    }
    $readerProcess = Get-NumaWebProcess
    if ($readerProcess) { Stop-NumaWeb $readerProcess }
    else { Stop-NumaPendingReader; Write-Host 'No launcher reader is running.' }
    if ($serverPid) {
        if ((Get-NumaPostmaster) -ne $serverPid) { throw 'Postmaster changed during shutdown. Stopping here.' }
        [void](Invoke-PgTool 'pg_ctl' @('stop', '-D', $numaData, '-m', 'fast', '-w', '-t', '40'))
        Write-Host 'Stopped the Numa PostgreSQL cluster.'
    }
} finally { $lock.Dispose() }
