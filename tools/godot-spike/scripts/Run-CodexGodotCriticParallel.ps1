<#
.SYNOPSIS
  Parallel & Streaming Codex Red-Pen Visual QA Critic (EXP-014 / EXP-026 / EXP-032 / EXP-033 / EXP-036).
  Supports synchronous batch mode (4 workers) and pipelined streaming mode (-CaptureDoneFile <path>,
  default 6 concurrent workers to eliminate Wave-2 queueing), 0-race PNG IEND validation compatible
  with atomic .tmp->.png saves, asymmetric JPEG upload downscaling (1280x720 q=92 current vs
  854x480 q=80 prior-round reference = 3.5x fewer ref vision tokens), delta-anchored comparison,
  and exact 5-key critique.json schema. Windows PowerShell 5.1 compatible.
#>
[CmdletBinding()]
param(
    [int]$Round = 0,
    [string]$RoundDir = '',
    [string]$PrevRoundDir = '',
    [string]$CaptureDoneFile = '',
    [int]$PollIntervalMs = 200,
    [int]$StreamWatchdogSeconds = 300,
    [string]$Model = 'gpt-6.2-astra',
    [ValidateSet('low', 'medium', 'high')][string]$Effort = 'low',
    [int]$Gate = 3,
    [int]$Workers = 4,
    [int]$StreamWorkers = 0,
    [string]$OutCritiquePath = '',
    [int]$UploadMaxWidth = 1280,
    [int]$UploadJpegQuality = 92,
    [int]$RefUploadMaxWidth = 854,
    [int]$RefUploadJpegQuality = 80,
    [bool]$AttachPrevImage = $true,
    [int]$TimeoutSeconds = 180,
    [int]$WorkerTimeoutSeconds = 55,
    [int]$MaxWorkerRetries = 1,
    [int]$LaunchStaggerMs = 750,
    [switch]$DryRun
)

$ErrorActionPreference = 'Stop'
$totalSw = [System.Diagnostics.Stopwatch]::StartNew()
. (Join-Path $PSScriptRoot 'GodotCriticHelpers.ps1')

$factory = 'A:\Zombera\artifacts\godot-factory\claude'
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
$streamMode = (-not [string]::IsNullOrWhiteSpace($CaptureDoneFile))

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
if (-not (Test-Path -LiteralPath $roundDirPath)) { New-Item -ItemType Directory -Force -Path $roundDirPath | Out-Null }

$targetCritiquePath = if (-not [string]::IsNullOrWhiteSpace($OutCritiquePath)) { $OutCritiquePath } else { Join-Path $roundDirPath 'critique.json' }
$codex = ''
if (-not $DryRun) {
    $codex = Get-ChildItem (Join-Path $env:LOCALAPPDATA 'OpenAI\Codex\bin\*\codex.exe') -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1 -ExpandProperty FullName
    if (-not $codex) { $codex = (Get-Command codex -ErrorAction Stop).Source }
}

$telemetryPath = Join-Path $roundDirPath 'telemetry.json'
function Load-TelemetryObj([string]$Path) {
    if (Test-Path -LiteralPath $Path) { try { return (Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json) } catch {} }
    return $null
}
$telObj = Load-TelemetryObj $telemetryPath

# EXP-032 Upgrade #4: Delta-Anchored Critic — auto-discover previous gate-3-r<N-1> critique.json when omitted
$resolvedPrevDir = ''; $prevRoundTag = ''; $prevScoreByImg = @{}; $prevDefsByImg = @{}
if (-not [string]::IsNullOrWhiteSpace($PrevRoundDir) -and (Test-Path -LiteralPath (Join-Path $PrevRoundDir 'critique.json'))) {
    $resolvedPrevDir = $PrevRoundDir
} else {
    $leaf = Split-Path -Leaf $roundDirPath; $parentDir = Split-Path -Parent $roundDirPath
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

$passScore = if ($Gate -ge 3) { 95 } else { 70 }
$resolvedStreamWorkers = if ($StreamWorkers -gt 0) { $StreamWorkers } else { 6 }
if ($DryRun -and [string]::IsNullOrWhiteSpace($OutCritiquePath) -and -not $streamMode) {
    [ordered]@{
        ok = $true; dryRun = $true; roundDir = $roundDirPath; model = $Model; effort = $Effort; gate = $Gate; passScoreBar = $passScore
        workers = $Workers; streamWorkers = $resolvedStreamWorkers; workerTimeoutSeconds = $WorkerTimeoutSeconds; maxWorkerRetries = $MaxWorkerRetries
        deltaAnchored = $deltaAnchored; prevRoundDir = $resolvedPrevDir; prevRoundTag = $prevRoundTag
        uploadMaxWidth = $UploadMaxWidth; refUploadMaxWidth = $RefUploadMaxWidth
    } | ConvertTo-Json -Depth 4 -Compress
    exit 0
}
$tempBase = if ($env:LOCALAPPDATA -and (Test-Path -LiteralPath (Join-Path $env:LOCALAPPDATA 'Temp'))) { Join-Path $env:LOCALAPPDATA 'Temp' } else { [System.IO.Path]::GetTempPath() }
$scratchDir = Join-Path $tempBase ("codex-godot-par-" + [Guid]::NewGuid().ToString('N').Substring(0, 10))
$emptyCwd = Join-Path $scratchDir 'cwd'
$uploadDir = Join-Path $scratchDir 'upload'
$refUploadDir = Join-Path $scratchDir 'upload-ref'
New-Item -ItemType Directory -Force -Path $emptyCwd, $uploadDir, $refUploadDir | Out-Null

$attachByName = @{}; $refAttachByName = @{}; $canonByStem = @{}; $resizeMsByShot = @{}
$prepUploadMs = 0; $currUploadBytes = 0L; $refUploadBytes = 0L; $refImagesAttached = 0
$currUploadSize = ''; $refUploadSize = ''

function Find-PrevShotPath([string]$ShotName) {
    if ([string]::IsNullOrWhiteSpace($resolvedPrevDir)) { return '' }
    foreach ($c in @((Join-Path $resolvedPrevDir $ShotName), (Join-Path (Join-Path $resolvedPrevDir 'shots') $ShotName))) {
        if (Test-Path -LiteralPath $c) { return $c }
    }
    return ''
}

function Prepare-UploadFiles([System.IO.FileInfo[]]$FileList) {
    foreach ($im in $FileList) {
        $canonByStem[[System.IO.Path]::GetFileNameWithoutExtension($im.Name)] = $im.Name
        $attachByName[$im.Name] = $im.FullName
    }
    $pSw = [System.Diagnostics.Stopwatch]::StartNew()
    if ($UploadMaxWidth -gt 0) {
        Ensure-DownscalerLoaded $tempBase
        $srcArr = [string[]]@($FileList | ForEach-Object { $_.FullName })
        $dstArr = [string[]]@($FileList | ForEach-Object { Join-Path $uploadDir ([System.IO.Path]::GetFileNameWithoutExtension($_.Name) + '.jpg') })
        [ZomberaDownscalerV2]::ResizeJpegAll($srcArr, $dstArr, $UploadMaxWidth, [long](Clamp-Int $UploadJpegQuality 50 100))
        for ($k = 0; $k -lt $FileList.Count; $k++) {
            $attachByName[$FileList[$k].Name] = $dstArr[$k]
            $script:currUploadBytes += (Get-Item -LiteralPath $dstArr[$k]).Length
            if ($script:currUploadSize -eq '') { $script:currUploadSize = [ZomberaDownscalerV2]::GetImageSize($dstArr[$k]) }
        }
    } else {
        foreach ($im in $FileList) { $script:currUploadBytes += $im.Length }
    }

    # EXP-036 Asymmetric Delta-Anchor Reference Resize: 854x480 q=80 (~3.5x fewer vision tokens than 1280x720 curr!)
    if ($AttachPrevImage -and $resolvedPrevDir -ne '' -and $RefUploadMaxWidth -gt 0) {
        $refNames = New-Object System.Collections.ArrayList
        $refSrcs = New-Object System.Collections.ArrayList
        $refDsts = New-Object System.Collections.ArrayList
        foreach ($im in $FileList) {
            $prevFile = Find-PrevShotPath $im.Name
            if ($prevFile -ne '') {
                [void]$refNames.Add($im.Name)
                [void]$refSrcs.Add($prevFile)
                [void]$refDsts.Add((Join-Path $refUploadDir ('prev-' + [System.IO.Path]::GetFileNameWithoutExtension($im.Name) + '.jpg')))
            }
        }
        if ($refSrcs.Count -gt 0) {
            Ensure-DownscalerLoaded $tempBase
            [ZomberaDownscalerV2]::ResizeJpegAll([string[]]$refSrcs.ToArray(), [string[]]$refDsts.ToArray(), $RefUploadMaxWidth, [long](Clamp-Int $RefUploadJpegQuality 50 100))
            for ($r = 0; $r -lt $refNames.Count; $r++) {
                $rDst = [string]$refDsts[$r]
                $refAttachByName[[string]$refNames[$r]] = $rDst
                $script:refUploadBytes += (Get-Item -LiteralPath $rDst).Length
                $script:refImagesAttached++
                if ($script:refUploadSize -eq '') { $script:refUploadSize = [ZomberaDownscalerV2]::GetImageSize($rDst) }
            }
        }
    }
    $pSw.Stop(); $batchPrepMs = [int]$pSw.ElapsedMilliseconds; $script:prepUploadMs += $batchPrepMs
    $perFilePrep = if ($FileList.Count -gt 0) { [int][math]::Round($batchPrepMs / [double]$FileList.Count) } else { 0 }
    foreach ($im in $FileList) { $script:resizeMsByShot[$im.Name] = $perFilePrep }
}

$jobs = New-Object System.Collections.ArrayList
$workerSeq = 0
function Start-CriticWorker([System.IO.FileInfo[]]$Batch, [int]$Attempt = 1) {
    $idx = $script:workerSeq; $script:workerSeq++
    $shotFiles = @($Batch | ForEach-Object { $_.Name })
    $outJson = Join-Path $scratchDir ("worker-{0}.json" -f $idx)
    $startUtc = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ss.fffZ')
    $swW = [System.Diagnostics.Stopwatch]::StartNew()

    if ($DryRun) {
        $mockShots = @($shotFiles | ForEach-Object { [ordered]@{ image = $_; score = 72; verdict = 'DryRun mock critic verified.' } })
        $mockDefs = @([ordered]@{ id = 1; image = $shotFiles[0]; severity = 'minor'; lane = 'a-rendering-perf'; bboxNorm1000 = @(100, 100, 300, 300); title = 'DryRun synthetic check'; detail = 'Synthetic streaming test defect.'; suggestedFix = 'No-op.' })
        $mockObj = [ordered]@{ overallScore = 72; readyForGate = $false; summary = 'DryRun synthetic worker.'; shotScores = $mockShots; defects = $mockDefs }
        $mockJson = ($mockObj | ConvertTo-Json -Depth 5 -Compress)
        $mockCmd = "Start-Sleep -Milliseconds 600; [System.IO.File]::WriteAllText('$($outJson -replace "'","''")', '$($mockJson -replace "'","''")', (New-Object System.Text.UTF8Encoding(`$false)))"
        $psi = New-Object System.Diagnostics.ProcessStartInfo
        $psi.FileName = 'powershell.exe'; $psi.Arguments = "-NoProfile -Command `"$($mockCmd -replace '"','\"')`""
        $psi.UseShellExecute = $false; $psi.CreateNoWindow = $true
        $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true
        $proc = New-Object System.Diagnostics.Process; $psi.WorkingDirectory = $emptyCwd; $proc.StartInfo = $psi
        [void]$proc.Start()
        return [pscustomobject]@{
            Index = $idx; Proc = $proc; OutJson = $outJson; Sw = $swW; StartedAtMs = [int]$totalSw.ElapsedMilliseconds
            StartUtc = $startUtc; EndUtc = ''; Attempt = $Attempt; Aborted = $false; FileObjs = $Batch
            ElapsedMs = 0; OutTask = $proc.StandardOutput.ReadToEndAsync(); ErrTask = $proc.StandardError.ReadToEndAsync(); Files = $shotFiles
        }
    }

    $manifestLines = New-Object System.Collections.ArrayList
    $attIdx = 0
    foreach ($sf in $shotFiles) {
        $attIdx++; [void]$manifestLines.Add("- Attachment ${attIdx}: CURRENT $sf (SCORE THIS IMAGE)")
        if ($refAttachByName.ContainsKey($sf)) {
            $attIdx++; [void]$manifestLines.Add("- Attachment ${attIdx}: PRIOR $prevRoundTag reference for $sf (${RefUploadMaxWidth}px delta-comparison ONLY; do NOT score or emit defects for prior reference)")
        }
    }
    $manifest = $manifestLines.ToArray() -join "`n"
    $telJson = Build-WorkerTelemetry $telObj $shotFiles
    $deltaBlock = Build-WorkerDeltaContext $shotFiles
    $deltaRule = if ($deltaBlock -ne '') { "`n6. DELTA ANCHOR: Compare each CURRENT shot directly against its prior round baseline/reference; keep score stable (within +/-2 pts) unless a listed defect visibly improved, was fixed, or visibly regressed, and mention prior defect status in your shot verdict." } else { '' }
    $maxDefs = [math]::Max(3, $Batch.Count * 2)
    $prompt = @"
You are an independent, strict visual QA critic for Zombera, a zombie-survival open world being ported
to Godot 4.7.2 Forward+ (D3D12, RX 6800 XT, 2560x1440). Judge it against a shipped AAA Unity URP game.
Inspect ONLY the attached screenshot(s) directly via vision - do NOT run shell commands or read files.
File names indicate each shot's purpose:
01 day overview, 02 street close-up, 03 commercial car park, 04 interior cutaway, 05 combat action,
06 golden hour, 07 storm rain, 08 night with a 260-zombie horde.

Hunt for real, fixable defects: terrain/road seams, floating or buried buildings, z-fighting, missing or
repeated buildings, empty streets, shadow acne or peter-panning, blown or crushed exposure, flat lighting,
missing fog/rain/night lights, placeholder boxes or capsules, missing actors, frame-time spikes.
Lane a-* is Track A (world, buildings, lighting, rendering); lane b-* is Track B (actors, combat, interiors, UI).

RULES:
1. Return ONLY JSON matching the schema.
2. 'image' is the exact CURRENT file name (never a prior reference). 'bboxNorm1000' is [x1,y1,x2,y2] in 0..1000 tightly around the defect.
3. Report 2-$maxDefs highest-impact real defects across ONLY the CURRENT screenshot(s). Do not invent defects in clean images.
4. Score every CURRENT shot 0-100 in shotScores, and set overallScore to their mean.
5. readyForGate is true only with 0 critical defects and overallScore >= $passScore.$deltaRule

## Attached screenshots (in attachment order)
$manifest$deltaBlock
## Telemetry (overall + assigned shots)
``````json
$telJson
``````
"@

    $argList = New-Object System.Collections.ArrayList
    foreach ($a in @('exec', '--skip-git-repo-check', '--ephemeral', '--ignore-user-config', '--ignore-rules',
        '-C', $emptyCwd, '-s', 'read-only', '-c', 'approval_policy=never', '-c', 'project_doc_max_bytes=0',
        '-c', "model_reasoning_effort=$Effort", '-m', $Model, '--output-schema', $schemaPath, '-o', $outJson)) { [void]$argList.Add($a) }
    foreach ($img in $Batch) {
        [void]$argList.Add('-i'); [void]$argList.Add($attachByName[$img.Name])
        if ($refAttachByName.ContainsKey($img.Name)) { [void]$argList.Add('-i'); [void]$argList.Add($refAttachByName[$img.Name]) }
    }
    [void]$argList.Add('-')

    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $codex; $psi.Arguments = (($argList.ToArray() | ForEach-Object { Quote-Arg $_ }) -join ' ')
    $psi.WorkingDirectory = $emptyCwd; $psi.UseShellExecute = $false; $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true; $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true
    $psi.StandardOutputEncoding = $utf8NoBom; $psi.StandardErrorEncoding = $utf8NoBom

    $proc = New-Object System.Diagnostics.Process; $proc.StartInfo = $psi
    [void]$proc.Start()
    $proc.StandardInput.Write($prompt); $proc.StandardInput.Close()
    return [pscustomobject]@{
        Index = $idx; Proc = $proc; OutJson = $outJson; Sw = $swW; StartedAtMs = [int]$totalSw.ElapsedMilliseconds
        StartUtc = $startUtc; EndUtc = ''; Attempt = $Attempt; Aborted = $false; FileObjs = $Batch
        ElapsedMs = 0; OutTask = $proc.StandardOutput.ReadToEndAsync(); ErrTask = $proc.StandardError.ReadToEndAsync(); Files = $shotFiles
    }
}

$streamedShots = 0; $streamedBeforeDone = 0; $firstWorkerStartMs = -1; $captureDoneSeenAtMs = -1; $maxConcurrentSeen = 0; $retriedShots = 0
$effectiveReqWorkers = if ($streamMode -and -not $PSBoundParameters.ContainsKey('Workers')) { $resolvedStreamWorkers } else { $Workers }
$wCount = Clamp-Int $effectiveReqWorkers 1 8
$pngObs = @{}; $failedRetries = New-Object System.Collections.ArrayList

try {
    if ($streamMode) {
        $seenNames = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
        $readyQueue = New-Object System.Collections.Queue
        $doneGraceScans = 0; $lastLaunchMs = -1L
        while ($true) {
            $nowMs = [long]$totalSw.ElapsedMilliseconds
            if ($totalSw.Elapsed.TotalSeconds -ge $StreamWatchdogSeconds) { throw "Streaming Codex critic exceeded ${StreamWatchdogSeconds}s watchdog" }
            $activeCount = 0
            foreach ($j in $jobs) {
                if ($j.Aborted) { continue }
                if ($j.Proc.HasExited) {
                    if ($j.Sw.IsRunning) {
                        $j.Sw.Stop(); $j.ElapsedMs = [int]$j.Sw.ElapsedMilliseconds; $j.EndUtc = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ss.fffZ')
                        $badOut = ($j.Proc.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $j.OutJson) -or (Get-Item -LiteralPath $j.OutJson).Length -lt 10)
                        if ($badOut -and $j.Attempt -le $MaxWorkerRetries) {
                            $j.Aborted = $true; $retriedShots++; $nextAtt = $j.Attempt + 1
                            Write-Host "[STREAM_CRITIC_RETRY] shot=$($j.Files -join ',') exit=$($j.Proc.ExitCode) elapsedSec=$([math]::Round($j.ElapsedMs/1000.0,1)) attempt=$nextAtt"
                            $readyQueue.Enqueue([pscustomobject]@{ Fi = $j.FileObjs[0]; Attempt = $nextAtt })
                        }
                    }
                } elseif ($WorkerTimeoutSeconds -gt 0 -and $j.Sw.Elapsed.TotalSeconds -ge $WorkerTimeoutSeconds) {
                    $j.Sw.Stop(); $j.ElapsedMs = [int]$j.Sw.ElapsedMilliseconds; $j.Aborted = $true; Stop-CriticWorkerProc $j
                    $elSec = [math]::Round($j.ElapsedMs / 1000.0, 1)
                    if ($j.Attempt -le $MaxWorkerRetries) {
                        $retriedShots++; $nextAtt = $j.Attempt + 1
                        Write-Host "[STREAM_CRITIC_RETRY] shot=$($j.Files -join ',') elapsedSec=$elSec attempt=$nextAtt"
                        $readyQueue.Enqueue([pscustomobject]@{ Fi = $j.FileObjs[0]; Attempt = $nextAtt })
                    } else { [void]$failedRetries.Add("$($j.Files -join ',') (${elSec}s after $($j.Attempt) attempt(s))") }
                } else { $activeCount++ }
            }
            $doneExists = (Test-Path -LiteralPath $CaptureDoneFile)
            if ($doneExists -and $captureDoneSeenAtMs -lt 0) { $captureDoneSeenAtMs = [int]$nowMs; $telObj = Load-TelemetryObj $telemetryPath }
            $candPngs = @(Get-ChildItem -LiteralPath $roundDirPath -Filter '*.png' -File -ErrorAction SilentlyContinue |
                Where-Object { $_.Name -match '^\d{2}-.+\.png$' -and $_.Name -notmatch '-(annotated|redpen)\.png$' } | Sort-Object Name)
            foreach ($fi in $candPngs) {
                if ($seenNames.Contains($fi.Name)) { continue }
                if (Test-PngReady $fi $nowMs $pngObs) { [void]$seenNames.Add($fi.Name); $readyQueue.Enqueue([pscustomobject]@{ Fi = $fi; Attempt = 1 }) }
            }
            while ($activeCount -lt $wCount -and $readyQueue.Count -gt 0) {
                $launchNowMs = [long]$totalSw.ElapsedMilliseconds
                if ($LaunchStaggerMs -gt 0 -and $lastLaunchMs -ge 0 -and ($launchNowMs - $lastLaunchMs) -lt $LaunchStaggerMs) { break }
                $qItem = $readyQueue.Dequeue()
                if ($qItem.Attempt -eq 1) { Prepare-UploadFiles @($qItem.Fi) }
                $job = Start-CriticWorker @($qItem.Fi) $qItem.Attempt
                [void]$jobs.Add($job); $activeCount++; $lastLaunchMs = [long]$totalSw.ElapsedMilliseconds
                if ($qItem.Attempt -eq 1) { $streamedShots++ }
                if ($firstWorkerStartMs -lt 0) { $firstWorkerStartMs = $job.StartedAtMs }
                if ($captureDoneSeenAtMs -lt 0 -and $qItem.Attempt -eq 1) { $streamedBeforeDone++ }
                if ($activeCount -gt $maxConcurrentSeen) { $maxConcurrentSeen = $activeCount }
            }
            if ($doneExists) {
                if ($readyQueue.Count -eq 0 -and $activeCount -eq 0 -and ($nowMs - $captureDoneSeenAtMs) -ge 900) {
                    $doneGraceScans++; if ($doneGraceScans -ge 2) { break }
                } else { $doneGraceScans = 0 }
            }
            Start-Sleep -Milliseconds $PollIntervalMs
        }
        if ($failedRetries.Count -gt 0) { throw "Streaming Codex critic worker(s) timed out after retries: $($failedRetries -join '; ')" }
        if ($jobs.Count -eq 0) { throw "Streaming critic saw 0 completed PNGs in $roundDirPath before $CaptureDoneFile" }
        if ($null -eq $telObj) { $telObj = Load-TelemetryObj $telemetryPath }
    } else {
        $images = @(Get-ChildItem -LiteralPath $roundDirPath -Filter '*.png' -File |
            Where-Object { $_.Name -notmatch '-(annotated|redpen)\.png$' } | Sort-Object Name)
        if ($images.Count -eq 0) { throw "No PNGs in $roundDirPath" }
        Prepare-UploadFiles $images
        $wCount = Clamp-Int $Workers 1 $images.Count
        $baseSize = [int][math]::Floor($images.Count / $wCount); $rem = $images.Count % $wCount; $cursor = 0
        for ($w = 0; $w -lt $wCount; $w++) {
            $take = $baseSize + $(if ($w -lt $rem) { 1 } else { 0 })
            $batch = @($images[$cursor..($cursor + $take - 1)]); $cursor += $take
            [void]$jobs.Add((Start-CriticWorker $batch))
        }
        $maxConcurrentSeen = $jobs.Count
        $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
        while ($true) {
            $pending = 0
            foreach ($j in $jobs) {
                if ($j.Proc.HasExited) { if ($j.Sw.IsRunning) { $j.Sw.Stop(); $j.ElapsedMs = [int]$j.Sw.ElapsedMilliseconds; $j.EndUtc = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ss.fffZ') } }
                else { $pending++ }
            }
            if ($pending -eq 0) { break }
            if ((Get-Date) -ge $deadline) { throw "Parallel Codex critic timed out after ${TimeoutSeconds}s ($pending worker(s) still active)" }
            Start-Sleep -Milliseconds 100
        }
    }

    $shotMap = @{}; $allDefects = New-Object System.Collections.ArrayList; $workerTimes = New-Object System.Collections.ArrayList
    $streamTimings = New-Object System.Collections.ArrayList
    foreach ($j in $jobs) {
        if ($j.Aborted) { continue }
        $j.Proc.WaitForExit()
        if ($j.Sw.IsRunning) { $j.Sw.Stop(); $j.ElapsedMs = [int]$j.Sw.ElapsedMilliseconds }
        if ([string]::IsNullOrEmpty($j.EndUtc)) { $j.EndUtc = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ss.fffZ') }
        [void]$workerTimes.Add($j.ElapsedMs)
        foreach ($sf in @($j.Files)) {
            [void]$streamTimings.Add([ordered]@{
                image = $sf; streamStartUtc = $j.StartUtc; streamEndUtc = $j.EndUtc
                criticWallMs = $j.ElapsedMs; resizeMs = $(if ($resizeMsByShot.ContainsKey($sf)) { $resizeMsByShot[$sf] } else { 0 })
                startedAtMs = $j.StartedAtMs
            })
        }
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

    $timingsArr = @($streamTimings.ToArray() | Sort-Object { $_.startedAtMs })
    $slowestTiming = $timingsArr | Sort-Object { $_.criticWallMs } -Descending | Select-Object -First 1
    $merged = [ordered]@{
        overallScore = $avgScore; readyForGate = $ready; summary = $summary
        shotScores = $mergedShots; defects = @($finalDefects.ToArray())
        meta = [ordered]@{
            streamMode = $streamMode; streamWorkers = $resolvedStreamWorkers; effort = $Effort; retriedShots = $retriedShots
            slowestShot = $(if ($null -ne $slowestTiming) { $slowestTiming.image } else { '' })
            slowestCriticWallMs = $(if ($null -ne $slowestTiming) { $slowestTiming.criticWallMs } else { 0 })
            streamTimings = $timingsArr
        }
    }
    $outParent = Split-Path -Parent $targetCritiquePath
    if ($outParent -and -not (Test-Path -LiteralPath $outParent)) { New-Item -ItemType Directory -Force -Path $outParent | Out-Null }
    [System.IO.File]::WriteAllText($targetCritiquePath, ($merged | ConvertTo-Json -Depth 6), $utf8NoBom)

    $totalSw.Stop()
    $overlapSavedMs = if ($streamMode -and $captureDoneSeenAtMs -ge 0 -and $firstWorkerStartMs -ge 0) { [math]::Max(0, $captureDoneSeenAtMs - $firstWorkerStartMs) } else { 0 }
    $postCaptureTailMs = if ($streamMode -and $captureDoneSeenAtMs -ge 0) { [math]::Max(0, [int]$totalSw.ElapsedMilliseconds - $captureDoneSeenAtMs) } else { [int]$totalSw.ElapsedMilliseconds }
    $totalUploadBytes = $currUploadBytes + $refUploadBytes

    [ordered]@{
        ok = $true; round = $Round; roundDir = $roundDirPath; critiquePath = $targetCritiquePath
        streamMode = $streamMode; streamedShots = $streamedShots; streamedBeforeDone = $streamedBeforeDone; retriedShots = $retriedShots
        overlapSavedMs = $overlapSavedMs; postCaptureTailMs = $postCaptureTailMs; maxConcurrentWorkers = $maxConcurrentSeen
        deltaAnchored = $deltaAnchored; prevRoundDir = $resolvedPrevDir; prevRoundTag = $prevRoundTag; passScoreBar = $passScore
        model = $Model; effort = $Effort; workers = $wCount; streamWorkers = $resolvedStreamWorkers
        workerTimeoutSeconds = $WorkerTimeoutSeconds; maxWorkerRetries = $MaxWorkerRetries
        slowestShot = $(if ($null -ne $slowestTiming) { $slowestTiming.image } else { '' })
        uploadMaxWidth = $UploadMaxWidth; uploadJpegQuality = $UploadJpegQuality; currUploadSize = $currUploadSize; currUploadKb = [math]::Round($currUploadBytes / 1024.0, 1)
        refUploadMaxWidth = $RefUploadMaxWidth; refUploadJpegQuality = $RefUploadJpegQuality; refUploadSize = $refUploadSize; refUploadKb = [math]::Round($refUploadBytes / 1024.0, 1); refImagesAttached = $refImagesAttached
        prepUploadMs = $prepUploadMs; uploadKb = [math]::Round($totalUploadBytes / 1024.0, 1)
        elapsedMs = [int]$totalSw.ElapsedMilliseconds; workerTimesMs = @($workerTimes.ToArray()); shotCount = $mergedShots.Count
        overallScore = $avgScore; readyForGate = $ready; critical = $nCrit; major = $nMaj; minor = $nMin; summary = $summary
    } | ConvertTo-Json -Depth 4
} finally {
    foreach ($j in $jobs) { Stop-CriticWorkerProc $j }
    try { Start-Sleep -Milliseconds 100; if (Test-Path -LiteralPath $scratchDir) { [System.IO.Directory]::Delete($scratchDir, $true) } } catch {}
}
