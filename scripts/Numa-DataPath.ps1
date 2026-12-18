function Get-NumaDataRoot([string]$Project) {
    $projectRoot = [IO.Path]::GetFullPath($Project)
    $configured = $env:Numa__Data__Path
    $root = if ([string]::IsNullOrWhiteSpace($configured)) {
        Join-Path (Split-Path -Parent $projectRoot) 'NumaData'
    } else { $configured }
    if (![IO.Path]::IsPathRooted($root)) { $root = Join-Path $projectRoot $root }
    $full = [IO.Path]::GetFullPath($root).TrimEnd('\', '/')
    if ($full -eq $projectRoot -or $full.StartsWith($projectRoot + '\', [StringComparison]::OrdinalIgnoreCase)) {
        throw 'Numa data must be outside the application source tree.'
    }
    return $full
}
