#requires -Version 7.0
<#
  Compare the real, bundled reader worker at one and two slots using only
  synthetic requests. Requires a maintenance window: the manager refuses to
  stop busy workers. A failed trial restores the previous configuration.
#>
[CmdletBinding()]
param([switch]$Apply,[ValidateRange(2,8)][int]$Rounds=3)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'Start-Local.ps1')
. (Join-Path $PSScriptRoot 'Numa-Llama.ps1')
$manager=Join-Path $PSScriptRoot 'Numa-Models.ps1'

function Measure-ReaderBatch([Net.Http.HttpClient]$Client,[string]$Model,[int]$Round,[int]$Count) {
    $requests=@()
    $bodies=@()
    $elapsed=[Diagnostics.Stopwatch]::StartNew()
    $tokens=0
    try {
        for ($i=0; $i -lt $Count; $i++) {
            $body=@{
                model=$Model; stream=$false; max_tokens=64; temperature=0; ignore_eos=$true
                chat_template_kwargs=@{enable_thinking=$false}
                messages=@(@{role='user';content="Trial $Round-$i. Describe a quiet harbour and its fishing boats in 150 words."})
            }
            $content=[Net.Http.StringContent]::new(($body | ConvertTo-Json -Compress -Depth 5),[Text.Encoding]::UTF8,'application/json')
            $bodies+=$content
            $requests+=$Client.PostAsync('v1/chat/completions',$content)
        }
        [void][Threading.Tasks.Task]::WhenAll([Threading.Tasks.Task[]]$requests).GetAwaiter().GetResult()
        $elapsed.Stop()
        foreach ($request in $requests) {
            $response=$request.GetAwaiter().GetResult()
            [void]$response.EnsureSuccessStatusCode()
            $result=$response.Content.ReadAsStringAsync().GetAwaiter().GetResult() | ConvertFrom-Json
            if ($result.model -cne $Model -or !$result.choices[0].message.content -or $result.usage.completion_tokens -lt 1) {
                throw 'Unverified benchmark response.'
            }
            $tokens+=$result.usage.completion_tokens
        }
        [pscustomobject]@{elapsedMs=[Math]::Round($elapsed.Elapsed.TotalMilliseconds); tokens=$tokens
            tokensPerSecond=[Math]::Round($tokens/$elapsed.Elapsed.TotalSeconds,2)}
    } finally {
        foreach ($request in $requests) {
            if ($request.IsCompletedSuccessfully) {
                $request.Result.Dispose()
            }
        }
        foreach ($body in $bodies) { $body.Dispose() }
    }
}

function Measure-ReaderWidth($Model,[int]$Width) {
    $timer=[Diagnostics.Stopwatch]::StartNew()
    [void](& $manager Load -Alias $Model.Alias)
    $timer.Stop()
    $gate=Enter-LlamaSwitch
    try {
        $lease=[IO.File]::Open((Join-Path $Model.Directory 'model.json'),'Open','Read','Read')
    } finally { $gate.Dispose() }
    $handler=[Net.Http.HttpClientHandler]::new()
    $handler.UseProxy=$false
    $handler.AllowAutoRedirect=$false
    $client=[Net.Http.HttpClient]::new($handler)
    try {
        $client.BaseAddress=[Uri]"http://127.0.0.1:$llamaPort/"
        $client.Timeout=[TimeSpan]::FromSeconds(120)
        $client.MaxResponseContentBufferSize=131072
        $client.DefaultRequestHeaders.Authorization=[Net.Http.Headers.AuthenticationHeaderValue]::new(
            'Bearer',[IO.File]::ReadAllText($llamaKey).Trim())
        $owner=Get-LlamaOwner
        $slots=@(Invoke-LlamaRequest 'slots' $Model.Alias)
        if ($owner.parallel -ne $Width -or $slots.Count -ne $Width -or $slots.is_processing -contains $true) {
            throw 'The worker is busy or has an unexpected slot count.'
        }
        [void](Measure-ReaderBatch $client $Model.Alias 0 1)
        $solo=Measure-ReaderBatch $client $Model.Alias 1 1
        $samples=foreach ($round in 1..$Rounds) {
            if ((Get-NumaLlamaProcess -RequireListener).Id -ne $owner.process) { throw 'Router changed during calibration.' }
            Measure-ReaderBatch $client $Model.Alias ($round+1) 2
        }
        $free=$null
        if (Get-Command nvidia-smi.exe -CommandType Application -ErrorAction SilentlyContinue) {
            $reading=@(& nvidia-smi.exe --query-gpu=memory.free --format=csv,noheader,nounits 2>$null)
            if ($reading[0] -match '^\d+$') { $free=[int]$reading[0] }
        }
        $rates=@($samples.tokensPerSecond | Sort-Object)
        $middle=[int][Math]::Floor($rates.Count/2)
        [pscustomobject]@{
            slots=$Width; loadMs=$timer.ElapsedMilliseconds; singleMs=$solo.elapsedMs; freeVramMiB=$free
            medianTokensPerSecond=($rates[$middle]+$rates[$rates.Count-1-$middle])/2
            worstPairMs=($samples.elapsedMs | Measure-Object -Maximum).Maximum
            pairs=$samples
        }
    } finally { $client.Dispose(); $lease.Dispose() }
}

function Get-ReaderRecommendation($One,$Two,$Plan) {
    if ($One.slots -ne 1 -or $Two.slots -ne 2 -or $One.medianTokensPerSecond -le 0 -or
        $Two.medianTokensPerSecond -lt 1.08*$One.medianTokensPerSecond -or
        $Two.singleMs -gt 1.25*$One.singleMs -or $Two.worstPairMs -gt 1.10*$One.worstPairMs -or
        ($Plan.vramMiB -and $Two.freeVramMiB -lt 512)) { return 1 }
    return 2
}

if ($MyInvocation.InvocationName -eq '.') { return }
$plan=Get-LlamaPlan (Get-LlamaSettings)
if (!$plan.reader) { throw 'Install the configured reader model before benchmarking.' }
$model=Get-NumaModels -SelectAlias $plan.reader
if ($model.Manifest.moe) { throw 'The MoE worker has a single slot.' }
$started=Get-NumaLlamaProcess
$trialFile=Join-Path $llamaHome ("benchmark-"+[Guid]::NewGuid().ToString('N')+'.json')
$resultFile=Join-Path $llamaHome 'numa-benchmark.json'
$changed=$false
try {
    $widths=foreach ($width in 1,2) {
        $settings=Get-LlamaSettings
        $settings | Add-Member -NotePropertyName parallel -NotePropertyValue $width -Force
        Write-LlamaText $trialFile ($settings | ConvertTo-Json -Depth 5)
        Write-Host "Measuring $($model.Alias) with $width slot(s)."
        [void](& $manager Restart -Settings $trialFile)
        $changed=$true
        Measure-ReaderWidth $model $width
    }
    $recommendation=Get-ReaderRecommendation $widths[0] $widths[1] $plan
    $report=[pscustomobject]@{version=1; measuredUtc=[DateTimeOffset]::UtcNow.ToString('O'); reader=$model.Alias
        ramMiB=$plan.ramMiB; vramMiB=$plan.vramMiB; recommendedSlots=$recommendation; samples=$widths}
    Write-LlamaText $resultFile ($report | ConvertTo-Json -Depth 6)
    if ($Apply) { [void](& $manager Configure -Parallel $recommendation) }
    $report
} finally {
    try {
        if ($changed) {
            if ($started) { [void](& $manager Restart) }
            else { [void](& $manager Stop) }
        }
    } finally {
        Assert-NumaPath $trialFile $llamaHome
        if (Test-Path -LiteralPath $trialFile) { Remove-Item -LiteralPath $trialFile }
    }
}
