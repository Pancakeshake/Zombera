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

function Build-WorkerTelemetry([object]$t, [string[]]$shotFiles) {
    if ($null -eq $t) { return '{}' }
    $subset = if ($null -ne $t.shots) { @($t.shots | Where-Object { $shotFiles -contains [string]$_.file }) } else { @() }
    return ([ordered]@{
        resolution = $t.resolution; driver = $t.driver; adapter = $t.adapter
        avgFps = $t.avgFps; onePctLowFps = $t.onePctLowFps; p95SimStepMs = $t.p95SimStepMs
        gpuP99Ms = $t.gpuP99Ms; vfxSpikeMs = $t.vfxSpikeMs; drawCalls = $t.drawCalls; vramMb = $t.vramMb
        shots = $subset
    } | ConvertTo-Json -Depth 5 -Compress)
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
    if (($NowMs - $rec.FirstMs) -lt 300) { return $false }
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
