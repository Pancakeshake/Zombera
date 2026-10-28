#requires -Version 5.1
<#
    Regenerates the v3g delta patch + manifest, then proves it applies.

      stage-v3f\Assets -> scratch git repo (committed as the base)
      stage-v3g        -> overlaid on the scratch tree, diffed against the base
      scratch          -> reset to the base, then `git apply --check` the generated diff

    Writes only artifacts\sfx\apply\sfx-v3g.diff, manifest-v3g.txt and runs\v3g\apply-check.txt.
    The harness-only Zombera.Gameplay.WeaponContract stub lives under tools\offline-sfx and is never in the patch.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$labRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = (Resolve-Path (Join-Path $labRoot '..\..')).Path
$stageBaseRoot = Join-Path $repoRoot 'artifacts\sfx\stage-v3f'
$stageRoot = Join-Path $repoRoot 'artifacts\sfx\stage-v3g'
$applyRoot = Join-Path $repoRoot 'artifacts\sfx\apply'
$runRoot = Join-Path $repoRoot 'artifacts\sfx\runs\v3g'
$scratch = Join-Path $runRoot 'applytest'
$diffPath = Join-Path $applyRoot 'sfx-v3g.diff'
$manifestPath = Join-Path $applyRoot 'manifest-v3g.txt'
$checkPath = Join-Path $runRoot 'apply-check.txt'
$utf8 = New-Object System.Text.UTF8Encoding($false)

New-Item -ItemType Directory -Force -Path $applyRoot, $runRoot | Out-Null
if (Test-Path $scratch) { Remove-Item -Recurse -Force $scratch }
New-Item -ItemType Directory -Force -Path $scratch | Out-Null

Copy-Item -Path (Join-Path $stageBaseRoot 'Assets') -Destination $scratch -Recurse -Force
Push-Location $scratch
try {
    & git init -q
    if ($LASTEXITCODE -ne 0) { throw 'git init failed' }
    & git config user.email 'offline-sfx@local'
    & git config user.name 'offline-sfx'
    & git add -A
    & git commit -q -m 'stage v3f base'
    if ($LASTEXITCODE -ne 0) { throw 'git commit failed' }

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

    # Stronger than --check: apply for real, then compare every changed file with stage-v3g.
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
        exit 1
    }
}
finally {
    Pop-Location
}
