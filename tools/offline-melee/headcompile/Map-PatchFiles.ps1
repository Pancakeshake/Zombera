# Builds a file -> owning-patch map for the combat-commit attribution step.
param([string]$OutDir = 'C:\Users\codyc\AppData\Local\Temp\claude\combat-commit')

$ErrorActionPreference = 'Stop'
$live   = 'A:\Zombera'
$wt     = 'A:\Zombera\.claude\worktrees\melee-weapons-da2553\artifacts\melee'
$outdir = Join-Path $OutDir 'patch'
New-Item -ItemType Directory -Force -Path $outdir | Out-Null

function Get-Sections {
    param([string]$Path)
    $t = Get-Content -LiteralPath $Path -Raw
    $parts = [regex]::Split($t, '(?m)^(?=diff --git )')
    foreach ($p in $parts) {
        if ($p.Length -eq 0) { continue }
        $m = [regex]::Match($p, '^diff --git a/(.+?) b/(.+?)\r?\n')
        if ($m.Success) {
            [pscustomobject]@{ Path = $m.Groups[2].Value; Text = $p }
        }
    }
}

$all = @()
foreach ($d in 'fix','f7','bow','hits','react') {
    foreach ($s in (Get-Sections (Join-Path $live "artifacts\offline-combat\$d.diff"))) {
        $all += [pscustomobject]@{ Src = $d; Path = $s.Path; Text = $s.Text }
    }
}
foreach ($pair in @(@('p0', "$wt\slot\p0-new.diff"), @('p1', "$wt\p1\p1.diff"), @('p2', "$wt\p2\p2.diff"))) {
    foreach ($s in (Get-Sections $pair[1])) {
        $all += [pscustomobject]@{ Src = $pair[0]; Path = $s.Path; Text = $s.Text }
    }
}

# one text file per (patch, path) so a human/agent can read the exact hunks
foreach ($e in $all) {
    $safe = ($e.Path -replace '[\\/]', '__')
    Set-Content -LiteralPath (Join-Path $outdir "$($e.Src)__$safe.diff") -Value $e.Text -Encoding UTF8
}

$lines = $all | Group-Object Path | Sort-Object Name | ForEach-Object {
    "{0}  <-  {1}" -f $_.Name, (($_.Group | ForEach-Object Src) -join ',')
}
Set-Content -LiteralPath (Join-Path $outdir 'file-owners.txt') -Value $lines -Encoding UTF8
$all | Select-Object Src, Path | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $outdir 'sections.json') -Encoding UTF8
Write-Host "sections=$($all.Count) files=$($all.Path | Sort-Object -Unique | Measure-Object | Select-Object -ExpandProperty Count)"
