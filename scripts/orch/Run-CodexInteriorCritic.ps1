<#
.SYNOPSIS
    Dispatches Interior Lab (Stage I1+) contact sheets to Codex as an independent
    Red-Pen Interior & Prop Interaction Visual QA Critic, writes structured critique.json,
    and draws red/amber/cyan bounding boxes + tile/numbered callouts + legend strip onto
    annotated/*.png.

.DESCRIPTION
    Isolated strictly under A:\Zombera\artifacts\interiors-factory\.
    NEVER touches artifacts/factory/ (world/roads) or artifacts/combat-factory/ (combat).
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

function Build-MetricsSnippet([string] $metricsArg) {
    if ([string]::IsNullOrWhiteSpace($metricsArg)) { return '' }
    $metricFiles = New-Object System.Collections.Generic.List[string]
    $trimmedArg = $metricsArg.Trim().Trim('"').Trim("'")
    if (Test-Path -LiteralPath $trimmedArg -PathType Leaf) {
        $metricFiles.Add((Resolve-Path -LiteralPath $trimmedArg).Path)
    } else {
        foreach ($part in ($metricsArg -split ';')) {
            $cand = $part.Trim().Trim('"').Trim("'")
            if (-not [string]::IsNullOrWhiteSpace($cand) -and (Test-Path -LiteralPath $cand -PathType Leaf)) {
                $full = (Resolve-Path -LiteralPath $cand).Path
                if (-not $metricFiles.Contains($full)) { $metricFiles.Add($full) }
            }
        }
    }
    if ($metricFiles.Count -eq 0) { return '' }

    $fence = '```'
    $blocks = New-Object System.Collections.Generic.List[string]
    foreach ($mf in $metricFiles) {
        $rawM = [IO.File]::ReadAllText($mf, [Text.Encoding]::UTF8)
        if ($rawM.Length -gt 16000) { $rawM = $rawM.Substring(0, 16000) + "`n... (truncated)" }
        $fname = [IO.Path]::GetFileName($mf)
        $blocks.Add("### $fname`n${fence}json`n$rawM`n${fence}")
    }
    return "`n## Interior Geometric Oracle Metrics`n" + ($blocks -join "`n`n")
}

function Draw-AnnotatedImage([string] $srcPath, [string] $dstPath, [object[]] $defects, [int] $overallScore, [string] $milestone) {
    $srcImg = [System.Drawing.Image]::FromFile($srcPath)
    try {
        $w = $srcImg.Width
        $h = $srcImg.Height
        $legendH = if ($defects.Count -gt 0) { [Math]::Min(320, 34 + $defects.Count * 24) } else { 36 }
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

            $scoreText = if ($defects.Count -eq 0) { "INTERIOR QA $milestone : $overallScore/100  |  0 DEFECTS" } else { "INTERIOR QA $milestone : $overallScore/100  |  $($defects.Count) MARKED" }
            $scoreSz = $g.MeasureString($scoreText, $hdrFont)
            $sx = [Math]::Max(8, $w - [int]$scoreSz.Width - 26)
            $scoreCol = if ($overallScore -ge 90 -and $defects.Count -eq 0) { [System.Drawing.Color]::FromArgb(230, 22, 138, 68) } elseif ($overallScore -ge 78) { [System.Drawing.Color]::FromArgb(230, 196, 128, 18) } else { [System.Drawing.Color]::FromArgb(230, 196, 36, 36) }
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
                if ([string]::IsNullOrWhiteSpace($sev)) { $sev = 'minor' }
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
                if ($shortTitle.Length -gt 34) { $shortTitle = $shortTitle.Substring(0, 31) + '...' }
                $tilePrefix = if ($null -ne $d.tileIndex -and [int]$d.tileIndex -ge 0) { "T$([int]$d.tileIndex)|" } else { '' }
                $tagText = "#$($d.id) [$tilePrefix$($sev.ToUpper())] $shortTitle"
                $tagSz = $g.MeasureString($tagText, $badgeFont)
                $tw = [int]$tagSz.Width + 12; $th = [int]$tagSz.Height + 6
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

            $divPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 64, 70, 82), 2)
            $g.DrawLine($divPen, 0, $h, $w, $h)
            $divPen.Dispose()
            if ($defects.Count -eq 0) {
                $g.DrawString("PASS - Codex found 0 interior layout defects in $([IO.Path]::GetFileName($srcPath))", $legendFont, $whiteBrush, 14, ($h + 10))
            } else {
                $ly = $h + 8
                foreach ($d in $defects) {
                    if ($ly + 20 -gt ($h + $legendH)) { break }
                    $tileLabel = if ($null -ne $d.tileIndex -and [int]$d.tileIndex -ge 0) { "T$([int]$d.tileIndex)" } else { 'FULL' }
                    $line = "#$($d.id) [$($d.severity.ToUpper())|$($d.lane)|$tileLabel] $($d.title) -- $($d.suggestedFix)"
                    if ($line.Length -gt 170) { $line = $line.Substring(0, 167) + '...' }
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

if ([string]::IsNullOrWhiteSpace($MilestoneId)) { $MilestoneId = 'i1-ms-' + (Get-Date -Format 'yyyyMMdd-HHmmss') }
$interiorsRoot = 'A:\Zombera\artifacts\interiors-factory'
if ([string]::IsNullOrWhiteSpace($OutDir)) { $OutDir = Join-Path (Join-Path $interiorsRoot 'milestones') $MilestoneId }
$annDir = Join-Path $OutDir 'annotated'
New-Item -ItemType Directory -Path $annDir -Force | Out-Null

$schemaPath = Join-Path $PSScriptRoot 'world-viewer\interior-lab\codex-interior-critic-schema.json'
if (-not (Test-Path -LiteralPath $schemaPath)) { throw "Interior critic schema not found: $schemaPath" }

$imgManifest = New-Object System.Collections.Generic.List[string]
for ($idx = 0; $idx -lt $images.Count; $idx++) {
    $imgPath = $images[$idx]
    $im = [System.Drawing.Image]::FromFile($imgPath)
    try { $imgManifest.Add(("{0}. {1} ({2}x{3})" -f ($idx + 1), [IO.Path]::GetFileName($imgPath), $im.Width, $im.Height)) }
    finally { $im.Dispose() }
}

$metricsSnippet = Build-MetricsSnippet -metricsArg $MetricsPath

$defaultRubric = @'
You are an independent, ruthless AAA 3D Interior Architecture, Prop Dressing & NPC Interaction Visual QA Critic for Zombera.
Inspect EVERY attached 2x2 (4-tile) interior cutaway & close-up contact sheet alongside the quantitative `oracles.json` metrics below.
Tiles on a 2x2 contact sheet are indexed 0..3 left-to-right, top-to-bottom (top row: 0, 1; bottom row: 2, 3). Use `tileIndex: -1` for whole-image defects.

Hunt for real, fixable interior dressing, prop orientation, spatial layout, and NPC interaction defects:
- Prop assets & scale/materials (`lane-a-prop-catalog`): missing/untextured grey or black props, placeholder boxes where real FBX props belong, wrong prop scale (giant lamp, tiny sofa, distorted bed), stretched or broken textures, tabletop props floating above or sunk into desks/counters/consoles.
- Layout & orientation solver (`lane-b-layout-solver`): props floating off the floor or sunk into floor slabs, props clipping through walls, props blocking doors/arches/stairwells, interpenetrating props, backwards-facing TVs/sofas/chairs/counters/shelves/fridges (e.g., TV screen facing wall, sofa facing away from TV, counter backwards, shelf facing wall), obstructed Sofa-to-TV sightline, cramped/unnatural room grouping.
- NPC interaction pose & contact (`lane-c-npc-interactions`):
  - `BehindCounter_Clerk` / `BehindCounter_Receptionist` / `FrontCounter_Customer`: clerk intersecting counter, facing away from customer, standing on wrong side, floating/sunk feet.
  - `Sleep_Supine`: sleeper floating above mattress, sunk inside bed frame, head at foot end instead of headboard/pillow end, hanging off mattress edge, twisted/broken limbs.
  - `Sit_WatchTV` / `Sit_Eat` / `Sit_DeskWork` / `Waiting_Seated`: pelvis sunk into or floating above sofa/chair cushion, legs clipping through coffee table/desk/sofa front, feet floating high or sunk through floor, facing away from TV/desk/table.
  - `Browse_Shelf`: intersecting shelf or facing away from goods.
- Visual clarity & camera framing (`lane-d-lighting-framing`): wall occluding close-up shots, overly dark shadows hiding silhouettes, overlapping/unreadable NPC badges, clipped heads/feet in framing.

STRICT RULES:
1. Return ONLY valid JSON matching the output schema.
2. For each defect, set `image` to the EXACT filename from the list below (e.g., `01-corner-shop-retail.png`).
3. Set `tileIndex` to `0..3` for the exact 2x2 tile containing the defect, or `-1` for whole-image defects.
4. Set `bboxNorm1000` to tight, accurate normalized `[x1, y1, x2, y2]` integers in `0..1000` tightly enclosing the EXACT pixels of the defect.
5. Route `lane` strictly to one of: `lane-a-prop-catalog`, `lane-b-layout-solver`, `lane-c-npc-interactions`, `lane-d-lighting-framing`.
6. Keep to the top 8-12 highest-impact REAL defects across all images (do not invent fake defects if frames and oracles look clean!).
7. Set `readyToRotate: true` ONLY when there are 0 critical defects and `overallScore >= 90`.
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
    throw "Codex Interior Visual Critic failed (exit=$ec): $errTail"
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

New-Item -ItemType Directory -Path $interiorsRoot -Force | Out-Null
Copy-Item -LiteralPath $critiquePath -Destination (Join-Path $interiorsRoot 'latest-critique.json') -Force
if (-not $NoStateUpdate) {
    $statePath = Join-Path $interiorsRoot 'state.json'
    $st = if (Test-Path -LiteralPath $statePath) {
        [IO.File]::ReadAllText($statePath, [Text.Encoding]::UTF8) | ConvertFrom-Json
    } else {
        [pscustomobject]@{
            stage = 'I1'
            lastCodexMilestoneId = ''
            lastCodexScore = 0
            bestScore = 0
            consecutiveCleanMilestones = 0
            lastCritiquePath = ''
            lastUpdatedUtc = ''
        }
    }
    $st.lastCodexMilestoneId = $MilestoneId
    $st.lastCodexScore = [int]$critique.overallScore
    $st.lastCritiquePath = $critiquePath
    $st.consecutiveCleanMilestones = if ([bool]$critique.readyToRotate) { [int]$st.consecutiveCleanMilestones + 1 } else { 0 }
    if ($st.PSObject.Properties['lastUpdatedUtc']) { $st.lastUpdatedUtc = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ') }
    else { $st | Add-Member -NotePropertyName 'lastUpdatedUtc' -NotePropertyValue ((Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')) }
    if ($st.PSObject.Properties['stages'] -and $st.stages) {
        $act = $st.stages | Where-Object { $_.id -eq $st.activeStage } | Select-Object -First 1
        if ($act -and [int]$critique.overallScore -gt [int]$act.bestScore) { $act.bestScore = [int]$critique.overallScore }
        if ($act) { $act.cleanRuns = [int]$st.consecutiveCleanMilestones }
    } elseif ($st.PSObject.Properties['bestScore']) {
        if ([int]$critique.overallScore -gt [int]$st.bestScore) { $st.bestScore = [int]$critique.overallScore }
    }
    [IO.File]::WriteAllText($statePath, ($st | ConvertTo-Json -Depth 8), (New-Object System.Text.UTF8Encoding($false)))
}

$critCount = @($allDefects | Where-Object { $_.severity -eq 'critical' }).Count
$majCount  = @($allDefects | Where-Object { $_.severity -eq 'major' }).Count
$minCount  = @($allDefects | Where-Object { $_.severity -eq 'minor' }).Count

$laneCounts = [ordered]@{
    'lane-a-prop-catalog'     = @($allDefects | Where-Object { $_.lane -eq 'lane-a-prop-catalog' }).Count
    'lane-b-layout-solver'    = @($allDefects | Where-Object { $_.lane -eq 'lane-b-layout-solver' }).Count
    'lane-c-npc-interactions' = @($allDefects | Where-Object { $_.lane -eq 'lane-c-npc-interactions' }).Count
    'lane-d-lighting-framing' = @($allDefects | Where-Object { $_.lane -eq 'lane-d-lighting-framing' }).Count
}

[ordered]@{
    ok = $true
    milestoneId = $MilestoneId
    elapsedSec = [int][Math]::Round($sw.Elapsed.TotalSeconds)
    overallScore = [int]$critique.overallScore
    readyToRotate = [bool]$critique.readyToRotate
    summary = [string]$critique.summary
    counts = [ordered]@{ total = $allDefects.Count; critical = $critCount; major = $majCount; minor = $minCount }
    lanes = $laneCounts
    critiquePath = $critiquePath
    annotatedDir = $annDir
    annotatedImages = @($annotatedList)
} | ConvertTo-Json -Depth 6
