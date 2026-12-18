# Run in Windows PowerShell, which includes the WinRT projection used by Windows OCR.
$ErrorActionPreference = 'Stop'
[Console]::InputEncoding = New-Object Text.UTF8Encoding($false)
[Console]::OutputEncoding = New-Object Text.UTF8Encoding($false)
try {
    Add-Type -AssemblyName System.Runtime.WindowsRuntime
    $null = [Windows.Storage.StorageFile,Windows.Storage,ContentType=WindowsRuntime]
    $null = [Windows.Data.Pdf.PdfDocument,Windows.Data.Pdf,ContentType=WindowsRuntime]
    $null = [Windows.Data.Pdf.PdfPageRenderOptions,Windows.Data.Pdf,ContentType=WindowsRuntime]
    $null = [Windows.Storage.Streams.InMemoryRandomAccessStream,Windows.Storage.Streams,ContentType=WindowsRuntime]
    $null = [Windows.Graphics.Imaging.BitmapDecoder,Windows.Graphics.Imaging,ContentType=WindowsRuntime]
    $null = [Windows.Graphics.Imaging.SoftwareBitmap,Windows.Graphics.Imaging,ContentType=WindowsRuntime]
    $null = [Windows.Media.Ocr.OcrEngine,Windows.Foundation,ContentType=WindowsRuntime]
    $null = [Windows.Media.Ocr.OcrResult,Windows.Foundation,ContentType=WindowsRuntime]
    $null = [Windows.Foundation.IAsyncAction,Windows.Foundation,ContentType=WindowsRuntime]
    $asTask = [System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {
        $_.Name -eq 'AsTask' -and $_.IsGenericMethod -and $_.GetParameters().Length -eq 1 -and
            $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1'
    } | Select-Object -First 1
    $asActionTask = [System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {
        $_.Name -eq 'AsTask' -and !$_.IsGenericMethod -and $_.GetParameters().Length -eq 1 -and
            $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncAction'
    } | Select-Object -First 1
    function AwaitResult($operation, [Type]$resultType) {
        $task = $asTask.MakeGenericMethod($resultType).Invoke($null, @($operation))
        return $task.GetAwaiter().GetResult()
    }

    $request = [Console]::In.ReadToEnd() | ConvertFrom-Json
    $engine = [Windows.Media.Ocr.OcrEngine]::TryCreateFromUserProfileLanguages()
    if (!$engine) {
        $language = [Windows.Media.Ocr.OcrEngine]::AvailableRecognizerLanguages | Select-Object -First 1
        if (!$language) { throw 'No OCR language is installed. Add an OCR language in Windows Settings or import a searchable PDF.' }
        $engine = [Windows.Media.Ocr.OcrEngine]::TryCreateFromLanguage($language)
    }
    $file = AwaitResult ([Windows.Storage.StorageFile]::GetFileFromPathAsync([string]$request.path)) ([Windows.Storage.StorageFile])
    $document = AwaitResult ([Windows.Data.Pdf.PdfDocument]::LoadFromFileAsync($file)) ([Windows.Data.Pdf.PdfDocument])
    $maxEdge = [Math]::Min(3000, [Windows.Media.Ocr.OcrEngine]::MaxImageDimension)
    foreach ($number in $request.pages) {
        $page = $document.GetPage([uint32]($number - 1))
        $stream = [Windows.Storage.Streams.InMemoryRandomAccessStream]::new()
        $bitmap = $null
        try {
            $scale = [Math]::Min(2.5, $maxEdge / [Math]::Max($page.Size.Width, $page.Size.Height))
            $options = [Windows.Data.Pdf.PdfPageRenderOptions]::new()
            $options.DestinationWidth = [uint32][Math]::Max(1, [Math]::Round($page.Size.Width * $scale))
            $options.DestinationHeight = [uint32][Math]::Max(1, [Math]::Round($page.Size.Height * $scale))
            $operation = $page.RenderToStreamAsync($stream, $options)
            $task = $asActionTask.Invoke($null, @($operation))
            $task.GetAwaiter().GetResult() | Out-Null
            $stream.Seek(0)
            $decoder = AwaitResult ([Windows.Graphics.Imaging.BitmapDecoder]::CreateAsync($stream)) ([Windows.Graphics.Imaging.BitmapDecoder])
            $bitmap = AwaitResult ($decoder.GetSoftwareBitmapAsync()) ([Windows.Graphics.Imaging.SoftwareBitmap])
            $result = AwaitResult ($engine.RecognizeAsync($bitmap)) ([Windows.Media.Ocr.OcrResult])
            $lines = @(foreach ($line in $result.Lines) {
                if ($line.Words.Count -eq 0) { continue }
                $left = [double]::PositiveInfinity; $top = [double]::PositiveInfinity
                $right = 0.0; $bottom = 0.0
                foreach ($word in $line.Words) {
                    $box = $word.BoundingRect
                    $left = [Math]::Min($left, $box.X); $top = [Math]::Min($top, $box.Y)
                    $right = [Math]::Max($right, $box.X + $box.Width); $bottom = [Math]::Max($bottom, $box.Y + $box.Height)
                }
                @{ text=$line.Text; left=$left; top=$top; right=$right; bottom=$bottom }
            })
            $response = @{page=$number; language=$engine.RecognizerLanguage.LanguageTag; width=$bitmap.PixelWidth; height=$bitmap.PixelHeight; lines=$lines}
            [Console]::Out.WriteLine(($response | ConvertTo-Json -Compress -Depth 4))
        }
        finally {
            if ($bitmap) { $bitmap.Dispose() }
            $stream.Dispose()
            $page.Dispose()
        }
    }
}
catch {
    [Console]::Error.WriteLine($_.Exception.Message)
    exit 1
}
