<#
.SYNOPSIS
  Reusable fast Tier-1 live Playtest regression gate under .gpu.lock (EXP-007 / EXP-009).
  Boots Godot 4.7.2 on 127.0.0.1:<Port>, verifies /health capabilities, runs
  POST /playtest/probe (all 5 UnityCore probes), executes 7 live Tier-1 actions
  (power, farm, fire, heal, firearm fire, reload, vehicle), checks runtime logs
  for WARNING:/ERROR:, optionally captures 6 live proof PNGs, and emits JSON.
#>
[CmdletBinding()]
param(
    [string]$ProjectDir = "",
    [int]$Port = 8794,
    [string]$CaptureDir = "",
    [switch]$FastPlaytest
)

$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($ProjectDir)) {
    $ProjectDir = Split-Path -Parent $PSScriptRoot
}

$godot = Join-Path $env:LOCALAPPDATA 'Programs\Godot\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64_console.exe'
$lockScript = Join-Path $PSScriptRoot 'Acquire-GodotGpuLock.ps1'
if (-not (Test-Path -LiteralPath $godot)) { throw "Godot executable not found: $godot" }
if (-not (Test-Path -LiteralPath $lockScript)) { throw "GPU lock script missing: $lockScript" }

$wallSw = [System.Diagnostics.Stopwatch]::StartNew()
$state = @{
    ok = $false
    probeMs = 0.0
    actionsPassed = 0
    shotsCaptured = 0
    runtimeWarnings = 0
    lockWaitMs = 0
    execMs = 0
    error = ""
}

$verifyAction = {
    $state.lockWaitMs = [int]$wallSw.ElapsedMilliseconds
    $execSw = [System.Diagnostics.Stopwatch]::StartNew()
    $base = "http://127.0.0.1:$Port"
    $proc = $null
    $tempLogs = [string]::IsNullOrWhiteSpace($CaptureDir)
    $logRoot = if ($tempLogs) { [System.IO.Path]::GetTempPath() } else { $CaptureDir }
    if (-not (Test-Path -LiteralPath $logRoot)) { New-Item -ItemType Directory -Force -Path $logRoot | Out-Null }
    $logTag = "playtest-$Port-$([Guid]::NewGuid().ToString('N').Substring(0, 8))"
    $outLog = Join-Path $logRoot "$logTag.out.log"
    $errLog = Join-Path $logRoot "$logTag.err.log"

    try {
        $args = @(
            '--rendering-driver', 'd3d12', '--windowed', '--resolution', '1920x1080',
            '--path', $ProjectDir, '--', '--skip-menu', '--bridge-port', "$Port"
        )
        if ($FastPlaytest) { $args += '--fast-playtest' }
        $proc = Start-Process -FilePath $godot -ArgumentList $args -PassThru -NoNewWindow `
            -RedirectStandardOutput $outLog -RedirectStandardError $errLog

        # Poll /health up to 150s (full wb-par-seed-1 + 206 GLBs cold boot takes ~60s)
        $health = $null
        $deadline = (Get-Date).AddSeconds(150)
        while ((Get-Date) -lt $deadline) {
            if ($proc.HasExited) { throw "Godot exited prematurely with code $($proc.ExitCode)" }
            try {
                $health = Invoke-RestMethod -Uri "$base/health" -Method Get -TimeoutSec 2
                if ($null -ne $health -and $health.ok) { break }
            } catch {
                Start-Sleep -Milliseconds 250
            }
        }
        if ($null -eq $health -or -not $health.ok) { throw "Timed out waiting for $base/health" }

        $caps = @($health.capabilities)
        if (($caps -notcontains 'playtest/probe') -or ($caps -notcontains 'playtest/action')) {
            throw "Bridge /health missing playtest capabilities (got: $($caps -join ','))"
        }

        # Run full_suite UnityCore probe (all 5 systems)
        $probe = Invoke-RestMethod -Uri "$base/playtest/probe" -Method Post -ContentType 'application/json' -Body '{"probe":"full_suite"}' -TimeoutSec 10
        if ($null -eq $probe -or -not $probe.ok) {
            throw "POST /playtest/probe full_suite failed: $($probe.summary)"
        }
        $state.probeMs = [math]::Round([double]$probe.elapsedMs, 2)

        # Execute 7 live Tier-1 gameplay actions (sandbox + combat ballistics/reload + vehicle)
        $actions = @(
            '{"action":"power.add","args":{"kind":"generator"}}',
            '{"action":"farm.plant","args":{"cropId":"potato","plotId":2}}',
            '{"action":"fire.ignite","args":{"fuel":3}}',
            '{"action":"health.heal","args":{"kind":"bandage","part":"LeftLeg"}}',
            '{"action":"combat.fire","args":{}}',
            '{"action":"combat.reload","args":{}}',
            '{"action":"vehicle.enter","args":{}}'
        )
        foreach ($body in $actions) {
            $res = Invoke-RestMethod -Uri "$base/playtest/action" -Method Post -ContentType 'application/json' -Body $body -TimeoutSec 5
            if ($null -eq $res -or -not $res.ok) {
                throw "Tier-1 action failed ($body): $($res.summary)"
            }
            $state.actionsPassed++
        }

        # Optional live proof captures over warm /ui-screen + /screenshot
        if (-not [string]::IsNullOrWhiteSpace($CaptureDir)) {
            $shots = @(
                @{ Key = 'f1'; File = 'live-f1.png' },
                @{ Key = 'f2'; File = 'live-f2.png' },
                @{ Key = 'f3'; File = 'live-f3.png' },
                @{ Key = 'f5'; File = 'live-f5.png' },
                @{ Key = 'trade'; File = 'live-trade.png' },
                @{ Key = 'hud'; File = 'live-hud.png' }
            )
            foreach ($s in $shots) {
                $swBody = '{"screen":"' + $s.Key + '"}'
                $swRes = Invoke-RestMethod -Uri "$base/ui-screen" -Method Post -ContentType 'application/json' -Body $swBody -TimeoutSec 5
                if ($null -eq $swRes -or -not $swRes.ok) { throw "POST /ui-screen failed for $($s.Key)" }
                Start-Sleep -Milliseconds 180
                $outPng = Join-Path $CaptureDir $s.File
                Invoke-WebRequest -UseBasicParsing -Uri "$base/screenshot" -OutFile $outPng -TimeoutSec 5 | Out-Null
                if (-not (Test-Path -LiteralPath $outPng) -or (Get-Item -LiteralPath $outPng).Length -le 0) {
                    throw "Empty screenshot captured for $($s.File)"
                }
                $state.shotsCaptured++
            }
        }

        $state.ok = $true
    } finally {
        if ($null -ne $proc -and -not $proc.HasExited) {
            Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
            try { $proc.WaitForExit(3000) | Out-Null } catch {}
        }
        $logText = ''
        if (Test-Path -LiteralPath $outLog) { $logText += (Get-Content -LiteralPath $outLog -Raw -ErrorAction SilentlyContinue) + "`n" }
        if (Test-Path -LiteralPath $errLog) { $logText += (Get-Content -LiteralPath $errLog -Raw -ErrorAction SilentlyContinue) }
        $state.runtimeWarnings = ([regex]::Matches($logText, 'WARNING:|ERROR:')).Count
        if ($tempLogs) {
            Remove-Item -LiteralPath $outLog -Force -ErrorAction SilentlyContinue
            Remove-Item -LiteralPath $errLog -Force -ErrorAction SilentlyContinue
        }
        $execSw.Stop()
        $state.execMs = [int]$execSw.ElapsedMilliseconds
    }
}.GetNewClosure()

try {
    & $lockScript -Owner "verify-playtest-$Port" -Action $verifyAction -TimeoutSeconds 180
} catch {
    $state.ok = $false
    $state.error = $_.Exception.Message
}

$wallSw.Stop()
$outObj = [ordered]@{
    ok = $state.ok
    probeMs = $state.probeMs
    actionsPassed = $state.actionsPassed
    shotsCaptured = $state.shotsCaptured
    runtimeWarnings = $state.runtimeWarnings
    fastPlaytest = [bool]$FastPlaytest
    lockWaitMs = $state.lockWaitMs
    execMs = $state.execMs
    wallMs = if ($state.execMs -gt 0) { $state.execMs } else { [int]$wallSw.ElapsedMilliseconds }
    totalWallMs = [int]$wallSw.ElapsedMilliseconds
}
if (-not $state.ok -and -not [string]::IsNullOrWhiteSpace($state.error)) {
    $outObj.error = $state.error
}

$outObj | ConvertTo-Json -Compress
if (-not $state.ok) { exit 1 }
