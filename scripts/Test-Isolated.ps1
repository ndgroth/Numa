#requires -Version 7.0
[CmdletBinding()]
param(
    [switch]$BuildOnly,
    [switch]$Offline,
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Debug',
    [string[]]$CheckArguments = @(),
    [object[]]$CheckGroup = @()
)

$ErrorActionPreference = 'Stop'
# A comma-delimited list also works with pwsh -File, which accepts only
# one string per named array parameter. Run each group in its own process.
$groups = [System.Collections.Generic.List[string[]]]::new()
foreach ($item in $CheckGroup) {
    if ($item -is [array]) {
        $groups.Add([string[]]$item)
    } else {
        foreach ($switchName in ([string]$item -split ',')) {
            $groups.Add([string[]]@($switchName.Trim()))
        }
    }
}
if ($groups.Count -gt 0) {
    if ($BuildOnly -or $CheckArguments.Count -gt 0) {
        throw 'Use -CheckGroup on its own for multiple checks, or -CheckArguments for one check.'
    }
    foreach ($group in $groups) {
        if ($group.Count -eq 0 -or $group[0] -cnotmatch '^--[a-z][a-z0-9-]*$') {
            throw 'Each check group must begin with a switch such as --book-context.'
        }
    }
}
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$local = Join-Path $root 'local'
$work = Join-Path $local 'isolated-checks'
$artifacts = Join-Path $work 'artifacts'
$marker = Join-Path $work '.numa-checks-v1'

function Assert-NumaCheckPath([string]$Path) {
    if ([IO.File]::GetAttributes($Path) -band [IO.FileAttributes]::ReparsePoint) {
        throw "Refusing to follow a link at $Path"
    }
}

function Clear-NumaCheckArtifacts {
    if (!(Test-Path -LiteralPath $artifacts)) { return }
    foreach ($path in @($local, $work, $artifacts)) { Assert-NumaCheckPath $path }
    $resolved = (Resolve-Path -LiteralPath $artifacts).ProviderPath
    if ($resolved -ne (Join-Path $root 'local/isolated-checks/artifacts')) {
        throw "Unexpected output path $resolved"
    }
    foreach ($dir in [IO.Directory]::EnumerateDirectories($resolved, '*', [IO.SearchOption]::AllDirectories)) {
        Assert-NumaCheckPath $dir
    }
    [IO.Directory]::Delete($resolved, $true)
}

if (!(Test-Path -LiteralPath (Join-Path $root 'Numa.slnx'))) { throw 'Missing Numa solution.' }
[void][IO.Directory]::CreateDirectory($local)
Assert-NumaCheckPath $local
if (!(Test-Path -LiteralPath $work)) {
    [void][IO.Directory]::CreateDirectory($work)
    [IO.File]::Open($marker, 'CreateNew', 'Write', 'None').Dispose()
}
Assert-NumaCheckPath $work
if (!(Test-Path -LiteralPath $marker -PathType Leaf)) { throw "Unrecognized directory $work" }
Assert-NumaCheckPath $marker
$previousTelemetry = $env:DOTNET_CLI_TELEMETRY_OPTOUT
$lock = [IO.File]::Open($marker, 'Open', 'ReadWrite', 'None')
try {
    # Restricted Windows sessions cannot read the CLI telemetry registry key.
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    Push-Location -LiteralPath $root
    try {
        # Clear an interrupted run only after acquiring exclusive ownership.
        Clear-NumaCheckArtifacts
        $restoreOptions = @()
        if ($Offline) {
            # Use only already cached packages. Keep normal online audits enabled by default.
            $emptyFeed = [IO.Directory]::CreateDirectory((Join-Path $artifacts 'empty-feed'))
            $restoreOptions = @("-p:RestoreSources=$($emptyFeed.FullName)", '-p:NuGetAudit=false')
        }
        dotnet build Numa.slnx -c $Configuration -warnaserror --artifacts-path $artifacts --disable-build-servers -m:1 @restoreOptions
        if ($LASTEXITCODE) { throw "Build exited with $LASTEXITCODE" }
        $bin = Join-Path $artifacts 'bin'
        $nested = Get-ChildItem -LiteralPath $bin -Directory -Recurse -Force |
            Where-Object Name -In 'bin','obj' | Select-Object -First 1
        if ($nested) { throw "Nested build output found at $($nested.FullName)" }
        if (!$BuildOnly) {
            $configurationFolder = $Configuration.ToLowerInvariant()
            $checks = Join-Path $bin "Numa.Checks/$configurationFolder/Numa.Checks.dll"
            if ($groups.Count -eq 0) {
                dotnet $checks @CheckArguments
                if ($LASTEXITCODE) { throw "Checks exited with $LASTEXITCODE" }
            } else {
                $failed = [System.Collections.Generic.List[string]]::new()
                foreach ($group in $groups) {
                    Write-Host "Running $($group[0])"
                    dotnet $checks @group
                    if ($LASTEXITCODE) { $failed.Add("$($group[0]) (exit $LASTEXITCODE)") }
                }
                if ($failed.Count -gt 0) { throw "Failed checks: $($failed -join ', ')" }
            }
        }
    } finally {
        Pop-Location
        Clear-NumaCheckArtifacts
    }
} finally {
    $lock.Dispose()
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = $previousTelemetry
}
