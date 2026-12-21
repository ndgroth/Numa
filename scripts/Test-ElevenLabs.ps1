#requires -Version 7.0
[CmdletBinding()]
param([switch]$Offline)

$ErrorActionPreference = 'Stop'
$reader = [xml](Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot '../src/Numa.Web/Numa.Web.csproj'))
$studio = [xml](Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot '../src/Numa.BookStudio/Numa.BookStudio.csproj'))
$id = $reader.Project.PropertyGroup.UserSecretsId
if (!$id -or $id -ne $studio.Project.PropertyGroup.UserSecretsId) {
    throw 'The reader and Book Studio must share the same development secrets store.'
}

# Keep both the CLI output and parse errors private. They can contain other provider keys.
try {
    $lines = @(& dotnet user-secrets list --json --id $id 2>$null)
    if ($LASTEXITCODE -ne 0) { throw 'Read failed.' }
    $start = [array]::IndexOf($lines, '//BEGIN')
    $end = [array]::IndexOf($lines, '//END')
    if ($start -lt 0 -or $end -le $start + 1) { throw 'Missing JSON.' }
    $settings = ($lines[($start+1)..($end-1)] -join [Environment]::NewLine) | ConvertFrom-Json -AsHashtable
} catch {
    throw 'Could not load Numa User Secrets. Check the JSON syntax in Manage User Secrets for Numa.Web.'
} finally {
    $lines = $null
}

try {
    $key = $settings['Numa:Ai:Tasks:SoundEffects:ApiKey']
    if ([string]::IsNullOrWhiteSpace($key)) { throw 'Set Numa:Ai:Tasks:SoundEffects:ApiKey in Numa User Secrets.' }
    if ($settings['Numa:Ai:Tasks:SoundEffects:Enabled'] -ne 'true') {
        throw 'Set Numa:Ai:Tasks:SoundEffects:Enabled to true in Numa User Secrets to enable sound effects.'
    }
    if (($null -ne $env:Numa__Ai__Tasks__SoundEffects__ApiKey -and $env:Numa__Ai__Tasks__SoundEffects__ApiKey -cne $key) -or
        ($null -ne $env:Numa__Ai__Tasks__SoundEffects__Enabled -and $env:Numa__Ai__Tasks__SoundEffects__Enabled -ne 'true')) {
        throw 'An environment variable overrides the sound effects settings in Numa User Secrets.'
    }
    Write-Host 'The shared Numa User Secrets store contains an ElevenLabs key and enables sound effects.'
    if ($Offline) { return }
    try {
        $subscription = Invoke-RestMethod -Uri 'https://api.elevenlabs.io/v1/user/subscription' `
            -Headers @{ 'xi-api-key' = $key } -Method Get -MaximumRedirection 0 -TimeoutSec 15 `
            -Verbose:$false -Debug:$false
    } catch {
        if ([int]$_.Exception.Response.StatusCode -in 401,403) {
            throw 'ElevenLabs denied the subscription check. Check the key and User access.'
        }
        throw 'The subscription check failed. Check connectivity to api.elevenlabs.io.'
    }
    if (!$subscription.tier) { throw 'ElevenLabs did not return a subscription tier.' }
    Write-Host "ElevenLabs subscription verified ($($subscription.tier)). No audio generated."
} finally {
    $settings = $key = $null
}
