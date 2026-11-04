#requires -Version 5.1
<#
    Melee P2 diff-completeness gate.

    Requires (a) p2.diff's +++ b/ path set == targets.ps1, (b) applying it to the staged
    pre-image (LIVE + p1.diff) reproduces every p2\src file byte-for-byte, and (c) the real
    chain on a temp copy of LIVE: git apply p1.diff, then git apply --check p2.diff, then
    bow.diff / react.diff still --check on the same tree (overlap report).

    -SelfTest drops one section from a temp diff and requires the gate to fail.
#>
[CmdletBinding()]
param(
    [switch]$SelfTest,
    [switch]$Quiet,
    [switch]$SkipOverlap
)

$ErrorActionPreference = 'Stop'

$p2Root = Split-Path -Parent $MyInvocation.MyCommand.Path
$labRoot = Split-Path -Parent $p2Root
$wtRoot = (Resolve-Path (Join-Path $labRoot '..\..')).Path
$liveRoot = 'A:\Zombera'
$p1Root = Join-Path $labRoot 'p1'
$p1Src = Join-Path $p1Root 'src'
$p1Diff = Join-Path $wtRoot 'artifacts\melee\p1\p1.diff'
$srcDir = Join-Path $p2Root 'src'
$diffPath = Join-Path $wtRoot 'artifacts\melee\p2\p2.diff'

. (Join-Path $p2Root 'targets.ps1')
if (-not $Targets -or $Targets.Count -eq 0) { throw 'p2\targets.ps1 did not define $Targets.' }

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

# Copy the pre-image for one P2 target: p1\src where p1 owns it, otherwise LIVE.
function Copy-PreImage {
    param([string]$Relative, [string]$Destination)

    $leaf = $Relative -replace '/', '\'
    $p1File = Join-Path $p1Src $leaf
    $live = Join-Path $liveRoot $leaf
    $source = $null
    if (Test-Path $p1File) { $source = $p1File }
    elseif (Test-Path $live) { $source = $live }
    if (-not $source) { return $false }

    New-Item -ItemType Directory -Force -Path (Split-Path $Destination -Parent) | Out-Null
    Copy-Item $source $Destination -Force
    return $true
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
        foreach ($item in $missing) { $result.Messages += "p2-diff FAIL missing target: $item" }
        foreach ($item in $extra) { $result.Messages += "p2-diff FAIL unexpected target: $item" }
        return $result
    }

    $tempRoot = Join-Path $labRoot ('.tmp\gate-p2-' + [guid]::NewGuid().ToString('N'))
    try {
        New-Item -ItemType Directory -Force -Path $tempRoot | Out-Null

        foreach ($entry in $entries) {
            if ($entry.IsNew) { continue }
            $destination = Join-Path $tempRoot ($entry.Path -replace '/', '\')
            if (-not (Copy-PreImage $entry.Path $destination)) {
                $result.Messages += "p2-diff FAIL pre-image missing: $($entry.Path)"
                return $result
            }
        }

        $tempRelative = $tempRoot.Substring($wtRoot.Length).TrimStart('\') -replace '\\', '/'
        & git -C $wtRoot apply --unsafe-paths --whitespace=nowarn "--directory=$tempRelative" $Path
        if ($LASTEXITCODE -ne 0) {
            $result.Messages += "p2-diff FAIL git apply returned $LASTEXITCODE"
            return $result
        }

        $matched = 0
        foreach ($entry in $entries) {
            $source = Join-Path $srcDir ($entry.Path -replace '/', '\')
            if (-not (Test-Path $source)) {
                $result.Messages += "p2-diff FAIL source copy missing: $($entry.Path)"
                continue
            }

            $patched = Join-Path $tempRoot ($entry.Path -replace '/', '\')
            if (-not (Test-Path $patched)) {
                $result.Messages += "p2-diff FAIL patched file missing: $($entry.Path)"
                continue
            }

            $patchedHash = (Get-FileHash -Algorithm SHA256 -Path $patched).Hash.ToLowerInvariant()
            $sourceHash = (Get-FileHash -Algorithm SHA256 -Path $source).Hash.ToLowerInvariant()
            if ($patchedHash -ne $sourceHash) {
                $result.Messages += "p2-diff FAIL byte mismatch: $($entry.Path)"
                continue
            }
            $matched++
        }

        $result.Ok = $matched -eq $entries.Count -and $result.Messages.Count -eq 0
        if ($result.Ok) {
            $result.Messages += "p2-diff OK $matched/$($entries.Count) $(Split-Path $Path -Leaf)"
        }
    }
    catch {
        $result.Messages += "p2-diff FAIL " + $_.Exception.Message
    }
    finally {
        if (Test-Path $tempRoot) { Remove-Item -Recurse -Force $tempRoot -ErrorAction SilentlyContinue }
    }

    return $result
}

<#
    The real roll-out chain, on a temp copy of LIVE (only the files the three diffs name are
    copied; nothing under A:\Zombera is written):
      1. copy every p1 target from LIVE, apply p1.diff
      2. apply --check p2.diff
      3. copy bow/react targets from LIVE, apply --check bow.diff / react.diff
#>
function Invoke-Chain {
    param([string]$P2Path)

    $result = [pscustomobject]@{ Ok = $false; Messages = @() }
    $tempRoot = Join-Path $labRoot ('.tmp\chain-' + [guid]::NewGuid().ToString('N'))
    try {
        New-Item -ItemType Directory -Force -Path $tempRoot | Out-Null

        foreach ($entry in @(Get-DiffEntries $P1Diff)) {
            if ($entry.IsNew) { continue }
            $leaf = $entry.Path -replace '/', '\'
            $live = Join-Path $liveRoot $leaf
            if (-not (Test-Path $live)) { throw "LIVE pre-image missing for p1: $($entry.Path)" }
            $destination = Join-Path $tempRoot $leaf
            New-Item -ItemType Directory -Force -Path (Split-Path $destination -Parent) | Out-Null
            Copy-Item $live $destination -Force
        }

        $tempRelative = $tempRoot.Substring($wtRoot.Length).TrimStart('\') -replace '\\', '/'

        foreach ($entry in @(Get-DiffEntries $P2Path)) {
            if ($entry.IsNew) { continue }
            $destination = Join-Path $tempRoot ($entry.Path -replace '/', '\')
            if (-not (Copy-PreImage $entry.Path $destination)) {
                throw "chain: p2 pre-image missing: $($entry.Path)"
            }
        }

        & git -C $wtRoot apply --unsafe-paths --whitespace=nowarn "--directory=$tempRelative" $P1Diff
        if ($LASTEXITCODE -ne 0) { throw "chain: p1.diff apply failed ($LASTEXITCODE)" }
        $result.Messages += 'chain p1.diff                          applied'

        & git -C $wtRoot apply --check --unsafe-paths --whitespace=nowarn "--directory=$tempRelative" $P2Path
        if ($LASTEXITCODE -ne 0) { throw "chain: p2.diff --check failed after p1 ($LASTEXITCODE)" }
        $result.Messages += 'chain p1 -> p2 --check                PASS'

        if (-not $SkipOverlap) {
            foreach ($pending in @(
                    @{ Name = 'bow.diff'; Path = 'A:\Zombera\artifacts\offline-combat\bow.diff'; Targets = 'A:\Zombera\tools\offline-combat\bow\targets.ps1' }
                    @{ Name = 'react.diff'; Path = 'A:\Zombera\artifacts\offline-combat\react.diff'; Targets = 'A:\Zombera\tools\offline-combat\react\targets.ps1' }
                )) {
                if (-not (Test-Path $pending.Path)) {
                    $result.Messages += ("{0,-34} MISSING (not produced yet)" -f $pending.Name)
                    continue
                }

                $map = @{}
                if (Test-Path $pending.Targets) {
                    $map = & {
                        $TargetMap = @{}
                        . $pending.Targets
                        $TargetMap
                    }
                }
                foreach ($relative in @($map.Values)) {
                    $leaf = $relative -replace '/', '\'
                    $live = Join-Path $liveRoot $leaf
                    if (-not (Test-Path $live)) { continue }
                    $destination = Join-Path $tempRoot $leaf
                    if (Test-Path $destination) { continue }
                    New-Item -ItemType Directory -Force -Path (Split-Path $destination -Parent) | Out-Null
                    Copy-Item $live $destination -Force
                }

                & git -C $wtRoot apply --check --unsafe-paths --whitespace=nowarn "--directory=$tempRelative" $pending.Path
                if ($LASTEXITCODE -ne 0) { throw "chain: $($pending.Name) --check failed on p1+p2 tree ($LASTEXITCODE)" }
                $result.Messages += ("{0,-34} --check on p1+p2 tree  PASS" -f $pending.Name)
            }
        }

        $result.Ok = $true
    }
    catch {
        $result.Messages += 'chain FAIL ' + $_.Exception.Message
    }
    finally {
        if (Test-Path $tempRoot) { Remove-Item -Recurse -Force $tempRoot -ErrorAction SilentlyContinue }
    }

    return $result
}

$result = Invoke-Gate $diffPath
if (-not $Quiet) { foreach ($message in $result.Messages) { Write-Host $message } }
if (-not $result.Ok) { exit 1 }

$chain = Invoke-Chain $diffPath
if (-not $Quiet) { foreach ($message in $chain.Messages) { Write-Host $message } }
if (-not $chain.Ok) { exit 1 }

if ($SelfTest) {
    $text = Get-Content -Path $diffPath -Raw
    $blocks = @([regex]::Split($text, '(?m)(?=^diff --git )') | Where-Object { $_ -match '^diff --git ' })
    if ($blocks.Count -lt 2) { throw 'self-test needs at least two file sections.' }

    $dropped = [regex]::Match($blocks[0], '(?m)^\+\+\+ b/(.+)$').Groups[1].Value.Trim()
    $without = ($blocks | Select-Object -Skip 1) -join ''
    $tmpRoot = Join-Path $labRoot '.tmp'
    New-Item -ItemType Directory -Force -Path $tmpRoot | Out-Null
    $tmpDiff = Join-Path $tmpRoot ('p2-dropped-' + [guid]::NewGuid().ToString('N') + '.diff')
    [System.IO.File]::WriteAllText($tmpDiff, $without, (New-Object System.Text.UTF8Encoding($false)))

    try {
        $self = Invoke-Gate $tmpDiff
        if ($self.Ok) {
            Write-Host "p2-diff self-test FAIL dropping $dropped did not fail the gate"
            exit 1
        }
        Write-Host "p2-diff self-test OK (dropped $dropped -> gate fails)"
    }
    finally {
        if (Test-Path $tmpDiff) { Remove-Item -Force $tmpDiff -ErrorAction SilentlyContinue }
    }
}

exit 0
