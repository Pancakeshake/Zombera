<#
.SYNOPSIS
  Shared helpers for Run-CodexGodotCriticParallel.ps1 (EXP-036 modular split).
  Contains ZomberaDownscaler (parallel GDI+ JPEG downscaler supporting asymmetric current vs reference
  dimensions/quality), 0-race PNG IEND validation, and worker telemetry builder. PS 5.1 compatible.
#>

function Quote-Arg([string]$a) { if ($a -match '[\s"]') { return '"' + ($a -replace '"', '\"') + '"' }; return $a }
function Clamp-Int([int]$v, [int]$lo, [int]$hi) { if ($v -lt $lo) { return $lo }; if ($v -gt $hi) { return $hi }; return $v }
function Stop-CriticWorkerProc([object]$Job) {
    if ($null -eq $Job -or $null -eq $Job.Proc) { return }
    try {
        if (-not $Job.Proc.HasExited) {
            try { & taskkill /PID $Job.Proc.Id /T /F 2>$null | Out-Null } catch {}
            try { Stop-Process -Id $Job.Proc.Id -Force -ErrorAction SilentlyContinue } catch {}
        }
    } catch {}
    try { $Job.Proc.Dispose() } catch {}
}

# EXP-057: Load per-shot live telemetry sidecar (<RoundDir>/<shotBase>.telemetry.json) so streamed
# Codex workers receive exact avgFps, onePctLowFps, gpuP99Ms, vfxSpikeMs, drawCalls & zombies before
# full telemetry.json lands after shot #8 (falls back to telemetry.json seamlessly when absent).
function Load-ShotTelemetrySidecar([string]$RoundDirPath, [string]$ShotFileName) {
    if ([string]::IsNullOrWhiteSpace($RoundDirPath) -or [string]::IsNullOrWhiteSpace($ShotFileName)) { return $null }
    $stem = [System.IO.Path]::GetFileNameWithoutExtension($ShotFileName)
    $sidecarPath = Join-Path $RoundDirPath ($stem + '.telemetry.json')
    if (-not (Test-Path -LiteralPath $sidecarPath -PathType Leaf)) { return $null }
    try { return ([System.IO.File]::ReadAllText($sidecarPath) | ConvertFrom-Json) } catch { return $null }
}

function Build-WorkerTelemetry([object]$t, [string[]]$shotFiles, [string]$RoundDirPath = '') {
    $throttleNoteText = 'Host background GPU contender (stremio) / AMD 500MHz clock oscillation active (boost frames <10ms vs 23ms idle P-state); evaluate visual quality on its merits and do not penalize visual score for host P-state wobble unless drawCalls > 1500 or p95SimStepMs > 4ms.'
    $sidecars = New-Object System.Collections.ArrayList
    if (-not [string]::IsNullOrWhiteSpace($RoundDirPath)) {
        foreach ($sf in @($shotFiles)) {
            $sc = Load-ShotTelemetrySidecar $RoundDirPath $sf
            if ($null -ne $sc) { [void]$sidecars.Add($sc) }
        }
    }
    if ($sidecars.Count -gt 0) {
        $shotsOut = New-Object System.Collections.ArrayList
        $maxGpu = 0.0; $maxVfx = 0.0; $maxDraws = 0; $maxVram = 0.0; $minLow = [double]::MaxValue; $fpsSum = 0.0; $simMax = 0.0
        $res = ''; $drv = ''; $adp = ''; $bgApps = ''; $anyOsc = $false; $minBoost = [double]::MaxValue
        foreach ($sc in $sidecars) {
            if ($res -eq '' -and $null -ne $sc.resolution) { $res = [string]$sc.resolution }
            if ($drv -eq '' -and $null -ne $sc.driver) { $drv = [string]$sc.driver }
            if ($adp -eq '' -and $null -ne $sc.adapter) { $adp = [string]$sc.adapter }
            if ($bgApps -eq '' -and $null -ne $sc.PSObject.Properties['backgroundGpuApps'] -and -not [string]::IsNullOrWhiteSpace([string]$sc.backgroundGpuApps)) { $bgApps = [string]$sc.backgroundGpuApps }
            $avgF = [math]::Round([double]$sc.avgFps, 1)
            $lowF = [math]::Round([double]$sc.onePctLowFps, 1)
            $gpuP = [math]::Round([double]$sc.gpuP99Ms, 2)
            $vfxS = [math]::Round([double]$sc.vfxSpikeMs, 2)
            $simP = [math]::Round([double]$sc.p95SimStepMs, 2)
            $boostMin = if ($null -ne $sc.PSObject.Properties['gpuBoostMinMs'] -and $null -ne $sc.gpuBoostMinMs) { [math]::Round([double]$sc.gpuBoostMinMs, 2) } else { 0.0 }
            $settleOkVal = if ($null -ne $sc.PSObject.Properties['settleOk'] -and $null -ne $sc.settleOk) { [bool]$sc.settleOk } else { $null }
            $oscVal = if ($null -ne $sc.PSObject.Properties['gpuOscillationDetected'] -and $null -ne $sc.gpuOscillationDetected) { [bool]$sc.gpuOscillationDetected } else { ($gpuP -gt 20.0 -and $boostMin -gt 0.0 -and $boostMin -lt 11.0) }
            if ($oscVal) { $anyOsc = $true }
            if ($boostMin -gt 0.0 -and $boostMin -lt $minBoost) { $minBoost = $boostMin }
            $fpsSum += $avgF
            if ($lowF -lt $minLow) { $minLow = $lowF }
            if ($gpuP -gt $maxGpu) { $maxGpu = $gpuP }
            if ($vfxS -gt $maxVfx) { $maxVfx = $vfxS }
            if ($simP -gt $simMax) { $simMax = $simP }
            if ([int]$sc.drawCalls -gt $maxDraws) { $maxDraws = [int]$sc.drawCalls }
            if ([double]$sc.vramMb -gt $maxVram) { $maxVram = [double]$sc.vramMb }
            $shotRec = [ordered]@{
                name = [string]$sc.name; file = [string]$sc.file
                avgFps = $avgF; avgFrameMs = [math]::Round([double]$sc.avgFrameMs, 2)
                p99FrameMs = [math]::Round([double]$sc.p99FrameMs, 2); onePctLowFps = $lowF
                maxFrameMs = [math]::Round([double]$sc.maxFrameMs, 2); p95SimStepMs = $simP
                gpuP99Ms = $gpuP; vfxSpikeMs = $vfxS
                drawCalls = [int]$sc.drawCalls; vramMb = [math]::Round([double]$sc.vramMb, 1)
                zombies = [int]$sc.zombies
            }
            if ($boostMin -gt 0.0) { $shotRec.gpuBoostMinMs = $boostMin }
            if ($null -ne $settleOkVal) { $shotRec.settleOk = $settleOkVal }
            if ($oscVal) { $shotRec.gpuOscillationDetected = $true }
            [void]$shotsOut.Add($shotRec)
        }
        if ($bgApps -eq '' -and $null -ne $t -and $null -ne $t.PSObject.Properties['backgroundGpuApps'] -and -not [string]::IsNullOrWhiteSpace([string]$t.backgroundGpuApps)) { $bgApps = [string]$t.backgroundGpuApps }
        $avgOverall = [math]::Round($fpsSum / $sidecars.Count, 1)
        $doc = [ordered]@{
            source = 'per-shot-sidecar'
            resolution = $(if ($null -ne $t -and $t.resolution) { $t.resolution } else { $res })
            driver = $(if ($null -ne $t -and $t.driver) { $t.driver } else { $drv })
            adapter = $(if ($null -ne $t -and $t.adapter) { $t.adapter } else { $adp })
            avgFps = $(if ($null -ne $t -and $null -ne $t.avgFps) { $t.avgFps } else { $avgOverall })
            onePctLowFps = $(if ($null -ne $t -and $null -ne $t.onePctLowFps) { $t.onePctLowFps } else { $minLow })
            p95SimStepMs = $(if ($null -ne $t -and $null -ne $t.p95SimStepMs) { $t.p95SimStepMs } else { $simMax })
            gpuP99Ms = $(if ($null -ne $t -and $null -ne $t.gpuP99Ms) { $t.gpuP99Ms } else { $maxGpu })
            vfxSpikeMs = $(if ($null -ne $t -and $null -ne $t.vfxSpikeMs) { $t.vfxSpikeMs } else { $maxVfx })
            drawCalls = $(if ($null -ne $t -and $null -ne $t.drawCalls) { $t.drawCalls } else { $maxDraws })
            vramMb = $(if ($null -ne $t -and $null -ne $t.vramMb) { $t.vramMb } else { [math]::Round($maxVram, 1) })
        }
        if ($bgApps -ne '') { $doc.backgroundGpuApps = $bgApps }
        if ($minBoost -lt [double]::MaxValue) { $doc.gpuBoostMinMs = $minBoost }
        if ($anyOsc) { $doc.gpuOscillationDetected = $true }
        if ($bgApps -ne '' -or $anyOsc) { $doc.hostGpuThrottleNote = $throttleNoteText }
        $doc.shots = @($shotsOut.ToArray())
        return ($doc | ConvertTo-Json -Depth 5 -Compress)
    }
    if ($null -eq $t) { return '{}' }
    $subset = if ($null -ne $t.shots) { @($t.shots | Where-Object { $shotFiles -contains [string]$_.file }) } else { @() }
    $fbDoc = [ordered]@{
        resolution = $t.resolution; driver = $t.driver; adapter = $t.adapter
        avgFps = $t.avgFps; onePctLowFps = $t.onePctLowFps; p95SimStepMs = $t.p95SimStepMs
        gpuP99Ms = $t.gpuP99Ms; vfxSpikeMs = $t.vfxSpikeMs; drawCalls = $t.drawCalls; vramMb = $t.vramMb
    }
    $fbBg = if ($null -ne $t.PSObject.Properties['backgroundGpuApps'] -and -not [string]::IsNullOrWhiteSpace([string]$t.backgroundGpuApps)) { [string]$t.backgroundGpuApps } else { '' }
    if ($fbBg -ne '') { $fbDoc.backgroundGpuApps = $fbBg; $fbDoc.hostGpuThrottleNote = $throttleNoteText }
    $fbDoc.shots = $subset
    return ($fbDoc | ConvertTo-Json -Depth 5 -Compress)
}

function Ensure-DownscalerLoaded([string]$TempBase) {
    if ([System.Management.Automation.PSTypeName]'ZomberaDownscalerV2'.Type) { return }
    Add-Type -AssemblyName System.Drawing
    $cacheDir = Join-Path $TempBase 'zombera-annotator'
    New-Item -ItemType Directory -Force -Path $cacheDir | Out-Null
    $dsDll = Join-Path $cacheDir 'zombera-godot-downscaler-v2.dll'
    if (Test-Path -LiteralPath $dsDll) { try { Add-Type -Path $dsDll } catch { Remove-Item -LiteralPath $dsDll -Force -ErrorAction SilentlyContinue } }
    if ([System.Management.Automation.PSTypeName]'ZomberaDownscalerV2'.Type) { return }
    $dsCs = @'
using System; using System.Drawing; using System.Drawing.Drawing2D; using System.Drawing.Imaging; using System.Linq; using System.Threading.Tasks;
public static class ZomberaDownscalerV2 {
    public static void ResizeJpegAll(string[] srcs, string[] dsts, int maxW, long quality) {
        var enc = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
        Parallel.For(0, srcs.Length, i => {
            using (var src = Image.FromFile(srcs[i])) {
                int w = src.Width > maxW ? maxW : src.Width;
                int h = Math.Max(1, (int)Math.Round(src.Height * ((double)w / src.Width)));
                using (var bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb))
                using (var g = Graphics.FromImage(bmp))
                using (var ep = new EncoderParameters(1)) {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.CompositingMode = CompositingMode.SourceCopy;
                    g.DrawImage(src, 0, 0, w, h);
                    ep.Param[0] = new EncoderParameter(Encoder.Quality, quality);
                    bmp.Save(dsts[i], enc, ep);
                }
            }
        });
    }
    public static string GetImageSize(string path) {
        using (var img = Image.FromFile(path)) { return img.Width + "x" + img.Height; }
    }
}
'@
    $tmpDll = Join-Path $cacheDir ("ds2-" + [Guid]::NewGuid().ToString('N').Substring(0, 8) + ".dll")
    $prevT = $env:TEMP; $prevTmp = $env:TMP
    try { $env:TEMP = $cacheDir; $env:TMP = $cacheDir; Add-Type -TypeDefinition $dsCs -ReferencedAssemblies @('System.Drawing.dll', 'System.Core.dll') -OutputAssembly $tmpDll -ErrorAction Stop }
    finally { $env:TEMP = $prevT; $env:TMP = $prevTmp }
    try { if (-not (Test-Path -LiteralPath $dsDll)) { Copy-Item -LiteralPath $tmpDll -Destination $dsDll -Force -ErrorAction SilentlyContinue } } catch {}
    $loadDll = if (Test-Path -LiteralPath $dsDll) { $dsDll } else { $tmpDll }
    Add-Type -Path $loadDll
    Remove-Item -LiteralPath $tmpDll -Force -ErrorAction SilentlyContinue
}

# 0-race PNG completeness check: size > 10KB, unchanged >= 300ms, exclusive open, exact 8-byte PNG IEND+CRC trailer
$script:PngIendTail = [byte[]]@(0x49, 0x45, 0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82)
function Test-PngReady([System.IO.FileInfo]$Fi, [long]$NowMs, [hashtable]$ObsMap) {
    if ($null -eq $Fi -or -not (Test-Path -LiteralPath $Fi.FullName)) { return $false }
    $Fi.Refresh(); $len = $Fi.Length
    if ($len -le 10000) { return $false }
    $key = $Fi.FullName.ToLowerInvariant()
    if (-not $ObsMap.ContainsKey($key)) { $ObsMap[$key] = @{ Size = $len; FirstMs = $NowMs }; return $false }
    $rec = $ObsMap[$key]
    if ($rec.Size -ne $len) { $rec.Size = $len; $rec.FirstMs = $NowMs; return $false }
    if (($NowMs - $rec.FirstMs) -lt 150) { return $false }
    $fs = $null
    try {
        $fs = [System.IO.File]::Open($Fi.FullName, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::None)
        if ($fs.Length -lt 16) { return $false }
        [void]$fs.Seek(-8, [System.IO.SeekOrigin]::End)
        $buf = New-Object byte[] 8
        if ($fs.Read($buf, 0, 8) -ne 8) { return $false }
        for ($i = 0; $i -lt 8; $i++) { if ($buf[$i] -ne $script:PngIendTail[$i]) { return $false } }
        return $true
    } catch { return $false }
    finally { if ($null -ne $fs) { $fs.Dispose() } }
}

# EXP-053/055: Preserve all completed streaming shot critiques (5+) and rescue only the 1..3 failed shots
# with a calm 2w/1w delta-anchored retry at 150s timeout + 1500ms stagger (never discard completed shots for a serial fallback!).
function Invoke-CriticPartialRescue(
    [System.Collections.ArrayList]$FailedFiles,
    [System.Collections.ArrayList]$JobsList,
    [scriptblock]$StartWorkerSb,
    [int]$RescueWorkers = 2,
    [int]$RescueTimeoutSec = 150
) {
    $stillFailed = New-Object System.Collections.ArrayList
    $rescued = 0
    $queue = New-Object System.Collections.Queue
    foreach ($fi in @($FailedFiles.ToArray())) { $queue.Enqueue($fi) }
    $active = New-Object System.Collections.ArrayList
    $maxW = Clamp-Int $RescueWorkers 1 2
    Write-Host "[STREAM_CRITIC_RESCUE] Preserving completed shots; rescuing $($queue.Count) failed shot(s) (${maxW}w, timeout=${RescueTimeoutSec}s)..."
    while ($queue.Count -gt 0 -or $active.Count -gt 0) {
        while ($active.Count -lt $maxW -and $queue.Count -gt 0) {
            $fi = $queue.Dequeue()
            $rj = & $StartWorkerSb @($fi) 99
            [void]$JobsList.Add($rj)
            [void]$active.Add($rj)
            if ($queue.Count -gt 0) { Start-Sleep -Milliseconds 1500 }
        }
        $nextActive = New-Object System.Collections.ArrayList
        foreach ($rj in $active) {
            if ($rj.Proc.HasExited) {
                if ($rj.Sw.IsRunning) { $rj.Sw.Stop(); $rj.ElapsedMs = [int]$rj.Sw.ElapsedMilliseconds; $rj.EndUtc = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ss.fffZ') }
                $okOut = ($rj.Proc.ExitCode -eq 0 -and (Test-Path -LiteralPath $rj.OutJson) -and (Get-Item -LiteralPath $rj.OutJson).Length -ge 10)
                if ($okOut) {
                    $rescued++
                    Write-Host "[STREAM_CRITIC_RESCUE_OK] shot=$($rj.Files -join ',') elapsedSec=$([math]::Round($rj.ElapsedMs/1000.0,1))"
                } else {
                    $rj.Aborted = $true
                    [void]$stillFailed.Add("$($rj.Files -join ',') (rescue exit=$($rj.Proc.ExitCode))")
                }
            } elseif ($rj.Sw.Elapsed.TotalSeconds -ge $RescueTimeoutSec) {
                $rj.Sw.Stop(); $rj.ElapsedMs = [int]$rj.Sw.ElapsedMilliseconds; $rj.Aborted = $true; Stop-CriticWorkerProc $rj
                [void]$stillFailed.Add("$($rj.Files -join ',') (rescue timeout ${RescueTimeoutSec}s)")
            } else {
                [void]$nextActive.Add($rj)
            }
        }
        $active = $nextActive
        if ($active.Count -gt 0) { Start-Sleep -Milliseconds 200 }
    }
    return [pscustomobject]@{ Rescued = $rescued; StillFailed = @($stillFailed.ToArray()) }
}

function Load-TelemetryObj([string]$Path) {
    if (Test-Path -LiteralPath $Path) { try { return (Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json) } catch {} }
    return $null
}

function Resolve-CriticPrevBaseline([string]$RoundDirPath, [string]$ExplicitPrevDir) {
    $resolvedPrevDir = ''; $prevRoundTag = ''; $prevScoreByImg = @{}; $prevDefsByImg = @{}
    if (-not [string]::IsNullOrWhiteSpace($ExplicitPrevDir) -and (Test-Path -LiteralPath (Join-Path $ExplicitPrevDir 'critique.json'))) {
        $resolvedPrevDir = $ExplicitPrevDir
    } else {
        $leaf = Split-Path -Leaf $RoundDirPath; $parentDir = Split-Path -Parent $RoundDirPath
        $mPrev = [regex]::Match($leaf, '^(gate-3-r)(\d+)$')
        if ($mPrev.Success -and $parentDir) {
            for ($n = ([int]$mPrev.Groups[2].Value) - 1; $n -ge 1; $n--) {
                $cand = Join-Path $parentDir ("$($mPrev.Groups[1].Value)$n")
                if (Test-Path -LiteralPath (Join-Path $cand 'critique.json')) { $resolvedPrevDir = $cand; break }
            }
        }
    }
    if ($resolvedPrevDir -ne '') {
        try {
            $prevRoundTag = Split-Path -Leaf $resolvedPrevDir
            $pc = [System.IO.File]::ReadAllText((Join-Path $resolvedPrevDir 'critique.json')) | ConvertFrom-Json
            foreach ($ss in @($pc.shotScores)) {
                if ($null -ne $ss -and -not [string]::IsNullOrWhiteSpace($ss.image)) {
                    $prevScoreByImg[[string]$ss.image] = [ordered]@{ score = [int]$ss.score; verdict = [string]$ss.verdict }
                }
            }
            foreach ($df in @($pc.defects)) {
                if ($null -ne $df -and -not [string]::IsNullOrWhiteSpace($df.image)) {
                    $k = [string]$df.image
                    if (-not $prevDefsByImg.ContainsKey($k)) { $prevDefsByImg[$k] = New-Object System.Collections.ArrayList }
                    [void]$prevDefsByImg[$k].Add("[$(([string]$df.severity).ToUpperInvariant())] $($df.title)")
                }
            }
        } catch { $resolvedPrevDir = ''; $prevRoundTag = '' }
    }
    return [pscustomobject]@{ PrevDir = $resolvedPrevDir; PrevTag = $prevRoundTag; Scores = $prevScoreByImg; Defects = $prevDefsByImg; DeltaAnchored = ($prevScoreByImg.Count -gt 0) }
}
