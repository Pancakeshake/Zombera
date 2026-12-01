# Run-GodotGameStartsLab.ps1 — Headless 96-combo Game Starts Verification Lab runner
# (6 scenarios x 4 wealth tiers x 4 living locations = 96 combos, 960 assertions) with optional
# real-GPU visual proof capture (-CaptureVisualProofs) under Acquire-GodotGpuLock.ps1.

param(
    [string]$Worktree = "",
    [string]$OutputDir = "A:\Zombera\artifacts\godot-factory\game-starts-lab",
    [switch]$CaptureVisualProofs,
    [int]$Port = 8797
)

$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($Worktree)) {
    $ProjectDir = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
} else {
    $ProjectDir = Join-Path $Worktree 'tools\godot-spike'
}

$godot = Join-Path $env:LOCALAPPDATA 'Programs\Godot\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64_console.exe'
if (-not (Test-Path -LiteralPath $godot)) { throw "Godot executable not found: $godot" }
if (-not (Test-Path -LiteralPath $OutputDir)) { New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null }

$wallSw = [System.Diagnostics.Stopwatch]::StartNew()
$outLog = [IO.Path]::GetTempFileName()
$errLog = [IO.Path]::GetTempFileName()

try {
    $args = @('--headless', '--path', $ProjectDir, '--', '--game-starts-lab', '--game-starts-lab-out', $OutputDir)
    $proc = Start-Process -FilePath $godot -ArgumentList $args -NoNewWindow -PassThru -Wait `
        -RedirectStandardOutput $outLog -RedirectStandardError $errLog
    $exitCode = $proc.ExitCode
    $errBytes = (Get-Item -LiteralPath $errLog).Length
    $stdoutText = Get-Content -LiteralPath $outLog -Raw -ErrorAction SilentlyContinue
    $stderrText = Get-Content -LiteralPath $errLog -Raw -ErrorAction SilentlyContinue
} finally {
    Remove-Item -LiteralPath $outLog, $errLog -Force -ErrorAction SilentlyContinue
}

$wallSw.Stop()
$reportPath = Join-Path $OutputDir 'report.json'
$mdPath = Join-Path $OutputDir 'REPORT.md'
if (-not (Test-Path -LiteralPath $reportPath)) {
    throw "Game Starts Lab did not produce report.json (exit=$exitCode errBytes=$errBytes)"
}
$report = Get-Content -LiteralPath $reportPath -Raw | ConvertFrom-Json
$warnings = ([regex]::Matches(($stdoutText + "`n" + $stderrText), 'WARNING:|ERROR:')).Count

$proofFiles = @()
if ($CaptureVisualProofs) {
    $lockScript = Join-Path $ProjectDir 'scripts\Acquire-GodotGpuLock.ps1'
    $proofDir = Join-Path $OutputDir 'proofs'
    if (-not (Test-Path -LiteralPath $proofDir)) { New-Item -ItemType Directory -Force -Path $proofDir | Out-Null }

    $shots = @(
        @{ File = '01-destitute-downtown-solo.png';   Body = '{"scenario":"solo","wealth":"0","location":"1"}' },
        @{ File = '02-working-suburban-couple.png';   Body = '{"scenario":"couple","wealth":"1","location":"0"}' },
        @{ File = '03-middle-family-suv.png';         Body = '{"scenario":"family","wealth":"2","location":"0"}' },
        @{ File = '04-affluent-rural-estate.png';     Body = '{"scenario":"household","wealth":"3","location":"2"}' }
    )

    $capAction = {
        $gOut = [IO.Path]::GetTempFileName()
        $gErr = [IO.Path]::GetTempFileName()
        $gProc = $null
        try {
            $gArgs = @('--rendering-driver', 'd3d12', '--windowed', '--resolution', '1920x1080',
                       '--path', $ProjectDir, '--', '--skip-menu', '--bridge-port', "$Port")
            $gProc = Start-Process -FilePath $godot -ArgumentList $gArgs -NoNewWindow -PassThru `
                -RedirectStandardOutput $gOut -RedirectStandardError $gErr
            $base = "http://127.0.0.1:$Port"
            $ready = $false
            $deadline = (Get-Date).AddSeconds(120)
            while ((Get-Date) -lt $deadline) {
                if ($gProc.HasExited) { throw "Godot visual proof process exited early ($($gProc.ExitCode))" }
                try { $h = Invoke-RestMethod -Uri "$base/health" -TimeoutSec 2; if ($h.ok) { $ready = $true; break } } catch { Start-Sleep -Milliseconds 300 }
            }
            if (-not $ready) { throw "Timed out waiting for Godot bridge on :$Port" }

            Invoke-RestMethod -Uri "$base/ui-screen" -Method Post -ContentType 'application/json' -Body '{"screen":"hud"}' -TimeoutSec 5 | Out-Null
            Start-Sleep -Milliseconds 350

            foreach ($sh in $shots) {
                $res = Invoke-RestMethod -Uri "$base/playtest/game-start" -Method Post -ContentType 'application/json' -Body $sh.Body -TimeoutSec 5
                if ($null -eq $res -or -not $res.ok) { throw "POST /playtest/game-start failed for $($sh.File)" }
                Start-Sleep -Milliseconds 350
                $outPng = Join-Path $proofDir $sh.File
                Invoke-WebRequest -UseBasicParsing -Uri "$base/screenshot" -OutFile $outPng -TimeoutSec 5 | Out-Null
                if ((Get-Item -LiteralPath $outPng).Length -le 0) { throw "Empty screenshot: $outPng" }
                $proofFiles += $outPng
            }
        } finally {
            if ($null -ne $gProc -and -not $gProc.HasExited) {
                Stop-Process -Id $gProc.Id -Force -ErrorAction SilentlyContinue
                try { $gProc.WaitForExit(3000) | Out-Null } catch {}
            }
            $gLogs = (Get-Content -LiteralPath $gOut -Raw -ErrorAction SilentlyContinue) + "`n" + (Get-Content -LiteralPath $gErr -Raw -ErrorAction SilentlyContinue)
            $warnings += ([regex]::Matches($gLogs, 'WARNING:|ERROR:')).Count
            Remove-Item -LiteralPath $gOut, $gErr -Force -ErrorAction SilentlyContinue
        }
    }.GetNewClosure()

    & $lockScript -Owner "game-starts-lab-$Port" -Action $capAction -TimeoutSeconds 180
}

$locSummary = @()
foreach ($loc in $report.Locations) {
    $locSummary += [ordered]@{
        index = [int]$loc.LocationIndex
        label = [string]$loc.LocationLabel
        zone = [string]$loc.DistrictZone
        town = [string]$loc.TownName
        x = [double]$loc.AnchorX
        z = [double]$loc.AnchorZ
        density80m = [int]$loc.Density80m
    }
}

$ok = ($exitCode -eq 0) -and ($errBytes -eq 0) -and ($warnings -eq 0) -and [bool]$report.Ok
$summary = [ordered]@{
    ok = $ok
    godotExit = $exitCode
    stderrBytes = [int]$errBytes
    runtimeWarnings = [int]$warnings
    seed = [string]$report.SeedLabel
    buildings = [int]$report.BuildingsInScene
    combosPassed = [int]$report.CombosPassed
    combosTotal = [int]$report.CombosTotal
    assertionsPassed = [int]$report.AssertionsPassed
    assertionsTotal = [int]$report.AssertionsTotal
    distinctLocations = [int]$report.DistinctLocations
    minPairwiseLocationDistM = [double]$report.MinPairwiseLocationDistM
    labMs = [int]$report.ElapsedMs
    wallMs = [int]$wallSw.ElapsedMilliseconds
    locations = $locSummary
    reportJson = $reportPath
    reportMd = $mdPath
    proofShots = $proofFiles
}

$summary | ConvertTo-Json -Depth 4 -Compress
if (-not $ok) { exit 1 }
