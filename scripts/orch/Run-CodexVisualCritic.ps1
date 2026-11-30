<#
.SYNOPSIS
    Dispatches milestone screenshots to Codex as an independent Red-Pen Visual QA Critic,
    writes structured critique.json, and draws red/amber/cyan bounding boxes + numbered callouts
    directly onto annotated/*.png for Antigravity to inspect and fix in the next iteration.
#>
[CmdletBinding()]
param(
    [string[]] $ImagePaths = @(),
    [string] $ImageDir = '',
    [int] $MaxImages = 8,
    [string] $MilestoneId = '',
    [string] $MetricsPath = '',
    [string] $Rubric = '',
    [string] $OutDir = '',
    [string] $Model = '',
    [ValidateSet('low', 'medium', 'high')]
    [string] $Effort = 'high',
    [switch] $NoStateUpdate
)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
Add-Type -AssemblyName System.Drawing

function Clamp-Int([int] $v, [int] $lo, [int] $hi) {
    if ($hi -lt $lo) { return $lo }
    return [Math]::Max($lo, [Math]::Min($hi, $v))
}

function Find-CodexExe {
    if ($env:ORCH_CODEX_ENTRY -and (Test-Path -LiteralPath $env:ORCH_CODEX_ENTRY)) { return $env:ORCH_CODEX_ENTRY }
    $cmd = Get-Command codex -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    $codexAppBin = Join-Path $env:LOCALAPPDATA 'OpenAI\Codex\bin'
    if (Test-Path -LiteralPath $codexAppBin) {
        $appHit = Get-ChildItem -LiteralPath $codexAppBin -Directory -ErrorAction SilentlyContinue |
            Sort-Object LastWriteTime -Descending | ForEach-Object { Join-Path $_.FullName 'codex.exe' } |
            Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
        if ($appHit) { return $appHit }
    }
    foreach ($root in @("$env:USERPROFILE\.cursor\extensions", "$env:USERPROFILE\.vscode\extensions", "$env:USERPROFILE\.antigravity\extensions")) {
        if (-not (Test-Path -LiteralPath $root)) { continue }
        $hit = Get-ChildItem -LiteralPath $root -Directory -Filter 'openai.chatgpt-*' -ErrorAction SilentlyContinue |
            Sort-Object Name -Descending | ForEach-Object { Join-Path $_.FullName 'bin\windows-x86_64\codex.exe' } |
            Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
        if ($hit) { return $hit }
    }
    return ''
}

function Resolve-Images([string[]] $paths, [string] $dir, [int] $limit) {
    $resolved = New-Object System.Collections.Generic.List[string]
    foreach ($entry in $paths) {
        if ([string]::IsNullOrWhiteSpace($entry)) { continue }
        foreach ($p in ($entry -split '[;,]')) {
            $trimmed = $p.Trim().Trim('"').Trim("'")
            if (-not [string]::IsNullOrWhiteSpace($trimmed) -and (Test-Path -LiteralPath $trimmed)) {
                $full = (Resolve-Path -LiteralPath $trimmed).Path
                if (-not $resolved.Contains($full)) { $resolved.Add($full) }
            }
        }
    }
    if (-not [string]::IsNullOrWhiteSpace($dir) -and (Test-Path -LiteralPath $dir)) {
        $pngs = Get-ChildItem -LiteralPath $dir -Filter '*.png' -File | Sort-Object Name | Select-Object -First $limit
        foreach ($f in $pngs) {
            if (-not $resolved.Contains($f.FullName)) { $resolved.Add($f.FullName) }
        }
    }
    if ($resolved.Count -gt $limit) { return @($resolved | Select-Object -First $limit) }
    return @($resolved)
}

function Draw-AnnotatedImage([string] $srcPath, [string] $dstPath, [object[]] $defects, [int] $overallScore, [string] $milestone) {
    $srcImg = [System.Drawing.Image]::FromFile($srcPath)
    try {
        $w = $srcImg.Width
        $h = $srcImg.Height
        $legendH = if ($defects.Count -gt 0) { [Math]::Min(240, 34 + $defects.Count * 24) } else { 36 }
        $bmp = New-Object System.Drawing.Bitmap($w, ($h + $legendH))
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        try {
            $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
            $g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::ClearTypeGridFit
            $g.Clear([System.Drawing.Color]::FromArgb(255, 16, 18, 22))
            $g.DrawImage($srcImg, 0, 0, $w, $h)

            $badgeFont = New-Object System.Drawing.Font('Segoe UI', 11, [System.Drawing.FontStyle]::Bold)
            $legendFont = New-Object System.Drawing.Font('Consolas', 10, [System.Drawing.FontStyle]::Regular)
            $hdrFont = New-Object System.Drawing.Font('Segoe UI', 12, [System.Drawing.FontStyle]::Bold)
            $whiteBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::White)
            $darkBg = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(220, 14, 16, 20))

            # Top-right Codex QA score pill
            $scoreText = if ($defects.Count -eq 0) { "CODEX QA $milestone : $overallScore/100  |  0 DEFECTS" } else { "CODEX QA $milestone : $overallScore/100  |  $($defects.Count) MARKED" }
            $scoreSz = $g.MeasureString($scoreText, $hdrFont)
            $sx = [Math]::Max(8, $w - [int]$scoreSz.Width - 26)
            $scoreCol = if ($overallScore -ge 92 -and $defects.Count -eq 0) { [System.Drawing.Color]::FromArgb(230, 22, 138, 68) } elseif ($overallScore -ge 80) { [System.Drawing.Color]::FromArgb(230, 196, 128, 18) } else { [System.Drawing.Color]::FromArgb(230, 196, 36, 36) }
            $scoreBrush = New-Object System.Drawing.SolidBrush($scoreCol)
            $g.FillRectangle($scoreBrush, $sx, 10, [int]$scoreSz.Width + 16, [int]$scoreSz.Height + 8)
            $g.DrawString($scoreText, $hdrFont, $whiteBrush, ($sx + 8), 14)
            $scoreBrush.Dispose()

            $placedTags = New-Object System.Collections.Generic.List[System.Drawing.Rectangle]
            foreach ($d in $defects) {
                $bb = $d.bboxNorm1000
                if (-not $bb -or $bb.Count -lt 4) { continue }
                $x1 = Clamp-Int ([int]([double]$bb[0] * $w / 1000.0)) 2 ($w - 14)
                $y1 = Clamp-Int ([int]([double]$bb[1] * $h / 1000.0)) 2 ($h - 14)
                $x2 = Clamp-Int ([int]([double]$bb[2] * $w / 1000.0)) ($x1 + 12) ($w - 2)
                $y2 = Clamp-Int ([int]([double]$bb[3] * $h / 1000.0)) ($y1 + 12) ($h - 2)
                $bw = $x2 - $x1; $bh = $y2 - $y1

                $sev = [string]$d.severity
                $col = switch ($sev) {
                    'critical' { [System.Drawing.Color]::FromArgb(255, 255, 42, 42) }
                    'major'    { [System.Drawing.Color]::FromArgb(255, 255, 168, 20) }
                    default    { [System.Drawing.Color]::FromArgb(255, 36, 212, 245) }
                }
                $glowPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(140, 0, 0, 0), 7)
                $boxPen = New-Object System.Drawing.Pen($col, 3.5)
                $fillBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(34, $col.R, $col.G, $col.B))
                $tagBrush = New-Object System.Drawing.SolidBrush($col)

                $g.FillRectangle($fillBrush, $x1, $y1, $bw, $bh)
                $g.DrawRectangle($glowPen, $x1, $y1, $bw, $bh)
                $g.DrawRectangle($boxPen, $x1, $y1, $bw, $bh)

                $shortTitle = [string]$d.title
                if ($shortTitle.Length -gt 38) { $shortTitle = $shortTitle.Substring(0, 35) + '...' }
                $tagText = "#$($d.id) [$($sev.ToUpper())] $shortTitle"
                $tagSz = $g.MeasureString($tagText, $badgeFont)
                $tw = [int]$tagSz.Width + 12
                $th = [int]$tagSz.Height + 6
                $tx = Clamp-Int $x1 4 ([Math]::Max(4, $w - $tw - 4))
                $ty = if ($y1 -gt ($th + 6)) { $y1 - $th - 2 } else { $y1 + 4 }
                for ($try = 0; $try -lt 6; $try++) {
                    $cand = New-Object System.Drawing.Rectangle($tx, $ty, $tw, $th)
                    $hit = $false
                    foreach ($prev in $placedTags) { if ($cand.IntersectsWith($prev)) { $hit = $true; break } }
                    if (-not $hit) { break }
                    $ty = Clamp-Int ($ty + $th + 3) 4 ($h - $th - 4)
                }
                $placedTags.Add((New-Object System.Drawing.Rectangle($tx, $ty, $tw, $th)))
                $g.FillRectangle($darkBg, $tx - 1, $ty - 1, $tw, $th)
                $g.FillRectangle($tagBrush, $tx, $ty, 6, $th - 2)
                $g.DrawString($tagText, $badgeFont, $whiteBrush, ($tx + 9), ($ty + 2))

                $glowPen.Dispose(); $boxPen.Dispose(); $fillBrush.Dispose(); $tagBrush.Dispose()
            }

            # Bottom defect legend strip
            $divPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 64, 70, 82), 2)
            $g.DrawLine($divPen, 0, $h, $w, $h)
            $divPen.Dispose()
            if ($defects.Count -eq 0) {
                $g.DrawString("PASS - Codex found 0 visual defects in $([IO.Path]::GetFileName($srcPath))", $legendFont, $whiteBrush, 14, ($h + 10))
            } else {
                $ly = $h + 8
                foreach ($d in $defects) {
                    if ($ly + 20 -gt ($h + $legendH)) { break }
                    $line = "#$($d.id) [$($d.severity.ToUpper())|$($d.lane)] $($d.title) -- $($d.suggestedFix)"
                    if ($line.Length -gt 165) { $line = $line.Substring(0, 162) + '...' }
                    $g.DrawString($line, $legendFont, $whiteBrush, 12, $ly)
                    $ly += 22
                }
            }

            $bmp.Save($dstPath, [System.Drawing.Imaging.ImageFormat]::Png)
            $badgeFont.Dispose(); $legendFont.Dispose(); $hdrFont.Dispose(); $whiteBrush.Dispose(); $darkBg.Dispose()
        } finally {
            $g.Dispose()
            $bmp.Dispose()
        }
    } finally {
        $srcImg.Dispose()
    }
}

$codexExe = Find-CodexExe
if (-not $codexExe) { throw 'Codex CLI (codex.exe) was not found.' }

$images = Resolve-Images -paths $ImagePaths -dir $ImageDir -limit $MaxImages
if ($images.Count -eq 0) { throw 'No PNG images provided via -ImagePaths or -ImageDir.' }

if ([string]::IsNullOrWhiteSpace($MilestoneId)) { $MilestoneId = 'ms-' + (Get-Date -Format 'yyyyMMdd-HHmmss') }
if ([string]::IsNullOrWhiteSpace($OutDir)) { $OutDir = Join-Path 'A:\Zombera\artifacts\factory\milestones' $MilestoneId }
$annDir = Join-Path $OutDir 'annotated'
New-Item -ItemType Directory -Path $annDir -Force | Out-Null

$schemaPath = Join-Path $PSScriptRoot 'codex-visual-critic-schema.json'
if (-not (Test-Path -LiteralPath $schemaPath)) { throw "Schema not found: $schemaPath" }

$imgManifest = New-Object System.Collections.Generic.List[string]
for ($idx = 0; $idx -lt $images.Count; $idx++) {
    $imgPath = $images[$idx]
    $im = [System.Drawing.Image]::FromFile($imgPath)
    try { $imgManifest.Add(("{0}. {1} ({2}x{3})" -f ($idx + 1), [IO.Path]::GetFileName($imgPath), $im.Width, $im.Height)) }
    finally { $im.Dispose() }
}

$metricsSnippet = ''
if (-not [string]::IsNullOrWhiteSpace($MetricsPath) -and (Test-Path -LiteralPath $MetricsPath)) {
    $rawM = [IO.File]::ReadAllText($MetricsPath, [Text.Encoding]::UTF8)
    if ($rawM.Length -gt 2400) { $rawM = $rawM.Substring(0, 2400) + "`n... (truncated)" }
    $fence = '```'
    $metricsSnippet = "`n## Quantitative Audit Metrics`n${fence}json`n$rawM`n${fence}"
}

$defaultRubric = @'
You are an independent, ruthless AAA 3D environment & civil-engineering Visual QA Critic for Zombera.
Inspect EVERY attached screenshot carefully (ignore the top F1-F8 toolbar and bottom squad HUD chrome completely -- only critique the 3D world!).
Hunt for real, fixable visual/geometric defects:
- Roads & Intersections (lane-a-roads): unsplit road crossings, overlapping road meshes, grass/terrain poking through asphalt, floating/buried decks, harsh vertical retaining cliffs, misplaced guardrails, broken crosswalks/markings, awkward acute forks.
- Urban Macro Street Layout (top-down `*-city-topdown-*.png` shots — lane-a-roads / lane-b-lots-dressing / lane-d-unity-pipeline): ruthlessly critique overall city planning from above — irrational/spaghetti street positioning, useless acute sliver triangles, disjointed arterial continuity, dead-end stubs serving nothing, chaotic/disconnected road grids, buildings stranded off-street or angled incoherently relative to block edges, awkward empty gaps vs jammed overlaps, and nonsensical commercial/residential/park zoning layouts.
- Lots, Buildings & Street Dressing (lane-b-lots-dressing): missing/buried driveways or commercial parking entrance aprons, trees/poles/fences poking through roads or asphalt car parks, fences walling off front doors/driveways, floating props/fences, misaligned sidewalks, ugly bare voids.
- Atmosphere, Lighting & Traffic (lane-c-atmosphere-traffic): missing/broken traffic signal visibility, unnatural lighting/shadows, cars clipping curbs/buildings, flat monotonous foliage colors.
- Unity Pipeline (lane-d-unity-pipeline): systemic procedural placement bugs clearly visible across shots.

STRICT RULES:
1. Return ONLY valid JSON matching the output schema.
2. For each defect, set `image` to the EXACT filename from the list below (e.g., `02-intersection-closeup.png`).
3. Set `bboxNorm1000` to tight, accurate normalized `[x1, y1, x2, y2]` integers in `0..1000` (0=left/top, 1000=right/bottom) tightly enclosing the EXACT pixels of the visual defect so our annotator draws a red box right on it.
4. Keep to the top 8-12 highest-impact REAL defects across all images (do not invent fake defects if an image looks clean!).
5. Set `readyToRotate: true` ONLY when there are 0 critical defects and `overallScore >= 92`.
'@
$activeRubric = if ([string]::IsNullOrWhiteSpace($Rubric)) { $defaultRubric } else { $Rubric }

$prompt = @"
$activeRubric

## Attached Screenshots (in exact attachment order)
$($imgManifest -join "`n")
$metricsSnippet
"@

$critiquePath = Join-Path $OutDir 'critique.json'
$argsList = @(
    'exec', '--skip-git-repo-check', '--ephemeral',
    '-C', $OutDir, '-s', 'read-only',
    '-c', 'approval_policy=never',
    '-c', "model_reasoning_effort=$Effort",
    '--output-schema', $schemaPath,
    '-o', $critiquePath
)
if (-not [string]::IsNullOrWhiteSpace($Model)) { $argsList += @('-m', $Model) }
foreach ($imgPath in $images) { $argsList += @('-i', $imgPath) }
$argsList += '-'

$promptPath = Join-Path $OutDir 'prompt.txt'
[IO.File]::WriteAllText($promptPath, $prompt, (New-Object System.Text.UTF8Encoding($false)))

$sw = [Diagnostics.Stopwatch]::StartNew()
$stderrFile = Join-Path $OutDir 'codex-stderr.log'
$stdoutFile = Join-Path $OutDir 'codex-stdout.log'

$quotedArgs = ($argsList | ForEach-Object {
    if ($_ -match '[\s"]') { '"' + ($_ -replace '"', '\"') + '"' } else { $_ }
}) -join ' '

$psi = New-Object System.Diagnostics.ProcessStartInfo
$psi.FileName = $codexExe
$psi.Arguments = $quotedArgs
$psi.WorkingDirectory = $OutDir
$psi.UseShellExecute = $false
$psi.CreateNoWindow = $true
$psi.RedirectStandardInput = $true
$psi.RedirectStandardOutput = $true
$psi.RedirectStandardError = $true
$psi.StandardOutputEncoding = [Text.Encoding]::UTF8
$psi.StandardErrorEncoding = [Text.Encoding]::UTF8

$proc = New-Object System.Diagnostics.Process
$proc.StartInfo = $psi
[void]$proc.Start()
$outTask = $proc.StandardOutput.ReadToEndAsync()
$errTask = $proc.StandardError.ReadToEndAsync()
$utf8In = New-Object System.IO.StreamWriter($proc.StandardInput.BaseStream, (New-Object System.Text.UTF8Encoding($false)))
$utf8In.Write($prompt)
$utf8In.Flush()
$utf8In.Close()
$proc.WaitForExit()
$ec = $proc.ExitCode
$sw.Stop()

[IO.File]::WriteAllText($stdoutFile, $outTask.Result, (New-Object System.Text.UTF8Encoding($false)))
[IO.File]::WriteAllText($stderrFile, $errTask.Result, (New-Object System.Text.UTF8Encoding($false)))

if ($ec -ne 0 -or -not (Test-Path -LiteralPath $critiquePath)) {
    $errTail = if (Test-Path -LiteralPath $stderrFile) { (Get-Content -LiteralPath $stderrFile -Tail 25) -join "`n" } else { "codex exited $ec" }
    throw "Codex Visual Critic failed (exit=$ec): $errTail"
}

$critiqueRaw = [IO.File]::ReadAllText($critiquePath, [Text.Encoding]::UTF8).Trim()
$critique = $critiqueRaw | ConvertFrom-Json
$allDefects = if ($null -ne $critique.defects) { @($critique.defects) } else { @() }

$annotatedList = New-Object System.Collections.Generic.List[string]
foreach ($imgPath in $images) {
    $name = [IO.Path]::GetFileName($imgPath)
    $imgDefects = @($allDefects | Where-Object { $_.image -eq $name -or ([IO.Path]::GetFileName([string]$_.image) -eq $name) })
    $dstPath = Join-Path $annDir $name
    Draw-AnnotatedImage -srcPath $imgPath -dstPath $dstPath -defects $imgDefects -overallScore ([int]$critique.overallScore) -milestone $MilestoneId
    $annotatedList.Add($dstPath)
}

# Persist latest pointer and update 24/7 factory state board
$factoryRoot = 'A:\Zombera\artifacts\factory'
if (Test-Path -LiteralPath $factoryRoot) {
    Copy-Item -LiteralPath $critiquePath -Destination (Join-Path $factoryRoot 'latest-critique.json') -Force
    $statePath = Join-Path $factoryRoot 'state.json'
    if (-not $NoStateUpdate -and (Test-Path -LiteralPath $statePath)) {
        $st = [IO.File]::ReadAllText($statePath, [Text.Encoding]::UTF8) | ConvertFrom-Json
        $st.lastCodexMilestoneId = $MilestoneId
        $st.lastCodexScore = [int]$critique.overallScore
        $st.lastCritiquePath = $critiquePath
        $st.microBatchSinceCodex = 0
        if ([bool]$critique.readyToRotate) { $st.consecutiveCleanMilestones = [int]$st.consecutiveCleanMilestones + 1 }
        else { $st.consecutiveCleanMilestones = 0 }
        [IO.File]::WriteAllText($statePath, ($st | ConvertTo-Json -Depth 6), (New-Object System.Text.UTF8Encoding($false)))
    }
}

$critCount = @($allDefects | Where-Object { $_.severity -eq 'critical' }).Count
$majCount  = @($allDefects | Where-Object { $_.severity -eq 'major' }).Count
$minCount  = @($allDefects | Where-Object { $_.severity -eq 'minor' }).Count

[ordered]@{
    ok = $true
    milestoneId = $MilestoneId
    elapsedSec = [int][Math]::Round($sw.Elapsed.TotalSeconds)
    overallScore = [int]$critique.overallScore
    readyToRotate = [bool]$critique.readyToRotate
    summary = [string]$critique.summary
    counts = [ordered]@{ total = $allDefects.Count; critical = $critCount; major = $majCount; minor = $minCount }
    critiquePath = $critiquePath
    annotatedDir = $annDir
    annotatedImages = @($annotatedList)
} | ConvertTo-Json -Depth 6
