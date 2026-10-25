<#
.SYNOPSIS
    Run the chest-garment regression suite and write one combined table.

.DESCRIPTION
    For every garment in regress_chest.json this calls AgentScripts\fitlab.ps1 once, into
    clothes-fit\chest-regress\lab\<slug>\, then combines the per-garment FITLAB.csv rows into
    clothes-fit\chest-regress\REGRESS.csv and flags a row that is worse than its expected baseline:
    fewer checks passed, or folds/inside up by more than 5 on either body.

    -Render adds the render pass to every fitlab config and copies the front / three_quarter PNGs to
    artifacts\chest-regress\renders\<slug>-<M|F>-<view>.png. The fitted blends are kept either way so
    analyse_garment.py can probe them.

    The Swat Armour name contains a space, so its shell-clear list cannot be a CLI token (fitlab splits
    `flags` on whitespace). It is carried by the spec row instead: apply_spec sets shell_clear_garments
    from rows with "shell_clear": true.

.EXAMPLE
    powershell -File AgentScripts\regress_chest.ps1
    powershell -File AgentScripts\regress_chest.ps1 -Render
#>
[CmdletBinding()]
param(
    [switch]$Render,
    [string]$Manifest = "A:\Zombera\AgentScripts\regress_chest.json",
    [string]$Repo = "A:\Zombera",
    [string]$Blender = "C:\Program Files\Blender Foundation\Blender 5.1\blender.exe"
)

$ErrorActionPreference = "Stop"
foreach ($p in @($Manifest, $Blender, (Join-Path $Repo "AgentScripts\fitlab.ps1"))) {
    if (-not (Test-Path $p)) { throw "missing: $p" }
}
$root = Join-Path $Repo "clothes-fit\chest-regress"
$labRoot = Join-Path $root "lab"
$renderRoot = Join-Path $Repo "artifacts\chest-regress\renders"
$null = New-Item -ItemType Directory -Force -Path $labRoot, $renderRoot
$fitlab = Join-Path $Repo "AgentScripts\fitlab.ps1"
$garments = @((Get-Content $Manifest -Raw | ConvertFrom-Json).garments | ForEach-Object { $_ })

function Get-Int([string]$fraction) {
    if (-not $fraction) { return $null }
    return [int](($fraction -split "/")[0])
}

function Test-Worse($row, $expected) {
    $reasons = @()
    if ($null -eq $expected) { return $reasons }
    $got = Get-Int $row.checks
    $want = Get-Int $expected.checks
    if ($null -ne $got -and $null -ne $want -and $got -lt $want) { $reasons += "checks $($row.checks)<$($expected.checks)" }
    foreach ($tag in @("M", "F")) {
        foreach ($metric in @("folds", "inside")) {
            $wantValue = $expected."${metric}_$tag"
            $gotText = $row."${metric}_$tag"
            if ($null -eq $wantValue -or -not $gotText) { continue }
            if ([double]$gotText -gt [double]$wantValue + 5) {
                $reasons += "$metric`_$tag $gotText>$wantValue+5"
            }
        }
    }
    return $reasons
}

function Copy-Renders($garment, $lab) {
    foreach ($tag in @("M", "F")) {
        foreach ($view in @("front", "three_quarter")) {
            $src = Join-Path $lab ("base\render-$tag\$view.png")
            $dst = Join-Path $renderRoot ("{0}-{1}-{2}.png" -f $garment.slug, $tag, $view)
            if (Test-Path $src) {
                Copy-Item -LiteralPath $src -Destination $dst -Force
                Write-Host ("  render -> {0}" -f $dst)
            } else {
                Write-Warning ("missing render: {0}" -f $src)
            }
        }
    }
}

$rows = @()
$wall = [Diagnostics.Stopwatch]::StartNew()
Write-Host ("regress_chest: {0} garments, render={1}" -f $garments.Count, [bool]$Render)
foreach ($g in $garments) {
    $lab = Join-Path $labRoot $g.slug
    $null = New-Item -ItemType Directory -Force -Path $lab
    $cfg = @([ordered]@{ id = "base"; flags = $g.flags; spec = $g.spec; render = [bool]$Render })
    $cfgPath = Join-Path $lab "config.json"
    ConvertTo-Json -InputObject $cfg -Depth 4 | Set-Content -Path $cfgPath -Encoding UTF8
    Write-Host ("=== {0} -> {1}" -f $g.name, $lab)
    & $fitlab -Src $g.src -Configs $cfgPath -OutDir $lab -Garment $g.name -Parallel 1 -Keep base `
        -Blender $Blender -Repo $Repo
    $csvPath = Join-Path $lab "FITLAB.csv"
    if (-not (Test-Path $csvPath)) { throw "fitlab wrote no FITLAB.csv for $($g.name)" }
    $r = @(Import-Csv $csvPath)[0]
    $reasons = @(Test-Worse $r $g.expected)
    $verdict = if ($reasons.Count -gt 0) { "YES" } else { "no" }
    $rows += [pscustomobject][ordered]@{
        garment     = $g.name
        checks      = $r.checks
        score_M     = $r.score_M
        score_F     = $r.score_F
        folds_M     = $r.folds_M
        folds_F     = $r.folds_F
        inside_M    = $r.inside_M
        inside_F    = $r.inside_F
        hem_z_M     = $r.hem_z_M
        hem_z_F     = $r.hem_z_F
        normals_in_M = $r.normals_in_M
        normals_in_F = $r.normals_in_F
        regressed   = $verdict
        reasons     = ($reasons -join "; ")
    }
    if ($Render) { Copy-Renders $g $lab }
}

$out = Join-Path $root "REGRESS.csv"
$rows | Export-Csv -Path $out -NoTypeInformation -Encoding UTF8
$rows | Format-Table garment, checks, score_M, score_F, folds_M, folds_F, inside_M, inside_F, hem_z_M, hem_z_F, normals_in_M, normals_in_F, regressed -AutoSize
Write-Host ("regress_chest done in {0:N1}s -> {1}" -f $wall.Elapsed.TotalSeconds, $out)
if (@($rows | Where-Object { $_.regressed -eq "YES" }).Count -gt 0) { exit 2 }
