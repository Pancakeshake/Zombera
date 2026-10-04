# Read-VisibilityProbeSeries.ps1
# Parses the per-run logs written by Run-VisibilityProbeSeries.ps1 into one comparable table.
#
# WHAT IT IS FOR. A pile of player.log excerpts cannot answer "did the far clip actually move gpuMs", because
# the interesting numbers are spread across four different [BuildReport] lines per run and the run-to-run
# drift is of the same order as the effect. This reduces each run to the handful of numbers that decide it,
# and prints the PROBE'S OWN READ-BACK beside them - a probe that silently failed to apply produces a
# perfectly plausible frame report, so the proof of application has to travel with the measurement.
#
# Every counter whose name is missing from this Unity build is reported as `unavailable` rather than 0 by the
# player itself, and that distinction is preserved here: an absent reading is not a zero.

[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$SeriesDir
)

$ErrorActionPreference = 'Stop'

if (-not (Test-Path $SeriesDir)) { throw "No such series folder: '$SeriesDir'" }

$files = Get-ChildItem -Path $SeriesDir -Filter '*.txt' | Sort-Object Name
if (-not $files) { throw "No run logs found in '$SeriesDir'." }

function Get-FirstMatch([string]$text, [string]$pattern, [int]$group = 1) {
    $m = [regex]::Match($text, $pattern)
    if ($m.Success) { return $m.Groups[$group].Value }
    return ''
}

$rows = @()

foreach ($file in $files) {
    $text = Get-Content $file.FullName -Raw
    if (-not $text) { continue }

    $row = [ordered]@{
        run    = $file.BaseName
        probe  = Get-FirstMatch $text 'probe=([^\r\n]*)'
        gpu    = Get-FirstMatch $text 'gpuMs=([\d.]+)'
        cpu    = Get-FirstMatch $text 'cpuMs=([\d.]+)'
        main   = Get-FirstMatch $text 'mainThreadMs=([\d.]+)'
        mean   = Get-FirstMatch $text 'meanFrameMs=([\d.]+)'
        fps    = Get-FirstMatch $text 'meanFps=([\d.]+)'
        draws  = Get-FirstMatch $text 'Draw Calls Count=([\d]+|unavailable)'
        tris   = Get-FirstMatch $text 'Triangles Count=([\d]+|unavailable)'
        vis    = Get-FirstMatch $text 'renderVisibility total=(\d+) enabled=(\d+) visible=(\d+)'
        res    = Get-FirstMatch $text 'display (\d+x\d+)'
        farclip = Get-FirstMatch $text '(farClipPlane [\d.]+ -> [\d.]+)'
        pose   = Get-FirstMatch $text "(pinned '[^']*' pos=\([^)]*\))"
    }
    # renderVisibility has three capture groups; re-read the compound value explicitly.
    $visMatch = [regex]::Match($text, 'renderVisibility total=(\d+) enabled=(\d+) visible=(\d+)')
    if ($visMatch.Success) {
        $row.vis = 'total={0} enabled={1} visible={2}' -f `
            $visMatch.Groups[1].Value, $visMatch.Groups[2].Value, $visMatch.Groups[3].Value
    }

    $rows += [pscustomobject]$row
}

Write-Output "series   : $SeriesDir"
Write-Output "runs     : $($rows.Count)"
Write-Output ''

$fmt = '{0,-22} {1,8} {2,8} {3,8} {4,8} {5,8} {6,8} {7,10}'
Write-Output ($fmt -f 'run', 'gpuMs', 'cpuMs', 'mainThr', 'meanMs', 'fps', 'draws', 'triangles')
Write-Output ('-' * 92)

foreach ($r in $rows) {
    Write-Output ($fmt -f $r.run, $r.gpu, $r.cpu, $r.main, $r.mean, $r.fps, $r.draws, $r.tris)
}

Write-Output ''
Write-Output '=== proof each probe applied (read back from the player, not assumed) ==='
foreach ($r in $rows) {
    $far = if ($r.farclip) { $r.farclip } else { '(no farclip probe)' }
    Write-Output ('{0,-22} res={1,-10} {2}' -f $r.run, $r.res, $far)
}

Write-Output ''
Write-Output '=== camera pose per run (a pose that moved invalidates the comparison) ==='
foreach ($r in $rows) {
    $pose = if ($r.pose) { $r.pose } else { '(no pincamera note - POSE NOT PINNED)' }
    Write-Output ('{0,-22} {1}' -f $r.run, $pose)
}

Write-Output ''
Write-Output '=== renderVisibility + probe note ==='
foreach ($r in $rows) {
    Write-Output ('{0,-22} {1}' -f $r.run, $r.vis)
    Write-Output ('{0,-22} probe={1}' -f '', $r.probe)
}
