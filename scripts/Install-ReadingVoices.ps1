# Local, CPU-only playback for the reader and Studio. No manuscript data is sent.
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Numa-DataPath.ps1')
$root = Join-Path (Get-NumaDataRoot (Join-Path $PSScriptRoot '..')) 'local/reading-voices'
$revision = '1939ad2a8e416c0acfeecc08a694d14ef25f2231'
$source = "https://huggingface.co/onnx-community/Kokoro-82M-v1.0-ONNX/resolve/$revision"
$files = [ordered]@{
    'tokenizer.json' = '77a02c8e164413299b4b4c403b14f8e0e1c1b727db4d46a09d6327b861060a34'
    'voices/af_aoede.bin' = '4a004c33430762e2461eedb2013fad808ef4ab3121f5300f554476caf58d8361'
    'voices/af_bella.bin' = 'f69d836209b78eb8c66e75e3cda491e26ea838a3674257e9d4e5703cbaf55c8b'
    'voices/af_heart.bin' = 'd583ccff3cdca2f7fae535cb998ac07e9fcb90f09737b9a41fa2734ec44a8f0b'
    'voices/af_kore.bin' = '9be5221b6a941c04b561959b8ff0b06e809444dcc4ab7e75a7b23606f691819e'
    'voices/af_nova.bin' = '18778272caa0d0eebaea251c35fd635f038434f9eee5e691d02a174bd328414f'
    'voices/af_sarah.bin' = '4409fbc125afabacc615d94db5398d847006a737b0247d6892b7a9a0007a2f0a'
    'voices/af_sky.bin' = '4435255c9744f3f31659e0d714ab7689bf65d9e77ec1cce060f083912614f0b9'
    'voices/am_fenrir.bin' = 'c27989f741f7ee34d273a39d8a595cc0837d35f5ced9a29b7cc162614616df43'
    'voices/am_michael.bin' = '1d1f21dd8da39c30705cd4c75d039d265e9bc4a2a93ed09bc9e1b1225eb95ba1'
    'voices/am_onyx.bin' = 'da5d135b424164916d75a68ffb4c2abce3d7d5ccc82dd1ee6cf447ce286145e6'
    'voices/am_puck.bin' = 'fcf73c989033e9233e0b98713eca600c8c74dcc1614b37009d5450ff4a2274a0'
    'voices/bf_alice.bin' = '08afa6ba24da61ea5e8efa139e5aadc938d83f0a6da5a900adaf763ac1da5573'
    'voices/bf_emma.bin' = '669fe0647f9dd04fcab92f1439a40eeb4c8b4ab1f82e4996fe3d918ce4a63b73'
    'voices/bf_isabella.bin' = '3754352c4aaa46d17f27654ab7518d65b62ad6163a0f55a5f4330c2da2c4e94f'
    'voices/bf_lily.bin' = '5e0ee32ebe64a467124976b14e69590746f1c4ce41a12b587a50c862edfea335'
    'voices/bm_daniel.bin' = '6b3194bbceffb746733cbc22c8f593dd44e401a71d53895a2dca891bc595a1e8'
    'voices/bm_fable.bin' = 'f889083196807b4adb15e9204252165f503b8d33d3982e681c52443c49d798f1'
    'voices/bm_george.bin' = 'c4b235a4c1f2cd3b939fed08b899ce9385638b763f7b73a59616c4fc9bd6c9bc'
    'voices/bm_lewis.bin' = 'b8f671cef828c30e66fdf0b0756a76bba58f6bb3398cbbf27058642acbcedb97'
    'voices/ef_dora.bin' = 'f66ec66bd295acb18372e37008533a9a3228483ccd294e7538d5d9294ac9a532'
    'voices/em_alex.bin' = '27809e9eafdcbcfff90a3016c697568676531de2a2c39cee29c96c7bd6b83e95'
    'voices/ff_siwis.bin' = 'a35f5675ad08948e326ae75fd0ea16ba5d0042e4f76b5f3d1df77d0a48c54861'
    'voices/hf_alpha.bin' = '040be6a4425411cc01fda5fd06693c76bfa78572632852bc8cda9c99232ffb56'
    'voices/hf_beta.bin' = 'cd83ae0bb9b2e4e4fb92b4973bd8d1822ca0036d3c498bf4fc89aa8e33917cc7'
    'voices/hm_omega.bin' = 'b02d9222d9ed00ce26b302173a862c2c93f96cc40b5c422b8d14910b9ff34137'
    'voices/hm_psi.bin' = '644daf88ba8aeb7bd08950bbdcd4453bb280864e49dc4df93fabc6be32e03f37'
    'voices/if_sara.bin' = '409b69248798fcdc2542330c76953d230710f19b057e59cb82fdc3c4cf71265c'
    'voices/im_nicola.bin' = 'bc578e510d52a96d6940d46f12e96d7b3df00905dbea075113226d100e6e1ab0'
    'voices/jf_alpha.bin' = '56b479360aad9f367aeb8cef908f9201cf48b4555e488c5f4590c9dfcd978bb6'
    'voices/jf_gongitsune.bin' = '0f1181f3772d27b7c12aaf4bcd71e31b186c4146e330d074a3dc64ee392af396'
    'voices/jf_nezumi.bin' = '13cb71eebb0b48739d444558322aa35a8c9a489b80e1e631f14d2e6aea93026b'
    'voices/jf_tebukuro.bin' = '29c6c0561b4288d59639677bebe7533c919743d5ea68d0d2ae992644beea6696'
    'voices/jm_kumo.bin' = '09e959d239724c734d65661f06f14cdabcddfd476bfaaad905a937099ae9e64f'
    'voices/pf_dora.bin' = '3da7b5b2d91847ebf5646f57631af6ececae3c29a89cd300f06edf9aa6cfe9ee'
    'voices/pm_alex.bin' = '0175c753f59c54e7fd5a995bedef0c5ff2fb67e0043dd3dcb2ae74ec2acbeb2a'
    'onnx/model_quantized.onnx' = 'fbae9257e1e05ffc727e951ef9b9c98418e6d79f1c9b6b13bd59f5c9028a1478'
}

foreach ($folder in @((Split-Path $root), $root, (Join-Path $root 'voices'), (Join-Path $root 'onnx'))) {
    $directory = [IO.Directory]::CreateDirectory($folder)
    if ($directory.Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw "Expected a physical directory at $folder"
    }
}

foreach ($file in $files.Keys) {
    $path = Join-Path $root $file
    if (Test-Path -LiteralPath $path) {
        if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $files[$file]) {
            throw "Unexpected file at $path. Move it aside before installing voices."
        }
        continue
    }
    $temp = Join-Path $root ([IO.Path]::GetRandomFileName())
    Write-Host "Downloading $file"
    try {
        Invoke-WebRequest -Uri "$source/$file" -OutFile $temp -TimeoutSec 180 -MaximumRetryCount 2
        if ((Get-FileHash -LiteralPath $temp -Algorithm SHA256).Hash -ne $files[$file]) {
            throw "Checksum mismatch for $file"
        }
        Move-Item -LiteralPath $temp -Destination $path
    } finally {
        if (Test-Path -LiteralPath $temp -PathType Leaf) { Remove-Item -LiteralPath $temp }
    }
}
Write-Host "Kokoro neural voices are ready in $root."
