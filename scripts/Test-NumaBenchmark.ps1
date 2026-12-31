#requires -Version 7.0
# Synthetic timing and request checks. No sockets or local model files are used.
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'Measure-NumaWorkers.ps1')

$one=@{slots=1; medianTokensPerSecond=100; singleMs=1000; worstPairMs=2000}
$two=@{slots=2; medianTokensPerSecond=112; singleMs=1150; worstPairMs=1900; freeVramMiB=700}
$gpu=@{vramMiB=8192}
if ((Get-ReaderRecommendation $one $two $gpu) -ne 2) { throw 'Rejected a safe measured improvement.' }
foreach ($change in @(@{medianTokensPerSecond=107},@{singleMs=1251},@{worstPairMs=2201},@{freeVramMiB=511},
    @{freeVramMiB=$null},@{slots=1})) {
    $slower=$two.Clone()
    foreach ($key in $change.Keys) { $slower[$key]=$change[$key] }
    if ((Get-ReaderRecommendation $one $slower $gpu) -ne 1) { throw 'Recommended concurrency without safe headroom.' }
}

if (!('NumaCalibrationFixture' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

public sealed class NumaCalibrationFixture : HttpMessageHandler {
    private readonly TaskCompletionSource<bool> pair = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public int Calls;
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) {
        if (request.RequestUri.AbsolutePath != "/v1/chat/completions" || request.Method != HttpMethod.Post)
            throw new InvalidOperationException();
        if (Interlocked.Increment(ref Calls) == 2) pair.TrySetResult(true);
        await pair.Task.WaitAsync(token);
        return new HttpResponseMessage(HttpStatusCode.OK) {
            Content = new StringContent("{\"model\":\"sample\",\"usage\":{\"completion_tokens\":64}," +
                "\"choices\":[{\"message\":{\"content\":\"Harbour\"}}]}")
        };
    }
}
'@
}
$fake=[NumaCalibrationFixture]::new()
$client=[Net.Http.HttpClient]::new($fake)
try {
    $client.BaseAddress=[Uri]'http://127.0.0.1:1/'
    $client.Timeout=[TimeSpan]::FromSeconds(5)
    $result=Measure-ReaderBatch $client 'sample' 1 2
    if ($fake.Calls -ne 2 -or $result.tokens -ne 128 -or $result.tokensPerSecond -le 0) {
        throw 'Overlapping requests were not measured as a pair.'
    }
    try { [void](Measure-ReaderBatch $client 'other' 2 1); throw 'Accepted a mismatched model.' }
    catch { if ($_.Exception.Message -ne 'Unverified benchmark response.') { throw } }
} finally { $client.Dispose() }
Write-Output 'Passed paired generation, alias verification, throughput, latency and VRAM calibration rules.'
