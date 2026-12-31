#requires -Version 5.1
[CmdletBinding(SupportsShouldProcess=$true)]
param(
    [Parameter(Position=0)][ValidateSet('List','Discover','Verify','VerifyRuntime','Configure','Install','Remove','Prepare','Start','Restart','Status','Stop','Load','Unload')][string]$Command='List',
    [string]$Alias,[string]$Source,[string]$Task,
    [ValidateSet('chat','embedding')][string]$Kind='chat',
    [ValidateSet('mean','cls','last')][string]$Pooling='mean',[switch]$Moe,
    [ValidateRange(1,8)][int]$MaxModels,
    [ValidateRange(128,32768)][int]$MarginMiB,
    [ValidateRange(1,256)][int]$Threads,
    [ValidateRange(1,8)][int]$Parallel,
    [ValidateRange(0,999)][int]$GpuLayers,
    [ValidateRange(0,86400)][int]$IdleSeconds,
    [ValidateRange(512,262144)][int]$ContextSize,
    [string]$Settings,[switch]$Adopt,[switch]$Move,[switch]$UseDefault,[switch]$Auto,
    [ValidatePattern('^[0-9a-fA-F]{64}$')][string]$ExpectedSha256
)
$ErrorActionPreference='Stop'
$options=$PSBoundParameters
if ($Move -and ($Command -ne 'Install' -or $Adopt)) { throw 'Use -Move only with Install and an external GGUF source.' }
. (Join-Path $PSScriptRoot 'Start-Local.ps1')
. (Join-Path $PSScriptRoot 'Numa-Llama.ps1')

if ($Command -eq 'VerifyRuntime') {
    Assert-LlamaServer $llamaServer -VerifyFiles
    Write-Output "Verified bundled llama.cpp b13792 at $llamaServer."
    return
}
if ($Alias -or $Command -in 'Install','Remove','Load','Unload') { Assert-LlamaAlias $Alias }
if ($Settings) {
    $llamaConfig=[IO.Path]::GetFullPath($Settings)
    Assert-NumaPath $llamaConfig $llamaHome
    if ($llamaConfig -notmatch '\.json$') { throw 'Select a settings JSON file in the local llama.cpp folder.' }
}
if ($Command -eq 'Discover') { Get-UnregisteredGguf; return }
if ($Command -eq 'List' -or $Command -eq 'Verify') {
    Get-NumaModels -Verify:($Command -eq 'Verify') -SelectAlias $Alias |
        Select-Object Alias,Kind,Bytes,File,@{Name='Context';Expression={$_.Manifest.context}},
            @{Name='Verified';Expression={$Command -eq 'Verify'}}
    return
}
if ($Command -eq 'Status') {
    $router=Get-NumaLlamaProcess
    if (!$router) {
        [pscustomobject]@{State='Stopped';Port=$llamaPort;Server=$llamaServer;RuntimePresent=[IO.File]::Exists($llamaServer)}
        return
    }
    $pool=Get-LlamaOwner
    $health=Test-NumaLlamaHealth
    $loaded=if ($health) {
        (Invoke-LlamaRequest 'models').data | Where-Object { $_.status.value -in 'loaded','loading','sleeping' } |
            Select-Object id,@{Name='State';Expression={$_.status.value}}
    }
    [pscustomobject]@{
        State=$(if ($health) {'Ready'} elseif (Test-LlamaSuspended $router) {'Suspended'} else {'Unresponsive'})
        Port=$llamaPort; Process=$router.Id; Server=$pool.server; Models=@($loaded)
        MaxModels=$pool.maxModels; Reader=$pool.reader; Parallel=$pool.parallel; Predictive=$pool.predictive
    }
    return
}
if (!$PSCmdlet.ShouldProcess($llamaModels,"$Command $Alias")) { return }
Assert-NumaPath $llamaHome $numaExternal
Assert-NumaPath $llamaModels $numaExternal
if ($Command -in 'Load','Unload') {
    Set-LlamaResidence $Alias ($Command -eq 'Load')
    return
}

# Copying and hashing multi-gigabyte weights should not hold the reader's
# launch lock. Serialize model changes separately from host ownership.
[void][IO.Directory]::CreateDirectory($llamaHome)
$gate=Join-Path $llamaHome 'numa-manager.lock'
Assert-NumaPath $gate $llamaHome
$managerLock=[IO.File]::Open($gate,'OpenOrCreate','ReadWrite','None')
$lock=$null
try {
    if ($Command -in 'Start','Restart','Stop','Prepare') { $lock=Enter-NumaLock -WaitSeconds 15 }
    if ($Command -eq 'Stop') { Stop-LlamaRouter; return }
    [void][IO.Directory]::CreateDirectory($llamaModels)
    if ($Command -eq 'Install') {
        Install-NumaModel $Source $Alias $Kind $Pooling $Moe.IsPresent $ContextSize $ExpectedSha256 $Adopt.IsPresent $Move.IsPresent
        return
    }
    $configuration=Get-LlamaSettings
    if ($Command -eq 'Remove') {
        Remove-NumaModel $Alias $configuration
        return
    }
    $models=@(Get-NumaModels)
    if ($Command -eq 'Configure') {
        if ($Auto) {
            $configuration=[pscustomobject]@{version=1; tasks=$configuration.tasks}
        }
        if ($UseDefault) {
            if ($Task -notin $llamaTasks -or $Alias) { throw 'Specify a known task without an alias to restore its default.' }
            $configuration.tasks.PSObject.Properties.Remove($Task)
        } elseif ($Task -or $Alias) {
            $taskKey=$llamaTasks | Where-Object { $_ -eq $Task }
            $model=$models | Where-Object Alias -eq $Alias
            if (!$model -or !$taskKey -or ($model.Kind -eq 'embedding') -ne ($taskKey -eq 'SemanticRecall')) {
                throw 'Specify an installed alias and a compatible task.'
            }
            $configuration.tasks | Add-Member -NotePropertyName $taskKey -NotePropertyValue $model.Alias -Force
        }
        foreach ($field in 'maxModels','marginMiB','threads','parallel','gpuLayers','idleSeconds','contextSize') {
            if ($options.ContainsKey($field)) {
                $configuration | Add-Member -NotePropertyName $field -NotePropertyValue $options[$field] -Force
            }
        }
        Write-LlamaText $llamaConfig ($configuration | ConvertTo-Json -Depth 4)
        return $configuration
    }
    $active=Get-NumaLlamaProcess
    if ($active -and $Command -eq 'Start') {
        if (!(Test-NumaLlamaHealth)) { throw 'The verified router is present but unresponsive. Check the supervisor status.' }
        Start-NumaWatch -Kind llama -Reader $active
        Write-Output "Numa model router is running on 127.0.0.1:$llamaPort (PID $($active.Id))."
        return
    }
    if ($active -and $Command -eq 'Prepare') { throw 'Use Restart to replace the running preset.' }
    if ($Command -ne 'Prepare') { Assert-LlamaServer $llamaServer -VerifyFiles:([bool]$active) }
    $plan=Get-LlamaPlan $configuration $models
    $preset=New-LlamaPreset $models $plan
    Initialize-LlamaKey
    if ($active) { Stop-LlamaRouter }
    Write-LlamaText $llamaIni $preset
    if ($Command -eq 'Prepare') { return $plan }
    $router=Start-LlamaRouter $llamaServer $plan
    Write-Output "Numa model router is ready on 127.0.0.1:$llamaPort (PID $($router.Id), $($models.Count) models)."
} finally {
    if ($lock) { $lock.Dispose() }
    $managerLock.Dispose()
}
