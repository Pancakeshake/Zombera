<#
.SYNOPSIS
  Zero-Exploration Pre-Packed Lane A Context Workpack Builder (EXP-035).
  Distills latest Gate 3 critique.json, telemetry.json, live Verify-GodotVisualInvariants.ps1 output,
  keyword-mapped Track A owner file <500L line budgets, and capability-checked copy-paste commands
  into a compact (<=180 line) Markdown brief so Lane A starts editing immediately with 0 exploration waste.
  Windows PowerShell 5.1 compatible.
#>
[CmdletBinding()]
param(
    [string]$RoundDir = '',
    [string]$Worktree = 'A:\ZomberaTemp\wt-godot-claude',
    [string]$OutPath = 'A:\Zombera\artifacts\godot-factory\claude\dispatches\auto-next-brief.md',
    [int]$TopWeakShots = 3,
    [int]$FastVisualFrames = 15
)

$ErrorActionPreference = 'Stop'
$sw = [System.Diagnostics.Stopwatch]::StartNew()
$integratedRoot = 'A:\Zombera\artifacts\godot-factory\integrated'

if ([string]::IsNullOrWhiteSpace($RoundDir)) {
    $latest = Get-ChildItem -LiteralPath $integratedRoot -Directory -Filter 'gate-3-r*' -ErrorAction SilentlyContinue |
        Where-Object { Test-Path -LiteralPath (Join-Path $_.FullName 'critique.json') } |
        Sort-Object { $m = [regex]::Match($_.Name, '(\d+)$'); if ($m.Success) { [int]$m.Groups[1].Value } else { 0 } } -Descending |
        Select-Object -First 1
    if ($null -eq $latest) { throw "No gate-3-r* directory with critique.json found under $integratedRoot" }
    $RoundDir = $latest.FullName
}
$critPath = Join-Path $RoundDir 'critique.json'
if (-not (Test-Path -LiteralPath $critPath)) { throw "critique.json not found in $RoundDir" }
$roundTag = Split-Path -Leaf $RoundDir
$spike = if (Test-Path -LiteralPath (Join-Path $Worktree 'tools\godot-spike')) { Join-Path $Worktree 'tools\godot-spike' } else { $Worktree }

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
    foreach ($c in @(
        (Join-Path $SpikeDir 'scripts\Verify-GodotVisualInvariants.ps1'),
        (Join-Path $PSScriptRoot 'Verify-GodotVisualInvariants.ps1'),
        'A:\ZomberaTemp\wt-godot-agy\tools\godot-spike\scripts\Verify-GodotVisualInvariants.ps1'
    )) { if (Test-Path -LiteralPath $c) { return $c } }
    return ''
}

$crit = [System.IO.File]::ReadAllText($critPath) | ConvertFrom-Json
$telPath = Join-Path $RoundDir 'telemetry.json'
$tel = if (Test-Path -LiteralPath $telPath) { try { [System.IO.File]::ReadAllText($telPath) | ConvertFrom-Json } catch { $null } } else { $null }

$shotsSorted = @($crit.shotScores | Sort-Object { [int]$_.score }, { [string]$_.image })
$scoreByImg = @{}; foreach ($s in $shotsSorted) { $scoreByImg[[string]$s.image] = [int]$s.score }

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

# Pick weakest shots (preferring shots with Track A defects so Lane B-only shots do not crowd out Track A fixes)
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
    $psi.FileName = 'powershell.exe'
    $psi.Arguments = "-NoProfile -ExecutionPolicy Bypass -File `"$invScript`" -Worktree `"$Worktree`""
    $psi.UseShellExecute = $false; $psi.CreateNoWindow = $true
    $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true
    $p = [System.Diagnostics.Process]::Start($psi)
    $invRaw = $p.StandardOutput.ReadToEnd(); [void]$p.StandardError.ReadToEnd(); $p.WaitForExit()
    $jIdx = $invRaw.IndexOf('{')
    if ($jIdx -ge 0) {
        try {
            $invObj = $invRaw.Substring($jIdx) | ConvertFrom-Json
            $invOk = [bool]$invObj.ok
            $invFailures = @($invObj.failures)
            $invCheckSummary = (@($invObj.checks | ForEach-Object { "$($_.name)=$(if ($_.ok) { 'PASS' } else { 'FAIL' })" }) -join ', ')
        } catch {}
    }
}

# Map defect keywords + invariant file paths -> verified owner files in $spike with <500L line budgets
$keywordRules = @(
    @{ Pat = 'shopfront|storefront|sign|awning|facade|window|shutter|door|identity'; Files = @('scripts\World\GodotStreetscapeDresser.Shopfronts.cs', 'scripts\World\GodotKitBuildingStreamer.cs', 'shaders\building_tint.gdshader') }
    @{ Pat = 'night|light|fog|haze|sky|sun|shadow|exposure|golden|rain|storm|atmosphere|omni|glow|depth'; Files = @('scripts\Rendering\GodotForwardPlusDirector.cs', 'scripts\Rendering\GodotForwardPlusDirector.Lights.cs', 'scripts\Rendering\GodotForwardPlusRain.cs') }
    @{ Pat = 'carpark|parking|lot|bay|parked|vehicle|streetscape|prop|clutter|bench|trash|lamp|pole'; Files = @('scripts\World\GodotStreetscapeDresser.Carpark.cs', 'scripts\World\GodotStreetscapeDresser.cs', 'scripts\World\GodotStreetscapeDresser.Assets.cs') }
    @{ Pat = 'road|asphalt|wedge|lane|curb|intersection|crosswalk|stripe|marking'; Files = @('shaders\road_asphalt.gdshader', 'scripts\World\GodotStreetscapeDresser.Lines.cs', 'scripts\World\GodotLotGrader.cs') }
    @{ Pat = 'terrain|ridge|cliff|slope|hill|grass|ground|splat|water|river|seam|podium|plinth|foundation|step|walkable|raised|slit'; Files = @('shaders\terrain_splat.gdshader', 'scripts\World\GodotTerrainAndWaterBuilder.cs', 'scripts\World\ResidentialPodiumGrader.cs', 'scripts\World\GodotKitBuildingStreamer.Plinth.cs') }
    @{ Pat = 'tree|foliage|canopy|forest|bush|hedge|vegetation|wind'; Files = @('shaders\foliage_wind.gdshader', 'scripts\World\GodotStreetscapeDresser.Assets.cs') }
    @{ Pat = 'building|roof|kit|warehouse|house|cutaway|box|repeat'; Files = @('scripts\World\BuildingKitMatcher.cs', 'scripts\World\BuildingKitAssigner.cs', 'scripts\World\GodotKitLibrary.cs') }
)
$corpus = (($trackADefsSorted | ForEach-Object { "$($_.Title) $($_.Detail) $($_.Fix)" }) -join ' ').ToLowerInvariant()
$ownerSet = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
$ownerList = New-Object System.Collections.ArrayList
foreach ($fail in $invFailures) {
    $mf = [regex]::Match([string]$fail, '((?:scripts|shaders)\\[^\s:]+\.(?:cs|gdshader))')
    if ($mf.Success) {
        $rf = $mf.Groups[1].Value
        if ($ownerSet.Add($rf) -and (Test-Path -LiteralPath (Join-Path $spike $rf))) { [void]$ownerList.Add($rf) }
    }
}
foreach ($rule in $keywordRules) {
    if ($corpus -match $rule.Pat) {
        foreach ($f in $rule.Files) {
            if ($ownerSet.Add($f) -and (Test-Path -LiteralPath (Join-Path $spike $f))) { [void]$ownerList.Add($f) }
        }
    }
}
$ownerBudgets = @($ownerList.ToArray() | Select-Object -First 18 | ForEach-Object {
    $full = Join-Path $spike $_
    $lnCnt = [System.IO.File]::ReadAllLines($full).Length
    $free = 500 - $lnCnt
    $flag = if ($free -lt 50) { ' [NEAR CAP - SPLIT PARTIAL]' } else { '' }
    [pscustomobject]@{ Rel = $_; Lines = $lnCnt; Free = $free; Flag = $flag }
})

$hasQaPlan = Test-SpikeHasHttpQaPlan $spike
$weakIdsCsv = if ($weakIds.Count -gt 0) { $weakIds.ToArray() -join ',' } else { '01,02,03' }
$avgFps = if ($null -ne $tel) { [math]::Round([double]$tel.avgFps, 1) } else { $null }
$lowFps = if ($null -ne $tel) { [math]::Round([double]$tel.onePctLowFps, 1) } else { $null }
$vfxMs = if ($null -ne $tel -and $null -ne $tel.vfxSpikeMs) { [math]::Round([double]$tel.vfxSpikeMs, 2) } else { 0.0 }
$simMs = if ($null -ne $tel -and $null -ne $tel.p95SimStepMs) { [math]::Round([double]$tel.p95SimStepMs, 2) } else { 0.0 }
$perfLine = if ($null -ne $tel) {
    $pOk = ($avgFps -ge 90.0 -and $lowFps -ge 60.0 -and $vfxMs -le 2.5 -and $simMs -le 2.0)
    "**Perf:** **$(if ($pOk) { 'PASS' } else { 'BREACH' })** ($avgFps avg FPS | $lowFps 1% low | ${vfxMs}ms VFX spike | ${simMs}ms p95 sim | $($tel.drawCalls) draws)"
} else { '**Perf:** telemetry.json unavailable' }

$md = New-Object System.Collections.ArrayList
[void]$md.Add("# Lane A Zero-Exploration Workpack (After $roundTag)")
[void]$md.Add("Generated: $((Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')) | Worktree: ``$Worktree``")
[void]$md.Add("")
[void]$md.Add("## 1. Target & Delta Summary")
[void]$md.Add("- **Score:** **$($crit.overallScore)/100** vs **95/100** Gate 3 bar (gap: **+$(([math]::Max(0, 95 - [int]$crit.overallScore))) pts**) | Track A Defects: **$($trackADefsSorted.Count)**")
[void]$md.Add("- $perfLine")
[void]$md.Add("")
[void]$md.Add("| Shot | Score | Gap to 95 | Verdict |")
[void]$md.Add("|---|---:|---:|---|")
foreach ($s in $shotsSorted) {
    $gap = [math]::Max(0, 95 - [int]$s.score)
    [void]$md.Add("| ``$($s.image)`` | $($s.score) | +$gap | $(Trunc-Str ([string]$s.verdict) 90) |")
}
[void]$md.Add("")
[void]$md.Add("## 2. Top Weak Shots - Exact Track A Defects & Red-Pen BBoxes")
$shownDefs = 0
foreach ($ws in $weakShots) {
    $im = [string]$ws.image
    $wDefs = @($trackADefsSorted | Where-Object { $_.Image -eq $im })
    [void]$md.Add("### ``$im`` ($($ws.score)/100)")
    if ($wDefs.Count -eq 0) { [void]$md.Add("- No Track A defects logged on this shot (Track B owned).") }
    foreach ($d in $wDefs) {
        $bb = if ($d.Bbox.Count -eq 4) { "[$($d.Bbox -join ',')]" } else { '[n/a]' }
        [void]$md.Add("- **[$($d.Severity.ToUpperInvariant())]** ``bbox=$bb`` (``$($d.Lane)``): **$(Trunc-Str $d.Title 72)** - $(Trunc-Str $d.Detail 115) *Fix:* $(Trunc-Str $d.Fix 115)")
        $shownDefs++
    }
}
$extraMaj = @($trackADefsSorted | Where-Object { -not $weakImgSet.Contains($_.Image) -and $_.Rank -le 1 } | Select-Object -First 4)
if ($extraMaj.Count -gt 0) {
    [void]$md.Add("### Additional High-Impact Track A Defects (Other Shots)")
    foreach ($d in $extraMaj) {
        $bb = if ($d.Bbox.Count -eq 4) { "[$($d.Bbox -join ',')]" } else { '[n/a]' }
        [void]$md.Add("- ``$($d.Image)`` **[$($d.Severity.ToUpperInvariant())]** ``bbox=$bb``: **$(Trunc-Str $d.Title 72)** - *Fix:* $(Trunc-Str $d.Fix 115)")
        $shownDefs++
    }
}
[void]$md.Add("")
[void]$md.Add("## 3. Live Static Visual Invariants ($invCheckSummary)")
if ($invOk -and $invFailures.Count -eq 0) {
    [void]$md.Add("- **ALL CLEAN** (0 violations across shader float32 wrap, MultiMesh sRGB->Linear, and night OmniLight cap <= 6).")
} else {
    [void]$md.Add("- **$($invFailures.Count) violation(s) detected in ``$Worktree``** (fix before commit!):")
    foreach ($fl in @($invFailures | Select-Object -First 10)) { [void]$md.Add("  - ``$fl``") }
    if ($invFailures.Count -gt 10) { [void]$md.Add("  - *(+$($invFailures.Count - 10) additional violation(s); run Verify-GodotVisualInvariants.ps1 for full list)*") }
}
[void]$md.Add("")
[void]$md.Add("## 4. Exact Owner Files & Remaining <500L Line Budgets")
foreach ($ob in $ownerBudgets) {
    [void]$md.Add("- ``tools\godot-spike\$($ob.Rel)``: **$($ob.Lines)/500L** ($($ob.Free)L free)$($ob.Flag)")
}
[void]$md.Add("")
[void]$md.Add("## 5. Exact Copy-Paste Verification Commands")
[void]$md.Add("- **Build:** ``dotnet build tools/godot-spike/ZomberaGodotSpike.csproj -c Debug --no-restore -m -p:BuildInParallel=true --nologo --verbosity minimal``")
if ($invScript -ne '') {
    [void]$md.Add("- **Invariants:** ``powershell -NoProfile -ExecutionPolicy Bypass -File `"$invScript`" -Worktree $Worktree``")
}
if ($hasQaPlan) {
    [void]$md.Add("- **Fast Visual Check (/qa/plan available, ~5-8s):** ``powershell -NoProfile -ExecutionPolicy Bypass -File tools/godot-spike/scripts/Capture-GodotSingleShotFast.ps1 -Shots $weakIdsCsv -OutDir A:\Zombera\artifacts\godot-factory\claude\fast-check``")
} else {
    [void]$md.Add("- **Fast Visual Check (no /qa/plan in worktree - DO NOT call Capture-GodotSingleShotFast.ps1; ~25s):** ``powershell -NoProfile -ExecutionPolicy Bypass -File tools/godot-spike/scripts/Capture-GodotQaSuite.ps1 -NoBuild -Frames $FastVisualFrames -OutDir A:\Zombera\artifacts\godot-factory\claude\fast-check``")
}
[void]$md.Add("- **Final Pre-Commit Capture (run ONCE):** ``powershell -NoProfile -ExecutionPolicy Bypass -File tools/godot-spike/scripts/Capture-GodotQaSuite.ps1 -NoBuild -Frames 120 -OutDir A:\Zombera\artifacts\godot-factory\claude\round-next``")

if ($md.Count -gt 180) {
    $trimmed = @($md.ToArray()[0..178]) + @('*(truncated to 180-line workpack budget)*')
    $md = New-Object System.Collections.ArrayList; [void]$md.AddRange($trimmed)
}
$outDirP = Split-Path -Parent $OutPath
if ($outDirP -and -not (Test-Path -LiteralPath $outDirP)) { New-Item -ItemType Directory -Force -Path $outDirP | Out-Null }
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText($OutPath, ($md.ToArray() -join "`n") + "`n", $utf8NoBom)
$sw.Stop()

[ordered]@{
    ok = $true; roundTag = $roundTag; roundDir = $RoundDir; outPath = $OutPath
    lineCount = $md.Count; weakShots = @($weakShots | ForEach-Object { [string]$_.image })
    defectCount = $trackADefsSorted.Count; shownDefects = $shownDefs
    invariantFailures = $invFailures.Count; ownerFileCount = $ownerBudgets.Count
    worktreeHasHttpQaPlan = $hasQaPlan; elapsedMs = [int]$sw.ElapsedMilliseconds
} | ConvertTo-Json -Depth 4 -Compress
