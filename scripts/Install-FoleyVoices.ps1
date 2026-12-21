# Optional local OpenVoice V2 tone converter, exported to ONNX by Miyauel.
# openvoice.json records the original myshell-ai/OpenVoiceV2 checkpoint and export.
# The upstream MyShell.ai MIT license is installed alongside both graphs.
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Numa-DataPath.ps1')
$root = Get-NumaDataRoot (Join-Path $PSScriptRoot '..')
$revision = 'c09fab220395c805cd5f4c785e2716a0d7243995'
$source = "https://huggingface.co/Miyauel/openvoice-v2-onnx/resolve/$revision"
$files = [ordered]@{
    'LICENSE' = 'bb3541f421e6273d3a3e3dd5bdba2bd3b79a3c2eadca65cde9c62c2467903ac0'
    'openvoice.json' = 'dd02f9e89cf8cab9b4eb9a3239ac915feb703ee8afcb203f12dbc97b7f084656'
    'tone_encoder.onnx' = '48792fdb95ee11599bdf4d3651373a049f2663ee53596027527ffcc6ba3e030f'
    'tone_converter.onnx' = '8d03607f8657844f42fed754a2b1488313acf3a33af071ce2413c53f79bf5f6f'
}

foreach ($folder in @('.', 'local', 'reading-voices', 'openvoice-v2')) {
    $directory = [IO.Directory]::CreateDirectory((Join-Path $root $folder))
    if ($directory.Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw "Expected a physical directory at $($directory.FullName)"
    }
    $root = $directory.FullName
}

foreach ($file in $files.Keys) {
    $path = Join-Path $root $file
    if (Test-Path -LiteralPath $path) {
        $existing = Get-Item -LiteralPath $path -Force
        if ($existing.PSIsContainer -or ($existing.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
            (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $files[$file]) {
            throw "Unexpected file at $path. Move it aside before installing OpenVoice V2."
        }
        continue
    }
    $temp = Join-Path $root ([IO.Path]::GetRandomFileName())
    Write-Host "Downloading $file"
    try {
        Invoke-WebRequest -Uri "$source/$file" -OutFile $temp -TimeoutSec 300 -MaximumRetryCount 2
        if ((Get-FileHash -LiteralPath $temp -Algorithm SHA256).Hash -ne $files[$file]) {
            throw "Checksum mismatch for $file"
        }
        [IO.File]::Move($temp, $path)
    } finally {
        if (Test-Path -LiteralPath $temp -PathType Leaf) { Remove-Item -LiteralPath $temp }
    }
}
Write-Host "OpenVoice V2 Foley tone conversion is ready in $root."
