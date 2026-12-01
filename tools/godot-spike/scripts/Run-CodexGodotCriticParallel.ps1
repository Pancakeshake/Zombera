<#
.SYNOPSIS
  4-Worker Parallel Codex Red-Pen Visual QA Critic (EXP-014 / EXP-026).
  Partitions round screenshots evenly across parallel `codex exec` workers, downscales
  temp upload copies to 1280px JPEG (q=92) with effort=medium (keeping native 2560x1440
  PNGs untouched for annotation), filters per-worker telemetry, and deterministically
  merges results into exact critique.json schema.
  Windows PowerShell 5.1 compatible.
#>
[CmdletBinding()]
param(
    [int]$Round = 0,
    [string]$RoundDir = '',
    [string]$PrevRoundDir = '',
    [string]$Model = 'gpt-6.2-astra',
    [ValidateSet('low', 'medium', 'high')][string]$Effort = 'medium',
    [int]$Gate = 3,
    [int]$Workers = 4,
    [string]$OutCritiquePath = '',
    [int]$UploadMaxWidth = 1280,
    [int]$UploadJpegQuality = 92,
    [int]$TimeoutSeconds = 180
)

$ErrorActionPreference = 'Stop'
$totalSw = [System.Diagnostics.Stopwatch]::StartNew()
$factory = 'A:\Zombera\artifacts\godot-factory\claude'
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)

$schemaPath = Join-Path $PSScriptRoot 'Qa\codex-godot-critic-schema.json'
if (-not (Test-Path -LiteralPath $schemaPath)) { $schemaPath = 'A:\ZomberaTemp\wt-godot-claude\tools\godot-spike\scripts\Qa\codex-godot-critic-schema.json' }
if (-not (Test-Path -LiteralPath $schemaPath)) { throw "Critic schema not found: $schemaPath" }

if ([string]::IsNullOrWhiteSpace($RoundDir)) {
    if ($Round -le 0) {
        $Round = Get-ChildItem -LiteralPath $factory -Directory -Filter 'round-*' |
            ForEach-Object { [int]($_.Name -replace '^round-', '') } | Sort-Object -Descending | Select-Object -First 1
    }
    $roundDirPath = Join-Path $factory ('round-{0:D2}' -f $Round)
} else { $roundDirPath = $RoundDir }

$images = @(Get-ChildItem -LiteralPath $roundDirPath -Filter '*.png' -File | Sort-Object Name)
if ($images.Count -eq 0) { throw "No PNGs in $roundDirPath" }
$targetCritiquePath = if (-not [string]::IsNullOrWhiteSpace($OutCritiquePath)) { $OutCritiquePath } else { Join-Path $roundDirPath 'critique.json' }

$codex = Get-ChildItem (Join-Path $env:LOCALAPPDATA 'OpenAI\Codex\bin\*\codex.exe') -ErrorAction SilentlyContinue |
    Sort-Object LastWriteTime -Descending | Select-Object -First 1 -ExpandProperty FullName
if (-not $codex) { $codex = (Get-Command codex -ErrorAction Stop).Source }

$telObj = $null
$telemetryPath = Join-Path $roundDirPath 'telemetry.json'
if (Test-Path -LiteralPath $telemetryPath) { try { $telObj = Get-Content -LiteralPath $telemetryPath -Raw | ConvertFrom-Json } catch {} }

# EXP-032 Upgrade #4: Delta-Anchored Critic — auto-discover previous gate-3-r<N-1> critique.json when omitted
$resolvedPrevDir = ''; $prevRoundTag = ''; $prevScoreByImg = @{}; $prevDefsByImg = @{}
if (-not [string]::IsNullOrWhiteSpace($PrevRoundDir) -and (Test-Path -LiteralPath (Join-Path $PrevRoundDir 'critique.json'))) {
    $resolvedPrevDir = $PrevRoundDir
} else {
    $leaf = Split-Path -Leaf $roundDirPath
    $parentDir = Split-Path -Parent $roundDirPath
    $mPrev = [regex]::Match($leaf, '^(gate-3-r)(\d+)$')
    if ($mPrev.Success -and $parentDir) {
        $curNum = [int]$mPrev.Groups[2].Value
        for ($n = $curNum - 1; $n -ge 1; $n--) {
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
$deltaAnchored = ($prevScoreByImg.Count -gt 0)

function Build-WorkerDeltaContext([string[]]$shotFiles) {
    if (-not $deltaAnchored) { return '' }
    $lines = New-Object System.Collections.ArrayList
    foreach ($sf in $shotFiles) {
        if (-not $prevScoreByImg.ContainsKey($sf) -and -not $prevDefsByImg.ContainsKey($sf)) { continue }
        $scTxt = if ($prevScoreByImg.ContainsKey($sf)) { "prevScore=$($prevScoreByImg[$sf].score)/100" } else { 'prevScore=n/a' }
        $defTxt = if ($prevDefsByImg.ContainsKey($sf)) { ($prevDefsByImg[$sf].ToArray() -join '; ') } else { 'none listed' }
        [void]$lines.Add("- ${sf}: $scTxt | prior defects: $defTxt")
    }
    if ($lines.Count -eq 0) { return '' }
    return "`n## Prior Round Baseline ($prevRoundTag)`n" + ($lines -join "`n") + "`n"
}

function Quote-Arg([string]$a) { if ($a -match '[\s"]') { return '"' + ($a -replace '"', '\"') + '"' }; return $a }
function Clamp-Int([int]$v, [int]$lo, [int]$hi) { if ($v -lt $lo) { return $lo }; if ($v -gt $hi) { return $hi }; return $v }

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

$wCount = Clamp-Int $Workers 1 $images.Count
$batches = New-Object System.Collections.ArrayList
$baseSize = [int][math]::Floor($images.Count / $wCount); $rem = $images.Count % $wCount; $cursor = 0
for ($w = 0; $w -lt $wCount; $w++) {
    $take = $baseSize + $(if ($w -lt $rem) { 1 } else { 0 })
    [void]$batches.Add(@($images[$cursor..($cursor + $take - 1)]))
    $cursor += $take
}

$passScore = if ($Gate -ge 3) { 85 } else { 70 }
$tempBase = if ($env:LOCALAPPDATA -and (Test-Path -LiteralPath (Join-Path $env:LOCALAPPDATA 'Temp'))) { Join-Path $env:LOCALAPPDATA 'Temp' } else { [System.IO.Path]::GetTempPath() }
$scratchDir = Join-Path $tempBase ("codex-godot-par-" + [Guid]::NewGuid().ToString('N').Substring(0, 10))
$emptyCwd = Join-Path $scratchDir 'cwd'
New-Item -ItemType Directory -Force -Path $emptyCwd | Out-Null
$jobs = New-Object System.Collections.ArrayList

# Optional parallel JPEG downscaling of temp upload copies (EXP-026; native 2560x1440 PNGs stay untouched!)
$attachByName = @{}; $canonByStem = @{}; $prepUploadMs = 0; $uploadBytesTotal = 0L
foreach ($im in $images) {
    $attachByName[$im.Name] = $im.FullName
    $canonByStem[[System.IO.Path]::GetFileNameWithoutExtension($im.Name)] = $im.Name
    $uploadBytesTotal += $im.Length
}
if ($UploadMaxWidth -gt 0) {
    $prepSw = [System.Diagnostics.Stopwatch]::StartNew()
    $uploadDir = Join-Path $scratchDir 'upload'
    New-Item -ItemType Directory -Force -Path $uploadDir | Out-Null
    Add-Type -AssemblyName System.Drawing
    $cacheDir = Join-Path $tempBase 'zombera-annotator'
    New-Item -ItemType Directory -Force -Path $cacheDir | Out-Null
    $dsDll = Join-Path $cacheDir 'zombera-godot-downscaler-v1.dll'
    if (-not ([System.Management.Automation.PSTypeName]'ZomberaDownscaler').Type) {
        if (Test-Path -LiteralPath $dsDll) { try { Add-Type -Path $dsDll } catch { Remove-Item -LiteralPath $dsDll -Force -ErrorAction SilentlyContinue } }
        if (-not ([System.Management.Automation.PSTypeName]'ZomberaDownscaler').Type) {
            $dsCs = @'
using System; using System.Drawing; using System.Drawing.Drawing2D; using System.Drawing.Imaging; using System.Linq; using System.Threading.Tasks;
public static class ZomberaDownscaler {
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
}
'@
            $tmpDll = Join-Path $cacheDir ("ds-" + [Guid]::NewGuid().ToString('N').Substring(0, 8) + ".dll")
            $prevT = $env:TEMP; $prevTmp = $env:TMP
            try { $env:TEMP = $cacheDir; $env:TMP = $cacheDir; Add-Type -TypeDefinition $dsCs -ReferencedAssemblies @('System.Drawing.dll', 'System.Core.dll') -OutputAssembly $tmpDll -ErrorAction Stop }
            finally { $env:TEMP = $prevT; $env:TMP = $prevTmp }
            try { if (-not (Test-Path -LiteralPath $dsDll)) { Copy-Item -LiteralPath $tmpDll -Destination $dsDll -Force -ErrorAction SilentlyContinue } } catch {}
            $loadDll = if (Test-Path -LiteralPath $dsDll) { $dsDll } else { $tmpDll }
            Add-Type -Path $loadDll
            Remove-Item -LiteralPath $tmpDll -Force -ErrorAction SilentlyContinue
        }
    }
    $srcArr = [string[]]@($images | ForEach-Object { $_.FullName })
    $dstArr = [string[]]@($images | ForEach-Object { Join-Path $uploadDir ([System.IO.Path]::GetFileNameWithoutExtension($_.Name) + '.jpg') })
    [ZomberaDownscaler]::ResizeJpegAll($srcArr, $dstArr, $UploadMaxWidth, [long](Clamp-Int $UploadJpegQuality 50 100))
    $uploadBytesTotal = 0L
    for ($k = 0; $k -lt $images.Count; $k++) {
        $attachByName[$images[$k].Name] = $dstArr[$k]
        $uploadBytesTotal += (Get-Item -LiteralPath $dstArr[$k]).Length
    }
    $prepSw.Stop(); $prepUploadMs = [int]$prepSw.ElapsedMilliseconds
}

try {
    for ($w = 0; $w -lt $batches.Count; $w++) {
        $batch = @($batches[$w])
        $shotFiles = @($batch | ForEach-Object { $_.Name })
        $manifest = ($shotFiles | ForEach-Object { "- $_" }) -join "`n"
        $telJson = Build-WorkerTelemetry $telObj $shotFiles
        $deltaBlock = Build-WorkerDeltaContext $shotFiles
        $deltaRule = if ($deltaBlock -ne '') { "`n6. DELTA ANCHOR: Compare directly against the prior round's listed score and defects for each shot; keep score stable (within +/-2 pts) unless a listed defect visibly improved, was fixed, or visibly regressed, and mention prior defect status in your shot verdict." } else { '' }
        $maxDefs = [math]::Max(3, $batch.Count * 2)

        $prompt = @"
You are an independent, strict visual QA critic for Zombera, a zombie-survival open world being ported
to Godot 4.7.2 Forward+ (D3D12, RX 6800 XT, 2560x1440). Judge it against a shipped AAA Unity URP game.
Inspect ONLY the $($batch.Count) attached screenshot(s) directly via vision - do NOT run shell commands or read files.
File names indicate each shot's purpose:
01 day overview, 02 street close-up, 03 commercial car park, 04 interior cutaway, 05 combat action,
06 golden hour, 07 storm rain, 08 night with a 260-zombie horde.

Hunt for real, fixable defects: terrain/road seams, floating or buried buildings, z-fighting, missing or
repeated buildings, empty streets, shadow acne or peter-panning, blown or crushed exposure, flat lighting,
missing fog/rain/night lights, placeholder boxes or capsules, missing actors, frame-time spikes.
Lane a-* is Track A (world, buildings, lighting, rendering); lane b-* is Track B (actors, combat, interiors, UI).

RULES:
1. Return ONLY JSON matching the schema.
2. 'image' is the exact attached file name. 'bboxNorm1000' is [x1,y1,x2,y2] in 0..1000 tightly around the defect.
3. Report 2-$maxDefs highest-impact real defects across ONLY the attached screenshot(s). Do not invent defects in clean images.
4. Score every attached shot 0-100 in shotScores, and set overallScore to their mean.
5. readyForGate is true only with 0 critical defects and overallScore >= $passScore.$deltaRule

## Attached screenshots (in attachment order)
$manifest$deltaBlock
## Telemetry (overall + assigned shots)
``````json
$telJson
``````
"@

        $outJson = Join-Path $scratchDir ("worker-{0}.json" -f $w)
        $argList = New-Object System.Collections.ArrayList
        foreach ($a in @('exec', '--skip-git-repo-check', '--ephemeral', '--ignore-user-config', '--ignore-rules',
            '-C', $emptyCwd, '-s', 'read-only', '-c', 'approval_policy=never', '-c', 'project_doc_max_bytes=0',
            '-c', "model_reasoning_effort=$Effort", '-m', $Model, '--output-schema', $schemaPath, '-o', $outJson)) { [void]$argList.Add($a) }
        foreach ($img in $batch) { [void]$argList.Add('-i'); [void]$argList.Add($attachByName[$img.Name]) }
        [void]$argList.Add('-')

        $psi = New-Object System.Diagnostics.ProcessStartInfo
        $psi.FileName = $codex
        $psi.Arguments = (($argList.ToArray() | ForEach-Object { Quote-Arg $_ }) -join ' ')
        $psi.WorkingDirectory = $emptyCwd
        $psi.UseShellExecute = $false; $psi.CreateNoWindow = $true
        $psi.RedirectStandardInput = $true; $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true
        $psi.StandardOutputEncoding = $utf8NoBom; $psi.StandardErrorEncoding = $utf8NoBom

        $proc = New-Object System.Diagnostics.Process; $proc.StartInfo = $psi
        $swW = [System.Diagnostics.Stopwatch]::StartNew()
        [void]$proc.Start()
        $proc.StandardInput.Write($prompt); $proc.StandardInput.Close()
        [void]$jobs.Add([pscustomobject]@{
            Index = $w; Proc = $proc; OutJson = $outJson; Sw = $swW; ElapsedMs = 0
            OutTask = $proc.StandardOutput.ReadToEndAsync(); ErrTask = $proc.StandardError.ReadToEndAsync(); Files = $shotFiles
        })
    }

    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    while ($true) {
        $pending = 0
        foreach ($j in $jobs) {
            if ($j.Proc.HasExited) { if ($j.Sw.IsRunning) { $j.Sw.Stop(); $j.ElapsedMs = [int]$j.Sw.ElapsedMilliseconds } }
            else { $pending++ }
        }
        if ($pending -eq 0) { break }
        if ((Get-Date) -ge $deadline) { throw "Parallel Codex critic timed out after ${TimeoutSeconds}s ($pending worker(s) still active)" }
        Start-Sleep -Milliseconds 100
    }

    $shotMap = @{}; $allDefects = New-Object System.Collections.ArrayList; $workerTimes = New-Object System.Collections.ArrayList
    foreach ($j in $jobs) {
        $j.Proc.WaitForExit()
        if ($j.Sw.IsRunning) { $j.Sw.Stop(); $j.ElapsedMs = [int]$j.Sw.ElapsedMilliseconds }
        [void]$workerTimes.Add($j.ElapsedMs)
        $errTxt = ''; try { $errTxt = $j.ErrTask.GetAwaiter().GetResult() } catch {}
        if ($j.Proc.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $j.OutJson) -or (Get-Item -LiteralPath $j.OutJson).Length -lt 10) {
            throw "Parallel worker $($j.Index) ($($j.Files -join ',')) failed (exit=$($j.Proc.ExitCode)): $errTxt"
        }
        $wj = Get-Content -LiteralPath $j.OutJson -Raw -Encoding UTF8 | ConvertFrom-Json
        foreach ($ss in @($wj.shotScores)) {
            if ($null -eq $ss -or [string]::IsNullOrWhiteSpace($ss.image)) { continue }
            $stem = [System.IO.Path]::GetFileNameWithoutExtension([string]$ss.image)
            $imgKey = if ($canonByStem.ContainsKey($stem)) { $canonByStem[$stem] } else { [string]$ss.image }
            $shotMap[$imgKey] = [ordered]@{ image = $imgKey; score = (Clamp-Int ([int]$ss.score) 0 100); verdict = [string]$ss.verdict }
        }
        foreach ($df in @($wj.defects)) {
            if ($null -eq $df -or [string]::IsNullOrWhiteSpace($df.image)) { continue }
            $stem = [System.IO.Path]::GetFileNameWithoutExtension([string]$df.image)
            $imgKey = if ($canonByStem.ContainsKey($stem)) { $canonByStem[$stem] } else { [string]$df.image }
            $sev = ([string]$df.severity).Trim().ToLowerInvariant()
            $rank = if ($sev -eq 'critical') { 0 } elseif ($sev -eq 'major') { 1 } else { 2 }
            $bb = @($df.bboxNorm1000 | ForEach-Object { Clamp-Int ([int]$_) 0 1000 })
            if ($bb.Count -ne 4) { $bb = @(0, 0, 1000, 1000) }
            [void]$allDefects.Add([pscustomobject]@{
                Rank = $rank; Image = $imgKey; Severity = $sev; Lane = [string]$df.lane
                Bbox = $bb; Title = [string]$df.title; Detail = [string]$df.detail; Fix = [string]$df.suggestedFix
            })
        }
    }

    $mergedShots = @($shotMap.Keys | Sort-Object | ForEach-Object { $shotMap[$_] })
    if ($mergedShots.Count -eq 0) { throw "Parallel critic produced 0 shotScores" }

    $sortedDefs = @($allDefects | Sort-Object Image, Rank, Title)
    $selectedDefs = New-Object System.Collections.ArrayList
    foreach ($d in @($sortedDefs | Where-Object { $_.Rank -le 1 })) { [void]$selectedDefs.Add($d) }
    foreach ($d in @($sortedDefs | Where-Object { $_.Rank -gt 1 })) { if ($selectedDefs.Count -ge 14) { break }; [void]$selectedDefs.Add($d) }

    $finalDefects = New-Object System.Collections.ArrayList; $defId = 0
    foreach ($d in @($selectedDefs | Sort-Object Image, Rank, Title)) {
        $defId++
        [void]$finalDefects.Add([ordered]@{
            id = $defId; image = $d.Image; severity = $d.Severity; lane = $d.Lane
            bboxNorm1000 = $d.Bbox; title = $d.Title; detail = $d.Detail; suggestedFix = $d.Fix
        })
    }

    $avgScore = [int][math]::Round(($mergedShots | ForEach-Object { $_.score } | Measure-Object -Average).Average)
    $nCrit = @($finalDefects | Where-Object { $_.severity -eq 'critical' }).Count
    $nMaj  = @($finalDefects | Where-Object { $_.severity -eq 'major' }).Count
    $nMin  = @($finalDefects | Where-Object { $_.severity -eq 'minor' }).Count
    $ready = ($nCrit -eq 0 -and $avgScore -ge $passScore)

    $worst = $mergedShots | Sort-Object { $_.score } | Select-Object -First 1
    $best  = $mergedShots | Sort-Object { $_.score } -Descending | Select-Object -First 1
    $perfClause = if ($null -ne $telObj) { " Perf: $([math]::Round([double]$telObj.avgFps, 1)) avg / $([math]::Round([double]$telObj.onePctLowFps, 1)) 1% low FPS." } else { '' }
    $gateVerb = if ($ready) { "Pass Gate $Gate." } else { "Hold Gate $Gate." }
    $summary = "$gateVerb Score $avgScore/100 ($nCrit critical, $nMaj major, $nMin minor across $($mergedShots.Count) shots).$perfClause Weakest: $($worst.image) ($($worst.score)) - $($worst.verdict) Strongest: $($best.image) ($($best.score))."

    $merged = [ordered]@{ overallScore = $avgScore; readyForGate = $ready; summary = $summary; shotScores = $mergedShots; defects = @($finalDefects.ToArray()) }
    $outParent = Split-Path -Parent $targetCritiquePath
    if ($outParent -and -not (Test-Path -LiteralPath $outParent)) { New-Item -ItemType Directory -Force -Path $outParent | Out-Null }
    [System.IO.File]::WriteAllText($targetCritiquePath, ($merged | ConvertTo-Json -Depth 6), $utf8NoBom)

    $totalSw.Stop()
    [ordered]@{
        ok = $true; round = $Round; roundDir = $roundDirPath; critiquePath = $targetCritiquePath
        deltaAnchored = $deltaAnchored; prevRoundDir = $resolvedPrevDir; prevRoundTag = $prevRoundTag
        model = $Model; effort = $Effort; workers = $wCount; uploadMaxWidth = $UploadMaxWidth; prepUploadMs = $prepUploadMs; uploadKb = [math]::Round($uploadBytesTotal / 1024.0, 1)
        elapsedMs = [int]$totalSw.ElapsedMilliseconds; workerTimesMs = @($workerTimes.ToArray()); shotCount = $mergedShots.Count
        overallScore = $avgScore; readyForGate = $ready; critical = $nCrit; major = $nMaj; minor = $nMin; summary = $summary
    } | ConvertTo-Json -Depth 4
} finally {
    foreach ($j in $jobs) {
        try { if (-not $j.Proc.HasExited) { Stop-Process -Id $j.Proc.Id -Force -ErrorAction SilentlyContinue } } catch {}
        try { $j.Proc.Dispose() } catch {}
    }
    try { Start-Sleep -Milliseconds 100; if (Test-Path -LiteralPath $scratchDir) { [System.IO.Directory]::Delete($scratchDir, $true) } } catch {}
}
