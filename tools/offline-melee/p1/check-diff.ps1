#requires -Version 5.1
<#
    Melee P1 diff-completeness gate.

    Requires:
      (a) p1.diff's +++ b/ path set equals targets.ps1 exactly, and
      (b) applying p1.diff to a TEMP COPY of the LIVE pre-image reproduces every p1\src file
          byte-for-byte (SHA-256).

    Nothing under A:\Zombera is written: the pre-image is copied into tools\offline-melee\.tmp.
    Exit 0 only when the gate passes. -SelfTest drops one section from a temp diff and requires
    the gate to fail.
#>
[CmdletBinding()]
param(
    [switch]$SelfTest,
    [switch]$Quiet
)

$ErrorActionPreference = 'Stop'

$p1Root = Split-Path -Parent $MyInvocation.MyCommand.Path
$labRoot = Split-Path -Parent $p1Root
$wtRoot = (Resolve-Path (Join-Path $labRoot '..\..')).Path
$liveRoot = 'A:\Zombera'
$srcDir = Join-Path $p1Root 'src'
$diffPath = Join-Path $wtRoot 'artifacts\melee\p1\p1.diff'

. (Join-Path $p1Root 'targets.ps1')
if (-not $Targets -or $Targets.Count -eq 0) { throw 'p1\targets.ps1 did not define $Targets.' }

function Get-DiffEntries {
    param([string]$Path)

    if (-not (Test-Path $Path)) { throw "diff not found: $Path" }

    $entries = New-Object System.Collections.Generic.List[object]
    $isNew = $false
    foreach ($line in Get-Content $Path) {
        if ($line -match '^diff --git ') { $isNew = $false; continue }
        if ($line -match '^new file mode ') { $isNew = $true; continue }
        if ($line -match '^deleted file mode ') { throw "deleted files are not supported: $Path" }
        if ($line -match '^\+\+\+ b/(.+)$') {
            $entries.Add([pscustomobject]@{ Path = $Matches[1].Trim(); IsNew = $isNew })
            $isNew = $false
        }
    }

    if ($entries.Count -eq 0) { throw "diff has no +++ b/ paths: $Path" }
    return $entries.ToArray()
}

function Invoke-Gate {
    param([string]$Path)

    $entries = @(Get-DiffEntries $Path)
    $result = [pscustomobject]@{ Ok = $false; Count = $entries.Count; Messages = @() }

    $expected = @($Targets | Sort-Object)
    $actual = @($entries | ForEach-Object { $_.Path } | Sort-Object)
    $missing = @($expected | Where-Object { $actual -notcontains $_ })
    $extra = @($actual | Where-Object { $expected -notcontains $_ })
    if ($missing.Count -gt 0 -or $extra.Count -gt 0) {
        foreach ($item in $missing) { $result.Messages += "p1-diff FAIL missing target: $item" }
        foreach ($item in $extra) { $result.Messages += "p1-diff FAIL unexpected target: $item" }
        return $result
    }

    $tempRoot = Join-Path $labRoot ('.tmp\gate-' + [guid]::NewGuid().ToString('N'))
    try {
        New-Item -ItemType Directory -Force -Path $tempRoot | Out-Null

        foreach ($entry in $entries) {
            $destination = Join-Path $tempRoot ($entry.Path -replace '/', '\')
            New-Item -ItemType Directory -Force -Path (Split-Path $destination -Parent) | Out-Null
            if ($entry.IsNew) { continue }

            $source = Join-Path $liveRoot ($entry.Path -replace '/', '\')
            if (-not (Test-Path $source)) {
                $result.Messages += "p1-diff FAIL LIVE pre-image missing: $($entry.Path)"
                return $result
            }
            Copy-Item $source $destination -Force
        }

        $tempRelative = $tempRoot.Substring($wtRoot.Length).TrimStart('\') -replace '\\', '/'
        & git -C $wtRoot apply --unsafe-paths --whitespace=nowarn "--directory=$tempRelative" $Path
        if ($LASTEXITCODE -ne 0) {
            $result.Messages += "p1-diff FAIL git apply returned $LASTEXITCODE"
            return $result
        }

        $matched = 0
        foreach ($entry in $entries) {
            $source = Join-Path $srcDir ($entry.Path -replace '/', '\')
            if (-not (Test-Path $source)) {
                $result.Messages += "p1-diff FAIL source copy missing: $($entry.Path)"
                continue
            }

            $patched = Join-Path $tempRoot ($entry.Path -replace '/', '\')
            if (-not (Test-Path $patched)) {
                $result.Messages += "p1-diff FAIL patched file missing: $($entry.Path)"
                continue
            }

            $patchedHash = (Get-FileHash -Algorithm SHA256 -Path $patched).Hash.ToLowerInvariant()
            $sourceHash = (Get-FileHash -Algorithm SHA256 -Path $source).Hash.ToLowerInvariant()
            if ($patchedHash -ne $sourceHash) {
                $result.Messages += "p1-diff FAIL byte mismatch: $($entry.Path)"
                continue
            }
            $matched++
        }

        $result.Ok = $matched -eq $entries.Count -and $result.Messages.Count -eq 0
        if ($result.Ok) {
            $result.Messages += "p1-diff OK $matched/$($entries.Count) $(Split-Path $Path -Leaf)"
        }
    }
    catch {
        $result.Messages += "p1-diff FAIL " + $_.Exception.Message
    }
    finally {
        if (Test-Path $tempRoot) { Remove-Item -Recurse -Force $tempRoot -ErrorAction SilentlyContinue }
    }

    return $result
}

$result = Invoke-Gate $diffPath
if (-not $Quiet) { foreach ($message in $result.Messages) { Write-Host $message } }
if (-not $result.Ok) { exit 1 }

if ($SelfTest) {
    $text = Get-Content -Path $diffPath -Raw
    $blocks = @([regex]::Split($text, '(?m)(?=^diff --git )') | Where-Object { $_ -match '^diff --git ' })
    if ($blocks.Count -lt 2) { throw 'self-test needs at least two file sections.' }

    $dropped = [regex]::Match($blocks[0], '(?m)^\+\+\+ b/(.+)$').Groups[1].Value.Trim()
    $without = ($blocks | Select-Object -Skip 1) -join ''
    $tmpRoot = Join-Path $labRoot '.tmp'
    New-Item -ItemType Directory -Force -Path $tmpRoot | Out-Null
    $tmpDiff = Join-Path $tmpRoot ('p1-dropped-' + [guid]::NewGuid().ToString('N') + '.diff')
    [System.IO.File]::WriteAllText($tmpDiff, $without, (New-Object System.Text.UTF8Encoding($false)))

    try {
        $self = Invoke-Gate $tmpDiff
        if ($self.Ok) {
            Write-Host "p1-diff self-test FAIL dropping $dropped did not fail the gate"
            exit 1
        }
        Write-Host "p1-diff self-test OK (dropped $dropped -> gate fails)"
    }
    finally {
        if (Test-Path $tmpDiff) { Remove-Item -Force $tmpDiff -ErrorAction SilentlyContinue }
    }
}

exit 0
