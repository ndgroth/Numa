#requires -Version 7.0
[CmdletBinding()]
param(
    [ValidateSet('Survey','Local','Score')][string]$Stage='Survey',
    [string]$Writer='mistral:latest',
    [string]$Reviewer='qwen3.5:9b',
    [string]$Directory,
    [switch]$Holdout,
    [string]$ChecksAssembly
)

$ErrorActionPreference='Stop'
$root=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
. (Join-Path $PSScriptRoot 'Numa-DataPath.ps1')
$data=Get-NumaDataRoot $root
if (!$Directory) { $Directory=Join-Path $data 'local/independent-literature' }
$base=(Resolve-Path -LiteralPath $Directory).ProviderPath
if ($base -eq $root -or $base.StartsWith($root+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)) {
    throw 'Keep evaluation inputs and measurements outside Numa.'
}
if (!$ChecksAssembly) { $ChecksAssembly=Join-Path $root 'tests/Numa.Checks/bin/Debug/net11.0/Numa.Checks.dll' }
if (!(Test-Path -LiteralPath $ChecksAssembly -PathType Leaf)) { throw 'Build the solution before evaluating books.' }
$stories=if ($Holdout) {'holdout'} else {'stories'}
$inputs=@(Get-ChildItem -LiteralPath (Join-Path $base $stories) -File -Filter '*.md' | Sort-Object Name)
if (!$Holdout -and $Stage -ne 'Score') {
    $list=Join-Path $base 'novels.txt'
    if (Test-Path -LiteralPath $list) {
        foreach ($entry in Get-Content -LiteralPath $list) {
            if (![string]::IsNullOrWhiteSpace($entry)) {
                $inputs+=Get-Item -LiteralPath ([IO.Path]::GetFullPath($entry.Trim(),$base))
            }
        }
    }
}
if ($inputs.Count -lt 1 -or $inputs.Count -gt 32) {throw 'Expected one to 32 manuscripts.'}
$results=Join-Path $base 'results'
foreach ($file in $inputs) {
    Write-Output $file.Name
    if ($Stage -eq 'Score') {
        $hash=(Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
        $keys=if ($Holdout) {'holdout-keys'} else {'keys'}
        $key=Join-Path $base $keys ($file.BaseName+'.json')
        $reports=@(Get-ChildItem -LiteralPath (Join-Path $results $hash) -File -Filter '*-v3*.json' |
            Where-Object Name -NotMatch '\.scores\.json$')
        if (!$reports.Count) {throw "Missing survey for $($file.Name)"}
        foreach ($report in $reports) {
            dotnet $ChecksAssembly --literature-score $file.FullName $report.FullName $key
            if ($LASTEXITCODE) {throw "Scoring failed for $($file.Name)"}
        }
    } else {
        $models=if ($Stage -eq 'Local') { @('--local',$Writer,$Reviewer) } else { @() }
        dotnet $ChecksAssembly --literature-survey $file.FullName $results @models
        if ($LASTEXITCODE) {throw "Survey failed for $($file.Name)"}
    }
}
