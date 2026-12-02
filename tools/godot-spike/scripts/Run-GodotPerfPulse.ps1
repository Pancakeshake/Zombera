<#
.SYNOPSIS
  Zero-Capture-Overhead Godot Live Performance Pulse & Regression Tracker (Wave 1 Lane AF-1).
  Polls GET /state at 2 Hz for DurationSec seconds, computes AvgFps / MinFps / P95FrameMs /
  DrawCalls / VramMb / SimStepMs, compares against the last baseline in perf-history.jsonl,
  flags PERF_REGRESSION if P95FrameMs > +2.5 ms or DrawCalls > +150, appends JSONL, and emits JSON.
  Use -SelfTest for deterministic zero-GPU verification. Windows PowerShell 5.1 compatible.
#>
[CmdletBinding()]
param(
    [int]$Port = 8794,
    [int]$DurationSec = 10,
    [string]$HistoryPath = 'A:\Zombera\artifacts\godot-factory\perf-history.jsonl',
    [switch]$SelfTest
)

$ErrorActionPreference = 'Stop'
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)

function Get-Percentile {
    param([double[]]$Values, [double]$Fraction)
    if ($null -eq $Values -or $Values.Count -eq 0) { return 0.0 }
    $sorted = @($Values | Sort-Object)
    $idx = [int][Math]::Ceiling($sorted.Count * $Fraction) - 1
    if ($idx -lt 0) { $idx = 0 }
    if ($idx -ge $sorted.Count) { $idx = $sorted.Count - 1 }
    return [double]$sorted[$idx]
}

function Read-LastBaseline {
    param([string]$Path)
    if ([string]::IsNullOrWhiteSpace($Path) -or -not (Test-Path -LiteralPath $Path -PathType Leaf)) { return $null }
    $lines = [System.IO.File]::ReadAllLines($Path)
    for ($i = $lines.Count - 1; $i -ge 0; $i--) {
        $raw = $lines[$i].Trim()
        if ($raw -eq '') { continue }
        try { return ($raw | ConvertFrom-Json) } catch {}
    }
    return $null
}

function Compute-PerfSummary {
    param([object[]]$Samples, [object]$Baseline, [int]$PortNum, [int]$DurSec)
    $fpsVals = New-Object System.Collections.Generic.List[double]
    $frameVals = New-Object System.Collections.Generic.List[double]
    $dcVals = New-Object System.Collections.Generic.List[double]
    $vramVals = New-Object System.Collections.Generic.List[double]
    $simVals = New-Object System.Collections.Generic.List[double]

    foreach ($s in $Samples) {
        if ($null -eq $s) { continue }
        $fps = if ($null -ne $s.fps) { [double]$s.fps } else { 0.0 }
        $fms = if ($null -ne $s.frameMs -and [double]$s.frameMs -gt 0.0) { [double]$s.frameMs } elseif ($fps -gt 0.1) { 1000.0 / $fps } else { 0.0 }
        $fpsVals.Add($fps)
        $frameVals.Add($fms)
        $dcVals.Add($(if ($null -ne $s.drawCalls) { [double]$s.drawCalls } else { 0.0 }))
        $vramVals.Add($(if ($null -ne $s.vramMb) { [double]$s.vramMb } else { 0.0 }))
        $simVals.Add($(if ($null -ne $s.simStepMs) { [double]$s.simStepMs } else { 0.0 }))
    }

    $count = $fpsVals.Count
    $avgFps = if ($count -gt 0) { [Math]::Round(($fpsVals | Measure-Object -Average).Average, 1) } else { 0.0 }
    $minFps = if ($count -gt 0) { [Math]::Round(($fpsVals | Measure-Object -Minimum).Minimum, 1) } else { 0.0 }
    $p95Ms = [Math]::Round((Get-Percentile -Values $frameVals.ToArray() -Fraction 0.95), 2)
    $avgDc = if ($count -gt 0) { [int][Math]::Round(($dcVals | Measure-Object -Average).Average, 0) } else { 0 }
    $avgVram = if ($count -gt 0) { [Math]::Round(($vramVals | Measure-Object -Average).Average, 1) } else { 0.0 }
    $avgSim = if ($count -gt 0) { [Math]::Round(($simVals | Measure-Object -Average).Average, 3) } else { 0.0 }

    $deltaP95 = 0.0
    $deltaDc = 0
    $flags = New-Object System.Collections.ArrayList
    $hasBaseline = ($null -ne $Baseline)
    if ($hasBaseline) {
        $baseP95 = if ($null -ne $Baseline.p95FrameMs) { [double]$Baseline.p95FrameMs } else { 0.0 }
        $baseDc = if ($null -ne $Baseline.drawCalls) { [int]$Baseline.drawCalls } else { 0 }
        $deltaP95 = [Math]::Round(($p95Ms - $baseP95), 2)
        $deltaDc = $avgDc - $baseDc
        if ($deltaP95 -gt 2.5 -or $deltaDc -gt 150) { [void]$flags.Add('PERF_REGRESSION') }
    }

    return [ordered]@{
        schema = 'zombera-godot-perf-pulse/1'
        utc = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
        ok = ($count -gt 0)
        port = $PortNum
        durationSec = $DurSec
        sampleCount = $count
        avgFps = $avgFps
        minFps = $minFps
        p95FrameMs = $p95Ms
        drawCalls = $avgDc
        vramMb = $avgVram
        simStepMs = $avgSim
        hasBaseline = $hasBaseline
        deltaP95FrameMs = $deltaP95
        deltaDrawCalls = $deltaDc
        regression = ($flags.Contains('PERF_REGRESSION'))
        flags = @($flags.ToArray())
    }
}

function Append-HistoryJsonl {
    param([string]$Path, [System.Collections.IDictionary]$Record)
    if ([string]::IsNullOrWhiteSpace($Path)) { return }
    $parent = Split-Path -Parent $Path
    if ($parent -and -not (Test-Path -LiteralPath $parent)) {
        New-Item -ItemType Directory -Force -Path $parent | Out-Null
    }
    $line = ($Record | ConvertTo-Json -Compress) + "`n"
    [System.IO.File]::AppendAllText($Path, $line, $utf8NoBom)
}

function Invoke-PerfPulseSelfTest {
    $tmpPath = Join-Path $env:TEMP ("zombera-perfpulse-selftest-" + [Guid]::NewGuid().ToString('N').Substring(0, 8) + ".jsonl")
    try {
        $baseSamples = @()
        for ($i = 0; $i -lt 20; $i++) {
            $baseSamples += [pscustomobject]@{
                fps = 60.0 - ($i % 3) * 0.5
                frameMs = 16.4 + ($i % 4) * 0.2
                drawCalls = 820 + ($i % 5) * 4
                vramMb = 1420.5
                simStepMs = 0.31
            }
        }
        $baseRec = Compute-PerfSummary -Samples $baseSamples -Baseline $null -PortNum 0 -DurSec 10
        Append-HistoryJsonl -Path $tmpPath -Record $baseRec

        $loadedBase = Read-LastBaseline -Path $tmpPath
        $regSamples = @()
        for ($i = 0; $i -lt 20; $i++) {
            $regSamples += [pscustomobject]@{
                fps = 46.0 - ($i % 3) * 0.5
                frameMs = 20.8 + ($i % 4) * 0.3
                drawCalls = 1040 + ($i % 5) * 4
                vramMb = 1510.0
                simStepMs = 0.48
            }
        }
        $regRec = Compute-PerfSummary -Samples $regSamples -Baseline $loadedBase -PortNum 0 -DurSec 10
        Append-HistoryJsonl -Path $tmpPath -Record $regRec

        $baseOk = ($baseRec.ok -and -not $baseRec.regression -and $baseRec.sampleCount -eq 20 -and $baseRec.p95FrameMs -gt 16.0)
        $regOk = ($regRec.ok -and $regRec.hasBaseline -and $regRec.regression -and ($regRec.flags -contains 'PERF_REGRESSION') -and $regRec.deltaP95FrameMs -gt 2.5 -and $regRec.deltaDrawCalls -gt 150)
        $linesCount = ([System.IO.File]::ReadAllLines($tmpPath)).Count
        $pass = ($baseOk -and $regOk -and $linesCount -eq 2)

        [ordered]@{
            ok = $pass
            selfTest = $true
            baselineOk = $baseOk
            regressionDetectOk = $regOk
            jsonlLines = $linesCount
            baselineP95FrameMs = $baseRec.p95FrameMs
            regressedP95FrameMs = $regRec.p95FrameMs
            deltaP95FrameMs = $regRec.deltaP95FrameMs
            deltaDrawCalls = $regRec.deltaDrawCalls
            flags = $regRec.flags
        } | ConvertTo-Json -Compress
        if (-not $pass) { exit 1 }
    }
    finally {
        if (Test-Path -LiteralPath $tmpPath) { Remove-Item -LiteralPath $tmpPath -Force -ErrorAction SilentlyContinue }
    }
}

if ($SelfTest) {
    Invoke-PerfPulseSelfTest
    exit 0
}

$targetSamples = [Math]::Max(1, [int][Math]::Round($DurationSec * 2.0))
$url = "http://127.0.0.1:$Port/state"
$samples = New-Object System.Collections.ArrayList
$sw = [System.Diagnostics.Stopwatch]::StartNew()

for ($i = 0; $i -lt $targetSamples; $i++) {
    $iterStart = $sw.ElapsedMilliseconds
    try {
        $resp = Invoke-RestMethod -Uri $url -Method Get -TimeoutSec 2
        if ($null -ne $resp -and $resp.ok) { [void]$samples.Add($resp) }
    }
    catch {}

    if ($i + 1 -lt $targetSamples) {
        $elapsed = $sw.ElapsedMilliseconds - $iterStart
        $sleepMs = 500 - [int]$elapsed
        if ($sleepMs -gt 10) { Start-Sleep -Milliseconds $sleepMs }
    }
}

if ($samples.Count -eq 0) {
    [ordered]@{
        ok = $false
        port = $Port
        durationSec = $DurationSec
        sampleCount = 0
        error = "No /state responses received from $url"
    } | ConvertTo-Json -Compress
    exit 1
}

$baseline = Read-LastBaseline -Path $HistoryPath
$summary = Compute-PerfSummary -Samples $samples.ToArray() -Baseline $baseline -PortNum $Port -DurSec $DurationSec
Append-HistoryJsonl -Path $HistoryPath -Record $summary
$summary['historyPath'] = $HistoryPath
$summary | ConvertTo-Json -Compress
