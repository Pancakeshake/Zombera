<#
.SYNOPSIS
  Fast (< 8s) Warm HTTP Single/Subset-Shot Visual Verification Tool for Lane A & Gate 3 (EXP-027 / EXP-034).
  Pre-flights target project for HTTP /qa/plan capability (<1s fail-fast JSON fallback if missing).
  Boots ONE windowed D3D12 Godot process under .gpu.lock (using ZWS1/.scn/.res/YAML caches),
  applies any subset of Gate 3 shots 01..08 over localhost HTTP, captures PNGs, verifies 0
  runtime warnings, and emits structured JSON. Windows PowerShell 5.1 compatible.
#>
[CmdletBinding()]
param(
    [Alias('ProjectDir')][string]$Worktree = '',
    [string[]]$Shots = @('02'),
    [string]$OutDir = '',
    [string]$Resolution = '1920x1080',
    [int]$SettleMs = 350,
    [int]$Port = 8795,
    [int]$TimeoutSeconds = 90,
    [switch]$SkipBuild,
    [switch]$Windowed
)

$ErrorActionPreference = 'Stop'
$totalSw = [System.Diagnostics.Stopwatch]::StartNew()
$spike = if (-not [string]::IsNullOrWhiteSpace($Worktree)) {
    $cand = Join-Path $Worktree 'tools\godot-spike'
    if (Test-Path -LiteralPath $cand) { $cand } else { $Worktree }
} else { Split-Path -Parent $PSScriptRoot }

if ([string]::IsNullOrWhiteSpace($OutDir)) {
    $OutDir = Join-Path 'A:\Zombera\artifacts\godot-factory\agy' ("fastshot-" + (Get-Date).ToString('yyyyMMdd-HHmmss'))
}

# Normalize shot tokens ("2", "02", "02-street-closeup", "02,08") -> ordered unique IDs
$reqIds = New-Object System.Collections.ArrayList
foreach ($raw in @($Shots)) {
    foreach ($tok in ([string]$raw -split '[,;\s]+')) {
        $t = $tok.Trim()
        if ([string]::IsNullOrEmpty($t)) { continue }
        $m = [regex]::Match($t, '^0?([1-8])(?:-|$)')
        if (-not $m.Success) { throw "Unknown shot id '$t' (expected 01..08 or 0N-name)" }
        $id = '0' + $m.Groups[1].Value
        if (-not $reqIds.Contains($id)) { [void]$reqIds.Add($id) }
    }
}
if ($reqIds.Count -eq 0) { throw 'At least one shot id (01..08) must be specified.' }

# EXP-034 Pre-flight capability check: fail fast (<1s, zero Godot boot / zero GPU lock) if worktree lacks /qa/plan
$hasQaPlan = $false
$bridgeSearchRoot = Join-Path $spike 'scripts'
if (-not (Test-Path -LiteralPath $bridgeSearchRoot)) { $bridgeSearchRoot = $spike }
if (Test-Path -LiteralPath $bridgeSearchRoot) {
    foreach ($bf in [System.IO.Directory]::EnumerateFiles($bridgeSearchRoot, 'GodotHttpControlBridge*.cs', [System.IO.SearchOption]::AllDirectories)) {
        try {
            if ([System.IO.File]::ReadAllText($bf).IndexOf('/qa/plan', [System.StringComparison]::Ordinal) -ge 0) {
                $hasQaPlan = $true; break
            }
        } catch {}
    }
}
if (-not $hasQaPlan) {
    $totalSw.Stop()
    [ordered]@{
        ok = $false
        reason = 'http_qa_plan_not_present_in_worktree'
        worktree = $spike
        outDir = $OutDir
        requestedShots = @($reqIds.ToArray())
        elapsedMs = [int]$totalSw.ElapsedMilliseconds
        fallbackCommand = "powershell -NoProfile -ExecutionPolicy Bypass -File Capture-GodotQaSuite.ps1 -NoBuild -Frames 15 -OutDir $OutDir"
        detail = "Target project '$spike' does not expose HTTP /qa/plan in GodotHttpControlBridge*.cs; failing fast instead of launching Godot."
    } | ConvertTo-Json -Depth 4 -Compress
    exit 2
}

Add-Type -AssemblyName System.Net.Http
$godot = Join-Path $env:LOCALAPPDATA 'Programs\Godot\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64_console.exe'
$lockScript = Join-Path $PSScriptRoot 'Acquire-GodotGpuLock.ps1'
if (-not (Test-Path -LiteralPath $godot)) { throw "Godot executable not found: $godot" }
if (-not (Test-Path -LiteralPath $lockScript)) { throw "GPU lock script missing: $lockScript" }
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

$buildMs = 0
if (-not $SkipBuild) {
    $csproj = Join-Path $spike 'ZomberaGodotSpike.csproj'
    $bSw = [System.Diagnostics.Stopwatch]::StartNew()
    $bOut = & dotnet build $csproj -c Debug --no-restore -m -p:BuildInParallel=true --nologo --verbosity minimal 2>&1
    $bExit = $LASTEXITCODE
    if ($bExit -ne 0 -and (($bOut -join "`n") -match 'NETSDK1004|project\.assets\.json|NuGet|restore')) {
        $bOut = & dotnet build $csproj -c Debug -m -p:BuildInParallel=true --nologo --verbosity minimal 2>&1
        $bExit = $LASTEXITCODE
    }
    $bSw.Stop(); $buildMs = [int]$bSw.ElapsedMilliseconds
    if ($bExit -ne 0) { throw "dotnet build failed: $($bOut -join "`n")" }
}

function Build-FallbackPlan([double]$cx, [double]$cz) {
    return @{
        '01' = @{ id='01'; name='01-day-overview';       x=$cx; z=$cz; yaw=35;  pitch=42; dist=320; hour=11.0;  weather='clear';    horde=0;   scenario='';         cutawayBuilding=-1 }
        '02' = @{ id='02'; name='02-street-closeup';     x=$cx; z=$cz; yaw=40;  pitch=4;  dist=16;  hour=9.5;   weather='clear';    horde=0;   scenario='';         cutawayBuilding=-1 }
        '03' = @{ id='03'; name='03-commercial-carpark'; x=$cx; z=$cz; yaw=20;  pitch=38; dist=80;  hour=13.0;  weather='clear';    horde=0;   scenario='';         cutawayBuilding=-1 }
        '04' = @{ id='04'; name='04-interior-cutaway';   x=$cx; z=$cz; yaw=45;  pitch=62; dist=24;  hour=12.0;  weather='clear';    horde=0;   scenario='interior'; cutawayBuilding=-1 }
        '05' = @{ id='05'; name='05-combat-action';      x=$cx; z=$cz; yaw=118; pitch=24; dist=13;  hour=15.0;  weather='overcast'; horde=24;  scenario='combat';   cutawayBuilding=-1 }
        '06' = @{ id='06'; name='06-golden-hour';        x=$cx; z=$cz; yaw=250; pitch=16; dist=200; hour=17.33; weather='clear';    horde=0;   scenario='';         cutawayBuilding=-1 }
        '07' = @{ id='07'; name='07-storm-rain';         x=$cx; z=$cz; yaw=300; pitch=18; dist=110; hour=14.0;  weather='storm';    horde=0;   scenario='';         cutawayBuilding=-1 }
        '08' = @{ id='08'; name='08-night-horde-260';    x=$cx; z=$cz; yaw=200; pitch=32; dist=34;  hour=22.5;  weather='clear';    horde=260; scenario='';         cutawayBuilding=-1 }
    }
}

function Read-SharedText([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path)) { return '' }
    $fs = [System.IO.File]::Open($Path, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::ReadWrite)
    try { $sr = New-Object System.IO.StreamReader($fs); return $sr.ReadToEnd() } finally { $fs.Dispose() }
}

$logPath = Join-Path $OutDir 'godot-fastshot.log'
$errPath = Join-Path $OutDir 'godot-fastshot.err.log'
$godotArgs = @('--rendering-driver', 'd3d12')
if ($Windowed) { $godotArgs += '--windowed' } else { $godotArgs += @('--borderless', '--position', '0,0') }
$godotArgs += @('--resolution', $Resolution, '--path', $spike, '--', '--skip-menu', '--hide-hud', '--disable-vsync', '--bridge-port', "$Port")

$baseUrl = "http://127.0.0.1:$Port"
$lockSw = [System.Diagnostics.Stopwatch]::StartNew()
$res = @{ bootMs = 0; captureMs = 0; planSource = 'fallback'; shotResults = New-Object System.Collections.ArrayList }

$action = {
    $lockSw.Stop()
    $http = New-Object System.Net.Http.HttpClient; $http.Timeout = [System.TimeSpan]::FromSeconds(15)
    $utf8 = New-Object System.Text.UTF8Encoding($false)
    $postJson = { param([string]$url, [hashtable]$obj)
        $c = New-Object System.Net.Http.StringContent(($obj | ConvertTo-Json -Compress), $utf8, 'application/json')
        try { $r = $http.PostAsync($url, $c).GetAwaiter().GetResult(); $txt = $r.Content.ReadAsStringAsync().GetAwaiter().GetResult(); $r.Dispose(); return $txt }
        finally { $c.Dispose() }
    }
    $proc = $null
    try {
        $bootSw = [System.Diagnostics.Stopwatch]::StartNew()
        $proc = Start-Process -FilePath $godot -ArgumentList $godotArgs -PassThru -NoNewWindow -RedirectStandardOutput $logPath -RedirectStandardError $errPath
        $deadline = (Get-Date).AddSeconds($TimeoutSeconds); $ready = $false
        while ((Get-Date) -lt $deadline) {
            if ($proc.HasExited) { throw "Godot exited early (code=$($proc.ExitCode)); check $logPath and $errPath" }
            try { $r = $http.GetAsync("$baseUrl/health").GetAwaiter().GetResult(); $ok = $r.IsSuccessStatusCode; $r.Dispose(); if ($ok) { $ready = $true; break } } catch {}
            Start-Sleep -Milliseconds 50
        }
        if (-not $ready) { throw "Timed out waiting for Godot HTTP bridge on $baseUrl after ${TimeoutSeconds}s" }
        $bootSw.Stop(); $res.bootMs = [int]$bootSw.ElapsedMilliseconds

        $capSw = [System.Diagnostics.Stopwatch]::StartNew()
        $planById = @{}; $hasCutaway = $false
        $planResp = $http.GetAsync("$baseUrl/qa/plan").GetAwaiter().GetResult()
        if ($planResp.IsSuccessStatusCode) {
            $planObj = ($planResp.Content.ReadAsStringAsync().GetAwaiter().GetResult() | ConvertFrom-Json)
            foreach ($s in @($planObj.shots)) { $planById[[string]$s.id] = $s }
            $res.planSource = 'http-qa-plan'; $hasCutaway = $true
            $rm = [regex]::Match($Resolution, '^(\d+)x(\d+)$')
            if ($rm.Success -and -not $Windowed) {
                [void](& $postJson "$baseUrl/qa/viewport" @{ width=[int]$rm.Groups[1].Value; height=[int]$rm.Groups[2].Value; borderless=$true })
            }
        } else {
            $camObj = (& $postJson "$baseUrl/camera" @{} | ConvertFrom-Json)
            $planById = Build-FallbackPlan ([double]$camObj.x) ([double]$camObj.z)
            $res.planSource = 'fallback-city-center'
        }
        $planResp.Dispose()

        $lastScenario = ''
        foreach ($id in $reqIds) {
            $s = $planById[$id]; $sSw = [System.Diagnostics.Stopwatch]::StartNew()
            [void](& $postJson "$baseUrl/camera" @{ x=[double]$s.x; z=[double]$s.z; yaw=[double]$s.yaw; pitch=[double]$s.pitch; dist=[double]$s.dist })
            [void](& $postJson "$baseUrl/atmosphere" @{ hour=[double]$s.hour; weather=[string]$s.weather; horde=[int]$s.horde; hud=$false })
            $scen = if ($null -ne $s.scenario) { [string]$s.scenario } else { '' }
            if ($scen -ne '' -or $lastScenario -ne '') {
                $scName = if ($scen -ne '') { $scen } else { 'default' }
                [void](& $postJson "$baseUrl/scenario" @{ name=$scName }); $lastScenario = $scen
            }
            $cutBldg = if ($null -ne $s.cutawayBuilding) { [int]$s.cutawayBuilding } else { -1 }
            if ($hasCutaway -and $cutBldg -ge 0) { [void](& $postJson "$baseUrl/qa/cutaway" @{ building=$cutBldg; floor=0 }) }

            if ($SettleMs -gt 0) { Start-Sleep -Milliseconds $SettleMs }
            $st0 = ($http.GetStringAsync("$baseUrl/state").GetAwaiter().GetResult() | ConvertFrom-Json); $tick0 = [long]$st0.fixedTick
            for ($w = 0; $w -lt 8; $w++) {
                Start-Sleep -Milliseconds 30
                $st1 = ($http.GetStringAsync("$baseUrl/state").GetAwaiter().GetResult() | ConvertFrom-Json)
                if ([long]$st1.fixedTick -ge ($tick0 + 1)) { $st0 = $st1; break }
            }
            $pngBytes = $http.GetByteArrayAsync("$baseUrl/screenshot").GetAwaiter().GetResult()
            $outFile = Join-Path $OutDir ("$($s.name).png")
            [System.IO.File]::WriteAllBytes($outFile, $pngBytes)
            if ($hasCutaway -and $cutBldg -ge 0) { [void](& $postJson "$baseUrl/qa/cutaway" @{ building=$cutBldg; floor=999999 }) }

            $sSw.Stop()
            [void]$res.shotResults.Add([ordered]@{
                id = $id; name = [string]$s.name; file = $outFile; bytes = $pngBytes.Length
                elapsedMs = [int]$sSw.ElapsedMilliseconds; fps = $st0.fps
                drawCalls = $st0.drawCalls; buildings = $st0.buildings; zombies = $st0.zombies
            })
        }
        $capSw.Stop(); $res.captureMs = [int]$capSw.ElapsedMilliseconds
    } finally {
        if ($null -ne $proc -and -not $proc.HasExited) {
            try { [void]$proc.CloseMainWindow(); [void]$proc.WaitForExit(350) } catch {}
            if (-not $proc.HasExited) {
                try { Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue } catch {}
                try { [void]$proc.WaitForExit(2000) } catch {}
            }
        }
        $http.Dispose()
    }
}.GetNewClosure()

& $lockScript -Owner "fastshot-p$Port" -Action $action -TimeoutSeconds 300
$totalSw.Stop()

$runtimeWarnings = ([regex]::Matches(((Read-SharedText $logPath) + "`n" + (Read-SharedText $errPath)), '(?m)(^|\s)(WARNING:|ERROR:|SCRIPT ERROR:)')).Count
$shotsArr = @($res.shotResults.ToArray())
$allNonEmpty = ($shotsArr.Count -eq $reqIds.Count) -and (@($shotsArr | Where-Object { $_.bytes -le 0 }).Count -eq 0)
$perShotMs = if ($shotsArr.Count -gt 0) { [int][math]::Round($res.captureMs / [double]$shotsArr.Count) } else { 0 }

$summary = [ordered]@{
    ok = ($allNonEmpty -and $runtimeWarnings -eq 0)
    worktree = $spike; outDir = $OutDir; resolution = $Resolution; planSource = $res.planSource
    buildMs = $buildMs; lockWaitMs = [int]$lockSw.ElapsedMilliseconds; bootMs = $res.bootMs
    captureMs = $res.captureMs; perShotMs = $perShotMs; totalMs = [int]$totalSw.ElapsedMilliseconds
    runtimeWarnings = $runtimeWarnings; shots = $shotsArr
}
$summary | ConvertTo-Json -Depth 5 -Compress
if (-not $summary.ok) { exit 1 }
