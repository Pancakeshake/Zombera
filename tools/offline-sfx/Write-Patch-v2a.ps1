#requires -Version 5.1
<#
    Regenerates the v2a delta patch + manifest, then proves it applies.

      stage\Assets  -> scratch git repo (committed as the base)
      stage-v2a     -> overlaid on the scratch tree, diffed against the base
      scratch       -> reset to the base, then `git apply --check` the generated diff

    Writes only artifacts\sfx\apply\sfx-v2a.diff, manifest-v2a.txt and runs\v2a\applytest.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$labRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = (Resolve-Path (Join-Path $labRoot '..\..')).Path
$stageRoot = Join-Path $repoRoot 'artifacts\sfx\stage'
$stageV2aRoot = Join-Path $repoRoot 'artifacts\sfx\stage-v2a'
$applyRoot = Join-Path $repoRoot 'artifacts\sfx\apply'
$runRoot = Join-Path $repoRoot 'artifacts\sfx\runs\v2a'
$scratch = Join-Path $runRoot 'applytest'
$diffPath = Join-Path $applyRoot 'sfx-v2a.diff'
$manifestPath = Join-Path $applyRoot 'manifest-v2a.txt'
$checkPath = Join-Path $runRoot 'apply-check.txt'
$utf8 = New-Object System.Text.UTF8Encoding($false)

New-Item -ItemType Directory -Force -Path $applyRoot, $runRoot | Out-Null
if (Test-Path $scratch) { Remove-Item -Recurse -Force $scratch }
New-Item -ItemType Directory -Force -Path $scratch | Out-Null

Copy-Item -Path (Join-Path $stageRoot 'Assets') -Destination $scratch -Recurse -Force
Push-Location $scratch
try {
    & git init -q
    if ($LASTEXITCODE -ne 0) { throw 'git init failed' }
    & git config user.email 'offline-sfx@local'
    & git config user.name 'offline-sfx'
    & git add -A
    & git commit -q -m 'stage v1 base'
    if ($LASTEXITCODE -ne 0) { throw 'git commit failed' }

    Copy-Item -Path (Join-Path $stageV2aRoot 'Assets\*') -Destination (Join-Path $scratch 'Assets') -Recurse -Force
    & git add -A
    & git diff --cached --binary --output="$diffPath"
    if ($LASTEXITCODE -ne 0) { throw 'git diff failed' }

    $nameStatus = @(& git diff --cached --name-status)
    if ($LASTEXITCODE -ne 0) { throw 'git diff --name-status failed' }
    $rows = New-Object 'System.Collections.Generic.List[string]'
    foreach ($line in $nameStatus) {
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        $parts = $line -split "`t"
        if ($parts.Count -lt 2) { continue }
        $status = $parts[0].Substring(0, 1)
        $relative = $parts[1] -replace '\\', '/'
        $full = Join-Path $scratch ($relative -replace '/', '\')
        $lines = if (Test-Path $full) { (Get-Content -LiteralPath $full).Count } else { 0 }
        $rows.Add(("{0} {1} {2}" -f $status, $lines, $relative))
    }

    $rows.Sort([StringComparer]::Ordinal)
    [System.IO.File]::WriteAllText($manifestPath, (($rows -join "`n") + "`n"), $utf8)

    & git reset --hard -q HEAD
    if ($LASTEXITCODE -ne 0) { throw 'git reset failed' }
    $applyOutput = @(& git apply --check $diffPath 2>&1)
    $applyExit = $LASTEXITCODE
    $check = New-Object 'System.Collections.Generic.List[string]'
    $check.Add('git apply --check exit=' + $applyExit)
    foreach ($line in $applyOutput) { $check.Add([string]$line) }
    $check.Add('diffBytes=' + (Get-Item $diffPath).Length)
    $check.Add('manifestRows=' + $rows.Count)
    [System.IO.File]::WriteAllLines($checkPath, $check, $utf8)

    Write-Host ("patch    {0} files {1} bytes" -f $rows.Count, (Get-Item $diffPath).Length)
    Write-Host ("manifest {0} rows" -f $rows.Count)
    Write-Host ("apply    exit={0}" -f $applyExit)
    if ($applyExit -ne 0) { exit 1 }
}
finally {
    Pop-Location
}
