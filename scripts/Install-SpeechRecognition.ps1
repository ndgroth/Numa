# Download only the pinned English ONNX recognizer. All audio stays local.
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Numa-DataPath.ps1')
$root = Join-Path (Get-NumaDataRoot (Join-Path $PSScriptRoot '..')) 'local/reading-voices'
$revision = 'a19f851b3d42865797e410752b4c570c871e4825'
$source = "https://huggingface.co/Xenova/wav2vec2-base-960h/resolve/$revision/onnx/model_quantized.onnx"
$sha = 'cd5040c147381580ed73258143dd8e0c28e800a09e74ee42ee2b3e8cb4d760a3'
$folder = Join-Path $root 'recognition'
foreach ($directory in @((Split-Path $root), $root, $folder)) {
    if ([IO.Directory]::CreateDirectory($directory).Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw "Expected a physical directory at $directory"
    }
}
$model = Join-Path $folder 'wav2vec2-base-960h-int8.onnx'
if (Test-Path -LiteralPath $model) {
    if ((Get-FileHash -LiteralPath $model -Algorithm SHA256).Hash -ne $sha) {
        throw "Unexpected file at $model. Move it aside before installation."
    }
} else {
    $temp = Join-Path $folder ([IO.Path]::GetRandomFileName())
    try {
        $ProgressPreference = 'SilentlyContinue'
        Invoke-WebRequest -Uri $source -OutFile $temp -TimeoutSec 300 -MaximumRetryCount 2
        if ((Get-FileHash -LiteralPath $temp -Algorithm SHA256).Hash -ne $sha) {
            throw 'The downloaded recognition model failed its SHA-256 check.'
        }
        Move-Item -LiteralPath $temp -Destination $model
    } finally {
        if (Test-Path -LiteralPath $temp -PathType Leaf) { Remove-Item -LiteralPath $temp }
    }
}
Write-Output "Verified English speech recognizer at $model"
