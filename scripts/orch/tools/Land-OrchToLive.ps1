# Land-OrchToLive.ps1 - copy the orch files from a lab to the live repo, safely.
# Usage: Land-OrchToLive.ps1 -Source <lab root> -Target <repo root> -Base <commit> [-Apply]
# Dry run writes nothing. Apply backs up every target file first, then copies the lab
# files: binary files byte-for-byte, text files as UTF-8 keeping each target file's
# existing line-ending style (new files: CRLF). Every applied file is verified
# afterwards. Deletions are listed only; this script never deletes a target file and
# never runs git in the target repository. Exit 2 means the target changed since -Base;
# exit 4 means a written file did not match its source blob.
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string] $Source,
    [Parameter(Mandatory = $true)][string] $Target,
    [Parameter(Mandatory = $true)][string] $Base,
    [switch] $Apply,
    [string] $BackupRoot = ''
)

$ErrorActionPreference = 'Stop'
if ([IO.File]::Exists((Join-Path $PSScriptRoot 'OrchLandCommon.ps1'))) {
    . (Join-Path $PSScriptRoot 'OrchLandCommon.ps1')
} else {
    # Test-Land copies this script into test-state\ to prove a broken check is
    # detected; a moved copy still dot-sources the lab's shared helper.
    $commonPath = ''
    $probe = $PSScriptRoot
    while (-not [string]::IsNullOrEmpty($probe)) {
        $candidate = Join-Path $probe 'scripts\orch\tools\OrchLandCommon.ps1'
        if ([IO.File]::Exists($candidate)) { $commonPath = $candidate; break }
        $parent = [IO.Path]::GetDirectoryName($probe)
        if ([string]::IsNullOrEmpty($parent) -or $parent -eq $probe) { break }
        $probe = $parent
    }
    if ([string]::IsNullOrEmpty($commonPath)) { throw ("OrchLandCommon.ps1 not found next to or above " + $PSScriptRoot) }
    . $commonPath
}

function Fail([string] $Message, [int] $Code = 3) {
    [Console]::Error.WriteLine($Message)
    exit $Code
}
function Get-FullPath([string] $Path) {
    if ([string]::IsNullOrWhiteSpace($Path)) { throw 'empty path' }
    return [IO.Path]::GetFullPath($Path).TrimEnd('\')
}
function ConvertTo-Lf([string] $Text) {
    return (ConvertTo-OrchLandLf $Text)
}
function Invoke-Git([string] $Arguments) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = 'git'
    $psi.Arguments = '-C "' + $script:SourceRoot.Replace('"', '\"') + '" ' + $Arguments
    $psi.WorkingDirectory = $script:SourceRoot
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $null = $p.Start()
    $p.StandardInput.Close()
    $out = $p.StandardOutput.ReadToEnd()
    $err = $p.StandardError.ReadToEnd()
    $p.WaitForExit()
    return [pscustomobject]@{ Exit = [int]$p.ExitCode; Text = [string]$out; Error = [string]$err }
}
function Get-EolStyle([string] $Path) {
    return (Get-OrchLandEolStyle $Path)
}
function ConvertTo-Eol([string] $Text, [string] $Style) {
    return (ConvertTo-OrchLandEol $Text $Style)
}
function Get-Utf8Text([byte[]] $Bytes) {
    if ($null -eq $Bytes -or $Bytes.Length -eq 0) { return '' }
    $text = [Text.Encoding]::UTF8.GetString($Bytes)
    # StreamReader (the old git show reader and ReadAllText) drops a UTF-8 BOM.
    if ($text.Length -gt 0 -and [int]$text[0] -eq 0xFEFF) { return $text.Substring(1) }
    return $text
}

$script:SourceRoot = Get-FullPath $Source
$targetRoot = Get-FullPath $Target
if (-not [IO.Directory]::Exists($script:SourceRoot)) { Fail "source does not exist: $script:SourceRoot" 3 }
if (-not [IO.Directory]::Exists($targetRoot)) { Fail "target does not exist: $targetRoot" 3 }

$headResult = Invoke-Git 'rev-parse HEAD'
if ($headResult.Exit -ne 0) { Fail "source is not a git repository: $script:SourceRoot" 3 }
$head = $headResult.Text.Trim()
$baseResult = Invoke-Git ('cat-file -e "' + $Base.Replace('"', '\"') + '^{commit}"')
if ($baseResult.Exit -ne 0) { Fail "base commit not found in source: $Base" 3 }
$baseSha = $Base

$diff = Invoke-Git ('diff --name-status --no-renames "' + $baseSha + '" "' + $head + '" -- scripts/orch scripts/agents')
if ($diff.Exit -ne 0) { Fail ("git diff failed: " + $diff.Error.Trim()) 3 }

$items = @()
foreach ($line in @($diff.Text -split "`r?`n")) {
    if ([string]::IsNullOrWhiteSpace($line)) { continue }
    $parts = @($line -split "`t")
    if ($parts.Count -lt 2) { continue }
    $status = ([string]$parts[0]).ToUpperInvariant()
    $rel = ([string]$parts[1]).Replace('/', '\')
    if ($rel -notmatch '^scripts\\(orch|agents)\\') { continue }
    if ($rel.Contains('..')) { Fail "refusing an unsafe path from git: $rel" 3 }
    if ($status.StartsWith('R')) { $status = 'M' }
    if ($status -notin @('A', 'M', 'T', 'D')) { continue }
    if ($status -eq 'T') { $status = 'M' }
    $items += [pscustomobject]@{ Status = $status; Rel = $rel }
}
$items = @($items | Sort-Object Rel)

$copies = @($items | Where-Object { $_.Status -ne 'D' })
$deletes = @($items | Where-Object { $_.Status -eq 'D' })

# Read every source blob as bytes once. The same bytes drive binary detection,
# the -Base guard, the copy and the post-apply verification.
$headBlobs = @{}
$refused = @()
foreach ($item in $copies) {
    $targetPath = Join-Path $targetRoot $item.Rel
    $exists = [IO.File]::Exists($targetPath)
    $revPath = $item.Rel.Replace('\', '/')
    $headBlob = Get-OrchLandGitBlobBytes $script:SourceRoot ($head + ':' + $revPath)
    if ($null -eq $headBlob) { Fail ("git show failed for " + $item.Rel) 3 }
    $headBlobs[$item.Rel] = $headBlob
    $baseBlob = Get-OrchLandGitBlobBytes $script:SourceRoot ($baseSha + ':' + $revPath)
    if ($null -eq $baseBlob) {
        if ($exists) { $refused += $item.Rel }
        continue
    }
    if (-not $exists) { continue }
    if (Test-OrchLandBinary $item.Rel $headBlob) {
        $targetBytes = [IO.File]::ReadAllBytes($targetPath)
        if ((Get-OrchLandSha256 $targetBytes) -cne (Get-OrchLandSha256 $baseBlob)) { $refused += $item.Rel }
    } else {
        $targetText = [IO.File]::ReadAllText($targetPath, [Text.Encoding]::UTF8)
        $baseText = Get-Utf8Text $baseBlob
        if ((ConvertTo-Lf $targetText) -cne (ConvertTo-Lf $baseText)) { $refused += $item.Rel }
    }
}
if ($refused.Count -gt 0) {
    foreach ($rel in @($refused | Sort-Object)) {
        [Console]::Error.WriteLine("refused: target changed since $baseSha (ignoring line endings): $rel")
    }
    exit 2
}

$stat = Invoke-Git ('diff --shortstat "' + $baseSha + '" "' + $head + '" -- scripts/orch scripts/agents')
$diffstat = ''
if ($stat.Exit -eq 0) { $diffstat = $stat.Text.Trim() }
Write-Output ("source: " + $script:SourceRoot + "  head=" + $head + "  base=" + $baseSha)
foreach ($item in $items) {
    $label = $(if ($item.Status -eq 'A') { 'add    ' } elseif ($item.Status -eq 'D') { 'deleted' } else { 'change ' })
    Write-Output ($label + '  ' + $item.Rel)
}
if (-not [string]::IsNullOrWhiteSpace($diffstat)) { Write-Output ('diffstat: ' + $diffstat) }
if ($deletes.Count -gt 0) {
    Write-Output 'deletions are listed only; this script never deletes a target file.'
}
if (-not $Apply) {
    Write-Output 'dry run: nothing was written (pass -Apply to copy).'
    exit 0
}

$stamp = (Get-Date).ToString('yyyyMMdd-HHmmssfff', [Globalization.CultureInfo]::InvariantCulture)
if ([string]::IsNullOrWhiteSpace($BackupRoot)) {
    $BackupRoot = Join-Path 'A:\ZomberaTemp' ('orch-land-backup-' + $stamp)
}
$BackupRoot = [IO.Path]::GetFullPath($BackupRoot)
$null = [IO.Directory]::CreateDirectory($BackupRoot)

$manifestFiles = @()
$created = @()
foreach ($item in $copies) {
    $targetPath = Join-Path $targetRoot $item.Rel
    if ([IO.File]::Exists($targetPath)) {
        $backupPath = Join-Path $BackupRoot $item.Rel
        $backupDir = [IO.Path]::GetDirectoryName($backupPath)
        if (-not [IO.Directory]::Exists($backupDir)) { $null = [IO.Directory]::CreateDirectory($backupDir) }
        [IO.File]::Copy($targetPath, $backupPath, $true)
        $manifestFiles += [ordered]@{ path = $item.Rel; target = $targetPath; backup = $item.Rel; existed = $true }
    } else {
        $created += $targetPath
    }
}
$manifest = [ordered]@{ base = $baseSha; head = $head; target = $targetRoot; files = @($manifestFiles); created = @($created) }
Write-OrchLandText (Join-Path $BackupRoot 'manifest.json') (ConvertTo-Json -InputObject $manifest -Depth 8)
$restore = @'
# restore.ps1 - put the pre-apply target files back, and remove files this apply created.
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$manifest = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText((Join-Path $root 'manifest.json'), [Text.Encoding]::UTF8))
foreach ($f in @($manifest.files)) {
    if (-not [bool]$f.existed) { continue }
    $src = Join-Path $root ([string]$f.backup)
    $dst = [string]$f.target
    $dir = [IO.Path]::GetDirectoryName($dst)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::Copy($src, $dst, $true)
}
foreach ($p in @($manifest.created)) {
    if ([IO.File]::Exists([string]$p)) { [IO.File]::Delete([string]$p) }
}
Write-Output ('restored ' + [string]@($manifest.files).Count + ' file(s) from ' + $root)
'@
$restorePath = Join-Path $BackupRoot 'restore.ps1'
Write-OrchLandText $restorePath $restore

foreach ($item in $copies) {
    $targetPath = Join-Path $targetRoot $item.Rel
    $blob = $headBlobs[$item.Rel]
    if (Test-OrchLandBinary $item.Rel $blob) {
        Write-OrchLandBytes $targetPath $blob
    } else {
        $text = Get-Utf8Text $blob
        $style = Get-EolStyle $targetPath
        Write-OrchLandText $targetPath (ConvertTo-Eol $text $style)
    }
}
Write-Output ('backup: ' + $BackupRoot)
Write-Output ('restore: ' + $restorePath)

# Post-apply verification: binary files must hash equal to the source blob, text
# files must be equal ignoring CR (the target's own line-ending style is kept).
$verifyFailures = @()
foreach ($item in $copies) {
    $targetPath = Join-Path $targetRoot $item.Rel
    $blob = $headBlobs[$item.Rel]
    if (Test-OrchLandBinary $item.Rel $blob) {
        $ok = Test-OrchLandWritten $targetPath $blob $true $null
    } else {
        $ok = Test-OrchLandWritten $targetPath $blob $false (Get-Utf8Text $blob)
    }
    if (-not $ok) {
        [Console]::Error.WriteLine('verify failed: ' + $item.Rel)
        $verifyFailures += $item.Rel
    }
}
if ($verifyFailures.Count -gt 0) { exit 4 }

Write-Output ('applied ' + $copies.Count + ' file(s); deletions left for the reviewer: ' + $deletes.Count)
exit 0
