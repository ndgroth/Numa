#requires -Version 5.1
[CmdletBinding(DefaultParameterSetName='Start')]
param(
    [Parameter(ParameterSetName='Start')][string]$Address,
    [Parameter(ParameterSetName='Start')][switch]$Restart,
    [Parameter(ParameterSetName='Start')][switch]$Pair,
    [Parameter(ParameterSetName='Inspect', Mandatory)][switch]$Status,
    [Parameter(ParameterSetName='Stop', Mandatory)][switch]$Stop
)
$ErrorActionPreference = 'Stop'
$inspect = $Status
. (Join-Path $PSScriptRoot 'Start-Local.ps1')
. (Join-Path $PSScriptRoot 'Numa-Home.ps1')
$numaHome = Join-Path $numaLocal 'home'
$numaWebMarker = Join-Path $numaHome 'reader-process.json'
$numaRuntime = Join-Path $numaHome 'reader-runtime'
$pairingFile = Join-Path $numaHome 'tv-code.txt'
$numaWebPort = 5443
Assert-NumaPath $numaHome
Assert-NumaPath $pairingFile
$lock = Enter-NumaLock -WaitSeconds 10
try {
    $running = Get-NumaHomeProcess
    if ($Stop -or $inspect) {
        if (!$running) {
            if ($Stop -and [IO.File]::Exists($numaWebMarker)) {
                $numaUrl = (Read-NumaWatchJson $numaWebMarker).url
                Stop-NumaPendingReader
            }
            Write-Host 'No verified home reader is running.'
            return
        }
        if ($Stop) { Stop-NumaHomeReader $running; return }
        $record = [IO.File]::ReadAllText($numaWebMarker) | ConvertFrom-Json
        $numaUrl = $record.url
        Wait-NumaHomeReady $running $record.address
    } else {
        $network = Get-NumaHomeNetwork $Address
        $numaUrl = "https://$($network.Address):$numaWebPort"
        [void][IO.Directory]::CreateDirectory($numaHome)
        Set-NumaPrivateAccess $numaHome -Directory
        if ($running -and !$Restart) {
            $record = [IO.File]::ReadAllText($numaWebMarker) | ConvertFrom-Json
            if ($record.url -ne $numaUrl) { throw 'The home address changed. Run Start-TV.ps1 -Restart.' }
            Wait-NumaHomeReady $running $network.Address
        } else {
            Select-NumaPort
            $password = if ([IO.File]::Exists($numaMarker) -and (Get-NumaPostmaster)) {
                Get-NumaPassword 'pg-app.txt'
            } else { Start-NumaDatabase }
            $firstStart = !$running
            $running = Start-NumaHomeReader $network.Address $password $running
            $Pair = $Pair -or $firstStart -or ![IO.File]::Exists($pairingFile) -or
                [IO.File]::GetLastWriteTimeUtc($pairingFile) -le [DateTime]::UtcNow.AddMinutes(-90)
        }
    }
    if (!$inspect) { Start-NumaWatch -Kind home -Reader $running }
    $record = Get-NumaWebRecord
    if ($record.hostname) {
        if (!(Test-NumaHomeHostname $record.hostname)) { throw 'Invalid hostname in the home reader process record.' }
        Write-Host "Numa TV is ready at https://$($record.hostname):$numaWebPort/tv (verified PID $($running.Id))."
        Show-NumaCertificateStatus $record
        Write-Host "Original IP address for existing guest readings: $numaUrl/tv (self-signed)."
    } else {
        Write-Host "Numa TV is ready at $numaUrl/tv (verified PID $($running.Id))."
    }
    Write-Host "IP certificate thumbprint: $($record.certificate)"
    if ($Pair) { New-NumaPairingCode $pairingFile }
    elseif ([IO.File]::Exists($pairingFile) -and [IO.File]::GetLastWriteTimeUtc($pairingFile) -gt [DateTime]::UtcNow.AddMinutes(-90)) {
        Write-Host "An unused code is available in $pairingFile."
    } else { Write-Host 'To add a device, run scripts\Numa-TV.cmd.' }
} finally { $lock.Dispose() }
