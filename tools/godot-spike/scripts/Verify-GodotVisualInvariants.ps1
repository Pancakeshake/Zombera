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

$checks = New-Object System.Collections.ArrayList
$failures = New-Object System.Collections.ArrayList

# 1. Static Shader Float32 Check: v_wpos / v_world_pos into fbm/noise/hash without mod()/fract()
$shaderDir = Join-Path $spike 'shaders'
$shaderViolations = New-Object System.Collections.ArrayList
$shaderCount = 0
if (Test-Path -LiteralPath $shaderDir) {
    foreach ($f in @(Get-ChildItem -LiteralPath $shaderDir -Filter '*.gdshader' -File | Sort-Object Name)) {
        $shaderCount++
        $lines = [System.IO.File]::ReadAllLines($f.FullName)
        for ($i = 0; $i -lt $lines.Length; $i++) {
            $ln = $lines[$i]
            if ($ln -match '^\s*//') { continue }
            $code = ($ln -replace '//.*$', '')
            if ($code -match '\b(fbm|noise\d*|hash\d*)\s*\([^;]*\b(v_wpos|v_world_pos)\b') {
                if ($code -notmatch '\b(mod|fract)\s*\([^;]*\b(v_wpos|v_world_pos)\b') {
                    $msg = "$($f.Name):$($i + 1): unwrapped world coord into noise/fbm/hash ($($code.Trim()))"
                    [void]$shaderViolations.Add($msg)
                    [void]$failures.Add("[SHADER_FLOAT32] $msg")
                }
            }
        }
    }
}
[void]$checks.Add([ordered]@{
    name = 'shader_float32_wrap'; ok = ($shaderViolations.Count -eq 0)
    filesScanned = $shaderCount; violations = @($shaderViolations.ToArray())
})

# 2. Static MultiMesh sRGB Check: SetInstanceColor() must use .SrgbToLinear() (unless // linear or constant white/black)
$scriptsDir = Join-Path $spike 'scripts'
$srgbViolations = New-Object System.Collections.ArrayList
$csCount = 0; $setColorCalls = 0
if (Test-Path -LiteralPath $scriptsDir) {
    foreach ($f in @(Get-ChildItem -LiteralPath $scriptsDir -Recurse -Filter '*.cs' -File | Sort-Object FullName)) {
        $csCount++
        $lines = [System.IO.File]::ReadAllLines($f.FullName)
        for ($i = 0; $i -lt $lines.Length; $i++) {
            $ln = $lines[$i]
            if ($ln -notmatch 'SetInstanceColor\s*\(' -or $ln -match '^\s*//') { continue }
            $setColorCalls++
            $prev = if ($i -gt 0) { $lines[$i - 1] } else { '' }
            $isLinearOk = ($ln -match '\.SrgbToLinear\s*\(') -or ($ln -match '//.*\blinear\b') -or ($prev -match '//.*\blinear\b') `
                -or ($ln -match 'SetInstanceColor\s*\([^,]+,\s*(Colors\.(White|Black)|linear[A-Za-z0-9_]*)\s*\)')
            if (-not $isLinearOk) {
                $rel = $f.FullName.Substring($spike.Length).TrimStart('\')
                $msg = "${rel}:$($i + 1): SetInstanceColor without .SrgbToLinear()"
                [void]$srgbViolations.Add($msg)
                [void]$failures.Add("[MULTIMESH_SRGB] $msg")
            }
        }
    }
}
[void]$checks.Add([ordered]@{
    name = 'multimesh_srgb_linear'; ok = ($srgbViolations.Count -eq 0)
    filesScanned = $csCount; callsChecked = $setColorCalls; violations = @($srgbViolations.ToArray())
})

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

# 4. Optional Runtime Log Check (-LogPath)
if (-not [string]::IsNullOrWhiteSpace($LogPath)) {
    if (Test-Path -LiteralPath $LogPath) {
        $logTxt = [System.IO.File]::ReadAllText($LogPath)
        $warnCount = ([regex]::Matches($logTxt, '(?m)(^|\s)(WARNING:|ERROR:|SCRIPT ERROR:)')).Count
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
            warnings = $warnCount; placedSigns = $placedSigns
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
