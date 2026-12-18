#requires -Version 7.0
[CmdletBinding()]
param([string]$Books, [string]$ChecksAssembly, [switch]$Offline)

$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
. (Join-Path $PSScriptRoot 'Numa-DataPath.ps1')
if (!$Books) { $Books = Join-Path (Get-NumaDataRoot $root) 'books' }
$booksPath = (Resolve-Path -LiteralPath $Books).ProviderPath
if ($ChecksAssembly) { $ChecksAssembly = (Resolve-Path -LiteralPath $ChecksAssembly).ProviderPath }

Push-Location -LiteralPath $root
try {
    if ($ChecksAssembly) {
        dotnet $ChecksAssembly --release-gate $booksPath
        if ($LASTEXITCODE) { throw "Release gate exited with $LASTEXITCODE." }
    } else {
        & (Join-Path $PSScriptRoot 'Test-Isolated.ps1') -Configuration Release -Offline:$Offline -CheckArguments @('--release-gate', $booksPath)
    }
} finally {
    Pop-Location
}
