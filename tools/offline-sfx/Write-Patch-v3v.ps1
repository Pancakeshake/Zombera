#requires -Version 5.1
<#
    Regenerates the v3v delta patch + manifest on top of the CURRENT live audio folders and proves it twice.

      stage-v3v-base   the CURRENT live Audio / Editor-Audio / Tests-Audio folders, the mixer, the four
                       unchanged test-dependency sources and the read-only Core/Vfx + 00_Framework/Vfx
                       references at HEAD (no .meta)
      stage-v3v        the base plus SfxImpactCueMap, SfxImpactVoice, SfxImpactSoundSink, the bridge
                       partial/lifecycle/weapons edits, the footstep hook and their tests, each new .cs
                       with its own script .meta (fresh GUIDs, copied template)
      scratch          initialised from stage-v3v-base, overlaid with stage-v3v, diffed against it, then
                       `git apply --check` + a real apply of the generated diff and every changed file
                       compared byte-for-byte (EOL-normalized) with stage-v3v
      fresh live       a SECOND repo seeded from the CURRENT live folders (no patches), then
                       sfx-v3v.diff; every changed file must equal stage-v3v

    Writes only artifacts\sfx\apply\sfx-v3v.diff, manifest-v3v.txt and runs\v3v\apply-check.txt,
    runs\v3v\fresh-apply.txt, runs\v3v\meta-proof.txt (plus the scratch repos under runs\v3v).
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$labRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = (Resolve-Path (Join-Path $labRoot '..\..')).Path
$stageBaseRoot = Join-Path $repoRoot 'artifacts\sfx\stage-v3v-base'
$stageRoot = Join-Path $repoRoot 'artifacts\sfx\stage-v3v'
$applyRoot = Join-Path $repoRoot 'artifacts\sfx\apply'
$runRoot = Join-Path $repoRoot 'artifacts\sfx\runs\v3v'
$scratch = Join-Path $runRoot 'applytest'
$fresh = Join-Path $runRoot 'fresh-live'
$diffPath = Join-Path $applyRoot 'sfx-v3v.diff'
$manifestPath = Join-Path $applyRoot 'manifest-v3v.txt'
$checkPath = Join-Path $runRoot 'apply-check.txt'
$freshPath = Join-Path $runRoot 'fresh-apply.txt'
$metaProofPath = Join-Path $runRoot 'meta-proof.txt'
$metaSource = Join-Path $repoRoot 'Assets\Tests\EditMode\Audio\SfxFireManifestTests.cs.meta'
$utf8 = New-Object System.Text.UTF8Encoding($false)
$metaPaths = @(
    'Assets/01_Game/00_Framework/Audio/Bridges/SfxImpactCueMap.cs.meta',
    'Assets/01_Game/00_Framework/Audio/Bridges/SfxImpactVoice.cs.meta',
    'Assets/01_Game/00_Framework/Audio/Bridges/SfxImpactSoundSink.cs.meta',
    'Assets/01_Game/00_Framework/Audio/Bridges/SfxGameplayBridge.Impacts.cs.meta',
    'Assets/Tests/EditMode/Audio/SfxImpactCueMapTests.cs.meta',
    'Assets/Tests/EditMode/Audio/SfxImpactVoiceTests.cs.meta',
    'Assets/Tests/EditMode/Audio/SfxFootstepHookTests.cs.meta'
)
$expectedPaths = @(
    'Assets/01_Game/00_Framework/Audio/Bridges/SfxGameplayBridge.cs',
    'Assets/01_Game/00_Framework/Audio/Bridges/SfxGameplayBridge.DirectControl.cs',
    'Assets/01_Game/00_Framework/Audio/Bridges/SfxGameplayBridge.Weapons.cs',
    'Assets/01_Game/00_Framework/Audio/Bridges/SfxFootstepTracker.cs',
    'Assets/01_Game/00_Framework/Audio/Bridges/SfxImpactCueMap.cs',
    'Assets/01_Game/00_Framework/Audio/Bridges/SfxImpactSoundSink.cs',
    'Assets/01_Game/00_Framework/Audio/Bridges/SfxImpactVoice.cs',
    'Assets/01_Game/00_Framework/Audio/Bridges/SfxGameplayBridge.Impacts.cs',
    'Assets/01_Game/00_Framework/Audio/Bridges/SfxImpactCueMap.cs.meta',
    'Assets/01_Game/00_Framework/Audio/Bridges/SfxImpactSoundSink.cs.meta',
    'Assets/01_Game/00_Framework/Audio/Bridges/SfxImpactVoice.cs.meta',
    'Assets/01_Game/00_Framework/Audio/Bridges/SfxGameplayBridge.Impacts.cs.meta',
    'Assets/Tests/EditMode/Audio/SfxImpactCueMapTests.cs',
    'Assets/Tests/EditMode/Audio/SfxImpactVoiceTests.cs',
    'Assets/Tests/EditMode/Audio/SfxFootstepHookTests.cs',
    'Assets/Tests/EditMode/Audio/SfxImpactCueMapTests.cs.meta',
    'Assets/Tests/EditMode/Audio/SfxImpactVoiceTests.cs.meta',
    'Assets/Tests/EditMode/Audio/SfxFootstepHookTests.cs.meta'
)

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

# A fresh copy of the CURRENT live folders the stage carries, in the same shape the stages keep (no .meta).
function Copy-LiveSfxTree([string]$Destination) {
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

    foreach ($relative in @('Assets\01_Game\00_Framework\Core\Vfx', 'Assets\01_Game\00_Framework\Vfx')) {
        $source = Join-Path $repoRoot $relative
        $target = Join-Path $Destination $relative
        New-Item -ItemType Directory -Force -Path $target | Out-Null
        $files = Get-ChildItem $source -Recurse -File |
            Where-Object { $_.Extension -eq '.cs' -or $_.Extension -eq '.asmdef' -or $_.Extension -eq '.asset' }
        foreach ($file in $files) {
            $inner = $file.FullName.Substring($source.Length + 1)
            $dest = Join-Path $target $inner
            New-Item -ItemType Directory -Force -Path (Split-Path -Parent $dest) | Out-Null
            Copy-Item -LiteralPath $file.FullName -Destination $dest -Force
        }
    }

    foreach ($relative in @(
        'Assets\01_Game\06_Inventory\Items\ItemPickedUpEvent.cs',
        'Assets\01_Game\06_Inventory\Items\ItemPickup.cs',
        'Assets\01_Game\08_UI\Scripts\Menus\MainMenuController.Wiring.cs',
        'Assets\01_Game\08_UI\Scripts\Menus\CharacterCreatorController.SelectionFlow.cs')) {
        $source = Join-Path $repoRoot $relative
        if (-not (Test-Path -LiteralPath $source)) { throw "live file missing: $source" }
        $dest = Join-Path $Destination $relative
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $dest) | Out-Null
        Copy-Item -LiteralPath $source -Destination $dest -Force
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
    if ($Relative.EndsWith('.meta', [StringComparison]::Ordinal)) {
        # Script metas have no final newline; compare the exact bytes the Unity Queue will import.
        $a = [System.IO.File]::ReadAllBytes($scratchFile)
        $b = [System.IO.File]::ReadAllBytes($stageFile)
        if ($a.Length -ne $b.Length) { return $false }
        for ($i = 0; $i -lt $a.Length; $i++) {
            if ($a[$i] -ne $b[$i]) { return $false }
        }

        return $true
    }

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

# Every new .cs ships its own script meta. All seven copy one live template byte for byte, change only
# the 32-hex GUID, and those GUIDs must be unique and absent from HEAD and from every live .meta.
function Test-V3vMetas([string]$StageRootPath, [string]$RepoRootPath, [string]$SourceMetaPath,
    [string[]]$RelativePaths, [string]$ProofPath) {
    $sourceBytes = [System.IO.File]::ReadAllBytes($SourceMetaPath)
    if ($sourceBytes.Length -ne 59) { throw "meta template must be 59 bytes: $SourceMetaPath" }
    $guidOffset = 27
    $guids = New-Object 'System.Collections.Generic.HashSet[string]'
    $lines = New-Object 'System.Collections.Generic.List[string]'
    $lines.Add('template=' + $SourceMetaPath + ' bytes=' + $sourceBytes.Length +
        ' sha256=' + (Get-FileHash -LiteralPath $SourceMetaPath -Algorithm SHA256).Hash.ToLowerInvariant())
    $lines.Add('guidOffset=' + $guidOffset + ' suffixBytes=' + ($sourceBytes.Length - $guidOffset - 32))
    foreach ($relative in $RelativePaths) {
        $metaPath = Join-Path $StageRootPath ($relative -replace '/', '\')
        if (-not (Test-Path -LiteralPath $metaPath)) { throw "missing meta: $metaPath" }
        $bytes = [System.IO.File]::ReadAllBytes($metaPath)
        if ($bytes.Length -ne $sourceBytes.Length) { throw "meta length mismatch: $metaPath" }
        for ($i = 0; $i -lt $guidOffset; $i++) {
            if ($bytes[$i] -ne $sourceBytes[$i]) { throw "meta prefix differs: $metaPath at byte $i" }
        }
        for ($i = $guidOffset + 32; $i -lt $bytes.Length; $i++) {
            if ($bytes[$i] -ne $sourceBytes[$i]) { throw "meta suffix differs: $metaPath at byte $i" }
        }

        $guid = [System.Text.Encoding]::ASCII.GetString($bytes, $guidOffset, 32)
        if ($guid -notmatch '^[0-9a-f]{32}$') { throw "meta GUID is not 32 lowercase hex: $metaPath ($guid)" }
        if (-not $guids.Add($guid)) { throw "duplicate v3v GUID $guid ($metaPath)" }

        $headOut = @(& git -C $RepoRootPath grep -c $guid HEAD 2>&1)
        $headExit = $LASTEXITCODE
        if ($headExit -ne 1 -or $headOut.Count -ne 0) {
            throw "GUID $guid is present in HEAD ($metaPath): exit=$headExit out=$($headOut -join '|')"
        }

        $liveOut = @(& findstr.exe /s /m /c:$guid (Join-Path $RepoRootPath 'Assets\*.meta') 2>&1)
        $liveExit = $LASTEXITCODE
        if ($liveExit -ne 1 -or $liveOut.Count -ne 0) {
            throw "GUID $guid is present in live metas ($metaPath): exit=$liveExit out=$($liveOut -join '|')"
        }

        $lines.Add(('guid={0} head=hits:0 live-meta=hits:0 unique=yes onlyGuidDiffers=yes sha256={1} file={2}' -f
            $guid, (Get-FileHash -LiteralPath $metaPath -Algorithm SHA256).Hash.ToLowerInvariant(),
            ($relative -replace '/', '\')))
    }

    [System.IO.File]::WriteAllLines($ProofPath, $lines, $utf8)
    Write-Host ("meta     {0} GUIDs unique, absent from HEAD and live metas ({1})" -f $guids.Count, $ProofPath)
}

Test-V3vMetas -StageRootPath $stageRoot -RepoRootPath $repoRoot -SourceMetaPath $metaSource `
    -RelativePaths $metaPaths -ProofPath $metaProofPath

# ---- 1. delta: stage-v3v-base -> stage-v3v -----------------------------------------------
Initialize-ScratchRepo $scratch (Join-Path $stageBaseRoot 'Assets') 'live v3v base (stage-v3v-base)'

Push-Location $scratch
try {
    Copy-Item -Path (Join-Path $stageRoot 'Assets\*') -Destination (Join-Path $scratch 'Assets') -Recurse -Force
    & git add -A
    & git diff --cached --binary --output="$diffPath"
    if ($LASTEXITCODE -ne 0) { throw 'git diff failed' }

    $nameStatus = @(& git diff --cached --name-status)
    if ($LASTEXITCODE -ne 0) { throw 'git diff --name-status failed' }
    $rows = New-Object 'System.Collections.Generic.List[string]'
    $actualPaths = New-Object 'System.Collections.Generic.List[string]'
    foreach ($line in $nameStatus) {
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        $parts = $line -split "`t"
        if ($parts.Count -lt 2) { continue }
        $status = $parts[0].Substring(0, 1)
        $relative = $parts[1] -replace '\\', '/'
        if (-not $relative.StartsWith('Assets/', [StringComparison]::Ordinal)) {
            throw "diff touched a non-Assets path: $relative"
        }
        if ($expectedPaths -notcontains $relative) {
            throw "diff touched an unexpected path: $relative"
        }

        $actualPaths.Add($relative)
        $full = Join-Path $scratch ($relative -replace '/', '\')
        $lines = if (Test-Path $full) { (Get-Content -LiteralPath $full).Count } else { 0 }
        $rows.Add(("{0} {1} {2}" -f $status, $lines, $relative))
    }

    if ($actualPaths.Count -ne $expectedPaths.Count) {
        throw ("v3v diff has {0} paths, expected {1}: [{2}]" -f
            $actualPaths.Count, $expectedPaths.Count, ($actualPaths -join ', '))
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
    $check.Add('base=stage-v3v-base\Assets (fresh live folders at HEAD); delta tested is sfx-v3v.diff')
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
        throw 'v3v patch apply proof failed'
    }
}
finally {
    Pop-Location
}

# ---- 2. fresh live copy: sfx-v3v.diff must apply without the stage base repo ----------------
Copy-LiveSfxTree $fresh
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
        $freshLines.Add('fresh live: sfx-v3v.diff applied')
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
    $freshLines.Add('stagev3vMismatches=' + $mismatched)
    $freshLines.Add('freshApply=' + $(if ($freshOk -and $mismatched -eq 0) { 'PASS' } else { 'FAIL' }))
    if (-not $freshOk -or $mismatched -ne 0) { $freshOk = $false }
}
finally {
    Pop-Location
}

[System.IO.File]::WriteAllLines($freshPath, $freshLines, $utf8)
Write-Host ("fresh    live: files={0} mismatches={1} pass={2}" -f $changed.Count, $mismatched, $freshOk)
if (-not $freshOk -or $mismatched -ne 0) { exit 1 }
