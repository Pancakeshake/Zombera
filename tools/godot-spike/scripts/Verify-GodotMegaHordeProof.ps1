<#
.SYNOPSIS
  Real-GPU D3D12 G10 Phase 3 visual proof & FPS telemetry harness under .gpu.lock:
  spawns 1,500 live SIMD flow-field zombies on the city street, triggers a live noise lure,
  captures 01-megahorde-1500-street.png + 02-coop-lobby-f9-overlay.png + telemetry.json.
#>
[CmdletBinding()]
param(
    [string]$ProjectDir = "",
    [int]$Port = 8799,
    [int]$ZombieCount = 1500,
    [string]$OutDir = "A:\Zombera\artifacts\godot-factory\agy\g10-megahorde-proof"
)

$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($ProjectDir)) { $ProjectDir = Split-Path -Parent $PSScriptRoot }

$godot = Join-Path $env:LOCALAPPDATA 'Programs\Godot\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64_console.exe'
$lockScript = Join-Path $PSScriptRoot 'Acquire-GodotGpuLock.ps1'
if (-not (Test-Path -LiteralPath $godot)) { throw "Godot executable not found: $godot" }
if (-not (Test-Path -LiteralPath $OutDir)) { New-Item -ItemType Directory -Force -Path $OutDir | Out-Null }

$action = {
    $base = "http://127.0.0.1:$Port"
    $outLog = Join-Path $OutDir "d3d12-proof.out.log"
    $errLog = Join-Path $OutDir "d3d12-proof.err.log"
    $proc = $null
    try {
        $args = @(
            '--rendering-driver', 'd3d12', '--windowed', '--resolution', '1920x1080',
            '--path', $ProjectDir, '--', '--skip-menu', '--hide-hud', '--disable-vsync', '--bridge-port', "$Port"
        )
        $proc = Start-Process -FilePath $godot -ArgumentList $args -PassThru -NoNewWindow `
            -RedirectStandardOutput $outLog -RedirectStandardError $errLog

        $deadline = (Get-Date).AddSeconds(150)
        $ready = $false
        while ((Get-Date) -lt $deadline) {
            if ($proc.HasExited) { throw "Godot exited early: $($proc.ExitCode)" }
            try {
                $h = Invoke-RestMethod -Uri "$base/health" -Method Get -TimeoutSec 2
                if ($h.ok) { $ready = $true; break }
            } catch { Start-Sleep -Milliseconds 250 }
        }
        if (-not $ready) { throw "Timed out waiting for $base/health" }

        # Clear daylight atmosphere & baseline street framing around city center
        Invoke-RestMethod -Uri "$base/atmosphere" -Method Post -ContentType 'application/json' -Body '{"hour":15.0,"weather":"clear","hud":false}' -TimeoutSec 5 | Out-Null
        $horde0 = Invoke-RestMethod -Uri "$base/horde/status" -Method Get -TimeoutSec 5
        $cx = [double]$horde0.goalX
        $cz = [double]$horde0.goalZ
        $camBody = (@{ x = $cx; z = $cz; yaw = 38.0; pitch = 44.0; dist = 62.0 } | ConvertTo-Json -Compress)
        Invoke-RestMethod -Uri "$base/camera" -Method Post -ContentType 'application/json' -Body $camBody -TimeoutSec 5 | Out-Null
        Start-Sleep -Milliseconds 350

        # Spawn 1,500 live SIMD mega-horde zombies + trigger street noise lure
        $megaBody = (@{ count = $ZombieCount } | ConvertTo-Json -Compress)
        $megaRes = Invoke-RestMethod -Uri "$base/horde/mega-mode" -Method Post -ContentType 'application/json' -Body $megaBody -TimeoutSec 15
        $lureBody = (@{ x = ($cx + 12.0); z = ($cz - 8.0) } | ConvertTo-Json -Compress)
        $lureRes = Invoke-RestMethod -Uri "$base/horde/lure" -Method Post -ContentType 'application/json' -Body $lureBody -TimeoutSec 5

        # Let the 1,500-zombie horde flow organically down the street for ~1.5s (> 60 frames)
        Start-Sleep -Milliseconds 900
        $fpsSamples = @()
        $frameSamples = @()
        $lastState = $null
        $lastHorde = $null
        for ($s = 0; $s -lt 5; $s++) {
            $lastState = Invoke-RestMethod -Uri "$base/state" -Method Get -TimeoutSec 5
            $lastHorde = Invoke-RestMethod -Uri "$base/horde/status" -Method Get -TimeoutSec 5
            $fpsSamples += [double]$lastState.fps
            $frameSamples += [double]$lastState.frameMs
            Start-Sleep -Milliseconds 180
        }

        $shot1 = Join-Path $OutDir '01-megahorde-1500-street.png'
        Invoke-WebRequest -UseBasicParsing -Uri "$base/screenshot" -OutFile $shot1 -TimeoutSec 10 | Out-Null

        # Start live ENet Host lobby + run loopback self-test so Co-op Lobby overlay displays active telemetry
        Invoke-RestMethod -Uri "$base/coop/host" -Method Post -ContentType 'application/json' -Body '{"port":24777,"maxPlayers":4,"preferSteam":true}' -TimeoutSec 5 | Out-Null
        $coopSelf = Invoke-RestMethod -Uri "$base/coop/self-test" -Method Post -ContentType 'application/json' -Body '{}' -TimeoutSec 10
        Invoke-RestMethod -Uri "$base/ui-screen" -Method Post -ContentType 'application/json' -Body '{"screen":"coop_lobby"}' -TimeoutSec 5 | Out-Null
        Start-Sleep -Milliseconds 400
        $shot2 = Join-Path $OutDir '02-coop-lobby-f9-overlay.png'
        Invoke-WebRequest -UseBasicParsing -Uri "$base/screenshot" -OutFile $shot2 -TimeoutSec 10 | Out-Null
        Invoke-RestMethod -Uri "$base/coop/leave" -Method Post -ContentType 'application/json' -Body '{}' -TimeoutSec 5 | Out-Null

        $avgFps = [math]::Round((($fpsSamples | Measure-Object -Average).Average), 1)
        $minFps = [math]::Round((($fpsSamples | Measure-Object -Minimum).Minimum), 1)
        $avgFrameMs = [math]::Round((($frameSamples | Measure-Object -Average).Average), 2)

        $telemetry = [ordered]@{
            ok = $true
            capturedUtc = (Get-Date).ToUniversalTime().ToString('o')
            renderingDriver = 'd3d12'
            resolution = '1920x1080'
            megaHordeCount = [int]$lastHorde.activeCount
            obstacleCells = [int]$lastHorde.obstacleCells
            avgFps = $avgFps
            minFps = $minFps
            avgFrameMs = $avgFrameMs
            lastSimdStepMs = [double]$lastHorde.lastSimdStepMs
            lastUploadMs = [double]$lastHorde.lastUploadMs
            lastFlowRebuildMs = [double]$lastHorde.lastFlowRebuildMs
            drawCalls = [int]$lastState.drawCalls
            vramMb = [double]$lastState.vramMb
            goalX = [double]$lastHorde.goalX
            goalZ = [double]$lastHorde.goalZ
            coopSelfTestOk = [bool]$coopSelf.ok
            coopSelfTestRttMs = [double]$coopSelf.rttMs
            shots = @($shot1, $shot2)
        }
        $telPath = Join-Path $OutDir 'telemetry.json'
        $telemetry | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $telPath -Encoding UTF8
        Write-Output ($telemetry | ConvertTo-Json -Compress)
    }
    finally {
        if ($proc -and -not $proc.HasExited) {
            $proc.Kill()
            $proc.WaitForExit(3000) | Out-Null
        }
    }
}

& $lockScript -Owner "lane-e-g10-phase3" -Action $action
