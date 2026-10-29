#requires -Version 5.1
<#
    Regenerates the v3i delta patch + manifest and proves it, twice.

      live + v3e       stage-v3i-base\Assets -> scratch git repo (committed as the base)
      stage-v3i        overlaid on the scratch tree, diffed against that base
      scratch          reset, then `git apply --check` + a real apply of the generated diff, and every
                       changed file compared byte-for-byte (EOL-normalized) with stage-v3i

      fresh live       a SECOND repo seeded from the CURRENT live audio folders (no patches), then
                       `git apply --check` + apply sfx-v3e.diff, then sfx-v3i.diff, in that order; every
                       changed file must equal stage-v3i (this proves the apply ORDER, not just each patch)

    Writes only artifacts\sfx\apply\sfx-v3i.diff, manifest-v3i.txt and runs\v3i\apply-check.txt,
    runs\v3i\rechain.txt (plus the scratch repos under runs\v3i).
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$labRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = (Resolve-Path (Join-Path $labRoot '..\..')).Path
$stageBaseRoot = Join-Path $repoRoot 'artifacts\sfx\stage-v3i-base'
$stageRoot = Join-Path $repoRoot 'artifacts\sfx\stage-v3i'
$applyRoot = Join-Path $repoRoot 'artifacts\sfx\apply'
$runRoot = Join-Path $repoRoot 'artifacts\sfx\runs\v3i'
$scratch = Join-Path $runRoot 'applytest'
$rechain = Join-Path $runRoot 'rechain'
$diffPath = Join-Path $applyRoot 'sfx-v3i.diff'
$manifestPath = Join-Path $applyRoot 'manifest-v3i.txt'
$checkPath = Join-Path $runRoot 'apply-check.txt'
$rechainPath = Join-Path $runRoot 'rechain.txt'
$utf8 = New-Object System.Text.UTF8Encoding($false)

New-Item -ItemType Directory -Force -Path $applyRoot, $runRoot | Out-Null
foreach ($path in @($scratch, $rechain)) {
    if (Test-Path $path) { Remove-Item -Recurse -Force $path }
    New-Item -ItemType Directory -Force -Path $path | Out-Null
}

function Initialize-ScratchRepo([string]$Root, [string]$SourceAssets, [string]$Message) {
    Copy-Item -Path $SourceAssets -Destination $Root -Recurse -Force
    Push-Location $Root
    try {
        & git init -q
        if ($LASTEXITCODE -ne 0) { throw 'git init failed' }
        # The staged trees are LF; never let autocrlf rewrite them into the patch.
        & git config core.autocrlf false
        & git config core.eol lf
        & git config user.email 'offline-sfx@local'
        & git config user.name 'offline-sfx'
        & git add -A
        & git commit -q -m $Message
        if ($LASTEXITCODE -ne 0) { throw 'git commit failed' }
    }
    finally {
        Pop-Location
    }
}

# A fresh copy of the CURRENT live audio folders, in the same shape the stages keep (no .meta).
function Copy-LiveAudioTree([string]$Destination) {
    foreach ($relative in @('Assets\01_Game\00_Framework\Audio', 'Assets\Editor\Audio', 'Assets\Tests\EditMode\Audio')) {
        $source = Join-Path $repoRoot $relative
        $target = Join-Path $Destination $relative
        New-Item -ItemType Directory -Force -Path $target | Out-Null
        $files = Get-ChildItem $source -Recurse -File |
            Where-Object { $_.Extension -eq '.cs' -or $_.Extension -eq '.asmdef' -or $_.Extension -eq '.json' }
        foreach ($file in $files) {
            $inner = $file.FullName.Substring($source.Length + 1)
            $dest = Join-Path $target $inner
            New-Item -ItemType Directory -Force -Path (Split-Path -Parent $dest) | Out-Null
            Copy-Item -LiteralPath $file.FullName -Destination $dest -Force
        }
    }
}

function Test-FileMatchesStage([string]$Root, [string]$Relative) {
    $scratchFile = Join-Path $Root ($Relative -replace '/', '\')
    $stageFile = Join-Path $stageRoot ($Relative -replace '/', '\')
    if (-not (Test-Path $stageFile) -or -not (Test-Path $scratchFile)) { return $false }
    $a = ([System.IO.File]::ReadAllText($scratchFile)) -replace "`r`n", "`n"
    $b = ([System.IO.File]::ReadAllText($stageFile)) -replace "`r`n", "`n"
    return ($a -ceq $b)
}

# ---- 1. delta (live + v3e) -> stage-v3i -------------------------------------------------
Initialize-ScratchRepo $scratch (Join-Path $stageBaseRoot 'Assets') 'live + v3e base'

Push-Location $scratch
try {
    Copy-Item -Path (Join-Path $stageRoot 'Assets\*') -Destination (Join-Path $scratch 'Assets') -Recurse -Force
    & git add -A
    & git diff --cached --binary --output="$diffPath"
    if ($LASTEXITCODE -ne 0) { throw 'git diff failed' }

    $nameStatus = @(& git diff --cached --name-status)
    if ($LASTEXITCODE -ne 0) { throw 'git diff --name-status failed' }
    $rows = New-Object 'System.Collections.Generic.List[string]'
    foreach ($line in $nameStatus) {
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        $parts = $line -split "`t"
        if ($parts.Count -lt 2) { continue }
        $status = $parts[0].Substring(0, 1)
        $relative = $parts[1] -replace '\\', '/'
        $full = Join-Path $scratch ($relative -replace '/', '\')
        $lines = if (Test-Path $full) { (Get-Content -LiteralPath $full).Count } else { 0 }
        $rows.Add(("{0} {1} {2}" -f $status, $lines, $relative))
    }

    $rows.Sort([StringComparer]::Ordinal)
    [System.IO.File]::WriteAllText($manifestPath, (($rows -join "`n") + "`n"), $utf8)

    & git reset --hard -q HEAD
    if ($LASTEXITCODE -ne 0) { throw 'git reset failed' }
    $applyOutput = @(& git apply --check $diffPath 2>&1)
    $applyExit = $LASTEXITCODE
    $applyRealOutput = @(& git apply $diffPath 2>&1)
    $applyRealExit = $LASTEXITCODE
    $status = @(& git status --porcelain)
    $mismatched = 0
    foreach ($line in $status) {
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        $relative = ($line.Substring(3).Trim()) -replace '\\', '/'
        if (-not (Test-FileMatchesStage $scratch $relative)) { $mismatched++ }
    }

    $check = New-Object 'System.Collections.Generic.List[string]'
    $check.Add('base=stage-v3i-base\Assets (live + sfx-v3e.diff)')
    $check.Add('git apply --check exit=' + $applyExit)
    foreach ($line in $applyOutput) { $check.Add([string]$line) }
    $check.Add('git apply exit=' + $applyRealExit)
    foreach ($line in $applyRealOutput) { $check.Add([string]$line) }
    $check.Add('appliedChangedFiles=' + $status.Count)
    $check.Add('contentMismatches=' + $mismatched)
    $check.Add('diffBytes=' + (Get-Item $diffPath).Length)
    $check.Add('manifestRows=' + $rows.Count)
    [System.IO.File]::WriteAllLines($checkPath, $check, $utf8)

    Write-Host ("patch    {0} files {1} bytes" -f $rows.Count, (Get-Item $diffPath).Length)
    Write-Host ("manifest {0} rows" -f $rows.Count)
    Write-Host ("apply    check={0} real={1} files={2} mismatches={3}" -f $applyExit, $applyRealExit,
        $status.Count, $mismatched)
    if ($applyExit -ne 0 -or $applyRealExit -ne 0 -or $mismatched -ne 0 -or $status.Count -ne $rows.Count) {
        throw 'v3i patch apply proof failed'
    }
}
finally {
    Pop-Location
}

# ---- 2. fresh live: sfx-v3e.diff then sfx-v3i.diff, in order ---------------------------
Copy-LiveAudioTree $rechain
Push-Location $rechain
try {
    & git init -q
    & git config core.autocrlf false
    & git config core.eol lf
    & git config user.email 'offline-sfx@local'
    & git config user.name 'offline-sfx'
    & git add -A
    & git commit -q -m 'fresh live base'
    if ($LASTEXITCODE -ne 0) { throw 'rechain commit failed' }
}
finally {
    Pop-Location
}

$chain = New-Object 'System.Collections.Generic.List[string]'
$chainOk = $true
Push-Location $rechain
try {
    foreach ($stage in @('v3e', 'v3i')) {
        $patch = Join-Path $applyRoot ('sfx-' + $stage + '.diff')
        if (-not (Test-Path $patch)) { throw ('missing patch ' + $patch) }
        $checkOut = @(& git apply --check $patch 2>&1)
        $checkExit = $LASTEXITCODE
        $applyOut = @(& git apply $patch 2>&1)
        $applyExit = $LASTEXITCODE
        if ($checkExit -ne 0 -or $applyExit -ne 0) { $chainOk = $false }
        $chain.Add(("{0} check={1} apply={2}" -f $stage, $checkExit, $applyExit))
        foreach ($line in @($checkOut) + @($applyOut)) {
            if (-not [string]::IsNullOrWhiteSpace([string]$line)) { $chain.Add('  ' + [string]$line) }
        }
    }

    $chainStatus = @(& git status --porcelain)
    $chainMismatches = 0
    foreach ($line in $chainStatus) {
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        $relative = ($line.Substring(3).Trim()) -replace '\\', '/'
        if (-not (Test-FileMatchesStage $rechain $relative)) {
            $chainMismatches++
            $chain.Add('MISMATCH ' + $relative)
        }
    }
}
finally {
    Pop-Location
}

$chain.Add('changedFiles=' + $chainStatus.Count)
$chain.Add('stageV3iMismatches=' + $chainMismatches)
$chain.Add('rechain=' + $(if ($chainOk -and $chainMismatches -eq 0) { 'PASS' } else { 'FAIL' }))
[System.IO.File]::WriteAllLines($rechainPath, $chain, $utf8)

Write-Host ("rechain  fresh live: v3e then v3i applied={0} files={1} mismatches={2}" -f
    $chainOk, $chainStatus.Count, $chainMismatches)
if (-not $chainOk -or $chainMismatches -ne 0) { exit 1 }