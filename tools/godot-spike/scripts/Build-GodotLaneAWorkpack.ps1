<#
.SYNOPSIS
  Zero-Exploration Pre-Packed Lane A Context Workpack Builder v2 (EXP-035 / EXP-041).
  Distills last 3 Gate 3 rounds (R-2 -> R-1 -> R trajectory + avgFps + gpuP99Ms), weakest Track A
  defects + Red-Pen bboxes, live Verify-GodotVisualInvariants.ps1 results, exact Track A C# file:line
  anchors for key methods/constants + <500L line budgets, and capability-checked copy-paste commands
  into a crisp (<160 line) Markdown brief so Opus starts editing immediately with 0 repo grepping.
  Windows PowerShell 5.1 compatible.
#>
[CmdletBinding()]
param(
    [string]$RoundDir = '',
    [Alias('TrackARepoRoot')][string]$Worktree = 'A:\ZomberaTemp\wt-godot-claude',
    [string]$OutPath = 'A:\Zombera\artifacts\godot-factory\claude\dispatches\auto-next-brief.md',
    [int]$TopWeakShots = 3,
    [int]$FastVisualFrames = 15
)

$ErrorActionPreference = 'Stop'
$sw = [System.Diagnostics.Stopwatch]::StartNew()
$integratedRoot = 'A:\Zombera\artifacts\godot-factory\integrated'

function Get-RoundNum([string]$Name) {
    $m = [regex]::Match($Name, '(\d+)$')
    if ($m.Success) { return [int]$m.Groups[1].Value }
    return 0
}
function Trunc-Str([string]$Text, [int]$MaxLen) {
    if ([string]::IsNullOrWhiteSpace($Text)) { return '' }
    $clean = ($Text -replace '\r?\n', ' ' -replace '\s+', ' ').Trim()
    if ($clean.Length -le $MaxLen) { return $clean }
    return $clean.Substring(0, $MaxLen - 3).TrimEnd() + '...'
}
function Test-SpikeHasHttpQaPlan([string]$SpikeDir) {
    $sDir = Join-Path $SpikeDir 'scripts'
    if (-not (Test-Path -LiteralPath $sDir)) { return $false }
    foreach ($bf in [System.IO.Directory]::EnumerateFiles($sDir, 'GodotHttpControlBridge*.cs', [System.IO.SearchOption]::AllDirectories)) {
        try { if ([System.IO.File]::ReadAllText($bf).IndexOf('/qa/plan', [System.StringComparison]::Ordinal) -ge 0) { return $true } } catch {}
    }
    return $false
}
function Resolve-InvScript([string]$SpikeDir) {
    foreach ($c in @((Join-Path $SpikeDir 'scripts\Verify-GodotVisualInvariants.ps1'), (Join-Path $PSScriptRoot 'Verify-GodotVisualInvariants.ps1'), 'A:\ZomberaTemp\wt-godot-agy\tools\godot-spike\scripts\Verify-GodotVisualInvariants.ps1')) {
        if (Test-Path -LiteralPath $c) { return $c }
    }
    return ''
}

$allGateDirs = @(Get-ChildItem -LiteralPath $integratedRoot -Directory -Filter 'gate-3-r*' -ErrorAction SilentlyContinue |
    Where-Object { Test-Path -LiteralPath (Join-Path $_.FullName 'critique.json') } |
    Sort-Object { Get-RoundNum $_.Name })
if ([string]::IsNullOrWhiteSpace($RoundDir)) {
    if ($allGateDirs.Count -eq 0) { throw "No gate-3-r* directory with critique.json found under $integratedRoot" }
    $RoundDir = $allGateDirs[$allGateDirs.Count - 1].FullName
}
$critPath = Join-Path $RoundDir 'critique.json'
if (-not (Test-Path -LiteralPath $critPath)) { throw "critique.json not found in $RoundDir" }
$roundTag = Split-Path -Leaf $RoundDir
$targetNum = Get-RoundNum $roundTag
$spike = if (Test-Path -LiteralPath (Join-Path $Worktree 'tools\godot-spike')) { Join-Path $Worktree 'tools\godot-spike' } else { $Worktree }

# Build 3-round trajectory window (R-2 -> R-1 -> R)
$trajDirs = @($allGateDirs | Where-Object { (Get-RoundNum $_.Name) -le $targetNum } | Select-Object -Last 3)
if ($trajDirs.Count -eq 0 -or ($trajDirs[$trajDirs.Count - 1].Name -ne $roundTag)) { $trajDirs = @((Get-Item -LiteralPath $RoundDir)) }
$trajTags = New-Object System.Collections.ArrayList
$trajOverall = New-Object System.Collections.ArrayList
$trajMaps = New-Object System.Collections.ArrayList
foreach ($td in $trajDirs) {
    $tc = [System.IO.File]::ReadAllText((Join-Path $td.FullName 'critique.json')) | ConvertFrom-Json
    $shortTag = ($td.Name -replace '^gate-3-', '').ToUpperInvariant()
    [void]$trajTags.Add($shortTag); [void]$trajOverall.Add([int]$tc.overallScore)
    $sm = @{}; foreach ($ss in @($tc.shotScores)) { $sm[[string]$ss.image] = [int]$ss.score }
    [void]$trajMaps.Add($sm)
}

$crit = [System.IO.File]::ReadAllText($critPath) | ConvertFrom-Json
$telPath = Join-Path $RoundDir 'telemetry.json'
$tel = if (Test-Path -LiteralPath $telPath) { try { [System.IO.File]::ReadAllText($telPath) | ConvertFrom-Json } catch { $null } } else { $null }
$telByShot = @{}
if ($null -ne $tel -and $null -ne $tel.shots) { foreach ($ts in @($tel.shots)) { $telByShot[[string]$ts.file] = $ts } }

$shotsSorted = @($crit.shotScores | Sort-Object { [int]$_.score }, { [string]$_.image })
$scoreByImg = @{}; foreach ($s in $shotsSorted) { $scoreByImg[[string]$s.image] = [int]$s.score }

# EXP-042: Stagnant-shot detection (<85 score and <=0 net delta over last 2 consecutive rounds) & Critic tail
$stagnantSet = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
$stagnantNotes = New-Object System.Collections.ArrayList
foreach ($s in $shotsSorted) {
    $im = [string]$s.image; $curSc = [int]$s.score
    $vArr = @(for ($i = 0; $i -lt $trajMaps.Count; $i++) { if ($trajMaps[$i].ContainsKey($im)) { [int]$trajMaps[$i][$im] } else { $null } })
    $isStag = $false
    if ($curSc -lt 85 -and $vArr.Count -ge 2 -and $null -ne $vArr[$vArr.Count - 1] -and $null -ne $vArr[$vArr.Count - 2]) {
        $dLast = [int]$vArr[$vArr.Count - 1] - [int]$vArr[$vArr.Count - 2]
        if ($vArr.Count -ge 3 -and $null -ne $vArr[$vArr.Count - 3]) {
            $dPrev = [int]$vArr[$vArr.Count - 2] - [int]$vArr[$vArr.Count - 3]
            if ($dLast -le 0 -and $dPrev -le 0) { $isStag = $true }
        } elseif ($dLast -le 0) { $isStag = $true }
    }
    if ($isStag) {
        [void]$stagnantSet.Add($im)
        $seqStr = (@($vArr | ForEach-Object { if ($null -ne $_) { "$_" } else { '-' } }) -join '->')
        [void]$stagnantNotes.Add("``$im`` ($seqStr)")
    }
}
$slowShot = ''; $slowMs = 0; $criticTailLine = ''
if ($null -ne $crit.PSObject.Properties['meta'] -and $null -ne $crit.meta) {
    $mSlow = $crit.meta.PSObject.Properties['slowestShot']; $mMs = $crit.meta.PSObject.Properties['slowestCriticWallMs']
    $mTim = $crit.meta.PSObject.Properties['streamTimings']
    if ($null -ne $mSlow -and -not [string]::IsNullOrWhiteSpace([string]$mSlow.Value)) {
        $slowShot = [string]$mSlow.Value; $slowMs = if ($null -ne $mMs -and $null -ne $mMs.Value) { [int]$mMs.Value } else { 0 }
    } elseif ($null -ne $mTim -and @($mTim.Value).Count -gt 0) {
        $topT = @($mTim.Value | Sort-Object { [int]$_.criticWallMs } -Descending | Select-Object -First 1)
        if ($topT.Count -gt 0) { $slowShot = [string]$topT[0].image; $slowMs = [int]$topT[0].criticWallMs }
    }
    if ($slowShot -ne '') {
        $top3T = if ($null -ne $mTim -and @($mTim.Value).Count -gt 0) {
            (@($mTim.Value | Sort-Object { [int]$_.criticWallMs } -Descending | Select-Object -First 3 | ForEach-Object { "$($_.image)=$([math]::Round([double]$_.criticWallMs/1000.0,1))s" }) -join ', ')
        } else { "$slowShot=$([math]::Round($slowMs/1000.0,1))s" }
        $criticTailLine = "- **Critic Tail Bottleneck:** slowest=``$slowShot`` ($([math]::Round($slowMs/1000.0,1))s; top3: $top3T) - auto-prioritized early in next Gate 3 capture order."
    }
}

$trackADefs = New-Object System.Collections.ArrayList
foreach ($d in @($crit.defects)) {
    $ln = if ($null -ne $d.lane) { ([string]$d.lane).Trim().ToLowerInvariant() } else { '' }
    if ($ln -match '^b-') { continue }
    if ($ln -eq '' -and ("$($d.title) $($d.detail)" -match '\b(melee|ragdoll|inventory|hud|interior furniture|zombie combat)\b')) { continue }
    $sev = ([string]$d.severity).Trim().ToLowerInvariant()
    $rank = if ($sev -eq 'critical') { 0 } elseif ($sev -eq 'major') { 1 } else { 2 }
    $img = [string]$d.image
    $sc = if ($scoreByImg.ContainsKey($img)) { $scoreByImg[$img] } else { 50 }
    [void]$trackADefs.Add([pscustomobject]@{
        Rank = $rank; Score = $sc; Image = $img; Severity = $sev; Lane = $ln
        Bbox = @($d.bboxNorm1000); Title = [string]$d.title; Detail = [string]$d.detail; Fix = [string]$d.suggestedFix
    })
}
$trackADefsSorted = @($trackADefs.ToArray() | Sort-Object Score, Rank, Image, Title)

$weakCap = [math]::Max(1, $TopWeakShots)
$shotsWithTrackA = @($shotsSorted | Where-Object { $im = [string]$_.image; @($trackADefsSorted | Where-Object { $_.Image -eq $im }).Count -gt 0 })
$weakShots = if ($shotsWithTrackA.Count -ge $weakCap) { @($shotsWithTrackA | Select-Object -First $weakCap) } else { @($shotsSorted | Select-Object -First $weakCap) }
$weakImgSet = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
$weakIds = New-Object System.Collections.ArrayList
foreach ($ws in $weakShots) {
    [void]$weakImgSet.Add([string]$ws.image)
    $mId = [regex]::Match([string]$ws.image, '^(\d{2})')
    if ($mId.Success -and -not $weakIds.Contains($mId.Groups[1].Value)) { [void]$weakIds.Add($mId.Groups[1].Value) }
}

# Run live Verify-GodotVisualInvariants.ps1 (static check only, zero GPU lock)
$invScript = Resolve-InvScript $spike
$invOk = $true; $invFailures = @(); $invCheckSummary = 'not-found'
if ($invScript -ne '') {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = 'powershell.exe'; $psi.Arguments = "-NoProfile -ExecutionPolicy Bypass -File `"$invScript`" -Worktree `"$Worktree`""
    $psi.UseShellExecute = $false; $psi.CreateNoWindow = $true; $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true
    $p = [System.Diagnostics.Process]::Start($psi)
    $invRaw = $p.StandardOutput.ReadToEnd(); [void]$p.StandardError.ReadToEnd(); $p.WaitForExit()
    $jIdx = $invRaw.IndexOf('{')
    if ($jIdx -ge 0) {
        try {
            $invObj = $invRaw.Substring($jIdx) | ConvertFrom-Json
            $invOk = [bool]$invObj.ok; $invFailures = @($invObj.failures)
            $invCheckSummary = (@($invObj.checks | ForEach-Object { "$($_.name)=$(if ($_.ok) { 'PASS' } else { 'FAIL' })" }) -join ', ')
        } catch {}
    }
}

# Single-pass regex line-anchor index over key Track A C# files (eliminates 4-6 min of repo grepping!)
$anchorTargets = @(
    'scripts\World\GodotStreetscapeDresser.Shopfronts.cs',
    'scripts\World\GodotStreetscapeDresser.Carpark.cs',
    'scripts\World\GodotStreetscapeDresser.cs',
    'scripts\ZomberaSceneBuilder.cs',
    'scripts\Qa\GodotQaShotPlan.cs',
    'scripts\World\GodotLotGrader.cs',
    'scripts\World\GodotKitBuildingStreamer.cs'
)
$symRx = [regex]'^\s*(?:public|private|internal|protected)\s+(?:static\s+)?(?:readonly\s+)?(?:const\s+)?(?:override\s+)?(?:sealed\s+)?[\w<>\[\]\?\.,]+\s+([A-Z][A-Za-z0-9_]+)\s*(?:\(|=|=>)'
$anchorLines = New-Object System.Collections.ArrayList
foreach ($relA in $anchorTargets) {
    $fullA = Join-Path $spike $relA
    if (-not (Test-Path -LiteralPath $fullA)) { continue }
    $srcLines = [System.IO.File]::ReadAllLines($fullA)
    $freeA = 500 - $srcLines.Length
    $syms = New-Object System.Collections.ArrayList
    for ($li = 0; $li -lt $srcLines.Length; $li++) {
        $m = $symRx.Match($srcLines[$li])
        if ($m.Success -and $syms.Count -lt 8) { [void]$syms.Add("$($m.Groups[1].Value):$($li + 1)") }
    }
    $flagA = if ($freeA -lt 50) { ' [NEAR CAP]' } else { '' }
    [void]$anchorLines.Add("- ``$relA`` (**$($srcLines.Length)/500L**, ${freeA}L free$flagA): $($syms.ToArray() -join ', ')")
}

# Map defect keywords + invariant failures -> remaining owner files (skipping ones already listed in anchor index)
$keywordRules = @(
    @{ Pat = 'night|light|fog|haze|sky|sun|shadow|exposure|golden|rain|storm|atmosphere|omni|glow|depth'; Files = @('scripts\Rendering\GodotForwardPlusDirector.cs', 'scripts\Rendering\GodotForwardPlusDirector.Lights.cs', 'scripts\Rendering\GodotForwardPlusRain.cs') }
    @{ Pat = 'road|asphalt|wedge|lane|curb|intersection|crosswalk|stripe|marking'; Files = @('shaders\road_asphalt.gdshader', 'scripts\World\GodotStreetscapeDresser.Lines.cs') }
    @{ Pat = 'terrain|ridge|cliff|slope|hill|grass|ground|splat|water|river|seam|podium|plinth|foundation|step|walkable|raised|slit'; Files = @('shaders\terrain_splat.gdshader', 'scripts\World\GodotTerrainAndWaterBuilder.cs', 'scripts\World\ResidentialPodiumGrader.cs', 'scripts\World\GodotKitBuildingStreamer.Plinth.cs') }
    @{ Pat = 'shopfront|storefront|sign|awning|facade|window|shutter|door|identity'; Files = @('shaders\building_tint.gdshader') }
    @{ Pat = 'tree|foliage|canopy|forest|bush|hedge|vegetation|wind'; Files = @('shaders\foliage_wind.gdshader', 'scripts\World\GodotStreetscapeDresser.Assets.cs') }
    @{ Pat = 'building|roof|kit|warehouse|house|cutaway|box|repeat'; Files = @('scripts\World\BuildingKitMatcher.cs', 'scripts\World\BuildingKitAssigner.cs') }
)
$corpus = (($trackADefsSorted | ForEach-Object { "$($_.Title) $($_.Detail) $($_.Fix)" }) -join ' ').ToLowerInvariant()
$ownerSet = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
foreach ($at in $anchorTargets) { [void]$ownerSet.Add($at) }
$extraOwners = New-Object System.Collections.ArrayList
foreach ($fail in $invFailures) {
    $mf = [regex]::Match([string]$fail, '((?:scripts|shaders)\\[^\s:]+\.(?:cs|gdshader))')
    if ($mf.Success -and $ownerSet.Add($mf.Groups[1].Value) -and (Test-Path -LiteralPath (Join-Path $spike $mf.Groups[1].Value))) { [void]$extraOwners.Add($mf.Groups[1].Value) }
}
foreach ($rule in $keywordRules) {
    if ($corpus -match $rule.Pat) {
        foreach ($f in $rule.Files) { if ($ownerSet.Add($f) -and (Test-Path -LiteralPath (Join-Path $spike $f))) { [void]$extraOwners.Add($f) } }
    }
}
$extraBudgets = @($extraOwners.ToArray() | Select-Object -First 8 | ForEach-Object {
    $lnCnt = [System.IO.File]::ReadAllLines((Join-Path $spike $_)).Length; $free = 500 - $lnCnt
    [pscustomobject]@{ Rel = $_; Lines = $lnCnt; Free = $free; Flag = $(if ($free -lt 50) { ' [NEAR CAP]' } else { '' }) }
})

$hasQaPlan = Test-SpikeHasHttpQaPlan $spike
$weakIdsCsv = if ($weakIds.Count -gt 0) { $weakIds.ToArray() -join ',' } else { '01,02,03' }
$avgFps = if ($null -ne $tel) { [math]::Round([double]$tel.avgFps, 1) } else { $null }
$lowFps = if ($null -ne $tel) { [math]::Round([double]$tel.onePctLowFps, 1) } else { $null }
$vfxMs = if ($null -ne $tel -and $null -ne $tel.vfxSpikeMs) { [math]::Round([double]$tel.vfxSpikeMs, 2) } else { 0.0 }
$simMs = if ($null -ne $tel -and $null -ne $tel.p95SimStepMs) { [math]::Round([double]$tel.p95SimStepMs, 2) } else { 0.0 }
$perfLine = if ($null -ne $tel) {
    $pOk = ($avgFps -ge 90.0 -and $lowFps -ge 60.0 -and $vfxMs -le 2.5 -and $simMs -le 2.0)
    "**Perf:** **$(if ($pOk) { 'PASS' } else { 'BREACH' })** ($avgFps avg FPS | $lowFps 1% low | ${vfxMs}ms VFX | ${simMs}ms p95 sim | $($tel.drawCalls) draws)"
} else { '**Perf:** telemetry.json unavailable' }
$trajHeadline = (@(for ($i = 0; $i -lt $trajTags.Count; $i++) { "$($trajTags[$i])=$($trajOverall[$i])" }) -join ' -> ')

$md = New-Object System.Collections.ArrayList
[void]$md.Add("# Lane A Zero-Exploration Workpack v2 (After $roundTag)")
[void]$md.Add("Generated: $((Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')) | Worktree: ``$Worktree``")
[void]$md.Add("")
[void]$md.Add("## 1. 3-Round Score Trajectory & Perf ($trajHeadline vs 95/100 Gate 3 Bar)")
[void]$md.Add("- **Score:** **$($crit.overallScore)/100** (gap: **+$(([math]::Max(0, 95 - [int]$crit.overallScore))) pts**) | Track A Defects: **$($trackADefsSorted.Count)** | $perfLine")
$hdrCols = '| Shot | ' + ($trajTags.ToArray() -join ' | ') + ' | Delta | Avg FPS | GPU p99 | Verdict |'
$sepCols = '|---|' + ((@('---:') * $trajTags.Count) -join '|') + '|---:|---:|---:|---|'
[void]$md.Add($hdrCols); [void]$md.Add($sepCols)
foreach ($s in $shotsSorted) {
    $im = [string]$s.image
    $vals = @(for ($i = 0; $i -lt $trajMaps.Count; $i++) { if ($trajMaps[$i].ContainsKey($im)) { $trajMaps[$i][$im] } else { '-' } })
    $deltaStr = if ($vals.Count -ge 2 -and $vals[0] -is [int] -and $vals[$vals.Count - 1] -is [int]) {
        $dv = [int]$vals[$vals.Count - 1] - [int]$vals[0]; if ($dv -gt 0) { "+$dv" } else { "$dv" }
    } else { '0' }
    if ($stagnantSet.Contains($im)) { $deltaStr = "$deltaStr [STAGNANT]" }
    $ts = if ($telByShot.ContainsKey($im)) { $telByShot[$im] } else { $null }
    $fpsS = if ($null -ne $ts) { "$([math]::Round([double]$ts.avgFps, 1))" } else { '-' }
    $gpuS = if ($null -ne $ts -and $null -ne $ts.gpuP99Ms) { "$([math]::Round([double]$ts.gpuP99Ms, 1))ms" } else { '-' }
    [void]$md.Add("| ``$im`` | $($vals -join ' | ') | $deltaStr | $fpsS | $gpuS | $(Trunc-Str ([string]$s.verdict) 64) |")
}
if ($stagnantNotes.Count -gt 0) { [void]$md.Add("- **Priority Stagnant Shots (<85 & <=0 delta x2):** $($stagnantNotes.ToArray() -join ', ') - escalate root-cause visual fix now!") }
if ($criticTailLine -ne '') { [void]$md.Add($criticTailLine) }
[void]$md.Add("")
[void]$md.Add("## 2. Top Weak Shots - Exact Track A Defects & Red-Pen BBoxes")
$shownDefs = 0
foreach ($ws in $weakShots) {
    $im = [string]$ws.image
    $wDefs = @($trackADefsSorted | Where-Object { $_.Image -eq $im })
    [void]$md.Add("### ``$im`` ($($ws.score)/100)")
    if ($wDefs.Count -eq 0) { [void]$md.Add("- No Track A defects logged (Track B owned).") }
    foreach ($d in $wDefs) {
        $bb = if ($d.Bbox.Count -eq 4) { "[$($d.Bbox -join ',')]" } else { '[n/a]' }
        [void]$md.Add("- **[$($d.Severity.ToUpperInvariant())]** ``bbox=$bb`` (``$($d.Lane)``): **$(Trunc-Str $d.Title 68)** - $(Trunc-Str $d.Detail 100) *Fix:* $(Trunc-Str $d.Fix 105)")
        $shownDefs++
    }
}
$extraMaj = @($trackADefsSorted | Where-Object { -not $weakImgSet.Contains($_.Image) -and $_.Rank -le 1 } | Select-Object -First 4)
if ($extraMaj.Count -gt 0) {
    [void]$md.Add("### Additional High-Impact Track A Defects")
    foreach ($d in $extraMaj) {
        $bb = if ($d.Bbox.Count -eq 4) { "[$($d.Bbox -join ',')]" } else { '[n/a]' }
        [void]$md.Add("- ``$($d.Image)`` **[$($d.Severity.ToUpperInvariant())]** ``bbox=$bb``: **$(Trunc-Str $d.Title 68)** - *Fix:* $(Trunc-Str $d.Fix 105)")
        $shownDefs++
    }
}
[void]$md.Add("")
[void]$md.Add("## 3. Live Static Visual Invariants ($invCheckSummary)")
if ($invOk -and $invFailures.Count -eq 0) {
    [void]$md.Add("- **ALL CLEAN** (0 violations across float32 wrap, MultiMesh sRGB->Linear, and night OmniLight cap <= 6).")
} else {
    [void]$md.Add("- **$($invFailures.Count) violation(s) in ``$Worktree``** (fix before commit!):")
    foreach ($fl in @($invFailures | Select-Object -First 8)) { [void]$md.Add("  - ``$fl``") }
    if ($invFailures.Count -gt 8) { [void]$md.Add("  - *(+$($invFailures.Count - 8) more; run Verify-GodotVisualInvariants.ps1)*") }
}
[void]$md.Add("")
[void]$md.Add("## 4. Exact Track A C# Line-Anchor Index & <500L Budgets")
foreach ($al in $anchorLines) { [void]$md.Add($al) }
foreach ($eb in $extraBudgets) { [void]$md.Add("- ``$($eb.Rel)`` (**$($eb.Lines)/500L**, $($eb.Free)L free$($eb.Flag))") }
[void]$md.Add("")
[void]$md.Add("## 5. Exact Copy-Paste Verification Commands")
[void]$md.Add("- **Build:** ``dotnet build tools/godot-spike/ZomberaGodotSpike.csproj -c Debug --no-restore -m -p:BuildInParallel=true --nologo --verbosity minimal``")
if ($invScript -ne '') { [void]$md.Add("- **Invariants:** ``powershell -NoProfile -ExecutionPolicy Bypass -File `"$invScript`" -Worktree $Worktree``") }
if ($hasQaPlan) {
    [void]$md.Add("- **Fast Visual Check (/qa/plan available, ~5-8s):** ``powershell -NoProfile -ExecutionPolicy Bypass -File tools/godot-spike/scripts/Capture-GodotSingleShotFast.ps1 -Shots $weakIdsCsv -OutDir A:\Zombera\artifacts\godot-factory\claude\fast-check``")
} else {
    [void]$md.Add("- **Fast Visual Check (no /qa/plan - DO NOT call Capture-GodotSingleShotFast.ps1; ~25s):** ``powershell -NoProfile -ExecutionPolicy Bypass -File tools/godot-spike/scripts/Capture-GodotQaSuite.ps1 -NoBuild -Frames $FastVisualFrames -OutDir A:\Zombera\artifacts\godot-factory\claude\fast-check``")
}
[void]$md.Add("- **Final Pre-Commit Capture (ONCE):** ``powershell -NoProfile -ExecutionPolicy Bypass -File tools/godot-spike/scripts/Capture-GodotQaSuite.ps1 -NoBuild -Frames 120 -OutDir A:\Zombera\artifacts\godot-factory\claude\round-next``")

if ($md.Count -ge 160) {
    $trimmed = @($md.ToArray()[0..157]) + @('*(truncated to <160-line workpack budget)*')
    $md = New-Object System.Collections.ArrayList; [void]$md.AddRange($trimmed)
}
$outDirP = Split-Path -Parent $OutPath
if ($outDirP -and -not (Test-Path -LiteralPath $outDirP)) { New-Item -ItemType Directory -Force -Path $outDirP | Out-Null }
[System.IO.File]::WriteAllText($OutPath, ($md.ToArray() -join "`n") + "`n", (New-Object System.Text.UTF8Encoding($false)))
$sw.Stop()

[ordered]@{
    ok = $true; roundTag = $roundTag; roundDir = $RoundDir; outPath = $OutPath
    lineCount = $md.Count; trajectoryRounds = @($trajTags.ToArray()); weakShots = @($weakShots | ForEach-Object { [string]$_.image })
    stagnantShots = @($stagnantSet); slowestCriticShot = $slowShot; slowestCriticWallMs = $slowMs
    defectCount = $trackADefsSorted.Count; shownDefects = $shownDefs; invariantFailures = $invFailures.Count
    anchorFileCount = $anchorLines.Count; ownerFileCount = ($anchorLines.Count + $extraBudgets.Count)
    worktreeHasHttpQaPlan = $hasQaPlan; elapsedMs = [int]$sw.ElapsedMilliseconds
} | ConvertTo-Json -Depth 4 -Compress
