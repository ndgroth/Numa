# Windows-only checks using fake GGUF headers and an isolated model catalogue.
[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
$temp=(Resolve-Path -LiteralPath ([IO.Path]::GetTempPath())).ProviderPath
$name='numa-model-fixture-'+[Guid]::NewGuid().ToString('N')
$root=Join-Path $temp $name
$project=Join-Path $root 'Numa'
$files=Join-Path $project 'scripts'
$data=Join-Path $root 'NumaData'
$homePath=Join-Path $data 'local\llama.cpp'
$models=Join-Path $data 'local\Models'
$manager=Join-Path $files 'Numa-Models.ps1'
$prior=$env:Numa__Data__Path
function Assert-ModelFixture($Result,[string]$Label) { if (!$Result) { throw $Label } }
function Expect-ModelFailure([scriptblock]$Block) {
    try { [void](& $Block) } catch { return }
    throw 'Expected model manager rejection.'
}

try {
    [void][IO.Directory]::CreateDirectory($files)
    [void][IO.Directory]::CreateDirectory($homePath)
    foreach ($file in 'Start-Local','Numa-DataPath','Numa-Reader','Numa-Supervision','Watch-Numa','Numa-Models') {
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot "$file.ps1") -Destination $files
    }
    $probe=[Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,0)
    $probe.Start()
    $port=$probe.LocalEndpoint.Port
    $probe.Stop()
    $library=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'Numa-Llama.ps1') -Raw
    [IO.File]::WriteAllText((Join-Path $files 'Numa-Llama.ps1'),$library.Replace('$llamaPort = 18180',('$llamaPort = '+$port)))
    $env:Numa__Data__Path=$data
    $bin=[byte[]]::new(32)
    [Text.Encoding]::ASCII.GetBytes('GGUF').CopyTo($bin,0)
    $bin[4]=3
    $movable=Join-Path $root 'Movable.gguf'
    [IO.File]::WriteAllBytes($movable,$bin)
    $moved=& $manager Install -Alias movable -Source $movable -Move
    Assert-ModelFixture (!(Test-Path -LiteralPath $movable) -and (Test-Path -LiteralPath $moved.File)) 'Move left two model paths.'
    [void](& $manager Remove -Alias movable)
    $first=Join-Path $root 'An example-00001-of-00002.gguf'
    $second=Join-Path $root 'An example-00002-of-00002.gguf'
    [IO.File]::WriteAllBytes($first,$bin)
    Expect-ModelFailure { & $manager Install -Alias broken -Source $first }
    [IO.File]::WriteAllBytes($second,$bin)
    Expect-ModelFailure { & $manager Install -Alias '../bad' -Source $first }
    Expect-ModelFailure { & $manager Install -Alias wrong -Source $first -ExpectedSha256 ('0'*64) }
    $chat=& $manager Install -Alias sample -Source $first -Moe
    Assert-ModelFixture ($chat.Bytes -eq 64) 'Invalid shard registration.'
    $embedDir=Join-Path $models 'Embedding'
    [void][IO.Directory]::CreateDirectory($embedDir)
    $embed=Join-Path $embedDir 'embedding.gguf'
    [IO.File]::WriteAllBytes($embed,$bin)
    Assert-ModelFixture ((& $manager Discover).File -eq $embed) 'Discovery failed.'
    [void](& $manager Install -Alias vec -Kind embedding -Source $embed -Adopt -Pooling cls)
    Assert-ModelFixture (@(& $manager Verify).Count -eq 2) 'Failed to verify both models.'
    Expect-ModelFailure { & $manager Configure -Task Reader -Alias vec }
    $cfg=& $manager Configure -Task SemanticRecall -Alias vec -Threads 3 -IdleSeconds 77 -GpuLayers 0 -MaxModels 1
    Assert-ModelFixture ($cfg.tasks.SemanticRecall -eq 'vec' -and $cfg.threads -eq 3) 'Task configuration failed.'
    $plan=& $manager Prepare
    $preset=[IO.File]::ReadAllText((Join-Path $homePath 'numa-models.ini'))
    Assert-ModelFixture ($plan.gpuLayers -eq 0 -and $plan.idleSeconds -eq 77 -and $preset.Contains('[sample]') -and
        $preset.Contains('pooling = cls') -and $preset.Contains('embedding = true') -and $preset.Contains('threads = 3') -and
        !$preset.Contains('-00002-of-00002')) 'Inconsistent hardware or model preset.'
    $key=Join-Path $homePath 'numa-api.key'
    $keyHash=(Get-FileHash -LiteralPath $key).Hash
    [void](& $manager Prepare)
    Assert-ModelFixture ((Get-FileHash -LiteralPath $key).Hash -eq $keyHash -and (Get-Acl -LiteralPath $key).AreAccessRulesProtected) 'Router key rotated or inherited public permissions.'
    Expect-ModelFailure { & $manager Remove -Alias vec }
    $defaults=& $manager Configure -Task SemanticRecall -UseDefault -Auto
    Assert-ModelFixture (!$defaults.tasks.SemanticRecall -and !$defaults.threads) 'Configuration did not reset.'
    Expect-ModelFailure { & $manager Configure -Task Predictive -Alias vec }
    [void](& $manager Install -Alias qwen35-9b -Source $first -ContextSize 6144)
    [void](& $manager Install -Alias phi4-mini -Source $first -ContextSize 8192)
    $routed=& $manager Configure -Task Predictive -Alias phi4-mini -Parallel 2
    Assert-ModelFixture ($routed.tasks.Predictive -ceq 'phi4-mini' -and $routed.parallel -eq 2) 'Predictive task configuration failed.'
    & {
        . (Join-Path $files 'Start-Local.ps1')
        . (Join-Path $files 'Numa-Llama.ps1')
        $externalBinary=Join-Path $homePath 'llama-server.exe'
        [IO.File]::WriteAllBytes($externalBinary,[byte[]]::new(2048))
        Expect-ModelFailure { Assert-LlamaServer $externalBinary }
        Assert-ModelFixture ($llamaServer -eq (Join-Path $project 'dependencies\llama.cpp\win-x64\llama-server.exe') -and
            !(Get-Command $manager).Parameters.ContainsKey('Server')) 'The model manager permits another executable.'
        $hardwareFixture=@{ramMiB=24576;vramMiB=8192;processors=32}
        function Get-LlamaHardware { return $hardwareFixture }
        $catalog=@(Get-NumaModels)
        $autoPlan=Get-LlamaPlan $defaults $catalog
        $pool=Get-LlamaPlan (Get-LlamaSettings) $catalog
        $preset=New-LlamaPreset $catalog $pool
        $sections=@{}
        foreach ($section in ($preset -split '(?m)^\[')) {
            if ($section -match '^([\w-]+)\]') { $sections[$Matches[1]]=$section }
        }
        Assert-ModelFixture ($autoPlan.parallel -eq 1 -and $autoPlan.predictive -eq 'phi4-mini' -and
            $pool.maxModels -eq 3 -and $pool.parallel -eq 2 -and $pool.marginMiB -eq 1024 -and
            $sections['qwen35-9b'].Contains('ctx-size = 12288') -and $sections['qwen35-9b'].Contains('parallel = 2') -and
            $sections['qwen35-9b'].Contains('fit = on') -and $sections['sample'].Contains('parallel = 1') -and
            $sections['phi4-mini'].Contains('gpu-layers = 0') -and $sections['phi4-mini'].Contains('parallel = 1') -and
            $sections['phi4-mini'].Contains('threads = 6') -and $sections['phi4-mini'].Contains('ctx-size = 4096') -and
            $sections['vec'].Contains('threads = 4') -and $sections['vec'].Contains('gpu-layers = 0')) 'Incorrect worker preset.'
        $subset=@($catalog | Where-Object Alias -ne 'phi4-mini')
        Assert-ModelFixture (!(Get-LlamaPlan $defaults $subset).predictive) 'Selected an uninstalled predictive model.'
        $hardwareFixture.ramMiB=16384
        $small=Get-LlamaPlan $defaults $catalog
        Assert-ModelFixture ($small.maxModels -eq 2 -and !$small.predictive) 'Expected a two-worker low-memory plan.'
        $alternate=Get-LlamaPlan ([pscustomobject]@{tasks=@{Reader='sample';Predictive='sample'};parallel=2;maxModels=3}) $catalog
        Assert-ModelFixture ($alternate.parallel -eq 1 -and !$alternate.predictive) 'MoE or shared alias allocated two copies.'
        # Switch the foreground worker, while the other two workers remain busy.
        $live=@{ 'qwen35-9b'='loaded'; 'phi4-mini'='loaded'; vec='loaded'; sample='unloaded' }
        $worker=@{Attempts=0;Failures=1;Polls=0}
        $targetManifest=Join-Path $models 'sample\model.json'
        function Get-LlamaOwner { return $pool }
        function Start-Sleep([int]$Milliseconds) {
            if (++$worker.Polls -gt 10) { throw 'Worker retry limit exceeded.' }
            [IO.File]::Open($llamaIni,'Open','Read','None').Dispose()
            Expect-ModelFailure { [IO.File]::Open($targetManifest,'Open','Read','None').Dispose() }
        }
        function Invoke-LlamaRequest($Route,$Model,$TimeoutMs) {
            switch ($Route) {
                'models' {
                    $rows=foreach ($id in $live.Keys) {
                        $failed=$id -eq 'sample' -and $worker.Attempts -gt 0 -and $worker.Attempts -le $worker.Failures
                        @{id=$id;status=@{value=$live[$id];failed=$failed}}
                    }
                    return @{data=$rows}
                }
                'slots' {
                    if ($Model -ne 'qwen35-9b') { throw 'Tried to evict a CPU worker.' }
                    return @{is_processing=$false}
                }
                'models/unload?wait=1' {
                    if ($Model -ne 'qwen35-9b') { throw 'Wrong worker released.' }
                    $live[$Model]='unloaded'
                    return @{success=$true}
                }
                'models/load' {
                    if ($live['qwen35-9b'] -ne 'unloaded' -or $Model -ne 'sample') { throw 'Overcommitted chat workers.' }
                    if (++$worker.Attempts -gt $worker.Failures) { $live[$Model]='loaded' }
                    return @{success=$true}
                }
                default { throw 'Unexpected route.' }
            }
        }
        $active=Set-LlamaResidence 'sample' $true
        Assert-ModelFixture ($active.State -eq 'loaded' -and $worker.Attempts -eq 2 -and $live['phi4-mini'] -eq 'loaded' -and
            $live.vec -eq 'loaded') 'CPU workers did not survive startup failure and recovery.'
        $live.sample='unloaded'
        $worker.Attempts=0
        $worker.Failures=3
        Expect-ModelFailure { Set-LlamaResidence 'sample' $true }
        Assert-ModelFixture ($worker.Attempts -eq 2 -and $worker.Polls -lt 10) 'Worker retried a persistent failure too often.'
        [IO.File]::Open($targetManifest,'Open','Read','None').Dispose()
        Write-Output 'Passed worker budgets, primary-only parallelism, lower-memory fallback, leases, bounded recovery and preservation of busy CPU workers.'
    }
    [void](& $manager Configure -Task Predictive -UseDefault -Auto)
    $bad=$bin.Clone()
    $bad[31]=200
    [IO.File]::WriteAllBytes($chat.File,$bad)
    Expect-ModelFailure { & $manager Verify -Alias sample }
    Expect-ModelFailure { & $manager Remove -Alias sample }
    [IO.File]::WriteAllBytes($chat.File,$bin)
    $manifestPath=Join-Path $models 'sample\model.json'
    $original=[IO.File]::ReadAllText($manifestPath)
    $changed=$original | ConvertFrom-Json
    $changed.files[0].name='..\..\other'
    [IO.File]::WriteAllText($manifestPath,($changed | ConvertTo-Json -Depth 5))
    Expect-ModelFailure { & $manager Verify }
    [IO.File]::WriteAllText($manifestPath,$original)
    & {
        . (Join-Path $files 'Start-Local.ps1')
        . (Join-Path $files 'Numa-Llama.ps1')
        $test=@{ Loaded='sample'; Active=$true; Releases=0; Loads=0; Raw=0; Waits=0 }
        function Get-LlamaOwner { return @{maxModels=1} }
        function Start-Sleep([int]$Milliseconds) {
            # Every poll delay must give other workers a chance to acquire the lock.
            [IO.File]::Open($llamaIni,'Open','Read','None').Dispose()
            $test.Waits++
        }
        function Invoke-LlamaRequest($Route,$Model,$TimeoutMs) {
            switch ($Route) {
                'models' {
                    $rows=foreach ($id in 'sample','vec') {
                        $state=if ($test.Loaded -eq $id) { 'loaded' } else { 'unloaded' }
                        @{ id=$id; status=@{value=$state} }
                    }
                    return @{data=$rows}
                }
                'slots' {
                    $test.Raw++
                    $busy=$test.Active
                    $test.Active=$false
                    return @{is_processing=$busy}
                }
                'models/unload?wait=1' {
                    if ($test.Active -or $test.Loaded -ne $Model -or $test.Raw -lt 2) { throw 'Tried unloading a busy or foreign instance.' }
                    $test.Releases++
                    $test.Loaded=''
                    return @{success=$true}
                }
                'models/load' {
                    $test.Loads++
                    if ($test.Loaded) { throw 'Load started before prior release.' }
                    # Transient server limit while the old process releases its last handles.
                    if ($test.Loads -eq 1) { return @{retry=$true} }
                    $test.Loaded=$Model
                    return @{success=$true}
                }
                default { throw 'Unexpected route.' }
            }
        }
        $catalog=@(Get-NumaModels)
        $held=[IO.File]::Open($manifestPath,'Open','Read','Read')
        try {
            $idle=@{id='sample';status=@{value='sleeping'}}
            Assert-ModelFixture (!(Release-LlamaModel $idle $catalog)) 'An active Numa request lost its model.'
        } finally { $held.Dispose() }
        $gate=Enter-LlamaSwitch
        try {
            Expect-ModelFailure { [IO.File]::Open($llamaIni,'Open','Read','None').Dispose() }
        } finally { $gate.Dispose() }
        $r=Set-LlamaResidence 'vec' $true
        Assert-ModelFixture ($r.State -eq 'loaded' -and $test.Waits -ge 3 -and $test.Loads -eq 2 -and $test.Releases -eq 1) 'Model switch failed.'
        [void](Set-LlamaResidence 'vec' $true)
        Assert-ModelFixture ($test.Loads -eq 2) 'Loaded twice.'
        $r=Set-LlamaResidence 'vec' $false
        Assert-ModelFixture ($r.State -eq 'unloaded' -and $test.Releases -eq 2) 'Explicit unload failed.'
        Assert-ModelFixture (!(Test-LlamaIdle @{status=@{value='loading'}})) 'A pending load was considered idle.'
        $test.Active=$true
        Assert-ModelFixture (!(Test-LlamaIdle @{id='busy';status=@{value='loaded'}})) 'A busy model was considered idle.'
        $arguments=@(Get-LlamaArguments @{maxModels=1;marginMiB=512})
        Assert-ModelFixture ($arguments -contains '--offline' -and $arguments -contains '--api-key-file' -and
            $arguments[1+[Array]::IndexOf($arguments,'--models-memory-margin')] -eq '0' -and
            $arguments -contains '--no-models-autoload' -and $arguments -contains '127.0.0.1' -and
            $arguments -notcontains ([IO.File]::ReadAllText($key))) 'Unsafe router options.'
        Write-Output 'Passed busy slot deferral, wait-aware switching, transient capacity limits, unload and private startup options.'
    }
    & {
        . (Join-Path $files 'Start-Local.ps1')
        . (Join-Path $files 'Numa-Llama.ps1')
        # Use a disposable shell instead of a real inference server. Verify
        # the same generation check and the independent recovery loop.
        $shell=if ($PSVersionTable.PSVersion.Major -ge 6) { 'pwsh.exe' } else { 'powershell.exe' }
        function New-RouterFixture([int]$Delay) {
            $info=New-NumaProcess (Join-Path $PSHOME $shell) @('-NoProfile','-NonInteractive','-Command',"Start-Sleep -Milliseconds $Delay; exit 0")
            return Start-NumaProcess $info
        }
        function Test-NumaLlamaHealth { return $true }
        function Get-LlamaOwner { return $fixture.Record }
        function Start-LlamaProcess($Record) {
            $fixture.Attempts++
            return New-RouterFixture 350
        }
        $directory=Get-NumaWatchDirectory
        $child=New-RouterFixture 10000
        [void]$child.Handle
        $token=[Guid]::NewGuid().ToString('N')
        $fixture=@{ Record=@{ generation=$token; process=$child.Id; started=1 }; Attempts=0 }
        $watch=@{
            Owner=$fixture.Record.Clone()
            File=Join-Path $directory 'llama.json'
            Stop=Join-Path $directory 'llama.stop'
            Record=@{Version=1; Host='llama'; Events=@(); Restarts=0; Session=$token}
        }
        try {
            $child.Kill()
            $child.WaitForExit()
            Invoke-NumaWatchLoop $watch $child -PollMs 30
            $record=Read-NumaWatchJson $watch.File
            Assert-ModelFixture ($record.Restarts -eq 1 -and $fixture.Attempts -eq 1 -and
                $record.Events.Kind -contains 'Recovered' -and $record.State -eq 'Stopped') 'Model host did not recover exactly once.'
            $fixture.Record.generation=[Guid]::NewGuid().ToString('N')
            Assert-ModelFixture (!(Restart-NumaWatchedLlama $watch) -and $fixture.Attempts -eq 1) 'A superseded host was restarted.'
            Write-Output 'Passed disposable model host crash recovery, clean shutdown and stale supervisor rejection.'
        } finally { $child.Dispose() }
    }
    $note=Join-Path $models 'sample\notes.txt'
    [IO.File]::WriteAllText($note,'Leave this independent file alone.')
    [void](& $manager Remove -Alias sample -WhatIf)
    Assert-ModelFixture (Test-Path -LiteralPath $chat.File) 'A removal preview changed the library.'
    [void](& $manager Remove -Alias sample)
    Assert-ModelFixture ((Test-Path -LiteralPath $note) -and !(Test-Path -LiteralPath $chat.File) -and
        (Test-Path -LiteralPath $first) -and (Test-Path -LiteralPath $embed)) 'Removal affected unrelated files.'
    Write-Output 'Passed isolated split GGUF discovery, installation, verification, settings, presets, rejection and scoped removal.'
} finally {
    $env:Numa__Data__Path=$prior
    $resolved=(Resolve-Path -LiteralPath $root).ProviderPath
    if ($resolved -cne (Join-Path $temp $name) -or ([IO.File]::GetAttributes($resolved) -band [IO.FileAttributes]::ReparsePoint) -or
        (Get-ChildItem -LiteralPath $resolved -Recurse -Attributes ReparsePoint | Select-Object -First 1)) { throw 'Unexpected fixture directory.' }
    Remove-Item -LiteralPath $resolved -Recurse -Force
}
