#requires -Version 5.1
<#
    Shared helpers for the diff-completeness gate (check-diff.ps1) and the F7 compile (Build-F7.ps1).

    A diff is complete only when:
      (a) its +++ b/ path set equals the expected product-file set, and
      (b) applying it to the true base (current working tree, or git HEAD) reproduces every product
          source file byte-for-byte.

    Both callers stage into tools\offline-combat\.tmp so nothing under Assets\ is ever written.
#>

$ErrorActionPreference = 'Stop'

function Get-DiffEntries {
    param([string]$Path)

    if (-not (Test-Path $Path)) { throw "diff not found: $Path" }

    $entries = New-Object System.Collections.Generic.List[object]
    $isNew = $false
    foreach ($line in Get-Content $Path) {
        if ($line -match '^diff --git ') {
            $isNew = $false
            continue
        }
        if ($line -match '^new file mode ') {
            $isNew = $true
            continue
        }
        if ($line -match '^deleted file mode ') {
            throw "deleted files are not supported by this gate: $Path"
        }
        if ($line -match '^\+\+\+ b/(.+)$') {
            $entries.Add([pscustomobject]@{
                Path = $Matches[1].Trim()
                IsNew = $isNew
            })
            $isNew = $false
        }
    }

    if ($entries.Count -eq 0) { throw "diff has no +++ b/ paths: $Path" }
    return $entries.ToArray()
}

function Copy-GitBlob {
    param([string]$RepoRoot, [string]$RelativePath, [string]$Destination)

    $info = New-Object System.Diagnostics.ProcessStartInfo
    $info.FileName = 'git'
    $info.Arguments = 'cat-file blob HEAD:' + $RelativePath
    $info.WorkingDirectory = $RepoRoot
    $info.UseShellExecute = $false
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true

    $process = [System.Diagnostics.Process]::Start($info)
    $stream = [System.IO.File]::Create($Destination)
    try {
        $process.StandardOutput.BaseStream.CopyTo($stream)
    }
    finally {
        $stream.Dispose()
    }
    $errorText = $process.StandardError.ReadToEnd()
    $process.WaitForExit()
    if ($process.ExitCode -ne 0) {
        throw "git cat-file failed for $RelativePath : $errorText"
    }
}

function New-PatchedTree {
    param(
        [string]$RepoRoot,
        [string]$DiffPath,
        [ValidateSet('worktree', 'head')]
        [string]$Base,
        [string]$TempRoot
    )

    $entries = @(Get-DiffEntries $DiffPath)
    if (Test-Path $TempRoot) { Remove-Item -Recurse -Force $TempRoot }
    New-Item -ItemType Directory -Force -Path $TempRoot | Out-Null

    foreach ($entry in $entries) {
        if ($entry.IsNew) { continue }

        $destination = Join-Path $TempRoot ($entry.Path -replace '/', '\')
        New-Item -ItemType Directory -Force -Path (Split-Path $destination -Parent) | Out-Null

        if ($Base -eq 'worktree') {
            $source = Join-Path $RepoRoot ($entry.Path -replace '/', '\')
            if (-not (Test-Path $source)) {
                throw "worktree base is missing $($entry.Path); the diff target list is stale"
            }
            Copy-Item $source $destination -Force
        }
        else {
            & git -C $RepoRoot cat-file -e "HEAD:$($entry.Path)" 2>$null
            if ($LASTEXITCODE -ne 0) {
                throw "HEAD base is missing $($entry.Path); the diff target list is stale"
            }
            Copy-GitBlob -RepoRoot $RepoRoot -RelativePath $entry.Path -Destination $destination
        }
    }

    $tempRelative = $TempRoot.Substring($RepoRoot.Length).TrimStart('\') -replace '\\', '/'
    & git -C $RepoRoot apply --unsafe-paths --directory=$tempRelative $DiffPath
    if ($LASTEXITCODE -ne 0) {
        throw "git apply failed for $DiffPath against the $Base base"
    }

    foreach ($entry in $entries) {
        $patched = Join-Path $TempRoot ($entry.Path -replace '/', '\')
        if (-not (Test-Path $patched)) { throw "git apply did not produce $($entry.Path)" }
    }

    return $entries
}

function Test-HeadDiffers {
    param([string]$RepoRoot, [string]$Path, [hashtable]$HeadByLeaf)

    $leaf = Split-Path $Path -Leaf
    if (-not $HeadByLeaf.ContainsKey($leaf)) { return $true }

    $blob = (& git -C $RepoRoot hash-object -- $Path).Trim()
    if ($LASTEXITCODE -ne 0) { throw "git hash-object failed for $Path" }
    $headBlob = (& git -C $RepoRoot rev-parse "HEAD:$($HeadByLeaf[$leaf])").Trim()
    if ($LASTEXITCODE -ne 0) { throw "git rev-parse failed for $($HeadByLeaf[$leaf])" }
    return $blob -ne $headBlob
}
