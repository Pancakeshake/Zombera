#requires -Version 5.1
<#
    Regenerates the v3h delta patch + manifest, proves it applies, then proves the pending
    v3e -> v3f -> v3g patches still apply on top of it.

      stage-v3d\Assets -> scratch git repo (committed as the base)
      stage-v3h        -> overlaid on the scratch tree, diffed against the base
      scratch          -> reset to the base, then `git apply --check` the generated diff

      runs\v3h\rechain -> a second repo seeded from stage-v3h\Assets, then v3e, v3f, v3g are
                          checked and applied in order. Afterwards every changed file must equal
                          stage-v3g\Assets, except SfxGameplayBridge.cs, which must carry both the
                          v3f/v3g subscribe lines and the v3h tick change.

    Writes only artifacts\sfx\apply\sfx-v3h.diff, manifest-v3h.txt and runs\v3h\apply-check.txt,
    runs\v3h\rechain.txt (plus the scratch repos under runs\v3h).
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$labRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = (Resolve-Path (Join-Path $labRoot '..\..')).Path
$stageBaseRoot = Join-Path $repoRoot 'artifacts\sfx\stage-v3d'
$stageRoot = Join-Path $repoRoot 'artifacts\sfx\stage-v3h'
$stageV3gRoot = Join-Path $repoRoot 'artifacts\sfx\stage-v3g'
$applyRoot = Join-Path $repoRoot 'artifacts\sfx\apply'
$runRoot = Join-Path $repoRoot 'artifacts\sfx\runs\v3h'
$scratch = Join-Path $runRoot 'applytest'
$rechain = Join-Path $runRoot 'rechain'
$diffPath = Join-Path $applyRoot 'sfx-v3h.diff'
$manifestPath = Join-Path $applyRoot 'manifest-v3h.txt'
$checkPath = Join-Path $runRoot 'apply-check.txt'
$rechainPath = Join-Path $runRoot 'rechain.txt'
$utf8 = New-Object System.Text.UTF8Encoding($false)

New-Item -ItemType Directory -Force -Path $applyRoot, $runRoot | Out-Null
if (Test-Path $scratch) { Remove-Item -Recurse -Force $scratch }
if (Test-Path $rechain) { Remove-Item -Recurse -Force $rechain }
New-Item -ItemType Directory -Force -Path $scratch, $rechain | Out-Null

function Initialize-ScratchRepo([string]$Root, [string]$SourceAssets, [string]$Message) {
    Copy-Item -Path $SourceAssets -Destination $Root -Recurse -Force
    Push-Location $Root
    try {
        & git init -q
        if ($LASTEXITCODE -ne 0) { throw 'git init failed' }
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

Initialize-ScratchRepo $scratch (Join-Path $stageBaseRoot 'Assets') 'stage v3d base'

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

    # Stronger than --check: apply for real, then compare every changed file with stage-v3h.
    # New files stay untracked, so enumerate with git status; compare text with EOL normalized.
    $applyRealOutput = @(& git apply $diffPath 2>&1)
    $applyRealExit = $LASTEXITCODE
    $status = @(& git status --porcelain)
    $mismatched = 0
    foreach ($line in $status) {
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        $relative = $line.Substring(3).Trim()
        $scratchFile = Join-Path $scratch ($relative -replace '/', '\')
        $stageFile = Join-Path $stageRoot ($relative -replace '/', '\')
        if (-not (Test-Path $stageFile) -or -not (Test-Path $scratchFile)) { $mismatched++; continue }
        $scratchText = ([System.IO.File]::ReadAllText($scratchFile)) -replace "`r`n", "`n"
        $stageText = ([System.IO.File]::ReadAllText($stageFile)) -replace "`r`n", "`n"
        if ($scratchText -ne $stageText) { $mismatched++ }
    }

    $check = New-Object 'System.Collections.Generic.List[string]'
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
        throw 'v3h patch apply proof failed'
    }
}
finally {
    Pop-Location
}

# ---- re-chain: v3e -> v3f -> v3g on top of stage-v3h ----------------
$merge = New-Object 'System.Collections.Generic.List[string]'
$chainOk = $true
$mergedStatus = @()
Initialize-ScratchRepo $rechain (Join-Path $stageRoot 'Assets') 'stage v3h base'
Push-Location $rechain
try {
    foreach ($stage in @('v3e', 'v3f', 'v3g')) {
        $patch = Join-Path $applyRoot ('sfx-' + $stage + '.diff')
        if (-not (Test-Path $patch)) { throw ('missing patch ' + $patch) }
        $checkOut = @(& git apply --check $patch 2>&1)
        $checkExit = $LASTEXITCODE
        $applyOut = @(& git apply $patch 2>&1)
        $applyExit = $LASTEXITCODE
        if ($checkExit -ne 0 -or $applyExit -ne 0) { $chainOk = $false }
        $merge.Add(("{0} check={1} apply={2}" -f $stage, $checkExit, $applyExit))
        foreach ($line in @($checkOut) + @($applyOut)) {
            if (-not [string]::IsNullOrWhiteSpace([string]$line)) { $merge.Add('  ' + [string]$line) }
        }
    }

    $mergedStatus = @(& git status --porcelain)
}
finally {
    Pop-Location
}

$rechainMismatches = 0
$v3gMatches = 0
$bridgeMarkersOk = $false
foreach ($line in $mergedStatus) {
    if ([string]::IsNullOrWhiteSpace($line)) { continue }
    $relative = $line.Substring(3).Trim()
    $mergedFile = Join-Path $rechain ($relative -replace '/', '\')
    $v3gFile = Join-Path $stageV3gRoot ($relative -replace '/', '\')
    if (-not (Test-Path $mergedFile) -or -not (Test-Path $v3gFile)) { $rechainMismatches++; continue }

    if ($relative -eq 'Assets/01_Game/00_Framework/Audio/Bridges/SfxGameplayBridge.cs') {
        # The only file both the re-chained patches and v3h change: it must carry both edits.
        $text = [System.IO.File]::ReadAllText($mergedFile)
        $markers = @('SubscribeStealth(_bus);', 'UnsubscribeStealth(_bus);', 'SubscribeWeapons(_bus);',
            'UnsubscribeWeapons(_bus);', 'SfxRouting.ForTick(gameEvent)', 'decision.VolumeScale')
        $missing = @($markers | Where-Object { $text.IndexOf($_, [StringComparison]::Ordinal) -lt 0 })
        if ($missing.Count -eq 0) { $bridgeMarkersOk = $true } else { $rechainMismatches++ }
        $merge.Add('bridge missing=' + ($missing -join ','))
        continue
    }

    $mergedText = ([System.IO.File]::ReadAllText($mergedFile)) -replace "`r`n", "`n"
    $v3gText = ([System.IO.File]::ReadAllText($v3gFile)) -replace "`r`n", "`n"
    if ($mergedText -eq $v3gText) { $v3gMatches++ } else { $rechainMismatches++ }
}

$merge.Add('changedFiles=' + $mergedStatus.Count)
$merge.Add('stageV3gMatches=' + $v3gMatches)
$merge.Add('bridgeCarriesBothEdits=' + $bridgeMarkersOk)
$merge.Add('mismatches=' + $rechainMismatches)
$merge.Add('rechain=' + $(if ($chainOk -and $rechainMismatches -eq 0) { 'PASS' } else { 'FAIL' }))
[System.IO.File]::WriteAllLines($rechainPath, $merge, $utf8)

Write-Host ("rechain  v3e->v3f->v3g applied={0} files={1} v3gMatches={2} bridge={3} mismatches={4}" -f
    $chainOk, $mergedStatus.Count, $v3gMatches, $bridgeMarkersOk, $rechainMismatches)

if (-not $chainOk -or $rechainMismatches -ne 0) { exit 1 }
