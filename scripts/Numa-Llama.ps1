# Windows llama.cpp support. Dot-sourced by Numa-Models.ps1 and Watch-Numa.ps1
# after Start-Local.ps1 has established the project and external data roots.
$llamaHome = Join-Path $numaExternal 'local\llama.cpp'
$llamaModels = Join-Path $numaExternal 'local\Models'
$llamaKey = Join-Path $llamaHome 'numa-api.key'
$llamaIni = Join-Path $llamaHome 'numa-models.ini'
$llamaConfig = Join-Path $llamaHome 'numa-models.json'
$llamaMarker = Join-Path $numaLocal 'supervision\llama-owner.json'
$llamaPointer = Join-Path $llamaHome 'numa-router.json'
$llamaBin = Join-Path $numaRoot 'dependencies\llama.cpp\win-x64'
$llamaServer = Join-Path $llamaBin 'llama-server.exe'
$llamaPort = 18180
$llamaTasks = @('Reader','Predictive','Draft','ConstrainedDraft','SpeakerReview','SemanticRecall','LocalInterpretation','LocalProfiles')

function Assert-LlamaAlias([string]$Name) {
    if ($Name -cnotmatch '^[A-Za-z0-9][A-Za-z0-9_.-]{0,95}$' -or $Name -match 'cloud' -or
        $Name -match '\.$|^(?:CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|$)') { throw 'Use a safe, simple local model alias.' }
}

function Get-LlamaFile([string]$Directory,[string]$Name) {
    if ($Name -notmatch '^[a-zA-Z0-9_][a-zA-Z0-9_ .()+-]{0,227}[a-zA-Z0-9_]$' -or
        $Name -match '^(?:CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|$)') { throw "Invalid file name in model directory." }
    $path = Join-Path $Directory $Name
    Assert-NumaPath $path $llamaModels
    return $path
}

function Assert-Gguf([string]$Path) {
    $stream = [IO.File]::OpenRead($Path)
    try {
        $header = [byte[]]::new(8)
        if ($stream.Length -lt 24 -or $stream.Read($header,0,8) -ne 8 -or
            [Text.Encoding]::ASCII.GetString($header,0,4) -cne 'GGUF' -or
            [BitConverter]::ToUInt32($header,4) -notin 2,3) { throw "Not a supported GGUF file: $Path" }
    } finally { $stream.Dispose() }
}

function Get-GgufShards([string]$Name) {
    if ($Name -notmatch '\.gguf$') { throw 'A model must reference a local GGUF.' }
    if ($Name -notmatch '^(.+)-(\d{5})-of-(\d{5})\.gguf$') { return $Name }
    $prefix = $Matches[1]
    $count = [int]$Matches[3]
    if ($Matches[2] -ne '00001' -or $count -lt 1 -or $count -gt 128) { throw 'Select the first shard of a complete split GGUF (up to 128 parts).' }
    for ($i=1; $i -le $count; $i++) { '{0}-{1:D5}-of-{2:D5}.gguf' -f $prefix,$i,$count }
}

function Read-LlamaJson([string]$Path) {
    Assert-NumaPath $Path $llamaHome
    if (![IO.File]::Exists($Path)) { return }
    if ((Get-Item -LiteralPath $Path).Length -gt 32768) { throw 'Model settings exceed 32 KiB.' }
    return [IO.File]::ReadAllText($Path) | ConvertFrom-Json
}

function Write-LlamaText([string]$Path,[string]$Body) {
    Assert-NumaPath $Path $llamaHome
    $temp = "$Path.$([Guid]::NewGuid().ToString('N')).tmp"
    Assert-NumaPath $temp $llamaHome
    try {
        [IO.File]::WriteAllText($temp,$Body,$numaUtf8)
        if ([IO.File]::Exists($Path)) { [IO.File]::Replace($temp,$Path,[NullString]::Value) }
        else { [IO.File]::Move($temp,$Path) }
    } finally {
        if ([IO.File]::Exists($temp)) { Remove-Item -LiteralPath $temp }
    }
}

function Get-NumaModels([switch]$Verify,[string]$SelectAlias) {
    Assert-NumaPath $llamaModels $numaExternal
    if (![IO.Directory]::Exists($llamaModels)) { return }
    $aliases = @{}
    foreach ($directory in Get-ChildItem -LiteralPath $llamaModels -Directory -Force | Sort-Object Name) {
        if ($directory.Name.StartsWith('.')) { continue }
        $manifest = Join-Path $directory.FullName 'model.json'
        Assert-NumaPath $manifest $llamaModels
        if (![IO.File]::Exists($manifest)) { continue }
        if ((Get-Item -LiteralPath $manifest).Length -gt 65536) { throw "Oversize manifest: $manifest" }
        $entry = [IO.File]::ReadAllText($manifest) | ConvertFrom-Json
        $alias = [string]$entry.alias
        Assert-LlamaAlias $alias
        if ($entry.version -ne 1 -or $aliases.ContainsKey($alias) -or $entry.kind -cnotin 'chat','embedding' -or
            $entry.context -notmatch '^\d+$' -or $entry.context -lt 512 -or $entry.context -gt 262144 -or
            $entry.moe -isnot [bool] -or $entry.files.Count -lt 1 -or $entry.files.Count -gt 144 -or
            ($entry.kind -eq 'embedding' -and $entry.pooling -cnotin 'mean','cls','last')) {
            throw "Check alias, version, kind, context and file list in $manifest"
        }
        $aliases[$alias] = $true
        if ($SelectAlias -and $alias -ne $SelectAlias) { continue }
        $parts = @(Get-GgufShards $entry.file)
        $seen = @{}
        [long]$bytes = 0
        foreach ($part in $entry.files) {
            $file = Get-LlamaFile $directory.FullName $part.name
            if ($seen.ContainsKey($part.name) -or $part.name -eq 'model.json' -or
                $part.sha256 -notmatch '^[0-9a-f]{64}$' -or $part.bytes -lt 1 -or
                ![IO.File]::Exists($file) -or (Get-Item -LiteralPath $file).Length -ne $part.bytes) {
                throw "Missing or inconsistent model file: $file"
            }
            if ($file.EndsWith('.gguf',[StringComparison]::OrdinalIgnoreCase)) { Assert-Gguf $file }
            if ($Verify -and (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $part.sha256) { throw "Digest mismatch for $file" }
            $seen[$part.name] = $true
            $bytes += $part.bytes
        }
        foreach ($part in $parts) {
            if (!$seen.ContainsKey($part)) { throw "Missing shard $part for $alias." }
        }
        [pscustomobject]@{
            Alias=$alias; Kind=$entry.kind; File=(Get-LlamaFile $directory.FullName $entry.file)
            Bytes=$bytes; Directory=$directory.FullName; Manifest=$entry
        }
    }
    if ($SelectAlias -and !$aliases.ContainsKey($SelectAlias)) { throw "Unknown model alias: $SelectAlias" }
}

function Get-LlamaSettings {
    $settings = Read-LlamaJson $llamaConfig
    if (!$settings) { $settings = [pscustomobject]@{version=1; tasks=[pscustomobject]@{}} }
    if ($settings.version -ne 1 -or $settings.tasks -isnot [pscustomobject]) { throw 'Expected model settings version 1 with a tasks object.' }
    $limits = @{ maxModels=@(1,8); marginMiB=@(128,32768); threads=@(1,256); parallel=@(1,8);
        gpuLayers=@(0,999); idleSeconds=@(0,86400); contextSize=@(512,262144) }
    foreach ($item in $settings.PSObject.Properties) {
        if ($item.Name -in 'version','tasks') { continue }
        $range=$limits[$item.Name]
        if (!$range -or $item.Value -notmatch '^\d+$' -or [long]$item.Value -lt $range[0] -or [long]$item.Value -gt $range[1]) {
            throw "Check $($item.Name) in $llamaConfig."
        }
    }
    foreach ($task in $settings.tasks.PSObject.Properties) {
        if ($task.Name -notin $llamaTasks) { throw 'Unknown local task.' }
        Assert-LlamaAlias $task.Value
    }
    return $settings
}

function Get-LlamaHardware {
    $ram = [long]0
    $vram = 0
    try {
        $ram = [long]((Get-CimInstance Win32_OperatingSystem -ErrorAction Stop).TotalVisibleMemorySize / 1024)
        $smi = Get-Command nvidia-smi.exe -CommandType Application -ErrorAction SilentlyContinue
        if ($smi) {
            $devices = @(& $smi.Source --query-gpu=memory.total --format=csv,noheader,nounits 2>$null)
            if ($devices[0] -match '^\d+$') { $vram = [int]$devices[0] }
        }
    } catch { } # Non-NVIDIA backends still use llama.cpp device fitting.
    return [pscustomobject]@{ ramMiB=$ram; vramMiB=$vram; processors=[Environment]::ProcessorCount }
}

function Get-LlamaPlan($Settings,$Models) {
    if (!$PSBoundParameters.ContainsKey('Models')) { $Models=@(Get-NumaModels) }
    $hardware=Get-LlamaHardware
    $ram=$hardware.ramMiB
    $vram=$hardware.vramMiB
    $cores=$hardware.processors
    $threads=[Math]::Max(1,[Math]::Min(12,[Math]::Floor($cores/2.0)))
    $margin = if ($vram) { [Math]::Max(512,[Math]::Min(2048,[Math]::Ceiling($vram/8.0))) } else { 1024 }
    $plan = [ordered]@{
        threads=[int]$threads; ramMiB=$ram; vramMiB=$vram; marginMiB=[int]$margin
        maxModels=$(if ($ram -ge 24576) { 3 } else { 2 })
        parallel=1; idleSeconds=180; contextSize=0; gpuLayers=-1
    }
    foreach ($property in $Settings.PSObject.Properties) {
        if ($plan.Contains($property.Name)) { $plan[$property.Name] = [int]$property.Value }
    }
    # Allocate separate CPU budgets to the small workers. Reserve at least
    # half the logical processors for foreground generation on larger hosts.
    $plan.predictiveThreads=[int][Math]::Max(1,[Math]::Min([Math]::Min(6,$plan.threads),[Math]::Floor($cores/4.0)))
    $plan.embeddingThreads=[int][Math]::Max(1,[Math]::Min([Math]::Min(4,$plan.threads),[Math]::Floor($cores/8.0)))
    $primary=if ($Settings.tasks.Reader) { $Settings.tasks.Reader } else { 'qwen35-9b' }
    $background=if ($Settings.tasks.Predictive) { $Settings.tasks.Predictive } else { 'phi4-mini' }
    $reader=$Models | Where-Object { $_.Alias -ceq $primary -and $_.Kind -eq 'chat' }
    $predictor=$Models | Where-Object { $_.Alias -ceq $background -and $_.Kind -eq 'chat' }
    $plan.reader=[string]$reader.Alias
    $plan.predictive=''
    if ($plan.maxModels -ge 3 -and $predictor -and $predictor.Alias -ne $plan.reader) {
        $plan.predictive=$predictor.Alias
    }
    if (!$reader -or $reader.Manifest.moe) { $plan.parallel=1 }
    return [pscustomobject]$plan
}

function New-LlamaPreset($Models,$Plan) {
    if (!$Models.Count) { throw 'Install a model before starting the router.' }
    $lines = @('version = 1','')
    foreach ($item in $Models) {
        $entry = $item.Manifest
        $embedding = $item.Kind -eq 'embedding'
        $predictive = $item.Alias -ceq $Plan.predictive
        $slots = if ($item.Alias -ceq $Plan.reader) { $Plan.parallel } else { 1 }
        $threads = if ($embedding) { $Plan.embeddingThreads } elseif ($predictive) { $Plan.predictiveThreads } else { $Plan.threads }
        $ctx = [int]$entry.context
        if ($Plan.contextSize) { $ctx = [Math]::Min($ctx,[int]$Plan.contextSize) }
        elseif ($predictive) { $ctx = [Math]::Min($ctx,4096) }
        elseif ($Plan.vramMiB -lt 12288 -or $embedding) { $ctx = [Math]::Min($ctx,8192) }
        $path=$item.File.Replace('\','/')
        if ($path -match '[\r\n;#]') { throw 'Choose a models path without preset delimiters.' }
        $lines+=@("[$($item.Alias)]","model = $path","ctx-size = $($ctx*$slots)","parallel = $slots",
            "threads = $threads","sleep-idle-seconds = $($Plan.idleSeconds)",'load-on-startup = false')
        if ($embedding -or $predictive) { $lines+='gpu-layers = 0' }
        elseif ($Plan.gpuLayers -ge 0) { $lines+="gpu-layers = $($Plan.gpuLayers)" }
        else { $lines+=@('fit = on',"fit-target = $($Plan.marginMiB)") }
        if ($embedding) {
            $batch=[Math]::Min(2048,$ctx)
            $lines+=@('embedding = true',"pooling = $($entry.pooling)","batch-size = $batch","ubatch-size = $batch")
        } else {
            $lines+=@('reasoning = off','jinja = true')
            if ($item.Bytes -ge 4GB) { $lines+='no-warmup = true' }
            if ($entry.moe -and !$predictive -and $Plan.gpuLayers -ne 0) {
                $lines+=@('cpu-moe = true','moe-cache-fit = true','cache-type-k = q8_0','cache-type-v = q8_0',
                    'batch-size = 2048','ubatch-size = 2048')
                if ($Plan.ramMiB -gt 8192) {
                    $tier = [int][Math]::Min(10240,[Math]::Floor($Plan.ramMiB / 3.0))
                    $lines+="moe-cache-host-mib = $tier"
                }
            }
        }
        $lines+=''
    }
    return ($lines -join [Environment]::NewLine)
}

function Initialize-LlamaKey {
    Assert-NumaPath $llamaKey $llamaHome
    if (![IO.File]::Exists($llamaKey)) {
        $random = [byte[]]::new(32)
        $generator=[Security.Cryptography.RandomNumberGenerator]::Create()
        try { $generator.GetBytes($random) } finally { $generator.Dispose() }
        [IO.File]::Open($llamaKey,'CreateNew','Write','None').Dispose()
        Set-NumaPrivateAccess $llamaKey
        [IO.File]::WriteAllText($llamaKey,[BitConverter]::ToString($random).Replace('-',''),$numaUtf8)
    }
    Set-NumaPrivateAccess $llamaKey
    if ((Get-Item -LiteralPath $llamaKey).Length -gt 512 -or [IO.File]::ReadAllText($llamaKey).Trim() -cnotmatch '^[!-~]{32,256}$') {
        throw 'Expected one private, non-empty llama.cpp API key.'
    }
}

function Assert-LlamaServer([string]$Path,[switch]$VerifyFiles) {
    if ($Path -ne $llamaServer) { throw 'Only the bundled Numa llama.cpp executable is allowed.' }
    Assert-NumaPath $Path $llamaBin
    if (![IO.File]::Exists($Path) -or (Get-Item -LiteralPath $Path).Length -lt 1024) {
        throw "Missing bundled llama.cpp at $Path. Check the deployment inventory, Git LFS and Windows security history."
    }
    if (!$VerifyFiles) { return }
    # Pin the complete b13792 Windows CUDA 12.4 distribution, including loadable backends.
    $manifest=Join-Path $llamaBin 'installed.json'
    Assert-NumaPath $manifest $llamaBin
    if ((Get-FileHash -LiteralPath $manifest).Hash -ne '5B75F78E014F3A3C280B723AC8AF2C58B35E078C746F86E0AF4BDEB88CDE7656') {
        throw 'Bundled llama.cpp inventory changed.'
    }
    $expected=([IO.File]::ReadAllText($manifest) | ConvertFrom-Json).PSObject.Properties
    $files=@(Get-ChildItem -LiteralPath $llamaBin -Force | Where-Object Name -ne 'installed.json')
    if ($files.Count -ne @($expected).Count) { throw 'Incomplete or unexpected bundled llama.cpp files.' }
    foreach ($file in $files) {
        Assert-NumaPath $file.FullName $llamaBin
        if ($file.PSIsContainer -or !$expected[$file.Name] -or
            (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash -ne $expected[$file.Name].Value) {
            throw "Bundled llama.cpp file failed verification: $($file.Name). Check Git LFS."
        }
    }
}

function Get-LlamaOwner {
    $record=Read-NumaWatchJson $llamaMarker
    if (!$record) { return }
    if ($record.version -ne 1 -or $record.project -ne $numaRoot -or $record.data -ne $numaExternal -or
        $record.sid -ne $numaSid.Value -or $record.port -ne $llamaPort -or $record.process -notmatch '^[1-9]\d*$' -or
        $record.started -notmatch '^\d+$' -or $record.maxModels -notin (1..8) -or
        $record.marginMiB -lt 128 -or $record.marginMiB -gt 32768 -or $record.generation -notmatch '^[0-9a-f]{32}$') {
        throw 'The local router ownership marker does not match this Numa installation.'
    }
    # A missing launcher must not prevent Status or Stop from identifying
    # an exited generation. Verify the file before contacting a live process.
    if ($record.server -ne $llamaServer) { throw 'Unexpected model server in the Numa ownership record.' }
    return $record
}

function Get-LlamaArguments($Record) {
    # Numa already owns admission and eviction. The router's optional memory
    # scheduler would spawn an extra measurement process for every registered
    # GGUF at boot. Keep the actual GPU headroom on each worker's fit-target.
    @('--host','127.0.0.1','--port',"$llamaPort",'--api-key-file',$llamaKey,'--models-preset',$llamaIni,
        '--models-max',"$($Record.maxModels)",'--models-memory-margin','0',
        '--no-models-autoload','--offline','--no-webui','--no-agent','--slots','--log-disable')
}

function Get-NumaLlamaProcess([switch]$RequireListener) {
    $record=Get-LlamaOwner
    $rows=@(Get-NumaListeners $llamaPort)
    if (!$record) {
        if ($rows.Count) { throw 'Another service already owns the local model port.' }
        return
    }
    $proc=Get-Process -Id $record.process -ErrorAction SilentlyContinue
    if (!$proc -or $proc.StartTime.ToUniversalTime().Ticks.ToString() -cne $record.started) {
        if ($rows.Count) { throw 'The local router port has a different owner.' }
        return
    }
    Assert-LlamaServer $record.server
    [void]$proc.Handle
    $live=Get-CimInstance Win32_Process -Filter "ProcessId=$($proc.Id)"
    $arguments = @(Get-LlamaArguments $record)
    $pattern='^\s*"?'+[regex]::Escape($record.server)+'"?'
    foreach ($arg in $arguments) { $pattern+='\s+"?'+[regex]::Escape($arg)+'"?' }
    if (!$live -or $live.ExecutablePath -ne $record.server -or $live.CommandLine -notmatch ($pattern+'\s*$') -or
        (Invoke-CimMethod -InputObject $live -MethodName GetOwnerSid).Sid -ne $numaSid.Value -or
        $proc.HasExited) { throw 'Cannot verify the managed llama.cpp process.' }
    foreach ($row in $rows) {
        if ($row.OwningProcess -ne $proc.Id -or $row.LocalAddress -ne '127.0.0.1') { throw 'Unexpected model server listener.' }
    }
    if ($RequireListener -and !$rows.Count) { throw 'The local model router is starting.' }
    return $proc
}

function Invoke-LlamaRequest([ValidateSet('health','models','models/load','models/unload?wait=1','slots')]$Route,
    [string]$Model,[int]$TimeoutMs=2500) {
    $target=$Route
    if ($Route -eq 'slots') {
        Assert-LlamaAlias $Model
        $target='slots?model='+[uri]::EscapeDataString($Model)+'&autoload=false'
        $Model=$null
    }
    $request=[Net.HttpWebRequest]::Create("http://127.0.0.1:$llamaPort/$target")
    $request.Proxy=$null
    $request.AllowAutoRedirect=$false
    $request.Timeout=$TimeoutMs
    $request.ReadWriteTimeout=$TimeoutMs
    $request.KeepAlive=$false
    # Public liveness probes never carry the key. Admin requests require
    # an exact managed listener and matching executable, not just a live URL.
    if ($Route -ne 'health') {
        $owner=Get-NumaLlamaProcess -RequireListener
        if (!$owner) { throw 'The local model router is not ready.' }
        Assert-NumaPath $llamaKey $llamaHome
        $request.Headers['Authorization']='Bearer '+[IO.File]::ReadAllText($llamaKey).Trim()
    }
    if ($Model) {
        Assert-LlamaAlias $Model
        $request.Method='POST'
        $request.ContentType='application/json'
        $payload=$numaUtf8.GetBytes((@{model=$Model} | ConvertTo-Json -Compress))
        $request.ContentLength=$payload.Length
        $stream=$request.GetRequestStream()
        try { $stream.Write($payload,0,$payload.Length) } finally { $stream.Dispose() }
    }
    try {
        $reply=$request.GetResponse()
        try {
            if ($reply.StatusCode -ne 200 -or $reply.ContentLength -gt 1048576) { throw 'Invalid response from local model router.' }
            $reader=[IO.StreamReader]::new($reply.GetResponseStream(),$numaUtf8)
            try {
                $chars=[char[]]::new(1048577)
                $length=$reader.ReadBlock($chars,0,$chars.Length)
                if ($length -ge $chars.Length) { throw 'Model metadata exceeded 1 MiB.' }
                return [string]::new($chars,0,$length) | ConvertFrom-Json
            } finally { $reader.Dispose() }
        } finally { $reply.Dispose() }
    } catch [Net.WebException] {
        $status=0
        if ($_.Exception.Response) {
            $status=[int]$_.Exception.Response.StatusCode
            $_.Exception.Response.Dispose()
        }
        if ($Route -eq 'models/load' -and $status -in 409,500,503) { return @{retry=$true} }
        throw "The local model router did not accept $Route."
    }
}

function Test-LlamaIdle($Model) {
    if ($Model.status.value -eq 'sleeping') { return $true }
    if ($Model.status.value -ne 'loaded') { return $false }
    try {
        $slots=@(Invoke-LlamaRequest 'slots' $Model.id)
        if (!$slots.Count) { return $false }
        foreach ($slot in $slots) {
            if ($slot.is_processing -isnot [bool] -or $slot.is_processing) { return $false }
        }
        return $true
    } catch { return $false }
}

function Enter-LlamaSwitch {
    # Match the application lease. Only one host may replace a worker at a time.
    Assert-NumaPath $llamaIni $llamaHome
    $timer=[Diagnostics.Stopwatch]::StartNew()
    do {
        try { return [IO.File]::Open($llamaIni,'Open','Read','None') }
        catch [IO.IOException] {
            if (($_.Exception.GetBaseException().HResult -band 0xffff) -ne 32) { throw }
            Start-Sleep -Milliseconds 100
        }
    } while ($timer.Elapsed.TotalSeconds -lt 30)
    throw 'Another Numa host is updating the router.'
}

function Release-LlamaModel($Model,$Installed) {
    $known=$Installed | Where-Object Alias -CEQ $Model.id
    if (!$known) { return $false }
    # An inference request retains a shared handle until the reply arrives.
    # Even a slot that looks idle may be reserved by another Numa host.
    $file=Join-Path $known.Directory 'model.json'
    Assert-NumaPath $file $llamaModels
    try { $lease=[IO.File]::Open($file,'Open','Read','None') }
    catch [IO.IOException] { return $false }
    try {
        if (!(Test-LlamaIdle $Model)) { return $false }
        if (!(Invoke-LlamaRequest 'models/unload?wait=1' $Model.id 60000).success) {
            throw 'The router could not unload an idle model.'
        }
        return $true
    } finally { $lease.Dispose() }
}

function Get-LlamaWorkerClass($Model,$Pool) {
    if ($Pool.maxModels -eq 1) { return 'shared' }
    if ($Model.Kind -eq 'embedding') { return 'embedding' }
    if ($Pool.maxModels -ge 3 -and $Model.Alias -ceq $Pool.predictive) { return 'predictive' }
    return 'chat'
}

function Set-LlamaResidence([string]$Alias,[bool]$Load) {
    $models=@(Get-NumaModels)
    $model=$models | Where-Object Alias -eq $Alias
    if (!$model) { throw 'Install the model first.' }
    # Keep the requested worker reserved between polls, just like a reader
    # awaiting a cold start. Other workers remain free to load and unload.
    $lease=$null
    try {
        if ($Load) {
            $gate=Enter-LlamaSwitch
            try {
                $file=Join-Path $model.Directory 'model.json'
                Assert-NumaPath $file $llamaModels
                $lease=[IO.File]::Open($file,'Open','Read','Read')
            } finally { $gate.Dispose() }
        }
        Wait-LlamaResidence $model $models $Load
    } finally { if ($lease) { $lease.Dispose() } }
}

function Wait-LlamaResidence($Model,$Models,[bool]$Load) {
    # Pending settings only take effect upon restart. Use the same live
    # worker allocation as the reader and Studio throughout this transition.
    $pool=Get-LlamaOwner
    if (!$pool) { throw 'Start the model router first.' }
    $role=Get-LlamaWorkerClass $model $pool
    $peers=@($models | Where-Object { (Get-LlamaWorkerClass $_ $pool) -eq $role } | ForEach-Object Alias)
    $deadline=[Diagnostics.Stopwatch]::StartNew()
    $issued=$false
    $loading=$false
    $accepted=0
    $requests=0
    for ($poll=0; $deadline.Elapsed.TotalSeconds -lt 180; $poll++) {
        # Serialize just one check and transition. A busy peer or a cold load
        # must not lock out other workers while we wait between checks.
        if ($poll) { Start-Sleep -Milliseconds 500 }
        $gate=Enter-LlamaSwitch
        try {
            if ((Get-LlamaOwner).generation -ne $pool.generation) { throw 'The model router has changed. Retry this command.' }
            try { $inventory=@((Invoke-LlamaRequest 'models' -TimeoutMs 12000).data) }
            catch [IO.IOException] {
                if (!$issued) { throw }
                continue
            }
            $current=@($inventory | Where-Object id -CEQ $model.Alias)
            if ($current.Count -ne 1) { throw 'Restart the model router to refresh its inventory.' }
            $state=$current[0].status
            if (($Load -and $state.value -in 'loaded','sleeping') -or (!$Load -and $state.value -eq 'unloaded')) {
                return [pscustomobject]@{Alias=$model.Alias;State=$state.value}
            }
            if (!$Load) {
                [void](Release-LlamaModel $current[0] $models)
            } elseif ($state.value -eq 'loading') {
                $loading=$true
            } elseif ($state.value -eq 'unloaded') {
                # Only a confirmed failure or a child exiting during startup
                # warrants another accepted load. No inference is submitted.
                if ($issued -and !$loading -and !$state.failed) { continue }
                if ($accepted -ge 2 -or $requests -ge 3) { throw "llama.cpp could not load $($Model.Alias)." }
                $active=@($inventory | Where-Object { $_.status.value -ne 'unloaded' })
                $replace=$active | Where-Object { $_.id -cin $peers } | Select-Object -First 1
                if ($replace) {
                    [void](Release-LlamaModel $replace $models)
                } elseif ($active.Count -lt $pool.maxModels) {
                    $reply=Invoke-LlamaRequest 'models/load' $model.Alias 180000
                    $requests++
                    $loading=$false
                    $issued=[bool]$reply.success
                    if ($issued) { $accepted++ }
                    elseif (!$reply.retry -or $requests -ge 3) { throw "The router could not allocate a model slot for $($Model.Alias)." }
                }
            }
        } finally { $gate.Dispose() }
    }
    throw 'Timed out waiting for an idle model or a free slot.'
}

function Test-NumaLlamaHealth {
    try { return (Invoke-LlamaRequest 'health').status -eq 'ok' } catch { return $false }
}

function Test-LlamaSuspended($Process) {
    # A slow model load alone must never imply a paused process. Only inspect
    # thread state after a failed health check of the verified router.
    try {
        $Process.Refresh()
        $threads=$Process.Threads
        $paused=@($threads | Where-Object { $_.ThreadState -eq 'Wait' -and $_.WaitReason -eq 'Suspended' })
        return ($threads.Count -gt 2 -and $paused.Count -ge $threads.Count-1)
    } catch { return $false }
}

function Start-LlamaProcess($Record) {
    Assert-LlamaServer $Record.server -VerifyFiles
    foreach ($file in $llamaKey,$llamaIni) { Assert-NumaPath $file $llamaHome }
    if ((Get-FileHash -LiteralPath $Record.server).Hash -ne $Record.binary -or
        (Get-FileHash -LiteralPath $llamaIni).Hash -ne $Record.preset -or
        @(Get-NumaListeners $llamaPort).Count) { throw 'The executable, preset or port has changed.' }
    $cache=Join-Path $llamaHome 'numa-cache'
    Assert-NumaPath $cache $llamaHome
    [void][IO.Directory]::CreateDirectory($cache)
    $info=New-NumaProcess $Record.server @(Get-LlamaArguments $Record)
    $info.WorkingDirectory=[IO.Path]::GetDirectoryName($Record.server)
    foreach ($name in @($info.EnvironmentVariables.Keys)) {
        if ($name -match '^(LLAMA_|GGML_|HF_|HUGGING_FACE_|NUMA_|OPENROUTER_|ELEVENLABS_|STRIPE_)') {
            $info.EnvironmentVariables.Remove($name)
        }
    }
    $info.EnvironmentVariables['LLAMA_CACHE']=$cache
    $child=Start-NumaProcess $info
    try {
        [void]$child.Handle
        $Record.process=$child.Id
        $Record.started=$child.StartTime.ToUniversalTime().Ticks.ToString()
        Write-NumaWatchJson $llamaMarker $Record
        Write-LlamaText $llamaPointer ($Record | ConvertTo-Json -Compress)
        return $child
    } catch {
        if (!$child.HasExited) { $child.Kill(); $child.WaitForExit() }
        throw
    }
}

function Test-LlamaGeneration($Watch) {
    $record=Get-LlamaOwner
    return ($record -and $Watch.Owner.generation -eq $record.generation -and
        $Watch.Owner.process -eq $record.process -and $Watch.Owner.started -eq $record.started)
}

function Restart-NumaWatchedLlama($Watch) {
    if (!(Test-LlamaGeneration $Watch) -or (Test-NumaWatchStop $Watch)) { return }
    if (Get-Process -Id $Watch.Owner.process -ErrorAction SilentlyContinue) { throw 'Router process identity changed.' }
    return Start-LlamaProcess $Watch.Owner
}

function Start-LlamaRouter([string]$Server,$Plan) {
    [void](Get-NumaWatchDirectory)
    $record=[pscustomobject]@{
        version=1; project=$numaRoot; data=$numaExternal; sid=$numaSid.Value; generation=[Guid]::NewGuid().ToString('N')
        server=$Server; binary=(Get-FileHash -LiteralPath $Server).Hash; preset=(Get-FileHash -LiteralPath $llamaIni).Hash
        process=0; started=''; port=$llamaPort; maxModels=$Plan.maxModels; marginMiB=$Plan.marginMiB
        predictive=$Plan.predictive; reader=$Plan.reader; parallel=$Plan.parallel
    }
    $child=Start-LlamaProcess $record
    try {
        $timer=[Diagnostics.Stopwatch]::StartNew()
        do {
            if ($child.HasExited) { throw "llama-server stopped with code $($child.ExitCode). Check the installed server and model presets." }
            if ((Test-NumaLlamaHealth) -and (Get-NumaLlamaProcess).Id -eq $child.Id) {
                Start-NumaWatch -Kind llama -Reader $child
                return $child
            }
            Start-Sleep -Milliseconds 250
        } while ($timer.Elapsed.TotalSeconds -lt 45)
        throw 'Model router did not report readiness.'
    } catch {
        if (!$child.HasExited) { $child.Kill(); $child.WaitForExit() }
        if ((Get-LlamaOwner).generation -eq $record.generation) { Remove-LlamaOwner }
        throw
    }
}

function Remove-LlamaOwner {
    $owner=Get-LlamaOwner
    if (!$owner) { return }
    if ((Read-LlamaJson $llamaPointer).generation -eq $owner.generation) {
        Remove-Item -LiteralPath $llamaPointer
    }
    Remove-Item -LiteralPath $llamaMarker
}

function Stop-LlamaRouter {
    $process=Get-NumaLlamaProcess
    if ($process) {
        $gate=Enter-LlamaSwitch
        try {
            $installed=@(Get-NumaModels)
            try { $models=Invoke-LlamaRequest 'models' }
            catch {
                # An explicit stop can clean up an idle startup that Windows
                # suspended. Never assume that an unreachable worker is idle.
                if (!(Test-LlamaSuspended $process) -or
                    @(Get-CimInstance Win32_Process -Filter "ParentProcessId=$($process.Id)" -ErrorAction Stop).Count) { throw }
                $models=@{data=@()}
            }
            foreach ($model in $models.data) {
                if ($model.status.value -ne 'unloaded' -and !(Release-LlamaModel $model $installed)) {
                    throw 'A model is busy or unavailable. The router is still running.'
                }
            }
            if (!$process.HasExited -and (Get-NumaLlamaProcess).Id -eq $process.Id) {
                $process.Kill()
                if (!$process.WaitForExit(15000)) { throw 'Timed out while stopping the model router.' }
            }
        } finally { $gate.Dispose() }
    }
    Remove-LlamaOwner
}

function Get-UnregisteredGguf {
    Assert-NumaPath $llamaModels $numaExternal
    if (![IO.Directory]::Exists($llamaModels)) { return }
    $folders=@(Get-Item -LiteralPath $llamaModels)+@(Get-ChildItem -LiteralPath $llamaModels -Directory)
    foreach ($directory in $folders) {
        if ($directory.Name.StartsWith('.') -or ($directory.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
            (Test-Path -LiteralPath (Join-Path $directory.FullName 'model.json'))) { continue }
        foreach ($file in Get-ChildItem -LiteralPath $directory.FullName -File -Filter '*.gguf') {
            if ($file.Name -match '^mmproj|-(?!00001)\d{5}-of-\d{5}\.gguf$') { continue }
            $path=Get-LlamaFile $directory.FullName $file.Name
            $parts=@(Get-GgufShards $file.Name)
            $bytes=[long]0
            $missing=@()
            foreach ($part in $parts) {
                $partPath=Get-LlamaFile $directory.FullName $part
                if ([IO.File]::Exists($partPath)) {
                    Assert-Gguf $partPath
                    $bytes+=(Get-Item -LiteralPath $partPath).Length
                } else { $missing+=$part }
            }
            [pscustomobject]@{File=$path; Shards=$parts.Count; Missing=$missing.Count; Bytes=$bytes}
        }
    }
}

function Install-NumaModel([string]$Source,[string]$Alias,[string]$Kind,[string]$Pooling,[bool]$Moe,
    [int]$ContextSize,[string]$ExpectedSha256,[bool]$Adopt,[bool]$Move=$false) {
    Assert-LlamaAlias $Alias
    if (!$Source) { throw 'Supply -Source with the first GGUF file.' }
    $first=(Resolve-Path -LiteralPath $Source).ProviderPath
    $stem=[IO.Path]::GetDirectoryName($first)
    $name=[IO.Path]::GetFileName($first)
    $parts=@(Get-GgufShards $name)
    if ($name -match '^mmproj') { throw 'A projector cannot be registered as the main model.' }
    if (Get-NumaModels | Where-Object Alias -eq $Alias) { throw "Alias $Alias is already installed." }
    $root=if ($Adopt) { $stem } else { Join-Path $llamaModels $Alias }
    if ($Move -and ($Adopt -or $first.StartsWith($llamaModels+'\',[StringComparison]::OrdinalIgnoreCase) -or
        [IO.Path]::GetPathRoot($root) -ne [IO.Path]::GetPathRoot($first))) {
        throw 'Move requires an unregistered source on the same volume. Use -Adopt for a model already in the library.'
    }
    Assert-NumaPath $root $llamaModels
    if ([IO.Path]::GetDirectoryName($root) -ne $llamaModels -or [IO.Path]::GetFileName($root).StartsWith('.')) {
        throw 'Register only immediate model subdirectories with a visible folder name.'
    }
    $manifest=Join-Path $root 'model.json'
    Assert-NumaPath $manifest $root
    if ((Test-Path -LiteralPath $manifest) -or (!$Adopt -and (Test-Path -LiteralPath $root))) {
        throw 'Choose an unused alias or use -Adopt to register a GGUF already in its own folder.'
    }
    $metadata=foreach ($part in $parts) {
        $path=Join-Path $stem $part
        Assert-NumaPath $path $stem
        [void](Get-LlamaFile $root $part)
        Assert-Gguf $path
        $digest=(Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash
        if ($part -eq $name -and $ExpectedSha256 -and $ExpectedSha256 -ne $digest) { throw 'Source checksum mismatch.' }
        [ordered]@{name=$part; bytes=(Get-Item -LiteralPath $path).Length; sha256=$digest.ToLowerInvariant()}
    }
    if (!$ContextSize) { $ContextSize=if ($Kind -eq 'chat') {6144} else {2048} }
    $definition=[ordered]@{
        version=1; alias=$Alias; kind=$Kind.ToLowerInvariant(); file=$name; files=@($metadata)
        context=$ContextSize; pooling=$(if ($Kind -eq 'embedding') { $Pooling.ToLowerInvariant() } else { $null })
        moe=$Moe; source='local'
    }
    # Publish the manifest last. A failed transfer cannot expose an incomplete
    # model to the discovery or launch paths. Never replace an existing file.
    $created=[Collections.Generic.List[string]]::new()
    if (!$Adopt) { [void][IO.Directory]::CreateDirectory($root) }
    try {
        if (!$Adopt) {
            foreach ($item in $metadata) {
                $src=Join-Path $stem $item.name
                $dst=Get-LlamaFile $root $item.name
                if ($Move) {
                    if ((Resolve-Path -LiteralPath $src).ProviderPath -ne $src -or
                        [IO.Path]::GetDirectoryName($src) -ne $stem -or
                        [IO.Path]::GetDirectoryName($dst) -ne $root -or (Test-Path -LiteralPath $dst)) {
                        throw 'Unexpected source or destination for model move.'
                    }
                    Assert-NumaPath $src $stem
                    [IO.File]::Move($src,$dst)
                    $created.Add($dst)
                    if ((Get-FileHash -LiteralPath $dst).Hash -ne $item.sha256) {throw 'Moved GGUF differs from its manifest.'}
                    continue
                }
                $read=[IO.File]::OpenRead($src)
                try {
                    $write=[IO.File]::Open($dst,'CreateNew','Write','None')
                    $created.Add($dst)
                    try { $read.CopyTo($write,1048576) } finally { $write.Dispose() }
                } finally { $read.Dispose() }
                if ((Get-FileHash -LiteralPath $dst).Hash -ne $item.sha256) { throw 'Transferred GGUF differs from its source.' }
            }
        }
        $json=$definition | ConvertTo-Json -Depth 5
        $out=[IO.File]::Open($manifest,'CreateNew','Write','None')
        $created.Add($manifest)
        try {
            $bytes=$numaUtf8.GetBytes($json)
            $out.Write($bytes,0,$bytes.Length)
        } finally { $out.Dispose() }
        Get-NumaModels -SelectAlias $Alias | Select-Object Alias,Kind,Bytes,File
    } catch {
        foreach ($part in $created) {
            Assert-NumaPath $part $root
            if ($Move -and $part -ne $manifest) {
                $original=Join-Path $stem ([IO.Path]::GetFileName($part))
                Assert-NumaPath $original $stem
                if ([IO.File]::Exists($part) -and ![IO.File]::Exists($original)) {
                    [IO.File]::Move($part,$original)
                }
                continue
            }
            if ([IO.File]::Exists($part)) { Remove-Item -LiteralPath $part }
        }
        if (!$Adopt -and !(Get-ChildItem -LiteralPath $root -Force | Select-Object -First 1)) {
            Assert-NumaPath $root $llamaModels
            Remove-Item -LiteralPath $root
        }
        throw
    }
}

function Remove-NumaModel([string]$Alias,$Settings) {
    Assert-LlamaAlias $Alias
    if ((Get-NumaLlamaProcess) -or (Get-LlamaOwner)) { throw 'Stop the router before deleting model files.' }
    foreach ($route in $Settings.tasks.PSObject.Properties) {
        if ($route.Value -eq $Alias) { throw "Reassign $($route.Name) before removing $Alias." }
    }
    $entry=Get-NumaModels -SelectAlias $Alias -Verify
    if (!$entry) { throw 'No matching model.' }
    $root=$entry.Directory
    Assert-NumaPath $root $llamaModels
    if ([IO.Path]::GetDirectoryName($root) -ne $llamaModels) { throw 'Unexpected model folder.' }
    $manifest=Join-Path $root 'model.json'
    $files=@($manifest)
    foreach ($part in $entry.Manifest.files) {
        if ($part.name -notmatch '\.gguf$') { throw 'Non-GGUF sidecars require separate review.' }
        $files+=Get-LlamaFile $root $part.name
    }
    foreach ($file in $files) {
        Assert-NumaPath $file $root
        if ((Resolve-Path -LiteralPath $file).ProviderPath -ne $file -or
            [IO.Path]::GetDirectoryName($file) -ne $root) { throw 'Unverified model file.' }
    }
    # Any unrelated file, including licence material, stays in place. Remove
    # the registration first so a partial failure cannot start a damaged model.
    foreach ($file in $files) { Remove-Item -LiteralPath $file -ErrorAction Stop }
    if (!(Get-ChildItem -LiteralPath $root -Force | Select-Object -First 1)) {
        Assert-NumaPath $root $llamaModels
        Remove-Item -LiteralPath $root
    }
    Write-Output "Removed the $Alias registration and its verified GGUF files."
}
