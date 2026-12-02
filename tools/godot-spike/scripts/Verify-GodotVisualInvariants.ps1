<#
.SYNOPSIS
  Fast Pre-Commit Visual & Shader Invariants Gate (EXP-032 Upgrade #2).
  Static checks: (1) GDShader float32 world-coord noise/fbm/hash wrapping (mod/fract),
  (2) MultiMesh SetInstanceColor linear conversion (.SrgbToLinear()),
  (3) Night OmniLight active cap <= 6 in GodotForwardPlusDirector.Lights.cs.
  Optional runtime check (-LogPath): [SHOPFRONTS] placedSigns > 0 and 0 WARNING/ERROR lines.
  Windows PowerShell 5.1 compatible.
#>
[CmdletBinding()]
param(
    [string]$Worktree = '',
    [string]$LogPath = '',
    [int]$MaxNightOmniLights = 6,
    [switch]$FailOnViolation
)

$ErrorActionPreference = 'Stop'
$sw = [System.Diagnostics.Stopwatch]::StartNew()
$spike = if (-not [string]::IsNullOrWhiteSpace($Worktree)) {
    $cand = Join-Path $Worktree 'tools\godot-spike'
    if (Test-Path -LiteralPath $cand) { $cand } else { $Worktree }
} else { Split-Path -Parent $PSScriptRoot }
$checks = New-Object System.Collections.ArrayList; $failures = New-Object System.Collections.ArrayList

# 1. Static Shader Float32 Check: v_wpos / v_world_pos into fbm/noise/hash without mod()/fract()
$shaderDir = Join-Path $spike 'shaders'; $shaderViolations = New-Object System.Collections.ArrayList; $shaderCount = 0
if (Test-Path -LiteralPath $shaderDir) {
    foreach ($f in @(Get-ChildItem -LiteralPath $shaderDir -Filter '*.gdshader' -File | Sort-Object Name)) {
        $shaderCount++; $lines = [System.IO.File]::ReadAllLines($f.FullName)
        for ($i = 0; $i -lt $lines.Length; $i++) {
            $ln = $lines[$i]; if ($ln -match '^\s*//') { continue }
            $code = ($ln -replace '//.*$', '')
            if (($code -match '\b(fbm|noise\d*|hash\d*)\s*\([^;]*\b(v_wpos|v_world_pos)\b') -and ($code -notmatch '\b(mod|fract)\s*\([^;]*\b(v_wpos|v_world_pos)\b')) {
                $msg = "$($f.Name):$($i + 1): unwrapped world coord into noise/fbm/hash ($($code.Trim()))"
                [void]$shaderViolations.Add($msg); [void]$failures.Add("[SHADER_FLOAT32] $msg")
            }
        }
    }
}
[void]$checks.Add([ordered]@{ name = 'shader_float32_wrap'; ok = ($shaderViolations.Count -eq 0); filesScanned = $shaderCount; violations = @($shaderViolations.ToArray()) })

# 1b. Static Shader Processor Return Check (EXP-059a): return; inside vertex/fragment/light/sky/start/process is illegal in Godot 4
$procReturnViolations = New-Object System.Collections.ArrayList
if (Test-Path -LiteralPath $shaderDir) {
    foreach ($f in @(Get-ChildItem -LiteralPath $shaderDir -Filter '*.gdshader' -File | Sort-Object Name)) {
        $lines = [System.IO.File]::ReadAllLines($f.FullName)
        $inBlockComment = $false; $inProc = $false; $awaitOpen = $false; $procName = ''; $depth = 0
        for ($i = 0; $i -lt $lines.Length; $i++) {
            $ln = $lines[$i]; $clean = ''; $pos = 0
            while ($pos -lt $ln.Length) {
                if ($inBlockComment) {
                    $endIdx = $ln.IndexOf('*/', $pos); if ($endIdx -lt 0) { $pos = $ln.Length; break }
                    $inBlockComment = $false; $pos = $endIdx + 2
                } else {
                    $blkIdx = $ln.IndexOf('/*', $pos); $slIdx = $ln.IndexOf('//', $pos)
                    if ($slIdx -ge 0 -and ($blkIdx -lt 0 -or $slIdx -lt $blkIdx)) { $clean += $ln.Substring($pos, $slIdx - $pos); break }
                    elseif ($blkIdx -ge 0) { $clean += $ln.Substring($pos, $blkIdx - $pos); $inBlockComment = $true; $pos = $blkIdx + 2 }
                    else { $clean += $ln.Substring($pos); break }
                }
            }
            if ([string]::IsNullOrWhiteSpace($clean)) { continue }
            $scan = $clean
            if (-not $inProc -and -not $awaitOpen) {
                $pm = [regex]::Match($clean, '\bvoid\s+(vertex|fragment|light|sky|start|process)\s*\(\s*\)')
                if ($pm.Success) { $procName = $pm.Groups[1].Value; $awaitOpen = $true; $depth = 0; $scan = $clean.Substring($pm.Index + $pm.Length) } else { continue }
            }
            $wasInProc = $inProc; $bodyText = ''
            for ($ci = 0; $ci -lt $scan.Length; $ci++) {
                $ch = $scan[$ci]
                if ($ch -eq '{') { if ($awaitOpen) { $awaitOpen = $false; $inProc = $true }; $depth++ }
                elseif ($ch -eq '}') { if ($inProc) { $depth--; if ($depth -le 0) { $inProc = $false; $depth = 0 } } }
                elseif ($inProc) { $bodyText += $ch }
            }
            if (($wasInProc -or $inProc -or $bodyText.Length -gt 0) -and ($bodyText -match '\breturn(?:\s+[^;]*)?\s*;')) {
                $msg = "$($f.Name):$($i + 1): illegal return inside void ${procName}() processor ($($clean.Trim()))"
                [void]$procReturnViolations.Add($msg); [void]$failures.Add("[SHADER_NO_RETURN_IN_PROCESSOR] $msg")
            }
        }
    }
}
[void]$checks.Add([ordered]@{ name = 'shader_no_return_in_processor'; ok = ($procReturnViolations.Count -eq 0); filesScanned = $shaderCount; violations = @($procReturnViolations.ToArray()) })

# 2. Static MultiMesh sRGB Check: SetInstanceColor() must use .SrgbToLinear() (unless // linear or constant white/black)
$scriptsDir = Join-Path $spike 'scripts'; $srgbViolations = New-Object System.Collections.ArrayList; $csCount = 0; $setColorCalls = 0
if (Test-Path -LiteralPath $scriptsDir) {
    foreach ($f in @(Get-ChildItem -LiteralPath $scriptsDir -Recurse -Filter '*.cs' -File | Sort-Object FullName)) {
        $csCount++; $lines = [System.IO.File]::ReadAllLines($f.FullName)
        for ($i = 0; $i -lt $lines.Length; $i++) {
            $ln = $lines[$i]; if ($ln -notmatch 'SetInstanceColor\s*\(' -or $ln -match '^\s*//') { continue }
            $setColorCalls++; $prev = if ($i -gt 0) { $lines[$i - 1] } else { '' }
            $isLinearOk = ($ln -match '\.SrgbToLinear\s*\(') -or ($ln -match '//.*\blinear\b') -or ($prev -match '//.*\blinear\b') -or ($ln -match 'SetInstanceColor\s*\([^,]+,\s*(Colors\.(White|Black)|linear[A-Za-z0-9_]*)\s*\)')
            if (-not $isLinearOk) {
                $rel = $f.FullName.Substring($spike.Length).TrimStart('\'); $msg = "${rel}:$($i + 1): SetInstanceColor without .SrgbToLinear()"
                [void]$srgbViolations.Add($msg); [void]$failures.Add("[MULTIMESH_SRGB] $msg")
            }
        }
    }
}
[void]$checks.Add([ordered]@{ name = 'multimesh_srgb_linear'; ok = ($srgbViolations.Count -eq 0); filesScanned = $csCount; callsChecked = $setColorCalls; violations = @($srgbViolations.ToArray()) })

# 3. Static Night OmniLight Cap Check (GodotForwardPlusDirector.Lights.cs <= MaxNightOmniLights)
$lightsFile = Join-Path $spike 'scripts\Rendering\GodotForwardPlusDirector.Lights.cs'
if (Test-Path -LiteralPath $lightsFile) {
    $lt = [System.IO.File]::ReadAllText($lightsFile)
    $lampCap = 0
    $mLamp = [regex]::Match($lt, 'Math\.Min\s*\(\s*NearestLamps\([^)]*\)\s*,\s*(\d+)\s*\)')
    if ($mLamp.Success) { $lampCap = [int]$mLamp.Groups[1].Value }
    else {
        $mPool = [regex]::Match($lt, 'LampPoolSize\s*=\s*(\d+)')
        if ($mPool.Success) { $lampCap = [int]$mPool.Groups[1].Value }
    }
    $spillCap = 0
    $mSpill = [regex]::Match($lt, 'SpillPoolSize\s*=\s*(\d+)')
    if ($mSpill.Success) { $spillCap = [int]$mSpill.Groups[1].Value }
    $extraOmnis = ([regex]::Matches($lt, '(_rearPool|_frontPool)\s*=\s*new\s+OmniLight3D')).Count
    $activeCap = $lampCap + $spillCap + $extraOmnis
    $capOk = ($activeCap -gt 0 -and $activeCap -le $MaxNightOmniLights)
    if (-not $capOk) {
        [void]$failures.Add("[NIGHT_LIGHT_BUDGET] Active night OmniLight cap=$activeCap exceeds limit $MaxNightOmniLights (lamps=$lampCap spill=$spillCap extra=$extraOmnis)")
    }
    [void]$checks.Add([ordered]@{
        name = 'night_light_budget'; ok = $capOk; present = $true
        activeOmniCap = $activeCap; limit = $MaxNightOmniLights
        breakdown = [ordered]@{ lamps = $lampCap; spill = $spillCap; extra = $extraOmnis }
    })
} else {
    [void]$checks.Add([ordered]@{ name = 'night_light_budget'; ok = $true; present = $false; note = 'GodotForwardPlusDirector.Lights.cs not on this branch' })
}

# 3b. Static SignAtlas Array Bounds & Glyph Coverage Check (EXP-048: prevents IndexOutOfRangeException on SignWordBg[k])
$signAtlasFile = Join-Path $spike 'scripts\World\GodotStreetscapeDresser.SignAtlas.cs'
if (Test-Path -LiteralPath $signAtlasFile -PathType Leaf) {
    $saTxt = [System.IO.File]::ReadAllText($signAtlasFile)
    $words = @()
    $mWords = [regex]::Match($saTxt, '(?s)SignWords\s*=\s*\{(.*?)\};')
    if ($mWords.Success) {
        $words = @([regex]::Matches($mWords.Groups[1].Value, '"([^"]+)"') | ForEach-Object { $_.Groups[1].Value })
    }
    $bgCount = 0
    $mBg = [regex]::Match($saTxt, '(?s)SignWordBg\s*=\s*\{(.*?)\};')
    if ($mBg.Success) {
        $bgCount = ([regex]::Matches($mBg.Groups[1].Value, 'new(?:\s+Color)?\s*\(')).Count
    }
    $bgModuloGuarded = ($saTxt -match 'SignWordBg\s*\[[^\]]*%')
    $boundsOk = ($words.Count -eq 0) -or ($bgCount -ge $words.Count) -or $bgModuloGuarded
    $saIssues = New-Object System.Collections.ArrayList
    if (-not $boundsOk) {
        $msg = "SignWords has $($words.Count) entries but SignWordBg only has $bgCount without modulo guard (IndexOutOfRangeException on k=$bgCount)"
        [void]$saIssues.Add($msg)
        [void]$failures.Add("[SIGN_ATLAS_BOUNDS] $msg")
    }
    $missingGlyphs = New-Object System.Collections.ArrayList
    $mGlyph = [regex]::Match($saTxt, '(?s)Glyphs\s*=\s*new[^{]*\{(.*?)\};')
    if ($mGlyph.Success -and $words.Count -gt 0) {
        $glyphSet = New-Object 'System.Collections.Generic.HashSet[char]'
        foreach ($gm in [regex]::Matches($mGlyph.Groups[1].Value, "\['([A-Z0-9])'\]")) {
            [void]$glyphSet.Add([char]$gm.Groups[1].Value[0])
        }
        $seenMissing = New-Object 'System.Collections.Generic.HashSet[char]'
        foreach ($w in $words) {
            foreach ($ch in $w.ToUpperInvariant().ToCharArray()) {
                if ($ch -ge 'A' -and $ch -le 'Z' -and -not $glyphSet.Contains($ch) -and $seenMissing.Add($ch)) {
                    [void]$missingGlyphs.Add([string]$ch)
                }
            }
        }
        if ($missingGlyphs.Count -gt 0) {
            $gMsg = "SignWords require missing glyph(s) in SignAtlas.Glyphs: $($missingGlyphs -join ', ')"
            [void]$saIssues.Add($gMsg)
            [void]$failures.Add("[SIGN_ATLAS_GLYPHS] $gMsg")
        }
    }
    [void]$checks.Add([ordered]@{
        name = 'sign_atlas_bounds'; ok = ($saIssues.Count -eq 0); present = $true
        signWordsCount = $words.Count; signWordBgCount = $bgCount; moduloGuarded = $bgModuloGuarded
        missingGlyphs = @($missingGlyphs.ToArray()); violations = @($saIssues.ToArray())
    })
} else {
    [void]$checks.Add([ordered]@{ name = 'sign_atlas_bounds'; ok = $true; present = $false; note = 'GodotStreetscapeDresser.SignAtlas.cs not on this branch' })
}

# 3c. Static Per-Shot Stream Telemetry Wiring Check (EXP-057)
$qaTuneInv = Join-Path $scriptsDir 'Ensure-Gate3QaTuning.ps1'
$critHelpInv = Join-Path $scriptsDir 'GodotCriticHelpers.ps1'
$critParInv = Join-Path $scriptsDir 'Run-CodexGodotCriticParallel.ps1'
if ((Test-Path -LiteralPath $qaTuneInv -PathType Leaf) -and (Test-Path -LiteralPath $critHelpInv -PathType Leaf) -and (Test-Path -LiteralPath $critParInv -PathType Leaf)) {
    $qtT = [System.IO.File]::ReadAllText($qaTuneInv)
    $chT = [System.IO.File]::ReadAllText($critHelpInv)
    $cpT = [System.IO.File]::ReadAllText($critParInv)
    $pstOk = ($qtT -match 'WriteShotTelemetrySidecar') -and ($qtT -match '\.telemetry\.json') -and ($chT -match 'Load-ShotTelemetrySidecar') -and ($cpT -match 'Build-WorkerTelemetry\s+\$telObj\s+\$shotFiles\s+\$roundDirPath')
    if (-not $pstOk) { [void]$failures.Add('[PER_SHOT_TELEMETRY] Missing EXP-057 per-shot .telemetry.json writer/consumer wiring') }
    [void]$checks.Add([ordered]@{ name = 'per_shot_stream_telemetry'; ok = $pstOk; present = $true })
    $bimOk = ($qtT -match 'QA_VFX_BIMODAL_GUARD') -and ($qtT -match 'cleanP99\s*>\s*cleanMed\s*\*\s*1\.5') -and ($qtT -match 'busyP99\s*-\s*cleanP99')
    if (-not $bimOk) { [void]$failures.Add('[BIMODAL_VFX_GUARD] Missing EXP-058 bimodal AMD clock oscillation guard in Ensure-Gate3QaTuning.ps1') }
    [void]$checks.Add([ordered]@{ name = 'bimodal_vfx_spike_guard'; ok = $bimOk; present = $true })
    $cutOk = ($qtT -match 'SetBuildingRoofCutaway\(-1,\s*int\.MaxValue\)')
    $runnerInv = Join-Path $scriptsDir 'Qa\GodotBenchmarkRunner.cs'
    if (Test-Path -LiteralPath $runnerInv -PathType Leaf) {
        $rnT = [System.IO.File]::ReadAllText($runnerInv)
        $cutOk = ($rnT -match 'SetBuildingRoofCutaway\(-1,\s*int\.MaxValue\)') -or $cutOk
    }
    if (-not $cutOk) { [void]$failures.Add('[CUTAWAY_RESTORE_GUARD] Missing non-cutaway SetBuildingRoofCutaway(-1, int.MaxValue) reset guard') }
    [void]$checks.Add([ordered]@{ name = 'cutaway_restore_guard'; ok = $cutOk; present = $true })
    $terFastInv = Join-Path $scriptsDir 'Ensure-Gate3TerrainFast.ps1'
    if (Test-Path -LiteralPath $terFastInv -PathType Leaf) {
        $tfT = [System.IO.File]::ReadAllText($terFastInv)
        $khOk = ($tfT -match 'ComputeKitSourceContentHash') -and ($tfT -match 'ProjectSettings\.GlobalizePath') -and ($tfT -match 'GodotKitBuildingStreamer\.RoofDetails\.cs')
        if (-not $khOk) { [void]$failures.Add('[KIT_CACHE_CONTENT_HASH] Missing EXP-060 active-worktree SHA256 kit source hash in Ensure-Gate3TerrainFast.ps1') }
        [void]$checks.Add([ordered]@{ name = 'kit_cache_content_hash'; ok = $khOk; present = $true })
    }
    $wuOk = ($qtT -match 'FirstShotWarmupFrames') -and ($qtT -match 'FirstShotMinWarmupSec') -and ($qtT -match 'MeasureTrimLeadFrames') -and ($qtT -match 'QA_GPU_WARMUP')
    if (-not $wuOk) { [void]$failures.Add('[GPU_CLOCK_WARMUP] Missing EXP-061 cold-GPU shot-0 warm-up + lead-frame trim in Ensure-Gate3QaTuning.ps1') }
    [void]$checks.Add([ordered]@{ name = 'gpu_clock_warmup_guard'; ok = $wuOk; present = $true })
    $stCacheInv = Join-Path $scriptsDir 'Ensure-Gate3StreetCache.ps1'
    if (Test-Path -LiteralPath $stCacheInv -PathType Leaf) {
        $scT = [System.IO.File]::ReadAllText($stCacheInv)
        $swOk = ($scT -match 'GodotStreetscapeDresser\*\.cs') -and ($scT -match 'Directory\.GetFiles') -and ($scT -match 'ProjectSettings\.GlobalizePath') -and ($scT -match 'CombineWildcardStreetFingerprint') -and ($qtT -match 'SetCutawaySuppressed')
        if (-not $swOk) { [void]$failures.Add('[STREET_CACHE_WILDCARD_HASH] Missing EXP-062 wildcard streetscape SHA256 hash or EXP-063 SetCutawaySuppressed wiring') }
        [void]$checks.Add([ordered]@{ name = 'street_cache_wildcard_hash'; ok = $swOk; present = $true })
        $ssOk = ($scT -match 'ZSTR1-SCOPED-v3') -and ($scT -match 'IsExcludedFromStreetCache') -and ($scT -match 'ResidentialPodiumGrader\.cs') -and ($scT -match 'BuildingKitAssigner\.cs') -and ($scT -match 'BuildingKitMatcher\.cs') -and ($scT -match 'scopedStreetHashPatched')
        if (-not $ssOk) { [void]$failures.Add('[STREET_CACHE_SCOPED_HASH] Missing EXP-073 scoped streetscape SHA256 hash or exclusion guard in Ensure-Gate3StreetCache.ps1') }
        [void]$checks.Add([ordered]@{ name = 'street_cache_scoped_hash_guard'; ok = $ssOk; present = $true })
        $sfFile = Join-Path $scriptsDir 'WorldCache\GodotStreetscapeFastCache.cs'
        $sfTxt = if (Test-Path -LiteralPath $sfFile -PathType Leaf) { [System.IO.File]::ReadAllText($sfFile) } else { '' }
        $sfOk = ($scT -match 'GodotStreetscapeFastCache\.BuildOrRestoreFields') -and ($scT -match 'LoadAllFast') -and ($scT -match 'SnapOrphanSwitchbackPolesFast') -and ($scT -match '\[STREET_PROFILE\]') -and ($scT -match 'streetFastMissPatched') -and ($sfTxt -match 'ZSF1') -and ($sfTxt -match 'ZPL1') -and ($sfTxt -match 'RasterRoadsParallel')
        if (-not $sfOk) { [void]$failures.Add('[STREET_FAST_MISS_CACHE] Missing EXP-075 GodotStreetscapeFastCache ZSF1/ZPL1/powerlines fast-miss or [STREET_PROFILE] wiring') }
        [void]$checks.Add([ordered]@{ name = 'street_fast_miss_cache_guard'; ok = $sfOk; present = $true })
        $svOk = ($scT -match 'AddWildVegetationFast') -and ($scT -match 'AddFencesFast') -and ($scT -match 'Parallel\.ForEach\(_cells\.Values') -and ($scT -match 'streetParallelVegFencePatched')
        if (-not $svOk) { [void]$failures.Add('[STREET_PARALLEL_VEG_FENCE] Missing EXP-076 parallel wild veg/fences/cell-sort wiring in Ensure-Gate3StreetCache.ps1') }
        [void]$checks.Add([ordered]@{ name = 'street_parallel_veg_fence_guard'; ok = $svOk; present = $true })
        $shFile = Join-Path $scriptsDir 'WorldCache\GodotShopfrontFastCache.cs'
        $shTxt = if (Test-Path -LiteralPath $shFile -PathType Leaf) { [System.IO.File]::ReadAllText($shFile) } else { '' }
        $shOk = ($scT -match 'RenderShopfrontsFast') -and ($scT -match 'RenderUrbanRoadEdgeDetailsFast') -and ($scT -match 'GodotShopfrontFastCache\.TryRestore') -and ($scT -match 'shopfrontFastCachePatched') -and ($shTxt -match 'ShopfrontRoadSegGrid') -and ($shTxt -match 'ZSHP1') -and ($shTxt -match 'PackBuffer')
        if (-not $shOk) { [void]$failures.Add('[SHOPFRONT_FAST_CACHE] Missing EXP-077 ShopfrontRoadSegGrid / parallel MultiMesh.Buffer / ZSHP1 cache wiring') }
        [void]$checks.Add([ordered]@{ name = 'shopfront_fast_cache_guard'; ok = $shOk; present = $true })
        $rpOk = ($scT -match 'isRuralOuterRoad') -and ($scT -match 'Get-MethodBodySha16') -and ($scT -match 'roadStepBodyDrift') -and ($scT -match 'wildTreeBodyDrift') -and ($scT -match '"RoadEdgeFogLines"') -and ($scT -match '"RoadCurbsAndGutters"') -and ($scT -match '"ShopSidewalk"') -and ($shTxt -match 'ShadowCastingSetting\.Off') -and ($shTxt -notmatch 'ShadowCastingSetting\.On')
        if (-not $rpOk) { [void]$failures.Add('[STREET_FAST_ROAD_PARITY] Missing Guard #52 isRuralOuterRoad parity / SHA256 body-hash drift guard or CastShadow=Off on RoadEdgeFogLines/RoadCurbsAndGutters/ShopSidewalk') }
        [void]$checks.Add([ordered]@{ name = 'street_fast_road_parity_guard'; ok = $rpOk; present = $true })
    } else {
        foreach ($sn in @('street_cache_wildcard_hash','street_cache_scoped_hash_guard','street_fast_miss_cache_guard','street_parallel_veg_fence_guard','shopfront_fast_cache_guard','street_fast_road_parity_guard')) {
            [void]$checks.Add([ordered]@{ name = $sn; ok = $true; present = $false; note = 'Ensure-Gate3StreetCache.ps1 not on this branch' })
        }
    }
    $rwOk = ($qtT -match 'TryStartThrottleRewarmup') -and ($qtT -match 'QA_GPU_REWARMUP') -and ($qtT -match 'ThrottleRewarmupFrames\s*=\s*45') -and ($qtT -match '_throttleRetryUsedForShot') -and ($qtT -match 'perShotThrottleRewarmupPatched')
    if (-not $rwOk) { [void]$failures.Add('[PER_SHOT_THROTTLE_REWARMUP] Missing EXP-064 per-shot transient GPU throttle re-warmup guard in Ensure-Gate3QaTuning.ps1') }
    [void]$checks.Add([ordered]@{ name = 'per_shot_throttle_rewarmup_guard'; ok = $rwOk; present = $true })
    $hbOk = ($qtT -match '_hostBimodalContentionDetected') -and ($qtT -match 'QA_HOST_BIMODAL_FASTPATH') -and ($qtT -match 'unthrottledGpuP50Ms') -and ($qtT -match 'unthrottledAvgFps') -and ($qtT -match 'hostBimodalFastPathPatched')
    if (-not $hbOk) { [void]$failures.Add('[HOST_BIMODAL_FASTPATH] Missing EXP-065 bimodal host-contention fast-path or unthrottledGpuP50Ms telemetry in Ensure-Gate3QaTuning.ps1') }
    [void]$checks.Add([ordered]@{ name = 'host_bimodal_fastpath_guard'; ok = $hbOk; present = $true })
    $bhInv = Join-Path $scriptsDir 'GodotBottleneckHelpers.ps1'
    $mgInv = Join-Path $scriptsDir 'Invoke-GodotGate3MergeAndRun.ps1'
    if ((Test-Path -LiteralPath $bhInv -PathType Leaf) -and (Test-Path -LiteralPath $mgInv -PathType Leaf)) {
        $bhT = [System.IO.File]::ReadAllText($bhInv); $mgT = [System.IO.File]::ReadAllText($mgInv)
        $uaOk = ($bhT -match 'Resolve-Gate3EffectivePerfAudit') -and ($bhT -match 'host_bimodal_stremio_unthrottled_pass') -and ($mgT -match 'Resolve-Gate3EffectivePerfAudit') -and ($mgT -match 'gate3-status\.json')
        if (-not $uaOk) { [void]$failures.Add('[UNTHROTTLED_PERF_AUDIT] Missing EXP-066 unthrottled perf audit gate wiring in GodotBottleneckHelpers.ps1 / Invoke-GodotGate3MergeAndRun.ps1') }
        [void]$checks.Add([ordered]@{ name = 'unthrottled_perf_audit_guard'; ok = $uaOk; present = $true })
    } else {
        [void]$checks.Add([ordered]@{ name = 'unthrottled_perf_audit_guard'; ok = $true; present = $false; note = 'Gate 3 merge/helper scripts not on this branch' })
    }
    $bsOk = ($qtT -match 'BimodalFastSettleFrames\s*=\s*(14|22)') -and ($qtT -match '_hostBimodalContentionDetected\s*&&\s*_shotIndex\s*>\s*0') -and ($qtT -match 'bimodalSettleFastCapPatched')
    if (-not $bsOk) { [void]$failures.Add('[BIMODAL_SETTLE_FAST_CAP] Missing EXP-067/069 BimodalFastSettleFrames fast settle cap in Ensure-Gate3QaTuning.ps1') }
    [void]$checks.Add([ordered]@{ name = 'bimodal_settle_fast_cap_guard'; ok = $bsOk; present = $true })
    $stOk = ($cpT -match 'StreamLaunchStaggerMs\s*=\s*400') -and ($cpT -match 'MinStreamingWorkers\s*=\s*6') -and ($cpT -match '\$effectiveLaunchStaggerMs') -and ($qtT -match 'streamTimingsWeighted') -and ($qtT -match 'defectWeightByShot')
    if (-not $stOk) { [void]$failures.Add('[STREAM_CRITIC_TAIL_OPT] Missing EXP-068 6w/400ms streaming critic tail optimization or weighted shot ordering') }
    [void]$checks.Add([ordered]@{ name = 'stream_critic_tail_opt_guard'; ok = $stOk; present = $true })
    $vcOk = ($qtT -match 'ClusterPercentile') -and ($qtT -match '15\.5') -and ($qtT -match 'vfxClusterMatchedPatched')
    if (-not $vcOk) { [void]$failures.Add('[VFX_CLUSTER_MATCHED_BIMODAL] Missing EXP-070 cluster-matched bimodal VFX spike filter in Ensure-Gate3QaTuning.ps1') }
    [void]$checks.Add([ordered]@{ name = 'vfx_cluster_matched_bimodal_guard'; ok = $vcOk; present = $true })
    $rcInv = Join-Path $scriptsDir 'Ensure-Gate3RoadCache.ps1'
    if (Test-Path -LiteralPath $rcInv -PathType Leaf) {
        $rcT = [System.IO.File]::ReadAllText($rcInv)
        $kmOk = ($rcT -match 'WarmKitExteriorDiskCache') -and ($rcT -match 'SaveKitExteriorDiskCache') -and ($rcT -match 'kit-mesh-res') -and ($rcT -match 'GodotKitLibrary\.cs') -and ($rcT -match 'ResourceLoader\.Load<ArrayMesh>') -and ($rcT -match 'ResourceSaver\.Save')
        if (-not $kmOk) { [void]$failures.Add('[KIT_MESH_RES_CACHE] Missing EXP-071 GodotKitLibrary exterior .res binary disk cache in Ensure-Gate3RoadCache.ps1') }
        [void]$checks.Add([ordered]@{ name = 'kit_mesh_res_disk_cache_guard'; ok = $kmOk; present = $true })
        $rgOk = ($rcT -match 'ComputeRoadGeomOnlyFingerprint') -and ($rcT -match 'ZRD1-GEOM-v3') -and ($rcT -match 'RoadHairpinFilletPass\*\.cs') -and ($rcT -match 'GodotWorldSceneData\.cs') -and ($rcT -match 'RoadMeshStreamBuilder\*\.cs') -and ($rcT -match 'roadGeomFingerprintPatched')
        if (-not $rgOk) { [void]$failures.Add('[ROAD_CACHE_GEOM_FINGERPRINT] Missing EXP-072 geometry-only road cache SHA256 fingerprint in Ensure-Gate3RoadCache.ps1') }
        [void]$checks.Add([ordered]@{ name = 'road_cache_geom_fingerprint_guard'; ok = $rgOk; present = $true })
        $hpCacheFile = Join-Path $scriptsDir 'WorldCache\GodotRoadHairpinDiskCache.cs'
        $hpCacheTxt = if (Test-Path -LiteralPath $hpCacheFile -PathType Leaf) { [System.IO.File]::ReadAllText($hpCacheFile) } else { '' }
        $hpOk = ($rcT -match 'GodotRoadHairpinDiskCache\.ConditionOrRestore') -and ($rcT -match '\[ROAD_PROFILE\]') -and ($rcT -match 'roadHairpinCachePatched') -and ($hpCacheTxt -match 'ZHP1') -and ($hpCacheTxt -match 'RunFastBridgeHairpins') -and ($hpCacheTxt -match 'RoadHairpinFilletPass\*\.cs')
        if (-not $hpOk) { [void]$failures.Add('[ROAD_HAIRPIN_DISK_CACHE] Missing EXP-074 GodotRoadHairpinDiskCache O(N) + ZHP1 disk cache or [ROAD_PROFILE] wiring') }
        [void]$checks.Add([ordered]@{ name = 'road_hairpin_disk_cache_guard'; ok = $hpOk; present = $true })
    } else {
        [void]$checks.Add([ordered]@{ name = 'kit_mesh_res_disk_cache_guard'; ok = $true; present = $false; note = 'Ensure-Gate3RoadCache.ps1 not on this branch' })
        [void]$checks.Add([ordered]@{ name = 'road_cache_geom_fingerprint_guard'; ok = $true; present = $false; note = 'Ensure-Gate3RoadCache.ps1 not on this branch' })
        [void]$checks.Add([ordered]@{ name = 'road_hairpin_disk_cache_guard'; ok = $true; present = $false; note = 'Ensure-Gate3RoadCache.ps1 not on this branch' })
    }
    $ciQaOk = ($qtT -match 'cutawaySettleReassertPatched') -and ($qtT -match '_phaseFrame == 1 && _shotIndex < _shots\.Length && _shots\[_shotIndex\]\.CutawayBuilding >= 0') -and ($qtT -match 'phase == Phase\.Measure\) \{ _inThrottleRewarmup = false; if \(_shotIndex < _shots\.Length && _shots\[_shotIndex\]\.CutawayBuilding >= 0\)')
    $cutCsPath = Join-Path $scriptsDir 'World\GodotKitBuildingStreamer.Cutaway.cs'
    $entCsPath = Join-Path $scriptsDir 'Enterable\GodotEnterableBuildingSystem.cs'
    $ciCutPresent = (Test-Path -LiteralPath $cutCsPath -PathType Leaf)
    $ciCutOk = $true; $ciEntOk = $true
    if ($ciCutPresent) {
        $cutCsTxt = [System.IO.File]::ReadAllText($cutCsPath)
        $ciCutOk = ($cutCsTxt -match 'maxVisibleFloor\s*<\s*0') -and ($cutCsTxt -match '_cutIndex')
        if (-not $ciCutOk) { [void]$failures.Add('[CUTAWAY_ISOLATION_GUARD] GodotKitBuildingStreamer.Cutaway.cs must treat maxVisibleFloor < 0 as restore and scope _cutIndex') }
        if (Test-Path -LiteralPath $entCsPath -PathType Leaf) {
            $entCsTxt = [System.IO.File]::ReadAllText($entCsPath)
            $ciEntOk = ($entCsTxt -notmatch 'SetBuildingRoofCutaway\([^\r\n]*active\s*\?\s*0\s*:\s*-1\)')
            if (-not $ciEntOk) { [void]$failures.Add('[CUTAWAY_ISOLATION_GUARD] GodotEnterableBuildingSystem.SetProxyRoofCutaway must not pass -1 when closing roof cutaway') }
        }
    }
    if (-not $ciQaOk) { [void]$failures.Add('[CUTAWAY_ISOLATION_GUARD] Missing Guard #48 cutaway settle/measure re-assert in Ensure-Gate3QaTuning.ps1') }
    [void]$checks.Add([ordered]@{ name = 'cutaway_isolation_guard'; ok = ($ciQaOk -and $ciCutOk -and $ciEntOk); present = $true; cutawayCsPresent = $ciCutPresent })
    $tpOk = ($qtT -match '\$phaseRank\b') -and ($qtT -match "'03-commercial-carpark'\s*=\s*0") -and ($qtT -match "'01-day-overview'\s*=\s*1") -and ($qtT -match "'08-night-horde-260'\s*=\s*3") -and ($qtT -match "'05-combat-action'\s*=\s*4") -and ($qtT -match 'FlushTeleportStreaming') -and ($qtT -match 'QA_TELEPORT_FLUSH') -and ($qtT -match '400f\s*\*\s*400f') -and ($qtT -match 'UpdateStreaming\(focus,\s*0f\)') -and ($qtT -match 'shotTeleportDcIsolationPatched')
    if (-not $tpOk) { [void]$failures.Add('[SHOT_TELEPORT_DC_ISOLATION] Missing Guard #53 spatial 03->01 shot transition / close-range post-08 phase clustering or >400m ApplyShot UpdateStreaming flush in Ensure-Gate3QaTuning.ps1') }
    [void]$checks.Add([ordered]@{ name = 'shot_teleport_dc_isolation_guard'; ok = $tpOk; present = $true })
} else {
    foreach ($lnName in @('per_shot_stream_telemetry','bimodal_vfx_spike_guard','cutaway_restore_guard','kit_cache_content_hash','gpu_clock_warmup_guard','street_cache_wildcard_hash','per_shot_throttle_rewarmup_guard','host_bimodal_fastpath_guard','unthrottled_perf_audit_guard','bimodal_settle_fast_cap_guard','stream_critic_tail_opt_guard','vfx_cluster_matched_bimodal_guard','kit_mesh_res_disk_cache_guard','road_cache_geom_fingerprint_guard','street_cache_scoped_hash_guard','street_fast_miss_cache_guard','street_parallel_veg_fence_guard','shopfront_fast_cache_guard','street_fast_road_parity_guard','road_hairpin_disk_cache_guard','cutaway_isolation_guard','shot_teleport_dc_isolation_guard')) {
        [void]$checks.Add([ordered]@{ name = $lnName; ok = $true; present = $false; note = 'Lane D critic scripts not on this branch' })
    }
}

# 3e. Guard #49: MultiMesh vertex-color preservation in apron_wet.gdshader (prevents R41 snow-white RoadCurbsAndGutters regression)
$apronShaderPath = Join-Path $shaderDir 'apron_wet.gdshader'
if (Test-Path -LiteralPath $apronShaderPath -PathType Leaf) {
    $apRaw = [System.IO.File]::ReadAllText($apronShaderPath)
    $mFrag = [regex]::Match($apRaw, '(?s)void\s+fragment\s*\(\s*\)\s*\{.*')
    $fragCode = if ($mFrag.Success) { [regex]::Replace($mFrag.Value, '//[^\r\n]*', '') } else { '' }
    $hasColorRgb = ($fragCode -match '\bCOLOR\.rgb\b')
    $hasSkyReflEmit = ($fragCode -match '\b(EMISSION|emit)\s*=\s*skyRefl\b')
    $apronOk = $hasColorRgb -and (-not $hasSkyReflEmit)
    if (-not $apronOk) { [void]$failures.Add("[SHADER_MULTIMESH_VERTEX_COLOR] apron_wet.gdshader fragment() must read COLOR.rgb (hasColorRgb=$hasColorRgb) and avoid hardcoded skyRefl EMISSION glow (hasSkyReflEmit=$hasSkyReflEmit)") }
    [void]$checks.Add([ordered]@{ name = 'shader_multimesh_vertex_color_guard'; ok = $apronOk; present = $true; hasColorRgb = $hasColorRgb; hasSkyReflEmit = $hasSkyReflEmit })
} else {
    [void]$checks.Add([ordered]@{ name = 'shader_multimesh_vertex_color_guard'; ok = $true; present = $false; note = 'apron_wet.gdshader not on this branch' })
}

# 3f. MILESTONE Guard #50: GDShader vec3-helper argument arity/type & balanced ()/{} guard (prevents R42a hash31(vec2) compile errors)
$arityViolations = New-Object System.Collections.ArrayList
$arityFiles = 0
if (Test-Path -LiteralPath $shaderDir) {
    foreach ($sf in @(Get-ChildItem -LiteralPath $shaderDir -Filter '*.gdshader' -File | Sort-Object Name)) {
        $arityFiles++
        $code = [regex]::Replace([regex]::Replace([System.IO.File]::ReadAllText($sf.FullName), '/\*[\s\S]*?\*/', ''), '//[^\r\n]*', '')
        $pDepth = 0; $bDepth = 0; $balBad = $false
        for ($ci = 0; $ci -lt $code.Length; $ci++) {
            $ch = $code[$ci]
            if ($ch -eq '(') { $pDepth++ } elseif ($ch -eq ')') { $pDepth--; if ($pDepth -lt 0) { $balBad = $true; break } }
            elseif ($ch -eq '{') { $bDepth++ } elseif ($ch -eq '}') { $bDepth--; if ($bDepth -lt 0) { $balBad = $true; break } }
        }
        if ($balBad -or $pDepth -ne 0 -or $bDepth -ne 0) {
            [void]$arityViolations.Add("$($sf.Name): unbalanced delimiters (paren=$pDepth brace=$bDepth)")
            [void]$failures.Add("[SHADER_FUNC_ARITY] $($sf.Name): unbalanced parentheses/braces (paren=$pDepth brace=$bDepth)")
        }
        $vec3Fns = [regex]::Matches($code, '(?m)^\s*(?:float|int|vec2|vec3|vec4)\s+(\w+)\s*\(\s*vec3\s+\w+') | ForEach-Object { $_.Groups[1].Value } | Select-Object -Unique
        foreach ($fn in $vec3Fns) {
            foreach ($cm in [regex]::Matches($code, "\b$([regex]::Escape($fn))\s*\(")) {
                $pre = $code.Substring([Math]::Max(0, $cm.Index - 20), [Math]::Min(20, $cm.Index))
                if ($pre -match '(?:float|int|vec2|vec3|vec4)\s+$') { continue }
                $pos = $cm.Index + $cm.Length; $d = 1; $aStart = $pos; $aEnd = $pos
                while ($pos -lt $code.Length -and $d -gt 0) {
                    $c2 = $code[$pos]
                    if ($c2 -eq '(') { $d++ } elseif ($c2 -eq ')') { $d--; if ($d -eq 0) { $aEnd = $pos; break } }
                    elseif ($c2 -eq ',' -and $d -eq 1) { $aEnd = $pos; break }
                    $pos++
                }
                $arg0 = $code.Substring($aStart, $aEnd - $aStart).Trim()
                $badVec2 = ([string]::IsNullOrWhiteSpace($arg0)) -or (($arg0 -notmatch '\bvec3\s*\(') -and (($arg0 -match '\.(xz|xy|yz|zx|yx|zy|rg|st)\b') -or ($arg0 -match '^\s*vec2\s*\(')))
                if ($badVec2) {
                    [void]$arityViolations.Add("$($sf.Name): $fn($arg0) passes vec2/empty to vec3 parameter")
                    [void]$failures.Add("[SHADER_FUNC_ARITY] $($sf.Name): call $fn($arg0) passes vec2/empty expression to vec3 parameter")
                }
            }
        }
    }
}
[void]$checks.Add([ordered]@{ name = 'shader_func_arity_guard'; ok = ($arityViolations.Count -eq 0); filesScanned = $arityFiles; violations = @($arityViolations.ToArray()) })

# 3g. Guard #51: road_asphalt.gdshader wet puddle/normal branch must NOT trigger at Overcast rain_wetness=0.28 (require >= 0.30)
$roadAsphPath = Join-Path $shaderDir 'road_asphalt.gdshader'
if (Test-Path -LiteralPath $roadAsphPath -PathType Leaf) {
    $raCode = [regex]::Replace([regex]::Replace([System.IO.File]::ReadAllText($roadAsphPath), '/\*[\s\S]*?\*/', ''), '//[^\r\n]*', '')
    $wetBad = New-Object System.Collections.ArrayList
    foreach ($wm in [regex]::Matches($raCode, '\bif\s*\([^)]*?\brain_wetness\s*(>=?)\s*([0-9]*\.?[0-9]+)')) {
        $thr = [double]::Parse($wm.Groups[2].Value, [System.Globalization.CultureInfo]::InvariantCulture)
        if ($thr -lt 0.30) { [void]$wetBad.Add("rain_wetness $($wm.Groups[1].Value) $thr (< 0.30)") }
    }
    foreach ($wm in [regex]::Matches($raCode, '\bif\s*\([^)]*?\b([0-9]*\.?[0-9]+)\s*(<=?)\s*rain_wetness\b')) {
        $thr = [double]::Parse($wm.Groups[1].Value, [System.Globalization.CultureInfo]::InvariantCulture)
        if ($thr -lt 0.30) { [void]$wetBad.Add("$thr $($wm.Groups[2].Value) rain_wetness (< 0.30)") }
    }
    $raOk = ($wetBad.Count -eq 0)
    if (-not $raOk) { [void]$failures.Add("[ROAD_OVERCAST_WETNESS] road_asphalt.gdshader wet puddle/normal branch gated too low ($($wetBad -join '; ')) - must be >= 0.30 so Overcast rain_wetness=0.28 stays matte") }
    [void]$checks.Add([ordered]@{ name = 'road_overcast_wetness_guard'; ok = $raOk; present = $true; minThreshold = 0.30; violations = @($wetBad.ToArray()) })
} else {
    [void]$checks.Add([ordered]@{ name = 'road_overcast_wetness_guard'; ok = $true; present = $false; note = 'road_asphalt.gdshader not on this branch' })
}

# 3h. Guards #54 & #55: Spatial GDShader no-dFdx-on-hash/floor/fract (TV-static ban) + ALU heavy-math tap cap (<= 28)
$dfdxBad = New-Object System.Collections.ArrayList; $aluBad = New-Object System.Collections.ArrayList
$spatialFiles = 0; $aluCap = 28; $aluMaxSeen = 0; $aluMaxFile = ''
if (Test-Path -LiteralPath $shaderDir) {
    foreach ($sf in @(Get-ChildItem -LiteralPath $shaderDir -Filter '*.gdshader' -File | Sort-Object Name)) {
        $rawS = [System.IO.File]::ReadAllText($sf.FullName)
        $cleanS = [regex]::Replace([regex]::Replace($rawS, '/\*[\s\S]*?\*/', ''), '//[^\r\n]*', '')
        if ($cleanS -notmatch '\bshader_type\s+spatial\b') { continue }
        $spatialFiles++
        # Guard #54: ban dFdx/dFdy directly wrapping hash/floor/fract or a variable assigned from hash on same/preceding line
        $sLines = $cleanS -split "`r?`n"
        $recentHashVars = @()
        for ($li = 0; $li -lt $sLines.Length; $li++) {
            $sl = $sLines[$li]
            $curHashVars = New-Object System.Collections.Generic.List[string]
            foreach ($hm in [regex]::Matches($sl, '(?:float|vec[234]\s+)?(\b[A-Za-z_]\w*)\s*=\s*[^;]*\bhash\w*\s*\(')) { $curHashVars.Add($hm.Groups[1].Value) }
            $checkVars = @($recentHashVars + $curHashVars.ToArray())
            foreach ($dm in [regex]::Matches($sl, '\bdFd[xy]\s*\(')) {
                $p = $dm.Index + $dm.Length; $d = 1; $a0 = $p; $a1 = $p
                while ($p -lt $sl.Length -and $d -gt 0) {
                    if ($sl[$p] -eq '(') { $d++ } elseif ($sl[$p] -eq ')') { $d--; if ($d -eq 0) { $a1 = $p; break } }
                    $p++
                }
                $dArg = $sl.Substring($a0, $a1 - $a0).Trim()
                $isBadDfd = ($dArg -match '\b(hash\w*|floor|fract)\s*\(')
                if (-not $isBadDfd) {
                    foreach ($hv in $checkVars) { if (-not [string]::IsNullOrEmpty($hv) -and $dArg -match ("\b" + [regex]::Escape($hv) + "\b")) { $isBadDfd = $true; break } }
                }
                if ($isBadDfd) {
                    $dMsg = "$($sf.Name):$($li + 1): dFdx/dFdy wraps discontinuous hash/floor/fract ($dArg)"
                    [void]$dfdxBad.Add($dMsg); [void]$failures.Add("[SHADER_NO_DFDX_ON_HASH] $dMsg")
                }
            }
            if (-not [string]::IsNullOrWhiteSpace($sl)) { $recentHashVars = $curHashVars.ToArray() }
        }
        # Guard #55: ALU heavy-math tap budget (fbm*/noise2*/hash31/pow <= 28 per spatial shader, excluding declarations)
        $taps = 0
        foreach ($tm in [regex]::Matches($cleanS, '\b(fbm\w*|noise2\w*|hash31|pow)\s*\(')) {
            $preT = $cleanS.Substring([Math]::Max(0, $tm.Index - 16), [Math]::Min(16, $tm.Index))
            if ($preT -match '(?:float|int|vec2|vec3|vec4)\s+$') { continue }
            $taps++
        }
        if ($taps -gt $aluMaxSeen) { $aluMaxSeen = $taps; $aluMaxFile = $sf.Name }
        if ($taps -gt $aluCap) {
            $aMsg = "$($sf.Name): $taps heavy-math calls (fbm*/noise2*/hash31/pow) exceeds budget $aluCap"
            [void]$aluBad.Add($aMsg); [void]$failures.Add("[SHADER_ALU_BUDGET] $aMsg")
        }
    }
}
[void]$checks.Add([ordered]@{ name = 'shader_no_dfdx_on_hash_guard'; ok = ($dfdxBad.Count -eq 0); filesScanned = $spatialFiles; violations = @($dfdxBad.ToArray()) })
[void]$checks.Add([ordered]@{ name = 'shader_alu_budget_guard'; ok = ($aluBad.Count -eq 0); filesScanned = $spatialFiles; limit = $aluCap; maxSeen = $aluMaxSeen; maxFile = $aluMaxFile; violations = @($aluBad.ToArray()) })

# 3d. Guard #43: BuildingKitAssigner.cs zkit1 cache injection line headroom (<=455L unpatched, <=500L patched)
$bkaInv = Join-Path $scriptsDir 'World\BuildingKitAssigner.cs'
if (Test-Path -LiteralPath $bkaInv -PathType Leaf) {
    $bkaTxt = [System.IO.File]::ReadAllText($bkaInv)
    $bkaLines = ([System.IO.File]::ReadAllLines($bkaInv)).Length
    $bkaPatched = ($bkaTxt -match 'GodotKitAssignDiskCache')
    $bkaLimit = if ($bkaPatched) { 500 } else { 455 }
    $bkaOk = ($bkaLines -le $bkaLimit)
    if (-not $bkaOk) { [void]$failures.Add("[KIT_ASSIGNER_HEADROOM] BuildingKitAssigner.cs is ${bkaLines}L (> ${bkaLimit}L limit; patched=$bkaPatched) - zkit1 cache injection would exceed 500L guardrail") }
    [void]$checks.Add([ordered]@{ name = 'kit_assigner_cache_headroom_guard'; ok = $bkaOk; present = $true; lines = $bkaLines; limit = $bkaLimit; patched = $bkaPatched })
} else {
    [void]$checks.Add([ordered]@{ name = 'kit_assigner_cache_headroom_guard'; ok = $true; present = $false; limitUnpatched = 455; limitPatched = 500; note = 'BuildingKitAssigner.cs not on this branch' })
}

# 4. Optional Runtime Log Check (-LogPath)
if (-not [string]::IsNullOrWhiteSpace($LogPath)) {
    if (Test-Path -LiteralPath $LogPath) {
        $logTxt = [System.IO.File]::ReadAllText($LogPath)
        # EXP-052: Exclude our own harness diagnostic line ("[QA] WARNING: background GPU apps...") from Godot engine warnings
        $filteredLogTxt = [regex]::Replace($logTxt, '(?m)^\[QA\]\s+WARNING:\s+background GPU apps[^\r\n]*\r?\n?', '')
        $warnCount = ([regex]::Matches($filteredLogTxt, '(?m)(^|\s)(WARNING:|ERROR:|SCRIPT ERROR:)')).Count
        $diagBgWarnCount = ([regex]::Matches($logTxt, '(?m)^\[QA\]\s+WARNING:\s+background GPU apps')).Count
        $shopOk = $true; $placedSigns = $null
        $mShop = [regex]::Match($logTxt, '\[SHOPFRONTS\][^\r\n]*(?:placedSigns|signs)\s*=\s*(\d+)')
        if ($mShop.Success) {
            $placedSigns = [int]$mShop.Groups[1].Value
            if ($placedSigns -le 0) {
                $shopOk = $false
                [void]$failures.Add("[RUNTIME_SHOPFRONTS] [SHOPFRONTS] reported placedSigns=$placedSigns (expected > 0)")
            }
        }
        if ($warnCount -gt 0) {
            [void]$failures.Add("[RUNTIME_WARNINGS] Found $warnCount WARNING/ERROR/SCRIPT ERROR line(s) in $LogPath")
        }
        [void]$checks.Add([ordered]@{
            name = 'runtime_log'; ok = ($warnCount -eq 0 -and $shopOk); logPath = $LogPath
            warnings = $warnCount; ignoredQaDiagWarnings = $diagBgWarnCount; placedSigns = $placedSigns
        })
    } else {
        [void]$failures.Add("[RUNTIME_LOG] LogPath not found: $LogPath")
        [void]$checks.Add([ordered]@{ name = 'runtime_log'; ok = $false; logPath = $LogPath; error = 'file not found' })
    }
}

$sw.Stop()
$allOk = ($failures.Count -eq 0)
$report = [ordered]@{
    ok = $allOk
    worktree = $spike
    computeMs = [int]$sw.ElapsedMilliseconds
    checks = @($checks.ToArray())
    failureCount = $failures.Count
    failures = @($failures.ToArray())
}
$report | ConvertTo-Json -Depth 5 -Compress
if ($FailOnViolation -and -not $allOk) { exit 1 }
