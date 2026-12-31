#requires -Version 5.1
<#
.SYNOPSIS
Align the local Nika 3.6.8 files after the PostgreSQL ID migration.
.DESCRIPTION
Run without options for a read-only preview. Close Numa and editors before -Apply.
The allowlist pins the final bytes of each metadata file to the reviewed migration.
Backups are kept under Numa\local\maintenance. No SQL, publishing or media edits.
#>
[CmdletBinding()]
param([switch]$Apply)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$dev = Split-Path -Parent $repo
$data = Join-Path $dev 'NumaData'
$source = Join-Path (Split-Path -Parent $dev) 'Prv\Nika'
$utf8 = [Text.UTF8Encoding]::new($false, $true)
$oldDigest = 'D063A33051A60833B5314B01C37EC271489AF44E19F6F1C34DD5F4C095A58495'
$newDigest = '39593DA350D3FA5E0BF7213C9AA4D0F271AD922729AE7124A5D6AB5ECBA8E402'
$oldBook = '3881e973296264ad46691063123f05cf8b46e59fe4fae18b39f13a409425172a'
$newBook = '4e5d44cd2e9817ae8946d360bb9ee142b5b39708b4b20384f5f0110a836665bc'

function Assert-PlainPath([string]$Path) {
    $item = Get-Item -LiteralPath $Path -Force
    while ($null -ne $item) {
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) {
            throw "Refusing a linked path at $($item.FullName)"
        }
        if ($item -is [IO.FileInfo]) { $item = $item.Directory } else { $item = $item.Parent }
    }
}

function Get-BytesHash([byte[]]$Bytes) {
    $sha = [Security.Cryptography.SHA256]::Create()
    try { return [BitConverter]::ToString($sha.ComputeHash($Bytes)).Replace('-', '') }
    finally { $sha.Dispose() }
}

function Get-CheckedHash([string]$Path) {
    Assert-PlainPath $Path
    $stream = [IO.File]::OpenRead($Path)
    try {
        $sha = [Security.Cryptography.SHA256]::Create()
        try { return [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-', '') }
        finally { $sha.Dispose() }
    } finally { $stream.Dispose() }
}

function Set-CheckedFile([string]$Path, [string]$Expected, [byte[]]$Bytes) {
    $temp = "$Path.$([Guid]::NewGuid().ToString('N')).tmp"
    $stream = [IO.File]::Open($temp, 'CreateNew', 'Write', 'None')
    try {
        try { $stream.Write($Bytes, 0, $Bytes.Length); $stream.Flush($true) }
        finally { $stream.Dispose() }
        if ((Get-CheckedHash $Path) -ne $Expected) { throw "File changed during migration at $Path" }
        [IO.File]::Replace($temp, $Path, [System.Management.Automation.Language.NullString]::Value)
    }
    finally { if ([IO.File]::Exists($temp)) { [IO.File]::Delete($temp) } }
}

$roots = @{ project = $source }
$moves = @()
foreach ($group in 'books','shop-previews') {
    $parent = Join-Path $data $group
    $old = Join-Path $parent 'gold-rush'
    $new = Join-Path $parent 'nika'
    if ((Test-Path -LiteralPath $old) -eq (Test-Path -LiteralPath $new)) {
        throw "Expected exactly one of gold-rush or nika under $parent. No folders will be merged."
    }
    if (Test-Path -LiteralPath $old -PathType Container) {
        $roots[$group] = $old
        $moves += [pscustomobject]@{ Old=$old; New=$new; Group=$group }
    } else { $roots[$group] = $new }
    Assert-PlainPath $roots[$group]
}
$edition = Join-Path $roots.books '3.6.8'
$other = Get-ChildItem -LiteralPath $roots.books -Directory -Force |
    Where-Object { $_.Name -match '^\d+\.\d+' -and $_.Name -ne '3.6.8' }
if ($other) { throw 'Another numbered edition is present. Review the package before renaming it.' }

# Root, relative path and expected SHA-256 after replacement. This also rejects
# unreviewed changes to a file before any writes take place.
$manifest = @'
books|3.6.8\authoring\cast-role-review.json|66ce0dd8959a8df8e63f44f6562914d6174e43e7d57ef4ec4aee001ca1d6070b
books|3.6.8\authoring\foley-sources.json|69d3b1869bd897bb65ebf13e4e57543edc9e3e510b71c060c8787a12d8b344eb
books|3.6.8\authoring\package-verification.json|03efd107e441ec947135ebb5cb0d8294022612d407179cb2396d6edb64f4dc88
books|3.6.8\authoring\project-world-index.json|d9452f3426de9267c52a04888a496d7c6ce7fe57d7deeffbe8fc8d8a69fa5852
books|3.6.8\authoring\publication-refresh.json|447a173810bbc81d65e84f89cce30df1b294e3451b221007422efc600afc616b
books|3.6.8\book.json|4e5d44cd2e9817ae8946d360bb9ee142b5b39708b4b20384f5f0110a836665bc
books|3.6.8\references.json|2f0dafb7840ec11730a3e61b861a035f065e42e9b48a62ae79d213c36d35f627
books|3.6.8\teasers\sequence.json|78f6166ca34b65b8688a4e36bc752b8f60d10c2ef627699de323ad44df945275
project|index.json|0d4e6998b02efdf949f2d31904502227e210ad1e8e9fa8034bf6c60f71d38d01
project|numa.md|c2d903a7dfc2cd80d136c43184812cbd157fcb3533a539a00bb594f2e66546bd
project|teasers\Production\01 - Fifty Dollars a Day\Photo plan.md|ca8499dc663785b34a6040acfb79728224ae1c49970793306c7f5068a25f40bf
project|teasers\Production\02 - The Photo Booth\Photo plan.md|bd593b0104a1af789d1760e442cca11547400ec7a65a03834f78d502bd5feb2d
project|teasers\Production\03 - Behind the Shelf\Photo plan.md|6499c5222b44a4218c50417f42a9bb64112f6bff6d845fd59a13e38c17495e06
project|teasers\Production\04 - The Night He Came Back\Photo plan.md|0e0cf86d94c8cbc638a130aee6e3a2c24138ff3a2e92ef091810b1586efbd317
project|teasers\Production\05 - The Dispenser Key\Photo plan.md|5a832af07aa42d2ead209236a22ec7b456d1b3cfc28c3434efb4130788ba56cd
project|teasers\Production\06 - All That Time\Photo plan.md|bbea7b4f4714a6139981d64c5b0d259b1229b9ba2e7974e54a5386830cb67436
project|teasers\Production\07 - Nine O’Clock\Photo plan.md|653acd183fe8fd2c26550fa1c99cd1894786068a1e49b97a5099d8f3ed0349b1
project|teasers\Production\08 - At the Snap of Her Fingers\Photo plan as rendered.txt|894f9bac2d1d7991f1769b1c5f9d49d39f78d5342ea9af256960925d494c0db4
project|teasers\Production\08 - At the Snap of Her Fingers\Photo plan.md|894f9bac2d1d7991f1769b1c5f9d49d39f78d5342ea9af256960925d494c0db4
project|teasers\index.json|a430b6611468049d23303e296d1ff699bb82ccb65ee792a20c553e8aedb24095
project|world-details\continuity\numa-cast-identities.json|45c86a57be7cbe93a1afd2754f337078c07ccef12ed39efba1be99b1a729d39b
project|world-details\continuity\numa-chapters.json|8e897a7e57d234419fb9e732707791241898059f0a92f8c5fc4b91b849d817b8
project|world-details\continuity\numa-character-profiles.json|1b6146f63f214d5e2b7ad38f9b2156c0610f070e54dbab51ddafc1c2665626d9
project|world-details\continuity\numa-contact-limits.json|e7b46fbe546636513394b2bcb8980f6e9282abcbab18e55ff62fb61fa6e15ef5
project|world-details\continuity\numa-continuations.json|da2c5ef09b11581482fe31d37761a791dc4e2a1e69cbe09d45cf760303c5496f
project|world-details\continuity\numa-encounters.json|ad43c5de2a18f4f15db9915b1e0812c28f25556825596c5d876c7e2f4b4b5c62
project|world-details\continuity\numa-responses.json|8ec1fe2c58a46123dfd256da75df98e3bacc377d1b4a8b3a027136a1c9e8163c
project|world-details\continuity\numa-visible-actions.json|bf985516d946ea5f3f008fee60480908c64af8a8dccf73ff3c82d6ba7b9f5e60
project|world-details\index.json|69333dc4205e3e729197785fe478987f92a5290f88b3a3f61e754c1589fdc552
shop-previews|review\letter\teaser.json|da9a06523757dc588466bc2ef12726116eb3b28f578268c25b4585cf6a429953
shop-previews|teaser.json|f19cc1f83edba487bb82c2bdf7d13db05573c414c7bd14c8521d1c64d0891f7f
'@ | ConvertFrom-Csv -Delimiter '|' -Header Group,Relative,Hash
$changes = @()
foreach ($entry in $manifest) {
    $path = Join-Path $roots[$entry.Group] $entry.Relative
    Assert-PlainPath $path
    $bytes = [IO.File]::ReadAllBytes($path)
    $before = Get-BytesHash $bytes
    if ($before -eq $entry.Hash) { continue }
    $content = $utf8.GetString($bytes)
    if ($entry.Group -eq 'books') {
        $content = $content.Replace('"gold-rush"', '"nika"').Replace($oldBook, $newBook).Replace($oldDigest, $newDigest)
    } elseif ($entry.Relative.EndsWith('.json')) {
        $content = $content.Replace('"bookId": "gold-rush"', '"bookId": "nika"').Replace($oldDigest, $newDigest)
        if ($entry.Group -eq 'shop-previews' -and $entry.Relative -eq 'teaser.json') {
            $content = $content.Replace('"edition": "3.6.7"', '"edition": "3.6.8"').Replace(
                'BB6A24D6462C8FD397091DF84088139D97257262A771A2EBD55DC80BCA44E2BB', $newDigest)
        }
    } elseif ($entry.Relative -eq 'numa.md') {
        $content = $content.Replace('gold-rush', 'nika')
    } else {
        $content = $content.Replace('shop-previews/gold-rush/', 'shop-previews/nika/')
    }
    $after = $utf8.GetBytes($content)
    if ((Get-BytesHash $after) -ne $entry.Hash) {
        throw "This file differs from the reviewed version. No changes were made. Please check $path"
    }
    $changes += [pscustomobject]@{ Path=$path; Before=$before; After=$after; Entry=$entry }
}

Write-Host 'Checking the eight Shop clips and their posters against edition 3.6.8...'
foreach ($frame in 1..8) {
    foreach ($ext in 'jpg','mp4') {
        $file = "scene-$frame.$ext"
        $shopFile = Join-Path $roots['shop-previews'] $file
        if ((Get-CheckedHash $shopFile) -ne (Get-CheckedHash (Join-Path $edition "teasers\$file"))) {
            throw "Shop media differs from the published edition at $shopFile"
        }
    }
}

if (!$changes.Count -and !$moves.Count) { Write-Host 'Nika 3.6.8 is already aligned. No changes needed.'; return }
foreach ($change in $changes) { Write-Host "Update  $($change.Path)" }
foreach ($move in $moves) { Write-Host "Rename  $($move.Old) -> $($move.New)" }
Write-Host "$($changes.Count) file updates and $($moves.Count) folder renames."
if (!$Apply) { Write-Host 'Preview only. Run again with -Apply to make these changes.'; return }

$maintenance = Join-Path $repo 'local\maintenance'
$backup = Join-Path $maintenance ("nika-files-" + (Get-Date -Format 'yyyyMMdd-HHmmss') + "-" + [guid]::NewGuid().ToString('N').Substring(0,8))
Assert-PlainPath $repo
foreach ($location in (Join-Path $repo 'local'),$maintenance) {
    if (Test-Path -LiteralPath $location) { Assert-PlainPath $location }
}
New-Item -ItemType Directory -Path $backup -Force | Out-Null
Write-Host "Recovery folder  $backup"
foreach ($change in $changes) {
    $copy = Join-Path (Join-Path $backup $change.Entry.Group) $change.Entry.Relative
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($copy)) | Out-Null
    [IO.File]::Copy($change.Path, $copy, $false)
    if ((Get-CheckedHash $copy) -ne $change.Before) { throw "Backup verification failed for $copy" }
    $change | Add-Member -NotePropertyName Backup -NotePropertyValue $copy
}
@{ renames=$moves; files=@($changes | Select-Object Path,Before,Backup) } |
    ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $backup 'restore-map.json') -Encoding UTF8

$written = [Collections.Stack]::new()
$renamed = [Collections.Stack]::new()
try {
    foreach ($change in $changes) {
        Set-CheckedFile $change.Path $change.Before $change.After
        $written.Push($change)
    }
    foreach ($move in $moves) {
        Assert-PlainPath $move.Old
        [IO.Directory]::Move($move.Old, $move.New)
        $renamed.Push($move)
        $roots[$move.Group] = $move.New
    }
    foreach ($entry in $manifest) {
        $path = Join-Path $roots[$entry.Group] $entry.Relative
        if ((Get-CheckedHash $path) -ne $entry.Hash) { throw "Verification failed at $path" }
    }
    Write-Host "Verified all $($manifest.Count) files. Nika 3.6.8 is aligned. You can reopen Numa."
} catch {
    $failure = $_.Exception.Message
    $errors = @()
    foreach ($move in $renamed) {
        try { [IO.Directory]::Move($move.New, $move.Old); $roots[$move.Group] = $move.Old }
        catch { $errors += $_.Exception.Message }
    }
    foreach ($change in $written) {
        try {
            $path = Join-Path $roots[$change.Entry.Group] $change.Entry.Relative
            $original = [IO.File]::ReadAllBytes($change.Backup)
            if ((Get-BytesHash $original) -ne $change.Before) { throw "Backup changed at $($change.Backup)" }
            Set-CheckedFile $path $change.Entry.Hash $original
            if ((Get-CheckedHash $path) -ne $change.Before) { throw "Could not restore $path" }
        } catch { $errors += $_.Exception.Message }
    }
    if ($errors.Count) { throw "$failure. Rollback incomplete. Check $backup. $($errors -join ' / ')" }
    throw "$failure. Changes rolled back. Backup in $backup"
}
