<#
.SYNOPSIS
    Run many garment-fit configs IN PARALLEL (fit -> score -> probe per config) and write one CSV.

.DESCRIPTION
    Why this exists: a fit config costs ~10 s of Blender time, but a sweep driven turn-by-turn by an LLM agent
    cost 6+ minutes (57-70 tool steps of model latency and polling). This runs the whole sweep unattended, N
    Blender processes at a time, so the agent is only needed to WRITE code, never to run a sweep.

    Per config: EquipClothesOnUmaBody.py on the assembled source blend -> MeasureGarmentFit.py on the output ->
    probe_shirt_dims.py (if present). Every config gets its own folder and its own output blend, so runs cannot
    collide. Big blends are deleted after scoring unless the id is in -Keep.

    Configs file (JSON): [ {"id":"s0","flags":"--conform-iterations 24"}, {"id":"s1","flags":""} ]

.PARAMETER Src
    The assembled source blend (the driver's shirt-padded-src.blend: both UMA bodies + the shirt under test).
.PARAMETER Configs
    Path to the JSON list above.
.PARAMETER OutDir
    Result folder (created). Per-config logs live in <OutDir>\<id>\, the table in <OutDir>\FITLAB.csv.
.PARAMETER Parallel
    Concurrent Blender pipelines (default 8; each holds ~1.5 GB).
.PARAMETER Keep
    Config ids whose fitted blend is kept for rendering.
.PARAMETER Garment
    Source object to fit (default White_Shirt). The fit names its output <Garment>_M / <Garment>_F, and the
    score, probe and render all follow it. A config may also carry "spec": "<path>" for a registry row file.
.EXAMPLE
    powershell -File AgentScripts\fitlab.ps1 -Src clothes-fit\shirt-retopo-q1500\shirt-padded-src.blend `
        -Configs lab.json -OutDir clothes-fit\shirt-iter\lab01 -Keep s3
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Src,
    [Parameter(Mandatory)][string]$Configs,
    [Parameter(Mandatory)][string]$OutDir,
    [int]$Parallel = 8,
    [string[]]$Keep = @(),
    [string]$Garment = "White_Shirt",
    [string]$Blender = "C:\Program Files\Blender Foundation\Blender 5.1\blender.exe",
    [string]$Repo = "A:\Zombera"
)

$ErrorActionPreference = "Stop"
foreach ($p in @($Src, $Configs, $Blender)) { if (-not (Test-Path $p)) { throw "missing: $p" } }
$Src = (Resolve-Path $Src).Path
$null = New-Item -ItemType Directory -Force -Path $OutDir
$OutDir = (Resolve-Path $OutDir).Path
# `powershell -File ... -Keep a,b` delivers ONE string "a,b", not an array, so split it here.
$Keep = @($Keep | ForEach-Object { $_ -split ',' } | Where-Object { $_ })
# Windows PowerShell 5.1 returns a parsed JSON array as ONE object; the inner foreach forces enumeration.
$list = @((Get-Content $Configs -Raw | ConvertFrom-Json) | ForEach-Object { $_ })
$probePath = Join-Path $Repo "AgentScripts\probe_shirt_dims.py"

# One pipeline = one config. Runs inside a background job, so it takes only plain arguments.
$pipeline = {
    param($cfg, $Src, $OutDir, $Blender, $Repo, $probePath, $keep, $Garment)
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $dir = Join-Path $OutDir $cfg.id
    $null = New-Item -ItemType Directory -Force -Path $dir
    $blend = Join-Path $dir "build.blend"
    $report = Join-Path $dir "build.txt"
    $fitArgs = @("--garments", $Garment, "--output", $blend, "--report", $report)
    if ($cfg.spec) { $fitArgs += @("--spec", $cfg.spec) }
    if ($cfg.flags) { $fitArgs += @($cfg.flags -split '\s+' | Where-Object { $_ }) }

    & $Blender --background $Src --python (Join-Path $Repo "scripts\blender\EquipClothesOnUmaBody.py") -- @fitArgs *> (Join-Path $dir "fit.log")
    $row = [ordered]@{ id = $cfg.id; flags = $cfg.flags; ok = (Test-Path $blend) }
    if ($row.ok) {
        & $Blender --background $blend --python (Join-Path $Repo "scripts\blender\MeasureGarmentFit.py") -- --garments "${Garment}_M,${Garment}_F" --source $Garment *> (Join-Path $dir "score.log")
        if (Test-Path $probePath) {
            & $Blender --background $blend --python $probePath -- --out (Join-Path $dir "probe.json") --garment $Garment *> (Join-Path $dir "probe.log")
        }
        if ($cfg.render) {
            # Same framing as run_shirt_build.ps1's render stage: framed on the BODY so builds compare.
            foreach ($b in @(@("M", "UMA_Human_Male"), @("F", "UMA_Human_Female"))) {
                $rdir = Join-Path $dir ("render-" + $b[0])
                & $Blender --background $blend --python (Join-Path $Repo "AgentScripts\render_object_sheet.py") -- `
                    --body $b[1] --keep ("{0},{1}_{2}" -f $b[1], $Garment, $b[0]) --frame $b[1] `
                    --views front,three_quarter,side,back --out $rdir --pad 1.06 --res 900 *> (Join-Path $dir ("render-" + $b[0] + ".log"))
            }
        }
        if ($keep -notcontains $cfg.id) {
            Remove-Item -LiteralPath $blend, "$blend`1" -Force -ErrorAction SilentlyContinue
        }
    }
    $row.elapsed_s = [math]::Round($sw.Elapsed.TotalSeconds, 1)
    $row | ConvertTo-Json -Compress | Set-Content -Path (Join-Path $dir "row.json") -Encoding UTF8
}

function Read-Text([string]$path) {
    if (-not (Test-Path $path)) { return "" }
    $b = [IO.File]::ReadAllBytes($path)
    if ($b.Length -ge 2 -and $b[0] -eq 0xFF -and $b[1] -eq 0xFE) { return [Text.Encoding]::Unicode.GetString($b) }
    return [Text.Encoding]::UTF8.GetString($b)
}

function Get-Num([string]$text, [string]$pattern) {
    $m = [regex]::Match($text, $pattern)
    if ($m.Success) { return $m.Groups[1].Value }
    return ""
}

function Build-Row($cfg) {
    $dir = Join-Path $OutDir $cfg.id
    $rep = Read-Text (Join-Path $dir "build.txt")
    $fit = Read-Text (Join-Path $dir "fit.log")
    $sc = Read-Text (Join-Path $dir "score.log")
    $row = [ordered]@{ id = $cfg.id; flags = $cfg.flags }
    $row.checks = (Get-Num $rep '(\d+\s*/\s*\d+)\s+checks passed')
    foreach ($b in @(@("M", "Male"), @("F", "Female"))) {
        $tag = $b[0]
        $g = [regex]::Escape($Garment)
        $blk = [regex]::Match($sc, "(?s)${g}_$tag\s+on\s+UMA_Human_.*?score ([\d.]+)(.*?)(?=${g}_|MEASURE_DONE|`$)")
        $row["score_$tag"] = $blk.Groups[1].Value
        $row["folds_$tag"] = (Get-Num $blk.Groups[0].Value 'folds\s+(\d+)')
        $row["inside_$tag"] = (Get-Num $rep "$($b[1]) ${g}_${tag}: no body through the cloth\s+(?:OK|FAIL)\s+(\d+) of")
    }
    $iron = [regex]::Matches($fit, 'iron=self(\d+)')
    $row.self_final_M = if ($iron.Count -ge 1) { $iron[0].Groups[1].Value } else { "" }
    $row.self_final_F = if ($iron.Count -ge 2) { $iron[1].Groups[1].Value } else { "" }
    $probeFile = Join-Path $dir "probe.json"
    foreach ($tag in @("M", "F")) {
        $row["hem_z_$tag"] = ""; $row["hem_frac_$tag"] = ""; $row["spike_max_$tag"] = ""; $row["normals_in_$tag"] = ""
    }
    if (Test-Path $probeFile) {
        $pj = Get-Content $probeFile -Raw | ConvertFrom-Json
        foreach ($tag in @("M", "F")) {
            $o = $pj."${Garment}_$tag"
            if ($o) {
                $row["hem_z_$tag"] = [math]::Round($o.hem_z, 3)
                $row["hem_frac_$tag"] = [math]::Round($o.hem_frac_of_body_height, 3)
                $row["spike_max_$tag"] = [math]::Round($o.max_vertex_to_body, 3)
                $row["normals_in_$tag"] = $o.normals_into_body
            }
        }
    }
    $rowFile = Join-Path $dir "row.json"
    $row.elapsed_s = if (Test-Path $rowFile) { (Get-Content $rowFile -Raw | ConvertFrom-Json).elapsed_s } else { "" }
    return [pscustomobject]$row
}

$wall = [Diagnostics.Stopwatch]::StartNew()
Write-Host ("fitlab: {0} configs, {1} at a time" -f $list.Count, $Parallel)
$jobs = @()
foreach ($cfg in $list) {
    while (@($jobs | Where-Object { $_.State -eq "Running" }).Count -ge $Parallel) { Start-Sleep -Milliseconds 300 }
    $jobs += Start-Job -ScriptBlock $pipeline -ArgumentList $cfg, $Src, $OutDir, $Blender, $Repo, $probePath, $Keep, $Garment
}
$null = $jobs | Wait-Job
$jobs | Remove-Job -Force

$rows = foreach ($cfg in $list) { Build-Row $cfg }
$csv = Join-Path $OutDir "FITLAB.csv"
$rows | Export-Csv -Path $csv -NoTypeInformation -Encoding UTF8
$rows | Format-Table id, checks, score_M, score_F, folds_M, folds_F, inside_M, inside_F, hem_z_M, hem_z_F, spike_max_M, normals_in_M, elapsed_s -AutoSize
Write-Host ("fitlab done in {0:N1}s -> {1}" -f $wall.Elapsed.TotalSeconds, $csv)
