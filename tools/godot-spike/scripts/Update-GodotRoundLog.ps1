<#
.SYNOPSIS
  Generates/updates A:\Zombera\artifacts\godot-factory\ROUND_LOG.md showing ONLY the last 2
  Integrated Gate rounds with the current round's inline pictures organized right at the top.
  Windows PowerShell 5.1 compatible.
#>
param(
    [string]$FactoryRoot = 'A:\Zombera\artifacts\godot-factory',
    [string]$OutputPath = 'A:\Zombera\artifacts\godot-factory\ROUND_LOG.md',
    [int]$MaxRounds = 2
)

$ErrorActionPreference = 'Stop'
$sb = New-Object System.Text.StringBuilder

function Add-Line([string]$s = '') { [void]$sb.AppendLine($s) }

function To-RelPath([string]$fullPath) {
    $rootNorm = ($FactoryRoot.TrimEnd('\', '/') + '\')
    if ($fullPath.StartsWith($rootNorm, [System.StringComparison]::OrdinalIgnoreCase)) {
        return ($fullPath.Substring($rootNorm.Length) -replace '\\', '/')
    }
    return ($fullPath -replace '\\', '/')
}

function Load-RoundData($r) {
    $tel = $null; $crit = $null
    $telPath = Join-Path $r.FullName 'telemetry.json'
    $critPath = Join-Path $r.FullName 'critique.json'
    if (Test-Path -LiteralPath $telPath) { try { $tel = Get-Content -LiteralPath $telPath -Raw | ConvertFrom-Json } catch {} }
    if (Test-Path -LiteralPath $critPath) { try { $crit = Get-Content -LiteralPath $critPath -Raw | ConvertFrom-Json } catch {} }

    $shotTel = @{}
    if ($null -ne $tel -and $null -ne $tel.shots) {
        foreach ($s in @($tel.shots)) {
            $k = if ($null -ne $s.file) { [string]$s.file } else { "$($s.name).png" }
            $shotTel[$k] = $s
        }
    }
    $shotScore = @{}
    if ($null -ne $crit -and $null -ne $crit.shotScores) {
        foreach ($ss in @($crit.shotScores)) {
            if ($null -ne $ss.image) { $shotScore[[string]$ss.image] = $ss }
        }
    }
    $shotDefs = @{}
    if ($null -ne $crit -and $null -ne $crit.defects) {
        foreach ($d in @($crit.defects)) {
            $k = if ($null -ne $d.image) { [string]$d.image } else { '' }
            if ($k -eq '') { continue }
            if (-not $shotDefs.ContainsKey($k)) { $shotDefs[$k] = New-Object System.Collections.ArrayList }
            [void]$shotDefs[$k].Add($d)
        }
    }
    return [pscustomobject]@{
        Round = $r; Tel = $tel; Crit = $crit
        ShotTel = $shotTel; ShotScore = $shotScore; ShotDefs = $shotDefs
    }
}

function Format-ShotCaption($data, [string]$fileName, [bool]$isAnn) {
    $niceName = $fileName -replace '\.png$', ''
    $parts = New-Object System.Collections.ArrayList
    [void]$parts.Add("**$niceName**")
    if ($data.ShotScore.ContainsKey($fileName)) {
        [void]$parts.Add("**$($data.ShotScore[$fileName].score)/100**")
    }
    if ($data.ShotTel.ContainsKey($fileName)) {
        $sh = $data.ShotTel[$fileName]
        [void]$parts.Add("$([math]::Round([double]$sh.avgFps, 1).ToString('0.0')) FPS")
    }
    if ($data.ShotDefs.ContainsKey($fileName)) {
        $arr = @($data.ShotDefs[$fileName].ToArray())
        $nc = @($arr | Where-Object { $_.severity -eq 'critical' }).Count
        $nm = @($arr | Where-Object { $_.severity -eq 'major' }).Count
        if ($nc -gt 0) { [void]$parts.Add("$nc crit / $nm maj") }
        elseif ($nm -gt 0) { [void]$parts.Add("$nm maj") }
        else { [void]$parts.Add("minor only") }
    }
    if ($isAnn) { [void]$parts.Add("Red-Pen") }
    return ($parts -join ' · ')
}

function Render-ShotGrid($data, [string[]]$fileFilter) {
    $annDir = Join-Path $data.Round.FullName 'annotated'
    $hasAnn = Test-Path -LiteralPath $annDir
    $items = New-Object System.Collections.ArrayList
    foreach ($p in $data.Round.Pngs) {
        if ($null -ne $fileFilter -and $fileFilter.Count -gt 0 -and ($fileFilter -notcontains $p.Name)) { continue }
        $annFile = Join-Path $annDir $p.Name
        $useAnn = ($hasAnn -and (Test-Path -LiteralPath $annFile))
        $dispPath = if ($useAnn) { To-RelPath $annFile } else { To-RelPath $p.FullName }
        $cap = Format-ShotCaption $data $p.Name $useAnn
        [void]$items.Add([pscustomobject]@{ Name = $p.Name; Caption = $cap; Disp = $dispPath })
    }
    for ($i = 0; $i -lt $items.Count; $i += 2) {
        $a = $items[$i]
        if ($i + 1 -lt $items.Count) {
            $b = $items[$i + 1]
            Add-Line "| $($a.Caption) | $($b.Caption) |"
            Add-Line '|---|---|'
            Add-Line "| ![$($a.Name)]($($a.Disp)) | ![$($b.Name)]($($b.Disp)) |"
            Add-Line ''
        } else {
            Add-Line "| $($a.Caption) |"
            Add-Line '|---|'
            Add-Line "| ![$($a.Name)]($($a.Disp)) |"
            Add-Line ''
        }
    }
}

function Render-RoundSection($data, [string]$headingLabel) {
    $r = $data.Round; $t = $data.Tel; $c = $data.Crit
    Add-Line ("## {0}: ``{1}`` ({2})" -f $headingLabel, $r.Name, $r.LastWrite.ToString('yyyy-MM-dd HH:mm'))
    Add-Line ''

    if ($null -ne $t) {
        $vfx = if ($null -ne $t.vfxSpikeMs) { " · VFX **$([math]::Round([double]$t.vfxSpikeMs, 2).ToString('0.00')) ms**" } else { '' }
        Add-Line ("- **Perf ({0} {1}):** Avg **$([math]::Round([double]$t.avgFps, 1).ToString('0.0')) FPS** · 1% Low **$([math]::Round([double]$t.onePctLowFps, 1).ToString('0.0')) FPS** · p95 Sim **$([math]::Round([double]$t.p95SimStepMs, 2).ToString('0.00')) ms** · Draws **$($t.drawCalls)**{2}" -f $t.resolution, $t.driver, $vfx)
    }
    if ($null -ne $c) {
        $defs = if ($null -ne $c.defects) { @($c.defects) } else { @() }
        $nCrit = @($defs | Where-Object { $_.severity -eq 'critical' }).Count
        $nMaj = @($defs | Where-Object { $_.severity -eq 'major' }).Count
        Add-Line ("- **Codex Critic:** Score **$($c.overallScore)/100** · Critical **$nCrit** · Major **$nMaj** — $($c.summary)")
    }
    Add-Line ''

    # Group standard 8 QA shots into two clear visual groups (fallback to all PNGs if custom)
    $worldFiles = @('01-day-overview.png', '02-street-closeup.png', '03-commercial-carpark.png', '04-interior-cutaway.png')
    $actionFiles = @('05-combat-action.png', '06-golden-hour.png', '07-storm-rain.png', '08-night-horde-260.png')
    $pngNames = @($r.Pngs | ForEach-Object { $_.Name })
    $hasStandard = ($pngNames -contains '01-day-overview.png') -and ($pngNames -contains '08-night-horde-260.png')

    if ($hasStandard) {
        Add-Line '### World, Streetscape & Interiors'
        Add-Line ''
        Render-ShotGrid $data $worldFiles

        Add-Line '### Combat, Atmosphere & Night Horde'
        Add-Line ''
        Render-ShotGrid $data $actionFiles
    } else {
        Render-ShotGrid $data $null
    }
}

# Collect Integrated Gate rounds (fallback to newest across tracks if none)
$roundDirs = New-Object System.Collections.ArrayList
$searchRoots = @(
    @{ Label = 'Integrated Gate'; Path = (Join-Path $FactoryRoot 'integrated') },
    @{ Label = 'Track A (Claude World/GFX)'; Path = (Join-Path $FactoryRoot 'claude') },
    @{ Label = 'Track B/C (Antigravity Actors/UI)'; Path = (Join-Path $FactoryRoot 'agy') }
)

foreach ($sr in $searchRoots) {
    if (-not (Test-Path -LiteralPath $sr.Path)) { continue }
    $subs = Get-ChildItem -LiteralPath $sr.Path -Directory | Where-Object {
        $_.Name -match '^(round-|gate-|g7-ui|exp004)|-proof$'
    }
    foreach ($d in $subs) {
        $pngs = @(Get-ChildItem -LiteralPath $d.FullName -Filter '*.png' -File -ErrorAction SilentlyContinue | Sort-Object Name)
        if ($pngs.Count -eq 0) { continue }
        [void]$roundDirs.Add([pscustomobject]@{
            Track = $sr.Label; Name = $d.Name; FullName = $d.FullName
            LastWrite = $d.LastWriteTime; Pngs = $pngs
        })
    }
}

$allSorted = @($roundDirs | Sort-Object LastWrite -Descending)
$integratedRounds = @($allSorted | Where-Object {
    $_.Track -eq 'Integrated Gate' -and (
        (Test-Path -LiteralPath (Join-Path $_.FullName 'telemetry.json')) -or
        (Test-Path -LiteralPath (Join-Path $_.FullName 'critique.json'))
    )
})
$selected = if ($integratedRounds.Count -gt 0) {
    @($integratedRounds | Select-Object -First $MaxRounds)
} else {
    @($allSorted | Select-Object -First $MaxRounds)
}
$loaded = @($selected | ForEach-Object { Load-RoundData $_ })

# Header + compact 2-round comparison strip
Add-Line '# Zombera Godot 4.7.2 Marathon — Latest 2 Rounds'
Add-Line ''
Add-Line ("_Updated: {0} | Showing latest **{1}** rounds (inline images) | RX 6800 XT D3D12 `2560x1440` | `stremio-shell` constant_" -f (Get-Date).ToString('yyyy-MM-dd HH:mm'), $loaded.Count)
Add-Line ''

if ($loaded.Count -gt 0) {
    Add-Line '| Round | Codex Score | Criticals | Avg FPS | 1% Low | p95 Sim | VFX Spike | Gate Bar |'
    Add-Line '|---|---:|---:|---:|---:|---:|---:|---|'
    foreach ($d in $loaded) {
        $avgStr = '-'; $lowStr = '-'; $simStr = '-'; $vfxStr = '-'; $scoreStr = '-'; $critStr = '-'
        $perfPass = $false; $visPass = $false
        if ($null -ne $d.Tel) {
            $av = [double]$d.Tel.avgFps; $lw = [double]$d.Tel.onePctLowFps
            $avgStr = [math]::Round($av, 1).ToString('0.0')
            $lowStr = [math]::Round($lw, 1).ToString('0.0')
            if ($null -ne $d.Tel.p95SimStepMs) { $simStr = [math]::Round([double]$d.Tel.p95SimStepMs, 2).ToString('0.00') + ' ms' }
            $vfxOk = $true
            if ($null -ne $d.Tel.vfxSpikeMs) {
                $vx = [double]$d.Tel.vfxSpikeMs
                $vfxStr = [math]::Round($vx, 2).ToString('0.00') + ' ms'
                $vfxOk = ($vx -le 2.5)
            }
            $perfPass = ($av -ge 60.0 -and $lw -ge 45.0 -and $vfxOk)
        }
        if ($null -ne $d.Crit) {
            $defs = if ($null -ne $d.Crit.defects) { @($d.Crit.defects) } else { @() }
            $nc = @($defs | Where-Object { $_.severity -eq 'critical' }).Count
            $sc = [double]$d.Crit.overallScore
            $scoreStr = "**$sc/100**"; $critStr = [string]$nc
            $visPass = ($sc -ge 95.0 -and $nc -eq 0)
        }
        $gate = if ($perfPass -and $visPass) { '**GATE PASS**' } elseif ($perfPass) { '**PERF PASS** / VISUAL HOLD' } else { 'HOLD' }
        Add-Line "| ``$($d.Round.Name)`` | $scoreStr | $critStr | $avgStr | $lowStr | $simStr | $vfxStr | $gate |"
    }
    Add-Line ''
}

# 1. CURRENT ROUND PICTURES RIGHT AT THE TOP (inline, no clicking!)
if ($loaded.Count -ge 1) {
    Render-RoundSection $loaded[0] 'Current Round'

    # Compact per-shot breakdown table for Current Round right below its images
    $cur = $loaded[0]
    $icoCrit = [char]::ConvertFromUtf32(0x1F534)
    $icoWarn = ([string][char]0x26A0) + ([string][char]0xFE0F)
    $icoOk   = [char]::ConvertFromUtf32(0x2705)
    $shotList = New-Object System.Collections.ArrayList
    $seen = @{}
    if ($null -ne $cur.Tel -and $null -ne $cur.Tel.shots) {
        foreach ($sh in @($cur.Tel.shots)) {
            $fk = if ($null -ne $sh.file) { [string]$sh.file } else { "$($sh.name).png" }
            $seen[$fk] = $true
            [void]$shotList.Add([pscustomobject]@{ File = $fk; Tel = $sh })
        }
    }
    foreach ($k in ($cur.ShotScore.Keys | Sort-Object)) {
        if (-not $seen.ContainsKey($k)) { [void]$shotList.Add([pscustomobject]@{ File = $k; Tel = $null }) }
    }
    if ($shotList.Count -gt 0) {
        Add-Line ("### Per-Shot Breakdown (``{0}``)" -f $cur.Round.Name)
        Add-Line ''
        Add-Line '| Shot | Score | Avg FPS | 1% Low | GPU p99 | VFX Spike | Crit/Maj | Top Remaining Defect |'
        Add-Line '|---|---:|---:|---:|---:|---:|---:|---|'
        foreach ($item in $shotList) {
            $fk = $item.File; $sh = $item.Tel
            $scTxt = if ($cur.ShotScore.ContainsKey($fk)) { "$($cur.ShotScore[$fk].score)/100" } else { '-' }
            $avgTxt = '-'; $lowTxt = '-'; $gpuTxt = '-'; $vfxTxt = '-'; $perfBad = $false
            if ($null -ne $sh) {
                $av = [double]$sh.avgFps; $lw = [double]$sh.onePctLowFps
                $avgTxt = [math]::Round($av, 1).ToString('0.0')
                $lowTxt = [math]::Round($lw, 1).ToString('0.0')
                if ($av -lt 60.0) { $avgTxt = "**$avgTxt**"; $perfBad = $true }
                if ($lw -lt 45.0) { $lowTxt = "**$lowTxt**"; $perfBad = $true }
                if ($null -ne $sh.gpuP99Ms) {
                    $gp = [double]$sh.gpuP99Ms; $gpuTxt = [math]::Round($gp, 2).ToString('0.00') + ' ms'
                    if ($gp -gt 16.6) { $gpuTxt = "**$gpuTxt**"; $perfBad = $true }
                }
                if ($null -ne $sh.vfxSpikeMs) {
                    $vx = [double]$sh.vfxSpikeMs; $vfxTxt = [math]::Round($vx, 2).ToString('0.00') + ' ms'
                    if ($vx -gt 2.5) { $vfxTxt = "**$vfxTxt**"; $perfBad = $true }
                }
            }
            $nC = 0; $nM = 0; $topDef = 'None'
            if ($cur.ShotDefs.ContainsKey($fk)) {
                $dArr = @($cur.ShotDefs[$fk].ToArray())
                $nC = @($dArr | Where-Object { $_.severity -eq 'critical' }).Count
                $nM = @($dArr | Where-Object { $_.severity -eq 'major' }).Count
                $topObj = $dArr | Sort-Object @{ Expression = { if ($_.severity -eq 'critical') { 0 } elseif ($_.severity -eq 'major') { 1 } else { 2 } } } | Select-Object -First 1
                if ($null -ne $topObj -and $null -ne $topObj.title) {
                    $cleanTitle = ([string]$topObj.title -replace '\|', '/') -replace '\s+', ' '
                    if ($cleanTitle.Length -gt 64) { $cleanTitle = $cleanTitle.Substring(0, 61) + '...' }
                    $topDef = "[$($topObj.severity.ToUpper())] $cleanTitle"
                }
            }
            $flag = if ($nC -gt 0 -and $perfBad) { "$icoCrit$icoWarn" } elseif ($nC -gt 0) { $icoCrit } elseif ($perfBad) { $icoWarn } else { $icoOk }
            $cmTxt = if ($nC -gt 0) { "**$nC**/$nM" } else { "$nC/$nM" }
            Add-Line "| $flag ``$fk`` | $scTxt | $avgTxt | $lowTxt | $gpuTxt | $vfxTxt | $cmTxt | $topDef |"
        }
        Add-Line ''
    }
}

# 2. PREVIOUS ROUND(S) FOR DIRECT COMPARISON
for ($idx = 1; $idx -lt $loaded.Count; $idx++) {
    Add-Line '---'
    Add-Line ''
    Render-RoundSection $loaded[$idx] 'Previous Round'
}

[IO.File]::WriteAllText($OutputPath, $sb.ToString(), (New-Object Text.UTF8Encoding($false)))
[ordered]@{ ok = $true; outputPath = $OutputPath; roundsIndexed = $loaded.Count; maxRounds = $MaxRounds } | ConvertTo-Json -Compress
