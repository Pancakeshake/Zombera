<#
.SYNOPSIS
  Track A 8-shot Godot visual QA capture. One real-GPU D3D12 run under the shared GPU lock walks
  GodotBenchmarkRunner's shot plan and writes 8 PNGs + telemetry.json to
  A:\Zombera\artifacts\godot-factory\claude\round-NN\.
#>
param(
    [int]$Round = 0,
    [int]$Width = 2560,
    [int]$Height = 1440,
    [int]$Frames = 120,
    [int]$TimeoutSeconds = 600,
    [switch]$NoBuild
)
$ErrorActionPreference = 'Stop'
$spike = Split-Path -Parent $PSScriptRoot
$factory = 'A:\Zombera\artifacts\godot-factory\claude'
$godot = Join-Path $env:LOCALAPPDATA 'Programs\Godot\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64_console.exe'
$shotNames = '01-day-overview', '02-street-closeup', '03-commercial-carpark', '04-interior-cutaway',
             '05-combat-action', '06-golden-hour', '07-storm-rain', '08-night-horde-260'

if ($Round -le 0) {
    $last = Get-ChildItem -LiteralPath $factory -Directory -Filter 'round-*' -ErrorAction SilentlyContinue |
        ForEach-Object { [int]($_.Name -replace '^round-', '') } | Sort-Object -Descending | Select-Object -First 1
    $Round = [int]$last + 1
}
$roundDir = Join-Path $factory ('round-{0:D2}' -f $Round)
New-Item -ItemType Directory -Force -Path $roundDir | Out-Null

if (-not $NoBuild) {
    & dotnet build (Join-Path $spike 'ZomberaGodotSpike.csproj') -c Debug --verbosity minimal | Out-File (Join-Path $roundDir 'build.log') -Encoding utf8
    if ($LASTEXITCODE -ne 0) { throw "dotnet build failed (see $roundDir\build.log)" }
}

$logPath = Join-Path $roundDir 'godot.log'
$godotArgs = @('--rendering-driver', 'd3d12', '--path', $spike, '--resolution', "${Width}x${Height}",
    '--', '--shots-dir', $roundDir, '--benchmark-frames', "$Frames", '--disable-vsync', '--hide-hud')
$capture = {
    $p = Start-Process -FilePath $godot -ArgumentList $godotArgs -PassThru -NoNewWindow `
        -RedirectStandardOutput $logPath -RedirectStandardError "$logPath.err"
    if (-not $p.WaitForExit($TimeoutSeconds * 1000)) {
        Stop-Process -Id $p.Id -Force
        throw "Godot QA run timed out after $TimeoutSeconds s"
    }
}.GetNewClosure()
& (Join-Path $PSScriptRoot 'Acquire-GodotGpuLock.ps1') -Owner 'claude-track-a' -Action $capture -TimeoutSeconds 900

$missing = @($shotNames | Where-Object { -not (Test-Path -LiteralPath (Join-Path $roundDir "$_.png")) })
$telemetry = Join-Path $roundDir 'telemetry.json'
if ($missing.Count -gt 0 -or -not (Test-Path -LiteralPath $telemetry)) {
    throw "QA capture incomplete in ${roundDir}: missing [$($missing -join ', ')] telemetry=$(Test-Path -LiteralPath $telemetry)"
}
$t = Get-Content -LiteralPath $telemetry -Raw | ConvertFrom-Json
[ordered]@{ ok = $true; round = $Round; roundDir = $roundDir; resolution = $t.resolution
    avgFps = [math]::Round($t.avgFps, 1); onePctLowFps = [math]::Round($t.onePctLowFps, 1)
    p99FrameMs = [math]::Round($t.p99FrameMs, 2); p95SimStepMs = [math]::Round($t.p95SimStepMs, 2)
    drawCalls = $t.drawCalls; vramMb = [math]::Round($t.vramMb) } | ConvertTo-Json
