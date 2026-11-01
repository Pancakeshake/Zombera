#requires -Version 5.1
<#
    Regenerates the v3o delta patch + manifest and proves it, twice.

      stage-v3o-base   the CURRENT live audio folders as copied for this stage (its own committed repo)
      stage-v3o        overlaid on a scratch clone of that base, diffed against it
      scratch          reset, then `git apply --check` + a real apply of the generated diff, and every
                       changed file compared byte-for-byte (EOL-normalized) with stage-v3o
      fresh live       a SECOND repo seeded from the CURRENT live audio folders (no patches), then
                       `git apply --check` + apply sfx-v3o.diff; every changed file must equal stage-v3o

    Writes only artifacts\sfx\apply\sfx-v3o.diff, manifest-v3o.txt and runs\v3o\apply-check.txt,
    runs\v3o\fresh-apply.txt (plus the scratch repos under runs\v3o).
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$labRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = (Resolve-Path (Join-Path $labRoot '..\..')).Path
$stageBaseRoot = Join-Path $repoRoot 'artifacts\sfx\stage-v3o-base'
$stageRoot = Join-Path $repoRoot 'artifacts\sfx\stage-v3o'
$applyRoot = Join-Path $repoRoot 'artifacts\sfx\apply'
$runRoot = Join-Path $repoRoot 'artifacts\sfx\runs\v3o'
$scratch = Join-Path $runRoot 'applytest'
$fresh = Join-Path $runRoot 'fresh-live'
$diffPath = Join-Path $applyRoot 'sfx-v3o.diff'
$manifestPath = Join-Path $applyRoot 'manifest-v3o.txt'
$checkPath = Join-Path $runRoot 'apply-check.txt'
$freshPath = Join-Path $runRoot 'fresh-apply.txt'
$utf8 = New-Object System.Text.UTF8Encoding($false)

New-Item -ItemType Directory -Force -Path $applyRoot, $runRoot | Out-Null
foreach ($path in @($scratch, $fresh)) {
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

# A fresh copy of the CURRENT live audio folders plus the one owner file v3o publishes from and the two
# unchanged menu controllers its one-click-one-sound contract reads (no .meta).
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

    foreach ($relative in @(
        'Assets\01_Game\06_Inventory\Items\ItemPickup.cs',
        'Assets\01_Game\08_UI\Scripts\Menus\MainMenuController.Wiring.cs',
        'Assets\01_Game\08_UI\Scripts\Menus\CharacterCreatorController.SelectionFlow.cs')) {
        $source = Join-Path $repoRoot $relative
        if (-not (Test-Path -LiteralPath $source)) { throw "live file missing: $source" }
        $dest = Join-Path $Destination $relative
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $dest) | Out-Null
        Copy-Item -LiteralPath $source -Destination $dest -Force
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

function Get-ChangedPaths([string]$Root) {
    $status = @(& git -C $Root status --porcelain)
    $paths = New-Object 'System.Collections.Generic.List[string]'
    foreach ($line in $status) {
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        $paths.Add((($line.Substring(3).Trim()) -replace '\\', '/'))
    }

    return $paths.ToArray()
}

# ---- 1. delta: stage-v3o-base -> stage-v3o ------------------------------------------------
Initialize-ScratchRepo $scratch (Join-Path $stageBaseRoot 'Assets') 'live v3o base (stage-v3o-base)'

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
        if (-not $relative.StartsWith('Assets/', [StringComparison]::Ordinal)) {
            throw "diff touched a non-Assets path: $relative"
        }

        $full = Join-Path $scratch ($relative -replace '/', '\')
        $lines = if (Test-Path $full) { (Get-Content -LiteralPath $full).Count } else { 0 }
        $rows.Add(("{0} {1} {2}" -f $status, $lines, $relative))
    }

    $rows.Sort([StringComparer]::Ordinal)
    [System.IO.File]::WriteAllText($manifestPath, (($rows -join "`n") + "`n"), $utf8)

    & git reset --hard -q HEAD
    if ($LASTEXITCODE -ne 0) { throw 'git reset failed' }
    $checkOutput = @(& git apply --check $diffPath 2>&1)
    $checkExit = $LASTEXITCODE
    $applyOutput = @(& git apply $diffPath 2>&1)
    $applyExit = $LASTEXITCODE
    $changed = @(Get-ChangedPaths $scratch)
    $mismatched = 0
    foreach ($relative in $changed) {
        if (-not (Test-FileMatchesStage $scratch $relative)) {
            $mismatched++
            Write-Host ("MISMATCH " + $relative) -ForegroundColor Red
        }
    }

    $check = New-Object 'System.Collections.Generic.List[string]'
    $check.Add('base=stage-v3o-base\Assets (current live audio folders)')
    $check.Add('git apply --check exit=' + $checkExit)
    foreach ($line in $checkOutput) { $check.Add([string]$line) }
    $check.Add('git apply exit=' + $applyExit)
    foreach ($line in $applyOutput) { $check.Add([string]$line) }
    $check.Add('appliedChangedFiles=' + $changed.Count)
    $check.Add('contentMismatches=' + $mismatched)
    $check.Add('diffBytes=' + (Get-Item $diffPath).Length)
    $check.Add('manifestRows=' + $rows.Count)
    [System.IO.File]::WriteAllLines($checkPath, $check, $utf8)

    Write-Host ("patch    {0} files {1} bytes" -f $rows.Count, (Get-Item $diffPath).Length)
    Write-Host ("manifest {0} rows" -f $rows.Count)
    Write-Host ("apply    check={0} real={1} files={2} mismatches={3}" -f $checkExit, $applyExit,
        $changed.Count, $mismatched)
    if ($checkExit -ne 0 -or $applyExit -ne 0 -or $mismatched -ne 0 -or $changed.Count -ne $rows.Count) {
        throw 'v3o patch apply proof failed'
    }
}
finally {
    Pop-Location
}

# ---- 2. fresh live copy: the same patch must apply without the stage base repo -------------
Copy-LiveAudioTree $fresh
Push-Location $fresh
try {
    & git init -q
    & git config core.autocrlf false
    & git config core.eol lf
    & git config user.email 'offline-sfx@local'
    & git config user.name 'offline-sfx'
    & git add -A
    & git commit -q -m 'fresh live base'
    if ($LASTEXITCODE -ne 0) { throw 'fresh-live commit failed' }
}
finally {
    Pop-Location
}

$freshLines = New-Object 'System.Collections.Generic.List[string]'
$freshOk = $true
$changed = @()
Push-Location $fresh
try {
    $checkOut = @(& git apply --check $diffPath 2>&1)
    $checkExit = $LASTEXITCODE
    $applyOut = @(& git apply $diffPath 2>&1)
    $applyExit = $LASTEXITCODE
    if ($checkExit -ne 0 -or $applyExit -ne 0) { $freshOk = $false }
    $freshLines.Add('fresh live: git apply --check exit=' + $checkExit)
    foreach ($line in $checkOut) {
        if (-not [string]::IsNullOrWhiteSpace([string]$line)) { $freshLines.Add('  ' + [string]$line) }
    }

    $freshLines.Add('fresh live: git apply exit=' + $applyExit)
    foreach ($line in $applyOut) {
        if (-not [string]::IsNullOrWhiteSpace([string]$line)) { $freshLines.Add('  ' + [string]$line) }
    }

    $changed = @(Get-ChangedPaths $fresh)
    $mismatched = 0
    foreach ($relative in $changed) {
        if (-not (Test-FileMatchesStage $fresh $relative)) {
            $mismatched++
            $freshLines.Add('MISMATCH ' + $relative)
        }
    }

    $freshLines.Add('changedFiles=' + $changed.Count)
    $freshLines.Add('stagev3oMismatches=' + $mismatched)
    $freshLines.Add('freshApply=' + $(if ($freshOk -and $mismatched -eq 0) { 'PASS' } else { 'FAIL' }))
}
finally {
    Pop-Location
}

[System.IO.File]::WriteAllLines($freshPath, $freshLines, $utf8)
Write-Host ("fresh    live: check={0} apply={1} files={2} mismatches={3}" -f $checkExit, $applyExit,
    $changed.Count, $mismatched)
if (-not $freshOk -or $mismatched -ne 0) { exit 1 }

