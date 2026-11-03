#requires -Version 5.1
<#
    Regenerates the v3u delta patch + manifest on top of the CURRENT live audio folders and proves it twice.

      stage-v3u-base   the CURRENT live Audio / Editor-Audio / Tests-Audio folders and mixer at HEAD, copied
      stage-v3u        the base plus SfxService.GetLoopStartVolume (recorded per-voice start volume) and
                       the hook tests
      scratch          initialised from stage-v3u-base, overlaid with stage-v3u, diffed against it, then
                       `git apply --check` + a real apply of the generated diff and every changed file
                       compared byte-for-byte (EOL-normalized) with stage-v3u
      fresh live       a SECOND repo seeded from the CURRENT live audio folders (no patches), then
                       sfx-v3u.diff; every changed file must equal stage-v3u

    Writes only artifacts\sfx\apply\sfx-v3u.diff, manifest-v3u.txt and runs\v3u\apply-check.txt,
    runs\v3u\fresh-apply.txt (plus the scratch repos under runs\v3u).
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$labRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = (Resolve-Path (Join-Path $labRoot '..\..')).Path
$stageBaseRoot = Join-Path $repoRoot 'artifacts\sfx\stage-v3u-base'
$stageRoot = Join-Path $repoRoot 'artifacts\sfx\stage-v3u'
$applyRoot = Join-Path $repoRoot 'artifacts\sfx\apply'
$runRoot = Join-Path $repoRoot 'artifacts\sfx\runs\v3u'
$scratch = Join-Path $runRoot 'applytest'
$fresh = Join-Path $runRoot 'fresh-live'
$diffPath = Join-Path $applyRoot 'sfx-v3u.diff'
$manifestPath = Join-Path $applyRoot 'manifest-v3u.txt'
$checkPath = Join-Path $runRoot 'apply-check.txt'
$freshPath = Join-Path $runRoot 'fresh-apply.txt'
$utf8 = New-Object System.Text.UTF8Encoding($false)

New-Item -ItemType Directory -Force -Path $applyRoot, $runRoot | Out-Null
foreach ($path in @($scratch, $fresh)) {
    if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $path | Out-Null
}

function Initialize-ScratchRepo([string]$Root, [string]$SourceAssets, [string]$Message) {
    Copy-Item -LiteralPath $SourceAssets -Destination $Root -Recurse -Force
    Push-Location $Root
    try {
        & git init -q
        if ($LASTEXITCODE -ne 0) { throw 'git init failed' }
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

function Apply-Diff([string]$Root, [string]$Path) {
    $name = Split-Path -Leaf $Path
    $checkOut = @(& git -C $Root apply --check $Path 2>&1)
    $checkExit = $LASTEXITCODE
    if ($checkExit -ne 0) {
        throw ("$name does not apply (check exit $checkExit):`n" + ($checkOut -join "`n"))
    }

    $applyOut = @(& git -C $Root apply $Path 2>&1)
    $applyExit = $LASTEXITCODE
    if ($applyExit -ne 0) {
        throw ("$name failed to apply (apply exit $applyExit):`n" + ($applyOut -join "`n"))
    }
}

# A fresh copy of the CURRENT live audio folders and mixer, in the same shape the stages keep (no .meta).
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

    $mixerSource = Join-Path $repoRoot 'Assets\02_Shared\Audio\Mixers\Zombera.mixer'
    $mixerTarget = Join-Path $Destination 'Assets\02_Shared\Audio\Mixers\Zombera.mixer'
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $mixerTarget) | Out-Null
    Copy-Item -LiteralPath $mixerSource -Destination $mixerTarget -Force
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

# ---- 1. delta: stage-v3u-base -> stage-v3u -----------------------------------------------
Initialize-ScratchRepo $scratch (Join-Path $stageBaseRoot 'Assets') 'live v3u base (stage-v3u-base)'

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
    $check.Add('base=stage-v3u-base\Assets (fresh live folders at HEAD); delta tested is sfx-v3u.diff')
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
        throw 'v3u patch apply proof failed'
    }
}
finally {
    Pop-Location
}

# ---- 2. fresh live copy: sfx-v3u.diff must apply without the stage base repo ----------------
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
    try {
        Apply-Diff $fresh $diffPath
        $freshLines.Add('fresh live: sfx-v3u.diff applied')
    }
    catch {
        $freshOk = $false
        $freshLines.Add([string]$_.Exception.Message)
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
    $freshLines.Add('stagev3uMismatches=' + $mismatched)
    $freshLines.Add('freshApply=' + $(if ($freshOk -and $mismatched -eq 0) { 'PASS' } else { 'FAIL' }))
    if (-not $freshOk -or $mismatched -ne 0) { $freshOk = $false }
}
finally {
    Pop-Location
}

[System.IO.File]::WriteAllLines($freshPath, $freshLines, $utf8)
Write-Host ("fresh    live: files={0} mismatches={1} pass={2}" -f $changed.Count, $mismatched, $freshOk)
if (-not $freshOk -or $mismatched -ne 0) { exit 1 }
